#!/usr/bin/env python3
# SPDX-License-Identifier: Apache-2.0
"""Inspect a built Unity ARM64 APK; this does not execute the application."""
import argparse
import hashlib
import json
import os
from pathlib import Path, PurePosixPath
import re
import shutil
import struct
import tempfile
import zipfile

from build import ROOT, run
from package import digest, write_json
from symbols import android_tool


def inspect_elf(path, log, env):
    run([android_tool("llvm-readelf"), "-W", "-h", "-l", "-n", path], log, env)
    text = log.read_text(encoding="utf-8")
    if not re.search(r"Machine:\s*AArch64", text):
        raise RuntimeError(f"APK contains a non-ARM64 library: {path.name}")
    loads = [line.split()[-1] for line in text.splitlines() if line.lstrip().startswith("LOAD ")]
    if not loads or any(int(value, 16) < 16384 for value in loads):
        raise RuntimeError(f"APK native ELF is not 16 KB aligned: {path.name}")
    build_id = re.search(r"Build ID:\s*([a-fA-F0-9]+)", text)
    if not build_id:
        raise RuntimeError(f"Native library has no build ID: {path.name}")
    return build_id.group(1)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--apk", type=Path, required=True)
    parser.add_argument("--sdk", type=Path, required=True)
    parser.add_argument("--native-artifact", type=Path, required=True)
    parser.add_argument("--work-root", type=Path, default=ROOT / "_unity")
    args = parser.parse_args()
    artifact = args.native_artifact.resolve()
    native = json.loads((artifact / "manifest.json").read_text(encoding="utf-8"))
    if native["target"] != "android-arm64":
        parser.error("--native-artifact must be the matching android-arm64 artifact")
    work = args.work_root.resolve()
    work.mkdir(parents=True, exist_ok=True)
    inspection = Path(tempfile.mkdtemp(prefix="apk-inspection-", dir=work))
    env = os.environ.copy()
    aapt_name = "aapt.exe" if os.name == "nt" else "aapt"
    tools = [p for p in (args.sdk / "build-tools").glob(f"*/{aapt_name}") if re.fullmatch(r"\d+\.\d+\.\d+", p.parent.name)]
    if not tools:
        parser.error("--sdk has no stable build-tools/aapt installation")
    aapt = max(tools, key=lambda p: tuple(map(int, p.parent.name.split("."))))
    run([aapt, "dump", "badging", args.apk], inspection / "badging.log", env)
    badging = (inspection / "badging.log").read_text(encoding="utf-8")
    minimum = re.search(r"^sdkVersion:'(\d+)'", badging, re.MULTILINE)
    if not minimum or int(minimum.group(1)) < native["configuration"]["api"]:
        raise RuntimeError("APK deployment minimum is below the plugin's API requirement")
    run([aapt, "dump", "xmltree", args.apk, "AndroidManifest.xml"], inspection / "manifest.log", env)
    manifest_text = (inspection / "manifest.log").read_text(encoding="utf-8")
    extracts_native = not re.search(r"android:extractNativeLibs.*\(type 0x12\)0x0\b", manifest_text)
    libraries = {}
    with zipfile.ZipFile(args.apk) as apk, args.apk.open("rb") as raw:
        resources = json.loads(apk.read("assets/IcosaOpenUsd/resource-manifest.json"))
        if resources["id"] != native["resources_id"]:
            raise RuntimeError("APK resources do not match the native artifact")
        for entry in resources["files"]:
            path = PurePosixPath(entry["path"])
            if path.is_absolute() or ".." in path.parts:
                raise RuntimeError("Resource path escapes its root")
            with apk.open(f"assets/IcosaOpenUsd/{entry['path']}") as source:
                if hashlib.file_digest(source, "sha256").hexdigest() != entry["sha256"]:
                    raise RuntimeError(f"APK resource checksum mismatch: {entry['path']}")
        for entry in apk.infolist():
            if not entry.filename.startswith("lib/") or not entry.filename.endswith(".so"):
                continue
            if not entry.filename.startswith("lib/arm64-v8a/"):
                raise RuntimeError(f"Unexpected APK ABI: {entry.filename}")
            if entry.compress_type == zipfile.ZIP_STORED:
                raw.seek(entry.header_offset)
                header = raw.read(30)
                if header[:4] != b"PK\x03\x04":
                    raise RuntimeError("Invalid APK local file header")
                name_length, extra_length = struct.unpack_from("<HH", header, 26)
                offset = entry.header_offset + 30 + name_length + extra_length
                if offset % 16384:
                    raise RuntimeError(f"Stored APK library is not 16 KB ZIP aligned: {entry.filename}")
                packaging = "stored-16kb-aligned"
            else:
                if not extracts_native:
                    raise RuntimeError("Compressed APK libraries require native-library extraction")
                packaging = "compressed-extracted"
            destination = inspection / PurePosixPath(entry.filename).name
            with apk.open(entry) as source, destination.open("wb") as output:
                shutil.copyfileobj(source, output)
            libraries[destination.name] = {"build_id": inspect_elf(destination, inspection / f"{destination.name}.log", env),
                                           "packaging": packaging, "sha256": digest(destination)}
    for name in ("libIcosaUsd.so", "libc++_shared.so"):
        if name not in libraries:
            raise RuntimeError(f"APK native dependency is missing: {name}")
    if native["source"].encode("ascii") not in (inspection / "libIcosaUsd.so").read_bytes():
        raise RuntimeError("APK contains a different native plugin revision")
    expected_plugin = inspect_elf(artifact / "plugins/libIcosaUsd.so", inspection / "expected-plugin.log", env)
    ndk = Path(os.environ.get("ANDROID_NDK_ROOT") or os.environ["ANDROID_NDK_HOME"])
    if native["configuration"]["ndk"] not in (ndk / "source.properties").read_text(encoding="utf-8"):
        raise RuntimeError("Inspection NDK does not match the native artifact's pinned toolchain")
    runtime = next((ndk / "toolchains/llvm/prebuilt").glob("*/sysroot/usr/lib/aarch64-linux-android/libc++_shared.so"))
    expected_runtime = inspect_elf(runtime, inspection / "expected-runtime.log", env)
    if libraries["libIcosaUsd.so"]["build_id"] != expected_plugin or libraries["libc++_shared.so"]["build_id"] != expected_runtime:
        raise RuntimeError("APK plugin/C++ runtime does not match the recorded native build and NDK")
    report = {"apk_sha256": digest(args.apk), "native_source": native["source"], "minimum_api": int(minimum.group(1)),
              "resource_count": len(resources["files"]), "resources_id": resources["id"], "libraries": libraries,
              "inspection": "passed", "runtime_execution": "not-run", "logs": str(inspection)}
    write_json(args.apk.with_suffix(".validation.json"), report)
    print(f"[IcosaUsdApkCheck] PASS: API {minimum.group(1)}, {len(resources['files'])} resources, {len(libraries)} aligned ARM64 libraries; runtime not executed")


if __name__ == "__main__":
    main()
