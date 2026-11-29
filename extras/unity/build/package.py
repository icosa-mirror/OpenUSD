#!/usr/bin/env python3
"""Stage a target or assemble a coherent Unity package from target artifacts."""
import argparse
import hashlib
import json
import os
from pathlib import Path
import platform
import re
import shutil
import subprocess
import tarfile
import uuid

from symbols import stage_symbols

ROOT = Path(__file__).resolve().parents[3]
HERE = Path(__file__).resolve().parent
SOURCE = HERE.parent / "package"
SPEC = json.loads((HERE / "specification.json").read_text(encoding="utf-8"))


def digest(path):
    with path.open("rb") as source:
        return hashlib.file_digest(source, "sha256").hexdigest()


def specification_digest():
    return hashlib.sha256(json.dumps(SPEC, sort_keys=True, separators=(",", ":")).encode("utf-8")).hexdigest()


def write_json(path, value):
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_text(f"{json.dumps(value, indent=2, sort_keys=True)}\n", encoding="utf-8", newline="\n")


def fresh_directory(path, allowed_root):
    path = path.resolve()
    allowed_root = allowed_root.resolve()
    if path == allowed_root or not path.is_relative_to(allowed_root):
        raise RuntimeError(f"Refusing to replace output outside its allowed root: {path}")
    if path.exists():
        shutil.rmtree(path)
    path.mkdir(parents=True)


def normalize_resources(source, destination):
    shutil.copytree(source, destination, dirs_exist_ok=True)
    # Git's checkout EOL settings differ across runners. Resource identity must not.
    for path in destination.rglob("*"):
        if path.is_file() and path.suffix in (".json", ".usda", ".glslfx", ".mtlx", ".txt", ".h", ".cpp", ".py", ".cmake"):
            path.write_text(path.read_text(encoding="utf-8"), encoding="utf-8", newline="\n")
    for path in sorted(destination.rglob("plugInfo.json")):
        # Generated schema plugInfo files may retain '#' comment lines.
        text = "\n".join(line for line in path.read_text(encoding="utf-8").splitlines()
                         if not line.lstrip().startswith("#"))
        data = json.loads(text)
        for plugin in data.get("Plugins", []):
            # All shipped core plugin objects are linked into IcosaUsd, not loadable DSOs.
            plugin["LibraryPath"] = ""
            for key in ("Root", "ResourcePath"):
                if Path(plugin.get(key, "")).is_absolute():
                    raise RuntimeError(f"Non-relocatable plugin resource: {path}")
        write_json(path, data)
    # WindowsPath ordering folds case; POSIX ordering does not. Hash one portable order.
    files = [{"path": p.relative_to(destination).as_posix(), "sha256": digest(p)}
             for p in sorted(destination.rglob("*"), key=lambda p: p.relative_to(destination).as_posix()) if p.is_file()]
    resource_id = hashlib.sha256(json.dumps(files, sort_keys=True).encode()).hexdigest()
    write_json(destination / "resource-manifest.json", {"id": resource_id, "files": files})
    return resource_id


def stage(args):
    target = args.work_root.resolve() / args.target
    output = target / "artifact"
    fresh_directory(output, args.work_root)
    native = target / "native/lib"
    os_name = SPEC["targets"][args.target]["os"]
    filename = {"windows": "IcosaUsd.dll", "linux": "libIcosaUsd.so", "android": "libIcosaUsd.so",
                "macos": "libIcosaUsd.dylib", "ios": "libIcosaUsd.a"}[os_name]
    (output / "plugins").mkdir()
    shutil.copy2(native / filename, output / "plugins" / filename)
    if os_name == "ios":
        shutil.copy2(target / "usd/lib/libusd_m.a", output / "plugins/libIcosaUsdCore.a")
        tbb_files = list((target / "tbb").rglob("libtbb.a"))
        if len(tbb_files) != 1:
            raise RuntimeError("Expected exactly one static oneTBB archive")
        shutil.copy2(tbb_files[0], output / "plugins/libIcosaUsdTbb.a")
    resource_id = normalize_resources(target / "usd/lib/usd", output / "resources")
    notices = output / "notices"
    notices.mkdir()
    shutil.copy2(ROOT / "LICENSE.txt", notices / "OpenUSD-LICENSE.txt")
    shutil.copy2(ROOT / "NOTICE.txt", notices / "OpenUSD-NOTICE.txt")
    tbb_source = args.work_root.resolve() / "sources" / SPEC["tbb"]["source_directory"]
    shutil.copy2(tbb_source / "LICENSE.txt", notices / "oneTBB-LICENSE.txt")
    shutil.copy2(tbb_source / "third-party-programs.txt", notices / "oneTBB-third-party-programs.txt")
    revision = subprocess.check_output(["git", "rev-parse", "HEAD"], cwd=ROOT, text=True).strip()
    if revision.encode("ascii") not in (output / "plugins" / filename).read_bytes():
        raise RuntimeError("Wrapper was built from a different commit; rebuild it before staging")
    symbol_output = target / "symbols"
    fresh_directory(symbol_output, args.work_root)
    stage_symbols(target, SPEC["targets"][args.target], output, symbol_output)
    shutil.copytree(notices, symbol_output / "notices")
    symbol_manifest = {"source": revision, "target": args.target, "version": SPEC["package_version"],
                       "format": SPEC["debug_symbols"][os_name], "binary_sha256": digest(output / "plugins" / filename),
                       "files": [{"path": p.relative_to(symbol_output).as_posix(), "sha256": digest(p)}
                                 for p in sorted(symbol_output.rglob("*"), key=lambda p: p.as_posix()) if p.is_file()]}
    write_json(symbol_output / "symbols-manifest.json", symbol_manifest)
    write_json(output / "symbols-manifest.json", symbol_manifest)
    dirty = bool(subprocess.check_output(["git", "status", "--porcelain"], cwd=ROOT, text=True).strip())
    specification_hash = specification_digest()
    compiler_files = list((target / "usd-build/CMakeFiles").glob("*/CMakeCXXCompiler.cmake"))
    compiler = {}
    if len(compiler_files) == 1:
        text = compiler_files[0].read_text(encoding="utf-8")
        for variable in ("CMAKE_CXX_COMPILER_ID", "CMAKE_CXX_COMPILER_VERSION", "CMAKE_CXX_COMPILER_TARGET"):
            match = re.search(rf'set\({variable} "([^"]*)"\)', text)
            if match:
                compiler[variable] = match.group(1)
    write_json(output / "manifest.json", {
        "schema": 1, "target": args.target, "source": revision, "dirty": dirty,
        "package": SPEC["package_name"], "version": SPEC["package_version"], "abi": SPEC["abi_version"],
        "specification_sha256": specification_hash, "resources_id": resource_id,
        "symbols_artifact": f"unity-symbols-{args.target}", "symbols_manifest": "symbols-manifest.json", "symbols": symbol_manifest,
        "toolchain": {"compiler": compiler, "cmake": subprocess.check_output(["cmake", "--version"], text=True).splitlines()[0],
                      "python": platform.python_version(), "host": platform.platform(),
                      "sdk_cache": {"key": os.environ.get("ICOSA_USD_SDK_CACHE_KEY"),
                                    "hit": os.environ.get("ICOSA_USD_SDK_CACHE_HIT") == "true"}},
        "configuration": SPEC["targets"][args.target], "validation": "build-only",
        "files": [{"path": p.relative_to(output).as_posix(), "sha256": digest(p)}
                  for p in sorted(output.rglob("*")) if p.is_file()]
    })
    print(f"[IcosaUsdPackage] Staged {args.target}: {output}")


def metadata(relative, plugin_target=None):
    guid = uuid.uuid5(uuid.NAMESPACE_URL, f"https://github.com/icosa-mirror/OpenUSD/{relative}").hex
    header = f"fileFormatVersion: 2\nguid: {guid}\n"
    if not plugin_target:
        importer = "MonoImporter" if relative.endswith(".cs") else "AssemblyDefinitionImporter" if relative.endswith(".asmdef") else "DefaultImporter"
        extra = "  serializedVersion: 2\n  defaultReferences: []\n  executionOrder: 0\n  icon: {instanceID: 0}\n" if importer == "MonoImporter" else ""
        return f"{header}{importer}:\n  externalObjects: {{}}\n{extra}  userData: \n  assetBundleName: \n  assetBundleVariant: \n"
    target = SPEC["targets"][plugin_target]
    os_name = target["os"]
    cpu = {"x86_64": "x86_64", "arm64": "ARM64", "arm64-v8a": "ARM64"}[target["architecture"]]
    player = {"windows": "Win64", "linux": "Linux64", "macos": "OSXUniversal", "ios": "iOS", "android": "Android"}[os_name]
    editor_os = {"windows": "Windows", "linux": "Linux", "macos": "OSX"}.get(os_name, "AnyOS")
    editor = 1 if os_name in ("windows", "linux", "macos") else 0
    if os_name == "macos": cpu = "AnyCPU"
    return f"""{header}PluginImporter:
  externalObjects: {{}}
  serializedVersion: 3
  iconMap: {{}}
  executionOrder: {{}}
  defineConstraints: []
  isPreloaded: 0
  isOverridable: 0
  isExplicitlyReferenced: 0
  validateReferences: 1
  platformData:
    Any:
      enabled: 0
      settings: {{}}
    Editor:
      enabled: {editor}
      settings:
        CPU: {cpu}
        DefaultValueInitialized: true
        OS: {editor_os}
    {player}:
      enabled: 1
      settings:
        CPU: {cpu}
  userData:
  assetBundleName:
  assetBundleVariant:
"""


def assemble(args):
    artifacts = args.artifacts.resolve()
    manifests = {}
    for file in artifacts.rglob("manifest.json"):
        data = json.loads(file.read_text(encoding="utf-8"))
        if "target" not in data:
            continue
        target = data["target"]
        if target in manifests:
            raise RuntimeError(f"Duplicate artifact for {target}")
        for entry in data["files"]:
            path = (file.parent / entry["path"]).resolve()
            if not path.is_relative_to(file.parent.resolve()) or digest(path) != entry["sha256"]:
                raise RuntimeError(f"Artifact checksum/path verification failed: {entry['path']}")
        if data["dirty"] and not args.allow_incomplete:
            raise RuntimeError("Release assembly refuses dirty-source artifacts")
        manifests[target] = (data, file.parent)
    required = set(SPEC["required_release_targets"])
    if not args.allow_incomplete and not required.issubset(manifests):
        raise RuntimeError(f"Missing required targets: {sorted(required - manifests.keys())}")
    if not manifests:
        raise RuntimeError("No target artifacts found")
    identities = {(m[0]["source"], m[0]["version"], m[0]["abi"], m[0]["specification_sha256"], m[0]["resources_id"])
                  for m in manifests.values()}
    if len(identities) != 1:
        raise RuntimeError("Target revisions, package versions, ABI, specifications, or resources do not agree")
    identity = next(iter(identities))
    if identity[1] != SPEC["package_version"] or identity[2] != SPEC["abi_version"] or identity[3] != specification_digest():
        raise RuntimeError("Artifacts do not match the package source's build specification")
    output = args.output.resolve()
    output.mkdir(parents=True, exist_ok=True)
    package = output / "package"
    fresh_directory(package, output)
    shutil.copytree(SOURCE, package, dirs_exist_ok=True)
    shutil.copytree(next(iter(manifests.values()))[1] / "resources", package / "Runtime/UsdResources~")
    shutil.copytree(next(iter(manifests.values()))[1] / "notices", package / "ThirdPartyNotices~")
    shutil.copy2(package / "ThirdPartyNotices~/oneTBB-LICENSE.txt", package / "LICENSE-APACHE-2.0.txt")
    directories = {"windows-x64": "Windows/x86_64", "linux-x64": "Linux/x86_64", "android-arm64": "Android/arm64-v8a",
                   "android-x64": "Android/x86_64", "ios-arm64": "iOS"}
    for target, (_, artifact) in manifests.items():
        if target not in directories:
            continue
        for file in (artifact / "plugins").iterdir():
            destination = package / "Runtime/Plugins" / directories[target] / file.name
            destination.parent.mkdir(parents=True, exist_ok=True)
            shutil.copy2(file, destination)
            destination.with_name(f"{destination.name}.meta").write_text(metadata(destination.relative_to(package).as_posix(), target), encoding="utf-8")
    if "macos-arm64" in manifests and "macos-x64" in manifests:
        if platform.system() != "Darwin":
            raise RuntimeError("Universal macOS assembly must run on macOS with lipo")
        destination = package / "Runtime/Plugins/macOS/libIcosaUsd.dylib"
        destination.parent.mkdir(parents=True, exist_ok=True)
        subprocess.run(["lipo", "-create", *[str(manifests[t][1] / "plugins/libIcosaUsd.dylib")
                        for t in ("macos-arm64", "macos-x64")], "-output", str(destination)], check=True)
        destination.with_name(f"{destination.name}.meta").write_text(metadata(destination.relative_to(package).as_posix(), "macos-arm64"), encoding="utf-8")
    write_json(package / "build-manifest.json", {"source": identity[0], "version": identity[1], "abi": identity[2],
               "resources_id": identity[4], "targets": {k: m[0] for k, m in manifests.items()},
               "incomplete_candidate": args.allow_incomplete, "runtime_support": "See validation records; assembly is not runtime validation"})
    for file in sorted(package.rglob("*")):
        if not file.is_file() or file.suffix == ".meta" or "UsdResources~" in file.parts:
            continue
        meta = file.with_name(f"{file.name}.meta")
        if not meta.exists():
            meta.write_text(metadata(file.relative_to(package).as_posix()), encoding="utf-8")
    for directory in sorted(p for p in package.rglob("*") if p.is_dir()):
        if "UsdResources~" in directory.parts:
            continue
        relative = directory.relative_to(package).as_posix()
        guid = uuid.uuid5(uuid.NAMESPACE_URL, f"https://github.com/icosa-mirror/OpenUSD/{relative}").hex
        directory.with_name(f"{directory.name}.meta").write_text(
            f"fileFormatVersion: 2\nguid: {guid}\nfolderAsset: yes\nDefaultImporter:\n  externalObjects: {{}}\n  userData: \n  assetBundleName: \n  assetBundleVariant: \n", encoding="utf-8")
    archive = output / f"{SPEC['package_name']}-{SPEC['package_version']}.tgz"
    with tarfile.open(archive, "w:gz") as tar:
        tar.add(package, arcname="package")
    archive.with_name(f"{archive.name}.sha256").write_text(f"{digest(archive)}  {archive.name}\n", encoding="utf-8")
    print(f"[IcosaUsdPackage] Assembled {archive}")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    sub = parser.add_subparsers(dest="command", required=True)
    staging = sub.add_parser("stage")
    staging.add_argument("--target", choices=SPEC["targets"], required=True)
    staging.add_argument("--work-root", type=Path, default=ROOT / "_unity")
    assembly = sub.add_parser("assemble")
    assembly.add_argument("--artifacts", type=Path, required=True)
    assembly.add_argument("--output", type=Path, required=True)
    assembly.add_argument("--allow-incomplete", action="store_true", help="Local diagnostic package; never a release")
    args = parser.parse_args()
    (stage if args.command == "stage" else assemble)(args)


if __name__ == "__main__":
    main()
