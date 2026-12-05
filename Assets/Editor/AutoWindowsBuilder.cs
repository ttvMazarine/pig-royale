#if UNITY_EDITOR
using System;
using System.IO;
using System.IO.Compression;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

/// <summary>
/// Builds Windows + Mac and writes Builds/build_status.txt / mac_build_status.txt.
/// Previously this ran automatically on every editor load whenever a status file was missing (kicking off a
/// multi-minute build and overriding player settings unexpectedly); it now only runs from the menu.
/// </summary>
public static class AutoWindowsBuilder
{
    [MenuItem("Pig Royale/Build Both + Write Status Files", priority = 31)]
    private static void RunBuildsFromMenu()
    {
        string buildsDir = Path.Combine(Directory.GetCurrentDirectory(), "Builds");
        try { File.Delete(Path.Combine(buildsDir, "build_status.txt")); } catch {}
        try { File.Delete(Path.Combine(buildsDir, "mac_build_status.txt")); } catch {}
        RunBuildsOnce();
    }

    private static void RunBuildsOnce()
    {
        string projectRoot = Directory.GetCurrentDirectory();
        string buildsDir = Path.Combine(projectRoot, "Builds");
        string winBuildDir = Path.Combine(buildsDir, "Windows");
        string macBuildDir = Path.Combine(buildsDir, "Mac");
        string winStatusFile = Path.Combine(buildsDir, "build_status.txt");
        string macStatusFile = Path.Combine(buildsDir, "mac_build_status.txt");

        PlayerSettings.SetScriptingBackend(UnityEditor.Build.NamedBuildTarget.Standalone, ScriptingImplementation.Mono2x);
        PlayerSettings.SetManagedStrippingLevel(UnityEditor.Build.NamedBuildTarget.Standalone, ManagedStrippingLevel.Minimal);
        PlayerSettings.insecureHttpOption = InsecureHttpOption.AlwaysAllowed;
        if (string.IsNullOrEmpty(PlayerSettings.macOS.microphoneUsageDescription))
        {
            PlayerSettings.macOS.microphoneUsageDescription = "Microphone access for Pig Royale multiplayer voice chat.";
        }

        // 1. Build Windows if build_status.txt does not exist
        if (!File.Exists(winStatusFile))
        {
            try
            {
                Directory.CreateDirectory(winBuildDir);
                File.WriteAllText(winStatusFile, "STARTING_BUILD\n");

                string exePath = Path.Combine(winBuildDir, "pih.exe");
                BuildPlayerOptions opts = new BuildPlayerOptions
                {
                    scenes = new[] { "Assets/Scenes/SampleScene.unity" },
                    locationPathName = exePath,
                    targetGroup = BuildTargetGroup.Standalone,
                    target = BuildTarget.StandaloneWindows64,
                    options = BuildOptions.None
                };

                Debug.Log("[AutoWindowsBuilder] Starting Windows x86_64 build to: " + exePath);
                BuildReport report = BuildPipeline.BuildPlayer(opts);
                BuildSummary summary = report.summary;

                string log = $"RESULT: {summary.result}\n" +
                             $"OUTPUT: {summary.outputPath}\n" +
                             $"SIZE: {summary.totalSize}\n" +
                             $"TIME_SEC: {summary.totalTime.TotalSeconds:F2}\n" +
                             $"ERRORS: {summary.totalErrors}\n" +
                             $"WARNINGS: {summary.totalWarnings}\n";

                if (summary.result == BuildResult.Succeeded)
                {
                    string builtDll = Path.Combine(winBuildDir, "pih_Data", "Managed", "Assembly-CSharp.dll");
                    string hash = PigRoyaleBuilder.SyncBuiltDllAndManifest(builtDll, false);
                    log += $"LIVE_PATCH_HASH: {hash}\n";

                    string zipPath = Path.Combine(buildsDir, "PigRoyale_Windows_x64.zip");
                    try
                    {
                        if (File.Exists(zipPath)) File.Delete(zipPath);
                        ZipFile.CreateFromDirectory(winBuildDir, zipPath);
                        log += $"ZIPPED_TO: {zipPath}\n";
                    }
                    catch (Exception zipEx)
                    {
                        log += $"ZIP_WARN: {zipEx.Message}\n";
                    }
                }

                File.WriteAllText(winStatusFile, log);
                Debug.Log("[AutoWindowsBuilder] Windows build finished:\n" + log);
            }
            catch (Exception ex)
            {
                File.WriteAllText(winStatusFile, "EXCEPTION: " + ex.ToString());
                Debug.LogError("[AutoWindowsBuilder] Windows Exception: " + ex);
            }
        }

        // 2. Build Mac (.app) if mac_build_status.txt does not exist
        if (!File.Exists(macStatusFile))
        {
            try
            {
                Directory.CreateDirectory(macBuildDir);
                File.WriteAllText(macStatusFile, "STARTING_MAC_BUILD\n");

                string appPath = Path.Combine(macBuildDir, "pih.app");
                BuildPlayerOptions macOpts = new BuildPlayerOptions
                {
                    scenes = new[] { "Assets/Scenes/SampleScene.unity" },
                    locationPathName = appPath,
                    targetGroup = BuildTargetGroup.Standalone,
                    target = BuildTarget.StandaloneOSX,
                    options = BuildOptions.None
                };

                Debug.Log("[AutoWindowsBuilder] Starting macOS (.app) build to: " + appPath);
                BuildReport macReport = BuildPipeline.BuildPlayer(macOpts);
                BuildSummary macSummary = macReport.summary;

                string macLog = $"RESULT: {macSummary.result}\n" +
                                $"OUTPUT: {macSummary.outputPath}\n" +
                                $"SIZE: {macSummary.totalSize}\n" +
                                $"TIME_SEC: {macSummary.totalTime.TotalSeconds:F2}\n" +
                                $"ERRORS: {macSummary.totalErrors}\n" +
                                $"WARNINGS: {macSummary.totalWarnings}\n";

                if (macSummary.result == BuildResult.Succeeded)
                {
                    string macBuiltDll = Path.Combine(appPath, "Contents", "Resources", "Data", "Managed", "Assembly-CSharp.dll");
                    string hash = PigRoyaleBuilder.SyncBuiltDllAndManifest(macBuiltDll, false);
                    macLog += $"LIVE_PATCH_HASH: {hash}\n";
                }

                File.WriteAllText(macStatusFile, macLog);
                Debug.Log("[AutoWindowsBuilder] Mac build finished:\n" + macLog);
            }
            catch (Exception ex)
            {
                File.WriteAllText(macStatusFile, "EXCEPTION: " + ex.ToString());
                Debug.LogError("[AutoWindowsBuilder] Mac Exception: " + ex);
            }
        }
    }
}
#endif
