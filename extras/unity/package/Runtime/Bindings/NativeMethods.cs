// SPDX-License-Identifier: Apache-2.0
using System;
using System.Runtime.InteropServices;
using System.Text;

namespace Icosa.OpenUsd
{
    internal static partial class NativeMethods
    {
#if UNITY_IOS && !UNITY_EDITOR
        internal const string Library = "__Internal";
#else
        internal const string Library = "IcosaUsd";
#endif
        internal const int BufferTooSmall = 1;
        internal const uint AbiVersion = 2;

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        internal static extern uint IcosaUsd_GetAbiVersion();
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        internal static extern int IcosaUsd_GetBuildInfo([Out] byte[] buffer, uint capacity, out uint required);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        internal static extern int IcosaUsd_GetLastError([Out] byte[] buffer, uint capacity, out uint required);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        internal static extern int IcosaUsd_Initialize(byte[] resourceDirectory, byte[] temporaryDirectory);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        internal static extern int IcosaUsd_StageCreate(out ulong stage);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        internal static extern int IcosaUsd_StageOpen(byte[] path, out ulong stage);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        internal static extern int IcosaUsd_StageClose(ulong stage);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        internal static extern int IcosaUsd_StageExport(ulong stage, byte[] path);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        internal static extern int IcosaUsd_DefinePrim(ulong stage, byte[] path, byte[] typeName);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        internal static extern int IcosaUsd_GetPrimType(ulong stage, byte[] path, [Out] byte[] buffer, uint capacity, out uint required);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        internal static extern int IcosaUsd_ListPrims(ulong stage, [Out] byte[] buffer, uint capacity, out uint required);

        internal static byte[] Utf8(string value)
        {
            if (value == null) throw new ArgumentNullException(nameof(value));
            if (value.IndexOf('\0') >= 0) throw new ArgumentException("Embedded NUL characters are not allowed.", nameof(value));
            return Encoding.UTF8.GetBytes($"{value}\0");
        }

        internal delegate int TextOperation(byte[] buffer, uint capacity, out uint required);

        internal static string ReadText(TextOperation operation)
        {
            uint required;
            int status = operation(null, 0, out required);
            if (status != BufferTooSmall) Check(status);
            // The stage may change between calls from another consumer. Retry bounded growth.
            for (int attempt = 0; attempt < 3; attempt++)
            {
                if (required == 0 || required > int.MaxValue) throw new InvalidOperationException("Invalid native text buffer size.");
                var buffer = new byte[(int)required];
                status = operation(buffer, (uint)buffer.Length, out required);
                if (status == BufferTooSmall) continue;
                Check(status);
                if (required == 0 || required > buffer.Length || buffer[required - 1] != 0)
                    throw new InvalidOperationException("Invalid native UTF-8 text response.");
                return Encoding.UTF8.GetString(buffer, 0, (int)required - 1);
            }
            throw new InvalidOperationException("Native text changed repeatedly while being read.");
        }

        internal static void Check(int status)
        {
            if (status == 0) return;
            uint required;
            IcosaUsd_GetLastError(null, 0, out required);
            string message = "Native operation failed.";
            if (required > 0 && required <= 1024 * 1024)
            {
                var buffer = new byte[(int)required];
                if (IcosaUsd_GetLastError(buffer, (uint)buffer.Length, out required) == 0)
                    message = Encoding.UTF8.GetString(buffer, 0, (int)required - 1);
            }
            throw new UsdException(status, message);
        }
    }

    public sealed class UsdException : Exception
    {
        public int Status { get; }
        internal UsdException(int status, string message) : base(message) { Status = status; }
    }
}
