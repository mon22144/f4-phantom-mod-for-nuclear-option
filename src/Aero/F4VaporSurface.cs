using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;

namespace F4PhantomMod
{
    internal sealed class F4VaporSurface : IDisposable
    {
        internal sealed class Bead
        {
            internal float S;
            internal float U;
            internal float Age;
            internal bool Born;
        }

        internal sealed class Wisp
        {
            internal int Id;
            internal float Start;
            internal float Span;
            internal float Width;
            internal float Opacity;
            internal float Delay;
            internal float Roll;
            internal bool Wide;
            internal bool Edge;
            internal readonly Bead[] Beads = Enumerable.Range(0, 32).Select(_ => new Bead()).ToArray();
            internal readonly float[] Feather = new float[32];
        }

        internal readonly F4WingVaporVolume Volume;
        internal readonly bool Outer;
        internal readonly F4DamageNode Owner;
        internal readonly F4DamageNode OuterOwner;
        private readonly Transform Frame;
        internal readonly int Side;
        internal readonly int Rows = 65;
        internal readonly int Cols = 65;
        internal readonly Mesh Mesh;
        internal readonly Mesh Ribbons;
        internal readonly MeshRenderer Renderer;
        internal readonly MeshRenderer RibbonRenderer;
        internal readonly GameObject Object;
        internal readonly GameObject RibbonObject;
        internal readonly F4VaporNoise Noise;

        private readonly Material veilMaterial;
        private readonly Material wispMaterial;
        internal readonly List<Wisp> Wisps = new List<Wisp>();

        private readonly Vector3[] basis;
        private readonly Vector3[] veilPoints;
        private readonly Color32[] veilColor;
        private readonly Vector2[] veilUV;
        private readonly Vector3[] guideBase;
        private readonly Vector3[] guideEdge;
        private readonly Vector3[] restLips;
        private readonly Vector3[] flowGrid;
        private readonly Vector3[] flowBase;
        private readonly Vector3[] flowEdge;
        private readonly float[] guideOpacity;
        private readonly float[] guideAttached;
        private readonly float[] guideRoll;
        private readonly int[] flowStamps = new int[5265];
        private readonly Vector3[] flowLips = new Vector3[65];
        private readonly bool[] flowSurvives = new bool[65];

        private int flowGeneration;
        private int diagnosticGeneration = -1;
        private Quaternion flowPose;
        private float flowLift;
        private float flowCross;
        private float flowIntensity;
        private float maxLift;
        private float midOpacity;
        private bool flowVisible;

        private const int FlowCols = 81;
        private readonly Vector3 normal;
        private readonly Vector3 spanAxis;
        private bool outerHealthy;
        private float veilTimer;

        private const int Cross = 5;
        private static readonly float[] crossPosition = Enumerable.Range(0, 5).Select(i => (i - 2) / 2f).ToArray();
        private static readonly float[] crossOpacity = crossPosition.Select(x => Mathf.Pow(1f - x * x, 1.5f)).ToArray();
        private static readonly float[] crossHeight = crossPosition.Select(x => (1f - x * x) * 0.22f).ToArray();
        private static readonly float[] beadOpacity = Enumerable.Range(0, 32).Select(j => Mathf.Pow(Mathf.Max(0f, Mathf.Sin(j / 31f * Mathf.PI)), 0.7f)).ToArray();

        private readonly int rows;
        private readonly int cols = 29;
        private readonly F4Slats slats;
        private readonly int slatIndex;
        private bool slatReady;

        private float elapsed;
        private float smoothedAlpha;
        private float crossflow;
        private float speedScale = 1f;
        private float liftAmount;
        private Quaternion pose = Quaternion.identity;
        private Vector3 worldNormal;

        private readonly List<Vector3> points = new List<Vector3>();
        private readonly List<Color32> colors = new List<Color32>();
        private readonly List<Vector2> texcoord = new List<Vector2>();
        private readonly List<int> indices = new List<int>();

        private Matrix4x4 toRest;
        private Matrix4x4 toOwner;
        private float nextBirth;
        private float nextEdgeBirth;
        private int nextId;
        private uint random;

        internal int Completed;
        internal int Peak;
        internal int EdgeCompleted;
        internal int EdgePeak;
        internal float MaxTravel;

        internal float PanelAlpha => smoothedAlpha;
        internal float PivotAngle { get; private set; }
        internal float SpanTransport { get; private set; }
        internal float LastViewFade { get; private set; } = 1f;

        internal float MaxLift
        {
            get { RefreshDiagnostics(); return maxLift; }
            private set { maxLift = value; }
        }

        internal float MidOpacity
        {
            get { RefreshDiagnostics(); return midOpacity; }
            private set { midOpacity = value; }
        }

        private Vector3 Normal => normal;
        private Vector3 SpanAxis => spanAxis;

        private static float Smooth(float a, float b, float x)
        {
            return Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(a, b, x));
        }

        private float Rand()
        {
            random ^= random << 13;
            random ^= random >> 17;
            random ^= random << 5;
            return (random & 0xFFFFFF) / 16777216f;
        }

        internal F4VaporSurface(Aircraft aircraft, F4DamageNode[] allNodes, F4DamageNode node, F4DamageNode outerOwner, bool outer, int side, Material source)
        {
            Owner = node;
            OuterOwner = outerOwner;
            Frame = node.transform;
            Outer = outer;
            Side = side;
            random = (uint)((outer ? 17431 : 834271) ^ ((side < 0) ? 9173 : 0));

            normal = new Vector3(Outer ? (-Side * 0.24f) : (Side * 0.04f), 1f, 0f).normalized;
            spanAxis = new Vector3(Side, Outer ? 0.24f : -0.04f, 0f).normalized;

            slats = aircraft != null ? aircraft.GetComponent<F4Slats>() : null;
            slatIndex = (outer ? 2 : 0) + (side >= 0 ? 1 : 0);

            Noise = new F4VaporNoise(outer);
            veilMaterial = MakeMaterial(source, Texture2D.whiteTexture);
            wispMaterial = MakeMaterial(source, Noise.Texture);

            string[] colorProps = { "_Color", "_BaseColor", "_TintColor" };
            for (int i = 0; i < colorProps.Length; i++)
            {
                if (veilMaterial.HasProperty(colorProps[i]))
                {
                    veilMaterial.SetColor(colorProps[i], new Color(0.9f, 0.94f, 0.96f, 1f));
                }
            }

            basis = (Vector3[])(outer ? F4VaporGeometry.Outer : F4VaporGeometry.Main).Clone();
            for (int i = 0; i < basis.Length; i++)
            {
                basis[i].x *= side;
            }
            rows = outer ? 24 : 34;

            veilPoints = new Vector3[4225];
            veilColor = new Color32[veilPoints.Length];
            veilUV = new Vector2[veilPoints.Length];
            guideBase = new Vector3[veilPoints.Length];
            guideEdge = new Vector3[veilPoints.Length];
            restLips = new Vector3[65];
            flowGrid = new Vector3[5265];
            flowBase = new Vector3[flowGrid.Length];
            flowEdge = new Vector3[flowGrid.Length];
            guideOpacity = new float[veilPoints.Length];
            guideAttached = new float[veilPoints.Length];
            guideRoll = new float[veilPoints.Length];

            for (int j = 0; j < 65; j++)
            {
                for (int k = 0; k < 65; k++)
                {
                    int idx = j * 65 + k;
                    float s = j / 64f;
                    float u = k / 64f;
                    guideBase[idx] = Base(s, u);
                    guideEdge[idx] = EdgeShape(s, u);
                    float peak = 0.43f + 0.07f * Mathf.Sin(s * 7.8f + (Outer ? 1.4f : 0.1f));
                    float tail = 0.955f + 0.026f * Mathf.Sin(s * 5.3f + (Outer ? 1.5f : 0.3f)) + 0.012f * Mathf.Sin(s * 11.7f + (Outer ? 0.4f : 2.1f));
                    float aft = Footprint(s, peak) * Mathf.Pow(1f - Smooth(peak, tail, u), 0.65f);
                    float spanTaper = Smooth(0f, Outer ? 0.16f : 0.12f, s) * (1f - Smooth(Outer ? 0.76f : 0.8f, 1f, s));
                    float aftMask = Mathf.Lerp(1f, spanTaper, Smooth(0.44f, 0.9f, u));
                    guideOpacity[idx] = ((u <= peak) ? Footprint(s, u) : aft) * (Outer ? 0.85f : 0.9f) * aftMask;
                    guideAttached[idx] = Smooth(0f, 0.06f, u) * (1f - Smooth(0.1f, 0.25f, u)) * 0.05f;
                    veilUV[idx] = Noise.UV(s, u);
                    guideRoll[idx] = EdgeFraction(s)
                                   * (Outer ? Smooth(0f, 0.045f, s) : (1f - Smooth(0.955f, 1f, s)))
                                   * Smooth(0.08f, 0.3f, u) * (1f - Smooth(0.78f, 1f, u));
                    if (k == 0)
                    {
                        restLips[j] = guideBase[idx];
                    }
                }
            }

            for (int l = 0; l < 65; l++)
            {
                for (int m = 0; m < FlowCols; m++)
                {
                    int idx = l * FlowCols + m;
                    float s = l / 64f;
                    float u = m / 64f;
                    flowBase[idx] = Base(s, u);
                    if (u > 1f)
                    {
                        Vector3 dir = (Base(s, 1f) - Base(s, 0.96f)).normalized;
                        flowBase[idx] += dir * (u - 1f) * Vector3.Distance(Base(s, 0f), Base(s, 1f));
                    }
                    flowEdge[idx] = EdgeShape(s, u);
                }
            }

            Mesh = MakeMesh(ribbon: false, veilMaterial, out Renderer, out Object);
            Ribbons = MakeMesh(ribbon: true, wispMaterial, out RibbonRenderer, out RibbonObject);

            var tris = new List<int>(64 * 64 * 6);
            for (int n = 0; n < 64; n++)
            {
                for (int p = 0; p < 64; p++)
                {
                    int a = n * 65 + p;
                    int b = a + 65;
                    tris.Add(a); tris.Add(b); tris.Add(a + 1);
                    tris.Add(a + 1); tris.Add(b); tris.Add(b + 1);
                }
            }
            if (Side < 0)
            {
                for (int i = 0; i < tris.Count; i += 3)
                {
                    int tmp = tris[i + 1];
                    tris[i + 1] = tris[i + 2];
                    tris[i + 2] = tmp;
                }
            }

            Mesh.vertices = veilPoints;
            Mesh.triangles = tris.ToArray();
            Mesh.uv = veilUV;
            Mesh.MarkDynamic();
            Ribbons.MarkDynamic();

            Object.AddComponent<F4VaporViewFade>().Surface = this;
            Volume = new F4WingVaporVolume(this, aircraft, allNodes);
        }

        private Mesh MakeMesh(bool ribbon, Material material, out MeshRenderer renderer, out GameObject go)
        {
            go = new GameObject((ribbon ? "F4E_Vapor_Wisps_" : "F4E_Vapor_Surface_") + (Outer ? "Outer" : "Main") + (Side < 0 ? "Left" : "Right"));
            go.transform.SetParent(Frame, false);
            var mesh = new Mesh { name = go.name };
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            renderer.enabled = false;
            return mesh;
        }

        private static bool Healthy(F4DamageNode node)
        {
            return node != null && !node.hasDetachedVisual && !node.isFragmentedVisual &&
                   node.linkedPart != null && !node.linkedPart.IsDetached() && node.linkedPart.hitPoints > 0f;
        }

        private bool Survives(float span)
        {
            if (!Outer && !outerHealthy)
            {
                return Mathf.Abs(Base(span, 0f).x) <= 3.82f;
            }
            return true;
        }

        private Quaternion Rotation(float alpha)
        {
            float angle = Mathf.Clamp(alpha * (Outer ? 0.24f : 0.12f), 0f, Outer ? 9f : 6f);
            Vector3 axis = new Vector3(1f, Side * (Outer ? 0.24f : -0.04f), 0f).normalized;
            return Quaternion.AngleAxis(angle, axis);
        }

        private void BindSlatPose()
        {
            slatReady = slats != null && slats.Skins != null && slats.Skins.Length > slatIndex && Healthy(slats.Skins[slatIndex]);
            if (slatReady)
            {
                Transform slatTr = slats.Skins[slatIndex].transform;
                toRest = slatTr.parent.worldToLocalMatrix * Frame.localToWorldMatrix;
                toOwner = Frame.worldToLocalMatrix * slatTr.localToWorldMatrix;
            }
        }

        internal Vector3 Lip(float s)
        {
            Vector3 basePt = Base(s, 0f);
            if (!slatReady)
            {
                return basePt;
            }
            Vector3 moved = toOwner.MultiplyPoint3x4(toRest.MultiplyPoint3x4(basePt));
            return Vector3.Lerp(basePt, moved, Outer ? 1f : Smooth(2.42f, 2.56f, Mathf.Abs(basePt.x)));
        }

        private Vector3 Base(float s, float u)
        {
            s = Mathf.Clamp01(s);
            u = Mathf.Clamp01(u);
            float fs = s * (rows - 1);
            float fu = u * (cols - 1);
            int r0 = Mathf.Min(rows - 2, (int)fs);
            int c0 = Mathf.Min(cols - 2, (int)fu);
            int idx = r0 * cols + c0;
            return Vector3.Lerp(
                Vector3.Lerp(basis[idx], basis[idx + cols], fs - r0),
                Vector3.Lerp(basis[idx + 1], basis[idx + cols + 1], fs - r0),
                fu - c0);
        }

        private float EdgeFraction(float s)
        {
            return Outer ? (1f - Smooth(0f, 0.29f, s)) : Smooth(0.7f, 1f, s);
        }

        private Vector3 EdgeShape(float s, float u)
        {
            float cu = Mathf.Clamp(u, 0f, 1.2f);
            float ramp = Smooth(0.035f, 0.38f, cu);
            float sweep = (0.2f * cu + 0.8f * cu * cu) * ramp;
            float dir = Outer ? 1f : -1f;
            float spanPow = Mathf.Pow(Outer ? (1f - Mathf.Clamp01(s)) : Mathf.Clamp01(s), 2.1f);
            Vector3 offset = SpanAxis * (dir * (Outer ? 0.22f : 0.26f) * sweep * spanPow);

            float edgeT = Outer ? Mathf.Clamp01((0.29f - s) / 0.29f) : Mathf.Clamp01((s - 0.7f) / 0.3f);
            float curl = (Outer ? 2.65f : 3.35f) * Smooth(0.06f, 0.82f, cu);
            float width = Outer ? 0.2f : 0.24f;
            if (curl > 0.0001f)
            {
                float r = width / curl;
                float theta = edgeT * curl;
                Vector3 inward = SpanAxis * (-dir);
                offset += inward * (r * Mathf.Sin(theta) - width * edgeT);
                offset += Normal * (r * (1f - Mathf.Cos(theta)));
            }
            return offset + Normal * (Outer ? 0.085f : 0.045f) * ramp * cu * spanPow;
        }

        private Vector3 Point(float s, float u)
        {
            float fs = Mathf.Clamp01(s) * 64f;
            float fu = Mathf.Clamp(u, 0f, 1.25f) * 64f;
            int r0 = Mathf.Min(63, (int)fs);
            int c0 = Mathf.Min(79, (int)fu);
            int idx = r0 * FlowCols + c0;
            return Vector3.Lerp(
                Vector3.Lerp(FlowPoint(idx), FlowPoint(idx + FlowCols), fs - r0),
                Vector3.Lerp(FlowPoint(idx + 1), FlowPoint(idx + FlowCols + 1), fs - r0),
                fu - c0);
        }

        private Vector3 FlowPoint(int i)
        {
            if (flowStamps[i] == flowGeneration)
            {
                return flowGrid[i];
            }
            int row = i / FlowCols;
            int col = i % FlowCols;
            float u = col / 64f;
            float cu = Mathf.Min(1f, u);
            Vector3 lip = flowLips[row];
            Vector3 p = flowBase[i] + (lip - restLips[row]) * (1f - Smooth(0.02f, 0.3f, cu));
            p += Normal * (0.028f + (Outer ? 0.1f : 0.055f) * cu * cu * flowLift) + flowEdge[i] * flowLift;
            Vector3 gBase = guideBase[row * 65 + Mathf.Min(col, 64)];
            p = lip + flowPose * (p - lip);
            p.x += flowCross * (restLips[row].z - gBase.z) * 0.35f;
            if (cu > 0.3f)
            {
                p.y = Mathf.Max(p.y, gBase.y + 0.018f);
            }
            flowGrid[i] = p;
            flowStamps[i] = flowGeneration;
            return p;
        }

        private void RefreshDiagnostics()
        {
            if (!flowVisible || diagnosticGeneration == flowGeneration)
            {
                return;
            }
            maxLift = midOpacity = 0f;
            for (int i = 0; i < 65; i++)
            {
                for (int j = 0; j < 65; j++)
                {
                    int idx = i * 65 + j;
                    veilPoints[idx] = FlowPoint(i * FlowCols + j);
                    maxLift = Mathf.Max(maxLift, veilPoints[idx].y - guideBase[idx].y);
                    float a = flowSurvives[i] ? (flowIntensity * (guideOpacity[idx] + guideAttached[idx] + guideRoll[idx] * 0.065f)) : 0f;
                    veilColor[idx] = new Color(1f, 1f, 1f, a);
                    midOpacity = Mathf.Max(midOpacity, veilColor[idx].a / 255f);
                }
            }
            diagnosticGeneration = flowGeneration;
        }

        internal Vector3 Sample(float s, float u, float alpha)
        {
            return Shape(s, u, Smooth(5f, 23f, alpha), Rotation(alpha));
        }

        private Vector3 Shape(float s, float u, float amount, Quaternion rotation)
        {
            float cu = Mathf.Clamp01(u);
            Vector3 b = Base(s, cu);
            Vector3 b0 = Base(s, 0f);
            Vector3 lip = Lip(s);
            Vector3 p = b + (lip - b0) * (1f - Smooth(0.02f, 0.3f, cu));
            p += Normal * (0.028f + (Outer ? 0.1f : 0.055f) * cu * cu * amount) + EdgeShape(s, u) * amount;
            if (u > 1f)
            {
                Vector3 dir = (Base(s, 1f) - Base(s, 0.96f)).normalized;
                p += dir * (u - 1f) * Vector3.Distance(Base(s, 0f), Base(s, 1f));
            }
            p = lip + rotation * (p - lip);
            p.x += crossflow * (b0.z - b.z) * 0.35f;
            if (cu > 0.3f)
            {
                p.y = Mathf.Max(p.y, b.y + 0.018f);
            }
            return p;
        }

        private float Footprint(float s, float u)
        {
            float span = Outer
                ? (Smooth(0.035f, 0.13f, s) * (1f - Smooth(0.9f, 1f, s)))
                : (Smooth(0f, 0.07f, s) * (1f - Smooth(0.91f, 0.985f, s)));
            float peak = 0.43f + 0.07f * Mathf.Sin(s * 7.8f + (Outer ? 1.4f : 0.1f));
            float width = Outer ? 0.22f : 0.26f;
            return span * Smooth(0f, 0.075f, u) * (1f - Smooth(0.78f, 1f, u)) * Mathf.Exp(-Mathf.Pow((u - peak) / width, 2f) * 0.65f);
        }

        private void Spawn(float time, bool wide, bool edge = false)
        {
            var wisp = new Wisp
            {
                Id = nextId++,
                Start = time,
                Wide = wide,
                Edge = edge,
                Span = !edge
                    ? (0.07f + Rand() * 0.87f)
                    : (Outer ? (0.025f + Rand() * 0.095f) : (0.88f + Rand() * 0.095f)),
                Width = wide ? (0.075f + Rand() * 0.055f) : (0.025f + Rand() * 0.04f),
                Opacity = wide ? (0.1f + Rand() * 0.09f) : (0.13f + Rand() * 0.16f),
                Delay = wide ? 0.004f : 0.0028f,
                Roll = (Rand() - 0.5f) * 1.2f
            };
            if (edge)
            {
                wisp.Width = 0.035f + Rand() * 0.045f;
                wisp.Opacity = 0.12f + Rand() * 0.1f;
                wisp.Delay = 0.005f + Rand() * 0.002f;
                wisp.Roll = Rand() * Mathf.PI * 2f;
            }
            for (int i = 0; i < wisp.Beads.Length; i++)
            {
                wisp.Beads[i].S = wisp.Span;
                wisp.Beads[i].U = 0.015f;
            }
            for (int j = 0; j < 32; j++)
            {
                wisp.Feather[j] = 0.65f + 0.65f * Mathf.PerlinNoise(wisp.Id * 0.73f + 1f, j * 0.23f + 3f);
            }
            Wisps.Add(wisp);
        }

        internal void Update(Vector3 airVelocity, float intensity, float time, float delta)
        {
            if (!Healthy(Owner) || Frame == null)
            {
                Volume.Hide();
                if (Renderer != null) Renderer.enabled = false;
                if (RibbonRenderer != null) RibbonRenderer.enabled = false;
                Wisps.Clear();
                if (Ribbons != null) Ribbons.Clear();
                flowVisible = false;
                MaxLift = MidOpacity = 0f;
                veilTimer = 0f;
                return;
            }

            Vector3 localVel = Frame.InverseTransformDirection(airVelocity);
            float panelAoA = Mathf.Atan2(-Vector3.Dot(localVel, Normal), localVel.z) * Mathf.Rad2Deg;
            smoothedAlpha = Mathf.Lerp(smoothedAlpha, panelAoA, 1f - Mathf.Exp(-delta / 0.22f));
            pose = Rotation(smoothedAlpha);
            liftAmount = Smooth(5f, 23f, smoothedAlpha);
            PivotAngle = Mathf.Clamp(smoothedAlpha * (Outer ? 0.24f : 0.12f), 0f, Outer ? 9f : 6f);
            worldNormal = Frame.TransformDirection(pose * Normal).normalized;
            crossflow = Mathf.Clamp(-localVel.x / Mathf.Max(20f, localVel.z), -0.25f, 0.25f);
            speedScale = Mathf.Lerp(0.76f, 1.3f, Mathf.InverseLerp(80f, 320f, localVel.magnitude));

            float scaledDt = Mathf.Min(delta, 0.12f) * speedScale;
            elapsed += scaledDt;
            time = elapsed;

            BindSlatPose();
            outerHealthy = Healthy(OuterOwner);
            bool visible = intensity > 0.004f && Healthy(Owner);
            Volume.Update(airVelocity, intensity, smoothedAlpha, outerHealthy, delta);

            Renderer.enabled = false;
            RibbonRenderer.enabled = visible;
            flowVisible = visible;
            if (!visible)
            {
                Wisps.Clear();
                Ribbons.Clear();
                MaxLift = MidOpacity = 0f;
                nextBirth = nextEdgeBirth = time;
                veilTimer = 0f;
                return;
            }

            Noise.Update(time);
            wispMaterial.mainTextureOffset = Noise.Offset;

            if (intensity > 0.1f)
            {
                if (time >= nextBirth && Wisps.Count < 40)
                {
                    Spawn(time, Rand() < 0.23f);
                    nextBirth = time + 0.018f + Rand() * 0.04f;
                }
                if (time >= nextEdgeBirth && Wisps.Count < 40)
                {
                    Spawn(time, wide: false, edge: true);
                    nextEdgeBirth = time + (Outer ? 0.075f : 0.06f) + Rand() * 0.07f;
                }
            }

            for (int w = Wisps.Count - 1; w >= 0; w--)
            {
                Wisp wisp = Wisps[w];
                bool done = true;
                for (int i = 0; i < wisp.Beads.Length; i++)
                {
                    Bead bead = wisp.Beads[i];
                    float age = time - wisp.Start - i * wisp.Delay;
                    if (age < 0f)
                    {
                        done = false;
                        continue;
                    }
                    bead.Born = true;
                    bead.Age = age;
                    float du = (Outer ? 3f : 2.55f) * (0.8f + 0.3f * bead.U) * (0.93f + 0.12f * Mathf.Sin(bead.S * 9f + (Outer ? 1.4f : 0.2f)));
                    float ds = wisp.Edge
                        ? (0.025f * Mathf.Sin(wisp.Roll + bead.U * 9f))
                        : ((Outer ? 0.26f : -0.18f) * (0.6f + 0.5f * bead.U) + 0.045f * Mathf.Sin(bead.S * 13f + bead.U * 7f));
                    bead.U += du * scaledDt;
                    bead.S += ds * scaledDt;
                    if (bead.U < 1.24f && age < 0.9f)
                    {
                        done = false;
                    }
                    MaxTravel = Mathf.Max(MaxTravel, bead.U - 0.015f);
                }
                if (done || time - wisp.Start > 1.1f)
                {
                    Completed++;
                    if (wisp.Edge) EdgeCompleted++;
                    Wisps.RemoveAt(w);
                }
            }

            Peak = Mathf.Max(Peak, Wisps.Count);
            EdgePeak = Mathf.Max(EdgePeak, Wisps.Count(w => w.Edge));

            veilTimer -= delta;
            if (veilTimer <= 0f)
            {
                veilTimer = 1f / 30f;
                if (++flowGeneration == int.MaxValue)
                {
                    Array.Clear(flowStamps, 0, flowStamps.Length);
                    flowGeneration = 1;
                }
                flowPose = pose;
                flowLift = liftAmount;
                flowCross = crossflow;
                flowIntensity = intensity;
                for (int r = 0; r < 65; r++)
                {
                    float s = r / 64f;
                    flowLips[r] = Lip(s);
                    flowSurvives[r] = Survives(s);
                }
                diagnosticGeneration = -1;
            }

            float sampleS = Outer ? 0.035f : 0.965f;
            SpanTransport = Mathf.Abs(Point(sampleS, 0.8f).x) - Mathf.Abs(Base(sampleS, 0.8f).x);

            points.Clear();
            colors.Clear();
            texcoord.Clear();

            foreach (Wisp wisp in Wisps)
            {
                for (int bi = 0; bi < wisp.Beads.Length; bi++)
                {
                    Bead bead = wisp.Beads[bi];
                    float u = bead.U;
                    float s = bead.S;
                    float env = (bead.Born && Survives(s))
                        ? (Smooth(0f, 0.025f, bead.Age)
                           * (1f - Smooth(0.91f, 1.23f, u))
                           * (1f - Smooth(0.94f, 1.06f, s))
                           * Smooth(-0.04f, 0.03f, s))
                        : 0f;
                    env *= beadOpacity[bi];
                    float fp = wisp.Edge ? 0.85f : (0.35f + 0.65f * Mathf.Clamp01(Footprint(Mathf.Clamp01(s), Mathf.Clamp01(u)) * 1.6f));
                    float liftRamp = Smooth(0.45f, 1.15f, u);
                    float lift = (Outer ? 0.18f : 0.11f) * liftRamp * (0.5f + 0.5f * Mathf.Sin(wisp.Roll + bi * 0.2f));
                    float feather = wisp.Feather[bi];
                    float width = wisp.Width * (0.75f + 0.65f * Mathf.Clamp01(u)) * feather;

                    Vector3 center = Point(s, u) + Normal * lift;
                    if (wisp.Edge)
                    {
                        float eEnv = Smooth(0.12f, 0.62f, u) * (1f - Smooth(0.92f, 1.23f, u));
                        float eRad = (Outer ? 0.075f : 0.058f) * eEnv * (0.65f + 0.35f * Mathf.Sin(wisp.Roll + u * 4f));
                        float eAng = wisp.Roll + bead.Age * (Outer ? 23f : -29f) + u * (Outer ? 3.7f : -5.2f);
                        center += SpanAxis * (eRad * Mathf.Cos(eAng)) + Normal * (eRad * Mathf.Sin(eAng) * 0.8f);
                    }

                    Vector3 tangentSpan = (Base(Mathf.Clamp01(s + 0.01f), Mathf.Clamp01(u)) - Base(Mathf.Clamp01(s - 0.01f), Mathf.Clamp01(u))).normalized;
                    float rollAng = wisp.Edge
                        ? (wisp.Roll + bead.Age * (Outer ? 23f : -29f))
                        : ((Outer ? 0.8f : -0.5f) * liftRamp + wisp.Roll * 0.2f);
                    Vector3 sideDir = tangentSpan * Mathf.Cos(rollAng) + Normal * Mathf.Sin(rollAng);

                    for (int ci = 0; ci < Cross; ci++)
                    {
                        float cp = crossPosition[ci];
                        float co = crossOpacity[ci];
                        points.Add(center + sideDir * (cp * width) + Normal * (crossHeight[ci] * width));
                        colors.Add(new Color(1f, 1f, 1f, intensity * wisp.Opacity * env * fp * co * feather));
                        texcoord.Add(Noise.UV(s + cp * width / (Outer ? 1.66f : 2.62f), Mathf.Clamp01(u)));
                    }
                }
            }

            bool rebuildTris = Ribbons.vertexCount != points.Count;
            if (rebuildTris)
            {
                indices.Clear();
                for (int wi = 0; wi < Wisps.Count; wi++)
                {
                    for (int bi = 1; bi < 32; bi++)
                    {
                        for (int ci = 0; ci < 4; ci++)
                        {
                            int a = wi * 32 * 5 + (bi - 1) * 5 + ci;
                            int b = a + 5;
                            indices.Add(a); indices.Add(b); indices.Add(a + 1);
                            indices.Add(a + 1); indices.Add(b); indices.Add(b + 1);
                        }
                    }
                }
                if (Side < 0)
                {
                    for (int i = 0; i < indices.Count; i += 3)
                    {
                        int tmp = indices[i + 1];
                        indices[i + 1] = indices[i + 2];
                        indices[i + 2] = tmp;
                    }
                }
                Ribbons.Clear();
            }

            Ribbons.SetVertices(points);
            Ribbons.SetColors(colors);
            Ribbons.SetUVs(0, texcoord);
            if (rebuildTris)
            {
                Ribbons.SetTriangles(indices, 0, false);
            }
            Ribbons.RecalculateNormals();
            Ribbons.RecalculateBounds();
        }

        internal Vector3 Flow(float s, float u, float alpha)
        {
            Vector3 d = Sample(s, Mathf.Min(0.99f, u + 0.04f), alpha) - Sample(s, u, alpha);
            if (d.sqrMagnitude <= 1e-6f)
            {
                return Vector3.back * 9f;
            }
            return d.normalized * (Outer ? 12f : 9f) * speedScale;
        }

        internal float Strength(float s, float u) => Footprint(s, u);

        internal void ApplyView(Camera camera, MaterialPropertyBlock block)
        {
            if (Frame == null || Renderer == null || camera == null)
            {
                return;
            }
            Vector3 midWorld = Frame.TransformPoint(Point(0.5f, 0.45f));
            Vector3 toCam = (camera.transform.position - midWorld).normalized;
            float ndotv = Mathf.Abs(Vector3.Dot(worldNormal, toCam));
            LastViewFade = Smooth(0.025f, 0.28f, ndotv);
            Color col = new Color(0.9f, 0.94f, 0.96f, LastViewFade);
            block.SetColor("_BaseColor", col);
            block.SetColor("_Color", col);
            block.SetColor("_TintColor", col);
            Renderer.SetPropertyBlock(block);
        }

        public void Dispose()
        {
            Volume?.Dispose();
            Noise?.Dispose();
            if (veilMaterial != null) UnityEngine.Object.Destroy(veilMaterial);
            if (wispMaterial != null) UnityEngine.Object.Destroy(wispMaterial);
            if (Mesh != null) UnityEngine.Object.Destroy(Mesh);
            if (Ribbons != null) UnityEngine.Object.Destroy(Ribbons);
            if (Object != null) UnityEngine.Object.Destroy(Object);
            if (RibbonObject != null) UnityEngine.Object.Destroy(RibbonObject);
        }

        private static Material MakeMaterial(Material source, Texture2D texture)
        {
            var mat = new Material(source)
            {
                mainTexture = texture,
                mainTextureScale = Vector2.one,
                mainTextureOffset = Vector2.zero,
                renderQueue = 3000
            };
            if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", texture);
            if (mat.HasProperty("_Cull")) mat.SetFloat("_Cull", 0f);
            if (mat.HasProperty("_ZWrite")) mat.SetFloat("_ZWrite", 0f);
            mat.DisableKeyword("_FADING_ON");
            mat.DisableKeyword("_SOFTPARTICLES_ON");
            string[] fadeProps = { "_CameraFadingEnabled", "_SoftParticlesEnabled" };
            for (int i = 0; i < fadeProps.Length; i++)
            {
                if (mat.HasProperty(fadeProps[i])) mat.SetFloat(fadeProps[i], 0f);
            }
            string[] colorProps = { "_Color", "_BaseColor" };
            for (int i = 0; i < colorProps.Length; i++)
            {
                if (mat.HasProperty(colorProps[i])) mat.SetColor(colorProps[i], Color.white);
            }
            return mat;
        }
    }
}
