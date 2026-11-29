// SPDX-License-Identifier: Apache-2.0
using System.Runtime.InteropServices;

namespace Icosa.OpenUsd
{
    [StructLayout(LayoutKind.Sequential)]
    internal struct NativeMeshInfo
    {
        internal uint PointCount, FaceCount, CornerCount, NormalCount, UvCount;
        internal uint NormalInterpolation, UvInterpolation, MaterialCount, Flags;
    }

    internal static partial class NativeMethods
    {
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        internal static extern int IcosaUsd_GetStageMetrics(ulong stage, out double units, out uint zUp);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        internal static extern int IcosaUsd_SetStageMetrics(ulong stage, double units, uint zUp);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        internal static extern int IcosaUsd_SetTransform(ulong stage, byte[] path, double[] matrix, uint capacity);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        internal static extern int IcosaUsd_ReadMesh(ulong stage, byte[] path, double time, out ulong mesh, out NativeMeshInfo info);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        internal static extern int IcosaUsd_CloseMesh(ulong mesh);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        internal static extern int IcosaUsd_MeshCopyFloats(ulong mesh, uint channel, [Out] float[] buffer, uint capacity, out uint required);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        internal static extern int IcosaUsd_MeshCopyInts(ulong mesh, uint channel, [Out] int[] buffer, uint capacity, out uint required);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        internal static extern int IcosaUsd_MeshGetTransform(ulong mesh, [Out] double[] matrix, uint capacity);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        internal static extern int IcosaUsd_MeshGetMaterial(ulong mesh, uint index, out UsdMaterialData material);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        internal static extern int IcosaUsd_WriteMesh(ulong stage, byte[] path, float[] points, uint pointCount,
            int[] faceCounts, uint faceCount, int[] indices, uint cornerCount,
            float[] normals, uint normalCount, uint normalInterpolation, float[] uvs, uint uvCount, uint uvInterpolation, uint flags);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        internal static extern int IcosaUsd_WriteMaterial(ulong stage, byte[] path, ref UsdMaterialData material);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        internal static extern int IcosaUsd_BindMaterial(ulong stage, byte[] path, byte[] materialPath, int[] faces, uint faceCount);
    }
}
