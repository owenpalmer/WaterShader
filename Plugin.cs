using BepInEx;
using BepInEx.Bootstrap;
using BepInEx.Logging;

namespace SoDMods.WaterShader;

/// <summary>
/// Realistic water. The shader (unity/Assets/WaterShader/Water.shader, compiled into bundle/watershader by
/// build-bundle.sh and embedded in this DLL) replaces the game's AQUAS water: the sea becomes a dense grid that
/// follows the camera and is moved by Gerstner waves; ponds keep their mesh. See <see cref="Water"/>.
/// </summary>
[BepInPlugin(Guid, Name, Version)]
public class Plugin : BaseUnityPlugin
{
    public const string Guid = "sodmods.watershader";
    public const string Name = "WaterShader";
    public const string Version = "0.1.1";

    private static ManualLogSource log;
    /// <summary>Works in a hot-reloaded copy too (whose Awake never runs).</summary>
    internal static ManualLogSource Log => log ??= BepInEx.Logging.Logger.CreateLogSource(Name);

    private void Awake()
    {
        log = Logger;
        Water.Install(Config);
    }

    // The F6 popup, drawn by whichever build installed last (a hot-reloaded build can't add a MonoBehaviour).
    private void Update() => (System.AppDomain.CurrentDomain.GetData(Popup.UpdateSlot) as System.Action)?.Invoke();

    private void OnGUI() => (System.AppDomain.CurrentDomain.GetData(Popup.GuiSlot) as System.Action)?.Invoke();

    // Mods tab switch: off puts the game's own water back, on brings this one back.
    private void OnModDisable() => Water.Uninstall();

    private void OnModEnable() => Water.Install(Config);
}

/// <summary>`sod reload WaterShader`: undo the previous version (its own undo), install this one.</summary>
public static class HotReload
{
    public static string Run() => Water.Install(Chainloader.PluginInfos[Plugin.Guid].Instance.Config);
}
