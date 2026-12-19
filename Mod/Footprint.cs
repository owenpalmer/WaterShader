using System.Collections.Generic;
using UnityEngine;

namespace SoDMods.WaterShader;

/// <summary>
/// Where the game's own sea was: some levels' sea meshes are rings with a hole over the island (Impossible Island's
/// cenote, the school's hidden world), where the ground inside is below sea level. Our sea is an endless grid, so it
/// gets a top-down mask of the game's mesh: 1 where the game had sea or past its outer edge (the open sea carries on
/// to our horizon), 0 in the holes. The shader leaves out the water where the mask is under a half.
/// </summary>
internal static class Footprint
{
    private const int Size = 2048;

    /// <summary>
    /// The mask of <paramref name="seas"/>, with its rectangle in the world (x, z of a corner; 1 / width, 1 / depth),
    /// or null when the meshes have no holes (the sea covers everything, as on Berk).
    /// </summary>
    internal static Texture2D Build(IEnumerable<Renderer> seas, out Vector4 rect)
    {
        rect = Vector4.zero;
        var triangles = new List<Vector2>();
        bool any = false;
        float x0 = float.MaxValue, z0 = float.MaxValue, x1 = float.MinValue, z1 = float.MinValue;
        foreach (Renderer r in seas)
        {
            Mesh mesh = r != null ? r.GetComponent<MeshFilter>()?.sharedMesh : null;
            if (mesh == null || !mesh.isReadable) continue;
            Vector3[] v = mesh.vertices;
            int[] t = mesh.triangles;
            Transform tr = r.transform;
            foreach (int i in t)
            {
                Vector3 p = tr.TransformPoint(v[i]);
                triangles.Add(new Vector2(p.x, p.z));
                x0 = Mathf.Min(x0, p.x); z0 = Mathf.Min(z0, p.z);
                x1 = Mathf.Max(x1, p.x); z1 = Mathf.Max(z1, p.z);
            }
            any = true;
        }
        if (!any || x1 <= x0 || z1 <= z0) return null;

        // one texel of margin all round, so the edge texels are outside the mesh (and the flood below starts there)
        float cell = Mathf.Max(x1 - x0, z1 - z0) / (Size - 2);
        x0 -= cell; z0 -= cell;
        var covered = new byte[Size * Size];
        for (int i = 0; i + 2 < triangles.Count; i += 3)
            Fill(covered, (triangles[i] - new Vector2(x0, z0)) / cell, (triangles[i + 1] - new Vector2(x0, z0)) / cell,
                (triangles[i + 2] - new Vector2(x0, z0)) / cell);

        // flood the uncovered texels reachable from the edge: that's past the mesh's outer edge, open sea
        var stack = new Stack<int>();
        for (int i = 0; i < Size; i++)
            foreach (int e in new[] { i, (Size - 1) * Size + i, i * Size, i * Size + Size - 1 })
                if (covered[e] == 0) { covered[e] = 2; stack.Push(e); }
        while (stack.Count > 0)
        {
            int e = stack.Pop(), x = e % Size, z = e / Size;
            if (x > 0 && covered[e - 1] == 0) { covered[e - 1] = 2; stack.Push(e - 1); }
            if (x < Size - 1 && covered[e + 1] == 0) { covered[e + 1] = 2; stack.Push(e + 1); }
            if (z > 0 && covered[e - Size] == 0) { covered[e - Size] = 2; stack.Push(e - Size); }
            if (z < Size - 1 && covered[e + Size] == 0) { covered[e + Size] = 2; stack.Push(e + Size); }
        }
        bool holes = false;
        for (int i = 0; i < covered.Length; i++)
        {
            holes |= covered[i] == 0;
            covered[i] = covered[i] == 0 ? (byte)0 : (byte)255;
        }
        if (!holes) return null;

        var tex = new Texture2D(Size, Size, TextureFormat.R8, false, true)
        {
            name = "WaterShader sea footprint", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear,
            hideFlags = HideFlags.DontSave,
        };
        tex.LoadRawTextureData(covered);
        tex.Apply(false, true);
        rect = new Vector4(x0, z0, 1f / (cell * Size), 1f / (cell * Size));
        return tex;
    }

    /// <summary>Mark the texels whose centres are in the triangle (texel units).</summary>
    private static void Fill(byte[] covered, Vector2 a, Vector2 b, Vector2 c)
    {
        float area = Cross(b - a, c - a);
        if (Mathf.Abs(area) < 1e-6f) return;
        int xa = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(a.x, Mathf.Min(b.x, c.x))));
        int xb = Mathf.Min(Size - 1, Mathf.CeilToInt(Mathf.Max(a.x, Mathf.Max(b.x, c.x))));
        int za = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(a.y, Mathf.Min(b.y, c.y))));
        int zb = Mathf.Min(Size - 1, Mathf.CeilToInt(Mathf.Max(a.y, Mathf.Max(b.y, c.y))));
        float s = Mathf.Sign(area);
        for (int z = za; z <= zb; z++)
            for (int x = xa; x <= xb; x++)
            {
                var p = new Vector2(x + 0.5f, z + 0.5f);
                if (Cross(b - a, p - a) * s >= 0 && Cross(c - b, p - b) * s >= 0 && Cross(a - c, p - c) * s >= 0)
                    covered[z * Size + x] = 1;
            }
    }

    private static float Cross(Vector2 u, Vector2 v) => u.x * v.y - u.y * v.x;
}
