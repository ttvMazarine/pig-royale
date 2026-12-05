#if UNITY_EDITOR || UNITY_INCLUDE_INSTRUMENTATION || UNITY_ANDROID   // Android: shown from Settings to measure on phones
using System;
using System.Globalization;
using Unity.Profiling;
using UnityEngine;

/// <summary>Opt-in diagnostics only. Never scans the scene in the steady-state measurement loop.</summary>
public sealed class PigPerformanceReadout : MonoBehaviour
{
    private static PigPerformanceReadout instance;
    private static readonly ProfilerMarker censusMarker = new ProfilerMarker("PigPerf.ManualCensus");
    private static readonly ProfilerMarker textMarker = new ProfilerMarker("PigPerf.RefreshText");
    private ProfilerRecorder gc, batches, draws, objects, triangles;
    private double elapsed, gcBytes;
    private long gcPeak;
    private int frames, gcFrames;
    private float worstMs, nextTextTime, censusTime;
    private bool censusRequested;
    private string censusText = "Census: not taken (use Refresh census or the Tools menu).";
    private readonly GUIContent content = new GUIContent("Waiting for completed frames...");
    private GUIStyle style;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void InitFromCommandLine()
    {
        if (!Debug.isDebugBuild) return;
        foreach (string arg in Environment.GetCommandLineArgs())
            if (arg == "-pigPerf") { Show(); break; }
    }

    public static bool IsShown => instance != null && instance.enabled;

    /// <summary>Settings toggle (phones have no F-keys or command line).</summary>
    public static void Toggle()
    {
        if (instance == null) { Show(); instance.censusRequested = true; }
        else instance.enabled = !instance.enabled;
    }

    private static void Show()
    {
        if (instance != null) { instance.enabled = true; return; }
        var go = new GameObject("Pig Performance Readout (temporary)");
        go.hideFlags = HideFlags.DontSave;
        DontDestroyOnLoad(go);
        instance = go.AddComponent<PigPerformanceReadout>();
    }

#if UNITY_EDITOR
    [UnityEditor.MenuItem("Tools/Pig Royale/Performance/Toggle Readout (Play Mode)")]
    private static void ToggleInEditor()
    {
        if (!Application.isPlaying) { Debug.Log("Enter Play mode before enabling the performance readout."); return; }
        if (instance == null) Show();
        else instance.enabled = !instance.enabled;
    }

    [UnityEditor.MenuItem("Tools/Pig Royale/Performance/Refresh Census (Play Mode)")]
    private static void CensusInEditor()
    {
        if (!Application.isPlaying) return;
        Show();
        instance.censusRequested = true;
    }
#endif

    private void OnEnable()
    {
        gc = ProfilerRecorder.StartNew(ProfilerCategory.Memory, "GC Allocated In Frame", 1);
        batches = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Batches Count", 1);
        draws = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Draw Calls Count", 1);
        triangles = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Triangles Count", 1);
        objects = ProfilerRecorder.StartNew(ProfilerCategory.Memory, "Game Object Count", 1);
        PigBotSkill.ConsumeCpu(out _);
        ResetWindow();
        nextTextTime = Time.realtimeSinceStartup + 0.5f;
    }

    private void OnDisable()
    {
        gc.Dispose(); batches.Dispose(); draws.Dispose(); triangles.Dispose(); objects.Dispose();
    }

    private void OnDestroy()
    {
        if (instance == this) instance = null;
    }

    private void ResetWindow()
    {
        elapsed = gcBytes = 0;
        frames = gcFrames = 0;
        gcPeak = 0;
        worstMs = 0;
    }

    private static bool HasSample(ProfilerRecorder recorder) => recorder.Valid && recorder.Count > 0;
    private static string Counter(ProfilerRecorder recorder) => HasSample(recorder)
        ? recorder.LastValue.ToString("N0", CultureInfo.InvariantCulture) : "N/A";

    private void Update()
    {
        elapsed += Time.unscaledDeltaTime;
        frames++;
        worstMs = Mathf.Max(worstMs, Time.unscaledDeltaTime * 1000f);
        if (HasSample(gc))
        {
            long bytes = gc.LastValue;
            gcBytes += bytes;
            gcPeak = Math.Max(gcPeak, bytes);
            gcFrames++;
        }

        if (censusRequested)
        {
            censusRequested = false;
            RefreshCensus();
        }
        if (Time.realtimeSinceStartup < nextTextTime || elapsed <= 0) return;
        using (textMarker.Auto())
        {
            string gcText = gcFrames > 0
                ? $"{gcBytes / gcFrames / 1024.0:F2} KiB/frame mean, {gcPeak / 1024.0:F2} peak" : "N/A";
            SoundManager audio = SoundManager.Instance;
            string audioText = audio != null ? $"Audio pool: {audio.ActiveVoices}/{SoundManager.VoiceLimit} | peak {audio.PeakVoices} | skipped {audio.OutOfRangeSounds} | dropped {audio.DroppedSounds} | stolen {audio.StolenSounds}\n" : "";
            double botMs = PigBotSkill.ConsumeCpu(out int botCalls);
            string botText = $"Bot AI (host): {botMs / frames:F3} ms/frame | {botCalls / (double)frames:F1} bot updates/frame\n";
            content.text = $"PIG PERFORMANCE | {frames / elapsed:F1} FPS | {elapsed * 1000.0 / frames:F2} ms/frame\n" +
                $"Worst frame this window: {worstMs:F2} ms | 0.5 s windows\n" +
                $"Draws: {Counter(draws)} | Batches: {Counter(batches)} | Tris: {Counter(triangles)}\n" +
                $"GameObjects (counter): {Counter(objects)} | GC: {gcText}\n" + botText + audioText + censusText +
                (censusTime > 0 ? $"\nCensus snapshot age: {Time.realtimeSinceStartup - censusTime:F1} s" : "") +
                "\nCounters use completed frames; N/A means unavailable.\nReadout text allocates at 2 Hz; manual census allocates/scans.";
        }
        ResetWindow();
        nextTextTime = Time.realtimeSinceStartup + 0.5f;
    }

    [ContextMenu("Refresh Object Collider Audio Census (allocates)")]
    private void RefreshCensus()
    {
        using (censusMarker.Auto())
        {
            GameObject[] gameObjects = UnityEngine.Object.FindObjectsByType<GameObject>(FindObjectsInactive.Include);
            Collider[] colliders = UnityEngine.Object.FindObjectsByType<Collider>(FindObjectsInactive.Include);
            AudioSource[] sources = UnityEngine.Object.FindObjectsByType<AudioSource>(FindObjectsInactive.Include);
            AudioListener[] listeners = UnityEngine.Object.FindObjectsByType<AudioListener>(FindObjectsInactive.Include);
            int activeObjects = 0, enabledColliders = 0, playingSources = 0, enabledListeners = 0;
            foreach (GameObject go in gameObjects) if (go.activeInHierarchy) activeObjects++;
            foreach (Collider c in colliders) if (c.enabled && c.gameObject.activeInHierarchy) enabledColliders++;
            foreach (AudioSource s in sources) if (s.isActiveAndEnabled && s.isPlaying) playingSources++;
            foreach (AudioListener l in listeners) if (l.isActiveAndEnabled) enabledListeners++;
            censusText = $"Census GameObjects: {gameObjects.Length} total / {activeObjects} active\n" +
                $"Colliders: {colliders.Length} total / {enabledColliders} enabled\n" +
                $"AudioSources: {sources.Length} total / {playingSources} playing | Listeners: {enabledListeners}";
            censusTime = Time.realtimeSinceStartup;
            Debug.Log("[PigPerf census] " + censusText + "\nPlaying sources are a snapshot, not audio voice count. Exclude census frames from benchmarks.");
        }
    }

    private void OnGUI()
    {
        Matrix4x4 oldMatrix = GUI.matrix;
        Color oldColor = GUI.color;
        int oldDepth = GUI.depth;
        GUI.matrix = PigUI.Matrix;
        GUI.color = Color.white;
        GUI.depth = -1000;
        if (style == null) style = new GUIStyle(GUI.skin.label) { fontSize = 12, wordWrap = true };
        float width = Mathf.Min(660f, PigUI.Width - 16f);
        float y = Mathf.Max(8f, PigUI.Height - 260f);
        GUI.Box(new Rect(8f, y, width, 250f), GUIContent.none);
        GUI.Label(new Rect(16f, y + 8f, width - 16f, 205f), content, style);
        if (GUI.Button(new Rect(16f, y + 216f, 240f, 25f), "Refresh census (allocates)")) censusRequested = true;
        GUI.matrix = oldMatrix;
        GUI.color = oldColor;
        GUI.depth = oldDepth;
    }
}
#endif
