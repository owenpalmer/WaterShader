using UnityEngine;

namespace SoDMods.WaterShader;

/// <summary>The water's textures, generated at startup (no image files): tileable ripple slopes and foam lace.</summary>
internal static class Textures
{
    /// <summary>
    /// Ripple slopes (R = d/dx, G = d/dz, 0.5 = flat): a sum of sine waves with whole-number frequencies across the
    /// tile, so it repeats seamlessly; amplitude falls with frequency like wind ripples.
    /// </summary>
    internal static Texture2D Ripples(int size, int seed)
    {
        const int waves = 48;
        var random = new System.Random(seed);
        var cx = new float[waves, size]; var sx = new float[waves, size];
        var cy = new float[waves, size]; var sy = new float[waves, size];
        var gx = new float[waves]; var gy = new float[waves];
        for (int m = 0; m < waves; m++)
        {
            int kx, ky;
            do { kx = random.Next(-18, 19); ky = random.Next(-18, 19); } while (kx * kx + ky * ky < 5);
            float k = Mathf.Sqrt(kx * kx + ky * ky);
            float amp = (0.5f + (float)random.NextDouble()) / Mathf.Pow(k, 1.4f);
            float phase = (float)random.NextDouble() * 2 * Mathf.PI;
            gx[m] = amp * kx; gy[m] = amp * ky;   // slope = amp * 2pi k / size * cos(...): common factor dropped
            for (int i = 0; i < size; i++)
            {
                float ax = 2 * Mathf.PI * kx * i / size, ay = 2 * Mathf.PI * ky * i / size + phase;
                cx[m, i] = Mathf.Cos(ax); sx[m, i] = Mathf.Sin(ax);
                cy[m, i] = Mathf.Cos(ay); sy[m, i] = Mathf.Sin(ay);
            }
        }
        var slopes = new Vector2[size * size];
        float max = 1e-6f;
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float dx = 0, dy = 0;
                for (int m = 0; m < waves; m++)
                {
                    float c = cx[m, x] * cy[m, y] - sx[m, x] * sy[m, y];   // cos(ax + ay)
                    dx += gx[m] * c; dy += gy[m] * c;
                }
                slopes[y * size + x] = new Vector2(dx, dy);
                max = Mathf.Max(max, Mathf.Abs(dx), Mathf.Abs(dy));
            }
        var pixels = new Color32[size * size];
        for (int i = 0; i < pixels.Length; i++)
            pixels[i] = new Color32((byte)(127.5f + 127f * slopes[i].x / max), (byte)(127.5f + 127f * slopes[i].y / max), 255, 255);
        return Make("WaterShader ripples", size, pixels);
    }

    /// <summary>
    /// Foam lace: R and G are two tileable cell patterns (Worley F2 - F1, bright along the cell borders) at different
    /// scales; the shader averages them and cuts them with the foam mask, so thin foam is lacy and thick foam solid.
    /// </summary>
    internal static Texture2D Foam(int size, int seed)
    {
        float[] r = Cells(size, 9, seed), g = Cells(size, 23, seed + 1);
        var pixels = new Color32[size * size];
        for (int i = 0; i < pixels.Length; i++)
            pixels[i] = new Color32((byte)(255 * r[i]), (byte)(255 * g[i]), 0, 255);
        return Make("WaterShader foam", size, pixels);
    }

    private static float[] Cells(int size, int cells, int seed)
    {
        var random = new System.Random(seed);
        var points = new Vector2[cells, cells];
        for (int y = 0; y < cells; y++)
            for (int x = 0; x < cells; x++)
                points[x, y] = new Vector2(x + (float)random.NextDouble(), y + (float)random.NextDouble());
        var values = new float[size * size];
        for (int py = 0; py < size; py++)
            for (int px = 0; px < size; px++)
            {
                var p = new Vector2((px + 0.5f) * cells / size, (py + 0.5f) * cells / size);
                int ix = Mathf.FloorToInt(p.x), iy = Mathf.FloorToInt(p.y);
                float f1 = 9, f2 = 9;
                for (int oy = -1; oy <= 1; oy++)
                    for (int ox = -1; ox <= 1; ox++)
                    {
                        int cx = ix + ox, cy = iy + oy;
                        Vector2 q = points[(cx % cells + cells) % cells, (cy % cells + cells) % cells]
                                    + new Vector2(cx - (cx % cells + cells) % cells, cy - (cy % cells + cells) % cells);
                        float d = (q - p).magnitude;
                        if (d < f1) { f2 = f1; f1 = d; } else if (d < f2) f2 = d;
                    }
                values[py * size + px] = Mathf.Clamp01(1 - (f2 - f1) * 2.5f);
            }
        return values;
    }

    private static Texture2D Make(string name, int size, Color32[] pixels)
    {
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, true, true)
        {
            name = name, wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Trilinear, anisoLevel = 4,
            hideFlags = HideFlags.DontSave,
        };
        tex.SetPixels32(pixels);
        tex.Apply(true, true);
        return tex;
    }
}
