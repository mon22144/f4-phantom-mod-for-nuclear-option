using System;
using UnityEngine;

namespace F4PhantomMod
{
    internal sealed class F4VaporFlow
    {
        internal const int Rows = 13;
        internal const int Cols = 23;

        internal readonly float[] Density = new float[Rows * Cols];
        private readonly float[] next = new float[Rows * Cols];
        private readonly float[] spanVelocity = new float[Rows * Cols];
        private readonly float[] chordVelocity = new float[Rows * Cols];

        private readonly bool outer;
        private readonly float seed;

        private bool initialized;
        private bool releasing;
        private float lastIntensity;
        private float lastAlpha;
        private float load;

        internal float Time;
        internal float SpeedScale = 1f;
        internal float ReleaseFront;
        internal float Transient;

        internal F4VaporFlow(bool outer, float seed)
        {
            this.outer = outer;
            this.seed = seed;
        }

        internal void Clear()
        {
            Array.Clear(Density, 0, Density.Length);
            initialized = false;
            releasing = false;
            ReleaseFront = 0f;
            Transient = 0f;
            lastIntensity = 0f;
        }

        internal static float Smooth(float a, float b, float x)
        {
            return Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(a, b, x));
        }

        private float Source(float s, float u)
        {
            float warp = 0.13f * Mathf.Sin(s * 8f + Time * 1.7f + seed) + 0.07f * Mathf.Sin(u * 11f - Time * 2.3f + seed * 0.7f);
            float n1 = Mathf.PerlinNoise(s * 4.5f + seed + warp, u * 3.7f - Time * 0.73f);
            float n2 = Mathf.PerlinNoise(s * 13.7f + seed * 0.7f - Time * 0.31f, u * 6.2f - Time * 1.41f + warp);
            float center = 0.34f + 0.1f * load + 0.1f * Mathf.Sin(s * 9f + Time * 0.93f + seed) + 0.06f * Mathf.Sin(s * 18f - Time * 1.37f);
            float width = (outer ? 0.11f : 0.12f) + (outer ? 0.07f : 0.09f) * load + 0.045f * Mathf.Sin(s * 11f - Time * 0.61f + seed);
            float band = Mathf.Exp(-Mathf.Pow((u - center) / width, 2f));
            float mask = Smooth(0.31f, 0.64f, n1 * 0.78f + n2 * 0.22f);
            return Mathf.Clamp01((0.12f + 0.2f * n2) * Mathf.Exp(-u * 9f) + (0.18f + 0.85f * band) * mask * (0.7f + 0.4f * n2));
        }

        private static float Read(float[] values, float s, float u)
        {
            if (s < 0f || s > 1f || u < 0f || u > 1f)
            {
                return 0f;
            }
            float fs = s * (Rows - 1);
            float fu = u * (Cols - 1);
            int i0 = Mathf.Min(Rows - 2, (int)fs);
            int j0 = Mathf.Min(Cols - 2, (int)fu);
            int idx = i0 * Cols + j0;
            float ts = fs - i0;
            float tu = fu - j0;
            return Mathf.Lerp(
                Mathf.Lerp(values[idx], values[idx + Cols], ts),
                Mathf.Lerp(values[idx + 1], values[idx + Cols + 1], ts),
                tu);
        }

        internal float Sample(float s, float u) => Read(Density, s, u);
        internal Vector2 Velocity(float s, float u) => new Vector2(Read(spanVelocity, s, u), Read(chordVelocity, s, u));

        internal float Edges(float s, float u)
        {
            float wave = 0.5f + 0.5f * Mathf.Sin(u * 8f + Time * 2.1f + seed);
            float inset = 0.015f + Smooth(0.03f, 0.7f, u) * (0.025f + 0.035f * wave);
            float spanMask = outer
                ? (Smooth(inset, inset + 0.045f, s) * (1f - Smooth(0.93f, 1f, s)))
                : (Smooth(0f, 0.045f, s) * (1f - Smooth(1f - inset - 0.045f, 1f - inset, s)));
            float rel = releasing ? Smooth(ReleaseFront - 0.08f, ReleaseFront + 0.08f, u) : 1f;
            return spanMask * Smooth(0f, 0.045f, u) * (1f - Smooth(0.78f, 1f, u)) * rel;
        }

        internal void Step(float delta, float time, float alpha, float speed, float crossflow, float intensity)
        {
            Time = time;
            SpeedScale = Mathf.Lerp(0.76f, 1.3f, Mathf.InverseLerp(80f, 320f, speed));
            load = Smooth(5f, 25f, alpha);
            float rate = initialized ? Mathf.Clamp01(Mathf.Abs(alpha - lastAlpha) / Mathf.Max(0.001f, delta * 80f)) : 0f;
            Transient = Mathf.Lerp(Transient, rate, 1f - Mathf.Exp(-delta / 0.13f));
            lastAlpha = alpha;

            if (intensity < lastIntensity - delta * 0.35f)
            {
                releasing = true;
            }
            else if (intensity > lastIntensity + delta * 0.35f)
            {
                releasing = false;
                ReleaseFront = 0f;
            }
            if (releasing)
            {
                ReleaseFront = Mathf.Min(1.15f, ReleaseFront + delta * 1.85f);
            }
            lastIntensity = intensity;

            if (!initialized)
            {
                for (int i = 0; i < Rows; i++)
                {
                    for (int j = 0; j < Cols; j++)
                    {
                        Density[i * Cols + j] = Source((float)i / (Rows - 1), (float)j / (Cols - 1));
                    }
                }
                initialized = true;
            }

            float dt = Mathf.Min(delta, 0.12f);
            int steps = Mathf.Max(1, Mathf.CeilToInt(dt / 0.04f));
            float subDt = dt / steps;

            for (int k = 0; k < steps; k++)
            {
                for (int l = 0; l < Rows; l++)
                {
                    for (int m = 0; m < Cols; m++)
                    {
                        int idx = l * Cols + m;
                        float s = (float)l / (Rows - 1);
                        float u = (float)m / (Cols - 1);
                        float uMask = Smooth(0.03f, 0.35f, u);
                        float osc = Mathf.Sin(u * 9f - Time * (outer ? 3.1f : 2.3f) + seed + s * 4f);
                        float vs = (outer ? (0.15f * (1f - 0.45f * s)) : (-0.11f * (0.45f + 0.55f * s))) * (1f + Transient * 0.25f) + 0.055f * osc * uMask + crossflow * 0.12f;
                        float vu = (outer ? 0.88f : 0.69f) * SpeedScale * (0.88f + 0.22f * u + 0.13f * Mathf.Cos(s * 12f + Time * 1.9f + seed));
                        spanVelocity[idx] = vs;
                        chordVelocity[idx] = vu;

                        float ps = s - vs * subDt;
                        float pu = u - vu * subDt;
                        float adv = (pu < 0f && !releasing) ? Source(Mathf.Clamp01(ps), 0f) : Read(Density, ps, pu);
                        float src = Source(s, u) * (releasing ? Smooth(ReleaseFront - 0.08f, ReleaseFront + 0.08f, u) : 1f);
                        float decay = 1.35f + (1f - src) * 3.8f;
                        float damped = adv * Mathf.Exp(-decay * subDt);
                        next[idx] = Mathf.Clamp01(damped + (1f - damped) * src * subDt * 7.5f);
                    }
                }
                Array.Copy(next, Density, next.Length);
            }
        }
    }
}
