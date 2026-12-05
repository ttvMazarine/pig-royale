#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using UnityEditor;
using UnityEditor.Build.Player;
using UnityEditor.Build.Reporting;
using UnityEngine;

[InitializeOnLoad]
public static class PigRoyaleBuilder
{
    private static readonly string[] Scenes = new[] { "Assets/Scenes/SampleScene.unity" };

    private static double lastCheckTime = 0;
    private static DateTime lastKnownScriptWriteUtc = DateTime.MinValue;
    private static DateTime lastKnownAssetWriteUtc = DateTime.MinValue;

    // While paused, script saves still compile in the Editor but nothing is published to the builds automatically
    // (the "Publish Instant Patch" menu item still works). Paused unless turned off, so work in progress never ships.
    private const string AutoPublishPausedKey = "PigRoyale.AutoPublishPaused";
    private const string AutoPublishPausedMenu = "Pig Royale/Pause Auto-Publish";
    private static bool AutoPublishPaused => !PigLiveUpdater.FeatureEnabled || EditorPrefs.GetBool(AutoPublishPausedKey, true);
    private static bool pausedNoticeShown;   // once per script reload

    [MenuItem(AutoPublishPausedMenu, priority = 2)]
    private static void ToggleAutoPublishPaused()
    {
        if (!PigLiveUpdater.FeatureEnabled) return;
        bool paused = !AutoPublishPaused;
        EditorPrefs.SetBool(AutoPublishPausedKey, paused);
        Debug.Log(paused
            ? "[PigRoyaleBuilder] Auto-publish PAUSED: script saves no longer go to the builds until you resume (or use Publish Instant Patch)."
            : "[PigRoyaleBuilder] Auto-publish RESUMED: the next compiled change is published to the builds.");
        if (!paused) AutoSyncInstantPatchOnReload();
    }

    [MenuItem(AutoPublishPausedMenu, true)]
    private static bool ToggleAutoPublishPausedValidate()
    {
        Menu.SetChecked(AutoPublishPausedMenu, AutoPublishPaused);
        return PigLiveUpdater.FeatureEnabled;
    }

    static PigRoyaleBuilder()
    {
        EditorApplication.playModeStateChanged -= OnPlayModeStateChanged;
        EditorApplication.playModeStateChanged += OnPlayModeStateChanged;
        EditorApplication.update -= PollScriptChangesInBackground;
        if (!PigLiveUpdater.FeatureEnabled) return;
        EditorApplication.update += PollScriptChangesInBackground;
        EditorApplication.delayCall += AutoSyncInstantPatchOnReload;
    }

    private static DateTime GetNewestAssetWriteTimeUtc(string assetsDir)
    {
        DateTime newest = DateTime.MinValue;
        string[] watchDirs = new[]
        {
            Path.Combine(assetsDir, "Models"),
            Path.Combine(assetsDir, "Abilities"),
            Path.Combine(assetsDir, "Resources", "Avatars"),
            Path.Combine(assetsDir, "StreamingAssets", "Models"),
            Path.Combine(assetsDir, "StreamingAssets", "Abilities"),
            Path.Combine(assetsDir, "StreamingAssets", "Avatars")
        };

        for (int i = 0; i < watchDirs.Length; i++)
        {
            if (!Directory.Exists(watchDirs[i])) continue;
            foreach (string f in Directory.GetFiles(watchDirs[i], "*.*", SearchOption.AllDirectories))
            {
                string ext = Path.GetExtension(f).ToLowerInvariant();
                if (ext != ".glb" && ext != ".fbx" && ext != ".png" && ext != ".jpg" && ext != ".webp") continue;
                DateTime wt = File.GetLastWriteTimeUtc(f);
                if (wt > newest) newest = wt;
            }
        }
        return newest;
    }

    private static void PollScriptChangesInBackground()
    {
        if (!PigLiveUpdater.FeatureEnabled) return;
        if (EditorApplication.isCompiling || EditorApplication.isUpdating || EditorApplication.isPlayingOrWillChangePlaymode) return;
        double now = EditorApplication.timeSinceStartup;
        if (now - lastCheckTime < 5.0) return;
        lastCheckTime = now;

        try
        {
            string projectRoot = Directory.GetCurrentDirectory();
            string assetsDir = Path.Combine(projectRoot, "Assets");
            if (!Directory.Exists(assetsDir)) return;

            DateTime newestScript = DateTime.MinValue;
            foreach (string f in Directory.GetFiles(assetsDir, "*.cs", SearchOption.TopDirectoryOnly))
            {
                DateTime wt = File.GetLastWriteTimeUtc(f);
                if (wt > newestScript) newestScript = wt;
            }
            string editorScriptsDir = Path.Combine(assetsDir, "Editor");
            if (Directory.Exists(editorScriptsDir))
            {
                foreach (string f in Directory.GetFiles(editorScriptsDir, "*.cs", SearchOption.TopDirectoryOnly))
                {
                    DateTime wt = File.GetLastWriteTimeUtc(f);
                    if (wt > newestScript) newestScript = wt;
                }
            }

            string editorScriptDll = Path.Combine(projectRoot, "Library", "ScriptAssemblies", "Assembly-CSharp.dll");
            DateTime dllTime = File.Exists(editorScriptDll) ? File.GetLastWriteTimeUtc(editorScriptDll) : DateTime.MinValue;

            if (newestScript > dllTime && newestScript != lastKnownScriptWriteUtc)
            {
                lastKnownScriptWriteUtc = newestScript;
                AssetDatabase.Refresh();
                return;
            }

            string liveDll = Path.Combine(projectRoot, "Builds", "LivePatch", "Assembly-CSharp.dll");
            string liveJson = Path.Combine(projectRoot, "Builds", "LivePatch", "live_patch.json");
            DateTime livePatchTime = File.Exists(liveJson) ? File.GetLastWriteTimeUtc(liveJson) : DateTime.MinValue;
            DateTime newestAsset = GetNewestAssetWriteTimeUtc(assetsDir);

            bool assetChanged = newestAsset > livePatchTime && newestAsset != lastKnownAssetWriteUtc;
            if (assetChanged)
            {
                lastKnownAssetWriteUtc = newestAsset;
            }

            if (File.Exists(editorScriptDll) && !AutoPublishPaused)
            {
                bool needsCompile = !File.Exists(liveDll) ||
                                    File.GetLastWriteTimeUtc(editorScriptDll) > File.GetLastWriteTimeUtc(liveDll) ||
                                    assetChanged;
                if (needsCompile)
                {
                    PublishInstantWindowsPatch(false);
                }
            }
        }
        catch {}
    }

    [UnityEditor.Callbacks.DidReloadScripts]
    private static void OnScriptsReloaded()
    {
        if (!PigLiveUpdater.FeatureEnabled) return;
        EditorApplication.delayCall += AutoSyncInstantPatchOnReload;
    }

    private static void AutoSyncInstantPatchOnReload()
    {
        if (!PigLiveUpdater.FeatureEnabled) return;
        if (EditorApplication.isCompiling || EditorApplication.isUpdating || EditorApplication.isPlayingOrWillChangePlaymode)
            return;
        if (AutoPublishPaused)
        {
            if (!pausedNoticeShown)
                Debug.Log("[PigRoyaleBuilder] Auto-publish is paused (Pig Royale > Pause Auto-Publish): script changes are not sent to the builds.");
            pausedNoticeShown = true;
            return;
        }

        try
        {
            string projectRoot = Directory.GetCurrentDirectory();
            string liveDll = Path.Combine(projectRoot, "Builds", "LivePatch", "Assembly-CSharp.dll");
            string editorScriptDll = Path.Combine(projectRoot, "Library", "ScriptAssemblies", "Assembly-CSharp.dll");
            if (File.Exists(editorScriptDll))
            {
                bool needsCompile = !File.Exists(liveDll) ||
                                    File.GetLastWriteTimeUtc(editorScriptDll) > File.GetLastWriteTimeUtc(liveDll);
                if (needsCompile)
                {
                    PublishInstantWindowsPatch(false);
                }
            }
        }
        catch (Exception ex)
        {
            Debug.LogWarning("[PigRoyaleBuilder] AutoSyncInstantPatchOnReload: " + ex.Message);
        }
    }

    private static void OnPlayModeStateChanged(PlayModeStateChange state)
    {
        if (state == PlayModeStateChange.ExitingEditMode || state == PlayModeStateChange.EnteredEditMode)
        {
            AutoSyncInstantPatchOnReload();
        }
    }

    private static void ConfigureCommonSettings()
    {
        PlayerSettings.runInBackground = true;
        PlayerSettings.resizableWindow = true;
        // Live patches & assets are fetched over plain HTTP from the host's built-in server (code updates are RSA-signed)
        PlayerSettings.insecureHttpOption = InsecureHttpOption.AlwaysAllowed;
        PlayerSettings.SetScriptingBackend(UnityEditor.Build.NamedBuildTarget.Standalone, ScriptingImplementation.Mono2x);
        PlayerSettings.SetManagedStrippingLevel(UnityEditor.Build.NamedBuildTarget.Standalone, ManagedStrippingLevel.Minimal);
        if (string.IsNullOrEmpty(PlayerSettings.macOS.microphoneUsageDescription))
        {
            PlayerSettings.macOS.microphoneUsageDescription = "Microphone access for Pig Royale multiplayer voice chat.";
        }
    }

    [MenuItem("Pig Royale/⚡ Publish Instant Patch (No Rebuild)", priority = 1)]
    public static void PublishInstantWindowsPatchMenu()
    {
        if (!PigLiveUpdater.FeatureEnabled) return;
        PublishInstantWindowsPatch(true);
    }

    private static void MirrorDirectoryAssetsAtomically(string srcDir, string dstDir)
    {
        if (string.IsNullOrEmpty(srcDir) || !Directory.Exists(srcDir) || string.IsNullOrEmpty(dstDir)) return;
        Directory.CreateDirectory(dstDir);

        HashSet<string> validRelPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (string file in Directory.GetFiles(srcDir, "*.*", SearchOption.AllDirectories))
        {
            string ext = Path.GetExtension(file).ToLowerInvariant();
            if (ext != ".glb" && ext != ".fbx" && ext != ".png" && ext != ".jpg" && ext != ".webp") continue;

            string rel = file.Substring(srcDir.Length).TrimStart('/', '\\').Replace('\\', '/');
            validRelPaths.Add(rel);
            string targetFile = Path.Combine(dstDir, rel);
            try
            {
                bool shouldCopy = !File.Exists(targetFile);
                if (!shouldCopy)
                {
                    FileInfo sFi = new FileInfo(file);
                    FileInfo tFi = new FileInfo(targetFile);
                    shouldCopy = sFi.Length != tFi.Length || sFi.LastWriteTimeUtc > tFi.LastWriteTimeUtc;
                }
                if (shouldCopy)
                {
                    PigLiveUpdater.AtomicCopyFile(file, targetFile);
                }
            }
            catch {}
        }

        // Remove any stale asset files in dstDir that were deleted/replaced in srcDir (e.g. old 67Pig.glb replaced by 67pig.fbx)
        try
        {
            foreach (string existingFile in Directory.GetFiles(dstDir, "*.*", SearchOption.AllDirectories))
            {
                string ext = Path.GetExtension(existingFile).ToLowerInvariant();
                if (ext != ".glb" && ext != ".fbx" && ext != ".png" && ext != ".jpg" && ext != ".webp") continue;

                string rel = existingFile.Substring(dstDir.Length).TrimStart('/', '\\').Replace('\\', '/');
                if (!validRelPaths.Contains(rel))
                {
                    try { File.Delete(existingFile); } catch {}
                    try { if (File.Exists(existingFile + ".meta")) File.Delete(existingFile + ".meta"); } catch {}
                }
            }
        }
        catch {}
    }

    /// <summary>
    /// Compiles ONLY the Standalone Assembly-CSharp.dll in ~1.2 seconds AND mirrors all new/modified 3D models & textures
    /// without running a full Unity build. Uses atomic unlink+move replacement so running builds never freeze!
    /// </summary>
    public static bool PublishInstantWindowsPatch(bool revealInFinder = false)
    {
        if (!PigLiveUpdater.FeatureEnabled) return false;
        if (EditorApplication.isPlaying)
        {
            Debug.LogWarning("[PigRoyaleBuilder] Exit Play Mode briefly to compile a new Standalone Instant Patch DLL.");
            return false;
        }

        var sw = System.Diagnostics.Stopwatch.StartNew();
        string projectRoot = Directory.GetCurrentDirectory();
        string livePatchDir = Path.Combine(projectRoot, "Builds", "LivePatch");
        string tempCompileDir = Path.Combine(projectRoot, "Temp", "PigInstantPatchCompile");
        Directory.CreateDirectory(livePatchDir);
        Directory.CreateDirectory(tempCompileDir);

        string compiledDll = Path.Combine(tempCompileDir, "Assembly-CSharp.dll");
        if (File.Exists(compiledDll))
        {
            try { File.Delete(compiledDll); } catch {}
        }

        ConfigureCommonSettings();

        ScriptCompilationSettings compileSettings = new ScriptCompilationSettings
        {
            group = BuildTargetGroup.Standalone,
            target = EditorUserBuildSettings.activeBuildTarget == BuildTarget.StandaloneOSX
                ? BuildTarget.StandaloneOSX
                : BuildTarget.StandaloneWindows64,
            options = ScriptCompilationOptions.None
        };

        Debug.Log("[PigRoyaleBuilder] ⚡ Compiling Standalone scripts + syncing assets (No Full Rebuild)...");
        ScriptCompilationResult result = PlayerBuildInterface.CompilePlayerScripts(compileSettings, tempCompileDir);

        if (!File.Exists(compiledDll))
        {
            Debug.LogError("[PigRoyaleBuilder] Instant Patch failed: Standalone Assembly-CSharp.dll was not produced.");
            return false;
        }

        string newHash = SyncBuiltDllAndManifest(compiledDll, true, revealInFinder);

        sw.Stop();
        string livePatchDll = Path.Combine(livePatchDir, "Assembly-CSharp.dll");
        Debug.Log($"[PigRoyaleBuilder] ⚡ INSTANT PATCH ({newHash}) + ASSETS PUBLISHED in {sw.Elapsed.TotalSeconds:F2}s! Both your Mac (.app) and Windows (.exe) builds + LivePatch are updated without a rebuild!");

        if (Application.isPlaying && PigLiveUpdater.Instance != null)
        {
            PigLiveUpdater.Instance.LoadLocalPatchState();
            PigLiveUpdater.Instance.BroadcastPatchInfoIfHost();
        }

        if (revealInFinder)
        {
            EditorUtility.RevealInFinder(livePatchDll);
        }

        return true;
    }

    // The private signing key lives outside the project so it is never copied into a build, zip or share.
    public static string SigningKeyPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".pigroyale", "patch_signing_key.private.txt");

    /// <summary>Signs DLL bytes with the developer key (RSA-SHA256). Returns "" if the key is missing.</summary>
    public static string SignPatchDll(byte[] dllBytes)
    {
        string keyPath = SigningKeyPath;
        if (!File.Exists(keyPath))
        {
            Debug.LogWarning("[PigRoyaleBuilder] Patch signing key not found at " + keyPath + " — players will refuse this code update.");
            return "";
        }
        try
        {
            Dictionary<string, byte[]> parts = new Dictionary<string, byte[]>(StringComparer.Ordinal);
            foreach (string line in File.ReadAllLines(keyPath))
            {
                int eq = line.IndexOf('=');
                if (eq > 0) parts[line.Substring(0, eq).Trim()] = Convert.FromBase64String(line.Substring(eq + 1).Trim());
            }
            RSAParameters prm = new RSAParameters
            {
                Modulus = parts["Modulus"], Exponent = parts["Exponent"], D = parts["D"],
                P = parts["P"], Q = parts["Q"], DP = parts["DP"], DQ = parts["DQ"], InverseQ = parts["InverseQ"]
            };
            using (RSA rsa = RSA.Create())
            {
                rsa.ImportParameters(prm);
                string sig = Convert.ToBase64String(rsa.SignData(dllBytes, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1));
                if (!PigPatchSignature.Verify(dllBytes, sig))
                {
                    Debug.LogError("[PigRoyaleBuilder] Signing key does not match the public key in PigPatchSignature.cs!");
                    return "";
                }
                return sig;
            }
        }
        catch (Exception ex)
        {
            Debug.LogError("[PigRoyaleBuilder] Failed to sign patch DLL: " + ex.Message);
            return "";
        }
    }

    /// <summary>Modifying files inside a .app breaks its code signature; re-sign ad hoc so macOS keeps launching it.</summary>
    private static void AdHocResignMacApp(string appPath)
    {
        if (Application.platform != RuntimePlatform.OSXEditor || !Directory.Exists(appPath)) return;
        try
        {
            var psi = new System.Diagnostics.ProcessStartInfo("/usr/bin/codesign", $"--force --deep --sign - \"{appPath}\"")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardError = true
            };
            using (var proc = System.Diagnostics.Process.Start(psi))
            {
                proc.WaitForExit(60000);
            }
        }
        catch (Exception ex)
        {
            Debug.LogWarning("[PigRoyaleBuilder] codesign of Mac build failed: " + ex.Message);
        }
    }

    public static string SyncBuiltDllAndManifest(string sourceDllPath, bool incrementVersion, bool rebuildZip = false)
    {
        if (!PigLiveUpdater.FeatureEnabled) return "";
        string projectRoot = Directory.GetCurrentDirectory();
        string assetsDir = Path.Combine(projectRoot, "Assets");
        string buildsDir = Path.Combine(projectRoot, "Builds");
        string livePatchDir = Path.Combine(buildsDir, "LivePatch");
        Directory.CreateDirectory(livePatchDir);

        if (!File.Exists(sourceDllPath)) return "";

        byte[] dllBytes = File.ReadAllBytes(sourceDllPath);
        string newHash = PigLiveUpdater.ComputeShortSha256(dllBytes);
        string newSignature = SignPatchDll(dllBytes);

        // 0. Sync any new/modified Models (.glb/.fbx/.png), Abilities (.glb/.fbx), and Avatars (.png) into StreamingAssets and all Builds!
        string streamingDir = Path.Combine(assetsDir, "StreamingAssets");
        Directory.CreateDirectory(streamingDir);
        MirrorDirectoryAssetsAtomically(Path.Combine(assetsDir, "Models"), Path.Combine(streamingDir, "Models"));
        MirrorDirectoryAssetsAtomically(Path.Combine(assetsDir, "Abilities"), Path.Combine(streamingDir, "Abilities"));
        MirrorDirectoryAssetsAtomically(Path.Combine(assetsDir, "Resources", "Avatars"), Path.Combine(streamingDir, "Avatars"));

        string liveStreamingDir = Path.Combine(livePatchDir, "StreamingAssets");
        MirrorDirectoryAssetsAtomically(streamingDir, liveStreamingDir);

        string winStreamingDir = Path.Combine(buildsDir, "Windows", "pih_Data", "StreamingAssets");
        if (Directory.Exists(Path.GetDirectoryName(winStreamingDir)))
        {
            MirrorDirectoryAssetsAtomically(streamingDir, winStreamingDir);
        }

        string macStreamingDir = Path.Combine(buildsDir, "Mac", "pih.app", "Contents", "Resources", "Data", "StreamingAssets");
        if (Directory.Exists(Path.GetDirectoryName(macStreamingDir)))
        {
            MirrorDirectoryAssetsAtomically(streamingDir, macStreamingDir);
        }

        // 1. Atomically write Builds/LivePatch/Assembly-CSharp.dll
        string livePatchDll = Path.Combine(livePatchDir, "Assembly-CSharp.dll");
        PigLiveUpdater.AtomicCopyFile(sourceDllPath, livePatchDll);

        // 2. Atomically update Builds/Windows/pih_Data/Managed/Assembly-CSharp.dll if present
        string winManagedDir = Path.Combine(buildsDir, "Windows", "pih_Data", "Managed");
        if (Directory.Exists(winManagedDir))
        {
            string winTarget = Path.Combine(winManagedDir, "Assembly-CSharp.dll");
            PigLiveUpdater.AtomicCopyFile(sourceDllPath, winTarget);
        }

        // 3. Atomically update Builds/Mac/pih.app/Contents/Resources/Data/Managed/Assembly-CSharp.dll if present
        // (Using AtomicCopyFile unlinks the old file first so a currently running pih.app never has its mmap inode corrupted!)
        string macManagedDir = Path.Combine(buildsDir, "Mac", "pih.app", "Contents", "Resources", "Data", "Managed");
        if (Directory.Exists(macManagedDir))
        {
            string macTarget = Path.Combine(macManagedDir, "Assembly-CSharp.dll");
            PigLiveUpdater.AtomicCopyFile(sourceDllPath, macTarget);
        }

        // 4. Load and update live_patch.json (including full assets manifest!) across Assets/StreamingAssets, LivePatch, Windows, and Mac
        string streamingJsonPath = Path.Combine(streamingDir, "live_patch.json");

        PigLivePatchConfig cfg = new PigLivePatchConfig();
        if (File.Exists(streamingJsonPath))
        {
            try
            {
                cfg = JsonUtility.FromJson<PigLivePatchConfig>(File.ReadAllText(streamingJsonPath)) ?? new PigLivePatchConfig();
            }
            catch {}
        }

        List<PigLiveAssetEntry> assetsManifest = PigLiveUpdater.BuildLocalStreamingAssetsManifest(streamingDir);

        if (incrementVersion && (!string.Equals(cfg.dllHash, newHash, StringComparison.OrdinalIgnoreCase) || (cfg.assets == null || cfg.assets.Count != assetsManifest.Count)))
        {
            cfg.patchVersion += 1;
        }
        cfg.buildTimestamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
        cfg.dllHash = newHash;
        cfg.dllSignature = newSignature;
        cfg.assets = assetsManifest;

        byte[] jsonBytes = System.Text.Encoding.UTF8.GetBytes(JsonUtility.ToJson(cfg, true));
        PigLiveUpdater.AtomicWriteAllBytes(streamingJsonPath, jsonBytes);
        PigLiveUpdater.AtomicWriteAllBytes(Path.Combine(livePatchDir, "live_patch.json"), jsonBytes);

        if (Directory.Exists(winStreamingDir))
        {
            PigLiveUpdater.AtomicWriteAllBytes(Path.Combine(winStreamingDir, "live_patch.json"), jsonBytes);
        }

        if (Directory.Exists(macStreamingDir))
        {
            PigLiveUpdater.AtomicWriteAllBytes(Path.Combine(macStreamingDir, "live_patch.json"), jsonBytes);
        }
        AdHocResignMacApp(Path.Combine(buildsDir, "Mac", "pih.app"));

        // 5. Refresh PigRoyale_Windows_x64.zip when explicitly publishing or building
        if (rebuildZip)
        {
            string winBuildDir = Path.Combine(buildsDir, "Windows");
            string zipPath = Path.Combine(buildsDir, "PigRoyale_Windows_x64.zip");
            if (Directory.Exists(winBuildDir) && File.Exists(Path.Combine(winBuildDir, "pih.exe")))
            {
                try
                {
                    if (File.Exists(zipPath)) File.Delete(zipPath);
                    ZipFile.CreateFromDirectory(winBuildDir, zipPath);
                }
                catch {}
            }
        }

        return newHash;
    }

    [MenuItem("Pig Royale/Build Mac App (.app)", priority = 10)]
    public static void BuildMacApp()
    {
        string projectRoot = Directory.GetCurrentDirectory();
        string buildsDir = Path.Combine(projectRoot, "Builds");
        string macBuildDir = Path.Combine(buildsDir, "Mac");
        Directory.CreateDirectory(macBuildDir);

        string appPath = Path.Combine(macBuildDir, "pih.app");
        ConfigureCommonSettings();

        BuildPlayerOptions opts = new BuildPlayerOptions
        {
            scenes = Scenes,
            locationPathName = appPath,
            targetGroup = BuildTargetGroup.Standalone,
            target = BuildTarget.StandaloneOSX,
            options = BuildOptions.None
        };

        Debug.Log("[PigRoyaleBuilder] Starting macOS build to: " + appPath);
        BuildReport report = BuildPipeline.BuildPlayer(opts);
        BuildSummary summary = report.summary;

        if (summary.result == BuildResult.Succeeded)
        {
            string macDll = Path.Combine(appPath, "Contents", "Resources", "Data", "Managed", "Assembly-CSharp.dll");
            SyncBuiltDllAndManifest(macDll, false);

            Debug.Log($"[PigRoyaleBuilder] Mac App build SUCCEEDED in {summary.totalTime.TotalSeconds:F1}s! Output: {appPath}");
            EditorUtility.RevealInFinder(appPath);
        }
        else
        {
            Debug.LogError($"[PigRoyaleBuilder] Mac build failed with {summary.totalErrors} errors.");
        }
    }

    [MenuItem("Pig Royale/Build Windows PC (.exe)", priority = 20)]
    public static void BuildWindowsExe()
    {
        string projectRoot = Directory.GetCurrentDirectory();
        string buildsDir = Path.Combine(projectRoot, "Builds");
        string winBuildDir = Path.Combine(buildsDir, "Windows");
        Directory.CreateDirectory(winBuildDir);

        string exePath = Path.Combine(winBuildDir, "pih.exe");
        ConfigureCommonSettings();

        BuildPlayerOptions opts = new BuildPlayerOptions
        {
            scenes = Scenes,
            locationPathName = exePath,
            targetGroup = BuildTargetGroup.Standalone,
            target = BuildTarget.StandaloneWindows64,
            options = BuildOptions.None
        };

        Debug.Log("[PigRoyaleBuilder] Starting Windows build to: " + exePath);
        BuildReport report = BuildPipeline.BuildPlayer(opts);
        BuildSummary summary = report.summary;

        if (summary.result == BuildResult.Succeeded)
        {
            string builtDll = Path.Combine(winBuildDir, "pih_Data", "Managed", "Assembly-CSharp.dll");
            SyncBuiltDllAndManifest(builtDll, false);

            string zipPath = Path.Combine(buildsDir, "PigRoyale_Windows_x64.zip");
            try
            {
                if (File.Exists(zipPath)) File.Delete(zipPath);
                ZipFile.CreateFromDirectory(winBuildDir, zipPath);
                Debug.Log($"[PigRoyaleBuilder] Packaged complete Windows zip at: {zipPath}");
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[PigRoyaleBuilder] Could not create zip automatically: " + ex.Message);
            }

            Debug.Log($"[PigRoyaleBuilder] Windows build SUCCEEDED in {summary.totalTime.TotalSeconds:F1}s! Output: {exePath}");
            EditorUtility.RevealInFinder(exePath);
        }
        else
        {
            Debug.LogError($"[PigRoyaleBuilder] Windows build failed with {summary.totalErrors} errors.");
        }
    }

    [MenuItem("Pig Royale/Build Both (Mac + Windows)", priority = 30)]
    public static void BuildBoth()
    {
        BuildMacApp();
        BuildWindowsExe();
    }
}
#endif
