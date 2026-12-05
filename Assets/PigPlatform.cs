using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using UnityEngine;
using UnityEngine.Networking;
using Debug = UnityEngine.Debug;

/// <summary>Platform facts in one place, so gameplay code never checks RuntimePlatform itself.</summary>
public static class PigPlatform
{
    public static bool IsAndroid => Application.platform == RuntimePlatform.Android;

    /// <summary>Live DLL patching only works on Mono desktop players (Android is IL2CPP, compiled ahead of time).</summary>
    public static bool SupportsDllPatching => !IsAndroid && Application.platform != RuntimePlatform.IPhonePlayer;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void ConfigureMobileRuntime()
    {
        if (!IsAndroid) return;
        Screen.orientation = ScreenOrientation.AutoRotation;
        Screen.autorotateToPortrait = false;
        Screen.autorotateToPortraitUpsideDown = false;
        Screen.autorotateToLandscapeLeft = true;
        Screen.autorotateToLandscapeRight = true;
        // Phones dim and lock after ~30 s without touches; keep the screen awake while the game is open.
        Screen.sleepTimeout = SleepTimeout.NeverSleep;
    }
}

/// <summary>
/// Explicit game / network protocol version. Both PC and Android send it in SYS_CONNECT and the host echoes it in
/// SYS_WELCOME, so builds with the same protocol can play together regardless of platform.
/// Bump NetProtocol whenever packets, RPCs, map generation or chest ordering change.
/// </summary>
public static class PigVersion
{
    public const int NetProtocol = 1;
    public const string FieldKey = "i:proto";
    public const string RejectPrefix = "VERSION:";

    public static string GameVersion => MainMenu.GAME_VERSION;

    public static int Parse(Dictionary<string, string> fields)
    {
        if (fields != null && fields.TryGetValue(FieldKey, out string s) && int.TryParse(s, out int v)) return v;
        return 0; // builds from before the version check
    }

    public static string MismatchMessage(int otherProto)
    {
        bool weAreOlder = otherProto > NetProtocol;
        string fix = weAreOlder
            ? (PigPlatform.IsAndroid ? "Get the latest APK." : "Update your game.")
            : "The host needs to update their game.";
        return $"UPDATE REQUIRED — version mismatch (you: {GameVersion} / net {NetProtocol}, other: net {(otherProto <= 0 ? "old" : otherProto.ToString())}). {fix}";
    }
}

/// <summary>
/// StreamingAssets access that works on every platform. On desktop and in the Editor, <see cref="Root"/> is
/// Application.streamingAssetsPath. On Android the folder lives inside the compressed APK, so on first launch
/// (and after every APK update) the files listed in the build-time manifest are copied to
/// persistentDataPath/StreamingAssetsCache with UnityWebRequest; afterwards all existing File/Directory code works
/// unchanged against <see cref="Root"/>. File names are identical, so skin ordering (synced by index) matches PC.
/// </summary>
public static class PigStreamingAssets
{
    public const string ManifestName = "streaming_manifest.txt";
    private const string StampName = ".extracted_stamp";

    private static string root;
    private static bool extractionStarted;
    private static readonly List<(UnityWebRequest req, string rel, long size)> pending = new List<(UnityWebRequest, string, long)>();
    private static string manifestStamp;

    // Not in the Editor: the Device Simulator reports Android but StreamingAssets is a normal folder there.
    public static bool NeedsExtraction => !Application.isEditor && Application.platform == RuntimePlatform.Android;

    /// <summary>Folder holding the StreamingAssets files as real files on disk.</summary>
    public static string Root
    {
        get
        {
            if (root == null)
                root = NeedsExtraction ? Path.Combine(Application.persistentDataPath, "StreamingAssetsCache") : Application.streamingAssetsPath;
            return root;
        }
    }

    // Start copying during the splash screen, then wait for it before the first scene loads.
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSplashScreen)]
    private static void BeginExtraction()
    {
        if (!NeedsExtraction || extractionStarted) return;
        extractionStarted = true;
        try
        {
            string _ = Root;
            string manifest = ReadApkText(ManifestName);
            if (string.IsNullOrEmpty(manifest))
            {
                Debug.LogError("[PigAssets] streaming_manifest.txt missing from the APK — pigs and models will not load. Rebuild with Pig Royale > Android > Build APK.");
                return;
            }

            var files = new List<(string rel, long size)>();
            foreach (string raw in manifest.Split('\n'))
            {
                string line = raw.Trim('\r', ' ');
                if (line.Length == 0) continue;
                if (line.StartsWith("stamp=")) { manifestStamp = line.Substring(6); continue; }
                int tab = line.LastIndexOf('\t');
                if (tab <= 0) continue;
                long.TryParse(line.Substring(tab + 1), out long size);
                files.Add((line.Substring(0, tab), size));
            }

            string stampPath = Path.Combine(Root, StampName);
            bool stampMatches = File.Exists(stampPath) && File.ReadAllText(stampPath) == manifestStamp;
            Directory.CreateDirectory(Root);

            foreach (var f in files)
            {
                string dest = Path.Combine(Root, f.rel);
                if (stampMatches && File.Exists(dest) && new FileInfo(dest).Length == f.size) continue;
                Directory.CreateDirectory(Path.GetDirectoryName(dest));
                var req = new UnityWebRequest(ApkUrl(f.rel), UnityWebRequest.kHttpVerbGET);
                req.downloadHandler = new DownloadHandlerFile(dest) { removeFileOnAbort = true };
                req.SendWebRequest();
                pending.Add((req, f.rel, f.size));
            }
            Debug.Log($"[PigAssets] {files.Count} StreamingAssets files, {pending.Count} to copy into {Root}");
        }
        catch (Exception ex)
        {
            Debug.LogError("[PigAssets] extraction setup failed: " + ex);
        }
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void FinishExtraction()
    {
        if (!NeedsExtraction) return;
        BeginExtraction();
        if (pending.Count == 0) return;

        // Requests run on Unity's worker threads; waiting here only blocks the first scene (once per APK install).
        var sw = Stopwatch.StartNew();
        bool allOk = true;
        foreach (var p in pending)
        {
            while (!p.req.isDone && sw.Elapsed.TotalSeconds < 180) System.Threading.Thread.Sleep(5);
            if (!p.req.isDone || p.req.result != UnityWebRequest.Result.Success)
            {
                allOk = false;
                Debug.LogError($"[PigAssets] copy failed: {p.rel} ({(p.req.isDone ? p.req.error : "timeout")})");
                if (!p.req.isDone) p.req.Abort();
            }
            p.req.Dispose();
        }
        pending.Clear();
        if (allOk && manifestStamp != null)
        {
            try { File.WriteAllText(Path.Combine(Root, StampName), manifestStamp); } catch {}
        }
        Debug.Log($"[PigAssets] StreamingAssets copied in {sw.Elapsed.TotalSeconds:F1}s (ok={allOk})");
    }

    private static string ApkUrl(string rel) => Application.streamingAssetsPath + "/" + rel.Replace('\\', '/');

    private static string ReadApkText(string rel)
    {
        using (var req = UnityWebRequest.Get(ApkUrl(rel)))
        {
            req.SendWebRequest();
            var sw = Stopwatch.StartNew();
            while (!req.isDone && sw.Elapsed.TotalSeconds < 10) System.Threading.Thread.Sleep(2);
            return req.isDone && req.result == UnityWebRequest.Result.Success ? req.downloadHandler.text : null;
        }
    }
}

/// <summary>Phones only: shrinks very large textures decoded at runtime from GLB files (they cannot use ASTC).</summary>
public static class PigMobileTextures
{
    public static Texture2D LimitSize(Texture2D src, int max, bool mips)
    {
        if (!PigPlatform.IsAndroid || src == null || Mathf.Max(src.width, src.height) <= max) return src;
        float k = max / (float)Mathf.Max(src.width, src.height);
        int w = Mathf.Max(1, Mathf.RoundToInt(src.width * k)), h = Mathf.Max(1, Mathf.RoundToInt(src.height * k));
        RenderTexture rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
        RenderTexture prev = RenderTexture.active;
        try
        {
            Graphics.Blit(src, rt);
            RenderTexture.active = rt;
            var dst = new Texture2D(w, h, TextureFormat.RGBA32, mips) { name = src.name };
            dst.ReadPixels(new Rect(0, 0, w, h), 0, 0, mips);
            dst.Apply(mips);
            UnityEngine.Object.Destroy(src);
            return dst;
        }
        catch (Exception ex)
        {
            Debug.LogWarning("[PigAssets] texture downscale failed: " + ex.Message);
            return src;
        }
        finally
        {
            RenderTexture.active = prev;
            RenderTexture.ReleaseTemporary(rt);
        }
    }
}
