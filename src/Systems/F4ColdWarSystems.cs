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

                var netId = podRoot.AddComponent<NetworkIdentity>();
                netId.PrefabHash = (PaveSpikeJsonKey + "_prefab_v1").GetHashCode();
                netId.ClearNetworkBehaviourCache();
                Traverse.Create(netId).Field("_hasSpawned").SetValue(false);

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
                    bool mountIsPave = F4Loader.IsPaveSpikeMount(set.weaponMount);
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
