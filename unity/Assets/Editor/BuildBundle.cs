using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

// Builds Assets/WaterShader/*.shader into build/watershader, an AssetBundle for the game (Windows, 32-bit, D3D11).
// Unity 2021.3 only gets its licence from Unity Hub in a windowed editor, so ../build-bundle.sh keeps one editor open
// as a build server (BuildServer below) and asks it for builds; BuildBundle.Build is the one-shot entry point
// (-executeMethod BuildBundle.Build -quit).
public static class BuildBundle
{
    public static void Build()
    {
        string result = Run();
        Debug.Log(result);
        if (!result.StartsWith("OK")) EditorApplication.Exit(1);
    }

    /// <summary>"OK ..." or "FAILED ...", then every shader message and error logged during the build.</summary>
    public static string Run()
    {
        var messages = new List<string>();
        Application.LogCallback collect = (text, stack, type) =>
        {
            if (type != LogType.Log || text.Contains("Shader error") || text.Contains("Shader warning"))
                messages.Add($"{type}: {text.Trim()}");
        };
        Application.logMessageReceived += collect;
        bool ok = false;
        try
        {
            KeepAllFogVariants();
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            string[] shaders = AssetDatabase.FindAssets("t:Shader", new[] { "Assets/WaterShader" })
                .Select(AssetDatabase.GUIDToAssetPath).ToArray();
            bool errors = false;
            foreach (string path in shaders)
                foreach (ShaderMessage m in ShaderUtil.GetShaderMessages(AssetDatabase.LoadAssetAtPath<Shader>(path)))
                {
                    messages.Add($"{m.severity} {path}:{m.line} {m.message} {m.messageDetails} ({m.platform})");
                    errors |= m.severity == UnityEditor.Rendering.ShaderCompilerMessageSeverity.Error;
                }
            Directory.CreateDirectory("build");
            var bundle = new AssetBundleBuild { assetBundleName = "watershader", assetNames = shaders };
            AssetBundleManifest manifest = BuildPipeline.BuildAssetBundles("build", new[] { bundle },
                BuildAssetBundleOptions.ChunkBasedCompression | BuildAssetBundleOptions.StrictMode,
                BuildTarget.StandaloneWindows);
            ok = manifest != null && !errors && !messages.Any(m => m.Contains("Shader error"));
            return (ok ? "OK " : "FAILED ") + string.Join(", ", shaders) + "\n" + string.Join("\n", messages);
        }
        catch (Exception e)
        {
            return "FAILED " + e + "\n" + string.Join("\n", messages);
        }
        finally { Application.logMessageReceived -= collect; }
    }

    // A bundle build strips fog variants the project's scenes don't use (none here): keep linear, exp and exp2.
    private static void KeepAllFogVariants()
    {
        var settings = new SerializedObject(AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/GraphicsSettings.asset")[0]);
        settings.FindProperty("m_FogStripping").intValue = 1;
        settings.FindProperty("m_FogKeepLinear").boolValue = true;
        settings.FindProperty("m_FogKeepExp").boolValue = true;
        settings.FindProperty("m_FogKeepExp2").boolValue = true;
        settings.ApplyModifiedPropertiesWithoutUndo();
    }
}

// The open editor builds whenever build/request appears (its content is an id) and answers in build/result
// (the id on the first line, then BuildBundle.Run's report).
[InitializeOnLoad]
public static class BuildServer
{
    private const string Request = "build/request", Result = "build/result";
    private static double next;

    static BuildServer() => EditorApplication.update += Poll;

    private static void Poll()
    {
        if (EditorApplication.timeSinceStartup < next || EditorApplication.isCompiling) return;
        next = EditorApplication.timeSinceStartup + 0.25;
        if (!File.Exists(Request)) return;
        string id = File.ReadAllText(Request).Trim();
        File.Delete(Request);
        string report = BuildBundle.Run();
        File.WriteAllText(Result + ".tmp", id + "\n" + report);
        if (File.Exists(Result)) File.Delete(Result);
        File.Move(Result + ".tmp", Result);
    }
}
