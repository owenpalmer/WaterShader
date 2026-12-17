using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using UnityEngine;

namespace SoDMods.WaterShader;

/// <summary>
/// The settings (the Mods tab and the F6 popup show the same entries), and pushing them into the water materials.
/// The file is written a second after the last change, not on every step of a dragged slider.
/// </summary>
internal static class Settings
{
    internal static ConfigEntry<float> WaveHeight, SwellLength, Choppiness, WindDirection, Ripples, Brightness, Hue,
        Clarity, Refraction, ReflectionStrength, SunGlint, CrestGlow, ShoreFoam, CrestFoam, ReflectionResolution;
    internal static ConfigEntry<bool> Reflections;
    internal static ConfigEntry<KeyboardShortcut> PopupKey;
    /// <summary>Everything "Reset defaults" resets (not the key).</summary>
    internal static readonly List<ConfigEntryBase> Look = new();

    private static ConfigFile file;
    private static float saveAt = -1;

    private static readonly Vector4[] seaA = new Vector4[Waves.Count], seaB = new Vector4[Waves.Count];
    private static readonly Vector4[] pondA = new Vector4[Waves.Count], pondB = new Vector4[Waves.Count];
    // deep water at hue 0 and 1 (blue, green), times brightness
    private static readonly Color Blue = new(0.03f, 0.12f, 0.27f), Green = new(0.04f, 0.20f, 0.14f);

    internal static void Bind(ConfigFile cfg)
    {
        file = cfg;
        cfg.SaveOnConfigSet = false;
        Look.Clear();
        WaveHeight = Range(cfg, "Waves", "Wave height", 0.31f, 0f, 3f, "How tall the swell is (1: the longest waves are about a metre high)");
        SwellLength = Range(cfg, "Waves", "Swell length", 30f, 10f, 150f, "Length of the longest waves, crest to crest (metres)");
        Choppiness = Range(cfg, "Waves", "Choppiness", 0.35f, 0f, 1.5f, "How sharp the crests are (above 1 they start to fold and foam)");
        WindDirection = Range(cfg, "Waves", "Wind direction", 175f, 0f, 360f, "Where the waves come from, in degrees (0: north)");
        Ripples = Range(cfg, "Waves", "Ripples", 0.27f, 0f, 2f, "Small wind ripples on top of the waves");
        Brightness = Range(cfg, "Look", "Brightness", 1.63f, 0.3f, 2.5f, "How light the deep water is");
        Hue = Range(cfg, "Look", "Blue to green", 0.43f, 0f, 1f, "Colour of deep water: 0 blue, 1 green");
        Clarity = Range(cfg, "Look", "Clarity", 0.49f, 0.1f, 4f, "How far you can see into the water");
        Refraction = Range(cfg, "Look", "Refraction", 0.093f, 0f, 0.15f, "How much the waves bend what's below");
        ReflectionStrength = Range(cfg, "Look", "Reflection", 1f, 0f, 1.5f, "How strongly the water reflects (it always reflects most at low angles)");
        SunGlint = Range(cfg, "Look", "Sun glint", 0.97f, 0f, 20f, "Brightness of the sun's reflection");
        CrestGlow = Range(cfg, "Look", "Crest glow", 2f, 0f, 3f, "Sunlight through the wave crests when you look towards the sun");
        ShoreFoam = Range(cfg, "Foam", "Shore foam", 0.08f, 0f, 4f, "Water shallower than this (metres) foams against the shore and rocks");
        CrestFoam = Range(cfg, "Foam", "Crest foam", 0.72f, 0f, 2f, "Foam where crests bunch up");
        Reflections = cfg.Bind("Reflections", "Reflect the scene", true, "Islands, ships and dragons reflect in the sea (renders the scene a second time; off: sky only)");
        Look.Add(Reflections);
        ReflectionResolution = Range(cfg, "Reflections", "Reflection resolution", 0.25f, 0.25f, 1f, "Of the screen's resolution");
        PopupKey = cfg.Bind("Popup", "Water popup key", new KeyboardShortcut(KeyCode.F6), "Opens and closes the water controls over the game");
    }

    private static ConfigEntry<float> Range(ConfigFile cfg, string section, string key, float value, float min, float max, string what)
    {
        ConfigEntry<float> e = cfg.Bind(section, key, value, new ConfigDescription(what, new AcceptableValueRange<float>(min, max)));
        Look.Add(e);
        return e;
    }

    internal static void ResetLook()
    {
        foreach (ConfigEntryBase e in Look) e.BoxedValue = e.DefaultValue;
    }

    /// <summary>A setting changed: write the file a second after the last change.</summary>
    internal static void Changed() => saveAt = Time.realtimeSinceStartup + 1;

    /// <summary>Every frame: write the file if it's due (or now, when <paramref name="now"/>).</summary>
    internal static void SaveIfDue(bool now = false)
    {
        if (saveAt < 0 || file == null || (!now && Time.realtimeSinceStartup < saveAt)) return;
        saveAt = -1;
        file.Save();
    }

    /// <summary>Back to BepInEx's default (write on every change), after a last save: for the undo.</summary>
    internal static void Release()
    {
        SaveIfDue(true);
        if (file != null) file.SaveOnConfigSet = true;
    }

    /// <summary>How far the sea's surface can rise above its rest level: every wave's height added up (m).</summary>
    internal static float WaveReach()
    {
        float reach = 0;
        for (int i = 0; i < Waves.Count; i++) reach += seaB[i].x;
        return reach;
    }

    /// <summary>Settings into the materials: the wave sets and every slider.</summary>
    internal static void Push(Material sea, IEnumerable<Material> ponds)
    {
        float wind = WindDirection.Value;
        Waves.Make(WaveHeight.Value, Choppiness.Value, wind, SwellLength.Value, 1.2f, 1, seaA, seaB);
        Waves.Make(WaveHeight.Value * 0.25f, Choppiness.Value * 0.5f, wind, 3f, 0.25f, 2, pondA, pondB);
        Vector4 windDir = new(Mathf.Sin(wind * Mathf.Deg2Rad), Mathf.Cos(wind * Mathf.Deg2Rad), 0, 0);
        if (sea != null) Apply(sea, seaA, seaB, windDir);
        foreach (Material m in ponds) if (m != null) Apply(m, pondA, pondB, windDir);
    }

    private static void Apply(Material m, Vector4[] a, Vector4[] b, Vector4 wind)
    {
        m.SetVectorArray("_WaveA", a);
        m.SetVectorArray("_WaveB", b);
        m.SetVector("_WindDir", wind);
        m.SetFloat("_DetailStrength", Ripples.Value);
        m.SetColor("_DeepColor", Color.Lerp(Blue, Green, Hue.Value) * Brightness.Value);
        m.SetFloat("_Clarity", Clarity.Value);
        m.SetFloat("_Refraction", Refraction.Value);
        m.SetFloat("_ReflectionStrength", ReflectionStrength.Value);
        m.SetFloat("_SunIntensity", SunGlint.Value);
        m.SetFloat("_SSS", CrestGlow.Value);
        m.SetFloat("_ShoreFoam", ShoreFoam.Value);
        m.SetFloat("_CrestFoam", CrestFoam.Value);
    }
}
