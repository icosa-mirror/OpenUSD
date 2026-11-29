// SPDX-License-Identifier: Apache-2.0
using System;
using System.Runtime.InteropServices;

namespace Icosa.OpenUsd
{
    public enum UsdInterpolation : uint { None = 0, Constant = 1, Uniform = 2, Vertex = 3, FaceVarying = 4 }

    [StructLayout(LayoutKind.Sequential)]
    public struct UsdMaterialData
    {
        public float Red, Green, Blue, Alpha, Metallic, Roughness;
        public uint UnsupportedFeatures;
    }

    /// <summary>Copied mesh data, independent of the stage lifetime. No native allocation is retained.</summary>
    public sealed class UsdMeshData
    {
        public float[] Points, Normals, Uvs;
        public int[] FaceCounts, Indices, FaceMaterials;
        public UsdInterpolation NormalInterpolation, UvInterpolation;
        public UsdMaterialData[] Materials;
        /// <summary>USD row-vector matrix, row-major.</summary>
        public double[] WorldTransform;
        public bool LeftHanded, DoubleSided, SubdivisionControlCage, Visible;
    }

    public sealed partial class UsdStage
    {
        public void GetMetrics(out double metersPerUnit, out bool zUp)
        {
            uint value;
            NativeMethods.Check(NativeMethods.IcosaUsd_GetStageMetrics(Handle, out metersPerUnit, out value));
            zUp = value != 0;
        }

        public void SetMetrics(double metersPerUnit, bool zUp) =>
            NativeMethods.Check(NativeMethods.IcosaUsd_SetStageMetrics(Handle, metersPerUnit, zUp ? 1u : 0u));

        /// <summary>Author one default-time USD row-major transform, replacing the existing xform order.</summary>
        public void SetTransform(string path, double[] matrix)
        {
            if (matrix == null || matrix.Length != 16) throw new ArgumentException("Expected a 16-element USD matrix.", nameof(matrix));
            NativeMethods.Check(NativeMethods.IcosaUsd_SetTransform(Handle, NativeMethods.Utf8(path), matrix, 16));
        }

        public UsdMeshData ReadMesh(string path, double time = double.NaN)
        {
            ulong snapshot;
            NativeMeshInfo info;
            NativeMethods.Check(NativeMethods.IcosaUsd_ReadMesh(Handle, NativeMethods.Utf8(path), time, out snapshot, out info));
            try
            {
                var mesh = new UsdMeshData
                {
                    Points = ReadFloats(snapshot, 0, checked(info.PointCount * 3)),
                    Normals = ReadFloats(snapshot, 1, checked(info.NormalCount * 3)),
                    Uvs = ReadFloats(snapshot, 2, checked(info.UvCount * 2)),
                    FaceCounts = ReadInts(snapshot, 0, info.FaceCount),
                    Indices = ReadInts(snapshot, 1, info.CornerCount),
                    FaceMaterials = ReadInts(snapshot, 2, info.FaceCount),
                    NormalInterpolation = (UsdInterpolation)info.NormalInterpolation,
                    UvInterpolation = (UsdInterpolation)info.UvInterpolation,
                    Materials = new UsdMaterialData[checked((int)info.MaterialCount)],
                    WorldTransform = new double[16],
                    LeftHanded = (info.Flags & 1) != 0, DoubleSided = (info.Flags & 2) != 0,
                    SubdivisionControlCage = (info.Flags & 4) != 0, Visible = (info.Flags & 8) != 0
                };
                NativeMethods.Check(NativeMethods.IcosaUsd_MeshGetTransform(snapshot, mesh.WorldTransform, 16));
                for (uint i = 0; i < info.MaterialCount; i++)
                    NativeMethods.Check(NativeMethods.IcosaUsd_MeshGetMaterial(snapshot, i, out mesh.Materials[i]));
                return mesh;
            }
            finally { NativeMethods.Check(NativeMethods.IcosaUsd_CloseMesh(snapshot)); }
        }

        private static float[] ReadFloats(ulong snapshot, uint channel, uint count)
        {
            var data = new float[checked((int)count)];
            uint actual;
            NativeMethods.Check(NativeMethods.IcosaUsd_MeshCopyFloats(snapshot, channel, data, count, out actual));
            if (actual != count) throw new InvalidOperationException("Native mesh float count mismatch.");
            return data;
        }

        private static int[] ReadInts(ulong snapshot, uint channel, uint count)
        {
            var data = new int[checked((int)count)];
            uint actual;
            NativeMethods.Check(NativeMethods.IcosaUsd_MeshCopyInts(snapshot, channel, data, count, out actual));
            if (actual != count) throw new InvalidOperationException("Native mesh integer count mismatch.");
            return data;
        }

        public void WriteMesh(string path, UsdMeshData mesh)
        {
            if (mesh == null || mesh.Points == null || mesh.FaceCounts == null || mesh.Indices == null)
                throw new ArgumentException("Mesh points and topology are required.", nameof(mesh));
            if (mesh.Points.Length % 3 != 0 || (mesh.Normals != null && mesh.Normals.Length % 3 != 0) ||
                (mesh.Uvs != null && mesh.Uvs.Length % 2 != 0))
                throw new ArgumentException("Mesh vector buffers have invalid dimensions.", nameof(mesh));
            NativeMethods.Check(NativeMethods.IcosaUsd_WriteMesh(Handle, NativeMethods.Utf8(path),
                mesh.Points, (uint)(mesh.Points.Length / 3), mesh.FaceCounts, (uint)mesh.FaceCounts.Length,
                mesh.Indices, (uint)mesh.Indices.Length, mesh.Normals, (uint)((mesh.Normals?.Length ?? 0) / 3),
                (uint)mesh.NormalInterpolation, mesh.Uvs, (uint)((mesh.Uvs?.Length ?? 0) / 2), (uint)mesh.UvInterpolation,
                (mesh.LeftHanded ? 1u : 0u) | (mesh.DoubleSided ? 2u : 0u)));
        }

        public void WriteMaterial(string path, UsdMaterialData material) =>
            NativeMethods.Check(NativeMethods.IcosaUsd_WriteMaterial(Handle, NativeMethods.Utf8(path), ref material));

        public void BindMaterial(string primPath, string materialPath, int[] faces = null) =>
            NativeMethods.Check(NativeMethods.IcosaUsd_BindMaterial(Handle, NativeMethods.Utf8(primPath),
                NativeMethods.Utf8(materialPath), faces, (uint)(faces?.Length ?? 0)));
    }
}
