using System;
using System.Collections.Generic;
using UnityEngine;

namespace F4PhantomMod
{
    internal static class F4SlatGeometry
    {
        private const int BaseAuditedTriangles = 32534;

        internal static readonly Mesh[] Meshes = new Mesh[10];
        internal static readonly Vector3[] Pivots = new Vector3[10];
        internal static readonly Quaternion[] RestRotations = new Quaternion[10];
        internal static readonly float[] LinkLengths = new float[6];
        internal static readonly Vector3[] Pins = new Vector3[6];

        internal static readonly string[] Names = new string[10]
        {
            "MainLeft", "MainRight", "OuterLeft", "OuterRight",
            "LinkLeft0", "LinkLeft1", "LinkLeft2",
            "LinkRight0", "LinkRight1", "LinkRight2"
        };

        internal static readonly int[] LinkLeft0 = new int[16]
        {
            32, 33, 596, 597, 1896, 1953, 6074, 6109, 6437, 6540,
            11984, 11987, 12168, 12215, 16089, 16116
        };

        internal static readonly int[] LinkLeft1 = new int[24]
        {
            34, 35, 598, 599, 1884, 1895, 1954, 1973, 6113, 6148,
            6375, 6436, 6541, 6616, 12002, 12005, 12104, 12119, 12152, 12167,
            12216, 12223, 16134, 16161
        };

        internal static readonly int[] LinkLeft2 = new int[22]
        {
            36, 37, 600, 601, 1858, 1883, 1974, 1993, 6152, 6175,
            6327, 6374, 6617, 6688, 12006, 12021, 12120, 12151, 12224, 12235,
            16162, 16189
        };

        internal static readonly int[] MainLeft = new int[14]
        {
            590, 595, 1855, 1857, 3300, 3307, 6320, 6326, 12079, 12103,
            16291, 16301, 22312, 22323
        };

        internal static readonly int[] OuterLeft = new int[14]
        {
            0, 5, 312, 315, 318, 319, 1484, 1508, 1512, 1515,
            5578, 5583, 5593, 5599
        };

        internal static readonly int[] LinkRight0 = new int[16]
        {
            38, 39, 608, 609, 2026, 2060, 6193, 6228, 6823, 6949,
            12041, 12044, 12325, 12372, 16190, 16217
        };

        internal static readonly int[] LinkRight1 = new int[22]
        {
            40, 41, 610, 611, 2014, 2025, 6229, 6264, 6761, 6822,
            6950, 7045, 12059, 12062, 12261, 12276, 12309, 12324, 12373, 12380,
            16235, 16262
        };

        internal static readonly int[] LinkRight2 = new int[20]
        {
            42, 43, 612, 613, 2002, 2013, 6279, 6302, 6699, 6760,
            7046, 7137, 12063, 12078, 12277, 12308, 12381, 12392, 16263, 16290
        };

        internal static readonly int[] MainRight = new int[12]
        {
            602, 607, 1994, 2001, 6689, 6698, 12236, 12260, 16302, 16312,
            22287, 22298
        };

        internal static readonly int[] OuterRight = new int[14]
        {
            8, 13, 370, 373, 376, 377, 1544, 1563, 1567, 1573,
            5644, 5654, 5664, 5667
        };

        private static readonly int[][] Selection = new int[10][]
        {
            MainLeft, MainRight, OuterLeft, OuterRight,
            LinkLeft0, LinkLeft1, LinkLeft2,
            LinkRight0, LinkRight1, LinkRight2
        };

        private static bool Contains(int[] ranges, int triangle)
        {
            for (int i = 0; i < ranges.Length; i += 2)
            {
                if (triangle >= ranges[i] && triangle <= ranges[i + 1])
                {
                    return true;
                }
            }
            return false;
        }

        internal static bool IsMovingTriangle(int triangle)
        {
            if (triangle < 0 || triangle >= BaseAuditedTriangles)
            {
                return false;
            }
            for (int i = 0; i < Selection.Length; i++)
            {
                if (Contains(Selection[i], triangle))
                {
                    return true;
                }
            }
            return false;
        }

        internal static Vector3 Axis(int side, bool outer)
        {
            if (!outer)
            {
                return new Vector3(1f, -side * 0.044f, -side * 1.174f).normalized;
            }
            return new Vector3(1f, side * 0.23f, -side * 1.526f).normalized;
        }

        internal static Quaternion Rotation(int side, bool outer, float amount)
        {
            if (!outer)
            {
                return Quaternion.identity;
            }
            return Quaternion.AngleAxis(24f * amount, Axis(side, outer: true));
        }

        internal static Vector3 Translation(bool outer, float amount)
        {
            if (!outer)
            {
                return new Vector3(
                    0f,
                    0.08f * Mathf.Sin(amount * Mathf.PI * 0.5f),
                    0.16f * (1f - Mathf.Cos(amount * Mathf.PI * 0.5f)));
            }
            return Vector3.zero;
        }

        internal static void Prepare(Mesh source)
        {
            if (Meshes[0] != null)
            {
                return;
            }
            if (source == null || source.triangles.Length < BaseAuditedTriangles * 3)
            {
                throw new InvalidOperationException("Slat split requires the audited F-4 OBJ.");
            }

            for (int i = 0; i < 4; i++)
            {
                bool outer = i >= 2;
                int side = (i % 2 != 0) ? 1 : -1;
                Pivots[i] = outer
                    ? new Vector3(side * 4.09776f, -0.0083f, -0.34653f)
                    : new Vector3(side * 3.22f, 0.05f, -0.44f);
                RestRotations[i] = Quaternion.identity;
            }

            float[] linkStations = new float[3] { 2.71f, 3.18f, 3.815f };
            for (int j = 0; j < 6; j++)
            {
                int side = (j >= 3) ? 1 : -1;
                float x = linkStations[j % 3];
                Pivots[j + 4] = new Vector3(side * x, -0.08f, 3.34f - 1.174f * x);
                Pins[j] = new Vector3(side * x, 0f, 3.64f - 1.174f * x);
                Vector3 span = Pins[j] - Pivots[j + 4];
                LinkLengths[j] = span.magnitude;
                RestRotations[j + 4] = Quaternion.LookRotation(span, Vector3.up);
            }

            for (int k = 0; k < 10; k++)
            {
                int expected = (k < 2) ? 72 : ((k < 4) ? 54 : 282);
                Meshes[k] = Extract(source, Selection[k], Pivots[k], RestRotations[k], "F4E_Slat_" + Names[k], expected);
            }
        }

        private static Mesh Extract(Mesh source, int[] ranges, Vector3 pivot, Quaternion orientation, string name, int expected)
        {
            Vector3[] vertices = source.vertices;
            Vector3[] normals = source.normals;
            Vector2[] uv = source.uv;
            Vector4[] tangents = source.tangents;
            int[] triangles = source.triangles;

            var remap = new Dictionary<int, int>();
            var outVerts = new List<Vector3>();
            var outNormals = new List<Vector3>();
            var outUv = new List<Vector2>();
            var outTangents = new List<Vector4>();
            var outTris = new List<int>();

            Quaternion invOrient = Quaternion.Inverse(orientation);
            int maxTri = Mathf.Min(triangles.Length / 3, BaseAuditedTriangles);

            for (int i = 0; i < maxTri; i++)
            {
                if (!Contains(ranges, i))
                {
                    continue;
                }
                bool flip = name == "F4E_Slat_MainLeft" && i >= 3300 && i <= 3307;
                for (int j = 0; j < 3; j++)
                {
                    int srcIdx = triangles[i * 3 + ((flip && j > 0) ? (3 - j) : j)];
                    int key = flip ? ~srcIdx : srcIdx;
                    if (!remap.TryGetValue(key, out int dstIdx))
                    {
                        dstIdx = outVerts.Count;
                        remap.Add(key, dstIdx);
                        outVerts.Add(invOrient * (vertices[srcIdx] - pivot));
                        outNormals.Add(invOrient * normals[srcIdx] * (flip ? -1f : 1f));
                        outUv.Add(uv[srcIdx]);
                        Vector4 t = tangents[srcIdx];
                        Vector3 rotT = invOrient * new Vector3(t.x, t.y, t.z);
                        outTangents.Add(new Vector4(rotT.x, rotT.y, rotT.z, t.w * (flip ? -1f : 1f)));
                    }
                    outTris.Add(dstIdx);
                }
            }

            if (outTris.Count != expected * 3)
            {
                throw new InvalidOperationException($"Incomplete slat partition: {name} ({outTris.Count / 3}/{expected})");
            }

            var mesh = new Mesh { name = name };
            mesh.SetVertices(outVerts);
            mesh.SetNormals(outNormals);
            mesh.SetUVs(0, outUv);
            mesh.SetTangents(outTangents);
            mesh.SetTriangles(outTris, 0);
            mesh.RecalculateBounds();
            return mesh;
        }
    }
}
