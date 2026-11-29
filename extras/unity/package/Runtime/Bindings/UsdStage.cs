// SPDX-License-Identifier: Apache-2.0
using System;

namespace Icosa.OpenUsd
{
    /// <summary>A synchronous USD stage. Dispose deterministically; do not mutate it concurrently.</summary>
    public sealed partial class UsdStage : IDisposable
    {
        private ulong handle;
        private UsdStage(ulong value) { handle = value; }
        internal ulong Handle
        {
            get
            {
                if (handle == 0) throw new ObjectDisposedException(nameof(UsdStage));
                return handle;
            }
        }

        public static UsdStage Create()
        {
            ulong value;
            NativeMethods.Check(NativeMethods.IcosaUsd_StageCreate(out value));
            return new UsdStage(value);
        }

        public static UsdStage Open(string path)
        {
            ulong value;
            NativeMethods.Check(NativeMethods.IcosaUsd_StageOpen(NativeMethods.Utf8(path), out value));
            return new UsdStage(value);
        }

        public void DefinePrim(string path, string typeName = "") =>
            NativeMethods.Check(NativeMethods.IcosaUsd_DefinePrim(Handle, NativeMethods.Utf8(path), NativeMethods.Utf8(typeName)));

        public string GetPrimType(string path)
        {
            var encoded = NativeMethods.Utf8(path);
            return NativeMethods.ReadText((byte[] buffer, uint capacity, out uint required) =>
                NativeMethods.IcosaUsd_GetPrimType(Handle, encoded, buffer, capacity, out required));
        }

        public string[] GetPrimPaths()
        {
            string paths = NativeMethods.ReadText((byte[] buffer, uint capacity, out uint required) =>
                NativeMethods.IcosaUsd_ListPrims(Handle, buffer, capacity, out required));
            return paths.Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries);
        }

        /// <summary>Export a flattened snapshot; the original layering is not preserved.</summary>
        public void Export(string path) => NativeMethods.Check(NativeMethods.IcosaUsd_StageExport(Handle, NativeMethods.Utf8(path)));

        public void Dispose()
        {
            if (handle == 0) return;
            ulong value = handle;
            handle = 0;
            NativeMethods.Check(NativeMethods.IcosaUsd_StageClose(value));
            GC.SuppressFinalize(this);
        }

        ~UsdStage()
        {
            // No Unity APIs or managed callbacks. Process shutdown must not escape a finalizer.
            if (handle == 0) return;
            try { NativeMethods.IcosaUsd_StageClose(handle); }
            catch { }
        }
    }
}
