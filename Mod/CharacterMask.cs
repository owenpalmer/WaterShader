using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace SoDMods.WaterShader;

/// <summary>
/// Where the characters are on screen: every skinned mesh (avatars, dragons, NPCs; the scenery isn't skinned) and
/// whatever hangs on their skeletons (a dragon's spikes and skin parts, saddles, hats), drawn with its eye depth into
/// a half-resolution texture, from the camera about to render. The water uses it to tell a dragon's back just under
/// the surface from the shore, which foams.
/// </summary>
internal static class CharacterMask
{
    private const float Range = 200f;   // characters further away don't get foam worth hiding

    private static RenderTexture target;
    private static CommandBuffer commands;
    private static Material material;
    private static readonly List<Renderer> characters = new();
    private static readonly HashSet<Renderer> seen = new();
    private static float nextFind;

    internal static RenderTexture Render(Camera cam, Shader shader)
    {
        if (shader == null) return null;
        if (material == null) material = new Material(shader) { name = "WaterShader character depth", hideFlags = HideFlags.DontSave };
        float now = Time.realtimeSinceStartup;
        if (now >= nextFind)
        {
            nextFind = now + 1;
            characters.Clear();
            seen.Clear();
            foreach (SkinnedMeshRenderer skinned in Object.FindObjectsOfType<SkinnedMeshRenderer>())
            {
                if (seen.Add(skinned)) characters.Add(skinned);
                if (skinned.rootBone != null)
                    foreach (MeshRenderer part in skinned.rootBone.GetComponentsInChildren<MeshRenderer>())
                        if (seen.Add(part)) characters.Add(part);
            }
        }

        int w = Mathf.Max(64, cam.pixelWidth / 2), h = Mathf.Max(64, cam.pixelHeight / 2);
        if (target == null || target.width != w || target.height != h)
        {
            Release();
            target = new RenderTexture(w, h, 16, RenderTextureFormat.RHalf)
            {
                name = "WaterShader characters", filterMode = FilterMode.Point, hideFlags = HideFlags.DontSave,
            };
        }

        commands ??= new CommandBuffer { name = "WaterShader characters" };
        commands.Clear();
        commands.SetRenderTarget(target);
        commands.ClearRenderTarget(true, true, Color.clear);
        commands.SetViewProjectionMatrices(cam.worldToCameraMatrix, cam.projectionMatrix);
        Vector3 eye = cam.transform.position;
        foreach (Renderer r in characters)
        {
            if (r == null || !r.enabled || !r.isVisible || !r.gameObject.activeInHierarchy) continue;
            if ((r.bounds.center - eye).sqrMagnitude > Range * Range) continue;
            Mesh mesh = r is SkinnedMeshRenderer skinned ? skinned.sharedMesh : r.GetComponent<MeshFilter>()?.sharedMesh;
            if (mesh == null) continue;
            for (int s = 0; s < mesh.subMeshCount; s++) commands.DrawRenderer(r, material, s, 0);
        }
        Graphics.ExecuteCommandBuffer(commands);
        return target;
    }

    internal static void Release()
    {
        if (target != null) { target.Release(); Object.Destroy(target); target = null; }
    }

    internal static void Destroy()
    {
        Release();
        commands?.Release();
        commands = null;
        if (material != null) Object.Destroy(material);
        material = null;
        characters.Clear();
        seen.Clear();
    }
}
