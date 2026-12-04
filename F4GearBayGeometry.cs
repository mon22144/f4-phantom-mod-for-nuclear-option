using System;
using System.Linq;
using UnityEngine;

namespace F4PhantomMod
{
    internal static class F4GearBayGeometry
    {
        internal static bool IsOriginalRoof(int face)
        {
            if ((face < 15277 || face > 15304) &&
                (face < 15309 || face > 15336) &&
                (face < 15342 || face > 15345) &&
                face != 15360)
            {
                return face == 15361;
            }
            return true;
        }

        internal static Mesh AddRoof(Mesh shell, Mesh roof)
        {
            return AddPatch(shell, roof, 5583);
        }

        internal static Mesh AddPatch(Mesh shell, Mesh roof, int expectedFaces)
        {
            if (shell == null || roof == null || roof.triangles.Length != expectedFaces * 3)
            {
                throw new InvalidOperationException(
                    $"Audited gear-bay patch is missing or mismatched (expected {expectedFaces} faces, got {(roof != null ? roof.triangles.Length / 3 : -1)})");
            }
            int offset = shell.vertexCount;
            var merged = new Mesh
            {
                name = shell.name,
                indexFormat = (shell.vertexCount + roof.vertexCount > 65000)
                    ? UnityEngine.Rendering.IndexFormat.UInt32
                    : shell.indexFormat,
                vertices = shell.vertices.Concat(roof.vertices).ToArray(),
                normals = shell.normals.Concat(roof.normals).ToArray(),
                tangents = shell.tangents.Concat(roof.tangents).ToArray(),
                uv = shell.uv.Concat(roof.uv).ToArray(),
                triangles = shell.triangles.Concat(roof.triangles.Select(i => i + offset)).ToArray()
            };
            merged.RecalculateBounds();
            return merged;
        }
    }
}
