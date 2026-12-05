using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace F4PhantomMod
{
    public static partial class F4Loader
    {
        // =========================================================================
        // J79-GE-17A 3D INTERNAL COMPRESSOR FAN & INLET GUIDE VANE ASSEMBLY
        // =========================================================================

        private static Texture2D f4J79IntakeAlbedoTex;
        private static Texture2D f4J79IntakeNormalTex;
        private static Texture2D f4J79IntakeEmissiveTex;
        private static Material f4J79CompressorMetalMat;
        private static Mesh f4J79CompressorHousingLeftMesh;
        private static Mesh f4J79CompressorHousingRightMesh;
        private static Mesh f4J79CompressorRotorMesh;

        private const float J79FanRadius = 0.306f;

        private static Vector3 GetJ79CompressorCenter(int sideSign) =>
            new Vector3(sideSign * 0.855f, 0.505f, 0.900f);

        private static Vector3 GetJ79CompressorFwdAxis(int sideSign) =>
            new Vector3(sideSign * 0.080f, -0.012f, 0.9967f).normalized;

        private static void EnsureJ79IntakeTextures()
        {
            if (f4J79IntakeAlbedoTex != null && f4J79IntakeNormalTex != null && f4J79IntakeEmissiveTex != null) return;

            const int w = 512;
            const int h = 512;
            var alb = new Color32[w * h];
            var emit = new Color32[w * h];
            var heights = new float[w * h];

            // Texture layout (vertical V bands):
            // v in [0.50..1.00]: Brushed silver-titanium spinner dome, collar & radial Inlet Guide Vanes (IGVs)
            // v in [0.00..0.50]: u<0.50 = titanium Stage 1 & 2 spinning compressor fan blades, u>=0.50 = matte black plenum/baffle
            for (int y = 0; y < h; y++)
            {
                float v = y / (float)(h - 1);
                for (int x = 0; x < w; x++)
                {
                    float u = x / (float)(w - 1);
                    float fbm = J79ValueNoise(u * 20f, v * 20f, 307u) * 0.55f +
                                J79ValueNoise(u * 56f, v * 56f, 613u) * 0.30f +
                                J79ValueNoise(u * 130f, v * 130f, 881u) * 0.15f;

                    float cr, cg, cb, ht, em;
                    if (v >= 0.50f)
                    {
                        // Brushed silver-titanium spinner bullet cone, collar & radial IGV struts
                        float localV = (v - 0.50f) * 2f;
                        float lathe = 0.5f + 0.5f * Mathf.Sin(localV * 140f);
                        float boltRing = (localV > 0.12f && localV < 0.20f && Mathf.Sin(u * Mathf.PI * 36f) > 0.72f) ? 1f : 0f;
                        float edgeHighlight = Mathf.Lerp(0.90f, 1.08f, localV * 0.55f + lathe * 0.25f + fbm * 0.20f);

                        cr = 0.56f * edgeHighlight;
                        cg = 0.58f * edgeHighlight;
                        cb = 0.61f * edgeHighlight;
                        if (boltRing > 0.5f)
                        {
                            cr *= 0.52f; cg *= 0.52f; cb *= 0.52f;
                        }
                        ht = lathe * 0.25f + fbm * 0.18f - boltRing * 0.35f;
                        em = Mathf.Lerp(0.45f, 0.72f, localV);
                    }
                    else
                    {
                        if (u < 0.50f)
                        {
                            // Brushed titanium Stage 1/2 compressor blades (brighter leading-edge glint for clear spin contrast)
                            float localU = u * 2f;
                            float chordShine = Mathf.Lerp(0.75f, 1.35f, localU);
                            float grain = J79ValueNoise(u * 110f, v * 30f, 733u);
                            cr = 0.34f * chordShine * Mathf.Lerp(0.88f, 1.08f, grain);
                            cg = 0.36f * chordShine * Mathf.Lerp(0.88f, 1.08f, grain);
                            cb = 0.39f * chordShine * Mathf.Lerp(0.88f, 1.08f, grain);
                            ht = grain * 0.25f + localU * 0.20f;
                            em = Mathf.Lerp(0.32f, 0.68f, localU);
                        }
                        else
                        {
                            // Matte soot/anodized black intake compressor plenum & seal baffle (seals out sky cleanly)
                            cr = 0.040f + fbm * 0.012f;
                            cg = 0.042f + fbm * 0.012f;
                            cb = 0.046f + fbm * 0.012f;
                            ht = fbm * 0.08f;
                            em = 0f;
                        }
                    }

                    int idx = y * w + x;
                    alb[idx] = new Color32(
                        (byte)Mathf.Clamp(Mathf.RoundToInt(cr * 255f), 0, 255),
                        (byte)Mathf.Clamp(Mathf.RoundToInt(cg * 255f), 0, 255),
                        (byte)Mathf.Clamp(Mathf.RoundToInt(cb * 255f), 0, 255),
                        255);
                    byte eb = (byte)Mathf.Clamp(Mathf.RoundToInt(em * 255f), 0, 255);
                    emit[idx] = new Color32(eb, eb, eb, 255);
                    heights[idx] = ht;
                }
            }

            f4J79IntakeAlbedoTex = new Texture2D(w, h, TextureFormat.RGBA32, true, false)
            {
                name = "F4E_J79_Intake_Tex",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            f4J79IntakeAlbedoTex.SetPixels32(alb);
            f4J79IntakeAlbedoTex.Apply(true, true);

            f4J79IntakeEmissiveTex = new Texture2D(w, h, TextureFormat.RGBA32, true, false)
            {
                name = "F4E_J79_Intake_EmitMask",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            f4J79IntakeEmissiveTex.SetPixels32(emit);
            f4J79IntakeEmissiveTex.Apply(true, true);

            var nrm = new Color32[w * h];
            const float strength = 2.0f;
            for (int y = 0; y < h; y++)
            {
                int ym = Mathf.Max(0, y - 1);
                int yp = Mathf.Min(h - 1, y + 1);
                for (int x = 0; x < w; x++)
                {
                    int xm = Mathf.Max(0, x - 1);
                    int xp = Mathf.Min(w - 1, x + 1);
                    float dx = (heights[y * w + xp] - heights[y * w + xm]) * strength;
                    float dy = (heights[yp * w + x] - heights[ym * w + x]) * strength;
                    Vector3 n = new Vector3(-dx, -dy, 1f).normalized;
                    nrm[y * w + x] = new Color32(
                        (byte)Mathf.Clamp(Mathf.RoundToInt((n.x * 0.5f + 0.5f) * 255f), 0, 255),
                        (byte)Mathf.Clamp(Mathf.RoundToInt((n.y * 0.5f + 0.5f) * 255f), 0, 255),
                        (byte)Mathf.Clamp(Mathf.RoundToInt((n.z * 0.5f + 0.5f) * 255f), 0, 255),
                        255);
                }
            }

            f4J79IntakeNormalTex = new Texture2D(w, h, TextureFormat.RGBA32, true, true)
            {
                name = "F4E_J79_Intake_Norm",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            f4J79IntakeNormalTex.SetPixels32(nrm);
            f4J79IntakeNormalTex.Apply(true, true);
        }

        private static void EnsureJ79CompressorMaterial()
        {
            if (f4J79CompressorMetalMat != null) return;
            EnsureJ79IntakeTextures();

            Shader shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            var mat = new Material(shader) { name = "F4E_J79_CompressorMetalMat" };
            mat.mainTexture = f4J79IntakeAlbedoTex;
            if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", f4J79IntakeAlbedoTex);
            if (mat.HasProperty("_MainTex")) mat.SetTexture("_MainTex", f4J79IntakeAlbedoTex);
            if (mat.HasProperty("_BumpMap"))
            {
                mat.EnableKeyword("_NORMALMAP");
                mat.SetTexture("_BumpMap", f4J79IntakeNormalTex);
                if (mat.HasProperty("_BumpScale")) mat.SetFloat("_BumpScale", 1.15f);
            }
            Color baseColor = new Color(0.96f, 0.97f, 1.00f, 1f);
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", baseColor);
            if (mat.HasProperty("_Color")) mat.SetColor("_Color", baseColor);
            if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", 0.82f);
            if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", 0.64f);
            if (mat.HasProperty("_Glossiness")) mat.SetFloat("_Glossiness", 0.64f);
            if (mat.HasProperty("_Cull")) mat.SetInt("_Cull", 0);

            mat.EnableKeyword("_EMISSION");
            mat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
            if (mat.HasProperty("_EmissionMap")) mat.SetTexture("_EmissionMap", f4J79IntakeEmissiveTex);
            if (mat.HasProperty("_EmissionColor")) mat.SetColor("_EmissionColor", new Color(0.038f, 0.040f, 0.044f, 1f));
            f4J79CompressorMetalMat = mat;
        }

        private static Mesh BuildJ79CompressorHousingMesh(int sideSign)
        {
            var mb = new CockpitMeshBuilder();

            Rect uvMetal = new Rect(0.02f, 0.52f, 0.96f, 0.46f);
            Rect uvPlen  = new Rect(0.54f, 0.02f, 0.44f, 0.44f);

            Vector3 fanCenter = GetJ79CompressorCenter(sideSign);
            Vector3 fwdAxis = GetJ79CompressorFwdAxis(sideSign);
            Vector3 rightAxis = Vector3.Cross(Vector3.up, fwdAxis).normalized;
            Vector3 upAxis = Vector3.Cross(fwdAxis, rightAxis).normalized;

            // 1. Machined Compressor Front Frame Case Shroud & Inner Hub Collar
            AddAxisRing(mb, fanCenter + fwdAxis * 0.015f, rightAxis, upAxis, fwdAxis, J79FanRadius - 0.012f, J79FanRadius + 0.008f, 0.042f, 36, uvMetal);
            AddAxisRing(mb, fanCenter + fwdAxis * 0.008f, rightAxis, upAxis, fwdAxis, 0.092f, 0.112f, 0.026f, 24, uvMetal);

            // 2. Pitch-Black Plenum Bulkhead, Rotor Case Sleeve & Matte Tunnel Perimeter Seal Flange
            //    Seals circular fan frame into surrounding dark OBJ tunnel oval so zero sky leaks around casing
            {
                const int segs = 36;
                Vector3 backCtr = fanCenter - fwdAxis * 0.095f;
                for (int s = 0; s < segs; s++)
                {
                    float f0 = s / (float)segs;
                    float f1 = (s + 1) / (float)segs;
                    float a0 = f0 * Mathf.PI * 2f;
                    float a1 = f1 * Mathf.PI * 2f;
                    float ca0 = Mathf.Cos(a0), sa0 = Mathf.Sin(a0);
                    float ca1 = Mathf.Cos(a1), sa1 = Mathf.Sin(a1);
                    Vector3 rDir0 = rightAxis * ca0 + upAxis * sa0;
                    Vector3 rDir1 = rightAxis * ca1 + upAxis * sa1;

                    // Rear bulkhead disk (-0.095m)
                    mb.Tri(
                        backCtr, backCtr + rDir0 * (J79FanRadius + 0.008f), backCtr + rDir1 * (J79FanRadius + 0.008f), fwdAxis,
                        new Vector2(uvPlen.center.x, uvPlen.center.y),
                        new Vector2(uvPlen.xMin, uvPlen.yMax),
                        new Vector2(uvPlen.xMax, uvPlen.yMax));

                    // Inner cylindrical shroud wrapping Stage 1 & 2 blade tips (-0.095m .. -0.005m)
                    float u0 = Mathf.Lerp(uvPlen.xMin, uvPlen.xMax, f0);
                    float u1 = Mathf.Lerp(uvPlen.xMin, uvPlen.xMax, f1);
                    AddQuadUV(mb,
                        fanCenter - fwdAxis * 0.005f + rDir0 * J79FanRadius,
                        fanCenter - fwdAxis * 0.005f + rDir1 * J79FanRadius,
                        backCtr + rDir1 * J79FanRadius,
                        backCtr + rDir0 * J79FanRadius,
                        -(rDir0 + rDir1).normalized, u0, uvPlen.yMin, u1, uvPlen.yMax);

                    // Recessed matte black perimeter seal flange bridging circular case -> OBJ tunnel cross-section
                    Vector3 wallPt0 = new Vector3(sideSign * (0.852f - 0.326f * ca0), 0.506f + 0.468f * sa0, 0.875f);
                    Vector3 wallPt1 = new Vector3(sideSign * (0.852f - 0.326f * ca1), 0.506f + 0.468f * sa1, 0.875f);
                    Vector3 innerPt0 = fanCenter - fwdAxis * 0.004f + rightAxis * (-sideSign * ca0 * J79FanRadius) + upAxis * (sa0 * J79FanRadius);
                    Vector3 innerPt1 = fanCenter - fwdAxis * 0.004f + rightAxis * (-sideSign * ca1 * J79FanRadius) + upAxis * (sa1 * J79FanRadius);
                    AddQuadUV(mb, innerPt0, innerPt1, wallPt1, wallPt0, fwdAxis, u0, uvPlen.yMin, u1, uvPlen.yMax);
                }
            }

            // 3. Central Silver-Titanium Ogive Compressor Nose Spinner Dome (+0.005m .. +0.165m forward of IGVs)
            {
                const int domeRings = 7;
                const int domeSegs = 28;
                const float rBase = 0.106f;
                const float domeLen = 0.160f;
                Vector3 baseCtr = fanCenter + fwdAxis * 0.005f;

                Vector3[][] rings = new Vector3[domeRings + 1][];
                for (int r = 0; r <= domeRings; r++)
                {
                    float t = r / (float)domeRings;
                    float axial = t * domeLen;
                    float rad = r == domeRings ? 0.003f : rBase * Mathf.Sqrt(Mathf.Max(0f, 1f - t * t));
                    rings[r] = new Vector3[domeSegs];
                    for (int s = 0; s < domeSegs; s++)
                    {
                        float a = (s / (float)domeSegs) * Mathf.PI * 2f;
                        rings[r][s] = baseCtr + fwdAxis * axial + (rightAxis * Mathf.Cos(a) + upAxis * Mathf.Sin(a)) * rad;
                    }
                }
                for (int r = 0; r < domeRings; r++)
                {
                    float tv0 = Mathf.Lerp(uvMetal.yMin, uvMetal.yMax, r / (float)domeRings);
                    float tv1 = Mathf.Lerp(uvMetal.yMin, uvMetal.yMax, (r + 1) / (float)domeRings);
                    for (int s = 0; s < domeSegs; s++)
                    {
                        int sn = (s + 1) % domeSegs;
                        float tu0 = Mathf.Lerp(uvMetal.xMin, uvMetal.xMax, s / (float)domeSegs);
                        float tu1 = Mathf.Lerp(uvMetal.xMin, uvMetal.xMax, (s + 1) / (float)domeSegs);
                        Vector3 mid = (rings[r][s] + rings[r][sn] + rings[r + 1][s]) / 3f;
                        Vector3 axMid = baseCtr + fwdAxis * (((r + 0.5f) / domeRings) * domeLen);
                        Vector3 n = ((mid - axMid) + fwdAxis * 0.45f).normalized;
                        AddQuadUV(mb, rings[r][s], rings[r][sn], rings[r + 1][sn], rings[r + 1][s], n, tu0, tv0, tu1, tv1);
                    }
                }
            }

            // 4. 18 Fixed Radial Inlet Guide Vanes (IGVs framing the central spinner dome)
            {
                const int numIGV = 18;
                Vector3 igvCenter = fanCenter + fwdAxis * 0.010f;
                for (int g = 0; g < numIGV; g++)
                {
                    float ang = (g / (float)numIGV) * Mathf.PI * 2f;
                    Vector3 radDir = rightAxis * Mathf.Cos(ang) + upAxis * Mathf.Sin(ang);
                    Vector3 tanDir = -rightAxis * Mathf.Sin(ang) + upAxis * Mathf.Cos(ang);
                    Vector3 chordDir = (fwdAxis * 0.94f + tanDir * 0.34f).normalized;
                    Vector3 thickDir = Vector3.Cross(radDir, chordDir).normalized;

                    mb.Box(
                        igvCenter + radDir * 0.198f,
                        radDir * 0.102f,
                        chordDir * 0.015f,
                        thickDir * 0.0028f,
                        uvMetal);
                }
            }

            Mesh mesh = mb.ToMesh(sideSign < 0 ? "F4E_J79_CompressorHousing_L_Mesh" : "F4E_J79_CompressorHousing_R_Mesh");
            mesh.RecalculateBounds();
            mesh.RecalculateTangents();
            return mesh;
        }

        private static Mesh BuildJ79CompressorRotorMesh()
        {
            // Local rotor space centered at (0, 0, 0), +Z = forward toward intake mouth, spins around local Z axis
            var mb = new CockpitMeshBuilder();
            Rect uvBlade = new Rect(0.02f, 0.02f, 0.46f, 0.44f);
            Rect uvHub   = new Rect(0.02f, 0.52f, 0.96f, 0.46f);

            // Stage 1 rotor hub collar (-0.026m) + 30 wide pitched titanium fan blades
            AddAxisRing(mb, new Vector3(0f, 0f, -0.026f), Vector3.right, Vector3.up, Vector3.forward, 0.090f, 0.108f, 0.026f, 28, uvHub);
            const int stage1Blades = 30;
            for (int b = 0; b < stage1Blades; b++)
            {
                float ang = (b / (float)stage1Blades) * Mathf.PI * 2f;
                Vector3 radDir = new Vector3(Mathf.Cos(ang), Mathf.Sin(ang), 0f);
                Vector3 tanDir = new Vector3(-Mathf.Sin(ang), Mathf.Cos(ang), 0f);
                Vector3 chordDir = (Vector3.forward * 0.78f - tanDir * 0.62f).normalized;
                Vector3 thickDir = Vector3.Cross(radDir, chordDir).normalized;

                mb.Box(
                    new Vector3(0f, 0f, -0.026f) + radDir * 0.196f,
                    radDir * 0.098f,
                    chordDir * 0.022f,
                    thickDir * 0.0024f,
                    uvBlade);
            }

            // Stage 2 counter-indexed compressor rotor (-0.064m, 34 blades for multi-stage depth)
            AddAxisRing(mb, new Vector3(0f, 0f, -0.064f), Vector3.right, Vector3.up, Vector3.forward, 0.088f, 0.112f, 0.024f, 28, uvHub);
            const int stage2Blades = 34;
            for (int b = 0; b < stage2Blades; b++)
            {
                float ang = ((b + 0.5f) / stage2Blades) * Mathf.PI * 2f;
                Vector3 radDir = new Vector3(Mathf.Cos(ang), Mathf.Sin(ang), 0f);
                Vector3 tanDir = new Vector3(-Mathf.Sin(ang), Mathf.Cos(ang), 0f);
                Vector3 chordDir = (Vector3.forward * 0.80f - tanDir * 0.60f).normalized;
                Vector3 thickDir = Vector3.Cross(radDir, chordDir).normalized;

                mb.Box(
                    new Vector3(0f, 0f, -0.064f) + radDir * 0.198f,
                    radDir * 0.096f,
                    chordDir * 0.019f,
                    thickDir * 0.0022f,
                    uvBlade);
            }

            Mesh mesh = mb.ToMesh("F4E_J79_CompressorRotor_Mesh");
            mesh.RecalculateBounds();
            mesh.RecalculateTangents();
            return mesh;
        }

        internal static void AttachJ79IntakeFans(
            int layer,
            Transform intakeZoneL,
            Transform intakeZoneR)
        {
            EnsureJ79CompressorMaterial();

            if (f4J79CompressorHousingLeftMesh == null)  f4J79CompressorHousingLeftMesh  = BuildJ79CompressorHousingMesh(-1);
            if (f4J79CompressorHousingRightMesh == null) f4J79CompressorHousingRightMesh = BuildJ79CompressorHousingMesh(1);
            if (f4J79CompressorRotorMesh == null)        f4J79CompressorRotorMesh        = BuildJ79CompressorRotorMesh();

            void AttachSide(Transform parent, int sideSign, Mesh housingMesh)
            {
                if (parent == null || housingMesh == null) return;
                string suffix = sideSign < 0 ? "L" : "R";
                string housingName = "F4E_J79_CompressorHousing_" + suffix;
                if (parent.Find(housingName) != null) return;

                var housingGo = new GameObject(housingName) { layer = layer };
                housingGo.transform.SetParent(parent, false);
                housingGo.transform.localPosition = Vector3.zero;
                housingGo.transform.localRotation = Quaternion.identity;
                housingGo.transform.localScale = Vector3.one;
                housingGo.AddComponent<MeshFilter>().sharedMesh = housingMesh;
                var housingMr = housingGo.AddComponent<MeshRenderer>();
                housingMr.sharedMaterial = f4J79CompressorMetalMat;
                housingMr.shadowCastingMode = ShadowCastingMode.Off;
                housingMr.receiveShadows = false;

                var mountGo = new GameObject("F4E_J79_FanMount_" + suffix) { layer = layer };
                mountGo.transform.SetParent(housingGo.transform, false);
                mountGo.transform.localPosition = GetJ79CompressorCenter(sideSign);
                mountGo.transform.localRotation = Quaternion.LookRotation(GetJ79CompressorFwdAxis(sideSign), Vector3.up);
                mountGo.transform.localScale = Vector3.one;

                var rotorGo = new GameObject("F4E_J79_CompressorRotor_" + suffix) { layer = layer };
                rotorGo.transform.SetParent(mountGo.transform, false);
                rotorGo.transform.localPosition = Vector3.zero;
                rotorGo.transform.localRotation = Quaternion.identity;
                rotorGo.transform.localScale = Vector3.one;
                rotorGo.AddComponent<MeshFilter>().sharedMesh = f4J79CompressorRotorMesh;
                var rotorMr = rotorGo.AddComponent<MeshRenderer>();
                rotorMr.sharedMaterial = f4J79CompressorMetalMat;
                rotorMr.shadowCastingMode = ShadowCastingMode.Off;
                rotorMr.receiveShadows = false;
            }

            AttachSide(intakeZoneL, -1, f4J79CompressorHousingLeftMesh);
            AttachSide(intakeZoneR, 1, f4J79CompressorHousingRightMesh);
        }
    }
}
