using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering;

namespace F4PhantomMod
{
    public sealed class F4VaporVisuals : MonoBehaviour
    {
        private sealed class Anchor
        {
            internal F4DamageNode Wing;
            internal Vector3 Point;
            internal int Band;
            internal int Side;
            internal float Carry;
            internal F4VaporSurface Guide;
            internal float Span;
        }

        private sealed class NativeBinding
        {
            internal VaporEffect Effect;
            internal VaporEmitter[] Original;
            internal VaporEmitter[] Replacement;
        }

        private sealed class RootBinding
        {
            internal VaporEmitter Emitter;
            internal F4DamageNode Wing;
            internal Vector3 Point;
            internal Vector3 OriginalPosition;
            internal Quaternion OriginalRotation;
            internal Transform OriginalParent;
            internal ParticleSystem.MinMaxGradient OriginalColor;
            internal ParticleSystem.MinMaxCurve OriginalSize;
            internal float OriginalRate;
            internal bool OriginalEmission;
            internal bool OriginalLoop;
        }

        private Aircraft aircraft;
        private readonly List<Anchor> anchors = new List<Anchor>();
        private readonly List<NativeBinding> bindings = new List<NativeBinding>();
        private readonly List<RootBinding> roots = new List<RootBinding>();
        private readonly ParticleSystem[] systems = new ParticleSystem[8];
        private readonly List<F4VaporSurface> surfaces = new List<F4VaporSurface>();
        private readonly List<F4IntakeVaporSurface> intakeSurfaces = new List<F4IntakeVaporSurface>();

        private Material surfaceMaterial;
        private Material intakeMaterial;
        private Transform effectRoot;
        private uint randomState = 2654435769u;
        private bool ready;
        private Vector3 previousPosition;
        private float surfaceIntensity;
        private float airframeCondensation;

        private static readonly int CondensationId = Shader.PropertyToID("_F4AirframeCondensation");

        public Vector3 Intensity { get; private set; }
        public int LiveParticles => systems.Where(s => s != null).Sum(s => s.particleCount);
        public bool Ready => ready;
        public int NativeRootCount => roots.Count;
        public int SurfaceCount => surfaces.Count;

        public int ActiveAnchors(int side, int band)
        {
            return anchors.Count(a => a.Side == side && a.Band == band && Healthy(a.Wing));
        }

        public static Vector3 Envelope(float alpha, float speed, float g, float density, float weather, float detail, float mach)
        {
            float q = 0.0005f * Mathf.Max(0f, density) * speed * speed;
            float sFactor = Smooth(45f, 100f, speed);
            float qFactor = Smooth(1.2f, 9f, q);
            float atmFactor = Smooth(0.22f, 0.9f, density) * Mathf.Lerp(0.38f, 1f, Mathf.Clamp01(weather));
            float detailFactor = Smooth(0.3f, 0.8f, detail);
            float gFactor = Mathf.Lerp(0.7f, 1f, Mathf.Clamp01((Mathf.Abs(g) - 1f) / 4f));
            float machCut = 1f - Smooth(1.1f, 1.5f, mach);
            float common = sFactor * qFactor * atmFactor * detailFactor * gFactor * machCut;
            return new Vector3(
                Smooth(7f, 21f, alpha) * common * (1f - Smooth(28f, 40f, alpha)),
                Smooth(7f, 21f, alpha) * common * (1f - Smooth(30f, 43f, alpha)),
                Smooth(4f, 16f, Mathf.Abs(alpha)) * sFactor * qFactor * detailFactor * gFactor * Mathf.Lerp(0.55f, 1f, atmFactor) * machCut);
        }

        private static float Smooth(float start, float end, float value)
        {
            return Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(start, end, value));
        }

        private IEnumerator Start()
        {
            aircraft = GetComponent<Aircraft>();
            yield return null;
            if (isActiveAndEnabled && aircraft != null && F4Loader.IsF4Aircraft(aircraft))
            {
                Initialize();
            }
        }

        private void OnEnable()
        {
            if (aircraft != null)
            {
                StartCoroutine(RestartVisuals());
            }
        }

        private IEnumerator RestartVisuals()
        {
            yield return null;
            if (isActiveAndEnabled && !ready)
            {
                Initialize();
            }
        }

        private F4DamageNode[] CollectDamageNodes()
        {
            var list = new List<F4DamageNode>();
            var seen = new HashSet<F4DamageNode>();
            void AddFrom(Transform t)
            {
                if (t == null) return;
                foreach (var n in t.GetComponentsInChildren<F4DamageNode>(true))
                {
                    if (n != null && seen.Add(n)) list.Add(n);
                }
            }
            AddFrom(aircraft.transform);
            if (aircraft.cockpit != null) AddFrom(aircraft.cockpit.transform);
            var parts = aircraft.GetAllParts();
            if (parts != null)
            {
                for (int i = 0; i < parts.Count; i++)
                {
                    if (parts[i] != null) AddFrom(parts[i].transform);
                }
            }
            return list.ToArray();
        }

        private VaporEffect[] CollectVaporEffects()
        {
            var list = new List<VaporEffect>();
            var seen = new HashSet<VaporEffect>();
            void AddFrom(Transform t)
            {
                if (t == null) return;
                foreach (var v in t.GetComponentsInChildren<VaporEffect>(true))
                {
                    if (v != null && seen.Add(v)) list.Add(v);
                }
            }
            AddFrom(aircraft.transform);
            if (aircraft.cockpit != null) AddFrom(aircraft.cockpit.transform);
            var parts = aircraft.GetAllParts();
            if (parts != null)
            {
                for (int i = 0; i < parts.Count; i++)
                {
                    if (parts[i] != null) AddFrom(parts[i].transform);
                }
            }
            return list.ToArray();
        }

        private void Initialize()
        {
            if (aircraft == null)
            {
                return;
            }
            F4DamageNode[] allNodes = CollectDamageNodes();
            if (allNodes.Length == 0)
            {
                return;
            }

            VaporEffect[] effects = CollectVaporEffects();
            VaporEmitter[] allEmitters = effects
                .SelectMany(e => Traverse.Create(e).Field("emitters").GetValue<VaporEmitter[]>() ?? Array.Empty<VaporEmitter>())
                .Where(e => e != null && e.particles != null)
                .Distinct()
                .ToArray();

            VaporEmitter[] rootEmitters = allEmitters
                .Where(e =>
                    Traverse.Create(e).Field("localSpace").GetValue<bool>() &&
                    !Traverse.Create(e).Field("transonic").GetValue<bool>() &&
                    !Traverse.Create(e).Field("contrail").GetValue<bool>())
                .ToArray();

            VaporEmitter tipEmitter = allEmitters.FirstOrDefault(e =>
                e.particles.trails.enabled &&
                e.particles.GetComponent<ParticleSystemRenderer>() != null &&
                e.particles.GetComponent<ParticleSystemRenderer>().trailMaterial != null);

            if (rootEmitters.Length < 2 || tipEmitter == null)
            {
                Plugin.Log.LogWarning($"F-4 vapor visuals: native root/tip effects unavailable (roots={rootEmitters.Length}, tip={tipEmitter != null}); retaining original effects.");
                return;
            }

            if (Datum.origin == null)
            {
                return;
            }

            effectRoot = new GameObject("F4E_Vapor_Visuals").transform;
            effectRoot.SetParent(Datum.origin, false);

            systems[2] = CloneSystem(tipEmitter.particles, "Left tip vortex", 2);
            systems[3] = CloneSystem(tipEmitter.particles, "Right tip vortex", 2);
            systems[4] = CloneSystem(rootEmitters[0].particles, "Left slat wisps", 1);
            systems[5] = CloneSystem(rootEmitters[0].particles, "Right slat wisps", 1);
            systems[6] = CloneSystem(rootEmitters[0].particles, "Left intake seam wisp", 3);
            systems[7] = CloneSystem(rootEmitters[0].particles, "Right intake seam wisp", 3);

            Material tipTrailMat = tipEmitter.particles.GetComponent<ParticleSystemRenderer>().trailMaterial;
            int[] wispSlots = { 4, 5, 6, 7 };
            for (int i = 0; i < wispSlots.Length; i++)
            {
                systems[wispSlots[i]].GetComponent<ParticleSystemRenderer>().sharedMaterial = tipTrailMat;
            }

            intakeMaterial = new Material(tipTrailMat)
            {
                name = "F4 intake seam vapor material"
            };
            intakeMaterial.DisableKeyword("_FADING_ON");
            string[] fadeProps = { "_CameraFadingEnabled", "_SoftParticlesEnabled" };
            for (int i = 0; i < fadeProps.Length; i++)
            {
                if (intakeMaterial.HasProperty(fadeProps[i]))
                {
                    intakeMaterial.SetFloat(fadeProps[i], 0f);
                }
            }
            systems[6].GetComponent<ParticleSystemRenderer>().sharedMaterial = intakeMaterial;
            systems[7].GetComponent<ParticleSystemRenderer>().sharedMaterial = intakeMaterial;

            surfaceMaterial = new Material(rootEmitters[0].particles.GetComponent<ParticleSystemRenderer>().sharedMaterial)
            {
                name = "F4 wing vapor guide material",
                renderQueue = 3000
            };
            if (surfaceMaterial.HasProperty("_Cull")) surfaceMaterial.SetFloat("_Cull", 0f);
            if (surfaceMaterial.HasProperty("_ZWrite")) surfaceMaterial.SetFloat("_ZWrite", 0f);

            Transform refFrame = (aircraft.cockpit != null) ? aircraft.cockpit.transform : aircraft.transform;
            int[] sides = { -1, 1 };
            foreach (int side in sides)
            {
                string suffix = (side < 0) ? "Left" : "Right";
                F4DamageNode wingInner = allNodes.FirstOrDefault(n => n.name == "F4E_Zone_WingInner" + suffix);
                F4DamageNode wingOuter = allNodes.FirstOrDefault(n => n.name == "F4E_Zone_WingOuter" + suffix);
                F4DamageNode intakeNode = allNodes.FirstOrDefault(n => n.name == "F4E_Zone_Intake" + suffix);

                if (wingInner == null || wingOuter == null || intakeNode == null)
                {
                    Plugin.Log.LogWarning($"F-4 vapor visuals: missing zone node(s) on {suffix} side.");
                    continue;
                }

                string sideTag = (side < 0) ? "_L" : "_R";
                VaporEmitter rootEm = rootEmitters.FirstOrDefault(e => e.particles.name.EndsWith(sideTag, StringComparison.Ordinal))
                    ?? rootEmitters.FirstOrDefault(e =>
                    {
                        float lx = refFrame.InverseTransformPoint(e.particles.transform.position).x;
                        return (side < 0) ? (lx < 0f) : (lx >= 0f);
                    })
                    ?? rootEmitters[side < 0 ? 0 : 1];

                ParticleSystem ps = rootEm.particles;
                var main = ps.main;
                var emission = ps.emission;
                Transform psTr = ps.transform;
                Vector3 rootPt = F4VaporGeometry.Main[0];
                rootPt.x *= side;
                rootPt.y += 0.04f;

                roots.Add(new RootBinding
                {
                    Emitter = rootEm,
                    Wing = wingInner,
                    Point = rootPt,
                    OriginalParent = psTr.parent,
                    OriginalPosition = psTr.localPosition,
                    OriginalRotation = psTr.localRotation,
                    OriginalColor = main.startColor,
                    OriginalSize = main.startSize,
                    OriginalRate = emission.rateOverTimeMultiplier,
                    OriginalEmission = emission.enabled,
                    OriginalLoop = main.loop
                });

                ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
                psTr.SetParent(wingInner.transform, true);
                psTr.position = wingInner.transform.TransformPoint(rootPt);
                main.loop = true;
                emission.enabled = true;
                emission.rateOverTimeMultiplier = 0f;
                systems[(side >= 0) ? 1 : 0] = ps;

                anchors.Add(new Anchor
                {
                    Wing = wingInner,
                    Point = rootPt,
                    Band = 0,
                    Side = side
                });

                var innerSurface = new F4VaporSurface(aircraft, allNodes, wingInner, wingOuter, outer: false, side, surfaceMaterial);
                var outerSurface = new F4VaporSurface(aircraft, allNodes, wingOuter, null, outer: true, side, surfaceMaterial);
                surfaces.Add(innerSurface);
                surfaces.Add(outerSurface);

                F4VaporSurface[] pair = { innerSurface, outerSurface };
                float[] spanStops = { 0.07f, 0.23f, 0.39f, 0.55f, 0.71f, 0.87f, 0.95f };
                foreach (F4VaporSurface surf in pair)
                {
                    for (int si = 0; si < spanStops.Length; si++)
                    {
                        float span = spanStops[si];
                        Vector3 pt = surf.Sample(span, 0f, 0f);
                        anchors.Add(new Anchor
                        {
                            Wing = (Mathf.Abs(pt.x) < 3.82f) ? wingInner : wingOuter,
                            Point = pt,
                            Band = 1,
                            Side = side,
                            Guide = surf,
                            Span = span
                        });
                    }
                }

                intakeSurfaces.Add(new F4IntakeVaporSurface(intakeNode, side, wingInner));
                anchors.Add(new Anchor
                {
                    Wing = intakeNode,
                    Point = new Vector3(side * 0.83f, 1.19f, 2.75f),
                    Band = 3,
                    Side = side
                });
                anchors.Add(new Anchor
                {
                    Wing = intakeNode,
                    Point = new Vector3(side * 0.85f, 1.21f, 2.35f),
                    Band = 3,
                    Side = side
                });
                anchors.Add(new Anchor
                {
                    Wing = wingOuter,
                    Point = new Vector3(side * 5.85f, 0.45f, -3.55f),
                    Band = 2,
                    Side = side
                });
            }

            foreach (VaporEffect ve in effects)
            {
                VaporEmitter[] original = Traverse.Create(ve).Field("emitters").GetValue<VaporEmitter[]>();
                if (original == null) continue;
                VaporEmitter[] keep = original.Where(e =>
                    e != null && (
                        Traverse.Create(e).Field("transonic").GetValue<bool>() ||
                        Traverse.Create(e).Field("contrail").GetValue<bool>()))
                    .ToArray();
                if (keep.Length == original.Length)
                {
                    continue;
                }
                foreach (VaporEmitter removed in original.Except(keep))
                {
                    if (removed != null && removed.particles != null)
                    {
                        removed.particles.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
                    }
                }
                bindings.Add(new NativeBinding
                {
                    Effect = ve,
                    Original = original,
                    Replacement = keep
                });
                Traverse.Create(ve).Field("emitters").SetValue(keep);
            }

            previousPosition = aircraft.transform.position;
            randomState ^= (uint)GetInstanceID();
            ready = true;
        }

        private ParticleSystem CloneSystem(ParticleSystem source, string name, int band)
        {
            GameObject go = UnityEngine.Object.Instantiate(source.gameObject, effectRoot, false);
            go.name = name;
            go.transform.localPosition = Vector3.zero;
            go.transform.localRotation = Quaternion.identity;
            go.transform.localScale = Vector3.one;

            ParticleSystem ps = go.GetComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            ps.useAutoRandomSeed = false;
            ps.randomSeed = (uint)(191 + band * 31);

            var main = ps.main;
            main.playOnAwake = false;
            main.loop = true;
            main.stopAction = ParticleSystemStopAction.None;
            main.cullingMode = ParticleSystemCullingMode.AlwaysSimulate;
            main.simulationSpace = ParticleSystemSimulationSpace.Local;
            main.simulationSpeed = 1f;
            main.useUnscaledTime = false;
            main.maxParticles = band == 1 ? 128 : (band == 3 ? 64 : 256);
            main.gravityModifier = 0f;
            main.startSpeed = 0f;
            main.startSize3D = false;
            main.startRotation3D = false;
            main.scalingMode = ParticleSystemScalingMode.Shape;

            var emission = ps.emission; emission.enabled = false;
            var shape = ps.shape; shape.enabled = false;
            var collision = ps.collision; collision.enabled = false;
            var trigger = ps.trigger; trigger.enabled = false;
            var ext = ps.externalForces; ext.enabled = false;
            var fol = ps.forceOverLifetime; fol.enabled = false;
            var vol = ps.velocityOverLifetime; vol.enabled = false;
            var iv = ps.inheritVelocity; iv.enabled = false;
            var lvol = ps.limitVelocityOverLifetime; lvol.enabled = false;
            var rol = ps.rotationOverLifetime; rol.enabled = false;
            var rbs = ps.rotationBySpeed; rbs.enabled = false;
            var cbs = ps.colorBySpeed; cbs.enabled = false;
            var sbs = ps.sizeBySpeed; sbs.enabled = false;
            var sub = ps.subEmitters; sub.enabled = false;
            var lts = ps.lights; lts.enabled = false;

            var noise = ps.noise;
            noise.enabled = true;
            noise.strength = (band == 2) ? 0.6f : 0.1f;
            noise.frequency = 0.55f;
            noise.scrollSpeed = 0.35f;
            noise.damping = true;
            noise.quality = ParticleSystemNoiseQuality.Medium;

            var col = ps.colorOverLifetime;
            col.enabled = true;
            var grad = new Gradient();
            grad.SetKeys(
                new GradientColorKey[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                new GradientAlphaKey[]
                {
                    new GradientAlphaKey(0f, 0f),
                    new GradientAlphaKey(1f, (band == 2) ? 0.035f : 0.16f),
                    new GradientAlphaKey(0.65f, 0.65f),
                    new GradientAlphaKey(0f, 1f)
                });
            col.color = grad;

            var sol = ps.sizeOverLifetime;
            sol.enabled = true;
            sol.separateAxes = false;
            sol.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(
                new Keyframe(0f, 0.6f),
                new Keyframe(0.35f, 1f),
                new Keyframe(1f, 1.6f)));

            var trails = ps.trails;
            if (band == 2 && source.trails.enabled)
            {
                trails.enabled = true;
                trails.mode = ParticleSystemTrailMode.Ribbon;
                trails.ribbonCount = 1;
                trails.attachRibbonsToTransform = false;
                trails.worldSpace = false;
                trails.lifetime = 0.28f;
                trails.dieWithParticles = true;
                trails.sizeAffectsWidth = true;
                trails.widthOverTrail = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(
                    new Keyframe(0f, 0.7f),
                    new Keyframe(0.15f, 0.8f),
                    new Keyframe(0.65f, 0.55f),
                    new Keyframe(1f, 0f)));
            }
            else
            {
                trails.enabled = false;
            }

            var psr = ps.GetComponent<ParticleSystemRenderer>();
            psr.enabled = true;
            psr.forceRenderingOff = false;
            psr.shadowCastingMode = ShadowCastingMode.Off;
            psr.receiveShadows = false;
            if (band == 1 || band == 3)
            {
                psr.renderMode = ParticleSystemRenderMode.Stretch;
                psr.velocityScale = (band == 3) ? 0.002f : 0.005f;
                psr.lengthScale = 2f;
                psr.cameraVelocityScale = 0f;
            }

            ps.Play(true);
            return ps;
        }

        private static bool Healthy(F4DamageNode node)
        {
            return node != null && !node.hasDetachedVisual && !node.isFragmentedVisual &&
                   node.linkedPart != null && !node.linkedPart.IsDetached() && node.linkedPart.hitPoints > 0f;
        }

        private float RandomValue()
        {
            randomState ^= randomState << 13;
            randomState ^= randomState >> 17;
            randomState ^= randomState << 5;
            return (randomState & 0xFFFFFF) / 16777216f;
        }

        private void LateUpdate()
        {
            if (!ready || aircraft == null || Datum.origin == null)
            {
                return;
            }
            Rigidbody rb = (aircraft.cockpit != null && aircraft.cockpit.rb != null) ? aircraft.cockpit.rb : aircraft.rb;
            if (rb == null)
            {
                return;
            }
            float dt = Mathf.Min(Time.deltaTime, 0.25f);
            if (dt <= 0f)
            {
                return;
            }

            Transform refTr = (aircraft.cockpit != null) ? aircraft.cockpit.transform : aircraft.transform;
            Vector3 wind = aircraft.GetWindVelocity();
            Vector3 airVel = rb.velocity - wind;
            Vector3 localVel = refTr.InverseTransformDirection(airVel);
            float speed = localVel.magnitude;
            float alpha = Mathf.Atan2(-localVel.y, localVel.z) * Mathf.Rad2Deg;
            float density = Mathf.Max(0f, aircraft.airDensity);
            float alt = aircraft.GlobalPosition().y;
            float weather = (NetworkSceneSingleton<LevelInfo>.i != null) ? NetworkSceneSingleton<LevelInfo>.i.conditions : 0f;

            Vector3 target = aircraft.disabled
                ? Vector3.zero
                : Envelope(alpha, speed, aircraft.gForce, density, weather, aircraft.displayDetail, speed / LevelInfo.GetSpeedOfSound(alt));

            Vector3 intensity = Intensity;
            for (int i = 0; i < 3; i++)
            {
                float tau = (target[i] > intensity[i]) ? 0.28f : 0.6f;
                intensity[i] = Mathf.Lerp(intensity[i], target[i], 1f - Mathf.Exp(-dt / tau));
            }
            Intensity = intensity;

            float surfTau = (target.y > surfaceIntensity) ? 0.1f : 0.16f;
            surfaceIntensity = Mathf.Lerp(surfaceIntensity, target.y, 1f - Mathf.Exp(-dt / surfTau));

            float targetCond = Smooth(0.25f, 0.8f, weather) * Smooth(0.14f, 0.86f, target.y);
            float condTau = (targetCond > airframeCondensation) ? 0.24f : 0.2f;
            airframeCondensation = Mathf.Lerp(airframeCondensation, targetCond, 1f - Mathf.Exp(-dt / condTau));

            if (Vector3.Distance(previousPosition, aircraft.transform.position) > speed * dt + 80f)
            {
                for (int j = 0; j < systems.Length; j++)
                {
                    if (systems[j] != null) systems[j].Clear(true);
                }
            }
            previousPosition = aircraft.transform.position;

            foreach (RootBinding root in roots)
            {
                ParticleSystem ps = root.Emitter.particles;
                if (ps == null) continue;
                float thresh = root.Emitter.alphaThresholdVelocity.Evaluate(speed);
                float weight = Healthy(root.Wing) ? (intensity.x * Smooth(thresh - 2f, thresh + 4f, alpha)) : 0f;

                var emission = ps.emission;
                emission.rateOverTimeMultiplier = root.OriginalRate * weight;
                var main = ps.main;
                Color c = root.OriginalColor.color;
                c.a *= weight;
                main.startColor = c;

                ps.transform.position = root.Wing.transform.TransformPoint(root.Point);
                if (localVel.sqrMagnitude > 1f)
                {
                    ps.transform.rotation = Quaternion.LookRotation(-airVel, refTr.up);
                }
                if (weight > 0.005f)
                {
                    if (!ps.isPlaying) ps.Play(true);
                }
                else if (ps.isPlaying)
                {
                    ps.Stop(true, ParticleSystemStopBehavior.StopEmitting);
                }
            }

            foreach (F4VaporSurface surface in surfaces)
            {
                surface.Update(airVel, surfaceIntensity, Time.time, Time.deltaTime);
                ApplyCondensation(surface.Volume.Renderer);
            }
            foreach (F4IntakeVaporSurface intakeSurface in intakeSurfaces)
            {
                intakeSurface.Update(airVel, surfaceIntensity * 0.8f, Time.deltaTime);
                ApplyCondensation(intakeSurface.Renderer);
            }

            if (intensity.sqrMagnitude < 2.5e-5f && target == Vector3.zero)
            {
                return;
            }

            foreach (Anchor anchor in anchors)
            {
                if (anchor.Band == 0) continue;
                if (!Healthy(anchor.Wing))
                {
                    anchor.Carry = 0f;
                    continue;
                }

                float bandIntensity = (anchor.Band == 3) ? (intensity.y * 0.1f) : intensity[anchor.Band];
                if (bandIntensity < 0.005f) continue;

                float u = RandomValue() * 0.12f;
                if (anchor.Guide != null && RandomValue() > 0.6f)
                {
                    u = 0.18f + RandomValue() * 0.48f;
                }
                if (anchor.Guide != null)
                {
                    bandIntensity *= 0.45f + 0.55f * anchor.Guide.Strength(anchor.Span, u);
                }
                if (bandIntensity < 0.005f)
                {
                    anchor.Carry = 0f;
                    continue;
                }

                float rate = (anchor.Band == 3) ? 50f : ((anchor.Band == 1) ? 35f : 18f);
                anchor.Carry += dt * rate * bandIntensity;
                int count = Mathf.Min(32, (int)anchor.Carry);
                anchor.Carry -= count;
                if (count == 0) continue;

                Transform wingTr = anchor.Wing.transform;
                Vector3 localPt = (anchor.Guide != null) ? anchor.Guide.Sample(anchor.Span, u, anchor.Guide.PanelAlpha) : anchor.Point;
                Vector3 worldPt = wingTr.TransformPoint(localPt);
                Vector3 ptVel = (anchor.Wing.linkedPart.rb != null) ? anchor.Wing.linkedPart.rb.GetPointVelocity(worldPt) : rb.velocity;

                int sysIdx = (anchor.Band == 3)
                    ? ((anchor.Side < 0) ? 6 : 7)
                    : ((anchor.Band == 1) ? ((anchor.Side < 0) ? 4 : 5) : ((anchor.Side < 0) ? 2 : 3));
                ParticleSystem targetSys = systems[sysIdx];
                if (targetSys == null) continue;

                for (int k = 0; k < count; k++)
                {
                    int b = anchor.Band;
                    Vector3 jitter = wingTr.TransformDirection(new Vector3(RandomValue() - 0.5f, RandomValue() * 0.15f, RandomValue() - 0.5f)) * ((b == 1) ? 0.1f : 0.025f);
                    float velKeep = (b == 3) ? 0.99f : ((b == 1) ? 1f : 0.96f);
                    Vector3 flow = (anchor.Guide != null)
                        ? wingTr.TransformDirection(anchor.Guide.Flow(anchor.Span, u, anchor.Guide.PanelAlpha))
                        : wingTr.TransformDirection(new Vector3((RandomValue() - 0.5f) * 1.5f, 0.3f + RandomValue() * 0.5f, 0f));

                    var ep = new ParticleSystem.EmitParams
                    {
                        position = Datum.origin.InverseTransformPoint(worldPt + jitter),
                        velocity = Datum.origin.InverseTransformDirection(ptVel * velKeep + wind * (1f - velKeep) + flow),
                        startLifetime = (b == 3) ? (0.22f + RandomValue() * 0.1f) : ((b == 1) ? (0.18f + RandomValue() * 0.12f) : (0.6f + RandomValue() * 0.4f)),
                        startSize = (b == 3) ? (0.16f + RandomValue() * 0.1f) : ((b == 1) ? (0.16f + RandomValue() * 0.12f) : (0.12f + RandomValue() * 0.1f)),
                        startColor = new Color(1f, 1f, 1f, ((b == 3) ? 0.65f : ((b == 1) ? 0.32f : 0.4f)) * bandIntensity),
                        rotation = 0f
                    };
                    targetSys.Emit(ep, 1);
                }
            }
        }

        private void OnDisable()
        {
            StopAllCoroutines();
            foreach (NativeBinding binding in bindings)
            {
                if (binding.Effect != null && Traverse.Create(binding.Effect).Field("emitters").GetValue<VaporEmitter[]>() == binding.Replacement)
                {
                    Traverse.Create(binding.Effect).Field("emitters").SetValue(binding.Original);
                }
            }
            for (int i = 0; i < systems.Length; i++)
            {
                if (systems[i] != null)
                {
                    systems[i].Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
                }
            }
            foreach (RootBinding root in roots)
            {
                if (root.Emitter != null && root.Emitter.particles != null)
                {
                    ParticleSystem ps = root.Emitter.particles;
                    var main = ps.main;
                    var emission = ps.emission;
                    main.startColor = root.OriginalColor;
                    main.startSize = root.OriginalSize;
                    main.loop = root.OriginalLoop;
                    emission.rateOverTimeMultiplier = root.OriginalRate;
                    emission.enabled = root.OriginalEmission;
                    ps.transform.SetParent(root.OriginalParent, false);
                    ps.transform.localPosition = root.OriginalPosition;
                    ps.transform.localRotation = root.OriginalRotation;
                }
            }
            if (effectRoot != null)
            {
                UnityEngine.Object.Destroy(effectRoot.gameObject);
            }
            foreach (F4VaporSurface surface in surfaces) surface.Dispose();
            surfaces.Clear();
            foreach (F4IntakeVaporSurface intakeSurface in intakeSurfaces) intakeSurface.Dispose();
            intakeSurfaces.Clear();
            if (surfaceMaterial != null) UnityEngine.Object.Destroy(surfaceMaterial);
            surfaceMaterial = null;
            if (intakeMaterial != null) UnityEngine.Object.Destroy(intakeMaterial);
            intakeMaterial = null;
            effectRoot = null;
            bindings.Clear();
            roots.Clear();
            anchors.Clear();
            Array.Clear(systems, 0, systems.Length);
            Intensity = Vector3.zero;
            surfaceIntensity = 0f;
            airframeCondensation = 0f;
            ready = false;
        }

        private void ApplyCondensation(MeshRenderer renderer)
        {
            if (renderer != null && renderer.enabled && renderer.sharedMaterial != null)
            {
                renderer.sharedMaterial.SetFloat(CondensationId, airframeCondensation);
            }
        }
    }
}
