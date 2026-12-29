using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.Video;

namespace F4PhantomMod
{
    /// <summary>
    /// Stylized low-poly 3D wireframe F-4E Phantom II geometry and pure-C# scanline-clipped software
    /// rasterizer matching Nuclear Option 0.35's native TacScreen startup boot video aesthetic
    /// (tail-to-nose wireframe assembly sweep -> 3/4 isometric orbit -> front view -> side profile).
    /// Uses zero Unity API calls inside RenderFrame so it executes safely on a background ThreadPool
    /// worker (~1.4 ms off-thread), uploading a compact 512x256 RGB24 buffer (~393 KB) at 30 FPS
    /// (~0.08 ms on Unity's main thread -> zero FPS drop during startup).
    /// </summary>
    internal static class F4BootWireframeRenderer
    {
        public const int Width = 512;
        public const int Height = 256;
        public const int PixelCount = Width * Height;
        public const int ByteCount = PixelCount * 3; // RGB24

        private struct Vec3
        {
            public float x, y, z;
            public Vec3(float x, float y, float z) { this.x = x; this.y = y; this.z = z; }
            public static Vec3 operator +(Vec3 a, Vec3 b) => new Vec3(a.x + b.x, a.y + b.y, a.z + b.z);
            public static Vec3 operator -(Vec3 a, Vec3 b) => new Vec3(a.x - b.x, a.y - b.y, a.z - b.z);
            public static Vec3 operator *(Vec3 a, float s) => new Vec3(a.x * s, a.y * s, a.z * s);
            public static float Dot(Vec3 a, Vec3 b) => a.x * b.x + a.y * b.y + a.z * b.z;
            public static Vec3 Cross(Vec3 a, Vec3 b) => new Vec3(
                a.y * b.z - a.z * b.y,
                a.z * b.x - a.x * b.z,
                a.x * b.y - a.y * b.x);
            public Vec3 Normalized()
            {
                float l = (float)Math.Sqrt(x * x + y * y + z * z);
                return l > 1e-6f ? new Vec3(x / l, y / l, z / l) : new Vec3(0f, 1f, 0f);
            }
            public static Vec3 Lerp(Vec3 a, Vec3 b, float t) => new Vec3(
                a.x + (b.x - a.x) * t,
                a.y + (b.y - a.y) * t,
                a.z + (b.z - a.z) * t);
        }

        private struct Quat
        {
            public float x, y, z, w;
            public Quat(float x, float y, float z, float w) { this.x = x; this.y = y; this.z = z; this.w = w; }
        }

        private struct Tri
        {
            public Vec3 a, b, c;
            public float zKey;
            public byte shade;
        }

        private struct Edge
        {
            public Vec3 a, b, n0, n1;
            public bool hasN1;
            public float zKey;
            public bool major;
            public bool always;
        }

        private static readonly object s_InitLock = new object();
        private static Tri[] s_Tris;
        private static Edge[] s_Edges;
        private static float[] s_ZClear;
        private static volatile bool s_Built;

        private static readonly Quat s_QTop   = BasisToQuat(new Vec3(0f, 0f, -1f), new Vec3(1f, 0f, 0f), new Vec3(0f, -1f, 0f));
        private static readonly Quat s_QFront = BasisToQuat(new Vec3(-1f, 0f, 0f), new Vec3(0f, 1f, 0f), new Vec3(0f, 0f, -1f));
        private static readonly Quat s_QSide  = BasisToQuat(new Vec3(0f, 0f, -1f), new Vec3(0f, 1f, 0f), new Vec3(1f, 0f, 0f));

        public static void EnsureMeshBuilt()
        {
            if (s_Built) return;
            lock (s_InitLock)
            {
                if (s_Built) return;

                var tris = new List<Tri>(512);
                var edgeList = new List<Edge>(700);
                var edgeMap = new Dictionary<string, int>(1024);

                long QKey(Vec3 v)
                {
                    long ix = (long)Math.Round(v.x * 200f) + 100000L;
                    long iy = (long)Math.Round(v.y * 200f) + 100000L;
                    long iz = (long)Math.Round(v.z * 200f) + 100000L;
                    return (ix << 40) ^ (iy << 20) ^ iz;
                }

                void AddTri(Vec3 a, Vec3 b, Vec3 c, byte shade)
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

                void AddEdge(Vec3 a, Vec3 b, Vec3 n, bool major, bool always)
                {
                    long ka = QKey(a);
                    long kb = QKey(b);
                    string key = (ka <= kb) ? (ka + "_" + kb) : (kb + "_" + ka);
                    if (edgeMap.TryGetValue(key, out int idx))
                    {
                        Edge existing = edgeList[idx];
                        if (!existing.hasN1)
                        {
                            existing.n1 = n;
                            existing.hasN1 = true;
                        }
                        if (always) existing.always = true;
                        if (major) existing.major = true;
                        edgeList[idx] = existing;
                    }
                    else
                    {
                        edgeMap[key] = edgeList.Count;
                        edgeList.Add(new Edge
                        {
                            a = a,
                            b = b,
                            n0 = n,
                            n1 = n,
                            hasN1 = false,
                            zKey = 0.5f * (a.z + b.z),
                            major = major,
                            always = always
                        });
                    }
                }

                Vec3 FaceNormal(Vec3 a, Vec3 b, Vec3 c) => Vec3.Cross(b - a, c - a).Normalized();
                Vec3 Mir(Vec3 v) => new Vec3(-v.x, v.y, v.z);

                void AddQuad(Vec3 a, Vec3 b, Vec3 c, Vec3 d, bool diag, byte shade, bool alwaysOutline)
                {
                    Vec3 n = FaceNormal(a, b, c);
                    AddTri(a, b, c, shade);
                    AddTri(a, c, d, shade);
                    AddEdge(a, b, n, true, alwaysOutline);
                    AddEdge(b, c, n, true, alwaysOutline);
                    AddEdge(c, d, n, true, alwaysOutline);
                    AddEdge(d, a, n, true, alwaysOutline);
                    if (diag) AddEdge(a, c, n, false, false);
                }

                void AddTriPanel(Vec3 a, Vec3 b, Vec3 c, byte shade, bool alwaysOutline)
                {
                    Vec3 n = FaceNormal(a, b, c);
                    AddTri(a, b, c, shade);
                    AddEdge(a, b, n, true, alwaysOutline);
                    AddEdge(b, c, n, true, alwaysOutline);
                    AddEdge(c, a, n, true, alwaysOutline);
                }

                void AddQuadSym(Vec3 a, Vec3 b, Vec3 c, Vec3 d, bool diag, byte shade, bool alwaysOutline)
                {
                    AddQuad(a, b, c, d, diag, shade, alwaysOutline);
                    AddQuad(Mir(b), Mir(a), Mir(d), Mir(c), diag, shade, alwaysOutline);
                }

                void AddTriSym(Vec3 a, Vec3 b, Vec3 c, byte shade, bool alwaysOutline)
                {
                    AddTriPanel(a, b, c, shade, alwaysOutline);
                    AddTriPanel(Mir(b), Mir(a), Mir(c), shade, alwaysOutline);
                }

                Vec3[] MakeHalfRing(float z, float rx, float yBot, float yTop, float yMidBot, float yMidTop, float xTop, float xBot)
                {
                    return new[]
                    {
                        new Vec3(0f,   yTop,    z),
                        new Vec3(xTop, yMidTop, z),
                        new Vec3(rx,   0.5f * (yMidTop + yMidBot), z),
                        new Vec3(xBot, yMidBot, z),
                        new Vec3(0f,   yBot,    z),
                    };
                }

                void LoftHalfRings(Vec3[][] rings, byte shade)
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

                void AddWingBay(Vec3 le0, Vec3 te0, Vec3 le1, Vec3 te1, float th0, float th1, bool diag)
                {
                    Vec3 m0 = (le0 + te0) * 0.5f;
                    Vec3 m1 = (le1 + te1) * 0.5f;
                    Vec3 tOff0 = new Vec3(0f, th0, 0f);
                    Vec3 tOff1 = new Vec3(0f, th1, 0f);
                    Vec3 up = new Vec3(0f, 1f, 0f);

                    AddQuadSym(le0, le1, m1 + tOff1, m0 + tOff0, diag, 102, false);
                    AddQuadSym(m0 + tOff0, m1 + tOff1, te1, te0, diag, 102, false);
                    AddQuadSym(le1, le0, m0 - tOff0, m1 - tOff1, diag, 90, false);
                    AddQuadSym(m1 - tOff1, m0 - tOff0, te0, te1, diag, 90, false);

                    AddEdge(le0, le1, up, true, true);
                    AddEdge(Mir(le0), Mir(le1), up, true, true);
                    AddEdge(te0, te1, up, true, true);
                    AddEdge(Mir(te0), Mir(te1), up, true, true);
                }

                // 1. Nose radome + forward/center fuselage + upswept beaver-tail aft cone
                Vec3 noseTip = new Vec3(0f, -0.04f, 10.06f);
                Vec3[] rNose1 = MakeHalfRing(8.85f, 0.30f, -0.26f, 0.32f, -0.18f, 0.22f, 0.16f, 0.18f);
                Vec3[] rNose2 = MakeHalfRing(7.55f, 0.48f, -0.34f, 0.62f, -0.22f, 0.48f, 0.26f, 0.28f);
                Vec3[] rNose3 = MakeHalfRing(6.30f, 0.60f, -0.36f, 0.88f, -0.22f, 0.72f, 0.36f, 0.36f);
                Vec3[] rCkpt1 = MakeHalfRing(4.90f, 0.68f, -0.28f, 0.96f, -0.18f, 0.82f, 0.42f, 0.42f);
                Vec3[] rCkpt2 = MakeHalfRing(3.55f, 0.74f, -0.20f, 1.04f, -0.12f, 0.92f, 0.46f, 0.46f);
                Vec3[] rMid1  = MakeHalfRing(1.60f, 0.82f, -0.18f, 1.72f, -0.10f, 1.48f, 0.42f, 0.52f);
                Vec3[] rMid2  = MakeHalfRing(-0.70f, 0.84f, -0.18f, 1.72f, -0.10f, 1.48f, 0.42f, 0.54f);
                Vec3[] rMid3  = MakeHalfRing(-3.00f, 0.82f, -0.18f, 1.72f, -0.10f, 1.46f, 0.40f, 0.54f);
                Vec3[] rAft0  = MakeHalfRing(-5.30f, 0.78f,  0.02f, 1.70f,  0.14f, 1.44f, 0.36f, 0.52f);
                Vec3[] rTail0 = MakeHalfRing(-5.30f, 0.52f,  0.54f, 1.70f,  0.64f, 1.48f, 0.32f, 0.34f);
                Vec3[] rTail1 = MakeHalfRing(-6.60f, 0.46f,  0.60f, 1.62f,  0.70f, 1.46f, 0.24f, 0.28f);
                Vec3[] rTail2 = MakeHalfRing(-7.95f, 0.30f,  0.88f, 1.50f,  0.96f, 1.38f, 0.16f, 0.18f);
                Vec3[] rTail3 = MakeHalfRing(-9.05f, 0.14f,  1.10f, 1.34f,  1.14f, 1.28f, 0.08f, 0.10f);

                for (int k = 0; k < rNose1.Length - 1; k++)
                {
                    AddTriSym(noseTip, rNose1[k + 1], rNose1[k], 96, false);
                }
                LoftHalfRings(new[] { rNose1, rNose2, rNose3, rCkpt1, rCkpt2, rMid1, rMid2, rMid3, rAft0 }, 98);
                LoftHalfRings(new[] { rTail0, rTail1, rTail2, rTail3 }, 96);
                AddQuadSym(rTail3[0], rTail3[3], rTail3[2], rTail3[1], false, 80, false);
                AddTriSym(rTail3[0], rTail3[4], rTail3[3], 80, false);

                // 2. Iconic F-4E M61A1 Vulcan Long-Nose Chin Gun Fairing
                Vec3 gTip = new Vec3(0f, -0.34f, 9.05f);
                Vec3[] g1 = new[] { new Vec3(0f, -0.54f, 8.35f), new Vec3(0.20f, -0.44f, 8.35f), new Vec3(0.24f, -0.26f, 8.35f) };
                Vec3[] g2 = new[] { new Vec3(0f, -0.57f, 7.25f), new Vec3(0.24f, -0.46f, 7.25f), new Vec3(0.30f, -0.26f, 7.25f) };
                Vec3[] g3 = new[] { new Vec3(0f, -0.48f, 6.05f), new Vec3(0.24f, -0.38f, 6.05f), new Vec3(0.32f, -0.22f, 6.05f) };
                AddTriSym(gTip, g1[1], g1[0], 92, false);
                AddTriSym(gTip, g1[2], g1[1], 92, false);
                AddQuadSym(g1[1], g1[0], g2[0], g2[1], false, 94, false);
                AddQuadSym(g1[2], g1[1], g2[1], g2[2], false, 94, false);
                AddQuadSym(g2[1], g2[0], g3[0], g3[1], false, 94, false);
                AddQuadSym(g2[2], g2[1], g3[1], g3[2], false, 94, false);
                Vec3 down = new Vec3(0f, -1f, 0f);
                AddEdge(gTip, g1[0], down, true, true);
                AddEdge(g1[0], g2[0], down, true, true);
                AddEdge(g2[0], g3[0], down, true, true);

                // 3. Tandem Two-Seat Bubble Canopy
                Vec3[] c0 = new[] { new Vec3(0f, 0.88f, 6.30f), new Vec3(0.32f, 0.80f, 6.18f), new Vec3(0.38f, 0.72f, 6.05f) };
                Vec3[] c1 = new[] { new Vec3(0f, 1.44f, 5.45f), new Vec3(0.34f, 1.24f, 5.42f), new Vec3(0.42f, 0.90f, 5.38f) };
                Vec3[] c2 = new[] { new Vec3(0f, 1.66f, 4.55f), new Vec3(0.36f, 1.44f, 4.55f), new Vec3(0.44f, 0.98f, 4.55f) };
                Vec3[] c3 = new[] { new Vec3(0f, 1.78f, 3.55f), new Vec3(0.38f, 1.54f, 3.55f), new Vec3(0.46f, 1.04f, 3.55f) };
                Vec3[] c4 = new[] { new Vec3(0f, 1.74f, 2.45f), new Vec3(0.40f, 1.50f, 2.45f), new Vec3(0.54f, 1.12f, 2.45f) };
                Vec3[] c5 = new[] { new Vec3(0f, 1.72f, 1.60f), new Vec3(0.44f, 1.48f, 1.60f), new Vec3(0.68f, 1.18f, 1.60f) };
                LoftHalfRings(new[] { c0, c1, c2, c3, c4, c5 }, 84);

                // 4. Twin Boxy Cheek Intakes, Splitter Plates & Side Engine Nacelles
                Vec3[][] nac = new[]
                {
                    new[] { new Vec3(0.66f, 1.12f,  3.72f), new Vec3(1.32f, 1.04f,  3.45f), new Vec3(1.26f, -0.02f,  3.25f), new Vec3(0.66f, -0.08f,  3.48f) },
                    new[] { new Vec3(0.68f, 1.24f,  1.80f), new Vec3(1.36f, 1.02f,  1.80f), new Vec3(1.28f, -0.14f,  1.80f), new Vec3(0.64f, -0.18f,  1.80f) },
                    new[] { new Vec3(0.66f, 1.26f, -0.60f), new Vec3(1.32f, 0.96f, -0.60f), new Vec3(1.24f, -0.18f, -0.60f), new Vec3(0.58f, -0.18f, -0.60f) },
                    new[] { new Vec3(0.62f, 1.18f, -3.00f), new Vec3(1.22f, 0.88f, -3.00f), new Vec3(1.12f, -0.16f, -3.00f), new Vec3(0.52f, -0.18f, -3.00f) },
                    new[] { new Vec3(0.50f, 0.96f, -5.30f), new Vec3(0.96f, 0.72f, -5.30f), new Vec3(0.90f, -0.10f, -5.30f), new Vec3(0.42f, -0.14f, -5.30f) }
                };
                AddQuadSym(nac[0][0], nac[0][3], nac[0][2], nac[0][1], false, 36, true);
                Vec3 spTop = new Vec3(0.66f, 1.14f, 4.10f);
                Vec3 spBot = new Vec3(0.66f, -0.04f, 3.85f);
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
                var nr0 = new Vec3[nSeg];
                var nr1 = new Vec3[nSeg];
                for (int s = 0; s < nSeg; s++)
                {
                    double ang = s * (Math.PI * 2.0 / nSeg) + (Math.PI / 8.0);
                    float ca = (float)Math.Cos(ang), sa = (float)Math.Sin(ang);
                    nr0[s] = new Vec3(nozCx + 0.40f * ca, nozCy + 0.40f * sa, -5.30f);
                    nr1[s] = new Vec3(nozCx + 0.34f * ca, nozCy + 0.34f * sa, -6.25f);
                }
                Vec3 nozCenter = new Vec3(nozCx, nozCy, -6.22f);
                for (int s = 0; s < nSeg; s++)
                {
                    int sn = (s + 1) % nSeg;
                    AddQuadSym(nr0[sn], nr0[s], nr1[s], nr1[sn], false, 84, false);
                    AddTriSym(nozCenter, nr1[s], nr1[sn], 32, false);
                }

                // 6. Cranked Delta Wings with Dogtooth Notch + Iconic +12 deg Upturned Outer Dihedral
                Vec3 wLE0 = new Vec3(1.22f, -0.02f,  2.55f), wTE0 = new Vec3(1.22f, -0.02f, -3.15f);
                Vec3 wLE1 = new Vec3(2.55f, -0.02f,  1.05f), wTE1 = new Vec3(2.55f, -0.02f, -3.35f);
                Vec3 wLE2 = new Vec3(3.95f,  0.00f, -0.38f), wTE2 = new Vec3(3.95f,  0.00f, -3.55f);
                Vec3 wLE2d= new Vec3(3.95f,  0.00f, -0.05f);
                Vec3 wLE3 = new Vec3(4.92f,  0.22f, -1.30f), wTE3 = new Vec3(4.92f,  0.22f, -3.76f);
                Vec3 wLE4 = new Vec3(5.89f,  0.44f, -2.55f), wTE4 = new Vec3(5.89f,  0.44f, -3.96f);

                AddWingBay(wLE0, wTE0, wLE1, wTE1, 0.13f, 0.10f, true);
                AddWingBay(wLE1, wTE1, wLE2, wTE2, 0.10f, 0.08f, true);
                AddTriSym(wLE2, wLE2d, (wLE2 + wTE2) * 0.5f + new Vec3(0f, 0.08f, 0f), 96, false);
                AddTriSym(wLE2d, wLE2, (wLE2 + wTE2) * 0.5f - new Vec3(0f, 0.08f, 0f), 88, false);
                AddEdge(wLE2, wLE2d, new Vec3(0f, 1f, 0f), true, true);
                AddEdge(Mir(wLE2), Mir(wLE2d), new Vec3(0f, 1f, 0f), true, true);
                AddWingBay(wLE2d, wTE2, wLE3, wTE3, 0.08f, 0.06f, true);
                AddWingBay(wLE3, wTE3, wLE4, wTE4, 0.06f, 0.035f, true);
                AddEdge(wLE4, wTE4, new Vec3(1f, 0f, 0f), true, true);
                AddEdge(Mir(wLE4), Mir(wTE4), new Vec3(-1f, 0f, 0f), true, true);

                // 7. Iconic -23 deg Drooped Anhedral Horizontal Stabilators
                Vec3 sLE0 = new Vec3(0.36f, 1.08f, -6.25f), sTE0 = new Vec3(0.36f, 1.04f, -8.35f);
                Vec3 sLE1 = new Vec3(1.48f, 0.62f, -7.25f), sTE1 = new Vec3(1.48f, 0.58f, -8.62f);
                Vec3 sLE2 = new Vec3(2.58f, 0.16f, -8.25f), sTE2 = new Vec3(2.58f, 0.14f, -8.88f);
                AddWingBay(sLE0, sTE0, sLE1, sTE1, 0.055f, 0.04f, true);
                AddWingBay(sLE1, sTE1, sLE2, sTE2, 0.04f, 0.025f, true);
                AddEdge(sLE2, sTE2, new Vec3(1f, 0f, 0f), true, true);
                AddEdge(Mir(sLE2), Mir(sTE2), new Vec3(-1f, 0f, 0f), true, true);

                // 8. Single Tall Swept Vertical Fin + Fin-Tip RWR/ECM Fairing Pod
                Vec3 fLE0 = new Vec3(0f, 1.65f, -3.95f), fMid0 = new Vec3(0f, 1.58f, -6.45f), fTE0 = new Vec3(0f, 1.40f, -8.85f);
                Vec3 fLE1 = new Vec3(0f, 2.52f, -5.95f), fMid1 = new Vec3(0f, 2.48f, -7.55f), fTE1 = new Vec3(0f, 2.42f, -8.90f);
                Vec3 fLE2 = new Vec3(0f, 3.38f, -7.65f), fMid2 = new Vec3(0f, 3.38f, -8.30f), fTE2 = new Vec3(0f, 3.38f, -8.94f);
                AddQuadSym(fLE1, fLE0, fMid0 + new Vec3(0.09f, 0f, 0f), fMid1 + new Vec3(0.06f, 0f, 0f), true, 100, false);
                AddQuadSym(fMid1 + new Vec3(0.06f, 0f, 0f), fMid0 + new Vec3(0.09f, 0f, 0f), fTE0, fTE1, true, 98, false);
                AddQuadSym(fLE2, fLE1, fMid1 + new Vec3(0.06f, 0f, 0f), fMid2 + new Vec3(0.03f, 0f, 0f), true, 100, false);
                AddQuadSym(fMid2 + new Vec3(0.03f, 0f, 0f), fMid1 + new Vec3(0.06f, 0f, 0f), fTE1, fTE2, true, 98, false);
                AddEdge(fLE0, fLE1, new Vec3(0f, 1f, 1f).Normalized(), true, true);
                AddEdge(fLE1, fLE2, new Vec3(0f, 1f, 1f).Normalized(), true, true);
                AddEdge(fLE2, fTE2, new Vec3(0f, 1f, 0f), true, true);
                AddEdge(fTE2, fTE1, new Vec3(0f, 0f, -1f), true, true);
                AddEdge(fTE1, fTE0, new Vec3(0f, 0f, -1f), true, true);

                Vec3 pF  = new Vec3(0f,    3.40f, -7.30f);
                Vec3 pB  = new Vec3(0f,    3.40f, -9.06f);
                Vec3 pM1 = new Vec3(0.08f, 3.45f, -7.85f);
                Vec3 pM2 = new Vec3(0.08f, 3.34f, -7.85f);
                Vec3 pR1 = new Vec3(0.07f, 3.45f, -8.80f);
                Vec3 pR2 = new Vec3(0.07f, 3.34f, -8.80f);
                AddTriSym(pF, pM1, pM2, 106, true);
                AddQuadSym(pM1, pR1, pR2, pM2, false, 106, true);
                AddTriSym(pB, pR2, pR1, 106, true);
                AddQuad(Mir(pM1), pM1, pR1, Mir(pR1), false, 108, true);

                s_Tris = tris.ToArray();
                s_Edges = edgeList.ToArray();
                s_ZClear = new float[PixelCount];
                for (int i = 0; i < PixelCount; i++) s_ZClear[i] = 1e9f;

                s_Built = true;
            }
        }

        private static float SmoothStep(float e0, float e1, float x)
        {
            float t = (x - e0) / (e1 - e0);
            if (t < 0f) t = 0f; else if (t > 1f) t = 1f;
            return t * t * (3f - 2f * t);
        }

        private static Quat BasisToQuat(Vec3 r, Vec3 u, Vec3 f)
        {
            float m00 = r.x, m01 = u.x, m02 = f.x;
            float m10 = r.y, m11 = u.y, m12 = f.y;
            float m20 = r.z, m21 = u.z, m22 = f.z;
            float tr = m00 + m11 + m22;
            float w, x, y, z;
            if (tr > 0f)
            {
                float s = (float)Math.Sqrt(tr + 1f) * 2f;
                w = 0.25f * s; x = (m21 - m12) / s; y = (m02 - m20) / s; z = (m10 - m01) / s;
            }
            else if (m00 > m11 && m00 > m22)
            {
                float s = (float)Math.Sqrt(1f + m00 - m11 - m22) * 2f;
                w = (m21 - m12) / s; x = 0.25f * s; y = (m01 + m10) / s; z = (m02 + m20) / s;
            }
            else if (m11 > m22)
            {
                float s = (float)Math.Sqrt(1f + m11 - m00 - m22) * 2f;
                w = (m02 - m20) / s; x = (m01 + m10) / s; y = 0.25f * s; z = (m12 + m21) / s;
            }
            else
            {
                float s = (float)Math.Sqrt(1f + m22 - m00 - m11) * 2f;
                w = (m10 - m01) / s; x = (m02 + m20) / s; y = (m12 + m21) / s; z = 0.25f * s;
            }
            float inv = 1f / (float)Math.Sqrt(x * x + y * y + z * z + w * w);
            return new Quat(x * inv, y * inv, z * inv, w * inv);
        }

        private static Quat Slerp(Quat a, Quat b, float t)
        {
            float dot = a.x * b.x + a.y * b.y + a.z * b.z + a.w * b.w;
            float bx = b.x, by = b.y, bz = b.z, bw = b.w;
            if (dot < 0f) { dot = -dot; bx = -bx; by = -by; bz = -bz; bw = -bw; }
            float s0, s1;
            if (dot > 0.9995f)
            {
                s0 = 1f - t;
                s1 = t;
            }
            else
            {
                double om = Math.Acos(Math.Min(1.0, Math.Max(-1.0, dot)));
                double so = Math.Sin(om);
                s0 = (float)(Math.Sin((1.0 - t) * om) / so);
                s1 = (float)(Math.Sin(t * om) / so);
            }
            float x = s0 * a.x + s1 * bx;
            float y = s0 * a.y + s1 * by;
            float z = s0 * a.z + s1 * bz;
            float w = s0 * a.w + s1 * bw;
            float inv = 1f / (float)Math.Sqrt(x * x + y * y + z * z + w * w);
            return new Quat(x * inv, y * inv, z * inv, w * inv);
        }

        private static void QuatToBasis(Quat q, out Vec3 r, out Vec3 u, out Vec3 f)
        {
            float x = q.x, y = q.y, z = q.z, w = q.w;
            r = new Vec3(1f - 2f * (y * y + z * z), 2f * (x * y + w * z), 2f * (x * z - w * y));
            u = new Vec3(2f * (x * y - w * z), 1f - 2f * (x * x + z * z), 2f * (y * z + w * x));
            f = new Vec3(2f * (x * z + w * y), 2f * (y * z - w * x), 1f - 2f * (x * x + y * y));
        }

        private static void GetCamera(
            float u,
            out Vec3 camRight, out Vec3 camUp, out Vec3 camFwd,
            out Vec3 pivot, out float orthoHalfH,
            out float sweepZFill, out float sweepZWire)
        {
            if (u < 0.44f)
            {
                float s = u / 0.44f;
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

            Quat q = (u < 0.78f)
                ? Slerp(s_QTop, s_QFront, t1)
                : Slerp(s_QFront, s_QSide, t2);
            QuatToBasis(q, out camRight, out camUp, out camFwd);

            Vec3 p0 = new Vec3(0f, 0.75f, 0.45f);
            Vec3 p1 = new Vec3(0f, 1.20f, 0.45f);
            Vec3 p2 = new Vec3(0f, 1.25f, 0.45f);
            if (u < 0.78f)
            {
                pivot = Vec3.Lerp(p0, p1, t1);
                orthoHalfH = 6.7f + (3.6f - 6.7f) * t1;
            }
            else
            {
                pivot = Vec3.Lerp(p1, p2, t2);
                orthoHalfH = 3.6f + (5.2f - 3.6f) * t2;
            }
        }

        /// <summary>
        /// Thread-safe pure-C# scanline-clipped rasterizer writing bottom-up RGB24 bytes (Width x Height x 3).
        /// Contains zero Unity API calls so it can safely run on a ThreadPool worker thread.
        /// </summary>
        public static void RenderFrame(byte[] rgb, float[] zbuf, float u)
        {
            EnsureMeshBuilt();

            const int W = Width;
            const int H = Height;

            Array.Clear(rgb, 0, ByteCount);
            Buffer.BlockCopy(s_ZClear, 0, zbuf, 0, PixelCount * 4);

            GetCamera(u, out Vec3 camR, out Vec3 camU, out Vec3 camF, out Vec3 pivot, out float halfH, out float sweepFill, out float sweepWire);

            float halfW = halfH * ((float)W / H);
            float sxScale = (W * 0.5f) / halfW;
            float syScale = (H * 0.5f) / halfH;
            float cx = W * 0.5f;
            float cy = H * 0.5f;

            // 1. Fast scanline-interpolated depth-buffered gray facets
            Tri[] tris = s_Tris;
            for (int ti = 0; ti < tris.Length; ti++)
            {
                Tri tri = tris[ti];
                if (tri.zKey > sweepFill) continue;

                Vec3 pa = tri.a - pivot;
                Vec3 pb = tri.b - pivot;
                Vec3 pc = tri.c - pivot;

                // Unity Texture2D y=0 is bottom, y=H-1 is top -> +camU maps to +py
                float x0 = cx + Vec3.Dot(pa, camR) * sxScale;
                float y0 = cy + Vec3.Dot(pa, camU) * syScale;
                float z0 = Vec3.Dot(pa, camF);

                float x1 = cx + Vec3.Dot(pb, camR) * sxScale;
                float y1 = cy + Vec3.Dot(pb, camU) * syScale;
                float z1 = Vec3.Dot(pb, camF);

                float x2 = cx + Vec3.Dot(pc, camR) * sxScale;
                float y2 = cy + Vec3.Dot(pc, camU) * syScale;
                float z2 = Vec3.Dot(pc, camF);

                // Sort vertices by ascending y
                if (y1 < y0) { float tx = x0, ty = y0, tz = z0; x0 = x1; y0 = y1; z0 = z1; x1 = tx; y1 = ty; z1 = tz; }
                if (y2 < y0) { float tx = x0, ty = y0, tz = z0; x0 = x2; y0 = y2; z0 = z2; x2 = tx; y2 = ty; z2 = tz; }
                if (y2 < y1) { float tx = x1, ty = y1, tz = z1; x1 = x2; y1 = y2; z1 = z2; x2 = tx; y2 = ty; z2 = tz; }

                float dy02 = y2 - y0;
                if (dy02 < 0.05f) continue;

                int minY = (int)Math.Ceiling(y0 - 0.5f);
                if (minY < 0) minY = 0;
                int maxY = (int)Math.Floor(y2 - 0.5f);
                if (maxY >= H) maxY = H - 1;
                if (minY > maxY) continue;

                float inv02 = 1f / dy02;
                float dy01 = y1 - y0;
                float dy12 = y2 - y1;
                float inv01 = dy01 > 1e-4f ? (1f / dy01) : 0f;
                float inv12 = dy12 > 1e-4f ? (1f / dy12) : 0f;
                byte sh = tri.shade;

                for (int py = minY; py <= maxY; py++)
                {
                    float fy = py + 0.5f;
                    float tA = (fy - y0) * inv02;
                    float xa = x0 + tA * (x2 - x0);
                    float za = z0 + tA * (z2 - z0);

                    float xb, zb;
                    if (fy < y1)
                    {
                        if (inv01 == 0f) continue;
                        float tB = (fy - y0) * inv01;
                        xb = x0 + tB * (x1 - x0);
                        zb = z0 + tB * (z1 - z0);
                    }
                    else
                    {
                        if (inv12 == 0f) continue;
                        float tB = (fy - y1) * inv12;
                        xb = x1 + tB * (x2 - x1);
                        zb = z1 + tB * (z2 - z1);
                    }

                    if (xa > xb)
                    {
                        float tx = xa, tz = za;
                        xa = xb; za = zb;
                        xb = tx; zb = tz;
                    }

                    int px0 = (int)Math.Ceiling(xa - 0.5f);
                    if (px0 < 0) px0 = 0;
                    int px1 = (int)Math.Floor(xb - 0.5f);
                    if (px1 >= W) px1 = W - 1;
                    if (px0 > px1) continue;

                    float span = xb - xa;
                    float dzdx = span > 1e-4f ? ((zb - za) / span) : 0f;
                    float z = za + ((px0 + 0.5f) - xa) * dzdx;
                    int row = py * W;

                    for (int px = px0; px <= px1; px++)
                    {
                        int idx = row + px;
                        if (z < zbuf[idx])
                        {
                            zbuf[idx] = z;
                            int o = idx * 3;
                            rgb[o] = sh;
                            rgb[o + 1] = sh;
                            rgb[o + 2] = sh;
                        }
                        z += dzdx;
                    }
                }
            }

            // 2. Scanline-clipped anti-aliased capsule wireframe edges (deduplicated, zero full-bbox scans)
            const float radius = Width / 390f;
            const float zBias = 0.24f;
            Edge[] edges = s_Edges;

            for (int ei = 0; ei < edges.Length; ei++)
            {
                Edge e = edges[ei];
                if (e.zKey > sweepWire) continue;
                if (!e.always)
                {
                    bool vis = (Vec3.Dot(e.n0, camF) <= 0.08f) || (e.hasN1 && Vec3.Dot(e.n1, camF) <= 0.08f);
                    if (!vis) continue;
                }

                Vec3 pa = e.a - pivot;
                Vec3 pb = e.b - pivot;

                float ax = cx + Vec3.Dot(pa, camR) * sxScale;
                float ay = cy + Vec3.Dot(pa, camU) * syScale;
                float az = Vec3.Dot(pa, camF);

                float bx = cx + Vec3.Dot(pb, camR) * sxScale;
                float by = cy + Vec3.Dot(pb, camU) * syScale;
                float bz = Vec3.Dot(pb, camF);

                if (by < ay)
                {
                    float tx = ax, ty = ay, tz = az;
                    ax = bx; ay = by; az = bz;
                    bx = tx; by = ty; bz = tz;
                }

                float dx = bx - ax;
                float dy = by - ay;
                float lenSq = dx * dx + dy * dy;
                if (lenSq < 0.01f) continue;

                float r = e.major ? radius : (radius * 0.85f);
                float rOuter = r + 0.85f;
                float rOuterSq = rOuter * rOuter;
                float rInner = r > 0.5f ? (r - 0.5f) : 0f;
                float rInnerSq = rInner * rInner;
                float pad = rOuter + 0.25f;

                int minY = (int)Math.Floor(ay - pad);
                if (minY < 0) minY = 0;
                int maxY = (int)Math.Ceiling(by + pad);
                if (maxY >= H) maxY = H - 1;
                if (minY > maxY) continue;

                float segMinX = (ax < bx ? ax : bx) - pad;
                float segMaxX = (ax > bx ? ax : bx) + pad;
                float invLenSq = 1f / lenSq;

                bool useSlope = dy > 0.5f;
                float slope = useSlope ? (dx / dy) : 0f;
                float xHalf = useSlope ? (pad * (float)Math.Sqrt(lenSq) / dy) : 0f;

                for (int py = minY; py <= maxY; py++)
                {
                    float fy = py + 0.5f;
                    float xL = segMinX;
                    float xR = segMaxX;
                    if (useSlope)
                    {
                        float xc = ax + (fy - ay) * slope;
                        float sl = xc - xHalf;
                        float sr = xc + xHalf;
                        if (sl > xL) xL = sl;
                        if (sr < xR) xR = sr;
                    }

                    int px0 = (int)Math.Floor(xL);
                    if (px0 < 0) px0 = 0;
                    int px1 = (int)Math.Ceiling(xR);
                    if (px1 >= W) px1 = W - 1;
                    if (px0 > px1) continue;

                    int row = py * W;
                    float fyAy = fy - ay;
                    for (int px = px0; px <= px1; px++)
                    {
                        float fx = px + 0.5f;
                        float t = ((fx - ax) * dx + fyAy * dy) * invLenSq;
                        if (t < 0f) t = 0f; else if (t > 1f) t = 1f;

                        float qx = ax + t * dx - fx;
                        float qy = ay + t * dy - fy;
                        float dSq = qx * qx + qy * qy;
                        if (dSq >= rOuterSq) continue;

                        float z = az + t * (bz - az) - zBias;
                        int idx = row + px;
                        if (z > zbuf[idx]) continue;

                        int o = idx * 3;
                        if (dSq <= rInnerSq)
                        {
                            rgb[o] = 255;
                            rgb[o + 1] = 255;
                            rgb[o + 2] = 255;
                        }
                        else
                        {
                            float cov = r + 0.5f - (float)Math.Sqrt(dSq);
                            if (cov > 0f)
                            {
                                if (cov > 1f) cov = 1f;
                                byte cur = rgb[o];
                                int nv = (int)(cur + (255 - cur) * cov);
                                byte v = nv >= 255 ? (byte)255 : (byte)nv;
                                if (v > cur)
                                {
                                    rgb[o] = v;
                                    rgb[o + 1] = v;
                                    rgb[o + 2] = v;
                                }
                            }
                        }
                    }
                }
            }
        }
    }

    /// <summary>
    /// Drives the custom F-4E Phantom II startup wireframe animation on BootHandler's bootVideoImage
    /// using double-buffered background ThreadPool rasterization so main-thread cost stays near zero,
    /// while keeping the donor KR-67 Ifrit VideoPlayer completely disabled.
    /// </summary>
    public sealed class F4BootVideoPlayer : MonoBehaviour
    {
        private const float TargetFrameInterval = 1f / 30f;

        private readonly object renderLock = new object();

        private RawImage targetImage;
        private GameObject videoHost;
        private Texture2D frameTex;

        private byte[] frontBuf;
        private byte[] backBuf;
        private float[] workerZBuf;

        private float duration = 5f;
        private float elapsed;
        private float lastDispatchTime = -1f;
        private float lastDispatchedU = -1f;
        private float lastCompletedU = -1f;

        private bool wasHostActive;
        private bool isPlaying;
        private bool isPaused;
        private bool finished;

        private volatile bool workerBusy;
        private volatile bool frameReady;
        private volatile bool disposed;

        public void Configure(VideoPlayer donorPlayer, RawImage bootImage, float videoDuration)
        {
            F4BootWireframeRenderer.EnsureMeshBuilt();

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
                EnsureTextureAndBuffers();
                targetImage.texture = frameTex;
                targetImage.uvRect = new Rect(0f, 0f, 1f, 1f);
            }

            elapsed = 0f;
            lastDispatchTime = -1f;
            lastDispatchedU = -1f;
            lastCompletedU = -1f;
            wasHostActive = false;
            isPlaying = false;
            isPaused = false;
            finished = false;
            disposed = false;
            frameReady = false;
            enabled = true;
        }

        public void SetPaused(bool paused)
        {
            isPaused = paused;
        }

        private void EnsureTextureAndBuffers()
        {
            if (frameTex == null)
            {
                frameTex = new Texture2D(F4BootWireframeRenderer.Width, F4BootWireframeRenderer.Height, TextureFormat.RGB24, false, false)
                {
                    name = "F4E_BootWireframeTex",
                    filterMode = FilterMode.Bilinear,
                    wrapMode = TextureWrapMode.Clamp
                };
            }

            if (frontBuf == null || frontBuf.Length != F4BootWireframeRenderer.ByteCount)
            {
                frontBuf = new byte[F4BootWireframeRenderer.ByteCount];
                frameTex.LoadRawTextureData(frontBuf);
                frameTex.Apply(false, false);
            }

            if (backBuf == null || backBuf.Length != F4BootWireframeRenderer.ByteCount)
            {
                backBuf = new byte[F4BootWireframeRenderer.ByteCount];
            }

            if (workerZBuf == null || workerZBuf.Length != F4BootWireframeRenderer.PixelCount)
            {
                workerZBuf = new float[F4BootWireframeRenderer.PixelCount];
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
                disposed = false;
                frameReady = false;
                elapsed = 0f;
                lastDispatchTime = 0f;
                lastDispatchedU = 0f;
                lastCompletedU = 0f;

                EnsureTextureAndBuffers();
                targetImage.texture = frameTex;

                // Render frame 0 immediately (~1.4 ms) so there is zero blank delay on first boot frame
                F4BootWireframeRenderer.RenderFrame(frontBuf, workerZBuf, 0f);
                frameTex.LoadRawTextureData(frontBuf);
                frameTex.Apply(false, false);
                return;
            }

            // Detect BootHandler.ShowBootSequenceInner finishing and hiding bootVideoPlayer.gameObject
            if (!hostActive && wasHostActive)
            {
                wasHostActive = false;
                isPlaying = false;
                finished = true;
                ReleaseWorkingBuffers();
                enabled = false;
                return;
            }

            if (!isPlaying || finished) return;

            // 1. Upload any completed frame from the background worker (~0.08 ms main-thread cost)
            if (frameReady)
            {
                float completedU;
                lock (renderLock)
                {
                    byte[] tmp = frontBuf;
                    frontBuf = backBuf;
                    backBuf = tmp;
                    completedU = lastCompletedU;
                    frameReady = false;
                }

                if (frameTex != null && frontBuf != null)
                {
                    frameTex.LoadRawTextureData(frontBuf);
                    frameTex.Apply(false, false);
                }

                if (completedU >= 1f)
                {
                    finished = true;
                    return;
                }
            }

            if (isPaused) return;

            elapsed += Time.deltaTime;
            float u = Mathf.Clamp01(elapsed / duration);

            // 2. Dispatch next frame onto a background ThreadPool core at 30 FPS (0 ms rasterization on main thread)
            bool wantFinal = (u >= 1f && lastDispatchedU < 1f);
            bool due = (elapsed - lastDispatchTime) >= TargetFrameInterval && (u - lastDispatchedU) >= 0.001f;
            if (!workerBusy && !frameReady && (wantFinal || due) && backBuf != null && workerZBuf != null)
            {
                float targetU = u;
                byte[] targetRgb = backBuf;
                float[] targetZ = workerZBuf;

                workerBusy = true;
                lastDispatchTime = elapsed;
                lastDispatchedU = targetU;

                ThreadPool.QueueUserWorkItem(_ =>
                {
                    try
                    {
                        if (!disposed)
                        {
                            F4BootWireframeRenderer.RenderFrame(targetRgb, targetZ, targetU);
                            lock (renderLock)
                            {
                                if (!disposed)
                                {
                                    lastCompletedU = targetU;
                                    frameReady = true;
                                }
                            }
                        }
                    }
                    catch
                    {
                        // Never allow background worker exceptions to terminate host thread pool
                    }
                    finally
                    {
                        workerBusy = false;
                    }
                });
            }
        }

        private void ReleaseWorkingBuffers()
        {
            disposed = true;
            lock (renderLock)
            {
                frameReady = false;
                frontBuf = null;
                backBuf = null;
                workerZBuf = null;
            }
        }

        private void OnDestroy()
        {
            ReleaseWorkingBuffers();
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
