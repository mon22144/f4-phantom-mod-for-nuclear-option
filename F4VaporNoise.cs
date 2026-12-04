using System;
using UnityEngine;

namespace F4PhantomMod
{
    internal sealed class F4VaporNoise : IDisposable
    {
        private struct Lattice
        {
            private long ix;
            private long iy;
            private bool valid;
            private double a;
            private double b;
            private double c;
            private double d;

            internal double Sample(double x, double y)
            {
                long nx = (long)Math.Floor(x);
                long ny = (long)Math.Floor(y);
                if (!valid || nx != ix || ny != iy)
                {
                    ix = nx;
                    iy = ny;
                    valid = true;
                    a = Hash(ix, iy);
                    b = Hash(ix + 1, iy);
                    c = Hash(ix, iy + 1);
                    d = Hash(ix + 1, iy + 1);
                }
                double fx = Fade(x - ix);
                double fy = Fade(y - iy);
                return (a + (b - a) * fx) * (1.0 - fy) + (c + (d - c) * fx) * fy;
            }
        }

        private const int Width = 256;
        private const int RowsPerChord = 192;
        private const int Height = 195;

        private readonly bool outer;
        private readonly float speed;
        private readonly Color32[][] rows = new Color32[Height][];
        private readonly long[] keys = new long[Height];

        private long origin;
        private double upstream;

        internal long GeneratedRows;
        internal float MinimumDensity = 1f;
        internal float MaximumDensity;
        internal readonly Texture2D Texture;

        internal double Travel => -upstream / RowsPerChord;
        internal long Origin => origin;

        internal Vector2 Offset => new Vector2(
            0f,
            (float)((upstream - Math.Floor(upstream / Height) * Height + 0.5) / Height));

        internal F4VaporNoise(bool outer)
        {
            this.outer = outer;
            speed = outer ? 3f : 2.55f;
            Texture = new Texture2D(Width, Height, TextureFormat.RGBA32, false)
            {
                name = "F4 continuous " + (outer ? "outer" : "main") + " vapor noise",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            Texture.wrapModeV = TextureWrapMode.Repeat;
            for (int i = 0; i < Height; i++)
            {
                keys[i] = long.MinValue;
            }
        }

        private static double Fade(double t)
        {
            return t * t * t * (t * (t * 6.0 - 15.0) + 10.0);
        }

        private static double Hash(long x, long y)
        {
            ulong h = (ulong)((x * -7046029288634856825L) ^ (y * -4417276706812531889L));
            h = (h ^ (h >> 30)) * 0xBF58476D1CE4E5B9UL;
            h = (h ^ (h >> 27)) * 0x94D049BB133111EBUL;
            return (double)((h ^ (h >> 31)) >> 40) / 16777215.0;
        }

        private float CachedDensity(double s, double q, ref Lattice a, ref Lattice b, ref Lattice c, ref Lattice d)
        {
            double seed = outer ? 137.31 : 41.79;
            double v = 0.28 * a.Sample(s * 9.7 + q * 0.31 + seed, q * 2.9 + s * 0.37)
                     + 0.30 * b.Sample(s * 23.3 - q * 0.61 + seed * 1.7, q * 5.3 + s * 0.83 + 19.0)
                     + 0.26 * c.Sample(s * 57.9 + q * 1.13 + seed * 0.7, q * 8.1 - s * 1.17 + 47.0)
                     + 0.16 * d.Sample(s * 113.1 - q * 1.91 + seed * 2.3, q * 10.7 + s * 1.73 + 83.0);
            return 0.45f + 0.55f * Mathf.Clamp01((float)((v - 0.27) / 0.46));
        }

        private Color32[] Row(long key)
        {
            int idx = (int)((key % Height + Height) % Height);
            if (keys[idx] == key)
            {
                return rows[idx];
            }
            Color32[] row = rows[idx] ?? (rows[idx] = new Color32[Width]);
            Lattice a = default, b = default, c = default, d = default;
            for (int i = 0; i < Width; i++)
            {
                float density = CachedDensity((double)i / 255.0, (double)key / RowsPerChord, ref a, ref b, ref c, ref d);
                MinimumDensity = Mathf.Min(MinimumDensity, density);
                MaximumDensity = Mathf.Max(MaximumDensity, density);
                row[i] = new Color(1f, 1f, 1f, density);
            }
            keys[idx] = key;
            GeneratedRows++;
            return row;
        }

        internal void Update(float time)
        {
            upstream = (double)(-time) * speed * RowsPerChord;
            origin = (long)Math.Floor(upstream) - 1;
            bool dirty = false;
            for (int i = 0; i < Height; i++)
            {
                long key = origin + i;
                int idx = (int)((key % Height + Height) % Height);
                if (keys[idx] != key)
                {
                    Texture.SetPixels32(0, idx, Width, 1, Row(key));
                    dirty = true;
                }
            }
            if (dirty)
            {
                Texture.Apply(false, false);
            }
        }

        internal Vector2 UV(float s, float u)
        {
            float v = u * RowsPerChord / Height;
            return new Vector2((Mathf.Clamp01(s) * 255f + 0.5f) / Width, v);
        }

        public void Dispose()
        {
            if (Texture != null)
            {
                UnityEngine.Object.Destroy(Texture);
            }
        }
    }
}
