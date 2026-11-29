// SPDX-License-Identifier: Apache-2.0
using System;
using System.IO;

namespace Icosa.OpenUsd
{
    public static class UsdRuntime
    {
        public static void Initialize(string resourceDirectory, string temporaryDirectory = null)
        {
            uint actual = NativeMethods.IcosaUsd_GetAbiVersion();
            if (actual != NativeMethods.AbiVersion)
                throw new InvalidOperationException($"IcosaUsd ABI mismatch: managed {NativeMethods.AbiVersion}, native {actual}.");
            NativeMethods.Check(NativeMethods.IcosaUsd_Initialize(NativeMethods.Utf8(resourceDirectory),
                NativeMethods.Utf8(temporaryDirectory ?? Path.GetTempPath())));
        }

        public static string BuildInfo => NativeMethods.ReadText(NativeMethods.IcosaUsd_GetBuildInfo);
    }
}
