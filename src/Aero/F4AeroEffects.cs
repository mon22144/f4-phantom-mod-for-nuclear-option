using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering;

namespace F4PhantomMod
{
    public static partial class F4Loader
    {
        // =========================================================================
        // 1. BELLY AUXILIARY BLOW-IN DOORS (Carved EngineAft Cutouts + Hinged Doors + Plenum)
        // =========================================================================

        private struct RectXZ
        {
            public float minX, maxX, minZ, maxZ;
            public bool Contains(float x, float z, float eps = 1e-4f) =>
                x >= minX - eps && x <= maxX + eps && z >= minZ - eps && z <= maxZ + eps;
        }

        private struct ClipVert
        {
            public Vector3 pos;
            public Vector3 norm;
            public Vector4 tang;
            public Vector2 uv;

            public static ClipVert Lerp(in ClipVert a, in ClipVert b, float t)
            {
                Vector3 n = Vector3.Lerp(a.norm, b.norm, t);
                if (n.sqrMagnitude > 1e-8f) n.Normalize();
                Vector4 tg = Vector4.Lerp(a.tang, b.tang, t);
                Vector3 tg3 = new Vector3(tg.x, tg.y, tg.z);
                if (tg3.sqrMagnitude > 1e-8f) tg3.Normalize();
                return new ClipVert
                {
                    pos = Vector3.Lerp(a.pos, b.pos, t),
                    norm = n,
                    tang = new Vector4(tg3.x, tg3.y, tg3.z, a.tang.w >= 0f ? 1f : -1f),
                    uv = Vector2.Lerp(a.uv, b.uv, t)
                };
            }
        }

        internal static readonly float[] AuxDoorXStops = { 0.36f, 0.51f, 0.66f };
        internal static readonly float[] AuxDoorZStops = { -2.74f, -3.02f, -3.30f, -3.56f, -3.84f, -4.12f };
        internal static readonly float[,] AuxBellyYTable =
        {
            { -0.22269f, -0.24040f, -0.25153f }, // z = -2.74
            { -0.22658f, -0.24960f, -0.25877f }, // z = -3.02
            { -0.23120f, -0.25497f, -0.26396f }, // z = -3.30
            { -0.23102f, -0.25654f, -0.26703f }, // z = -3.56
            { -0.22561f, -0.25545f, -0.27275f }, // z = -3.84
            { -0.22000f, -0.25614f, -0.27846f }  // z = -4.12
        };

        internal static float SampleBellyY(float absX, float z)
        {
            float fx = Mathf.Clamp((absX - 0.36f) / 0.15f, 0f, 2f);
            int ix = Mathf.Min(1, Mathf.FloorToInt(fx));
            float tx = fx - ix;

            int iz = 0;
            for (int k = 0; k < AuxDoorZStops.Length - 2; k++)
            {
                if (z < AuxDoorZStops[k + 1]) iz = k + 1;
            }
            float z0 = AuxDoorZStops[iz];
            float z1 = AuxDoorZStops[iz + 1];
            float tz = Mathf.Clamp01((z0 - z) / Mathf.Max(0.01f, z0 - z1));

            float y00 = AuxBellyYTable[iz, ix];
            float y10 = AuxBellyYTable[iz, ix + 1];
            float y01 = AuxBellyYTable[iz + 1, ix];
            float y11 = AuxBellyYTable[iz + 1, ix + 1];
            return Mathf.Lerp(Mathf.Lerp(y00, y10, tx), Mathf.Lerp(y01, y11, tx), tz);
        }

        internal static Vector2 SampleBellyUV(int sideSign, float absX, float z)
        {
            float fx = Mathf.Clamp((absX - 0.36f) / 0.30f, 0f, 1f);
            float u = sideSign > 0
                ? Mathf.Lerp(0.7266f, 0.7403f, fx)
                : Mathf.Lerp(0.6933f, 0.6795f, fx);
            float v = 0.6347f - 0.04528f * z;
            return new Vector2(u, v);
        }

        internal static Vector3 GetAuxDoorPivot(int sideSign, bool isAft)
        {
            float zHinge = isAft ? -3.56f : -2.74f;
            return new Vector3(sideSign * 0.51f, SampleBellyY(0.51f, zHinge), zHinge);
        }

        /// <summary>
        /// Sutherland-Hodgman clips downward-facing EngineAftLeft/Right belly triangles against the
        /// two auxiliary blow-in door cutouts so open doors expose an actual recessed plenum cavity.
        /// </summary>
        internal static void CarveBellyAuxDoorsFromZone(
            string zoneName,
            List<Vector3> verts,
            List<Vector3> norms,
            List<Vector4> tangs,
            List<Vector2> uvs,
            List<int> tris,
            bool hasNorms,
            bool hasTangs,
            bool hasUvs)
        {
            if (zoneName != "EngineAftLeft" && zoneName != "EngineAftRight")
                return;

            int sideSign = zoneName == "EngineAftLeft" ? -1 : 1;
            float minX = sideSign < 0 ? -0.66f : 0.36f;
            float maxX = sideSign < 0 ? -0.36f : 0.66f;
            RectXZ[] holes = new RectXZ[]
            {
                new RectXZ { minX = minX, maxX = maxX, minZ = -3.30f, maxZ = -2.74f },
                new RectXZ { minX = minX, maxX = maxX, minZ = -4.12f, maxZ = -3.56f }
            };

            var outTris = new List<int>(tris.Count + 128);
            var poly = new List<ClipVert>(12);
            var nextPoly = new List<ClipVert>(12);
            var survivingPolys = new List<List<ClipVert>>(8);
            var workOutside = new List<List<ClipVert>>(8);

            for (int t = 0; t < tris.Count; t += 3)
            {
                int i0 = tris[t], i1 = tris[t + 1], i2 = tris[t + 2];
                Vector3 v0 = verts[i0], v1 = verts[i1], v2 = verts[i2];

                float triMaxY = Mathf.Max(v0.y, Mathf.Max(v1.y, v2.y));
                if (triMaxY > -0.10f)
                {
                    outTris.Add(i0); outTris.Add(i1); outTris.Add(i2);
                    continue;
                }

                float triMinX = Mathf.Min(v0.x, Mathf.Min(v1.x, v2.x));
                float triMaxX = Mathf.Max(v0.x, Mathf.Max(v1.x, v2.x));
                float triMinZ = Mathf.Min(v0.z, Mathf.Min(v1.z, v2.z));
                float triMaxZ = Mathf.Max(v0.z, Mathf.Max(v1.z, v2.z));

                bool overlapsAny = false;
                for (int h = 0; h < holes.Length; h++)
                {
                    if (triMaxX >= holes[h].minX - 1e-4f && triMinX <= holes[h].maxX + 1e-4f &&
                        triMaxZ >= holes[h].minZ - 1e-4f && triMinZ <= holes[h].maxZ + 1e-4f)
                    {
                        overlapsAny = true;
                        break;
                    }
                }
                if (!overlapsAny)
                {
                    outTris.Add(i0); outTris.Add(i1); outTris.Add(i2);
                    continue;
                }

                Vector3 geoNorm = Vector3.Cross(v1 - v0, v2 - v0);
                if (geoNorm.y >= -0.25f * geoNorm.magnitude)
                {
                    outTris.Add(i0); outTris.Add(i1); outTris.Add(i2);
                    continue;
                }

                poly.Clear();
                poly.Add(MakeClipVert(i0, verts, norms, tangs, uvs, hasNorms, hasTangs, hasUvs));
                poly.Add(MakeClipVert(i1, verts, norms, tangs, uvs, hasNorms, hasTangs, hasUvs));
                poly.Add(MakeClipVert(i2, verts, norms, tangs, uvs, hasNorms, hasTangs, hasUvs));

                survivingPolys.Clear();
                survivingPolys.Add(new List<ClipVert>(poly));

                for (int h = 0; h < holes.Length; h++)
                {
                    workOutside.Clear();
                    for (int p = 0; p < survivingPolys.Count; p++)
                    {
                        SubtractRectXZ(survivingPolys[p], holes[h], workOutside, nextPoly);
                    }
                    survivingPolys.Clear();
                    for (int w = 0; w < workOutside.Count; w++)
                        survivingPolys.Add(workOutside[w]);
                }

                for (int p = 0; p < survivingPolys.Count; p++)
                {
                    List<ClipVert> sp = survivingPolys[p];
                    if (sp.Count < 3) continue;
                    int baseIdx = verts.Count;
                    for (int k = 0; k < sp.Count; k++)
                    {
                        verts.Add(sp[k].pos);
                        if (hasNorms) norms.Add(sp[k].norm);
                        if (hasTangs) tangs.Add(sp[k].tang);
                        if (hasUvs) uvs.Add(sp[k].uv);
                    }
                    for (int k = 1; k < sp.Count - 1; k++)
                    {
                        Vector3 a = sp[0].pos, b = sp[k].pos, c = sp[k + 1].pos;
                        if (Vector3.Cross(b - a, c - a).sqrMagnitude > 1e-10f)
                        {
                            outTris.Add(baseIdx);
                            outTris.Add(baseIdx + k);
                            outTris.Add(baseIdx + k + 1);
                        }
                    }
                }
            }

            tris.Clear();
            tris.AddRange(outTris);
        }

        private static ClipVert MakeClipVert(
            int idx, List<Vector3> verts, List<Vector3> norms, List<Vector4> tangs, List<Vector2> uvs,
            bool hasNorms, bool hasTangs, bool hasUvs)
        {
            return new ClipVert
            {
                pos = verts[idx],
                norm = hasNorms ? norms[idx] : Vector3.down,
                tang = hasTangs ? tangs[idx] : new Vector4(1f, 0f, 0f, 1f),
                uv = hasUvs ? uvs[idx] : Vector2.zero
            };
        }

        private static void SubtractRectXZ(List<ClipVert> input, RectXZ rect, List<List<ClipVert>> outOutside, List<ClipVert> scratch)
        {
            if (input.Count < 3) return;
            var inside = new List<ClipVert>(input);

            // Split cleanly against the 4 half-planes of rect: x >= minX, x <= maxX, z >= minZ, z <= maxZ
            SplitPolyHalfPlane(inside, v => v.pos.x - rect.minX, out List<ClipVert> outPiece, out List<ClipVert> inPiece, scratch);
            if (outPiece.Count >= 3) outOutside.Add(outPiece);
            if (inPiece.Count < 3) return;
            inside = inPiece;

            SplitPolyHalfPlane(inside, v => rect.maxX - v.pos.x, out outPiece, out inPiece, scratch);
            if (outPiece.Count >= 3) outOutside.Add(outPiece);
            if (inPiece.Count < 3) return;
            inside = inPiece;

            SplitPolyHalfPlane(inside, v => v.pos.z - rect.minZ, out outPiece, out inPiece, scratch);
            if (outPiece.Count >= 3) outOutside.Add(outPiece);
            if (inPiece.Count < 3) return;
            inside = inPiece;

            SplitPolyHalfPlane(inside, v => rect.maxZ - v.pos.z, out outPiece, out _, scratch);
            if (outPiece.Count >= 3) outOutside.Add(outPiece);
            // Any remaining `inPiece` lies completely inside `rect` and is discarded.
        }

        private static void SplitPolyHalfPlane(
            List<ClipVert> poly,
            Func<ClipVert, float> signedDistInside,
            out List<ClipVert> outsideList,
            out List<ClipVert> insideList,
            List<ClipVert> scratch)
        {
            outsideList = new List<ClipVert>(poly.Count + 2);
            insideList = new List<ClipVert>(poly.Count + 2);
            if (poly.Count == 0) return;

            const float eps = 1e-5f;
            ClipVert prev = poly[poly.Count - 1];
            float prevD = signedDistInside(prev);

            for (int i = 0; i < poly.Count; i++)
            {
                ClipVert curr = poly[i];
                float currD = signedDistInside(curr);
                bool prevIn = prevD >= -eps;
                bool currIn = currD >= -eps;
                bool prevOut = prevD <= eps;
                bool currOut = currD <= eps;

                if (prevIn != currIn)
                {
                    float denom = prevD - currD;
                    float t = Mathf.Abs(denom) > 1e-8f ? Mathf.Clamp01(prevD / denom) : 0.5f;
                    ClipVert hit = ClipVert.Lerp(prev, curr, t);
                    outsideList.Add(hit);
                    insideList.Add(hit);
                }

                if (currIn) insideList.Add(curr);
                if (currOut) outsideList.Add(curr);

                prev = curr;
                prevD = currD;
            }

            DedupePoly(outsideList, scratch);
            DedupePoly(insideList, scratch);
        }

        private static void DedupePoly(List<ClipVert> poly, List<ClipVert> scratch)
        {
            if (poly.Count < 3) { poly.Clear(); return; }
            scratch.Clear();
            for (int i = 0; i < poly.Count; i++)
            {
                ClipVert prev = scratch.Count > 0 ? scratch[scratch.Count - 1] : poly[poly.Count - 1];
                if ((poly[i].pos - prev.pos).sqrMagnitude > 1e-10f)
                    scratch.Add(poly[i]);
            }
            poly.Clear();
            if (scratch.Count >= 3)
                poly.AddRange(scratch);
        }

        private static Mesh AuxDoorFwdLMesh, AuxDoorAftLMesh, AuxDoorFwdRMesh, AuxDoorAftRMesh;
        private static Mesh AuxPlenumLMesh, AuxPlenumRMesh;

        internal static void EnsureBellyAuxDoorMeshes()
        {
            if (AuxDoorFwdLMesh != null && AuxDoorAftLMesh != null && AuxDoorFwdRMesh != null && AuxDoorAftRMesh != null &&
                AuxPlenumLMesh != null && AuxPlenumRMesh != null)
                return;

            AuxDoorFwdLMesh = BuildBellyAuxDoorMesh(-1, false);
            AuxDoorAftLMesh = BuildBellyAuxDoorMesh(-1, true);
            AuxDoorFwdRMesh = BuildBellyAuxDoorMesh(1, false);
            AuxDoorAftRMesh = BuildBellyAuxDoorMesh(1, true);
            AuxPlenumLMesh  = BuildBellyAuxPlenumMesh(-1);
            AuxPlenumRMesh  = BuildBellyAuxPlenumMesh(1);
        }

        private static Mesh BuildBellyAuxDoorMesh(int sideSign, bool isAft)
        {
            EnsureBoardingLadderMeshes();
            var bSkin = new CockpitMeshBuilder();
            var bGunmetal = new CockpitMeshBuilder();
            var bAluminum = new CockpitMeshBuilder();
            var bYellow = new CockpitMeshBuilder();
            var bRubber = new CockpitMeshBuilder();

            Vector3 piv = GetAuxDoorPivot(sideSign, isAft);
            float z0 = piv.z;
            float z1 = z0 - 0.56f;
            float xInner = 0.36f, xOuter = 0.66f;
            const int nx = 4, nz = 4;
            const float skinDrop = -0.0015f; // Sit 1.5mm proud of cutout opening edge when flush closed

            Vector3 SkinPt(int ix, int iz, float yOff)
            {
                float tx = (float)ix / nx;
                float tz = (float)iz / nz;
                float absX = Mathf.Lerp(xInner, xOuter, tx);
                float z = Mathf.Lerp(z0, z1, tz);
                float x = sideSign < 0 ? -Mathf.Lerp(xOuter, xInner, tx) : absX;
                float aX = Mathf.Abs(x);
                float y = SampleBellyY(aX, z) + yOff;
                return new Vector3(x, y, z) - piv;
            }

            Vector2 SkinUV(int ix, int iz)
            {
                float tx = (float)ix / nx;
                float tz = (float)iz / nz;
                float absX = sideSign < 0 ? Mathf.Lerp(xOuter, xInner, tx) : Mathf.Lerp(xInner, xOuter, tx);
                float z = Mathf.Lerp(z0, z1, tz);
                return SampleBellyUV(sideSign, absX, z);
            }

            for (int iz = 0; iz < nz; iz++)
            {
                for (int ix = 0; ix < nx; ix++)
                {
                    Vector3 p00 = SkinPt(ix, iz, skinDrop);
                    Vector3 p10 = SkinPt(ix + 1, iz, skinDrop);
                    Vector3 p11 = SkinPt(ix + 1, iz + 1, skinDrop);
                    Vector3 p01 = SkinPt(ix, iz + 1, skinDrop);
                    Vector2 u00 = SkinUV(ix, iz), u10 = SkinUV(ix + 1, iz), u11 = SkinUV(ix + 1, iz + 1), u01 = SkinUV(ix, iz + 1);
                    bSkin.Quad(p00, p01, p11, p10, Vector3.down, u00, u01, u11, u10);

                    // Top inner stiffener pan (+10mm above lower skin)
                    Vector3 t00 = SkinPt(ix, iz, 0.010f);
                    Vector3 t10 = SkinPt(ix + 1, iz, 0.010f);
                    Vector3 t11 = SkinPt(ix + 1, iz + 1, 0.010f);
                    Vector3 t01 = SkinPt(ix, iz + 1, 0.010f);
                    bGunmetal.Quad(t00, t10, t11, t01, Vector3.up, u00, u10, u11, u01);
                }
            }

            // Perimeter thickness walls (front, aft, left, right) in dark gunmetal
            for (int ix = 0; ix < nx; ix++)
            {
                bGunmetal.Quad(SkinPt(ix, 0, skinDrop), SkinPt(ix + 1, 0, skinDrop), SkinPt(ix + 1, 0, 0.010f), SkinPt(ix, 0, 0.010f), Vector3.forward);
                bGunmetal.Quad(SkinPt(ix + 1, nz, skinDrop), SkinPt(ix, nz, skinDrop), SkinPt(ix, nz, 0.010f), SkinPt(ix + 1, nz, 0.010f), Vector3.back);
            }
            for (int iz = 0; iz < nz; iz++)
            {
                bGunmetal.Quad(SkinPt(0, iz + 1, skinDrop), SkinPt(0, iz, skinDrop), SkinPt(0, iz, 0.010f), SkinPt(0, iz + 1, 0.010f), Vector3.left);
                bGunmetal.Quad(SkinPt(nx, iz, skinDrop), SkinPt(nx, iz + 1, skinDrop), SkinPt(nx, iz + 1, 0.010f), SkinPt(nx, iz, 0.010f), Vector3.right);
            }

            // Longitudinal internal Z-ribs + stainless hinge pin barrel + damper spring link
            for (int r = -1; r <= 1; r++)
            {
                float xOff = r * 0.085f;
                bGunmetal.AxisBox(new Vector3(xOff, 0.015f, -0.28f), new Vector3(0.012f, 0.016f, 0.49f));
            }
            bAluminum.CylinderBetween(new Vector3(-0.145f, 0.010f, 0f), new Vector3(0.145f, 0.010f, 0f), 0.008f, 10);
            bAluminum.CylinderBetween(new Vector3(0f, 0.012f, -0.04f), new Vector3(0f, 0.065f, -0.15f), 0.009f, 10);

            string tag = (isAft ? "Aft" : "Fwd") + (sideSign < 0 ? "L" : "R");
            return CombineLadderSubMeshes(
                "F4E_AuxDoor" + tag + "_Mesh",
                (bSkin, 25f),
                (bGunmetal, 0f),
                (bAluminum, 30f),
                (bYellow, 0f),
                (bRubber, 0f));
        }

        private static Mesh BuildBellyAuxPlenumMesh(int sideSign)
        {
            EnsureBoardingLadderMeshes();
            var bEmpty = new CockpitMeshBuilder();
            var bGunmetal = new CockpitMeshBuilder();
            var bAluminum = new CockpitMeshBuilder();
            var bYellow = new CockpitMeshBuilder();
            var bRubber = new CockpitMeshBuilder();

            float xMin = sideSign < 0 ? -0.665f : 0.355f;
            float xMax = sideSign < 0 ? -0.355f : 0.665f;
            float yTop = -0.042f;
            float[] bayZ = { -2.735f, -3.305f, -3.555f, -4.125f };

            for (int bay = 0; bay < 2; bay++)
            {
                float zFront = bayZ[bay * 2];
                float zBack  = bayZ[bay * 2 + 1];
                float zMid   = 0.5f * (zFront + zBack);

                Vector3 flBot = new Vector3(xMin, SampleBellyY(Mathf.Abs(xMin), zFront), zFront);
                Vector3 frBot = new Vector3(xMax, SampleBellyY(Mathf.Abs(xMax), zFront), zFront);
                Vector3 blBot = new Vector3(xMin, SampleBellyY(Mathf.Abs(xMin), zBack), zBack);
                Vector3 brBot = new Vector3(xMax, SampleBellyY(Mathf.Abs(xMax), zBack), zBack);

                Vector3 flTop = new Vector3(xMin, yTop, zFront);
                Vector3 frTop = new Vector3(xMax, yTop, zFront);
                Vector3 blTop = new Vector3(xMin, yTop, zBack);
                Vector3 brTop = new Vector3(xMax, yTop, zBack);

                // Dark bay ceiling + 4 interior framing walls facing inward
                bGunmetal.Quad(flTop, blTop, brTop, frTop, Vector3.down);
                bGunmetal.Quad(flBot, frBot, frTop, flTop, Vector3.back);
                bGunmetal.Quad(brBot, blBot, blTop, brTop, Vector3.forward);
                bGunmetal.Quad(blBot, flBot, flTop, blTop, Vector3.right);
                bGunmetal.Quad(frBot, brBot, brTop, frTop, Vector3.left);

                // Angled internal intake louvers / compressor bypass slats hanging inside the bay ceiling
                float cx = 0.5f * (xMin + xMax);
                for (int v = 0; v < 4; v++)
                {
                    float vz = Mathf.Lerp(zFront - 0.12f, zBack + 0.08f, (float)v / 3f);
                    bAluminum.Box(
                        new Vector3(cx, yTop - 0.016f, vz),
                        Vector3.right * 0.140f,
                        new Vector3(0f, 0.010f, 0.007f),
                        new Vector3(0f, -0.022f, 0.028f));
                }
                bGunmetal.AxisBox(new Vector3(cx, yTop - 0.020f, zMid), new Vector3(0.016f, 0.036f, 0.54f));
            }

            return CombineLadderSubMeshes(
                sideSign < 0 ? "F4E_AuxPlenumL_Mesh" : "F4E_AuxPlenumR_Mesh",
                (bEmpty, 0f),
                (bGunmetal, 0f),
                (bAluminum, 25f),
                (bYellow, 0f),
                (bRubber, 0f));
        }

        // =========================================================================
        // 2. SUPERSONIC VARIABLE INLET RAMPS & BLEED PLENUMS
        // =========================================================================

        private static Mesh InletRampLMesh, InletRampRMesh;
        private static Mesh InletBleedLMesh, InletBleedRMesh;

        internal static Vector3 GetInletRampPivot(int sideSign) => new Vector3(sideSign * 0.942f, 0.470f, 3.600f);

        private static float SplitterWallXLocal(int sideSign, float yLocal) =>
            sideSign * ((0.944f - 0.024f * yLocal) - 0.942f);

        internal static void EnsureInletRampMeshes()
        {
            if (InletRampLMesh != null && InletRampRMesh != null && InletBleedLMesh != null && InletBleedRMesh != null)
                return;

            InletRampLMesh  = BuildInletRampMesh(-1);
            InletRampRMesh  = BuildInletRampMesh(1);
            InletBleedLMesh = BuildInletBleedMesh(-1);
            InletBleedRMesh = BuildInletBleedMesh(1);
        }

        private static Mesh BuildInletRampMesh(int sideSign)
        {
            EnsureBoardingLadderMeshes();
            var bSkin = new CockpitMeshBuilder();
            var bGunmetal = new CockpitMeshBuilder();
            var bAluminum = new CockpitMeshBuilder();
            var bYellow = new CockpitMeshBuilder();
            var bRubber = new CockpitMeshBuilder();

            // Trapezoidal vertical span fits cleanly inside the intake cowl fillets through 13.5 deg sweep
            const float chord = 0.72f;
            float[] zStops = { 0.00f, -0.36f, -chord };
            float[] yLo    = { -0.45f, -0.42f, -0.38f };
            float[] yHi    = {  0.45f,  0.42f,  0.38f };
            float[] outOff = {  0.006f, 0.011f, 0.016f }; // Fixed initial ramp bias proud of splitter wall
            Vector3 outDir = sideSign < 0 ? Vector3.left : Vector3.right;
            Vector3 inDir  = -outDir;

            Vector3 OuterPt(int iz, float tY)
            {
                float y = Mathf.Lerp(yLo[iz], yHi[iz], tY);
                float x = SplitterWallXLocal(sideSign, y) + sideSign * outOff[iz];
                return new Vector3(x, y, zStops[iz]);
            }

            Vector3 InnerPt(int iz, float tY)
            {
                float y = Mathf.Lerp(yLo[iz], yHi[iz], tY);
                float x = SplitterWallXLocal(sideSign, y) + sideSign * (outOff[iz] - 0.009f);
                return new Vector3(x, y, zStops[iz]);
            }

            Vector2 RampUV(int iz, float tY)
            {
                float u = Mathf.Lerp(0.241f, 0.212f, (float)iz / (zStops.Length - 1));
                float v = Mathf.Lerp(0.818f, 0.857f, tY);
                return new Vector2(u, v);
            }

            for (int iz = 0; iz < zStops.Length - 1; iz++)
            {
                Vector3 o00 = OuterPt(iz, 0f),     o01 = OuterPt(iz, 1f);
                Vector3 o10 = OuterPt(iz + 1, 0f), o11 = OuterPt(iz + 1, 1f);
                Vector2 u00 = RampUV(iz, 0f),      u01 = RampUV(iz, 1f);
                Vector2 u10 = RampUV(iz + 1, 0f),  u11 = RampUV(iz + 1, 1f);
                bSkin.Quad(o00, o01, o11, o10, outDir, u00, u01, u11, u10);

                Vector3 i00 = InnerPt(iz, 0f),     i01 = InnerPt(iz, 1f);
                Vector3 i10 = InnerPt(iz + 1, 0f), i11 = InnerPt(iz + 1, 1f);
                bGunmetal.Quad(i00, i10, i11, i01, inDir);

                // Top & bottom beveled panel edges
                bGunmetal.Quad(o01, i01, i11, o11, Vector3.up);
                bGunmetal.Quad(i00, o00, o10, i10, Vector3.down);
            }

            // Forward hinge lip & aft knife-edge trailing seal
            bGunmetal.Quad(InnerPt(0, 0f), OuterPt(0, 0f), OuterPt(0, 1f), InnerPt(0, 1f), Vector3.forward);
            bAluminum.Quad(OuterPt(2, 0f), InnerPt(2, 0f), InnerPt(2, 1f), OuterPt(2, 1f), Vector3.back);

            // Structural backing stiffeners & hinge clevises
            for (int k = -1; k <= 1; k++)
            {
                float yC = k * 0.22f;
                bAluminum.CylinderBetween(
                    new Vector3(sideSign * 0.002f, yC - 0.04f, 0f),
                    new Vector3(sideSign * 0.002f, yC + 0.04f, 0f),
                    0.009f, 8);
                if (k != 0)
                    bGunmetal.AxisBox(new Vector3(sideSign * 0.003f, yC, -0.36f), new Vector3(0.010f, 0.022f, 0.56f));
            }

            return CombineLadderSubMeshes(
                sideSign < 0 ? "F4E_InletRampL_Mesh" : "F4E_InletRampR_Mesh",
                (bSkin, 15f),
                (bGunmetal, 0f),
                (bAluminum, 25f),
                (bYellow, 0f),
                (bRubber, 0f));
        }

        private static Mesh BuildInletBleedMesh(int sideSign)
        {
            EnsureBoardingLadderMeshes();
            var bEmpty = new CockpitMeshBuilder();
            var bGunmetal = new CockpitMeshBuilder();
            var bAluminum = new CockpitMeshBuilder();
            var bYellow = new CockpitMeshBuilder();
            var bRubber = new CockpitMeshBuilder();

            Vector3 outDir = sideSign < 0 ? Vector3.left : Vector3.right;

            // Dark perforated boundary-layer bleed plate & frame anchored to the splitter wall behind the ramp
            for (int iz = 0; iz < 2; iz++)
            {
                float zF = iz == 0 ? -0.05f : -0.37f;
                float zB = iz == 0 ? -0.35f : -0.68f;
                Vector3 p00 = new Vector3(SplitterWallXLocal(sideSign, -0.35f) + sideSign * 0.003f, -0.35f, zF);
                Vector3 p01 = new Vector3(SplitterWallXLocal(sideSign,  0.35f) + sideSign * 0.003f,  0.35f, zF);
                Vector3 p11 = new Vector3(SplitterWallXLocal(sideSign,  0.35f) + sideSign * 0.003f,  0.35f, zB);
                Vector3 p10 = new Vector3(SplitterWallXLocal(sideSign, -0.35f) + sideSign * 0.003f, -0.35f, zB);
                bGunmetal.Quad(p00, p01, p11, p10, outDir);
            }

            // Dual hydraulic actuator barrels & silver bleed Louver bars behind ramp trailing edge
            for (int r = -1; r <= 1; r += 2)
            {
                float yA = r * 0.21f;
                float wx = SplitterWallXLocal(sideSign, yA);
                bGunmetal.CylinderBetween(
                    new Vector3(wx - sideSign * 0.01f, yA, -0.18f),
                    new Vector3(wx + sideSign * 0.045f, yA, -0.44f),
                    0.018f, 10);
                bAluminum.CylinderBetween(
                    new Vector3(wx + sideSign * 0.015f, yA, -0.35f),
                    new Vector3(wx + sideSign * 0.115f, yA, -0.56f),
                    0.010f, 8);
            }

            for (int b = 0; b < 7; b++)
            {
                float yL = Mathf.Lerp(-0.30f, 0.30f, (float)b / 6f);
                bAluminum.AxisBox(
                    new Vector3(SplitterWallXLocal(sideSign, yL) + sideSign * 0.006f, yL, -0.52f),
                    new Vector3(0.006f, 0.012f, 0.24f));
            }

            return CombineLadderSubMeshes(
                sideSign < 0 ? "F4E_InletBleedL_Mesh" : "F4E_InletBleedR_Mesh",
                (bEmpty, 0f),
                (bGunmetal, 0f),
                (bAluminum, 25f),
                (bYellow, 0f),
                (bRubber, 0f));
        }

        // =========================================================================
        // 3. STABILATOR & BEAVERTAIL TITANIUM HEAT GLOW
        // =========================================================================

        private static Texture2D HeatGlowTexture;

        private static Mesh StabHeatGlowLMesh, StabHeatGlowRMesh;
        private static readonly Dictionary<string, Mesh> BeavertailHeatGlowMeshes = new Dictionary<string, Mesh>();

        internal static Texture2D GetOrCreateHeatGlowTexture()
        {
            if (HeatGlowTexture != null) return HeatGlowTexture;
            const int W = 64, H = 64;
            var tex = new Texture2D(W, H, TextureFormat.RGBA32, false, false)
            {
                name = "F4Effect_HeatGlowTex",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            var px = new Color32[W * H];
            for (int y = 0; y < H; y++)
            {
                for (int x = 0; x < W; x++)
                {
                    float u = (float)x / (W - 1);
                    float v = (float)y / (H - 1);
                    float subtleGrain = 0.90f + 0.10f * Mathf.Sin(u * 24f) * Mathf.Cos(v * 24f);
                    byte c = (byte)Mathf.Clamp(Mathf.RoundToInt(subtleGrain * 255f), 0, 255);
                    px[y * W + x] = new Color32(c, c, c, 255);
                }
            }
            tex.SetPixels32(px);
            tex.Apply(false, false);
            HeatGlowTexture = tex;
            return tex;
        }

        internal static Material CreateAeroEffectMaterial(string name, Texture2D tex, bool additive, int renderQueue)
        {
            Shader sh = Shader.Find("Universal Render Pipeline/Particles/Unlit")
                ?? Shader.Find("Sprites/Default")
                ?? Shader.Find("Universal Render Pipeline/Unlit");
            var m = new Material(sh) { name = name, renderQueue = renderQueue };

            if (tex != null)
            {
                m.mainTexture = tex;
                if (m.HasProperty("_BaseMap")) m.SetTexture("_BaseMap", tex);
                if (m.HasProperty("_MainTex")) m.SetTexture("_MainTex", tex);
            }
            Color initCol = new Color(1f, 1f, 1f, 0.5f);
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", initCol);
            if (m.HasProperty("_Color")) m.SetColor("_Color", initCol);
            if (m.HasProperty("_Cull")) m.SetFloat("_Cull", 0f);
            if (m.HasProperty("_Surface")) m.SetFloat("_Surface", 1f);
            if (m.HasProperty("_Blend")) m.SetFloat("_Blend", additive ? 2f : 0f);
            if (m.HasProperty("_ZWrite")) m.SetFloat("_ZWrite", 0f);
            if (m.HasProperty("_AlphaClip")) m.SetFloat("_AlphaClip", 0f);
            if (m.HasProperty("_SrcBlend")) m.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
            if (m.HasProperty("_DstBlend")) m.SetInt("_DstBlend", (int)(additive ? BlendMode.One : BlendMode.OneMinusSrcAlpha));
            if (m.HasProperty("_SrcBlendAlpha")) m.SetInt("_SrcBlendAlpha", (int)BlendMode.One);
            if (m.HasProperty("_DstBlendAlpha")) m.SetInt("_DstBlendAlpha", (int)(additive ? BlendMode.One : BlendMode.OneMinusSrcAlpha));
            m.SetOverrideTag("RenderType", "Transparent");
            m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            if (additive) m.EnableKeyword("_BLENDMODE_ADD");
            m.DisableKeyword("_ALPHAPREMULTIPLY_ON");
            return m;
        }

        internal static Mesh GetOrBuildStabHeatGlowMesh(Mesh stabMesh, int sideSign)
        {
            if (sideSign < 0 && StabHeatGlowLMesh != null) return StabHeatGlowLMesh;
            if (sideSign > 0 && StabHeatGlowRMesh != null) return StabHeatGlowRMesh;
            if (stabMesh == null) return null;

            Mesh m = BuildConformalHeatGlowMesh(
                stabMesh,
                sideSign < 0 ? "F4Effect_StabHeatGlowL_Mesh" : "F4Effect_StabHeatGlowR_Mesh",
                (v0, v1, v2, n) =>
                {
                    if (n.y >= -0.18f) return false;
                    float cx = (v0.x + v1.x + v2.x) / 3f;
                    return Mathf.Abs(cx) < 1.35f;
                },
                v =>
                {
                    // Peak heat near inboard J79 exhaust plume impingement beneath stab pivot (±0.35, 1.05, -7.25)
                    float dx = (Mathf.Abs(v.x) - 0.28f) / 0.85f;
                    float dz = (v.z + 0.15f) / 1.10f;
                    float r2 = dx * dx + dz * dz;
                    return Mathf.Exp(-r2 * 1.9f);
                });

            if (sideSign < 0) StabHeatGlowLMesh = m; else StabHeatGlowRMesh = m;
            return m;
        }

        internal static Mesh GetOrBuildBeavertailHeatGlowMesh(string zoneName, Mesh zoneMesh)
        {
            if (zoneMesh == null) return null;
            if (BeavertailHeatGlowMeshes.TryGetValue(zoneName, out Mesh existing) && existing != null)
                return existing;

            Mesh m = BuildConformalHeatGlowMesh(
                zoneMesh,
                "F4Effect_BeavertailGlow_" + zoneName,
                (v0, v1, v2, n) =>
                {
                    Vector3 c = (v0 + v1 + v2) / 3f;
                    return c.z >= -7.45f && c.z <= -4.70f && Mathf.Abs(c.x) <= 0.56f && c.y >= -0.35f && c.y <= 0.82f && n.y < 0.35f;
                },
                v =>
                {
                    // Peak thermal glow directly behind the J79 nozzle exit plane (z = -5.28 .. -6.55) along centerline keel
                    float dz = (v.z + 5.75f) / 1.10f;
                    float dx = (Mathf.Abs(v.x) - 0.10f) / 0.42f;
                    float r2 = dz * dz + dx * dx;
                    return Mathf.Exp(-r2 * 1.45f);
                });

            BeavertailHeatGlowMeshes[zoneName] = m;
            return m;
        }

        private static Mesh BuildConformalHeatGlowMesh(
            Mesh src,
            string meshName,
            Func<Vector3, Vector3, Vector3, Vector3, bool> triFilter,
            Func<Vector3, float> weightEval)
        {
            Vector3[] srcV = src.vertices;
            Vector3[] srcN = src.normals;
            int[] srcT = src.triangles;
            bool hasNorms = srcN != null && srcN.Length == srcV.Length;

            var remap = new Dictionary<int, int>(128);
            var verts = new List<Vector3>(128);
            var norms = new List<Vector3>(128);
            var uvs   = new List<Vector2>(128);
            var cols  = new List<Color>(128);
            var tris  = new List<int>(256);

            for (int t = 0; t < srcT.Length; t += 3)
            {
                int i0 = srcT[t], i1 = srcT[t + 1], i2 = srcT[t + 2];
                Vector3 v0 = srcV[i0], v1 = srcV[i1], v2 = srcV[i2];
                Vector3 nrm = Vector3.Cross(v1 - v0, v2 - v0);
                if (nrm.sqrMagnitude < 1e-10f) continue;
                nrm.Normalize();

                if (!triFilter(v0, v1, v2, nrm)) continue;

                int[] triIdx = { i0, i1, i2 };
                float maxW = 0f;
                int[] mapped = new int[3];
                for (int k = 0; k < 3; k++)
                {
                    int oi = triIdx[k];
                    if (!remap.TryGetValue(oi, out int ni))
                    {
                        Vector3 vn = (hasNorms && srcN[oi].sqrMagnitude > 1e-6f) ? srcN[oi].normalized : nrm;
                        float w = Mathf.Clamp01(weightEval(srcV[oi]));
                        ni = verts.Count;
                        remap[oi] = ni;
                        verts.Add(srcV[oi] + vn * 0.0045f);
                        norms.Add(vn);
                        uvs.Add(new Vector2((srcV[oi].x + 1f) * 0.5f, (srcV[oi].z + 8f) * 0.25f));
                        cols.Add(new Color(1.0f, 0.34f + 0.36f * w, 0.06f + 0.16f * w, w));
                    }
                    mapped[k] = ni;
                    if (cols[ni].a > maxW) maxW = cols[ni].a;
                }
                if (maxW < 0.02f) continue;
                tris.Add(mapped[0]); tris.Add(mapped[1]); tris.Add(mapped[2]);
            }

            if (tris.Count == 0) return null;
            var mesh = new Mesh { name = meshName };
            mesh.SetVertices(verts);
            mesh.SetNormals(norms);
            mesh.SetUVs(0, uvs);
            mesh.SetColors(cols);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateBounds();
            return mesh;
        }

        private static Material SharedHeatGlowMat;

        internal static Material GetOrCreateHeatGlowMat() =>
            SharedHeatGlowMat ?? (SharedHeatGlowMat = CreateAeroEffectMaterial("F4Effect_HeatGlowMat", GetOrCreateHeatGlowTexture(), true, 3140));

        internal static GameObject CreateEffectMeshChild(Transform parent, int layer, string name, Mesh mesh, Material mat)
        {
            if (parent == null || mesh == null) return null;
            var go = new GameObject(name) { layer = layer };
            go.transform.SetParent(parent, false);
            go.transform.localPosition = Vector3.zero;
            go.transform.localRotation = Quaternion.identity;
            go.transform.localScale = Vector3.one;
            var mf = go.AddComponent<MeshFilter>();
            mf.sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = false;
            mr.enabled = false;
            return go;
        }

        internal static void AttachBeavertailABGlowAndLight(GameObject visualRoot, int layer)
        {
            if (visualRoot == null) return;
            var lightGo = new GameObject("F4Effect_ABGlowLight") { layer = layer };
            lightGo.transform.SetParent(visualRoot.transform, false);
            lightGo.transform.localPosition = new Vector3(0f, -0.05f, -6.10f);
            var lt = lightGo.AddComponent<Light>();
            lt.type = LightType.Point;
            lt.color = new Color(1.0f, 0.54f, 0.18f, 1.0f);
            lt.range = 16f;
            lt.intensity = 0f;
            lt.shadows = LightShadows.None;
            lt.enabled = false;
        }

        // =====================================================================
        // 3B. REWORKED J79-GE-17A DUAL-LAYER ENGINE HEAT HAZE (OPTICAL SHIMMER)
        // =====================================================================
        // Replaces the donor Multirole1 HeatDistortion setup (which used massive
        // _DistortionStrengthScaled = 0.20, hard-edged smoke_hard, coarse
        // smoke_normal, and unaligned horizontal stretched billboards that smeared
        // the F-4's drooping anhedral stabilators across the sky).
        //
        // Uses two custom procedural double-tapered thermal ripple normal maps
        // packed in exact URP DXT5nm format (R=255, G=ny, B=ny, A=nx), a silky
        // C2-continuous radial mask, and a dual-layer particle architecture:
        //   Layer 1 (Core): Tight downward-canted (-4.9 deg) J79 exhaust shear shimmer
        //   Layer 2 (Plume): Soft turbulent downstream & buoyant ground-idle thermal wash

        private static Material DonorHeatDistortionMat;
        private static int DonorHeatSortingLayerID;
        private static int DonorHeatSortingOrder;
        private static Texture2D HeatHazeMaskTex;
        private static Texture2D HeatHazeCoreNormalTex;
        private static Texture2D HeatHazePlumeNormalTex;
        private static Material SharedHeatHazeCoreMat;
        private static Material SharedHeatHazePlumeMat;

        internal static void RegisterDonorHeatDistortionRenderer(ParticleSystemRenderer donorPr)
        {
            if (donorPr == null) return;
            if (DonorHeatDistortionMat == null && donorPr.sharedMaterial != null)
            {
                DonorHeatDistortionMat = donorPr.sharedMaterial;
            }
            if (DonorHeatSortingLayerID == 0 && donorPr.sortingLayerID != 0)
            {
                DonorHeatSortingLayerID = donorPr.sortingLayerID;
                DonorHeatSortingOrder = donorPr.sortingOrder;
            }
        }

        private static float Smooth5(float t)
        {
            t = Mathf.Clamp01(t);
            return t * t * t * (t * (t * 6f - 15f) + 10f);
        }

        private static Texture2D GetOrCreateHeatHazeMaskTexture()
        {
            if (HeatHazeMaskTex != null) return HeatHazeMaskTex;

            const int S = 256;
            var tex = new Texture2D(S, S, TextureFormat.RGBA32, true, false)
            {
                name = "F4Effect_HeatHazeMaskTex",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Trilinear
            };

            var px = new Color32[S * S];
            for (int y = 0; y < S; y++)
            {
                float ny = (y + 0.5f) / S * 2f - 1f;
                int row = y * S;
                for (int x = 0; x < S; x++)
                {
                    float nx = (x + 0.5f) / S * 2f - 1f;
                    float r = Mathf.Sqrt(nx * nx + ny * ny);
                    float ang = Mathf.Atan2(ny, nx);

                    // Subtle organic angular variation so overlapping cells never read as mechanical circles
                    float angMod = 1f + 0.055f * Mathf.Sin(ang * 3f + 0.7f) + 0.035f * Mathf.Cos(ang * 5f - 1.15f);
                    float rEff = r * angMod;
                    // Smooth full-strength center plateau (r <= 0.18) with C2-continuous falloff to zero at r = 0.94
                    float a = Smooth5(1f - Mathf.InverseLerp(0.18f, 0.94f, rEff));

                    byte ab = (byte)Mathf.Clamp(Mathf.RoundToInt(a * 255f), 0, 255);
                    px[row + x] = new Color32(255, 255, 255, ab);
                }
            }

            tex.SetPixels32(px);
            tex.Apply(true, true);
            HeatHazeMaskTex = tex;
            return tex;
        }

        private static Texture2D BuildHeatHazeNormalTexture(string texName, bool highFreqCore)
        {
            const int S = 256;
            var heights = new float[S * S];

            // Multi-octave incommensurate turbulent refraction potential field.
            // Core uses finer shear-layer eddies; Plume uses slightly broader convective waves.
            float f1 = highFreqCore ? 3.0f : 2.0f;
            float f2 = highFreqCore ? 6.0f : 4.0f;
            float f3 = highFreqCore ? 11.0f : 8.0f;
            float f4 = highFreqCore ? 17.0f : 13.0f;
            float yStretch = highFreqCore ? 1.15f : 1.35f; // Subtle horizontal thermal wave stratification

            for (int y = 0; y < S; y++)
            {
                float v = (y + 0.5f) / S * Mathf.PI * 2f;
                int row = y * S;
                for (int x = 0; x < S; x++)
                {
                    float u = (x + 0.5f) / S * Mathf.PI * 2f;

                    float h = 0f;
                    h += 0.42f * Mathf.Sin(u * f1 + 0.40f) * Mathf.Cos(v * f1 * yStretch - 0.65f);
                    h += 0.28f * Mathf.Sin((u * 0.78f + v * 0.62f) * f2 + 1.30f) * Mathf.Cos((u * -0.58f + v * 0.81f) * f2 - 0.85f);
                    h += 0.19f * Mathf.Cos((u * 0.91f - v * 0.41f) * f3 + 2.15f) * Mathf.Sin((u * 0.37f + v * 0.93f) * f3 + 0.50f);
                    h += 0.11f * Mathf.Sin((u * 0.55f + v * 0.84f) * f4 - 1.70f) * Mathf.Cos((u * -0.82f + v * 0.57f) * f4 + 2.40f);
                    heights[row + x] = h;
                }
            }

            var px = new Color32[S * S];
            float gradGain = highFreqCore ? 9.5f : 7.0f;

            for (int y = 0; y < S; y++)
            {
                int ym = Mathf.Max(0, y - 1);
                int yp = Mathf.Min(S - 1, y + 1);
                float nyPos = (y + 0.5f) / S * 2f - 1f;
                int row = y * S;

                for (int x = 0; x < S; x++)
                {
                    int xm = Mathf.Max(0, x - 1);
                    int xp = Mathf.Min(S - 1, x + 1);
                    float nxPos = (x + 0.5f) / S * 2f - 1f;
                    float r = Mathf.Sqrt(nxPos * nxPos + nyPos * nyPos);

                    // Double-taper: fade normal perturbation smoothly to zero well inside quad borders
                    // so UV displacement is mathematically zero at every particle edge.
                    float edgeFade = Smooth5(1f - Mathf.InverseLerp(0.45f, 0.92f, r));

                    float gx = (heights[row + xp] - heights[row + xm]) * gradGain * edgeFade;
                    float gy = (heights[yp * S + x] - heights[ym * S + x]) * gradGain * edgeFade;

                    Vector3 n = new Vector3(-gx, -gy, 1f).normalized;
                    byte bx = (byte)Mathf.Clamp(Mathf.RoundToInt((n.x * 0.5f + 0.5f) * 255f), 0, 255);
                    byte by = (byte)Mathf.Clamp(Mathf.RoundToInt((n.y * 0.5f + 0.5f) * 255f), 0, 255);

                    // Match Nuclear Option's URP DXT5nm layout (R=255, G=ny, B=ny, A=nx) so both
                    // UnpackNormalmapRGorAG (x = R*A, y = G) and UnpackNormalAG (x = A, y = G) unpack zero-bias normals!
                    px[row + x] = new Color32(255, by, by, bx);
                }
            }

            var tex = new Texture2D(S, S, TextureFormat.RGBA32, true, true)
            {
                name = texName,
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            tex.SetPixels32(px);
            tex.Apply(true, true);
            return tex;
        }

        private static Material CreateHeatHazeMaterial(string matName, Texture2D normalTex, float initialStrengthScaled)
        {
            Material mat;
            if (DonorHeatDistortionMat != null)
            {
                mat = new Material(DonorHeatDistortionMat) { name = matName };
            }
            else
            {
                Shader sh = Shader.Find("Universal Render Pipeline/Particles/Unlit");
                mat = new Material(sh != null ? sh : Shader.Find("Sprites/Default")) { name = matName };
                // Exact compiled keyword set used by Nuclear Option's HeatDistortion material
                mat.EnableKeyword("_DISTORTION_ON");
                mat.EnableKeyword("_EMISSION");
                mat.EnableKeyword("_NORMALMAP");
                mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                if (mat.HasProperty("_Surface")) mat.SetFloat("_Surface", 1f);
                if (mat.HasProperty("_Blend")) mat.SetFloat("_Blend", 0f);
                if (mat.HasProperty("_SrcBlend")) mat.SetFloat("_SrcBlend", 5f);
                if (mat.HasProperty("_DstBlend")) mat.SetFloat("_DstBlend", 10f);
                if (mat.HasProperty("_ZWrite")) mat.SetFloat("_ZWrite", 0f);
                if (mat.HasProperty("_Cull")) mat.SetFloat("_Cull", 2f);
                if (mat.HasProperty("_DistortionEnabled")) mat.SetFloat("_DistortionEnabled", 1f);
                mat.renderQueue = 2975;
            }

            Texture2D maskTex = GetOrCreateHeatHazeMaskTexture();
            if (mat.HasProperty("_BaseMap"))
            {
                mat.SetTexture("_BaseMap", maskTex);
                mat.SetTextureScale("_BaseMap", Vector2.one);
                mat.SetTextureOffset("_BaseMap", Vector2.zero);
            }
            if (mat.HasProperty("_BumpMap"))
            {
                mat.SetTexture("_BumpMap", normalTex);
                mat.SetTextureScale("_BumpMap", Vector2.one);
                mat.SetTextureOffset("_BumpMap", Vector2.zero);
            }
            if (mat.HasProperty("_BumpScale")) mat.SetFloat("_BumpScale", 1f);
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", Color.white);
            if (mat.HasProperty("_Color")) mat.SetColor("_Color", Color.white);
            if (mat.HasProperty("_DistortionBlend")) mat.SetFloat("_DistortionBlend", 1.0f);
            if (mat.HasProperty("_DistortionEnabled")) mat.SetFloat("_DistortionEnabled", 1.0f);
            if (mat.HasProperty("_DistortionStrength")) mat.SetFloat("_DistortionStrength", initialStrengthScaled * 10f);
            if (mat.HasProperty("_DistortionStrengthScaled")) mat.SetFloat("_DistortionStrengthScaled", initialStrengthScaled);
            mat.renderQueue = 2975;
            return mat;
        }

        internal static Material GetOrCreateHeatHazeCoreMat()
        {
            if (SharedHeatHazeCoreMat != null) return SharedHeatHazeCoreMat;
            if (HeatHazeCoreNormalTex == null)
                HeatHazeCoreNormalTex = BuildHeatHazeNormalTexture("F4Effect_HeatHazeCoreNorm", highFreqCore: true);
            SharedHeatHazeCoreMat = CreateHeatHazeMaterial("F4Effect_HeatHazeCoreMat", HeatHazeCoreNormalTex, 0.036f);
            return SharedHeatHazeCoreMat;
        }

        internal static Material GetOrCreateHeatHazePlumeMat()
        {
            if (SharedHeatHazePlumeMat != null) return SharedHeatHazePlumeMat;
            if (HeatHazePlumeNormalTex == null)
                HeatHazePlumeNormalTex = BuildHeatHazeNormalTexture("F4Effect_HeatHazePlumeNorm", highFreqCore: false);
            SharedHeatHazePlumeMat = CreateHeatHazeMaterial("F4Effect_HeatHazePlumeMat", HeatHazePlumeNormalTex, 0.024f);
            return SharedHeatHazePlumeMat;
        }

        private static void ConfigureDistortionParticleRenderer(ParticleSystemRenderer pr, Material mat, float sortingFudge)
        {
            if (pr == null) return;
            pr.renderMode = ParticleSystemRenderMode.Billboard;
            pr.sharedMaterial = mat;
            pr.shadowCastingMode = ShadowCastingMode.Off;
            pr.receiveShadows = false;
            pr.normalDirection = 0f;
            pr.allowRoll = true;
            pr.enableGPUInstancing = true;
            pr.sortingFudge = sortingFudge;
            if (DonorHeatSortingLayerID != 0)
            {
                pr.sortingLayerID = DonorHeatSortingLayerID;
                pr.sortingOrder = DonorHeatSortingOrder;
            }
            // CRITICAL: URP Particles/Unlit with _NORMALMAP + _DISTORTION_ON transforms tangent-space normals
            // using Normal + Tangent vertex streams (exact match to Nuclear Option's heat_haze_L [0,1,2,3,4]).
            // Without Normal + Tangent streams, normalWS evaluates to (0,0,0) and refraction is completely invisible!
            pr.SetActiveVertexStreams(new List<ParticleSystemVertexStream>
            {
                ParticleSystemVertexStream.Position,
                ParticleSystemVertexStream.Normal,
                ParticleSystemVertexStream.Tangent,
                ParticleSystemVertexStream.Color,
                ParticleSystemVertexStream.UV
            });
        }

        internal static void AttachJ79HeatHazeSystems(
            Transform parent, float sideSign, Vector3 nozzleWorldPos, Quaternion nozzleForwardRot, int layer)
        {
            if (parent == null) return;
            string tag = sideSign < 0f ? "L" : "R";

            // J79 exhaust blasts strictly aft along -nozzleForward (4.9 deg downward cant away from
            // the drooping anhedral stabilators and titanium beavertail!).
            Vector3 exhaustDir = -(nozzleForwardRot * Vector3.forward);
            Vector3 exhaustUp = nozzleForwardRot * Vector3.up;
            Quaternion exhaustRot = Quaternion.LookRotation(exhaustDir, exhaustUp);

            // 1. LAYER 1: Focused J79 High-Velocity Core Shear-Layer Shimmer
            // Starts 0.62m aft of nozzle rim along downward-canted exhaust axis so the nozzle petals,
            // aft fuselage, and anhedral stabilators stay 100% crisp and un-smeared!
            {
                string goName = "F4E_HeatHaze_Core_" + tag;
                Transform old = parent.Find(goName);
                if (old != null) UnityEngine.Object.DestroyImmediate(old.gameObject);

                var go = new GameObject(goName) { layer = layer };
                go.transform.SetParent(parent, false);
                go.transform.position = nozzleWorldPos + exhaustDir * 0.62f;
                go.transform.rotation = exhaustRot;
                go.transform.localScale = Vector3.one;

                var ps = go.AddComponent<ParticleSystem>();
                var main = ps.main;
                main.loop = true;
                main.playOnAwake = false;
                main.simulationSpace = ParticleSystemSimulationSpace.World;
                main.startLifetime = new ParticleSystem.MinMaxCurve(0.36f, 0.56f);
                main.startSpeed = new ParticleSystem.MinMaxCurve(14f, 22f);
                main.startSize = new ParticleSystem.MinMaxCurve(0.62f, 0.84f);
                main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
                main.startColor = new Color(1f, 1f, 1f, 0.72f);
                main.maxParticles = 160;

                var em = ps.emission;
                em.enabled = false;
                em.rateOverTime = 0f;
                em.rateOverDistance = 0f;

                var shape = ps.shape;
                shape.enabled = true;
                shape.shapeType = ParticleSystemShapeType.Cone;
                shape.radius = 0.30f;
                shape.angle = 4.2f;
                shape.length = 0.25f;

                var iv = ps.inheritVelocity;
                iv.enabled = true;
                iv.mode = ParticleSystemInheritVelocityMode.Initial;
                iv.curveMultiplier = 0.30f;

                var force = ps.forceOverLifetime;
                force.enabled = true;
                force.space = ParticleSystemSimulationSpace.World;
                force.x = new ParticleSystem.MinMaxCurve(0f);
                force.y = new ParticleSystem.MinMaxCurve(1.8f);
                force.z = new ParticleSystem.MinMaxCurve(0f);

                var lim = ps.limitVelocityOverLifetime;
                lim.enabled = true;
                lim.dampen = 0.10f;
                lim.limit = new ParticleSystem.MinMaxCurve(18f);

                var noise = ps.noise;
                noise.enabled = true;
                noise.strength = 0.55f;
                noise.frequency = 1.65f;
                noise.scrollSpeed = 2.2f;
                noise.octaveCount = 2;

                var rol = ps.rotationOverLifetime;
                rol.enabled = true;
                rol.z = new ParticleSystem.MinMaxCurve(-2.4f, 2.4f);

                var col = ps.colorOverLifetime;
                col.enabled = true;
                var grad = new Gradient();
                grad.SetKeys(
                    new[] {
                        new GradientColorKey(Color.white, 0f),
                        new GradientColorKey(Color.white, 1f)
                    },
                    new[] {
                        new GradientAlphaKey(0.00f, 0.00f),
                        new GradientAlphaKey(0.95f, 0.14f),
                        new GradientAlphaKey(0.58f, 0.56f),
                        new GradientAlphaKey(0.00f, 1.00f)
                    });
                col.color = grad;

                var sz = ps.sizeOverLifetime;
                sz.enabled = true;
                sz.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(
                    new Keyframe(0.00f, 0.64f),
                    new Keyframe(0.35f, 1.18f),
                    new Keyframe(1.00f, 1.92f)));

                var pr = go.GetComponent<ParticleSystemRenderer>();
                ConfigureDistortionParticleRenderer(pr, GetOrCreateHeatHazeCoreMat(), 1.0f);
            }

            // 2. LAYER 2: Downstream Turbulent & Buoyant Ground-Wash Thermal Plume
            // Starts 1.48m aft of nozzle rim (well clear of fuselage & stabilators), rolling softly
            // aft and rising gently with thermal buoyancy during runway idle, taxi, and takeoff spool-up!
            {
                string goName = "F4E_HeatHaze_Plume_" + tag;
                Transform old = parent.Find(goName);
                if (old != null) UnityEngine.Object.DestroyImmediate(old.gameObject);

                var go = new GameObject(goName) { layer = layer };
                go.transform.SetParent(parent, false);
                go.transform.position = nozzleWorldPos + exhaustDir * 1.48f;
                go.transform.rotation = exhaustRot;
                go.transform.localScale = Vector3.one;

                var ps = go.AddComponent<ParticleSystem>();
                var main = ps.main;
                main.loop = true;
                main.playOnAwake = false;
                main.simulationSpace = ParticleSystemSimulationSpace.World;
                main.startLifetime = new ParticleSystem.MinMaxCurve(0.85f, 1.35f);
                main.startSpeed = new ParticleSystem.MinMaxCurve(6.5f, 11.5f);
                main.startSize = new ParticleSystem.MinMaxCurve(1.00f, 1.42f);
                main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
                main.startColor = new Color(1f, 1f, 1f, 0.62f);
                main.maxParticles = 110;

                var em = ps.emission;
                em.enabled = false;
                em.rateOverTime = 0f;
                em.rateOverDistance = 0f;

                var shape = ps.shape;
                shape.enabled = true;
                shape.shapeType = ParticleSystemShapeType.Cone;
                shape.radius = 0.42f;
                shape.angle = 7.5f;
                shape.length = 0.45f;

                var iv = ps.inheritVelocity;
                iv.enabled = true;
                iv.mode = ParticleSystemInheritVelocityMode.Initial;
                iv.curveMultiplier = 0.25f;

                var force = ps.forceOverLifetime;
                force.enabled = true;
                force.space = ParticleSystemSimulationSpace.World;
                force.x = new ParticleSystem.MinMaxCurve(0f);
                force.y = new ParticleSystem.MinMaxCurve(3.4f);
                force.z = new ParticleSystem.MinMaxCurve(0f);

                var lim = ps.limitVelocityOverLifetime;
                lim.enabled = true;
                lim.dampen = 0.16f;
                lim.limit = new ParticleSystem.MinMaxCurve(10f);

                var noise = ps.noise;
                noise.enabled = true;
                noise.strength = 0.95f;
                noise.frequency = 0.95f;
                noise.scrollSpeed = 1.45f;
                noise.octaveCount = 2;

                var rol = ps.rotationOverLifetime;
                rol.enabled = true;
                rol.z = new ParticleSystem.MinMaxCurve(-1.4f, 1.4f);

                var col = ps.colorOverLifetime;
                col.enabled = true;
                var grad = new Gradient();
                grad.SetKeys(
                    new[] {
                        new GradientColorKey(Color.white, 0f),
                        new GradientColorKey(Color.white, 1f)
                    },
                    new[] {
                        new GradientAlphaKey(0.00f, 0.00f),
                        new GradientAlphaKey(0.85f, 0.18f),
                        new GradientAlphaKey(0.50f, 0.60f),
                        new GradientAlphaKey(0.00f, 1.00f)
                    });
                col.color = grad;

                var sz = ps.sizeOverLifetime;
                sz.enabled = true;
                sz.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(
                    new Keyframe(0.00f, 0.66f),
                    new Keyframe(0.45f, 1.38f),
                    new Keyframe(1.00f, 2.15f)));

                var pr = go.GetComponent<ParticleSystemRenderer>();
                ConfigureDistortionParticleRenderer(pr, GetOrCreateHeatHazePlumeMat(), 2.0f);
            }
        }

        internal static void AttachAirframeAeroAndThermalVisuals(
            int layer,
            Transform visualRoot,
            Dictionary<string, MeshRenderer> zoneRenderers,
            MeshRenderer mrStabL,
            MeshRenderer mrStabR,
            UnitPart partEngineL,
            UnitPart partEngineR,
            UnitPart partIntakeL,
            UnitPart partIntakeR,
            UnitPart partWingRootL,
            UnitPart partWingRootR,
            UnitPart partCenterFuselage,
            Func<Transform, string, Mesh, Vector3, Material, UnitPart, UnitPart, bool, bool, bool, MeshRenderer> createBoundPart)
        {
            if (visualRoot == null) return;
            EnsureBellyAuxDoorMeshes();
            EnsureInletRampMeshes();

            void AttachMultiMatPart(string name, Mesh mesh, Vector3 piv, UnitPart linked, UnitPart parentStruct)
            {
                var mr = createBoundPart(visualRoot, name, mesh, piv, F4Material, linked, parentStruct, true, false, true);
                if (mr != null && mesh != null && mesh.subMeshCount > 1)
                    mr.sharedMaterials = GetBoardingLadderMaterials(mr.sharedMaterial);
            }

            void AttachStaticBay(Transform parent, string name, Mesh mesh, Vector3 localPos)
            {
                if (parent == null || mesh == null) return;
                var go = new GameObject(name) { layer = layer };
                go.transform.SetParent(parent, false);
                go.transform.localPosition = localPos;
                var mf = go.AddComponent<MeshFilter>();
                mf.sharedMesh = mesh;
                var mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterials = GetBoardingLadderMaterials(F4Material);
                mr.shadowCastingMode = ShadowCastingMode.On;
                mr.receiveShadows = true;
            }

            // Articulated Supersonic Variable Inlet Ramps & Fixed Bleed Plenums
            AttachMultiMatPart("F4E_InletRampL_Pivot", InletRampLMesh, GetInletRampPivot(-1), partIntakeL, partWingRootL);
            AttachMultiMatPart("F4E_InletRampR_Pivot", InletRampRMesh, GetInletRampPivot(1),  partIntakeR, partWingRootR);
            if (zoneRenderers.TryGetValue("IntakeLeft", out var mrInL) && mrInL != null)
                AttachStaticBay(mrInL.transform, "F4E_Cockpit_InletBleedL", InletBleedLMesh, GetInletRampPivot(-1));
            if (zoneRenderers.TryGetValue("IntakeRight", out var mrInR) && mrInR != null)
                AttachStaticBay(mrInR.transform, "F4E_Cockpit_InletBleedR", InletBleedRMesh, GetInletRampPivot(1));

            // 3D J79-GE-17A Internal Compressor Fans (stationary IGVs, spinner & spinning blades inside natural intake body)
            AttachJ79IntakeFans(layer, mrInL != null ? mrInL.transform : null, mrInR != null ? mrInR.transform : null);

            // 4 Belly Auxiliary Blow-In Doors + Carved J79 Plenum Bays
            AttachMultiMatPart("F4E_AuxDoorFwdL_Pivot", AuxDoorFwdLMesh, GetAuxDoorPivot(-1, false), partEngineL, partCenterFuselage);
            AttachMultiMatPart("F4E_AuxDoorAftL_Pivot", AuxDoorAftLMesh, GetAuxDoorPivot(-1, true),  partEngineL, partCenterFuselage);
            AttachMultiMatPart("F4E_AuxDoorFwdR_Pivot", AuxDoorFwdRMesh, GetAuxDoorPivot(1, false),  partEngineR, partCenterFuselage);
            AttachMultiMatPart("F4E_AuxDoorAftR_Pivot", AuxDoorAftRMesh, GetAuxDoorPivot(1, true),   partEngineR, partCenterFuselage);
            if (zoneRenderers.TryGetValue("EngineAftLeft", out var mrEngL) && mrEngL != null)
                AttachStaticBay(mrEngL.transform, "F4E_Cockpit_AuxPlenumL", AuxPlenumLMesh, Vector3.zero);
            if (zoneRenderers.TryGetValue("EngineAftRight", out var mrEngR) && mrEngR != null)
                AttachStaticBay(mrEngR.transform, "F4E_Cockpit_AuxPlenumR", AuxPlenumRMesh, Vector3.zero);

            // 3D J79-GE-17A internal turbine, flameholder, corrugated afterburner liner, and convergent nozzle petals
            AttachJ79ExhaustInteriors(layer, mrEngL != null ? mrEngL.transform : null, mrEngR != null ? mrEngR.transform : null, zoneRenderers);

            // Conformal Stabilator & Beavertail Titanium Heat Glow Overlays (inherit parent zone detachment)
            Material heatMat = GetOrCreateHeatGlowMat();
            if (mrStabL != null)
            {
                var mfStabL = mrStabL.GetComponent<MeshFilter>();
                if (mfStabL != null && mfStabL.sharedMesh != null)
                    CreateEffectMeshChild(mrStabL.transform, layer, "F4Effect_StabHeatGlowL", GetOrBuildStabHeatGlowMesh(mfStabL.sharedMesh, -1), heatMat);
            }
            if (mrStabR != null)
            {
                var mfStabR = mrStabR.GetComponent<MeshFilter>();
                if (mfStabR != null && mfStabR.sharedMesh != null)
                    CreateEffectMeshChild(mrStabR.transform, layer, "F4Effect_StabHeatGlowR", GetOrBuildStabHeatGlowMesh(mfStabR.sharedMesh, 1), heatMat);
            }

            string[] btZones = { "EngineAftLeft", "EngineAftRight", "TailConeAft" };
            for (int i = 0; i < btZones.Length; i++)
            {
                string zn = btZones[i];
                if (!zoneRenderers.TryGetValue(zn, out var mrZ) || mrZ == null) continue;
                var mfZ = mrZ.GetComponent<MeshFilter>();
                if (mfZ == null || mfZ.sharedMesh == null) continue;
                Mesh btGlowMesh = GetOrBuildBeavertailHeatGlowMesh(zn, mfZ.sharedMesh);
                if (btGlowMesh != null)
                    CreateEffectMeshChild(mrZ.transform, layer, "F4Effect_BeavertailGlow_" + zn, btGlowMesh, heatMat);
            }

            AttachBeavertailABGlowAndLight(visualRoot.gameObject, layer);
        }

        // =====================================================================
        // 4. MAIN LANDING GEAR VENTILATED MULTI-DISC BRAKES & THERMAL GLOW
        // =====================================================================

        private static Material SharedBrakeDiscMat;
        private static Texture2D BrakeDiscEmissionTex;
        private static Mesh BrakeDiscSolidLMesh, BrakeDiscGlowLMesh;
        private static Mesh BrakeDiscSolidRMesh, BrakeDiscGlowRMesh;

        private static Texture2D GetOrCreateBrakeEmissionTexture()
        {
            if (BrakeDiscEmissionTex != null) return BrakeDiscEmissionTex;
            const int W = 128, H = 64;
            var tex = new Texture2D(W, H, TextureFormat.RGBA32, false, true)
            {
                name = "F4E_WheelBrakeEmissionMap",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            var px = new Color32[W * H];
            for (int y = 0; y < H; y++)
            {
                float v = (float)y / (H - 1);
                float vaneMod = Mathf.Lerp(0.74f, 1.00f, v);
                for (int x = 0; x < W; x++)
                {
                    float u = (float)x / (W - 1); // 0 = inner hub bore (center), 1 = outer rotor edge
                    // Keep the central axle hub dark (u < 0.14), then ramp smoothly across the entire
                    // carbon/steel brake friction sweep so the whole glowing rotor ring reads clearly in daylight.
                    float edgeRamp = Mathf.InverseLerp(0.14f, 0.92f, u);
                    float radialWeight = Mathf.Pow(edgeRamp, 1.15f) * vaneMod;
                    float rCol = radialWeight;
                    float gCol = radialWeight * Mathf.Lerp(0.28f, 1.00f, Mathf.Pow(edgeRamp, 1.10f));
                    float bCol = radialWeight * Mathf.Lerp(0.05f, 0.60f, edgeRamp * edgeRamp);
                    px[y * W + x] = new Color32(
                        (byte)Mathf.Clamp(Mathf.RoundToInt(rCol * 255f), 0, 255),
                        (byte)Mathf.Clamp(Mathf.RoundToInt(gCol * 255f), 0, 255),
                        (byte)Mathf.Clamp(Mathf.RoundToInt(bCol * 255f), 0, 255),
                        255);
                }
            }
            tex.SetPixels32(px);
            tex.Apply(false, false);
            BrakeDiscEmissionTex = tex;
            return BrakeDiscEmissionTex;
        }

        private static Material GetOrCreateBrakeDiscMaterial()
        {
            if (SharedBrakeDiscMat != null) return SharedBrakeDiscMat;
            var m = MakeCockpitMat("F4E_Cockpit_WheelBrakeMat", new Color(0.20f, 0.21f, 0.23f), 0.48f, 0.78f);
            if (m != null)
            {
                if (m.HasProperty("_EmissionMap"))
                    m.SetTexture("_EmissionMap", GetOrCreateBrakeEmissionTexture());
                if (m.HasProperty("_EmissionColor"))
                {
                    m.EnableKeyword("_EMISSION");
                    m.SetColor("_EmissionColor", Color.black);
                }
            }
            SharedBrakeDiscMat = m;
            return SharedBrakeDiscMat;
        }

        internal static void AttachWheelBrakeAssembly(Transform wheelL, Transform wheelR, int layer)
        {
            AttachSingleWheelBrake(wheelL, -1, layer);
            AttachSingleWheelBrake(wheelR, +1, layer);
        }

        private static void AttachSingleWheelBrake(Transform wheelTr, int sideSign, int layer)
        {
            if (wheelTr == null) return;
            EnsureWheelBrakeMeshes(sideSign, out Mesh solidMesh, out Mesh glowMesh);
            if (solidMesh == null) return;

            bool isRight = sideSign > 0;
            string sideTag = isRight ? "R" : "L";

            var discGo = new GameObject("F4Effect_WheelBrakeDisc_" + sideTag) { layer = layer };
            discGo.transform.SetParent(wheelTr, false);
            discGo.transform.localPosition = Vector3.zero;
            discGo.transform.localRotation = Quaternion.identity;
            discGo.transform.localScale = Vector3.one;

            var discMf = discGo.AddComponent<MeshFilter>();
            discMf.sharedMesh = solidMesh;
            var discMr = discGo.AddComponent<MeshRenderer>();
            discMr.sharedMaterial = GetOrCreateBrakeDiscMaterial();
            discMr.shadowCastingMode = ShadowCastingMode.Off;
            discMr.receiveShadows = true;

            if (glowMesh != null)
            {
                CreateEffectMeshChild(wheelTr, layer, "F4Effect_BrakeHeatGlow_" + sideTag, glowMesh, GetOrCreateHeatGlowMat());
            }

            // Place the bounce light centered near the brake stack so it illuminates the rim dish, strut & tarmac evenly
            float inSign = isRight ? -1f : 1f;
            var lightGo = new GameObject("F4Effect_BrakeHeatLight_" + sideTag) { layer = layer };
            lightGo.transform.SetParent(wheelTr, false);
            lightGo.transform.localPosition = new Vector3(inSign * 0.04f, 0f, 0f);
            var lt = lightGo.AddComponent<Light>();
            lt.type = LightType.Point;
            lt.color = new Color(1.00f, 0.32f, 0.05f, 1.0f);
            lt.range = 2.8f;
            lt.intensity = 0f;
            lt.shadows = LightShadows.None;
            lt.enabled = false;
        }

        private static void EnsureWheelBrakeMeshes(int sideSign, out Mesh solidMesh, out Mesh glowMesh)
        {
            if (sideSign < 0)
            {
                if (BrakeDiscSolidLMesh == null || BrakeDiscGlowLMesh == null)
                    BuildWheelBrakeMeshes(-1, out BrakeDiscSolidLMesh, out BrakeDiscGlowLMesh);
                solidMesh = BrakeDiscSolidLMesh;
                glowMesh = BrakeDiscGlowLMesh;
            }
            else
            {
                if (BrakeDiscSolidRMesh == null || BrakeDiscGlowRMesh == null)
                    BuildWheelBrakeMeshes(+1, out BrakeDiscSolidRMesh, out BrakeDiscGlowRMesh);
                solidMesh = BrakeDiscSolidRMesh;
                glowMesh = BrakeDiscGlowRMesh;
            }
        }

        private static void BuildWheelBrakeMeshes(int sideSign, out Mesh solidMesh, out Mesh glowMesh)
        {
            // Left wheel spans X in [-0.101m (outboard), +0.185m (inboard)], Right wheel mirrors X -> -X.
            // Open hub cavity spans r in [0.070m, 0.162m].
            float inSign = (sideSign < 0) ? 1f : -1f;
            const int segs = 48; // 3 slots per sector = 16 radial cooling vanes around full circle

            var sVerts = new List<Vector3>(2048);
            var sNorms = new List<Vector3>(2048);
            var sUvs = new List<Vector2>(2048);
            var sTris = new List<int>(4096);

            var gVerts = new List<Vector3>(2048);
            var gNorms = new List<Vector3>(2048);
            var gUvs = new List<Vector2>(2048);
            var gCols = new List<Color>(2048);
            var gTris = new List<int>(4096);

            void AddSolidQuad(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, Vector3 outward, Vector2 uv0, Vector2 uv1, Vector2 uv2, Vector2 uv3)
            {
                Vector3 n = Vector3.Cross(p1 - p0, p2 - p0);
                if (Vector3.Dot(n, outward) < 0f)
                {
                    var tmp = p1; p1 = p3; p3 = tmp;
                    var tuv = uv1; uv1 = uv3; uv3 = tuv;
                }
                Vector3 nn = outward.normalized;
                int b = sVerts.Count;
                sVerts.Add(p0); sVerts.Add(p1); sVerts.Add(p2); sVerts.Add(p3);
                sNorms.Add(nn); sNorms.Add(nn); sNorms.Add(nn); sNorms.Add(nn);
                sUvs.Add(uv0); sUvs.Add(uv1); sUvs.Add(uv2); sUvs.Add(uv3);
                sTris.Add(b); sTris.Add(b + 1); sTris.Add(b + 2);
                sTris.Add(b); sTris.Add(b + 2); sTris.Add(b + 3);
            }

            void AddGlowQuad(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, Vector3 outward, float w0, float w1, float w2, float w3)
            {
                Color WeightCol(float w)
                {
                    float wc = Mathf.Clamp01(w);
                    return new Color(1.0f, 0.16f + 0.42f * wc, 0.01f + 0.12f * wc, wc);
                }
                Vector3 n = Vector3.Cross(p1 - p0, p2 - p0);
                if (Vector3.Dot(n, outward) < 0f)
                {
                    var tmp = p1; p1 = p3; p3 = tmp;
                    float tw = w1; w1 = w3; w3 = tw;
                }
                Vector3 nn = outward.normalized;
                int b = gVerts.Count;
                gVerts.Add(p0); gVerts.Add(p1); gVerts.Add(p2); gVerts.Add(p3);
                gNorms.Add(nn); gNorms.Add(nn); gNorms.Add(nn); gNorms.Add(nn);
                gUvs.Add(Vector2.zero); gUvs.Add(Vector2.right); gUvs.Add(Vector2.one); gUvs.Add(Vector2.up);
                gCols.Add(WeightCol(w0)); gCols.Add(WeightCol(w1)); gCols.Add(WeightCol(w2)); gCols.Add(WeightCol(w3));
                gTris.Add(b); gTris.Add(b + 1); gTris.Add(b + 2);
                gTris.Add(b); gTris.Add(b + 2); gTris.Add(b + 3);
            }

            void EmitRotorRing(float xSignedCenter, float halfThick, float rIn, float rOut, bool addLugs, float rimClearCap)
            {
                float x0 = xSignedCenter * inSign - halfThick;
                float x1 = xSignedCenter * inSign + halfThick;
                float xMin = Mathf.Min(x0, x1);
                float xMax = Mathf.Max(x0, x1);
                float gxMin = xMin - 0.0016f;
                float gxMax = xMax + 0.0016f;

                float rSolidMid = Mathf.Lerp(rIn, rOut, 0.56f);
                float grFadeLo = Mathf.Lerp(rIn, rOut, 0.46f);
                float grRampMid = Mathf.Lerp(rIn, rOut, 0.74f);
                float grEdgeIn = Mathf.Lerp(rIn, rOut, 0.90f);
                float grOut = Mathf.Min(rOut + 0.0020f, rimClearCap);
                float grHalo = Mathf.Min(rOut + 0.0072f, rimClearCap);

                for (int i = 0; i < segs; i++)
                {
                    float a0 = (Mathf.PI * 2f) * i / segs;
                    float a1 = (Mathf.PI * 2f) * (i + 1) / segs;
                    float c0 = Mathf.Cos(a0), s0 = Mathf.Sin(a0);
                    float c1 = Mathf.Cos(a1), s1 = Mathf.Sin(a1);
                    Vector3 radDir = new Vector3(0f, c0 + c1, s0 + s1).normalized;

                    bool isDriveLug = addLugs && (i % 3 == 0);
                    float segOuterR = isDriveLug ? Mathf.Min(rOut + 0.0045f, rimClearCap) : rOut;
                    float segOuterU = isDriveLug ? 1.00f : 0.96f;

                    // Cooling vane thermal modulation across the 16 ventilated radial slots
                    float vCoord0 = 0.5f + 0.45f * Mathf.Cos(a0 * 8f);
                    float vCoord1 = 0.5f + 0.45f * Mathf.Cos(a1 * 8f);
                    float slotWave = 0.70f + 0.30f * Mathf.Abs(Mathf.Cos(a0 * 8f));

                    // Solid rotor cheeks (inner dark bore -> mid fade -> outer edge) & cylindrical walls
                    Vector3 pi0L = new Vector3(xMin, c0 * rIn, s0 * rIn);
                    Vector3 pi1L = new Vector3(xMin, c1 * rIn, s1 * rIn);
                    Vector3 pm0L = new Vector3(xMin, c0 * rSolidMid, s0 * rSolidMid);
                    Vector3 pm1L = new Vector3(xMin, c1 * rSolidMid, s1 * rSolidMid);
                    Vector3 po0L = new Vector3(xMin, c0 * segOuterR, s0 * segOuterR);
                    Vector3 po1L = new Vector3(xMin, c1 * segOuterR, s1 * segOuterR);

                    Vector3 pi0R = new Vector3(xMax, c0 * rIn, s0 * rIn);
                    Vector3 pi1R = new Vector3(xMax, c1 * rIn, s1 * rIn);
                    Vector3 pm0R = new Vector3(xMax, c0 * rSolidMid, s0 * rSolidMid);
                    Vector3 pm1R = new Vector3(xMax, c1 * rSolidMid, s1 * rSolidMid);
                    Vector3 po0R = new Vector3(xMax, c0 * segOuterR, s0 * segOuterR);
                    Vector3 po1R = new Vector3(xMax, c1 * segOuterR, s1 * segOuterR);

                    Vector2 uvIn0 = new Vector2(0.00f, vCoord0), uvIn1 = new Vector2(0.00f, vCoord1);
                    Vector2 uvMid0 = new Vector2(0.56f, vCoord0), uvMid1 = new Vector2(0.56f, vCoord1);
                    Vector2 uvOut0 = new Vector2(segOuterU, vCoord0), uvOut1 = new Vector2(segOuterU, vCoord1);

                    AddSolidQuad(pi0L, pm0L, pm1L, pi1L, -Vector3.right, uvIn0, uvMid0, uvMid1, uvIn1);
                    AddSolidQuad(pm0L, po0L, po1L, pm1L, -Vector3.right, uvMid0, uvOut0, uvOut1, uvMid1);
                    AddSolidQuad(pi0R, pi1R, pm1R, pm0R,  Vector3.right, uvIn0, uvIn1, uvMid1, uvMid0);
                    AddSolidQuad(pm0R, pm1R, po1R, po0R,  Vector3.right, uvMid0, uvMid1, uvOut1, uvOut0);
                    AddSolidQuad(po0L, po0R, po1R, po1L,  radDir,        uvOut0, uvOut0, uvOut1, uvOut1);
                    AddSolidQuad(pi0R, pi0L, pi1L, pi1R, -radDir,        uvIn0, uvIn0, uvIn1, uvIn1);

                    // Radial edge-focused thermal glow cheeks (faded dark at center hub -> peaking strictly on outer rim edge)
                    Vector3 gIn0L    = new Vector3(gxMin, c0 * rIn, s0 * rIn);
                    Vector3 gIn1L    = new Vector3(gxMin, c1 * rIn, s1 * rIn);
                    Vector3 gFade0L  = new Vector3(gxMin, c0 * grFadeLo, s0 * grFadeLo);
                    Vector3 gFade1L  = new Vector3(gxMin, c1 * grFadeLo, s1 * grFadeLo);
                    Vector3 gRamp0L  = new Vector3(gxMin, c0 * grRampMid, s0 * grRampMid);
                    Vector3 gRamp1L  = new Vector3(gxMin, c1 * grRampMid, s1 * grRampMid);
                    Vector3 gEdge0L  = new Vector3(gxMin, c0 * grEdgeIn, s0 * grEdgeIn);
                    Vector3 gEdge1L  = new Vector3(gxMin, c1 * grEdgeIn, s1 * grEdgeIn);
                    Vector3 gOut0L   = new Vector3(gxMin, c0 * grOut, s0 * grOut);
                    Vector3 gOut1L   = new Vector3(gxMin, c1 * grOut, s1 * grOut);
                    Vector3 gHalo0L  = new Vector3(gxMin, c0 * grHalo, s0 * grHalo);
                    Vector3 gHalo1L  = new Vector3(gxMin, c1 * grHalo, s1 * grHalo);

                    Vector3 gIn0R    = new Vector3(gxMax, c0 * rIn, s0 * rIn);
                    Vector3 gIn1R    = new Vector3(gxMax, c1 * rIn, s1 * rIn);
                    Vector3 gFade0R  = new Vector3(gxMax, c0 * grFadeLo, s0 * grFadeLo);
                    Vector3 gFade1R  = new Vector3(gxMax, c1 * grFadeLo, s1 * grFadeLo);
                    Vector3 gRamp0R  = new Vector3(gxMax, c0 * grRampMid, s0 * grRampMid);
                    Vector3 gRamp1R  = new Vector3(gxMax, c1 * grRampMid, s1 * grRampMid);
                    Vector3 gEdge0R  = new Vector3(gxMax, c0 * grEdgeIn, s0 * grEdgeIn);
                    Vector3 gEdge1R  = new Vector3(gxMax, c1 * grEdgeIn, s1 * grEdgeIn);
                    Vector3 gOut0R   = new Vector3(gxMax, c0 * grOut, s0 * grOut);
                    Vector3 gOut1R   = new Vector3(gxMax, c1 * grOut, s1 * grOut);
                    Vector3 gHalo0R  = new Vector3(gxMax, c0 * grHalo, s0 * grHalo);
                    Vector3 gHalo1R  = new Vector3(gxMax, c1 * grHalo, s1 * grHalo);

                    float wCenter = 0.00f;
                    float wFadeLo = 0.14f * slotWave;
                    float wRamp   = 0.48f * slotWave;
                    float wEdgeIn = 0.88f * slotWave;
                    float wOuter  = 1.00f * slotWave;

                    AddGlowQuad(gIn0L,   gFade0L, gFade1L, gIn1L,   -Vector3.right, wCenter, wFadeLo, wFadeLo, wCenter);
                    AddGlowQuad(gFade0L, gRamp0L, gRamp1L, gFade1L, -Vector3.right, wFadeLo, wRamp,   wRamp,   wFadeLo);
                    AddGlowQuad(gRamp0L, gEdge0L, gEdge1L, gRamp1L, -Vector3.right, wRamp,   wEdgeIn, wEdgeIn, wRamp);
                    AddGlowQuad(gEdge0L, gOut0L,  gOut1L,  gEdge1L, -Vector3.right, wEdgeIn, wOuter,  wOuter,  wEdgeIn);

                    AddGlowQuad(gIn0R,   gIn1R,   gFade1R, gFade0R,  Vector3.right, wCenter, wCenter, wFadeLo, wFadeLo);
                    AddGlowQuad(gFade0R, gFade1R, gRamp1R, gRamp0R,  Vector3.right, wFadeLo, wFadeLo, wRamp,   wRamp);
                    AddGlowQuad(gRamp0R, gRamp1R, gEdge1R, gEdge0R,  Vector3.right, wRamp,   wRamp,   wEdgeIn, wEdgeIn);
                    AddGlowQuad(gEdge0R, gEdge1R, gOut1R,  gOut0R,   Vector3.right, wEdgeIn, wEdgeIn, wOuter,  wOuter);

                    if (grHalo > grOut + 0.0008f)
                    {
                        AddGlowQuad(gOut0L, gHalo0L, gHalo1L, gOut1L, -Vector3.right, wOuter, 0.00f, 0.00f, wOuter);
                        AddGlowQuad(gOut0R, gOut1R,  gHalo1R, gHalo0R, Vector3.right, wOuter, wOuter, 0.00f, 0.00f);
                    }

                    AddGlowQuad(gOut0L, gOut0R, gOut1R, gOut1L, radDir, wOuter, wOuter, wOuter, wOuter);
                }
            }

            // 1. Outboard wheel-dish ventilated brake rotor (hugs inner barrel at r = 0.158m; glow peaks on outer edge)
            EmitRotorRing(-0.044f, 0.0095f, 0.072f, 0.157f, addLugs: true, rimClearCap: 0.162f);

            // 2. Inboard multi-disc carbon/steel brake stack (visible from underneath and behind the gear)
            EmitRotorRing(0.163f, 0.0028f, 0.068f, 0.153f, addLugs: false, rimClearCap: 0.159f);
            EmitRotorRing(0.171f, 0.0028f, 0.068f, 0.153f, addLugs: true,  rimClearCap: 0.159f);
            EmitRotorRing(0.179f, 0.0028f, 0.068f, 0.153f, addLugs: false, rimClearCap: 0.159f);

            // Inboard axle collar sleeve bridging the brake stack (u = 0 keeps center axle completely unlit)
            float sleeveX0 = 0.156f * inSign;
            float sleeveX1 = 0.184f * inSign;
            for (int i = 0; i < 20; i++)
            {
                float a0 = (Mathf.PI * 2f) * i / 20;
                float a1 = (Mathf.PI * 2f) * (i + 1) / 20;
                float c0 = Mathf.Cos(a0), s0 = Mathf.Sin(a0);
                float c1 = Mathf.Cos(a1), s1 = Mathf.Sin(a1);
                Vector3 radDir = new Vector3(0f, c0 + c1, s0 + s1).normalized;
                AddSolidQuad(
                    new Vector3(sleeveX0, c0 * 0.070f, s0 * 0.070f),
                    new Vector3(sleeveX1, c0 * 0.070f, s0 * 0.070f),
                    new Vector3(sleeveX1, c1 * 0.070f, s1 * 0.070f),
                    new Vector3(sleeveX0, c1 * 0.070f, s1 * 0.070f),
                    radDir,
                    Vector2.zero, Vector2.zero, Vector2.zero, Vector2.zero);
            }

            string tag = sideSign < 0 ? "L" : "R";
            solidMesh = new Mesh { name = "F4E_WheelBrakeDisc_" + tag };
            solidMesh.SetVertices(sVerts);
            solidMesh.SetNormals(sNorms);
            solidMesh.SetUVs(0, sUvs);
            solidMesh.SetTriangles(sTris, 0);
            solidMesh.RecalculateBounds();

            glowMesh = new Mesh { name = "F4Effect_BrakeHeatGlow_" + tag };
            glowMesh.SetVertices(gVerts);
            glowMesh.SetNormals(gNorms);
            glowMesh.SetUVs(0, gUvs);
            glowMesh.SetColors(gCols);
            glowMesh.SetTriangles(gTris, 0);
            glowMesh.RecalculateBounds();
        }
    }

    // =========================================================================
    // RUNTIME CONTROLLERS: VARIABLE INLET RAMPS, BLOW-IN DOORS & THERMAL GLOW
    // =========================================================================

    internal sealed class F4AirframeAeroRig
    {
        private Transform inletRampL, inletRampR;
        private Transform auxDoorFwdL, auxDoorAftL, auxDoorFwdR, auxDoorAftR;
        private F4DamageNode auxDoorFwdLNode, auxDoorAftLNode, auxDoorFwdRNode, auxDoorAftRNode;
        private F4DamageNode inletRampLNode, inletRampRNode;
        private Transform fanRotorL, fanRotorR;
        private F4DamageNode intakeZoneLNode, intakeZoneRNode;

        private float smoothRampL, smoothRampR;
        private float smoothAuxFwd, smoothAuxAft;
        private float buzzPhase;
        private float fanSpinFracL, fanSpinFracR;
        private float fanAngleL, fanAngleR;

        public void TryBindTransform(Transform tr)
        {
            if (tr == null) return;
            switch (tr.name)
            {
                case "F4E_InletRampL_Pivot":
                    inletRampL = tr; inletRampLNode = tr.GetComponent<F4DamageNode>(); break;
                case "F4E_InletRampR_Pivot":
                    inletRampR = tr; inletRampRNode = tr.GetComponent<F4DamageNode>(); break;
                case "F4E_AuxDoorFwdL_Pivot":
                    auxDoorFwdL = tr; auxDoorFwdLNode = tr.GetComponent<F4DamageNode>(); break;
                case "F4E_AuxDoorAftL_Pivot":
                    auxDoorAftL = tr; auxDoorAftLNode = tr.GetComponent<F4DamageNode>(); break;
                case "F4E_AuxDoorFwdR_Pivot":
                    auxDoorFwdR = tr; auxDoorFwdRNode = tr.GetComponent<F4DamageNode>(); break;
                case "F4E_AuxDoorAftR_Pivot":
                    auxDoorAftR = tr; auxDoorAftRNode = tr.GetComponent<F4DamageNode>(); break;
                case "F4E_Zone_IntakeLeft":
                    intakeZoneLNode = tr.GetComponent<F4DamageNode>(); break;
                case "F4E_Zone_IntakeRight":
                    intakeZoneRNode = tr.GetComponent<F4DamageNode>(); break;
                case "F4E_J79_CompressorRotor_L":
                    fanRotorL = tr; break;
                case "F4E_J79_CompressorRotor_R":
                    fanRotorR = tr; break;
            }
        }

        public void Update(
            Aircraft aircraft,
            ControlInputs inputs,
            float dt,
            bool isStalledL,
            bool isStalledR,
            bool isFuelStarved)
        {
            if (aircraft == null || dt <= 0f) return;

            float speed = Mathf.Max(0f, aircraft.speed);
            float altMeters = Mathf.Max(0f, aircraft.transform.position.GlobalY());
            float tempK = Mathf.Max(216.65f, 288.15f - 0.0065f * altMeters);
            float speedOfSound = 20.05f * Mathf.Sqrt(tempK);
            float mach = speed / Mathf.Max(250f, speedOfSound);
            float throttle = (!aircraft.disabled && inputs != null && !isFuelStarved) ? Mathf.Clamp01(inputs.throttle) : 0f;

            // 1. Variable Supersonic Inlet Ramps (0 deg subsonic -> 14.5 deg at Mach 2.50 + surge buzz on compressor stall)
            buzzPhase += dt * 42f;
            float baseRampDeg = Mathf.InverseLerp(0.84f, 2.50f, mach) * 14.5f;
            float targetRampL = (aircraft.disabled) ? 0f : baseRampDeg + (isStalledL ? (1.2f + 0.9f * Mathf.Sin(buzzPhase)) : 0f);
            float targetRampR = (aircraft.disabled) ? 0f : baseRampDeg + (isStalledR ? (1.2f + 0.9f * Mathf.Cos(buzzPhase * 1.13f)) : 0f);

            smoothRampL = Mathf.MoveTowards(smoothRampL, Mathf.Clamp(targetRampL, 0f, 15f), dt * 18f);
            smoothRampR = Mathf.MoveTowards(smoothRampR, Mathf.Clamp(targetRampR, 0f, 15f), dt * 18f);

            // Unity +Y Euler rotates (-Z) toward (-X): Left outward (-X) uses +angle, Right outward (+X) uses -angle
            if (inletRampL != null && (inletRampLNode == null || !inletRampLNode.hasDetachedVisual))
                inletRampL.localRotation = Quaternion.Euler(0f, smoothRampL, 0f);
            if (inletRampR != null && (inletRampRNode == null || !inletRampRNode.hasDetachedVisual))
                inletRampR.localRotation = Quaternion.Euler(0f, -smoothRampR, 0f);

            // 2. Belly Auxiliary Blow-In Doors (suction-open inward at low speed / high throttle, ram-closed above 180 m/s)
            float suctionDemand = aircraft.disabled ? 0f : Mathf.Lerp(0.24f, 1.0f, throttle);
            float ramClosure = 1f - Mathf.Clamp01((speed - 48f) / 132f);
            float openFrac = Mathf.Clamp01(suctionDemand * ramClosure);

            smoothAuxFwd = Mathf.MoveTowards(smoothAuxFwd, openFrac * 18f, dt * 32f);
            smoothAuxAft = Mathf.MoveTowards(smoothAuxAft, openFrac * 16f, dt * 28f);

            SetDoorAngle(auxDoorFwdL, auxDoorFwdLNode, smoothAuxFwd);
            SetDoorAngle(auxDoorFwdR, auxDoorFwdRNode, smoothAuxFwd);
            SetDoorAngle(auxDoorAftL, auxDoorAftLNode, smoothAuxAft);
            SetDoorAngle(auxDoorAftR, auxDoorAftRNode, smoothAuxAft);

            // 3. J79-GE-17A Axial Compressor Rotors (spool smoothly with RPM; step away from 60Hz blade strobe harmonics)
            bool intLAlive = intakeZoneLNode == null || !intakeZoneLNode.hasDetachedVisual;
            bool intRAlive = intakeZoneRNode == null || !intakeZoneRNode.hasDetachedVisual;
            float baseTargetSpin = (!aircraft.disabled && !isFuelStarved) ? Mathf.Lerp(0.34f, 1.0f, throttle) : 0f;
            float targetSpinL = intLAlive ? (isStalledL ? baseTargetSpin * 0.65f : baseTargetSpin) : 0f;
            float targetSpinR = intRAlive ? (isStalledR ? baseTargetSpin * 0.65f : baseTargetSpin) : 0f;

            fanSpinFracL = Mathf.MoveTowards(fanSpinFracL, targetSpinL, dt * (targetSpinL > fanSpinFracL ? 0.48f : 0.16f));
            fanSpinFracR = Mathf.MoveTowards(fanSpinFracR, targetSpinR, dt * (targetSpinR > fanSpinFracR ? 0.48f : 0.16f));

            if (fanRotorL != null && intLAlive)
            {
                fanAngleL = (fanAngleL + dt * Mathf.Lerp(0f, 520f, fanSpinFracL)) % 360f;
                fanRotorL.localRotation = Quaternion.Euler(0f, 0f, fanAngleL);
            }
            if (fanRotorR != null && intRAlive)
            {
                fanAngleR = (fanAngleR + dt * Mathf.Lerp(0f, 528f, fanSpinFracR)) % 360f;
                fanRotorR.localRotation = Quaternion.Euler(0f, 0f, fanAngleR);
            }
        }

        private static void SetDoorAngle(Transform tr, F4DamageNode dn, float angleDeg)
        {
            if (tr != null && (dn == null || !dn.hasDetachedVisual))
                tr.localRotation = Quaternion.Euler(angleDeg, 0f, 0f);
        }
    }

    internal sealed class F4AfterburnerEffectsRig
    {
        private Renderer abFlameL, abFlameR;
        private MeshRenderer stabHeatGlowL, stabHeatGlowR;
        private MeshRenderer exhaustIntL, exhaustIntR;
        private MeshRenderer exhaustPetalsL, exhaustPetalsR;
        private readonly List<MeshRenderer> beavertailGlows = new List<MeshRenderer>(4);
        private Light abGlowLight;
        private MaterialPropertyBlock propBlock;
        private float thermalHeatL, thermalHeatR;
        private float flickerPhase;

        public void Resolve(Aircraft aircraft)
        {
            if (aircraft == null) return;
            var candidateRoots = new List<Transform>(3);
            if (aircraft.cockpit != null) candidateRoots.Add(aircraft.cockpit.transform);
            candidateRoots.Add(aircraft.transform);

            var seen = new HashSet<Transform>();
            for (int r = 0; r < candidateRoots.Count; r++)
            {
                Transform root = candidateRoots[r];
                if (root == null) continue;
                foreach (var tr in root.GetComponentsInChildren<Transform>(true))
                {
                    if (tr == null || !seen.Add(tr)) continue;
                    string n = tr.name;
                    if (n == "F4Effect_StabHeatGlowL") stabHeatGlowL = tr.GetComponent<MeshRenderer>();
                    else if (n == "F4Effect_StabHeatGlowR") stabHeatGlowR = tr.GetComponent<MeshRenderer>();
                    else if (n == "F4E_J79_ExhaustInterior_L") exhaustIntL = tr.GetComponent<MeshRenderer>();
                    else if (n == "F4E_J79_ExhaustInterior_R") exhaustIntR = tr.GetComponent<MeshRenderer>();
                    else if (n == "F4E_NozzleInnerPetals_L") exhaustPetalsL = tr.GetComponent<MeshRenderer>();
                    else if (n == "F4E_NozzleInnerPetals_R") exhaustPetalsR = tr.GetComponent<MeshRenderer>();
                    else if (n.StartsWith("F4Effect_BeavertailGlow"))
                    {
                        var mr = tr.GetComponent<MeshRenderer>();
                        if (mr != null && !beavertailGlows.Contains(mr)) beavertailGlows.Add(mr);
                    }
                    else if (n == "F4Effect_ABGlowLight")
                    {
                        abGlowLight = tr.GetComponent<Light>();
                    }
                    else if (n.StartsWith("F4_CircularABHolder_") && tr.childCount > 0)
                    {
                        bool isLeft = aircraft.transform.InverseTransformPoint(tr.position).x < 0f;
                        foreach (var cr in tr.GetComponentsInChildren<Renderer>(true))
                        {
                            if (cr != null && cr.gameObject.name.StartsWith("F4_CircularABFlame_"))
                            {
                                if (isLeft) abFlameL = cr; else abFlameR = cr;
                            }
                        }
                    }
                }
            }
        }

        public void Update(bool engineOn, float throttle, bool anyAb, float maxAb, float dt)
        {
            if (dt <= 0f) return;
            if (propBlock == null) propBlock = new MaterialPropertyBlock();
            flickerPhase += dt * 36f;

            bool abL = engineOn && abFlameL != null && abFlameL.enabled;
            bool abR = engineOn && abFlameR != null && abFlameR.enabled;
            float abLevelL = abL ? Mathf.Max(0.45f, maxAb) : 0f;
            float abLevelR = abR ? Mathf.Max(0.45f, maxAb) : 0f;

            // Real titanium heat-soak inertia: heats up over ~4.5s in afterburner (mild warmth at MIL), cools over ~8s
            float targetHeatL = !engineOn ? 0f : abL ? Mathf.Lerp(0.55f, 1.0f, abLevelL) : Mathf.InverseLerp(0.55f, 0.90f, throttle) * 0.18f;
            float targetHeatR = !engineOn ? 0f : abR ? Mathf.Lerp(0.55f, 1.0f, abLevelR) : Mathf.InverseLerp(0.55f, 0.90f, throttle) * 0.18f;

            thermalHeatL = Mathf.MoveTowards(thermalHeatL, targetHeatL, dt * (targetHeatL > thermalHeatL ? 0.24f : 0.12f));
            thermalHeatR = Mathf.MoveTowards(thermalHeatR, targetHeatR, dt * (targetHeatR > thermalHeatR ? 0.24f : 0.12f));

            ApplyHeatGlow(stabHeatGlowL, thermalHeatL);
            ApplyHeatGlow(stabHeatGlowR, thermalHeatR);

            ApplyExhaustEmber(exhaustIntL, thermalHeatL, abL, 1.00f);
            ApplyExhaustEmber(exhaustIntR, thermalHeatR, abR, 1.00f);
            ApplyExhaustEmber(exhaustPetalsL, thermalHeatL, abL, 0f);
            ApplyExhaustEmber(exhaustPetalsR, thermalHeatR, abR, 0f);

            float avgHeat = Mathf.Max(thermalHeatL, thermalHeatR) * 0.7f + Mathf.Min(thermalHeatL, thermalHeatR) * 0.3f;
            for (int i = 0; i < beavertailGlows.Count; i++)
                ApplyHeatGlow(beavertailGlows[i], avgHeat);

            if (abGlowLight != null)
            {
                bool lit = anyAb && engineOn && (abL || abR);
                float targetIntensity = lit ? (Mathf.Lerp(2.4f, 4.8f, maxAb) * (0.90f + 0.10f * Mathf.Sin(flickerPhase))) : 0f;
                abGlowLight.enabled = targetIntensity > 0.05f;
                abGlowLight.intensity = targetIntensity;
            }
        }

        private void ApplyHeatGlow(MeshRenderer mr, float heat)
        {
            if (mr == null) return;
            bool visible = heat > 0.015f;
            if (mr.enabled != visible) mr.enabled = visible;
            if (!visible) return;

            // Cherry red at low heat -> warm glowing orange-amber at full sustained afterburner
            float hSq = heat * heat;
            Color glowCol = Color.Lerp(
                new Color(0.55f, 0.08f, 0.01f, 0f),
                new Color(1.00f, 0.42f, 0.10f, 0.72f),
                hSq);
            glowCol.r *= hSq;
            glowCol.g *= hSq;
            glowCol.b *= hSq;
            glowCol.a = hSq * 0.72f;

            propBlock.Clear();
            propBlock.SetColor("_BaseColor", glowCol);
            propBlock.SetColor("_Color", glowCol);
            mr.SetPropertyBlock(propBlock);
        }

        private void ApplyExhaustEmber(MeshRenderer mr, float heat, bool abLit, float hotScale)
        {
            if (mr == null) return;

            float h = Mathf.Clamp01(heat);
            float hSq = h * h;
            Color baseFill = new Color(0.024f, 0.027f, 0.030f, 1f);
            Color cherryGlow = new Color(0.55f, 0.075f, 0.008f, 0f) * Mathf.Clamp01(h * 1.5f);
            Color abHeatGlow = new Color(2.40f, 0.62f, 0.07f, 0f) * hSq;
            float flicker = abLit ? (0.88f + 0.12f * Mathf.Sin(flickerPhase * 1.27f)) : 0f;
            Color flameBounce = abLit ? new Color(1.10f, 0.32f, 0.04f, 0f) * flicker : Color.black;

            Color col = baseFill + (cherryGlow + abHeatGlow + flameBounce) * hotScale;
            col.a = 1f;

            propBlock.Clear();
            propBlock.SetColor("_EmissionColor", col);
            mr.SetPropertyBlock(propBlock);
        }
    }

    /// <summary>
    /// Runtime driver for the reworked dual-layer J79-GE-17A optical heat haze:
    /// - Drives left & right engines independently from live JetNozzle rpmRatio, thrustRatio,
    ///   afterburnerAmount, and engine health (with realistic thermal heat-soak & cool-down inertia).
    /// - Modulates URP _DistortionStrengthScaled by engine heat, afterburner, airspeed, and camera
    ///   distance so background horizon/tower/tarmac features shimmer authentically without smearing
    ///   the F-4's drooping anhedral stabilators or tailcone.
    /// - Blends buoyant rising thermal shimmer on the runway/deck into a tight supersonic slipstream
    ///   wake in high-speed flight (with rateOverDistance preventing particle gaps up to Mach 2.2).
    /// </summary>
    internal sealed class F4EngineHeatHazeRig
    {
        private static readonly FieldInfo JetNozzleRpmField =
            typeof(JetNozzle).GetField("rpmRatio", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        private static readonly FieldInfo JetNozzleThrustField =
            typeof(JetNozzle).GetField("thrustRatio", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        private static readonly FieldInfo JetNozzlePartField =
            typeof(JetNozzle).GetField("part", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        private static readonly FieldInfo JetNozzleAfterburnersField =
            typeof(JetNozzle).GetField("afterburners", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        private static FieldInfo AfterburnerAmountField;

        private ParticleSystem coreL, coreR;
        private ParticleSystem plumeL, plumeR;
        private JetNozzle nozL, nozR;
        private UnitPart partL, partR;
        private Material coreMatInst;
        private Material plumeMatInst;

        private float heatL, heatR;
        private bool resolved;
        private bool loggedActive;

        public void Resolve(Aircraft aircraft, JetNozzle[] jetNozzles)
        {
            if (aircraft == null) return;
            if (resolved && coreL != null && coreR != null && nozL != null && nozR != null) return;

            if (coreL == null || coreR == null || plumeL == null || plumeR == null)
            {
                var candidateRoots = new List<Transform>(3);
                if (aircraft.cockpit != null) candidateRoots.Add(aircraft.cockpit.transform);
                candidateRoots.Add(aircraft.transform);

                var seen = new HashSet<Transform>();
                for (int r = 0; r < candidateRoots.Count; r++)
                {
                    Transform root = candidateRoots[r];
                    if (root == null) continue;
                    foreach (var tr in root.GetComponentsInChildren<Transform>(true))
                    {
                        if (tr == null || !seen.Add(tr)) continue;
                        string n = tr.name;
                        if (n == "F4E_HeatHaze_Core_L") coreL = tr.GetComponent<ParticleSystem>();
                        else if (n == "F4E_HeatHaze_Core_R") coreR = tr.GetComponent<ParticleSystem>();
                        else if (n == "F4E_HeatHaze_Plume_L") plumeL = tr.GetComponent<ParticleSystem>();
                        else if (n == "F4E_HeatHaze_Plume_R") plumeR = tr.GetComponent<ParticleSystem>();
                    }
                }
            }

            if (nozL == null || nozR == null)
            {
                // Nuclear Option unparents UnitParts (engine_L/R, nozzle_L/R) into independent physics
                // Rigidbodies on spawn, so aircraft.GetComponentsInChildren<JetNozzle>() returns empty!
                // Always scan aircraft.partLookup as well to reliably bind both J79 JetNozzles.
                var foundNozzles = new List<JetNozzle>(4);
                if (jetNozzles != null)
                {
                    for (int i = 0; i < jetNozzles.Length; i++)
                    {
                        if (jetNozzles[i] != null && !foundNozzles.Contains(jetNozzles[i]))
                            foundNozzles.Add(jetNozzles[i]);
                    }
                }
                if (aircraft.partLookup != null)
                {
                    for (int p = 0; p < aircraft.partLookup.Count; p++)
                    {
                        var up = aircraft.partLookup[p];
                        if (up == null) continue;
                        foreach (var jn in up.GetComponentsInChildren<JetNozzle>(true))
                        {
                            if (jn != null && !foundNozzles.Contains(jn))
                                foundNozzles.Add(jn);
                        }
                    }
                }
                foreach (var jn in aircraft.GetComponentsInChildren<JetNozzle>(true))
                {
                    if (jn != null && !foundNozzles.Contains(jn))
                        foundNozzles.Add(jn);
                }

                for (int i = 0; i < foundNozzles.Count; i++)
                {
                    var jn = foundNozzles[i];
                    if (jn == null) continue;
                    float x = aircraft.transform.InverseTransformPoint(jn.transform.position).x;
                    bool isLeft = (Mathf.Abs(x) > 0.05f) ? (x < 0f) : (i == 0);
                    UnitPart up = null;
                    if (JetNozzlePartField != null)
                    {
                        try { up = JetNozzlePartField.GetValue(jn) as UnitPart; } catch { }
                    }
                    if (up == null) up = jn.GetComponentInParent<UnitPart>();
                    if (isLeft && nozL == null) { nozL = jn; partL = up; }
                    else if (!isLeft && nozR == null) { nozR = jn; partR = up; }
                }
            }

            // Per-aircraft material instances so each F-4 dynamically modulates its own distortion
            // strength by live heat/afterburner/distance without affecting other aircraft!
            if (coreMatInst == null && (coreL != null || coreR != null))
            {
                coreMatInst = new Material(F4Loader.GetOrCreateHeatHazeCoreMat())
                {
                    name = "F4Effect_HeatHazeCoreMat_Inst"
                };
                AssignMaterial(coreL, coreMatInst);
                AssignMaterial(coreR, coreMatInst);
            }

            if (plumeMatInst == null && (plumeL != null || plumeR != null))
            {
                plumeMatInst = new Material(F4Loader.GetOrCreateHeatHazePlumeMat())
                {
                    name = "F4Effect_HeatHazePlumeMat_Inst"
                };
                AssignMaterial(plumeL, plumeMatInst);
                AssignMaterial(plumeR, plumeMatInst);
            }

            if (!resolved && (coreL != null || coreR != null))
            {
                resolved = true;
                Plugin.Log.LogInfo(
                    $"[F4 HeatHaze] Resolved dual-layer J79 shimmer: coreL={(coreL != null)}, coreR={(coreR != null)}, " +
                    $"plumeL={(plumeL != null)}, plumeR={(plumeR != null)}, nozL={(nozL != null)}, nozR={(nozR != null)}, " +
                    $"shader='{(coreMatInst != null && coreMatInst.shader != null ? coreMatInst.shader.name : "null")}'");
            }
        }

        private static void AssignMaterial(ParticleSystem ps, Material mat)
        {
            if (ps == null || mat == null) return;
            var pr = ps.GetComponent<ParticleSystemRenderer>();
            if (pr != null) pr.sharedMaterial = mat;
        }

        private static void ReadEngineState(
            JetNozzle noz, UnitPart part, bool aircraftAlive, float fallbackThrottle, float fallbackAb,
            out bool running, out float rpm, out float thrust, out float ab)
        {
            running = false;
            rpm = 0f;
            thrust = 0f;
            ab = 0f;

            if (!aircraftAlive || noz == null || !noz.gameObject.activeInHierarchy) return;
            if (part != null && (part.IsDetached() || part.hitPoints <= 0f)) return;

            if (JetNozzleRpmField != null)
            {
                try { rpm = Mathf.Clamp01((float)JetNozzleRpmField.GetValue(noz)); } catch { }
            }
            if (JetNozzleThrustField != null)
            {
                try { thrust = Mathf.Clamp01((float)JetNozzleThrustField.GetValue(noz)); } catch { }
            }
            if (JetNozzleAfterburnersField != null)
            {
                try
                {
                    var abs = JetNozzleAfterburnersField.GetValue(noz) as System.Collections.IEnumerable;
                    if (abs != null)
                    {
                        foreach (var abObj in abs)
                        {
                            if (abObj == null) continue;
                            if (AfterburnerAmountField == null)
                                AfterburnerAmountField = abObj.GetType().GetField("afterburnerAmount", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                            if (AfterburnerAmountField != null)
                            {
                                float a = Mathf.Clamp01((float)AfterburnerAmountField.GetValue(abObj));
                                if (a > ab) ab = a;
                            }
                        }
                    }
                }
                catch { }
            }

            if (rpm <= 0.01f && thrust > 0.02f) rpm = Mathf.Clamp01(0.45f + thrust * 0.55f);
            if (ab <= 0.01f && fallbackAb > 0.02f && thrust > 0.65f) ab = fallbackAb;
            if (thrust <= 0.01f && rpm > 0.25f) thrust = Mathf.Max(0.06f, fallbackThrottle * 0.70f);

            running = rpm > 0.08f || thrust > 0.02f;
        }

        public void Update(Aircraft aircraft, bool aircraftAlive, float fallbackThrottle, float fallbackAb, float dt)
        {
            if (dt <= 0f || aircraft == null) return;
            if (coreL == null && coreR == null && plumeL == null && plumeR == null) return;

            ReadEngineState(nozL, partL, aircraftAlive, fallbackThrottle, fallbackAb,
                out bool runL, out float rpmL, out float thrL, out float abL);
            ReadEngineState(nozR, partR, aircraftAlive, fallbackThrottle, fallbackAb,
                out bool runR, out float rpmR, out float thrR, out float abR);

            // Realistic J79 turbine thermal inertia (heats briskly, cools over ~10s after shutdown)
            float targetHeatL = runL ? Mathf.Clamp01(0.28f * rpmL + 0.44f * thrL + 0.38f * abL) : 0f;
            float targetHeatR = runR ? Mathf.Clamp01(0.28f * rpmR + 0.44f * thrR + 0.38f * abR) : 0f;

            heatL = Mathf.MoveTowards(heatL, targetHeatL, dt * (targetHeatL > heatL ? 0.55f : 0.11f));
            heatR = Mathf.MoveTowards(heatR, targetHeatR, dt * (targetHeatR > heatR ? 0.55f : 0.11f));

            float speed = Mathf.Max(0f, aircraft.speed);
            float maxHeat = Mathf.Max(heatL, heatR);
            float maxAb = Mathf.Max(abL, abR);

            // Distance-aware distortion scaling so heat shimmer stays crisp up close, never blurs into
            // coarse screen tears at medium/long distance, and pauses beyond 260m to save fillrate!
            float camDist = 20f;
            Camera cam = (CameraStateManager.i != null && CameraStateManager.i.mainCamera != null)
                ? CameraStateManager.i.mainCamera
                : Camera.main;
            Transform refTr = coreL != null ? coreL.transform : (coreR != null ? coreR.transform : aircraft.transform);
            if (cam != null && refTr != null)
            {
                camDist = Vector3.Distance(cam.transform.position, refTr.position);
            }

            bool culled = camDist > 260f || maxHeat < 0.03f;
            if (culled)
            {
                StopEmitter(coreL);
                StopEmitter(coreR);
                StopEmitter(plumeL);
                StopEmitter(plumeR);
                return;
            }

            // Smooth near-camera guard (0.8..3.0m) + gentle far attenuation (28..180m)
            float nearFade = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.8f, 3.0f, camDist));
            float farFade = Mathf.Lerp(1.0f, 0.32f, Mathf.InverseLerp(28f, 180f, camDist));
            float distScale = nearFade * farFade;

            // High airspeed slipstream cools and tightens the shear layer smoothly
            float drySpeedScale = Mathf.Lerp(1.0f, 0.58f, Mathf.InverseLerp(35f, 280f, speed));
            float speedScale = Mathf.Lerp(drySpeedScale, 0.86f, maxAb);
            float lowSpeedWash = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(18f, 95f, speed));

            // Calibrated screen-UV distortion amplitude (vanilla HeatDistortion was 0.200 with coarse smoke blobs).
            // With our high-frequency double-tapered thermal ripple normals (inner mean |n.xy| ~ 0.45):
            //   Idle (~0.030) -> vivid, delicate ~10-16px shimmering waves on the runway
            //   MIL  (~0.046) -> brisk hot exhaust ripples trailing aft below the stabilators
            //   AB   (~0.068) -> intense supersonic heat distortion wrapping the twin J79 plumes
            float coreStrengthScaled = Mathf.Clamp(
                Mathf.Lerp(0.022f, 0.048f, maxHeat) + maxAb * 0.022f,
                0f, 0.072f) * distScale * speedScale;

            float plumeStrengthScaled = Mathf.Clamp(
                Mathf.Lerp(0.016f, 0.032f, maxHeat) + maxAb * 0.014f,
                0f, 0.048f) * distScale * Mathf.Max(lowSpeedWash, maxAb * 0.60f);

            ApplyMaterialDistortion(coreMatInst, coreStrengthScaled);
            ApplyMaterialDistortion(plumeMatInst, plumeStrengthScaled);

            if (!loggedActive && (runL || runR))
            {
                loggedActive = true;
                Plugin.Log.LogInfo(
                    $"[F4 HeatHaze] Active shimmer: rpm=({rpmL:F2},{rpmR:F2}) thr=({thrL:F2},{thrR:F2}) ab=({abL:F2},{abR:F2}) " +
                    $"dist={camDist:F1}m coreStr={coreStrengthScaled:F4} plumeStr={plumeStrengthScaled:F4}");
            }

            DriveEngineEmitters(coreL, plumeL, runL, heatL, thrL, abL, speed, lowSpeedWash);
            DriveEngineEmitters(coreR, plumeR, runR, heatR, thrR, abR, speed, lowSpeedWash);
        }

        private static void ApplyMaterialDistortion(Material mat, float strengthScaled)
        {
            if (mat == null) return;
            if (mat.HasProperty("_DistortionStrengthScaled"))
                mat.SetFloat("_DistortionStrengthScaled", strengthScaled);
            if (mat.HasProperty("_DistortionStrength"))
                mat.SetFloat("_DistortionStrength", strengthScaled * 10f);
        }

        private static void StopEmitter(ParticleSystem ps)
        {
            if (ps == null) return;
            var em = ps.emission;
            if (em.enabled)
            {
                em.enabled = false;
                em.rateOverTime = 0f;
                em.rateOverDistance = 0f;
            }
            if (ps.isEmitting)
                ps.Stop(false, ParticleSystemStopBehavior.StopEmitting);
        }

        private static void DriveEngineEmitters(
            ParticleSystem core, ParticleSystem plume,
            bool running, float heat, float thrust, float ab, float speed, float lowSpeedWash)
        {
            float power = Mathf.Clamp01(Mathf.Max(thrust, ab));
            float inheritMul = Mathf.Lerp(0.18f, 0.68f, Mathf.InverseLerp(0f, 115f, speed));
            float buoyancy = Mathf.Lerp(2.4f, 0f, Mathf.InverseLerp(0f, 36f, speed));

            // ---- LAYER 1: Core J79 Exhaust Shear-Layer Shimmer ----
            if (core != null)
            {
                if (!running && heat < 0.10f)
                {
                    StopEmitter(core);
                }
                else
                {
                    var main = core.main;
                    float spdMin = running ? (Mathf.Lerp(11f, 30f, power) + ab * 16f) : 1.5f;
                    float spdMax = running ? (Mathf.Lerp(17f, 42f, power) + ab * 22f) : 3.2f;
                    float baseLife = running ? Mathf.Lerp(0.56f, 0.36f, power) : 0.72f;
                    float life = Mathf.Clamp(baseLife / (1f + speed * 0.022f), 0.065f, 0.75f);
                    float szBase = running ? (Mathf.Lerp(0.62f, 0.84f, power) + ab * 0.24f) : 0.68f;

                    main.startSpeed = new ParticleSystem.MinMaxCurve(spdMin, spdMax);
                    main.startLifetime = new ParticleSystem.MinMaxCurve(life * 0.82f, life * 1.18f);
                    main.startSize = new ParticleSystem.MinMaxCurve(szBase * 0.86f, szBase * 1.16f);
                    main.startColor = new Color(1f, 1f, 1f, Mathf.Clamp01(0.42f + heat * 0.50f + ab * 0.14f) * Mathf.Clamp01(heat * 3.5f));

                    var sh = core.shape;
                    sh.angle = running ? (Mathf.Lerp(3.6f, 5.0f, power) + ab * 2.2f) : 9.0f;

                    var iv = core.inheritVelocity;
                    iv.curveMultiplier = inheritMul;

                    var force = core.forceOverLifetime;
                    force.y = new ParticleSystem.MinMaxCurve(running ? buoyancy : 3.0f);

                    var lim = core.limitVelocityOverLifetime;
                    lim.limit = new ParticleSystem.MinMaxCurve(Mathf.Lerp(12f, 28f, power) + speed * 0.65f);

                    var noise = core.noise;
                    noise.strength = Mathf.Lerp(0.45f, 0.92f, Mathf.Max(power, ab));

                    var em = core.emission;
                    em.enabled = true;
                    float rateT = running
                        ? (Mathf.Lerp(26f, 44f, power) + ab * 16f)
                        : (10f * Mathf.Clamp01(heat * 2.5f));
                    float rateD = (running && speed > 16f) ? Mathf.Lerp(0.95f, 1.85f, power) : 0f;
                    em.rateOverTime = rateT;
                    em.rateOverDistance = rateD;

                    if (!core.isPlaying) core.Play(false);
                }
            }

            // ---- LAYER 2: Downstream Turbulent & Buoyant Ground-Wash Plume ----
            if (plume != null)
            {
                float plumePresence = Mathf.Max(lowSpeedWash, ab * 0.62f);
                if (heat < 0.06f || plumePresence < 0.05f)
                {
                    StopEmitter(plume);
                }
                else
                {
                    var main = plume.main;
                    float spdMin = running ? (Mathf.Lerp(5.5f, 16f, power) + ab * 9f) : 0.8f;
                    float spdMax = running ? (Mathf.Lerp(9.5f, 24f, power) + ab * 13f) : 2.0f;
                    float baseLife = running ? Mathf.Lerp(1.22f, 0.84f, power) : 1.35f;
                    float life = Mathf.Clamp(baseLife / (1f + speed * 0.032f), 0.14f, 1.45f);
                    float szBase = running ? (Mathf.Lerp(1.02f, 1.38f, power) + ab * 0.40f) : 0.95f;

                    main.startSpeed = new ParticleSystem.MinMaxCurve(spdMin, spdMax);
                    main.startLifetime = new ParticleSystem.MinMaxCurve(life * 0.82f, life * 1.18f);
                    main.startSize = new ParticleSystem.MinMaxCurve(szBase * 0.86f, szBase * 1.16f);
                    main.startColor = new Color(1f, 1f, 1f, Mathf.Clamp01(0.38f + heat * 0.50f) * Mathf.Clamp01(heat * 3.5f) * plumePresence);

                    var iv = plume.inheritVelocity;
                    iv.curveMultiplier = inheritMul * 0.85f;

                    var force = plume.forceOverLifetime;
                    force.y = new ParticleSystem.MinMaxCurve(Mathf.Lerp(3.6f, 0.25f, Mathf.InverseLerp(0f, 34f, speed)));

                    var lim = plume.limitVelocityOverLifetime;
                    lim.limit = new ParticleSystem.MinMaxCurve(Mathf.Lerp(7f, 16f, power) + speed * 0.55f);

                    var noise = plume.noise;
                    noise.strength = Mathf.Lerp(0.85f, 1.40f, Mathf.Max(power, ab));

                    var em = plume.emission;
                    em.enabled = true;
                    float rateT = (running ? (Mathf.Lerp(14f, 24f, power) + ab * 10f) : (7f * Mathf.Clamp01(heat * 2.5f))) * plumePresence;
                    em.rateOverTime = rateT;
                    em.rateOverDistance = (running && ab > 0.25f && speed > 22f) ? 0.55f : 0f;

                    if (!plume.isPlaying) plume.Play(false);
                }
            }
        }

        public void Dispose()
        {
            if (coreMatInst != null)
            {
                UnityEngine.Object.Destroy(coreMatInst);
                coreMatInst = null;
            }
            if (plumeMatInst != null)
            {
                UnityEngine.Object.Destroy(plumeMatInst);
                plumeMatInst = null;
            }
        }
    }

    /// <summary>
    /// Tracks main landing gear wheel brake thermal heating and convective airspeed cooling.
    /// Drives cherry-red/orange blackbody glow across the ventilated multi-disc rotors and point lights.
    /// Intentionally excludes tire blowouts or structural gear failures.
    /// </summary>
    internal sealed class F4WheelBrakeThermalRig
    {
        private static readonly FieldInfo LgGroundSpeedField =
            typeof(LandingGear).GetField("groundSpeed", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        private static readonly FieldInfo LgWheelSpeedField =
            typeof(LandingGear).GetField("wheelSpeed", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        private static readonly FieldInfo LgBrakeStrengthField =
            typeof(LandingGear).GetField("brakeStrength", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);

        private MeshRenderer discL, discR;
        private Material discMatL, discMatR;
        private MeshRenderer glowL, glowR;
        private Material glowMatL, glowMatR;
        private Light lightL, lightR;

        private float heatL, heatR;
        private float showcaseBlend;
        private float prevWheelSpdL, prevWheelSpdR;
        private float smoothDecelL, smoothDecelR;
        private bool prevOnGroundL, prevOnGroundR;
        private bool sideInitL, sideInitR;
        private bool wasRetractSnubbed;
        private float flickerPhase;

        private static float ReadLgFloat(LandingGear lg, FieldInfo field, float fallback)
        {
            if (lg == null || field == null) return fallback;
            try { return (float)field.GetValue(lg); }
            catch { return fallback; }
        }

        public void TryBindTransform(Transform tr)
        {
            if (tr == null) return;
            switch (tr.name)
            {
                case "F4Effect_WheelBrakeDisc_L":
                    discL = tr.GetComponent<MeshRenderer>();
                    if (discL != null) discMatL = discL.material;
                    break;
                case "F4Effect_WheelBrakeDisc_R":
                    discR = tr.GetComponent<MeshRenderer>();
                    if (discR != null) discMatR = discR.material;
                    break;
                case "F4Effect_BrakeHeatGlow_L":
                    glowL = tr.GetComponent<MeshRenderer>();
                    if (glowL != null) glowMatL = glowL.material;
                    break;
                case "F4Effect_BrakeHeatGlow_R":
                    glowR = tr.GetComponent<MeshRenderer>();
                    if (glowR != null) glowMatR = glowR.material;
                    break;
                case "F4Effect_BrakeHeatLight_L": lightL = tr.GetComponent<Light>(); break;
                case "F4Effect_BrakeHeatLight_R": lightR = tr.GetComponent<Light>(); break;
            }
        }

        public void Update(
            Aircraft aircraft,
            ControlInputs inputs,
            LandingGear lgMainL,
            LandingGear lgMainR,
            float wheelSpdL,
            float wheelSpdR,
            float gearFoldProgress,
            float dt)
        {
            if (aircraft == null || dt <= 0f) return;

            bool brakeGlowEnabled = Plugin.EnableBrakeGlow == null || Plugin.EnableBrakeGlow.Value;
            if (!brakeGlowEnabled)
            {
                heatL = 0f;
                heatR = 0f;
                showcaseBlend = 0f;
                ApplySideVisuals(discL, ref discMatL, glowL, ref glowMatL, lightL, 0f, 0f, -1);
                ApplySideVisuals(discR, ref discMatR, glowR, ref glowMatR, lightR, 0f, 0f, +1);
                return;
            }

            flickerPhase += dt * 28f;

            bool showcaseOn = Plugin.EnableBrakeGlowShowcase != null && Plugin.EnableBrakeGlowShowcase.Value;
            if (aircraft.disabled || GameManager.gameState == GameState.Encyclopedia || GameManager.gameState == GameState.Editor)
            {
                heatL = 0f;
                heatR = 0f;
                showcaseBlend = showcaseOn ? 1f : 0f;
                bool hidden = gearFoldProgress >= 0.96f || aircraft.disabled;
                ApplySideVisuals(discL, ref discMatL, glowL, ref glowMatL, lightL, hidden ? 0f : showcaseBlend, 0f, -1);
                ApplySideVisuals(discR, ref discMatR, glowR, ref glowMatR, lightR, hidden ? 0f : showcaseBlend, 0f, +1);
                return;
            }

            float airSpeed = Mathf.Max(0f, aircraft.speed);
            float rawInputBrake = inputs != null ? Mathf.Clamp01(inputs.brake) : 0f;
            // Ignore small HOTAS/pedal axis noise below 10% deadzone
            if (rawInputBrake < 0.10f) rawInputBrake = 0f;
            float throttle = inputs != null ? Mathf.Clamp01(inputs.throttle) : 0f;
            float yaw = inputs != null ? Mathf.Clamp(inputs.yaw, -1f, 1f) : 0f;

            bool isRemote = aircraft.remoteSim;
            bool gearDown = gearFoldProgress < 0.08f && !aircraft.disabled;
            bool onGroundL = gearDown && lgMainL != null &&
                (isRemote ? (aircraft.radarAlt < 2.2f && gearFoldProgress < 0.04f) : lgMainL.WeightOnWheel(0.002f));
            bool onGroundR = gearDown && lgMainR != null &&
                (isRemote ? (aircraft.radarAlt < 2.2f && gearFoldProgress < 0.04f) : lgMainR.WeightOnWheel(0.002f));

            // Use LandingGear's true surface-relative speed (subtracts moving carrier deck velocity!)
            // and authoritative brakeStrength so parked jets on moving carriers NEVER cook their brakes.
            float relSpdL = (!isRemote && lgMainL != null)
                ? (onGroundL ? Mathf.Max(Mathf.Abs(ReadLgFloat(lgMainL, LgGroundSpeedField, 0f)), Mathf.Abs(ReadLgFloat(lgMainL, LgWheelSpeedField, 0f))) : Mathf.Abs(ReadLgFloat(lgMainL, LgWheelSpeedField, 0f)))
                : Mathf.Abs(wheelSpdL);
            float relSpdR = (!isRemote && lgMainR != null)
                ? (onGroundR ? Mathf.Max(Mathf.Abs(ReadLgFloat(lgMainR, LgGroundSpeedField, 0f)), Mathf.Abs(ReadLgFloat(lgMainR, LgWheelSpeedField, 0f))) : Mathf.Abs(ReadLgFloat(lgMainR, LgWheelSpeedField, 0f)))
                : Mathf.Abs(wheelSpdR);

            float lgBrakeL = (!isRemote && lgMainL != null) ? Mathf.Clamp01(ReadLgFloat(lgMainL, LgBrakeStrengthField, rawInputBrake)) : rawInputBrake;
            float lgBrakeR = (!isRemote && lgMainR != null) ? Mathf.Clamp01(ReadLgFloat(lgMainR, LgBrakeStrengthField, rawInputBrake)) : rawInputBrake;

            UpdateSideHeat(
                -1, onGroundL, ref prevOnGroundL, ref sideInitL,
                relSpdL, ref prevWheelSpdL, ref smoothDecelL, ref heatL,
                rawInputBrake, lgBrakeL, throttle, yaw, airSpeed, gearFoldProgress, dt);

            UpdateSideHeat(
                +1, onGroundR, ref prevOnGroundR, ref sideInitR,
                relSpdR, ref prevWheelSpdR, ref smoothDecelR, ref heatR,
                rawInputBrake, lgBrakeR, throttle, yaw, airSpeed, gearFoldProgress, dt);

            // Gear retraction snubber braking pulse (automatic wheel-spin brake upon gear-up)
            bool isRetractingSnub = gearFoldProgress > 0.16f && gearFoldProgress < 0.72f;
            if (isRetractingSnub && !wasRetractSnubbed)
            {
                float spinMax = Mathf.Max(relSpdL, relSpdR);
                if (spinMax > 30f)
                {
                    float snubPulse = Mathf.Clamp01((spinMax - 30f) / 55f) * 0.14f;
                    heatL = Mathf.Clamp01(heatL + snubPulse);
                    heatR = Mathf.Clamp01(heatR + snubPulse);
                }
            }
            wasRetractSnubbed = isRetractingSnub;

            showcaseBlend = Mathf.MoveTowards(showcaseBlend, showcaseOn ? 1f : 0f, dt * (showcaseOn ? 1.8f : 0.7f));

            float dispL = Mathf.Clamp01(Mathf.Max(heatL, showcaseBlend));
            float dispR = Mathf.Clamp01(Mathf.Max(heatR, showcaseBlend));

            // Hide thermal bloom & lights completely if gear is fully tucked inside wing bays
            bool gearHidden = gearFoldProgress >= 0.96f;
            ApplySideVisuals(discL, ref discMatL, glowL, ref glowMatL, lightL, gearHidden ? 0f : dispL, relSpdL, -1);
            ApplySideVisuals(discR, ref discMatR, glowR, ref glowMatR, lightR, gearHidden ? 0f : dispR, relSpdR, +1);
        }

        private static void UpdateSideHeat(
            int sideSign,
            bool onGround,
            ref bool prevOnGround,
            ref bool initialized,
            float absSpd,
            ref float prevWheelSpd,
            ref float smoothDecel,
            ref float heat,
            float rawInputBrake,
            float lgBrakeStrength,
            float throttle,
            float yaw,
            float airSpeed,
            float gearFoldProgress,
            float dt)
        {
            if (!initialized)
            {
                initialized = true;
                prevOnGround = onGround;
                prevWheelSpd = absSpd;
                smoothDecel = 0f;
                return;
            }

            float rawDecel = Mathf.Max(0f, (prevWheelSpd - absSpd) / Mathf.Max(0.01f, dt));
            smoothDecel = Mathf.Lerp(smoothDecel, Mathf.Min(rawDecel, 35f), Mathf.Clamp01(dt * 6f));
            prevWheelSpd = absSpd;

            // Mild touchdown spin-up pre-warm on high-speed landing contact (does not glow without actual braking)
            if (onGround && !prevOnGround && absSpd > 42f)
            {
                heat = Mathf.Clamp01(heat + Mathf.Clamp01((absSpd - 42f) / 48f) * 0.06f);
            }
            prevOnGround = onGround;

            if (onGround && absSpd > 14f)
            {
                // Require genuine braking input/force; ignore taxi / low-speed braking (<= 14 m/s)
                float baseBrake = Mathf.Max(rawInputBrake, lgBrakeStrength > 0.22f ? lgBrakeStrength : 0f);

                // Heavy landing rollout braking assist only during hard high-speed deceleration
                if (absSpd > 26f && throttle < 0.12f && smoothDecel > 5.0f && (rawInputBrake > 0.15f || lgBrakeStrength > 0.20f))
                {
                    float rolloutBrake = Mathf.InverseLerp(5.0f, 14.0f, smoothDecel) * 0.72f;
                    baseBrake = Mathf.Max(baseBrake, rolloutBrake);
                }

                // Differential pedal braking contribution
                float diffMult = 1f + (sideSign < 0 ? -yaw : yaw) * 0.35f;
                float effBrake = Mathf.Clamp01(baseBrake * Mathf.Clamp(diffMult, 0.50f, 1.35f));

                // Progressive kinetic friction heating: light taps & taxiing stay dark (< 0.22),
                // sustained heavy landing rollout builds cherry-red -> orange-hot over ~3-5s.
                if (effBrake > 0.12f)
                {
                    float spdFrac = Mathf.Clamp01((absSpd - 14f) / 68f);
                    float kineticHeat = effBrake * spdFrac * (0.28f + 0.72f * spdFrac) * 0.48f;
                    heat = Mathf.Clamp01(heat + kineticHeat * dt);
                }
            }

            // Natural radiative (T^4-like) + convective cooling: fades visibly from bright orange to dark in ~6-10s once stopped
            float radiativeCool = 0.095f * heat * heat;
            float convectiveCool = (gearFoldProgress > 0.75f)
                ? 0.032f
                : (0.048f + Mathf.Clamp01(airSpeed / 80f) * 0.145f);
            heat = Mathf.MoveTowards(heat, 0f, (convectiveCool + radiativeCool) * dt);
        }

        private void ApplySideVisuals(MeshRenderer discMr, ref Material discMat, MeshRenderer glowMr, ref Material glowMat, Light glowLight, float heat, float wheelSpeed, int sideSign)
        {
            const float GlowStart = 0.22f;
            const float BloomStart = 0.28f;
            const float LightStart = 0.30f;

            bool visible = heat > GlowStart && discMr != null && discMr.gameObject.activeInHierarchy;

            if (discMr != null)
            {
                if (discMat == null) discMat = discMr.material;

                Color emitCol = Color.black;
                Color baseCol = new Color(0.20f, 0.21f, 0.23f, 1f);
                if (visible)
                {
                    float t = Mathf.InverseLerp(GlowStart, 1.0f, heat);
                    float tHot = Mathf.Pow(t, 1.55f);

                    // Smooth fade-in from dark steel -> deep cherry red -> vivid glowing red-orange -> white-hot RTO orange-yellow
                    Color cherry = new Color(1.45f, 0.11f, 0.012f, 1f);
                    Color redOrange = new Color(3.60f, 0.68f, 0.065f, 1f);
                    Color orangeYellow = new Color(6.40f, 2.05f, 0.34f, 1f);

                    if (t < 0.22f)
                        emitCol = Color.Lerp(Color.black, cherry, t / 0.22f);
                    else if (t < 0.58f)
                        emitCol = Color.Lerp(cherry, redOrange, (t - 0.22f) / 0.36f);
                    else
                        emitCol = Color.Lerp(redOrange, orangeYellow, (t - 0.58f) / 0.42f);

                    if (wheelSpeed > 10f)
                    {
                        float shimmer = 0.94f + 0.06f * Mathf.Sin(flickerPhase + sideSign * 1.1f);
                        emitCol *= shimmer;
                    }
                    emitCol.a = 1f;
                    baseCol = Color.Lerp(baseCol, new Color(0.75f, 0.16f, 0.04f, 1f), tHot * 0.85f);
                }

                if (discMat != null)
                {
                    if (discMat.HasProperty("_EmissionColor"))
                    {
                        if (visible) discMat.EnableKeyword("_EMISSION");
                        discMat.SetColor("_EmissionColor", emitCol);
                    }
                    if (discMat.HasProperty("_BaseColor")) discMat.SetColor("_BaseColor", baseCol);
                    if (discMat.HasProperty("_Color")) discMat.SetColor("_Color", baseCol);
                }
            }

            if (glowMr != null)
            {
                bool showBloom = visible && heat > BloomStart;
                if (glowMr.enabled != showBloom) glowMr.enabled = showBloom;
                if (showBloom)
                {
                    float g = Mathf.InverseLerp(BloomStart, 1.0f, heat);
                    float gCurve = Mathf.Pow(g, 0.95f);
                    Color bloomCol = Color.Lerp(
                        new Color(0.95f, 0.10f, 0.01f, 1f),
                        new Color(2.40f, 0.82f, 0.16f, 1f),
                        g * g);
                    float shimmer = 0.94f + 0.06f * Mathf.Cos(flickerPhase * 1.15f + sideSign);
                    float hdrGain = Mathf.Lerp(0.45f, 1.85f, gCurve) * shimmer;
                    bloomCol.r *= hdrGain;
                    bloomCol.g *= hdrGain;
                    bloomCol.b *= hdrGain;
                    bloomCol.a = Mathf.Clamp01(0.85f * gCurve);

                    if (glowMat == null) glowMat = glowMr.material;
                    if (glowMat != null)
                    {
                        if (glowMat.HasProperty("_BaseColor")) glowMat.SetColor("_BaseColor", bloomCol);
                        if (glowMat.HasProperty("_Color")) glowMat.SetColor("_Color", bloomCol);
                    }
                }
            }

            if (glowLight != null)
            {
                bool showLight = visible && heat > LightStart;
                if (glowLight.enabled != showLight) glowLight.enabled = showLight;
                if (showLight)
                {
                    float lt = Mathf.InverseLerp(LightStart, 1.0f, heat);
                    glowLight.color = Color.Lerp(
                        new Color(1.00f, 0.18f, 0.02f, 1f),
                        new Color(1.00f, 0.48f, 0.12f, 1f),
                        lt);
                    glowLight.intensity = Mathf.Pow(lt, 1.35f) * 2.4f;
                }
                else
                {
                    glowLight.intensity = 0f;
                }
            }
        }
    }

    // =========================================================================
    // DYNAMIC F-4E NOSE KILL-MARK STENCILS (AIRCRAFT & GROUND BOMB SILHOUETTES)
    // =========================================================================
    public static class F4KillMarkSystem
    {
        private static int liveAirKills;
        private static int liveGroundKills;
        private static int showcaseStage;

        private static readonly (int air, int ground)[] ShowcasePresets =
        {
            (0, 0),
            (5, 30),   // 5 Plane icons + 3 Bomb icons
            (12, 80),  // 12 Plane icons + 8 Bomb icons
            (24, 160), // 24 Plane icons + 16 Bomb icons (40 icons, compact scale test)
        };

        public static int AirKills => showcaseStage > 0 ? ShowcasePresets[showcaseStage].air : liveAirKills;
        public static int GroundKills => showcaseStage > 0 ? ShowcasePresets[showcaseStage].ground : liveGroundKills;
        public static int ShowcaseStage => showcaseStage;
        public static int Revision { get; private set; }
        public static bool IsSafeReturnActive { get; private set; }

        private static Texture2D PlaneKillTex;
        private static Texture2D BombKillTex;
        private static Material PlaneKillMat;
        private static Material BombKillMat;

        private struct CheekTri
        {
            public Vector3 V0, V1, V2, Nrm;
            public float MinY, MaxY, MinZ, MaxZ;
        }

        private static Mesh CachedSourceZoneMesh;
        private static readonly List<CheekTri> PortCheekTris = new List<CheekTri>(128);

        public static void NotifySortieSpawned()
        {
            IsSafeReturnActive = false;
        }

        public static void MarkSafeReturn()
        {
            if (!IsSafeReturnActive)
            {
                IsSafeReturnActive = true;
                Plugin.Log?.LogInfo($"[F4E KillMarks] Safe RTB / exit recorded (preserving Air={liveAirKills}, Ground={liveGroundKills}).");
            }
        }

        public static void ResetKills(string reason)
        {
            IsSafeReturnActive = false;
            if (liveAirKills == 0 && liveGroundKills == 0 && showcaseStage == 0)
                return;

            liveAirKills = 0;
            liveGroundKills = 0;
            showcaseStage = 0;
            if (Plugin.EnableKillMarkShowcase != null && Plugin.EnableKillMarkShowcase.Value)
                Plugin.EnableKillMarkShowcase.Value = false;
            Revision++;
            Plugin.Log?.LogInfo($"[F4E KillMarks] Reset kill marks ({reason}).");
            RefreshActiveLocalPlayerMarks();
        }

        public static void SetShowcaseStage(int stage, bool showHudReport)
        {
            int clamped = Mathf.Clamp(stage, 0, ShowcasePresets.Length - 1);
            if (showcaseStage == clamped) return;

            showcaseStage = clamped;
            if (Plugin.EnableKillMarkShowcase != null && Plugin.EnableKillMarkShowcase.Value != (clamped > 0))
                Plugin.EnableKillMarkShowcase.Value = clamped > 0;
            Revision++;
            RefreshActiveLocalPlayerMarks();

            string msg = clamped > 0
                ? $"Kill Mark Showcase ({clamped}/3): {AirKills} Planes + {GroundKills / 10} Bombs ({GroundKills} Ground)"
                : $"Kill Mark Showcase Off (Live: {liveAirKills} Planes, {liveGroundKills / 10} Bombs)";
            Plugin.Log?.LogInfo($"[F4E KillMarks] {msg}");
            if (showHudReport)
                SceneSingleton<AircraftActionsReport>.i?.ReportText(msg, 3.5f);
        }

        public static void CycleShowcase(bool resetOnly)
        {
            int next = resetOnly ? 0 : (showcaseStage + 1) % ShowcasePresets.Length;
            SetShowcaseStage(next, showHudReport: true);
        }

        public static void RecordLocalPlayerKill(PersistentUnit killedUnit)
        {
            if (killedUnit == null) return;
            Aircraft ac = ResolveLocalPlayerF4();
            if (ac == null) return;

            // Never count friendlies or intercepted missiles as nose kill stencils
            try
            {
                var victimHq = killedUnit.GetHQ();
                if (victimHq != null && ac.NetworkHQ != null && victimHq == ac.NetworkHQ)
                    return;
            }
            catch { }

            if (killedUnit.unit is Missile)
                return;

            bool isAir = (killedUnit.unit is Aircraft) || (killedUnit.definition is AircraftDefinition);
            if (isAir) liveAirKills++;
            else liveGroundKills++;
            Revision++;

            Plugin.Log?.LogInfo($"[F4E KillMarks] Recorded {(isAir ? "AIR" : "GROUND")} kill -> Air={liveAirKills}, Ground={liveGroundKills} (Bombs={liveGroundKills / 10})");
            RefreshActiveLocalPlayerMarks();
        }

        private static Aircraft ResolveLocalPlayerF4()
        {
            try
            {
                if (GameManager.GetLocalAircraft(out Aircraft localAc) && F4Loader.IsF4Aircraft(localAc))
                    return localAc;
            }
            catch { }

            var hudAc = SceneSingleton<CombatHUD>.i?.aircraft;
            if (hudAc != null && F4Loader.IsF4Aircraft(hudAc))
                return hudAc;

            return null;
        }

        private static void RefreshActiveLocalPlayerMarks()
        {
            Aircraft ac = ResolveLocalPlayerF4();
            if (ac == null) return;
            Transform vr = FindVisualRoot(ac);
            if (vr != null) SyncKillMarksOnAircraft(ac, vr);
        }

        private static Transform FindVisualRoot(Aircraft ac)
        {
            if (ac == null) return null;
            if (ac.cockpit != null)
            {
                var tr = ac.cockpit.transform.Find("F4E_Phantom_VisualRoot");
                if (tr != null) return tr;
            }
            return ac.transform.Find("F4E_Phantom_VisualRoot");
        }

        public static void SyncKillMarksOnAircraft(Aircraft aircraft, Transform visualRoot)
        {
            if (aircraft == null || visualRoot == null) return;
            Transform zoneTr = visualRoot.Find("F4E_Airframe_Visual/F4E_Zone_CockpitFwd")
                ?? visualRoot.Find("F4E_Zone_CockpitFwd");
            if (zoneTr == null)
            {
                foreach (var tr in visualRoot.GetComponentsInChildren<Transform>(true))
                {
                    if (tr != null && tr.name == "F4E_Zone_CockpitFwd")
                    {
                        zoneTr = tr;
                        break;
                    }
                }
            }
            if (zoneTr == null) return;

            Transform marksTr = zoneTr.Find("F4E_Cockpit_KillMarks");
            int bombIcons = GroundKills / 10;
            int totalIcons = AirKills + bombIcons;
            if (totalIcons <= 0)
            {
                if (marksTr != null) marksTr.gameObject.SetActive(false);
                return;
            }

            if (marksTr == null)
            {
                var go = new GameObject("F4E_Cockpit_KillMarks") { layer = zoneTr.gameObject.layer };
                go.transform.SetParent(zoneTr, false);
                go.transform.localPosition = Vector3.zero;
                go.transform.localRotation = Quaternion.identity;
                go.transform.localScale = Vector3.one;
                go.AddComponent<MeshFilter>();
                var mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterials = new[] { GetOrCreatePlaneKillMaterial(), GetOrCreateBombKillMaterial() };
                mr.shadowCastingMode = ShadowCastingMode.Off;
                mr.receiveShadows = true;
                marksTr = go.transform;
            }

            var mf = marksTr.GetComponent<MeshFilter>();
            var rend = marksTr.GetComponent<MeshRenderer>();
            if (mf == null || rend == null) return;

            Mesh srcMesh = ResolveIntactZoneMesh(zoneTr);
            if (srcMesh == null) return;

            if (mf.sharedMesh != null)
                UnityEngine.Object.Destroy(mf.sharedMesh);

            Mesh decalMesh = BuildKillMarksMesh(srcMesh, AirKills, GroundKills);
            if (decalMesh == null)
            {
                marksTr.gameObject.SetActive(false);
                return;
            }

            mf.sharedMesh = decalMesh;
            rend.sharedMaterials = new[] { GetOrCreatePlaneKillMaterial(), GetOrCreateBombKillMaterial() };
            marksTr.gameObject.SetActive(true);
        }

        private static Mesh ResolveIntactZoneMesh(Transform zoneTr)
        {
            var variants = F4AirframeBreachCache.GetVariants(zoneTr.name);
            if (variants != null && variants.IntactMesh != null)
                return variants.IntactMesh;
            var mf = zoneTr.GetComponent<MeshFilter>();
            return mf != null ? mf.sharedMesh : null;
        }

        private static void EnsurePortCheekCache(Mesh srcMesh)
        {
            if (srcMesh == null) return;
            if (CachedSourceZoneMesh == srcMesh && PortCheekTris.Count > 0) return;

            CachedSourceZoneMesh = srcMesh;
            PortCheekTris.Clear();

            Vector3[] verts = srcMesh.vertices;
            int[] tris = srcMesh.triangles;
            for (int t = 0; t < tris.Length; t += 3)
            {
                Vector3 v0 = verts[tris[t]];
                Vector3 v1 = verts[tris[t + 1]];
                Vector3 v2 = verts[tris[t + 2]];
                Vector3 c = (v0 + v1 + v2) * (1f / 3f);
                if (c.x > -0.15f || c.z < 4.90f || c.z > 6.50f || c.y < 0.34f || c.y > 0.90f)
                    continue;

                Vector3 n = Vector3.Cross(v1 - v0, v2 - v0);
                if (n.sqrMagnitude < 1e-10f) continue;
                n.Normalize();
                if (n.x > -0.45f) continue;

                PortCheekTris.Add(new CheekTri
                {
                    V0 = v0,
                    V1 = v1,
                    V2 = v2,
                    Nrm = n,
                    MinY = Mathf.Min(v0.y, Mathf.Min(v1.y, v2.y)) - 0.015f,
                    MaxY = Mathf.Max(v0.y, Mathf.Max(v1.y, v2.y)) + 0.015f,
                    MinZ = Mathf.Min(v0.z, Mathf.Min(v1.z, v2.z)) - 0.015f,
                    MaxZ = Mathf.Max(v0.z, Mathf.Max(v1.z, v2.z)) + 0.015f
                });
            }
        }

        private static bool SampleCheekSurface(Mesh srcMesh, int sideSign, float y, float z, out Vector3 outPos, out Vector3 outNorm)
        {
            EnsurePortCheekCache(srcMesh);
            float bestPortX = float.MaxValue;
            Vector3 bestNorm = new Vector3(-0.92f, 0.35f, 0.12f).normalized;
            bool found = false;

            for (int i = 0; i < PortCheekTris.Count; i++)
            {
                var tr = PortCheekTris[i];
                if (y < tr.MinY || y > tr.MaxY || z < tr.MinZ || z > tr.MaxZ) continue;

                Vector3 v0 = tr.V0, v1 = tr.V1, v2 = tr.V2;
                float denom = (v1.z - v2.z) * (v0.y - v2.y) + (v2.y - v1.y) * (v0.z - v2.z);
                if (Mathf.Abs(denom) < 1e-7f) continue;

                float w0 = ((v1.z - v2.z) * (y - v2.y) + (v2.y - v1.y) * (z - v2.z)) / denom;
                float w1 = ((v2.z - v0.z) * (y - v2.y) + (v0.y - v2.y) * (z - v2.z)) / denom;
                float w2 = 1f - w0 - w1;
                if (w0 >= -0.02f && w1 >= -0.02f && w2 >= -0.02f)
                {
                    float x = w0 * v0.x + w1 * v1.x + w2 * v2.x;
                    if (!found || x < bestPortX)
                    {
                        bestPortX = x;
                        bestNorm = tr.Nrm;
                        found = true;
                    }
                }
            }

            if (!found)
            {
                // Fallback linear fuselage cheek fit over Z=[5.15..6.30], Y=[0.44..0.78]
                float portX = -Mathf.Lerp(0.61f, 0.38f, Mathf.InverseLerp(5.15f, 6.25f, z)) + Mathf.InverseLerp(0.46f, 0.76f, y) * 0.085f;
                outPos = new Vector3(sideSign < 0 ? portX : -portX, y, z);
                outNorm = new Vector3(sideSign < 0 ? -0.92f : 0.92f, 0.34f, 0.14f).normalized;
                return false;
            }

            if (sideSign < 0)
            {
                outPos = new Vector3(bestPortX, y, z);
                outNorm = bestNorm;
            }
            else
            {
                outPos = new Vector3(-bestPortX, y, z);
                outNorm = new Vector3(-bestNorm.x, bestNorm.y, bestNorm.z);
            }
            return true;
        }

        private static Mesh BuildKillMarksMesh(Mesh srcMesh, int airKills, int groundKills)
        {
            int bombIcons = groundKills / 10;
            if (srcMesh == null || (airKills <= 0 && bombIcons <= 0)) return null;

            // Compute compact row packing inside Z=[5.18..5.90], Y=[0.47..0.75] (ahead of boarding hatch at Z<=5.11 and aft of radome cheek cut)
            const float zFrontStart = 5.89f;
            const float zBackLimit = 5.18f;
            const float yTopRow = 0.722f;
            const float yBotLimit = 0.465f;

            float spanZ = zFrontStart - zBackLimit;
            float spanY = yTopRow - yBotLimit;

            // Adapt stencil size cleanly if player racks up huge multi-sortie kill counts
            int totalIcons = airKills + bombIcons;
            int maxCols;
            float iconSize, stepZ, stepY;
            if (totalIcons <= 32)
            {
                iconSize = 0.062f; stepZ = 0.068f; stepY = 0.070f;
            }
            else if (totalIcons <= 60)
            {
                iconSize = 0.048f; stepZ = 0.053f; stepY = 0.056f;
            }
            else
            {
                iconSize = 0.038f; stepZ = 0.042f; stepY = 0.045f;
            }

            maxCols = Mathf.Max(1, Mathf.FloorToInt(spanZ / stepZ) + 1);
            int maxRows = Mathf.Max(1, Mathf.FloorToInt(spanY / stepY) + 1);

            int airRowsUsed = airKills > 0 ? Mathf.CeilToInt(airKills / (float)maxCols) : 0;
            int groundStartRow = Mathf.Min(Mathf.Max(0, maxRows - 1), airRowsUsed);

            var verts = new List<Vector3>(256);
            var norms = new List<Vector3>(256);
            var uvs = new List<Vector2>(256);
            var sub0Tris = new List<int>(256); // Plane kills
            var sub1Tris = new List<int>(256); // Bomb ground kills

            void EmitPatch(int sideSign, float cy, float cz, List<int> triList)
            {
                float hz = iconSize * 0.50f;
                float hy = iconSize * 0.52f;
                int baseV = verts.Count;

                // 3x3 curved grid bends flush across the contoured fuselage cheek
                for (int iy = 0; iy <= 2; iy++)
                {
                    float fy = iy * 0.5f;
                    float py = cy + Mathf.Lerp(-hy, hy, fy);
                    for (int iz = 0; iz <= 2; iz++)
                    {
                        float fz = iz * 0.5f;
                        // Port: u=0 is aft (-Z), u=1 is fwd (+Z); Starboard: u=0 is fwd (+Z), u=1 is aft (-Z)
                        float pz = sideSign < 0
                            ? cz + Mathf.Lerp(-hz, hz, fz)
                            : cz + Mathf.Lerp(hz, -hz, fz);
                        SampleCheekSurface(srcMesh, sideSign, py, pz, out Vector3 p, out Vector3 n);
                        verts.Add(p + n * 0.0032f);
                        norms.Add(n);
                        uvs.Add(new Vector2(fz, fy));
                    }
                }

                for (int iy = 0; iy < 2; iy++)
                {
                    for (int iz = 0; iz < 2; iz++)
                    {
                        int a = baseV + iy * 3 + iz;
                        int b = a + 1;
                        int c = a + 3;
                        int d = c + 1;

                        Vector3 nRef = norms[a];
                        AddOrientedTri(triList, verts, nRef, a, b, c);
                        AddOrientedTri(triList, verts, nRef, b, d, c);
                    }
                }
            }

            int maxRenderAir = Mathf.Min(airKills, maxCols * maxRows);
            for (int k = 0; k < maxRenderAir; k++)
            {
                int row = k / maxCols;
                int col = k % maxCols;
                float cy = yTopRow - row * stepY;
                float cz = zFrontStart - col * stepZ;
                EmitPatch(-1, cy, cz, sub0Tris);
                EmitPatch( 1, cy, cz, sub0Tris);
            }

            int remainingRows = Mathf.Max(1, maxRows - groundStartRow);
            int maxRenderGround = Mathf.Min(bombIcons, maxCols * remainingRows);
            for (int k = 0; k < maxRenderGround; k++)
            {
                int row = groundStartRow + (k / maxCols);
                int col = k % maxCols;
                float cy = yTopRow - row * stepY;
                float cz = zFrontStart - col * stepZ;
                EmitPatch(-1, cy, cz, sub1Tris);
                EmitPatch( 1, cy, cz, sub1Tris);
            }

            if (sub0Tris.Count == 0 && sub1Tris.Count == 0)
                return null;

            var m = new Mesh { name = "F4E_KillMarks_Mesh" };
            m.SetVertices(verts);
            m.SetNormals(norms);
            m.SetUVs(0, uvs);
            m.subMeshCount = 2;
            m.SetTriangles(sub0Tris, 0, false);
            m.SetTriangles(sub1Tris, 1, false);
            m.RecalculateTangents();
            m.RecalculateBounds();
            return m;
        }

        private static void AddOrientedTri(List<int> tris, List<Vector3> verts, Vector3 outNorm, int i0, int i1, int i2)
        {
            Vector3 triN = Vector3.Cross(verts[i1] - verts[i0], verts[i2] - verts[i0]);
            if (Vector3.Dot(triN, outNorm) >= 0f)
            {
                tris.Add(i0); tris.Add(i1); tris.Add(i2);
            }
            else
            {
                tris.Add(i0); tris.Add(i2); tris.Add(i1);
            }
        }

        private static Material GetOrCreatePlaneKillMaterial()
        {
            if (PlaneKillMat != null) return PlaneKillMat;
            if (PlaneKillTex == null) PlaneKillTex = BuildPlaneStencilTexture();
            PlaneKillMat = CreateStencilDecalMaterial("F4E_Cockpit_KillMarkPlane_Mat", PlaneKillTex);
            return PlaneKillMat;
        }

        private static Material GetOrCreateBombKillMaterial()
        {
            if (BombKillMat != null) return BombKillMat;
            if (BombKillTex == null) BombKillTex = BuildBombStencilTexture();
            BombKillMat = CreateStencilDecalMaterial("F4E_Cockpit_KillMarkBomb_Mat", BombKillTex);
            return BombKillMat;
        }

        private static Material CreateStencilDecalMaterial(string matName, Texture2D tex)
        {
            return F4CockpitDamageAssets.MakeTransparentOverlayMaterial(
                matName,
                tex,
                0.25f,
                new Color(0.94f, 0.95f, 0.96f, 1f),
                Color.black,
                3005,
                backFaceCull: false);
        }

        private static Texture2D BuildPlaneStencilTexture()
        {
            const int S = 256;
            float[] mask = new float[S * S];
            Texture2D src = F4Loader.LoadTexture("f4e_icon.png", false);
            if (src != null)
            {
                int sw = src.width, sh = src.height;
                Color32[] sPx = src.GetPixels32();
                for (int y = 0; y < S; y++)
                {
                    float syF = (y / (float)(S - 1)) * (sh - 1);
                    int sy0 = Mathf.Clamp(Mathf.FloorToInt(syF), 0, sh - 1);
                    int sy1 = Mathf.Min(sh - 1, sy0 + 1);
                    float ty = syF - sy0;
                    for (int x = 0; x < S; x++)
                    {
                        float sxF = (x / (float)(S - 1)) * (sw - 1);
                        int sx0 = Mathf.Clamp(Mathf.FloorToInt(sxF), 0, sw - 1);
                        int sx1 = Mathf.Min(sw - 1, sx0 + 1);
                        float tx = sxF - sx0;

                        float a00 = sPx[sy0 * sw + sx0].a / 255f;
                        float a10 = sPx[sy0 * sw + sx1].a / 255f;
                        float a01 = sPx[sy1 * sw + sx0].a / 255f;
                        float a11 = sPx[sy1 * sw + sx1].a / 255f;
                        mask[y * S + x] = Mathf.Lerp(Mathf.Lerp(a00, a10, tx), Mathf.Lerp(a01, a11, tx), ty);
                    }
                }
            }
            return RenderOutlinedStencilTexture("F4E_KillIcon_Plane", mask, S);
        }

        private static Texture2D BuildBombStencilTexture()
        {
            const int S = 256;
            float[] mask = null;

            if (TryFindNativeBombSprite(out Sprite bombSprite) && TryExtractSpriteMask(bombSprite, S, out float[] spriteMask))
            {
                mask = spriteMask;
            }
            else
            {
                mask = BuildProceduralBombMask(S);
            }

            return RenderOutlinedStencilTexture("F4E_KillIcon_Bomb", mask, S);
        }

        private static bool TryFindNativeBombSprite(out Sprite sprite)
        {
            sprite = null;
            var enc = Encyclopedia.i;
            if (enc == null || enc.weaponMounts == null) return false;

            string[] preferred = { "bomb_500_single", "bomb_250_triple", "bomb_125_triple", "PAB250", "GPO-500", "bomb" };
            for (int p = 0; p < preferred.Length; p++)
            {
                string kw = preferred[p];
                for (int i = 0; i < enc.weaponMounts.Count; i++)
                {
                    var m = enc.weaponMounts[i];
                    if (m == null || m.info == null || m.info.weaponIcon == null) continue;
                    string key = (m.jsonKey ?? m.name ?? m.info.weaponName ?? "");
                    if (key.IndexOf(kw, StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        sprite = m.info.weaponIcon;
                        return true;
                    }
                }
            }
            return false;
        }

        private static bool TryExtractSpriteMask(Sprite sp, int S, out float[] mask)
        {
            mask = null;
            if (sp == null || sp.texture == null || sp.packed) return false;
            Texture2D srcTex = sp.texture;
            if (srcTex.width <= 0 || srcTex.height <= 0) return false;

            RenderTexture rt = null;
            RenderTexture prev = RenderTexture.active;
            Texture2D readTex = null;
            try
            {
                Rect r = sp.textureRect;
                if (r.width < 8f || r.height < 8f) return false;

                rt = RenderTexture.GetTemporary(S, S, 0, RenderTextureFormat.ARGB32);
                Vector2 scale = new Vector2(r.width / srcTex.width, r.height / srcTex.height);
                Vector2 offset = new Vector2(r.x / srcTex.width, r.y / srcTex.height);
                Graphics.Blit(srcTex, rt, scale, offset);

                RenderTexture.active = rt;
                readTex = new Texture2D(S, S, TextureFormat.RGBA32, false);
                readTex.ReadPixels(new Rect(0, 0, S, S), 0, 0);
                readTex.Apply(false, false);

                Color32[] px = readTex.GetPixels32();
                mask = new float[S * S];
                int solidCount = 0;
                for (int i = 0; i < px.Length; i++)
                {
                    float a = px[i].a / 255f;
                    mask[i] = a;
                    if (a > 0.35f) solidCount++;
                }

                float fill = solidCount / (float)px.Length;
                return fill >= 0.03f && fill <= 0.72f;
            }
            catch
            {
                mask = null;
                return false;
            }
            finally
            {
                RenderTexture.active = prev;
                if (rt != null) RenderTexture.ReleaseTemporary(rt);
                if (readTex != null) UnityEngine.Object.Destroy(readTex);
            }
        }

        private static float[] BuildProceduralBombMask(int S)
        {
            float[] mask = new float[S * S];
            const float cosA = 0.70710678f;
            const float sinA = 0.70710678f;

            for (int py = 0; py < S; py++)
            {
                float ny = (py / (float)(S - 1)) * 2f - 1f;
                for (int px = 0; px < S; px++)
                {
                    float nx = (px / (float)(S - 1)) * 2f - 1f;
                    // Align classic USAF mission bomb diagonally pointing nose-down (+X, -Y)
                    float ax = (nx * cosA - ny * sinA);   // along bomb axis: +nose, -tail
                    float perp = (nx * sinA + ny * cosA); // perpendicular radius

                    bool inside = false;

                    // Ogive nose + streamlined body + boat tail (ax in [-0.46, +0.62])
                    if (ax >= -0.46f && ax <= 0.62f)
                    {
                        float halfW;
                        if (ax > 0.24f)
                        {
                            float t = Mathf.Clamp01((0.62f - ax) / 0.38f);
                            halfW = 0.165f * Mathf.Sqrt(t);
                        }
                        else if (ax < -0.18f)
                        {
                            float t = Mathf.Clamp01((ax + 0.46f) / 0.28f);
                            halfW = Mathf.Lerp(0.068f, 0.165f, t);
                        }
                        else
                        {
                            halfW = 0.165f;
                        }
                        if (Mathf.Abs(perp) <= halfW) inside = true;
                    }

                    // Tail fins + stabilizing box shroud (ax in [-0.74, -0.32])
                    if (!inside && ax >= -0.74f && ax <= -0.32f)
                    {
                        float t = Mathf.Clamp01((-0.32f - ax) / 0.42f);
                        float finSpan = Mathf.Lerp(0.08f, 0.265f, t);
                        if (Mathf.Abs(perp) <= finSpan && (ax <= -0.58f || Mathf.Abs(perp) >= 0.045f))
                            inside = true;
                    }

                    // Small nose fuze tip
                    if (!inside && ax >= 0.61f && ax <= 0.69f && Mathf.Abs(perp) <= 0.032f)
                        inside = true;

                    mask[py * S + px] = inside ? 1f : 0f;
                }
            }
            return mask;
        }

        private static Texture2D RenderOutlinedStencilTexture(string texName, float[] fillMask, int S)
        {
            var tex = new Texture2D(S, S, TextureFormat.RGBA32, true, false)
            {
                name = texName,
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Trilinear
            };

            Color32[] px = new Color32[S * S];
            const int outlineR = 4;

            for (int y = 0; y < S; y++)
            {
                int row = y * S;
                for (int x = 0; x < S; x++)
                {
                    float a = fillMask[row + x];
                    if (a > 0.02f)
                    {
                        byte alpha = (byte)Mathf.Clamp(Mathf.RoundToInt(a * 255f), 0, 255);
                        px[row + x] = new Color32(242, 245, 248, alpha);
                        continue;
                    }

                    float maxNeighbor = 0f;
                    int yMin = Mathf.Max(0, y - outlineR);
                    int yMax = Mathf.Min(S - 1, y + outlineR);
                    int xMin = Mathf.Max(0, x - outlineR);
                    int xMax = Mathf.Min(S - 1, x + outlineR);
                    for (int ny = yMin; ny <= yMax; ny++)
                    {
                        int dy = ny - y;
                        int nRow = ny * S;
                        for (int nx = xMin; nx <= xMax; nx++)
                        {
                            int dx = nx - x;
                            if (dx * dx + dy * dy > outlineR * outlineR) continue;
                            float v = fillMask[nRow + nx];
                            if (v > maxNeighbor) maxNeighbor = v;
                        }
                    }

                    if (maxNeighbor > 0.15f)
                    {
                        byte oa = (byte)Mathf.Clamp(Mathf.RoundToInt(maxNeighbor * 225f), 0, 225);
                        px[row + x] = new Color32(18, 20, 22, oa);
                    }
                    else
                    {
                        px[row + x] = new Color32(0, 0, 0, 0);
                    }
                }
            }

            tex.SetPixels32(px);
            tex.Apply(true, false);
            return tex;
        }
    }
}
