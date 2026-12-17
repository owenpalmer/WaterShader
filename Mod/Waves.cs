using UnityEngine;

namespace SoDMods.WaterShader;

/// <summary>A set of Gerstner waves for the shader's _WaveA/_WaveB arrays.</summary>
internal static class Waves
{
    /// <summary>Must match WAVES in Water.shader.</summary>
    internal const int Count = 12;

    /// <summary>
    /// Wavelengths spread evenly (on a log scale) from <paramref name="longest"/> to <paramref name="shortest"/>
    /// metres, coming from around the wind direction (short waves more spread out). Deep-water speed
    /// (omega = sqrt(g k)). <paramref name="height"/> scales the slope k·A (0.12 for the longest wave at 1);
    /// <paramref name="chop"/> is how far the surface bunches towards the crests, scaled so all waves together never
    /// fold over unless chop &gt; 1.
    /// </summary>
    internal static void Make(float height, float chop, float windDegrees, float longest, float shortest, int seed,
        Vector4[] a, Vector4[] b)
    {
        var random = new System.Random(seed);
        float sumKA = 0;
        for (int i = 0; i < Count; i++)
        {
            float t = i / (Count - 1f);
            float wavelength = longest * Mathf.Pow(shortest / longest, t);
            float spread = Mathf.Lerp(20f, 75f, t);
            float angle = (windDegrees + ((float)random.NextDouble() * 2 - 1) * spread) * Mathf.Deg2Rad;
            float k = 2 * Mathf.PI / wavelength;
            float kA = 0.12f * height * Mathf.Lerp(1f, 0.6f, t);
            sumKA += kA;
            a[i] = new Vector4(Mathf.Sin(angle), Mathf.Cos(angle), k, Mathf.Sqrt(9.81f * k));
            b[i] = new Vector4(kA / k, 0, (float)random.NextDouble() * 2 * Mathf.PI, wavelength);
        }
        float q = chop / Mathf.Max(sumKA, 1f);
        for (int i = 0; i < Count; i++) b[i].y = q;
    }
}
