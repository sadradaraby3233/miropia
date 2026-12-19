#!/usr/bin/env python3
"""Build dist/sounds.opw from client/sounds/.

Packing needs NVGT's pack_file class, which only exists inside the engine, so
the actual work is done by tools/build_pack.nvgt. This resolves the interpreter
and runs it, so nobody has to know where their NVGT lives.

Usage:
    python tools/build_pack.py
    python tools/build_pack.py --quiet
"""

from __future__ import annotations

import argparse
import subprocess
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
from find_nvgt import find_binary, resolve  # noqa: E402

REPO_ROOT = Path(__file__).resolve().parent.parent
PACKER = REPO_ROOT / "tools" / "build_pack.nvgt"
KEY_FILE = REPO_ROOT / "packkey.txt"
OUTPUT = REPO_ROOT / "dist" / "sounds.opw"


def main() -> int:
    ap = argparse.ArgumentParser(description="Build the sound pack.")
    ap.add_argument("--quiet", "-q", action="store_true")
    args = ap.parse_args()

    if not KEY_FILE.is_file() or not KEY_FILE.read_text(encoding="utf-8").strip():
        print(
            "error: packkey.txt is missing or empty.\n"
            "  Keep this key local and outside source control. For a disposable\n"
            "  QA pack, generate a new local key with:\n"
            "    python -c \"import secrets,pathlib;"
            "pathlib.Path('packkey.txt').write_text(secrets.token_hex(32))\"",
            file=sys.stderr,
        )
        return 2

    info, _ = resolve()
    binary = find_binary(Path(info["root"]) if info else None)
    if binary is None:
        print(
            "error: no runnable NVGT found. Reading the API and running a script are\n"
            "  separate things -- a source checkout often has no built binary.\n"
            "  Run `python tools/find_nvgt.py` for details.",
            file=sys.stderr,
        )
        return 1

    OUTPUT.parent.mkdir(parents=True, exist_ok=True)

    if not args.quiet:
        print(f"using {binary}")

    result = subprocess.run(
        [str(binary), str(PACKER)],
        cwd=str(REPO_ROOT),
        capture_output=True,
        text=True,
    )
    output = (result.stdout or "") + (result.stderr or "")
    if not args.quiet:
        print(output.strip())

    if result.returncode != 0 or "error:" in output:
        print("pack build FAILED", file=sys.stderr)
        return 1
    if not OUTPUT.is_file():
        print(f"error: {OUTPUT} was not produced.", file=sys.stderr)
        return 1

    size_mb = OUTPUT.stat().st_size / (1024 * 1024)
    if not args.quiet:
        print(f"{OUTPUT.relative_to(REPO_ROOT)} is {size_mb:.1f} MB")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
