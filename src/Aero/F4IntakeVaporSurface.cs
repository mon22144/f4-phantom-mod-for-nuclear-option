using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace F4PhantomMod
{
    internal sealed class F4IntakeVaporSurface : IDisposable
    {
        private sealed class DepthState
        {
            internal Camera Camera;
            internal UniversalAdditionalCameraData Data;
            internal DepthTextureMode Mode;
            internal CameraOverrideOption Required;
            internal bool Added;
        }

        internal readonly F4DamageNode Owner;
        private readonly F4DamageNode wingRoot;
        internal readonly Mesh Mesh;
        internal readonly MeshRenderer Renderer;
        internal readonly GameObject Object;
        internal readonly int Side;

        private readonly Material material;
        private float elapsed;
        private float alpha;
        private readonly float fieldSeed;

        internal double TravelX;
        internal double TravelY;
        internal double TravelZ;

        private static AssetBundle bundle;
        private static Shader shader;
        private static Texture3D noise;
        private static Shader wingShader;

        private static readonly List<MeshRenderer> wingRenderers = new List<MeshRenderer>();
        private static readonly List<F4IntakeVaporSurface> active = new List<F4IntakeVaporSurface>();
        private static readonly List<DepthState> cameras = new List<DepthState>();

        private static float Phase(double distance, float tile)
        {
            double num = distance / tile;
            return (float)(num - Math.Floor(num));
        }

        private static float Smooth(float a, float b, float x)
        {
            return Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(a, b, x));
        }

        internal F4IntakeVaporSurface(F4DamageNode owner, int side, F4DamageNode wingRoot)
        {
            Owner = owner;
            Side = side;
            this.wingRoot = wingRoot;

            Object = new GameObject("F4E_Vapor_Intake_" + (side < 0 ? "Left" : "Right"));
            Object.transform.SetParent(owner.transform, false);
            fieldSeed = Mathf.Abs(Object.GetInstanceID() % 997) * 0.137f + (side < 0 ? 19.7f : 73.1f);

            Mesh = new Mesh { name = Object.name };
            Object.AddComponent<MeshFilter>().sharedMesh = Mesh;
            Renderer = Object.AddComponent<MeshRenderer>();
            Renderer.enabled = false;
            Renderer.shadowCastingMode = ShadowCastingMode.Off;
            Renderer.receiveShadows = false;

            float xMin = (side < 0) ? -2.5f : 0f;
            float xMax = (side < 0) ? 0f : 2.5f;
            Mesh.vertices = new Vector3[8]
            {
                new Vector3(xMin, 0.06f, -4.9f),
                new Vector3(xMax, 0.06f, -4.9f),
                new Vector3(xMin, 2.55f, -4.9f),
                new Vector3(xMax, 2.55f, -4.9f),
                new Vector3(xMin, 0.06f, 3.62f),
                new Vector3(xMax, 0.06f, 3.62f),
                new Vector3(xMin, 2.55f, 3.62f),
                new Vector3(xMax, 2.55f, 3.62f)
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

            if (LoadResources())
            {
                material = new Material(shader)
                {
                    name = "F4 intake ray-marched cloud",
                    hideFlags = HideFlags.HideAndDontSave
                };
                material.SetFloat("_F4OuterBound", 2.5f);
                material.SetFloat("_F4AftBound", -4.9f);
                material.SetTexture("_F4Noise", noise);
                material.SetVector("_F4NoiseSeed", new Vector4(
                    Mathf.Repeat(fieldSeed * 0.173f, 1f),
                    Mathf.Repeat(fieldSeed * 0.317f, 1f),
                    Mathf.Repeat(fieldSeed * 0.731f, 1f),
                    0f));
                material.SetFloat("_F4Side", side);
                material.SetVector("_F4LipOrigin", new Vector4(side * 1.332942f, 0.7879189f, 2.733338f, 0f));
                material.SetVector("_F4LipSeed", new Vector4(
                    Mathf.Repeat(fieldSeed * 0.431f + 0.73f, 1f),
                    Mathf.Repeat(fieldSeed * 0.619f + 0.29f, 1f),
                    Mathf.Repeat(fieldSeed * 0.277f + 0.11f, 1f),
                    0f));
                material.SetFloat("_F4LipAmount", 0.8f);
                Renderer.sharedMaterial = material;
                Object.AddComponent<F4IntakeVaporViewFade>().Surface = this;
            }

            if (active.Count == 0)
            {
                RenderPipelineManager.beginCameraRendering += PrepareCamera;
            }
            active.Add(this);
        }

        private static bool LoadResources()
        {
            if (shader != null && noise != null)
            {
                return true;
            }
            try
            {
                using (Stream stream = typeof(F4IntakeVaporSurface).Assembly.GetManifestResourceStream("F4PhantomMod.intake-volume.bundle"))
                {
                    if (stream == null)
                    {
                        throw new FileNotFoundException("Embedded intake-volume.bundle is missing");
                    }
                    byte[] data = new byte[stream.Length];
                    int offset = 0;
                    while (offset < data.Length)
                    {
                        int read = stream.Read(data, offset, data.Length - offset);
                        if (read <= 0) break;
                        offset += read;
                    }
                    if (offset != data.Length)
                    {
                        throw new EndOfStreamException("Intake bundle was truncated");
                    }
                    bundle = AssetBundle.LoadFromMemory(data);
                }

                if (bundle == null)
                {
                    throw new InvalidOperationException("Cannot load intake-volume.bundle");
                }
                shader = bundle.LoadAsset<Shader>("Assets/F4/IntakeVolume.shader");
                noise = bundle.LoadAsset<Texture3D>("Assets/F4/CloudNoise.asset");
                if (shader == null || !shader.isSupported || noise == null)
                {
                    throw new InvalidOperationException("Intake raymarch shader/noise unavailable on this device");
                }
                return true;
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("Intake raymarch unavailable; other aircraft visuals stay active: " + ex.Message);
                if (bundle != null)
                {
                    bundle.Unload(true);
                }
                bundle = null;
                shader = null;
                noise = null;
                return false;
            }
        }

        internal static bool LoadWingResources(out Shader wing, out Texture3D texture)
        {
            wing = null;
            texture = null;
            if (!LoadResources())
            {
                return false;
            }
            if (wingShader == null)
            {
                wingShader = bundle.LoadAsset<Shader>("Assets/F4/WingVolume.shader");
            }
            if (wingShader == null || !wingShader.isSupported)
            {
                Plugin.Log.LogError("Wing raymarch shader unavailable");
                return false;
            }
            wing = wingShader;
            texture = noise;
            return true;
        }

        internal static void RegisterWing(MeshRenderer renderer)
        {
            if (renderer != null && !wingRenderers.Contains(renderer))
            {
                wingRenderers.Add(renderer);
            }
        }

        internal static void UnregisterWing(MeshRenderer renderer)
        {
            wingRenderers.Remove(renderer);
        }

        private static void PrepareCamera(ScriptableRenderContext context, Camera camera)
        {
            bool anyVisible = false;
            for (int i = active.Count - 1; i >= 0; i--)
            {
                if (active[i] == null || active[i].Renderer == null)
                {
                    active.RemoveAt(i);
                    continue;
                }
                if (active[i].Renderer.enabled)
                {
                    anyVisible = true;
                    break;
                }
            }
            if (!anyVisible)
            {
                for (int j = wingRenderers.Count - 1; j >= 0; j--)
                {
                    if (wingRenderers[j] == null)
                    {
                        wingRenderers.RemoveAt(j);
                        continue;
                    }
                    if (wingRenderers[j].enabled)
                    {
                        anyVisible = true;
                        break;
                    }
                }
            }

            if (!anyVisible)
            {
                RestoreCameras();
                return;
            }

            if (camera == null || camera.cameraType != CameraType.Game)
            {
                return;
            }
            if (!string.IsNullOrEmpty(camera.name) && camera.name.IndexOf("AnalogCamera", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return;
            }

            for (int k = cameras.Count - 1; k >= 0; k--)
            {
                if (cameras[k].Camera == null)
                {
                    cameras.RemoveAt(k);
                }
            }

            DepthState state = null;
            for (int k = 0; k < cameras.Count; k++)
            {
                if (cameras[k].Camera == camera)
                {
                    state = cameras[k];
                    break;
                }
            }

            if (state == null)
            {
                var uacd = camera.GetComponent<UniversalAdditionalCameraData>();
                bool added = uacd == null;
                if (uacd == null)
                {
                    uacd = camera.gameObject.AddComponent<UniversalAdditionalCameraData>();
                }
                state = new DepthState
                {
                    Camera = camera,
                    Data = uacd,
                    Mode = camera.depthTextureMode,
                    Required = uacd.requiresDepthOption,
                    Added = added
                };
                cameras.Add(state);
            }

            camera.depthTextureMode |= DepthTextureMode.Depth;
            state.Data.requiresDepthTexture = true;
        }

        private static bool Healthy(F4DamageNode node)
        {
            return node != null && !node.hasDetachedVisual && !node.isFragmentedVisual &&
                   node.linkedPart != null && !node.linkedPart.IsDetached() && node.linkedPart.hitPoints > 0f;
        }

        internal void Update(Vector3 velocity, float intensity, float delta)
        {
            if (Owner == null)
            {
                return;
            }
            Vector3 localVel = Owner.transform.InverseTransformDirection(velocity);
            float dt = Mathf.Max(0f, delta);
            TravelX -= (double)(localVel.x * Side) * dt;
            TravelY -= (double)localVel.y * dt;
            TravelZ -= (double)localVel.z * dt;
            elapsed += dt;

            Renderer.enabled = material != null && Healthy(Owner) && intensity > 0.004f;
            if (!Renderer.enabled)
            {
                return;
            }

            material.SetFloat("_F4AttachedWingRoot", Healthy(wingRoot) ? 1f : 0f);
            alpha = Mathf.Lerp(alpha, Mathf.Atan2(-localVel.y, localVel.z) * Mathf.Rad2Deg, 1f - Mathf.Exp(-dt / 0.12f));
            material.SetFloat("_F4Clock", elapsed);
            material.SetFloat("_F4Amount", intensity);
            material.SetFloat("_F4Pressure", Smooth(5f, 23f, alpha));
            material.SetVector("_F4BroadPhase", new Vector4(Phase(TravelX, 1.2f), Phase(TravelY, 1.2f), Phase(TravelZ, 16f), 0f));
            material.SetVector("_F4DetailPhase", new Vector4(Phase(TravelX, 0.45f), Phase(TravelY, 0.45f), Phase(TravelZ, 4f), 0f));
            UpdateFields(velocity.magnitude);
            Vector3 downstream = (localVel.sqrMagnitude > 0.01f) ? -localVel.normalized : Vector3.back;
            material.SetVector("_F4Downstream", new Vector4(downstream.x, downstream.y, downstream.z, 0f));
        }

        private Vector4 Eddy(int index)
        {
            float s = fieldSeed + index * 17.31f;
            float amp = (index == 0) ? 0.06f : 0.24f;
            float dx = (Mathf.PerlinNoise(s + elapsed * 0.43f, 6.1f) - 0.5f) * amp;
            float dy = (Mathf.PerlinNoise(s * 0.71f + elapsed * 0.37f, 19.3f) - 0.5f) * amp;
            float z = (index == 0) ? 0.5f : (0.22f + 0.56f * Mathf.PerlinNoise(s * 0.31f + elapsed * 0.27f, 31.7f));
            float w = (index == 0)
                ? 0.18f
                : ((index == 1 ? 0.055f : -0.045f) * (0.8f + 0.4f * Mathf.PerlinNoise(s * 0.7f, elapsed * 0.33f + 11f)));
            return new Vector4(dx, dy, z, w);
        }

        private void UpdateFields(float speed)
        {
            material.SetFloat("_F4AirSpeed", speed);
            material.SetFloat("_F4Spin", -Side);
            material.SetVector("_F4Eddy0", Eddy(0));
            material.SetVector("_F4Eddy1", Eddy(1));
            material.SetVector("_F4Eddy2", Eddy(2));
            material.SetVector("_F4LipEddy0", LipEddy(0));
            material.SetVector("_F4LipEddy1", LipEddy(1));
        }

        private Vector4 LipEddy(int index)
        {
            float s = fieldSeed + 313.17f + index * 29.73f;
            float dx = (Mathf.PerlinNoise(s + elapsed * 0.51f, 17.1f) - 0.5f) * 0.035f;
            float dy = (Mathf.PerlinNoise(s * 0.53f + elapsed * 0.39f, 29.7f) - 0.5f) * 0.035f;
            float z = (index == 0) ? 0.37f : (0.68f + 0.12f * Mathf.PerlinNoise(s * 0.37f, elapsed * 0.31f + 9f));
            return new Vector4(dx, dy, z, (index == 0) ? 0.15f : -0.037f);
        }

        internal void ApplyView(Camera camera, MaterialPropertyBlock block)
        {
            if (Renderer == null || !Renderer.enabled || material == null || Owner == null)
            {
                return;
            }
            Light sun = RenderSettings.sun;
            Vector3 sunWorld = (sun != null) ? -sun.transform.forward : new Vector3(0.3f, 0.8f, 0.2f).normalized;
            Vector3 sunLocal = Owner.transform.InverseTransformDirection(sunWorld).normalized;
            material.SetVector("_F4SunDirection", new Vector4(sunLocal.x, sunLocal.y, sunLocal.z, 0f));

            Color sunColor = (sun != null) ? (sun.color.linear * Mathf.Min(1.5f, sun.intensity)) : Color.white;
            material.SetColor("_F4SunColor", sunColor);

            Color ambient = RenderSettings.ambientSkyColor.linear * 0.65f
                          + RenderSettings.ambientEquatorColor.linear * 0.35f
                          + new Color(0.18f, 0.2f, 0.23f, 0f);
            material.SetColor("_F4Ambient", ambient);
        }

        public void Dispose()
        {
            if (Renderer != null) Renderer.enabled = false;
            active.Remove(this);
            if (material != null) UnityEngine.Object.Destroy(material);
            if (Mesh != null) UnityEngine.Object.Destroy(Mesh);
            if (Object != null) UnityEngine.Object.Destroy(Object);
            if (active.Count == 0)
            {
                RenderPipelineManager.beginCameraRendering -= PrepareCamera;
                RestoreCameras();
                if (bundle != null)
                {
                    bundle.Unload(true);
                }
                bundle = null;
                shader = null;
                wingShader = null;
                noise = null;
            }
        }

        private static void RestoreCameras()
        {
            foreach (DepthState state in cameras)
            {
                if (state.Camera == null) continue;
                state.Camera.depthTextureMode = (state.Camera.depthTextureMode & ~DepthTextureMode.Depth) | (state.Mode & DepthTextureMode.Depth);
                if (state.Data != null)
                {
                    state.Data.requiresDepthOption = state.Required;
                    if (state.Added)
                    {
                        UnityEngine.Object.Destroy(state.Data);
                    }
                }
            }
            cameras.Clear();
        }
    }
}
