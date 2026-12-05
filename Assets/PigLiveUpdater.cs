using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Networking;
using Debug = UnityEngine.Debug;

[Serializable]
public class PigLiveAssetEntry
{
    public string relativePath = "";
    public string hash = "";
    public long size = 0;
}

[Serializable]
public class PigLivePatchConfig
{
    public int patchVersion = 6;
    public string buildTimestamp = "2026-10-15 13:55:00";
    public string dllHash = "";
    public string dllSignature = ""; // Base64 RSA-SHA256 signature of the DLL bytes (made with the developer's private key)
    public string updateManifestUrl = "";
    public string dllUrl = "";
    public string announcementBanner = "⚡ LIVE AUTO-UPDATER & DIRECT IP READY — Mac & Windows Sync Active!";

    // Live asset manifest so new/modified 3D models (.glb/.fbx) and textures (.png) sync without making a new build!
    public List<PigLiveAssetEntry> assets = new List<PigLiveAssetEntry>();

    // Zero-restart live gameplay tuning overrides
    public float moveSpeedMultiplier = 1.0f;
    public float tackleDamageMultiplier = 1.0f;
    public float tackleCooldownMultiplier = 1.0f;
    public float abilityCooldownMultiplier = 1.0f;
    public float jumpForceMultiplier = 1.0f;
    public float gravityMultiplier = 1.0f;
}

/// <summary>
/// Pig Royale Cross-Platform Live Auto-Updater & Cloud Patch Server (Mac .app & Windows .exe).
/// Allows you to send the game build ONLY ONCE to friends.
/// Subsequent code and asset updates (.glb, .fbx, .png) are delivered automatically via:
///   1) Built-In Cloud Patch HTTP URL (http://<Your_IP>:20080/live_patch.json)
///   2) Direct IP & Alteruna P2P Room Sync
///   3) Local Sibling LivePatch Sync (instant update from Unity Editor without rebuilding)
/// </summary>
public class PigLiveUpdater : MonoBehaviour
{
    // Temporary release switch: disable update UI, servers, downloads, RPCs and code installation together.
    // Keep the implementation for a future deliberate re-enable.
    // Desktop-only even if re-enabled: Android (IL2CPP) cannot load a new Assembly-CSharp.dll.
    private const bool LiveUpdatesSwitch = false;
    public static bool FeatureEnabled => LiveUpdatesSwitch && PigPlatform.SupportsDllPatching;
    public static PigLiveUpdater Instance { get; private set; }

    public const int CLOUD_PATCH_HTTP_PORT = 20080;

    public PigLivePatchConfig currentConfig = new PigLivePatchConfig();
    public string localDllHash = "EDITOR";
    public string hostWindowsDllHash = "";
    public string hostDllSignature = "";
    public byte[] hostRawDllBytes = null;
    public byte[] hostCompressedWindowsDll = null;
    private string cachedHostDllPath = "";
    private DateTime cachedHostDllWriteUtc = DateTime.MinValue;
    private long cachedHostDllLength = -1;

    public string syncStatus = "Up to Date";
    public bool isDownloadingPatch = false;
    public float downloadProgress = 0f;
    public bool showUpdaterModal = false;
    private string customUrlInput = "";
    private float copyCloudUrlFeedbackTimer = 0f;

    // Built-in HTTP Cloud Patch Server (serves /live_patch.json, /Assembly-CSharp.dll, and /StreamingAssets/* on port 20080)
    private TcpListener httpPatchServer;
    private Thread httpPatchThread;
    private volatile bool httpServerRunning = false;
    public bool isHttpPatchServerActive = false;

    // Chunk reassembly buffer for P2P DLL transfer
    private string incomingDllHash = "";
    private int incomingTotalChunks = 0;
    private Dictionary<int, string> incomingChunks = new Dictionary<int, string>();
    private bool rpcRegistered = false;

    private const int CHUNK_STRING_LEN = 600; // Base64 chars per packet; re-encoded by the transport (~800 bytes) so it stays well under UDP/Relay MTU

    private static readonly string[] AllowedAssetFolders = { "Models/", "Abilities/", "Avatars/" };
    private static readonly string[] AllowedAssetExtensions = { ".glb", ".fbx", ".png", ".jpg", ".webp" };

    /// <summary>
    /// Validates a relative asset path coming from the network or an HTTP request:
    /// must be under Models/, Abilities/ or Avatars/, use an allowed extension, and never escape its root.
    /// </summary>
    public static bool TryNormalizeAssetRelativePath(string raw, out string cleanRel)
    {
        cleanRel = "";
        if (string.IsNullOrEmpty(raw)) return false;
        string rel = raw.Replace('\\', '/').TrimStart('/');
        if (rel.Length == 0 || rel.Contains("..") || rel.Contains(":") || rel.Contains("~") || Path.IsPathRooted(rel)) return false;
        bool folderOk = false;
        for (int i = 0; i < AllowedAssetFolders.Length; i++)
        {
            if (rel.StartsWith(AllowedAssetFolders[i], StringComparison.OrdinalIgnoreCase)) { folderOk = true; break; }
        }
        if (!folderOk) return false;
        string ext = Path.GetExtension(rel).ToLowerInvariant();
        if (Array.IndexOf(AllowedAssetExtensions, ext) < 0) return false;
        cleanRel = rel;
        return true;
    }

    private static bool IsPathInsideRoot(string root, string candidate)
    {
        try
        {
            string fullRoot = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            string fullCand = Path.GetFullPath(candidate);
            return fullCand.StartsWith(fullRoot, StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Writes bytes to a temporary file first, unlinks (deletes) the destination file so any running macOS process with
    /// an active mmap on the old inode is NEVER corrupted or frozen, and atomically moves the new file into place.
    /// </summary>
    public static void AtomicWriteAllBytes(string targetPath, byte[] bytes)
    {
        if (string.IsNullOrEmpty(targetPath) || bytes == null) return;
        string dir = Path.GetDirectoryName(targetPath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        string tmpPath = targetPath + ".tmp_" + Guid.NewGuid().ToString("N").Substring(0, 8);
        File.WriteAllBytes(tmpPath, bytes);
        if (File.Exists(targetPath))
        {
            try { File.Delete(targetPath); } catch {}
        }
        File.Move(tmpPath, targetPath);
    }

    public static void AtomicCopyFile(string sourcePath, string targetPath)
    {
        if (string.IsNullOrEmpty(sourcePath) || !File.Exists(sourcePath) || string.IsNullOrEmpty(targetPath)) return;
        if (string.Equals(Path.GetFullPath(sourcePath), Path.GetFullPath(targetPath), StringComparison.OrdinalIgnoreCase)) return;
        byte[] bytes = File.ReadAllBytes(sourcePath);
        AtomicWriteAllBytes(targetPath, bytes);
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void AutoCreate()
    {
        if (!FeatureEnabled) return;
        Time.timeScale = 1.0f;
        if (Instance != null) return;
        GameObject go = new GameObject("PigLiveUpdater");
        DontDestroyOnLoad(go);
        Instance = go.AddComponent<PigLiveUpdater>();
    }

    private void Awake()
    {
        if (!FeatureEnabled)
        {
            showUpdaterModal = false; enabled = false;
            StopAllCoroutines(); StopBuiltInHttpPatchServer();
            return;
        }
        Time.timeScale = 1.0f;
        Application.runInBackground = true;

        if (Instance == null)
        {
            Instance = this;
            DontDestroyOnLoad(gameObject);
        }
        else if (Instance != this)
        {
            Destroy(gameObject);
            return;
        }

        LoadLocalPatchState();
        StartBuiltInHttpPatchServer();
    }

    private void Start()
    {
        if (!FeatureEnabled) return;
        TryRegisterAlterunaRpcs();

        // Automatically check remote cloud URL on startup if configured
        string urlToUse = GetEffectiveManifestUrl();
        if (!string.IsNullOrEmpty(urlToUse))
        {
            StartCoroutine(CheckRemoteUrlCoroutine(urlToUse, false));
        }
    }

    private void OnEnable()
    {
        if (!FeatureEnabled) { showUpdaterModal = false; enabled = false; StopAllCoroutines(); StopBuiltInHttpPatchServer(); }
    }
    private void OnDisable()
    {
        showUpdaterModal = false; StopAllCoroutines(); StopBuiltInHttpPatchServer();
        if (Instance == this) Instance = null;
    }

    private void OnDestroy()
    {
        if (Instance == this)
        {
            StopBuiltInHttpPatchServer();
        }
    }

    private void OnApplicationQuit()
    {
        StopBuiltInHttpPatchServer();
    }

    private void Update()
    {
        if (!FeatureEnabled) return;
        if (!rpcRegistered)
        {
            TryRegisterAlterunaRpcs();
        }

        // Toggle Live Updater overlay with F9 using InputSystem first (safe when activeInputHandler is InputSystem)
        bool f9Pressed = false;
        if (Keyboard.current != null && Keyboard.current.f9Key.wasPressedThisFrame)
        {
            f9Pressed = true;
        }
        else
        {
            try
            {
                if (Input.GetKeyDown(KeyCode.F9))
                {
                    f9Pressed = true;
                }
            }
            catch {}
        }

        if (f9Pressed)
        {
            showUpdaterModal = !showUpdaterModal;
        }
    }

    public void RepairAndReloadSceneState()
    {
        if (!FeatureEnabled) return;
        try
        {
            Time.timeScale = 1.0f;
            isDownloadingPatch = false;
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;

            PigGame.ClearModelAndTextureCaches();
            LoadLocalPatchState();

            if (PigGame.Instance != null)
            {
                PigGame.Instance.CleanupGameImmediate();
            }

            if (MainMenu.Instance != null)
            {
                MainMenu.Instance.RefreshSkinsAfterLiveUpdate();
                MainMenu.ReturnToMenu();
            }
            syncStatus = $"Scene & Assets Reloaded (v{currentConfig.patchVersion} • {localDllHash})";
        }
        catch (Exception ex)
        {
            syncStatus = "Repair note: " + ex.Message;
        }
    }

    #region Built-In HTTP Cloud Patch Server (Port 20080)

    public string GetHostCloudUpdateUrl()
    {
        string ip = "127.0.0.1";
        if (PigMultiplayerController.Instance != null)
        {
            ip = PigMultiplayerController.Instance.GetPrimaryShareIp();
        }
        return $"http://{ip}:{CLOUD_PATCH_HTTP_PORT}/live_patch.json";
    }

    public void StartBuiltInHttpPatchServer()
    {
        if (!FeatureEnabled) return;
        if (httpServerRunning) return;
        try
        {
            httpPatchServer = new TcpListener(IPAddress.Any, CLOUD_PATCH_HTTP_PORT);
            httpPatchServer.Server.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
            httpPatchServer.Start();
            httpServerRunning = true;
            isHttpPatchServerActive = true;

            httpPatchThread = new Thread(HttpPatchServerAcceptLoop)
            {
                IsBackground = true,
                Name = "PigCloudPatchHttpServer"
            };
            httpPatchThread.Start();
            Debug.Log($"[PigLiveUpdater] Cloud Patch HTTP Link active at: {GetHostCloudUpdateUrl()}");
        }
        catch (Exception ex)
        {
            isHttpPatchServerActive = false;
            Debug.LogWarning("[PigLiveUpdater] HTTP Patch Server bind note: " + ex.Message);
        }
    }

    public void StopBuiltInHttpPatchServer()
    {
        httpServerRunning = false;
        isHttpPatchServerActive = false;
        try { httpPatchServer?.Stop(); } catch {}
        httpPatchServer = null;
    }

    private void HttpPatchServerAcceptLoop()
    {
        while (httpServerRunning && httpPatchServer != null)
        {
            try
            {
                TcpClient client = httpPatchServer.AcceptTcpClient();
                if (!httpServerRunning)
                {
                    client.Close();
                    break;
                }
                ThreadPool.QueueUserWorkItem(_ => HandleHttpPatchClient(client));
            }
            catch
            {
                if (!httpServerRunning) break;
            }
        }
    }

    private string ResolveLocalAssetFileForHttp(string relativeAssetPath)
    {
        if (string.IsNullOrEmpty(relativeAssetPath)) return "";
        string unescaped;
        try { unescaped = Uri.UnescapeDataString(relativeAssetPath); } catch { return ""; }
        if (!TryNormalizeAssetRelativePath(unescaped, out string cleanRel)) return "";

        // Only ever serve live/streaming game assets (never arbitrary files from the game or user folders)
        string[] roots = new string[]
        {
            Path.Combine(Application.persistentDataPath, "LiveAssets"),
            PigStreamingAssets.Root
        };

        for (int i = 0; i < roots.Length; i++)
        {
            if (string.IsNullOrEmpty(roots[i])) continue;
            string cand = Path.Combine(roots[i], cleanRel);
            if (IsPathInsideRoot(roots[i], cand) && File.Exists(cand)) return cand;
        }
        return "";
    }

    private void HandleHttpPatchClient(TcpClient client)
    {
        try
        {
            client.NoDelay = true;
            client.ReceiveTimeout = 5000;
            client.SendTimeout = 15000;

            using (NetworkStream stream = client.GetStream())
            {
                byte[] reqBuf = new byte[2048];
                int read = stream.Read(reqBuf, 0, reqBuf.Length);
                if (read <= 0) return;

                string reqText = Encoding.UTF8.GetString(reqBuf, 0, read);
                string[] lines = reqText.Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries);
                if (lines.Length == 0) return;

                string firstLine = lines[0]; // e.g., "GET /live_patch.json?t=123 HTTP/1.1"
                string path = "/";
                int firstSpace = firstLine.IndexOf(' ');
                int httpIdx = firstLine.LastIndexOf(" HTTP/", StringComparison.OrdinalIgnoreCase);
                if (firstSpace >= 0 && httpIdx > firstSpace)
                {
                    path = firstLine.Substring(firstSpace + 1, httpIdx - (firstSpace + 1)).Trim();
                }
                else
                {
                    string[] parts = firstLine.Split(' ');
                    if (parts.Length >= 2) path = parts[1];
                }

                int qIdx = path.IndexOf('?');
                if (qIdx >= 0) path = path.Substring(0, qIdx);

                // Extract Host header so dllUrl matches the exact IP the friend used to reach us
                string hostHeader = "";
                for (int i = 1; i < lines.Length; i++)
                {
                    if (lines[i].StartsWith("Host:", StringComparison.OrdinalIgnoreCase))
                    {
                        hostHeader = lines[i].Substring(5).Trim();
                        break;
                    }
                }
                if (string.IsNullOrEmpty(hostHeader))
                {
                    string ip = PigMultiplayerController.Instance != null ? PigMultiplayerController.Instance.GetPrimaryShareIp() : "127.0.0.1";
                    hostHeader = $"{ip}:{CLOUD_PATCH_HTTP_PORT}";
                }

                if (path.EndsWith("Assembly-CSharp.dll", StringComparison.OrdinalIgnoreCase))
                {
                    Interlocked.Exchange(ref lastHttpDllServeTicks, DateTime.UtcNow.Ticks);
                    byte[] dllBytes = hostRawDllBytes;
                    if (dllBytes == null || dllBytes.Length == 0)
                    {
                        WriteHttpResponse(stream, "404 Not Found", "text/plain", Encoding.UTF8.GetBytes("DLL not prepared"));
                        return;
                    }
                    WriteHttpResponse(stream, "200 OK", "application/octet-stream", dllBytes);
                }
                else if (path.StartsWith("/StreamingAssets/", StringComparison.OrdinalIgnoreCase))
                {
                    string relAsset = path.Substring("/StreamingAssets/".Length);
                    string resolvedFile = ResolveLocalAssetFileForHttp(relAsset);
                    if (!string.IsNullOrEmpty(resolvedFile) && File.Exists(resolvedFile))
                    {
                        WriteHttpResponse(stream, "200 OK", "application/octet-stream", File.ReadAllBytes(resolvedFile));
                    }
                    else
                    {
                        WriteHttpResponse(stream, "404 Not Found", "text/plain", Encoding.UTF8.GetBytes("Asset not found"));
                    }
                }
                else if (path.EndsWith("landscape_forest__mountains.glb", StringComparison.OrdinalIgnoreCase))
                {
                    if (PigGame.HasFullLobbyLandscapeFile(out string glbPath) && File.Exists(glbPath))
                    {
                        byte[] glbBytes = File.ReadAllBytes(glbPath);
                        WriteHttpResponse(stream, "200 OK", "application/octet-stream", glbBytes);
                    }
                    else
                    {
                        WriteHttpResponse(stream, "404 Not Found", "text/plain", Encoding.UTF8.GetBytes("GLB not found"));
                    }
                }
                else
                {
                    // Serve live_patch.json manifest with dynamic dllUrl and full assets list pointing to this host
                    PigLivePatchConfig servedCfg = new PigLivePatchConfig
                    {
                        patchVersion = currentConfig.patchVersion,
                        buildTimestamp = currentConfig.buildTimestamp,
                        dllHash = !string.IsNullOrEmpty(hostWindowsDllHash) ? hostWindowsDllHash : localDllHash,
                        dllSignature = hostDllSignature ?? "",
                        updateManifestUrl = $"http://{hostHeader}/live_patch.json",
                        dllUrl = $"http://{hostHeader}/Assembly-CSharp.dll",
                        announcementBanner = currentConfig.announcementBanner,
                        assets = currentConfig.assets ?? new List<PigLiveAssetEntry>(),
                        moveSpeedMultiplier = currentConfig.moveSpeedMultiplier,
                        tackleDamageMultiplier = currentConfig.tackleDamageMultiplier,
                        tackleCooldownMultiplier = currentConfig.tackleCooldownMultiplier,
                        abilityCooldownMultiplier = currentConfig.abilityCooldownMultiplier,
                        jumpForceMultiplier = currentConfig.jumpForceMultiplier,
                        gravityMultiplier = currentConfig.gravityMultiplier
                    };
                    string json = JsonUtility.ToJson(servedCfg, true);
                    WriteHttpResponse(stream, "200 OK", "application/json; charset=utf-8", Encoding.UTF8.GetBytes(json));
                }
            }
        }
        catch {}
        finally
        {
            try { client?.Close(); } catch {}
        }
    }

    private static void WriteHttpResponse(NetworkStream stream, string status, string contentType, byte[] body)
    {
        if (body == null) body = Array.Empty<byte>();
        string header =
            $"HTTP/1.1 {status}\r\n" +
            $"Content-Type: {contentType}\r\n" +
            $"Content-Length: {body.Length}\r\n" +
            "Access-Control-Allow-Origin: *\r\n" +
            "Cache-Control: no-cache, no-store, must-revalidate\r\n" +
            "Connection: close\r\n\r\n";
        byte[] headerBytes = Encoding.ASCII.GetBytes(header);
        stream.Write(headerBytes, 0, headerBytes.Length);
        if (body.Length > 0)
        {
            stream.Write(body, 0, body.Length);
        }
        stream.Flush();
    }

    #endregion

    public void LoadLocalPatchState()
    {
        if (!FeatureEnabled) return;
        try
        {
            CleanupOldPatchArtifacts();

            string persistentJsonPath = Path.Combine(Application.persistentDataPath, "live_patch.json");
            string streamingJsonPath = Path.Combine(PigStreamingAssets.Root, "live_patch.json");

            PigLivePatchConfig streamingCfg = null;
            PigLivePatchConfig persistentCfg = null;

            if (File.Exists(streamingJsonPath))
            {
                streamingCfg = JsonUtility.FromJson<PigLivePatchConfig>(File.ReadAllText(streamingJsonPath));
            }
            if (File.Exists(persistentJsonPath))
            {
                persistentCfg = JsonUtility.FromJson<PigLivePatchConfig>(File.ReadAllText(persistentJsonPath));
            }

            if (persistentCfg != null && (streamingCfg == null || persistentCfg.patchVersion >= streamingCfg.patchVersion))
            {
                currentConfig = persistentCfg;
                if ((currentConfig.assets == null || currentConfig.assets.Count == 0) && streamingCfg != null && streamingCfg.assets != null)
                {
                    currentConfig.assets = streamingCfg.assets;
                }
            }
            else if (streamingCfg != null)
            {
                currentConfig = streamingCfg;
            }

            if (currentConfig.assets == null || currentConfig.assets.Count == 0)
            {
                currentConfig.assets = BuildLocalStreamingAssetsManifest();
            }

            string savedUrl = PlayerPrefs.GetString("PigRoyale_UpdateUrl", "");
            if (!string.IsNullOrEmpty(savedUrl))
            {
                customUrlInput = savedUrl;
            }
            else if (!string.IsNullOrEmpty(currentConfig.updateManifestUrl))
            {
                customUrlInput = currentConfig.updateManifestUrl;
            }
            else
            {
                customUrlInput = GetHostCloudUpdateUrl();
            }

            // Always compute localDllHash strictly from the currently running Managed/Assembly-CSharp.dll
            string managedDllPath = GetLocalManagedDllPath();
            if (!string.IsNullOrEmpty(managedDllPath) && File.Exists(managedDllPath))
            {
                byte[] dllBytes = File.ReadAllBytes(managedDllPath);
                localDllHash = ComputeShortSha256(dllBytes);
            }

            PrepareHostWindowsDllPayload();

            ApplyLiveConfig(currentConfig);
            syncStatus = $"v{currentConfig.patchVersion} Ready ({localDllHash})";
        }
        catch (Exception ex)
        {
            Debug.LogWarning("[PigLiveUpdater] LoadLocalPatchState warning: " + ex.Message);
        }
    }

    public static List<PigLiveAssetEntry> BuildLocalStreamingAssetsManifest(string rootStreamingDir = null)
    {
        List<PigLiveAssetEntry> list = new List<PigLiveAssetEntry>();
        try
        {
            string baseDir = !string.IsNullOrEmpty(rootStreamingDir) ? rootStreamingDir : PigStreamingAssets.Root;
            if (string.IsNullOrEmpty(baseDir) || !Directory.Exists(baseDir)) return list;

            string[] subDirs = new[] { "Models", "Abilities", "Avatars" };
            for (int s = 0; s < subDirs.Length; s++)
            {
                string dirPath = Path.Combine(baseDir, subDirs[s]);
                if (!Directory.Exists(dirPath)) continue;

                foreach (string file in Directory.GetFiles(dirPath, "*.*", SearchOption.AllDirectories))
                {
                    string ext = Path.GetExtension(file).ToLowerInvariant();
                    if (ext != ".glb" && ext != ".fbx" && ext != ".png" && ext != ".jpg" && ext != ".webp") continue;

                    string rel = file.Substring(baseDir.Length).TrimStart('/', '\\').Replace('\\', '/');
                    FileInfo fi = new FileInfo(file);
                    byte[] bytes = fi.Length <= 256 * 1024 ? File.ReadAllBytes(file) : null;
                    list.Add(new PigLiveAssetEntry
                    {
                        relativePath = rel,
                        hash = bytes != null ? ComputeShortSha256(bytes) : $"SZ_{fi.Length}",
                        size = fi.Length
                    });
                }
            }
        }
        catch {}
        return list;
    }

    private void CleanupOldPatchArtifacts()
    {
        try
        {
            // Clean up any duplicate ability GLB or replaced legacy models (67Pig.glb -> 67pig.fbx, base_basic_shaded.fbx -> angry pig.fbx)
            string[] staleModels = new string[] { "Celestial angel pig ability.glb", "67Pig.glb", "67Pig.glb.meta" };
            for (int i = 0; i < staleModels.Length; i++)
            {
                string s1 = Path.Combine(PigStreamingAssets.Root, "Models", staleModels[i]);
                if (File.Exists(s1)) File.Delete(s1);

                string s2 = Path.Combine(Application.persistentDataPath, "LiveAssets", "Models", staleModels[i]);
                if (File.Exists(s2)) File.Delete(s2);
            }

            string staleBaseFbx1 = Path.Combine(PigStreamingAssets.Root, "Abilities", "base_basic_shaded.fbx");
            if (File.Exists(staleBaseFbx1)) File.Delete(staleBaseFbx1);
            string staleBaseFbx2 = Path.Combine(Application.persistentDataPath, "LiveAssets", "Abilities", "base_basic_shaded.fbx");
            if (File.Exists(staleBaseFbx2)) File.Delete(staleBaseFbx2);
        }
        catch {}

        if (Application.isEditor) return;
        try
        {
            string gameRoot = GetStandaloneGameRoot();
            string batPath = Path.Combine(gameRoot, "pih_updater.bat");
            if (File.Exists(batPath)) File.Delete(batPath);

            string shPath = Path.Combine(gameRoot, "pih_updater.sh");
            if (File.Exists(shPath)) File.Delete(shPath);
        }
        catch {}
    }

    private string GetStandaloneManagedDir()
    {
        if (Application.platform == RuntimePlatform.OSXPlayer)
        {
            string osxManaged = Path.Combine(Application.dataPath, "Resources", "Data", "Managed");
            if (Directory.Exists(osxManaged)) return osxManaged;
        }
        return Path.Combine(Application.dataPath, "Managed");
    }

    private string GetStandaloneGameRoot()
    {
        if (Application.platform == RuntimePlatform.OSXPlayer)
        {
            string appBundle = Path.GetDirectoryName(Application.dataPath);
            return Path.GetDirectoryName(appBundle);
        }
        return Path.GetDirectoryName(Application.dataPath);
    }

    private string GetLocalManagedDllPath()
    {
        if (!Application.isEditor)
        {
            string managedDll = Path.Combine(GetStandaloneManagedDir(), "Assembly-CSharp.dll");
            if (File.Exists(managedDll)) return managedDll;
        }
        return GetEditorCompiledWindowsDllPath();
    }

    private string GetEditorCompiledWindowsDllPath()
    {
        string projectRoot = Path.GetDirectoryName(Application.dataPath);
        string livePatchDll = Path.Combine(projectRoot, "Builds", "LivePatch", "Assembly-CSharp.dll");
        string macBuildDll = Path.Combine(projectRoot, "Builds", "Mac", "pih.app", "Contents", "Resources", "Data", "Managed", "Assembly-CSharp.dll");
        string winBuildDll = Path.Combine(projectRoot, "Builds", "Windows", "pih_Data", "Managed", "Assembly-CSharp.dll");

        string bestPath = "";
        DateTime bestTime = DateTime.MinValue;

        string[] candidates = new[] { livePatchDll, macBuildDll, winBuildDll };
        for (int i = 0; i < candidates.Length; i++)
        {
            if (File.Exists(candidates[i]))
            {
                DateTime t = File.GetLastWriteTimeUtc(candidates[i]);
                if (t > bestTime)
                {
                    bestTime = t;
                    bestPath = candidates[i];
                }
            }
        }
        return bestPath;
    }

    public void PrepareHostWindowsDllPayload()
    {
        if (!FeatureEnabled) return;
        try
        {
            string dllPath = GetLocalManagedDllPath();

            if (Application.platform == RuntimePlatform.OSXPlayer)
            {
                try
                {
                    string macDir = GetStandaloneGameRoot();
                    string buildsDir = Path.GetDirectoryName(macDir);
                    string siblingLiveDll = Path.Combine(buildsDir, "LivePatch", "Assembly-CSharp.dll");
                    if (File.Exists(siblingLiveDll))
                    {
                        if (string.IsNullOrEmpty(dllPath) || !File.Exists(dllPath) ||
                            File.GetLastWriteTimeUtc(siblingLiveDll) > File.GetLastWriteTimeUtc(dllPath))
                        {
                            dllPath = siblingLiveDll;
                        }
                    }
                }
                catch {}
            }

            if (!string.IsNullOrEmpty(dllPath) && File.Exists(dllPath))
            {
                // Re-reading, hashing and gzipping a multi-MB DLL on the main thread is expensive: only redo it when the file changed
                FileInfo fi = new FileInfo(dllPath);
                bool unchanged = hostCompressedWindowsDll != null &&
                                 string.Equals(cachedHostDllPath, dllPath, StringComparison.Ordinal) &&
                                 cachedHostDllWriteUtc == fi.LastWriteTimeUtc &&
                                 cachedHostDllLength == fi.Length;
                if (!unchanged)
                {
                    byte[] rawBytes = File.ReadAllBytes(dllPath);
                    hostRawDllBytes = rawBytes;
                    hostWindowsDllHash = ComputeShortSha256(rawBytes);
                    hostCompressedWindowsDll = CompressGZip(rawBytes);
                    cachedHostDllPath = dllPath;
                    cachedHostDllWriteUtc = fi.LastWriteTimeUtc;
                    cachedHostDllLength = fi.Length;
                    hostDllSignature = FindSignatureForDll(rawBytes, hostWindowsDllHash);
                }
                if (Application.isEditor || string.IsNullOrEmpty(localDllHash))
                {
                    localDllHash = hostWindowsDllHash;
                }
                currentConfig.dllHash = hostWindowsDllHash;
                if (!string.IsNullOrEmpty(hostDllSignature)) currentConfig.dllSignature = hostDllSignature;
            }
        }
        catch (Exception ex)
        {
            Debug.LogWarning("[PigLiveUpdater] PrepareHostWindowsDllPayload warning: " + ex.Message);
        }
    }

    /// <summary>
    /// Finds a valid developer signature for the given DLL bytes in any known live_patch.json
    /// (current config, persistent, StreamingAssets, or the Builds/LivePatch folder next to the build/project).
    /// </summary>
    private string FindSignatureForDll(byte[] dllBytes, string dllHash)
    {
        List<string> candidates = new List<string>();
        if (currentConfig != null && !string.IsNullOrEmpty(currentConfig.dllSignature)) candidates.Add(currentConfig.dllSignature);

        List<string> jsonPaths = new List<string>
        {
            Path.Combine(Application.persistentDataPath, "live_patch.json"),
            Path.Combine(PigStreamingAssets.Root, "live_patch.json")
        };
        try
        {
            string root = Application.isEditor ? Path.GetDirectoryName(Application.dataPath) : Path.GetDirectoryName(GetStandaloneGameRoot());
            if (!string.IsNullOrEmpty(root))
            {
                jsonPaths.Add(Path.Combine(root, "Builds", "LivePatch", "live_patch.json"));
                jsonPaths.Add(Path.Combine(root, "LivePatch", "live_patch.json"));
            }
        }
        catch {}

        for (int i = 0; i < jsonPaths.Count; i++)
        {
            try
            {
                if (!File.Exists(jsonPaths[i])) continue;
                PigLivePatchConfig cfg = JsonUtility.FromJson<PigLivePatchConfig>(File.ReadAllText(jsonPaths[i]));
                if (cfg != null && !string.IsNullOrEmpty(cfg.dllSignature) &&
                    (string.IsNullOrEmpty(cfg.dllHash) || string.Equals(cfg.dllHash, dllHash, StringComparison.OrdinalIgnoreCase)))
                {
                    candidates.Add(cfg.dllSignature);
                }
            }
            catch {}
        }

        for (int i = 0; i < candidates.Count; i++)
        {
            if (PigPatchSignature.Verify(dllBytes, candidates[i])) return candidates[i];
        }
        return "";
    }

    private long lastHttpDllServeTicks = 0;
    private readonly HashSet<ushort> activeStreamingUsers = new HashSet<ushort>();

    public void TryRegisterAlterunaRpcs()
    {
        if (!FeatureEnabled) return;
        if (rpcRegistered) return;
        if (PigMultiplayerController.Instance == null) return;

        PigMultiplayerController.Instance.RegisterRpc("PR_PatchInfo", OnRpcPatchInfo);
        PigMultiplayerController.Instance.RegisterRpc("PR_RequestPatch", OnRpcRequestPatch);
        PigMultiplayerController.Instance.RegisterRpc("PR_PatchChunk", OnRpcPatchChunk);
        rpcRegistered = true;
    }

    /// <summary>
    /// Called by PigMultiplayerController when a client joins the Host's room.
    /// Sends compact PR_PatchInfo AND, if the client is on an older build and doesn't pull via HTTP within 1.2s,
    /// automatically streams P2P patch chunks over the active UDP/TCP game connection!
    /// </summary>
    private readonly Dictionary<ushort, float> lastJoinHandledTime = new Dictionary<ushort, float>();

    public void OnClientJoinedHost(ushort clientUser, string clientDllHash = "")
    {
        if (!FeatureEnabled) return;
        // Clients resend SYS_CONNECT until welcomed; only handle each join once every few seconds
        if (lastJoinHandledTime.TryGetValue(clientUser, out float lastT) && Time.realtimeSinceStartup - lastT < 4f) return;
        lastJoinHandledTime[clientUser] = Time.realtimeSinceStartup;

        BroadcastPatchInfoIfHost();
        if (PigMultiplayerController.Instance == null || !PigMultiplayerController.Instance.IsHost) return;
        StartCoroutine(EnsureClientReceivesPatchCoroutine(clientUser, clientDllHash));
    }

    private IEnumerator EnsureClientReceivesPatchCoroutine(ushort clientUser, string clientDllHash)
    {
        if (!FeatureEnabled) yield break;
        yield return new WaitForSecondsRealtime(0.35f);
        BroadcastPatchInfoIfHost();

        PrepareHostWindowsDllPayload();
        if (hostCompressedWindowsDll == null || hostCompressedWindowsDll.Length == 0 || string.IsNullOrEmpty(hostWindowsDllHash))
            yield break;

        // If the joining client already reported the exact same DLL hash in SYS_CONNECT, they are 100% up to date!
        if (!string.IsNullOrEmpty(clientDllHash) && string.Equals(clientDllHash, hostWindowsDllHash, StringComparison.OrdinalIgnoreCase))
        {
            syncStatus = $"Friend #{clientUser} is Up to Date (v{currentConfig.patchVersion})";
            yield break;
        }

        // Wait 1.1s to give fast LAN HTTP download (port 20080) a chance to start first
        yield return new WaitForSecondsRealtime(1.1f);

        long ticksSinceHttpDll = DateTime.UtcNow.Ticks - Interlocked.Read(ref lastHttpDllServeTicks);
        if (ticksSinceHttpDll <= TimeSpan.FromSeconds(2.5).Ticks)
        {
            syncStatus = $"Sent Fast HTTP Update to Friend #{clientUser} (v{currentConfig.patchVersion})";
            yield break;
        }

        // Client didn't reach HTTP port 20080 (e.g. older build, macOS firewall, or Playit.gg tunnel) -> push P2P chunks automatically!
        if (!activeStreamingUsers.Contains(clientUser) && !string.IsNullOrEmpty(hostDllSignature))
        {
            StartCoroutine(StreamPatchChunksToUser(clientUser, hostWindowsDllHash, hostCompressedWindowsDll, hostDllSignature));
        }
    }

    /// <summary>
    /// Called by PigMultiplayerController when the host creates/joins a room or when a friend joins the room.
    /// Automatically announces the Host's latest code hash & live config to all connected players.
    /// </summary>
    public void BroadcastPatchInfoIfHost()
    {
        if (!FeatureEnabled) return;
        TryRegisterAlterunaRpcs();
        if (PigMultiplayerController.Instance == null || !PigMultiplayerController.Instance.InRoom) return;
        if (!PigMultiplayerController.Instance.IsHost) return;

        PrepareHostWindowsDllPayload();

        try
        {
            // Keep UDP PR_PatchInfo packet compact (<350 bytes) by omitting the large assets list from the UDP datagram
            // so Playit.gg / macOS UDP MTU limits never drop PR_PatchInfo!
            PigLivePatchConfig compactCfg = new PigLivePatchConfig
            {
                patchVersion = currentConfig.patchVersion,
                buildTimestamp = currentConfig.buildTimestamp,
                dllHash = !string.IsNullOrEmpty(hostWindowsDllHash) ? hostWindowsDllHash : localDllHash,
                announcementBanner = currentConfig.announcementBanner,
                assets = new List<PigLiveAssetEntry>(),
                moveSpeedMultiplier = currentConfig.moveSpeedMultiplier,
                tackleDamageMultiplier = currentConfig.tackleDamageMultiplier,
                tackleCooldownMultiplier = currentConfig.tackleCooldownMultiplier,
                abilityCooldownMultiplier = currentConfig.abilityCooldownMultiplier,
                jumpForceMultiplier = currentConfig.jumpForceMultiplier,
                gravityMultiplier = currentConfig.gravityMultiplier
            };

            ProcedureParameters p = new ProcedureParameters();
            p.Set("ver", currentConfig.patchVersion);
            p.Set("hash", hostWindowsDllHash ?? "");
            p.Set("gzSize", hostCompressedWindowsDll != null ? hostCompressedWindowsDll.Length : 0);
            p.Set("cfg", JsonUtility.ToJson(compactCfg));
            p.Set("hostIp", PigMultiplayerController.Instance.GetPrimaryShareIp());
            PigMultiplayerController.Instance.InvokeRpc("PR_PatchInfo", (ushort)UserId.All, p);
            Debug.Log($"[PigLiveUpdater] Broadcasted Host Patch Info: v{currentConfig.patchVersion} ({hostWindowsDllHash})");
        }
        catch (Exception ex)
        {
            Debug.LogWarning("[PigLiveUpdater] BroadcastPatchInfoIfHost warning: " + ex.Message);
        }
    }

    private bool isDownloadingLandscapeGlb = false;

    private IEnumerator DownloadFullLobbyLandscapeCoroutine(string hostIp)
    {
        if (!FeatureEnabled) yield break;
        if (isDownloadingLandscapeGlb || string.IsNullOrEmpty(hostIp)) yield break;
        if (PigGame.HasFullLobbyLandscapeFile(out _)) yield break;

        isDownloadingLandscapeGlb = true;
        string url = $"http://{hostIp}:{CLOUD_PATCH_HTTP_PORT}/landscape_forest__mountains.glb";
        using (UnityWebRequest req = UnityWebRequest.Get(url))
        {
            req.timeout = 30;
            yield return req.SendWebRequest();
            if (req.result == UnityWebRequest.Result.Success && req.downloadHandler.data != null && req.downloadHandler.data.Length > 5000000)
            {
                try
                {
                    string savePath = Path.Combine(Application.persistentDataPath, "landscape_forest__mountains.glb");
                    File.WriteAllBytes(savePath, req.downloadHandler.data);
                    PigGame.ReloadLobbyLandscapeHighRes();
                    Debug.Log("[PigLiveUpdater] Downloaded full-resolution landscape_forest__mountains.glb from Host!");
                }
                catch {}
            }
        }
        isDownloadingLandscapeGlb = false;
    }

    private bool HasMatchingLocalAsset(PigLiveAssetEntry entry)
    {
        if (entry == null || string.IsNullOrEmpty(entry.relativePath)) return true;
        string cleanRel = entry.relativePath.TrimStart('/', '\\').Replace('\\', '/');

        string[] roots = new string[]
        {
            Path.Combine(Application.persistentDataPath, "LiveAssets"),
            PigStreamingAssets.Root
        };

        for (int i = 0; i < roots.Length; i++)
        {
            if (string.IsNullOrEmpty(roots[i])) continue;
            string cand = Path.Combine(roots[i], cleanRel);
            if (File.Exists(cand))
            {
                try
                {
                    FileInfo fi = new FileInfo(cand);
                    if (entry.size > 0 && fi.Length == entry.size)
                    {
                        // Avoid reading & hashing multi-megabyte .glb/.fbx files on the main thread when size already matches
                        if (string.IsNullOrEmpty(entry.hash) || fi.Length > 256 * 1024) return true;
                        string localH = ComputeShortSha256(File.ReadAllBytes(cand));
                        if (string.Equals(localH, entry.hash, StringComparison.OrdinalIgnoreCase))
                            return true;
                    }
                }
                catch {}
            }
        }
        return false;
    }

    // Asset sync has its own busy flag: it used to set isDownloadingPatch and never clear it, which blocked code patches
    public bool isSyncingLiveAssets = false;

    private IEnumerator SyncLiveAssetsFromHostCoroutine(string baseHostUrl, List<PigLiveAssetEntry> assets)
    {
        if (!FeatureEnabled) yield break;
        if (assets == null || assets.Count == 0 || string.IsNullOrEmpty(baseHostUrl)) yield break;
        if (isSyncingLiveAssets) yield break;
        isSyncingLiveAssets = true;
        try
        {
            yield return SyncLiveAssetsFromHostBody(baseHostUrl, assets);
        }
        finally
        {
            isSyncingLiveAssets = false;
        }
    }

    private IEnumerator SyncLiveAssetsFromHostBody(string baseHostUrl, List<PigLiveAssetEntry> assets)
    {
        if (!FeatureEnabled) yield break;

        int updatedAssetsCount = 0;

        // 0. Prune any removed/replaced models (such as old 67Pig.glb) from LiveAssets and StreamingAssets so replaced skins disappear immediately on live update
        try
        {
            CleanupOldPatchArtifacts();
            HashSet<string> validRelPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < assets.Count; i++)
            {
                if (assets[i] != null && TryNormalizeAssetRelativePath(assets[i].relativePath, out string validRel))
                {
                    validRelPaths.Add(validRel);
                }
            }

            // Only prune previously downloaded LiveAssets. Files bundled with the build are never deleted,
            // so a host with a different asset list (or a failed download) can't strip skins from this install.
            string[] rootDirs = new string[]
            {
                Path.Combine(Application.persistentDataPath, "LiveAssets")
            };
            string[] subFolders = new string[] { "Models", "Abilities" };
            for (int r = 0; r < rootDirs.Length; r++)
            {
                if (string.IsNullOrEmpty(rootDirs[r]) || !Directory.Exists(rootDirs[r])) continue;
                for (int s = 0; s < subFolders.Length; s++)
                {
                    string subPath = Path.Combine(rootDirs[r], subFolders[s]);
                    if (!Directory.Exists(subPath)) continue;
                    foreach (string localFile in Directory.GetFiles(subPath, "*.*", SearchOption.AllDirectories))
                    {
                        string ext = Path.GetExtension(localFile).ToLowerInvariant();
                        if (ext != ".glb" && ext != ".fbx" && ext != ".png") continue;
                        string rel = localFile.Substring(rootDirs[r].Length).TrimStart('/', '\\').Replace('\\', '/');
                        if (!validRelPaths.Contains(rel))
                        {
                            try
                            {
                                File.Delete(localFile);
                                updatedAssetsCount++;
                            }
                            catch {}
                        }
                    }
                }
            }
        }
        catch {}

        for (int i = 0; i < assets.Count; i++)
        {
            PigLiveAssetEntry entry = assets[i];
            if (entry == null || string.IsNullOrEmpty(entry.relativePath)) continue;
            // Reject anything outside Models/Abilities/Avatars or with ".." so a host can never write files elsewhere
            if (!TryNormalizeAssetRelativePath(entry.relativePath, out string cleanRel)) continue;
            if (entry.size > 64L * 1024 * 1024) continue;
            if (HasMatchingLocalAsset(entry)) continue;

            string encodedRel = cleanRel.Replace(" ", "%20");
            string assetUrl = $"{baseHostUrl.TrimEnd('/')}/StreamingAssets/{encodedRel}?t={DateTimeOffset.UtcNow.ToUnixTimeSeconds()}";
            downloadProgress = Mathf.Clamp01((float)i / Mathf.Max(1, assets.Count)) * 0.35f;
            syncStatus = $"Syncing Asset: {Path.GetFileName(cleanRel)} ({i + 1}/{assets.Count})...";

            using (UnityWebRequest req = UnityWebRequest.Get(assetUrl))
            {
                req.timeout = 20;
                yield return req.SendWebRequest();

                if (req.result == UnityWebRequest.Result.Success && req.downloadHandler.data != null && req.downloadHandler.data.Length > 0)
                {
                    byte[] data = req.downloadHandler.data;
                    try
                    {
                        // LiveAssets takes priority over StreamingAssets when loading, so there's no need to modify the
                        // (signed) app bundle itself
                        string liveRoot = Path.Combine(Application.persistentDataPath, "LiveAssets");
                        string liveAssetPath = Path.Combine(liveRoot, cleanRel);
                        if (IsPathInsideRoot(liveRoot, liveAssetPath))
                        {
                            AtomicWriteAllBytes(liveAssetPath, data);
                            updatedAssetsCount++;
                        }
                    }
                    catch (Exception ex)
                    {
                        Debug.LogWarning("[PigLiveUpdater] Asset write note: " + ex.Message);
                    }
                }
            }
        }

        if (updatedAssetsCount > 0)
        {
            PigGame.ClearModelAndTextureCaches();
            if (MainMenu.Instance != null)
            {
                MainMenu.Instance.RefreshSkinsAfterLiveUpdate();
            }
            Debug.Log($"[PigLiveUpdater] Hot-loaded {updatedAssetsCount} new/updated asset(s) without a rebuild!");
        }
    }

    private void OnRpcPatchInfo(ushort fromUser, ProcedureParameters p, uint callID, ITransportStreamReader reader)
    {
        if (!FeatureEnabled) return;
        if (PigMultiplayerController.Instance != null && PigMultiplayerController.Instance.IsHost) return;

        int hostVer = 1;
        string hostHash = "";
        int gzSize = 0;
        string cfgJson = "";
        string hostIp = "";

        p.Get("ver", out hostVer);
        p.Get("hash", out hostHash);
        p.Get("gzSize", out gzSize);
        p.Get("cfg", out cfgJson);
        p.Get("hostIp", out hostIp);

        if (string.IsNullOrEmpty(hostIp) && PigMultiplayerController.Instance != null)
        {
            hostIp = PigMultiplayerController.Instance.connectedHostIp;
        }

        if (!string.IsNullOrEmpty(cfgJson))
        {
            try
            {
                PigLivePatchConfig hostCfg = JsonUtility.FromJson<PigLivePatchConfig>(cfgJson);
                if (hostCfg != null)
                {
                    if (hostCfg.assets == null || hostCfg.assets.Count == 0)
                        hostCfg.assets = currentConfig.assets;
                    currentConfig = hostCfg;
                    ApplyLiveConfig(currentConfig);
                    SavePersistentConfig(currentConfig);

                    if (!string.IsNullOrEmpty(hostIp) && hostCfg.assets != null && hostCfg.assets.Count > 0)
                    {
                        StartCoroutine(SyncLiveAssetsFromHostCoroutine($"http://{hostIp}:{CLOUD_PATCH_HTTP_PORT}", hostCfg.assets));
                    }
                }
            }
            catch {}
        }

        if (!Application.isEditor &&
            !isDownloadingPatch &&
            !string.IsNullOrEmpty(hostHash) &&
            gzSize > 0 &&
            !string.Equals(hostHash, localDllHash, StringComparison.OrdinalIgnoreCase))
        {
            StartCoroutine(DownloadFromHostHttpOrFallbackToP2PCoroutine(hostIp, fromUser, hostVer, hostHash));
        }
        else
        {
            syncStatus = $"Synced v{currentConfig.patchVersion} ({localDllHash})";
        }
    }

    private IEnumerator DownloadFromHostHttpOrFallbackToP2PCoroutine(string hostIp, ushort fromUser, int hostVer, string hostHash)
    {
        if (!FeatureEnabled) yield break;
        if (!string.IsNullOrEmpty(hostIp))
        {
            Debug.Log($"[PigLiveUpdater] Host has newer game code ({hostHash} vs local {localDllHash}). Trying fast HTTP from {hostIp}:{CLOUD_PATCH_HTTP_PORT}...");
            yield return StartCoroutine(CheckRemoteUrlCoroutine($"http://{hostIp}:{CLOUD_PATCH_HTTP_PORT}/live_patch.json", true));
            if (isDownloadingPatch) yield break;
        }

        if (isDownloadingPatch) yield break;

        Debug.Log($"[PigLiveUpdater] Fast HTTP unavailable — requesting P2P patch ({hostHash}) over active game socket!");
        isDownloadingPatch = true;
        downloadProgress = 0.02f;
        incomingDllHash = hostHash;
        incomingChunks.Clear();
        incomingTotalChunks = 0;
        syncStatus = $"Downloading Update v{hostVer} from Host...";

        patchSourceUser = fromUser;
        patchRequestRetries = 0;
        lastPatchChunkTime = Time.realtimeSinceStartup;
        SendPatchRequest();
        EnsurePatchWatchdog();
    }

    private bool patchWatchdogRunning = false;

    private void EnsurePatchWatchdog()
    {
        if (!patchWatchdogRunning) StartCoroutine(PatchDownloadWatchdog());
    }

    // UDP chunks can be lost. If the download stalls, ask the Host to resend (it fills the gaps);
    // after a few attempts give up so future patches aren't blocked forever.
    private IEnumerator PatchDownloadWatchdog()
    {
        if (!FeatureEnabled) yield break;
        patchWatchdogRunning = true;
        while (isDownloadingPatch)
        {
            yield return new WaitForSecondsRealtime(1f);
            if (!isDownloadingPatch) break;
            if (Time.realtimeSinceStartup - lastPatchChunkTime < 6f) continue;

            if (patchRequestRetries >= 3 || PigMultiplayerController.Instance == null || !PigMultiplayerController.Instance.InRoom)
            {
                isDownloadingPatch = false;
                syncStatus = "Update download stalled — will retry next time you join";
                break;
            }
            patchRequestRetries++;
            lastPatchChunkTime = Time.realtimeSinceStartup;
            syncStatus = $"Update stalled — re-requesting missing pieces ({patchRequestRetries}/3)...";
            SendPatchRequest();
        }
        patchWatchdogRunning = false;
    }

    private void SendPatchRequest()
    {
        if (!FeatureEnabled) return;
        if (PigMultiplayerController.Instance != null && PigMultiplayerController.Instance.InRoom)
        {
            ProcedureParameters req = new ProcedureParameters();
            req.Set("clientUser", (int)PigMultiplayerController.Instance.LocalUserIndex);
            PigMultiplayerController.Instance.InvokeRpc("PR_RequestPatch", patchSourceUser, req);
        }
    }

    private void OnRpcRequestPatch(ushort fromUser, ProcedureParameters p, uint callID, ITransportStreamReader reader)
    {
        if (!FeatureEnabled) return;
        if (PigMultiplayerController.Instance == null || !PigMultiplayerController.Instance.IsHost) return;

        PrepareHostWindowsDllPayload();
        if (hostCompressedWindowsDll == null || hostCompressedWindowsDll.Length == 0) return;
        // Clients refuse unsigned code, so there is nothing useful to stream without a developer signature
        if (string.IsNullOrEmpty(hostDllSignature)) return;

        if (!activeStreamingUsers.Contains(fromUser))
        {
            StartCoroutine(StreamPatchChunksToUser(fromUser, hostWindowsDllHash, hostCompressedWindowsDll, hostDllSignature));
        }
    }

    private IEnumerator StreamPatchChunksToUser(ushort targetUser, string dllHash, byte[] compressedBytes, string signatureBase64)
    {
        if (!FeatureEnabled) yield break;
        if (activeStreamingUsers.Contains(targetUser)) yield break;
        activeStreamingUsers.Add(targetUser);

        // Stream layout: [int32 signature length][signature bytes][gzip DLL bytes]
        byte[] sigBytes = Convert.FromBase64String(signatureBase64 ?? "");
        byte[] streamBytes = new byte[4 + sigBytes.Length + compressedBytes.Length];
        Buffer.BlockCopy(BitConverter.GetBytes(sigBytes.Length), 0, streamBytes, 0, 4);
        Buffer.BlockCopy(sigBytes, 0, streamBytes, 4, sigBytes.Length);
        Buffer.BlockCopy(compressedBytes, 0, streamBytes, 4 + sigBytes.Length, compressedBytes.Length);
        string base64Payload = Convert.ToBase64String(streamBytes);
        int totalChunks = Mathf.CeilToInt((float)base64Payload.Length / CHUNK_STRING_LEN);

        Debug.Log($"[PigLiveUpdater] Streaming {compressedBytes.Length} compressed bytes ({totalChunks} chunks) to user {targetUser}...");
        syncStatus = $"Sending Live Update to Friend (0/{totalChunks})...";

        for (int pass = 0; pass < 2; pass++)
        {
            for (int i = 0; i < totalChunks; i++)
            {
                if (PigMultiplayerController.Instance == null || !PigMultiplayerController.Instance.InRoom)
                {
                    activeStreamingUsers.Remove(targetUser);
                    yield break;
                }

                // Stop streaming if the friend already disconnected to restart their updated build
                bool stillConnected = false;
                var roster = PigMultiplayerController.Instance.lobbyPlayers;
                for (int r = 0; r < roster.Count; r++)
                {
                    if (roster[r] != null && roster[r].index == targetUser) { stillConnected = true; break; }
                }
                if (!stillConnected && i > 20)
                {
                    syncStatus = $"Friend Restarting with Update v{currentConfig.patchVersion}!";
                    activeStreamingUsers.Remove(targetUser);
                    yield break;
                }

                int start = i * CHUNK_STRING_LEN;
                int len = Mathf.Min(CHUNK_STRING_LEN, base64Payload.Length - start);
                string chunkData = base64Payload.Substring(start, len);

                ProcedureParameters cp = new ProcedureParameters();
                cp.Set("hash", dllHash);
                cp.Set("idx", i);
                cp.Set("tot", totalChunks);
                cp.Set("data", chunkData);

                PigMultiplayerController.Instance.InvokeRpc("PR_PatchChunk", targetUser, cp);
                if (pass == 0 && (i % 10 == 0 || i == totalChunks - 1))
                {
                    syncStatus = $"Sending Live Update to Friend ({i + 1}/{totalChunks})...";
                }

                // Burst 5 chunks per 10ms (~450 KB/s) so a full DLL transfer finishes in ~8-10 seconds
                if (i % 5 == 4)
                {
                    yield return new WaitForSecondsRealtime(0.01f);
                }
            }

            syncStatus = $"Update Sent to Friend! (v{currentConfig.patchVersion})";
            yield return new WaitForSecondsRealtime(1.2f);
        }

        activeStreamingUsers.Remove(targetUser);
    }

    private float lastPatchChunkTime = -999f;
    private int patchRequestRetries = 0;
    private ushort patchSourceUser = 0;

    private void OnRpcPatchChunk(ushort fromUser, ProcedureParameters p, uint callID, ITransportStreamReader reader)
    {
        if (!FeatureEnabled) return;
        if (Application.isEditor) return;
        if (fromUser != 0) return;
        lastPatchChunkTime = Time.realtimeSinceStartup;

        string hash = "";
        int idx = 0;
        int tot = 0;
        string data = "";

        p.Get("hash", out hash);
        p.Get("idx", out idx);
        p.Get("tot", out tot);
        p.Get("data", out data);

        if (tot <= 0 || tot > 20000 || idx < 0 || idx >= tot || string.IsNullOrEmpty(data)) return;

        if (incomingDllHash != hash)
        {
            incomingDllHash = hash;
            incomingChunks.Clear();
        }

        incomingTotalChunks = tot;
        incomingChunks[idx] = data;
        if (!isDownloadingPatch)
        {
            // Host pushed a patch on its own: retries go back to the Host
            patchSourceUser = 0;
            patchRequestRetries = 0;
        }
        isDownloadingPatch = true;
        EnsurePatchWatchdog();
        downloadProgress = Mathf.Clamp01((float)incomingChunks.Count / incomingTotalChunks);
        syncStatus = $"Downloading Live Update ({Mathf.RoundToInt(downloadProgress * 100f)}%)...";

        if (incomingChunks.Count >= incomingTotalChunks)
        {
            AssembleAndInstallP2PPatch();
        }
    }

    private void AssembleAndInstallP2PPatch()
    {
        if (!FeatureEnabled) return;
        try
        {
            StringBuilder sb = new StringBuilder(incomingTotalChunks * CHUNK_STRING_LEN);
            for (int i = 0; i < incomingTotalChunks; i++)
            {
                if (!incomingChunks.TryGetValue(i, out string piece))
                {
                    syncStatus = "Update incomplete — waiting for missing pieces...";
                    return;
                }
                sb.Append(piece);
            }

            byte[] streamBytes = Convert.FromBase64String(sb.ToString());
            if (streamBytes.Length < 4) throw new Exception("truncated patch stream");
            int sigLen = BitConverter.ToInt32(streamBytes, 0);
            if (sigLen <= 0 || sigLen > 1024 || 4 + sigLen > streamBytes.Length) throw new Exception("missing patch signature");
            string signatureBase64 = Convert.ToBase64String(streamBytes, 4, sigLen);
            byte[] compressedBytes = new byte[streamBytes.Length - 4 - sigLen];
            Buffer.BlockCopy(streamBytes, 4 + sigLen, compressedBytes, 0, compressedBytes.Length);
            byte[] rawDllBytes = DecompressGZip(compressedBytes);

            string verifyHash = ComputeShortSha256(rawDllBytes);
            if (!string.Equals(verifyHash, incomingDllHash, StringComparison.OrdinalIgnoreCase))
            {
                Debug.LogWarning($"[PigLiveUpdater] Hash mismatch on P2P patch: expected {incomingDllHash}, got {verifyHash}");
                syncStatus = "Update hash mismatch — aborted";
                isDownloadingPatch = false;
                return;
            }

            InstallNewDllAndRestart(rawDllBytes, incomingDllHash, signatureBase64);
        }
        catch (Exception ex)
        {
            Debug.LogWarning("[PigLiveUpdater] AssembleAndInstallP2PPatch error: " + ex.Message);
            syncStatus = "Update failed: " + ex.Message;
            isDownloadingPatch = false;
        }
    }

    public string GetEffectiveManifestUrl()
    {
        string saved = PlayerPrefs.GetString("PigRoyale_UpdateUrl", "");
        if (!string.IsNullOrEmpty(saved)) return saved.Trim();
        if (currentConfig != null && !string.IsNullOrEmpty(currentConfig.updateManifestUrl))
            return currentConfig.updateManifestUrl.Trim();
        return "";
    }

    public void CheckRemoteUrlNow(string url)
    {
        if (!FeatureEnabled) return;
        if (string.IsNullOrWhiteSpace(url))
        {
            syncStatus = "Enter a Cloud URL or Host IP first!";
            return;
        }

        url = url.Trim();
        if (!url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
            !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            string hostPart = url;
            int slashIdx = hostPart.IndexOf('/');
            if (slashIdx > 0) hostPart = hostPart.Substring(0, slashIdx);
            if (!hostPart.Contains(":"))
            {
                url = $"http://{hostPart}:{CLOUD_PATCH_HTTP_PORT}/live_patch.json";
            }
            else
            {
                url = $"http://{hostPart}/live_patch.json";
            }
        }
        else if (!url.EndsWith(".json", StringComparison.OrdinalIgnoreCase) && !url.Contains(".json?"))
        {
            url = url.TrimEnd('/') + "/live_patch.json";
        }

        customUrlInput = url;
        PlayerPrefs.SetString("PigRoyale_UpdateUrl", url);
        PlayerPrefs.Save();
        currentConfig.updateManifestUrl = url;
        StartCoroutine(CheckRemoteUrlCoroutine(url, true));
    }

    private IEnumerator CheckRemoteUrlCoroutine(string manifestUrl, bool manualCheck)
    {
        if (!FeatureEnabled) yield break;
        syncStatus = "Checking Cloud URL for Updates...";

        string sep = manifestUrl.Contains("?") ? "&" : "?";
        string cacheBustedUrl = manifestUrl + sep + "t=" + DateTimeOffset.UtcNow.ToUnixTimeSeconds();

        using (UnityWebRequest req = UnityWebRequest.Get(cacheBustedUrl))
        {
            req.timeout = 8;
            yield return req.SendWebRequest();

            if (req.result != UnityWebRequest.Result.Success)
            {
                if (manualCheck)
                    syncStatus = "Cloud Check Failed: " + req.error;
                yield break;
            }

            string json = req.downloadHandler.text;
            PigLivePatchConfig remoteCfg = null;
            try
            {
                remoteCfg = JsonUtility.FromJson<PigLivePatchConfig>(json);
            }
            catch {}

            if (remoteCfg == null)
            {
                if (manualCheck)
                    syncStatus = "Invalid live_patch.json at URL";
                yield break;
            }

            currentConfig = remoteCfg;
            ApplyLiveConfig(currentConfig);
            SavePersistentConfig(currentConfig);

            int lastSlash = manifestUrl.LastIndexOf('/');
            string baseHostUrl = lastSlash > 0 ? manifestUrl.Substring(0, lastSlash) : "";

            // 1. Sync any newly added or modified 3D models (.glb/.fbx) or textures (.png) FIRST!
            if (!string.IsNullOrEmpty(baseHostUrl) && remoteCfg.assets != null && remoteCfg.assets.Count > 0)
            {
                yield return StartCoroutine(SyncLiveAssetsFromHostCoroutine(baseHostUrl, remoteCfg.assets));
            }

            // Guard against infinite restart loops if we just installed this exact hash within the last 25 seconds
            string lastInstalledHash = PlayerPrefs.GetString("PigRoyale_LastInstalledHash", "");
            long lastInstallUnix = 0;
            long.TryParse(PlayerPrefs.GetString("PigRoyale_LastInstallTime", "0"), out lastInstallUnix);
            long nowUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            bool recentlyInstalledSame = !manualCheck &&
                                         string.Equals(lastInstalledHash, remoteCfg.dllHash, StringComparison.OrdinalIgnoreCase) &&
                                         (nowUnix - lastInstallUnix) < 25;

            bool needsDllUpdate = !Application.isEditor &&
                                  !recentlyInstalledSame &&
                                  !string.IsNullOrEmpty(remoteCfg.dllHash) &&
                                  !string.Equals(remoteCfg.dllHash, localDllHash, StringComparison.OrdinalIgnoreCase);

            if (!needsDllUpdate)
            {
                syncStatus = $"Up to Date! (v{currentConfig.patchVersion} • {localDllHash})";
                yield break;
            }

            string dllDownloadUrl = remoteCfg.dllUrl;
            if (string.IsNullOrEmpty(dllDownloadUrl) && !string.IsNullOrEmpty(baseHostUrl))
            {
                dllDownloadUrl = baseHostUrl + "/Assembly-CSharp.dll";
            }

            if (string.IsNullOrEmpty(dllDownloadUrl))
            {
                syncStatus = $"Config & Assets v{remoteCfg.patchVersion} applied!";
                yield break;
            }

            isDownloadingPatch = true;
            downloadProgress = 0.05f;
            syncStatus = $"Downloading New Game Code v{remoteCfg.patchVersion}...";

            string dllCacheBusted = dllDownloadUrl + (dllDownloadUrl.Contains("?") ? "&" : "?") + "t=" + DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            using (UnityWebRequest dllReq = UnityWebRequest.Get(dllCacheBusted))
            {
                dllReq.timeout = 30;
                var op = dllReq.SendWebRequest();
                while (!op.isDone)
                {
                    downloadProgress = Mathf.Clamp01(dllReq.downloadProgress);
                    syncStatus = $"Downloading Update v{remoteCfg.patchVersion} ({Mathf.RoundToInt(downloadProgress * 100f)}%)...";
                    yield return null;
                }

                if (dllReq.result != UnityWebRequest.Result.Success)
                {
                    isDownloadingPatch = false;
                    syncStatus = "DLL Download Failed: " + dllReq.error;
                    yield break;
                }

                byte[] newDllBytes = dllReq.downloadHandler.data;
                if (newDllBytes == null || newDllBytes.Length < 50000 || newDllBytes[0] != 'M' || newDllBytes[1] != 'Z')
                {
                    isDownloadingPatch = false;
                    syncStatus = "Downloaded DLL is invalid — aborted";
                    yield break;
                }

                InstallNewDllAndRestart(newDllBytes, remoteCfg.dllHash, remoteCfg.dllSignature);
            }
        }
    }

    private static string ShQuote(string s)
    {
        return "'" + (s ?? "").Replace("'", "'\\''") + "'";
    }

    private void InstallNewDllAndRestart(byte[] newDllBytes, string newHash, string signatureBase64)
    {
        if (!FeatureEnabled) return;
        if (Application.isEditor)
        {
            isDownloadingPatch = false;
            syncStatus = "Editor Mode (Standalone DLL & Assets verified)";
            return;
        }

        if (newDllBytes == null || newDllBytes.Length < 50000 || newDllBytes[0] != 'M' || newDllBytes[1] != 'Z')
        {
            isDownloadingPatch = false;
            syncStatus = "Invalid DLL payload — kept existing build safe";
            return;
        }

        // SECURITY: only install code signed with the developer's private key. Whoever hosts the room or URL
        // can deliver the bytes, but cannot forge this signature, so nobody can push their own code to players.
        string actualHash = ComputeShortSha256(newDllBytes);
        if (!string.IsNullOrEmpty(newHash) && !string.Equals(actualHash, newHash, StringComparison.OrdinalIgnoreCase))
        {
            isDownloadingPatch = false;
            syncStatus = "Update hash mismatch — kept existing build safe";
            return;
        }
        if (!PigPatchSignature.Verify(newDllBytes, signatureBase64))
        {
            isDownloadingPatch = false;
            syncStatus = "Update is not signed by the developer — refused";
            Debug.LogWarning("[PigLiveUpdater] Refused unsigned or tampered code update " + actualHash);
            return;
        }
        newHash = actualHash;

        try
        {
            string managedDir = GetStandaloneManagedDir();
            string targetDll = Path.Combine(managedDir, "Assembly-CSharp.dll");
            string stagedDll = Path.Combine(managedDir, "Assembly-CSharp.dll.new");
            string backupDll = Path.Combine(managedDir, "Assembly-CSharp.dll.bak");

            File.WriteAllBytes(stagedDll, newDllBytes);

            currentConfig.dllHash = newHash;
            currentConfig.dllSignature = signatureBase64;
            SavePersistentConfig(currentConfig);
            PlayerPrefs.SetString("PigRoyale_LastInstalledHash", newHash);
            PlayerPrefs.SetString("PigRoyale_LastInstallTime", DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString());
            PlayerPrefs.Save();

            int myPid = Process.GetCurrentProcess().Id;
            string gameRoot = GetStandaloneGameRoot();

            if (Application.platform == RuntimePlatform.OSXPlayer)
            {
                string appBundlePath = Path.GetDirectoryName(Application.dataPath);
                string shPath = Path.Combine(gameRoot, "pih_updater.sh");
                string qTarget = ShQuote(targetDll);
                string qBackup = ShQuote(backupDll);
                string qStaged = ShQuote(stagedDll);
                string qApp = ShQuote(appBundlePath);
                string shContent =
                    "#!/bin/sh\n" +
                    $"OLD_PID={myPid}\n" +
                    "for i in 1 2 3 4 5 6 7 8 9 10 11 12; do\n" +
                    "    if ! kill -0 $OLD_PID 2>/dev/null; then break; fi\n" +
                    "    sleep 0.25\n" +
                    "done\n" +
                    "kill -9 $OLD_PID 2>/dev/null || true\n" +
                    $"if [ -f {qTarget} ]; then cp -f {qTarget} {qBackup} 2>/dev/null || true; fi\n" +
                    $"rm -f {qTarget}\n" +
                    $"mv -f {qStaged} {qTarget}\n" +
                    $"if [ ! -s {qTarget} ] && [ -f {qBackup} ]; then cp -f {qBackup} {qTarget}; fi\n" +
                    $"xattr -cr {qApp} 2>/dev/null || true\n" +
                    // Replacing a file inside the .app invalidates its signature; re-sign ad hoc so macOS still launches it
                    $"codesign --force --deep --sign - {qApp} 2>/dev/null || true\n" +
                    $"open -n {qApp}\n" +
                    "rm -f \"$0\"\n";

                File.WriteAllText(shPath, shContent, Encoding.UTF8);

                syncStatus = "Update Installed! Restarting Pig Royale (.app)...";
                downloadProgress = 1f;

                ProcessStartInfo osxPsi = new ProcessStartInfo
                {
                    FileName = "/bin/sh",
                    Arguments = $"\"{shPath}\"",
                    WorkingDirectory = gameRoot,
                    CreateNoWindow = true,
                    UseShellExecute = false
                };
                Process.Start(osxPsi);
                Application.Quit();
                return;
            }

            string exePath = Path.Combine(gameRoot, "pih.exe");
            string batPath = Path.Combine(gameRoot, "pih_updater.bat");

            string batContent =
                "@echo off\r\n" +
                "title Pig Royale Live Auto-Updater\r\n" +
                "echo Applying Pig Royale Live Update...\r\n" +
                "ping 127.0.0.1 -n 2 > nul\r\n" +
                $"if exist \"{targetDll}\" copy /Y \"{targetDll}\" \"{backupDll}\" > nul 2>&1\r\n" +
                ":retry\r\n" +
                $"del /F /Q \"{targetDll}\" > nul 2>&1\r\n" +
                $"move /Y \"{stagedDll}\" \"{targetDll}\" > nul 2>&1\r\n" +
                $"if exist \"{stagedDll}\" (\r\n" +
                "    ping 127.0.0.1 -n 2 > nul\r\n" +
                "    goto retry\r\n" +
                ")\r\n" +
                $"if not exist \"{targetDll}\" if exist \"{backupDll}\" copy /Y \"{backupDll}\" \"{targetDll}\" > nul 2>&1\r\n" +
                $"start \"\" \"{exePath}\"\r\n" +
                "del \"%~f0\"\r\n";

            File.WriteAllText(batPath, batContent, Encoding.ASCII);

            syncStatus = "Update Installed! Restarting Pig Royale...";
            downloadProgress = 1f;

            ProcessStartInfo psi = new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = $"/c \"\"{batPath}\"\"",
                WorkingDirectory = gameRoot,
                CreateNoWindow = true,
                UseShellExecute = false,
                WindowStyle = ProcessWindowStyle.Hidden
            };
            Process.Start(psi);

            Application.Quit();
        }
        catch (Exception ex)
        {
            isDownloadingPatch = false;
            syncStatus = "Self-patch error: " + ex.Message;
            Debug.LogError("[PigLiveUpdater] InstallNewDllAndRestart failed: " + ex.Message);
        }
    }

    public void ApplyLiveConfig(PigLivePatchConfig cfg)
    {
        if (!FeatureEnabled) return;
        if (cfg == null) return;

        PigFighter[] fighters = FindObjectsByType<PigFighter>();
        for (int i = 0; i < fighters.Length; i++)
        {
            PigFighter f = fighters[i];
            if (f != null)
            {
                f.ApplyLiveTuning(cfg);
            }
        }
    }

    private void SavePersistentConfig(PigLivePatchConfig cfg)
    {
        try
        {
            string persistentJsonPath = Path.Combine(Application.persistentDataPath, "live_patch.json");
            File.WriteAllText(persistentJsonPath, JsonUtility.ToJson(cfg, true));
        }
        catch {}
    }

    public static string ComputeShortSha256(byte[] data)
    {
        if (data == null || data.Length == 0) return "NONE";
        using (SHA256 sha = SHA256.Create())
        {
            byte[] hash = sha.ComputeHash(data);
            StringBuilder sb = new StringBuilder(12);
            for (int i = 0; i < 6; i++)
            {
                sb.Append(hash[i].ToString("x2"));
            }
            return sb.ToString().ToUpperInvariant();
        }
    }

    public static byte[] CompressGZip(byte[] raw)
    {
        using (MemoryStream ms = new MemoryStream())
        {
            using (GZipStream gz = new GZipStream(ms, System.IO.Compression.CompressionLevel.Optimal, true))
            {
                gz.Write(raw, 0, raw.Length);
            }
            return ms.ToArray();
        }
    }

    public static byte[] DecompressGZip(byte[] compressed)
    {
        using (MemoryStream input = new MemoryStream(compressed))
        using (GZipStream gz = new GZipStream(input, CompressionMode.Decompress))
        using (MemoryStream output = new MemoryStream())
        {
            gz.CopyTo(output);
            return output.ToArray();
        }
    }

    private void OnGUI()
    {
        if (!FeatureEnabled) return;
        GUI.depth = -100;

        if (isDownloadingPatch)
        {
            GUI.color = new Color(0.05f, 0.08f, 0.16f, 0.95f);
            GUI.Box(new Rect(Screen.width * 0.5f - 240f, 24f, 480f, 78f), "");
            GUI.color = new Color(0.2f, 0.85f, 1f, 1f);
            GUIStyle titleStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 16,
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleCenter
            };
            MainMenu.DrawFittedLabel(new Rect(Screen.width * 0.5f - 230f, 30f, 460f, 26f), "⚡ AUTO-UPDATING PIG ROYALE (CODE + ASSETS)", titleStyle, 10);

            GUI.color = new Color(0.15f, 0.2f, 0.3f, 1f);
            GUI.Box(new Rect(Screen.width * 0.5f - 210f, 60f, 420f, 16f), "");
            GUI.color = new Color(0.2f, 0.95f, 0.45f, 1f);
            GUI.Box(new Rect(Screen.width * 0.5f - 210f, 60f, 420f * Mathf.Clamp01(downloadProgress), 16f), "");

            GUI.color = Color.white;
            GUIStyle subStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 12,
                alignment = TextAnchor.MiddleCenter
            };
            MainMenu.DrawFittedLabel(new Rect(Screen.width * 0.5f - 210f, 78f, 420f, 20f), syncStatus, subStyle, 9);
            return;
        }

        // The live-update launcher button has been removed while updates are disabled.
        if (!showUpdaterModal) return;

        float mw = 560f;
        float mh = 415f;
        Rect modalRect = new Rect((Screen.width - mw) * 0.5f, (Screen.height - mh) * 0.5f, mw, mh);

        GUI.color = new Color(0.06f, 0.09f, 0.16f, 0.97f);
        GUI.Box(modalRect, "");
        GUI.color = Color.white;

        GUIStyle headerStyle = new GUIStyle(GUI.skin.label)
        {
            fontSize = 17,
            fontStyle = FontStyle.Bold,
            alignment = TextAnchor.MiddleCenter
        };
        MainMenu.DrawFittedLabel(new Rect(modalRect.x + 16f, modalRect.y + 14f, mw - 32f, 26f), "⚡ PIG ROYALE LIVE CLOUD & ASSET UPDATER (F9)", headerStyle, 11);

        GUIStyle infoStyle = new GUIStyle(GUI.skin.label)
        {
            fontSize = 12,
            wordWrap = true,
            richText = true
        };

        int assetCount = currentConfig.assets != null ? currentConfig.assets.Count : 0;
        MainMenu.DrawFittedLabel(new Rect(modalRect.x + 22f, modalRect.y + 44f, mw - 44f, 22f),
            $"<b>Installed Version:</b> v{currentConfig.patchVersion}   |   <b>Hash:</b> {localDllHash}   |   <b>Synced Assets:</b> {assetCount}", infoStyle, 9);
        MainMenu.DrawFittedLabel(new Rect(modalRect.x + 22f, modalRect.y + 66f, mw - 44f, 22f),
            $"<b>Status:</b> {syncStatus}", infoStyle, 9);

        string myCloudLink = GetHostCloudUpdateUrl();
        MainMenu.DrawFittedLabel(new Rect(modalRect.x + 22f, modalRect.y + 92f, mw - 44f, 22f),
            $"<b>Your Cloud Update Link (Send to Friends):</b>  <color=#44FF99>{myCloudLink}</color>", infoStyle, 9);

        string copyLinkTxt = (Time.time < copyCloudUrlFeedbackTimer)
            ? $"✓ COPIED CLOUD LINK ({myCloudLink})!"
            : "📋 COPY MY CLOUD UPDATE LINK FOR FRIENDS";
        GUIStyle modalBtnStyle = new GUIStyle(GUI.skin.button) { fontSize = 12, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter, padding = new RectOffset(6, 6, 2, 2) };
        if (MainMenu.DrawFittedButton(new Rect(modalRect.x + 22f, modalRect.y + 116f, mw - 44f, 30f), copyLinkTxt, modalBtnStyle, 9))
        {
            GUIUtility.systemCopyBuffer = myCloudLink;
            copyCloudUrlFeedbackTimer = Time.time + 3.0f;
        }

        MainMenu.DrawFittedLabel(new Rect(modalRect.x + 22f, modalRect.y + 152f, mw - 44f, 42f),
            "• <b>Syncs Both Code & New Assets:</b> Automatically downloads new 3D pig models (.glb/.fbx), avatars (.png), and gameplay code without needing a new build!\n" +
            "• <b>Anti-Freeze Atomic Patcher:</b> Safely unlinks & swaps binaries after exit so updates never freeze the game.", infoStyle, 9, allowWrap: true);

        customUrlInput = GUI.TextField(new Rect(modalRect.x + 22f, modalRect.y + 200f, mw - 44f, 26f), customUrlInput ?? "");

        float halfBtnW = (mw - 56f) * 0.5f;
        if (MainMenu.DrawFittedButton(new Rect(modalRect.x + 22f, modalRect.y + 234f, halfBtnW, 34f), "☁ Check Cloud URL & Assets Now", modalBtnStyle, 9))
        {
            CheckRemoteUrlNow(customUrlInput);
        }

        if (MainMenu.DrawFittedButton(new Rect(modalRect.x + 34f + halfBtnW, modalRect.y + 234f, halfBtnW, 34f), "⚡ Push Patch & Assets to Room", modalBtnStyle, 9))
        {
            BroadcastPatchInfoIfHost();
            syncStatus = $"Broadcasted v{currentConfig.patchVersion} ({localDllHash}) to Room!";
        }

        if (MainMenu.DrawFittedButton(new Rect(modalRect.x + 22f, modalRect.y + 276f, mw - 44f, 32f), "🛠 Repair / Reload Game Scene & Refresh Assets (Unfreeze)", modalBtnStyle, 9))
        {
            RepairAndReloadSceneState();
        }

        MainMenu.DrawFittedLabel(new Rect(modalRect.x + 22f, modalRect.y + 314f, mw - 44f, 38f),
            "<b>Developer Shortcut in Unity:</b> Click <i>Pig Royale -> ⚡ Publish Instant Patch (No Rebuild)</i> to compile code + sync new assets in ~1.5s!", infoStyle, 9, allowWrap: true);

        if (MainMenu.DrawFittedButton(new Rect(modalRect.x + mw * 0.5f - 70f, modalRect.y + mh - 38f, 140f, 28f), "Close [F9]", modalBtnStyle, 9))
        {
            showUpdaterModal = false;
        }
    }
}
