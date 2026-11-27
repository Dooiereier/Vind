namespace Weather
{
    using System;

    /// <summary>Smooth deterministic value noise in double precision, range about -1..1.</summary>
    internal static class Noise
    {
        /// <summary>3D value noise with smooth (quintic) interpolation.</summary>
        public static double Value3(double x, double y, double z, int seed)
        {
            double fx = Math.Floor(x), fy = Math.Floor(y), fz = Math.Floor(z);
            long ix = (long)fx, iy = (long)fy, iz = (long)fz;
            double tx = Fade(x - fx), ty = Fade(y - fy), tz = Fade(z - fz);

            double c000 = Hash(ix, iy, iz, seed), c100 = Hash(ix + 1, iy, iz, seed);
            double c010 = Hash(ix, iy + 1, iz, seed), c110 = Hash(ix + 1, iy + 1, iz, seed);
            double c001 = Hash(ix, iy, iz + 1, seed), c101 = Hash(ix + 1, iy, iz + 1, seed);
            double c011 = Hash(ix, iy + 1, iz + 1, seed), c111 = Hash(ix + 1, iy + 1, iz + 1, seed);

            double x00 = Lerp(c000, c100, tx), x10 = Lerp(c010, c110, tx);
            double x01 = Lerp(c001, c101, tx), x11 = Lerp(c011, c111, tx);
            return Lerp(Lerp(x00, x10, ty), Lerp(x01, x11, ty), tz);
        }

        /// <summary>Sum of octaves of <see cref="Value3"/>, normalised to about -1..1.</summary>
        public static double Fractal3(double x, double y, double z, int seed, int octaves)
        {
            double sum = 0, amp = 1, norm = 0;
            for (int i = 0; i < octaves; i++)
            {
                sum += amp * Value3(x, y, z, seed + i * 1013);
                norm += amp;
                amp *= 0.5;
                x *= 2.03; y *= 2.03; z *= 2.03;
            }

            return sum / norm;
        }

        private static double Fade(double t) => t * t * t * (t * (t * 6 - 15) + 10);

        private static double Lerp(double a, double b, double t) => a + (b - a) * t;

        private static double Hash(long x, long y, long z, int seed)
        {
            unchecked
            {
                ulong h = (ulong)seed * 0x9E3779B97F4A7C15UL;
                h ^= (ulong)x * 0xBF58476D1CE4E5B9UL;
                h ^= (ulong)y * 0x94D049BB133111EBUL;
                h ^= (ulong)z * 0xD6E8FEB86659FD93UL;
                h ^= h >> 31; h *= 0x7FB5D329728EA185UL;
                h ^= h >> 27; h *= 0x81DADEF4BC2DD44DUL;
                h ^= h >> 33;
                return (h >> 11) * (2.0 / (1UL << 53)) - 1.0;
            }
        }
    }
}
