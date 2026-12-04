using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace F4PhantomMod
{
    public static partial class F4Loader
    {
        // =========================================================================
        // J79-GE-17A 3D EXHAUST INTERIOR (TURBINE, CONE, FLAMEHOLDER, LINER & FLAPS)
        // =========================================================================

        private static Texture2D f4J79ExhaustAlbedoTex;
        private static Texture2D f4J79ExhaustNormalTex;
        private static Texture2D f4J79ExhaustEmissiveTex;
        private static Material f4J79LinerMat;
        private static Material f4J79HardwareMat;
        private static Mesh f4J79FixedInteriorLeftMesh;
        private static Mesh f4J79FixedInteriorRightMesh;
        private static Mesh f4J79InnerPetalsLeftMesh;
        private static Mesh f4J79InnerPetalsRightMesh;

        private static uint J79Hash(uint x)
        {
            x ^= x >> 16;
            x *= 0x7feb352du;
            x ^= x >> 15;
            x *= 0x846ca68bu;
            x ^= x >> 16;
            return x;
        }

        private static float J79Noise(int x, int y, uint seed)
        {
            uint h = J79Hash((uint)(x * 73856093) ^ (uint)(y * 19349663) ^ seed);
            return (h & 0xFFFFu) / 65535f;
        }

        private static float J79ValueNoise(float x, float y, uint seed)
        {
            int ix = Mathf.FloorToInt(x);
            int iy = Mathf.FloorToInt(y);
            float fx = x - ix;
            float fy = y - iy;
            fx = fx * fx * (3f - 2f * fx);
            fy = fy * fy * (3f - 2f * fy);
            float n00 = J79Noise(ix, iy, seed);
            float n10 = J79Noise(ix + 1, iy, seed);
            float n01 = J79Noise(ix, iy + 1, seed);
            float n11 = J79Noise(ix + 1, iy + 1, seed);
            return Mathf.Lerp(Mathf.Lerp(n00, n10, fx), Mathf.Lerp(n01, n11, fx), fy);
        }

        private static void EnsureJ79ExhaustTextures()
        {
            if (f4J79ExhaustAlbedoTex != null && f4J79ExhaustNormalTex != null && f4J79ExhaustEmissiveTex != null) return;

            const int w = 512;
            const int h = 512;
            var alb = new Color32[w * h];
            var emit = new Color32[w * h];
            var heights = new float[w * h];

            // Texture layout (vertical V bands):
            // v in [0.50..1.00]: Scalloped olive-sage oxidized ceramic/metal AB liner (localV: 0=deep core -> 1=aft collar)
            // v in [0.25..0.50]: Articulated titanium inner nozzle seal flaps (localV: 0=throat -> 1=aft exit edge)
            // v in [0.00..0.25]: u<0.36 = bronze turbine bullet cone (core hot);
            //                    0.36<=u<0.72 = steel bulkhead/blades/vanes/flameholder (localV = r/0.342f, 0=axis -> 1=wall);
            //                    u>=0.72 = cool outer titanium linkage pins & throat collar (0 emission)
            for (int y = 0; y < h; y++)
            {
                float v = y / (float)(h - 1);
                for (int x = 0; x < w; x++)
                {
                    float u = x / (float)(w - 1);
                    float fbm = J79ValueNoise(u * 18f, v * 18f, 11u) * 0.55f +
                                J79ValueNoise(u * 48f, v * 48f, 37u) * 0.30f +
                                J79ValueNoise(u * 120f, v * 120f, 71u) * 0.15f;

                    float cr, cg, cb, ht, em;
                    if (v >= 0.50f)
                    {
                        // Oxidized green-olive ceramic liner with axial louver perforations & soot gradient toward aft
                        float localV = (v - 0.50f) * 2f; // 0 = forward hot core end (-4.02m), 1 = aft throat collar (-4.70m)
                        float corrugWave = 0.5f + 0.5f * Mathf.Cos(u * Mathf.PI * 48f);
                        float streak = J79ValueNoise(u * 40f, localV * 6f, 193u);
                        float dotGrid = (Mathf.Sin(u * Mathf.PI * 96f) > 0.86f && Mathf.Sin(localV * Mathf.PI * 56f) > 0.82f) ? 1f : 0f;

                        // Olive-sage base transitioning with heat patina & carbon soot
                        cr = Mathf.Lerp(0.18f, 0.30f, corrugWave * 0.65f + fbm * 0.35f) * Mathf.Lerp(0.86f, 1.05f, streak);
                        cg = Mathf.Lerp(0.21f, 0.35f, corrugWave * 0.70f + fbm * 0.30f) * Mathf.Lerp(0.88f, 1.06f, streak);
                        cb = Mathf.Lerp(0.15f, 0.24f, corrugWave * 0.55f + fbm * 0.45f) * Mathf.Lerp(0.84f, 1.02f, streak);
                        float soot = Mathf.Clamp01(0.30f * (1f - localV) + 0.18f * (1f - streak));
                        cr *= (1f - soot * 0.35f);
                        cg *= (1f - soot * 0.38f);
                        cb *= (1f - soot * 0.32f);
                        if (dotGrid > 0.5f) { cr *= 0.48f; cg *= 0.48f; cb *= 0.48f; }
                        ht = corrugWave * 0.55f + fbm * 0.22f - dotGrid * 0.25f;

                        // Thermal glow concentrates around forward combustion zone & fades smoothly to 0 well before throat rim
                        float axT = Mathf.Clamp01(1f - localV / 0.76f);
                        float axSmooth = axT * axT * (3f - 2f * axT);
                        float grooveHeat = Mathf.Lerp(1.00f, 0.58f, corrugWave * 0.68f + streak * 0.32f);
                        em = 0.62f * Mathf.Pow(axSmooth, 1.85f) * grooveHeat;
                    }
                    else if (v >= 0.25f)
                    {
                        // Articulated inner titanium nozzle flaps (silver-steel rib edges & dark oxidized heat tint centers)
                        float localV = (v - 0.25f) * 4f;
                        float panelU = Mathf.Repeat(u * 9f, 1f);
                        float edgeHighlight = (panelU < 0.08f || panelU > 0.92f || localV > 0.90f) ? 1f : 0f;
                        float stain = J79ValueNoise(u * 22f, localV * 14f, 409u);

                        cr = Mathf.Lerp(0.24f, 0.40f, stain * 0.7f + fbm * 0.3f);
                        cg = Mathf.Lerp(0.24f, 0.38f, stain * 0.7f + fbm * 0.3f);
                        cb = Mathf.Lerp(0.22f, 0.34f, stain * 0.6f + fbm * 0.4f);
                        if (edgeHighlight > 0.5f)
                        {
                            cr = Mathf.Lerp(cr, 0.56f, 0.65f);
                            cg = Mathf.Lerp(cg, 0.56f, 0.65f);
                            cb = Mathf.Lerp(cb, 0.54f, 0.65f);
                        }
                        ht = edgeHighlight * 0.35f + fbm * 0.20f;
                        em = 0f; // Outer nozzle exit petals stay completely un-emissive so edge glows fade out cleanly
                    }
                    else
                    {
                        float localV = v * 4f; // 0..1 across hardware strip
                        if (u < 0.36f)
                        {
                            // Warm bronze/Inconel central turbine exhaust bullet dome (sits in the hot middle core)
                            float ring = 0.5f + 0.5f * Mathf.Sin(v * 240f);
                            cr = Mathf.Lerp(0.32f, 0.48f, fbm * 0.7f + ring * 0.3f);
                            cg = Mathf.Lerp(0.25f, 0.38f, fbm * 0.7f + ring * 0.3f);
                            cb = Mathf.Lerp(0.20f, 0.30f, fbm * 0.7f + ring * 0.3f);
                            ht = ring * 0.25f + fbm * 0.25f;
                            em = Mathf.Lerp(0.92f, 0.68f, localV * localV) * Mathf.Lerp(0.92f, 1.0f, ring * 0.5f + fbm * 0.5f);
                        }
                        else if (u < 0.72f)
                        {
                            // Soot-darkened Inconel bulkhead, turbine blades, vanes, flameholder V-gutters & spraybars
                            // localV maps directly to normalized radial distance r / 0.342m (0 = core center, 1 = outer wall)
                            float grain = J79ValueNoise(u * 90f, v * 90f, 991u);
                            float vGutter = Mathf.Abs(Mathf.Repeat(v * 32f, 1f) - 0.5f) * 2f;
                            cr = Mathf.Lerp(0.18f, 0.34f, grain * 0.5f + vGutter * 0.5f);
                            cg = Mathf.Lerp(0.19f, 0.34f, grain * 0.5f + vGutter * 0.5f);
                            cb = Mathf.Lerp(0.20f, 0.35f, grain * 0.5f + vGutter * 0.5f);
                            ht = vGutter * 0.35f + grain * 0.15f;

                            float radT = Mathf.Clamp01(1f - localV / 0.92f);
                            float radSmooth = radT * radT * (3f - 2f * radT);
                            em = Mathf.Pow(radSmooth, 1.65f);
                        }
                        else
                        {
                            // Cool outer actuator linkage pins (-5.17m) & nozzle throat collar (-4.68m): never glow
                            float grain = J79ValueNoise(u * 70f, v * 70f, 521u);
                            cr = Mathf.Lerp(0.26f, 0.44f, grain * 0.6f + fbm * 0.4f);
                            cg = Mathf.Lerp(0.26f, 0.44f, grain * 0.6f + fbm * 0.4f);
                            cb = Mathf.Lerp(0.25f, 0.43f, grain * 0.6f + fbm * 0.4f);
                            ht = grain * 0.25f;
                            em = 0f;
                        }
                    }

                    int idx = y * w + x;
                    alb[idx] = new Color32(
                        (byte)Mathf.Clamp(Mathf.RoundToInt(cr * 255f), 0, 255),
                        (byte)Mathf.Clamp(Mathf.RoundToInt(cg * 255f), 0, 255),
                        (byte)Mathf.Clamp(Mathf.RoundToInt(cb * 255f), 0, 255),
                        255);
                    // Blackbody rolloff curve: white/amber hot core -> deep cherry-red fade -> zero at outer edges
                    float emR = Mathf.Clamp01(em);
                    float emG = emR > 0f ? Mathf.Pow(emR, 1.45f) : 0f;
                    float emB = emR > 0f ? Mathf.Pow(emR, 2.25f) : 0f;
                    emit[idx] = new Color32(
                        (byte)Mathf.Clamp(Mathf.RoundToInt(emR * 255f), 0, 255),
                        (byte)Mathf.Clamp(Mathf.RoundToInt(emG * 255f), 0, 255),
                        (byte)Mathf.Clamp(Mathf.RoundToInt(emB * 255f), 0, 255),
                        255);
                    heights[idx] = ht;
                }
            }

            f4J79ExhaustAlbedoTex = new Texture2D(w, h, TextureFormat.RGBA32, true, false)
            {
                name = "F4E_J79_Exhaust_Tex",
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Bilinear
            };
            f4J79ExhaustAlbedoTex.SetPixels32(alb);
            f4J79ExhaustAlbedoTex.Apply(true, true);

            f4J79ExhaustEmissiveTex = new Texture2D(w, h, TextureFormat.RGBA32, true, false)
            {
                name = "F4E_J79_Exhaust_EmitMask",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            f4J79ExhaustEmissiveTex.SetPixels32(emit);
            f4J79ExhaustEmissiveTex.Apply(true, true);

            var nrm = new Color32[w * h];
            const float strength = 2.6f;
            for (int y = 0; y < h; y++)
            {
                int ym = (y - 1 + h) % h;
                int yp = (y + 1) % h;
                for (int x = 0; x < w; x++)
                {
                    int xm = (x - 1 + w) % w;
                    int xp = (x + 1) % w;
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

            f4J79ExhaustNormalTex = new Texture2D(w, h, TextureFormat.RGBA32, true, true)
            {
                name = "F4E_J79_Exhaust_Norm",
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Bilinear
            };
            f4J79ExhaustNormalTex.SetPixels32(nrm);
            f4J79ExhaustNormalTex.Apply(true, true);
        }

        private static Material CreateJ79ExhaustMaterial(string matName, float metallic, float smoothness, Color baseColor, Color baseEmission)
        {
            EnsureJ79ExhaustTextures();
            Shader shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            var mat = new Material(shader) { name = matName };
            mat.mainTexture = f4J79ExhaustAlbedoTex;
            if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", f4J79ExhaustAlbedoTex);
            if (mat.HasProperty("_MainTex")) mat.SetTexture("_MainTex", f4J79ExhaustAlbedoTex);
            if (mat.HasProperty("_BumpMap"))
            {
                mat.EnableKeyword("_NORMALMAP");
                mat.SetTexture("_BumpMap", f4J79ExhaustNormalTex);
                if (mat.HasProperty("_BumpScale")) mat.SetFloat("_BumpScale", 1.35f);
            }
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", baseColor);
            if (mat.HasProperty("_Color")) mat.SetColor("_Color", baseColor);
            if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", metallic);
            if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", smoothness);
            if (mat.HasProperty("_Glossiness")) mat.SetFloat("_Glossiness", smoothness);
            if (mat.HasProperty("_Cull")) mat.SetInt("_Cull", 0);

            mat.EnableKeyword("_EMISSION");
            mat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
            if (mat.HasProperty("_EmissionMap")) mat.SetTexture("_EmissionMap", f4J79ExhaustEmissiveTex);
            if (mat.HasProperty("_EmissionColor")) mat.SetColor("_EmissionColor", baseEmission);
            return mat;
        }

        private static void EnsureJ79ExhaustMaterials()
        {
            // Subtle cool deep-core visibility fill so turbine center details stay crisp at idle/parked
            if (f4J79LinerMat == null)
            {
                f4J79LinerMat = CreateJ79ExhaustMaterial(
                    "F4E_J79_LinerFlapsMat",
                    0.46f,
                    0.44f,
                    new Color(0.92f, 0.94f, 0.88f, 1f),
                    new Color(0.024f, 0.027f, 0.030f, 1f));
            }
            if (f4J79HardwareMat == null)
            {
                f4J79HardwareMat = CreateJ79ExhaustMaterial(
                    "F4E_J79_InconelHardwareMat",
                    0.78f,
                    0.56f,
                    new Color(0.96f, 0.93f, 0.88f, 1f),
                    new Color(0.024f, 0.027f, 0.030f, 1f));
            }
        }

        private static Vector3 GetJ79AxisPoint(int sideSign, float z)
        {
            // Matches f4e_phantom.obj J79 engine centerline from throat (±0.652, 0.185, -4.720) to exit (±0.643, 0.135, -5.278)
            float t = (z - (-5.278f)) / ((-4.720f) - (-5.278f));
            float ax = Mathf.LerpUnclamped(0.643f, 0.652f, t) * sideSign;
            float ay = Mathf.LerpUnclamped(0.135f, 0.185f, t);
            return new Vector3(ax, ay, z);
        }

        private static Mesh BuildJ79FixedExhaustInteriorMesh(int sideSign)
        {
            var linerMb = new CockpitMeshBuilder();
            var hwMb = new CockpitMeshBuilder();

            const float rWallMax = 0.342f;
            Rect uvLiner    = new Rect(0.02f, 0.52f, 0.96f, 0.46f);
            Rect uvCone     = new Rect(0.02f, 0.02f, 0.32f, 0.21f);
            Rect uvRadialHW = new Rect(0.38f, 0.010f, 0.32f, 0.230f);

            float RadV(float rad) => Mathf.Lerp(uvRadialHW.yMin, uvRadialHW.yMax, Mathf.Clamp01(rad / rWallMax));

            Vector3 cFwd = GetJ79AxisPoint(sideSign, -4.02f);
            Vector3 cAft = GetJ79AxisPoint(sideSign, -4.70f);
            Vector3 fwdAxis = (cFwd - cAft).normalized;
            Vector3 rightAxis = Vector3.Cross(Vector3.up, fwdAxis).normalized;
            Vector3 upAxis = Vector3.Cross(fwdAxis, rightAxis).normalized;

            Vector3 PtOnAxis(float z, float xLocal, float yLocal)
            {
                Vector3 c = GetJ79AxisPoint(sideSign, z);
                return c + rightAxis * xLocal + upAxis * yLocal;
            }

            // 1. Concentric rear sealing bulkhead (closes fuselage hollow at z = -4.015m with radial center-to-wall thermal falloff)
            {
                const int diskSegs = 28;
                float[] ringR = { 0f, 0.145f, 0.245f, rWallMax };
                Vector3 center = PtOnAxis(-4.015f, 0f, 0f);
                for (int r = 0; r < ringR.Length - 1; r++)
                {
                    float r0 = ringR[r];
                    float r1 = ringR[r + 1];
                    float v0 = RadV(r0);
                    float v1 = RadV(r1);
                    for (int s = 0; s < diskSegs; s++)
                    {
                        float f0 = s / (float)diskSegs;
                        float f1 = (s + 1) / (float)diskSegs;
                        float a0 = f0 * Mathf.PI * 2f;
                        float a1 = f1 * Mathf.PI * 2f;
                        float u0 = Mathf.Lerp(uvRadialHW.xMin, uvRadialHW.xMax, f0);
                        float u1 = Mathf.Lerp(uvRadialHW.xMin, uvRadialHW.xMax, f1);

                        Vector3 p10 = PtOnAxis(-4.015f, Mathf.Cos(a0) * r1, Mathf.Sin(a0) * r1);
                        Vector3 p11 = PtOnAxis(-4.015f, Mathf.Cos(a1) * r1, Mathf.Sin(a1) * r1);
                        if (r == 0)
                        {
                            hwMb.Tri(
                                center, p10, p11, -fwdAxis,
                                new Vector2((u0 + u1) * 0.5f, v0),
                                new Vector2(u0, v1),
                                new Vector2(u1, v1));
                        }
                        else
                        {
                            Vector3 p00 = PtOnAxis(-4.015f, Mathf.Cos(a0) * r0, Mathf.Sin(a0) * r0);
                            Vector3 p01 = PtOnAxis(-4.015f, Mathf.Cos(a1) * r0, Mathf.Sin(a1) * r0);
                            AddQuadUV(hwMb, p00, p01, p11, p10, -fwdAxis, u0, v0, u1, v1);
                        }
                    }
                }
            }

            // 2. Corrugated oxidized olive ceramic afterburner diffuser liner (24 longitudinal flutes, z = -4.02..-4.70m, max r = 0.336m)
            {
                const int segs = 72;
                const int axialRings = 5;
                float[] zStops = { -4.02f, -4.19f, -4.36f, -4.53f, -4.70f };
                for (int r = 0; r < axialRings - 1; r++)
                {
                    float z0 = zStops[r];
                    float z1 = zStops[r + 1];
                    float v0 = Mathf.Lerp(uvLiner.yMin, uvLiner.yMax, r / (float)(axialRings - 1));
                    float v1 = Mathf.Lerp(uvLiner.yMin, uvLiner.yMax, (r + 1) / (float)(axialRings - 1));

                    for (int s = 0; s < segs; s++)
                    {
                        float f0 = s / (float)segs;
                        float f1 = (s + 1) / (float)segs;
                        float a0 = f0 * Mathf.PI * 2f;
                        float a1 = f1 * Mathf.PI * 2f;
                        float sc0 = 0.5f - 0.5f * Mathf.Cos(24f * a0);
                        float sc1 = 0.5f - 0.5f * Mathf.Cos(24f * a1);
                        float rad0 = 0.335f - 0.011f * sc0;
                        float rad1 = 0.335f - 0.011f * sc1;

                        Vector3 p00 = PtOnAxis(z0, Mathf.Cos(a0) * rad0, Mathf.Sin(a0) * rad0);
                        Vector3 p10 = PtOnAxis(z0, Mathf.Cos(a1) * rad1, Mathf.Sin(a1) * rad1);
                        Vector3 p01 = PtOnAxis(z1, Mathf.Cos(a0) * rad0, Mathf.Sin(a0) * rad0);
                        Vector3 p11 = PtOnAxis(z1, Mathf.Cos(a1) * rad1, Mathf.Sin(a1) * rad1);

                        Vector3 inNorm = -(rightAxis * Mathf.Cos((a0 + a1) * 0.5f) + upAxis * Mathf.Sin((a0 + a1) * 0.5f)).normalized;
                        float u0 = Mathf.Lerp(uvLiner.xMin, uvLiner.xMax, f0);
                        float u1 = Mathf.Lerp(uvLiner.xMin, uvLiner.xMax, f1);
                        AddQuadUV(linerMb, p00, p10, p11, p01, inNorm, u0, v0, u1, v1);
                    }
                }

                // 3 axial stiffening liner collar bands (inherit exact axial emission fade so aft edge stays cool)
                float[] bandZs = { -4.18f, -4.42f, -4.685f };
                for (int b = 0; b < bandZs.Length; b++)
                {
                    float bandT = Mathf.Clamp01((-4.02f - bandZs[b]) / (-4.02f - (-4.70f)));
                    float vBand = Mathf.Lerp(uvLiner.yMin, uvLiner.yMax - 0.02f, bandT);
                    Rect uvBand = new Rect(uvLiner.xMin, vBand, uvLiner.width, 0.02f);
                    Vector3 bc = GetJ79AxisPoint(sideSign, bandZs[b]);
                    AddAxisRing(linerMb, bc, rightAxis, upAxis, fwdAxis, 0.318f, 0.336f, 0.024f, 28, uvBand);
                }
            }

            // 3. Low-Pressure Turbine Rotor Stage (36 pitched metallic blades at z = -4.055m, fading radially hub -> tip)
            {
                const int numBlades = 36;
                Vector3 cRot = GetJ79AxisPoint(sideSign, -4.055f);
                for (int b = 0; b < numBlades; b++)
                {
                    float ang = (b / (float)numBlades) * Mathf.PI * 2f;
                    Vector3 radDir = rightAxis * Mathf.Cos(ang) + upAxis * Mathf.Sin(ang);
                    Vector3 tanDir = (-rightAxis * Mathf.Sin(ang) + upAxis * Mathf.Cos(ang));

                    Vector3 chordDir = (fwdAxis * 0.72f + tanDir * 0.69f).normalized;
                    Vector3 thickDir = Vector3.Cross(radDir, chordDir).normalized;

                    AddRadialBox(hwMb, cRot, radDir, chordDir, thickDir, 0.135f, 0.328f, 0.022f, 0.0045f, uvRadialHW, rWallMax);
                }
            }

            // 4. Turbine Rear Frame Exit Guide Vanes (10 radial struts + shroud collars at z = -4.115m)
            {
                const int numStruts = 10;
                Vector3 cStrut = GetJ79AxisPoint(sideSign, -4.115f);
                AddAxisRing(hwMb, cStrut, rightAxis, upAxis, fwdAxis, 0.136f, 0.156f, 0.036f, 24, uvRadialHW, rWallMax);
                AddAxisRing(hwMb, cStrut, rightAxis, upAxis, fwdAxis, 0.214f, 0.228f, 0.022f, 24, uvRadialHW, rWallMax);
                for (int s = 0; s < numStruts; s++)
                {
                    float ang = (s / (float)numStruts) * Mathf.PI * 2f;
                    Vector3 radDir = rightAxis * Mathf.Cos(ang) + upAxis * Mathf.Sin(ang);
                    Vector3 tanDir = -rightAxis * Mathf.Sin(ang) + upAxis * Mathf.Cos(ang);
                    AddRadialBox(hwMb, cStrut, radDir, fwdAxis, tanDir, 0.136f, 0.336f, 0.018f, 0.007f, uvRadialHW, rWallMax);
                }
            }

            // 5. Central Metallic Turbine Exhaust Bullet Dome (smooth ogive nosecone z = -4.02m .. -4.31m)
            {
                const int domeRings = 7;
                const int domeSegs = 28;
                float rBase = 0.140f;
                float zStart = -4.02f;
                float zTip = -4.31f;

                Vector3[][] rings = new Vector3[domeRings + 1][];
                for (int r = 0; r <= domeRings; r++)
                {
                    float t = r / (float)domeRings; // 0 = base, 1 = tip
                    float z = Mathf.Lerp(zStart, zTip, t);
                    float rad = r == domeRings ? 0.004f : rBase * Mathf.Sqrt(Mathf.Max(0f, 1f - t * t));
                    rings[r] = new Vector3[domeSegs];
                    for (int s = 0; s < domeSegs; s++)
                    {
                        float a = (s / (float)domeSegs) * Mathf.PI * 2f;
                        rings[r][s] = PtOnAxis(z, Mathf.Cos(a) * rad, Mathf.Sin(a) * rad);
                    }
                }
                for (int r = 0; r < domeRings; r++)
                {
                    float tv0 = Mathf.Lerp(uvCone.yMin, uvCone.yMax, r / (float)domeRings);
                    float tv1 = Mathf.Lerp(uvCone.yMin, uvCone.yMax, (r + 1) / (float)domeRings);
                    for (int s = 0; s < domeSegs; s++)
                    {
                        int sn = (s + 1) % domeSegs;
                        float tu0 = Mathf.Lerp(uvCone.xMin, uvCone.xMax, s / (float)domeSegs);
                        float tu1 = Mathf.Lerp(uvCone.xMin, uvCone.xMax, (s + 1) / (float)domeSegs);
                        Vector3 mid = (rings[r][s] + rings[r][sn] + rings[r + 1][s]) / 3f;
                        Vector3 axMid = GetJ79AxisPoint(sideSign, Mathf.Lerp(zStart, zTip, (r + 0.5f) / domeRings));
                        Vector3 n = ((mid - axMid) - fwdAxis * 0.45f).normalized;
                        AddQuadUV(hwMb, rings[r][s], rings[r][sn], rings[r + 1][sn], rings[r + 1][s], n, tu0, tv0, tu1, tv1);
                    }
                }
            }

            // 6. Concentric Multi-Ring Afterburner Flameholder & 8 Radial Spraybar Strut Arms (z = -4.29m..-4.42m)
            {
                Vector3 cOuter = GetJ79AxisPoint(sideSign, -4.38f);
                Vector3 cInner = GetJ79AxisPoint(sideSign, -4.33f);
                // Inner pilot V-gutter ring glows hot, outer flameholder dims toward red, liner standoff ring fades dark
                AddVGutterRing(hwMb, cOuter, rightAxis, upAxis, fwdAxis, 0.256f, 0.022f, 0.036f, 32, uvRadialHW, rWallMax);
                AddVGutterRing(hwMb, cInner, rightAxis, upAxis, fwdAxis, 0.172f, 0.017f, 0.030f, 28, uvRadialHW, rWallMax);
                AddAxisRing(hwMb, GetJ79AxisPoint(sideSign, -4.37f), rightAxis, upAxis, fwdAxis, 0.314f, 0.326f, 0.022f, 32, uvRadialHW, rWallMax);

                const int numBars = 8;
                Vector3 cSpray = GetJ79AxisPoint(sideSign, -4.355f);
                Rect uvInjector = new Rect(uvRadialHW.xMin, Mathf.Max(uvRadialHW.yMin, RadV(0.205f) - 0.008f), uvRadialHW.width, 0.016f);
                for (int b = 0; b < numBars; b++)
                {
                    float ang = ((b + 0.5f) / numBars) * Mathf.PI * 2f;
                    Vector3 radDir = rightAxis * Mathf.Cos(ang) + upAxis * Mathf.Sin(ang);
                    Vector3 tanDir = -rightAxis * Mathf.Sin(ang) + upAxis * Mathf.Cos(ang);

                    // Radial V-gutter arm spanning from cone hub collar to outer liner wall (hub hot -> outer wall cool)
                    AddRadialBox(hwMb, cSpray, radDir, fwdAxis, tanDir, 0.116f, 0.324f, 0.016f, 0.009f, uvRadialHW, rWallMax);

                    // Fuel nozzle injector boss at mid-ring intersection
                    hwMb.CylinderBetween(
                        cSpray + radDir * 0.205f - fwdAxis * 0.018f,
                        cSpray + radDir * 0.205f + fwdAxis * 0.018f,
                        0.012f,
                        8,
                        uvInjector);
                }
            }

            return CombineSubMeshes(
                sideSign < 0 ? "F4E_J79_ExhaustInterior_L_Mesh" : "F4E_J79_ExhaustInterior_R_Mesh",
                linerMb,
                hwMb);
        }

        private static Mesh BuildJ79InnerNozzlePetalsMesh(int sideSign)
        {
            var flapsMb = new CockpitMeshBuilder();
            var pinsMb = new CockpitMeshBuilder();

            Rect uvFlap    = new Rect(0.02f, 0.26f, 0.96f, 0.22f);
            Rect uvCoolPin = new Rect(0.74f, 0.02f, 0.24f, 0.21f);

            // Spans z = -4.68m (throat) to z = -5.26m (convergent exit bevel) inside f4e_phantom.obj nozzle outer rim.
            // Coordinates share F4E visualRoot space so F4NozzleAnimator moves both outer & inner petals in exact lockstep!
            const int numFlaps = 18;
            const float zFwd = -4.68f;
            const float zMid = -4.98f;
            const float zAft = -5.255f;

            Vector3 cFwd = GetJ79AxisPoint(sideSign, zFwd);
            Vector3 cAft = GetJ79AxisPoint(sideSign, zAft);
            Vector3 fwdAxis = (cFwd - cAft).normalized;
            Vector3 rightAxis = Vector3.Cross(Vector3.up, fwdAxis).normalized;
            Vector3 upAxis = Vector3.Cross(fwdAxis, rightAxis).normalized;

            Vector3 RingPt(float z, float r, float ang)
            {
                Vector3 c = GetJ79AxisPoint(sideSign, z);
                return c + rightAxis * (Mathf.Cos(ang) * r) + upAxis * (Mathf.Sin(ang) * r);
            }

            // Convergent throat actuator ring collar at z = -4.68m (cool dark metal rim)
            AddAxisRing(pinsMb, cFwd, rightAxis, upAxis, fwdAxis, 0.332f, 0.352f, 0.024f, 36, uvCoolPin);

            for (int f = 0; f < numFlaps; f++)
            {
                float aCenter = (f / (float)numFlaps) * Mathf.PI * 2f;
                float halfSpan = (Mathf.PI * 2f / numFlaps) * 0.54f; // slight overlap between master & slave petals
                float rOffset = (f % 2 == 0) ? 0.0f : 0.0055f;
                float a0 = aCenter - halfSpan;
                float a1 = aCenter + halfSpan;

                float r0 = 0.338f + rOffset;
                float r1 = 0.378f + rOffset;
                float r2 = 0.415f + rOffset;

                Vector3 pF0 = RingPt(zFwd, r0, a0);
                Vector3 pF1 = RingPt(zFwd, r0, a1);
                Vector3 pM0 = RingPt(zMid, r1, a0);
                Vector3 pM1 = RingPt(zMid, r1, a1);
                Vector3 pA0 = RingPt(zAft, r2, a0);
                Vector3 pA1 = RingPt(zAft, r2, a1);
                Vector3 pLip0 = RingPt(zAft - 0.010f, r2 + 0.012f, a0);
                Vector3 pLip1 = RingPt(zAft - 0.010f, r2 + 0.012f, a1);

                Vector3 radOut = (rightAxis * Mathf.Cos(aCenter) + upAxis * Mathf.Sin(aCenter)).normalized;
                Vector3 inNorm = (-radOut * 0.96f - fwdAxis * 0.28f).normalized;

                float uL = Mathf.Lerp(uvFlap.xMin, uvFlap.xMax, f / (float)numFlaps);
                float uR = Mathf.Lerp(uvFlap.xMin, uvFlap.xMax, (f + 1) / (float)numFlaps);
                AddQuadUV(flapsMb, pF0, pF1, pM1, pM0, inNorm, uL, uvFlap.yMin, uR, (uvFlap.yMin + uvFlap.yMax) * 0.5f);
                AddQuadUV(flapsMb, pM0, pM1, pA1, pA0, inNorm, uL, (uvFlap.yMin + uvFlap.yMax) * 0.5f, uR, uvFlap.yMax);

                // Thick machined trailing lip bevel facing aft (-fwdAxis)
                AddQuadUV(flapsMb, pA0, pA1, pLip1, pLip0, -fwdAxis, uL, uvFlap.yMax - 0.04f, uR, uvFlap.yMax);

                // Actuator knuckle linkage lug bridging each inner flap (matches photo rim pins)
                Vector3 pinPos = RingPt(-5.17f, r2 - 0.012f, aCenter);
                Vector3 tan = (-rightAxis * Mathf.Sin(aCenter) + upAxis * Mathf.Cos(aCenter));
                pinsMb.Box(pinPos, tan * 0.010f, radOut * 0.011f, fwdAxis * 0.055f, uvCoolPin);
            }

            return CombineSubMeshes(
                sideSign < 0 ? "F4E_NozzleInnerPetals_L_Mesh" : "F4E_NozzleInnerPetals_R_Mesh",
                flapsMb,
                pinsMb);
        }

        private static void AddQuadUV(
            CockpitMeshBuilder mb,
            Vector3 p0,
            Vector3 p1,
            Vector3 p2,
            Vector3 p3,
            Vector3 outward,
            float u0,
            float v0,
            float u1,
            float v1)
        {
            mb.Quad(
                p0, p1, p2, p3, outward,
                new Vector2(u0, v0),
                new Vector2(u1, v0),
                new Vector2(u1, v1),
                new Vector2(u0, v1));
        }

        private static void AddRadialBox(
            CockpitMeshBuilder mb,
            Vector3 axisCenter,
            Vector3 radDir,
            Vector3 chordAxis,
            Vector3 thickAxis,
            float rInner,
            float rOuter,
            float halfChord,
            float halfThick,
            Rect uv,
            float rMaxNorm)
        {
            Vector3 P(float r, int sc, int st) => axisCenter + radDir * r + chordAxis * (sc * halfChord) + thickAxis * (st * halfThick);
            float u0 = uv.xMin;
            float u1 = uv.xMax;
            float vIn = Mathf.Lerp(uv.yMin, uv.yMax, Mathf.Clamp01(rInner / rMaxNorm));
            float vOut = Mathf.Lerp(uv.yMin, uv.yMax, Mathf.Clamp01(rOuter / rMaxNorm));

            // 4 longitudinal faces map radially (vIn at root -> vOut at outer tip)
            AddQuadUV(mb, P(rInner, -1, 1), P(rInner, 1, 1), P(rOuter, 1, 1), P(rOuter, -1, 1), thickAxis, u0, vIn, u1, vOut);
            AddQuadUV(mb, P(rInner, 1, -1), P(rInner, -1, -1), P(rOuter, -1, -1), P(rOuter, 1, -1), -thickAxis, u0, vIn, u1, vOut);
            AddQuadUV(mb, P(rInner, 1, 1), P(rInner, 1, -1), P(rOuter, 1, -1), P(rOuter, 1, 1), chordAxis, u0, vIn, u1, vOut);
            AddQuadUV(mb, P(rInner, -1, -1), P(rInner, -1, 1), P(rOuter, -1, 1), P(rOuter, -1, -1), -chordAxis, u0, vIn, u1, vOut);

            // End caps hold constant root/tip radial UVs
            AddQuadUV(mb, P(rInner, -1, -1), P(rInner, 1, -1), P(rInner, 1, 1), P(rInner, -1, 1), -radDir, u0, vIn, u1, vIn);
            AddQuadUV(mb, P(rOuter, -1, 1), P(rOuter, 1, 1), P(rOuter, 1, -1), P(rOuter, -1, -1), radDir, u0, vOut, u1, vOut);
        }

        private static void AddAxisRing(
            CockpitMeshBuilder mb,
            Vector3 center,
            Vector3 rightAxis,
            Vector3 upAxis,
            Vector3 fwdAxis,
            float rInner,
            float rOuter,
            float axialThickness,
            int segs,
            Rect uv,
            float rMaxNorm = 0f)
        {
            float hz = axialThickness * 0.5f;
            float vIn = rMaxNorm > 0f ? Mathf.Lerp(uv.yMin, uv.yMax, Mathf.Clamp01(rInner / rMaxNorm)) : uv.yMin;
            float vOut = rMaxNorm > 0f ? Mathf.Lerp(uv.yMin, uv.yMax, Mathf.Clamp01(rOuter / rMaxNorm)) : uv.yMax;
            for (int s = 0; s < segs; s++)
            {
                float a0 = (s / (float)segs) * Mathf.PI * 2f;
                float a1 = ((s + 1) / (float)segs) * Mathf.PI * 2f;
                Vector3 rDir0 = rightAxis * Mathf.Cos(a0) + upAxis * Mathf.Sin(a0);
                Vector3 rDir1 = rightAxis * Mathf.Cos(a1) + upAxis * Mathf.Sin(a1);
                Vector3 rMid = (rDir0 + rDir1).normalized;

                Vector3 iA0 = center + rDir0 * rInner - fwdAxis * hz;
                Vector3 iA1 = center + rDir1 * rInner - fwdAxis * hz;
                Vector3 oA0 = center + rDir0 * rOuter - fwdAxis * hz;
                Vector3 oA1 = center + rDir1 * rOuter - fwdAxis * hz;
                Vector3 iF0 = center + rDir0 * rInner + fwdAxis * hz;
                Vector3 iF1 = center + rDir1 * rInner + fwdAxis * hz;
                Vector3 oF0 = center + rDir0 * rOuter + fwdAxis * hz;
                Vector3 oF1 = center + rDir1 * rOuter + fwdAxis * hz;

                float u0 = Mathf.Lerp(uv.xMin, uv.xMax, s / (float)segs);
                float u1 = Mathf.Lerp(uv.xMin, uv.xMax, (s + 1) / (float)segs);
                mb.Quad(iA0, oA0, oA1, iA1, -fwdAxis, new Vector2(u0, vIn), new Vector2(u0, vOut), new Vector2(u1, vOut), new Vector2(u1, vIn));
                mb.Quad(iF1, oF1, oF0, iF0, fwdAxis, new Vector2(u1, vIn), new Vector2(u1, vOut), new Vector2(u0, vOut), new Vector2(u0, vIn));
                AddQuadUV(mb, iF0, iF1, iA1, iA0, -rMid, u0, vIn, u1, vIn);
                AddQuadUV(mb, oA0, oA1, oF1, oF0, rMid, u0, vOut, u1, vOut);
            }
        }

        private static void AddVGutterRing(
            CockpitMeshBuilder mb,
            Vector3 center,
            Vector3 rightAxis,
            Vector3 upAxis,
            Vector3 fwdAxis,
            float rMid,
            float radialWidth,
            float axialDepth,
            int segs,
            Rect uv,
            float rMaxNorm = 0f)
        {
            float hr = radialWidth * 0.5f;
            float hz = axialDepth * 0.5f;
            float vIn = rMaxNorm > 0f ? Mathf.Lerp(uv.yMin, uv.yMax, Mathf.Clamp01((rMid - hr) / rMaxNorm)) : uv.yMin;
            float vMid = rMaxNorm > 0f ? Mathf.Lerp(uv.yMin, uv.yMax, Mathf.Clamp01(rMid / rMaxNorm)) : (uv.yMin + uv.yMax) * 0.5f;
            float vOut = rMaxNorm > 0f ? Mathf.Lerp(uv.yMin, uv.yMax, Mathf.Clamp01((rMid + hr) / rMaxNorm)) : uv.yMax;
            for (int s = 0; s < segs; s++)
            {
                float a0 = (s / (float)segs) * Mathf.PI * 2f;
                float a1 = ((s + 1) / (float)segs) * Mathf.PI * 2f;
                Vector3 rDir0 = rightAxis * Mathf.Cos(a0) + upAxis * Mathf.Sin(a0);
                Vector3 rDir1 = rightAxis * Mathf.Cos(a1) + upAxis * Mathf.Sin(a1);
                Vector3 rNorm = (rDir0 + rDir1).normalized;

                // Aft-facing V channel: apex points forward (+fwdAxis), open gutter walls flare aft (-fwdAxis)
                Vector3 apex0 = center + rDir0 * rMid + fwdAxis * hz;
                Vector3 apex1 = center + rDir1 * rMid + fwdAxis * hz;
                Vector3 inLip0 = center + rDir0 * (rMid - hr) - fwdAxis * hz;
                Vector3 inLip1 = center + rDir1 * (rMid - hr) - fwdAxis * hz;
                Vector3 outLip0 = center + rDir0 * (rMid + hr) - fwdAxis * hz;
                Vector3 outLip1 = center + rDir1 * (rMid + hr) - fwdAxis * hz;

                float u0 = Mathf.Lerp(uv.xMin, uv.xMax, s / (float)segs);
                float u1 = Mathf.Lerp(uv.xMin, uv.xMax, (s + 1) / (float)segs);
                AddQuadUV(mb, apex0, apex1, outLip1, outLip0, (-rNorm * 0.6f - fwdAxis * 0.8f).normalized, u0, vMid, u1, vOut);
                AddQuadUV(mb, inLip0, inLip1, apex1, apex0, (rNorm * 0.6f - fwdAxis * 0.8f).normalized, u0, vIn, u1, vMid);
                // Subtle blunt aft lip edge so V-gutter ring catches rim glint cleanly
                mb.Quad(inLip0, outLip0, outLip1, inLip1, -fwdAxis, new Vector2(u0, vIn), new Vector2(u0, vOut), new Vector2(u1, vOut), new Vector2(u1, vIn));
            }
        }

        private static Mesh CombineSubMeshes(string meshName, CockpitMeshBuilder sub0, CockpitMeshBuilder sub1)
        {
            Mesh m0 = sub0.ToMesh(meshName + "_tmp0");
            Mesh m1 = sub1.ToMesh(meshName + "_tmp1");

            var verts = new List<Vector3>(m0.vertexCount + m1.vertexCount);
            var norms = new List<Vector3>(m0.vertexCount + m1.vertexCount);
            var uvs = new List<Vector2>(m0.vertexCount + m1.vertexCount);

            verts.AddRange(m0.vertices);
            norms.AddRange(m0.normals);
            uvs.AddRange(m0.uv);

            int offset = m0.vertexCount;
            verts.AddRange(m1.vertices);
            norms.AddRange(m1.normals);
            uvs.AddRange(m1.uv);

            int[] t0 = m0.triangles;
            int[] t1Src = m1.triangles;
            int[] t1 = new int[t1Src.Length];
            for (int i = 0; i < t1Src.Length; i++) t1[i] = t1Src[i] + offset;

            UnityEngine.Object.DestroyImmediate(m0);
            UnityEngine.Object.DestroyImmediate(m1);

            var combined = new Mesh { name = meshName, subMeshCount = 2 };
            combined.SetVertices(verts);
            combined.SetNormals(norms);
            combined.SetUVs(0, uvs);
            combined.SetTriangles(t0, 0);
            combined.SetTriangles(t1, 1);
            combined.RecalculateBounds();
            combined.RecalculateTangents();
            return combined;
        }

        internal static void AttachJ79ExhaustInteriors(
            int layer,
            Transform engineZoneL,
            Transform engineZoneR,
            Dictionary<string, MeshRenderer> zoneRenderers)
        {
            EnsureJ79ExhaustMaterials();

            if (f4J79FixedInteriorLeftMesh == null)  f4J79FixedInteriorLeftMesh  = BuildJ79FixedExhaustInteriorMesh(-1);
            if (f4J79FixedInteriorRightMesh == null) f4J79FixedInteriorRightMesh = BuildJ79FixedExhaustInteriorMesh(1);
            if (f4J79InnerPetalsLeftMesh == null)    f4J79InnerPetalsLeftMesh    = BuildJ79InnerNozzlePetalsMesh(-1);
            if (f4J79InnerPetalsRightMesh == null)   f4J79InnerPetalsRightMesh   = BuildJ79InnerNozzlePetalsMesh(1);

            var mats = new Material[] { f4J79LinerMat, f4J79HardwareMat };

            void AttachPart(Transform parent, string name, Mesh mesh)
            {
                if (parent == null || mesh == null) return;
                if (parent.Find(name) != null) return;
                var go = new GameObject(name) { layer = layer };
                go.transform.SetParent(parent, false);
                go.transform.localPosition = Vector3.zero;
                go.transform.localRotation = Quaternion.identity;
                go.transform.localScale = Vector3.one;
                var mf = go.AddComponent<MeshFilter>();
                mf.sharedMesh = mesh;
                var mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterials = mats;
                mr.shadowCastingMode = ShadowCastingMode.Off;
                mr.receiveShadows = false;
            }

            AttachPart(engineZoneL, "F4E_J79_ExhaustInterior_L", f4J79FixedInteriorLeftMesh);
            AttachPart(engineZoneR, "F4E_J79_ExhaustInterior_R", f4J79FixedInteriorRightMesh);

            if (zoneRenderers != null)
            {
                if (zoneRenderers.TryGetValue("NozzleLeft", out var mrNozL) && mrNozL != null)
                    AttachPart(mrNozL.transform, "F4E_NozzleInnerPetals_L", f4J79InnerPetalsLeftMesh);
                if (zoneRenderers.TryGetValue("NozzleRight", out var mrNozR) && mrNozR != null)
                    AttachPart(mrNozR.transform, "F4E_NozzleInnerPetals_R", f4J79InnerPetalsRightMesh);
            }
        }
    }
}
