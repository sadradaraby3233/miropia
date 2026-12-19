#!/usr/bin/env python3
"""Create a local data key for a fresh NVGT checkout without printing it."""
import argparse
import os
import secrets
from pathlib import Path


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--write', action='store_true', help='create datakey.txt only if absent')
    if not parser.parse_args().write:
        parser.error('Use --write to create the key without printing it.')
    repo = Path(__file__).resolve().parents[1]
    target = repo / 'datakey.txt'
    if target.exists():
        print('datakey.txt already exists. The existing key was kept.')
        return 0
    if any((repo / 'server/players').glob('*.plinfo*')):
        print('Account files exist. Restore their matching data key instead.')
        return 1
    try:
        fd = os.open(target, os.O_WRONLY | os.O_CREAT | os.O_EXCL, 0o600)
    except FileExistsError:
        print('datakey.txt already exists. The existing key was kept.')
        return 0
    with os.fdopen(fd, 'w', encoding='ascii') as output:
        output.write(secrets.token_hex(32) + '\n')
    print('Created datakey.txt. Keep it local and with any disposable saves.')
    return 0


if __name__ == '__main__':
    raise SystemExit(main())
