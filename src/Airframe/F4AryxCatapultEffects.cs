using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering;

namespace F4PhantomMod
{
    /// <summary>
    /// Carrier Catapult Deck Steam, Holdback Squat & Launch Kick — STRICTLY gated on Aryx's
    /// Carrier Mod (Aryx_NavalInterceptor1.AryxAircraftCatapult / AryxCatapultableAircraft).
    /// Zero hard DLL references; stays 100% dormant when Aryx's mod is not loaded or when
    /// the F-4E is not engaged on an Aryx catapult.
    /// </summary>
    public static class F4AryxCatapultEffects
    {
        // Cached reflection bindings for Aryx_NavalInterceptor1 (resolved lazily once)
        private static bool s_ReflectionResolved;
        private static Type s_CatapultType;
        private static Type s_CatapultableType;

        private static FieldInfo f_AssignedCatapult;
        private static FieldInfo f_CatCurrentAircraft;
        private static FieldInfo f_CatState;
        private static FieldInfo f_CatStateTimer;
        private static FieldInfo f_CatSpoolUpTime;
        private static FieldInfo f_CatCountdownRemaining;
        private static FieldInfo f_CatLaunchCountdownTime;
        private static FieldInfo f_CatLaunchDistance;
        private static FieldInfo f_CatLaunchPathLength;
        private static FieldInfo f_CatLaunchSpeed;
        private static FieldInfo f_CatCarrierRb;
        private static FieldInfo f_CatStartTransform;
        private static FieldInfo f_CatEndTransform;
        private static FieldInfo f_CatSledgeVisual;
        private static MethodInfo m_CatGetCarrierVelocityAt;

        private static bool s_ConstrainPatched;

        // Fast zero-allocation lookup from Aircraft -> active F4AryxCatapultBehaviour
        private static readonly ConditionalWeakTable<Aircraft, F4AryxCatapultBehaviour> s_ActiveBehaviours =
            new ConditionalWeakTable<Aircraft, F4AryxCatapultBehaviour>();

        // AryxAircraftCatapult.CatapultState enum integer values (verified from Aryx_FS-41.Eclipse)
        internal const int StateIdle = 0;
        internal const int StateCandidate = 1;
        internal const int StateEngaging = 2;
        internal const int StateSpooling = 3;
        internal const int StateReady = 4;
        internal const int StateCountdown = 5;
        internal const int StateLaunching = 6;
        internal const int StateCooldown = 7;

        // Main gear deck contact pivot relative to F4E_Catapult_Clutch (0, -1.768, 5.721) in visualRoot space:
        // Main gear tires touch the deck at (0, -1.768, -1.280) => delta = (0, 0, -7.001m).
        private static readonly Vector3 MainGearPivotFromClutch = new Vector3(0f, 0f, -7.001f);

        public static bool EnsureReflectionBound()
        {
            if (s_ReflectionResolved) return s_CatapultType != null && s_CatapultableType != null;
            s_ReflectionResolved = true;

            try
            {
                foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
                {
                    try
                    {
                        if (s_CatapultType == null)
                            s_CatapultType = asm.GetType("Aryx_NavalInterceptor1.AryxAircraftCatapult");
                        if (s_CatapultableType == null)
                            s_CatapultableType = asm.GetType("Aryx_NavalInterceptor1.AryxCatapultableAircraft");
                        if (s_CatapultType != null && s_CatapultableType != null)
                            break;
                    }
                    catch { }
                }

                if (s_CatapultType == null || s_CatapultableType == null)
                    return false;

                const BindingFlags BF = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
                f_AssignedCatapult      = s_CatapultableType.GetField("assignedCatapult", BF);
                f_CatCurrentAircraft    = s_CatapultType.GetField("currentAircraft", BF);
                f_CatState              = s_CatapultType.GetField("state", BF);
                f_CatStateTimer         = s_CatapultType.GetField("stateTimer", BF);
                f_CatSpoolUpTime        = s_CatapultType.GetField("spoolUpTime", BF);
                f_CatCountdownRemaining = s_CatapultType.GetField("countdownRemaining", BF);
                f_CatLaunchCountdownTime= s_CatapultType.GetField("launchCountdownTime", BF);
                f_CatLaunchDistance     = s_CatapultType.GetField("launchDistance", BF);
                f_CatLaunchPathLength   = s_CatapultType.GetField("launchPathLength", BF);
                f_CatLaunchSpeed        = s_CatapultType.GetField("launchSpeed", BF);
                f_CatCarrierRb          = s_CatapultType.GetField("carrierRb", BF);
                f_CatStartTransform     = s_CatapultType.GetField("startTransform", BF);
                f_CatEndTransform       = s_CatapultType.GetField("endTransform", BF);
                f_CatSledgeVisual       = s_CatapultType.GetField("sledgeVisual", BF);
                m_CatGetCarrierVelocityAt = s_CatapultType.GetMethod("GetCarrierVelocityAt", BF, null, new[] { typeof(Vector3) }, null);
            }
            catch (Exception ex)
            {
                Plugin.Log?.LogWarning($"[Aryx Catapult FX] Reflection bind notice: {ex.Message}");
                s_CatapultType = null;
                s_CatapultableType = null;
                return false;
            }

            return s_CatapultType != null && s_CatapultableType != null;
        }

        public static void EnsureConstrainPatched(Harmony harmony)
        {
            if (s_ConstrainPatched) return;
            if (!EnsureReflectionBound()) return;

            try
            {
                var target = s_CatapultType.GetMethod(
                    "ConstrainAircraftGroupToSledge",
                    BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance,
                    null,
                    new[] { typeof(Vector3), typeof(Quaternion) },
                    null);

                if (target != null)
                {
                    var prefix = typeof(F4AryxCatapultEffects).GetMethod(
                        nameof(ConstrainAircraftGroupToSledge_Prefix),
                        BindingFlags.Public | BindingFlags.Static);
                    harmony.Patch(target, prefix: new HarmonyMethod(prefix));
                    s_ConstrainPatched = true;
                    Plugin.Log?.LogInfo("[Aryx Catapult FX] Hooked AryxAircraftCatapult.ConstrainAircraftGroupToSledge for F-4E holdback squat & launch rebound.");
                }
            }
            catch (Exception ex)
            {
                Plugin.Log?.LogWarning($"[Aryx Catapult FX] Failed to patch ConstrainAircraftGroupToSledge: {ex.Message}");
            }
        }

        public static void AttachToAircraft(Aircraft aircraft, Component aryxCatapultable, Transform clutchTr, Transform visualRoot)
        {
            if (aircraft == null || aryxCatapultable == null) return;
            if (!EnsureReflectionBound()) return;

            var fx = aircraft.GetComponent<F4AryxCatapultBehaviour>();
            if (fx == null)
            {
                fx = aircraft.gameObject.AddComponent<F4AryxCatapultBehaviour>();
            }
            fx.Bind(aircraft, aryxCatapultable, clutchTr, visualRoot);
            s_ActiveBehaviours.Remove(aircraft);
            s_ActiveBehaviours.Add(aircraft, fx);
        }

        internal static void Unregister(Aircraft aircraft)
        {
            if (aircraft != null) s_ActiveBehaviours.Remove(aircraft);
        }

        /// <summary>
        /// Harmony Prefix on AryxAircraftCatapult.ConstrainAircraftGroupToSledge(Vector3, Quaternion).
        /// Applies authentic F-4E Phantom II holdback squat (pivoting nose-down around the main landing gear
        /// tires so main tires remain 100% flush on deck while the nose oleo visibly compresses onto the shuttle!)
        /// and crisp holdback-release rebound at launch ignition, strictly for F-4E aircraft.
        /// </summary>
        public static void ConstrainAircraftGroupToSledge_Prefix(
            object __instance,
            ref Vector3 clutchTargetPosition,
            ref Quaternion clutchTargetRotation)
        {
            if (__instance == null || f_CatCurrentAircraft == null) return;

            try
            {
                var ac = f_CatCurrentAircraft.GetValue(__instance) as Aircraft;
                if (ac == null || !F4Loader.IsF4Aircraft(ac)) return;

                if (!s_ActiveBehaviours.TryGetValue(ac, out var fx) || fx == null) return;

                float pitchDeg = fx.CurrentSquatPitchDeg;
                Vector3 microOffset = fx.CurrentHoldbackJitterLocal;

                if (Mathf.Abs(pitchDeg) < 0.0005f && microOffset.sqrMagnitude < 1e-9f)
                    return;

                // Rotate around the main gear deck contact pivot (0, 0, -7.001) in clutch-local space:
                // +pitchDeg around +X pitches the F-4 nose DOWN into the catapult shuttle while keeping
                // the main landing gear wheels pinned 100% flush on the carrier flight deck!
                Quaternion qSquat = Quaternion.Euler(pitchDeg, 0f, 0f);
                Vector3 localPosShift = (MainGearPivotFromClutch - (qSquat * MainGearPivotFromClutch)) + microOffset;

                clutchTargetPosition += clutchTargetRotation * localPosShift;
                clutchTargetRotation = clutchTargetRotation * qSquat;
            }
            catch { }
        }

        public static Vector3 GetCockpitEyeOffset(Aircraft aircraft)
        {
            if (aircraft == null) return Vector3.zero;
            if (s_ActiveBehaviours.TryGetValue(aircraft, out var fx) && fx != null)
                return fx.CurrentCockpitEyeKickOffset;
            return Vector3.zero;
        }

        public static Vector3 GetCockpitPanelOffset(Aircraft aircraft)
        {
            if (aircraft == null) return Vector3.zero;
            if (s_ActiveBehaviours.TryGetValue(aircraft, out var fx) && fx != null)
                return fx.CurrentCockpitPanelShakeOffset;
            return Vector3.zero;
        }

        public static float GetCockpitNeedleJitter(Aircraft aircraft)
        {
            if (aircraft == null) return 0f;
            if (s_ActiveBehaviours.TryGetValue(aircraft, out var fx) && fx != null)
                return fx.CurrentNeedleJitterBoost;
            return 0f;
        }

        // Reflection helpers used by F4AryxCatapultBehaviour
        internal static object ReadAssignedCatapult(Component catapultable)
        {
            if (catapultable == null || f_AssignedCatapult == null) return null;
            try
            {
                object val = f_AssignedCatapult.GetValue(catapultable);
                if (val is UnityEngine.Object uo && uo == null) return null;
                return val;
            }
            catch { return null; }
        }

        internal static Aircraft ReadCurrentAircraft(object catapult)
        {
            if (catapult == null || f_CatCurrentAircraft == null) return null;
            try { return f_CatCurrentAircraft.GetValue(catapult) as Aircraft; }
            catch { return null; }
        }

        internal static int ReadCatapultState(object catapult)
        {
            if (catapult == null || f_CatState == null) return StateIdle;
            try
            {
                object v = f_CatState.GetValue(catapult);
                return v != null ? Convert.ToInt32(v) : StateIdle;
            }
            catch { return StateIdle; }
        }

        internal static float ReadFloat(object obj, FieldInfo fi, float fallback = 0f)
        {
            if (obj == null || fi == null) return fallback;
            try { return Convert.ToSingle(fi.GetValue(obj)); }
            catch { return fallback; }
        }

        internal static float ReadSpoolProgress01(object catapult)
        {
            float t = ReadFloat(catapult, f_CatStateTimer, 0f);
            float dur = Mathf.Max(0.25f, ReadFloat(catapult, f_CatSpoolUpTime, 2.0f));
            return Mathf.Clamp01(t / dur);
        }

        internal static float ReadCountdownProgress01(object catapult)
        {
            float rem = ReadFloat(catapult, f_CatCountdownRemaining, 0f);
            float total = Mathf.Max(0.25f, ReadFloat(catapult, f_CatLaunchCountdownTime, 2.0f));
            return Mathf.Clamp01(1f - (rem / total));
        }

        internal static float ReadLaunchProgress01(object catapult)
        {
            float dist = ReadFloat(catapult, f_CatLaunchDistance, 0f);
            float len = Mathf.Max(1f, ReadFloat(catapult, f_CatLaunchPathLength, 70f));
            return Mathf.Clamp01(dist / len);
        }

        internal static float ReadLaunchSpeed(object catapult)
        {
            return ReadFloat(catapult, f_CatLaunchSpeed, 0f);
        }

        internal static Vector3 ReadCarrierVelocity(object catapult, Vector3 worldPos)
        {
            if (catapult == null) return Vector3.zero;
            try
            {
                if (m_CatGetCarrierVelocityAt != null)
                {
                    object res = m_CatGetCarrierVelocityAt.Invoke(catapult, new object[] { worldPos });
                    if (res is Vector3 v) return v;
                }
                if (f_CatCarrierRb != null)
                {
                    var rb = f_CatCarrierRb.GetValue(catapult) as Rigidbody;
                    if (rb != null) return rb.GetPointVelocity(worldPos);
                }
            }
            catch { }
            return Vector3.zero;
        }

        internal static Transform ReadSledgeOrStartTransform(object catapult)
        {
            if (catapult == null) return null;
            try
            {
                if (f_CatSledgeVisual != null)
                {
                    var tr = f_CatSledgeVisual.GetValue(catapult) as Transform;
                    if (tr != null) return tr;
                }
                if (f_CatStartTransform != null)
                {
                    var tr = f_CatStartTransform.GetValue(catapult) as Transform;
                    if (tr != null) return tr;
                }
            }
            catch { }
            return null;
        }

        internal static Vector3 ReadLaunchDirection(object catapult, Transform fallback)
        {
            if (catapult != null && f_CatStartTransform != null && f_CatEndTransform != null)
            {
                try
                {
                    var st = f_CatStartTransform.GetValue(catapult) as Transform;
                    var en = f_CatEndTransform.GetValue(catapult) as Transform;
                    if (st != null && en != null)
                    {
                        Vector3 d = en.position - st.position;
                        if (d.sqrMagnitude > 0.25f) return d.normalized;
                    }
                }
                catch { }
            }
            return fallback != null ? fallback.forward : Vector3.forward;
        }
    }

    /// <summary>
    /// Per-F-4E runtime controller for Aryx Carrier Catapult Deck Steam, Holdback Strut Squat,
    /// Tension Vibration, Launch Kick, and Steam/Shuttle Audio. Attached ONLY when Aryx's mod is loaded.
    /// </summary>
    public sealed class F4AryxCatapultBehaviour : MonoBehaviour
    {
        private Aircraft aircraft;
        private Component aryxCatapultable;
        private Transform clutchTr;
        private Transform visualRoot;

        // VFX & Audio (lazily built the first time this F-4E actually engages an Aryx catapult!)
        private bool fxBuilt;
        private Transform steamAnchor;
        private ParticleSystem psDeckSlotSteam;
        private ParticleSystem psShuttleJets;
        private ParticleSystem psCanopyWisps;
        private Material steamDeckMat;
        private Material steamJetMat;
        private Material steamWispMat;

        private AudioSource steamLoopAudio;
        private AudioLowPassFilter steamLoopLowPass;
        private AudioSource launchOneShotAudio;
        private AudioLowPassFilter launchOneShotLowPass;

        private static AudioClip SharedSteamLoopClip;
        private static AudioClip SharedLaunchShotClip;

        // Live catapult state & holdback squat physics
        private int lastCatState = F4AryxCatapultEffects.StateIdle;
        private bool wasEngaged;
        private float launchElapsed;
        private float postLaunchDecayTimer;

        // Holdback squat spring state (degrees: + = nose-down kneel, - = launch rebound nose-up)
        private float squatPitchDeg;
        private float squatPitchVel;
        private Vector3 holdbackJitterLocal;

        // Cockpit G-kick & rumble state (local player only)
        private float launchKick01;
        private float launchKickVel;
        private float nextRumbleShakeTime;
        private float smoothSteamVol;
        private float smoothSteamCutoff = 6500f;

        // Public readouts for ConstrainAircraftGroupToSledge_Prefix, F4CockpitController & F4PilotHeadController
        public float CurrentSquatPitchDeg => squatPitchDeg;
        public Vector3 CurrentHoldbackJitterLocal => holdbackJitterLocal;
        public Vector3 CurrentCockpitEyeKickOffset { get; private set; }
        public Vector3 CurrentCockpitPanelShakeOffset { get; private set; }
        public float CurrentNeedleJitterBoost { get; private set; }

        public void Bind(Aircraft ac, Component catapultable, Transform clutch, Transform visRoot)
        {
            aircraft = ac;
            aryxCatapultable = catapultable;
            clutchTr = clutch;
            visualRoot = visRoot;
        }

        private void OnDestroy()
        {
            F4AryxCatapultEffects.Unregister(aircraft);
            if (steamDeckMat != null) Destroy(steamDeckMat);
            if (steamJetMat != null) Destroy(steamJetMat);
            if (steamWispMat != null) Destroy(steamWispMat);
            if (steamAnchor != null) Destroy(steamAnchor.gameObject);
        }

        private bool IsLocalPlayerAircraft()
        {
            if (aircraft == null) return false;
            if (aircraft.IsLocalPlayer) return true;
            if (CombatHUD.i != null && CombatHUD.i.aircraft == aircraft) return true;
            try
            {
                if (GameManager.GetLocalAircraft(out Aircraft localAc) && localAc == aircraft)
                    return true;
            }
            catch { }
            return false;
        }

        private float ReadThrottle01()
        {
            if (aircraft == null) return 0f;
            try
            {
                var inp = aircraft.GetInputs();
                if (inp != null) return Mathf.Clamp01(inp.throttle);
            }
            catch { }
            return 0f;
        }

        /// <summary>
        /// Computes natural scene daylight brightness so alpha-blended deck steam matches
        /// bright daytime sunlight, golden dusk, and dark night carrier operations realistically.
        /// </summary>
        private static Color ComputeAmbientSteamTint()
        {
            Color amb = RenderSettings.ambientLight;
            float ambLum = amb.r * 0.299f + amb.g * 0.587f + amb.b * 0.114f;
            float sunLum = 0f;
            Color sunCol = Color.white;
            Light sun = RenderSettings.sun;
            if (sun != null && sun.enabled && sun.gameObject.activeInHierarchy)
            {
                // Sun elevation above horizon controls deck-level direct illumination
                float elev = Mathf.Clamp01(-sun.transform.forward.y * 2.5f + 0.12f);
                sunLum = sun.intensity * elev * 0.72f;
                sunCol = sun.color;
            }
            float l = Mathf.Clamp(ambLum * 0.85f + sunLum, 0.24f, 1.02f);
            Color tint = Color.Lerp(new Color(0.78f, 0.84f, 0.92f, 1f), Color.Lerp(Color.white, sunCol, 0.28f), Mathf.Clamp01(sunLum));
            return new Color(tint.r * l, tint.g * l, tint.b * l, 1f);
        }

        // =========================================================================
        // LAZY VFX & PROCEDURAL AUDIO CONSTRUCTION (BUILT ONLY ON FIRST ARYX HOOKUP)
        // =========================================================================
        private void EnsureFxBuilt()
        {
            if (fxBuilt) return;
            Transform parent = visualRoot != null ? visualRoot : (clutchTr != null ? clutchTr.parent : transform);
            if (parent == null) return;
            fxBuilt = true;

            int layer = parent.gameObject.layer;
            Texture2D smokeTex = F4ColdWarSystemsBehaviour.GetSmokeSheetTexture();

            var anchorGo = new GameObject("F4E_AryxCatapult_SteamRoot") { layer = layer };
            anchorGo.transform.SetParent(parent, false);
            anchorGo.transform.localPosition = Vector3.zero;
            anchorGo.transform.localRotation = Quaternion.identity;
            steamAnchor = anchorGo.transform;

            steamDeckMat = F4ColdWarSystemsBehaviour.CreateTorchEffectMat(
                "F4E_AryxCat_DeckSteamMat", smokeTex, additive: false, Color.white, renderQueue: 3036);
            steamJetMat = F4ColdWarSystemsBehaviour.CreateTorchEffectMat(
                "F4E_AryxCat_ShuttleJetMat", smokeTex, additive: false, Color.white, renderQueue: 3038);
            steamWispMat = F4ColdWarSystemsBehaviour.CreateTorchEffectMat(
                "F4E_AryxCat_CanopyWispMat", smokeTex, additive: false, Color.white, renderQueue: 3040);

            // -----------------------------------------------------------------
            // LAYER A: Catapult Track Slot Billowing Deck Steam (under nose & slot)
            // Runs along the steam track directly beneath the nose gear & radome
            // -----------------------------------------------------------------
            {
                var go = new GameObject("F4E_AryxCat_DeckSlotSteamPS") { layer = layer };
                go.transform.SetParent(steamAnchor, false);
                go.transform.localPosition = new Vector3(0f, -1.72f, 5.85f);
                go.transform.localRotation = Quaternion.Euler(-90f, 0f, 0f); // +Z points UP off the deck!

                psDeckSlotSteam = go.AddComponent<ParticleSystem>();
                var main = psDeckSlotSteam.main;
                main.loop = true;
                main.playOnAwake = false;
                main.simulationSpace = ParticleSystemSimulationSpace.World;
                main.startLifetime = new ParticleSystem.MinMaxCurve(1.65f, 3.10f);
                main.startSpeed = new ParticleSystem.MinMaxCurve(1.4f, 3.2f);
                main.startSize = new ParticleSystem.MinMaxCurve(0.85f, 1.55f);
                main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
                main.startColor = new Color(0.95f, 0.97f, 0.99f, 0.44f);
                main.gravityModifier = -0.08f; // Gentle thermal steam buoyancy
                main.maxParticles = 420;

                var em = psDeckSlotSteam.emission;
                em.enabled = false;
                em.rateOverTime = 0f;
                em.rateOverDistance = 0f;

                var shape = psDeckSlotSteam.shape;
                shape.enabled = true;
                shape.shapeType = ParticleSystemShapeType.Box;
                // Because localRotation = (-90, 0, 0), local Y is along fuselage Z (track length)!
                shape.scale = new Vector3(0.42f, 4.4f, 0.08f);

                var vel = psDeckSlotSteam.velocityOverLifetime;
                vel.enabled = true;
                vel.space = ParticleSystemSimulationSpace.World;
                vel.x = new ParticleSystem.MinMaxCurve(0f);
                vel.y = new ParticleSystem.MinMaxCurve(0.8f);
                vel.z = new ParticleSystem.MinMaxCurve(0f);

                var noise = psDeckSlotSteam.noise;
                noise.enabled = true;
                noise.strength = 1.15f;
                noise.frequency = 0.55f;
                noise.scrollSpeed = 0.85f;

                var rol = psDeckSlotSteam.rotationOverLifetime;
                rol.enabled = true;
                rol.z = new ParticleSystem.MinMaxCurve(-0.95f, 0.95f);

                F4ColdWarSystemsBehaviour.ConfigureSpriteSheet4x4(psDeckSlotSteam, 0.16f);

                var col = psDeckSlotSteam.colorOverLifetime;
                col.enabled = true;
                var grad = new Gradient();
                grad.SetKeys(
                    new[] {
                        new GradientColorKey(new Color(0.98f, 0.99f, 1.00f), 0.00f),
                        new GradientColorKey(new Color(0.92f, 0.94f, 0.97f), 0.55f),
                        new GradientColorKey(new Color(0.84f, 0.87f, 0.91f), 1.00f)
                    },
                    new[] {
                        new GradientAlphaKey(0.00f, 0.00f),
                        new GradientAlphaKey(0.85f, 0.14f),
                        new GradientAlphaKey(0.55f, 0.55f),
                        new GradientAlphaKey(0.00f, 1.00f)
                    });
                col.color = grad;

                var sz = psDeckSlotSteam.sizeOverLifetime;
                sz.enabled = true;
                sz.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(
                    new Keyframe(0.00f, 0.48f),
                    new Keyframe(0.32f, 1.45f),
                    new Keyframe(0.75f, 2.55f),
                    new Keyframe(1.00f, 3.35f)));

                var pr = go.GetComponent<ParticleSystemRenderer>();
                pr.sharedMaterial = steamDeckMat;
                pr.shadowCastingMode = ShadowCastingMode.Off;
                pr.receiveShadows = false;
            }

            // -----------------------------------------------------------------
            // LAYER B: Pressurized Shuttle Cylinder Deck-Carpet Steam Jets
            // Spills sideways & aft tightly across the flight deck around the nose tires
            // -----------------------------------------------------------------
            {
                var go = new GameObject("F4E_AryxCat_ShuttleJetsPS") { layer = layer };
                go.transform.SetParent(steamAnchor, false);
                go.transform.localPosition = new Vector3(0f, -1.70f, 5.72f);
                go.transform.localRotation = Quaternion.Euler(-78f, 0f, 0f);

                psShuttleJets = go.AddComponent<ParticleSystem>();
                var main = psShuttleJets.main;
                main.loop = true;
                main.playOnAwake = false;
                main.simulationSpace = ParticleSystemSimulationSpace.World;
                main.startLifetime = new ParticleSystem.MinMaxCurve(0.85f, 1.75f);
                main.startSpeed = new ParticleSystem.MinMaxCurve(3.4f, 6.8f);
                main.startSize = new ParticleSystem.MinMaxCurve(0.55f, 1.05f);
                main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
                main.startColor = new Color(0.97f, 0.98f, 1.00f, 0.50f);
                main.gravityModifier = -0.04f;
                main.maxParticles = 280;

                var em = psShuttleJets.emission;
                em.enabled = false;
                em.rateOverTime = 0f;
                em.rateOverDistance = 0f;

                var shape = psShuttleJets.shape;
                shape.enabled = true;
                shape.shapeType = ParticleSystemShapeType.Cone;
                shape.angle = 62f; // Wide low fan hugging the flight deck around the nose strut!
                shape.radius = 0.22f;

                var vel = psShuttleJets.velocityOverLifetime;
                vel.enabled = true;
                vel.space = ParticleSystemSimulationSpace.World;

                var noise = psShuttleJets.noise;
                noise.enabled = true;
                noise.strength = 1.6f;
                noise.frequency = 0.95f;
                noise.scrollSpeed = 1.4f;

                var rol = psShuttleJets.rotationOverLifetime;
                rol.enabled = true;
                rol.z = new ParticleSystem.MinMaxCurve(-1.6f, 1.6f);

                F4ColdWarSystemsBehaviour.ConfigureSpriteSheet4x4(psShuttleJets, 0.24f);

                var col = psShuttleJets.colorOverLifetime;
                col.enabled = true;
                var grad = new Gradient();
                grad.SetKeys(
                    new[] {
                        new GradientColorKey(new Color(1.00f, 1.00f, 1.00f), 0.00f),
                        new GradientColorKey(new Color(0.90f, 0.93f, 0.96f), 0.65f),
                        new GradientColorKey(new Color(0.82f, 0.85f, 0.90f), 1.00f)
                    },
                    new[] {
                        new GradientAlphaKey(0.00f, 0.00f),
                        new GradientAlphaKey(0.88f, 0.10f),
                        new GradientAlphaKey(0.45f, 0.58f),
                        new GradientAlphaKey(0.00f, 1.00f)
                    });
                col.color = grad;

                var sz = psShuttleJets.sizeOverLifetime;
                sz.enabled = true;
                sz.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(
                    new Keyframe(0.00f, 0.45f),
                    new Keyframe(0.35f, 1.65f),
                    new Keyframe(1.00f, 3.10f)));

                var pr = go.GetComponent<ParticleSystemRenderer>();
                pr.sharedMaterial = steamJetMat;
                pr.shadowCastingMode = ShadowCastingMode.Off;
                pr.receiveShadows = false;
            }

            // -----------------------------------------------------------------
            // LAYER C: Soft Translucent Canopy & Intake Drift Wisps
            // Curls gracefully past the nose radome, splitter plates & lower windscreen
            // without ever obstructing cockpit HUD visibility!
            // -----------------------------------------------------------------
            {
                var go = new GameObject("F4E_AryxCat_CanopyWispsPS") { layer = layer };
                go.transform.SetParent(steamAnchor, false);
                go.transform.localPosition = new Vector3(0f, -0.55f, 6.85f);
                go.transform.localRotation = Quaternion.Euler(-55f, 0f, 0f);

                psCanopyWisps = go.AddComponent<ParticleSystem>();
                var main = psCanopyWisps.main;
                main.loop = true;
                main.playOnAwake = false;
                main.simulationSpace = ParticleSystemSimulationSpace.World;
                main.startLifetime = new ParticleSystem.MinMaxCurve(1.10f, 2.05f);
                main.startSpeed = new ParticleSystem.MinMaxCurve(1.2f, 2.6f);
                main.startSize = new ParticleSystem.MinMaxCurve(1.10f, 1.95f);
                main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
                main.startColor = new Color(0.95f, 0.97f, 1.00f, 0.20f);
                main.gravityModifier = -0.10f;
                main.maxParticles = 140;

                var em = psCanopyWisps.emission;
                em.enabled = false;
                em.rateOverTime = 0f;

                var shape = psCanopyWisps.shape;
                shape.enabled = true;
                shape.shapeType = ParticleSystemShapeType.Box;
                shape.scale = new Vector3(1.65f, 1.20f, 0.35f);

                var vel = psCanopyWisps.velocityOverLifetime;
                vel.enabled = true;
                vel.space = ParticleSystemSimulationSpace.World;

                var noise = psCanopyWisps.noise;
                noise.enabled = true;
                noise.strength = 0.95f;
                noise.frequency = 0.65f;
                noise.scrollSpeed = 1.15f;

                var rol = psCanopyWisps.rotationOverLifetime;
                rol.enabled = true;
                rol.z = new ParticleSystem.MinMaxCurve(-0.75f, 0.75f);

                F4ColdWarSystemsBehaviour.ConfigureSpriteSheet4x4(psCanopyWisps, 0.14f);

                var col = psCanopyWisps.colorOverLifetime;
                col.enabled = true;
                var grad = new Gradient();
                grad.SetKeys(
                    new[] {
                        new GradientColorKey(new Color(0.98f, 0.99f, 1.00f), 0.00f),
                        new GradientColorKey(new Color(0.90f, 0.93f, 0.96f), 1.00f)
                    },
                    new[] {
                        new GradientAlphaKey(0.00f, 0.00f),
                        new GradientAlphaKey(0.78f, 0.22f),
                        new GradientAlphaKey(0.45f, 0.62f),
                        new GradientAlphaKey(0.00f, 1.00f)
                    });
                col.color = grad;

                var sz = psCanopyWisps.sizeOverLifetime;
                sz.enabled = true;
                sz.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(
                    new Keyframe(0.00f, 0.65f),
                    new Keyframe(0.50f, 1.55f),
                    new Keyframe(1.00f, 2.35f)));

                var pr = go.GetComponent<ParticleSystemRenderer>();
                pr.sharedMaterial = steamWispMat;
                pr.shadowCastingMode = ShadowCastingMode.Off;
                pr.receiveShadows = false;
            }

            // -----------------------------------------------------------------
            // PROCEDURAL CATAPULT AUDIO (Pressurized Steam Loop + Launch Clunk/Whoosh)
            // -----------------------------------------------------------------
            {
                var loopGo = new GameObject("F4E_AryxCat_SteamLoopAudio") { layer = layer };
                loopGo.transform.SetParent(steamAnchor, false);
                loopGo.transform.localPosition = new Vector3(0f, -1.60f, 5.72f);
                steamLoopAudio = loopGo.AddComponent<AudioSource>();
                if (SoundManager.i != null && SoundManager.i.EffectsMixer != null)
                    steamLoopAudio.outputAudioMixerGroup = SoundManager.i.EffectsMixer;
                steamLoopAudio.clip = GetOrCreateSteamLoopClip();
                steamLoopAudio.loop = true;
                steamLoopAudio.playOnAwake = false;
                steamLoopAudio.spatialBlend = 1.0f;
                steamLoopAudio.rolloffMode = AudioRolloffMode.Logarithmic;
                steamLoopAudio.minDistance = 8f;
                steamLoopAudio.maxDistance = 240f;
                steamLoopAudio.dopplerLevel = 0.2f;
                steamLoopAudio.volume = 0f;

                steamLoopLowPass = loopGo.AddComponent<AudioLowPassFilter>();
                steamLoopLowPass.cutoffFrequency = 6500f;
                steamLoopLowPass.lowpassResonanceQ = 1.0f;
            }

            {
                var shotGo = new GameObject("F4E_AryxCat_LaunchShotAudio") { layer = layer };
                shotGo.transform.SetParent(steamAnchor, false);
                shotGo.transform.localPosition = new Vector3(0f, -1.45f, 5.55f);
                launchOneShotAudio = shotGo.AddComponent<AudioSource>();
                if (SoundManager.i != null && SoundManager.i.EffectsMixer != null)
                    launchOneShotAudio.outputAudioMixerGroup = SoundManager.i.EffectsMixer;
                launchOneShotAudio.loop = false;
                launchOneShotAudio.playOnAwake = false;
                launchOneShotAudio.spatialBlend = 1.0f;
                launchOneShotAudio.rolloffMode = AudioRolloffMode.Logarithmic;
                launchOneShotAudio.minDistance = 12f;
                launchOneShotAudio.maxDistance = 380f;
                launchOneShotAudio.dopplerLevel = 0.2f;

                launchOneShotLowPass = shotGo.AddComponent<AudioLowPassFilter>();
                launchOneShotLowPass.cutoffFrequency = 9500f;
                launchOneShotLowPass.lowpassResonanceQ = 1.0f;
            }
        }

        private static AudioClip GetOrCreateSteamLoopClip()
        {
            if (SharedSteamLoopClip != null) return SharedSteamLoopClip;

            const int sr = 22050;
            const int samples = sr * 3;
            var data = new float[samples];
            var rng = new System.Random(1972);

            float lpLow = 0f, lpMid = 0f, lpHi = 0f;
            for (int i = 0; i < samples; i++)
            {
                float white = (float)(rng.NextDouble() * 2.0 - 1.0);
                // Band-shaped pressurized steam hiss (airy 1.2-5.5kHz rush + soft boiler pressure rumble)
                lpLow += (white - lpLow) * 0.025f;
                lpMid += (white - lpMid) * 0.16f;
                lpHi  += (white - lpHi) * 0.58f;

                float t = i / (float)sr;
                float cycle = 0.86f + 0.14f * Mathf.Sin(t * 2f * Mathf.PI * 1.3333f) * Mathf.Cos(t * 2f * Mathf.PI * 0.6667f);
                float hiss = (lpHi - lpMid) * 0.85f + (lpMid - lpLow) * 0.42f + lpLow * 0.72f;

                // Seamless loop fade across boundaries
                float env = 1f;
                if (i < 1024) env = i / 1024f;
                else if (i > samples - 1024) env = (samples - i) / 1024f;

                data[i] = Mathf.Clamp(hiss * cycle * env * 0.75f, -0.92f, 0.92f);
            }

            var clip = AudioClip.Create("F4E_AryxCat_SteamLoop", samples, 1, sr, false);
            clip.SetData(data, 0);
            SharedSteamLoopClip = clip;
            return clip;
        }

        private static AudioClip GetOrCreateLaunchShotClip()
        {
            if (SharedLaunchShotClip != null) return SharedLaunchShotClip;

            const int sr = 22050;
            const int samples = (int)(sr * 1.75f);
            var data = new float[samples];
            var rng = new System.Random(1974);

            float lpSub = 0f, lpSteam = 0f, lpAir = 0f;
            for (int i = 0; i < samples; i++)
            {
                float t = i / (float)sr;
                float white = (float)(rng.NextDouble() * 2.0 - 1.0);
                lpSub   += (white - lpSub) * 0.035f;
                lpSteam += (white - lpSteam) * 0.24f;
                lpAir   += (white - lpAir) * 0.68f;

                // 1. Heavy forged-steel holdback tension-bar release CLUNK-THUMP (0.00 - 0.14s)
                float clunkEnv = Mathf.Exp(-t * 24f);
                float hullThump = Mathf.Sin(2f * Mathf.PI * (82f - 28f * Mathf.Clamp01(t * 8f)) * t) * clunkEnv * 0.88f;
                float steelSnap = (Mathf.Sin(2f * Mathf.PI * 410f * t) * 0.35f + Mathf.Sin(2f * Mathf.PI * 760f * t) * 0.20f)
                                  * Mathf.Exp(-t * 48f);

                // 2. Pressurized C-13 steam piston blowdown & shuttle track WHOOOOSH (0.02 - 1.70s)
                float surgeAttack = Mathf.Clamp01(t / 0.065f);
                float surgeDecay = Mathf.Exp(-Mathf.Max(0f, t - 0.18f) * 1.95f);
                float steamRoar = ((lpAir - lpSteam) * 0.78f + (lpSteam - lpSub) * 0.62f + lpSub * 1.45f) * surgeAttack * surgeDecay;

                // 3. Shuttle rail rumble cadence during initial stroke
                float railRumble = Mathf.Sin(2f * Mathf.PI * (34f + t * 24f) * t) * surgeAttack * Mathf.Exp(-t * 2.8f) * 0.22f;

                float tail = (i > samples - 1024) ? (samples - i) / 1024f : 1f;
                data[i] = Mathf.Clamp((hullThump + steelSnap + steamRoar + railRumble) * tail, -0.96f, 0.96f);
            }

            var clip = AudioClip.Create("F4E_AryxCat_LaunchShot", samples, 1, sr, false);
            clip.SetData(data, 0);
            SharedLaunchShotClip = clip;
            return clip;
        }

        private void TriggerLaunchIgnitionEffects(bool isPlayer, bool inCockpit)
        {
            EnsureFxBuilt();

            // 1. Burst dense pressurized white steam straight out of the shuttle slot!
            if (psDeckSlotSteam != null)
            {
                if (!psDeckSlotSteam.isPlaying) psDeckSlotSteam.Play();
                psDeckSlotSteam.Emit(36);
            }
            if (psShuttleJets != null)
            {
                if (!psShuttleJets.isPlaying) psShuttleJets.Play();
                psShuttleJets.Emit(30);
            }
            if (psCanopyWisps != null)
            {
                if (!psCanopyWisps.isPlaying) psCanopyWisps.Play();
                psCanopyWisps.Emit(10);
            }

            // 2. Play layered holdback-snap CLUNK + steam blowdown WHOOSH!
            if (launchOneShotAudio != null)
            {
                AudioClip clip = GetOrCreateLaunchShotClip();
                if (clip != null)
                {
                    if (launchOneShotLowPass != null)
                        launchOneShotLowPass.cutoffFrequency = inCockpit ? 1150f : 10500f;
                    launchOneShotAudio.spatialBlend = inCockpit ? 0.18f : 1.0f;
                    launchOneShotAudio.pitch = UnityEngine.Random.Range(0.95f, 1.05f);
                    launchOneShotAudio.PlayOneShot(clip, inCockpit ? 0.50f : 0.62f);
                }
            }

            // 3. Visceral cockpit G-kick (head slammed back into headrest + shutter jolt!)
            launchKick01 = 1.0f;
            launchKickVel = 2.8f;
            nextRumbleShakeTime = Time.time + 0.08f;

            if (isPlayer)
            {
                try { aircraft.ShakeAircraft(0.85f, 0.06f); } catch { }
                if (inCockpit)
                {
                    try
                    {
                        var cockState = CameraStateManager.i?.currentState as CameraCockpitState;
                        cockState?.AddShake(0.82f, 0.42f);
                    }
                    catch { }
                }
            }
        }

        private static void SetParticleVelocity(ParticleSystem ps, Vector3 worldVel)
        {
            if (ps == null) return;
            var vel = ps.velocityOverLifetime;
            vel.enabled = true;
            vel.space = ParticleSystemSimulationSpace.World;
            vel.x = new ParticleSystem.MinMaxCurve(worldVel.x);
            vel.y = new ParticleSystem.MinMaxCurve(worldVel.y);
            vel.z = new ParticleSystem.MinMaxCurve(worldVel.z);
        }

        private static void SetEmission(ParticleSystem ps, float rateTime, float rateDist = 0f)
        {
            if (ps == null) return;
            bool emit = rateTime > 0.05f || rateDist > 0.01f;
            var em = ps.emission;
            em.enabled = emit;
            em.rateOverTime = rateTime;
            em.rateOverDistance = rateDist;
            if (emit)
            {
                if (!ps.isPlaying) ps.Play();
            }
            else if (ps.isPlaying)
            {
                ps.Stop(false, ParticleSystemStopBehavior.StopEmitting);
            }
        }

        private void Update()
        {
            if (aircraft == null || aryxCatapultable == null || aircraft.disabled)
            {
                ResetAllOutputs(Time.deltaTime);
                return;
            }

            float dt = Mathf.Clamp(Time.deltaTime, 0.0001f, 0.05f);

            // Strictly verify this F-4E is actively assigned to an Aryx carrier catapult!
            object cat = F4AryxCatapultEffects.ReadAssignedCatapult(aryxCatapultable);
            bool engaged = false;
            int catState = F4AryxCatapultEffects.StateIdle;

            if (cat != null)
            {
                Aircraft catAc = F4AryxCatapultEffects.ReadCurrentAircraft(cat);
                if (catAc == aircraft)
                {
                    catState = F4AryxCatapultEffects.ReadCatapultState(cat);
                    engaged = catState >= F4AryxCatapultEffects.StateEngaging &&
                              catState <= F4AryxCatapultEffects.StateLaunching;
                }
            }

            if (engaged)
            {
                postLaunchDecayTimer = 0f;
                EnsureFxBuilt();
            }
            else if (wasEngaged)
            {
                // Just released from launch (or aborted)
                if (lastCatState == F4AryxCatapultEffects.StateLaunching)
                {
                    postLaunchDecayTimer = 1.65f;
                }
                else
                {
                    postLaunchDecayTimer = 0f;
                }
            }

            bool isPlayer = IsLocalPlayerAircraft();
            bool inCockpit = isPlayer && CameraStateManager.cameraMode == CameraMode.cockpit;

            // Detect exact transition into Launching!
            if (engaged && catState == F4AryxCatapultEffects.StateLaunching && lastCatState != F4AryxCatapultEffects.StateLaunching)
            {
                launchElapsed = 0f;
                TriggerLaunchIgnitionEffects(isPlayer, inCockpit);
                if (isPlayer) F4WsoVoiceController.NotifyCarrierCatShot();
            }

            if (engaged)
            {
                float throttle01 = ReadThrottle01();
                UpdateHoldbackSquatAndKick(dt, cat, catState, throttle01, isPlayer, inCockpit);
                UpdateSteamAndAudio(dt, cat, catState, throttle01, inCockpit);
            }
            else if (postLaunchDecayTimer > 0f)
            {
                postLaunchDecayTimer = Mathf.Max(0f, postLaunchDecayTimer - dt);
                UpdatePostLaunchDecay(dt, inCockpit);
            }
            else
            {
                ResetAllOutputs(dt);
            }

            wasEngaged = engaged;
            lastCatState = engaged ? catState : F4AryxCatapultEffects.StateIdle;
        }

        private void UpdateHoldbackSquatAndKick(
            float dt,
            object cat,
            int catState,
            float throttle01,
            bool isPlayer,
            bool inCockpit)
        {
            float tNow = Time.time;

            if (catState == F4AryxCatapultEffects.StateLaunching)
            {
                launchElapsed += dt;
                float launchFrac = F4AryxCatapultEffects.ReadLaunchProgress01(cat);

                // Underdamped 2nd-order hydraulic spring release:
                // Nose oleo snaps free from +1.45° kneel -> crisp -0.38° unloading overshoot -> settles to 0° before bow!
                const float wn = 13.5f;
                const float zeta = 0.44f;
                float acc = -wn * wn * squatPitchDeg - 2f * zeta * wn * squatPitchVel;
                squatPitchVel += acc * dt;
                squatPitchDeg += squatPitchVel * dt;

                // Guarantee strictly 0° before bow separation (launchFrac >= 0.78) so release attitude is untouched
                float releaseFade = Mathf.Clamp01(1f - Mathf.Max(0f, (launchFrac - 0.55f) / 0.23f));
                squatPitchDeg *= releaseFade;
                if (releaseFade <= 0.001f) squatPitchVel = 0f;
                holdbackJitterLocal = Vector3.zero;

                // Sustained 4.5-5G launch kick pushing pilot's head back into the seat headrest + deck-track rattle
                float strokeG = Mathf.Clamp01(1f - Mathf.Max(0f, (launchFrac - 0.72f) / 0.28f));
                float initialPunch = Mathf.Exp(-launchElapsed * 5.5f) * 0.42f;
                float targetKick = (0.78f + initialPunch) * strokeG;
                launchKickVel += ((targetKick - launchKick01) * 42f - launchKickVel * 9.5f) * dt;
                launchKick01 = Mathf.Clamp(launchKick01 + launchKickVel * dt, 0f, 1.35f);

                float rattleAmp = (0.35f + 0.65f * Mathf.Clamp01(launchFrac * 2.5f)) * strokeG;
                CurrentCockpitEyeKickOffset = new Vector3(
                    Mathf.Sin(tNow * 117.3f) * 0.0045f * rattleAmp,
                    -0.011f * launchKick01 + Mathf.Cos(tNow * 143.7f) * 0.0055f * rattleAmp,
                    -0.044f * launchKick01 + Mathf.Sin(tNow * 83.1f) * 0.0035f * rattleAmp);

                CurrentCockpitPanelShakeOffset = new Vector3(
                    Mathf.Sin(tNow * 165f) * 0.0024f * rattleAmp,
                    Mathf.Cos(tNow * 212f) * 0.0028f * rattleAmp,
                    Mathf.Sin(tNow * 129f) * 0.0018f * rattleAmp);

                CurrentNeedleJitterBoost = 2.65f * strokeG;

                // Periodic rolling deck-shuttle rattle shocks in cockpit during the 1.6s launch stroke
                if (isPlayer && inCockpit && tNow >= nextRumbleShakeTime && launchFrac < 0.92f)
                {
                    nextRumbleShakeTime = tNow + 0.11f;
                    try
                    {
                        var cockState = CameraStateManager.i?.currentState as CameraCockpitState;
                        cockState?.AddShake(0.32f + 0.20f * strokeG, 0.15f);
                    }
                    catch { }
                }
            }
            else
            {
                // Pre-launch holdback squat & tension build-up:
                // Engaging -> light shuttle settle; Spooling/Ready/Countdown -> deep J79 holdback nose kneel!
                float thrustFactor = Mathf.SmoothStep(0.12f, 1.0f, throttle01);
                float abBonus = (throttle01 >= 0.88f) ? 0.18f : 0f;
                float targetSquatDeg;

                if (catState == F4AryxCatapultEffects.StateEngaging)
                {
                    targetSquatDeg = 0.22f + 0.18f * thrustFactor;
                }
                else if (catState == F4AryxCatapultEffects.StateSpooling)
                {
                    float spool01 = F4AryxCatapultEffects.ReadSpoolProgress01(cat);
                    targetSquatDeg = Mathf.Lerp(0.24f, 0.42f, spool01) + 0.88f * thrustFactor;
                }
                else // Ready or Countdown
                {
                    float countBoost = (catState == F4AryxCatapultEffects.StateCountdown)
                        ? 0.12f * F4AryxCatapultEffects.ReadCountdownProgress01(cat)
                        : 0f;
                    targetSquatDeg = 0.34f + 1.02f * thrustFactor + abBonus + countBoost;
                }

                // Cap at 1.42° (~0.173m nose squat) so nose oleo compresses deeply without ever bottoming out!
                targetSquatDeg = Mathf.Clamp(targetSquatDeg, 0f, 1.42f);

                // Smooth damped pneumatic/oleo settling
                const float wn = 7.2f;
                const float zeta = 0.82f;
                float acc = wn * wn * (targetSquatDeg - squatPitchDeg) - 2f * zeta * wn * squatPitchVel;
                squatPitchVel += acc * dt;
                squatPitchDeg += squatPitchVel * dt;

                // Subtle structural holdback tension shudder when J79s roar against the holdback bar
                float tension01 = (catState >= F4AryxCatapultEffects.StateSpooling)
                    ? Mathf.Clamp01((throttle01 - 0.55f) / 0.45f)
                    : 0f;

                if (tension01 > 0.01f)
                {
                    float shudder = tension01 * tension01;
                    squatPitchDeg += (Mathf.Sin(tNow * 63.7f) * 0.022f + Mathf.Cos(tNow * 97.1f) * 0.014f) * shudder;
                    holdbackJitterLocal = new Vector3(
                        Mathf.Sin(tNow * 84.3f) * 0.0018f * shudder,
                        Mathf.Cos(tNow * 112.9f) * 0.0022f * shudder,
                        Mathf.Sin(tNow * 51.7f) * 0.0020f * shudder);

                    CurrentCockpitEyeKickOffset = new Vector3(
                        Mathf.Sin(tNow * 91.2f) * 0.0014f * shudder,
                        Mathf.Cos(tNow * 119.5f) * 0.0016f * shudder,
                        0.008f * shudder); // Slight forward lean feeling as jet strains against holdback!

                    CurrentCockpitPanelShakeOffset = new Vector3(
                        Mathf.Sin(tNow * 137f) * 0.0012f * shudder,
                        Mathf.Cos(tNow * 173f) * 0.0014f * shudder,
                        0f);

                    CurrentNeedleJitterBoost = 0.85f * shudder;

                    if (isPlayer && inCockpit && tNow >= nextRumbleShakeTime)
                    {
                        nextRumbleShakeTime = tNow + 0.12f;
                        try
                        {
                            var cockState = CameraStateManager.i?.currentState as CameraCockpitState;
                            cockState?.AddShake(0.065f * shudder, 0.14f);
                        }
                        catch { }
                    }
                }
                else
                {
                    holdbackJitterLocal = Vector3.zero;
                    CurrentCockpitEyeKickOffset = Vector3.Lerp(CurrentCockpitEyeKickOffset, Vector3.zero, Mathf.Clamp01(dt * 10f));
                    CurrentCockpitPanelShakeOffset = Vector3.zero;
                    CurrentNeedleJitterBoost = 0f;
                }

                launchKick01 = Mathf.MoveTowards(launchKick01, 0f, dt * 4f);
                launchKickVel = 0f;
            }
        }

        private void UpdateSteamAndAudio(float dt, object cat, int catState, float throttle01, bool inCockpit)
        {
            if (!fxBuilt) return;

            // Keep steam color grounded to natural daylight / night ambient light!
            Color steamTint = ComputeAmbientSteamTint();
            if (steamDeckMat != null)
            {
                if (steamDeckMat.HasProperty("_BaseColor")) steamDeckMat.SetColor("_BaseColor", steamTint);
                if (steamDeckMat.HasProperty("_Color")) steamDeckMat.SetColor("_Color", steamTint);
            }
            if (steamJetMat != null)
            {
                if (steamJetMat.HasProperty("_BaseColor")) steamJetMat.SetColor("_BaseColor", steamTint);
                if (steamJetMat.HasProperty("_Color")) steamJetMat.SetColor("_Color", steamTint);
            }
            if (steamWispMat != null)
            {
                if (steamWispMat.HasProperty("_BaseColor")) steamWispMat.SetColor("_BaseColor", steamTint);
                if (steamWispMat.HasProperty("_Color")) steamWispMat.SetColor("_Color", steamTint);
            }

            // Compute world-space steam drift velocity:
            // Carrier deck velocity + realistic wind-over-deck flowing aft + gentle upward thermal rise
            Vector3 refPos = clutchTr != null ? clutchTr.position : transform.position;
            Vector3 carrierVel = F4AryxCatapultEffects.ReadCarrierVelocity(cat, refPos);
            Vector3 launchDir = F4AryxCatapultEffects.ReadLaunchDirection(cat, transform);
            Vector3 deckUp = visualRoot != null ? visualRoot.up : Vector3.up;

            // Stronger aft pull as twin J79 intakes suck air & exhaust rushes over the deck!
            float aftWind = 4.5f + 6.5f * throttle01 + (catState == F4AryxCatapultEffects.StateLaunching ? 3.5f : 0f);
            Vector3 slotWorldVel = carrierVel - launchDir * aftWind + deckUp * 1.15f;
            Vector3 jetWorldVel  = carrierVel - launchDir * (aftWind * 0.85f) + deckUp * 0.55f;
            Vector3 wispWorldVel = carrierVel - launchDir * (aftWind * 1.25f) + deckUp * 1.65f;

            SetParticleVelocity(psDeckSlotSteam, slotWorldVel);
            SetParticleVelocity(psShuttleJets, jetWorldVel);
            SetParticleVelocity(psCanopyWisps, wispWorldVel);

            // State-driven emission intensities
            float slotRate = 0f;
            float slotDistRate = 0f;
            float jetRate = 0f;
            float wispRate = 0f;
            float targetSteamAudio = 0f;
            float targetPitch = 0.92f;

            switch (catState)
            {
                case F4AryxCatapultEffects.StateEngaging:
                    slotRate = 16f;
                    jetRate = 6f;
                    wispRate = 4f;
                    targetSteamAudio = 0.10f;
                    targetPitch = 0.86f;
                    break;

                case F4AryxCatapultEffects.StateSpooling:
                {
                    float spool01 = F4AryxCatapultEffects.ReadSpoolProgress01(cat);
                    slotRate = Mathf.Lerp(26f, 58f, spool01) + 14f * throttle01;
                    jetRate  = Mathf.Lerp(10f, 28f, spool01) + 12f * throttle01;
                    wispRate = Mathf.Lerp(6f, 13f, spool01);
                    targetSteamAudio = Mathf.Lerp(0.16f, 0.28f, spool01);
                    targetPitch = Mathf.Lerp(0.90f, 1.04f, spool01);
                    break;
                }

                case F4AryxCatapultEffects.StateReady:
                    slotRate = 54f + 26f * throttle01;
                    jetRate  = 24f + 24f * throttle01;
                    wispRate = 12f + 6f * throttle01;
                    targetSteamAudio = 0.24f + 0.12f * throttle01;
                    targetPitch = 1.00f + 0.10f * throttle01;
                    break;

                case F4AryxCatapultEffects.StateCountdown:
                {
                    float c01 = F4AryxCatapultEffects.ReadCountdownProgress01(cat);
                    slotRate = 78f + 32f * c01;
                    jetRate  = 44f + 28f * c01;
                    wispRate = 16f + 6f * c01;
                    targetSteamAudio = 0.34f + 0.10f * c01;
                    targetPitch = 1.08f + 0.12f * c01;
                    break;
                }

                case F4AryxCatapultEffects.StateLaunching:
                {
                    float launchFrac = F4AryxCatapultEffects.ReadLaunchProgress01(cat);
                    float tailFade = Mathf.Clamp01(1f - Mathf.Max(0f, (launchFrac - 0.82f) / 0.18f));
                    slotRate = 145f * tailFade;
                    slotDistRate = 2.4f * tailFade; // Leaves a dramatic white steam ribbon down the entire catapult track!
                    jetRate  = 85f * tailFade;
                    wispRate = 10f * Mathf.Clamp01(1f - launchFrac * 2.2f); // Quickly clears windscreen once rolling fast
                    targetSteamAudio = 0.44f * tailFade;
                    targetPitch = 1.18f + 0.14f * launchFrac;
                    break;
                }
            }

            SetEmission(psDeckSlotSteam, slotRate, slotDistRate);
            SetEmission(psShuttleJets, jetRate, 0f);
            SetEmission(psCanopyWisps, wispRate, 0f);

            // Pressurized deck steam audio (muffled in cockpit, airy external deck hiss!)
            if (steamLoopAudio != null)
            {
                float viewGain = inCockpit ? 0.38f : 1.0f;
                float targetVol = targetSteamAudio * viewGain;
                float targetCut = inCockpit ? 820f : 8600f;
                smoothSteamVol = Mathf.Lerp(smoothSteamVol, targetVol, Mathf.Clamp01(dt * 8f));
                smoothSteamCutoff = Mathf.Lerp(smoothSteamCutoff, targetCut, Mathf.Clamp01(dt * 10f));

                if (smoothSteamVol > 0.004f)
                {
                    if (!steamLoopAudio.isPlaying) steamLoopAudio.Play();
                    steamLoopAudio.spatialBlend = inCockpit ? 0.25f : 1.0f;
                    steamLoopAudio.volume = smoothSteamVol;
                    steamLoopAudio.pitch = targetPitch;
                    if (steamLoopLowPass != null)
                        steamLoopLowPass.cutoffFrequency = smoothSteamCutoff;
                }
                else if (steamLoopAudio.isPlaying)
                {
                    steamLoopAudio.volume = 0f;
                    steamLoopAudio.Stop();
                }
            }
        }

        private void UpdatePostLaunchDecay(float dt, bool inCockpit)
        {
            // Stop all new steam emission immediately after clearing the bow (existing world particles linger & drift!)
            if (fxBuilt)
            {
                SetEmission(psDeckSlotSteam, 0f, 0f);
                SetEmission(psShuttleJets, 0f, 0f);
                SetEmission(psCanopyWisps, 0f, 0f);

                if (steamLoopAudio != null && steamLoopAudio.isPlaying)
                {
                    smoothSteamVol = Mathf.MoveTowards(smoothSteamVol, 0f, dt * 1.4f);
                    steamLoopAudio.volume = smoothSteamVol;
                    if (smoothSteamVol <= 0.002f) steamLoopAudio.Stop();
                }
            }

            // Smoothly return pilot's head from 5G launch headrest push back to neutral eye point!
            squatPitchDeg = Mathf.MoveTowards(squatPitchDeg, 0f, dt * 8f);
            squatPitchVel = 0f;
            holdbackJitterLocal = Vector3.zero;

            launchKickVel += (-launchKick01 * 28f - launchKickVel * 8.5f) * dt;
            launchKick01 = Mathf.Clamp(launchKick01 + launchKickVel * dt, -0.08f, 1.2f);
            if (Mathf.Abs(launchKick01) < 0.002f && Mathf.Abs(launchKickVel) < 0.005f)
            {
                launchKick01 = 0f;
                launchKickVel = 0f;
            }

            CurrentCockpitEyeKickOffset = new Vector3(0f, -0.010f * launchKick01, -0.042f * launchKick01);
            CurrentCockpitPanelShakeOffset = Vector3.Lerp(CurrentCockpitPanelShakeOffset, Vector3.zero, Mathf.Clamp01(dt * 14f));
            CurrentNeedleJitterBoost = Mathf.MoveTowards(CurrentNeedleJitterBoost, 0f, dt * 6f);
        }

        private void ResetAllOutputs(float dt)
        {
            squatPitchDeg = 0f;
            squatPitchVel = 0f;
            holdbackJitterLocal = Vector3.zero;
            launchKick01 = 0f;
            launchKickVel = 0f;
            CurrentCockpitEyeKickOffset = Vector3.zero;
            CurrentCockpitPanelShakeOffset = Vector3.zero;
            CurrentNeedleJitterBoost = 0f;

            if (fxBuilt)
            {
                SetEmission(psDeckSlotSteam, 0f, 0f);
                SetEmission(psShuttleJets, 0f, 0f);
                SetEmission(psCanopyWisps, 0f, 0f);

                if (steamLoopAudio != null && steamLoopAudio.isPlaying)
                {
                    smoothSteamVol = Mathf.MoveTowards(smoothSteamVol, 0f, Mathf.Max(0.01f, dt) * 1.8f);
                    steamLoopAudio.volume = smoothSteamVol;
                    if (smoothSteamVol <= 0.002f) steamLoopAudio.Stop();
                }
            }
        }
    }
}
