#!/usr/bin/env python3
"""Locate this contributor's NVGT installation or source checkout.

The engine lives in a different place on every machine, so nothing in this
repository may hard-code a path to it. Everything that needs NVGT asks here.

Resolution order (first hit wins):
  1. $NVGT_ROOT environment variable
  2. .nvgt-path file in the repository root (gitignored, per-machine)
  3. Probing the usual locations for this platform
  4. Failure, with instructions

Two kinds of NVGT tree are recognised:
  source     a git checkout: has src/*.cpp AND release/include/. Full ground
             truth -- the C++ registration calls can be grepped.
  installed  a released build: has include/ but no src/. Bundled includes are
             readable; the C++ source is not available.

Usage:
    python tools/find_nvgt.py            # print resolved paths, exit 0
    python tools/find_nvgt.py --json     # same, as JSON
    python tools/find_nvgt.py --require-source
    python tools/find_nvgt.py --set PATH # record PATH in .nvgt-path
    python tools/find_nvgt.py --quiet    # exit code only
"""

from __future__ import annotations

import argparse
import json
import os
import shutil
import sys
from pathlib import Path

REPO_ROOT = Path(__file__).resolve().parent.parent
PATH_FILE = REPO_ROOT / ".nvgt-path"

# A directory is only NVGT if it contains one of these include markers.
INCLUDE_MARKERS = ("menu.nvgt", "form.nvgt", "speech.nvgt")


def _include_dir(root: Path) -> Path | None:
    """Return the bundled-include directory inside root, if there is one."""
    for candidate in (root / "release" / "include", root / "include"):
        if candidate.is_dir() and any(
            (candidate / marker).is_file() for marker in INCLUDE_MARKERS
        ):
            return candidate
    return None


def _src_dir(root: Path) -> Path | None:
    """Return the C++ source directory inside root, if this is a checkout."""
    src = root / "src"
    if src.is_dir() and (src / "nvgt.cpp").is_file():
        return src
    return None


def _binary_in(root: Path) -> Path | None:
    """Return a runnable nvgt interpreter inside root, if there is one."""
    # nvgtw is the windowed build: it runs scripts but has no console, so it
    # is a fallback rather than a peer. Windows Defender has been observed
    # quarantining nvgt.exe as a false positive, which leaves only nvgtw.
    names = ("nvgt.exe", "nvgtw.exe", "nvgt") if sys.platform == "win32" else ("nvgt",)
    for name in names:
        for candidate in (root / name, root / "release" / name, root / "build" / name):
            if candidate.is_file():
                return candidate
    return None


def find_binary(primary: Path | None = None) -> Path | None:
    """Find a runnable nvgt, which may live in a different tree than the source.

    A source checkout usually has no built binary, while an installed NVGT
    always does. Running and reading the API are separate capabilities, so
    they are resolved separately.
    """
    if primary is not None:
        found = _binary_in(primary)
        if found:
            return found
    on_path = shutil.which("nvgt")
    if on_path:
        return Path(on_path)
    for _, path in candidates():
        if path.is_dir():
            found = _binary_in(path)
            if found:
                return found
    return None


def classify(root: Path) -> dict | None:
    """Describe root as an NVGT tree, or return None if it is not one."""
    if not root.is_dir():
        return None
    include = _include_dir(root)
    if include is None:
        return None
    src = _src_dir(root)
    # Forward slashes throughout: these values get eval'd by shells and pasted
    # into commands, and Windows backslashes do not survive either. Python,
    # grep and NVGT itself all accept forward slashes on Windows.
    return {
        "root": root.as_posix(),
        "include": include.as_posix(),
        "src": src.as_posix() if src else None,
        "kind": "source" if src else "installed",
    }


def candidates() -> list[tuple[str, Path]]:
    """Usual locations, in the order worth trying. (origin, path) pairs."""
    home = Path.home()
    out: list[tuple[str, Path]] = [
        ("sibling of repo", REPO_ROOT.parent / "nvgt"),
        ("inside repo", REPO_ROOT / "nvgt"),
        ("home", home / "nvgt"),
        ("home", home / "Documents" / "GitHub" / "nvgt"),
        ("home", home / "source" / "nvgt"),
        ("home", home / "dev" / "nvgt"),
        ("home", home / "src" / "nvgt"),
    ]

    if sys.platform == "win32":
        localappdata = os.environ.get("LOCALAPPDATA")
        if localappdata:
            out.append(("appdata", Path(localappdata) / "NVGT"))
        for base in (r"C:\Program Files", r"C:\Program Files (x86)"):
            out.append(("program files", Path(base) / "NVGT"))
        out.append(("drive root", Path(r"C:\nvgt")))
    elif sys.platform == "darwin":
        out += [
            ("applications", Path("/Applications/NVGT.app/Contents/Resources")),
            ("applications", home / "Applications/NVGT.app/Contents/Resources"),
            ("homebrew", Path("/opt/homebrew/opt/nvgt")),
            ("local", Path("/usr/local/lib/nvgt")),
        ]
    else:
        out += [
            ("opt", Path("/opt/nvgt")),
            ("local", Path("/usr/local/lib/nvgt")),
            ("share", Path("/usr/share/nvgt")),
        ]
    return out


def resolve() -> tuple[dict | None, str]:
    """Find NVGT. Returns (info, origin-description)."""
    env = os.environ.get("NVGT_ROOT")
    if env:
        info = classify(Path(env).expanduser())
        if info:
            return info, "$NVGT_ROOT"
        return None, f"$NVGT_ROOT is set to {env!r} but that is not an NVGT tree"

    if PATH_FILE.is_file():
        recorded = PATH_FILE.read_text(encoding="utf-8").strip()
        if recorded:
            info = classify(Path(recorded).expanduser())
            if info:
                return info, str(PATH_FILE.name)
            return None, f".nvgt-path points at {recorded!r} but that is not an NVGT tree"

    for origin, path in candidates():
        info = classify(path)
        if info:
            return info, origin
    return None, "probed the usual locations"


INSTRUCTIONS = """
NVGT was not found on this machine.

Point this repository at your NVGT installation or source checkout, either way:

  python tools/find_nvgt.py --set /path/to/nvgt     (records it in .nvgt-path,
                                                     which is gitignored)

or set the NVGT_ROOT environment variable.

A valid path is the directory containing NVGT's bundled includes -- the folder
with menu.nvgt and form.nvgt in it, or its parent. A full source checkout
(the one with src/nvgt.cpp) is preferred: it lets the C++ registration calls be
read directly, which is the only reliable way to check the scripting API,
because the published documentation lags the source.

NVGT: https://nvgt.dev  --  source: https://github.com/samtupy/nvgt
""".strip()


def main() -> int:
    ap = argparse.ArgumentParser(description="Locate NVGT on this machine.")
    ap.add_argument("--json", action="store_true", help="emit JSON")
    ap.add_argument("--quiet", "-q", action="store_true", help="exit code only")
    ap.add_argument(
        "--require-source",
        action="store_true",
        help="fail unless a full source checkout was found",
    )
    ap.add_argument("--set", metavar="PATH", help="record PATH in .nvgt-path")
    args = ap.parse_args()

    if args.set:
        target = Path(args.set).expanduser().resolve()
        info = classify(target)
        if info is None:
            print(f"error: {target} is not an NVGT tree.", file=sys.stderr)
            print(
                "  expected bundled includes (menu.nvgt, form.nvgt) in "
                "release/include/ or include/",
                file=sys.stderr,
            )
            return 2
        PATH_FILE.write_text(str(target) + "\n", encoding="utf-8")
        print(f"recorded {target} in {PATH_FILE.name} ({info['kind']})")
        return 0

    info, origin = resolve()

    if info is None:
        if args.quiet:
            return 1
        print(f"error: NVGT not found ({origin}).\n", file=sys.stderr)
        print(INSTRUCTIONS, file=sys.stderr)
        return 1

    if args.require_source and info["kind"] != "source":
        if args.quiet:
            return 3
        print(
            f"error: found an installed NVGT at {info['root']}, but this task "
            "needs a full source checkout.",
            file=sys.stderr,
        )
        print(
            "  clone https://github.com/samtupy/nvgt and point .nvgt-path at it.",
            file=sys.stderr,
        )
        return 3

    if args.quiet:
        return 0

    binary = find_binary(Path(info["root"]))

    if args.json:
        print(json.dumps({**info, "bin": binary.as_posix() if binary else None,
                          "origin": origin}, indent=2))
        return 0

    # Quoted so the whole block survives `eval`, which is the documented way to
    # use this from a shell. Paths can contain spaces (C:/Program Files/NVGT).
    print(f"NVGT_ROOT='{info['root']}'")
    print(f"NVGT_INCLUDE='{info['include']}'")
    print(f"NVGT_SRC='{info['src'] or ''}'")
    print(f"NVGT_KIND='{info['kind']}'")
    print(f"NVGT_BIN='{binary.as_posix() if binary else ''}'")
    print(f"# found via: {origin}")
    if binary and not str(binary).startswith(info["root"]):
        print(f"# note: the interpreter is a separate install from the source tree.",
              file=sys.stderr)
    if info["kind"] == "installed":
        print(
            "# note: no C++ source here, so the engine API cannot be verified "
            "by grepping registration calls.",
            file=sys.stderr,
        )
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
