using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BepInEx.Configuration;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace SoDMods.WaterShader;

/// <summary>
/// Finds the game's water (renderers with an AQUAS material) and replaces it. The sea (a flat renderer over 1 km
/// wide) is hidden and drawn instead by <see cref="OceanGrid"/> at the same height; smaller water (ponds, pools)
/// keeps its mesh and gets a pond material (small waves, no displacement). Scans for 15 s after each scene load,
/// since some water appears after the scene itself. Every frame, before a game camera that sees the water culls:
/// the depth texture is switched on and the planar reflection rendered.
/// </summary>
public static class Water
{
    internal const string OceanName = "WaterShader ocean";
    private const string BundleName = "watershader", ShaderName = "WaterShader/Water", MaskShaderName = "WaterShader/CharacterDepth";
    private const string UndoKey = "WaterShader.undo";

    private static Shader shader, maskShader;
    private static Material sea;
    private static readonly List<Material> ponds = new();
    private static GameObject ocean;
    private static float seaLevel;
    private static int waterMask = 1 << 4;
    private static readonly List<Renderer> hidden = new();
    private static readonly List<KeyValuePair<Renderer, Material[]>> swapped = new();
    private static Texture2D ripples, foam, footprint;
    private static RenderTexture sky;
    private static float scanUntil, nextScan;

    /// <summary>Undo whatever version is installed (its own undo), then install this one.</summary>
    public static string Install(ConfigFile cfg)
    {
        Uninstall();
        Settings.Bind(cfg);
        shader = LoadShader(out string problem);
        if (shader == null)
        {
            Plugin.Log.LogError(problem);
            return problem;
        }
        ripples = Textures.Ripples(256, 7);
        foam = Textures.Foam(256, 11);

        Camera.CameraCallback preCull = PreCull;
        UnityAction<Scene, LoadSceneMode> loaded = (_, _) => { Restore(); ScanSoon(); };
        EventHandler<SettingChangedEventArgs> changed = (_, _) => { Settings.Push(sea, ponds); Settings.Changed(); };
        Camera.onPreCull += preCull;
        SceneManager.sceneLoaded += loaded;
        cfg.SettingChanged += changed;
        AppDomain.CurrentDomain.SetData(UndoKey, (Action)(() =>
        {
            Camera.onPreCull -= preCull;
            SceneManager.sceneLoaded -= loaded;
            cfg.SettingChanged -= changed;
            Popup.Uninstall();
            Settings.Release();
            Restore();
            Reflection.Destroy();
            CharacterMask.Destroy();
            Destroy(ripples);
            Destroy(foam);
            shader = null;
        }));
        Popup.Install();
        ScanSoon();
        return Scan();
    }

    /// <summary>Put the game's water back and stop (whichever version installed it).</summary>
    public static void Uninstall()
    {
        if (AppDomain.CurrentDomain.GetData(UndoKey) is not Action undo) return;
        AppDomain.CurrentDomain.SetData(UndoKey, null);
        try { undo(); }
        catch (Exception e) { Plugin.Log.LogWarning("undoing the previous install: " + e); }
    }

    /// <summary>What's replaced right now.</summary>
    public static string State =>
        $"sea: {(ocean != null ? $"y={seaLevel:F2}, hid {string.Join(", ", hidden.Where(r => r != null).Select(r => r.name))}" : "none")}; " +
        $"ponds: {string.Join(", ", swapped.Where(kv => kv.Key != null).Select(kv => kv.Key.name))}";

    private static void ScanSoon()
    {
        scanUntil = Time.realtimeSinceStartup + 15;
        nextScan = 0;
    }

    private static bool IsWater(Material m) => m != null && m.shader != null && m.shader.name.StartsWith("AQUAS/");

    private static string Scan()
    {
        int found = 0;
        foreach (Renderer r in UnityEngine.Object.FindObjectsOfType<MeshRenderer>())
        {
            Material[] mats = r.sharedMaterials;
            if (!r.enabled || !mats.Any(IsWater)) continue;
            Bounds b = r.bounds;
            if (sky == null) sky = Reflection.SkyCube(b.center.y);
            if (b.size.x > 1000 && b.size.z > 1000 && b.size.y < 5)
            {
                hidden.Add(r);
                r.enabled = false;
                if (ocean == null) MakeOcean(b.center.y, r.gameObject.layer);
                SetFootprint();
            }
            else
            {
                // the game sometimes puts the water material back: swap again, keep the first saved originals
                if (!swapped.Any(kv => kv.Key == r)) swapped.Add(new KeyValuePair<Renderer, Material[]>(r, mats));
                r.sharedMaterials = mats.Select(m => IsWater(m) ? Pond() : m).ToArray();
            }
            found++;
        }
        if (found > 0)
        {
            Settings.Push(sea, ponds);
            Plugin.Log.LogInfo("water replaced: " + State + (footprint != null ? " (the sea has holes)" : ""));
        }
        return State;
    }

    private static Material NewMaterial(string name)
    {
        var m = new Material(shader) { name = name, hideFlags = HideFlags.DontSave };
        m.SetTexture("_NormalTex", ripples);
        m.SetTexture("_FoamTex", foam);
        m.SetTexture("_SkyCube", sky);
        m.SetTexture("_ReflectionTex", Texture2D.blackTexture);
        return m;
    }

    private static void MakeOcean(float level, int layer)
    {
        seaLevel = level;
        waterMask = 1 << layer;
        sea = NewMaterial("WaterShader sea");
        sea.SetFloat("_FollowCamera", 1);
        sea.SetFloat("_GridSnap", 0.8f);
        ocean = new GameObject(OceanName) { layer = layer };
        ocean.transform.position = new Vector3(0, level, 0);
        ocean.AddComponent<MeshFilter>().sharedMesh = OceanGrid.Build(257, 3000f, 0.4f);
        var mr = ocean.AddComponent<MeshRenderer>();
        mr.sharedMaterial = sea;
        mr.shadowCastingMode = ShadowCastingMode.Off;
        mr.receiveShadows = false;
        mr.lightProbeUsage = LightProbeUsage.Off;
        mr.reflectionProbeUsage = ReflectionProbeUsage.Off;
    }

    /// <summary>Our sea only where the game's sea meshes were (some have holes over islands).</summary>
    private static void SetFootprint()
    {
        Destroy(footprint);
        footprint = Footprint.Build(hidden, out Vector4 rect);
        sea.SetTexture("_Footprint", footprint != null ? footprint : Texture2D.whiteTexture);
        sea.SetVector("_FootprintRect", footprint != null ? rect : Vector4.zero);
    }

    private static Material Pond()
    {
        if (ponds.Count > 0) return ponds[0];
        Material m = NewMaterial("WaterShader pond");
        m.SetFloat("_DisplaceScale", 0);
        m.SetFloat("_DetailScale", 2);
        m.SetFloat("_FoamScale", 3);
        ponds.Add(m);
        return m;
    }

    /// <summary>The game's water back, ours gone (references to a previous scene's objects are just dropped).</summary>
    private static void Restore()
    {
        foreach (Renderer r in hidden) if (r != null) r.enabled = true;
        foreach (var kv in swapped) if (kv.Key != null) kv.Key.sharedMaterials = kv.Value;
        hidden.Clear();
        swapped.Clear();
        if (ocean != null)
        {
            Destroy(ocean.GetComponent<MeshFilter>().sharedMesh);
            Destroy(ocean);
        }
        ocean = null;
        Destroy(sea);
        sea = null;
        Destroy(footprint);
        footprint = null;
        foreach (Material m in ponds) Destroy(m);
        ponds.Clear();
        if (sky != null) sky.Release();
        Destroy(sky);
        sky = null;
        Reflection.Release();
        CharacterMask.Release();
    }

    private static void PreCull(Camera cam)
    {
        if (cam == Reflection.Camera || shader == null) return;
        float now = Time.realtimeSinceStartup;
        if (now < scanUntil && now >= nextScan)
        {
            nextScan = now + 1;
            Scan();
        }
        if (sea == null || cam.cameraType != CameraType.Game || (cam.cullingMask & waterMask) == 0) return;
        cam.depthTextureMode |= DepthTextureMode.Depth;
        RenderTexture reflection = Settings.Reflections.Value
            ? Reflection.Render(cam, seaLevel, ReflectionMargin, WaterRenderers(), Settings.ReflectionResolution.Value)
            : null;
        sea.SetFloat("_PlanarAmount", reflection != null ? 1 : 0);
        if (reflection != null) sea.SetTexture("_ReflectionTex", reflection);
        RenderTexture characters = CharacterMask.Render(cam, maskShader);
        Texture mask = characters != null ? characters : Texture2D.blackTexture;
        sea.SetTexture("_CharacterDepth", mask);
        foreach (Material m in ponds) if (m != null) m.SetTexture("_CharacterDepth", mask);
    }

    /// <summary>
    /// How far under the water the reflection still renders (m): just enough for the waves bending the reflection
    /// (the shader's distortion); deeper, a swimming dragon's body showed in it, above the water.
    /// </summary>
    private const float ReflectionMargin = 0.1f;

    /// <summary>Everything drawn with our water: the ocean and the ponds.</summary>
    private static IEnumerable<Renderer> WaterRenderers()
    {
        if (ocean != null) yield return ocean.GetComponent<MeshRenderer>();
        foreach (var kv in swapped) yield return kv.Key;
    }

    private static Shader LoadShader(out string problem)
    {
        problem = null;
        using Stream s = typeof(Water).Assembly.GetManifestResourceStream(BundleName);
        if (s == null)
        {
            problem = "no shader bundle in the DLL (run build-bundle.sh, then rebuild)";
            return null;
        }
        var bytes = new byte[s.Length];
        for (int read = 0, n; read < bytes.Length && (n = s.Read(bytes, read, bytes.Length - read)) > 0; read += n) { }
        foreach (AssetBundle old in AssetBundle.GetAllLoadedAssetBundles().ToList())
            if (old.name == BundleName) old.Unload(false);
        AssetBundle bundle = AssetBundle.LoadFromMemory(bytes);
        if (bundle == null)
        {
            problem = "couldn't load the shader bundle";
            return null;
        }
        try
        {
            Shader[] all = bundle.LoadAllAssets<Shader>();
            Shader found = all.FirstOrDefault(x => x.name == ShaderName);
            maskShader = all.FirstOrDefault(x => x.name == MaskShaderName);   // without it: no foam-free characters
            if (found == null) problem = ShaderName + " isn't in the bundle";
            else if (!found.isSupported) problem = $"{ShaderName} doesn't run on {SystemInfo.graphicsDeviceType}";
            return problem == null ? found : null;
        }
        finally { bundle.Unload(false); }   // the shader stays; a reload can load the bundle again
    }

    private static void Destroy(UnityEngine.Object o)
    {
        if (o != null) UnityEngine.Object.Destroy(o);
    }
}
