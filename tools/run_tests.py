#!/usr/bin/env python3
"""Run every smoke test and report.

Each test is an NVGT script under tests/ that prints one assertion per line and
ends with either ALL PASS or a failure count. This runs them all, so "did I
break anything" is one command rather than eleven.

Usage:
    python tools/run_tests.py
    python tools/run_tests.py --verbose      # show every assertion
    python tools/run_tests.py smoke_world    # run matching tests only
"""

from __future__ import annotations

import argparse
import re
import subprocess
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
from find_nvgt import find_binary, resolve  # noqa: E402

REPO_ROOT = Path(__file__).resolve().parent.parent
TESTS_DIR = REPO_ROOT / "tests"
TIMEOUT_SECONDS = 120


def verdict(output: str, returncode: int) -> tuple[str, int]:
    lines = [line.strip() for line in output.splitlines() if line.strip()]
    assertions = sum(line.startswith("PASS ") for line in lines)
    if any(re.match(r"^(?:FAIL(?:\s|$)|\d+ FAILURES?$|FAILURES(?:\s|$))", line) for line in lines):
        return "FAIL", assertions
    if returncode != 0 or not lines:
        return "CRASH", assertions
    if assertions and lines[-1] == "ALL PASS":
        return "PASS", assertions
    if not assertions and lines[-1].startswith("SKIP "):
        return "SKIP", assertions
    return "CRASH", assertions


def main() -> int:
    ap = argparse.ArgumentParser(description="Run the smoke tests.")
    ap.add_argument("filter", nargs="?", default="", help="only tests matching this")
    ap.add_argument("--verbose", "-v", action="store_true", help="show all output")
    args = ap.parse_args()

    info, _ = resolve()
    binary = find_binary(Path(info["root"]) if info else None)
    if binary is None:
        print("error: no runnable NVGT. Run `python tools/find_nvgt.py`.", file=sys.stderr)
        return 1

    tests = sorted(t for t in TESTS_DIR.glob("smoke_*.nvgt") if args.filter in t.name)
    if not tests:
        print(f"no tests matched {args.filter!r}", file=sys.stderr)
        return 1

    outcomes: dict[str, list[str]] = {status: [] for status in ("PASS", "SKIP", "FAIL", "CRASH", "TIMEOUT")}
    for test in tests:
        log = TESTS_DIR / "_testout.txt"
        if log.is_file():
            log.unlink()
        try:
            result = subprocess.run(
                [str(binary), test.name],
                cwd=str(TESTS_DIR),
                capture_output=True,
                text=True,
                errors="replace",
                timeout=TIMEOUT_SECONDS,
            )
            console = "\n".join((result.stdout, result.stderr)).strip()
            # nvgtw has no console. Use the current harness log when stdout
            # lacks its verdict, but never replace a recorded console failure.
            status, passes = verdict(console, result.returncode)
            output = console
            if status == "CRASH" and log.is_file():
                harness = log.read_text(encoding="utf-8", errors="replace")
                status, passes = verdict(harness, result.returncode)
                output = "\n".join((console, harness)).strip()
        except subprocess.TimeoutExpired:
            status, passes = "TIMEOUT", 0
            output = f"No clean verdict after {TIMEOUT_SECONDS} seconds."
        outcomes[status].append(test.name)
        print(f"  {status:7}  {test.name:<28} {passes:>3} passing assertions", flush=True)
        if args.verbose or status != "PASS":
            for line in output.splitlines():
                print(f"         {line}")

    print(f"\n{len(outcomes['PASS'])} passed, {len(outcomes['SKIP'])} skipped, "
          f"{len(outcomes['FAIL'])} failed, {len(outcomes['CRASH'])} crashed, "
          f"{len(outcomes['TIMEOUT'])} timed out.")
    for status in ("FAIL", "CRASH", "TIMEOUT"):
        if outcomes[status]:
            print(f"{status.lower()}: {', '.join(outcomes[status])}")
    if any(outcomes[status] for status in ("FAIL", "CRASH", "TIMEOUT")):
        return 1
    return 0 if outcomes["PASS"] else 77


if __name__ == "__main__":
    raise SystemExit(main())
