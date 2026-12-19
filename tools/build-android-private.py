#!/usr/bin/env python3
"""Compile and inspect a local private NVGT Android debug APK; never install it."""
from __future__ import annotations

import argparse
import hashlib
import os
import re
from pathlib import Path, PurePosixPath
import shutil
import subprocess
import tempfile
import zipfile

APP_ID = "qa.miropia.nvgt.preview3"
APP_NAME = "Miropia NVGT QA 3"
RETENTION_ID = "qa.miropia.nvgt.retention"
RETENTION_NAME = "Miropia NVGT Retention QA"
RETENTION_MOTD = b"\nPrivate retention fixture: upgraded stock message.\n"
ENTRY_SOURCES = {"client/main.nvgt", "client/client_globals.nvgt"}
SOURCE_DIRS = ("client/includes/", "server/includes/", "shared/")
AUDIO = {".ogg", ".wav", ".mp3"}
EXPLICIT_ASSETS = {"server/motd.txt", "dist/readme.txt", "dist/changelog.txt"}
SERVER_DATA = {"data", "items", "npcs", "recipes"}


def stock_name(path: PurePosixPath) -> str | None:
    rel = path.as_posix()
    parts = path.parts
    if rel in EXPLICIT_ASSETS:
        return rel
    if len(parts) > 2 and parts[:2] == ("client", "sounds") and path.suffix in AUDIO:
        return PurePosixPath(*parts[1:]).as_posix()
    if len(parts) == 3 and parts[0] == "server":
        if parts[1] in SERVER_DATA and path.suffix == ".json":
            return rel
        if parts[1] == "map" and path.suffix == ".map":
            return rel
    return None


def digest(data: bytes) -> str:
    return hashlib.sha256(data).hexdigest()


def run(args: list[object], **kwargs):
    return subprocess.run([str(x) for x in args], check=True, **kwargs)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    for flag in ("nvgt", "sdk", "java", "output"):
        parser.add_argument(f"--{flag}", type=Path, required=True)
    parser.add_argument("--build-tools", default="36.0.0")
    parser.add_argument("--upgrade-output", type=Path,
                        help="also prepare a same-signer upgrade for a separate private retention profile")
    args = parser.parse_args()
    repo = Path(__file__).resolve().parents[1]
    nvgt, sdk, java, output = (getattr(args, p).expanduser().resolve() for p in ("nvgt", "sdk", "java", "output"))
    upgrade = args.upgrade_output.expanduser().resolve() if args.upgrade_output else None
    outputs = [output] if upgrade is None else [output, upgrade]
    if len(set(outputs)) != len(outputs) or any(p.suffix != ".apk" or p.is_relative_to(repo) or p.exists() for p in outputs):
        parser.error("Choose distinct new APK outputs outside the source tree.")
    app_id, app_name = (APP_ID, APP_NAME) if upgrade is None else (RETENTION_ID, RETENTION_NAME)
    if not re.fullmatch(r"[0-9]+\.[0-9]+\.[0-9]+", args.build_tools):
        parser.error("Android build tools version must be numeric, e.g. 36.0.0.")
    bt = sdk / "build-tools" / args.build_tools
    for tool in (nvgt, java / "bin/java", java / "bin/keytool", bt / "aapt", bt / "aapt2", bt / "apksigner", bt / "zipalign"):
        if not tool.is_file():
            parser.error(f"Required tool is missing: {tool}")
    env = dict(os.environ, JAVA_HOME=str(java), PATH=f"{java / 'bin'}:{os.environ.get('PATH', '')}")
    with tempfile.TemporaryDirectory(prefix="nvgt-android-qa-") as temp:
        tmp = Path(temp)
        stage = tmp / "project"
        apk_assets = stage / "client/qa-stock"
        entries: dict[str, tuple[str, int]] = {}
        added: set[str] = set()
        names = subprocess.check_output(["git", "ls-files", "-z"], cwd=repo).decode().split("\0")
        for rel in names:
            if not rel:
                continue
            asset = stock_name(PurePosixPath(rel))
            if not asset and rel not in ENTRY_SOURCES and not any(rel.startswith(p) for p in SOURCE_DIRS):
                continue
            src = repo / rel
            if not src.is_file() or not src.resolve().is_relative_to(repo):
                raise SystemExit(f"Refusing missing or external project input: {rel}")
            dest = apk_assets / asset if asset else stage / rel
            dest.parent.mkdir(parents=True, exist_ok=True)
            shutil.copyfile(src, dest)
            if asset:
                data = dest.read_bytes()
                if not data or len(data) > 24_000_000 or asset.lower() in added:
                    raise SystemExit(f"Unsupported asset: {asset}")
                entries[asset] = (digest(data), len(data))
                added.add(asset.lower())
        if not {"server/map/starting.map", "server/motd.txt", "sounds/ui/menuclick.ogg"}.issubset(entries):
            raise SystemExit("APK inputs are incomplete")
        def write_asset_manifest():
            manifest = "".join(f"{n}|{h}|{size}\n" for n, (h, size) in sorted(entries.items()))
            (apk_assets / "manifest.txt").write_text(manifest, encoding="utf-8")
        if not all((stage / name).is_file() for name in ENTRY_SOURCES):
            raise SystemExit("Missing staged Android client startup source")
        source = stage / "client/main.nvgt"
        source.write_bytes(b'#pragma asset "qa-stock"\n' + source.read_bytes())

        # Keep the shared SDK untouched. Fix the pinned Linux driver's empty
        # link argument and turn off backups for this package only, because
        # the preview's records and their local key share one app directory.
        overlay = tmp / "sdk"
        overlay_tools = overlay / "build-tools" / args.build_tools
        overlay_tools.mkdir(parents=True)
        for name in ("platforms", "platform-tools"):
            (overlay / name).symlink_to(sdk / name, target_is_directory=True)
        for name in ("zipalign", "apksigner", "lib"):
            (overlay_tools / name).symlink_to(bt / name)
        shim = overlay_tools / "aapt2"
        shim.write_text("""#!/usr/bin/env python3
import os, sys, xml.etree.ElementTree as ET
args=sys.argv[1:]
if args and args[0]=='link':
    package=args.index('--rename-manifest-package')+1
    if args[package] not in ('qa.miropia.nvgt.preview3','qa.miropia.nvgt.retention'):
        raise SystemExit('Refusing to patch a non-preview Android manifest')
    if len(args)>package+1 and args[package+1]=='': del args[package+1]
    manifest=args[args.index('--manifest')+1]
    ns='http://schemas.android.com/apk/res/android'
    ET.register_namespace('android',ns)
    tree=ET.parse(manifest)
    app=tree.getroot().find('application')
    if app is None: raise SystemExit('Preview manifest is missing its application')
    app.set(f'{{{ns}}}allowBackup','false')
    app.set(f'{{{ns}}}fullBackupContent','false')
    tree.write(manifest, encoding='utf-8', xml_declaration=True)
exe=os.environ['NVGT_REAL_AAPT2']
os.execv(exe,[exe,*args])
""", encoding="utf-8")
        shim.chmod(0o700)
        env.update(ANDROID_HOME=str(overlay), ANDROID_SDK_ROOT=str(overlay), NVGT_REAL_AAPT2=str(bt / "aapt2"))
        keystore = tmp / "ephemeral-qa.keystore"
        # Standard non-secret debug password, temporary private key, never distributed.
        run([java / "bin/keytool", "-genkeypair", "-keystore", keystore, "-alias", "game", "-keyalg", "RSA", "-keysize", "2048", "-validity", "30", "-dname", "CN=Openworld private QA", "-storepass", "android", "-keypass", "android"], env=env)
        def build_preview(label: str, version_code: int | None = None) -> tuple[Path, str]:
            write_asset_manifest()
            version = [] if version_code is None else ["-s", f"build.product_version_code={version_code}",
                                                         "-s", f"build.product_version=0.0.{version_code}"]
            run([nvgt, "-C", "-p", "android", "-s", f"build.android_home={overlay}", "-s",
                 f"build.android_java_home={java}", "-s", "build.android_install=0", "-s",
                 f"build.product_identifier={app_id}", "-s", f"build.product_name={app_name}", "-s",
                 f"build.android_signature_cert={keystore}", "-s", "build.android_signature_password=pass:android",
                 *version, "main.nvgt"], cwd=source.parent, env=env)
            apk = source.with_suffix(".apk")
            signatures = subprocess.check_output([str(bt / "apksigner"), "verify", "--verbose", "--print-certs", str(apk)],
                                                  env=env, text=True)
            fingerprints = re.findall(r"^Signer #\d+ certificate SHA-256 digest: ([0-9a-fA-F]{64})\s*$", signatures, re.MULTILINE)
            if len(fingerprints) != 1:
                raise SystemExit("Expected exactly one verified signer certificate")
            badging = subprocess.check_output([str(bt / "aapt"), "dump", "badging", str(apk)], env=env, text=True)
            if not badging.startswith(f"package: name='{app_id}' ") or "native-code: 'arm64-v8a'" not in badging:
                raise SystemExit("APK lacks the selected private identity or the expected ARM64 engine ABI")
            if version_code is not None and f" versionCode='{version_code}' " not in badging.splitlines()[0]:
                raise SystemExit("Retention APK has the wrong version code")
            manifest = subprocess.check_output([str(bt / "aapt"), "dump", "xmltree", str(apk), "AndroidManifest.xml"],
                                                env=env, text=True)
            for flag in ("allowBackup", "fullBackupContent"):
                if not re.search(rf"android:{flag}\(0x[0-9a-f]+\)=\(type 0x12\)0x0+\s*$", manifest, re.MULTILINE):
                    raise SystemExit(f"Private APK does not disable Android {flag}")
            with zipfile.ZipFile(apk) as archive:
                assets = {name for name in archive.namelist() if name.startswith("assets/") and not name.endswith("/")}
                expected = {f"assets/qa-stock/{name}" for name in entries} | {"assets/qa-stock/manifest.txt"}
                if assets != expected or archive.testzip() is not None:
                    raise SystemExit("APK contains an unexpected asset or a damaged ZIP entry")
                if archive.read("assets/qa-stock/manifest.txt") != (apk_assets / "manifest.txt").read_bytes():
                    raise SystemExit("APK asset manifest did not round trip")
                for name, (checksum, size) in entries.items():
                    data = archive.read(f"assets/qa-stock/{name}")
                    if size != len(data) or checksum != digest(data):
                        raise SystemExit(f"APK asset did not round trip: {name}")
            verified = tmp / f"{label}.apk"
            apk.rename(verified)
            return verified, fingerprints[0].lower()

        first, first_signer = build_preview("base", 1 if upgrade else None)
        built = [first]
        if upgrade is not None:
            # Only the packaged test message changes, not a repository file,
            # game behavior or user state. The new stock text is audible on
            # successful reopening, even with no device inspection tool.
            motd = apk_assets / "server/motd.txt"
            data = motd.read_bytes() + RETENTION_MOTD
            motd.write_bytes(data)
            entries["server/motd.txt"] = (digest(data), len(data))
            second, second_signer = build_preview("upgrade", 2)
            if first_signer != second_signer:
                raise SystemExit("Retention builds have different signing identities")
            built.append(second)
            print(f"Verified private retention versions 1 and 2 use the same signer: {first_signer}")

        created = []
        try:
            for target, source_apk in zip(outputs, built):
                target.parent.mkdir(parents=True, exist_ok=True)
                with target.open("xb") as dest:
                    created.append(target)
                    with source_apk.open("rb") as src:
                        shutil.copyfileobj(src, dest)
        except OSError:
            for path in created:
                path.unlink(missing_ok=True)
            raise
        for target in outputs:
            print(f"Verified {len(entries)} stock files in private ARM64 APK: {target}")
        print("Build and signature checked; no device installation or release was performed.")


if __name__ == "__main__":
    main()
