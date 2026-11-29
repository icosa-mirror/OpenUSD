// SPDX-License-Identifier: Apache-2.0
using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace Icosa.OpenUsd.Unity
{
    internal static class PolygonTriangulation
    {
        // Import-time ear clipping, preserving face-corner attributes. Typical faces have 3-4 corners.
        internal static List<int> Triangulate(Vector3[] vertices, int start, int count)
        {
            if (count < 3) throw new InvalidDataException("A polygon needs at least three corners.");
            var normal = Vector3.zero;
            for (int i = 0; i < count; i++)
            {
                var a = vertices[start + i]; var b = vertices[start + (i + 1) % count];
                normal += new Vector3((a.y - b.y) * (a.z + b.z), (a.z - b.z) * (a.x + b.x), (a.x - b.x) * (a.y + b.y));
            }
            int drop = Mathf.Abs(normal.x) > Mathf.Abs(normal.y) ? 0 : 1;
            if (Mathf.Abs(normal.z) > Mathf.Abs(normal[drop])) drop = 2;
            var projected = new Vector2[count];
            var remaining = new List<int>(count);
            double area = 0;
            Vector2 minimum = new Vector2(float.PositiveInfinity, float.PositiveInfinity), maximum = -minimum;
            for (int i = 0; i < count; i++)
            {
                var p = vertices[start + i];
                projected[i] = drop == 0 ? new Vector2(p.y, p.z) : drop == 1 ? new Vector2(p.x, p.z) : new Vector2(p.x, p.y);
                minimum = Vector2.Min(minimum, projected[i]); maximum = Vector2.Max(maximum, projected[i]);
                remaining.Add(i);
            }
            for (int i = 0; i < count; i++) area += Cross(projected[i], projected[(i + 1) % count]);
            double epsilon = (maximum - minimum).sqrMagnitude * 1e-10;
            if (Math.Abs(area) <= epsilon) throw new InvalidDataException("Degenerate polygon has no projected area.");
            double sign = area < 0 ? -1 : 1;
            var result = new List<int>((count - 2) * 3);
            while (remaining.Count > 3)
            {
                bool clipped = false;
                for (int i = 0; i < remaining.Count; i++)
                {
                    int a = remaining[(i + remaining.Count - 1) % remaining.Count], b = remaining[i], c = remaining[(i + 1) % remaining.Count];
                    if (Cross(projected[b] - projected[a], projected[c] - projected[b]) * sign <= epsilon) continue;
                    bool contains = false;
                    foreach (int test in remaining)
                    {
                        if (test == a || test == b || test == c) continue;
                        if (Cross(projected[b] - projected[a], projected[test] - projected[a]) * sign >= -epsilon &&
                            Cross(projected[c] - projected[b], projected[test] - projected[b]) * sign >= -epsilon &&
                            Cross(projected[a] - projected[c], projected[test] - projected[c]) * sign >= -epsilon)
                        { contains = true; break; }
                    }
                    if (contains) continue;
                    result.Add(start + a); result.Add(start + b); result.Add(start + c);
                    remaining.RemoveAt(i);
                    clipped = true;
                    break;
                }
                if (!clipped) throw new InvalidDataException("Polygon is self-intersecting or cannot be triangulated without degeneracy.");
            }
            if (Cross(projected[remaining[1]] - projected[remaining[0]], projected[remaining[2]] - projected[remaining[1]]) * sign <= epsilon)
                throw new InvalidDataException("Polygon triangulation ended with a degenerate face.");
            foreach (int index in remaining) result.Add(start + index);
            return result;
        }

        private static double Cross(Vector2 a, Vector2 b) => (double)a.x * b.y - (double)a.y * b.x;
    }
}
