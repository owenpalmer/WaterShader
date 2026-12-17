using UnityEngine;
using UnityEngine.Rendering;

namespace SoDMods.WaterShader;

/// <summary>
/// The sea's mesh: an n x n grid centred on the camera (the shader adds the camera's position, snapped), its cells
/// growing exponentially from <c>centre</c> metres in the middle to the edge at <c>radius</c>. UV0.x is the cell
/// size at each vertex, which the shader uses to fade out waves too short for the grid there.
/// </summary>
internal static class OceanGrid
{
    internal static Mesh Build(int n, float radius, float centre)
    {
        float du = 2f / (n - 1);
        // cell size at the centre = radius * a / (e^a - 1) * du: solve for a by bisection
        float target = centre / (radius * du), lo = 1e-3f, hi = 30f;
        for (int i = 0; i < 60; i++)
        {
            float mid = (lo + hi) / 2;
            if (mid / (Mathf.Exp(mid) - 1) > target) lo = mid; else hi = mid;
        }
        float a = (lo + hi) / 2, scale = radius / (Mathf.Exp(a) - 1);

        var vertices = new Vector3[n * n];
        var cells = new Vector2[n * n];
        var pos = new float[n];
        var size = new float[n];
        for (int i = 0; i < n; i++)
        {
            float u = -1 + i * du, e = Mathf.Exp(a * Mathf.Abs(u));
            pos[i] = Mathf.Sign(u) * scale * (e - 1);
            size[i] = scale * a * e * du;
        }
        for (int z = 0; z < n; z++)
            for (int x = 0; x < n; x++)
            {
                vertices[z * n + x] = new Vector3(pos[x], 0, pos[z]);
                cells[z * n + x] = new Vector2(Mathf.Max(size[x], size[z]), 0);
            }
        var triangles = new int[(n - 1) * (n - 1) * 6];
        int t = 0;
        for (int z = 0; z < n - 1; z++)
            for (int x = 0; x < n - 1; x++)
            {
                int v = z * n + x;   // clockwise seen from above: faces up
                triangles[t++] = v; triangles[t++] = v + n; triangles[t++] = v + n + 1;
                triangles[t++] = v; triangles[t++] = v + n + 1; triangles[t++] = v + 1;
            }
        var mesh = new Mesh { name = "WaterShader ocean grid", indexFormat = IndexFormat.UInt32, hideFlags = HideFlags.DontSave };
        mesh.vertices = vertices;
        mesh.uv = cells;
        mesh.triangles = triangles;
        mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 100000f);   // follows the camera in the shader
        return mesh;
    }
}
