using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace SoDMods.WaterShader;

/// <summary>
/// Planar reflection: a hidden camera renders the scene mirrored in the sea's plane (the classic Unity water
/// approach: mirrored view matrix, oblique near plane at the water, inverted culling) into a texture the shader reads
/// at its own screen position. And the sky cubemap, for reflections when that's off.
/// </summary>
internal static class Reflection
{
    internal const string CameraName = "WaterShader reflection camera";
    internal static Camera Camera;
    private static RenderTexture target;
    private static bool rendering;

    private static readonly List<Renderer> hidden = new();

    /// <summary>
    /// Render <paramref name="source"/>'s view mirrored in y = <paramref name="level"/>, without the
    /// <paramref name="water"/> renderers (switched off just for this render: hiding their layer instead would hide
    /// everything else on it, and the sea is on the Default layer with the islands); null if it can't. Geometry down to
    /// <paramref name="below"/> metres under the water stays in: where a wave rises against a cliff, or bends the
    /// reflection upwards, the reflection then shows the cliff carrying on, not the sky past its waterline.
    /// </summary>
    internal static RenderTexture Render(Camera source, float level, float below, IEnumerable<Renderer> water, float resolution)
    {
        if (rendering || source.transform.position.y < level) return null;
        if (Camera == null)
        {
            var go = new GameObject(CameraName) { hideFlags = HideFlags.HideAndDontSave };
            Camera = go.AddComponent<Camera>();
            Camera.enabled = false;
        }
        int w = Mathf.Max(64, (int)(source.pixelWidth * resolution)), h = Mathf.Max(64, (int)(source.pixelHeight * resolution));
        if (target == null || target.width != w || target.height != h)
        {
            Release();
            target = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32) { name = CameraName, hideFlags = HideFlags.DontSave };
        }

        Camera.CopyFrom(source);
        Camera.targetTexture = target;
        Camera.cullingMask = source.cullingMask;
        Camera.depthTextureMode = DepthTextureMode.None;
        Camera.allowHDR = false;
        Camera.allowMSAA = false;
        Camera.useOcclusionCulling = false;

        var mirror = Matrix4x4.identity;   // y -> 2 level - y
        mirror.m11 = -1;
        mirror.m13 = 2 * level;
        Camera.worldToCameraMatrix = source.worldToCameraMatrix * mirror;
        Camera.transform.position = mirror.MultiplyPoint(source.transform.position);
        Vector3 e = source.transform.eulerAngles;
        Camera.transform.eulerAngles = new Vector3(-e.x, e.y, e.z);
        Camera.projectionMatrix = source.CalculateObliqueMatrix(PlaneInCamera(Camera, level, -below));

        rendering = true;
        hidden.Clear();
        foreach (Renderer r in water)
            if (r != null && r.enabled) { r.enabled = false; hidden.Add(r); }
        bool inverted = GL.invertCulling;
        GL.invertCulling = !inverted;
        try { Camera.Render(); }
        finally
        {
            GL.invertCulling = inverted;
            foreach (Renderer r in hidden) if (r != null) r.enabled = true;
            hidden.Clear();
            rendering = false;
        }
        return target;
    }

    /// <summary>The water plane (facing up, raised by <paramref name="offset"/>) in the camera's space.</summary>
    private static Vector4 PlaneInCamera(Camera cam, float level, float offset)
    {
        Matrix4x4 m = cam.worldToCameraMatrix;
        Vector3 point = m.MultiplyPoint(new Vector3(0, level + offset, 0));
        Vector3 normal = m.MultiplyVector(Vector3.up).normalized;
        return new Vector4(normal.x, normal.y, normal.z, -Vector3.Dot(point, normal));
    }

    /// <summary>The level's skybox as a cubemap (with mips, for blurrier reflections far away).</summary>
    internal static RenderTexture SkyCube(float level)
    {
        var go = new GameObject("WaterShader sky camera") { hideFlags = HideFlags.HideAndDontSave };
        try
        {
            var cam = go.AddComponent<Camera>();
            cam.enabled = false;
            cam.cullingMask = 0;
            cam.clearFlags = CameraClearFlags.Skybox;
            cam.nearClipPlane = 0.1f;
            cam.farClipPlane = 100f;
            go.transform.position = new Vector3(0, level + 2, 0);
            var cube = new RenderTexture(128, 128, 16, RenderTextureFormat.ARGB32)
            {
                name = "WaterShader sky", dimension = TextureDimension.Cube, useMipMap = true, autoGenerateMips = true,
                hideFlags = HideFlags.DontSave,
            };
            cam.RenderToCubemap(cube, 63);
            return cube;
        }
        finally { Object.Destroy(go); }
    }

    internal static void Release()
    {
        if (target != null) { target.Release(); Object.Destroy(target); target = null; }
    }

    internal static void Destroy()
    {
        Release();
        if (Camera != null) Object.Destroy(Camera.gameObject);
        Camera = null;
    }
}
