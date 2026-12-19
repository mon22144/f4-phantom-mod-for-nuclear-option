using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;

namespace F4PhantomMod
{
    /// <summary>
    /// Shared conformal mesh builders, URP transparent overlay materials, procedural PCM SFX,
    /// and 2D fracture / arterial blood / CRT static rasterizers for the F-4E Phantom II cockpit.
    /// </summary>
    internal static class F4CockpitDamageAssets
    {
        public enum CanopyPaneKind
        {
            WindshieldFixed,
            CanopyFront,
            CanopyRear,
            HudCombiner
        }

        internal const int TEX_CRACK = 1024;
        internal const int TEX_BLOOD = 512;
        internal const int TEX_PANEL_BLOOD = 1024;
        internal const int TEX_RWR_CRACK = 512;
        internal const int TEX_MIRROR_W = 768;
        internal const int TEX_MIRROR_H = 256;
        internal const int TEX_GAUGE_CRACKS = 512;
        internal const int TEX_HELMET_DMG = 512;
        internal const int TEX_FP_VISOR = 512;
        internal const int TEX_MFD_W = 256;
        internal const int TEX_MFD_H = 128;

        private static readonly Dictionary<Mesh, Mesh> CachedCrackMeshes = new Dictionary<Mesh, Mesh>();
        private static readonly Dictionary<Mesh, Mesh> CachedBloodMeshes = new Dictionary<Mesh, Mesh>();
        private static Mesh CachedTacOverlayMesh;
        private static Mesh CachedBloodDecalsMesh;
        private static Mesh CachedRwrCrackMesh;
        private static Mesh CachedGaugeCracksAll;
        private static Mesh CachedWireLeftMesh;
        private static Mesh CachedWireRightMesh;
        private static Mesh CachedDebrisS1Mesh;
        private static Mesh CachedDebrisS2Mesh;
        private static Texture2D CachedDebrisPaletteTex;
        private static Texture2D CachedConcussionVignetteTex;
        private static Material CachedDebrisMat;
        private static Texture2D CachedMirrorCharmTex;
        private static Texture2D CachedMirrorCharmBumpTex;
        private static Material CachedMirrorCharmMetalMat;
        private static Material CachedMirrorCharmPaperMat;
        private static Mesh CachedMirrorCharmAnchorMesh;
        private static Mesh CachedMirrorCharmTagMesh;
        private static Mesh CachedMirrorCharmLocketFrameMesh;
        private static Mesh CachedMirrorCharmLocketPhotoMesh;
        private static Color32[] CachedCharmPhotoPixels;
        private static int CharmPhotoW;
        private static int CharmPhotoH;
        private static string CharmPhotoLoadedKey;
        private static bool MirrorCharmTextureDirty = true;
        internal static int MirrorCharmConfigVersion = 1;
        private static AudioClip CachedGlassShatterClip;
        private static AudioClip CachedAvionicsZapClip;
        private static AudioClip CachedBlastShockwaveClip;
        private static AudioClip CachedEarRingingClip;
        private static AudioClip CachedCharmClinkClip;
        private static Color32[] CachedVisorScratch;
        private static Color32[] CachedMfdCracksStage1;
        private static Color32[] CachedMfdCracksStage2;

        private static Color32[] CachedCrackAtlas;
        private static int CrackAtlasW;
        private static int CrackAtlasH;
        private static bool CrackAtlasTriedLoad;

        private static Color32[] CachedBloodAtlas;
        private static int BloodAtlasW;
        private static int BloodAtlasH;
        private static bool BloodAtlasTriedLoad;

        /// <summary>
        /// Creates a fast Unlit URP Transparent material (zero heavy PBR/shadow overdraw on canopy glass).
        /// </summary>
        public static Material MakeTransparentOverlayMaterial(
            string name,
            Texture2D tex,
            float smoothness,
            Color baseColor,
            Color emissionColor,
            int renderQueue,
            bool backFaceCull = false)
        {
            Shader sh = Shader.Find("Universal Render Pipeline/Unlit")
                ?? Shader.Find("Sprites/Default")
                ?? Shader.Find("Universal Render Pipeline/Lit")
                ?? Shader.Find("Standard");
            Material m = new Material(sh) { name = name };
            m.renderQueue = renderQueue;

            if (tex != null)
            {
                m.mainTexture = tex;
                if (m.HasProperty("_BaseMap")) m.SetTexture("_BaseMap", tex);
                if (m.HasProperty("_MainTex")) m.SetTexture("_MainTex", tex);
            }
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", baseColor);
            if (m.HasProperty("_Color")) m.SetColor("_Color", baseColor);
            if (m.HasProperty("_Cull")) m.SetFloat("_Cull", backFaceCull ? 2f : 0f);
            if (m.HasProperty("_Surface")) m.SetFloat("_Surface", 1f);
            if (m.HasProperty("_Blend")) m.SetFloat("_Blend", 0f);
            if (m.HasProperty("_ZWrite")) m.SetFloat("_ZWrite", 0f);
            if (m.HasProperty("_AlphaClip")) m.SetFloat("_AlphaClip", 0f);
            if (m.HasProperty("_SrcBlend")) m.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
            if (m.HasProperty("_DstBlend")) m.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
            if (m.HasProperty("_SrcBlendAlpha")) m.SetInt("_SrcBlendAlpha", (int)BlendMode.One);
            if (m.HasProperty("_DstBlendAlpha")) m.SetInt("_DstBlendAlpha", (int)BlendMode.OneMinusSrcAlpha);
            m.SetOverrideTag("RenderType", "Transparent");
            m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            m.DisableKeyword("_ALPHAPREMULTIPLY_ON");

            return m;
        }

        /// <summary>
        /// Builds a conformal single-shell overlay mesh with seam-free normalized [0..1] UVs
        /// over either the outer pane (for cracks) or inner pilot-facing pane (for interior blood).
        /// </summary>
        public static Mesh GetOrBuildConformalGlassMesh(Mesh src, CanopyPaneKind kind, bool innerBloodShell)
        {
            if (src == null) return null;
            var cache = innerBloodShell ? CachedBloodMeshes : CachedCrackMeshes;
            if (cache.TryGetValue(src, out Mesh existing) && existing != null)
                return existing;

            Vector3[] srcV = src.vertices;
            int[] srcT = src.triangles;
            if (srcV == null || srcT == null || srcT.Length < 3) return null;

            Bounds b = src.bounds;
            Vector3 domeOrigin = new Vector3(0f, b.min.y - 0.14f, b.center.z);
            float spanX = Mathf.Max(0.05f, b.size.x);
            float spanY = Mathf.Max(0.05f, b.size.y);
            float spanZ = Mathf.Max(0.05f, b.size.z);

            // Detect pilot-facing direction for flat HUD combiner vs radial dome direction for canopies
            Vector3 hudPilotDir = new Vector3(0f, 0.7071f, -0.7071f);
            float radialOffset = innerBloodShell ? -0.0018f : 0.0018f;

            var verts = new List<Vector3>(srcT.Length);
            var norms = new List<Vector3>(srcT.Length);
            var uvs = new List<Vector2>(srcT.Length);
            var tris = new List<int>(srcT.Length);

            void CollectPass(bool filterBySide)
            {
                verts.Clear();
                norms.Clear();
                uvs.Clear();
                tris.Clear();

                for (int t = 0; t + 2 < srcT.Length; t += 3)
                {
                    Vector3 v0 = srcV[srcT[t]];
                    Vector3 v1 = srcV[srcT[t + 1]];
                    Vector3 v2 = srcV[srcT[t + 2]];
                    Vector3 e1 = v1 - v0;
                    Vector3 e2 = v2 - v0;
                    Vector3 triCross = Vector3.Cross(e1, e2);
                    float area2 = triCross.sqrMagnitude;
                    if (area2 < 1e-12f) continue;
                    Vector3 triN = triCross / Mathf.Sqrt(area2);
                    Vector3 c = (v0 + v1 + v2) * (1f / 3f);

                    if (filterBySide && kind != CanopyPaneKind.HudCombiner)
                    {
                        float dot = Vector3.Dot(triN, c - domeOrigin);
                        if (innerBloodShell && dot > 0.02f) continue;
                        if (!innerBloodShell && dot < -0.02f) continue;
                    }

                    int baseIdx = verts.Count;
                    Vector3[] triPts = { v0, v1, v2 };
                    for (int k = 0; k < 3; k++)
                    {
                        Vector3 p = triPts[k];
                        Vector3 outN;
                        Vector2 uv;

                        if (kind == CanopyPaneKind.HudCombiner)
                        {
                            outN = hudPilotDir;
                            p += hudPilotDir * (innerBloodShell ? 0.0020f : 0.0012f);
                            float u = Mathf.Clamp01((p.x - b.min.x) / spanX);
                            float vCoord = Mathf.Clamp01((p.y - b.min.y) / spanY);
                            uv = new Vector2(u * 0.94f + 0.03f, vCoord * 0.94f + 0.03f);
                        }
                        else
                        {
                            Vector3 d = p - domeOrigin;
                            Vector3 rad = d.sqrMagnitude > 1e-6f ? d.normalized : Vector3.up;
                            p += rad * radialOffset;
                            outN = innerBloodShell ? -rad : rad;

                            float theta = Mathf.Atan2(d.x, Mathf.Max(0.05f, d.y));
                            float u = Mathf.Clamp01(0.5f + theta / (Mathf.PI * 0.90f));
                            float vCoord = Mathf.Clamp01((triPts[k].z - b.min.z) / spanZ);
                            uv = new Vector2(u * 0.94f + 0.03f, vCoord * 0.94f + 0.03f);
                        }

                        verts.Add(p);
                        norms.Add(outN);
                        uvs.Add(uv);
                    }

                    tris.Add(baseIdx);
                    tris.Add(baseIdx + 1);
                    tris.Add(baseIdx + 2);
                }
            }

            CollectPass(true);
            if (tris.Count < 3)
            {
                CollectPass(false);
            }

            Mesh m = new Mesh
            {
                name = src.name + (innerBloodShell ? "_BloodOverlay" : "_CrackOverlay")
            };
            if (verts.Count > 65000) m.indexFormat = IndexFormat.UInt32;
            m.SetVertices(verts);
            m.SetNormals(norms);
            m.SetUVs(0, uvs);
            m.SetTriangles(tris, 0);
            m.RecalculateBounds();
            cache[src] = m;
            return m;
        }

        /// <summary>
        /// Builds quads sitting 0.9mm in front of all 4 F-4E MFD / sub-display screens (slotMain, slotA, slotB, slotC)
        /// for displaying cracked CRT glass, rolling sync tear, and static snow.
        /// </summary>
        public static Mesh GetOrBuildTacScreenDamageOverlayMesh()
        {
            if (CachedTacOverlayMesh != null) return CachedTacOverlayMesh;

            var mb = new F4Loader.CockpitMeshBuilder();
            const float d = 0.0052f;

            void AddSlotQuad(Rect slot, Rect uvRect)
            {
                Vector3 p0 = F4Loader.PanelPt(slot.xMin, slot.yMin, d);
                Vector3 p1 = F4Loader.PanelPt(slot.xMax, slot.yMin, d);
                Vector3 p2 = F4Loader.PanelPt(slot.xMax, slot.yMax, d);
                Vector3 p3 = F4Loader.PanelPt(slot.xMin, slot.yMax, d);
                mb.Quad(p0, p1, p2, p3, F4Loader.PanelN,
                    new Vector2(uvRect.xMin, uvRect.yMin),
                    new Vector2(uvRect.xMax, uvRect.yMin),
                    new Vector2(uvRect.xMax, uvRect.yMax),
                    new Vector2(uvRect.xMin, uvRect.yMax));
            }

            // Screen rects matching BuildF4PanelCockpit exactly
            var slotMain = new Rect( 0.000f - 0.136f,  0.074f - 0.065f, 0.272f, 0.130f);
            var slotB    = new Rect( 0.000f - 0.051f, -0.086f - 0.043f, 0.102f, 0.086f);
            var slotC    = new Rect(-0.120f - 0.045f, -0.086f - 0.026f, 0.090f, 0.052f);
            var slotA    = new Rect( 0.122f - 0.047f, -0.086f - 0.024f, 0.094f, 0.048f);

            AddSlotQuad(slotMain, new Rect(0.01f, 0.02f, 0.98f, 0.96f));
            AddSlotQuad(slotB,    new Rect(0.28f, 0.04f, 0.44f, 0.56f));
            AddSlotQuad(slotC,    new Rect(0.02f, 0.04f, 0.34f, 0.50f));
            AddSlotQuad(slotA,    new Rect(0.64f, 0.04f, 0.34f, 0.50f));

            CachedTacOverlayMesh = mb.ToMesh("F4E_TacScreen_DmgOverlay");
            return CachedTacOverlayMesh;
        }

        /// <summary>
        /// Builds conformal interior arterial blood decal quads on the center glare coaming,
        /// side glare wings, gunsight casing top, and upper MFD brow inside F4E_PanelCockpit space.
        /// </summary>
        public static Mesh GetOrBuildCockpitBloodDecalsMesh()
        {
            if (CachedBloodDecalsMesh != null) return CachedBloodDecalsMesh;

            var mb = new F4Loader.CockpitMeshBuilder();

            // UV layout: upper half (v 0.5..1) = glare shield / gunsight / wings / brow,
            //            lower half (v 0..0.5) = avionics instrument panel face (MFDs + gauges)
            Vector2 G(float u, float v) => new Vector2(u, 0.5f + v * 0.5f);

            // 1. Center glare shield deck + forward coaming top (just above vinyl coaming at Y ~ 1.158..1.188)
            Vector3 gFL = new Vector3(-0.155f, 1.187f, 5.435f);
            Vector3 gFR = new Vector3( 0.155f, 1.187f, 5.435f);
            Vector3 gAR = new Vector3( 0.155f, 1.158f, 5.272f);
            Vector3 gAL = new Vector3(-0.155f, 1.158f, 5.272f);
            Vector3 gNorm = Vector3.Cross(gFR - gFL, gAL - gFL).normalized;
            mb.Quad(gFL, gFR, gAR, gAL, gNorm,
                G(0.08f, 0.55f), G(0.92f, 0.55f),
                G(0.92f, 0.12f), G(0.08f, 0.12f));

            // 2. Optical gunsight chassis top & rear overhang lip
            mb.Quad(
                new Vector3(-0.095f, 1.201f, 5.515f),
                new Vector3( 0.095f, 1.201f, 5.515f),
                new Vector3( 0.095f, 1.201f, 5.280f),
                new Vector3(-0.095f, 1.201f, 5.280f),
                Vector3.up,
                G(0.20f, 0.85f), G(0.80f, 0.85f),
                G(0.80f, 0.25f), G(0.20f, 0.25f));

            // 3. Left & Right glare shield wings
            mb.Quad(
                new Vector3(-0.352f, 1.063f, 5.415f),
                new Vector3(-0.172f, 1.102f, 5.435f),
                new Vector3(-0.172f, 1.087f, 5.275f),
                new Vector3(-0.352f, 1.048f, 5.275f),
                Vector3.up,
                G(0.04f, 0.45f), G(0.45f, 0.45f),
                G(0.45f, 0.05f), G(0.04f, 0.05f));

            mb.Quad(
                new Vector3(0.172f, 1.102f, 5.435f),
                new Vector3(0.352f, 1.063f, 5.415f),
                new Vector3(0.352f, 1.048f, 5.275f),
                new Vector3(0.172f, 1.087f, 5.275f),
                Vector3.up,
                G(0.55f, 0.45f), G(0.96f, 0.45f),
                G(0.96f, 0.05f), G(0.55f, 0.05f));

            // 4. Subtle mist streaks tucked under the glare overhang
            Vector3 pBL = F4Loader.PanelPt(-0.115f, 0.152f, 0.0045f);
            Vector3 pBR = F4Loader.PanelPt( 0.115f, 0.152f, 0.0045f);
            Vector3 pTR = F4Loader.PanelPt( 0.115f, 0.178f, 0.0045f);
            Vector3 pTL = F4Loader.PanelPt(-0.115f, 0.178f, 0.0045f);
            mb.Quad(pBL, pBR, pTR, pTL, F4Loader.PanelN,
                G(0.18f, 0.08f), G(0.82f, 0.08f),
                G(0.82f, 0.36f), G(0.18f, 0.36f));

            // 5. Avionics instrument panel face: blood sprayed across MFD glass + gauge faces
            //    (sits just in front of the MFD damage overlay at d=0.0052)
            const float dAv = 0.0060f;
            Vector3 aBL = F4Loader.PanelPt(-0.335f, -0.225f, dAv);
            Vector3 aBR = F4Loader.PanelPt( 0.335f, -0.225f, dAv);
            Vector3 aTR = F4Loader.PanelPt( 0.335f,  0.150f, dAv);
            Vector3 aTL = F4Loader.PanelPt(-0.335f,  0.150f, dAv);
            mb.Quad(aBL, aBR, aTR, aTL, F4Loader.PanelN,
                new Vector2(0.01f, 0.01f), new Vector2(0.99f, 0.01f),
                new Vector2(0.99f, 0.49f), new Vector2(0.01f, 0.49f));

            CachedBloodDecalsMesh = mb.ToMesh("F4E_Cockpit_BloodDecals");
            return CachedBloodDecalsMesh;
        }

        /// <summary>
        /// Builds a slightly curved glass crack overlay disc right in front of the AN/ALR-46 RWR scope face.
        /// </summary>
        public static Mesh GetOrBuildRwrCrackMesh()
        {
            if (CachedRwrCrackMesh != null) return CachedRwrCrackMesh;

            Vector3 rwrCenter = new Vector3(0.2220f, 1.1240f, 5.2180f);
            Vector3 rwrNorm = new Vector3(-0.29997840f, 0.27997984f, -0.91193434f).normalized;
            Vector3 rwrRight = new Vector3(0.94992579f, 0f, -0.31247559f).normalized;
            Vector3 rwrUp = Vector3.Cross(rwrRight, rwrNorm).normalized;

            var mb = new F4Loader.CockpitMeshBuilder();
            const float radius = 0.0342f;
            const int seg = 24;
            const float dCenter = -0.0024f;
            const float dRim = -0.0068f;

            Vector3 cPos = rwrCenter + rwrNorm * dCenter;
            for (int i = 0; i < seg; i++)
            {
                float a0 = 2f * Mathf.PI * i / seg;
                float a1 = 2f * Mathf.PI * (i + 1) / seg;
                float c0 = Mathf.Cos(a0), s0 = Mathf.Sin(a0);
                float c1 = Mathf.Cos(a1), s1 = Mathf.Sin(a1);

                Vector3 p0 = rwrCenter + rwrRight * (c0 * radius) + rwrUp * (s0 * radius) + rwrNorm * dRim;
                Vector3 p1 = rwrCenter + rwrRight * (c1 * radius) + rwrUp * (s1 * radius) + rwrNorm * dRim;
                Vector2 uC = new Vector2(0.5f, 0.5f);
                Vector2 u0 = new Vector2(0.5f + c0 * 0.46f, 0.5f + s0 * 0.46f);
                Vector2 u1 = new Vector2(0.5f + c1 * 0.46f, 0.5f + s1 * 0.46f);
                mb.Tri(cPos, p0, p1, rwrNorm, uC, u0, u1);
            }

            CachedRwrCrackMesh = mb.ToMesh("F4E_RWR_GlassCracks");
            return CachedRwrCrackMesh;
        }

        private struct GaugeDialSpec
        {
            public float u;
            public float v;
            public float r;
            public int cellIdx;
        }

        private static readonly GaugeDialSpec[] GaugeS1Dials =
        {
            new GaugeDialSpec { u = -0.183f, v =  0.042f, r = 0.020f, cellIdx = 0 },  // VVI
            new GaugeDialSpec { u = -0.183f, v = -0.014f, r = 0.019f, cellIdx = 1 },  // G-Meter
            new GaugeDialSpec { u =  0.252f, v =  0.104f, r = 0.021f, cellIdx = 2 },  // EGT
            new GaugeDialSpec { u =  0.196f, v =  0.044f, r = 0.022f, cellIdx = 3 },  // FuelFlow
        };

        private static readonly GaugeDialSpec[] GaugeS2Dials =
        {
            new GaugeDialSpec { u = -0.238f, v =  0.104f, r = 0.028f, cellIdx = 4 },  // IAS
            new GaugeDialSpec { u = -0.238f, v =  0.032f, r = 0.028f, cellIdx = 5 },  // Altimeter
            new GaugeDialSpec { u = -0.238f, v = -0.040f, r = 0.027f, cellIdx = 6 },  // HSI
            new GaugeDialSpec { u = -0.222f, v = -0.162f, r = 0.022f, cellIdx = 7 },  // AoA
            new GaugeDialSpec { u =  0.196f, v = -0.016f, r = 0.021f, cellIdx = 8 },  // Hyd Press
            new GaugeDialSpec { u =  0.250f, v = -0.016f, r = 0.021f, cellIdx = 9 },  // Util Press
        };

        private static readonly GaugeDialSpec[] GaugeS3Dials =
        {
            new GaugeDialSpec { u = -0.165f, v = -0.162f, r = 0.022f, cellIdx = 10 }, // Standby ADI
            new GaugeDialSpec { u =  0.200f, v =  0.104f, r = 0.021f, cellIdx = 11 }, // RPM
            new GaugeDialSpec { u =  0.250f, v =  0.044f, r = 0.022f, cellIdx = 12 }, // Fuel Totalizer
            new GaugeDialSpec { u =  0.232f, v = -0.162f, r = 0.024f, cellIdx = 13 }, // Cabin Alt
            new GaugeDialSpec { u =  0.172f, v = -0.162f, r = 0.021f, cellIdx = 14 }, // Clock
        };

        private static void EmitGaugeCrackDome(F4Loader.CockpitMeshBuilder mb, GaugeDialSpec d)
        {
            const float dRim = 0.0094f;
            const float dCrown = 0.0118f;
            const int rings = 3;
            const int seg = 20;

            float cellU0 = (d.cellIdx & 3) * 0.25f + 0.125f;
            float cellV0 = (d.cellIdx >> 2) * 0.25f + 0.125f;
            const float uvRad = 0.115f;

            Vector3 panelU = F4Loader.PanelU;
            Vector3 panelV = F4Loader.PanelV;
            Vector3 panelN = F4Loader.PanelN;
            Vector3 basePt = F4Loader.PanelPt(d.u, d.v, dRim);
            float bulge = dCrown - dRim;

            Vector3 prevRingPt(float frac, int s)
            {
                float a = s * (Mathf.PI * 2f) / seg;
                float r = d.r * frac;
                float z = bulge * (1f - frac * frac);
                return basePt + (panelU * Mathf.Cos(a) + panelV * Mathf.Sin(a)) * r + panelN * z;
            }

            Vector2 prevRingUv(float frac, int s)
            {
                float a = s * (Mathf.PI * 2f) / seg;
                return new Vector2(cellU0 + Mathf.Cos(a) * uvRad * frac, cellV0 + Mathf.Sin(a) * uvRad * frac);
            }

            Vector3 apex = basePt + panelN * bulge;
            Vector2 apexUv = new Vector2(cellU0, cellV0);
            float frac0 = 1f / rings;
            for (int s = 0; s < seg; s++)
            {
                int sNext = (s + 1) % seg;
                mb.Tri(apex, prevRingPt(frac0, s), prevRingPt(frac0, sNext), panelN,
                    apexUv, prevRingUv(frac0, s), prevRingUv(frac0, sNext));
            }

            for (int ri = 1; ri < rings; ri++)
            {
                float fIn = ri / (float)rings;
                float fOut = (ri + 1) / (float)rings;
                for (int s = 0; s < seg; s++)
                {
                    int sNext = (s + 1) % seg;
                    Vector3 i0 = prevRingPt(fIn, s);
                    Vector3 i1 = prevRingPt(fIn, sNext);
                    Vector3 o1 = prevRingPt(fOut, sNext);
                    Vector3 o0 = prevRingPt(fOut, s);
                    mb.Quad(i0, o0, o1, i1, panelN,
                        prevRingUv(fIn, s), prevRingUv(fOut, s), prevRingUv(fOut, sNext), prevRingUv(fIn, sNext));
                }
            }
        }

        public static Mesh GetOrBuildAllGaugeCracksMesh()
        {
            if (CachedGaugeCracksAll == null)
            {
                var mb = new F4Loader.CockpitMeshBuilder();
                for (int i = 0; i < GaugeS1Dials.Length; i++) EmitGaugeCrackDome(mb, GaugeS1Dials[i]);
                for (int i = 0; i < GaugeS2Dials.Length; i++) EmitGaugeCrackDome(mb, GaugeS2Dials[i]);
                for (int i = 0; i < GaugeS3Dials.Length; i++) EmitGaugeCrackDome(mb, GaugeS3Dials[i]);
                CachedGaugeCracksAll = mb.ToMesh("F4E_GaugeCracks_All");
            }
            return CachedGaugeCracksAll;
        }

        public static Material GetSharedDebrisMaterial()
        {
            if (CachedDebrisMat != null) return CachedDebrisMat;

            if (CachedDebrisPaletteTex == null)
            {
                // 8 vertical bands x 8x16 px = 64x16 palette:
                // Band 0: black loom jacket, 1: red wire, 2: yellow wire, 3: blue wire,
                // 4: off-white wire, 5: copper tip, 6: dark gunmetal bent bezel, 7: smoky glass shard
                CachedDebrisPaletteTex = new Texture2D(64, 16, TextureFormat.RGBA32, false)
                {
                    name = "F4E_CockpitDebrisPalette",
                    wrapMode = TextureWrapMode.Clamp,
                    filterMode = FilterMode.Point
                };
                Color32[] cols =
                {
                    new Color32(20, 22, 24, 255),    // 0 black jacket
                    new Color32(182, 34, 30, 255),   // 1 red
                    new Color32(215, 174, 38, 255),  // 2 yellow
                    new Color32(36, 92, 185, 255),   // 3 blue
                    new Color32(210, 206, 194, 255), // 4 off-white
                    new Color32(196, 118, 62, 255),  // 5 bare copper
                    new Color32(58, 62, 68, 255),    // 6 brushed gunmetal trim
                    new Color32(150, 172, 182, 255), // 7 jagged polycarbonate shard
                };
                Color32[] px = new Color32[64 * 16];
                for (int y = 0; y < 16; y++)
                {
                    for (int x = 0; x < 64; x++)
                    {
                        int band = x >> 3;
                        px[y * 64 + x] = cols[band];
                    }
                }
                CachedDebrisPaletteTex.SetPixels32(px);
                CachedDebrisPaletteTex.Apply(false, true);
            }

            Shader sh = Shader.Find("Universal Render Pipeline/Lit")
                ?? Shader.Find("Standard")
                ?? Shader.Find("Universal Render Pipeline/Unlit");
            CachedDebrisMat = new Material(sh) { name = "F4E_CockpitDebrisMat" };
            CachedDebrisMat.mainTexture = CachedDebrisPaletteTex;
            if (CachedDebrisMat.HasProperty("_BaseMap")) CachedDebrisMat.SetTexture("_BaseMap", CachedDebrisPaletteTex);
            if (CachedDebrisMat.HasProperty("_MainTex")) CachedDebrisMat.SetTexture("_MainTex", CachedDebrisPaletteTex);
            if (CachedDebrisMat.HasProperty("_BaseColor")) CachedDebrisMat.SetColor("_BaseColor", Color.white);
            if (CachedDebrisMat.HasProperty("_Color")) CachedDebrisMat.SetColor("_Color", Color.white);
            if (CachedDebrisMat.HasProperty("_Metallic")) CachedDebrisMat.SetFloat("_Metallic", 0.30f);
            if (CachedDebrisMat.HasProperty("_Smoothness")) CachedDebrisMat.SetFloat("_Smoothness", 0.50f);
            if (CachedDebrisMat.HasProperty("_Cull")) CachedDebrisMat.SetFloat("_Cull", 0f);
            return CachedDebrisMat;
        }

        private static Rect DebrisBandUv(int band)
        {
            return new Rect((band * 8f + 1.5f) / 64f, 0.1f, 5f / 64f, 0.8f);
        }

        private static void EmitWireCurve(F4Loader.CockpitMeshBuilder mb, Vector3[] pts, float radius, int seg, int jacketBand, bool copperTip)
        {
            Rect rJacket = DebrisBandUv(jacketBand);
            for (int i = 0; i < pts.Length - 1; i++)
            {
                mb.CylinderBetween(pts[i], pts[i + 1], radius, seg, rJacket);
            }
            if (copperTip && pts.Length >= 2)
            {
                Vector3 last = pts[pts.Length - 1];
                Vector3 dir = (last - pts[pts.Length - 2]).normalized;
                mb.CylinderBetween(last, last + dir * 0.011f, radius * 0.65f, Math.Max(4, seg - 1), DebrisBandUv(5));
            }
        }

        public static void GetOrBuildCockpitDebrisMeshes(out Mesh wireL, out Mesh wireR, out Mesh debris1, out Mesh debris2)
        {
            if (CachedWireLeftMesh == null)
            {
                // Built in pivot local space at left canopy arch conduit (-0.316, 1.178, 5.214); curves inward (+X) off side wall and drapes down (-Y)
                var mb = new F4Loader.CockpitMeshBuilder();
                EmitWireCurve(mb, new[] {
                    new Vector3(0.000f,  0.000f,  0.000f),
                    new Vector3(0.009f, -0.016f, -0.002f),
                    new Vector3(0.015f, -0.036f, -0.004f),
                    new Vector3(0.014f, -0.054f, -0.001f)
                }, 0.0034f, 6, 0, false);

                // Compact frayed conductor strands draping downward clear of the left arch wall
                EmitWireCurve(mb, new[] {
                    new Vector3(0.014f, -0.050f, -0.001f),
                    new Vector3(0.010f, -0.070f, -0.006f),
                    new Vector3(0.008f, -0.088f, -0.004f)
                }, 0.0012f, 5, 1, true);
                EmitWireCurve(mb, new[] {
                    new Vector3(0.015f, -0.050f, -0.001f),
                    new Vector3(0.021f, -0.072f, -0.007f),
                    new Vector3(0.023f, -0.092f, -0.002f)
                }, 0.0012f, 5, 2, true);
                EmitWireCurve(mb, new[] {
                    new Vector3(0.013f, -0.049f, -0.002f),
                    new Vector3(0.016f, -0.074f, -0.011f),
                    new Vector3(0.013f, -0.095f, -0.008f)
                }, 0.0011f, 5, 3, true);
                EmitWireCurve(mb, new[] {
                    new Vector3(0.011f, -0.022f, -0.003f),
                    new Vector3(0.020f, -0.045f, -0.010f),
                    new Vector3(0.024f, -0.068f, -0.007f)
                }, 0.0011f, 5, 4, true);

                CachedWireLeftMesh = mb.ToMesh("F4E_DanglingWires_Left");
            }

            if (CachedWireRightMesh == null)
            {
                // Built in pivot local space at right canopy arch conduit (+0.312, 1.196, 5.220); curves inward (-X) off side wall and drapes down (-Y)
                var mb = new F4Loader.CockpitMeshBuilder();
                EmitWireCurve(mb, new[] {
                    new Vector3( 0.000f,  0.000f,  0.000f),
                    new Vector3(-0.009f, -0.019f, -0.002f),
                    new Vector3(-0.015f, -0.042f, -0.005f),
                    new Vector3(-0.014f, -0.060f, -0.002f)
                }, 0.0035f, 6, 0, false);

                EmitWireCurve(mb, new[] {
                    new Vector3(-0.014f, -0.056f, -0.002f),
                    new Vector3(-0.021f, -0.078f, -0.008f),
                    new Vector3(-0.024f, -0.098f, -0.004f)
                }, 0.0012f, 5, 2, true);
                EmitWireCurve(mb, new[] {
                    new Vector3(-0.013f, -0.056f, -0.001f),
                    new Vector3(-0.009f, -0.080f, -0.007f),
                    new Vector3(-0.007f, -0.100f, -0.011f)
                }, 0.0012f, 5, 1, true);
                EmitWireCurve(mb, new[] {
                    new Vector3(-0.011f, -0.029f, -0.004f),
                    new Vector3(-0.020f, -0.052f, -0.011f),
                    new Vector3(-0.023f, -0.075f, -0.006f)
                }, 0.0011f, 5, 4, true);

                CachedWireRightMesh = mb.ToMesh("F4E_DanglingWires_Right");
            }

            if (CachedDebrisS1Mesh == null)
            {
                var mb = new F4Loader.CockpitMeshBuilder();
                Rect rMetal = DebrisBandUv(6);
                Rect rRed   = DebrisBandUv(1);
                Rect rWhite = DebrisBandUv(4);

                // Bent anodized bezel trim strip sheared across left glare wing
                mb.Box(
                    new Vector3(-0.235f, 1.091f, 5.345f),
                    new Vector3( 0.042f,  0.006f, -0.018f),
                    new Vector3(-0.002f,  0.003f,  0.008f),
                    new Vector3(-0.004f,  0.010f, -0.002f),
                    rMetal);

                // Twisted aluminum brace bracket lying on right glare coaming deck
                mb.Box(
                    new Vector3( 0.088f, 1.174f, 5.338f),
                    new Vector3( 0.032f, -0.003f,  0.012f),
                    new Vector3( 0.003f,  0.002f, -0.007f),
                    new Vector3( 0.002f,  0.011f,  0.002f),
                    rMetal);

                // Detached toggle/switch cap + warning jewel lens resting near center crash roll
                mb.CylinderBetween(
                    new Vector3(-0.072f, 1.164f, 5.292f),
                    new Vector3(-0.061f, 1.166f, 5.298f),
                    0.0045f, 6, rWhite);
                mb.Box(
                    new Vector3(-0.035f, 1.170f, 5.318f),
                    new Vector3( 0.009f,  0.001f,  0.004f),
                    new Vector3(-0.004f,  0.001f,  0.009f),
                    new Vector3( 0.000f,  0.004f,  0.000f),
                    rRed);

                CachedDebrisS1Mesh = mb.ToMesh("F4E_CockpitDebris_S1");
            }

            if (CachedDebrisS2Mesh == null)
            {
                var mb = new F4Loader.CockpitMeshBuilder();
                Rect rGlass = DebrisBandUv(7);
                Rect rMetal = DebrisBandUv(6);
                Rect rYellow = DebrisBandUv(2);

                void Shard(Vector3 a, Vector3 b, Vector3 c)
                {
                    Vector3 n = Vector3.Cross(b - a, c - a).normalized;
                    if (n.y < 0f) n = -n;
                    Vector2 u0 = new Vector2(rGlass.x + 0.005f, 0.2f);
                    Vector2 u1 = new Vector2(rGlass.xMax - 0.005f, 0.2f);
                    Vector2 u2 = new Vector2(rGlass.center.x, 0.8f);
                    mb.Tri(a, b, c, n, u0, u1, u2);
                    Vector3 off = n * 0.0018f;
                    mb.Tri(a - off, c - off, b - off, -n, u0, u2, u1);
                }

                // Scattered canopy/HUD/dial glass shards resting on glare deck & wings
                Shard(new Vector3(-0.110f, 1.172f, 5.335f), new Vector3(-0.082f, 1.175f, 5.352f), new Vector3(-0.095f, 1.167f, 5.308f));
                Shard(new Vector3(-0.020f, 1.176f, 5.360f), new Vector3( 0.015f, 1.181f, 5.382f), new Vector3( 0.002f, 1.169f, 5.330f));
                Shard(new Vector3( 0.045f, 1.171f, 5.325f), new Vector3( 0.068f, 1.174f, 5.344f), new Vector3( 0.052f, 1.163f, 5.298f));
                Shard(new Vector3(-0.268f, 1.074f, 5.328f), new Vector3(-0.242f, 1.080f, 5.348f), new Vector3(-0.262f, 1.069f, 5.302f));
                Shard(new Vector3( 0.228f, 1.086f, 5.342f), new Vector3( 0.258f, 1.078f, 5.330f), new Vector3( 0.240f, 1.075f, 5.304f));
                Shard(new Vector3( 0.285f, 1.070f, 5.358f), new Vector3( 0.308f, 1.065f, 5.340f), new Vector3( 0.292f, 1.062f, 5.318f));

                // Sheared gauge bezel half-ring & yellow/black caution tag tab on right glare wing
                mb.Box(
                    new Vector3( 0.206f, 1.094f, 5.352f),
                    new Vector3( 0.018f,  0.004f, -0.014f),
                    new Vector3( 0.002f,  0.003f,  0.006f),
                    new Vector3(-0.003f,  0.008f,  0.002f),
                    rMetal);
                mb.Box(
                    new Vector3(-0.205f, 1.096f, 5.356f),
                    new Vector3( 0.011f,  0.002f,  0.005f),
                    new Vector3(-0.004f,  0.002f,  0.010f),
                    new Vector3( 0.000f,  0.002f,  0.000f),
                    rYellow);

                CachedDebrisS2Mesh = mb.ToMesh("F4E_CockpitDebris_S2");
            }

            wireL = CachedWireLeftMesh;
            wireR = CachedWireRightMesh;
            debris1 = CachedDebrisS1Mesh;
            debris2 = CachedDebrisS2Mesh;
        }

        internal static void InvalidateMirrorCharm(bool photoSourceChanged)
        {
            if (photoSourceChanged)
            {
                CharmPhotoLoadedKey = null;
                CachedCharmPhotoPixels = null;
                EnsureCharmSourcePhotoLoaded();
            }
            MirrorCharmTextureDirty = true;
            MirrorCharmConfigVersion++;
        }

        internal static string CharmPhotoStatusText = "Default 1970s family photo";

        private static bool TryDecodeCharmPhotoBytes(byte[] bytes)
        {
            if (bytes == null || bytes.Length < 16) return false;
            var tmp = new Texture2D(2, 2, TextureFormat.RGBA32, false, false);
            bool ok = tmp.LoadImage(bytes, false) && tmp.width > 1 && tmp.height > 1;
            if (ok)
            {
                CharmPhotoW = tmp.width;
                CharmPhotoH = tmp.height;
                CachedCharmPhotoPixels = tmp.GetPixels32();
            }
            UnityEngine.Object.Destroy(tmp);
            return ok;
        }

        private static string ResolveCustomPhotoDiskPath(string configuredRaw, out bool configuredNotFound)
        {
            configuredNotFound = false;
            string pluginDir = Plugin.GetModRootDirectory() ?? string.Empty;
            string liveryDir = string.IsNullOrEmpty(pluginDir) ? string.Empty : Path.Combine(pluginDir, "F4E_Liveries");

            string cleaned = (configuredRaw ?? string.Empty).Trim().Trim('"', '\'');
            if (!string.IsNullOrEmpty(cleaned))
            {
                if (File.Exists(cleaned)) return cleaned;
                if (!Path.IsPathRooted(cleaned) && !string.IsNullOrEmpty(pluginDir))
                {
                    string inPlugins = Path.Combine(pluginDir, cleaned);
                    if (File.Exists(inPlugins)) return inPlugins;
                    string inLiveries = Path.Combine(liveryDir, cleaned);
                    if (File.Exists(inLiveries)) return inLiveries;
                }
                configuredNotFound = true;
            }

            // Optional zero-config drop-in files in BepInEx\plugins\ or BepInEx\plugins\F4E_Liveries\
            string[] dropNames =
            {
                "F4E_CustomPhoto.png", "F4E_CustomPhoto.jpg", "F4E_CustomPhoto.jpeg",
                "charm_photo.png", "charm_photo.jpg", "charm_photo.jpeg",
                "f4e_charm_photo.png"
            };
            string[] searchDirs = { pluginDir, liveryDir };
            for (int d = 0; d < searchDirs.Length; d++)
            {
                if (string.IsNullOrEmpty(searchDirs[d]) || !Directory.Exists(searchDirs[d])) continue;
                for (int i = 0; i < dropNames.Length; i++)
                {
                    string candidate = Path.Combine(searchDirs[d], dropNames[i]);
                    if (File.Exists(candidate)) return candidate;
                }
            }
            return null;
        }

        private static void EnsureCharmSourcePhotoLoaded()
        {
            string rawPath = Plugin.CharmCustomPhotoPath != null ? Plugin.CharmCustomPhotoPath.Value : string.Empty;
            string diskPath = ResolveCustomPhotoDiskPath(rawPath, out bool configuredNotFound);
            string key = diskPath ?? "__embedded__";
            if (CachedCharmPhotoPixels != null && CharmPhotoLoadedKey == key) return;

            CharmPhotoLoadedKey = key;
            CachedCharmPhotoPixels = null;
            CharmPhotoW = 0;
            CharmPhotoH = 0;

            bool loadedCustom = false;
            if (!string.IsNullOrEmpty(diskPath))
            {
                try
                {
                    byte[] bytes = File.ReadAllBytes(diskPath);
                    loadedCustom = TryDecodeCharmPhotoBytes(bytes);
                    if (loadedCustom)
                    {
                        CharmPhotoStatusText = $"Loaded: {Path.GetFileName(diskPath)} ({CharmPhotoW}x{CharmPhotoH})";
                        return;
                    }
                    Debug.LogWarning($"[F4 Charm] '{diskPath}' could not be decoded as PNG or JPG; falling back to default photo.");
                }
                catch (Exception ex)
                {
                    Debug.LogWarning($"[F4 Charm] Failed to read custom photo '{diskPath}': {ex.Message}");
                }
            }

            try
            {
                byte[] fallbackBytes = F4Loader.LoadAssetBytes("f4e_charm_photo.jpg");
                TryDecodeCharmPhotoBytes(fallbackBytes);
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[F4 Charm] Failed to load embedded photo: {ex.Message}");
            }

            if (configuredNotFound)
                CharmPhotoStatusText = "File not found — using default photo";
            else if (!string.IsNullOrEmpty(diskPath) && !loadedCustom)
                CharmPhotoStatusText = "Unsupported file (needs PNG or JPG) — using default";
            else
                CharmPhotoStatusText = "Default 1970s family photo (PNG/JPG supported)";
        }

        private static List<string> ParseCharmLines(string rawText, int maxLines, bool autoWrapSingleLine, bool uppercase)
        {
            string clean = (rawText ?? string.Empty).Replace("\r\n", "\n").Trim();
            if (uppercase) clean = clean.ToUpperInvariant();
            string[] split = clean.Split(new[] { '|', '\n' }, StringSplitOptions.None);
            var lines = new List<string>(maxLines);
            for (int i = 0; i < split.Length; i++)
            {
                string s = split[i].Trim();
                if (!string.IsNullOrEmpty(s)) lines.Add(s);
            }
            if (lines.Count == 0) lines.Add("COME HOME");

            if (autoWrapSingleLine && lines.Count == 1 && lines[0].Length > 15 && maxLines >= 2)
            {
                string single = lines[0];
                int mid = single.Length / 2;
                int bestIdx = -1;
                int bestDist = int.MaxValue;
                for (int i = 1; i < single.Length - 1; i++)
                {
                    if (single[i] == ' ')
                    {
                        int d = Math.Abs(i - mid);
                        if (d < bestDist) { bestDist = d; bestIdx = i; }
                    }
                }
                if (bestIdx > 0)
                {
                    lines[0] = single.Substring(0, bestIdx).Trim();
                    lines.Add(single.Substring(bestIdx + 1).Trim());
                }
            }

            if (lines.Count > maxLines) lines.RemoveRange(maxLines, lines.Count - maxLines);
            return lines;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct GdiBitmapInfoHeader
        {
            public int biSize;
            public int biWidth;
            public int biHeight;
            public short biPlanes;
            public short biBitCount;
            public int biCompression;
            public int biSizeImage;
            public int biXPelsPerMeter;
            public int biYPelsPerMeter;
            public int biClrUsed;
            public int biClrImportant;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct GdiRect
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        [DllImport("gdi32.dll")]
        private static extern IntPtr CreateCompatibleDC(IntPtr hdc);

        [DllImport("gdi32.dll")]
        private static extern bool DeleteDC(IntPtr hdc);

        [DllImport("gdi32.dll")]
        private static extern IntPtr CreateDIBSection(IntPtr hdc, ref GdiBitmapInfoHeader pbmi, uint iUsage, out IntPtr ppvBits, IntPtr hSection, uint dwOffset);

        [DllImport("gdi32.dll")]
        private static extern IntPtr SelectObject(IntPtr hdc, IntPtr hgdiobj);

        [DllImport("gdi32.dll")]
        private static extern bool DeleteObject(IntPtr hObject);

        [DllImport("gdi32.dll")]
        private static extern bool GdiFlush();

        [DllImport("gdi32.dll")]
        private static extern int SetBkMode(IntPtr hdc, int iBkMode);

        [DllImport("gdi32.dll")]
        private static extern uint SetTextColor(IntPtr hdc, uint crColor);

        [DllImport("gdi32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr CreateFontW(
            int nHeight, int nWidth, int nEscapement, int nOrientation, int fnWeight,
            uint fdwItalic, uint fdwUnderline, uint fdwStrikeOut, uint fdwCharSet,
            uint fdwOutputPrecision, uint fdwClipPrecision, uint fdwQuality, uint fdwPitchAndFamily,
            string lpszFace);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int DrawTextW(IntPtr hdc, string lpchText, int cchText, ref GdiRect lprc, uint dwDTFormat);

        private static float[] RenderTextMask(
            int w, int h, string rawText, int maxLines,
            bool handwritingStyle, bool autoWrapSingleLine, bool uppercase)
        {
            var lines = ParseCharmLines(rawText, maxLines, autoWrapSingleLine, uppercase);
            float[] mask = new float[w * h];
            string block = string.Join("\n", lines);

            IntPtr hdc = IntPtr.Zero;
            IntPtr hDib = IntPtr.Zero;
            IntPtr oldBmp = IntPtr.Zero;
            try
            {
                hdc = CreateCompatibleDC(IntPtr.Zero);
                if (hdc == IntPtr.Zero) throw new InvalidOperationException("CreateCompatibleDC failed");

                var bmi = new GdiBitmapInfoHeader
                {
                    biSize = 40,
                    biWidth = w,
                    biHeight = h, // Positive height = bottom-up DIB rows matching Unity Texture2D directly
                    biPlanes = 1,
                    biBitCount = 32,
                    biCompression = 0
                };
                hDib = CreateDIBSection(hdc, ref bmi, 0u, out IntPtr pBits, IntPtr.Zero, 0u);
                if (hDib == IntPtr.Zero || pBits == IntPtr.Zero) throw new InvalidOperationException("CreateDIBSection failed");

                oldBmp = SelectObject(hdc, hDib);
                SetBkMode(hdc, 1); // TRANSPARENT
                SetTextColor(hdc, 0x00FFFFFFu);

                string fontFace = handwritingStyle ? "Segoe Print" : "Consolas";
                int pxHeight = Math.Max(10, handwritingStyle
                    ? Mathf.RoundToInt(h * 0.56f / Math.Max(1f, lines.Count * 0.92f))
                    : Mathf.RoundToInt(h * 0.25f));

                IntPtr chosenFont = IntPtr.Zero;
                var drawRect = new GdiRect();
                const uint DT_CENTER = 0x0001u;
                const uint DT_CALCRECT = 0x0400u;
                const uint DT_NOPREFIX = 0x0800u;

                for (int iter = 0; iter < 16; iter++)
                {
                    if (chosenFont != IntPtr.Zero) DeleteObject(chosenFont);
                    chosenFont = CreateFontW(
                        -pxHeight, 0, 0, 0, 700, 0u, 0u, 0u, 1u, 0u, 0u,
                        4u, // ANTIALIASED_QUALITY (neutral grayscale AA, zero ClearType fringes)
                        0u, fontFace);
                    if (chosenFont == IntPtr.Zero) break;

                    IntPtr prevFont = SelectObject(hdc, chosenFont);
                    drawRect = new GdiRect { Left = 0, Top = 0, Right = w, Bottom = h };
                    DrawTextW(hdc, block, block.Length, ref drawRect, DT_CENTER | DT_NOPREFIX | DT_CALCRECT);
                    SelectObject(hdc, prevFont);

                    int mw = drawRect.Right - drawRect.Left;
                    int mh = drawRect.Bottom - drawRect.Top;
                    if (mw <= w * 0.90f && mh <= h * 0.88f) break;

                    float fit = Math.Min((w * 0.88f) / Math.Max(1f, mw), (h * 0.86f) / Math.Max(1f, mh));
                    int nextH = Math.Max(8, Mathf.FloorToInt(pxHeight * Math.Min(0.90f, fit)));
                    if (nextH >= pxHeight) nextH = pxHeight - 1;
                    if (nextH < 8) { pxHeight = 8; break; }
                    pxHeight = nextH;
                }

                if (chosenFont != IntPtr.Zero)
                {
                    IntPtr prevFont = SelectObject(hdc, chosenFont);
                    int mh = Math.Max(1, drawRect.Bottom - drawRect.Top);
                    int topPad = Math.Max(0, (h - mh) / 2);
                    var finalRect = new GdiRect { Left = 0, Top = topPad, Right = w, Bottom = topPad + mh + 8 };
                    DrawTextW(hdc, block, block.Length, ref finalRect, DT_CENTER | DT_NOPREFIX);
                    SelectObject(hdc, prevFont);
                    DeleteObject(chosenFont);
                }

                GdiFlush();
                byte[] raw = new byte[w * h * 4];
                Marshal.Copy(pBits, raw, 0, raw.Length);
                for (int i = 0; i < w * h; i++)
                {
                    int b = raw[i * 4];
                    int g = raw[i * 4 + 1];
                    int r = raw[i * 4 + 2];
                    mask[i] = (b + g + r) / (3f * 255f);
                }
                return mask;
            }
            catch
            {
                RenderSmoothBitmapFallbackMask(mask, w, h, lines);
                return mask;
            }
            finally
            {
                if (oldBmp != IntPtr.Zero && hdc != IntPtr.Zero) SelectObject(hdc, oldBmp);
                if (hDib != IntPtr.Zero) DeleteObject(hDib);
                if (hdc != IntPtr.Zero) DeleteDC(hdc);
            }
        }

        private static void RenderSmoothBitmapFallbackMask(float[] mask, int w, int h, List<string> lines)
        {
            ushort Glyph(char ch) => char.ToUpperInvariant(ch) switch
            {
                'A' => 0b_010_101_111_101_101,
                'B' => 0b_110_101_110_101_110,
                'C' => 0b_011_100_100_100_011,
                'D' => 0b_110_101_101_101_110,
                'E' => 0b_111_100_110_100_111,
                'F' => 0b_111_100_110_100_100,
                'G' => 0b_011_100_101_101_011,
                'H' => 0b_101_101_111_101_101,
                'I' => 0b_111_010_010_010_111,
                'J' => 0b_001_001_001_101_010,
                'K' => 0b_101_101_110_101_101,
                'L' => 0b_100_100_100_100_111,
                'M' => 0b_101_111_111_101_101,
                'N' => 0b_111_101_101_101_101,
                'O' => 0b_010_101_101_101_010,
                'P' => 0b_110_101_110_100_100,
                'Q' => 0b_010_101_101_011_001,
                'R' => 0b_110_101_110_101_101,
                'S' => 0b_011_100_010_001_110,
                'T' => 0b_111_010_010_010_010,
                'U' => 0b_101_101_101_101_111,
                'V' => 0b_101_101_101_101_010,
                'W' => 0b_101_101_111_111_101,
                'X' => 0b_101_101_010_101_101,
                'Y' => 0b_101_101_010_010_010,
                'Z' => 0b_111_001_010_100_111,
                '0' => 0b_111_101_101_101_111,
                '1' => 0b_010_110_010_010_111,
                '2' => 0b_110_001_010_100_111,
                '3' => 0b_110_001_010_001_110,
                '4' => 0b_101_101_111_001_001,
                '5' => 0b_111_100_110_001_110,
                '6' => 0b_011_100_111_101_111,
                '7' => 0b_111_001_010_010_010,
                '8' => 0b_111_101_111_101_111,
                '9' => 0b_111_101_111_001_110,
                '-' => 0b_000_000_111_000_000,
                '.' => 0b_000_000_000_000_010,
                ',' => 0b_000_000_000_010_100,
                '\'' => 0b_010_010_000_000_000,
                '!' => 0b_010_010_010_000_010,
                ':' => 0b_000_010_000_010_000,
                '/' => 0b_001_001_010_100_100,
                '+' => 0b_000_010_111_010_000,
                _ => 0
            };

            int maxLen = 1;
            for (int i = 0; i < lines.Count; i++) maxLen = Math.Max(maxLen, lines[i].Length);
            int scale = Math.Max(2, Math.Min((w * 85 / 100) / Math.Max(1, maxLen * 4 - 1), (h * 82 / 100) / Math.Max(1, lines.Count * 7)));
            int lineH = 5 * scale;
            int stepY = Math.Max(lineH + 4, (h * 80 / 100) / Math.Max(1, lines.Count));
            int totalH = lineH + (lines.Count - 1) * stepY;
            int startTopY = (h + totalH) / 2 - lineH;

            float[] raw = new float[w * h];
            for (int li = 0; li < lines.Count; li++)
            {
                string line = lines[li];
                int lineW = Math.Max(1, line.Length * 4 - 1) * scale;
                int x0 = (w - lineW) / 2;
                int y0 = startTopY - li * stepY;
                for (int c = 0; c < line.Length; c++)
                {
                    ushort bits = Glyph(line[c]);
                    if (bits == 0) continue;
                    for (int row = 0; row < 5; row++)
                    {
                        for (int gx = 0; gx < 3; gx++)
                        {
                            if (((bits >> ((4 - row) * 3 + (2 - gx))) & 1) == 0) continue;
                            for (int sy = 0; sy < scale; sy++)
                            {
                                int py = y0 + (4 - row) * scale + sy;
                                if ((uint)py >= (uint)h) continue;
                                for (int sx = 0; sx < scale; sx++)
                                {
                                    int pxx = x0 + c * 4 * scale + gx * scale + sx;
                                    if ((uint)pxx < (uint)w) raw[py * w + pxx] = 1f;
                                }
                            }
                        }
                    }
                }
            }

            // Soften 3x3 so fallback bitmap has smooth antialiased edges
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    float sum = 0f, wt = 0f;
                    for (int oy = -1; oy <= 1; oy++)
                    {
                        int yy = Mathf.Clamp(y + oy, 0, h - 1);
                        for (int ox = -1; ox <= 1; ox++)
                        {
                            int xx = Mathf.Clamp(x + ox, 0, w - 1);
                            float k = (ox == 0 && oy == 0) ? 4f : ((ox == 0 || oy == 0) ? 2f : 1f);
                            sum += raw[yy * w + xx] * k;
                            wt += k;
                        }
                    }
                    mask[y * w + x] = sum / wt;
                }
            }
        }

        private static Color32 SamplePhotoBilinear(float u, float v)
        {
            if (CachedCharmPhotoPixels == null || CharmPhotoW <= 1 || CharmPhotoH <= 1)
            {
                // Warm golden-hour fallback gradient
                return Color32.Lerp(new Color32(198, 152, 108, 255), new Color32(236, 204, 152, 255), Mathf.Clamp01(v));
            }

            // Center square crop so non-square custom photos never stretch or squash
            float aspect = (float)CharmPhotoW / CharmPhotoH;
            float cu = u, cv = v;
            if (aspect > 1f)
            {
                float span = 1f / aspect;
                cu = (1f - span) * 0.5f + u * span;
            }
            else if (aspect < 1f)
            {
                float span = aspect;
                cv = (1f - span) * 0.5f + v * span;
            }

            float fx = Mathf.Clamp01(cu) * (CharmPhotoW - 1);
            float fy = Mathf.Clamp01(cv) * (CharmPhotoH - 1);
            int x0 = Mathf.Clamp((int)fx, 0, CharmPhotoW - 2);
            int y0 = Mathf.Clamp((int)fy, 0, CharmPhotoH - 2);
            float tx = fx - x0, ty = fy - y0;

            Color32 c00 = CachedCharmPhotoPixels[y0 * CharmPhotoW + x0];
            Color32 c10 = CachedCharmPhotoPixels[y0 * CharmPhotoW + x0 + 1];
            Color32 c01 = CachedCharmPhotoPixels[(y0 + 1) * CharmPhotoW + x0];
            Color32 c11 = CachedCharmPhotoPixels[(y0 + 1) * CharmPhotoW + x0 + 1];

            Color32 b = Color32.Lerp(c00, c10, tx);
            Color32 t = Color32.Lerp(c01, c11, tx);
            return Color32.Lerp(b, t, ty);
        }

        private static void EnsureMirrorCharmTexturesUpToDate()
        {
            if (!MirrorCharmTextureDirty && CachedMirrorCharmTex != null && CachedMirrorCharmBumpTex != null) return;
            MirrorCharmTextureDirty = false;
            EnsureCharmSourcePhotoLoaded();

            const int S = 1024;
            const int H = 512;
            Color32[] px = new Color32[S * S];
            float[] height = new float[S * S];

            void FillBand(int x0, int y0, int x1, int y1, Color32 baseCol, float brushAmp, float bumpBase, uint salt)
            {
                for (int y = y0; y <= y1; y++)
                {
                    int row = y * S;
                    float rowGrain = ((HashUint((uint)(y * 193) ^ salt) & 255u) / 255f - 0.5f) * brushAmp;
                    for (int x = x0; x <= x1; x++)
                    {
                        float fine = ((HashUint((uint)(x * 37 + y * 131) ^ salt) & 255u) / 255f - 0.5f) * (brushAmp * 0.45f);
                        float mul = 1f + rowGrain + fine;
                        px[row + x] = new Color32(
                            (byte)Mathf.Clamp(Mathf.RoundToInt(baseCol.r * mul), 0, 255),
                            (byte)Mathf.Clamp(Mathf.RoundToInt(baseCol.g * mul), 0, 255),
                            (byte)Mathf.Clamp(Mathf.RoundToInt(baseCol.b * mul), 0, 255), 255);
                        height[row + x] = bumpBase + (rowGrain + fine) * 1.4f;
                    }
                }
            }

            // ---- Quadrant TL (x 0..511, y 512..1023): Stamped Brushed Stainless USAF Dog Tag ----
            for (int y = H; y < S; y++)
            {
                float ny = (y - H) / (float)(H - 1);
                float streak = ((HashUint((uint)(y * 313 + 17)) & 255u) / 255f - 0.5f) * 0.045f;
                int row = y * S;
                for (int x = 0; x < H; x++)
                {
                    float nx = x / (float)(H - 1);
                    float fine = ((HashUint((uint)(x * 41 + y * 97)) & 255u) / 255f - 0.5f) * 0.030f;
                    float sheen = 0.94f + 0.07f * Mathf.Cos((nx - 0.35f) * 2.4f + (ny - 0.72f) * 1.8f);
                    float lum = sheen + streak + fine;

                    // Top hole grommet depression (ny ~ 0.875)
                    float hd = Vector2.Distance(new Vector2(nx, ny), new Vector2(0.5f, 0.875f));
                    float holeShade = 1f;
                    float hVal = (streak + fine) * 0.55f;
                    if (hd < 0.046f)
                    {
                        float ring = Mathf.Clamp01(1f - Mathf.Abs(hd - 0.038f) / 0.008f);
                        hVal += ring * 0.35f;
                        if (hd < 0.032f) { holeShade = 0.22f; hVal = -0.8f; }
                    }

                    px[row + x] = new Color32(
                        (byte)Mathf.Clamp(Mathf.RoundToInt(196f * lum * holeShade), 0, 255),
                        (byte)Mathf.Clamp(Mathf.RoundToInt(203f * lum * holeShade), 0, 255),
                        (byte)Mathf.Clamp(Mathf.RoundToInt(212f * lum * holeShade), 0, 255), 255);
                    height[row + x] = hVal;
                }
            }

            string dogText = Plugin.CharmDogTagText != null ? Plugin.CharmDogTagText.Value : "USAF  F-4E|PHANTOM II|O POS|NO PREF";
            const int dw = 420, dh = 310, dx0 = 46, dy0 = H + 76;
            float[] tagMask = RenderTextMask(dw, dh, dogText, 4, handwritingStyle: false, autoWrapSingleLine: false, uppercase: true);
            for (int my = 0; my < dh; my++)
            {
                int py = dy0 + my;
                int row = py * S;
                int mRow = my * dw;
                for (int mx = 0; mx < dw; mx++)
                {
                    float cov = tagMask[mRow + mx];
                    if (cov <= 0.02f) continue;
                    int idx = row + dx0 + mx;
                    Color32 cur = px[idx];
                    Color32 stamped = new Color32(34, 38, 44, 255);
                    px[idx] = Color32.Lerp(cur, stamped, cov * 0.86f);
                    height[idx] -= cov * 0.90f;
                }
            }

            // ---- Quadrant TR (x 512..1023, y 512..1023): Vintage Family Polaroid Keepsake ----
            const float pMarginX = 0.055f;
            const float pTopMargin = 0.055f;
            const float pBotSplit = 0.265f; // Lower 26.5% is Polaroid cream paper note border
            for (int y = H; y < S; y++)
            {
                float ny = (y - H) / (float)(H - 1);
                int row = y * S;
                for (int x = H; x < S; x++)
                {
                    float nx = (x - H) / (float)(H - 1);
                    float paperGrain = ((HashUint((uint)(x * 73 + y * 179)) & 255u) / 255f - 0.5f) * 6f;

                    bool inPhoto = nx >= pMarginX && nx <= 1f - pMarginX && ny >= pBotSplit && ny <= 1f - pTopMargin;
                    if (inPhoto)
                    {
                        float pu = Mathf.InverseLerp(pMarginX, 1f - pMarginX, nx);
                        float pv = Mathf.InverseLerp(pBotSplit, 1f - pTopMargin, ny);
                        Color32 pCol = SamplePhotoBilinear(pu, pv);
                        // Gentle vintage inner Polaroid shadow along outer 4% edge
                        float edgeDist = Mathf.Min(Mathf.Min(pu, 1f - pu), Mathf.Min(pv, 1f - pv));
                        float edgeShadow = Mathf.Lerp(0.84f, 1.0f, Mathf.SmoothStep(0f, 0.045f, edgeDist));
                        px[row + x] = new Color32(
                            (byte)Mathf.Clamp(Mathf.RoundToInt(pCol.r * edgeShadow + paperGrain * 0.35f), 0, 255),
                            (byte)Mathf.Clamp(Mathf.RoundToInt(pCol.g * edgeShadow + paperGrain * 0.35f), 0, 255),
                            (byte)Mathf.Clamp(Mathf.RoundToInt(pCol.b * edgeShadow + paperGrain * 0.35f), 0, 255), 255);
                        height[row + x] = -0.10f + Mathf.SmoothStep(0f, 0.015f, edgeDist) * 0.12f;
                    }
                    else
                    {
                        // Aged warm cream Polaroid frame paper + subtle warm vintage corner patina
                        float edgeVign = Vector2.Distance(new Vector2(nx, ny), new Vector2(0.5f, 0.5f)) * 0.09f;
                        px[row + x] = new Color32(
                            (byte)Mathf.Clamp(Mathf.RoundToInt((240f - edgeVign * 28f) + paperGrain), 0, 255),
                            (byte)Mathf.Clamp(Mathf.RoundToInt((231f - edgeVign * 30f) + paperGrain), 0, 255),
                            (byte)Mathf.Clamp(Mathf.RoundToInt((212f - edgeVign * 34f) + paperGrain), 0, 255), 255);
                        height[row + x] = 0.08f + paperGrain * 0.015f;
                    }
                }
            }

            string noteText = Plugin.CharmPhotoNoteText != null ? Plugin.CharmPhotoNoteText.Value : "COME HOME SAFE";
            const int nw = 452, nh = 104, nx0 = H + 30, ny0 = H + 18;
            float[] noteMask = RenderTextMask(nw, nh, noteText, 2, handwritingStyle: true, autoWrapSingleLine: true, uppercase: false);
            for (int my = 0; my < nh; my++)
            {
                int py = ny0 + my;
                int row = py * S;
                int mRow = my * nw;
                for (int mx = 0; mx < nw; mx++)
                {
                    float cov = noteMask[mRow + mx];
                    if (cov <= 0.02f) continue;
                    int idx = row + nx0 + mx;
                    Color32 cur = px[idx];
                    Color32 ink = new Color32(28, 38, 62, 255); // deep archival ballpoint/marker ink
                    px[idx] = Color32.Lerp(cur, ink, cov * 0.92f);
                    height[idx] -= cov * 0.12f;
                }
            }

            // ---- Quadrant BL (x 0..511, y 0..511): Engraved Antiqued Brass Backplate ----
            for (int y = 0; y < H; y++)
            {
                float ny = y / (float)(H - 1);
                int row = y * S;
                for (int x = 0; x < H; x++)
                {
                    float nx = x / (float)(H - 1);
                    float dx = Math.Abs(nx - 0.5f);
                    float dy = Math.Abs(ny - 0.5f);
                    float rSwirl = Mathf.Sin(Vector2.Distance(new Vector2(nx, ny), new Vector2(0.5f, 0.5f)) * 90f) * 0.020f;
                    float pat = 0.94f + 0.06f * Mathf.Cos((nx - 0.3f) * 3f + (ny - 0.7f) * 2f) + rSwirl;
                    bool innerLine = ((dx > 0.39f && dx < 0.405f) && dy < 0.415f) || ((dy > 0.40f && dy < 0.415f) && dx < 0.405f);
                    bool outerLine = ((dx > 0.425f && dx < 0.435f) && dy < 0.445f) || ((dy > 0.435f && dy < 0.445f) && dx < 0.435f);
                    bool groove = innerLine || outerLine;

                    px[row + x] = groove
                        ? new Color32(102, 74, 28, 255)
                        : new Color32(
                            (byte)Mathf.Clamp(Mathf.RoundToInt(208f * pat), 0, 255),
                            (byte)Mathf.Clamp(Mathf.RoundToInt(168f * pat), 0, 255),
                            (byte)Mathf.Clamp(Mathf.RoundToInt(84f * pat), 0, 255), 255);
                    height[row + x] = groove ? -0.45f : rSwirl * 3f;
                }
            }

            string backText = Plugin.CharmLocketBackText != null ? Plugin.CharmLocketBackText.Value : "WE LOVE YOU|COME HOME";
            const int bw = 380, bh = 300, bx0 = 66, by0 = 106;
            float[] backMask = RenderTextMask(bw, bh, backText, 3, handwritingStyle: false, autoWrapSingleLine: true, uppercase: true);
            for (int my = 0; my < bh; my++)
            {
                int py = by0 + my;
                int row = py * S;
                int mRow = my * bw;
                for (int mx = 0; mx < bw; mx++)
                {
                    float cov = backMask[mRow + mx];
                    if (cov <= 0.02f) continue;
                    int idx = row + bx0 + mx;
                    Color32 cur = px[idx];
                    Color32 engrave = new Color32(68, 48, 20, 255);
                    px[idx] = Color32.Lerp(cur, engrave, cov * 0.88f);
                    height[idx] -= cov * 0.75f;
                }
            }

            // ---- Quadrant BR (x 512..1023, y 0..511): 4 Finely-Grained Metallic & Silicone Trim Bands ----
            FillBand(512, 0, 639, 511, new Color32(208, 214, 222, 255), 0.05f, 0.0f, 101u); // Brushed Stainless Steel
            FillBand(640, 0, 767, 511, new Color32(212, 172, 86, 255),  0.06f, 0.0f, 202u); // Antiqued Gold Brass
            FillBand(768, 0, 895, 511, new Color32(58, 62, 68, 255),    0.05f, 0.0f, 303u); // Parkerized Gunmetal Clamp
            FillBand(896, 0, 1023, 511, new Color32(62, 70, 56, 255),   0.04f, 0.0f, 404u); // Matte Olive Rubber Silencer

            // Generate crisp quadrant-clamped Sobel Normal Map
            Color[] nrmPx = new Color[S * S];
            const float bumpStrength = 1.55f;
            for (int y = 0; y < S; y++)
            {
                int qMinY = y < H ? 0 : H;
                int qMaxY = qMinY + H - 1;
                int ym = Math.Max(qMinY, y - 1);
                int yp = Math.Min(qMaxY, y + 1);
                for (int x = 0; x < S; x++)
                {
                    int qMinX = x < H ? 0 : H;
                    int qMaxX = qMinX + H - 1;
                    int xm = Math.Max(qMinX, x - 1);
                    int xp = Math.Min(qMaxX, x + 1);
                    float dhdx = (height[y * S + xp] - height[y * S + xm]) * bumpStrength;
                    float dhdy = (height[yp * S + x] - height[ym * S + x]) * bumpStrength;
                    Vector3 n = new Vector3(-dhdx, -dhdy, 1f).normalized;
                    nrmPx[y * S + x] = new Color(n.x * 0.5f + 0.5f, n.y * 0.5f + 0.5f, n.z * 0.5f + 0.5f, 1f);
                }
            }

            if (CachedMirrorCharmTex == null)
            {
                CachedMirrorCharmTex = new Texture2D(S, S, TextureFormat.RGBA32, true, false)
                {
                    name = "F4E_MirrorCharmAtlas",
                    wrapMode = TextureWrapMode.Clamp,
                    filterMode = FilterMode.Trilinear,
                    anisoLevel = 8
                };
            }
            CachedMirrorCharmTex.SetPixels32(px);
            CachedMirrorCharmTex.Apply(true, false);

            if (CachedMirrorCharmBumpTex == null)
            {
                CachedMirrorCharmBumpTex = new Texture2D(S, S, TextureFormat.RGBA32, true, true)
                {
                    name = "F4E_MirrorCharmNormal",
                    wrapMode = TextureWrapMode.Clamp,
                    filterMode = FilterMode.Trilinear,
                    anisoLevel = 8
                };
            }
            CachedMirrorCharmBumpTex.SetPixels(nrmPx);
            CachedMirrorCharmBumpTex.Apply(true, false);

            if (CachedMirrorCharmMetalMat != null)
            {
                CachedMirrorCharmMetalMat.mainTexture = CachedMirrorCharmTex;
                if (CachedMirrorCharmMetalMat.HasProperty("_BaseMap")) CachedMirrorCharmMetalMat.SetTexture("_BaseMap", CachedMirrorCharmTex);
                if (CachedMirrorCharmMetalMat.HasProperty("_BumpMap")) CachedMirrorCharmMetalMat.SetTexture("_BumpMap", CachedMirrorCharmBumpTex);
            }
            if (CachedMirrorCharmPaperMat != null)
            {
                CachedMirrorCharmPaperMat.mainTexture = CachedMirrorCharmTex;
                if (CachedMirrorCharmPaperMat.HasProperty("_BaseMap")) CachedMirrorCharmPaperMat.SetTexture("_BaseMap", CachedMirrorCharmTex);
                if (CachedMirrorCharmPaperMat.HasProperty("_BumpMap")) CachedMirrorCharmPaperMat.SetTexture("_BumpMap", CachedMirrorCharmBumpTex);
            }
        }

        internal static void EnsureMirrorCharmTexturesUpToDateIfCreated()
        {
            if (CachedMirrorCharmMetalMat != null) EnsureMirrorCharmTexturesUpToDate();
        }

        private static void BuildRoundedRectPerimeter(
            float halfW, float halfH, float cornerR, int segsPerCorner, out float[] px, out float[] py)
        {
            float cr = Mathf.Min(cornerR, Math.Min(halfW, halfH) - 0.0001f);
            float cx = halfW - cr;
            float cy = halfH - cr;
            int total = 4 * segsPerCorner;
            px = new float[total];
            py = new float[total];

            float[] sx = { 1f, -1f, -1f, 1f };
            float[] sy = { 1f, 1f, -1f, -1f };
            float[] aStart = { 0f, Mathf.PI * 0.5f, Mathf.PI, Mathf.PI * 1.5f };

            int k = 0;
            for (int c = 0; c < 4; c++)
            {
                for (int s = 0; s < segsPerCorner; s++)
                {
                    float a = aStart[c] + (Mathf.PI * 0.5f) * s / segsPerCorner;
                    px[k] = sx[c] * cx + cr * Mathf.Cos(a);
                    py[k] = sy[c] * cy + cr * Mathf.Sin(a);
                    k++;
                }
            }
        }

        private static void EmitSmoothBeveledPlate(
            F4Loader.CockpitMeshBuilder mb,
            Vector3 center, float halfW, float halfH, float halfT, float cornerR,
            float bevelInset, float bevelDropZ, float yawDeg,
            Rect frontUv, Rect backUv, Rect rimUv,
            bool frontMirrorU = false, bool backMirrorU = true)
        {
            Quaternion rot = Quaternion.Euler(0f, yawDeg, 0f);
            Vector3 rx = rot * Vector3.right;
            Vector3 ry = Vector3.up;
            Vector3 rz = rot * Vector3.forward;

            const int segsPerCorner = 9;
            BuildRoundedRectPerimeter(halfW, halfH, cornerR, segsPerCorner, out float[] ox, out float[] oy);
            BuildRoundedRectPerimeter(Math.Max(0.0008f, halfW - bevelInset), Math.Max(0.0008f, halfH - bevelInset),
                Math.Max(0.0004f, cornerR - bevelInset), segsPerCorner, out float[] ix, out float[] iy);

            int n = ox.Length;
            float innerZ = Math.Max(0.00005f, halfT - bevelDropZ);

            Vector3[] fIn  = new Vector3[n];
            Vector3[] fOut = new Vector3[n];
            Vector3[] bOut = new Vector3[n];
            Vector3[] bIn  = new Vector3[n];
            Vector2[] uvFIn = new Vector2[n];
            Vector2[] uvBIn = new Vector2[n];

            Vector2 EvalUv(Rect r, float x, float y, bool mirrorU)
            {
                float uf = (x / halfW + 1f) * 0.5f;
                if (mirrorU) uf = 1f - uf;
                float vf = (y / halfH + 1f) * 0.5f;
                return new Vector2(Mathf.Lerp(r.xMin, r.xMax, uf), Mathf.Lerp(r.yMin, r.yMax, vf));
            }

            Vector2 rimMid = rimUv.center;
            Vector2 rim00 = new Vector2(rimUv.xMin + 0.005f, rimUv.yMin + 0.005f);
            Vector2 rim10 = new Vector2(rimUv.xMax - 0.005f, rimUv.yMin + 0.005f);
            Vector2 rim11 = new Vector2(rimUv.xMax - 0.005f, rimUv.yMax - 0.005f);
            Vector2 rim01 = new Vector2(rimUv.xMin + 0.005f, rimUv.yMax - 0.005f);

            for (int i = 0; i < n; i++)
            {
                fIn[i]  = center + rx * ix[i] + ry * iy[i] - rz * halfT;
                fOut[i] = center + rx * ox[i] + ry * oy[i] - rz * innerZ;
                bOut[i] = center + rx * ox[i] + ry * oy[i] + rz * innerZ;
                bIn[i]  = center + rx * ix[i] + ry * iy[i] + rz * halfT;
                uvFIn[i] = EvalUv(frontUv, ix[i], iy[i], frontMirrorU);
                uvBIn[i] = EvalUv(backUv, ix[i], iy[i], backMirrorU);
            }

            Vector3 fCenter = center - rz * halfT;
            Vector3 bCenter = center + rz * halfT;

            for (int i = 0; i < n; i++)
            {
                int next = (i + 1) % n;
                Vector3 edgeOut = (rx * (ox[i] + ox[next]) + ry * (oy[i] + oy[next])).normalized;
                Vector2 uFi0 = EvalUv(frontUv, ox[i], oy[i], frontMirrorU);
                Vector2 uFi1 = EvalUv(frontUv, ox[next], oy[next], frontMirrorU);
                Vector2 uBi0 = EvalUv(backUv, ox[i], oy[i], backMirrorU);
                Vector2 uBi1 = EvalUv(backUv, ox[next], oy[next], backMirrorU);

                mb.Tri(fCenter, fIn[i], fIn[next], -rz, frontUv.center, uvFIn[i], uvFIn[next]);
                mb.Quad(fIn[i], fOut[i], fOut[next], fIn[next], (-rz * 0.72f + edgeOut * 0.69f).normalized, uvFIn[i], uFi0, uFi1, uvFIn[next]);
                mb.Quad(fOut[i], bOut[i], bOut[next], fOut[next], edgeOut, rim00, rim01, rim11, rim10);
                mb.Quad(bOut[i], bIn[i], bIn[next], bOut[next], (rz * 0.72f + edgeOut * 0.69f).normalized, uBi0, uvBIn[i], uvBIn[next], uBi1);
                mb.Tri(bCenter, bIn[next], bIn[i], rz, backUv.center, uvBIn[next], uvBIn[i]);
            }
            _ = rimMid;
        }

        private static void EmitSilencerBand(
            F4Loader.CockpitMeshBuilder mb,
            Vector3 center, float halfW, float halfH, float halfT, float cornerR,
            float bandWidth, float bandExtraT, float yawDeg, Rect bandUv)
        {
            Quaternion rot = Quaternion.Euler(0f, yawDeg, 0f);
            Vector3 rx = rot * Vector3.right;
            Vector3 ry = Vector3.up;
            Vector3 rz = rot * Vector3.forward;

            const int segsPerCorner = 9;
            float outW = halfW + bandWidth * 0.55f;
            float outH = halfH + bandWidth * 0.55f;
            float inW = halfW - bandWidth * 0.45f;
            float inH = halfH - bandWidth * 0.45f;
            BuildRoundedRectPerimeter(outW, outH, cornerR + bandWidth * 0.5f, segsPerCorner, out float[] ox, out float[] oy);
            BuildRoundedRectPerimeter(inW, inH, Math.Max(0.0005f, cornerR - bandWidth * 0.45f), segsPerCorner, out float[] ix, out float[] iy);

            float tLip = halfT + bandExtraT;
            float tMid = tLip * 0.55f;
            int n = ox.Length;
            Vector2 u00 = new Vector2(bandUv.xMin + 0.005f, bandUv.yMin + 0.005f);
            Vector2 u10 = new Vector2(bandUv.xMax - 0.005f, bandUv.yMin + 0.005f);
            Vector2 u11 = new Vector2(bandUv.xMax - 0.005f, bandUv.yMax - 0.005f);
            Vector2 u01 = new Vector2(bandUv.xMin + 0.005f, bandUv.yMax - 0.005f);

            for (int i = 0; i < n; i++)
            {
                int next = (i + 1) % n;
                Vector3 edgeOut = (rx * (ox[i] + ox[next]) + ry * (oy[i] + oy[next])).normalized;

                Vector3 fi0 = center + rx * ix[i] + ry * iy[i] - rz * tLip;
                Vector3 fi1 = center + rx * ix[next] + ry * iy[next] - rz * tLip;
                Vector3 fm0 = center + rx * ox[i] + ry * oy[i] - rz * tMid;
                Vector3 fm1 = center + rx * ox[next] + ry * oy[next] - rz * tMid;
                Vector3 bm0 = center + rx * ox[i] + ry * oy[i] + rz * tMid;
                Vector3 bm1 = center + rx * ox[next] + ry * oy[next] + rz * tMid;
                Vector3 bi0 = center + rx * ix[i] + ry * iy[i] + rz * tLip;
                Vector3 bi1 = center + rx * ix[next] + ry * iy[next] + rz * tLip;

                mb.Quad(fi0, fm0, fm1, fi1, (-rz * 0.8f + edgeOut * 0.6f).normalized, u00, u10, u11, u01);
                mb.Quad(fm0, bm0, bm1, fm1, edgeOut, u00, u10, u11, u01);
                mb.Quad(bm0, bi0, bi1, bm1, (rz * 0.8f + edgeOut * 0.6f).normalized, u00, u10, u11, u01);
            }
        }

        private static void EmitRecessedLocketMeshes(
            F4Loader.CockpitMeshBuilder frameMb,
            F4Loader.CockpitMeshBuilder photoMb,
            Vector3 center, float halfW, float halfH, float halfT, float cornerR,
            float bezelW, float yawDeg, Rect backUv, Rect brassUv, Rect picUv)
        {
            Quaternion rot = Quaternion.Euler(0f, yawDeg, 0f);
            Vector3 rx = rot * Vector3.right;
            Vector3 ry = Vector3.up;
            Vector3 rz = rot * Vector3.forward;

            const int segsPerCorner = 9;
            float inW = halfW - bezelW;
            float inH = halfH - bezelW;
            float inCorner = Math.Max(0.0005f, cornerR - bezelW * 0.7f);
            float midW = halfW - bezelW * 0.35f;
            float midH = halfH - bezelW * 0.35f;

            BuildRoundedRectPerimeter(halfW, halfH, cornerR, segsPerCorner, out float[] ox, out float[] oy);
            BuildRoundedRectPerimeter(midW, midH, Math.Max(0.0005f, cornerR - bezelW * 0.35f), segsPerCorner, out float[] mx, out float[] my);
            BuildRoundedRectPerimeter(inW, inH, inCorner, segsPerCorner, out float[] ix, out float[] iy);

            float zFrontRim = -halfT;
            float zWallMid = -halfT * 0.55f;
            float zPhoto = -halfT + 0.00038f;
            float zBackRim = halfT * 0.68f;
            float zBackFace = halfT;

            Vector2 b00 = new Vector2(brassUv.xMin + 0.005f, brassUv.yMin + 0.005f);
            Vector2 b10 = new Vector2(brassUv.xMax - 0.005f, brassUv.yMin + 0.005f);
            Vector2 b11 = new Vector2(brassUv.xMax - 0.005f, brassUv.yMax - 0.005f);
            Vector2 b01 = new Vector2(brassUv.xMin + 0.005f, brassUv.yMax - 0.005f);

            int n = ox.Length;
            Vector3 bCenter = center + rz * zBackFace;

            Vector2 EvalBackUv(float x, float y)
            {
                float uf = 1f - (x / halfW + 1f) * 0.5f;
                float vf = (y / halfH + 1f) * 0.5f;
                return new Vector2(Mathf.Lerp(backUv.xMin, backUv.xMax, uf), Mathf.Lerp(backUv.yMin, backUv.yMax, vf));
            }

            Vector2 EvalPhotoUv(float x, float y)
            {
                float uf = (x / (inW + 0.0001f) + 1f) * 0.5f;
                float vf = (y / (inH + 0.0001f) + 1f) * 0.5f;
                return new Vector2(Mathf.Lerp(picUv.xMin, picUv.xMax, Mathf.Clamp01(uf)), Mathf.Lerp(picUv.yMin, picUv.yMax, Mathf.Clamp01(vf)));
            }

            for (int i = 0; i < n; i++)
            {
                int next = (i + 1) % n;
                Vector3 edgeOut = (rx * (ox[i] + ox[next]) + ry * (oy[i] + oy[next])).normalized;

                Vector3 fIn0 = center + rx * ix[i] + ry * iy[i] + rz * zFrontRim;
                Vector3 fIn1 = center + rx * ix[next] + ry * iy[next] + rz * zFrontRim;
                Vector3 fMid0 = center + rx * mx[i] + ry * my[i] + rz * zFrontRim;
                Vector3 fMid1 = center + rx * mx[next] + ry * my[next] + rz * zFrontRim;
                Vector3 fOut0 = center + rx * ox[i] + ry * oy[i] + rz * zWallMid;
                Vector3 fOut1 = center + rx * ox[next] + ry * oy[next] + rz * zWallMid;
                Vector3 pWall0 = center + rx * ix[i] + ry * iy[i] + rz * zPhoto;
                Vector3 pWall1 = center + rx * ix[next] + ry * iy[next] + rz * zPhoto;

                Vector3 bOut0 = center + rx * ox[i] + ry * oy[i] + rz * zBackRim;
                Vector3 bOut1 = center + rx * ox[next] + ry * oy[next] + rz * zBackRim;
                Vector3 bIn0 = center + rx * mx[i] + ry * my[i] + rz * zBackFace;
                Vector3 bIn1 = center + rx * mx[next] + ry * my[next] + rz * zBackFace;

                // Inner pocket lip + top bezel + outer chamfer + side wall + back chamfer + backplate
                frameMb.Quad(pWall0, fIn0, fIn1, pWall1, -edgeOut, b00, b10, b11, b01);
                frameMb.Quad(fIn0, fMid0, fMid1, fIn1, -rz, b00, b10, b11, b01);
                frameMb.Quad(fMid0, fOut0, fOut1, fMid1, (-rz * 0.7f + edgeOut * 0.7f).normalized, b00, b10, b11, b01);
                frameMb.Quad(fOut0, bOut0, bOut1, fOut1, edgeOut, b00, b10, b11, b01);
                frameMb.Quad(bOut0, bIn0, bIn1, bOut1, (rz * 0.7f + edgeOut * 0.7f).normalized, b00, b10, b11, b01);
                frameMb.Tri(bCenter, bIn1, bIn0, rz, backUv.center, EvalBackUv(mx[next], my[next]), EvalBackUv(mx[i], my[i]));

                // Precision-fitted photo card sitting slightly inside the recessed pocket
                Vector3 pc = center + rz * zPhoto;
                Vector3 pp0 = center + rx * (ix[i] * 1.015f) + ry * (iy[i] * 1.015f) + rz * zPhoto;
                Vector3 pp1 = center + rx * (ix[next] * 1.015f) + ry * (iy[next] * 1.015f) + rz * zPhoto;
                photoMb.Tri(pc, pp0, pp1, -rz, picUv.center, EvalPhotoUv(ix[i], iy[i]), EvalPhotoUv(ix[next], iy[next]));
            }
        }

        private static void EmitTorusLoop(
            F4Loader.CockpitMeshBuilder mb,
            Vector3 center, Vector3 axX, Vector3 axY,
            float majorR, float tubeR, int majorSegs, int tubeSegs,
            Rect uvRect, float turns = 1f, float coilAxialPitch = 0f, float startAngleRad = 0f)
        {
            Vector3 uX = axX.normalized;
            Vector3 uY = axY.normalized;
            Vector3 uZ = Vector3.Cross(uX, uY).normalized;

            Vector3[,] ringPts = new Vector3[majorSegs + 1, tubeSegs];
            for (int i = 0; i <= majorSegs; i++)
            {
                float frac = (float)i / majorSegs;
                float theta = startAngleRad + frac * turns * (2f * Mathf.PI);
                Vector3 radDir = uX * Mathf.Cos(theta) + uY * Mathf.Sin(theta);
                Vector3 ringPos = center + radDir * majorR + uZ * ((frac - 0.5f) * coilAxialPitch);

                for (int j = 0; j < tubeSegs; j++)
                {
                    float phi = j * (2f * Mathf.PI / tubeSegs);
                    Vector3 offset = radDir * (Mathf.Cos(phi) * tubeR) + uZ * (Mathf.Sin(phi) * tubeR);
                    ringPts[i, j] = ringPos + offset;
                }
            }

            Vector2 u00 = new Vector2(uvRect.xMin + 0.005f, uvRect.yMin + 0.005f);
            Vector2 u10 = new Vector2(uvRect.xMax - 0.005f, uvRect.yMin + 0.005f);
            Vector2 u11 = new Vector2(uvRect.xMax - 0.005f, uvRect.yMax - 0.005f);
            Vector2 u01 = new Vector2(uvRect.xMin + 0.005f, uvRect.yMax - 0.005f);

            for (int i = 0; i < majorSegs; i++)
            {
                float theta = startAngleRad + ((i + 0.5f) / majorSegs) * turns * (2f * Mathf.PI);
                Vector3 radDir = uX * Mathf.Cos(theta) + uY * Mathf.Sin(theta);
                for (int j = 0; j < tubeSegs; j++)
                {
                    int jn = (j + 1) % tubeSegs;
                    float phiMid = (j + 0.5f) * (2f * Mathf.PI / tubeSegs);
                    Vector3 nOut = (radDir * Mathf.Cos(phiMid) + uZ * Mathf.Sin(phiMid)).normalized;
                    mb.Quad(ringPts[i, j], ringPts[i + 1, j], ringPts[i + 1, jn], ringPts[i, jn], nOut, u00, u10, u11, u01);
                }
            }

            if (Math.Abs(turns - 1f) > 0.05f || coilAxialPitch > 0.00001f)
            {
                // Cap open ends of helical split ring
                Vector3 tStart = (-uX * Mathf.Sin(startAngleRad) + uY * Mathf.Cos(startAngleRad)).normalized;
                float endA = startAngleRad + turns * (2f * Mathf.PI);
                Vector3 tEnd = (-uX * Mathf.Sin(endA) + uY * Mathf.Cos(endA)).normalized;
                Vector3 cStart = Vector3.zero, cEnd = Vector3.zero;
                for (int j = 0; j < tubeSegs; j++) { cStart += ringPts[0, j]; cEnd += ringPts[majorSegs, j]; }
                cStart /= tubeSegs; cEnd /= tubeSegs;
                for (int j = 0; j < tubeSegs; j++)
                {
                    int jn = (j + 1) % tubeSegs;
                    mb.Tri(cStart, ringPts[0, jn], ringPts[0, j], -tStart, u00, u10, u11);
                    mb.Tri(cEnd, ringPts[majorSegs, j], ringPts[majorSegs, jn], tEnd, u00, u10, u11);
                }
            }
        }

        private static void EmitBeadChain(
            F4Loader.CockpitMeshBuilder mb, Vector3 topPos, Vector3 bottomPos,
            float wireRad, float beadRad, int beadCount, Rect metalUv)
        {
            mb.CylinderBetween(topPos, bottomPos, wireRad, 8, metalUv);
            for (int i = 0; i < beadCount; i++)
            {
                float t = (i + 0.5f) / beadCount;
                Vector3 p = Vector3.Lerp(topPos, bottomPos, t);
                mb.Sphere(p, beadRad, latBands: 4, lonBands: 8, uv: metalUv);
            }
        }

        public static void GetOrCreateMirrorCharmAssets(
            out Material metalMat, out Material photoMat,
            out Mesh anchorMesh, out Mesh tagMesh,
            out Mesh locketFrameMesh, out Mesh locketPhotoMesh)
        {
            EnsureMirrorCharmTexturesUpToDate();

            if (CachedMirrorCharmMetalMat == null)
            {
                Shader sh = Shader.Find("Universal Render Pipeline/Lit")
                    ?? Shader.Find("Standard")
                    ?? Shader.Find("Universal Render Pipeline/Unlit");
                CachedMirrorCharmMetalMat = new Material(sh) { name = "F4E_MirrorCharmMetalMat" };
                CachedMirrorCharmMetalMat.mainTexture = CachedMirrorCharmTex;
                if (CachedMirrorCharmMetalMat.HasProperty("_BaseMap")) CachedMirrorCharmMetalMat.SetTexture("_BaseMap", CachedMirrorCharmTex);
                if (CachedMirrorCharmMetalMat.HasProperty("_MainTex")) CachedMirrorCharmMetalMat.SetTexture("_MainTex", CachedMirrorCharmTex);
                if (CachedMirrorCharmMetalMat.HasProperty("_BumpMap"))
                {
                    CachedMirrorCharmMetalMat.EnableKeyword("_NORMALMAP");
                    CachedMirrorCharmMetalMat.SetTexture("_BumpMap", CachedMirrorCharmBumpTex);
                    if (CachedMirrorCharmMetalMat.HasProperty("_BumpScale")) CachedMirrorCharmMetalMat.SetFloat("_BumpScale", 0.65f);
                }
                if (CachedMirrorCharmMetalMat.HasProperty("_BaseColor")) CachedMirrorCharmMetalMat.SetColor("_BaseColor", Color.white);
                if (CachedMirrorCharmMetalMat.HasProperty("_Color")) CachedMirrorCharmMetalMat.SetColor("_Color", Color.white);
                if (CachedMirrorCharmMetalMat.HasProperty("_Metallic")) CachedMirrorCharmMetalMat.SetFloat("_Metallic", 0.78f);
                if (CachedMirrorCharmMetalMat.HasProperty("_Smoothness")) CachedMirrorCharmMetalMat.SetFloat("_Smoothness", 0.62f);
                if (CachedMirrorCharmMetalMat.HasProperty("_Cull")) CachedMirrorCharmMetalMat.SetFloat("_Cull", 2f);
            }

            if (CachedMirrorCharmPaperMat == null)
            {
                Shader sh = Shader.Find("Universal Render Pipeline/Lit")
                    ?? Shader.Find("Standard")
                    ?? Shader.Find("Universal Render Pipeline/Unlit");
                CachedMirrorCharmPaperMat = new Material(sh) { name = "F4E_MirrorCharmPaperMat" };
                CachedMirrorCharmPaperMat.mainTexture = CachedMirrorCharmTex;
                if (CachedMirrorCharmPaperMat.HasProperty("_BaseMap")) CachedMirrorCharmPaperMat.SetTexture("_BaseMap", CachedMirrorCharmTex);
                if (CachedMirrorCharmPaperMat.HasProperty("_MainTex")) CachedMirrorCharmPaperMat.SetTexture("_MainTex", CachedMirrorCharmTex);
                if (CachedMirrorCharmPaperMat.HasProperty("_BumpMap"))
                {
                    CachedMirrorCharmPaperMat.EnableKeyword("_NORMALMAP");
                    CachedMirrorCharmPaperMat.SetTexture("_BumpMap", CachedMirrorCharmBumpTex);
                    if (CachedMirrorCharmPaperMat.HasProperty("_BumpScale")) CachedMirrorCharmPaperMat.SetFloat("_BumpScale", 0.40f);
                }
                if (CachedMirrorCharmPaperMat.HasProperty("_BaseColor")) CachedMirrorCharmPaperMat.SetColor("_BaseColor", Color.white);
                if (CachedMirrorCharmPaperMat.HasProperty("_Color")) CachedMirrorCharmPaperMat.SetColor("_Color", Color.white);
                if (CachedMirrorCharmPaperMat.HasProperty("_Metallic")) CachedMirrorCharmPaperMat.SetFloat("_Metallic", 0.0f);
                if (CachedMirrorCharmPaperMat.HasProperty("_Smoothness")) CachedMirrorCharmPaperMat.SetFloat("_Smoothness", 0.34f);
                if (CachedMirrorCharmPaperMat.HasProperty("_Cull")) CachedMirrorCharmPaperMat.SetFloat("_Cull", 2f);
            }

            Rect steelUv = new Rect(0.515f, 0.02f, 0.095f, 0.46f);
            Rect brassUv = new Rect(0.640f, 0.02f, 0.095f, 0.46f);
            Rect gunUv   = new Rect(0.765f, 0.02f, 0.095f, 0.46f);
            Rect oliveUv = new Rect(0.890f, 0.02f, 0.095f, 0.46f);

            Rect tagUv   = new Rect(0.015f, 0.515f, 0.470f, 0.470f);
            Rect picUv   = new Rect(0.510f, 0.510f, 0.480f, 0.480f);
            Rect backUv  = new Rect(0.015f, 0.015f, 0.470f, 0.470f);

            if (CachedMirrorCharmAnchorMesh == null)
            {
                // Brushed-gunmetal mirror lip U-clip clasp wrapping snugly onto mirror underside + chrome hex screw + eyelet + helical double split keyring
                var mb = new F4Loader.CockpitMeshBuilder();
                mb.Box(new Vector3(0f, 0.0018f, -0.0028f), new Vector3(0.0030f, 0f, 0f), new Vector3(0f, 0.0030f, 0f), new Vector3(0f, 0f, 0.0006f), gunUv);
                mb.Box(new Vector3(0f, 0.0022f, 0.0036f),  new Vector3(0.0030f, 0f, 0f), new Vector3(0f, 0.0032f, 0f), new Vector3(0f, 0f, 0.0006f), gunUv);
                mb.Box(new Vector3(0f, -0.0008f, 0.0004f), new Vector3(0.0030f, 0f, 0f), new Vector3(0f, 0.0006f, 0f), new Vector3(0f, 0f, 0.0036f), gunUv);
                mb.CylinderBetween(new Vector3(0f, 0.0018f, -0.0026f), new Vector3(0f, 0.0018f, -0.0038f), 0.0012f, 6, steelUv);

                // Hanging eyelet anchored cleanly under the clip + smooth helical split keyring hooked right through it
                EmitTorusLoop(mb, new Vector3(0f, -0.0020f, -0.0004f), Vector3.forward, Vector3.up, 0.0014f, 0.00042f, 18, 6, steelUv);
                EmitTorusLoop(mb, new Vector3(0.0012f, -0.0054f, -0.0008f), Vector3.right, Vector3.up, 0.0038f, 0.00042f, 32, 8, steelUv,
                    turns: 1.32f, coilAxialPitch: 0.00080f, startAngleRad: -0.45f);
                CachedMirrorCharmAnchorMesh = mb.ToSmoothMesh("F4E_MirrorCharm_Anchor", 65f);
            }

            if (CachedMirrorCharmTagMesh == null)
            {
                var mb = new F4Loader.CockpitMeshBuilder();
                Vector3 tagFwd = Quaternion.Euler(0f, -10f, 0f) * Vector3.forward;
                EmitTorusLoop(mb, new Vector3(0f, -0.0002f, 0f), Vector3.forward, Vector3.up, 0.0010f, 0.00032f, 14, 6, steelUv);
                EmitBeadChain(mb, new Vector3(0f, -0.0008f, 0f), new Vector3(0f, -0.0126f, 0f), 0.00022f, 0.00050f, 8, steelUv);
                EmitTorusLoop(mb, new Vector3(0f, -0.0135f, 0f), Vector3.right, Vector3.up, 0.00115f, 0.00030f, 16, 6, steelUv);
                EmitTorusLoop(mb, new Vector3(0f, -0.0154f, 0f), tagFwd, Vector3.up, 0.00145f, 0.00032f, 18, 6, steelUv);
                EmitSmoothBeveledPlate(mb, new Vector3(0f, -0.0258f, 0f), 0.0067f, 0.0120f, 0.00040f, 0.0061f,
                    0.00040f, 0.00014f, -10f, tagUv, steelUv, steelUv, frontMirrorU: false, backMirrorU: true);
                EmitSilencerBand(mb, new Vector3(0f, -0.0258f, 0f), 0.0067f, 0.0120f, 0.00040f, 0.0061f,
                    0.00055f, 0.00020f, -10f, oliveUv);
                CachedMirrorCharmTagMesh = mb.ToSmoothMesh("F4E_MirrorCharm_DogTag", 65f);
            }

            if (CachedMirrorCharmLocketFrameMesh == null || CachedMirrorCharmLocketPhotoMesh == null)
            {
                var fMb = new F4Loader.CockpitMeshBuilder();
                var pMb = new F4Loader.CockpitMeshBuilder();
                Vector3 locketRight = Quaternion.Euler(0f, 11f, 0f) * Vector3.right;
                EmitTorusLoop(fMb, new Vector3(0f, -0.0002f, 0f), Vector3.forward, Vector3.up, 0.00095f, 0.00030f, 14, 6, brassUv);
                EmitBeadChain(fMb, new Vector3(0f, -0.0008f, 0f), new Vector3(0f, -0.0076f, 0f), 0.00020f, 0.00046f, 5, brassUv);
                EmitTorusLoop(fMb, new Vector3(0f, -0.0085f, 0f), Vector3.forward, Vector3.up, 0.00110f, 0.00030f, 16, 6, brassUv);
                // Ornate brass locket top bail loop standing atop frame at y = -0.0098
                EmitTorusLoop(fMb, new Vector3(0f, -0.0098f, 0f), locketRight, Vector3.up, 0.00120f, 0.00036f, 18, 6, brassUv);
                EmitRecessedLocketMeshes(fMb, pMb, new Vector3(0f, -0.0214f, 0f), 0.0086f, 0.0108f, 0.00066f, 0.0022f,
                    0.00105f, 11f, backUv, brassUv, picUv);

                CachedMirrorCharmLocketFrameMesh = fMb.ToSmoothMesh("F4E_MirrorCharm_LocketFrame", 65f);
                CachedMirrorCharmLocketPhotoMesh = pMb.ToMesh("F4E_MirrorCharm_LocketPhoto");
            }

            metalMat = CachedMirrorCharmMetalMat;
            photoMat = CachedMirrorCharmPaperMat;
            anchorMesh = CachedMirrorCharmAnchorMesh;
            tagMesh = CachedMirrorCharmTagMesh;
            locketFrameMesh = CachedMirrorCharmLocketFrameMesh;
            locketPhotoMesh = CachedMirrorCharmLocketPhotoMesh;
        }

        /// <summary>
        /// Builds a head-bone-parented conformal helmet &amp; visor damage overlay mesh in <paramref name="headBone"/> local space.
        /// Safely uses <see cref="Transform.InverseTransformPoint"/> so FBX armature scaling is automatically exact.
        /// </summary>
        public static Mesh BuildHelmetDamageOverlayMesh(Pilot frontPilot, Transform headBone, Aircraft aircraft)
        {
            if (frontPilot == null || headBone == null) return null;

            Transform frameRef = frontPilot.transform;
            Vector3 up = frameRef.up;
            Vector3 fwd = frameRef.forward;
            Vector3 right = frameRef.right;

            // Default head shell centered just above the atlanto-occipital head pivot in pilot frame
            Vector3 skullCenterW = headBone.position + up * 0.056f + fwd * 0.014f;
            float rx = 0.122f;
            float ry = 0.128f;
            float rz = 0.132f;

            // If pilot mesh is readable, refine bounds directly from vertices weighted to headBone
            try
            {
                var smrs = frontPilot.GetComponentsInChildren<SkinnedMeshRenderer>(true);
                for (int i = 0; i < smrs.Length; i++)
                {
                    var smr = smrs[i];
                    if (smr == null || smr.sharedMesh == null || !smr.sharedMesh.isReadable) continue;
                    Transform[] bones = smr.bones;
                    if (bones == null) continue;
                    int headIdx = -1;
                    for (int b = 0; b < bones.Length; b++)
                    {
                        if (bones[b] == headBone) { headIdx = b; break; }
                    }
                    if (headIdx < 0) continue;

                    Vector3[] verts = smr.sharedMesh.vertices;
                    BoneWeight[] weights = smr.sharedMesh.boneWeights;
                    Matrix4x4[] bindPoses = smr.sharedMesh.bindposes;
                    if (verts == null || weights == null || bindPoses == null ||
                        verts.Length != weights.Length || headIdx >= bindPoses.Length)
                        continue;

                    Matrix4x4 headFromMesh = bindPoses[headIdx];
                    Vector3 minLocal = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
                    Vector3 maxLocal = new Vector3(float.MinValue, float.MinValue, float.MinValue);
                    int matched = 0;
                    for (int v = 0; v < verts.Length; v++)
                    {
                        if (weights[v].boneIndex0 == headIdx && weights[v].weight0 > 0.45f)
                        {
                            Vector3 p = headBone.TransformPoint(headFromMesh.MultiplyPoint3x4(verts[v]));
                            Vector3 rel = p - headBone.position;
                            Vector3 pf = new Vector3(Vector3.Dot(rel, right), Vector3.Dot(rel, up), Vector3.Dot(rel, fwd));
                            minLocal = Vector3.Min(minLocal, pf);
                            maxLocal = Vector3.Max(maxLocal, pf);
                            matched++;
                        }
                    }

                    if (matched > 24)
                    {
                        Vector3 mid = (minLocal + maxLocal) * 0.5f;
                        Vector3 ext = (maxLocal - minLocal) * 0.5f;
                        if (ext.x > 0.06f && ext.x < 0.25f && ext.y > 0.06f && ext.y < 0.28f && ext.z > 0.06f && ext.z < 0.28f)
                        {
                            skullCenterW = headBone.position + right * mid.x + up * mid.y + fwd * mid.z;
                            rx = ext.x + 0.008f;
                            ry = ext.y + 0.008f;
                            rz = ext.z + 0.010f;
                        }
                        break;
                    }
                }
            }
            catch { }

            // Align eye band cleanly if aircraft cockpit viewpoint is known and within reasonable anatomical bounds
            if (aircraft != null && aircraft.cockpit != null)
            {
                Vector3 eyeW = aircraft.cockpit.transform.TransformPoint(F4Loader.F4PilotEyePosInCockpit);
                float dy = Vector3.Dot(eyeW - headBone.position, up);
                if (dy > 0.02f && dy < 0.16f)
                {
                    float targetCenterY = dy - 0.006f;
                    skullCenterW = headBone.position + up * targetCenterY + fwd * Vector3.Dot(skullCenterW - headBone.position, fwd);
                }
            }

            // Emit smooth hemispherical HGU-55 visor shield + brow/helmet dome + cheek/mask curve mapped to headBone local space
            const int lonSteps = 14;
            const int latSteps = 10;
            const float lonMinDeg = -76f;
            const float lonMaxDeg = 76f;
            const float latMinDeg = -28f;
            const float latMaxDeg = 74f;

            int rowStride = lonSteps + 1;
            int vertCount = rowStride * (latSteps + 1);
            var vertsOut = new Vector3[vertCount];
            var normsOut = new Vector3[vertCount];
            var uvsOut = new Vector2[vertCount];
            var trisOut = new int[lonSteps * latSteps * 6];

            for (int j = 0; j <= latSteps; j++)
            {
                float vf = j / (float)latSteps;
                float lat = Mathf.Lerp(latMinDeg, latMaxDeg, vf) * Mathf.Deg2Rad;
                float cosLat = Mathf.Cos(lat);
                float sinLat = Mathf.Sin(lat);
                // Visor bulges slightly proud (+8mm) in lower front region (lat -18..+24)
                float visorBulge = Mathf.Clamp01(1f - Mathf.Abs((lat * Mathf.Rad2Deg - 3f) / 24f)) * 0.009f;

                for (int i = 0; i <= lonSteps; i++)
                {
                    float uf = i / (float)lonSteps;
                    float lon = Mathf.Lerp(lonMinDeg, lonMaxDeg, uf) * Mathf.Deg2Rad;
                    float sinLon = Mathf.Sin(lon);
                    float cosLon = Mathf.Cos(lon);

                    Vector3 worldDir = (right * (cosLat * sinLon) + up * sinLat + fwd * (cosLat * cosLon)).normalized;
                    Vector3 pW = skullCenterW
                        + right * (rx * cosLat * sinLon)
                        + up    * (ry * sinLat)
                        + fwd   * ((rz + visorBulge * Mathf.Max(0f, cosLon)) * cosLat * cosLon);

                    int idx = j * rowStride + i;
                    vertsOut[idx] = headBone.InverseTransformPoint(pW);
                    normsOut[idx] = headBone.InverseTransformDirection(worldDir).normalized;
                    uvsOut[idx] = new Vector2(Mathf.Lerp(0.06f, 0.94f, uf), Mathf.Lerp(0.05f, 0.95f, vf));
                }
            }

            int t = 0;
            for (int j = 0; j < latSteps; j++)
            {
                for (int i = 0; i < lonSteps; i++)
                {
                    int a = j * rowStride + i;
                    int b = a + 1;
                    int c = (j + 1) * rowStride + i;
                    int d = c + 1;
                    trisOut[t++] = a; trisOut[t++] = c; trisOut[t++] = b;
                    trisOut[t++] = b; trisOut[t++] = c; trisOut[t++] = d;
                }
            }

            Mesh m = new Mesh { name = "F4E_PilotHelmet_DmgOverlay" };
            m.vertices = vertsOut;
            m.normals = normsOut;
            m.uv = uvsOut;
            m.triangles = trisOut;
            m.RecalculateBounds();
            return m;
        }

        // ---- Image-Based 2D Glass Fracture & Arterial Blood Compositors ----

        public struct ImpactSpec
        {
            public float u;
            public float v;
            public float radius;
            public float severity;
            public int seed;
            /// <summary>0 = auto pick from seed; 1..4 = explicit 2x2 atlas tile (value - 1).</summary>
            public int tileMode;
        }

        /// <summary>
        /// Decodes both photographic atlases once (call at load time so the PNG decode never hitches gameplay).
        /// </summary>
        public static void WarmUpAtlases()
        {
            EnsureAtlasLoaded("f4e_dmg_cracks_atlas.png", ref CachedCrackAtlas, ref CrackAtlasW, ref CrackAtlasH, ref CrackAtlasTriedLoad);
            EnsureAtlasLoaded("f4e_dmg_blood_atlas.png", ref CachedBloodAtlas, ref BloodAtlasW, ref BloodAtlasH, ref BloodAtlasTriedLoad);
        }

        /// <summary>Loads at most one not-yet-loaded atlas; returns true if it did work this call.</summary>
        public static bool WarmUpNextAtlas()
        {
            if (!CrackAtlasTriedLoad)
            {
                EnsureAtlasLoaded("f4e_dmg_cracks_atlas.png", ref CachedCrackAtlas, ref CrackAtlasW, ref CrackAtlasH, ref CrackAtlasTriedLoad);
                return true;
            }
            if (!BloodAtlasTriedLoad)
            {
                EnsureAtlasLoaded("f4e_dmg_blood_atlas.png", ref CachedBloodAtlas, ref BloodAtlasW, ref BloodAtlasH, ref BloodAtlasTriedLoad);
                return true;
            }
            return false;
        }

        private static void EnsureAtlasLoaded(string filename, ref Color32[] pixels, ref int w, ref int h, ref bool tried)
        {
            if (tried) return;
            tried = true;
            try
            {
                byte[] bytes = F4Loader.LoadAssetBytes(filename);
                if (bytes == null || bytes.Length < 16)
                {
                    Debug.LogWarning($"[F4 Damage] Embedded atlas '{filename}' missing or empty.");
                    return;
                }

                var tmp = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                if (tmp.LoadImage(bytes, false))
                {
                    w = tmp.width;
                    h = tmp.height;
                    pixels = tmp.GetPixels32();
                }
                UnityEngine.Object.Destroy(tmp);
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[F4 Damage] Failed to load atlas '{filename}': {ex.Message}");
            }
        }

        public static void RenderCrackTexture(Color32[] pixels, int size, List<ImpactSpec> impacts, float globalCrack01, float uAspect = 1.0f) =>
            RenderCrackTexture(pixels, size, size, impacts, globalCrack01, uAspect);

        public static void RenderCrackTexture(Color32[] pixels, int width, int height, List<ImpactSpec> impacts, float globalCrack01, float uAspect = 1.0f)
        {
            Array.Clear(pixels, 0, pixels.Length);
            if (impacts == null || impacts.Count == 0 || globalCrack01 <= 0.01f) return;

            EnsureAtlasLoaded("f4e_dmg_cracks_atlas.png", ref CachedCrackAtlas, ref CrackAtlasW, ref CrackAtlasH, ref CrackAtlasTriedLoad);
            if (CachedCrackAtlas == null) return;

            for (int i = 0; i < impacts.Count; i++)
            {
                ImpactSpec imp = impacts[i];
                uint rng = (uint)imp.seed * 747796405u + 2891336453u;
                int tile = (imp.tileMode >= 1 && imp.tileMode <= 4)
                    ? (imp.tileMode - 1)
                    : (int)((rng >> 4) & 3u);
                rng ^= rng << 13; rng ^= rng >> 17; rng ^= rng << 5;
                float angle = ((rng & 1023u) / 1023f) * (Mathf.PI * 2f);
                bool flipX = ((rng >> 12) & 1u) != 0u;
                float alphaMul = Mathf.Lerp(0.76f, 0.96f, Mathf.Max(imp.severity, globalCrack01 * 0.85f));

                StampAtlasTile(
                    pixels, width, height,
                    CachedCrackAtlas, CrackAtlasW, CrackAtlasH,
                    tile, imp.u, imp.v, imp.radius, uAspect, angle, flipX, alphaMul);
            }
        }

        public static void RenderBloodTexture(Color32[] pixels, int size, List<ImpactSpec> splatters, float blood01, float uAspect = 1.0f)
        {
            Array.Clear(pixels, 0, pixels.Length);
            if (splatters == null || splatters.Count == 0 || blood01 <= 0.01f) return;

            EnsureAtlasLoaded("f4e_dmg_blood_atlas.png", ref CachedBloodAtlas, ref BloodAtlasW, ref BloodAtlasH, ref BloodAtlasTriedLoad);
            if (CachedBloodAtlas == null) return;

            for (int i = 0; i < splatters.Count; i++)
            {
                ImpactSpec sp = splatters[i];
                uint rng = (uint)sp.seed * 747796405u + 2891336453u;
                int tile = (sp.tileMode >= 1 && sp.tileMode <= 4)
                    ? (sp.tileMode - 1)
                    : (int)((rng >> 4) & 3u);
                rng ^= rng << 13; rng ^= rng >> 17; rng ^= rng << 5;

                // Tile 2 is the top-left curved arc with vertical gravity drips; keep near upright
                float angle = (tile == 2)
                    ? (((rng & 255u) / 255f) - 0.5f) * 0.34f
                    : ((rng & 1023u) / 1023f) * (Mathf.PI * 2f);
                bool flipX = ((rng >> 12) & 1u) != 0u;
                float alphaMul = Mathf.Lerp(0.68f, 0.90f, Mathf.Max(sp.severity, blood01 * 0.85f));

                StampAtlasTile(
                    pixels, size, size,
                    CachedBloodAtlas, BloodAtlasW, BloodAtlasH,
                    tile, sp.u, sp.v, sp.radius, uAspect, angle, flipX, alphaMul);
            }
        }

        private static uint HashUint(uint x)
        {
            x ^= x >> 16; x *= 2246822519u;
            x ^= x >> 13; x *= 3266489917u;
            x ^= x >> 16;
            return x;
        }

        private static void StampFacetedGlassBlowout(
            Color32[] pixels, int size,
            float cellCenterU, float cellCenterV, float cellGlassRadPx,
            float hitU, float hitV, float blowoutRadPx, int seed)
        {
            int cx = Mathf.RoundToInt(hitU * size);
            int cy = Mathf.RoundToInt(hitV * size);
            int dialCx = Mathf.RoundToInt(cellCenterU * size);
            int dialCy = Mathf.RoundToInt(cellCenterV * size);
            float glassRadSq = cellGlassRadPx * cellGlassRadPx;

            // Piecewise-linear faceted angular polygon radii -> realistic crystalline shards instead of sinusoidal circles
            const int spokes = 16;
            float[] spokeRad = new float[spokes];
            for (int s = 0; s < spokes; s++)
            {
                uint h = HashUint((uint)(seed * 193 + s * 977));
                float rNorm = (h & 255u) / 255f;
                // Alternating deep jutting glass teeth and missing glass gaps
                spokeRad[s] = blowoutRadPx * ((s & 1) == 0 ? Mathf.Lerp(0.38f, 0.72f, rNorm) : Mathf.Lerp(0.85f, 1.38f, rNorm));
            }

            int maxR = Mathf.CeilToInt(blowoutRadPx * 1.45f + 5f);
            int x0 = Mathf.Max(0, cx - maxR);
            int x1 = Mathf.Min(size - 1, cx + maxR);
            int y0 = Mathf.Max(0, cy - maxR);
            int y1 = Mathf.Min(size - 1, cy + maxR);
            const float invTwoPi = spokes / (Mathf.PI * 2f);

            for (int y = y0; y <= y1; y++)
            {
                float dy = y - cy;
                float gdY = y - dialCy;
                int row = y * size;
                for (int x = x0; x <= x1; x++)
                {
                    float gdX = x - dialCx;
                    if (gdX * gdX + gdY * gdY > glassRadSq) continue;

                    float dx = x - cx;
                    float dist = Mathf.Sqrt(dx * dx + dy * dy);
                    if (dist > maxR) continue;

                    float ang = Mathf.Atan2(dy, dx);
                    if (ang < 0f) ang += Mathf.PI * 2f;
                    float sf = ang * invTwoPi;
                    int s0 = ((int)sf) % spokes;
                    int s1 = (s0 + 1) % spokes;
                    float polyR = Mathf.Lerp(spokeRad[s0], spokeRad[s1], sf - (int)sf);

                    if (dist <= polyR * 0.86f)
                    {
                        // Translucent dark recessed interior behind missing glass (dial needle & sub-ticks remain faintly shadowed, not flat opaque!)
                        pixels[row + x] = new Color32(10, 12, 14, 178);
                    }
                    else if (dist <= polyR + 2.0f)
                    {
                        // Sharp bright chipped silicate glass bevel edge
                        pixels[row + x] = new Color32(226, 238, 246, 232);
                    }
                    else if (dist <= polyR + 4.5f)
                    {
                        float rimT = 1f - (dist - (polyR + 2.0f)) / 2.5f;
                        byte a = (byte)Mathf.Clamp((int)(rimT * 105f), 0, 105);
                        if (a > pixels[row + x].a)
                            pixels[row + x] = new Color32(190, 206, 214, a);
                    }
                }
            }
        }

        private static void PaintMirrorDelaminationPatch(Color32[] pixels, int texW, int texH, float uCenter, float vCenter, float radPx, int seed)
        {
            int cx = Mathf.RoundToInt(uCenter * texW);
            int cy = Mathf.RoundToInt(vCenter * texH);
            int maxR = Mathf.CeilToInt(radPx * 1.45f);
            int x0 = Mathf.Max(0, cx - maxR);
            int x1 = Mathf.Min(texW - 1, cx + maxR);
            int y0 = Mathf.Max(0, cy - maxR);
            int y1 = Mathf.Min(texH - 1, cy + maxR);
            float ph = (seed & 127) * 0.05f;

            for (int y = y0; y <= y1; y++)
            {
                float dy = (y - cy) * 1.15f;
                int row = y * texW;
                for (int x = x0; x <= x1; x++)
                {
                    float dx = (x - cx) * 0.90f;
                    float d = Mathf.Sqrt(dx * dx + dy * dy);
                    if (d > maxR) continue;
                    float ang = Mathf.Atan2(dy, dx);
                    float edge = radPx * (0.85f + 0.24f * Mathf.Sin(ang * 5f + ph) + 0.14f * Mathf.Cos(ang * 11f - ph));
                    if (d <= edge)
                    {
                        float t = d / Mathf.Max(1f, edge);
                        Color32 src = t < 0.72f
                            ? new Color32(12, 13, 15, (byte)Mathf.Lerp(235, 195, t / 0.72f))
                            : new Color32(148, 156, 162, 175);
                        if (src.a > pixels[row + x].a)
                            pixels[row + x] = src;
                    }
                }
            }
        }

        private static void ClipCellToBezelCircle(Color32[] pixels, int size, float cellCenterU, float cellCenterV, float radPx)
        {
            int cX = Mathf.RoundToInt(cellCenterU * size);
            int cY = Mathf.RoundToInt(cellCenterV * size);
            int cellSize = size >> 2;
            int bx0 = Mathf.Clamp(cX - (cellSize >> 1), 0, size - 1);
            int bx1 = Mathf.Clamp(cX + (cellSize >> 1), 0, size - 1);
            int by0 = Mathf.Clamp(cY - (cellSize >> 1), 0, size - 1);
            int by1 = Mathf.Clamp(cY + (cellSize >> 1), 0, size - 1);
            float rSq = radPx * radPx;

            for (int y = by0; y <= by1; y++)
            {
                float dy = y - cY;
                int row = y * size;
                for (int x = bx0; x <= bx1; x++)
                {
                    float dx = x - cX;
                    if (dx * dx + dy * dy > rSq)
                        pixels[row + x] = new Color32(0, 0, 0, 0);
                }
            }
        }

        public static void RenderGaugeCracksTexture(Color32[] pixels, int size, int dmgSeed, float avionics01, float cockpit01, float blood01)
        {
            Array.Clear(pixels, 0, pixels.Length);
            EnsureAtlasLoaded("f4e_dmg_cracks_atlas.png", ref CachedCrackAtlas, ref CrackAtlasW, ref CrackAtlasH, ref CrackAtlasTriedLoad);
            if (blood01 > 0.20f)
                EnsureAtlasLoaded("f4e_dmg_blood_atlas.png", ref CachedBloodAtlas, ref BloodAtlasW, ref BloodAtlasH, ref BloodAtlasTriedLoad);

            float lvl = Mathf.Max(avionics01, cockpit01);
            if (CachedCrackAtlas == null || lvl <= 0.14f) return;

            float glassRadPx = size * 0.112f;

            for (int k = 0; k < 15; k++)
            {
                uint h0 = HashUint((uint)(dmgSeed ^ ((k + 1) * 747796405)));
                uint h1 = HashUint(h0 ^ 2891336453u);
                uint h2 = HashUint(h1 ^ 1597334677u);

                // Stagger per-dial breakage thresholds across [0.16..0.86] so random gauges crack per hit & sortie
                float breakThresh = Mathf.Lerp(0.16f, 0.86f, (h0 & 1023u) / 1023f);
                if (lvl < breakThresh) continue;

                float localLvl = Mathf.Clamp01((lvl - breakThresh) / 0.34f);
                float cellCenterU = (k & 3) * 0.25f + 0.125f;
                float cellCenterV = (k >> 2) * 0.25f + 0.125f;

                // Random off-center impact location within the dial glass (bias toward rim/bezel corner for authentic edge hits!)
                float az = ((h1 & 1023u) / 1023f) * (Mathf.PI * 2f);
                float radialFrac = Mathf.Lerp(0.24f, 0.80f, ((h1 >> 10) & 255u) / 255f);
                float hitU = cellCenterU + Mathf.Cos(az) * 0.095f * radialFrac;
                float hitV = cellCenterV + Mathf.Sin(az) * 0.095f * radialFrac;

                int tile = (int)((h0 >> 12) & 3u);
                float angle = (((h1 >> 18) & 1023u) / 1023f) * (Mathf.PI * 2f);
                bool flipX = ((h2 >> 3) & 1u) != 0u;
                float stampRad = Mathf.Lerp(0.068f, 0.105f, localLvl);

                StampAtlasTile(
                    pixels, size, size,
                    CachedCrackAtlas, CrackAtlasW, CrackAtlasH,
                    tile, hitU, hitV, stampRad, 1.0f, angle, flipX, Mathf.Lerp(0.68f, 0.94f, localLvl));

                // Secondary smaller corner craze on some heavy hits
                if (localLvl > 0.52f && ((h2 >> 5) & 1u) == 0u)
                {
                    float az2 = az + Mathf.Lerp(1.6f, 3.6f, ((h2 >> 8) & 255u) / 255f);
                    float hitU2 = cellCenterU + Mathf.Cos(az2) * 0.072f;
                    float hitV2 = cellCenterV + Mathf.Sin(az2) * 0.072f;
                    StampAtlasTile(
                        pixels, size, size,
                        CachedCrackAtlas, CrackAtlasW, CrackAtlasH,
                        (tile + 2) & 3, hitU2, hitV2, 0.062f, 1.0f, angle + 1.1f, !flipX, Mathf.Lerp(0.55f, 0.82f, localLvl));
                }

                // Roughly 30% of severely damaged random dials suffer an asymmetric faceted glass corner/off-center blowout (never a centered cog!)
                bool blowout = localLvl >= 0.65f && (((h2 >> 16) & 7u) < 3u);
                if (blowout)
                {
                    float holeRadPx = Mathf.Lerp(6.5f, 11.5f, ((h2 >> 20) & 255u) / 255f);
                    StampFacetedGlassBlowout(pixels, size, cellCenterU, cellCenterV, glassRadPx, hitU, hitV, holeRadPx, unchecked((int)h2));
                }

                if (blood01 > 0.25f && CachedBloodAtlas != null && (((h2 >> 28) & 3u) == 0u))
                {
                    StampAtlasTile(
                        pixels, size, size,
                        CachedBloodAtlas, BloodAtlasW, BloodAtlasH,
                        (int)((h1 >> 6) & 3u), hitU, hitV, 0.042f, 1.0f, angle * 0.5f, !flipX, Mathf.Clamp01(blood01 * 0.82f));
                }

                // Mask strictly to circular glass lens inside the dial bezel
                ClipCellToBezelCircle(pixels, size, cellCenterU, cellCenterV, glassRadPx);
            }
        }

        public static void RenderMirrorDamageTexture(Color32[] pixels, int w, int h, int dmgSeed, float crack01, float blood01)
        {
            Array.Clear(pixels, 0, pixels.Length);
            EnsureAtlasLoaded("f4e_dmg_cracks_atlas.png", ref CachedCrackAtlas, ref CrackAtlasW, ref CrackAtlasH, ref CrackAtlasTriedLoad);
            if (blood01 > 0.08f)
                EnsureAtlasLoaded("f4e_dmg_blood_atlas.png", ref CachedBloodAtlas, ref BloodAtlasW, ref BloodAtlasH, ref BloodAtlasTriedLoad);
            if (CachedCrackAtlas == null) return;

            const float stadiumAspect = 0.42f;
            float crackA = Mathf.Lerp(0.75f, 0.97f, crack01);

            float R(int salt, float lo, float hi)
            {
                uint hv = HashUint((uint)(dmgSeed ^ (salt * 747796405)));
                return Mathf.Lerp(lo, hi, (hv & 65535u) / 65535f);
            }
            int RI(int salt, int mod) => (int)(HashUint((uint)(dmgSeed ^ (salt * 1597334677))) % (uint)mod);

            // 1. Left mirror: random quadrant crack impact + optional delamination chip
            if (crack01 > 0.16f)
            {
                float lu1 = R(1, 0.07f, 0.26f);
                float lv1 = R(2, 0.25f, 0.76f);
                StampAtlasTile(pixels, w, h, CachedCrackAtlas, CrackAtlasW, CrackAtlasH,
                    RI(3, 4), lu1, lv1, R(4, 0.26f, 0.36f), stadiumAspect, R(5, 0f, 6.28f), RI(6, 2) == 0, crackA);
                if (crack01 > 0.45f)
                {
                    float lu2 = lu1 < 0.165f ? R(7, 0.20f, 0.28f) : R(7, 0.05f, 0.13f);
                    float lv2 = lv1 < 0.50f  ? R(8, 0.56f, 0.78f) : R(8, 0.22f, 0.44f);
                    StampAtlasTile(pixels, w, h, CachedCrackAtlas, CrackAtlasW, CrackAtlasH,
                        RI(9, 4), lu2, lv2, 0.25f, stadiumAspect, R(10, 0f, 6.28f), RI(11, 2) == 0, crackA * 0.85f);
                    PaintMirrorDelaminationPatch(pixels, w, h, lu1 < 0.165f ? 0.06f : 0.27f, R(12, 0.22f, 0.78f), R(13, 16f, 24f), dmgSeed + 103);
                }
            }

            // 2. Center mirror: randomized outer-corner/edge cracks so center pilot helmet remains unobstructed
            if (crack01 > 0.28f)
            {
                bool rightCorner = RI(20, 2) == 0;
                float cu1 = rightCorner ? R(21, 0.57f, 0.63f) : R(21, 0.37f, 0.43f);
                float cv1 = R(22, 0.22f, 0.40f);
                StampAtlasTile(pixels, w, h, CachedCrackAtlas, CrackAtlasW, CrackAtlasH,
                    RI(23, 4), cu1, cv1, 0.23f, stadiumAspect, R(24, 0f, 6.28f), RI(25, 2) == 0, crackA);
                if (crack01 > 0.52f)
                {
                    float cu2 = rightCorner ? R(26, 0.37f, 0.42f) : R(26, 0.58f, 0.63f);
                    float cv2 = R(27, 0.64f, 0.80f);
                    StampAtlasTile(pixels, w, h, CachedCrackAtlas, CrackAtlasW, CrackAtlasH,
                        RI(28, 4), cu2, cv2, 0.21f, stadiumAspect, R(29, 0f, 6.28f), RI(30, 2) == 0, crackA * 0.90f);
                    PaintMirrorDelaminationPatch(pixels, w, h, rightCorner ? 0.635f : 0.365f, R(31, 0.20f, 0.32f), R(32, 14f, 20f), dmgSeed + 409);
                }
            }

            // 3. Right mirror: randomized heavy fracture + dead backing flake
            if (crack01 > 0.18f)
            {
                float ru1 = R(41, 0.73f, 0.93f);
                float rv1 = R(42, 0.25f, 0.76f);
                StampAtlasTile(pixels, w, h, CachedCrackAtlas, CrackAtlasW, CrackAtlasH,
                    RI(43, 4), ru1, rv1, R(44, 0.27f, 0.37f), stadiumAspect, R(45, 0f, 6.28f), RI(46, 2) == 0, crackA);
                if (crack01 > 0.40f)
                {
                    float ru2 = ru1 > 0.835f ? R(47, 0.71f, 0.79f) : R(47, 0.88f, 0.95f);
                    float rv2 = rv1 > 0.50f  ? R(48, 0.22f, 0.42f) : R(48, 0.58f, 0.78f);
                    StampAtlasTile(pixels, w, h, CachedCrackAtlas, CrackAtlasW, CrackAtlasH,
                        RI(49, 4), ru2, rv2, 0.26f, stadiumAspect, R(50, 0f, 6.28f), RI(51, 2) == 0, crackA * 0.90f);
                    PaintMirrorDelaminationPatch(pixels, w, h, ru1 > 0.835f ? 0.94f : 0.73f, R(52, 0.22f, 0.78f), R(53, 18f, 26f), dmgSeed + 731);
                }
            }

            if (blood01 > 0.08f && CachedBloodAtlas != null)
            {
                float bA = Mathf.Lerp(0.65f, 0.92f, blood01);
                StampAtlasTile(pixels, w, h, CachedBloodAtlas, BloodAtlasW, BloodAtlasH,
                    2, R(60, 0.11f, 0.24f), R(61, 0.30f, 0.62f), 0.135f, stadiumAspect, R(62, -0.3f, 0.3f), RI(63, 2) == 0, bA);
                StampAtlasTile(pixels, w, h, CachedBloodAtlas, BloodAtlasW, BloodAtlasH,
                    1, R(64, 0.42f, 0.58f), 0.19f, 0.095f, stadiumAspect, R(65, -0.35f, 0.35f), RI(66, 2) == 0, bA * 0.78f);
                StampAtlasTile(pixels, w, h, CachedBloodAtlas, BloodAtlasW, BloodAtlasH,
                    3, R(67, 0.74f, 0.90f), R(68, 0.32f, 0.66f), 0.145f, stadiumAspect, R(69, -0.3f, 0.3f), RI(70, 2) == 0, bA);
            }
        }

        public static void RenderHelmetDamageTexture(Color32[] pixels, int size, float blood01, float cockpit01)
        {
            Array.Clear(pixels, 0, pixels.Length);
            EnsureAtlasLoaded("f4e_dmg_cracks_atlas.png", ref CachedCrackAtlas, ref CrackAtlasW, ref CrackAtlasH, ref CrackAtlasTriedLoad);
            EnsureAtlasLoaded("f4e_dmg_blood_atlas.png", ref CachedBloodAtlas, ref BloodAtlasW, ref BloodAtlasH, ref BloodAtlasTriedLoad);

            // Visor lens covers lower-center band (u 0.18..0.82, v 0.22..0.52); upper helmet brow/crown (v 0.54..0.92)
            if (CachedCrackAtlas != null && cockpit01 > 0.22f)
            {
                float cA = Mathf.Lerp(0.75f, 0.96f, cockpit01);
                // Visor fracture star across right-center polycarbonate lens
                StampAtlasTile(pixels, size, size, CachedCrackAtlas, CrackAtlasW, CrackAtlasH,
                    2, 0.58f, 0.37f, 0.22f, 1.15f, 0.28f, false, cA);
                if (cockpit01 > 0.55f)
                {
                    StampAtlasTile(pixels, size, size, CachedCrackAtlas, CrackAtlasW, CrackAtlasH,
                        0, 0.36f, 0.40f, 0.17f, 1.15f, -0.60f, true, cA * 0.88f);
                }
            }

            if (CachedBloodAtlas != null && blood01 > 0.08f)
            {
                float bA = Mathf.Lerp(0.70f, 0.95f, blood01);
                // Blood spray across visor & forehead brow
                StampAtlasTile(pixels, size, size, CachedBloodAtlas, BloodAtlasW, BloodAtlasH,
                    1, 0.54f, 0.42f, 0.115f, 1.10f, 0.12f, false, bA);
                StampAtlasTile(pixels, size, size, CachedBloodAtlas, BloodAtlasW, BloodAtlasH,
                    2, 0.42f, 0.30f, 0.105f, 1.00f, -0.05f, false, bA * 0.90f);
                // Helmet crown/temple streak
                StampAtlasTile(pixels, size, size, CachedBloodAtlas, BloodAtlasW, BloodAtlasH,
                    3, 0.62f, 0.72f, 0.125f, 1.15f, 0.45f, true, bA * 0.88f);
            }
        }

        private static void StampAtlasTile(
            Color32[] dst, int dstW, int dstH,
            Color32[] atlas, int atlasW, int atlasH,
            int tileIdx, float cxNorm, float cyNorm, float radiusNorm, float uAspect,
            float angleRad, bool flipX, float alphaMul)
        {
            if (dst == null || atlas == null || atlasW < 4 || atlasH < 4) return;

            int tileW = atlasW >> 1;
            int tileH = atlasH >> 1;
            int tx = tileIdx & 1;
            int ty = (tileIdx >> 1) & 1;
            int tileX0 = tx * tileW;
            int tileY0 = ty * tileH;

            float basePx = radiusNorm * Mathf.Min(dstW, dstH);
            float halfW = basePx * Mathf.Max(0.25f, uAspect);
            float halfH = basePx;
            if (halfW < 2f || halfH < 2f) return;

            float cx = cxNorm * dstW;
            float cy = cyNorm * dstH;

            float cosA = Mathf.Cos(angleRad);
            float sinA = Mathf.Sin(angleRad);
            float boundX = Mathf.Abs(halfW * cosA) + Mathf.Abs(halfH * sinA);
            float boundY = Mathf.Abs(halfW * sinA) + Mathf.Abs(halfH * cosA);

            int xMin = Math.Max(0, Mathf.FloorToInt(cx - boundX));
            int xMax = Math.Min(dstW - 1, Mathf.CeilToInt(cx + boundX));
            int yMin = Math.Max(0, Mathf.FloorToInt(cy - boundY));
            int yMax = Math.Min(dstH - 1, Mathf.CeilToInt(cy + boundY));
            if (xMax < xMin || yMax < yMin) return;

            float invW = 1f / halfW;
            float invH = 1f / halfH;
            float flip = flipX ? -1f : 1f;
            float duStep = flip * 0.5f * invW * cosA;
            float dvStep = -0.5f * invW * sinA;
            float maxUIdx = tileW - 1;
            float maxVIdx = tileH - 1;
            int alphaScale256 = Mathf.Clamp(Mathf.RoundToInt(alphaMul * 256f), 0, 256);

            for (int y = yMin; y <= yMax; y++)
            {
                int rowOff = y * dstW;
                float ry = (y - cy) * invH;
                float rx0 = (xMin - cx) * invW;
                float nu = 0.5f + flip * 0.5f * (rx0 * cosA + ry * sinA);
                float nv = 0.5f + 0.5f * (-rx0 * sinA + ry * cosA);

                for (int x = xMin; x <= xMax; x++, nu += duStep, nv += dvStep)
                {
                    if (nu <= 0f || nu >= 1f || nv <= 0f || nv >= 1f) continue;

                    float sx = nu * maxUIdx;
                    float sy = nv * maxVIdx;
                    int ix = (int)sx;
                    if (ix >= tileW - 1) ix = tileW - 2;
                    int iy = (int)sy;
                    if (iy >= tileH - 1) iy = tileH - 2;

                    int srcRow0 = (tileY0 + iy) * atlasW + (tileX0 + ix);
                    int srcRow1 = srcRow0 + atlasW;
                    Color32 c00 = atlas[srcRow0];
                    Color32 c10 = atlas[srcRow0 + 1];
                    Color32 c01 = atlas[srcRow1];
                    Color32 c11 = atlas[srcRow1 + 1];
                    if ((c00.a | c10.a | c01.a | c11.a) == 0) continue;

                    int wx = (int)((sx - ix) * 256f);
                    int wy = (int)((sy - iy) * 256f);
                    int iwx = 256 - wx;
                    int iwy = 256 - wy;
                    int w00 = iwx * iwy;
                    int w10 = wx * iwy;
                    int w01 = iwx * wy;
                    int w11 = wx * wy;

                    int saRaw = (c00.a * w00 + c10.a * w10 + c01.a * w01 + c11.a * w11) >> 16;
                    int sa = (saRaw * alphaScale256) >> 8;
                    if (sa <= 1) continue;

                    int sr = (c00.r * w00 + c10.r * w10 + c01.r * w01 + c11.r * w11) >> 16;
                    int sg = (c00.g * w00 + c10.g * w10 + c01.g * w01 + c11.g * w11) >> 16;
                    int sb = (c00.b * w00 + c10.b * w10 + c01.b * w01 + c11.b * w11) >> 16;

                    int dIdx = rowOff + x;
                    Color32 dstPx = dst[dIdx];
                    if (dstPx.a == 0)
                    {
                        dst[dIdx] = new Color32((byte)sr, (byte)sg, (byte)sb, (byte)sa);
                    }
                    else
                    {
                        int invSa = 255 - sa;
                        int outA = sa + ((dstPx.a * invSa + 127) / 255);
                        if (outA <= 0) continue;
                        int wSrc = sa * 255;
                        int wDst = dstPx.a * invSa;
                        int denom = wSrc + wDst;
                        byte outR = (byte)((sr * wSrc + dstPx.r * wDst + (denom >> 1)) / denom);
                        byte outG = (byte)((sg * wSrc + dstPx.g * wDst + (denom >> 1)) / denom);
                        byte outB = (byte)((sb * wSrc + dstPx.b * wDst + (denom >> 1)) / denom);
                        dst[dIdx] = new Color32(outR, outG, outB, (byte)(outA > 255 ? 255 : outA));
                    }
                }
            }
        }

        private static void EnsureMfdCrackCaches(int w, int h)
        {
            if (CachedMfdCracksStage1 != null && CachedMfdCracksStage1.Length == w * h) return;

            float mfdAspect = h / (float)Math.Max(1, w);
            CachedMfdCracksStage1 = new Color32[w * h];
            var list1 = new List<ImpactSpec>(1)
            {
                new ImpactSpec { u = 0.28f, v = 0.62f, radius = 0.28f, severity = 0.78f, seed = 4011, tileMode = 3 }
            };
            RenderCrackTexture(CachedMfdCracksStage1, w, h, list1, 0.78f, mfdAspect);

            CachedMfdCracksStage2 = new Color32[w * h];
            var list2 = new List<ImpactSpec>(2)
            {
                new ImpactSpec { u = 0.28f, v = 0.62f, radius = 0.28f, severity = 0.78f, seed = 4011, tileMode = 3 },
                new ImpactSpec { u = 0.74f, v = 0.42f, radius = 0.30f, severity = 0.88f, seed = 7193, tileMode = 4 }
            };
            RenderCrackTexture(CachedMfdCracksStage2, w, h, list2, 0.88f, mfdAspect);
        }

        /// <summary>
        /// Ultra-fast integer-only CRT raster static, rolling sync tear, blackout, and pre-baked MFD glass cracks.
        /// Zero per-pixel trig or spiderweb rebuilds at runtime.
        /// </summary>
        public static void RenderMfdDamageFrame(Color32[] pixels, int w, int h, float avionicsDmg, float brownout, float time, bool isHitFlash)
        {
            Array.Clear(pixels, 0, pixels.Length);
            if (avionicsDmg <= 0.05f && brownout <= 0.05f) return;

            bool isDead = avionicsDmg >= 0.76f || (brownout > 0.72f && Mathf.Sin(time * 47f) > 0.1f);
            float baseBlackout = isDead
                ? Mathf.Lerp(0.88f, 0.97f, Mathf.Clamp01((avionicsDmg - 0.55f) * 2.2f))
                : Mathf.Clamp01((avionicsDmg - 0.10f) * 0.85f + brownout * 0.55f) * 0.68f;
            byte baseA = (byte)Mathf.Clamp((int)(baseBlackout * 245f), 0, 245);
            byte dimA = (byte)((baseA * 208) >> 8);

            uint rng = (uint)(((int)(time * 20f) + 1) * 747796405) ^ 2891336453u;
            int tear1 = ((int)(time * 1.45f * h)) % h;
            int tear2 = ((int)((time * 2.70f + 0.42f) * h)) % h;
            int tearHalf = 3 + (int)(avionicsDmg * 6f);
            int noiseThresh = (int)((1f - avionicsDmg * 0.52f) * 255f);

            for (int y = 0; y < h; y++)
            {
                int row = y * w;
                byte rowBaseA = (y & 1) == 0 ? baseA : dimA;
                int d1 = y - tear1; if (d1 < 0) d1 = -d1;
                int d2 = y - tear2; if (d2 < 0) d2 = -d2;
                bool inTear = (d1 <= tearHalf) || (avionicsDmg > 0.35f && d2 <= (tearHalf >> 1));

                if (isDead && !isHitFlash)
                {
                    Color32 darkPx = new Color32(6, 9, 7, rowBaseA);
                    for (int x = 0; x < w; x++) pixels[row + x] = darkPx;
                    if (inTear)
                    {
                        for (int x = 0; x < w; x++)
                        {
                            rng ^= rng << 13; rng ^= rng >> 17; rng ^= rng << 5;
                            if ((rng & 255) > 236) pixels[row + x] = new Color32(45, 62, 46, 240);
                        }
                    }
                    continue;
                }

                if (inTear)
                {
                    for (int x = 0; x < w; x++)
                    {
                        rng ^= rng << 13; rng ^= rng >> 17; rng ^= rng << 5;
                        uint n = rng & 255;
                        if (n > 140)
                        {
                            byte nG = (byte)(140 + (n >> 1));
                            pixels[row + x] = new Color32((byte)(nG - 40), nG, 85, 205);
                        }
                        else
                        {
                            pixels[row + x] = new Color32(10, 14, 10, (byte)(rowBaseA > 195 ? rowBaseA : (byte)195));
                        }
                    }
                }
                else
                {
                    Color32 normPx = new Color32(6, 9, 7, rowBaseA);
                    for (int x = 0; x < w; x++)
                    {
                        rng ^= rng << 13; rng ^= rng >> 17; rng ^= rng << 5;
                        uint n = rng & 255;
                        if ((int)n > noiseThresh)
                        {
                            byte snow = (byte)(95 + (n >> 1));
                            pixels[row + x] = new Color32((byte)((snow * 166) >> 8), snow, (byte)((snow * 174) >> 8), (byte)(rowBaseA > 170 ? rowBaseA : (byte)170));
                        }
                        else
                        {
                            pixels[row + x] = normPx;
                        }
                    }
                }
            }

            if (avionicsDmg > 0.16f)
            {
                EnsureMfdCrackCaches(w, h);
                Color32[] crackBuf = avionicsDmg > 0.42f ? CachedMfdCracksStage2 : CachedMfdCracksStage1;
                if (crackBuf != null)
                {
                    int len = pixels.Length;
                    for (int i = 0; i < len; i++)
                    {
                        Color32 src = crackBuf[i];
                        if (src.a > pixels[i].a) pixels[i] = src;
                    }
                }
            }
        }

        // ---- Procedural Audio Clips (Generated once, zero disk assets needed) ----

        public static AudioClip GetOrCreateGlassShatterClip()
        {
            if (CachedGlassShatterClip != null) return CachedGlassShatterClip;
            const int sampleRate = 22050;
            int samples = (int)(sampleRate * 0.55f);
            float[] data = new float[samples];
            var rng = new System.Random(196904);

            float prev = 0f;
            for (int i = 0; i < samples; i++)
            {
                float t = i / (float)sampleRate;
                float env = Mathf.Exp(-t * 14f);
                float crispNoise = (float)(rng.NextDouble() * 2.0 - 1.0);
                // High-pass differentiate for crisp brittle glass snap
                float hp = crispNoise - prev * 0.85f;
                prev = crispNoise;

                float crystal = Mathf.Sin(t * 2f * Mathf.PI * 3450f) * 0.30f + Mathf.Sin(t * 2f * Mathf.PI * 5280f) * 0.22f;
                float thud = Mathf.Sin(t * 2f * Mathf.PI * 125f) * Mathf.Exp(-t * 28f) * 0.55f;
                float secondaryCrunch = (t > 0.08f && t < 0.26f) ? ((float)rng.NextDouble() * 2f - 1f) * Mathf.Exp(-(t - 0.08f) * 20f) * 0.45f : 0f;

                data[i] = Mathf.Clamp((hp * 0.75f + crystal) * env + thud + secondaryCrunch, -0.95f, 0.95f);
            }

            AudioClip clip = AudioClip.Create("F4E_GlassShatter", samples, 1, sampleRate, false);
            clip.SetData(data, 0);
            CachedGlassShatterClip = clip;
            return clip;
        }

        public static AudioClip GetOrCreateAvionicsZapClip()
        {
            if (CachedAvionicsZapClip != null) return CachedAvionicsZapClip;
            const int sampleRate = 22050;
            int samples = (int)(sampleRate * 0.35f);
            float[] data = new float[samples];
            var rng = new System.Random(42079);

            for (int i = 0; i < samples; i++)
            {
                float t = i / (float)sampleRate;
                float env = Mathf.Exp(-t * 16f);
                float buzz = (Mathf.Sin(t * 2f * Mathf.PI * 180f) + 0.5f * Mathf.Sin(t * 2f * Mathf.PI * 360f)) * 0.35f;
                float arc = ((float)rng.NextDouble() > 0.78) ? ((float)rng.NextDouble() * 2f - 1f) * 0.85f : 0f;
                data[i] = Mathf.Clamp((buzz + arc) * env, -0.9f, 0.9f);
            }

            AudioClip clip = AudioClip.Create("F4E_AvionicsShort", samples, 1, sampleRate, false);
            clip.SetData(data, 0);
            CachedAvionicsZapClip = clip;
            return clip;
        }

        public static AudioClip GetOrCreateBlastShockwaveClip()
        {
            if (CachedBlastShockwaveClip != null) return CachedBlastShockwaveClip;
            const int sampleRate = 22050;
            int samples = (int)(sampleRate * 1.15f);
            float[] data = new float[samples];
            var rng = new System.Random(197311);

            float phase = 0f;
            float lp = 0f;
            for (int i = 0; i < samples; i++)
            {
                float t = i / (float)sampleRate;
                // Sub-bass pressure punch sweeping down from 125 Hz -> 28 Hz
                float freq = 28f + 97f * Mathf.Exp(-t * 14f);
                phase += 2f * Mathf.PI * freq / sampleRate;
                float boom = Mathf.Sin(phase) * Mathf.Exp(-t * 5.2f) * 0.92f;

                // Crisp initial blast snap (<25 ms) + filtered airframe shock reverberation
                float rawNoise = (float)(rng.NextDouble() * 2.0 - 1.0);
                lp = lp * 0.86f + rawNoise * 0.14f;
                float transient = t < 0.035f ? rawNoise * Mathf.Exp(-t * 95f) * 0.70f : 0f;
                float rumble = lp * Mathf.Exp(-t * 4.2f) * 0.65f;

                float envOut = Mathf.Clamp01(1f - Mathf.Max(0f, t - 0.95f) / 0.20f);
                float sample = Mathf.Clamp((boom + transient + rumble) * envOut, -0.98f, 0.98f);
                data[i] = sample;
            }

            AudioClip clip = AudioClip.Create("F4E_BlastShockwave", samples, 1, sampleRate, false);
            clip.SetData(data, 0);
            CachedBlastShockwaveClip = clip;
            return clip;
        }

        public static AudioClip GetOrCreateEarRingingClip()
        {
            if (CachedEarRingingClip != null) return CachedEarRingingClip;
            const int sampleRate = 22050;
            const float duration = 4.60f;
            int samples = (int)(sampleRate * duration);
            float[] data = new float[samples];

            for (int i = 0; i < samples; i++)
            {
                float t = i / (float)sampleRate;
                float u = i / (float)(samples - 1);
                // Smooth soft attack + longer single exponential decay down to silence (no loop click)
                float attack = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(t / 0.055f));
                float decay = Mathf.Exp(-t * 0.68f) * Mathf.Clamp01((1f - u) / 0.12f);
                float env = attack * decay;

                float ring1 = Mathf.Sin(t * 2f * Mathf.PI * 3880f) * 0.68f;
                float ring2 = Mathf.Sin(t * 2f * Mathf.PI * 4116f) * 0.22f;
                float overtone = Mathf.Sin(t * 2f * Mathf.PI * 6920f) * 0.08f;
                data[i] = Mathf.Clamp((ring1 + ring2 + overtone) * env * 0.50f, -0.80f, 0.80f);
            }

            AudioClip clip = AudioClip.Create("F4E_EarRinging", samples, 1, sampleRate, false);
            clip.SetData(data, 0);
            CachedEarRingingClip = clip;
            return clip;
        }

        public static AudioClip GetOrCreateCharmClinkClip()
        {
            if (CachedCharmClinkClip != null) return CachedCharmClinkClip;

            const int sampleRate = 22050;
            const float dur = 0.085f;
            int samples = (int)(sampleRate * dur);
            float[] data = new float[samples];
            var rng = new System.Random(197244);

            for (int i = 0; i < samples; i++)
            {
                float t = i / (float)sampleRate;
                float click = Mathf.Exp(-t * 360f) * ((float)rng.NextDouble() * 2f - 1f) * 0.28f;
                // Stainless steel dog tag + brass locket high metallic partials (fast, delicate, non-harsh)
                float m1 = Mathf.Sin(2f * Mathf.PI * 3420f * t) * Mathf.Exp(-t * 58f) * 0.44f;
                float m2 = Mathf.Sin(2f * Mathf.PI * 5180f * t) * Mathf.Exp(-t * 76f) * 0.34f;
                float m3 = Mathf.Sin(2f * Mathf.PI * 7640f * t) * Mathf.Exp(-t * 115f) * 0.22f;
                float attack = Mathf.Clamp01(t / 0.0012f);
                data[i] = Mathf.Clamp((click + m1 + m2 + m3) * attack * 0.65f, -0.85f, 0.85f);
            }

            AudioClip clip = AudioClip.Create("F4E_CharmClink", samples, 1, sampleRate, false);
            clip.SetData(data, 0);
            CachedCharmClinkClip = clip;
            return clip;
        }

        public static Texture2D GetOrCreateConcussionVignetteTex()
        {
            if (CachedConcussionVignetteTex != null) return CachedConcussionVignetteTex;
            const int size = 128;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false, false)
            {
                name = "F4E_ConcussionVignetteTex",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            Color32[] px = new Color32[size * size];
            for (int y = 0; y < size; y++)
            {
                float ny = (y + 0.5f) / size;
                float dy = (ny - 0.48f) / 0.50f;
                int row = y * size;
                for (int x = 0; x < size; x++)
                {
                    float nx = (x + 0.5f) / size;
                    float dx = (nx - 0.50f) / 0.55f;
                    float r = Mathf.Sqrt(dx * dx + dy * dy);
                    float m = Mathf.Clamp01((r - 0.48f) / 0.58f);
                    m = m * m * (3f - 2f * m);
                    byte a = (byte)Mathf.RoundToInt(m * 255f);
                    px[row + x] = new Color32(255, 255, 255, a);
                }
            }
            tex.SetPixels32(px);
            tex.Apply(false, true);
            CachedConcussionVignetteTex = tex;
            return tex;
        }

        /// <summary>
        /// Renders peripheral HGU-55 helmet visor polycarbonate fractures &amp; arterial blood spray
        /// around screen edges/brow while keeping the center HUD aiming cone optical-clear.
        /// </summary>
        public static void RenderFirstPersonVisorTexture(Color32[] pixels, int size, int variantSeed, float cockpit01, float blood01)
        {
            Array.Clear(pixels, 0, pixels.Length);
            EnsureAtlasLoaded("f4e_dmg_cracks_atlas.png", ref CachedCrackAtlas, ref CrackAtlasW, ref CrackAtlasH, ref CrackAtlasTriedLoad);
            EnsureAtlasLoaded("f4e_dmg_blood_atlas.png", ref CachedBloodAtlas, ref BloodAtlasW, ref BloodAtlasH, ref BloodAtlasTriedLoad);

            float R(int salt, float lo, float hi)
            {
                uint h = HashUint((uint)(variantSeed ^ (salt * 747796405)));
                return Mathf.Lerp(lo, hi, (h & 0xFFFF) / 65535f);
            }
            int RI(int salt, int max) => (int)(HashUint((uint)(variantSeed ^ (salt * 1597334677))) % (uint)Math.Max(1, max));

            Color32[] scratch = CachedVisorScratch;
            if (scratch == null || scratch.Length != size * size)
            {
                scratch = new Color32[size * size];
                CachedVisorScratch = scratch;
            }
            else
            {
                Array.Clear(scratch, 0, scratch.Length);
            }

            // 1. Peripheral polycarbonate spiderweb fractures (placed along outer visor corners/brow, keeping center clean)
            if (CachedCrackAtlas != null && cockpit01 > 0.18f)
            {
                float cA = Mathf.Lerp(0.62f, 0.96f, cockpit01);
                bool leftSideFirst = RI(10, 2) == 0;
                float u1 = leftSideFirst ? R(11, 0.08f, 0.21f) : R(11, 0.79f, 0.92f);
                float v1 = R(12, 0.62f, 0.88f);
                StampAtlasTile(scratch, size, size, CachedCrackAtlas, CrackAtlasW, CrackAtlasH,
                    RI(13, 4), u1, v1, R(14, 0.24f, 0.34f), 0.85f, R(15, -1.6f, 1.6f), RI(16, 2) == 0, cA);

                if (cockpit01 > 0.42f)
                {
                    float u2 = !leftSideFirst ? R(21, 0.09f, 0.22f) : R(21, 0.78f, 0.91f);
                    float v2 = R(22, 0.16f, 0.44f);
                    StampAtlasTile(scratch, size, size, CachedCrackAtlas, CrackAtlasW, CrackAtlasH,
                        RI(23, 4), u2, v2, R(24, 0.20f, 0.30f), 0.85f, R(25, -2.0f, 2.0f), RI(26, 2) == 0, cA * 0.90f);
                }

                if (cockpit01 > 0.72f)
                {
                    float u3 = R(31, 0.26f, 0.74f);
                    float v3 = R(32, 0.80f, 0.94f);
                    StampAtlasTile(scratch, size, size, CachedCrackAtlas, CrackAtlasW, CrackAtlasH,
                        RI(33, 4), u3, v3, R(34, 0.18f, 0.26f), 0.90f, R(35, -1.2f, 1.2f), RI(36, 2) == 0, cA * 0.85f);
                }
            }

            // Mask cracks smoothly out of the center combat/HUD window & brighten with cool polycarbonate rim tint
            for (int y = 0; y < size; y++)
            {
                float ny = (y + 0.5f) / size;
                float dy = (ny - 0.46f) / 0.48f;
                int row = y * size;
                for (int x = 0; x < size; x++)
                {
                    Color32 sc = scratch[row + x];
                    if (sc.a == 0) continue;

                    float nx = (x + 0.5f) / size;
                    float dx = (nx - 0.50f) / 0.54f;
                    float eDist = Mathf.Sqrt(dx * dx + dy * dy);
                    float mask = Mathf.Clamp01((eDist - 0.54f) / 0.26f);
                    mask = mask * mask * (3f - 2f * mask);
                    int a = Mathf.RoundToInt(sc.a * mask);
                    if (a > 2)
                    {
                        byte r = (byte)Math.Min(255, sc.r + 18);
                        byte g = (byte)Math.Min(255, sc.g + 24);
                        byte b = (byte)Math.Min(255, sc.b + 34);
                        pixels[row + x] = new Color32(r, g, b, (byte)a);
                    }
                }
            }

            // 2. Peripheral arterial blood spray & droplets along visor rim/temple/brow
            if (CachedBloodAtlas != null && blood01 > 0.08f)
            {
                Array.Clear(scratch, 0, scratch.Length);
                float bA = Mathf.Lerp(0.55f, 0.92f, blood01);
                bool leftBlood = RI(40, 2) == 0;
                StampAtlasTile(scratch, size, size, CachedBloodAtlas, BloodAtlasW, BloodAtlasH,
                    RI(41, 4), leftBlood ? R(42, 0.08f, 0.24f) : R(42, 0.76f, 0.92f), R(43, 0.52f, 0.86f),
                    R(44, 0.115f, 0.175f), 0.80f, R(45, -1.2f, 1.2f), RI(46, 2) == 0, bA);

                if (blood01 > 0.34f)
                {
                    StampAtlasTile(scratch, size, size, CachedBloodAtlas, BloodAtlasW, BloodAtlasH,
                        RI(51, 4), !leftBlood ? R(52, 0.10f, 0.26f) : R(52, 0.74f, 0.90f), R(53, 0.22f, 0.62f),
                        R(54, 0.105f, 0.160f), 0.80f, R(55, -1.6f, 1.6f), RI(56, 2) == 0, bA * 0.92f);
                }

                if (blood01 > 0.65f)
                {
                    StampAtlasTile(scratch, size, size, CachedBloodAtlas, BloodAtlasW, BloodAtlasH,
                        RI(61, 4), R(62, 0.24f, 0.76f), R(63, 0.82f, 0.95f),
                        R(64, 0.095f, 0.145f), 0.95f, R(65, -0.5f, 0.5f), RI(66, 2) == 0, bA * 0.88f);
                }

                for (int y = 0; y < size; y++)
                {
                    float ny = (y + 0.5f) / size;
                    float dy = (ny - 0.46f) / 0.48f;
                    int row = y * size;
                    for (int x = 0; x < size; x++)
                    {
                        Color32 sb = scratch[row + x];
                        if (sb.a == 0) continue;

                        float nx = (x + 0.5f) / size;
                        float dx = (nx - 0.50f) / 0.54f;
                        float eDist = Mathf.Sqrt(dx * dx + dy * dy);
                        float mask = Mathf.Clamp01((eDist - 0.50f) / 0.26f);
                        mask = mask * mask * (3f - 2f * mask);
                        int a = Mathf.RoundToInt(sb.a * mask);
                        if (a <= 2) continue;

                        Color32 dst = pixels[row + x];
                        float sa = a / 255f;
                        float da = dst.a / 255f;
                        float outA = sa + da * (1f - sa);
                        if (outA > 0.001f)
                        {
                            pixels[row + x] = new Color32(
                                (byte)Mathf.Clamp(Mathf.RoundToInt((sb.r * sa + dst.r * da * (1f - sa)) / outA), 0, 255),
                                (byte)Mathf.Clamp(Mathf.RoundToInt((sb.g * sa + dst.g * da * (1f - sa)) / outA), 0, 255),
                                (byte)Mathf.Clamp(Mathf.RoundToInt((sb.b * sa + dst.b * da * (1f - sa)) / outA), 0, 255),
                                (byte)Mathf.Clamp(Mathf.RoundToInt(outA * 255f), 0, 255));
                        }
                    }
                }
            }

            // 3. Subtle smoked HGU-55 polycarbonate upper brow/corner rim framing
            for (int y = 0; y < size; y++)
            {
                float ny = (y + 0.5f) / size;
                float dy = (ny - 0.46f) / 0.48f;
                int row = y * size;
                for (int x = 0; x < size; x++)
                {
                    float nx = (x + 0.5f) / size;
                    float dx = (nx - 0.50f) / 0.54f;
                    float eDist = Mathf.Sqrt(dx * dx + dy * dy);
                    float brow = Mathf.Clamp01((ny - 0.84f) / 0.16f) * 0.55f;
                    float rim = Mathf.Max(brow, Mathf.Clamp01((eDist - 0.88f) / 0.36f) * 0.48f);
                    if (rim <= 0.01f) continue;

                    Color32 dst = pixels[row + x];
                    int rimA = Mathf.RoundToInt(rim * 72f);
                    if (rimA > dst.a)
                    {
                        float da = dst.a / 255f;
                        float sa = rimA / 255f;
                        float outA = da + sa * (1f - da);
                        pixels[row + x] = new Color32(
                            (byte)Mathf.RoundToInt((dst.r * da + 10f * sa * (1f - da)) / outA),
                            (byte)Mathf.RoundToInt((dst.g * da + 14f * sa * (1f - da)) / outA),
                            (byte)Mathf.RoundToInt((dst.b * da + 18f * sa * (1f - da)) / outA),
                            (byte)Mathf.Clamp(Mathf.RoundToInt(outA * 255f), 0, 255));
                    }
                }
            }
        }
    }

    /// <summary>
    /// Tracks F-4E cockpit glass, HUD combiner, nose radar, and pilot battle damage.
    /// Drives progressive glass spiderweb fractures, blown-out impact holes, interior arterial blood
    /// splatters, electrical spark shorts, and multi-stage failure of the HUD, MFD, AESA radar,
    /// AN/ALR-46 RWR scope, and cockpit instrumentation.
    /// </summary>
    public sealed class F4CockpitDamageController : MonoBehaviour
    {
        public Aircraft aircraft;
        public UnitPart partCockpit;
        public UnitPart partNose;
        public UnitPart partVulcanChin;
        public F4CockpitGaugesController gaugeCtrl;
        public F4CockpitRWRController rwrCtrl;

        // Public health telemetry read by F4PhantomFlightBehaviour & Harmony patches
        public float CockpitDamage01 { get; private set; }
        public float AvionicsDamage01 { get; private set; }
        public float BloodSeverity01 { get; private set; }
        public float HitBrownout01 { get; private set; }
        public bool HasCockpitBlood => Plugin.IsAdvancedDamageEnabled && BloodSeverity01 > 0.025f;
        public bool IsRadarOffline => Plugin.IsAdvancedDamageEnabled && AvionicsDamage01 >= 0.74f;
        public float RadarRangeMultiplier => (!Plugin.IsAdvancedDamageEnabled || AvionicsDamage01 < 0.12f) ? 1f : Mathf.Clamp01(1.1f - AvionicsDamage01 * 1.15f);
        public int PreviewMode => previewMode;
        public float? ForcedAirframeDamageHp { get; private set; }
        public float LastForcedChangeTime { get; private set; } = -10f;
        public Quaternion MirrorTiltLeft { get; private set; } = Quaternion.identity;
        public Quaternion MirrorTiltCenter { get; private set; } = Quaternion.identity;
        public Quaternion MirrorTiltRight { get; private set; } = Quaternion.identity;

        private sealed class PaneVisual
        {
            public F4CockpitDamageAssets.CanopyPaneKind kind;
            public MeshRenderer hostGlassRenderer;
            public MeshFilter hostGlassFilter;
            public MeshRenderer crackRenderer;
            public MeshRenderer bloodRenderer;
            public Texture2D crackTex;
            public Texture2D bloodTex;
            public Material crackMat;
            public Material bloodMat;
            public Color32[] crackPixels;
            public Color32[] bloodPixels;
            public readonly List<F4CockpitDamageAssets.ImpactSpec> crackImpacts = new List<F4CockpitDamageAssets.ImpactSpec>();
            public readonly List<F4CockpitDamageAssets.ImpactSpec> bloodSplatters = new List<F4CockpitDamageAssets.ImpactSpec>();
            public float lastAppliedCrack;
            public float lastAppliedBlood;
            public string name;
            public bool crackDirty;
            public bool bloodDirty;
            public bool crackBuilt;
            public bool bloodBuilt;
        }

        // Lazy GPU texture helpers (nothing is allocated/uploaded until damage actually needs it)
        private static Texture2D CreateOverlayTex(string name, int w, int h, bool mips)
        {
            return new Texture2D(w, h, TextureFormat.RGBA32, mips)
            {
                name = name,
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
                anisoLevel = mips ? 4 : 1
            };
        }

        private static void BindOverlayTex(Material m, Texture2D t)
        {
            if (m == null || t == null) return;
            m.mainTexture = t;
            if (m.HasProperty("_BaseMap")) m.SetTexture("_BaseMap", t);
            if (m.HasProperty("_MainTex")) m.SetTexture("_MainTex", t);
        }

        private bool panelBloodDirty;
        private bool panelBloodBuilt;
        private bool rwrCrackDirty;
        private bool rwrCrackBuilt;

        private readonly List<PaneVisual> panes = new List<PaneVisual>();

        // 3D Cockpit Blood Decals + MFD Crack/Static Overlay + RWR Glass Cracks
        private MeshRenderer mfdDmgOverlayRenderer;
        private Texture2D mfdDmgTex;
        private Material mfdDmgMat;
        private Color32[] mfdPixels;
        private float lastMfdRenderTime;

        private MeshRenderer cockpitBloodDecalRenderer;
        private Texture2D cockpitBloodDecalTex;
        private Material cockpitBloodDecalMat;
        private Color32[] cockpitBloodPixels;
        private readonly List<F4CockpitDamageAssets.ImpactSpec> panelBloodSplatters = new List<F4CockpitDamageAssets.ImpactSpec>();

        // Reflection accessors for non-public fields in Assembly-CSharp.dll
        private static readonly FieldInfo RadarAircraftField = typeof(Radar).GetField("aircraft", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        private static readonly FieldInfo RadarJamField = typeof(Radar).GetField("jamAccumulation", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        private static readonly FieldInfo AircraftDefaultRadarField = typeof(Aircraft).GetField("defaultRadar", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        private static readonly FieldInfo FlightHudCompassField = typeof(FlightHud).GetField("compass", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        private static readonly FieldInfo FlightHudPitchCompassField = typeof(FlightHud).GetField("pitchCompassCenter", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        private static readonly FieldInfo CombatHudBoresightField = typeof(CombatHUD).GetField("BoresightUI", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        private static readonly FieldInfo CombatHudMissileField = typeof(CombatHUD).GetField("MissileUI", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        private static readonly FieldInfo CombatHudBombingField = typeof(CombatHUD).GetField("BombingUI", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        private static readonly FieldInfo CombatHudTargetArrowField = typeof(CombatHUD).GetField("targetArrow", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        private static readonly FieldInfo PilotHitPointsField = typeof(Pilot).GetField("hitPoints", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        private static readonly FieldInfo CamPanField = typeof(CameraCockpitState).GetField("panView", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        private static readonly FieldInfo CamTiltField = typeof(CameraCockpitState).GetField("tiltView", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        private static readonly FieldInfo CamFovAdjField = typeof(CameraCockpitState).GetField("FOVAdjustment", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        private static readonly FieldInfo CamRelVelField = typeof(CameraCockpitState).GetField("camRelativeVel", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

        private static float GetPilotHitPoints(Pilot p)
        {
            if (p == null || PilotHitPointsField == null) return 100f;
            try { return Convert.ToSingle(PilotHitPointsField.GetValue(p)); } catch { return 100f; }
        }

        internal static Aircraft GetRadarAircraft(Radar r)
        {
            if (r == null || RadarAircraftField == null) return null;
            return RadarAircraftField.GetValue(r) as Aircraft;
        }

        private static GameObject ExtractGameObject(object obj)
        {
            if (obj == null) return null;
            if (obj is GameObject go) return go;
            if (obj is Component comp) return comp.gameObject;
            return null;
        }

        private MeshRenderer rwrCrackRenderer;
        private Texture2D rwrCrackTex;
        private Material rwrCrackMat;
        private Color32[] rwrCrackPixels;

        private Light sparkPointLight;
        private float sparkFlashTimer;
        private float nextRandomArcTime;
        private float nextHitSparkAllowedTime = -10f;

        // Baseline tracking
        private float prevCockpitHp = 100f;
        private float prevNoseHp = 100f;
        private float prevChinHp = 100f;
        private float prevPilotHp = 100f;
        private float brownoutTimer;
        private int hitSerial = 1;
        private bool initialized;

        // Cached references to shared Unity HUD objects for safe restoration
        private readonly Dictionary<GameObject, (CanvasGroup cg, bool added)> hudGroups = new Dictionary<GameObject, (CanvasGroup, bool)>();
        private Transform cachedHudCenter;
        private Vector3 cachedHudCenterOrigPos;
        private bool hasHudOrigPos;
        private bool hudOverridesActive;

        private bool visualsHiddenForJettison;
        private int previewMode = 0;
        private bool savedRadarWasActive = true;
        private bool hasSavedRadarState = false;
        private bool wasRadarForcedOffline = false;
        private bool normalModeCleared = false;
        private bool rwrCrackStamped = false;
        private F4PhantomFlightBehaviour cachedFlightBehaviour;
        private F4CockpitMirrorController cachedMirrorCtrl;
        private Radar cachedRadar;
        private float nextRadarUpdateTime = 0f;

        // Articulated Mirror Swivel Damage & Mirror Glass Overlays
        private Transform mirrorMountLeft;
        private Transform mirrorMountCenter;
        private Transform mirrorMountRight;
        private MeshRenderer mirrorDmgLeftMr;
        private MeshRenderer mirrorDmgCenterMr;
        private MeshRenderer mirrorDmgRightMr;
        private Material mirrorDmgMat;
        private Texture2D mirrorDmgTex;
        private Color32[] mirrorDmgPixels;
        private bool mirrorDmgDirty;
        private bool mirrorDmgBuilt;
        private float lastMirrorDmgLevel;
        private Quaternion curMirrorTiltL = Quaternion.identity;
        private Quaternion curMirrorTiltC = Quaternion.identity;
        private Quaternion curMirrorTiltR = Quaternion.identity;
        private Vector3 mirrorTargetEulerL;
        private Vector3 mirrorTargetEulerC;
        private Vector3 mirrorTargetEulerR;
        private float mirrorThreshL = 0.26f;
        private float mirrorThreshR = 0.38f;
        private float mirrorThreshC = 0.58f;
        private float mirrorKnockImpulse;
        private int damageVariantSeed;
        private bool mirrorStowInitialized = false;
        private float mirrorStowProgressL = 0f;
        private float mirrorStowProgressC = 0f;
        private float mirrorStowProgressR = 0f;
        private float mirrorStowDelayL = 0f;
        private float mirrorStowDelayC = 0f;
        private float mirrorStowDelayR = 0f;
        private bool lastMirrorsEnabledFlag = true;
        private static readonly Vector3 MirrorHingeAxisL = new Vector3(0.0609f, 0.0565f, 0.0226f).normalized;
        private static readonly Vector3 MirrorHingeAxisC = Vector3.right;
        private static readonly Vector3 MirrorHingeAxisR = new Vector3(0.0606f, -0.0562f, -0.0237f).normalized;
        private const float MirrorStowFlipDeg = -88f; // Flips cleanly down/flat under canopy arch bows with zero clipping

        // 3D Broken Dial Cover Glass Overlays + Dangling Torn Wires + Glare-Deck Debris
        private MeshRenderer gaugeCracksMr;
        private Material gaugeCracksMat;
        private Texture2D gaugeCracksTex;
        private Color32[] gaugeCracksPixels;
        private bool gaugeCracksDirty;
        private bool gaugeCracksBuilt;
        private float lastGaugeCrackLevel;

        private Transform wireLeftPivot;
        private Transform wireRightPivot;
        private MeshRenderer wireLeftMr;
        private MeshRenderer wireRightMr;
        private MeshRenderer debrisS1Mr;
        private MeshRenderer debrisS2Mr;
        private Vector2 wireSwingL;
        private Vector2 wireVelL;
        private Vector2 wireSwingR;
        private Vector2 wireVelR;
        private Vector3 debrisFloatPos1;
        private Vector3 debrisFloatVel1;
        private Vector3 debrisFloatEuler1;
        private Vector3 debrisFloatAngVel1;
        private Vector3 debrisFloatPos2;
        private Vector3 debrisFloatVel2;
        private Vector3 debrisFloatEuler2;
        private Vector3 debrisFloatAngVel2;

        // Center-Mirror Swinging Dog Tags & Family Keepsake Photo Locket (True 3D Spherical Pendulum + G-Force Physics)
        private Transform mirrorCharmAnchor;
        private Transform mirrorCharmPivot1;
        private Transform mirrorCharmPivot2;
        private int lastCharmConfigVersion;
        private Vector3 charmDir1 = Vector3.down;
        private Vector3 charmVel3D1;
        private Vector3 charmDir2 = Vector3.down;
        private Vector3 charmVel3D2;
        private float charmYaw1;
        private float charmYawVel1;
        private float charmYaw2;
        private float charmYawVel2;
        private Vector3 prevCharmAngVelLocal;
        private Vector3 filteredCharmApparentG = Vector3.down;
        private bool charmKinematicsValid;
        private float nextCharmClinkTime = -10f;
        private AudioSource charmClinkSource;

        // Damaged Pilot Helmet & Visor Conformal Overlay (rendered in Center Mirror & External View)
        private GameObject helmetDmgGo;
        private MeshRenderer helmetDmgMr;
        private Mesh helmetDmgMesh;
        private Material helmetDmgMat;
        private Texture2D helmetDmgTex;
        private Color32[] helmetDmgPixels;
        private bool helmetDmgDirty;
        private bool helmetDmgBuilt;
        private bool helmetDmgCacheInvalidated;
        private float lastHelmetDmgLevel;

        // First-Person Peripheral Cracked/Bloodied Visor & Blast Shockwave / Ear-Ringing State
        private GameObject fpVisorCanvasGo;
        private RectTransform fpVisorImgRect;
        private RawImage fpVisorRawImg;
        private RawImage fpConcussionImg;
        private Texture2D fpVisorTex;
        private Color32[] fpVisorPixels;
        private bool fpVisorDirty;
        private bool fpVisorBuilt;
        private float lastFpVisorLevel;

        private float shockPan;
        private float shockPanVel;
        private float appliedShockPan;
        private float shockTilt;
        private float shockTiltVel;
        private float appliedShockTilt;
        private float shockFov;
        private float shockFovVel;
        private float appliedShockFov;
        private Vector2 visorJolt;
        private Vector2 visorJoltVel;
        private float visorJoltRoll;
        private float visorJoltRollVel;
        private CameraCockpitState shockCameraRef;

        private float concussionFlashTimer;
        private float concussionFlashDur = 0.55f;
        private float earRingTimer;
        private float earRingMaxDur = 2.35f;
        private float earRingPeak01;
        private float nextEarRingAllowedTime = -20f;
        private bool earRingPendingPlay;
        private bool earRingPaused;
        private float curMuffle01;
        private float lastBlastShockTime = -10f;
        private AudioSource earRingAudioSrc;
        private bool audioFilterModified;

        public IEnumerable<Renderer> EnumerateCanopyOverlayRenderers()
        {
            for (int i = 0; i < panes.Count; i++)
            {
                if (panes[i].crackRenderer != null) yield return panes[i].crackRenderer;
                if (panes[i].bloodRenderer != null) yield return panes[i].bloodRenderer;
            }
        }

        private void Awake()
        {
            if (aircraft == null) aircraft = GetComponent<Aircraft>();
        }

        private void Start()
        {
            EnsureInitialized();
        }

        private void EnsureInitialized()
        {
            if (initialized) return;
            if (aircraft == null) aircraft = GetComponent<Aircraft>();
            if (aircraft == null) return;

            ReRollVariantSeed();
            ResolveReferences();
            BuildCanopyAndHudDamageOverlays();
            BuildPanelDamageOverlays();
            initialized = true;
        }

        private void ResolveReferences()
        {
            if (partCockpit == null) partCockpit = aircraft.cockpit;
            if (partNose == null || partVulcanChin == null)
            {
                F4Loader.ResolveAnatomicalUnitParts(
                    aircraft.transform,
                    aircraft,
                    FindVisualRoot(),
                    out UnitPart pc,
                    out UnitPart pn,
                    out _, out _, out _, out _, out _, out _, out _, out _, out _,
                    out _, out _, out _, out _, out _, out _, out _, out _,
                    out _, out _, out _);
                if (partCockpit == null) partCockpit = pc;
                if (partNose == null) partNose = pn;

                F4Loader.ResolveSubZoneUnitParts(
                    aircraft.transform,
                    partCockpit, partNose, null, null, null, null, null, null, null, null,
                    out UnitPart pChin,
                    out _, out _, out _, out _, out _, out _, out _, out _, out _, out _, out _, out _);
                if (partVulcanChin == null) partVulcanChin = pChin ?? partNose ?? partCockpit;
            }

            if (gaugeCtrl == null)
                gaugeCtrl = aircraft.GetComponentInChildren<F4CockpitGaugesController>(true);
            if (rwrCtrl == null)
                rwrCtrl = aircraft.GetComponentInChildren<F4CockpitRWRController>(true);
            if (cachedFlightBehaviour == null)
                cachedFlightBehaviour = aircraft.GetComponent<F4PhantomFlightBehaviour>();
            cachedRadar = (aircraft.radar as Radar) ?? (AircraftDefaultRadarField?.GetValue(aircraft) as Radar);

            if (partCockpit != null) prevCockpitHp = partCockpit.hitPoints;
            if (partNose != null) prevNoseHp = partNose.hitPoints;
            if (partVulcanChin != null) prevChinHp = partVulcanChin.hitPoints;
            if (aircraft.pilots != null && aircraft.pilots.Length > 0 && aircraft.pilots[0] != null)
                prevPilotHp = GetPilotHitPoints(aircraft.pilots[0]);
        }

        private Transform FindVisualRoot()
        {
            if (aircraft == null) return null;
            if (aircraft.cockpit != null)
            {
                Transform tr = aircraft.cockpit.transform.Find("F4E_Phantom_VisualRoot");
                if (tr != null) return tr;
            }
            Transform acTr = aircraft.transform.Find("F4E_Phantom_VisualRoot");
            if (acTr != null) return acTr;
            foreach (var tr in aircraft.GetComponentsInChildren<Transform>(true))
            {
                if (tr != null && tr.name == "F4E_Phantom_VisualRoot") return tr;
            }
            return null;
        }

        private Transform FindPanelHolder()
        {
            if (aircraft == null) return null;
            if (aircraft.cockpit != null)
            {
                Transform tr = aircraft.cockpit.transform.Find("F4E_PanelCockpit");
                if (tr != null) return tr;
            }
            Transform acTr = aircraft.transform.Find("F4E_PanelCockpit");
            if (acTr != null) return acTr;
            foreach (var tr in aircraft.GetComponentsInChildren<Transform>(true))
            {
                if (tr != null && tr.name == "F4E_PanelCockpit") return tr;
            }
            return null;
        }

        private void BuildCanopyAndHudDamageOverlays()
        {
            Transform root = FindVisualRoot();
            if (root == null) return;

            TryAttachPane(root, "F4E_CanopyFixed_Visual", F4CockpitDamageAssets.CanopyPaneKind.WindshieldFixed);
            TryAttachPane(root, "F4E_CanopyHud_Glass", F4CockpitDamageAssets.CanopyPaneKind.HudCombiner);
            TryAttachPane(root, "F4E_CanopyFront_Glass", F4CockpitDamageAssets.CanopyPaneKind.CanopyFront);
            TryAttachPane(root, "F4E_CanopyRear_Glass", F4CockpitDamageAssets.CanopyPaneKind.CanopyRear);
        }

        private void TryAttachPane(Transform root, string childName, F4CockpitDamageAssets.CanopyPaneKind kind)
        {
            MeshRenderer hostMr = null;
            foreach (var r in root.GetComponentsInChildren<MeshRenderer>(true))
            {
                if (r != null && string.Equals(r.gameObject.name, childName, StringComparison.Ordinal))
                {
                    hostMr = r;
                    break;
                }
            }
            if (hostMr == null) return;

            MeshFilter mf = hostMr.GetComponent<MeshFilter>();
            if (mf == null || mf.sharedMesh == null) return;

            var pv = new PaneVisual
            {
                kind = kind,
                name = childName,
                hostGlassRenderer = hostMr,
                hostGlassFilter = mf
            };

            Mesh crackMesh = F4CockpitDamageAssets.GetOrBuildConformalGlassMesh(mf.sharedMesh, kind, false);
            Mesh bloodMesh = F4CockpitDamageAssets.GetOrBuildConformalGlassMesh(mf.sharedMesh, kind, true);

            if (crackMesh != null)
            {
                Color crackBase = kind == F4CockpitDamageAssets.CanopyPaneKind.HudCombiner
                    ? new Color(0.84f, 0.98f, 0.88f, 0.92f)
                    : new Color(0.90f, 0.94f, 0.98f, 0.88f);
                pv.crackMat = F4CockpitDamageAssets.MakeTransparentOverlayMaterial(
                    childName + "_CrackMat", pv.crackTex, 0.88f, crackBase, Color.black, 3005, backFaceCull: false);

                pv.crackRenderer = CreateChildMesh(hostMr.transform, childName + "_CanopyCracks", crackMesh, pv.crackMat, hostMr.gameObject.layer);
                pv.crackRenderer.enabled = false;
            }

            if (bloodMesh != null)
            {
                bool cullBack = (kind != F4CockpitDamageAssets.CanopyPaneKind.HudCombiner);
                pv.bloodMat = F4CockpitDamageAssets.MakeTransparentOverlayMaterial(
                    childName + "_BloodMat", pv.bloodTex, 0.94f, Color.white, Color.black, 3007, backFaceCull: cullBack);

                pv.bloodRenderer = CreateChildMesh(hostMr.transform, childName + "_CanopyBlood", bloodMesh, pv.bloodMat, hostMr.gameObject.layer);
                pv.bloodRenderer.enabled = false;
            }

            panes.Add(pv);
        }

        private void BuildPanelDamageOverlays()
        {
            Transform h = FindPanelHolder();
            if (h == null) return;
            int layer = h.gameObject.layer;

            // 1. MFD / Sub-display CRT glass crack, noise & blackout overlay
            mfdPixels = new Color32[F4CockpitDamageAssets.TEX_MFD_W * F4CockpitDamageAssets.TEX_MFD_H];
            mfdDmgTex = new Texture2D(F4CockpitDamageAssets.TEX_MFD_W, F4CockpitDamageAssets.TEX_MFD_H, TextureFormat.RGBA32, false)
            {
                name = "F4E_MfdDmgTex",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            mfdDmgTex.SetPixels32(mfdPixels);
            mfdDmgTex.Apply(false);

            mfdDmgMat = F4CockpitDamageAssets.MakeTransparentOverlayMaterial(
                "F4E_MfdDmgMat", mfdDmgTex, 0.75f, Color.white, Color.black, 3006, backFaceCull: true);
            mfdDmgOverlayRenderer = CreateChildMesh(
                h, "F4E_TacScreen_DmgOverlay", F4CockpitDamageAssets.GetOrBuildTacScreenDamageOverlayMesh(), mfdDmgMat, layer);
            mfdDmgOverlayRenderer.enabled = false;

            // 2. Glare shield, gunsight & upper bezel blood splatters (texture created lazily on first blood)
            cockpitBloodDecalMat = F4CockpitDamageAssets.MakeTransparentOverlayMaterial(
                "F4E_CockpitBloodMat", null, 0.93f, Color.white, Color.black, 3008, backFaceCull: true);
            cockpitBloodDecalRenderer = CreateChildMesh(
                h, "F4E_Cockpit_BloodDecals", F4CockpitDamageAssets.GetOrBuildCockpitBloodDecalsMesh(), cockpitBloodDecalMat, layer);
            cockpitBloodDecalRenderer.enabled = false;

            // 3. AN/ALR-46 RWR scope curved glass crack overlay (texture created lazily)
            rwrCrackMat = F4CockpitDamageAssets.MakeTransparentOverlayMaterial(
                "F4E_RwrCrackMat", null, 0.88f, new Color(0.88f, 0.96f, 0.90f, 0.90f), Color.black, 3006, backFaceCull: true);
            rwrCrackRenderer = CreateChildMesh(
                h, "F4E_RWR_GlassCracks", F4CockpitDamageAssets.GetOrBuildRwrCrackMesh(), rwrCrackMat, layer);
            rwrCrackRenderer.enabled = false;

            // 4. Short-circuit electrical arc flash PointLight under glare shield (subtle localized glint)
            GameObject lightGo = new GameObject("F4E_AvionicsSparkLight") { layer = layer };
            lightGo.transform.SetParent(h, false);
            lightGo.transform.localPosition = new Vector3(0f, 1.05f, 5.18f);
            sparkPointLight = lightGo.AddComponent<Light>();
            sparkPointLight.type = LightType.Point;
            sparkPointLight.color = new Color(0.74f, 0.86f, 1.00f);
            sparkPointLight.range = 0.90f;
            sparkPointLight.intensity = 0.65f;
            sparkPointLight.shadows = LightShadows.None;
            sparkPointLight.enabled = false;

            // 5. Articulated Rearview Mirror Mounts + Mirror Cracks/Delamination/Blood Overlay
            //    (parented under F4E_CanopyFront_Pivot so they lift with the front canopy; fall back to h)
            Transform vrMir = FindVisualRoot();
            Transform pivCanFrontMir = vrMir != null ? vrMir.Find("F4E_CanopyFront_Pivot") : null;
            Transform FindMirrorMount(string mountName)
            {
                Transform t = pivCanFrontMir != null ? pivCanFrontMir.Find(mountName) : null;
                return t != null ? t : h.Find(mountName);
            }
            mirrorMountLeft   = FindMirrorMount("F4E_MirrorMount_Left");
            mirrorMountCenter = FindMirrorMount("F4E_MirrorMount_Center");
            mirrorMountRight  = FindMirrorMount("F4E_MirrorMount_Right");
            mirrorDmgMat = F4CockpitDamageAssets.MakeTransparentOverlayMaterial(
                "F4E_MirrorDmgMat", null, 0.85f, Color.white, Color.black, 3006, backFaceCull: true);

            MeshRenderer SetupMirrorDmgMr(Transform mount, string childName)
            {
                if (mount == null) return null;
                Transform tr = mount.Find(childName);
                MeshRenderer mr = tr != null ? tr.GetComponent<MeshRenderer>() : null;
                if (mr != null)
                {
                    mr.sharedMaterial = mirrorDmgMat;
                    mr.shadowCastingMode = ShadowCastingMode.Off;
                    mr.receiveShadows = false;
                    mr.enabled = false;
                }
                return mr;
            }
            mirrorDmgLeftMr   = SetupMirrorDmgMr(mirrorMountLeft,   "F4E_MirrorLeft_DmgOverlay");
            mirrorDmgCenterMr = SetupMirrorDmgMr(mirrorMountCenter, "F4E_MirrorCenter_DmgOverlay");
            mirrorDmgRightMr  = SetupMirrorDmgMr(mirrorMountRight,  "F4E_MirrorRight_DmgOverlay");

            // 6. All 15 Individual Analog Gauge Dial Cover Glass Cracks (per-dial random thresholds & off-center fracture styles)
            Mesh gAll = F4CockpitDamageAssets.GetOrBuildAllGaugeCracksMesh();
            gaugeCracksMat = F4CockpitDamageAssets.MakeTransparentOverlayMaterial(
                "F4E_GaugeCracksMat", null, 0.88f, Color.white, Color.black, 3006, backFaceCull: true);
            gaugeCracksMr = CreateChildMesh(h, "F4E_GaugeCracks_All", gAll, gaugeCracksMat, layer);
            gaugeCracksMr.enabled = false;

            // 7. Dangling Side-Arch Conduit Wire Harnesses & Twisted Glare-Deck Debris Shards
            F4CockpitDamageAssets.GetOrBuildCockpitDebrisMeshes(out Mesh wL, out Mesh wR, out Mesh d1, out Mesh d2);
            Material debrisMat = F4CockpitDamageAssets.GetSharedDebrisMaterial();

            GameObject wLGo = new GameObject("F4E_WirePivot_Left") { layer = layer };
            wLGo.transform.SetParent(h, false);
            wLGo.transform.localPosition = new Vector3(-0.316f, 1.178f, 5.214f);
            wireLeftPivot = wLGo.transform;
            wireLeftMr = CreateChildMesh(wireLeftPivot, "F4E_DanglingWires_Left", wL, debrisMat, layer);
            wireLeftMr.enabled = false;

            GameObject wRGo = new GameObject("F4E_WirePivot_Right") { layer = layer };
            wRGo.transform.SetParent(h, false);
            wRGo.transform.localPosition = new Vector3(0.312f, 1.196f, 5.220f);
            wireRightPivot = wRGo.transform;
            wireRightMr = CreateChildMesh(wireRightPivot, "F4E_DanglingWires_Right", wR, debrisMat, layer);
            wireRightMr.enabled = false;

            debrisS1Mr = CreateChildMesh(h, "F4E_CockpitDebris_S1", d1, debrisMat, layer);
            debrisS2Mr = CreateChildMesh(h, "F4E_CockpitDebris_S2", d2, debrisMat, layer);
            debrisS1Mr.enabled = false;
            debrisS2Mr.enabled = false;

            // 7B. Pilot Personal Keepsakes on Center Mirror Mount: USAF Dog Tag + Brass Family Photo Locket
            F4CockpitDamageAssets.GetOrCreateMirrorCharmAssets(
                out Material charmMetalMat, out Material charmPaperMat,
                out Mesh anchorMesh, out Mesh tagMesh,
                out Mesh locketFrameMesh, out Mesh locketPhotoMesh);
            if (charmMetalMat != null)
            {
                Transform charmParent = mirrorMountCenter != null ? mirrorMountCenter : h;
                int charmLayer = charmParent != null ? charmParent.gameObject.layer : layer;
                GameObject anchorGo = new GameObject("F4E_MirrorCharm_Anchor") { layer = charmLayer };
                anchorGo.transform.SetParent(charmParent, false);
                anchorGo.transform.localPosition = mirrorMountCenter != null
                    ? new Vector3(0.062f, -0.0414f, -0.0022f)
                    : new Vector3(0.062f, 1.3593f, 5.2294f);
                anchorGo.transform.localRotation = Quaternion.identity;
                mirrorCharmAnchor = anchorGo.transform;
                anchorGo.AddComponent<MeshFilter>().sharedMesh = anchorMesh;
                MeshRenderer anchorMr = anchorGo.AddComponent<MeshRenderer>();
                anchorMr.sharedMaterial = charmMetalMat;
                anchorMr.shadowCastingMode = ShadowCastingMode.Off;
                anchorMr.receiveShadows = true;

                GameObject p1Go = new GameObject("F4E_MirrorCharm_TagPivot") { layer = charmLayer };
                p1Go.transform.SetParent(mirrorCharmAnchor, false);
                p1Go.transform.localPosition = new Vector3(-0.0018f, -0.0064f, -0.0006f);
                charmDir1 = (Quaternion.Euler(0f, 0f, -6.0f) * Vector3.down).normalized;
                charmVel3D1 = Vector3.zero;
                p1Go.transform.localRotation = Quaternion.FromToRotation(Vector3.down, charmDir1);
                mirrorCharmPivot1 = p1Go.transform;
                CreateChildMesh(mirrorCharmPivot1, "F4E_MirrorCharm_DogTag", tagMesh, charmMetalMat, charmLayer);

                GameObject p2Go = new GameObject("F4E_MirrorCharm_LocketPivot") { layer = charmLayer };
                p2Go.transform.SetParent(mirrorCharmAnchor, false);
                p2Go.transform.localPosition = new Vector3(0.0046f, -0.0058f, -0.0018f);
                charmDir2 = (Quaternion.Euler(0f, 0f, 6.5f) * Vector3.down).normalized;
                charmVel3D2 = Vector3.zero;
                p2Go.transform.localRotation = Quaternion.FromToRotation(Vector3.down, charmDir2);
                mirrorCharmPivot2 = p2Go.transform;
                CreateChildMesh(mirrorCharmPivot2, "F4E_MirrorCharm_LocketFrame", locketFrameMesh, charmMetalMat, charmLayer);
                CreateChildMesh(mirrorCharmPivot2, "F4E_MirrorCharm_LocketPhoto", locketPhotoMesh, charmPaperMat != null ? charmPaperMat : charmMetalMat, charmLayer);

                lastCharmConfigVersion = F4CockpitDamageAssets.MirrorCharmConfigVersion;
                if (Plugin.EnableCockpitCharm != null && !Plugin.EnableCockpitCharm.Value)
                {
                    anchorGo.SetActive(false);
                }
            }

            // 8. Pilot Helmet & Visor Conformal Damage Overlay (mesh built in rest pose; Texture2D stays null until damaged)
            TryEnsureHelmetDmgOverlay();
        }

        private static Transform FindPilotHeadBone(Pilot p)
        {
            if (p == null) return null;
            var anims = p.GetComponentsInChildren<Animator>(true);
            for (int i = 0; i < anims.Length; i++)
            {
                if (anims[i] != null && anims[i].isHuman)
                {
                    try
                    {
                        var hb = anims[i].GetBoneTransform(HumanBodyBones.Head);
                        if (hb != null) return hb;
                    }
                    catch { }
                }
            }
            var smrs = p.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            for (int i = 0; i < smrs.Length; i++)
            {
                var smr = smrs[i];
                if (smr == null || smr.bones == null) continue;
                for (int b = 0; b < smr.bones.Length; b++)
                {
                    Transform bt = smr.bones[b];
                    if (bt == null) continue;
                    string n = bt.name.ToLowerInvariant();
                    if (n.Contains("end") || n.Contains("nub") || n.Contains("tip") ||
                        n.Contains("eye") || n.Contains("jaw") || n.Contains("mouth"))
                        continue;
                    if (n.Contains("head") || n.Contains("skull") || n.Contains("helmet"))
                        return bt;
                }
            }
            return null;
        }

        private void TryEnsureHelmetDmgOverlay()
        {
            if (helmetDmgGo != null || aircraft == null || aircraft.pilots == null || aircraft.pilots.Length == 0)
                return;
            Pilot frontP = aircraft.pilots[0];
            if (frontP == null) return;

            Transform headBone = FindPilotHeadBone(frontP);
            if (headBone == null) return;

            Mesh mesh = F4CockpitDamageAssets.BuildHelmetDamageOverlayMesh(frontP, headBone, aircraft);
            if (mesh == null) return;

            helmetDmgMesh = mesh;
            helmetDmgMat = F4CockpitDamageAssets.MakeTransparentOverlayMaterial(
                "F4E_PilotHelmetDmgMat", null, 0.85f, new Color(0.96f, 0.96f, 0.98f, 1f), Color.black, 3009, backFaceCull: true);

            helmetDmgGo = new GameObject("F4E_PilotHelmet_DmgOverlay") { layer = headBone.gameObject.layer };
            helmetDmgGo.transform.SetParent(headBone, false);
            helmetDmgGo.transform.localPosition = Vector3.zero;
            helmetDmgGo.transform.localRotation = Quaternion.identity;
            helmetDmgGo.transform.localScale = Vector3.one;
            helmetDmgGo.AddComponent<MeshFilter>().sharedMesh = helmetDmgMesh;
            helmetDmgMr = helmetDmgGo.AddComponent<MeshRenderer>();
            helmetDmgMr.sharedMaterial = helmetDmgMat;
            helmetDmgMr.shadowCastingMode = ShadowCastingMode.Off;
            helmetDmgMr.receiveShadows = false;
            helmetDmgMr.enabled = false;
            helmetDmgGo.SetActive(false);
            helmetDmgCacheInvalidated = false;
        }

        private static MeshRenderer CreateChildMesh(Transform parent, string name, Mesh mesh, Material mat, int layer)
        {
            GameObject go = new GameObject(name) { layer = layer };
            go.transform.SetParent(parent, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            MeshRenderer mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = false;
            return mr;
        }

        /// <summary>
        /// Called directly when any UnitPart or pilot receives damage in combat or impact.
        /// </summary>
        public void NotifyDamageHit(UnitPart hitPart, float totalDamage, float pierceDamage, float blastDamage, bool isPilotHit = false)
        {
            if (!Plugin.IsAdvancedDamageEnabled) return;
            EnsureInitialized();
            if (totalDamage <= 0.15f) return;

            bool isCockpitDirect = (hitPart == partCockpit) || isPilotHit;
            bool isNoseAvionics = (hitPart == partNose || hitPart == partVulcanChin);
            bool isHeavyAirframeBlast = (blastDamage >= 3.5f || totalDamage >= 12f);
            bool isHardHit = blastDamage >= 8.0f || totalDamage >= 18.0f || (isCockpitDirect && (totalDamage >= 12.0f || blastDamage >= 4.5f));

            if (isCockpitDirect || isNoseAvionics || isHeavyAirframeBlast)
            {
                float hitSideX = (aircraft != null && hitPart != null && hitPart.transform != null)
                    ? aircraft.transform.InverseTransformPoint(hitPart.transform.position).x
                    : 0f;
                float shockStr = isCockpitDirect
                    ? Mathf.Clamp01(0.20f + (totalDamage + blastDamage * 0.5f) / 24f)
                    : isNoseAvionics
                        ? Mathf.Clamp01(0.16f + (totalDamage + blastDamage) / 30f)
                        : Mathf.Clamp01(0.22f + (blastDamage * 1.4f + totalDamage * 0.45f) / 38f);
                TriggerBlastShockwave(shockStr, hitSideX, isCockpitDirect, allowEarRing: isHardHit);
            }

            if (!isCockpitDirect && !isNoseAvionics) return;

            float impactStrength = Mathf.Clamp01(totalDamage / 28f);
            brownoutTimer = Mathf.Max(brownoutTimer, isCockpitDirect ? 1.55f : 0.85f);
            TryTriggerDamageSpark(totalDamage, isCockpitDirect);

            if (isCockpitDirect || totalDamage >= 12f)
            {
                AddImpactSiteToGlass(impactStrength, isCockpitDirect, pierceDamage + blastDamage > 3.5f || isPilotHit || CockpitDamage01 > 0.22f);
                TriggerImpactAudioAndShake(impactStrength, isCockpitDirect);
            }
            else if (isNoseAvionics && totalDamage >= 6f)
            {
                // Nose/avionics hit briefly shorts avionics and triggers a subtle crack on the lower HUD combiner
                TriggerImpactAudioAndShake(impactStrength * 0.6f, false);
            }

            UpdateNormalizedDamageSeverities();
        }

        private void UpdateNormalizedDamageSeverities()
        {
            if (previewMode > 0)
            {
                CockpitDamage01 = 1.0f;
                BloodSeverity01 = 1.0f;
                AvionicsDamage01 = previewMode == 1 ? 0.68f : 0.96f;
                return;
            }

            float cockpitHp = partCockpit != null ? Mathf.Clamp(partCockpit.hitPoints, 0f, 100f) : 100f;
            float noseHp = partNose != null ? Mathf.Clamp(partNose.hitPoints, 0f, 100f) : 100f;
            float chinHp = partVulcanChin != null ? Mathf.Clamp(partVulcanChin.hitPoints, 0f, 100f) : 100f;
            float pilotHp = 100f;
            if (aircraft != null && aircraft.pilots != null)
            {
                for (int i = 0; i < aircraft.pilots.Length; i++)
                {
                    if (aircraft.pilots[i] == null) continue;
                    pilotHp = Mathf.Min(pilotHp, Mathf.Clamp(GetPilotHitPoints(aircraft.pilots[i]), 0f, 100f));
                }
            }

            CockpitDamage01 = cockpitHp >= 96f ? 0f : Mathf.Clamp01((96f - cockpitHp) / 76f);
            float noseDmg01 = Mathf.Max(
                noseHp >= 92f ? 0f : Mathf.Clamp01((92f - noseHp) / 78f),
                chinHp >= 90f ? 0f : Mathf.Clamp01((90f - chinHp) / 78f));
            AvionicsDamage01 = Mathf.Clamp01(Mathf.Max(CockpitDamage01 * 1.12f, noseDmg01 * 0.90f));
            float pilotDmg01 = pilotHp >= 96f ? 0f : Mathf.Clamp01((96f - pilotHp) / 68f);
            BloodSeverity01 = Mathf.Clamp01(Mathf.Max(
                pilotDmg01 * 1.25f,
                cockpitHp >= 86f ? 0f : (86f - cockpitHp) / 60f));
        }

        /// <summary>
        /// Clears all cracks, blood splatters, and avionics failures when repaired or freshly spawned.
        /// </summary>
        public void ResetAllDamage()
        {
            previewMode = 0;
            ForcedAirframeDamageHp = null;
            LastForcedChangeTime = Time.time;

            if (aircraft != null)
            {
                F4CockpitCassetteController.FindOn(aircraft)?.RepairDeck();
                Radar r = cachedRadar ?? (aircraft.radar as Radar) ?? (AircraftDefaultRadarField?.GetValue(aircraft) as Radar);
                if (r != null)
                {
                    if (((hasSavedRadarState && savedRadarWasActive) || wasRadarForcedOffline) && !r.activated)
                        r.activated = true;
                    RadarJamField?.SetValue(r, 0f);
                }
            }
            hasSavedRadarState = false;
            wasRadarForcedOffline = false;

            if (gaugeCtrl != null)
            {
                gaugeCtrl.avionicsDamage01 = 0f;
                gaugeCtrl.avionicsBrownout01 = 0f;
            }
            if (rwrCtrl != null)
            {
                rwrCtrl.avionicsDamage01 = 0f;
                rwrCtrl.hitShock01 = 0f;
            }

            CockpitDamage01 = 0f;
            AvionicsDamage01 = 0f;
            BloodSeverity01 = 0f;
            HitBrownout01 = 0f;
            brownoutTimer = 0f;
            sparkFlashTimer = 0f;
            nextRandomArcTime = 0f;
            nextHitSparkAllowedTime = -10f;
            visualsHiddenForJettison = false;
            rwrCrackStamped = false;

            for (int i = 0; i < panes.Count; i++)
            {
                PaneVisual pv = panes[i];
                pv.crackImpacts.Clear();
                pv.bloodSplatters.Clear();
                pv.lastAppliedCrack = 0f;
                pv.lastAppliedBlood = 0f;
                // No GPU re-upload needed: overlays stay hidden until rebuilt from fresh impacts
                pv.crackDirty = false;
                pv.bloodDirty = false;
                pv.crackBuilt = false;
                pv.bloodBuilt = false;
                if (pv.crackRenderer != null) pv.crackRenderer.enabled = false;
                if (pv.bloodRenderer != null) pv.bloodRenderer.enabled = false;
            }

            if (mfdDmgOverlayRenderer != null) mfdDmgOverlayRenderer.enabled = false;
            if (cockpitBloodDecalRenderer != null) cockpitBloodDecalRenderer.enabled = false;
            if (rwrCrackRenderer != null) rwrCrackRenderer.enabled = false;
            if (sparkPointLight != null) sparkPointLight.enabled = false;

            if (mirrorDmgLeftMr != null) mirrorDmgLeftMr.enabled = false;
            if (mirrorDmgCenterMr != null) mirrorDmgCenterMr.enabled = false;
            if (mirrorDmgRightMr != null) mirrorDmgRightMr.enabled = false;
            MirrorTiltLeft = MirrorTiltCenter = MirrorTiltRight = Quaternion.identity;
            curMirrorTiltL = curMirrorTiltC = curMirrorTiltR = Quaternion.identity;
            ApplyCombinedMirrorMountRotations();
            mirrorKnockImpulse = 0f;
            mirrorDmgDirty = false;
            mirrorDmgBuilt = false;
            lastMirrorDmgLevel = 0f;

            if (gaugeCracksMr != null) gaugeCracksMr.enabled = false;
            gaugeCracksDirty = false;
            gaugeCracksBuilt = false;
            lastGaugeCrackLevel = 0f;
            ReRollVariantSeed();

            if (wireLeftMr != null) wireLeftMr.enabled = false;
            if (wireRightMr != null) wireRightMr.enabled = false;
            if (debrisS1Mr != null)
            {
                debrisS1Mr.enabled = false;
                debrisS1Mr.transform.localPosition = Vector3.zero;
                debrisS1Mr.transform.localRotation = Quaternion.identity;
            }
            if (debrisS2Mr != null)
            {
                debrisS2Mr.enabled = false;
                debrisS2Mr.transform.localPosition = Vector3.zero;
                debrisS2Mr.transform.localRotation = Quaternion.identity;
            }
            wireSwingL = wireVelL = Vector2.zero;
            wireSwingR = wireVelR = Vector2.zero;
            debrisFloatPos1 = debrisFloatVel1 = debrisFloatEuler1 = debrisFloatAngVel1 = Vector3.zero;
            debrisFloatPos2 = debrisFloatVel2 = debrisFloatEuler2 = debrisFloatAngVel2 = Vector3.zero;
            if (wireLeftPivot != null) wireLeftPivot.localRotation = Quaternion.identity;
            if (wireRightPivot != null) wireRightPivot.localRotation = Quaternion.identity;
            charmVel3D1 = charmVel3D2 = Vector3.zero;
            charmYawVel1 = charmYawVel2 = 0f;
            charmKinematicsValid = false;

            if (helmetDmgMr != null) helmetDmgMr.enabled = false;
            if (helmetDmgGo != null && helmetDmgGo.activeSelf) helmetDmgGo.SetActive(false);
            helmetDmgDirty = false;
            helmetDmgBuilt = false;
            helmetDmgCacheInvalidated = false;
            lastHelmetDmgLevel = 0f;

            fpVisorDirty = false;
            fpVisorBuilt = false;
            lastFpVisorLevel = 0f;
            if (fpVisorRawImg != null) fpVisorRawImg.enabled = false;
            if (fpConcussionImg != null) fpConcussionImg.enabled = false;
            if (fpVisorCanvasGo != null && fpVisorCanvasGo.activeSelf) fpVisorCanvasGo.SetActive(false);

            concussionFlashTimer = 0f;
            earRingTimer = 0f;
            earRingPeak01 = 0f;
            nextEarRingAllowedTime = -20f;
            earRingPendingPlay = false;
            earRingPaused = false;
            curMuffle01 = 0f;
            shockPan = shockPanVel = 0f;
            shockTilt = shockTiltVel = 0f;
            shockFov = shockFovVel = 0f;
            visorJolt = visorJoltVel = Vector2.zero;
            visorJoltRoll = visorJoltRollVel = 0f;
            ClearAppliedCameraShock();
            if (earRingAudioSrc != null && earRingAudioSrc.isPlaying) earRingAudioSrc.Stop();
            RestoreAudioFilter();

            panelBloodSplatters.Clear();
            panelBloodDirty = false;
            panelBloodBuilt = false;
            rwrCrackDirty = false;
            rwrCrackBuilt = false;

            RestoreHudOverrides();
        }

        private void AddImpactSiteToGlass(float strength, bool cockpitHit, bool addBlood, bool forceAllPanes = false, bool rebuildNow = true)
        {
            var rng = new System.Random(unchecked((int)(Time.frameCount * 1103515245 + hitSerial * 12345)));
            hitSerial++;

            // Pick 1-2 panes depending on hit severity (or all panes in showcase mode)
            for (int i = 0; i < panes.Count; i++)
            {
                PaneVisual pv = panes[i];
                bool includePane = forceAllPanes ||
                                   pv.kind == F4CockpitDamageAssets.CanopyPaneKind.WindshieldFixed ||
                                   pv.kind == F4CockpitDamageAssets.CanopyPaneKind.HudCombiner ||
                                   (cockpitHit && rng.NextDouble() < 0.75);
                if (!includePane) continue;

                if (pv.crackImpacts.Count < 3)
                {
                    float u, v, rNorm;
                    if (pv.kind == F4CockpitDamageAssets.CanopyPaneKind.WindshieldFixed)
                    {
                        u = (rng.Next(2) == 0) ? Mathf.Lerp(0.16f, 0.36f, (float)rng.NextDouble()) : Mathf.Lerp(0.64f, 0.84f, (float)rng.NextDouble());
                        v = Mathf.Lerp(0.24f, 0.74f, (float)rng.NextDouble());
                        rNorm = Mathf.Lerp(0.085f, 0.140f, Mathf.Max(strength, CockpitDamage01));
                    }
                    else if (pv.kind == F4CockpitDamageAssets.CanopyPaneKind.HudCombiner)
                    {
                        u = Mathf.Lerp(0.18f, 0.82f, (float)rng.NextDouble());
                        v = Mathf.Lerp(0.18f, 0.78f, (float)rng.NextDouble());
                        rNorm = Mathf.Lerp(0.160f, 0.240f, Mathf.Max(strength, CockpitDamage01));
                    }
                    else
                    {
                        u = (rng.Next(2) == 0) ? Mathf.Lerp(0.14f, 0.35f, (float)rng.NextDouble()) : Mathf.Lerp(0.65f, 0.86f, (float)rng.NextDouble());
                        v = Mathf.Lerp(0.18f, 0.80f, (float)rng.NextDouble());
                        rNorm = Mathf.Lerp(0.075f, 0.125f, Mathf.Max(strength, CockpitDamage01));
                    }

                    pv.crackImpacts.Add(new F4CockpitDamageAssets.ImpactSpec
                    {
                        u = u,
                        v = v,
                        radius = rNorm,
                        severity = Mathf.Clamp01(0.35f + strength * 0.45f + CockpitDamage01 * 0.35f),
                        seed = rng.Next(),
                        tileMode = 1 + ((hitSerial + i + pv.crackImpacts.Count) & 3)
                    });
                    pv.crackDirty = true;
                }

                bool isFrontPane = pv.kind != F4CockpitDamageAssets.CanopyPaneKind.CanopyRear;
                int bloodCap = isFrontPane ? 7 : 3;
                int bloodPerHit = isFrontPane ? 2 : 1;
                for (int bh = 0; bh < bloodPerHit && addBlood && pv.bloodSplatters.Count < bloodCap; bh++)
                {
                    float bu, bv, bRad;
                    float bSev = Mathf.Max(strength, BloodSeverity01);
                    if (isFrontPane)
                    {
                        // Front glass: fine arterial spray across the pane including center sightline
                        bu = Mathf.Lerp(0.10f, 0.90f, (float)rng.NextDouble());
                        bv = Mathf.Lerp(0.14f, 0.82f, (float)rng.NextDouble());
                        bRad = (pv.kind == F4CockpitDamageAssets.CanopyPaneKind.HudCombiner)
                            ? Mathf.Lerp(0.075f, 0.125f, bSev)
                            : Mathf.Lerp(0.055f, 0.100f, bSev);
                        bRad *= Mathf.Lerp(0.85f, 1.15f, (float)rng.NextDouble());
                    }
                    else
                    {
                        bu = (rng.Next(2) == 0) ? Mathf.Lerp(0.12f, 0.34f, (float)rng.NextDouble()) : Mathf.Lerp(0.66f, 0.88f, (float)rng.NextDouble());
                        bv = Mathf.Lerp(0.18f, 0.62f, (float)rng.NextDouble());
                        bRad = Mathf.Lerp(0.045f, 0.078f, bSev);
                    }

                    // Use vertical gravity-drip tile (tile 2 -> tileMode 3) mainly on lower sills, fine mist (tiles 0,1,3) elsewhere
                    int bTileMode = (pv.kind != F4CockpitDamageAssets.CanopyPaneKind.HudCombiner && bv < 0.40f && rng.NextDouble() < 0.55)
                        ? 3
                        : (rng.Next(3) switch { 0 => 1, 1 => 4, _ => 2 });

                    pv.bloodSplatters.Add(new F4CockpitDamageAssets.ImpactSpec
                    {
                        u = bu,
                        v = bv,
                        radius = bRad,
                        severity = Mathf.Clamp01((isFrontPane ? 0.48f : 0.38f) + strength * 0.40f + BloodSeverity01 * 0.35f),
                        seed = rng.Next(),
                        tileMode = bTileMode
                    });
                    pv.bloodDirty = true;
                }
            }

            if (addBlood && cockpitBloodDecalMat != null && panelBloodSplatters.Count < 18)
            {
                float sev = Mathf.Max(strength, BloodSeverity01);

                // Glare shield / gunsight / brow (upper half of decal texture)
                for (int b = 0; b < 2; b++)
                {
                    if (panelBloodSplatters.Count >= 18) break;
                    int pTile = rng.Next(4) switch { 0 => 1, 1 => 3, 2 => 4, _ => 2 };
                    panelBloodSplatters.Add(new F4CockpitDamageAssets.ImpactSpec
                    {
                        u = Mathf.Lerp(0.10f, 0.90f, (float)rng.NextDouble()),
                        v = Mathf.Lerp(0.64f, 0.93f, (float)rng.NextDouble()),
                        radius = Mathf.Lerp(0.028f, 0.052f, sev),
                        severity = Mathf.Clamp01(0.45f + BloodSeverity01 * 0.45f),
                        seed = hitSerial * 97 + b * 53,
                        tileMode = pTile
                    });
                }

                // Avionics instrument panel face: MFDs + gauges (lower half of decal texture)
                for (int b = 0; b < 3; b++)
                {
                    if (panelBloodSplatters.Count >= 18) break;
                    // Mix of arterial sprays and drip runs (tile 2 = vertical gravity drips)
                    int aTile = rng.Next(5) switch { 0 => 3, 1 => 3, 2 => 1, 3 => 4, _ => 2 };
                    panelBloodSplatters.Add(new F4CockpitDamageAssets.ImpactSpec
                    {
                        u = Mathf.Lerp(0.06f, 0.94f, (float)rng.NextDouble()),
                        v = Mathf.Lerp(0.08f, 0.30f, (float)rng.NextDouble()),
                        radius = Mathf.Lerp(0.036f, 0.068f, sev) * Mathf.Lerp(0.8f, 1.1f, (float)rng.NextDouble()),
                        severity = Mathf.Clamp01(0.50f + BloodSeverity01 * 0.45f),
                        seed = hitSerial * 131 + b * 71 + 17,
                        tileMode = aTile
                    });
                }
                panelBloodDirty = true;
            }

            if (mirrorDmgMat != null && (CockpitDamage01 > 0.16f || BloodSeverity01 > 0.15f || strength > 0.25f || forceAllPanes))
            {
                mirrorDmgDirty = true;
                mirrorKnockImpulse = Mathf.Clamp01(mirrorKnockImpulse + 0.55f + strength * 0.45f);
                if (!forceAllPanes && strength > 0.22f)
                {
                    NudgeMirrorAnglesOnImpact(strength, rng);
                }
            }
            if (gaugeCracksMat != null && (AvionicsDamage01 >= 0.16f || CockpitDamage01 >= 0.18f || forceAllPanes))
            {
                gaugeCracksDirty = true;
            }
            if (addBlood || CockpitDamage01 >= 0.28f || BloodSeverity01 >= 0.10f || forceAllPanes)
            {
                helmetDmgDirty = true;
            }
            if (addBlood || CockpitDamage01 >= 0.20f || BloodSeverity01 >= 0.08f || forceAllPanes)
            {
                fpVisorDirty = true;
            }
        }

        private void RebuildAllDamageTextures()
        {
            // Mark everything dirty; ProcessDirtyTextures() rebuilds one texture per frame (no single-frame stall)
            for (int i = 0; i < panes.Count; i++)
            {
                if (panes[i].crackImpacts.Count > 0) panes[i].crackDirty = true;
                if (panes[i].bloodSplatters.Count > 0) panes[i].bloodDirty = true;
            }
            if (panelBloodSplatters.Count > 0) panelBloodDirty = true;
            if (mirrorDmgMat != null && (CockpitDamage01 > 0.16f || BloodSeverity01 > 0.15f)) mirrorDmgDirty = true;
            if (gaugeCracksMat != null && (AvionicsDamage01 >= 0.20f || CockpitDamage01 >= 0.22f)) gaugeCracksDirty = true;
            if (BloodSeverity01 >= 0.10f || CockpitDamage01 >= 0.28f) helmetDmgDirty = true;
            if (BloodSeverity01 >= 0.08f || CockpitDamage01 >= 0.20f) fpVisorDirty = true;
        }

        /// <summary>
        /// Time-sliced texture rebuild: at most ONE overlay texture is rasterized + uploaded per frame.
        /// </summary>
        private void ProcessDirtyTextures()
        {
            // Atlas decode is its own frame of work if it somehow wasn't warmed at load
            bool anyDirty = panelBloodDirty || rwrCrackDirty || mirrorDmgDirty || gaugeCracksDirty || helmetDmgDirty || fpVisorDirty;
            for (int i = 0; i < panes.Count && !anyDirty; i++)
                anyDirty = panes[i].crackDirty || panes[i].bloodDirty;
            if (!anyDirty) return;
            if (F4CockpitDamageAssets.WarmUpNextAtlas()) return;

            for (int i = 0; i < panes.Count; i++)
            {
                PaneVisual pv = panes[i];
                if (pv.crackDirty) { pv.crackDirty = false; RebuildPaneCrack(pv); return; }
            }
            for (int i = 0; i < panes.Count; i++)
            {
                PaneVisual pv = panes[i];
                if (pv.bloodDirty) { pv.bloodDirty = false; RebuildPaneBlood(pv); return; }
            }
            if (fpVisorDirty) { fpVisorDirty = false; RebuildFirstPersonVisorTexture(); return; }
            if (mirrorDmgDirty) { mirrorDmgDirty = false; RebuildMirrorDamageTexture(); return; }
            if (gaugeCracksDirty) { gaugeCracksDirty = false; RebuildGaugeCracksTexture(); return; }
            if (helmetDmgDirty) { helmetDmgDirty = false; RebuildHelmetDamageTexture(); return; }
            if (rwrCrackDirty) { rwrCrackDirty = false; RebuildRwrCrack(); return; }
            if (panelBloodDirty) { panelBloodDirty = false; RebuildPanelBloodTexture(); }
        }

        private void RebuildMirrorDamageTexture()
        {
            if (mirrorDmgMat == null) return;
            int w = F4CockpitDamageAssets.TEX_MIRROR_W;
            int h = F4CockpitDamageAssets.TEX_MIRROR_H;
            if (mirrorDmgTex == null)
            {
                mirrorDmgPixels = new Color32[w * h];
                mirrorDmgTex = CreateOverlayTex("F4E_MirrorDmgTex", w, h, true);
                BindOverlayTex(mirrorDmgMat, mirrorDmgTex);
            }
            float cLvl = Mathf.Max(0.25f, CockpitDamage01);
            float bLvl = BloodSeverity01;
            F4CockpitDamageAssets.RenderMirrorDamageTexture(mirrorDmgPixels, w, h, damageVariantSeed, cLvl, bLvl);
            mirrorDmgTex.SetPixels32(mirrorDmgPixels);
            mirrorDmgTex.Apply(true, false);
            mirrorDmgBuilt = true;
            lastMirrorDmgLevel = Mathf.Max(CockpitDamage01, BloodSeverity01);
        }

        private void RebuildGaugeCracksTexture()
        {
            if (gaugeCracksMat == null) return;
            int s = F4CockpitDamageAssets.TEX_GAUGE_CRACKS;
            if (gaugeCracksTex == null)
            {
                gaugeCracksPixels = new Color32[s * s];
                gaugeCracksTex = CreateOverlayTex("F4E_GaugeCracksTex", s, s, true);
                BindOverlayTex(gaugeCracksMat, gaugeCracksTex);
            }
            float av = Mathf.Max(0.18f, AvionicsDamage01);
            float ck = Mathf.Max(0.18f, CockpitDamage01);
            F4CockpitDamageAssets.RenderGaugeCracksTexture(gaugeCracksPixels, s, damageVariantSeed, av, ck, BloodSeverity01);
            gaugeCracksTex.SetPixels32(gaugeCracksPixels);
            gaugeCracksTex.Apply(true, false);
            gaugeCracksBuilt = true;
            lastGaugeCrackLevel = Mathf.Max(AvionicsDamage01, CockpitDamage01);
        }

        private void RebuildHelmetDamageTexture()
        {
            TryEnsureHelmetDmgOverlay();
            if (helmetDmgMat == null) return;
            int s = F4CockpitDamageAssets.TEX_HELMET_DMG;
            if (helmetDmgTex == null)
            {
                helmetDmgPixels = new Color32[s * s];
                helmetDmgTex = CreateOverlayTex("F4E_PilotHelmetDmgTex", s, s, true);
                BindOverlayTex(helmetDmgMat, helmetDmgTex);
            }
            F4CockpitDamageAssets.RenderHelmetDamageTexture(
                helmetDmgPixels, s, Mathf.Max(0.20f, BloodSeverity01), CockpitDamage01);
            helmetDmgTex.SetPixels32(helmetDmgPixels);
            helmetDmgTex.Apply(true, false);
            helmetDmgBuilt = true;
            lastHelmetDmgLevel = Mathf.Max(BloodSeverity01, CockpitDamage01);
        }

        private void EnsureFirstPersonVisorCanvas()
        {
            if (fpVisorCanvasGo != null) return;

            fpVisorCanvasGo = new GameObject("F4E_FirstPersonVisorCanvas");
            Canvas canvas = fpVisorCanvasGo.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = -2; // Renders behind CombatHUD markers, blackout fade, and Pause Menu
            CanvasScaler scaler = fpVisorCanvasGo.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;

            // Oversized edges (-6%..+106%) keep borders covered during violent head-snap recoil
            GameObject concGo = new GameObject("F4E_ConcussionVignette");
            concGo.transform.SetParent(fpVisorCanvasGo.transform, false);
            RectTransform concRect = concGo.AddComponent<RectTransform>();
            concRect.anchorMin = new Vector2(-0.04f, -0.04f);
            concRect.anchorMax = new Vector2(1.04f, 1.04f);
            concRect.offsetMin = Vector2.zero;
            concRect.offsetMax = Vector2.zero;
            fpConcussionImg = concGo.AddComponent<RawImage>();
            fpConcussionImg.texture = F4CockpitDamageAssets.GetOrCreateConcussionVignetteTex();
            fpConcussionImg.raycastTarget = false;
            fpConcussionImg.color = Color.clear;
            fpConcussionImg.enabled = false;

            GameObject visorGo = new GameObject("F4E_CrackedVisorOverlay");
            visorGo.transform.SetParent(fpVisorCanvasGo.transform, false);
            fpVisorImgRect = visorGo.AddComponent<RectTransform>();
            fpVisorImgRect.anchorMin = new Vector2(-0.05f, -0.05f);
            fpVisorImgRect.anchorMax = new Vector2(1.05f, 1.05f);
            fpVisorImgRect.offsetMin = Vector2.zero;
            fpVisorImgRect.offsetMax = Vector2.zero;
            fpVisorRawImg = visorGo.AddComponent<RawImage>();
            fpVisorRawImg.raycastTarget = false;
            fpVisorRawImg.color = new Color(1f, 1f, 1f, 0.94f);
            fpVisorRawImg.enabled = false;

            fpVisorCanvasGo.SetActive(false);
        }

        private void RebuildFirstPersonVisorTexture()
        {
            EnsureFirstPersonVisorCanvas();
            if (fpVisorRawImg == null) return;

            int s = F4CockpitDamageAssets.TEX_FP_VISOR;
            if (fpVisorTex == null)
            {
                fpVisorPixels = new Color32[s * s];
                fpVisorTex = new Texture2D(s, s, TextureFormat.RGBA32, false, false)
                {
                    name = "F4E_FirstPersonVisorTex",
                    wrapMode = TextureWrapMode.Clamp,
                    filterMode = FilterMode.Bilinear
                };
                fpVisorRawImg.texture = fpVisorTex;
            }

            F4CockpitDamageAssets.RenderFirstPersonVisorTexture(
                fpVisorPixels, s, damageVariantSeed, CockpitDamage01, BloodSeverity01);
            fpVisorTex.SetPixels32(fpVisorPixels);
            fpVisorTex.Apply(false, false);
            fpVisorBuilt = true;
            lastFpVisorLevel = Mathf.Max(CockpitDamage01, BloodSeverity01);
        }

        private void RebuildRwrCrack()
        {
            if (rwrCrackMat == null) return;
            int s = F4CockpitDamageAssets.TEX_RWR_CRACK;
            if (rwrCrackTex == null)
            {
                rwrCrackPixels = new Color32[s * s];
                rwrCrackTex = CreateOverlayTex("F4E_RwrCrackTex", s, s, true);
                BindOverlayTex(rwrCrackMat, rwrCrackTex);
            }
            var list = new List<F4CockpitDamageAssets.ImpactSpec>(1)
            {
                new F4CockpitDamageAssets.ImpactSpec { u = 0.60f, v = 0.56f, radius = 0.38f, severity = 0.78f, seed = 8821, tileMode = 3 }
            };
            F4CockpitDamageAssets.RenderCrackTexture(rwrCrackPixels, s, list, Mathf.Max(0.3f, AvionicsDamage01), 1.0f);
            rwrCrackTex.SetPixels32(rwrCrackPixels);
            rwrCrackTex.Apply(true, false);
            rwrCrackBuilt = true;
        }

        private void RebuildPanelBloodTexture()
        {
            if (cockpitBloodDecalMat == null || panelBloodSplatters.Count == 0) return;
            int s = F4CockpitDamageAssets.TEX_PANEL_BLOOD;
            if (cockpitBloodDecalTex == null)
            {
                cockpitBloodPixels = new Color32[s * s];
                cockpitBloodDecalTex = CreateOverlayTex("F4E_CockpitBloodTex", s, s, true);
                BindOverlayTex(cockpitBloodDecalMat, cockpitBloodDecalTex);
            }
            F4CockpitDamageAssets.RenderBloodTexture(cockpitBloodPixels, s, panelBloodSplatters, Mathf.Max(0.4f, BloodSeverity01), 1.0f);
            cockpitBloodDecalTex.SetPixels32(cockpitBloodPixels);
            cockpitBloodDecalTex.Apply(true, false);
            panelBloodBuilt = true;
        }

        private static float PaneUAspect(PaneVisual pv)
        {
            return (pv.kind == F4CockpitDamageAssets.CanopyPaneKind.CanopyFront || pv.kind == F4CockpitDamageAssets.CanopyPaneKind.CanopyRear)
                ? 1.40f
                : (pv.kind == F4CockpitDamageAssets.CanopyPaneKind.WindshieldFixed ? 0.85f : 1.0f);
        }

        private void RebuildPaneCrack(PaneVisual pv)
        {
            if (pv.crackMat == null || pv.crackImpacts.Count == 0) return;
            int s = F4CockpitDamageAssets.TEX_CRACK;
            if (pv.crackTex == null)
            {
                pv.crackPixels = new Color32[s * s];
                pv.crackTex = CreateOverlayTex(pv.name + "_CrackTex", s, s, true);
                BindOverlayTex(pv.crackMat, pv.crackTex);
            }
            F4CockpitDamageAssets.RenderCrackTexture(pv.crackPixels, s, pv.crackImpacts, Mathf.Max(0.3f, CockpitDamage01), PaneUAspect(pv));
            pv.crackTex.SetPixels32(pv.crackPixels);
            pv.crackTex.Apply(true, false);
            pv.crackBuilt = true;
        }

        private void RebuildPaneBlood(PaneVisual pv)
        {
            if (pv.bloodMat == null || pv.bloodSplatters.Count == 0) return;
            int s = F4CockpitDamageAssets.TEX_BLOOD;
            if (pv.bloodTex == null)
            {
                pv.bloodPixels = new Color32[s * s];
                pv.bloodTex = CreateOverlayTex(pv.name + "_BloodTex", s, s, true);
                BindOverlayTex(pv.bloodMat, pv.bloodTex);
            }
            F4CockpitDamageAssets.RenderBloodTexture(pv.bloodPixels, s, pv.bloodSplatters, Mathf.Max(0.3f, BloodSeverity01), PaneUAspect(pv));
            pv.bloodTex.SetPixels32(pv.bloodPixels);
            pv.bloodTex.Apply(true, false);
            pv.bloodBuilt = true;
        }

        private void TriggerImpactAudioAndShake(float strength, bool shattered)
        {
            if (aircraft == null) return;
            bool isPlayer = CombatHUD.i != null && CombatHUD.i.aircraft == aircraft;
            bool isCockpit = isPlayer && CameraStateManager.cameraMode == CameraMode.cockpit;

            Vector3 soundPos = aircraft.cockpitViewPoint != null
                ? aircraft.cockpitViewPoint.position
                : aircraft.transform.position;

            try
            {
                AudioClip clip = shattered
                    ? F4CockpitDamageAssets.GetOrCreateGlassShatterClip()
                    : F4CockpitDamageAssets.GetOrCreateAvionicsZapClip();
                if (clip != null)
                {
                    GameObject audioGo = new GameObject("F4E_CockpitHitAudio");
                    audioGo.transform.position = soundPos;
                    AudioSource src = audioGo.AddComponent<AudioSource>();
                    if (SoundManager.i != null && SoundManager.i.EffectsMixer != null)
                        src.outputAudioMixerGroup = SoundManager.i.EffectsMixer;
                    src.spatialBlend = 1f;
                    src.minDistance = 2f;
                    src.maxDistance = 85f;
                    src.volume = isCockpit ? Mathf.Lerp(0.55f, 1.0f, strength) : 0.45f;
                    src.pitch = UnityEngine.Random.Range(0.92f, 1.08f);
                    src.clip = clip;
                    src.Play();
                    Destroy(audioGo, clip.length + 0.3f);
                }
            }
            catch { }

            if (isCockpit && CameraStateManager.i != null)
            {
                try
                {
                    var cockState = CameraStateManager.i.currentState as CameraCockpitState;
                    cockState?.AddShake(0.35f + strength * 0.85f, 0.28f + strength * 0.70f);
                }
                catch { }
            }
        }

        public void CycleDamageShowcase()
        {
            EnsureInitialized();
            if (aircraft == null) return;
            if (!Plugin.IsAdvancedDamageEnabled)
            {
                if (previewMode != 0) ResetAllDamage();
                return;
            }

            bool shiftReset = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
            int nextMode = shiftReset ? 0 : (previewMode + 1) % 3;

            if (nextMode == 0)
            {
                ResetAllDamage();
                return;
            }

            if (!hasSavedRadarState)
            {
                Radar r = (aircraft.radar as Radar) ?? (AircraftDefaultRadarField?.GetValue(aircraft) as Radar);
                savedRadarWasActive = r != null && r.activated;
                hasSavedRadarState = true;
            }

            previewMode = nextMode;
            LastForcedChangeTime = Time.time;

            if (previewMode == 1)
            {
                ReRollVariantSeed();
                gaugeCtrl?.RandomizeFailureSeed();

                ForcedAirframeDamageHp = 48f;
                CockpitDamage01 = 1.0f;
                BloodSeverity01 = 1.0f;
                AvionicsDamage01 = 0.68f;
                brownoutTimer = 1.65f;
                sparkFlashTimer = 0.10f;
                nextRandomArcTime = Time.time + UnityEngine.Random.Range(5.0f, 10.0f);

                for (int k = 0; k < 3; k++)
                {
                    AddImpactSiteToGlass(0.90f, true, true, forceAllPanes: true, rebuildNow: false);
                }
                RebuildAllDamageTextures();

                TriggerImpactAudioAndShake(1.0f, true);
                TriggerBlastShockwave(0.95f, 0.55f, isCockpitDirect: true, allowEarRing: true);
                F4CockpitCassetteController.FindOn(aircraft)?.TriggerShowcaseBroken();
            }
            else
            {
                ForcedAirframeDamageHp = 12f;
                CockpitDamage01 = 1.0f;
                BloodSeverity01 = 1.0f;
                AvionicsDamage01 = 0.96f;
                brownoutTimer = 0.90f;
                sparkFlashTimer = 0.08f;
                nextRandomArcTime = Time.time + UnityEngine.Random.Range(5.0f, 10.0f);

                TriggerImpactAudioAndShake(0.85f, false);
                TriggerBlastShockwave(0.75f, -0.50f, isCockpitDirect: false, allowEarRing: false);
                F4CockpitCassetteController.FindOn(aircraft)?.TriggerShowcaseBroken();
            }
        }

        /// <summary>
        /// Captures current part and pilot HP values so mode switches never trigger spurious impact shocks.
        /// </summary>
        private void SyncPreviousHpBaselines()
        {
            prevCockpitHp = partCockpit != null ? Mathf.Clamp(partCockpit.hitPoints, 0f, 100f) : 100f;
            prevNoseHp = partNose != null ? Mathf.Clamp(partNose.hitPoints, 0f, 100f) : 100f;
            prevChinHp = partVulcanChin != null ? Mathf.Clamp(partVulcanChin.hitPoints, 0f, 100f) : 100f;
            prevPilotHp = (aircraft != null && aircraft.pilots != null && aircraft.pilots.Length > 0 && aircraft.pilots[0] != null)
                ? Mathf.Clamp(GetPilotHitPoints(aircraft.pilots[0]), 0f, 100f)
                : 100f;
        }

        private void LateUpdate()
        {
            if (!initialized) EnsureInitialized();
            if (aircraft == null) return;

            float dt = Time.deltaTime;
            bool isPlayer = CombatHUD.i != null && CombatHUD.i.aircraft == aircraft;
            bool isCockpit = isPlayer && CameraStateManager.cameraMode == CameraMode.cockpit;
            UpdateMirrorCharm(isPlayer, isCockpit, dt);
            UpdateMirrorStowState(dt);

            if (!Plugin.IsAdvancedDamageEnabled)
            {
                if (!normalModeCleared)
                {
                    ResetAllDamage();
                    SyncPreviousHpBaselines();
                    normalModeCleared = true;
                }
                ApplyCombinedMirrorMountRotations();
                return;
            }

            if (normalModeCleared)
            {
                normalModeCleared = false;
                SyncPreviousHpBaselines();
            }

            // Player Damage Showcase Toggle Keybind (default F9)
            if (isPlayer && !aircraft.disabled && Plugin.DamageShowcaseKey != null)
            {
                KeyCode dmgKey = Plugin.DamageShowcaseKey.Value;
                if (dmgKey != KeyCode.None && Input.GetKeyDown(dmgKey))
                {
                    CycleDamageShowcase();
                }
            }

            // 1. Sample HP deltas cleanly (catches direct HP adjustments or repair events)
            float cockpitHp = partCockpit != null ? Mathf.Clamp(partCockpit.hitPoints, 0f, 100f) : 100f;
            float noseHp = partNose != null ? Mathf.Clamp(partNose.hitPoints, 0f, 100f) : 100f;
            float chinHp = partVulcanChin != null ? Mathf.Clamp(partVulcanChin.hitPoints, 0f, 100f) : 100f;
            float pilotHp = (aircraft.pilots != null && aircraft.pilots.Length > 0 && aircraft.pilots[0] != null)
                ? Mathf.Clamp(GetPilotHitPoints(aircraft.pilots[0]), 0f, 100f)
                : 100f;

            // Detect repair at airbase (do not auto-clear while showcase previewMode is active)
            if (previewMode == 0 && cockpitHp >= 99.5f && noseHp >= 99.5f && chinHp >= 99.5f && pilotHp >= 99.5f && CockpitDamage01 > 0.01f)
            {
                ResetAllDamage();
                prevCockpitHp = cockpitHp;
                prevNoseHp = noseHp;
                prevChinHp = chinHp;
                prevPilotHp = pilotHp;
                return;
            }

            // Catch HP drops that happened outside ApplyDamage
            float cockpitDrop = Mathf.Max(0f, prevCockpitHp - cockpitHp);
            float pilotDrop = Mathf.Max(0f, prevPilotHp - pilotHp);
            float noseDrop = Mathf.Max(0f, prevNoseHp - noseHp);
            if ((cockpitDrop > 1.5f || pilotDrop > 1.5f || noseDrop > 6f) && brownoutTimer < 0.25f)
            {
                brownoutTimer = Mathf.Max(brownoutTimer, 1.15f);
                float dropStr = Mathf.Clamp01((cockpitDrop + pilotDrop) / 22f);
                bool isHardDrop = cockpitDrop >= 12f || pilotDrop >= 10f || noseDrop >= 18f;
                AddImpactSiteToGlass(dropStr, cockpitDrop > 0.5f || pilotDrop > 0.5f, pilotDrop > 0.5f || cockpitHp < 86f);
                if (Time.time - lastBlastShockTime > 0.35f)
                {
                    TriggerBlastShockwave(Mathf.Clamp01(0.24f + dropStr * 0.72f), 0f, cockpitDrop > 0.5f || pilotDrop > 0.5f, allowEarRing: isHardDrop);
                }
            }
            prevCockpitHp = cockpitHp;
            prevNoseHp = noseHp;
            prevChinHp = chinHp;
            prevPilotHp = pilotHp;

            // 2. Compute smooth normalized severity values (or forced showcase levels)
            UpdateNormalizedDamageSeverities();

            // Backfill deterministic initial impacts if HP dropped abruptly before impact count caught up
            EnsureBaselineDamagePopulated();

            if (brownoutTimer > 0f) brownoutTimer = Mathf.Max(0f, brownoutTimer - dt);
            HitBrownout01 = Mathf.Clamp01(brownoutTimer / 1.15f);

            // 3. Update canopy / HUD glass cracks & blood visibility
            if (cachedFlightBehaviour == null) cachedFlightBehaviour = aircraft.GetComponent<F4PhantomFlightBehaviour>();
            bool frontJettisoned = cachedFlightBehaviour != null && cachedFlightBehaviour.IsFrontCanopyJettisoned;
            bool rearJettisoned  = cachedFlightBehaviour != null && cachedFlightBehaviour.IsRearCanopyJettisoned;
            if (frontJettisoned) visualsHiddenForJettison = true;

            for (int i = 0; i < panes.Count; i++)
            {
                PaneVisual pv = panes[i];
                bool paneJettisoned = (pv.kind == F4CockpitDamageAssets.CanopyPaneKind.CanopyRear && rearJettisoned) ||
                                      (pv.kind != F4CockpitDamageAssets.CanopyPaneKind.HudCombiner && frontJettisoned);
                bool hostActive = pv.hostGlassRenderer != null && pv.hostGlassRenderer.enabled && !paneJettisoned && !visualsHiddenForJettison;
                if (pv.kind == F4CockpitDamageAssets.CanopyPaneKind.HudCombiner)
                    hostActive = pv.hostGlassRenderer != null && pv.hostGlassRenderer.enabled;

                bool showCracks = hostActive && CockpitDamage01 > 0.02f && pv.crackImpacts.Count > 0 && pv.crackBuilt;
                bool showBlood = hostActive && BloodSeverity01 > 0.02f && pv.bloodSplatters.Count > 0 && pv.bloodBuilt;

                if (pv.crackRenderer != null && pv.crackRenderer.enabled != showCracks)
                    pv.crackRenderer.enabled = showCracks;
                if (pv.bloodRenderer != null && pv.bloodRenderer.enabled != showBlood)
                    pv.bloodRenderer.enabled = showBlood;
            }

            if (cockpitBloodDecalRenderer != null)
            {
                bool showDecals = !visualsHiddenForJettison && BloodSeverity01 > 0.03f && panelBloodBuilt;
                if (cockpitBloodDecalRenderer.enabled != showDecals)
                    cockpitBloodDecalRenderer.enabled = showDecals;
            }

            // 4. Update Avionics Subsystems (Gauges, RWR, MFD, AESA Radar, Player HUD, Spark light)
            UpdateElectricalSparkFlash(isCockpit, dt);
            UpdateMfdAndRwrOverlays(isCockpit);
            UpdateBrokenMirrors(isCockpit, dt);
            UpdateGaugeCracksAndDebris(dt);
            UpdatePilotHelmetDamage(isCockpit);
            UpdateRadarDegradation();

            if (gaugeCtrl != null)
            {
                gaugeCtrl.avionicsDamage01 = AvionicsDamage01;
                gaugeCtrl.avionicsBrownout01 = HitBrownout01;
            }
            if (rwrCtrl != null)
            {
                rwrCtrl.avionicsDamage01 = AvionicsDamage01;
                rwrCtrl.hitShock01 = HitBrownout01;
            }

            if (isPlayer)
            {
                // Overlay textures are only ever visible to the local player: AI Phantoms never rasterize/upload them
                ProcessDirtyTextures();
                UpdatePlayerHudFailure(isCockpit);
            }
            else if (hudOverridesActive)
            {
                RestoreHudOverrides();
            }

            UpdateBlastShockwaveAndVisor(isPlayer, isCockpit, dt);
        }

        private void EnsureBaselineDamagePopulated()
        {
            int targetCracks = CockpitDamage01 > 0.65f ? 3 : (CockpitDamage01 > 0.30f ? 2 : (CockpitDamage01 > 0.02f ? 1 : 0));
            bool needCrackRefresh = false;
            bool needBloodRefresh = false;

            for (int i = 0; i < panes.Count; i++)
            {
                PaneVisual pv = panes[i];
                if (pv.crackImpacts.Count < targetCracks) needCrackRefresh = true;
                if (BloodSeverity01 > 0.03f && pv.bloodSplatters.Count == 0) needBloodRefresh = true;
            }
            if (BloodSeverity01 > 0.03f && cockpitBloodDecalMat != null && panelBloodSplatters.Count == 0) needBloodRefresh = true;

            if (needCrackRefresh || needBloodRefresh)
            {
                // forceAllPanes so the backfill converges immediately instead of re-firing every frame
                AddImpactSiteToGlass(Mathf.Max(0.25f, CockpitDamage01), true, BloodSeverity01 > 0.03f, forceAllPanes: true);
            }

            if (!rwrCrackStamped && rwrCrackMat != null && AvionicsDamage01 > 0.25f && panes.Count > 0)
            {
                rwrCrackStamped = true;
                rwrCrackDirty = true;
            }

            float mLvl = Mathf.Max(CockpitDamage01, BloodSeverity01);
            if (mirrorDmgMat != null && (CockpitDamage01 > 0.16f || BloodSeverity01 > 0.15f) &&
                (!mirrorDmgBuilt || Mathf.Abs(mLvl - lastMirrorDmgLevel) > 0.24f))
            {
                mirrorDmgDirty = true;
            }

            float gLvl = Mathf.Max(AvionicsDamage01, CockpitDamage01);
            if (gaugeCracksMat != null && gLvl >= 0.16f &&
                (!gaugeCracksBuilt || Mathf.Abs(gLvl - lastGaugeCrackLevel) > 0.20f))
            {
                gaugeCracksDirty = true;
            }

            float hLvl = Mathf.Max(BloodSeverity01, CockpitDamage01);
            if ((BloodSeverity01 >= 0.10f || CockpitDamage01 >= 0.28f) &&
                (!helmetDmgBuilt || Mathf.Abs(hLvl - lastHelmetDmgLevel) > 0.28f))
            {
                helmetDmgDirty = true;
            }
            if ((CockpitDamage01 >= 0.20f || BloodSeverity01 >= 0.08f) &&
                (!fpVisorBuilt || Mathf.Abs(hLvl - lastFpVisorLevel) > 0.24f))
            {
                fpVisorDirty = true;
            }
        }

        private void ReRollVariantSeed()
        {
            damageVariantSeed = unchecked(Guid.NewGuid().GetHashCode() ^ (Environment.TickCount * 16777619) ^ ((hitSerial + 1) * 747796405));
            var rng = new System.Random(damageVariantSeed);

            Vector3 RollMirrorAngle(float pitchMin, float pitchMax, float yawSpan, float rollSpan, float minMag)
            {
                for (int tries = 0; tries < 8; tries++)
                {
                    float p = Mathf.Lerp(pitchMin, pitchMax, (float)rng.NextDouble());
                    float y = Mathf.Lerp(-yawSpan, yawSpan, (float)rng.NextDouble());
                    float r = Mathf.Lerp(-rollSpan, rollSpan, (float)rng.NextDouble());
                    if (Mathf.Sqrt(p * p + y * y + r * r) >= minMag)
                        return new Vector3(p, y, r);
                }
                return new Vector3(-11f, (rng.Next(2) == 0 ? 10f : -10f), (rng.Next(2) == 0 ? 15f : -15f));
            }

            mirrorTargetEulerL = RollMirrorAngle(-18f, 10f, 18f, 26f, 14f);
            mirrorTargetEulerR = RollMirrorAngle(-18f, 10f, 18f, 26f, 14f);
            mirrorTargetEulerC = RollMirrorAngle(-15f, 7f, 14f, 18f, 11f);
            mirrorThreshL = Mathf.Lerp(0.20f, 0.44f, (float)rng.NextDouble());
            mirrorThreshR = Mathf.Lerp(0.20f, 0.44f, (float)rng.NextDouble());
            mirrorThreshC = Mathf.Lerp(0.52f, 0.72f, (float)rng.NextDouble());
        }

        private void NudgeMirrorAnglesOnImpact(float strength, System.Random rng)
        {
            Vector3 Kick(Vector3 cur, float scale)
            {
                float dp = (float)(rng.NextDouble() * 2.0 - 1.0) * 9f * scale;
                float dy = (float)(rng.NextDouble() * 2.0 - 1.0) * 11f * scale;
                float dr = (float)(rng.NextDouble() * 2.0 - 1.0) * 14f * scale;
                return new Vector3(
                    Mathf.Clamp(cur.x + dp, -20f, 12f),
                    Mathf.Clamp(cur.y + dy, -20f, 20f),
                    Mathf.Clamp(cur.z + dr, -28f, 28f));
            }

            float s = Mathf.Clamp(strength, 0.35f, 1.0f);
            if (rng.NextDouble() < 0.70) mirrorTargetEulerL = Kick(mirrorTargetEulerL, s);
            if (rng.NextDouble() < 0.70) mirrorTargetEulerR = Kick(mirrorTargetEulerR, s);
            if (rng.NextDouble() < 0.55) mirrorTargetEulerC = Kick(mirrorTargetEulerC, s * 0.75f);
        }

        private void UpdateBrokenMirrors(bool isCockpit, float dt)
        {
            float dmgRef = Mathf.Max(CockpitDamage01, AvionicsDamage01 * 0.6f);
            bool showGlassDmg = mirrorDmgBuilt && !visualsHiddenForJettison && (CockpitDamage01 > 0.16f || BloodSeverity01 > 0.15f);

            if (mirrorDmgLeftMr != null)
            {
                bool sL = showGlassDmg && CockpitDamage01 > 0.16f;
                if (mirrorDmgLeftMr.enabled != sL) mirrorDmgLeftMr.enabled = sL;
            }
            if (mirrorDmgCenterMr != null)
            {
                bool sC = showGlassDmg && (CockpitDamage01 > 0.28f || BloodSeverity01 > 0.15f);
                if (mirrorDmgCenterMr.enabled != sC) mirrorDmgCenterMr.enabled = sC;
            }
            if (mirrorDmgRightMr != null)
            {
                bool sR = showGlassDmg && CockpitDamage01 > 0.18f;
                if (mirrorDmgRightMr.enabled != sR) mirrorDmgRightMr.enabled = sR;
            }

            if (mirrorKnockImpulse > 0f)
                mirrorKnockImpulse = Mathf.Max(0f, mirrorKnockImpulse - dt * 1.4f);

            float vibe = (mirrorKnockImpulse > 0.01f || HitBrownout01 > 0.1f)
                ? Mathf.Max(mirrorKnockImpulse, HitBrownout01) * Mathf.Sin(Time.unscaledTime * 34f) * 3.8f
                : 0f;
            Vector3 feltG = ComputeCockpitFeltLocalG(FindVisualRoot());
            float gVertDelta = Mathf.Clamp(feltG.y - 1f, -3.5f, 7.5f);
            float gLatSway = Mathf.Clamp(-feltG.x * 2.2f, -6.5f, 6.5f);
            float gLongPitch = Mathf.Clamp(feltG.z * 1.8f, -5.5f, 5.5f);

            Quaternion targetL = dmgRef >= mirrorThreshL
                ? Quaternion.Euler(mirrorTargetEulerL.x - gVertDelta * 1.15f + gLongPitch + vibe, mirrorTargetEulerL.y, mirrorTargetEulerL.z + gLatSway + vibe * 0.8f)
                : Quaternion.identity;
            Quaternion targetR = dmgRef >= mirrorThreshR
                ? Quaternion.Euler(mirrorTargetEulerR.x - gVertDelta * 1.25f + gLongPitch - vibe * 0.9f, mirrorTargetEulerR.y, mirrorTargetEulerR.z + gLatSway + vibe)
                : Quaternion.identity;
            Quaternion targetC = CockpitDamage01 >= mirrorThreshC
                ? Quaternion.Euler(mirrorTargetEulerC.x - gVertDelta * 1.00f + gLongPitch + vibe * 0.7f, mirrorTargetEulerC.y, mirrorTargetEulerC.z + gLatSway * 0.8f - vibe * 0.6f)
                : Quaternion.identity;

            float k = 1f - Mathf.Exp(-10.5f * Mathf.Clamp(dt, 0.001f, 0.05f));
            curMirrorTiltL = Quaternion.Slerp(curMirrorTiltL, targetL, k);
            curMirrorTiltC = Quaternion.Slerp(curMirrorTiltC, targetC, k);
            curMirrorTiltR = Quaternion.Slerp(curMirrorTiltR, targetR, k);

            MirrorTiltLeft   = curMirrorTiltL;
            MirrorTiltCenter = curMirrorTiltC;
            MirrorTiltRight  = curMirrorTiltR;

            if (isCockpit || dmgRef > 0.01f || mirrorStowProgressL > 0.001f || mirrorStowProgressC > 0.001f || mirrorStowProgressR > 0.001f)
            {
                ApplyCombinedMirrorMountRotations();
            }
        }

        private static float SmoothStep01(float x)
        {
            x = Mathf.Clamp01(x);
            return x * x * (3f - 2f * x);
        }

        private void UpdateMirrorStowState(float dt)
        {
            bool mirrorsOn = Plugin.EnableCockpitMirrors == null || Plugin.EnableCockpitMirrors.Value;
            float target = mirrorsOn ? 0f : 1f;

            if (!mirrorStowInitialized)
            {
                mirrorStowInitialized = true;
                lastMirrorsEnabledFlag = mirrorsOn;
                mirrorStowProgressL = target;
                mirrorStowProgressC = target;
                mirrorStowProgressR = target;
                mirrorStowDelayL = mirrorStowDelayC = mirrorStowDelayR = 0f;
                ApplyCombinedMirrorMountRotations();
                return;
            }

            if (mirrorsOn != lastMirrorsEnabledFlag)
            {
                lastMirrorsEnabledFlag = mirrorsOn;
                // Natural staggered hand-flip sequence across the 3 arch mirrors (Left -> Center -> Right)
                mirrorStowDelayL = 0.00f;
                mirrorStowDelayC = 0.06f;
                mirrorStowDelayR = 0.12f;
            }

            float step = Mathf.Clamp(dt, 0.001f, 0.05f) * 4.8f;
            if (mirrorStowDelayL > 0f) mirrorStowDelayL -= dt;
            else mirrorStowProgressL = Mathf.MoveTowards(mirrorStowProgressL, target, step);

            if (mirrorStowDelayC > 0f) mirrorStowDelayC -= dt;
            else mirrorStowProgressC = Mathf.MoveTowards(mirrorStowProgressC, target, step);

            if (mirrorStowDelayR > 0f) mirrorStowDelayR -= dt;
            else mirrorStowProgressR = Mathf.MoveTowards(mirrorStowProgressR, target, step);
        }

        private void ApplyCombinedMirrorMountRotations()
        {
            float eL = SmoothStep01(mirrorStowProgressL);
            float eC = SmoothStep01(mirrorStowProgressC);
            float eR = SmoothStep01(mirrorStowProgressR);

            Quaternion stowL = eL > 0.0001f ? Quaternion.AngleAxis(MirrorStowFlipDeg * eL, MirrorHingeAxisL) : Quaternion.identity;
            Quaternion stowC = eC > 0.0001f ? Quaternion.AngleAxis(MirrorStowFlipDeg * eC, MirrorHingeAxisC) : Quaternion.identity;
            Quaternion stowR = eR > 0.0001f ? Quaternion.AngleAxis(MirrorStowFlipDeg * eR, MirrorHingeAxisR) : Quaternion.identity;

            // Dampen battle-damage wobble slightly when stowed flat under the arch
            Quaternion dmgL = Quaternion.Slerp(curMirrorTiltL, Quaternion.identity, eL * 0.65f);
            Quaternion dmgC = Quaternion.Slerp(curMirrorTiltC, Quaternion.identity, eC * 0.65f);
            Quaternion dmgR = Quaternion.Slerp(curMirrorTiltR, Quaternion.identity, eR * 0.65f);

            if (mirrorMountLeft   != null) mirrorMountLeft.localRotation   = stowL * dmgL;
            if (mirrorMountCenter != null) mirrorMountCenter.localRotation = stowC * dmgC;
            if (mirrorMountRight  != null) mirrorMountRight.localRotation  = stowR * dmgR;
        }

        private void UpdateGaugeCracksAndDebris(float dt)
        {
            float lvl = Mathf.Max(AvionicsDamage01, CockpitDamage01);
            if (gaugeCracksMr != null)
            {
                bool gShow = gaugeCracksBuilt && lvl >= 0.16f;
                if (gaugeCracksMr.enabled != gShow) gaugeCracksMr.enabled = gShow;
            }

            bool showDebris1 = !visualsHiddenForJettison && lvl >= 0.36f;
            bool showDebris2 = !visualsHiddenForJettison && lvl >= 0.64f;
            if (debrisS1Mr != null && debrisS1Mr.enabled != showDebris1) debrisS1Mr.enabled = showDebris1;
            if (debrisS2Mr != null && debrisS2Mr.enabled != showDebris2) debrisS2Mr.enabled = showDebris2;

            bool showWireL = !visualsHiddenForJettison && lvl >= 0.40f;
            bool showWireR = !visualsHiddenForJettison && lvl >= 0.62f;
            if (wireLeftMr != null && wireLeftMr.enabled != showWireL) wireLeftMr.enabled = showWireL;
            if (wireRightMr != null && wireRightMr.enabled != showWireR) wireRightMr.enabled = showWireR;

            if (!showWireL && !showWireR && !showDebris1 && !showDebris2) return;
            if (GameplayUI.GameIsPaused || Time.timeScale < 0.05f) return;

            Transform vr = FindVisualRoot();
            // True signed proper acceleration in G units (aircraft.accel is already in Gs; subtract gravity/9.81!)
            Vector3 feltG = ComputeCockpitFeltLocalG(vr);
            Vector3 appG = -feltG; // Apparent gravity pull on loose cockpit items (1G upright => (0, -1, 0))
            float stepDt = Mathf.Clamp(dt, 0.001f, 0.04f);
            float t = Time.time;

            // 1. Dangling Torn Conduit Wire Harnesses: react strongly to accel/braking, sideslip/rolls, high-G buffet & negative-G/inverted lift!
            if (showWireL || showWireR)
            {
                float gMag = feltG.magnitude;
                float buffet = Mathf.Clamp01((gMag - 3.2f) / 4.5f) * 3.8f + HitBrownout01 * 8.5f;
                float negLift = Mathf.Clamp01((0.35f - feltG.y) / 1.45f); // 0 at +1G, ramps smoothly toward 1 at 0G / -1G / inverted
                float downScale = Mathf.Max(0.32f, Mathf.Abs(appG.y));

                float basePitch = Mathf.Atan2(-appG.z, downScale) * Mathf.Rad2Deg * 0.72f;
                float baseRoll  = Mathf.Atan2(appG.x, downScale) * Mathf.Rad2Deg * 0.72f;

                // Left conduit sits on left canopy rail (-X): can swing freely inward (+Z roll) and float UP under 0G/-G, blocked outward by wall
                float targetRollL = Mathf.Clamp(baseRoll + negLift * 44f + Mathf.Sin(t * 6.4f) * (1.2f + buffet), -7f, 58f);
                float targetPitchL = Mathf.Clamp(basePitch + Mathf.Cos(t * 7.8f) * (1.0f + buffet), -26f, 34f);

                // Right conduit sits on right canopy rail (+X): swings inward (-Z roll) and floats UP under 0G/-G
                float targetRollR = Mathf.Clamp(baseRoll - negLift * 46f + Mathf.Sin(t * 5.7f + 1.3f) * (1.3f + buffet), -58f, 7f);
                float targetPitchR = Mathf.Clamp(basePitch + Mathf.Cos(t * 7.1f + 0.9f) * (1.1f + buffet), -26f, 34f);

                // Pendulum stiffness scales physically with sqrt(|G|): taut & snappy under 6G, floaty & loose in 0G!
                float omega = Mathf.Lerp(5.5f, 16.5f, Mathf.Clamp01(Mathf.Sqrt(Mathf.Max(0.05f, gMag)) / 2.6f));
                float zeta = Mathf.Lerp(0.24f, 0.44f, Mathf.Clamp01(gMag / 4.0f));

                void StepPendulum(Transform pivot, ref Vector2 ang, ref Vector2 vel, float tRoll, float tPitch, float minRoll, float maxRoll, bool active)
                {
                    if (!active || pivot == null) return;
                    Vector2 target = new Vector2(tPitch, tRoll);
                    Vector2 acc = (target - ang) * (omega * omega) - vel * (2f * zeta * omega);
                    vel += acc * stepDt;
                    ang += vel * stepDt;
                    ang.x = Mathf.Clamp(ang.x, -30f, 38f);
                    ang.y = Mathf.Clamp(ang.y, minRoll, maxRoll);
                    pivot.localRotation = Quaternion.Euler(ang.x, 0f, ang.y);
                }

                StepPendulum(wireLeftPivot, ref wireSwingL, ref wireVelL, targetRollL, targetPitchL, -8f, 62f, showWireL);
                StepPendulum(wireRightPivot, ref wireSwingR, ref wireVelR, targetRollR, targetPitchR, -62f, 8f, showWireR);
            }

            // 2. Loose Glare-Deck Debris Shards (bent bezel, broken switch caps, glass shards):
            //    Stay seated on the glare coaming under positive G (subtle high-G/impact rattle),
            //    and physically LIFT & FLOAT weightlessly inside the canopy during 0G / negative-G / inverted flight!
            StepLooseDebrisFloat(debrisS1Mr, showDebris1, new Vector3(-0.04f, 1.15f, 5.33f), appG, stepDt, 1.00f, 0.3f,
                ref debrisFloatPos1, ref debrisFloatVel1, ref debrisFloatEuler1, ref debrisFloatAngVel1);
            StepLooseDebrisFloat(debrisS2Mr, showDebris2, new Vector3( 0.02f, 1.13f, 5.34f), appG, stepDt, 1.18f, 2.1f,
                ref debrisFloatPos2, ref debrisFloatVel2, ref debrisFloatEuler2, ref debrisFloatAngVel2);
        }

        private void StepLooseDebrisFloat(
            MeshRenderer mr, bool visible, Vector3 meshCentroid, Vector3 appG, float stepDt, float lightness, float phase,
            ref Vector3 floatPos, ref Vector3 floatVel, ref Vector3 floatEuler, ref Vector3 floatAngVel)
        {
            if (!visible || mr == null)
            {
                floatPos = floatVel = floatEuler = floatAngVel = Vector3.zero;
                if (mr != null)
                {
                    mr.transform.localPosition = Vector3.zero;
                    mr.transform.localRotation = Quaternion.identity;
                }
                return;
            }

            bool lifted = floatPos.y > 0.0005f || appG.y > -0.14f;
            if (!lifted)
            {
                // Resting on glare coaming under positive G — subtle micro-buzz during high-G buffet or combat hits
                float gBuzz = Mathf.Clamp01(((-appG.y) - 3.6f) / 4.0f) * 0.0014f + HitBrownout01 * 0.0045f;
                if (gBuzz > 0.0002f)
                {
                    float tt = Time.time * 41f + phase;
                    mr.transform.localPosition = new Vector3(
                        Mathf.Sin(tt * 1.13f) * gBuzz,
                        Mathf.Abs(Mathf.Cos(tt * 1.47f)) * gBuzz * 0.8f,
                        Mathf.Sin(tt * 0.89f) * gBuzz);
                }
                else if (mr.transform.localPosition != Vector3.zero)
                {
                    mr.transform.localPosition = Vector3.zero;
                }
                if (mr.transform.localRotation != Quaternion.identity)
                    mr.transform.localRotation = Quaternion.identity;
                return;
            }

            // Ballistic float inside cockpit volume (scaled gently so shards stay readable and inside canopy bubble)
            Vector3 accel = appG * (2.6f * lightness);
            if (Mathf.Abs(appG.y) < 0.25f)
            {
                // Tiny upward release nudge in true 0G so shards visibly detach from glare deck!
                accel.y += 0.35f * lightness;
            }
            floatVel = (floatVel + accel * stepDt) * Mathf.Exp(-1.65f * stepDt);
            floatPos += floatVel * stepDt;

            // Slow tumbling while floating, settles flat when touching back down on the glare deck
            Vector3 torque = new Vector3(
                appG.z * 28f + Mathf.Sin(Time.time * 2.1f + phase) * 9f,
                appG.x * 24f + Mathf.Cos(Time.time * 1.7f + phase) * 8f,
                -appG.x * 32f);
            floatAngVel = (floatAngVel + torque * stepDt) * Mathf.Exp(-1.8f * stepDt);
            floatEuler += floatAngVel * stepDt;
            floatEuler.x = Mathf.Clamp(floatEuler.x, -26f, 26f);
            floatEuler.y = Mathf.Clamp(floatEuler.y, -24f, 24f);
            floatEuler.z = Mathf.Clamp(floatEuler.z, -28f, 28f);

            // Soft cockpit bounds: glare deck floor (y=0), canopy roof (y=0.14m), side rails (±0.048m), windscreen/pilot (-0.09..+0.025m)
            if (floatPos.y <= 0f)
            {
                floatPos.y = 0f;
                if (floatVel.y < -0.18f) floatVel.y = -floatVel.y * 0.22f;
                else floatVel.y = 0f;
                floatVel.x *= 0.65f;
                floatVel.z *= 0.65f;
                floatPos.x = Mathf.MoveTowards(floatPos.x, 0f, stepDt * 0.35f);
                floatPos.z = Mathf.MoveTowards(floatPos.z, 0f, stepDt * 0.35f);
                floatEuler = Vector3.MoveTowards(floatEuler, Vector3.zero, stepDt * 180f);
                floatAngVel *= 0.5f;
            }
            else if (floatPos.y > 0.145f)
            {
                floatPos.y = 0.145f;
                if (floatVel.y > 0f) floatVel.y *= -0.25f;
            }
            if (floatPos.x < -0.048f) { floatPos.x = -0.048f; if (floatVel.x < 0f) floatVel.x *= -0.25f; }
            else if (floatPos.x > 0.048f) { floatPos.x = 0.048f; if (floatVel.x > 0f) floatVel.x *= -0.25f; }
            if (floatPos.z < -0.090f) { floatPos.z = -0.090f; if (floatVel.z < 0f) floatVel.z *= -0.25f; }
            else if (floatPos.z > 0.024f) { floatPos.z = 0.024f; if (floatVel.z > 0f) floatVel.z *= -0.25f; }

            // Pivot-compensated local transform around glare-deck centroid so shards rotate cleanly in place!
            Quaternion rot = Quaternion.Euler(floatEuler);
            mr.transform.localRotation = rot;
            mr.transform.localPosition = floatPos + meshCentroid - (rot * meshCentroid);
        }

        private void UpdatePilotHelmetDamage(bool isCockpit)
        {
            if (aircraft == null || aircraft.pilots == null || aircraft.pilots.Length == 0) return;
            Pilot frontP = aircraft.pilots[0];
            if (frontP == null) return;

            bool damaged = helmetDmgBuilt && (BloodSeverity01 >= 0.10f || CockpitDamage01 >= 0.28f) && !frontP.ejected;
            if (!damaged)
            {
                if (helmetDmgGo != null && helmetDmgGo.activeSelf) helmetDmgGo.SetActive(false);
                if (helmetDmgMr != null && helmetDmgMr.enabled) helmetDmgMr.enabled = false;
                helmetDmgCacheInvalidated = false;
                return;
            }

            TryEnsureHelmetDmgOverlay();
            if (helmetDmgGo == null || helmetDmgMr == null) return;

            if (!helmetDmgGo.activeSelf)
            {
                helmetDmgGo.SetActive(true);
                helmetDmgCacheInvalidated = false;
            }
            if (!helmetDmgCacheInvalidated)
            {
                helmetDmgCacheInvalidated = true;
                if (cachedMirrorCtrl == null) cachedMirrorCtrl = aircraft.GetComponent<F4CockpitMirrorController>();
                cachedMirrorCtrl?.InvalidatePilotRendererCache();
            }

            // Hidden during main first-person cockpit render; F4CockpitMirrorController temporarily enables it per mirror pass!
            bool extVisible = !isCockpit && !frontP.ejected;
            if (helmetDmgMr.enabled != extVisible)
                helmetDmgMr.enabled = extVisible;
        }

        private void TryTriggerDamageSpark(float totalDamage, bool isCockpitDirect)
        {
            float minDmg = isCockpitDirect ? 5.0f : 9.0f;
            if (totalDamage < minDmg) return;

            float now = Time.time;
            if (now < nextHitSparkAllowedTime) return;

            float chance = totalDamage >= 16.0f ? 0.45f : 0.22f;
            if (UnityEngine.Random.value > chance)
            {
                // Short grace backoff so rapid gun hits cannot immediately roll a spark next tick
                nextHitSparkAllowedTime = now + 0.65f;
                return;
            }

            sparkFlashTimer = Mathf.Max(sparkFlashTimer, UnityEngine.Random.Range(0.05f, 0.09f));
            nextHitSparkAllowedTime = now + UnityEngine.Random.Range(3.2f, 5.5f);
            nextRandomArcTime = Mathf.Max(nextRandomArcTime, now + 4.5f);
        }

        private void UpdateElectricalSparkFlash(bool isCockpit, float dt)
        {
            if (sparkPointLight == null) return;

            if (AvionicsDamage01 > 0.30f && AvionicsDamage01 < 0.90f)
            {
                if (nextRandomArcTime <= 0f)
                {
                    nextRandomArcTime = Time.time + UnityEngine.Random.Range(4.5f, 9.5f);
                }
                else if (Time.time >= nextRandomArcTime)
                {
                    float interval = Mathf.Lerp(18.0f, 7.5f, AvionicsDamage01);
                    nextRandomArcTime = Time.time + UnityEngine.Random.Range(interval * 0.75f, interval * 1.45f);
                    sparkFlashTimer = UnityEngine.Random.Range(0.045f, 0.09f);
                    if (isCockpit)
                    {
                        TriggerImpactAudioAndShake(0.16f, false);
                    }
                }
            }

            if (sparkFlashTimer > 0f && isCockpit)
            {
                sparkFlashTimer = Mathf.Max(0f, sparkFlashTimer - dt);
                sparkPointLight.enabled = (Mathf.Sin(Time.time * 140f) > -0.1f);
                sparkPointLight.intensity = UnityEngine.Random.Range(0.35f, 1.05f);
            }
            else
            {
                sparkPointLight.enabled = false;
            }
        }

        private void UpdateMfdAndRwrOverlays(bool isCockpit)
        {
            if (mfdDmgOverlayRenderer != null)
            {
                bool active = isCockpit && (AvionicsDamage01 > 0.08f || HitBrownout01 > 0.10f);
                if (mfdDmgOverlayRenderer.enabled != active)
                    mfdDmgOverlayRenderer.enabled = active;

                if (active && Time.time - lastMfdRenderTime >= 0.105f)
                {
                    lastMfdRenderTime = Time.time;
                    F4CockpitDamageAssets.RenderMfdDamageFrame(
                        mfdPixels, F4CockpitDamageAssets.TEX_MFD_W, F4CockpitDamageAssets.TEX_MFD_H, AvionicsDamage01, HitBrownout01, Time.time, sparkFlashTimer > 0f);
                    mfdDmgTex.SetPixels32(mfdPixels);
                    mfdDmgTex.Apply(false);
                }
            }

            if (rwrCrackRenderer != null)
            {
                bool showRwrCracks = isCockpit && AvionicsDamage01 > 0.25f && rwrCrackBuilt;
                if (rwrCrackRenderer.enabled != showRwrCracks)
                    rwrCrackRenderer.enabled = showRwrCracks;
            }
        }

        private void UpdateRadarDegradation()
        {
            if (aircraft == null || Time.time < nextRadarUpdateTime) return;
            nextRadarUpdateTime = Time.time + 0.18f;

            Radar r = cachedRadar ?? (aircraft.radar as Radar) ?? (AircraftDefaultRadarField?.GetValue(aircraft) as Radar);
            if (r == null) return;
            cachedRadar = r;

            if (AvionicsDamage01 >= 0.74f)
            {
                if (r.activated)
                {
                    wasRadarForcedOffline = true;
                    r.activated = false;
                }
                if (RadarJamField != null)
                {
                    float cur = Convert.ToSingle(RadarJamField.GetValue(r));
                    if (cur < 1.5f) RadarJamField.SetValue(r, 1.5f);
                }
            }
            else if (AvionicsDamage01 > 0.18f && RadarJamField != null)
            {
                float spike = HitBrownout01 > 0.1f ? 0.65f : AvionicsDamage01 * 0.45f;
                float cur = Convert.ToSingle(RadarJamField.GetValue(r));
                if (cur < spike) RadarJamField.SetValue(r, spike);
            }
        }

        private void UpdatePlayerHudFailure(bool isCockpit)
        {
            if (AvionicsDamage01 <= 0.06f && HitBrownout01 <= 0.05f)
            {
                if (hudOverridesActive) RestoreHudOverrides();
                return;
            }

            float t = Time.time;
            float flickerWave = Mathf.Sin(t * 53.7f) * 0.5f + Mathf.Sin(t * 131.3f) * 0.35f + Mathf.Cos(t * 211.9f) * 0.15f;
            float alpha = 1f;
            float jitterScale = 0f;

            if (AvionicsDamage01 >= 0.72f)
            {
                // Complete HUD failure (occasional 1-frame spark glitch if just hit)
                alpha = (HitBrownout01 > 0.35f && flickerWave > 0.65f) ? 0.22f : 0f;
            }
            else if (AvionicsDamage01 >= 0.36f || HitBrownout01 > 0.25f)
            {
                // Severe intermittent brownout cutouts
                float dropThreshold = -0.35f + AvionicsDamage01 * 0.85f + HitBrownout01 * 0.45f;
                alpha = (flickerWave < dropThreshold)
                    ? UnityEngine.Random.Range(0.0f, 0.18f)
                    : Mathf.Lerp(0.88f, 0.35f, AvionicsDamage01);
                jitterScale = isCockpit ? AvionicsDamage01 * 7.5f : 0f;
            }
            else
            {
                // Mild flicker on hit or Stage 1
                alpha = Mathf.Clamp01(1f - HitBrownout01 * (0.45f + 0.45f * Mathf.Abs(flickerWave)) - AvionicsDamage01 * 0.25f);
                jitterScale = isCockpit ? HitBrownout01 * 3.0f : 0f;
            }

            Transform hudCenter = FlightHud.i != null ? FlightHud.i.GetHUDCenter() : null;
            if (FlightHud.i != null)
            {
                ApplyAlphaToHudGroup(hudCenter != null ? hudCenter.gameObject : null, alpha);
                ApplyAlphaToHudGroup(FlightHud.i.HMDCenter != null ? FlightHud.i.HMDCenter.gameObject : null, alpha);
                ApplyAlphaToHudGroup(ExtractGameObject(FlightHudCompassField?.GetValue(FlightHud.i)), alpha);
                ApplyAlphaToHudGroup(ExtractGameObject(FlightHudPitchCompassField?.GetValue(FlightHud.i)), alpha);
                ApplyAlphaToHudGroup(FlightHud.i.velocityVector != null ? FlightHud.i.velocityVector.gameObject : null, alpha);
                ApplyAlphaToHudGroup(FlightHud.i.waterline != null ? FlightHud.i.waterline.gameObject : null, alpha);
            }

            if (CombatHUD.i != null)
            {
                ApplyAlphaToHudGroup(ExtractGameObject(CombatHudBoresightField?.GetValue(CombatHUD.i)), alpha);
                ApplyAlphaToHudGroup(ExtractGameObject(CombatHudMissileField?.GetValue(CombatHUD.i)), alpha);
                ApplyAlphaToHudGroup(ExtractGameObject(CombatHudBombingField?.GetValue(CombatHUD.i)), alpha);
                ApplyAlphaToHudGroup(CombatHUD.i.targetDesignator != null ? CombatHUD.i.targetDesignator.gameObject : null, alpha);
                ApplyAlphaToHudGroup(ExtractGameObject(CombatHudTargetArrowField?.GetValue(CombatHUD.i)), alpha);
            }

            if (hudCenter != null)
            {
                if (!hasHudOrigPos || cachedHudCenter != hudCenter)
                {
                    cachedHudCenter = hudCenter;
                    cachedHudCenterOrigPos = cachedHudCenter.localPosition;
                    hasHudOrigPos = true;
                }
                if (jitterScale > 0.01f)
                {
                    cachedHudCenter.localPosition = cachedHudCenterOrigPos + new Vector3(
                        Mathf.Sin(t * 97f) * jitterScale,
                        Mathf.Cos(t * 143f) * jitterScale,
                        0f);
                }
                else
                {
                    cachedHudCenter.localPosition = cachedHudCenterOrigPos;
                }
            }

            hudOverridesActive = true;
        }

        private void ApplyAlphaToHudGroup(GameObject go, float alpha)
        {
            if (go == null) return;
            if (!hudGroups.TryGetValue(go, out var entry) || entry.cg == null)
            {
                CanvasGroup existing = go.GetComponent<CanvasGroup>();
                bool added = existing == null;
                if (added) existing = go.AddComponent<CanvasGroup>();
                entry = (existing, added);
                hudGroups[go] = entry;
            }
            entry.cg.alpha = alpha;
        }

        private void RestoreHudOverrides()
        {
            foreach (var kvp in hudGroups)
            {
                if (kvp.Value.cg != null)
                {
                    kvp.Value.cg.alpha = 1f;
                    if (kvp.Value.added) Destroy(kvp.Value.cg);
                }
            }
            hudGroups.Clear();

            if (hasHudOrigPos && cachedHudCenter != null)
            {
                cachedHudCenter.localPosition = cachedHudCenterOrigPos;
            }
            hasHudOrigPos = false;
            hudOverridesActive = false;
        }

        /// <summary>
        /// Computes true signed 3D proper (felt) G-force vector inside <paramref name="refTr"/>'s local frame.
        /// Note: In Nuclear Option, <c>aircraft.accel</c> is ALREADY divided by 9.81 (in G units), representing
        /// kinematic acceleration (dv/dt)/g0. Subtracting Physics.gravity/9.81 yields exact accelerometer felt Gs:
        /// upright 1G = (0, +1, 0), 0G freefall = (0, 0, 0), inverted 1G = (0, -1, 0), +6G turn = (0, +6, 0).
        /// </summary>
        private Vector3 ComputeCockpitFeltLocalG(Transform refTr)
        {
            if (aircraft == null) return Vector3.up;
            Transform basis = refTr != null ? refTr : aircraft.transform;
            Vector3 coordAccelG = aircraft.accel;
            float mag = coordAccelG.magnitude;
            if (mag > 16f) coordAccelG *= (16f / mag); // Guard against floating-origin or spawn spikes
            Vector3 properWorldG = coordAccelG - (Physics.gravity / 9.81f);
            return basis.InverseTransformDirection(properWorldG);
        }

        private void PlayCharmClink(float intensity01)
        {
            if (intensity01 <= 0.08f || Time.time < nextCharmClinkTime) return;
            AudioClip clip = F4CockpitDamageAssets.GetOrCreateCharmClinkClip();
            if (clip == null) return;

            nextCharmClinkTime = Time.time + UnityEngine.Random.Range(0.28f, 0.45f);
            if (charmClinkSource == null)
            {
                GameObject go = new GameObject("F4E_CharmClinkAudio");
                go.transform.SetParent(mirrorCharmAnchor != null ? mirrorCharmAnchor : transform, false);
                charmClinkSource = go.AddComponent<AudioSource>();
                charmClinkSource.spatialBlend = 0f;
                charmClinkSource.playOnAwake = false;
                charmClinkSource.loop = false;
                if (SoundManager.i != null && SoundManager.i.EffectsMixer != null)
                    charmClinkSource.outputAudioMixerGroup = SoundManager.i.EffectsMixer;
            }
            charmClinkSource.pitch = UnityEngine.Random.Range(0.92f, 1.10f);
            charmClinkSource.PlayOneShot(clip, Mathf.Lerp(0.055f, 0.17f, Mathf.Clamp01(intensity01)));
        }

        private void KickMirrorCharm(float strength, float snapDir)
        {
            float s = Mathf.Clamp01(strength);
            float dir = Mathf.Abs(snapDir) > 0.1f ? Mathf.Sign(snapDir) : 1f;
            charmVel3D1 += new Vector3(dir * Mathf.Lerp(2.4f, 5.8f, s), Mathf.Lerp(0.9f, 2.5f, s), Mathf.Lerp(-2.2f, -4.8f, s));
            charmVel3D2 += new Vector3(-dir * Mathf.Lerp(2.8f, 6.4f, s), Mathf.Lerp(1.1f, 2.9f, s), Mathf.Lerp(-2.6f, -5.5f, s));
            charmYawVel1 += dir * Mathf.Lerp(110f, 240f, s);
            charmYawVel2 -= dir * Mathf.Lerp(130f, 280f, s);
            PlayCharmClink(Mathf.Max(0.45f, s));
        }

        private void UpdateMirrorCharm(bool isPlayer, bool isCockpit, float dt)
        {
            if (mirrorCharmAnchor == null || mirrorCharmPivot1 == null || aircraft == null) return;

            bool charmEnabled = Plugin.EnableCockpitCharm == null || Plugin.EnableCockpitCharm.Value;
            if (mirrorCharmAnchor.gameObject.activeSelf != charmEnabled)
                mirrorCharmAnchor.gameObject.SetActive(charmEnabled);
            if (!charmEnabled) return;

            if (lastCharmConfigVersion != F4CockpitDamageAssets.MirrorCharmConfigVersion)
            {
                lastCharmConfigVersion = F4CockpitDamageAssets.MirrorCharmConfigVersion;
                F4CockpitDamageAssets.EnsureMirrorCharmTexturesUpToDateIfCreated();
            }

            if (!isPlayer || !isCockpit || GameplayUI.GameIsPaused || Time.timeScale < 0.05f)
            {
                if (!isPlayer && mirrorCharmPivot1.localRotation != Quaternion.identity)
                {
                    mirrorCharmPivot1.localRotation = Quaternion.identity;
                    if (mirrorCharmPivot2 != null) mirrorCharmPivot2.localRotation = Quaternion.identity;
                }
                charmKinematicsValid = false;
                return;
            }

            float stepDt = Mathf.Clamp(dt, 0.001f, 0.04f);

            // 1. True 3D proper felt acceleration (in G units) inside the mirror anchor's frame:
            //    Fixes the 9.81x unit mismatch — now afterburner surge, braking/traps, sideslip,
            //    coordinated high-G turns, 0G pushovers, and inverted/negative-G all drive full physical motion!
            Vector3 feltLocalG = ComputeCockpitFeltLocalG(mirrorCharmAnchor);
            Vector3 rawApparentG = -feltLocalG; // Upright 1G -> (0, -1, 0); Inverted 1G -> (0, +1, 0); 0G -> (0, 0, 0)

            // 2. Smooth angular inertia (roll/pitch/yaw sway) + mild centrifugal lift without FixedUpdate/LateUpdate 1/dt spikes
            Vector3 angVelLocal = Vector3.zero;
            Vector3 rotApparentG = Vector3.zero;
            Rigidbody crb = aircraft.CockpitRB() ?? aircraft.rb;
            if (crb != null)
            {
                angVelLocal = mirrorCharmAnchor.InverseTransformDirection(crb.angularVelocity);
                if (charmKinematicsValid)
                {
                    // Exponentially lagged angular velocity derivative eliminates framerate-dependent stairstep spikes!
                    Vector3 angAccLocal = (angVelLocal - prevCharmAngVelLocal) * 6.5f;
                    float accMag = angAccLocal.magnitude;
                    if (accMag > 14f) angAccLocal *= (14f / accMag);

                    // Restrained lever arm so rolls/pitches add natural weighted sway instead of wild whipping
                    Vector3 leverArm = new Vector3(0.03f, 0.14f, 0.12f);
                    Vector3 tangential = Vector3.Cross(angAccLocal, leverArm);
                    Vector3 centripetal = Vector3.Cross(angVelLocal, Vector3.Cross(angVelLocal, leverArm));
                    rotApparentG = -(tangential + centripetal) / 9.81f;
                    prevCharmAngVelLocal = Vector3.Lerp(prevCharmAngVelLocal, angVelLocal, 1f - Mathf.Exp(-10f * stepDt));
                }
                else
                {
                    prevCharmAngVelLocal = angVelLocal;
                    charmKinematicsValid = true;
                }
            }

            Vector3 combinedApparentG = rawApparentG + rotApparentG;
            // Smooth ~90ms low-pass eliminates ConfigurableJoint / FixedUpdate jitter while keeping crisp G response
            float smoothAlpha = 1f - Mathf.Exp(-11f * stepDt);
            filteredCharmApparentG = Vector3.Lerp(filteredCharmApparentG, combinedApparentG, smoothAlpha);

            float gMag = feltLocalG.magnitude;
            float t = Time.time;

            // 3. Subtle engine hum, realistic high-G shudder, and open-canopy airflow (calm & steady in normal cruise!)
            if (cachedFlightBehaviour == null) cachedFlightBehaviour = aircraft.GetComponent<F4PhantomFlightBehaviour>();
            bool frontOpenOrJettisoned = cachedFlightBehaviour != null && cachedFlightBehaviour.IsFrontCanopyOpenOrJettisoned;
            bool rearOnlyJettisoned = cachedFlightBehaviour != null && cachedFlightBehaviour.IsRearCanopyJettisoned && !frontOpenOrJettisoned;
            float airspeed = aircraft.speed;

            float windBlastG = frontOpenOrJettisoned ? Mathf.Clamp(airspeed * airspeed * 0.00010f, 0f, 2.2f) : 0f;
            float highGBuffet = Mathf.Clamp01((gMag - 4.0f) / 4.0f) * 0.18f;
            float transonicBuffet = (airspeed > 320f && aircraft.radarAlt < 800f) ? 0.045f : 0f;
            float vibG = (frontOpenOrJettisoned ? Mathf.Clamp(airspeed * 0.0035f, 0f, 0.55f) : Mathf.Clamp(airspeed * 0.00010f, 0.006f, 0.024f))
                       + (rearOnlyJettisoned ? Mathf.Clamp(airspeed * 0.0009f, 0f, 0.14f) : 0f)
                       + highGBuffet + transonicBuffet + HitBrownout01 * 0.55f;

            Vector3 vib1 = new Vector3(
                Mathf.Sin(t * 14.3f) * 0.65f + Mathf.Cos(t * 23.1f) * 0.35f,
                Mathf.Sin(t * 17.7f) * 0.35f,
                Mathf.Cos(t * 16.4f) * 0.65f + Mathf.Sin(t * 26.3f) * 0.35f) * vibG;
            Vector3 vib2 = new Vector3(
                Mathf.Cos(t * 15.9f + 1.2f) * 0.65f + Mathf.Sin(t * 27.7f) * 0.35f,
                Mathf.Cos(t * 19.3f + 0.6f) * 0.35f,
                Mathf.Sin(t * 18.8f + 0.9f) * 0.65f + Mathf.Cos(t * 24.9f) * 0.35f) * (vibG * 1.08f);

            // Gentle static rest spread at 1G (fades cleanly to zero in 0G/negative-G so charms float freely!)
            float restBiasScale = Mathf.Clamp01((-filteredCharmApparentG.y) * 0.85f);
            Vector3 f1Mps2 = (filteredCharmApparentG + new Vector3(-0.105f * restBiasScale, 0f, -windBlastG) + vib1) * 9.81f;
            Vector3 f2Mps2 = (filteredCharmApparentG + new Vector3( 0.115f * restBiasScale, 0f, -windBlastG * 1.12f) + vib2) * 9.81f;

            // 4. Sub-stepped True 3D Spherical Pendulum Solver (well-damped, weighty, zero gimbal lock at 0G / -G / inverted!)
            void StepSphericalCharm(
                ref Vector3 dir, ref Vector3 vel,
                ref float twistDeg, ref float twistVelDeg,
                Vector3 forceMps2, float effLenM, float dragBase, float sideHintX, float subDt)
            {
                if (dir.sqrMagnitude < 0.01f) dir = Vector3.down;
                else dir.Normalize();

                float fMagG = forceMps2.magnitude / 9.81f;
                Vector3 accTan = (forceMps2 - dir * Vector3.Dot(forceMps2, dir)) / effLenM;

                // Realistic metal bead-chain friction: gentle drift in 0G, crisp weighted settle under positive G
                float damp = Mathf.Lerp(dragBase * 0.60f, dragBase * 1.48f, Mathf.Clamp01(fMagG / 4.0f));
                vel = (vel + accTan * subDt) * Mathf.Exp(-damp * subDt);
                float vMag = vel.magnitude;
                if (vMag > 10.5f) vel *= (10.5f / vMag);

                dir = (dir + vel * subDt).normalized;
                vel -= dir * Vector3.Dot(vel, dir);

                // Anti-clipping boundary 1: Forward windscreen/bow clearance (+Z)
                const float maxForwardZ = 0.60f;
                if (dir.z > maxForwardZ)
                {
                    dir.z = maxForwardZ;
                    dir.Normalize();
                    if (vel.z > 0f)
                    {
                        float hitSpd = vel.z;
                        vel.z = -vel.z * 0.12f;
                        twistVelDeg += (sideHintX >= 0f ? 1f : -1f) * hitSpd * 14f;
                    }
                    vel -= dir * Vector3.Dot(vel, dir);
                }

                // Anti-clipping boundary 2: Overhead center-mirror housing & canopy arch
                if (dir.y > 0.14f)
                {
                    float lift01 = Mathf.Clamp01((dir.y - 0.14f) / 0.55f);
                    float reqAftZ = -0.24f * lift01;
                    if (dir.z > reqAftZ && dir.x < 0.42f)
                    {
                        dir.z = Mathf.Lerp(dir.z, reqAftZ, 0.45f);
                        dir.x += sideHintX * 0.03f * lift01;
                        dir.Normalize();
                        if (vel.z > 0f) vel.z *= -0.10f;
                        vel -= dir * Vector3.Dot(vel, dir);
                    }
                }

                // Upper canopy arch / mirror rim stop (keeps dot(down, dir) >= -0.86 so FromToRotation never flips!)
                const float maxUpY = 0.86f;
                if (dir.y > maxUpY)
                {
                    dir.y = maxUpY;
                    if (dir.x * dir.x + dir.z * dir.z < 0.04f)
                    {
                        dir.z = -0.45f;
                        dir.x = sideHintX * 0.22f;
                    }
                    dir.Normalize();
                    if (vel.y > 0f)
                    {
                        float hitSpd = vel.y;
                        vel.y = -vel.y * 0.12f;
                        twistVelDeg += (sideHintX >= 0f ? -1f : 1f) * hitSpd * 18f;
                    }
                    vel -= dir * Vector3.Dot(vel, dir);
                }

                // Restrained bead-chain axial twist: subtle natural rotation without wildly spinning the Polaroid photo
                float swayTorque = (vel.x * dir.z - vel.z * dir.x) * 42f;
                float gyroTorque = (-angVelLocal.y * 14f + angVelLocal.z * sideHintX * 10f);
                float chainTension = Mathf.Clamp01(fMagG * 0.90f);
                float twistK = Mathf.Lerp(10.0f, 30.0f, chainTension);
                float twistDamp = Mathf.Lerp(3.2f, 6.8f, chainTension);
                float twistAcc = swayTorque + gyroTorque - twistDeg * twistK - twistVelDeg * twistDamp;
                twistVelDeg = Mathf.Clamp(twistVelDeg + twistAcc * subDt, -220f, 220f);
                float maxTwist = Mathf.Lerp(110f, 55f, chainTension);
                twistDeg = Mathf.Clamp(twistDeg + twistVelDeg * subDt, -maxTwist, maxTwist);
            }

            const int substeps = 2;
            float subDt = stepDt / substeps;
            Vector3 piv1Pos = mirrorCharmPivot1.localPosition;
            Vector3 piv2Pos = mirrorCharmPivot2 != null ? mirrorCharmPivot2.localPosition : piv1Pos + new Vector3(0.0064f, 0f, 0f);

            for (int s = 0; s < substeps; s++)
            {
                StepSphericalCharm(ref charmDir1, ref charmVel3D1, ref charmYaw1, ref charmYawVel1, f1Mps2, 0.175f, 4.6f, -1f, subDt);
                if (mirrorCharmPivot2 != null)
                {
                    StepSphericalCharm(ref charmDir2, ref charmVel3D2, ref charmYaw2, ref charmYawVel2, f2Mps2, 0.148f, 4.2f, 1f, subDt);

                    // 5. Soft 3D Dog-Tag <-> Brass-Locket Separation + Subtle Metallic Clink on Sharp Maneuvers
                    const float len1 = 0.0258f;
                    const float len2 = 0.0214f;
                    Vector3 p1 = piv1Pos + charmDir1 * len1;
                    Vector3 p2 = piv2Pos + charmDir2 * len2;
                    Vector3 sep = p2 - p1;
                    float dist = sep.magnitude;
                    const float minSep = 0.0110f;
                    if (dist < minSep && dist > 1e-5f)
                    {
                        Vector3 n = sep / dist;
                        float pen = minSep - dist;
                        charmDir1 = (charmDir1 - n * (pen * 0.56f / len1)).normalized;
                        charmDir2 = (charmDir2 + n * (pen * 0.44f / len2)).normalized;

                        Vector3 v1Tip = charmVel3D1 * len1;
                        Vector3 v2Tip = charmVel3D2 * len2;
                        float closing = Vector3.Dot(v2Tip - v1Tip, n);
                        if (closing < -0.025f)
                        {
                            float j = -(1f + 0.22f) * closing;
                            charmVel3D1 -= n * (j * 0.56f / len1);
                            charmVel3D2 += n * (j * 0.44f / len2);
                            charmVel3D1 -= charmDir1 * Vector3.Dot(charmVel3D1, charmDir1);
                            charmVel3D2 -= charmDir2 * Vector3.Dot(charmVel3D2, charmDir2);

                            float clinkSpeed = -closing;
                            charmYawVel1 += clinkSpeed * 140f;
                            charmYawVel2 -= clinkSpeed * 120f;
                            if (clinkSpeed > 0.14f)
                            {
                                PlayCharmClink(Mathf.Clamp01((clinkSpeed - 0.13f) * 3.0f));
                            }
                        }
                    }
                }
            }

            // 6. Apply zero-gimbal-lock Swing * Twist rotation to both pivots
            mirrorCharmPivot1.localRotation = Quaternion.FromToRotation(Vector3.down, charmDir1) * Quaternion.AngleAxis(charmYaw1, Vector3.down);
            if (mirrorCharmPivot2 != null)
            {
                mirrorCharmPivot2.localRotation = Quaternion.FromToRotation(Vector3.down, charmDir2) * Quaternion.AngleAxis(charmYaw2, Vector3.down);
            }
        }

        internal void TriggerBlastShockwave(float strength, float hitSideX = 0f, bool isCockpitDirect = false, bool allowEarRing = false)
        {
            if (aircraft == null || aircraft.disabled) return;
            bool isPlayer = CombatHUD.i != null && CombatHUD.i.aircraft == aircraft;
            if (!isPlayer) return;

            float s = Mathf.Clamp01(strength);
            bool isCockpit = CameraStateManager.cameraMode == CameraMode.cockpit;
            float now = Time.time;

            // Directional head-snap away from blast side (alternate random direction for center/direct hits)
            float snapDir = Mathf.Abs(hitSideX) >= 0.25f
                ? -Mathf.Sign(hitSideX)
                : ((hitSerial & 1) == 0 ? 1f : -1f);

            if (isCockpit)
            {
                KickMirrorCharm(s, snapDir);
                shockPanVel += snapDir * Mathf.Lerp(95f, 210f, s);
                shockTiltVel += Mathf.Lerp(-60f, -130f, s) * ((hitSerial % 3 == 0) ? 0.6f : 1.0f);
                shockFovVel += Mathf.Lerp(55f, 115f, s);

                visorJoltVel += new Vector2(snapDir * Mathf.Lerp(190f, 420f, s), Mathf.Lerp(-240f, -480f, s));
                visorJoltRollVel += -snapDir * Mathf.Lerp(26f, 62f, s);

                if (CameraStateManager.i != null)
                {
                    try
                    {
                        var cockState = CameraStateManager.i.currentState as CameraCockpitState;
                        if (cockState != null)
                        {
                            cockState.AddShake(0.55f + s * 1.40f, 0.45f + s * 1.15f);
                            if (CamRelVelField != null)
                            {
                                Vector3 curVel = (Vector3)CamRelVelField.GetValue(cockState);
                                Vector3 impulse = new Vector3(
                                    snapDir * (0.45f + s * 0.95f),
                                    -0.30f - s * 0.65f,
                                    -0.35f - s * 0.70f);
                                CamRelVelField.SetValue(cockState, curVel + impulse);
                            }
                        }
                    }
                    catch { }
                }
            }

            concussionFlashDur = Mathf.Lerp(0.24f, 0.60f, s);
            concussionFlashTimer = Mathf.Max(concussionFlashTimer, concussionFlashDur * (allowEarRing ? 1.0f : (isCockpitDirect ? 0.68f : 0.48f)));

            // Only hard hits / severe blasts trigger a single non-stacking ear-ring & deep concussion muffle
            bool ringActiveNow = earRingTimer > 0.01f || (earRingAudioSrc != null && earRingAudioSrc.isPlaying);
            if (allowEarRing && isCockpit && !ringActiveNow && now >= nextEarRingAllowedTime)
            {
                float ringDur = Mathf.Lerp(3.60f, 4.60f, s);
                earRingMaxDur = ringDur;
                earRingTimer = ringDur;
                earRingPeak01 = isCockpitDirect ? Mathf.Lerp(0.55f, 0.85f, s) : Mathf.Lerp(0.42f, 0.72f, s);
                curMuffle01 = Mathf.Max(curMuffle01, isCockpitDirect ? Mathf.Lerp(0.82f, 1.00f, s) : Mathf.Lerp(0.68f, 0.94f, s));
                earRingPendingPlay = true;
                earRingPaused = false;
                nextEarRingAllowedTime = now + ringDur + 8.0f;
            }

            if ((allowEarRing || s >= 0.42f) && now - lastBlastShockTime >= 0.18f)
            {
                lastBlastShockTime = now;
                if (isCockpit)
                {
                    try
                    {
                        AudioClip boom = F4CockpitDamageAssets.GetOrCreateBlastShockwaveClip();
                        if (boom != null)
                        {
                            GameObject go = new GameObject("F4E_BlastShockAudio");
                            go.transform.position = aircraft.cockpitViewPoint != null
                                ? aircraft.cockpitViewPoint.position
                                : aircraft.transform.position;
                            AudioSource src = go.AddComponent<AudioSource>();
                            if (SoundManager.i != null)
                                src.outputAudioMixerGroup = SoundManager.i.HeavyEffectsMixer ?? SoundManager.i.EffectsMixer;
                            src.spatialBlend = 0f;
                            src.volume = Mathf.Lerp(0.42f, 0.92f, s);
                            src.pitch = UnityEngine.Random.Range(0.90f, 1.06f);
                            src.clip = boom;
                            src.Play();
                            Destroy(go, boom.length + 0.25f);
                        }
                    }
                    catch { }
                }
            }
        }

        private void ClearAppliedCameraShock()
        {
            if (shockCameraRef != null &&
                (Mathf.Abs(appliedShockPan) > 0.0001f || Mathf.Abs(appliedShockTilt) > 0.0001f || Mathf.Abs(appliedShockFov) > 0.0001f))
            {
                try
                {
                    if (CamPanField != null)
                    {
                        float p = (float)CamPanField.GetValue(shockCameraRef);
                        CamPanField.SetValue(shockCameraRef, Mathf.Clamp(p - appliedShockPan, -165f, 165f));
                    }
                    if (CamTiltField != null)
                    {
                        float ti = (float)CamTiltField.GetValue(shockCameraRef);
                        CamTiltField.SetValue(shockCameraRef, Mathf.Clamp(ti - appliedShockTilt, -65f, 65f));
                    }
                    if (CamFovAdjField != null)
                    {
                        float f = (float)CamFovAdjField.GetValue(shockCameraRef);
                        CamFovAdjField.SetValue(shockCameraRef, f - appliedShockFov);
                    }
                }
                catch { }
            }
            appliedShockPan = 0f;
            appliedShockTilt = 0f;
            appliedShockFov = 0f;
            shockCameraRef = null;
        }

        private void RestoreAudioFilter()
        {
            if (!audioFilterModified) return;
            audioFilterModified = false;
            try
            {
                bool inCockpit = CameraStateManager.cameraMode == CameraMode.cockpit;
                AudioMixerVolume.SetEffectsAudioFilterStrength(inCockpit ? 8000f : 22000f, inCockpit ? 0.7f : 1.0f);
                AudioMixerVolume.SetMasterAudioFilterStrength(22000f);
            }
            catch { }
        }

        private void UpdateBlastShockwaveAndVisor(bool isPlayer, bool isCockpit, float dt)
        {
            bool paused = GameplayUI.GameIsPaused || Time.timeScale < 0.05f;
            bool frontEjected = aircraft != null && aircraft.pilots != null && aircraft.pilots.Length > 0 &&
                                aircraft.pilots[0] != null && aircraft.pilots[0].ejected;

            if (!isPlayer || !isCockpit || aircraft == null || aircraft.disabled || frontEjected || paused)
            {
                ClearAppliedCameraShock();
                if (earRingAudioSrc != null && earRingAudioSrc.isPlaying)
                {
                    earRingAudioSrc.Pause();
                    earRingPaused = true;
                }
                if (!paused) RestoreAudioFilter();
                if (fpVisorCanvasGo != null && fpVisorCanvasGo.activeSelf) fpVisorCanvasGo.SetActive(false);

                // Continue decaying timers smoothly when flying externally or unpaused so shock doesn't stay frozen
                if (!paused && dt > 0f)
                {
                    if (concussionFlashTimer > 0f) concussionFlashTimer = Mathf.Max(0f, concussionFlashTimer - dt);
                    if (earRingTimer > 0f)
                    {
                        earRingTimer = Mathf.Max(0f, earRingTimer - dt);
                        if (earRingTimer <= 0f)
                        {
                            earRingPeak01 = 0f;
                            earRingPendingPlay = false;
                            earRingPaused = false;
                            if (earRingAudioSrc != null) earRingAudioSrc.Stop();
                        }
                    }
                    curMuffle01 = Mathf.Max(0f, curMuffle01 - dt * 0.55f);
                }
                return;
            }

            float stepDt = Mathf.Clamp(dt, 0.001f, 0.04f);

            // 1. Head-Snap Recoil & FOV Concussion Spring (differential update leaves mouse/TrackIR aim untouched)
            const float headOmega = 14.5f;
            const float headZeta = 0.62f;

            void StepSpring(ref float pos, ref float vel, float omega, float zeta, float limit)
            {
                float acc = (-pos) * (omega * omega) - vel * (2f * zeta * omega);
                vel += acc * stepDt;
                pos = Mathf.Clamp(pos + vel * stepDt, -limit, limit);
                if (Mathf.Abs(pos) < 0.015f && Mathf.Abs(vel) < 0.05f) { pos = 0f; vel = 0f; }
            }

            StepSpring(ref shockPan, ref shockPanVel, headOmega, headZeta, 18f);
            StepSpring(ref shockTilt, ref shockTiltVel, headOmega, headZeta, 12f);
            StepSpring(ref shockFov, ref shockFovVel, 16f, 0.72f, 9f);

            var cockState = CameraStateManager.i != null ? (CameraStateManager.i.currentState as CameraCockpitState) : null;
            if (cockState != null)
            {
                if (shockCameraRef != cockState)
                {
                    ClearAppliedCameraShock();
                    shockCameraRef = cockState;
                }
                try
                {
                    if (CamPanField != null && (Mathf.Abs(shockPan) > 0f || Mathf.Abs(appliedShockPan) > 0f))
                    {
                        float curPan = (float)CamPanField.GetValue(cockState);
                        // Detect if camera view was freshly centered so we don't pull it backward
                        if (Mathf.Abs(appliedShockPan) > 0.1f && Mathf.Abs(curPan) < 0.001f)
                            appliedShockPan = 0f;
                        float newPan = Mathf.Clamp(curPan + (shockPan - appliedShockPan), -165f, 165f);
                        CamPanField.SetValue(cockState, newPan);
                        appliedShockPan = shockPan;
                    }
                    if (CamTiltField != null && (Mathf.Abs(shockTilt) > 0f || Mathf.Abs(appliedShockTilt) > 0f))
                    {
                        float curTilt = (float)CamTiltField.GetValue(cockState);
                        if (Mathf.Abs(appliedShockTilt) > 0.1f && Mathf.Abs(curTilt) < 0.001f)
                            appliedShockTilt = 0f;
                        float newTilt = Mathf.Clamp(curTilt + (shockTilt - appliedShockTilt), -65f, 65f);
                        CamTiltField.SetValue(cockState, newTilt);
                        appliedShockTilt = shockTilt;
                    }
                    if (CamFovAdjField != null && (Mathf.Abs(shockFov) > 0f || Mathf.Abs(appliedShockFov) > 0f))
                    {
                        float curFov = (float)CamFovAdjField.GetValue(cockState);
                        CamFovAdjField.SetValue(cockState, curFov + (shockFov - appliedShockFov));
                        appliedShockFov = shockFov;
                    }
                }
                catch { }
            }

            // 2. Ear-Ringing Tinnitus (single non-looping decay) & Temporary Audio Muffling
            if (concussionFlashTimer > 0f) concussionFlashTimer = Mathf.Max(0f, concussionFlashTimer - dt);
            if (earRingTimer > 0f)
            {
                earRingTimer = Mathf.Max(0f, earRingTimer - dt);
                if (earRingTimer <= 0f)
                {
                    earRingPeak01 = 0f;
                    earRingPendingPlay = false;
                }
            }

            float ringProgress = (earRingMaxDur > 0.01f && earRingTimer > 0f)
                ? Mathf.Clamp01(earRingTimer / earRingMaxDur)
                : 0f;
            float ring01 = earRingPeak01 * ringProgress;

            float bloodPulse = BloodSeverity01 > 0.35f ? (0.5f + 0.5f * Mathf.Sin(Time.time * 7.8f)) : 0f;
            float muffleDecay = ring01 > 0.14f ? 0.22f : 0.56f;
            curMuffle01 = Mathf.Max(0f, curMuffle01 - dt * muffleDecay);
            float effectiveMuffle = Mathf.Clamp01(curMuffle01);

            if (ring01 > 0.008f)
            {
                if (earRingAudioSrc == null)
                {
                    GameObject ringGo = new GameObject("F4E_EarRingAudio");
                    ringGo.transform.SetParent(transform, false);
                    earRingAudioSrc = ringGo.AddComponent<AudioSource>();
                    earRingAudioSrc.clip = F4CockpitDamageAssets.GetOrCreateEarRingingClip();
                    earRingAudioSrc.loop = false;
                    earRingAudioSrc.spatialBlend = 0f;
                    earRingAudioSrc.outputAudioMixerGroup = null;
                }
                if (earRingAudioSrc != null && earRingAudioSrc.clip != null)
                {
                    // Bypass Master/Effects low-pass mixers so the tinnitus tone cuts clearly over muffled sound
                    earRingAudioSrc.outputAudioMixerGroup = null;
                    earRingAudioSrc.loop = false;
                    if (earRingPendingPlay)
                    {
                        earRingAudioSrc.Stop();
                        earRingAudioSrc.time = 0f;
                        earRingAudioSrc.Play();
                        earRingPendingPlay = false;
                        earRingPaused = false;
                    }
                    else if (earRingPaused)
                    {
                        earRingAudioSrc.UnPause();
                        earRingPaused = false;
                    }

                    if (earRingAudioSrc.isPlaying)
                    {
                        float masterGain = Mathf.Clamp01(PlayerPrefs.GetFloat("MasterVolume", 0.75f) / 0.75f);
                        earRingAudioSrc.volume = Mathf.Clamp01(earRingPeak01 * Mathf.Lerp(0.45f, 1.0f, ringProgress) * 0.40f * masterGain);
                        earRingAudioSrc.pitch = 1.0f + 0.008f * Mathf.Sin(Time.unscaledTime * 2.1f);
                    }
                }
            }
            else
            {
                earRingPendingPlay = false;
                earRingPaused = false;
                if (earRingAudioSrc != null && earRingAudioSrc.isPlaying)
                {
                    earRingAudioSrc.Stop();
                }
            }

            if (effectiveMuffle > 0.015f)
            {
                try
                {
                    // Logarithmic octave sweep across both Effects and Master mixers for unmistakable shellshock muffle
                    float muffleCurve = Mathf.Pow(effectiveMuffle, 0.78f);
                    float effCutoff = Mathf.Exp(Mathf.Lerp(Mathf.Log(8000f), Mathf.Log(180f), muffleCurve));
                    float wetVol = Mathf.Lerp(0.70f, 0.10f, effectiveMuffle);
                    float masterCutoff = Mathf.Exp(Mathf.Lerp(Mathf.Log(22000f), Mathf.Log(220f), muffleCurve));
                    AudioMixerVolume.SetEffectsAudioFilterStrength(effCutoff, wetVol);
                    AudioMixerVolume.SetMasterAudioFilterStrength(masterCutoff);
                    audioFilterModified = true;
                }
                catch { }
            }
            else if (audioFilterModified)
            {
                RestoreAudioFilter();
            }

            // 3. First-Person Cracked/Bloodied Helmet Visor & Concussion Vignette
            bool showCrackedVisor = fpVisorBuilt && (CockpitDamage01 >= 0.20f || BloodSeverity01 >= 0.08f);
            float flashNorm = concussionFlashDur > 0.01f ? Mathf.Clamp01(concussionFlashTimer / concussionFlashDur) : 0f;
            float showTraumaAlpha = Mathf.Max(flashNorm, Mathf.Max(ring01 * 0.65f, BloodSeverity01 > 0.22f ? (BloodSeverity01 - 0.22f) * (0.28f + 0.26f * bloodPulse) : 0f));

            if (!showCrackedVisor && showTraumaAlpha <= 0.008f)
            {
                if (fpVisorCanvasGo != null && fpVisorCanvasGo.activeSelf) fpVisorCanvasGo.SetActive(false);
                return;
            }

            EnsureFirstPersonVisorCanvas();
            if (fpVisorCanvasGo == null) return;
            if (!fpVisorCanvasGo.activeSelf) fpVisorCanvasGo.SetActive(true);

            // Spring visor shift/twist during head snap
            Vector2 vjAcc = (-visorJolt) * 320f - visorJoltVel * 22f;
            visorJoltVel += vjAcc * stepDt;
            visorJolt = Vector2.ClampMagnitude(visorJolt + visorJoltVel * stepDt, 38f);

            float vrAcc = (-visorJoltRoll) * 340f - visorJoltRollVel * 24f;
            visorJoltRollVel += vrAcc * stepDt;
            visorJoltRoll = Mathf.Clamp(visorJoltRoll + visorJoltRollVel * stepDt, -4.5f, 4.5f);

            if (fpVisorRawImg != null)
            {
                if (fpVisorRawImg.enabled != showCrackedVisor) fpVisorRawImg.enabled = showCrackedVisor;
                if (showCrackedVisor && fpVisorImgRect != null)
                {
                    fpVisorImgRect.anchoredPosition = visorJolt;
                    fpVisorImgRect.localRotation = Quaternion.Euler(0f, 0f, visorJoltRoll);
                }
            }

            if (fpConcussionImg != null)
            {
                bool activeConc = showTraumaAlpha > 0.008f;
                if (fpConcussionImg.enabled != activeConc) fpConcussionImg.enabled = activeConc;
                if (activeConc)
                {
                    if (flashNorm > 0.55f)
                    {
                        // Brief warm blast shock flash along outer edge before settling into dark/crimson concussion ring
                        float f = (flashNorm - 0.55f) / 0.45f;
                        fpConcussionImg.color = Color.Lerp(
                            new Color(0.18f, 0.02f, 0.02f, Mathf.Clamp01(showTraumaAlpha * 0.72f)),
                            new Color(1.00f, 0.86f, 0.62f, Mathf.Clamp01(0.55f * f)),
                            f);
                    }
                    else
                    {
                        Color traumaCol = Color.Lerp(
                            new Color(0.03f, 0.01f, 0.02f, 1f),
                            new Color(0.46f, 0.02f, 0.02f, 1f),
                            Mathf.Clamp01(BloodSeverity01 * 0.85f + bloodPulse * 0.30f));
                        traumaCol.a = Mathf.Clamp01(showTraumaAlpha * 0.78f);
                        fpConcussionImg.color = traumaCol;
                    }
                }
            }
        }

        private void OnDisable()
        {
            ClearAppliedCameraShock();
            if (earRingAudioSrc != null && earRingAudioSrc.isPlaying) earRingAudioSrc.Stop();
            RestoreAudioFilter();
            if (fpVisorCanvasGo != null && fpVisorCanvasGo.activeSelf) fpVisorCanvasGo.SetActive(false);
            RestoreHudOverrides();
        }

        private void OnDestroy()
        {
            ClearAppliedCameraShock();
            if (earRingAudioSrc != null && earRingAudioSrc.isPlaying) earRingAudioSrc.Stop();
            RestoreAudioFilter();
            RestoreHudOverrides();

            for (int i = 0; i < panes.Count; i++)
            {
                PaneVisual pv = panes[i];
                if (pv.crackMat != null) Destroy(pv.crackMat);
                if (pv.bloodMat != null) Destroy(pv.bloodMat);
                if (pv.crackTex != null) Destroy(pv.crackTex);
                if (pv.bloodTex != null) Destroy(pv.bloodTex);
            }
            panes.Clear();

            if (mfdDmgMat != null) Destroy(mfdDmgMat);
            if (mfdDmgTex != null) Destroy(mfdDmgTex);
            if (cockpitBloodDecalMat != null) Destroy(cockpitBloodDecalMat);
            if (cockpitBloodDecalTex != null) Destroy(cockpitBloodDecalTex);
            if (rwrCrackMat != null) Destroy(rwrCrackMat);
            if (rwrCrackTex != null) Destroy(rwrCrackTex);
            if (mirrorDmgMat != null) Destroy(mirrorDmgMat);
            if (mirrorDmgTex != null) Destroy(mirrorDmgTex);
            if (gaugeCracksMat != null) Destroy(gaugeCracksMat);
            if (gaugeCracksTex != null) Destroy(gaugeCracksTex);
            if (helmetDmgMat != null) Destroy(helmetDmgMat);
            if (helmetDmgTex != null) Destroy(helmetDmgTex);
            if (helmetDmgMesh != null) Destroy(helmetDmgMesh);
            if (helmetDmgGo != null) Destroy(helmetDmgGo);
            if (fpVisorTex != null) Destroy(fpVisorTex);
            if (fpVisorCanvasGo != null) Destroy(fpVisorCanvasGo);
        }
    }

    // ---- Harmony Damage & Radar Hooks ----

    [HarmonyPatch(typeof(Pilot), nameof(Pilot.ApplyDamage))]
    public static class Patch_Pilot_ApplyDamage
    {
        [HarmonyPostfix]
        public static void Postfix(Pilot __instance, float pierceDamage, float blastDamage, float fireDamage, float impactDamage)
        {
            try
            {
                if (__instance == null || __instance.aircraft == null) return;
                if (!F4Loader.IsF4Aircraft(__instance.aircraft)) return;

                float total = pierceDamage + blastDamage + fireDamage + impactDamage;
                if (total <= 0.1f) return;

                F4CockpitCassetteController.FindOn(__instance.aircraft)?.NotifyDamageHit(
                    __instance.aircraft.cockpit, total, pierceDamage + blastDamage + fireDamage, impactDamage, isPilotHit: true);

                if (Plugin.IsAdvancedDamageEnabled)
                {
                    var dmgCtrl = __instance.aircraft.GetComponent<F4CockpitDamageController>();
                    dmgCtrl?.NotifyDamageHit(__instance.aircraft.cockpit, total, pierceDamage, blastDamage, isPilotHit: true);
                }

                var wsoCtrl = __instance.aircraft.GetComponent<F4WsoVoiceController>();
                bool isFrontPilot = __instance.aircraft.pilots != null &&
                                    __instance.aircraft.pilots.Length > 0 &&
                                    __instance == __instance.aircraft.pilots[0];
                wsoCtrl?.NotifyDamageHit(__instance.aircraft.cockpit, total, fireDamage, isPilotHit: true, isFrontPilotHit: isFrontPilot);
            }
            catch { }
        }
    }

    [HarmonyPatch(typeof(Radar), nameof(Radar.GetRadarRange))]
    public static class Patch_Radar_GetRadarRange_Damage
    {
        [HarmonyPostfix]
        public static void Postfix(Radar __instance, ref float __result)
        {
            try
            {
                if (!Plugin.IsAdvancedDamageEnabled) return;
                Aircraft ac = F4CockpitDamageController.GetRadarAircraft(__instance);
                if (ac == null) return;
                var dmgCtrl = ac.GetComponent<F4CockpitDamageController>();
                if (dmgCtrl != null)
                {
                    __result *= dmgCtrl.RadarRangeMultiplier;
                }
            }
            catch { }
        }
    }

    [HarmonyPatch(typeof(Radar), "TargetSearch")]
    public static class Patch_Radar_TargetSearch_Damage
    {
        [HarmonyPrefix]
        public static bool Prefix(Radar __instance)
        {
            try
            {
                if (!Plugin.IsAdvancedDamageEnabled) return true;
                Aircraft ac = F4CockpitDamageController.GetRadarAircraft(__instance);
                if (ac == null) return true;
                var dmgCtrl = ac.GetComponent<F4CockpitDamageController>();
                if (dmgCtrl != null && dmgCtrl.IsRadarOffline)
                {
                    return false;
                }
            }
            catch { }
            return true;
        }
    }
}
