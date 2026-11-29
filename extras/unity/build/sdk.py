#!/usr/bin/env python3
"""Package a native OpenUSD/TBB SDK and verify an independent relocated consumer."""
import argparse
import gzip
import json
import os
from pathlib import Path
import re
import shutil
import subprocess
import sys
import tarfile

from build import ROOT, SPEC, platform_args, run, windows_environment
from package import digest, fresh_directory, normalize_resources, specification_digest, write_json


def tracked_revision():
    return subprocess.check_output(["git", "rev-parse", "HEAD"], cwd=ROOT, text=True).strip()


def file_entries(root):
    return [{"path": p.relative_to(root).as_posix(), "size": p.stat().st_size, "sha256": digest(p)}
            for p in sorted(root.rglob("*"), key=lambda p: p.relative_to(root).as_posix())
            if p.is_file() and p.relative_to(root).as_posix() != "sdk-manifest.json"]


def pack(root, archive):
    with archive.open("wb") as raw:
        with gzip.GzipFile(filename="", fileobj=raw, mode="wb", mtime=0) as compressed:
            with tarfile.open(fileobj=compressed, mode="w") as bundle:
                for path in sorted(root.rglob("*"), key=lambda p: p.relative_to(root).as_posix()):
                    if not path.is_file():
                        continue
                    info = bundle.gettarinfo(str(path), arcname=path.relative_to(root).as_posix())
                    info.mtime = info.uid = info.gid = 0
                    info.uname = info.gname = ""
                    with path.open("rb") as data:
                        bundle.addfile(info, data)


def extract_and_check(archive, output, expected):
    with tarfile.open(archive, "r:gz") as bundle:
        names = set()
        for entry in bundle.getmembers():
            if (not entry.isfile() or entry.name in names or
                    not (output / entry.name).resolve().is_relative_to(output.resolve())):
                raise RuntimeError(f"Invalid or duplicate SDK archive entry: {entry.name}")
            names.add(entry.name)
        bundle.extractall(output, filter="data")
    metadata = json.loads((output / "sdk-manifest.json").read_text(encoding="utf-8"))
    if any(metadata.get(key) != expected[key] for key in ("source", "target", "specification_sha256", "dirty")):
        raise RuntimeError("Extracted SDK identity does not match the requested build")
    if metadata["files"] != file_entries(output):
        raise RuntimeError("Extracted SDK file inventory/checksums do not match its manifest")
    return metadata


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--target", choices=SPEC["targets"], required=True)
    parser.add_argument("--work-root", type=Path, default=ROOT / "_unity")
    parser.add_argument("--jobs", type=int, default=2)
    parser.add_argument("--allow-dirty", action="store_true", help="Local experiment only; CI requires a clean source tree")
    args = parser.parse_args()
    if args.jobs < 1:
        parser.error("--jobs must be positive")
    dirty = bool(subprocess.check_output(["git", "status", "--porcelain"], cwd=ROOT, text=True).strip())
    if dirty and not args.allow_dirty:
        raise RuntimeError("SDK packaging requires clean committed source; --allow-dirty is for local experiments")
    if args.allow_dirty and os.environ.get("GITHUB_ACTIONS") == "true":
        raise RuntimeError("CI must not opt out of the clean-source requirement")
    work = args.work_root.resolve()
    target = work / args.target
    sdk = target / "sdk"
    distribution = target / "sdk-distribution"
    relocated = target / "sdk-relocated"
    consumer_build = target / "sdk-consumer-build"
    logs = target / "logs"
    settings = SPEC["targets"][args.target]
    target_flags = platform_args(args.target)
    for directory in (sdk, distribution, relocated, consumer_build):
        fresh_directory(directory, target)
    for name in ("usd", "tbb"):
        install = target / name
        if not (install / "include").is_dir():
            raise RuntimeError(f"Missing installed dependency SDK: {install}")
        shutil.copytree(install, sdk / name, symlinks=False)
    resources_id = normalize_resources(target / "usd/lib/usd", sdk / "usd/lib/usd")
    notices = sdk / "notices"
    notices.mkdir()
    for original, name in ((ROOT / "LICENSE.txt", "OpenUSD-LICENSE.txt"),
                           (ROOT / "NOTICE.txt", "OpenUSD-NOTICE.txt"),
                           (work / "sources" / SPEC["tbb"]["source_directory"] / "LICENSE.txt", "oneTBB-LICENSE.txt"),
                           (work / "sources" / SPEC["tbb"]["source_directory"] / "third-party-programs.txt",
                            "oneTBB-third-party-programs.txt")):
        shutil.copy2(original, notices / name)
    shutil.copy2(ROOT / "extras/unity/SDK.md", sdk / "README.md")
    if settings["os"] == "android":
        from symbols import android_tool
        triple = "aarch64-linux-android" if settings["architecture"] == "arm64-v8a" else "x86_64-linux-android"
        runtime = android_tool("llvm-readelf").parent.parent / "sysroot/usr/lib" / triple / "libc++_shared.so"
        if not runtime.is_file():
            raise RuntimeError(f"Missing C++ runtime in the pinned Android NDK: {runtime}")
        (sdk / "runtime").mkdir()
        shutil.copy2(runtime, sdk / "runtime/libc++_shared.so")
        ndk = Path(os.environ.get("ANDROID_NDK_ROOT") or os.environ["ANDROID_NDK_HOME"])
        for name in ("NOTICE", "NOTICE.toolchain"):
            shutil.copy2(ndk / name, notices / f"AndroidNDK-{name}")
    compiler = {}
    compiler_files = list((target / "usd-build/CMakeFiles").glob("*/CMakeCXXCompiler.cmake"))
    if len(compiler_files) != 1:
        raise RuntimeError("Expected one cached USD compiler description")
    compiler_text = compiler_files[0].read_text(encoding="utf-8")
    for key in ("CMAKE_CXX_COMPILER_ID", "CMAKE_CXX_COMPILER_VERSION", "CMAKE_CXX_COMPILER_TARGET"):
        match = re.search(rf'set\({key} "([^"]*)"\)', compiler_text)
        if match:
            compiler[key] = match.group(1)
    metadata = {
        "schema": 1, "kind": "openusd-static-sdk", "target": args.target,
        "source": tracked_revision(), "upstream_base": SPEC["upstream_base"], "dirty": dirty,
        "specification_sha256": specification_digest(), "configuration": settings,
        "profile": {"usd_linkage": "static-monolithic", "tbb_linkage": "static",
                    "usd_internal_namespace": "icosaUsd_v0_1", "plugin_path_variable": "ICOSA_USD_PLUGINPATH",
                    "python": False, "imaging": False, "materialx": False, "alembic": False, "draco": False},
        "dependency": SPEC["tbb"], "resources_id": resources_id,
        "toolchain": {"compiler": compiler, "cmake": subprocess.check_output(["cmake", "--version"], text=True).splitlines()[0],
                      "runner_os": os.environ.get("RUNNER_OS"), "runner_image": os.environ.get("ImageVersion")},
        "sdk_cache": {"key": os.environ.get("ICOSA_USD_SDK_CACHE_KEY"),
                      "hit": os.environ.get("ICOSA_USD_SDK_CACHE_HIT") == "true"},
        "source_inputs": {name: subprocess.check_output(["git", "rev-parse", f"HEAD:{name}"], cwd=ROOT, text=True).strip()
                          for name in ("pxr", "cmake", "CMakeLists.txt", "extras/unity/build/build.py")},
        "files": file_entries(sdk),
    }
    write_json(sdk / "sdk-manifest.json", metadata)
    archive = distribution / f"openusd-sdk-{args.target}.tar.gz"
    pack(sdk, archive)
    archive_hash = digest(archive)
    (distribution / f"{archive.name}.sha256").write_text(f"{archive_hash}  {archive.name}\n", encoding="utf-8")
    shutil.copy2(sdk / "sdk-manifest.json", distribution)
    extract_and_check(archive, relocated, metadata)
    env = windows_environment()
    cmake_options = ["-G", "Ninja", "-DCMAKE_BUILD_TYPE=Release",
                     f"-DCMAKE_PREFIX_PATH={(relocated / 'usd').as_posix()};{(relocated / 'tbb').as_posix()}",
                     f"-DOPENUSD_SDK_ROOT={relocated.as_posix()}", *target_flags]
    if settings["os"] in ("android", "ios"):
        cmake_options += ["-DCMAKE_FIND_ROOT_PATH_MODE_PACKAGE=BOTH", "-DCMAKE_FIND_USE_PACKAGE_REGISTRY=OFF"]
    run(["cmake", "-S", ROOT / "extras/unity/sdk-consumer", "-B", consumer_build, *cmake_options],
        logs / "sdk-consumer-configure.log", env)
    run(["cmake", "--build", consumer_build, "--parallel", args.jobs], logs / "sdk-consumer-build.log", env)
    executable = consumer_build / ("OpenUsdSdkConsumer.exe" if settings["os"] == "windows" else "OpenUsdSdkConsumer")
    desktop = settings["os"] in ("windows", "linux", "macos")
    if desktop:
        run([executable, relocated / "usd/lib/usd", relocated / "sdk-roundtrip.usdc"],
            logs / "sdk-consumer-execution.log", env, cwd=relocated)
    elif settings["os"] == "ios":
        run(["xcrun", "vtool", "-show-build", executable], logs / "sdk-consumer-platform.log", env)
        expected_platform = "IOSSIMULATOR" if settings["sdk"] == "iphonesimulator" else "IOS"
        if not re.search(rf"platform\s+{expected_platform}\s", (logs / "sdk-consumer-platform.log").read_text(encoding="utf-8")):
            raise RuntimeError("SDK consumer has incorrect Apple device/simulator platform metadata")
    else:
        from symbols import android_tool
        run([android_tool("llvm-readelf"), "-W", "-h", "-l", "-d", executable], logs / "sdk-consumer-platform.log", env)
        report = (logs / "sdk-consumer-platform.log").read_text(encoding="utf-8")
        machine = "AArch64" if settings["architecture"] == "arm64-v8a" else "X86-64"
        if machine not in report or re.search(r"NEEDED.*(?:libusd|libtbb)", report):
            raise RuntimeError("SDK consumer has incorrect architecture or non-embedded USD/TBB dependency")
        loads = [line.split()[-1] for line in report.splitlines() if line.lstrip().startswith("LOAD ")]
        if not loads or any(int(alignment, 16) < 16384 for alignment in loads):
            raise RuntimeError("SDK consumer does not have 16 KB-compatible ELF LOAD alignment")
    validation = {"source": metadata["source"], "target": args.target, "dirty": dirty,
                  "archive": archive.name, "archive_sha256": archive_hash, "archive_files_sha256": "passed",
                  "relocated_consumer_compile_link": "passed", "desktop_schema_export_reopen": "passed" if desktop else "not-run",
                  "mobile_platform_inspection": "not-applicable" if desktop else "passed",
                  "unity": "not-run", "device_execution": "not-run"}
    write_json(distribution / "sdk-validation.json", validation)
    print(f"[OpenUsdSdk] {args.target}: archive checksums and relocated consumer link passed; "
          f"desktop execution: {validation['desktop_schema_export_reopen']}; {archive.stat().st_size} bytes", flush=True)


if __name__ == "__main__":
    try:
        main()
    except (OSError, RuntimeError, subprocess.SubprocessError, tarfile.TarError) as error:
        print(f"[OpenUsdSdk] {error}", file=sys.stderr)
        sys.exit(1)