using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Mirage;
using UnityEngine;
using UnityEngine.Rendering;

namespace F4PhantomMod
{
    public static partial class F4Loader
    {
        // =========================================================================
        // 1. AN/ASQ-153 PAVE SPIKE LASER DESIGNATOR POD (WEAPON MOUNT & 3D MESH)
        // =========================================================================
        internal const string PaveSpikeJsonKey = "AN_ASQ153_PaveSpike";
        internal const string PaveSpikeMountName = "AN/ASQ-153 Pave Spike";

        private static WeaponMount CachedPaveSpikeMount;

        internal static bool IsPaveSpikeMount(WeaponMount m)
        {
            if (m == null) return false;
            if (string.Equals(m.jsonKey, PaveSpikeJsonKey, StringComparison.OrdinalIgnoreCase)) return true;
            if (!string.IsNullOrEmpty(m.mountName) && m.mountName.IndexOf("Pave Spike", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            if (!string.IsNullOrEmpty(m.name) && m.name.IndexOf("PaveSpike", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }

        internal static WeaponMount EnsurePaveSpikePodMount(Encyclopedia enc)
        {
            if (CachedPaveSpikeMount != null && CachedPaveSpikeMount.prefab != null)
                return CachedPaveSpikeMount;

            try
            {
                var allMounts = new List<WeaponMount>();
                if (enc != null && enc.weaponMounts != null)
                    allMounts.AddRange(enc.weaponMounts.Where(m => m != null));
                try
                {
                    foreach (var m in Resources.FindObjectsOfTypeAll<WeaponMount>())
                        if (m != null && !allMounts.Contains(m)) allMounts.Add(m);
                }
                catch { }

                var existing = allMounts.FirstOrDefault(IsPaveSpikeMount);
                if (existing != null && existing.prefab != null)
                {
                    CachedPaveSpikeMount = existing;
                    return existing;
                }

                // Clone a clean base WeaponMount + WeaponInfo template (prefer an external single missile/pod mount)
                WeaponMount srcMount = allMounts.FirstOrDefault(m => m != null && m.info != null && !m.missileBay && !m.turret && !m.Cargo && !m.Troops && m.ammo == 1)
                    ?? allMounts.FirstOrDefault(m => m != null && m.info != null);
                if (srcMount == null)
                {
                    Plugin.Log.LogWarning("[Pave Spike] Could not find template WeaponMount to clone.");
                    return null;
                }

                // Create pure passive pod prefab (zero Weapon components -> never clogs weapon cycle or fires!)
                GameObject podRoot = new GameObject(PaveSpikeJsonKey + "_Prefab");
                if (prefabHolder != null)
                    podRoot.transform.SetParent(prefabHolder.transform, false);
                podRoot.SetActive(false);

                BuildPaveSpike3DVisuals(podRoot.transform, podRoot.layer);

                // Vanilla WeaponMount prefabs must NOT carry a nested Mirage NetworkIdentity
                foreach (var nid in podRoot.GetComponentsInChildren<NetworkIdentity>(true))
                    if (nid != null) UnityEngine.Object.DestroyImmediate(nid);

                WeaponInfo podInfo = UnityEngine.Object.Instantiate(srcMount.info);
                podInfo.name = "AN_ASQ153_PaveSpike_Info";
                podInfo.weaponName = PaveSpikeMountName;
                podInfo.shortName = "Pave Spike";
                podInfo.description =
                    "Westinghouse AN/ASQ-153 Pave Spike electro-optical TV & laser target designator pod mounted " +
                    "semi-recessed in the forward-left Sparrow belly bay. Boosts laser designation range to 22 km " +
                    "(8 simultaneous lased targets), slews its nose optical eyeball turret onto locked targets, and " +
                    "provides an unobstructed lower-nose targeting camera.";
                podInfo.gun = false;
                podInfo.bomb = false;
                podInfo.glideBomb = false;
                podInfo.missile = false;
                podInfo.nuclear = false;
                podInfo.jammer = false;
                podInfo.energy = false;
                podInfo.laserGuided = false;
                podInfo.cargo = false;
                podInfo.troops = false;
                podInfo.sling = false;
                podInfo.hideInDisplay = true;
                podInfo.costPerRound = 0f;
                podInfo.massPerRound = 0f;

                WeaponMount newMount = UnityEngine.Object.Instantiate(srcMount);
                newMount.name = PaveSpikeJsonKey;
                newMount.mountName = PaveSpikeMountName;
                newMount.jsonKey = PaveSpikeJsonKey;
                newMount.info = podInfo;
                newMount.ammo = 1;
                Traverse.Create(newMount).Field("disabled").SetValue(false);
                Traverse.Create(newMount).Field("isEventContent").SetValue(false);
                newMount.emptyMass = 190f; // Authentic 420 lb AN/ASQ-153 pod mass
                newMount.mass = 190f;
                newMount.emptyDrag = 0.032f;
                newMount.drag = 0.032f;
                newMount.emptyCost = 0.45f;
                newMount.tailHook = false;
                newMount.missileBay = false;
                newMount.turret = false;
                newMount.radar = false;
                newMount.countermeasure = false;
                newMount.colorable = false;
                newMount.Cargo = false;
                newMount.Troops = false;
                newMount.GunAmmo = false;
                newMount.prefab = podRoot;

                if (enc != null && enc.weaponMounts != null && !enc.weaponMounts.Contains(newMount))
                {
                    enc.weaponMounts.Add(newMount);
                }

                CachedPaveSpikeMount = newMount;
                Plugin.Log.LogInfo($"[Pave Spike] Registered {PaveSpikeMountName} ({PaveSpikeJsonKey}, mass={newMount.mass:F0}kg).");
                return newMount;
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[Pave Spike] Failed to create mount: " + ex);
                return null;
            }
        }

        // =========================================================================
        // 1B. F-4G WILD WEASEL V AN/APR-38 NOSE-CHIN JAMMER (REPLACES M61A1 VULCAN)
        // =========================================================================
        internal const string F4GJammerJsonKey = "F4G_APR38_ChinJammer";
        internal const string F4GJammerMountName = "AN/APR-38 Wild Weasel Jammer (F-4G)";

        private static WeaponMount CachedF4GJammerMount;

        internal static bool IsF4GChinJammerMount(WeaponMount m)
        {
            if (m == null) return false;
            if (string.Equals(m.jsonKey, F4GJammerJsonKey, StringComparison.OrdinalIgnoreCase)) return true;
            if (!string.IsNullOrEmpty(m.name) && m.name.IndexOf("F4G_APR38", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            if (!string.IsNullOrEmpty(m.mountName) && m.mountName.IndexOf("APR-38", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }

        internal static WeaponMount EnsureF4GChinJammerMount(Encyclopedia enc)
        {
            if (CachedF4GJammerMount != null && CachedF4GJammerMount.prefab != null)
                return CachedF4GJammerMount;

            try
            {
                var allMounts = new List<WeaponMount>();
                if (enc != null && enc.weaponMounts != null)
                    allMounts.AddRange(enc.weaponMounts.Where(m => m != null));
                try
                {
                    foreach (var m in Resources.FindObjectsOfTypeAll<WeaponMount>())
                        if (m != null && !allMounts.Contains(m)) allMounts.Add(m);
                }
                catch { }

                var existing = allMounts.FirstOrDefault(IsF4GChinJammerMount);
                if (existing != null && existing.prefab != null)
                {
                    CachedF4GJammerMount = existing;
                    return existing;
                }

                // Locate vanilla Medusa offensive directional JammingPod1 (contains JammingPod Weapon component)
                WeaponMount srcMount =
                    allMounts.FirstOrDefault(m =>
                        m != null && m.prefab != null &&
                        string.Equals(m.jsonKey, "JammingPod1", StringComparison.OrdinalIgnoreCase) &&
                        m.prefab.GetComponentInChildren<JammingPod>(true) != null)
                    ?? allMounts.FirstOrDefault(m =>
                        m != null && m.prefab != null &&
                        m.info != null && m.info.jammer &&
                        m.prefab.GetComponentInChildren<JammingPod>(true) != null)
                    ?? allMounts.FirstOrDefault(m =>
                        m != null && m.prefab != null &&
                        m.prefab.GetComponentInChildren<JammingPod>(true) != null);

                if (srcMount == null || srcMount.prefab == null)
                {
                    Plugin.Log.LogWarning("[F-4G Jammer] Could not find vanilla JammingPod1 WeaponMount to clone.");
                    return null;
                }

                // Clone donor JammingPod prefab to inherit authentic rangeFalloff curve, audio, & jamming logic
                GameObject jamRoot = UnityEngine.Object.Instantiate(srcMount.prefab);
                jamRoot.name = F4GJammerJsonKey + "_Prefab";
                if (prefabHolder != null)
                    jamRoot.transform.SetParent(prefabHolder.transform, false);
                jamRoot.SetActive(false);

                // Strip external pod AeroPart / colliders / rigidbody so the internal chin suite stays rigid in the nose
                foreach (var col in jamRoot.GetComponentsInChildren<Collider>(true))
                    if (col != null) UnityEngine.Object.DestroyImmediate(col);
                foreach (var ap in jamRoot.GetComponentsInChildren<AeroPart>(true))
                    if (ap != null) UnityEngine.Object.DestroyImmediate(ap);
                foreach (var rb in jamRoot.GetComponentsInChildren<Rigidbody>(true))
                    if (rb != null) UnityEngine.Object.DestroyImmediate(rb);
                foreach (var nid in jamRoot.GetComponentsInChildren<NetworkIdentity>(true))
                    if (nid != null) UnityEngine.Object.DestroyImmediate(nid);

                // Hide donor external pod shell meshes (keep AudioSource / ParticleSystem / LineRenderer / JammingPod intact)
                foreach (var r in jamRoot.GetComponentsInChildren<Renderer>(true))
                {
                    if (r == null || r is ParticleSystemRenderer || r is TrailRenderer || r is LineRenderer)
                        continue;
                    r.enabled = false;
                    r.forceRenderingOff = true;
                }

                // Internal chin bay EW suite — no external pod geometry (housed cleanly inside the F-4's existing chin fairing)

                // Configure clean WeaponInfo for HUD & WeaponSelector
                WeaponInfo jamInfo = srcMount.info != null
                    ? UnityEngine.Object.Instantiate(srcMount.info)
                    : ScriptableObject.CreateInstance<WeaponInfo>();
                jamInfo.name = "F4G_APR38_JammerInfo";
                jamInfo.weaponName = "AN/APR-38 Wild Weasel Jammer";
                jamInfo.shortName = "APR-38";
                jamInfo.description =
                    "F-4G Wild Weasel V nose-chin electronic warfare suite installed in place of the internal " +
                    "M61A1 20mm Vulcan cannon. Directs high-power noise jamming at hostile SAM, ship, and fighter radars — " +
                    "can be fired manually or operated automatically by your rear WSO (Wild Weasel Bear, toggle key ';').";
                jamInfo.jammer = true;
                jamInfo.gun = false;
                jamInfo.bomb = false;
                jamInfo.glideBomb = false;
                jamInfo.missile = false;
                jamInfo.nuclear = false;
                jamInfo.cargo = false;
                jamInfo.troops = false;
                jamInfo.sling = false;
                jamInfo.massPerRound = 0f;
                jamInfo.costPerRound = 0f;

                var jamPod = jamRoot.GetComponentInChildren<JammingPod>(true);
                if (jamPod != null)
                {
                    jamPod.info = jamInfo;
                    jamPod.ammo = 1;
                }

                WeaponMount newMount = UnityEngine.Object.Instantiate(srcMount);
                newMount.name = F4GJammerJsonKey;
                newMount.jsonKey = F4GJammerJsonKey;
                newMount.mountName = F4GJammerMountName;
                newMount.info = jamInfo;
                newMount.ammo = 1;
                Traverse.Create(newMount).Field("disabled").SetValue(false);
                Traverse.Create(newMount).Field("isEventContent").SetValue(false);
                newMount.emptyMass = 260f;
                newMount.mass = 260f;
                newMount.emptyCost = 2.5f;
                newMount.drag = 0.008f;
                newMount.emptyDrag = 0.008f;
                newMount.RCS = 0.04f;
                newMount.emptyRCS = 0.04f;
                newMount.missileBay = false;
                newMount.turret = false;
                newMount.radar = false;
                newMount.tailHook = true;
                newMount.slingloadHook = false;
                newMount.countermeasure = false;
                newMount.colorable = false;
                newMount.Cargo = false;
                newMount.Troops = false;
                newMount.GunAmmo = false;
                newMount.prefab = jamRoot;

                if (enc != null && enc.weaponMounts != null && !enc.weaponMounts.Contains(newMount))
                {
                    enc.weaponMounts.Add(newMount);
                }

                CachedF4GJammerMount = newMount;
                Plugin.Log.LogInfo($"[F-4G Jammer] Registered {F4GJammerMountName} ({F4GJammerJsonKey}, mass={newMount.mass:F0}kg).");
                return newMount;
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[F-4G Jammer] Failed to create mount: " + ex);
                return null;
            }
        }

        // =========================================================================
        // 1C. SUU-23/A EXTERNAL 20MM VULCAN GUN POD (CENTERLINE & INNER WING PYLONS)
        // =========================================================================
        internal const string Suu23GunPodJsonKey = "F4E_SUU23A_GunPod";
        internal const string Suu23GunPodMountName = "SUU-23/A 20mm Vulcan Pod";
        internal const int Suu23AmmoCount = 1200;
        internal const float Suu23FireRateRpm = 6000f;

        private static WeaponMount CachedSuu23GunPodMount;
        private static Texture2D CachedSuu23AlbedoTex;
        private static Texture2D CachedSuu23NormalTex;
        private static Texture2D CachedSuu23PerfAlbedoTex;
        private static Texture2D CachedSuu23PerfNormalTex;

        internal static bool IsSuu23GunPodMount(WeaponMount m)
        {
            if (m == null) return false;
            if (string.Equals(m.jsonKey, Suu23GunPodJsonKey, StringComparison.OrdinalIgnoreCase)) return true;
            if (!string.IsNullOrEmpty(m.name) && m.name.IndexOf("F4E_SUU23A", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            if (!string.IsNullOrEmpty(m.mountName) && m.mountName.IndexOf("SUU-23", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }

        private static void GetOrCreateSuu23Textures(out Texture2D albedo, out Texture2D normalMap)
        {
            if (CachedSuu23AlbedoTex != null && CachedSuu23NormalTex != null)
            {
                albedo = CachedSuu23AlbedoTex;
                normalMap = CachedSuu23NormalTex;
                return;
            }

            // 1024x512 crisp USAF SUU-23/A matte Light Gull Grey PBR texture (matching real pod louvers, seams & red stencil box!)
            const int W = 1024;
            const int H = 512;
            var alb = new Texture2D(W, H, TextureFormat.RGBA32, true, false)
            {
                name = "F4E_Suu23_AlbedoTex",
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Bilinear
            };
            var nrm = new Texture2D(W, H, TextureFormat.RGBA32, true, true)
            {
                name = "F4E_Suu23_NormalTex",
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Bilinear
            };

            var colPx = new Color32[W * H];
            var heightBuf = new float[W * H];

            for (int y = 0; y < H; y++)
            {
                float v = y / (float)H; // 0.75 = port (-X), 0.50 = belly (-Y), 0.25 = starboard (+X), 0/1 = top (+Y)
                for (int x = 0; x < W; x++)
                {
                    float u = x / (float)W; // 0 = front shoulder (+Z = +1.46m), 1 = tail tip (-Z = -2.44m)

                    int hHash = ((x * 73856093) ^ (y * 19349663)) & 0xFF;
                    float grain = (hHash / 255f - 0.5f) * 0.024f;

                    // Authentic uniform matte USAF Light Gull Grey (FS 36440) across the entire pod & tailcone
                    float r = 0.675f + grain;
                    float g = 0.695f + grain;
                    float b = 0.688f + grain;
                    float hVal = 0.50f;

                    // Subtle section-to-section metallic sheet tonal shift
                    if (u > 0.68f) { r += 0.015f; g += 0.014f; b += 0.012f; }      // aft ogive tailcone section
                    else if (u < 0.14f) { r -= 0.018f; g -= 0.018f; b -= 0.016f; } // forward nose transition

                    // Subtle cordite / gun-gas weathering right at the forward edge behind the blast hood
                    if (u < 0.09f)
                    {
                        float soot = Mathf.Pow(1f - u / 0.09f, 1.7f) * 0.11f;
                        r -= soot; g -= soot; b -= soot;
                    }

                    // Authentic SUU-23/A circumferential structural drum splice joints & flush rivet rows
                    // u=0.06 (fwd blast collar), 0.24 (fwd bay), 0.45 (center drum ring), 0.68 (aft tailcone splice)
                    float[] seamUs = { 0.055f, 0.235f, 0.455f, 0.685f };
                    for (int si = 0; si < seamUs.Length; si++)
                    {
                        float du = Mathf.Abs(u - seamUs[si]);
                        if (du < 0.0026f)
                        {
                            float k = 1f - du / 0.0026f;
                            r -= 0.24f * k; g -= 0.24f * k; b -= 0.24f * k;
                            hVal -= 0.34f * k;
                        }
                        else if (Mathf.Abs(du - 0.0075f) < 0.0018f && ((y % 10) < 3))
                        {
                            r -= 0.08f; g -= 0.08f; b -= 0.08f;
                            hVal += 0.14f;
                        }
                    }

                    // Subtle longitudinal access door panel seams along port & starboard flanks
                    float[] seamVs = { 0.15f, 0.35f, 0.65f, 0.85f };
                    for (int vi = 0; vi < seamVs.Length; vi++)
                    {
                        float dv = Mathf.Abs(v - seamVs[vi]);
                        if (dv < 0.0024f && u > 0.06f && u < 0.685f)
                        {
                            float k = 1f - dv / 0.0024f;
                            r -= 0.14f * k; g -= 0.14f * k; b -= 0.14f * k;
                            hVal -= 0.20f * k;
                        }
                    }

                    // 1. Authentic Forward Lower-Flank Vertical Cooling Louver Bank (9 crisp dark slots, both sides!)
                    // Placed right where real SUU-23/A vents sit: u in [0.105..0.195], lower-side v in [0.33..0.44] (stbd) & [0.56..0.67] (port)
                    bool inFwdLouverStbd = (u >= 0.105f && u <= 0.195f && v >= 0.325f && v <= 0.435f);
                    bool inFwdLouverPort = (u >= 0.105f && u <= 0.195f && v >= 0.565f && v <= 0.675f);
                    if (inFwdLouverStbd || inFwdLouverPort)
                    {
                        float localU = (u - 0.105f) / 0.090f; // 0..1 across 9 slots
                        float slotFrac = Mathf.Repeat(localU * 9.0f, 1.0f);
                        if (slotFrac > 0.24f && slotFrac < 0.64f)
                        {
                            // Crisp recessed dark louver opening with slight raised bright lip on leading edge
                            r = 0.14f; g = 0.15f; b = 0.16f;
                            hVal = 0.10f;
                        }
                        else if (slotFrac >= 0.64f && slotFrac < 0.78f)
                        {
                            r += 0.04f; g += 0.04f; b += 0.04f;
                            hVal = 0.62f;
                        }
                    }

                    // 2. Authentic Mid-Lower Secondary Cooling Louver Row (2x4 smaller vertical vents, u in [0.27..0.39])
                    bool inMidLouverStbd = (u >= 0.270f && u <= 0.385f && v >= 0.345f && v <= 0.415f);
                    bool inMidLouverPort = (u >= 0.270f && u <= 0.385f && v >= 0.585f && v <= 0.655f);
                    if (inMidLouverStbd || inMidLouverPort)
                    {
                        float localU = (u - 0.270f) / 0.115f;
                        bool inGap = (localU > 0.44f && localU < 0.56f);
                        if (!inGap)
                        {
                            float slotFrac = Mathf.Repeat(localU * 9.0f, 1.0f);
                            if (slotFrac > 0.28f && slotFrac < 0.64f)
                            {
                                r = 0.15f; g = 0.16f; b = 0.17f;
                                hVal = 0.14f;
                            }
                        }
                    }

                    // 3. Authentic Mid-Body Flush Diagonal Recessed Gas/Drain Port (just aft of center seam, both sides!)
                    float portDiag = (u - 0.478f) * 3.8f + (v - 0.75f) * 1.1f;
                    float stbdDiag = (u - 0.478f) * 3.8f - (v - 0.25f) * 1.1f;
                    bool inPortSlot = (u > 0.464f && u < 0.494f && v > 0.715f && v < 0.785f && Mathf.Abs(portDiag) < 0.022f);
                    bool inStbdSlot = (u > 0.464f && u < 0.494f && v > 0.215f && v < 0.285f && Mathf.Abs(stbdDiag) < 0.022f);
                    if (inPortSlot || inStbdSlot)
                    {
                        r = 0.10f; g = 0.105f; b = 0.11f;
                        hVal = 0.08f;
                    }

                    // 4. Authentic USAF Red-Bordered White Stencil Warning Box on Forward-Mid Flanks (like real museum/USAF SUU-23/A!)
                    bool inWarnPort = (u >= 0.246f && u <= 0.292f && v >= 0.715f && v <= 0.795f);
                    bool inWarnStbd = (u >= 0.246f && u <= 0.292f && v >= 0.205f && v <= 0.285f);
                    if (inWarnPort || inWarnStbd)
                    {
                        float vc = inWarnPort ? 0.755f : 0.245f;
                        float eu = Mathf.Min(u - 0.246f, 0.292f - u);
                        float ev = Mathf.Min(v - (vc - 0.040f), (vc + 0.040f) - v);
                        if (eu < 0.0045f || ev < 0.0065f)
                        {
                            // Crisp USAF warning red outline
                            r = 0.68f + grain * 0.4f;
                            g = 0.12f + grain * 0.2f;
                            b = 0.10f + grain * 0.2f;
                        }
                        else
                        {
                            // Off-white stencil field
                            r = 0.84f + grain * 0.5f;
                            g = 0.85f + grain * 0.5f;
                            b = 0.83f + grain * 0.5f;
                        }
                    }

                    // Subtle underside grime & oil streak along belly (v ~ 0.50)
                    float bellyDist = Mathf.Abs(v - 0.50f);
                    if (bellyDist < 0.15f)
                    {
                        float dirt = (1f - bellyDist / 0.15f) * 0.065f;
                        r -= dirt; g -= dirt; b -= dirt * 0.9f;
                    }

                    int idx = y * W + x;
                    heightBuf[idx] = hVal;
                    colPx[idx] = new Color32(
                        (byte)Mathf.Clamp(Mathf.RoundToInt(r * 255f), 0, 255),
                        (byte)Mathf.Clamp(Mathf.RoundToInt(g * 255f), 0, 255),
                        (byte)Mathf.Clamp(Mathf.RoundToInt(b * 255f), 0, 255),
                        255);
                }
            }

            var nrmPx = new Color32[W * H];
            for (int y = 0; y < H; y++)
            {
                int ym = (y - 1 + H) % H;
                int yp = (y + 1) % H;
                for (int x = 0; x < W; x++)
                {
                    int xm = (x - 1 + W) % W;
                    int xp = (x + 1) % W;
                    float dx = (heightBuf[y * W + xp] - heightBuf[y * W + xm]) * 2.8f;
                    float dy = (heightBuf[yp * W + x] - heightBuf[ym * W + x]) * 2.8f;
                    Vector3 n = new Vector3(-dx, -dy, 1f).normalized;
                    nrmPx[y * W + x] = new Color32(
                        (byte)Mathf.Clamp(Mathf.RoundToInt((n.x * 0.5f + 0.5f) * 255f), 0, 255),
                        (byte)Mathf.Clamp(Mathf.RoundToInt((n.y * 0.5f + 0.5f) * 255f), 0, 255),
                        (byte)Mathf.Clamp(Mathf.RoundToInt((n.z * 0.5f + 0.5f) * 255f), 0, 255),
                        255);
                }
            }

            alb.SetPixels32(colPx);
            alb.Apply(true, true);
            nrm.SetPixels32(nrmPx);
            nrm.Apply(true, true);

            CachedSuu23AlbedoTex = alb;
            CachedSuu23NormalTex = nrm;
            albedo = alb;
            normalMap = nrm;
        }

        private static void GetOrCreateSuu23PerforatedMuzzleTextures(out Texture2D albedo, out Texture2D normalMap)
        {
            if (CachedSuu23PerfAlbedoTex != null && CachedSuu23PerfNormalTex != null)
            {
                albedo = CachedSuu23PerfAlbedoTex;
                normalMap = CachedSuu23PerfNormalTex;
                return;
            }

            // Authentic SUU-23/A perforated cylindrical rotary muzzle blast diffuser sleeve (staggered circular holes!)
            const int W = 256;
            const int H = 256;
            var alb = new Texture2D(W, H, TextureFormat.RGBA32, true, false)
            {
                name = "F4E_Suu23_PerfAlbedoTex",
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Bilinear
            };
            var nrm = new Texture2D(W, H, TextureFormat.RGBA32, true, true)
            {
                name = "F4E_Suu23_PerfNormalTex",
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Bilinear
            };

            var colPx = new Color32[W * H];
            var hBuf = new float[W * H];

            for (int y = 0; y < H; y++)
            {
                float v = y / (float)H;
                for (int x = 0; x < W; x++)
                {
                    float u = x / (float)W; // axial along muzzle sleeve (0 = front rim, 1 = aft collar)
                    float r = 0.25f, g = 0.26f, b = 0.28f;
                    float hVal = 0.55f;

                    // 4 staggered axial rings x 12 circumferential circular blast perforations (u in 0.14..0.86)
                    if (u > 0.12f && u < 0.88f)
                    {
                        float rowF = (u - 0.12f) / 0.76f * 4.0f;
                        int rowIdx = Mathf.Clamp(Mathf.FloorToInt(rowF), 0, 3);
                        float rowFrac = rowF - rowIdx - 0.5f;
                        float colShift = (rowIdx % 2 == 1) ? 0.5f : 0f;
                        float colF = Mathf.Repeat(v * 12.0f + colShift, 1.0f) - 0.5f;
                        // Aspect-corrected circular blast hole
                        float dist = Mathf.Sqrt((rowFrac * 1.15f) * (rowFrac * 1.15f) + (colF * 1.05f) * (colF * 1.05f));
                        if (dist < 0.28f)
                        {
                            r = 0.035f; g = 0.038f; b = 0.042f;
                            hVal = 0.05f;
                        }
                        else if (dist < 0.35f)
                        {
                            // Chamfered machined hole bevel
                            r = 0.34f; g = 0.35f; b = 0.37f;
                            hVal = 0.38f;
                        }
                    }

                    // Machined solid front & rear clamp bands
                    if (u <= 0.11f || u >= 0.89f)
                    {
                        r = 0.32f; g = 0.33f; b = 0.36f;
                        hVal = 0.68f;
                    }

                    int idx = y * W + x;
                    hBuf[idx] = hVal;
                    colPx[idx] = new Color32(
                        (byte)Mathf.Clamp(Mathf.RoundToInt(r * 255f), 0, 255),
                        (byte)Mathf.Clamp(Mathf.RoundToInt(g * 255f), 0, 255),
                        (byte)Mathf.Clamp(Mathf.RoundToInt(b * 255f), 0, 255),
                        255);
                }
            }

            var nrmPx = new Color32[W * H];
            for (int y = 0; y < H; y++)
            {
                int ym = (y - 1 + H) % H;
                int yp = (y + 1) % H;
                for (int x = 0; x < W; x++)
                {
                    int xm = (x - 1 + W) % W;
                    int xp = (x + 1) % W;
                    float dx = (hBuf[y * W + xp] - hBuf[y * W + xm]) * 3.0f;
                    float dy = (hBuf[yp * W + x] - hBuf[ym * W + x]) * 3.0f;
                    Vector3 n = new Vector3(-dx, -dy, 1f).normalized;
                    nrmPx[y * W + x] = new Color32(
                        (byte)Mathf.Clamp(Mathf.RoundToInt((n.x * 0.5f + 0.5f) * 255f), 0, 255),
                        (byte)Mathf.Clamp(Mathf.RoundToInt((n.y * 0.5f + 0.5f) * 255f), 0, 255),
                        (byte)Mathf.Clamp(Mathf.RoundToInt((n.z * 0.5f + 0.5f) * 255f), 0, 255),
                        255);
                }
            }

            alb.SetPixels32(colPx);
            alb.Apply(true, true);
            nrm.SetPixels32(nrmPx);
            nrm.Apply(true, true);

            CachedSuu23PerfAlbedoTex = alb;
            CachedSuu23PerfNormalTex = nrm;
            albedo = alb;
            normalMap = nrm;
        }

        /// <summary>
        /// Builds the authentic asymmetric sculpted SUU-23/A "duckbill" forward blast hood shell
        /// (outer painted cowl, dark recessed interior lining, or smooth front bevel lip).
        /// </summary>
        private static Mesh BuildSuu23DuckbillMesh(string meshName, bool innerLining, bool frontBevelLip)
        {
            const int segs = 36;
            const int rings = 10;
            const float wallThick = 0.013f;

            Vector3 EvalPoint(float u, float theta, bool inner)
            {
                float rx = -Mathf.Sin(theta);
                float ry = Mathf.Cos(theta);
                float topWeight = 0.5f * (1f + ry); // 1 at top (+Y), 0.5 at sides, 0 at bottom (-Y)
                float hoodProfile = Mathf.Pow(topWeight, 1.38f);

                // Smooth swept front rim: upper duckbill extends to Z=+2.26m, lower blast mouth scoops back to Z=+1.72m!
                float zAft = 1.38f;
                float zFront = Mathf.Lerp(1.72f, 2.26f, hoodProfile);
                float z = Mathf.Lerp(zAft, zFront, u);

                // Smooth aerodynamic neck taper hugging the perforated rotary muzzle diffuser
                float uCurve = Mathf.SmoothStep(0f, 1f, u);
                float rAft = 0.184f;
                float rFront = Mathf.Lerp(0.118f, 0.095f, hoodProfile);
                float r = Mathf.Lerp(rAft, rFront, uCurve);
                if (inner) r = Mathf.Max(0.065f, r - wallThick);

                // Gentle upward arch of the centerline so the duckbill hood caps tightly above the rotary muzzle
                float yCenter = Mathf.Lerp(0.0f, 0.014f, uCurve);
                // Slightly widen the lower-cheek transition for authentic bulbous SUU-23/A blast mouth contour
                float xScale = Mathf.Lerp(1.0f, Mathf.Lerp(1.06f, 0.96f, hoodProfile), uCurve);

                return new Vector3(rx * r * xScale, yCenter + ry * r, z);
            }

            var verts = new List<Vector3>();
            var uvs = new List<Vector2>();
            var tris = new List<int>();
            int stride = segs + 1;

            if (frontBevelLip)
            {
                // Connects outer rim (u=1, outer) -> rounded tip -> inner rim (u=1, inner)
                for (int ri = 0; ri < 3; ri++)
                {
                    for (int s = 0; s <= segs; s++)
                    {
                        float frac = s / (float)segs;
                        float theta = frac * Mathf.PI * 2f;
                        Vector3 pOut = EvalPoint(1f, theta, false);
                        Vector3 pIn = EvalPoint(1f, theta, true);
                        Vector3 p;
                        if (ri == 0) p = pOut;
                        else if (ri == 2) p = pIn;
                        else p = (pOut + pIn) * 0.5f + new Vector3(0f, 0f, 0.008f);
                        verts.Add(p);
                        uvs.Add(new Vector2(ri * 0.5f, frac));
                    }
                }
                for (int ri = 0; ri < 2; ri++)
                {
                    for (int s = 0; s < segs; s++)
                    {
                        int a = ri * stride + s;
                        int b = a + 1;
                        int c = (ri + 1) * stride + s;
                        int d = c + 1;
                        tris.Add(a); tris.Add(b); tris.Add(c);
                        tris.Add(b); tris.Add(d); tris.Add(c);
                    }
                }
            }
            else
            {
                for (int ri = 0; ri <= rings; ri++)
                {
                    float u = ri / (float)rings;
                    for (int s = 0; s <= segs; s++)
                    {
                        float frac = s / (float)segs;
                        float theta = frac * Mathf.PI * 2f;
                        verts.Add(EvalPoint(u, theta, innerLining));
                        uvs.Add(new Vector2(1f - u, 1f - frac));
                    }
                }
                for (int ri = 0; ri < rings; ri++)
                {
                    for (int s = 0; s < segs; s++)
                    {
                        int a = ri * stride + s;
                        int b = a + 1;
                        int c = (ri + 1) * stride + s;
                        int d = c + 1;
                        if (!innerLining)
                        {
                            tris.Add(a); tris.Add(b); tris.Add(c);
                            tris.Add(b); tris.Add(d); tris.Add(c);
                        }
                        else
                        {
                            tris.Add(a); tris.Add(c); tris.Add(b);
                            tris.Add(b); tris.Add(c); tris.Add(d);
                        }
                    }
                }
            }

            var mesh = new Mesh { name = meshName };
            mesh.SetVertices(verts);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(tris, 0, true);
            mesh.RecalculateNormals();
            mesh.RecalculateTangents();
            mesh.RecalculateBounds();
            return mesh;
        }

        private static void BuildSuu23GunPod3DVisuals(Transform podRoot, int layer, out Transform visRootOut, out Transform barrelSpinOut)
        {
            GetOrCreateSuu23Textures(out Texture2D podAlb, out Texture2D podNrm);
            GetOrCreateSuu23PerforatedMuzzleTextures(out Texture2D perfAlb, out Texture2D perfNrm);

            // All material & GameObject names start with "F4E_Suu23_" so ApplyF4Livery never overwrites them!
            Material matBody = CreateColdWarTexturedMat(
                "F4E_Suu23_BodyMat",
                podAlb,
                podNrm,
                Color.white,
                metallic: 0.14f,
                smoothness: 0.32f,
                bumpScale: 1.0f);
            Material matHoodOuter = CreateColdWarLitMat("F4E_Suu23_HoodOuterMat", new Color(0.64f, 0.66f, 0.655f, 1f), 0.18f, 0.34f);
            Material matHoodInner = CreateColdWarLitMat("F4E_Suu23_HoodInnerMat", new Color(0.11f, 0.115f, 0.125f, 1f), 0.45f, 0.28f);
            Material matPylon = CreateColdWarLitMat("F4E_Suu23_PylonMat", new Color(0.62f, 0.64f, 0.635f, 1f), 0.20f, 0.34f);
            Material matTitanium = CreateColdWarLitMat("F4E_Suu23_TitaniumMat", new Color(0.55f, 0.58f, 0.61f, 1f), 0.78f, 0.58f);
            Material matPerfMuzzle = CreateColdWarTexturedMat(
                "F4E_Suu23_PerfMuzzleMat",
                perfAlb,
                perfNrm,
                Color.white,
                metallic: 0.80f,
                smoothness: 0.54f,
                bumpScale: 1.2f);
            Material matBarrelSteel = CreateColdWarLitMat("F4E_Suu23_BarrelSteelMat", new Color(0.18f, 0.19f, 0.21f, 1f), 0.86f, 0.58f);
            Material matDark = CreateColdWarLitMat("F4E_Suu23_DarkMat", new Color(0.05f, 0.055f, 0.062f, 1f), 0.38f, 0.24f);

            // Snug mount 0.295m below hardpoint pivot -> sleek under-pylon fit with full LAU-7 & runway clearance!
            var visRoot = new GameObject("F4E_Suu23_VisualRoot") { layer = layer };
            visRoot.transform.SetParent(podRoot, false);
            visRoot.transform.localPosition = new Vector3(0f, -0.295f, 0f);
            visRoot.transform.localRotation = Quaternion.identity;
            visRootOut = visRoot.transform;

            void AddPart(Transform parent, string name, Mesh mesh, Material mat, Vector3 lpos, Quaternion lrot)
            {
                var go = new GameObject(name) { layer = layer };
                go.transform.SetParent(parent, false);
                go.transform.localPosition = lpos;
                go.transform.localRotation = lrot;
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterial = mat;
                mr.shadowCastingMode = ShadowCastingMode.On;
                mr.receiveShadows = true;
            }

            // 1. Authentic Sleek Long SUU-23/A Cylindrical Fuselage + Pointed Parabolic Ogive Tailcone
            //    Overall length 4.70m (Z = -2.44m .. +2.26m), diameter 0.456m (R = 0.228m) -> true 10.3:1 sleek real SUU-23/A silhouette!
            var bodyProfile = new (float z, float r)[]
            {
                (-2.44f, 0.002f),
                (-2.38f, 0.032f),
                (-2.22f, 0.084f),
                (-2.00f, 0.136f),
                (-1.74f, 0.178f),
                (-1.46f, 0.208f),
                (-1.20f, 0.224f),
                (-1.02f, 0.228f),
                ( 0.86f, 0.228f),
                ( 1.06f, 0.222f),
                ( 1.24f, 0.206f),
                ( 1.38f, 0.184f),
                ( 1.46f, 0.168f),
                ( 1.46f, 0.002f)
            };
            AddPart(visRoot.transform, "F4E_Suu23_MainBody", BuildRevolutionMesh("F4E_Suu23_BodyMesh", bodyProfile, 36), matBody, Vector3.zero, Quaternion.identity);

            // 2. Iconic Asymmetric Sculpted SUU-23/A Upper "Duckbill" Blast Deflector Hood + Dark Recessed Interior Lining + Bevel Lip!
            AddPart(visRoot.transform, "F4E_Suu23_DuckbillOuter", BuildSuu23DuckbillMesh("F4E_Suu23_DuckbillOuterMesh", innerLining: false, frontBevelLip: false), matHoodOuter, Vector3.zero, Quaternion.identity);
            AddPart(visRoot.transform, "F4E_Suu23_DuckbillInner", BuildSuu23DuckbillMesh("F4E_Suu23_DuckbillInnerMesh", innerLining: true, frontBevelLip: false), matHoodInner, Vector3.zero, Quaternion.identity);
            AddPart(visRoot.transform, "F4E_Suu23_DuckbillLip", BuildSuu23DuckbillMesh("F4E_Suu23_DuckbillLipMesh", innerLining: false, frontBevelLip: true), matHoodInner, Vector3.zero, Quaternion.identity);

            // Pitch-black interior receiver bulkhead inside the open lower blast cavity
            AddPart(visRoot.transform, "F4E_Suu23_ReceiverBack", BuildFlatDiscMesh("F4E_Suu23_ReceiverBackMesh", 1.50f, 0.004f, 0.156f, 28, facingPlusZ: true), matDark, Vector3.zero, Quaternion.identity);

            // 3. Authentic Dorsal Forward Ram-Air Cooling Intake Scoop (sits right atop the nose shoulder behind the duckbill!)
            Vector3[] TopScoopRing(float z, float halfW, float yBot, float yTop) => new[]
            {
                new Vector3(-halfW,        yBot, z),
                new Vector3( halfW,        yBot, z),
                new Vector3( halfW * 0.72f, yTop, z),
                new Vector3(-halfW * 0.72f, yTop, z)
            };
            var topScoopSections = new[]
            {
                TopScoopRing(1.02f, 0.030f, 0.210f, 0.222f),
                TopScoopRing(1.24f, 0.072f, 0.190f, 0.244f),
                TopScoopRing(1.50f, 0.078f, 0.160f, 0.236f),
                TopScoopRing(1.56f, 0.076f, 0.155f, 0.230f)
            };
            AddPart(visRoot.transform, "F4E_Suu23_TopCoolingScoop", BuildLoftedPrismMesh("F4E_Suu23_TopScoopMesh", topScoopSections), matHoodOuter, Vector3.zero, Quaternion.identity);

            // Recessed dark scoop throat + center vertical splitter vane inside the dorsal cooling scoop
            var scoopDetailMb = new CockpitMeshBuilder();
            scoopDetailMb.AxisBox(new Vector3(0f, 0.194f, 1.560f), new Vector3(0.118f, 0.052f, 0.014f));
            AddPart(visRoot.transform, "F4E_Suu23_TopScoopThroat", scoopDetailMb.ToMesh("F4E_Suu23_ScoopThroatMesh"), matDark, Vector3.zero, Quaternion.identity);

            var scoopVaneMb = new CockpitMeshBuilder();
            scoopVaneMb.AxisBox(new Vector3(0f, 0.194f, 1.566f), new Vector3(0.010f, 0.052f, 0.022f));
            AddPart(visRoot.transform, "F4E_Suu23_TopScoopVane", scoopVaneMb.ToMesh("F4E_Suu23_ScoopVaneMesh"), matHoodOuter, Vector3.zero, Quaternion.identity);

            // 4. Sleek Long Sculpted F-4 MAU-12 Pylon Adapter Beam & Twin Circular Sway-Brace Pads (matching real F-4 SUU-23/A pylon!)
            Vector3[] PylonRing(float z, float wBot, float wTop, float yBot, float yTop) => new[]
            {
                new Vector3(-wBot, yBot, z),
                new Vector3( wBot, yBot, z),
                new Vector3( wTop, yTop, z),
                new Vector3(-wTop, yTop, z)
            };
            var pylonSections = new[]
            {
                PylonRing(-0.96f, 0.018f, 0.008f, 0.214f, 0.242f),
                PylonRing(-0.62f, 0.048f, 0.036f, 0.214f, 0.318f),
                PylonRing( 0.64f, 0.048f, 0.036f, 0.214f, 0.318f),
                PylonRing( 0.88f, 0.022f, 0.012f, 0.214f, 0.278f)
            };
            AddPart(visRoot.transform, "F4E_Suu23_PylonSaddle", BuildLoftedPrismMesh("F4E_Suu23_SaddleMesh", pylonSections), matPylon, Vector3.zero, Quaternion.identity);

            // Twin suspension lugs + 4 authentic circular sway-brace contact feet clamping onto upper cylinder shoulders
            var hwTitMb = new CockpitMeshBuilder();
            var hwDarkMb = new CockpitMeshBuilder();
            float[] braceZs = { 0.34f, -0.34f };
            for (int bi = 0; bi < braceZs.Length; bi++)
            {
                float bz = braceZs[bi];
                hwTitMb.AxisBox(new Vector3(0f, 0.320f, bz), new Vector3(0.028f, 0.032f, 0.068f)); // suspension lug
                for (int side = -1; side <= 1; side += 2)
                {
                    // Diagonal sway-brace arm + circular contact pad flush on pod upper shoulder
                    hwTitMb.TaperedCylinderBetween(
                        new Vector3(side * 0.038f, 0.276f, bz),
                        new Vector3(side * 0.110f, 0.205f, bz),
                        0.016f, 0.018f, 10);
                    hwDarkMb.CylinderBetween(
                        new Vector3(side * 0.104f, 0.212f, bz),
                        new Vector3(side * 0.122f, 0.194f, bz),
                        0.026f, 12);
                }
            }
            AddPart(visRoot.transform, "F4E_Suu23_HardwareTit", hwTitMb.ToMesh("F4E_Suu23_HWTitMesh"), matTitanium, Vector3.zero, Quaternion.identity);
            AddPart(visRoot.transform, "F4E_Suu23_HardwareDark", hwDarkMb.ToMesh("F4E_Suu23_HWDarkMesh"), matDark, Vector3.zero, Quaternion.identity);

            // 5. Authentic Short Perforated Rotary GAU-4/A Muzzle Blast Diffuser & 6-Bore Front Face (tucked snugly under the duckbill hood!)
            var spinGo = new GameObject("F4E_Suu23_BarrelSpin") { layer = layer };
            spinGo.transform.SetParent(visRoot.transform, false);
            spinGo.transform.localPosition = new Vector3(0f, -0.008f, 1.50f);
            spinGo.transform.localRotation = Quaternion.identity;
            barrelSpinOut = spinGo.transform;

            // Inner 6-barrel cluster & mid-guide ring visible inside the lower scooped blast opening (Z_local = 0.00 .. 0.36 -> Z_pod = 1.50 .. 1.86)
            var barrelsMb = new CockpitMeshBuilder();
            barrelsMb.CylinderBetween(new Vector3(0f, 0f, 0.00f), new Vector3(0f, 0f, 0.68f), 0.019f, 10);
            const float pitchRadius = 0.044f;
            for (int bi = 0; bi < 6; bi++)
            {
                float ang = bi * (Mathf.PI * 2f / 6f);
                float bx = Mathf.Cos(ang) * pitchRadius;
                float by = Mathf.Sin(ang) * pitchRadius;
                barrelsMb.CylinderBetween(new Vector3(bx, by, 0.00f), new Vector3(bx, by, 0.36f), 0.0155f, 8);
            }
            // Inner aft barrel clamp ring
            barrelsMb.CylinderBetween(new Vector3(0f, 0f, 0.18f), new Vector3(0f, 0f, 0.24f), 0.068f, 18);
            AddPart(spinGo.transform, "F4E_Suu23_InnerBarrels", barrelsMb.ToMesh("F4E_Suu23_InnerBarrelsMesh"), matBarrelSteel, Vector3.zero, Quaternion.identity);

            // Iconic perforated cylindrical rotary muzzle blast diffuser drum (Z_local = 0.32 .. 0.70 -> Z_pod = +1.82 .. +2.20m)
            var diffuserProf = new (float z, float r)[]
            {
                (0.32f, 0.064f),
                (0.35f, 0.073f),
                (0.68f, 0.073f),
                (0.70f, 0.070f),
                (0.70f, 0.002f)
            };
            AddPart(spinGo.transform, "F4E_Suu23_MuzzleDiffuser", BuildRevolutionMesh("F4E_Suu23_DiffuserMesh", diffuserProf, 32), matPerfMuzzle, Vector3.zero, Quaternion.identity);

            // Machined 6-bore + center-pin front muzzle face (exact iconic 7-hole rotary front face from real SUU-23/A photos!)
            AddPart(spinGo.transform, "F4E_Suu23_MuzzleFaceDisc", BuildFlatDiscMesh("F4E_Suu23_MuzzleFaceMesh", 0.702f, 0.004f, 0.070f, 28, facingPlusZ: true), matTitanium, Vector3.zero, Quaternion.identity);
            var boresMb = new CockpitMeshBuilder();
            boresMb.CylinderBetween(new Vector3(0f, 0f, 0.698f), new Vector3(0f, 0f, 0.708f), 0.014f, 10); // center drive socket
            for (int bi = 0; bi < 6; bi++)
            {
                float ang = bi * (Mathf.PI * 2f / 6f);
                float bx = Mathf.Cos(ang) * pitchRadius;
                float by = Mathf.Sin(ang) * pitchRadius;
                boresMb.CylinderBetween(new Vector3(bx, by, 0.698f), new Vector3(bx, by, 0.708f), 0.0145f, 10); // 6 crisp 20mm bores!
            }
            AddPart(spinGo.transform, "F4E_Suu23_BarrelBores", boresMb.ToMesh("F4E_Suu23_BoresMesh"), matDark, Vector3.zero, Quaternion.identity);
        }

        // Shared Gun Pod Boresight Alignment & Clean Single-Leader Rotary Audio System
        private static AudioClip CachedRotary20mmStart;
        private static AudioClip CachedRotary20mmSustained;
        private static AudioClip CachedRotary20mmEnd;
        private static AudioClip CachedGpu5Start;
        private static AudioClip CachedGpu5Sustained;
        private static AudioClip CachedGpu5End;
        private static UnityEngine.Audio.AudioMixerGroup CachedRotaryMixerGroup;

        private static void AlignGunPodToBoresight(Transform podRoot, Gun gun, bool stripAnimators)
        {
            if (podRoot == null) return;
            podRoot.localRotation = Quaternion.identity;
            podRoot.localScale = Vector3.one;

            if (stripAnimators)
            {
                foreach (var anim in podRoot.GetComponentsInChildren<Animator>(true))
                    if (anim != null) UnityEngine.Object.DestroyImmediate(anim);
                foreach (var tur in podRoot.GetComponentsInChildren<Turret>(true))
                    if (tur != null) UnityEngine.Object.DestroyImmediate(tur);
            }
            else
            {
                foreach (var anim in podRoot.GetComponentsInChildren<Animator>(true))
                    if (anim != null) anim.enabled = false;
            }

            // Reset localRotation to identity along the entire Gun transform chain inside podRoot!
            // HUDBoresightState reads Gun.transform.forward for the boresight reticle, while Gun.SpawnBullet
            // fires along muzzle.forward; donor pods like gun_30mm_rotary_pod have a downward-canted Gun transform!
            foreach (var g in podRoot.GetComponentsInChildren<Gun>(true))
            {
                if (g == null) continue;
                for (Transform p = g.transform; p != null && p != podRoot; p = p.parent)
                {
                    p.localRotation = Quaternion.identity;
                    p.localScale = Vector3.one;
                }
            }
            if (gun != null)
            {
                for (Transform p = gun.transform; p != null && p != podRoot; p = p.parent)
                {
                    p.localRotation = Quaternion.identity;
                    p.localScale = Vector3.one;
                }
            }
        }

        private static void PrepareRotaryPodAudioOnPrefab(
            Gun gun,
            float targetPitch,
            float baseVolume,
            AudioClip fallbackStart,
            AudioClip fallbackSustained,
            AudioClip fallbackEnd,
            out AudioClip resolvedStart,
            out AudioClip resolvedSustained,
            out AudioClip resolvedEnd)
        {
            resolvedStart = fallbackStart;
            resolvedSustained = fallbackSustained;
            resolvedEnd = fallbackEnd;
            if (gun == null) return;

            var tGun = Traverse.Create(gun);
            var curStart = tGun.Field("fireStart").GetValue<AudioClip>();
            var curSust = tGun.Field("fireSustained").GetValue<AudioClip>();
            var curEnd = tGun.Field("fireEnd").GetValue<AudioClip>();

            if (curSust != null)
            {
                resolvedStart = curStart ?? fallbackStart;
                resolvedSustained = curSust;
                resolvedEnd = curEnd ?? fallbackEnd;
            }
            else
            {
                // Donor was a single-shot per-bullet gun (e.g. gun_12.7mm_pod) — upgrade cleanly to rotary looping mode!
                resolvedStart = fallbackStart;
                resolvedSustained = fallbackSustained;
                resolvedEnd = fallbackEnd;
            }

            tGun.Field("fireStart").SetValue(resolvedStart);
            tGun.Field("fireSustained").SetValue(resolvedSustained);
            tGun.Field("fireEnd").SetValue(resolvedEnd);
            // Clear Mode-A per-shot array so high-RPM rotary pods never spam overlapping PlayOneShot clips per bullet!
            tGun.Field("fireSounds").SetValue(Array.Empty<AudioClip>());
            tGun.Field("pitch").SetValue(targetPitch);
            tGun.Field("startPitch").SetValue(targetPitch * 0.86f);
            tGun.Field("startPitchMultiplier").SetValue(0.86f);
            tGun.Field("modifyPitch").SetValue(true);
            tGun.Field("pitchClimbRate").SetValue(2.6f);
            tGun.Field("pitchVariation").SetValue(0.01f);
            tGun.Field("volume").SetValue(baseVolume);

            // Capture vanilla rotary weapon mixer group before touching AudioSources
            var recoilSrc = tGun.Field("recoilSound").GetValue<AudioSource>();
            var reloadSrc = tGun.Field("reloadSound").GetValue<AudioSource>();
            var onGunSources = gun.gameObject.GetComponents<AudioSource>();
            AudioSource tmpl = null;
            if (onGunSources != null)
            {
                for (int i = 0; i < onGunSources.Length; i++)
                {
                    var a = onGunSources[i];
                    if (a == null) continue;
                    if (a.outputAudioMixerGroup != null && CachedRotaryMixerGroup == null)
                        CachedRotaryMixerGroup = a.outputAudioMixerGroup;
                    if (tmpl == null && a != recoilSrc && a != reloadSrc)
                        tmpl = a;
                }
            }
            if (tmpl == null)
            {
                tmpl = gun.GetComponentsInChildren<AudioSource>(true).FirstOrDefault(a => a != null && a != recoilSrc && a != reloadSrc);
                if (tmpl != null && tmpl.outputAudioMixerGroup != null && CachedRotaryMixerGroup == null)
                    CachedRotaryMixerGroup = tmpl.outputAudioMixerGroup;
            }

            // Strip any recoilSound/reloadSound AudioSources living on gun.gameObject (plus any >2 extra sources)
            // so Gun.Awake()'s GetComponents<AudioSource>() gets EXACTLY 2 dedicated rotary AudioSources ([0] = transient, [1] = loop)
            // and registers BOTH cleanly with Unit.RegisterDopplerSound()!
            if (recoilSrc != null)
            {
                tGun.Field("recoilSound").SetValue(null);
                if (recoilSrc.gameObject == gun.gameObject)
                    UnityEngine.Object.DestroyImmediate(recoilSrc);
                else
                {
                    recoilSrc.Stop();
                    recoilSrc.volume = 0f;
                    recoilSrc.playOnAwake = false;
                }
            }
            if (reloadSrc != null && reloadSrc.gameObject == gun.gameObject)
            {
                tGun.Field("reloadSound").SetValue(null);
                UnityEngine.Object.DestroyImmediate(reloadSrc);
            }

            onGunSources = gun.gameObject.GetComponents<AudioSource>();
            if (onGunSources != null && onGunSources.Length > 2)
            {
                for (int i = 2; i < onGunSources.Length; i++)
                {
                    if (onGunSources[i] != null) UnityEngine.Object.DestroyImmediate(onGunSources[i]);
                }
            }

            onGunSources = gun.gameObject.GetComponents<AudioSource>();
            int curCount = onGunSources != null ? onGunSources.Length : 0;
            while (curCount < 2)
            {
                CreatePodAudioSourceFromTemplate(gun.gameObject, tmpl);
                curCount++;
            }

            onGunSources = gun.gameObject.GetComponents<AudioSource>();
            for (int i = 0; i < onGunSources.Length; i++)
            {
                var src = onGunSources[i];
                if (src == null) continue;
                src.playOnAwake = false;
                src.loop = (i == 1);
                src.clip = (i == 1) ? resolvedSustained : null;
                if (src.outputAudioMixerGroup == null && CachedRotaryMixerGroup != null)
                    src.outputAudioMixerGroup = CachedRotaryMixerGroup;
                src.minDistance = Mathf.Max(src.minDistance, 14f);
                src.maxDistance = Mathf.Max(src.maxDistance, 1400f);
            }

            // Silence any stray child AudioSources on the donor pod hierarchy so nothing leaks duplicate sound
            Transform podRoot = gun.transform.parent != null ? gun.transform.parent : gun.transform;
            foreach (var extra in podRoot.GetComponentsInChildren<AudioSource>(true))
            {
                if (extra == null || extra.gameObject == gun.gameObject) continue;
                extra.Stop();
                extra.volume = 0f;
                extra.playOnAwake = false;
                extra.enabled = false;
            }

            // Attach dedicated F4GunPodAudioTag on prefab (configured & picked up by Patch_Gun_F4PodAudio)
            var audioTag = gun.gameObject.GetComponent<F4GunPodAudioTag>() ?? gun.gameObject.AddComponent<F4GunPodAudioTag>();
            audioTag.Configure(targetPitch, baseVolume, resolvedStart, resolvedSustained, resolvedEnd);

            // Leave sources null on prefab so Gun.Awake() runs cleanly when spawned onto an aircraft hardpoint
            tGun.Field("sources").SetValue(null);
        }

        private static AudioSource CreatePodAudioSourceFromTemplate(GameObject host, AudioSource template)
        {
            var src = host.AddComponent<AudioSource>();
            src.playOnAwake = false;
            src.spatialBlend = 1.0f;
            if (template != null)
            {
                src.outputAudioMixerGroup = template.outputAudioMixerGroup ?? CachedRotaryMixerGroup;
                src.rolloffMode = template.rolloffMode;
                src.minDistance = Mathf.Max(template.minDistance, 14f);
                src.maxDistance = Mathf.Max(template.maxDistance, 1400f);
                src.dopplerLevel = template.dopplerLevel;
                src.spread = template.spread;
                src.priority = template.priority;
            }
            else
            {
                src.outputAudioMixerGroup = CachedRotaryMixerGroup;
                src.rolloffMode = AudioRolloffMode.Logarithmic;
                src.minDistance = 14f;
                src.maxDistance = 1600f;
                src.dopplerLevel = 0.6f;
            }
            return src;
        }

        private static void NormalizeGunPodAudioOnSpawn(
            Gun spawnedGun,
            float baseTargetPitch,
            float baseVolume,
            AudioClip canonicalStart,
            AudioClip canonicalSustained,
            AudioClip canonicalEnd)
        {
            if (spawnedGun == null) return;

            var tG = Traverse.Create(spawnedGun);
            tG.Field("fireSounds").SetValue(Array.Empty<AudioClip>());
            tG.Field("fireStart").SetValue(canonicalStart);
            tG.Field("fireSustained").SetValue(canonicalSustained);
            tG.Field("fireEnd").SetValue(canonicalEnd);
            tG.Field("pitch").SetValue(baseTargetPitch);
            tG.Field("startPitch").SetValue(baseTargetPitch * 0.86f);
            tG.Field("startPitchMultiplier").SetValue(0.86f);
            tG.Field("modifyPitch").SetValue(true);
            tG.Field("pitchClimbRate").SetValue(2.6f);
            tG.Field("pitchVariation").SetValue(0.01f);
            tG.Field("volume").SetValue(baseVolume);

            var srcs = tG.Field("sources").GetValue<AudioSource[]>();
            if (srcs == null || srcs.Length < 2 || srcs[0] == null || srcs[1] == null)
            {
                var existing = spawnedGun.gameObject.GetComponents<AudioSource>();
                AudioSource tmpl = existing != null && existing.Length > 0 ? existing[0] : null;
                while (existing == null || existing.Length < 2)
                {
                    CreatePodAudioSourceFromTemplate(spawnedGun.gameObject, tmpl);
                    existing = spawnedGun.gameObject.GetComponents<AudioSource>();
                }
                srcs = new[] { existing[0], existing[1] };
                tG.Field("sources").SetValue(srcs);
                var unit = tG.Field("attachedUnit").GetValue<Unit>();
                if (unit != null)
                {
                    unit.RegisterDopplerSound(srcs[0]);
                    unit.RegisterDopplerSound(srcs[1]);
                }
            }

            // Do NOT touch spatialBlend/dopplerLevel/mute here — Unit.SetDoppler() & Unit.SetSoundsMuted() manage them!
            // Instead, F4GunPodAudioTag guarantees ONLY ONE leader pod per WeaponStation ever plays audio.
            srcs[0].playOnAwake = false;
            srcs[0].loop = false;
            srcs[0].clip = null;
            if (srcs[0].outputAudioMixerGroup == null && CachedRotaryMixerGroup != null)
                srcs[0].outputAudioMixerGroup = CachedRotaryMixerGroup;

            srcs[1].playOnAwake = false;
            srcs[1].loop = true;
            srcs[1].clip = canonicalSustained;
            if (srcs[1].outputAudioMixerGroup == null && CachedRotaryMixerGroup != null)
                srcs[1].outputAudioMixerGroup = CachedRotaryMixerGroup;

            var recSrc = tG.Field("recoilSound").GetValue<AudioSource>();
            if (recSrc != null)
            {
                recSrc.Stop();
                recSrc.volume = 0f;
                recSrc.enabled = false;
            }

            var audioTag = spawnedGun.gameObject.GetComponent<F4GunPodAudioTag>() ?? spawnedGun.gameObject.AddComponent<F4GunPodAudioTag>();
            audioTag.Configure(baseTargetPitch, baseVolume, canonicalStart, canonicalSustained, canonicalEnd);
        }

        internal static void ConfigureSuu23GunComponent(Gun gun, WeaponInfo podInfo, WeaponMount podMount, Transform visRoot, Transform spinTr, bool isSpawned)
        {
            if (gun == null) return;
            Transform podRoot = visRoot != null ? visRoot.parent : gun.transform;
            AlignGunPodToBoresight(podRoot, gun, stripAnimators: !isSpawned);

            var tGun = Traverse.Create(gun);
            if (podInfo != null) gun.info = podInfo;
            if (podMount != null) tGun.Field("mount").SetValue(podMount);

            tGun.Field("fireRate").SetValue(Suu23FireRateRpm);
            tGun.Field("fireInterval").SetValue(60f / Suu23FireRateRpm);
            tGun.Field("muzzleVelocity").SetValue(1050f);
            tGun.Field("magazineCapacity").SetValue(Suu23AmmoCount);
            tGun.Field("magazines").SetValue(0);
            tGun.Field("maxMagazines").SetValue(0);
            tGun.Field("bulletsLoaded").SetValue(Suu23AmmoCount);
            tGun.Field("bulletSpread").SetValue(0.0055f);
            tGun.Field("ejectionPrefab").SetValue(null); // SUU-23/A uses closed-loop linkless feed (no loose brass FOD!)
            gun.ammo = Suu23AmmoCount;

            if (visRoot != null)
            {
                Transform recoilAnchor = visRoot.Find("F4E_Suu23_RecoilAnchor");
                if (recoilAnchor == null)
                {
                    var recGo = new GameObject("F4E_Suu23_RecoilAnchor") { layer = visRoot.gameObject.layer };
                    recGo.transform.SetParent(visRoot, false);
                    recGo.transform.localPosition = new Vector3(0f, -0.008f, 1.50f);
                    recGo.transform.localRotation = Quaternion.identity;
                    recoilAnchor = recGo.transform;
                }
                tGun.Field("recoilTransform").SetValue(recoilAnchor);
                tGun.Field("recoilTravel").SetValue(0f); // Apply real Gun.recoilImpulse to aircraft rb without shifting pod visuals
            }
            else
            {
                tGun.Field("recoilTransform").SetValue(null);
            }

            if (spinTr != null)
            {
                tGun.Field("spinTransform").SetValue(spinTr);
                tGun.Field("spinRate").SetValue(1800f);
            }

            if (visRoot != null)
            {
                Vector3 muzzleLocal = new Vector3(0f, -0.008f, 2.24f);
                var muzzles = tGun.Field("muzzles").GetValue<Transform[]>();
                if (muzzles != null && muzzles.Length > 0)
                {
                    for (int i = 0; i < muzzles.Length; i++)
                    {
                        var mz = muzzles[i];
                        if (mz == null) continue;
                        mz.SetParent(visRoot, false);
                        mz.localPosition = muzzleLocal;
                        mz.localRotation = Quaternion.identity;
                    }
                }
                else
                {
                    var mzGo = new GameObject("F4E_Suu23_Muzzle") { layer = visRoot.gameObject.layer };
                    mzGo.transform.SetParent(visRoot, false);
                    mzGo.transform.localPosition = muzzleLocal;
                    mzGo.transform.localRotation = Quaternion.identity;
                    tGun.Field("muzzles").SetValue(new[] { mzGo.transform });
                }

                var psArr = tGun.Field("muzzleParticles").GetValue<ParticleSystem[]>();
                if (psArr != null)
                {
                    for (int i = 0; i < psArr.Length; i++)
                    {
                        var ps = psArr[i];
                        if (ps == null) continue;
                        ps.transform.SetParent(visRoot, false);
                        ps.transform.localPosition = muzzleLocal;
                        ps.transform.localRotation = Quaternion.identity;
                    }
                }
            }
        }

        internal static void ConfigureSuu23GunOnSpawn(GameObject spawnedPod)
        {
            if (spawnedPod == null) return;
            Transform visRoot = spawnedPod.transform.Find("F4E_Suu23_VisualRoot");
            Transform spinTr = visRoot != null ? visRoot.Find("F4E_Suu23_BarrelSpin") : null;
            var gun = spawnedPod.GetComponentInChildren<Gun>(true);
            if (gun != null)
            {
                ConfigureSuu23GunComponent(gun, CachedSuu23GunPodMount?.info, CachedSuu23GunPodMount, visRoot, spinTr, isSpawned: true);
                NormalizeGunPodAudioOnSpawn(gun, baseTargetPitch: 1.00f, baseVolume: 0.42f, CachedRotary20mmStart, CachedRotary20mmSustained, CachedRotary20mmEnd);
                var ws = Traverse.Create(gun).Field("weaponStation").GetValue<WeaponStation>();
                if (ws != null)
                {
                    ws.AccountAmmo();
                }
            }
        }

        internal static WeaponMount EnsureSuu23GunPodMount(Encyclopedia enc)
        {
            if (CachedSuu23GunPodMount != null && CachedSuu23GunPodMount.prefab != null)
                return CachedSuu23GunPodMount;

            try
            {
                var allMounts = new List<WeaponMount>();
                if (enc != null && enc.weaponMounts != null)
                    allMounts.AddRange(enc.weaponMounts.Where(m => m != null));
                try
                {
                    foreach (var m in Resources.FindObjectsOfTypeAll<WeaponMount>())
                        if (m != null && !allMounts.Contains(m)) allMounts.Add(m);
                }
                catch { }

                var existing = allMounts.FirstOrDefault(IsSuu23GunPodMount);
                if (existing != null && existing.prefab != null)
                {
                    CachedSuu23GunPodMount = existing;
                    return existing;
                }

                // Locate vanilla 20mm Vulcan cannon mount to inherit authentic 20mm bulletSim, tracers, impact VFX, and BRRRRT audio
                WeaponMount srcMount = allMounts
                    .Where(m => m != null && m.prefab != null && !m.turret && !m.Cargo && !m.Troops && !m.GunAmmo &&
                                m.info != null && m.info.gun && m.prefab.GetComponentInChildren<Gun>(true) != null)
                    .OrderByDescending(m =>
                    {
                        int score = 0;
                        if ((m.mountName != null && m.mountName.IndexOf("20mm", StringComparison.OrdinalIgnoreCase) >= 0) ||
                            (m.info.weaponName != null && m.info.weaponName.IndexOf("20mm", StringComparison.OrdinalIgnoreCase) >= 0) ||
                            (m.jsonKey != null && m.jsonKey.IndexOf("20mm", StringComparison.OrdinalIgnoreCase) >= 0) ||
                            (m.name != null && m.name.IndexOf("20mm", StringComparison.OrdinalIgnoreCase) >= 0))
                        {
                            score += 1000;
                        }
                        if (m.ammo == 750) score += 500;
                        score -= Mathf.Abs(m.ammo - 750);
                        return score;
                    })
                    .FirstOrDefault();

                if (srcMount == null || srcMount.prefab == null)
                {
                    Plugin.Log.LogWarning("[SUU-23/A] Could not find donor 20mm Gun WeaponMount to clone.");
                    return null;
                }

                if (prefabHolder == null)
                {
                    prefabHolder = new GameObject("F4PhantomMod_PrefabHolder");
                    prefabHolder.SetActive(false);
                    UnityEngine.Object.DontDestroyOnLoad(prefabHolder);
                }

                // Instantiate directly under inactive prefabHolder with activeSelf=true (just like vanilla WeaponMount prefabs!)
                // so Gun.Awake() stays dormant on the template, then runs IMMEDIATELY when Hardpoint.SpawnMount instantiates it
                // onto a live aircraft hardpoint (ensuring Gun.sources is allocated before Gun.AttachToHardpoint runs!).
                GameObject podRoot = UnityEngine.Object.Instantiate(srcMount.prefab, prefabHolder.transform);
                podRoot.name = Suu23GunPodJsonKey + "_Prefab";
                podRoot.transform.localPosition = Vector3.zero;
                podRoot.transform.localRotation = Quaternion.identity;
                podRoot.transform.localScale = Vector3.one;
                podRoot.SetActive(true);

                // Strip donor physics colliders/AeroParts/Rigidbodies so the pod rides rigidly on the pylon
                foreach (var col in podRoot.GetComponentsInChildren<Collider>(true))
                    if (col != null) UnityEngine.Object.DestroyImmediate(col);
                foreach (var ap in podRoot.GetComponentsInChildren<AeroPart>(true))
                    if (ap != null) UnityEngine.Object.DestroyImmediate(ap);
                foreach (var rb in podRoot.GetComponentsInChildren<Rigidbody>(true))
                    if (rb != null) UnityEngine.Object.DestroyImmediate(rb);

                // Remove donor opaque mesh renderers/filters while keeping Gun, AudioSources, ParticleSystems & TrailRenderers intact!
                foreach (var mr in podRoot.GetComponentsInChildren<MeshRenderer>(true))
                    if (mr != null) UnityEngine.Object.DestroyImmediate(mr);
                foreach (var smr in podRoot.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                    if (smr != null) UnityEngine.Object.DestroyImmediate(smr);
                foreach (var mf in podRoot.GetComponentsInChildren<MeshFilter>(true))
                    if (mf != null) UnityEngine.Object.DestroyImmediate(mf);

                // Ensure Gun & AudioSource child GameObjects are activeSelf=true so Gun.Awake() & audio never see disabled sources
                foreach (var gComp in podRoot.GetComponentsInChildren<Gun>(true))
                {
                    if (gComp != null)
                    {
                        gComp.enabled = true;
                        for (Transform p = gComp.transform; p != null && p != prefabHolder.transform; p = p.parent)
                            if (!p.gameObject.activeSelf) p.gameObject.SetActive(true);
                    }
                }
                foreach (var au in podRoot.GetComponentsInChildren<AudioSource>(true))
                {
                    if (au != null)
                    {
                        au.enabled = true;
                        for (Transform p = au.transform; p != null && p != prefabHolder.transform; p = p.parent)
                            if (!p.gameObject.activeSelf) p.gameObject.SetActive(true);
                    }
                }

                // Build authentic 3D SUU-23/A Gun Pod + spinning 6-barrel GAU-4/A Vulcan cluster
                BuildSuu23GunPod3DVisuals(podRoot.transform, podRoot.layer, out Transform visRoot, out Transform barrelSpinTr);

                WeaponInfo podInfo = srcMount.info != null
                    ? UnityEngine.Object.Instantiate(srcMount.info)
                    : ScriptableObject.CreateInstance<WeaponInfo>();
                podInfo.hideFlags = HideFlags.DontUnloadUnusedAsset;
                podInfo.name = "F4E_SUU23A_GunPod_Info";
                podInfo.weaponName = Suu23GunPodMountName;
                podInfo.shortName = "SUU-23";
                podInfo.description =
                    "General Electric SUU-23/A external gun pod housing a self-powered GAU-4/A 20mm six-barrel Vulcan " +
                    "rotary cannon (1,200 rounds, 6,000 RPM). Mountable on the Centerline Belly Pylon and Outer Wing " +
                    "Pylons for heavy strafing, dogfighting, and Wild Weasel SEAD loadouts.";
                podInfo.gun = true;
                podInfo.boresight = true;
                podInfo.bomb = false;
                podInfo.glideBomb = false;
                podInfo.missile = false;
                podInfo.nuclear = false;
                podInfo.jammer = false;
                podInfo.energy = false;
                podInfo.cargo = false;
                podInfo.troops = false;
                podInfo.sling = false;
                podInfo.hideInDisplay = false;
                podInfo.fireInterval = 60f / Suu23FireRateRpm;
                podInfo.muzzleVelocity = 1050f;
                podInfo.massPerRound = 0.255f;
                podInfo.costPerRound = 0.0005f;

                WeaponMount newMount = UnityEngine.Object.Instantiate(srcMount);
                newMount.hideFlags = HideFlags.DontUnloadUnusedAsset;
                newMount.name = Suu23GunPodJsonKey;
                newMount.jsonKey = Suu23GunPodJsonKey;
                newMount.mountName = Suu23GunPodMountName;
                newMount.info = podInfo;
                newMount.ammo = Suu23AmmoCount;
                Traverse.Create(newMount).Field("disabled").SetValue(false);
                Traverse.Create(newMount).Field("isEventContent").SetValue(false);
                newMount.emptyMass = 474f; // Real SUU-23/A empty ~1,045 lb + 1,200x 20mm = 780 kg (~1,720 lb loaded)
                newMount.mass = 474f + Suu23AmmoCount * podInfo.massPerRound;
                newMount.emptyCost = 0.60f;
                newMount.emptyDrag = 0.048f;
                newMount.drag = 0.048f;
                newMount.emptyRCS = 0.14f;
                newMount.RCS = 0.14f;
                newMount.tailHook = false;
                newMount.missileBay = false;
                newMount.turret = false;
                newMount.radar = false;
                newMount.countermeasure = false;
                newMount.colorable = false;
                newMount.Cargo = false;
                newMount.Troops = false;
                newMount.GunAmmo = false;
                newMount.prefab = podRoot;

                var gun = podRoot.GetComponentInChildren<Gun>(true);
                if (gun != null)
                {
                    PrepareRotaryPodAudioOnPrefab(
                        gun,
                        targetPitch: 1.00f,
                        baseVolume: 0.42f,
                        fallbackStart: CachedRotary20mmStart,
                        fallbackSustained: CachedRotary20mmSustained,
                        fallbackEnd: CachedRotary20mmEnd,
                        out CachedRotary20mmStart,
                        out CachedRotary20mmSustained,
                        out CachedRotary20mmEnd);
                    ConfigureSuu23GunComponent(gun, podInfo, newMount, visRoot, barrelSpinTr, isSpawned: false);
                }

                Traverse.Create(newMount).Field("disabled").SetValue(false);
                Traverse.Create(newMount).Field("isEventContent").SetValue(false);
                foreach (var nid in podRoot.GetComponentsInChildren<NetworkIdentity>(true))
                    if (nid != null) UnityEngine.Object.DestroyImmediate(nid);

                if (enc != null && enc.weaponMounts != null && !enc.weaponMounts.Contains(newMount))
                {
                    enc.weaponMounts.Add(newMount);
                }

                CachedSuu23GunPodMount = newMount;
                Plugin.Log.LogInfo($"[SUU-23/A] Registered {Suu23GunPodMountName} ({Suu23GunPodJsonKey}, ammo={newMount.ammo}, loadedMass={newMount.mass:F0}kg).");
                return newMount;
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[SUU-23/A] Failed to create gun pod mount: " + ex);
                return null;
            }
        }

        // =========================================================================
        // 1D. GPU-5/A "PAVE CLAW" 30MM 4-BARREL GAU-13/A GUN POD (INNER WING PYLONS ONLY)
        // =========================================================================
        internal const string Gpu5GunPodJsonKey = "F4E_GPU5A_30mm_GunPod";
        internal const string Gpu5GunPodMountName = "GPU-5/A 30mm Gun Pod";
        internal const int Gpu5AmmoCount = 353;
        internal const float Gpu5FireRateRpm = 2400f;

        private static WeaponMount CachedGpu5GunPodMount;
        private static Texture2D CachedGpu5AlbedoTex;
        private static Texture2D CachedGpu5NormalTex;

        internal static bool IsGpu5GunPodMount(WeaponMount m)
        {
            if (m == null) return false;
            if (string.Equals(m.jsonKey, Gpu5GunPodJsonKey, StringComparison.OrdinalIgnoreCase)) return true;
            if (!string.IsNullOrEmpty(m.name) && m.name.IndexOf("F4E_GPU5A", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            if (!string.IsNullOrEmpty(m.mountName) && m.mountName.IndexOf("GPU-5", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }

        private static void DrawGpu5BlockGlyph(Color32[] px, int W, int H, char ch, int px0, int py0, int scaleX, int scaleY, Color32 col, bool mirrorX)
        {
            // Compact crisp 5x7 pixel font for authentic "GPU-5/A 30MM GUN POD" flank stencil
            string[] rows;
            switch (char.ToUpperInvariant(ch))
            {
                case 'G': rows = new[] { "01110", "10001", "10000", "10111", "10001", "10001", "01110" }; break;
                case 'P': rows = new[] { "11110", "10001", "10001", "11110", "10000", "10000", "10000" }; break;
                case 'U': rows = new[] { "10001", "10001", "10001", "10001", "10001", "10001", "01110" }; break;
                case '-': rows = new[] { "00000", "00000", "00000", "11111", "00000", "00000", "00000" }; break;
                case '5': rows = new[] { "11111", "10000", "11110", "00001", "00001", "10001", "01110" }; break;
                case '/': rows = new[] { "00001", "00010", "00010", "00100", "01000", "01000", "10000" }; break;
                case 'A': rows = new[] { "01110", "10001", "10001", "11111", "10001", "10001", "10001" }; break;
                case '3': rows = new[] { "01110", "10001", "00001", "00110", "00001", "10001", "01110" }; break;
                case '0': rows = new[] { "01110", "10011", "10101", "10101", "11001", "10001", "01110" }; break;
                case 'M': rows = new[] { "10001", "11011", "10101", "10101", "10001", "10001", "10001" }; break;
                case 'N': rows = new[] { "10001", "11001", "10101", "10011", "10001", "10001", "10001" }; break;
                case 'O': rows = new[] { "01110", "10001", "10001", "10001", "10001", "10001", "01110" }; break;
                case 'D': rows = new[] { "11110", "10001", "10001", "10001", "10001", "10001", "11110" }; break;
                default: return;
            }

            int absSY = Mathf.Abs(scaleY);
            if (absSY <= 0 || scaleX <= 0) return;

            for (int r = 0; r < 7; r++)
            {
                string row = rows[r];
                for (int c = 0; c < 5; c++)
                {
                    if (row[c] != '1') continue;
                    int gc = mirrorX ? (4 - c) : c;
                    for (int dy = 0; dy < absSY; dy++)
                    {
                        // Top of glyph (r=0) toward higher v on port or lower v on starboard handled via scaleY sign
                        int yy = py0 + (scaleY > 0 ? ((6 - r) * absSY + dy) : (r * absSY + dy));
                        if (yy < 0 || yy >= H) continue;
                        for (int dx = 0; dx < scaleX; dx++)
                        {
                            int xx = px0 + gc * scaleX + dx;
                            if (xx >= 0 && xx < W) px[yy * W + xx] = col;
                        }
                    }
                }
            }
        }

        private static void DrawGpu5TextString(Color32[] px, int W, int H, string text, int startX, int startY, int scaleX, int scaleY, Color32 col, bool reverseU, bool flipV)
        {
            int adv = 6 * scaleX;
            for (int i = 0; i < text.Length; i++)
            {
                int charIdx = reverseU ? (text.Length - 1 - i) : i;
                int x = startX + i * adv;
                DrawGpu5BlockGlyph(px, W, H, text[charIdx], x, startY, scaleX, flipV ? -scaleY : scaleY, col, reverseU);
            }
        }

        private static void GetOrCreateGpu5Textures(out Texture2D albedo, out Texture2D normalMap)
        {
            if (CachedGpu5AlbedoTex != null && CachedGpu5NormalTex != null)
            {
                albedo = CachedGpu5AlbedoTex;
                normalMap = CachedGpu5NormalTex;
                return;
            }

            // 1024x512 authentic USAF Eglin Test GPU-5/A 30mm Gun Pod livery:
            // Gloss/satin white fuselage, bold crimson-red + golden-orange longitudinal stripe flaring over the aft drum,
            // crisp "GPU-5/A 30MM GUN POD" dark-navy stencil lettering on both flanks, and dark belly exhaust vents!
            const int W = 1024;
            const int H = 512;
            var alb = new Texture2D(W, H, TextureFormat.RGBA32, true, false)
            {
                name = "F4E_Gpu5_AlbedoTex",
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Bilinear
            };
            var nrm = new Texture2D(W, H, TextureFormat.RGBA32, true, true)
            {
                name = "F4E_Gpu5_NormalTex",
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Bilinear
            };

            var colPx = new Color32[W * H];
            var hBuf = new float[W * H];

            for (int y = 0; y < H; y++)
            {
                float v = y / (float)H; // 0/1 = top (+Y), 0.75 = port (-X), 0.50 = belly (-Y), 0.25 = starboard (+X)
                // Signed vertical angle around pod: 0 = side midline, +1 = top (+Y), -1 = bottom (-Y)
                float sideDist = Mathf.Abs(v - 0.50f); // 0 at belly, 0.25 at sides, 0.50 at top
                float relSide = sideDist - 0.25f;      // -0.25 at belly, 0 at midline, +0.25 at top

                for (int x = 0; x < W; x++)
                {
                    float u = x / (float)W; // 0 = nose tip (+Z = +2.22m), 1 = aft cap (-Z = -2.02m)

                    int hHash = ((x * 73856093) ^ (y * 19349663)) & 0xFF;
                    float grain = (hHash / 255f - 0.5f) * 0.018f;

                    // Satin USAF White base finish (matching historic GPU-5/A photos!)
                    float r = 0.885f + grain;
                    float g = 0.892f + grain;
                    float b = 0.878f + grain;
                    float hVal = 0.50f;

                    // Iconic crimson-red & golden-orange GPU-5/A side stripe + aft curved sweep!
                    // Forward/mid body (u = 0.04..0.64): horizontal stripe centered around side midline (relSide ~ -0.015 .. +0.045)
                    // Aft body (u = 0.64..0.90): curves boldly UPWARD wrapping over the upper-aft drum just like the photos!
                    float flareT = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((u - 0.62f) / 0.16f));
                    float bandLow = Mathf.Lerp(-0.028f, -0.012f, flareT);
                    float bandHigh = Mathf.Lerp(0.036f, 0.265f, flareT); // sweeps all the way up over the top spine aft!

                    if (u >= 0.035f && u <= 0.905f && relSide >= bandLow && relSide <= bandHigh)
                    {
                        // Outer crimson-red border with inner vibrant golden-orange core (exact Eglin GPU-5/A scheme!)
                        float distLow = relSide - bandLow;
                        float distHigh = bandHigh - relSide;
                        float edgeFadeAft = 0.905f - u;
                        bool inRedEdge = (distLow < 0.014f) || (distHigh < 0.014f && flareT < 0.85f) ||
                                         (u > 0.62f && u < 0.72f && relSide > 0.036f && (relSide - (0.036f + flareT * 0.22f)) > -0.045f) ||
                                         (edgeFadeAft < 0.032f);
                        if (inRedEdge)
                        {
                            // International crimson red-orange
                            r = 0.78f + grain * 0.5f;
                            g = 0.16f + grain * 0.3f;
                            b = 0.09f + grain * 0.3f;
                        }
                        else
                        {
                            // Golden amber-yellow core
                            r = 0.94f + grain * 0.5f;
                            g = 0.58f + grain * 0.4f;
                            b = 0.07f + grain * 0.2f;
                        }
                    }

                    // Dark matte rear step collar & aft dome detailing (u > 0.915)
                    if (u > 0.915f)
                    {
                        r = 0.78f + grain;
                        g = 0.80f + grain;
                        b = 0.79f + grain;
                    }

                    // Circumferential structural splice seams (nose cone join u=0.31, mid drum u=0.63, aft step u=0.84, aft cap u=0.92)
                    float[] seamUs = { 0.312f, 0.628f, 0.838f, 0.922f };
                    for (int si = 0; si < seamUs.Length; si++)
                    {
                        float du = Mathf.Abs(u - seamUs[si]);
                        if (du < 0.0028f)
                        {
                            float k = 1f - du / 0.0028f;
                            r -= 0.28f * k; g -= 0.28f * k; b -= 0.28f * k;
                            hVal -= 0.36f * k;
                        }
                        else if (Mathf.Abs(du - 0.0072f) < 0.0018f && ((y % 11) < 3))
                        {
                            r -= 0.10f; g -= 0.10f; b -= 0.10f;
                            hVal += 0.14f;
                        }
                    }

                    // Longitudinal lower access-door seam lines & quick-release latches (visible in photo 1!)
                    if (u > 0.315f && u < 0.835f)
                    {
                        float[] doorVs = { 0.335f, 0.420f, 0.580f, 0.665f };
                        for (int di = 0; di < doorVs.Length; di++)
                        {
                            float dv = Mathf.Abs(v - doorVs[di]);
                            if (dv < 0.0024f)
                            {
                                float k = 1f - dv / 0.0024f;
                                r -= 0.22f * k; g -= 0.22f * k; b -= 0.22f * k;
                                hVal -= 0.26f * k;
                            }
                        }
                    }

                    // Dark charcoal ventral muzzle-gas & cooling exhaust vents on the underside (visible in photo 1 & photo 2!)
                    bool inFwdBellyVent = (u >= 0.44f && u <= 0.56f && Mathf.Abs(v - 0.50f) < 0.085f);
                    bool inAftBellyVent = (u >= 0.68f && u <= 0.80f && Mathf.Abs(v - 0.50f) < 0.070f);
                    if (inFwdBellyVent || inAftBellyVent)
                    {
                        float slot = Mathf.Repeat(u * 95f, 1.0f);
                        if (slot < 0.62f)
                        {
                            r = 0.09f; g = 0.095f; b = 0.105f;
                            hVal = 0.10f;
                        }
                        else
                        {
                            r = 0.22f; g = 0.23f; b = 0.24f;
                            hVal = 0.48f;
                        }
                    }

                    // Subtle muzzle cordite darkening right around the upper-front muzzle mouth (u < 0.065, top half)
                    if (u < 0.065f && relSide > -0.04f)
                    {
                        float soot = Mathf.Pow(1f - u / 0.065f, 1.5f) * 0.48f;
                        r -= soot; g -= soot; b -= soot;
                    }

                    // Subtle underside grime along belly
                    float bellyDist = Mathf.Abs(v - 0.50f);
                    if (bellyDist < 0.12f && !inFwdBellyVent && !inAftBellyVent)
                    {
                        float dirt = (1f - bellyDist / 0.12f) * 0.055f;
                        r -= dirt; g -= dirt; b -= dirt * 0.9f;
                    }

                    int idx = y * W + x;
                    hBuf[idx] = hVal;
                    colPx[idx] = new Color32(
                        (byte)Mathf.Clamp(Mathf.RoundToInt(r * 255f), 0, 255),
                        (byte)Mathf.Clamp(Mathf.RoundToInt(g * 255f), 0, 255),
                        (byte)Mathf.Clamp(Mathf.RoundToInt(b * 255f), 0, 255),
                        255);
                }
            }

            // Stamp crisp dark-navy "GPU-5/A 30MM GUN POD" stencil lettering onto BOTH white upper flanks (just like Photo 1!)
            // Port side (-X): v in [0.75..0.95] (+Y is increasing v -> upright when flipV=false, left-to-right is increasing u -> reverseU=false)
            // Starboard side (+X): v in [0.05..0.25] (+Y is decreasing v -> upright when flipV=true, left-to-right is decreasing u -> reverseU=true)
            Color32 stencilCol = new Color32(28, 36, 48, 255);
            const string label = "GPU-5/A 30MM GUN POD";
            DrawGpu5TextString(colPx, W, H, label, startX: 356, startY: 416, scaleX: 2, scaleY: 3, col: stencilCol, reverseU: false, flipV: false);
            DrawGpu5TextString(colPx, W, H, label, startX: 356, startY: 75,  scaleX: 2, scaleY: 3, col: stencilCol, reverseU: true,  flipV: true);

            var nrmPx = new Color32[W * H];
            for (int y = 0; y < H; y++)
            {
                int ym = (y - 1 + H) % H;
                int yp = (y + 1) % H;
                for (int x = 0; x < W; x++)
                {
                    int xm = (x - 1 + W) % W;
                    int xp = (x + 1) % W;
                    float dx = (hBuf[y * W + xp] - hBuf[y * W + xm]) * 2.6f;
                    float dy = (hBuf[yp * W + x] - hBuf[ym * W + x]) * 2.6f;
                    Vector3 n = new Vector3(-dx, -dy, 1f).normalized;
                    nrmPx[y * W + x] = new Color32(
                        (byte)Mathf.Clamp(Mathf.RoundToInt((n.x * 0.5f + 0.5f) * 255f), 0, 255),
                        (byte)Mathf.Clamp(Mathf.RoundToInt((n.y * 0.5f + 0.5f) * 255f), 0, 255),
                        (byte)Mathf.Clamp(Mathf.RoundToInt((n.z * 0.5f + 0.5f) * 255f), 0, 255),
                        255);
                }
            }

            alb.SetPixels32(colPx);
            alb.Apply(true, true);
            nrm.SetPixels32(nrmPx);
            nrm.Apply(true, true);

            CachedGpu5AlbedoTex = alb;
            CachedGpu5NormalTex = nrm;
            albedo = alb;
            normalMap = nrm;
        }

        private static void BuildGpu5GunPod3DVisuals(Transform podRoot, int layer, out Transform visRootOut, out Transform barrelSpinOut)
        {
            GetOrCreateGpu5Textures(out Texture2D podAlb, out Texture2D podNrm);

            // All material & GameObject names start with "F4E_Gpu5_" so ApplyF4Livery never overwrites them!
            Material matBody = CreateColdWarTexturedMat(
                "F4E_Gpu5_BodyMat",
                podAlb,
                podNrm,
                Color.white,
                metallic: 0.12f,
                smoothness: 0.46f,
                bumpScale: 1.0f);
            Material matWhiteTrim = CreateColdWarLitMat("F4E_Gpu5_WhiteTrimMat", new Color(0.86f, 0.87f, 0.85f, 1f), 0.14f, 0.44f);
            Material matPylon = CreateColdWarLitMat("F4E_Gpu5_PylonMat", new Color(0.58f, 0.60f, 0.60f, 1f), 0.24f, 0.36f);
            Material matTitanium = CreateColdWarLitMat("F4E_Gpu5_TitaniumMat", new Color(0.54f, 0.57f, 0.60f, 1f), 0.80f, 0.60f);
            Material matGunmetal = CreateColdWarLitMat("F4E_Gpu5_GunmetalMat", new Color(0.16f, 0.17f, 0.19f, 1f), 0.84f, 0.56f);
            Material matDark = CreateColdWarLitMat("F4E_Gpu5_DarkMat", new Color(0.045f, 0.050f, 0.058f, 1f), 0.36f, 0.22f);

            // Heavy inner-wing fit: slung 0.345m below hardpoint pivot -> 5cm clear below LAU-7 missiles & 0.61m above tarmac!
            var visRoot = new GameObject("F4E_Gpu5_VisualRoot") { layer = layer };
            visRoot.transform.SetParent(podRoot, false);
            visRoot.transform.localPosition = new Vector3(0f, -0.345f, 0f);
            visRoot.transform.localRotation = Quaternion.identity;
            visRootOut = visRoot.transform;

            void AddPart(Transform parent, string name, Mesh mesh, Material mat, Vector3 lpos, Quaternion lrot)
            {
                var go = new GameObject(name) { layer = layer };
                go.transform.SetParent(parent, false);
                go.transform.localPosition = lpos;
                go.transform.localRotation = lrot;
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterial = mat;
                mr.shadowCastingMode = ShadowCastingMode.On;
                mr.receiveShadows = true;
            }

            // 1. Authentic Chunky Bullet-Nosed GPU-5/A Pod Body + Stepped Rear Drum Collar (Z = -2.02m .. +2.22m, R = 0.275m)
            var bodyProfile = new (float z, float r)[]
            {
                (-2.02f, 0.002f),
                (-1.98f, 0.115f),
                (-1.90f, 0.198f),
                (-1.82f, 0.228f),
                (-1.56f, 0.236f), // stepped aft cylindrical collar (signature GPU-5/A rear profile!)
                (-1.46f, 0.264f),
                (-1.32f, 0.275f),
                ( 0.88f, 0.275f), // thick main helical 30mm drum housing
                ( 1.12f, 0.268f),
                ( 1.38f, 0.246f),
                ( 1.64f, 0.208f),
                ( 1.88f, 0.156f),
                ( 2.08f, 0.094f),
                ( 2.18f, 0.048f),
                ( 2.22f, 0.016f),
                ( 2.22f, 0.002f)
            };
            AddPart(visRoot.transform, "F4E_Gpu5_MainBody", BuildRevolutionMesh("F4E_Gpu5_BodyMesh", bodyProfile, 36), matBody, Vector3.zero, Quaternion.identity);

            // 2. Iconic Upper-Nose Recessed Muzzle Blast Aperture & Shroud (Photo 1 & Photo 3 top-center dark muzzle port!)
            var muzzleShroudProfile = new (float z, float r)[]
            {
                (1.94f, 0.056f),
                (2.04f, 0.064f),
                (2.16f, 0.064f),
                (2.19f, 0.056f),
                (2.19f, 0.046f),
                (1.98f, 0.046f)
            };
            AddPart(visRoot.transform, "F4E_Gpu5_MuzzleHood", BuildRevolutionMesh("F4E_Gpu5_MuzzleHoodMesh", muzzleShroudProfile, 24), matGunmetal, new Vector3(0f, 0.054f, 0f), Quaternion.identity);
            AddPart(visRoot.transform, "F4E_Gpu5_MuzzleCavity", BuildFlatDiscMesh("F4E_Gpu5_MuzzleCavityMesh", 2.02f, 0.003f, 0.052f, 20, facingPlusZ: true), matDark, new Vector3(0f, 0.054f, 0f), Quaternion.identity);

            // 3. Iconic Twin Lower-Cheek Cooling Intake Scoops (Photo 3 head-on "face" ports on lower-left & lower-right nose!)
            for (int side = -1; side <= 1; side += 2)
            {
                var cheekOuterMb = new CockpitMeshBuilder();
                var cheekMouthMb = new CockpitMeshBuilder();
                Vector3 scoopPos = new Vector3(side * 0.112f, -0.102f, 1.78f);
                // Sculpted metallic/white intake fairing lip hugging the lower nose curve
                cheekOuterMb.TaperedCylinderBetween(
                    new Vector3(side * 0.128f, -0.118f, 1.60f),
                    new Vector3(side * 0.106f, -0.096f, 1.88f),
                    0.048f, 0.040f, 12);
                // Deep pitch-black angled intake aperture (clearly visible from front & 3/4 views just like Photo 3!)
                cheekMouthMb.CylinderBetween(
                    new Vector3(side * 0.108f, -0.098f, 1.84f),
                    new Vector3(side * 0.104f, -0.094f, 1.895f),
                    0.034f, 12);
                AddPart(visRoot.transform, side < 0 ? "F4E_Gpu5_CheekScoopL" : "F4E_Gpu5_CheekScoopR", cheekOuterMb.ToMesh("F4E_Gpu5_CheekOutMesh_" + side), matWhiteTrim, Vector3.zero, Quaternion.identity);
                AddPart(visRoot.transform, side < 0 ? "F4E_Gpu5_CheekMouthL" : "F4E_Gpu5_CheekMouthR", cheekMouthMb.ToMesh("F4E_Gpu5_CheekInMesh_" + side), matDark, Vector3.zero, Quaternion.identity);
                _ = scoopPos;
            }

            // 4. Lower-Front Nose Chin Ram Scoop (Photo 1 lower nose metallic vent!)
            var chinScoopMb = new CockpitMeshBuilder();
            chinScoopMb.AxisBox(new Vector3(0f, -0.072f, 1.98f), new Vector3(0.096f, 0.044f, 0.22f));
            AddPart(visRoot.transform, "F4E_Gpu5_ChinVent", chinScoopMb.ToMesh("F4E_Gpu5_ChinVentMesh"), matTitanium, Vector3.zero, Quaternion.identity);
            var chinMouthMb = new CockpitMeshBuilder();
            chinMouthMb.AxisBox(new Vector3(0f, -0.076f, 2.092f), new Vector3(0.080f, 0.030f, 0.014f));
            AddPart(visRoot.transform, "F4E_Gpu5_ChinMouth", chinMouthMb.ToMesh("F4E_Gpu5_ChinMouthMesh"), matDark, Vector3.zero, Quaternion.identity);

            // 5. Heavy Dorsal MAU-12 Suspension Pylon Saddle, Twin Forged Lugs & 4 Sway-Brace Pads (Photo 1 & Photo 2!)
            Vector3[] SaddleRing(float z, float wBot, float wTop, float yBot, float yTop) => new[]
            {
                new Vector3(-wBot, yBot, z),
                new Vector3( wBot, yBot, z),
                new Vector3( wTop, yTop, z),
                new Vector3(-wTop, yTop, z)
            };
            var saddleSections = new[]
            {
                SaddleRing(-0.92f, 0.032f, 0.016f, 0.258f, 0.288f),
                SaddleRing(-0.62f, 0.068f, 0.052f, 0.258f, 0.362f),
                SaddleRing( 0.62f, 0.068f, 0.052f, 0.258f, 0.362f),
                SaddleRing( 0.92f, 0.032f, 0.016f, 0.258f, 0.288f)
            };
            AddPart(visRoot.transform, "F4E_Gpu5_PylonSaddle", BuildLoftedPrismMesh("F4E_Gpu5_SaddleMesh", saddleSections), matPylon, Vector3.zero, Quaternion.identity);

            var hwTitMb = new CockpitMeshBuilder();
            var hwDarkMb = new CockpitMeshBuilder();
            float[] lugZs = { 0.38f, -0.38f };
            for (int li = 0; li < lugZs.Length; li++)
            {
                float lz = lugZs[li];
                hwDarkMb.AxisBox(new Vector3(0f, 0.368f, lz), new Vector3(0.036f, 0.038f, 0.080f));
                for (int side = -1; side <= 1; side += 2)
                {
                    hwTitMb.TaperedCylinderBetween(
                        new Vector3(side * 0.052f, 0.322f, lz),
                        new Vector3(side * 0.132f, 0.246f, lz),
                        0.018f, 0.020f, 10);
                    hwDarkMb.CylinderBetween(
                        new Vector3(side * 0.124f, 0.254f, lz),
                        new Vector3(side * 0.144f, 0.236f, lz),
                        0.028f, 12);
                }
            }
            // Twin machined rear tie-down / hoist rings on aft collar
            hwDarkMb.AxisBox(new Vector3(0f, 0.238f, -1.68f), new Vector3(0.042f, 0.026f, 0.14f));
            AddPart(visRoot.transform, "F4E_Gpu5_HardwareTit", hwTitMb.ToMesh("F4E_Gpu5_HWTitMesh"), matTitanium, Vector3.zero, Quaternion.identity);
            AddPart(visRoot.transform, "F4E_Gpu5_HardwareDark", hwDarkMb.ToMesh("F4E_Gpu5_HWDarkMesh"), matDark, Vector3.zero, Quaternion.identity);

            // 6. Spinning 4-Barrel GAU-13/A 30mm Heavy Gatling Cluster (tucked cleanly inside the upper-nose blast port!)
            var spinGo = new GameObject("F4E_Gpu5_BarrelSpin") { layer = layer };
            spinGo.transform.SetParent(visRoot.transform, false);
            spinGo.transform.localPosition = new Vector3(0f, 0.054f, 1.98f);
            spinGo.transform.localRotation = Quaternion.identity;
            barrelSpinOut = spinGo.transform;

            var barrelsMb = new CockpitMeshBuilder();
            var boresMb = new CockpitMeshBuilder();
            // Heavy central shaft + 4 thick 30mm GAU-13/A barrels arranged at 90-degree intervals!
            barrelsMb.CylinderBetween(new Vector3(0f, 0f, 0.00f), new Vector3(0f, 0f, 0.24f), 0.016f, 10);
            const float pitchR30 = 0.032f;
            for (int bi = 0; bi < 4; bi++)
            {
                float ang = (bi * 90f + 45f) * Mathf.Deg2Rad;
                float bx = Mathf.Cos(ang) * pitchR30;
                float by = Mathf.Sin(ang) * pitchR30;
                barrelsMb.TaperedCylinderBetween(new Vector3(bx, by, 0.00f), new Vector3(bx, by, 0.255f), 0.0175f, 0.0160f, 10);
                boresMb.CylinderBetween(new Vector3(bx, by, 0.246f), new Vector3(bx, by, 0.259f), 0.0125f, 8);
            }
            // Heavy front barrel clamp ring
            barrelsMb.CylinderBetween(new Vector3(0f, 0f, 0.18f), new Vector3(0f, 0f, 0.225f), 0.052f, 18);
            AddPart(spinGo.transform, "F4E_Gpu5_Barrels", barrelsMb.ToMesh("F4E_Gpu5_BarrelsMesh"), matGunmetal, Vector3.zero, Quaternion.identity);
            AddPart(spinGo.transform, "F4E_Gpu5_BarrelBores", boresMb.ToMesh("F4E_Gpu5_BoresMesh"), matDark, Vector3.zero, Quaternion.identity);
        }

        internal static void ConfigureGpu5GunComponent(Gun gun, WeaponInfo podInfo, WeaponMount podMount, Transform visRoot, Transform spinTr, bool isSpawned)
        {
            if (gun == null) return;
            Transform podRoot = visRoot != null ? visRoot.parent : gun.transform;
            AlignGunPodToBoresight(podRoot, gun, stripAnimators: !isSpawned);

            var tGun = Traverse.Create(gun);
            if (podInfo != null) gun.info = podInfo;
            if (podMount != null) tGun.Field("mount").SetValue(podMount);

            tGun.Field("fireRate").SetValue(Gpu5FireRateRpm);
            tGun.Field("fireInterval").SetValue(60f / Gpu5FireRateRpm);
            tGun.Field("muzzleVelocity").SetValue(1010f);
            tGun.Field("magazineCapacity").SetValue(Gpu5AmmoCount);
            tGun.Field("magazines").SetValue(0);
            tGun.Field("maxMagazines").SetValue(0);
            tGun.Field("bulletsLoaded").SetValue(Gpu5AmmoCount);
            tGun.Field("bulletSpread").SetValue(0.0045f);
            tGun.Field("ejectionPrefab").SetValue(null); // GPU-5/A retains spent 30mm brass inside closed helical drum!
            gun.ammo = Gpu5AmmoCount;

            if (visRoot != null)
            {
                Transform recoilAnchor = visRoot.Find("F4E_Gpu5_RecoilAnchor");
                if (recoilAnchor == null)
                {
                    var recGo = new GameObject("F4E_Gpu5_RecoilAnchor") { layer = visRoot.gameObject.layer };
                    recGo.transform.SetParent(visRoot, false);
                    recGo.transform.localPosition = new Vector3(0f, 0.054f, 1.98f);
                    recGo.transform.localRotation = Quaternion.identity;
                    recoilAnchor = recGo.transform;
                }
                tGun.Field("recoilTransform").SetValue(recoilAnchor);
                tGun.Field("recoilTravel").SetValue(0f);
            }
            else
            {
                tGun.Field("recoilTransform").SetValue(null);
            }

            if (spinTr != null)
            {
                tGun.Field("spinTransform").SetValue(spinTr);
                tGun.Field("spinRate").SetValue(1200f); // Authentic 4-barrel 2,400 RPM = 600 rev/min visual spin
            }

            if (visRoot != null)
            {
                Vector3 muzzleLocal = new Vector3(0f, 0.054f, 2.26f);
                var muzzles = tGun.Field("muzzles").GetValue<Transform[]>();
                if (muzzles != null && muzzles.Length > 0)
                {
                    for (int i = 0; i < muzzles.Length; i++)
                    {
                        var mz = muzzles[i];
                        if (mz == null) continue;
                        mz.SetParent(visRoot, false);
                        mz.localPosition = muzzleLocal;
                        mz.localRotation = Quaternion.identity;
                    }
                }
                else
                {
                    var mzGo = new GameObject("F4E_Gpu5_Muzzle") { layer = visRoot.gameObject.layer };
                    mzGo.transform.SetParent(visRoot, false);
                    mzGo.transform.localPosition = muzzleLocal;
                    mzGo.transform.localRotation = Quaternion.identity;
                    tGun.Field("muzzles").SetValue(new[] { mzGo.transform });
                }

                var psArr = tGun.Field("muzzleParticles").GetValue<ParticleSystem[]>();
                if (psArr != null)
                {
                    for (int i = 0; i < psArr.Length; i++)
                    {
                        var ps = psArr[i];
                        if (ps == null) continue;
                        ps.transform.SetParent(visRoot, false);
                        ps.transform.localPosition = muzzleLocal;
                        ps.transform.localRotation = Quaternion.identity;
                    }
                }
            }
        }

        internal static void ConfigureGpu5GunOnSpawn(GameObject spawnedPod)
        {
            if (spawnedPod == null) return;
            Transform visRoot = spawnedPod.transform.Find("F4E_Gpu5_VisualRoot");
            Transform spinTr = visRoot != null ? visRoot.Find("F4E_Gpu5_BarrelSpin") : null;
            var gun = spawnedPod.GetComponentInChildren<Gun>(true);
            if (gun != null)
            {
                ConfigureGpu5GunComponent(gun, CachedGpu5GunPodMount?.info, CachedGpu5GunPodMount, visRoot, spinTr, isSpawned: true);
                bool hasNative30mmLoop = CachedGpu5Sustained != null && CachedGpu5Sustained != CachedRotary20mmSustained;
                NormalizeGunPodAudioOnSpawn(
                    gun,
                    baseTargetPitch: hasNative30mmLoop ? 0.96f : 0.74f,
                    baseVolume: 0.46f,
                    CachedGpu5Start ?? CachedRotary20mmStart,
                    CachedGpu5Sustained ?? CachedRotary20mmSustained,
                    CachedGpu5End ?? CachedRotary20mmEnd);
                var ws = Traverse.Create(gun).Field("weaponStation").GetValue<WeaponStation>();
                if (ws != null)
                {
                    ws.AccountAmmo();
                }
            }
        }

        private static Gun FindVanilla30mmRotaryDonorGun(Encyclopedia enc)
        {
            try
            {
                if (enc != null && enc.aircraft != null)
                {
                    for (int i = 0; i < enc.aircraft.Count; i++)
                    {
                        var acDef = enc.aircraft[i];
                        if (acDef == null || acDef.unitPrefab == null) continue;
                        var guns = acDef.unitPrefab.GetComponentsInChildren<Gun>(true);
                        for (int g = 0; g < guns.Length; g++)
                        {
                            var gn = guns[g];
                            if (gn == null || gn.info == null) continue;
                            string wn = gn.info.weaponName ?? "";
                            string nm = gn.name ?? "";
                            if (wn.IndexOf("30mm", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                nm.IndexOf("30mm", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                wn.IndexOf("GAU", StringComparison.OrdinalIgnoreCase) >= 0)
                            {
                                return gn;
                            }
                        }
                    }
                }
            }
            catch { }
            return null;
        }

        internal static WeaponMount EnsureGpu5GunPodMount(Encyclopedia enc)
        {
            if (CachedGpu5GunPodMount != null && CachedGpu5GunPodMount.prefab != null)
                return CachedGpu5GunPodMount;

            try
            {
                var allMounts = new List<WeaponMount>();
                if (enc != null && enc.weaponMounts != null)
                    allMounts.AddRange(enc.weaponMounts.Where(m => m != null));
                try
                {
                    foreach (var m in Resources.FindObjectsOfTypeAll<WeaponMount>())
                        if (m != null && !allMounts.Contains(m)) allMounts.Add(m);
                }
                catch { }

                var existing = allMounts.FirstOrDefault(IsGpu5GunPodMount);
                if (existing != null && existing.prefab != null)
                {
                    CachedGpu5GunPodMount = existing;
                    return existing;
                }

                // Prefer vanilla non-turret 30mm rotary cannon mount (e.g. A-19 Brawler 30mm) for authentic 30mm BRRRRT & armor-piercing VFX;
                // fall back gracefully to 25mm/20mm mount + harvested 30mm Gun audio/ballistics if 30mm is built-in!
                WeaponMount srcMount = allMounts
                    .Where(m => m != null && m.prefab != null && !m.turret && !m.Cargo && !m.Troops && !m.GunAmmo &&
                                !IsSuu23GunPodMount(m) &&
                                m.info != null && m.info.gun && m.prefab.GetComponentInChildren<Gun>(true) != null)
                    .OrderByDescending(m =>
                    {
                        int score = 0;
                        string allTxt = (m.jsonKey ?? "") + " " + (m.name ?? "") + " " + (m.mountName ?? "") + " " + (m.info.weaponName ?? "");
                        if (allTxt.IndexOf("30mm", StringComparison.OrdinalIgnoreCase) >= 0) score += 2000;
                        else if (allTxt.IndexOf("25mm", StringComparison.OrdinalIgnoreCase) >= 0) score += 1200;
                        else if (allTxt.IndexOf("20mm", StringComparison.OrdinalIgnoreCase) >= 0) score += 800;
                        if (allTxt.IndexOf("rotary", StringComparison.OrdinalIgnoreCase) >= 0 || allTxt.IndexOf("gau", StringComparison.OrdinalIgnoreCase) >= 0) score += 500;
                        if (allTxt.IndexOf("aryx", StringComparison.OrdinalIgnoreCase) >= 0 || allTxt.IndexOf("swivel", StringComparison.OrdinalIgnoreCase) >= 0) score -= 900;
                        return score;
                    })
                    .FirstOrDefault();

                if (srcMount == null || srcMount.prefab == null)
                {
                    Plugin.Log.LogWarning("[GPU-5/A] Could not find donor Gun WeaponMount to clone.");
                    return null;
                }

                if (prefabHolder == null)
                {
                    prefabHolder = new GameObject("F4PhantomMod_PrefabHolder");
                    prefabHolder.SetActive(false);
                    UnityEngine.Object.DontDestroyOnLoad(prefabHolder);
                }

                GameObject podRoot = UnityEngine.Object.Instantiate(srcMount.prefab, prefabHolder.transform);
                podRoot.name = Gpu5GunPodJsonKey + "_Prefab";
                podRoot.transform.localPosition = Vector3.zero;
                podRoot.transform.localRotation = Quaternion.identity;
                podRoot.transform.localScale = Vector3.one;
                podRoot.SetActive(true);

                foreach (var col in podRoot.GetComponentsInChildren<Collider>(true))
                    if (col != null) UnityEngine.Object.DestroyImmediate(col);
                foreach (var ap in podRoot.GetComponentsInChildren<AeroPart>(true))
                    if (ap != null) UnityEngine.Object.DestroyImmediate(ap);
                foreach (var rb in podRoot.GetComponentsInChildren<Rigidbody>(true))
                    if (rb != null) UnityEngine.Object.DestroyImmediate(rb);

                foreach (var mr in podRoot.GetComponentsInChildren<MeshRenderer>(true))
                    if (mr != null) UnityEngine.Object.DestroyImmediate(mr);
                foreach (var smr in podRoot.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                    if (smr != null) UnityEngine.Object.DestroyImmediate(smr);
                foreach (var mf in podRoot.GetComponentsInChildren<MeshFilter>(true))
                    if (mf != null) UnityEngine.Object.DestroyImmediate(mf);

                foreach (var gComp in podRoot.GetComponentsInChildren<Gun>(true))
                {
                    if (gComp != null)
                    {
                        gComp.enabled = true;
                        for (Transform p = gComp.transform; p != null && p != prefabHolder.transform; p = p.parent)
                            if (!p.gameObject.activeSelf) p.gameObject.SetActive(true);
                    }
                }
                foreach (var au in podRoot.GetComponentsInChildren<AudioSource>(true))
                {
                    if (au != null)
                    {
                        au.enabled = true;
                        for (Transform p = au.transform; p != null && p != prefabHolder.transform; p = p.parent)
                            if (!p.gameObject.activeSelf) p.gameObject.SetActive(true);
                    }
                }

                BuildGpu5GunPod3DVisuals(podRoot.transform, podRoot.layer, out Transform visRoot, out Transform barrelSpinTr);

                // Check if srcMount is already a 30mm gun; if not, harvest authentic 30mm audio/VFX/ballistics from vanilla Brawler's 30mm Gun!
                string srcTxt = (srcMount.jsonKey ?? "") + " " + (srcMount.name ?? "") + " " + (srcMount.mountName ?? "") + " " + (srcMount.info?.weaponName ?? "");
                bool srcIs30mm = srcTxt.IndexOf("30mm", StringComparison.OrdinalIgnoreCase) >= 0;
                Gun brawler30mm = srcIs30mm ? null : FindVanilla30mmRotaryDonorGun(enc);

                WeaponInfo baseInfo = (brawler30mm != null && brawler30mm.info != null) ? brawler30mm.info : srcMount.info;
                WeaponInfo podInfo = baseInfo != null
                    ? UnityEngine.Object.Instantiate(baseInfo)
                    : ScriptableObject.CreateInstance<WeaponInfo>();
                podInfo.hideFlags = HideFlags.DontUnloadUnusedAsset;
                podInfo.name = "F4E_GPU5A_30mm_GunPod_Info";
                podInfo.weaponName = Gpu5GunPodMountName;
                podInfo.shortName = "GPU-5/A";
                podInfo.description =
                    "General Electric GPU-5/A Pave Claw external gun pod housing a 4-barrel GAU-13/A 30mm armor-piercing " +
                    "Gatling cannon (353 rounds, 2,400 RPM) firing A-10-class 30x173mm PGU-14/B rounds. Inner Wing Pylons only.";
                podInfo.gun = true;
                podInfo.boresight = true;
                podInfo.bomb = false;
                podInfo.glideBomb = false;
                podInfo.missile = false;
                podInfo.nuclear = false;
                podInfo.jammer = false;
                podInfo.energy = false;
                podInfo.cargo = false;
                podInfo.troops = false;
                podInfo.sling = false;
                podInfo.hideInDisplay = false;
                podInfo.fireInterval = 60f / Gpu5FireRateRpm;
                podInfo.muzzleVelocity = 1010f;
                podInfo.massPerRound = 0.70f;
                podInfo.costPerRound = 0.002f;
                // Ensure true heavy 30mm anti-armor ballistics even if cloned from a 20mm donor
                if (!srcIs30mm && brawler30mm == null)
                {
                    podInfo.pierceDamage = Mathf.Max(podInfo.pierceDamage * 2.6f, 65f);
                    podInfo.blastDamage = Mathf.Max(podInfo.blastDamage * 2.4f, 18f);
                    podInfo.armorTierEffectiveness = Mathf.Max(podInfo.armorTierEffectiveness, 1.0f);
                }

                WeaponMount newMount = UnityEngine.Object.Instantiate(srcMount);
                newMount.hideFlags = HideFlags.DontUnloadUnusedAsset;
                newMount.name = Gpu5GunPodJsonKey;
                newMount.jsonKey = Gpu5GunPodJsonKey;
                newMount.mountName = Gpu5GunPodMountName;
                newMount.info = podInfo;
                newMount.ammo = Gpu5AmmoCount;
                Traverse.Create(newMount).Field("disabled").SetValue(false);
                Traverse.Create(newMount).Field("isEventContent").SetValue(false);
                newMount.emptyMass = 600f; // Real GPU-5/A empty ~1,325 lb + 353x 30mm = 847 kg (~1,867 lb loaded)
                newMount.mass = 600f + Gpu5AmmoCount * podInfo.massPerRound;
                newMount.emptyCost = 0.95f;
                newMount.emptyDrag = 0.056f;
                newMount.drag = 0.056f;
                newMount.emptyRCS = 0.17f;
                newMount.RCS = 0.17f;
                newMount.tailHook = false;
                newMount.missileBay = false;
                newMount.turret = false;
                newMount.radar = false;
                newMount.countermeasure = false;
                newMount.colorable = false;
                newMount.Cargo = false;
                newMount.Troops = false;
                newMount.GunAmmo = false;
                newMount.prefab = podRoot;

                var gun = podRoot.GetComponentInChildren<Gun>(true);
                if (gun != null)
                {
                    Vector3 origEuler = gun.transform.localEulerAngles;
                    if (brawler30mm != null)
                    {
                        // Harvest authentic 30mm rotary audio clips, heavier tracers & armor impact VFX from vanilla 30mm Gun
                        var tSrc = Traverse.Create(brawler30mm);
                        var tDst = Traverse.Create(gun);
                        string[] copyFields =
                        {
                            "fireStart", "fireSustained", "fireEnd",
                            "tracerSize", "tracerColor", "tracerRatio", "recoilImpulse",
                            "impactEffectGround", "impactEffectArmor", "impactEffectWater", "selfDestructEffect"
                        };
                        for (int fi = 0; fi < copyFields.Length; fi++)
                        {
                            object val = tSrc.Field(copyFields[fi]).GetValue();
                            if (val != null) tDst.Field(copyFields[fi]).SetValue(val);
                        }
                    }
                    else if (!srcIs30mm)
                    {
                        var tDst = Traverse.Create(gun);
                        tDst.Field("tracerSize").SetValue(Mathf.Max(tDst.Field("tracerSize").GetValue<float>() * 1.45f, 0.36f));
                        tDst.Field("recoilImpulse").SetValue(Mathf.Max(tDst.Field("recoilImpulse").GetValue<float>() * 2.2f, 450f));
                    }
                    bool hasNative30mmSust = Traverse.Create(gun).Field("fireSustained").GetValue<AudioClip>() != null;
                    PrepareRotaryPodAudioOnPrefab(
                        gun,
                        targetPitch: hasNative30mmSust ? 0.96f : 0.74f,
                        baseVolume: 0.46f,
                        fallbackStart: CachedRotary20mmStart,
                        fallbackSustained: CachedRotary20mmSustained,
                        fallbackEnd: CachedRotary20mmEnd,
                        out CachedGpu5Start,
                        out CachedGpu5Sustained,
                        out CachedGpu5End);
                    ConfigureGpu5GunComponent(gun, podInfo, newMount, visRoot, barrelSpinTr, isSpawned: false);
                    Plugin.Log.LogInfo($"[GPU-5/A] Boresight aligned (donor Gun localEuler was {origEuler}, native30mmLoop={hasNative30mmSust}).");
                }

                Traverse.Create(newMount).Field("disabled").SetValue(false);
                Traverse.Create(newMount).Field("isEventContent").SetValue(false);
                foreach (var nid in podRoot.GetComponentsInChildren<NetworkIdentity>(true))
                    if (nid != null) UnityEngine.Object.DestroyImmediate(nid);

                if (enc != null && enc.weaponMounts != null && !enc.weaponMounts.Contains(newMount))
                {
                    enc.weaponMounts.Add(newMount);
                }

                CachedGpu5GunPodMount = newMount;
                Plugin.Log.LogInfo($"[GPU-5/A] Registered {Gpu5GunPodMountName} ({Gpu5GunPodJsonKey}, donor='{srcMount.name}', brawler30mm={brawler30mm != null}, ammo={newMount.ammo}, loadedMass={newMount.mass:F0}kg).");
                return newMount;
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[GPU-5/A] Failed to create 30mm gun pod mount: " + ex);
                return null;
            }
        }

        // =========================================================================
        // 1E. BLU-27/B VIETNAM NAPALM CANISTERS (TER-3 & MER-6) + ROLLING INFERNO
        // =========================================================================
        internal const string NapalmTer3JsonKey = "F4E_BLU27B_Napalm_x3";
        internal const string NapalmTer3MountName = "BLU-27/B Napalm x3";
        internal const string NapalmMer6JsonKey = "F4E_BLU27B_Napalm_x6";
        internal const string NapalmMer6MountName = "BLU-27/B Napalm x6";
        internal const string NapalmMissileJsonKey = "F4E_BLU27B_Napalm_Bomb";

        private static WeaponMount CachedNapalmTer3Mount;
        private static WeaponMount CachedNapalmMer6Mount;
        private static MissileDefinition CachedNapalmMissileDef;
        private static WeaponInfo CachedNapalmWeaponInfo;
        private static Texture2D CachedNapalmAlbedoTex;
        private static Texture2D CachedNapalmNormalTex;
        private static Mesh CachedNapalmBodyMesh;
        private static Mesh CachedNapalmHardwareMesh;

        internal static bool IsNapalmMount(WeaponMount m)
        {
            if (m == null) return false;
            if (string.Equals(m.jsonKey, NapalmTer3JsonKey, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(m.jsonKey, NapalmMer6JsonKey, StringComparison.OrdinalIgnoreCase))
                return true;
            if (!string.IsNullOrEmpty(m.name) && m.name.IndexOf("F4E_BLU27B", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            if (!string.IsNullOrEmpty(m.mountName) && m.mountName.IndexOf("BLU-27", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }

        internal static bool IsNapalmWeaponInfo(WeaponInfo wi)
        {
            if (wi == null) return false;
            if (CachedNapalmWeaponInfo != null && wi == CachedNapalmWeaponInfo) return true;
            if (!string.IsNullOrEmpty(wi.name) && wi.name.IndexOf("F4E_BLU27B", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            if (!string.IsNullOrEmpty(wi.weaponName) && wi.weaponName.IndexOf("BLU-27", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }

        private static void GetOrCreateNapalmTextures(out Texture2D albedo, out Texture2D normalMap)
        {
            if (CachedNapalmAlbedoTex != null && CachedNapalmNormalTex != null)
            {
                albedo = CachedNapalmAlbedoTex;
                normalMap = CachedNapalmNormalTex;
                return;
            }

            // 512x512 authentic Vietnam USAF BLU-27/B Finless Napalm Canister finish:
            // Brushed unpainted bare silver-aluminum fuel tank body, olive-drab nose & tail cones,
            // USAF incendiary crimson-red & golden-yellow hazard stripes, weld seams, and fill caps!
            const int W = 512;
            const int H = 512;
            var alb = new Texture2D(W, H, TextureFormat.RGBA32, true, false)
            {
                name = "F4E_Napalm_AlbedoTex",
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Bilinear
            };
            var nrm = new Texture2D(W, H, TextureFormat.RGBA32, true, true)
            {
                name = "F4E_Napalm_NormalTex",
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Bilinear
            };

            var colPx = new Color32[W * H];
            var hBuf = new float[W * H];

            for (int y = 0; y < H; y++)
            {
                float v = y / (float)H;
                for (int x = 0; x < W; x++)
                {
                    float u = x / (float)W; // 0 = nose tip (+Z), 1 = tail tip (-Z)
                    int hHash = ((x * 73856093) ^ (y * 19349663)) & 0xFF;
                    int streakHash = (((x / 3) * 19349663) ^ (y * 83492791)) & 0xFF;
                    float brushed = (streakHash / 255f - 0.5f) * 0.045f + (hHash / 255f - 0.5f) * 0.015f;

                    float r, g, b;
                    float hVal = 0.50f;

                    if (u < 0.145f || u > 0.855f)
                    {
                        // Olive-drab painted ogive nose & tapered tail cap cones
                        r = 0.255f + brushed * 0.5f;
                        g = 0.285f + brushed * 0.5f;
                        b = 0.205f + brushed * 0.4f;
                    }
                    else
                    {
                        // Classic Vietnam bare brushed silver-aluminum napalm tank skin
                        float sheenVar = Mathf.Sin(u * 18.8f) * 0.028f;
                        r = 0.765f + brushed + sheenVar;
                        g = 0.775f + brushed + sheenVar;
                        b = 0.785f + brushed + sheenVar;

                        // USAF incendiary hazard stripes (bold fiery red-orange + bright yellow rings near nose & mid-body!)
                        if (u >= 0.165f && u <= 0.198f)
                        {
                            r = 0.84f + brushed * 0.3f;
                            g = 0.18f + brushed * 0.2f;
                            b = 0.08f + brushed * 0.2f;
                        }
                        else if (u >= 0.202f && u <= 0.228f)
                        {
                            r = 0.92f + brushed * 0.3f;
                            g = 0.74f + brushed * 0.3f;
                            b = 0.09f + brushed * 0.2f;
                        }
                        else if (u >= 0.775f && u <= 0.802f)
                        {
                            r = 0.82f + brushed * 0.3f;
                            g = 0.17f + brushed * 0.2f;
                            b = 0.08f + brushed * 0.2f;
                        }
                    }

                    // Prominent circumferential aluminum sheet-metal weld seams & clamping bands
                    float[] weldUs = { 0.145f, 0.365f, 0.635f, 0.855f };
                    for (int wi = 0; wi < weldUs.Length; wi++)
                    {
                        float du = Mathf.Abs(u - weldUs[wi]);
                        if (du < 0.0055f)
                        {
                            float k = 1f - du / 0.0055f;
                            r -= 0.22f * k; g -= 0.22f * k; b -= 0.22f * k;
                            hVal += 0.28f * k; // raised welded bead!
                        }
                    }

                    // Stenciled dark technical block markings on both sides (u = 0.42..0.58)
                    bool onFlank = Mathf.Abs(v - 0.25f) < 0.052f || Mathf.Abs(v - 0.75f) < 0.052f;
                    if (onFlank && u >= 0.41f && u <= 0.59f)
                    {
                        bool inLetterBand = (Mathf.Abs(v - 0.25f) < 0.018f || Mathf.Abs(v - 0.75f) < 0.018f);
                        bool inDash = ((x / 5) % 2 == 0) && ((y / 4) % 2 == 0);
                        if (inLetterBand && inDash)
                        {
                            r = 0.14f; g = 0.15f; b = 0.16f;
                        }
                    }

                    // Subtle underside grime & oil streaks
                    float bellyDist = Mathf.Abs(v - 0.50f);
                    if (bellyDist < 0.16f)
                    {
                        float dirt = (1f - bellyDist / 0.16f) * 0.08f;
                        r -= dirt; g -= dirt; b -= dirt * 0.9f;
                    }

                    int idx = y * W + x;
                    hBuf[idx] = hVal;
                    colPx[idx] = new Color32(
                        (byte)Mathf.Clamp(Mathf.RoundToInt(r * 255f), 0, 255),
                        (byte)Mathf.Clamp(Mathf.RoundToInt(g * 255f), 0, 255),
                        (byte)Mathf.Clamp(Mathf.RoundToInt(b * 255f), 0, 255),
                        255);
                }
            }

            var nrmPx = new Color32[W * H];
            for (int y = 0; y < H; y++)
            {
                int ym = (y - 1 + H) % H;
                int yp = (y + 1) % H;
                for (int x = 0; x < W; x++)
                {
                    int xm = (x - 1 + W) % W;
                    int xp = (x + 1) % W;
                    float dx = (hBuf[y * W + xp] - hBuf[y * W + xm]) * 2.5f;
                    float dy = (hBuf[yp * W + x] - hBuf[ym * W + x]) * 2.5f;
                    Vector3 n = new Vector3(-dx, -dy, 1f).normalized;
                    nrmPx[y * W + x] = new Color32(
                        (byte)Mathf.Clamp(Mathf.RoundToInt((n.x * 0.5f + 0.5f) * 255f), 0, 255),
                        (byte)Mathf.Clamp(Mathf.RoundToInt((n.y * 0.5f + 0.5f) * 255f), 0, 255),
                        (byte)Mathf.Clamp(Mathf.RoundToInt((n.z * 0.5f + 0.5f) * 255f), 0, 255),
                        255);
                }
            }

            alb.SetPixels32(colPx);
            alb.Apply(true, true);
            nrm.SetPixels32(nrmPx);
            nrm.Apply(true, true);

            CachedNapalmAlbedoTex = alb;
            CachedNapalmNormalTex = nrm;
            albedo = alb;
            normalMap = nrm;
        }

        private static GameObject BuildNapalmCanisterVisual(Transform parent, int layer, string rootName)
        {
            GetOrCreateNapalmTextures(out Texture2D alb, out Texture2D nrm);

            if (CachedNapalmBodyMesh == null)
            {
                // Authentic finless Vietnam BLU-27/B cigar/teardrop napalm canister (L = 2.44m, R = 0.215m -> 36cm clean gap on MER-6!)
                var canisterProfile = new (float z, float r)[]
                {
                    (-1.22f, 0.002f),
                    (-1.19f, 0.056f),
                    (-1.10f, 0.118f),
                    (-0.94f, 0.172f),
                    (-0.74f, 0.204f),
                    (-0.56f, 0.215f),
                    ( 0.56f, 0.215f),
                    ( 0.74f, 0.204f),
                    ( 0.94f, 0.172f),
                    ( 1.10f, 0.118f),
                    ( 1.19f, 0.056f),
                    ( 1.22f, 0.002f)
                };
                CachedNapalmBodyMesh = BuildRevolutionMesh("F4E_Napalm_BodyMesh", canisterProfile, 28);
            }

            if (CachedNapalmHardwareMesh == null)
            {
                var hwMb = new CockpitMeshBuilder();
                // Front & rear AN-M173 impact igniter fuze plugs
                hwMb.CylinderBetween(new Vector3(0f, 0f,  1.20f), new Vector3(0f, 0f,  1.29f), 0.024f, 10);
                hwMb.CylinderBetween(new Vector3(0f, 0f, -1.20f), new Vector3(0f, 0f, -1.28f), 0.022f, 10);
                // Twin dorsal steel suspension lugs (14-inch NATO lug spacing = 0.356m) + dorsal fill cap!
                hwMb.AxisBox(new Vector3(0f, 0.226f,  0.178f), new Vector3(0.022f, 0.032f, 0.052f));
                hwMb.AxisBox(new Vector3(0f, 0.226f, -0.178f), new Vector3(0.022f, 0.032f, 0.052f));
                hwMb.CylinderBetween(new Vector3(0.095f, 0.185f, 0.42f), new Vector3(0.115f, 0.215f, 0.42f), 0.032f, 10);
                CachedNapalmHardwareMesh = hwMb.ToMesh("F4E_Napalm_HardwareMesh");
            }

            Material matBody = CreateColdWarTexturedMat(
                "F4E_Napalm_BodyMat",
                alb,
                nrm,
                Color.white,
                metallic: 0.70f,
                smoothness: 0.54f,
                bumpScale: 1.0f);
            Material matSteel = CreateColdWarLitMat("F4E_Napalm_SteelMat", new Color(0.24f, 0.26f, 0.25f, 1f), 0.72f, 0.42f);

            var rootGo = new GameObject(rootName) { layer = layer };
            rootGo.transform.SetParent(parent, false);
            rootGo.transform.localPosition = Vector3.zero;
            rootGo.transform.localRotation = Quaternion.identity;
            rootGo.transform.localScale = Vector3.one;

            void AddPart(string name, Mesh mesh, Material mat)
            {
                var go = new GameObject(name) { layer = layer };
                go.transform.SetParent(rootGo.transform, false);
                go.transform.localPosition = Vector3.zero;
                go.transform.localRotation = Quaternion.identity;
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterial = mat;
                mr.shadowCastingMode = ShadowCastingMode.On;
                mr.receiveShadows = true;
            }

            AddPart("F4E_Napalm_Body", CachedNapalmBodyMesh, matBody);
            AddPart("F4E_Napalm_FuzeAndLugs", CachedNapalmHardwareMesh, matSteel);
            return rootGo;
        }

        private static void ReplaceBombVisualWithNapalm(Transform bombHolder, int layer)
        {
            if (bombHolder == null) return;
            foreach (var mr in bombHolder.GetComponentsInChildren<MeshRenderer>(true))
            {
                if (mr == null || mr.gameObject.name.StartsWith("F4E_Napalm_", StringComparison.Ordinal)) continue;
                UnityEngine.Object.DestroyImmediate(mr);
            }
            foreach (var smr in bombHolder.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (smr == null || smr.gameObject.name.StartsWith("F4E_Napalm_", StringComparison.Ordinal)) continue;
                UnityEngine.Object.DestroyImmediate(smr);
            }
            foreach (var mf in bombHolder.GetComponentsInChildren<MeshFilter>(true))
            {
                if (mf == null || mf.gameObject.name.StartsWith("F4E_Napalm_", StringComparison.Ordinal)) continue;
                UnityEngine.Object.DestroyImmediate(mf);
            }

            if (bombHolder.Find("F4E_Napalm_MountedCanister") == null)
            {
                BuildNapalmCanisterVisual(bombHolder, layer, "F4E_Napalm_MountedCanister");
            }
        }

        internal static void EnsureNapalmBombMounts(Encyclopedia enc)
        {
            if (CachedNapalmTer3Mount != null && CachedNapalmMer6Mount != null &&
                CachedNapalmTer3Mount.prefab != null && CachedNapalmMer6Mount.prefab != null)
            {
                return;
            }

            try
            {
                var allMounts = new List<WeaponMount>();
                if (enc != null && enc.weaponMounts != null)
                    allMounts.AddRange(enc.weaponMounts.Where(m => m != null));
                try
                {
                    foreach (var m in Resources.FindObjectsOfTypeAll<WeaponMount>())
                        if (m != null && !allMounts.Contains(m)) allMounts.Add(m);
                }
                catch { }

                // Find vanilla unguided 250kg triple bomb mount (bomb_250_triple / PAB-250 x3) as exact ballistic & TER rack donor!
                WeaponMount srcTerMount = allMounts
                    .Where(m => m != null && m.prefab != null && !m.turret && !m.missileBay && !m.Cargo && !m.Troops && !m.GunAmmo &&
                                !IsNapalmMount(m) && m.ammo == 3 &&
                                m.info != null && m.info.bomb && !m.info.glideBomb && !m.info.nuclear && !m.info.laserGuided)
                    .OrderByDescending(m =>
                    {
                        int score = 0;
                        string txt = (m.jsonKey ?? "") + " " + (m.name ?? "") + " " + (m.mountName ?? "") + " " + (m.info.weaponName ?? "");
                        if (string.Equals(m.name, "bomb_250_triple", StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(m.jsonKey, "bomb_250_triple", StringComparison.OrdinalIgnoreCase)) score += 3000;
                        if (txt.IndexOf("250", StringComparison.OrdinalIgnoreCase) >= 0) score += 1500;
                        if (txt.IndexOf("pab", StringComparison.OrdinalIgnoreCase) >= 0) score += 800;
                        if (txt.IndexOf("lr", StringComparison.OrdinalIgnoreCase) >= 0 || txt.IndexOf("glide", StringComparison.OrdinalIgnoreCase) >= 0) score -= 2500;
                        return score;
                    })
                    .FirstOrDefault();

                if (srcTerMount == null)
                {
                    // Fallback: any unguided conventional bomb mount
                    srcTerMount = allMounts.FirstOrDefault(m => m != null && m.prefab != null && !m.turret && !m.missileBay &&
                        !IsNapalmMount(m) && m.info != null && m.info.bomb && !m.info.glideBomb && !m.info.nuclear);
                }

                if (srcTerMount == null || srcTerMount.prefab == null || srcTerMount.info == null)
                {
                    Plugin.Log.LogWarning("[BLU-27/B] Could not find vanilla iron bomb WeaponMount donor.");
                    return;
                }

                GameObject srcMissilePrefab = srcTerMount.info.weaponPrefab;
                MissileDefinition srcMissileDef = null;
                var srcMl = srcTerMount.prefab.GetComponentInChildren<MissileLauncher>(true);
                if (srcMl != null && srcMl.missile != null)
                {
                    srcMissileDef = srcMl.missile;
                    if (srcMissilePrefab == null) srcMissilePrefab = srcMissileDef.unitPrefab;
                }
                if (srcMissileDef == null && srcMissilePrefab != null)
                {
                    var mComp = srcMissilePrefab.GetComponent<Missile>();
                    if (mComp != null && mComp.definition is MissileDefinition md) srcMissileDef = md;
                }
                if (srcMissileDef == null && enc != null && enc.missiles != null && srcMissilePrefab != null)
                {
                    srcMissileDef = enc.missiles.FirstOrDefault(md => md != null && md.unitPrefab == srcMissilePrefab);
                }

                if (srcMissilePrefab == null)
                {
                    Plugin.Log.LogWarning("[BLU-27/B] Donor bomb mount has no weaponPrefab/Missile prefab.");
                    return;
                }

                if (prefabHolder == null)
                {
                    prefabHolder = new GameObject("F4PhantomMod_PrefabHolder");
                    prefabHolder.SetActive(false);
                    UnityEngine.Object.DontDestroyOnLoad(prefabHolder);
                }

                // 1. Build live falling BLU-27/B Napalm Missile prefab + MissileDefinition + shared WeaponInfo
                if (CachedNapalmMissileDef == null || CachedNapalmWeaponInfo == null)
                {
                    GameObject napalmMissilePrefab = UnityEngine.Object.Instantiate(srcMissilePrefab, prefabHolder.transform);
                    napalmMissilePrefab.name = NapalmMissileJsonKey + "_Prefab";
                    napalmMissilePrefab.transform.localPosition = Vector3.zero;
                    napalmMissilePrefab.transform.localRotation = Quaternion.identity;
                    napalmMissilePrefab.transform.localScale = Vector3.one;
                    napalmMissilePrefab.SetActive(true);

                    // Strip donor bomb meshes completely and replace with our tumbling finless aluminum BLU-27/B canister!
                    foreach (var mr in napalmMissilePrefab.GetComponentsInChildren<MeshRenderer>(true))
                        if (mr != null) UnityEngine.Object.DestroyImmediate(mr);
                    foreach (var smr in napalmMissilePrefab.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                        if (smr != null) UnityEngine.Object.DestroyImmediate(smr);
                    foreach (var mf in napalmMissilePrefab.GetComponentsInChildren<MeshFilter>(true))
                        if (mf != null) UnityEngine.Object.DestroyImmediate(mf);
                    GameObject meshPivot = BuildNapalmCanisterVisual(napalmMissilePrefab.transform, napalmMissilePrefab.layer, "F4E_Napalm_MeshPivot");

                    var napalmBeh = napalmMissilePrefab.GetComponent<F4NapalmBombBehavior>() ?? napalmMissilePrefab.AddComponent<F4NapalmBombBehavior>();
                    napalmBeh.meshPivot = meshPivot.transform;

                    MissileDefinition napalmDef = srcMissileDef != null
                        ? UnityEngine.Object.Instantiate(srcMissileDef)
                        : ScriptableObject.CreateInstance<MissileDefinition>();
                    napalmDef.hideFlags = HideFlags.DontUnloadUnusedAsset;
                    napalmDef.name = NapalmMissileJsonKey;
                    napalmDef.jsonKey = NapalmMissileJsonKey;
                    napalmDef.unitName = "BLU-27/B Napalm";
                    napalmDef.bogeyName = "Napalm";
                    napalmDef.code = "BLU-27";
                    napalmDef.description = "Vietnam-era BLU-27/B unguided finless 250 kg Napalm-B incendiary canister.";
                    napalmDef.mass = 250f;
                    napalmDef.value = 0.25f;
                    napalmDef.unitPrefab = napalmMissilePrefab;
                    napalmDef.dontAutomaticallyAddToEncyclopedia = false;

                    WeaponInfo napalmInfo = UnityEngine.Object.Instantiate(srcTerMount.info);
                    napalmInfo.hideFlags = HideFlags.DontUnloadUnusedAsset;
                    napalmInfo.name = "F4E_BLU27B_Napalm_Info";
                    napalmInfo.weaponName = "BLU-27/B Napalm";
                    napalmInfo.shortName = "BLU-27/B";
                    napalmInfo.description =
                        "Vietnam-era BLU-27/B unguided finless bare-aluminum napalm canister (250 kg) filled with thickened Napalm-B " +
                        "gelled fuel. Drops ballistically with no seeker guidance, tumbles after release, and splashes a rolling carpet " +
                        "of roaring orange fire and towering black smoke across convoys, aircraft, airbases, and structures.";
                    napalmInfo.weaponPrefab = napalmMissilePrefab;
                    napalmInfo.bomb = true;
                    napalmInfo.glideBomb = false;
                    napalmInfo.missile = false;
                    napalmInfo.gun = false;
                    napalmInfo.nuclear = false;
                    napalmInfo.jammer = false;
                    napalmInfo.energy = false;
                    napalmInfo.laserGuided = false;
                    napalmInfo.boresight = false;
                    napalmInfo.cargo = false;
                    napalmInfo.troops = false;
                    napalmInfo.sling = false;
                    napalmInfo.hideInDisplay = false;
                    napalmInfo.massPerRound = 250f;
                    napalmInfo.costPerRound = 0.25f;
                    napalmInfo.blastDamage = 18f;
                    napalmInfo.pierceDamage = 4f;

                    // Strip donor OpticalSeekerBomb and replace with pure unguided ballistic bomb seeker (CCIP free-fall only, zero target steering!)
                    float tangibleDelay = 0.30f;
                    float armDelay = 0.35f;
                    foreach (var oldSeeker in napalmMissilePrefab.GetComponents<MissileSeeker>())
                    {
                        if (oldSeeker == null) continue;
                        if (oldSeeker is OpticalSeekerBomb)
                        {
                            try
                            {
                                var tOld = Traverse.Create(oldSeeker);
                                float td = tOld.Field("tangibleDelay").GetValue<float>();
                                float ad = tOld.Field("armDelay").GetValue<float>();
                                if (td > 0.05f && td < 1.5f) tangibleDelay = Mathf.Clamp(td, 0.25f, 0.55f);
                                if (ad > 0.05f && ad < 1.5f) armDelay = Mathf.Clamp(ad, 0.30f, 0.65f);
                            }
                            catch { }
                        }
                        UnityEngine.Object.DestroyImmediate(oldSeeker);
                    }
                    var unguidedSeeker = napalmMissilePrefab.AddComponent<F4UnguidedBombSeeker>();
                    unguidedSeeker.tangibleDelay = tangibleDelay;
                    unguidedSeeker.armDelay = armDelay;
                    unguidedSeeker.triggerMissileWarning = false;
                    unguidedSeeker.proximityFuse = false;

                    var missileComp = napalmMissilePrefab.GetComponent<Missile>();
                    if (missileComp != null)
                    {
                        missileComp.definition = napalmDef;
                        var tMis = Traverse.Create(missileComp);
                        tMis.Field("info").SetValue(napalmInfo);
                        tMis.Field("seeker").SetValue(unguidedSeeker);
                        tMis.Field("mass").SetValue(250f);
                        tMis.Field("blastYield").SetValue(14f); // Moderate concussive thump; primary kill power is our oval rolling napalm inferno!
                        tMis.Field("pierceDamage").SetValue(4f);
                        tMis.Field("impactFuse").SetValue(true);
                        tMis.Field("impactFuseDelay").SetValue(0f);

                        // Authentic high-drag finless tumbling BLU-27/B aerodynamics (~4.5x iron bomb drag, zero lift):
                        // HUDBombingState.CCIPTrajectory reads dragCurve + finArea automatically, so CCIP matches the steep retarded drop!
                        try
                        {
                            float donorFin = tMis.Field("finArea").GetValue<float>();
                            var donorDrag = tMis.Field("dragCurve").GetValue<AnimationCurve>();
                            float donorCd0 = (donorDrag != null) ? Mathf.Max(0.05f, donorDrag.Evaluate(0.008726646f)) : 0.12f;
                            float napalmFinArea = Mathf.Max(donorFin, 0.48f);
                            float targetCdArea = Mathf.Clamp(Mathf.Max(donorCd0 * Mathf.Max(donorFin, 0.12f) * 4.5f, 0.34f), 0.32f, 0.44f);
                            float targetCd = targetCdArea / napalmFinArea;

                            var highDragCurve = new AnimationCurve(
                                new Keyframe(0.0f, targetCd),
                                new Keyframe(0.5f, targetCd * 1.15f),
                                new Keyframe(1.57f, targetCd * 1.35f));
                            var zeroLiftCurve = new AnimationCurve(
                                new Keyframe(0.0f, 0.0f),
                                new Keyframe(1.57f, 0.0f));

                            tMis.Field("finArea").SetValue(napalmFinArea);
                            tMis.Field("dragCurve").SetValue(highDragCurve);
                            tMis.Field("liftCurve").SetValue(zeroLiftCurve);
                            tMis.Field("supersonicDrag").SetValue(0.28f);
                            napalmInfo.dragCoef = targetCd;
                        }
                        catch { }

                        // Clear donor foldingFins array so DeployFins() directly applies finArea without trying to animate stripped donor fins.
                        try
                        {
                            var ffField = typeof(Missile).GetField("foldingFins", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                            if (ffField != null && ffField.FieldType.IsArray)
                            {
                                var elemType = ffField.FieldType.GetElementType();
                                if (elemType != null)
                                    ffField.SetValue(missileComp, Array.CreateInstance(elemType, 0));
                            }
                        }
                        catch { }

                        // Suppress generic grey vanilla HE dirt/concrete blast puff so our horizontal oval napalm fireball owns 100% of the detonation visuals!
                        var silentFx = prefabHolder.transform.Find("F4E_Napalm_SilentWarheadFx")?.gameObject;
                        if (silentFx == null)
                        {
                            silentFx = new GameObject("F4E_Napalm_SilentWarheadFx");
                            silentFx.transform.SetParent(prefabHolder.transform, false);
                            silentFx.SetActive(true);
                        }
                        // Harvest Nuclear Option's native soft-edged scorch decal material from the donor bomb BEFORE swapping warhead VFX!
                        object warheadBoxed = tMis.Field("warhead").GetValue();
                        if (warheadBoxed != null)
                        {
                            var tWh = Traverse.Create(warheadBoxed);
                            var origTerrainFx = tWh.Field("terrainEffect").GetValue<GameObject>();
                            F4NapalmInfernoZone.HarvestNativeScorchMaterial(origTerrainFx);
                            tWh.Field("terrainEffect").SetValue(silentFx);
                            tWh.Field("armorEffect").SetValue(silentFx);
                            tWh.Field("airEffect").SetValue(silentFx);
                            tWh.Field("waterSurfaceEffect").SetValue(silentFx);
                            tWh.Field("underwaterEffect").SetValue(silentFx);
                            tMis.Field("warhead").SetValue(warheadBoxed);
                        }
                    }

                    var mNetId = napalmMissilePrefab.GetComponent<NetworkIdentity>() ?? napalmMissilePrefab.AddComponent<NetworkIdentity>();
                    int mHash = ComputeStablePrefabHash(NapalmMissileJsonKey + "_Prefab_v1");
                    mNetId.PrefabHash = mHash;
                    mNetId.ClearNetworkBehaviourCache();
                    var tMNet = Traverse.Create(mNetId);
                    tMNet.Field("_hasSpawned").SetValue(false);
                    tMNet.Field("_sceneId").SetValue(0UL);

                    if (enc != null && enc.missiles != null && !enc.missiles.Contains(napalmDef))
                    {
                        enc.missiles.Add(napalmDef);
                    }

                    CachedNapalmMissileDef = napalmDef;
                    CachedNapalmWeaponInfo = napalmInfo;
                }

                // 2. Build TER-3 Rack: BLU-27/B Napalm x3 (Centerline, Inner Wing, Outer Wing)
                if (CachedNapalmTer3Mount == null || CachedNapalmTer3Mount.prefab == null)
                {
                    GameObject ter3Prefab = UnityEngine.Object.Instantiate(srcTerMount.prefab, prefabHolder.transform);
                    ter3Prefab.name = NapalmTer3JsonKey + "_Prefab";
                    ter3Prefab.transform.localPosition = Vector3.zero;
                    ter3Prefab.transform.localRotation = Quaternion.identity;
                    ter3Prefab.transform.localScale = Vector3.one;
                    ter3Prefab.SetActive(true);

                    // Swap mounted bomb meshes on MountedMissile children AND/OR MissileLauncher launchTransforms!
                    foreach (var mm in ter3Prefab.GetComponentsInChildren<MountedMissile>(true))
                    {
                        if (mm == null) continue;
                        ReplaceBombVisualWithNapalm(mm.transform, ter3Prefab.layer);
                    }
                    foreach (var ml in ter3Prefab.GetComponentsInChildren<MissileLauncher>(true))
                    {
                        if (ml == null) continue;
                        ml.missile = CachedNapalmMissileDef;
                        var lts = Traverse.Create(ml).Field("launchTransforms").GetValue<Transform[]>();
                        if (lts != null)
                        {
                            for (int i = 0; i < lts.Length; i++)
                                ReplaceBombVisualWithNapalm(lts[i], ter3Prefab.layer);
                        }
                    }

                    WeaponMount ter3Mount = UnityEngine.Object.Instantiate(srcTerMount);
                    ter3Mount.hideFlags = HideFlags.DontUnloadUnusedAsset;
                    ter3Mount.name = NapalmTer3JsonKey;
                    ter3Mount.jsonKey = NapalmTer3JsonKey;
                    ter3Mount.mountName = NapalmTer3MountName;
                    ter3Mount.info = CachedNapalmWeaponInfo;
                    ter3Mount.ammo = 3;
                    Traverse.Create(ter3Mount).Field("disabled").SetValue(false);
                    Traverse.Create(ter3Mount).Field("isEventContent").SetValue(false);
                    ter3Mount.emptyMass = 45f;
                    ter3Mount.mass = 45f + 3f * 250f; // 795 kg
                    ter3Mount.emptyCost = 0.25f;
                    ter3Mount.tailHook = false;
                    ter3Mount.missileBay = false;
                    ter3Mount.turret = false;
                    ter3Mount.radar = false;
                    ter3Mount.countermeasure = false;
                    ter3Mount.Cargo = false;
                    ter3Mount.Troops = false;
                    ter3Mount.GunAmmo = false;
                    ter3Mount.prefab = ter3Prefab;

                    foreach (var w in ter3Prefab.GetComponentsInChildren<Weapon>(true))
                    {
                        if (w == null) continue;
                        w.info = CachedNapalmWeaponInfo;
                        Traverse.Create(w).Field("mount").SetValue(ter3Mount);
                    }

                    // Vanilla WeaponMount prefabs must NOT carry a nested Mirage NetworkIdentity
                    foreach (var nid in ter3Prefab.GetComponentsInChildren<NetworkIdentity>(true))
                        if (nid != null) UnityEngine.Object.DestroyImmediate(nid);

                    if (enc != null && enc.weaponMounts != null && !enc.weaponMounts.Contains(ter3Mount))
                    {
                        enc.weaponMounts.Add(ter3Mount);
                    }
                    CachedNapalmTer3Mount = ter3Mount;
                }

                // 3. Build MER-6 Rack: BLU-27/B Napalm x6 (Centerline & Outer Wing — tandem twin TER-3 + MER spine!)
                if (CachedNapalmMer6Mount == null || CachedNapalmMer6Mount.prefab == null)
                {
                    GameObject mer6Prefab = new GameObject(NapalmMer6JsonKey + "_Prefab");
                    mer6Prefab.transform.SetParent(prefabHolder.transform, false);
                    mer6Prefab.transform.localPosition = Vector3.zero;
                    mer6Prefab.transform.localRotation = Quaternion.identity;
                    mer6Prefab.transform.localScale = Vector3.one;
                    mer6Prefab.SetActive(true);

                    GameObject fwd = UnityEngine.Object.Instantiate(CachedNapalmTer3Mount.prefab, mer6Prefab.transform);
                    fwd.name = "F4E_Napalm_MER_Fwd";
                    fwd.transform.localPosition = new Vector3(0f, 0f, 1.40f);
                    fwd.transform.localRotation = Quaternion.identity;
                    fwd.transform.localScale = Vector3.one;
                    fwd.SetActive(true);

                    GameObject aft = UnityEngine.Object.Instantiate(CachedNapalmTer3Mount.prefab, mer6Prefab.transform);
                    aft.name = "F4E_Napalm_MER_Aft";
                    aft.transform.localPosition = new Vector3(0f, 0f, -1.40f);
                    aft.transform.localRotation = Quaternion.identity;
                    aft.transform.localScale = Vector3.one;
                    aft.SetActive(true);

                    // Clean USAF grey MER-6 central spine beam connecting both 3-canister clusters
                    var spineMb = new CockpitMeshBuilder();
                    spineMb.AxisBox(new Vector3(0f, 0.01f, 0f), new Vector3(0.14f, 0.065f, 3.45f));
                    var spineGo = new GameObject("F4E_Napalm_MER_Spine") { layer = mer6Prefab.layer };
                    spineGo.transform.SetParent(mer6Prefab.transform, false);
                    spineGo.AddComponent<MeshFilter>().sharedMesh = spineMb.ToMesh("F4E_Napalm_MerSpineMesh");
                    var spineMr = spineGo.AddComponent<MeshRenderer>();
                    spineMr.sharedMaterial = CreateColdWarLitMat("F4E_Napalm_MerBeamMat", new Color(0.56f, 0.58f, 0.57f, 1f), 0.28f, 0.36f);

                    // Strip duplicate child NetworkIdentities from tandem copies
                    foreach (var nid in mer6Prefab.GetComponentsInChildren<NetworkIdentity>(true))
                    {
                        if (nid != null && nid.gameObject != mer6Prefab)
                            UnityEngine.Object.DestroyImmediate(nid);
                    }

                    WeaponMount mer6Mount = UnityEngine.Object.Instantiate(CachedNapalmTer3Mount);
                    mer6Mount.hideFlags = HideFlags.DontUnloadUnusedAsset;
                    mer6Mount.name = NapalmMer6JsonKey;
                    mer6Mount.jsonKey = NapalmMer6JsonKey;
                    mer6Mount.mountName = NapalmMer6MountName;
                    mer6Mount.info = CachedNapalmWeaponInfo; // Same WeaponInfo instance -> unifies x3 + x6 into ONE station!
                    mer6Mount.ammo = 6;
                    Traverse.Create(mer6Mount).Field("disabled").SetValue(false);
                    Traverse.Create(mer6Mount).Field("isEventContent").SetValue(false);
                    mer6Mount.emptyMass = 120f;
                    mer6Mount.mass = 120f + 6f * 250f; // 1,620 kg
                    mer6Mount.emptyCost = 0.45f;
                    mer6Mount.prefab = mer6Prefab;

                    foreach (var w in mer6Prefab.GetComponentsInChildren<Weapon>(true))
                    {
                        if (w == null) continue;
                        w.info = CachedNapalmWeaponInfo;
                        Traverse.Create(w).Field("mount").SetValue(mer6Mount);
                    }

                    // Vanilla WeaponMount prefabs must NOT carry a nested Mirage NetworkIdentity
                    foreach (var nid in mer6Prefab.GetComponentsInChildren<NetworkIdentity>(true))
                        if (nid != null) UnityEngine.Object.DestroyImmediate(nid);

                    if (enc != null && enc.weaponMounts != null && !enc.weaponMounts.Contains(mer6Mount))
                    {
                        enc.weaponMounts.Add(mer6Mount);
                    }
                    CachedNapalmMer6Mount = mer6Mount;
                }

                F4NapalmInfernoZone.HarvestNativeFuelVfx(enc);
                Plugin.Log.LogInfo($"[BLU-27/B] Registered {NapalmTer3MountName} ({CachedNapalmTer3Mount.mass:F0}kg) & {NapalmMer6MountName} ({CachedNapalmMer6Mount.mass:F0}kg) + MissileDef '{NapalmMissileJsonKey}'.");
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[BLU-27/B] Failed to create napalm bomb mounts: " + ex);
            }
        }

        private static Material CreateColdWarLitMat(string name, Color color, float metallic, float smoothness, Color? emission = null)
        {
            Shader sh = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            var m = new Material(sh) { name = name };
            m.mainTexture = Texture2D.whiteTexture;
            if (m.HasProperty("_BaseMap")) m.SetTexture("_BaseMap", Texture2D.whiteTexture);
            if (m.HasProperty("_MainTex")) m.SetTexture("_MainTex", Texture2D.whiteTexture);
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", color);
            if (m.HasProperty("_Color")) m.SetColor("_Color", color);
            if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", metallic);
            if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", smoothness);
            if (m.HasProperty("_Glossiness")) m.SetFloat("_Glossiness", smoothness);
            if (emission.HasValue)
            {
                m.EnableKeyword("_EMISSION");
                m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
                if (m.HasProperty("_EmissionColor")) m.SetColor("_EmissionColor", emission.Value);
            }
            return m;
        }

        private static Material CreateColdWarTexturedMat(
            string name,
            Texture2D albedo,
            Texture2D normalMap,
            Color tint,
            float metallic,
            float smoothness,
            float bumpScale = 1.20f)
        {
            var m = CreateColdWarLitMat(name, tint, metallic, smoothness);
            if (albedo != null)
            {
                m.mainTexture = albedo;
                if (m.HasProperty("_BaseMap")) m.SetTexture("_BaseMap", albedo);
                if (m.HasProperty("_MainTex")) m.SetTexture("_MainTex", albedo);
            }
            if (normalMap != null && m.HasProperty("_BumpMap"))
            {
                m.EnableKeyword("_NORMALMAP");
                m.SetTexture("_BumpMap", normalMap);
                if (m.HasProperty("_BumpScale")) m.SetFloat("_BumpScale", bumpScale);
            }
            return m;
        }

        /// <summary>
        /// Builds a smooth surface of revolution around +Z with true Unity Left-Handed CW outward winding
        /// and axial-horizontal cylindrical UVs (u=0 Nose/+Z -> u=1 Tail/-Z; v=1 Top/+Y seam hidden under adapter,
        /// v=0.75 Port/-X upright left-to-right, v=0.50 Belly/-Y, v=0.25 Starboard/+X).
        /// </summary>
        private static Mesh BuildRevolutionMesh(string meshName, (float z, float r)[] profile, int segs = 36, bool invertWinding = false)
        {
            var verts = new List<Vector3>();
            var norms = new List<Vector3>();
            var uvs = new List<Vector2>();
            var tris = new List<int>();

            int ringCount = profile.Length;
            float zMin = profile[0].z;
            float zMax = profile[0].z;
            for (int i = 1; i < ringCount; i++)
            {
                if (profile[i].z < zMin) zMin = profile[i].z;
                if (profile[i].z > zMax) zMax = profile[i].z;
            }
            float zSpan = Mathf.Max(0.001f, zMax - zMin);

            for (int ri = 0; ri < ringCount; ri++)
            {
                float z = profile[ri].z;
                float r = profile[ri].r;
                float dz, dr;
                if (ri == 0) { dz = profile[1].z - z; dr = profile[1].r - r; }
                else if (ri == ringCount - 1) { dz = z - profile[ri - 1].z; dr = r - profile[ri - 1].r; }
                else { dz = profile[ri + 1].z - profile[ri - 1].z; dr = profile[ri + 1].r - profile[ri - 1].r; }

                // Outward normal in (r, z) plane perpendicular to tangent (dr, dz)
                Vector2 nRZ = new Vector2(dz, -dr);
                if (invertWinding) nRZ = -nRZ;
                if (nRZ.sqrMagnitude < 1e-8f) nRZ = new Vector2(0f, invertWinding ? -1f : 1f);
                nRZ.Normalize();

                float uCoord = (zMax - z) / zSpan;
                for (int s = 0; s <= segs; s++)
                {
                    float frac = s / (float)segs;
                    float theta = frac * Mathf.PI * 2f;
                    float rx = -Mathf.Sin(theta);
                    float ry = Mathf.Cos(theta);
                    verts.Add(new Vector3(rx * r, ry * r, z));
                    norms.Add(new Vector3(rx * nRZ.x, ry * nRZ.x, nRZ.y).normalized);
                    uvs.Add(new Vector2(uCoord, 1f - frac));
                }
            }

            int stride = segs + 1;
            for (int ri = 0; ri < ringCount - 1; ri++)
            {
                for (int s = 0; s < segs; s++)
                {
                    int a = ri * stride + s;
                    int b = a + 1;
                    int c = (ri + 1) * stride + s;
                    int d = c + 1;
                    if (!invertWinding)
                    {
                        tris.Add(a); tris.Add(b); tris.Add(c);
                        tris.Add(b); tris.Add(d); tris.Add(c);
                    }
                    else
                    {
                        tris.Add(a); tris.Add(c); tris.Add(b);
                        tris.Add(b); tris.Add(c); tris.Add(d);
                    }
                }
            }

            var mesh = new Mesh { name = meshName };
            mesh.SetVertices(verts);
            mesh.SetNormals(norms);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(tris, 0, true);
            mesh.RecalculateTangents();
            mesh.RecalculateBounds();
            return mesh;
        }

        private static Mesh BuildFlatDiscMesh(string meshName, float z, float rInner, float rOuter, int segs = 36, bool facingPlusZ = true)
        {
            var verts = new List<Vector3>();
            var norms = new List<Vector3>();
            var uvs = new List<Vector2>();
            var tris = new List<int>();
            Vector3 n = facingPlusZ ? Vector3.forward : Vector3.back;

            for (int ring = 0; ring < 2; ring++)
            {
                float r = (ring == 0) ? rInner : rOuter;
                for (int s = 0; s <= segs; s++)
                {
                    float theta = (s / (float)segs) * Mathf.PI * 2f;
                    float rx = -Mathf.Sin(theta);
                    float ry = Mathf.Cos(theta);
                    verts.Add(new Vector3(rx * r, ry * r, z));
                    norms.Add(n);
                    uvs.Add(new Vector2(0.5f + rx * 0.5f, 0.5f + ry * 0.5f));
                }
            }

            int stride = segs + 1;
            for (int s = 0; s < segs; s++)
            {
                int a = s;
                int b = s + 1;
                int c = stride + s;
                int d = c + 1;
                if (facingPlusZ)
                {
                    tris.Add(a); tris.Add(c); tris.Add(b);
                    tris.Add(b); tris.Add(c); tris.Add(d);
                }
                else
                {
                    tris.Add(a); tris.Add(b); tris.Add(c);
                    tris.Add(b); tris.Add(d); tris.Add(c);
                }
            }

            var mesh = new Mesh { name = meshName };
            mesh.SetVertices(verts);
            mesh.SetNormals(norms);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(tris, 0, true);
            mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>
        /// Builds a crisp hard-edged lofted multi-section aerospace prism (tapered LAU-86 adapter, swept beveled fins, ECS scoop).
        /// </summary>
        private static Mesh BuildLoftedPrismMesh(string meshName, Vector3[][] sections)
        {
            var rawVerts = new List<Vector3>();
            var rawTris = new List<int>();
            int nSec = sections.Length;
            int nPts = sections[0].Length;

            for (int si = 0; si < nSec; si++)
                for (int pi = 0; pi < nPts; pi++)
                    rawVerts.Add(sections[si][pi]);

            for (int si = 0; si < nSec - 1; si++)
            {
                for (int pi = 0; pi < nPts; pi++)
                {
                    int pn = (pi + 1) % nPts;
                    int a = si * nPts + pi;
                    int b = si * nPts + pn;
                    int c = (si + 1) * nPts + pi;
                    int d = (si + 1) * nPts + pn;
                    rawTris.Add(a); rawTris.Add(b); rawTris.Add(c);
                    rawTris.Add(b); rawTris.Add(d); rawTris.Add(c);
                }
            }

            Vector3 c0 = Vector3.zero, c1 = Vector3.zero;
            for (int pi = 0; pi < nPts; pi++)
            {
                c0 += sections[0][pi];
                c1 += sections[nSec - 1][pi];
            }
            c0 /= nPts;
            c1 /= nPts;
            int idx0 = rawVerts.Count; rawVerts.Add(c0);
            int idx1 = rawVerts.Count; rawVerts.Add(c1);
            int lastOff = (nSec - 1) * nPts;
            for (int pi = 0; pi < nPts; pi++)
            {
                int pn = (pi + 1) % nPts;
                rawTris.Add(idx0); rawTris.Add(pn); rawTris.Add(pi);
                rawTris.Add(idx1); rawTris.Add(lastOff + pi); rawTris.Add(lastOff + pn);
            }

            // Split vertices per triangle for crisp machined aerospace facet edges
            var verts = new List<Vector3>(rawTris.Count);
            var norms = new List<Vector3>(rawTris.Count);
            var uvs = new List<Vector2>(rawTris.Count);
            var tris = new List<int>(rawTris.Count);

            for (int i = 0; i < rawTris.Count; i += 3)
            {
                Vector3 p0 = rawVerts[rawTris[i]];
                Vector3 p1 = rawVerts[rawTris[i + 1]];
                Vector3 p2 = rawVerts[rawTris[i + 2]];
                Vector3 n = Vector3.Cross(p1 - p0, p2 - p0);
                if (n.sqrMagnitude < 1e-10f) continue;
                n.Normalize();
                int bIdx = verts.Count;
                verts.Add(p0); verts.Add(p1); verts.Add(p2);
                norms.Add(n); norms.Add(n); norms.Add(n);
                uvs.Add(Vector2.zero); uvs.Add(Vector2.right); uvs.Add(Vector2.up);
                tris.Add(bIdx); tris.Add(bIdx + 1); tris.Add(bIdx + 2);
            }

            var mesh = new Mesh { name = meshName };
            mesh.SetVertices(verts);
            mesh.SetNormals(norms);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(tris, 0, true);
            mesh.RecalculateBounds();
            return mesh;
        }

        private static Mesh BuildSphereMesh(string meshName, float radius, int latSegs = 14, int lonSegs = 20)
        {
            var verts = new List<Vector3>();
            var norms = new List<Vector3>();
            var uvs = new List<Vector2>();
            var tris = new List<int>();

            for (int lat = 0; lat <= latSegs; lat++)
            {
                float v = lat / (float)latSegs;
                float phi = v * Mathf.PI;
                float sp = Mathf.Sin(phi);
                float cp = Mathf.Cos(phi);
                for (int lon = 0; lon <= lonSegs; lon++)
                {
                    float u = lon / (float)lonSegs;
                    float theta = u * Mathf.PI * 2f;
                    Vector3 n = new Vector3(sp * Mathf.Cos(theta), cp, sp * Mathf.Sin(theta));
                    verts.Add(n * radius);
                    norms.Add(n);
                    uvs.Add(new Vector2(u, v));
                }
            }

            int stride = lonSegs + 1;
            for (int lat = 0; lat < latSegs; lat++)
            {
                for (int lon = 0; lon < lonSegs; lon++)
                {
                    int a = lat * stride + lon;
                    int b = a + 1;
                    int c = (lat + 1) * stride + lon;
                    int d = c + 1;
                    tris.Add(a); tris.Add(b); tris.Add(c);
                    tris.Add(b); tris.Add(d); tris.Add(c);
                }
            }

            var mesh = new Mesh { name = meshName };
            mesh.SetVertices(verts);
            mesh.SetNormals(norms);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(tris, 0, true);
            mesh.RecalculateBounds();
            return mesh;
        }

        private static void BuildPaveSpike3DVisuals(Transform podRoot, int layer)
        {
            // Load dedicated 1024x1024 AN/ASQ-153 PBR Albedo & Tangent-Space Normal Maps (rivets, seams, hatches, louvers, USAF stencils!)
            Texture2D podAlb = LoadTexture("f4e_pavespike_c.png", false);
            Texture2D podNrm = LoadTexture("f4e_pavespike_n.png", true);

            // All materials start with "F4E_PaveSpike_" so ApplyF4Livery never overwrites them!
            Material matBody = CreateColdWarTexturedMat(
                "F4E_PaveSpike_BodyMat",
                podAlb,
                podNrm,
                Color.white,
                metallic: 0.14f,
                smoothness: 0.34f,
                bumpScale: 1.05f);
            Material matShell = CreateColdWarLitMat("F4E_PaveSpike_ShellMat", new Color(0.76f, 0.78f, 0.77f, 1f), 0.16f, 0.38f);
            Material matFairing = CreateColdWarLitMat("F4E_PaveSpike_FairingMat", new Color(0.68f, 0.70f, 0.69f, 1f), 0.16f, 0.34f);
            Material matTitanium = CreateColdWarLitMat("F4E_PaveSpike_TitaniumMat", new Color(0.58f, 0.61f, 0.65f, 1f), 0.84f, 0.68f);
            Material matDark = CreateColdWarLitMat("F4E_PaveSpike_DarkMat", new Color(0.14f, 0.15f, 0.17f, 1f), 0.58f, 0.44f);
            Material matOpticBay = CreateColdWarLitMat("F4E_PaveSpike_OpticBayMat", new Color(0.05f, 0.055f, 0.062f, 1f), 0.35f, 0.22f);
            Material matTvLens = CreateColdWarLitMat("F4E_PaveSpike_TvLensMat", new Color(0.07f, 0.14f, 0.42f, 1f), 0.28f, 0.98f, new Color(0.02f, 0.05f, 0.14f, 1f));
            Material matLaserEye = CreateColdWarLitMat("F4E_PaveSpike_LaserEyeMat", new Color(0.06f, 0.42f, 0.18f, 1f), 0.32f, 0.96f, new Color(0.01f, 0.06f, 0.02f, 1f));
            Material matRxLens = CreateColdWarLitMat("F4E_PaveSpike_RxLensMat", new Color(0.72f, 0.44f, 0.08f, 1f), 0.32f, 0.96f, new Color(0.06f, 0.03f, 0.005f, 1f));

            // Visual container seated cleanly below Fwd-Left Sparrow recess (hp at Y=+0.090m, Z=+3.43m -> pod center at X=-0.525m, Y=-0.260m, Z=+3.25m)
            // Verified in 3D against f4e_phantom.obj belly contour: 100% proud beneath fuselage with tapered LAU-86 fairing anchored solidly into the trough!
            var visRoot = new GameObject("F4E_PaveSpike_VisualRoot") { layer = layer };
            visRoot.transform.SetParent(podRoot, false);
            visRoot.transform.localPosition = new Vector3(0.02f, -0.350f, -0.18f);
            visRoot.transform.localRotation = Quaternion.identity;

            void AddMeshObj(Transform parent, string name, Mesh mesh, Material mat, Vector3 lpos, Quaternion lrot)
            {
                var go = new GameObject(name) { layer = layer };
                go.transform.SetParent(parent, false);
                go.transform.localPosition = lpos;
                go.transform.localRotation = lrot;
                var mf = go.AddComponent<MeshFilter>();
                mf.sharedMesh = mesh;
                var mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterial = mat;
                mr.shadowCastingMode = ShadowCastingMode.On;
                mr.receiveShadows = true;
            }

            Vector3[] FairingRing(float z, float wBot, float wTop, float yBot, float yTop)
            {
                float ym = yBot + (yTop - yBot) * 0.35f;
                return new[]
                {
                    new Vector3(-wBot, yBot, z),
                    new Vector3( wBot, yBot, z),
                    new Vector3( wTop * 1.05f, ym, z),
                    new Vector3( wTop, yTop, z),
                    new Vector3(-wTop, yTop, z),
                    new Vector3(-wTop * 1.05f, ym, z)
                };
            }

            // 1. Main Stepped Cylindrical AN/ASQ-153 Pod Fuselage + Compound Ogive Boat-Tail (36 segments, PBR textured!)
            var bodyProfile = new (float z, float r)[]
            {
                (-1.94f, 0.002f),
                (-1.90f, 0.024f),
                (-1.76f, 0.068f),
                (-1.58f, 0.106f),
                (-1.42f, 0.123f),
                (-1.32f, 0.127f),
                ( 1.26f, 0.127f),
                ( 1.30f, 0.121f),
                ( 1.30f, 0.002f)
            };
            AddMeshObj(visRoot.transform, "F4E_PaveSpike_MainBody", BuildRevolutionMesh("F4E_PaveSpike_BodyMesh", bodyProfile, 36), matBody, Vector3.zero, Quaternion.identity);

            // 2. Machined Brushed-Titanium Forward Slip-Ring Collar + 12 Flange Bolt Bosses + 3 Fuselage Clamp Bands
            var collarProfile = new (float z, float r)[]
            {
                (1.27f, 0.127f),
                (1.28f, 0.1305f),
                (1.34f, 0.1305f),
                (1.36f, 0.126f),
                (1.40f, 0.122f),
                (1.42f, 0.114f),
                (1.42f, 0.088f)
            };
            AddMeshObj(visRoot.transform, "F4E_PaveSpike_SlipRingCollar", BuildRevolutionMesh("F4E_PaveSpike_CollarMesh", collarProfile, 36), matTitanium, Vector3.zero, Quaternion.identity);

            // Dark anodized inner gimbal bearing race seal
            var sealProfile = new (float z, float r)[]
            {
                (1.38f, 0.116f),
                (1.43f, 0.112f),
                (1.43f, 0.090f)
            };
            AddMeshObj(visRoot.transform, "F4E_PaveSpike_GimbalSeal", BuildRevolutionMesh("F4E_PaveSpike_SealMesh", sealProfile, 32), matDark, Vector3.zero, Quaternion.identity);

            // 3 machined circumferential fuselage clamp bands (aligned cleanly between panel stencil bays!)
            float[] clampZs = { 0.58f, -0.35f, -1.28f };
            for (int ci = 0; ci < clampZs.Length; ci++)
            {
                float cz = clampZs[ci];
                var bandProf = new (float z, float r)[]
                {
                    (cz - 0.014f, 0.127f),
                    (cz - 0.011f, 0.1302f),
                    (cz + 0.011f, 0.1302f),
                    (cz + 0.014f, 0.127f)
                };
                AddMeshObj(visRoot.transform, "F4E_PaveSpike_ClampBand_" + ci, BuildRevolutionMesh("F4E_PaveSpike_ClampMesh_" + ci, bandProf, 36), matTitanium, Vector3.zero, Quaternion.identity);
            }

            // Machined dark aft tailcone pitot/drain tip
            var tipProfile = new (float z, float r)[]
            {
                (-1.97f, 0.002f),
                (-1.955f, 0.014f),
                (-1.90f, 0.025f)
            };
            AddMeshObj(visRoot.transform, "F4E_PaveSpike_TailTip", BuildRevolutionMesh("F4E_PaveSpike_TailTipMesh", tipProfile, 20), matDark, Vector3.zero, Quaternion.identity);

            // 3. Sculpted Tapered Aerodynamic LAU-86 Sparrow-Bay Adapter Fairing + Dark Mounting Rail + Umbilical + Sway Braces
            var lau86Sections = new[]
            {
                FairingRing(-1.38f, 0.016f, 0.008f, 0.114f, 0.138f),
                FairingRing(-1.12f, 0.054f, 0.044f, 0.118f, 0.286f),
                FairingRing( 0.72f, 0.054f, 0.044f, 0.118f, 0.286f),
                FairingRing( 0.98f, 0.016f, 0.008f, 0.114f, 0.138f)
            };
            AddMeshObj(visRoot.transform, "F4E_PaveSpike_LAU86Fairing", BuildLoftedPrismMesh("F4E_PaveSpike_LAU86Mesh", lau86Sections), matFairing, Vector3.zero, Quaternion.identity);

            var saddleRailSections = new[]
            {
                FairingRing(-1.34f, 0.020f, 0.016f, 0.104f, 0.130f),
                FairingRing(-1.12f, 0.062f, 0.058f, 0.104f, 0.140f),
                FairingRing( 0.72f, 0.062f, 0.058f, 0.104f, 0.140f),
                FairingRing( 0.94f, 0.020f, 0.016f, 0.104f, 0.130f)
            };
            AddMeshObj(visRoot.transform, "F4E_PaveSpike_SaddleRail", BuildLoftedPrismMesh("F4E_PaveSpike_RailMesh", saddleRailSections), matDark, Vector3.zero, Quaternion.identity);

            var umbilicalSections = new[]
            {
                FairingRing(-1.68f, 0.010f, 0.006f, 0.088f, 0.104f),
                FairingRing(-1.35f, 0.024f, 0.018f, 0.118f, 0.158f),
                FairingRing(-1.10f, 0.026f, 0.020f, 0.118f, 0.165f)
            };
            AddMeshObj(visRoot.transform, "F4E_PaveSpike_UmbilicalConduit", BuildLoftedPrismMesh("F4E_PaveSpike_UmbilicalMesh", umbilicalSections), matDark, Vector3.zero, Quaternion.identity);

            // 12 proud slip-ring flange bolts + 4 sway-brace contact pads + intake throat detail
            var darkHwMb = new CockpitMeshBuilder();
            var titHwMb = new CockpitMeshBuilder();
            for (int bi = 0; bi < 12; bi++)
            {
                float ang = bi * (Mathf.PI * 2f / 12f);
                darkHwMb.AxisBox(new Vector3(-Mathf.Sin(ang) * 0.133f, Mathf.Cos(ang) * 0.133f, 1.31f), new Vector3(0.011f, 0.011f, 0.015f));
            }
            float[] swayZs = { 0.44f, -0.48f };
            for (int si = 0; si < swayZs.Length; si++)
            {
                float sz = swayZs[si];
                for (int side = -1; side <= 1; side += 2)
                {
                    darkHwMb.AxisBox(new Vector3(side * 0.072f, 0.124f, sz), new Vector3(0.044f, 0.028f, 0.058f));
                    titHwMb.AxisBox(new Vector3(side * 0.086f, 0.110f, sz), new Vector3(0.022f, 0.022f, 0.036f));
                }
            }
            // Dark recessed intake throat inside front of port ram-air ECS scoop
            darkHwMb.AxisBox(new Vector3(-0.128f, -0.067f, -0.045f), new Vector3(0.036f, 0.028f, 0.014f));
            AddMeshObj(visRoot.transform, "F4E_PaveSpike_HardwareDark", darkHwMb.ToMesh("F4E_PaveSpike_HWDarkMesh"), matDark, Vector3.zero, Quaternion.identity);
            AddMeshObj(visRoot.transform, "F4E_PaveSpike_HardwareTit", titHwMb.ToMesh("F4E_PaveSpike_HWTitMesh"), matTitanium, Vector3.zero, Quaternion.identity);

            // 4. Sculpted Port-Lower Aerodynamic Ram-Air ECS Heat-Exchanger Scoop (cleanly below port stencil!)
            Vector3[] ScoopRing(float z, float xIn, float xOut, float yBot, float yTop) => new[]
            {
                new Vector3(xIn, yBot, z),
                new Vector3(xOut, yBot + 0.006f, z),
                new Vector3(xOut, yTop - 0.006f, z),
                new Vector3(xIn, yTop, z)
            };
            var scoopSections = new[]
            {
                ScoopRing(-0.62f, -0.102f, -0.118f, -0.078f, -0.056f),
                ScoopRing(-0.46f, -0.098f, -0.148f, -0.088f, -0.046f),
                ScoopRing(-0.08f, -0.098f, -0.150f, -0.088f, -0.046f),
                ScoopRing(-0.04f, -0.102f, -0.146f, -0.085f, -0.049f)
            };
            AddMeshObj(visRoot.transform, "F4E_PaveSpike_ECSScoop", BuildLoftedPrismMesh("F4E_PaveSpike_ScoopMesh", scoopSections), matFairing, Vector3.zero, Quaternion.identity);

            // 5. 4 Beveled Swept Trapezoidal Tailcone Cooling / Stabilizing Strakes (45, 135, 225, 315 deg!)
            for (int f = 0; f < 4; f++)
            {
                float ang = (45f + f * 90f) * Mathf.Deg2Rad;
                float dx = Mathf.Cos(ang), dy = Mathf.Sin(ang);
                float tx = -Mathf.Sin(ang), ty = Mathf.Cos(ang);

                Vector3[] FinSec(float rDist, float zTe, float zLe, float halfT)
                {
                    float zMid = 0.5f * (zTe + zLe);
                    float cx = dx * rDist, cy = dy * rDist;
                    return new[]
                    {
                        new Vector3(cx, cy, zTe),
                        new Vector3(cx + tx * halfT, cy + ty * halfT, zMid),
                        new Vector3(cx, cy, zLe),
                        new Vector3(cx - tx * halfT, cy - ty * halfT, zMid)
                    };
                }
                var finSections = new[]
                {
                    FinSec(0.078f, -1.78f, -1.36f, 0.0085f),
                    FinSec(0.132f, -1.77f, -1.46f, 0.0065f),
                    FinSec(0.168f, -1.75f, -1.56f, 0.0030f)
                };
                AddMeshObj(visRoot.transform, "F4E_PaveSpike_TailStrake_" + f, BuildLoftedPrismMesh("F4E_PaveSpike_StrakeMesh_" + f, finSections), matDark, Vector3.zero, Quaternion.identity);
            }

            // 6. WATERTIGHT ARTICULATED 2-AXIS RECESSED OPEN-BAY NOSE OPTICAL GIMBAL HEAD (signature AN/ASQ-153 nose!)
            var gimbalRoll = new GameObject("F4E_PaveSpike_GimbalRoll") { layer = layer };
            gimbalRoll.transform.SetParent(visRoot.transform, false);
            gimbalRoll.transform.localPosition = new Vector3(0f, 0f, 1.44f);
            gimbalRoll.transform.localRotation = Quaternion.identity;

            var gimbalPitch = new GameObject("F4E_PaveSpike_GimbalPitch") { layer = layer };
            gimbalPitch.transform.SetParent(gimbalRoll.transform, false);
            gimbalPitch.transform.localPosition = Vector3.zero;
            gimbalPitch.transform.localRotation = Quaternion.identity;

            // A) Outer sculpted hemispherical aluminum gimbal shell (clean chamfered front aperture rim!)
            var shellOuter = new (float z, float r)[]
            {
                (-0.074f, 0.094f),
                (-0.052f, 0.111f),
                (-0.025f, 0.120f),
                ( 0.005f, 0.123f),
                ( 0.036f, 0.118f),
                ( 0.066f, 0.106f),
                ( 0.088f, 0.092f),
                ( 0.099f, 0.085f)
            };
            AddMeshObj(gimbalPitch.transform, "F4E_PaveSpike_TurretShell", BuildRevolutionMesh("F4E_PaveSpike_TurretShellMesh", shellOuter, 36), matShell, Vector3.zero, Quaternion.identity);

            // Side gimbal pitch-axis trunnion hinge caps (±X)
            var trunTitMb = new CockpitMeshBuilder();
            var trunDarkMb = new CockpitMeshBuilder();
            for (int side = -1; side <= 1; side += 2)
            {
                trunTitMb.AxisBox(new Vector3(side * 0.119f, 0f, 0.005f), new Vector3(0.018f, 0.044f, 0.044f));
                trunDarkMb.AxisBox(new Vector3(side * 0.126f, 0f, 0.005f), new Vector3(0.008f, 0.022f, 0.022f));
            }
            AddMeshObj(gimbalPitch.transform, "F4E_PaveSpike_TrunnionCaps", trunTitMb.ToMesh("F4E_PaveSpike_TrunCapMesh"), matTitanium, Vector3.zero, Quaternion.identity);
            AddMeshObj(gimbalPitch.transform, "F4E_PaveSpike_TrunnionBolts", trunDarkMb.ToMesh("F4E_PaveSpike_TrunBoltMesh"), matDark, Vector3.zero, Quaternion.identity);

            // B) Watertight Recessed Matte-Black Optical Baffle Interior + Brushed-Titanium Front Protective Window Rim
            AddMeshObj(gimbalPitch.transform, "F4E_PaveSpike_OpticBackplate", BuildFlatDiscMesh("F4E_PaveSpike_BackplateMesh", 0.064f, 0.0f, 0.083f, 36, facingPlusZ: true), matOpticBay, Vector3.zero, Quaternion.identity);
            var innerWall = new (float z, float r)[] { (0.062f, 0.081f), (0.103f, 0.080f) };
            AddMeshObj(gimbalPitch.transform, "F4E_PaveSpike_OpticWall", BuildRevolutionMesh("F4E_PaveSpike_OpticWallMesh", innerWall, 36, invertWinding: true), matOpticBay, Vector3.zero, Quaternion.identity);
            var rimOuter = new (float z, float r)[] { (0.096f, 0.087f), (0.105f, 0.0865f) };
            AddMeshObj(gimbalPitch.transform, "F4E_PaveSpike_QuartzRimOuter", BuildRevolutionMesh("F4E_PaveSpike_RimOuterMesh", rimOuter, 36), matTitanium, Vector3.zero, Quaternion.identity);
            AddMeshObj(gimbalPitch.transform, "F4E_PaveSpike_QuartzRimFace", BuildFlatDiscMesh("F4E_PaveSpike_RimFaceMesh", 0.105f, 0.079f, 0.0865f, 36, facingPlusZ: true), matTitanium, Vector3.zero, Quaternion.identity);

            // C) Primary Wide-Aperture TV Vidicon Objective Lens (upper-right inside recessed bay!)
            Vector3 tvPos = new Vector3(0.022f, 0.014f, 0f);
            var tvBarrel = new (float z, float r)[] { (0.062f, 0.0365f), (0.094f, 0.0365f), (0.096f, 0.0335f) };
            AddMeshObj(gimbalPitch.transform, "F4E_PaveSpike_TVBarrel", BuildRevolutionMesh("F4E_PaveSpike_TVBarrelMesh", tvBarrel, 28), matTitanium, tvPos, Quaternion.identity);
            AddMeshObj(gimbalPitch.transform, "F4E_PaveSpike_TVBezel", BuildFlatDiscMesh("F4E_PaveSpike_TVBezelMesh", 0.096f, 0.0295f, 0.0335f, 28, facingPlusZ: true), matDark, tvPos, Quaternion.identity);
            var tvGlass = new (float z, float r)[] { (0.090f, 0.0305f), (0.097f, 0.023f), (0.101f, 0.012f), (0.1025f, 0.001f) };
            AddMeshObj(gimbalPitch.transform, "F4E_PaveSpike_TVLens", BuildRevolutionMesh("F4E_PaveSpike_TVLensMesh", tvGlass, 24), matTvLens, tvPos, Quaternion.identity);

            // D) Secondary Nd:YAG Laser Designator Objective Lens (lower-left — exact name F4E_PaveSpike_LaserEye illuminates emerald when lasing!)
            Vector3 lzPos = new Vector3(-0.025f, -0.020f, 0f);
            var lzBarrel = new (float z, float r)[] { (0.062f, 0.0245f), (0.093f, 0.0245f), (0.095f, 0.0215f) };
            AddMeshObj(gimbalPitch.transform, "F4E_PaveSpike_LaserBarrel", BuildRevolutionMesh("F4E_PaveSpike_LaserBarrelMesh", lzBarrel, 24), matDark, lzPos, Quaternion.identity);
            AddMeshObj(gimbalPitch.transform, "F4E_PaveSpike_LaserBezel", BuildFlatDiscMesh("F4E_PaveSpike_LaserBezelMesh", 0.095f, 0.0180f, 0.0215f, 24, facingPlusZ: true), matTitanium, lzPos, Quaternion.identity);
            var lzGlass = new (float z, float r)[] { (0.089f, 0.019f), (0.096f, 0.013f), (0.099f, 0.001f) };
            AddMeshObj(gimbalPitch.transform, "F4E_PaveSpike_LaserEye", BuildRevolutionMesh("F4E_PaveSpike_LaserEyeMesh", lzGlass, 20), matLaserEye, lzPos, Quaternion.identity);

            // E) Tertiary Compact Amber Laser Receiver / Boresight Optic (upper-left inside recessed bay!)
            Vector3 rxPos = new Vector3(-0.028f, 0.025f, 0f);
            var rxBarrel = new (float z, float r)[] { (0.062f, 0.0145f), (0.092f, 0.0145f), (0.094f, 0.0120f) };
            AddMeshObj(gimbalPitch.transform, "F4E_PaveSpike_RxBarrel", BuildRevolutionMesh("F4E_PaveSpike_RxBarrelMesh", rxBarrel, 18), matTitanium, rxPos, Quaternion.identity);
            var rxGlass = new (float z, float r)[] { (0.089f, 0.012f), (0.0945f, 0.0075f), (0.0965f, 0.001f) };
            AddMeshObj(gimbalPitch.transform, "F4E_PaveSpike_RxLens", BuildRevolutionMesh("F4E_PaveSpike_RxLensMesh", rxGlass, 16), matRxLens, rxPos, Quaternion.identity);
        }

        // =========================================================================
        // 2. FUEL DUMP MAST + WINGTIP NAV DOMES & FIN-CAP BEACON GEOMETRY
        // =========================================================================
        internal static void AttachColdWarExteriorSystems(
            int layer,
            Transform visualRoot,
            Dictionary<string, MeshRenderer> zoneRenderers)
        {
            if (visualRoot == null) return;

            Transform GetZoneParent(string zoneName)
            {
                if (zoneRenderers != null && zoneRenderers.TryGetValue(zoneName, out var mr) && mr != null)
                    return mr.transform;
                return visualRoot;
            }

            // A) 3D Sculpted Tail-Cone JP-4 Fuel Dump Vent Mast (below rudder trailing edge)
            Transform tailConeParent = GetZoneParent("TailConeAft");
            if (tailConeParent.Find("F4E_FuelDump_Mast") == null)
            {
                var mastMat = CreateColdWarLitMat("F4E_FuelDump_MastMat", new Color(0.24f, 0.25f, 0.27f, 1f), 0.78f, 0.50f);
                var mb = new CockpitMeshBuilder();
                // Angled titanium fuel vent pipe sticking cleanly aft-down out of the tail fairing
                mb.TaperedCylinderBetween(new Vector3(0f, 1.355f, -8.80f), new Vector3(0f, 1.298f, -9.09f), 0.026f, 0.019f, 12);
                mb.AxisBox(new Vector3(0f, 1.345f, -8.87f), new Vector3(0.055f, 0.048f, 0.14f)); // fairing collar
                var mastGo = new GameObject("F4E_FuelDump_Mast") { layer = layer };
                mastGo.transform.SetParent(tailConeParent, false);
                mastGo.AddComponent<MeshFilter>().sharedMesh = mb.ToMesh("F4E_FuelDump_MastMesh");
                var mr = mastGo.AddComponent<MeshRenderer>();
                mr.sharedMaterial = mastMat;
                mr.shadowCastingMode = ShadowCastingMode.On;
                mr.receiveShadows = true;

                // Exact tip anchor where JP-4 vapor & Dump-and-Burn torch emit from
                var nozzleTip = new GameObject("F4E_FuelDump_Tip") { layer = layer };
                nozzleTip.transform.SetParent(mastGo.transform, false);
                nozzleTip.transform.localPosition = new Vector3(0f, 1.295f, -9.12f);
                nozzleTip.transform.localRotation = Quaternion.Euler(4f, 180f, 0f); // +Z points straight aft-down into J79 slipstream
            }

            // B) Wingtip Navigation Domes & Fin-Cap Ruby-Red Anti-Collision Beacon (driven strictly by native in-game NavLights)
            Material beaconBaseMat = CreateColdWarLitMat("F4E_Lighting_BeaconBaseMat", new Color(0.14f, 0.15f, 0.16f, 1f), 0.55f, 0.40f);
            // Shared per-aircraft runtime materials will be instanced by F4ColdWarSystemsBehaviour so each jet controls its own lights!
            Material beaconMatTemplate = CreateColdWarLitMat(
                "F4E_Lighting_TailBeaconMat",
                new Color(0.62f, 0.06f, 0.06f, 1f),
                0.20f,
                0.88f,
                Color.black);
            Material navRedMatTemplate = CreateColdWarLitMat(
                "F4E_Lighting_NavRedMat",
                new Color(0.68f, 0.07f, 0.07f, 1f),
                0.20f,
                0.88f,
                Color.black);
            Material navGreenMatTemplate = CreateColdWarLitMat(
                "F4E_Lighting_NavGreenMat",
                new Color(0.07f, 0.62f, 0.16f, 1f),
                0.20f,
                0.88f,
                Color.black);

            // 1. Wingtip Red (Port) / Green (Starboard) Navigation Domes
            Transform tipL = GetZoneParent("WingTipLeft");
            Transform tipR = GetZoneParent("WingTipRight");

            void AttachNavLens(Transform parent, string name, Vector3 pos, Material mat)
            {
                if (parent == null || parent.Find(name) != null) return;
                var go = new GameObject(name) { layer = layer };
                go.transform.SetParent(parent, false);
                go.transform.localPosition = pos;
                go.AddComponent<MeshFilter>().sharedMesh = BuildSphereMesh(name + "_Mesh", 0.036f, 10, 14);
                var mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterial = mat;
                mr.shadowCastingMode = ShadowCastingMode.Off;
                mr.receiveShadows = false;
            }
            AttachNavLens(tipL, "F4E_Lighting_NavLight_L", new Vector3(-5.888f, 0.395f, -3.14f), navRedMatTemplate);
            AttachNavLens(tipR, "F4E_Lighting_NavLight_R", new Vector3( 5.888f, 0.395f, -3.14f), navGreenMatTemplate);

            // 2. Fin-Cap Ruby-Red Anti-Collision Strobe/Rotating Beacon Dome (atop vertical fin cap at Y = 3.41m, Z = -8.18m!)
            Transform finCapZone = GetZoneParent("TailFinCap");
            if (finCapZone.Find("F4E_Lighting_TailBeacon") == null)
            {
                var beaconRoot = new GameObject("F4E_Lighting_TailBeacon") { layer = layer };
                beaconRoot.transform.SetParent(finCapZone, false);
                beaconRoot.transform.localPosition = new Vector3(0f, 3.408f, -8.18f);

                // Dark metallic fairing collar base
                var baseMb = new CockpitMeshBuilder();
                baseMb.TaperedCylinderBetween(new Vector3(0f, -0.015f, 0f), new Vector3(0f, 0.018f, 0f), 0.038f, 0.032f, 14);
                var baseGo = new GameObject("F4E_Lighting_TailBeacon_Base") { layer = layer };
                baseGo.transform.SetParent(beaconRoot.transform, false);
                baseGo.AddComponent<MeshFilter>().sharedMesh = baseMb.ToMesh("F4E_TailBeacon_BaseMesh");
                baseGo.AddComponent<MeshRenderer>().sharedMaterial = beaconBaseMat;

                // Ruby-red glass teardrop beacon lens dome
                var domeGo = new GameObject("F4E_Lighting_TailBeacon_Dome") { layer = layer };
                domeGo.transform.SetParent(beaconRoot.transform, false);
                domeGo.transform.localPosition = new Vector3(0f, 0.034f, 0f);
                domeGo.transform.localScale = new Vector3(0.85f, 1.15f, 1.35f);
                domeGo.AddComponent<MeshFilter>().sharedMesh = BuildSphereMesh("F4E_TailBeacon_DomeMesh", 0.032f, 10, 16);
                var domeMr = domeGo.AddComponent<MeshRenderer>();
                domeMr.sharedMaterial = beaconMatTemplate;
                domeMr.shadowCastingMode = ShadowCastingMode.Off;
                domeMr.receiveShadows = false;
            }
        }
    }

    // =========================================================================
    // BLU-27/B PURE UNGUIDED BALLISTIC BOMB SEEKER & TUMBLING FLIGHT BEHAVIOR
    // =========================================================================
    public class F4UnguidedBombSeeker : MissileSeeker
    {
        public float tangibleDelay = 0.30f;
        public float armDelay = 0.35f;

        private static readonly FieldInfo CurrentFinAreaField =
            typeof(Missile).GetField("currentFinArea", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);

        private bool finsInitialized;
        private bool armTriggered;
        private float tumbleDragFactor = 1f;

        public override string GetSeekerType() => "Unguided";
        public override float GetSeekerThreat() => 0f;
        public override float GetMinSpeed() => 0f;

        public override void Initialize(Unit target, GlobalPosition aimpoint)
        {
            if (missile == null) missile = GetComponent<Missile>();
            targetUnit = null;
            triggerMissileWarning = false;
            proximityFuse = false;
            finsInitialized = false;
            armTriggered = false;
            // Zero-mean natural per-canister drag variance & carpet scatter so mean impact hits dead-on CCIP!
            tumbleDragFactor = UnityEngine.Random.Range(0.90f, 1.10f);

            if (missile == null) return;
            if (missile.IsServer && missile.targetID.IsValid)
            {
                missile.SetTarget(null);
            }

            if (missile.IsServer && missile.rb != null)
            {
                Vector3 fwd = missile.rb.linearVelocity.sqrMagnitude > 9f
                    ? missile.rb.linearVelocity.normalized
                    : missile.transform.forward;
                Vector3 right = Vector3.Cross(Vector3.up, fwd);
                if (right.sqrMagnitude < 0.01f) right = missile.transform.right;
                right.Normalize();

                Vector3 scatterVel =
                    right * UnityEngine.Random.Range(-6.5f, 6.5f) +
                    fwd * UnityEngine.Random.Range(-4.5f, 4.5f) +
                    Vector3.up * UnityEngine.Random.Range(-1.2f, 1.2f);
                missile.rb.linearVelocity += scatterVel;
            }
            AlignAimpointToBallisticVelocity();
        }

        public override void Seek()
        {
            if (missile == null || missile.disabled) return;

            if (missile.IsServer && missile.targetID.IsValid)
            {
                missile.SetTarget(null);
            }

            if (!finsInitialized)
            {
                finsInitialized = true;
                missile.DeployFins();
                if (CurrentFinAreaField != null)
                {
                    float baseFin = missile.GetFinArea();
                    CurrentFinAreaField.SetValue(missile, baseFin * tumbleDragFactor);
                }
            }

            if (!missile.IsTangible() && missile.timeSinceSpawn >= tangibleDelay)
            {
                missile.SetTangible(true);
            }

            if (!armTriggered && missile.timeSinceSpawn >= armDelay)
            {
                armTriggered = true;
                missile.Arm();
            }

            // Keep physics body weathercocked at ~0° AoA along relative airflow (zero lift / zero target steering)
            // so the falling canister follows a pure unguided gravity+drag arc matching the HUD CCIP pipper!
            AlignAimpointToBallisticVelocity();
        }

        private void AlignAimpointToBallisticVelocity()
        {
            if (missile == null) return;
            Vector3 airVel = missile.rb != null ? missile.rb.linearVelocity : missile.transform.forward * 100f;
            if (NetworkSceneSingleton<LevelInfo>.i != null)
            {
                airVel -= NetworkSceneSingleton<LevelInfo>.i.GetWind(missile.GlobalPosition());
            }
            if (airVel.sqrMagnitude > 1f)
            {
                missile.SetAimpoint(missile.GlobalPosition() + airVel.normalized * 1000f, Vector3.zero);
            }
        }
    }

    public class F4NapalmBombBehavior : MonoBehaviour
    {
        public Transform meshPivot;
        internal Vector3 lastVelocity = Vector3.forward * 180f;
        internal bool infernoSpawned;

        private Rigidbody rb;
        private Vector3 tumbleAxis;
        private float tumbleSpeedDeg;
        private float elapsed;

        private void Awake()
        {
            rb = GetComponent<Rigidbody>();
            if (meshPivot == null) meshPivot = transform.Find("F4E_Napalm_MeshPivot");
            // Finless napalm canisters pitch nose-over-tail unpredictably on release!
            float dir = UnityEngine.Random.value > 0.5f ? 1f : -1f;
            tumbleAxis = new Vector3(dir, UnityEngine.Random.Range(-0.28f, 0.28f), UnityEngine.Random.Range(-0.22f, 0.22f)).normalized;
            tumbleSpeedDeg = UnityEngine.Random.Range(155f, 245f);
        }

        private void Update()
        {
            elapsed += Time.deltaTime;
            if (rb != null && rb.linearVelocity.sqrMagnitude > 25f)
            {
                lastVelocity = rb.linearVelocity;
            }
            if (meshPivot != null && elapsed > 0.16f)
            {
                // Ramp tumble smoothly right after clearing the ejector rack (physics RB keeps exact CCIP ballistic arc!)
                float ramp = Mathf.Clamp01((elapsed - 0.16f) / 0.55f);
                meshPivot.Rotate(tumbleAxis, tumbleSpeedDeg * ramp * Time.deltaTime, Space.Self);
            }
        }
    }

    // =========================================================================
    // CLEAN SINGLE-LEADER ROTARY AUDIO CONTROLLER FOR F-4E EXTERNAL GUN PODS
    // Eliminates vanilla Gun.ShotSound/LoopSounds high-FPS fireStart/fireEnd
    // stuttering, multi-bullet single-tick transient overlap, Unit.SetSoundsMuted
    // unmuting sibling pods, and multi-pod identical-clip comb-filtering!
    // =========================================================================
    public class F4GunPodAudioTag : MonoBehaviour
    {
        private static readonly FieldInfo GunSourcesField =
            typeof(Gun).GetField("sources", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        private static readonly FieldInfo GunFireIntervalField =
            typeof(Gun).GetField("fireInterval", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        private static readonly FieldInfo WeaponStationField =
            typeof(Weapon).GetField("weaponStation", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        private static readonly FieldInfo AttachedUnitField =
            typeof(Weapon).GetField("attachedUnit", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);

        public float targetPitch = 1.0f;
        public float baseVolume = 0.42f;
        public AudioClip startClip;
        public AudioClip sustainedClip;
        public AudioClip endClip;

        private Gun cachedGun;
        private bool isFiringAudio;
        private float burstStartTime;
        private float lastShotTime = -10f;
        private float lastStartOneShotTime = -10f;
        private float lastEndOneShotTime = -10f;
        private float currentPitch = 0.86f;
        private float fadeGain;
        private int activePodCount = 1;

        public void Configure(float pitch, float vol, AudioClip start, AudioClip sustained, AudioClip end)
        {
            targetPitch = Mathf.Clamp(pitch, 0.55f, 1.85f);
            baseVolume = Mathf.Clamp(vol, 0.15f, 0.65f);
            startClip = start;
            sustainedClip = sustained;
            endClip = end;
            currentPitch = targetPitch * 0.86f;
        }

        private void Awake()
        {
            cachedGun = GetComponent<Gun>();
        }

        private AudioSource[] GetSources()
        {
            if (cachedGun == null) cachedGun = GetComponent<Gun>();
            if (cachedGun == null || GunSourcesField == null) return null;
            return GunSourcesField.GetValue(cachedGun) as AudioSource[];
        }

        private float GetLeaderVolume(int podCount)
        {
            int c = Mathf.Max(1, podCount);
            float scale = 1f + 0.08f * Mathf.Log(c);
            return Mathf.Min(baseVolume * scale, 0.55f);
        }

        public static void HandlePodShot(Gun firingGun)
        {
            if (firingGun == null) return;
            var firingTag = firingGun.GetComponent<F4GunPodAudioTag>();
            if (firingTag == null) return;

            var unit = AttachedUnitField != null ? AttachedUnitField.GetValue(firingGun) as Unit : null;
            if (unit != null && unit.displayDetail < 1f) return;

            // Dynamically select ONE active audio leader across all sibling pods in this WeaponStation.
            // Secondary pods stay completely silent (never Play/PlayOneShot), eliminating comb-filtering,
            // volume stacking, and Unit.SetSoundsMuted(false) re-enabling muted pods!
            F4GunPodAudioTag leader = firingTag;
            int activeCount = 1;

            var ws = WeaponStationField != null ? WeaponStationField.GetValue(firingGun) as WeaponStation : null;
            if (ws != null && ws.Weapons != null && ws.Weapons.Count > 1)
            {
                F4GunPodAudioTag firstAlive = null;
                int aliveCount = 0;
                for (int i = 0; i < ws.Weapons.Count; i++)
                {
                    if (ws.Weapons[i] is Gun sg && sg != null && sg.ammo > 0 && sg.IsAttached())
                    {
                        var st = sg.GetComponent<F4GunPodAudioTag>();
                        if (st != null)
                        {
                            aliveCount++;
                            if (firstAlive == null) firstAlive = st;
                        }
                    }
                }
                if (firstAlive != null)
                {
                    leader = firstAlive;
                    activeCount = Mathf.Max(1, aliveCount);
                }
            }

            leader.RecordLeaderShot(Time.timeSinceLevelLoad, activeCount);
        }

        private void RecordLeaderShot(float now, int podCount)
        {
            lastShotTime = now;
            activePodCount = Mathf.Max(1, podCount);

            var srcs = GetSources();
            if (srcs == null || srcs.Length < 2 || srcs[0] == null || srcs[1] == null) return;

            float leaderVol = GetLeaderVolume(activePodCount);

            if (!isFiringAudio)
            {
                isFiringAudio = true;
                burstStartTime = now;
                fadeGain = 0f;
                currentPitch = targetPitch * 0.86f;

                if (startClip != null && (now - lastStartOneShotTime) >= 0.14f)
                {
                    lastStartOneShotTime = now;
                    srcs[0].pitch = targetPitch;
                    srcs[0].volume = leaderVol * 0.85f;
                    srcs[0].PlayOneShot(startClip);
                }

                if (sustainedClip != null)
                {
                    if (srcs[1].clip != sustainedClip) srcs[1].clip = sustainedClip;
                    srcs[1].loop = true;
                    srcs[1].pitch = currentPitch;
                    srcs[1].volume = 0f;
                    if (!srcs[1].isPlaying)
                    {
                        srcs[1].Play();
                        if (sustainedClip.length > 0.1f)
                            srcs[1].time = UnityEngine.Random.Range(0f, sustainedClip.length * 0.80f);
                    }
                }
            }
        }

        private void Update()
        {
            var srcs = GetSources();
            if (srcs == null || srcs.Length < 2) return;

            if (!isFiringAudio)
            {
                // Safety: ensure loop is never left running on non-leader or idle pods
                if (srcs[1] != null && srcs[1].isPlaying)
                    srcs[1].Stop();
                return;
            }

            float now = Time.timeSinceLevelLoad;
            float fireInterval = (cachedGun != null && GunFireIntervalField != null)
                ? (float)GunFireIntervalField.GetValue(cachedGun)
                : 0.02f;
            // Generous FPS-independent hold window (>= 95ms, >= 2.8x fireInterval, >= 3.5x physics step)
            // prevents mid-burst fireEnd/fireStart stuttering at high FPS (especially 2400 RPM GPU-5/A)!
            float stopGrace = Mathf.Max(0.095f, fireInterval * 2.8f, Time.fixedDeltaTime * 3.5f);

            bool shouldStop = (now - lastShotTime) > stopGrace ||
                              cachedGun == null ||
                              !cachedGun.IsAttached();

            if (shouldStop)
            {
                StopBurstAudio(playEndTransient: true);
                return;
            }

            float dt = Time.deltaTime;
            currentPitch = Mathf.MoveTowards(currentPitch, targetPitch, 2.6f * dt);
            fadeGain = Mathf.MoveTowards(fadeGain, 1f, dt / 0.028f);

            float leaderVol = GetLeaderVolume(activePodCount);
            if (srcs[1] != null)
            {
                srcs[1].pitch = currentPitch;
                srcs[1].volume = leaderVol * fadeGain;
            }
        }

        private void StopBurstAudio(bool playEndTransient)
        {
            float now = Time.timeSinceLevelLoad;
            float burstDur = now - burstStartTime;
            isFiringAudio = false;
            fadeGain = 0f;

            var srcs = GetSources();
            if (srcs == null || srcs.Length < 2) return;

            if (srcs[1] != null && srcs[1].isPlaying)
                srcs[1].Stop();

            if (playEndTransient && endClip != null && srcs[0] != null &&
                burstDur >= 0.055f && (now - lastEndOneShotTime) >= 0.14f)
            {
                lastEndOneShotTime = now;
                srcs[0].pitch = targetPitch;
                srcs[0].volume = GetLeaderVolume(activePodCount) * 0.85f;
                srcs[0].PlayOneShot(endClip);
            }
        }

        private void OnDisable()
        {
            if (isFiringAudio) StopBurstAudio(playEndTransient: false);
        }

        private void OnDestroy()
        {
            if (isFiringAudio) StopBurstAudio(playEndTransient: false);
        }
    }

    [HarmonyPatch(typeof(Gun), "ShotSound")]
    public static class Patch_Gun_F4PodShotSound
    {
        [HarmonyPrefix]
        public static bool Prefix(Gun __instance)
        {
            if (__instance == null) return true;
            if (__instance.GetComponent<F4GunPodAudioTag>() == null) return true;
            F4GunPodAudioTag.HandlePodShot(__instance);
            return false;
        }
    }

    [HarmonyPatch(typeof(Gun), "LoopSounds")]
    public static class Patch_Gun_F4PodLoopSounds
    {
        [HarmonyPrefix]
        public static bool Prefix(Gun __instance)
        {
            if (__instance == null) return true;
            return __instance.GetComponent<F4GunPodAudioTag>() == null;
        }
    }

    // =========================================================================
    // EXACT HIGH-DRAG CCIP BALLISTIC INTEGRATOR FOR BLU-27/B NAPALM
    // Vanilla HUDBombingState.CCIPTrajectory uses coarse 0.54s+ forward Euler
    // steps, frozen release-altitude density, and ignores wind & transonic wave
    // drag, causing high-drag BLU-27/B canisters to land well short of the pipper.
    // This patch matches Missile.ServerFixedUpdate() + Missile.ApplyAero() 1:1.
    // =========================================================================
    [HarmonyPatch(typeof(HUDBombingState), "CCIPTrajectory")]
    public static class Patch_HUDBombingState_NapalmCCIP
    {
        private static readonly FieldInfo WsField =
            typeof(HUDBombingState).GetField("weaponStation", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        private static readonly FieldInfo LastCheckField =
            typeof(HUDBombingState).GetField("lastCCIPCheck", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        private static readonly FieldInfo DragCoefField =
            typeof(HUDBombingState).GetField("dragCoef", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        private static readonly FieldInfo FinAreaField =
            typeof(HUDBombingState).GetField("finArea", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        private static readonly FieldInfo MassField =
            typeof(HUDBombingState).GetField("mass", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        private static readonly FieldInfo ImpactPointField =
            typeof(HUDBombingState).GetField("ccipImpactPoint", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        private static readonly FieldInfo PipperField =
            typeof(HUDBombingState).GetField("ccipPipper", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        private static readonly FieldInfo LineField =
            typeof(HUDBombingState).GetField("ccipLine", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        private static readonly FieldInfo FallTimeField =
            typeof(HUDBombingState).GetField("ccipFallTime", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        private static readonly FieldInfo SupersonicDragField =
            typeof(Missile).GetField("supersonicDrag", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        private static readonly FieldInfo LauncherEjectVelField =
            typeof(MissileLauncher).GetField("ejectionVelocity", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);

        [HarmonyPrefix]
        public static bool Prefix(HUDBombingState __instance, Aircraft aircraft)
        {
            if (__instance == null || aircraft == null) return true;
            var ws = WsField != null ? WsField.GetValue(__instance) as WeaponStation : null;
            if (ws == null || !F4Loader.IsNapalmWeaponInfo(ws.WeaponInfo)) return true;

            float now = Time.timeSinceLevelLoad;
            float lastCheck = LastCheckField != null ? (float)LastCheckField.GetValue(__instance) : -10f;
            if (now - lastCheck < 0.033f) return false;
            LastCheckField?.SetValue(__instance, now);

            float dragCoef = DragCoefField != null ? (float)DragCoefField.GetValue(__instance) : 0.70f;
            float finArea  = FinAreaField  != null ? (float)FinAreaField.GetValue(__instance)  : 0.48f;
            float mass     = MassField     != null ? Mathf.Max(10f, (float)MassField.GetValue(__instance)) : 250f;
            float supersonicDrag = 0.28f;
            try
            {
                var misPrefab = ws.WeaponInfo.weaponPrefab != null ? ws.WeaponInfo.weaponPrefab.GetComponent<Missile>() : null;
                if (misPrefab != null && SupersonicDragField != null)
                    supersonicDrag = (float)SupersonicDragField.GetValue(misPrefab);
            }
            catch { }

            // Release position & velocity matching MountedMissile / MissileLauncher launch state
            GlobalPosition pos = aircraft.GlobalPosition() - aircraft.transform.up * 1.15f;
            Vector3 vel = aircraft.rb != null ? aircraft.rb.linearVelocity : aircraft.transform.forward * 150f;
            if (ws.Weapons != null && LauncherEjectVelField != null)
            {
                for (int i = 0; i < ws.Weapons.Count; i++)
                {
                    if (ws.Weapons[i] is MissileLauncher ml && ml != null && ml.IsAttached() && ml.GetAmmoTotal() > 0)
                    {
                        Vector3 ej = (Vector3)LauncherEjectVelField.GetValue(ml);
                        if (ej.sqrMagnitude > 0.001f)
                            vel += aircraft.transform.TransformVector(ej);
                        break;
                    }
                }
            }

            var densityCurve = GameAssets.i != null ? GameAssets.i.airDensityAltitude : null;
            var levelInfo = NetworkSceneSingleton<LevelInfo>.i;
            int rayMask = ~(int)PhysicsLayers.ExclusionZonesMask;
            float halfDragOverMass = 0.5f * dragCoef * finArea / mass;

            const float subDt = 0.04f;
            const int maxSteps = 500; // up to 20s flight time
            GlobalPosition prevCheckPos = pos;
            float prevCheckTime = 0f;
            float simTime = 0f;
            bool foundHit = false;
            GlobalPosition hitPos = pos;
            float hitTime = 0f;

            for (int step = 1; step <= maxSteps; step++)
            {
                float altM = Mathf.Max(0f, pos.y);
                float airDensity = densityCurve != null ? densityCurve.Evaluate(altM * 0.001f) : LevelInfo.GetAirDensity(altM);
                Vector3 wind = levelInfo != null ? levelInfo.GetWind(pos) : Vector3.zero;
                Vector3 airVel = vel - wind;
                float airSpdSq = airVel.sqrMagnitude;

                Vector3 dragAccel = Vector3.zero;
                if (airSpdSq > 1e-4f)
                {
                    float dragMag = halfDragOverMass * airDensity * airSpdSq;
                    if (supersonicDrag > 0f)
                    {
                        float speed = vel.magnitude;
                        float sos = LevelInfo.GetSpeedOfSound(altM);
                        const float band = 0.1f;
                        if (speed > (1f + band) * sos)
                        {
                            dragMag *= (1f + supersonicDrag);
                        }
                        else if (speed > (1f - band) * sos)
                        {
                            float transPeak = supersonicDrag + 0.15f;
                            float dist = Mathf.Min(Mathf.Abs(sos - speed) / sos, band);
                            float u = (band - dist) / band;
                            dragMag *= (1f + u * u * u * transPeak);
                        }
                    }
                    dragAccel = (-airVel / Mathf.Sqrt(airSpdSq)) * dragMag;
                }

                // Semi-implicit Euler matching Unity Rigidbody + Missile.ApplyAero()
                vel += (Vector3.down * 9.81f + dragAccel) * subDt;
                pos += vel * subDt;
                simTime += subDt;

                bool hitWater = pos.y <= 0f;
                bool doRay = hitWater || (step % 4 == 0 && simTime >= 0.20f);
                if (!doRay) continue;

                Vector3 p0Local = prevCheckPos.ToLocalPosition();
                Vector3 p1Local = pos.ToLocalPosition();
                if (Physics.Linecast(p0Local, p1Local, out RaycastHit hit, rayMask, QueryTriggerInteraction.Ignore))
                {
                    bool hitSelf = hit.collider != null && hit.collider.GetComponentInParent<Aircraft>() == aircraft;
                    if (!hitSelf)
                    {
                        float segLen = Vector3.Distance(p0Local, p1Local);
                        float frac = segLen > 1e-3f ? Mathf.Clamp01(hit.distance / segLen) : 1f;
                        hitPos = hit.point.ToGlobalPosition();
                        hitTime = Mathf.Lerp(prevCheckTime, simTime, frac);
                        foundHit = true;
                        break;
                    }
                }

                if (hitWater)
                {
                    float dy = prevCheckPos.y - pos.y;
                    float frac = dy > 1e-3f ? Mathf.Clamp01(prevCheckPos.y / dy) : 1f;
                    hitPos = prevCheckPos + (pos - prevCheckPos) * frac;
                    hitPos.y = 0f;
                    hitTime = Mathf.Lerp(prevCheckTime, simTime, frac);
                    foundHit = true;
                    break;
                }

                prevCheckPos = pos;
                prevCheckTime = simTime;
            }

            if (foundHit)
            {
                ImpactPointField?.SetValue(__instance, hitPos);
            }

            var pipper = PipperField != null ? PipperField.GetValue(__instance) as UnityEngine.UI.Image : null;
            var line   = LineField   != null ? LineField.GetValue(__instance)   as UnityEngine.UI.Image : null;
            var tofTxt = FallTimeField != null ? FallTimeField.GetValue(__instance) as TMPro.TextMeshProUGUI : null;
            if (pipper != null) pipper.enabled = foundHit;
            if (line   != null) line.enabled   = foundHit;
            if (tofTxt != null)
            {
                tofTxt.enabled = foundHit;
                if (foundHit) tofTxt.text = $"ToF {hitTime:F1}";
            }

            return false;
        }
    }

    // Remove vanilla UpdatePipperPosition's hardcoded "+ aircraft.rb.velocity * 0.3f" dive-skewing lead offset
    // for BLU-27/B Napalm (since our 30 Hz high-drag CCIP updates with near-zero lag and smooths cleanly).
    [HarmonyPatch(typeof(HUDBombingState), "UpdatePipperPosition")]
    public static class Patch_HUDBombingState_NapalmPipperLead
    {
        private static readonly FieldInfo WsField =
            typeof(HUDBombingState).GetField("weaponStation", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        private static readonly FieldInfo ImpactPointField =
            typeof(HUDBombingState).GetField("ccipImpactPoint", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        private static readonly FieldInfo SmoothedField =
            typeof(HUDBombingState).GetField("ccipImpactPointSmoothed", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);

        public struct NapalmPipperState
        {
            public bool active;
            public GlobalPosition savedImpact;
        }

        [HarmonyPrefix]
        public static void Prefix(HUDBombingState __instance, Aircraft aircraft, out NapalmPipperState __state)
        {
            __state = default;
            if (__instance == null || aircraft == null || aircraft.rb == null) return;
            var ws = WsField != null ? WsField.GetValue(__instance) as WeaponStation : null;
            if (ws == null || !F4Loader.IsNapalmWeaponInfo(ws.WeaponInfo)) return;

            if (ImpactPointField == null || SmoothedField == null) return;
            GlobalPosition exactImpact = (GlobalPosition)ImpactPointField.GetValue(__instance);
            __state.savedImpact = exactImpact;
            __state.active = true;

            // Cancel vanilla's "+ aircraft.rb.velocity * 0.3f" lead bias (which pushes pipper underground in dives!)
            // and apply crisp, lag-free smoothing directly toward the exact ground impact point.
            Vector3 curSmoothed = (Vector3)SmoothedField.GetValue(__instance);
            Vector3 targetVec = exactImpact.AsVector3();
            float lerpT = (curSmoothed - targetVec).sqrMagnitude > 250000f ? 1f : Mathf.Clamp01(18f * Time.deltaTime);
            SmoothedField.SetValue(__instance, Vector3.Lerp(curSmoothed, targetVec, lerpT));

            GlobalPosition compensated = exactImpact - aircraft.rb.linearVelocity * 0.3f;
            ImpactPointField.SetValue(__instance, compensated);
        }

        [HarmonyPostfix]
        public static void Postfix(HUDBombingState __instance, NapalmPipperState __state)
        {
            if (__state.active && __instance != null && ImpactPointField != null)
            {
                ImpactPointField.SetValue(__instance, __state.savedImpact);
            }
        }
    }

    [HarmonyPatch(typeof(HUDBoresightState), "SetHUDWeaponState")]
    public static class Patch_HUDBoresightState_NormalizeMultiGunDir
    {
        private static readonly FieldInfo GunDirRelField =
            typeof(HUDBoresightState).GetField("gunDirectionRelative", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);

        [HarmonyPostfix]
        public static void Postfix(HUDBoresightState __instance)
        {
            if (__instance == null || GunDirRelField == null) return;
            try
            {
                Vector3 dir = (Vector3)GunDirRelField.GetValue(__instance);
                if (dir.sqrMagnitude > 0.0001f)
                {
                    GunDirRelField.SetValue(__instance, dir.normalized);
                }
            }
            catch { }
        }
    }

    [HarmonyPatch(typeof(Missile), "UserCode_RpcDetonate_897349600")]
    public static class Patch_Missile_NapalmDetonate
    {
        [HarmonyPostfix]
        public static void Postfix(Missile __instance, bool armed)
        {
            if (__instance == null) return;
            var napalm = __instance.GetComponent<F4NapalmBombBehavior>();
            if (napalm == null || napalm.infernoSpawned) return;
            if (__instance.timeSinceSpawn < 0.18f && !armed) return;
            napalm.infernoSpawned = true;

            try
            {
                Vector3 impactPos = __instance.transform.position;
                Vector3 fwdVel = napalm.lastVelocity;
                if (fwdVel.sqrMagnitude < 4f) fwdVel = __instance.transform.forward * 140f;

                PersistentID ownerId = PersistentID.None;
                if (__instance.owner != null)
                {
                    ownerId = __instance.owner.persistentID;
                }
                else
                {
                    try { ownerId = Traverse.Create(__instance).Field("ownerID").GetValue<PersistentID>(); } catch { }
                }

                bool applyServerDamage = __instance.IsServer;
                F4NapalmInfernoZone.Spawn(impactPos, fwdVel, ownerId, applyServerDamage);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[BLU-27/B] Napalm inferno spawn warning: " + ex.Message);
            }
        }
    }

    public class F4NapalmInfernoZone : MonoBehaviour
    {
        private const int MaxActiveZones = 20;
        private const int MaxActiveLights = 6;
        private const int OvalFireballCount = 9;
        private const int OvalGroundFireCount = 7;
        private const float TotalBurnDuration = 55.0f;

        private static readonly List<F4NapalmInfernoZone> ActiveZones = new List<F4NapalmInfernoZone>();
        private static readonly Collider[] OverlapBuf = new Collider[128];
        private static readonly RaycastHit[] GroundRayBuf = new RaycastHit[8];
        private static readonly HashSet<IDamageable> DamagedThisTick = new HashSet<IDamageable>();

        // Native Nuclear Option AAA jet-fuel fireball, persistent fuel fire, and soft scorch decal material!
        private static GameObject NativeFuelFireballPrefab;
        private static GameObject NativeFuelFirePrefab;
        private static Material NativeScorchDecalMaterial;
        private static AudioClip CachedSplashWhooshClip;
        private static AudioClip CachedFireRoarLoopClip;

        private static readonly FieldInfo FuelTankFireballField =
            typeof(FuelTank).GetField("fireball", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        private static readonly FieldInfo FuelTankFireEffectField =
            typeof(FuelTank).GetField("fireEffect", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        private static readonly FieldInfo DpFireDamageField =
            typeof(DamageParticles).GetField("fireDamage", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        private static readonly FieldInfo DpFireLifetimeField =
            typeof(DamageParticles).GetField("fireLifetime", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        private static readonly FieldInfo DpFireLightField =
            typeof(DamageParticles).GetField("fireLight", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        private static readonly FieldInfo DecalSpawnerMatField =
            typeof(DecalSpawner).GetField("decalMaterial", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);

        private Vector3[] fireballLocalPos;
        private float[] fireballScales;
        private float[] fireballDelays;
        private bool[] fireballSpawned;

        private Vector3[] groundFireLocalPos;
        private float[] groundFireScales;
        private float[] groundFireDelays;
        private bool[] groundFireSpawned;
        private readonly List<GameObject> spawnedNativeVfx = new List<GameObject>();
        private readonly List<ParticleSystem> groundFireLoopSystems = new List<ParticleSystem>();
        private readonly List<float> groundFireBaseRates = new List<float>();

        private Vector3 horizForward;
        private float impactSpeedScale;
        private PersistentID ownerID;
        private bool applyServerDamage;
        private bool allowLightOnZone;
        private Light infernoLight;
        private AudioSource roarAudio;
        private float age;
        private float nextDamageTick;
        private float baseLightIntensity;
        private bool initialFlashDone;
        private bool acceleratedFade;

        private static bool IsDisallowedVfxName(string nm)
        {
            if (string.IsNullOrEmpty(nm)) return false;
            return nm.IndexOf("ufo", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   nm.IndexOf("alien", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   nm.IndexOf("plasma", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   nm.IndexOf("purple", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   nm.IndexOf("blue", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   nm.IndexOf("green", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   nm.IndexOf("saucer", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   nm.IndexOf("nuke", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   nm.IndexOf("nuclear", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        public static void HarvestNativeScorchMaterial(GameObject bombTerrainFx)
        {
            if (NativeScorchDecalMaterial != null || bombTerrainFx == null) return;
            try
            {
                var spawner = bombTerrainFx.GetComponentInChildren<DecalSpawner>(true);
                if (spawner != null && DecalSpawnerMatField != null)
                {
                    NativeScorchDecalMaterial = DecalSpawnerMatField.GetValue(spawner) as Material;
                }
            }
            catch { }
        }

        public static void HarvestNativeFuelVfx(Encyclopedia enc)
        {
            if (NativeFuelFireballPrefab != null && NativeFuelFirePrefab != null) return;

            try
            {
                // Strictly pick REAL conventional jet aircraft fuel fireballs (NEVER the secret Easter-egg alien UFO purple plasma!)
                if (enc != null && enc.aircraft != null)
                {
                    int ScoreAircraft(AircraftDefinition a)
                    {
                        string tag = (a.jsonKey ?? "") + " " + (a.name ?? "") + " " + (a.unitName ?? "");
                        if (IsDisallowedVfxName(tag)) return -10000;
                        if (tag.IndexOf("FastBomber1", StringComparison.OrdinalIgnoreCase) >= 0 || tag.IndexOf("Darkreach", StringComparison.OrdinalIgnoreCase) >= 0) return 5000;
                        if (tag.IndexOf("Multirole1", StringComparison.OrdinalIgnoreCase) >= 0 || tag.IndexOf("Revoker", StringComparison.OrdinalIgnoreCase) >= 0) return 4500;
                        if (tag.IndexOf("Fighter1", StringComparison.OrdinalIgnoreCase) >= 0 || tag.IndexOf("Ifrit", StringComparison.OrdinalIgnoreCase) >= 0) return 4200;
                        if (tag.IndexOf("CAS1", StringComparison.OrdinalIgnoreCase) >= 0 || tag.IndexOf("Brawler", StringComparison.OrdinalIgnoreCase) >= 0) return 4000;
                        if (tag.IndexOf("Attack1", StringComparison.OrdinalIgnoreCase) >= 0 || tag.IndexOf("Compass", StringComparison.OrdinalIgnoreCase) >= 0) return 3800;
                        if (tag.IndexOf("EW1", StringComparison.OrdinalIgnoreCase) >= 0 || tag.IndexOf("Medusa", StringComparison.OrdinalIgnoreCase) >= 0) return 3600;
                        if (tag.IndexOf("COIN", StringComparison.OrdinalIgnoreCase) >= 0 || tag.IndexOf("Cricket", StringComparison.OrdinalIgnoreCase) >= 0) return 3400;
                        return Mathf.RoundToInt(Mathf.Min(a.mass, 30000f) * 0.05f);
                    }

                    var ordered = enc.aircraft
                        .Where(a => a != null && a.unitPrefab != null && (F4Loader.F4Definition == null || a != F4Loader.F4Definition))
                        .OrderByDescending(ScoreAircraft)
                        .ToList();

                    for (int i = 0; i < ordered.Count; i++)
                    {
                        if (ScoreAircraft(ordered[i]) < 0) continue;
                        var tanks = ordered[i].unitPrefab.GetComponentsInChildren<FuelTank>(true);
                        for (int t = 0; t < tanks.Length; t++)
                        {
                            var ft = tanks[t];
                            if (ft == null) continue;
                            if (NativeFuelFireballPrefab == null && FuelTankFireballField != null)
                            {
                                var cand = FuelTankFireballField.GetValue(ft) as GameObject;
                                if (cand != null && !IsDisallowedVfxName(cand.name))
                                    NativeFuelFireballPrefab = cand;
                            }
                            if (NativeFuelFirePrefab == null && FuelTankFireEffectField != null)
                            {
                                var cand = FuelTankFireEffectField.GetValue(ft) as GameObject;
                                if (cand != null && !IsDisallowedVfxName(cand.name))
                                    NativeFuelFirePrefab = cand;
                            }
                            if (NativeFuelFireballPrefab != null && NativeFuelFirePrefab != null) break;
                        }
                        if (NativeFuelFireballPrefab != null && NativeFuelFirePrefab != null) break;
                    }
                }

                if (NativeFuelFireballPrefab == null || NativeFuelFirePrefab == null)
                {
                    foreach (var ft in Resources.FindObjectsOfTypeAll<FuelTank>())
                    {
                        if (ft == null) continue;
                        if (NativeFuelFireballPrefab == null && FuelTankFireballField != null)
                        {
                            var cand = FuelTankFireballField.GetValue(ft) as GameObject;
                            if (cand != null && !IsDisallowedVfxName(cand.name))
                                NativeFuelFireballPrefab = cand;
                        }
                        if (NativeFuelFirePrefab == null && FuelTankFireEffectField != null)
                        {
                            var cand = FuelTankFireEffectField.GetValue(ft) as GameObject;
                            if (cand != null && !IsDisallowedVfxName(cand.name))
                                NativeFuelFirePrefab = cand;
                        }
                        if (NativeFuelFireballPrefab != null && NativeFuelFirePrefab != null) break;
                    }
                }

                Plugin.Log.LogInfo($"[BLU-27/B] Harvested native fuel VFX: fireball='{NativeFuelFireballPrefab?.name ?? "null"}', fireEffect='{NativeFuelFirePrefab?.name ?? "null"}', scorchMat='{NativeScorchDecalMaterial?.name ?? "null"}'.");
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[BLU-27/B] Native fuel VFX harvest warning: " + ex.Message);
            }
        }

        public static void Spawn(Vector3 impactWorldPos, Vector3 impactVelocity, PersistentID ownerId, bool isServer)
        {
            if (NativeFuelFireballPrefab == null || NativeFuelFirePrefab == null)
                HarvestNativeFuelVfx(null);
            EnsureSharedAudio();

            for (int i = ActiveZones.Count - 1; i >= 0; i--)
                if (ActiveZones[i] == null) ActiveZones.RemoveAt(i);
            while (ActiveZones.Count >= MaxActiveZones)
            {
                var oldest = ActiveZones[0];
                ActiveZones.RemoveAt(0);
                if (oldest != null) oldest.acceleratedFade = true;
            }

            Vector3 horizDir = Vector3.ProjectOnPlane(impactVelocity, Vector3.up);
            if (horizDir.sqrMagnitude < 1f) horizDir = UnityEngine.Random.onUnitSphere;
            horizDir.y = 0f;
            horizDir.Normalize();

            float speedScale = Mathf.Clamp(impactVelocity.magnitude / 145f, 0.88f, 1.35f);
            Vector3 impactSnapped = SnapToGroundOrWater(impactWorldPos);

            var go = new GameObject("F4E_Napalm_InfernoZone");
            Transform datumParent = Datum.origin;
            if (datumParent != null) go.transform.SetParent(datumParent, false);
            go.transform.position = impactSnapped;
            go.transform.rotation = Quaternion.LookRotation(horizDir, Vector3.up);

            var zone = go.AddComponent<F4NapalmInfernoZone>();
            zone.Initialize(horizDir, speedScale, ownerId, isServer);
            ActiveZones.Add(zone);
        }

        private static Vector3 SnapToGroundOrWater(Vector3 worldPos)
        {
            float seaY = Datum.LocalSeaY;
            Vector3 origin = new Vector3(worldPos.x, Mathf.Max(worldPos.y, seaY) + 28f, worldPos.z);
            int hits = Physics.RaycastNonAlloc(origin, Vector3.down, GroundRayBuf, 120f, ~0, QueryTriggerInteraction.Ignore);
            float bestY = float.NegativeInfinity;
            for (int i = 0; i < hits; i++)
            {
                var col = GroundRayBuf[i].collider;
                if (col == null) continue;
                if (col.GetComponentInParent<Aircraft>() != null || col.GetComponentInParent<Missile>() != null) continue;
                float hy = GroundRayBuf[i].point.y;
                if (hy > bestY && hy <= worldPos.y + 20f)
                    bestY = hy;
            }

            float finalY = float.IsNegativeInfinity(bestY) ? Mathf.Max(worldPos.y, seaY + 0.35f) : Mathf.Max(bestY + 0.20f, seaY + 0.35f);
            return new Vector3(worldPos.x, finalY, worldPos.z);
        }

        private void Initialize(Vector3 horizDir, float speedScale, PersistentID owner, bool isServer)
        {
            horizForward = horizDir;
            impactSpeedScale = speedScale;
            ownerID = owner;
            applyServerDamage = isServer;
            age = 0f;
            nextDamageTick = 0.16f;

            // 1. Sculpt 9 overlapping native orange jet-fuel fireballs into a WIDE, LONG HORIZONTAL OVAL (~86m long x 32m wide)!
            // Tapered tail -> broad splashing center belly -> tapered rolling splash nose along the drop heading!
            float[] fbZ = { -6.0f, 4.5f, 15.0f, 26.5f, 37.5f, 48.0f, 58.5f, 68.5f, 78.0f };
            float[] fbX = {  0.0f, -6.8f, 8.2f, -11.5f, 11.2f, -10.4f, 8.0f, -5.2f, 0.0f };
            fireballScales = new[] { 0.92f, 1.24f, 1.46f, 1.58f, 1.56f, 1.46f, 1.32f, 1.12f, 0.88f };
            fireballLocalPos = new Vector3[OvalFireballCount];
            fireballDelays = new float[OvalFireballCount];
            fireballSpawned = new bool[OvalFireballCount];

            for (int i = 0; i < OvalFireballCount; i++)
            {
                Vector3 sampleW = transform.TransformPoint(new Vector3(fbX[i], 0f, fbZ[i] * speedScale));
                Vector3 snappedW = SnapToGroundOrWater(sampleW);
                fireballLocalPos[i] = transform.InverseTransformPoint(snappedW);
                fireballDelays[i] = i * 0.040f; // Rapid 0.32s forward & outward rolling splash wave!
            }

            // 2. Sculpt 7 wide-spread native FuelTank.fireEffect persistent liquid fires + black smoke across the carpet!
            float[] gfZ = { 0.0f, 13.0f, 25.5f, 36.5f, 48.5f, 60.0f, 72.0f };
            float[] gfX = { 0.0f, -8.5f,  8.5f, -10.5f, 10.0f, -6.5f,  0.0f };
            groundFireScales = new[] { 1.05f, 1.36f, 1.48f, 1.52f, 1.44f, 1.30f, 1.02f };
            groundFireLocalPos = new Vector3[OvalGroundFireCount];
            groundFireDelays = new float[OvalGroundFireCount];
            groundFireSpawned = new bool[OvalGroundFireCount];

            for (int i = 0; i < OvalGroundFireCount; i++)
            {
                Vector3 sampleW = transform.TransformPoint(new Vector3(gfX[i], 0f, gfZ[i] * speedScale));
                Vector3 snappedW = SnapToGroundOrWater(sampleW);
                groundFireLocalPos[i] = transform.InverseTransformPoint(snappedW);
                groundFireDelays[i] = 0.07f + i * 0.048f;
            }

            // 3. Project ONE properly downward-oriented URP DecalProjector wide oval scorch mark using the real bomb scorch material!
            // (DecalProjector projects along local +Z, so LookRotation(Vector3.down, horizDir) projects straight down into terrain!)
            GameObject scorchPrefab = GameAssets.i != null ? GameAssets.i.scorchMarkDecal : null;
            if (scorchPrefab != null && NativeScorchDecalMaterial != null && transform.position.y > Datum.LocalSeaY + 0.8f)
            {
                Vector3 midWorld = transform.TransformPoint(groundFireLocalPos[3]);
                if (midWorld.y > Datum.LocalSeaY + 0.8f)
                {
                    var decal = Instantiate(scorchPrefab, midWorld, Quaternion.LookRotation(Vector3.down, horizDir), transform);
                    decal.transform.localScale = Vector3.one;
                    Component dp = decal.GetComponent("DecalProjector");
                    if (dp != null)
                    {
                        var tDp = Traverse.Create(dp);
                        tDp.Property("size").SetValue(new Vector3(38f, 92f * speedScale, 16f));
                        tDp.Property("material").SetValue(NativeScorchDecalMaterial);
                    }
                    else
                    {
                        Destroy(decal);
                    }
                }
            }

            // 4. Cap active dynamic lights across simultaneous napalm zones for smooth 60+ FPS
            int activeLightCount = 0;
            for (int i = 0; i < ActiveZones.Count; i++)
                if (ActiveZones[i] != null && ActiveZones[i].infernoLight != null && ActiveZones[i].infernoLight.enabled)
                    activeLightCount++;
            allowLightOnZone = activeLightCount < MaxActiveLights;

            if (allowLightOnZone)
            {
                var lightGo = new GameObject("F4E_Napalm_Light");
                lightGo.transform.SetParent(transform, false);
                lightGo.transform.localPosition = groundFireLocalPos[3] + new Vector3(0f, 10.0f, 0f);
                infernoLight = lightGo.AddComponent<Light>();
                infernoLight.type = LightType.Point;
                infernoLight.color = new Color(1.0f, 0.46f, 0.08f, 1f);
                infernoLight.range = 160f;
                baseLightIntensity = 20.0f;
                infernoLight.intensity = baseLightIntensity;
                infernoLight.shadows = LightShadows.None;
            }

            // 5. Synthesized deep fuel-air WHOOSH-BOOM + spatial crackling liquid-fire roar
            var audioGo = new GameObject("F4E_Napalm_Audio");
            audioGo.transform.SetParent(transform, false);
            audioGo.transform.localPosition = groundFireLocalPos[1] + new Vector3(0f, 3.0f, 0f);
            if (CachedSplashWhooshClip != null)
            {
                var burstSrc = audioGo.AddComponent<AudioSource>();
                burstSrc.spatialBlend = 1.0f;
                burstSrc.minDistance = 45f;
                burstSrc.maxDistance = 1500f;
                burstSrc.rolloffMode = AudioRolloffMode.Logarithmic;
                burstSrc.pitch = UnityEngine.Random.Range(0.86f, 1.08f);
                burstSrc.volume = 0.90f;
                burstSrc.PlayOneShot(CachedSplashWhooshClip, 1.0f);
            }
            if (CachedFireRoarLoopClip != null)
            {
                roarAudio = audioGo.AddComponent<AudioSource>();
                roarAudio.clip = CachedFireRoarLoopClip;
                roarAudio.loop = true;
                roarAudio.spatialBlend = 1.0f;
                roarAudio.minDistance = 26f;
                roarAudio.maxDistance = 540f;
                roarAudio.rolloffMode = AudioRolloffMode.Logarithmic;
                roarAudio.pitch = UnityEngine.Random.Range(0.92f, 1.08f);
                roarAudio.volume = 0.72f;
                roarAudio.Play();
            }

            // Ignite lead fireball immediately at impact!
            SpawnFireballNode(0);
        }

        private void SpawnFireballNode(int idx)
        {
            if (idx < 0 || idx >= OvalFireballCount || fireballSpawned[idx]) return;
            fireballSpawned[idx] = true;
            if (NativeFuelFireballPrefab == null) return;

            Vector3 worldPos = transform.TransformPoint(fireballLocalPos[idx]);
            GameObject fb = Instantiate(NativeFuelFireballPrefab, worldPos, Quaternion.identity, transform);
            spawnedNativeVfx.Add(fb);

            float sc = fireballScales[idx];
            fb.transform.localScale = Vector3.one * sc;

            // Configure DamageParticles (prevent duplicate uncredited damage & duplicate point lights)
            foreach (var dp in fb.GetComponentsInChildren<DamageParticles>(true))
            {
                if (dp == null) continue;
                DpFireDamageField?.SetValue(dp, 0f);
                DpFireLifetimeField?.SetValue(dp, 6.0f);
                if (DpFireLightField?.GetValue(dp) is Light dl && dl != null)
                    dl.enabled = false;
            }
            // Prevent 7 stacked explosion audio clips from clipping — let only the center fireball's native audio play alongside our whoosh!
            foreach (var au in fb.GetComponentsInChildren<AudioSource>(true))
            {
                if (au == null) continue;
                if (idx != 2) { au.Stop(); au.enabled = false; }
                else { au.volume = Mathf.Min(au.volume, 0.70f); }
            }
            foreach (var lt in fb.GetComponentsInChildren<Light>(true))
            {
                if (lt != null) lt.enabled = false;
            }

            // Sculpt each native fireball's particle systems into a low-hugging, forward & outward-fanning horizontal oval splash!
            float fwdPush = Mathf.Lerp(26.0f, 13.0f, idx / (float)(OvalFireballCount - 1)) * impactSpeedScale;
            Vector3 horizRight = Vector3.Cross(Vector3.up, horizForward).normalized;
            float sideSign = Mathf.Sign(fireballLocalPos[idx].x);
            float sidePush = Mathf.Abs(fireballLocalPos[idx].x) > 0.5f ? sideSign * Mathf.Lerp(6.5f, 11.5f, sc / 1.58f) : 0f;
            Vector3 pushA = horizForward * (fwdPush * 0.52f) + horizRight * (sidePush * 0.45f);
            Vector3 pushB = horizForward * fwdPush + horizRight * sidePush;
            foreach (var ps in fb.GetComponentsInChildren<ParticleSystem>(true))
            {
                if (ps == null) continue;
                var main = ps.main;
                main.scalingMode = ParticleSystemScalingMode.Hierarchy;
                main.startSizeMultiplier *= Mathf.Lerp(0.95f, 1.25f, sc / 1.58f);

                // Carry the liquid fireball forward and outward along the bomb's drop heading so it fans into a broad blazing carpet!
                var vel = ps.velocityOverLifetime;
                if (!vel.enabled)
                {
                    vel.enabled = true;
                    vel.space = ParticleSystemSimulationSpace.World;
                    vel.x = new ParticleSystem.MinMaxCurve(Mathf.Min(pushA.x, pushB.x), Mathf.Max(pushA.x, pushB.x));
                    vel.y = new ParticleSystem.MinMaxCurve(0.0f, 0.9f);
                    vel.z = new ParticleSystem.MinMaxCurve(Mathf.Min(pushA.z, pushB.z), Mathf.Max(pushA.z, pushB.z));
                }
                var lim = ps.limitVelocityOverLifetime;
                if (!lim.enabled)
                {
                    lim.enabled = true;
                    lim.limit = 7.5f;
                    lim.dampen = 0.12f;
                }
            }
        }

        private void SpawnGroundFireNode(int idx)
        {
            if (idx < 0 || idx >= OvalGroundFireCount || groundFireSpawned[idx]) return;
            groundFireSpawned[idx] = true;
            if (NativeFuelFirePrefab == null) return;

            Vector3 worldPos = transform.TransformPoint(groundFireLocalPos[idx]);
            GameObject gf = Instantiate(NativeFuelFirePrefab, worldPos, Quaternion.identity, transform);
            spawnedNativeVfx.Add(gf);

            float sc = groundFireScales[idx];
            gf.transform.localScale = Vector3.one * sc;

            // Strip DamageParticles from persistent ground fire nodes so stock DamageParticles.SlowUpdate()
            // cannot prematurely fade out or Destroy() fire_med after its short default vehicle-fire duration!
            foreach (var dp in gf.GetComponentsInChildren<DamageParticles>(true))
            {
                if (dp == null) continue;
                DpFireDamageField?.SetValue(dp, 0f);
                if (DpFireLightField?.GetValue(dp) is Light dl && dl != null)
                    dl.enabled = false;
                Destroy(dp);
            }
            foreach (var au in gf.GetComponentsInChildren<AudioSource>(true))
            {
                if (au != null) { au.Stop(); au.enabled = false; }
            }
            foreach (var lt in gf.GetComponentsInChildren<Light>(true))
            {
                if (lt != null) lt.enabled = false;
            }
            foreach (var ps in gf.GetComponentsInChildren<ParticleSystem>(true))
            {
                if (ps == null) continue;
                var main = ps.main;
                main.scalingMode = ParticleSystemScalingMode.Hierarchy;
                main.startSizeMultiplier *= Mathf.Lerp(0.95f, 1.35f, sc / 1.52f);

                var em = ps.emission;
                bool isContinuous = em.enabled && em.rateOverTime.constantMax > 0.01f;
                if (isContinuous)
                {
                    ps.Stop(false, ParticleSystemStopBehavior.StopEmittingAndClear);
                    main.loop = true;
                    ps.Play(false);
                    groundFireLoopSystems.Add(ps);
                    groundFireBaseRates.Add(em.rateOverTimeMultiplier);
                }
            }
        }

        private void Update()
        {
            float dt = Time.deltaTime;
            age += acceleratedFade ? (dt * 4.5f) : dt;

            for (int i = 0; i < OvalFireballCount; i++)
                if (!fireballSpawned[i] && age >= fireballDelays[i])
                    SpawnFireballNode(i);

            for (int i = 0; i < OvalGroundFireCount; i++)
                if (!groundFireSpawned[i] && age >= groundFireDelays[i])
                    SpawnGroundFireNode(i);

            // 45s full roaring napalm carpet followed by a smooth 10s die-down taper
            float burnRemain01 = Mathf.Clamp01((TotalBurnDuration - age) / 10.0f);

            // Smoothly taper persistent flame & black-smoke emission rates during the final 10 seconds
            if (burnRemain01 < 0.999f)
            {
                for (int i = 0; i < groundFireLoopSystems.Count; i++)
                {
                    var ps = groundFireLoopSystems[i];
                    if (ps == null) continue;
                    var em = ps.emission;
                    em.rateOverTimeMultiplier = groundFireBaseRates[i] * burnRemain01;
                }
            }

            // Gracefully stop persistent ground fire particle emission in the final seconds
            if (age > TotalBurnDuration - 2.0f)
            {
                for (int i = 0; i < spawnedNativeVfx.Count; i++)
                {
                    var vfx = spawnedNativeVfx[i];
                    if (vfx == null) continue;
                    foreach (var ps in vfx.GetComponentsInChildren<ParticleSystem>(true))
                    {
                        if (ps != null && ps.isEmitting)
                            ps.Stop(false, ParticleSystemStopBehavior.StopEmitting);
                    }
                }
            }

            if (infernoLight != null)
            {
                float initialFlare = age < 2.2f ? Mathf.Lerp(2.2f, 1.0f, age / 2.2f) : 1.0f;
                float flicker = 0.78f + 0.22f * Mathf.Sin(age * 21.7f) * Mathf.Cos(age * 13.3f);
                infernoLight.intensity = baseLightIntensity * initialFlare * flicker * burnRemain01;
                if (infernoLight.intensity < 0.05f) infernoLight.enabled = false;
            }

            if (roarAudio != null)
            {
                roarAudio.volume = 0.72f * burnRemain01;
                if (burnRemain01 <= 0.01f && roarAudio.isPlaying) roarAudio.Stop();
            }

            // Server-authoritative native thermal / fire damage ticks across the full elongated oval!
            if (applyServerDamage && age < TotalBurnDuration - 2.5f && age >= nextDamageTick)
            {
                if (!initialFlashDone)
                {
                    initialFlashDone = true;
                    ApplyNapalmFireDamagePulse(radius: 22.5f, peakFireDamage: 34.0f);
                    nextDamageTick = age + 0.50f;
                }
                else
                {
                    float fuelCool = Mathf.Lerp(1.0f, 0.58f, Mathf.Clamp01(age / (TotalBurnDuration - 10.0f)));
                    ApplyNapalmFireDamagePulse(radius: 19.0f, peakFireDamage: 15.0f * fuelCool * Mathf.Max(0.25f, burnRemain01));
                    nextDamageTick = age + 0.50f;
                }
            }

            if (age >= TotalBurnDuration + 14.0f)
            {
                Destroy(gameObject);
            }
        }

        private void ApplyNapalmFireDamagePulse(float radius, float peakFireDamage)
        {
            if (groundFireLocalPos == null) return;
            DamagedThisTick.Clear();
            for (int n = 0; n < groundFireLocalPos.Length; n++)
            {
                Vector3 center = transform.TransformPoint(groundFireLocalPos[n]) + new Vector3(0f, 1.6f, 0f);
                int count = Physics.OverlapSphereNonAlloc(center, radius, OverlapBuf, ~0, QueryTriggerInteraction.Ignore);
                for (int c = 0; c < count; c++)
                {
                    var col = OverlapBuf[c];
                    if (col == null) continue;
                    var dmg = col.GetComponent<IDamageable>() ?? col.GetComponentInParent<IDamageable>();
                    if (dmg == null || !DamagedThisTick.Add(dmg)) continue;
                    var unit = dmg.GetUnit();
                    if (unit == null || unit.disabled || unit is Missile) continue;

                    Transform tr = dmg.GetTransform();
                    float dist = tr != null ? Vector3.Distance(center, tr.position) : 0f;
                    float falloff = Mathf.Clamp01(1f - (dist / (radius * 1.15f)));
                    float fireDmg = peakFireDamage * (0.35f + 0.65f * falloff * falloff);
                    if (fireDmg <= 0.1f) continue;

                    try
                    {
                        dmg.TakeDamage(0f, 0f, 1f, fireDmg, 0f, ownerID);
                    }
                    catch { }
                }
            }
        }

        private void OnDestroy()
        {
            ActiveZones.Remove(this);
        }

        private static void EnsureSharedAudio()
        {
            if (CachedSplashWhooshClip == null) CachedSplashWhooshClip = BuildNapalmSplashAudioClip();
            if (CachedFireRoarLoopClip == null) CachedFireRoarLoopClip = BuildNapalmRoarLoopAudioClip();
        }

        private static AudioClip BuildNapalmSplashAudioClip()
        {
            const int sr = 22050;
            const float dur = 2.6f;
            int n = (int)(sr * dur);
            var data = new float[n];
            uint rng = 0x5EEDBEEFu;
            float lp1 = 0f, lp2 = 0f;
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)sr;
                rng = rng * 1664525u + 1013904223u;
                float white = ((rng >> 9) / 8388608f) * 2f - 1f;

                float subEnv = Mathf.Exp(-t * 3.8f) * Mathf.Clamp01(t / 0.015f);
                float sub = Mathf.Sin(2f * Mathf.PI * (52f - 16f * Mathf.Min(t, 1f)) * t) * subEnv * 0.72f;

                lp1 += (white - lp1) * 0.09f;
                lp2 += (lp1 - lp2) * 0.04f;
                float whooshEnv = Mathf.Clamp01(t / 0.08f) * Mathf.Exp(-t * 1.15f);
                float whoosh = (lp1 * 0.55f + lp2 * 0.95f) * whooshEnv * 1.6f;

                data[i] = Mathf.Clamp(sub + whoosh, -0.98f, 0.98f);
            }
            var clip = AudioClip.Create("F4E_Napalm_SplashWhoosh", n, 1, sr, false);
            clip.SetData(data, 0);
            return clip;
        }

        private static AudioClip BuildNapalmRoarLoopAudioClip()
        {
            const int sr = 22050;
            const float dur = 3.0f;
            int n = (int)(sr * dur);
            var data = new float[n];
            uint rng = 0xF14E2026u;
            float lp = 0f, lpDeep = 0f;
            for (int i = 0; i < n; i++)
            {
                rng = rng * 1664525u + 1013904223u;
                float white = ((rng >> 9) / 8388608f) * 2f - 1f;
                lp += (white - lp) * 0.14f;
                lpDeep += (lp - lpDeep) * 0.035f;
                float crackle = (Mathf.Abs(white) > 0.975f) ? (white * 0.48f) : 0f;
                data[i] = Mathf.Clamp(lpDeep * 1.65f + lp * 0.35f + crackle, -0.95f, 0.95f);
            }
            const int fade = 2000;
            for (int i = 0; i < fade; i++)
            {
                float w = i / (float)fade;
                data[n - fade + i] = data[n - fade + i] * (1f - w) + data[i] * w;
            }
            var clip = AudioClip.Create("F4E_Napalm_RoarLoop", n, 1, sr, false);
            clip.SetData(data, 0);
            return clip;
        }
    }

    // =========================================================================
    // RUNTIME CONTROLLER: FUEL DUMP & DUMP-AND-BURN, PAVE SPIKE, NAV LIGHTS
    // =========================================================================
    public class F4ColdWarSystemsBehaviour : MonoBehaviour
    {
        private Aircraft aircraft;
        private Transform visualRoot;
        private NavLights navLightsManager;
        private JetNozzle[] jetNozzles;
        private readonly List<Renderer> abFlames = new List<Renderer>();

        private static readonly FieldInfo NavLightsIsOnField =
            typeof(NavLights).GetField("isOn", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        private static readonly FieldInfo NavLightsArrayField =
            typeof(NavLights).GetField("navLights", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        private static readonly Type NavLightEntryType =
            typeof(NavLights).GetNestedType("NavLight", BindingFlags.Public | BindingFlags.NonPublic);
        private static readonly FieldInfo NavLightEntryIsOnField =
            NavLightEntryType?.GetField("isOn", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        private static readonly FieldInfo NavLightEntryGearField =
            NavLightEntryType?.GetField("gear", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        private static readonly FieldInfo NavLightEntryControlStateField =
            NavLightEntryType?.GetField("controlState", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        private static readonly FieldInfo JetNozzleAfterburnersField =
            typeof(JetNozzle).GetField("afterburners", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        private static FieldInfo AfterburnerAmountField;
        private static readonly FieldInfo LaserRangeField =
            typeof(LaserDesignator).GetField("range", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        private static readonly FieldInfo LaserMaxTargetsField =
            typeof(LaserDesignator).GetField("maxTargets", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        private static readonly FieldInfo TargetCamFwdMountField =
            typeof(TargetCam).GetField("camMountForward", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        private static readonly FieldInfo AircraftFuelCapacityField =
            typeof(Aircraft).GetField("fuelCapacity", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);

        // --- Fuel Dump & Dump-and-Burn (6-Layer Volumetric Airshow-Grade Torch VFX) ---
        private bool fuelDumpOpen;
        private bool dumpAndBurnActive;
        private float dumpBurnBlend;
        private Transform fuelDumpTip;
        private ParticleSystem psFuelJet;
        private ParticleSystem psVaporMist;
        private ParticleSystem psTorchCore;
        private ParticleSystem psTorchPlume;
        private ParticleSystem psTorchSoot;
        private ParticleSystem psTorchSparks;
        private Transform volTorchRoot;
        private MeshRenderer volInnerRend;
        private MeshRenderer volOuterRend;
        private Material volInnerMat;
        private Material volOuterMat;
        private float volScrollInner;
        private float volScrollOuter;
        private Light torchLight;
        private Light torchLightAft;
        private AudioSource torchAudio;
        private AudioLowPassFilter torchLowPass;
        private float smoothTorchCutoff = 4500f;
        private float smoothTorchVolScale = 0.38f;
        private static Texture2D SharedFireSheetTex;
        private static Texture2D SharedSmokeSheetTex;
        private static Texture2D SharedTorchPlumeTex;
        private static Texture2D SharedSoftFlameTex;
        private static Mesh SharedVolInnerMesh;
        private static Mesh SharedVolOuterMesh;
        private static AudioClip SharedTorchClip;
        private const float FuelDumpReserveRatio = 0.05f; // Auto-stop at 5% reserve fuel
        private const float FuelDumpRateFractionPerSec = 0.016f; // ~1.6%/sec (~80-95 kg/s)

        // --- AN/ASQ-153 Pave Spike ---
        private bool paveSpikeEquipped;
        private bool paveSpikeLastEquipped;
        private float nextPaveSpikeScan;
        private Transform paveSpikeRoot;
        private Transform paveSpikeRoll;
        private Transform paveSpikePitch;
        private Renderer paveSpikeLaserEye;
        private Material paveSpikeLaserEyeMat;
        private LineRenderer paveSpikeBeam;
        private Transform paveSpikeCamAnchor;
        private Transform baselineTargetCamMount;
        private bool baselineLaserCaptured;
        private float baselineLaserRange = 10000f;
        private int baselineLaserMaxTargets = 4;
        private float smoothGimbalRoll;
        private float smoothGimbalPitch;
        private bool paveSpikeNotified;

        // --- Exterior Nav Lights & Fin-Cap Anti-Collision Beacon (driven by native NavLights) ---
        private float navLightBrightness;
        private Material beaconRuntimeMat;
        private Material navRedRuntimeMat;
        private Material navGreenRuntimeMat;
        private Light beaconPointLight;
        private Renderer beaconHaloRend;
        private Material beaconHaloMat;
        private float beaconPhase;

        private bool visualsInitialized;
        private float nextInitTry;

        private void Awake()
        {
            aircraft = GetComponent<Aircraft>() ?? GetComponentInParent<Aircraft>();
            TryInitialize();
        }

        private void OnDestroy()
        {
            if (beaconRuntimeMat != null) Destroy(beaconRuntimeMat);
            if (navRedRuntimeMat != null) Destroy(navRedRuntimeMat);
            if (navGreenRuntimeMat != null) Destroy(navGreenRuntimeMat);
            if (beaconHaloMat != null) Destroy(beaconHaloMat);
            if (paveSpikeLaserEyeMat != null) Destroy(paveSpikeLaserEyeMat);
            if (volInnerMat != null) Destroy(volInnerMat);
            if (volOuterMat != null) Destroy(volOuterMat);
        }

        private void TryInitialize()
        {
            if (visualsInitialized) return;
            if (aircraft == null) aircraft = GetComponent<Aircraft>() ?? GetComponentInParent<Aircraft>();
            if (aircraft == null) return;

            if (visualRoot == null)
            {
                if (aircraft.cockpit != null)
                    visualRoot = aircraft.cockpit.transform.Find("F4E_Phantom_VisualRoot");
                if (visualRoot == null)
                    visualRoot = aircraft.transform.Find("F4E_Phantom_VisualRoot");
                if (visualRoot == null)
                {
                    foreach (var tr in aircraft.GetComponentsInChildren<Transform>(true))
                    {
                        if (tr != null && tr.name == "F4E_Phantom_VisualRoot") { visualRoot = tr; break; }
                    }
                }
            }
            if (visualRoot == null) return;

            navLightsManager = aircraft.GetComponentInChildren<NavLights>(true);
            jetNozzles = aircraft.GetComponentsInChildren<JetNozzle>(true);
            abFlames.Clear();
            foreach (var r in aircraft.GetComponentsInChildren<Renderer>(true))
            {
                if (r != null && r.gameObject.name.StartsWith("F4_CircularABFlame_"))
                    abFlames.Add(r);
            }

            // Locate fuel dump tip & build particle systems + dynamic URP torch light + audio
            foreach (var tr in visualRoot.GetComponentsInChildren<Transform>(true))
            {
                if (tr != null && tr.name == "F4E_FuelDump_Tip")
                {
                    fuelDumpTip = tr;
                    break;
                }
            }
            if (fuelDumpTip != null)
            {
                BuildFuelDumpVfx(fuelDumpTip);
            }

            // Bind per-aircraft wingtip nav light & fin-cap beacon materials
            BindNavLightRenderers();

            // Capture baseline LaserDesignator & TargetCam values before any Pave Spike override
            CaptureBaselineTargetingHardware();

            beaconPhase = UnityEngine.Random.Range(0f, 1.15f);
            visualsInitialized = true;
        }

        // =========================================================================
        // FUEL DUMP & DUMP-AND-BURN VISUALS + AUDIO (6-LAYER VOLUMETRIC TORCH)
        // =========================================================================
        private static Texture2D GetOrCreateSoftFlameTexture()
        {
            if (SharedSoftFlameTex != null) return SharedSoftFlameTex;
            const int S = 128;
            var tex = new Texture2D(S, S, TextureFormat.RGBA32, false, false)
            {
                name = "F4E_FuelDump_SoftParticleTex",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            var px = new Color32[S * S];
            for (int y = 0; y < S; y++)
            {
                float ny = (y + 0.5f) / S * 2f - 1f;
                for (int x = 0; x < S; x++)
                {
                    float nx = (x + 0.5f) / S * 2f - 1f;
                    float r = Mathf.Sqrt(nx * nx + ny * ny);
                    float a = Mathf.Pow(Mathf.Clamp01(1f - r), 2.1f);
                    byte b = (byte)Mathf.Clamp(Mathf.RoundToInt(a * 255f), 0, 255);
                    px[y * S + x] = new Color32(255, 255, 255, b);
                }
            }
            tex.SetPixels32(px);
            tex.Apply(false, true);
            SharedSoftFlameTex = tex;
            return tex;
        }

        internal static Texture2D GetFireSheetTexture()
        {
            if (SharedFireSheetTex == null)
            {
                SharedFireSheetTex = F4Loader.LoadTexture("f4e_fire_sheet.png", false) ?? GetOrCreateSoftFlameTexture();
                if (SharedFireSheetTex != null) SharedFireSheetTex.wrapMode = TextureWrapMode.Clamp;
            }
            return SharedFireSheetTex;
        }

        internal static Texture2D GetSmokeSheetTexture()
        {
            if (SharedSmokeSheetTex == null)
            {
                SharedSmokeSheetTex = F4Loader.LoadTexture("f4e_smoke_sheet.png", false) ?? GetOrCreateSoftFlameTexture();
                if (SharedSmokeSheetTex != null) SharedSmokeSheetTex.wrapMode = TextureWrapMode.Clamp;
            }
            return SharedSmokeSheetTex;
        }

        private static Texture2D GetTorchPlumeTexture()
        {
            if (SharedTorchPlumeTex == null)
            {
                SharedTorchPlumeTex = F4Loader.LoadTexture("f4e_torch_plume.png", false) ?? GetOrCreateSoftFlameTexture();
                if (SharedTorchPlumeTex != null) SharedTorchPlumeTex.wrapMode = TextureWrapMode.Repeat;
            }
            return SharedTorchPlumeTex;
        }

        /// <summary>
        /// Dedicated URP Particles/Unlit material supporting full 1.0 alpha & HDR bloom colors (no 0.5 alpha dimming!).
        /// </summary>
        internal static Material CreateTorchEffectMat(string name, Texture2D tex, bool additive, Color baseColor, int renderQueue)
        {
            Shader sh = Shader.Find("Universal Render Pipeline/Particles/Unlit")
                ?? Shader.Find("Sprites/Default")
                ?? Shader.Find("Universal Render Pipeline/Unlit");
            var m = new Material(sh) { name = name, renderQueue = renderQueue };
            if (tex != null)
            {
                m.mainTexture = tex;
                if (m.HasProperty("_BaseMap")) m.SetTexture("_BaseMap", tex);
                if (m.HasProperty("_MainTex")) m.SetTexture("_MainTex", tex);
            }
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", baseColor);
            if (m.HasProperty("_Color")) m.SetColor("_Color", baseColor);
            if (m.HasProperty("_Cull")) m.SetFloat("_Cull", 0f);
            if (m.HasProperty("_Surface")) m.SetFloat("_Surface", 1f);
            if (m.HasProperty("_Blend")) m.SetFloat("_Blend", additive ? 2f : 0f);
            if (m.HasProperty("_ZWrite")) m.SetFloat("_ZWrite", 0f);
            if (m.HasProperty("_AlphaClip")) m.SetFloat("_AlphaClip", 0f);
            if (m.HasProperty("_SrcBlend")) m.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
            if (m.HasProperty("_DstBlend")) m.SetInt("_DstBlend", (int)(additive ? BlendMode.One : BlendMode.OneMinusSrcAlpha));
            if (m.HasProperty("_SrcBlendAlpha")) m.SetInt("_SrcBlendAlpha", (int)BlendMode.One);
            if (m.HasProperty("_DstBlendAlpha")) m.SetInt("_DstBlendAlpha", (int)(additive ? BlendMode.One : BlendMode.OneMinusSrcAlpha));
            m.SetOverrideTag("RenderType", "Transparent");
            m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            if (additive) m.EnableKeyword("_BLENDMODE_ADD");
            else m.DisableKeyword("_BLENDMODE_ADD");
            m.DisableKeyword("_ALPHAPREMULTIPLY_ON");
            return m;
        }

        /// <summary>
        /// Builds a continuous 3D volumetric fire sheath (flared tapered open tube + 2 crossed longitudinal flame-fin cards)
        /// with smooth root-to-tip vertex color & alpha attenuation so scrolling UVs never show a hard edge or seam!
        /// </summary>
        private static Mesh BuildVolumetricFlameMesh(string meshName, float length, float[] radii, Color[] ringColors, float vTileCount, int radialSegs = 20)
        {
            var verts = new List<Vector3>();
            var uvs = new List<Vector2>();
            var cols = new List<Color>();
            var tris = new List<int>();

            int ringCount = radii.Length;
            // 1. Open flared aerodynamic flame tube along +Z
            for (int ri = 0; ri < ringCount; ri++)
            {
                float t = ri / (float)(ringCount - 1);
                float z = t * length;
                float r = radii[ri];
                Color c = ringColors[ri];
                float vCoord = t * vTileCount;
                for (int s = 0; s <= radialSegs; s++)
                {
                    float frac = s / (float)radialSegs;
                    float ang = frac * Mathf.PI * 2f;
                    // Subtle organic radial lobe asymmetry so cone never looks like a stiff geometric pipe
                    float wobble = 1f + 0.09f * Mathf.Sin(ang * 3f + t * 4.5f) * Mathf.Sin(t * Mathf.PI);
                    verts.Add(new Vector3(Mathf.Cos(ang) * r * wobble, Mathf.Sin(ang) * r * wobble, z));
                    uvs.Add(new Vector2(frac * 2f, vCoord));
                    cols.Add(c);
                }
            }
            int stride = radialSegs + 1;
            for (int ri = 0; ri < ringCount - 1; ri++)
            {
                for (int s = 0; s < radialSegs; s++)
                {
                    int a = ri * stride + s;
                    int b = a + 1;
                    int c = (ri + 1) * stride + s;
                    int d = c + 1;
                    tris.Add(a); tris.Add(b); tris.Add(c);
                    tris.Add(b); tris.Add(d); tris.Add(c);
                }
            }

            // 2. Three crossed longitudinal flame-fin cards (0, 60, 120 deg) for full 3D volumetric thickness from ANY view angle!
            float[] cardAngles = { 0f, 60f * Mathf.Deg2Rad, 120f * Mathf.Deg2Rad };
            for (int ci = 0; ci < cardAngles.Length; ci++)
            {
                float ca = Mathf.Cos(cardAngles[ci]);
                float sa = Mathf.Sin(cardAngles[ci]);
                int baseV = verts.Count;
                float uOff = ci * 0.33f;
                for (int ri = 0; ri < ringCount; ri++)
                {
                    float t = ri / (float)(ringCount - 1);
                    float z = t * length;
                    float r = radii[ri] * 0.94f;
                    Color c = ringColors[ri];
                    c.a *= 0.80f;
                    float vCoord = t * vTileCount;
                    verts.Add(new Vector3(-ca * r, -sa * r, z));
                    verts.Add(new Vector3( ca * r,  sa * r, z));
                    uvs.Add(new Vector2(uOff, vCoord));
                    uvs.Add(new Vector2(uOff + 0.85f, vCoord));
                    cols.Add(c);
                    cols.Add(c);
                }
                for (int ri = 0; ri < ringCount - 1; ri++)
                {
                    int a = baseV + ri * 2;
                    int b = a + 1;
                    int c = a + 2;
                    int d = a + 3;
                    tris.Add(a); tris.Add(b); tris.Add(c);
                    tris.Add(b); tris.Add(d); tris.Add(c);
                }
            }

            var mesh = new Mesh { name = meshName };
            mesh.SetVertices(verts);
            mesh.SetUVs(0, uvs);
            mesh.SetColors(cols);
            mesh.SetTriangles(tris, 0, true);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        internal static void ConfigureSpriteSheet4x4(ParticleSystem ps, float frameCyclesOverLife)
        {
            var tsa = ps.textureSheetAnimation;
            tsa.enabled = true;
            tsa.mode = ParticleSystemAnimationMode.Grid;
            tsa.numTilesX = 4;
            tsa.numTilesY = 4;
            tsa.animation = ParticleSystemAnimationType.WholeSheet;
            tsa.startFrame = new ParticleSystem.MinMaxCurve(0f, 15f / 16f);
            tsa.frameOverTime = new ParticleSystem.MinMaxCurve(frameCyclesOverLife);
            tsa.cycleCount = 1;
        }

        private static AudioClip GetOrCreateTorchAudioClip()
        {
            if (SharedTorchClip != null) return SharedTorchClip;
            const int sampleRate = 22050;
            const int samples = sampleRate * 3;
            var data = new float[samples];
            var rng = new System.Random(1969);
            float lpSub = 0f, lpMid = 0f, lpHi = 0f;
            float pulsePhase = 0f;
            for (int i = 0; i < samples; i++)
            {
                float white = (float)(rng.NextDouble() * 2.0 - 1.0);
                // Deep hydrocarbon roaring rumble + broadband aerodynamic turbulence + crisp combustion crackle!
                lpSub += (white - lpSub) * 0.032f;
                lpMid += (white - lpMid) * 0.115f;
                lpHi  += (white - lpHi) * 0.34f;
                pulsePhase += (2f * Mathf.PI * 11.5f) / sampleRate;
                float flutter = 0.84f + 0.16f * Mathf.Sin(pulsePhase) * Mathf.Cos(pulsePhase * 0.63f);
                float crackle = (rng.NextDouble() > 0.992) ? white * 0.58f : 0f;
                float env = 1f;
                if (i < 768) env = i / 768f;
                else if (i > samples - 768) env = (samples - i) / 768f;
                float s = (lpSub * 3.1f + (lpMid - lpSub) * 1.45f + (lpHi - lpMid) * 0.38f + crackle) * flutter;
                data[i] = Mathf.Clamp(s * env, -0.96f, 0.96f);
            }
            var clip = AudioClip.Create("F4E_DumpAndBurn_Loop", samples, 1, sampleRate, false);
            clip.SetData(data, 0);
            SharedTorchClip = clip;
            return clip;
        }

        private void BuildFuelDumpVfx(Transform tip)
        {
            Texture2D fireTex = GetFireSheetTexture();
            Texture2D smokeTex = GetSmokeSheetTexture();
            Texture2D plumeTex = GetTorchPlumeTexture();
            Texture2D softTex = GetOrCreateSoftFlameTexture();

            // -----------------------------------------------------------------
            // LAYER 1A: High-Pressure JP-4 Liquid/Mist Spray Jet (Visible Ignition Gap!)
            // Sprays straight out of the dump mast tip across the ~1.65m unburned gap before hitting the J79 plumes!
            // -----------------------------------------------------------------
            {
                var go = new GameObject("F4E_FuelDump_FuelJetPS") { layer = tip.gameObject.layer };
                go.transform.SetParent(tip, false);
                go.transform.localPosition = new Vector3(0f, 0f, 0.02f);
                psFuelJet = go.AddComponent<ParticleSystem>();
                var main = psFuelJet.main;
                main.loop = true;
                main.playOnAwake = false;
                main.simulationSpace = ParticleSystemSimulationSpace.World;
                main.startLifetime = new ParticleSystem.MinMaxCurve(0.08f, 0.14f);
                main.startSpeed = new ParticleSystem.MinMaxCurve(22f, 32f);
                main.startSize = new ParticleSystem.MinMaxCurve(0.14f, 0.24f);
                main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
                main.startColor = new Color(0.93f, 0.96f, 0.99f, 0.62f);
                main.maxParticles = 260;

                var em = psFuelJet.emission;
                em.enabled = false;
                em.rateOverTime = 160f;
                em.rateOverDistance = 5f;

                var iv = psFuelJet.inheritVelocity;
                iv.enabled = true;
                iv.mode = ParticleSystemInheritVelocityMode.Initial;
                iv.curveMultiplier = 0.88f;

                var shape = psFuelJet.shape;
                shape.enabled = true;
                shape.shapeType = ParticleSystemShapeType.Cone;
                shape.angle = 3.2f;
                shape.radius = 0.025f;

                ConfigureSpriteSheet4x4(psFuelJet, 0.15f);

                var col = psFuelJet.colorOverLifetime;
                col.enabled = true;
                var grad = new Gradient();
                grad.SetKeys(
                    new[] { new GradientColorKey(new Color(0.95f, 0.97f, 1.0f), 0f), new GradientColorKey(new Color(0.88f, 0.91f, 0.95f), 1f) },
                    new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(0.68f, 0.15f), new GradientAlphaKey(0.45f, 0.65f), new GradientAlphaKey(0f, 1f) });
                col.color = grad;

                var sz = psFuelJet.sizeOverLifetime;
                sz.enabled = true;
                sz.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0f, 0.45f), new Keyframe(0.5f, 1.4f), new Keyframe(1f, 2.3f)));

                var pr = go.GetComponent<ParticleSystemRenderer>();
                pr.renderMode = ParticleSystemRenderMode.Stretch;
                pr.lengthScale = 2.6f;
                pr.velocityScale = 0.012f;
                pr.sharedMaterial = CreateTorchEffectMat("F4E_FuelDump_FuelJetMat", smokeTex, additive: false, Color.white, renderQueue: 3042);
                pr.shadowCastingMode = ShadowCastingMode.Off;
                pr.receiveShadows = false;
            }

            // -----------------------------------------------------------------
            // LAYER 1B: Dry JP-4 Atomized Billowing Vapor Trail (When AB is OFF)
            // -----------------------------------------------------------------
            {
                var go = new GameObject("F4E_FuelDump_VaporPS") { layer = tip.gameObject.layer };
                go.transform.SetParent(tip, false);
                go.transform.localPosition = new Vector3(0f, -0.02f, 0.75f);
                psVaporMist = go.AddComponent<ParticleSystem>();
                var main = psVaporMist.main;
                main.loop = true;
                main.playOnAwake = false;
                main.simulationSpace = ParticleSystemSimulationSpace.World;
                main.startLifetime = new ParticleSystem.MinMaxCurve(0.55f, 1.15f);
                main.startSpeed = new ParticleSystem.MinMaxCurve(14f, 24f);
                main.startSize = new ParticleSystem.MinMaxCurve(0.42f, 0.75f);
                main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
                main.startColor = new Color(0.92f, 0.95f, 0.98f, 0.48f);
                main.maxParticles = 380;

                var em = psVaporMist.emission;
                em.enabled = false;
                em.rateOverTime = 120f;
                em.rateOverDistance = 3.5f;

                var iv = psVaporMist.inheritVelocity;
                iv.enabled = true;
                iv.mode = ParticleSystemInheritVelocityMode.Initial;
                iv.curveMultiplier = 0.84f;

                var shape = psVaporMist.shape;
                shape.enabled = true;
                shape.shapeType = ParticleSystemShapeType.Cone;
                shape.angle = 7.5f;
                shape.radius = 0.08f;

                var noise = psVaporMist.noise;
                noise.enabled = true;
                noise.strength = 1.8f;
                noise.frequency = 0.9f;
                noise.scrollSpeed = 1.6f;

                var rol = psVaporMist.rotationOverLifetime;
                rol.enabled = true;
                rol.z = new ParticleSystem.MinMaxCurve(-1.4f, 1.4f);

                ConfigureSpriteSheet4x4(psVaporMist, 0.2f);

                var col = psVaporMist.colorOverLifetime;
                col.enabled = true;
                var grad = new Gradient();
                grad.SetKeys(
                    new[] { new GradientColorKey(new Color(0.94f, 0.96f, 0.99f), 0f), new GradientColorKey(new Color(0.84f, 0.87f, 0.91f), 1f) },
                    new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(0.46f, 0.14f), new GradientAlphaKey(0.22f, 0.62f), new GradientAlphaKey(0f, 1f) });
                col.color = grad;

                var sz = psVaporMist.sizeOverLifetime;
                sz.enabled = true;
                sz.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0f, 0.5f), new Keyframe(0.35f, 2.2f), new Keyframe(1f, 5.6f)));

                var pr = go.GetComponent<ParticleSystemRenderer>();
                pr.sharedMaterial = CreateTorchEffectMat("F4E_FuelDump_VaporMat", smokeTex, additive: false, Color.white, renderQueue: 3040);
                pr.shadowCastingMode = ShadowCastingMode.Off;
                pr.receiveShadows = false;
            }

            // -----------------------------------------------------------------
            // LAYER 2: Continuous 3D Volumetric Roaring Torch Sheath (Starts AFTER ~1.55m Ignition Gap!)
            // Guarantees an unbroken, supersonic-proof roaring fire core from 0 knots to Mach 1.5!
            // -----------------------------------------------------------------
            {
                var rootGo = new GameObject("F4E_FuelDump_VolumetricTorch") { layer = tip.gameObject.layer };
                rootGo.transform.SetParent(tip, false);
                rootGo.transform.localPosition = new Vector3(0f, -0.05f, 1.55f); // Iconic ignition gap aft of mast!
                rootGo.transform.localRotation = Quaternion.identity;
                volTorchRoot = rootGo.transform;

                if (SharedVolOuterMesh == null)
                {
                    float[] outerRadii = { 0.12f, 0.48f, 0.88f, 1.24f, 1.32f, 1.06f, 0.56f, 0.12f };
                    Color[] outerCols =
                    {
                        new Color(1.00f, 0.92f, 0.65f, 0.00f),
                        new Color(1.00f, 0.86f, 0.42f, 0.92f),
                        new Color(1.00f, 0.72f, 0.25f, 0.95f),
                        new Color(1.00f, 0.52f, 0.14f, 0.86f),
                        new Color(0.95f, 0.34f, 0.08f, 0.66f),
                        new Color(0.78f, 0.18f, 0.04f, 0.42f),
                        new Color(0.45f, 0.08f, 0.02f, 0.18f),
                        new Color(0.20f, 0.04f, 0.01f, 0.00f)
                    };
                    SharedVolOuterMesh = BuildVolumetricFlameMesh("F4E_FuelDump_VolOuterMesh", 17.5f, outerRadii, outerCols, vTileCount: 3.4f, radialSegs: 20);
                }

                if (SharedVolInnerMesh == null)
                {
                    float[] innerRadii = { 0.08f, 0.34f, 0.56f, 0.64f, 0.50f, 0.26f, 0.05f };
                    Color[] innerCols =
                    {
                        new Color(1.00f, 0.99f, 0.92f, 0.00f),
                        new Color(1.00f, 0.98f, 0.82f, 0.96f),
                        new Color(1.00f, 0.90f, 0.52f, 0.94f),
                        new Color(1.00f, 0.72f, 0.24f, 0.78f),
                        new Color(1.00f, 0.48f, 0.10f, 0.48f),
                        new Color(0.90f, 0.26f, 0.04f, 0.20f),
                        new Color(0.60f, 0.12f, 0.02f, 0.00f)
                    };
                    SharedVolInnerMesh = BuildVolumetricFlameMesh("F4E_FuelDump_VolInnerMesh", 11.2f, innerRadii, innerCols, vTileCount: 2.6f, radialSegs: 16);
                }

                // Alpha-blended outer roaring turbulent flame sheath (rich opaque-core fire even in noon daylight!)
                var outerGo = new GameObject("F4E_FuelDump_VolOuter") { layer = tip.gameObject.layer };
                outerGo.transform.SetParent(volTorchRoot, false);
                outerGo.AddComponent<MeshFilter>().sharedMesh = SharedVolOuterMesh;
                volOuterRend = outerGo.AddComponent<MeshRenderer>();
                volOuterMat = CreateTorchEffectMat("F4E_FuelDump_VolOuterMat", plumeTex, additive: false, new Color(1.15f, 0.92f, 0.75f, 0f), renderQueue: 3050);
                volOuterRend.sharedMaterial = volOuterMat;
                volOuterRend.shadowCastingMode = ShadowCastingMode.Off;
                volOuterRend.receiveShadows = false;
                volOuterRend.enabled = false;

                // Additive HDR incandescent white-yellow inner ignition core (triggers URP Bloom cleanly!)
                var innerGo = new GameObject("F4E_FuelDump_VolInner") { layer = tip.gameObject.layer };
                innerGo.transform.SetParent(volTorchRoot, false);
                innerGo.AddComponent<MeshFilter>().sharedMesh = SharedVolInnerMesh;
                volInnerRend = innerGo.AddComponent<MeshRenderer>();
                volInnerMat = CreateTorchEffectMat("F4E_FuelDump_VolInnerMat", plumeTex, additive: true, new Color(2.15f, 1.55f, 0.72f, 0f), renderQueue: 3060);
                volInnerRend.sharedMaterial = volInnerMat;
                volInnerRend.shadowCastingMode = ShadowCastingMode.Off;
                volInnerRend.receiveShadows = false;
                volInnerRend.enabled = false;
            }

            // -----------------------------------------------------------------
            // LAYER 3: High-Speed Blazing Ignition Core Streaks (StretchedBillboard, HDR Additive!)
            // -----------------------------------------------------------------
            {
                var go = new GameObject("F4E_FuelDump_TorchCorePS") { layer = tip.gameObject.layer };
                go.transform.SetParent(tip, false);
                go.transform.localPosition = new Vector3(0f, -0.05f, 1.85f);
                psTorchCore = go.AddComponent<ParticleSystem>();
                var main = psTorchCore.main;
                main.loop = true;
                main.playOnAwake = false;
                main.simulationSpace = ParticleSystemSimulationSpace.World;
                main.startLifetime = new ParticleSystem.MinMaxCurve(0.16f, 0.30f);
                main.startSpeed = new ParticleSystem.MinMaxCurve(34f, 54f);
                main.startSize = new ParticleSystem.MinMaxCurve(0.75f, 1.35f);
                main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
                main.startColor = new Color(1.0f, 0.96f, 0.80f, 0.90f);
                main.maxParticles = 700;

                var em = psTorchCore.emission;
                em.enabled = false;
                em.rateOverTime = 220f;
                em.rateOverDistance = 3.2f;

                var iv = psTorchCore.inheritVelocity;
                iv.enabled = true;
                iv.mode = ParticleSystemInheritVelocityMode.Initial;
                iv.curveMultiplier = 0.85f;

                var shape = psTorchCore.shape;
                shape.enabled = true;
                shape.shapeType = ParticleSystemShapeType.Cone;
                shape.angle = 6.5f;
                shape.radius = 0.14f;

                var noise = psTorchCore.noise;
                noise.enabled = true;
                noise.strength = 1.9f;
                noise.frequency = 1.8f;
                noise.scrollSpeed = 3.4f;

                ConfigureSpriteSheet4x4(psTorchCore, 0.35f);

                var col = psTorchCore.colorOverLifetime;
                col.enabled = true;
                var grad = new Gradient();
                grad.SetKeys(
                    new[] {
                        new GradientColorKey(new Color(1.00f, 0.99f, 0.88f), 0f),
                        new GradientColorKey(new Color(1.00f, 0.78f, 0.24f), 0.42f),
                        new GradientColorKey(new Color(1.00f, 0.36f, 0.05f), 1f)
                    },
                    new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(0.88f, 0.12f), new GradientAlphaKey(0.65f, 0.55f), new GradientAlphaKey(0f, 1f) });
                col.color = grad;

                var sz = psTorchCore.sizeOverLifetime;
                sz.enabled = true;
                sz.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0f, 0.48f), new Keyframe(0.38f, 1.45f), new Keyframe(1f, 0.90f)));

                var pr = go.GetComponent<ParticleSystemRenderer>();
                pr.renderMode = ParticleSystemRenderMode.Stretch;
                pr.lengthScale = 2.2f;
                pr.velocityScale = 0.014f;
                pr.sharedMaterial = CreateTorchEffectMat("F4E_FuelDump_TorchCoreMat", fireTex, additive: true, new Color(1.80f, 1.35f, 0.75f, 1f), renderQueue: 3062);
                pr.shadowCastingMode = ShadowCastingMode.Off;
                pr.receiveShadows = false;
            }

            // -----------------------------------------------------------------
            // LAYER 4: Massive Turbulent Alpha-Blended Orange-Crimson Fireballs (35-50m Airshow Fire Ribbon!)
            // Alpha-blended (NOT additive!) so fire retains rich fiery dark-orange contrast in bright noon daylight!
            // -----------------------------------------------------------------
            {
                var go = new GameObject("F4E_FuelDump_TorchPlumePS") { layer = tip.gameObject.layer };
                go.transform.SetParent(tip, false);
                go.transform.localPosition = new Vector3(0f, -0.07f, 2.95f);
                psTorchPlume = go.AddComponent<ParticleSystem>();
                var main = psTorchPlume.main;
                main.loop = true;
                main.playOnAwake = false;
                main.simulationSpace = ParticleSystemSimulationSpace.World;
                main.startLifetime = new ParticleSystem.MinMaxCurve(0.36f, 0.66f);
                main.startSpeed = new ParticleSystem.MinMaxCurve(26f, 44f);
                main.startSize = new ParticleSystem.MinMaxCurve(1.45f, 2.35f);
                main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
                main.startColor = Color.white;
                main.maxParticles = 900;

                var em = psTorchPlume.emission;
                em.enabled = false;
                em.rateOverTime = 240f;
                em.rateOverDistance = 3.2f;

                var iv = psTorchPlume.inheritVelocity;
                iv.enabled = true;
                iv.mode = ParticleSystemInheritVelocityMode.Initial;
                iv.curveMultiplier = 0.83f;

                var shape = psTorchPlume.shape;
                shape.enabled = true;
                shape.shapeType = ParticleSystemShapeType.Cone;
                shape.angle = 11.5f;
                shape.radius = 0.28f;

                var noise = psTorchPlume.noise;
                noise.enabled = true;
                noise.strength = 4.6f;
                noise.frequency = 1.25f;
                noise.scrollSpeed = 2.8f;

                var rol = psTorchPlume.rotationOverLifetime;
                rol.enabled = true;
                rol.z = new ParticleSystem.MinMaxCurve(-2.4f, 2.4f);

                ConfigureSpriteSheet4x4(psTorchPlume, 0.45f);

                var col = psTorchPlume.colorOverLifetime;
                col.enabled = true;
                var grad = new Gradient();
                grad.SetKeys(
                    new[] {
                        new GradientColorKey(new Color(1.00f, 0.94f, 0.72f), 0.00f),
                        new GradientColorKey(new Color(1.00f, 0.72f, 0.34f), 0.28f),
                        new GradientColorKey(new Color(0.96f, 0.44f, 0.14f), 0.62f),
                        new GradientColorKey(new Color(0.45f, 0.12f, 0.04f), 0.88f),
                        new GradientColorKey(new Color(0.14f, 0.06f, 0.04f), 1.00f)
                    },
                    new[] {
                        new GradientAlphaKey(0.00f, 0.00f),
                        new GradientAlphaKey(0.92f, 0.10f),
                        new GradientAlphaKey(0.84f, 0.48f),
                        new GradientAlphaKey(0.42f, 0.80f),
                        new GradientAlphaKey(0.00f, 1.00f)
                    });
                col.color = grad;

                var sz = psTorchPlume.sizeOverLifetime;
                sz.enabled = true;
                sz.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0f, 0.55f), new Keyframe(0.38f, 1.75f), new Keyframe(0.78f, 2.35f), new Keyframe(1f, 2.75f)));

                var pr = go.GetComponent<ParticleSystemRenderer>();
                pr.sharedMaterial = CreateTorchEffectMat("F4E_FuelDump_TorchPlumeMat", fireTex, additive: false, new Color(1.22f, 1.05f, 0.92f, 1f), renderQueue: 3054);
                pr.shadowCastingMode = ShadowCastingMode.Off;
                pr.receiveShadows = false;
            }

            // -----------------------------------------------------------------
            // LAYER 5: Rolling Dark-Charcoal / Black Unburned Kerosene Soot Wake (60-90m Trail!)
            // Renders just behind the fireballs for dramatic real-world airshow soot contrast!
            // -----------------------------------------------------------------
            {
                var go = new GameObject("F4E_FuelDump_TorchSootPS") { layer = tip.gameObject.layer };
                go.transform.SetParent(tip, false);
                go.transform.localPosition = new Vector3(0f, -0.05f, 6.2f);
                psTorchSoot = go.AddComponent<ParticleSystem>();
                var main = psTorchSoot.main;
                main.loop = true;
                main.playOnAwake = false;
                main.simulationSpace = ParticleSystemSimulationSpace.World;
                main.startLifetime = new ParticleSystem.MinMaxCurve(0.85f, 1.65f);
                main.startSpeed = new ParticleSystem.MinMaxCurve(16f, 28f);
                main.startSize = new ParticleSystem.MinMaxCurve(2.2f, 3.6f);
                main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
                main.startColor = Color.white;
                main.gravityModifier = -0.18f; // Warm smoke buoyancy!
                main.maxParticles = 600;

                var em = psTorchSoot.emission;
                em.enabled = false;
                em.rateOverTime = 125f;
                em.rateOverDistance = 1.8f;

                var iv = psTorchSoot.inheritVelocity;
                iv.enabled = true;
                iv.mode = ParticleSystemInheritVelocityMode.Initial;
                iv.curveMultiplier = 0.78f;

                var shape = psTorchSoot.shape;
                shape.enabled = true;
                shape.shapeType = ParticleSystemShapeType.Cone;
                shape.angle = 14f;
                shape.radius = 0.65f;

                var noise = psTorchSoot.noise;
                noise.enabled = true;
                noise.strength = 5.2f;
                noise.frequency = 0.75f;
                noise.scrollSpeed = 1.6f;

                var rol = psTorchSoot.rotationOverLifetime;
                rol.enabled = true;
                rol.z = new ParticleSystem.MinMaxCurve(-1.5f, 1.5f);

                ConfigureSpriteSheet4x4(psTorchSoot, 0.22f);

                var col = psTorchSoot.colorOverLifetime;
                col.enabled = true;
                var grad = new Gradient();
                grad.SetKeys(
                    new[] {
                        new GradientColorKey(new Color(0.24f, 0.14f, 0.08f), 0.00f), // Warm soot-lit edge near fire
                        new GradientColorKey(new Color(0.09f, 0.085f, 0.085f), 0.24f), // Thick black kerosene soot
                        new GradientColorKey(new Color(0.14f, 0.14f, 0.15f), 0.70f),
                        new GradientColorKey(new Color(0.22f, 0.22f, 0.24f), 1.00f)
                    },
                    new[] {
                        new GradientAlphaKey(0.00f, 0.00f),
                        new GradientAlphaKey(0.58f, 0.18f),
                        new GradientAlphaKey(0.46f, 0.55f),
                        new GradientAlphaKey(0.00f, 1.00f)
                    });
                col.color = grad;

                var sz = psTorchSoot.sizeOverLifetime;
                sz.enabled = true;
                sz.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0f, 0.7f), new Keyframe(0.4f, 1.8f), new Keyframe(1f, 3.2f)));

                var pr = go.GetComponent<ParticleSystemRenderer>();
                pr.sharedMaterial = CreateTorchEffectMat("F4E_FuelDump_TorchSootMat", smokeTex, additive: false, Color.white, renderQueue: 3044);
                pr.shadowCastingMode = ShadowCastingMode.Off;
                pr.receiveShadows = false;
            }

            // -----------------------------------------------------------------
            // LAYER 6: Incandescent Burning Fuel Droplets & Ember Streaks
            // -----------------------------------------------------------------
            {
                var go = new GameObject("F4E_FuelDump_TorchSparksPS") { layer = tip.gameObject.layer };
                go.transform.SetParent(tip, false);
                go.transform.localPosition = new Vector3(0f, -0.04f, 2.2f);
                psTorchSparks = go.AddComponent<ParticleSystem>();
                var main = psTorchSparks.main;
                main.loop = true;
                main.playOnAwake = false;
                main.simulationSpace = ParticleSystemSimulationSpace.World;
                main.startLifetime = new ParticleSystem.MinMaxCurve(0.22f, 0.52f);
                main.startSpeed = new ParticleSystem.MinMaxCurve(22f, 52f);
                main.startSize = new ParticleSystem.MinMaxCurve(0.09f, 0.20f);
                main.startColor = new Color(1.0f, 0.78f, 0.26f, 1f);
                main.maxParticles = 200;

                var em = psTorchSparks.emission;
                em.enabled = false;
                em.rateOverTime = 75f;
                em.rateOverDistance = 1.0f;

                var iv = psTorchSparks.inheritVelocity;
                iv.enabled = true;
                iv.mode = ParticleSystemInheritVelocityMode.Initial;
                iv.curveMultiplier = 0.80f;

                var shape = psTorchSparks.shape;
                shape.enabled = true;
                shape.shapeType = ParticleSystemShapeType.Cone;
                shape.angle = 19f;
                shape.radius = 0.35f;

                var noise = psTorchSparks.noise;
                noise.enabled = true;
                noise.strength = 6.5f;
                noise.frequency = 2.2f;

                var col = psTorchSparks.colorOverLifetime;
                col.enabled = true;
                var grad = new Gradient();
                grad.SetKeys(
                    new[] { new GradientColorKey(new Color(1.0f, 0.96f, 0.68f), 0f), new GradientColorKey(new Color(1.0f, 0.42f, 0.06f), 0.6f), new GradientColorKey(new Color(0.6f, 0.12f, 0.02f), 1f) },
                    new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0.85f, 0.55f), new GradientAlphaKey(0f, 1f) });
                col.color = grad;

                var pr = go.GetComponent<ParticleSystemRenderer>();
                pr.renderMode = ParticleSystemRenderMode.Stretch;
                pr.lengthScale = 5.5f;
                pr.velocityScale = 0.022f;
                pr.sharedMaterial = CreateTorchEffectMat("F4E_FuelDump_SparksMat", softTex, additive: true, new Color(2.4f, 1.35f, 0.42f, 1f), renderQueue: 3065);
                pr.shadowCastingMode = ShadowCastingMode.Off;
                pr.receiveShadows = false;
            }

            // Dual Dynamic Flickering URP Fire PointLights (tailfin/stabilators + aft tarmac/water illumination!)
            {
                var ltGo = new GameObject("F4E_FuelDump_TorchLight") { layer = tip.gameObject.layer };
                ltGo.transform.SetParent(tip, false);
                ltGo.transform.localPosition = new Vector3(0f, -0.15f, 4.2f);
                torchLight = ltGo.AddComponent<Light>();
                torchLight.type = LightType.Point;
                torchLight.color = new Color(1.0f, 0.50f, 0.14f);
                torchLight.range = 46f;
                torchLight.intensity = 0f;
                torchLight.shadows = LightShadows.None;
                torchLight.enabled = false;

                var ltGo2 = new GameObject("F4E_FuelDump_TorchLightAft") { layer = tip.gameObject.layer };
                ltGo2.transform.SetParent(tip, false);
                ltGo2.transform.localPosition = new Vector3(0f, -0.25f, 12.5f);
                torchLightAft = ltGo2.AddComponent<Light>();
                torchLightAft.type = LightType.Point;
                torchLightAft.color = new Color(1.0f, 0.38f, 0.08f);
                torchLightAft.range = 54f;
                torchLightAft.intensity = 0f;
                torchLightAft.shadows = LightShadows.None;
                torchLightAft.enabled = false;
            }

            // Procedural Roaring & Crackling Kerosene Torch AudioSource (muffled in cockpit!)
            {
                var auGo = new GameObject("F4E_FuelDump_TorchAudio") { layer = tip.gameObject.layer };
                auGo.transform.SetParent(tip, false);
                auGo.transform.localPosition = new Vector3(0f, -0.05f, 3.2f);
                torchAudio = auGo.AddComponent<AudioSource>();
                torchAudio.clip = GetOrCreateTorchAudioClip();
                torchAudio.loop = true;
                torchAudio.playOnAwake = false;
                torchAudio.spatialBlend = 1f;
                torchAudio.rolloffMode = AudioRolloffMode.Logarithmic;
                torchAudio.minDistance = 8f;
                torchAudio.maxDistance = 420f;
                torchAudio.volume = 0f;

                torchLowPass = auGo.AddComponent<AudioLowPassFilter>();
                torchLowPass.cutoffFrequency = 6800f;
                torchLowPass.lowpassResonanceQ = 1.0f;
            }
        }

        private bool IsAnyAfterburnerLit()
        {
            if (aircraft == null || aircraft.disabled) return false;
            if (jetNozzles != null)
            {
                for (int i = 0; i < jetNozzles.Length; i++)
                {
                    var jn = jetNozzles[i];
                    if (jn == null) continue;
                    IEnumerable abs = null;
                    if (JetNozzleAfterburnersField != null)
                    {
                        try { abs = JetNozzleAfterburnersField.GetValue(jn) as IEnumerable; } catch { }
                    }
                    if (abs == null) continue;
                    foreach (var abObj in abs)
                    {
                        if (abObj == null) continue;
                        if (AfterburnerAmountField == null)
                            AfterburnerAmountField = abObj.GetType().GetField("afterburnerAmount", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                        if (AfterburnerAmountField != null)
                        {
                            try
                            {
                                if ((float)AfterburnerAmountField.GetValue(abObj) > 0.06f)
                                    return true;
                            }
                            catch { }
                        }
                    }
                }
            }
            for (int i = 0; i < abFlames.Count; i++)
            {
                if (abFlames[i] != null && abFlames[i].enabled) return true;
            }
            // Fallback: check live throttle input in afterburner detent (>= 0.895) with fuel remaining
            try
            {
                var inp = aircraft.GetInputs();
                if (inp != null && inp.throttle >= 0.895f && aircraft.fuelLevel > 0.01f)
                    return true;
            }
            catch { }
            return false;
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

        private void UpdateFuelDump(float dt, bool isPlayer)
        {
            bool tailAlive = fuelDumpTip != null && fuelDumpTip.gameObject.activeInHierarchy && !aircraft.disabled;

            KeyCode dumpKey = Plugin.FuelDumpKey != null ? Plugin.FuelDumpKey.Value : KeyCode.J;
            if (isPlayer && !aircraft.disabled && dumpKey != KeyCode.None && Input.GetKeyDown(dumpKey))
            {
                if (!fuelDumpOpen)
                {
                    if (tailAlive && aircraft.fuelLevel > FuelDumpReserveRatio + 0.005f)
                    {
                        fuelDumpOpen = true;
                    }
                }
                else
                {
                    fuelDumpOpen = false;
                }
            }

            if (fuelDumpOpen)
            {
                if (!tailAlive || aircraft.fuelLevel <= FuelDumpReserveRatio)
                {
                    fuelDumpOpen = false;
                }
                else
                {
                    float cap = 5500f;
                    if (AircraftFuelCapacityField != null)
                    {
                        try
                        {
                            float fc = (float)AircraftFuelCapacityField.GetValue(aircraft);
                            if (fc > 10f) cap = fc;
                        }
                        catch { }
                    }
                    else if (aircraft.fuelLevel > 0.02f)
                    {
                        float est = aircraft.GetFuelQuantity() / aircraft.fuelLevel;
                        if (est > 10f) cap = est;
                    }
                    float drawKg = cap * FuelDumpRateFractionPerSec * dt;
                    // Clamp so we never drain below reserve
                    float maxRemovable = Mathf.Max(0f, (aircraft.fuelLevel - FuelDumpReserveRatio) * cap);
                    drawKg = Mathf.Min(drawKg, maxRemovable);
                    if (drawKg > 0.0001f)
                    {
                        try
                        {
                            aircraft.UseFuel(drawKg);
                        }
                        catch
                        {
                            aircraft.fuelLevel = Mathf.Max(FuelDumpReserveRatio, aircraft.fuelLevel - FuelDumpRateFractionPerSec * dt);
                        }
                    }
                }
            }

            bool wantBurn = fuelDumpOpen && tailAlive && IsAnyAfterburnerLit();
            dumpAndBurnActive = wantBurn;
            dumpBurnBlend = Mathf.MoveTowards(dumpBurnBlend, dumpAndBurnActive ? 1f : 0f, dt * (dumpAndBurnActive ? 6.0f : 4.2f));
            float speedScale = Mathf.Clamp(aircraft.speed / 130f, 0.72f, 2.2f);
            float tNow = Time.time;

            // Layer 1A: Pressurized JP-4 liquid/mist jet bridging the ~1.55m Ignition Gap!
            if (psFuelJet != null)
            {
                bool emitJet = fuelDumpOpen && tailAlive;
                var em = psFuelJet.emission;
                em.enabled = emitJet;
                var main = psFuelJet.main;
                // Shorter tight stream when burning so it terminates cleanly inside the ignition throat!
                main.startLifetime = dumpAndBurnActive
                    ? new ParticleSystem.MinMaxCurve(0.055f, 0.095f)
                    : new ParticleSystem.MinMaxCurve(0.14f, 0.24f);
                if (emitJet && !psFuelJet.isPlaying) psFuelJet.Play();
                else if (!emitJet && psFuelJet.isPlaying) psFuelJet.Stop(false, ParticleSystemStopBehavior.StopEmitting);
            }

            // Layer 1B: Billowing dry white JP-4 mist (full during dry dump, suppressed while fuel is combusting!)
            if (psVaporMist != null)
            {
                bool emitVapor = fuelDumpOpen && tailAlive && !dumpAndBurnActive;
                var em = psVaporMist.emission;
                em.enabled = emitVapor;
                if (emitVapor && !psVaporMist.isPlaying) psVaporMist.Play();
                else if (!emitVapor && psVaporMist.isPlaying) psVaporMist.Stop(false, ParticleSystemStopBehavior.StopEmitting);
            }

            // Layer 2: Continuous 3D Volumetric Roaring Torch Core (scrolling turbulent flame sheath + blinding HDR core!)
            if (volTorchRoot != null && volOuterRend != null && volInnerRend != null)
            {
                bool showVol = dumpBurnBlend > 0.01f && tailAlive;
                volOuterRend.enabled = showVol;
                volInnerRend.enabled = showVol;
                if (showVol)
                {
                    float scrollSpd = 2.6f + 1.8f * speedScale;
                    volScrollOuter = (volScrollOuter - dt * scrollSpd) % 10f;
                    volScrollInner = (volScrollInner - dt * scrollSpd * 1.48f) % 10f;

                    float flickA = 0.88f + 0.12f * Mathf.Sin(tNow * 39f) * Mathf.Cos(tNow * 23.7f);
                    float flickB = 0.90f + 0.10f * Mathf.Sin(tNow * 53f + 1.1f);
                    float lenScale = Mathf.Lerp(0.45f, Mathf.Clamp(0.82f + aircraft.speed / 280f, 0.85f, 1.50f), dumpBurnBlend) * flickA;
                    float radScale = Mathf.Lerp(0.35f, 1.0f, dumpBurnBlend) * (0.92f + 0.08f * Mathf.Sin(tNow * 31f));

                    // Organic aerodynamic buffet/undulation of the roaring fire sheath
                    float swayX = Mathf.Sin(tNow * 19.5f) * 2.4f;
                    float swayY = Mathf.Cos(tNow * 15.2f) * 2.1f;
                    volTorchRoot.localScale = new Vector3(radScale, radScale, lenScale);
                    volTorchRoot.localRotation = Quaternion.Euler(swayX, swayY, 0f);
                    // Opposite counter-rotation of outer vs inner sheaths gives rich 3D turbulent flame parallax!
                    volOuterRend.transform.localRotation = Quaternion.Euler(0f, 0f, (tNow * 95f) % 360f);
                    volInnerRend.transform.localRotation = Quaternion.Euler(0f, 0f, (-tNow * 155f) % 360f);

                    if (volOuterMat != null)
                    {
                        volOuterMat.mainTextureOffset = new Vector2(0f, volScrollOuter);
                        if (volOuterMat.HasProperty("_BaseMap")) volOuterMat.SetTextureOffset("_BaseMap", new Vector2(0f, volScrollOuter));
                        Color oc = new Color(1.18f * flickA, 0.92f * flickA, 0.74f, 0.92f * dumpBurnBlend);
                        if (volOuterMat.HasProperty("_BaseColor")) volOuterMat.SetColor("_BaseColor", oc);
                        if (volOuterMat.HasProperty("_Color")) volOuterMat.SetColor("_Color", oc);
                    }
                    if (volInnerMat != null)
                    {
                        volInnerMat.mainTextureOffset = new Vector2(0f, volScrollInner);
                        if (volInnerMat.HasProperty("_BaseMap")) volInnerMat.SetTextureOffset("_BaseMap", new Vector2(0f, volScrollInner));
                        Color ic = new Color(2.25f * flickB, 1.62f * flickB, 0.76f * flickB, 0.95f * dumpBurnBlend);
                        if (volInnerMat.HasProperty("_BaseColor")) volInnerMat.SetColor("_BaseColor", ic);
                        if (volInnerMat.HasProperty("_Color")) volInnerMat.SetColor("_Color", ic);
                    }
                }
            }

            // Layer 3: High-speed stretched incandescent ignition core streaks
            if (psTorchCore != null)
            {
                var em = psTorchCore.emission;
                em.enabled = dumpAndBurnActive;
                var main = psTorchCore.main;
                main.startSpeed = new ParticleSystem.MinMaxCurve(32f * speedScale, 52f * speedScale);
                if (dumpAndBurnActive && !psTorchCore.isPlaying) psTorchCore.Play();
                else if (!dumpAndBurnActive && psTorchCore.isPlaying) psTorchCore.Stop(false, ParticleSystemStopBehavior.StopEmitting);
            }

            // Layer 4: Massive alpha-blended billowing orange-crimson fireballs
            if (psTorchPlume != null)
            {
                var em = psTorchPlume.emission;
                em.enabled = dumpAndBurnActive;
                var main = psTorchPlume.main;
                main.startSpeed = new ParticleSystem.MinMaxCurve(24f * speedScale, 42f * speedScale);
                if (dumpAndBurnActive && !psTorchPlume.isPlaying) psTorchPlume.Play();
                else if (!dumpAndBurnActive && psTorchPlume.isPlaying) psTorchPlume.Stop(false, ParticleSystemStopBehavior.StopEmitting);
            }

            // Layer 5: Rolling dark-charcoal / black unburned kerosene soot wake
            if (psTorchSoot != null)
            {
                var em = psTorchSoot.emission;
                em.enabled = dumpAndBurnActive;
                var main = psTorchSoot.main;
                main.startSpeed = new ParticleSystem.MinMaxCurve(14f * speedScale, 26f * speedScale);
                if (dumpAndBurnActive && !psTorchSoot.isPlaying) psTorchSoot.Play();
                else if (!dumpAndBurnActive && psTorchSoot.isPlaying) psTorchSoot.Stop(false, ParticleSystemStopBehavior.StopEmitting);
            }

            // Layer 6: Glowing incandescent fuel sparks / ember streaks
            if (psTorchSparks != null)
            {
                var em = psTorchSparks.emission;
                em.enabled = dumpAndBurnActive;
                if (dumpAndBurnActive && !psTorchSparks.isPlaying) psTorchSparks.Play();
                else if (!dumpAndBurnActive && psTorchSparks.isPlaying) psTorchSparks.Stop(false, ParticleSystemStopBehavior.StopEmitting);
            }

            // Dual dynamic flickering URP fire illumination lights
            if (torchLight != null)
            {
                if (dumpBurnBlend > 0.01f)
                {
                    float flicker = 0.76f + 0.24f * Mathf.Sin(tNow * 43f) * Mathf.Cos(tNow * 27.3f);
                    torchLight.enabled = true;
                    torchLight.intensity = 16.5f * dumpBurnBlend * flicker;
                    if (torchLightAft != null)
                    {
                        float f2 = 0.78f + 0.22f * Mathf.Cos(tNow * 33f + 1.4f);
                        torchLightAft.enabled = true;
                        torchLightAft.intensity = 10.5f * dumpBurnBlend * f2;
                    }
                }
                else
                {
                    if (torchLight.enabled) { torchLight.intensity = 0f; torchLight.enabled = false; }
                    if (torchLightAft != null && torchLightAft.enabled) { torchLightAft.intensity = 0f; torchLightAft.enabled = false; }
                }
            }

            if (torchAudio != null)
            {
                if (dumpBurnBlend > 0.01f)
                {
                    bool inCockpit = isPlayer && CameraStateManager.cameraMode == CameraMode.cockpit;
                    float targetVol = inCockpit ? 0.07f : 0.38f;
                    float targetCutoff = inCockpit ? 420f : 6800f;
                    smoothTorchVolScale = Mathf.Lerp(smoothTorchVolScale, targetVol, Mathf.Clamp01(dt * 12f));
                    smoothTorchCutoff = Mathf.Lerp(smoothTorchCutoff, targetCutoff, Mathf.Clamp01(dt * 12f));

                    if (!torchAudio.isPlaying) torchAudio.Play();
                    torchAudio.volume = smoothTorchVolScale * dumpBurnBlend;
                    torchAudio.pitch = 0.86f + 0.20f * Mathf.Clamp01(aircraft.speed / 280f);
                    if (torchLowPass != null)
                        torchLowPass.cutoffFrequency = smoothTorchCutoff;
                }
                else if (torchAudio.isPlaying)
                {
                    torchAudio.volume = 0f;
                    torchAudio.Stop();
                }
            }
        }

        // =========================================================================
        // AN/ASQ-153 PAVE SPIKE TARGETING POD RUNTIME
        // =========================================================================
        private void CaptureBaselineTargetingHardware()
        {
            if (baselineLaserCaptured || aircraft == null) return;
            var ld = aircraft.GetLaserDesignator() ?? aircraft.GetComponentInChildren<LaserDesignator>(true);
            if (ld != null)
            {
                if (LaserRangeField != null)
                {
                    try { baselineLaserRange = (float)LaserRangeField.GetValue(ld); } catch { }
                }
                if (LaserMaxTargetsField != null)
                {
                    try { baselineLaserMaxTargets = (int)LaserMaxTargetsField.GetValue(ld); } catch { }
                }
                if (baselineLaserRange <= 100f) baselineLaserRange = 10000f;
                if (baselineLaserMaxTargets <= 0) baselineLaserMaxTargets = 4;
                baselineLaserCaptured = true;
            }

            if (aircraft.targetCam != null && TargetCamFwdMountField != null && baselineTargetCamMount == null)
            {
                try { baselineTargetCamMount = TargetCamFwdMountField.GetValue(aircraft.targetCam) as Transform; } catch { }
            }
        }

        private void ScanPaveSpikeAttachment()
        {
            paveSpikeEquipped = false;
            paveSpikeRoot = null;
            paveSpikeRoll = null;
            paveSpikePitch = null;
            paveSpikeLaserEye = null;

            if (aircraft == null) return;

            // Check both live spawned hardpoint prefabs AND WeaponManager hardpointSets
            var wm = aircraft.weaponManager;
            if (wm != null && wm.hardpointSets != null)
            {
                for (int s = 0; s < wm.hardpointSets.Length; s++)
                {
                    var set = wm.hardpointSets[s];
                    if (set == null) continue;
                    bool mountIsPave = F4Loader.IsPaveSpikeMount(set.mount.WeaponMount);
                    if (set.hardpoints == null) continue;
                    for (int h = 0; h < set.hardpoints.Count; h++)
                    {
                        var hp = set.hardpoints[h];
                        if (hp == null) continue;
                        var sp = Traverse.Create(hp).Field("spawnedPrefab").GetValue<GameObject>();
                        if (sp == null) continue;
                        bool spIsPave = mountIsPave || sp.name.IndexOf("PaveSpike", StringComparison.OrdinalIgnoreCase) >= 0;
                        if (!spIsPave) continue;

                        // Authentic F-4E Asymmetric Mount: ONLY keep Forward-Left recess (h == 0)! Hide duplicate right-side pod!
                        if (h > 0)
                        {
                            if (sp.activeSelf) sp.SetActive(false);
                            foreach (var r in sp.GetComponentsInChildren<Renderer>(true))
                            {
                                if (r != null) { r.enabled = false; r.forceRenderingOff = true; }
                            }
                            continue;
                        }

                        if (!sp.activeSelf) sp.SetActive(true);
                        paveSpikeEquipped = true;
                        paveSpikeRoot = sp.transform.Find("F4E_PaveSpike_VisualRoot") ?? sp.transform;
                        paveSpikeRoll = FindDeepChild(paveSpikeRoot, "F4E_PaveSpike_GimbalRoll");
                        paveSpikePitch = FindDeepChild(paveSpikeRoot, "F4E_PaveSpike_GimbalPitch");
                        var eyeTr = FindDeepChild(paveSpikeRoot, "F4E_PaveSpike_LaserEye");
                        if (eyeTr != null)
                        {
                            paveSpikeLaserEye = eyeTr.GetComponent<Renderer>();
                            if (paveSpikeLaserEye != null && paveSpikeLaserEyeMat == null)
                            {
                                paveSpikeLaserEyeMat = new Material(paveSpikeLaserEye.sharedMaterial);
                                paveSpikeLaserEye.sharedMaterial = paveSpikeLaserEyeMat;
                            }
                            else if (paveSpikeLaserEye != null && paveSpikeLaserEyeMat != null)
                            {
                                paveSpikeLaserEye.sharedMaterial = paveSpikeLaserEyeMat;
                            }
                        }

                        // Ensure atmospheric green laser beam LineRenderer attached to nose eyeball!
                        if (paveSpikePitch != null)
                        {
                            var beamTr = paveSpikePitch.Find("F4E_PaveSpike_LaserBeam");
                            if (beamTr == null)
                            {
                                var bGo = new GameObject("F4E_PaveSpike_LaserBeam") { layer = sp.layer };
                                bGo.transform.SetParent(paveSpikePitch, false);
                                bGo.transform.localPosition = new Vector3(-0.025f, -0.020f, 0.101f);
                                paveSpikeBeam = bGo.AddComponent<LineRenderer>();
                                paveSpikeBeam.useWorldSpace = true;
                                paveSpikeBeam.positionCount = 2;
                                paveSpikeBeam.startWidth = 0.022f;
                                paveSpikeBeam.endWidth = 0.18f;
                                paveSpikeBeam.shadowCastingMode = ShadowCastingMode.Off;
                                paveSpikeBeam.receiveShadows = false;
                                var bMat = F4Loader.CreateAeroEffectMaterial("F4E_PaveSpike_BeamMat", Texture2D.whiteTexture, additive: true, renderQueue: 3065);
                                bMat.SetColor("_BaseColor", new Color(0.18f, 1.0f, 0.36f, 0.48f));
                                paveSpikeBeam.sharedMaterial = bMat;
                                var grad = new Gradient();
                                grad.SetKeys(
                                    new[] { new GradientColorKey(new Color(0.32f, 1.0f, 0.45f), 0f), new GradientColorKey(new Color(0.10f, 0.85f, 0.28f), 1f) },
                                    new[] { new GradientAlphaKey(0.60f, 0f), new GradientAlphaKey(0.16f, 0.55f), new GradientAlphaKey(0.0f, 1f) });
                                paveSpikeBeam.colorGradient = grad;
                                paveSpikeBeam.enabled = false;
                            }
                            else
                            {
                                paveSpikeBeam = beamTr.GetComponent<LineRenderer>();
                            }
                        }
                    }
                }
            }

            if (paveSpikeEquipped != paveSpikeLastEquipped)
            {
                paveSpikeLastEquipped = paveSpikeEquipped;
                ApplyPaveSpikeHardwareBoost(paveSpikeEquipped);
                if (paveSpikeEquipped && !paveSpikeNotified && IsLocalPlayerAircraft())
                {
                    paveSpikeNotified = true;
                    AircraftActionsReport.i?.ReportText("AN/ASQ-153 Pave Spike Online — 22 km / 8-Target Laser Designator", 4.0f);
                }
            }
        }

        private void ApplyPaveSpikeHardwareBoost(bool active)
        {
            CaptureBaselineTargetingHardware();

            // 1. Upgrade LaserDesignator range (22 km) & simultaneous target count (8) when Pave Spike is carried!
            var ld = aircraft.GetLaserDesignator() ?? aircraft.GetComponentInChildren<LaserDesignator>(true);
            if (ld != null)
            {
                try
                {
                    if (LaserRangeField != null)
                        LaserRangeField.SetValue(ld, active ? Mathf.Max(22000f, baselineLaserRange) : baselineLaserRange);
                    if (LaserMaxTargetsField != null)
                        LaserMaxTargetsField.SetValue(ld, active ? Mathf.Max(8, baselineLaserMaxTargets) : baselineLaserMaxTargets);
                }
                catch { }
            }

            // 2. Bind TargetCam forward mount onto the Pave Spike optical head for unobstructed downward TGP vision!
            if (aircraft.targetCam != null && TargetCamFwdMountField != null)
            {
                try
                {
                    if (active && visualRoot != null)
                    {
                        if (paveSpikeCamAnchor == null)
                        {
                            var go = new GameObject("F4E_PaveSpike_TargetCamAnchor");
                            go.transform.SetParent(visualRoot, false);
                            go.transform.localPosition = new Vector3(-0.525f, -0.260f, 4.78f);
                            go.transform.localRotation = Quaternion.identity;
                            paveSpikeCamAnchor = go.transform;
                        }
                        TargetCamFwdMountField.SetValue(aircraft.targetCam, paveSpikeCamAnchor);
                    }
                    else if (baselineTargetCamMount != null)
                    {
                        TargetCamFwdMountField.SetValue(aircraft.targetCam, baselineTargetCamMount);
                    }
                }
                catch { }
            }
        }

        private void UpdatePaveSpike(float dt)
        {
            if (Time.time >= nextPaveSpikeScan)
            {
                nextPaveSpikeScan = Time.time + 0.45f;
                ScanPaveSpikeAttachment();
            }

            if (!paveSpikeEquipped || paveSpikeRoot == null || aircraft.disabled)
            {
                if (paveSpikeBeam != null && paveSpikeBeam.enabled) paveSpikeBeam.enabled = false;
                return;
            }

            // Query actively lased target (or current primary target for pre-slew tracking!)
            Unit trackedTarget = null;
            bool activelyLasing = false;
            var ld = aircraft.GetLaserDesignator();
            if (ld != null)
            {
                try
                {
                    trackedTarget = ld.GetLasedTarget();
                    if (trackedTarget != null) activelyLasing = true;
                }
                catch { }
            }
            if (trackedTarget == null && aircraft.weaponManager != null)
            {
                try
                {
                    var tList = aircraft.weaponManager.GetTargetList();
                    if (tList != null && tList.Count > 0)
                        trackedTarget = tList[0];
                }
                catch { }
            }

            float targetRoll = 0f;
            float targetPitch = 0f;

            if (trackedTarget != null && paveSpikeRoll != null && paveSpikePitch != null)
            {
                Vector3 toTgtWorld = trackedTarget.transform.position - paveSpikeRoll.position;
                Vector3 localDir = paveSpikeRoot.InverseTransformDirection(toTgtWorld).normalized;
                // Authentic Pave Spike roll-over-pitch gimbal kinematics:
                // Roll cylinder aligns target into gimbal pitch plane, then pitch slews eyeball down/up!
                if (localDir.z > -0.65f)
                {
                    float offAxisMag = Mathf.Sqrt(localDir.x * localDir.x + localDir.y * localDir.y);
                    if (offAxisMag > 0.01f)
                    {
                        targetRoll = Mathf.Atan2(localDir.x, -localDir.y) * Mathf.Rad2Deg;
                    }
                    targetPitch = Mathf.Clamp(Mathf.Atan2(offAxisMag, Mathf.Max(0.05f, localDir.z)) * Mathf.Rad2Deg, 0f, 118f);
                }
            }

            smoothGimbalRoll = Mathf.MoveTowardsAngle(smoothGimbalRoll, targetRoll, dt * 165f);
            smoothGimbalPitch = Mathf.MoveTowards(smoothGimbalPitch, targetPitch, dt * 140f);

            if (paveSpikeRoll != null)
                paveSpikeRoll.localRotation = Quaternion.Euler(0f, 0f, smoothGimbalRoll);
            if (paveSpikePitch != null)
                paveSpikePitch.localRotation = Quaternion.Euler(smoothGimbalPitch, 0f, 0f);

            // Illuminate emerald laser aperture eye & render subtle laser beam when actively lasing!
            if (paveSpikeLaserEyeMat != null)
            {
                Color eyeEmit = activelyLasing ? new Color(0.15f, 2.8f, 0.45f, 1f) : new Color(0.01f, 0.06f, 0.02f, 1f);
                if (paveSpikeLaserEyeMat.HasProperty("_EmissionColor"))
                    paveSpikeLaserEyeMat.SetColor("_EmissionColor", eyeEmit);
            }

            bool showBeam = activelyLasing && trackedTarget != null &&
                            (Plugin.ShowPaveSpikeLaserBeam == null || Plugin.ShowPaveSpikeLaserBeam.Value);
            if (paveSpikeBeam != null)
            {
                if (showBeam && paveSpikePitch != null)
                {
                    Vector3 origin = paveSpikePitch.TransformPoint(new Vector3(-0.025f, -0.020f, 0.101f));
                    Vector3 toTgt = trackedTarget.transform.position - origin;
                    float dist = Mathf.Min(toTgt.magnitude, 2400f); // Atmospheric visible beam segment fading out over 2.4km
                    paveSpikeBeam.enabled = true;
                    paveSpikeBeam.SetPosition(0, origin);
                    paveSpikeBeam.SetPosition(1, origin + toTgt.normalized * dist);
                }
                else if (paveSpikeBeam.enabled)
                {
                    paveSpikeBeam.enabled = false;
                }
            }
        }

        // =========================================================================
        // WINGTIP NAV DOMES & FIN-CAP BEACON (NATIVE IN-GAME NAVLIGHTS LOGIC)
        // =========================================================================
        private void BindNavLightRenderers()
        {
            if (visualRoot == null) return;
            var rends = visualRoot.GetComponentsInChildren<MeshRenderer>(true);
            Transform beaconRoot = null;

            for (int i = 0; i < rends.Length; i++)
            {
                var r = rends[i];
                if (r == null || r.sharedMaterial == null) continue;
                string mName = r.sharedMaterial.name;

                if (mName.StartsWith("F4E_Lighting_TailBeaconMat"))
                {
                    if (beaconRuntimeMat == null) beaconRuntimeMat = new Material(r.sharedMaterial);
                    r.sharedMaterial = beaconRuntimeMat;
                    beaconRoot = r.transform.parent;
                }
                else if (mName.StartsWith("F4E_Lighting_NavRedMat"))
                {
                    if (navRedRuntimeMat == null) navRedRuntimeMat = new Material(r.sharedMaterial);
                    r.sharedMaterial = navRedRuntimeMat;
                }
                else if (mName.StartsWith("F4E_Lighting_NavGreenMat"))
                {
                    if (navGreenRuntimeMat == null) navGreenRuntimeMat = new Material(r.sharedMaterial);
                    r.sharedMaterial = navGreenRuntimeMat;
                }
            }

            if (beaconRoot != null && beaconPointLight == null)
            {
                // Dynamic ruby-red PointLight washing the upper vertical fin & rudder on each strobe pulse!
                var ltGo = new GameObject("F4E_Lighting_TailBeacon_PointLight") { layer = beaconRoot.gameObject.layer };
                ltGo.transform.SetParent(beaconRoot, false);
                ltGo.transform.localPosition = new Vector3(0f, 0.14f, 0f);
                beaconPointLight = ltGo.AddComponent<Light>();
                beaconPointLight.type = LightType.Point;
                beaconPointLight.color = new Color(1.0f, 0.08f, 0.06f);
                beaconPointLight.range = 8.5f;
                beaconPointLight.intensity = 0f;
                beaconPointLight.shadows = LightShadows.None;
                beaconPointLight.enabled = false;

                // Soft additive ruby halo billboard around the fin-cap beacon dome
                var haloGo = new GameObject("F4E_Lighting_TailBeacon_Halo") { layer = beaconRoot.gameObject.layer };
                haloGo.transform.SetParent(beaconRoot, false);
                haloGo.transform.localPosition = new Vector3(0f, 0.045f, 0f);
                haloGo.AddComponent<MeshFilter>().sharedMesh = BuildQuadMesh();
                beaconHaloRend = haloGo.AddComponent<MeshRenderer>();
                beaconHaloMat = F4Loader.CreateAeroEffectMaterial("F4E_Lighting_BeaconHaloMat", GetOrCreateSoftFlameTexture(), additive: true, renderQueue: 3070);
                beaconHaloMat.SetColor("_BaseColor", new Color(1.0f, 0.08f, 0.06f, 0f));
                beaconHaloRend.sharedMaterial = beaconHaloMat;
                beaconHaloRend.shadowCastingMode = ShadowCastingMode.Off;
                beaconHaloRend.receiveShadows = false;
                beaconHaloRend.enabled = false;
                haloGo.transform.localScale = Vector3.one * 0.65f;
            }
        }

        private static Mesh BuildQuadMesh()
        {
            var m = new Mesh { name = "F4E_BeaconHaloQuad" };
            m.vertices = new[]
            {
                new Vector3(-0.5f, -0.5f, 0f),
                new Vector3( 0.5f, -0.5f, 0f),
                new Vector3( 0.5f,  0.5f, 0f),
                new Vector3(-0.5f,  0.5f, 0f)
            };
            m.uv = new[] { new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(0f, 1f) };
            m.triangles = new[] { 0, 2, 1, 0, 3, 2 };
            m.RecalculateNormals();
            return m;
        }

        /// <summary>
        /// Reads Nuclear Option's native NavLights state directly from its non-gear NavLight entries
        /// (falls back to NavLights.isOn), so gear-linked Auto mode and the in-game Nav Lights toggle
        /// drive every F-4 exterior light accurately even right after spawn in selectionState.
        /// </summary>
        private bool IsInGameNavLightsOn()
        {
            if (navLightsManager == null && aircraft != null)
                navLightsManager = aircraft.GetComponentInChildren<NavLights>(true);
            if (navLightsManager == null) return false;

            if (NavLightsArrayField != null && NavLightEntryIsOnField != null)
            {
                try
                {
                    var arr = NavLightsArrayField.GetValue(navLightsManager) as Array;
                    if (arr != null && arr.Length > 0)
                    {
                        bool foundNonGearLight = false;
                        for (int i = 0; i < arr.Length; i++)
                        {
                            object entry = arr.GetValue(i);
                            if (entry == null) continue;
                            if (NavLightEntryGearField != null && NavLightEntryGearField.GetValue(entry) != null)
                                continue;
                            if (NavLightEntryControlStateField != null)
                            {
                                object cs = NavLightEntryControlStateField.GetValue(entry);
                                if (cs != null && Convert.ToInt32(cs) == 0) // ControlledState.Never
                                    continue;
                            }
                            foundNonGearLight = true;
                            if ((bool)NavLightEntryIsOnField.GetValue(entry))
                                return true;
                        }
                        if (foundNonGearLight) return false;
                    }
                }
                catch { }
            }

            if (NavLightsIsOnField != null)
            {
                try { return (bool)NavLightsIsOnField.GetValue(navLightsManager); } catch { }
            }
            return false;
        }

        private void UpdateNavLights(float dt)
        {
            bool powered = !aircraft.disabled;
            bool navOn = powered && IsInGameNavLightsOn();

            navLightBrightness = Mathf.MoveTowards(navLightBrightness, navOn ? 1f : 0f, dt * 8.0f);

            // 1. Update Wingtip Red (Port) / Green (Starboard) Nav Lenses strictly from in-game NavLights
            if (navRedRuntimeMat != null && navRedRuntimeMat.HasProperty("_EmissionColor"))
                navRedRuntimeMat.SetColor("_EmissionColor", new Color(1.0f, 0.08f, 0.05f, 1f) * (3.2f * navLightBrightness));
            if (navGreenRuntimeMat != null && navGreenRuntimeMat.HasProperty("_EmissionColor"))
                navGreenRuntimeMat.SetColor("_EmissionColor", new Color(0.08f, 1.0f, 0.24f, 1f) * (3.2f * navLightBrightness));

            // 2. Update Fin-Cap Anti-Collision Red Double-Strobe Beacon strictly from in-game NavLights
            float beaconPulse = 0f;
            if (navOn)
            {
                beaconPhase = (beaconPhase + dt) % 1.15f;
                // Crisp USAF double-flash + slight rotating sweep glow (0.00..0.11s & 0.19..0.29s)
                if (beaconPhase < 0.11f)
                    beaconPulse = Mathf.Sin((beaconPhase / 0.11f) * Mathf.PI);
                else if (beaconPhase >= 0.19f && beaconPhase < 0.29f)
                    beaconPulse = Mathf.Sin(((beaconPhase - 0.19f) / 0.10f) * Mathf.PI) * 0.92f;
                else
                    beaconPulse = 0.04f; // faint warm filament residual glow
            }

            if (beaconRuntimeMat != null && beaconRuntimeMat.HasProperty("_EmissionColor"))
            {
                beaconRuntimeMat.SetColor("_EmissionColor", new Color(1.0f, 0.06f, 0.04f, 1f) * (5.2f * beaconPulse));
            }
            if (beaconPointLight != null)
            {
                bool activeLt = beaconPulse > 0.08f && (beaconPointLight.transform.parent == null || beaconPointLight.transform.parent.gameObject.activeInHierarchy);
                beaconPointLight.enabled = activeLt;
                if (activeLt) beaconPointLight.intensity = 4.6f * beaconPulse;
            }
            if (beaconHaloRend != null && beaconHaloMat != null)
            {
                bool showHalo = beaconPulse > 0.08f && (beaconHaloRend.transform.parent == null || beaconHaloRend.transform.parent.gameObject.activeInHierarchy);
                if (beaconHaloRend.enabled != showHalo) beaconHaloRend.enabled = showHalo;
                if (showHalo)
                {
                    Camera cam = Camera.main;
                    if (cam != null)
                        beaconHaloRend.transform.rotation = cam.transform.rotation;
                    beaconHaloMat.SetColor("_BaseColor", new Color(1.0f, 0.10f, 0.07f, 0.78f * beaconPulse));
                    beaconHaloRend.transform.localScale = Vector3.one * (0.45f + 0.55f * beaconPulse);
                }
            }
        }

        private static Transform FindDeepChild(Transform parent, string name)
        {
            if (parent == null) return null;
            for (int i = 0; i < parent.childCount; i++)
            {
                var c = parent.GetChild(i);
                if (c.name == name) return c;
                var found = FindDeepChild(c, name);
                if (found != null) return found;
            }
            return null;
        }

        private void Update()
        {
            if (!visualsInitialized)
            {
                if (Time.time >= nextInitTry)
                {
                    nextInitTry = Time.time + 0.5f;
                    TryInitialize();
                }
                return;
            }
            if (aircraft == null) return;

            float dt = Time.deltaTime;
            bool isPlayer = IsLocalPlayerAircraft();

            if (fuelDumpTip == null && visualRoot != null)
            {
                foreach (var tr in visualRoot.GetComponentsInChildren<Transform>(true))
                {
                    if (tr != null && tr.name == "F4E_FuelDump_Tip")
                    {
                        fuelDumpTip = tr;
                        BuildFuelDumpVfx(fuelDumpTip);
                        break;
                    }
                }
            }

            UpdateFuelDump(dt, isPlayer);
            UpdatePaveSpike(dt);
            UpdateNavLights(dt);
        }
    }
}
