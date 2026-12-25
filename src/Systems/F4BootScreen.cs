using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.Video;

namespace F4PhantomMod
{
    /// <summary>
    /// Stylized low-poly 3D wireframe F-4E Phantom II geometry and depth-buffered software rasterizer
    /// matching Nuclear Option 0.35's native TacScreen startup boot video aesthetic
    /// (tail-to-nose wireframe assembly sweep -> 3/4 isometric orbit -> front view -> side profile).
    /// Rendered on CPU directly into a 768x384 Texture2D so it has zero disk I/O, zero video codec
    /// dependencies, and zero URP/shader compatibility quirks across D3D11/Vulkan/Proton.
    /// </summary>
    internal static class F4BootWireframeRenderer
    {
        public const int Width = 768;
        public const int Height = 384;

        private struct Tri
        {
            public Vector3 a, b, c;
            public float zKey;
            public byte shade;
        }

        private struct Edge
        {
            public Vector3 a, b, n;
            public float zKey;
            public bool major;
            public bool always;
        }

        private static Tri[] s_Tris;
        private static Edge[] s_Edges;
        private static bool s_Built;

        private static void EnsureMeshBuilt()
        {
            if (s_Built) return;
            s_Built = true;

            var tris = new List<Tri>(512);
            var edges = new List<Edge>(1200);

            void AddTri(Vector3 a, Vector3 b, Vector3 c, byte shade)
            {
                tris.Add(new Tri
                {
                    a = a,
                    b = b,
                    c = c,
                    zKey = (a.z + b.z + c.z) * (1f / 3f),
                    shade = shade
                });
            }

            void AddEdge(Vector3 a, Vector3 b, Vector3 n, bool major, bool always)
            {
                edges.Add(new Edge
                {
                    a = a,
                    b = b,
                    n = n,
                    zKey = 0.5f * (a.z + b.z),
                    major = major,
                    always = always
                });
            }

            Vector3 FaceNormal(Vector3 a, Vector3 b, Vector3 c)
            {
                Vector3 n = Vector3.Cross(b - a, c - a);
                float mag = n.magnitude;
                return mag > 1e-6f ? (n / mag) : Vector3.up;
            }

            void AddQuad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, bool diag, byte shade, bool alwaysOutline)
            {
                Vector3 n = FaceNormal(a, b, c);
                AddTri(a, b, c, shade);
                AddTri(a, c, d, shade);
                AddEdge(a, b, n, true, alwaysOutline);
                AddEdge(b, c, n, true, alwaysOutline);
                AddEdge(c, d, n, true, alwaysOutline);
                AddEdge(d, a, n, true, alwaysOutline);
                if (diag) AddEdge(a, c, n, false, false);
            }

            void AddTriPanel(Vector3 a, Vector3 b, Vector3 c, byte shade, bool alwaysOutline)
            {
                Vector3 n = FaceNormal(a, b, c);
                AddTri(a, b, c, shade);
                AddEdge(a, b, n, true, alwaysOutline);
                AddEdge(b, c, n, true, alwaysOutline);
                AddEdge(c, a, n, true, alwaysOutline);
            }

            Vector3 Mir(Vector3 v) => new Vector3(-v.x, v.y, v.z);

            void AddQuadSym(Vector3 a, Vector3 b, Vector3 c, Vector3 d, bool diag, byte shade, bool alwaysOutline)
            {
                AddQuad(a, b, c, d, diag, shade, alwaysOutline);
                AddQuad(Mir(b), Mir(a), Mir(d), Mir(c), diag, shade, alwaysOutline);
            }

            void AddTriSym(Vector3 a, Vector3 b, Vector3 c, byte shade, bool alwaysOutline)
            {
                AddTriPanel(a, b, c, shade, alwaysOutline);
                AddTriPanel(Mir(b), Mir(a), Mir(c), shade, alwaysOutline);
            }

            Vector3[] MakeHalfRing(float z, float rx, float yBot, float yTop, float yMidBot, float yMidTop, float xTop, float xBot)
            {
                return new[]
                {
                    new Vector3(0f,   yTop,    z),
                    new Vector3(xTop, yMidTop, z),
                    new Vector3(rx,   0.5f * (yMidTop + yMidBot), z),
                    new Vector3(xBot, yMidBot, z),
                    new Vector3(0f,   yBot,    z),
                };
            }

            void LoftHalfRings(Vector3[][] rings, byte shade)
            {
                for (int r = 0; r < rings.Length - 1; r++)
                {
                    var r0 = rings[r];
                    var r1 = rings[r + 1];
                    for (int k = 0; k < r0.Length - 1; k++)
                    {
                        AddQuadSym(r0[k], r0[k + 1], r1[k + 1], r1[k], false, shade, false);
                    }
                }
            }

            void AddWingBay(Vector3 le0, Vector3 te0, Vector3 le1, Vector3 te1, float th0, float th1, bool diag)
            {
                Vector3 m0 = 0.5f * (le0 + te0);
                Vector3 m1 = 0.5f * (le1 + te1);
                Vector3 tOff0 = new Vector3(0f, th0, 0f);
                Vector3 tOff1 = new Vector3(0f, th1, 0f);

                // Top panels (outward normal +Y)
                AddQuadSym(le0, le1, m1 + tOff1, m0 + tOff0, diag, 102, false);
                AddQuadSym(m0 + tOff0, m1 + tOff1, te1, te0, diag, 102, false);

                // Bottom panels (outward normal -Y)
                AddQuadSym(le1, le0, m0 - tOff0, m1 - tOff1, diag, 90, false);
                AddQuadSym(m1 - tOff1, m0 - tOff0, te0, te1, diag, 90, false);

                // Always-visible leading/trailing silhouette edges
                AddEdge(le0, le1, Vector3.up, true, true);
                AddEdge(Mir(le0), Mir(le1), Vector3.up, true, true);
                AddEdge(te0, te1, Vector3.up, true, true);
                AddEdge(Mir(te0), Mir(te1), Vector3.up, true, true);
            }

            // 1. Nose radome + forward/center fuselage + upswept beaver-tail aft cone
            Vector3 noseTip = new Vector3(0f, -0.04f, 10.06f);
            Vector3[] rNose1 = MakeHalfRing(8.85f, 0.30f, -0.26f, 0.32f, -0.18f, 0.22f, 0.16f, 0.18f);
            Vector3[] rNose2 = MakeHalfRing(7.55f, 0.48f, -0.34f, 0.62f, -0.22f, 0.48f, 0.26f, 0.28f);
            Vector3[] rNose3 = MakeHalfRing(6.30f, 0.60f, -0.36f, 0.88f, -0.22f, 0.72f, 0.36f, 0.36f);
            Vector3[] rCkpt1 = MakeHalfRing(4.90f, 0.68f, -0.28f, 0.96f, -0.18f, 0.82f, 0.42f, 0.42f);
            Vector3[] rCkpt2 = MakeHalfRing(3.55f, 0.74f, -0.20f, 1.04f, -0.12f, 0.92f, 0.46f, 0.46f);
            Vector3[] rMid1  = MakeHalfRing(1.60f, 0.82f, -0.18f, 1.72f, -0.10f, 1.48f, 0.42f, 0.52f);
            Vector3[] rMid2  = MakeHalfRing(-0.70f, 0.84f, -0.18f, 1.72f, -0.10f, 1.48f, 0.42f, 0.54f);
            Vector3[] rMid3  = MakeHalfRing(-3.00f, 0.82f, -0.18f, 1.72f, -0.10f, 1.46f, 0.40f, 0.54f);
            Vector3[] rAft0  = MakeHalfRing(-5.30f, 0.78f,  0.02f, 1.70f,  0.14f, 1.44f, 0.36f, 0.52f);
            Vector3[] rTail0 = MakeHalfRing(-5.30f, 0.52f,  0.54f, 1.70f,  0.64f, 1.48f, 0.32f, 0.34f);
            Vector3[] rTail1 = MakeHalfRing(-6.60f, 0.46f,  0.60f, 1.62f,  0.70f, 1.46f, 0.24f, 0.28f);
            Vector3[] rTail2 = MakeHalfRing(-7.95f, 0.30f,  0.88f, 1.50f,  0.96f, 1.38f, 0.16f, 0.18f);
            Vector3[] rTail3 = MakeHalfRing(-9.05f, 0.14f,  1.10f, 1.34f,  1.14f, 1.28f, 0.08f, 0.10f);

            // Nose cone radial panels (outward normal pointing forward/out so front & 3/4 ribs converge cleanly at tip)
            for (int k = 0; k < rNose1.Length - 1; k++)
            {
                AddTriSym(noseTip, rNose1[k + 1], rNose1[k], 96, false);
            }
            LoftHalfRings(new[] { rNose1, rNose2, rNose3, rCkpt1, rCkpt2, rMid1, rMid2, rMid3, rAft0 }, 98);
            LoftHalfRings(new[] { rTail0, rTail1, rTail2, rTail3 }, 96);
            AddQuadSym(rTail3[0], rTail3[3], rTail3[2], rTail3[1], false, 80, false);
            AddTriSym(rTail3[0], rTail3[4], rTail3[3], 80, false);

            // 2. Iconic F-4E M61A1 Vulcan Long-Nose Chin Gun Fairing
            Vector3 gTip = new Vector3(0f, -0.34f, 9.05f);
            Vector3[] g1 = new[] { new Vector3(0f, -0.54f, 8.35f), new Vector3(0.20f, -0.44f, 8.35f), new Vector3(0.24f, -0.26f, 8.35f) };
            Vector3[] g2 = new[] { new Vector3(0f, -0.57f, 7.25f), new Vector3(0.24f, -0.46f, 7.25f), new Vector3(0.30f, -0.26f, 7.25f) };
            Vector3[] g3 = new[] { new Vector3(0f, -0.48f, 6.05f), new Vector3(0.24f, -0.38f, 6.05f), new Vector3(0.32f, -0.22f, 6.05f) };
            AddTriSym(gTip, g1[1], g1[0], 92, false);
            AddTriSym(gTip, g1[2], g1[1], 92, false);
            AddQuadSym(g1[1], g1[0], g2[0], g2[1], false, 94, false);
            AddQuadSym(g1[2], g1[1], g2[1], g2[2], false, 94, false);
            AddQuadSym(g2[1], g2[0], g3[0], g3[1], false, 94, false);
            AddQuadSym(g2[2], g2[1], g3[1], g3[2], false, 94, false);
            AddEdge(gTip, g1[0], Vector3.down, true, true);
            AddEdge(g1[0], g2[0], Vector3.down, true, true);
            AddEdge(g2[0], g3[0], Vector3.down, true, true);

            // 3. Tandem Two-Seat Bubble Canopy
            Vector3[] c0 = new[] { new Vector3(0f, 0.88f, 6.30f), new Vector3(0.32f, 0.80f, 6.18f), new Vector3(0.38f, 0.72f, 6.05f) };
            Vector3[] c1 = new[] { new Vector3(0f, 1.44f, 5.45f), new Vector3(0.34f, 1.24f, 5.42f), new Vector3(0.42f, 0.90f, 5.38f) };
            Vector3[] c2 = new[] { new Vector3(0f, 1.66f, 4.55f), new Vector3(0.36f, 1.44f, 4.55f), new Vector3(0.44f, 0.98f, 4.55f) };
            Vector3[] c3 = new[] { new Vector3(0f, 1.78f, 3.55f), new Vector3(0.38f, 1.54f, 3.55f), new Vector3(0.46f, 1.04f, 3.55f) };
            Vector3[] c4 = new[] { new Vector3(0f, 1.74f, 2.45f), new Vector3(0.40f, 1.50f, 2.45f), new Vector3(0.54f, 1.12f, 2.45f) };
            Vector3[] c5 = new[] { new Vector3(0f, 1.72f, 1.60f), new Vector3(0.44f, 1.48f, 1.60f), new Vector3(0.68f, 1.18f, 1.60f) };
            LoftHalfRings(new[] { c0, c1, c2, c3, c4, c5 }, 84);

            // 4. Twin Boxy Cheek Intakes, Splitter Plates & Side Engine Nacelles
            Vector3[][] nac = new[]
            {
                new[] { new Vector3(0.66f, 1.12f,  3.72f), new Vector3(1.32f, 1.04f,  3.45f), new Vector3(1.26f, -0.02f,  3.25f), new Vector3(0.66f, -0.08f,  3.48f) },
                new[] { new Vector3(0.68f, 1.24f,  1.80f), new Vector3(1.36f, 1.02f,  1.80f), new Vector3(1.28f, -0.14f,  1.80f), new Vector3(0.64f, -0.18f,  1.80f) },
                new[] { new Vector3(0.66f, 1.26f, -0.60f), new Vector3(1.32f, 0.96f, -0.60f), new Vector3(1.24f, -0.18f, -0.60f), new Vector3(0.58f, -0.18f, -0.60f) },
                new[] { new Vector3(0.62f, 1.18f, -3.00f), new Vector3(1.22f, 0.88f, -3.00f), new Vector3(1.12f, -0.16f, -3.00f), new Vector3(0.52f, -0.18f, -3.00f) },
                new[] { new Vector3(0.50f, 0.96f, -5.30f), new Vector3(0.96f, 0.72f, -5.30f), new Vector3(0.90f, -0.10f, -5.30f), new Vector3(0.42f, -0.14f, -5.30f) }
            };
            AddQuadSym(nac[0][0], nac[0][3], nac[0][2], nac[0][1], false, 36, true);
            Vector3 spTop = new Vector3(0.66f, 1.14f, 4.10f);
            Vector3 spBot = new Vector3(0.66f, -0.04f, 3.85f);
            AddQuadSym(spTop, spBot, nac[0][3], nac[0][0], false, 88, true);
            for (int i = 0; i < nac.Length - 1; i++)
            {
                AddQuadSym(nac[i][0], nac[i][1], nac[i + 1][1], nac[i + 1][0], false, 98, false);
                AddQuadSym(nac[i][1], nac[i][2], nac[i + 1][2], nac[i + 1][1], false, 96, false);
                AddQuadSym(nac[i][2], nac[i][3], nac[i + 1][3], nac[i + 1][2], false, 92, false);
            }

            // 5. Twin J79-GE-17A Exhaust Nozzles
            const float nozCx = 0.48f, nozCy = 0.28f;
            const int nSeg = 8;
            var nr0 = new Vector3[nSeg];
            var nr1 = new Vector3[nSeg];
            for (int s = 0; s < nSeg; s++)
            {
                float ang = s * (Mathf.PI * 2f / nSeg) + (Mathf.PI / 8f);
                float ca = Mathf.Cos(ang), sa = Mathf.Sin(ang);
                nr0[s] = new Vector3(nozCx + 0.40f * ca, nozCy + 0.40f * sa, -5.30f);
                nr1[s] = new Vector3(nozCx + 0.34f * ca, nozCy + 0.34f * sa, -6.25f);
            }
            for (int s = 0; s < nSeg; s++)
            {
                int sn = (s + 1) % nSeg;
                AddQuadSym(nr0[sn], nr0[s], nr1[s], nr1[sn], false, 84, false);
            }
            Vector3 nozCenter = new Vector3(nozCx, nozCy, -6.22f);
            for (int s = 0; s < nSeg; s++)
            {
                int sn = (s + 1) % nSeg;
                AddTriSym(nozCenter, nr1[s], nr1[sn], 32, false);
            }

            // 6. Cranked Delta Wings with Dogtooth Notch + Iconic +12 deg Upturned Outer Dihedral
            Vector3 wLE0 = new Vector3(1.22f, -0.02f,  2.55f), wTE0 = new Vector3(1.22f, -0.02f, -3.15f);
            Vector3 wLE1 = new Vector3(2.55f, -0.02f,  1.05f), wTE1 = new Vector3(2.55f, -0.02f, -3.35f);
            Vector3 wLE2 = new Vector3(3.95f,  0.00f, -0.38f), wTE2 = new Vector3(3.95f,  0.00f, -3.55f);
            Vector3 wLE2d= new Vector3(3.95f,  0.00f, -0.05f);
            Vector3 wLE3 = new Vector3(4.92f,  0.22f, -1.30f), wTE3 = new Vector3(4.92f,  0.22f, -3.76f);
            Vector3 wLE4 = new Vector3(5.89f,  0.44f, -2.55f), wTE4 = new Vector3(5.89f,  0.44f, -3.96f);

            AddWingBay(wLE0, wTE0, wLE1, wTE1, 0.13f, 0.10f, true);
            AddWingBay(wLE1, wTE1, wLE2, wTE2, 0.10f, 0.08f, true);
            AddTriSym(wLE2, wLE2d, 0.5f * (wLE2 + wTE2) + new Vector3(0f, 0.08f, 0f), 96, false);
            AddTriSym(wLE2d, wLE2, 0.5f * (wLE2 + wTE2) - new Vector3(0f, 0.08f, 0f), 88, false);
            AddEdge(wLE2, wLE2d, Vector3.up, true, true);
            AddEdge(Mir(wLE2), Mir(wLE2d), Vector3.up, true, true);
            AddWingBay(wLE2d, wTE2, wLE3, wTE3, 0.08f, 0.06f, true);
            AddWingBay(wLE3, wTE3, wLE4, wTE4, 0.06f, 0.035f, true);
            AddEdge(wLE4, wTE4, Vector3.right, true, true);
            AddEdge(Mir(wLE4), Mir(wTE4), Vector3.left, true, true);

            // 7. Iconic -23 deg Drooped Anhedral Horizontal Stabilators
            Vector3 sLE0 = new Vector3(0.36f, 1.08f, -6.25f), sTE0 = new Vector3(0.36f, 1.04f, -8.35f);
            Vector3 sLE1 = new Vector3(1.48f, 0.62f, -7.25f), sTE1 = new Vector3(1.48f, 0.58f, -8.62f);
            Vector3 sLE2 = new Vector3(2.58f, 0.16f, -8.25f), sTE2 = new Vector3(2.58f, 0.14f, -8.88f);
            AddWingBay(sLE0, sTE0, sLE1, sTE1, 0.055f, 0.04f, true);
            AddWingBay(sLE1, sTE1, sLE2, sTE2, 0.04f, 0.025f, true);
            AddEdge(sLE2, sTE2, Vector3.right, true, true);
            AddEdge(Mir(sLE2), Mir(sTE2), Vector3.left, true, true);

            // 8. Single Tall Swept Vertical Fin + Fin-Tip RWR/ECM Fairing Pod
            Vector3 fLE0 = new Vector3(0f, 1.65f, -3.95f), fMid0 = new Vector3(0f, 1.58f, -6.45f), fTE0 = new Vector3(0f, 1.40f, -8.85f);
            Vector3 fLE1 = new Vector3(0f, 2.52f, -5.95f), fMid1 = new Vector3(0f, 2.48f, -7.55f), fTE1 = new Vector3(0f, 2.42f, -8.90f);
            Vector3 fLE2 = new Vector3(0f, 3.38f, -7.65f), fMid2 = new Vector3(0f, 3.38f, -8.30f), fTE2 = new Vector3(0f, 3.38f, -8.94f);
            AddQuadSym(fLE1, fLE0, fMid0 + new Vector3(0.09f, 0f, 0f), fMid1 + new Vector3(0.06f, 0f, 0f), true, 100, false);
            AddQuadSym(fMid1 + new Vector3(0.06f, 0f, 0f), fMid0 + new Vector3(0.09f, 0f, 0f), fTE0, fTE1, true, 98, false);
            AddQuadSym(fLE2, fLE1, fMid1 + new Vector3(0.06f, 0f, 0f), fMid2 + new Vector3(0.03f, 0f, 0f), true, 100, false);
            AddQuadSym(fMid2 + new Vector3(0.03f, 0f, 0f), fMid1 + new Vector3(0.06f, 0f, 0f), fTE1, fTE2, true, 98, false);
            AddEdge(fLE0, fLE1, new Vector3(0f, 1f, 1f), true, true);
            AddEdge(fLE1, fLE2, new Vector3(0f, 1f, 1f), true, true);
            AddEdge(fLE2, fTE2, Vector3.up, true, true);
            AddEdge(fTE2, fTE1, Vector3.back, true, true);
            AddEdge(fTE1, fTE0, Vector3.back, true, true);

            // Fin-tip horizontal ECM bullet pod cap (clean flat-topped bridge so front view has no notch)
            Vector3 pF  = new Vector3(0f,    3.40f, -7.30f);
            Vector3 pB  = new Vector3(0f,    3.40f, -9.06f);
            Vector3 pM1 = new Vector3(0.08f, 3.45f, -7.85f);
            Vector3 pM2 = new Vector3(0.08f, 3.34f, -7.85f);
            Vector3 pR1 = new Vector3(0.07f, 3.45f, -8.80f);
            Vector3 pR2 = new Vector3(0.07f, 3.34f, -8.80f);
            AddTriSym(pF, pM1, pM2, 106, true);
            AddQuadSym(pM1, pR1, pR2, pM2, false, 106, true);
            AddTriSym(pB, pR2, pR1, 106, true);
            // Flat top bridge across left & right shoulders of ECM pod
            AddQuad(Mir(pM1), pM1, pR1, Mir(pR1), false, 108, true);

            s_Tris = tris.ToArray();
            s_Edges = edges.ToArray();
        }

        private static float SmoothStep(float e0, float e1, float x)
        {
            float t = Mathf.Clamp01((x - e0) / (e1 - e0));
            return t * t * (3f - 2f * t);
        }

        private static Quaternion BasisToQuat(Vector3 r, Vector3 u, Vector3 f)
        {
            // Columns r, u, f satisfy Cross(r, u) == f (proper det = +1 rotation matrix)
            float m00 = r.x, m01 = u.x, m02 = f.x;
            float m10 = r.y, m11 = u.y, m12 = f.y;
            float m20 = r.z, m21 = u.z, m22 = f.z;
            float tr = m00 + m11 + m22;
            float w, x, y, z;
            if (tr > 0f)
            {
                float s = Mathf.Sqrt(tr + 1f) * 2f;
                w = 0.25f * s; x = (m21 - m12) / s; y = (m02 - m20) / s; z = (m10 - m01) / s;
            }
            else if (m00 > m11 && m00 > m22)
            {
                float s = Mathf.Sqrt(1f + m00 - m11 - m22) * 2f;
                w = (m21 - m12) / s; x = 0.25f * s; y = (m01 + m10) / s; z = (m02 + m20) / s;
            }
            else if (m11 > m22)
            {
                float s = Mathf.Sqrt(1f + m11 - m00 - m22) * 2f;
                w = (m02 - m20) / s; x = (m01 + m10) / s; y = 0.25f * s; z = (m12 + m21) / s;
            }
            else
            {
                float s = Mathf.Sqrt(1f + m22 - m00 - m11) * 2f;
                w = (m10 - m01) / s; x = (m02 + m20) / s; y = (m12 + m21) / s; z = 0.25f * s;
            }
            return new Quaternion(x, y, z, w).normalized;
        }

        private static void QuatToBasis(Quaternion q, out Vector3 r, out Vector3 u, out Vector3 f)
        {
            float x = q.x, y = q.y, z = q.z, w = q.w;
            r = new Vector3(1f - 2f * (y * y + z * z), 2f * (x * y + w * z), 2f * (x * z - w * y));
            u = new Vector3(2f * (x * y - w * z), 1f - 2f * (x * x + z * z), 2f * (y * z + w * x));
            f = new Vector3(2f * (x * z + w * y), 2f * (y * z - w * x), 1f - 2f * (x * x + y * y));
        }

        private static readonly Quaternion s_QTop   = BasisToQuat(new Vector3(0f, 0f, -1f), new Vector3(1f, 0f, 0f), new Vector3(0f, -1f, 0f));
        private static readonly Quaternion s_QFront = BasisToQuat(new Vector3(-1f, 0f, 0f), new Vector3(0f, 1f, 0f), new Vector3(0f, 0f, -1f));
        private static readonly Quaternion s_QSide  = BasisToQuat(new Vector3(0f, 0f, -1f), new Vector3(0f, 1f, 0f), new Vector3(1f, 0f, 0f));

        private static void GetCamera(
            float u,
            out Vector3 camRight, out Vector3 camUp, out Vector3 camFwd,
            out Vector3 pivot, out float orthoHalfH,
            out float sweepZFill, out float sweepZWire)
        {
            if (u < 0.44f)
            {
                float s = u / 0.44f;
                // Tail assembly starts visible immediately at frame 0 (matching vanilla boot videos)
                sweepZFill = -7.6f + s * 18.2f;
                sweepZWire = sweepZFill + 1.95f;
            }
            else
            {
                sweepZFill = 99f;
                sweepZWire = 99f;
            }

            float t1 = SmoothStep(0.44f, 0.74f, u);
            float t2 = SmoothStep(0.82f, 1.00f, u);

            Quaternion q = (u < 0.78f)
                ? Quaternion.Slerp(s_QTop, s_QFront, t1)
                : Quaternion.Slerp(s_QFront, s_QSide, t2);
            QuatToBasis(q, out camRight, out camUp, out camFwd);

            Vector3 p0 = new Vector3(0f, 0.75f, 0.45f);
            Vector3 p1 = new Vector3(0f, 1.20f, 0.45f);
            Vector3 p2 = new Vector3(0f, 1.25f, 0.45f);
            if (u < 0.78f)
            {
                pivot = Vector3.Lerp(p0, p1, t1);
                orthoHalfH = Mathf.Lerp(6.7f, 3.6f, t1);
            }
            else
            {
                pivot = Vector3.Lerp(p1, p2, t2);
                orthoHalfH = Mathf.Lerp(3.6f, 5.2f, t2);
            }
        }

        /// <summary>
        /// Rasterizes animation progress u in [0, 1] into a bottom-up Unity Color32 buffer (Width x Height).
        /// Background is pure opaque black; faces are medium gray; wireframe edges are crisp anti-aliased white.
        /// BootHandler tints bootVideoImage.color to ThemeManager.Active.ColorTheme.AllClear automatically.
        /// </summary>
        public static void RenderFrame(Color32[] pixels, float[] zbuf, float u)
        {
            EnsureMeshBuilt();

            const int W = Width;
            const int H = Height;
            int total = W * H;

            var black = new Color32(0, 0, 0, 255);
            for (int i = 0; i < total; i++)
            {
                pixels[i] = black;
                zbuf[i] = 1e9f;
            }

            GetCamera(u, out Vector3 camR, out Vector3 camU, out Vector3 camF, out Vector3 pivot, out float halfH, out float sweepFill, out float sweepWire);

            float halfW = halfH * ((float)W / H);
            float sxScale = (W * 0.5f) / halfW;
            float syScale = (H * 0.5f) / halfH;
            float cx = W * 0.5f;
            float cy = H * 0.5f;

            // 1. Depth-buffered flat gray facets
            Tri[] tris = s_Tris;
            for (int ti = 0; ti < tris.Length; ti++)
            {
                Tri tri = tris[ti];
                if (tri.zKey > sweepFill) continue;

                Vector3 pa = tri.a - pivot;
                Vector3 pb = tri.b - pivot;
                Vector3 pc = tri.c - pivot;

                // Note: Unity Texture2D y=0 is bottom, y=H-1 is top -> +camU maps to +py
                float ax = cx + Vector3.Dot(pa, camR) * sxScale;
                float ay = cy + Vector3.Dot(pa, camU) * syScale;
                float az = Vector3.Dot(pa, camF);

                float bx = cx + Vector3.Dot(pb, camR) * sxScale;
                float by = cy + Vector3.Dot(pb, camU) * syScale;
                float bz = Vector3.Dot(pb, camF);

                float cxp = cx + Vector3.Dot(pc, camR) * sxScale;
                float cyp = cy + Vector3.Dot(pc, camU) * syScale;
                float cz = Vector3.Dot(pc, camF);

                float area = (bx - ax) * (cyp - ay) - (by - ay) * (cxp - ax);
                if (Mathf.Abs(area) < 0.05f) continue;
                float invA = 1f / area;

                int minX = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(ax, Mathf.Min(bx, cxp))));
                int maxX = Mathf.Min(W - 1, Mathf.CeilToInt(Mathf.Max(ax, Mathf.Max(bx, cxp))));
                int minY = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(ay, Mathf.Min(by, cyp))));
                int maxY = Mathf.Min(H - 1, Mathf.CeilToInt(Mathf.Max(ay, Mathf.Max(by, cyp))));

                byte sh = tri.shade;
                var faceCol = new Color32(sh, sh, sh, 255);

                for (int py = minY; py <= maxY; py++)
                {
                    float fy = py + 0.5f;
                    int row = py * W;
                    for (int px = minX; px <= maxX; px++)
                    {
                        float fx = px + 0.5f;
                        float w0 = ((bx - fx) * (cyp - fy) - (by - fy) * (cxp - fx)) * invA;
                        if (w0 < -0.001f) continue;
                        float w1 = ((cxp - fx) * (ay - fy) - (cyp - fy) * (ax - fx)) * invA;
                        if (w1 < -0.001f) continue;
                        float w2 = 1f - w0 - w1;
                        if (w2 < -0.001f) continue;

                        float z = w0 * az + w1 * bz + w2 * cz;
                        int idx = row + px;
                        if (z < zbuf[idx])
                        {
                            zbuf[idx] = z;
                            pixels[idx] = faceCol;
                        }
                    }
                }
            }

            // 2. Anti-aliased bright white wireframe edges (depth-tested with subtle camera bias)
            float radius = W / 390f;
            const float zBias = 0.24f;
            Edge[] edges = s_Edges;
            for (int ei = 0; ei < edges.Length; ei++)
            {
                Edge e = edges[ei];
                if (e.zKey > sweepWire) continue;
                if (!e.always && Vector3.Dot(e.n, camF) > 0.08f) continue;

                Vector3 pa = e.a - pivot;
                Vector3 pb = e.b - pivot;

                float ax = cx + Vector3.Dot(pa, camR) * sxScale;
                float ay = cy + Vector3.Dot(pa, camU) * syScale;
                float az = Vector3.Dot(pa, camF);

                float bx = cx + Vector3.Dot(pb, camR) * sxScale;
                float by = cy + Vector3.Dot(pb, camU) * syScale;
                float bz = Vector3.Dot(pb, camF);

                float dx = bx - ax;
                float dy = by - ay;
                float lenSq = dx * dx + dy * dy;
                if (lenSq < 0.01f) continue;

                float r = e.major ? radius : radius * 0.85f;
                float pad = r + 1.2f;

                int minX = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(ax, bx) - pad));
                int maxX = Mathf.Min(W - 1, Mathf.CeilToInt(Mathf.Max(ax, bx) + pad));
                int minY = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(ay, by) - pad));
                int maxY = Mathf.Min(H - 1, Mathf.CeilToInt(Mathf.Max(ay, by) + pad));

                float invLenSq = 1f / lenSq;
                for (int py = minY; py <= maxY; py++)
                {
                    float fy = py + 0.5f;
                    int row = py * W;
                    for (int px = minX; px <= maxX; px++)
                    {
                        float fx = px + 0.5f;
                        float t = ((fx - ax) * dx + (fy - ay) * dy) * invLenSq;
                        if (t < 0f) t = 0f; else if (t > 1f) t = 1f;

                        float qx = ax + t * dx - fx;
                        float qy = ay + t * dy - fy;
                        float dist = Mathf.Sqrt(qx * qx + qy * qy);
                        if (dist >= r + 1.0f) continue;

                        float z = az + t * (bz - az) - zBias;
                        int idx = row + px;
                        if (z > zbuf[idx]) continue;

                        float cov = Mathf.Clamp01(r + 0.5f - dist);
                        byte cur = pixels[idx].r;
                        byte v = (byte)Mathf.Min(255, (int)(cur + (255 - cur) * cov));
                        if (v > cur)
                        {
                            pixels[idx] = new Color32(v, v, v, 255);
                        }
                    }
                }
            }
        }
    }

    /// <summary>
    /// Drives the custom F-4E Phantom II startup wireframe animation on BootHandler's bootVideoImage
    /// while keeping the donor KR-67 Ifrit VideoPlayer completely disabled.
    /// </summary>
    public sealed class F4BootVideoPlayer : MonoBehaviour
    {
        private RawImage targetImage;
        private GameObject videoHost;
        private Texture2D frameTex;
        private Color32[] pixels;
        private float[] zbuf;

        private float duration = 5f;
        private float elapsed;
        private float lastRenderedU = -1f;
        private bool wasHostActive;
        private bool isPlaying;
        private bool isPaused;
        private bool finished;

        public void Configure(VideoPlayer donorPlayer, RawImage bootImage, float videoDuration)
        {
            duration = Mathf.Max(0.5f, videoDuration);
            targetImage = bootImage;
            videoHost = donorPlayer != null ? donorPlayer.gameObject : (bootImage != null ? bootImage.gameObject : null);

            // Disable donor Ifrit VideoPlayer without nulling targetTexture (BootHandler.OnDestroy calls targetTexture.Release()).
            if (donorPlayer != null)
            {
                donorPlayer.playOnAwake = false;
                donorPlayer.Stop();
                donorPlayer.enabled = false;
            }

            if (targetImage != null)
            {
                EnsureTexture();
                targetImage.texture = frameTex;
                targetImage.uvRect = new Rect(0f, 0f, 1f, 1f);
            }

            elapsed = 0f;
            lastRenderedU = -1f;
            wasHostActive = false;
            isPlaying = false;
            isPaused = false;
            finished = false;
            enabled = true;
        }

        public void SetPaused(bool paused)
        {
            isPaused = paused;
        }

        private void EnsureTexture()
        {
            if (frameTex == null)
            {
                frameTex = new Texture2D(F4BootWireframeRenderer.Width, F4BootWireframeRenderer.Height, TextureFormat.RGBA32, false, false)
                {
                    name = "F4E_BootWireframeTex",
                    filterMode = FilterMode.Bilinear,
                    wrapMode = TextureWrapMode.Clamp
                };
            }

            int total = F4BootWireframeRenderer.Width * F4BootWireframeRenderer.Height;
            if (pixels == null || pixels.Length != total)
            {
                pixels = new Color32[total];
                var black = new Color32(0, 0, 0, 255);
                for (int i = 0; i < total; i++) pixels[i] = black;
                frameTex.SetPixels32(pixels);
                frameTex.Apply(false, false);
            }

            if (zbuf == null || zbuf.Length != total)
            {
                zbuf = new float[total];
            }
        }

        private void LateUpdate()
        {
            if (targetImage == null || videoHost == null) return;

            bool hostActive = videoHost.activeInHierarchy;

            // Detect BootHandler.ShowBootSequenceInner enabling bootVideoPlayer.gameObject
            if (hostActive && !wasHostActive)
            {
                wasHostActive = true;
                isPlaying = true;
                finished = false;
                elapsed = 0f;
                lastRenderedU = -1f;
                EnsureTexture();
                targetImage.texture = frameTex;
                RenderAndUpload(0f);
                return;
            }

            // Detect BootHandler.ShowBootSequenceInner finishing and hiding bootVideoPlayer.gameObject
            if (!hostActive && wasHostActive)
            {
                wasHostActive = false;
                isPlaying = false;
                finished = true;
                // Release working buffers after boot completes so zero memory/CPU is held during flight
                pixels = null;
                zbuf = null;
                enabled = false;
                return;
            }

            if (!isPlaying || finished || isPaused) return;

            elapsed += Time.deltaTime;
            float u = Mathf.Clamp01(elapsed / duration);

            // Smooth ~50-60 FPS update cadence (skips redundant rasterization on 240+ FPS frames)
            if (u >= 1f || Mathf.Abs(u - lastRenderedU) >= 0.0035f)
            {
                RenderAndUpload(u);
                if (u >= 1f)
                {
                    finished = true;
                }
            }
        }

        private void RenderAndUpload(float u)
        {
            if (frameTex == null || pixels == null || zbuf == null) return;
            F4BootWireframeRenderer.RenderFrame(pixels, zbuf, u);
            frameTex.SetPixels32(pixels);
            frameTex.Apply(false, false);
            lastRenderedU = u;
        }

        private void OnDestroy()
        {
            pixels = null;
            zbuf = null;
            if (frameTex != null)
            {
                Destroy(frameTex);
                frameTex = null;
            }
        }
    }

    /// <summary>
    /// Patches Nuclear Option 0.35's BootHandler strictly for F-4E Phantom II aircraft so the
    /// cockpit startup screen renders the F-4E Phantom II 3D wireframe animation and F-4E avionics
    /// self-test lines instead of the donor KR-67 Ifrit boot video.
    /// </summary>
    internal static class F4BootHandlerPatches
    {
        private static readonly FieldInfo FiAircraft = AccessTools.Field(typeof(BootHandler), "aircraft");
        private static readonly FieldInfo FiBootSequence = AccessTools.Field(typeof(BootHandler), "bootSequence");
        private static readonly FieldInfo FiProcessedBootSequence = AccessTools.Field(typeof(BootHandler), "processedBootSequence");
        private static readonly FieldInfo FiProcessedBootTitle = AccessTools.Field(typeof(BootHandler), "processedBootTitle");
        private static readonly FieldInfo FiBootVideoPlayer = AccessTools.Field(typeof(BootHandler), "bootVideoPlayer");
        private static readonly FieldInfo FiBootVideoImage = AccessTools.Field(typeof(BootHandler), "bootVideoImage");
        private static readonly FieldInfo FiIsVideoFinished = AccessTools.Field(typeof(BootHandler), "isVideoFinished");

        internal static bool IsF4BootHandler(BootHandler handler)
        {
            if (handler == null) return false;
            Aircraft ac = FiAircraft != null ? FiAircraft.GetValue(handler) as Aircraft : null;
            return ac != null && F4Loader.IsF4Aircraft(ac);
        }

        [HarmonyPatch(typeof(BootHandler), "ProcessBootTitle")]
        internal static class Patch_BootHandler_ProcessBootTitle
        {
            [HarmonyPostfix]
            private static void Postfix(BootHandler __instance)
            {
                try
                {
                    if (!IsF4BootHandler(__instance)) return;
                    if (FiProcessedBootTitle == null) return;

                    BootSequence seq = FiBootSequence != null ? FiBootSequence.GetValue(__instance) as BootSequence : null;
                    if (seq != null && !string.IsNullOrEmpty(seq.bootTitleText))
                    {
                        string title = seq.bootTitleText.Replace("{platform_name}", "F_4E_PHANTOM_II");
                        FiProcessedBootTitle.SetValue(__instance, title);
                    }
                }
                catch (Exception ex)
                {
                    Plugin.Log.LogWarning("[F4 Boot] ProcessBootTitle postfix error: " + ex.Message);
                }
            }
        }

        [HarmonyPatch(typeof(BootHandler), "ProcessBootSequence")]
        internal static class Patch_BootHandler_ProcessBootSequence
        {
            [HarmonyPostfix]
            private static void Postfix(BootHandler __instance)
            {
                try
                {
                    if (!IsF4BootHandler(__instance)) return;

                    // 1. Tailor system self-test labels to authentic F-4E Phantom II avionics (exact 23-char alignment preserved)
                    if (FiProcessedBootSequence != null &&
                        FiProcessedBootSequence.GetValue(__instance) is List<BootSequence.BootSequenceElement> seqList)
                    {
                        for (int i = 0; i < seqList.Count; i++)
                        {
                            var elem = seqList[i];
                            if (elem == null || string.IsNullOrEmpty(elem.text)) continue;

                            elem.text = elem.text
                                .Replace("  ENGINE               ", "  J79-GE-17A ENGINES   ")
                                .Replace("  WPN SYSTEM           ", "  WPN / AERO-7A RACKS  ")
                                .Replace("  RADAR                ", "  AN/APQ-120 RADAR     ")
                                .Replace("  JAMMING SUITE        ", "  AN/ALQ-131 ECM POD   ")
                                .Replace("  LSR DESIGNATOR       ", "  AN/AVQ-23 PAVE SPIKE ");
                        }
                    }

                    // 2. Replace donor KR-67 Ifrit boot VideoPlayer with our custom F-4E 3D wireframe player
                    VideoPlayer vp = FiBootVideoPlayer != null ? FiBootVideoPlayer.GetValue(__instance) as VideoPlayer : null;
                    RawImage img = FiBootVideoImage != null ? FiBootVideoImage.GetValue(__instance) as RawImage : null;
                    if (vp != null && img != null)
                    {
                        float duration = Mathf.Min(__instance.bootVideoTime, __instance.bootSequenceTime);
                        if (duration <= 0.1f) duration = 5f;

                        var f4Player = __instance.GetComponent<F4BootVideoPlayer>();
                        if (f4Player == null) f4Player = __instance.gameObject.AddComponent<F4BootVideoPlayer>();
                        f4Player.Configure(vp, img, duration);

                        // Prevent BootHandler_OnResume / BootHandler_OnSetTimeFactor from restarting the disabled donor VideoPlayer
                        if (FiIsVideoFinished != null)
                        {
                            FiIsVideoFinished.SetValue(__instance, true);
                        }
                    }
                }
                catch (Exception ex)
                {
                    Plugin.Log.LogWarning("[F4 Boot] ProcessBootSequence postfix error: " + ex.Message);
                }
            }
        }

        [HarmonyPatch(typeof(BootHandler), "BootHandler_OnPause")]
        internal static class Patch_BootHandler_OnPause
        {
            [HarmonyPostfix]
            private static void Postfix(BootHandler __instance)
            {
                if (__instance == null) return;
                var f4Player = __instance.GetComponent<F4BootVideoPlayer>();
                if (f4Player != null) f4Player.SetPaused(true);
            }
        }

        [HarmonyPatch(typeof(BootHandler), "BootHandler_OnResume")]
        internal static class Patch_BootHandler_OnResume
        {
            [HarmonyPostfix]
            private static void Postfix(BootHandler __instance)
            {
                if (__instance == null) return;
                var f4Player = __instance.GetComponent<F4BootVideoPlayer>();
                if (f4Player != null) f4Player.SetPaused(false);
            }
        }
    }
}
