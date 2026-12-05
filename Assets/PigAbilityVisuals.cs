using UnityEngine;
using System.Collections.Generic;

/// <summary>
/// High-fidelity 3D procedural models and cinematic VFX for Pig Royale abilities.
/// Constructs detailed compound meshes (gourds, stems, carved faces, rocket fuselages,
/// tail fins, thrusters, and dual-layer shockwaves) with zero external assets needed.
/// </summary>
public static class PigAbilityVisuals
{
    // ======================== 1. CURSED PUMPKIN BOMB ========================

    public static void BuildPumpkinModel(GameObject root)
    {
        Color orangeCol = new Color(1.0f, 0.45f, 0.02f);
        Material pumpkinMat = PigGame.MakeMaterial(orangeCol, null, 0.35f, 0.05f);

        // A. 6-Lobe Ribbed Gourd Body
        for (int i = 0; i < 6; i++)
        {
            GameObject lobe = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            lobe.name = $"Lobe_{i}";
            lobe.transform.SetParent(root.transform, false);
            lobe.transform.localRotation = Quaternion.Euler(0f, i * 60f, 0f);
            lobe.transform.localPosition = lobe.transform.localRotation * new Vector3(0.18f, 0f, 0f);
            lobe.transform.localScale = new Vector3(0.56f, 0.95f, 0.88f);
            Object.Destroy(lobe.GetComponent<Collider>());
            lobe.GetComponent<Renderer>().material = pumpkinMat;
        }

        // Inner solid core
        GameObject core = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        core.name = "PumpkinCore";
        core.transform.SetParent(root.transform, false);
        core.transform.localScale = new Vector3(0.92f, 0.88f, 0.92f);
        Object.Destroy(core.GetComponent<Collider>());
        core.GetComponent<Renderer>().material = pumpkinMat;

        // B. Gnarled Green Stem & Vine Leaf
        GameObject stem = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        stem.name = "Stem";
        stem.transform.SetParent(root.transform, false);
        stem.transform.localPosition = new Vector3(0.04f, 0.48f, 0f);
        stem.transform.localRotation = Quaternion.Euler(14f, 25f, -10f);
        stem.transform.localScale = new Vector3(0.12f, 0.22f, 0.12f);
        Object.Destroy(stem.GetComponent<Collider>());
        stem.GetComponent<Renderer>().material = PigGame.MakeMaterial(new Color(0.22f, 0.45f, 0.15f), null, 0.2f);

        GameObject leaf = GameObject.CreatePrimitive(PrimitiveType.Cube);
        leaf.name = "VineLeaf";
        leaf.transform.SetParent(root.transform, false);
        leaf.transform.localPosition = new Vector3(0.14f, 0.42f, 0.06f);
        leaf.transform.localRotation = Quaternion.Euler(20f, -40f, 35f);
        leaf.transform.localScale = new Vector3(0.20f, 0.04f, 0.25f);
        Object.Destroy(leaf.GetComponent<Collider>());
        leaf.GetComponent<Renderer>().material = PigGame.MakeMaterial(new Color(0.25f, 0.72f, 0.18f), null, 0.4f);

        // C. Glowing Jack-O'-Lantern Face (Emissive Eyes & Jagged Smile)
        Material glowMat = PigGame.MakeMaterial(new Color(1f, 0.92f, 0.25f), null, 0.1f, 0f, new Color(1f, 0.8f, 0.1f) * 2.8f);

        // Left Eye
        GameObject leftEye = GameObject.CreatePrimitive(PrimitiveType.Cube);
        leftEye.name = "EyeLeft";
        leftEye.transform.SetParent(root.transform, false);
        leftEye.transform.localPosition = new Vector3(-0.16f, 0.14f, 0.46f);
        leftEye.transform.localRotation = Quaternion.Euler(15f, -18f, 45f);
        leftEye.transform.localScale = new Vector3(0.11f, 0.11f, 0.05f);
        Object.Destroy(leftEye.GetComponent<Collider>());
        leftEye.GetComponent<Renderer>().material = glowMat;

        // Right Eye
        GameObject rightEye = GameObject.CreatePrimitive(PrimitiveType.Cube);
        rightEye.name = "EyeRight";
        rightEye.transform.SetParent(root.transform, false);
        rightEye.transform.localPosition = new Vector3(0.16f, 0.14f, 0.46f);
        rightEye.transform.localRotation = Quaternion.Euler(15f, 18f, 45f);
        rightEye.transform.localScale = new Vector3(0.11f, 0.11f, 0.05f);
        Object.Destroy(rightEye.GetComponent<Collider>());
        rightEye.GetComponent<Renderer>().material = glowMat;

        // Jagged Carved Mouth
        GameObject mouthC = GameObject.CreatePrimitive(PrimitiveType.Cube);
        mouthC.name = "MouthCenter";
        mouthC.transform.SetParent(root.transform, false);
        mouthC.transform.localPosition = new Vector3(0f, -0.12f, 0.47f);
        mouthC.transform.localRotation = Quaternion.Euler(10f, 0f, 0f);
        mouthC.transform.localScale = new Vector3(0.26f, 0.06f, 0.05f);
        Object.Destroy(mouthC.GetComponent<Collider>());
        mouthC.GetComponent<Renderer>().material = glowMat;

        GameObject mouthL = GameObject.CreatePrimitive(PrimitiveType.Cube);
        mouthL.name = "MouthLeft";
        mouthL.transform.SetParent(root.transform, false);
        mouthL.transform.localPosition = new Vector3(-0.16f, -0.07f, 0.45f);
        mouthL.transform.localRotation = Quaternion.Euler(10f, -22f, 30f);
        mouthL.transform.localScale = new Vector3(0.14f, 0.05f, 0.05f);
        Object.Destroy(mouthL.GetComponent<Collider>());
        mouthL.GetComponent<Renderer>().material = glowMat;

        GameObject mouthR = GameObject.CreatePrimitive(PrimitiveType.Cube);
        mouthR.name = "MouthRight";
        mouthR.transform.SetParent(root.transform, false);
        mouthR.transform.localPosition = new Vector3(0.16f, -0.07f, 0.45f);
        mouthR.transform.localRotation = Quaternion.Euler(10f, 22f, -30f);
        mouthR.transform.localScale = new Vector3(0.14f, 0.05f, 0.05f);
        Object.Destroy(mouthR.GetComponent<Collider>());
        mouthR.GetComponent<Renderer>().material = glowMat;

        // D. Burning Fuse Cord with Glowing Spark Tip
        GameObject fuse = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        fuse.name = "Fuse";
        fuse.transform.SetParent(root.transform, false);
        fuse.transform.localPosition = new Vector3(-0.06f, 0.52f, -0.06f);
        fuse.transform.localRotation = Quaternion.Euler(-25f, -30f, 15f);
        fuse.transform.localScale = new Vector3(0.04f, 0.16f, 0.04f);
        Object.Destroy(fuse.GetComponent<Collider>());
        fuse.GetComponent<Renderer>().material = PigGame.MakeMaterial(new Color(0.6f, 0.5f, 0.35f), null, 0.1f);

        GameObject sparkTip = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        sparkTip.name = "SparkTip";
        sparkTip.transform.SetParent(root.transform, false);
        sparkTip.transform.localPosition = new Vector3(-0.10f, 0.65f, -0.10f);
        sparkTip.transform.localScale = Vector3.one * 0.12f;
        Object.Destroy(sparkTip.GetComponent<Collider>());
        sparkTip.GetComponent<Renderer>().material = PigGame.MakeMaterial(new Color(1f, 0.4f, 0f), null, 0.1f, 0f, new Color(1f, 0.5f, 0f) * 3f);
    }

    // ======================== 2. GOLDEN APPLE MISSILE ========================

    public static void BuildRocketModel(GameObject root)
    {
        Material goldMetal = PigGame.MakeMaterial(new Color(1f, 0.85f, 0.15f), null, 0.88f, 0.95f);
        Material redNoseMat = PigGame.MakeMaterial(new Color(0.92f, 0.18f, 0.18f), null, 0.80f, 0.70f);
        Material darkTrimMat = PigGame.MakeMaterial(new Color(0.15f, 0.18f, 0.22f), null, 0.50f, 0.60f);
        Material thrusterGlowMat = PigGame.MakeMaterial(new Color(0.2f, 0.85f, 1f), null, 0.1f, 0f, new Color(0.2f, 0.9f, 1f) * 2.5f);

        // A. Cylindrical Rocket Fuselage (pointing forward along Z)
        GameObject body = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        body.name = "RocketBody";
        body.transform.SetParent(root.transform, false);
        body.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
        body.transform.localScale = new Vector3(0.44f, 0.65f, 0.44f);
        Object.Destroy(body.GetComponent<Collider>());
        body.GetComponent<Renderer>().material = goldMetal;

        // B. Aerodynamic Nosecone
        GameObject nose = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        nose.name = "NoseCone";
        nose.transform.SetParent(root.transform, false);
        nose.transform.localPosition = new Vector3(0f, 0f, 0.72f);
        nose.transform.localScale = new Vector3(0.42f, 0.42f, 0.65f);
        Object.Destroy(nose.GetComponent<Collider>());
        nose.GetComponent<Renderer>().material = redNoseMat;

        // Nose Tip Pin (Pitot Tube)
        GameObject pin = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        pin.name = "PitotTube";
        pin.transform.SetParent(root.transform, false);
        pin.transform.localPosition = new Vector3(0f, 0f, 1.12f);
        pin.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
        pin.transform.localScale = new Vector3(0.04f, 0.18f, 0.04f);
        Object.Destroy(pin.GetComponent<Collider>());
        pin.GetComponent<Renderer>().material = darkTrimMat;

        // C. 4 Swept Tail Stabilizer Fins (Top, Bottom, Left, Right)
        float finSpan = 0.35f;
        float finZ = -0.50f;
        CreateFin(root, new Vector3(0f, finSpan, finZ), Quaternion.Euler(0f, 0f, 0f), redNoseMat);
        CreateFin(root, new Vector3(0f, -finSpan, finZ), Quaternion.Euler(0f, 0f, 180f), redNoseMat);
        CreateFin(root, new Vector3(finSpan, 0f, finZ), Quaternion.Euler(0f, 0f, -90f), redNoseMat);
        CreateFin(root, new Vector3(-finSpan, 0f, finZ), Quaternion.Euler(0f, 0f, 90f), redNoseMat);

        // D. Rear Exhaust Nozzle Bell & Glowing Thruster Core
        GameObject nozzle = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        nozzle.name = "ExhaustNozzle";
        nozzle.transform.SetParent(root.transform, false);
        nozzle.transform.localPosition = new Vector3(0f, 0f, -0.68f);
        nozzle.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
        nozzle.transform.localScale = new Vector3(0.36f, 0.12f, 0.36f);
        Object.Destroy(nozzle.GetComponent<Collider>());
        nozzle.GetComponent<Renderer>().material = darkTrimMat;

        GameObject core = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        core.name = "ThrusterCore";
        core.transform.SetParent(root.transform, false);
        core.transform.localPosition = new Vector3(0f, 0f, -0.76f);
        core.transform.localScale = new Vector3(0.24f, 0.24f, 0.18f);
        Object.Destroy(core.GetComponent<Collider>());
        core.GetComponent<Renderer>().material = thrusterGlowMat;

        // Apple Emblem / Leaf on mid-fuselage
        GameObject leaf = GameObject.CreatePrimitive(PrimitiveType.Cube);
        leaf.name = "AppleLeafEmblem";
        leaf.transform.SetParent(root.transform, false);
        leaf.transform.localPosition = new Vector3(0f, 0.24f, 0.15f);
        leaf.transform.localRotation = Quaternion.Euler(30f, 0f, 0f);
        leaf.transform.localScale = new Vector3(0.08f, 0.03f, 0.18f);
        Object.Destroy(leaf.GetComponent<Collider>());
        leaf.GetComponent<Renderer>().material = PigGame.MakeMaterial(new Color(0.2f, 0.85f, 0.35f), null, 0.5f);
    }

    private static void CreateFin(GameObject parent, Vector3 localPos, Quaternion localRot, Material mat)
    {
        GameObject fin = GameObject.CreatePrimitive(PrimitiveType.Cube);
        fin.name = "Fin";
        fin.transform.SetParent(parent.transform, false);
        fin.transform.localPosition = localPos;
        fin.transform.localRotation = localRot;
        fin.transform.localScale = new Vector3(0.035f, 0.30f, 0.38f);
        Object.Destroy(fin.GetComponent<Collider>());
        fin.GetComponent<Renderer>().material = mat;
    }

    // ======================== [E] ABILITY VISUALS ========================

    public const float RECON_SCAN_WALL_HEIGHT = 20f;
    public const float RECON_SCAN_WALL_GROW_SECONDS = 0.8f;
    public const float SATELLITE_SCAN_WALL_HEIGHT = 35f;
    public const float SATELLITE_SCAN_WALL_GROW_SECONDS = 1.4f;
    public const float SCAN_WALL_FADE_SECONDS = 0.3f;
    private static readonly Color ScanWallCoreColor = new Color(1f, 0.15f, 0.12f);
    private static readonly Color ScanWallStreakColor = new Color(1f, 0.55f, 0.48f);
    private static Texture2D scanWallTexture;
    private static Material scanWallMaterial;

    /// <summary>Purely visual Agent 67 ping, fixed at the activation position; no storm/gameplay hooks.</summary>
    public static void CreateScanWallVFX(Vector3 center, float maxRadius, float maxHeight, float growSeconds)
    {
        if (scanWallTexture == null) scanWallTexture = BuildScanWallTexture();
        if (scanWallMaterial == null)
        {
            // Sprites/Default is double-sided and multiplies the texture by per-vertex color/alpha.
            // Shared for all scans: no per-instance materials to leak or mutate during a fade.
            scanWallMaterial = MakeTranslucent(Color.white);
            scanWallMaterial.name = "ScanWallSharedMaterial";
            scanWallMaterial.mainTexture = scanWallTexture;
            scanWallMaterial.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent + 20;
        }

        GameObject wall = new GameObject("Agent67ScanWallVFX");
        wall.transform.position = center;
        wall.AddComponent<ScanWallAnimation>().Init(maxRadius, maxHeight, growSeconds, scanWallMaterial);
    }

    private static Texture2D BuildScanWallTexture()
    {
        const int size = 128;
        Texture2D texture = new Texture2D(size, size, TextureFormat.RGBA32, false)
        {
            name = "ScanWallRedStreaks",
            wrapMode = TextureWrapMode.Repeat,
            filterMode = FilterMode.Bilinear
        };
        Color[] pixels = new Color[size * size];
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float u = (float)x / size, v = (float)y / size;
                // Same stretched, swirling noise layers as the storm, in a red palette.
                float n1 = Mathf.PerlinNoise(u * 8f, v * 2f + Mathf.Sin(u * Mathf.PI * 2f) * 0.6f);
                float n2 = Mathf.PerlinNoise(u * 21f + 7.3f, v * 4f + 3.1f);
                float streak = Mathf.Clamp01(0.55f + (n1 - 0.5f) * 0.9f + (n2 - 0.5f) * 0.5f);
                float seam = Mathf.SmoothStep(0f, 1f, Mathf.Min(u, 1f - u) * 8f);
                float value = Mathf.Lerp(0.6f, streak, seam);
                Color color = Color.Lerp(ScanWallCoreColor, ScanWallStreakColor, value);
                color.a = Mathf.Lerp(0.55f, 1f, value);
                pixels[y * size + x] = color;
            }
        }
        texture.SetPixels(pixels);
        texture.Apply(false, true);
        return texture;
    }

    /// <summary>Holiday Blizzard Pig Ice Wall: a solid wall that blocks pigs and projectiles, then melts away.</summary>
    public static GameObject CreateIceWall(Vector3 groundPos, Quaternion rot, float duration)
    {
        Material iceMat = PigGame.MakeMaterial(new Color(0.70f, 0.90f, 1f), null, 0.95f, 0.1f, new Color(0.5f, 0.85f, 1f) * 0.9f);
        Material frostMat = PigGame.MakeMaterial(Color.white, null, 0.6f, 0f, new Color(0.85f, 0.95f, 1f));

        GameObject root = new GameObject("IceWall");
        root.transform.position = groundPos;
        root.transform.rotation = rot;

        const float width = PigAbilityStats.IceWallWidth, height = PigAbilityStats.IceWallHeight, depth = PigAbilityStats.IceWallDepth;   // buff (counter to War Pig's minigun): was 5.2 x 2.6 x 0.8
        GameObject wall = GameObject.CreatePrimitive(PrimitiveType.Cube);
        wall.name = "IceWallBlock";
        wall.transform.SetParent(root.transform, false);
        wall.transform.localPosition = new Vector3(0f, height * 0.5f, 0f);
        wall.transform.localScale = new Vector3(width, height, depth);
        wall.GetComponent<Renderer>().material = iceMat; // keeps its BoxCollider: this wall is solid

        // Jagged ice spikes along the top (visual only)
        const int spikes = 9;
        for (int i = 0; i < spikes; i++)
        {
            GameObject spike = GameObject.CreatePrimitive(PrimitiveType.Cube);
            spike.name = "IceSpike";
            spike.transform.SetParent(root.transform, false);
            float x = -width * 0.5f + 0.45f + i * ((width - 0.9f) / (spikes - 1));
            spike.transform.localPosition = new Vector3(x, height + 0.25f, 0f);
            spike.transform.localRotation = Quaternion.Euler(0f, 0f, 45f + i * 9f);
            spike.transform.localScale = new Vector3(0.55f, 0.55f, depth * 0.9f);
            Object.Destroy(spike.GetComponent<Collider>());
            spike.GetComponent<Renderer>().material = (i % 2 == 0) ? frostMat : iceMat;
        }

        root.AddComponent<TimedIceWallAnimation>().Init(duration);
        return root;
    }

    /// <summary>Aqua Pig Riptide Dash: short-lived water spray droplets.</summary>
    public static void SpawnWaterSpray(Vector3 pos)
    {
        Material sprayMat = PigGame.MakeMaterial(new Color(0.65f, 0.9f, 1f), null, 0.9f, 0f, new Color(0.4f, 0.8f, 1f));
        for (int i = 0; i < 2; i++)
        {
            GameObject drop = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            drop.name = "RiptideSpray";
            drop.transform.position = pos + UnityEngine.Random.insideUnitSphere * 0.5f;
            drop.transform.localScale = Vector3.one * UnityEngine.Random.Range(0.18f, 0.38f);
            Object.Destroy(drop.GetComponent<Collider>());
            drop.GetComponent<Renderer>().sharedMaterial = sprayMat;
            Object.Destroy(drop, 0.3f);
        }
    }

    // ======================== ULTIMATE MODEL LOADER (Assets/Abilities/Ultimates) ========================

    private static readonly Dictionary<string, GameObject> s_UltModelTemplates = new Dictionary<string, GameObject>();
    private static readonly Dictionary<string, float> s_UltModelMissingUntil = new Dictionary<string, float>();
    private static GameObject s_UltModelHolder;

    /// <summary>
    /// Instantiates the real art for an ult part if a file named &lt;baseName&gt;.glb / .fbx exists in the Ultimates folder
    /// (LiveAssets, StreamingAssets, or Assets/ in the Editor). Returns null if there's no file, so callers keep their
    /// placeholder. The model is parented to <paramref name="parent"/> with an identity local transform and no colliders.
    /// </summary>
    public static GameObject TryInstantiateUltModel(string baseName, Transform parent)
    {
        GameObject template = GetUltModelTemplate(baseName);
        if (template == null) return null;
        GameObject model = Object.Instantiate(template, parent, false);
        model.name = "UltModel_" + baseName;
        model.transform.localPosition = Vector3.zero;
        model.transform.localRotation = Quaternion.identity;
        model.transform.localScale = Vector3.one;
        model.SetActive(true);
        return model;
    }

    public static bool HasUltModel(string baseName) => GetUltModelTemplate(baseName) != null;

    /// <summary>Forget loaded/missing ult models (called when live-updated assets arrive).</summary>
    public static void ClearUltModelCache()
    {
        foreach (var kv in s_UltModelTemplates) if (kv.Value != null) Object.Destroy(kv.Value);
        s_UltModelTemplates.Clear();
        s_UltModelMissingUntil.Clear();
    }

    private static GameObject GetUltModelTemplate(string baseName)
    {
        if (string.IsNullOrEmpty(baseName)) return null;
        if (s_UltModelTemplates.TryGetValue(baseName, out GameObject cached) && cached != null) return cached;
        // Re-check missing files every few seconds so models dropped in during a session show up without a restart
        if (s_UltModelMissingUntil.TryGetValue(baseName, out float until) && Time.realtimeSinceStartup < until) return null;

        string path = FindUltModelPath(baseName);
        GameObject loaded = null;
        if (path != null)
        {
            try
            {
                loaded = path.EndsWith(".fbx", System.StringComparison.OrdinalIgnoreCase)
                    ? PigGame.LoadFbxFromDisk(path)
                    : PigGame.LoadVfxOrAbilityGlbFromPath(path);
            }
            catch (System.Exception ex)
            {
                Debug.LogWarning($"[PigAbilityVisuals] Could not load ult model {path}: {ex.Message}");
            }
        }

        if (loaded == null)
        {
            s_UltModelMissingUntil[baseName] = Time.realtimeSinceStartup + 5f;
            return null;
        }

        foreach (var col in loaded.GetComponentsInChildren<Collider>(true)) Object.DestroyImmediate(col);
        foreach (var cam in loaded.GetComponentsInChildren<Camera>(true)) Object.DestroyImmediate(cam.gameObject);
        foreach (var lt in loaded.GetComponentsInChildren<Light>(true)) Object.DestroyImmediate(lt);

        if (s_UltModelHolder == null)
        {
            s_UltModelHolder = new GameObject("UltModelTemplates");
            Object.DontDestroyOnLoad(s_UltModelHolder);
            s_UltModelHolder.SetActive(false);
        }
        loaded.transform.SetParent(s_UltModelHolder.transform, false);
        loaded.transform.localPosition = Vector3.zero;
        loaded.transform.localRotation = Quaternion.identity;
        s_UltModelTemplates[baseName] = loaded;
        return loaded;
    }

    private static string FindUltModelPath(string baseName)
    {
        string[] dirs =
        {
            System.IO.Path.Combine(Application.persistentDataPath, "LiveAssets", "Abilities", "Ultimates"),
            System.IO.Path.Combine(PigStreamingAssets.Root, "Abilities", "Ultimates"),
            System.IO.Path.Combine(Application.dataPath, "Abilities", "Ultimates")
        };
        string[] exts = { ".glb", ".fbx" };
        for (int d = 0; d < dirs.Length; d++)
        {
            for (int e = 0; e < exts.Length; e++)
            {
                string candidate = System.IO.Path.Combine(dirs[d], baseName + exts[e]);
                if (System.IO.File.Exists(candidate)) return candidate;
            }
        }
        return null;
    }

    /// <summary>Wraps a model in a root object (used where callers scale/position the returned root).</summary>
    private static GameObject WrapUltModel(string rootName, Transform parent, GameObject model, Vector3 modelScale)
    {
        GameObject root = new GameObject(rootName);
        if (parent != null) root.transform.SetParent(parent, false);
        model.transform.SetParent(root.transform, false);
        model.transform.localScale = modelScale;
        return root;
    }

    // ======================== AGENT 67 ULT: SATELLITE STRIKE (PLACEHOLDER ART) ========================

    /// <summary>Hollow ring made of thin segments lying flat on the ground.</summary>
    private static GameObject BuildGroundRing(Transform parent, float radius, Material mat, float thickness = 0.12f, int segments = 32)
    {
        GameObject ring = new GameObject("GroundRing");
        ring.transform.SetParent(parent, false);
        float segLen = (2f * Mathf.PI * radius) / segments * 1.08f;
        for (int i = 0; i < segments; i++)
        {
            float a = i * Mathf.PI * 2f / segments;
            GameObject seg = GameObject.CreatePrimitive(PrimitiveType.Cube);
            seg.name = "RingSeg";
            seg.transform.SetParent(ring.transform, false);
            seg.transform.localPosition = new Vector3(Mathf.Cos(a) * radius, 0.06f, Mathf.Sin(a) * radius);
            seg.transform.localRotation = Quaternion.Euler(0f, -a * Mathf.Rad2Deg, 0f);
            seg.transform.localScale = new Vector3(thickness, 0.04f, segLen);
            Object.Destroy(seg.GetComponent<Collider>());
            seg.GetComponent<Renderer>().sharedMaterial = mat;
        }
        return ring;
    }

    /// <summary>Aiming preview that follows the crosshair while choosing where to drop the strike.</summary>
    public static GameObject CreateSatelliteAimMarker(float radius)
    {
        GameObject aimModel = TryInstantiateUltModel("ult_67_aim_marker", null);
        if (aimModel != null) return WrapUltModel("SatelliteAimMarker", null, aimModel, new Vector3(radius, 1f, radius));

        Material red = PigGame.MakeMaterial(new Color(1f, 0.15f, 0.12f), null, 0.1f, 0f, new Color(1f, 0.1f, 0.05f) * 2.5f);
        GameObject root = new GameObject("SatelliteAimMarker");
        BuildGroundRing(root.transform, radius, red, 0.14f);

        // Crosshair bars in the centre
        for (int i = 0; i < 2; i++)
        {
            GameObject bar = GameObject.CreatePrimitive(PrimitiveType.Cube);
            bar.name = "AimCross";
            bar.transform.SetParent(root.transform, false);
            bar.transform.localPosition = new Vector3(0f, 0.07f, 0f);
            bar.transform.localRotation = Quaternion.Euler(0f, i * 90f, 0f);
            bar.transform.localScale = new Vector3(0.12f, 0.04f, radius * 0.6f);
            Object.Destroy(bar.GetComponent<Collider>());
            bar.GetComponent<Renderer>().sharedMaterial = red;
        }
        return root;
    }

    /// <summary>Red warning circle (outer ring + growing inner disc + thin targeting laser from the sky).</summary>
    public static GameObject CreateSatelliteWarningCircle(Transform parent, float radius, out Transform growingDisc)
    {
        // Optional satellite hovering above the target during the warning
        GameObject satellite = TryInstantiateUltModel("ult_67_satellite", parent);
        if (satellite != null) satellite.transform.localPosition = new Vector3(0f, 45f, 0f);

        GameObject warnModel = TryInstantiateUltModel("ult_67_warning_circle", null);
        if (warnModel != null)
        {
            GameObject warnRoot = WrapUltModel("SatelliteWarning", parent, warnModel, new Vector3(radius, 1f, radius));
            if (satellite != null) satellite.transform.SetParent(warnRoot.transform, true); // removed with the warning
            growingDisc = null; // SatelliteStrikeZone pulses the whole model instead of growing a disc
            return warnRoot;
        }

        Material red = PigGame.MakeMaterial(new Color(1f, 0.12f, 0.1f), null, 0.1f, 0f, new Color(1f, 0.1f, 0.05f) * 3f);
        Material darkRed = PigGame.MakeMaterial(new Color(0.55f, 0.04f, 0.04f), null, 0.1f, 0f, new Color(0.6f, 0.02f, 0.02f));

        GameObject root = new GameObject("SatelliteWarning");
        root.transform.SetParent(parent, false);
        // Ring and growing disc are draped on the surface (stairs, slopes, roofs)
        PigGroundDecal.CreateRing(root.transform, root.transform.position, radius, 0.2f, red, "GroundRing");
        PigGroundDecal disc = PigGroundDecal.CreateDisc(root.transform, root.transform.position, radius, darkRed, "WarningDisc");
        disc.SetRadiusScale(0.01f);
        growingDisc = disc.transform;

        GameObject guide = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        guide.name = "TargetingLaser";
        guide.transform.SetParent(root.transform, false);
        guide.transform.localPosition = new Vector3(0f, 30f, 0f);
        guide.transform.localScale = new Vector3(0.12f, 30f, 0.12f);
        Object.Destroy(guide.GetComponent<Collider>());
        guide.GetComponent<Renderer>().sharedMaterial = red;
        if (satellite != null) satellite.transform.SetParent(root.transform, true);
        return root;
    }

    /// <summary>The orbital laser column itself (scaled down by SatelliteStrikeZone as it fades).</summary>
    public static GameObject CreateSatelliteBeam(Transform parent, float radius)
    {
        GameObject beamModel = TryInstantiateUltModel("ult_67_laser_beam", null);
        GameObject impactModel = TryInstantiateUltModel("ult_67_impact", null);
        if (beamModel != null || impactModel != null)
        {
            GameObject modelRoot = new GameObject("SatelliteBeam");
            modelRoot.transform.SetParent(parent, false);
            if (beamModel != null)
            {
                beamModel.transform.SetParent(modelRoot.transform, false);
                beamModel.transform.localScale = new Vector3(radius, 1f, radius);
            }
            if (impactModel != null)
            {
                impactModel.transform.SetParent(modelRoot.transform, false);
                impactModel.transform.localScale = new Vector3(radius, 1f, radius);
            }
            if (beamModel != null && impactModel != null) return modelRoot;
            // Only one part has real art: build the placeholder for the other part alongside it
            BuildSatelliteBeamPlaceholder(modelRoot.transform, radius, includeBeam: beamModel == null, includeScorch: impactModel == null);
            return modelRoot;
        }
        return BuildSatelliteBeamPlaceholder(parent, radius, includeBeam: true, includeScorch: true);
    }

    private static GameObject BuildSatelliteBeamPlaceholder(Transform parent, float radius, bool includeBeam, bool includeScorch)
    {
        Material core = PigGame.MakeMaterial(new Color(1f, 0.95f, 0.9f), null, 0.1f, 0f, Color.white * 4f);
        Material outer = PigGame.MakeMaterial(new Color(1f, 0.2f, 0.12f), null, 0.1f, 0f, new Color(1f, 0.15f, 0.08f) * 3f);

        GameObject root = new GameObject("SatelliteBeam");
        root.transform.SetParent(parent, false);

        if (includeBeam)
        {
            GameObject outerBeam = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            outerBeam.name = "BeamOuter";
            outerBeam.transform.SetParent(root.transform, false);
            outerBeam.transform.localPosition = new Vector3(0f, 40f, 0f);
            outerBeam.transform.localScale = new Vector3(radius * 0.9f, 40f, radius * 0.9f);
            Object.Destroy(outerBeam.GetComponent<Collider>());
            outerBeam.GetComponent<Renderer>().sharedMaterial = outer;

            GameObject coreBeam = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            coreBeam.name = "BeamCore";
            coreBeam.transform.SetParent(root.transform, false);
            coreBeam.transform.localPosition = new Vector3(0f, 40f, 0f);
            coreBeam.transform.localScale = new Vector3(radius * 0.4f, 40.5f, radius * 0.4f);
            Object.Destroy(coreBeam.GetComponent<Collider>());
            coreBeam.GetComponent<Renderer>().sharedMaterial = core;
        }

        if (includeScorch)
        {
            PigGroundDecal.CreateDisc(root.transform, root.transform.position, radius, outer, "ImpactScorch");
        }
        return root;
    }

    // ======================== ANGEL PIG ULT: HEAVEN'S HALO ========================

    public static GameObject CreateHeavensHaloVisual(Transform parent, float radius)
    {
        // Use the Angel's Holy Shield art/materials, expanded to the ult's existing ground radius.
        GameObject holyShieldModel = PigGame.LoadAbilityModel("Celestial angel pig ability.glb");
        if (holyShieldModel != null)
        {
            GameObject shieldRoot = new GameObject("HaloVisual");
            shieldRoot.transform.SetParent(parent, false);
            holyShieldModel.transform.SetParent(shieldRoot.transform, false);
            holyShieldModel.transform.localPosition = new Vector3(0f, 0.06f, 0f);
            holyShieldModel.transform.localRotation = Quaternion.identity;
            holyShieldModel.transform.localScale = Vector3.one * 1.25f;

            GlbNodeAnimationPlayer animation = holyShieldModel.GetComponent<GlbNodeAnimationPlayer>();
            if (animation != null)
            {
                animation.animTime = 1.15f;
                animation.EvaluateAtTime(1.15f);
            }

            Bounds bounds = PigGame.GetModelBounds(holyShieldModel);
            float horizontalSpan = Mathf.Max(bounds.size.x, bounds.size.z);
            if (horizontalSpan > 0.001f)
            {
                float expansion = radius * 2f / horizontalSpan;
                // Expand the ground circles without turning the light column into a giant tower.
                holyShieldModel.transform.localScale = new Vector3(1.25f * expansion, 1.25f, 1.25f * expansion);
            }
            foreach (Collider collider in holyShieldModel.GetComponentsInChildren<Collider>(true))
            {
                collider.enabled = false;
                Object.Destroy(collider);
            }
            return shieldRoot;
        }

        GameObject haloModel = TryInstantiateUltModel("ult_angel_halo_ring", null);
        if (haloModel != null) return WrapUltModel("HaloVisual", parent, haloModel, new Vector3(radius, 1f, radius));

        Material gold = PigGame.MakeMaterial(new Color(1f, 0.86f, 0.3f), null, 0.6f, 0.4f, new Color(1f, 0.8f, 0.25f) * 3f);
        Material softGold = PigGame.MakeMaterial(new Color(1f, 0.95f, 0.7f), null, 0.2f, 0f, new Color(1f, 0.92f, 0.6f) * 0.8f);

        GameObject root = new GameObject("HaloVisual");
        root.transform.SetParent(parent, false);
        // Rings and glowing disc are draped on the surface (stairs, slopes, roofs)
        PigGroundDecal.CreateRing(root.transform, root.transform.position, radius, 0.3f, gold, "GroundRing");
        PigGroundDecal.CreateRing(root.transform, root.transform.position, radius * 0.96f, 0.1f, softGold, "GroundRingInner");
        PigGroundDecal.CreateDisc(root.transform, root.transform.position, radius, softGold, "HaloGlowDisc");

        // 8 thin light pillars around the edge + floating motes
        for (int i = 0; i < 8; i++)
        {
            float a = i * Mathf.PI * 2f / 8f;
            GameObject pillar = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            pillar.name = "HaloPillar";
            pillar.transform.SetParent(root.transform, false);
            pillar.transform.localPosition = new Vector3(Mathf.Cos(a) * radius, 2.5f, Mathf.Sin(a) * radius);
            pillar.transform.localScale = new Vector3(0.12f, 2.5f, 0.12f);
            Object.Destroy(pillar.GetComponent<Collider>());
            pillar.GetComponent<Renderer>().sharedMaterial = gold;

            GameObject mote = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            mote.name = "HaloMote";
            mote.transform.SetParent(root.transform, false);
            float a2 = a + 0.39f;
            mote.transform.localPosition = new Vector3(Mathf.Cos(a2) * radius * 0.6f, 1.2f + (i % 3) * 0.6f, Mathf.Sin(a2) * radius * 0.6f);
            mote.transform.localScale = Vector3.one * 0.25f;
            Object.Destroy(mote.GetComponent<Collider>());
            mote.GetComponent<Renderer>().sharedMaterial = softGold;
        }
        return root;
    }

    // ======================== AQUA PIG ULT: TSUNAMI (PLACEHOLDER ART) ========================

    /// <summary>Swirling water column around the Aqua Pig during the wind-up (scaled up by TsunamiWave).</summary>
    public static GameObject CreateTsunamiWindupVisual(Transform parent)
    {
        GameObject windupModel = TryInstantiateUltModel("ult_aqua_windup", null);
        if (windupModel != null) return WrapUltModel("TsunamiWindup", parent, windupModel, Vector3.one);

        Material water = PigGame.MakeMaterial(new Color(0.2f, 0.62f, 0.95f), null, 0.95f, 0.05f, new Color(0.15f, 0.55f, 1f) * 1.4f);
        Material foam = PigGame.MakeMaterial(new Color(0.9f, 0.97f, 1f), null, 0.9f, 0f, new Color(0.85f, 0.95f, 1f) * 1.2f);
        GameObject root = new GameObject("TsunamiWindup");
        root.transform.SetParent(parent, false);
        for (int i = 0; i < 10; i++)
        {
            float a = i * Mathf.PI * 2f / 10f;
            GameObject col = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            col.name = "WaterSpout";
            col.transform.SetParent(root.transform, false);
            col.transform.localPosition = new Vector3(Mathf.Cos(a) * 1.4f, 1f, Mathf.Sin(a) * 1.4f);
            col.transform.localScale = new Vector3(0.35f, 1f, 0.35f);
            Object.Destroy(col.GetComponent<Collider>());
            col.GetComponent<Renderer>().sharedMaterial = (i % 3 == 0) ? foam : water;
        }
        return root;
    }

    /// <summary>The travelling wave: a gently curved wall of water with a foam crest. Pivot is at its base centre.</summary>
    public static GameObject CreateTsunamiWaveVisual(Transform parent, float width, float height)
    {
        GameObject waveModel = TryInstantiateUltModel("ult_aqua_wave", null);
        if (waveModel != null) return WrapUltModel("TsunamiWave", parent, waveModel, new Vector3(width, height / 1.6f, 1f));

        Material water = PigGame.MakeMaterial(new Color(0.15f, 0.52f, 0.9f), null, 0.95f, 0.05f, new Color(0.1f, 0.45f, 0.95f) * 1.1f);
        Material foam = PigGame.MakeMaterial(new Color(0.92f, 0.98f, 1f), null, 0.9f, 0f, new Color(0.85f, 0.95f, 1f) * 1.3f);
        GameObject root = new GameObject("TsunamiWave");
        root.transform.SetParent(parent, false);

        const int segments = 9;
        float segW = width / segments;
        float depth = Mathf.Max(1.3f, height * 0.45f);   // the wall thickens as the wave gets taller
        const float frontZ = 0.65f;                      // front face stays on the hit sweep line
        for (int i = 0; i < segments; i++)
        {
            float x = -width * 0.5f + segW * (i + 0.5f);
            float bulge = (1f - Mathf.Pow(x / (width * 0.5f), 2f)) * 1.2f; // centre leads slightly

            GameObject seg = GameObject.CreatePrimitive(PrimitiveType.Cube);
            seg.name = "WaveBody";
            seg.transform.SetParent(root.transform, false);
            seg.transform.localPosition = new Vector3(x, height * 0.5f, bulge + frontZ - depth * 0.5f);
            seg.transform.localRotation = Quaternion.Euler(-12f, 0f, 0f);
            seg.transform.localScale = new Vector3(segW * 1.05f, height, depth);
            Object.Destroy(seg.GetComponent<Collider>());
            seg.GetComponent<Renderer>().sharedMaterial = water;

            // Foam crest curling over the front edge
            GameObject crest = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            crest.name = "WaveCrest";
            crest.transform.SetParent(root.transform, false);
            crest.transform.localPosition = new Vector3(x, height, bulge + frontZ - depth * 0.15f);
            crest.transform.localScale = new Vector3(segW * 1.1f, Mathf.Max(0.45f, height * 0.22f), Mathf.Max(0.8f, depth * 0.7f));
            Object.Destroy(crest.GetComponent<Collider>());
            crest.GetComponent<Renderer>().sharedMaterial = foam;
        }
        return root;
    }

    // ======================== ULTS 3-7: SHARED PLACEHOLDER VISUALS ========================

    /// <summary>See-through tinted material (Sprites/Default, same shader as the force field) for domes/walls/glows.</summary>
    public static Material MakeTranslucent(Color rgba)
    {
        Shader sh = Shader.Find("Sprites/Default") ?? Shader.Find("Unlit/Transparent");
        if (sh == null) return PigGame.MakeMaterial(rgba, null, 0.2f);
        Material m = new Material(sh);
        m.color = rgba;
        if (m.HasProperty("_Color")) m.SetColor("_Color", rgba);
        m.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent + 5;
        return m;
    }

    private static readonly Dictionary<Color, Material> s_TranslucentCache = new Dictionary<Color, Material>();
    private static Material CachedTranslucent(Color rgba)
    {
        if (!s_TranslucentCache.TryGetValue(rgba, out Material m) || m == null)
        {
            m = MakeTranslucent(rgba);
            s_TranslucentCache[rgba] = m;
        }
        return m;
    }

    /// <summary>Ice block around a frozen pig (Whiteout end freeze).</summary>
    public static GameObject CreateFrozenIceBlock(Transform parent)
    {
        GameObject iceModel = TryInstantiateUltModel("ult_holiday_ice_block", parent);
        if (iceModel != null) return iceModel; // pivot at the feet

        GameObject ice = GameObject.CreatePrimitive(PrimitiveType.Cube);
        ice.name = "FrozenIceBlock";
        ice.transform.SetParent(parent, false);
        ice.transform.localPosition = new Vector3(0f, 1.0f, 0f);
        ice.transform.localScale = new Vector3(2.2f, 2.2f, 2.2f);
        Object.Destroy(ice.GetComponent<Collider>());
        ice.GetComponent<Renderer>().sharedMaterial = CachedTranslucent(new Color(0.6f, 0.9f, 1f, 0.45f));
        return ice;
    }

    /// <summary>Boss Untouchable: gold armor shell + a faint ring showing the squad aura radius.</summary>
    public static GameObject CreateUntouchableAura(Transform parent, float auraRadius)
    {
        GameObject root = new GameObject("UntouchableAura");
        root.transform.SetParent(parent, false);

        if (TryInstantiateUltModel("ult_boss_armor", root.transform) == null)
        {
            GameObject shell = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            shell.name = "GoldArmorShell";
            shell.transform.SetParent(root.transform, false);
            shell.transform.localPosition = new Vector3(0f, 1.1f, 0f);
            shell.transform.localScale = new Vector3(2.6f, 2.8f, 2.6f);
            Object.Destroy(shell.GetComponent<Collider>());
            shell.GetComponent<Renderer>().sharedMaterial = CachedTranslucent(new Color(1f, 0.8f, 0.25f, 0.28f));
        }

        GameObject auraRingModel = TryInstantiateUltModel("ult_boss_aura_ring", root.transform);
        if (auraRingModel != null)
        {
            auraRingModel.transform.localScale = new Vector3(auraRadius, 1f, auraRadius);
        }
        else
        {
            Material gold = PigGame.MakeMaterial(new Color(1f, 0.82f, 0.25f), null, 0.9f, 0.9f, new Color(1f, 0.75f, 0.2f) * 1.5f);
            BuildGroundRing(root.transform, auraRadius, gold, 0.08f, 36);
        }
        return root;
    }

    /// <summary>Hotrod Demolition Derby: front ram bumper + twin exhaust flames.</summary>
    public static GameObject CreateDerbyKit(Transform parent)
    {
        GameObject kitModel = TryInstantiateUltModel("ult_hotrod_ram_kit", parent);
        if (kitModel != null) return kitModel;

        Material metal = PigGame.MakeMaterial(new Color(0.25f, 0.25f, 0.28f), null, 0.8f, 0.9f);
        Material flame = PigGame.MakeMaterial(new Color(1f, 0.5f, 0.08f), null, 0.1f, 0f, new Color(1f, 0.45f, 0.05f) * 3f);
        GameObject root = new GameObject("DerbyKit");
        root.transform.SetParent(parent, false);

        GameObject bumper = GameObject.CreatePrimitive(PrimitiveType.Cube);
        bumper.name = "RamBumper";
        bumper.transform.SetParent(root.transform, false);
        bumper.transform.localPosition = new Vector3(0f, 0.55f, 1.45f);
        bumper.transform.localScale = new Vector3(2.0f, 0.5f, 0.25f);
        Object.Destroy(bumper.GetComponent<Collider>());
        bumper.GetComponent<Renderer>().sharedMaterial = metal;

        for (int i = -1; i <= 1; i += 2)
        {
            GameObject spike = GameObject.CreatePrimitive(PrimitiveType.Cube);
            spike.name = "BumperSpike";
            spike.transform.SetParent(root.transform, false);
            spike.transform.localPosition = new Vector3(i * 0.6f, 0.55f, 1.7f);
            spike.transform.localRotation = Quaternion.Euler(0f, 45f, 0f);
            spike.transform.localScale = new Vector3(0.3f, 0.3f, 0.3f);
            Object.Destroy(spike.GetComponent<Collider>());
            spike.GetComponent<Renderer>().sharedMaterial = metal;

            GameObject fx = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            fx.name = "ExhaustFlame";
            fx.transform.SetParent(root.transform, false);
            fx.transform.localPosition = new Vector3(i * 0.45f, 0.5f, -1.5f);
            fx.transform.localScale = new Vector3(0.35f, 0.35f, 0.9f);
            Object.Destroy(fx.GetComponent<Collider>());
            fx.GetComponent<Renderer>().sharedMaterial = flame;
        }
        return root;
    }

    /// <summary>Whiteout: translucent snow dome + frosty ground ring. Scaled up by WhiteoutDome as it forms.</summary>
    public static GameObject CreateWhiteoutDomeVisual(Transform parent, float radius)
    {
        GameObject root = new GameObject("WhiteoutVisual");
        root.transform.SetParent(parent, false);

        GameObject domeModel = TryInstantiateUltModel("ult_holiday_snow_dome", root.transform);
        if (domeModel != null)
        {
            domeModel.transform.localScale = Vector3.one * radius;
        }
        else
        {
            GameObject dome = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            dome.name = "SnowDome";
            dome.transform.SetParent(root.transform, false);
            dome.transform.localScale = Vector3.one * radius * 2f;
            Object.Destroy(dome.GetComponent<Collider>());
            dome.GetComponent<Renderer>().sharedMaterial = CachedTranslucent(new Color(0.88f, 0.95f, 1f, 0.22f));
        }

        Material frost = PigGame.MakeMaterial(new Color(0.85f, 0.95f, 1f), null, 0.6f, 0f, new Color(0.7f, 0.9f, 1f));
        BuildGroundRing(root.transform, radius, frost, 0.25f, 44);
        return root;
    }

    public static void SpawnSnowflake(Vector3 pos)
    {
        GameObject flake = TryInstantiateUltModel("ult_holiday_snowflake", null);
        if (flake != null)
        {
            flake.transform.position = pos;
            flake.transform.rotation = UnityEngine.Random.rotation;
        }
        else
        {
            Material snow = PigGame.MakeMaterial(Color.white, null, 0.3f, 0f, new Color(0.9f, 0.95f, 1f));
            flake = GameObject.CreatePrimitive(PrimitiveType.Cube);
            flake.name = "Snowflake";
            flake.transform.position = pos;
            flake.transform.rotation = UnityEngine.Random.rotation;
            flake.transform.localScale = Vector3.one * UnityEngine.Random.Range(0.08f, 0.16f);
            Object.Destroy(flake.GetComponent<Collider>());
            flake.GetComponent<Renderer>().sharedMaterial = snow;
        }
        Rigidbody rb = flake.AddComponent<Rigidbody>();
        rb.useGravity = false;
        rb.linearVelocity = new Vector3(UnityEngine.Random.Range(-1.5f, 1.5f), -4f, UnityEngine.Random.Range(-1.5f, 1.5f));
        rb.detectCollisions = false;
        Object.Destroy(flake, 2.2f);
    }

    /// <summary>Showdown ring at radius 1 (ShowdownRing scales X/Z by the current radius): amber wall + rope ring.</summary>
    public static GameObject CreateShowdownRingVisual(Transform parent)
    {
        GameObject ringModel = TryInstantiateUltModel("ult_cowboy_ring", null);
        if (ringModel != null) return WrapUltModel("ShowdownVisual", parent, ringModel, Vector3.one); // root is scaled to the ring radius

        GameObject root = new GameObject("ShowdownVisual");
        root.transform.SetParent(parent, false);

        GameObject wall = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        wall.name = "ShowdownWall";
        wall.transform.SetParent(root.transform, false);
        wall.transform.localPosition = new Vector3(0f, 1.6f, 0f);
        wall.transform.localScale = new Vector3(2f, 1.6f, 2f);
        Object.Destroy(wall.GetComponent<Collider>());
        wall.GetComponent<Renderer>().sharedMaterial = CachedTranslucent(new Color(1f, 0.65f, 0.2f, 0.18f));

        Material rope = PigGame.MakeMaterial(new Color(0.75f, 0.55f, 0.28f), null, 0.3f);
        GameObject ring = BuildGroundRing(root.transform, 1f, rope, 0.04f, 40);
        ring.transform.localPosition = new Vector3(0f, 1.0f, 0f);
        return root;
    }

    /// <summary>Lasso rope with its pivot at one end, stretched along +Y by StretchRope.</summary>
    public static GameObject CreateLassoRope()
    {
        GameObject root = new GameObject("ShowdownLassoRope");
        UltRopeMarker marker = root.AddComponent<UltRopeMarker>();

        GameObject ropeModel = TryInstantiateUltModel("ult_cowboy_lasso_rope", root.transform);
        if (ropeModel != null)
        {
            marker.unitLength = 1f; // model is built 1m long along +Y
            return root;
        }

        GameObject rope = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        rope.name = "RopePlaceholder";
        rope.transform.SetParent(root.transform, false);
        rope.transform.localPosition = new Vector3(0f, 1f, 0f);   // cylinder spans y = 0..2
        rope.transform.localScale = new Vector3(0.07f, 1f, 0.07f);
        Object.Destroy(rope.GetComponent<Collider>());
        rope.GetComponent<Renderer>().sharedMaterial = PigGame.MakeMaterial(new Color(0.8f, 0.6f, 0.3f), null, 0.3f);
        marker.unitLength = 2f;
        return root;
    }

    public static void StretchRope(GameObject rope, Vector3 a, Vector3 b)
    {
        if (rope == null) return;
        UltRopeMarker marker = rope.GetComponent<UltRopeMarker>();
        float unit = marker != null ? Mathf.Max(0.01f, marker.unitLength) : 2f;
        Vector3 dir = b - a;
        rope.transform.position = a;
        rope.transform.rotation = dir.sqrMagnitude > 0.001f ? Quaternion.FromToRotation(Vector3.up, dir.normalized) : Quaternion.identity;
        rope.transform.localScale = new Vector3(1f, dir.magnitude / unit, 1f);
    }

    // ======================== AQUA PIG: TIDAL BUBBLE TORPEDO ========================

    public static void BuildTidalBubbleModel(GameObject root)
    {
        Material waterMat = PigGame.MakeMaterial(new Color(0.30f, 0.72f, 0.98f), null, 0.95f, 0.05f, new Color(0.2f, 0.65f, 1f) * 1.2f);
        Material foamMat = PigGame.MakeMaterial(new Color(0.88f, 0.97f, 1f), null, 0.9f, 0f, new Color(0.8f, 0.95f, 1f) * 1.5f);
        Material brassMat = PigGame.MakeMaterial(new Color(0.78f, 0.58f, 0.24f), null, 0.85f, 0.9f);

        // Core water sphere
        GameObject core = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        core.name = "BubbleCore";
        core.transform.SetParent(root.transform, false);
        core.transform.localScale = Vector3.one * 1.0f;
        Object.Destroy(core.GetComponent<Collider>());
        core.GetComponent<Renderer>().material = waterMat;

        // Brass diving-helmet porthole ring around the bubble (matches the Aqua Pig's suit)
        GameObject ring = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        ring.name = "BrassPortholeRing";
        ring.transform.SetParent(root.transform, false);
        ring.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
        ring.transform.localScale = new Vector3(1.08f, 0.05f, 1.08f);
        Object.Destroy(ring.GetComponent<Collider>());
        ring.GetComponent<Renderer>().material = brassMat;

        // Glossy highlight + small orbiting foam bubbles
        GameObject shine = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        shine.name = "BubbleHighlight";
        shine.transform.SetParent(root.transform, false);
        shine.transform.localPosition = new Vector3(-0.22f, 0.26f, 0.30f);
        shine.transform.localScale = Vector3.one * 0.22f;
        Object.Destroy(shine.GetComponent<Collider>());
        shine.GetComponent<Renderer>().material = foamMat;

        for (int i = 0; i < 5; i++)
        {
            float a = i * Mathf.PI * 2f / 5f;
            GameObject mini = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            mini.name = "FoamBubble";
            mini.transform.SetParent(root.transform, false);
            mini.transform.localPosition = new Vector3(Mathf.Cos(a) * 0.62f, Mathf.Sin(a) * 0.62f, -0.25f);
            mini.transform.localScale = Vector3.one * (0.12f + 0.03f * i);
            Object.Destroy(mini.GetComponent<Collider>());
            mini.GetComponent<Renderer>().material = foamMat;
        }
    }

    // ======================== BOSS PIG: MONEY BAG ========================

    public static void BuildMoneyBagModel(GameObject root)
    {
        Material sackMat = PigGame.MakeMaterial(new Color(0.62f, 0.50f, 0.32f), null, 0.15f);
        Material ropeMat = PigGame.MakeMaterial(new Color(0.35f, 0.24f, 0.12f), null, 0.2f);
        Material goldMat = PigGame.MakeMaterial(new Color(1f, 0.84f, 0.18f), null, 0.92f, 0.95f, new Color(1f, 0.8f, 0.2f) * 0.8f);

        // Round sack body
        GameObject sack = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        sack.name = "MoneySack";
        sack.transform.SetParent(root.transform, false);
        sack.transform.localScale = new Vector3(0.95f, 0.85f, 0.95f);
        Object.Destroy(sack.GetComponent<Collider>());
        sack.GetComponent<Renderer>().material = sackMat;

        // Gathered neck + rope tie + top flare
        GameObject neck = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        neck.name = "SackNeck";
        neck.transform.SetParent(root.transform, false);
        neck.transform.localPosition = new Vector3(0f, 0.48f, 0f);
        neck.transform.localScale = new Vector3(0.30f, 0.10f, 0.30f);
        Object.Destroy(neck.GetComponent<Collider>());
        neck.GetComponent<Renderer>().material = sackMat;

        GameObject tie = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        tie.name = "RopeTie";
        tie.transform.SetParent(root.transform, false);
        tie.transform.localPosition = new Vector3(0f, 0.44f, 0f);
        tie.transform.localScale = new Vector3(0.36f, 0.035f, 0.36f);
        Object.Destroy(tie.GetComponent<Collider>());
        tie.GetComponent<Renderer>().material = ropeMat;

        GameObject flare = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        flare.name = "SackTop";
        flare.transform.SetParent(root.transform, false);
        flare.transform.localPosition = new Vector3(0f, 0.62f, 0f);
        flare.transform.localScale = new Vector3(0.40f, 0.18f, 0.40f);
        Object.Destroy(flare.GetComponent<Collider>());
        flare.GetComponent<Renderer>().material = sackMat;

        // Gold coin "$" medallion on the front (like the Boss Pig's lapel pin)
        GameObject coin = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        coin.name = "DollarCoin";
        coin.transform.SetParent(root.transform, false);
        coin.transform.localPosition = new Vector3(0f, 0.02f, 0.47f);
        coin.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
        coin.transform.localScale = new Vector3(0.34f, 0.025f, 0.34f);
        Object.Destroy(coin.GetComponent<Collider>());
        coin.GetComponent<Renderer>().material = goldMat;

        GameObject sBar = GameObject.CreatePrimitive(PrimitiveType.Cube);
        sBar.name = "DollarStroke";
        sBar.transform.SetParent(coin.transform, false);
        sBar.transform.localPosition = new Vector3(0f, 1.1f, 0f);
        sBar.transform.localScale = new Vector3(0.12f, 0.8f, 0.75f);
        Object.Destroy(sBar.GetComponent<Collider>());
        sBar.GetComponent<Renderer>().material = sackMat;
    }

    // ======================== 3. HEALING GOLDEN APPLE ========================

    public static void BuildGoldenAppleModel(GameObject root)
    {
        Material goldMat = PigGame.MakeMaterial(new Color(1f, 0.85f, 0.14f), null, 0.90f, 0.95f);
        Material stemMat = PigGame.MakeMaterial(new Color(0.35f, 0.22f, 0.10f), null, 0.25f);
        Material leafMat = PigGame.MakeMaterial(new Color(0.20f, 0.85f, 0.32f), null, 0.65f);

        // Two overlapping upper lobes
        GameObject topL = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        topL.name = "AppleLobe_L";
        topL.transform.SetParent(root.transform, false);
        topL.transform.localPosition = new Vector3(-0.14f, 0.12f, 0f);
        topL.transform.localScale = new Vector3(0.72f, 0.75f, 0.72f);
        Object.Destroy(topL.GetComponent<Collider>());
        topL.GetComponent<Renderer>().material = goldMat;

        GameObject topR = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        topR.name = "AppleLobe_R";
        topR.transform.SetParent(root.transform, false);
        topR.transform.localPosition = new Vector3(0.14f, 0.12f, 0f);
        topR.transform.localScale = new Vector3(0.72f, 0.75f, 0.72f);
        Object.Destroy(topR.GetComponent<Collider>());
        topR.GetComponent<Renderer>().material = goldMat;

        // Base body tapering downward
        GameObject baseBody = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        baseBody.name = "AppleBase";
        baseBody.transform.SetParent(root.transform, false);
        baseBody.transform.localPosition = new Vector3(0f, -0.10f, 0f);
        baseBody.transform.localScale = new Vector3(0.82f, 0.78f, 0.82f);
        Object.Destroy(baseBody.GetComponent<Collider>());
        baseBody.GetComponent<Renderer>().material = goldMat;

        // Curved Brown Stem
        GameObject stem = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        stem.name = "AppleStem";
        stem.transform.SetParent(root.transform, false);
        stem.transform.localPosition = new Vector3(0.04f, 0.44f, 0f);
        stem.transform.localRotation = Quaternion.Euler(0f, 0f, -18f);
        stem.transform.localScale = new Vector3(0.06f, 0.18f, 0.06f);
        Object.Destroy(stem.GetComponent<Collider>());
        stem.GetComponent<Renderer>().material = stemMat;

        // Emerald Leaf
        GameObject leaf = GameObject.CreatePrimitive(PrimitiveType.Cube);
        leaf.name = "AppleLeaf";
        leaf.transform.SetParent(root.transform, false);
        leaf.transform.localPosition = new Vector3(0.18f, 0.45f, 0f);
        leaf.transform.localRotation = Quaternion.Euler(15f, 25f, -30f);
        leaf.transform.localScale = new Vector3(0.24f, 0.035f, 0.16f);
        Object.Destroy(leaf.GetComponent<Collider>());
        leaf.GetComponent<Renderer>().material = leafMat;

        // Ground Glow Ring
        GameObject ring = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        ring.name = "ApplePickupRing";
        ring.transform.SetParent(root.transform, false);
        ring.transform.localPosition = new Vector3(0f, -0.55f, 0f);
        ring.transform.localScale = new Vector3(1.8f, 0.02f, 1.8f);
        Object.Destroy(ring.GetComponent<Collider>());
        ring.GetComponent<Renderer>().material = PigGame.MakeMaterial(new Color(1f, 0.85f, 0.1f, 0.4f), null, 0.1f, 0f, new Color(1f, 0.85f, 0.1f) * 1.5f);

        // Add Floating Item Animation (gentle hover bob & 360 spin)
        root.AddComponent<FloatingAppleAnimation>();
    }

    // ======================== 4. TURBO NITRO BOOSTERS ========================

    public static GameObject AttachNitroBoosters(PigFighter pig)
    {
        if (pig == null) return null;

        GameObject boosterRoot = new GameObject("NitroBoostersRoot");
        Transform parentTransform = pig.modelVisual != null ? pig.modelVisual : pig.transform;
        boosterRoot.transform.SetParent(parentTransform, false);

        Material chromeMat = PigGame.MakeMaterial(new Color(0.25f, 0.30f, 0.38f), null, 0.9f, 0.95f);
        Material flameMat = PigGame.MakeMaterial(new Color(1.0f, 0.55f, 0.08f), null, 0.1f, 0f, new Color(1.0f, 0.6f, 0.1f) * 2.5f);

        // Twin Chrome Exhaust Boosters (Left and Right rear — no front blue rectangle shield)
        CreateBoosterPipe(boosterRoot, new Vector3(-0.65f, 0.65f, -1.05f), chromeMat, flameMat);
        CreateBoosterPipe(boosterRoot, new Vector3(0.65f, 0.65f, -1.05f), chromeMat, flameMat);

        boosterRoot.AddComponent<NitroBoosterFlicker>();
        Object.Destroy(boosterRoot, 2.6f);
        return boosterRoot;
    }

    private static void CreateBoosterPipe(GameObject parent, Vector3 pos, Material pipeMat, Material flameMat)
    {
        GameObject pipe = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        pipe.name = "BoosterPipe";
        pipe.transform.SetParent(parent.transform, false);
        pipe.transform.localPosition = pos;
        pipe.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
        pipe.transform.localScale = new Vector3(0.28f, 0.45f, 0.28f);
        Object.Destroy(pipe.GetComponent<Collider>());
        pipe.GetComponent<Renderer>().material = pipeMat;

        // Plasma Flame Jet Plume
        GameObject flame = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        flame.name = "PlasmaFlame";
        flame.transform.SetParent(pipe.transform, false);
        flame.transform.localPosition = new Vector3(0f, -0.95f, 0f);
        flame.transform.localScale = new Vector3(0.9f, 2.2f, 0.9f);
        Object.Destroy(flame.GetComponent<Collider>());
        flame.GetComponent<Renderer>().material = flameMat;
    }

    // ======================== 5. SEISMIC BELLY SLAM SHOCKWAVE ========================

    public static void CreateSeismicSlamVFX(Vector3 center, float radius)
    {
        // 1. Dual Concentric Expanding Shockwave Rings
        GameObject shockObj = new GameObject("SeismicSlamVFX");
        shockObj.transform.position = center + Vector3.up * 0.08f;
        shockObj.AddComponent<ExpandingShockwaveAnimation>().Init(radius);

        // 2. Erupting Fractured Ground Rocks (8 rubble spikes bursting outward)
        Material rockMat = PigGame.MakeMaterial(new Color(0.35f, 0.38f, 0.44f), null, 0.1f);
        Material goldDustMat = PigGame.MakeMaterial(new Color(1f, 0.85f, 0.2f), null, 0.1f, 0f, new Color(1f, 0.85f, 0.2f) * 2f);

        for (int i = 0; i < 8; i++)
        {
            float angle = i * 45f * Mathf.Deg2Rad;
            Vector3 offset = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * UnityEngine.Random.Range(2.0f, 4.5f);

            GameObject rock = GameObject.CreatePrimitive(PrimitiveType.Cube);
            rock.name = "SlamRubble";
            rock.transform.position = center + offset + Vector3.up * 0.1f;
            rock.transform.localRotation = Quaternion.Euler(UnityEngine.Random.Range(-30f, 30f), UnityEngine.Random.Range(0f, 360f), UnityEngine.Random.Range(-30f, 30f));
            rock.transform.localScale = new Vector3(UnityEngine.Random.Range(0.4f, 0.85f), UnityEngine.Random.Range(0.6f, 1.3f), UnityEngine.Random.Range(0.4f, 0.85f));
            Object.Destroy(rock.GetComponent<Collider>());
            rock.GetComponent<Renderer>().material = rockMat;

            rock.AddComponent<FadingRubbleAnimation>();
        }

        // 3. Golden Energy Particles
        for (int i = 0; i < 12; i++)
        {
            GameObject spark = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            spark.name = "SlamSpark";
            spark.transform.position = center + Vector3.up * 0.4f + UnityEngine.Random.insideUnitSphere * 1.5f;
            spark.transform.localScale = Vector3.one * UnityEngine.Random.Range(0.2f, 0.45f);
            Object.Destroy(spark.GetComponent<Collider>());
            spark.GetComponent<Renderer>().material = goldDustMat;

            Vector3 velocity = (spark.transform.position - center).normalized * UnityEngine.Random.Range(6f, 14f) + Vector3.up * UnityEngine.Random.Range(4f, 9f);
            spark.AddComponent<FlingSparkAnimation>().Init(velocity, 0.45f);
        }
    }

    // ======================== 6. MULTI-LAYER EXPLOSION VFX ========================

    public static void CreateHighQualityExplosion(Vector3 pos, float radius, Color blastColor, bool isPumpkin)
    {
        // A. Blinding Flash Core
        GameObject flash = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        flash.name = "ExplosionFlashCore";
        flash.transform.position = pos;
        flash.transform.localScale = Vector3.one * (radius * 1.4f);
        Object.Destroy(flash.GetComponent<Collider>());
        flash.GetComponent<Renderer>().material = PigGame.MakeMaterial(Color.white, null, 0.1f, 0f, Color.white * 3f);
        flash.AddComponent<ShrinkingFlashAnimation>().Init(0.18f);

        // B. Expanding Blast Shockwave Sphere
        GameObject sphere = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        sphere.name = "ExplosionShockSphere";
        sphere.transform.position = pos;
        sphere.transform.localScale = Vector3.one * 0.5f;
        Object.Destroy(sphere.GetComponent<Collider>());
        sphere.GetComponent<Renderer>().material = PigGame.MakeMaterial(blastColor, null, 0.1f, 0f, blastColor * 2f);
        sphere.AddComponent<ExpandingBlastAnimation>().Init(radius * 1.6f, 0.35f);

        // C. Flying Shrapnel Chunks (Pumpkin rinds or metallic rocket shards)
        Color chunkCol = isPumpkin ? new Color(1.0f, 0.45f, 0.05f) : new Color(1.0f, 0.85f, 0.15f);
        Material chunkMat = PigGame.MakeMaterial(chunkCol, null, 0.5f);

        int count = isPumpkin ? 10 : 8;
        for (int i = 0; i < count; i++)
        {
            GameObject chunk = GameObject.CreatePrimitive(PrimitiveType.Cube);
            chunk.name = isPumpkin ? "PumpkinRindShard" : "RocketShrapnel";
            chunk.transform.position = pos + UnityEngine.Random.insideUnitSphere * 0.3f;
            chunk.transform.localRotation = UnityEngine.Random.rotation;
            chunk.transform.localScale = isPumpkin
                ? new Vector3(UnityEngine.Random.Range(0.2f, 0.45f), UnityEngine.Random.Range(0.1f, 0.25f), UnityEngine.Random.Range(0.2f, 0.45f))
                : new Vector3(UnityEngine.Random.Range(0.15f, 0.35f), UnityEngine.Random.Range(0.15f, 0.35f), UnityEngine.Random.Range(0.3f, 0.6f));
            Object.Destroy(chunk.GetComponent<Collider>());
            chunk.GetComponent<Renderer>().material = chunkMat;

            Vector3 flingVel = UnityEngine.Random.onUnitSphere * UnityEngine.Random.Range(10f, 22f);
            flingVel.y = Mathf.Abs(flingVel.y) + 3f;
            chunk.AddComponent<FlingSparkAnimation>().Init(flingVel, 0.8f);
        }
    }

    // ======================== 7. WESTERN LASSO MODEL ========================

    public static void BuildLassoModel(GameObject root)
    {
        Material ropeMat = PigGame.MakeMaterial(new Color(0.85f, 0.65f, 0.32f), null, 0.4f, 0f, new Color(0.9f, 0.7f, 0.25f) * 1.2f);
        Material knotMat = PigGame.MakeMaterial(new Color(0.6f, 0.42f, 0.2f), null, 0.2f);

        // Elliptical rope loop composed of 10 smooth segments
        int segments = 10;
        float radiusX = 0.55f;
        float radiusZ = 0.42f;

        for (int i = 0; i < segments; i++)
        {
            float a1 = (i / (float)segments) * Mathf.PI * 2f;
            float a2 = ((i + 1) / (float)segments) * Mathf.PI * 2f;
            Vector3 p1 = new Vector3(Mathf.Cos(a1) * radiusX, 0f, Mathf.Sin(a1) * radiusZ);
            Vector3 p2 = new Vector3(Mathf.Cos(a2) * radiusX, 0f, Mathf.Sin(a2) * radiusZ);

            GameObject seg = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            seg.name = $"LassoSeg_{i}";
            seg.transform.SetParent(root.transform, false);
            seg.transform.localPosition = (p1 + p2) * 0.5f;
            seg.transform.up = (p2 - p1).normalized;
            seg.transform.localScale = new Vector3(0.065f, Vector3.Distance(p1, p2) * 0.5f, 0.065f);
            Object.Destroy(seg.GetComponent<Collider>());
            seg.GetComponent<Renderer>().material = ropeMat;
        }

        // Central knot & trailing rope whip
        GameObject knot = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        knot.name = "LassoKnot";
        knot.transform.SetParent(root.transform, false);
        knot.transform.localPosition = new Vector3(radiusX * 0.95f, 0f, 0f);
        knot.transform.localScale = Vector3.one * 0.16f;
        Object.Destroy(knot.GetComponent<Collider>());
        knot.GetComponent<Renderer>().material = knotMat;

        GameObject tail = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        tail.name = "LassoTail";
        tail.transform.SetParent(root.transform, false);
        tail.transform.localPosition = new Vector3(radiusX * 1.2f, -0.15f, 0f);
        tail.transform.localRotation = Quaternion.Euler(25f, 0f, 45f);
        tail.transform.localScale = new Vector3(0.05f, 0.35f, 0.05f);
        Object.Destroy(tail.GetComponent<Collider>());
        tail.GetComponent<Renderer>().material = ropeMat;
    }

    // ======================== 8. HOLIDAY PRESENT BOMB MODEL ========================

    public static void BuildHolidayPresentModel(GameObject root)
    {
        Material boxMat = PigGame.MakeMaterial(new Color(0.88f, 0.14f, 0.18f), null, 0.3f);     // Holiday Crimson Red
        Material ribbonMat = PigGame.MakeMaterial(new Color(0.12f, 0.68f, 0.28f), null, 0.2f);  // Holiday Emerald Green
        Material bowMat = PigGame.MakeMaterial(new Color(1.0f, 0.85f, 0.2f), null, 0.1f, 0f, new Color(1.0f, 0.8f, 0.2f) * 2f); // Golden Bow

        // Main gift box body
        GameObject box = GameObject.CreatePrimitive(PrimitiveType.Cube);
        box.name = "PresentBox";
        box.transform.SetParent(root.transform, false);
        box.transform.localScale = Vector3.one * 0.9f;
        Object.Destroy(box.GetComponent<Collider>());
        box.GetComponent<Renderer>().material = boxMat;

        // Cross ribbon X
        GameObject ribX = GameObject.CreatePrimitive(PrimitiveType.Cube);
        ribX.name = "RibbonX";
        ribX.transform.SetParent(root.transform, false);
        ribX.transform.localScale = new Vector3(0.92f, 0.92f, 0.22f);
        Object.Destroy(ribX.GetComponent<Collider>());
        ribX.GetComponent<Renderer>().material = ribbonMat;

        // Cross ribbon Z
        GameObject ribZ = GameObject.CreatePrimitive(PrimitiveType.Cube);
        ribZ.name = "RibbonZ";
        ribZ.transform.SetParent(root.transform, false);
        ribZ.transform.localScale = new Vector3(0.22f, 0.92f, 0.92f);
        Object.Destroy(ribZ.GetComponent<Collider>());
        ribZ.GetComponent<Renderer>().material = ribbonMat;

        // Golden Bow Top Loop Left
        GameObject bowL = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        bowL.name = "BowLeft";
        bowL.transform.SetParent(root.transform, false);
        bowL.transform.localPosition = new Vector3(-0.16f, 0.58f, 0f);
        bowL.transform.localRotation = Quaternion.Euler(0f, 0f, 25f);
        bowL.transform.localScale = new Vector3(0.24f, 0.18f, 0.22f);
        Object.Destroy(bowL.GetComponent<Collider>());
        bowL.GetComponent<Renderer>().material = bowMat;

        // Golden Bow Top Loop Right
        GameObject bowR = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        bowR.name = "BowRight";
        bowR.transform.SetParent(root.transform, false);
        bowR.transform.localPosition = new Vector3(0.16f, 0.58f, 0f);
        bowR.transform.localRotation = Quaternion.Euler(0f, 0f, -25f);
        bowR.transform.localScale = new Vector3(0.24f, 0.18f, 0.22f);
        Object.Destroy(bowR.GetComponent<Collider>());
        bowR.GetComponent<Renderer>().material = bowMat;

        // Center Bow Knot
        GameObject bowKnot = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        bowKnot.name = "BowKnot";
        bowKnot.transform.SetParent(root.transform, false);
        bowKnot.transform.localPosition = new Vector3(0f, 0.52f, 0f);
        bowKnot.transform.localScale = Vector3.one * 0.18f;
        Object.Destroy(bowKnot.GetComponent<Collider>());
        bowKnot.GetComponent<Renderer>().material = bowMat;
    }

    // ======================== 9. CELESTIAL WINGS & HALO ========================

    public static GameObject AttachDivineWings(PigFighter pig)
    {
        if (pig == null || pig.isEliminated) return null;

        // Angel Pig already has sculpted 3D wings & crown in its FBX mesh;
        // parent ability aura to modelVisual and auto-destroy after ability duration so wings/halos never float around the map.
        GameObject wingsRoot = new GameObject("DivineWingsAndHalo");
        Transform parentTransform = pig.modelVisual != null ? pig.modelVisual : pig.transform;
        wingsRoot.transform.SetParent(parentTransform, false);
        wingsRoot.transform.localPosition = Vector3.zero;
        Object.Destroy(wingsRoot, 2.6f);
        return wingsRoot;
    }

    // ======================== 10. BLIZZARD EXPLOSION & FROST PATCH ========================

    public static void CreateBlizzardExplosion(Vector3 pos, float radius)
    {
        // 1. Ice White & Cyan Blinding Flash Core
        Color frostCyan = new Color(0.25f, 0.85f, 1.0f);
        GameObject flash = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        flash.name = "BlizzardFlash";
        flash.transform.position = pos;
        flash.transform.localScale = Vector3.one * (radius * 1.5f);
        Object.Destroy(flash.GetComponent<Collider>());
        flash.GetComponent<Renderer>().material = PigGame.MakeMaterial(frostCyan, null, 0.1f, 0f, Color.white * 3.5f);
        flash.AddComponent<ShrinkingFlashAnimation>().Init(0.22f);

        // 2. Expanding Frost Shockwave Sphere
        GameObject sphere = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        sphere.name = "BlizzardShockSphere";
        sphere.transform.position = pos;
        sphere.transform.localScale = Vector3.one * 0.4f;
        Object.Destroy(sphere.GetComponent<Collider>());
        sphere.GetComponent<Renderer>().material = PigGame.MakeMaterial(new Color(0.4f, 0.9f, 1f, 0.7f), null, 0.1f, 0f, frostCyan * 2f);
        sphere.AddComponent<ExpandingBlastAnimation>().Init(radius * 1.8f, 0.4f);

        // 3. Peppermint Candies & Snow Crystal Shards
        Material snowMat = PigGame.MakeMaterial(Color.white, null, 0.1f, 0f, Color.white * 2f);
        Material mintMat = PigGame.MakeMaterial(new Color(1f, 0.2f, 0.3f), null, 0.2f);

        for (int i = 0; i < 14; i++)
        {
            GameObject shard = GameObject.CreatePrimitive(PrimitiveType.Cube);
            shard.name = "IceShard";
            shard.transform.position = pos + UnityEngine.Random.insideUnitSphere * 0.4f;
            shard.transform.localRotation = UnityEngine.Random.rotation;
            shard.transform.localScale = Vector3.one * UnityEngine.Random.Range(0.18f, 0.38f);
            Object.Destroy(shard.GetComponent<Collider>());
            shard.GetComponent<Renderer>().material = (i % 2 == 0) ? snowMat : mintMat;

            Vector3 flingVel = UnityEngine.Random.onUnitSphere * UnityEngine.Random.Range(9f, 20f);
            flingVel.y = Mathf.Abs(flingVel.y) + 3f;
            shard.AddComponent<FlingSparkAnimation>().Init(flingVel, 0.75f);
        }

        // 4. Ground Ice Frost Zone (slows rivals)
        float frostY = PigFighter.GetGroundHeight(pos, null, 3f);
        Vector3 frostCenter = frostY > -800f ? new Vector3(pos.x, frostY, pos.z) : pos;
        Material frostMat = PigGame.MakeMaterial(new Color(0.35f, 0.85f, 1f, 0.35f), null, 0.05f, 0f, new Color(0.2f, 0.7f, 1f) * 1.5f);
        PigGroundDecal frostZone = PigGroundDecal.CreateDisc(null, frostCenter, radius * 0.8f, frostMat, "BlizzardFrostZone");
        frostZone.gameObject.AddComponent<FrostZoneField>().Init(3.2f, radius * 0.8f, frostZone);
    }

    // ======================== 11. DIVINE SMITE HEAVEN PILLAR ========================

    public static void CreateDivineSmiteVFX(Vector3 pos, float radius)
    {
        Color goldBeam = new Color(1.0f, 0.92f, 0.45f);
        Material beamMat = PigGame.MakeMaterial(goldBeam, null, 0.05f, 0f, goldBeam * 4.2f);
        Material shockMat = PigGame.MakeMaterial(Color.white, null, 0.1f, 0f, Color.white * 3f);

        // 1. Massive Sky-to-Ground Golden Light Pillar
        GameObject pillar = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        pillar.name = "DivineSmitePillar";
        pillar.transform.position = pos + Vector3.up * 25f;
        pillar.transform.localScale = new Vector3(radius * 0.6f, 25f, radius * 0.6f);
        Object.Destroy(pillar.GetComponent<Collider>());
        pillar.GetComponent<Renderer>().material = beamMat;
        pillar.AddComponent<DivinePillarFadeAnimation>().Init(0.55f);

        // 2. Concentric Expanding Ground Golden Shockwave
        GameObject ring = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        ring.name = "DivineSmiteRing";
        ring.transform.position = pos + Vector3.up * 0.08f;
        ring.transform.localScale = new Vector3(0.5f, 0.04f, 0.5f);
        Object.Destroy(ring.GetComponent<Collider>());
        ring.GetComponent<Renderer>().material = shockMat;
        ring.AddComponent<ExpandingShockwaveAnimation>().Init(radius * 1.5f);

        // 3. Radiant Celestial Feathers & Sacred Sparkles
        for (int i = 0; i < 16; i++)
        {
            GameObject feather = GameObject.CreatePrimitive(PrimitiveType.Cube);
            feather.name = "DivineFeather";
            feather.transform.position = pos + Vector3.up * 0.5f + UnityEngine.Random.insideUnitSphere * 1.2f;
            feather.transform.localRotation = UnityEngine.Random.rotation;
            feather.transform.localScale = new Vector3(0.12f, 0.02f, 0.35f);
            Object.Destroy(feather.GetComponent<Collider>());
            feather.GetComponent<Renderer>().material = beamMat;

            Vector3 flingVel = UnityEngine.Random.onUnitSphere * UnityEngine.Random.Range(8f, 18f);
            flingVel.y = Mathf.Abs(flingVel.y) + 4.5f;
            feather.AddComponent<FlingSparkAnimation>().Init(flingVel, 0.85f);
        }
    }

    // ======================== 12. RARITY AURA SYSTEM ========================

    public static RarityAuraController AttachRarityAura(GameObject root, Color rarityColor, string rarityName)
    {
        if (root == null) return null;

        GameObject auraObj = new GameObject("RarityAura");
        auraObj.transform.SetParent(root.transform, false);
        auraObj.transform.localPosition = Vector3.zero;

        RarityAuraController auraCtrl = auraObj.AddComponent<RarityAuraController>();
        auraCtrl.Init(rarityColor, rarityName);
        return auraCtrl;
    }
}

// ======================== ANIMATION HELPER COMPONENTS ========================

public class FloatingAppleAnimation : MonoBehaviour
{
    private float baseY;
    private float timeOffset;

    private void Start()
    {
        baseY = transform.position.y;
        timeOffset = UnityEngine.Random.Range(0f, 10f);
    }

    private void Update()
    {
        float bob = Mathf.Sin((Time.time + timeOffset) * 3.2f) * 0.10f;
        Vector3 p = transform.position;
        p.y = baseY + bob;
        transform.position = p;

        transform.Rotate(Vector3.up * 42f * Time.deltaTime, Space.World);
    }
}

public class NitroBoosterFlicker : MonoBehaviour
{
    private Transform[] flames;

    private void Start()
    {
        List<Transform> list = new List<Transform>();
        foreach (Transform t in GetComponentsInChildren<Transform>())
        {
            if (t.name.Contains("PlasmaFlame")) list.Add(t);
        }
        flames = list.ToArray();
    }

    private void Update()
    {
        float flicker = 1.0f + Mathf.Sin(Time.time * 55f) * 0.25f;
        foreach (var f in flames)
        {
            if (f != null)
            {
                f.localScale = new Vector3(0.9f * flicker, 2.2f * flicker, 0.9f * flicker);
            }
        }
    }
}

public class ExpandingShockwaveAnimation : MonoBehaviour
{
    private float targetRadius;
    private float timer = 0f;
    private const float DURATION = 0.40f;
    private GameObject ring1;
    private GameObject ring2;

    public void Init(float radius)
    {
        targetRadius = radius;

        ring1 = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        ring1.transform.SetParent(transform, false);
        ring1.transform.localScale = new Vector3(1f, 0.04f, 1f);
        Object.Destroy(ring1.GetComponent<Collider>());
        ring1.GetComponent<Renderer>().material = PigGame.MakeMaterial(new Color(1f, 0.88f, 0.25f, 0.8f), null, 0.1f, 0f, new Color(1f, 0.85f, 0.2f) * 2.5f);

        ring2 = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        ring2.transform.SetParent(transform, false);
        ring2.transform.localScale = new Vector3(0.6f, 0.06f, 0.6f);
        Object.Destroy(ring2.GetComponent<Collider>());
        ring2.GetComponent<Renderer>().material = PigGame.MakeMaterial(new Color(1f, 0.5f, 0.1f, 0.9f), null, 0.1f, 0f, new Color(1f, 0.4f, 0.1f) * 3f);
    }

    private void Update()
    {
        timer += Time.deltaTime;
        float progress = Mathf.Clamp01(timer / DURATION);
        float currentR = Mathf.Lerp(1.5f, targetRadius * 2f, progress);

        if (ring1 != null) ring1.transform.localScale = new Vector3(currentR, 0.04f, currentR);
        if (ring2 != null) ring2.transform.localScale = new Vector3(currentR * 0.75f, 0.06f, currentR * 0.75f);

        if (timer >= DURATION)
        {
            Object.Destroy(gameObject);
        }
    }
}

public class FadingRubbleAnimation : MonoBehaviour
{
    private Vector3 initialScale;
    private float timer = 0f;
    private const float LIFE = 1.2f;

    private void Start()
    {
        initialScale = transform.localScale;
    }

    private void Update()
    {
        timer += Time.deltaTime;
        if (timer > 0.6f)
        {
            float fade = 1f - ((timer - 0.6f) / 0.6f);
            transform.localScale = initialScale * Mathf.Clamp01(fade);
        }
        if (timer >= LIFE) Object.Destroy(gameObject);
    }
}

public class FlingSparkAnimation : MonoBehaviour
{
    private Vector3 vel;
    private float life;
    private float timer = 0f;

    public void Init(Vector3 velocity, float lifetime)
    {
        vel = velocity;
        life = lifetime;
    }

    private void Update()
    {
        timer += Time.deltaTime;
        vel.y -= 22f * Time.deltaTime; // gravity
        transform.position += vel * Time.deltaTime;
        transform.Rotate(new Vector3(360f, 240f, 180f) * Time.deltaTime);

        float shrink = 1f - (timer / life);
        transform.localScale = transform.localScale * Mathf.Clamp01(shrink);

        if (timer >= life) Object.Destroy(gameObject);
    }
}

public class ShrinkingFlashAnimation : MonoBehaviour
{
    private float duration;
    private float timer = 0f;
    private Vector3 startScale;

    public void Init(float dur)
    {
        duration = dur;
        startScale = transform.localScale;
    }

    private void Update()
    {
        timer += Time.deltaTime;
        float s = 1f - (timer / duration);
        transform.localScale = startScale * Mathf.Clamp01(s);
        if (timer >= duration) Object.Destroy(gameObject);
    }
}

public class ExpandingBlastAnimation : MonoBehaviour
{
    private float maxRadius;
    private float duration;
    private float timer = 0f;

    public void Init(float maxR, float dur)
    {
        maxRadius = maxR;
        duration = dur;
    }

    private void Update()
    {
        timer += Time.deltaTime;
        float progress = Mathf.Clamp01(timer / duration);
        float curR = Mathf.Lerp(0.8f, maxRadius, Mathf.Sin(progress * Mathf.PI * 0.5f));
        transform.localScale = Vector3.one * curR;

        if (timer >= duration) Object.Destroy(gameObject);
    }
}

public class RarityAuraController : MonoBehaviour
{
    private Color currentColor = Color.white;
    private string currentRarity = "COMMON";

    private GameObject haloRingRoot;
    private List<Renderer> ringSegmentRenderers = new List<Renderer>();
    private List<GameObject> orbitingMotes = new List<GameObject>();
    private Material ringMat;
    private Light auraPointLight;

    public void Init(Color color, string rarity)
    {
        currentColor = color;
        currentRarity = rarity;
        BuildAuraObjects();
    }

    public void UpdateColor(Color newColor, string newRarity)
    {
        currentColor = newColor;
        currentRarity = newRarity;
        ApplyColorToMaterials();
    }

    private void BuildAuraObjects()
    {
        // Clean up any existing children (never spawn a cylinder covering the pig!)
        for (int i = transform.childCount - 1; i >= 0; i--)
        {
            Object.Destroy(transform.GetChild(i).gameObject);
        }
        ringSegmentRenderers.Clear();
        orbitingMotes.Clear();

        // 1. Hollow Segmented Pedestal Rim Halo (sits around the feet at Y = -0.04f, never blocking the pig!)
        haloRingRoot = new GameObject("AuraPedestalHaloRing");
        haloRingRoot.transform.SetParent(transform, false);
        haloRingRoot.transform.localPosition = new Vector3(0f, -0.04f, 0f);

        int segments = 16;
        float ringRadius = 1.62f;
        for (int i = 0; i < segments; i++)
        {
            float angleRad = (i * Mathf.PI * 2f) / segments;
            GameObject seg = GameObject.CreatePrimitive(PrimitiveType.Cube);
            seg.name = $"HaloSeg_{i}";
            seg.transform.SetParent(haloRingRoot.transform, false);
            seg.transform.localPosition = new Vector3(Mathf.Cos(angleRad) * ringRadius, 0f, Mathf.Sin(angleRad) * ringRadius);
            seg.transform.localRotation = Quaternion.Euler(0f, -angleRad * Mathf.Rad2Deg, 0f);
            seg.transform.localScale = new Vector3(0.08f, 0.05f, 0.44f);
            Object.Destroy(seg.GetComponent<Collider>());
            Renderer r = seg.GetComponent<Renderer>();
            if (r != null) ringSegmentRenderers.Add(r);
        }

        // 2. 8 Small Floating Starlight Motes orbiting wide around the outer edge so the pig is 100% clear
        for (int i = 0; i < 8; i++)
        {
            GameObject mote = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            mote.name = $"AuraMote_{i}";
            mote.transform.SetParent(transform, false);
            mote.transform.localScale = Vector3.one * 0.11f;
            Object.Destroy(mote.GetComponent<Collider>());
            orbitingMotes.Add(mote);
        }

        // 3. Soft Rarity Rim Light illuminating the pig from below/front
        GameObject lightObj = new GameObject("AuraRimLight");
        lightObj.transform.SetParent(transform, false);
        lightObj.transform.localPosition = new Vector3(0f, 0.85f, -1.25f);
        auraPointLight = lightObj.AddComponent<Light>();
        auraPointLight.type = LightType.Point;
        auraPointLight.range = 4.5f;
        auraPointLight.intensity = 1.35f;

        ApplyColorToMaterials();
    }

    private void ApplyColorToMaterials()
    {
        Color emissive = currentColor * 2.8f;
        ringMat = PigGame.MakeMaterial(currentColor, null, 0.25f, 0f, emissive);

        for (int i = 0; i < ringSegmentRenderers.Count; i++)
        {
            if (ringSegmentRenderers[i] != null)
                ringSegmentRenderers[i].material = ringMat;
        }

        for (int i = 0; i < orbitingMotes.Count; i++)
        {
            if (orbitingMotes[i] != null)
                orbitingMotes[i].GetComponent<Renderer>().material = ringMat;
        }

        if (auraPointLight != null)
        {
            auraPointLight.color = currentColor;
        }
    }

    private void Update()
    {
        // 1. Rotate the hollow ground halo ring smoothly
        if (haloRingRoot != null)
        {
            haloRingRoot.transform.Rotate(Vector3.up * 32f * Time.deltaTime, Space.Self);
        }

        // 2. Orbit small starlight motes around the outer perimeter (never crossing in front of the pig's face)
        for (int i = 0; i < orbitingMotes.Count; i++)
        {
            if (orbitingMotes[i] == null) continue;
            float angle = (Time.time * 1.6f) + (i * Mathf.PI * 2f / orbitingMotes.Count);
            float radius = 1.68f + Mathf.Sin(Time.time * 2.2f + i) * 0.12f;
            float y = 0.15f + Mathf.Repeat(Time.time * 0.65f + (i * 0.28f), 1.85f);

            orbitingMotes[i].transform.localPosition = new Vector3(Mathf.Cos(angle) * radius, y, Mathf.Sin(angle) * radius);
            float moteScale = Mathf.Sin((y / 1.85f) * Mathf.PI) * 0.13f;
            orbitingMotes[i].transform.localScale = Vector3.one * Mathf.Max(0.04f, moteScale);
        }
    }
}

public class DivineWingsFlapAnimation : MonoBehaviour
{
    private Transform leftWing;
    private Transform rightWing;
    private Transform halo;
    private float baseY;

    public void Init(Transform lWing, Transform rWing, Transform haloTransform)
    {
        leftWing = lWing;
        rightWing = rWing;
        halo = haloTransform;
        if (halo != null) baseY = halo.localPosition.y;
    }

    private void Update()
    {
        float flapAngle = Mathf.Sin(Time.time * 8.5f) * 24f;
        if (leftWing != null) leftWing.localRotation = Quaternion.Euler(0f, flapAngle, 0f);
        if (rightWing != null) rightWing.localRotation = Quaternion.Euler(0f, -flapAngle, 0f);

        if (halo != null)
        {
            float bob = Mathf.Sin(Time.time * 3.5f) * 0.08f;
            halo.localPosition = new Vector3(0f, baseY + bob, -0.1f);
            halo.Rotate(Vector3.up * 45f * Time.deltaTime, Space.Self);
        }
    }
}

public class FrostZoneField : MonoBehaviour
{
    private float lifetime;
    private float radius;
    private float timer = 0f;

    private const float FROST_FEET_BELOW = 0.6f;   // feet this close to the frost's surface count (not other floors)
    private const float FROST_FEET_ABOVE = 1.5f;
    private PigGroundDecal ground;

    public void Init(float duration, float rad, PigGroundDecal groundDecal = null)
    {
        lifetime = duration;
        radius = rad;
        ground = groundDecal;
    }

    private void Update()
    {
        timer += Time.deltaTime;
        float fade = Mathf.Clamp01(1f - (timer / lifetime));

        // Slow pigs standing on the frost
        if (PigGame.Instance != null)
        {
            var pigs = PigGame.Instance.allFighters;
            for (int i = 0; i < pigs.Count; i++)
            {
                PigFighter p = pigs[i];
                if (p == null || p.isEliminated || p.isSkydiving || p.isBattleBusPassenger) continue;
                bool inside = ground != null ? ground.Contains(p.transform.position, FROST_FEET_BELOW, FROST_FEET_ABOVE)
                                             : Vector3.Distance(transform.position, p.transform.position) <= radius;
                if (inside) p.externalVelocity *= 0.94f;   // Slow effect: reduce external velocity
            }
        }

        if (ground != null) ground.SetRadiusScale(fade);
        else transform.localScale = new Vector3(radius * 2f * fade, 0.02f, radius * 2f * fade);

        if (timer >= lifetime) Object.Destroy(gameObject);
    }
}

public class DivinePillarFadeAnimation : MonoBehaviour
{
    private float duration;
    private float timer = 0f;
    private Vector3 initialScale;

    public void Init(float dur)
    {
        duration = dur;
        initialScale = transform.localScale;
    }

    private void Update()
    {
        timer += Time.deltaTime;
        float fade = 1f - (timer / duration);
        transform.localScale = new Vector3(initialScale.x * Mathf.Clamp01(fade), initialScale.y, initialScale.z * Mathf.Clamp01(fade));
        if (timer >= duration) Object.Destroy(gameObject);
    }
}


/// <summary>One dynamic, terrain-following mesh. Owns only its mesh; material/texture are shared caches.</summary>
public class ScanWallAnimation : MonoBehaviour
{
    private const int SEGMENTS = 128;
    // Fractions of each ability's max height, including a skirt to hide gaps at the ground.
    private static readonly float[] RowHeights = { -0.03f, 0.02f, 0.12f, 0.35f, 0.65f, 1f };
    private static readonly float[] RowAlphas = { 0.70f, 0.70f, 0.55f, 0.42f, 0.25f, 0f };
    private const float TEXTURE_WIDTH_METERS = 40f;
    private const float TEXTURE_HEIGHT_METERS = 25f;
    private const float SWIRL_U_SPEED = 0.12f;
    private const float SWIRL_V_SPEED = -0.20f;

    private Mesh wallMesh;
    private Vector3 center;
    private float maxRadius;
    private float maxHeight;
    private float growSeconds;
    private float timer;
    private float uRepeats;
    private Vector2[] directions;
    private Vector3[] vertices;
    private Color[] colors;
    private Vector2[] uvs;

    public void Init(float radius, float height, float growth, Material material)
    {
        center = transform.position;
        maxRadius = Mathf.Max(0f, radius);
        maxHeight = Mathf.Max(0.1f, height);
        growSeconds = Mathf.Max(0.01f, growth);
        // Integer repeats close the seam; keep them fixed so streaks don't pop during growth.
        uRepeats = Mathf.Max(1f, Mathf.Round(2f * Mathf.PI * maxRadius / TEXTURE_WIDTH_METERS));

        int rows = RowHeights.Length;
        int vertexCount = (SEGMENTS + 1) * rows;
        directions = new Vector2[SEGMENTS + 1];
        vertices = new Vector3[vertexCount];
        colors = new Color[vertexCount];
        uvs = new Vector2[vertexCount];
        Vector3[] normals = new Vector3[vertexCount];
        int[] triangles = new int[SEGMENTS * (rows - 1) * 6];
        int triangleIndex = 0;
        for (int i = 0; i <= SEGMENTS; i++)
        {
            float angle = (i % SEGMENTS) / (float)SEGMENTS * Mathf.PI * 2f;
            directions[i] = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
            for (int r = 0; r < rows; r++)
            {
                normals[i * rows + r] = new Vector3(-directions[i].x, 0f, -directions[i].y);
                if (i == SEGMENTS || r == rows - 1) continue;
                int b0 = i * rows + r;
                int b1 = (i + 1) * rows + r;
                triangles[triangleIndex++] = b0;
                triangles[triangleIndex++] = b1;
                triangles[triangleIndex++] = b0 + 1;
                triangles[triangleIndex++] = b0 + 1;
                triangles[triangleIndex++] = b1;
                triangles[triangleIndex++] = b1 + 1;
            }
        }

        wallMesh = new Mesh { name = "ExpandingScanWallMesh" };
        wallMesh.MarkDynamic();
        UpdateMesh(0f, 1f);
        wallMesh.normals = normals;
        wallMesh.triangles = triangles;
        gameObject.AddComponent<MeshFilter>().sharedMesh = wallMesh;
        MeshRenderer renderer = gameObject.AddComponent<MeshRenderer>();
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        renderer.receiveShadows = false;
    }

    private void Update()
    {
        if (wallMesh == null) return;
        timer += Time.deltaTime;
        if (timer >= growSeconds + PigAbilityVisuals.SCAN_WALL_FADE_SECONDS)
        {
            Object.Destroy(gameObject);
            return;
        }

        float t = Mathf.Clamp01(timer / growSeconds);
        float easeOut = 1f - (1f - t) * (1f - t) * (1f - t);
        float alpha = 1f - Mathf.Clamp01((timer - growSeconds) / PigAbilityVisuals.SCAN_WALL_FADE_SECONDS);
        UpdateMesh(maxRadius * easeOut, alpha);
    }

    private void UpdateMesh(float radius, float alpha)
    {
        BlitzIslandGenerator terrain = BlitzIslandGenerator.Instance;
        int rows = RowHeights.Length;
        float uOffset = timer * SWIRL_U_SPEED;
        float vOffset = timer * SWIRL_V_SPEED;
        for (int i = 0; i <= SEGMENTS; i++)
        {
            float x = directions[i].x * radius;
            float z = directions[i].y * radius;
            float groundY = terrain != null
                ? Mathf.Max(0f, terrain.GetWorldHeight(center.x + x, center.z + z))
                : center.y;
            for (int r = 0; r < rows; r++)
            {
                int index = i * rows + r;
                float height = RowHeights[r] * maxHeight;
                vertices[index] = new Vector3(x, groundY - center.y + height, z);
                colors[index] = new Color(1f, 1f, 1f, RowAlphas[r] * alpha);
                // Scroll UVs directly: works with Sprites/Default without mutating a shared material.
                uvs[index] = new Vector2((float)i / SEGMENTS * uRepeats + uOffset,
                    (height - RowHeights[0] * maxHeight) / TEXTURE_HEIGHT_METERS + vOffset);
            }
        }
        // Reuse all buffers; topology and normals are assigned just once in Init.
        wallMesh.vertices = vertices;
        wallMesh.colors = colors;
        wallMesh.uv = uvs;
        wallMesh.RecalculateBounds();
    }

    private void OnDestroy()
    {
        if (wallMesh != null) Object.Destroy(wallMesh);
    }
}

public class TimedIceWallAnimation : MonoBehaviour
{
    private float lifetime;
    private float timer = 0f;
    private const float RISE = 0.18f;
    private const float MELT = 0.35f;

    public void Init(float duration)
    {
        lifetime = duration;
        transform.localScale = new Vector3(1f, 0.05f, 1f);
    }

    private void Update()
    {
        timer += Time.deltaTime;
        float yScale = 1f;
        if (timer < RISE) yScale = Mathf.Max(0.05f, timer / RISE);
        else if (timer > lifetime - MELT) yScale = Mathf.Max(0.02f, (lifetime - timer) / MELT);
        transform.localScale = new Vector3(1f, yScale, 1f);
        if (timer >= lifetime) Object.Destroy(gameObject);
    }
}

/// <summary>Remembers how long (along +Y) a rope model is at scale 1, so StretchRope can size it to any distance.</summary>
public class UltRopeMarker : MonoBehaviour
{
    public float unitLength = 1f;
}
