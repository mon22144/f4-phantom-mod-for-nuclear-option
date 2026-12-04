using System;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;

namespace F4PhantomMod
{
    internal sealed class F4WingVaporVolume : IDisposable
    {
        internal readonly F4DamageNode Owner;
        internal readonly bool Outer;
        internal readonly int Side;
        internal readonly Mesh Mesh;
        internal readonly MeshRenderer Renderer;
        internal readonly GameObject Object;
        internal readonly Material Material;

        internal double TravelX;
        internal double TravelY;
        internal double TravelZ;

        private readonly F4VaporSurface guide;
        private readonly F4DamageNode flap;
        private readonly F4DamageNode aileron;

        private static readonly Vector3 FlapInnerEdge = new Vector3(-0.71107f, -0.02644f, -0.8828f);
        private static readonly Vector3 FlapOuterEdge = new Vector3(0.66323f, -0.00158f, -1.22532f);
        private static readonly Vector3 AileronInnerEdge = new Vector3(-0.69323f, -0.02158f, -0.78142f);
        private static readonly Vector3 AileronOuterEdge = new Vector3(0.66974f, 0.00572f, -1.16957f);

        private static readonly int AileronInnerId = Shader.PropertyToID("_F4AileronInner");
        private static readonly int AileronOuterId = Shader.PropertyToID("_F4AileronOuter");
        private static readonly int FlapInnerId = Shader.PropertyToID("_F4FlapInner");
        private static readonly int FlapOuterId = Shader.PropertyToID("_F4FlapOuter");

        private readonly Vector4[] slatOffsets = new Vector4[9];
        private readonly Vector3[] basis;
        private readonly int rows;
        private readonly float xMin;
        private readonly float xMax;
        private float elapsed;

        private static readonly Texture2D[] maps = new Texture2D[2];
        private static int references;

        private static float Smooth(float a, float b, float v)
        {
            return Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(a, b, v));
        }

        private static float Phase(double distance, float size)
        {
            double num = distance / size;
            return (float)(num - Math.Floor(num));
        }

        private static bool Healthy(F4DamageNode node)
        {
            return node != null && !node.hasDetachedVisual && !node.isFragmentedVisual &&
                   node.linkedPart != null && !node.linkedPart.IsDetached() && node.linkedPart.hitPoints > 0f;
        }

        internal F4WingVaporVolume(F4VaporSurface surface, Aircraft aircraft, F4DamageNode[] allNodes)
        {
            guide = surface;
            Owner = surface.Owner;
            Outer = surface.Outer;
            Side = surface.Side;
            basis = Outer ? F4VaporGeometry.Outer : F4VaporGeometry.Main;
            rows = Outer ? 24 : 34;
            xMin = basis[0].x;
            xMax = basis[(rows - 1) * 29].x;

            if (!Outer)
            {
                F4Slats slatsComp = aircraft != null ? aircraft.GetComponent<F4Slats>() : null;
                Transform[] flaps = slatsComp?.Flaps;
                int flapIdx = (Side >= 0) ? 1 : 0;
                if (flaps != null && flapIdx < flaps.Length && flaps[flapIdx] != null)
                {
                    flap = flaps[flapIdx].GetComponent<F4DamageNode>();
                }
                string aileronName = (Side < 0) ? "F4E_AileronL_Pivot" : "F4E_AileronR_Pivot";
                if (allNodes != null)
                {
                    aileron = allNodes.FirstOrDefault(n => n != null && n.name == aileronName);
                }
            }

            float minY = basis.Min(p => p.y) - 0.04f;
            float maxY = basis.Max(p => p.y) + 1.85f;
            float minZ = basis.Min(p => p.z) - 0.25f;
            float maxZ = basis.Max(p => p.z) + 0.2f;

            for (int r = 0; r < rows; r++)
            {
                float zLead = basis[r * 29].z;
                float zTrail = basis[r * 29 + 28].z;
                minZ = Mathf.Min(minZ, zTrail - 0.22f * (zLead - zTrail) - 0.25f);
            }

            if (flap != null || aileron != null)
            {
                minY -= 0.75f;
                float margin = 0.22f * (basis[0].z - basis[28].z) + 0.25f;
                if (flap != null)
                {
                    minZ = Mathf.Min(minZ, SurfaceEdge(flap, FlapOuterEdge).z - margin);
                }
                if (aileron != null)
                {
                    minZ = Mathf.Min(minZ, SurfaceEdge(aileron, AileronOuterEdge).z - margin);
                }
            }

            float boxMinX = (Side < 0) ? (-xMax - 0.35f) : (xMin - 0.35f);
            float boxMaxX = (Side < 0) ? (-xMin + 0.35f) : (xMax + 0.35f);

            Object = new GameObject("F4E_Vapor_WingVolume_" + (Outer ? "Outer" : "Main") + (Side < 0 ? "Left" : "Right"));
            Object.transform.SetParent(Owner.transform, false);

            Mesh = new Mesh { name = Object.name };
            Object.AddComponent<MeshFilter>().sharedMesh = Mesh;
            Mesh.vertices = new Vector3[8]
            {
                new Vector3(boxMinX, minY, minZ),
                new Vector3(boxMaxX, minY, minZ),
                new Vector3(boxMinX, maxY, minZ),
                new Vector3(boxMaxX, maxY, minZ),
                new Vector3(boxMinX, minY, maxZ),
                new Vector3(boxMaxX, minY, maxZ),
                new Vector3(boxMinX, maxY, maxZ),
                new Vector3(boxMaxX, maxY, maxZ)
            };
            Mesh.triangles = new int[36]
            {
                0, 2, 1, 1, 2, 3,
                4, 5, 6, 5, 7, 6,
                0, 4, 2, 4, 6, 2,
                1, 3, 5, 5, 3, 7,
                0, 1, 4, 1, 5, 4,
                2, 6, 3, 6, 7, 3
            };
            Mesh.RecalculateBounds();

            Renderer = Object.AddComponent<MeshRenderer>();
            Renderer.enabled = false;
            Renderer.shadowCastingMode = ShadowCastingMode.Off;
            Renderer.receiveShadows = false;

            if (F4IntakeVaporSurface.LoadWingResources(out Shader wingShader, out Texture3D noiseTex))
            {
                int kind = Outer ? 1 : 0;
                if (maps[kind] == null)
                {
                    maps[kind] = BuildMap();
                }

                Material = new Material(wingShader)
                {
                    name = "F4 wing ray-marched vapor",
                    hideFlags = HideFlags.HideAndDontSave
                };
                Material.SetTexture("_F4Noise", noiseTex);
                Material.SetTexture("_F4WingMap", maps[kind]);
                Material.SetVector("_F4Span", new Vector4(xMin, xMax, 0.22f, 0f));
                Material.SetFloat("_F4Kind", kind);
                Material.SetFloat("_F4Side", Side);
                Material.SetFloat("_F4Spin", Outer ? Side : -Side);
                Material.SetVector("_F4BoxMin", new Vector4(boxMinX, minY, minZ, 0f));
                Material.SetVector("_F4BoxMax", new Vector4(boxMaxX, maxY, maxZ, 0f));
                float seed = Mathf.Abs(Object.GetInstanceID() % 997) * 0.137f + (Outer ? 37.3f : 11.9f) + (Side < 0 ? 19.7f : 73.1f);
                Material.SetVector("_F4NoiseSeed", new Vector4(
                    Mathf.Repeat(seed * 0.173f, 1f),
                    Mathf.Repeat(seed * 0.317f, 1f),
                    Mathf.Repeat(seed * 0.731f, 1f),
                    0f));
                Renderer.sharedMaterial = Material;
                Object.AddComponent<F4WingVolumeView>().Volume = this;
            }

            references++;
            F4IntakeVaporSurface.RegisterWing(Renderer);
        }

        private Vector3 Rest(float s, float u)
        {
            float fs = Mathf.Clamp01(s) * (rows - 1);
            float fu = Mathf.Clamp01(u) * 28f;
            int r0 = Mathf.Min(rows - 2, (int)fs);
            int c0 = Mathf.Min(27, (int)fu);
            int idx = r0 * 29 + c0;
            return Vector3.Lerp(
                Vector3.Lerp(basis[idx], basis[idx + 29], fs - r0),
                Vector3.Lerp(basis[idx + 1], basis[idx + 30], fs - r0),
                fu - c0);
        }

        private Vector4 SurfaceEdge(F4DamageNode node, Vector3 local)
        {
            local.x *= Side;
            Vector3 p = Owner.transform.InverseTransformPoint(node.transform.TransformPoint(local));
            return new Vector4(p.x * Side, p.y, p.z, 1f);
        }

        private void UpdateEdge(F4DamageNode node, Vector3 inner, Vector3 outer, int innerId, int outerId)
        {
            bool alive = Healthy(node);
            Material.SetVector(innerId, alive ? SurfaceEdge(node, inner) : Vector4.zero);
            if (alive)
            {
                Material.SetVector(outerId, SurfaceEdge(node, outer));
            }
        }

        private Texture2D BuildMap()
        {
            var tex = new Texture2D(65, 65, TextureFormat.RGBAFloat, false, true)
            {
                name = Outer ? "F4 outer wing volume coordinates" : "F4 main wing volume coordinates",
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
                hideFlags = HideFlags.HideAndDontSave
            };
            Color[] pixels = new Color[65 * 65];
            for (int i = 0; i < 65; i++)
            {
                for (int j = 0; j < 65; j++)
                {
                    float s = i / 64f;
                    float u = j / 64f;
                    Vector3 p = Rest(s, u);
                    float spanEnv = Smooth(Outer ? 0.02f : 0f, Outer ? 0.12f : 0.07f, s)
                                  * (1f - Smooth(Outer ? 0.93f : 0.94f, 1f, s));
                    float alpha = (Outer ? 0.85f : 0.9f) * spanEnv * Smooth(0f, 0.075f, u);
                    pixels[i * 65 + j] = new Color(p.y, Rest(s, 0f).z, Rest(s, 1f).z, alpha);
                }
            }
            tex.SetPixels(pixels);
            tex.Apply(false, false);
            return tex;
        }

        internal void Update(Vector3 airVelocity, float intensity, float alpha, bool outerHealthy, float delta)
        {
            if (Owner == null)
            {
                return;
            }
            Vector3 localVel = Owner.transform.InverseTransformDirection(airVelocity);
            float dt = Mathf.Max(0f, delta);
            TravelX -= (double)(localVel.x * Side) * dt;
            TravelY -= (double)localVel.y * dt;
            TravelZ -= (double)localVel.z * dt;
            elapsed += dt;

            Renderer.enabled = Material != null && Healthy(Owner) && intensity > 0.004f;
            if (!Renderer.enabled)
            {
                return;
            }

            Material.SetFloat("_F4Clock", elapsed);
            Material.SetFloat("_F4Amount", intensity);
            Material.SetFloat("_F4Pressure", Smooth(5f, 23f, alpha));
            Material.SetFloat("_F4OuterAlive", outerHealthy ? 1f : 0f);
            Material.SetVector("_F4BroadPhase", new Vector4(Phase(TravelX, 1.2f), Phase(TravelY, 1.2f), Phase(TravelZ, 16f), 0f));
            Material.SetVector("_F4DetailPhase", new Vector4(Phase(TravelX, 0.45f), Phase(TravelY, 0.45f), Phase(TravelZ, 4f), 0f));
            Vector3 downstream = (localVel.sqrMagnitude > 0.01f) ? -localVel.normalized : Vector3.back;
            Material.SetVector("_F4Downstream", new Vector4(downstream.x, downstream.y, downstream.z, 0f));

            for (int i = 0; i < slatOffsets.Length; i++)
            {
                float s = i / 8f;
                Vector3 rest = Rest(s, 0f);
                rest.x *= Side;
                Vector3 off = guide.Lip(s) - rest;
                slatOffsets[i] = new Vector4(off.x * Side, 0f, off.z, 0f);
            }
            Material.SetVectorArray("_F4SlatOffsets", slatOffsets);

            if (!Outer)
            {
                UpdateEdge(flap, FlapInnerEdge, FlapOuterEdge, FlapInnerId, FlapOuterId);
                UpdateEdge(aileron, AileronInnerEdge, AileronOuterEdge, AileronInnerId, AileronOuterId);
            }
        }

        internal void Hide()
        {
            if (Renderer != null)
            {
                Renderer.enabled = false;
            }
        }

        internal void ApplyView()
        {
            if (Material == null || Owner == null)
            {
                return;
            }
            Light sun = RenderSettings.sun;
            Vector3 sunWorld = (sun != null) ? -sun.transform.forward : new Vector3(0.3f, 0.8f, 0.2f).normalized;
            Vector3 sunLocal = Owner.transform.InverseTransformDirection(sunWorld).normalized;
            Material.SetVector("_F4SunDirection", new Vector4(sunLocal.x, sunLocal.y, sunLocal.z, 0f));

            Color sunColor = (sun != null) ? (sun.color.linear * Mathf.Min(1.5f, sun.intensity)) : Color.white;
            Material.SetColor("_F4SunColor", sunColor);

            Color ambient = RenderSettings.ambientSkyColor.linear * 0.65f
                          + RenderSettings.ambientEquatorColor.linear * 0.35f
                          + new Color(0.18f, 0.2f, 0.23f, 0f);
            Material.SetColor("_F4Ambient", ambient);
        }

        public void Dispose()
        {
            if (Renderer != null) Renderer.enabled = false;
            F4IntakeVaporSurface.UnregisterWing(Renderer);
            if (Material != null) UnityEngine.Object.Destroy(Material);
            if (Mesh != null) UnityEngine.Object.Destroy(Mesh);
            if (Object != null) UnityEngine.Object.Destroy(Object);
            if (--references == 0)
            {
                for (int i = 0; i < maps.Length; i++)
                {
                    if (maps[i] != null) UnityEngine.Object.Destroy(maps[i]);
                    maps[i] = null;
                }
            }
        }
    }
}
