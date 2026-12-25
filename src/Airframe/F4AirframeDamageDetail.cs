using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace F4PhantomMod
{
    public static partial class F4Loader
    {
        internal static Material F4BayLinerMaterial;

        internal static Material GetOrCreateBayLinerMaterial()
        {
            if (F4BayLinerMaterial != null) return F4BayLinerMaterial;
            Shader shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard") ?? (F4Material != null ? F4Material.shader : null);
            if (shader == null) return GetOrCreateBulkheadMaterial();

            Texture2D tex = LoadTexture("f4e_damage_internal.png", false);
            Texture2D norm = LoadTexture("f4e_damage_internal_n.png", true);

            var mat = new Material(shader)
            {
                name = "F4E_Bulkhead_BayLinerMat"
            };
            // Readable shadowed zinc-chromate primer / oxidized titanium interior bay tone so 3D ribs, spars & J79 barrels read clearly
            Color cavityTint = new Color(0.46f, 0.49f, 0.40f, 1f);
            if (tex != null)
            {
                mat.mainTexture = tex;
                if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", tex);
                if (mat.HasProperty("_MainTex")) mat.SetTexture("_MainTex", tex);
            }
            if (norm != null && mat.HasProperty("_BumpMap"))
            {
                mat.EnableKeyword("_NORMALMAP");
                mat.SetTexture("_BumpMap", norm);
                if (mat.HasProperty("_BumpScale")) mat.SetFloat("_BumpScale", 1.25f);
            }
            // Never enable _EMISSION alongside _NORMALMAP on URP/Lit (Nuclear Option strips that combo)
            mat.DisableKeyword("_EMISSION");
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", cavityTint);
            if (mat.HasProperty("_Color")) mat.SetColor("_Color", cavityTint);
            if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", 0.28f);
            if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", 0.24f);
            if (mat.HasProperty("_Glossiness")) mat.SetFloat("_Glossiness", 0.24f);
            if (mat.HasProperty("_Cull")) mat.SetInt("_Cull", 0);
            F4BayLinerMaterial = mat;
            return F4BayLinerMaterial;
        }
    }

    internal struct BreachPocketSpec
    {
        public Vector3 Center;
        public Vector3 AxisU;
        public Vector3 AxisV;
        public float RadiusU;
        public float RadiusV;
        public float MinY;
        public float MaxY;
        public float MinZ;
        public float MaxZ;
        public float MinAbsX;
        public float MaxAbsX;
        public bool RequireUpperNormal;
        public int StageMask; // 2 = Stage2 & Stage3, 3 = Stage3 only
        public float Seed;
        public float CurlHeight;
    }

    internal sealed class ZoneBreachVariantSet
    {
        public Mesh IntactMesh;
        public Mesh Stage2Mesh;
        public Mesh Stage2EdgeMesh;
        public Mesh Stage3Mesh;
        public Mesh Stage3EdgeMesh;
    }

    internal static class F4AirframeBreachCache
    {
        private static readonly Dictionary<string, ZoneBreachVariantSet> ZoneVariants = new Dictionary<string, ZoneBreachVariantSet>(StringComparer.Ordinal);
        private static readonly Dictionary<string, Mesh> FallbackBackingCache = new Dictionary<string, Mesh>(StringComparer.Ordinal);
        private static readonly Dictionary<string, Mesh> InnerHullCache = new Dictionary<string, Mesh>(StringComparer.Ordinal);

        public static bool SupportsSurgicalBreach(string zoneName)
        {
            switch (zoneName)
            {
                case "CockpitFwd":
                case "CenterFuselage":
                case "EngineAftLeft":
                case "EngineAftRight":
                case "IntakeLeft":
                case "IntakeRight":
                case "TailConeAft":
                case "TailFin":
                case "WingRootLeft":
                case "WingRootRight":
                case "WingInnerLeft":
                case "WingInnerRight":
                case "WingOuterLeft":
                case "WingOuterRight":
                    return true;
                default:
                    return false;
            }
        }

        public static string StripZonePrefix(string name)
        {
            if (string.IsNullOrEmpty(name)) return "";
            return name.StartsWith("F4E_Zone_", StringComparison.Ordinal)
                ? name.Substring("F4E_Zone_".Length)
                : name;
        }

        public static ZoneBreachVariantSet GetVariants(string zoneOrPartName)
        {
            string z = StripZonePrefix(zoneOrPartName);
            ZoneVariants.TryGetValue(z, out var set);
            return set;
        }

        public static void PrewarmZoneVariants(string zoneName, Mesh intactMesh, bool[] isBodySkinPerTri)
        {
            if (string.IsNullOrEmpty(zoneName) || intactMesh == null || !SupportsSurgicalBreach(zoneName))
                return;
            if (ZoneVariants.ContainsKey(zoneName))
                return;

            var pockets = GetPocketsForZone(zoneName);
            if (pockets == null || pockets.Length == 0)
                return;

            BuildStageVariant(intactMesh, isBodySkinPerTri, pockets, stage: 2, zoneName + "_S2", out Mesh s2Mesh, out Mesh s2Edge);
            BuildStageVariant(intactMesh, isBodySkinPerTri, pockets, stage: 3, zoneName + "_S3", out Mesh s3Mesh, out Mesh s3Edge);

            ZoneVariants[zoneName] = new ZoneBreachVariantSet
            {
                IntactMesh = intactMesh,
                Stage2Mesh = s2Mesh ?? intactMesh,
                Stage2EdgeMesh = s2Edge,
                Stage3Mesh = s3Mesh ?? s2Mesh ?? intactMesh,
                Stage3EdgeMesh = s3Edge ?? s2Edge
            };
        }

        private static BreachPocketSpec[] GetPocketsForZone(string zoneName)
        {
            switch (zoneName)
            {
                case "CockpitFwd":
                    return new[]
                    {
                        // Port & starboard nose avionics cheek bays ahead of front windshield (Z = 5.95..7.55, above Vulcan pod)
                        new BreachPocketSpec
                        {
                            Center = new Vector3(-0.42f, 0.24f, 6.72f),
                            AxisU = Vector3.forward, AxisV = Vector3.up,
                            RadiusU = 0.62f, RadiusV = 0.24f,
                            MinY = -0.02f, MaxY = 0.56f, MinZ = 5.95f, MaxZ = 7.55f, MinAbsX = 0.20f, MaxAbsX = 0.66f,
                            StageMask = 2, Seed = 1.4f, CurlHeight = 0.022f
                        },
                        new BreachPocketSpec
                        {
                            Center = new Vector3(0.42f, 0.24f, 6.72f),
                            AxisU = Vector3.forward, AxisV = Vector3.up,
                            RadiusU = 0.60f, RadiusV = 0.24f,
                            MinY = -0.02f, MaxY = 0.56f, MinZ = 5.95f, MaxZ = 7.55f, MinAbsX = 0.20f, MaxAbsX = 0.66f,
                            StageMask = 3, Seed = 3.1f, CurlHeight = 0.024f
                        },
                        // Dorsal avionics/Fuel #1 spine behind rear WSO canopy (PivCanopyRear is at Z = 2.66m)
                        new BreachPocketSpec
                        {
                            Center = new Vector3(-0.08f, 1.62f, 1.88f),
                            AxisU = Vector3.forward, AxisV = Vector3.right,
                            RadiusU = 0.42f, RadiusV = 0.34f,
                            MinY = 1.25f, MaxY = 1.85f, MinZ = 1.42f, MaxZ = 2.34f, MinAbsX = 0f, MaxAbsX = 0.54f,
                            RequireUpperNormal = true, StageMask = 3, Seed = 5.2f, CurlHeight = 0.024f
                        }
                    };

                case "CenterFuselage":
                    return new[]
                    {
                        // Dorsal fuel cell spine tear + wide port & starboard J79 compressor cowling tears (preserves centerline pylon at |x| < 0.30)
                        new BreachPocketSpec
                        {
                            Center = new Vector3(0.06f, 1.56f, -0.68f),
                            AxisU = Vector3.forward, AxisV = Vector3.right,
                            RadiusU = 0.96f, RadiusV = 0.42f,
                            MinY = 1.08f, MaxY = 1.88f, MinZ = -2.35f, MaxZ = 1.05f, MinAbsX = 0f, MaxAbsX = 0.58f,
                            RequireUpperNormal = true, StageMask = 2, Seed = 2.2f, CurlHeight = 0.026f
                        },
                        new BreachPocketSpec
                        {
                            Center = new Vector3(-0.88f, 0.34f, -0.68f),
                            AxisU = Vector3.forward, AxisV = Vector3.up,
                            RadiusU = 0.95f, RadiusV = 0.38f,
                            MinY = -0.14f, MaxY = 0.92f, MinZ = -2.35f, MaxZ = 0.95f, MinAbsX = 0.30f, MaxAbsX = 1.32f,
                            StageMask = 2, Seed = 4.5f, CurlHeight = 0.025f
                        },
                        new BreachPocketSpec
                        {
                            Center = new Vector3(0.88f, 0.34f, -0.68f),
                            AxisU = Vector3.forward, AxisV = Vector3.up,
                            RadiusU = 0.95f, RadiusV = 0.38f,
                            MinY = -0.14f, MaxY = 0.92f, MinZ = -2.35f, MaxZ = 0.95f, MinAbsX = 0.30f, MaxAbsX = 1.32f,
                            StageMask = 2, Seed = 6.7f, CurlHeight = 0.025f
                        }
                    };

                case "EngineAftLeft":
                case "EngineAftRight":
                {
                    float s = zoneName.EndsWith("Left", StringComparison.Ordinal) ? -1f : 1f;
                    // Surgical cowling breaches exposing the 3D J79-GE-17A engine core while preserving forward/aft
                    // structural rings, dorsal spine, and belly keel so the nacelle never dissolves into empty space.
                    return new[]
                    {
                        new BreachPocketSpec
                        {
                            Center = new Vector3(s * 0.90f, 0.36f, -3.66f),
                            AxisU = Vector3.forward, AxisV = Vector3.up,
                            RadiusU = 0.62f, RadiusV = 0.28f,
                            MinY = 0.02f, MaxY = 0.86f, MinZ = -4.42f, MaxZ = -2.90f, MinAbsX = 0.36f, MaxAbsX = 1.28f,
                            StageMask = 2, Seed = s < 0 ? 1.9f : 4.2f, CurlHeight = 0.024f
                        },
                        new BreachPocketSpec
                        {
                            Center = new Vector3(s * 0.52f, 0.88f, -3.82f),
                            AxisU = Vector3.forward, AxisV = Vector3.right,
                            RadiusU = 0.50f, RadiusV = 0.24f,
                            MinY = 0.58f, MaxY = 1.30f, MinZ = -4.44f, MaxZ = -3.12f, MinAbsX = 0.20f, MaxAbsX = 0.90f,
                            RequireUpperNormal = true, StageMask = 3, Seed = s < 0 ? 7.1f : 2.8f, CurlHeight = 0.024f
                        }
                    };
                }

                case "IntakeLeft":
                case "IntakeRight":
                {
                    float s = zoneName.EndsWith("Left", StringComparison.Ordinal) ? -1f : 1f;
                    return new[]
                    {
                        new BreachPocketSpec
                        {
                            Center = new Vector3(s * 1.10f, 0.34f, 0.25f),
                            AxisU = Vector3.forward, AxisV = Vector3.up,
                            RadiusU = 0.74f, RadiusV = 0.25f,
                            MinY = 0.02f, MaxY = 0.76f, MinZ = -1.45f, MaxZ = 1.65f, MinAbsX = 0.76f, MaxAbsX = 1.35f,
                            StageMask = 2, Seed = s < 0 ? 3.5f : 5.7f, CurlHeight = 0.022f
                        },
                        new BreachPocketSpec
                        {
                            Center = new Vector3(s * 1.04f, 0.32f, -1.05f),
                            AxisU = Vector3.forward, AxisV = Vector3.up,
                            RadiusU = 0.62f, RadiusV = 0.24f,
                            MinY = 0.02f, MaxY = 0.76f, MinZ = -1.75f, MaxZ = -0.15f, MinAbsX = 0.76f, MaxAbsX = 1.35f,
                            StageMask = 3, Seed = s < 0 ? 6.1f : 1.3f, CurlHeight = 0.022f
                        }
                    };
                }

                case "TailConeAft":
                    return new[]
                    {
                        new BreachPocketSpec
                        {
                            Center = new Vector3(-0.44f, 0.98f, -6.15f),
                            AxisU = Vector3.forward, AxisV = Vector3.up,
                            RadiusU = 0.78f, RadiusV = 0.22f,
                            MinY = 0.76f, MaxY = 1.24f, MinZ = -7.05f, MaxZ = -5.25f, MinAbsX = 0.16f, MaxAbsX = 0.68f,
                            StageMask = 2, Seed = 2.9f, CurlHeight = 0.020f
                        },
                        new BreachPocketSpec
                        {
                            Center = new Vector3(0.44f, 0.98f, -6.15f),
                            AxisU = Vector3.forward, AxisV = Vector3.up,
                            RadiusU = 0.75f, RadiusV = 0.22f,
                            MinY = 0.76f, MaxY = 1.24f, MinZ = -7.05f, MaxZ = -5.25f, MinAbsX = 0.16f, MaxAbsX = 0.68f,
                            StageMask = 3, Seed = 5.4f, CurlHeight = 0.020f
                        }
                    };

                case "TailFin":
                    return new[]
                    {
                        new BreachPocketSpec
                        {
                            Center = new Vector3(0f, 1.92f, -6.58f),
                            AxisU = Vector3.forward, AxisV = Vector3.up,
                            RadiusU = 0.52f, RadiusV = 0.28f,
                            MinY = 1.52f, MaxY = 2.38f, MinZ = -7.32f, MaxZ = -5.75f, MinAbsX = 0f, MaxAbsX = 0.24f,
                            StageMask = 2, Seed = 4.1f, CurlHeight = 0.018f
                        },
                        new BreachPocketSpec
                        {
                            Center = new Vector3(0f, 2.48f, -7.28f),
                            AxisU = Vector3.forward, AxisV = Vector3.up,
                            RadiusU = 0.42f, RadiusV = 0.24f,
                            MinY = 2.12f, MaxY = 2.86f, MinZ = -7.95f, MaxZ = -6.58f, MinAbsX = 0f, MaxAbsX = 0.24f,
                            StageMask = 3, Seed = 7.4f, CurlHeight = 0.017f
                        }
                    };

                case "WingRootLeft":
                case "WingRootRight":
                {
                    float s = zoneName.EndsWith("Left", StringComparison.Ordinal) ? -1f : 1f;
                    return new[]
                    {
                        // Upper wing root pocket ONLY (strictly preserves bottom pylons, flaps & root fillet)
                        new BreachPocketSpec
                        {
                            Center = new Vector3(s * 1.72f, 0.10f, -1.48f),
                            AxisU = Vector3.right, AxisV = Vector3.forward,
                            RadiusU = 0.30f, RadiusV = 0.56f,
                            MinY = -0.02f, MaxY = 0.32f, MinZ = -2.18f, MaxZ = -0.78f, MinAbsX = 1.36f, MaxAbsX = 2.08f,
                            RequireUpperNormal = true, StageMask = 2, Seed = s < 0 ? 1.7f : 4.9f, CurlHeight = 0.020f
                        }
                    };
                }

                case "WingInnerLeft":
                case "WingInnerRight":
                {
                    float s = zoneName.EndsWith("Left", StringComparison.Ordinal) ? -1f : 1f;
                    return new[]
                    {
                        // Inboard bay pocket & mid-outboard bay pocket strictly on upper skin ahead of spoiler well (Z > -2.42)
                        new BreachPocketSpec
                        {
                            Center = new Vector3(s * 2.66f, 0.08f, -1.86f),
                            AxisU = Vector3.right, AxisV = Vector3.forward,
                            RadiusU = 0.42f, RadiusV = 0.44f,
                            MinY = -0.02f, MaxY = 0.26f, MinZ = -2.36f, MaxZ = -1.24f, MinAbsX = 2.20f, MaxAbsX = 3.12f,
                            RequireUpperNormal = true, StageMask = 2, Seed = s < 0 ? 2.5f : 5.8f, CurlHeight = 0.018f
                        },
                        new BreachPocketSpec
                        {
                            Center = new Vector3(s * 3.55f, 0.06f, -2.02f),
                            AxisU = Vector3.right, AxisV = Vector3.forward,
                            RadiusU = 0.34f, RadiusV = 0.32f,
                            MinY = -0.03f, MaxY = 0.24f, MinZ = -2.36f, MaxZ = -1.55f, MinAbsX = 3.16f, MaxAbsX = 3.96f,
                            RequireUpperNormal = true, StageMask = 3, Seed = s < 0 ? 6.3f : 1.1f, CurlHeight = 0.017f
                        }
                    };
                }

                case "WingOuterLeft":
                case "WingOuterRight":
                {
                    float s = zoneName.EndsWith("Left", StringComparison.Ordinal) ? -1f : 1f;
                    return new[]
                    {
                        new BreachPocketSpec
                        {
                            Center = new Vector3(s * 4.52f, 0.14f, -2.36f),
                            AxisU = Vector3.right, AxisV = Vector3.forward,
                            RadiusU = 0.30f, RadiusV = 0.38f,
                            MinY = 0.01f, MaxY = 0.34f, MinZ = -2.92f, MaxZ = -1.78f, MinAbsX = 4.18f, MaxAbsX = 4.92f,
                            RequireUpperNormal = true, StageMask = 2, Seed = s < 0 ? 3.8f : 7.0f, CurlHeight = 0.015f
                        }
                    };
                }

                default:
                    return null;
            }
        }

        private struct SubTri
        {
            public Vector3 V0, V1, V2;
            public Vector3 N0, N1, N2;
            public Vector4 T0, T1, T2;
            public Vector2 U0, U1, U2;
            public bool CanCut;
        }

        private struct CutEdgeSeg
        {
            public Vector3 A, B;
            public Vector3 OutNorm;
            public Vector3 PocketCenter;
            public float CurlHeight;
        }

        private static bool TryEvalInsideCut(
            BreachPocketSpec[] pockets,
            int stage,
            Vector3 c,
            Vector3 avgN,
            out BreachPocketSpec matchedPocket)
        {
            float scale = stage <= 2 ? 0.76f : 1.0f;
            float ax = Mathf.Abs(c.x);
            for (int i = 0; i < pockets.Length; i++)
            {
                var p = pockets[i];
                if (p.StageMask > stage) continue;
                if (p.RequireUpperNormal && avgN.y < 0.30f) continue;
                if (c.y < p.MinY || c.y > p.MaxY) continue;
                if (c.z < p.MinZ || c.z > p.MaxZ) continue;
                if (ax < p.MinAbsX || ax > p.MaxAbsX) continue;

                Vector3 d = c - p.Center;
                float u = Vector3.Dot(d, p.AxisU);
                float v = Vector3.Dot(d, p.AxisV);
                float ru = Mathf.Max(0.05f, p.RadiusU * scale);
                float rv = Mathf.Max(0.05f, p.RadiusV * scale);
                float rNorm = Mathf.Sqrt((u / ru) * (u / ru) + (v / rv) * (v / rv));
                float ang = Mathf.Atan2(v, u);
                float jag = 1.0f + 0.16f * Mathf.Sin(ang * 5f + p.Seed) + 0.09f * Mathf.Cos(ang * 11f - p.Seed * 1.7f);
                if (rNorm <= jag)
                {
                    matchedPocket = p;
                    return true;
                }
            }
            matchedPocket = default;
            return false;
        }

        private static bool NearAnyPocket(BreachPocketSpec[] pockets, int stage, Vector3 v0, Vector3 v1, Vector3 v2)
        {
            Vector3 c = (v0 + v1 + v2) * (1f / 3f);
            float triR = Mathf.Max(Vector3.Distance(c, v0), Mathf.Max(Vector3.Distance(c, v1), Vector3.Distance(c, v2)));
            float scale = stage <= 2 ? 0.80f : 1.05f;
            for (int i = 0; i < pockets.Length; i++)
            {
                var p = pockets[i];
                if (p.StageMask > stage) continue;
                Vector3 d = c - p.Center;
                float u = Mathf.Abs(Vector3.Dot(d, p.AxisU));
                float v = Mathf.Abs(Vector3.Dot(d, p.AxisV));
                float maxR = Mathf.Max(p.RadiusU, p.RadiusV) * scale * 1.38f + triR;
                if (u <= maxR && v <= maxR && Mathf.Abs(c.y - p.Center.y) <= (p.MaxY - p.MinY) + triR + 0.30f)
                    return true;
            }
            return false;
        }

        private static void SubdivideTriRecursive(SubTri tri, int depth, List<SubTri> outList)
        {
            if (depth <= 0)
            {
                outList.Add(tri);
                return;
            }

            Vector3 v01 = (tri.V0 + tri.V1) * 0.5f;
            Vector3 v12 = (tri.V1 + tri.V2) * 0.5f;
            Vector3 v20 = (tri.V2 + tri.V0) * 0.5f;

            Vector3 n01 = (tri.N0 + tri.N1).normalized;
            Vector3 n12 = (tri.N1 + tri.N2).normalized;
            Vector3 n20 = (tri.N2 + tri.N0).normalized;

            Vector4 t01 = (tri.T0 + tri.T1) * 0.5f;
            Vector4 t12 = (tri.T1 + tri.T2) * 0.5f;
            Vector4 t20 = (tri.T2 + tri.T0) * 0.5f;

            Vector2 u01 = (tri.U0 + tri.U1) * 0.5f;
            Vector2 u12 = (tri.U1 + tri.U2) * 0.5f;
            Vector2 u20 = (tri.U2 + tri.U0) * 0.5f;

            bool c = tri.CanCut;
            SubdivideTriRecursive(new SubTri { V0 = tri.V0, V1 = v01, V2 = v20, N0 = tri.N0, N1 = n01, N2 = n20, T0 = tri.T0, T1 = t01, T2 = t20, U0 = tri.U0, U1 = u01, U2 = u20, CanCut = c }, depth - 1, outList);
            SubdivideTriRecursive(new SubTri { V0 = v01, V1 = tri.V1, V2 = v12, N0 = n01, N1 = tri.N1, N2 = n12, T0 = t01, T1 = tri.T1, T2 = t12, U0 = u01, U1 = tri.U1, U2 = u12, CanCut = c }, depth - 1, outList);
            SubdivideTriRecursive(new SubTri { V0 = v20, V1 = v12, V2 = tri.V2, N0 = n20, N1 = n12, N2 = tri.N2, T0 = t20, T1 = t12, T2 = tri.T2, U0 = u20, U1 = u12, U2 = tri.U2, CanCut = c }, depth - 1, outList);
            SubdivideTriRecursive(new SubTri { V0 = v01, V1 = v12, V2 = v20, N0 = n01, N1 = n12, N2 = n20, T0 = t01, T1 = t12, T2 = t20, U0 = u01, U1 = u12, U2 = u20, CanCut = c }, depth - 1, outList);
        }

        private static long QuantPosKey(Vector3 v)
        {
            long x = Mathf.RoundToInt(v.x * 2000f);
            long y = Mathf.RoundToInt(v.y * 2000f);
            long z = Mathf.RoundToInt(v.z * 2000f);
            return ((x & 0xFFFFFL) << 40) | ((y & 0xFFFFFL) << 20) | (z & 0xFFFFFL);
        }

        private static (long, long) UnorderedEdgeKey(Vector3 a, Vector3 b)
        {
            long ka = QuantPosKey(a);
            long kb = QuantPosKey(b);
            return ka < kb ? (ka, kb) : (kb, ka);
        }

        private static void BuildStageVariant(
            Mesh srcMesh,
            bool[] isBodySkinPerTri,
            BreachPocketSpec[] pockets,
            int stage,
            string baseName,
            out Mesh breachedMesh,
            out Mesh edgeCurlMesh)
        {
            Vector3[] verts = srcMesh.vertices;
            Vector3[] norms = srcMesh.normals;
            Vector4[] tangs = srcMesh.tangents;
            Vector2[] uvs = srcMesh.uv;
            int[] tris = srcMesh.triangles;

            bool hasNorms = norms != null && norms.Length == verts.Length;
            bool hasTangs = tangs != null && tangs.Length == verts.Length;
            bool hasUvs = uvs != null && uvs.Length == verts.Length;
            int rawTriCount = tris.Length / 3;

            var mVerts = new List<Vector3>(verts.Length + 512);
            var mNorms = new List<Vector3>(verts.Length + 512);
            var mTangs = new List<Vector4>(verts.Length + 512);
            var mUvs = new List<Vector2>(verts.Length + 512);
            var mTris = new List<int>(tris.Length + 1024);

            var keptEdges = new HashSet<(long, long)>();
            var cutEdgeList = new List<CutEdgeSeg>(128);
            var subScratch = new List<SubTri>(16);

            // Cache existing vertices directly; append interpolated split vertices only on subdivided triangles
            mVerts.AddRange(verts);
            if (hasNorms) mNorms.AddRange(norms);
            if (hasTangs) mTangs.AddRange(tangs);
            if (hasUvs) mUvs.AddRange(uvs);

            int AddInterpVertex(Vector3 v, Vector3 n, Vector4 tg, Vector2 uv)
            {
                int idx = mVerts.Count;
                mVerts.Add(v);
                if (hasNorms) mNorms.Add(n);
                if (hasTangs) mTangs.Add(tg);
                if (hasUvs) mUvs.Add(uv);
                return idx;
            }

            for (int t = 0; t < tris.Length; t += 3)
            {
                int ti = t / 3;
                int i0 = tris[t], i1 = tris[t + 1], i2 = tris[t + 2];
                bool canCut = isBodySkinPerTri != null && ti < isBodySkinPerTri.Length ? isBodySkinPerTri[ti] : true;

                Vector3 v0 = verts[i0], v1 = verts[i1], v2 = verts[i2];
                Vector3 triC = (v0 + v1 + v2) * (1f / 3f);
                // Strictly never cut any weapon pylon, missile rail, or belly pylon appendage
                if (triC.y < -0.05f && (Mathf.Abs(triC.x) < 0.26f || (Mathf.Abs(triC.x) > 1.85f && triC.y < -0.08f)))
                    canCut = false;
                if (!canCut || !NearAnyPocket(pockets, stage, v0, v1, v2))
                {
                    mTris.Add(i0);
                    mTris.Add(i1);
                    mTris.Add(i2);
                    if (canCut)
                    {
                        keptEdges.Add(UnorderedEdgeKey(v0, v1));
                        keptEdges.Add(UnorderedEdgeKey(v1, v2));
                        keptEdges.Add(UnorderedEdgeKey(v2, v0));
                    }
                    continue;
                }

                Vector3 n0 = hasNorms ? norms[i0] : Vector3.up;
                Vector3 n1 = hasNorms ? norms[i1] : Vector3.up;
                Vector3 n2 = hasNorms ? norms[i2] : Vector3.up;
                Vector4 tg0 = hasTangs ? tangs[i0] : new Vector4(1, 0, 0, 1);
                Vector4 tg1 = hasTangs ? tangs[i1] : new Vector4(1, 0, 0, 1);
                Vector4 tg2 = hasTangs ? tangs[i2] : new Vector4(1, 0, 0, 1);
                Vector2 u0 = hasUvs ? uvs[i0] : Vector2.zero;
                Vector2 u1 = hasUvs ? uvs[i1] : Vector2.zero;
                Vector2 u2 = hasUvs ? uvs[i2] : Vector2.zero;

                subScratch.Clear();
                float triRad = Mathf.Max(
                    Vector3.Distance(v0, v1),
                    Mathf.Max(Vector3.Distance(v1, v2), Vector3.Distance(v2, v0)));
                int subDepth = triRad > 0.55f ? 3 : 2;
                SubdivideTriRecursive(
                    new SubTri { V0 = v0, V1 = v1, V2 = v2, N0 = n0, N1 = n1, N2 = n2, T0 = tg0, T1 = tg1, T2 = tg2, U0 = u0, U1 = u1, U2 = u2, CanCut = canCut },
                    depth: subDepth,
                    subScratch);

                for (int s = 0; s < subScratch.Count; s++)
                {
                    var st = subScratch[s];
                    Vector3 sc = (st.V0 + st.V1 + st.V2) * (1f / 3f);
                    Vector3 sn = ((st.N0 + st.N1 + st.N2) * (1f / 3f)).normalized;
                    if (sn.sqrMagnitude < 0.05f)
                        sn = Vector3.Cross(st.V1 - st.V0, st.V2 - st.V0).normalized;

                    if (TryEvalInsideCut(pockets, stage, sc, sn, out var hitPocket))
                    {
                        cutEdgeList.Add(new CutEdgeSeg { A = st.V0, B = st.V1, OutNorm = sn, PocketCenter = hitPocket.Center, CurlHeight = hitPocket.CurlHeight });
                        cutEdgeList.Add(new CutEdgeSeg { A = st.V1, B = st.V2, OutNorm = sn, PocketCenter = hitPocket.Center, CurlHeight = hitPocket.CurlHeight });
                        cutEdgeList.Add(new CutEdgeSeg { A = st.V2, B = st.V0, OutNorm = sn, PocketCenter = hitPocket.Center, CurlHeight = hitPocket.CurlHeight });
                    }
                    else
                    {
                        int a = AddInterpVertex(st.V0, st.N0, st.T0, st.U0);
                        int b = AddInterpVertex(st.V1, st.N1, st.T1, st.U1);
                        int c = AddInterpVertex(st.V2, st.N2, st.T2, st.U2);
                        mTris.Add(a);
                        mTris.Add(b);
                        mTris.Add(c);
                        keptEdges.Add(UnorderedEdgeKey(st.V0, st.V1));
                        keptEdges.Add(UnorderedEdgeKey(st.V1, st.V2));
                        keptEdges.Add(UnorderedEdgeKey(st.V2, st.V0));
                    }
                }
            }

            breachedMesh = new Mesh { name = baseName + "_Mesh" };
            if (mVerts.Count > 65000)
                breachedMesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            breachedMesh.SetVertices(mVerts);
            if (hasNorms) breachedMesh.SetNormals(mNorms);
            if (hasTangs) breachedMesh.SetTangents(mTangs);
            if (hasUvs) breachedMesh.SetUVs(0, mUvs);
            breachedMesh.SetTriangles(mTris, 0);
            if (!hasNorms) breachedMesh.RecalculateNormals();
            if (!hasTangs) breachedMesh.RecalculateTangents();
            breachedMesh.RecalculateBounds();

            // Build 3D charred torn-metal petals + inward bevel rim strictly along the true kept/cut perimeter edges
            var eb = new F4Loader.CockpitMeshBuilder();
            var emitted = new HashSet<(long, long)>();
            Rect uvTorn = new Rect(0.52f, 0.02f, 0.46f, 0.22f);

            for (int e = 0; e < cutEdgeList.Count; e++)
            {
                var seg = cutEdgeList[e];
                var ek = UnorderedEdgeKey(seg.A, seg.B);
                if (!keptEdges.Contains(ek) || !emitted.Add(ek))
                    continue;

                Vector3 mid = (seg.A + seg.B) * 0.5f;
                Vector3 edgeDir = seg.B - seg.A;
                if (edgeDir.sqrMagnitude < 1e-6f) continue;

                Vector3 outN = seg.OutNorm.sqrMagnitude > 0.05f ? seg.OutNorm.normalized : Vector3.up;
                Vector3 inPlane = (mid - seg.PocketCenter);
                inPlane -= outN * Vector3.Dot(inPlane, outN);
                Vector3 peelDir = (inPlane.sqrMagnitude > 1e-5f ? inPlane.normalized : Vector3.up);

                // Charred inward flange sealing the cut skin edge thickness + flared outer jagged aluminum curl
                float h = seg.CurlHeight;
                Vector3 aBase = seg.A + outN * 0.002f;
                Vector3 bBase = seg.B + outN * 0.002f;
                Vector3 mTipOuter = mid + outN * (h * 0.95f) + peelDir * (h * 0.85f) - Vector3.forward * (h * 0.45f);
                Vector3 aIn = seg.A - outN * 0.018f - peelDir * 0.004f;
                Vector3 bIn = seg.B - outN * 0.018f - peelDir * 0.004f;

                eb.Tri(aBase, bBase, mTipOuter, outN,
                    new Vector2(uvTorn.xMin + 0.04f, uvTorn.yMin + 0.02f),
                    new Vector2(uvTorn.xMax - 0.04f, uvTorn.yMin + 0.02f),
                    new Vector2(uvTorn.center.x, uvTorn.yMax - 0.02f));
                eb.Quad(aBase, bBase, bIn, aIn, peelDir,
                    new Vector2(uvTorn.xMin + 0.02f, uvTorn.yMax - 0.03f),
                    new Vector2(uvTorn.xMax - 0.02f, uvTorn.yMax - 0.03f),
                    new Vector2(uvTorn.xMax - 0.02f, uvTorn.yMin + 0.02f),
                    new Vector2(uvTorn.xMin + 0.02f, uvTorn.yMin + 0.02f));
            }

            edgeCurlMesh = eb.V.Count >= 3 ? eb.ToMesh(baseName + "_CurlEdges") : null;
        }

        private static bool SampleWingEnvelopeY(Vector3[] verts, int[] tris, float px, float pz, out float yBot, out float yTop)
        {
            float minH = float.MaxValue;
            float maxH = float.MinValue;
            int hits = 0;

            for (int t = 0; t < tris.Length; t += 3)
            {
                Vector3 v0 = verts[tris[t]], v1 = verts[tris[t + 1]], v2 = verts[tris[t + 2]];
                float minX = Mathf.Min(v0.x, Mathf.Min(v1.x, v2.x));
                float maxX = Mathf.Max(v0.x, Mathf.Max(v1.x, v2.x));
                if (px < minX || px > maxX) continue;
                float minZ = Mathf.Min(v0.z, Mathf.Min(v1.z, v2.z));
                float maxZ = Mathf.Max(v0.z, Mathf.Max(v1.z, v2.z));
                if (pz < minZ || pz > maxZ) continue;

                float denom = (v1.z - v2.z) * (v0.x - v2.x) + (v2.x - v1.x) * (v0.z - v2.z);
                if (Mathf.Abs(denom) < 1e-6f) continue;

                float w0 = ((v1.z - v2.z) * (px - v2.x) + (v2.x - v1.x) * (pz - v2.z)) / denom;
                float w1 = ((v2.z - v0.z) * (px - v2.x) + (v0.x - v2.x) * (pz - v2.z)) / denom;
                float w2 = 1f - w0 - w1;
                if (w0 >= -0.02f && w1 >= -0.02f && w2 >= -0.02f)
                {
                    float y = w0 * v0.y + w1 * v1.y + w2 * v2.y;
                    if (y < -0.18f || y > 0.34f) continue; // Filter out any pylon appendage below wing skin
                    if (y < minH) minH = y;
                    if (y > maxH) maxH = y;
                    hits++;
                }
            }

            if (hits >= 2 && maxH > minH + 0.015f)
            {
                yBot = minH;
                yTop = maxH;
                return true;
            }
            yBot = -0.06f;
            yTop = 0.06f;
            return false;
        }

        private static bool ShouldGenerateConformalInnerHull(string partName, string zoneName)
        {
            if (string.IsNullOrEmpty(partName)) return false;
            if (zoneName == "NozzleLeft" || zoneName == "NozzleRight") return false;
            if (partName.StartsWith("F4E_Pylon_", StringComparison.Ordinal) ||
                partName.StartsWith("F4E_Canopy", StringComparison.Ordinal) ||
                partName.StartsWith("F4E_BoardingLadder", StringComparison.Ordinal) ||
                partName.StartsWith("F4E_Gear", StringComparison.Ordinal) ||
                partName.StartsWith("F4E_Wheel", StringComparison.Ordinal) ||
                partName.StartsWith("F4E_Airbrake", StringComparison.Ordinal) ||
                partName.StartsWith("F4E_AuxDoor", StringComparison.Ordinal) ||
                partName.StartsWith("F4E_InletRamp", StringComparison.Ordinal) ||
                partName.StartsWith("F4E_Slat_", StringComparison.Ordinal) ||
                partName.StartsWith("F4E_Spoiler", StringComparison.Ordinal))
            {
                return false;
            }
            return true;
        }

        /// <summary>
        /// Auto-generates a strictly-interior conformal riveted zinc-chromate structural inner hull
        /// directly from a zone or control surface mesh so NO battle-damage puncture anywhere on the
        /// aircraft can ever show through to empty sky or ground, while keeping surgical 3D machinery
        /// breach pockets open so the recessed J79 engines, fuel cells, and wing spars shine through.
        /// </summary>
        private static Mesh GetOrBuildConformalInnerHull(Mesh sourceMesh, string partName, string zoneName)
        {
            if (sourceMesh == null || !ShouldGenerateConformalInnerHull(partName, zoneName))
                return null;
            if (InnerHullCache.TryGetValue(partName, out Mesh cached))
                return cached;

            Vector3[] srcVerts = sourceMesh.vertices;
            int[] srcTris = sourceMesh.triangles;
            if (srcVerts == null || srcVerts.Length < 3 || srcTris == null || srcTris.Length < 3)
                return null;

            // 1. Accumulate smooth area-weighted normals across welded vertex positions so seams stay watertight
            var smoothNorms = new Dictionary<long, Vector3>(srcVerts.Length);
            for (int t = 0; t < srcTris.Length; t += 3)
            {
                Vector3 v0 = srcVerts[srcTris[t]];
                Vector3 v1 = srcVerts[srcTris[t + 1]];
                Vector3 v2 = srcVerts[srcTris[t + 2]];
                Vector3 fn = Vector3.Cross(v1 - v0, v2 - v0);
                if (fn.sqrMagnitude < 1e-12f) continue;

                long k0 = QuantPosKey(v0), k1 = QuantPosKey(v1), k2 = QuantPosKey(v2);
                smoothNorms[k0] = (smoothNorms.TryGetValue(k0, out var a0) ? a0 : Vector3.zero) + fn;
                smoothNorms[k1] = (smoothNorms.TryGetValue(k1, out var a1) ? a1 : Vector3.zero) + fn;
                smoothNorms[k2] = (smoothNorms.TryGetValue(k2, out var a2) ? a2 : Vector3.zero) + fn;
            }

            bool isVertFin = (zoneName == "TailFin" || zoneName == "TailFinCap" || partName == "F4E_Rudder_Pivot");
            bool isThinSurf = (partName.StartsWith("F4E_Stab", StringComparison.Ordinal) ||
                               partName.StartsWith("F4E_Flap", StringComparison.Ordinal) ||
                               partName.StartsWith("F4E_Aileron", StringComparison.Ordinal) ||
                               zoneName.StartsWith("WingTip", StringComparison.Ordinal) ||
                               zoneName.StartsWith("Slat", StringComparison.Ordinal));
            bool isWingBox = (zoneName.StartsWith("WingRoot", StringComparison.Ordinal) ||
                              zoneName.StartsWith("WingInner", StringComparison.Ordinal) ||
                              zoneName.StartsWith("WingOuter", StringComparison.Ordinal));
            bool isCockpitFwd = (zoneName == "CockpitFwd");

            // Exclude Stage-3 surgical breach pockets ONLY on zones with deep recessed 3D machinery behind them
            // (TailFin keeps its full-height conformal shear web behind the 3D titanium spars!)
            BreachPocketSpec[] carvePockets = (!isVertFin && SupportsSurgicalBreach(zoneName))
                ? GetPocketsForZone(zoneName)
                : null;

            float baseInset = isVertFin ? 0.016f : (isThinSurf ? 0.006f : (isWingBox ? 0.010f : 0.020f));
            Bounds mb = sourceMesh.bounds;
            Vector3 bCenter = mb.center;

            Vector3 InsetVertex(Vector3 v)
            {
                Vector3 n = smoothNorms.TryGetValue(QuantPosKey(v), out var sn) && sn.sqrMagnitude > 1e-10f
                    ? sn.normalized
                    : Vector3.up;

                if (isVertFin)
                {
                    if (Mathf.Abs(v.x) <= 0.16f)
                    {
                        // Pull strictly into the vertical fin's center shear-web plane (zero poke-out even at 4cm fin tip!)
                        return new Vector3(v.x * 0.22f, v.y - n.y * 0.006f, v.z - n.z * 0.006f);
                    }
                    return v - n * 0.018f;
                }

                if (isThinSurf)
                {
                    Vector3 pulled = v - n * baseInset;
                    // Gentle 1.5% pull toward local surface center prevents sharp trailing edges from ever poking out
                    return Vector3.Lerp(pulled, bCenter, 0.015f);
                }

                if (isWingBox)
                {
                    // Clamp Y inset so upper/lower wing skins never cross near thin trailing/leading edges
                    float dy = -n.y * baseInset;
                    return new Vector3(v.x - n.x * (baseInset * 0.65f), v.y + dy, v.z - n.z * (baseInset * 0.65f));
                }

                return v - n * baseInset;
            }

            var outV = new List<Vector3>(srcTris.Length);
            var outN = new List<Vector3>(srcTris.Length);
            var outUV = new List<Vector2>(srcTris.Length);
            var outT = new List<int>(srcTris.Length);

            // Map every inner hull triangle cleanly into the riveted olive zinc-chromate panel strip of f4e_damage_internal.png
            const float uvU0 = 0.02f, uvU1 = 0.98f;
            const float uvV0 = 0.768f, uvV1 = 0.952f;
            const float tileScale = 1.05f;

            for (int t = 0; t < srcTris.Length; t += 3)
            {
                Vector3 v0 = srcVerts[srcTris[t]];
                Vector3 v1 = srcVerts[srcTris[t + 1]];
                Vector3 v2 = srcVerts[srcTris[t + 2]];
                Vector3 rawCross = Vector3.Cross(v1 - v0, v2 - v0);
                if (rawCross.sqrMagnitude < 1e-10f) continue;
                Vector3 rawN = rawCross.normalized;
                Vector3 c = (v0 + v1 + v2) * (1f / 3f);

                // Strictly keep CockpitFwd's open cockpit canopy & windshield bay (Z=2.20..6.32) 100% clear for pilot & WSO visibility
                if (isCockpitFwd && c.z >= 2.20f && c.z <= 6.32f && c.y >= 0.20f)
                    continue;

                // Keep external weapon pylon stubs out of the inner hull
                if (!isThinSurf && !isVertFin && c.y < -0.26f && (Mathf.Abs(c.x) < 0.25f || Mathf.Abs(c.x) > 1.85f))
                    continue;

                // Keep recessed 3D machinery windows (J79 bays, dorsal fuel cells, wingbox spars) open
                if (carvePockets != null && TryEvalInsideCut(carvePockets, stage: 3, c, rawN, out _))
                    continue;

                Vector3 p0 = InsetVertex(v0);
                Vector3 p1 = InsetVertex(v1);
                Vector3 p2 = InsetVertex(v2);

                Vector3 newCross = Vector3.Cross(p1 - p0, p2 - p0);
                if (newCross.sqrMagnitude < 1e-10f) continue;
                Vector3 newN = newCross.normalized;
                // Skip inverted/collapsed slivers near razor-thin edges
                if (Vector3.Dot(newN, rawN) < 0.15f) continue;

                // Triplanar local UV without wrap-seam distortion across a triangle
                float ax = Mathf.Abs(rawN.x), ay = Mathf.Abs(rawN.y), az = Mathf.Abs(rawN.z);
                Vector2 Proj(Vector3 p)
                {
                    if (ax >= ay && ax >= az) return new Vector2(p.z * tileScale, p.y * tileScale);
                    if (ay >= ax && ay >= az) return new Vector2(p.x * tileScale, p.z * tileScale);
                    return new Vector2(p.x * tileScale, p.y * tileScale);
                }

                Vector2 q0 = Proj(p0), q1 = Proj(p1), q2 = Proj(p2);
                Vector2 qBase = new Vector2(Mathf.Floor((q0.x + q1.x + q2.x) / 3f), Mathf.Floor((q0.y + q1.y + q2.y) / 3f));
                Vector2 MapUV(Vector2 q)
                {
                    float lu = Mathf.Clamp01(q.x - qBase.x);
                    float lv = Mathf.Clamp01(q.y - qBase.y);
                    return new Vector2(Mathf.Lerp(uvU0, uvU1, lu), Mathf.Lerp(uvV0, uvV1, lv));
                }

                int idx = outV.Count;
                outV.Add(p0); outV.Add(p1); outV.Add(p2);
                outN.Add(newN); outN.Add(newN); outN.Add(newN);
                outUV.Add(MapUV(q0)); outUV.Add(MapUV(q1)); outUV.Add(MapUV(q2));
                outT.Add(idx); outT.Add(idx + 1); outT.Add(idx + 2);
            }

            if (outV.Count < 3)
            {
                InnerHullCache[partName] = null;
                return null;
            }

            var mesh = new Mesh { name = partName + "_InnerHullMesh" };
            if (outV.Count > 65000)
                mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            mesh.SetVertices(outV);
            mesh.SetNormals(outN);
            mesh.SetUVs(0, outUV);
            mesh.SetTriangles(outT, 0);
            mesh.RecalculateTangents();
            mesh.RecalculateBounds();
            InnerHullCache[partName] = mesh;
            return mesh;
        }

        public static void AttachInternalBay(
            Transform zoneTransform,
            Mesh sourceMesh,
            int layer,
            string partName,
            F4DamageNode dmgNode)
        {
            if (zoneTransform == null || string.IsNullOrEmpty(partName) || dmgNode == null)
                return;

            string zoneName = StripZonePrefix(partName);

            var liner = new F4Loader.CockpitMeshBuilder();
            var hw = new F4Loader.CockpitMeshBuilder();

            Rect uvSparWeb     = new Rect(0.02f, 0.76f, 0.96f, 0.22f);
            Rect uvTiFlange    = new Rect(0.02f, 0.96f, 0.96f, 0.035f);
            Rect uvJ79Cold     = new Rect(0.02f, 0.51f, 0.46f, 0.23f);
            Rect uvJ79Hot      = new Rect(0.50f, 0.51f, 0.48f, 0.23f);
            Rect uvAvionicsBay = new Rect(0.01f, 0.26f, 0.48f, 0.23f);
            Rect uvVulcanSteel = new Rect(0.51f, 0.26f, 0.24f, 0.23f);
            Rect uvAmmoDrum    = new Rect(0.76f, 0.26f, 0.23f, 0.23f);
            Rect uvBayPanel    = new Rect(0.03f, 0.77f, 0.92f, 0.19f);

            switch (zoneName)
            {
                case "CockpitFwd":
                {
                    // 1) Forward Nose Avionics Bay ahead of front windshield (Z = 5.92..7.58, Y = 0.00..0.48)
                    liner.AxisBox(new Vector3(0f, 0.01f, 6.75f), new Vector3(0.56f, 0.03f, 1.66f), uvBayPanel); // Floor sealing above Vulcan
                    liner.AxisBox(new Vector3(0f, 0.24f, 6.75f), new Vector3(0.12f, 0.44f, 1.62f), uvBayPanel); // Center electronics keel spine
                    liner.AxisBox(new Vector3(0f, 0.24f, 5.94f), new Vector3(0.68f, 0.46f, 0.045f), uvBayPanel); // Aft avionics firewall (seals from cockpit)
                    liner.AxisBox(new Vector3(0f, 0.24f, 7.56f), new Vector3(0.50f, 0.38f, 0.045f), uvBayPanel); // Fwd radar bulkhead
                    hw.AxisBox(new Vector3(0f, 0.22f, 6.28f), new Vector3(0.54f, 0.36f, 0.026f), uvTiFlange);
                    hw.AxisBox(new Vector3(0f, 0.22f, 6.74f), new Vector3(0.50f, 0.34f, 0.026f), uvTiFlange);
                    hw.AxisBox(new Vector3(0f, 0.22f, 7.20f), new Vector3(0.44f, 0.28f, 0.026f), uvTiFlange);
                    // Central M61A1 20mm rotary ammunition drum cylinder behind radar bulkhead
                    hw.Cylinder(new Vector3(0f, 0.18f, 6.45f), 0.165f, 0.62f, 2, 16, uvAmmoDrum);
                    for (int side = -1; side <= 1; side += 2)
                    {
                        float ax = side * 0.23f;
                        hw.AxisBox(new Vector3(ax, 0.15f, 6.18f), new Vector3(0.15f, 0.17f, 0.34f), uvAvionicsBay);
                        hw.AxisBox(new Vector3(ax, 0.29f, 6.68f), new Vector3(0.14f, 0.15f, 0.40f), uvAmmoDrum);
                        hw.AxisBox(new Vector3(ax, 0.16f, 7.22f), new Vector3(0.12f, 0.16f, 0.36f), uvJ79Cold);
                        hw.CylinderBetween(new Vector3(side * 0.15f, 0.35f, 5.98f), new Vector3(side * 0.14f, 0.33f, 7.52f), 0.016f, 8, uvSparWeb);
                        hw.CylinderBetween(new Vector3(side * 0.31f, 0.09f, 5.98f), new Vector3(side * 0.27f, 0.09f, 7.52f), 0.013f, 8, uvTiFlange);
                    }

                    // 2) Aft-of-WSO Dorsal Spine Bay (Z = 1.40..2.40, Y = 1.12..1.52 — strictly inside curved dorsal spine)
                    liner.AxisBox(new Vector3(0f, 1.14f, 1.90f), new Vector3(0.70f, 0.04f, 0.98f), uvBayPanel);
                    liner.AxisBox(new Vector3(0f, 1.33f, 1.42f), new Vector3(0.60f, 0.38f, 0.045f), uvBayPanel);
                    liner.AxisBox(new Vector3(0f, 1.33f, 2.38f), new Vector3(0.60f, 0.38f, 0.045f), uvBayPanel);
                    hw.Cylinder(new Vector3(0f, 1.33f, 1.90f), 0.19f, 0.86f, 2, 16, uvSparWeb);
                    hw.AxisBox(new Vector3(0f, 1.33f, 1.66f), new Vector3(0.58f, 0.36f, 0.026f), uvTiFlange);
                    hw.AxisBox(new Vector3(0f, 1.33f, 1.90f), new Vector3(0.58f, 0.36f, 0.026f), uvSparWeb);
                    hw.AxisBox(new Vector3(0f, 1.33f, 2.14f), new Vector3(0.58f, 0.36f, 0.026f), uvTiFlange);
                    hw.CylinderBetween(new Vector3(-0.24f, 1.40f, 1.46f), new Vector3(-0.24f, 1.40f, 2.34f), 0.015f, 8, uvVulcanSteel);
                    hw.CylinderBetween(new Vector3( 0.24f, 1.40f, 1.46f), new Vector3( 0.24f, 1.40f, 2.34f), 0.015f, 8, uvVulcanSteel);
                    break;
                }

                case "CenterFuselage":
                {
                    // Internal Cruciform Firewall Core (stepped bulkheads conform to dorsal spine shoulder & Sparrow belly recesses!)
                    liner.AxisBox(new Vector3(0f, 0.72f, -0.62f), new Vector3(0.08f, 1.48f, 3.82f), uvBayPanel); // Vertical centerline keel web (Y=-0.02..+1.46)
                    liner.AxisBox(new Vector3(0f, 0.56f, -0.62f), new Vector3(1.52f, 0.04f, 3.76f), uvBayPanel); // Horizontal mid-deck firewall
                    liner.AxisBox(new Vector3(0f, 0.02f, -0.62f), new Vector3(0.44f, 0.04f, 3.76f), uvBayPanel); // Narrow inner keel safely above Sparrow recesses
                    // Stepped Aft station bulkhead (Z=-2.52): wide lower engine bay (|X|<=0.74, Y=-0.02..+1.04) + narrow upper dorsal spine (|X|<=0.42, Y=+0.80..+1.44)
                    liner.AxisBox(new Vector3(0f, 0.51f, -2.52f), new Vector3(1.48f, 1.06f, 0.05f), uvBayPanel);
                    liner.AxisBox(new Vector3(0f, 1.12f, -2.52f), new Vector3(0.84f, 0.64f, 0.05f), uvBayPanel);
                    // Stepped Fwd station bulkhead (Z=+1.28): wide lower engine bay (|X|<=0.74, Y=-0.02..+1.04) + narrow upper dorsal spine (|X|<=0.42, Y=+0.80..+1.44)
                    liner.AxisBox(new Vector3(0f, 0.51f,  1.28f), new Vector3(1.48f, 1.06f, 0.05f), uvBayPanel);
                    liner.AxisBox(new Vector3(0f, 1.12f,  1.28f), new Vector3(0.84f, 0.64f, 0.05f), uvBayPanel);

                    // 7 Transverse Fuselage C-Frames / Structural Formers (strictly inside dorsal spine & belly contours)
                    float[] zs = { -2.25f, -1.65f, -1.05f, -0.45f, 0.15f, 0.72f, 1.18f };
                    for (int i = 0; i < zs.Length; i++)
                    {
                        hw.AxisBox(new Vector3(0f, 1.13f, zs[i]), new Vector3(0.84f, 0.60f, 0.032f), uvSparWeb);
                        hw.AxisBox(new Vector3(0f, 0.56f, zs[i]), new Vector3(1.56f, 0.055f, 0.032f), uvTiFlange);
                        for (int sx = -1; sx <= 1; sx += 2)
                        {
                            hw.AxisBox(new Vector3(sx * 0.86f, 0.34f, zs[i]), new Vector3(0.28f, 0.64f, 0.028f), uvSparWeb);
                            hw.AxisBox(new Vector3(sx * 0.62f, -0.02f, zs[i]), new Vector3(0.36f, 0.06f, 0.030f), uvTiFlange);
                        }
                    }

                    // 6 Longitudinal Longerons + Twin Full-Length J79-GE-17A 17-stage Compressor Barrels & Plumbing
                    for (int sx = -1; sx <= 1; sx += 2)
                    {
                        hw.AxisBox(new Vector3(sx * 0.40f, 1.42f, -0.62f), new Vector3(0.034f, 0.034f, 3.72f), uvTiFlange);
                        hw.AxisBox(new Vector3(sx * 0.82f, 0.58f, -0.62f), new Vector3(0.034f, 0.034f, 3.72f), uvTiFlange);
                        hw.AxisBox(new Vector3(sx * 0.78f, 0.02f, -0.62f), new Vector3(0.032f, 0.032f, 3.72f), uvTiFlange);

                        float ex = sx * 0.54f;
                        float ey = 0.26f;
                        hw.Cylinder(new Vector3(ex, ey, -0.62f), 0.295f, 3.72f, 2, 20, uvJ79Cold);
                        for (int r = 0; r < 9; r++)
                            hw.Cylinder(new Vector3(ex, ey, -2.30f + r * 0.42f), 0.312f, 0.036f, 2, 20, uvTiFlange);

                        // Accessory drive gearbox + 4 longitudinal bleed-air / fuel-manifold pipes around each barrel
                        hw.AxisBox(new Vector3(ex, -0.03f, 0.15f), new Vector3(0.22f, 0.10f, 0.54f), uvAvionicsBay);
                        hw.CylinderBetween(new Vector3(ex,            ey + 0.30f, -2.46f), new Vector3(ex,            ey + 0.30f, 1.22f), 0.018f, 8, uvSparWeb);
                        hw.CylinderBetween(new Vector3(ex + sx * 0.30f, ey + 0.04f, -2.46f), new Vector3(ex + sx * 0.30f, ey + 0.04f, 1.22f), 0.020f, 8, uvTiFlange);
                        hw.CylinderBetween(new Vector3(ex + sx * 0.22f, ey - 0.22f, -2.46f), new Vector3(ex + sx * 0.22f, ey - 0.22f, 1.22f), 0.017f, 8, uvVulcanSteel);
                        hw.CylinderBetween(new Vector3(ex - sx * 0.18f, ey - 0.21f, -2.46f), new Vector3(ex - sx * 0.18f, ey - 0.21f, 1.22f), 0.015f, 8, uvSparWeb);
                    }

                    // 3 Large Dorsal Fuel Cell Drums / Bladder Tanks (#2, #3, #4)
                    hw.Cylinder(new Vector3(0f, 1.12f, -1.85f), 0.24f, 1.12f, 2, 16, uvSparWeb);
                    hw.Cylinder(new Vector3(0f, 1.12f, -0.62f), 0.25f, 1.16f, 2, 16, uvAmmoDrum);
                    hw.Cylinder(new Vector3(0f, 1.12f,  0.62f), 0.24f, 1.12f, 2, 16, uvSparWeb);
                    break;
                }

                case "EngineAftLeft":
                case "EngineAftRight":
                {
                    float s = zoneName.EndsWith("Left", StringComparison.Ordinal) ? -1f : 1f;
                    // Exact real J79-GE-17A centerline matching F4J79ExhaustDetail.GetJ79AxisPoint (±0.648, 0.185)
                    // Every box & cylinder below is verified strictly inside f4e_phantom.obj's measured (X,Y,Z) envelope!
                    float ex = s * 0.648f;
                    float ey = 0.185f;

                    // Complete full-height recessed titanium engine-bay trough (ZERO see-through from top, side, aft, or belly!)
                    // 1) Full-height centerline titanium keel firewall (X=[0.02..0.10], Y=[-0.10..+1.46], Z=[-4.82..-2.62])
                    liner.AxisBox(new Vector3(s * 0.06f, 0.68f, -3.72f), new Vector3(0.08f, 1.56f, 2.20f), uvBayPanel);
                    // 2) Ventral heat-shield cradle floor directly below J79 (Y=[-0.15..-0.11], X=[0.04..0.94] — blocks AIM-7 & ground!)
                    liner.AxisBox(new Vector3(s * 0.49f, -0.13f, -3.72f), new Vector3(0.90f, 0.04f, 2.18f), uvBayPanel);
                    // 3) Upper dorsal firewall deck (Y=0.64, X=[0.04..0.68], Z=[-4.68..-2.64]) & upper dorsal spine core (X=[0.06..0.44], Y=[0.68..1.42])
                    liner.AxisBox(new Vector3(s * 0.36f, 0.64f, -3.66f), new Vector3(0.64f, 0.05f, 2.04f), uvBayPanel);
                    liner.AxisBox(new Vector3(s * 0.25f, 1.05f, -3.72f), new Vector3(0.38f, 0.74f, 2.16f), uvBayPanel);
                    // 4) Inner engine trough baffle behind J79 barrel
                    liner.AxisBox(new Vector3(s * 0.22f, 0.26f, -3.72f), new Vector3(0.28f, 0.76f, 2.16f), uvBayPanel);
                    // 5) Stepped forward (Z=-2.64) and aft (Z=-4.78) titanium station bulkheads conforming to hull taper
                    liner.AxisBox(new Vector3(s * 0.44f, 0.36f, -2.64f), new Vector3(0.78f, 0.96f, 0.05f), uvBayPanel);
                    liner.AxisBox(new Vector3(s * 0.24f, 1.04f, -2.64f), new Vector3(0.38f, 0.68f, 0.05f), uvBayPanel);
                    liner.AxisBox(new Vector3(s * 0.38f, 0.24f, -4.78f), new Vector3(0.64f, 0.68f, 0.05f), uvBayPanel);

                    // Massive 3D J79-GE-17A Combustor, Turbine & Afterburner Barrel aligned flush with nozzle & exhaust interior
                    hw.Cylinder(new Vector3(ex, ey, -3.69f), 0.315f, 2.10f, 2, 22, uvJ79Hot);
                    for (int r = 0; r < 8; r++)
                        hw.Cylinder(new Vector3(ex, ey, -4.55f + r * 0.260f), 0.335f, 0.036f, 2, 22, uvTiFlange);
                    // Rear turbine diffuser collar joining Z=-4.72 nozzle
                    hw.Cylinder(new Vector3(ex, ey, -4.70f), 0.322f, 0.12f, 2, 20, uvTiFlange);

                    // 6 Transverse Horseshoe Titanium Nacelle C-Frames strictly inside hull contour
                    float[] engZs = { -4.52f, -4.16f, -3.80f, -3.44f, -3.08f, -2.74f };
                    for (int f = 0; f < engZs.Length; f++)
                    {
                        hw.AxisBox(new Vector3(s * 0.48f, 0.56f, engZs[f]), new Vector3(0.64f, 0.36f, 0.030f), uvSparWeb);
                        hw.AxisBox(new Vector3(s * 0.90f, 0.19f, engZs[f]), new Vector3(0.10f, 0.44f, 0.028f), uvTiFlange);
                    }

                    // 5 Longitudinal Titanium Stringers + 4 Braided Fuel / Hydraulic / AB Spray Manifold Pipes
                    hw.AxisBox(new Vector3(ex,            ey + 0.35f, -3.69f), new Vector3(0.030f, 0.030f, 2.10f), uvTiFlange);
                    hw.AxisBox(new Vector3(ex + s * 0.26f, ey + 0.22f, -3.69f), new Vector3(0.028f, 0.028f, 2.10f), uvTiFlange);
                    hw.AxisBox(new Vector3(ex + s * 0.32f, ey + 0.00f, -3.69f), new Vector3(0.028f, 0.028f, 2.10f), uvTiFlange);
                    hw.AxisBox(new Vector3(ex + s * 0.24f, ey - 0.22f, -3.69f), new Vector3(0.028f, 0.028f, 2.10f), uvTiFlange);
                    hw.AxisBox(new Vector3(s * 0.34f,      0.96f,      -3.69f), new Vector3(0.032f, 0.032f, 2.10f), uvTiFlange);

                    hw.CylinderBetween(new Vector3(ex + s * 0.31f, ey + 0.14f, -4.64f), new Vector3(ex + s * 0.31f, ey + 0.14f, -2.68f), 0.018f, 8, uvSparWeb);
                    hw.CylinderBetween(new Vector3(ex + s * 0.32f, ey - 0.11f, -4.64f), new Vector3(ex + s * 0.32f, ey - 0.11f, -2.68f), 0.017f, 8, uvVulcanSteel);
                    hw.CylinderBetween(new Vector3(ex + s * 0.12f, ey + 0.34f, -4.64f), new Vector3(ex + s * 0.12f, ey + 0.34f, -2.68f), 0.017f, 8, uvTiFlange);
                    hw.CylinderBetween(new Vector3(ex - s * 0.08f, ey - 0.31f, -4.64f), new Vector3(ex - s * 0.08f, ey - 0.31f, -2.68f), 0.016f, 8, uvSparWeb);
                    break;
                }

                case "IntakeLeft":
                case "IntakeRight":
                {
                    float s = zoneName.EndsWith("Left", StringComparison.Ordinal) ? -1f : 1f;
                    // Inboard trunk firewall + horizontal mid-baffle + fore/aft bulkheads (exposes curved S-duct cylinder & frames!)
                    liner.AxisBox(new Vector3(s * 0.62f, 0.32f,  0.05f), new Vector3(0.06f, 0.68f, 3.40f), uvBayPanel);
                    liner.AxisBox(new Vector3(s * 0.82f, 0.32f,  0.05f), new Vector3(0.36f, 0.04f, 3.36f), uvBayPanel);
                    liner.AxisBox(new Vector3(s * 0.84f, 0.32f, -1.62f), new Vector3(0.42f, 0.64f, 0.05f), uvBayPanel);
                    liner.AxisBox(new Vector3(s * 0.84f, 0.32f,  1.72f), new Vector3(0.42f, 0.64f, 0.05f), uvBayPanel);

                    hw.Cylinder(new Vector3(s * 0.84f, 0.32f, -0.35f), 0.24f, 2.50f, 2, 16, uvJ79Cold);
                    for (int r = 0; r < 6; r++)
                        hw.Cylinder(new Vector3(s * 0.84f, 0.32f, -1.45f + r * 0.56f), 0.265f, 0.030f, 2, 16, uvTiFlange);
                    hw.AxisBox(new Vector3(s * 1.04f, 0.50f, -0.10f), new Vector3(0.025f, 0.025f, 2.95f), uvTiFlange);
                    hw.AxisBox(new Vector3(s * 1.06f, 0.14f, -0.10f), new Vector3(0.025f, 0.025f, 2.95f), uvTiFlange);
                    hw.CylinderBetween(new Vector3(s * 0.84f, 0.52f, -1.50f), new Vector3(s * 0.92f, 0.50f, 1.58f), 0.018f, 8, uvSparWeb);
                    hw.CylinderBetween(new Vector3(s * 0.84f, 0.12f, -1.50f), new Vector3(s * 0.92f, 0.14f, 1.58f), 0.017f, 8, uvVulcanSteel);
                    break;
                }

                case "TailConeAft":
                {
                    // Cruciform internal tailcone spine + fore/aft bulkheads + parabrake canister + dual stab PCUs
                    liner.AxisBox(new Vector3(0f, 0.88f, -6.13f), new Vector3(0.44f, 0.04f, 1.92f), uvBayPanel);
                    liner.AxisBox(new Vector3(0f, 0.94f, -6.13f), new Vector3(0.05f, 0.38f, 1.92f), uvBayPanel);
                    liner.AxisBox(new Vector3(0f, 0.94f, -5.18f), new Vector3(0.46f, 0.36f, 0.045f), uvBayPanel);
                    liner.AxisBox(new Vector3(0f, 0.94f, -7.08f), new Vector3(0.28f, 0.24f, 0.045f), uvBayPanel);

                    hw.Cylinder(new Vector3(0f, 0.96f, -6.15f), 0.13f, 1.65f, 2, 16, uvJ79Hot);
                    hw.CylinderBetween(new Vector3(-0.15f, 0.86f, -5.22f), new Vector3(-0.15f, 0.92f, -7.04f), 0.020f, 8, uvSparWeb);
                    hw.CylinderBetween(new Vector3( 0.15f, 0.86f, -5.22f), new Vector3( 0.15f, 0.92f, -7.04f), 0.020f, 8, uvSparWeb);
                    for (int f = 0; f < 5; f++)
                    {
                        float fz = -6.92f + f * 0.40f;
                        float fw = Mathf.Lerp(0.26f, 0.44f, f / 4f);
                        hw.AxisBox(new Vector3(0f, 0.94f, fz), new Vector3(fw, 0.28f, 0.025f), uvTiFlange);
                    }
                    hw.AxisBox(new Vector3(-0.18f, 1.06f, -6.13f), new Vector3(0.024f, 0.024f, 1.82f), uvTiFlange);
                    hw.AxisBox(new Vector3( 0.18f, 1.06f, -6.13f), new Vector3(0.024f, 0.024f, 1.82f), uvTiFlange);
                    break;
                }

                case "TailFin":
                {
                    // Full-height swept titanium vertical stabilizer torque-box skeleton (Y = 1.32..3.08m),
                    // strictly clamped inside the thin upper fin cross-section (|X| <= 0.012m) + backed by full conformal F4E_InnerHull!
                    // 4 Full-Height Swept Main & Rear Titanium Spars following the real 45° F-4E fin leading/trailing sweep
                    hw.CylinderBetween(new Vector3(0f, 1.34f, -5.25f), new Vector3(0f, 3.04f, -7.68f), 0.009f, 8, uvTiFlange);
                    hw.CylinderBetween(new Vector3(0f, 1.34f, -5.98f), new Vector3(0f, 3.08f, -7.96f), 0.011f, 8, uvSparWeb);
                    hw.CylinderBetween(new Vector3(0f, 1.34f, -6.70f), new Vector3(0f, 3.08f, -8.28f), 0.011f, 8, uvTiFlange);
                    hw.CylinderBetween(new Vector3(0f, 1.34f, -7.38f), new Vector3(0f, 3.06f, -8.58f), 0.009f, 8, uvSparWeb);

                    // 7 Horizontal Swept Airfoil Ribs spanning root (Y=1.46) all the way up to fin cap (Y=2.98)
                    for (int h = 0; h < 7; h++)
                    {
                        float t = h / 6f;
                        float hy = Mathf.Lerp(1.46f, 2.98f, t);
                        float zF = Mathf.Lerp(-5.36f, -7.64f, t);
                        float zA = Mathf.Lerp(-7.42f, -8.54f, t);
                        float rRib = Mathf.Lerp(0.011f, 0.008f, t);
                        hw.CylinderBetween(new Vector3(0f, hy, zF), new Vector3(0f, hy, zA), rRib, 6, uvSparWeb);
                    }
                    // Rudder hydraulic power control actuator cylinder & pushrod at lower aft torque box
                    hw.CylinderBetween(new Vector3(0f, 1.48f, -7.15f), new Vector3(0f, 2.38f, -7.82f), 0.012f, 8, uvVulcanSteel);
                    break;
                }

                case "TailFinCap":
                {
                    // Upper vertical stabilizer fin-cap titanium spar & AN/APS-107 RHAW fairing module
                    hw.CylinderBetween(new Vector3(0f, 2.66f, -7.45f), new Vector3(0f, 3.28f, -8.05f), 0.010f, 6, uvTiFlange);
                    hw.CylinderBetween(new Vector3(0f, 2.66f, -8.10f), new Vector3(0f, 3.28f, -8.52f), 0.010f, 6, uvSparWeb);
                    hw.CylinderBetween(new Vector3(0f, 2.95f, -7.52f), new Vector3(0f, 2.95f, -8.48f), 0.009f, 6, uvVulcanSteel);
                    break;
                }

                case "F4E_StabL_Pivot":
                case "F4E_StabR_Pivot":
                {
                    // All-moving stabilator main titanium torque spar & 4 swept chordwise ribs (local pivot space)
                    float s = partName.EndsWith("L_Pivot", StringComparison.Ordinal) ? -1f : 1f;
                    hw.CylinderBetween(new Vector3(s * 0.05f, -0.02f, 0.08f), new Vector3(s * 1.82f, -0.72f, -0.78f), 0.022f, 8, uvTiFlange);
                    hw.CylinderBetween(new Vector3(s * 0.05f, -0.02f, -0.45f), new Vector3(s * 1.78f, -0.70f, -1.16f), 0.016f, 8, uvSparWeb);
                    for (int ri = 0; ri < 4; ri++)
                    {
                        float t = (ri + 1) / 5f;
                        float rx = s * Mathf.Lerp(0.18f, 1.68f, t);
                        float ry = Mathf.Lerp(-0.08f, -0.66f, t);
                        float zF = Mathf.Lerp(0.55f, -0.42f, t);
                        float zA = Mathf.Lerp(-0.98f, -1.32f, t);
                        hw.CylinderBetween(new Vector3(rx, ry, zF), new Vector3(rx, ry, zA), 0.010f, 6, uvSparWeb);
                    }
                    break;
                }

                case "F4E_Rudder_Pivot":
                {
                    // Vertical rudder hinge torque tube & 4 horizontal airfoil ribs (local pivot space)
                    hw.CylinderBetween(new Vector3(0f, -0.68f, 0.24f), new Vector3(0f, 0.70f, -0.08f), 0.014f, 8, uvTiFlange);
                    for (int ri = 0; ri < 4; ri++)
                    {
                        float t = ri / 3f;
                        float ry = Mathf.Lerp(-0.52f, 0.56f, t);
                        float zF = Mathf.Lerp(0.20f, -0.05f, t);
                        float zA = Mathf.Lerp(-0.24f, -0.56f, t);
                        hw.CylinderBetween(new Vector3(0f, ry, zF), new Vector3(0f, ry, zA), 0.009f, 6, uvSparWeb);
                    }
                    break;
                }

                case "WingRootLeft":
                case "WingRootRight":
                case "WingInnerLeft":
                case "WingInnerRight":
                case "WingOuterLeft":
                case "WingOuterRight":
                {
                    if (sourceMesh == null) break;
                    Vector3[] verts = sourceMesh.vertices;
                    int[] tris = sourceMesh.triangles;
                    float s = zoneName.EndsWith("Left", StringComparison.Ordinal) ? -1f : 1f;
                    bool isRoot = zoneName.StartsWith("WingRoot", StringComparison.Ordinal);
                    bool isOuter = zoneName.StartsWith("WingOuter", StringComparison.Ordinal);

                    float xStart = s * (isRoot ? 1.40f : (isOuter ? 4.20f : 2.22f));
                    float xEnd   = s * (isRoot ? 2.04f : (isOuter ? 4.86f : 3.94f));
                    float zFwd   = isRoot ? -0.82f : (isOuter ? -1.82f : -1.26f);
                    float zAft   = isRoot ? -2.14f : (isOuter ? -2.86f : -2.36f);

                    const int nxSteps = 8;
                    const int nzSteps = 5;
                    float[,] yBotGrid = new float[nxSteps + 1, nzSteps + 1];
                    float[,] yTopGrid = new float[nxSteps + 1, nzSteps + 1];

                    for (int ix = 0; ix <= nxSteps; ix++)
                    {
                        float tx = ix / (float)nxSteps;
                        float x = Mathf.Lerp(xStart, xEnd, tx);
                        for (int iz = 0; iz <= nzSteps; iz++)
                        {
                            float tz = iz / (float)nzSteps;
                            float z = Mathf.Lerp(zFwd, zAft, tz);
                            SampleWingEnvelopeY(verts, tris, x, z, out float yb, out float yt);
                            yBotGrid[ix, iz] = yb;
                            yTopGrid[ix, iz] = yt;
                        }
                    }

                    // 1) Conformal opaque lower wingbox floor pan hugging exact yBot + 0.006m (zero bottom poke-out, zero see-through!)
                    for (int ix = 0; ix < nxSteps; ix++)
                    {
                        float x0 = Mathf.Lerp(xStart, xEnd, ix / (float)nxSteps);
                        float x1 = Mathf.Lerp(xStart, xEnd, (ix + 1) / (float)nxSteps);
                        for (int iz = 0; iz < nzSteps; iz++)
                        {
                            float z0 = Mathf.Lerp(zFwd, zAft, iz / (float)nzSteps);
                            float z1 = Mathf.Lerp(zFwd, zAft, (iz + 1) / (float)nzSteps);
                            float ym00 = yBotGrid[ix, iz] + 0.006f;
                            float ym10 = yBotGrid[ix + 1, iz] + 0.006f;
                            float ym11 = yBotGrid[ix + 1, iz + 1] + 0.006f;
                            float ym01 = yBotGrid[ix, iz + 1] + 0.006f;
                            liner.Quad(
                                new Vector3(x0, ym00, z0), new Vector3(x1, ym10, z0),
                                new Vector3(x1, ym11, z1), new Vector3(x0, ym01, z1),
                                Vector3.up,
                                new Vector2(uvBayPanel.xMin, uvBayPanel.yMin), new Vector2(uvBayPanel.xMax, uvBayPanel.yMin),
                                new Vector2(uvBayPanel.xMax, uvBayPanel.yMax), new Vector2(uvBayPanel.xMin, uvBayPanel.yMax));
                        }
                    }

                    // 2) 4 Spanwise I-beam Spars strictly clamped between [yBot+0.007, yTop-0.009]
                    int[] sparZIndices = { 0, 2, 3, 5 };
                    for (int si = 0; si < sparZIndices.Length; si++)
                    {
                        int iz = sparZIndices[si];
                        float z = Mathf.Lerp(zFwd, zAft, iz / (float)nzSteps);
                        for (int ix = 0; ix < nxSteps; ix++)
                        {
                            float x0 = Mathf.Lerp(xStart, xEnd, ix / (float)nxSteps);
                            float x1 = Mathf.Lerp(xStart, xEnd, (ix + 1) / (float)nxSteps);
                            float xb0 = yBotGrid[ix, iz] + 0.007f;
                            float xt0 = Mathf.Max(xb0 + 0.010f, yTopGrid[ix, iz] - 0.009f);
                            float xb1 = yBotGrid[ix + 1, iz] + 0.007f;
                            float xt1 = Mathf.Max(xb1 + 0.010f, yTopGrid[ix + 1, iz] - 0.009f);
                            hw.Quad(new Vector3(x0, xb0, z), new Vector3(x1, xb1, z), new Vector3(x1, xt1, z), new Vector3(x0, xt0, z), Vector3.forward,
                                new Vector2(uvSparWeb.xMin, uvSparWeb.yMin), new Vector2(uvSparWeb.xMax, uvSparWeb.yMin), new Vector2(uvSparWeb.xMax, uvSparWeb.yMax), new Vector2(uvSparWeb.xMin, uvSparWeb.yMax));
                            hw.Quad(new Vector3(x0, xb0, z), new Vector3(x0, xt0, z), new Vector3(x1, xt1, z), new Vector3(x1, xb1, z), Vector3.back,
                                new Vector2(uvSparWeb.xMin, uvSparWeb.yMin), new Vector2(uvSparWeb.xMin, uvSparWeb.yMax), new Vector2(uvSparWeb.xMax, uvSparWeb.yMax), new Vector2(uvSparWeb.xMax, uvSparWeb.yMin));
                            hw.Quad(new Vector3(x0, xt0, z - 0.012f), new Vector3(x1, xt1, z - 0.012f), new Vector3(x1, xt1, z + 0.012f), new Vector3(x0, xt0, z + 0.012f), Vector3.up,
                                new Vector2(uvTiFlange.xMin, uvTiFlange.yMin), new Vector2(uvTiFlange.xMax, uvTiFlange.yMin), new Vector2(uvTiFlange.xMax, uvTiFlange.yMax), new Vector2(uvTiFlange.xMin, uvTiFlange.yMax));
                        }
                    }

                    // 3) 6 Chordwise Airfoil Ribs strictly clamped to local airfoil height
                    int[] ribXIndices = { 1, 2, 4, 5, 6, 7 };
                    for (int ri = 0; ri < ribXIndices.Length; ri++)
                    {
                        int ix = ribXIndices[ri];
                        float x = Mathf.Lerp(xStart, xEnd, ix / (float)nxSteps);
                        for (int iz = 0; iz < nzSteps; iz++)
                        {
                            float z0 = Mathf.Lerp(zFwd, zAft, iz / (float)nzSteps);
                            float z1 = Mathf.Lerp(zFwd, zAft, (iz + 1) / (float)nzSteps);
                            float yb0 = yBotGrid[ix, iz] + 0.007f;
                            float yt0 = Mathf.Max(yb0 + 0.010f, yTopGrid[ix, iz] - 0.009f);
                            float yb1 = yBotGrid[ix, iz + 1] + 0.007f;
                            float yt1 = Mathf.Max(yb1 + 0.010f, yTopGrid[ix, iz + 1] - 0.009f);
                            hw.Quad(new Vector3(x, yb0, z0), new Vector3(x, yb1, z1), new Vector3(x, yt1, z1), new Vector3(x, yt0, z0), Vector3.right,
                                new Vector2(uvSparWeb.xMin, uvSparWeb.yMin), new Vector2(uvSparWeb.xMax, uvSparWeb.yMin), new Vector2(uvSparWeb.xMax, uvSparWeb.yMax), new Vector2(uvSparWeb.xMin, uvSparWeb.yMax));
                            hw.Quad(new Vector3(x, yb0, z0), new Vector3(x, yt0, z0), new Vector3(x, yt1, z1), new Vector3(x, yb1, z1), Vector3.left,
                                new Vector2(uvSparWeb.xMin, uvSparWeb.yMin), new Vector2(uvSparWeb.xMin, uvSparWeb.yMax), new Vector2(uvSparWeb.xMax, uvSparWeb.yMax), new Vector2(uvSparWeb.xMax, uvSparWeb.yMin));
                        }
                    }

                    // 4) 3 Spanwise hydraulic/fuel transfer conduits tucked at safe mid-height along chord (iz = 1, 2, 4)
                    float zPipe1 = Mathf.Lerp(zFwd, zAft, 0.22f);
                    float zPipe2 = Mathf.Lerp(zFwd, zAft, 0.48f);
                    float zPipe3 = Mathf.Lerp(zFwd, zAft, 0.78f);
                    for (int ix = 0; ix < nxSteps; ix++)
                    {
                        float x0 = Mathf.Lerp(xStart, xEnd, ix / (float)nxSteps);
                        float x1 = Mathf.Lerp(xStart, xEnd, (ix + 1) / (float)nxSteps);
                        float p1y0 = Mathf.Lerp(yBotGrid[ix, 1], yTopGrid[ix, 1], 0.45f);
                        float p1y1 = Mathf.Lerp(yBotGrid[ix + 1, 1], yTopGrid[ix + 1, 1], 0.45f);
                        float p2y0 = Mathf.Lerp(yBotGrid[ix, 2], yTopGrid[ix, 2], 0.48f);
                        float p2y1 = Mathf.Lerp(yBotGrid[ix + 1, 2], yTopGrid[ix + 1, 2], 0.48f);
                        float p3y0 = Mathf.Lerp(yBotGrid[ix, 4], yTopGrid[ix, 4], 0.45f);
                        float p3y1 = Mathf.Lerp(yBotGrid[ix + 1, 4], yTopGrid[ix + 1, 4], 0.45f);
                        float r1 = Mathf.Clamp((yTopGrid[ix, 1] - yBotGrid[ix, 1]) * 0.14f, 0.005f, 0.015f);
                        float r2 = Mathf.Clamp((yTopGrid[ix, 2] - yBotGrid[ix, 2]) * 0.13f, 0.004f, 0.013f);
                        float r3 = Mathf.Clamp((yTopGrid[ix, 4] - yBotGrid[ix, 4]) * 0.12f, 0.004f, 0.012f);
                        hw.CylinderBetween(new Vector3(x0, p1y0, zPipe1), new Vector3(x1, p1y1, zPipe1), r1, 6, uvVulcanSteel);
                        hw.CylinderBetween(new Vector3(x0, p2y0, zPipe2), new Vector3(x1, p2y1, zPipe2), r2, 6, uvTiFlange);
                        hw.CylinderBetween(new Vector3(x0, p3y0, zPipe3), new Vector3(x1, p3y1, zPipe3), r3, 6, uvSparWeb);
                    }
                    break;
                }
            }

            Mesh innerHullMesh = GetOrBuildConformalInnerHull(sourceMesh, partName, zoneName);

            if (liner.V.Count < 3 && hw.V.Count < 3 && innerHullMesh == null)
                return;

            var bayRoot = new GameObject("F4E_InternalBay") { layer = layer };
            bayRoot.transform.SetParent(zoneTransform, false);
            bayRoot.transform.localPosition = Vector3.zero;
            bayRoot.transform.localRotation = Quaternion.identity;
            bayRoot.transform.localScale = Vector3.one;

            if (innerHullMesh != null)
                CreateChildMeshObj(bayRoot.transform, layer, "F4E_BayInnerHull", innerHullMesh, F4Loader.GetOrCreateBayLinerMaterial());
            if (liner.V.Count >= 3)
                CreateChildMeshObj(bayRoot.transform, layer, "F4E_BayLiner", liner.ToMesh(zoneName + "_BayLinerMesh"), F4Loader.GetOrCreateBayLinerMaterial());
            if (hw.V.Count >= 3)
                CreateChildMeshObj(bayRoot.transform, layer, "F4E_BayHardware", hw.ToMesh(zoneName + "_BayHwMesh"), F4Loader.GetOrCreateBulkheadMaterial());

            bayRoot.SetActive(false);
            dmgNode.internalBayObj = bayRoot;
        }

        private static GameObject CreateChildMeshObj(Transform parent, int layer, string name, Mesh mesh, Material mat)
        {
            var go = new GameObject(name) { layer = layer };
            go.transform.SetParent(parent, false);
            go.transform.localPosition = Vector3.zero;
            go.transform.localRotation = Quaternion.identity;
            go.transform.localScale = Vector3.one;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
            mr.receiveShadows = true;
            return go;
        }

        /// <summary>
        /// Builds a thick zinc-chromate structural backing rib plate inside cloned debris panels
        /// that don't have a dedicated selfBreakBulkheadCap, preventing paper-thin empty shells in flight.
        /// </summary>
        public static void AttachFallbackDebrisBacking(Transform debrisRoot, Mesh srcMesh, int layer, string key)
        {
            if (debrisRoot == null || srcMesh == null) return;
            if (!FallbackBackingCache.TryGetValue(key, out Mesh backMesh) || backMesh == null)
            {
                Bounds b = srcMesh.bounds;
                Vector3 c = b.center;
                Vector3 sz = b.size;
                Vector3 safeSize = new Vector3(
                    Mathf.Max(0.025f, sz.x * 0.58f),
                    Mathf.Max(0.020f, sz.y * 0.45f),
                    Mathf.Max(0.025f, sz.z * 0.58f));

                var bb = new F4Loader.CockpitMeshBuilder();
                Rect uvSpar = new Rect(0.02f, 0.76f, 0.96f, 0.22f);
                Rect uvTi   = new Rect(0.02f, 0.96f, 0.96f, 0.035f);
                bb.AxisBox(c, safeSize, uvSpar);
                bb.AxisBox(c, new Vector3(safeSize.x * 0.90f, Mathf.Max(0.015f, sz.y * 0.28f), Mathf.Max(0.020f, sz.z * 0.14f)), uvTi);
                backMesh = bb.ToMesh(key + "_DebrisBacking");
                FallbackBackingCache[key] = backMesh;
            }
            if (backMesh != null)
            {
                CreateChildMeshObj(debrisRoot, layer, "F4E_DebrisInnerRib", backMesh, F4Loader.GetOrCreateBulkheadMaterial());
            }
        }
    }

    internal static class F4VanillaFxBank
    {
        private static bool harvested;
        private static readonly List<ParticleSystem> SmokePrefabs = new List<ParticleSystem>();
        private static readonly List<ParticleSystem> SparkPrefabs = new List<ParticleSystem>();
        private static readonly FieldInfo PartDamageEffectsField = typeof(UnitPart).GetField("damageEffects", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        private static readonly FieldInfo PartDisintegrationField = typeof(UnitPart).GetField("disintegrationEffects", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

        public static void EnsureHarvested(GameObject donorPrefab)
        {
            if (harvested || donorPrefab == null) return;
            harvested = true;

            try
            {
                var holder = new GameObject("F4E_VanillaFx_Templates");
                holder.SetActive(false);
                UnityEngine.Object.DontDestroyOnLoad(holder);

                var seen = new HashSet<GameObject>();
                void ScanPrefabList(GameObject go)
                {
                    if (go == null || !seen.Add(go)) return;
                    foreach (var ps in go.GetComponentsInChildren<ParticleSystem>(true))
                    {
                        if (ps == null) continue;
                        var psr = ps.GetComponent<ParticleSystemRenderer>();
                        if (psr == null || psr.sharedMaterial == null) continue;
                        string n = ps.name.ToLowerInvariant() + "|" + go.name.ToLowerInvariant();
                        if (n.Contains("spark") || n.Contains("flash"))
                        {
                            if (SparkPrefabs.Count < 2)
                                SparkPrefabs.Add(CloneTemplate(ps, holder.transform));
                        }
                        else if (n.Contains("smoke") || n.Contains("trail") || n.Contains("soot"))
                        {
                            if (SmokePrefabs.Count < 3)
                                SmokePrefabs.Add(CloneTemplate(ps, holder.transform));
                        }
                    }
                }

                foreach (var up in donorPrefab.GetComponentsInChildren<UnitPart>(true))
                {
                    if (up == null) continue;
                    if (PartDamageEffectsField?.GetValue(up) is List<DamageEffect> list)
                    {
                        foreach (var de in list)
                            if (de != null && de.prefab != null) ScanPrefabList(de.prefab);
                    }
                    if (PartDisintegrationField?.GetValue(up) is GameObject[] arr)
                    {
                        foreach (var g in arr) ScanPrefabList(g);
                    }
                }
            }
            catch { }
        }

        private static ParticleSystem CloneTemplate(ParticleSystem src, Transform parent)
        {
            var go = UnityEngine.Object.Instantiate(src.gameObject, parent);
            // Remove Nuclear Option unit-bound scripts so particles play cleanly on standalone F4 zones & debris
            foreach (var dp in go.GetComponentsInChildren<DamageParticles>(true))
                UnityEngine.Object.DestroyImmediate(dp);

            var ps = go.GetComponent<ParticleSystem>();
            if (ps != null)
            {
                var main = ps.main;
                main.playOnAwake = true;
                main.loop = true;
                main.simulationSpace = ParticleSystemSimulationSpace.World;
                var em = ps.emission;
                em.enabled = true;
            }
            return ps;
        }

        public static GameObject AttachZoneSmokeTrail(Transform parent, Vector3 localOffset, bool heavy)
        {
            if (parent == null || SmokePrefabs.Count == 0) return null;
            var tpl = SmokePrefabs[0];
            if (tpl == null) return null;

            var go = UnityEngine.Object.Instantiate(tpl.gameObject, parent, false);
            go.name = "F4E_DmgSmokeTrail";
            go.transform.localPosition = localOffset;
            go.transform.localRotation = Quaternion.identity;
            go.transform.localScale = Vector3.one * (heavy ? 0.65f : 0.42f);
            go.SetActive(true);
            var ps = go.GetComponent<ParticleSystem>();
            if (ps != null)
            {
                var main = ps.main;
                main.simulationSpace = ParticleSystemSimulationSpace.World;
                main.startSizeMultiplier *= (heavy ? 0.72f : 0.48f);
                var em = ps.emission;
                em.rateOverTimeMultiplier *= (heavy ? 0.55f : 0.30f);
                ps.Play(true);
            }
            return go;
        }

        public static void EmitBreakBurst(Vector3 worldPos, AudioClip snapClip)
        {
            if (SparkPrefabs.Count > 0 && SparkPrefabs[0] != null)
            {
                var burstGo = UnityEngine.Object.Instantiate(SparkPrefabs[0].gameObject, worldPos, UnityEngine.Random.rotation);
                burstGo.name = "F4E_BreakSparks";
                burstGo.SetActive(true);
                var ps = burstGo.GetComponent<ParticleSystem>();
                if (ps != null)
                {
                    var main = ps.main;
                    main.loop = false;
                    main.simulationSpace = ParticleSystemSimulationSpace.World;
                    ps.Play(true);
                }
                UnityEngine.Object.Destroy(burstGo, 3.0f);
            }

            if (snapClip != null && SoundManager.i != null)
            {
                var audioGo = new GameObject("F4E_DebrisSnapAudio");
                audioGo.transform.position = worldPos;
                var a = audioGo.AddComponent<AudioSource>();
                a.outputAudioMixerGroup = SoundManager.i.EffectsMixer;
                a.spatialBlend = 1f;
                a.maxDistance = 350f;
                a.minDistance = 8f;
                a.volume = 0.75f;
                a.pitch = UnityEngine.Random.Range(0.84f, 1.16f);
                a.clip = snapClip;
                a.Play();
                UnityEngine.Object.Destroy(audioGo, 3.5f);
            }
        }
    }

    internal static class F4DebrisSubAssembly
    {
        public static bool TryGetSubZoneBreakThreshold(string goName, out float hpThreshold, out bool majorPiece)
        {
            majorPiece = false;
            switch (goName)
            {
                // Realistic severe combat / structural wreck breakaway thresholds (matches vanilla UnitPart pacing)
                case "F4E_SpoilerL_Pivot":
                case "F4E_SpoilerR_Pivot":         hpThreshold = 34f; majorPiece = true; return true;
                case "F4E_AuxDoorFwdL_Pivot":
                case "F4E_AuxDoorFwdR_Pivot":      hpThreshold = 33f; return true;
                case "F4E_AuxDoorAftL_Pivot":
                case "F4E_AuxDoorAftR_Pivot":      hpThreshold = 29f; return true;
                case "F4E_InletRampL_Pivot":
                case "F4E_InletRampR_Pivot":       hpThreshold = 27f; return true;
                case "F4E_GearDoorNoseFwd_Pivot":  hpThreshold = 26f; return true;
                case "F4E_GearDoorL_Pivot":
                case "F4E_GearDoorR_Pivot":        hpThreshold = 25f; return true;
                case "F4E_GearDoorUpperL_Pivot":
                case "F4E_GearDoorUpperR_Pivot":   hpThreshold = 24f; return true;
                case "F4E_GearDoorNose_Pivot":     hpThreshold = 24f; return true;
                case "F4E_Zone_SlatOuterLeft":
                case "F4E_Zone_SlatOuterRight":    hpThreshold = 23f; majorPiece = true; return true;
                case "F4E_Zone_WingTipLeft":
                case "F4E_Zone_WingTipRight":      hpThreshold = 22f; majorPiece = true; return true;
                case "F4E_Zone_NoseRadome":        hpThreshold = 22f; majorPiece = true; return true;
                case "F4E_AirbrakeL_Pivot":
                case "F4E_AirbrakeR_Pivot":        hpThreshold = 21f; majorPiece = true; return true;
                case "F4E_Zone_TailFinCap":        hpThreshold = 20f; majorPiece = true; return true;
                case "F4E_GearDoorInnerL_Pivot":
                case "F4E_GearDoorInnerR_Pivot":   hpThreshold = 19f; return true;
                case "F4E_Zone_SlatInnerLeft":
                case "F4E_Zone_SlatInnerRight":    hpThreshold = 18f; majorPiece = true; return true;
                case "F4E_AileronL_Pivot":
                case "F4E_AileronR_Pivot":         hpThreshold = 17f; majorPiece = true; return true;
                case "F4E_Zone_VulcanChinPod":     hpThreshold = 16f; majorPiece = true; return true;
                case "F4E_FlapL_Pivot":
                case "F4E_FlapR_Pivot":            hpThreshold = 15f; majorPiece = true; return true;
                case "F4E_Rudder_Pivot":           hpThreshold = 14f; majorPiece = true; return true;
                case "F4E_StabL_Pivot":
                case "F4E_StabR_Pivot":            hpThreshold = 13f; majorPiece = true; return true;
                case "F4E_Zone_NozzleLeft":
                case "F4E_Zone_NozzleRight":       hpThreshold = 10f; majorPiece = true; return true;
                default:
                    hpThreshold = -1f;
                    return false;
            }
        }

        public static GameObject SpawnDetachedSubZoneDebris(
            F4DamageNode sourceNode,
            Aircraft ownerAc,
            bool attachSmokeTrail)
        {
            if (sourceNode == null) return null;
            var srcMf = sourceNode.GetComponent<MeshFilter>();
            var srcMr = sourceNode.GetComponent<MeshRenderer>();
            if (srcMf == null || srcMf.sharedMesh == null || srcMr == null) return null;

            GameObject debris = new GameObject("F4E_Debris_" + sourceNode.gameObject.name)
            {
                layer = PhysicsLayers.IgnoreCollisions
            };
            debris.transform.position = sourceNode.transform.position;
            debris.transform.rotation = sourceNode.transform.rotation;
            debris.transform.localScale = sourceNode.transform.lossyScale;

            var dMf = debris.AddComponent<MeshFilter>();
            dMf.sharedMesh = srcMf.sharedMesh;

            var dMr = debris.AddComponent<MeshRenderer>();
            var srcMats = srcMr.sharedMaterials;
            if (srcMats != null && srcMats.Length > 0)
            {
                var clonedMats = new Material[srcMats.Length];
                for (int i = 0; i < srcMats.Length; i++)
                {
                    if (srcMats[i] == null) continue;
                    var m = new Material(srcMats[i]);
                    if (m.HasProperty("_Cull")) m.SetInt("_Cull", 0);
                    clonedMats[i] = m;
                }
                dMr.sharedMaterials = clonedMats;
            }
            dMr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
            dMr.receiveShadows = true;

            // Seal the detached piece's underside/root with internal structural framing so it never looks hollow
            if (sourceNode.selfBreakBulkheadCap != null)
            {
                var capCopy = UnityEngine.Object.Instantiate(sourceNode.selfBreakBulkheadCap, debris.transform, false);
                capCopy.SetActive(true);
            }
            else
            {
                F4AirframeBreachCache.AttachFallbackDebrisBacking(debris.transform, srcMf.sharedMesh, PhysicsLayers.IgnoreCollisions, sourceNode.gameObject.name);
            }

            // Copy any extra child panel geometry (such as Insignia Red spoiler underside) onto the debris
            foreach (Transform child in sourceNode.transform)
            {
                if (child == null) continue;
                if (child.name == "F4E_Cockpit_SpoilerUnderL" || child.name == "F4E_Cockpit_SpoilerUnderR" ||
                    child.name == "F4E_AuxDoorInner")
                {
                    var chCopy = UnityEngine.Object.Instantiate(child.gameObject, debris.transform, false);
                    chCopy.SetActive(true);
                }
            }

            Bounds lb = srcMf.sharedMesh.bounds;
            var box = debris.AddComponent<BoxCollider>();
            box.center = lb.center;
            box.size = new Vector3(
                Mathf.Max(0.14f, lb.size.x * 0.85f),
                Mathf.Max(0.10f, lb.size.y * 0.85f),
                Mathf.Max(0.14f, lb.size.z * 0.85f));

            if (ownerAc != null)
            {
                foreach (var acCol in ownerAc.GetComponentsInChildren<Collider>(true))
                {
                    if (acCol != null) Physics.IgnoreCollision(box, acCol, true);
                }
            }

            var rb = debris.AddComponent<Rigidbody>();
            rb.mass = Mathf.Clamp(lb.size.x * lb.size.y * lb.size.z * 80f, 12f, 260f);
            rb.linearDamping = 0.06f;
            rb.angularDamping = 0.08f;
            rb.useGravity = true;
            rb.interpolation = RigidbodyInterpolation.Interpolate;
            rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;

            Vector3 worldCenter = sourceNode.transform.TransformPoint(lb.center);
            Rigidbody acRb = ownerAc != null ? (ownerAc.CockpitRB() ?? ownerAc.rb) : null;
            Vector3 baseVel = acRb != null ? acRb.GetPointVelocity(worldCenter) : Vector3.zero;
            Vector3 outDir = ownerAc != null ? (worldCenter - ownerAc.transform.position).normalized : Vector3.up;
            if (outDir.sqrMagnitude < 0.05f) outDir = Vector3.up;
            rb.linearVelocity = baseVel + outDir * UnityEngine.Random.Range(4.5f, 10.5f) + Vector3.up * UnityEngine.Random.Range(1.2f, 4.0f);
            rb.angularVelocity = new Vector3(
                UnityEngine.Random.Range(-7.5f, 7.5f),
                UnityEngine.Random.Range(-6.0f, 6.0f),
                UnityEngine.Random.Range(-9.5f, 9.5f));

            if (attachSmokeTrail)
            {
                F4VanillaFxBank.AttachZoneSmokeTrail(debris.transform, lb.center, heavy: false);
            }

            AudioClip snapClip = null;
            if (ownerAc != null)
            {
                var lg = ownerAc.GetComponentInChildren<LandingGear>(true);
                if (lg != null)
                {
                    try
                    {
                        snapClip = HarmonyLib.Traverse.Create(lg).Field("breakSound").GetValue<AudioClip>();
                    }
                    catch { }
                }
            }
            F4VanillaFxBank.EmitBreakBurst(worldCenter, snapClip);

            UnityEngine.Object.Destroy(debris, 28f);
            return debris;
        }
    }
}
