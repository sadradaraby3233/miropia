#!/usr/bin/env python3
"""Native startup and one real gesture on a clean Android emulator."""

import re
import subprocess
import time
import xml.etree.ElementTree as ET

PACKAGE = 'game.miropia.client'
DUMP_PATH = '/data/local/tmp/miropia-ci-ui.xml'


def adb(*args, timeout=12):
    return subprocess.check_output(['adb', *args], text=True, timeout=timeout, stderr=subprocess.STDOUT)


def locate(label, seconds=65):
    deadline = time.monotonic() + seconds
    seen = []
    while time.monotonic() < deadline:
        try:
            adb('shell', 'uiautomator', 'dump', DUMP_PATH, timeout=8)
            xml = ET.fromstring(adb('exec-out', 'cat', DUMP_PATH, timeout=5))
            nodes = [n for n in xml.iter('node') if n.get('package') == PACKAGE]
            seen = [n.attrib['text'] for n in nodes if n.get('text')]
            for node in nodes:
                if node.get('text') == label:
                    x1, y1, x2, y2 = map(int, re.findall(r'\d+', node.attrib['bounds']))
                    return (x1 + x2) // 2, (y1 + y2) // 2
        except (subprocess.CalledProcessError, subprocess.TimeoutExpired, ET.ParseError):
            pass
        time.sleep(1)
    raise RuntimeError(f'Expected native label {label!r}; current Miropia labels: {seen!r}')


def main():
    adb('logcat', '-c')
    try:
        adb('shell', 'am', 'start', '-W', '-n', f'{PACKAGE}/.MainActivity', timeout=30)
        x, y = locate('Play offline')
        # Both real single-finger contacts are sent in the same adb call.
        adb('shell', f'cmd input tap {x} {y}; cmd input tap {x} {y}')
        locate('Offline account')
        locate('Sign in')
    except Exception:
        print(adb('logcat', '-d', '-s', 'AndroidRuntime:E', 'Miropia:E', timeout=8)[-6000:])
        raise
    print('Android 14 app launched and double-tap opened the native Offline account menu.')


if __name__ == '__main__':
    main()
