#!/usr/bin/env python3
"""Name the NVGT functions in a Windows crash dump, using a linker map file.

No debugger needed. The map file comes from building NVGT with
`scons -s symbols=1` (a local SConstruct option that adds /Zi, /DEBUG and
/MAP); the dump comes from Windows once tools/enable_crash_dumps.ps1 has been
run. The binary that crashed must be the one the map was written for.

Usage:
    python tools/symbolize_dump.py [dump.dmp] [nvgtw.map]

Defaults: the newest dump in client/dumps/, and ../nvgt/build/debug/nvgtw.map.
Prints the exception, then every stack slot of the faulting thread that lands
in a module, with NVGT frames named from the map. Stack slots are candidates,
not a true unwind: some are stale values, so read it as "these functions were
recently on the stack", newest first.
"""
from __future__ import annotations

import glob
import re
import struct
import sys
from pathlib import Path

REPO = Path(__file__).resolve().parent.parent


def load_map(path: Path):
    """Return (load_address, [(rva, name)]) sorted by rva."""
    base = None
    symbols = []
    pat = re.compile(r"^\s+([0-9a-fA-F]{4}):([0-9a-fA-F]{8})\s+(\S+)\s+([0-9a-fA-F]{16})\s")
    for line in path.read_text(errors="replace").splitlines():
        m = re.match(r"\s+Preferred load address is ([0-9a-fA-F]+)", line)
        if m:
            base = int(m.group(1), 16)
            continue
        m = pat.match(line)
        if m and base is not None:
            addr = int(m.group(4), 16)
            if addr >= base:
                symbols.append((addr - base, m.group(3)))
    symbols.sort()
    return base, symbols


def undecorate(name: str) -> str:
    """Rough readability for MSVC-decorated names: ?method@class@@... -> class::method."""
    if name.startswith("?"):
        parts = name[1:].split("@@")[0].split("@")
        parts = [p for p in parts if p]
        if len(parts) >= 2:
            return "::".join(reversed(parts[:2]))
        if parts:
            return parts[0]
    return name.lstrip("_")


def name_for(symbols, rva: int) -> str:
    lo, hi = 0, len(symbols) - 1
    best = None
    while lo <= hi:
        mid = (lo + hi) // 2
        if symbols[mid][0] <= rva:
            best = symbols[mid]
            lo = mid + 1
        else:
            hi = mid - 1
    if best is None:
        return "?"
    return "%s+0x%x" % (undecorate(best[1]), rva - best[0])


def main() -> int:
    try:
        from minidump.minidumpfile import MinidumpFile
    except ImportError:
        print("pip install minidump", file=sys.stderr)
        return 2
    dumps = sorted(glob.glob(str(REPO / "client" / "dumps" / "*.dmp")))
    dump = Path(sys.argv[1]) if len(sys.argv) > 1 else (Path(dumps[-1]) if dumps else None)
    if dump is None or not dump.is_file():
        print("no dump found; run tools/enable_crash_dumps.ps1 as administrator and crash again", file=sys.stderr)
        return 1
    map_path = Path(sys.argv[2]) if len(sys.argv) > 2 else REPO.parent / "nvgt" / "build" / "debug" / "nvgtw.map"
    symbols = []
    if map_path.is_file():
        _, symbols = load_map(map_path)
        print(f"map: {map_path} ({len(symbols)} symbols)")
    else:
        print(f"no map file at {map_path}; NVGT frames will be offsets only")

    mf = MinidumpFile.parse(str(dump))
    mods = sorted(mf.modules.modules, key=lambda m: m.baseaddress)

    def owner(addr):
        for m in mods:
            if m.baseaddress <= addr < m.baseaddress + m.size:
                short = m.name.split("\\")[-1]
                off = addr - m.baseaddress
                if short.lower().startswith("nvgt") and symbols:
                    return f"{short}!{name_for(symbols, off)}"
                return f"{short}+0x{off:x}"
        return None

    segs = mf.memory_segments_64.memory_segments if mf.memory_segments_64 else mf.memory_segments.memory_segments
    reader = mf.get_reader()

    def read_at(addr, limit):
        for s in segs:
            if s.start_virtual_address <= addr < s.start_virtual_address + s.size:
                n = min(limit, s.start_virtual_address + s.size - addr)
                return reader.read(addr, n)
        return None

    print(f"dump: {dump}")
    for rec in mf.exception.exception_records:
        er = rec.ExceptionRecord
        raw = getattr(er, "ExceptionCode_raw", None)
        code = hex(raw) if isinstance(raw, int) else str(er.ExceptionCode)
        addr = int(er.ExceptionAddress)
        print(f"exception {code} at {owner(addr)} on thread {rec.ThreadId}")
        thread = [t for t in mf.threads.threads if t.ThreadId == rec.ThreadId]
        if not thread:
            continue
        ctx = thread[0].ContextObject
        sp = getattr(ctx, "Rsp", None)
        ip = getattr(ctx, "Rip", None)
        if ip:
            print(f"  rip {owner(ip)}")
        data = read_at(sp, 0x10000) if sp else None
        if not data:
            print("  (stack not in dump)")
            continue
        print("  stack candidates, newest first:")
        last = None
        shown = 0
        for i in range(0, len(data) - 8, 8):
            v = struct.unpack_from("<Q", data, i)[0]
            o = owner(v)
            if o and o != last:
                print("    ", o)
                last = o
                shown += 1
            if shown >= 80:
                break
    return 0


if __name__ == "__main__":
    sys.exit(main())
