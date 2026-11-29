#!/usr/bin/env python3
"""Inspect the actual target binary and exercise a relocated managed consumer on desktop."""
import argparse
import hashlib
import json
import os
from pathlib import Path
import re
import shutil
import subprocess
import sys

from build import ROOT, SPEC, windows_environment, run
from package import digest
from symbols import android_tool


def verify_symbols(target, library, configuration, env):
    symbols = target / "symbols"
    metadata = json.loads((symbols / "symbols-manifest.json").read_text(encoding="utf-8"))
    native = json.loads((target / "artifact/manifest.json").read_text(encoding="utf-8"))
    if metadata["source"] != native["source"] or metadata["binary_sha256"] != digest(library):
        raise RuntimeError("Debug symbols do not match the staged native payload")
    if not metadata["files"]:
        raise RuntimeError("Debug symbol artifact is empty")
    for entry in metadata["files"]:
        path = (symbols / entry["path"]).resolve()
        if not path.is_relative_to(symbols.resolve()) or digest(path) != entry["sha256"]:
            raise RuntimeError("Debug symbol checksum/path verification failed")
    os_name = configuration["os"]
    logs = target / "logs"
    if os_name == "windows":
        with (symbols / "IcosaUsd.pdb").open("rb") as pdb:
            if not pdb.read(32).startswith(b"Microsoft C/C++ MSF"):
                raise RuntimeError("Invalid linked Windows PDB")
    elif os_name in ("linux", "android"):
        readelf = android_tool("llvm-readelf") if os_name == "android" else "readelf"
        run([readelf, "-S", symbols / "libIcosaUsd.so.debug"], logs / "symbol-sections.log", env)
        if ".debug_line" not in (logs / "symbol-sections.log").read_text(encoding="utf-8"):
            raise RuntimeError("ELF symbol artifact has no DWARF line information")
    elif os_name == "macos":
        for name, path in (("native", library), ("symbols", symbols / "libIcosaUsd.dylib.dSYM")):
            run(["xcrun", "dwarfdump", "--uuid", path], logs / f"{name}-uuid.log", env)
        uuids = [re.findall(r"UUID: ([A-Fa-f0-9-]+)", (logs / f"{name}-uuid.log").read_text(encoding="utf-8"))
                 for name in ("native", "symbols")]
        if not uuids[0] or uuids[0] != uuids[1]:
            raise RuntimeError("macOS dSYM UUID does not match its native binary")
    elif os_name == "ios":
        run(["xcrun", "dwarfdump", "--debug-line", symbols / "libIcosaUsd.a"], logs / "static-symbol-lines.log", env)
        if "Line table" not in (logs / "static-symbol-lines.log").read_text(encoding="utf-8"):
            raise RuntimeError("iOS static wrapper has no DWARF line information")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--target", choices=SPEC["targets"], required=True)
    parser.add_argument("--work-root", type=Path, default=ROOT / "_unity")
    args = parser.parse_args()
    target = args.work_root.resolve() / args.target
    artifact = target / "artifact"
    configuration = SPEC["targets"][args.target]
    os_name = configuration["os"]
    env = windows_environment()
    binaries = list((artifact / "plugins").iterdir())
    library = next(p for p in binaries if p.name in ("IcosaUsd.dll", "libIcosaUsd.so", "libIcosaUsd.dylib", "libIcosaUsd.a"))
    logs = target / "logs"
    if os_name == "windows":
        command = ["dumpbin", "/DEPENDENTS", "/EXPORTS", str(library)]
    elif os_name in ("macos", "ios"):
        command = ["nm", "-g", str(library)]
    else:
        readelf = "readelf"
        if os_name == "android":
            ndk = Path(os.environ.get("ANDROID_NDK_ROOT") or os.environ["ANDROID_NDK_HOME"])
            tools = list((ndk / "toolchains/llvm/prebuilt").glob("*/bin/llvm-readelf*"))
            readelf = str(next(p for p in tools if p.suffix in ("", ".exe")))
        command = [readelf, "-W", "-h", "-l", "-d", "--dyn-syms", str(library)]
    run(command, logs / "binary-inspection.log", env)
    report = (logs / "binary-inspection.log").read_text(encoding="utf-8", errors="replace")
    header = (ROOT / "extras/unity/native/include/icosa_usd.h").read_text(encoding="utf-8")
    functions = re.findall(r"^ICOSA_USD_API .*?\b(IcosaUsd_\w+)\(", header, re.MULTILINE)
    for name in functions:
        if name not in report:
            raise RuntimeError(f"Missing exported C interface function: {name}")
    if os_name == "windows":
        dependencies = re.findall(r"^\s+([\w.-]+\.dll)\s*$", report, re.MULTILINE | re.IGNORECASE)
        if any("usd" in name.lower() or "tbb" in name.lower() for name in dependencies):
            raise RuntimeError(f"Unexpected non-embedded USD/TBB dependency: {dependencies}")
    if os_name in ("linux", "android"):
        machine = re.search(r"Machine:\s*(.+)", report)
        expected = "AArch64" if configuration["architecture"] == "arm64-v8a" else "X86-64"
        if not machine or expected.lower() not in machine.group(1).lower():
            raise RuntimeError(f"ELF architecture does not match {args.target}")
        needed = re.findall(r"Shared library: \[([^\]]+)\]", report)
        if any("usd" in name.lower() or "tbb" in name.lower() for name in needed):
            raise RuntimeError(f"Unexpected non-embedded USD/TBB dependency: {needed}")
        if os_name == "android":
            loads = [line.split()[-1] for line in report.splitlines() if line.lstrip().startswith("LOAD ")]
            if not loads or any(int(value, 16) < 16384 for value in loads):
                raise RuntimeError("Android ELF LOAD segments are not 16 KB aligned")
    if os_name in ("macos", "ios"):
        run(["lipo", "-archs", library], logs / "architectures.log", env)
        arches = (logs / "architectures.log").read_text(encoding="utf-8")
        if configuration["architecture"] not in arches:
            raise RuntimeError("Apple binary does not contain the expected architecture")
        if os_name == "macos":
            run(["otool", "-L", library], logs / "dependencies.log", env)
            dependencies = (logs / "dependencies.log").read_text(encoding="utf-8").splitlines()[2:]
            if any(re.search(r"lib(?:usd|tbb)", line, re.IGNORECASE) for line in dependencies):
                raise RuntimeError("Unexpected non-embedded USD/TBB dependency")
            run(["nm", "-g", "-U", library], logs / "exports.log", env)
            exports = re.findall(r"\s[ASTDB]\s+(\S+)", (logs / "exports.log").read_text(encoding="utf-8"))
            if not exports or any(not symbol.startswith("_IcosaUsd_") for symbol in exports):
                raise RuntimeError("macOS wrapper exports symbols outside the public C interface")
        if os_name == "ios":
            run(["xcrun", "vtool", "-show-build", target / "native/tests/IcosaUsdSmoke"], logs / "apple-platform.log", env)
            expected = "IOSSIMULATOR" if configuration["sdk"] == "iphonesimulator" else "IOS"
            metadata = (logs / "apple-platform.log").read_text(encoding="utf-8")
            if not re.search(rf"platform\s+{expected}\s", metadata):
                raise RuntimeError("Apple consumer has the wrong device/simulator platform")
    verify_symbols(target, library, configuration, env)
    managed = os_name in ("windows", "linux", "macos")
    if managed:
        project = ROOT / "extras/unity/tests/managed/ManagedSmoke.csproj"
        managed_output = target / "managed-host"
        run(["dotnet", "build", project, "--configuration", "Release", "--nologo", "--output", managed_output], logs / "managed-build.log", env)
        relocated = target / "relocated"
        relocated.mkdir(parents=True, exist_ok=True)
        shutil.copytree(managed_output, relocated, dirs_exist_ok=True)
        shutil.copy2(library, relocated / library.name)
        shutil.copytree(artifact / "resources", relocated / "resources", dirs_exist_ok=True)
        run(["dotnet", relocated / "ManagedSmoke.dll", relocated / "resources", relocated / "roundtrip-é.usdc"],
            logs / "managed-relocated-test.log", env, cwd=relocated)
    record = {"target": args.target, "binary_inspection": "passed",
              "debug_symbols": "passed",
              "managed_relocated_execution": "passed" if managed else "not-run",
              "unity_editor": "not-run", "il2cpp": "not-run", "physical_device": "not-run"}
    validation_file = artifact / "validation.json"
    validation_file.write_text(f"{json.dumps(record, indent=2)}\n", encoding="utf-8")
    manifest_file = artifact / "manifest.json"
    manifest = json.loads(manifest_file.read_text(encoding="utf-8"))
    manifest["validation"] = record
    manifest["files"] = [entry for entry in manifest["files"] if entry["path"] != "validation.json"]
    manifest["files"].append({"path": "validation.json", "sha256": hashlib.sha256(validation_file.read_bytes()).hexdigest()})
    manifest_file.write_text(f"{json.dumps(manifest, indent=2, sort_keys=True)}\n", encoding="utf-8")
    print(f"[IcosaUsdVerify] {args.target}: inspection passed; relocated managed execution: {record['managed_relocated_execution']}")


if __name__ == "__main__":
    main()
