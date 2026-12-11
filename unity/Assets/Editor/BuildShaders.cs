using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Builds the OnirismVR shader bundle for the game (Windows, D3D11 only, Unity 6000.0.60f1 like Onirism).
/// Headless: unity.sh -batchmode -quit -projectPath unity -executeMethod BuildShaders.Build
/// Output: unity/Build/onirismvr.shaders (unity/build.sh copies it to the plugin's native folder).
/// </summary>
public static class BuildShaders
{
    const string Bundle = "onirismvr.shaders";

    public static void Build()
    {
        PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.StandaloneWindows64, false);
        PlayerSettings.SetGraphicsAPIs(BuildTarget.StandaloneWindows64, new[] { GraphicsDeviceType.Direct3D11 });
        PlayerSettings.colorSpace = ColorSpace.Gamma;   // as the game

        var assets = new System.Collections.Generic.List<string>();
        foreach (var guid in AssetDatabase.FindAssets("t:Shader t:ComputeShader", new[] { "Assets/OnirismVR" }))
            assets.Add(AssetDatabase.GUIDToAssetPath(guid));
        var build = new AssetBundleBuild { assetBundleName = Bundle, assetNames = assets.ToArray() };
        var outDir = Path.Combine(Directory.GetCurrentDirectory(), "Build");
        Directory.CreateDirectory(outDir);
        var manifest = BuildPipeline.BuildAssetBundles(outDir, new[] { build },
            BuildAssetBundleOptions.ChunkBasedCompression | BuildAssetBundleOptions.StrictMode, BuildTarget.StandaloneWindows64);
        if (manifest == null) { Debug.LogError("OnirismVR: shader bundle build FAILED"); EditorApplication.Exit(1); return; }
        Debug.Log("OnirismVR: built " + Bundle + " with " + string.Join(", ", assets));
    }
}
