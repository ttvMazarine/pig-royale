using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

/// <summary>
/// Graphics presets (Low / Medium / High / Ultra) for render distance. Visual only: everything here changes what the
/// local camera draws (layer cull distances, LOD bias, shadow distance, far clip, chest visuals). Colliders, chests,
/// navigation and anything gameplay reads are never touched, and nothing is sent over the network.
/// </summary>
public static class PigRenderQuality
{
    public const int Low = 0, Medium = 1, High = 2, Ultra = 3;
    public static readonly string[] Names = { "LOW", "MEDIUM", "HIGH", "ULTRA" };
    private const string Pref = "PigGame_RenderPreset";

    //                                         Low    Medium  High   Ultra
    private static readonly float[] farClip  = { 1800f, 2000f, 2200f, 2600f };
    private static readonly float[] shadow   = { 15f,   25f,   35f,   60f };
    private static readonly float[] lodBias  = { 0.55f, 0.75f, 1f,    1.6f };
    private static readonly float[] small    = { 55f,   75f,   100f,  160f };   // crates, furniture-size solid props
    private static readonly float[] interior = { 40f,   55f,   70f,   110f };   // anything inside a building footprint
    private static readonly float[] medium   = { 140f,  190f,  250f,  420f };   // trim, windows, lamps, signs
    private static readonly float[] chest    = { 60f,   80f,   100f,  160f };   // loot chest visuals (never their colliders)

    public static int Current { get; private set; } = High;
    /// <summary>Bumped whenever the preset changes, so cameras re-apply their cull distances.</summary>
    public static int Version { get; private set; }
    private static bool loaded;

    public static float FarClip => farClip[Current];
    public static float ShadowDistance => shadow[Current];
    public static float ChestCullDistance => chest[Current];
    public static float LodBias => lodBias[Current];

    // (Application.isMobilePlatform, QualitySettings.names/GetQualityLevel, PlayerPrefs.GetInt(key) and
    //  Camera.layerCullSpherical are stripped from the shipped player, so only APIs it already contains are used here.)
    public static int DefaultForDevice() =>
        Application.platform == RuntimePlatform.Android || Application.platform == RuntimePlatform.IPhonePlayer ? Low : High;
    private static int appliedQualityLevel = -1;

    /// <summary>Loads the saved preset (or the device default) once and applies it.</summary>
    public static void ApplySaved()
    {
        if (loaded) return;
        loaded = true;
        int p = PlayerPrefs.GetInt(Pref, DefaultForDevice());
        Apply(p, false);
    }

    public static void Apply(int preset, bool save = true)
    {
        loaded = true;
        Current = Mathf.Clamp(preset, Low, Ultra);
        if (save) { PlayerPrefs.SetInt(Pref, Current); PlayerPrefs.Save(); }
        // The project has two quality levels (Mobile, PC); Low uses the Mobile pipeline settings.
        int level = Current == Low ? 0 : 1;
        if (appliedQualityLevel != level)
        {
            // On first launch High keeps the level the player already starts with (PC on desktop).
            if (appliedQualityLevel >= 0 || Current == Low) QualitySettings.SetQualityLevel(level, true);
            appliedQualityLevel = level;
        }
        QualitySettings.lodBias = lodBias[Current] * MobileMul(0.8f);
        QualitySettings.shadowDistance = PigPlatform.IsAndroid ? Mathf.Min(shadow[Current], 12f + 8f * Current) : shadow[Current];
        ApplyMobilePipeline();
        Version++;
    }

    /// <summary>Phones draw a bit less far than PC at the same preset (visual only).</summary>
    private static float MobileMul(float m) => PigPlatform.IsAndroid ? m : 1f;

    // Android player only (never in the Editor, where it would overwrite the asset): no HDR, lower render scale per preset.
    private static void ApplyMobilePipeline()
    {
        if (!PigPlatform.IsAndroid || Application.isEditor) return;
        if (!(GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset urp)) return;
        urp.supportsHDR = false;
        urp.renderScale = Current == Low ? 0.72f : Current == Medium ? 0.8f : Current == High ? 0.9f : 1f;
    }

    /// <summary>Per-layer spherical cull distances for one camera (0 = far clip).</summary>
    public static void ApplyToCamera(Camera cam)
    {
        if (cam == null) return;
        float[] d = new float[32];
        float m = MobileMul(0.8f);
        d[BlitzIslandGenerator.RenderLayerSmall] = small[Current] * m;
        d[BlitzIslandGenerator.RenderLayerInterior] = interior[Current] * m;
        d[BlitzIslandGenerator.RenderLayerMedium] = medium[Current] * m;
        cam.layerCullDistances = d;
        cam.farClipPlane = farClip[Current] * MobileMul(0.85f);
    }
}

/// <summary>
/// One per generated map: keeps the active camera's cull distances in sync with the preset and hides far loot chest
/// visuals (forceRenderingOff only; Renderer.enabled stays the chest's opened/closed state, colliders untouched).
/// </summary>
public sealed class PigRenderDistance : MonoBehaviour
{
    private BlitzIslandGenerator map;
    private Camera appliedCamera;
    private int appliedVersion = -1;
    private float nextChestCheck;

    public void Init(BlitzIslandGenerator owner) => map = owner;

    private void LateUpdate()
    {
        Camera cam = Camera.main;
        if (cam == null) return;
        if (cam != appliedCamera || appliedVersion != PigRenderQuality.Version)
        {
            PigRenderQuality.ApplyToCamera(cam);
            appliedCamera = cam;
            appliedVersion = PigRenderQuality.Version;
        }
        if (map != null) map.UpdateTerrainLods(cam.transform.position);
        if (Time.unscaledTime < nextChestCheck) return;
        nextChestCheck = Time.unscaledTime + 0.2f;
        UpdateChestVisuals(map, cam.transform.position);
    }

    /// <summary>Shows chests within the preset distance, hides the rest (5 m hysteresis so edges don't flicker).</summary>
    public static void UpdateChestVisuals(BlitzIslandGenerator owner, Vector3 viewer)
    {
        if (owner == null) return;
        float d = PigRenderQuality.ChestCullDistance;
        float hide = (d + 5f) * (d + 5f), show = (d - 5f) * (d - 5f);
        var chests = owner.lootChests;
        for (int i = 0; i < chests.Count; i++)
        {
            PigLootChest c = chests[i];
            if (c == null) continue;
            float sq = (c.transform.position - viewer).sqrMagnitude;
            if (c.IsDistanceCulled ? sq < show : sq > hide) c.SetDistanceCulled(!c.IsDistanceCulled);
        }
    }
}
