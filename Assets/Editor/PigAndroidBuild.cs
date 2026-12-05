using System;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Android (APK) build support. Only runs for Android builds, so Mac/Windows builds are unchanged.
///  - Applies the Android player settings (IL2CPP, ARM64, API 26+, Internet, landscape, ASTC).
///  - Writes StreamingAssets/streaming_manifest.txt, which PigStreamingAssets uses to copy files out of the APK.
///  - Makes sure the built-in shaders the game finds by name (Shader.Find) are always included.
/// </summary>
public class PigAndroidBuild : IPreprocessBuildWithReport
{
    public const string ApkPath = "Builds/Android/PigRoyale.apk";
    public const string AppId = "com.pigroyale.game";
    private static readonly string[] BuiltInShadersByName = { "Sprites/Default", "UI/Default", "Unlit/Transparent", "Unlit/Texture" };

    public int callbackOrder => -100;

    public void OnPreprocessBuild(BuildReport report)
    {
        if (report.summary.platform != BuildTarget.Android) return;
        WriteStreamingManifest();
        EnsureAlwaysIncludedShaders();
    }

    [MenuItem("Pig Royale/Android/Apply Android Settings", priority = 40)]
    public static void ApplyAndroidSettings()
    {
        var android = NamedBuildTarget.Android;
        PlayerSettings.SetScriptingBackend(android, ScriptingImplementation.IL2CPP);
        PlayerSettings.SetManagedStrippingLevel(android, ManagedStrippingLevel.Minimal);
        PlayerSettings.SetApplicationIdentifier(android, AppId);
        PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;
        PlayerSettings.Android.minSdkVersion = AndroidSdkVersions.AndroidApiLevel26;
        PlayerSettings.Android.targetSdkVersion = AndroidSdkVersions.AndroidApiLevelAuto;
        PlayerSettings.Android.forceInternetPermission = true;
        PlayerSettings.Android.optimizedFramePacing = true;
        // Mobile-only orientation settings (desktop players ignore these).
        PlayerSettings.defaultInterfaceOrientation = UIOrientation.AutoRotation;
        PlayerSettings.allowedAutorotateToPortrait = false;
        PlayerSettings.allowedAutorotateToPortraitUpsideDown = false;
        PlayerSettings.allowedAutorotateToLandscapeLeft = true;
        PlayerSettings.allowedAutorotateToLandscapeRight = true;
        EditorUserBuildSettings.androidBuildSubtarget = MobileTextureSubtarget.ASTC;
        EditorUserBuildSettings.buildAppBundle = false; // plain APK for sideloading
        EnsureAlwaysIncludedShaders();
        AssetDatabase.SaveAssets();
        Debug.Log("[PigAndroid] Android settings applied (IL2CPP, ARM64, API 26+, Internet required, landscape, ASTC).");
    }

    [MenuItem("Pig Royale/Android/Build APK", priority = 41)]
    public static void BuildApk()
    {
        ApplyAndroidSettings();
        PlayerSettings.Android.bundleVersionCode = Math.Max(1, PlayerSettings.Android.bundleVersionCode + 1);
        if (EditorUserBuildSettings.activeBuildTarget != BuildTarget.Android &&
            !EditorUserBuildSettings.SwitchActiveBuildTarget(BuildTargetGroup.Android, BuildTarget.Android))
        {
            Debug.LogError("[PigAndroid] Could not switch to Android. Is the Android Build Support module installed?");
            return;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(ApkPath));
        var opts = new BuildPlayerOptions
        {
            scenes = EditorBuildSettings.scenes.Where(s => s.enabled).Select(s => s.path).ToArray(),
            locationPathName = ApkPath,
            target = BuildTarget.Android,
            options = BuildOptions.None
        };
        BuildReport report = BuildPipeline.BuildPlayer(opts);
        if (report.summary.result == BuildResult.Succeeded)
        {
            Debug.Log($"[PigAndroid] APK built: {Path.GetFullPath(ApkPath)} ({report.summary.totalSize / (1024 * 1024)} MB, versionCode {PlayerSettings.Android.bundleVersionCode})");
            EditorUtility.RevealInFinder(ApkPath);
        }
        else Debug.LogError($"[PigAndroid] APK build failed: {report.summary.result} ({report.summary.totalErrors} errors)");
    }

    [MenuItem("Pig Royale/Android/Write StreamingAssets Manifest", priority = 42)]
    public static void WriteStreamingManifest()
    {
        string root = Path.Combine(Application.dataPath, "StreamingAssets");
        if (!Directory.Exists(root)) return;
        var sb = new StringBuilder();
        sb.Append("stamp=").Append(PlayerSettings.bundleVersion).Append('-').Append(DateTime.UtcNow.Ticks).Append('\n');
        int count = 0;
        foreach (string f in Directory.GetFiles(root, "*", SearchOption.AllDirectories).OrderBy(p => p, StringComparer.Ordinal))
        {
            string name = Path.GetFileName(f);
            if (name.EndsWith(".meta", StringComparison.OrdinalIgnoreCase) || name.StartsWith(".") ||
                name == PigStreamingAssets.ManifestName) continue;
            string rel = f.Substring(root.Length + 1).Replace('\\', '/');
            sb.Append(rel).Append('\t').Append(new FileInfo(f).Length).Append('\n');
            count++;
        }
        File.WriteAllText(Path.Combine(root, PigStreamingAssets.ManifestName), sb.ToString());
        Debug.Log($"[PigAndroid] StreamingAssets manifest written ({count} files).");
    }

    private static void EnsureAlwaysIncludedShaders()
    {
        var so = new SerializedObject(GraphicsSettings.GetGraphicsSettings());
        SerializedProperty list = so.FindProperty("m_AlwaysIncludedShaders");
        bool changed = false;
        foreach (string shaderName in BuiltInShadersByName)
        {
            Shader sh = Shader.Find(shaderName);
            if (sh == null) { Debug.LogWarning("[PigAndroid] Shader not found: " + shaderName); continue; }
            bool present = false;
            for (int i = 0; i < list.arraySize; i++)
                if (list.GetArrayElementAtIndex(i).objectReferenceValue == sh) { present = true; break; }
            if (present) continue;
            list.InsertArrayElementAtIndex(list.arraySize);
            list.GetArrayElementAtIndex(list.arraySize - 1).objectReferenceValue = sh;
            changed = true;
        }
        if (changed) { so.ApplyModifiedProperties(); Debug.Log("[PigAndroid] Added built-in shaders to Always Included."); }
    }
}
