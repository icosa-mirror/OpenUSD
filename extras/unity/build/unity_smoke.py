#!/usr/bin/env python3
"""Prepare this checkout's disposable Unity smoke project, with an uncommitted local package reference."""
import argparse
import json
from pathlib import Path
import shutil

from build import ROOT, SPEC


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--package", type=Path, required=True)
    args = parser.parse_args()
    package = args.package.resolve()
    if not (package / "package.json").is_file():
        parser.error("--package must be an assembled package directory")
    project = ROOT / "_unity/UnitySmoke"
    for name in ("Assets/Editor", "Packages", "ProjectSettings", "Logs"):
        (project / name).mkdir(parents=True, exist_ok=True)
    manifest = {"dependencies": {SPEC["package_name"]: f"file:{package.as_posix()}"}}
    (project / "Packages/manifest.json").write_text(f"{json.dumps(manifest, indent=2)}\n", encoding="utf-8")
    (project / "ProjectSettings/ProjectVersion.txt").write_text(
        f"m_EditorVersion: {SPEC['unity_validation_editor']}\n", encoding="utf-8")
    shutil.copy2(ROOT / "extras/unity/tests/unity/SmokeRunner.cs", project / "Assets/Editor/IcosaUsdUnitySmoke.cs")
    shutil.copy2(ROOT / "extras/unity/tests/unity/IcosaUsdPlayerSmoke.cs", project / "Assets/IcosaUsdPlayerSmoke.cs")
    print(f"[IcosaUsdUnitySmoke] Prepared {project}; local reference stays under ignored _unity/")


if __name__ == "__main__":
    main()
