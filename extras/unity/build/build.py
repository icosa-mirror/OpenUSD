#!/usr/bin/env python3
"""Build one pinned IcosaUsd target. The same entry point is used locally and in CI."""
import argparse
import hashlib
import json
import os
from pathlib import Path
import platform
import shutil
import subprocess
import sys
import urllib.request
import zipfile

ROOT = Path(__file__).resolve().parents[3]
HERE = Path(__file__).resolve().parent
SPEC = json.loads((HERE / "specification.json").read_text(encoding="utf-8"))


def windows_environment():
    """Select a coherent installed MSVC toolchain instead of inheriting mixed DLL paths."""
    env = os.environ.copy()
    if platform.system() != "Windows":
        return env
    vswhere = Path(env.get("ProgramFiles(x86)", "C:/Program Files (x86)")) / "Microsoft Visual Studio/Installer/vswhere.exe"
    installation = subprocess.check_output([
        str(vswhere), "-latest", "-version", "[17.0,18.0)", "-products", "*", "-requires",
        "Microsoft.VisualStudio.Component.VC.Tools.x86.x64", "-property", "installationPath"
    ], text=True).strip()
    if not installation:
        raise RuntimeError("MSVC x64 build tools were not found")
    tools = Path(installation) / "VC/Tools/MSVC"
    version = max((p.name for p in tools.iterdir() if p.is_dir()),
                  key=lambda v: tuple(int(n) for n in v.split(".")))
    script = Path(installation) / "VC/Auxiliary/Build/vcvars64.bat"
    # cmd.exe needs its own quote grammar; list2cmdline would escape the batch path's quotes.
    result = subprocess.check_output(
        f'cmd.exe /d /s /c ""{script}" -vcvars_ver={version} >nul && set"',
        text=True, encoding="utf-8", errors="replace")
    for line in result.splitlines():
        key, sep, value = line.partition("=")
        if sep and key:
            env[key.upper()] = value
    return env


def run(command, log_path, env, cwd=ROOT):
    command = list(map(str, command))
    # Windows CreateProcess does not use the child's PATH to resolve the program.
    executable = shutil.which(command[0], path=env.get("PATH", env.get("Path")))
    if executable:
        command[0] = executable
    log_path.parent.mkdir(parents=True, exist_ok=True)
    print(f"[IcosaUsd] {log_path.stem}: {' '.join(map(str, command[:5]))}", flush=True)
    with log_path.open("w", encoding="utf-8") as log:
        result = subprocess.run(command, cwd=cwd, env=env,
                                stdout=log, stderr=subprocess.STDOUT, check=False)
    output = log_path.read_text(encoding="utf-8", errors="replace")
    if result.returncode or "Manually-specified variables were not used" in output:
        print("\n".join(line if len(line) <= 600 else f"{line[:600]} ... [full line in log]"
                        for line in output.splitlines()[-16:]), file=sys.stderr)
        raise RuntimeError(f"Step failed; full log: {log_path}")


def download_tbb(work):
    dependency = SPEC["tbb"]
    archive = work / "downloads" / f"oneTBB-{dependency['version']}.zip"
    archive.parent.mkdir(parents=True, exist_ok=True)
    if not archive.exists():
        temporary = archive.with_suffix(".download")
        urllib.request.urlretrieve(dependency["url"], temporary)
        temporary.replace(archive)
    if hashlib.sha256(archive.read_bytes()).hexdigest() != dependency["sha256"]:
        raise RuntimeError(f"Dependency checksum mismatch: {archive}")
    sources = work / "sources"
    source = sources / dependency["source_directory"]
    if not (source / "CMakeLists.txt").exists():
        sources.mkdir(parents=True, exist_ok=True)
        with zipfile.ZipFile(archive) as package:
            for entry in package.infolist():
                target = (sources / entry.filename).resolve()
                if not target.is_relative_to(sources.resolve()):
                    raise RuntimeError("Dependency archive path escapes the source directory")
            package.extractall(sources)
    return source


def platform_args(target):
    settings = SPEC["targets"][target]
    args = []
    release_flags = "/O2 /Ob2 /DNDEBUG /Z7" if settings["os"] == "windows" else "-O3 -DNDEBUG -g1" if settings["os"] == "linux" else "-O3 -DNDEBUG -gline-tables-only"
    args += [f"-DCMAKE_CXX_FLAGS_RELEASE={release_flags}", f"-DCMAKE_C_FLAGS_RELEASE={release_flags}"]
    if settings["os"] in ("macos", "ios"):
        args += [f"-DCMAKE_OSX_ARCHITECTURES={settings['architecture']}",
                 f"-DCMAKE_OSX_DEPLOYMENT_TARGET={settings['deployment_target']}"]
    if settings["os"] == "ios":
        args += ["-DCMAKE_SYSTEM_NAME=iOS", f"-DCMAKE_OSX_SYSROOT={settings['sdk']}"]
    if settings["os"] == "android":
        ndk = os.environ.get("ANDROID_NDK_ROOT") or os.environ.get("ANDROID_NDK_HOME")
        if not ndk:
            raise RuntimeError("Set ANDROID_NDK_ROOT to the pinned Android NDK")
        properties = (Path(ndk) / "source.properties").read_text(encoding="utf-8")
        if settings["ndk"] not in properties:
            raise RuntimeError(f"Expected Android NDK {settings['ndk']}: {ndk}")
        args += [f"-DCMAKE_TOOLCHAIN_FILE={Path(ndk).resolve().as_posix()}/build/cmake/android.toolchain.cmake",
                 f"-DANDROID_ABI={settings['architecture']}", f"-DANDROID_PLATFORM=android-{settings['api']}",
                 "-DANDROID_STL=c++_shared", "-DANDROID_SUPPORT_FLEXIBLE_PAGE_SIZES=ON"]
    return args


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--target", required=True, choices=SPEC["targets"])
    parser.add_argument("--work-root", type=Path, default=ROOT / "_unity")
    parser.add_argument("--jobs", type=int, default=3)
    parser.add_argument("--steps", nargs="+", choices=("tbb", "usd", "wrapper", "test", "stage"),
                        default=["tbb", "usd", "wrapper", "test", "stage"])
    args = parser.parse_args()
    if args.jobs < 1:
        parser.error("--jobs must be positive")
    work = args.work_root.resolve()
    target = work / args.target
    logs = target / "logs"
    env = windows_environment()
    common = ["-G", "Ninja", "-DCMAKE_BUILD_TYPE=Release", "-DCMAKE_POSITION_INDEPENDENT_CODE=ON",
              "-DCMAKE_CXX_STANDARD=17", *platform_args(args.target)]

    def configure(name, source, install, options):
        # oneTBB enables only C++; an explicit C flag would be an unused configuration variable.
        settings = [value for value in common if name != "tbb" or not value.startswith("-DCMAKE_C_FLAGS_RELEASE=")]
        search_roots = []
        if SPEC["targets"][args.target]["os"] in ("android", "ios"):
            # Target installs sit outside the SDK sysroot. Prefixes below are target-specific.
            search_roots = ["-DCMAKE_FIND_ROOT_PATH_MODE_PACKAGE=BOTH", "-DCMAKE_FIND_USE_PACKAGE_REGISTRY=OFF"]
        run(["cmake", "-S", source, "-B", target / f"{name}-build", *settings,
             f"-DCMAKE_INSTALL_PREFIX={install.as_posix()}", *search_roots, *options], logs / f"{name}-configure.log", env)
        run(["cmake", "--build", target / f"{name}-build", "--parallel", args.jobs],
            logs / f"{name}-build.log", env)
        run(["cmake", "--install", target / f"{name}-build"], logs / f"{name}-install.log", env)

    tbb = target / "tbb"
    usd = target / "usd"
    if "tbb" in args.steps:
        version = subprocess.check_output(["cmake", "--version"], env=env, text=True).split()[2]
        compatibility = ["-DCMAKE_POLICY_VERSION_MINIMUM=3.5"] if int(version.split(".")[0]) >= 4 else []
        configure("tbb", download_tbb(work), tbb,
                  ["-DBUILD_SHARED_LIBS=OFF", "-DTBB_TEST=OFF", "-DTBB_STRICT=OFF",
                   "-DTBBMALLOC_BUILD=OFF", "-DTBB_ENABLE_IPO=OFF", *compatibility])
    if "usd" in args.steps:
        disabled = ["PXR_ENABLE_PYTHON_SUPPORT", "PXR_BUILD_TESTS", "PXR_BUILD_EXAMPLES",
                    "PXR_BUILD_TUTORIALS", "PXR_BUILD_USD_TOOLS", "PXR_BUILD_IMAGING",
                    "PXR_BUILD_USD_IMAGING", "PXR_BUILD_USDVIEW", "PXR_BUILD_EXEC",
                    "PXR_BUILD_USD_VALIDATION", "PXR_BUILD_DOCUMENTATION",
                    "PXR_ENABLE_GL_SUPPORT", "PXR_ENABLE_METAL_SUPPORT", "PXR_ENABLE_VULKAN_SUPPORT",
                    "PXR_ENABLE_MATERIALX_SUPPORT", "PXR_BUILD_ALEMBIC_PLUGIN", "PXR_BUILD_DRACO_PLUGIN"]
        if SPEC["targets"][args.target]["os"] in ("macos", "ios"):
            disabled += ["PXR_BUILD_APPLE_FRAMEWORK", "PXR_BUILD_IMAGEIO_PLUGIN"]
        configure("usd", ROOT, usd,
                  ["-DBUILD_SHARED_LIBS=OFF", "-DPXR_BUILD_MONOLITHIC=ON", "-DPXR_FIND_TBB_IN_CONFIG=ON",
                   f"-DCMAKE_PREFIX_PATH={tbb.as_posix()}", "-DPXR_SET_INTERNAL_NAMESPACE=icosaUsd_v0_1",
                   "-DPXR_OVERRIDE_PLUGINPATH_NAME=ICOSA_USD_PLUGINPATH",
                   *[f"-D{option}=OFF" for option in disabled]])
    if "wrapper" in args.steps:
        configure("wrapper", ROOT / "extras/unity", target / "native",
                  [f"-DCMAKE_PREFIX_PATH={usd.as_posix()};{tbb.as_posix()}",
                   f"-DICOSA_USD_SOURCE_REVISION={subprocess.check_output(['git', 'rev-parse', 'HEAD'], cwd=ROOT, text=True).strip()}",
                   f"-DICOSA_USD_RESOURCE_DIR={usd.as_posix()}/lib/usd"])
    if "test" in args.steps and SPEC["targets"][args.target]["os"] not in ("ios", "android"):
        run(["ctest", "--test-dir", target / "wrapper-build", "--output-on-failure"],
            logs / "native-test.log", env)
    if "stage" in args.steps:
        run([sys.executable, HERE / "package.py", "stage", "--target", args.target, "--work-root", work],
            logs / "stage.log", env)
    print(f"[IcosaUsd] Completed {args.target}; logs: {logs}", flush=True)


if __name__ == "__main__":
    try:
        main()
    except (OSError, RuntimeError, subprocess.SubprocessError) as error:
        print(f"[IcosaUsd] {error}", file=sys.stderr)
        sys.exit(1)
