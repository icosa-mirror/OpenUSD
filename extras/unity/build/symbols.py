# SPDX-License-Identifier: Apache-2.0
"""Produce symbol artifacts from the same link outputs as the staged plugin."""
import os
from pathlib import Path
import shutil

from build import run


def android_tool(name):
    ndk = Path(os.environ.get("ANDROID_NDK_ROOT") or os.environ["ANDROID_NDK_HOME"])
    candidates = (ndk / "toolchains/llvm/prebuilt").glob(f"*/bin/{name}*")
    return next(path for path in candidates if path.suffix in ("", ".exe"))


def stage_symbols(target, settings, artifact, symbols):
    os_name = settings["os"]
    env = os.environ.copy()
    logs = target / "logs"
    if os_name == "windows":
        shutil.copy2(target / "native/symbols/IcosaUsd.pdb", symbols / "IcosaUsd.pdb")
    elif os_name in ("linux", "android"):
        objcopy = android_tool("llvm-objcopy") if os_name == "android" else "objcopy"
        library = artifact / "plugins/libIcosaUsd.so"
        debug = symbols / "libIcosaUsd.so.debug"
        run([objcopy, "--only-keep-debug", library, debug], logs / "symbols-split.log", env)
        run([objcopy, "--strip-debug", library], logs / "symbols-strip.log", env)
        run([objcopy, f"--add-gnu-debuglink={debug}", library], logs / "symbols-link.log", env)
    elif os_name == "macos":
        # Use the original link output while its object/archive debug maps are available.
        run(["xcrun", "dsymutil", target / "native/lib/libIcosaUsd.dylib", "-o", symbols / "libIcosaUsd.dylib.dSYM"],
            logs / "symbols-dsym.log", env)
    elif os_name == "ios":
        for archive in (artifact / "plugins").glob("*.a"):
            shutil.copy2(archive, symbols / archive.name)
        (symbols / "README.txt").write_text(
            "iOS static inputs retain DWARF line information. These archives are the same inputs included in UPM.\n"
            "Final addresses belong to your Unity application link; generate and retain its application/UnityFramework dSYMs in Xcode.\n"
            "These archives are not a dSYM for an already-linked Unity application.\n", encoding="utf-8")
