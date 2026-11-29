// SPDX-License-Identifier: Apache-2.0
using System;

namespace Icosa.OpenUsd
{
    public static class UsdRuntime
    {
        public static void Initialize(string resourceDirectory)
        {
            uint actual = NativeMethods.IcosaUsd_GetAbiVersion();
            if (actual != NativeMethods.AbiVersion)
                throw new InvalidOperationException($"IcosaUsd ABI mismatch: managed {NativeMethods.AbiVersion}, native {actual}.");
            NativeMethods.Check(NativeMethods.IcosaUsd_Initialize(NativeMethods.Utf8(resourceDirectory)));
        }

        public static string BuildInfo => NativeMethods.ReadText(NativeMethods.IcosaUsd_GetBuildInfo);
    }
}
