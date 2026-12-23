using System;
using BepInEx.Configuration;
using UnityEngine;

namespace SoDMods.WaterShader;

/// <summary>
/// The water popup (F6, a setting): a plain Unity IMGUI panel over the game with every look setting as a slider,
/// applied while you drag (they're the Mods tab's entries). Drag it by its title. While the mouse is over it NGUI
/// ignores input, so clicks there don't reach the game's UI. A hot-reloaded build can't add MonoBehaviours, so the
/// installed plugin's Update and OnGUI call whichever build installed last, through two AppDomain slots; whether it's
/// open and where it is are kept in AppDomain data too.
/// </summary>
internal static class Popup
{
    internal const string GuiSlot = "WaterShader.gui", UpdateSlot = "WaterShader.update";
    private const string StateKey = "WaterShader.popup";
    private const int WindowId = 0x57617465;
    private const float Width = 380;

    private static Rect window = new(-1, 12, Width, 0);
    private static bool open, blocking;
    private static Vector2 scroll;
    private static float contentHeight = 520;   // measured each repaint: the scroll view only shows when it doesn't fit
    private static GUIStyle panel, title, hint, heading, label, number, button;

    private static float Scale => Mathf.Max(1f, Screen.height / 900f);

    internal static void Install()
    {
        if (AppDomain.CurrentDomain.GetData(StateKey) is string s && s.Split(',') is { Length: 3 } p)
        {
            open = p[0] == "1";
            window.x = float.Parse(p[1], System.Globalization.CultureInfo.InvariantCulture);
            window.y = float.Parse(p[2], System.Globalization.CultureInfo.InvariantCulture);
        }
        AppDomain.CurrentDomain.SetData(GuiSlot, (Action)Gui);
        AppDomain.CurrentDomain.SetData(UpdateSlot, (Action)Update);
    }

    internal static void Uninstall()
    {
        Block(false);
        AppDomain.CurrentDomain.SetData(GuiSlot, null);
        AppDomain.CurrentDomain.SetData(UpdateSlot, null);
        AppDomain.CurrentDomain.SetData(StateKey,
            string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0},{1},{2}", open ? 1 : 0, window.x, window.y));
    }

    private static void Update()
    {
        if (Settings.PopupKey != null && Settings.PopupKey.Value.IsDown()) open = !open;
        Vector2 mouse = new Vector2(Input.mousePosition.x, Screen.height - Input.mousePosition.y) / Scale;
        Block(open && window.width > 0 && window.Contains(mouse));
        Settings.SaveIfDue();
    }

    /// <summary>NGUI ignores input while on; only undoes what it did (the game blocks NGUI itself at times).</summary>
    private static void Block(bool on)
    {
        if (on == blocking) return;
        if (on && UICamera.ignoreAllEvents) return;
        UICamera.ignoreAllEvents = on;
        blocking = on;
    }

    private static void Gui()
    {
        if (!open) return;
        Styles();
        GUI.matrix = Matrix4x4.Scale(new Vector3(Scale, Scale, 1));
        if (window.x < 0) window.x = Screen.width / Scale - Width - 24;
        // height 0: the window fits its content each frame (it never shrinks below the rect it's given)
        window = GUILayout.Window(WindowId, new Rect(window.x, window.y, Width, 0), Draw, GUIContent.none, panel, GUILayout.Width(Width));
        window.x = Mathf.Clamp(window.x, 0, Mathf.Max(0, Screen.width / Scale - window.width));
        window.y = Mathf.Clamp(window.y, 0, Mathf.Max(0, Screen.height / Scale - 30));
        GUI.matrix = Matrix4x4.identity;
    }

    private static void Draw(int id)
    {
        GUILayout.BeginHorizontal();
        GUILayout.Label("Water", title);
        GUILayout.Label($"{Settings.PopupKey.Value} to close", hint);
        GUILayout.FlexibleSpace();
        if (GUILayout.Button("×", button, GUILayout.Width(26))) open = false;
        GUILayout.EndHorizontal();

        float room = Screen.height / Scale - window.y - 52;
        scroll = GUILayout.BeginScrollView(scroll, false, false, GUIStyle.none, GUI.skin.verticalScrollbar,
            GUIStyle.none, GUILayout.Height(Mathf.Min(contentHeight, room)));
        GUILayout.BeginVertical();

        Heading("Waves");
        Slider(Settings.WaveHeight, "Wave height", v => v.ToString("0.00"));
        Slider(Settings.SwellLength, "Swell length", v => $"{v:0} m");
        Slider(Settings.Choppiness, "Choppiness", v => v.ToString("0.00"));
        Slider(Settings.WindDirection, "Wind direction", v => $"{v:0}°");
        Slider(Settings.Ripples, "Ripples", v => v.ToString("0.00"));
        Slider(Settings.RippleSize, "Ripple size", v => $"{v:0.0} m");
        Heading("Colour");
        Slider(Settings.Brightness, "Brightness", v => v.ToString("0.00"));
        Slider(Settings.Hue, "Blue ↔ green", v => v.ToString("0.00"));
        Slider(Settings.Clarity, "Clarity", v => v.ToString("0.0"));
        Slider(Settings.Refraction, "Refraction", v => v.ToString("0.000"));
        Heading("Light");
        Slider(Settings.ReflectionStrength, "Reflection", v => v.ToString("0.00"));
        Slider(Settings.SunGlint, "Sun glint", v => v.ToString("0.0"));
        Slider(Settings.CrestGlow, "Crest glow", v => v.ToString("0.00"));
        Heading("Shine");
        Slider(Settings.FaceOnShine, "Shine looking down", v => v.ToString("0.00"));
        Slider(Settings.ShineFalloff, "Shine falloff", v => v.ToString("0.0"));
        Slider(Settings.WaveTilt, "Wave tilt in shine", v => v.ToString("0.00"));
        Slider(Settings.GlintSharpness, "Glint sharpness", v => v.ToString("0"));
        Slider(Settings.ReflectionWobble, "Reflection wobble", v => $"{v:0.00} m");
        Heading("Foam");
        Slider(Settings.ShoreFoam, "Shore foam", v => $"{v:0.0} m");
        Slider(Settings.CrestFoam, "Crest foam", v => v.ToString("0.00"));
        Heading("Reflections");
        bool reflect = GUILayout.Toggle(Settings.Reflections.Value, " Reflect the scene (off: sky only)", GUILayout.Height(20));
        if (reflect != Settings.Reflections.Value) Settings.Reflections.Value = reflect;
        Slider(Settings.ReflectionResolution, "Resolution", v => $"{v * 100:0}%");
        GUILayout.Space(6);
        if (GUILayout.Button("Reset defaults", button, GUILayout.Width(130))) Settings.ResetLook();
        GUILayout.EndVertical();
        if (Event.current.type == EventType.Repaint) contentHeight = GUILayoutUtility.GetLastRect().height + 4;
        GUILayout.EndScrollView();
        GUI.DragWindow(new Rect(0, 0, 10000, 30));
    }

    private static void Heading(string text)
    {
        GUILayout.Space(3);
        GUILayout.Label(text.ToUpperInvariant(), heading);
    }

    private static void Slider(ConfigEntry<float> e, string name, Func<float, string> show)
    {
        var range = (AcceptableValueRange<float>)e.Description.AcceptableValues;
        GUILayout.BeginHorizontal();
        GUILayout.Label(name, label, GUILayout.Width(118));
        float v = GUILayout.HorizontalSlider(e.Value, range.MinValue, range.MaxValue, GUILayout.ExpandWidth(true));
        GUILayout.Label(show(v), number, GUILayout.Width(62));
        GUILayout.EndHorizontal();
        if (!Mathf.Approximately(v, e.Value)) e.Value = v;
    }

    private static void Styles()
    {
        if (panel != null && panel.normal.background != null) return;
        var bg = new Texture2D(1, 1) { hideFlags = HideFlags.DontSave };
        bg.SetPixel(0, 0, new Color(0.06f, 0.12f, 0.16f, 0.88f));
        bg.Apply();
        panel = new GUIStyle(GUI.skin.box) { padding = new RectOffset(14, 14, 10, 12) };
        panel.normal.background = bg;
        title = new GUIStyle(GUI.skin.label) { fontSize = 17, fontStyle = FontStyle.Bold };
        title.normal.textColor = Color.white;
        hint = new GUIStyle(GUI.skin.label) { fontSize = 12, padding = new RectOffset(6, 0, 6, 0) };
        hint.normal.textColor = new Color(0.62f, 0.76f, 0.82f);
        heading = new GUIStyle(GUI.skin.label) { fontSize = 11, fontStyle = FontStyle.Bold, fixedHeight = 16, margin = new RectOffset(4, 4, 1, 0) };
        heading.normal.textColor = new Color(0.62f, 0.76f, 0.82f);
        label = new GUIStyle(GUI.skin.label) { fontSize = 12, fixedHeight = 18, margin = new RectOffset(4, 4, 1, 1), padding = new RectOffset(2, 2, 1, 1) };
        label.normal.textColor = new Color(0.9f, 0.95f, 0.96f);
        number = new GUIStyle(label) { alignment = TextAnchor.MiddleRight };
        button = new GUIStyle(GUI.skin.button) { fontSize = 12 };
    }
}
