using System;
using System.Collections.Generic;
using UnityEngine;

namespace F4PhantomMod
{
    internal static class F4SourceFaces
    {
        internal static bool Contains(int[] ranges, int triangle)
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

        internal static Mesh Extract(Mesh source, int[] ranges, Vector3 pivot, string name, int expected)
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

            int triCount = triangles.Length / 3;
            for (int i = 0; i < triCount; i++)
            {
                if (!Contains(ranges, i))
                {
                    continue;
                }
                for (int j = 0; j < 3; j++)
                {
                    int srcIdx = triangles[i * 3 + j];
                    if (!remap.TryGetValue(srcIdx, out int dstIdx))
                    {
                        dstIdx = outVerts.Count;
                        remap.Add(srcIdx, dstIdx);
                        outVerts.Add(vertices[srcIdx] - pivot);
                        outNormals.Add(normals[srcIdx]);
                        outUv.Add(uv[srcIdx]);
                        outTangents.Add(tangents[srcIdx]);
                    }
                    outTris.Add(dstIdx);
                }
            }

            if (outTris.Count != expected * 3)
            {
                throw new InvalidOperationException("Incomplete mesh partition: " + name);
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
