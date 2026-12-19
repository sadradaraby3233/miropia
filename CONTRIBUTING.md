# Build and test Miropia NVGT

Use the NVGT 0.90.0 development build from December 15, 2026. That version label
alone is not enough: the Android and Windows QA workflows check the upstream
package hashes before use. Set `NVGT_ROOT` to the installed runtime directory.

For a fresh disposable checkout, run `python3 tools/generate_key.py --write`
to create the local data key if it does not already exist. Never copy a key
from an earlier installation into the checkout and never commit your key or
save files. Keep any test key with its corresponding disposable saves.

Run `nvgt client/main.nvgt` for local play. It starts a loopback server when
needed. Run `nvgt server/server.nvgt` separately only to test the standalone
loopback listener; stop it before opening an embedded world on the same port.

Use `python3 tools/run_tests.py` for the smoke suites, or give it a test name to
run an individual suite. Optional sound-pack tests are reported as skipped if
the local pack has not been built. [Android QA](docs/android-private.md) covers
the build toolchain, separate test app, and manual accessibility checks.
