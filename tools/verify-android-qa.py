#!/usr/bin/env python3
"""Check the release APK's static JNI launch contract before device testing."""
import argparse
import hashlib
import struct
import sys
import zipfile
from pathlib import Path

MACHINE = {"arm64-v8a": 183, "x86_64": 62}
ACTIVITY = b"Java_game_miropia_client_MainActivity_n_1"
LIFECYCLE = (
    b"onCreate", b"onKeyDown", b"onResume", b"onWindowFocusChanged", b"onPause", b"onDestroy"
)


def exports(elf: bytes, machine: int) -> set[bytes]:
    if elf[:6] != b"\x7fELF\x02\x01" or struct.unpack_from("<H", elf, 18)[0] != machine:
        raise ValueError("unexpected ELF format or machine")
    table = struct.unpack_from("<Q", elf, 40)[0]
    stride, count = struct.unpack_from("<HH", elf, 58)
    if stride < 64 or table + stride * count > len(elf):
        raise ValueError("invalid section table")
    sections = [struct.unpack_from("<IIQQQQIIQQ", elf, table + i * stride) for i in range(count)]
    result = set()
    for _, kind, _, _, offset, size, link, _, _, entry_size in sections:
        if kind != 11:  # SHT_DYNSYM, not a private/debug-only symbol table
            continue
        if entry_size < 24 or size % entry_size or offset + size > len(elf) or link >= count:
            raise ValueError("invalid dynamic symbols")
        _, _, _, _, strings_offset, strings_size, *_ = sections[link]
        if strings_offset + strings_size > len(elf):
            raise ValueError("invalid string table")
        strings = elf[strings_offset:strings_offset + strings_size]
        for entry in range(offset, offset + size, entry_size):
            name, info, visibility, section = struct.unpack_from("<IBBH", elf, entry)
            if section == 0 or info >> 4 not in (1, 2) or info & 15 != 2 or visibility & 3 not in (0, 3):
                continue
            end = strings.find(b"\0", name)
            if end < 0:
                raise ValueError("invalid dynamic symbol name")
            result.add(strings[name:end])
    return result


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("apk", type=Path)
    parser.add_argument("--abi", choices=MACHINE, action="append", help="require this ABI; default: both")
    args = parser.parse_args()
    problems = []
    try:
        with zipfile.ZipFile(args.apk) as archive:
            names = archive.namelist()
            if len(names) != len(set(names)):
                problems.append("duplicate ZIP entries")
            bad = archive.testzip()
            if bad:
                problems.append(f"ZIP CRC failed: {bad}")
            dex_entries = [name for name in names if name.startswith("classes") and name.endswith(".dex")]
            if not any(b"Lgame/miropia/client/MainActivity;" in archive.read(name) for name in dex_entries):
                problems.append("MainActivity is missing from the package's DEX files")
            for abi in args.abi or MACHINE:
                try:
                    found = exports(archive.read(f"lib/{abi}/libxamarin-app.so"), MACHINE[abi])
                    absent = [name.decode() for name in LIFECYCLE if ACTIVITY + name not in found]
                    if absent:
                        problems.append(f"{abi}: missing MainActivity exports: {', '.join(absent)}")
                    else:
                        print(f"{abi}: all {len(LIFECYCLE)} MainActivity exports found")
                except (KeyError, ValueError, struct.error) as exc:
                    problems.append(f"{abi}: {exc}")
        if problems:
            for problem in problems:
                print(f"FAIL: {problem}", file=sys.stderr)
            return 1
        digest = hashlib.sha256()
        with args.apk.open("rb") as file:
            for block in iter(lambda: file.read(1024 * 1024), b""):
                digest.update(block)
        print(f"APK JNI and ZIP checks passed. SHA-256: {digest.hexdigest()}")
        return 0
    except (OSError, zipfile.BadZipFile) as exc:
        print(f"FAIL: {exc}", file=sys.stderr)
        return 1


if __name__ == "__main__":
    raise SystemExit(main())
