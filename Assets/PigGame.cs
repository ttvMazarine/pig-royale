using UnityEngine;
using UnityEngine.Rendering;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

public enum BattlePartyMode
{
    Solo,
    Duo,
    Squad
}

[Serializable]
public class GlbNodeAnimTrack
{
    public Transform target;
    public string path;
    public float[] times;
    public Vector3[] vec3Values;
    public Quaternion[] quatValues;
}

public class GlbNodeAnimationPlayer : MonoBehaviour
{
    public float duration = 2.0f;
    public float animTime = 0f;
    public List<GlbNodeAnimTrack> tracks = new List<GlbNodeAnimTrack>();

    private void Update()
    {
        if (tracks == null || tracks.Count == 0 || duration <= 0.001f) return;
        animTime = Mathf.Repeat(animTime + Time.deltaTime, duration);
        EvaluateAtTime(animTime);
    }

    public void EvaluateAtTime(float t)
    {
        if (tracks == null) return;
        for (int i = 0; i < tracks.Count; i++)
        {
            GlbNodeAnimTrack tr = tracks[i];
            if (tr == null || tr.target == null || tr.times == null || tr.times.Length == 0) continue;

            int count = tr.times.Length;
            int idx0 = 0;
            int idx1 = 0;
            float lerp = 0f;

            if (count == 1 || t <= tr.times[0])
            {
                idx0 = 0;
                idx1 = 0;
                lerp = 0f;
            }
            else if (t >= tr.times[count - 1])
            {
                idx0 = count - 1;
                idx1 = count - 1;
                lerp = 0f;
            }
            else
            {
                for (int k = 0; k < count - 1; k++)
                {
                    if (t >= tr.times[k] && t <= tr.times[k + 1])
                    {
                        idx0 = k;
                        idx1 = k + 1;
                        float span = tr.times[k + 1] - tr.times[k];
                        lerp = span > 1e-5f ? Mathf.Clamp01((t - tr.times[k]) / span) : 0f;
                        break;
                    }
                }
            }

            if (tr.path == "translation" && tr.vec3Values != null && idx1 < tr.vec3Values.Length)
            {
                tr.target.localPosition = Vector3.Lerp(tr.vec3Values[idx0], tr.vec3Values[idx1], lerp);
            }
            else if (tr.path == "scale" && tr.vec3Values != null && idx1 < tr.vec3Values.Length)
            {
                tr.target.localScale = Vector3.Lerp(tr.vec3Values[idx0], tr.vec3Values[idx1], lerp);
            }
            else if (tr.path == "rotation" && tr.quatValues != null && idx1 < tr.quatValues.Length)
            {
                tr.target.localRotation = Quaternion.Slerp(tr.quatValues[idx0], tr.quatValues[idx1], lerp);
            }
        }
    }
}

[DefaultExecutionOrder(-200)] // Handle pause before fighter simulation; the camera pre-input pass calls it even earlier.
public partial class PigGame : MonoBehaviour
{
    public static PigGame Instance { get; private set; }

    [Header("Match State")]
    public BattlePartyMode currentPartyMode = BattlePartyMode.Solo;
    public bool isFillAi = true;
    public PigFighter playerFighter;
    public List<PigFighter> allFighters = new List<PigFighter>();
    public List<GameObject> arenaObjects = new List<GameObject>();

    public bool matchEnded = false;
    public bool playerWon = false;
    public int playerRank = 1;
    public bool isPaused = false;
    public float playerMatchDamage;
    private enum PauseTab { Settings }
    private enum PauseConfirm { None, Leave, Quit }
    private PauseTab pauseTab = PauseTab.Settings;
    private PauseConfirm pauseConfirm;
    private PauseConfirm pendingPauseAction;
    private bool frozeOfflineMatch;
    private static readonly string[] PauseTabs = { "RESUME [ESC]", "SETTINGS", "LEAVE MATCH", "QUIT GAME" };
    private static readonly string[] TrainingPauseTabs = { "RESUME [ESC]", "SETTINGS", "LEAVE TRAINING", "QUIT GAME", "SKIP STEP" };
    private const float PAUSE_MIN_WIDTH = 1180f; // Virtual canvas keeps both shared columns readable on small windows.
    private const float PAUSE_MIN_HEIGHT = 720f; // Scale the complete overlay down below this height.

    public bool IsOfflinePaused => isPaused && frozeOfflineMatch;

    private bool IsNetworkMatch => PigMultiplayerController.Instance != null &&
        PigMultiplayerController.Instance.InRoom && PigMultiplayerController.Instance.isInMatch;

    private void SetPaused(bool paused)
    {
        isPaused = paused;
        pauseConfirm = PauseConfirm.None;
        if (MainMenu.Instance != null) MainMenu.Instance.CancelKeyRebind();
        if (paused)
        {
            showTacticalBigMap = false;
            frozeOfflineMatch = !IsNetworkMatch && !matchEnded;
            Time.timeScale = frozeOfflineMatch ? 0f : 1f;
        }
        else
        {
            Time.timeScale = 1f;
            frozeOfflineMatch = false;
        }
        bool unlock = paused || isSpectating || matchEnded || (playerFighter != null && playerFighter.isEliminated) || PigTouchControls.TouchMode;
        Cursor.lockState = unlock ? CursorLockMode.None : CursorLockMode.Locked;
        Cursor.visible = unlock;
    }

    private void OnDestroy()
    {
        if (frozeOfflineMatch) Time.timeScale = 1f;
    }

    private void RequestPauseQuit() { pauseConfirm = PauseConfirm.Quit; }

    public bool isSpectating = false;
    public int spectateIndex = 0;
    public PigFighter currentSpectatedFighter;
    public bool playerEliminatedRecorded = false;
    public string matchWinnerName = "";
    public string announcementText = "BATTLE COMMENCED! BE THE LAST PIG STANDING!";
    public float announcementTimer = 3.5f;

    private bool showTacticalBigMap = false;
    public bool IsTacticalMapOpen => showTacticalBigMap;
    private PigPingSystem pingSystem;

    /// <summary>Display name for HUD text (your profile name, the lobby roster name for remote players, else fighterName).</summary>
    public string GetFighterDisplayName(PigFighter f) => ResolveFighterDisplayName(f, 0);
    private static Texture2D mapLineTex;
    public static Bounds currentMapBounds = new Bounds(Vector3.zero, new Vector3(44f, 10f, 44f));

    /// <summary>Fighters per match (humans + AI fill). Squads round down to whole squads of 4.</summary>
    public const int MAX_MATCH_PLAYERS = 50;

    public static int GetMatchSize(BattlePartyMode mode)
    {
        if (mode == BattlePartyMode.Squad) return (MAX_MATCH_PLAYERS / 4) * 4;
        if (mode == BattlePartyMode.Duo) return (MAX_MATCH_PLAYERS / 2) * 2;
        return MAX_MATCH_PLAYERS;
    }
    private const float ARENA_RADIUS = 22f;

    // ======================== FORTNITE STORM EYE SYSTEM ========================
    public const int MAX_STORM_PHASES = 5;
    public int currentStormPhase = 1;
    public bool isStormShrinking = false;
    public float stormPhaseTimer = 20f;
    public float stormPhaseDuration = 20f;
    public Vector2 currentStormCenter = Vector2.zero;
    public float currentStormRadius = 150f;
    public Vector2 startStormCenter = Vector2.zero;
    public float startStormRadius = 150f;
    public Vector2 nextStormCenter = Vector2.zero;
    public float nextStormRadius = 105f;
    public float currentStormDamagePerSecond = 1f;
    private float stormDamageTickTimer = 1.0f;
    private System.Random stormRandom;
    private GameObject stormWallObj;
    private Material stormWallMat;

    // InitializeStorm runs immediately before bus launch: flight and drops overlap this schedule, not add to it.
    // At playable radius 576 m: 100 s waiting + 380 s shrinking = 480 s (8:00) from takeoff to final closure.
    // Includes center translation: even the fastest inward-moving edge stays below 3.9 m/s (~80% of Big Boss walk).
    private const float STORM_INITIAL_RADIUS_RATIO = 1.18f; // Keep initial coverage beyond the playable shoreline.
    private const float STORM_CENTER_SHIFT_RATIO = 0.62f;   // Maximum center shift relative to radius reduction.
    private const float STORM_MAX_EDGE_SPEED = 3.9f;        // m/s; lengthen a shrink if a larger map would exceed this.
    public static readonly float[] STORM_WAIT_TIMES   = new float[] { 30f, 25f, 20f, 15f, 10f };
    public static readonly float[] STORM_SHRINK_TIMES = new float[] { 140f, 90f, 65f, 50f, 35f };
    private static readonly float[] STORM_RADIUS_RATIOS = new float[] { 0.60f, 0.38f, 0.20f, 0.08f, 0.0f };
    public static readonly float[] STORM_TICK_DAMAGES  = new float[] { 2f, 4f, 7f, 10f, 15f };

    public static float GetStormDamageForPhase(int phase)
    {
        int idx = Mathf.Clamp(phase - 1, 0, STORM_TICK_DAMAGES.Length - 1);
        return STORM_TICK_DAMAGES[idx];
    }

    public static float GetPlayableArenaRadius()
    {
        if (BlitzIslandGenerator.Instance != null)
        {
            return BlitzIslandGenerator.PLAYABLE_RADIUS * BlitzIslandGenerator.Instance.mapScale;
        }
        if (currentMapBounds.size.x > 15f && currentMapBounds.size.z > 15f)
        {
            return Mathf.Clamp(Mathf.Min(currentMapBounds.extents.x, currentMapBounds.extents.z) * 0.88f, 20f, 700f);
        }
        return 125f;
    }

    // --- BUILT-IN .GLB 3D FILE PARSER (WITH NODE ANIMATIONS) ---
    [Serializable] public class GlbRoot { public GlbNode[] nodes; public GlbMesh[] meshes; public GlbMaterial[] materials; public GlbTexture[] textures; public GlbAccessor[] accessors; public GlbBufferView[] bufferViews; public GlbImage[] images; public GlbAnimation[] animations; }
    [Serializable] public class GlbNode { public string name; public int mesh = -1; public int[] children; public float[] matrix; public float[] translation; public float[] rotation; public float[] scale; }
    [Serializable] public class GlbMesh { public string name; public GlbPrimitive[] primitives; }
    [Serializable] public class GlbPrimitive { public GlbAttributes attributes; public int indices = -1; public int material = -1; }
    [Serializable] public class GlbAttributes { public int POSITION = -1; public int NORMAL = -1; public int TEXCOORD_0 = -1; }
    [Serializable] public class GlbMaterial { public string name; public string alphaMode; public float alphaCutoff = 0.5f; public bool doubleSided; public GlbPbr pbrMetallicRoughness; public GlbTexInfo emissiveTexture; public float[] emissiveFactor; }
    [Serializable] public class GlbPbr { public GlbTexInfo baseColorTexture; public float[] baseColorFactor; }
    [Serializable] public class GlbTexInfo { public int index = -1; }
    [Serializable] public class GlbTexture { public int source = -1; }
    [Serializable] public class GlbAccessor { public int bufferView = -1; public int byteOffset = 0; public int componentType = 0; public int count = 0; public string type; }
    [Serializable] public class GlbBufferView { public int byteOffset = 0; public int byteLength = 0; public int byteStride = 0; }
    [Serializable] public class GlbImage { public int bufferView = -1; public string mimeType; }
    [Serializable] public class GlbAnimation { public string name; public GlbAnimationChannel[] channels; public GlbAnimationSampler[] samplers; }
    [Serializable] public class GlbAnimationChannel { public int sampler = -1; public GlbAnimationTarget target; }
    [Serializable] public class GlbAnimationTarget { public int node = -1; public string path; }
    [Serializable] public class GlbAnimationSampler { public int input = -1; public string interpolation; public int output = -1; }

    // ======================== ARENA STARTUP ========================

    public static GameObject StartGame(string playerGlbPath, BattlePartyMode mode = BattlePartyMode.Solo, bool fillAi = true)
    {
        if (Instance != null)
        {
            Instance.CleanupGameImmediate();
        }

        GameObject arenaControllerObj = new GameObject("ArenaGameController");
        PigGame arena = arenaControllerObj.AddComponent<PigGame>();
        Instance = arena;
        arena.currentPartyMode = mode;
        arena.isFillAi = fillAi;

        arena.BuildArenaColosseum();
        arena.InitializeStorm(new System.Random().Next(1000, 999999));
        arena.LaunchBattleBusAndSpawnFighters(playerGlbPath, mode, fillAi);

        return arena.playerFighter != null ? arena.playerFighter.gameObject : arenaControllerObj;
    }

    public static GameObject StartMultiplayerGame(
        string playerGlbPath,
        BattlePartyMode mode,
        bool fillAi,
        float busAngle,
        int seed,
        List<PigMultiplayerController.NetworkPlayerEntry> networkPlayers)
    {
        if (Instance != null)
        {
            Instance.CleanupGameImmediate();
        }

        GameObject arenaControllerObj = new GameObject("ArenaGameController");
        PigGame arena = arenaControllerObj.AddComponent<PigGame>();
        Instance = arena;
        arena.currentPartyMode = mode;
        arena.isFillAi = fillAi;

        arena.isNetworkMatch = true;
        arena.BuildArenaColosseum();
        arena.InitializeStorm(seed);
        arena.LaunchBattleBusAndSpawnMultiplayerFighters(playerGlbPath, mode, fillAi, busAngle, seed, networkPlayers);

        return arena.playerFighter != null ? arena.playerFighter.gameObject : arenaControllerObj;
    }

    public PigFighter GetFighterByNetworkUserIndex(ushort userIndex)
    {
        if (playerFighter != null && playerFighter.networkUserIndex == userIndex)
            return playerFighter;

        for (int i = 0; i < allFighters.Count; i++)
        {
            if (allFighters[i] != null && allFighters[i].networkUserIndex == userIndex)
                return allFighters[i];
        }
        return null;
    }

    private void Awake()
    {
        if (Instance == null) Instance = this;
        matchStartTime = Time.time;
    }

    private void BuildArenaColosseum()
    {
        // 1. Clean up any previous floor, platforms, or prototype maps
        GameObject autoFloor = GameObject.Find("AutoFloor");
        if (autoFloor != null) Destroy(autoFloor);
        GameObject oldPlat = GameObject.Find("ArenaPlatform");
        if (oldPlat != null) Destroy(oldPlat);
        GameObject oldBorder = GameObject.Find("ArenaBorderRing");
        if (oldBorder != null) Destroy(oldBorder);
        GameObject oldShrine = GameObject.Find("CenterShrine");
        if (oldShrine != null) Destroy(oldShrine);
        GameObject oldProto = GameObject.Find("PrototypeMap") ?? GameObject.Find("Prototype Map");
        if (oldProto != null) Destroy(oldProto);

        // Hide the Main Menu Lobby Landscape while playing an active Battle Royale match
        EnsureLobbyLandscape(false);

        // Force clean sky-blue background & disable any fog so standalone builds never render black sky or white fog
        RenderSettings.fog = false;
        RenderSettings.ambientMode = AmbientMode.Flat;
        RenderSettings.ambientLight = new Color(0.68f, 0.72f, 0.78f, 1f);
        Camera mainCam = Camera.main ?? FindAnyObjectByType<Camera>();
        if (mainCam != null)
        {
            mainCam.clearFlags = CameraClearFlags.SolidColor;
            mainCam.backgroundColor = new Color(0.44f, 0.74f, 0.98f, 1f);
        }

        // 2. Ensure Fortnite Blitz Island is active and fully generated (never destroyed on match exit)
        BlitzIslandGenerator blitz = BlitzIslandGenerator.EnsureIslandExists();
        if (blitz != null && !blitz.gameObject.activeSelf)
        {
            blitz.gameObject.SetActive(true);
        }
    }

    public static void PreparePrototypeMap(GameObject customMap)
    {
        if (customMap == null) return;

        // 1. Destroy any procedural colosseum remnants or AutoFloor
        GameObject oldFloor = GameObject.Find("AutoFloor");
        if (oldFloor != null) Destroy(oldFloor);
        GameObject oldPlat = GameObject.Find("ArenaPlatform");
        if (oldPlat != null) Destroy(oldPlat);
        GameObject oldBorder = GameObject.Find("ArenaBorderRing");
        if (oldBorder != null) Destroy(oldBorder);
        GameObject oldShrine = GameObject.Find("CenterShrine");
        if (oldShrine != null) Destroy(oldShrine);

        // 2. Orient Map so floor is horizontal (fixes 90-degree sideways tilt from 3ds Max Z-up export)
        Bounds b = new Bounds();
        bool hasB = false;
        foreach (var r in customMap.GetComponentsInChildren<Renderer>())
        {
            if (!hasB) { b = r.bounds; hasB = true; }
            else b.Encapsulate(r.bounds);
        }

        if (hasB && b.size.y > b.size.z * 1.4f)
        {
            customMap.transform.Rotate(-90f, 0f, 0f, Space.World);
            b = new Bounds();
            hasB = false;
            foreach (var r in customMap.GetComponentsInChildren<Renderer>())
            {
                if (!hasB) { b = r.bounds; hasB = true; }
                else b.Encapsulate(r.bounds);
            }
        }

        // 3. Center map horizontally so (0, 0) is the center of the arena playground
        if (hasB && (Mathf.Abs(b.center.x) > 0.5f || Mathf.Abs(b.center.z) > 0.5f))
        {
            customMap.transform.position -= new Vector3(b.center.x, 0f, b.center.z);
            // Recalculate bounds after repositioning
            b = new Bounds();
            foreach (var r in customMap.GetComponentsInChildren<Renderer>())
            {
                b.Encapsulate(r.bounds);
            }
        }
        currentMapBounds = b;

        // 4. Ensure all mesh children (Ground, Obstacles, Walls) have solid double-sided MeshColliders
        MeshFilter[] meshFilters = customMap.GetComponentsInChildren<MeshFilter>();
        foreach (var mf in meshFilters)
        {
            MeshCollider mc = mf.GetComponent<MeshCollider>();
            if (mc == null) mc = mf.gameObject.AddComponent<MeshCollider>();

            if (mf.sharedMesh != null)
            {
                mc.cookingOptions = MeshColliderCookingOptions.EnableMeshCleaning |
                                    MeshColliderCookingOptions.WeldColocatedVertices |
                                    MeshColliderCookingOptions.CookForFasterSimulation;

                // Create double-sided collision mesh so backfaces, ramp edges and walls are solid from all directions
                if (mf.sharedMesh.isReadable && !mf.sharedMesh.name.Contains("_DoubleSided"))
                {
                    Mesh orig = mf.sharedMesh;
                    Mesh doubleMesh = Instantiate(orig);
                    doubleMesh.name = orig.name + "_DoubleSided";
                    int[] origTris = orig.triangles;
                    int[] doubleTris = new int[origTris.Length * 2];
                    origTris.CopyTo(doubleTris, 0);
                    for (int i = 0; i < origTris.Length; i += 3)
                    {
                        doubleTris[origTris.Length + i] = origTris[i + 2];
                        doubleTris[origTris.Length + i + 1] = origTris[i + 1];
                        doubleTris[origTris.Length + i + 2] = origTris[i];
                    }
                    doubleMesh.triangles = doubleTris;
                    doubleMesh.RecalculateBounds();
                    mc.sharedMesh = doubleMesh;
                }
                else
                {
                    mc.sharedMesh = mf.sharedMesh;
                }
            }
        }

        // 5. Add Impenetrable Arena Perimeter Barrier Colliders around map edges
        if (hasB && GameObject.Find("ArenaBoundaryWalls") == null)
        {
            GameObject boundsRoot = new GameObject("ArenaBoundaryWalls");
            boundsRoot.transform.SetParent(customMap.transform, true);

            float wallThickness = 4.0f;
            float wallHeight = 35.0f;
            float cy = b.center.y + (wallHeight * 0.5f);

            // North Wall (+Z)
            CreateBoundaryBox(boundsRoot, new Vector3(b.center.x, cy, b.max.z + wallThickness * 0.5f), new Vector3(b.size.x + 10f, wallHeight, wallThickness));
            // South Wall (-Z)
            CreateBoundaryBox(boundsRoot, new Vector3(b.center.x, cy, b.min.z - wallThickness * 0.5f), new Vector3(b.size.x + 10f, wallHeight, wallThickness));
            // East Wall (+X)
            CreateBoundaryBox(boundsRoot, new Vector3(b.max.x + wallThickness * 0.5f, cy, b.center.z), new Vector3(wallThickness, wallHeight, b.size.z + 10f));
            // West Wall (-X)
            CreateBoundaryBox(boundsRoot, new Vector3(b.min.x - wallThickness * 0.5f, cy, b.center.z), new Vector3(wallThickness, wallHeight, b.size.z + 10f));
        }

        // 6. Fix purple shaders: auto-assign Universal Render Pipeline/Lit
        Shader urpLit = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Universal Render Pipeline/Simple Lit");
        if (urpLit != null)
        {
            foreach (var r in customMap.GetComponentsInChildren<Renderer>())
            {
                Material[] mats = r.materials;
                for (int i = 0; i < mats.Length; i++)
                {
                    Material m = mats[i];
                    if (m == null) continue;
                    if (m.shader == null || m.shader.name == "Standard" || m.shader.name.Contains("InternalErrorShader") || m.shader.name.Contains("Hidden"))
                    {
                        Texture tex = m.HasProperty("_BaseMap") && m.GetTexture("_BaseMap") != null
                            ? m.GetTexture("_BaseMap")
                            : (m.HasProperty("_MainTex") ? m.GetTexture("_MainTex") : null);
                        m.shader = urpLit;
                        if (tex != null)
                        {
                            if (m.HasProperty("_BaseMap")) m.SetTexture("_BaseMap", tex);
                            if (m.HasProperty("_MainTex")) m.SetTexture("_MainTex", tex);
                        }
                    }
                }
            }
        }
    }

    private static void CreateBoundaryBox(GameObject parent, Vector3 pos, Vector3 size)
    {
        GameObject wallObj = new GameObject("PerimeterWall");
        wallObj.transform.SetParent(parent.transform, false);
        wallObj.transform.position = pos;
        BoxCollider box = wallObj.AddComponent<BoxCollider>();
        box.size = size;
    }

    private void CreateBumper(Vector3 pos)
    {
        GameObject bumper = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        bumper.name = "ArenaBumper";
        bumper.transform.position = pos + Vector3.up * 0.4f;
        bumper.transform.localScale = new Vector3(2.6f, 0.4f, 2.6f);
        bumper.GetComponent<Renderer>().material = MakeMaterial(new Color(0.2f, 0.85f, 0.95f), null, 0.6f);
        bumper.AddComponent<ArenaBumper>();
        arenaObjects.Add(bumper);
    }

    private static readonly string[] BOT_NAMES = new string[]
    {
        "Player", "Sergeant Snout", "Iron Trotter", "Cyber Pork", "Major Oink",
        "Shadow Bristle", "Commander Bacon", "Captain Ham", "Sir Ribs", "Ranger Boar",
        "Bullet Tusks", "Ghost Razorback", "Thunder Hog", "Viper Swine", "Warthog Blitz",
        "Baconator X", "Truffle Hunter", "Gladiator Pig", "Steel Squealer", "Apex Porcine",
        "Hambone Hero", "Pork Chop Pete", "Snout Sniper", "Bristle Brawler", "Oinkmaster Flex",
        "Trotter Titan", "Squeal Seeker", "Mud Marauder", "Hog Wild", "Curly Tail",
        "Sir Loin", "Pigasus", "Bacon Bits", "Tusk Force", "Swine Storm",
        "Hamlet", "Porky Prime", "Grunt Guardian", "Sausage Sprinter", "Truffle Shuffle",
        "Piggy Smalls", "Boar Patrol", "Chop Suey", "Wild Boarito", "Pork Belly Boss",
        "Snortnado", "Lard Lancer", "Ribeye Rider", "Hoglander", "Bristleback"
    };

    private Vector3 FindRandomGroundSpawn(List<Vector3> existingSpawns, float minDistanceApart, float maxRadius = 38f)
    {
        float actualMaxRadius = Mathf.Clamp(maxRadius, 14f, 44f);

        for (int attempt = 0; attempt < 120; attempt++)
        {
            float separation = minDistanceApart * Mathf.Clamp01(1.0f - (attempt / 150f) * 0.45f);

            float angle = UnityEngine.Random.Range(0f, Mathf.PI * 2f);
            float r = Mathf.Lerp(3.5f, actualMaxRadius, Mathf.Sqrt(UnityEngine.Random.Range(0.04f, 1.0f)));
            float x = Mathf.Cos(angle) * r;
            float z = Mathf.Sin(angle) * r;

            bool tooClose = false;
            for (int i = 0; i < existingSpawns.Count; i++)
            {
                float dx = existingSpawns[i].x - x;
                float dz = existingSpawns[i].z - z;
                if ((dx * dx + dz * dz) < separation * separation)
                {
                    tooClose = true;
                    break;
                }
            }
            if (tooClose) continue;

            Vector3 checkPos = new Vector3(x, 0f, z);
            float groundY = PigFighter.GetGroundHeight(checkPos, null, 60f);

            if (groundY <= -800f || groundY < -4.0f || groundY > 30f) continue;

            Vector3 testPos = new Vector3(x, groundY + 1.0f, z);
            if (Physics.CheckSphere(testPos, 0.75f, ~LayerMask.GetMask("Ignore Raycast"))) continue;

            Vector3 spawnPoint = new Vector3(x, groundY + 0.15f, z);
            existingSpawns.Add(spawnPoint);
            return spawnPoint;
        }

        // Deterministic fallback along circle
        float fallbackAngle = existingSpawns.Count * (Mathf.PI * 2f / Mathf.Max(1, existingSpawns.Count + 1));
        float fbR = Mathf.Clamp(actualMaxRadius * 0.65f, 10f, 22f);
        float fbx = Mathf.Cos(fallbackAngle) * fbR;
        float fbz = Mathf.Sin(fallbackAngle) * fbR;
        float fbY = PigFighter.GetGroundHeight(new Vector3(fbx, 0f, fbz), null, 60f);
        if (fbY <= -800f) fbY = 0f;
        Vector3 fbPos = new Vector3(fbx, fbY + 0.15f, fbz);
        existingSpawns.Add(fbPos);
        return fbPos;
    }

    private void SpawnAllFighters(string playerGlbPath, BattlePartyMode mode, bool fillAi)
    {
        allFighters.Clear();

        List<string> skinPool = GetAllSkinGlbPaths();

        if (!string.IsNullOrEmpty(playerGlbPath) && skinPool.Contains(playerGlbPath))
        {
            skinPool.Remove(playerGlbPath);
            skinPool.Insert(0, playerGlbPath);
        }

        string pPath = skinPool.Count > 0 ? skinPool[0] : "";
        float maxRadius = GetPlayableArenaRadius();

        string localCallsign = MainMenu.GetProfileName();
        if (string.IsNullOrWhiteSpace(localCallsign)) localCallsign = "Player";

        if (mode == BattlePartyMode.Solo)
        {
            // ==================== SOLO BATTLE ROYALE ====================
            // You + AI opponents up to the match size. Each spawns in a random place across the map!
            int totalPlayers = fillAi ? GetMatchSize(mode) : 1;
            List<Vector3> usedSpawns = new List<Vector3>();

            for (int i = 0; i < totalPlayers; i++)
            {
                Vector3 spawnPos = FindRandomGroundSpawn(usedSpawns, minDistanceApart: 6.5f, maxRadius: maxRadius);
                Vector3 toCenter = (Vector3.zero - spawnPos);
                toCenter.y = 0f;
                Quaternion rot = toCenter.sqrMagnitude > 1f ? Quaternion.LookRotation(toCenter) : Quaternion.Euler(0f, UnityEngine.Random.Range(0f, 360f), 0f);

                if (i == 0)
                {
                    // Human Player (Team 0)
                    playerFighter = SpawnSingleFighter(pPath, spawnPos, rot, false, localCallsign, 0);
                    allFighters.Add(playerFighter);
                }
                else
                {
                    // AI Opponent (one team each)
                    string aiPath = (skinPool.Count > 0) ? skinPool[i % skinPool.Count] : "";
                    string aiName = (i < BOT_NAMES.Length) ? BOT_NAMES[i] : $"Bot Fighter {i + 1}";
                    PigFighter aiPig = SpawnSingleFighter(aiPath, spawnPos, rot, true, aiName, i);
                    allFighters.Add(aiPig);
                }
            }
        }
        else if (mode == BattlePartyMode.Duo)
        {
            // ==================== DUOS (TEAMS OF 2) ====================
            // Duos spread over the map. Teammates spawn together at their team's zone!
            int totalTeams = fillAi ? GetMatchSize(mode) / 2 : 1;
            List<Vector3> teamCenterSpawns = new List<Vector3>();

            for (int t = 0; t < totalTeams; t++)
            {
                Vector3 teamCenter = FindRandomGroundSpawn(teamCenterSpawns, minDistanceApart: 11f, maxRadius: maxRadius);
                Vector3 toCenter = (Vector3.zero - teamCenter);
                toCenter.y = 0f;
                Quaternion teamRot = toCenter.sqrMagnitude > 1f ? Quaternion.LookRotation(toCenter) : Quaternion.Euler(0f, UnityEngine.Random.Range(0f, 360f), 0f);

                Vector3[] offsets = new Vector3[]
                {
                    teamRot * Vector3.left * 1.5f,
                    teamRot * Vector3.right * 1.5f
                };

                for (int m = 0; m < 2; m++)
                {
                    Vector3 mPos = teamCenter + offsets[m];
                    float groundY = PigFighter.GetGroundHeight(mPos, null, 40f);
                    if (groundY > -800f) mPos.y = groundY + 0.15f;
                    else mPos.y = teamCenter.y;

                    int fighterIdx = t * 2 + m;
                    string skinPath = (skinPool.Count > 0) ? skinPool[fighterIdx % skinPool.Count] : "";

                    if (t == 0 && m == 0)
                    {
                        // Player
                        playerFighter = SpawnSingleFighter(pPath, mPos, teamRot, false, localCallsign, 0);
                        allFighters.Add(playerFighter);
                    }
                    else if (t == 0 && m == 1)
                    {
                        // Player's Teammate
                        if (fillAi)
                        {
                            string allyName = BOT_NAMES[1];
                            PigFighter ally = SpawnSingleFighter(skinPath, mPos, teamRot, true, allyName, 0);
                            allFighters.Add(ally);
                        }
                    }
                    else
                    {
                        // Enemy Duo Members (Team t)
                        int nameIdx = (t * 2 + m) % BOT_NAMES.Length;
                        string enemyName = $"{BOT_NAMES[nameIdx]} [T{t}]";
                        PigFighter enemy = SpawnSingleFighter(skinPath, mPos, teamRot, true, enemyName, t);
                        allFighters.Add(enemy);
                    }
                }
            }
        }
        else if (mode == BattlePartyMode.Squad)
        {
            // ==================== SQUADS (SQUADS OF 4) ====================
            // Squads spread over the map. Teammates spawn together in tactical formation!
            int totalSquads = fillAi ? GetMatchSize(mode) / 4 : 1;
            List<Vector3> squadCenterSpawns = new List<Vector3>();

            Vector3[] squadFormationOffsets = new Vector3[]
            {
                new Vector3(-1.6f, 0f, -0.8f),
                new Vector3(1.6f, 0f, -0.8f),
                new Vector3(-2.2f, 0f, 1.4f),
                new Vector3(2.2f, 0f, 1.4f)
            };

            for (int s = 0; s < totalSquads; s++)
            {
                Vector3 squadCenter = FindRandomGroundSpawn(squadCenterSpawns, minDistanceApart: 14f, maxRadius: maxRadius);
                Vector3 toCenter = (Vector3.zero - squadCenter);
                toCenter.y = 0f;
                Quaternion squadRot = toCenter.sqrMagnitude > 1f ? Quaternion.LookRotation(toCenter) : Quaternion.Euler(0f, UnityEngine.Random.Range(0f, 360f), 0f);

                for (int m = 0; m < 4; m++)
                {
                    Vector3 mPos = squadCenter + (squadRot * squadFormationOffsets[m]);
                    float groundY = PigFighter.GetGroundHeight(mPos, null, 40f);
                    if (groundY > -800f) mPos.y = groundY + 0.15f;
                    else mPos.y = squadCenter.y;

                    int fighterIdx = s * 4 + m;
                    string skinPath = (skinPool.Count > 0) ? skinPool[fighterIdx % skinPool.Count] : "";

                    if (s == 0 && m == 0)
                    {
                        // Player
                        playerFighter = SpawnSingleFighter(pPath, mPos, squadRot, false, localCallsign, 0);
                        allFighters.Add(playerFighter);
                    }
                    else if (s == 0 && m > 0)
                    {
                        // Player's Squad Mates
                        if (fillAi)
                        {
                            string allyName = (m < BOT_NAMES.Length) ? BOT_NAMES[m] : $"Squad Pig {m}";
                            PigFighter ally = SpawnSingleFighter(skinPath, mPos, squadRot, true, allyName, 0);
                            allFighters.Add(ally);
                        }
                    }
                    else
                    {
                        // Enemy Squad Members (Team s)
                        int nameIdx = (s * 4 + m) % BOT_NAMES.Length;
                        string enemyName = $"{BOT_NAMES[nameIdx]} [S{s}]";
                        PigFighter enemy = SpawnSingleFighter(skinPath, mPos, squadRot, true, enemyName, s);
                        allFighters.Add(enemy);
                    }
                }
            }
        }
    }

    // ======================== BATTLE BUS INITIALIZATION ========================

    public void LaunchBattleBusAndSpawnFighters(string playerGlbPath, BattlePartyMode mode, bool fillAi)
    {
        allFighters.Clear();
        PigBotSkill.BeginMatch(System.Environment.TickCount);

        List<string> skinPool = GetAllSkinGlbPaths();

        if (!string.IsNullOrEmpty(playerGlbPath) && skinPool.Contains(playerGlbPath))
        {
            skinPool.Remove(playerGlbPath);
            skinPool.Insert(0, playerGlbPath);
        }

        string pPath = skinPool.Count > 0 ? skinPool[0] : "";
        float maxRadius = GetPlayableArenaRadius();

        // 1. Calculate Battle Bus Flight Path across the Arena
        float angle = (float)(new System.Random(Guid.NewGuid().GetHashCode()).NextDouble() * Math.PI * 2.0);
        float startRadius = Mathf.Max(38f, maxRadius * 0.85f);
        float flightAltitude = BUS_FLIGHT_ALTITUDE;

        Vector3 busStart = new Vector3(Mathf.Cos(angle) * startRadius, flightAltitude, Mathf.Sin(angle) * startRadius);
        Vector3 busEnd = new Vector3(-Mathf.Cos(angle) * startRadius, flightAltitude, -Mathf.Sin(angle) * startRadius);

        BattleBusController bus = BattleBusController.Create(busStart, busEnd);

        string localCallsign = MainMenu.GetProfileName();
        if (string.IsNullOrWhiteSpace(localCallsign)) localCallsign = "Player";

        // 2. Spawn every fighter for the match & board them into the Battle Bus!
        if (mode == BattlePartyMode.Solo)
        {
            int totalPlayers = fillAi ? GetMatchSize(mode) : 1;
            for (int i = 0; i < totalPlayers; i++)
            {
                if (i == 0)
                {
                    // Human Player (Team 0)
                    playerFighter = SpawnSingleFighter(pPath, busStart, Quaternion.identity, false, localCallsign, 0);
                    allFighters.Add(playerFighter);
                    bus.BoardFighter(playerFighter, isPlayer: true, teamId: 0);
                }
                else
                {
                    // AI Opponents (one team each)
                    string aiPath = (skinPool.Count > 0) ? skinPool[i % skinPool.Count] : "";
                    string aiName = (i < BOT_NAMES.Length) ? BOT_NAMES[i] : $"Bot Fighter {i + 1}";
                    PigFighter aiPig = SpawnSingleFighter(aiPath, busStart, Quaternion.identity, true, aiName, i);
                    allFighters.Add(aiPig);
                    bus.BoardFighter(aiPig, isPlayer: false, teamId: i);
                }
            }
        }
        else if (mode == BattlePartyMode.Duo)
        {
            // Duos (teams of 2)
            int totalTeams = fillAi ? GetMatchSize(mode) / 2 : 1;
            for (int t = 0; t < totalTeams; t++)
            {
                for (int m = 0; m < 2; m++)
                {
                    int fighterIdx = t * 2 + m;
                    string skinPath = (skinPool.Count > 0) ? skinPool[fighterIdx % skinPool.Count] : "";

                    if (t == 0 && m == 0)
                    {
                        // Player
                        playerFighter = SpawnSingleFighter(pPath, busStart, Quaternion.identity, false, localCallsign, 0);
                        allFighters.Add(playerFighter);
                        bus.BoardFighter(playerFighter, isPlayer: true, teamId: 0);
                    }
                    else if (t == 0 && m == 1)
                    {
                        // Player's Teammate
                        if (fillAi)
                        {
                            string allyName = BOT_NAMES[1];
                            PigFighter ally = SpawnSingleFighter(skinPath, busStart, Quaternion.identity, true, allyName, 0);
                            allFighters.Add(ally);
                            bus.BoardFighter(ally, isPlayer: false, teamId: 0);
                        }
                    }
                    else
                    {
                        // Enemy Duo Members
                        int nameIdx = (t * 2 + m) % BOT_NAMES.Length;
                        string enemyName = $"{BOT_NAMES[nameIdx]} [T{t}]";
                        PigFighter enemy = SpawnSingleFighter(skinPath, busStart, Quaternion.identity, true, enemyName, t);
                        allFighters.Add(enemy);
                        bus.BoardFighter(enemy, isPlayer: false, teamId: t);
                    }
                }
            }
        }
        else if (mode == BattlePartyMode.Squad)
        {
            // Squads (teams of 4)
            int totalSquads = fillAi ? GetMatchSize(mode) / 4 : 1;
            for (int s = 0; s < totalSquads; s++)
            {
                for (int m = 0; m < 4; m++)
                {
                    int fighterIdx = s * 4 + m;
                    string skinPath = (skinPool.Count > 0) ? skinPool[fighterIdx % skinPool.Count] : "";

                    if (s == 0 && m == 0)
                    {
                        // Player
                        playerFighter = SpawnSingleFighter(pPath, busStart, Quaternion.identity, false, localCallsign, 0);
                        allFighters.Add(playerFighter);
                        bus.BoardFighter(playerFighter, isPlayer: true, teamId: 0);
                    }
                    else if (s == 0 && m > 0)
                    {
                        // Player's Squad Mates
                        if (fillAi)
                        {
                            string allyName = (m < BOT_NAMES.Length) ? BOT_NAMES[m] : $"Squad Pig {m}";
                            PigFighter ally = SpawnSingleFighter(skinPath, busStart, Quaternion.identity, true, allyName, 0);
                            allFighters.Add(ally);
                            bus.BoardFighter(ally, isPlayer: false, teamId: 0);
                        }
                    }
                    else
                    {
                        // Enemy Squad Members
                        int nameIdx = (s * 4 + m) % BOT_NAMES.Length;
                        string enemyName = $"{BOT_NAMES[nameIdx]} [S{s}]";
                        PigFighter enemy = SpawnSingleFighter(skinPath, busStart, Quaternion.identity, true, enemyName, s);
                        allFighters.Add(enemy);
                        bus.BoardFighter(enemy, isPlayer: false, teamId: s);
                    }
                }
            }
        }

        // 3. Synchronize team squad drop jump times
        bus.GroupTeamJumpTimes();

        // 4. Have camera follow Battle Bus until player jumps
        RobloxCameraController cam = FindAnyObjectByType<RobloxCameraController>();
        if (cam != null)
        {
            cam.TrackBattleBus(bus.transform);
        }
    }

    public void LaunchBattleBusAndSpawnMultiplayerFighters(
        string playerGlbPath,
        BattlePartyMode mode,
        bool fillAi,
        float busAngle,
        int seed,
        List<PigMultiplayerController.NetworkPlayerEntry> networkPlayers)
    {
        allFighters.Clear();
        UnityEngine.Random.InitState(seed);
        PigBotSkill.BeginMatch(seed);

        // Keep skinPool strictly deterministic across all players (do NOT reorder based on local player's skin!)
        List<string> skinPool = GetAllSkinGlbPaths();
        string defaultSkin = skinPool.Count > 0 ? skinPool[0] : "";
        string mySkinPath = !string.IsNullOrEmpty(playerGlbPath) ? playerGlbPath : defaultSkin;

        float maxRadius = GetPlayableArenaRadius();

        // 1. Calculate Synchronized Battle Bus Flight Path across the Arena
        float startRadius = Mathf.Max(38f, maxRadius * 0.85f);
        float flightAltitude = BUS_FLIGHT_ALTITUDE;

        Vector3 busStart = new Vector3(Mathf.Cos(busAngle) * startRadius, flightAltitude, Mathf.Sin(busAngle) * startRadius);
        Vector3 busEnd = new Vector3(-Mathf.Cos(busAngle) * startRadius, flightAltitude, -Mathf.Sin(busAngle) * startRadius);

        BattleBusController bus = BattleBusController.Create(busStart, busEnd);

        bool isHost = (PigMultiplayerController.Instance == null) || PigMultiplayerController.Instance.IsHost;
        ushort myUserIndex = (PigMultiplayerController.Instance != null) ? PigMultiplayerController.Instance.LocalUserIndex : (ushort)0;
        string myName = MainMenu.GetProfileName();
        if (string.IsNullOrWhiteSpace(myName) && PigMultiplayerController.Instance != null)
            myName = PigMultiplayerController.Instance.localPlayerName;
        if (string.IsNullOrWhiteSpace(myName))
            myName = "Player";

        // Build a deterministic sorted list of human players so every client spawns fighters in the exact same order
        List<PigMultiplayerController.NetworkPlayerEntry> orderedPlayers = new List<PigMultiplayerController.NetworkPlayerEntry>();
        if (networkPlayers != null)
        {
            for (int i = 0; i < networkPlayers.Count; i++)
            {
                if (networkPlayers[i] != null)
                    orderedPlayers.Add(networkPlayers[i]);
            }
        }
        if (!orderedPlayers.Exists(p => p.index == myUserIndex))
        {
            int slotIdx = orderedPlayers.Count;
            orderedPlayers.Add(new PigMultiplayerController.NetworkPlayerEntry
            {
                index = myUserIndex,
                name = myName,
                isHost = isHost,
                isReady = true,
                teamId = (mode == BattlePartyMode.Solo) ? (100 + slotIdx) : ((mode == BattlePartyMode.Duo) ? (slotIdx / 2) : (slotIdx / 4)),
                skinPath = mySkinPath
            });
        }
        orderedPlayers.Sort((a, b) => a.index.CompareTo(b.index));

        // 2. Spawn All Human Players in Deterministic Order
        int totalFightersSpawned = 0;
        for (int i = 0; i < orderedPlayers.Count; i++)
        {
            var entry = orderedPlayers[i];
            int assignedTeam = (mode == BattlePartyMode.Solo) ? (100 + i) : ((mode == BattlePartyMode.Duo) ? (i / 2) : (i / 4));
            entry.teamId = assignedTeam;

            if (entry.index == myUserIndex)
            {
                string useSkin = !string.IsNullOrEmpty(mySkinPath)
                    ? mySkinPath
                    : (!string.IsNullOrEmpty(entry.skinPath) ? entry.skinPath : defaultSkin);

                playerFighter = SpawnSingleFighter(useSkin, busStart, Quaternion.identity, false, myName, assignedTeam);
                playerFighter.networkUserIndex = myUserIndex;
                playerFighter.isNetworkRemote = false;
                allFighters.Add(playerFighter);
                bus.BoardFighter(playerFighter, isPlayer: true, teamId: assignedTeam);
            }
            else
            {
                string remSkin = !string.IsNullOrEmpty(entry.skinPath)
                    ? entry.skinPath
                    : ((skinPool.Count > 0) ? skinPool[(i + 1) % skinPool.Count] : "");
                string remName = !string.IsNullOrWhiteSpace(entry.name) ? entry.name.Trim() : $"PigPlayer_{entry.index}";

                PigFighter remotePig = SpawnSingleFighter(remSkin, busStart, Quaternion.identity, false, remName, assignedTeam);
                remotePig.isNetworkRemote = true;
                remotePig.networkUserIndex = entry.index;
                allFighters.Add(remotePig);
                bus.BoardFighter(remotePig, isPlayer: false, teamId: assignedTeam);
            }
            totalFightersSpawned++;
        }

        // 3. Fill Remaining Slots up to the match size with AI Opponents if Fill AI is enabled
        // Host simulates AI and replicates their positions/actions; Clients mark AI as isNetworkRemote so all players see the exact same pig enemies!
        int matchSize = GetMatchSize(mode);
        if (fillAi && totalFightersSpawned < matchSize)
        {
            int botsNeeded = matchSize - totalFightersSpawned;
            for (int b = 0; b < botsNeeded; b++)
            {
                int botGlobalIdx = totalFightersSpawned + b;
                string aiPath = (skinPool.Count > 0) ? skinPool[botGlobalIdx % skinPool.Count] : "";
                string aiName = (botGlobalIdx < BOT_NAMES.Length) ? BOT_NAMES[botGlobalIdx] : $"Bot Pig {botGlobalIdx + 1}";
                int botTeam = (mode == BattlePartyMode.Solo) ? (200 + b) : ((mode == BattlePartyMode.Duo) ? (botGlobalIdx / 2) : (botGlobalIdx / 4));

                PigFighter aiPig = SpawnSingleFighter(aiPath, busStart, Quaternion.identity, true, aiName, botTeam);
                aiPig.networkUserIndex = (ushort)(1000 + b);
                aiPig.isNetworkRemote = !isHost;
                allFighters.Add(aiPig);
                bus.BoardFighter(aiPig, isPlayer: false, teamId: botTeam);
            }
        }

        // 4. Synchronize team squad drop jump times (on Host)
        if (isHost)
        {
            bus.GroupTeamJumpTimes();
        }

        // 5. Have camera follow Battle Bus until player jumps
        RobloxCameraController netCam = FindAnyObjectByType<RobloxCameraController>();
        if (netCam != null)
        {
            netCam.TrackBattleBus(bus.transform);
        }
    }

    private static bool IsNonCharacterGlbOrFbx(string path)
    {
        if (string.IsNullOrEmpty(path)) return true;
        string normPath = path.Replace('\\', '/').ToLowerInvariant();
        if (normPath.Contains("/abilities/")) return true;
        string lower = Path.GetFileName(path).ToLowerInvariant();
        if (lower == "67pig.glb") return true; // Replaced by 67pig.fbx
        return lower.Contains("bus") ||
               lower.Contains("ability") ||
               lower.Contains("shield") ||
               lower.Contains("force") ||
               lower.Contains("angry") ||
               lower.Contains("landscape") ||
               lower.Contains("mountain") ||
               lower.Contains("forest") ||
               lower.Contains("environment") ||
               lower.Contains("map");
    }

    private static Material s_ForceFieldMaterial;

    public static Material GetForceFieldMaterial()
    {
        if (s_ForceFieldMaterial != null) return s_ForceFieldMaterial;

        int size = 128;
        Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
        tex.wrapMode = TextureWrapMode.Repeat;
        tex.filterMode = FilterMode.Bilinear;

        Color32[] pixels = new Color32[size * size];
        for (int y = 0; y < size; y++)
        {
            float v = (float)y / size;
            for (int x = 0; x < size; x++)
            {
                float u = (float)x / size;
                float gx = Mathf.Abs(Mathf.Sin(u * Mathf.PI * 8f));
                float gy = Mathf.Abs(Mathf.Sin(v * Mathf.PI * 8f));
                float diag = Mathf.Abs(Mathf.Sin((u + v) * Mathf.PI * 8f));
                bool isGridLine = gx > 0.93f || gy > 0.93f || diag > 0.95f;

                if (isGridLine)
                {
                    pixels[y * size + x] = new Color32(45, 225, 255, 130);
                }
                else
                {
                    pixels[y * size + x] = new Color32(15, 145, 240, 28);
                }
            }
        }
        tex.SetPixels32(pixels);
        tex.Apply(false, false);

        Shader sh = Shader.Find("Sprites/Default") ?? Shader.Find("Unlit/Transparent") ?? Shader.Find("Universal Render Pipeline/Unlit");
        s_ForceFieldMaterial = new Material(sh);
        s_ForceFieldMaterial.name = "ForceFieldEnergyMat";
        s_ForceFieldMaterial.color = new Color(0.45f, 0.92f, 1.0f, 0.42f);
        s_ForceFieldMaterial.mainTexture = tex;
        if (s_ForceFieldMaterial.HasProperty("_MainTex")) s_ForceFieldMaterial.SetTexture("_MainTex", tex);
        if (s_ForceFieldMaterial.HasProperty("_BaseMap")) s_ForceFieldMaterial.SetTexture("_BaseMap", tex);
        if (s_ForceFieldMaterial.HasProperty("_Color")) s_ForceFieldMaterial.SetColor("_Color", new Color(0.45f, 0.92f, 1.0f, 0.42f));
        if (s_ForceFieldMaterial.HasProperty("_BaseColor")) s_ForceFieldMaterial.SetColor("_BaseColor", new Color(0.45f, 0.92f, 1.0f, 0.42f));
        if (s_ForceFieldMaterial.HasProperty("_Cull")) s_ForceFieldMaterial.SetFloat("_Cull", 0f);
        s_ForceFieldMaterial.renderQueue = (int)RenderQueue.Transparent + 10;
        return s_ForceFieldMaterial;
    }

    public static void ApplyForceFieldMaterialToHierarchy(GameObject root)
    {
        if (root == null) return;

        // 1. Strip any embedded FBX Cameras or Lights so they never hijack the player's screen!
        Camera[] cams = root.GetComponentsInChildren<Camera>(true);
        for (int i = 0; i < cams.Length; i++)
        {
            if (cams[i] != null) DestroyImmediate(cams[i].gameObject);
        }
        Light[] lights = root.GetComponentsInChildren<Light>(true);
        for (int i = 0; i < lights.Length; i++)
        {
            if (lights[i] != null) DestroyImmediate(lights[i]);
        }

        // 2. If the FBX includes a giant outer studio backdrop sphere (e.g. Sphere_6 > 2.2x larger than the core shield sphere), disable it so it never coats the map!
        Renderer[] allRends = root.GetComponentsInChildren<Renderer>(true);
        if (allRends.Length > 1)
        {
            float minSpan = float.MaxValue;
            for (int i = 0; i < allRends.Length; i++)
            {
                if (allRends[i] == null) continue;
                Vector3 sz = allRends[i].bounds.size;
                float span = Mathf.Max(sz.x, Mathf.Max(sz.y, sz.z));
                if (span > 0.001f && span < minSpan) minSpan = span;
            }
            if (minSpan < float.MaxValue)
            {
                for (int i = 0; i < allRends.Length; i++)
                {
                    if (allRends[i] == null) continue;
                    Vector3 sz = allRends[i].bounds.size;
                    float span = Mathf.Max(sz.x, Mathf.Max(sz.y, sz.z));
                    if (span > minSpan * 2.2f)
                    {
                        allRends[i].enabled = false;
                        allRends[i].gameObject.SetActive(false);
                    }
                }
            }
        }

        Material ffMat = GetForceFieldMaterial();

        // 3. Only set vertex colors if m.isReadable is true (prevents Unity console error on non-readable imported FBX meshes)
        MeshFilter[] mfs = root.GetComponentsInChildren<MeshFilter>(true);
        for (int i = 0; i < mfs.Length; i++)
        {
            Mesh m = mfs[i].sharedMesh;
            if (m != null && m.isReadable && m.vertexCount > 0)
            {
                Color[] cols = new Color[m.vertexCount];
                for (int c = 0; c < cols.Length; c++) cols[c] = Color.white;
                m.colors = cols;
            }
        }

        Renderer[] rends = root.GetComponentsInChildren<Renderer>(true);
        for (int i = 0; i < rends.Length; i++)
        {
            if (rends[i] == null || !rends[i].gameObject.activeInHierarchy) continue;
            int matLen = rends[i].sharedMaterials != null ? Mathf.Max(1, rends[i].sharedMaterials.Length) : 1;
            Material[] newMats = new Material[matLen];
            for (int m = 0; m < matLen; m++) newMats[m] = ffMat;
            rends[i].sharedMaterials = newMats;
            rends[i].shadowCastingMode = ShadowCastingMode.Off;
            rends[i].receiveShadows = false;
        }
    }

    public static GameObject LoadAbilityModel(string abilityFileName)
    {
        if (string.IsNullOrEmpty(abilityFileName)) return null;

        string cleanFile = Path.GetFileName(abilityFileName);
        string nameNoExt = Path.GetFileNameWithoutExtension(cleanFile);
        string ext = Path.GetExtension(cleanFile).ToLowerInvariant();
        string cacheKey = "Ability_" + nameNoExt + "_v15";

        if (cachedModelTemplates.TryGetValue(cacheKey, out GameObject cachedTpl) && cachedTpl != null)
        {
            GameObject clone = Instantiate(cachedTpl);
            clone.name = nameNoExt;
            clone.SetActive(true);
            return clone;
        }

        List<string> candidateList = new List<string>
        {
            Path.Combine(Application.persistentDataPath, "LiveAssets", "Abilities", cleanFile),
            Path.Combine(Application.persistentDataPath, "LiveAssets", "Models", cleanFile),
            Path.Combine(PigStreamingAssets.Root, "Abilities", cleanFile),
            Path.Combine(PigStreamingAssets.Root, "Models", cleanFile),
            Path.Combine(Application.dataPath, "Abilities", cleanFile),
            Path.Combine(Application.dataPath, "Models", cleanFile),
            Path.Combine(Application.dataPath, cleanFile)
        };

        // Fallback for angry pig.fbx if StreamingAssets still has base_basic_shaded.fbx
        if (cleanFile.ToLowerInvariant().Contains("angry"))
        {
            candidateList.Add(Path.Combine(Application.persistentDataPath, "LiveAssets", "Abilities", "base_basic_shaded.fbx"));
            candidateList.Add(Path.Combine(PigStreamingAssets.Root, "Abilities", "base_basic_shaded.fbx"));
            candidateList.Add(Path.Combine(Application.dataPath, "Abilities", "base_basic_shaded.fbx"));
        }

        string[] candidatePaths = candidateList.ToArray();
        bool isForceFieldFbx = cleanFile.ToLowerInvariant().Contains("force") || cleanFile.ToLowerInvariant().Contains("shield");

        GameObject loaded = null;
        for (int i = 0; i < candidatePaths.Length; i++)
        {
            if (!File.Exists(candidatePaths[i])) continue;

            if (ext == ".fbx")
            {
                bool loadedFromBinary = false;
                try
                {
                    loaded = LoadFbxFromDisk(candidatePaths[i]);
                    if (loaded != null) loadedFromBinary = true;
                }
                catch {}
#if UNITY_EDITOR
                if (loaded == null)
                {
                    try
                    {
                        GameObject fbxPrefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Abilities/" + cleanFile);
                        if (fbxPrefab != null)
                        {
                            loaded = Instantiate(fbxPrefab);
                            if (!isForceFieldFbx) ApplyPigMaterialsToHierarchy(loaded, candidatePaths[i]);
                        }
                    }
                    catch {}
                }
#endif
                if (loaded != null)
                {
                    if (isForceFieldFbx)
                    {
                        ApplyForceFieldMaterialToHierarchy(loaded);
                    }
                    else if (!loadedFromBinary)
                    {
                        ApplyPigMaterialsToHierarchy(loaded, candidatePaths[i]);
                    }
                    break;
                }
            }
            else
            {
                loaded = LoadVfxOrAbilityGlbFromPath(candidatePaths[i]);
                if (loaded != null) break;
            }
        }

        if (loaded != null)
        {
            if (cachedTemplateHolder == null)
            {
                cachedTemplateHolder = new GameObject("PigModelTemplateCache");
                DontDestroyOnLoad(cachedTemplateHolder);
                cachedTemplateHolder.SetActive(false);
            }
            GameObject tpl = Instantiate(loaded, cachedTemplateHolder.transform);
            tpl.name = cacheKey + "_Template";
            tpl.SetActive(false);
            cachedModelTemplates[cacheKey] = tpl;
            return loaded;
        }

        return null;
    }

    /// <summary>
    /// Full glTF/GLB VFX & Ability loader that builds the exact glTF node hierarchy as child Transforms,
    /// plays the file's native glTF keyframe animations (GlbNodeAnimationPlayer) without adding extra objects,
    /// and composites baseColorTexture alpha masks with emissiveTexture RGB colors + emissiveFactor.
    /// </summary>
    public static GameObject LoadVfxOrAbilityGlbFromPath(string path)
    {
        if (string.IsNullOrEmpty(path) || !File.Exists(path)) return null;

        try
        {
            byte[] bytes = File.ReadAllBytes(path);
            if (bytes == null || bytes.Length < 20 || BitConverter.ToUInt32(bytes, 0) != 0x46546C67)
                return null;

            int pos = 12;
            string jsonText = null;
            byte[] binChunk = null;

            while (pos + 8 <= bytes.Length)
            {
                int chunkLen = BitConverter.ToInt32(bytes, pos);
                uint chunkType = BitConverter.ToUInt32(bytes, pos + 4);
                pos += 8;
                if (pos + chunkLen > bytes.Length) break;

                if (chunkType == 0x4E4F534A)
                    jsonText = Encoding.UTF8.GetString(bytes, pos, chunkLen);
                else if (chunkType == 0x004E4942)
                {
                    binChunk = new byte[chunkLen];
                    Buffer.BlockCopy(bytes, pos, binChunk, 0, chunkLen);
                }
                pos += chunkLen;
            }

            GlbRoot root = JsonUtility.FromJson<GlbRoot>(jsonText);
            if (root == null || root.meshes == null || binChunk == null) return null;

            // 1. Decode all embedded images
            int imgCount = root.images != null ? root.images.Length : 0;
            Texture2D[] decodedImages = new Texture2D[imgCount];
            for (int i = 0; i < imgCount; i++)
            {
                int bvIdx = root.images[i].bufferView;
                if (bvIdx >= 0 && root.bufferViews != null && bvIdx < root.bufferViews.Length)
                {
                    GlbBufferView bv = root.bufferViews[bvIdx];
                    if (bv.byteOffset >= 0 && bv.byteLength > 0 && bv.byteOffset + bv.byteLength <= binChunk.Length)
                    {
                        byte[] imgBytes = new byte[bv.byteLength];
                        Buffer.BlockCopy(binChunk, bv.byteOffset, imgBytes, 0, bv.byteLength);
                        Texture2D tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                        if (ImageConversion.LoadImage(tex, imgBytes, false))
                        {
                            tex = PigMobileTextures.LimitSize(tex, 1024, false);
                            tex.wrapMode = TextureWrapMode.Clamp;
                            tex.filterMode = FilterMode.Bilinear;
                            decodedImages[i] = tex;
                        }
                    }
                }
            }

            Texture2D ResolveGlbTex(GlbTexInfo info)
            {
                if (info == null || info.index < 0 || root.textures == null || info.index >= root.textures.Length)
                    return null;
                int src = root.textures[info.index].source;
                if (src < 0 || src >= decodedImages.Length) return null;
                return decodedImages[src];
            }

            // 2. Build Unity Materials for each glTF Material (strictly respecting baseTex alpha mask!)
            int matCount = (root.materials != null && root.materials.Length > 0) ? root.materials.Length : 1;
            Material[] builtMats = new Material[matCount];
            Shader alphaVfxShader = Shader.Find("Sprites/Default") ?? Shader.Find("Unlit/Transparent") ?? Shader.Find("Universal Render Pipeline/Unlit");

            for (int mIdx = 0; mIdx < matCount; mIdx++)
            {
                GlbMaterial gm = (root.materials != null && mIdx < root.materials.Length) ? root.materials[mIdx] : null;
                Texture2D baseTex = gm != null && gm.pbrMetallicRoughness != null ? ResolveGlbTex(gm.pbrMetallicRoughness.baseColorTexture) : (decodedImages.Length > 0 ? decodedImages[0] : null);
                Texture2D emisTex = gm != null ? ResolveGlbTex(gm.emissiveTexture) : null;

                Color baseFactor = Color.white;
                if (gm != null && gm.pbrMetallicRoughness != null && gm.pbrMetallicRoughness.baseColorFactor != null && gm.pbrMetallicRoughness.baseColorFactor.Length >= 4)
                {
                    baseFactor = new Color(
                        gm.pbrMetallicRoughness.baseColorFactor[0],
                        gm.pbrMetallicRoughness.baseColorFactor[1],
                        gm.pbrMetallicRoughness.baseColorFactor[2],
                        gm.pbrMetallicRoughness.baseColorFactor[3]);
                }

                Color emisFactor = new Color(1.0f, 0.88f, 0.38f, 1.0f);
                bool hasEmisFactor = false;
                if (gm != null && gm.emissiveFactor != null && gm.emissiveFactor.Length >= 3)
                {
                    float er = gm.emissiveFactor[0];
                    float eg = gm.emissiveFactor[1];
                    float eb = gm.emissiveFactor[2];
                    if (er + eg + eb > 0.01f)
                    {
                        hasEmisFactor = true;
                        if (emisTex == null && er > 0.95f && eg > 0.95f && eb > 0.95f)
                            emisFactor = new Color(1.0f, 0.88f, 0.35f, 1.0f);
                        else
                            emisFactor = new Color(Mathf.Clamp01(er), Mathf.Clamp01(eg), Mathf.Clamp01(eb), 1.0f);
                    }
                }

                bool isBlendOrVfx = (gm != null && !string.IsNullOrEmpty(gm.alphaMode) && !string.Equals(gm.alphaMode, "OPAQUE", StringComparison.OrdinalIgnoreCase))
                                    || emisTex != null
                                    || hasEmisFactor;

                if (isBlendOrVfx && (baseTex != null || emisTex != null))
                {
                    int w = baseTex != null ? baseTex.width : emisTex.width;
                    int h = baseTex != null ? baseTex.height : emisTex.height;
                    Texture2D compTex = new Texture2D(w, h, TextureFormat.RGBA32, false);
                    compTex.wrapMode = TextureWrapMode.Clamp;
                    compTex.filterMode = FilterMode.Bilinear;

                    Color32[] basePixels = (baseTex != null && baseTex.width == w && baseTex.height == h) ? baseTex.GetPixels32() : null;
                    Color32[] emisPixels = (emisTex != null && emisTex.width == w && emisTex.height == h) ? emisTex.GetPixels32() : null;

                    bool baseHasAlphaVariation = false;
                    if (basePixels != null)
                    {
                        for (int p = 0; p < basePixels.Length; p += 7)
                        {
                            if (basePixels[p].a < 240) { baseHasAlphaVariation = true; break; }
                        }
                    }

                    Color32[] outPixels = new Color32[w * h];
                    float alphaMult = Mathf.Clamp(baseFactor.a, 0.52f, 1.0f);

                    for (int y = 0; y < h; y++)
                    {
                        float v = (y + 0.5f) / h;
                        for (int x = 0; x < w; x++)
                        {
                            int idx = y * w + x;
                            float u = (x + 0.5f) / w;

                            Color bc = Color.white;
                            if (basePixels != null)
                            {
                                Color32 bp = basePixels[idx];
                                bc = new Color(bp.r / 255f, bp.g / 255f, bp.b / 255f, bp.a / 255f);
                            }
                            else if (baseTex != null)
                            {
                                bc = baseTex.GetPixelBilinear(u, v);
                            }

                            Color ec = Color.black;
                            if (emisPixels != null)
                            {
                                Color32 ep = emisPixels[idx];
                                ec = new Color(ep.r / 255f, ep.g / 255f, ep.b / 255f, ep.a / 255f);
                            }
                            else if (emisTex != null)
                            {
                                ec = emisTex.GetPixelBilinear(u, v);
                            }

                            float baseLum = (bc.r + bc.g + bc.b) * 0.3333f;
                            float maskAlpha = baseTex != null
                                ? (baseHasAlphaVariation ? bc.a : baseLum)
                                : Mathf.Max(ec.r, Mathf.Max(ec.g, ec.b));

                            float emisLum = Mathf.Max(ec.r, Mathf.Max(ec.g, ec.b));
                            if (emisTex != null && baseTex != null)
                            {
                                // Always multiply by maskAlpha so transparent background pixels (maskAlpha == 0) stay 0!
                                maskAlpha = Mathf.Clamp01(Mathf.Max(maskAlpha * 0.95f, emisLum * maskAlpha * 1.35f));
                            }

                            if (maskAlpha < 0.05f)
                            {
                                outPixels[idx] = new Color32(0, 0, 0, 0);
                                continue;
                            }

                            float finalAlpha = Mathf.Clamp01(Mathf.Pow((maskAlpha - 0.04f) / 0.96f, 0.72f)) * alphaMult;

                            Color finalRgb;
                            if (emisTex != null)
                            {
                                Color glowCol = new Color(
                                    ec.r * emisFactor.r * 1.45f + maskAlpha * 0.35f,
                                    ec.g * emisFactor.g * 1.45f + maskAlpha * 0.28f,
                                    ec.b * emisFactor.b * 1.45f + maskAlpha * 0.12f,
                                    1f);
                                if (emisLum < 0.08f)
                                {
                                    glowCol = new Color(1.0f, 0.86f, 0.32f, 1f) * (0.65f + 0.35f * maskAlpha);
                                }
                                finalRgb = glowCol;
                            }
                            else
                            {
                                Color tint = hasEmisFactor ? emisFactor : new Color(1.0f, 0.88f, 0.36f, 1f);
                                finalRgb = new Color(
                                    Mathf.Clamp01(bc.r * tint.r * 1.25f),
                                    Mathf.Clamp01(bc.g * tint.g * 1.25f),
                                    Mathf.Clamp01(bc.b * tint.b * 1.25f),
                                    1f);
                            }

                            byte rByte = (byte)Mathf.Clamp(Mathf.RoundToInt(finalRgb.r * 255f), 0, 255);
                            byte gByte = (byte)Mathf.Clamp(Mathf.RoundToInt(finalRgb.g * 255f), 0, 255);
                            byte bByte = (byte)Mathf.Clamp(Mathf.RoundToInt(finalRgb.b * 255f), 0, 255);
                            byte aByte = (byte)Mathf.Clamp(Mathf.RoundToInt(finalAlpha * 255f), 0, 255);
                            outPixels[idx] = new Color32(rByte, gByte, bByte, aByte);
                        }
                    }

                    compTex.SetPixels32(outPixels);
                    compTex.Apply(false, false);

                    Material vfxMat = new Material(alphaVfxShader);
                    vfxMat.name = gm != null && !string.IsNullOrEmpty(gm.name) ? gm.name : ("VfxMat_" + mIdx);
                    vfxMat.color = Color.white;
                    vfxMat.mainTexture = compTex;
                    if (vfxMat.HasProperty("_MainTex")) vfxMat.SetTexture("_MainTex", compTex);
                    if (vfxMat.HasProperty("_BaseMap")) vfxMat.SetTexture("_BaseMap", compTex);
                    if (vfxMat.HasProperty("_Color")) vfxMat.SetColor("_Color", Color.white);
                    if (vfxMat.HasProperty("_BaseColor")) vfxMat.SetColor("_BaseColor", Color.white);
                    if (vfxMat.HasProperty("_Cull")) vfxMat.SetFloat("_Cull", 0f);
                    vfxMat.renderQueue = (int)RenderQueue.Transparent + mIdx;
                    builtMats[mIdx] = vfxMat;
                }
                else
                {
                    builtMats[mIdx] = MakePigSkinMaterial(baseTex != null ? Color.white : baseFactor, baseTex);
                }
            }

            // 3. Build local-space Unity Meshes for each glTF Mesh primitive
            Mesh ParseGlbPrimitiveMesh(GlbPrimitive prim)
            {
                if (prim == null || prim.attributes == null || prim.attributes.POSITION < 0) return null;
                GlbAccessor posAcc = root.accessors[prim.attributes.POSITION];
                if (posAcc.count <= 0) return null;

                Mesh mesh = new Mesh();
                mesh.indexFormat = IndexFormat.UInt32;

                GlbBufferView posBv = root.bufferViews[posAcc.bufferView];
                int posStride = posBv.byteStride > 0 ? posBv.byteStride : 12;
                int posStart = posBv.byteOffset + posAcc.byteOffset;
                Vector3[] verts = new Vector3[posAcc.count];
                Color[] vColors = new Color[posAcc.count];

                for (int i = 0; i < posAcc.count; i++)
                {
                    int off = posStart + i * posStride;
                    verts[i] = new Vector3(
                        -BitConverter.ToSingle(binChunk, off),
                        BitConverter.ToSingle(binChunk, off + 4),
                        BitConverter.ToSingle(binChunk, off + 8)
                    );
                    vColors[i] = Color.white;
                }
                mesh.vertices = verts;
                mesh.colors = vColors;

                if (prim.attributes.TEXCOORD_0 >= 0)
                {
                    GlbAccessor uvAcc = root.accessors[prim.attributes.TEXCOORD_0];
                    GlbBufferView uvBv = root.bufferViews[uvAcc.bufferView];
                    int uvStride = uvBv.byteStride > 0 ? uvBv.byteStride : 8;
                    int uvStart = uvBv.byteOffset + uvAcc.byteOffset;
                    Vector2[] uvs = new Vector2[uvAcc.count];
                    for (int i = 0; i < uvAcc.count; i++)
                    {
                        int off = uvStart + i * uvStride;
                        uvs[i] = new Vector2(
                            BitConverter.ToSingle(binChunk, off),
                            1f - BitConverter.ToSingle(binChunk, off + 4)
                        );
                    }
                    mesh.uv = uvs;
                }

                if (prim.indices >= 0)
                {
                    GlbAccessor idxAcc = root.accessors[prim.indices];
                    GlbBufferView idxBv = root.bufferViews[idxAcc.bufferView];
                    int idxStart = idxBv.byteOffset + idxAcc.byteOffset;
                    int[] tris = new int[idxAcc.count];

                    for (int i = 0; i < idxAcc.count; i++)
                    {
                        if (idxAcc.componentType == 5123)
                            tris[i] = BitConverter.ToUInt16(binChunk, idxStart + i * 2);
                        else if (idxAcc.componentType == 5125)
                            tris[i] = (int)BitConverter.ToUInt32(binChunk, idxStart + i * 4);
                        else if (idxAcc.componentType == 5121)
                            tris[i] = binChunk[idxStart + i];
                    }

                    for (int t = 0; t + 2 < tris.Length; t += 3)
                    {
                        int tmp = tris[t + 1];
                        tris[t + 1] = tris[t + 2];
                        tris[t + 2] = tmp;
                    }
                    mesh.triangles = tris;
                }

                mesh.RecalculateNormals();
                mesh.RecalculateBounds();
                return mesh;
            }

            // 4. Construct the exact glTF Node Transform hierarchy so native glTF animations play directly on the nodes!
            GameObject rootObj = new GameObject(Path.GetFileNameWithoutExtension(path));
            int nodeCount = root.nodes != null ? root.nodes.Length : 0;
            Transform[] nodeTransforms = new Transform[nodeCount];

            if (nodeCount > 0)
            {
                for (int i = 0; i < nodeCount; i++)
                {
                    GlbNode n = root.nodes[i];
                    GameObject nObj = new GameObject(!string.IsNullOrEmpty(n.name) ? n.name : ("Node_" + i));
                    nodeTransforms[i] = nObj.transform;
                }

                HashSet<int> childSet = new HashSet<int>();
                for (int i = 0; i < nodeCount; i++)
                {
                    GlbNode n = root.nodes[i];
                    if (n.children != null)
                    {
                        for (int c = 0; c < n.children.Length; c++)
                        {
                            int childIdx = n.children[c];
                            if (childIdx >= 0 && childIdx < nodeCount)
                            {
                                childSet.Add(childIdx);
                                nodeTransforms[childIdx].SetParent(nodeTransforms[i], false);
                            }
                        }
                    }
                }

                for (int i = 0; i < nodeCount; i++)
                {
                    if (!childSet.Contains(i))
                    {
                        nodeTransforms[i].SetParent(rootObj.transform, false);
                    }
                }

                // Set initial local TRS on each node transform
                for (int i = 0; i < nodeCount; i++)
                {
                    GlbNode n = root.nodes[i];
                    Transform tr = nodeTransforms[i];

                    if (n.matrix != null && n.matrix.Length == 16)
                    {
                        // Convert column-major glTF matrix to Unity left-handed TRS (X-flipped: S * M * S)
                        Vector3 posVal = new Vector3(-n.matrix[12], n.matrix[13], n.matrix[14]);
                        Vector3 c0 = new Vector3(n.matrix[0], -n.matrix[1], -n.matrix[2]);
                        Vector3 c1 = new Vector3(-n.matrix[4], n.matrix[5], n.matrix[6]);
                        Vector3 c2 = new Vector3(-n.matrix[8], n.matrix[9], n.matrix[10]);
                        Vector3 scaleVal = new Vector3(c0.magnitude, c1.magnitude, c2.magnitude);
                        Quaternion rotVal = (c2.sqrMagnitude > 1e-6f && c1.sqrMagnitude > 1e-6f)
                            ? Quaternion.LookRotation(c2.normalized, c1.normalized)
                            : Quaternion.identity;

                        tr.localPosition = posVal;
                        tr.localRotation = rotVal;
                        tr.localScale = scaleVal;
                    }
                    else
                    {
                        tr.localPosition = (n.translation != null && n.translation.Length >= 3)
                            ? new Vector3(-n.translation[0], n.translation[1], n.translation[2])
                            : Vector3.zero;
                        tr.localRotation = (n.rotation != null && n.rotation.Length >= 4)
                            ? new Quaternion(n.rotation[0], -n.rotation[1], -n.rotation[2], n.rotation[3])
                            : Quaternion.identity;
                        tr.localScale = (n.scale != null && n.scale.Length >= 3)
                            ? new Vector3(n.scale[0], n.scale[1], n.scale[2])
                            : Vector3.one;
                    }

                    // Attach mesh primitives to this node
                    if (n.mesh >= 0 && n.mesh < root.meshes.Length)
                    {
                        GlbMesh gm = root.meshes[n.mesh];
                        if (gm.primitives != null)
                        {
                            for (int p = 0; p < gm.primitives.Length; p++)
                            {
                                Mesh m = ParseGlbPrimitiveMesh(gm.primitives[p]);
                                if (m == null) continue;
                                int matIdx = (gm.primitives[p].material >= 0 && gm.primitives[p].material < builtMats.Length)
                                    ? gm.primitives[p].material
                                    : 0;

                                GameObject primObj = (gm.primitives.Length == 1) ? tr.gameObject : new GameObject("Prim_" + p);
                                if (primObj != tr.gameObject) primObj.transform.SetParent(tr, false);

                                primObj.AddComponent<MeshFilter>().sharedMesh = m;
                                MeshRenderer mr = primObj.AddComponent<MeshRenderer>();
                                mr.sharedMaterial = builtMats[matIdx];
                                mr.shadowCastingMode = ShadowCastingMode.Off;
                                mr.receiveShadows = false;
                            }
                        }
                    }
                }

                // 5. Parse and attach native glTF animation tracks if present in the .glb!
                if (root.animations != null && root.animations.Length > 0)
                {
                    GlbNodeAnimationPlayer animPlayer = rootObj.AddComponent<GlbNodeAnimationPlayer>();
                    float maxTime = 0f;

                    for (int a = 0; a < root.animations.Length; a++)
                    {
                        GlbAnimation anim = root.animations[a];
                        if (anim == null || anim.channels == null || anim.samplers == null) continue;

                        for (int c = 0; c < anim.channels.Length; c++)
                        {
                            GlbAnimationChannel ch = anim.channels[c];
                            if (ch == null || ch.target == null || ch.target.node < 0 || ch.target.node >= nodeCount) continue;
                            if (ch.sampler < 0 || ch.sampler >= anim.samplers.Length) continue;

                            GlbAnimationSampler samp = anim.samplers[ch.sampler];
                            if (samp == null || samp.input < 0 || samp.output < 0) continue;
                            if (samp.input >= root.accessors.Length || samp.output >= root.accessors.Length) continue;

                            GlbAccessor inAcc = root.accessors[samp.input];
                            GlbAccessor outAcc = root.accessors[samp.output];
                            if (inAcc.count <= 0 || outAcc.count <= 0) continue;

                            GlbBufferView inBv = root.bufferViews[inAcc.bufferView];
                            int inStart = inBv.byteOffset + inAcc.byteOffset;
                            int inStride = inBv.byteStride > 0 ? inBv.byteStride : 4;

                            float[] keyTimes = new float[inAcc.count];
                            for (int k = 0; k < inAcc.count; k++)
                            {
                                float kt = BitConverter.ToSingle(binChunk, inStart + k * inStride);
                                keyTimes[k] = kt;
                                if (kt > maxTime) maxTime = kt;
                            }

                            GlbBufferView outBv = root.bufferViews[outAcc.bufferView];
                            int outStart = outBv.byteOffset + outAcc.byteOffset;
                            int cubicMult = (outAcc.count == inAcc.count * 3) ? 3 : 1;

                            string propPath = (ch.target.path ?? "").ToLowerInvariant();
                            GlbNodeAnimTrack track = new GlbNodeAnimTrack
                            {
                                target = nodeTransforms[ch.target.node],
                                path = propPath,
                                times = keyTimes
                            };

                            if (propPath == "translation" || propPath == "scale")
                            {
                                int outStride = outBv.byteStride > 0 ? outBv.byteStride : 12;
                                track.vec3Values = new Vector3[inAcc.count];
                                bool isTrans = (propPath == "translation");
                                for (int k = 0; k < inAcc.count; k++)
                                {
                                    int valIdx = (cubicMult == 3) ? (k * 3 + 1) : k;
                                    int off = outStart + valIdx * outStride;
                                    float vx = BitConverter.ToSingle(binChunk, off);
                                    float vy = BitConverter.ToSingle(binChunk, off + 4);
                                    float vz = BitConverter.ToSingle(binChunk, off + 8);
                                    track.vec3Values[k] = isTrans ? new Vector3(-vx, vy, vz) : new Vector3(vx, vy, vz);
                                }
                                animPlayer.tracks.Add(track);
                            }
                            else if (propPath == "rotation")
                            {
                                int outStride = outBv.byteStride > 0 ? outBv.byteStride : 16;
                                track.quatValues = new Quaternion[inAcc.count];
                                for (int k = 0; k < inAcc.count; k++)
                                {
                                    int valIdx = (cubicMult == 3) ? (k * 3 + 1) : k;
                                    int off = outStart + valIdx * outStride;
                                    float qx = BitConverter.ToSingle(binChunk, off);
                                    float qy = BitConverter.ToSingle(binChunk, off + 4);
                                    float qz = BitConverter.ToSingle(binChunk, off + 8);
                                    float qw = BitConverter.ToSingle(binChunk, off + 12);
                                    track.quatValues[k] = new Quaternion(qx, -qy, -qz, qw);
                                }
                                animPlayer.tracks.Add(track);
                            }
                        }
                    }

                    animPlayer.duration = Mathf.Max(0.1f, maxTime);
                    animPlayer.animTime = 1.15f;
                    animPlayer.EvaluateAtTime(1.15f);
                }
            }

            return rootObj;
        }
        catch (Exception ex)
        {
            Debug.LogWarning("[PigGame] LoadVfxOrAbilityGlbFromPath warning: " + ex.Message);
            return null;
        }
    }

    public static void ClearModelAndTextureCaches()
    {
        foreach (var kv in cachedModelTemplates)
        {
            if (kv.Value != null)
            {
                try { Destroy(kv.Value); } catch {}
            }
        }
        cachedModelTemplates.Clear();
        PigAbilityVisuals.ClearUltModelCache();
        s_PigAvatarCache.Clear();
        cachedShadedTexture = null;
    }

    public static List<string> GetAllSkinGlbPaths()
    {
        List<string> foundPaths = new List<string>();
        HashSet<string> seenBaseNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // 0. Check LiveAssets downloaded via PigLiveUpdater first so newly added or updated assets take priority without a rebuild!
        string liveAssetsDir = Path.Combine(Application.persistentDataPath, "LiveAssets");
        if (Directory.Exists(liveAssetsDir))
        {
            try
            {
                foreach (string f in Directory.GetFiles(liveAssetsDir, "*.*", SearchOption.AllDirectories))
                {
                    string ext = Path.GetExtension(f).ToLowerInvariant();
                    if (ext != ".glb" && ext != ".fbx") continue;
                    if (IsNonCharacterGlbOrFbx(f)) continue;
                    string baseName = Path.GetFileNameWithoutExtension(f);
                    if (seenBaseNames.Add(baseName)) foundPaths.Add(f);
                }
            }
            catch {}
        }

        // 1. Check StreamingAssets (bundled in Mac and Windows builds)
        if (Directory.Exists(PigStreamingAssets.Root))
        {
            try
            {
                foreach (string f in Directory.GetFiles(PigStreamingAssets.Root, "*.*", SearchOption.AllDirectories))
                {
                    string ext = Path.GetExtension(f).ToLowerInvariant();
                    if (ext != ".glb" && ext != ".fbx") continue;
                    if (IsNonCharacterGlbOrFbx(f)) continue;
                    string baseName = Path.GetFileNameWithoutExtension(f);
                    if (seenBaseNames.Add(baseName)) foundPaths.Add(f);
                }
            }
            catch {}
        }

        // 2. Fallback to Application.dataPath (for Unity Editor)
        if (Directory.Exists(Application.dataPath))
        {
            try
            {
                foreach (string f in Directory.GetFiles(Application.dataPath, "*.*", SearchOption.AllDirectories))
                {
                    string ext = Path.GetExtension(f).ToLowerInvariant();
                    if (ext != ".glb" && ext != ".fbx") continue;
                    if (IsNonCharacterGlbOrFbx(f)) continue;
                    string baseName = Path.GetFileNameWithoutExtension(f);
                    if (seenBaseNames.Add(baseName)) foundPaths.Add(f);
                }
            }
            catch {}
        }

        // 3. Ensure any bundled Resources/Models FBX skins are always discovered even if StreamingAssets wasn't copied
        string[] builtInResourceSkins = new string[] { "Cowboy_pig.fbx", "Chrismas_pig.fbx", "Angel_pig.fbx" };
        for (int i = 0; i < builtInResourceSkins.Length; i++)
        {
            string fn = builtInResourceSkins[i];
            string noExt = Path.GetFileNameWithoutExtension(fn);
            if (!seenBaseNames.Contains(noExt))
            {
                if (Resources.Load<GameObject>("Models/" + noExt) != null || Resources.Load<GameObject>(noExt) != null)
                {
                    seenBaseNames.Add(noExt);
                    foundPaths.Add("Resources/Models/" + fn);
                }
            }
        }

        // Deterministic sort across macOS (APFS) and Windows (NTFS) so both players have identical skin ordering
        foundPaths.Sort((a, b) => string.Compare(Path.GetFileName(a), Path.GetFileName(b), StringComparison.OrdinalIgnoreCase));

        return foundPaths;
    }

    private static GameObject cachedLobbyLandscape;
    public static bool lobbyLandscapeUsingFullFile = false;

    public static bool HasFullLobbyLandscapeFile(out string resolvedPath)
    {
        resolvedPath = Path.Combine(PigStreamingAssets.Root, "landscape_forest__mountains.glb");
        if (File.Exists(resolvedPath) && new FileInfo(resolvedPath).Length > 5000000) return true;

        resolvedPath = Path.Combine(Application.dataPath, "landscape_forest__mountains.glb");
        if (File.Exists(resolvedPath) && new FileInfo(resolvedPath).Length > 5000000) return true;

        resolvedPath = Path.Combine(Application.persistentDataPath, "landscape_forest__mountains.glb");
        if (File.Exists(resolvedPath) && new FileInfo(resolvedPath).Length > 5000000) return true;

        resolvedPath = "";
        return false;
    }

    public static void ReloadLobbyLandscapeHighRes()
    {
        bool wasVisible = cachedLobbyLandscape != null && cachedLobbyLandscape.activeSelf;
        if (cachedLobbyLandscape != null)
        {
            Destroy(cachedLobbyLandscape);
            cachedLobbyLandscape = null;
        }
        if (wasVisible || (MainMenu.Instance != null && MainMenu.Instance.currentState != MainMenu.MenuState.InGame))
        {
            EnsureLobbyLandscape(true);
        }
    }

    public static GameObject EnsureLobbyLandscape(bool visible)
    {
        // Retire the imported forest backdrop, including copies loaded by an older live patch.
        if (cachedLobbyLandscape == null)
        {
            cachedLobbyLandscape = GameObject.Find("LobbyLandscapeEnvironment");
        }

        if (cachedLobbyLandscape != null) cachedLobbyLandscape.SetActive(false);
        return PigLobbyBackdrop.SetVisible(visible);
    }

    public static GameObject LoadLobbyLandscapeGlb()
    {
        bool hasFullFile = HasFullLobbyLandscapeFile(out string path);

        try
        {
            byte[] bytes = hasFullFile
                ? File.ReadAllBytes(path)
                : LobbyLandscapeEmbedded.GetEmbeddedGlbBytes();
            if (bytes == null || bytes.Length < 20 || BitConverter.ToUInt32(bytes, 0) != 0x46546C67)
                return null;
            lobbyLandscapeUsingFullFile = hasFullFile;

            int pos = 12;
            string jsonText = null;
            byte[] binChunk = null;

            while (pos + 8 <= bytes.Length)
            {
                int chunkLen = BitConverter.ToInt32(bytes, pos);
                uint chunkType = BitConverter.ToUInt32(bytes, pos + 4);
                pos += 8;
                if (pos + chunkLen > bytes.Length) break;

                if (chunkType == 0x4E4F534A)
                    jsonText = Encoding.UTF8.GetString(bytes, pos, chunkLen);
                else if (chunkType == 0x004E4942)
                {
                    binChunk = new byte[chunkLen];
                    Buffer.BlockCopy(bytes, pos, binChunk, 0, chunkLen);
                }
                pos += chunkLen;
            }

            GlbRoot root = JsonUtility.FromJson<GlbRoot>(jsonText);
            if (root == null || root.meshes == null || binChunk == null)
                return null;

            // 1. Decode all embedded textures with Trilinear + Anisotropic filtering for crisp terrain/foliage
            int imgCount = root.images != null ? root.images.Length : 0;
            Texture2D[] decodedImages = new Texture2D[imgCount];
            for (int i = 0; i < imgCount; i++)
            {
                if (root.images[i] != null && root.images[i].bufferView >= 0 && root.images[i].bufferView < root.bufferViews.Length)
                {
                    GlbBufferView bv = root.bufferViews[root.images[i].bufferView];
                    byte[] imgBytes = new byte[bv.byteLength];
                    Buffer.BlockCopy(binChunk, bv.byteOffset, imgBytes, 0, bv.byteLength);
                    Texture2D tex = new Texture2D(2, 2, TextureFormat.RGBA32, true);
                    ImageConversion.LoadImage(tex, imgBytes);
                    tex = PigMobileTextures.LimitSize(tex, 2048, true);
                    tex.wrapMode = TextureWrapMode.Repeat;
                    tex.filterMode = FilterMode.Trilinear;
                    tex.anisoLevel = 8;
                    decodedImages[i] = tex;
                }
            }

            // 2. Build URP materials for each glTF material
            int matCount = (root.materials != null && root.materials.Length > 0) ? root.materials.Length : 1;
            Material[] unityMats = new Material[matCount];
            Shader urpLit = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            Shader urpUnlit = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Unlit/Texture") ?? urpLit;

            for (int mIdx = 0; mIdx < matCount; mIdx++)
            {
                GlbMaterial gm = (root.materials != null && mIdx < root.materials.Length) ? root.materials[mIdx] : null;
                Texture2D baseTex = null;
                if (gm != null && gm.pbrMetallicRoughness != null && gm.pbrMetallicRoughness.baseColorTexture != null)
                {
                    int texIdx = gm.pbrMetallicRoughness.baseColorTexture.index;
                    if (root.textures != null && texIdx >= 0 && texIdx < root.textures.Length)
                    {
                        int srcIdx = root.textures[texIdx].source;
                        if (srcIdx >= 0 && srcIdx < decodedImages.Length)
                            baseTex = decodedImages[srcIdx];
                    }
                }

                bool isSkySphere = (mIdx == 9);
                bool isFoliageMask = (gm != null && string.Equals(gm.alphaMode, "MASK", StringComparison.OrdinalIgnoreCase)) || (mIdx >= 1 && mIdx <= 5);

                Material mat = new Material(isSkySphere ? urpUnlit : urpLit);
                mat.name = (gm != null && !string.IsNullOrEmpty(gm.name)) ? gm.name : ("LandscapeMat_" + mIdx);
                mat.color = Color.white;
                if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", Color.white);
                if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", isFoliageMask ? 0.08f : 0.12f);
                if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", 0f);
                if (mat.HasProperty("_Cull")) mat.SetFloat("_Cull", 0f); // Double-sided

                if (baseTex != null)
                {
                    if (isFoliageMask)
                    {
                        baseTex.wrapMode = TextureWrapMode.Clamp;
                        // Replace black/transparent billboard background pixels with natural pine green so standalone builds never show black walls even if URP strips _ALPHATEST_ON
                        Color32[] pixels = baseTex.GetPixels32();
                        bool modified = false;
                        for (int px = 0; px < pixels.Length; px++)
                        {
                            Color32 c = pixels[px];
                            if (c.a < 150 || (c.r + c.g + c.b) < 60)
                            {
                                byte gVal = (byte)(58 + (px % 23));
                                byte rVal = (byte)(26 + (px % 13));
                                byte bVal = (byte)(22 + (px % 11));
                                pixels[px] = new Color32(rVal, gVal, bVal, c.a);
                                modified = true;
                            }
                        }
                        if (modified)
                        {
                            baseTex.SetPixels32(pixels);
                            baseTex.Apply(true, false);
                        }
                    }
                    mat.mainTexture = baseTex;
                    if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", baseTex);
                }

                if (isFoliageMask)
                {
                    float cutoff = gm != null && gm.alphaCutoff > 0.05f ? Mathf.Clamp(gm.alphaCutoff * 0.85f, 0.3f, 0.65f) : 0.45f;
                    if (mat.HasProperty("_AlphaClip")) mat.SetFloat("_AlphaClip", 1f);
                    if (mat.HasProperty("_Cutoff")) mat.SetFloat("_Cutoff", cutoff);
                    mat.EnableKeyword("_ALPHATEST_ON");
                    mat.SetOverrideTag("RenderType", "TransparentCutout");
                    mat.renderQueue = (int)RenderQueue.AlphaTest;
                }

                unityMats[mIdx] = mat;
            }

            // 3. Compute world matrices across the glTF node tree
            int nodeCount = root.nodes != null ? root.nodes.Length : 0;
            Matrix4x4[] worldMats = new Matrix4x4[nodeCount];
            bool[] visited = new bool[nodeCount];

            void ComputeNodeWorldMatrix(int nIdx, Matrix4x4 parentMat)
            {
                if (nIdx < 0 || nIdx >= nodeCount || visited[nIdx]) return;
                visited[nIdx] = true;

                GlbNode node = root.nodes[nIdx];
                Matrix4x4 localMat = Matrix4x4.identity;
                if (node.matrix != null && node.matrix.Length == 16)
                {
                    localMat.SetColumn(0, new Vector4(node.matrix[0], node.matrix[1], node.matrix[2], node.matrix[3]));
                    localMat.SetColumn(1, new Vector4(node.matrix[4], node.matrix[5], node.matrix[6], node.matrix[7]));
                    localMat.SetColumn(2, new Vector4(node.matrix[8], node.matrix[9], node.matrix[10], node.matrix[11]));
                    localMat.SetColumn(3, new Vector4(node.matrix[12], node.matrix[13], node.matrix[14], node.matrix[15]));
                }

                Matrix4x4 wm = parentMat * localMat;
                worldMats[nIdx] = wm;

                if (node.children != null)
                {
                    for (int c = 0; c < node.children.Length; c++)
                    {
                        ComputeNodeWorldMatrix(node.children[c], wm);
                    }
                }
            }

            for (int i = 0; i < nodeCount; i++)
            {
                if (!visited[i]) ComputeNodeWorldMatrix(i, Matrix4x4.identity);
            }

            // 4. Accumulate geometry grouped by material ID for minimal draw calls
            List<Vector3>[] matVerts = new List<Vector3>[matCount];
            List<Vector3>[] matNorms = new List<Vector3>[matCount];
            List<Vector2>[] matUvs = new List<Vector2>[matCount];
            List<int>[] matTris = new List<int>[matCount];
            for (int i = 0; i < matCount; i++)
            {
                matVerts[i] = new List<Vector3>(4096);
                matNorms[i] = new List<Vector3>(4096);
                matUvs[i] = new List<Vector2>(4096);
                matTris[i] = new List<int>(8192);
            }

            // Stage shift aligns the flat meadow valley with the Main Menu stage (X: -6..6, Z: -1..4)
            // and places the forest ridge & snow-capped mountains directly behind the pigs (+Z).
            const float STAGE_SHIFT_Y = -0.32f;
            const float STAGE_SHIFT_Z = 4.5f;

            for (int nIdx = 0; nIdx < nodeCount; nIdx++)
            {
                GlbNode node = root.nodes[nIdx];
                int meshIdx = node.mesh;
                if (meshIdx < 0 || meshIdx >= root.meshes.Length) continue;

                // Skip the 5 floating artist palette reference planes high in the air (meshes 1..5)
                if (meshIdx >= 1 && meshIdx <= 5) continue;

                Matrix4x4 wm = worldMats[nIdx];
                Vector3 nodeWorldPos = new Vector3(wm.m03, wm.m13 + STAGE_SHIFT_Y, -wm.m23 + STAGE_SHIFT_Z);

                GlbMesh gm = root.meshes[meshIdx];
                if (gm.primitives == null) continue;

                for (int pIdx = 0; pIdx < gm.primitives.Length; pIdx++)
                {
                    GlbPrimitive prim = gm.primitives[pIdx];
                    if (prim.attributes == null || prim.attributes.POSITION < 0) continue;

                    int matId = Mathf.Clamp(prim.material, 0, matCount - 1);

                    // Clear trees and bushes inside the central lobby stage & camera view cone
                    // so every pig and platform is completely unobstructed
                    if (matId >= 1 && matId <= 4)
                    {
                        if (Mathf.Abs(nodeWorldPos.x) < 7.4f && nodeWorldPos.z > -8.5f && nodeWorldPos.z < 5.0f)
                            continue;
                    }
                    else if (matId == 5)
                    {
                        // Keep grass tufts off the circular platforms & camera path
                        if (Mathf.Abs(nodeWorldPos.x) < 6.4f && nodeWorldPos.z > -6.5f && nodeWorldPos.z < 4.3f)
                            continue;
                    }

                    List<Vector3> vList = matVerts[matId];
                    List<Vector3> nList = matNorms[matId];
                    List<Vector2> uvList = matUvs[matId];
                    List<int> tList = matTris[matId];

                    // Skip low-poly rectangular grass billboard cards (terrain mesh 0 already has crisp grass texture)
                    if (matId == 5)
                        continue;

                    // Convert billboard tree cards (matId 1..4) into true 3-tier 3D Conifer Pine Trees so standalone builds never show black rectangular walls
                    if (matId >= 1 && matId <= 4)
                    {
                        Vector3 rawBase = wm.MultiplyPoint3x4(Vector3.zero);
                        Vector3 rawTop  = wm.MultiplyPoint3x4(new Vector3(0f, 0f, 200f));
                        Vector3 rawSide = wm.MultiplyPoint3x4(new Vector3(100f, 0f, 0f));

                        Vector3 bPos = new Vector3(rawBase.x, rawBase.y + STAGE_SHIFT_Y, -rawBase.z + STAGE_SHIFT_Z);
                        Vector3 tPos = new Vector3(rawTop.x,  rawTop.y  + STAGE_SHIFT_Y, -rawTop.z  + STAGE_SHIFT_Z);
                        Vector3 sPos = new Vector3(rawSide.x, rawSide.y + STAGE_SHIFT_Y, -rawSide.z + STAGE_SHIFT_Z);

                        float treeH = Mathf.Clamp(Vector3.Distance(bPos, tPos), 1.4f, 6.5f);
                        float treeR = Mathf.Clamp(Vector3.Distance(bPos, sPos) * 0.68f, 0.50f, 2.1f);

                        float[] tierY0 = new float[] { 0.06f, 0.34f, 0.58f };
                        float[] tierY1 = new float[] { 0.52f, 0.78f, 1.02f };
                        float[] tierRad = new float[] { 1.00f, 0.76f, 0.52f };

                        for (int tier = 0; tier < 3; tier++)
                        {
                            int ringStart = vList.Count;
                            float y0 = bPos.y + treeH * tierY0[tier];
                            float y1 = bPos.y + treeH * tierY1[tier];
                            float rad = treeR * tierRad[tier];
                            float yawOffset = nIdx * 0.73f + tier * 0.52f;

                            for (int s = 0; s < 6; s++)
                            {
                                float ang = yawOffset + s * (Mathf.PI * 2f / 6f);
                                float ca = Mathf.Cos(ang);
                                float sa = Mathf.Sin(ang);
                                vList.Add(new Vector3(bPos.x + ca * rad, y0, bPos.z + sa * rad));
                                nList.Add(new Vector3(ca * 0.84f, 0.54f, sa * 0.84f).normalized);
                                uvList.Add(new Vector2(0.40f + (s % 2) * 0.20f, 0.35f + tier * 0.10f));
                            }

                            int apexIdx = vList.Count;
                            vList.Add(new Vector3(bPos.x, y1, bPos.z));
                            nList.Add(Vector3.up);
                            uvList.Add(new Vector2(0.50f, 0.65f));

                            for (int s = 0; s < 6; s++)
                            {
                                int nextS = (s + 1) % 6;
                                tList.Add(ringStart + s);
                                tList.Add(apexIdx);
                                tList.Add(ringStart + nextS);
                            }
                        }
                        continue;
                    }

                    int baseVertex = vList.Count;

                    GlbAccessor posAcc = root.accessors[prim.attributes.POSITION];
                    GlbBufferView posBv = root.bufferViews[posAcc.bufferView];
                    int posStride = posBv.byteStride > 0 ? posBv.byteStride : 12;
                    int posStart = posBv.byteOffset + posAcc.byteOffset;
                    int vCount = posAcc.count;

                    for (int i = 0; i < vCount; i++)
                    {
                        int off = posStart + i * posStride;
                        Vector3 localV = new Vector3(
                            BitConverter.ToSingle(binChunk, off),
                            BitConverter.ToSingle(binChunk, off + 4),
                            BitConverter.ToSingle(binChunk, off + 8)
                        );
                        Vector3 wv = wm.MultiplyPoint3x4(localV);
                        float ux = wv.x;
                        float uy = wv.y + STAGE_SHIFT_Y;
                        float uz = -wv.z + STAGE_SHIFT_Z;

                        // Smoothly level the main meadow floor (mesh 0) across the stage where pedestals sit
                        if (meshIdx == 0)
                        {
                            float rx = Mathf.Clamp01((Mathf.Abs(ux) - 6.2f) / 2.5f);
                            float rz = uz < 0f
                                ? Mathf.Clamp01((-uz - 5.5f) / 2.2f)
                                : Mathf.Clamp01((uz - 4.1f) / 2.0f);
                            float edgeT = Mathf.Max(rx, rz);
                            float smoothT = edgeT * edgeT * (3f - 2f * edgeT);
                            uy = Mathf.Lerp(0.0f, uy, smoothT);
                        }

                        vList.Add(new Vector3(ux, uy, uz));
                    }

                    if (prim.attributes.TEXCOORD_0 >= 0)
                    {
                        GlbAccessor uvAcc = root.accessors[prim.attributes.TEXCOORD_0];
                        GlbBufferView uvBv = root.bufferViews[uvAcc.bufferView];
                        int uvStride = uvBv.byteStride > 0 ? uvBv.byteStride : 8;
                        int uvStart = uvBv.byteOffset + uvAcc.byteOffset;
                        for (int i = 0; i < vCount; i++)
                        {
                            int off = uvStart + i * uvStride;
                            uvList.Add(new Vector2(
                                BitConverter.ToSingle(binChunk, off),
                                1f - BitConverter.ToSingle(binChunk, off + 4)
                            ));
                        }
                    }
                    else
                    {
                        for (int i = 0; i < vCount; i++) uvList.Add(Vector2.zero);
                    }

                    bool isFoliage = (matId >= 1 && matId <= 5);
                    if (prim.attributes.NORMAL >= 0)
                    {
                        GlbAccessor normAcc = root.accessors[prim.attributes.NORMAL];
                        GlbBufferView normBv = root.bufferViews[normAcc.bufferView];
                        int normStride = normBv.byteStride > 0 ? normBv.byteStride : 12;
                        int normStart = normBv.byteOffset + normAcc.byteOffset;
                        for (int i = 0; i < vCount; i++)
                        {
                            int off = normStart + i * normStride;
                            Vector3 ln = new Vector3(
                                BitConverter.ToSingle(binChunk, off),
                                BitConverter.ToSingle(binChunk, off + 4),
                                BitConverter.ToSingle(binChunk, off + 8)
                            );
                            Vector3 wn = wm.MultiplyVector(ln);
                            Vector3 un = new Vector3(wn.x, wn.y, -wn.z).normalized;
                            if (isFoliage)
                            {
                                un = Vector3.Lerp(un, Vector3.up, 0.55f).normalized;
                            }
                            nList.Add(un);
                        }
                    }
                    else
                    {
                        for (int i = 0; i < vCount; i++) nList.Add(Vector3.up);
                    }

                    if (prim.indices >= 0)
                    {
                        GlbAccessor idxAcc = root.accessors[prim.indices];
                        GlbBufferView idxBv = root.bufferViews[idxAcc.bufferView];
                        int idxStart = idxBv.byteOffset + idxAcc.byteOffset;
                        int idxCount = idxAcc.count;

                        for (int i = 0; i + 2 < idxCount; i += 3)
                        {
                            int i0 = 0, i1 = 0, i2 = 0;
                            if (idxAcc.componentType == 5123)
                            {
                                i0 = BitConverter.ToUInt16(binChunk, idxStart + i * 2);
                                i1 = BitConverter.ToUInt16(binChunk, idxStart + (i + 1) * 2);
                                i2 = BitConverter.ToUInt16(binChunk, idxStart + (i + 2) * 2);
                            }
                            else if (idxAcc.componentType == 5125)
                            {
                                i0 = (int)BitConverter.ToUInt32(binChunk, idxStart + i * 4);
                                i1 = (int)BitConverter.ToUInt32(binChunk, idxStart + (i + 1) * 4);
                                i2 = (int)BitConverter.ToUInt32(binChunk, idxStart + (i + 2) * 4);
                            }
                            else if (idxAcc.componentType == 5121)
                            {
                                i0 = binChunk[idxStart + i];
                                i1 = binChunk[idxStart + i + 1];
                                i2 = binChunk[idxStart + i + 2];
                            }

                            // Flip winding order for handedness flip (Z -> -Z)
                            tList.Add(baseVertex + i0);
                            tList.Add(baseVertex + i2);
                            tList.Add(baseVertex + i1);
                        }
                    }
                }
            }

            // 5. Create the combined GameObject hierarchy
            GameObject envRoot = new GameObject("LobbyLandscapeEnvironment");
            for (int mIdx = 0; mIdx < matCount; mIdx++)
            {
                if (matVerts[mIdx].Count == 0 || matTris[mIdx].Count == 0) continue;

                Mesh combinedMesh = new Mesh();
                combinedMesh.name = "LobbyLandscape_Mat" + mIdx;
                combinedMesh.indexFormat = IndexFormat.UInt32;
                combinedMesh.SetVertices(matVerts[mIdx]);
                combinedMesh.SetNormals(matNorms[mIdx]);
                combinedMesh.SetUVs(0, matUvs[mIdx]);
                combinedMesh.SetTriangles(matTris[mIdx], 0);
                if (mIdx == 0)
                {
                    combinedMesh.RecalculateNormals();
                }
                combinedMesh.RecalculateBounds();

                GameObject layerObj = new GameObject("LandscapeLayer_" + mIdx);
                layerObj.transform.SetParent(envRoot.transform, false);
                MeshFilter mf = layerObj.AddComponent<MeshFilter>();
                mf.sharedMesh = combinedMesh;
                MeshRenderer mr = layerObj.AddComponent<MeshRenderer>();
                mr.sharedMaterial = unityMats[mIdx];

                if (mIdx == 9)
                {
                    // Sky dome should never cast or receive shadows
                    mr.shadowCastingMode = ShadowCastingMode.Off;
                    mr.receiveShadows = false;
                }
                else if (mIdx == 0)
                {
                    // Add collider on the ground layer so lobby raycasts hit the meadow floor
                    MeshCollider mc = layerObj.AddComponent<MeshCollider>();
                    mc.sharedMesh = combinedMesh;
                }
            }

            return envRoot;
        }
        catch (Exception ex)
        {
            Debug.LogWarning("[PigGame] LoadLobbyLandscapeGlb error: " + ex.Message);
            return null;
        }
    }

    public static GameObject LoadBattleBusModel()
    {
        const string cacheKey = "BattleBus_v3";
        if (cachedModelTemplates.TryGetValue(cacheKey, out GameObject cachedBus) && cachedBus != null)
        {
            GameObject clone = Instantiate(cachedBus);
            clone.name = "BattleBusModel";
            clone.SetActive(true);
            return clone;
        }

        GameObject loaded = null;
#if UNITY_EDITOR
        try
        {
            GameObject busAsset = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>("Assets/battle_bus.glb");
            if (busAsset != null)
            {
                loaded = Instantiate(busAsset);
            }
        }
        catch {}
#endif
        if (loaded == null)
        {
            string streamingBusPath = Path.Combine(PigStreamingAssets.Root, "battle_bus.glb");
            if (File.Exists(streamingBusPath))
            {
                try { loaded = LoadGlbFromPathInternal(streamingBusPath); } catch {}
            }
        }

        if (loaded == null)
        {
            string busPath = Path.Combine(Application.dataPath, "battle_bus.glb");
            if (File.Exists(busPath))
            {
                try { loaded = LoadGlbFromPathInternal(busPath); } catch {}
            }
        }

        if (loaded == null)
        {
            loaded = CreateProceduralBattleBus();
        }

        if (loaded != null)
        {
            if (cachedTemplateHolder == null)
            {
                cachedTemplateHolder = new GameObject("PigModelTemplateCache");
                DontDestroyOnLoad(cachedTemplateHolder);
                cachedTemplateHolder.SetActive(false);
            }
            GameObject tpl = Instantiate(loaded, cachedTemplateHolder.transform);
            tpl.name = cacheKey + "_Template";
            tpl.SetActive(false);
            cachedModelTemplates[cacheKey] = tpl;
        }

        return loaded;
    }

    public static GameObject CreateProceduralBattleBus()
    {
        GameObject busRoot = new GameObject("ProceduralBattleBus");

        Color busBlue = new Color(0.12f, 0.44f, 0.88f);
        Color trimYellow = new Color(0.98f, 0.80f, 0.12f);
        Color glassCol = new Color(0.15f, 0.22f, 0.28f, 0.85f);
        Color wheelCol = new Color(0.12f, 0.12f, 0.14f);

        // 1. Bus Chassis / Body
        GameObject body = GameObject.CreatePrimitive(PrimitiveType.Cube);
        body.name = "BusBody";
        body.transform.SetParent(busRoot.transform, false);
        body.transform.localPosition = new Vector3(0f, 1.4f, 0f);
        body.transform.localScale = new Vector3(2.6f, 1.9f, 6.8f);
        Destroy(body.GetComponent<Collider>());
        body.GetComponent<Renderer>().material = MakeMaterial(busBlue, null, 0.4f, 0.2f);

        // 2. Yellow Bumper Stripes & Trim
        GameObject stripe = GameObject.CreatePrimitive(PrimitiveType.Cube);
        stripe.name = "BusStripe";
        stripe.transform.SetParent(body.transform, false);
        stripe.transform.localPosition = new Vector3(0f, -0.32f, 0f);
        stripe.transform.localScale = new Vector3(1.02f, 0.18f, 1.01f);
        Destroy(stripe.GetComponent<Collider>());
        stripe.GetComponent<Renderer>().material = MakeMaterial(trimYellow, null, 0.5f);

        // 3. Side Windows
        for (int side = -1; side <= 1; side += 2)
        {
            GameObject windowStrip = GameObject.CreatePrimitive(PrimitiveType.Cube);
            windowStrip.name = "BusWindows_" + (side > 0 ? "R" : "L");
            windowStrip.transform.SetParent(body.transform, false);
            windowStrip.transform.localPosition = new Vector3(side * 0.51f, 0.22f, -0.05f);
            windowStrip.transform.localScale = new Vector3(0.04f, 0.42f, 0.82f);
            Destroy(windowStrip.GetComponent<Collider>());
            windowStrip.GetComponent<Renderer>().material = MakeMaterial(glassCol, null, 0.85f);
        }

        // 4. Wheels
        float[] wheelZ = new float[] { -2.1f, 2.1f };
        foreach (float z in wheelZ)
        {
            for (int side = -1; side <= 1; side += 2)
            {
                GameObject wheel = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                wheel.name = "BusWheel";
                wheel.transform.SetParent(busRoot.transform, false);
                wheel.transform.localPosition = new Vector3(side * 1.35f, 0.55f, z);
                wheel.transform.localRotation = Quaternion.Euler(0f, 0f, 90f);
                wheel.transform.localScale = new Vector3(1.0f, 0.32f, 1.0f);
                Destroy(wheel.GetComponent<Collider>());
                wheel.GetComponent<Renderer>().material = MakeMaterial(wheelCol, null, 0.1f);
            }
        }

        // 5. Hot Air Balloon & Burner Flame Rig
        GameObject balloon = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        balloon.name = "BusHotAirBalloon";
        balloon.transform.SetParent(busRoot.transform, false);
        balloon.transform.localPosition = new Vector3(0f, 5.2f, 0f);
        balloon.transform.localScale = new Vector3(4.8f, 5.4f, 4.8f);
        Destroy(balloon.GetComponent<Collider>());
        balloon.GetComponent<Renderer>().material = MakeMaterial(busBlue, null, 0.3f, 0.1f);

        // Balloon yellow equator belt
        GameObject balloonBelt = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        balloonBelt.name = "BalloonBelt";
        balloonBelt.transform.SetParent(balloon.transform, false);
        balloonBelt.transform.localPosition = Vector3.zero;
        balloonBelt.transform.localScale = new Vector3(1.01f, 0.12f, 1.01f);
        Destroy(balloonBelt.GetComponent<Collider>());
        balloonBelt.GetComponent<Renderer>().material = MakeMaterial(trimYellow, null, 0.5f);

        // Burner fire emitter
        GameObject burner = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        burner.name = "BalloonBurner";
        burner.transform.SetParent(busRoot.transform, false);
        burner.transform.localPosition = new Vector3(0f, 2.7f, 0f);
        burner.transform.localScale = new Vector3(0.6f, 0.4f, 0.6f);
        Destroy(burner.GetComponent<Collider>());
        burner.GetComponent<Renderer>().material = MakeMaterial(new Color(1f, 0.6f, 0.1f), null, 0.8f, 0f, new Color(1f, 0.5f, 0.05f));

        return busRoot;
    }

    private PigFighter SpawnSingleFighter(string glbPath, Vector3 pos, Quaternion rot, bool isAi, string nameTag, int team = 0)
    {
        GameObject pigRoot = new GameObject(isAi ? "AIPig_" + nameTag : "CustomPigPlayer");
        // Center pigRoot at origin while importing and normalizing 3D mesh
        pigRoot.transform.position = Vector3.zero;
        pigRoot.transform.rotation = Quaternion.identity;

        GameObject loadedGlb = null;
        if (!string.IsNullOrEmpty(glbPath))
            loadedGlb = LoadGlbFromPath(glbPath);

        if (loadedGlb != null)
        {
            loadedGlb.transform.SetParent(pigRoot.transform, false);
            loadedGlb.transform.localPosition = Vector3.zero;
            loadedGlb.transform.localRotation = Quaternion.identity;

            Bounds b = GetModelBounds(loadedGlb);
            float maxDim = Mathf.Max(b.size.x, b.size.y, b.size.z);
            if (maxDim > 0.0001f) loadedGlb.transform.localScale = Vector3.one * (2.6f / maxDim);

            b = GetModelBounds(loadedGlb);
            // With pigRoot at (0,0,0) and rotation identity, b is exact local offset
            loadedGlb.transform.localPosition = new Vector3(-b.center.x, -b.min.y, -b.center.z);
        }
        else
        {
            GameObject sphere = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            sphere.transform.SetParent(pigRoot.transform, false);
            sphere.transform.localPosition = new Vector3(0f, 1.0f, 0f);
            sphere.GetComponent<Renderer>().material = MakeMaterial(new Color(0.85f, 0.70f, 0.61f));
            loadedGlb = sphere;
        }

        // Place pigRoot at the assigned spawn position & rotation in the arena
        pigRoot.transform.position = pos;
        pigRoot.transform.rotation = rot;

        // Attach Fighter Component
        PigFighter fighter = pigRoot.AddComponent<PigFighter>();
        fighter.isAI = isAi;
        fighter.fighterName = nameTag;
        fighter.teamId = team;
        fighter.modelVisual = loadedGlb.transform;
        fighter.abilityType = GetAbilityTypeForSkin(glbPath);
        fighter.ApplyClassBalanceStats();

        // Add CharacterController for robust continuous PhysX collision (tight pig body hurtbox)
        CharacterController cc = pigRoot.AddComponent<CharacterController>();
        cc.center = new Vector3(0f, 0.92f, 0f);
        cc.radius = 0.68f;
        cc.height = 1.84f;
        cc.stepOffset = 0.45f;
        cc.slopeLimit = 60.0f;
        cc.skinWidth = 0.06f;
        cc.minMoveDistance = 0f;

        fighter.characterController = cc;

        return fighter;
    }

    private PigAbilityType GetAbilityTypeForSkin(string path)
    {
        if (string.IsNullOrEmpty(path)) return PigAbilityType.BellySlam;
        string lower = path.ToLowerInvariant();
        if (lower.Contains("cowboy")) return PigAbilityType.WildWestLasso;
        if (lower.Contains("chris") || lower.Contains("xmas") || lower.Contains("holiday")) return PigAbilityType.BlizzardSlam;
        if (lower.Contains("angel")) return PigAbilityType.DivineAscent;
        if (lower.Contains("car_pig") || lower.Contains("carpig")) return PigAbilityType.NitroRam;
        if (lower.Contains("halloween")) return PigAbilityType.PumpkinBomb;
        if (lower.Contains("67pig") || lower.Contains("67_pig")) return PigAbilityType.AppleRocket;
        if (lower.Contains("aqua")) return PigAbilityType.TidalBubble;
        if (lower.Contains("boss_pig") || lower.Contains("bosspig")) return PigAbilityType.HostileTakeover;
        if (lower.Contains("warpig") || lower.Contains("war_pig")) return PigAbilityType.MinigunSuppression;
        return PigAbilityType.BellySlam;
    }

    private string GetSkinDisplayName(string path)
    {
        if (string.IsNullOrEmpty(path)) return "Classic Pig";
        string lower = path.ToLowerInvariant();
        if (lower.Contains("cowboy")) return "Sheriff Cowboy Pig";
        if (lower.Contains("chris") || lower.Contains("xmas") || lower.Contains("holiday")) return "Holiday Blizzard Pig";
        if (lower.Contains("angel")) return "Celestial Angel Pig";
        if (lower.Contains("car_pig") || lower.Contains("carpig")) return "Hotrod Car Pig";
        if (lower.Contains("halloween")) return "Spooky Pumpkin Pig";
        if (lower.Contains("67pig") || lower.Contains("67_pig")) return "Agent 67 Pig";
        if (lower.Contains("aqua")) return "Deep Sea Aqua Pig";
        if (lower.Contains("boss_pig") || lower.Contains("bosspig")) return "Big Boss Pig";
        if (lower.Contains("warpig") || lower.Contains("war_pig")) return "War Pig";
        return "Classic Pig";
    }

    // ======================== MATCH LOOP & ELIMINATIONS ========================

    public static void ReturnToLobbyFromMatch()
    {
        Time.timeScale = 1.0f;
        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;
        PigCombatFeedback.Clear();

        try
        {
            if (PigMultiplayerController.Instance != null && PigMultiplayerController.Instance.InRoom)
            {
                if (PigMultiplayerController.Instance.IsHost)
                {
                    PigMultiplayerController.Instance.SendReturnToLobby();
                }
                else
                {
                    // Client leaving match: mark out of match so incoming Host packets don't trap the client in-game
                    PigMultiplayerController.Instance.isInMatch = false;
                }
            }
        }
        catch {}

        MainMenu.ReturnToMenu();
    }

    public void InitializeStorm(int seed)
    {
        stormRandom = new System.Random(seed ^ 0x5A39B21);
        float maxRad = GetPlayableArenaRadius();
        currentStormPhase = 1;
        isStormShrinking = false;
        currentStormCenter = Vector2.zero;
        currentStormRadius = maxRad * STORM_INITIAL_RADIUS_RATIO;
        startStormCenter = currentStormCenter;
        startStormRadius = currentStormRadius;

        stormPhaseDuration = STORM_WAIT_TIMES[0];
        stormPhaseTimer = stormPhaseDuration;
        currentStormDamagePerSecond = STORM_TICK_DAMAGES[0];
        stormDamageTickTimer = 1.0f;

        nextStormRadius = maxRad * STORM_RADIUS_RATIOS[0];
        nextStormCenter = PickDeterministicNextStormCenter(currentStormCenter, currentStormRadius, nextStormRadius);

        CreateOrUpdateStormWallVisual();
    }

    private Vector2 PickDeterministicNextStormCenter(Vector2 curCenter, float curRadius, float targetRadius)
    {
        if (targetRadius <= 0.1f) return curCenter;
        if (stormRandom == null) stormRandom = new System.Random(1337);

        float maxOffset = Mathf.Max(0f, (curRadius - targetRadius) * STORM_CENTER_SHIFT_RATIO);
        float angle = (float)(stormRandom.NextDouble() * Math.PI * 2.0);
        float dist = (float)Math.Sqrt(stormRandom.NextDouble()) * maxOffset;
        Vector2 candidate = curCenter + new Vector2(Mathf.Cos(angle) * dist, Mathf.Sin(angle) * dist);

        float maxIsland = GetPlayableArenaRadius() * 0.72f;
        if (candidate.magnitude > maxIsland)
        {
            candidate = candidate.normalized * maxIsland;
        }
        return candidate;
    }

    private readonly List<Transform> stormRingSegments = new List<Transform>();
    private Mesh stormRingMesh;
    private readonly List<Vector3> stormMeshVerts = new List<Vector3>(600);
    private readonly List<Vector3> stormMeshNorms = new List<Vector3>(600);
    private readonly List<int> stormMeshTris = new List<int>(2400);

    // Fortnite-style storm wall: a tall, see-through purple cylinder following the terrain at its base,
    // brightest at the ground and fading out high in the sky, with a slowly swirling streak texture
    private const float STORM_WALL_HEIGHT = 260f;          // meters above the ground (well above the Battle Bus)

    // High enough that a glider can reach any POI from the bus line on the bigger island (~530 m of glide)
    public const float BUS_FLIGHT_ALTITUDE = 200f;
    private readonly List<Color> stormMeshColors = new List<Color>(800);
    private readonly List<Vector2> stormMeshUVs = new List<Vector2>(800);
    private Texture2D stormWallTexture;

    private static readonly float[] STORM_WALL_ROW_HEIGHTS = { -3f, 0.4f, 6f, 30f, 80f, STORM_WALL_HEIGHT };
    private static readonly float[] STORM_WALL_ROW_ALPHAS  = { 0.70f, 0.70f, 0.55f, 0.42f, 0.25f, 0f };

    private static Texture2D BuildStormWallTexture()
    {
        const int w = 128, h = 128;
        Texture2D tex = new Texture2D(w, h, TextureFormat.RGBA32, false) { name = "StormWallStreaks", wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Bilinear };
        Color[] px = new Color[w * h];
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                // Tileable swirling streaks: two layers of noise stretched vertically
                float u = (float)x / w, v = (float)y / h;
                float n1 = Mathf.PerlinNoise(u * 8f, v * 2f + Mathf.Sin(u * Mathf.PI * 2f) * 0.6f);
                float n2 = Mathf.PerlinNoise(u * 21f + 7.3f, v * 4f + 3.1f);
                float streak = Mathf.Clamp01(0.55f + (n1 - 0.5f) * 0.9f + (n2 - 0.5f) * 0.5f);
                // Fade the noise toward the left/right seam so the repeat is invisible
                float seam = Mathf.SmoothStep(0f, 1f, Mathf.Min(u, 1f - u) * 8f);
                float val = Mathf.Lerp(0.6f, streak, seam);
                px[y * w + x] = new Color(0.82f + val * 0.18f, 0.55f + val * 0.35f, 1f, Mathf.Lerp(0.55f, 1f, val));
            }
        }
        tex.SetPixels(px);
        tex.Apply();
        return tex;
    }

    private void CreateOrUpdateStormWallVisual()
    {
        const int segCount = 160;
        int rows = STORM_WALL_ROW_HEIGHTS.Length;
        if (stormWallObj == null)
        {
            stormWallObj = new GameObject("FortniteStormRing");
            stormRingSegments.Clear();
            if (stormWallTexture == null) stormWallTexture = BuildStormWallTexture();
            stormWallMat = PigAbilityVisuals.MakeTranslucent(new Color(0.78f, 0.32f, 1f, 1f));
            stormWallMat.mainTexture = stormWallTexture;
            stormWallMat.renderQueue = (int)RenderQueue.Transparent + 20;

            MeshFilter mf = stormWallObj.AddComponent<MeshFilter>();
            MeshRenderer mr = stormWallObj.AddComponent<MeshRenderer>();
            mr.sharedMaterial = stormWallMat;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = false;

            stormRingMesh = new Mesh { name = "ContinuousStormCircleMesh" };
            stormRingMesh.MarkDynamic();
            mf.sharedMesh = stormRingMesh;

            arenaObjects.Add(stormWallObj);
        }

        if (stormRingMesh == null) return;

        float visualRad = Mathf.Max(0.5f, currentStormRadius);
        BlitzIslandGenerator blitz = BlitzIslandGenerator.Instance;

        stormMeshVerts.Clear();
        stormMeshNorms.Clear();
        stormMeshColors.Clear();
        stormMeshUVs.Clear();
        stormMeshTris.Clear();

        // Texture repeats roughly every 40 m around the wall and every 50 m up it
        float circumference = Mathf.PI * 2f * visualRad;
        float uRepeats = Mathf.Max(1f, Mathf.Round(circumference / 40f));

        for (int i = 0; i <= segCount; i++)
        {
            float t = (float)i / segCount;
            float a = (i % segCount) / (float)segCount * Mathf.PI * 2f;
            float ca = Mathf.Cos(a);
            float sa = Mathf.Sin(a);
            float wx = currentStormCenter.x + ca * visualRad;
            float wz = currentStormCenter.y + sa * visualRad;
            float gy = (blitz != null) ? Mathf.Max(0f, blitz.GetWorldHeight(wx, wz)) : 0.15f;
            Vector3 inward = new Vector3(-ca, 0f, -sa);

            for (int r = 0; r < rows; r++)
            {
                float hgt = STORM_WALL_ROW_HEIGHTS[r];
                stormMeshVerts.Add(new Vector3(wx, gy + hgt, wz));
                stormMeshNorms.Add(inward);
                stormMeshColors.Add(new Color(1f, 1f, 1f, STORM_WALL_ROW_ALPHAS[r]));
                stormMeshUVs.Add(new Vector2(t * uRepeats, (hgt + 3f) / 50f));
            }

            if (i < segCount)
            {
                int b0 = i * rows;
                int b1 = (i + 1) * rows;
                for (int r = 0; r < rows - 1; r++)
                {
                    stormMeshTris.Add(b0 + r); stormMeshTris.Add(b1 + r); stormMeshTris.Add(b0 + r + 1);
                    stormMeshTris.Add(b0 + r + 1); stormMeshTris.Add(b1 + r); stormMeshTris.Add(b1 + r + 1);
                }
            }
        }

        stormRingMesh.Clear();
        stormRingMesh.SetVertices(stormMeshVerts);
        stormRingMesh.SetNormals(stormMeshNorms);
        stormRingMesh.SetColors(stormMeshColors);
        stormRingMesh.SetUVs(0, stormMeshUVs);
        stormRingMesh.SetTriangles(stormMeshTris, 0);
        stormRingMesh.RecalculateBounds();

        // Slow swirl: streaks drift sideways and upward
        if (stormWallMat != null) stormWallMat.mainTextureOffset = new Vector2(Time.time * 0.012f, -Time.time * 0.035f);
    }

    public bool IsPositionOutsideStorm(Vector3 worldPos)
    {
        Vector2 p2 = new Vector2(worldPos.x, worldPos.z);
        return Vector2.Distance(p2, currentStormCenter) > (currentStormRadius + 0.25f);
    }

    public Vector3 ClampPointInsideSafeZone(Vector3 worldPos, float margin = 4f)
    {
        // Bot roam/drop waypoints anticipate the announced next circle during waits, before the wall starts moving.
        // Their existing high-priority storm escape still takes over near the current edge.
        Vector2 targetCenter = nextStormCenter;
        float targetRad = Mathf.Max(4f, nextStormRadius - margin);
        Vector2 p2 = new Vector2(worldPos.x, worldPos.z);
        Vector2 delta = p2 - targetCenter;
        if (delta.magnitude > targetRad)
        {
            Vector2 clamped = targetCenter + delta.normalized * (targetRad * 0.78f);
            return new Vector3(clamped.x, worldPos.y, clamped.y);
        }
        return worldPos;
    }

    private void UpdateStorm(float dt)
    {
        if (matchEnded) return;

        int phaseIdx = Mathf.Clamp(currentStormPhase - 1, 0, MAX_STORM_PHASES - 1);
        currentStormDamagePerSecond = STORM_TICK_DAMAGES[phaseIdx];

        if (stormPhaseTimer > 0f)
        {
            stormPhaseTimer -= dt;
            if (isStormShrinking)
            {
                float progress = 1f - Mathf.Clamp01(stormPhaseTimer / Mathf.Max(0.01f, stormPhaseDuration));
                currentStormCenter = Vector2.Lerp(startStormCenter, nextStormCenter, progress);
                currentStormRadius = Mathf.Lerp(startStormRadius, nextStormRadius, progress);
            }

            if (stormPhaseTimer <= 0f)
            {
                if (!isStormShrinking)
                {
                    // Transition from Waiting -> Shrinking!
                    isStormShrinking = true;
                    startStormCenter = currentStormCenter;
                    startStormRadius = currentStormRadius;
                    // Translation makes one side close faster than radius reduction alone. Preserve walking fairness
                    // on other map scales too; the default 576 m island uses the fixed 8-minute schedule above.
                    float edgeTravel = Mathf.Max(0f, startStormRadius - nextStormRadius) +
                        Vector2.Distance(startStormCenter, nextStormCenter);
                    stormPhaseDuration = Mathf.Max(STORM_SHRINK_TIMES[phaseIdx], edgeTravel / STORM_MAX_EDGE_SPEED);
                    stormPhaseTimer = stormPhaseDuration;
                    announcementText = $"⚡ STORM PHASE {currentStormPhase} SHRINKING! ({currentStormDamagePerSecond:F0} HP/S TICK) — GET TO THE SAFE ZONE!";
                    announcementTimer = 4.0f;
                }
                else
                {
                    // Finished shrinking this phase
                    currentStormCenter = nextStormCenter;
                    currentStormRadius = nextStormRadius;
                    isStormShrinking = false;

                    if (currentStormPhase < MAX_STORM_PHASES)
                    {
                        currentStormPhase++;
                        int nextIdx = Mathf.Clamp(currentStormPhase - 1, 0, MAX_STORM_PHASES - 1);
                        currentStormDamagePerSecond = STORM_TICK_DAMAGES[nextIdx];
                        stormPhaseDuration = STORM_WAIT_TIMES[nextIdx];
                        stormPhaseTimer = stormPhaseDuration;
                        startStormCenter = currentStormCenter;
                        startStormRadius = currentStormRadius;
                        nextStormRadius = GetPlayableArenaRadius() * STORM_RADIUS_RATIOS[nextIdx];
                        nextStormCenter = PickDeterministicNextStormCenter(currentStormCenter, currentStormRadius, nextStormRadius);
                        announcementText = $"⚡ NEW STORM EYE FORMED! NEXT TICK: {currentStormDamagePerSecond:F0} HP/S IN {Mathf.CeilToInt(stormPhaseDuration)}S";
                        announcementTimer = 3.5f;
                    }
                    else
                    {
                        stormPhaseTimer = 0f;
                    }
                }
            }
        }

        CreateOrUpdateStormWallVisual();

        // Apply Fortnite Storm Damage Ticks every 1.0 second to any fighter outside the Storm Eye!
        stormDamageTickTimer -= dt;
        if (stormDamageTickTimer <= 0f)
        {
            stormDamageTickTimer = 1.0f;
            float tickDmg = currentStormDamagePerSecond;
            bool inMultiplayer = (PigMultiplayerController.Instance != null && PigMultiplayerController.Instance.InRoom && PigMultiplayerController.Instance.isInMatch);
            bool isHost = !inMultiplayer || PigMultiplayerController.Instance.IsHost;

            for (int i = 0; i < allFighters.Count; i++)
            {
                PigFighter f = allFighters[i];
                if (f == null || f.isEliminated || f.isBattleBusPassenger) continue;

                // In multiplayer, local client ticks own fighter and Host ticks AI fighters
                if (inMultiplayer && f.isNetworkRemote) continue;

                if (IsPositionOutsideStorm(f.transform.position))
                {
                    f.lastAttackerName = $"THE STORM ({tickDmg:F0} DPS)";
                    f.TakeDamage(tickDmg, Vector3.zero, 0f, null, fromNetwork: false, cause: PigKillCause.Storm);
                }
            }
        }
    }

    private void Update()
    {
        if (pendingPauseAction != PauseConfirm.None)
        {
            PauseConfirm action = pendingPauseAction;
            pendingPauseAction = PauseConfirm.None;
            SetPaused(false);
            if (action == PauseConfirm.Leave) ReturnToLobbyFromMatch();
            else
            {
                // Use the existing host return-to-lobby broadcast before shutting down.
                if (IsNetworkMatch && PigMultiplayerController.Instance.IsHost)
                    PigMultiplayerController.Instance.SendReturnToLobby();
#if UNITY_EDITOR
                UnityEditor.EditorApplication.isPlaying = false;
#else
                Application.Quit();
#endif
            }
            return;
        }
        HandlePauseInput();
        if (IsOfflinePaused) return; // Time.deltaTime still contains the pre-pause value on the opening frame.
        if (pingSystem == null) pingSystem = PigPingSystem.Ensure();

        if (pendingRestart)
        {
            pendingRestart = false;
            RestartMatch();
            return;
        }

        // Announcement timer
        if (announcementTimer > 0f)
        {
            announcementTimer -= Time.deltaTime;
        }

        // Update Fortnite Storm Eye & Damage Ticks (training has no storm)
        if (!isTrainingMode) UpdateStorm(Time.deltaTime);

        // In Team modes (Duo/Squad), if local player is eliminated and spectating (or waiting), automatically keep them spectating surviving teammates
        if (playerFighter != null && playerFighter.isEliminated && !matchEnded && currentPartyMode != BattlePartyMode.Solo)
        {
            List<PigFighter> aliveTeammates = GetSpectatableFighters();
            if (aliveTeammates.Count > 0 && !isSpectating)
            {
                StartSpectating();
            }
            else if (aliveTeammates.Count == 0 && isSpectating)
            {
                StopSpectating();
            }
        }

        // Spectator mode target tracking & A/D cycling
        if (isSpectating)
        {
            List<PigFighter> spectatable = GetSpectatableFighters();
            if (spectatable.Count == 0)
            {
                StopSpectating();
            }
            else if (currentSpectatedFighter == null || currentSpectatedFighter.isEliminated || !spectatable.Contains(currentSpectatedFighter))
            {
                CycleSpectatorTarget(1);
            }
            else if (!isPaused)
            {
                // Spectate cycling follows the strafe bindings (arrow keys always work too)
                bool prevPressed = PigKeybinds.WasPressedThisFrame(PigBindAction.MoveLeft) || PigKeybinds.WasKeyCodePressedThisFrame(KeyCode.LeftArrow);
                bool nextPressed = PigKeybinds.WasPressedThisFrame(PigBindAction.MoveRight) || PigKeybinds.WasKeyCodePressedThisFrame(KeyCode.RightArrow);

                if (prevPressed) CycleSpectatorTarget(-1);
                else if (nextPressed) CycleSpectatorTarget(1);
            }
        }

        // Check for Fortnite Map Toggle (uses customized ToggleMap keybind or [M])
        bool mapTogglePressed = PigKeybinds.WasPressedThisFrame(PigBindAction.ToggleMap);

        if (mapTogglePressed && !isPaused)
        {
            showTacticalBigMap = !showTacticalBigMap;
        }

    }

    private int pauseInputFrame = -1;
    public void HandlePauseInput()
    {
        if (pauseInputFrame == Time.frameCount) return;
        pauseInputFrame = Time.frameCount;
        MainMenu menu = MainMenu.Instance;
        // Capture listening state before processing: P/backquote may themselves be rebound.
        bool rebinding = menu != null && (menu.IsRebindingKey || menu.RebindHandledThisFrame);
        if (isPaused && rebinding)
        {
            menu.ProcessSettingsRebindInput();
            return;
        }
        bool toggle = PigKeybinds.WasKeyCodePressedThisFrame(PigKeybinds.PauseKey) ||
            (!PigKeybinds.IsKeyBoundToAnyAction(PigKeybinds.PauseAltKey) && PigKeybinds.WasKeyCodePressedThisFrame(PigKeybinds.PauseAltKey)) ||
            (!PigKeybinds.IsKeyBoundToAnyAction(KeyCode.BackQuote) && PigKeybinds.WasKeyCodePressedThisFrame(KeyCode.BackQuote));
        if (!toggle) return;
        if (isPaused && pauseConfirm != PauseConfirm.None) pauseConfirm = PauseConfirm.None;
        else if (showTacticalBigMap) showTacticalBigMap = false;
        else SetPaused(!isPaused);
    }

    /// <summary>
    /// Returns the list of fighters that the local player is allowed to spectate.
    /// In Team Modes (Duo / Squad), strictly restricts spectating to surviving teammates ONLY (like Fortnite).
    /// </summary>
    public List<PigFighter> GetSpectatableFighters()
    {
        List<PigFighter> result = new List<PigFighter>();
        bool teamOnly = (currentPartyMode != BattlePartyMode.Solo);
        int myTeam = playerFighter != null ? playerFighter.teamId : 0;

        for (int i = 0; i < allFighters.Count; i++)
        {
            PigFighter p = allFighters[i];
            if (p == null || p.isEliminated || p == playerFighter) continue;
            if (teamOnly && p.teamId != myTeam) continue;
            result.Add(p);
        }
        return result;
    }

    public void StartSpectating()
    {
        List<PigFighter> allowed = GetSpectatableFighters();
        if (allowed.Count == 0)
        {
            isSpectating = false;
            currentSpectatedFighter = null;
            return;
        }
        isSpectating = true;
        // Keep an open multiplayer overlay when elimination automatically starts spectating.
        CycleSpectatorTarget(0);
    }

    public void StopSpectating()
    {
        isSpectating = false;
        currentSpectatedFighter = null;
        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;
    }

    public void CycleSpectatorTarget(int delta)
    {
        List<PigFighter> alive = GetSpectatableFighters();

        if (alive.Count == 0)
        {
            isSpectating = false;
            currentSpectatedFighter = null;
            return;
        }

        spectateIndex = (spectateIndex + delta) % alive.Count;
        if (spectateIndex < 0) spectateIndex += alive.Count;

        currentSpectatedFighter = alive[spectateIndex];
        RobloxCameraController cam = FindAnyObjectByType<RobloxCameraController>();
        if (cam != null && currentSpectatedFighter != null)
        {
            if (currentSpectatedFighter.isBattleBusPassenger && BattleBusController.Instance != null)
                cam.TrackBattleBus(BattleBusController.Instance.transform);
            else
                cam.TrackPlayer(currentSpectatedFighter.transform);
        }
    }

    // ======================== ELIMINATION FEED (BOTTOM LEFT) ========================
    // Fortnite-style stack of short kill / knock lines. Newest at the bottom, each fades out after a few seconds.

    private class ElimFeedEntry
    {
        public PigFighter victim;
        public PigFighter killer;
        public string killerName;
        public bool downed;
        public PigKillCause cause;
        public PigAbilityType killerAbility;
        public float time;
        public bool involvesLocal;
        public bool involvesTeam;
        public string text;
    }

    private const int ELIM_FEED_MAX_LINES = 6;
    private const float ELIM_FEED_LIFETIME = 6f;
    private readonly List<ElimFeedEntry> elimFeed = new List<ElimFeedEntry>();
    private GUIStyle elimFeedStyle;

    private static string FeedSafeName(string name)
    {
        if (string.IsNullOrEmpty(name)) return "???";
        return name.Replace("<", "‹").Replace(">", "›");
    }

    /// <summary>Verb and ending for a feed line, e.g. "blasted" + " with a Golden Apple Missile".</summary>
    private static void GetFeedPhrase(PigKillCause cause, PigAbilityType ab, bool downed, out string verb, out string suffix)
    {
        verb = downed ? "knocked down" : "eliminated";
        suffix = "";
        switch (cause)
        {
            case PigKillCause.Tackle:
                if (downed) suffix = " with a melee hit"; else verb = "smacked";
                break;
            case PigKillCause.Ability:
                switch (ab)
                {
                    case PigAbilityType.BellySlam: if (downed) suffix = " with a Belly Slam"; else verb = "belly-slammed"; break;
                    case PigAbilityType.NitroRam: if (downed) suffix = " with a Nitro Ram"; else verb = "nitro-rammed"; break;
                    case PigAbilityType.PumpkinBomb: if (!downed) verb = "blew up"; suffix = " with a Pumpkin Bomb"; break;
                    case PigAbilityType.AppleRocket: if (!downed) verb = "blasted"; suffix = " with a Golden Apple Missile"; break;
                    case PigAbilityType.WildWestLasso: if (downed) suffix = " with a lasso"; else verb = "lassoed"; break;
                    case PigAbilityType.BlizzardSlam: if (!downed) verb = "gift-wrapped"; suffix = " with a Holiday Present"; break;
                    case PigAbilityType.DivineAscent: if (!downed) verb = "smote"; suffix = " from the heavens"; break;
                    case PigAbilityType.TidalBubble: if (!downed) verb = "drenched"; suffix = " with a Tidal Bubble"; break;
                    case PigAbilityType.HostileTakeover: if (!downed) verb = "bankrupted"; suffix = " with Money Bags"; break;
                    case PigAbilityType.MinigunSuppression: if (!downed) verb = "shredded"; suffix = " with a Shoulder Minigun"; break;
                }
                break;
            case PigKillCause.Secondary:
                switch (ab)
                {
                    case PigAbilityType.DivineAscent: if (!downed) verb = "shield-bashed"; else suffix = " with a Holy Shield"; break;
                    case PigAbilityType.TidalBubble: if (!downed) verb = "swept away"; suffix = " with a Riptide Dash"; break;
                    case PigAbilityType.HostileTakeover: if (!downed) verb = "sent goons after"; else suffix = " with Hired Goons"; break;
                    case PigAbilityType.MinigunSuppression: if (!downed) verb = "blasted"; suffix = " with Swarm Rockets"; break;
                    default: suffix = " with " + PigKeybinds.KeyLabel(PigBindAction.AbilitySecondary) + " ability"; break;
                }
                break;
            case PigKillCause.Ultimate:
                switch (ab)
                {
                    case PigAbilityType.NitroRam: if (!downed) verb = "ran over"; suffix = " in Demolition Derby"; break;
                    case PigAbilityType.AppleRocket: if (!downed) verb = "vaporized"; suffix = " with a Satellite Strike"; break;
                    case PigAbilityType.TidalBubble: if (!downed) verb = "washed away"; suffix = " with a Tsunami"; break;
                    case PigAbilityType.BlizzardSlam: if (!downed) verb = "froze"; suffix = " in a Whiteout"; break;
                    case PigAbilityType.PumpkinBomb: if (!downed) verb = "pummeled"; suffix = " with a Jack-o'-Barrage"; break;
                    case PigAbilityType.MinigunSuppression: if (!downed) verb = "mowed down"; suffix = " in Siege Mode"; break;
                    default: if (!downed) verb = "destroyed"; suffix = " with an ultimate"; break;
                }
                break;
            case PigKillCause.FireTrail:
                if (!downed) verb = "torched"; suffix = " with the Derby fire trail";
                break;
            case PigKillCause.Fall:
                verb = downed ? "knocked down" : "knocked";
                suffix = " out of the world";
                break;
            case PigKillCause.SquadWipe:
                suffix = " (squad wiped)";
                break;
        }
    }

    private string BuildFeedText(ElimFeedEntry e)
    {
        const string killerCol = "#FFFFFF";
        const string victimCol = "#FF6A45";
        const string textCol = "#D9DEE6";
        string victim = $"<color={victimCol}><b>{FeedSafeName(e.victim != null ? e.victim.fighterName : "???")}</b> ({(e.victim != null ? e.victim.kills : 0)})</color>";

        // Deaths with nobody to credit
        if (e.killer == null || e.cause == PigKillCause.Storm || e.cause == PigKillCause.BleedOut || e.cause == PigKillCause.Disconnected)
        {
            string what;
            switch (e.cause)
            {
                case PigKillCause.Storm: what = e.downed ? "was knocked down by the storm" : "was lost to the storm"; break;
                case PigKillCause.BleedOut: what = "bled out"; break;
                case PigKillCause.Disconnected: what = "left the match"; break;
                case PigKillCause.Fall: what = "fell out of the world"; break;
                case PigKillCause.Bumper: what = "bounced into oblivion"; break;
                case PigKillCause.SquadWipe: what = "was eliminated with their squad"; break;
                default:
                    if (!string.IsNullOrEmpty(e.killerName))
                    {
                        // A named attacker this machine doesn't have a fighter for
                        return $"<color={killerCol}><b>{FeedSafeName(e.killerName)}</b></color><color={textCol}> {(e.downed ? "knocked down" : "eliminated")} </color>{victim}";
                    }
                    what = e.downed ? "was knocked down" : "was eliminated";
                    break;
            }
            return $"{victim}<color={textCol}> {what}</color>";
        }

        GetFeedPhrase(e.cause, e.killerAbility, e.downed, out string verb, out string suffix);
        string killer = $"<color={killerCol}><b>{FeedSafeName(e.killer.fighterName)}</b> ({e.killer.kills})</color>";
        return $"{killer}<color={textCol}> {verb} </color>{victim}<color={textCol}>{suffix}</color>";
    }

    private PigFighter FindFighterByName(string name)
    {
        if (string.IsNullOrEmpty(name)) return null;
        for (int i = 0; i < allFighters.Count; i++)
        {
            PigFighter f = allFighters[i];
            if (f != null && string.Equals(f.fighterName, name, StringComparison.OrdinalIgnoreCase)) return f;
        }
        return null;
    }

    private void AddElimFeedEntry(PigFighter victim, bool downed)
    {
        if (victim == null) return;
        PigKillCause cause = victim.lastDamageCause;
        PigFighter killer = cause == PigKillCause.Storm ? null : (victim.lastAttacker != null ? victim.lastAttacker : FindFighterByName(victim.lastAttackerName));
        if (killer == victim) killer = null;

        ElimFeedEntry e = new ElimFeedEntry
        {
            victim = victim,
            killer = killer,
            killerName = cause == PigKillCause.Storm ? "" : victim.lastAttackerName,
            downed = downed,
            cause = cause,
            killerAbility = killer != null ? killer.abilityType : PigAbilityType.BellySlam,
            time = Time.time
        };
        UpdateFeedInvolvement(e);
        e.text = BuildFeedText(e);
        elimFeed.Add(e);
        while (elimFeed.Count > ELIM_FEED_MAX_LINES) elimFeed.RemoveAt(0);
    }

    private void UpdateFeedInvolvement(ElimFeedEntry e)
    {
        PigFighter me = playerFighter;
        e.involvesLocal = me != null && (e.victim == me || e.killer == me);
        e.involvesTeam = !e.involvesLocal && me != null &&
            ((e.victim != null && e.victim.teamId == me.teamId) || (e.killer != null && e.killer.teamId == me.teamId));
    }

    /// <summary>The owner of a pig reported how it died after this machine already showed the line: correct it.</summary>
    public void RefineEliminationFeed(PigFighter victim, PigKillCause cause, string attackerName)
    {
        for (int i = elimFeed.Count - 1; i >= 0; i--)
        {
            ElimFeedEntry e = elimFeed[i];
            if (e.victim != victim || e.downed) continue;
            if (e.cause == cause) return;
            e.cause = cause;
            victim.lastDamageCause = cause;
            if (cause == PigKillCause.Storm)
            {
                e.killer = null;
                e.killerName = "";
            }
            else if (e.killer == null && !string.IsNullOrEmpty(attackerName))
            {
                e.killer = FindFighterByName(attackerName);
                e.killerName = attackerName;
                if (e.killer != null) e.killerAbility = e.killer.abilityType;
            }
            UpdateFeedInvolvement(e);
            e.text = BuildFeedText(e);
            return;
        }
    }

    private void DrawEliminationFeed(Font fnFont)
    {
        if (elimFeed.Count == 0) return;
        float now = Time.time;
        for (int i = elimFeed.Count - 1; i >= 0; i--)
        {
            if (now - elimFeed[i].time > ELIM_FEED_LIFETIME) elimFeed.RemoveAt(i);
        }
        if (elimFeed.Count == 0) return;

        if (elimFeedStyle == null)
        {
            elimFeedStyle = new GUIStyle(GUI.skin.label)
            {
                richText = true,
                fontSize = 14,
                alignment = TextAnchor.MiddleLeft,
                wordWrap = false,
                clipping = TextClipping.Clip,
                padding = new RectOffset(10, 10, 0, 0)
            };
            elimFeedStyle.normal.textColor = Color.white;
        }
        if (fnFont != null && elimFeedStyle.font != fnFont) elimFeedStyle.font = fnFont;

        // Bottom-left, kept clear of the bottom-centre combat HUD (480 wide)
        const float lineH = 26f;
        const float gap = 3f;
        float maxW = Mathf.Min(460f, (PigUI.Width - 480f) * 0.5f - 30f);
        if (maxW < 220f) maxW = Mathf.Min(460f, PigUI.Width - 40f);
        float x = 20f;
        float bottom = FeedBottom() - (isSpectating ? 80f : 0f);

        Color prevColor = GUI.color;
        int lines = elimFeed.Count;
        for (int i = 0; i < lines; i++)
        {
            ElimFeedEntry e = elimFeed[i];
            float age = now - e.time;
            float alpha = Mathf.Clamp01((ELIM_FEED_LIFETIME - age) / 1f) * Mathf.Clamp01(age / 0.15f);
            float y = bottom - (lines - i) * (lineH + gap);

            GUIContent content = new GUIContent(e.text);
            float w = Mathf.Min(maxW, elimFeedStyle.CalcSize(content).x + 4f);
            Rect r = new Rect(x, y, w, lineH);

            // Dark translucent panel; lines about you or your team get a warm tint and an accent bar
            Color panel = e.involvesLocal ? new Color(0.42f, 0.25f, 0.08f, 0.78f)
                        : (e.involvesTeam ? new Color(0.10f, 0.22f, 0.34f, 0.72f) : new Color(0.08f, 0.08f, 0.10f, 0.62f));
            GUI.color = new Color(panel.r, panel.g, panel.b, panel.a * alpha);
            GUI.DrawTexture(r, Texture2D.whiteTexture);
            if (e.involvesLocal || e.involvesTeam)
            {
                Color accent = e.involvesLocal ? new Color(1f, 0.82f, 0.25f) : new Color(0.35f, 0.75f, 1f);
                GUI.color = new Color(accent.r, accent.g, accent.b, alpha);
                GUI.DrawTexture(new Rect(x, y, 3f, lineH), Texture2D.whiteTexture);
            }

            GUI.color = new Color(1f, 1f, 1f, alpha);
            GUI.Label(r, content, elimFeedStyle);
        }
        GUI.color = prevColor;
    }

    public void OnPigEliminated(PigFighter pig)
    {
        PigBotStats.RecordElimination(pig);
        int aliveCount = GetAlivePigsCount();
        AddElimFeedEntry(pig, false);

        // Every kill goes to the bottom-left feed; the centre banner is kept for kills you're part of
        bool killerIsMe = playerFighter != null && pig != playerFighter && pig.lastDamageCause != PigKillCause.Storm &&
            (pig.lastAttacker == playerFighter || (!string.IsNullOrEmpty(pig.lastAttackerName) &&
             string.Equals(pig.lastAttackerName, playerFighter.fighterName, StringComparison.OrdinalIgnoreCase)));
        if (killerIsMe)
        {
            announcementText = $"YOU ELIMINATED {pig.fighterName.ToUpper()} ({aliveCount} REMAINING)";
            announcementTimer = 3.0f;
        }

        CheckTeamWipe(pig.teamId);
        CheckMatchState();
    }

    /// <summary>A pig was knocked down (Duos/Squads). Announce it and check whether its whole team is now down.</summary>
    public void OnPigDowned(PigFighter pig)
    {
        AddElimFeedEntry(pig, true);
        if (playerFighter != null && pig != playerFighter && pig.lastAttacker == playerFighter)
        {
            announcementText = "YOU KNOCKED DOWN " + pig.fighterName.ToUpper();
            announcementTimer = 3.0f;
        }
        CheckTeamWipe(pig.teamId);
    }

    /// <summary>If nobody on a team is still standing, every downed member is eliminated (team wipe).</summary>
    public void CheckTeamWipe(int teamId)
    {
        for (int i = 0; i < allFighters.Count; i++)
        {
            PigFighter f = allFighters[i];
            if (f != null && f.teamId == teamId && !f.isEliminated && !f.isDowned) return; // someone can still revive
        }
        bool inNetworkMatch = PigMultiplayerController.Instance != null && PigMultiplayerController.Instance.isInMatch;
        List<PigFighter> downed = new List<PigFighter>();
        for (int i = 0; i < allFighters.Count; i++)
        {
            PigFighter f = allFighters[i];
            if (f != null && f.teamId == teamId && f.isDowned && !f.isEliminated) downed.Add(f);
        }
        for (int i = 0; i < downed.Count; i++)
        {
            // The owning machine broadcasts; replicas are eliminated locally right away for responsiveness
            downed[i].lastDamageCause = PigKillCause.SquadWipe;
            downed[i].EliminatePig(fromNetwork: inNetworkMatch && downed[i].isNetworkRemote);
        }
    }

    public int GetPlayerKills()
    {
        return playerFighter != null ? playerFighter.kills : 0;
    }

    public int GetTeamKills()
    {
        if (playerFighter == null) return 0;
        if (currentPartyMode == BattlePartyMode.Solo) return playerFighter.kills;

        int total = 0;
        for (int i = 0; i < allFighters.Count; i++)
        {
            PigFighter p = allFighters[i];
            if (p != null && p.teamId == playerFighter.teamId)
            {
                total += p.kills;
            }
        }
        return total;
    }

    public void CheckMatchState()
    {
        if (matchEnded) return;

        bool playerAlive = (playerFighter != null && !playerFighter.isEliminated);
        bool inMultiplayer = (PigMultiplayerController.Instance != null && PigMultiplayerController.Instance.InRoom && PigMultiplayerController.Instance.isInMatch);
        bool isHost = !inMultiplayer || PigMultiplayerController.Instance.IsHost;

        HashSet<int> aliveTeams = new HashSet<int>();
        HashSet<int> aliveEnemyTeams = new HashSet<int>();
        int enemyFightersAlive = 0;
        PigFighter lastStandingFighter = null;

        for (int i = 0; i < allFighters.Count; i++)
        {
            PigFighter p = allFighters[i];
            if (p != null && !p.isEliminated)
            {
                aliveTeams.Add(p.teamId);
                lastStandingFighter = p;
                if (playerFighter == null || p.teamId != playerFighter.teamId)
                {
                    aliveEnemyTeams.Add(p.teamId);
                    enemyFightersAlive++;
                }
            }
        }

        // Record local player's placement once when eliminated
        if (!playerAlive && !playerEliminatedRecorded)
        {
            playerEliminatedRecorded = true;
            RecordLocalDeath();
            playerWon = false;
            playerRank = currentPartyMode == BattlePartyMode.Solo ? (enemyFightersAlive + 1) : (aliveEnemyTeams.Count + 1);
            SoundManager.PlayDefeat();

            if (currentPartyMode != BattlePartyMode.Solo)
            {
                List<PigFighter> aliveTeammates = GetSpectatableFighters();
                if (aliveTeammates.Count > 0)
                {
                    // Fortnite Team Mode: Immediately transition into spectating surviving teammate!
                    announcementText = $"KNOCKED OUT! SPECTATING TEAMMATE ({aliveTeammates.Count} ALLY ALIVE)";
                    announcementTimer = 4.5f;
                    StartSpectating();
                }
                else
                {
                    announcementText = $"SQUAD ELIMINATED! (RANK #{playerRank})";
                    announcementTimer = 5.0f;
                    if (!matchOutcomeStatsRecorded)
                    {
                        matchOutcomeStatsRecorded = true;
                        MainMenu.RecordMatchOutcome(false);
                    }
                }
            }
            else
            {
                announcementText = $"YOU WERE ELIMINATED! (RANK #{playerRank})";
                announcementTimer = 5.0f;
                if (!matchOutcomeStatsRecorded)
                {
                    matchOutcomeStatsRecorded = true;
                    MainMenu.RecordMatchOutcome(false);
                }
            }

            if (!inMultiplayer && aliveTeams.Count <= 1)
            {
                int winTeam = lastStandingFighter != null ? lastStandingFighter.teamId : -1;
                string winName = lastStandingFighter != null ? lastStandingFighter.fighterName : "AI Bot";
                ApplyNetworkMatchEnd(winTeam, winName);
                return;
            }
        }

        // In Team Mode, if our last surviving teammate just died while we were spectating them, record outcome & stop spectating
        if (!playerAlive && currentPartyMode != BattlePartyMode.Solo && GetSpectatableFighters().Count == 0)
        {
            if (isSpectating) StopSpectating();
            if (!matchOutcomeStatsRecorded)
            {
                playerRank = aliveEnemyTeams.Count + 1;
                matchOutcomeStatsRecorded = true;
                MainMenu.RecordMatchOutcome(false);
            }
        }

        // Check if only 1 team/player remains alive across the entire arena
        if (aliveTeams.Count <= 1 && (allFighters.Count > 1 || !isFillAi))
        {
            int winningTeam = -1;
            foreach (int t in aliveTeams) winningTeam = t;
            string winnerName = lastStandingFighter != null ? lastStandingFighter.fighterName : "Champion";

            if (inMultiplayer)
            {
                // Host authoritatively announces match end so all clients finish simultaneously
                if (isHost)
                {
                    PigMultiplayerController.Instance.SendMatchEnded(winningTeam, winnerName);
                    ApplyNetworkMatchEnd(winningTeam, winnerName);
                }
            }
            else
            {
                ApplyNetworkMatchEnd(winningTeam, winnerName);
            }
        }
    }

    private bool matchOutcomeStatsRecorded = false;

    public void ApplyNetworkMatchEnd(int winningTeam, string winnerName)
    {
        if (matchEnded) return;
        matchEnded = true;
        PigBotStats.WriteReport(allFighters, currentPartyMode);
        isSpectating = false;
        SetPaused(false);
        matchWinnerName = string.IsNullOrEmpty(winnerName) ? "Champion" : winnerName;

        bool localTeamWon = (playerFighter != null && playerFighter.teamId == winningTeam && (!playerFighter.isEliminated || currentPartyMode != BattlePartyMode.Solo));
        if (currentPartyMode == BattlePartyMode.Solo)
        {
            localTeamWon = (playerFighter != null && !playerFighter.isEliminated && playerFighter.teamId == winningTeam);
        }

        playerWon = localTeamWon;
        if (localSurvivalSeconds < 0f) localSurvivalSeconds = Time.time - matchStartTime;
        // Rematch: everyone readies up again on the results screen (the host starts when the party is ready)
        if (PigMultiplayerController.Instance != null && PigMultiplayerController.Instance.InRoom)
            PigMultiplayerController.Instance.ResetReadyForRematch();
        if (!matchOutcomeStatsRecorded)
        {
            matchOutcomeStatsRecorded = true;
            MainMenu.RecordMatchOutcome(playerWon);
        }

        if (playerWon)
        {
            playerRank = 1;
            string modeTitle = currentPartyMode.ToString().ToUpper();
            announcementText = $"VICTORY ROYALE! {modeTitle} CHAMPION!";
            announcementTimer = 4.0f;
            SoundManager.PlayVictory();
        }
        else
        {
            if (playerRank <= 1) playerRank = 2;
            announcementText = $"MATCH OVER! WINNER: {matchWinnerName.ToUpper()}";
            announcementTimer = 4.0f;
        }

        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;
    }

    public int GetAlivePigsCount()
    {
        int count = 0;
        for (int i = 0; i < allFighters.Count; i++)
        {
            if (allFighters[i] != null && !allFighters[i].isEliminated) count++;
        }
        return count;
    }

    // ======================== NETWORK MATCH INFO ========================

    [NonSerialized] public bool isNetworkMatch = false;
    // ======================== HUD & GUI (CACHED STYLES) ========================

    private GUIStyle cachedHeaderStyle;
    private GUIStyle cachedPoiStyle;
    private GUIStyle cachedAnnounceStyle;
    private GUIStyle cachedHpStyle;
    private GUIStyle cachedBtnHudStyle;
    private GUIStyle cachedTagStyle;

    private void EnsureHudStyles(Font fnFont)
    {
        if (cachedHeaderStyle == null)
        {
            cachedHeaderStyle = new GUIStyle(GUI.skin.box)
            {
                font = fnFont,
                fontSize = 18,
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleCenter,
                padding = new RectOffset(8, 8, 2, 2),
                normal = { textColor = Color.white }
            };
        }
        if (cachedPoiStyle == null)
        {
            cachedPoiStyle = new GUIStyle(GUI.skin.label)
            {
                font = fnFont,
                fontSize = 15,
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleCenter,
                padding = new RectOffset(2, 2, 0, 0),
                normal = { textColor = new Color(1f, 0.88f, 0.25f) }
            };
        }
        if (cachedAnnounceStyle == null)
        {
            cachedAnnounceStyle = new GUIStyle(GUI.skin.box)
            {
                font = fnFont,
                fontSize = 16,
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleCenter,
                padding = new RectOffset(8, 8, 2, 2),
                normal = { textColor = new Color(1f, 0.92f, 0.35f) }
            };
        }
        if (cachedHpStyle == null)
        {
            cachedHpStyle = new GUIStyle(GUI.skin.label)
            {
                font = fnFont,
                alignment = TextAnchor.MiddleCenter,
                fontSize = 15,
                fontStyle = FontStyle.Bold,
                padding = new RectOffset(2, 2, 0, 0),
                normal = { textColor = Color.white }
            };
        }
        if (cachedBtnHudStyle == null)
        {
            cachedBtnHudStyle = MainMenu.btnFortniteDarkStyle != null ? new GUIStyle(MainMenu.btnFortniteDarkStyle) : new GUIStyle(GUI.skin.box);
            if (fnFont != null) cachedBtnHudStyle.font = fnFont;
            cachedBtnHudStyle.fontSize = 13;
            cachedBtnHudStyle.alignment = TextAnchor.MiddleCenter;
            cachedBtnHudStyle.padding = new RectOffset(6, 6, 2, 2);
        }
        if (cachedTagStyle == null)
        {
            cachedTagStyle = new GUIStyle(GUI.skin.label)
            {
                font = fnFont,
                alignment = TextAnchor.MiddleCenter,
                fontStyle = FontStyle.Bold,
                padding = new RectOffset(2, 2, 0, 0)
            };
        }
    }

    private void DrawStormScreenOverlay(PigFighter focusFighter, Font fnFont)
    {
        if (matchEnded || focusFighter == null || focusFighter.isEliminated || focusFighter.isBattleBusPassenger)
            return;

        if (!IsPositionOutsideStorm(focusFighter.transform.position))
            return;

        Color prev = GUI.color;
        float pulse = 0.22f + 0.10f * Mathf.Sin(Time.time * 5.5f);
        GUI.color = new Color(0.62f, 0.10f, 0.92f, pulse);

        // Fullscreen purple storm tint + thicker border frame
        GUI.DrawTexture(new Rect(0f, 0f, PigUI.Width, PigUI.Height), Texture2D.whiteTexture);
        GUI.color = new Color(0.72f, 0.16f, 1.0f, pulse * 1.45f);
        float b = 18f;
        GUI.DrawTexture(new Rect(0f, 0f, PigUI.Width, b), Texture2D.whiteTexture);
        GUI.DrawTexture(new Rect(0f, PigUI.Height - b, PigUI.Width, b), Texture2D.whiteTexture);
        GUI.DrawTexture(new Rect(0f, b, b, PigUI.Height - b * 2f), Texture2D.whiteTexture);
        GUI.DrawTexture(new Rect(PigUI.Width - b, b, b, PigUI.Height - b * 2f), Texture2D.whiteTexture);
        GUI.color = prev;

        GUIStyle stormWarnStyle = new GUIStyle(cachedAnnounceStyle)
        {
            font = fnFont,
            fontSize = 15,
            fontStyle = FontStyle.Bold,
            alignment = TextAnchor.MiddleCenter,
            normal = { textColor = new Color(0.95f, 0.65f, 1.0f) }
        };
        float warnW = 460f;
        float warnX = (PigUI.Width - warnW) * 0.5f;
        MainMenu.DrawFittedBox(
            new Rect(warnX, 96f + HudTopShift, warnW, 30f),
            $"⚡ IN THE STORM! (-{currentStormDamagePerSecond:F0} HP/SEC) — HEAD TO SAFE ZONE!",
            stormWarnStyle,
            9);
    }

    private void OnGUI()
    {
        PigUI.Apply();
        MainMenu.EnsureStylesInitialized();
        Font fnFont = MainMenu.GetFortniteFont();
        EnsureHudStyles(fnFont);
        if (isPaused)
        {
            DrawPauseModal();
            return;
        }
        int aliveCount = GetAlivePigsCount();
        int myKills = GetPlayerKills();
        int teamKills = GetTeamKills();

        PigFighter focusFighter = (isSpectating && currentSpectatedFighter != null) ? currentSpectatedFighter : playerFighter;

        // The compass sits at the very top; everything top-centre is pushed below it (kept constant so nothing jumps)
        HudTopShift = GetCompassBottom(GetCompassScale()) + COMPASS_HUD_GAP - 15f;
        float hudTopY = 15f + HudTopShift;

        // 0. Fortnite Purple Storm Screen Vignette when inside the Storm
        DrawStormScreenOverlay(focusFighter, fnFont);

        // 0b. Team ping markers in the world (under the rest of the HUD; same visibility as the compass)
        bool topHudVisible = ShouldShowCompass();
        if (topHudVisible && pingSystem != null && focusFighter != null)
            pingSystem.DrawWorldMarkers(focusFighter.transform.position, fnFont, GetCompassBottom(GetCompassScale()) + 8f);

        // 1. Top Center Status Bar (Includes Kill Count & Combined Team Kills for Duo/Squad!)
        bool isTeamMode = (currentPartyMode != BattlePartyMode.Solo);
        string modeLabel = currentPartyMode.ToString().ToUpper();
        string killStatsText = isTeamMode
            ? $"KILLS: {myKills}  •  TEAM KILLS: {teamKills}"
            : $"KILLS: {myKills}";
        string topStatusStr = $"{modeLabel}  •  ALIVE: {aliveCount}/{allFighters.Count}  •  {killStatsText}";
        float reqTopW = cachedHeaderStyle.CalcSize(new GUIContent(topStatusStr)).x + 36f;
        float topW = Mathf.Clamp(Mathf.Max(isTeamMode ? 580f : 480f, reqTopW), 440f, PigUI.Width - 340f);
        float topX = (PigUI.Width - topW) * 0.5f;
        MainMenu.DrawFittedBox(new Rect(topX, hudTopY, topW, 38f), topStatusStr, cachedHeaderStyle, 10);

        // 1a. Fortnite compass strip above the status bar
        if (topHudVisible) DrawTopCompass(focusFighter, fnFont);

        // Current POI Location Indicator
        string currentPoi = (BlitzIslandGenerator.Instance != null && focusFighter != null)
            ? BlitzIslandGenerator.Instance.GetCurrentPOIName(focusFighter.transform.position)
            : "";
        if (!string.IsNullOrEmpty(currentPoi) && currentPoi != "Ocean" && announcementTimer <= 0f)
        {
            MainMenu.DrawFittedLabel(new Rect(topX, hudTopY + 40f, topW, 22f), currentPoi.ToUpper(), cachedPoiStyle, 10);
        }

        // 2. Announcer Banner
        if (announcementTimer > 0f && !string.IsNullOrEmpty(announcementText))
        {
            float reqAnnW = cachedAnnounceStyle.CalcSize(new GUIContent(announcementText)).x + 40f;
            float annW = Mathf.Clamp(Mathf.Max(topW + 80f, reqAnnW), 480f, PigUI.Width - 80f);
            float annX = (PigUI.Width - annW) * 0.5f;
            MainMenu.DrawFittedBox(new Rect(annX, hudTopY + 43f, annW, 34f), announcementText, cachedAnnounceStyle, 10);
        }

        // 3. Menu & Direct Leave Buttons at top left (works via click or ESC / P / L hotkeys!)
        if (MainMenu.DrawFittedButton(new Rect(20f, 15f, 130f, 38f), PigKeyHints.MenuButton, MainMenu.btnFortniteDarkStyle, 8))
        {
            SetPaused(true);
            return;
        }

        // 3b. Fortnite-Style Top-Left Squad & Ally Panel (Pig Profile Picture on left, Name on top, Health Bar under name)
        DrawFortniteSquadTopLeftPanel(fnFont);

        // 3b. Elimination feed (bottom left)
        DrawEliminationFeed(fnFont);

        // 3c. "Name pinged: X" lines, stacked above the elimination feed's area
        if (pingSystem != null && !isPaused)
            pingSystem.DrawFeed(FeedBottom() - (isSpectating ? 80f : 0f) - ELIM_FEED_MAX_LINES * 29f - 10f, fnFont);

        // 4. Player / Spectated Fighter Combat HUD (Bottom Center) - Shows live HP & ability cooldowns of whoever you are playing or spectating!
        if (focusFighter != null && !focusFighter.isEliminated && !focusFighter.isBattleBusPassenger && !focusFighter.isSkydiving)
        {
            DrawPlayerCombatHud(focusFighter);
        }

        if (!isPaused && !isSpectating && playerFighter != null && !playerFighter.isEliminated && playerFighter.isSkydiving)
        {
            float dropHeight = playerFighter.GetDropHeight();
            string heightLabel = float.IsInfinity(dropHeight) ? "--" : Mathf.RoundToInt(dropHeight).ToString();
            string dropAction = playerFighter.isGliding ? "FREEFALL" : "DEPLOY GLIDER";
            if (playerFighter.isGliding && dropHeight <= PigFighter.GLIDER_RECLOSE_HEIGHT)
                dropAction = "FREEFALL LOCKED";
            string hint = $"[{PigKeybinds.GetBindDisplayString(PigBindAction.Jump)}] {dropAction}  •  {heightLabel} m";
            float hintW = Mathf.Min(460f, PigUI.Width - 40f);
            MainMenu.DrawFittedBox(new Rect((PigUI.Width - hintW) * 0.5f, PigUI.Height - 110f, hintW, 38f),
                hint, cachedHeaderStyle, 10);
        }

        // 5. Overhead Ally Name Tags in 3D Screen Space (Enemies hidden; Ally health is in top-left HUD)
        DrawOverheadFighterTags();
        DrawScannedWarning(focusFighter);

        // 6. Spectator HUD or Elimination / Match End Modal
        bool localPlayerDead = (playerFighter != null && playerFighter.isEliminated);
        if (isPaused)
        {
            DrawPauseModal();
        }
        else if (isSpectating && !matchEnded)
        {
            DrawSpectatorOverlay();
        }
        else if (matchEnded || localPlayerDead)
        {
            DrawMatchEndModal();
        }

        // 7. Fortnite Mini Map & Storm Status Bar (Top Right)
        DrawFortniteMiniMap();

        // 7b. Ping wheel (only open while the ping key is held)
        if (pingSystem != null && !isPaused) pingSystem.DrawWheel(fnFont);

        // 8. Tactical Fullscreen Fortnite Map [TAB / M]
        if (showTacticalBigMap && !isPaused)
        {
            DrawTacticalBigMap();
        }
    }

    private static readonly Dictionary<PigAbilityType, Texture2D> s_PigAvatarCache = new Dictionary<PigAbilityType, Texture2D>();

    private static string GetSkinFileNameForAbility(PigAbilityType skinType)
    {
        switch (skinType)
        {
            case PigAbilityType.WildWestLasso: return "Cowboy_pig.fbx";
            case PigAbilityType.BlizzardSlam:  return "Chrismas_pig.fbx";
            case PigAbilityType.DivineAscent:  return "Angel_pig.fbx";
            case PigAbilityType.NitroRam:      return "Car_pig.glb";
            case PigAbilityType.PumpkinBomb:   return "Halloween_pig.glb";
            case PigAbilityType.AppleRocket:   return "67pig.fbx";
            case PigAbilityType.TidalBubble:   return "aqua_pig.fbx";
            case PigAbilityType.HostileTakeover: return "boss_pig.fbx";
            case PigAbilityType.MinigunSuppression: return "WarPig.fbx";
            default:                           return "shaded_pig.glb";
        }
    }

    private static Texture2D BuildThemedPortraitBackdrop(PigAbilityType skinType, int sz = 128)
    {
        Texture2D bgTex = new Texture2D(sz, sz, TextureFormat.RGBA32, false);
        bgTex.wrapMode = TextureWrapMode.Clamp;
        bgTex.filterMode = FilterMode.Bilinear;
        Color[] cols = new Color[sz * sz];

        for (int y = 0; y < sz; y++)
        {
            float ny = (float)y / (sz - 1);
            for (int x = 0; x < sz; x++)
            {
                float nx = (float)x / (sz - 1);
                Color c;

                if (skinType == PigAbilityType.BellySlam || skinType == PigAbilityType.NitroRam || skinType == PigAbilityType.WildWestLasso)
                {
                    // Clean light studio gray backdrop matching pig.webp, carpig.png, and IMG_2242.jpg
                    float vignette = Mathf.Clamp01(1.04f - Vector2.Distance(new Vector2(nx, ny), new Vector2(0.5f, 0.52f)) * 0.35f);
                    Color baseGray = (skinType == PigAbilityType.WildWestLasso)
                        ? new Color(0.88f, 0.88f, 0.90f, 1f)
                        : new Color(0.83f, 0.83f, 0.85f, 1f);
                    c = baseGray * vignette;
                    c.a = 1f;
                }
                else if (skinType == PigAbilityType.DivineAscent)
                {
                    // Heavenly golden clouds & stairway glow matching IMG_2291.jpg
                    c = Color.Lerp(new Color(0.92f, 0.89f, 0.80f, 1f), new Color(0.76f, 0.88f, 0.98f, 1f), ny);
                    float sunGlow = Mathf.Clamp01(1f - Vector2.Distance(new Vector2(nx, ny), new Vector2(0.82f, 0.86f)) * 1.4f);
                    c = Color.Lerp(c, new Color(1.0f, 0.97f, 0.78f, 1f), sunGlow * 0.75f);
                    float cloud = Mathf.PerlinNoise(nx * 5f + 1.2f, ny * 4f + 2.3f);
                    if (ny < 0.55f || cloud > 0.52f)
                        c = Color.Lerp(c, new Color(0.98f, 0.96f, 0.92f, 1f), 0.55f);
                }
                else if (skinType == PigAbilityType.PumpkinBomb)
                {
                    // Spooky deep purple night sky + orange bats + glowing Jack-O'-Lanterns matching halloweenpig.png
                    c = Color.Lerp(new Color(0.08f, 0.02f, 0.14f, 1f), new Color(0.24f, 0.05f, 0.42f, 1f), ny);
                    // Orange flying bat silhouettes in upper-left sky
                    float bat1 = Vector2.Distance(new Vector2((nx - 0.32f) * 1.0f, (ny - 0.88f) * 2.4f), Vector2.zero);
                    float bat2 = Vector2.Distance(new Vector2((nx - 0.22f) * 1.1f, (ny - 0.74f) * 2.4f), Vector2.zero);
                    if (bat1 < 0.11f || bat2 < 0.11f)
                        c = new Color(0.96f, 0.56f, 0.12f, 1f);
                    // Glowing pumpkins at bottom corners
                    float pL = Vector2.Distance(new Vector2(nx, ny), new Vector2(0.10f, 0.12f));
                    float pR = Vector2.Distance(new Vector2(nx, ny), new Vector2(0.88f, 0.12f));
                    if (pL < 0.16f || pR < 0.16f)
                    {
                        c = new Color(0.92f, 0.36f, 0.08f, 1f);
                        if (((x + y) % 9) < 3 && ny < 0.16f)
                            c = new Color(1.0f, 0.94f, 0.22f, 1f);
                    }
                }
                else if (skinType == PigAbilityType.AppleRocket)
                {
                    // Stacks of gold coins & sparkling diamonds matching 67pig.png
                    float stackStripe = Mathf.Sin(ny * 48f + Mathf.Floor(nx * 8f) * 1.7f) * 0.5f + 0.5f;
                    c = Color.Lerp(new Color(0.52f, 0.36f, 0.10f, 1f), new Color(0.98f, 0.82f, 0.32f, 1f), stackStripe);
                    // Diamond pile in bottom-left
                    if (nx < 0.28f && ny < 0.32f)
                    {
                        float sparkle = ((x * 17 + y * 31) % 7) / 6f;
                        c = Color.Lerp(new Color(0.68f, 0.72f, 0.78f, 1f), Color.white, sparkle);
                    }
                }
                else // PigAbilityType.BlizzardSlam (IMG_2280.jpg)
                {
                    // Snowy midnight winter sky + cabin lantern glow on left + lit Christmas tree on right
                    c = Color.Lerp(new Color(0.12f, 0.18f, 0.32f, 1f), new Color(0.08f, 0.14f, 0.28f, 1f), ny);
                    if (nx > 0.68f)
                    {
                        // Christmas tree pine + warm fairy lights
                        c = new Color(0.12f, 0.28f, 0.14f, 1f);
                        if (((x * 13 + y * 29) % 19) == 0)
                            c = new Color(1.0f, 0.88f, 0.35f, 1f);
                        else if (((x * 19 + y * 11) % 23) == 0)
                            c = new Color(0.92f, 0.16f, 0.18f, 1f);
                    }
                    else if (nx < 0.26f && ny < 0.68f)
                    {
                        // Warm snowy cabin & lantern glow
                        float lantern = Mathf.Clamp01(1f - Vector2.Distance(new Vector2(nx, ny), new Vector2(0.10f, 0.48f)) * 4.5f);
                        c = Color.Lerp(new Color(0.28f, 0.18f, 0.12f, 1f), new Color(1.0f, 0.86f, 0.38f, 1f), lantern);
                    }
                    // Falling snow dots
                    if (ny > 0.65f && ((x * 23 + y * 37) % 29) == 0)
                        c = new Color(0.92f, 0.96f, 1.0f, 1f);
                }

                cols[y * sz + x] = c;
            }
        }

        // Paint high-detail 3/4 front-left realistic chubby pig fallback directly onto the backdrop
        // so even if a 3D mesh is still loading, the portrait matches the 7 uploaded pig photos!
        Color pigBase  = new Color(0.92f, 0.74f, 0.68f, 1f);
        Color pigFold  = new Color(0.74f, 0.56f, 0.50f, 1f);
        Color snoutCol = new Color(0.96f, 0.72f, 0.68f, 1f);
        if (skinType == PigAbilityType.WildWestLasso)
        {
            pigBase  = new Color(0.92f, 0.66f, 0.64f, 1f);
            pigFold  = new Color(0.75f, 0.48f, 0.46f, 1f);
            snoutCol = new Color(0.96f, 0.68f, 0.66f, 1f);
        }

        for (int y = 0; y < sz; y++)
        {
            float ny = (float)y / (sz - 1);
            for (int x = 0; x < sz; x++)
            {
                float nx = (float)x / (sz - 1);
                Color c = cols[y * sz + x];

                // 0. Car Pig tires & rear GT spoiler (carpig.png)
                if (skinType == PigAbilityType.NitroRam)
                {
                    // Rear black GT wing spoiler at upper-right
                    if (nx >= 0.38f && nx <= 0.95f && ny >= 0.76f && ny <= 0.90f)
                    {
                        float wingY = 0.80f + (nx - 0.38f) * 0.12f;
                        if (Mathf.Abs(ny - wingY) < 0.038f || (nx > 0.88f && Mathf.Abs(ny - wingY) < 0.08f))
                            c = new Color(0.10f, 0.11f, 0.13f, 1f);
                    }
                    // Struts
                    if ((Mathf.Abs(nx - 0.52f) < 0.025f || Mathf.Abs(nx - 0.76f) < 0.025f) && ny >= 0.64f && ny <= 0.82f)
                        c = new Color(0.12f, 0.13f, 0.15f, 1f);
                }

                // 0b. Angel Pig feathered white wings on left & right (IMG_2291.jpg)
                if (skinType == PigAbilityType.DivineAscent)
                {
                    float wL = Vector2.Distance(new Vector2((nx - 0.18f) * 1.1f, (ny - 0.56f) * 0.85f), Vector2.zero);
                    float wR = Vector2.Distance(new Vector2((nx - 0.84f) * 0.9f, (ny - 0.52f) * 0.75f), Vector2.zero);
                    if (wL < 0.24f || wR < 0.28f)
                    {
                        float feather = Mathf.Sin((nx + ny) * 40f) * 0.05f;
                        c = new Color(0.95f + feather, 0.94f + feather, 0.90f + feather, 1f);
                    }
                }

                // 0c. Cowboy Pig wide floppy pink ears (IMG_2242.jpg)
                if (skinType == PigAbilityType.WildWestLasso)
                {
                    float earL = Vector2.Distance(new Vector2((nx - 0.20f) * 1.1f, (ny - 0.72f) * 1.8f), Vector2.zero);
                    float earR = Vector2.Distance(new Vector2((nx - 0.80f) * 1.0f, (ny - 0.66f) * 1.6f), Vector2.zero);
                    if (earL < 0.13f || earR < 0.15f)
                        c = new Color(0.84f, 0.48f, 0.50f, 1f);
                }

                // 1. Chubby Wrinkly Pig Body & Head (angled 3/4 toward front-left like all 7 photos)
                float bodyDx = (nx - 0.52f) / 0.35f;
                float bodyDy = (ny - 0.44f) / 0.36f;
                float headDx = (nx - 0.44f) / 0.24f;
                float headDy = (ny - 0.60f) / 0.24f;
                float bodyDist = bodyDx * bodyDx + bodyDy * bodyDy;
                float headDist = headDx * headDx + headDy * headDy;

                if (bodyDist <= 1.0f || headDist <= 1.0f)
                {
                    float d = Mathf.Min(bodyDist, headDist);
                    // Concentric neck/body wrinkle folds
                    float distFromSnout = Vector2.Distance(new Vector2(nx, ny), new Vector2(0.30f, 0.44f));
                    float wrinkle = Mathf.Sin(distFromSnout * 42f);
                    Color skinC = Color.Lerp(pigBase, pigFold, Mathf.Clamp01((-wrinkle - 0.35f) * 0.85f));
                    skinC *= Mathf.Clamp01(1.06f - d * 0.28f);
                    skinC.a = 1f;
                    c = skinC;

                    // Buzzcut dark hair patch on forehead (pig.webp, carpig.png, IMG_2291.jpg)
                    if ((skinType == PigAbilityType.BellySlam || skinType == PigAbilityType.NitroRam || skinType == PigAbilityType.DivineAscent) &&
                        ny >= 0.74f && ny <= 0.84f && Mathf.Abs(nx - 0.45f) < 0.14f)
                    {
                        float hairDist = Mathf.Pow((nx - 0.45f) / 0.14f, 2f) + Mathf.Pow((ny - 0.79f) / 0.05f, 2f);
                        if (hairDist <= 1.0f)
                            c = new Color(0.14f, 0.12f, 0.10f, 1f);
                    }
                }

                // 1b. Christmas Red Scarf with White Reindeer/Snowflakes (IMG_2280.jpg)
                if (skinType == PigAbilityType.BlizzardSlam && bodyDist <= 1.02f)
                {
                    bool neckBand = (ny >= 0.26f && ny <= 0.44f && nx >= 0.36f && nx <= 0.76f && Mathf.Abs((ny - 0.28f) - (nx - 0.40f) * 0.42f) < 0.085f);
                    bool scarfTail = (nx >= 0.50f && nx <= 0.74f && ny >= 0.06f && ny <= 0.36f);
                    if (neckBand || scarfTail)
                    {
                        c = new Color(0.68f, 0.12f, 0.14f, 1f);
                        if (((x + y * 2) % 7 == 0) || (scarfTail && Mathf.Abs(ny - 0.18f) < 0.03f && (x % 4 == 0)))
                            c = new Color(0.95f, 0.92f, 0.88f, 1f);
                    }
                }

                // 1c. Angel White & Gold Mantle Cloak (IMG_2291.jpg)
                if (skinType == PigAbilityType.DivineAscent && bodyDist <= 1.02f && ny <= 0.48f && nx >= 0.22f && nx <= 0.82f)
                {
                    if (ny < 0.38f || nx > 0.62f)
                    {
                        c = new Color(0.95f, 0.94f, 0.90f, 1f);
                        if (Mathf.Abs(ny - 0.26f) < 0.035f || Mathf.Abs(nx - 0.64f) < 0.03f)
                            c = new Color(0.88f, 0.72f, 0.26f, 1f); // Gold trim & clasp
                    }
                }

                // 2. Giant Iconic 3/4 Front-Left Pig Snout & Deep Nostrils (matches all 7 photos!)
                float snDx = (nx - 0.29f) / 0.20f;
                float snDy = (ny - 0.44f) / 0.17f;
                float snDist = snDx * snDx + snDy * snDy;
                if (snDist <= 1.0f)
                {
                    float rimShade = Mathf.Lerp(1.04f, 0.82f, snDist);
                    c = snoutCol * rimShade;
                    c.a = 1f;

                    // Left & Right Dark Nostrils inside snout
                    float nL = Vector2.Distance(new Vector2((nx - 0.20f) * 1.2f, (ny - 0.45f) * 1.0f), Vector2.zero);
                    float nR = Vector2.Distance(new Vector2((nx - 0.34f) * 1.1f, (ny - 0.44f) * 1.0f), Vector2.zero);
                    if (nL < 0.048f || nR < 0.052f)
                    {
                        float nd = Mathf.Min(nL, nR) / 0.05f;
                        c = Color.Lerp(new Color(0.14f, 0.07f, 0.06f, 1f), snoutCol * 0.65f, nd * nd);
                    }
                }

                // 3. Realistic Small Pig Eyes above Snout
                float eyeL = Vector2.Distance(new Vector2(nx, ny), new Vector2(0.32f, 0.69f));
                float eyeR = Vector2.Distance(new Vector2(nx, ny), new Vector2(0.51f, 0.68f));
                if (eyeL < 0.028f || eyeR < 0.030f)
                {
                    c = new Color(0.16f, 0.11f, 0.09f, 1f);
                    if (Vector2.Distance(new Vector2(nx, ny), new Vector2(0.315f, 0.695f)) < 0.010f ||
                        Vector2.Distance(new Vector2(nx, ny), new Vector2(0.505f, 0.685f)) < 0.010f)
                        c = new Color(0.95f, 0.92f, 0.88f, 1f);
                }

                // 4. Skin-Specific Signature Props & Hats from the 7 Images
                if (skinType == PigAbilityType.NitroRam)
                {
                    // Front & Rear Black Racing Tires with Alloy Rims (carpig.png)
                    float wFront = Vector2.Distance(new Vector2((nx - 0.62f) * 1.15f, (ny - 0.20f) * 0.90f), Vector2.zero);
                    float wLeft  = Vector2.Distance(new Vector2((nx - 0.15f) * 1.25f, (ny - 0.20f) * 0.95f), Vector2.zero);
                    float wRear  = Vector2.Distance(new Vector2((nx - 0.88f) * 1.25f, (ny - 0.25f) * 0.95f), Vector2.zero);
                    if (wFront < 0.16f || wLeft < 0.14f || wRear < 0.14f)
                    {
                        c = new Color(0.10f, 0.11f, 0.13f, 1f);
                        if ((wFront > 0.04f && wFront < 0.11f) || (wRear > 0.03f && wRear < 0.09f))
                            c = new Color(0.55f, 0.56f, 0.58f, 1f); // Alloy spokes
                    }
                }
                else if (skinType == PigAbilityType.PumpkinBomb)
                {
                    // Black Witch Hat with Orange Band & Gold Buckle (halloweenpig.png)
                    bool brim = (ny >= 0.73f && ny <= 0.78f && Mathf.Abs(nx - 0.44f) < 0.18f);
                    bool cone = (ny >= 0.77f && ny <= 0.94f && Mathf.Abs(nx - 0.44f) < (0.11f - (ny - 0.77f) * 0.52f));
                    if (brim || cone)
                    {
                        c = new Color(0.06f, 0.06f, 0.08f, 1f);
                        if (ny >= 0.77f && ny <= 0.80f)
                        {
                            c = new Color(0.95f, 0.48f, 0.10f, 1f); // Orange band
                            if (Mathf.Abs(nx - 0.44f) < 0.035f)
                                c = new Color(0.98f, 0.84f, 0.32f, 1f); // Buckle
                        }
                    }
                }
                else if (skinType == PigAbilityType.AppleRocket)
                {
                    // Gold Crown at top + Gold Chain & "67" Diamond Pendant + Gold Scepter (67pig.png)
                    if (ny >= 0.90f && Mathf.Abs(nx - 0.46f) < 0.17f)
                        c = new Color(0.92f, 0.78f, 0.32f, 1f); // Top gold crown rim

                    // Gold Cuban Chain curving from neck to bottom
                    float chainDx = (nx - 0.48f) / 0.25f;
                    float chainDy = (ny - 0.48f) / 0.34f;
                    float chainR = Mathf.Sqrt(chainDx * chainDx + chainDy * chainDy);
                    if (ny < 0.68f && nx > 0.22f && nx < 0.72f && Mathf.Abs(chainR - 0.88f) < 0.065f)
                        c = new Color(0.92f, 0.74f, 0.22f, 1f);

                    // "67" Diamond Pendant at bottom center (nx: 0.26..0.44, ny: 0.02..0.14)
                    if (nx >= 0.26f && nx <= 0.43f && ny >= 0.02f && ny <= 0.14f)
                    {
                        bool in6 = (nx >= 0.26f && nx <= 0.33f && (ny < 0.09f || nx < 0.29f || ny > 0.11f));
                        bool in7 = (nx >= 0.35f && nx <= 0.42f && (ny > 0.11f || Mathf.Abs((nx - 0.36f) - (ny - 0.02f) * 0.45f) < 0.022f));
                        if (in6 || in7)
                            c = new Color(0.98f, 0.94f, 0.72f, 1f);
                    }

                    // Gold & Diamond Scepter on right
                    if (Mathf.Abs((nx - 0.60f) - (ny - 0.02f) * 0.28f) < 0.032f && ny < 0.88f)
                        c = new Color(0.92f, 0.76f, 0.24f, 1f);
                }
                else if (skinType == PigAbilityType.WildWestLasso)
                {
                    // Brown Sheriff Cowboy Hat with Gold 5-Pointed Star (IMG_2242.jpg)
                    float brimCurve = 0.77f + Mathf.Pow((nx - 0.48f) * 2.2f, 2f) * 0.04f;
                    bool brim = (Mathf.Abs(ny - brimCurve) < 0.038f && Mathf.Abs(nx - 0.48f) < 0.26f);
                    bool crown = (ny >= 0.78f && ny <= 0.95f && Mathf.Abs(nx - 0.50f) < (0.16f - (ny - 0.78f) * 0.25f));
                    if (brim || crown)
                    {
                        c = new Color(0.36f, 0.22f, 0.14f, 1f);
                        if (ny >= 0.79f && ny <= 0.82f && crown)
                            c = new Color(0.14f, 0.12f, 0.10f, 1f); // Hat band
                        // Gold Sheriff Star on front of hat
                        if (Vector2.Distance(new Vector2(nx, ny), new Vector2(0.46f, 0.87f)) < 0.045f)
                            c = new Color(0.95f, 0.86f, 0.48f, 1f);
                    }
                    // Wheat straw sticking out left of mouth
                    if (nx >= 0.03f && nx <= 0.19f && Mathf.Abs((ny - 0.24f) - (nx - 0.03f) * 0.85f) < 0.015f)
                        c = new Color(0.84f, 0.72f, 0.36f, 1f);
                }
                else if (skinType == PigAbilityType.BlizzardSlam)
                {
                    // Red Santa Hat with Thick White Fur Trim & Right Pom-Pom (IMG_2280.jpg)
                    float furY = 0.78f - (nx - 0.35f) * 0.22f;
                    if (nx >= 0.30f && nx <= 0.70f && Mathf.Abs(ny - furY) < 0.055f)
                        c = new Color(0.96f, 0.95f, 0.93f, 1f); // White fur trim
                    else if (ny >= 0.72f && ny <= 0.93f && nx >= 0.36f && nx <= 0.74f && ny > furY + 0.03f)
                        c = new Color(0.76f, 0.10f, 0.12f, 1f); // Red Santa cap
                    if (Vector2.Distance(new Vector2(nx, ny), new Vector2(0.74f, 0.60f)) < 0.072f)
                        c = new Color(0.96f, 0.95f, 0.94f, 1f); // Big white pom-pom
                }
                else if (skinType == PigAbilityType.DivineAscent)
                {
                    // Ornate Jeweled Gold Crown + Left Gold Scepter (IMG_2291.jpg)
                    if (ny >= 0.80f && ny <= 0.96f && Mathf.Abs(nx - 0.48f) < 0.16f)
                    {
                        float spikes = Mathf.Sin((nx - 0.32f) * 55f);
                        if (ny < 0.88f || spikes > 0.1f)
                        {
                            c = new Color(0.95f, 0.78f, 0.24f, 1f);
                            if (Mathf.Abs(ny - 0.85f) < 0.02f && Mathf.Abs(nx - 0.48f) < 0.02f)
                                c = new Color(0.85f, 0.14f, 0.16f, 1f); // Ruby gem
                        }
                    }
                }

                // Smooth Circular Crop Mask & Fortnite Cyan Circle Border Ring
                float half = sz * 0.5f;
                float rad = half - 1.5f;
                float dist = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), new Vector2(half, half));
                if (dist > rad + 0.8f)
                {
                    c = Color.clear;
                }
                else if (dist >= rad - 2.2f)
                {
                    float edgeAlpha = Mathf.Clamp01((rad + 0.8f - dist) / 1.2f);
                    float ringBlend = Mathf.Clamp01(1f - Mathf.Abs(dist - (rad - 1.0f)) / 1.5f);
                    c = Color.Lerp(c, new Color(0.25f, 0.88f, 1.0f, 1f), ringBlend);
                    c.a = edgeAlpha;
                }

                cols[y * sz + x] = c;
            }
        }

        bgTex.SetPixels(cols);
        bgTex.Apply(false);
        return bgTex;
    }

    public static Texture2D GetPigAvatarTexture(PigAbilityType skinType, PigFighter fighter = null)
    {
        string expectedName = "PigCircularPFP_v2_" + skinType;
        if (s_PigAvatarCache.TryGetValue(skinType, out Texture2D cached) && cached != null && cached.name == expectedName)
            return cached;

        // 1. Load pre-rendered circular 96x96 PNG of the actual 3D Pig Model + embedded photographic texture
        byte[] circularPngBytes = PigAvatarPortraits.GetCircularPngBytes(skinType);
        if (circularPngBytes != null && circularPngBytes.Length > 64)
        {
            Texture2D tex = new Texture2D(96, 96, TextureFormat.RGBA32, false);
            if (ImageConversion.LoadImage(tex, circularPngBytes))
            {
                tex.name = expectedName;
                tex.wrapMode = TextureWrapMode.Clamp;
                tex.filterMode = FilterMode.Bilinear;
                s_PigAvatarCache[skinType] = tex;
                return tex;
            }
        }

        // 2. Fallback to procedural circular pig portrait
        Texture2D portraitTex = BuildThemedPortraitBackdrop(skinType, 96);
        portraitTex.name = expectedName;
        s_PigAvatarCache[skinType] = portraitTex;
        return portraitTex;
    }

    private string ResolveFighterDisplayName(PigFighter m, int squadIndex)
    {
        if (m == null) return $"Ally {squadIndex}";

        // 1. Local Player always uses the live profile/callsign name
        if (m == playerFighter)
        {
            string myProfileName = MainMenu.GetProfileName();
            if (!string.IsNullOrWhiteSpace(myProfileName))
            {
                m.fighterName = myProfileName;
                return myProfileName;
            }
        }

        // 2. If in a multiplayer room, check live lobbyPlayers roster by networkUserIndex so remote teammate names stay synced
        if (PigMultiplayerController.Instance != null && PigMultiplayerController.Instance.InRoom && !m.isAI)
        {
            var roster = PigMultiplayerController.Instance.lobbyPlayers;
            for (int i = 0; i < roster.Count; i++)
            {
                if (roster[i] != null && roster[i].index == m.networkUserIndex && !string.IsNullOrWhiteSpace(roster[i].name))
                {
                    m.fighterName = roster[i].name.Trim();
                    return m.fighterName;
                }
            }
        }

        if (!string.IsNullOrWhiteSpace(m.fighterName))
            return m.fighterName.Trim();

        return m == playerFighter ? "Player" : $"Ally {squadIndex}";
    }

    private void DrawFortniteSquadTopLeftPanel(Font fnFont)
    {
        if (playerFighter == null) return;

        // Collect Squad Members: Local Player first, then all Allies on the same teamId
        List<PigFighter> squadMembers = new List<PigFighter>(4);
        squadMembers.Add(playerFighter);
        for (int i = 0; i < allFighters.Count; i++)
        {
            PigFighter f = allFighters[i];
            if (f != null && f != playerFighter && f.teamId == playerFighter.teamId)
            {
                squadMembers.Add(f);
            }
        }

        // Fortnite Squad Marker Colors (Blue, Purple, Yellow, Green)
        Color[] squadColors = new Color[]
        {
            new Color(0.20f, 0.78f, 1.00f),
            new Color(0.75f, 0.38f, 1.00f),
            new Color(1.00f, 0.86f, 0.18f),
            new Color(0.25f, 0.95f, 0.48f)
        };

        float startX = 20f;
        float startY = 60f;
        float cardW = 268f;
        float cardH = 56f;
        float gapY = 6f;

        GUIStyle nameStyle = new GUIStyle(GUI.skin.label)
        {
            font = fnFont,
            fontSize = 14,
            fontStyle = FontStyle.Bold,
            alignment = TextAnchor.MiddleLeft,
            padding = new RectOffset(0, 0, 0, 0)
        };

        GUIStyle hpNumStyle = new GUIStyle(GUI.skin.label)
        {
            font = fnFont,
            fontSize = 11,
            fontStyle = FontStyle.Bold,
            alignment = TextAnchor.MiddleRight,
            padding = new RectOffset(0, 5, 0, 0)
        };
        hpNumStyle.normal.textColor = new Color(0.96f, 0.98f, 1.0f, 0.98f);

        Color prevCol = GUI.color;

        for (int i = 0; i < squadMembers.Count; i++)
        {
            PigFighter m = squadMembers[i];
            if (m == null) continue;

            float cy = startY + i * (cardH + gapY);
            Color markerCol = squadColors[i % squadColors.Length];
            bool isElim = m.isEliminated || m.currentHP <= 0f;

            // Sleek translucent Fortnite dark-slate card background
            GUI.color = new Color(0.04f, 0.07f, 0.14f, 0.86f);
            GUI.DrawTexture(new Rect(startX, cy, cardW, cardH), Texture2D.whiteTexture);

            // Left squad color accent stripe
            GUI.color = isElim ? new Color(0.55f, 0.20f, 0.20f, 0.9f) : markerCol;
            GUI.DrawTexture(new Rect(startX, cy, 4f, cardH), Texture2D.whiteTexture);

            // 1. Circular Pig Profile Picture on the Left (46x46 circle portrait of the actual pig they are using)
            Rect avatarRect = new Rect(startX + 8f, cy + 5f, 46f, 46f);
            Texture2D avatarTex = GetPigAvatarTexture(m.abilityType, m);
            GUI.color = isElim ? new Color(0.45f, 0.45f, 0.45f, 0.85f) : Color.white;
            if (avatarTex != null)
            {
                GUI.DrawTexture(avatarRect, avatarTex, ScaleMode.ScaleToFit, true);
            }

            // 2. Top Row (Right of Profile Picture): Player / Ally Name with Fortnite squad diamond marker
            float rightX = startX + 60f;
            float rightW = cardW - 68f;
            string displayName = "◆ " + ResolveFighterDisplayName(m, i);
            Color nameCol = isElim ? new Color(0.68f, 0.70f, 0.74f) : Color.white;
            GUI.color = Color.white;
            MainMenu.DrawFortniteShadowLabel(new Rect(rightX, cy + 5f, rightW, 22f), displayName, nameStyle, nameCol, 1.5f);

            // 3. Bottom Row (Under the Name): Fortnite-style Ally / Player Health Bar
            float barY = cy + 30f;
            float barH = 16f;
            float hpRatio = isElim ? 0f : Mathf.Clamp01(m.currentHP / Mathf.Max(1f, m.maxHP));

            // Health bar dark track
            GUI.color = new Color(0.10f, 0.14f, 0.20f, 0.95f);
            GUI.DrawTexture(new Rect(rightX, barY, rightW, barH), Texture2D.whiteTexture);

            // Health bar fill (Fortnite bright emerald/teal health gradient)
            if (hpRatio > 0f)
            {
                Color fillCol = Color.Lerp(new Color(0.95f, 0.24f, 0.20f, 0.95f), new Color(0.18f, 0.92f, 0.48f, 0.95f), hpRatio);
                GUI.color = fillCol;
                GUI.DrawTexture(new Rect(rightX, barY, rightW * hpRatio, barH), Texture2D.whiteTexture);
            }

            // Health numeric readout inside bar
            GUI.color = Color.white;
            string hpTxt = isElim ? "ELIMINATED" : $"{Mathf.CeilToInt(m.currentHP)} / {Mathf.CeilToInt(m.maxHP)}   SHIELD {Mathf.CeilToInt(m.shieldPoints)}";
            MainMenu.DrawFittedLabel(new Rect(rightX, barY - 1f, rightW, barH + 2f), hpTxt, hpNumStyle, 8);
        }

        GUI.color = prevCol;
    }

    private void DrawPlayerCombatHud(PigFighter hudFighter = null)
    {
        if (hudFighter == null) hudFighter = playerFighter;
        if (hudFighter == null) return;

        bool isSpectatingHud = (isSpectating && hudFighter != playerFighter);
        bool hasUltBar = hudFighter.HasUltimate;
        float hudW = 480f;
        float hudH = hasUltBar ? 192f : 156f;
        float hudX = (PigUI.Width - hudW) * 0.5f;
        float hudY = isSpectatingHud ? (PigUI.Height - hudH - 96f) : (PigUI.Height - hudH - 20f);

        GUIStyle hudBox = MainMenu.cardStyle != null ? MainMenu.cardStyle : new GUIStyle(GUI.skin.box);
        GUI.Box(new Rect(hudX, hudY, hudW, hudH), GUIContent.none, hudBox);

        // HP Bar
        int maxHpDisplay = Mathf.CeilToInt(hudFighter.maxHP);
        float hpRatio = Mathf.Clamp01(hudFighter.currentHP / Mathf.Max(1f, hudFighter.maxHP));
        float barW = hudW - 40f;
        float barH = 22f;
        float barX = hudX + 20f;
        float barY = hudY + 34f;
        GUI.Box(new Rect(barX, barY - 24f, barW, 20f), GUIContent.none);
        Color shieldPrevious = GUI.color;
        GUI.color = new Color(0.15f, 0.6f, 1f);
        GUI.DrawTexture(new Rect(barX, barY - 24f, barW * Mathf.Clamp01(hudFighter.shieldPoints / PigInventorySettings.MaxShield), 20f), Texture2D.whiteTexture);
        GUI.color = shieldPrevious;
        MainMenu.DrawFittedLabel(new Rect(barX, barY - 24f, barW, 20f), "SHIELD: " + Mathf.CeilToInt(hudFighter.shieldPoints), cachedHpStyle, 10);
        if (!isSpectatingHud) hudFighter.DrawInventoryHud(hudY);

        // Background Bar
        GUI.Box(new Rect(barX, barY, barW, barH), GUIContent.none);

        // Colored Fill Bar (Zero Texture2D allocation!)
        Color prevCol = GUI.color;
        GUI.color = Color.Lerp(new Color(0.9f, 0.2f, 0.2f), new Color(0.2f, 0.85f, 0.35f), hpRatio);
        GUI.DrawTexture(new Rect(barX, barY, barW * hpRatio, barH), Texture2D.whiteTexture);
        GUI.color = prevCol;

        // HP Text
        string hpHeader = isSpectatingHud
            ? $"{hudFighter.fighterName.ToUpper()} HP: {Mathf.CeilToInt(hudFighter.currentHP)} / {maxHpDisplay}"
            : $"HP: {Mathf.CeilToInt(hudFighter.currentHP)} / {maxHpDisplay}";
        MainMenu.DrawFittedLabel(new Rect(barX, barY, barW, barH), hpHeader, cachedHpStyle, 10);

        // Stamina Bar (Directly below HP Bar)
        float stamBarH = 18f;
        float stamBarY = barY + barH + 6f;
        float maxStam = Mathf.Max(1f, hudFighter.maxStamina);
        float stamRatio = Mathf.Clamp01(hudFighter.stamina / maxStam);

        GUI.Box(new Rect(barX, stamBarY, barW, stamBarH), GUIContent.none);
        GUI.color = new Color(0.08f, 0.11f, 0.18f, 0.92f);
        GUI.DrawTexture(new Rect(barX, stamBarY, barW, stamBarH), Texture2D.whiteTexture);

        if (stamRatio > 0f)
        {
            Color stamFillCol = hudFighter.isStaminaExhausted
                ? new Color(0.95f, 0.38f, 0.15f, 0.95f)
                : Color.Lerp(new Color(0.15f, 0.58f, 0.96f, 0.95f), new Color(0.22f, 0.92f, 1.0f, 0.95f), stamRatio);
            GUI.color = stamFillCol;
            GUI.DrawTexture(new Rect(barX, stamBarY, barW * stamRatio, stamBarH), Texture2D.whiteTexture);
        }
        GUI.color = prevCol;

        string stamLabel = hudFighter.isStaminaExhausted
            ? $"STAMINA EXHAUSTED ({Mathf.CeilToInt(hudFighter.stamina)} / {Mathf.CeilToInt(maxStam)})"
            : $"STAMINA: {Mathf.CeilToInt(hudFighter.stamina)} / {Mathf.CeilToInt(maxStam)}";
        MainMenu.DrawFittedLabel(new Rect(barX, stamBarY - 1f, barW, stamBarH + 2f), stamLabel, cachedHpStyle, 8);

        float nextRowY = stamBarY + stamBarH + 8f;

        // Ultimate Bar [Z] for any pig with an ult (placed directly above the Q and E abilities)
        if (hasUltBar)
        {
            string ultName = PigFighter.GetUltimateDisplayName(hudFighter.abilityType);
            float passiveSeconds = PigUltimateSettings.Get().charge.passiveChargeSeconds;
            float ultBarH = 26f;
            float ultBarY = nextRowY;
            string zKeyStr = PigKeybinds.GetBindDisplayString(PigBindAction.AbilityUltimate);

            // Dark background track
            GUI.Box(new Rect(barX, ultBarY, barW, ultBarH), GUIContent.none);
            GUI.color = new Color(0.08f, 0.10f, 0.16f, 0.92f);
            GUI.DrawTexture(new Rect(barX, ultBarY, barW, ultBarH), Texture2D.whiteTexture);

            if (hudFighter.isSatelliteTargeting)
            {
                // Agent 67 aiming window: bar drains while you pick the drop spot
                float aimRatio = Mathf.Clamp01(hudFighter.satelliteTargetingTimer / Mathf.Max(0.1f, PigUltimateSettings.Get().satelliteStrike.markDuration));
                float pulse = 0.5f + 0.5f * Mathf.Sin(Time.time * 10f);
                GUI.color = Color.Lerp(new Color(0.9f, 0.08f, 0.08f, 0.95f), new Color(1f, 0.35f, 0.25f, 0.98f), pulse);
                GUI.DrawTexture(new Rect(barX, ultBarY, barW * aimRatio, ultBarH), Texture2D.whiteTexture);
                GUI.color = prevCol;
                string aimLabel = $"{ultName}: AIM & PRESS {PigKeybinds.ConfirmAimKeyName} / {zKeyStr} TO DROP ({hudFighter.satelliteTargetingTimer:F1}s)";
                MainMenu.DrawFittedLabel(new Rect(barX, ultBarY, barW, ultBarH), aimLabel, cachedHpStyle, 9);
            }
            else if (hudFighter.GetActiveUltimateTimeRemaining() > 0f)
            {
                // Self-buff ults (Untouchable, Demolition Derby, Jack-o'-Barrage): countdown while active
                float remaining = hudFighter.GetActiveUltimateTimeRemaining();
                var ucfg = PigUltimateSettings.Get();
                float total = hudFighter.untouchableTimer > 0f ? ucfg.untouchable.duration
                            : (hudFighter.derbyTimer > 0f ? ucfg.demolitionDerby.duration : ucfg.jackOBarrage.fireDuration);
                float ratio = Mathf.Clamp01(remaining / Mathf.Max(0.1f, total));
                GUI.color = Color.Lerp(new Color(0.85f, 0.4f, 0.1f, 0.95f), new Color(1f, 0.8f, 0.2f, 0.95f), ratio);
                GUI.DrawTexture(new Rect(barX, ultBarY, barW * ratio, ultBarH), Texture2D.whiteTexture);
                GUI.color = prevCol;
                MainMenu.DrawFittedLabel(new Rect(barX, ultBarY, barW, ultBarH), $"{ultName} ACTIVE — {remaining:F1}s", cachedHpStyle, 9);
            }
            else if (hudFighter.isUltimateActive)
            {
                // 30-second countdown timer bar while Angry Pig Ultimate is active
                float timerRatio = Mathf.Clamp01(hudFighter.ultimateTimer / PigFighter.ULT_DURATION);
                GUI.color = Color.Lerp(new Color(0.85f, 0.12f, 0.12f, 0.95f), new Color(1.0f, 0.45f, 0.08f, 0.95f), timerRatio);
                GUI.DrawTexture(new Rect(barX, ultBarY, barW * timerRatio, ultBarH), Texture2D.whiteTexture);
                GUI.color = prevCol;

                string ultActiveLabel = $"ANGRY PIG ULT (+{(PigFighter.ANGRY_PIG_DAMAGE_MULTIPLIER - 1f) * 100f:0}% DMG • +{PigFighter.ANGRY_PIG_BONUS_HP:0} HP) — {hudFighter.ultimateTimer:F1}s";
                MainMenu.DrawFittedLabel(new Rect(barX, ultBarY, barW, ultBarH), ultActiveLabel, cachedHpStyle, 9);
            }
            else
            {
                // 5-kill charge bar before Ultimate is activated
                int curKills = Mathf.Clamp(hudFighter.ultKillsCharge, 0, PigFighter.ULT_REQUIRED_KILLS);
                float chargeRatio = Mathf.Clamp01(hudFighter.ultCharge / 100f);
                bool isUltReady = (hudFighter.ultCharge >= 99.9f || curKills >= PigFighter.ULT_REQUIRED_KILLS);

                if (chargeRatio > 0f)
                {
                    if (isUltReady)
                    {
                        float pulse = 0.5f + 0.5f * Mathf.Sin(Time.time * 8f);
                        GUI.color = Color.Lerp(new Color(1.0f, 0.28f, 0.08f, 0.96f), new Color(1.0f, 0.80f, 0.14f, 0.98f), pulse);
                    }
                    else
                    {
                        GUI.color = new Color(0.96f, 0.54f, 0.12f, 0.92f);
                    }
                    GUI.DrawTexture(new Rect(barX, ultBarY, barW * chargeRatio, ultBarH), Texture2D.whiteTexture);
                }

                // Draw 5 kill segment tick marks
                GUI.color = new Color(0f, 0f, 0f, 0.55f);
                for (int seg = 1; seg < PigFighter.ULT_REQUIRED_KILLS; seg++)
                {
                    float segX = barX + (barW * seg / PigFighter.ULT_REQUIRED_KILLS);
                    GUI.DrawTexture(new Rect(segX - 1f, ultBarY, 2f, ultBarH), Texture2D.whiteTexture);
                }
                GUI.color = prevCol;

                // Pulsing glow frame around the bar when the ult is ready
                if (isUltReady)
                {
                    float glow = 0.5f + 0.5f * Mathf.Sin(Time.time * 6f);
                    float g = 2f + glow * 3f;
                    GUI.color = new Color(1f, 0.85f, 0.2f, 0.35f + glow * 0.5f);
                    GUI.DrawTexture(new Rect(barX - g, ultBarY - g, barW + g * 2f, g), Texture2D.whiteTexture);
                    GUI.DrawTexture(new Rect(barX - g, ultBarY + ultBarH, barW + g * 2f, g), Texture2D.whiteTexture);
                    GUI.DrawTexture(new Rect(barX - g, ultBarY, g, ultBarH), Texture2D.whiteTexture);
                    GUI.DrawTexture(new Rect(barX + barW, ultBarY, g, ultBarH), Texture2D.whiteTexture);
                    GUI.color = prevCol;
                }

                string ultReadyName = hudFighter.abilityType == PigAbilityType.BellySlam ? "ANGRY PIG ULTIMATE" : ultName;
                string ultChargeLabel = isUltReady
                    ? $"[{zKeyStr}] {ultReadyName} — READY! (PRESS {zKeyStr})"
                    : $"[{zKeyStr}] {ultName}: {Mathf.FloorToInt(chargeRatio * 100f)}% ({Mathf.CeilToInt((1f - chargeRatio) * passiveSeconds)}s) • DMG & KILLS BOOST";
                MainMenu.DrawFittedLabel(new Rect(barX, ultBarY, barW, ultBarH), ultChargeLabel, cachedHpStyle, 9);
            }

            nextRowY = ultBarY + ultBarH + 8f;
        }

        // Primary [Q] & Secondary/Defensive [E] Ability Buttons Display
        float btnY = nextRowY;
        float btnW = (barW - 14f) * 0.5f;
        float btnH = 48f;

        string qKeyStr = PigKeybinds.GetBindDisplayString(PigBindAction.AbilityPrimary);
        string eKeyStr = PigKeybinds.GetBindDisplayString(PigBindAction.AbilitySecondary);

        // Slot 1: Primary Signature Ability [Q]
        string abilityName = GetAbilityDisplayName(hudFighter.abilityType);
        string abilityStatus = hudFighter.abilityCooldown <= 0f ? "READY" : $"{hudFighter.abilityCooldown:F1}s";
        MainMenu.DrawFittedBox(new Rect(barX, btnY, btnW, btnH), $"[{qKeyStr}] {abilityName}\n{abilityStatus}", cachedBtnHudStyle, 9, allowWrap: true);

        // Slot 2: Secondary / Defensive Ability [E] (Holy Shield for Celestial Angel Pig, Defensive Shields for all fighters)
        string secAbilityName = GetSecondaryAbilityDisplayName(hudFighter.abilityType);
        string secStatus = hudFighter.isHolyShieldActive
            ? "ACTIVE!"
            : (hudFighter.secondaryAbilityCooldown <= 0f ? "READY" : $"{hudFighter.secondaryAbilityCooldown:F1}s");
        MainMenu.DrawFittedBox(new Rect(barX + btnW + 14f, btnY, btnW, btnH), $"[{eKeyStr}] {secAbilityName}\n{secStatus}", cachedBtnHudStyle, 9, allowWrap: true);

        // Fortnite-style "HOLD [F] TO OPEN" Loot Chest Prompt (shown above Combat HUD when in range of an unopened chest)
        if (!isSpectatingHud && !hudFighter.IsUsingItem && hudFighter == playerFighter &&
            (hudFighter.PendingOpenChest != null || (hudFighter.nearestUnopenedChest != null && !hudFighter.nearestUnopenedChest.isOpened)))
        {
            DrawLootChestPromptHud(hudFighter, hudY - 52f);
        }

        if (!isSpectatingHud && hudFighter == playerFighter)
        {
            if (!hudFighter.IsUsingItem || hudFighter.isDowned) DrawDownedAndReviveHud(hudFighter, hudY - 52f);
        }
    }

    /// <summary>Downed banner (bleed-out + downed HP) for yourself, and a "HOLD [F] TO REVIVE" prompt near a downed teammate.</summary>
    private void DrawDownedAndReviveHud(PigFighter me, float combatHudTopY)
    {
        var cfg = PigUltimateSettings.Get().downed;
        Color prev = GUI.color;
        GUIStyle bigStyle = new GUIStyle(cachedHpStyle) { fontSize = 20, alignment = TextAnchor.MiddleCenter };
        GUIStyle smallStyle = new GUIStyle(cachedHpStyle) { fontSize = 13, alignment = TextAnchor.MiddleCenter };
        float w = 520f;
        float x = (PigUI.Width - w) * 0.5f;

        if (me.isDowned)
        {
            float y = PigUI.Height * 0.28f;
            float pulse = 0.5f + 0.5f * Mathf.Sin(Time.time * 5f);
            GUI.color = new Color(0.45f, 0f, 0f, 0.25f + pulse * 0.15f);
            GUI.DrawTexture(new Rect(0f, 0f, PigUI.Width, PigUI.Height), Texture2D.whiteTexture);
            GUI.color = new Color(0.05f, 0.02f, 0.02f, 0.85f);
            GUI.DrawTexture(new Rect(x, y, w, 74f), Texture2D.whiteTexture);
            GUI.color = prev;
            MainMenu.DrawFittedLabel(new Rect(x, y + 4f, w, 28f), $"YOU'RE DOWNED! CRAWL TO A TEAMMATE — {Mathf.Max(0f, me.bleedOutTimer):F0}s", bigStyle, 11);

            float ratio = Mathf.Clamp01(me.downedHealth / Mathf.Max(1f, cfg.downedHealth));
            GUI.color = new Color(0.2f, 0.05f, 0.05f, 0.95f);
            GUI.DrawTexture(new Rect(x + 20f, y + 40f, w - 40f, 22f), Texture2D.whiteTexture);
            GUI.color = new Color(0.9f, 0.15f, 0.12f, 0.95f);
            GUI.DrawTexture(new Rect(x + 20f, y + 40f, (w - 40f) * ratio, 22f), Texture2D.whiteTexture);
            GUI.color = prev;
            MainMenu.DrawFittedLabel(new Rect(x + 20f, y + 40f, w - 40f, 22f), $"DOWNED HP {Mathf.CeilToInt(me.downedHealth)}", smallStyle, 9);
            return;
        }

        // Whiteout: an enemy snow dome blinds you while you're inside
        if (me.whiteoutBlindTimer > 0f)
        {
            float a = PigUltimateSettings.Get().whiteout.enemyVisionWhiteout;
            GUI.color = new Color(0.93f, 0.96f, 1f, a);
            GUI.DrawTexture(new Rect(0f, 0f, PigUI.Width, PigUI.Height), Texture2D.whiteTexture);
            GUI.color = prev;
        }

        if (me.stunTimer > 0f)
        {
            MainMenu.DrawFittedLabel(new Rect(x, PigUI.Height * 0.36f, w, 30f), $"FROZEN / STUNNED — {me.stunTimer:F1}s", bigStyle, 11);
        }

        if (me.ridingVehicle != null)
        {
            MainMenu.DrawFittedLabel(new Rect(x, combatHudTopY - 40f, w, 26f), PigKeyHints.JumpOffHood, bigStyle, 10);
        }
        else if (me.nearestRideableCar != null && me.nearestDownedAlly == null)
        {
            float y = combatHudTopY - 64f;
            GUI.color = new Color(0.12f, 0.05f, 0.02f, 0.85f);
            GUI.DrawTexture(new Rect(x, y, w, 52f), Texture2D.whiteTexture);
            GUI.color = prev;
            MainMenu.DrawFittedLabel(new Rect(x, y + 2f, w, 24f), PigKeyHints.RideHood, bigStyle, 10);
            float ratio = Mathf.Clamp01(me.hoodBoardProgress / Mathf.Max(0.05f, PigUltimateSettings.Get().demolitionDerby.hoodRideHoldSeconds));
            GUI.color = new Color(0.3f, 0.15f, 0.05f, 1f);
            GUI.DrawTexture(new Rect(x + 30f, y + 30f, w - 60f, 12f), Texture2D.whiteTexture);
            GUI.color = new Color(1f, 0.55f, 0.1f, 1f);
            GUI.DrawTexture(new Rect(x + 30f, y + 30f, (w - 60f) * ratio, 12f), Texture2D.whiteTexture);
            GUI.color = prev;
        }

        if (me.nearestDownedAlly != null)
        {
            float y = combatHudTopY - 64f;
            GUI.color = new Color(0.03f, 0.06f, 0.12f, 0.85f);
            GUI.DrawTexture(new Rect(x, y, w, 52f), Texture2D.whiteTexture);
            GUI.color = prev;
            string name = me.nearestDownedAlly.fighterName ?? "TEAMMATE";
            MainMenu.DrawFittedLabel(new Rect(x, y + 2f, w, 24f), PigKeyHints.RevivePrefix + name.ToUpper(), bigStyle, 10);
            float ratio = Mathf.Clamp01(me.reviveProgress / Mathf.Max(0.1f, cfg.reviveHoldSeconds));
            GUI.color = new Color(0.15f, 0.2f, 0.3f, 1f);
            GUI.DrawTexture(new Rect(x + 30f, y + 30f, w - 60f, 12f), Texture2D.whiteTexture);
            GUI.color = new Color(0.25f, 1f, 0.45f, 1f);
            GUI.DrawTexture(new Rect(x + 30f, y + 30f, (w - 60f) * ratio, 12f), Texture2D.whiteTexture);
            GUI.color = prev;
        }
    }

    private void DrawLootChestPromptHud(PigFighter fighter, float combatHudTopY)
    {
        MainMenu.EnsureStylesInitialized();
        Font fnFont = MainMenu.GetFortniteFont();

        float promptW = 340f;
        float promptH = 58f;
        float promptX = (PigUI.Width - promptW) * 0.5f;
        float promptY = combatHudTopY - promptH - 14f;

        GUIStyle cardBox = MainMenu.cardStyle != null ? MainMenu.cardStyle : new GUIStyle(GUI.skin.box);
        GUI.Box(new Rect(promptX, promptY, promptW, promptH), GUIContent.none, cardBox);

        bool waitingForHost = fighter.PendingOpenChest != null;
        float holdRatio = waitingForHost ? 0f : Mathf.Clamp01(fighter.chestOpenProgress / PigLootChest.HOLD_DURATION);
        bool isHolding = waitingForHost || holdRatio > 0.001f;

        GUIStyle promptTitleStyle = new GUIStyle(GUI.skin.label)
        {
            font = fnFont,
            fontSize = 16,
            fontStyle = FontStyle.Bold,
            alignment = TextAnchor.MiddleCenter,
            normal = { textColor = isHolding ? new Color(1.0f, 0.92f, 0.28f) : Color.white }
        };

        string promptLabel = waitingForHost ? "OPENING..." : isHolding
            ? $"OPENING LOOT CHEST... {Mathf.RoundToInt(holdRatio * 100f)}%"
            : PigKeyHints.OpenChest;
        MainMenu.DrawFittedLabel(new Rect(promptX + 12f, promptY + 6f, promptW - 24f, 22f), promptLabel, promptTitleStyle, 10);
        if (waitingForHost) return;   // bar is gone while the host confirms

        // Progress bar track
        float pBarX = promptX + 20f;
        float pBarY = promptY + 33f;
        float pBarW = promptW - 40f;
        float pBarH = 14f;

        GUI.Box(new Rect(pBarX, pBarY, pBarW, pBarH), GUIContent.none);
        Color prev = GUI.color;
        GUI.color = new Color(0.08f, 0.11f, 0.18f, 0.95f);
        GUI.DrawTexture(new Rect(pBarX, pBarY, pBarW, pBarH), Texture2D.whiteTexture);

        if (holdRatio > 0f)
        {
            GUI.color = Color.Lerp(new Color(1.0f, 0.78f, 0.15f, 0.98f), new Color(0.22f, 0.96f, 0.48f, 0.98f), holdRatio);
            GUI.DrawTexture(new Rect(pBarX, pBarY, pBarW * holdRatio, pBarH), Texture2D.whiteTexture);
        }
        GUI.color = prev;
    }

    private string GetAbilityDisplayName(PigAbilityType type)
    {
        switch (type)
        {
            case PigAbilityType.BellySlam: return "BELLY SLAM";
            case PigAbilityType.NitroRam: return "NITRO RAM";
            case PigAbilityType.PumpkinBomb: return "PUMPKIN BOMB";
            case PigAbilityType.AppleRocket: return "APPLE MISSILE";
            case PigAbilityType.WildWestLasso: return "LASSO TACKLE";
            case PigAbilityType.BlizzardSlam: return "PRESENT MORTAR";
            case PigAbilityType.DivineAscent: return "DIVINE ASCENT";
            case PigAbilityType.TidalBubble: return "TIDAL BUBBLE";
            case PigAbilityType.HostileTakeover: return "HOSTILE TAKEOVER";
            case PigAbilityType.MinigunSuppression: return "SHOULDER MINIGUN";
            default: return "SPECIAL";
        }
    }

    private string GetSecondaryAbilityDisplayName(PigAbilityType type)
    {
        switch (type)
        {
            case PigAbilityType.DivineAscent:  return "HOLY SHIELD";
            case PigAbilityType.AppleRocket:   return "RECON PULSE";
            case PigAbilityType.PumpkinBomb:   return "PHANTOM PHASE";
            case PigAbilityType.WildWestLasso: return "DODGE ROLL";
            case PigAbilityType.BlizzardSlam:  return "ICE WALL";
            case PigAbilityType.NitroRam:      return "OIL SLICK";
            case PigAbilityType.BellySlam:     return "MUD WALLOW";
            case PigAbilityType.TidalBubble:   return "RIPTIDE DASH";
            case PigAbilityType.HostileTakeover: return "HIRED GOONS";
            case PigAbilityType.MinigunSuppression: return "SWARM ROCKETS";
            default:                           return "HOLY SHIELD";
        }
    }

    /// <summary>
    /// True if any enemy-marking effect is visible to the local player: their own Recon Pulse [E], or a Satellite Strike [Z]
    /// cast by themselves or a teammate (squad bonus; in solo every pig is its own team so only your own counts).
    /// </summary>
    private bool IsLocalReconActive()
    {
        if (playerFighter == null) return false;
        if (!playerFighter.isEliminated && playerFighter.reconRevealTimer > 0f) return true;
        for (int i = 0; i < allFighters.Count; i++)
        {
            PigFighter s = allFighters[i];
            if (s != null && !s.isEliminated && s.satelliteMarkTimer > 0f && (s == playerFighter || playerFighter.IsAlly(s))) return true;
        }
        return false;
    }

    private bool IsRevealedByRecon(PigFighter f)
    {
        if (f == null || playerFighter == null || f.isEliminated || f.isBattleBusPassenger || playerFighter.IsAlly(f)) return false;

        // Own Recon Pulse (local player only)
        if (!playerFighter.isEliminated && playerFighter.reconRevealTimer > 0f &&
            Vector3.Distance(f.transform.position, playerFighter.transform.position) <= PigFighter.RECON_RANGE)
            return true;

        // Satellite Strike marks from yourself or any teammate
        float markRange = PigUltimateSettings.Get().satelliteStrike.markRange;
        for (int i = 0; i < allFighters.Count; i++)
        {
            PigFighter s = allFighters[i];
            if (s == null || s.isEliminated || s.satelliteMarkTimer <= 0f) continue;
            if (s != playerFighter && !playerFighter.IsAlly(s)) continue;
            if (Vector3.Distance(f.transform.position, s.transform.position) <= markRange) return true;
        }
        return false;
    }

    /// <summary>Recon Pulse: red markers over every enemy within range, visible through walls.</summary>
    private void DrawReconRevealMarkers(Camera cam)
    {
        if (!IsLocalReconActive()) return;
        GUIStyle markStyle = new GUIStyle(GUI.skin.label) { fontSize = 18, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
        markStyle.normal.textColor = new Color(1f, 0.22f, 0.22f);
        GUIStyle distStyle = new GUIStyle(markStyle) { fontSize = 11 };
        for (int i = 0; i < allFighters.Count; i++)
        {
            PigFighter f = allFighters[i];
            if (!IsRevealedByRecon(f)) continue;
            Vector3 sp = PigUI.FromScreen(cam.WorldToScreenPoint(f.transform.position + Vector3.up * 2.4f));
            if (sp.z <= 0.5f) continue;
            float y = PigUI.Height - sp.y;
            GUI.Label(new Rect(sp.x - 14f, y - 14f, 28f, 28f), "▼", markStyle);
            GUI.Label(new Rect(sp.x - 30f, y + 8f, 60f, 18f), $"{Mathf.RoundToInt(sp.z)}m", distStyle);
        }
    }

    /// <summary>"Scanned" warning for the pig you're playing (or spectating) while an enemy Recon Pulse marks it.</summary>
    private void DrawScannedWarning(PigFighter focus)
    {
        if (focus == null || focus.isEliminated || focus.reconMarkTimer <= 0f || focus.reconMarkedByTeam == focus.teamId) return;
        float pulse = 0.75f + 0.25f * Mathf.Sin(Time.unscaledTime * 9f);
        GUIStyle style = new GUIStyle(GUI.skin.label) { fontSize = 22, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
        Rect r = new Rect(PigUI.Width * 0.5f - 300f, PigUI.Height * 0.2f, 600f, 34f);
        Color prev = GUI.color;
        GUI.color = new Color(0.35f, 0f, 0f, 0.55f * pulse);
        GUI.DrawTexture(r, Texture2D.whiteTexture);
        GUI.color = prev;
        MainMenu.DrawFortniteShadowLabel(r, $"⚠ SCANNED! ENEMIES SEE YOU THROUGH WALLS ({Mathf.CeilToInt(focus.reconMarkTimer)}s)", style,
            new Color(1f, 0.3f * pulse, 0.25f * pulse), 2f);
    }

    private void DrawOverheadFighterTags()
    {
        Camera cam = Camera.main;
        if (cam == null) return;
        DrawReconRevealMarkers(cam);

        for (int i = 0; i < allFighters.Count; i++)
        {
            PigFighter p = allFighters[i];
            if (p == null || p.isEliminated || p == playerFighter || p.isBattleBusPassenger) continue;

            // Never show enemy names or enemy health bars! Only show allies.
            bool isTeammate = playerFighter != null && playerFighter.IsAlly(p);
            if (!isTeammate) continue;

            Vector3 worldHead = (p.modelVisual != null)
                ? p.modelVisual.position + Vector3.up * 2.25f
                : p.transform.position + Vector3.up * 2.25f;

            Vector3 screenPos = PigUI.FromScreen(cam.WorldToScreenPoint(worldHead));

            if (screenPos.z > 0.6f && screenPos.z < 75f)
            {
                float dist = screenPos.z;
                float scale = Mathf.Clamp(1.05f - ((dist - 3.5f) / 60f), 0.72f, 1.15f);
                // Fortnite-style overhead teammate name + chevron only (ally health is shown in top-left HUD)
                string allyName = ResolveFighterDisplayName(p, i);
                string fullTag = p.isDowned ? $"✚ DOWNED: {allyName} ({Mathf.Max(0f, p.bleedOutTimer):F0}s)" : "▼ " + allyName;

                cachedTagStyle.fontSize = Mathf.Max(9, Mathf.RoundToInt(12 * scale));
                cachedTagStyle.normal.textColor = p.isDowned ? new Color(1f, 0.35f, 0.3f) : new Color(0.35f, 0.95f, 1.0f);

                float measuredTextW = cachedTagStyle.CalcSize(new GUIContent(fullTag)).x + (16f * scale);
                float tagW = Mathf.Clamp(Mathf.Max(96f * scale, measuredTextW), 80f, 220f);
                float tagH = 22f * scale;

                float screenY = (PigUI.Height - screenPos.y) - tagH;
                float tagX = screenPos.x - (tagW * 0.5f);

                Color prevGuiCol = GUI.color;
                GUI.color = new Color(0.04f, 0.08f, 0.16f, 0.72f);
                GUI.DrawTexture(new Rect(tagX, screenY, tagW, tagH), Texture2D.whiteTexture);
                GUI.color = prevGuiCol;

                MainMenu.DrawFortniteShadowLabel(
                    new Rect(tagX + 4f, screenY + 1f, tagW - 8f, tagH - 2f),
                    fullTag,
                    cachedTagStyle,
                    new Color(0.35f, 0.95f, 1.0f),
                    1.5f);
            }
        }
    }

    /// <summary>Bottom of the left-side feeds; on phones they sit above the move joystick.</summary>
    private static float FeedBottom() => PigTouchControls.TouchMode ? PigUI.Height * 0.48f : PigUI.Height - 24f;

    private void DrawPauseModal()
    {
        Color prev = GUI.color;
        GUI.color = new Color(0.02f, 0.03f, 0.06f, 0.92f);
        GUI.DrawTexture(new Rect(0, 0, PigUI.Width, PigUI.Height), Texture2D.whiteTexture);
        GUI.color = prev;

        Matrix4x4 previousMatrix = GUI.matrix;
        float scale = Mathf.Min(1f, PigUI.Width / PAUSE_MIN_WIDTH, PigUI.Height / PAUSE_MIN_HEIGHT);
        GUI.matrix = PigUI.Matrix * Matrix4x4.Scale(new Vector3(scale, scale, 1f));
        float width = PigUI.Width / scale;
        float height = PigUI.Height / scale;
        MainMenu.DrawFittedLabel(new Rect(24f, 16f, width - 48f, 36f), "MATCH MENU", MainMenu.Instance.PanelTitleStyle, 14);
        MainMenu.DrawFittedLabel(new Rect(24f, 54f, width - 48f, 24f),
            IsNetworkMatch ? "MATCH IS STILL RUNNING • Your pig can still be hit" : (isTrainingMode ? "TRAINING PAUSED" : (matchEnded ? "MATCH ENDED" : "MATCH PAUSED")),
            MainMenu.Instance.PanelTextStyle, 10);

        // A confirmation owns input; disable every underlying control until it is resolved.
        bool previousEnabled = GUI.enabled;
        GUI.enabled = previousEnabled && pauseConfirm == PauseConfirm.None;
        string[] tabs = isTrainingMode ? TrainingPauseTabs : PauseTabs;
        for (int i = 0; i < tabs.Length; i++)
        {
            bool selected = i == 1 && pauseTab == PauseTab.Settings;
            if (!MainMenu.DrawFittedButton(new Rect(24f, 96f + i * 58f, 204f, 48f), tabs[i],
                selected ? MainMenu.btnFortniteYellowStyle : MainMenu.btnFortniteDarkStyle, 10)) continue;
            if (MainMenu.Instance != null) MainMenu.Instance.CancelKeyRebind();
            switch (i)
            {
                case 0: SetPaused(false); break;
                case 1: pauseTab = PauseTab.Settings; break;
                case 2: pauseConfirm = PauseConfirm.Leave; break;
                case 3: pauseConfirm = PauseConfirm.Quit; break;
                case 4: if (PigTraining.Active != null) PigTraining.Active.SkipStep(); SetPaused(false); break;
            }
        }
        Rect area = new Rect(248f, 96f, width - 272f, height - 120f);
        MainMenu menu = MainMenu.Instance;
        if (menu != null)
        {
            menu.DrawSettingsPanel(area, RequestPauseQuit);
        }
        GUI.enabled = previousEnabled;
        if (pauseConfirm != PauseConfirm.None)
        {
            GUI.Box(area, GUIContent.none, MainMenu.cardStyle);
            bool host = IsNetworkMatch && PigMultiplayerController.Instance.IsHost;
            string warning = pauseConfirm == PauseConfirm.Leave
                ? (isTrainingMode ? "Leave training and return to the menu?" : "Leave this match and return to the lobby?")
                : "Quit Pig Royale to desktop?";
            if (host) warning += "\nYou are the host. Leaving ends the match for everyone and returns all players to the lobby.";
            MainMenu.DrawFittedLabel(new Rect(area.x + 30f, area.y + 28f, area.width - 60f, 38f), "ARE YOU SURE?", MainMenu.Instance.PanelTitleStyle, 14);
            MainMenu.DrawFittedLabel(new Rect(area.x + 30f, area.y + 84f, area.width - 60f, 160f), warning, MainMenu.Instance.PanelTextStyle, 12, true);
            if (MainMenu.DrawFittedButton(new Rect(area.x + 30f, area.y + 270f, 230f, 48f), "CANCEL [ESC]", MainMenu.btnFortniteDarkStyle, 10))
                pauseConfirm = PauseConfirm.None;
            if (MainMenu.DrawFittedButton(new Rect(area.x + 280f, area.y + 270f, 230f, 48f), "CONFIRM", MainMenu.btnFortniteRedStyle, 10))
                pendingPauseAction = pauseConfirm;
        }
        GUI.matrix = previousMatrix;
        if (Event.current.type == EventType.MouseDown || Event.current.type == EventType.MouseUp || Event.current.type == EventType.ScrollWheel)
            Event.current.Use();
    }

    private void DrawSpectatorOverlay()
    {
        bool isTeamMode = (currentPartyMode != BattlePartyMode.Solo);
        List<PigFighter> spectatable = GetSpectatableFighters();

        float barW = 520f;
        float barH = 72f;
        float barX = (PigUI.Width - barW) * 0.5f;
        float barY = PigUI.Height - barH - 14f;

        GUIStyle hudBox = MainMenu.cardStyle != null ? MainMenu.cardStyle : new GUIStyle(GUI.skin.box);
        GUI.Box(new Rect(barX, barY, barW, barH), GUIContent.none, hudBox);

        string targetName = currentSpectatedFighter != null ? ResolveFighterDisplayName(currentSpectatedFighter, spectateIndex) : "Teammate";
        int targetKills = currentSpectatedFighter != null ? currentSpectatedFighter.kills : 0;
        string headerLabel = isTeamMode
            ? $"👁 SPECTATING TEAMMATE: {targetName.ToUpper()}  •  KILLS: {targetKills}"
            : $"👁 SPECTATING: {targetName.ToUpper()}  •  KILLS: {targetKills}";

        MainMenu.DrawFittedLabel(new Rect(barX + 16f, barY + 6f, barW - 32f, 24f), headerLabel, cachedHpStyle, 9);

        GUIStyle darkBtn = MainMenu.btnFortniteDarkStyle != null ? MainMenu.btnFortniteDarkStyle : new GUIStyle(GUI.skin.button);
        GUIStyle yellowBtn = MainMenu.btnFortniteYellowStyle != null ? MainMenu.btnFortniteYellowStyle : new GUIStyle(GUI.skin.button);

        string prevLabel = PigKeyHints.SpectatePrev(isTeamMode);
        string nextLabel = PigKeyHints.SpectateNext(isTeamMode);

        if (spectatable.Count > 1)
        {
            if (MainMenu.DrawFittedButton(new Rect(barX + 16f, barY + 32f, 130f, 32f), prevLabel, darkBtn, 8))
            {
                CycleSpectatorTarget(-1);
            }
            if (MainMenu.DrawFittedButton(new Rect(barX + 152f, barY + 32f, 130f, 32f), nextLabel, darkBtn, 8))
            {
                CycleSpectatorTarget(1);
            }
            if (MainMenu.DrawFittedButton(new Rect(barX + 288f, barY + 32f, 104f, 32f), "RESULTS", darkBtn, 8))
            {
                StopSpectating();   // the results screen shows again while not spectating
            }
            if (MainMenu.DrawFittedButton(new Rect(barX + 398f, barY + 32f, 106f, 32f), "LOBBY", yellowBtn, 8))
            {
                ReturnToLobbyFromMatch();
            }
        }
        else
        {
            // Only 1 pig left to watch: Results + Return to Lobby
            if (MainMenu.DrawFittedButton(new Rect(barX + 60f, barY + 32f, (barW - 132f) * 0.5f, 32f), "RESULTS", darkBtn, 9))
            {
                StopSpectating();
            }
            if (MainMenu.DrawFittedButton(new Rect(barX + 72f + (barW - 132f) * 0.5f, barY + 32f, (barW - 132f) * 0.5f, 32f), "RETURN TO LOBBY", yellowBtn, 9))
            {
                ReturnToLobbyFromMatch();
            }
        }
    }

    private bool pendingRestart = false;

    private void RestartMatch()
    {
        string currentSkin = "";
        PigMultiplayerController net = PigMultiplayerController.Instance;
        if (net != null && net.InRoom)
        {
            // StartMatch tears down this match itself once it launches. If it can't launch (party not ready),
            // go back to the lobby instead of leaving the Host on an empty screen.
            if (net.IsHost && net.AreAllPartyMembersReady())
            {
                net.StartMatch();
            }
            else
            {
                ReturnToLobbyFromMatch();
            }
            return;
        }

        CleanupGameImmediate();
        if (MainMenu.Instance != null)
        {
            MainMenu.Instance.StartGameWithEquippedSkin();
        }
        else
        {
            BlitzIslandGenerator.EnsureIslandExists();
            StartGame(currentSkin);
        }
    }

    // ======================== CLEANUP ========================

    public void CleanupGameImmediate()
    {
        SetPaused(false);
        isSpectating = false;
        matchEnded = false;

        foreach (var f in allFighters)
        {
            if (f != null && f.gameObject != null) DestroyImmediate(f.gameObject);
        }
        allFighters.Clear();

        foreach (var obj in arenaObjects)
        {
            if (obj != null) DestroyImmediate(obj);
        }
        arenaObjects.Clear();

        if (BattleBusController.Instance != null)
        {
            DestroyImmediate(BattleBusController.Instance.gameObject);
        }

        RobloxCameraController cam = FindAnyObjectByType<RobloxCameraController>();
        if (cam != null)
        {
            cam.ClearTarget();
        }

        if (Instance == this)
        {
            Instance = null;
        }

        if (gameObject != null)
        {
            DestroyImmediate(gameObject);
        }
    }

    public void CleanupGame()
    {
        if (PigMultiplayerController.Instance != null)
        {
            PigMultiplayerController.Instance.isInMatch = false;
        }
        CleanupGameImmediate();
    }

    // ======================== CHARACTER MODEL LOADER & SHARED UTILS ========================

    private static Dictionary<string, GameObject> cachedModelTemplates = new Dictionary<string, GameObject>(StringComparer.OrdinalIgnoreCase);
    private static GameObject cachedTemplateHolder;
    private static Texture2D cachedShadedTexture;

    public static GameObject LoadGlbFromPath(string path)
    {
        return LoadCharacterModel(path);
    }

    public static GameObject LoadCharacterModel(string path)
    {
        if (string.IsNullOrEmpty(path)) return null;

        string normalizedPath = path.Replace('\\', '/');
        string fileName = Path.GetFileName(normalizedPath);
        string nameNoExt = Path.GetFileNameWithoutExtension(normalizedPath);
        string ext = Path.GetExtension(normalizedPath).ToLowerInvariant();

        // Redirect legacy 67Pig.glb references to the new 67pig.fbx model
        if (string.Equals(fileName, "67Pig.glb", StringComparison.OrdinalIgnoreCase) ||
            (string.Equals(nameNoExt, "67pig", StringComparison.OrdinalIgnoreCase) && ext == ".glb"))
        {
            fileName = "67pig.fbx";
            nameNoExt = "67pig";
            ext = ".fbx";
            path = Path.Combine(PigStreamingAssets.Root, "Models", "67pig.fbx");
        }

        // Resolve path across StreamingAssets and DataPath if remote/cross-platform path was passed
        if (!File.Exists(path))
        {
            List<string> allSkins = GetAllSkinGlbPaths();
            for (int i = 0; i < allSkins.Count; i++)
            {
                if (string.Equals(Path.GetFileName(allSkins[i]), fileName, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(Path.GetFileNameWithoutExtension(allSkins[i]), nameNoExt, StringComparison.OrdinalIgnoreCase))
                {
                    path = allSkins[i];
                    fileName = Path.GetFileName(path);
                    nameNoExt = Path.GetFileNameWithoutExtension(path);
                    ext = Path.GetExtension(path).ToLowerInvariant();
                    break;
                }
            }
        }

        // Check persistent template cache first (v4 key includes extension so 67pig.fbx never collides with legacy 67Pig.glb)
        string cacheKey = nameNoExt + "_" + ext + "_v4";
        if (cachedModelTemplates.TryGetValue(cacheKey, out GameObject template) && template != null)
        {
            GameObject clone = Instantiate(template);
            clone.name = nameNoExt;
            clone.SetActive(true);
            return clone;
        }

        GameObject loaded = null;
        if (ext == ".fbx")
        {
            loaded = LoadFbxModel(path, fileName, nameNoExt);
        }
        else
        {
            loaded = LoadGlbFromPathInternal(path);
        }

        if (loaded != null)
        {
            if (cachedTemplateHolder == null)
            {
                cachedTemplateHolder = new GameObject("PigModelTemplateCache");
                DontDestroyOnLoad(cachedTemplateHolder);
                cachedTemplateHolder.SetActive(false);
            }

            GameObject templateCopy = Instantiate(loaded, cachedTemplateHolder.transform);
            templateCopy.name = cacheKey + "_Template";
            templateCopy.SetActive(false);
            cachedModelTemplates[cacheKey] = templateCopy;
        }

        return loaded;
    }

    public static GameObject LoadFbxModel(string path, string fileName, string nameNoExt)
    {
        // 0. Check LiveAssets downloaded via PigLiveUpdater first
        string liveCandidate = Path.Combine(Application.persistentDataPath, "LiveAssets", "Models", fileName);
        if (File.Exists(liveCandidate))
        {
            try
            {
                GameObject parsed = LoadFbxFromDisk(liveCandidate);
                if (parsed != null) return parsed;
            }
            catch {}
        }

        // 1. Direct binary FBX reader FIRST (extracts embedded PNG texture + converts Z-up to Unity Y-up with smooth outward normals & fixed URP pig shader!)
        if (File.Exists(path))
        {
            try
            {
                GameObject parsed = LoadFbxFromDisk(path);
                if (parsed != null) return parsed;
            }
            catch (System.Exception ex)
            {
                Debug.LogWarning("[PigGame] LoadFbxFromDisk notice: " + ex.Message);
            }
        }

        // Also check StreamingAssets/Models/<fileName> if path pointed elsewhere
        string streamingCandidate = Path.Combine(PigStreamingAssets.Root, "Models", fileName);
        if (File.Exists(streamingCandidate))
        {
            try
            {
                GameObject parsed = LoadFbxFromDisk(streamingCandidate);
                if (parsed != null) return parsed;
            }
            catch {}
        }

#if UNITY_EDITOR
        try
        {
            string assetPath = path;
            if (path.StartsWith(Application.dataPath))
                assetPath = "Assets" + path.Substring(Application.dataPath.Length);
            else if (!assetPath.StartsWith("Assets/"))
                assetPath = "Assets/Models/" + fileName;

            GameObject prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(assetPath);
            if (prefab == null)
                prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Resources/Models/" + fileName);
            if (prefab != null)
            {
                GameObject inst = Instantiate(prefab);
                ApplyPigMaterialsToHierarchy(inst, path);
                return inst;
            }
        }
        catch (System.Exception ex)
        {
            Debug.LogWarning("[PigGame] AssetDatabase FBX notice: " + ex.Message);
        }
#endif

        // Try Resources.Load fallback
        try
        {
            GameObject res = Resources.Load<GameObject>("Models/" + nameNoExt);
            if (res == null) res = Resources.Load<GameObject>(nameNoExt);
            if (res != null)
            {
                GameObject inst = Instantiate(res);
                ApplyPigMaterialsToHierarchy(inst, path);
                return inst;
            }
        }
        catch (System.Exception ex)
        {
            Debug.LogWarning("[PigGame] Resources FBX notice: " + ex.Message);
        }

        return null;
    }

    private static void ApplyPigMaterialsToHierarchy(GameObject root, string modelPath)
    {
        if (root == null) return;
        Texture2D shadedTex = LoadShadedTextureNextToPath(modelPath);

        Renderer[] renderers = root.GetComponentsInChildren<Renderer>(true);
        foreach (Renderer r in renderers)
        {
            if (r == null) continue;
            r.enabled = true;
            r.gameObject.SetActive(true);
            Material m = r.sharedMaterial;
            Texture2D existingTex = null;
            if (m != null)
            {
                if (m.HasProperty("_BaseMap") && m.GetTexture("_BaseMap") is Texture2D bTex)
                    existingTex = bTex;
                else if (m.mainTexture is Texture2D mTex)
                    existingTex = mTex;
            }
            r.sharedMaterial = MakePigSkinMaterial(Color.white, existingTex != null ? existingTex : shadedTex);
        }
    }

    /// <summary>"&lt;model&gt;_override.png" next to the model (or in LiveAssets / StreamingAssets / Assets Models), else null.</summary>
    public static Texture2D LoadOverrideTextureForModel(string modelPath)
    {
        if (string.IsNullOrEmpty(modelPath)) return null;
        try
        {
            string file = Path.GetFileNameWithoutExtension(modelPath) + "_override.png";
            string dir = Path.GetDirectoryName(modelPath);
            string[] candidates =
            {
                !string.IsNullOrEmpty(dir) ? Path.Combine(dir, file) : "",
                Path.Combine(Application.persistentDataPath, "LiveAssets", "Models", file),
                Path.Combine(PigStreamingAssets.Root, "Models", file),
                Path.Combine(Application.dataPath, "Models", file)
            };
            for (int i = 0; i < candidates.Length; i++)
            {
                if (string.IsNullOrEmpty(candidates[i]) || !File.Exists(candidates[i])) continue;
                Texture2D tex = new Texture2D(2, 2);
                if (!ImageConversion.LoadImage(tex, File.ReadAllBytes(candidates[i]))) continue;
                tex.wrapMode = TextureWrapMode.Clamp;
                tex.filterMode = FilterMode.Bilinear;
                return tex;
            }
        }
        catch (System.Exception ex) { Debug.LogWarning("[PigGame] Override texture notice: " + ex.Message); }
        return null;
    }

    public static Texture2D LoadShadedTextureNextToPath(string modelPath)
    {
        // 0. Check for model-specific texture matching <nameNoExt>.png (e.g. 67pig.png for 67pig.fbx) or folder-specific Abilities/shaded.png
        try
        {
            if (!string.IsNullOrEmpty(modelPath))
            {
                string nameNoExt = Path.GetFileNameWithoutExtension(modelPath);
                string dir = Path.GetDirectoryName(modelPath);
                if (!string.IsNullOrEmpty(nameNoExt))
                {
                    string[] specificCandidates = new string[]
                    {
                        !string.IsNullOrEmpty(dir) ? Path.Combine(dir, nameNoExt + ".png") : "",
                        Path.Combine(Application.persistentDataPath, "LiveAssets", "Models", nameNoExt + ".png"),
                        Path.Combine(PigStreamingAssets.Root, "Models", nameNoExt + ".png"),
                        Path.Combine(Application.dataPath, "Models", nameNoExt + ".png")
                    };
                    for (int i = 0; i < specificCandidates.Length; i++)
                    {
                        if (!string.IsNullOrEmpty(specificCandidates[i]) && File.Exists(specificCandidates[i]))
                        {
                            byte[] bytes = File.ReadAllBytes(specificCandidates[i]);
                            Texture2D tex = new Texture2D(2, 2);
                            ImageConversion.LoadImage(tex, bytes);
                            return tex;
                        }
                    }
                }

                if (!string.IsNullOrEmpty(dir) && dir.Replace('\\', '/').ToLowerInvariant().Contains("/abilities"))
                {
                    string abilTexPath = Path.Combine(dir, "shaded.png");
                    if (File.Exists(abilTexPath))
                    {
                        byte[] bytes = File.ReadAllBytes(abilTexPath);
                        Texture2D tex = new Texture2D(2, 2);
                        ImageConversion.LoadImage(tex, bytes);
                        return tex;
                    }
                }
            }
        }
        catch {}

        if (cachedShadedTexture != null) return cachedShadedTexture;

        string liveShaded = Path.Combine(Application.persistentDataPath, "LiveAssets", "Models", "shaded.png");
        if (File.Exists(liveShaded))
        {
            try
            {
                byte[] bytes = File.ReadAllBytes(liveShaded);
                Texture2D tex = new Texture2D(2, 2);
                ImageConversion.LoadImage(tex, bytes);
                cachedShadedTexture = tex;
                return tex;
            }
            catch {}
        }

        Texture2D resTex = Resources.Load<Texture2D>("Models/shaded");
        if (resTex == null) resTex = Resources.Load<Texture2D>("shaded");
        if (resTex != null)
        {
            cachedShadedTexture = resTex;
            return resTex;
        }

        try
        {
            if (!string.IsNullOrEmpty(modelPath))
            {
                string dir = Path.GetDirectoryName(modelPath);
                string texPath = Path.Combine(dir, "shaded.png");
                if (File.Exists(texPath))
                {
                    byte[] bytes = File.ReadAllBytes(texPath);
                    Texture2D tex = new Texture2D(2, 2);
                    ImageConversion.LoadImage(tex, bytes);
                    cachedShadedTexture = tex;
                    return tex;
                }
            }
        }
        catch {}

        string streamingPath = Path.Combine(PigStreamingAssets.Root, "Models/shaded.png");
        if (File.Exists(streamingPath))
        {
            try
            {
                byte[] bytes = File.ReadAllBytes(streamingPath);
                Texture2D tex = new Texture2D(2, 2);
                ImageConversion.LoadImage(tex, bytes);
                cachedShadedTexture = tex;
                return tex;
            }
            catch {}
        }

        string fallbackPath = Path.Combine(Application.dataPath, "Models/shaded.png");
        if (File.Exists(fallbackPath))
        {
            try
            {
                byte[] bytes = File.ReadAllBytes(fallbackPath);
                Texture2D tex = new Texture2D(2, 2);
                ImageConversion.LoadImage(tex, bytes);
                cachedShadedTexture = tex;
                return tex;
            }
            catch {}
        }

        return null;
    }

    public static GameObject LoadFbxFromDisk(string path)
    {
        if (!File.Exists(path)) return null;
        byte[] bytes = File.ReadAllBytes(path);
        if (bytes.Length < 30) return null;

        string magic = Encoding.ASCII.GetString(bytes, 0, Math.Min(bytes.Length, 20));
        if (!magic.StartsWith("Kaydara FBX Binary")) return null;

        uint fbxVersion = BitConverter.ToUInt32(bytes, 23);
        bool is64BitFbx = (fbxVersion >= 7500);

        double[] rawCoords = null;
        int[] rawIndices = null;
        double[] rawUVs = null;
        int[] rawUVIndices = null;
        byte[] embeddedPngBytes = null;

        TraverseFbxNodes(bytes, 27, bytes.Length, is64BitFbx, (name, propsStart, propListLen) =>
        {
            if (name == "Vertices" && rawCoords == null)
                rawCoords = ReadFbxDoubleArray(bytes, propsStart);
            else if (name == "PolygonVertexIndex" && rawIndices == null)
                rawIndices = ReadFbxIntArray(bytes, propsStart);
            else if (name == "UV" && rawUVs == null)
                rawUVs = ReadFbxDoubleArray(bytes, propsStart);
            else if (name == "UVIndex" && rawUVIndices == null)
                rawUVIndices = ReadFbxIntArray(bytes, propsStart);
            else if (name == "Content" && embeddedPngBytes == null && propListLen > 512)
            {
                if (propsStart + 5 <= bytes.Length && (char)bytes[propsStart] == 'R')
                {
                    uint rawLen = BitConverter.ToUInt32(bytes, propsStart + 1);
                    if (rawLen > 128 && propsStart + 5 + rawLen <= bytes.Length)
                    {
                        embeddedPngBytes = new byte[rawLen];
                        Buffer.BlockCopy(bytes, propsStart + 5, embeddedPngBytes, 0, (int)rawLen);
                    }
                }
            }
        });

        if (rawCoords == null || rawIndices == null || rawCoords.Length < 9 || rawIndices.Length < 3)
            return null;

        int vertCount = rawCoords.Length / 3;
        Vector3[] baseVerts = new Vector3[vertCount];
        float minY = float.MaxValue, maxY = float.MinValue;
        float minZ = float.MaxValue, maxZ = float.MinValue;
        for (int i = 0; i < vertCount; i++)
        {
            float vx = (float)rawCoords[i * 3];
            float vy = (float)rawCoords[i * 3 + 1];
            float vz = (float)rawCoords[i * 3 + 2];
            if (vy < minY) minY = vy;
            if (vy > maxY) maxY = vy;
            if (vz < minZ) minZ = vz;
            if (vz > maxZ) maxZ = vz;
            baseVerts[i] = new Vector3(vx, vy, vz);
        }

        // Detect Z-up FBX (where Z is [0 .. 1.89] and Y is [-0.93 .. 0.94]) and convert to Unity Y-up (-x, z, -y)
        bool isZUp = (minZ >= -0.05f && minY < -0.2f);
        Vector3 meshCenter = Vector3.zero;
        for (int i = 0; i < vertCount; i++)
        {
            Vector3 v = baseVerts[i];
            if (isZUp)
                baseVerts[i] = new Vector3(-v.x, v.z, -v.y);
            else
                baseVerts[i] = new Vector3(-v.x, v.y, v.z);
            meshCenter += baseVerts[i];
        }
        if (vertCount > 0) meshCenter /= vertCount;

        Vector2[] baseUVs = null;
        if (rawUVs != null && rawUVs.Length >= 2)
        {
            int uvCount = rawUVs.Length / 2;
            baseUVs = new Vector2[uvCount];
            for (int i = 0; i < uvCount; i++)
            {
                baseUVs[i] = new Vector2((float)rawUVs[i * 2], (float)rawUVs[i * 2 + 1]);
            }
        }

        // Accumulate smooth welded normals per shared baseVerts index so FBX pigs have smooth organic shading instead of harsh facets
        Vector3[] smoothVertNormals = new Vector3[vertCount];

        List<Vector3> finalVerts = new List<Vector3>(rawIndices.Length);
        List<int> finalBaseVertMap = new List<int>(rawIndices.Length);
        List<Vector2> finalUVs = new List<Vector2>(rawIndices.Length);
        List<int> finalTris = new List<int>(rawIndices.Length);

        List<int> faceVertIndices = new List<int>(4);
        List<int> faceUvIndices = new List<int>(4);

        for (int idx = 0; idx < rawIndices.Length; idx++)
        {
            int rawIdx = rawIndices[idx];
            bool isEnd = rawIdx < 0;
            int actualVertIdx = isEnd ? (-rawIdx - 1) : rawIdx;
            faceVertIndices.Add(actualVertIdx);

            if (rawUVIndices != null && idx < rawUVIndices.Length)
            {
                faceUvIndices.Add(rawUVIndices[idx]);
            }

            if (isEnd)
            {
                for (int t = 1; t < faceVertIndices.Count - 1; t++)
                {
                    int i0 = 0;
                    int i1 = t;
                    int i2 = t + 1;

                    int startTri = finalVerts.Count;
                    int v0 = faceVertIndices[i0];
                    int v1 = faceVertIndices[i1];
                    int v2 = faceVertIndices[i2];

                    Vector3 p0 = v0 >= 0 && v0 < baseVerts.Length ? baseVerts[v0] : Vector3.zero;
                    Vector3 p1 = v1 >= 0 && v1 < baseVerts.Length ? baseVerts[v1] : Vector3.zero;
                    Vector3 p2 = v2 >= 0 && v2 < baseVerts.Length ? baseVerts[v2] : Vector3.zero;

                    finalVerts.Add(p0);
                    finalVerts.Add(p1);
                    finalVerts.Add(p2);

                    finalBaseVertMap.Add(v0);
                    finalBaseVertMap.Add(v1);
                    finalBaseVertMap.Add(v2);

                    if (baseUVs != null && faceUvIndices.Count == faceVertIndices.Count)
                    {
                        int u0 = faceUvIndices[i0];
                        int u1 = faceUvIndices[i1];
                        int u2 = faceUvIndices[i2];
                        finalUVs.Add(u0 >= 0 && u0 < baseUVs.Length ? baseUVs[u0] : Vector2.zero);
                        finalUVs.Add(u1 >= 0 && u1 < baseUVs.Length ? baseUVs[u1] : Vector2.zero);
                        finalUVs.Add(u2 >= 0 && u2 < baseUVs.Length ? baseUVs[u2] : Vector2.zero);
                    }
                    else
                    {
                        finalUVs.Add(Vector2.zero);
                        finalUVs.Add(Vector2.zero);
                        finalUVs.Add(Vector2.zero);
                    }

                    // CRITICAL SHADER FIX: Flip winding order (startTri, startTri + 2, startTri + 1) because (-x, z, -y) has det = -1!
                    // This fixes the inverted inside-out normals on Angel_pig.fbx, Chrismas_pig.fbx, and Cowboy_pig.fbx!
                    finalTris.Add(startTri);
                    finalTris.Add(startTri + 2);
                    finalTris.Add(startTri + 1);

                    Vector3 faceNorm = Vector3.Cross(p2 - p0, p1 - p0);
                    if (v0 >= 0 && v0 < vertCount) smoothVertNormals[v0] += faceNorm;
                    if (v1 >= 0 && v1 < vertCount) smoothVertNormals[v1] += faceNorm;
                    if (v2 >= 0 && v2 < vertCount) smoothVertNormals[v2] += faceNorm;
                }

                faceVertIndices.Clear();
                faceUvIndices.Clear();
            }
        }

        for (int i = 0; i < vertCount; i++)
        {
            Vector3 n = smoothVertNormals[i];
            Vector3 radial = (baseVerts[i] - meshCenter);
            if (n.sqrMagnitude > 1e-8f)
            {
                n.Normalize();
                // Blend 25% spherical outward normal with 75% smooth surface normal for clean, shadow-artifact-free character lighting
                if (radial.sqrMagnitude > 1e-6f)
                {
                    n = Vector3.Lerp(n, radial.normalized, 0.25f).normalized;
                }
            }
            else if (radial.sqrMagnitude > 1e-6f)
            {
                n = radial.normalized;
            }
            else
            {
                n = Vector3.up;
            }
            smoothVertNormals[i] = n;
        }

        List<Vector3> finalNormals = new List<Vector3>(finalVerts.Count);
        for (int i = 0; i < finalBaseVertMap.Count; i++)
        {
            int bv = finalBaseVertMap[i];
            finalNormals.Add(bv >= 0 && bv < vertCount ? smoothVertNormals[bv] : Vector3.up);
        }

        Mesh mesh = new Mesh();
        mesh.name = Path.GetFileNameWithoutExtension(path) + "_Mesh";
        mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
        mesh.SetVertices(finalVerts);
        mesh.SetUVs(0, finalUVs);
        mesh.SetTriangles(finalTris, 0);
        mesh.SetNormals(finalNormals);
        mesh.RecalculateBounds();

        // A retouched skin next to the model wins over the embedded texture (e.g. WarPig_override.png)
        Texture2D mainTex = LoadOverrideTextureForModel(path);
        if (mainTex == null && embeddedPngBytes != null && embeddedPngBytes.Length > 128)
        {
            mainTex = new Texture2D(2, 2);
            ImageConversion.LoadImage(mainTex, embeddedPngBytes);
            mainTex.wrapMode = TextureWrapMode.Clamp;
            mainTex.filterMode = FilterMode.Bilinear;
        }
        if (mainTex == null)
        {
            mainTex = LoadShadedTextureNextToPath(path);
        }

        Material mat = MakePigSkinMaterial(Color.white, mainTex);

        GameObject fbxObj = new GameObject(Path.GetFileNameWithoutExtension(path));
        MeshFilter mf = fbxObj.AddComponent<MeshFilter>();
        mf.sharedMesh = mesh;
        MeshRenderer mr = fbxObj.AddComponent<MeshRenderer>();
        mr.sharedMaterial = mat;

        return fbxObj;
    }

    private static double[] ReadFbxDoubleArray(byte[] bytes, int offset)
    {
        if (offset + 13 > bytes.Length) return null;
        char typeCode = (char)bytes[offset];
        if (typeCode != 'd') return null;

        uint arrLen = BitConverter.ToUInt32(bytes, offset + 1);
        uint encoding = BitConverter.ToUInt32(bytes, offset + 5);
        uint compLen = BitConverter.ToUInt32(bytes, offset + 9);

        byte[] decomp = null;
        if (encoding == 0)
        {
            decomp = new byte[arrLen * 8];
            Buffer.BlockCopy(bytes, offset + 13, decomp, 0, (int)(arrLen * 8));
        }
        else
        {
            int payloadStart = offset + 13 + 2;
            int payloadLen = (int)compLen - 6;
            if (payloadLen <= 0) return null;
            using (var ms = new System.IO.MemoryStream(bytes, payloadStart, payloadLen))
            using (var ds = new System.IO.Compression.DeflateStream(ms, System.IO.Compression.CompressionMode.Decompress))
            using (var outMs = new System.IO.MemoryStream())
            {
                ds.CopyTo(outMs);
                decomp = outMs.ToArray();
            }
        }

        if (decomp == null || decomp.Length < arrLen * 8) return null;
        double[] result = new double[arrLen];
        for (int i = 0; i < arrLen; i++)
        {
            result[i] = BitConverter.ToDouble(decomp, i * 8);
        }
        return result;
    }

    private static int[] ReadFbxIntArray(byte[] bytes, int offset)
    {
        if (offset + 13 > bytes.Length) return null;
        char typeCode = (char)bytes[offset];
        if (typeCode != 'i') return null;

        uint arrLen = BitConverter.ToUInt32(bytes, offset + 1);
        uint encoding = BitConverter.ToUInt32(bytes, offset + 5);
        uint compLen = BitConverter.ToUInt32(bytes, offset + 9);

        byte[] decomp = null;
        if (encoding == 0)
        {
            decomp = new byte[arrLen * 4];
            Buffer.BlockCopy(bytes, offset + 13, decomp, 0, (int)(arrLen * 4));
        }
        else
        {
            int payloadStart = offset + 13 + 2;
            int payloadLen = (int)compLen - 6;
            if (payloadLen <= 0) return null;
            using (var ms = new System.IO.MemoryStream(bytes, payloadStart, payloadLen))
            using (var ds = new System.IO.Compression.DeflateStream(ms, System.IO.Compression.CompressionMode.Decompress))
            using (var outMs = new System.IO.MemoryStream())
            {
                ds.CopyTo(outMs);
                decomp = outMs.ToArray();
            }
        }

        if (decomp == null || decomp.Length < arrLen * 4) return null;
        int[] result = new int[arrLen];
        for (int i = 0; i < arrLen; i++)
        {
            result[i] = BitConverter.ToInt32(decomp, i * 4);
        }
        return result;
    }

    private static void TraverseFbxNodes(byte[] data, int offset, int endLimit, bool is64BitFbx, System.Action<string, int, int> onNode)
    {
        int headerSize = is64BitFbx ? 25 : 13;
        while (offset + headerSize <= endLimit)
        {
            ulong endOffset;
            ulong propListLen;
            byte nameLen;

            if (is64BitFbx)
            {
                endOffset = BitConverter.ToUInt64(data, offset);
                propListLen = BitConverter.ToUInt64(data, offset + 16);
                nameLen = data[offset + 24];
            }
            else
            {
                endOffset = BitConverter.ToUInt32(data, offset);
                propListLen = BitConverter.ToUInt32(data, offset + 8);
                nameLen = data[offset + 12];
            }

            if (endOffset == 0)
            {
                offset += headerSize;
                continue;
            }
            if (endOffset > (ulong)endLimit || endOffset > (ulong)data.Length) break;

            string name = Encoding.ASCII.GetString(data, offset + headerSize, nameLen);
            int propsStart = offset + headerSize + nameLen;
            int childrenStart = propsStart + (int)propListLen;

            onNode(name, propsStart, (int)propListLen);

            if (childrenStart + headerSize <= (int)endOffset)
            {
                TraverseFbxNodes(data, childrenStart, (int)endOffset, is64BitFbx, onNode);
            }
            offset = (int)endOffset;
        }
    }

    public static GameObject LoadGlbFromPathInternal(string path)
    {
        if (string.IsNullOrEmpty(path) || !File.Exists(path)) return null;

        try
        {
            byte[] bytes = File.ReadAllBytes(path);
            uint magic = BitConverter.ToUInt32(bytes, 0);
            if (magic != 0x46546C67) return null;

            int pos = 12;
            string jsonText = null;
            byte[] binChunk = null;

            while (pos < bytes.Length)
            {
                int chunkLen = BitConverter.ToInt32(bytes, pos);
                uint chunkType = BitConverter.ToUInt32(bytes, pos + 4);
                pos += 8;

                if (chunkType == 0x4E4F534A)
                    jsonText = Encoding.UTF8.GetString(bytes, pos, chunkLen);
                else if (chunkType == 0x004E4942)
                {
                    binChunk = new byte[chunkLen];
                    Buffer.BlockCopy(bytes, pos, binChunk, 0, chunkLen);
                }
                pos += chunkLen;
            }

            GlbRoot root = JsonUtility.FromJson<GlbRoot>(jsonText);
            if (root == null || root.meshes == null || binChunk == null) return null;

            Texture2D mainTex = null;
            if (root.images != null && root.images.Length > 0 && root.images[0].bufferView >= 0)
            {
                GlbBufferView imgBv = root.bufferViews[root.images[0].bufferView];
                byte[] imgBytes = new byte[imgBv.byteLength];
                Buffer.BlockCopy(binChunk, imgBv.byteOffset, imgBytes, 0, imgBv.byteLength);
                mainTex = new Texture2D(2, 2);
                ImageConversion.LoadImage(mainTex, imgBytes);
                mainTex.wrapMode = TextureWrapMode.Clamp;
                mainTex.filterMode = FilterMode.Bilinear;
            }

            Material pigMat = MakePigSkinMaterial(mainTex != null ? Color.white : new Color(0.85f, 0.70f, 0.61f), mainTex);
            GameObject rootObj = new GameObject("ShadedPigMesh");

            foreach (GlbMesh gm in root.meshes)
            {
                foreach (GlbPrimitive prim in gm.primitives)
                {
                    if (prim.attributes.POSITION < 0) continue;

                    Mesh mesh = new Mesh();
                    mesh.indexFormat = IndexFormat.UInt32;

                    // Vertices
                    GlbAccessor posAcc = root.accessors[prim.attributes.POSITION];
                    GlbBufferView posBv = root.bufferViews[posAcc.bufferView];
                    int posStride = posBv.byteStride > 0 ? posBv.byteStride : 12;
                    int posStart = posBv.byteOffset + posAcc.byteOffset;
                    Vector3[] verts = new Vector3[posAcc.count];
                    Vector3 center = Vector3.zero;
                    for (int i = 0; i < posAcc.count; i++)
                    {
                        int off = posStart + i * posStride;
                        verts[i] = new Vector3(
                            -BitConverter.ToSingle(binChunk, off),
                            BitConverter.ToSingle(binChunk, off + 4),
                            BitConverter.ToSingle(binChunk, off + 8)
                        );
                        center += verts[i];
                    }
                    if (posAcc.count > 0) center /= posAcc.count;
                    mesh.vertices = verts;

                    // UVs
                    if (prim.attributes.TEXCOORD_0 >= 0)
                    {
                        GlbAccessor uvAcc = root.accessors[prim.attributes.TEXCOORD_0];
                        GlbBufferView uvBv = root.bufferViews[uvAcc.bufferView];
                        int uvStride = uvBv.byteStride > 0 ? uvBv.byteStride : 8;
                        int uvStart = uvBv.byteOffset + uvAcc.byteOffset;
                        Vector2[] uvs = new Vector2[uvAcc.count];
                        for (int i = 0; i < uvAcc.count; i++)
                        {
                            int off = uvStart + i * uvStride;
                            uvs[i] = new Vector2(
                                BitConverter.ToSingle(binChunk, off),
                                1f - BitConverter.ToSingle(binChunk, off + 4)
                            );
                        }
                        mesh.uv = uvs;
                    }

                    // Normals
                    if (prim.attributes.NORMAL >= 0)
                    {
                        GlbAccessor normAcc = root.accessors[prim.attributes.NORMAL];
                        GlbBufferView normBv = root.bufferViews[normAcc.bufferView];
                        int normStride = normBv.byteStride > 0 ? normBv.byteStride : 12;
                        int normStart = normBv.byteOffset + normAcc.byteOffset;
                        Vector3[] norms = new Vector3[normAcc.count];
                        for (int i = 0; i < normAcc.count; i++)
                        {
                            int off = normStart + i * normStride;
                            Vector3 n = new Vector3(
                                -BitConverter.ToSingle(binChunk, off),
                                BitConverter.ToSingle(binChunk, off + 4),
                                BitConverter.ToSingle(binChunk, off + 8)
                            );
                            Vector3 radial = (i < verts.Length) ? (verts[i] - center) : Vector3.up;
                            if (n.sqrMagnitude > 1e-6f)
                            {
                                n.Normalize();
                                if (radial.sqrMagnitude > 1e-6f)
                                    n = Vector3.Lerp(n, radial.normalized, 0.22f).normalized;
                            }
                            else
                            {
                                n = radial.sqrMagnitude > 1e-6f ? radial.normalized : Vector3.up;
                            }
                            norms[i] = n;
                        }
                        mesh.normals = norms;
                    }

                    // Triangles
                    if (prim.indices >= 0)
                    {
                        GlbAccessor idxAcc = root.accessors[prim.indices];
                        GlbBufferView idxBv = root.bufferViews[idxAcc.bufferView];
                        int idxStart = idxBv.byteOffset + idxAcc.byteOffset;
                        int[] tris = new int[idxAcc.count];

                        for (int i = 0; i < idxAcc.count; i++)
                        {
                            if (idxAcc.componentType == 5123)
                                tris[i] = BitConverter.ToUInt16(binChunk, idxStart + i * 2);
                            else if (idxAcc.componentType == 5125)
                                tris[i] = (int)BitConverter.ToUInt32(binChunk, idxStart + i * 4);
                            else if (idxAcc.componentType == 5121)
                                tris[i] = binChunk[idxStart + i];
                        }

                        for (int t = 0; t + 2 < tris.Length; t += 3)
                        {
                            int tmp = tris[t + 1];
                            tris[t + 1] = tris[t + 2];
                            tris[t + 2] = tmp;
                        }
                        mesh.triangles = tris;
                    }

                    if (prim.attributes.NORMAL < 0)
                        mesh.RecalculateNormals();
                    mesh.RecalculateBounds();

                    GameObject part = new GameObject("PigPart");
                    part.transform.SetParent(rootObj.transform, false);
                    part.AddComponent<MeshFilter>().mesh = mesh;
                    part.AddComponent<MeshRenderer>().material = pigMat;
                }
            }
            return rootObj;
        }
        catch (Exception e)
        {
            Debug.LogError("GLB Error: " + e.Message);
            return null;
        }
    }

    public static Bounds GetModelBounds(GameObject go)
    {
        Renderer[] renderers = go.GetComponentsInChildren<Renderer>();
        if (renderers.Length == 0) return new Bounds(go.transform.position, Vector3.one);
        Bounds b = renderers[0].bounds;
        foreach (Renderer r in renderers) b.Encapsulate(r.bounds);
        return b;
    }

    /// <summary>
    /// Dedicated URP Pig Skin Material using the core opaque Universal Render Pipeline/Lit variant
    /// (no extra keywords that could be stripped in Standalone builds).
    /// </summary>
    public static Material MakePigSkinMaterial(Color col, Texture2D tex = null)
    {
        Shader s = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Universal Render Pipeline/Simple Lit") ?? Shader.Find("Standard");
        Material m = new Material(s);
        Color opaqueCol = new Color(col.r, col.g, col.b, 1f);
        m.color = opaqueCol;
        if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", opaqueCol);
        if (m.HasProperty("_Color")) m.SetColor("_Color", opaqueCol);
        if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", 0.08f);
        if (m.HasProperty("_Glossiness")) m.SetFloat("_Glossiness", 0.08f);
        if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", 0.0f);
        if (m.HasProperty("_Cull")) m.SetFloat("_Cull", 2f);

        if (tex != null)
        {
            m.mainTexture = tex;
            if (m.HasProperty("_BaseMap")) m.SetTexture("_BaseMap", tex);
            if (m.HasProperty("_MainTex")) m.SetTexture("_MainTex", tex);
        }

        return m;
    }

    // Untextured materials are cached by their parameters. VFX (sparks, trails, dust, projectiles, apples) create these
    // constantly; without the cache every effect leaked fresh Material objects for the rest of the session.
    private static readonly Dictionary<string, Material> s_UntexturedMaterialCache = new Dictionary<string, Material>();

    public static Material MakeMaterial(Color col, Texture2D tex = null, float smoothness = 0.05f, float metallic = 0.0f, Color? emissionColor = null)
    {
        string cacheKey = null;
        if (tex == null)
        {
            Color e = emissionColor ?? Color.clear;
            cacheKey = string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "{0:F3}|{1:F3}|{2:F3}|{3:F3}|{4:F3}|{5:F3}|{6:F3}|{7:F3}|{8:F3}",
                col.r, col.g, col.b, smoothness, metallic, e.r, e.g, e.b, e.a);
            if (s_UntexturedMaterialCache.TryGetValue(cacheKey, out Material cached) && cached != null)
            {
                return cached;
            }
        }

        Material created = CreateMaterialInstance(col, tex, smoothness, metallic, emissionColor);
        if (cacheKey != null) s_UntexturedMaterialCache[cacheKey] = created;
        return created;
    }

    private static Material CreateMaterialInstance(Color col, Texture2D tex, float smoothness, float metallic, Color? emissionColor)
    {
        Shader s = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Universal Render Pipeline/Simple Lit") ?? Shader.Find("Standard");
        Material m = new Material(s);
        Color finalCol = new Color(col.r, col.g, col.b, 1f);
        if (emissionColor.HasValue && emissionColor.Value.a > 0.001f)
        {
            finalCol = Color.Lerp(finalCol, new Color(emissionColor.Value.r, emissionColor.Value.g, emissionColor.Value.b, 1f), 0.35f);
        }
        m.color = finalCol;
        if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", finalCol);
        if (m.HasProperty("_Color")) m.SetColor("_Color", finalCol);
        if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", smoothness);
        if (m.HasProperty("_Glossiness")) m.SetFloat("_Glossiness", smoothness);
        if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", metallic);
        if (m.HasProperty("_Cull")) m.SetFloat("_Cull", 0f);

        if (tex != null)
        {
            m.mainTexture = tex;
            if (m.HasProperty("_BaseMap")) m.SetTexture("_BaseMap", tex);
            if (m.HasProperty("_MainTex")) m.SetTexture("_MainTex", tex);
        }
        return m;
    }

    private Texture2D MakeSolidTex(int w, int h, Color col)
    {
        Color[] pix = new Color[w * h];
        for (int i = 0; i < pix.Length; ++i) pix[i] = col;
        Texture2D tex = new Texture2D(w, h);
        tex.SetPixels(pix);
        tex.Apply();
        return tex;
    }

    // ======================== FORTNITE MINI MAP & TACTICAL MAP ========================

    private static void DrawMapLine(Vector2 p1, Vector2 p2, Color col, float width)
    {
        if (mapLineTex == null)
        {
            mapLineTex = new Texture2D(1, 1);
            mapLineTex.SetPixel(0, 0, Color.white);
            mapLineTex.Apply();
        }

        Color prev = GUI.color;
        GUI.color = col;

        Vector2 d = p2 - p1;
        float angle = Mathf.Atan2(d.y, d.x) * Mathf.Rad2Deg;
        float length = d.magnitude;

        Matrix4x4 oldMat = GUI.matrix;
        GUIUtility.RotateAroundPivot(angle, p1);
        GUI.DrawTexture(new Rect(p1.x, p1.y - width * 0.5f, length, width), mapLineTex);
        GUI.matrix = oldMat;

        GUI.color = prev;
    }

    private static void DrawMapCircleClipped(Vector2 centerPx, Vector2 radiiPx, Rect clipRect, Color col, float thickness, int segments = 40)
    {
        if (radiiPx.x <= 1f || radiiPx.y <= 1f) return;
        Vector2 prevPt = Vector2.zero;
        for (int i = 0; i <= segments; i++)
        {
            float a = (float)i / segments * Mathf.PI * 2f;
            Vector2 pt = new Vector2(centerPx.x + Mathf.Cos(a) * radiiPx.x, centerPx.y + Mathf.Sin(a) * radiiPx.y);
            if (i > 0)
            {
                Vector2 mid = (prevPt + pt) * 0.5f;
                if (clipRect.Contains(mid) || clipRect.Contains(prevPt) || clipRect.Contains(pt))
                {
                    Vector2 c0 = new Vector2(Mathf.Clamp(prevPt.x, clipRect.xMin, clipRect.xMax), Mathf.Clamp(prevPt.y, clipRect.yMin, clipRect.yMax));
                    Vector2 c1 = new Vector2(Mathf.Clamp(pt.x, clipRect.xMin, clipRect.xMax), Mathf.Clamp(pt.y, clipRect.yMin, clipRect.yMax));
                    DrawMapLine(c0, c1, col, thickness);
                }
            }
            prevPt = pt;
        }
    }

    private static string FormatStormCountdown(float seconds)
    {
        int totalSec = Mathf.Max(0, Mathf.CeilToInt(seconds));
        int mins = totalSec / 60;
        int secs = totalSec % 60;
        return $"{mins}:{secs:D2}";
    }

    private const float MINIMAP_VIEW_HALF = 75f;       // world meters from the centre to the minimap edge (150 m view)
    private const float MINIMAP_VIEW_HALF_AIR = 150f;  // wider while on the bus or gliding
    private GUIStyle miniStatNumberStyle;
    private GUIStyle miniStatIconStyle;

    // ---- Drawn minimap stat icons (built once at 48x48, white with alpha, tinted when drawn) ----
    private static Texture2D s_IconSkull, s_IconTeamSkull, s_IconPlayers, s_IconStopwatch, s_IconBolt;

    private delegate float IconShape(float x, float y);   // 0..1 coverage at a point (y up)

    private static Texture2D BuildIconTexture(string name, IconShape shape)
    {
        const int size = 48;
        Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false) { name = name, wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
        Color[] px = new Color[size * size];
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                // 4x4 supersampling for smooth edges
                float cov = 0f;
                for (int sy = 0; sy < 4; sy++)
                    for (int sx = 0; sx < 4; sx++)
                        cov += shape(x + (sx + 0.5f) / 4f, y + (sy + 0.5f) / 4f);
                px[y * size + x] = new Color(1f, 1f, 1f, cov / 16f);
            }
        }
        tex.SetPixels(px);
        tex.Apply();
        return tex;
    }

    private static bool InCircle(float x, float y, float cx, float cy, float r) => (x - cx) * (x - cx) + (y - cy) * (y - cy) <= r * r;
    private static bool InRect(float x, float y, float x0, float y0, float x1, float y1) => x >= x0 && x <= x1 && y >= y0 && y <= y1;
    private static bool NearSegment(float x, float y, float ax, float ay, float bx, float by, float halfWidth)
    {
        Vector2 p = new Vector2(x, y), a = new Vector2(ax, ay), ab = new Vector2(bx - ax, by - ay);
        float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / Mathf.Max(0.0001f, ab.sqrMagnitude));
        return (p - (a + ab * t)).sqrMagnitude <= halfWidth * halfWidth;
    }
    private static bool InPolygon(float x, float y, Vector2[] poly)
    {
        bool inside = false;
        for (int i = 0, j = poly.Length - 1; i < poly.Length; j = i++)
        {
            if ((poly[i].y > y) != (poly[j].y > y) && x < poly[i].x + (y - poly[i].y) * (poly[j].x - poly[i].x) / (poly[j].y - poly[i].y)) inside = !inside;
        }
        return inside;
    }

    /// <summary>Skull centred at (cx, cy) on a 48-unit canvas, scaled by s.</summary>
    private static bool InSkull(float x, float y, float cx, float cy, float s)
    {
        float lx = (x - cx) / s, ly = (y - cy) / s;   // local, skull spans about -16..16
        bool head = InCircle(lx, ly, 0f, 4f, 14f) || InRect(lx, ly, -8.5f, -13f, 8.5f, -2f);
        if (!head) return false;
        if (InCircle(lx, ly, -5.5f, 3f, 4.3f) || InCircle(lx, ly, 5.5f, 3f, 4.3f)) return false;           // eyes
        if (InPolygon(lx, ly, new[] { new Vector2(0f, -1f), new Vector2(-2.2f, -5f), new Vector2(2.2f, -5f) })) return false; // nose
        if (ly < -8f && (Mathf.Abs(lx) < 0.8f || Mathf.Abs(lx - 4.2f) < 0.8f || Mathf.Abs(lx + 4.2f) < 0.8f)) return false; // teeth
        return true;
    }

    private static readonly Vector2[] BoltShape =
    {
        new Vector2(29f, 46f), new Vector2(13f, 22f), new Vector2(23f, 22f), new Vector2(17f, 2f),
        new Vector2(35f, 28f), new Vector2(25f, 28f), new Vector2(32f, 46f)
    };

    private static void EnsureMiniStatIcons()
    {
        if (s_IconSkull != null) return;
        s_IconSkull = BuildIconTexture("IconSkull", (x, y) => InSkull(x, y, 24f, 24f, 1.25f) ? 1f : 0f);
        s_IconTeamSkull = BuildIconTexture("IconTeamSkull", (x, y) =>
        {
            if (InSkull(x, y, 30f, 21f, 0.95f)) return 1f;
            // Back skull, with a gap around the front one so they read as two
            bool frontHalo = InCircle(x, y, 30f, 25f, 15.5f) || InRect(x, y, 20.5f, 7.5f, 39.5f, 21f);
            return (!frontHalo && InSkull(x, y, 17f, 28f, 0.85f)) ? 0.75f : 0f;
        });
        s_IconPlayers = BuildIconTexture("IconPlayers", (x, y) =>
        {
            bool head = InCircle(x, y, 24f, 32f, 8.5f);
            bool body = y <= 20f && y >= 4f && InCircle(x, y, 24f, 4f, 16f);
            bool neckGap = y > 20f && y < 22.5f;
            return (head || body) && !neckGap ? 1f : 0f;
        });
        s_IconStopwatch = BuildIconTexture("IconStopwatch", (x, y) =>
        {
            bool ring = InCircle(x, y, 24f, 21f, 16f) && !InCircle(x, y, 24f, 21f, 12.2f);
            bool button = InRect(x, y, 20.5f, 38f, 27.5f, 44f) || InRect(x, y, 22.5f, 35f, 25.5f, 39f);
            bool hands = NearSegment(x, y, 24f, 21f, 24f, 31f, 1.7f) || NearSegment(x, y, 24f, 21f, 31f, 16f, 1.7f);
            bool hub = InCircle(x, y, 24f, 21f, 2.6f);
            return ring || button || hands || hub ? 1f : 0f;
        });
        s_IconBolt = BuildIconTexture("IconBolt", (x, y) => InPolygon(x, y, BoltShape) ? 1f : 0f);
    }

    /// <summary>Fortnite-style stat rows beside the minimap: number on the left, icon badge on the right.</summary>
    private void DrawMiniMapStatsColumn(float mapX, float mapY, Font fnFont)
    {
        if (miniStatNumberStyle == null)
        {
            miniStatNumberStyle = new GUIStyle(GUI.skin.label) { fontSize = 20, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleRight };
            miniStatNumberStyle.normal.textColor = Color.white;
            miniStatIconStyle = new GUIStyle(GUI.skin.label) { fontSize = 16, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
            miniStatIconStyle.normal.textColor = Color.white;
        }
        if (fnFont != null) miniStatNumberStyle.font = fnFont;

        PigFighter me = playerFighter;
        int myKills = me != null ? me.kills : 0;
        bool teamMode = currentPartyMode != BattlePartyMode.Solo;
        int teamKills = 0;
        if (me != null)
        {
            for (int i = 0; i < allFighters.Count; i++)
            {
                PigFighter f = allFighters[i];
                if (f != null && f.teamId == me.teamId) teamKills += f.kills;
            }
        }
        int alive = GetAlivePigsCount();

        const float rowH = 32f;
        const float badge = 26f;
        const float colW = 96f;
        float x = mapX - colW - 8f;
        float y = mapY + 4f;
        Color prev = GUI.color;

        EnsureMiniStatIcons();

        void Row(string number, Texture2D icon, Color badgeCol)
        {
            GUI.color = new Color(0f, 0f, 0f, 0.55f);
            GUI.DrawTexture(new Rect(x, y, colW, rowH - 4f), Texture2D.whiteTexture);
            GUI.color = badgeCol;
            GUI.DrawTexture(new Rect(x + colW - badge - 3f, y + 1f, badge, badge), Texture2D.whiteTexture);
            GUI.color = prev;
            // Shadowed number
            miniStatNumberStyle.normal.textColor = new Color(0f, 0f, 0f, 0.85f);
            GUI.Label(new Rect(x + 1f, y + 1f, colW - badge - 10f, rowH - 4f), number, miniStatNumberStyle);
            miniStatNumberStyle.normal.textColor = Color.white;
            GUI.Label(new Rect(x, y, colW - badge - 10f, rowH - 4f), number, miniStatNumberStyle);
            if (icon != null)
            {
                Rect iconRect = new Rect(x + colW - badge - 3f + 3f, y + 4f, badge - 6f, badge - 6f);
                GUI.color = new Color(0f, 0f, 0f, 0.45f);
                GUI.DrawTexture(new Rect(iconRect.x + 1f, iconRect.y + 1f, iconRect.width, iconRect.height), icon);
                GUI.color = Color.white;
                GUI.DrawTexture(iconRect, icon);
                GUI.color = prev;
            }
            y += rowH;
        }

        Row(myKills.ToString(), s_IconSkull, new Color(0.86f, 0.18f, 0.22f, 0.95f));
        if (teamMode) Row(teamKills.ToString(), s_IconTeamSkull, new Color(0.55f, 0.25f, 0.85f, 0.95f));
        Row(alive.ToString(), s_IconPlayers, new Color(0.18f, 0.55f, 0.95f, 0.95f));

        // Zone: time until the storm moves, then time left while it shrinks
        string zoneTime = FormatStormCountdown(stormPhaseTimer);
        Row(zoneTime, isStormShrinking ? s_IconBolt : s_IconStopwatch, isStormShrinking ? new Color(0.62f, 0.2f, 0.9f, 0.95f) : new Color(0.25f, 0.28f, 0.34f, 0.95f));

        GUI.color = prev;
    }

    // ======================== FORTNITE TOP COMPASS ========================
    // Heading comes from the camera yaw; north is +Z, the same as the mini map (+Z is up there).
    private const float COMPASS_VISIBLE_DEGREES = 150f;   // degrees of heading shown across the strip
    private const float COMPASS_MAX_WIDTH = 660f;         // strip width at 1080p (scaled with resolution)
    private const float COMPASS_TOP_Y = 6f;
    private const float COMPASS_STRIP_HEIGHT = 30f;       // at 1080p
    private const float COMPASS_DEGREE_BOX_HEIGHT = 18f;  // degree readout under the centre marker, at 1080p
    private const float COMPASS_HUD_GAP = 6f;             // space between the compass and the status bar below it
    private const float COMPASS_MIN_SCALE = 0.8f;
    private const float COMPASS_MAX_SCALE = 2f;
    private const float COMPASS_MARKER_SIZE = 16f;        // storm / ping icons on the strip, at 1080p
    private const float COMPASS_SIDE_CLEARANCE_LEFT = 160f;   // menu button on the top left
    private const float COMPASS_SIDE_CLEARANCE_RIGHT = 324f;  // minimap (190 + 20) plus its stats column (104) and a gap

    /// <summary>How far the top-centre HUD (status bar, POI, banners, bus tracker, FOV readout) is pushed down to fit the compass.</summary>
    public float HudTopShift { get; private set; }

    private GUIStyle compassCardinalStyle, compassMinorStyle, compassDegreeStyle;
    private static Texture2D s_CompassFadeTex, s_CompassNotchTex, s_IconSafeZone;
    private static string[] s_DegreeStrings;
    private static readonly string[] CompassLetters = { "N", "NE", "E", "SE", "S", "SW", "W", "NW" };
    private static readonly Color CompassNorthColor = new Color(1f, 0.90f, 0.25f);
    private static readonly Color CompassSafeZoneColor = new Color(0.86f, 0.62f, 1f);

    private static float GetCompassScale()
    {
        return Mathf.Clamp(PigUI.Height / 1080f, COMPASS_MIN_SCALE, COMPASS_MAX_SCALE);
    }

    private static float GetCompassBottom(float scale)
    {
        return COMPASS_TOP_Y + (COMPASS_STRIP_HEIGHT + 2f + COMPASS_DEGREE_BOX_HEIGHT) * scale;
    }

    private static string DegreeString(int deg)
    {
        if (s_DegreeStrings == null)
        {
            s_DegreeStrings = new string[360];
            for (int i = 0; i < 360; i++) s_DegreeStrings[i] = i.ToString();
        }
        return s_DegreeStrings[((deg % 360) + 360) % 360];
    }

    private static void EnsureCompassAssets()
    {
        if (s_CompassFadeTex != null) return;
        // Horizontal alpha fade so the strip melts into the screen at both ends
        const int fadeW = 128;
        s_CompassFadeTex = new Texture2D(fadeW, 1, TextureFormat.RGBA32, false) { name = "CompassFade", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
        Color[] fade = new Color[fadeW];
        for (int i = 0; i < fadeW; i++)
        {
            float t = i / (fadeW - 1f);
            fade[i] = new Color(1f, 1f, 1f, Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(Mathf.Min(t, 1f - t) / 0.18f)));
        }
        s_CompassFadeTex.SetPixels(fade);
        s_CompassFadeTex.Apply();
        s_CompassNotchTex = BuildIconTexture("CompassNotch", (x, y) =>
            InPolygon(x, y, new[] { new Vector2(6f, 46f), new Vector2(42f, 46f), new Vector2(24f, 10f) }) ? 1f : 0f);
        s_IconSafeZone = BuildIconTexture("IconSafeZone", (x, y) =>
            (InCircle(x, y, 24f, 24f, 21f) && !InCircle(x, y, 24f, 24f, 15f)) || InCircle(x, y, 24f, 24f, 7f) ? 1f : 0f);
    }

    private void EnsureCompassStyles(Font fnFont)
    {
        if (compassCardinalStyle != null) return;
        compassCardinalStyle = new GUIStyle(GUI.skin.label) { font = fnFont, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter, padding = new RectOffset(0, 0, 0, 0), clipping = TextClipping.Overflow };
        compassMinorStyle = new GUIStyle(compassCardinalStyle);
        compassDegreeStyle = new GUIStyle(compassCardinalStyle);
    }

    /// <summary>Hidden in menus (pause, match end / eliminated screen, the big map, the updater) and outside a match.</summary>
    private bool ShouldShowCompass()
    {
        if (MainMenu.Instance != null && MainMenu.Instance.currentState != MainMenu.MenuState.InGame) return false;
        if (PigLiveUpdater.Instance != null && PigLiveUpdater.Instance.showUpdaterModal) return false;
        if (isPaused || matchEnded || showTacticalBigMap) return false;
        if (!isSpectating && (playerFighter == null || playerFighter.isEliminated)) return false;
        return GetCompassCamera() != null;
    }

    private static Transform GetCompassCamera()
    {
        if (RobloxCameraController.Local != null) return RobloxCameraController.Local.transform;
        Camera cam = Camera.main;
        return cam != null ? cam.transform : null;
    }

    /// <summary>World position the compass measures bearings from: the watched pig, or the bus while riding it.</summary>
    private Vector3 GetCompassOrigin(PigFighter focusFighter, Transform cam)
    {
        if (focusFighter != null && focusFighter.isBattleBusPassenger && BattleBusController.Instance != null)
            return BattleBusController.Instance.transform.position;
        return focusFighter != null ? focusFighter.transform.position : cam.position;
    }

    /// <summary>Compass bearing (0 = north/+Z, 90 = east/+X) from one world point to another.</summary>
    public static float GetCompassBearing(Vector3 from, Vector3 to)
    {
        float b = Mathf.Atan2(to.x - from.x, to.z - from.z) * Mathf.Rad2Deg;
        return b < 0f ? b + 360f : b;
    }

    private void DrawTopCompass(PigFighter focusFighter, Font fnFont)
    {
        Transform cam = GetCompassCamera();
        if (cam == null) return;
        EnsureCompassAssets();
        EnsureCompassStyles(fnFont);

        float s = GetCompassScale();
        float cx = PigUI.Width * 0.5f;
        float maxHalf = Mathf.Min(cx - COMPASS_SIDE_CLEARANCE_LEFT, PigUI.Width - COMPASS_SIDE_CLEARANCE_RIGHT - cx);
        float halfW = Mathf.Max(120f, Mathf.Min(COMPASS_MAX_WIDTH * 0.5f * s, maxHalf));
        float stripH = COMPASS_STRIP_HEIGHT * s;
        Rect strip = new Rect(cx - halfW, COMPASS_TOP_Y, halfW * 2f, stripH);

        float heading = RobloxCameraController.Local != null ? RobloxCameraController.Local.CurrentYaw : cam.eulerAngles.y;
        heading = Mathf.Repeat(heading, 360f);
        float halfRange = COMPASS_VISIBLE_DEGREES * 0.5f;
        float pxPerDeg = halfW / halfRange;

        Color prevColor = GUI.color;

        // Background strip + thin baseline, both faded at the ends
        GUI.color = new Color(0f, 0f, 0f, 0.45f);
        GUI.DrawTexture(strip, s_CompassFadeTex);
        GUI.color = new Color(1f, 1f, 1f, 0.45f);
        GUI.DrawTexture(new Rect(strip.x, strip.yMax - 1f, strip.width, Mathf.Max(1f, s)), s_CompassFadeTex);

        compassCardinalStyle.fontSize = Mathf.RoundToInt(17f * s);
        compassMinorStyle.fontSize = Mathf.RoundToInt(12f * s);
        compassDegreeStyle.fontSize = Mathf.RoundToInt(13f * s);

        // Ticks every 5°, small numbers every 15°, letters every 45°. Everything is clipped to the strip.
        GUI.BeginGroup(strip);
        float localCx = halfW;
        int firstDeg = Mathf.CeilToInt((heading - halfRange) / 5f) * 5;
        int lastDeg = Mathf.FloorToInt((heading + halfRange) / 5f) * 5;
        for (int d = firstDeg; d <= lastDeg; d += 5)
        {
            float offset = d - heading;
            float x = localCx + offset * pxPerDeg;
            float edgeFade = 1f - Mathf.Clamp01((Mathf.Abs(offset) / halfRange - 0.7f) / 0.3f);
            if (edgeFade <= 0.01f) continue;
            int norm = ((d % 360) + 360) % 360;
            bool isLetter = norm % 45 == 0;
            bool isMajor = norm % 15 == 0;

            float tickH = (isLetter ? 9f : isMajor ? 7f : 4f) * s;
            GUI.color = new Color(1f, 1f, 1f, (isMajor ? 0.85f : 0.5f) * edgeFade);
            GUI.DrawTexture(new Rect(x - 0.5f * s, stripH - tickH - 1f, Mathf.Max(1f, s), tickH), Texture2D.whiteTexture);

            if (!isMajor) continue;
            Rect labelRect = new Rect(x - 20f * s, 1f, 40f * s, stripH - 9f * s);
            string label = isLetter ? CompassLetters[norm / 45] : DegreeString(norm);
            GUIStyle st = (isLetter && norm % 90 == 0) ? compassCardinalStyle : compassMinorStyle;
            Color textCol = norm == 0 ? CompassNorthColor : (isLetter ? Color.white : new Color(0.85f, 0.88f, 0.92f));
            textCol.a *= edgeFade * (isLetter ? 1f : 0.8f);
            DrawCompassText(labelRect, label, st, textCol, s);
        }

        // Safe-zone marker toward the next circle when you're outside it (same rule as the minimap guide line)
        Vector3 origin = GetCompassOrigin(focusFighter, cam);
        if (focusFighter != null && !focusFighter.isEliminated && nextStormRadius > 0.5f)
        {
            Vector2 o2 = new Vector2(origin.x, origin.z);
            if (Vector2.Distance(o2, nextStormCenter) > nextStormRadius)
            {
                float bearing = GetCompassBearing(origin, new Vector3(nextStormCenter.x, origin.y, nextStormCenter.y));
                DrawCompassMarker(localCx, stripH, heading, halfRange, pxPerDeg, bearing, s_IconSafeZone, CompassSafeZoneColor, s);
            }
        }

        // Team pings
        if (pingSystem != null && pingSystem.ActivePings.Count > 0 && PigPingSystem.PinIcon != null)
        {
            List<PigPingSystem.Ping> pings = pingSystem.ActivePings;
            for (int i = 0; i < pings.Count; i++)
            {
                float bearing = GetCompassBearing(origin, pings[i].position);
                DrawCompassMarker(localCx, stripH, heading, halfRange, pxPerDeg, bearing, PigPingSystem.PinIcon, PigPingSystem.GetPingColor(pings[i].type), s);
            }
        }
        GUI.EndGroup();

        // Centre notch and degree readout
        float notch = 10f * s;
        GUI.color = Color.white;
        GUI.DrawTexture(new Rect(cx - notch * 0.5f, COMPASS_TOP_Y - 2f, notch, notch), s_CompassNotchTex);
        GUI.color = new Color(1f, 1f, 1f, 0.9f);
        GUI.DrawTexture(new Rect(cx - 0.5f * s - 0.5f, COMPASS_TOP_Y + notch - 3f, Mathf.Max(2f, 2f * s), stripH - notch + 3f), Texture2D.whiteTexture);
        float boxW = 44f * s;
        float boxH = COMPASS_DEGREE_BOX_HEIGHT * s;
        Rect degRect = new Rect(cx - boxW * 0.5f, strip.yMax + 2f, boxW, boxH);
        GUI.color = new Color(0f, 0f, 0f, 0.55f);
        GUI.DrawTexture(degRect, Texture2D.whiteTexture);
        DrawCompassText(degRect, DegreeString(Mathf.RoundToInt(heading)), compassDegreeStyle, Color.white, s);

        GUI.color = prevColor;
    }

    /// <summary>Draws an icon on the compass strip at a bearing. Bearings outside the visible range stick to the strip edge, dimmed.
    /// Must be called inside the strip's GUI group (local coordinates).</summary>
    private static void DrawCompassMarker(float localCx, float stripH, float heading, float halfRange, float pxPerDeg,
        float bearing, Texture2D icon, Color col, float s)
    {
        if (icon == null) return;
        float offset = Mathf.DeltaAngle(heading, bearing);
        float size = COMPASS_MARKER_SIZE * s;
        float limit = halfRange - (size * 0.5f + 2f) / pxPerDeg;
        bool clamped = Mathf.Abs(offset) > limit;
        if (clamped) offset = Mathf.Sign(offset) * limit;
        float x = localCx + offset * pxPerDeg;
        Rect r = new Rect(x - size * 0.5f, (stripH - size) * 0.5f, size, size);
        float a = clamped ? 0.6f : 1f;
        GUI.color = new Color(0f, 0f, 0f, 0.6f * a);
        GUI.DrawTexture(new Rect(r.x + 1f, r.y + 1f, r.width, r.height), icon);
        GUI.color = new Color(col.r, col.g, col.b, col.a * a);
        GUI.DrawTexture(r, icon);
    }

    private static void DrawCompassText(Rect r, string text, GUIStyle style, Color col, float s)
    {
        float sh = Mathf.Max(1f, s);
        GUI.color = Color.white;
        style.normal.textColor = new Color(0f, 0f, 0f, 0.8f * col.a);
        GUI.Label(new Rect(r.x + sh, r.y + sh, r.width, r.height), text, style);
        style.normal.textColor = col;
        GUI.Label(r, text, style);
    }

    private void DrawFortniteMiniMap()
    {
        BlitzIslandGenerator blitz = BlitzIslandGenerator.Instance;
        if (blitz == null || blitz.miniMapTexture == null) return;

        Font fnFont = MainMenu.GetFortniteFont();

        float mapSize = PigTouchControls.TouchMode ? 140f : 190f;   // smaller on phones, clear of the touch buttons
        float mapX = PigUI.Width - mapSize - 20f;
        float mapY = 20f;

        // 1. Radar Outer Box & Minimap Texture (Clicking the minimap directly toggles the Fullscreen Fortnite Map!)
        Rect mapRect = new Rect(mapX, mapY, mapSize, mapSize);
        Rect innerMapRect = new Rect(mapX + 5f, mapY + 5f, mapSize - 10f, mapSize - 10f);
        GUIStyle cardStyle = MainMenu.cardStyle ?? GUI.skin.box;
        GUI.Box(mapRect, GUIContent.none, cardStyle);

        float halfW = BlitzIslandGenerator.WORLD_HALF_W * blitz.mapScale;
        float halfL = BlitzIslandGenerator.WORLD_HALF_L * blitz.mapScale;

        // Zoomed view that follows whoever you're playing or watching (wider on the bus / glider); [TAB / M] shows the whole island
        PigFighter viewFighter = (isSpectating && currentSpectatedFighter != null) ? currentSpectatedFighter : playerFighter;
        BattleBusController viewBus = BattleBusController.Instance;
        bool onBus = viewFighter == null || viewFighter.isBattleBusPassenger;
        Vector3 viewCenter = (onBus && viewBus != null) ? viewBus.transform.position : (viewFighter != null ? viewFighter.transform.position : Vector3.zero);
        float viewHalf = (onBus || (viewFighter != null && viewFighter.isSkydiving)) ? MINIMAP_VIEW_HALF_AIR : MINIMAP_VIEW_HALF;
        viewHalf = Mathf.Min(viewHalf, Mathf.Min(halfW, halfL));
        float viewCX = Mathf.Clamp(viewCenter.x, -halfW + viewHalf, halfW - viewHalf);
        float viewCZ = Mathf.Clamp(viewCenter.z, -halfL + viewHalf, halfL - viewHalf);
        float viewMinX = viewCX - viewHalf;
        float viewMinZ = viewCZ - viewHalf;
        float viewSize = viewHalf * 2f;

        Rect uv = new Rect((viewMinX + halfW) / (halfW * 2f), (viewMinZ + halfL) / (halfL * 2f), viewSize / (halfW * 2f), viewSize / (halfL * 2f));
        GUI.DrawTextureWithTexCoords(innerMapRect, blitz.miniMapTexture, uv);

        if (Event.current != null && Event.current.type == EventType.MouseDown && mapRect.Contains(Event.current.mousePosition) && !isPaused)
        {
            showTacticalBigMap = !showTacticalBigMap;
            Event.current.Use();
        }

        // 2. Compass Markers (N, E, S, W)
        GUIStyle compassStyle = new GUIStyle(GUI.skin.label);
        if (fnFont != null) compassStyle.font = fnFont;
        compassStyle.fontSize = 11;
        compassStyle.fontStyle = FontStyle.Bold;
        compassStyle.alignment = TextAnchor.MiddleCenter;
        compassStyle.normal.textColor = new Color(1f, 0.90f, 0.25f);

        GUI.Label(new Rect(mapX + mapSize * 0.5f - 10f, mapY - 2f, 20f, 16f), "N", compassStyle);
        GUI.Label(new Rect(mapX + mapSize - 14f, mapY + mapSize * 0.5f - 8f, 14f, 16f), "E", compassStyle);
        GUI.Label(new Rect(mapX + mapSize * 0.5f - 10f, mapY + mapSize - 15f, 20f, 16f), "S", compassStyle);
        GUI.Label(new Rect(mapX - 1f, mapY + mapSize * 0.5f - 8f, 14f, 16f), "W", compassStyle);

        Vector2 WorldToMiniMapUnclamped(Vector3 wPos)
        {
            float normX = (wPos.x - viewMinX) / viewSize;
            float normZ = 1f - (wPos.z - viewMinZ) / viewSize;
            return new Vector2(innerMapRect.x + normX * innerMapRect.width, innerMapRect.y + normZ * innerMapRect.height);
        }

        // Off-view things (teammates, the guide line) stick to the map edge
        Vector2 WorldToMiniMap(Vector3 wPos)
        {
            float normX = Mathf.Clamp01((wPos.x - viewMinX) / viewSize);
            float normZ = Mathf.Clamp01(1f - (wPos.z - viewMinZ) / viewSize);
            return new Vector2(innerMapRect.x + normX * innerMapRect.width, innerMapRect.y + normZ * innerMapRect.height);
        }

        Vector2 WorldRadiusToMiniMapPx(float worldRadius)
        {
            return new Vector2((worldRadius / viewSize) * innerMapRect.width, (worldRadius / viewSize) * innerMapRect.height);
        }

        // 2b. POI Callout Labels on Mini-Map
        GUIStyle miniPoiStyle = new GUIStyle(GUI.skin.label)
        {
            font = fnFont,
            fontSize = 8,
            fontStyle = FontStyle.Bold,
            alignment = TextAnchor.MiddleCenter
        };
        void DrawMiniPoiLabel(Vector2 unscaledPos, string poiTitle)
        {
            Vector2 mp = WorldToMiniMapUnclamped(new Vector3(unscaledPos.x * blitz.mapScale, 0f, unscaledPos.y * blitz.mapScale));
            if (!innerMapRect.Contains(mp)) return; // only POIs inside the zoomed view
            Rect r = new Rect(mp.x - 42f, mp.y - 6f, 84f, 12f);
            miniPoiStyle.normal.textColor = new Color(0f, 0f, 0f, 0.92f);
            GUI.Label(new Rect(r.x + 1f, r.y + 1f, r.width, r.height), poiTitle, miniPoiStyle);
            miniPoiStyle.normal.textColor = Color.white;
            GUI.Label(r, poiTitle, miniPoiStyle);
        }
        BlitzIslandGenerator.PoiInfo[] miniPois = blitz.Pois;
        for (int pi = 0; pi < miniPois.Length; pi++)
        {
            DrawMiniPoiLabel(miniPois[pi].center, miniPois[pi].mapLabel);
        }

        // 2c. Fortnite Storm Circles on Minimap (White Next Safe Zone + Purple Current Storm Ring)
        if (nextStormRadius > 0.5f)
        {
            Vector2 nextCenterPx = WorldToMiniMapUnclamped(new Vector3(nextStormCenter.x, 0f, nextStormCenter.y));
            Vector2 nextRadiiPx = WorldRadiusToMiniMapPx(nextStormRadius);
            DrawMapCircleClipped(nextCenterPx, nextRadiiPx, innerMapRect, new Color(1f, 1f, 1f, 0.88f), 1.8f, 36);
        }
        if (currentStormRadius > 0.5f && !isTrainingMode)
        {
            Vector2 curCenterPx = WorldToMiniMapUnclamped(new Vector3(currentStormCenter.x, 0f, currentStormCenter.y));
            Vector2 curRadiiPx = WorldRadiusToMiniMapPx(currentStormRadius);
            DrawMapCircleClipped(curCenterPx, curRadiiPx, innerMapRect, new Color(0.78f, 0.22f, 1.0f, 0.96f), 2.4f, 40);
        }

        PigFighter focusFighter = (isSpectating && currentSpectatedFighter != null) ? currentSpectatedFighter : playerFighter;

        // Safe-Zone Guide Line from Focus Fighter to Next Safe Zone when outside safe zone (like Fortnite!)
        if (focusFighter != null && !focusFighter.isEliminated && nextStormRadius > 0.5f)
        {
            Vector2 fWorld2D = new Vector2(focusFighter.transform.position.x, focusFighter.transform.position.z);
            float distToNext = Vector2.Distance(fWorld2D, nextStormCenter);
            if (distToNext > nextStormRadius)
            {
                Vector2 dirToCenter = (nextStormCenter - fWorld2D).normalized;
                Vector2 edgeWorld = nextStormCenter - dirToCenter * nextStormRadius;
                Vector2 pStart = WorldToMiniMap(focusFighter.transform.position);
                Vector2 pEdge = WorldToMiniMap(new Vector3(edgeWorld.x, 0f, edgeWorld.y));
                DrawMapLine(pStart, pEdge, new Color(1f, 1f, 1f, 0.82f), 1.5f);
            }
        }

        // 3. Battle Bus Route Line & Bus Icon
        BattleBusController bus = BattleBusController.Instance;
        if (bus != null && !bus.isDeparting)
        {
            Vector2 busStartMap = WorldToMiniMap(bus.startPos);
            Vector2 busEndMap = WorldToMiniMap(bus.endPos);
            Vector2 busCurrMap = WorldToMiniMap(bus.transform.position);

            DrawMapLine(busStartMap, busEndMap, new Color(0.2f, 0.85f, 1f, 0.75f), 2f);

            GUIStyle busIco = new GUIStyle(GUI.skin.label) { font = fnFont, fontSize = 11, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
            GUI.Label(new Rect(busCurrMap.x - 12f, busCurrMap.y - 8f, 24f, 16f), "BUS", busIco);
        }

        // 4b. Team pings (stick to the map edge when outside the zoomed view)
        if (pingSystem != null)
        {
            List<PigPingSystem.Ping> pings = pingSystem.ActivePings;
            for (int i = 0; i < pings.Count; i++)
            {
                Vector2 pp = WorldToMiniMap(pings[i].position);
                PigPingSystem.DrawPin(pp.x, pp.y + 2f, 14f, PigPingSystem.GetPingColor(pings[i].type));
            }
        }

        // 5. Teammates on Minimap. Enemies are never shown, EXCEPT nearby ones while Agent 67's Recon Pulse is active.
        bool reconActive = IsLocalReconActive();
        for (int i = 0; i < allFighters.Count; i++)
        {
            PigFighter f = allFighters[i];
            if (f == null || f.isEliminated || f == focusFighter || f.isBattleBusPassenger) continue;
            bool isTeammate = (playerFighter != null && f.teamId == playerFighter.teamId);
            if (!isTeammate && !(reconActive && IsRevealedByRecon(f))) continue;

            Vector2 fPos = WorldToMiniMap(f.transform.position);
            GUIStyle dot = new GUIStyle(GUI.skin.label) { fontSize = 12, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
            dot.normal.textColor = isTeammate ? new Color(0.25f, 0.95f, 1.0f) : new Color(1f, 0.25f, 0.25f);
            GUI.Label(new Rect(fPos.x - 7f, fPos.y - 7f, 14f, 14f), "◆", dot);
        }

        // 6. Watched Fighter (Player or Spectated Teammate) Navigation Arrow
        if (focusFighter != null && !focusFighter.isEliminated)
        {
            Vector2 pPos = WorldToMiniMap(focusFighter.transform.position);
            float pYaw = focusFighter.transform.eulerAngles.y;

            Matrix4x4 oldMat = GUI.matrix;
            GUIUtility.RotateAroundPivot(pYaw, pPos);
            GUIStyle arrowStyle = new GUIStyle(GUI.skin.label) { fontSize = 18, alignment = TextAnchor.MiddleCenter, fontStyle = FontStyle.Bold };
            arrowStyle.normal.textColor = new Color(1f, 0.96f, 0.15f);
            GUI.Label(new Rect(pPos.x - 9f, pPos.y - 9f, 18f, 18f), "^", arrowStyle);
            GUI.matrix = oldMat;
        }

        // 6b. Match stats column to the left of the minimap (kills, team kills, players left, zone timer)
        DrawMiniMapStatsColumn(mapX, mapY, fnFont);

        // 7. Fortnite Storm Timer & Damage Tick Pill Directly Under Minimap
        float stormBarY = mapY + mapSize + 4f;
        Rect stormBarRect = new Rect(mapX, stormBarY, mapSize, 24f);
        Color prevCol = GUI.color;
        GUI.color = isStormShrinking ? new Color(0.36f, 0.08f, 0.56f, 0.92f) : new Color(0.06f, 0.10f, 0.18f, 0.90f);
        GUI.DrawTexture(stormBarRect, Texture2D.whiteTexture);
        GUI.color = isStormShrinking ? new Color(0.82f, 0.28f, 1.0f, 0.95f) : new Color(0.25f, 0.88f, 1.0f, 0.85f);
        GUI.DrawTexture(new Rect(mapX, stormBarY, 4f, 24f), Texture2D.whiteTexture);
        GUI.color = prevCol;

        GUIStyle stormTxtStyle = new GUIStyle(GUI.skin.label)
        {
            font = fnFont,
            fontSize = 11,
            fontStyle = FontStyle.Bold,
            alignment = TextAnchor.MiddleCenter,
            normal = { textColor = isStormShrinking ? new Color(0.96f, 0.72f, 1.0f) : Color.white }
        };
        string timerStr = FormatStormCountdown(stormPhaseTimer);
        string stateWord = isStormShrinking ? "SHRINKING" : $"STORM {currentStormPhase}/{MAX_STORM_PHASES}";
        MainMenu.DrawFittedLabel(
            new Rect(mapX + 6f, stormBarY + 1f, mapSize - 10f, 22f),
            isTrainingMode ? "TRAINING • NO STORM" : $"⚡ {stateWord} • {timerStr} • {currentStormDamagePerSecond:F0} DPS",
            stormTxtStyle,
            8);

        // 8. Reworked Fortnite Interactive Map Button ([TAB / M] MAP)
        float mapBtnY = stormBarY + 28f;
        GUIStyle mapBtnStyle = showTacticalBigMap
            ? (MainMenu.btnFortniteYellowStyle ?? GUI.skin.button)
            : (MainMenu.btnFortniteDarkStyle ?? GUI.skin.button);
        string mapBtnLabel = PigKeyHints.MapButton(showTacticalBigMap);
        if (MainMenu.DrawFittedButton(new Rect(mapX, mapBtnY, mapSize, 28f), mapBtnLabel, mapBtnStyle, 8))
        {
            showTacticalBigMap = !showTacticalBigMap;
        }
    }

    private void DrawTacticalBigMap()
    {
        BlitzIslandGenerator blitz = BlitzIslandGenerator.Instance;
        if (blitz == null || blitz.miniMapTexture == null) return;

        Font fnFont = MainMenu.GetFortniteFont();

        // Dark Fortnite translucent fullscreen backdrop
        Color prevCol = GUI.color;
        GUI.color = new Color(0.03f, 0.05f, 0.10f, 0.88f);
        GUI.DrawTexture(new Rect(0, 0, PigUI.Width, PigUI.Height), Texture2D.whiteTexture);
        GUI.color = prevCol;

        float bigSize = Mathf.Min(560f, PigUI.Height * 0.78f);
        float panelW = 260f;
        float totalW = panelW + 18f + bigSize;
        float startX = Mathf.Max(20f, (PigUI.Width - totalW) * 0.5f);
        float bigX = startX + panelW + 18f;
        float bigY = (PigUI.Height - bigSize) * 0.5f + 6f;

        GUIStyle cardStyle = MainMenu.cardStyle ?? GUI.skin.box;

        // ==================== LEFT FORTNITE STORM & MATCH INTEL SIDEBAR ====================
        Rect leftRect = new Rect(startX, bigY - 40f, panelW, bigSize + 76f);
        GUI.Box(leftRect, GUIContent.none, cardStyle);

        GUIStyle sideHeaderStyle = new GUIStyle(GUI.skin.label)
        {
            font = fnFont,
            fontSize = 18,
            fontStyle = FontStyle.Bold,
            alignment = TextAnchor.MiddleLeft,
            normal = { textColor = new Color(1f, 0.88f, 0.18f) }
        };
        GUIStyle sideSubStyle = new GUIStyle(GUI.skin.label)
        {
            font = fnFont,
            fontSize = 12,
            fontStyle = FontStyle.Bold,
            alignment = TextAnchor.MiddleLeft,
            wordWrap = true,
            normal = { textColor = new Color(0.82f, 0.90f, 1.0f) }
        };

        float sx = startX + 16f;
        float sy = bigY - 24f;
        float sw = panelW - 32f;

        MainMenu.DrawFortniteShadowLabel(new Rect(sx, sy, sw, 26f), "⚡ STORM EYE INTEL", sideHeaderStyle, new Color(0.82f, 0.38f, 1.0f), 1.5f);
        sy += 30f;

        string statusLabel = isStormShrinking ? "SHRINKING NOW!" : "EYE FORMING (WAIT)";
        MainMenu.DrawFittedLabel(new Rect(sx, sy, sw, 20f), $"PHASE: {currentStormPhase} OF {MAX_STORM_PHASES}", sideSubStyle, 9);
        sy += 22f;
        MainMenu.DrawFittedLabel(new Rect(sx, sy, sw, 20f), $"STATUS: {statusLabel}", sideSubStyle, 9);
        sy += 22f;
        MainMenu.DrawFittedLabel(new Rect(sx, sy, sw, 20f), $"TIMER: {FormatStormCountdown(stormPhaseTimer)}", sideSubStyle, 9);
        sy += 22f;
        MainMenu.DrawFittedLabel(new Rect(sx, sy, sw, 22f), $"CURRENT TICK: {currentStormDamagePerSecond:F0} HP / SEC", sideHeaderStyle, 10);
        sy += 30f;

        // Storm Phase Tick Breakdown Table (like Fortnite Storm Forecast)
        MainMenu.DrawFittedLabel(new Rect(sx, sy, sw, 20f), "STORM DAMAGE SCHEDULE:", sideSubStyle, 9);
        sy += 22f;
        for (int p = 1; p <= MAX_STORM_PHASES; p++)
        {
            bool isCur = (p == currentStormPhase);
            GUIStyle rowSt = new GUIStyle(sideSubStyle)
            {
                normal = { textColor = isCur ? new Color(1f, 0.92f, 0.22f) : new Color(0.68f, 0.76f, 0.88f) }
            };
            string prefix = isCur ? "▶ " : "   ";
            MainMenu.DrawFittedLabel(new Rect(sx, sy, sw, 18f), $"{prefix}Phase {p}:  {GetStormDamageForPhase(p):F0} HP / sec", rowSt, 8);
            sy += 19f;
        }

        sy += 14f;
        MainMenu.DrawFortniteShadowLabel(new Rect(sx, sy, sw, 24f), "MAP LEGEND", sideHeaderStyle, new Color(0.25f, 0.95f, 1.0f), 1.5f);
        sy += 26f;
        MainMenu.DrawFittedLabel(new Rect(sx, sy, sw, 18f), "🟣 Purple Ring: Active Storm Wall", sideSubStyle, 8);
        sy += 19f;
        MainMenu.DrawFittedLabel(new Rect(sx, sy, sw, 18f), "⚪ White Ring: Next Safe Zone", sideSubStyle, 8);
        sy += 19f;
        MainMenu.DrawFittedLabel(new Rect(sx, sy, sw, 18f), "🟡 Yellow Arrow: Your Position", sideSubStyle, 8);
        sy += 19f;
        MainMenu.DrawFittedLabel(new Rect(sx, sy, sw, 18f), "🔵 Cyan Diamond: Squad Allies", sideSubStyle, 8);

        // ==================== RIGHT FORTNITE ISLAND TACTICAL MAP ====================
        Rect mapOuterRect = new Rect(bigX - 12f, bigY - 40f, bigSize + 24f, bigSize + 76f);
        Rect mapCanvasRect = new Rect(bigX, bigY, bigSize, bigSize);
        GUI.Box(mapOuterRect, GUIContent.none, cardStyle);

        GUIStyle titleStyle = new GUIStyle(GUI.skin.label)
        {
            font = fnFont,
            fontSize = 20,
            fontStyle = FontStyle.Bold,
            alignment = TextAnchor.MiddleLeft,
            normal = { textColor = Color.white }
        };
        MainMenu.DrawFortniteShadowLabel(new Rect(bigX, bigY - 34f, bigSize - 170f, 28f), "BLITZ ISLAND — TACTICAL STORM MAP", titleStyle, Color.white, 1.5f);

        GUIStyle closeBtnStyle = MainMenu.btnFortniteYellowStyle ?? GUI.skin.button;
        if (MainMenu.DrawFittedButton(new Rect(bigX + bigSize - 160f, bigY - 34f, 160f, 28f), PigKeyHints.MapButton(true), closeBtnStyle, 8))
        {
            showTacticalBigMap = false;
        }

        // Island Map Texture
        GUI.DrawTexture(mapCanvasRect, blitz.miniMapTexture);

        // Fortnite Map Coordinate Grid Lines (A-E / 1-5)
        Color gridCol = new Color(1f, 1f, 1f, 0.14f);
        for (int g = 1; g < 5; g++)
        {
            float gx = bigX + (bigSize * g) / 5f;
            float gy = bigY + (bigSize * g) / 5f;
            DrawMapLine(new Vector2(gx, bigY), new Vector2(gx, bigY + bigSize), gridCol, 1f);
            DrawMapLine(new Vector2(bigX, gy), new Vector2(bigX + bigSize, gy), gridCol, 1f);
        }

        float halfW = BlitzIslandGenerator.WORLD_HALF_W * blitz.mapScale;
        float halfL = BlitzIslandGenerator.WORLD_HALF_L * blitz.mapScale;

        Vector2 WorldToBigMapUnclamped(Vector3 wPos)
        {
            float normX = (wPos.x + halfW) / (halfW * 2f);
            float normZ = 1f - (wPos.z + halfL) / (halfL * 2f);
            return new Vector2(bigX + normX * bigSize, bigY + normZ * bigSize);
        }

        Vector2 WorldToBigMap(Vector3 wPos)
        {
            float normX = Mathf.Clamp01((wPos.x + halfW) / (halfW * 2f));
            float normZ = Mathf.Clamp01(1f - (wPos.z + halfL) / (halfL * 2f));
            return new Vector2(bigX + normX * bigSize, bigY + normZ * bigSize);
        }

        Vector2 WorldRadiusToBigMapPx(float worldRadius)
        {
            return new Vector2(
                (worldRadius / (halfW * 2f)) * bigSize,
                (worldRadius / (halfL * 2f)) * bigSize
            );
        }

        // Storm Circles on Fullscreen Map
        if (nextStormRadius > 0.5f)
        {
            Vector2 nextCenterPx = WorldToBigMapUnclamped(new Vector3(nextStormCenter.x, 0f, nextStormCenter.y));
            Vector2 nextRadiiPx = WorldRadiusToBigMapPx(nextStormRadius);
            DrawMapCircleClipped(nextCenterPx, nextRadiiPx, mapCanvasRect, new Color(1f, 1f, 1f, 0.92f), 2.5f, 56);
        }
        if (currentStormRadius > 0.5f && !isTrainingMode)
        {
            Vector2 curCenterPx = WorldToBigMapUnclamped(new Vector3(currentStormCenter.x, 0f, currentStormCenter.y));
            Vector2 curRadiiPx = WorldRadiusToBigMapPx(currentStormRadius);
            DrawMapCircleClipped(curCenterPx, curRadiiPx, mapCanvasRect, new Color(0.80f, 0.22f, 1.0f, 0.98f), 3.5f, 64);
        }

        PigFighter focusFighter = (isSpectating && currentSpectatedFighter != null) ? currentSpectatedFighter : playerFighter;

        // Safe-Zone Shortest Route Line on Big Map
        if (focusFighter != null && !focusFighter.isEliminated && nextStormRadius > 0.5f)
        {
            Vector2 fWorld2D = new Vector2(focusFighter.transform.position.x, focusFighter.transform.position.z);
            float distToNext = Vector2.Distance(fWorld2D, nextStormCenter);
            if (distToNext > nextStormRadius)
            {
                Vector2 dirToCenter = (nextStormCenter - fWorld2D).normalized;
                Vector2 edgeWorld = nextStormCenter - dirToCenter * nextStormRadius;
                Vector2 pStart = WorldToBigMap(focusFighter.transform.position);
                Vector2 pEdge = WorldToBigMap(new Vector3(edgeWorld.x, 0f, edgeWorld.y));
                DrawMapLine(pStart, pEdge, new Color(1f, 1f, 1f, 0.90f), 2.2f);
            }
        }

        // POI Labels on Big Map
        GUIStyle poiBigStyle = new GUIStyle(GUI.skin.box);
        if (fnFont != null) poiBigStyle.font = fnFont;
        poiBigStyle.fontSize = 12;
        poiBigStyle.fontStyle = FontStyle.Bold;
        poiBigStyle.alignment = TextAnchor.MiddleCenter;
        poiBigStyle.padding = new RectOffset(4, 4, 2, 2);
        poiBigStyle.normal.textColor = new Color(1f, 0.95f, 0.35f);

        void DrawPoiTag(Vector2 unscaled, string name)
        {
            Vector2 p = WorldToBigMap(new Vector3(unscaled.x * blitz.mapScale, 0f, unscaled.y * blitz.mapScale));
            float reqW = poiBigStyle.CalcSize(new GUIContent(name)).x + 18f;
            float tagW = Mathf.Max(114f, reqW);
            float tagH = 24f;
            MainMenu.DrawFittedBox(new Rect(p.x - tagW * 0.5f, p.y - tagH * 0.5f, tagW, tagH), name, poiBigStyle, 8);
        }

        BlitzIslandGenerator.PoiInfo[] bigPois = blitz.Pois;
        for (int pi = 0; pi < bigPois.Length; pi++)
        {
            DrawPoiTag(bigPois[pi].center, bigPois[pi].mapLabel);
        }

        // Battle Bus Route
        BattleBusController bus = BattleBusController.Instance;
        if (bus != null && !bus.isDeparting)
        {
            Vector2 bS = WorldToBigMap(bus.startPos);
            Vector2 bE = WorldToBigMap(bus.endPos);
            Vector2 bC = WorldToBigMap(bus.transform.position);

            DrawMapLine(bS, bE, new Color(0.2f, 0.85f, 1f, 0.85f), 3.5f);
            GUIStyle busIco = new GUIStyle(GUI.skin.label) { font = fnFont, fontSize = 16, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
            GUI.Label(new Rect(bC.x - 18f, bC.y - 12f, 36f, 24f), "BUS", busIco);
        }

        // Team pings on Big Map
        if (pingSystem != null)
        {
            List<PigPingSystem.Ping> pings = pingSystem.ActivePings;
            for (int i = 0; i < pings.Count; i++)
            {
                Vector2 pp = WorldToBigMap(pings[i].position);
                PigPingSystem.DrawPin(pp.x, pp.y + 3f, 22f, PigPingSystem.GetPingColor(pings[i].type));
            }
        }

        // Squad Teammates on Big Map
        GUIStyle allyMapStyle = new GUIStyle(GUI.skin.label)
        {
            font = fnFont,
            fontSize = 12,
            fontStyle = FontStyle.Bold,
            alignment = TextAnchor.MiddleCenter,
            normal = { textColor = new Color(0.25f, 0.95f, 1.0f) }
        };
        for (int i = 0; i < allFighters.Count; i++)
        {
            PigFighter f = allFighters[i];
            if (f == null || f.isEliminated || f == focusFighter || f.isBattleBusPassenger) continue;
            if (playerFighter == null || f.teamId != playerFighter.teamId) continue;

            Vector2 aPos = WorldToBigMap(f.transform.position);
            GUI.Label(new Rect(aPos.x - 10f, aPos.y - 10f, 20f, 20f), "◆", allyMapStyle);
            GUI.Label(new Rect(aPos.x - 60f, aPos.y + 8f, 120f, 18f), ResolveFighterDisplayName(f, i), allyMapStyle);
        }

        // Watched Player Arrow on Big Map
        if (focusFighter != null && !focusFighter.isEliminated)
        {
            Vector2 pPos = WorldToBigMap(focusFighter.transform.position);
            float pYaw = focusFighter.transform.eulerAngles.y;

            Matrix4x4 oldMat = GUI.matrix;
            GUIUtility.RotateAroundPivot(pYaw, pPos);
            GUIStyle pStyle = new GUIStyle(GUI.skin.label) { fontSize = 24, alignment = TextAnchor.MiddleCenter, fontStyle = FontStyle.Bold };
            pStyle.normal.textColor = new Color(1f, 0.95f, 0.15f);
            GUI.Label(new Rect(pPos.x - 14f, pPos.y - 14f, 28f, 28f), "^", pStyle);
            GUI.matrix = oldMat;
        }

        // Close Instructions
        GUIStyle footerStyle = new GUIStyle(GUI.skin.label);
        if (fnFont != null) footerStyle.font = fnFont;
        footerStyle.fontSize = 13;
        footerStyle.fontStyle = FontStyle.Bold;
        footerStyle.alignment = TextAnchor.MiddleCenter;
        footerStyle.normal.textColor = new Color(0.88f, 0.92f, 1.0f, 0.95f);
        GUI.Label(new Rect(bigX, bigY + bigSize + 8f, bigSize, 24f), PigKeyHints.MapFooter, footerStyle);
    }
}

// ======================== ARENA BUMPER COMPONENT ========================

public class ArenaBumper : MonoBehaviour
{
    private void OnCollisionEnter(Collision collision)
    {
        PigFighter fighter = collision.gameObject.GetComponent<PigFighter>();
        if (fighter != null)
        {
            Vector3 launchDir = (fighter.transform.position - transform.position).normalized;
            launchDir.y = 0.5f;
            fighter.TakeDamage(5f, launchDir, 16f, null, cause: PigKillCause.Bumper);
            SoundManager.PlayBumperBounce(transform.position, fighter);
        }
    }
}
