using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace F4PhantomMod
{
    public enum F4WsoDefenseMode
    {
        AutoAll = 0,
        FlaresOnly = 1,
        EcmOnly = 2,
        Off = 3
    }

    public enum F4WsoLabsRipple
    {
        Single = 1,
        Pair = 2,
        Stick4 = 4,
        All = 99
    }

    public enum F4WsoWeaselJamMode
    {
        AutoAll = 0,
        SamOnly = 1,
        LockOnly = 2,
        Off = 3
    }

    /// <summary>
    /// F-4E / F-4G Phantom II Backseat WSO Tactical Systems:
    ///   1. WSO Smart Defensive Officer (Auto-Flares & Capacitor-Managed Auto-Jammer Timing)
    ///   2. WSO F-4G Wild Weasel EWO (AN/APR-38 Chin Offensive Auto-Jammer)
    ///   3. WSO Auto-Pickle / AN/ASQ-91 LABS Toss-Bombing & CCRP Computer
    /// All systems dynamically scale with WSO stress/wounds and go completely OFFLINE if
    /// the WSO independently ejects or is KIA.
    /// </summary>
    public class F4WsoTacticalController : MonoBehaviour
    {
        // =====================================================================
        // Static registry & Harmony coordination for Aircraft.Countermeasures
        // =====================================================================
        private static readonly Dictionary<Aircraft, F4WsoTacticalController> ActiveByAircraft =
            new Dictionary<Aircraft, F4WsoTacticalController>();

        internal static bool s_InternalWsoCmCall;
        internal static bool s_InternalWsoWeaselFire;

        // Cached reflection into CountermeasureManager.countermeasureStations & Radar.jamAccumulation
        private static bool s_CmReflectionInit;
        private static FieldInfo s_CmStationsField;
        private static FieldInfo s_StationCountermeasuresField;
        private static FieldInfo s_StationThreatTypesField;
        private static FieldInfo s_StationAmmoField;
        private static FieldInfo s_StationMaxAmmoField;
        private static FieldInfo s_StationDisplayNameField;
        private static FieldInfo s_RadarJamAccumField;
        private static FieldInfo s_JammingPodRangeFalloffField;
        private static FieldInfo s_JammingPodDirectionField;

        private static void EnsureCmReflection()
        {
            if (s_CmReflectionInit) return;
            s_CmReflectionInit = true;
            try
            {
                const BindingFlags bf = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
                s_CmStationsField = typeof(CountermeasureManager).GetField("countermeasureStations", bf);
                Type stationType = typeof(CountermeasureManager).GetNestedType("CountermeasureStation", BindingFlags.NonPublic | BindingFlags.Public);
                if (stationType != null)
                {
                    s_StationCountermeasuresField = stationType.GetField("countermeasures", bf);
                    s_StationThreatTypesField = stationType.GetField("threatTypes", bf);
                    s_StationAmmoField = stationType.GetField("ammo", bf);
                    s_StationMaxAmmoField = stationType.GetField("maxAmmo", bf);
                    s_StationDisplayNameField = stationType.GetField("displayName", bf);
                }
                s_RadarJamAccumField = AccessTools.Field(typeof(Radar), "jamAccumulation");
                s_JammingPodRangeFalloffField = AccessTools.Field(typeof(JammingPod), "rangeFalloff");
                s_JammingPodDirectionField = AccessTools.Field(typeof(JammingPod), "directionTransform");
            }
            catch (Exception ex)
            {
                Plugin.Log?.LogWarning($"[F4E WSO Tactical] CountermeasureManager reflection init warning: {ex.Message}");
            }
        }

        internal static F4WsoTacticalController FindFor(Aircraft ac)
        {
            if (ac == null) return null;
            return ActiveByAircraft.TryGetValue(ac, out var ctrl) ? ctrl : null;
        }

        // =====================================================================
        // Core references
        // =====================================================================
        private Aircraft aircraft;
        private F4WsoVoiceController wsoVoice;
        private F4PhantomFlightBehaviour flightBehaviour;
        private F4CockpitDamageController damageCtrl;
        private PowerSupply powerSupply;
        private MissileWarning missileWarning;
        private bool subscribedRadarWarning;
        private bool registeredAircraft;

        // =====================================================================
        // System 1: WSO Smart Defensive Officer (Auto-Flares & Auto-Jammer)
        // =====================================================================
        private F4WsoDefenseMode defenseMode = F4WsoDefenseMode.AutoAll;
        private byte flareStationIdx = byte.MaxValue;
        private byte jammerStationIdx = byte.MaxValue;
        private int flareAmmoCached;
        private int flareMaxAmmoCached;
        private int cmStationCountCached;
        private float nextStationScanTime;

        private bool wsoHoldingCm;
        private byte wsoActiveStationIdx = byte.MaxValue;
        private byte savedPlayerStationIdx;
        private float pilotManualOverrideUntil;

        private float flareBurstEndTime;
        private float nextFlareBurstAllowedTime;
        private bool ecmRecharging;

        private readonly Dictionary<PersistentID, float> missileFirstSeen = new Dictionary<PersistentID, float>();
        private readonly List<PersistentID> staleMissileIds = new List<PersistentID>();
        private float nextPruneMissilesTime;

        // Live defensive HUD state
        private string cmHudStateText = "RDY";
        private Color cmHudStateColor = new Color(0.50f, 0.96f, 0.65f, 1f);
        private bool cmCurrentlyFiringFlare;
        private bool cmCurrentlyFiringEcm;
        private bool prevWsoOnboard = true;

        public bool IsActivelyHoldingCm => wsoHoldingCm;
        public byte ActiveWsoStationIndex => wsoActiveStationIdx;

        // =====================================================================
        // System 3: WSO F-4G Wild Weasel EWO (AN/APR-38 Chin Offensive Jammer)
        // =====================================================================
        private struct RwrEmitterRecord
        {
            public Unit Emitter;
            public float LastSeenTime;
            public float LastHardLockTime;
            public float PeakPower;
        }

        private struct FiringRadarThreat
        {
            public Unit RadarUnit;
            public float ShortestTti;
            public bool IsSarh;
            public bool IsGuidingRadar;
        }

        private F4WsoWeaselJamMode weaselJamMode = F4WsoWeaselJamMode.AutoAll;
        private WeaponStation weaselJamStation;
        private JammingPod weaselJamPod;
        private bool weaselHasChinJammer;
        private float nextWeaselStationScanTime;

        private readonly Dictionary<PersistentID, RwrEmitterRecord> recentRwrEmitters =
            new Dictionary<PersistentID, RwrEmitterRecord>();
        private readonly List<PersistentID> staleRwrEmitters = new List<PersistentID>();
        private float nextPruneRwrTime;

        private readonly Dictionary<PersistentID, FiringRadarThreat> activeFiringRadars =
            new Dictionary<PersistentID, FiringRadarThreat>();

        private Unit weaselTarget;
        private float weaselTargetHoldUntil;
        private float weaselLastActiveTime = -100f;
        private float weaselSpawnTime;
        private PersistentID weaselLastPilotLockId;
        private PersistentID weaselLastFiringThreatId;
        private bool weaselCapRecharging;
        private bool weaselHasFiredSinceCharge;
        private bool weaselCurrentlyJamming;
        private bool weaselJammingFiringThreat;
        private float weaselPilotOverrideUntil;
        private readonly HashSet<PersistentID> weaselBlindedCalledIds = new HashSet<PersistentID>();
        private readonly HashSet<PersistentID> weaselSeenCandidateIds = new HashSet<PersistentID>();

        private string weaselHudStateText = "STBY";
        private Color weaselHudStateColor = new Color(0.55f, 0.94f, 0.68f, 1f);

        internal bool IsWeaselJamStation(WeaponStation station)
        {
            return station != null && weaselJamStation != null && ReferenceEquals(station, weaselJamStation);
        }

        internal void NotifyPilotManualWeaselFire()
        {
            weaselPilotOverrideUntil = Time.time + 1.80f;
            weaselCurrentlyJamming = false;
        }

        // =====================================================================
        // System 2: WSO Auto-Pickle / AN/ASQ-91 LABS Toss-Bombing Computer
        // =====================================================================
        private sealed class BombBallisticSpec
        {
            public float DragCoef;
            public float FinArea;
            public float Mass;
            public float MuzzleVelocity;
            public float GravMult;
            public float AirburstHeight;
            public bool IsNuclear;
            public bool IsGlideBomb;
        }

        private static readonly Dictionary<WeaponInfo, BombBallisticSpec> BallisticCache =
            new Dictionary<WeaponInfo, BombBallisticSpec>();

        private bool labsArmed;
        private F4WsoLabsRipple labsRipple = F4WsoLabsRipple.Single;
        private bool labsRippleUserOverrodeNuke;

        // Live solution state
        private bool labsHasValidBomb;
        private bool labsHasTarget;
        private bool labsSafetyBlocked;
        private bool labsTargetPassed;
        private bool labsInLoftMode;
        private bool labsPullUpRecommended;
        private bool labsAlignedInCorridor;
        private bool labsRollBlocked;
        private float labsAzimuthErrDeg;
        private float labsCorridorDeg = 5.5f;
        private float labsTRel = 999f;
        private float labsToF;
        private float labsPitchDeg;
        private float labsTargetDistM;
        private float labsRangeShortfallM;
        private float labsPrevShortfallM;
        private float labsPrevSolveTime = -1f;
        private float labsSmoothedClosureRate;
        private bool labsSawPositiveApproach;
        private float labsCachedMaxLoftRange;
        private float labsNextLoftEnvelopeTime;
        private float labsWsoJitterSec;
        private float labsNextJitterRollTime;
        private string labsWeaponShortName = string.Empty;
        private int labsWeaponAmmo;
        private bool labsWeaponIsNuke;
        private WeaponStation labsLastStation;

        // Countdown audio & ripple execution state
        private int labsLastCountdownSec = 99;
        private bool labsRippleInProgress;
        private int labsRippleDropsLeft;
        private float labsNextRippleDropTime;
        private WeaponStation labsRippleStation;
        private float labsPickleFlashUntil = -10f;
        private bool labsLastDropWasLoft;

        // Procedural cockpit LABS avionic audio clips
        private AudioSource avionicSource;
        private AudioClip clipPip3;
        private AudioClip clipPip2;
        private AudioClip clipPip1;
        private AudioClip clipPickle;
        private AudioClip clipArm;
        private AudioClip clipDisarm;
        private AudioClip clipError;

        // IMGUI cached assets
        private Texture2D uiWhiteTex;
        private GUIStyle stripLeftStyle;
        private GUIStyle stripRightStyle;

        // =====================================================================
        // Lifecycle
        // =====================================================================
        private void Awake()
        {
            aircraft = GetComponent<Aircraft>();
            wsoVoice = GetComponent<F4WsoVoiceController>();
            flightBehaviour = GetComponent<F4PhantomFlightBehaviour>();
            damageCtrl = GetComponent<F4CockpitDamageController>();
        }

        private void Start()
        {
            if (aircraft == null) aircraft = GetComponent<Aircraft>();
            if (wsoVoice == null) wsoVoice = GetComponent<F4WsoVoiceController>();
            if (flightBehaviour == null) flightBehaviour = GetComponent<F4PhantomFlightBehaviour>();
            if (damageCtrl == null) damageCtrl = GetComponent<F4CockpitDamageController>();

            if (aircraft != null)
            {
                ActiveByAircraft[aircraft] = this;
                registeredAircraft = true;
                powerSupply = aircraft.GetPowerSupply();
                aircraft.onRadarWarning += HandleRadarWarning;
                subscribedRadarWarning = true;
            }

            if (Plugin.EnableWsoAutoDefense != null && !Plugin.EnableWsoAutoDefense.Value)
                defenseMode = F4WsoDefenseMode.Off;

            if (Plugin.EnableWsoWeaselJammer != null && !Plugin.EnableWsoWeaselJammer.Value)
                weaselJamMode = F4WsoWeaselJamMode.Off;

            weaselSpawnTime = Time.time;

            InitAvionicAudio();
        }

        private void OnDestroy()
        {
            try
            {
                ReleaseWsoCountermeasureHold();
            }
            catch { }

            if (aircraft != null)
            {
                if (subscribedRadarWarning)
                {
                    aircraft.onRadarWarning -= HandleRadarWarning;
                    subscribedRadarWarning = false;
                }
                if (registeredAircraft && ActiveByAircraft.TryGetValue(aircraft, out var existing) && existing == this)
                {
                    ActiveByAircraft.Remove(aircraft);
                }
            }

            DestroyClip(ref clipPip3);
            DestroyClip(ref clipPip2);
            DestroyClip(ref clipPip1);
            DestroyClip(ref clipPickle);
            DestroyClip(ref clipArm);
            DestroyClip(ref clipDisarm);
            DestroyClip(ref clipError);

            if (uiWhiteTex != null)
            {
                Destroy(uiWhiteTex);
                uiWhiteTex = null;
            }
        }

        private static void DestroyClip(ref AudioClip clip)
        {
            if (clip != null)
            {
                Destroy(clip);
                clip = null;
            }
        }

        // =====================================================================
        // Local player & WSO status helpers
        // =====================================================================
        private bool IsLocalPlayerActive()
        {
            if (aircraft == null || aircraft.disabled) return false;
            if (GameManager.gameState == GameState.Encyclopedia || GameManager.gameState == GameState.Editor) return false;
            if (GameManager.GetLocalAircraft(out Aircraft localAc))
                return localAc == aircraft;
            return CombatHUD.i != null && CombatHUD.i.aircraft == aircraft;
        }

        private bool IsWsoAliveAndOnboard()
        {
            if (wsoVoice != null && !wsoVoice.IsWsoAliveAndOnboard)
                return false;
            if (flightBehaviour != null && flightBehaviour.IsWsoAbsent)
                return false;
            if (aircraft != null && aircraft.pilots != null && aircraft.pilots.Length > 1 && aircraft.pilots[1] != null)
            {
                if (aircraft.pilots[1].dead || aircraft.pilots[1].ejected)
                    return false;
            }
            return true;
        }

        private bool IsWsoKIA()
        {
            if (wsoVoice != null && wsoVoice.IsWsoKIA) return true;
            if (aircraft != null && aircraft.pilots != null && aircraft.pilots.Length > 1 && aircraft.pilots[1] != null)
                return aircraft.pilots[1].dead && !aircraft.pilots[1].ejected;
            return false;
        }

        private WsoMood GetCurrentWsoMood()
        {
            if (wsoVoice != null) return wsoVoice.CurrentMoodPublic;
            return WsoMood.Calm;
        }

        private float GetAvionicsDamage01()
        {
            return damageCtrl != null ? Mathf.Clamp01(damageCtrl.AvionicsDamage01) : 0f;
        }

        // =====================================================================
        // Main Update loop
        // =====================================================================
        private void Update()
        {
            if (!IsLocalPlayerActive())
            {
                if (wsoHoldingCm) ReleaseWsoCountermeasureHold();
                weaselCurrentlyJamming = false;
                weaselJammingFiringThreat = false;
                weaselTarget = null;
                labsArmed = false;
                labsRippleInProgress = false;
                return;
            }

            bool wsoOnboard = IsWsoAliveAndOnboard();
            if (prevWsoOnboard && !wsoOnboard)
            {
                // WSO just bailed out, ejected, or was KIA -> immediately kill all WSO tactical systems!
                HandleWsoWentOffline();
            }
            prevWsoOnboard = wsoOnboard;

            if (!GameplayUI.GameIsPaused)
            {
                HandleHotkeys(wsoOnboard);
            }

            UpdateSmartDefenseOfficer(wsoOnboard);
            UpdateWeaselOffensiveJammer(wsoOnboard);
            UpdateLabsAutoPickle(wsoOnboard);
        }

        private void HandleWsoWentOffline()
        {
            ReleaseWsoCountermeasureHold();
            cmCurrentlyFiringFlare = false;
            cmCurrentlyFiringEcm = false;

            weaselCurrentlyJamming = false;
            weaselJammingFiringThreat = false;
            weaselTarget = null;
            weaselCapRecharging = false;

            bool wasArmed = labsArmed || labsRippleInProgress;
            labsArmed = false;
            labsRippleInProgress = false;
            labsRippleDropsLeft = 0;

            if (wasArmed)
            {
                PlayAvionicClip(clipError, 0.50f);
            }
        }

        // =====================================================================
        // Hotkeys
        // =====================================================================
        private void HandleHotkeys(bool wsoOnboard)
        {
            // 1. WSO Smart Defensive Officer mode cycle (default: Backslash '\')
            if ((Plugin.EnableWsoAutoDefense == null || Plugin.EnableWsoAutoDefense.Value) &&
                Plugin.WsoAutoDefenseKey != null &&
                Plugin.WsoAutoDefenseKey.Value != KeyCode.None &&
                Input.GetKeyDown(Plugin.WsoAutoDefenseKey.Value))
            {
                if (!wsoOnboard)
                {
                    PlayAvionicClip(clipError, 0.45f);
                    NotifyCaption("WSO OFFLINE — AUTO-COUNTERMEASURES UNAVAILABLE", isSystemNotice: true);
                }
                else
                {
                    defenseMode = (F4WsoDefenseMode)(((int)defenseMode + 1) % 4);
                    if (defenseMode == F4WsoDefenseMode.Off)
                    {
                        ReleaseWsoCountermeasureHold();
                        PlayAvionicClip(clipDisarm, 0.40f);
                        NotifyWsoOrCaption("ack", "WSO Defensive Officer: MANUAL — you've got countermeasures.", "wso_cm_mode", 1.5f, forceCaption: true);
                    }
                    else
                    {
                        PlayAvionicClip(clipArm, 0.40f);
                        string modeDesc = defenseMode switch
                        {
                            F4WsoDefenseMode.AutoAll => "AUTO (Flares + ECM) — I've got the defensive suite!",
                            F4WsoDefenseMode.FlaresOnly => "FLARES ONLY — I'll handle IR threats.",
                            F4WsoDefenseMode.EcmOnly => "ECM ONLY — I'll run the jammer.",
                            _ => "MANUAL"
                        };
                        NotifyWsoOrCaption("ack", $"WSO Defensive Officer: {modeDesc}", "wso_cm_mode", 1.5f, forceCaption: true);
                    }
                }
            }

            // 2. WSO F-4G Wild Weasel EWO Offensive Chin Jammer mode cycle (default: Semicolon ';')
            if ((Plugin.EnableWsoWeaselJammer == null || Plugin.EnableWsoWeaselJammer.Value) &&
                Plugin.WsoWeaselJammerKey != null &&
                Plugin.WsoWeaselJammerKey.Value != KeyCode.None &&
                Input.GetKeyDown(Plugin.WsoWeaselJammerKey.Value))
            {
                if (!weaselHasChinJammer || weaselJamStation == null || weaselJamPod == null)
                {
                    RefreshWeaselJammerStation();
                }

                if (!weaselHasChinJammer)
                {
                    PlayAvionicClip(clipError, 0.44f);
                    NotifyCaption("AN/APR-38 WILD WEASEL JAMMER NOT EQUIPPED (SELECT IN CHIN BAY)", isSystemNotice: true);
                }
                else if (!wsoOnboard)
                {
                    PlayAvionicClip(clipError, 0.45f);
                    NotifyCaption("WSO OFFLINE — WILD WEASEL AUTO-JAMMER UNAVAILABLE (MANUAL FIRE ONLY)", isSystemNotice: true);
                }
                else
                {
                    weaselJamMode = (F4WsoWeaselJamMode)(((int)weaselJamMode + 1) % 4);
                    if (weaselJamMode == F4WsoWeaselJamMode.Off)
                    {
                        weaselCurrentlyJamming = false;
                        weaselJammingFiringThreat = false;
                        weaselTarget = null;
                        weaselTargetHoldUntil = 0f;
                        weaselCapRecharging = false;
                        PlayAvionicClip(clipDisarm, 0.40f);
                        NotifyWsoOrCaption("wso_jam_off", "APR-38 Wild Weasel jammer standing down — manual pilot control.", "wso_jam_mode", 1.5f, forceCaption: true);
                    }
                    else
                    {
                        PlayAvionicClip(clipArm, 0.42f);
                        string modeDesc = weaselJamMode switch
                        {
                            F4WsoWeaselJamMode.AutoAll => "AUTO — prioritizing firing radars, locked targets & hostile emitters!",
                            F4WsoWeaselJamMode.SamOnly => "SAM ONLY — prioritizing firing & active surface/naval SAM radars!",
                            F4WsoWeaselJamMode.LockOnly => "LOCK ONLY — jamming your locked targets only.",
                            _ => "OFF"
                        };
                        NotifyWsoOrCaption("wso_jam_online", $"Wild Weasel EWO: {modeDesc}", "wso_jam_mode", 1.5f, forceCaption: true);
                    }
                }
            }

            // 3. WSO Auto-Pickle / LABS Toss-Bombing Computer (default: F5; Shift+F5 cycles ripple)
            if ((Plugin.EnableWsoAutoPickle == null || Plugin.EnableWsoAutoPickle.Value) &&
                Plugin.WsoAutoPickleKey != null &&
                Plugin.WsoAutoPickleKey.Value != KeyCode.None &&
                Input.GetKeyDown(Plugin.WsoAutoPickleKey.Value))
            {
                bool shiftHeld = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
                if (!wsoOnboard)
                {
                    labsArmed = false;
                    PlayAvionicClip(clipError, 0.50f);
                    NotifyCaption("WSO OFFLINE — LABS AUTO-PICKLE UNAVAILABLE (MANUAL DROP ONLY)", isSystemNotice: true);
                    return;
                }

                if (shiftHeld)
                {
                    CycleLabsRipple();
                }
                else
                {
                    ToggleLabsArm();
                }
            }
        }

        private void CycleLabsRipple()
        {
            labsRipple = labsRipple switch
            {
                F4WsoLabsRipple.Single => F4WsoLabsRipple.Pair,
                F4WsoLabsRipple.Pair => F4WsoLabsRipple.Stick4,
                F4WsoLabsRipple.Stick4 => F4WsoLabsRipple.All,
                _ => F4WsoLabsRipple.Single
            };
            labsRippleUserOverrodeNuke = true;
            PlayAvionicClip(clipArm, 0.36f);
            string label = FormatRippleShort(labsRipple);
            NotifyCaption($"AN/ASQ-91 LABS RELEASE QTY: {label}", isSystemNotice: true);
        }

        private void ToggleLabsArm()
        {
            if (labsArmed)
            {
                labsArmed = false;
                labsRippleInProgress = false;
                labsRippleDropsLeft = 0;
                labsLastCountdownSec = 99;
                PlayAvionicClip(clipDisarm, 0.42f);
                NotifyWsoOrCaption("ack", "LABS computer safe — standing down auto-pickle.", "wso_labs_arm", 1.5f, forceCaption: true);
                return;
            }

            // Check if aircraft even carries any bombs
            if (!AircraftCarriesAnyBombs())
            {
                PlayAvionicClip(clipError, 0.45f);
                NotifyCaption("LABS COMPUTER: NO BOMBS LOADED", isSystemNotice: true);
                return;
            }

            labsArmed = true;
            labsSawPositiveApproach = false;
            labsLastCountdownSec = 99;
            labsPrevSolveTime = -1f;
            labsSmoothedClosureRate = 0f;
            PlayAvionicClip(clipArm, 0.48f);

            WeaponStation st = aircraft.weaponManager != null ? aircraft.weaponManager.currentWeaponStation : null;
            bool bombSelected = IsBombStation(st);
            if (!bombSelected)
            {
                NotifyWsoOrCaption("ack", "LABS armed in standby — select bombs and lock a target!", "wso_labs_arm", 2.0f, forceCaption: true);
            }
            else if (st.WeaponInfo.nuclear)
            {
                if (!labsRippleUserOverrodeNuke) labsRipple = F4WsoLabsRipple.Single;
                NotifyWsoOrCaption("ack", "LABS armed for special weapon — line up or pull up to toss, I've got the pickle!", "wso_labs_arm", 2.0f, forceCaption: true);
            }
            else
            {
                NotifyWsoOrCaption("ack", $"LABS auto-pickle armed ({FormatRippleShort(labsRipple)}) — line up on the CCRP line, I've got the pickle!", "wso_labs_arm", 2.0f, forceCaption: true);
            }
        }

        private void NotifyWsoOrCaption(string voiceTag, string caption, string eventKey, float cooldown, bool interrupt = false, bool forceCaption = false)
        {
            if (wsoVoice != null)
            {
                wsoVoice.TriggerTacticalCallout(voiceTag, caption, cooldown, eventKey, interrupt: interrupt, isSystemNotice: false, forceCaption: forceCaption);
            }
        }

        private void NotifyCaption(string caption, bool isSystemNotice = true)
        {
            if (wsoVoice != null)
            {
                wsoVoice.TriggerTacticalCallout(null, caption, 0f, null, interrupt: false, isSystemNotice: isSystemNotice);
            }
        }

        // =====================================================================
        // SYSTEM 1: WSO SMART DEFENSIVE OFFICER (Auto-Flares & Auto-Jammer)
        // =====================================================================
        private void HandleRadarWarning(Aircraft.OnRadarWarning ev)
        {
            if (!ev.detected || ev.emitter == null || ev.emitter.disabled) return;

            if (aircraft != null && ev.emitter.NetworkHQ != aircraft.NetworkHQ)
            {
                PersistentID pid = ev.emitter.persistentID;
                bool isHardLockNow = ev.isTarget && ev.power >= 0.25f;
                if (recentRwrEmitters.TryGetValue(pid, out RwrEmitterRecord rec))
                {
                    rec.Emitter = ev.emitter;
                    rec.LastSeenTime = Time.time;
                    if (isHardLockNow) rec.LastHardLockTime = Time.time;
                    rec.PeakPower = Mathf.Max(rec.PeakPower * 0.85f, ev.power);
                    recentRwrEmitters[pid] = rec;
                }
                else
                {
                    recentRwrEmitters[pid] = new RwrEmitterRecord
                    {
                        Emitter = ev.emitter,
                        LastSeenTime = Time.time,
                        LastHardLockTime = isHardLockNow ? Time.time : -100f,
                        PeakPower = ev.power
                    };
                }
            }
        }

        internal void NotifyPilotManualCmOverride(byte stationIndex)
        {
            // Pilot manually triggered countermeasures -> yield cleanly
            wsoHoldingCm = false;
            wsoActiveStationIdx = byte.MaxValue;
            savedPlayerStationIdx = stationIndex;
            pilotManualOverrideUntil = Time.time + 1.25f;
            cmCurrentlyFiringFlare = false;
            cmCurrentlyFiringEcm = false;
        }

        internal void UpdateSavedPlayerStationIndex(byte stationIndex)
        {
            savedPlayerStationIdx = stationIndex;
        }

        private void RefreshCountermeasureStations()
        {
            EnsureCmReflection();
            flareStationIdx = byte.MaxValue;
            jammerStationIdx = byte.MaxValue;
            flareAmmoCached = 0;
            flareMaxAmmoCached = 0;
            cmStationCountCached = 0;

            if (aircraft == null || aircraft.countermeasureManager == null || s_CmStationsField == null)
                return;

            var stations = s_CmStationsField.GetValue(aircraft.countermeasureManager) as IList;
            if (stations == null) return;

            cmStationCountCached = stations.Count;
            for (int i = 0; i < stations.Count && i < 255; i++)
            {
                object st = stations[i];
                if (st == null) continue;
                var threats = s_StationThreatTypesField?.GetValue(st) as List<string>;
                if (threats == null) continue;

                if (flareStationIdx == byte.MaxValue && threats.Contains("IR"))
                {
                    flareStationIdx = (byte)i;
                    bool readLiveCm = false;
                    if (s_StationCountermeasuresField != null &&
                        s_StationCountermeasuresField.GetValue(st) is IList cmList &&
                        cmList.Count > 0)
                    {
                        int sumAmmo = 0;
                        int sumMax = 0;
                        for (int c = 0; c < cmList.Count; c++)
                        {
                            if (cmList[c] is Countermeasure cm && cm != null && !cm.chargeable)
                            {
                                readLiveCm = true;
                                int liveA = Mathf.Max(0, cm.ammo);
                                int liveM = (cm is FlareEjector fe && fe.GetMaxAmmo() > 0) ? fe.GetMaxAmmo() : liveA;
                                sumAmmo += liveA;
                                sumMax += Mathf.Max(liveM, liveA);
                            }
                        }
                        if (readLiveCm)
                        {
                            flareAmmoCached = sumAmmo;
                            flareMaxAmmoCached = sumMax;
                        }
                    }

                    if (!readLiveCm)
                    {
                        if (s_StationAmmoField != null) flareAmmoCached = Mathf.Max(0, (int)s_StationAmmoField.GetValue(st));
                        if (s_StationMaxAmmoField != null) flareMaxAmmoCached = Mathf.Max((int)s_StationMaxAmmoField.GetValue(st), flareAmmoCached);
                    }
                }
                if (jammerStationIdx == byte.MaxValue && (threats.Contains("ARH") || threats.Contains("SARH")))
                {
                    jammerStationIdx = (byte)i;
                }
            }
        }

        private void EngageWsoCountermeasure(byte stationIdx)
        {
            if (aircraft == null || aircraft.countermeasureManager == null || stationIdx == byte.MaxValue) return;
            if (cmStationCountCached > 0 && stationIdx >= cmStationCountCached) return;

            if (!wsoHoldingCm)
            {
                byte currentIdx = aircraft.countermeasureManager.activeIndex ?? byte.MaxValue;
                if (currentIdx != byte.MaxValue && (cmStationCountCached == 0 || currentIdx < cmStationCountCached))
                    savedPlayerStationIdx = currentIdx;
            }

            bool needCall = !wsoHoldingCm || wsoActiveStationIdx != stationIdx || !aircraft.countermeasureTrigger;
            wsoHoldingCm = true;
            wsoActiveStationIdx = stationIdx;

            if (needCall)
            {
                s_InternalWsoCmCall = true;
                try
                {
                    aircraft.Countermeasures(true, stationIdx);
                }
                finally
                {
                    s_InternalWsoCmCall = false;
                }
            }
        }

        private void ReleaseWsoCountermeasureHold()
        {
            if (!wsoHoldingCm) return;
            wsoHoldingCm = false;
            wsoActiveStationIdx = byte.MaxValue;
            cmCurrentlyFiringFlare = false;
            cmCurrentlyFiringEcm = false;

            if (aircraft == null || aircraft.countermeasureManager == null) return;

            byte restoreIdx = savedPlayerStationIdx;
            if (cmStationCountCached > 0 && restoreIdx >= cmStationCountCached)
                restoreIdx = 0;

            s_InternalWsoCmCall = true;
            try
            {
                aircraft.Countermeasures(false, restoreIdx);
                if (IsLocalPlayerActive())
                {
                    aircraft.countermeasureManager.UpdateHUD();
                }
            }
            finally
            {
                s_InternalWsoCmCall = false;
            }
        }

        private static bool IsAircraftInNotchAngle(GlobalPosition acPos, Vector3 acVel, GlobalPosition threatPos, out float offNotchDeg)
        {
            offNotchDeg = 90f;
            Vector3 toThreat = threatPos - acPos;
            if (toThreat.sqrMagnitude < 1f) return false;

            float speed = acVel.magnitude;
            if (speed < 15f)
            {
                offNotchDeg = 0f;
                return true;
            }

            Vector3 dirToThreat = toThreat.normalized;
            float radialSpeed = Mathf.Abs(Vector3.Dot(dirToThreat, acVel));

            // Exact match to Nuclear Option's ThreatItem / AIPilotCombatModes.EvadeModeRadar notch vector:
            // 0 deg = flying strictly perpendicular (beam/notch) to the missile or guiding radar; 90 deg = hot or cold.
            Vector3 rhs = Vector3.Cross(toThreat, acVel);
            if (rhs.sqrMagnitude > 0.0001f)
            {
                Vector3 notchVec = Vector3.Cross(-dirToThreat, rhs);
                if (Vector3.Dot(notchVec, acVel) < 0f) notchVec = -notchVec;
                offNotchDeg = Vector3.Angle(notchVec, acVel);
            }
            else
            {
                offNotchDeg = 90f;
            }

            // Nuclear Option AI jams at < 20 deg off notch; allow 22 deg for smooth pilot control (or very low Doppler <= 38 m/s)
            return offNotchDeg <= 22f || radialSpeed <= 38f;
        }

        private void UpdateSmartDefenseOfficer(bool wsoOnboard)
        {
            cmCurrentlyFiringFlare = false;
            cmCurrentlyFiringEcm = false;

            if (Plugin.EnableWsoAutoDefense != null && !Plugin.EnableWsoAutoDefense.Value)
            {
                if (wsoHoldingCm) ReleaseWsoCountermeasureHold();
                cmHudStateText = "DISABLED";
                cmHudStateColor = new Color(0.55f, 0.62f, 0.58f, 1f);
                return;
            }

            if (!wsoOnboard)
            {
                if (wsoHoldingCm) ReleaseWsoCountermeasureHold();
                cmHudStateText = IsWsoKIA() ? "OFFLINE (KIA)" : "OFFLINE (SOLO)";
                cmHudStateColor = IsWsoKIA() ? new Color(1.00f, 0.36f, 0.36f, 1f) : new Color(1.00f, 0.70f, 0.32f, 1f);
                return;
            }

            if (defenseMode == F4WsoDefenseMode.Off)
            {
                if (wsoHoldingCm) ReleaseWsoCountermeasureHold();
                cmHudStateText = "MANUAL";
                cmHudStateColor = new Color(0.62f, 0.70f, 0.66f, 1f);
                return;
            }

            if (Time.time >= nextStationScanTime)
            {
                nextStationScanTime = Time.time + 0.35f;
                RefreshCountermeasureStations();
            }
            if (powerSupply == null && aircraft != null)
            {
                powerSupply = aircraft.GetPowerSupply();
            }

            // Ground safety / gear down / pilot manual override
            if (aircraft.gearDeployed || aircraft.radarAlt < 8f)
            {
                if (wsoHoldingCm) ReleaseWsoCountermeasureHold();
                cmHudStateText = "GND SAFE";
                cmHudStateColor = new Color(0.62f, 0.72f, 0.66f, 1f);
                return;
            }

            if (Time.time < pilotManualOverrideUntil)
            {
                cmHudStateText = "PILOT OVRD";
                cmHudStateColor = new Color(0.95f, 0.85f, 0.42f, 1f);
                return;
            }

            WsoMood mood = GetCurrentWsoMood();
            float avionicsDmg = GetAvionicsDamage01();

            // Reaction delay & cadence scaled by WSO emotional/injury state
            float reactionDelay = mood switch
            {
                WsoMood.Calm => 0.16f,
                WsoMood.Tense => 0.25f,
                WsoMood.Panicked => 0.40f,
                WsoMood.Wounded => 0.72f,
                _ => 0.20f
            };
            if (avionicsDmg > 0.60f) reactionDelay += 0.30f;

            // Analyze all known incoming missiles
            bool hasIrThreat = false;
            float bestIrDist = float.MaxValue;
            float bestIrTti = float.MaxValue;

            bool hasRadarThreat = false;
            bool hasRadarInRange = false;
            bool hasRadarInRangeAndNotch = false;
            float bestNotchedDist = float.MaxValue;
            float bestNotchedTti = float.MaxValue;

            if (missileWarning == null && aircraft != null)
            {
                missileWarning = aircraft.GetMissileWarningSystem() ?? aircraft.GetComponent<MissileWarning>();
            }
            MissileWarning mw = missileWarning;
            if (mw != null && mw.knownMissiles != null && mw.knownMissiles.Count > 0)
            {
                GlobalPosition acPos = aircraft.GlobalPosition();
                Vector3 acVel = aircraft.rb != null ? aircraft.rb.linearVelocity : Vector3.zero;

                for (int i = 0; i < mw.knownMissiles.Count; i++)
                {
                    Missile ms = mw.knownMissiles[i];
                    if (ms == null || ms.disabled || ms.targetID != aircraft.persistentID) continue;

                    if (!missileFirstSeen.TryGetValue(ms.persistentID, out float seenAt))
                    {
                        seenAt = Time.time;
                        missileFirstSeen[ms.persistentID] = seenAt;
                    }

                    Vector3 rel = ms.GlobalPosition() - acPos;
                    float dist = rel.magnitude;
                    if (dist < 1f) continue;

                    Vector3 msVel = ms.rb != null ? ms.rb.linearVelocity : Vector3.zero;
                    float closingSpeed = Vector3.Dot(msVel - acVel, -rel / dist);

                    // Ignore defeated/overshot missiles flying away
                    if (closingSpeed < 35f) continue;

                    float tti = dist / Mathf.Max(closingSpeed, 80f);

                    // Human reaction time gate (instant bypass if point-blank < 700m)
                    if (Time.time - seenAt < reactionDelay && dist > 700f) continue;

                    string seeker = string.Empty;
                    try { seeker = ms.GetSeekerType(); } catch { }

                    if (string.Equals(seeker, "IR", StringComparison.OrdinalIgnoreCase))
                    {
                        hasIrThreat = true;
                        if (tti < bestIrTti) bestIrTti = tti;
                        if (dist < bestIrDist) bestIrDist = dist;
                    }
                    else if (string.Equals(seeker, "ARH", StringComparison.OrdinalIgnoreCase) ||
                             string.Equals(seeker, "SARH", StringComparison.OrdinalIgnoreCase))
                    {
                        hasRadarThreat = true;

                        bool isArh = string.Equals(seeker, "ARH", StringComparison.OrdinalIgnoreCase);
                        bool seekerActiveOrClose = !isArh ||
                                                   ms.seekerMode == Missile.SeekerMode.activeLock ||
                                                   ms.seekerMode == Missile.SeekerMode.activeSearch ||
                                                   dist <= 5000f;
                        // Match Nuclear Option's AIPilotCombatModes.EvadeModeRadar (TTI < 8s) & terminal active envelope
                        bool inRange = dist <= 9000f && (tti <= 8.0f || dist <= 5500f) && seekerActiveOrClose;
                        if (inRange)
                        {
                            hasRadarInRange = true;
                            GlobalPosition evasionPos = ms.GlobalPosition();
                            try { evasionPos = ms.GetEvasionPoint(); } catch { }

                            if (IsAircraftInNotchAngle(acPos, acVel, evasionPos, out _))
                            {
                                hasRadarInRangeAndNotch = true;
                                if (tti < bestNotchedTti) bestNotchedTti = tti;
                                if (dist < bestNotchedDist) bestNotchedDist = dist;
                            }
                        }
                    }
                }
            }

            // Periodically prune stale missile IDs
            if (Time.time >= nextPruneMissilesTime && missileFirstSeen.Count > 0)
            {
                nextPruneMissilesTime = Time.time + 2.0f;
                staleMissileIds.Clear();
                foreach (var kv in missileFirstSeen)
                {
                    if (Time.time - kv.Value > 45f)
                        staleMissileIds.Add(kv.Key);
                }
                for (int i = 0; i < staleMissileIds.Count; i++)
                    missileFirstSeen.Remove(staleMissileIds[i]);
            }

            // 1. IR Flare Burst Scheduling
            bool allowFlares = (defenseMode == F4WsoDefenseMode.AutoAll || defenseMode == F4WsoDefenseMode.FlaresOnly) &&
                               flareStationIdx != byte.MaxValue;

            if (allowFlares && hasIrThreat && flareAmmoCached > 0)
            {
                bool lowFlares = flareMaxAmmoCached > 0 && flareAmmoCached <= Mathf.Max(4, Mathf.RoundToInt(flareMaxAmmoCached * 0.20f));
                float maxIrDist = (lowFlares && (mood == WsoMood.Calm || mood == WsoMood.Tense)) ? 1650f : 2650f;
                float maxIrTti = (lowFlares && (mood == WsoMood.Calm || mood == WsoMood.Tense)) ? 3.0f : 4.6f;

                if ((bestIrDist <= maxIrDist || bestIrTti <= maxIrTti) && Time.time >= nextFlareBurstAllowedTime)
                {
                    bool closeDanger = bestIrDist < 1200f || bestIrTti < 2.2f;
                    float burstDur = mood switch
                    {
                        WsoMood.Calm => closeDanger ? 0.24f : 0.19f,
                        WsoMood.Tense => closeDanger ? 0.28f : 0.24f,
                        WsoMood.Panicked => 0.42f, // adrenaline extra flares
                        WsoMood.Wounded => 0.18f,
                        _ => 0.22f
                    };
                    float burstGap = mood switch
                    {
                        WsoMood.Calm => closeDanger ? 0.56f : 1.08f,
                        WsoMood.Tense => closeDanger ? 0.48f : 0.86f,
                        WsoMood.Panicked => closeDanger ? 0.38f : 0.64f,
                        WsoMood.Wounded => closeDanger ? 1.10f : 1.60f,
                        _ => 0.90f
                    };

                    flareBurstEndTime = Time.time + burstDur;
                    nextFlareBurstAllowedTime = flareBurstEndTime + burstGap;
                    nextStationScanTime = Time.time + 0.15f; // update ammo soon

                    string cap = mood == WsoMood.Panicked
                        ? "Flares! Dumping flares — IR right on us!"
                        : "Popping flares — IR missile closing!";
                    NotifyWsoOrCaption("evade_flare", cap, "wso_auto_flare", 4.5f, interrupt: closeDanger);
                }
            }

            // 2. Radar Jammer Capacitor Pulse Scheduling
            // Strictly requires an incoming radar missile to be BOTH in effective ECM range AND within the notch angle
            // (matches Nuclear Option's Doppler radar formula and AIPilotCombatModes.EvadeModeRadar).
            bool allowEcm = (defenseMode == F4WsoDefenseMode.AutoAll || defenseMode == F4WsoDefenseMode.EcmOnly) &&
                            jammerStationIdx != byte.MaxValue;
            float charge01 = powerSupply != null ? Mathf.Clamp01(powerSupply.GetCharge()) : 1f;
            bool wantEcm = false;

            if (allowEcm)
            {
                if (hasRadarInRangeAndNotch)
                {
                    bool terminal = bestNotchedTti < 3.6f || bestNotchedDist < 2400f;
                    float floorCharge = terminal ? 0.07f : (mood == WsoMood.Panicked ? 0.09f : 0.17f);
                    float resumeCharge = terminal ? 0.20f : (mood == WsoMood.Panicked ? 0.22f : 0.35f);

                    if (ecmRecharging)
                    {
                        if (charge01 >= resumeCharge) ecmRecharging = false;
                    }
                    else if (charge01 <= floorCharge)
                    {
                        ecmRecharging = true;
                    }

                    if (!ecmRecharging)
                    {
                        wantEcm = true;
                        string cap = terminal
                            ? "In the notch — burning jammer on terminal missile!"
                            : "In the notch — pulsing ECM on radar threat!";
                        NotifyWsoOrCaption("evade_chaff", cap, "wso_auto_ecm", 5.5f, interrupt: terminal);
                    }
                }
                else
                {
                    ecmRecharging = false;
                }
            }
            else
            {
                ecmRecharging = false;
            }

            // 3. Arbitration: Short 0.2s Flare bursts interrupt ECM cleanly so WSO juggles BOTH!
            bool flareActiveNow = allowFlares && Time.time < flareBurstEndTime && flareAmmoCached > 0;
            bool ecmActiveNow = allowEcm && wantEcm;

            if (flareActiveNow)
            {
                cmCurrentlyFiringFlare = true;
                EngageWsoCountermeasure(flareStationIdx);
                cmHudStateText = $"FLARES ({flareAmmoCached})";
                cmHudStateColor = new Color(1.00f, 0.68f, 0.24f, 1f);
            }
            else if (ecmActiveNow)
            {
                cmCurrentlyFiringEcm = true;
                EngageWsoCountermeasure(jammerStationIdx);
                cmHudStateText = $"ECM HOT {Mathf.RoundToInt(charge01 * 100f)}%";
                cmHudStateColor = new Color(0.42f, 0.86f, 1.00f, 1f);
            }
            else
            {
                if (wsoHoldingCm) ReleaseWsoCountermeasureHold();

                if (allowEcm && hasRadarInRangeAndNotch && ecmRecharging)
                {
                    cmHudStateText = $"ECM CHG {Mathf.RoundToInt(charge01 * 100f)}%";
                    cmHudStateColor = new Color(1.00f, 0.85f, 0.36f, 1f);
                }
                else if (allowFlares && hasIrThreat && flareAmmoCached <= 0)
                {
                    cmHudStateText = "FLARES OUT!";
                    cmHudStateColor = new Color(1.00f, 0.36f, 0.36f, 1f);
                    if (flareMaxAmmoCached > 0 && (bestIrDist <= 2800f || bestIrTti <= 4.6f))
                    {
                        NotifyWsoOrCaption("warn_cm_empty", "Countermeasures dry! Kinematically defeat it!", "warn_cm_empty", 20f);
                    }
                }
                else if (allowEcm && hasRadarInRange && !hasRadarInRangeAndNotch)
                {
                    cmHudStateText = "NOTCH!";
                    cmHudStateColor = new Color(1.00f, 0.85f, 0.36f, 1f);
                }
                else if (allowEcm && hasRadarThreat && !hasRadarInRange)
                {
                    cmHudStateText = "MSL FAR";
                    cmHudStateColor = new Color(0.68f, 0.84f, 0.96f, 1f);
                }
                else
                {
                    string ammoPart = (allowFlares && flareStationIdx != byte.MaxValue) ? $"F:{flareAmmoCached}" : string.Empty;
                    string ecmPart = (allowEcm && jammerStationIdx != byte.MaxValue) ? $"E:{Mathf.RoundToInt(charge01 * 100f)}%" : string.Empty;
                    if (!string.IsNullOrEmpty(ammoPart) && !string.IsNullOrEmpty(ecmPart))
                        cmHudStateText = $"{ammoPart} {ecmPart}";
                    else if (!string.IsNullOrEmpty(ammoPart))
                        cmHudStateText = ammoPart;
                    else if (!string.IsNullOrEmpty(ecmPart))
                        cmHudStateText = ecmPart;
                    else
                        cmHudStateText = "RDY";
                    cmHudStateColor = new Color(0.55f, 0.94f, 0.68f, 1f);
                }
            }
        }

        // =====================================================================
        // SYSTEM 3: WSO F-4G WILD WEASEL EWO (AN/APR-38 CHIN OFFENSIVE JAMMER)
        // =====================================================================
        private void RefreshWeaselJammerStation()
        {
            EnsureCmReflection();
            weaselJamStation = null;
            weaselJamPod = null;
            weaselHasChinJammer = false;

            if (aircraft == null || aircraft.weaponStations == null) return;

            WeaponStation fallbackStation = null;
            JammingPod fallbackPod = null;

            for (int i = 0; i < aircraft.weaponStations.Count; i++)
            {
                WeaponStation st = aircraft.weaponStations[i];
                if (st == null || st.WeaponInfo == null || !st.WeaponInfo.jammer || st.Weapons == null)
                    continue;

                for (int j = 0; j < st.Weapons.Count; j++)
                {
                    if (st.Weapons[j] is JammingPod pod && pod != null)
                    {
                        bool isF4GChin = st.Number == 0 ||
                                         (st.WeaponInfo.weaponName != null &&
                                          st.WeaponInfo.weaponName.IndexOf("APR-38", StringComparison.OrdinalIgnoreCase) >= 0);
                        if (isF4GChin)
                        {
                            weaselJamStation = st;
                            weaselJamPod = pod;
                            weaselHasChinJammer = true;
                            return;
                        }
                        if (fallbackStation == null)
                        {
                            fallbackStation = st;
                            fallbackPod = pod;
                        }
                    }
                }
            }

            if (fallbackStation != null && fallbackPod != null)
            {
                weaselJamStation = fallbackStation;
                weaselJamPod = fallbackPod;
                weaselHasChinJammer = true;
            }
        }

        private static bool IsTargetRadarBlinded(Unit target)
        {
            if (target == null || target.disabled) return false;
            Radar targetRadar = target.radar as Radar;
            if (targetRadar == null) return false;
            if (targetRadar.IsJammed()) return true;
            if (s_RadarJamAccumField != null)
            {
                try
                {
                    return (float)s_RadarJamAccumField.GetValue(targetRadar) >= 0.90f;
                }
                catch { }
            }
            return false;
        }

        private static string FormatWeaselTargetShort(Unit target)
        {
            if (target == null) return "TGT";
            string raw = null;
            if (target.definition != null)
            {
                if (!string.IsNullOrEmpty(target.definition.code)) raw = target.definition.code;
                else if (!string.IsNullOrEmpty(target.definition.unitName)) raw = target.definition.unitName;
            }
            if (string.IsNullOrEmpty(raw)) raw = target.unitName;
            if (string.IsNullOrEmpty(raw)) return "RADAR";

            raw = raw.Trim().ToUpperInvariant();
            if (raw.Length > 9) raw = raw.Substring(0, 9).TrimEnd();
            return raw;
        }

        private enum WeaselRejectReason
        {
            None = 0,
            Invalid = 1,
            OutOfRange = 2,
            NoLos = 3,
            NotTracked = 4,
            OutOfCone = 5
        }

        private void GetWeaselPodLimits(out float minRange, out float maxRange, out float maxAlignDeg, out AnimationCurve falloff, out Transform dirTr)
        {
            minRange = 120f;
            maxRange = 20000f;
            maxAlignDeg = 180f;
            falloff = null;
            dirTr = null;

            if (weaselJamStation != null && weaselJamStation.WeaponInfo != null)
            {
                var req = weaselJamStation.WeaponInfo.targetRequirements;
                if (req.minRange > minRange) minRange = req.minRange;
                if (req.maxRange > 200f) maxRange = req.maxRange;
                if (req.minAlignment > 0.5f && req.minAlignment < 179.5f) maxAlignDeg = req.minAlignment;
            }

            if (weaselJamPod != null)
            {
                try
                {
                    if (s_JammingPodRangeFalloffField != null)
                        falloff = s_JammingPodRangeFalloffField.GetValue(weaselJamPod) as AnimationCurve;
                    if (s_JammingPodDirectionField != null)
                        dirTr = s_JammingPodDirectionField.GetValue(weaselJamPod) as Transform;
                }
                catch { }

                if (falloff != null && falloff.length > 0)
                {
                    float curveEnd = falloff.keys[falloff.length - 1].time;
                    if (curveEnd > 500f && curveEnd < maxRange)
                        maxRange = curveEnd;
                }
            }
        }

        private bool IsHostileRadarCandidate(
            Unit u,
            GlobalPosition acPos,
            float minRange,
            float maxRange,
            float maxAlignDeg,
            AnimationCurve falloff,
            Transform podDirTr,
            bool samOnly,
            out bool isSurfaceAirDef,
            out float dist,
            out WeaselRejectReason rejectReason)
        {
            isSurfaceAirDef = false;
            dist = float.MaxValue;
            rejectReason = WeaselRejectReason.Invalid;

            if (u == null || u.disabled || u == aircraft || u is Missile) return false;
            if (aircraft.NetworkHQ != null && u.NetworkHQ == aircraft.NetworkHQ) return false;

            bool hasRadar = u.HasRadarEmission() || (u.radar is Radar);
            if (!hasRadar) return false;

            bool isAir = u is Aircraft;
            float antiAir = u.definition != null ? u.definition.roleIdentity.antiAir : 0f;
            isSurfaceAirDef = !isAir && (hasRadar || antiAir >= 0.25f);
            if (samOnly && !isSurfaceAirDef) return false;

            // Exact match to JammingPod.FixedUpdate(): pod will not jam untracked units
            if (aircraft.NetworkHQ == null ||
                !aircraft.NetworkHQ.IsTargetBeingTracked(u) ||
                !aircraft.NetworkHQ.TryGetKnownPosition(u, out GlobalPosition knownPos))
            {
                rejectReason = WeaselRejectReason.NotTracked;
                return false;
            }

            // Strictly enforce pod's real min/max range AND rangeFalloff effective strength using HQ's known position
            Vector3 toUnit = knownPos - acPos;
            dist = toUnit.magnitude;
            if (dist < minRange || dist > maxRange)
            {
                rejectReason = WeaselRejectReason.OutOfRange;
                return false;
            }
            if (falloff != null && falloff.Evaluate(dist) < 0.06f)
            {
                rejectReason = WeaselRejectReason.OutOfRange;
                return false;
            }

            // Optional WeaponInfo alignment cone if configured on the pod
            if (maxAlignDeg < 179.5f && dist > 1f)
            {
                float offNose = Vector3.Angle(aircraft.transform.forward, toUnit / dist);
                if (offNose > maxAlignDeg)
                {
                    rejectReason = WeaselRejectReason.OutOfCone;
                    return false;
                }
            }

            // Exact match to JammingPod.FixedUpdate(): terrain/building Linecast blocks the beam
            // Use HQ known position plus static antenna height offset above the unit origin
            Vector3 jamOrigin = podDirTr != null ? podDirTr.position : aircraft.transform.position;
            Transform scanTr = u.radar != null ? u.radar.GetScanPoint() : null;
            Vector3 antennaOffset = scanTr != null ? (scanTr.position - u.transform.position) : Vector3.zero;
            Vector3 tgtScanPos = knownPos.ToLocalPosition() + antennaOffset;
            if (Physics.Linecast(jamOrigin, tgtScanPos, PhysicsLayers.StaticsMask))
            {
                rejectReason = WeaselRejectReason.NoLos;
                return false;
            }

            rejectReason = WeaselRejectReason.None;
            return true;
        }

        private void RecordFiringRadarThreat(Unit radarUnit, float tti, bool isSarh, bool isGuidingRadar)
        {
            if (radarUnit == null || radarUnit.disabled || radarUnit == aircraft) return;
            if (aircraft != null && aircraft.NetworkHQ != null && radarUnit.NetworkHQ == aircraft.NetworkHQ) return;
            if (!(radarUnit.HasRadarEmission() || radarUnit.radar is Radar)) return;

            PersistentID pid = radarUnit.persistentID;
            if (activeFiringRadars.TryGetValue(pid, out FiringRadarThreat existing))
            {
                existing.RadarUnit = radarUnit;
                if (tti < existing.ShortestTti) existing.ShortestTti = tti;
                existing.IsSarh = existing.IsSarh || isSarh;
                existing.IsGuidingRadar = existing.IsGuidingRadar || isGuidingRadar;
                activeFiringRadars[pid] = existing;
            }
            else
            {
                activeFiringRadars[pid] = new FiringRadarThreat
                {
                    RadarUnit = radarUnit,
                    ShortestTti = tti,
                    IsSarh = isSarh,
                    IsGuidingRadar = isGuidingRadar
                };
            }
        }

        private void CollectFiringMissileRadars(GlobalPosition acPos)
        {
            activeFiringRadars.Clear();
            if (aircraft == null) return;

            if (missileWarning == null)
            {
                missileWarning = aircraft.GetMissileWarningSystem() ?? aircraft.GetComponent<MissileWarning>();
            }
            MissileWarning mw = missileWarning;
            if (mw == null || mw.knownMissiles == null || mw.knownMissiles.Count == 0) return;

            Vector3 acVel = aircraft.rb != null ? aircraft.rb.linearVelocity : Vector3.zero;
            float now = Time.time;

            for (int i = 0; i < mw.knownMissiles.Count; i++)
            {
                Missile ms = mw.knownMissiles[i];
                if (ms == null || ms.disabled || ms.targetID != aircraft.persistentID) continue;

                try
                {
                    if (ms.MissedTarget()) continue;
                }
                catch { }

                Vector3 rel = ms.GlobalPosition() - acPos;
                float dist = rel.magnitude;
                if (dist < 1f) continue;

                Vector3 msVel = ms.rb != null ? ms.rb.linearVelocity : Vector3.zero;
                float closingSpeed = Vector3.Dot(msVel - acVel, -rel / dist);
                if (closingSpeed < 35f) continue;

                string seeker = string.Empty;
                try { seeker = ms.GetSeekerType(); } catch { }

                bool isSarh = string.Equals(seeker, "SARH", StringComparison.OrdinalIgnoreCase);
                bool isArh = string.Equals(seeker, "ARH", StringComparison.OrdinalIgnoreCase);
                if (!isSarh && !isArh) continue;

                float tti = dist / Mathf.Max(closingSpeed, 80f);
                bool matchedRadar = false;

                // 1. Primary: exact illuminating/guiding radar assigned to the missile (e.g., Stratolance radar truck)
                Unit guidingUnit = ms.radar != null ? ms.radar.GetAttachedUnit() : null;
                if (guidingUnit != null && !guidingUnit.disabled && (guidingUnit.HasRadarEmission() || guidingUnit.radar is Radar))
                {
                    RecordFiringRadarThreat(guidingUnit, tti, isSarh, isGuidingRadar: true);
                    matchedRadar = true;
                }

                // 2. Secondary: launching unit if it carries a radar (integrated SAM like Boltstrike, warships, fighters)
                Unit ownerUnit = ms.owner;
                if (ownerUnit == null && ms.ownerID.IsValid)
                {
                    UnitRegistry.TryGetUnit(ms.ownerID, out ownerUnit);
                }
                if (ownerUnit != null && !ownerUnit.disabled && (ownerUnit.HasRadarEmission() || ownerUnit.radar is Radar))
                {
                    RecordFiringRadarThreat(ownerUnit, tti, isSarh, isGuidingRadar: isSarh && !matchedRadar);
                    matchedRadar = true;
                }

                // 3. Fallback for split-vehicle SAM batteries (e.g., Stratolance launcher before RpcAssignRadar arrives):
                // match the closest active hard-locking RWR emitter near the launcher/evasion origin using our own RWR + HQ track
                if (!matchedRadar && recentRwrEmitters.Count > 0 && aircraft.NetworkHQ != null)
                {
                    bool hasOrigin = false;
                    GlobalPosition originPos = default;
                    if (isSarh)
                    {
                        try
                        {
                            originPos = ms.GetEvasionPoint();
                            hasOrigin = true;
                        }
                        catch { }
                    }
                    if (!hasOrigin && ownerUnit != null && aircraft.NetworkHQ.TryGetKnownPosition(ownerUnit, out GlobalPosition ownerKnown))
                    {
                        originPos = ownerKnown;
                        hasOrigin = true;
                    }

                    if (hasOrigin)
                    {
                        Unit closestRwr = null;
                        float closestSq = 2500f * 2500f;
                        foreach (var kv in recentRwrEmitters)
                        {
                            RwrEmitterRecord rec = kv.Value;
                            if (now - rec.LastHardLockTime > 3.0f) continue;
                            Unit emitter = rec.Emitter;
                            if (emitter == null || emitter.disabled) continue;
                            if (!aircraft.NetworkHQ.TryGetKnownPosition(emitter, out GlobalPosition emitterKnown)) continue;

                            float sq = (emitterKnown - originPos).sqrMagnitude;
                            if (sq < closestSq)
                            {
                                closestSq = sq;
                                closestRwr = emitter;
                            }
                        }

                        if (closestRwr != null)
                        {
                            RecordFiringRadarThreat(closestRwr, tti, isSarh, isGuidingRadar: isSarh);
                        }
                    }
                }
            }
        }

        private Unit SelectWeaselJamTarget(
            float minRange,
            float maxRange,
            float maxAlignDeg,
            AnimationCurve falloff,
            Transform podDirTr,
            out bool fromPilotLock,
            out bool fromFiringThreat,
            out bool firingThreatIsSarh,
            out WeaselRejectReason lockedRejectReason)
        {
            fromPilotLock = false;
            fromFiringThreat = false;
            firingThreatIsSarh = false;
            lockedRejectReason = WeaselRejectReason.None;
            if (aircraft == null) return null;

            bool samOnly = weaselJamMode == F4WsoWeaselJamMode.SamOnly;
            bool lockOnly = weaselJamMode == F4WsoWeaselJamMode.LockOnly;
            GlobalPosition acPos = aircraft.GlobalPosition();

            weaselSeenCandidateIds.Clear();
            CollectFiringMissileRadars(acPos);

            Unit bestUnit = null;
            float bestScore = float.MinValue;
            bool bestFromLock = false;
            bool bestFromFiring = false;
            bool bestFiringSarh = false;

            List<Unit> locked = aircraft.weaponManager != null ? aircraft.weaponManager.GetTargetList() : null;

            // 0. HIGHEST PRIORITY (in AUTO & SAM modes): Enemy radars actively firing/guiding a missile at our Phantom!
            // Immediately preempts both hold timers AND non-firing pilot-locked targets so the pilot never has to
            // untarget their ground/strike targets to have Bear defend against a launching SAM or fighter.
            if (!lockOnly && activeFiringRadars.Count > 0)
            {
                foreach (var kv in activeFiringRadars)
                {
                    FiringRadarThreat threat = kv.Value;
                    Unit u = threat.RadarUnit;
                    if (u == null || weaselSeenCandidateIds.Contains(u.persistentID)) continue;

                    if (!IsHostileRadarCandidate(u, acPos, minRange, maxRange, maxAlignDeg, falloff, podDirTr, samOnly, out bool isSurfSam, out float dist, out WeaselRejectReason rr))
                    {
                        if (lockedRejectReason == WeaselRejectReason.None &&
                            (rr == WeaselRejectReason.OutOfRange || rr == WeaselRejectReason.NoLos || rr == WeaselRejectReason.OutOfCone))
                        {
                            lockedRejectReason = rr;
                        }
                        continue;
                    }

                    weaselSeenCandidateIds.Add(u.persistentID);
                    bool blinded = IsTargetRadarBlinded(u);
                    bool pilotAlsoLocked = locked != null && locked.Contains(u);

                    // Unblinded firing radars outrank already-blinded ones so Bear juggles multiple firing SAMs,
                    // while staying on a single firing radar until its inbound missile is defeated.
                    float score = 9000f;
                    if (!blinded) score += 1600f;
                    if (threat.IsSarh) score += 900f;
                    if (threat.IsGuidingRadar) score += 350f;
                    if (isSurfSam) score += 300f;
                    if (pilotAlsoLocked) score += 250f;
                    if (u == weaselTarget && !blinded) score += 280f;
                    score -= Mathf.Clamp(threat.ShortestTti, 0f, 40f) * 35f;
                    score -= dist * 0.015f;

                    if (score > bestScore)
                    {
                        bestScore = score;
                        bestUnit = u;
                        bestFromLock = pilotAlsoLocked;
                        bestFromFiring = true;
                        bestFiringSarh = threat.IsSarh;
                    }
                }

                if (bestUnit != null)
                {
                    fromPilotLock = bestFromLock;
                    fromFiringThreat = true;
                    firingThreatIsSarh = bestFiringSarh;
                    return bestUnit;
                }
            }

            // 1. Pilot's locked targets (supports the pilot's designated radar threat when no active missile shooter preempts;
            // in LOCK ONLY mode, still prioritizes whichever locked radar is actively shooting a missile at us)
            if (locked != null)
            {
                for (int i = 0; i < locked.Count; i++)
                {
                    Unit u = locked[i];
                    if (u == null || weaselSeenCandidateIds.Contains(u.persistentID)) continue;
                    if (!IsHostileRadarCandidate(u, acPos, minRange, maxRange, maxAlignDeg, falloff, podDirTr, samOnly, out bool isSurfSam, out float dist, out WeaselRejectReason rr))
                    {
                        if (lockedRejectReason == WeaselRejectReason.None && (rr == WeaselRejectReason.OutOfRange || rr == WeaselRejectReason.NoLos || rr == WeaselRejectReason.OutOfCone))
                            lockedRejectReason = rr;
                        continue;
                    }

                    weaselSeenCandidateIds.Add(u.persistentID);
                    bool isFiringLocked = activeFiringRadars.TryGetValue(u.persistentID, out FiringRadarThreat lockedThreat);
                    bool blinded = IsTargetRadarBlinded(u);

                    float score = 5000f + (isSurfSam ? 400f : 0f) - dist * 0.025f;
                    if (isFiringLocked)
                    {
                        score += 4000f + (lockedThreat.IsSarh ? 900f : 0f) + (!blinded ? 1200f : 0f) - Mathf.Clamp(lockedThreat.ShortestTti, 0f, 40f) * 35f;
                    }
                    if (u == weaselTarget && (!isFiringLocked || !blinded)) score += 650f;
                    if (score > bestScore)
                    {
                        bestScore = score;
                        bestUnit = u;
                        bestFromLock = true;
                        bestFromFiring = isFiringLocked;
                        bestFiringSarh = isFiringLocked && lockedThreat.IsSarh;
                    }
                }
            }

            if (lockOnly || bestFromLock)
            {
                fromPilotLock = bestFromLock;
                fromFiringThreat = bestFromFiring;
                firingThreatIsSarh = bestFiringSarh;
                return bestUnit;
            }

            float now = Time.time;
            bool holdCurrent = weaselTarget != null &&
                               now < weaselTargetHoldUntil &&
                               IsHostileRadarCandidate(weaselTarget, acPos, minRange, maxRange, maxAlignDeg, falloff, podDirTr, samOnly, out _, out _, out _);

            // 2. Active RWR emitters painting or hard-locking our Phantom
            bool currentIsHardLocking = false;
            if (weaselTarget != null && recentRwrEmitters.TryGetValue(weaselTarget.persistentID, out RwrEmitterRecord curRec))
            {
                currentIsHardLocking = (now - curRec.LastHardLockTime) <= 2.6f;
            }

            foreach (var kv in recentRwrEmitters)
            {
                RwrEmitterRecord rec = kv.Value;
                if (now - rec.LastSeenTime > 6.0f) continue;
                Unit u = rec.Emitter;
                if (u == null || weaselSeenCandidateIds.Contains(u.persistentID)) continue;
                if (!IsHostileRadarCandidate(u, acPos, minRange, maxRange, maxAlignDeg, falloff, podDirTr, samOnly, out bool isSurfSam, out float dist, out _))
                    continue;

                weaselSeenCandidateIds.Add(u.persistentID);
                bool activeHardLock = (now - rec.LastHardLockTime) <= 2.6f;
                // While holding a committed target, only allow an unblinded active SAM hard-lock to preempt early
                if (holdCurrent && u != weaselTarget && !(activeHardLock && isSurfSam && !currentIsHardLocking && !IsTargetRadarBlinded(u)))
                    continue;

                float score = activeHardLock
                    ? (isSurfSam ? 3800f : 3200f)
                    : (isSurfSam ? 2200f : 1600f);
                score += Mathf.Clamp01(rec.PeakPower) * 300f - dist * 0.03f;
                if (u == weaselTarget) score += 750f;
                else if (IsTargetRadarBlinded(u)) score -= 420f;

                if (score > bestScore)
                {
                    bestScore = score;
                    bestUnit = u;
                    bestFromLock = false;
                }
            }

            if (holdCurrent && bestUnit == null)
            {
                fromPilotLock = false;
                return weaselTarget;
            }

            // 3. Tracked enemy radar units in FactionHQ trackingDatabase
            if (!holdCurrent && aircraft.NetworkHQ != null && aircraft.NetworkHQ.trackingDatabase != null)
            {
                foreach (TrackingInfo ti in aircraft.NetworkHQ.trackingDatabase.Values)
                {
                    if (ti == null || !ti.TryGetUnit(out Unit u) || u == null) continue;
                    if (weaselSeenCandidateIds.Contains(u.persistentID)) continue;
                    if (!IsHostileRadarCandidate(u, acPos, minRange, maxRange, maxAlignDeg, falloff, podDirTr, samOnly, out bool isSurfSam, out float dist, out _))
                        continue;

                    weaselSeenCandidateIds.Add(u.persistentID);
                    float antiAir = u.definition != null ? u.definition.roleIdentity.antiAir : 0f;
                    float score = isSurfSam ? (1200f + antiAir * 400f) : 650f;
                    score -= dist * 0.03f;
                    if (u == weaselTarget) score += 750f;
                    else if (IsTargetRadarBlinded(u)) score -= 350f;

                    if (score > bestScore)
                    {
                        bestScore = score;
                        bestUnit = u;
                        bestFromLock = false;
                    }
                }
            }

            fromPilotLock = bestFromLock;
            return bestUnit;
        }

        private void UpdateWeaselOffensiveJammer(bool wsoOnboard)
        {
            weaselCurrentlyJamming = false;
            weaselJammingFiringThreat = false;

            if (Time.time >= nextWeaselStationScanTime || (weaselHasChinJammer && (weaselJamStation == null || weaselJamPod == null)))
            {
                nextWeaselStationScanTime = Time.time + 0.55f;
                RefreshWeaselJammerStation();
            }

            // Prune stale RWR emitters periodically
            if (Time.time >= nextPruneRwrTime && recentRwrEmitters.Count > 0)
            {
                nextPruneRwrTime = Time.time + 2.0f;
                staleRwrEmitters.Clear();
                float cutoff = Time.time - 8.0f;
                foreach (var kv in recentRwrEmitters)
                {
                    if (kv.Value.Emitter == null || kv.Value.Emitter.disabled || kv.Value.LastSeenTime < cutoff)
                        staleRwrEmitters.Add(kv.Key);
                }
                for (int i = 0; i < staleRwrEmitters.Count; i++)
                    recentRwrEmitters.Remove(staleRwrEmitters[i]);
            }

            if (Plugin.EnableWsoWeaselJammer != null && !Plugin.EnableWsoWeaselJammer.Value)
            {
                weaselTarget = null;
                return;
            }

            if (!weaselHasChinJammer || weaselJamStation == null || weaselJamPod == null)
            {
                weaselTarget = null;
                weaselHudStateText = "NONE";
                weaselHudStateColor = new Color(0.60f, 0.66f, 0.63f, 1f);
                return;
            }

            if (!wsoOnboard)
            {
                weaselTarget = null;
                weaselHudStateText = "MANUAL ONLY";
                weaselHudStateColor = IsWsoKIA()
                    ? new Color(1.00f, 0.36f, 0.36f, 1f)
                    : new Color(1.00f, 0.72f, 0.34f, 1f);
                return;
            }

            if (weaselJamMode == F4WsoWeaselJamMode.Off)
            {
                weaselTarget = null;
                weaselHudStateText = "MANUAL";
                weaselHudStateColor = new Color(0.62f, 0.70f, 0.66f, 1f);
                return;
            }

            if (powerSupply == null && aircraft != null)
            {
                powerSupply = aircraft.GetPowerSupply();
            }

            // Yield immediately when pilot manually fires Station 0
            if (Time.time < weaselPilotOverrideUntil)
            {
                weaselHudStateText = "PILOT OVRD";
                weaselHudStateColor = new Color(0.95f, 0.85f, 0.42f, 1f);
                return;
            }

            // Post-spawn warm-up grace window while PowerSupply finishes initializing on airspawn/carrier/runway
            if (Time.time - weaselSpawnTime < 4.0f)
            {
                weaselTarget = null;
                weaselHudStateText = "STBY";
                weaselHudStateColor = new Color(0.55f, 0.94f, 0.68f, 1f);
                return;
            }

            // Ground / carrier deck safety while gear is down at low speed or on the ground
            float speedMs = aircraft.rb != null ? aircraft.rb.linearVelocity.magnitude : 0f;
            if (aircraft.gearDeployed && (aircraft.radarAlt < 8f || speedMs < 35f))
            {
                weaselTarget = null;
                weaselHudStateText = "GND SAFE";
                weaselHudStateColor = new Color(0.62f, 0.72f, 0.66f, 1f);
                return;
            }

            // Yield capacitor priority while System 1 is actively burning defensive ECM on an inbound radar missile
            if (cmCurrentlyFiringEcm)
            {
                weaselHudStateText = "DEF ECM";
                weaselHudStateColor = new Color(0.42f, 0.86f, 1.00f, 1f);
                return;
            }

            float avionicsDmg = GetAvionicsDamage01();
            if (avionicsDmg >= 0.85f)
            {
                weaselTarget = null;
                weaselHudStateText = "AVIONICS DMG";
                weaselHudStateColor = new Color(1.00f, 0.40f, 0.36f, 1f);
                return;
            }

            GetWeaselPodLimits(out float minRange, out float maxRange, out float maxAlignDeg, out AnimationCurve falloff, out Transform podDirTr);

            Unit candidate = SelectWeaselJamTarget(
                minRange,
                maxRange,
                maxAlignDeg,
                falloff,
                podDirTr,
                out bool fromPilotLock,
                out bool fromFiringThreat,
                out bool firingThreatIsSarh,
                out WeaselRejectReason lockedReject);
            float charge01 = powerSupply != null ? Mathf.Clamp01(powerSupply.GetCharge()) : 1f;

            if (candidate == null)
            {
                weaselTarget = null;
                weaselLastFiringThreatId = default;
                if (weaselCapRecharging && charge01 >= 0.50f)
                {
                    weaselCapRecharging = false;
                }
                if (lockedReject == WeaselRejectReason.OutOfRange)
                {
                    weaselHudStateText = "OUT RNG";
                    weaselHudStateColor = new Color(1.00f, 0.85f, 0.36f, 1f);
                }
                else if (lockedReject == WeaselRejectReason.NoLos)
                {
                    weaselHudStateText = "NO LOS";
                    weaselHudStateColor = new Color(1.00f, 0.85f, 0.36f, 1f);
                }
                else if (lockedReject == WeaselRejectReason.OutOfCone)
                {
                    weaselHudStateText = "OUT ARC";
                    weaselHudStateColor = new Color(1.00f, 0.85f, 0.36f, 1f);
                }
                else
                {
                    weaselHudStateText = $"STBY {Mathf.RoundToInt(charge01 * 100f)}%";
                    weaselHudStateColor = new Color(0.55f, 0.94f, 0.68f, 1f);
                }
                return;
            }

            WsoMood mood = GetCurrentWsoMood();
            // Emergency capacitor thresholds when defending against an active missile-firing radar
            float capFloor = fromFiringThreat
                ? (mood == WsoMood.Wounded ? 0.14f : 0.08f)
                : (mood == WsoMood.Wounded ? 0.26f : 0.18f);
            float capResume = fromFiringThreat
                ? (mood == WsoMood.Wounded ? 0.32f : 0.24f)
                : (mood == WsoMood.Wounded ? 0.54f : 0.46f);

            if (weaselCapRecharging)
            {
                if (charge01 >= capResume)
                {
                    weaselCapRecharging = false;
                    if (weaselHasFiredSinceCharge)
                    {
                        weaselHasFiredSinceCharge = false;
                        weaselLastActiveTime = Time.time; // cap_ready already announces resume; don't double-call wso_jam_engaging
                        NotifyWsoOrCaption("wso_jam_cap_ready", "Capacitor charged — APR-38 jammer back online!", "wso_jam_cap_ready", 12.0f);
                    }
                }
                else
                {
                    weaselTarget = candidate;
                    weaselHudStateText = $"CAP CHG {Mathf.RoundToInt(charge01 * 100f)}%";
                    weaselHudStateColor = new Color(1.00f, 0.85f, 0.36f, 1f);
                    return;
                }
            }
            else if (charge01 <= capFloor)
            {
                weaselCapRecharging = true;
                weaselTarget = candidate;
                weaselHudStateText = $"CAP CHG {Mathf.RoundToInt(charge01 * 100f)}%";
                weaselHudStateColor = new Color(1.00f, 0.85f, 0.36f, 1f);
                // Only call out "capacitor low" if the jammer actually fired and drained it (never on initial spawn/cold charge)
                if (weaselHasFiredSinceCharge)
                {
                    NotifyWsoOrCaption("wso_jam_cap_low", "Jammer capacitor low — cycling for recharge!", "wso_jam_cap_low", 12.0f);
                }
                return;
            }

            // Engage the AN/APR-38 chin jammer in the background without disturbing pilot's selected weapon!
            bool startingFromIdle = (Time.time - weaselLastActiveTime) > 6.0f;
            if (candidate != weaselTarget)
            {
                weaselTarget = candidate;
                weaselTargetHoldUntil = Time.time + 6.5f;
            }
            weaselLastActiveTime = Time.time;

            s_InternalWsoWeaselFire = true;
            try
            {
                weaselJamPod.SetTarget(candidate);
                weaselJamStation.Fire(aircraft, candidate);
                weaselHasFiredSinceCharge = true;
            }
            catch (Exception ex)
            {
                Plugin.Log?.LogWarning($"[F4G Wild Weasel] Jammer fire error: {ex.Message}");
            }
            finally
            {
                s_InternalWsoWeaselFire = false;
            }

            weaselCurrentlyJamming = true;
            weaselJammingFiringThreat = fromFiringThreat;
            string shortTgt = FormatWeaselTargetShort(candidate);
            bool blindedNow = IsTargetRadarBlinded(candidate);
            if (blindedNow)
            {
                weaselHudStateText = $"BLIND {shortTgt}";
                weaselHudStateColor = new Color(0.45f, 1.00f, 0.72f, 1f);
                if (weaselBlindedCalledIds.Add(candidate.persistentID))
                {
                    NotifyWsoOrCaption("wso_jam_target_blind", "Target radar's blind — take the shot!", "wso_jam_blind", 14.0f);
                }
            }
            else
            {
                weaselBlindedCalledIds.Remove(candidate.persistentID);
                if (fromFiringThreat)
                {
                    weaselHudStateText = $"DEF {shortTgt}";
                    weaselHudStateColor = new Color(1.00f, 0.74f, 0.28f, 1f);
                }
                else
                {
                    weaselHudStateText = $"JAM {shortTgt}";
                    weaselHudStateColor = new Color(0.32f, 0.92f, 1.00f, 1f);
                }
            }

            if (fromFiringThreat)
            {
                weaselLastPilotLockId = default;
                if (candidate.persistentID != weaselLastFiringThreatId)
                {
                    weaselLastFiringThreatId = candidate.persistentID;
                    string launchCap = firingThreatIsSarh
                        ? $"Missile launch — jamming guiding {shortTgt} radar!"
                        : $"Missile launch — jamming firing {shortTgt} radar!";
                    NotifyWsoOrCaption("wso_jam_engaging", launchCap, "wso_jam_def_launch", 8.0f, interrupt: true);
                }
            }
            else if (fromPilotLock)
            {
                weaselLastFiringThreatId = default;
                if (candidate.persistentID != weaselLastPilotLockId)
                {
                    weaselLastPilotLockId = candidate.persistentID;
                    NotifyWsoOrCaption("wso_jam_locked_tgt", "Copy, burning your locked emitter!", "wso_jam_engage", 10.0f);
                }
            }
            else
            {
                weaselLastFiringThreatId = default;
                weaselLastPilotLockId = default;
                if (startingFromIdle)
                {
                    NotifyWsoOrCaption("wso_jam_engaging", "Music's on — jamming hostile radar!", "wso_jam_engage", 18.0f);
                }
            }
        }

        // =====================================================================
        // SYSTEM 2: WSO AUTO-PICKLE / AN/ASQ-91 LABS TOSS-BOMBING COMPUTER
        // =====================================================================
        private static bool IsBombStation(WeaponStation st)
        {
            if (st == null || st.WeaponInfo == null || st.Ammo <= 0) return false;
            return st.WeaponInfo.bomb || st.WeaponInfo.glideBomb;
        }

        private bool AircraftCarriesAnyBombs()
        {
            if (aircraft == null || aircraft.weaponStations == null) return false;
            for (int i = 0; i < aircraft.weaponStations.Count; i++)
            {
                if (IsBombStation(aircraft.weaponStations[i])) return true;
            }
            return false;
        }

        private static BombBallisticSpec GetBallisticSpec(WeaponInfo info)
        {
            if (info == null) return null;
            if (BallisticCache.TryGetValue(info, out var cached)) return cached;

            var spec = new BombBallisticSpec
            {
                DragCoef = 0.05f,
                FinArea = 0.05f,
                Mass = info.massPerRound > 1f ? info.massPerRound : 250f,
                MuzzleVelocity = info.muzzleVelocity,
                GravMult = info.gravMult > 0.05f ? info.gravMult : 1f,
                AirburstHeight = info.airburstHeight,
                IsNuclear = info.nuclear,
                IsGlideBomb = info.glideBomb
            };

            try
            {
                if (info.weaponPrefab != null)
                {
                    Missile ms = info.weaponPrefab.GetComponent<Missile>();
                    if (ms != null)
                    {
                        float dc = ms.GetDragCoef(Mathf.PI / 360f);
                        float fa = ms.GetFinArea();
                        if (float.IsFinite(dc) && dc >= 0f) spec.DragCoef = dc;
                        if (float.IsFinite(fa) && fa >= 0f) spec.FinArea = fa;
                    }
                }
            }
            catch { }

            BallisticCache[info] = spec;
            return spec;
        }

        /// <summary>
        /// High-precision drag- and altitude-density-compensated 3D ballistic trajectory simulator
        /// matching Nuclear Option's HUDBombingState / Missile physics (supports level CCRP,
        /// shallow dive, AND high-angle 45° supersonic LABS loft tosses).
        /// </summary>
        private static bool SimulateBombTrajectory(
            Vector3 releasePos,
            Vector3 initialVel,
            float targetY,
            BombBallisticSpec spec,
            out Vector3 impactPos,
            out float timeOfFlight)
        {
            Vector3 p = releasePos;
            Vector3 v = initialVel;
            float t = 0f;
            float g = 9.81f * spec.GravMult;
            float dragFactorBase = 0.5f * spec.DragCoef * spec.FinArea / Mathf.Max(spec.Mass, 1f);

            const float maxSimTime = 75f;
            int maxSteps = 440;

            for (int step = 0; step < maxSteps && t < maxSimTime; step++)
            {
                float dt = t < 12f ? 0.08f : (t < 28f ? 0.14f : 0.22f);
                Vector3 prevP = p;
                float prevT = t;

                float rho = LevelInfo.GetAirDensity(Mathf.Max(p.y, 0f));
                float spdSq = v.sqrMagnitude;
                Vector3 dragAccel = spdSq > 0.01f
                    ? (-v / Mathf.Sqrt(spdSq)) * (dragFactorBase * rho * spdSq)
                    : Vector3.zero;

                Vector3 accel = Vector3.down * g + dragAccel;
                // Midpoint integration (RK2-lite) for crisp toss accuracy
                Vector3 vMid = v + accel * (0.5f * dt);
                p += vMid * dt;
                v += accel * dt;
                t += dt;

                // Detect downward crossing of target altitude plane
                if (p.y <= targetY && v.y <= 0f)
                {
                    float denom = prevP.y - p.y;
                    float frac = denom > 0.001f ? Mathf.Clamp01((prevP.y - targetY) / denom) : 1f;
                    impactPos = Vector3.Lerp(prevP, p, frac);
                    timeOfFlight = Mathf.Lerp(prevT, t, frac);
                    return true;
                }

                // Safety floor if already starting below target and falling
                if (p.y < -50f && v.y < 0f) break;
            }

            impactPos = p;
            timeOfFlight = t;
            return false;
        }

        private void UpdateLabsAutoPickle(bool wsoOnboard)
        {
            // Continue any active multi-bomb ripple first
            if (labsRippleInProgress)
            {
                UpdateActiveLabsRipple(wsoOnboard);
            }

            labsHasValidBomb = false;
            labsHasTarget = false;
            labsSafetyBlocked = false;
            labsTargetPassed = false;
            labsInLoftMode = false;
            labsPullUpRecommended = false;
            labsAlignedInCorridor = false;
            labsRollBlocked = false;

            if (Plugin.EnableWsoAutoPickle != null && !Plugin.EnableWsoAutoPickle.Value)
            {
                labsArmed = false;
                return;
            }

            if (!wsoOnboard || aircraft == null || aircraft.weaponManager == null)
            {
                labsArmed = false;
                return;
            }

            WeaponStation st = aircraft.weaponManager.currentWeaponStation;
            if (!IsBombStation(st))
            {
                labsLastStation = st;
                labsWeaponShortName = string.Empty;
                labsWeaponAmmo = 0;
                labsWeaponIsNuke = false;
                labsSawPositiveApproach = false;
                return;
            }

            // Reset nuke ripple safety default whenever switching onto a nuclear bomb station
            if (st != labsLastStation)
            {
                labsLastStation = st;
                labsSawPositiveApproach = false;
                labsPrevSolveTime = -1f;
                labsLastCountdownSec = 99;
                if (st.WeaponInfo.nuclear)
                {
                    labsRipple = F4WsoLabsRipple.Single;
                    labsRippleUserOverrodeNuke = false;
                }
            }

            labsHasValidBomb = true;
            labsWeaponShortName = !string.IsNullOrEmpty(st.WeaponInfo.shortName) ? st.WeaponInfo.shortName : st.WeaponInfo.weaponName;
            labsWeaponAmmo = st.Ammo;
            labsWeaponIsNuke = st.WeaponInfo.nuclear;

            // Gather locked targets from WeaponManager
            List<Unit> targets = aircraft.weaponManager.GetTargetList();
            if (targets == null || targets.Count == 0 || aircraft.NetworkHQ == null)
            {
                labsSawPositiveApproach = false;
                labsLastCountdownSec = 99;
                return;
            }

            Vector3 avgTargetLocal = Vector3.zero;
            Vector3 avgTargetVel = Vector3.zero;
            int validTargets = 0;

            for (int i = 0; i < targets.Count; i++)
            {
                Unit u = targets[i];
                if (u == null || u.disabled) continue;
                if (aircraft.NetworkHQ.TryGetKnownPosition(u, out GlobalPosition knownPos))
                {
                    avgTargetLocal += knownPos.ToLocalPosition();
                    if (u.rb != null) avgTargetVel += u.rb.linearVelocity;
                    validTargets++;
                }
            }

            if (validTargets == 0)
            {
                labsSawPositiveApproach = false;
                labsLastCountdownSec = 99;
                return;
            }

            avgTargetLocal /= validTargets;
            avgTargetVel /= validTargets;
            labsHasTarget = true;

            BombBallisticSpec spec = GetBallisticSpec(st.WeaponInfo);
            if (spec == null) return;

            GlobalPosition avgTargetGlobal = avgTargetLocal.ToGlobalPosition() + Vector3.up * spec.AirburstHeight;
            GlobalPosition acGlobal = aircraft.GlobalPosition();
            float spawnOffsetY = aircraft.definition != null ? aircraft.definition.spawnOffset.y : 1.5f;
            Vector3 releaseGlobalV = acGlobal.AsVector3() - Vector3.up * spawnOffsetY;
            Vector3 targetGlobalV = avgTargetGlobal.AsVector3();

            Vector3 acVel = aircraft.rb != null ? aircraft.rb.linearVelocity : aircraft.transform.forward * 180f;
            Vector3 initBombVel = acVel - Vector3.up * (9.81f * 0.25f) + spec.MuzzleVelocity * aircraft.transform.forward;

            // Aircraft pitch & bank angles
            Vector3 fwd = aircraft.transform.forward;
            labsPitchDeg = Mathf.Asin(Mathf.Clamp(fwd.y, -1f, 1f)) * Mathf.Rad2Deg;
            Vector3 projUp = Vector3.ProjectOnPlane(Vector3.up, fwd);
            float bankDeg = projUp.sqrMagnitude > 0.001f
                ? Vector3.Angle(aircraft.transform.up, projUp.normalized)
                : 0f;
            labsRollBlocked = bankDeg > 68f;
            labsInLoftMode = labsPitchDeg >= 8.0f;

            // Safety / gear check
            labsSafetyBlocked = st.SafetyIsOn(aircraft) || aircraft.gearDeployed || aircraft.radarAlt < 18f;

            // Simulate actual bomb drop from current flight state
            bool solved = SimulateBombTrajectory(releaseGlobalV, initBombVel, targetGlobalV.y, spec, out Vector3 impactGlobalV, out float tof);
            if (!solved)
            {
                // Target is higher than aircraft apex (e.g. mountain peak above us while flying level)
                labsTRel = 999f;
                labsToF = 0f;
                return;
            }
            labsToF = tof;

            // Lead-compensate moving targets (ships, armored convoys)
            Vector3 leadTargetV = targetGlobalV + avgTargetVel * Mathf.Clamp(tof, 0f, 55f);
            Vector3 toTargetHoriz = new Vector3(leadTargetV.x - releaseGlobalV.x, 0f, leadTargetV.z - releaseGlobalV.z);
            labsTargetDistM = toTargetHoriz.magnitude;
            if (labsTargetDistM < 5f)
            {
                labsTargetPassed = true;
                labsTRel = -10f;
                return;
            }
            Vector3 toTargetDir = toTargetHoriz / labsTargetDistM;

            Vector3 velHoriz = new Vector3(acVel.x, 0f, acVel.z);
            float groundSpeed = velHoriz.magnitude;
            if (groundSpeed < 25f)
            {
                labsTRel = 999f;
                return;
            }

            Vector3 trackDir = velHoriz / groundSpeed;
            labsAzimuthErrDeg = Vector3.SignedAngle(trackDir, toTargetDir, Vector3.up);
            float closingGroundSpeed = Vector3.Dot(velHoriz, toTargetDir);

            // Azimuth release corridor
            labsCorridorDeg = spec.IsGlideBomb ? 10.5f : (spec.IsNuclear ? 8.5f : 5.5f);
            labsAlignedInCorridor = Mathf.Abs(labsAzimuthErrDeg) <= labsCorridorDeg;

            // Bomb horizontal reach projected onto target bearing
            Vector3 bombDispHoriz = new Vector3(impactGlobalV.x - releaseGlobalV.x, 0f, impactGlobalV.z - releaseGlobalV.z);
            float bombReachM = Vector3.Dot(bombDispHoriz, toTargetDir);
            labsRangeShortfallM = labsTargetDistM - bombReachM;

            // Compute effective shortfall closure rate (captures BOTH forward closing speed AND rapid LABS pull-up reach growth!)
            float now = Time.time;
            float prevShortfall = labsPrevShortfallM;
            bool hadPrevSolve = labsPrevSolveTime > 0f && (now - labsPrevSolveTime) < 0.5f;
            if (hadPrevSolve)
            {
                float dt = now - labsPrevSolveTime;
                if (dt > 0.002f)
                {
                    float instantRate = (labsPrevShortfallM - labsRangeShortfallM) / dt;
                    labsSmoothedClosureRate = Mathf.Lerp(labsSmoothedClosureRate, instantRate, Mathf.Clamp01(dt * 8f));
                }
            }
            else
            {
                labsSmoothedClosureRate = closingGroundSpeed;
            }
            labsPrevShortfallM = labsRangeShortfallM;
            labsPrevSolveTime = now;

            // Planned ripple drop count & centering lead
            int plannedDrops = ComputePlannedRippleCount(st, validTargets);
            float rippleInterval = Mathf.Max(0.14f, st.WeaponInfo.fireInterval + 0.02f);
            float rippleHalfLeadSec = (validTargets <= 1 && plannedDrops > 1)
                ? 0.5f * (plannedDrops - 1) * rippleInterval
                : 0f;

            // Mood/avionics timing jitter (Calm = razor-sharp 0.00s!)
            UpdateWsoTimingJitter();

            float effectiveClosure = Mathf.Max(closingGroundSpeed, labsInLoftMode ? labsSmoothedClosureRate : closingGroundSpeed);
            if (closingGroundSpeed < 30f)
            {
                // Flying away / perpendicular to target
                labsTRel = 999f;
                labsTargetPassed = Vector3.Dot(trackDir, toTargetDir) < 0f;
                return;
            }

            float leadDistM = (rippleHalfLeadSec - labsWsoJitterSec) * Mathf.Max(closingGroundSpeed, 35f);
            float adjustedShortfallM = labsRangeShortfallM - leadDistM;
            float prevAdjustedShortfallM = prevShortfall - leadDistM;
            bool crossedZeroThisFrame = hadPrevSolve && labsSawPositiveApproach && prevAdjustedShortfallM > 0f && adjustedShortfallM <= 0f;

            float rawTRel = labsRangeShortfallM / Mathf.Max(effectiveClosure, 35f);
            labsTRel = rawTRel - rippleHalfLeadSec + labsWsoJitterSec;

            if (labsTRel > 0.15f)
            {
                labsSawPositiveApproach = true;
            }

            // Detect target already passed behind release point
            labsTargetPassed = !crossedZeroThisFrame && labsTRel < -0.50f;

            // Optimal LABS Pull-Up Toss recommendation when flying low & fast toward target
            if (labsArmed && aircraft.radarAlt < 1050f && acVel.magnitude > 165f && labsPitchDeg < 11f && labsTRel > 4.5f)
            {
                if (Time.time >= labsNextLoftEnvelopeTime)
                {
                    labsNextLoftEnvelopeTime = Time.time + 0.25f;
                    float spd = acVel.magnitude;
                    float tossPitchRad = 36f * Mathf.Deg2Rad;
                    Vector3 tossVel = toTargetDir * (spd * Mathf.Cos(tossPitchRad)) + Vector3.up * (spd * Mathf.Sin(tossPitchRad));
                    if (SimulateBombTrajectory(releaseGlobalV, tossVel, targetGlobalV.y, spec, out Vector3 loftImp, out _))
                    {
                        Vector3 loftDisp = new Vector3(loftImp.x - releaseGlobalV.x, 0f, loftImp.z - releaseGlobalV.z);
                        labsCachedMaxLoftRange = Vector3.Dot(loftDisp, toTargetDir);
                    }
                    else
                    {
                        labsCachedMaxLoftRange = 0f;
                    }
                }
                labsPullUpRecommended = labsCachedMaxLoftRange > 1500f &&
                                        labsTargetDistM <= labsCachedMaxLoftRange * 0.90f &&
                                        labsTargetDistM >= labsCachedMaxLoftRange * 0.35f;
            }

            if (!labsArmed || labsRippleInProgress) return;

            // Audio countdown pips (T-3, T-2, T-1) when reasonably lined up
            if (!labsSafetyBlocked && !labsRollBlocked && Mathf.Abs(labsAzimuthErrDeg) <= labsCorridorDeg * 2.0f)
            {
                if (labsTRel <= 3.05f && labsTRel > 2.05f && labsLastCountdownSec > 3)
                {
                    labsLastCountdownSec = 3;
                    PlayAvionicClip(clipPip3, 0.40f);
                }
                else if (labsTRel <= 2.05f && labsTRel > 1.05f && labsLastCountdownSec > 2)
                {
                    labsLastCountdownSec = 2;
                    PlayAvionicClip(clipPip2, 0.44f);
                }
                else if (labsTRel <= 1.05f && labsTRel > 0.08f && labsLastCountdownSec > 1)
                {
                    labsLastCountdownSec = 1;
                    PlayAvionicClip(clipPip1, 0.50f);
                }
                else if (labsTRel > 4.0f)
                {
                    labsLastCountdownSec = 99;
                }
            }

            // =========================================================
            // EXACT AUTOMATIC PICKLE EXECUTION
            // =========================================================
            bool pitchValid = labsPitchDeg > -65f && labsPitchDeg < 74f;
            bool inReleaseWindow = crossedZeroThisFrame || (labsTRel <= 0.04f && labsTRel >= -0.45f);
            bool allowDrop = inReleaseWindow && (crossedZeroThisFrame || labsSawPositiveApproach || labsTRel >= -0.22f);

            if (allowDrop && !labsSafetyBlocked && !labsRollBlocked && labsAlignedInCorridor && pitchValid)
            {
                ExecuteAutoPickle(st, plannedDrops, validTargets, rippleInterval, labsInLoftMode, spec.IsNuclear);
            }
        }

        private int ComputePlannedRippleCount(WeaponStation st, int validTargets)
        {
            if (st == null || st.Ammo <= 0) return 0;
            if (validTargets > 1) return 1; // WeaponManager.Fire() natively salvoes across all locked targets!
            int desired = labsRipple == F4WsoLabsRipple.All ? st.Ammo : (int)labsRipple;
            return Mathf.Clamp(desired, 1, st.Ammo);
        }

        private void UpdateWsoTimingJitter()
        {
            if (Time.time < labsNextJitterRollTime) return;
            labsNextJitterRollTime = Time.time + 1.4f;

            WsoMood mood = GetCurrentWsoMood();
            float maxJitter = mood switch
            {
                WsoMood.Calm => 0.00f,
                WsoMood.Tense => 0.045f,
                WsoMood.Panicked => 0.13f,
                WsoMood.Wounded => 0.24f,
                _ => 0.02f
            };
            if (GetAvionicsDamage01() > 0.72f) maxJitter += 0.12f;

            labsWsoJitterSec = maxJitter > 0.001f ? UnityEngine.Random.Range(-maxJitter, maxJitter) : 0f;
        }

        private void ExecuteAutoPickle(WeaponStation st, int plannedDrops, int validTargets, float rippleInterval, bool wasLoft, bool isNuclear)
        {
            if (aircraft == null || aircraft.weaponManager == null || st == null || st.Ammo <= 0) return;

            // Drop first bomb immediately on exact release frame
            aircraft.weaponManager.Fire();
            PlayAvionicClip(clipPickle, 0.62f);

            labsLastDropWasLoft = wasLoft;
            labsPickleFlashUntil = Time.time + 2.4f;
            labsLastCountdownSec = 99;
            labsSawPositiveApproach = false;

            string voiceTag = isNuclear ? "wpn_nuke" : "wpn_pickle";
            string caption;
            if (isNuclear)
            {
                caption = wasLoft
                    ? "LABS PICKLE! Special weapon lofted — BREAK AWAY NOW!"
                    : "PICKLE! Special weapon away — execute escape maneuver!";
            }
            else if (wasLoft)
            {
                caption = plannedDrops > 1
                    ? $"LABS PICKLE! Rippling {plannedDrops}x lofted — pull off target!"
                    : "LABS PICKLE! Bomb lofted — break off!";
            }
            else
            {
                caption = plannedDrops > 1
                    ? $"PICKLE! Rippling {plannedDrops}x bombs on target!"
                    : "PICKLE! Bombs away!";
            }
            NotifyWsoOrCaption(voiceTag, caption, "wso_auto_pickle", 2.0f, interrupt: true);

            // Schedule remaining bombs if multi-drop ripple on single target
            if (validTargets <= 1 && plannedDrops > 1 && st.Ammo > 0)
            {
                labsRippleInProgress = true;
                labsRippleStation = st;
                labsRippleDropsLeft = plannedDrops - 1;
                labsNextRippleDropTime = Time.time + rippleInterval;
            }

            // Auto-disarm after release so next rack isn't dropped accidentally
            labsArmed = false;
        }

        private void UpdateActiveLabsRipple(bool wsoOnboard)
        {
            if (!wsoOnboard || aircraft == null || aircraft.weaponManager == null || labsRippleDropsLeft <= 0)
            {
                labsRippleInProgress = false;
                labsRippleDropsLeft = 0;
                return;
            }

            WeaponStation current = aircraft.weaponManager.currentWeaponStation;
            if (current == null || current != labsRippleStation || current.Ammo <= 0 || current.SafetyIsOn(aircraft))
            {
                labsRippleInProgress = false;
                labsRippleDropsLeft = 0;
                return;
            }

            if (Time.time >= labsNextRippleDropTime && current.Ready() && !current.SalvoInProgress)
            {
                aircraft.weaponManager.Fire();
                PlayAvionicClip(clipPip1, 0.25f);
                labsRippleDropsLeft--;
                float interval = Mathf.Max(0.14f, current.WeaponInfo.fireInterval + 0.02f);
                labsNextRippleDropTime = Time.time + interval;
                if (labsRippleDropsLeft <= 0 || current.Ammo <= 0)
                {
                    labsRippleInProgress = false;
                }
            }
        }

        // =====================================================================
        // Procedural Retro AN/AJB-7 LABS Avionic Tones
        // =====================================================================
        private void InitAvionicAudio()
        {
            try
            {
                avionicSource = gameObject.AddComponent<AudioSource>();
                avionicSource.spatialBlend = 0f;
                avionicSource.playOnAwake = false;
                avionicSource.loop = false;
                if (SoundManager.i != null && SoundManager.i.InterfaceMixer != null)
                    avionicSource.outputAudioMixerGroup = SoundManager.i.InterfaceMixer;

                clipPip3 = SynthTone("F4E_LABS_Pip3", 820f, 0f, 0.065f, 0.65f);
                clipPip2 = SynthTone("F4E_LABS_Pip2", 980f, 0f, 0.065f, 0.70f);
                clipPip1 = SynthTone("F4E_LABS_Pip1", 1180f, 0f, 0.075f, 0.78f);
                clipPickle = SynthTone("F4E_LABS_Pickle", 1480f, 1110f, 0.26f, 0.85f);
                clipArm = SynthDualStepTone("F4E_LABS_Arm", 740f, 1120f, 0.05f, 0.06f, 0.60f);
                clipDisarm = SynthDualStepTone("F4E_LABS_Disarm", 960f, 620f, 0.05f, 0.07f, 0.55f);
                clipError = SynthDualStepTone("F4E_LABS_Err", 340f, 260f, 0.07f, 0.11f, 0.65f);
            }
            catch { }
        }

        private void PlayAvionicClip(AudioClip clip, float volume)
        {
            if (avionicSource == null || clip == null) return;
            float volScale = Plugin.WsoVoiceVolume != null ? Mathf.Clamp(Plugin.WsoVoiceVolume.Value, 0.15f, 1.5f) : 1f;
            avionicSource.PlayOneShot(clip, Mathf.Clamp01(volume * volScale));
        }

        private static AudioClip SynthTone(string name, float freqA, float freqB, float duration, float amp)
        {
            const int sr = 22050;
            int count = Mathf.Max(64, Mathf.RoundToInt(sr * duration));
            float[] data = new float[count];
            for (int i = 0; i < count; i++)
            {
                float t = (float)i / sr;
                float env = Mathf.Min(1f, t / 0.006f) * Mathf.Clamp01((duration - t) / 0.018f);
                float s = Mathf.Sin(2f * Mathf.PI * freqA * t);
                if (freqB > 1f) s = 0.62f * s + 0.38f * Mathf.Sin(2f * Mathf.PI * freqB * t);
                // Subtle retro square-wave harmonic warmth
                s += 0.12f * Mathf.Sin(6f * Mathf.PI * freqA * t);
                data[i] = s * env * amp * 0.45f;
            }
            AudioClip clip = AudioClip.Create(name, count, 1, sr, false);
            clip.SetData(data, 0);
            return clip;
        }

        private static AudioClip SynthDualStepTone(string name, float f1, float f2, float d1, float d2, float amp)
        {
            const int sr = 22050;
            int c1 = Mathf.Max(32, Mathf.RoundToInt(sr * d1));
            int c2 = Mathf.Max(32, Mathf.RoundToInt(sr * d2));
            float[] data = new float[c1 + c2];
            for (int i = 0; i < c1; i++)
            {
                float t = (float)i / sr;
                float env = Mathf.Min(1f, t / 0.004f) * Mathf.Clamp01((d1 - t) / 0.008f);
                data[i] = Mathf.Sin(2f * Mathf.PI * f1 * t) * env * amp * 0.42f;
            }
            for (int i = 0; i < c2; i++)
            {
                float t = (float)i / sr;
                float env = Mathf.Min(1f, t / 0.004f) * Mathf.Clamp01((d2 - t) / 0.014f);
                data[c1 + i] = Mathf.Sin(2f * Mathf.PI * f2 * t) * env * amp * 0.42f;
            }
            AudioClip clip = AudioClip.Create(name, data.Length, 1, sr, false);
            clip.SetData(data, 0);
            return clip;
        }

        // =====================================================================
        // HUD Rendering (Compact WSO Tactical Strip — uses stock game CCRP line)
        // =====================================================================
        private void EnsureGuiAssets()
        {
            if (uiWhiteTex == null)
            {
                uiWhiteTex = new Texture2D(1, 1);
                uiWhiteTex.SetPixel(0, 0, Color.white);
                uiWhiteTex.Apply();
            }
            if (stripLeftStyle == null)
            {
                stripLeftStyle = new GUIStyle(GUI.skin.label)
                {
                    fontSize = 11,
                    fontStyle = FontStyle.Bold,
                    alignment = TextAnchor.MiddleLeft,
                    richText = true,
                    padding = new RectOffset(0, 0, 0, 0)
                };
                stripRightStyle = new GUIStyle(stripLeftStyle)
                {
                    alignment = TextAnchor.MiddleRight
                };
            }
        }

        private void DrawRectFilled(Rect r, Color col)
        {
            GUI.color = col;
            GUI.DrawTexture(r, uiWhiteTex);
        }

        private static string FormatDefenseModeShort(F4WsoDefenseMode m)
        {
            return m switch
            {
                F4WsoDefenseMode.AutoAll => "AUTO",
                F4WsoDefenseMode.FlaresOnly => "FLR",
                F4WsoDefenseMode.EcmOnly => "ECM",
                _ => "OFF"
            };
        }

        private static string FormatWeaselModeShort(F4WsoWeaselJamMode m)
        {
            return m switch
            {
                F4WsoWeaselJamMode.AutoAll => "AUTO",
                F4WsoWeaselJamMode.SamOnly => "SAM",
                F4WsoWeaselJamMode.LockOnly => "LOCK",
                _ => "OFF"
            };
        }

        private static string FormatRippleShort(F4WsoLabsRipple r)
        {
            return r switch
            {
                F4WsoLabsRipple.Single => "1x",
                F4WsoLabsRipple.Pair => "2x",
                F4WsoLabsRipple.Stick4 => "4x",
                _ => "ALL"
            };
        }

        private static string FormatKeyShort(KeyCode k)
        {
            if (k == KeyCode.Backslash) return "\\";
            if (k == KeyCode.Semicolon) return ";";
            if (k == KeyCode.None) return "-";
            return k.ToString();
        }

        private void OnGUI()
        {
            if (!IsLocalPlayerActive() || GameplayUI.GameIsPaused) return;
            if (Plugin.IsExternal35mmCameraActive()) return;
            if (Plugin.ShowWsoTacticalHud != null && !Plugin.ShowWsoTacticalHud.Value) return;

            bool defenseEnabled = Plugin.EnableWsoAutoDefense == null || Plugin.EnableWsoAutoDefense.Value;
            bool weaselEnabled = (Plugin.EnableWsoWeaselJammer == null || Plugin.EnableWsoWeaselJammer.Value) && weaselHasChinJammer;
            bool labsEnabled = Plugin.EnableWsoAutoPickle == null || Plugin.EnableWsoAutoPickle.Value;
            if (!defenseEnabled && !weaselEnabled && !labsEnabled) return;

            EnsureGuiAssets();

            Color prevColor = GUI.color;
            try
            {
                DrawTacticalStatusStrip(defenseEnabled, weaselEnabled, labsEnabled);
            }
            finally
            {
                GUI.color = prevColor;
            }
        }

        private void DrawTacticalStatusStrip(bool defenseEnabled, bool weaselEnabled, bool labsEnabled)
        {
            Rect meterRect = F4WsoVoiceController.ComputeStressMeterRect();
            bool meterShown = wsoVoice != null && wsoVoice.IsStressMeterVisible;
            WsoStressAnchor anchor = Plugin.WsoStressMeterPosition != null ? Plugin.WsoStressMeterPosition.Value : WsoStressAnchor.MidLeft;

            float width = meterRect.width;
            int rows = (defenseEnabled ? 1 : 0) + (weaselEnabled ? 1 : 0) + (labsEnabled ? 1 : 0);
            float height = rows == 3 ? 54f : (rows == 2 ? 38f : 22f);

            float x = meterRect.x;
            float y;
            if (meterShown)
            {
                y = anchor == WsoStressAnchor.BottomCenter
                    ? (meterRect.y - height - 4f)
                    : (meterRect.y + meterRect.height + 4f);
            }
            else
            {
                y = meterRect.y;
            }

            bool wsoOnboard = IsWsoAliveAndOnboard();
            bool activeHighlight = cmCurrentlyFiringFlare || cmCurrentlyFiringEcm || weaselCurrentlyJamming || labsArmed || Time.time < labsPickleFlashUntil;
            Color borderCol;
            if (!wsoOnboard)
            {
                borderCol = IsWsoKIA()
                    ? new Color(0.85f, 0.25f, 0.25f, 0.50f)
                    : new Color(0.68f, 0.74f, 0.70f, 0.36f);
            }
            else if (cmCurrentlyFiringFlare || weaselJammingFiringThreat)
            {
                borderCol = new Color(1.00f, 0.65f, 0.22f, 0.85f);
            }
            else if (cmCurrentlyFiringEcm || weaselCurrentlyJamming)
            {
                borderCol = new Color(0.32f, 0.90f, 1.00f, 0.85f);
            }
            else if (Time.time < labsPickleFlashUntil)
            {
                borderCol = new Color(0.45f, 1.00f, 0.62f, 0.90f);
            }
            else if (labsArmed)
            {
                borderCol = new Color(0.49f, 1.00f, 0.66f, 0.72f);
            }
            else
            {
                borderCol = new Color(0.48f, 0.68f, 0.55f, 0.38f);
            }

            DrawRectFilled(new Rect(x, y, width, height), new Color(0.04f, 0.06f, 0.05f, activeHighlight ? 0.82f : 0.74f));
            DrawRectFilled(new Rect(x, y, width, 1f), borderCol);
            DrawRectFilled(new Rect(x, y + height - 1f, width, 1f), borderCol);
            DrawRectFilled(new Rect(x, y, 1f, height), borderCol);
            DrawRectFilled(new Rect(x + width - 1f, y, 1f, height), borderCol);

            float rowY = y + 3f;
            const float rowH = 16f;

            // Row 1: Smart Defensive Officer
            if (defenseEnabled)
            {
                string cmKey = Plugin.WsoAutoDefenseKey != null ? FormatKeyShort(Plugin.WsoAutoDefenseKey.Value) : "\\";
                string modeBadge = !wsoOnboard ? "OFFLINE" : FormatDefenseModeShort(defenseMode);
                string modeHex = !wsoOnboard
                    ? (IsWsoKIA() ? "#FF5A5A" : "#FFB454")
                    : (defenseMode == F4WsoDefenseMode.Off ? "#8A9990" : "#7CFFA8");
                string rightHex = "#" + ColorUtility.ToHtmlStringRGB(cmHudStateColor);

                GUI.color = Color.white;
                GUI.Label(
                    new Rect(x + 8f, rowY, width - 16f, rowH),
                    $"<color=#8EA496>CM [{cmKey}]</color> <color={modeHex}>{modeBadge}</color>",
                    stripLeftStyle);
                GUI.Label(
                    new Rect(x + 8f, rowY, width - 16f, rowH),
                    $"<color={rightHex}>{cmHudStateText}</color>",
                    stripRightStyle);
                rowY += 16f;
            }

            // Row 2: F-4G Wild Weasel EWO Offensive Chin Jammer (shown only when AN/APR-38 is equipped)
            if (weaselEnabled)
            {
                string ewKey = Plugin.WsoWeaselJammerKey != null ? FormatKeyShort(Plugin.WsoWeaselJammerKey.Value) : ";";
                string ewBadge = !wsoOnboard ? "OFFLINE" : FormatWeaselModeShort(weaselJamMode);
                string ewHex = !wsoOnboard
                    ? (IsWsoKIA() ? "#FF5A5A" : "#FFB454")
                    : (weaselJamMode == F4WsoWeaselJamMode.Off ? "#8A9990" : (weaselJammingFiringThreat ? "#FFBD47" : (weaselCurrentlyJamming ? "#52EBFF" : "#7CFFA8")));
                string rightHex = "#" + ColorUtility.ToHtmlStringRGB(weaselHudStateColor);

                GUI.color = Color.white;
                GUI.Label(
                    new Rect(x + 8f, rowY, width - 16f, rowH),
                    $"<color=#8EA496>EW [{ewKey}]</color> <color={ewHex}>{ewBadge}</color>",
                    stripLeftStyle);
                GUI.Label(
                    new Rect(x + 8f, rowY, width - 16f, rowH),
                    $"<color={rightHex}>{weaselHudStateText}</color>",
                    stripRightStyle);
                rowY += 16f;
            }

            // Row 3: AN/ASQ-91 LABS Auto-Pickle
            if (labsEnabled)
            {
                string labsKey = Plugin.WsoAutoPickleKey != null ? FormatKeyShort(Plugin.WsoAutoPickleKey.Value) : "F5";
                string qty = FormatRippleShort(labsRipple);
                string leftState;
                string rightState;

                if (!wsoOnboard)
                {
                    string offHex = IsWsoKIA() ? "#FF5A5A" : "#FFB454";
                    leftState = $"<color={offHex}>OFFLINE</color>";
                    rightState = "<color=#8A9990>MANUAL DROP</color>";
                }
                else if (Time.time < labsPickleFlashUntil)
                {
                    leftState = "<color=#7CFFA8>PICKLE!</color>";
                    rightState = labsLastDropWasLoft
                        ? "<color=#6BE6FF>LOFTED • BREAK</color>"
                        : "<color=#7CFFA8>BOMBS AWAY</color>";
                }
                else if (labsRippleInProgress)
                {
                    leftState = "<color=#7CFFA8>RIPPLE</color>";
                    rightState = $"<color=#FFE066>{labsRippleDropsLeft} LEFT</color>";
                }
                else if (labsArmed)
                {
                    string modeWord = labsInLoftMode ? "TOSS" : "ARMED";
                    leftState = $"<color=#7CFFA8>{modeWord} {qty}</color>";

                    if (!labsHasValidBomb)
                        rightState = "<color=#FFE066>SEL BOMB</color>";
                    else if (!labsHasTarget)
                        rightState = "<color=#FFE066>NO TGT</color>";
                    else if (labsSafetyBlocked)
                        rightState = "<color=#FF7878>SAFE</color>";
                    else if (labsTargetPassed)
                        rightState = "<color=#FF7878>PASSED</color>";
                    else if (labsPullUpRecommended)
                        rightState = $"<color=#6BE6FF>PULL UP • {labsTRel:F1}s</color>";
                    else if (!labsAlignedInCorridor)
                    {
                        string dir = labsAzimuthErrDeg > 0f ? "R" : "L";
                        rightState = $"<color=#FFE066>{dir} {Mathf.Abs(labsAzimuthErrDeg):F0}° • {labsTRel:F1}s</color>";
                    }
                    else
                    {
                        string relHex = labsTRel <= 3.0f ? "#7CFFA8" : "#EBF2EC";
                        rightState = $"<color={relHex}>T-{Mathf.Max(labsTRel, 0f):F1}s</color>";
                    }
                }
                else
                {
                    leftState = $"<color=#8A9990>STBY {qty}</color>";
                    if (labsHasValidBomb)
                        rightState = $"<color=#9CB2A1>{labsWeaponShortName} ({labsWeaponAmmo})</color>";
                    else
                        rightState = "<color=#788A7E>IDLE</color>";
                }

                GUI.color = Color.white;
                GUI.Label(
                    new Rect(x + 8f, rowY, width - 16f, rowH),
                    $"<color=#8EA496>LABS [{labsKey}]</color> {leftState}",
                    stripLeftStyle);
                GUI.Label(
                    new Rect(x + 8f, rowY, width - 16f, rowH),
                    rightState,
                    stripRightStyle);
            }
        }
    }

    /// <summary>
    /// Prevents PilotPlayerState's idle Countermeasures(false, activeIndex) from canceling active
    /// WSO Smart Defensive Officer flare bursts or radar jammer pulses, while always allowing
    /// manual pilot CM triggers (active == true) and NextCountermeasure() station switches.
    /// </summary>
    [HarmonyPatch(typeof(Aircraft), nameof(Aircraft.Countermeasures))]
    public static class F4Aircraft_Countermeasures_WsoPatch
    {
        [HarmonyPrefix]
        public static bool Prefix(Aircraft __instance, bool active, byte? index)
        {
            if (F4WsoTacticalController.s_InternalWsoCmCall)
                return true;

            F4WsoTacticalController ctrl = F4WsoTacticalController.FindFor(__instance);
            if (ctrl == null || !ctrl.IsActivelyHoldingCm)
                return true;

            if (active)
            {
                // Pilot manually hit countermeasures -> yield immediately
                if (index.HasValue)
                    ctrl.NotifyPilotManualCmOverride(index.Value);
                return true;
            }

            // PilotPlayerState sends Countermeasures(false, activeIndex) every frame when button isn't held
            if (index.HasValue && index.Value == ctrl.ActiveWsoStationIndex)
            {
                return false;
            }

            // NextCountermeasure() / ChooseCountermeasure() switched to a different station -> allow & remember
            if (index.HasValue)
                ctrl.UpdateSavedPlayerStationIndex(index.Value);
            return true;
        }
    }

    /// <summary>
    /// Detects manual pilot firing of the F-4G chin jammer station so the WSO Wild Weasel EWO
    /// yields smoothly for manual pilot jamming without fighting over targets.
    /// </summary>
    [HarmonyPatch(typeof(WeaponStation), nameof(WeaponStation.Fire))]
    public static class F4WeaponStation_Fire_WsoWeaselPatch
    {
        [HarmonyPrefix]
        public static void Prefix(WeaponStation __instance, Unit owner)
        {
            if (F4WsoTacticalController.s_InternalWsoWeaselFire)
                return;

            if (owner is Aircraft ac)
            {
                F4WsoTacticalController ctrl = F4WsoTacticalController.FindFor(ac);
                if (ctrl != null && ctrl.IsWeaselJamStation(__instance))
                {
                    ctrl.NotifyPilotManualWeaselFire();
                }
            }
        }
    }
}
