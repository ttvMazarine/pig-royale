using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Interactive Battle Royale Loot Chest component.
/// Tracks deterministic chestIndex (0..lootChests.Count-1, assigned in creation order), opened state, world position for proximity checks,
/// and visual state swapping when looted.
/// </summary>
public class PigLootChest : MonoBehaviour
{
    public const float INTERACT_RANGE = 3.0f;
    public const float HOLD_DURATION = 1.25f;

    public int chestIndex = -1;
    public bool isOpened = false;

    /// <summary>Render distance (visual only): far chests skip drawing. Renderer.enabled keeps meaning opened/closed.</summary>
    public bool IsDistanceCulled { get; private set; }
    private static readonly List<Renderer> s_CullRenderers = new List<Renderer>(16);
    public void SetDistanceCulled(bool culled)
    {
        IsDistanceCulled = culled;
        GetComponentsInChildren(true, s_CullRenderers);
        for (int i = 0; i < s_CullRenderers.Count; i++) if (s_CullRenderers[i] != null) s_CullRenderers[i].forceRenderingOff = culled;
    }
    public Vector3 worldPosition;
    /// <summary>Local only: this machine asked the host to open it and is waiting for the answer (shown as "opening").</summary>
    public bool isOpeningPending { get; private set; }
    private Vector3 baseLocalScale;
    private static readonly Vector3 PendingOpenScale = new Vector3(1.08f, 1.16f, 1.08f);   // little "lid popping" bump while waiting

    public const float HOST_RANGE_MARGIN = 1.5f;   // host accepts this much past INTERACT_RANGE (its copy of a client's pig lags)
    public const float VERTICAL_DISTANCE_SCALE = 0.65f;

    /// <summary>Interaction distance (squared) used by both the client search and the host check: vertical counts less (stairs, shelves).</summary>
    public static float InteractDistanceSq(Vector3 from, Vector3 chestPos)
    {
        float dx = chestPos.x - from.x;
        float dy = (chestPos.y - from.y) * VERTICAL_DISTANCE_SCALE;
        float dz = chestPos.z - from.z;
        return dx * dx + dy * dy + dz * dz;
    }

    // ---- Line of sight (no opening through walls / floors). Shared by the client search and the host check. ----
    private static readonly float[] LOS_ORIGIN_HEIGHTS = { 0.6f, 1.3f };     // pig chest / head height above its feet
    private static readonly float[] LOS_TARGET_HEIGHTS = { 0.35f, 0.75f };   // chest body / lid, in the chest's local space
    private const float LOS_END_TOLERANCE = 0.2f;   // hits this close to the chest point don't count (the shelf/floor it sits on)
    private static readonly RaycastHit[] losHits = new RaycastHit[16];
    private static readonly Dictionary<Collider, bool> nonBlockingColliders = new Dictionary<Collider, bool>();

    /// <summary>True if any ray from the pig's chest/head height to the chest's body/lid reaches it without hitting level
    /// geometry. Ignores pigs, the chest itself, triggers, the Ignore Raycast layer and thin decoration (trim, rails, glass).</summary>
    public static bool HasLineOfSight(Vector3 pigFeet, PigLootChest chest)
    {
        if (chest == null) return false;
        for (int o = 0; o < LOS_ORIGIN_HEIGHTS.Length; o++)
        {
            Vector3 origin = pigFeet + Vector3.up * LOS_ORIGIN_HEIGHTS[o];
            for (int t = 0; t < LOS_TARGET_HEIGHTS.Length; t++)
                if (RayReachesChest(origin, chest.transform.TransformPoint(0f, LOS_TARGET_HEIGHTS[t], 0f), chest.transform)) return true;
        }
        return false;
    }

    private static bool RayReachesChest(Vector3 origin, Vector3 target, Transform chestRoot)
    {
        Vector3 delta = target - origin;
        float length = delta.magnitude - LOS_END_TOLERANCE;
        if (length <= 0.01f) return true;
        int n = Physics.RaycastNonAlloc(origin, delta.normalized, losHits, length, ~(1 << 2), QueryTriggerInteraction.Ignore);
        for (int i = 0; i < n; i++)
        {
            Collider c = losHits[i].collider;
            if (c == null || c.transform.IsChildOf(chestRoot) || IsNonBlocking(c)) continue;
            if (c.GetComponentInParent<PigFighter>() != null) continue;
            return false;
        }
        return true;
    }

    private static bool IsNonBlocking(Collider c)
    {
        if (nonBlockingColliders.TryGetValue(c, out bool cached)) return cached;
        string n = c.gameObject.name;   // read once per collider, then cached
        bool thin = n.IndexOf("Trim", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                    n.IndexOf("Rail", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                    n.IndexOf("Glass", System.StringComparison.OrdinalIgnoreCase) >= 0;
        nonBlockingColliders[c] = thin;
        return thin;
    }

    public void SetOpeningPending(bool pending)
    {
        if (isOpened || pending == isOpeningPending) return;
        if (pending) baseLocalScale = transform.localScale;
        isOpeningPending = pending;
        transform.localScale = pending ? Vector3.Scale(baseLocalScale, PendingOpenScale) : baseLocalScale;
    }

    private readonly List<Renderer> chestRenderers = new List<Renderer>();
    private readonly List<Collider> chestColliders = new List<Collider>();
    private GameObject openedPedestalObj;
    private Material cachedWoodMat;
    private Material cachedGoldMat;
    private float cachedMapScale = 0.45f;

    public void Init(int index, Material woodMat, Material goldMat, float mapScale)
    {
        chestIndex = index;
        isOpened = false;
        worldPosition = transform.position;
        cachedWoodMat = woodMat;
        cachedGoldMat = goldMat;
        cachedMapScale = mapScale;

        chestRenderers.Clear();
        chestColliders.Clear();
        GetComponentsInChildren<Renderer>(true, chestRenderers);
        GetComponentsInChildren<Collider>(true, chestColliders);
    }

    public void MarkOpened(bool playLocalLootEffect = false)
    {
        if (isOpened) return;
        if (isOpeningPending) { transform.localScale = baseLocalScale; isOpeningPending = false; }
        isOpened = true;
        worldPosition = transform.position;
        SoundManager.PlayChestOpen(worldPosition, playLocalLootEffect && PigGame.Instance != null
            ? PigGame.Instance.playerFighter : null);

        // Hide the closed chest 3D meshes & colliders
        for (int i = 0; i < chestRenderers.Count; i++)
        {
            if (chestRenderers[i] != null) chestRenderers[i].enabled = false;
        }
        for (int i = 0; i < chestColliders.Count; i++)
        {
            if (chestColliders[i] != null) chestColliders[i].enabled = false;
        }

        // Show an empty looted wooden/gold pedestal base so players clearly see the chest was already opened
        if (openedPedestalObj == null)
        {
            openedPedestalObj = new GameObject("OpenedChestPedestal");
            openedPedestalObj.transform.SetParent(transform, false);
            openedPedestalObj.transform.localPosition = Vector3.zero;
            openedPedestalObj.transform.localRotation = Quaternion.identity;

            GameObject basePlank = GameObject.CreatePrimitive(PrimitiveType.Cube);
            basePlank.name = "LootedBasePlank";
            basePlank.transform.SetParent(openedPedestalObj.transform, false);
            basePlank.transform.localPosition = new Vector3(0f, 0.08f, 0f);
            basePlank.transform.localScale = new Vector3(1.28f, 0.14f, 0.88f);
            Collider c1 = basePlank.GetComponent<Collider>();
            if (c1 != null) Destroy(c1);
            if (cachedWoodMat != null) basePlank.GetComponent<Renderer>().sharedMaterial = cachedWoodMat;

            GameObject goldTrim = GameObject.CreatePrimitive(PrimitiveType.Cube);
            goldTrim.name = "LootedGoldRim";
            goldTrim.transform.SetParent(openedPedestalObj.transform, false);
            goldTrim.transform.localPosition = new Vector3(0f, 0.16f, 0f);
            goldTrim.transform.localScale = new Vector3(0.95f, 0.05f, 0.62f);
            Collider c2 = goldTrim.GetComponent<Collider>();
            if (c2 != null) Destroy(c2);
            if (cachedGoldMat != null) goldTrim.GetComponent<Renderer>().sharedMaterial = cachedGoldMat;
        }
        else
        {
            openedPedestalObj.SetActive(true);
        }

        if (playLocalLootEffect)
        {
            SpawnGoldenAppleLootPopVisual(worldPosition + Vector3.up * 0.45f);
        }
    }

    public void ResetChest()
    {
        isOpened = false;
        worldPosition = transform.position;
        for (int i = 0; i < chestRenderers.Count; i++)
        {
            if (chestRenderers[i] != null) chestRenderers[i].enabled = true;
        }
        for (int i = 0; i < chestColliders.Count; i++)
        {
            if (chestColliders[i] != null) chestColliders[i].enabled = true;
        }
        if (openedPedestalObj != null)
        {
            openedPedestalObj.SetActive(false);
        }
    }

    private static void SpawnGoldenAppleLootPopVisual(Vector3 spawnPos)
    {
        GameObject popApple = new GameObject("ChestLootGoldenApplePop");
        popApple.transform.position = spawnPos;
        popApple.transform.localScale = Vector3.one * 0.95f;
        PigAbilityVisuals.BuildGoldenAppleModel(popApple);
        Destroy(popApple, 0.75f);

        GameObject ring = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        ring.name = "ChestOpenGlowRing";
        ring.transform.position = spawnPos;
        ring.transform.localScale = new Vector3(2.4f, 0.05f, 2.4f);
        Collider col = ring.GetComponent<Collider>();
        if (col != null) Destroy(col);
        ring.GetComponent<Renderer>().sharedMaterial = PigGame.MakeMaterial(new Color(1.0f, 0.85f, 0.18f, 0.8f), null, 0.2f);
        Destroy(ring, 0.40f);
    }
}

/// <summary>
/// Route map of one enterable building for the bots: a small graph of world-space points (outside each door, the
/// doorways, room centers, ramp feet and tops) linked wherever a pig can walk straight from one to the next.
/// </summary>
public sealed class PigBuildingNav
{
    public readonly string name;
    public readonly List<Vector3> nodes = new List<Vector3>();
    public readonly List<int> nodeStory = new List<int>();          // -1 = outside
    public readonly List<List<int>> links = new List<List<int>>();
    public readonly List<int> exits = new List<int>();              // nodes just outside a door
    public readonly List<int> rooms = new List<int>();              // room centers, for bots to visit

    private readonly Matrix4x4 worldToLocal;
    private readonly Vector3 halfExtents;    // local: half width, roof height, half length
    private readonly float baseY;
    private readonly float storyHeight;
    private readonly float floorH;
    private readonly int stories;
    private readonly Vector3 center;
    private readonly float boundRadius;

    private static readonly RaycastHit[] losHits = new RaycastHit[16];

    public PigBuildingNav(string name, Transform root, float w, float l, float roofY, float floorH, float storyHeight, int stories)
    {
        this.name = name;
        worldToLocal = root.worldToLocalMatrix;
        halfExtents = new Vector3(w * 0.5f, roofY, l * 0.5f);
        baseY = root.position.y;
        this.floorH = floorH;
        this.storyHeight = storyHeight;
        this.stories = stories;
        center = root.position;
        boundRadius = Mathf.Sqrt(w * w + l * l) * 0.5f;
    }

    public Vector3 Center => center;

    public int AddNode(Vector3 world, int story)
    {
        nodes.Add(world);
        nodeStory.Add(story);
        links.Add(new List<int>(4));
        return nodes.Count - 1;
    }

    public void Link(int a, int b)
    {
        if (a < 0 || b < 0 || a == b) return;
        if (!links[a].Contains(b)) links[a].Add(b);
        if (!links[b].Contains(a)) links[b].Add(a);
    }

    /// <summary>Inside the walls, from the ground floor up to the roof.</summary>
    public bool Contains(Vector3 world)
    {
        if ((world.x - center.x) * (world.x - center.x) + (world.z - center.z) * (world.z - center.z) > boundRadius * boundRadius) return false;
        Vector3 p = worldToLocal.MultiplyPoint3x4(world);
        return Mathf.Abs(p.x) <= halfExtents.x && Mathf.Abs(p.z) <= halfExtents.z && p.y >= -1.0f && p.y <= halfExtents.y;
    }

    public int StoryAt(Vector3 world)
    {
        if (!Contains(world)) return -1;
        return Mathf.Clamp(Mathf.FloorToInt((world.y - baseY - floorH + 0.6f) / storyHeight), 0, stories - 1);
    }

    /// <summary>Closest node on the same story (outside counts as the ground floor) that can be walked to directly.</summary>
    public int NearestNode(Vector3 pos)
    {
        int story = StoryAt(pos);
        int best = -1, bestClear = -1;
        float bestD = float.MaxValue, bestClearD = float.MaxValue;
        for (int i = 0; i < nodes.Count; i++)
        {
            int s = nodeStory[i];
            bool sameLevel = story < 0 ? s < 0 || s == 0 : (s == story || (story == 0 && s < 0));
            if (!sameLevel) continue;
            float d = (nodes[i] - pos).sqrMagnitude;
            if (d < bestD) { bestD = d; best = i; }
            if (d < bestClearD && d < 400f && IsClearWalk(pos, nodes[i])) { bestClearD = d; bestClear = i; }
        }
        return bestClear >= 0 ? bestClear : best;
    }

    public int NearestExit(Vector3 pos)
    {
        int best = -1;
        float bestD = float.MaxValue;
        for (int i = 0; i < exits.Count; i++)
        {
            float d = (nodes[exits[i]] - pos).sqrMagnitude;
            if (d < bestD) { bestD = d; best = exits[i]; }
        }
        return best;
    }

    /// <summary>Shortest route (Dijkstra; these graphs have ~25 nodes). Fills path with world points, start excluded.</summary>
    public bool FindPath(int from, int to, List<Vector3> path)
    {
        path.Clear();
        int n = nodes.Count;
        if (from < 0 || to < 0 || from >= n || to >= n) return false;
        float[] dist = new float[n];
        int[] prev = new int[n];
        bool[] done = new bool[n];
        for (int i = 0; i < n; i++) { dist[i] = float.MaxValue; prev[i] = -1; }
        dist[from] = 0f;
        for (int iter = 0; iter < n; iter++)
        {
            int u = -1;
            float ud = float.MaxValue;
            for (int i = 0; i < n; i++) if (!done[i] && dist[i] < ud) { ud = dist[i]; u = i; }
            if (u < 0 || u == to) break;
            done[u] = true;
            List<int> adj = links[u];
            for (int k = 0; k < adj.Count; k++)
            {
                int v = adj[k];
                float nd = ud + Vector3.Distance(nodes[u], nodes[v]);
                if (nd < dist[v]) { dist[v] = nd; prev[v] = u; }
            }
        }
        if (from != to && prev[to] < 0) return false;
        for (int v = to; v != from && v >= 0; v = prev[v]) path.Add(nodes[v]);
        path.Reverse();
        if (path.Count == 0) path.Add(nodes[to]);
        return true;
    }

    /// <summary>Nothing solid (walls, ramps, furniture) between the two points at pig body height.</summary>
    public static bool IsClearWalk(Vector3 a, Vector3 b)
    {
        Vector3 from = a + Vector3.up * 0.9f;
        Vector3 to = b + Vector3.up * 0.9f;
        Vector3 d = to - from;
        float len = d.magnitude;
        if (len < 0.01f) return true;
        int count = Physics.RaycastNonAlloc(from, d / len, losHits, len, ~LayerMask.GetMask("Ignore Raycast"), QueryTriggerInteraction.Ignore);
        for (int i = 0; i < count; i++)
        {
            Collider c = losHits[i].collider;
            if (c == null || c.GetComponentInParent<PigFighter>() != null) continue;
            return false;
        }
        return true;
    }
}

public partial class BlitzIslandGenerator : MonoBehaviour
{
    [Header("Map Scale & Terrain")]
    [Tooltip("Where things are: distances between POIs, coastline, roads between towns, river path, world edge, storm. " +
             "1 map unit = mapScale meters.")]
    public float mapScale = 0.9f;
    [Tooltip("How big things are: buildings, doors, chests, trees, roads, river channel, terrain height. Keep at 0.45 so " +
             "everything stays pig-sized whatever mapScale is.")]
    public float propScale = 0.45f;

    /// <summary>
    /// Map units per pig-sized unit (propScale / mapScale). Sizes, gaps and town layouts written in today's units are
    /// multiplied by this wherever they're compared with map-unit positions. 1 while both scales are equal.
    /// </summary>
    private float K => propScale / mapScale;

    /// <summary>A point inside a town: the town's center spreads with mapScale, its layout keeps its real size.</summary>
    private Vector2 Town(Vector2 center, Vector2 offset) => center + offset * K;
    public int terrainResolution = 450;   // the island is twice as big at mapScale 0.9: keeps a ~3.2 m vertex spacing
    public float baseIslandHeight = 8f;
    public float hillHeight = 13f;
    public int treeCount = 2400;  // scatter attempts across the whole island (plus the Lone Lodge forest); ~2.7x for the 4x land at mapScale 0.9
    public int seed = 42;

    [Header("Auto-Generate")]
    public bool generateOnStart = true;

    [Header("Mini Map")]
    public Texture2D miniMapTexture;

    // World layout in unscaled map units (multiply by mapScale for world space). +X = east, +Z = north.
    public const float WORLD_HALF_W = 800f;     // terrain mesh, mini map, map bounds and the invisible boundary walls
    public const float WORLD_HALF_L = 700f;
    public const float TREE_HALF_W = 720f;      // tree scatter area (covers the whole island, ~±710 x ±590)
    public const float TREE_HALF_L = 600f;
    public const float SCATTER_HALF_W = 720f;   // rock and wilderness chest scatter area
    public const float SCATTER_HALF_L = 600f;
    private const int LONE_LODGE_FOREST_PINES = 200;
    private const float LONE_LODGE_FOREST_RADIUS = 220f;
    private const int ROCK_ATTEMPTS = 250;    // ~3x today's rocks for the bigger countryside
    private const int WILD_CHEST_TARGET = 40;     // most loot is in the towns; enough out here that the bigger countryside still has some
    private const int POI_OUTDOOR_CHESTS = 4;     // just outside each named location
    // Buildings are built at this multiple of their listed footprint, with interior rooms and an upstairs (towns are spaced for it)
    private const float BUILDING_SCALE = 2f;

    // Generation stats for the console log
    private int indoorChestCount, poiOutdoorChestCount, wildChestCount, rocksPlaced, forestPinesPlaced;
    public const float WATER_SURFACE_Y = 0f;    // world-space height of the ocean / lake / river surface
    public const float PLAYABLE_RADIUS = 640f;  // storm / bus / spawn radius around the island center (reaches Retail Row)

    private Transform mapRoot;

    // Core Materials
    private Material grassMat, sandMat, waterMat, poolMat, roadMat, roadStripeMat;
    private Material wallWhiteMat, wallBrickMat, wallTanMat, wallYellowMat, wallBlueMat, wallGreenMat;
    private Material roofRedMat, roofBlueMat, roofDarkMat, roofGreenMat;
    private Material trunkMat, trunkDarkMat, pineLeafMat, oakLeafMat, oakLeafTopMat;
    private Material trimWhiteMat, glassMat, chimneyMat, chestGoldMat, chestWoodMat, floorWoodMat, floorTileMat;
    private Material rockMat, curbRedMat, curbWhiteMat, flowerYellowMat, flowerRedMat, flowerCyanMat;

    // Key POI centers in unscaled map coordinates (X: East/West, Z: North/South) matching the Reload map
    public readonly Vector2 loneLodgeCenter = new Vector2(-150f, 420f);
    public readonly Vector2 pleasantCenter  = new Vector2(-500f, 185f);
    public Vector2 snobbyCenter = SNOBBY_BASE;     // coastal towns: slid toward their shore, see ApplyCoastalTownShift
    public Vector2 sandyCenter = SANDY_BASE;
    public readonly Vector2 lakeCenter      = new Vector2(-310f, -120f);   // Lil' Loot Lake
    public readonly Vector2 tiltedCenter    = new Vector2(5f, -70f);
    public Vector2 dustyCenter = DUSTY_BASE;
    public readonly Vector2 lazyCenter      = new Vector2(145f, -445f);
    public readonly Vector2 retailCenter    = new Vector2(500f, -355f);
    public readonly Vector2 pondCenter      = new Vector2(300f, 30f);

    // Coastal towns before the shift. A town whose footprint is smaller in map units than when the map was laid out slides
    // toward its nearest shore to keep its waterfront: Dusty Docks by (1 - K) of the distance. Snobby Shoals and Sandy
    // Sheets were enlarged to about their original map-unit size, so they stay at their base positions.
    private static readonly Vector2 SNOBBY_BASE = new Vector2(340f, 255f);
    private static readonly Vector2 SANDY_BASE  = new Vector2(420f, -35f);
    private static readonly Vector2 DUSTY_BASE  = new Vector2(-250f, -490f);
    private Vector2 snobbyShift, sandyShift, dustyShift;
    private bool townShiftApplied;

    private void EnsureTownLayout()
    {
        if (townShiftApplied) return;
        townShiftApplied = true;
        Vector2[] coast = SampleClosedCatmullRomLoop(COAST_CONTROL_POINTS, 6f);
        Vector2 ShiftFor(Vector2 c, float fraction) => (NearestPointOnPolyline(coast, c) - c) * fraction;
        snobbyShift = ShiftFor(SNOBBY_BASE, Mathf.Max(0f, 1f - 2f * K));
        sandyShift = ShiftFor(SANDY_BASE, Mathf.Max(0f, 1f - 2f * K));
        dustyShift = ShiftFor(DUSTY_BASE, 1f - K);
        snobbyCenter = SNOBBY_BASE + snobbyShift;
        sandyCenter = SANDY_BASE + sandyShift;
        dustyCenter = DUSTY_BASE + dustyShift;
        // Everything derived from the centers is rebuilt with the final ones
        poiTable = null;
        poiCentersCache = null;
        coastGrid = null;
    }

    /// <summary>A road control point out in the countryside near a coastal town bends along with the town's shift.</summary>
    private Vector2 FollowTown(Vector2 p)
    {
        EnsureTownLayout();
        Vector2 Pull(Vector2 basePos, Vector2 shift) => shift * (1f - Mathf.SmoothStep(0f, 1f, (Vector2.Distance(p, basePos) - 60f) / 80f));
        return p + Pull(SNOBBY_BASE, snobbyShift) + Pull(SANDY_BASE, sandyShift) + Pull(DUSTY_BASE, dustyShift);
    }

    public struct PoiInfo
    {
        public string name;
        public Vector2 center;   // unscaled
        public float radius;     // unscaled; inside this the HUD shows the location name
        public string mapLabel;  // upper-case name for the mini map / big map

        public PoiInfo(string name, Vector2 center, float radius)
        {
            this.name = name;
            this.center = center;
            this.radius = radius;
            mapLabel = name.ToUpperInvariant();
        }
    }

    private PoiInfo[] poiTable;
    /// <summary>Active remake locations: HUD location names, map labels and AI roaming all read from this.</summary>
    public PoiInfo[] Pois
    {
        get
        {
            if (poiTable != null) return poiTable;
            EnsureTownLayout();
            return poiTable = new PoiInfo[] { new PoiInfo("Frost Peaks", FrostCenter, 235f), new PoiInfo("Hogwreck Dome", HogwreckCenter, 155f), new PoiInfo("Grayscale Borough", BoroughCenter, 185f), new PoiInfo("Mud Farm", MudFarmCenter, 160f), new PoiInfo("Undertide City", lakeCenter, 140f), new PoiInfo("Old Town", OldTownCenter, 145f), new PoiInfo("Cloud Temple", pondCenter+new Vector2(40f/mapScale,0), 145f), new PoiInfo("Ironhog Outpost", IronhogCenter, 225f) };
        }
    }

    private Vector2[] poiCentersCache;
    /// <summary>Active named locations (unscaled), e.g. for AI roaming.</summary>
    public Vector2[] PoiCentersUnscaled
    {
        get
        {
            if (poiCentersCache == null)
            {
                PoiInfo[] pois = Pois;
                poiCentersCache = new Vector2[pois.Length];
                for (int i = 0; i < pois.Length; i++) poiCentersCache[i] = pois[i].center;
            }
            return poiCentersCache;
        }
    }

    public struct BuildingFootprint
    {
        public Vector2 center;
        public Vector2 size;
        public float rotY;
        public Color roofMapColor;
    }

    private readonly List<BuildingFootprint> buildingFootprints = new List<BuildingFootprint>();
    /// <summary>Route maps of every enterable building, for bot navigation.</summary>
    public readonly List<PigBuildingNav> buildingNavs = new List<PigBuildingNav>();
    private readonly List<Vector2[]> roadPolylines = new List<Vector2[]>();
    private readonly List<Vector2> treePositionsUnscaled = new List<Vector2>();
    // Tree positions bucketed into 16-unit cells, so "is a tree within r" checks only look at nearby trees
    private const float TREE_CELL = 16f;
    private readonly Dictionary<long, List<Vector2>> treeCells = new Dictionary<long, List<Vector2>>();

    private static long TreeCellKey(int cx, int cz) => ((long)cx << 32) ^ (uint)cz;

    /// <summary>Same answer as scanning every tree for (tree - p).sqrMagnitude &lt; radiusSq.</summary>
    private bool AnyTreeWithin(Vector2 p, float radiusSq)
    {
        float r = Mathf.Sqrt(radiusSq) + 0.01f;
        int x0 = Mathf.FloorToInt((p.x - r) / TREE_CELL), x1 = Mathf.FloorToInt((p.x + r) / TREE_CELL);
        int z0 = Mathf.FloorToInt((p.y - r) / TREE_CELL), z1 = Mathf.FloorToInt((p.y + r) / TREE_CELL);
        for (int cx = x0; cx <= x1; cx++)
        {
            for (int cz = z0; cz <= z1; cz++)
            {
                if (!treeCells.TryGetValue(TreeCellKey(cx, cz), out List<Vector2> cell)) continue;
                for (int i = 0; i < cell.Count; i++)
                    if ((cell[i] - p).sqrMagnitude < radiusSq) return true;
            }
        }
        return false;
    }
    public readonly List<PigLootChest> lootChests = new List<PigLootChest>();

    public static BlitzIslandGenerator Instance { get; private set; }

    private void Awake()
    {
        Instance = this;
        DontDestroyOnLoad(gameObject);
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    public static BlitzIslandGenerator EnsureIslandExists()
    {
        BlitzIslandGenerator blitz = Instance;
        if (blitz == null)
        {
            blitz = FindAnyObjectByType<BlitzIslandGenerator>(FindObjectsInactive.Include);
        }

        if (blitz == null)
        {
            GameObject blitzObj = new GameObject("BlitzIslandGenerator");
            DontDestroyOnLoad(blitzObj);
            blitz = blitzObj.AddComponent<BlitzIslandGenerator>();
        }
        else
        {
            blitz.gameObject.SetActive(true);
        }

        Instance = blitz;

        Transform mapTr = blitz.transform.Find("GeneratedBlitzMap");
        if (mapTr == null || mapTr.childCount == 0 || mapTr.Find("RoadNetwork_ContinuousMesh") == null)
        {
            blitz.GenerateMap();
        }
        else
        {
            mapTr.gameObject.SetActive(true);
            blitz.mapRoot = mapTr;
            blitz.ResetAllChests();
            blitz.RegisterMapBounds();
        }

        return blitz;
    }

    private void Start()
    {
        Transform existingMap = transform.Find("GeneratedBlitzMap");
        if (generateOnStart && (existingMap == null || mapRoot == null || mapRoot.childCount == 0 || existingMap.Find("RoadNetwork_ContinuousMesh") == null))
        {
            GenerateMap();
        }
    }

    [ContextMenu("Generate Blitz Island")]
    public void GenerateMap()
    {
        ClearMap();
        System.Diagnostics.Stopwatch genTimer = System.Diagnostics.Stopwatch.StartNew();
        // Seed for a deterministic island, but restore the global random state afterwards so match seeds,
        // bus routes and AI behaviour aren't the same every session
        Random.State previousRandomState = Random.state;
        Random.InitState(seed);
        try
        {
            GenerateMapContents();
        }
        finally
        {
            Random.state = previousRandomState;
        }
        genTimer.Stop();
        Debug.Log($"[BlitzIslandGenerator] Island generated in {genTimer.ElapsedMilliseconds} ms (seed {seed}, terrain {terrainResolution}x{terrainResolution}): " +
                  $"{lootChests.Count} chests ({indoorChestCount} in buildings, {poiOutdoorChestCount} outside POIs, {wildChestCount} wilderness), " +
                  $"{treePositionsUnscaled.Count} trees (incl. {forestPinesPlaced} Lone Lodge pines), {rocksPlaced} rocks, " +
                  $"{RoadSegmentCount} road segments, {bridgeSpans.Count} bridges, mini map {(miniMapTexture != null ? miniMapTexture.width : 0)}px");
        Debug.Log($"[MapGenTiming] {genTimings}");
        LogMapFingerprint();
        SaveMiniMapPngForReview();
        // Counted a frame later, once the mesh combine's Destroy calls have gone through. The main menu hides the
        // island right after building it, which stops the coroutine, so OnEnable picks the census up again.
        censusPending = true;
        if (Application.isPlaying && isActiveAndEnabled) StartCoroutine(LogMapCensusNextFrame());
        else if (!Application.isPlaying) LogMapCensus();
    }

    private bool censusPending;

    private void OnEnable()
    {
        if (censusPending && Application.isPlaying) StartCoroutine(LogMapCensusNextFrame());
    }

    // Per-phase generation time, logged after each build
    private readonly System.Text.StringBuilder genTimings = new System.Text.StringBuilder();

    private void Timed(string label, System.Action step)
    {
        System.Diagnostics.Stopwatch sw = System.Diagnostics.Stopwatch.StartNew();
        // One failing step (e.g. a POI) must not abort the rest of map generation in player builds.
        try { step(); }
        catch (System.Exception ex) { Debug.LogError($"[BlitzIslandGenerator] {label} failed: {ex}"); }
        genTimings.Append(label).Append(' ').Append(sw.ElapsedMilliseconds).Append(" ms | ");
    }

    // ---- Map fingerprint & pig-relative sample sizes (to verify scale changes) ----
    private float sampleDoorW, sampleStoryH, sampleRampW, sampleRampAngle, sampleRoadW, sampleBridgeW;

    /// <summary>
    /// Logs a hash of everything that must match between two builds of the same map (chests in index order, trees,
    /// buildings, roads, a grid of terrain heights), and the real-world size of a few things pigs use.
    /// </summary>
    private void LogMapFingerprint()
    {
        uint h = 2166136261u;
        void Mix(float v) { h = (h ^ (uint)Mathf.RoundToInt(v * 1000f)) * 16777619u; }
        for (int i = 0; i < lootChests.Count; i++)
        {
            if (lootChests[i] == null) { Mix(-1f); continue; }
            Vector3 p = lootChests[i].transform.position;
            Mix(p.x); Mix(p.y); Mix(p.z);
        }
        for (int i = 0; i < treePositionsUnscaled.Count; i++) { Mix(treePositionsUnscaled[i].x); Mix(treePositionsUnscaled[i].y); }
        for (int i = 0; i < buildingFootprints.Count; i++) { Mix(buildingFootprints[i].center.x); Mix(buildingFootprints[i].center.y); Mix(buildingFootprints[i].size.x); Mix(buildingFootprints[i].size.y); }
        for (int r = 0; r < roadPolylines.Count; r++) for (int i = 0; i < roadPolylines[r].Length; i += 7) { Mix(roadPolylines[r][i].x); Mix(roadPolylines[r][i].y); }
        float halfW = WORLD_HALF_W * mapScale, halfL = WORLD_HALF_L * mapScale;
        for (int gx = 0; gx < 24; gx++) for (int gz = 0; gz < 24; gz++) Mix(GetWorldHeight(-halfW + halfW * 2f * (gx + 0.5f) / 24f, -halfL + halfL * 2f * (gz + 0.5f) / 24f));
        // Cover now changes gameplay too: include marker order and solid box geometry in repeat-seed checks.
        foreach (PigCoverProp prop in mapRoot.GetComponentsInChildren<PigCoverProp>(true))
        {
            Mix((int)prop.type);
            Vector3 p = prop.transform.position; Mix(p.x); Mix(p.y); Mix(p.z);
            foreach (BoxCollider box in prop.GetComponentsInChildren<BoxCollider>(true))
            {
                if (!box.enabled) continue;
                Vector3 c = box.transform.TransformPoint(box.center);
                Vector3 size = Vector3.Scale(box.size, box.transform.lossyScale);
                Quaternion q = box.transform.rotation;
                Mix(c.x); Mix(c.y); Mix(c.z); Mix(size.x); Mix(size.y); Mix(size.z);
                Mix(q.x); Mix(q.y); Mix(q.z); Mix(q.w);
            }
        }
        int navNodes = 0;
        for (int i = 0; i < buildingNavs.Count; i++) navNodes += buildingNavs[i].nodes.Count;

        Vector3 c0 = lootChests.Count > 0 && lootChests[0] != null ? lootChests[0].transform.position : Vector3.zero;
        Vector3 cLast = lootChests.Count > 0 && lootChests[lootChests.Count - 1] != null ? lootChests[lootChests.Count - 1].transform.position : Vector3.zero;
        Debug.Log($"[MapFingerprint] hash {h:X8} | {lootChests.Count} chests, {treePositionsUnscaled.Count} trees, {buildingFootprints.Count} footprints, " +
                  $"{buildingNavs.Count} buildings ({navNodes} route nodes), {PigBush.All.Count} bushes | chest[0] {c0.x:F3},{c0.y:F3},{c0.z:F3} " +
                  $"chest[last] {cLast.x:F3},{cLast.y:F3},{cLast.z:F3}");
        Debug.Log($"[MapSizes] mapScale {mapScale}, propScale {propScale} | house front door {sampleDoorW:F2} m, story {sampleStoryH:F2} m, ramp {sampleRampW:F2} m wide at {sampleRampAngle:F0} deg, " +
                  $"chest {1.25f * propScale:F3} scale, road {sampleRoadW:F2} m, bridge deck {sampleBridgeW:F2} m, river channel {RIVER_HALF_WIDTH * 2f * propScale:F2} m, " +
                  $"terrain {WORLD_HALF_W * 2f * mapScale:F0} x {WORLD_HALF_L * 2f * mapScale:F0} m | " +
                  $"windows {windowCount}: {winMinW:F2}-{winMaxW:F2} m wide x {winMinH:F2}-{winMaxH:F2} m tall, sill {sillMin:F2}-{sillMax:F2} m, " +
                  $"pig-sized {windowPigFitCount}/{windowCount} (>= {PIG_WINDOW_MIN_W} x {PIG_WINDOW_MIN_H} m, sill <= {PIG_WINDOW_MAX_SILL} m) | " +
                  $"doorways {doorwayCount}: smallest {doorMinW:F2} m wide, lowest {doorMinH:F2} m tall");
    }

    // ---- Window & doorway openings built this generation (world meters), for the [MapSizes] log ----
    private const float PIG_WINDOW_MIN_W = 1.7f;     // pig body 1.36 m wide plus margin
    private const float PIG_WINDOW_MIN_H = 2.1f;     // pig body 1.84 m tall plus margin
    private const float PIG_WINDOW_MAX_SILL = 1.0f;  // clears with a normal jump
    private int windowCount, windowPigFitCount, doorwayCount;
    private float winMinW, winMaxW, winMinH, winMaxH, sillMin, sillMax, doorMinW, doorMinH;

    private void ResetOpeningStats()
    {
        windowCount = windowPigFitCount = doorwayCount = 0;
        winMinW = winMinH = sillMin = doorMinW = doorMinH = float.MaxValue;
        winMaxW = winMaxH = sillMax = 0f;
    }

    private void RecordWindows(int count, float w, float h, float sill)
    {
        windowCount += count;
        if (w >= PIG_WINDOW_MIN_W && h >= PIG_WINDOW_MIN_H && sill <= PIG_WINDOW_MAX_SILL) windowPigFitCount += count;
        winMinW = Mathf.Min(winMinW, w); winMaxW = Mathf.Max(winMaxW, w);
        winMinH = Mathf.Min(winMinH, h); winMaxH = Mathf.Max(winMaxH, h);
        sillMin = Mathf.Min(sillMin, sill); sillMax = Mathf.Max(sillMax, sill);
    }

    // ---- Map census: what the generated map costs, for before/after comparisons ----
    private readonly System.Text.StringBuilder poiCensus = new System.Text.StringBuilder();

    /// <summary>Builds one POI and notes its building count, chest count and build time for the census.</summary>
    private void BuildPoi(string name, System.Action build)
    {
        int chests0 = lootChests.Count, buildings0 = buildingNavs.Count;
        System.Diagnostics.Stopwatch sw = System.Diagnostics.Stopwatch.StartNew();
        build();
        poiCensus.Append(name).Append(' ').Append(buildingNavs.Count - buildings0).Append(" bldg/")
            .Append(lootChests.Count - chests0).Append(" chests/").Append(sw.ElapsedMilliseconds).Append(" ms | ");
    }

    private System.Collections.IEnumerator LogMapCensusNextFrame()
    {
        yield return null;
        if (!censusPending) yield break;
        censusPending = false;
        LogMapCensus();
    }

    /// <summary>
    /// Objects, colliders and renderers under the map, per-POI buildings and chests, and how far land is from the
    /// nearest structure. Runtime draw calls still come from the performance readout (they depend on the view).
    /// </summary>
    private void LogMapCensus()
    {
        censusPending = false;
        if (mapRoot == null) return;
        System.Diagnostics.Stopwatch sw = System.Diagnostics.Stopwatch.StartNew();

        Transform[] all = mapRoot.GetComponentsInChildren<Transform>(true);
        int active = 0;
        for (int i = 0; i < all.Length; i++) if (all[i].gameObject.activeInHierarchy) active++;

        Collider[] cols = mapRoot.GetComponentsInChildren<Collider>(true);
        int box = 0, meshCol = 0, otherCol = 0, triggers = 0, enabledCols = 0;
        for (int i = 0; i < cols.Length; i++)
        {
            Collider c = cols[i];
            if (c.enabled && c.gameObject.activeInHierarchy) enabledCols++;
            if (c.isTrigger) triggers++;
            if (c is BoxCollider) box++;
            else if (c is MeshCollider) meshCol++;
            else otherCol++;
        }

        // Every enabled renderer draws once per material when in view; the static batches cover the whole island
        MeshRenderer[] mrs = mapRoot.GetComponentsInChildren<MeshRenderer>(false);
        int batchR = 0, chestR = 0, bushR = 0, otherR = 0, drawSources = 0;
        long batchTris = 0, allTris = 0;
        for (int i = 0; i < mrs.Length; i++)
        {
            MeshRenderer mr = mrs[i];
            if (!mr.enabled) continue;
            drawSources += mr.sharedMaterials.Length;
            MeshFilter mf = mr.GetComponent<MeshFilter>();
            long tris = 0;
            if (mf != null && mf.sharedMesh != null)
                for (int s = 0; s < mf.sharedMesh.subMeshCount; s++) tris += (long)mf.sharedMesh.GetIndexCount(s) / 3;
            allTris += tris;
            if (mr.transform.parent != null && mr.transform.parent.name == "CombinedStaticBatches") { batchR++; batchTris += tris; }
            else if (mr.GetComponentInParent<PigLootChest>() != null) chestR++;
            else if (mr.GetComponentInParent<PigBush>() != null) bushR++;
            else otherR++;
        }

        // Distance from land to the nearest building or structure footprint, on a 20-unit grid
        List<float> nearest = new List<float>(4096);
        int within150 = 0;
        for (float z = -SCATTER_HALF_L; z <= SCATTER_HALF_L; z += 20f)
        {
            for (float x = -SCATTER_HALF_W; x <= SCATTER_HALF_W; x += 20f)
            {
                if (GetCoastSignedDistance(x, z) <= 0f || SampleTerrainGrid(x, z) < 0.3f) continue;   // sea, lake, river
                float best = float.MaxValue;
                for (int f = 0; f < buildingFootprints.Count; f++)
                {
                    BuildingFootprint fp = buildingFootprints[f];
                    Vector2 d = new Vector2(x, z) - fp.center;
                    float rad = fp.rotY * Mathf.Deg2Rad;
                    float lx = Mathf.Max(0f, Mathf.Abs(d.x * Mathf.Cos(rad) - d.y * Mathf.Sin(rad)) - fp.size.x * 0.5f);
                    float lz = Mathf.Max(0f, Mathf.Abs(d.x * Mathf.Sin(rad) + d.y * Mathf.Cos(rad)) - fp.size.y * 0.5f);
                    best = Mathf.Min(best, Mathf.Sqrt(lx * lx + lz * lz));
                }
                float meters = best * mapScale;
                nearest.Add(meters);
                if (meters <= 150f) within150++;
            }
        }
        nearest.Sort();
        float Pct(float p) => nearest.Count > 0 ? nearest[Mathf.Min(nearest.Count - 1, Mathf.FloorToInt(p * nearest.Count))] : 0f;

        Debug.Log($"[MapCensus] map objects {all.Length} ({active} active), colliders {cols.Length} ({enabledCols} enabled: {box} box, {meshCol} mesh, {otherCol} other, {triggers} triggers), " +
                  $"renderers {batchR + chestR + bushR + otherR} ({batchR} static batches with {batchTris} tris, {chestR} chest, {bushR} bush, {otherR} other), " +
                  $"draw sources {drawSources}, {allTris} tris in total | {buildingNavs.Count} buildings, {buildingFootprints.Count} footprints, {lootChests.Count} chests | " +
                  $"POIs: {poiCensus}nearest structure from land: median {Pct(0.5f):F0} m, p90 {Pct(0.9f):F0} m, max {Pct(1f):F0} m, " +
                  $"{(nearest.Count > 0 ? 100f * within150 / nearest.Count : 0f):F0}% within 150 m | census {sw.ElapsedMilliseconds} ms");
    }

    /// <summary>Editor only: writes the mini map to Logs/ so the layout can be compared with the reference map.</summary>
    private void SaveMiniMapPngForReview()
    {
#if UNITY_EDITOR
        if (miniMapTexture == null) return;
        try
        {
            string dir = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(Application.dataPath), "Logs");
            System.IO.Directory.CreateDirectory(dir);
            string path = System.IO.Path.Combine(dir, $"MiniMap_seed{seed}.png");
            System.IO.File.WriteAllBytes(path, miniMapTexture.EncodeToPNG());
            Debug.Log($"[MapCensus] mini map saved to {path}");
        }
        catch (System.Exception ex)
        {
            Debug.LogWarning("[MapCensus] could not save the mini map: " + ex.Message);
        }
#endif
    }

    private void RegisterMapBounds()
    {
        float halfW = WORLD_HALF_W * mapScale;
        float halfL = WORLD_HALF_L * mapScale;
        PigGame.currentMapBounds = new Bounds(Vector3.zero, new Vector3(halfW * 2f, 40f * propScale, halfL * 2f));
    }

    private void GenerateMapContents()
    {
        // Recompute the town layout (and everything cached from it) for the current mapScale / propScale
        townShiftApplied = false;
        EnsureTownLayout();
        genTimings.Clear();
        nonSolidDecor.Clear();
        poiCensus.Clear();
        ResetOpeningStats();
        bespokeNavigation.Clear();
        Timed("materials", CreateMaterials);
        roadPolylines.Clear(); roadGrades.Clear(); bridgeSpans.Clear(); roadGrid = null;
        indoorChestCount = poiOutdoorChestCount = wildChestCount = rocksPlaced = forestPinesPlaced = 0;
        CreateFrostMaterials();
        buildingFootprints.Clear();
        buildingNavs.Clear();
        treePositionsUnscaled.Clear();
        treeCells.Clear();
        lootChests.Clear();

        GameObject rootObj = new GameObject("GeneratedBlitzMap");
        rootObj.transform.SetParent(transform, false);
        mapRoot = rootObj.transform;

        Timed("ocean", GenerateOcean);
        GenerateWorldBoundaryWalls();
        Timed("travel layout", InitializeTravelNetwork);
        Timed("terrain total", GenerateTerrainMesh);
        Timed("travel roads", GenerateRoads);
        Timed("travel bridges", GenerateBridges);
        Timed("Frost Peaks", BuildFrostPeaks);
        Timed("Hogwreck Dome", BuildHogwreckDome);
        Timed("Grayscale Borough", BuildGrayscaleBorough);
        Timed("Mud Farm", BuildMudFarm);
        Timed("Undertide City", BuildUndertideCity);
        Timed("Old Town", BuildOldTown);
        Timed("Cloud Temple", BuildCloudTemple);
        Timed("Ironhog Outpost", BuildIronhogOutpost);
        Timed("countryside travel", BuildTravelEncounters);

        Timed("bespoke navigation", RebuildBespokeNavigation);

        // Combine all static building/tree/decor meshes by Material to cut 2,800+ draw calls down to ~22 draw calls (massive CPU/GPU energy savings!)
        Timed("mesh combine", CombineStaticIslandMeshes);
        Timed("render lod", () => { AssignSignTextRenderLayer(); BuildTerrainLodTiles(); EnsureRenderDistanceManager(); });

        // Register bounds with PigGame
        RegisterMapBounds();

        // Generate top-down satellite Mini Map Texture
        Timed("mini map", GenerateMiniMapTexture);

        Debug.Log($"[BlitzIslandGenerator] Generated seven distinct districts with bespoke fighting spaces and a connected countryside travel network.");
    }

    private void CombineStaticIslandMeshes()
    {
        if (mapRoot == null) return;
        void RemoveComponentOrObject(Object target)
        {
            if (Application.isPlaying) Destroy(target);
            else DestroyImmediate(target);
        }

        // Unity frustum-culls each 160m cell by its mesh bounds; no custom Update or scene scans.
        const float chunkSize = 160f;
        Dictionary<(Material material, int layer, int x, int z), List<CombineInstance>> batches =
            new Dictionary<(Material material, int layer, int x, int z), List<CombineInstance>>();
        List<MeshRenderer> renderersToDisable = new List<MeshRenderer>();
        Matrix4x4 rootWorldToLocal = mapRoot.worldToLocalMatrix;

        Physics.SyncTransforms();   // render categories ray-test for ceilings; transforms only, no gameplay effect
        MeshRenderer[] allRenderers = mapRoot.GetComponentsInChildren<MeshRenderer>(false);
        for (int i = 0; i < allRenderers.Length; i++)
        {
            MeshRenderer mr = allRenderers[i];
            if (mr == null || !mr.enabled) continue;
            string objName = mr.gameObject.name;
            // Multi-material meshes (terrain grass+sand, road asphalt+stripes) and the animated ocean keep their own renderers:
            // batching only copies sub-mesh 0 and freezes the wave mesh
            if (objName == "Ocean_And_Lake_Water" || objName == "IslandTerrain" || objName == "RoadNetwork_ContinuousMesh" || objName == "Undertide_ContinuousShore" || objName == "Undertide_RiverConnections")
                continue;
            // Keep interactive loot chests out of static mesh batching so they can change visual state when opened!
            if (mr.GetComponentInParent<PigLootChest>() != null)
                continue;
            // Hiding bushes shake and turn see-through, so they keep their own renderers too
            if (mr.GetComponentInParent<PigBush>() != null)
                continue;

            MeshFilter mf = mr.GetComponent<MeshFilter>();
            if (mf == null || mf.sharedMesh == null) continue;
            Material mat = mr.sharedMaterial;
            if (mat == null) continue;

            // Render distance: size category -> render-only layer, each with its own cell size (visual only)
            Collider solidCol = nonSolidDecor.Contains(mr.gameObject) ? null : mr.GetComponent<Collider>();
            int layer = ClassifyRenderLayer(mr, solidCol != null && solidCol.enabled && !solidCol.isTrigger);
            float cell = RenderCellSize(layer);
            Vector3 center = rootWorldToLocal.MultiplyPoint3x4(mr.bounds.center);
            var key = (mat, layer, Mathf.FloorToInt(center.x / cell), Mathf.FloorToInt(center.z / cell));
            if (!batches.TryGetValue(key, out List<CombineInstance> list))
            {
                list = new List<CombineInstance>(128);
                batches[key] = list;
            }

            list.Add(new CombineInstance
            {
                mesh = RenderSphereMesh(mf.sharedMesh),
                subMeshIndex = 0,
                transform = rootWorldToLocal * mf.transform.localToWorldMatrix
            });
            renderersToDisable.Add(mr);
        }

        GameObject batchRoot = new GameObject("CombinedStaticBatches");
        batchRoot.transform.SetParent(mapRoot, false);

        foreach (var kv in batches)
        {
            Material mat = kv.Key.material;
            List<CombineInstance> list = kv.Value;
            if (list.Count == 0) continue;

            Mesh combined = new Mesh();
            combined.name = "CombinedIsland_" + mat.name;
            combined.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            combined.CombineMeshes(list.ToArray(), true, true);
            combined.RecalculateBounds();

            GameObject batchObj = new GameObject($"Batch_{kv.Key.x}_{kv.Key.z}_{mat.name}");
            batchObj.transform.SetParent(batchRoot.transform, false);
            batchObj.layer = kv.Key.layer;   // renderer-only object: no collider on these layers
            MeshFilter bmf = batchObj.AddComponent<MeshFilter>();
            bmf.sharedMesh = combined;
            MeshRenderer bmr = batchObj.AddComponent<MeshRenderer>();
            bmr.sharedMaterial = mat;
            bmr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            bmr.receiveShadows = true;
        }

        Debug.Log($"[MapChunks] {batches.Count} material/category/cell batches ({chunkSize:F0} m large, 80 m medium, 40 m small/interior cells); layer cull distances per preset");
        for (int i = 0; i < renderersToDisable.Count; i++)
        {
            MeshRenderer mr = renderersToDisable[i];
            if (mr == null) continue;
            MeshFilter mf = mr.GetComponent<MeshFilter>();
            Collider col = nonSolidDecor.Contains(mr.gameObject) ? null : mr.GetComponent<Collider>();
            if (col == null && mr.transform.childCount == 0 && mr.GetComponent<PigCoverProp>() == null)
            {
                RemoveComponentOrObject(mr.gameObject);
            }
            else
            {
                RemoveComponentOrObject(mr);
                if (mf != null && !(col is MeshCollider)) RemoveComponentOrObject(mf);
            }
        }
        nonSolidDecor.Clear();
    }

    [ContextMenu("Clear Map")]
    public void ClearMap()
    {
        Transform existing = transform.Find("GeneratedBlitzMap");
        if (existing != null)
        {
            existing.name = "GeneratedBlitzMap_Destroying";
            existing.gameObject.SetActive(false);
            if (Application.isPlaying) Destroy(existing.gameObject);
            else DestroyImmediate(existing.gameObject);
        }
    }

    private Material CreateMat(Color color, float smoothness = 0.15f, bool transparent = false)
    {
        Shader shader = Shader.Find("Universal Render Pipeline/Lit")
            ?? Shader.Find("Universal Render Pipeline/Simple Lit")
            ?? Shader.Find("Standard");

        Material mat = new Material(shader);
        mat.color = color;
        if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", color);
        if (mat.HasProperty("_Color")) mat.SetColor("_Color", color);
        if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", smoothness);
        if (mat.HasProperty("_Glossiness")) mat.SetFloat("_Glossiness", smoothness);

        if (transparent)
        {
            if (mat.HasProperty("_Surface")) mat.SetFloat("_Surface", 1);
            if (mat.HasProperty("_Blend")) mat.SetFloat("_Blend", 0);
            mat.SetOverrideTag("RenderType", "Transparent");
        }
        return mat;
    }

    private void ApplyProceduralTexture(Material mat, Texture2D tex, Vector2 tiling)
    {
        if (mat == null || tex == null) return;
        mat.mainTexture = tex;
        mat.mainTextureScale = tiling;
        if (mat.HasProperty("_BaseMap"))
        {
            mat.SetTexture("_BaseMap", tex);
            mat.SetTextureScale("_BaseMap", tiling);
        }
        if (mat.HasProperty("_MainTex"))
        {
            mat.SetTexture("_MainTex", tex);
            mat.SetTextureScale("_MainTex", tiling);
        }
    }

    private Texture2D MakeFortniteTexture(string name, Color baseCol, Color accentCol, int mode)
    {
        int sz = 256;
        Texture2D tex = new Texture2D(sz, sz, TextureFormat.RGBA32, true);
        tex.name = name;
        tex.wrapMode = TextureWrapMode.Repeat;
        tex.filterMode = FilterMode.Trilinear;
        tex.anisoLevel = 6;
        Color[] cols = new Color[sz * sz];

        for (int y = 0; y < sz; y++)
        {
            for (int x = 0; x < sz; x++)
            {
                float u = (float)x / sz;
                float v = (float)y / sz;
                float n1 = Mathf.PerlinNoise(u * 8f + 1.3f, v * 8f + 2.7f);
                float n2 = Mathf.PerlinNoise(u * 24f + 5.1f, v * 24f + 9.4f);
                float n3 = Mathf.PerlinNoise(u * 64f + 11.7f, v * 64f + 3.2f);
                Color c = baseCol;

                if (mode == 0) // Lush Stylized Grass
                {
                    float patch = Mathf.SmoothStep(0.20f, 0.80f, n1);
                    c = Color.Lerp(baseCol, accentCol, patch * 0.65f);
                    c = Color.Lerp(c, baseCol * 0.82f, Mathf.Clamp01((0.45f - n2) * 1.4f));
                    float bladeWave = Mathf.Sin((u * 42f + n2 * 2.2f) * Mathf.PI * 2f) * Mathf.Sin((v * 14f + n1 * 1.5f) * Mathf.PI * 2f);
                    if (bladeWave > 0.45f && n3 > 0.42f)
                        c = Color.Lerp(c, new Color(0.50f, 0.88f, 0.30f), 0.42f);
                    else if (bladeWave < -0.55f)
                        c = Color.Lerp(c, baseCol * 0.76f, 0.30f);
                }
                else if (mode == 7) // Coastal Sand
                {
                    float ripple = Mathf.Sin((u * 10f + v * 22f + n1 * 2.4f) * Mathf.PI * 2f);
                    float rippleShade = ripple * 0.5f + 0.5f;
                    c = Color.Lerp(accentCol, baseCol, Mathf.SmoothStep(0.15f, 0.85f, rippleShade));
                    float grain = (n3 - 0.5f) * 0.09f;
                    c.r = Mathf.Clamp01(c.r + grain);
                    c.g = Mathf.Clamp01(c.g + grain * 0.9f);
                    c.b = Mathf.Clamp01(c.b + grain * 0.7f);
                }
                else if (mode == 1) // Clapboard Siding
                {
                    int row = y % 16;
                    float shade = (row == 0) ? 0.80f : (row == 1 ? 0.88f : 1.0f - (row / 16f) * 0.05f);
                    c = baseCol * shade;
                    c.a = 1f;
                }
                else if (mode == 2) // Brick Wall
                {
                    int row = y / 16;
                    int by = y % 16;
                    int bx = (x + (row % 2) * 16) % 32;
                    if (by <= 1 || bx <= 1)
                        c = accentCol;
                    else
                        c = Color.Lerp(baseCol, baseCol * 0.86f, ((row * 7 + (x / 32) * 13) % 5) * 0.2f);
                }
                else if (mode == 3) // Roof Shingles
                {
                    int row = y / 16;
                    int sy = y % 16;
                    int sx = (x + (row % 2) * 12) % 24;
                    float edge = (sy <= 1 || sx == 0) ? 0.76f : (0.92f + (sy / 16f) * 0.10f);
                    c = baseCol * edge;
                    c.a = 1f;
                }
                else if (mode == 4) // Smooth Asphalt Road
                {
                    float grain = (n2 - 0.5f) * 0.10f + (n3 - 0.5f) * 0.06f;
                    c = new Color(
                        Mathf.Clamp01(baseCol.r + grain),
                        Mathf.Clamp01(baseCol.g + grain),
                        Mathf.Clamp01(baseCol.b + grain), 1f);
                }
                else if (mode == 5) // Wood Planks / Bark
                {
                    float bark = Mathf.PerlinNoise(u * 18f + 3f, v * 4f + 1f);
                    c = Color.Lerp(baseCol * 0.82f, accentCol, bark);
                }
                else if (mode == 6) // Tropical Water Caustics
                {
                    float w1 = Mathf.Sin((u * 6f + v * 4f + n1 * 1.8f) * Mathf.PI * 2f);
                    float w2 = Mathf.Cos((u * 5f - v * 7f + n2 * 1.6f) * Mathf.PI * 2f);
                    float caustic = Mathf.Pow(Mathf.Clamp01(1f - Mathf.Abs(w1 + w2) * 0.55f), 2.4f);
                    float swell = Mathf.SmoothStep(0.2f, 0.8f, n1);
                    c = Color.Lerp(baseCol * 0.88f, baseCol * 1.05f, swell);
                    c = Color.Lerp(c, accentCol, caustic * 0.42f);
                }

                cols[y * sz + x] = c;
            }
        }
        tex.SetPixels(cols);
        tex.Apply(true);
        return tex;
    }

    private void CreateMaterials()
    {
        grassMat        = CreateMat(new Color(0.28f, 0.66f, 0.19f), 0.12f);
        sandMat         = CreateMat(new Color(0.93f, 0.84f, 0.59f), 0.12f);
        waterMat        = CreateMat(new Color(0.08f, 0.46f, 0.84f), 0.68f);
        poolMat         = CreateMat(new Color(0.18f, 0.84f, 0.98f), 0.92f);
        roadMat         = CreateMat(new Color(0.23f, 0.24f, 0.27f), 0.18f);
        roadStripeMat   = CreateMat(new Color(0.98f, 0.84f, 0.16f), 0.30f);

        // Terrain and ocean UVs span the whole map, so their tiling grows with it to keep the texture pig-sized
        ApplyProceduralTexture(grassMat, MakeFortniteTexture("FN_Grass", new Color(0.25f, 0.64f, 0.17f), new Color(0.42f, 0.78f, 0.24f), 0), new Vector2(64f, 64f) / K);
        ApplyProceduralTexture(sandMat,  MakeFortniteTexture("FN_Sand",  new Color(0.94f, 0.85f, 0.60f), new Color(0.84f, 0.72f, 0.46f), 7), new Vector2(52f, 52f) / K);
        ApplyProceduralTexture(waterMat, MakeFortniteTexture("FN_Water", new Color(0.08f, 0.44f, 0.82f), new Color(0.24f, 0.72f, 0.96f), 6), new Vector2(36f, 36f) / K);
        ApplyProceduralTexture(roadMat,  MakeFortniteTexture("FN_Road",  new Color(0.22f, 0.23f, 0.26f), new Color(0.29f, 0.30f, 0.33f), 4), new Vector2(8f, 8f));

        wallWhiteMat    = CreateMat(new Color(0.95f, 0.95f, 0.93f), 0.15f);
        wallBrickMat    = CreateMat(new Color(0.76f, 0.33f, 0.24f), 0.12f);
        wallTanMat      = CreateMat(new Color(0.88f, 0.78f, 0.63f), 0.15f);
        wallYellowMat   = CreateMat(new Color(0.95f, 0.83f, 0.38f), 0.15f);
        wallBlueMat     = CreateMat(new Color(0.36f, 0.54f, 0.74f), 0.15f);
        wallGreenMat    = CreateMat(new Color(0.40f, 0.64f, 0.44f), 0.15f);

        ApplyProceduralTexture(wallWhiteMat,  MakeFortniteTexture("FN_SidingW", new Color(0.95f, 0.95f, 0.93f), Color.white, 1), new Vector2(3f, 3f));
        ApplyProceduralTexture(wallYellowMat, MakeFortniteTexture("FN_SidingY", new Color(0.95f, 0.83f, 0.38f), Color.white, 1), new Vector2(3f, 3f));
        ApplyProceduralTexture(wallBlueMat,   MakeFortniteTexture("FN_SidingB", new Color(0.36f, 0.54f, 0.74f), Color.white, 1), new Vector2(3f, 3f));
        ApplyProceduralTexture(wallGreenMat,  MakeFortniteTexture("FN_SidingG", new Color(0.40f, 0.64f, 0.44f), Color.white, 1), new Vector2(3f, 3f));
        ApplyProceduralTexture(wallTanMat,    MakeFortniteTexture("FN_SidingT", new Color(0.88f, 0.78f, 0.63f), Color.white, 1), new Vector2(3f, 3f));
        ApplyProceduralTexture(wallBrickMat,  MakeFortniteTexture("FN_Brick",   new Color(0.76f, 0.33f, 0.24f), new Color(0.84f, 0.80f, 0.75f), 2), new Vector2(5f, 3f));

        roofRedMat      = CreateMat(new Color(0.72f, 0.22f, 0.18f), 0.18f);
        roofBlueMat     = CreateMat(new Color(0.20f, 0.36f, 0.60f), 0.18f);
        roofDarkMat     = CreateMat(new Color(0.22f, 0.25f, 0.30f), 0.18f);
        roofGreenMat    = CreateMat(new Color(0.22f, 0.45f, 0.30f), 0.18f);
        chimneyMat      = wallBrickMat;

        ApplyProceduralTexture(roofRedMat,   MakeFortniteTexture("FN_RoofR", new Color(0.72f, 0.22f, 0.18f), Color.black, 3), new Vector2(4f, 4f));
        ApplyProceduralTexture(roofBlueMat,  MakeFortniteTexture("FN_RoofB", new Color(0.20f, 0.36f, 0.60f), Color.black, 3), new Vector2(4f, 4f));
        ApplyProceduralTexture(roofDarkMat,  MakeFortniteTexture("FN_RoofD", new Color(0.22f, 0.25f, 0.30f), Color.black, 3), new Vector2(4f, 4f));
        ApplyProceduralTexture(roofGreenMat, MakeFortniteTexture("FN_RoofG", new Color(0.22f, 0.45f, 0.30f), Color.black, 3), new Vector2(4f, 4f));

        trimWhiteMat    = CreateMat(new Color(0.96f, 0.96f, 0.96f), 0.28f);
        glassMat        = CreateMat(new Color(0.28f, 0.68f, 0.95f, 0.55f), 0.92f, true);
        chestGoldMat    = CreateMat(new Color(1.0f, 0.82f, 0.16f), 0.75f);
        chestWoodMat    = CreateMat(new Color(0.48f, 0.30f, 0.16f), 0.18f);
        floorWoodMat    = CreateMat(new Color(0.62f, 0.44f, 0.26f), 0.25f);
        floorTileMat    = CreateMat(new Color(0.78f, 0.80f, 0.82f), 0.35f);
        ApplyProceduralTexture(floorWoodMat, MakeFortniteTexture("FN_WoodFloor", new Color(0.62f, 0.44f, 0.26f), new Color(0.50f, 0.34f, 0.19f), 5), new Vector2(4f, 4f));

        trunkMat        = CreateMat(new Color(0.44f, 0.28f, 0.15f), 0.10f);
        trunkDarkMat    = CreateMat(new Color(0.32f, 0.20f, 0.11f), 0.10f);
        pineLeafMat     = CreateMat(new Color(0.14f, 0.44f, 0.18f), 0.14f);
        oakLeafMat      = CreateMat(new Color(0.26f, 0.66f, 0.18f), 0.14f);
        oakLeafTopMat   = CreateMat(new Color(0.42f, 0.80f, 0.24f), 0.18f);
        rockMat         = CreateMat(new Color(0.52f, 0.55f, 0.58f), 0.12f);

        ApplyProceduralTexture(trunkMat,      MakeFortniteTexture("FN_Bark1", new Color(0.44f, 0.28f, 0.15f), new Color(0.54f, 0.36f, 0.20f), 5), new Vector2(2f, 4f));
        ApplyProceduralTexture(trunkDarkMat,  MakeFortniteTexture("FN_Bark2", new Color(0.32f, 0.20f, 0.11f), new Color(0.42f, 0.26f, 0.15f), 5), new Vector2(2f, 4f));
        ApplyProceduralTexture(oakLeafMat,    MakeFortniteTexture("FN_LeafO", new Color(0.24f, 0.64f, 0.16f), new Color(0.40f, 0.78f, 0.24f), 0), new Vector2(4f, 4f));
        ApplyProceduralTexture(oakLeafTopMat, MakeFortniteTexture("FN_LeafT", new Color(0.38f, 0.78f, 0.22f), new Color(0.54f, 0.88f, 0.30f), 0), new Vector2(4f, 4f));
        ApplyProceduralTexture(pineLeafMat,   MakeFortniteTexture("FN_LeafP", new Color(0.12f, 0.42f, 0.16f), new Color(0.24f, 0.56f, 0.22f), 0), new Vector2(4f, 4f));

        curbRedMat      = CreateMat(new Color(0.88f, 0.20f, 0.20f), 0.20f);
        curbWhiteMat    = CreateMat(new Color(0.86f, 0.87f, 0.88f), 0.20f);
        flowerYellowMat = CreateMat(new Color(1.0f, 0.90f, 0.12f), 0.25f);
        flowerRedMat    = CreateMat(new Color(0.96f, 0.26f, 0.26f), 0.25f);
        flowerCyanMat   = CreateMat(new Color(0.18f, 0.82f, 0.98f), 0.45f);
    }

    // ======================== SMOOTH SPLINE ROAD NETWORK (MATCHING BLITZ MAP) ========================

    private static Vector2[] SampleCatmullRomChain(Vector2[] ctrlPts, float stepDist = 6f)
    {
        if (ctrlPts == null || ctrlPts.Length < 2) return ctrlPts;
        List<Vector2> outPts = new List<Vector2>();
        for (int i = 0; i < ctrlPts.Length - 1; i++)
        {
            Vector2 p0 = ctrlPts[Mathf.Max(0, i - 1)];
            Vector2 p1 = ctrlPts[i];
            Vector2 p2 = ctrlPts[i + 1];
            Vector2 p3 = ctrlPts[Mathf.Min(ctrlPts.Length - 1, i + 2)];

            float segLen = Vector2.Distance(p1, p2);
            int steps = Mathf.Max(2, Mathf.CeilToInt(segLen / stepDist));
            for (int s = 0; s < steps; s++)
            {
                float t = (float)s / steps;
                float t2 = t * t;
                float t3 = t2 * t;
                Vector2 pt = 0.5f * (
                    (2f * p1) +
                    (-p0 + p2) * t +
                    (2f * p0 - 5f * p1 + 4f * p2 - p3) * t2 +
                    (-p0 + 3f * p1 - 3f * p2 + p3) * t3
                );
                outPts.Add(pt);
            }
        }
        outPts.Add(ctrlPts[ctrlPts.Length - 1]);
        return outPts.ToArray();
    }

    private void InitializeRoadNetworkPolylines()
    {
        EnsureTownLayout();
        roadPolylines.Clear();
        roadGrid = null;
        roadGrades.Clear();
        roadBridgeFlags.Clear();
        bridgeSpans.Clear();

        // 0. Ring road around Tilted Towers
        Vector2[] ring = SampleClosedCatmullRomLoop(new Vector2[]
        {
            new Vector2(-150f, 120f), new Vector2(15f, 160f), new Vector2(230f, 105f), new Vector2(245f, -70f),
            new Vector2(175f, -120f), new Vector2(40f, -290f), new Vector2(-95f, -280f), new Vector2(-150f, -100f)
        }, 5f);
        roadPolylines.Add(ring);
        Vector2 OnRing(Vector2 p) => NearestPointOnPolyline(ring, p);

        // 1-2. Tilted Towers main streets, crossing at the downtown center
        AddRoad(5f, OnRing(new Vector2(15f, 160f)), new Vector2(12f, 60f), tiltedCenter, new Vector2(18f, -185f), OnRing(new Vector2(40f, -290f)));
        AddRoad(5f, OnRing(new Vector2(-150f, -60f)), new Vector2(-75f, -68f), tiltedCenter, new Vector2(110f, -72f), OnRing(new Vector2(245f, -70f)));

        // 3. North to Lone Lodge (bridge over the river), ending on a small loop through the cabin clearing
        Vector2 ll = loneLodgeCenter;
        Vector2[] lodgeLoop = SampleClosedCatmullRomLoop(new Vector2[]
        {
            Town(ll, new Vector2(0f, -22f)), Town(ll, new Vector2(-45f, 10f)), Town(ll, new Vector2(-35f, 55f)),
            Town(ll, new Vector2(0f, 40f)), Town(ll, new Vector2(35f, 55f)), Town(ll, new Vector2(45f, 10f))
        }, 4f);
        roadPolylines.Add(lodgeLoop);
        AddRoad(5f, OnRing(new Vector2(-150f, 120f)), new Vector2(-151f, 200f), new Vector2(-150f, 250f), new Vector2(-150f, 330f),
            Town(ll, new Vector2(0f, -60f)), NearestPointOnPolyline(lodgeLoop, Town(ll, new Vector2(0f, -22f))));

        // 4-5. Pleasant Park: an inner street loop around the park and an outer loop behind the first ring of houses,
        // joined by two cross streets. The road in from the ring (bridge over the river) meets the outer loop's east side.
        Vector2 pp = pleasantCenter;
        Vector2[] ppLoop = SampleClosedCatmullRomLoop(new Vector2[]
        {
            Town(pp, new Vector2(-62f, 58f)), Town(pp, new Vector2(62f, 58f)), Town(pp, new Vector2(74f, 46f)), Town(pp, new Vector2(74f, -46f)),
            Town(pp, new Vector2(62f, -58f)), Town(pp, new Vector2(-62f, -58f)), Town(pp, new Vector2(-74f, -46f)), Town(pp, new Vector2(-74f, 46f))
        }, 4f);
        roadPolylines.Add(ppLoop);
        Vector2[] ppOuter = SampleClosedCatmullRomLoop(new Vector2[]
        {
            Town(pp, new Vector2(-128f, 116f)), Town(pp, new Vector2(128f, 116f)), Town(pp, new Vector2(142f, 102f)), Town(pp, new Vector2(142f, -102f)),
            Town(pp, new Vector2(128f, -116f)), Town(pp, new Vector2(-128f, -116f)), Town(pp, new Vector2(-142f, -102f)), Town(pp, new Vector2(-142f, 102f))
        }, 4f);
        roadPolylines.Add(ppOuter);
        AddRoad(4f, NearestPointOnPolyline(ppLoop, Town(pp, new Vector2(-74f, -36f))), NearestPointOnPolyline(ppOuter, Town(pp, new Vector2(-142f, -36f))));
        AddRoad(4f, NearestPointOnPolyline(ppLoop, Town(pp, new Vector2(74f, 36f))), NearestPointOnPolyline(ppOuter, Town(pp, new Vector2(142f, 36f))));
        AddRoad(5f, OnRing(new Vector2(-150f, 120f)), new Vector2(-200f, 127f), new Vector2(-240f, 132f), new Vector2(-290f, 142f),
            new Vector2(-360f, 175f), Town(pp, new Vector2(190f, 50f)), NearestPointOnPolyline(ppOuter, Town(pp, new Vector2(142f, 46f))));

        // 6. Snobby Shoals: the drive in from the ring ends on a court between the three mansions
        Vector2[] snobbyCourt = SampleClosedCatmullRomLoop(new Vector2[]
        {
            Town(snobbyCenter, new Vector2(-40f, 40f)), Town(snobbyCenter, new Vector2(40f, 70f)), Town(snobbyCenter, new Vector2(60f, 0f)),
            Town(snobbyCenter, new Vector2(0f, -40f)), Town(snobbyCenter, new Vector2(-50f, -10f))
        }, 4f);
        roadPolylines.Add(snobbyCourt);
        AddRoad(5f, OnRing(new Vector2(230f, 105f)), FollowTown(new Vector2(285f, 165f)), FollowTown(new Vector2(333f, 212f)),
            NearestPointOnPolyline(snobbyCourt, Town(snobbyCenter, new Vector2(0f, -40f))));

        // 7. Sandy Sheets resort entrance
        AddRoad(5f, OnRing(new Vector2(245f, -45f)), FollowTown(new Vector2(300f, -45f)), FollowTown(new Vector2(345f, -42f)), Town(sandyCenter, new Vector2(-60f, -9f)));

        // 8-9. Retail Row: Main Street north-south, and a residential street looping west of it. The road in from the
        // ring arrives at the residential street's north side.
        Vector2 rr = retailCenter;
        int retailMain = AddRoad(5f, Town(rr, new Vector2(-27f, 190f)), Town(rr, new Vector2(-27f, 0f)), Town(rr, new Vector2(-27f, -190f)));
        int elm = AddRoad(4f, NearestPointOnPolyline(roadPolylines[retailMain], Town(rr, new Vector2(-27f, 170f))), Town(rr, new Vector2(-180f, 170f)),
            Town(rr, new Vector2(-180f, -110f)), NearestPointOnPolyline(roadPolylines[retailMain], Town(rr, new Vector2(-27f, -110f))));
        AddRoad(5f, OnRing(new Vector2(175f, -120f)), new Vector2(270f, -180f), new Vector2(370f, -248f), Town(rr, new Vector2(-110f, 210f)),
            NearestPointOnPolyline(roadPolylines[elm], Town(rr, new Vector2(-100f, 170f))));

        // 10. Lazy Laps: in from the north between the garages, onto the race track's north straight
        Vector2 lz = lazyCenter;
        Vector2[] track = SampleClosedCatmullRomLoop(new Vector2[]
        {
            Town(lz, new Vector2(-120f, 50f)), Town(lz, new Vector2(60f, 50f)), Town(lz, new Vector2(110f, 20f)), Town(lz, new Vector2(110f, -20f)),
            Town(lz, new Vector2(60f, -50f)), Town(lz, new Vector2(-120f, -50f)), Town(lz, new Vector2(-160f, -20f)), Town(lz, new Vector2(-160f, 20f))
        }, 4f);
        roadPolylines.Add(track);
        AddRoad(5f, OnRing(new Vector2(40f, -290f)), new Vector2(80f, -350f), new Vector2(140f, -398f),
            NearestPointOnPolyline(track, Town(lz, new Vector2(4f, 50f))));

        // 11. Tilted Towers: a block street around downtown (the two main streets above cross in the middle)
        Vector2 tt = tiltedCenter;
        roadPolylines.Add(SampleClosedCatmullRomLoop(new Vector2[]
        {
            Town(tt, new Vector2(-136f, 146f)), Town(tt, new Vector2(136f, 146f)), Town(tt, new Vector2(150f, 132f)), Town(tt, new Vector2(150f, -132f)),
            Town(tt, new Vector2(136f, -146f)), Town(tt, new Vector2(-136f, -146f)), Town(tt, new Vector2(-150f, -132f)), Town(tt, new Vector2(-150f, 132f))
        }, 4f));

        // 12. Dusty Docks: south past the river valley, east-to-west over the river (bridge), along the warehouse row
        int dustyRoad = AddRoad(5f, OnRing(new Vector2(-95f, -280f)), new Vector2(-62f, -340f), new Vector2(-64f, -375f), new Vector2(-80f, -397f), new Vector2(-104f, -402f),
            FollowTown(new Vector2(-150f, -410f)), FollowTown(new Vector2(-205f, -452f)), Town(dustyCenter, new Vector2(10f, 20f)), Town(dustyCenter, new Vector2(-210f, 18f)));

        // 13. West coast road: Pleasant Park's south-west corner down the coast to the west end of the dock road
        AddRoad(5f, NearestPointOnPolyline(ppOuter, Town(pp, new Vector2(-142f, -102f))), Town(pp, new Vector2(-170f, -130f)), new Vector2(-603f, 90f),
            new Vector2(-608f, 10f), new Vector2(-590f, -90f), new Vector2(-550f, -210f), new Vector2(-485f, -325f), new Vector2(-400f, -418f),
            FollowTown(new Vector2(-345f, -455f)), NearestPointOnPolyline(roadPolylines[dustyRoad], Town(dustyCenter, new Vector2(-200f, 18f))));

        // 14. Lil' Loot Lake shore
        AddRoad(5f, OnRing(new Vector2(-150f, -100f)), new Vector2(-190f, -108f), lakeCenter + new Vector2(LAKE_RADIUS + 8f * K, 8f * K));

        BuildRoadDistanceGrid();
        EnsureIslandShape();
        PlanLandmarks();   // road paths are known; terrain flats must be finalized before road heights
        BuildRoadGrades();
    }

    private int AddRoad(float stepDist, params Vector2[] ctrlPts)
    {
        roadPolylines.Add(SampleCatmullRomChain(ctrlPts, stepDist));
        return roadPolylines.Count - 1;
    }

    private static Vector2 NearestPointOnPolyline(Vector2[] poly, Vector2 p)
    {
        Vector2 best = poly[0];
        float bestD = float.MaxValue;
        for (int i = 0; i < poly.Length - 1; i++)
        {
            Vector2 a = poly[i];
            Vector2 ab = poly[i + 1] - a;
            float lenSq = ab.sqrMagnitude;
            float t = lenSq > 0.0001f ? Mathf.Clamp01(Vector2.Dot(p - a, ab) / lenSq) : 0f;
            Vector2 proj = a + ab * t;
            float d = (p - proj).sqrMagnitude;
            if (d < bestD)
            {
                bestD = d;
                best = proj;
            }
        }
        return best;
    }

    // ---- Road surface heights & bridges ----
    // Each road gets a smoothed height profile sampled from the terrain without roads. The terrain is then levelled to
    // that profile under the road (so the road never tilts sideways or clips into hills), and wherever a road crosses
    // the river the profile is held flat at bridge-deck height.
    private const float ROAD_FLAT_HALF_WIDTH = 5.5f;     // road (4.2) + shoulder (0.65) + margin: terrain exactly at road height
    private const float ROAD_BLEND_WIDTH = 12f;          // then blends back to natural terrain
    private const float BRIDGE_MIN_DECK_HEIGHT = 4.0f;   // unscaled; ~1.8 m above the water so pigs can swim underneath
    private const int ROAD_GRADE_SMOOTH_RADIUS = 9;      // vertices each side (~45 units)

    private readonly List<float[]> roadGrades = new List<float[]>();
    private readonly List<bool[]> roadBridgeFlags = new List<bool[]>();

    public struct BridgeSpan
    {
        public Vector2 start;      // unscaled, on land at each end of the deck
        public Vector2 end;
        public float deckHeight;   // unscaled
        public int roadIndex;
    }
    public readonly List<BridgeSpan> bridgeSpans = new List<BridgeSpan>();

    private void BuildRoadGrades()
    {
        roadGrades.Clear();
        roadBridgeFlags.Clear();
        bridgeSpans.Clear();

        for (int r = 0; r < roadPolylines.Count; r++)
        {
            Vector2[] poly = roadPolylines[r];
            int n = poly.Length;
            bool closed = n > 2 && (poly[0] - poly[n - 1]).sqrMagnitude < 0.01f;
            float[] raw = new float[n];
            float[] natural = new float[n];
            bool[] overRiver = new bool[n];
            for (int i = 0; i < n; i++)
            {
                raw[i] = GetNaturalTravelTerrain(poly[i].x, poly[i].y);
                float dRiver = riverGrid.Distance(poly[i], out _);
                natural[i] = raw[i];
                overRiver[i] = (dRiver < (RIVER_HALF_WIDTH + RIVER_BANK_WIDTH * 0.8f) * K && raw[i] < 4f) || raw[i] < 1f;
            }

            // Bridge runs: widen by two vertices (~10 units) onto each bank so the deck covers the bank slopes
            bool[] bridge = new bool[n];
            for (int i = 0; i < n; i++)
            {
                if (!overRiver[i]) continue;
                for (int k = Mathf.Max(0, i - 2); k <= Mathf.Min(n - 1, i + 2); k++) bridge[k] = true;
            }
            List<Vector2Int> runs = new List<Vector2Int>();
            for (int i = 0; i < n; i++)
            {
                if (!bridge[i]) continue;
                int j = i;
                while (j + 1 < n && bridge[j + 1]) j++;
                runs.Add(new Vector2Int(i, j));
                i = j;
            }
            float[] deckOfRun = new float[runs.Count];
            for (int k = 0; k < runs.Count; k++)
            {
                // Deck sits level between the two banks (never lower than the swim-under clearance)
                int a = runs[k].x, b = runs[k].y;
                float bankA = a > 0 ? raw[a - 1] : raw[a];
                float bankB = b < n - 1 ? raw[b + 1] : raw[b];
                float deck = Mathf.Max(BRIDGE_MIN_DECK_HEIGHT, (bankA + bankB) * 0.5f);
                deckOfRun[k] = deck;
                Vector2 bankStart = poly[a], bankEnd = poly[b];
                for (int i = a; i <= b; i++)
                {
                    raw[i] = deck;
                    // Decks and bot bridge routes are straight bank-to-bank crossings.
                    poly[i] = Vector2.Lerp(bankStart, bankEnd, (float)(i - a) / Mathf.Max(1, b - a));
                }
            }

            // Triangle-weighted moving average along the road (wrapping around closed loops)
            float[] grade = new float[n];
            for (int i = 0; i < n; i++)
            {
                float sum = 0f, wSum = 0f;
                for (int j = -ROAD_GRADE_SMOOTH_RADIUS; j <= ROAD_GRADE_SMOOTH_RADIUS; j++)
                {
                    int k = i + j;
                    if (closed) k = ((k % (n - 1)) + (n - 1)) % (n - 1);
                    else if (k < 0 || k >= n) continue;
                    float w = ROAD_GRADE_SMOOTH_RADIUS + 1 - Mathf.Abs(j);
                    sum += raw[k] * w;
                    wSum += w;
                }
                grade[i] = sum / wSum;
            }
            if (closed) grade[n - 1] = grade[0];

            // Inside a POI's flat area the road sits on the flat ground, so streets don't ride up on embankments
            for (int i = 0; i < n; i++)
            {
                if (bridge[i]) continue;
                grade[i] = Mathf.Lerp(grade[i], natural[i], Mathf.Max(GetPoiFlatWeight(poly[i]), IsTravelCountryside(poly[i], 12f) ? 0f : 1f));
            }

            for (int k = 0; k < runs.Count; k++)
            {
                for (int i = runs[k].x; i <= runs[k].y; i++) grade[i] = deckOfRun[k];
                // Ease the approaches onto the level deck
                const int ramp = 6;
                for (int d = 1; d <= ramp; d++)
                {
                    float w = 1f - (float)d / (ramp + 1);
                    if (runs[k].x - d >= 0) grade[runs[k].x - d] = Mathf.Lerp(grade[runs[k].x - d], deckOfRun[k], w);
                    if (runs[k].y + d < n) grade[runs[k].y + d] = Mathf.Lerp(grade[runs[k].y + d], deckOfRun[k], w);
                }
                bridgeSpans.Add(new BridgeSpan { start = poly[runs[k].x], end = poly[runs[k].y], deckHeight = deckOfRun[k], roadIndex = r });
            }

            roadGrades.Add(grade);
            roadBridgeFlags.Add(bridge);
        }

        // Junctions: a road that ends on another road takes that road's height at the joint, easing in over ~40 units
        for (int r = 0; r < roadPolylines.Count; r++)
        {
            Vector2[] poly = roadPolylines[r];
            int n = poly.Length;
            if (n > 2 && (poly[0] - poly[n - 1]).sqrMagnitude < 0.01f) continue;
            for (int end = 0; end < 2; end++)
            {
                int idx = end == 0 ? 0 : n - 1;
                if (!TryGetRoadGradeAt(poly[idx], r, 1.0f, out float jointGrade)) continue;
                float delta = jointGrade - roadGrades[r][idx];
                const int taper = 8;
                for (int k = 0; k <= taper && k < n; k++)
                {
                    int i = end == 0 ? k : n - 1 - k;
                    if (roadBridgeFlags[r][i]) break;
                    roadGrades[r][i] += delta * (1f - (float)k / (taper + 1));
                }
            }
        }
    }

    /// <summary>1 inside a POI's flat building area, easing to 0 across its blend band.</summary>
    private float GetPoiFlatWeight(Vector2 p)
    {
        float best = 0f;
        for (int i = 0; i < poiFlatZones.Length; i++)
        {
            TerrainFlatZone zone = poiFlatZones[i];
            float d = Vector2.Distance(p, zone.center);
            if (d >= zone.flatRadius + zone.blend) continue;
            best = Mathf.Max(best, 1f - Mathf.SmoothStep(0f, 1f, (d - zone.flatRadius) / zone.blend));
        }
        return best;
    }

    /// <summary>Road height at the nearest point of any road except excludeRoad, if one passes within maxDist.</summary>
    private bool TryGetRoadGradeAt(Vector2 p, int excludeRoad, float maxDist, out float grade)
    {
        grade = 0f;
        float bestD = maxDist;
        bool found = false;
        for (int r = 0; r < roadPolylines.Count; r++)
        {
            if (r == excludeRoad || r >= roadGrades.Count) continue;
            Vector2[] poly = roadPolylines[r];
            for (int i = 0; i < poly.Length - 1; i++)
            {
                Vector2 a = poly[i];
                Vector2 ab = poly[i + 1] - a;
                float lenSq = ab.sqrMagnitude;
                float t = lenSq > 0.0001f ? Mathf.Clamp01(Vector2.Dot(p - a, ab) / lenSq) : 0f;
                float d = Vector2.Distance(p, a + ab * t);
                if (d < bestD)
                {
                    bestD = d;
                    grade = Mathf.Lerp(roadGrades[r][i], roadGrades[r][i + 1], t);
                    found = true;
                }
            }
        }
        return found;
    }

    /// <summary>Unscaled road surface height at the nearest road point, with the distance to it.</summary>
    private float GetNearestRoadGrade(Vector2 p, out float dist, out bool onBridge)
    {
        dist = roadGrid.Nearest(p, out int r, out int i, out float t);
        onBridge = false;
        if (r < 0) return 0f;
        float[] g = roadGrades[r];
        onBridge = roadBridgeFlags[r][i] && roadBridgeFlags[r][i + 1];
        return Mathf.Lerp(g[i], g[i + 1], t);
    }

    /// <summary>
    /// For bots: if a bridge near fromWorld leads toward targetWorld, returns its two ends (world space, on the deck).
    /// </summary>
    public bool TryGetBridgeRoute(Vector3 fromWorld, Vector3 targetWorld, float maxApproachWorld, out Vector3 nearEnd, out Vector3 farEnd)
    {
        nearEnd = farEnd = Vector3.zero;
        float bestScore = float.MaxValue;
        Vector2 from = new Vector2(fromWorld.x, fromWorld.z);
        Vector2 target = new Vector2(targetWorld.x, targetWorld.z);
        float directDist = Vector2.Distance(from, target);
        for (int b = 0; b < bridgeSpans.Count; b++)
        {
            BridgeSpan span = bridgeSpans[b];
            for (int dir = 0; dir < 2; dir++)
            {
                Vector2 near = (dir == 0 ? span.start : span.end) * mapScale;
                Vector2 far = (dir == 0 ? span.end : span.start) * mapScale;
                float approach = Vector2.Distance(from, near);
                float remaining = Vector2.Distance(far, target);
                if (approach > maxApproachWorld || remaining > directDist - 2f) continue;
                float score = approach + remaining;
                if (score < bestScore)
                {
                    bestScore = score;
                    float y = span.deckHeight * propScale + 0.1f;
                    nearEnd = new Vector3(near.x, y, near.y);
                    farEnd = new Vector3(far.x, y, far.y);
                }
            }
        }
        return bestScore < float.MaxValue;
    }

    // ---- Segment distance lookup grid (roads, coastline, river) ----
    // Height queries run for every terrain vertex, mini-map pixel, scatter attempt and every runtime GetWorldHeight call.
    // Each grid cell stores only the segments that could be the nearest one for some point in that cell, in the original
    // (polyline, segment) order, so every answer is exactly what a full scan of all segments returns.
    private static float DistanceToSegment(Vector2 p, Vector2 a, Vector2 b)
    {
        Vector2 ab = b - a;
        float lenSq = ab.sqrMagnitude;
        float t = lenSq > 0.0001f ? Mathf.Clamp01(Vector2.Dot(p - a, ab) / lenSq) : 0f;
        Vector2 proj = a + ab * t;
        return Vector2.Distance(p, proj);
    }

    private sealed class SegmentDistanceGrid
    {
        private readonly Vector2[] segA;
        private readonly Vector2[] segB;
        private readonly int[] segOwner;
        private readonly int[] segLocal;     // segment index within its own polyline
        private readonly int segCount;
        private readonly int[][] cells;
        private readonly int[][] rowBands;   // closed loops only: segments overlapping each horizontal band, for point-in-polygon
        private readonly int gridW, gridH;
        private readonly Vector2 origin;
        private readonly float cellSize;

        public int SegmentCount => segCount;

        public SegmentDistanceGrid(List<Vector2[]> polylines, Vector2 origin, Vector2 size, float cellSize, int blockCells, bool buildInsideTest)
        {
            this.origin = origin;
            this.cellSize = cellSize;

            int segTotal = 0;
            for (int r = 0; r < polylines.Count; r++)
            {
                if (polylines[r] != null) segTotal += Mathf.Max(0, polylines[r].Length - 1);
            }

            segA = new Vector2[segTotal];
            segB = new Vector2[segTotal];
            segOwner = new int[segTotal];
            segLocal = new int[segTotal];
            for (int r = 0; r < polylines.Count; r++)
            {
                Vector2[] poly = polylines[r];
                if (poly == null) continue;
                for (int i = 0; i < poly.Length - 1; i++)
                {
                    segA[segCount] = poly[i];
                    segB[segCount] = poly[i + 1];
                    segOwner[segCount] = r;
                    segLocal[segCount] = i;
                    segCount++;
                }
            }

            gridW = Mathf.CeilToInt(size.x / cellSize);
            gridH = Mathf.CeilToInt(size.y / cellSize);
            cells = new int[gridW * gridH][];
            if (segCount == 0) return;

            // Any point in a square of half-diagonal h is within h of the square's center, so a segment whose distance
            // to the center exceeds (closest center distance + 2h) can never be the nearest (or tie) for a point inside.
            const float slack = 0.01f;
            float blockSize = cellSize * blockCells;
            float blockSlack = 2f * (blockSize * 0.70710678f) + slack;
            float cellSlack = 2f * (cellSize * 0.70710678f) + slack;
            int blocksW = (gridW + blockCells - 1) / blockCells;
            int blocksH = (gridH + blockCells - 1) / blockCells;

            float[] segDist = new float[segCount];
            List<int> blockCandidates = new List<int>(segCount);
            List<int> cellCandidates = new List<int>(64);

            for (int bz = 0; bz < blocksH; bz++)
            {
                for (int bx = 0; bx < blocksW; bx++)
                {
                    Vector2 blockCenter = origin + new Vector2((bx + 0.5f) * blockSize, (bz + 0.5f) * blockSize);
                    float blockMin = float.MaxValue;
                    for (int s = 0; s < segCount; s++)
                    {
                        segDist[s] = DistanceToSegment(blockCenter, segA[s], segB[s]);
                        if (segDist[s] < blockMin) blockMin = segDist[s];
                    }
                    blockCandidates.Clear();
                    for (int s = 0; s < segCount; s++)
                    {
                        if (segDist[s] <= blockMin + blockSlack) blockCandidates.Add(s);
                    }

                    for (int cz = bz * blockCells; cz < Mathf.Min(gridH, (bz + 1) * blockCells); cz++)
                    {
                        for (int cx = bx * blockCells; cx < Mathf.Min(gridW, (bx + 1) * blockCells); cx++)
                        {
                            Vector2 cellCenter = origin + new Vector2((cx + 0.5f) * cellSize, (cz + 0.5f) * cellSize);
                            float cellMin = float.MaxValue;
                            for (int k = 0; k < blockCandidates.Count; k++)
                            {
                                int s = blockCandidates[k];
                                segDist[s] = DistanceToSegment(cellCenter, segA[s], segB[s]);
                                if (segDist[s] < cellMin) cellMin = segDist[s];
                            }
                            cellCandidates.Clear();
                            for (int k = 0; k < blockCandidates.Count; k++)
                            {
                                int s = blockCandidates[k];
                                if (segDist[s] <= cellMin + cellSlack) cellCandidates.Add(s);
                            }
                            cells[cz * gridW + cx] = cellCandidates.ToArray();
                        }
                    }
                }
            }

            if (buildInsideTest)
            {
                List<int>[] bands = new List<int>[gridH];
                for (int s = 0; s < segCount; s++)
                {
                    int r0 = Mathf.Clamp(Mathf.FloorToInt((Mathf.Min(segA[s].y, segB[s].y) - origin.y) / cellSize), 0, gridH - 1);
                    int r1 = Mathf.Clamp(Mathf.FloorToInt((Mathf.Max(segA[s].y, segB[s].y) - origin.y) / cellSize), 0, gridH - 1);
                    for (int r = r0; r <= r1; r++)
                    {
                        if (bands[r] == null) bands[r] = new List<int>(16);
                        bands[r].Add(s);
                    }
                }
                rowBands = new int[gridH][];
                for (int r = 0; r < gridH; r++) rowBands[r] = bands[r] != null ? bands[r].ToArray() : new int[0];
            }
        }

        public float Distance(Vector2 p, out int ownerIdx)
        {
            return Nearest(p, out ownerIdx, out _, out _);
        }

        /// <summary>Nearest segment: distance, which polyline, which segment within it, and how far along it (0..1).</summary>
        public float Nearest(Vector2 p, out int ownerIdx, out int segInOwner, out float along)
        {
            ownerIdx = -1;
            segInOwner = -1;
            along = 0f;
            float minD = 99999f;
            if (segCount == 0) return minD;
            int best = -1;

            int cx = Mathf.FloorToInt((p.x - origin.x) / cellSize);
            int cz = Mathf.FloorToInt((p.y - origin.y) / cellSize);
            if (cx >= 0 && cx < gridW && cz >= 0 && cz < gridH)
            {
                int[] cell = cells[cz * gridW + cx];
                for (int k = 0; k < cell.Length; k++)
                {
                    int s = cell[k];
                    float d = DistanceToSegment(p, segA[s], segB[s]);
                    if (d < minD)
                    {
                        minD = d;
                        best = s;
                    }
                }
            }
            else
            {
                // Outside the grid: plain scan of every segment
                for (int s = 0; s < segCount; s++)
                {
                    float d = DistanceToSegment(p, segA[s], segB[s]);
                    if (d < minD)
                    {
                        minD = d;
                        best = s;
                    }
                }
            }

            if (best >= 0)
            {
                ownerIdx = segOwner[best];
                segInOwner = segLocal[best];
                Vector2 ab = segB[best] - segA[best];
                float lenSq = ab.sqrMagnitude;
                along = lenSq > 0.0001f ? Mathf.Clamp01(Vector2.Dot(p - segA[best], ab) / lenSq) : 0f;
            }
            return minD;
        }

        /// <summary>Even-odd point-in-polygon test against the closed loops this grid was built from.</summary>
        public bool IsInside(Vector2 p)
        {
            if (rowBands == null) return false;
            int row = Mathf.FloorToInt((p.y - origin.y) / cellSize);
            if (row < 0 || row >= gridH) return false;

            bool inside = false;
            int[] band = rowBands[row];
            for (int k = 0; k < band.Length; k++)
            {
                Vector2 a = segA[band[k]];
                Vector2 b = segB[band[k]];
                if ((a.y > p.y) != (b.y > p.y))
                {
                    float xCross = a.x + (p.y - a.y) * (b.x - a.x) / (b.y - a.y);
                    if (p.x < xCross) inside = !inside;
                }
            }
            return inside;
        }
    }

    private SegmentDistanceGrid roadGrid;
    private int RoadSegmentCount => roadGrid != null ? roadGrid.SegmentCount : 0;

    private void BuildRoadDistanceGrid()
    {
        roadGrid = new SegmentDistanceGrid(roadPolylines, new Vector2(-WORLD_HALF_W, -WORLD_HALF_L),
            new Vector2(WORLD_HALF_W * 2f, WORLD_HALF_L * 2f), 16f, 8, false);
    }

    private float GetDistanceToRoadNetwork(Vector2 p, out int closestRoadIdx)
    {
        if (roadGrid == null)
        {
            if (roadPolylines.Count == 0)
            {
                closestRoadIdx = -1;
                return 99999f;
            }
            BuildRoadDistanceGrid();
        }
        return roadGrid.Distance(p, out closestRoadIdx);
    }

    private bool IsNearRoadIntersection(Vector2 p, int currentRoadIdx)
    {
        for (int r = 0; r < roadPolylines.Count; r++)
        {
            if (r == currentRoadIdx) continue;
            Vector2[] poly = roadPolylines[r];
            for (int i = 0; i < poly.Length - 1; i++)
            {
                Vector2 a = poly[i];
                Vector2 b = poly[i + 1];
                Vector2 ab = b - a;
                float lenSq = ab.sqrMagnitude;
                float t = lenSq > 0.0001f ? Mathf.Clamp01(Vector2.Dot(p - a, ab) / lenSq) : 0f;
                Vector2 proj = a + ab * t;
                if (Vector2.Distance(p, proj) < 7.5f)
                    return true;
            }
        }
        return false;
    }

    // ======================== OCEAN & TERRAIN GENERATION ========================

    private Mesh CreateSubdividedWaterMesh(string meshName, int gridRes, float halfExtent)
    {
        Vector3[] verts = new Vector3[(gridRes + 1) * (gridRes + 1)];
        Vector2[] uvs   = new Vector2[verts.Length];
        int[] tris      = new int[gridRes * gridRes * 6];

        for (int z = 0; z <= gridRes; z++)
        {
            float vz = (float)z / gridRes;
            float pz = Mathf.Lerp(-halfExtent, halfExtent, vz);
            for (int x = 0; x <= gridRes; x++)
            {
                float vx = (float)x / gridRes;
                float px = Mathf.Lerp(-halfExtent, halfExtent, vx);
                int idx = z * (gridRes + 1) + x;
                verts[idx] = new Vector3(px, 0f, pz);
                uvs[idx]   = new Vector2(vx, vz);
            }
        }

        int t = 0;
        for (int z = 0; z < gridRes; z++)
        {
            for (int x = 0; x < gridRes; x++)
            {
                int i0 = z * (gridRes + 1) + x;
                int i1 = i0 + 1;
                int i2 = (z + 1) * (gridRes + 1) + x;
                int i3 = i2 + 1;

                tris[t++] = i0; tris[t++] = i2; tris[t++] = i1;
                tris[t++] = i1; tris[t++] = i2; tris[t++] = i3;
            }
        }

        Mesh m = new Mesh();
        m.name = meshName;
        m.vertices = verts;
        m.uv = uvs;
        m.triangles = tris;
        m.RecalculateNormals();
        m.RecalculateTangents();
        m.RecalculateBounds();
        return m;
    }

    private void GenerateOcean()
    {
        float oceanHalfExtent = 3250f * mapScale;

        GameObject ocean = new GameObject("Ocean_And_Lake_Water");
        ocean.transform.SetParent(mapRoot, false);
        ocean.transform.localPosition = Vector3.zero;

        MeshFilter mf = ocean.AddComponent<MeshFilter>();
        MeshRenderer mr = ocean.AddComponent<MeshRenderer>();
        Mesh waterMesh = UndertideOceanMesh(oceanHalfExtent);
        mf.sharedMesh = waterMesh;
        mr.sharedMaterial = waterMat;
        mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

        BoxCollider waterCol = ocean.AddComponent<BoxCollider>();
        waterCol.size = new Vector3(oceanHalfExtent * 2f, 0.2f, oceanHalfExtent * 2f);
        waterCol.isTrigger = true;

        // Waves only out on the open ocean: flat over the island, the lake, the pond, the river and the shallow shelf
        Vector3[] waterVerts = waterMesh.vertices;
        float[] waveMask = new float[waterVerts.Length];
        for (int i = 0; i < waterVerts.Length; i++)
        {
            float seabed = GetUnscaledTerrainHeight(waterVerts[i].x / mapScale, waterVerts[i].z / mapScale);
            waveMask[i] = Mathf.Clamp01((-seabed - 10f) / 20f);
        }

        OceanWaveAnimator waveAnim = ocean.AddComponent<OceanWaveAnimator>();
        waveAnim.Initialize(waterMesh, null, waterMat, null, propScale, waveMask);
    }

    // Invisible walls at the world edge so nobody can swim or glide off the end of the ocean plane.
    // On the Ignore Raycast layer so ground checks, camera rays and aiming never hit them.
    private void GenerateWorldBoundaryWalls()
    {
        GameObject folder = new GameObject("WorldBoundaryWalls");
        folder.transform.SetParent(mapRoot, false);
        folder.layer = 2;

        float halfW = WORLD_HALF_W * mapScale;
        float halfL = WORLD_HALF_L * mapScale;
        const float thickness = 6f;
        const float bottomY = -40f;
        const float topY = 400f;
        float height = topY - bottomY;
        float centerY = (topY + bottomY) * 0.5f;

        void AddWall(string wallName, Vector3 center, Vector3 size)
        {
            GameObject wall = new GameObject(wallName);
            wall.layer = 2;
            wall.transform.SetParent(folder.transform, false);
            wall.transform.localPosition = center;
            BoxCollider col = wall.AddComponent<BoxCollider>();
            col.size = size;
        }

        AddWall("WorldEdge_North", new Vector3(0f, centerY, halfL + thickness * 0.5f), new Vector3(halfW * 2f + thickness * 2f, height, thickness));
        AddWall("WorldEdge_South", new Vector3(0f, centerY, -halfL - thickness * 0.5f), new Vector3(halfW * 2f + thickness * 2f, height, thickness));
        AddWall("WorldEdge_East", new Vector3(halfW + thickness * 0.5f, centerY, 0f), new Vector3(thickness, height, halfL * 2f));
        AddWall("WorldEdge_West", new Vector3(-halfW - thickness * 0.5f, centerY, 0f), new Vector3(thickness, height, halfL * 2f));
    }

    #region Island shape (Reload layout)

    // Coastline control points (unscaled, clockwise from the north-west), smoothed into a closed Catmull-Rom loop.
    // Features: north bay with the two islets, Snobby peninsula to its east, river inlet between Dusty Docks and Lazy Laps.
    private static readonly Vector2[] COAST_CONTROL_POINTS =
    {
        new Vector2(-640f, 330f), new Vector2(-560f, 420f), new Vector2(-470f, 470f), new Vector2(-370f, 505f),
        new Vector2(-270f, 525f), new Vector2(-170f, 530f), new Vector2(-80f, 515f), new Vector2(-25f, 480f),
        // North bay: west shore, south shore (river source), east shore
        new Vector2(-5f, 420f), new Vector2(-12f, 350f), new Vector2(-2f, 300f),
        new Vector2(45f, 268f), new Vector2(120f, 255f), new Vector2(195f, 260f),
        new Vector2(245f, 290f), new Vector2(258f, 350f), new Vector2(265f, 420f), new Vector2(285f, 480f),
        // Snobby peninsula and the east coast (Sandy Sheets beach)
        new Vector2(340f, 515f), new Vector2(410f, 520f), new Vector2(480f, 485f), new Vector2(540f, 410f),
        new Vector2(565f, 310f), new Vector2(555f, 200f), new Vector2(535f, 90f), new Vector2(525f, -30f),
        // Retail Row bulge and the south coast (Lazy Laps)
        new Vector2(545f, -130f), new Vector2(600f, -215f), new Vector2(655f, -290f), new Vector2(680f, -380f),
        new Vector2(650f, -470f), new Vector2(575f, -530f), new Vector2(470f, -565f), new Vector2(350f, -585f),
        new Vector2(240f, -590f), new Vector2(130f, -580f), new Vector2(30f, -560f),
        // River inlet
        new Vector2(-45f, -525f), new Vector2(-80f, -478f), new Vector2(-100f, -446f), new Vector2(-124f, -468f), new Vector2(-155f, -525f),
        // Dusty Docks coast and the west coast (Pleasant Park)
        new Vector2(-205f, -565f), new Vector2(-300f, -578f), new Vector2(-395f, -548f), new Vector2(-475f, -485f),
        new Vector2(-545f, -395f), new Vector2(-600f, -290f), new Vector2(-640f, -170f), new Vector2(-670f, -40f),
        new Vector2(-695f, 90f), new Vector2(-705f, 200f), new Vector2(-685f, 270f)
    };

    // The river runs from the north bay into Lil' Loot Lake, and from the lake out to the south coast.
    // Both ends start/finish a little way out in open water so the channel connects cleanly.
    private static readonly Vector2[] RIVER_NORTH_POINTS =
    {
        new Vector2(25f, 305f), new Vector2(5f, 284f), new Vector2(-167f, 288f), new Vector2(-230f, 167f),
        new Vector2(-266f, 23f), new Vector2(-288f, -60f)
    };
    private static readonly Vector2[] RIVER_SOUTH_POINTS =
    {
        new Vector2(-285f, -185f), new Vector2(-257f, -248f), new Vector2(-167f, -275f), new Vector2(-104f, -329f),
        new Vector2(-104f, -437f), new Vector2(-102f, -485f)
    };

    public static readonly Vector2 isletNorthCenter = new Vector2(95f, 385f);
    public static readonly Vector2 isletSouthCenter = new Vector2(135f, 315f);
    private const float ISLET_NORTH_RADIUS = 24f;
    private const float ISLET_SOUTH_RADIUS = 17f;

    private const float COAST_NOISE = 20f;            // +-10 units of broad coastline wobble (plus +-3 of fine detail)
    private const float BEACH_WIDTH = 38f;            // land rises from the waterline to the plateau over this distance
    public const float LAKE_RADIUS = 80f;
    // Lil' Loot Lake shore cabins: compass angle (degrees from east, counter-clockwise) and facing. The river enters at
    // ~70 and leaves at ~290 degrees, and the lake road arrives from the east just south of 0.
    private const float LAKE_CABIN_RING = 48f;      // pig-size units past the lake's edge
    private static readonly Vector2[] LAKE_CABINS = { new Vector2(25f, -90f), new Vector2(172f, 90f), new Vector2(212f, 45f) };
    private Vector2 LakeCabinPos(int i)
    {
        float a = LAKE_CABINS[i].x * Mathf.Deg2Rad;
        return lakeCenter + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * (LAKE_RADIUS + LAKE_CABIN_RING * K);
    }
    public const float POND_RADIUS = 35f;
    private const float RIVER_HALF_WIDTH = 3.2f;      // deep channel; the water surface ends up ~11-12 units wide
    private const float RIVER_BANK_WIDTH = 10f;
    private const float RIVER_VALLEY_RADIUS = 45f;    // hills are lowered to a gentle valley floor near the river
    private const float RIVER_VALLEY_FLOOR = 3.5f;

    private struct TerrainFlatZone
    {
        public Vector2 center;
        public float flatRadius;
        public float blend;
        public float height;

        public TerrainFlatZone(Vector2 center, float flatRadius, float blend, float height)
        {
            this.center = center;
            this.flatRadius = flatRadius;
            this.blend = blend;
            this.height = height;
        }
    }

    private SegmentDistanceGrid coastGrid;
    private SegmentDistanceGrid riverGrid;
    private TerrainFlatZone[] poiFlatZones;
    private TerrainFlatZone[] townFlatZones;   // immutable town-only snapshot for landmark slope checks

    /// <summary>Samples a closed loop with SampleCatmullRomChain, padding both ends so the seam gets proper tangents.</summary>
    private static Vector2[] SampleClosedCatmullRomLoop(Vector2[] ctrl, float stepDist)
    {
        int n = ctrl.Length;
        Vector2[] padded = new Vector2[n + 3];
        padded[0] = ctrl[n - 1];
        for (int i = 0; i < n; i++) padded[i + 1] = ctrl[i];
        padded[n + 1] = ctrl[0];
        padded[n + 2] = ctrl[1];

        Vector2[] pts = SampleCatmullRomChain(padded, stepDist);
        // Drop the samples of the first padding segment and of the last one (plus the final appended point),
        // keeping the first sample of the last segment, which is exactly ctrl[0] and closes the loop
        int lead = Mathf.Max(2, Mathf.CeilToInt(Vector2.Distance(padded[0], padded[1]) / stepDist));
        int tail = Mathf.Max(2, Mathf.CeilToInt(Vector2.Distance(padded[n + 1], padded[n + 2]) / stepDist)) + 1;
        Vector2[] loop = new Vector2[pts.Length - lead - tail + 1];
        System.Array.Copy(pts, lead, loop, 0, loop.Length);
        return loop;
    }

    private void EnsureIslandShape()
    {
        EnsureTownLayout();
        if (coastGrid != null) return;

        Vector2 gridOrigin = new Vector2(-WORLD_HALF_W, -WORLD_HALF_L);
        Vector2 gridSize = new Vector2(WORLD_HALF_W * 2f, WORLD_HALF_L * 2f);

        List<Vector2[]> coast = new List<Vector2[]> { SampleClosedCatmullRomLoop(COAST_CONTROL_POINTS, 6f) };
        coastGrid = new SegmentDistanceGrid(coast, gridOrigin, gridSize, 16f, 8, true);

        List<Vector2[]> river = new List<Vector2[]>
        {
            SampleCatmullRomChain(RIVER_NORTH_POINTS, 4f),
            SampleCatmullRomChain(RIVER_SOUTH_POINTS, 4f)
        };
        riverGrid = new SegmentDistanceGrid(river, gridOrigin, gridSize, 16f, 8, false);

        List<TerrainFlatZone> zones = new List<TerrainFlatZone>();
        townFlatZones = zones.ToArray();
        poiFlatZones = townFlatZones;
    }

    /// <summary>Unscaled distance to the coastline: positive on land (main island or islets), negative at sea.</summary>
    public float GetCoastSignedDistance(float x, float z)
    {
        if (Mathf.Abs(x) > WORLD_HALF_W || Mathf.Abs(z) > WORLD_HALF_L) return -100f; // the whole coast lies inside the world
        EnsureIslandShape();
        Vector2 p = new Vector2(x, z);
        float d = coastGrid.Distance(p, out _);
        float s = coastGrid.IsInside(p) ? d : -d;
        s += (Mathf.PerlinNoise((x + 700f) * 0.011f, (z + 300f) * 0.011f) - 0.5f) * COAST_NOISE;
        s += (Mathf.PerlinNoise((x - 260f) * 0.045f, (z + 820f) * 0.045f) - 0.5f) * 6f;

        float isletWobble = (Mathf.PerlinNoise((x + 90f) * 0.05f, (z - 40f) * 0.05f) - 0.5f) * 5f;
        s = Mathf.Max(s, ISLET_NORTH_RADIUS - Vector2.Distance(p, isletNorthCenter) + isletWobble);
        s = Mathf.Max(s, ISLET_SOUTH_RADIUS - Vector2.Distance(p, isletSouthCenter) + isletWobble);
        return s;
    }

    /// <summary>Bowl-shaped basin with a gentle shore (Lil' Loot Lake, the pond).</summary>
    private static float CarveBasin(float height, float dist, float radius, float floorDepth, float k)
    {
        // The basin spreads with the map; the shore slope stays pig-sized (k = map units per pig-size unit)
        if (dist >= radius + 18f * k) return height;
        float bed = Mathf.Lerp(floorDepth, -1f, Mathf.SmoothStep(0f, 1f, (dist - radius * 0.55f) / (radius * 0.45f)));
        float shore = Mathf.SmoothStep(0f, 1f, (dist - (radius - 6f * k)) / (24f * k));
        return Mathf.Min(height, Mathf.Lerp(bed, height, shore));
    }

    /// <summary>River channel below the water surface with sloped banks you can walk out of.</summary>
    private static float CarveRiverChannel(float height, float dRiver)
    {
        if (dRiver >= RIVER_HALF_WIDTH + RIVER_BANK_WIDTH) return height;
        float bed = dRiver < RIVER_HALF_WIDTH
            ? Mathf.Lerp(-5f, -0.6f, (dRiver / RIVER_HALF_WIDTH) * (dRiver / RIVER_HALF_WIDTH))
            : -0.6f;
        float bank = Mathf.SmoothStep(0f, 1f, (dRiver - RIVER_HALF_WIDTH) / RIVER_BANK_WIDTH);
        return Mathf.Min(height, Mathf.Lerp(bed, height, bank));
    }

    /// <summary>
    /// Terrain before roads are levelled in and before the river channel is cut: coastline, beaches, hills, POI flats,
    /// river valley, lake and pond. Road surface heights are sampled from this.
    /// </summary>
    private float GetBaseTerrainHeight(float x, float z, out float dRiver, out float coastDist)
    {
        Vector2 p = new Vector2(x, z);
        coastDist = GetCoastSignedDistance(x, z);

        if (coastDist < 0f)
        {
            // Gentle underwater shelf (wade in / climb out) that drops off into deep ocean
            float t = -coastDist / K;    // the wading shelf is pig-sized
            float seaFloor = t < 14f ? -t * 0.22f : Mathf.Max(-55f, -3.08f - (t - 14f) * 0.6f);
            dRiver = 99999f;
            if (t < 40f)
            {
                dRiver = riverGrid.Distance(p, out _);
                seaFloor = CarveRiverChannel(seaFloor, dRiver / K); // river mouths run out past the beach
            }
            return seaFloor;
        }

        float plateau = Mathf.SmoothStep(0f, 1f, coastDist / (BEACH_WIDTH * K)) * baseIslandHeight;   // beach stays pig-sized
        float hills = Mathf.PerlinNoise((x + 1000f) * 0.0055f, (z + 1000f) * 0.0055f) * hillHeight;
        hills += CountrysideRelief(x, z);
        float height = plateau + hills * Mathf.Clamp01((coastDist - 30f * K) / (40f * K));

        // Flatten terrain at POIs so all buildings and streets sit level
        for (int i = 0; i < poiFlatZones.Length; i++)
        {
            TerrainFlatZone zone = poiFlatZones[i];
            float dz = Vector2.Distance(p, zone.center);
            if (dz >= zone.flatRadius + zone.blend) continue;
            float w = 1f - Mathf.SmoothStep(0f, 1f, (dz - zone.flatRadius) / zone.blend);
            height = Mathf.Lerp(height, zone.height, w);
        }

        // River valley: lower the hills to a gentle floor (the channel itself is cut last)
        dRiver = riverGrid.Distance(p, out _);
        if (dRiver < RIVER_VALLEY_RADIUS)
        {
            float valley = 1f - Mathf.SmoothStep(0f, 1f, (dRiver - 10f) / (RIVER_VALLEY_RADIUS - 10f));
            height = Mathf.Lerp(height, Mathf.Min(height, RIVER_VALLEY_FLOOR), valley);
        }

        // Lil' Loot Lake with its center island, and the pond
        float distToLake = Vector2.Distance(p, lakeCenter);
        height = CarveBasin(height, distToLake, LAKE_RADIUS, -6f, K);
        if (distToLake < 36f * K)
        {
            // Center island (a town size): flat out to 24 units (room for the lake house), shore at ~28
            height = Mathf.Lerp(height, 2.2f, 1f - Mathf.SmoothStep(0f, 1f, (distToLake - 24f * K) / (12f * K)));
        }
        height = CarveBasin(height, Vector2.Distance(p, pondCenter), POND_RADIUS, -4.5f, K);
        return height;
    }

    public float GetUnscaledTerrainHeight(float x, float z)
    {
        if (Mathf.Abs(x) > WORLD_HALF_W || Mathf.Abs(z) > WORLD_HALF_L) return -55f;
        float height = GetNaturalTravelTerrain(x, z);
        if (GetCoastSignedDistance(x, z) < 0f) return height;

        // Level the terrain to the road surface under every road, then blend back to natural terrain beside it
        if (roadGrid != null && roadGrades.Count == roadPolylines.Count)
        {
            float grade = GetNearestRoadGrade(new Vector2(x, z), out float dRoad, out bool onBridge);
            if (!onBridge && dRoad < (ROAD_FLAT_HALF_WIDTH + ROAD_BLEND_WIDTH) * K)
            {
                float w = 1f - Mathf.SmoothStep(0f, 1f, (dRoad - ROAD_FLAT_HALF_WIDTH * K) / (ROAD_BLEND_WIDTH * K));
                height = Mathf.Lerp(height, grade, w);
            }
        }

        // Bridge spans retain the natural channel and district terrain beneath their solid decks.
        return height;
    }

    /// <summary>Walks from start along dir until it reaches the sea; returns the last point on land.</summary>
    private Vector2 FindCoastlineAlong(Vector2 start, Vector2 dir, float maxDist)
    {
        dir.Normalize();
        Vector2 last = start;
        for (float d = 0f; d <= maxDist; d += 1f)
        {
            Vector2 p = start + dir * d;
            if (GetCoastSignedDistance(p.x, p.y) < 0f) return last;
            last = p;
        }
        return last;
    }

    #endregion

    public float GetWorldHeight(float worldX, float worldZ)
    {
        return GetUnscaledTerrainHeight(worldX / mapScale, worldZ / mapScale) * propScale;
    }

    /// <summary>All water is swimmable: only the area past the world edge counts as out of bounds.</summary>
    public bool IsDeepOceanOutOfBounds(Vector3 worldPos)
    {
        float ux = worldPos.x / mapScale;
        float uz = worldPos.z / mapScale;
        return Mathf.Abs(ux) > WORLD_HALF_W || Mathf.Abs(uz) > WORLD_HALF_L;
    }

    /// <summary>True over the sea around the island (not the river, lake or pond). Used to keep bus drops on land and bots out of the sea.</summary>
    public bool IsOverOpenOcean(Vector3 worldPos)
    {
        return GetCoastSignedDistance(worldPos.x / mapScale, worldPos.z / mapScale) < 0f;
    }

    /// <summary>How deep the water is at this spot (0 on dry land).</summary>
    public float GetWaterDepth(float worldX, float worldZ)
    {
        if(IsInsideUndertide(new Vector3(worldX,UndertideFloorY,worldZ)))return 0f;
        return Mathf.Max(0f, WATER_SURFACE_Y - GetWorldHeight(worldX, worldZ));
    }

    public string GetCurrentPOIName(Vector3 worldPos)
    {
        Vector2 pos = new Vector2(worldPos.x / mapScale, worldPos.z / mapScale);
        PoiInfo[] pois = Pois;
        for (int i = 0; i < pois.Length; i++)
        {
            if (Vector2.Distance(pos, pois[i].center) < pois[i].radius) return pois[i].name;
        }

        if (Vector2.Distance(pos, isletNorthCenter) < ISLET_NORTH_RADIUS + 10f ||
            Vector2.Distance(pos, isletSouthCenter) < ISLET_SOUTH_RADIUS + 10f)
            return "The Islets";
        if (GetCoastSignedDistance(pos.x, pos.y) < 0f) return "Ocean";
        return "The Island";
    }

    // The terrain mesh's height grid (unscaled heights), reused by the mini map
    private float[] terrainHeightGrid;
    private int terrainGridRes;

    /// <summary>Bilinear height from the terrain mesh grid: exactly the ground the game renders.</summary>
    private float SampleTerrainGrid(float ux, float uz)
    {
        int res = terrainGridRes;
        float gx = Mathf.Clamp((ux + WORLD_HALF_W) / (WORLD_HALF_W * 2f) * res, 0f, res);
        float gz = Mathf.Clamp((uz + WORLD_HALF_L) / (WORLD_HALF_L * 2f) * res, 0f, res);
        int x0 = Mathf.Min((int)gx, res - 1);
        int z0 = Mathf.Min((int)gz, res - 1);
        float tx = gx - x0, tz = gz - z0;
        int i = z0 * (res + 1) + x0;
        float a = Mathf.Lerp(terrainHeightGrid[i], terrainHeightGrid[i + 1], tx);
        float b = Mathf.Lerp(terrainHeightGrid[i + res + 1], terrainHeightGrid[i + res + 2], tx);
        return Mathf.Lerp(a, b, tz);
    }

    private void GenerateTerrainMesh()
    {
        GameObject terrainObj = new GameObject("IslandTerrain");
        terrainObj.transform.SetParent(mapRoot, false);

        MeshFilter mf = terrainObj.AddComponent<MeshFilter>();
        MeshRenderer mr = terrainObj.AddComponent<MeshRenderer>();
        MeshCollider mc = terrainObj.AddComponent<MeshCollider>();

        int res = terrainResolution;
        float halfW = WORLD_HALF_W;
        float halfL = WORLD_HALF_L;
        System.Diagnostics.Stopwatch phase = System.Diagnostics.Stopwatch.StartNew();

        Vector3[] vertices = new Vector3[(res + 1) * (res + 1)];
        terrainHeightGrid = new float[vertices.Length];
        terrainGridRes = res;
        Vector2[] uvs = new Vector2[vertices.Length];
        List<int> grassTris = new List<int>();
        List<int> sandTris = new List<int>();
        List<int> snowTris = new List<int>();
        List<int> farmTris = new List<int>();
        List<int> ironTris = new List<int>();

        for (int z = 0; z <= res; z++)
        {
            for (int x = 0; x <= res; x++)
            {
                float ux = Mathf.Lerp(-halfW, halfW, (float)x / res);
                float uz = Mathf.Lerp(-halfL, halfL, (float)z / res);
                float uy = GetUnscaledTerrainHeight(ux, uz);

                int idx = z * (res + 1) + x;
                terrainHeightGrid[idx] = uy;
                vertices[idx] = new Vector3(ux * mapScale, uy * propScale, uz * mapScale);
                uvs[idx] = new Vector2((float)x / res, (float)z / res);
            }
        }

        genTimings.Append("(terrain heights ").Append(phase.ElapsedMilliseconds).Append(" ms, ");
        phase.Restart();
        float deepOceanCutoff = -12f * propScale;
        for (int z = 0; z < res; z++)
        {
            for (int x = 0; x < res; x++)
            {
                int i0 = z * (res + 1) + x;
                int i1 = i0 + 1;
                int i2 = (z + 1) * (res + 1) + x;
                int i3 = i2 + 1;

                // The exact shoreline mesh owns this ring, including its narrow river beds.
                // Removing the coarse grid underneath prevents it sealing the river mouths.
                Vector2 rimCell=new Vector2((vertices[i0].x+vertices[i3].x)*.5f,(vertices[i0].z+vertices[i3].z)*.5f);
                float rimRadius=Vector2.Distance(rimCell,new Vector2(lakeCenter.x*mapScale,lakeCenter.y*mapScale));
                if(rimRadius>110.5f && rimRadius<147f)continue;

                if (vertices[i0].y <= deepOceanCutoff && vertices[i1].y <= deepOceanCutoff &&
                    vertices[i2].y <= deepOceanCutoff && vertices[i3].y <= deepOceanCutoff &&
                    !IsInsideUndertide(new Vector3(vertices[i0].x,UndertideFloorY,vertices[i0].z)))
                {
                    continue;
                }

                float avgY = (vertices[i0].y + vertices[i1].y + vertices[i2].y + vertices[i3].y) * 0.25f;
                float cellX = (vertices[i0].x + vertices[i3].x) * 0.5f / mapScale;
                float cellZ = (vertices[i0].z + vertices[i3].z) * 0.5f / mapScale;
                List<int> targetList = IsFrostSnow(cellX, cellZ) ? snowTris : IsMudFarmSoil(cellX, cellZ) ? farmTris : IsOldTownSand(cellX,cellZ) ? sandTris : IsIronhogGround(cellX,cellZ) ? ironTris : (avgY < 3.2f * propScale) ? sandTris : grassTris;

                targetList.Add(i0); targetList.Add(i2); targetList.Add(i1);
                targetList.Add(i1); targetList.Add(i2); targetList.Add(i3);
            }
        }

        Mesh mesh = new Mesh();
        mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
        mesh.vertices = vertices;
        mesh.uv = uvs;
        mesh.subMeshCount = 5;
        mesh.SetTriangles(grassTris, 0);
        mesh.SetTriangles(sandTris, 1);
        mesh.SetTriangles(snowTris, 2);
        mesh.SetTriangles(farmTris, 3);
        mesh.SetTriangles(ironTris, 4);
        mesh.RecalculateNormals();
        mesh.RecalculateTangents();
        mesh.RecalculateBounds();

        mf.sharedMesh = mesh;
        genTimings.Append("terrain mesh ").Append(phase.ElapsedMilliseconds).Append(" ms, ");
        phase.Restart();
        mc.sharedMesh = mesh;   // PhysX cooks the collider here
        genTimings.Append("terrain collider ").Append(phase.ElapsedMilliseconds).Append(" ms) ");
        mr.sharedMaterials = new Material[] { grassMat, sandMat, frostSnowMat, CreateMat(new Color(.42f,.29f,.13f)), CreateMat(new Color(.39f,.41f,.34f)) };
        mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; // matches the old batched terrain (shadow casting off, still receives shadows)
    }

    // ======================== CONTINUOUS TERRAIN-CONFORMING 3D ROAD MESH ========================

    private void GenerateRoads()
    {
        if (roadPolylines.Count == 0) InitializeRoadNetworkPolylines();

        GameObject roadObj = new GameObject("RoadNetwork_ContinuousMesh");
        roadObj.transform.SetParent(mapRoot, false);

        List<Vector3> verts = new List<Vector3>(4096);
        List<Vector2> uvs = new List<Vector2>(4096);
        List<int> roadTris = new List<int>(8192);
        List<int> stripeTris = new List<int>(2048);

        float roadHalfWidth = 4.2f * propScale;
        sampleRoadW = roadHalfWidth * 2f;
        float shoulderWidth = 0.65f * propScale;
        float stripeHalfWidth = 0.16f * propScale;
        // Lift covers small differences on the inside of steep curves, where the terrain under the road edge is
        // levelled to a slightly different point along the road
        float roadLift = 0.2f * propScale;
        float stripeLift = 0.217f * propScale;

        for (int r = 0; r < roadPolylines.Count; r++)
        {
            Vector2[] poly = roadPolylines[r];
            if (poly == null || poly.Length < 2) continue;
            float[] grade = roadGrades[r];
            bool[] bridgeFlags = roadBridgeFlags[r];

            int baseVert = verts.Count;
            float accumDist = 0f;

            for (int i = 0; i < poly.Length; i++)
            {
                Vector2 uPos = poly[i];
                if (i > 0) accumDist += Vector2.Distance(poly[i - 1], uPos);

                Vector2 tangent;
                if (i == 0) tangent = (poly[1] - poly[0]).normalized;
                else if (i == poly.Length - 1) tangent = (poly[i] - poly[i - 1]).normalized;
                else tangent = ((poly[i] - poly[i - 1]).normalized + (poly[i + 1] - poly[i]).normalized).normalized;

                if (tangent.sqrMagnitude < 0.001f) tangent = Vector2.up;
                Vector2 right2D = new Vector2(tangent.y, -tangent.x);

                Vector2 cWorld = uPos * mapScale;
                Vector2 lInner = cWorld - right2D * roadHalfWidth;
                Vector2 rInner = cWorld + right2D * roadHalfWidth;
                Vector2 lOuter = cWorld - right2D * (roadHalfWidth + shoulderWidth);
                Vector2 rOuter = cWorld + right2D * (roadHalfWidth + shoulderWidth);

                // The road follows its own smoothed height profile (the terrain is levelled to it), so the crown is
                // always flat left-to-right and stays level across bridges instead of dipping into the river
                float crownY = grade[i] * propScale + roadLift;
                float lGroundY, rGroundY;
                if (bridgeFlags[i])
                {
                    lGroundY = rGroundY = crownY - roadLift;
                }
                else
                {
                    lGroundY = Mathf.Min(GetWorldHeight(lOuter.x, lOuter.y), crownY - roadLift);
                    rGroundY = Mathf.Min(GetWorldHeight(rOuter.x, rOuter.y), crownY - roadLift);
                }

                // 4 vertices per cross-section: [0]=LeftBevelFoot, [1]=LeftRoadEdge, [2]=RightRoadEdge, [3]=RightBevelFoot
                verts.Add(new Vector3(lOuter.x, lGroundY - 0.04f * propScale, lOuter.y));
                verts.Add(new Vector3(lInner.x, crownY, lInner.y));
                verts.Add(new Vector3(rInner.x, crownY, rInner.y));
                verts.Add(new Vector3(rOuter.x, rGroundY - 0.04f * propScale, rOuter.y));

                float vCoord = accumDist / K * 0.12f;   // along-road texture repeats every pig-sized distance
                uvs.Add(new Vector2(0f, vCoord));
                uvs.Add(new Vector2(0.1f, vCoord));
                uvs.Add(new Vector2(0.9f, vCoord));
                uvs.Add(new Vector2(1f, vCoord));

                if (i < poly.Length - 1)
                {
                    int row0 = baseVert + i * 4;
                    int row1 = row0 + 4;

                    // Left beveled shoulder
                    roadTris.Add(row0 + 0); roadTris.Add(row1 + 0); roadTris.Add(row0 + 1);
                    roadTris.Add(row0 + 1); roadTris.Add(row1 + 0); roadTris.Add(row1 + 1);

                    // Main asphalt road surface
                    roadTris.Add(row0 + 1); roadTris.Add(row1 + 1); roadTris.Add(row0 + 2);
                    roadTris.Add(row0 + 2); roadTris.Add(row1 + 1); roadTris.Add(row1 + 2);

                    // Right beveled shoulder
                    roadTris.Add(row0 + 2); roadTris.Add(row1 + 2); roadTris.Add(row0 + 3);
                    roadTris.Add(row0 + 3); roadTris.Add(row1 + 2); roadTris.Add(row1 + 3);
                }
            }

            // Generate dashed yellow centerlines that automatically pause near road junctions
            for (int i = 0; i < poly.Length - 1; i += 2)
            {
                Vector2 uA = poly[i];
                Vector2 uB = poly[i + 1];
                Vector2 uMid = (uA + uB) * 0.5f;
                if (IsNearRoadIntersection(uMid, r)) continue;

                Vector2 dir = (uB - uA).normalized;
                Vector2 right2D = new Vector2(dir.y, -dir.x);

                Vector2 wA = Vector2.Lerp(uA, uB, 0.15f) * mapScale;
                Vector2 wB = Vector2.Lerp(uA, uB, 0.85f) * mapScale;

                float yA = Mathf.Lerp(grade[i], grade[i + 1], 0.15f) * propScale + stripeLift;
                float yB = Mathf.Lerp(grade[i], grade[i + 1], 0.85f) * propScale + stripeLift;

                int sBase = verts.Count;
                verts.Add(new Vector3(wA.x - right2D.x * stripeHalfWidth, yA, wA.y - right2D.y * stripeHalfWidth));
                verts.Add(new Vector3(wA.x + right2D.x * stripeHalfWidth, yA, wA.y + right2D.y * stripeHalfWidth));
                verts.Add(new Vector3(wB.x - right2D.x * stripeHalfWidth, yB, wB.y - right2D.y * stripeHalfWidth));
                verts.Add(new Vector3(wB.x + right2D.x * stripeHalfWidth, yB, wB.y + right2D.y * stripeHalfWidth));

                uvs.Add(new Vector2(0f, 0f));
                uvs.Add(new Vector2(1f, 0f));
                uvs.Add(new Vector2(0f, 1f));
                uvs.Add(new Vector2(1f, 1f));

                stripeTris.Add(sBase + 0); stripeTris.Add(sBase + 2); stripeTris.Add(sBase + 1);
                stripeTris.Add(sBase + 1); stripeTris.Add(sBase + 2); stripeTris.Add(sBase + 3);
            }
        }

        Mesh roadMesh = new Mesh();
        roadMesh.name = "BlitzContinuousRoadMesh";
        roadMesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
        roadMesh.SetVertices(verts);
        roadMesh.SetUVs(0, uvs);
        roadMesh.subMeshCount = 2;
        roadMesh.SetTriangles(roadTris, 0);
        roadMesh.SetTriangles(stripeTris, 1);
        roadMesh.RecalculateNormals();
        roadMesh.RecalculateBounds();

        MeshFilter mf = roadObj.AddComponent<MeshFilter>();
        mf.sharedMesh = roadMesh;
        MeshRenderer mr = roadObj.AddComponent<MeshRenderer>();
        mr.sharedMaterials = new Material[] { roadMat, roadStripeMat };
        MeshCollider mc = roadObj.AddComponent<MeshCollider>();
        mc.sharedMesh = roadMesh;
    }

    // Flat concrete deck, side rails and end piers wherever a road crosses the river. The road mesh itself runs level
    // across the top (see BuildRoadGrades), so the deck always lines up with its road.
    private void GenerateBridges()
    {
        if (bridgeSpans.Count == 0) return;
        GameObject folder = new GameObject("Bridges");
        folder.transform.SetParent(mapRoot, false);

        for (int b = 0; b < bridgeSpans.Count; b++)
        {
            BridgeSpan span = bridgeSpans[b];
            Vector2 a = span.start * mapScale;
            Vector2 e = span.end * mapScale;
            Vector2 dir = e - a;
            float length = dir.magnitude;
            if (length < 0.5f) continue;
            dir /= length;

            float deckY = span.deckHeight * propScale;
            float deckLength = length + 3f * propScale;
            Vector2 mid = (a + e) * 0.5f;

            GameObject bridge = new GameObject("Bridge_" + b);
            bridge.transform.SetParent(folder.transform, false);
            bridge.transform.localPosition = new Vector3(mid.x, 0f, mid.y);
            bridge.transform.localRotation = Quaternion.LookRotation(new Vector3(dir.x, 0f, dir.y));

            float deckThickness = 0.9f * propScale;
            sampleBridgeW = 11f * propScale;
            CreateBox(bridge.transform, "BridgeDeck", new Vector3(0f, deckY - deckThickness * 0.5f, 0f),
                new Vector3(11f * propScale, deckThickness, deckLength), rockMat);

            float railHeight = 1.6f * propScale;
            for (int side = -1; side <= 1; side += 2)
            {
                CreateBox(bridge.transform, "BridgeRail", new Vector3(side * 5.2f * propScale, deckY + railHeight * 0.5f, 0f),
                    new Vector3(0.35f * propScale, railHeight, deckLength), trimWhiteMat);
            }

            // Piers at each bank, from the riverbed up to the underside of the deck
            float pierBottom = -6f * propScale;
            float pierTop = deckY - deckThickness;
            for (int end = -1; end <= 1; end += 2)
            {
                CreateBox(bridge.transform, "BridgePier", new Vector3(0f, (pierTop + pierBottom) * 0.5f, end * (deckLength * 0.5f - 1.2f * propScale)),
                    new Vector3(9f * propScale, pierTop - pierBottom, 1.4f * propScale), rockMat);
            }
        }
    }

    // ======================== REAL ENTERABLE MULTI-ROOM FORTNITE HOUSES & STORES ========================

    private void RegisterFootprint(Vector2 unscaledPos, Vector2 unscaledSize, float rotY, Material roofMat)
    {
        Color c = new Color(0.75f, 0.76f, 0.78f);
        if (roofMat == roofRedMat) c = new Color(0.76f, 0.30f, 0.25f);
        else if (roofMat == roofBlueMat) c = new Color(0.28f, 0.46f, 0.68f);
        else if (roofMat == roofGreenMat) c = new Color(0.28f, 0.54f, 0.36f);
        else if (roofMat == roofDarkMat) c = new Color(0.36f, 0.40f, 0.45f);

        buildingFootprints.Add(new BuildingFootprint
        {
            center = unscaledPos,
            size = unscaledSize * K,     // callers pass pig-size units
            rotY = rotY,
            roofMapColor = c
        });
    }

    private bool IsInsideAnyBuildingFootprint(Vector2 unscaledPt, float padding = 5f)
    {
        for (int i = 0; i < buildingFootprints.Count; i++)
        {
            BuildingFootprint fp = buildingFootprints[i];
            Vector2 d = unscaledPt - fp.center;
            float rad = fp.rotY * Mathf.Deg2Rad;   // same rotation as the building itself (and the mini-map painter)
            float cos = Mathf.Cos(rad);
            float sin = Mathf.Sin(rad);
            float lx = Mathf.Abs(d.x * cos - d.y * sin);
            float lz = Mathf.Abs(d.x * sin + d.y * cos);
            if (lx < fp.size.x * 0.5f + padding && lz < fp.size.y * 0.5f + padding)
                return true;
        }
        return false;
    }

    private void CreateWallWithDoorway(
        Transform parent,
        Vector3 wallCenter,
        float wallWidth,
        float wallHeight,
        float wallThick,
        float rotY,
        float doorWidth,
        float doorHeight,
        Material wallMat,
        bool addOpenDoorLeaf)
    {
        GameObject wallRoot = new GameObject("DoorWall");
        wallRoot.transform.SetParent(parent, false);
        wallRoot.transform.localPosition = wallCenter;
        wallRoot.transform.localRotation = Quaternion.Euler(0f, rotY, 0f);

        doorwayCount++;
        doorMinW = Mathf.Min(doorMinW, doorWidth);
        doorMinH = Mathf.Min(doorMinH, doorHeight);

        float sideW = Mathf.Max(0.4f * propScale, (wallWidth - doorWidth) * 0.5f);
        float sideOffset = (doorWidth + sideW) * 0.5f;

        // Left & Right wall sections beside doorway
        CreateBox(wallRoot.transform, "Wall_Left", new Vector3(-sideOffset, wallHeight * 0.5f, 0f), new Vector3(sideW, wallHeight, wallThick), wallMat);
        CreateBox(wallRoot.transform, "Wall_Right", new Vector3(sideOffset, wallHeight * 0.5f, 0f), new Vector3(sideW, wallHeight, wallThick), wallMat);

        // Header wall section above doorway
        float headerH = Mathf.Max(0.25f * propScale, wallHeight - doorHeight);
        CreateBox(wallRoot.transform, "Wall_Header", new Vector3(0f, doorHeight + headerH * 0.5f, 0f), new Vector3(doorWidth, headerH, wallThick), wallMat);

        // Crisp white doorframe trim (no collider on thin trim so doorway is 100% snag-free)
        float frameT = 0.14f * propScale;
        GameObject jambL = CreateBox(wallRoot.transform, "DoorJamb_L", new Vector3(-doorWidth * 0.5f, doorHeight * 0.5f, 0f), new Vector3(frameT, doorHeight, wallThick * 1.18f), trimWhiteMat);
        RemoveDecorCollider(jambL);
        GameObject jambR = CreateBox(wallRoot.transform, "DoorJamb_R", new Vector3(doorWidth * 0.5f, doorHeight * 0.5f, 0f), new Vector3(frameT, doorHeight, wallThick * 1.18f), trimWhiteMat);
        RemoveDecorCollider(jambR);
        GameObject lintel = CreateBox(wallRoot.transform, "DoorLintel", new Vector3(0f, doorHeight, 0f), new Vector3(doorWidth + frameT * 2f, frameT, wallThick * 1.18f), trimWhiteMat);
        RemoveDecorCollider(lintel);

        if (addOpenDoorLeaf)
        {
            // Swung-open wooden door leaf inside the house so players clearly see the house is open and enterable
            GameObject doorPivot = new GameObject("OpenDoorPivot");
            doorPivot.transform.SetParent(wallRoot.transform, false);
            doorPivot.transform.localPosition = new Vector3(-doorWidth * 0.48f, 0f, -wallThick * 0.5f);
            doorPivot.transform.localRotation = Quaternion.Euler(0f, 102f, 0f);
            GameObject doorPanel = CreateBox(doorPivot.transform, "DoorLeaf", new Vector3(doorWidth * 0.42f, doorHeight * 0.48f, 0f), new Vector3(doorWidth * 0.84f, doorHeight * 0.95f, 0.12f * propScale), trunkMat);
            RemoveDecorCollider(doorPanel);
        }
    }

    // Pig-sized windows, in world meters. The pig is 1.36 m wide and 1.84 m tall (plus 0.06 m controller skin each side);
    // a default jump peaks at 1.77 m (1.46 m for the least agile pig), so the sill clears easily. The sill stays above
    // 0.9 m, the height of the bots' walk-through check, so bots never plan a route through a window.
    private const float MIN_STORY_HEIGHT = 3.6f;   // clear height of every story
    private const float WINDOW_W = 1.8f;
    private const float WINDOW_H = 2.3f;
    private const float WINDOW_SILL = 0.95f;
    private const float WINDOW_MIN_HEADER = 0.25f;
    private const float WINDOW_MIN_PIER = 0.6f;    // solid wall between two windows, and between a window and a corner

    /// <summary>
    /// Window bays along a wall: one window per ~12 units of wall, up to 4, and only as many as fit with solid wall
    /// between them and at the corners (0 = solid wall).
    /// </summary>
    private int WindowBayCount(float wallWidth)
    {
        int bays = Mathf.Clamp(Mathf.RoundToInt(wallWidth / (12f * propScale)), 1, 4);
        // Corner piers are half a bay's spare wall, and the crossing wall covers wallT of it
        float minBay = WINDOW_W + 2f * (WINDOW_MIN_PIER + 0.32f * propScale);
        while (bays > 0 && wallWidth / bays < minBay) bays--;
        return bays;
    }

    private void CreateWallWithWindowCutout(
        Transform parent,
        Vector3 wallCenter,
        float wallWidth,
        float wallHeight,
        float wallThick,
        float rotY,
        Material wallMat)
    {
        GameObject wallRoot = new GameObject("WindowWall");
        wallRoot.transform.SetParent(parent, false);
        wallRoot.transform.localPosition = wallCenter;
        wallRoot.transform.localRotation = Quaternion.Euler(0f, rotY, 0f);

        CreatePigSizedWindows(wallRoot.transform, wallWidth, wallHeight, wallThick, wallMat);
    }

    /// <summary>
    /// A wall with pig-sized window openings, one centered in each equal bay: a full-width strip below the windows, a
    /// full-width strip above them and piers between (fewer pieces and colliders than a separate frame per window).
    /// </summary>
    private void CreatePigSizedWindows(Transform wallRoot, float wallWidth, float wallHeight, float wallThick, Material wallMat)
    {
        int bays = WindowBayCount(wallWidth);
        float sillH = WINDOW_SILL;
        float winH = Mathf.Min(WINDOW_H, wallHeight - sillH - WINDOW_MIN_HEADER);
        if (bays == 0 || winH < 1.0f)
        {
            CreateBox(wallRoot, "Wall_Solid", new Vector3(0f, wallHeight * 0.5f, 0f), new Vector3(wallWidth, wallHeight, wallThick), wallMat);
            return;
        }

        float bayW = wallWidth / bays;
        float winW = WINDOW_W;
        float topY = sillH + winH;
        RecordWindows(bays, winW, winH, sillH);

        CreateBox(wallRoot, "WindowSillWall", new Vector3(0f, sillH * 0.5f, 0f), new Vector3(wallWidth, sillH, wallThick), wallMat);
        CreateBox(wallRoot, "WindowHeaderWall", new Vector3(0f, (topY + wallHeight) * 0.5f, 0f), new Vector3(wallWidth, wallHeight - topY, wallThick), wallMat);

        // Piers: from the left corner to the first window, between windows, and from the last window to the right corner
        float pierStart = -wallWidth * 0.5f;
        for (int b = 0; b <= bays; b++)
        {
            float pierEnd = b < bays ? -wallWidth * 0.5f + bayW * (b + 0.5f) - winW * 0.5f : wallWidth * 0.5f;
            CreateBox(wallRoot, "Pier", new Vector3((pierStart + pierEnd) * 0.5f, sillH + winH * 0.5f, 0f), new Vector3(pierEnd - pierStart, winH, wallThick), wallMat);
            pierStart = pierEnd + winW;
        }

        // White sill & top frame trim (no collider so pigs can jump and shoot through)
        float trimT = 0.14f * propScale;
        for (int b = 0; b < bays; b++)
        {
            float cx = -wallWidth * 0.5f + bayW * (b + 0.5f);
            GameObject sillTrim = CreateBox(wallRoot, "WinSillTrim", new Vector3(cx, sillH, 0f), new Vector3(winW + trimT * 2f, trimT, wallThick * 1.25f), trimWhiteMat);
            RemoveDecorCollider(sillTrim);
            GameObject topTrim = CreateBox(wallRoot, "WinTopTrim", new Vector3(cx, topY, 0f), new Vector3(winW + trimT * 2f, trimT, wallThick * 1.25f), trimWhiteMat);
            RemoveDecorCollider(topTrim);
        }
    }

    private void CreatePitchedGableRoof(
        Transform parent,
        float width,
        float wallHeight,
        float length,
        Material roofMat,
        Material gableWallMat,
        bool hasChimney)
    {
        GameObject roofRoot = new GameObject("PitchedRoof");
        roofRoot.transform.SetParent(parent, false);
        roofRoot.transform.localPosition = new Vector3(0f, wallHeight, 0f);

        float overhang = 0.65f * propScale;
        float halfSpan = width * 0.5f + overhang;
        float ridgeH = Mathf.Clamp(width * 0.26f, 1.3f * propScale, 2.8f * propScale * BUILDING_SCALE);
        float slopeLen = Mathf.Sqrt(halfSpan * halfSpan + ridgeH * ridgeH);
        float slopeAngle = Mathf.Atan2(ridgeH, halfSpan) * Mathf.Rad2Deg;
        float roofLen = length + overhang * 2f;
        float panelThick = 0.24f * propScale;

        // Left & Right pitched roof slope panels (raised slightly so roof underside sits cleanly above gable triangles)
        float slopeCenterY = ridgeH * 0.5f + panelThick * 0.45f;
        GameObject leftSlope = CreateBox(
            roofRoot.transform,
            "RoofSlope_L",
            new Vector3(-halfSpan * 0.5f, slopeCenterY, 0f),
            new Vector3(slopeLen + 0.08f * propScale, panelThick, roofLen),
            roofMat);
        leftSlope.transform.localRotation = Quaternion.Euler(0f, 0f, slopeAngle);

        GameObject rightSlope = CreateBox(
            roofRoot.transform,
            "RoofSlope_R",
            new Vector3(halfSpan * 0.5f, slopeCenterY, 0f),
            new Vector3(slopeLen + 0.08f * propScale, panelThick, roofLen),
            roofMat);
        rightSlope.transform.localRotation = Quaternion.Euler(0f, 0f, -slopeAngle);

        // Ridge cap beam
        CreateBox(roofRoot.transform, "RidgeCap", new Vector3(0f, ridgeH + panelThick * 0.55f, 0f), new Vector3(0.42f * propScale, 0.28f * propScale, roofLen + 0.04f * propScale), trimWhiteMat);

        // True triangular prism gable walls on front & back ends (no stepped cube corners poking through the slanted roof!)
        float gableW = width - 0.06f * propScale;
        float gableApexY = ridgeH * (1f - (0.04f * propScale / Mathf.Max(0.1f, halfSpan))) - 0.04f * propScale;
        float gableThick = 0.28f * propScale;
        CreateTriangularGablePrism(roofRoot.transform, "GableTriangle_Front", new Vector3(0f, 0f, length * 0.5f - gableThick * 0.5f), gableW, Mathf.Max(0.2f, gableApexY), gableThick, gableWallMat);
        CreateTriangularGablePrism(roofRoot.transform, "GableTriangle_Back", new Vector3(0f, 0f, -length * 0.5f + gableThick * 0.5f), gableW, Mathf.Max(0.2f, gableApexY), gableThick, gableWallMat);

        if (hasChimney)
        {
            CreateBox(
                roofRoot.transform,
                "BrickChimney",
                new Vector3(width * 0.28f, ridgeH * 0.78f, -length * 0.22f),
                new Vector3(0.95f * propScale, ridgeH * 1.42f, 0.95f * propScale),
                chimneyMat);
        }
    }

    private void CreateTriangularGablePrism(Transform parent, string name, Vector3 localPos, float baseWidth, float height, float depth, Material mat)
    {
        GameObject obj = new GameObject(name);
        obj.transform.SetParent(parent, false);
        obj.transform.localPosition = localPos;

        float hw = baseWidth * 0.5f;
        float hd = depth * 0.5f;

        Vector3 fl = new Vector3(-hw, 0f,  hd);
        Vector3 fr = new Vector3( hw, 0f,  hd);
        Vector3 ft = new Vector3( 0f, height,  hd);
        Vector3 bl = new Vector3(-hw, 0f, -hd);
        Vector3 br = new Vector3( hw, 0f, -hd);
        Vector3 bt = new Vector3( 0f, height, -hd);

        Vector3[] verts = new Vector3[]
        {
            // Front face (+Z)
            fl, ft, fr,
            // Back face (-Z)
            br, bt, bl,
            // Left slope (-X/+Y)
            bl, bt, ft, fl,
            // Right slope (+X/+Y)
            fr, ft, bt, br
        };

        Vector2[] uvs = new Vector2[]
        {
            new Vector2(0f, 0f), new Vector2(0.5f, 1f), new Vector2(1f, 0f),
            new Vector2(0f, 0f), new Vector2(0.5f, 1f), new Vector2(1f, 0f),
            new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(1f, 0f),
            new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(1f, 0f)
        };

        int[] tris = new int[]
        {
            0, 1, 2,
            3, 4, 5,
            6, 7, 8, 6, 8, 9,
            10, 11, 12, 10, 12, 13
        };

        Mesh m = new Mesh { name = name + "_Mesh" };
        m.vertices = verts;
        m.uv = uvs;
        m.triangles = tris;
        m.RecalculateNormals();
        m.RecalculateBounds();

        MeshFilter mf = obj.AddComponent<MeshFilter>();
        mf.sharedMesh = m;
        MeshRenderer mr = obj.AddComponent<MeshRenderer>();
        mr.sharedMaterial = mat;
    }

    /// <summary>
    /// Dimensions shared by every story of one building, in the building's local space (world units, +Z = front).
    /// Story k's ramp up to story k+1 runs from the back toward the front along the +X wall for even k and the -X wall
    /// for odd k, so ramps on consecutive stories never overlap.
    /// </summary>
    private struct BuildingFrame
    {
        public float w, l, h, wallT, floorH, slabT;
        public int stories;
        public bool roofAccess;
        public float rampW, rampAngle, rampRun;
        public float zBottom, zTop;    // a ramp's foot and top along Z
        public float laneInner;        // |x| of a ramp's inner edge
        public float holeInner;        // |x| of the inner edge of the floor opening above a ramp (railing line)
        public float zSplit;           // cross wall between the front and back rooms

        public float StoryY(int k) => floorH + k * (h + slabT);     // top of story k's floor
        public bool HasRampUp(int k) => k >= 0 && k < stories - (roofAccess ? 0 : 1);
        public static float RampSide(int k) => (k % 2 == 0) ? 1f : -1f;
    }

    private BuildingFrame MakeBuildingFrame(float w, float l, float h, int stories, bool roofAccess = false)
    {
        BuildingFrame f = new BuildingFrame
        {
            w = w, l = l, h = h, stories = stories, roofAccess = roofAccess,
            wallT = 0.32f * propScale,
            floorH = 0.18f * propScale,
            slabT = 0.3f * propScale
        };

        float rise = f.h + f.slabT;
        f.rampW = Mathf.Clamp(w * 0.2f, 2.3f, 3.2f);   // world units: wide enough for a pig (0.68 m radius) with room to spare
        const float backGap = 1.2f;                      // walk-around space behind the ramp's foot
        const float frontClear = 2.4f;                   // open floor between the ramp's top and the front wall
        float maxRun = l - f.wallT * 2f - backGap - frontClear;
        f.rampAngle = Mathf.Clamp(Mathf.Atan2(rise, maxRun) * Mathf.Rad2Deg, 30f, 40f);
        f.rampRun = rise / Mathf.Tan(f.rampAngle * Mathf.Deg2Rad);
        f.zBottom = -l * 0.5f + f.wallT + backGap;
        f.zTop = f.zBottom + f.rampRun;
        f.laneInner = w * 0.5f - f.wallT - 0.05f * propScale - f.rampW;
        f.holeInner = f.laneInner - 0.1f * propScale;

        // Put the cross wall on a window-bay boundary of the side walls so it never cuts through a window
        int bays = WindowBayCount(l);
        f.zSplit = -0.12f * l;
        if (bays >= 2)
        {
            float best = float.MaxValue;
            for (int j = 1; j < bays; j++)
            {
                float z = -l * 0.5f + l * j / bays;
                if (Mathf.Abs(z + 0.1f * l) < Mathf.Abs(best + 0.1f * l)) best = z;
            }
            f.zSplit = best;
        }
        return f;
    }

    private void CreateFortniteHouse(
        Vector2 unscaledPos,
        Vector2 size,
        float height,
        float rotY,
        Material wallMat,
        Material roofMat,
        string label = "FortniteHouse",
        bool hasPorch = true,
        bool hasChimney = true,
        int stories = 2,
        int maxChests = 99,
        bool roofAccess = false,
        int chestEveryNStories = 1,
        bool roofChest = false,
        bool clockTower = false,
        float minimumFootprintScale = 1f,
        bool roofOnlyLoot = false,
        float? baseWorldY = null,
        bool openPlan = false,
        bool sideEntrance = false)
    {
        // Built at BUILDING_SCALE x the listed footprint so there's room for real rooms. stories counts every floor
        // (1 = no upstairs). maxChests caps all loot. Default parameters preserve the existing chest order;
        // towers can select sparse indoor floors and append a chest on an accessible flat roof.
        stories = Mathf.Max(1, stories);
        roofAccess = roofAccess && !hasPorch;   // pitched roofs keep their existing behavior
        chestEveryNStories = Mathf.Max(1, chestEveryNStories);
        // Compact single-story sheds/cabins can opt in to smaller minima; multi-story ramps keep the proven footprint.
        float minScale = stories > 1 ? 1f : Mathf.Clamp(minimumFootprintScale, 0.5f, 1f);
        Vector2 footprint = new Vector2(Mathf.Max(14f * minScale, size.x), Mathf.Max(13f * minScale, size.y)) * BUILDING_SCALE;
        RegisterFootprint(unscaledPos, footprint, rotY, roofMat);

        float wx = unscaledPos.x * mapScale;
        float wz = unscaledPos.y * mapScale;
        float wy = baseWorldY ?? GetWorldHeight(wx, wz);

        GameObject houseRoot = new GameObject(label);
        houseRoot.transform.SetParent(mapRoot, false);
        houseRoot.transform.localPosition = new Vector3(wx, wy, wz);
        houseRoot.transform.localRotation = Quaternion.Euler(0f, rotY, 0f);
        Transform root = houseRoot.transform;

        float storyH = Mathf.Max(MIN_STORY_HEIGHT, (height + 0.8f) * propScale);
        BuildingFrame f = MakeBuildingFrame(footprint.x * propScale, footprint.y * propScale, storyH, stories, roofAccess);
        float w = f.w, l = f.l, h = f.h, wallT = f.wallT, floorH = f.floorH;
        Material floorMat = hasPorch ? floorWoodMat : floorTileMat;
        // Accessible roof is the next floor's walking surface; its slab underside meets the top-story walls.
        float roofY = roofAccess ? f.StoryY(stories) : f.StoryY(stories - 1) + h;

        // 1. Ground floor, ramps and the upper floor slabs (with an opening above each ramp)
        CreateBox(root, hasPorch ? "InteriorFloor" : "StoreFloor", new Vector3(0f, floorH * 0.5f, 0f), new Vector3(w, floorH, l), floorMat);
        for (int k = 0; k < stories; k++)
        {
            if (f.HasRampUp(k)) CreateBuildingRamp(root, f, k);
            if (k > 0) CreateUpperFloorSlab(root, f, k, floorMat);
        }

        // 2. Ground floor front & back walls with doorways (porch houses get a swung-open front door)
        float doorH;
        float backDoorW;
        if (hasPorch)
        {
            // Doors fit a pig (1.36 m wide, 1.84 m tall) comfortably: at least 2.0 x 2.4 m
            float frontDoorW = Mathf.Clamp(w * 0.28f, 2.0f, 2.35f);
            if (sampleDoorW == 0f) { sampleDoorW = frontDoorW; sampleStoryH = h; sampleRampW = f.rampW; sampleRampAngle = f.rampAngle; }
            doorH = Mathf.Clamp(h * 0.68f, 2.4f, 2.45f);
            backDoorW = Mathf.Clamp(w * 0.25f, 2.0f, 2.15f);
            CreateWallWithDoorway(root, new Vector3(0f, floorH, l * 0.5f - wallT * 0.5f), w, h, wallT, 0f, frontDoorW, doorH, wallMat, true);
            CreateWallWithDoorway(root, new Vector3(0f, floorH, -l * 0.5f + wallT * 0.5f), w, h, wallT, 180f, backDoorW, doorH, wallMat, false);
        }
        else
        {
            float storeFrontW = Mathf.Clamp(w * 0.42f, 2.2f, 3.6f);
            doorH = Mathf.Clamp(h * 0.72f, 2.4f, 2.75f);
            backDoorW = storeFrontW * 0.75f;
            CreateWallWithDoorway(root, new Vector3(0f, floorH, l * 0.5f - wallT * 0.5f), w, h, wallT, 0f, storeFrontW, doorH, wallMat, false);
            CreateWallWithDoorway(root, new Vector3(0f, floorH, -l * 0.5f + wallT * 0.5f), w, h, wallT, 180f, backDoorW, doorH, wallMat, false);
            CreateBox(root, "StoreAwning", new Vector3(0f, floorH + doorH + 0.32f * propScale, l * 0.5f + 0.9f * propScale * BUILDING_SCALE),
                new Vector3(storeFrontW * 1.35f, 0.24f * propScale, 1.8f * propScale * BUILDING_SCALE), curbRedMat);
        }

        // 3. Side walls on every story (solid beside a ramp) and windowed front & back walls upstairs
        for (int k = 0; k < stories; k++)
        {
            float y = f.StoryY(k);
            for (int side = -1; side <= 1; side += 2)
            {
                Vector3 c = new Vector3(side * (w * 0.5f - wallT * 0.5f), y, 0f);
                if (f.HasRampUp(k) && BuildingFrame.RampSide(k) == side)
                    CreateBox(root, "Wall_RampSide", c + Vector3.up * (h * 0.5f), new Vector3(wallT, h, l), wallMat);
                else if (sideEntrance && k == 0 && side < 0)
                    CreateWallWithDoorway(root, c, l, h, wallT, 90f, 3.2f, 2.75f, wallMat, false);
                else
                    CreateWallWithWindowCutout(root, c, l, h, wallT, side < 0 ? 90f : -90f, wallMat);
            }
            if (k > 0)
            {
                CreateWallWithWindowCutout(root, new Vector3(0f, y, l * 0.5f - wallT * 0.5f), w, h, wallT, 0f, wallMat);
                CreateWallWithWindowCutout(root, new Vector3(0f, y, -l * 0.5f + wallT * 0.5f), w, h, wallT, 180f, wallMat);
            }
        }

        // 4. Interior rooms: downstairs a front room and two back rooms, upstairs a front and a back room
        int navLevels = stories + (roofAccess ? 1 : 0);
        PigBuildingNav nav = new PigBuildingNav(label, root, w, l,
            roofY + (roofAccess ? 2.5f : 0f), floorH, h + f.slabT, navLevels);
        int[] frontRoom = new int[navLevels];
        int[] backMinus = new int[navLevels];
        int[] backPlus = new int[navLevels];
        for (int k = 0; k < stories; k++)
            CreateStoryRooms(root, f, k, k == 0, backDoorW, doorH, nav, out frontRoom[k], out backMinus[k], out backPlus[k], openPlan && k == 0);
        if (roofAccess)
        {
            // Both roof destinations stay on the main slab, clear of the hatch, parapets and clock housing.
            frontRoom[stories] = nav.AddNode(root.TransformPoint(new Vector3(0f, roofY, l * 0.32f)), stories);
            backMinus[stories] = backPlus[stories] = nav.AddNode(root.TransformPoint(new Vector3(0f, roofY, 0f)), stories);
            nav.Link(frontRoom[stories], backPlus[stories]);
            nav.rooms.Add(frontRoom[stories]);
            nav.rooms.Add(backPlus[stories]);
        }
        BuildHouseNav(root, f, nav, frontRoom, backMinus, backPlus, hasPorch);
        if (openPlan || sideEntrance)
        {
            RegisterBespokeNavigation(root, nav, w, l);
            if (sideEntrance)
            {
                int door = nav.AddNode(root.TransformPoint(new Vector3(-w * .5f - 2, floorH, 0)), -1);
                nav.exits.Add(door);
            }
        }

        // 5. Deterministic loot order: ground, selected upper floors in ascending order, store front (legacy), roof.
        // Sparse tower loot includes the top indoor floor even when it isn't a multiple of the interval.
        GetStoryInteriorX(f, 0, out float xMin0, out float xMax0);
        float zBackIn = -l * 0.5f + wallT;
        float zFrontMid = (f.zSplit + l * 0.5f) * 0.5f;
        int chestsLeft = maxChests;
        void Chest(Vector3 localPos)
        {
            if (chestsLeft <= 0) return;
            chestsLeft--;
            CreateLootChest(root, localPos);
        }
        if (!roofOnlyLoot) Chest(new Vector3(xMin0 + 1.2f, floorH + 0.05f, zBackIn + 1.2f));
        for (int k = 1; k < stories && !roofOnlyLoot; k++)
        {
            if (k % chestEveryNStories != 0 && k != stories - 1) continue;
            // Back corner away from the opening the stairs arrive through (back middle when a ramp also leaves this story)
            float arriveSide = BuildingFrame.RampSide(k - 1);
            float cx = f.HasRampUp(k) ? 0f : -arriveSide * (w * 0.5f - wallT - 1.2f);
            Chest(new Vector3(cx, f.StoryY(k) + 0.05f, zBackIn + 1.2f));
        }
        if (hasPorch && !openPlan)
        {
            CreateBox(root, "LivingCouch", new Vector3(xMin0 + 0.8f, floorH + 0.38f * propScale, zFrontMid), new Vector3(1.3f * propScale, 0.76f * propScale, 2.6f * propScale), roofBlueMat);
            CreateBox(root, "DiningTable", new Vector3(xMax0 - 1.4f, floorH + 0.42f * propScale, zFrontMid), new Vector3(1.6f * propScale, 0.84f * propScale, 2.2f * propScale), trunkMat);
        }
        else if (!openPlan)
        {
            CreateBox(root, "CheckoutCounter", new Vector3(xMin0 + 2.2f, floorH + 0.5f * propScale, zFrontMid),
                new Vector3(1.4f * propScale, 1.0f * propScale, (l * 0.5f - f.zSplit) * 0.45f), trimWhiteMat);
            if (chestEveryNStories == 1 && !roofOnlyLoot)
                Chest(new Vector3(xMin0 + 1.0f, floorH + 0.05f, l * 0.5f - wallT - 1.2f));
        }

        if (roofAccess && roofChest)
        {
            float chestX = -BuildingFrame.RampSide(stories - 1) * w * 0.25f;
            Chest(new Vector3(chestX, roofY + 0.05f, 0f));
        }

        // 6. Roof (gabled over houses, flat over stores) and the covered front porch
        if (hasPorch)
        {
            CreatePitchedGableRoof(root, w, roofY, l, roofMat, wallMat, hasChimney);

            float porchD = 2.4f * propScale * BUILDING_SCALE;
            float porchW = w * 0.55f;
            float porchZ = l * 0.5f + porchD * 0.5f;
            float porchH = doorH + 0.35f * propScale;
            CreateBox(root, "FrontPorchDeck", new Vector3(0f, floorH * 0.45f, porchZ), new Vector3(porchW, floorH * 0.9f, porchD), trimWhiteMat);
            CreateBox(root, "PorchRoof", new Vector3(0f, floorH + porchH, porchZ), new Vector3(porchW + 0.3f * propScale, 0.22f * propScale, porchD + 0.2f * propScale), roofMat);
            CreateBox(root, "PorchPillar_L", new Vector3(-porchW * 0.44f, floorH + porchH * 0.5f, l * 0.5f + porchD * 0.85f), new Vector3(0.22f * propScale, porchH, 0.22f * propScale), trimWhiteMat);
            CreateBox(root, "PorchPillar_R", new Vector3(porchW * 0.44f, floorH + porchH * 0.5f, l * 0.5f + porchD * 0.85f), new Vector3(0.22f * propScale, porchH, 0.22f * propScale), trimWhiteMat);
        }
        else if (roofAccess)
        {
            CreateUpperFloorSlab(root, f, stories, roofMat);
            CreateRoofParapet(root, f, roofY, wallMat);
            if (clockTower) CreateClockTowerCrown(root, f, roofY, wallMat, roofMat);
        }
        else
        {
            CreateBox(root, "StoreRoofDeck", new Vector3(0f, roofY + 0.15f * propScale, 0f), new Vector3(w + 0.4f * propScale, 0.30f * propScale, l + 0.4f * propScale), roofMat);
        }
        BuildHouseIdentity(root,f,roofY,wallMat,roofMat,hasPorch);
    }

    /// <summary>One-meter solid roof-edge cover, low enough for a normal pig jump.</summary>
    private void CreateRoofParapet(Transform root, BuildingFrame f, float roofY, Material wallMat)
    {
        const float height = 1.0f, thickness = 0.24f;
        for (int side = -1; side <= 1; side += 2)
        {
            CreateBox(root, "RoofParapet_Side", new Vector3(side * (f.w - thickness) * 0.5f, roofY + height * 0.5f, 0f),
                new Vector3(thickness, height, f.l), wallMat);
            CreateBox(root, "RoofParapet_End", new Vector3(0f, roofY + height * 0.5f, side * (f.l - thickness) * 0.5f),
                new Vector3(f.w - thickness * 2f, height, thickness), wallMat);
        }
    }

    /// <summary>Four fixed clock faces and a flat cap; the solid crown stays behind the roof's walking routes.</summary>
    private void CreateClockTowerCrown(Transform root, BuildingFrame f, float roofY, Material wallMat, Material roofMat)
    {
        const float width = 3.2f, height = 3.8f, dial = 2.5f;
        float z = -f.l * 0.28f;
        CreateBox(root, "ClockHousing", new Vector3(0f, roofY + height * 0.5f, z), new Vector3(width, height, width), wallMat);
        CreateBox(root, "ClockCap", new Vector3(0f, roofY + height + 0.15f, z), new Vector3(width + 0.5f, 0.3f, width + 0.5f), roofMat);
        for (int side = 0; side < 4; side++)
        {
            Quaternion rotation = Quaternion.Euler(0f, side * 90f, 0f);
            Vector3 center = new Vector3(0f, roofY + height * 0.56f, z);
            void FaceBox(string name, Vector3 offset, Vector3 size, Material mat)
            {
                GameObject box = CreateBox(root, name, center + rotation * offset, size, mat);
                box.transform.localRotation = rotation;
                RemoveDecorCollider(box);   // housing provides collision, faces are visual trim
            }
            FaceBox("ClockDial", new Vector3(0f, 0f, width * 0.5f + 0.025f), new Vector3(dial, dial, 0.05f), trimWhiteMat);
            // Static 3 o'clock on all clients: never tied to wall-clock time.
            FaceBox("ClockMinuteHand", new Vector3(0f, 0.43f, width * 0.5f + 0.065f), new Vector3(0.12f, 0.96f, 0.04f), roofDarkMat);
            FaceBox("ClockHourHand", new Vector3(0.31f, 0f, width * 0.5f + 0.07f), new Vector3(0.74f, 0.16f, 0.04f), roofDarkMat);
            FaceBox("ClockHub", new Vector3(0f, 0f, width * 0.5f + 0.075f), new Vector3(0.22f, 0.22f, 0.05f), roofDarkMat);
            for (int tick = 0; tick < 4; tick++)
            {
                float a = tick * Mathf.PI * 0.5f;
                FaceBox("ClockTick", new Vector3(Mathf.Sin(a) * 1.02f, Mathf.Cos(a) * 1.02f, width * 0.5f + 0.06f),
                    new Vector3(tick % 2 == 0 ? 0.12f : 0.24f, tick % 2 == 0 ? 0.24f : 0.12f, 0.04f), roofDarkMat);
            }
        }
    }

    /// <summary>A 30-40 degree ramp from story k up to story k+1 along its side wall.</summary>
    private void CreateBuildingRamp(Transform parent, BuildingFrame f, int k)
    {
        float s = BuildingFrame.RampSide(k);
        float rise = f.h + f.slabT;
        float rampT = 0.25f * propScale;
        float rad = f.rampAngle * Mathf.Deg2Rad;
        float slopeLen = Mathf.Sqrt(f.rampRun * f.rampRun + rise * rise);
        GameObject ramp = CreateBox(parent, "InteriorRamp",
            new Vector3(s * (f.laneInner + f.rampW * 0.5f), f.StoryY(k) + rise * 0.5f - Mathf.Cos(rad) * rampT * 0.5f, (f.zBottom + f.zTop) * 0.5f + Mathf.Sin(rad) * rampT * 0.5f),
            new Vector3(f.rampW, rampT, slopeLen), floorWoodMat);
        ramp.transform.localRotation = Quaternion.Euler(-f.rampAngle, 0f, 0f);
    }

    /// <summary>
    /// Floor slab of an upper story with an opening over the ramp coming up from below (so pigs never bump their heads),
    /// and railings along the opening's inner side and back end (the ramp's top stays open).
    /// </summary>
    private void CreateUpperFloorSlab(Transform parent, BuildingFrame f, int story, Material floorMat)
    {
        float s = BuildingFrame.RampSide(story - 1);
        float halfW = f.w * 0.5f;
        float halfL = f.l * 0.5f;
        float holeZ0 = f.zBottom - 0.2f * propScale;
        float slabY = f.StoryY(story) - f.slabT * 0.5f;

        CreateBox(parent, "UpperFloor_Main", new Vector3(s * (f.holeInner - halfW) * 0.5f, slabY, 0f), new Vector3(halfW + f.holeInner, f.slabT, f.l), floorMat);
        float stripW = halfW - f.holeInner;
        float stripX = s * (f.holeInner + halfW) * 0.5f;
        float backLen = holeZ0 + halfL;
        if (backLen > 0.05f)
            CreateBox(parent, "UpperFloor_Back", new Vector3(stripX, slabY, (-halfL + holeZ0) * 0.5f), new Vector3(stripW, f.slabT, backLen), floorMat);
        float frontLen = halfL - f.zTop;
        if (frontLen > 0.05f)
            CreateBox(parent, "UpperFloor_Front", new Vector3(stripX, slabY, (f.zTop + halfL) * 0.5f), new Vector3(stripW, f.slabT, frontLen), floorMat);

        float floorY = f.StoryY(story);
        float railH = 1.0f;
        float railT = 0.12f;
        CreateBox(parent, "RampRail_Side", new Vector3(s * f.holeInner, floorY + railH * 0.5f, (holeZ0 + f.zTop) * 0.5f), new Vector3(railT, railH, f.zTop - holeZ0), trimWhiteMat);
        if (backLen > 0.05f)
            CreateBox(parent, "RampRail_Back", new Vector3(stripX, floorY + railH * 0.5f, holeZ0), new Vector3(stripW, railH, railT), trimWhiteMat);
    }

    /// <summary>X range of a story's rooms: wall to wall, minus the lane of any ramp leaving or arriving on that story.</summary>
    private static void GetStoryInteriorX(BuildingFrame f, int k, out float xMin, out float xMax)
    {
        xMin = -f.w * 0.5f + f.wallT;
        xMax = f.w * 0.5f - f.wallT;
        for (int r = k - 1; r <= k; r++)
        {
            if (r < 0 || !f.HasRampUp(r)) continue;
            if (BuildingFrame.RampSide(r) > 0) xMax = f.holeInner;
            else xMin = -f.holeInner;
        }
    }

    /// <summary>
    /// Interior walls of one story: a cross wall between the front and back rooms and, if splitBack, a divider making two
    /// back rooms (kept clear of the centered back door). Every wall has a doorway, so all rooms stay connected.
    /// </summary>
    private void CreateStoryRooms(Transform parent, BuildingFrame f, int k, bool splitBack, float backDoorW, float doorH,
        PigBuildingNav nav, out int frontRoom, out int backMinus, out int backPlus, bool openPlan = false)
    {
        GetStoryInteriorX(f, k, out float xMin, out float xMax);
        float y = f.StoryY(k);
        float zBackIn = -f.l * 0.5f + f.wallT;
        float zBackMid = (zBackIn + f.zSplit) * 0.5f;
        const float doorW = 2.0f;
        Vector3 W(float x, float z) => parent.TransformPoint(new Vector3(x, y, z));

        // Front room center (upstairs kept in front of the opening the ramp comes up through)
        float zFront = (f.zSplit + f.l * 0.5f) * 0.5f;
        if (k > 0 && zFront < f.zTop + 0.9f) zFront = Mathf.Min(f.zTop + 0.9f, f.l * 0.5f - f.wallT - 0.6f);
        frontRoom = nav.AddNode(W((xMin + xMax) * 0.5f, zFront), k);
        nav.rooms.Add(frontRoom);

        if (openPlan)
        {
            backMinus = backPlus = nav.AddNode(W((xMin + xMax) * .5f, zBackMid), k);
            nav.rooms.Add(backPlus);
            nav.Link(frontRoom, backPlus);
            return;
        }

        if (splitBack)
        {
            float xDiv = Mathf.Min((xMin + xMax) * 0.5f, -backDoorW * 0.5f - 0.8f);
            if (xDiv - xMin >= 3f && xMax - xDiv >= 3f)
            {
                CreateInteriorWall(parent, new Vector3(xMin, y, f.zSplit), new Vector3(xDiv, y, f.zSplit), f, doorW, doorH);
                CreateInteriorWall(parent, new Vector3(xDiv, y, f.zSplit), new Vector3(xMax, y, f.zSplit), f, doorW, doorH);
                CreateInteriorWall(parent, new Vector3(xDiv, y, zBackIn), new Vector3(xDiv, y, f.zSplit), f, doorW, doorH);

                backMinus = nav.AddNode(W((xMin + xDiv) * 0.5f, zBackMid), k);
                backPlus = nav.AddNode(W((xDiv + xMax) * 0.5f, zBackMid), k);
                int doorL = nav.AddNode(W((xMin + xDiv) * 0.5f, f.zSplit), k);
                int doorR = nav.AddNode(W((xDiv + xMax) * 0.5f, f.zSplit), k);
                int doorDiv = nav.AddNode(W(xDiv, zBackMid), k);
                nav.Link(frontRoom, doorL); nav.Link(doorL, backMinus);
                nav.Link(frontRoom, doorR); nav.Link(doorR, backPlus);
                nav.Link(backMinus, doorDiv); nav.Link(doorDiv, backPlus);
                nav.rooms.Add(backMinus);
                nav.rooms.Add(backPlus);
                return;
            }
        }

        backMinus = backPlus = nav.AddNode(W((xMin + xMax) * 0.5f, zBackMid), k);
        nav.rooms.Add(backPlus);

        // Wide buildings get a doorway at each end of the cross wall
        if (xMax - xMin > 12f)
        {
            float xMid = (xMin + xMax) * 0.5f;
            CreateInteriorWall(parent, new Vector3(xMin, y, f.zSplit), new Vector3(xMid, y, f.zSplit), f, doorW, doorH);
            CreateInteriorWall(parent, new Vector3(xMid, y, f.zSplit), new Vector3(xMax, y, f.zSplit), f, doorW, doorH);
            int d0 = nav.AddNode(W((xMin + xMid) * 0.5f, f.zSplit), k);
            int d1 = nav.AddNode(W((xMid + xMax) * 0.5f, f.zSplit), k);
            nav.Link(frontRoom, d0); nav.Link(d0, backPlus);
            nav.Link(frontRoom, d1); nav.Link(d1, backPlus);
        }
        else
        {
            CreateInteriorWall(parent, new Vector3(xMin, y, f.zSplit), new Vector3(xMax, y, f.zSplit), f, doorW, doorH);
            int d0 = nav.AddNode(W((xMin + xMax) * 0.5f, f.zSplit), k);
            nav.Link(frontRoom, d0); nav.Link(d0, backPlus);
        }
    }

    /// <summary>Doors to the outside and the ramps between stories, linked into the building's route map.</summary>
    private void BuildHouseNav(Transform root, BuildingFrame f, PigBuildingNav nav, int[] frontRoom, int[] backMinus, int[] backPlus, bool hasPorch)
    {
        float halfL = f.l * 0.5f;
        float zBackIn = -halfL + f.wallT;
        Vector3 W(float x, float y, float z) => root.TransformPoint(new Vector3(x, y, z));

        // Front door (past the porch or under the awning) and back door
        float frontOut = hasPorch ? 2.4f * propScale * BUILDING_SCALE + 1.2f : 1.8f * propScale * BUILDING_SCALE + 1.0f;
        int outFront = nav.AddNode(W(0f, 0f, halfL + frontOut), -1);
        int inFront = nav.AddNode(W(0f, f.floorH, halfL - 1.0f), 0);
        int outBack = nav.AddNode(W(0f, 0f, -halfL - 1.4f), -1);
        int inBack = nav.AddNode(W(0f, f.floorH, zBackIn + 0.9f), 0);
        nav.Link(outFront, inFront); nav.Link(inFront, frontRoom[0]);
        nav.Link(outBack, inBack); nav.Link(inBack, backPlus[0]);
        nav.exits.Add(outFront);
        nav.exits.Add(outBack);

        // Ramps: back corner of the room beside the ramp -> behind its foot -> its top -> into the room upstairs
        for (int k = 0; k < f.stories; k++)
        {
            if (!f.HasRampUp(k)) continue;
            float s = BuildingFrame.RampSide(k);
            float laneX = s * (f.laneInner + f.rampW * 0.5f);
            float y0 = f.StoryY(k);
            float y1 = f.StoryY(k + 1);
            int backBeside = s > 0 ? backPlus[k] : backMinus[k];
            int corner = nav.AddNode(W(s * (f.holeInner - 0.9f), y0, zBackIn + 0.9f), k);
            int foot = nav.AddNode(W(laneX, y0, zBackIn + 0.9f), k);
            bool arrivingOnRoof = f.roofAccess && k + 1 == f.stories;
            float landingClearance = arrivingOnRoof ? 0.9f : 0.7f;
            int top = nav.AddNode(W(laneX, y1, f.zTop + landingClearance), k + 1);
            nav.Link(backBeside, corner); nav.Link(corner, foot); nav.Link(foot, top);

            float zIn = f.zTop + landingClearance;
            if (Mathf.Abs(zIn - f.zSplit) < 0.7f) zIn = f.zSplit + 0.8f;
            int inside = nav.AddNode(W(s * (f.holeInner - (arrivingOnRoof ? 0.9f : 0.7f)), y1, zIn), k + 1);
            nav.Link(top, inside);
            if (zIn > f.zSplit)
            {
                nav.Link(inside, frontRoom[k + 1]);
            }
            else
            {
                // Arrived in the back room: the strip along the ramp side also leads on to the front room
                nav.Link(inside, s > 0 ? backPlus[k + 1] : backMinus[k + 1]);
                int strip = nav.AddNode(W(laneX, y1, Mathf.Min(f.zSplit + 1.0f, halfL - f.wallT - 0.6f)), k + 1);
                nav.Link(top, strip); nav.Link(strip, frontRoom[k + 1]);
            }
        }
        buildingNavs.Add(nav);
    }

    /// <summary>The building whose walls contain this world position, or null.</summary>
    public PigBuildingNav FindBuildingAt(Vector3 worldPos)
    {
        for (int i = 0; i < buildingNavs.Count; i++)
            if (buildingNavs[i].Contains(worldPos)) return buildingNavs[i];
        return null;
    }

    /// <summary>A random building whose center lies within radius of the point (world units), or null.</summary>
    public PigBuildingNav PickBuildingNear(Vector3 worldPos, float radius)
    {
        int count = 0;
        PigBuildingNav pick = null;
        for (int i = 0; i < buildingNavs.Count; i++)
        {
            Vector3 d = buildingNavs[i].Center - worldPos;
            d.y = 0f;
            if (d.sqrMagnitude > radius * radius) continue;
            count++;
            if (Random.Range(0, count) == 0) pick = buildingNavs[i];   // reservoir sampling
        }
        return pick;
    }

    /// <summary>A straight interior wall from a to b (along X or Z) with a centered doorway.</summary>
    private void CreateInteriorWall(Transform parent, Vector3 a, Vector3 b, BuildingFrame f, float doorW, float doorH)
    {
        Vector3 d = b - a;
        float len = d.magnitude;
        if (len < doorW + 1.0f) return;   // too short to hold a doorway: leave the gap open so the rooms stay connected
        float rot = Mathf.Abs(d.x) >= Mathf.Abs(d.z) ? 0f : 90f;
        CreateWallWithDoorway(parent, (a + b) * 0.5f, len, f.h, f.wallT * 0.85f, rot, doorW, doorH, trimWhiteMat, false);
    }

    private void GenerateOutdoorLootChests()
    {
        GameObject folder = new GameObject("OutdoorLootChests");
        folder.transform.SetParent(mapRoot, false);

        List<Vector2> placed = new List<Vector2>();

        bool TryPlace(Vector2 p, float minSpacing)
        {
            float ty = GetUnscaledTerrainHeight(p.x, p.y);
            if (ty < 1.4f) return false;                                   // no beaches / water
            if (GetDistanceToRoadNetwork(p, out _) < 7f * K) return false;     // keep off the roads
            if (IsInsideAnyBuildingFootprint(p, 6f * K)) return false;         // not inside walls
            if (AnyTreeWithin(p, 16f * K * K)) return false;
            for (int c = 0; c < placed.Count; c++)
            {
                if ((placed[c] - p).sqrMagnitude < minSpacing * minSpacing) return false;
            }
            placed.Add(p);
            CreateLootChest(folder.transform, new Vector3(p.x * mapScale, ty * propScale + 0.05f, p.y * mapScale));
            return true;
        }

        indoorChestCount = lootChests.Count;

        // 1. A few chests just outside each of the 9 named locations (around the shore at Lil' Loot Lake)
        PoiInfo[] pois = Pois;
        poiOutdoorChestCount = 0;
        for (int i = 0; i < pois.Length; i++)
        {
            bool isLake = pois[i].center == lakeCenter;
            int made = 0;
            for (int attempt = 0; attempt < 80 && made < POI_OUTDOOR_CHESTS; attempt++)
            {
                float ang = Random.Range(0f, Mathf.PI * 2f);
                float rad = isLake ? Random.Range(LAKE_RADIUS + 6f * K, LAKE_RADIUS + 30f * K) : Random.Range(pois[i].radius * 0.3f, pois[i].radius * 0.75f);
                if (TryPlace(pois[i].center + new Vector2(Mathf.Cos(ang), Mathf.Sin(ang)) * rad, 18f * K)) made++;
            }
            poiOutdoorChestCount += made;
        }

        // 2. Wilderness chests spread across the rest of the island
        wildChestCount = 0;
        for (int attempt = 0; attempt < WILD_CHEST_TARGET * 25 && wildChestCount < WILD_CHEST_TARGET; attempt++)
        {
            Vector2 p = new Vector2(Random.Range(-SCATTER_HALF_W, SCATTER_HALF_W), Random.Range(-SCATTER_HALF_L, SCATTER_HALF_L));
            if (TryPlace(p, 55f)) wildChestCount++;
        }
    }

    private void CreateLootChest(Transform parent, Vector3 localPos)
    {
        Dictionary<string, Material> chestMats = new Dictionary<string, Material>
        {
            { "ChestBody", chestWoodMat },
            { "ChestMetal", chestGoldMat },
            { "ChestWoodMat", chestWoodMat },
            { "ChestGoldMat", chestGoldMat }
        };

        GameObject chest = LowPolyModelLoader.Instantiate(
            "Chest_Treasure",
            parent,
            localPos,
            Quaternion.Euler(0f, 45f, 0f),
            Vector3.one * (1.25f * propScale),
            chestMats,
            true);

        // Every call must produce a chest: chests are synced by index, so a skipped chest on one client
        // would shift every later index and open the wrong chests for everyone else
        if (chest == null)
        {
            chest = new GameObject("LootChestFallback");
            chest.transform.SetParent(parent, false);
            chest.transform.localPosition = localPos;
            chest.transform.localRotation = Quaternion.Euler(0f, 45f, 0f);
            chest.transform.localScale = Vector3.one * (1.25f * propScale);
            CreateBox(chest.transform, "ChestBody", new Vector3(0f, 0.32f, 0f), new Vector3(1.1f, 0.64f, 0.75f), chestWoodMat);
            CreateBox(chest.transform, "ChestLidTrim", new Vector3(0f, 0.66f, 0f), new Vector3(1.16f, 0.1f, 0.8f), chestGoldMat);
        }

        int chestIdx = lootChests.Count;
        chest.name = "LootChest_3D_" + chestIdx;
        PigLootChest chestComp = chest.AddComponent<PigLootChest>();
        chestComp.Init(chestIdx, chestWoodMat, chestGoldMat, propScale);
        lootChests.Add(chestComp);
    }

    public void ResetAllChests()
    {
        for (int i = 0; i < lootChests.Count; i++)
        {
            if (lootChests[i] != null)
            {
                lootChests[i].ResetChest();
            }
        }
    }

    public PigLootChest FindNearestUnopenedChest(Vector3 playerPos, float maxRange = PigLootChest.INTERACT_RANGE, bool requireLineOfSight = true)
    {
        PigLootChest best = null;
        float bestDistSq = maxRange * maxRange;

        for (int i = 0; i < lootChests.Count; i++)
        {
            PigLootChest c = lootChests[i];
            if (c == null || c.isOpened || c.isOpeningPending) continue;
            float distSq = PigLootChest.InteractDistanceSq(playerPos, c.transform.position);
            // Line of sight only for chests that would beat the current best (a few raycasts at most)
            if (distSq <= bestDistSq && (!requireLineOfSight || PigLootChest.HasLineOfSight(playerPos, c)))
            {
                bestDistSq = distSq;
                best = c;
            }
        }
        return best;
    }

    public PigLootChest GetChestByIndex(int chestIndex)
    {
        if (chestIndex >= 0 && chestIndex < lootChests.Count && lootChests[chestIndex] != null && lootChests[chestIndex].chestIndex == chestIndex)
        {
            return lootChests[chestIndex];
        }
        for (int i = 0; i < lootChests.Count; i++)
        {
            if (lootChests[i] != null && lootChests[i].chestIndex == chestIndex)
                return lootChests[i];
        }
        return null;
    }

    public void MarkChestOpenedFromNetwork(int chestIndex)
    {
        PigLootChest chest = GetChestByIndex(chestIndex);
        if (chest == null) return;

        chest.MarkOpened(playLocalLootEffect: false);

        // Race-condition protection: if the local player is currently mid-hold on this exact chest, cancel their hold immediately without granting loot
        if (PigGame.Instance != null && PigGame.Instance.playerFighter != null)
        {
            PigFighter localPlayer = PigGame.Instance.playerFighter;
            if (localPlayer.activeOpeningChest == chest || localPlayer.nearestUnopenedChest == chest)
            {
                localPlayer.CancelChestOpenHold();
            }
        }
    }

    // Generation helpers also run in temporary Edit-mode validation scenes.
    private readonly HashSet<GameObject> nonSolidDecor = new HashSet<GameObject>();
    private void RemoveDecorCollider(GameObject obj)
    {
        Collider collider = obj.GetComponent<Collider>();
        if (collider == null) return;
        // Destroy is deferred in Play mode. Remember visual-only pieces so the combiner can remove
        // their empty leaves immediately from its plan, rather than retaining thousands of empty objects.
        collider.enabled = false;
        nonSolidDecor.Add(obj);
        if (Application.isPlaying) Destroy(collider);
        else DestroyImmediate(collider);
    }

    private GameObject CreateBox(Transform parent, string name, Vector3 localPos, Vector3 localScale, Material mat)
    {
        GameObject box = GameObject.CreatePrimitive(PrimitiveType.Cube);
        box.name = name;
        box.transform.SetParent(parent, false);
        box.transform.localPosition = localPos;
        box.transform.localScale = localScale;
        box.GetComponent<Renderer>().sharedMaterial = mat;
        return box;
    }

    // ======================== POI 1: SNOBBY SHOALS ========================

    private void BuildSnobbyShoals()
    {
        // Three walled mansions with guest houses around the driveway court on the peninsula
        Vector2 c = snobbyCenter;
        Vector2 mansionW = Town(c, new Vector2(-90f, 60f)), guestW = Town(c, new Vector2(-140f, 60f));
        Vector2 mansionN = Town(c, new Vector2(20f, 120f)), guestN = Town(c, new Vector2(70f, 120f));
        Vector2 mansionE = Town(c, new Vector2(100f, 10f)), guestE = Town(c, new Vector2(100f, -60f));
        CreateFortniteHouse(mansionW, new Vector2(24f, 18f), 7.2f, 180f, wallWhiteMat, roofDarkMat, "Snobby_Mansion_West", true, true, 3, 3);
        CreateFortniteHouse(guestW, new Vector2(14f, 13f), 6.8f, 90f, wallTanMat, roofRedMat, "Snobby_GuestHouse_West", true, false, 2, 2);
        CreateFortniteHouse(mansionN, new Vector2(24f, 18f), 7.2f, 180f, wallTanMat, roofBlueMat, "Snobby_Mansion_North", true, true, 3, 3);
        CreateFortniteHouse(guestN, new Vector2(14f, 13f), 6.8f, -90f, wallWhiteMat, roofBlueMat, "Snobby_GuestHouse_North", true, false, 2, 2);
        CreateFortniteHouse(mansionE, new Vector2(22f, 20f), 7.2f, -90f, wallWhiteMat, roofRedMat, "Snobby_Mansion_East", true, true, 3, 3);
        CreateFortniteHouse(guestE, new Vector2(14f, 13f), 6.8f, -90f, wallTanMat, roofDarkMat, "Snobby_GuestHouse_East", true, false, 2, 2);

        CreateCompoundWall("Snobby_Wall_West", Town(c, new Vector2(-105f, 60f)), new Vector2(100f, 60f), new[] { mansionW, guestW }, new[] { 180f, 90f });
        CreateCompoundWall("Snobby_Wall_North", Town(c, new Vector2(40f, 114f)), new Vector2(110f, 60f), new[] { mansionN, guestN }, new[] { 180f, -90f });
        CreateCompoundWall("Snobby_Wall_East", Town(c, new Vector2(104f, -20f)), new Vector2(64f, 120f), new[] { mansionE, guestE }, new[] { -90f, -90f });

        // Wooden pier running west from the peninsula out into the bay (about 7 units on the beach, 23 over the water)
        Vector2 dockDir = new Vector2(-1f, 0f);
        Vector2 shore = FindCoastlineAlong(Town(snobbyCenter, new Vector2(0f, 40f)), dockDir, 220f);
        Vector2 dockCenter = shore + dockDir * (8f * K);
        RegisterFootprint(dockCenter, new Vector2(4.8f, 30f), -90f, trunkMat);   // shows on the mini map
        GameObject dock = new GameObject("Snobby_Dock");
        dock.transform.SetParent(mapRoot, false);
        dock.transform.localPosition = new Vector3(dockCenter.x * mapScale, 0f, dockCenter.y * mapScale);
        dock.transform.localRotation = Quaternion.LookRotation(new Vector3(dockDir.x, 0f, dockDir.y));
        CreateBox(dock.transform, "Snobby_NorthDock", new Vector3(0f, 1.2f * propScale, 0f), new Vector3(4.8f * propScale, 0.5f * propScale, 30f * propScale), trunkMat);
        for (int p = -2; p <= 2; p++)
        {
            CreateBox(dock.transform, "DockPost_L", new Vector3(-2.4f * propScale, 1.6f * propScale, p * 6f * propScale), new Vector3(0.4f * propScale, 1.2f * propScale, 0.4f * propScale), trunkDarkMat);
            CreateBox(dock.transform, "DockPost_R", new Vector3(2.4f * propScale, 1.6f * propScale, p * 6f * propScale), new Vector3(0.4f * propScale, 1.2f * propScale, 0.4f * propScale), trunkDarkMat);
        }
    }

    /// <summary>
    /// A low garden wall (jumpable, solid cover) around an axis-aligned compound, with a gate wherever a building's
    /// front or back door looks out at it, so pigs and bots walk straight from each door to the outside.
    /// </summary>
    private void CreateCompoundWall(string name, Vector2 unscaledCenter, Vector2 size, Vector2[] buildings, float[] buildingRotY)
    {
        const float wallH = 1.3f, wallT = 0.45f, gateW = 3.4f;   // world meters
        Vector2 half = size * propScale * 0.5f;
        Vector3 cw = new Vector3(unscaledCenter.x * mapScale, 0f, unscaledCenter.y * mapScale);

        // Gates per side (0 = +X, 1 = -X, 2 = +Z, 3 = -Z), as positions along that side relative to the center
        List<float>[] gates = { new List<float>(), new List<float>(), new List<float>(), new List<float>() };
        for (int i = 0; i < buildings.Length; i++)
        {
            Vector2 p = (buildings[i] - unscaledCenter) * mapScale;
            float a = buildingRotY[i] * Mathf.Deg2Rad;
            for (int dir = -1; dir <= 1; dir += 2)
            {
                Vector2 d = new Vector2(Mathf.Sin(a), Mathf.Cos(a)) * dir;
                if (Mathf.Abs(d.x) > Mathf.Abs(d.y)) gates[d.x > 0f ? 0 : 1].Add(p.y);
                else gates[d.y > 0f ? 2 : 3].Add(p.x);
            }
        }

        GameObject root = new GameObject(name);
        root.transform.SetParent(mapRoot, false);
        for (int side = 0; side < 4; side++)
        {
            bool alongZ = side < 2;   // the +X and -X sides run along Z
            float sideLen = (alongZ ? half.y : half.x) * 2f;
            float fixedCoord = side == 0 ? half.x : side == 1 ? -half.x : side == 2 ? half.y : -half.y;
            gates[side].Sort();
            float start = -sideLen * 0.5f;
            for (int g = 0; g <= gates[side].Count; g++)
            {
                float end = g < gates[side].Count ? Mathf.Clamp(gates[side][g] - gateW * 0.5f, -sideLen * 0.5f, sideLen * 0.5f) : sideLen * 0.5f;
                if (end - start > 0.3f)
                {
                    float mid = (start + end) * 0.5f;
                    Vector3 local = alongZ ? new Vector3(fixedCoord, 0f, mid) : new Vector3(mid, 0f, fixedCoord);
                    Vector3 world = cw + local;
                    float gy = GetWorldHeight(world.x, world.z);
                    CreateBox(root.transform, "CompoundWall", new Vector3(world.x, gy + wallH * 0.5f - 0.1f, world.z),
                        alongZ ? new Vector3(wallT, wallH, end - start) : new Vector3(end - start, wallH, wallT), wallWhiteMat);
                    Vector2 fp = new Vector2(world.x, world.z) / mapScale;
                    RegisterFootprint(fp, alongZ ? new Vector2(1.2f, (end - start) / propScale) : new Vector2((end - start) / propScale, 1.2f), 0f, trimWhiteMat);
                }
                if (g < gates[side].Count) start = Mathf.Max(start, gates[side][g] + gateW * 0.5f);
            }
        }
    }

    // ======================== POI 2: SANDY SHEETS ========================

    private void BuildSandySheets()
    {
        // Resort hotel (two wings around the pool) and small beach buildings
        Vector2 c = sandyCenter;
        CreateFortniteHouse(Town(c, new Vector2(8f, 60f)), new Vector2(30f, 14f), 8.2f, 180f, wallWhiteMat, roofBlueMat, "Sandy_Hotel_NorthWing", false, false, 3, 3);
        CreateFortniteHouse(Town(c, new Vector2(-50f, 40f)), new Vector2(24f, 14f), 8.2f, 90f, wallWhiteMat, roofBlueMat, "Sandy_Hotel_WestWing", false, false, 3, 3);
        CreateFortniteHouse(Town(c, new Vector2(70f, -10f)), new Vector2(14f, 13f), 6.8f, -90f, wallYellowMat, roofRedMat, "Sandy_BeachBar", false, false, 1, 1);
        CreateFortniteHouse(Town(c, new Vector2(40f, -70f)), new Vector2(14f, 13f), 6.8f, 0f, wallBlueMat, roofDarkMat, "Sandy_SurfShop", false, false, 2, 2);
        CreateFortniteHouse(Town(c, new Vector2(-20f, -80f)), new Vector2(14f, 13f), 6.8f, 0f, wallTanMat, roofRedMat, "Sandy_BeachHouse_South", true, false, 2, 2);
        CreateFortniteHouse(Town(c, new Vector2(90f, 60f)), new Vector2(14f, 13f), 6.8f, -90f, wallBlueMat, roofBlueMat, "Sandy_BeachHouse_North", true, false, 2, 2);

        // Cyan Swimming Pool & Sun Deck between the wings
        float px = c.x * mapScale + 14f * propScale;
        float pz = c.y * mapScale + 8f * propScale;
        float py = GetWorldHeight(px, pz);
        CreateBox(mapRoot, "Sandy_PoolDeck", new Vector3(px, py + 0.06f * propScale, pz), new Vector3(40f * propScale, 0.16f * propScale, 28f * propScale), trimWhiteMat);
        CreateBox(mapRoot, "Sandy_SwimmingPool", new Vector3(px, py + 0.15f * propScale, pz), new Vector3(28f * propScale, 0.14f * propScale, 17f * propScale), poolMat);

        Material[] canopies = { roofRedMat, roofBlueMat, flowerYellowMat, roofRedMat };
        for (int i = 0; i < 4; i++)
        {
            float sx = i < 2 ? -1f : 1f, sz = i % 2 == 0 ? 1f : -1f;
            CreateBeachUmbrella(new Vector3(px + sx * 17f * propScale, py + 0.2f * propScale, pz + sz * 6f * propScale), canopies[i]);
            CreateSunLounger(new Vector3(px + sx * 17f * propScale, py + 0.2f * propScale, pz + sz * 3f * propScale));
        }
    }

    private void CreateBeachUmbrella(Vector3 pos, Material canopyMat)
    {
        Dictionary<string, Material> umbrellaMats = new Dictionary<string, Material>
        {
            { "Pole", trimWhiteMat },
            { "Canopy", canopyMat },
            { "TrimMat", trimWhiteMat },
            { "RoofRedMat", canopyMat }
        };
        LowPolyModelLoader.Instantiate("Prop_BeachUmbrella", mapRoot, pos, Quaternion.identity, Vector3.one * (1.15f * propScale), umbrellaMats, false);
    }

    private void CreateSunLounger(Vector3 pos)
    {
        GameObject lObj = new GameObject("SunLounger");
        lObj.transform.SetParent(mapRoot, false);
        lObj.transform.localPosition = pos;

        CreateBox(lObj.transform, "Bed", new Vector3(0f, 0.2f * propScale, 0f), new Vector3(1.0f * propScale, 0.2f * propScale, 2.2f * propScale), trimWhiteMat);
        CreateBox(lObj.transform, "Headrest", new Vector3(0f, 0.45f * propScale, 0.85f * propScale), new Vector3(1.0f * propScale, 0.3f * propScale, 0.5f * propScale), poolMat);
    }

    // ======================== POI 3: PLEASANT PARK ========================

    private void BuildPleasantPark()
    {
        // Two rings of homes: one facing the park across the inner street loop, one outside the outer loop
        Vector2 c = pleasantCenter;
        CreateFortniteHouse(Town(c, new Vector2(-46f, 88f)), new Vector2(16f, 14f), 6.8f, 180f, wallYellowMat, roofDarkMat, "Pleasant_House_N1");
        CreateFortniteHouse(Town(c, new Vector2(0f, 88f)), new Vector2(17f, 14f), 6.8f, 180f, wallTanMat, roofRedMat, "Pleasant_House_N2");
        CreateFortniteHouse(Town(c, new Vector2(46f, 88f)), new Vector2(16f, 14f), 6.8f, 180f, wallBlueMat, roofBlueMat, "Pleasant_House_N3");
        CreateFortniteHouse(Town(c, new Vector2(-46f, -88f)), new Vector2(16f, 14f), 6.8f, 0f, wallGreenMat, roofRedMat, "Pleasant_House_S1");
        CreateFortniteHouse(Town(c, new Vector2(0f, -88f)), new Vector2(16f, 14f), 6.8f, 0f, wallWhiteMat, roofBlueMat, "Pleasant_House_S2");
        CreateFortniteHouse(Town(c, new Vector2(46f, -88f)), new Vector2(17f, 14f), 6.8f, 0f, wallYellowMat, roofDarkMat, "Pleasant_House_S3");
        CreateFortniteHouse(Town(c, new Vector2(-104f, 14f)), new Vector2(15f, 16f), 6.8f, 90f, wallBlueMat, roofBlueMat, "Pleasant_House_W1");
        CreateFortniteHouse(Town(c, new Vector2(104f, -14f)), new Vector2(15f, 16f), 7.0f, -90f, wallBrickMat, roofDarkMat, "Pleasant_House_E1");

        CreateFortniteHouse(Town(c, new Vector2(-176f, 50f)), new Vector2(16f, 15f), 6.8f, 90f, wallWhiteMat, roofDarkMat, "Pleasant_House_OW1");
        CreateFortniteHouse(Town(c, new Vector2(-176f, -50f)), new Vector2(15f, 16f), 6.8f, 90f, wallTanMat, roofRedMat, "Pleasant_House_OW2");
        CreateFortniteHouse(Town(c, new Vector2(-80f, 152f)), new Vector2(16f, 14f), 6.8f, 180f, wallGreenMat, roofDarkMat, "Pleasant_House_ON1");
        CreateFortniteHouse(Town(c, new Vector2(0f, 152f)), new Vector2(17f, 14f), 6.8f, 180f, wallBrickMat, roofRedMat, "Pleasant_House_ON2");
        CreateFortniteHouse(Town(c, new Vector2(80f, 152f)), new Vector2(16f, 14f), 6.8f, 180f, wallYellowMat, roofBlueMat, "Pleasant_House_ON3");
        CreateFortniteHouse(Town(c, new Vector2(-60f, -152f)), new Vector2(16f, 14f), 6.8f, 0f, wallBlueMat, roofRedMat, "Pleasant_House_OS1");
        CreateFortniteHouse(Town(c, new Vector2(40f, -152f)), new Vector2(16f, 14f), 6.8f, 0f, wallWhiteMat, roofGreenMat, "Pleasant_House_OS2");

        // Central Soccer Field with Goal Nets inside the inner street loop
        float fieldX = c.x * mapScale;
        float fieldZ = c.y * mapScale;
        float fieldY = GetWorldHeight(fieldX, fieldZ) + 0.04f * propScale;

        CreateSoccerGoal(new Vector3(fieldX - 28f * propScale, fieldY, fieldZ), 90f);
        CreateSoccerGoal(new Vector3(fieldX + 28f * propScale, fieldY, fieldZ), -90f);

        CreateParkBench(new Vector3(fieldX, fieldY, fieldZ + 22f * propScale), 0f);
        CreateParkBench(new Vector3(fieldX, fieldY, fieldZ - 22f * propScale), 180f);
        CreateStreetLamp(new Vector3(fieldX - 30f * propScale, fieldY, fieldZ + 22f * propScale));
        CreateStreetLamp(new Vector3(fieldX + 30f * propScale, fieldY, fieldZ + 22f * propScale));
        CreateStreetLamp(new Vector3(fieldX - 30f * propScale, fieldY, fieldZ - 22f * propScale));
        CreateStreetLamp(new Vector3(fieldX + 30f * propScale, fieldY, fieldZ - 22f * propScale));
    }

    private void CreateSoccerGoal(Vector3 pos, float rotY)
    {
        Dictionary<string, Material> goalMats = new Dictionary<string, Material>
        {
            { "Frame", trimWhiteMat },
            { "Net", glassMat },
            { "TrimMat", trimWhiteMat },
            { "GlassMat", glassMat }
        };
        LowPolyModelLoader.Instantiate("Prop_SoccerGoal", mapRoot, pos, Quaternion.Euler(0f, rotY, 0f), Vector3.one * (1.1f * propScale), goalMats, true);
    }

    private void CreateParkBench(Vector3 pos, float rotY)
    {
        Dictionary<string, Material> benchMats = new Dictionary<string, Material>
        {
            { "Wood", trunkMat },
            { "Legs", roadMat },
            { "TrunkMat", trunkMat },
            { "RoadMat", roadMat }
        };
        LowPolyModelLoader.Instantiate("Prop_ParkBench", mapRoot, pos, Quaternion.Euler(0f, rotY, 0f), Vector3.one * propScale, benchMats, true);
    }

    private void CreateStreetLamp(Vector3 pos)
    {
        Dictionary<string, Material> lampMats = new Dictionary<string, Material>
        {
            { "Pole", roadMat },
            { "Lantern", flowerYellowMat },
            { "RoadMat", roadMat },
            { "TrimMat", flowerYellowMat }
        };
        LowPolyModelLoader.Instantiate("Prop_StreetLamp", mapRoot, pos, Quaternion.identity, Vector3.one * propScale, lampMats, true);
    }

    // ======================== POI 4: LAZY LAPS ========================

    private void BuildLazyLaps()
    {
        // Garages along the track's north side, the clubhouse past the east turn, a grandstand on the south straight
        Vector2 c = lazyCenter;
        CreateFortniteHouse(Town(c, new Vector2(-110f, 90f)), new Vector2(22f, 13f), 6.8f, 180f, wallWhiteMat, roofRedMat, "Lazy_Garage_1", false, false, 2, 2);
        CreateFortniteHouse(Town(c, new Vector2(-60f, 90f)), new Vector2(22f, 13f), 6.8f, 180f, wallTanMat, roofBlueMat, "Lazy_Garage_2", false, false, 2, 2);
        CreateFortniteHouse(Town(c, new Vector2(60f, 90f)), new Vector2(22f, 13f), 6.8f, 180f, wallBlueMat, roofDarkMat, "Lazy_Garage_3", false, false, 2, 2);
        CreateFortniteHouse(Town(c, new Vector2(150f, 20f)), new Vector2(16f, 22f), 7.0f, -90f, wallBrickMat, roofDarkMat, "Lazy_Clubhouse", true, true, 2, 2);
        CreateGrandstand(Town(c, new Vector2(0f, -80f)), 0f);

        // Finish-line arch over the south straight, in front of the grandstand
        Vector2 arch = Town(c, new Vector2(0f, -50f));
        float aX = arch.x * mapScale, aZ = arch.y * mapScale;
        CreateFinishLineArch(new Vector3(aX, GetWorldHeight(aX, aZ), aZ), 90f);

        // Tire stacks on the inside of both turns
        Vector2[] tires = { new Vector2(-135f, 30f), new Vector2(-135f, -30f), new Vector2(85f, 30f), new Vector2(85f, -30f), new Vector2(-30f, 0f), new Vector2(30f, 0f) };
        for (int i = 0; i < tires.Length; i++)
        {
            Vector2 t = Town(c, tires[i]);
            float tx = t.x * mapScale, tz = t.y * mapScale;
            CreateTireStack(new Vector3(tx, GetWorldHeight(tx, tz), tz));
        }
    }

    /// <summary>Stepped grandstand (each tier a walkable 0.4 m step) under a roof on posts, with a chest on the top tier.</summary>
    private void CreateGrandstand(Vector2 unscaledPos, float rotY)
    {
        const float len = 96f, depth = 18f;   // pig-size units
        RegisterFootprint(unscaledPos, new Vector2(len, depth), rotY, roofDarkMat);
        float wx = unscaledPos.x * mapScale, wz = unscaledPos.y * mapScale;
        GameObject stand = new GameObject("Lazy_Grandstand");
        stand.transform.SetParent(mapRoot, false);
        stand.transform.localPosition = new Vector3(wx, GetWorldHeight(wx, wz), wz);
        stand.transform.localRotation = Quaternion.Euler(0f, rotY, 0f);

        float L = len * propScale, D = depth * propScale;
        const int tiers = 5;
        const float rise = 0.4f;   // below the pigs' 0.45 m step height
        float tierD = D / tiers;
        for (int i = 0; i < tiers; i++)
        {
            // Tier 0 at the front (+Z, facing the track), each one behind it a step higher
            float h = (i + 1) * rise;
            CreateBox(stand.transform, "GrandstandTier", new Vector3(0f, h * 0.5f, D * 0.5f - tierD * (i + 0.5f)), new Vector3(L, h, tierD), i % 2 == 0 ? trimWhiteMat : curbRedMat);
        }
        float roofY = tiers * rise + 3.0f;
        for (int p = -2; p <= 2; p++)
            CreateBox(stand.transform, "GrandstandPost", new Vector3(p * L * 0.24f, roofY * 0.5f, -D * 0.5f + 0.2f), new Vector3(0.3f, roofY, 0.3f), trimWhiteMat);
        CreateBox(stand.transform, "GrandstandRoof", new Vector3(0f, roofY, -D * 0.1f), new Vector3(L + 0.6f, 0.25f, D * 0.9f), roofRedMat);
        CreateLootChest(stand.transform, new Vector3(0f, tiers * rise + 0.05f, -D * 0.5f + tierD * 0.5f));
    }

    private void CreateFinishLineArch(Vector3 pos, float rotY = 0f)
    {
        GameObject arch = new GameObject("FinishLineArch");
        arch.transform.SetParent(mapRoot, false);
        arch.transform.localPosition = pos;
        arch.transform.localRotation = Quaternion.Euler(0f, rotY, 0f);

        float archW = 12f * propScale;   // clear of the road and its shoulders
        float archH = 5.2f * propScale;

        CreateBox(arch.transform, "Pillar_L", new Vector3(-archW * 0.5f, archH * 0.5f, 0f), new Vector3(0.6f * propScale, archH, 0.6f * propScale), curbRedMat);
        CreateBox(arch.transform, "Pillar_R", new Vector3(archW * 0.5f, archH * 0.5f, 0f), new Vector3(0.6f * propScale, archH, 0.6f * propScale), curbWhiteMat);
        CreateBox(arch.transform, "Overhead", new Vector3(0f, archH, 0f), new Vector3(archW, 0.8f * propScale, 0.8f * propScale), curbRedMat);
    }

    private void CreateTireStack(Vector3 pos)
    {
        GameObject stack = new GameObject("TireStack");
        stack.transform.SetParent(mapRoot, false);
        stack.transform.localPosition = pos;

        for (int i = 0; i < 3; i++)
        {
            GameObject tire = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            tire.name = "Tire_" + i;
            tire.transform.SetParent(stack.transform, false);
            tire.transform.localPosition = new Vector3(0f, (i * 0.4f + 0.2f) * propScale, 0f);
            tire.transform.localScale = new Vector3(1.2f * propScale, 0.18f * propScale, 1.2f * propScale);
            tire.GetComponent<Renderer>().sharedMaterial = roadMat;
        }
    }

    // ======================== POI 5: RETAIL ROW ========================

    private void BuildRetailRow()
    {
        // East of Main Street: supermarket and strip mall behind a parking lot, and a shop at the south end
        Vector2 c = retailCenter;
        CreateFortniteHouse(Town(c, new Vector2(90f, 70f)), new Vector2(22f, 30f), 8.2f, -90f, wallBrickMat, roofDarkMat, "Retail_Supermarket", false, false, 2, 3);
        CreateFortniteHouse(Town(c, new Vector2(90f, -50f)), new Vector2(21f, 30f), 7.8f, -90f, wallTanMat, roofBlueMat, "Retail_StripMall", false, false, 2, 3);
        CreateFortniteHouse(Town(c, new Vector2(40f, -150f)), new Vector2(16f, 16f), 7.8f, -90f, wallYellowMat, roofRedMat, "Retail_Shop_South", false, false, 2, 2);

        // West of Main Street: a second shop row facing it
        CreateFortniteHouse(Town(c, new Vector2(-64f, 30f)), new Vector2(16f, 16f), 7.8f, 90f, wallBlueMat, roofDarkMat, "Retail_Shop_W1", false, false, 2, 2);
        CreateFortniteHouse(Town(c, new Vector2(-64f, -20f)), new Vector2(16f, 16f), 7.8f, 90f, wallGreenMat, roofRedMat, "Retail_Shop_W2", false, false, 2, 2);
        CreateFortniteHouse(Town(c, new Vector2(-64f, -70f)), new Vector2(16f, 16f), 7.8f, 90f, wallWhiteMat, roofBlueMat, "Retail_Shop_W3", false, false, 2, 2);

        // Homes on both sides of the residential street, and one on its south side
        CreateFortniteHouse(Town(c, new Vector2(-150f, 120f)), new Vector2(16f, 14f), 6.8f, -90f, wallYellowMat, roofBlueMat, "Retail_House_1");
        CreateFortniteHouse(Town(c, new Vector2(-150f, 60f)), new Vector2(15f, 15f), 6.8f, -90f, wallBlueMat, roofRedMat, "Retail_House_2");
        CreateFortniteHouse(Town(c, new Vector2(-150f, 0f)), new Vector2(16f, 14f), 6.8f, -90f, wallBrickMat, roofDarkMat, "Retail_House_3");
        CreateFortniteHouse(Town(c, new Vector2(-150f, -60f)), new Vector2(16f, 15f), 6.8f, -90f, wallWhiteMat, roofGreenMat, "Retail_House_4");
        CreateFortniteHouse(Town(c, new Vector2(-226f, 100f)), new Vector2(16f, 14f), 6.8f, 90f, wallTanMat, roofRedMat, "Retail_House_5");
        CreateFortniteHouse(Town(c, new Vector2(-226f, 30f)), new Vector2(15f, 16f), 6.8f, 90f, wallGreenMat, roofDarkMat, "Retail_House_6");
        CreateFortniteHouse(Town(c, new Vector2(-226f, -40f)), new Vector2(16f, 14f), 6.8f, 90f, wallWhiteMat, roofBlueMat, "Retail_House_7");
        CreateFortniteHouse(Town(c, new Vector2(-60f, -150f)), new Vector2(17f, 14f), 6.8f, 0f, wallWhiteMat, roofRedMat, "Retail_House_8");

        // Parking lot with parked cars as cover
        Vector2 lot = Town(c, new Vector2(36f, 10f));
        float lx = lot.x * mapScale, lz = lot.y * mapScale, ly = GetWorldHeight(lx, lz);
        GameObject lotObj = CreateBox(mapRoot, "Retail_ParkingLot", new Vector3(lx, ly + 0.04f, lz), new Vector3(40f * propScale, 0.08f, 50f * propScale), roadMat);
        RemoveDecorCollider(lotObj);
        Material[] carMats = { curbRedMat, wallBlueMat, wallYellowMat, trimWhiteMat, roofGreenMat, roofDarkMat };
        Vector2[] cars = { new Vector2(-9f, 16f), new Vector2(9f, 16f), new Vector2(-9f, -2f), new Vector2(9f, 4f), new Vector2(-9f, -18f), new Vector2(9f, -16f) };
        for (int i = 0; i < cars.Length; i++)
            CreateParkedCar(new Vector3(lx + cars[i].x * propScale, ly, lz + cars[i].y * propScale), i % 3 == 1 ? 82f : 90f, carMats[i]);
    }

    /// <summary>A parked car: solid body and cabin, waist-high cover for a pig.</summary>
    private void CreateParkedCar(Vector3 pos, float rotY, Material paint)
    {
        GameObject car = new GameObject("ParkedCar");
        car.transform.SetParent(mapRoot, false);
        car.transform.localPosition = pos;
        car.transform.localRotation = Quaternion.Euler(0f, rotY, 0f);
        CreateBox(car.transform, "CarBody", new Vector3(0f, 1.25f * propScale, 0f), new Vector3(4.2f * propScale, 1.9f * propScale, 9.6f * propScale), paint);
        CreateBox(car.transform, "CarCabin", new Vector3(0f, 2.9f * propScale, -0.6f * propScale), new Vector3(3.8f * propScale, 1.4f * propScale, 5.0f * propScale), glassMat);
        for (int w = 0; w < 4; w++)
        {
            GameObject wheel = CreateBox(car.transform, "CarWheel", new Vector3((w < 2 ? -1f : 1f) * 2.0f * propScale, 0.55f * propScale, (w % 2 == 0 ? 3f : -3f) * propScale),
                new Vector3(0.6f * propScale, 1.1f * propScale, 1.6f * propScale), roadMat);
            RemoveDecorCollider(wheel);
        }
    }

    private void BuildCentralLakeIsland()
    {
        CreateFortniteHouse(lakeCenter, new Vector2(11f, 11f), 6.2f, 180f, wallTanMat, roofRedMat, "Lake_CenterHouse", true, true);
        // Dock from the island's edge out over the water (the island is flat out to ~24 units, shore at ~28)
        float dX = lakeCenter.x * mapScale + 31f * propScale;
        float dZ = lakeCenter.y * mapScale;
        RegisterFootprint(new Vector2(lakeCenter.x + 31f * K, lakeCenter.y), new Vector2(8f, 2.5f), 0f, trunkMat);
        CreateBox(mapRoot, "Lake_Dock", new Vector3(dX, 1.4f * propScale, dZ), new Vector3(8.0f * propScale, 0.35f * propScale, 2.5f * propScale), trunkMat);

        // Cabins on the shore, each on its own flat pad, facing the lake
        Material[] cabinWalls = { trunkMat, trunkDarkMat, wallWhiteMat };
        Material[] cabinRoofs = { roofGreenMat, roofRedMat, roofBlueMat };
        for (int i = 0; i < LAKE_CABINS.Length; i++)
            CreateFortniteHouse(LakeCabinPos(i), new Vector2(14f, 13f), 6.8f, LAKE_CABINS[i].y, cabinWalls[i], cabinRoofs[i], "Lake_ShoreCabin_" + i, true, i == 0);
    }

    // ======================== POI 7: TILTED TOWERS ========================

    private void BuildTiltedTowers()
    {
        // Downtown: a block street around the crossing of the two main streets, shops facing it from outside, and the
        // tower lots inside. Tall, roof-accessible towers step up toward the main crossing.
        Vector2 c = tiltedCenter;
        CreateFortniteHouse(Town(c, new Vector2(-40f, 40f)), new Vector2(18f, 18f), 7.8f, 180f, wallBrickMat, roofDarkMat, "Tilted_Tower_NW", false, false, 8, 99, roofAccess: true, chestEveryNStories: 2, roofChest: true);
        CreateFortniteHouse(Town(c, new Vector2(44f, 40f)), new Vector2(18f, 18f), 7.8f, 180f, wallWhiteMat, roofRedMat, "Tilted_Tower_NE", false, false, 7, 99, roofAccess: true, chestEveryNStories: 2, roofChest: true);
        CreateFortniteHouse(Town(c, new Vector2(44f, -40f)), new Vector2(18f, 18f), 7.8f, 0f, wallGreenMat, roofDarkMat, "Tilted_Tower_SE", false, false, 6, 99, roofAccess: true, chestEveryNStories: 2, roofChest: true);
        CreateFortniteHouse(Town(c, new Vector2(-40f, -40f)), new Vector2(18f, 18f), 7.8f, 0f, wallBrickMat, roofBlueMat, "Tilted_Tower_SW", false, false, 5, 99, roofAccess: true, chestEveryNStories: 2, roofChest: true);
        CreateFortniteHouse(Town(c, new Vector2(-40f, 104f)), new Vector2(14f, 14f), 7.8f, 180f, wallTanMat, roofGreenMat, "Tilted_ClockTower", false, false, 5, 3, roofAccess: true, chestEveryNStories: 99, roofChest: true, clockTower: true);

        // Shops just inside the block street, beside the tower lots
        CreateFortniteHouse(Town(c, new Vector2(44f, 104f)), new Vector2(16f, 14f), 7.8f, 180f, wallBlueMat, roofDarkMat, "Tilted_Shop_C_N", false, false, 3, 2);
        CreateFortniteHouse(Town(c, new Vector2(-40f, -104f)), new Vector2(16f, 14f), 7.8f, 0f, wallYellowMat, roofDarkMat, "Tilted_Shop_C_S", false, false, 3, 2);
        CreateFortniteHouse(Town(c, new Vector2(44f, -104f)), new Vector2(16f, 14f), 7.8f, 0f, wallTanMat, roofRedMat, "Tilted_Shop_C_S2", false, false, 2, 2);

        // North and south rows, facing the block street
        CreateFortniteHouse(Town(c, new Vector2(-180f, 176f)), new Vector2(18f, 16f), 7.8f, 180f, wallTanMat, roofBlueMat, "Tilted_Shop_N1", false, false, 3, 2);
        CreateFortniteHouse(Town(c, new Vector2(-116f, 176f)), new Vector2(16f, 16f), 7.8f, 180f, wallWhiteMat, roofGreenMat, "Tilted_Shop_N2", false, false, 2, 2);
        CreateFortniteHouse(Town(c, new Vector2(120f, 176f)), new Vector2(16f, 16f), 7.8f, 180f, wallBrickMat, roofDarkMat, "Tilted_Shop_N3", false, false, 3, 2);
        CreateFortniteHouse(Town(c, new Vector2(184f, 176f)), new Vector2(18f, 16f), 7.8f, 180f, wallBlueMat, roofRedMat, "Tilted_Shop_N4", false, false, 2, 2);
        CreateFortniteHouse(Town(c, new Vector2(-180f, -176f)), new Vector2(18f, 16f), 7.8f, 0f, wallGreenMat, roofDarkMat, "Tilted_Shop_S1", false, false, 2, 2);
        CreateFortniteHouse(Town(c, new Vector2(-116f, -176f)), new Vector2(16f, 16f), 7.8f, 0f, wallTanMat, roofRedMat, "Tilted_Shop_S2", false, false, 3, 2);
        CreateFortniteHouse(Town(c, new Vector2(120f, -176f)), new Vector2(16f, 16f), 7.8f, 0f, wallYellowMat, roofBlueMat, "Tilted_Shop_S3", false, false, 2, 2);
        CreateFortniteHouse(Town(c, new Vector2(184f, -176f)), new Vector2(18f, 16f), 7.8f, 0f, wallWhiteMat, roofDarkMat, "Tilted_Shop_S4", false, false, 3, 2);

        // West and east columns
        CreateFortniteHouse(Town(c, new Vector2(-196f, 60f)), new Vector2(16f, 18f), 7.8f, 90f, wallBrickMat, roofBlueMat, "Tilted_Shop_W1", false, false, 3, 2);
        CreateFortniteHouse(Town(c, new Vector2(-196f, -60f)), new Vector2(16f, 18f), 7.8f, 90f, wallBlueMat, roofDarkMat, "Tilted_Shop_W2", false, false, 2, 2);
        CreateFortniteHouse(Town(c, new Vector2(196f, 60f)), new Vector2(16f, 18f), 7.8f, -90f, wallWhiteMat, roofRedMat, "Tilted_Shop_E1", false, false, 2, 2);
        CreateFortniteHouse(Town(c, new Vector2(196f, -60f)), new Vector2(16f, 18f), 7.8f, -90f, wallGreenMat, roofBlueMat, "Tilted_Shop_E2", false, false, 3, 2);

        // Street lamps on the four corners of the main crossing
        for (int sx = -1; sx <= 1; sx += 2)
        {
            for (int sz = -1; sz <= 1; sz += 2)
            {
                float lx = c.x * mapScale + sx * 11f * propScale;
                float lz = c.y * mapScale + sz * 11f * propScale;
                CreateStreetLamp(new Vector3(lx, GetWorldHeight(lx, lz), lz));
            }
        }
    }

    // ======================== POI 8: LONE LODGE ========================

    private void BuildLoneLodge()
    {
        // Six log cabins in clearings around a loop at the end of the north road (the pine forest comes from the tree scatter)
        Vector2 c = loneLodgeCenter;
        CreateFortniteHouse(Town(c, new Vector2(0f, 84f)), new Vector2(22f, 15f), 6.8f, 180f, trunkMat, roofGreenMat, "LoneLodge_MainLodge", true, true);
        CreateFortniteHouse(Town(c, new Vector2(-80f, 20f)), new Vector2(14f, 13f), 6.4f, 90f, trunkDarkMat, roofDarkMat, "LoneLodge_Cabin_W", true, true);
        CreateFortniteHouse(Town(c, new Vector2(80f, 20f)), new Vector2(14f, 13f), 6.4f, -90f, trunkMat, roofRedMat, "LoneLodge_Cabin_E", true, true);
        CreateFortniteHouse(Town(c, new Vector2(-70f, 100f)), new Vector2(13f, 13f), 6.2f, 135f, trunkDarkMat, roofGreenMat, "LoneLodge_Cabin_NW", true, false);
        CreateFortniteHouse(Town(c, new Vector2(75f, 100f)), new Vector2(13f, 13f), 6.2f, -135f, trunkMat, roofDarkMat, "LoneLodge_Cabin_NE", true, false);
        CreateFortniteHouse(Town(c, new Vector2(-60f, -60f)), new Vector2(14f, 13f), 6.4f, 45f, trunkDarkMat, roofRedMat, "LoneLodge_Cabin_S", true, true);

        // Stone fire pit in the middle of the loop
        float fx = c.x * mapScale;
        float fz = c.y * mapScale + 24f * propScale;
        float fy = GetWorldHeight(fx, fz);
        GameObject firePit = new GameObject("LoneLodge_FirePit");
        firePit.transform.SetParent(mapRoot, false);
        firePit.transform.localPosition = new Vector3(fx, fy, fz);
        for (int i = 0; i < 8; i++)
        {
            float ang = i * Mathf.PI * 0.25f;
            GameObject stone = CreateBox(firePit.transform, "FirePitStone", new Vector3(Mathf.Cos(ang) * 1.6f * propScale, 0.25f * propScale, Mathf.Sin(ang) * 1.6f * propScale),
                new Vector3(0.9f * propScale, 0.5f * propScale, 0.9f * propScale), rockMat);
            stone.transform.localRotation = Quaternion.Euler(0f, i * 45f, 0f);
        }
        CreateBox(firePit.transform, "FirePitLogs", new Vector3(0f, 0.2f * propScale, 0f), new Vector3(1.4f * propScale, 0.3f * propScale, 0.4f * propScale), trunkDarkMat);
    }

    // ======================== POI 9: DUSTY DOCKS ========================

    private void BuildDustyDocks()
    {
        // Four warehouses facing the dock road from the harbour side, one more and the harbour office across it
        Vector2 c = dustyCenter;
        CreateFortniteHouse(Town(c, new Vector2(-170f, -22f)), new Vector2(24f, 22f), 8.6f, 0f, wallBrickMat, roofDarkMat, "Dusty_Warehouse_1", false, false, 2, 3);
        CreateFortniteHouse(Town(c, new Vector2(-110f, -22f)), new Vector2(24f, 22f), 8.6f, 0f, wallTanMat, roofBlueMat, "Dusty_Warehouse_2", false, false, 2, 3);
        CreateFortniteHouse(Town(c, new Vector2(-50f, -22f)), new Vector2(24f, 22f), 8.6f, 0f, wallBlueMat, roofDarkMat, "Dusty_Warehouse_3", false, false, 2, 3);
        CreateFortniteHouse(Town(c, new Vector2(10f, -22f)), new Vector2(24f, 22f), 8.6f, 0f, wallGreenMat, roofRedMat, "Dusty_Warehouse_4", false, false, 2, 3);
        CreateFortniteHouse(Town(c, new Vector2(-80f, 66f)), new Vector2(24f, 20f), 8.2f, 180f, wallBrickMat, roofBlueMat, "Dusty_Warehouse_5", false, false, 2, 3);
        CreateFortniteHouse(Town(c, new Vector2(0f, 62f)), new Vector2(16f, 14f), 7.0f, 180f, wallWhiteMat, roofDarkMat, "Dusty_HarbourOffice", false, false, 2, 2);

        // Shipping containers in the yard between the warehouses and the water and around the office (some stacked) as cover
        Material[] containerMats = { curbRedMat, wallBlueMat, wallGreenMat, wallYellowMat, roofDarkMat };
        CreateShippingContainer(Town(c, new Vector2(-190f, -56f)), 0f, 0, containerMats[0]);
        CreateShippingContainer(Town(c, new Vector2(-190f, -56f)), 0f, 1, containerMats[1]);
        CreateShippingContainer(Town(c, new Vector2(-130f, -58f)), 90f, 0, containerMats[2]);
        CreateShippingContainer(Town(c, new Vector2(-80f, -56f)), 0f, 0, containerMats[3]);
        CreateShippingContainer(Town(c, new Vector2(-80f, -56f)), 0f, 1, containerMats[0]);
        CreateShippingContainer(Town(c, new Vector2(10f, -60f)), 0f, 0, containerMats[4]);
        CreateShippingContainer(Town(c, new Vector2(40f, -56f)), 90f, 0, containerMats[1]);
        CreateShippingContainer(Town(c, new Vector2(90f, 30f)), 0f, 0, containerMats[3]);
        CreateShippingContainer(Town(c, new Vector2(90f, 30f)), 0f, 1, containerMats[2]);
        CreateShippingContainer(Town(c, new Vector2(-130f, 90f)), 90f, 0, containerMats[0]);
        CreateShippingContainer(Town(c, new Vector2(60f, 80f)), 0f, 0, containerMats[4]);

        // Dock cranes at the water's edge, booms out over the sea
        CreateDockCrane(Town(c, new Vector2(-140f, -80f)), 180f);
        CreateDockCrane(Town(c, new Vector2(60f, -70f)), 180f);

        // Concrete pier running south from the beach out into the sea, on piles, between the middle warehouses
        Vector2 shore = FindCoastlineAlong(Town(c, new Vector2(-20f, -50f)), new Vector2(0f, -1f), 120f);
        float deckTop = Mathf.Max(1.4f, GetUnscaledTerrainHeight(shore.x, shore.y) + 0.25f);
        // Start the deck where the beach rises to deck height so it meets the ground flush
        float landEnd = shore.y;
        while (landEnd < shore.y + 15f && GetUnscaledTerrainHeight(shore.x, landEnd + 0.5f) < deckTop - 0.05f) landEnd += 0.5f;
        landEnd += 1f * K;
        float seaEnd = shore.y - 80f * K;
        float pierLen = (landEnd - seaEnd) / K;     // pig-size units from here on
        float pierW = 8f;
        float deckThick = 0.8f;
        RegisterFootprint(new Vector2(shore.x, (landEnd + seaEnd) * 0.5f), new Vector2(pierW, pierLen), 0f, rockMat);
        GameObject pier = new GameObject("Dusty_Pier");
        pier.transform.SetParent(mapRoot, false);
        pier.transform.localPosition = new Vector3(shore.x * mapScale, 0f, (landEnd + seaEnd) * 0.5f * mapScale);
        CreateBox(pier.transform, "PierDeck", new Vector3(0f, (deckTop - deckThick * 0.5f) * propScale, 0f), new Vector3(pierW * propScale, deckThick * propScale, pierLen * propScale), rockMat);
        for (float z = seaEnd + 2f * K; z < shore.y; z += 8f * K)
        {
            float seabed = GetUnscaledTerrainHeight(shore.x, z);
            float pileTop = deckTop - deckThick;
            float pileBottom = seabed - 1f;
            for (int side = -1; side <= 1; side += 2)
            {
                float localZ = (z - (landEnd + seaEnd) * 0.5f) * mapScale;
                CreateBox(pier.transform, "PierPile", new Vector3(side * (pierW * 0.5f - 0.6f) * propScale, (pileTop + pileBottom) * 0.5f * propScale, localZ),
                    new Vector3(0.9f * propScale, (pileTop - pileBottom) * propScale, 0.9f * propScale), rockMat);
                CreateBox(pier.transform, "PierBollard", new Vector3(side * (pierW * 0.5f - 0.6f) * propScale, (deckTop + 0.4f) * propScale, localZ),
                    new Vector3(0.6f * propScale, 0.8f * propScale, 0.6f * propScale), roofDarkMat);
            }
        }
    }

    /// <summary>A gantry crane: four legs a pig can run between, a top beam and a boom reaching out toward local +Z.</summary>
    private void CreateDockCrane(Vector2 unscaledPos, float rotY)
    {
        RegisterFootprint(unscaledPos, new Vector2(14f, 12f), rotY, roofDarkMat);
        float wx = unscaledPos.x * mapScale, wz = unscaledPos.y * mapScale;
        GameObject crane = new GameObject("Dusty_Crane");
        crane.transform.SetParent(mapRoot, false);
        crane.transform.localPosition = new Vector3(wx, Mathf.Max(0f, GetWorldHeight(wx, wz)), wz);
        crane.transform.localRotation = Quaternion.Euler(0f, rotY, 0f);

        float legH = 26f * propScale, legT = 0.9f * propScale;
        float hx = 6f * propScale, hz = 5f * propScale;
        for (int i = 0; i < 4; i++)
            CreateBox(crane.transform, "CraneLeg", new Vector3((i < 2 ? -hx : hx), legH * 0.5f - 1f, (i % 2 == 0 ? -hz : hz)), new Vector3(legT, legH + 2f, legT), wallYellowMat);
        CreateBox(crane.transform, "CraneBeam", new Vector3(0f, legH, 0f), new Vector3(hx * 2f + legT, 1.4f * propScale, hz * 2f + legT), wallYellowMat);
        CreateBox(crane.transform, "CraneCab", new Vector3(0f, legH - 1.6f * propScale, hz), new Vector3(3f * propScale, 2.2f * propScale, 3f * propScale), roofDarkMat);
        CreateBox(crane.transform, "CraneBoom", new Vector3(0f, legH + 0.4f * propScale, hz + 15f * propScale), new Vector3(1.6f * propScale, 1.2f * propScale, 30f * propScale), wallYellowMat);
    }

    private void CreateShippingContainer(Vector2 unscaledPos, float rotY, int stackLevel, Material mat)
    {
        // 20 ft container: 6.1 x 2.4 x 2.6 m
        float len = 13.5f, wid = 5.4f, hgt = 5.75f;
        if (stackLevel == 0) RegisterFootprint(unscaledPos, new Vector2(len, wid), rotY, mat);

        float wx = unscaledPos.x * mapScale;
        float wz = unscaledPos.y * mapScale;
        GameObject box = new GameObject("ShippingContainer");
        box.transform.SetParent(mapRoot, false);
        box.transform.localPosition = new Vector3(wx, GetWorldHeight(wx, wz) + stackLevel * hgt * propScale, wz);
        box.transform.localRotation = Quaternion.Euler(0f, rotY, 0f);
        CreateBox(box.transform, "ContainerBody", new Vector3(0f, hgt * 0.5f * propScale, 0f), new Vector3(len * propScale, hgt * propScale, wid * propScale), mat);

        // Corrugated ribs and door frames (visual only)
        for (int i = -2; i <= 2; i++)
        {
            GameObject rib = CreateBox(box.transform, "ContainerRib", new Vector3(i * len * 0.2f * propScale, hgt * 0.5f * propScale, 0f),
                new Vector3(0.18f * propScale, hgt * 0.96f * propScale, wid * 1.03f * propScale), roofDarkMat);
            RemoveDecorCollider(rib);
        }
    }

    // ======================== UNNAMED COUNTRYSIDE LANDMARKS ========================
    // IDs below are generation/debug labels, never entries in Pois or HUD location names.
    private enum LandmarkKind { Farmstead, Barn, Cabin, GasStation, Shed, Ruins, Campsite, Lookout, Diner, HouseCluster, Watchtower, HillRuins, RockLedge }
    private struct LandmarkDefinition
    {
        public string id;
        public Vector2 anchor;
        public LandmarkKind kind;
        public float rotation;
        public int chestTarget;
        public LandmarkDefinition(string id, float x, float z, LandmarkKind kind, float rotation, int chestTarget)
        {
            this.id = id; anchor = new Vector2(x, z); this.kind = kind;
            this.rotation = rotation; this.chestTarget = chestTarget;
        }
    }
    private static readonly LandmarkDefinition[] LANDMARK_DEFINITIONS =
    {
        new LandmarkDefinition("NW_Farm", -560f, 390f, LandmarkKind.Farmstead, 180f, 2),
        new LandmarkDefinition("North_Barn", -365f, 390f, LandmarkKind.Barn, 180f, 2),
        new LandmarkDefinition("Ranger_Cabin", -350f, 210f, LandmarkKind.Cabin, 90f, 1),
        new LandmarkDefinition("West_Fuel", -575f, -20f, LandmarkKind.GasStation, 0f, 2),
        new LandmarkDefinition("West_Shed", -525f, -230f, LandmarkKind.Shed, 90f, 1),
        new LandmarkDefinition("SW_Ruins", -405f, -325f, LandmarkKind.Ruins, 0f, 1),
        new LandmarkDefinition("River_Camp", -185f, -285f, LandmarkKind.Campsite, 90f, 2),
        new LandmarkDefinition("North_Lookout", -20f, 185f, LandmarkKind.Lookout, 180f, 1),
        new LandmarkDefinition("NE_Cabin", 145f, 205f, LandmarkKind.Cabin, 180f, 1),
        new LandmarkDefinition("NE_Farm", 435f, 425f, LandmarkKind.Farmstead, 180f, 2),
        new LandmarkDefinition("East_Fuel", 235f, 90f, LandmarkKind.GasStation, 90f, 2),
        new LandmarkDefinition("Bridge_Diner", -120f, 220f, LandmarkKind.Diner, 90f, 2),
        new LandmarkDefinition("South_Barn", 330f, -510f, LandmarkKind.Barn, 0f, 2),
        new LandmarkDefinition("South_Lookout", 100f, -270f, LandmarkKind.Lookout, 0f, 1),
        new LandmarkDefinition("SE_Shed", 300f, -290f, LandmarkKind.Shed, 90f, 1),
        new LandmarkDefinition("Coast_Ruins", -530f, -390f, LandmarkKind.Ruins, 0f, 1),
        new LandmarkDefinition("NW_Homes", -580f, 430f, LandmarkKind.HouseCluster, 180f, 3),
        new LandmarkDefinition("North_Homes", -340f, 300f, LandmarkKind.HouseCluster, 90f, 3),
        new LandmarkDefinition("NE_Homes", 325f, 465f, LandmarkKind.HouseCluster, 180f, 3),
        new LandmarkDefinition("East_Homes", 510f, 340f, LandmarkKind.HouseCluster, -90f, 3),
        new LandmarkDefinition("West_Cabin", -600f, -130f, LandmarkKind.Cabin, 90f, 1),
        new LandmarkDefinition("East_Cabin", 490f, 150f, LandmarkKind.Cabin, -90f, 1),
        new LandmarkDefinition("SE_Farm", 270f, -75f, LandmarkKind.Farmstead, 0f, 2),
        new LandmarkDefinition("South_Cabin", 0f, -340f, LandmarkKind.Cabin, 90f, 1),
        new LandmarkDefinition("West_Farm", -440f, -100f, LandmarkKind.Farmstead, 0f, 2),
        new LandmarkDefinition("North_Shed", -570f, 220f, LandmarkKind.Shed, 90f, 1),
        new LandmarkDefinition("NE_Shed", 100f, 250f, LandmarkKind.Shed, 180f, 1),
        new LandmarkDefinition("East_Shed", 400f, -160f, LandmarkKind.Shed, -90f, 1),
        new LandmarkDefinition("South_Farm", 410f, -530f, LandmarkKind.Farmstead, 0f, 2),
        new LandmarkDefinition("SW_Cabin", -400f, -420f, LandmarkKind.Cabin, 90f, 1),
        new LandmarkDefinition("West_Homes", -580f, 80f, LandmarkKind.HouseCluster, 90f, 3),
        new LandmarkDefinition("South_Homes", 270f, -410f, LandmarkKind.HouseCluster, 0f, 3),
        new LandmarkDefinition("North_Farm", -240f, 450f, LandmarkKind.Farmstead, 180f, 2),
        new LandmarkDefinition("SE_Cabin", 300f, -160f, LandmarkKind.Cabin, 0f, 1)
    };
    private struct LandmarkSite
    {
        public int definition;
        public Vector2 center;
        public float height, rotation;
    }
    private readonly List<LandmarkSite> landmarkSites = new List<LandmarkSite>();
    private const float LANDMARK_RADIUS_PIG = 36f;   // encloses the whole compound, including props and door approaches

    // Integrate height into existing compounds, preserving the 25 accepted sites and house/loot budgets.
    private static LandmarkKind HighGroundKind(LandmarkDefinition def)
    {
        switch (def.id)
        {
            case "North_Lookout": case "South_Lookout": case "Ranger_Cabin": case "NE_Cabin": return LandmarkKind.Watchtower;
            case "SW_Ruins": case "Coast_Ruins": case "River_Camp": return LandmarkKind.HillRuins;
            case "West_Cabin": case "East_Cabin": case "SE_Shed": return LandmarkKind.RockLedge;
            default: return def.kind;
        }
    }

    private static bool IsHighGround(LandmarkKind kind) => kind == LandmarkKind.Watchtower || kind == LandmarkKind.HillRuins || kind == LandmarkKind.RockLedge;

    /// <summary>Fixed anchors and a fixed-order spiral; consumes no Unity Random and samples town-only terrain.</summary>
    private void PlanLandmarks()
    {
        System.Diagnostics.Stopwatch timer = System.Diagnostics.Stopwatch.StartNew();
        landmarkSites.Clear();
        poiFlatZones = townFlatZones;
        float radius = LANDMARK_RADIUS_PIG * K;
        float gap = 60f / mapScale;   // 60 world meters between site edges and named POI edges / other sites
        PoiInfo[] pois = Pois;

        bool Valid(Vector2 p, LandmarkKind kind, out float height)
        {
            height = 0f;
            for (int i = 0; i < pois.Length; i++)
                if (Vector2.Distance(p, pois[i].center) < pois[i].radius + gap + radius) return false;
            for (int i = 0; i < landmarkSites.Count; i++)
                if (Vector2.Distance(p, landmarkSites[i].center) < gap + radius * 2f) return false;
            if (GetDistanceToRoadNetwork(p, out _) < radius + (ROAD_FLAT_HALF_WIDTH + ROAD_BLEND_WIDTH) * K) return false;
            if (GetCoastSignedDistance(p.x, p.y) < radius + 20f) return false;
            if (riverGrid.Distance(p, out _) < RIVER_VALLEY_RADIUS + radius) return false;
            if (Vector2.Distance(p, lakeCenter) < LAKE_RADIUS + 18f * K + radius ||
                Vector2.Distance(p, pondCenter) < POND_RADIUS + 18f * K + radius) return false;

            height = GetBaseTerrainHeight(p.x, p.y, out _, out _);
            float lo = height, hi = height;
            for (int k = 0; k < 8; k++)
            {
                float a = k * Mathf.PI * 0.25f;
                Vector2 q = p + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * radius;
                if (GetCoastSignedDistance(q.x, q.y) < 20f || riverGrid.Distance(q, out _) < RIVER_VALLEY_RADIUS) return false;
                float h = GetBaseTerrainHeight(q.x, q.y, out _, out _);
                lo = Mathf.Min(lo, h); hi = Mathf.Max(hi, h);
            }
            if (lo < 2.2f || hi - lo > 2f) return false;
            if (kind == LandmarkKind.Diner)
            {
                // Identify river crossings from road paths before BuildRoadGrades creates bridgeSpans.
                float crossingDist = float.MaxValue;
                for (int r = 0; r < roadPolylines.Count; r++)
                {
                    Vector2[] poly = roadPolylines[r];
                    for (int i = 0; i < poly.Length; i++)
                        if (riverGrid.Distance(poly[i], out _) < (RIVER_HALF_WIDTH + RIVER_BANK_WIDTH * 0.8f) * K)
                            crossingDist = Mathf.Min(crossingDist, Vector2.Distance(p, poly[i]));
                }
                if (crossingDist > 110f) return false;
            }
            return true;
        }

        for (int d = 0; d < LANDMARK_DEFINITIONS.Length; d++)
        {
            LandmarkDefinition definition = LANDMARK_DEFINITIONS[d];
            bool placed = false;
            // Ring 0 is the original anchor. The square spiral thereafter visits each boundary once, clockwise.
            for (int ring = 0; ring <= 12 && !placed; ring++)
            {
                int count = ring == 0 ? 1 : ring * 8;
                for (int step = 0; step < count; step++)
                {
                    int x = 0, z = 0;
                    if (ring > 0)
                    {
                        int edge = step / (2 * ring), along = step % (2 * ring);
                        if (edge == 0) { x = -ring + along; z = -ring; }
                        else if (edge == 1) { x = ring; z = -ring + along; }
                        else if (edge == 2) { x = ring - along; z = ring; }
                        else { x = -ring; z = ring - along; }
                    }
                    Vector2 p = definition.anchor + new Vector2(x, z) * 10f;
                    if (!Valid(p, definition.kind, out float height)) continue;
                    float rotation = definition.rotation;
                    if (definition.kind == LandmarkKind.Diner || definition.kind == LandmarkKind.GasStation)
                    {
                        // Point the diner door, or the gas canopy (+local X), toward the nearest road.
                        roadGrid.Nearest(p, out int road, out int segment, out float t);
                        Vector2 nearest = Vector2.Lerp(roadPolylines[road][segment], roadPolylines[road][segment + 1], t);
                        Vector2 toRoad = nearest - p;
                        rotation = Mathf.Atan2(toRoad.x, toRoad.y) * Mathf.Rad2Deg - (definition.kind == LandmarkKind.GasStation ? 90f : 0f);
                    }
                    // Raised ruins use the same terrain-flat-zone pipeline; the 7.2m blend makes a walkable hill.
                    if (HighGroundKind(definition) == LandmarkKind.HillRuins) height += 3f / propScale;
                    landmarkSites.Add(new LandmarkSite { definition = d, center = p, height = height, rotation = rotation });
                    Debug.Log($"[Landmarks] placed {definition.id} ({definition.kind}) map ({p.x:F1}, {p.y:F1}), height {height:F2}, {definition.chestTarget} chests");
                    placed = true;
                    break;
                }
            }
            if (!placed) Debug.LogWarning($"[Landmarks] skipped {definition.id}: no safe site near ({definition.anchor.x:F1}, {definition.anchor.y:F1})");
        }

        List<TerrainFlatZone> zones = new List<TerrainFlatZone>(townFlatZones);
        for (int i = 0; i < landmarkSites.Count; i++)
            zones.Add(new TerrainFlatZone(landmarkSites[i].center, radius, 16f * K, landmarkSites[i].height));
        poiFlatZones = zones.ToArray();
        Debug.Log($"[Landmarks] planned {landmarkSites.Count}/{LANDMARK_DEFINITIONS.Length} sites before road grades; {radius:F1} map-unit pads, fixed-order placement in {timer.ElapsedMilliseconds} ms");
    }

    private void BuildLandmarks()
    {
        // Reused ruin/decor helpers may draw Random. Keep their draws local to this phase.
        Random.State previous = Random.state;
        Random.InitState(seed ^ 0x4C414E44);
        int firstChest = lootChests.Count;
        try
        {
            for (int i = 0; i < landmarkSites.Count; i++)
            {
                LandmarkSite site = landmarkSites[i];
                LandmarkDefinition def = LANDMARK_DEFINITIONS[site.definition];
                int chestStart = lootChests.Count;
                Quaternion rotation = Quaternion.Euler(0f, site.rotation, 0f);
                Vector2 At(float x, float z)
                {
                    Vector3 offset = rotation * new Vector3(x * K, 0f, z * K);
                    return site.center + new Vector2(offset.x, offset.z);
                }
                Vector3 World(float x, float z)
                {
                    Vector2 p = At(x, z);
                    return new Vector3(p.x * mapScale, GetWorldHeight(p.x * mapScale, p.y * mapScale), p.y * mapScale);
                }
                void House(float x, float z, Vector2 size, bool porch, int stories, int chests, Material walls, Material roof, string suffix, bool roofAccess = false)
                {
                    CreateFortniteHouse(At(x, z), size, 6.8f, site.rotation, walls, roof, "Landmark_" + def.id + suffix,
                        porch, false, stories, chests, roofAccess: roofAccess, minimumFootprintScale: 0.5f);
                }
                Transform Props()
                {
                    GameObject obj = new GameObject("Landmark_" + def.id + "_Props");
                    obj.transform.SetParent(mapRoot, false);
                    obj.transform.localPosition = World(0f, 0f);
                    obj.transform.localRotation = rotation;
                    return obj.transform;
                }
                if (HighGroundKind(def) == LandmarkKind.Watchtower)
                {
                    CreateFortniteHouse(site.center, new Vector2(14f, 13f), 6.8f, site.rotation, trunkMat, floorWoodMat,
                        "Landmark_" + def.id + "_Watchtower", false, false, 3, 1, roofAccess: true, roofChest: true, roofOnlyLoot: true);
                    Transform tower = mapRoot.GetChild(mapRoot.childCount - 1);
                    tower.gameObject.AddComponent<PigCoverProp>().type = PigCoverProp.PropType.Watchtower;
                }
                else if (def.kind == LandmarkKind.HouseCluster)
                {
                    // Three compact homes around an open court. Door approaches clear the other footprints;
                    // all roof corners and nav exits fit inside the existing 36-pig-unit site radius.
                    House(-14f, -9f, new Vector2(8f, 7f), true, 1, 1, wallTanMat, roofRedMat, "_Home_A");
                    House(14f, -9f, new Vector2(8f, 7f), true, 1, 1, wallBlueMat, roofDarkMat, "_Home_B");
                    House(0f, 17f, new Vector2(8f, 7f), true, 1, 1, wallWhiteMat, roofGreenMat, "_Home_C");
                }
                else if (def.kind == LandmarkKind.Farmstead)
                {
                    House(-10f, 0f, new Vector2(12f, 11f), true, 1, 1, wallWhiteMat, roofRedMat, "_House");
                    House(18f, 8f, new Vector2(8f, 7f), true, 1, 1, trunkMat, roofDarkMat, "_Shed");
                }
                else if (def.kind == LandmarkKind.Barn)
                {
                    House(0f, 0f, new Vector2(18f, 14f), true, 2, 2, wallBrickMat, roofDarkMat, "_Barn");
                }
                else if (def.kind == LandmarkKind.Cabin || def.kind == LandmarkKind.Shed)
                {
                    bool cabin = def.kind == LandmarkKind.Cabin;
                    House(0f, 0f, cabin ? new Vector2(10f, 9f) : new Vector2(8f, 7f), true, 1, 1,
                        cabin ? trunkMat : trunkDarkMat, roofGreenMat, cabin ? "_Cabin" : "_Shed");
                }
                else if (def.kind == LandmarkKind.Lookout)
                {
                    House(0f, 0f, new Vector2(14f, 13f), false, 2, 1, trunkMat, roofGreenMat, "_Lookout", true);
                }
                else if (def.kind == LandmarkKind.Diner)
                {
                    House(0f, 0f, new Vector2(12f, 10f), false, 1, 2, wallYellowMat, roofRedMat, "_Diner");
                    Transform props = Props();
                    CreateBox(props, "DinerRoofStripe", new Vector3(0f, 4.0f, 0f), new Vector3(10.8f, 0.35f, 0.5f), trimWhiteMat);
                }
                else if (def.kind == LandmarkKind.GasStation)
                {
                    // The shop door faces local +Z. Keep its front approach and the canopy's center aisle open.
                    House(-9f, -2f, new Vector2(10f, 9f), false, 1, 2, wallWhiteMat, roofRedMat, "_Shop");
                    Transform props = Props();
                    Vector2 canopy = At(15f, 0f);
                    RegisterFootprint(canopy, new Vector2(15f, 24f), site.rotation, roofRedMat);
                    const float canopyH = 3.3f;
                    CreateBox(props, "FuelCanopy", new Vector3(15f * propScale, canopyH, 0f), new Vector3(15f * propScale, 0.3f, 24f * propScale), roofRedMat);
                    for (int corner = 0; corner < 4; corner++)
                        CreateBox(props, "CanopyPillar", new Vector3((15f + (corner < 2 ? -6.5f : 6.5f)) * propScale, canopyH * .5f,
                            (corner % 2 == 0 ? -10.5f : 10.5f) * propScale), new Vector3(.24f, canopyH, .24f), trimWhiteMat);
                    for (int pump = -1; pump <= 1; pump += 2)
                    {
                        CreateBox(props, "FuelPump", new Vector3(15f * propScale, .65f, pump * 6f * propScale), new Vector3(.65f, 1.3f, .65f), curbRedMat);
                        CreateBox(props, "FuelPumpDisplay", new Vector3(15f * propScale - .34f, .9f, pump * 6f * propScale), new Vector3(.04f, .32f, .4f), roofDarkMat);
                    }
                }
                else if (def.kind == LandmarkKind.Campsite)
                {
                    House(-10f, 0f, new Vector2(8f, 7f), true, 1, 1, trunkMat, roofGreenMat, "_Hut");
                    Transform props = Props();
                    for (int rv = -1; rv <= 1; rv += 2)
                    {
                        Vector2 p = At(12f, rv * 13f);
                        RegisterFootprint(p, new Vector2(12f, 6f), site.rotation, wallWhiteMat);
                        CreateBox(props, "RVBody", new Vector3(12f * propScale, 1.0f, rv * 13f * propScale), new Vector3(12f * propScale, 2f, 6f * propScale), wallWhiteMat);
                        CreateBox(props, "RVWindow", new Vector3(12f * propScale, 1.35f, (rv * 13f - rv * 3.05f) * propScale), new Vector3(2.6f, .65f, .05f), roofDarkMat);
                        for (int wheel = -1; wheel <= 1; wheel += 2)
                            CreateBox(props, "RVWheel", new Vector3((12f + wheel * 3.5f) * propScale, .25f, (rv * 13f - rv * 3f) * propScale), new Vector3(.7f, .6f, .24f), roofDarkMat);
                    }
                    CreateLootChest(props, new Vector3(8f * propScale, .05f, 0f));
                }
                else if (def.kind == LandmarkKind.Ruins)
                {
                    Transform props = Props();
                    CreateLootChest(props, new Vector3(0f, .05f, 0f));
                }
                if (HighGroundKind(def) == LandmarkKind.HillRuins)
                {
                    Transform props = Props();
                    props.gameObject.name += "_HillRuins";
                    props.gameObject.AddComponent<PigCoverProp>().type = PigCoverProp.PropType.HillRuins;
                    bool camp = def.kind == LandmarkKind.Campsite;
                    // Camp retains its hut and RVs. Its ruin pocket sits outside their footprints and door approaches.
                    Vector3 offset = camp ? new Vector3(-9f, 0f, -8.5f) : Vector3.zero;
                    props.localPosition += rotation * offset;
                    Vector2 ruinCenter = new Vector2(props.position.x, props.position.z) / mapScale;
                    RegisterFootprint(ruinCenter, new Vector2(camp ? 12f : 28f, camp ? 12f : 28f), site.rotation, wallBrickMat);
                    float edge = camp ? 2.1f : 4.5f;
                    for (int side = 0; side < 2; side++)
                    {
                        GameObject wall = new GameObject("HillRuinWall");
                        wall.transform.SetParent(props, false);
                        wall.transform.localPosition = side == 0 ? new Vector3(-edge, 0f, 0f) : new Vector3(0f, 0f, -edge);
                        wall.transform.localRotation = Quaternion.Euler(0f, side == 0 ? 90f : 0f, 0f);
                        CreateRuinWall(wall.transform, false); // keep the center and both approach routes open
                    }
                    PigBuildingNav nav = new PigBuildingNav("Landmark_" + def.id + "_Ruins", props, camp ? 5.4f : 12.6f, camp ? 5.4f : 12.6f, 2.5f, 0f, 3f, 1);
                    int middle = nav.AddNode(props.TransformPoint(Vector3.zero), 0);
                    float exitDistance = camp ? 3f : 7f;
                    int south = nav.AddNode(props.TransformPoint(new Vector3(0f, 0f, exitDistance)), -1);
                    int east = nav.AddNode(props.TransformPoint(new Vector3(exitDistance, 0f, 0f)), -1);
                    nav.Link(middle, south); nav.Link(middle, east); nav.rooms.Add(middle);
                    nav.exits.Add(south); nav.exits.Add(east); buildingNavs.Add(nav);
                }
                else if (HighGroundKind(def) == LandmarkKind.RockLedge)
                {
                    Transform props = Props(); props.gameObject.name += "_RockLedge";
                    props.gameObject.AddComponent<PigCoverProp>().type = PigCoverProp.PropType.RockLedge;
                    props.localPosition += rotation * new Vector3(10f, 0f, 0f);
                    Vector2 ledgeCenter = new Vector2(props.position.x, props.position.z) / mapScale;
                    RegisterFootprint(ledgeCenter, new Vector2(6f / propScale, 14f / propScale), site.rotation, rockMat);
                    // Five 2.8m-deep treads and 0.7m rises. A 2.5m aisle separates rock from the cabin wall.
                    for (int step = 0; step < 5; step++)
                    {
                        float height = (step + 1) * .7f;
                        CreateBox(props, "RockStep_" + step, new Vector3(0f, height * .5f - .02f, 5.6f - step * 2.8f),
                            new Vector3(6f, height + .04f, 2.8f), rockMat);
                    }
                }
                int made = lootChests.Count - chestStart;
                if (IsHighGround(HighGroundKind(def)))
                    Debug.Log($"[HighGround] {def.id} ({HighGroundKind(def)}) map ({site.center.x:F1},{site.center.y:F1}); base {GetWorldHeight(site.center.x * mapScale, site.center.y * mapScale):F2}m; {made} chests");
                if (made != def.chestTarget)
                    Debug.LogError($"[Landmarks] {def.id}: expected {def.chestTarget} chests, built {made}");
                Debug.Log($"[Landmarks] built {def.id} map ({site.center.x:F1}, {site.center.y:F1}): {made}/{def.chestTarget} chests, indices {chestStart}..{lootChests.Count - 1}");
            }
        }
        finally { Random.state = previous; }
        Debug.Log($"[Landmarks] total {landmarkSites.Count} sites, {lootChests.Count - firstChest} chests; town chests retain their order");
        int highSpots = 0;
        foreach (LandmarkSite site in landmarkSites) if (IsHighGround(HighGroundKind(LANDMARK_DEFINITIONS[site.definition]))) highSpots++;
        Debug.Log($"[HighGround] {highSpots} spots; towers use roof-only loot and existing ramp/nav; raised ruins have open approaches; ledges use 0.7m jump steps.");
        if (highSpots < 8) Debug.LogWarning("[HighGround] Fewer than eight safe sites; review anchors without relaxing clearances.");
    }

    // ======================== COVER & HIDING BUSHES ========================
    // Solid cover (rock clusters, hedges, fences, broken brick walls) and Fortnite-style hiding bushes, mostly along the
    // routes between towns so open fields have something to fight around. Generated after the loot chests so their
    // positions (and indices) don't change.

    private const int COVER_TARGET = 275;
    private const int BUSH_PATCH_TARGET = 45;
    private const int BUSH_MAX = 90;
    private Mesh bushLobeMesh;

    // Conservative ground-plane distance to a solid, yaw-only box. Bushes, trees, doors and triggers aren't counted.
    private struct HardCoverFootprint
    {
        public Vector2 center, right, forward, half;
        public float Distance(Vector2 p)
        {
            Vector2 d = p - center;
            float x = Mathf.Max(0f, Mathf.Abs(Vector2.Dot(d, right)) - half.x);
            float z = Mathf.Max(0f, Mathf.Abs(Vector2.Dot(d, forward)) - half.y);
            return Mathf.Sqrt(x * x + z * z);
        }
    }
    private readonly List<HardCoverFootprint> fieldHardCover = new List<HardCoverFootprint>();
    private readonly Dictionary<Vector2Int, List<int>> fieldCoverCells = new Dictionary<Vector2Int, List<int>>();
    private const float FIELD_COVER_CELL = 25f;
    private int fieldCoverGroups, fieldCompactGroups, openFieldSamples;
    private float fieldCoverageBefore, fieldCoverageAfter;

    private void CollectHardCover(Transform parent, bool markedOnly = true)
    {
        foreach (BoxCollider box in parent.GetComponentsInChildren<BoxCollider>(true))
        {
            if (!box.enabled || box.isTrigger || box.gameObject.name == "DoorLeaf" || (markedOnly && box.GetComponentInParent<PigCoverProp>(true) == null)) continue;
            Transform t = box.transform;
            Vector3 scale = t.lossyScale;
            // Only geometry that actually shields a pig: >=0.9m height and >=body width in one horizontal axis.
            if (box.size.y * Mathf.Abs(scale.y) < .9f || Mathf.Abs(Vector3.Dot(t.up, Vector3.up)) < .999f ||
                Mathf.Max(box.size.x * Mathf.Abs(scale.x), box.size.z * Mathf.Abs(scale.z)) < 1.36f) continue;
            Vector3 c = t.TransformPoint(box.center);
            float ground = GetWorldHeight(c.x, c.z);
            float halfHeight = box.size.y * Mathf.Abs(scale.y) * .5f;
            if (c.y - halfHeight > ground + .5f || c.y + halfHeight < ground + .9f) continue;
            Vector3 right = t.right, forward = t.forward;
            HardCoverFootprint footprint = new HardCoverFootprint
            {
                center = new Vector2(c.x, c.z), right = new Vector2(right.x, right.z), forward = new Vector2(forward.x, forward.z),
                half = new Vector2(box.size.x * Mathf.Abs(scale.x), box.size.z * Mathf.Abs(scale.z)) * .5f
            };
            int index = fieldHardCover.Count;
            fieldHardCover.Add(footprint);
            // Every box within 25m of a point is present in that point's cell. Dictionary enumeration is never used.
            Vector2 extent = new Vector2(Mathf.Abs(footprint.right.x) * footprint.half.x + Mathf.Abs(footprint.forward.x) * footprint.half.y,
                Mathf.Abs(footprint.right.y) * footprint.half.x + Mathf.Abs(footprint.forward.y) * footprint.half.y) + Vector2.one * 25.01f;
            for (int z = Mathf.FloorToInt((footprint.center.y - extent.y) / FIELD_COVER_CELL); z <= Mathf.FloorToInt((footprint.center.y + extent.y) / FIELD_COVER_CELL); z++)
                for (int x = Mathf.FloorToInt((footprint.center.x - extent.x) / FIELD_COVER_CELL); x <= Mathf.FloorToInt((footprint.center.x + extent.x) / FIELD_COVER_CELL); x++)
                {
                    Vector2Int key = new Vector2Int(x, z);
                    if (!fieldCoverCells.TryGetValue(key, out List<int> entries)) { entries = new List<int>(); fieldCoverCells.Add(key, entries); }
                    entries.Add(index);
                }
        }
    }
    private float HardCoverDistance(Vector2 mapPoint, bool exactBeyondTarget = false)
    {
        float best = float.MaxValue;
        Vector2 world = mapPoint * mapScale;
        Vector2Int key = new Vector2Int(Mathf.FloorToInt(world.x / FIELD_COVER_CELL), Mathf.FloorToInt(world.y / FIELD_COVER_CELL));
        if (fieldCoverCells.TryGetValue(key, out List<int> entries))
            for (int i = 0; i < entries.Count; i++) best = Mathf.Min(best, fieldHardCover[entries[i]].Distance(world));
        if (exactBeyondTarget && best > 25f)
            for (int i = 0; i < fieldHardCover.Count; i++) best = Mathf.Min(best, fieldHardCover[i].Distance(world));
        return best;
    }
    private bool IsOpenField(Vector2 p)
    {
        if (GetUnscaledTerrainHeight(p.x, p.y) < 2.2f || GetCoastSignedDistance(p.x, p.y) < 10f / mapScale) return false;
        if (Vector2.Distance(p, lakeCenter) < LAKE_RADIUS + 14f * K || Vector2.Distance(p, pondCenter) < POND_RADIUS + 10f * K) return false;
        if (riverGrid.Distance(p, out _) < (RIVER_HALF_WIDTH + RIVER_BANK_WIDTH) * K + 2f / mapScale) return false;
        if (GetDistanceToRoadNetwork(p, out _) < 3.5f / mapScale || IsInsideAnyBuildingFootprint(p, 2f / mapScale)) return false;
        foreach (PoiInfo poi in Pois) if (Vector2.Distance(p, poi.center) < poi.radius) return false;
        if (Vector2.Distance(p, loneLodgeCenter) < LONE_LODGE_FOREST_RADIUS * K) return false;
        for (int i = 0; i < FOREST_PATCHES.Length; i++) if (ForestDensity(p, i) > .15f) return false;
        return true;
    }
    private struct FieldPiece
    {
        public Vector2 offset, size;
        public float yaw, height, baseY, builtHeight;
        public Material material;
        public FieldPiece(float x, float z, float w, float l, float h, float yaw, Material material)
        {
            offset = new Vector2(x, z); size = new Vector2(w, l); height = h; this.yaw = yaw;
            this.material = material; baseY = builtHeight = 0f;
        }
    }
    private bool CreateFieldCoverGroup(Transform parent, Vector2 p, int variant, float yaw)
    {
        FieldPiece[] pieces;
        switch (variant)
        {
            case 0: pieces = new[] { new FieldPiece(-2f, 0f, 4f, .55f, 2.15f, 0f, rockMat), new FieldPiece(3f, 3f, 3.2f, .55f, .95f, 90f, rockMat) }; break;
            case 1: pieces = new[] { new FieldPiece(-1.6f, 0f, 3.2f, 2.4f, 2.15f, 0f, rockMat), new FieldPiece(3f, 2.2f, 2.4f, 2.2f, 2.05f, 0f, rockMat), new FieldPiece(1f, -3.4f, 2.4f, 1.2f, .95f, 0f, rockMat) }; break;
            case 2: pieces = new[] { new FieldPiece(-2f, 0f, 3.2f, 1.6f, 2.05f, 0f, wallYellowMat), new FieldPiece(2.5f, 0f, 2.2f, 1.5f, .95f, 0f, wallYellowMat), new FieldPiece(0f, 3.4f, 5f, .3f, .95f, 0f, trunkMat) }; break;
            case 3: pieces = new[] { new FieldPiece(-2.2f, 0f, 2f, 2f, 2.15f, 0f, trunkMat), new FieldPiece(2.2f, 0f, 2f, 2f, 2.15f, 0f, trunkMat), new FieldPiece(0f, -3.6f, 4.2f, .8f, .95f, 0f, trunkDarkMat) }; break;
            case 6: pieces = new[] { new FieldPiece(-1.7f, 0f, 1.6f, .45f, 1.9f, 0f, rockMat), new FieldPiece(1.7f, 0f, 1.6f, .45f, 1.9f, 0f, rockMat) }; break;
            case 4: pieces = new[] { new FieldPiece(-2f, 0f, 3.8f, .5f, 2.15f, 0f, wallBrickMat), new FieldPiece(3f, 3f, 3.2f, .5f, .95f, 90f, wallBrickMat) }; break;
            default: pieces = new[] { new FieldPiece(-1.5f, 0f, 4.2f, .8f, .95f, 0f, trunkDarkMat), new FieldPiece(3f, 3f, 3.2f, .3f, .95f, 90f, trunkMat) }; break;
        }
        Quaternion groupRotation = Quaternion.Euler(0f, yaw, 0f);
        Vector3 center = new Vector3(p.x * mapScale, GetWorldHeight(p.x * mapScale, p.y * mapScale), p.y * mapScale);
        // Validate every footprint corner before creating anything; bases extend into ground, never float.
        for (int i = 0; i < pieces.Length; i++)
        {
            FieldPiece piece = pieces[i];
            Quaternion rotation = groupRotation * Quaternion.Euler(0f, piece.yaw, 0f);
            Vector3 c = center + groupRotation * new Vector3(piece.offset.x, 0f, piece.offset.y);
            float lo = GetWorldHeight(c.x, c.z), hi = lo;
            for (int corner = 0; corner < 4; corner++)
            {
                Vector3 q = c + rotation * new Vector3((corner < 2 ? -1f : 1f) * piece.size.x * .5f, 0f, (corner % 2 == 0 ? -1f : 1f) * piece.size.y * .5f);
                float h = GetWorldHeight(q.x, q.z); lo = Mathf.Min(lo, h); hi = Mathf.Max(hi, h);
            }
            if (hi - lo > (piece.height < 1.2f ? .15f : 2.5f - piece.height)) return false;
            piece.baseY = lo - center.y - .03f;
            piece.builtHeight = hi - lo + piece.height + .03f;
            pieces[i] = piece;
        }
        GameObject group = new GameObject($"FieldCover_{fieldCoverGroups}_{variant}");
        group.transform.SetParent(parent, false); group.transform.localPosition = center; group.transform.localRotation = groupRotation;
        PigCoverProp.PropType[] types = { PigCoverProp.PropType.StoneWall, PigCoverProp.PropType.RockCluster, PigCoverProp.PropType.HayBales, PigCoverProp.PropType.Crates, PigCoverProp.PropType.Ruin, PigCoverProp.PropType.FallenLog, PigCoverProp.PropType.RockCluster };
        group.AddComponent<PigCoverProp>().type = types[variant];
        foreach (FieldPiece piece in pieces)
        {
            GameObject box = CreateBox(group.transform, piece.height < 1.2f ? "HalfCover" : "FullCover",
                new Vector3(piece.offset.x, piece.baseY + piece.builtHeight * .5f, piece.offset.y), new Vector3(piece.size.x, piece.builtHeight, piece.size.y), piece.material);
            box.transform.localRotation = Quaternion.Euler(0f, piece.yaw, 0f);
        }
        CollectHardCover(group.transform);
        return true;
    }

    private void GenerateCoverAndBushes()
    {
        GameObject coverFolder = new GameObject("Cover");
        coverFolder.transform.SetParent(mapRoot, false);
        GameObject bushFolder = new GameObject("HidingBushes");
        bushFolder.transform.SetParent(mapRoot, false);

        Material hedgeMat = CreateMat(new Color(0.15f, 0.43f, 0.16f), 0.12f);
        ApplyProceduralTexture(hedgeMat, MakeFortniteTexture("FN_Hedge", new Color(0.14f, 0.42f, 0.15f), new Color(0.24f, 0.55f, 0.22f), 0), new Vector2(3f, 2f));
        Material bushMat = CreateMat(new Color(0.20f, 0.52f, 0.17f), 0.1f);
        ApplyProceduralTexture(bushMat, MakeFortniteTexture("FN_Bush", new Color(0.19f, 0.50f, 0.16f), new Color(0.30f, 0.62f, 0.22f), 0), new Vector2(2f, 2f));
        Dictionary<string, Material> rockMats = new Dictionary<string, Material> { { "Rock", rockMat }, { "RockMat", rockMat } };

        forestBushCount = forestCoverCount = 0;
        // Placed pieces: x, z = unscaled center, y = clearance radius
        List<Vector3> placed = new List<Vector3>();
        PoiInfo[] pois = Pois;

        // poiClear: stay this many POI radii away from every town center
        bool IsClear(Vector2 p, float r, float roadGap, float buildingPad, float poiClear)
        {
            float ty = GetUnscaledTerrainHeight(p.x, p.y);
            if (ty < 2.2f) return false;                                                     // beaches, water
            for (int patch = 0; patch < FOREST_PATCHES.Length; patch++)
                if (Vector2.Distance(p, ForestCenter(patch)) * mapScale < FOREST_PATCHES[patch].z &&
                    ForestPath(p, patch, r * mapScale + .8f)) return false;
            for (int k = 0; k < 4; k++)
            {
                Vector2 o = p + new Vector2(k == 0 ? r : (k == 1 ? -r : 0f), k == 2 ? r : (k == 3 ? -r : 0f));
                if (Mathf.Abs(GetUnscaledTerrainHeight(o.x, o.y) - ty) > 2.5f) return false;   // too steep
            }
            if (Vector2.Distance(p, lakeCenter) < LAKE_RADIUS + 14f * K || Vector2.Distance(p, pondCenter) < POND_RADIUS + 10f * K) return false;
            if (GetDistanceToRoadNetwork(p, out _) < roadGap + r * 0.6f) return false;
            if (IsInsideAnyBuildingFootprint(p, buildingPad)) return false;
            for (int i = 0; i < pois.Length; i++)
                if (Vector2.Distance(p, pois[i].center) < pois[i].radius * poiClear + r) return false;
            if (AnyTreeWithin(p, (r + 2f * K) * (r + 2f * K))) return false;
            for (int i = 0; i < lootChests.Count; i++)
            {
                if (lootChests[i] == null) continue;
                Vector3 cp = lootChests[i].transform.position / mapScale;
                if ((new Vector2(cp.x, cp.z) - p).sqrMagnitude < (r + 4f * K) * (r + 4f * K)) return false;
            }
            for (int i = 0; i < placed.Count; i++)
            {
                float min = r + placed[i].y + 3f * K;
                if ((new Vector2(placed[i].x, placed[i].z) - p).sqrMagnitude < min * min) return false;
            }
            return true;
        }

        // Mostly beside the roads that link the towns (that's where players travel), the rest anywhere on the island
        Vector2 SamplePoint()
        {
            if (Random.value < 0.6f && roadPolylines.Count > 0)
            {
                Vector2[] road = roadPolylines[Random.Range(0, roadPolylines.Count)];
                int i = Random.Range(0, road.Length - 1);
                Vector2 dir = (road[i + 1] - road[i]).normalized;
                Vector2 side = new Vector2(-dir.y, dir.x) * (Random.value < 0.5f ? -1f : 1f);
                return road[i] + side * (Random.Range(12f, 34f) * K) + dir * (Random.Range(-3f, 3f) * K);
            }
            return new Vector2(Random.Range(-SCATTER_HALF_W, SCATTER_HALF_W), Random.Range(-SCATTER_HALF_L, SCATTER_HALF_L));
        }

        // 1. Solid cover
        int coverPlaced = 0;
        for (int attempt = 0; attempt < COVER_TARGET * 30 && coverPlaced < COVER_TARGET; attempt++)
        {
            Vector2 p = SamplePoint();
            float roll = Random.value;
            int kind = roll < 0.35f ? 0 : (roll < 0.6f ? 1 : (roll < 0.8f ? 2 : 3));   // rocks, hedge, fence, ruin
            float r = (kind == 0 ? 7f : 9f) * K;
            if (!IsClear(p, r, 8f * K, r + 3f * K, 0.8f)) continue;
            placed.Add(new Vector3(p.x, r, p.y));
            coverPlaced++;

            float rot = Random.Range(0f, 360f);
            Vector3 wpos = new Vector3(p.x * mapScale, GetUnscaledTerrainHeight(p.x, p.y) * propScale, p.y * mapScale);
            GameObject piece = new GameObject(kind == 0 ? "Cover_Rocks" : (kind == 1 ? "Cover_Hedge" : (kind == 2 ? "Cover_Fence" : "Cover_RuinWall")));
            piece.transform.SetParent(coverFolder.transform, false);
            piece.transform.localPosition = wpos;
            piece.transform.localRotation = Quaternion.Euler(0f, rot, 0f);

            piece.AddComponent<PigCoverProp>().type = (PigCoverProp.PropType)kind;
            if (kind == 0) CreateRockCluster(piece.transform, rockMats);
            else if (kind == 1) CreateHedge(piece.transform, hedgeMat);
            else if (kind == 2) CreateFence(piece.transform);
            else CreateRuinWall(piece.transform);
        }

        // 2. Bush patches (1-3 big bushes) out in the open and on the outskirts of towns, never inside a town
        int bushes = 0;
        for (int attempt = 0; attempt < BUSH_PATCH_TARGET * 40 && bushes < BUSH_MAX; attempt++)
        {
            Vector2 p = SamplePoint();
            float firstR = Random.Range(3.0f, 3.8f) / mapScale;
            if (!IsClear(p, firstR, 6f * K, firstR + 3f * K, 1f)) continue;
            int count = Random.Range(1, 4);
            Vector2 dir = Random.insideUnitCircle.normalized;
            Vector2 at = p;
            float prevR = firstR;
            for (int b = 0; b < count && bushes < BUSH_MAX; b++)
            {
                float r = b == 0 ? firstR : Random.Range(3.0f, 3.8f) / mapScale;
                if (b > 0)
                {
                    dir = (Quaternion.Euler(0f, 0f, Random.Range(-50f, 50f)) * dir).normalized;
                    at += dir * (prevR + r + 3.5f * K);   // just past the 3-unit spacing every placed piece keeps
                    if (!IsClear(at, r, 6f * K, r + 3f * K, 1f)) break;
                }
                placed.Add(new Vector3(at.x, r, at.y));
                CreateHidingBush(bushFolder.transform, at, r * mapScale, bushMat);
                bushes++;
                prevR = r;
            }
        }

        // Reuse the existing cover validator and rock/bush helpers for sparse forest-floor groups.
        for (int patch = 0; patch < FOREST_PATCHES.Length; patch++)
        {
            int made = 0;
            for (int slot = 0; slot < 9; slot++)
            for (int attempt = 0; attempt < 160; attempt++)
            {
                Vector2 p = ForestCenter(patch) + Random.insideUnitCircle * (FOREST_PATCHES[patch].z * .85f / mapScale);
                bool bush = slot >= 6;
                bool rock = !bush && slot % 2 == 1;
                float radiusM = bush ? 3f : (rock ? 5.5f : 3f);
                float radius = radiusM / mapScale;
                if (ForestDensity(p, patch) < .15f || ForestPath(p, patch, radiusM + .8f) ||
                    !ForestGroundClear(p, radiusM) || !IsClear(p, radius, 8f * K, radius + 8f * K, 1f)) continue;
                placed.Add(new Vector3(p.x, radius, p.y));
                if (bush)
                {
                    CreateHidingBush(bushFolder.transform, p, radiusM, bushMat);
                    forestBushCount++;
                }
                else
                {
                    GameObject prop = new GameObject($"Forest_{patch}_" + (rock ? "Rocks" : "FallenLog"));
                    prop.transform.SetParent(coverFolder.transform, false);
                    prop.transform.localPosition = new Vector3(p.x * mapScale, GetWorldHeight(p.x * mapScale, p.y * mapScale), p.y * mapScale);
                    prop.transform.localRotation = Quaternion.Euler(0f, Random.Range(0f, 360f), 0f);
                    prop.AddComponent<PigCoverProp>().type = rock ? PigCoverProp.PropType.RockCluster : PigCoverProp.PropType.FallenLog;
                    if (rock) CreateRockCluster(prop.transform, rockMats);
                    else CreateBox(prop.transform, "Log", new Vector3(0f, .45f, 0f), new Vector3(4.2f, .9f, 1f), trunkMat);
                    forestCoverCount++;
                }
                made++;
                break;
            }
            if (made < 9) Debug.LogWarning($"[Forests] patch {patch}: placed {made}/9 floor groups; safe clearances take priority");
        }
        // Fill only measured gaps, in a fixed-order 10m grid, through this same scatter validator.
        System.Diagnostics.Stopwatch fieldTimer = System.Diagnostics.Stopwatch.StartNew();
        fieldHardCover.Clear();
        fieldCoverCells.Clear();
        CollectHardCover(mapRoot, false);   // ground-level building walls and other solid boxes also protect fields
        List<Vector2> fieldGrid = new List<Vector2>();
        float stepMap = 10f / mapScale;
        for (float z = -SCATTER_HALF_L; z <= SCATTER_HALF_L; z += stepMap)
            for (float x = -SCATTER_HALF_W; x <= SCATTER_HALF_W; x += stepMap)
            {
                Vector2 p = new Vector2(x, z);
                if (IsOpenField(p)) fieldGrid.Add(p);
            }
        openFieldSamples = fieldGrid.Count;
        int coveredBefore = 0;
        foreach (Vector2 p in fieldGrid) if (HardCoverDistance(p) <= 25f) coveredBefore++;
        fieldCoverageBefore = openFieldSamples == 0 ? 100f : 100f * coveredBefore / openFieldSamples;
        fieldCoverGroups = fieldCompactGroups = 0;
        const int fieldGroupBudget = 600;
        // A second, compact-only pass revisits gaps after neighboring groups have been placed.
        // Golden-angle candidates reach 24m from each gap without relaxing any exclusion or increasing the budget.
        for (int pass = 0; pass < 2; pass++)
        for (int cell = 0; cell < fieldGrid.Count && fieldCoverGroups < fieldGroupBudget; cell++)
        {
            Vector2 target = fieldGrid[cell];
            if (HardCoverDistance(target) <= 25f) continue;
            for (int attempt = 0; attempt < (pass == 0 ? 68 : 96); attempt++)
            {
                bool compact = pass > 0 || attempt >= 34;
                int search = pass == 0 ? attempt % 34 : attempt;
                float groupRadius = (compact ? 3.2f : 6.5f) / mapScale;
                float angle = (cell * 137.508f + (seed % 360) + search * (pass == 0 ? 45f : 137.508f)) * Mathf.Deg2Rad;
                float radius = pass == 0 ? (search == 0 ? 0f : (search <= 8 ? 6f : (search <= 16 ? 12f : 18f))) / mapScale
                    : (6f + 6f * (search / 24)) / mapScale;
                Vector2 centerCandidate = target;
                if (compact && search == 1)
                {
                    if (Vector2.Distance(target, isletNorthCenter) < ISLET_NORTH_RADIUS) centerCandidate = isletNorthCenter;
                    else if (Vector2.Distance(target, isletSouthCenter) < ISLET_SOUTH_RADIUS) centerCandidate = isletSouthCenter;
                }
                Vector2 p = search == 0 ? target + new Vector2(18f / mapScale, 0f)
                    : (search == 1 ? centerCandidate : target + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * radius);
                if (!IsOpenField(p) || !IsClear(p, groupRadius, 7f / mapScale, groupRadius + 6f / mapScale, 1f)) continue;
                int variant = compact ? 6 : (cell + attempt) % 6;
                // Long edges generally follow contours, with deterministic orientation variation.
                Vector2 world = p * mapScale;
                float gx = GetWorldHeight(world.x + 2f, world.y) - GetWorldHeight(world.x - 2f, world.y);
                float gz = GetWorldHeight(world.x, world.y + 2f) - GetWorldHeight(world.x, world.y - 2f);
                float yaw = Mathf.Atan2(gx, gz) * Mathf.Rad2Deg + (attempt % 4) * 45f;
                if (!CreateFieldCoverGroup(coverFolder.transform, p, variant, yaw)) continue;
                placed.Add(new Vector3(p.x, groupRadius, p.y));
                fieldCoverGroups++;
                if (compact) fieldCompactGroups++;
                break;
            }
        }
        int covered20 = 0, covered25 = 0;
        List<Vector3> gaps = new List<Vector3>();
        float worst = 0f;
        foreach (Vector2 p in fieldGrid)
        {
            float distance = HardCoverDistance(p, true);
            if (distance <= 20f) covered20++;
            if (distance <= 25f) covered25++;
            else gaps.Add(new Vector3(p.x, p.y, distance));
            worst = Mathf.Max(worst, distance);
        }
        fieldCoverageAfter = openFieldSamples == 0 ? 100f : 100f * covered25 / openFieldSamples;
        Debug.Log($"[FieldCover] {fieldCoverGroups} new groups ({fieldCompactGroups} compact) / {fieldGroupBudget} budget; open land {openFieldSamples} samples on 10m grid; within 25m {fieldCoverageBefore:F3}% -> {fieldCoverageAfter:F3}% ({covered25}/{openFieldSamples}); within 20m {(openFieldSamples == 0 ? 100f : 100f * covered20 / openFieldSamples):F1}%; worst {worst:F1}m; fill+audit {fieldTimer.ElapsedMilliseconds}ms. Conservative ground-level solid-box footprints (including building walls); excludes towns, forest cores, roads and water; bushes/trees do not count.");
        gaps.Sort((a, b) => { int d = b.z.CompareTo(a.z); if (d != 0) return d; d = a.x.CompareTo(b.x); return d != 0 ? d : a.y.CompareTo(b.y); });
        for (int i = 0; i < Mathf.Min(8, gaps.Count); i++)
            Debug.Log($"[FieldCoverGap] map ({gaps[i].x:F1},{gaps[i].y:F1}), nearest counted hard cover {gaps[i].z:F1}m");
        if (covered25 < openFieldSamples) Debug.LogWarning($"[FieldCover] {openFieldSamples - covered25} open-land samples still beyond 25m; review remaining gaps and performance before relaxing safety rules or adding more cover.");
        int populated = 0;
        for (int i = 0; i < forestTreeCounts.Length; i++) if (forestTreeCounts[i] > 0) populated++;
        Debug.Log($"[Forests] {populated} populated patches + Lone Lodge; {treePositionsUnscaled.Count} total trees; {bushes + forestBushCount} total bushes ({forestBushCount} forest); {forestCoverCount} forest hard-cover groups");
        Debug.Log($"[BlitzIslandGenerator] Placed {coverPlaced + forestCoverCount + fieldCoverGroups} hard-cover groups ({fieldCoverGroups} field additions) and {bushes + forestBushCount} hiding bushes");
    }

    private void CreateRockCluster(Transform parent, Dictionary<string, Material> rockMats)
    {
        int count = Random.Range(3, 5);
        for (int i = 0; i < count; i++)
        {
            Vector2 o = Random.insideUnitCircle * 3.8f;
            float s = Random.Range(3.2f, 4.8f) * propScale * (i == 0 ? 1.15f : 0.85f);
            Vector3 local = new Vector3(o.x * propScale, 0f, o.y * propScale);
            Vector3 world = parent.TransformPoint(local);
            local.y = GetWorldHeight(world.x, world.z) - parent.position.y - 0.08f * propScale;
            Quaternion rot = Quaternion.Euler(Random.Range(0f, 8f), Random.Range(0f, 360f), Random.Range(0f, 8f));
            GameObject rock = LowPolyModelLoader.Instantiate("Rock_Boulder", parent, local, rot, new Vector3(s * 1.2f, s * 0.95f, s * 1.1f), rockMats, true);
            if (rock != null)
            {
                EnsureSolidRockColliders(rock);
            }
            else
            {
                CreateBox(parent, "CoverRock", local + Vector3.up * (s * 0.4f), new Vector3(s, s * 0.8f, s * 0.9f), rockMat);
            }
        }
    }

    private static void EnsureSolidRockColliders(GameObject rockRoot)
    {
        if (rockRoot == null) return;
        MeshFilter[] mfs = rockRoot.GetComponentsInChildren<MeshFilter>(true);
        for (int i = 0; i < mfs.Length; i++)
        {
            MeshFilter mf = mfs[i];
            if (mf == null || mf.sharedMesh == null) continue;
            MeshCollider mc = mf.GetComponent<MeshCollider>();
            if (mc == null) mc = mf.gameObject.AddComponent<MeshCollider>();
            mc.sharedMesh = mf.sharedMesh;
        }
        SphereCollider sc = rockRoot.GetComponent<SphereCollider>();
        if (sc == null) sc = rockRoot.AddComponent<SphereCollider>();
        sc.center = new Vector3(0f, 0.82f, 0f);
        sc.radius = 0.98f;
    }

    private void CreateHedge(Transform parent, Material hedgeMat)
    {
        float len = Random.Range(10f, 18f) * propScale;
        float hgt = 4.0f * propScale;
        float thick = 2.2f * propScale;
        CreateBox(parent, "Hedge", new Vector3(0f, hgt * 0.5f - 0.1f, 0f), new Vector3(len, hgt, thick), hedgeMat);
        if (Random.value < 0.35f)
        {
            // L-shaped corner
            float len2 = Random.Range(6f, 10f) * propScale;
            CreateBox(parent, "Hedge_Corner", new Vector3(len * 0.5f - thick * 0.5f, hgt * 0.5f - 0.1f, len2 * 0.5f), new Vector3(thick, hgt, len2), hedgeMat);
        }
    }

    private void CreateFence(Transform parent)
    {
        float len = Random.Range(12f, 18f) * propScale;
        float hgt = 2.8f * propScale;
        int posts = Mathf.Max(2, Mathf.RoundToInt(len / (3f * propScale)) + 1);
        for (int i = 0; i < posts; i++)
        {
            float x = -len * 0.5f + len * i / (posts - 1);
            CreateBox(parent, "FencePost", new Vector3(x, hgt * 0.5f - 0.1f, 0f), new Vector3(0.35f * propScale, hgt, 0.35f * propScale), trunkDarkMat);
        }
        CreateBox(parent, "FenceRail_Low", new Vector3(0f, 1.1f * propScale, 0f), new Vector3(len, 0.9f * propScale, 0.22f * propScale), trunkMat);
        CreateBox(parent, "FenceRail_High", new Vector3(0f, 2.2f * propScale, 0f), new Vector3(len, 0.9f * propScale, 0.22f * propScale), trunkMat);
    }

    private void CreateRuinWall(Transform parent, bool addCorner = true)
    {
        // A broken brick wall: blocks of uneven height with a gap to shoot or run through, sometimes an L corner
        float thick = 0.8f * propScale;
        float blockW = 2.0f * propScale;
        int blocks = Random.Range(4, 7);
        int gapAt = Random.Range(1, blocks - 1);
        float start = -blocks * blockW * 0.5f;
        for (int i = 0; i < blocks; i++)
        {
            if (i == gapAt) continue;
            float hgt = Random.Range(3.4f, 5.6f) * propScale;
            CreateBox(parent, "RuinBlock", new Vector3(start + (i + 0.5f) * blockW, hgt * 0.5f - 0.1f, 0f), new Vector3(blockW, hgt, thick), wallBrickMat);
        }
        if (Random.value < 0.5f && addCorner)
        {
            int side = Random.Range(2, 4);
            for (int i = 0; i < side; i++)
            {
                float hgt = Random.Range(2.8f, 5.0f) * propScale;
                CreateBox(parent, "RuinBlock", new Vector3(start + thick * 0.5f, hgt * 0.5f - 0.1f, (i + 0.5f) * blockW + thick * 0.5f), new Vector3(thick, hgt, blockW), wallBrickMat);
            }
        }
    }

    /// <summary>One walk-through bush (no collider): a few chunky low-poly leaf lobes merged into a single mesh.</summary>
    private void CreateHidingBush(Transform parent, Vector2 unscaledPos, float worldRadius, Material mat)
    {
        if (bushLobeMesh == null) bushLobeMesh = BuildLowPolyLobe();
        float worldHeight = Random.Range(2.9f, 3.4f);
        float wx = unscaledPos.x * mapScale;
        float wz = unscaledPos.y * mapScale;

        int lobes = Random.Range(4, 6);
        CombineInstance[] parts = new CombineInstance[lobes];
        for (int i = 0; i < lobes; i++)
        {
            // The first lobe fills the middle; the others bulge out around it, all within the bush's radius and height
            float lobeR = worldRadius * (i == 0 ? 0.78f : Random.Range(0.5f, 0.62f));
            float ang = i * (360f / Mathf.Max(1, lobes - 1)) + Random.Range(-20f, 20f);
            float off = i == 0 ? 0f : worldRadius - lobeR;
            Vector3 c = Quaternion.Euler(0f, ang, 0f) * new Vector3(0f, 0f, off);
            float hScale = (worldHeight * (i == 0 ? 0.55f : Random.Range(0.36f, 0.46f))) / lobeR;
            c.y = worldHeight - lobeR * hScale - (i == 0 ? 0f : Random.Range(0.1f, 0.5f));
            parts[i] = new CombineInstance
            {
                mesh = bushLobeMesh,
                transform = Matrix4x4.TRS(c, Quaternion.Euler(0f, Random.Range(0f, 360f), 0f), new Vector3(lobeR, lobeR * hScale, lobeR))
            };
        }
        Mesh mesh = new Mesh { name = "HidingBush" };
        mesh.CombineMeshes(parts, true, true);
        mesh.RecalculateBounds();

        GameObject bush = new GameObject("HidingBush");
        bush.transform.SetParent(parent, false);
        bush.transform.localPosition = new Vector3(wx, GetWorldHeight(wx, wz) - 0.05f, wz);
        bush.transform.localRotation = Quaternion.Euler(0f, Random.Range(0f, 360f), 0f);
        bush.AddComponent<MeshFilter>().sharedMesh = mesh;
        MeshRenderer mr = bush.AddComponent<MeshRenderer>();
        mr.sharedMaterial = mat;
        PigBush pb = bush.AddComponent<PigBush>();
        pb.Init(worldRadius, worldHeight);
    }

    /// <summary>Unit-radius, flat-shaded, slightly lumpy icosphere (80 faces) used for bush lobes.</summary>
    private static Mesh BuildLowPolyLobe()
    {
        float t = (1f + Mathf.Sqrt(5f)) * 0.5f;
        List<Vector3> v = new List<Vector3>
        {
            new Vector3(-1, t, 0), new Vector3(1, t, 0), new Vector3(-1, -t, 0), new Vector3(1, -t, 0),
            new Vector3(0, -1, t), new Vector3(0, 1, t), new Vector3(0, -1, -t), new Vector3(0, 1, -t),
            new Vector3(t, 0, -1), new Vector3(t, 0, 1), new Vector3(-t, 0, -1), new Vector3(-t, 0, 1)
        };
        int[] f =
        {
            0, 11, 5, 0, 5, 1, 0, 1, 7, 0, 7, 10, 0, 10, 11, 1, 5, 9, 5, 11, 4, 11, 10, 2, 10, 7, 6, 7, 1, 8,
            3, 9, 4, 3, 4, 2, 3, 2, 6, 3, 6, 8, 3, 8, 9, 4, 9, 5, 2, 4, 11, 6, 2, 10, 8, 6, 7, 9, 8, 1
        };
        for (int i = 0; i < v.Count; i++) v[i] = v[i].normalized;

        // Subdivide once
        Dictionary<long, int> mid = new Dictionary<long, int>();
        int Mid(int a, int b)
        {
            long key = a < b ? ((long)a << 32) | (uint)b : ((long)b << 32) | (uint)a;
            if (mid.TryGetValue(key, out int idx)) return idx;
            v.Add(((v[a] + v[b]) * 0.5f).normalized);
            mid[key] = v.Count - 1;
            return v.Count - 1;
        }
        List<int> tris = new List<int>();
        for (int i = 0; i < f.Length; i += 3)
        {
            int a = f[i], b = f[i + 1], c = f[i + 2];
            int ab = Mid(a, b), bc = Mid(b, c), ca = Mid(c, a);
            tris.AddRange(new[] { a, ab, ca, b, bc, ab, c, ca, bc, ab, bc, ca });
        }

        // Lumpy surface (fixed pattern so every lobe is identical; lobes are rotated and scaled differently)
        for (int i = 0; i < v.Count; i++)
        {
            Vector3 p = v[i];
            float bump = 1f + 0.09f * Mathf.Sin(p.x * 7.1f + p.y * 3.3f) * Mathf.Cos(p.z * 5.7f - p.y * 2.1f);
            v[i] = p * bump;
        }

        // Flat shading: unshared vertices per face
        Vector3[] verts = new Vector3[tris.Count];
        int[] idxs = new int[tris.Count];
        Vector2[] uvs = new Vector2[tris.Count];
        for (int i = 0; i < tris.Count; i++)
        {
            verts[i] = v[tris[i]];
            idxs[i] = i;
            uvs[i] = new Vector2(verts[i].x * 0.5f + 0.5f, verts[i].y * 0.5f + 0.5f);
        }
        Mesh m = new Mesh { name = "BushLobe" };
        m.vertices = verts;
        m.uv = uvs;
        m.triangles = idxs;
        m.RecalculateNormals();
        m.RecalculateBounds();
        return m;
    }

    // ======================== FORTNITE PINE, OAK & PALM TREES ========================

    // Map-unit anchors, world-meter radii. Fixed order is part of generation determinism.
    private static readonly Vector3[] FOREST_PATCHES =
    {
        new Vector3(-550f, -70f, 75f), new Vector3(-440f, -310f, 70f),
        new Vector3(-260f, -360f, 65f), new Vector3(70f, 150f, 85f),
        new Vector3(190f, -230f, 75f), new Vector3(350f, 140f, 65f),
        new Vector3(440f, 410f, 70f), new Vector3(-390f, 380f, 80f)
    };
    private readonly int[] forestTreeCounts = new int[8];
    private int forestBushCount, forestCoverCount;

    private Vector2 ForestCenter(int i) => new Vector2(FOREST_PATCHES[i].x, FOREST_PATCHES[i].y);
    private bool ForestPath(Vector2 p, int i, float paddingMeters = 0f)
    {
        Vector2 d = (p - ForestCenter(i)) * mapScale;
        // Two gently winding, three-meter-wide corridors across each patch.
        return Mathf.Abs(d.x - 6f * Mathf.Sin(d.y * .045f + i)) < 1.5f + paddingMeters ||
               Mathf.Abs(d.y - 5f * Mathf.Sin(d.x * .04f - i)) < 1.5f + paddingMeters;
    }
    private float ForestDensity(Vector2 p, int i)
    {
        float distance = Vector2.Distance(p, ForestCenter(i)) * mapScale / FOREST_PATCHES[i].z;
        float noise = Mathf.PerlinNoise(p.x * .024f + (seed % 1000) * .17f, p.y * .024f + i * 13.1f);
        return (1f - Mathf.SmoothStep(.55f, 1f, distance)) * Mathf.Lerp(.5f, 1f, noise);
    }
    private bool ForestGroundClear(Vector2 p, float radiusMeters = 0f)
    {
        float margin = radiusMeters / mapScale;
        if (GetCoastSignedDistance(p.x, p.y) < 20f * K + margin || GetUnscaledTerrainHeight(p.x, p.y) < 2.5f) return false;
        if (riverGrid.Distance(p, out _) < RIVER_VALLEY_RADIUS + margin) return false;
        if (Vector2.Distance(p, lakeCenter) < LAKE_RADIUS + 18f * K + margin ||
            Vector2.Distance(p, pondCenter) < POND_RADIUS + 18f * K + margin) return false;
        if (GetDistanceToRoadNetwork(p, out _) < 10f / mapScale + margin ||
            IsInsideAnyBuildingFootprint(p, 8f / mapScale + margin)) return false;
        for (int j = 0; j < poiFlatZones.Length; j++)
            if (Vector2.Distance(p, poiFlatZones[j].center) < poiFlatZones[j].flatRadius + 3f / mapScale + margin) return false;
        return true;
    }

    private void GenerateTrees()
    {
        GameObject treeFolder = new GameObject("Trees");
        treeFolder.transform.SetParent(mapRoot, false);

        Dictionary<string, Material> oakMats = new Dictionary<string, Material>
        {
            { "Trunk", trunkMat },
            { "CanopyMain", oakLeafMat },
            { "CanopyTop", oakLeafTopMat },
            { "TrunkMat", trunkMat },
            { "OakLeafMat", oakLeafMat },
            { "OakLeafTopMat", oakLeafTopMat }
        };

        Dictionary<string, Material> pineMats = new Dictionary<string, Material>
        {
            { "Trunk", trunkDarkMat },
            { "PineNeedles", pineLeafMat },
            { "TrunkDarkMat", trunkDarkMat },
            { "PineLeafMat", pineLeafMat }
        };

        Dictionary<string, Material> palmMats = new Dictionary<string, Material>
        {
            { "Trunk", trunkMat },
            { "Fronds", oakLeafTopMat },
            { "TrunkMat", trunkMat },
            { "PalmLeafMat", oakLeafTopMat }
        };

        // Reallocate the old uniform attempt budget, rather than multiplying the total population.
        int backgroundTrees = 0;
        for (int i = 0; i < treeCount; i++)
        {
            Vector2 p = new Vector2(Random.Range(-TREE_HALF_W, TREE_HALF_W), Random.Range(-TREE_HALF_L, TREE_HALF_L));
            if (Random.value > .22f || !ForestGroundClear(p) || IsInTreeFreeZone(p)) continue;
            bool inPatch = false;
            for (int j = 0; j < FOREST_PATCHES.Length; j++)
                if (Vector2.Distance(p, ForestCenter(j)) * mapScale < FOREST_PATCHES[j].z) { inPatch = true; break; }
            if (inPatch || AnyTreeWithin(p, Mathf.Pow(5f / mapScale, 2f))) continue;
            PlaceTree(treeFolder.transform, "Tree_Oak", oakMats, p, GetUnscaledTerrainHeight(p.x, p.y));
            backgroundTrees++;
        }
        for (int patch = 0; patch < FOREST_PATCHES.Length; patch++)
        {
            forestTreeCounts[patch] = 0;
            int target = Mathf.RoundToInt(treeCount * .058f); // 139 each at the existing 2400 attempt setting
            float radius = FOREST_PATCHES[patch].z / mapScale;
            GameObject group = new GameObject("Forest_" + patch);
            group.transform.SetParent(treeFolder.transform, false);
            for (int attempt = 0; attempt < target * 60 && forestTreeCounts[patch] < target; attempt++)
            {
                Vector2 p = ForestCenter(patch) + Random.insideUnitCircle * radius;
                if (Random.value > ForestDensity(p, patch) || ForestPath(p, patch, .8f) || !ForestGroundClear(p)) continue;
                // 4.5m center spacing leaves a wide pig-sized gap between trunk colliders.
                if (AnyTreeWithin(p, Mathf.Pow(4.5f / mapScale, 2f))) continue;
                string model = patch % 3 == 0 ? "Tree_Pine" : "Tree_Oak";
                PlaceTree(group.transform, model, model == "Tree_Pine" ? pineMats : oakMats, p, GetUnscaledTerrainHeight(p.x, p.y));
                forestTreeCounts[patch]++;
            }
            Debug.Log($"[Forests] patch {patch} map ({ForestCenter(patch).x:F0},{ForestCenter(patch).y:F0}), diameter {FOREST_PATCHES[patch].z * 2f:F0} m, {forestTreeCounts[patch]}/{target} trees");
            if (forestTreeCounts[patch] < target) Debug.LogWarning($"[Forests] patch {patch} below target: exclusion/spacing limits; review layout rather than silently increasing density");
        }
        Debug.Log($"[Forests] eight patches plus Lone Lodge; background {backgroundTrees} trees");

        // Lone Lodge: dense pine forest around the cabin clearing
        forestPinesPlaced = 0;
        for (int attempt = 0; attempt < LONE_LODGE_FOREST_PINES * 4 && forestPinesPlaced < LONE_LODGE_FOREST_PINES; attempt++)
        {
            float ang = Random.Range(0f, Mathf.PI * 2f);
            float rad = Mathf.Sqrt(Random.Range(0f, 1f)) * LONE_LODGE_FOREST_RADIUS * K;   // the forest keeps its real size
            Vector2 pos2D = loneLodgeCenter + new Vector2(Mathf.Cos(ang), Mathf.Sin(ang)) * rad;
            float ty = GetUnscaledTerrainHeight(pos2D.x, pos2D.y);

            if (ty < 2.5f) continue;                                          // no pines on the beach or in the river
            if (rad < 30f * K) continue;                                       // keep the fire pit clearing open (cabins clear their own space)
            if (GetDistanceToRoadNetwork(pos2D, out _) < 9f * K) continue;
            if (IsInsideAnyBuildingFootprint(pos2D, 6f * K)) continue;
            if (AnyTreeWithin(pos2D, 25f * K * K)) continue;

            PlaceTree(treeFolder.transform, "Tree_Pine", pineMats, pos2D, ty);
            forestPinesPlaced++;
        }

        // A few trees on each offshore islet (random scatter alone almost never lands on them)
        PlaceIsletTrees(treeFolder.transform, isletNorthCenter, ISLET_NORTH_RADIUS, 4, palmMats, oakMats);
        PlaceIsletTrees(treeFolder.transform, isletSouthCenter, ISLET_SOUTH_RADIUS, 3, palmMats, oakMats);
    }

    private void PlaceIsletTrees(Transform folder, Vector2 center, float radius, int count, Dictionary<string, Material> palmMats, Dictionary<string, Material> oakMats)
    {
        int made = 0;
        for (int attempt = 0; attempt < count * 8 && made < count; attempt++)
        {
            float ang = Random.Range(0f, Mathf.PI * 2f);
            float rad = Mathf.Sqrt(Random.Range(0f, 1f)) * radius * 0.6f;
            // Keep a small central landing/cover clearing; preserve the same four/three offshore trees.
            if (rad * mapScale < 5f) continue;
            Vector2 pos2D = center + new Vector2(Mathf.Cos(ang), Mathf.Sin(ang)) * rad;
            float ty = GetUnscaledTerrainHeight(pos2D.x, pos2D.y);
            if (ty < 1.2f) continue;
            if (AnyTreeWithin(pos2D, 25f * K * K)) continue;

            bool palm = ty < 3.6f;
            PlaceTree(folder, palm ? "Tree_Palm" : "Tree_Oak", palm ? palmMats : oakMats, pos2D, ty);
            made++;
        }
    }

    /// <summary>Open ground where trees would get in the way: fields, pools, downtown, the dock yard, the race track, water.</summary>
    private bool IsInTreeFreeZone(Vector2 p)
    {
        // Town-sized zones (x K)
        if (Vector2.Distance(p, pleasantCenter) < 130f * K) return true;   // park and the first ring of houses
        if (Vector2.Distance(p, sandyCenter) < 60f * K) return true;       // pool deck
        if (Vector2.Distance(p, lakeCenter) < LAKE_RADIUS + 6f * K) return true;
        if (Vector2.Distance(p, pondCenter) < POND_RADIUS + 6f * K) return true;
        if (Vector2.Distance(p, tiltedCenter) < 240f * K) return true;     // downtown streets
        if (Vector2.Distance(p, dustyCenter) < 200f * K) return true;      // dock yard and containers
        if (Vector2.Distance(p, loneLodgeCenter) < 30f * K) return true;   // fire pit clearing
        if (Vector2.Distance(p, lazyCenter) < 175f * K) return true;       // race track and grandstand
        if (Vector2.Distance(p, retailCenter) < 110f * K) return true;     // Main Street and the parking lot
        return false;
    }

    private void PlaceTree(Transform folder, string model, Dictionary<string, Material> mats, Vector2 pos2D, float unscaledY)
    {
        treePositionsUnscaled.Add(pos2D);
        long key = TreeCellKey(Mathf.FloorToInt(pos2D.x / TREE_CELL), Mathf.FloorToInt(pos2D.y / TREE_CELL));
        if (!treeCells.TryGetValue(key, out List<Vector2> cell)) treeCells[key] = cell = new List<Vector2>();
        cell.Add(pos2D);

        float treeSizeMult = model == "Tree_Palm" ? 3.25f : 2.85f;
        float scaleVar = Random.Range(0.92f, 1.38f) * propScale * treeSizeMult;
        Quaternion rot = Quaternion.Euler(0f, Random.Range(0f, 360f), 0f);
        Vector3 pos = new Vector3(pos2D.x * mapScale, unscaledY * propScale, pos2D.y * mapScale);
        GameObject treeObj = LowPolyModelLoader.Instantiate(model, folder, pos, rot, Vector3.one * scaleVar, mats, false);

        if (treeObj != null)
        {
            CapsuleCollider cc = treeObj.AddComponent<CapsuleCollider>();
            cc.center = new Vector3(0f, 2.0f, 0f);
            cc.radius = 0.44f;
            cc.height = 4.0f;
        }
    }

    private void GenerateEnvironmentDecor()
    {
        GameObject decorFolder = new GameObject("EnvironmentDecor");
        decorFolder.transform.SetParent(mapRoot, false);

        Dictionary<string, Material> rockMats = new Dictionary<string, Material>
        {
            { "Rock", rockMat },
            { "RockMat", rockMat }
        };

        rocksPlaced = 0;
        PoiInfo[] rockPois = Pois;
        for (int r = 0; r < ROCK_ATTEMPTS; r++)
        {
            float rx = Random.Range(-SCATTER_HALF_W, SCATTER_HALF_W);
            float rz = Random.Range(-SCATTER_HALF_L, SCATTER_HALF_L);
            float ry = GetUnscaledTerrainHeight(rx, rz);
            if (ry < 2.2f) continue;

            Vector2 pos2D = new Vector2(rx, rz);
            if (GetDistanceToRoadNetwork(pos2D, out _) < 12f * K) continue;
            if (IsInsideAnyBuildingFootprint(pos2D, 8f * K)) continue;
            bool inPoi = false;
            for (int pi = 0; pi < rockPois.Length && !inPoi; pi++)
            {
                if (Vector2.Distance(pos2D, rockPois[pi].center) < rockPois[pi].radius * 0.85f) inPoi = true;
            }
            if (inPoi) continue;
            rocksPlaced++;

            float wx = rx * mapScale;
            float wz = rz * mapScale;
            float wy = ry * propScale;

            float rScale = Random.Range(1.4f, 2.8f) * propScale;
            Quaternion rot = Quaternion.Euler(Random.Range(0f, 8f), Random.Range(0f, 360f), Random.Range(0f, 8f));
            GameObject rockObj = LowPolyModelLoader.Instantiate("Rock_Boulder", decorFolder.transform, new Vector3(wx, wy - 0.08f * propScale, wz), rot, new Vector3(rScale * 1.2f, rScale * 0.95f, rScale * 1.1f), rockMats, true);
            if (rockObj != null)
            {
                EnsureSolidRockColliders(rockObj);
            }
        }

        // Fortnite Supply Llamas & Slurp Shield Barrels around POIs
        Material llamaPurple = CreateMat(new Color(0.58f, 0.22f, 0.92f), 0.25f);
        Material llamaBlue   = CreateMat(new Color(0.20f, 0.68f, 0.98f), 0.25f);
        Vector2[] poiList = new Vector2[] { snobbyCenter, sandyCenter, pleasantCenter, lazyCenter, retailCenter };
        for (int i = 0; i < poiList.Length; i++)
        {
            Vector2 pCenter = Town(poiList[i], new Vector2(12f, -10f));
            float lx = pCenter.x * mapScale;
            float lz = pCenter.y * mapScale;
            float ly = GetWorldHeight(lx, lz);
            GameObject llama = new GameObject("SupplyLlama_" + i);
            llama.transform.SetParent(decorFolder.transform, false);
            llama.transform.localPosition = new Vector3(lx, ly, lz);
            llama.transform.localRotation = Quaternion.Euler(0f, i * 72f, 0f);
            CreateBox(llama.transform, "Body", new Vector3(0f, 0.9f * propScale, 0f), new Vector3(0.75f * propScale, 0.85f * propScale, 1.55f * propScale), llamaPurple);
            CreateBox(llama.transform, "Saddle", new Vector3(0f, 0.95f * propScale, 0f), new Vector3(0.82f * propScale, 0.55f * propScale, 0.75f * propScale), llamaBlue);
            CreateBox(llama.transform, "Neck", new Vector3(0f, 1.65f * propScale, 0.55f * propScale), new Vector3(0.48f * propScale, 1.15f * propScale, 0.52f * propScale), llamaPurple);
            CreateBox(llama.transform, "Head", new Vector3(0f, 2.25f * propScale, 0.78f * propScale), new Vector3(0.50f * propScale, 0.48f * propScale, 0.85f * propScale), llamaBlue);
        }
    }

    // ======================== HIGH-RES 512x512 SATELLITE MINI MAP ========================

    [ContextMenu("Generate MiniMap Texture")]
    public void GenerateMiniMapTexture()
    {


        // 1024 px: the mapScale 0.9 island covers 4x the area, and roads need ~3 px to stay readable
        const int texW = 1024;
        const int texH = 1024;
        miniMapTexture = new Texture2D(texW, texH, TextureFormat.RGBA32, false);
        miniMapTexture.name = "BlitzIsland_MiniMap";
        miniMapTexture.filterMode = FilterMode.Bilinear;
        miniMapTexture.wrapMode = TextureWrapMode.Clamp;

        float halfW = WORLD_HALF_W;
        float halfL = WORLD_HALF_L;
        float pxSizeX = halfW * 2f / (texW - 1);
        float pxSizeZ = halfL * 2f / (texH - 1);

        Color deepOceanCol    = new Color(0.06f, 0.31f, 0.74f);
        Color midOceanCol     = new Color(0.11f, 0.45f, 0.86f);
        Color shallowWaterCol = new Color(0.24f, 0.72f, 0.94f);
        Color surfFoamCol     = new Color(0.88f, 0.96f, 0.99f);
        Color beachSandCol    = new Color(0.95f, 0.87f, 0.65f);
        Color cliffRockCol    = new Color(0.64f, 0.61f, 0.55f);
        Color grassLowCol     = new Color(0.32f, 0.69f, 0.20f);
        Color grassMidCol     = new Color(0.26f, 0.60f, 0.16f);
        Color grassHighCol    = new Color(0.44f, 0.74f, 0.25f);
        Color lakeWaterCol    = new Color(0.15f, 0.47f, 0.85f);
        Color roadAsphaltCol  = new Color(0.46f, 0.47f, 0.49f);
        Color roadEdgeCol     = new Color(0.34f, 0.35f, 0.37f);
        Color bridgeRailCol   = new Color(0.90f, 0.90f, 0.88f);

        // 1. Heights per pixel, read from the terrain mesh's own height grid when it exists (far cheaper than sampling
        //    the terrain function a million times); the shading and shoreline tests below reuse this grid
        bool useGrid = terrainHeightGrid != null && terrainHeightGrid.Length == (terrainGridRes + 1) * (terrainGridRes + 1);
        float[] heights = new float[texW * texH];
        for (int y = 0; y < texH; y++)
        {
            float uz = Mathf.Lerp(-halfL, halfL, (float)y / (texH - 1));
            for (int x = 0; x < texW; x++)
            {
                float ux = Mathf.Lerp(-halfW, halfW, (float)x / (texW - 1));
                heights[y * texW + x] = useGrid ? SampleTerrainGrid(ux, uz) : GetUnscaledTerrainHeight(ux, uz);
            }
        }

        // Coast distance (only needed over water) at half resolution, and road distance on a 4-pixel grid so blocks
        // far from any road skip the exact per-pixel lookup
        const int roadCell = 4;
        int roadCellsX = (texW + roadCell - 1) / roadCell;
        float[] coastHalf = new float[(texW / 2 + 1) * (texH / 2 + 1)];
        for (int i = 0; i < coastHalf.Length; i++) coastHalf[i] = float.NaN;
        float[] roadCoarse = new float[roadCellsX * ((texH + roadCell - 1) / roadCell)];
        for (int i = 0; i < roadCoarse.Length; i++) roadCoarse[i] = float.NaN;
        float roadCellRadius = roadCell * 0.75f * Mathf.Max(pxSizeX, pxSizeZ);   // farthest pixel from a cell's sample point
        float roadDrawDist = 5.6f * K;
        float CoastAt(int px, int py)
        {
            int ci = (py >> 1) * (texW / 2 + 1) + (px >> 1);
            if (float.IsNaN(coastHalf[ci]))
            {
                int sx = Mathf.Min((px >> 1) * 2, texW - 1), sy = Mathf.Min((py >> 1) * 2, texH - 1);
                coastHalf[ci] = GetCoastSignedDistance(Mathf.Lerp(-halfW, halfW, (float)sx / (texW - 1)), Mathf.Lerp(-halfL, halfL, (float)sy / (texH - 1)));
            }
            return coastHalf[ci];
        }
        bool NearRoad(int px, int py)
        {
            int ci = (py / roadCell) * roadCellsX + (px / roadCell);
            if (float.IsNaN(roadCoarse[ci]))
            {
                float sx = Mathf.Min((px / roadCell) * roadCell + roadCell * 0.5f, texW - 1);
                float sy = Mathf.Min((py / roadCell) * roadCell + roadCell * 0.5f, texH - 1);
                GetNearestRoadGrade(new Vector2(Mathf.Lerp(-halfW, halfW, sx / (texW - 1)), Mathf.Lerp(-halfL, halfL, sy / (texH - 1))), out float d, out _);
                roadCoarse[ci] = d;
            }
            return roadCoarse[ci] <= roadDrawDist + roadCellRadius;
        }
        float H(int px, int py) => heights[Mathf.Clamp(py, 0, texH - 1) * texW + Mathf.Clamp(px, 0, texW - 1)];
        int shoreProbe = Mathf.Max(1, Mathf.RoundToInt(18f / pxSizeX));     // ~18 units, as before
        float reliefScale = 8f / (2f * pxSizeX);                             // match the old +-4 unit relief samples

        Color[] pixels = new Color[texW * texH];

        for (int y = 0; y < texH; y++)
        {
            float uz = Mathf.Lerp(-halfL, halfL, (float)y / (texH - 1));
            for (int x = 0; x < texW; x++)
            {
                float ux = Mathf.Lerp(-halfW, halfW, (float)x / (texW - 1));
                float h = heights[y * texW + x];

                Color col;
                float coast = h <= 0.15f ? CoastAt(x, y) : 1f;
                bool isOcean = coast < 0f && h <= 0.15f;
                bool isInlandWater = coast >= 0f && h < 0f;

                if (isOcean)
                {
                    // Ocean depth gradient + turquoise coastal glow + surf line
                    float nearLand = Mathf.Max(Mathf.Max(H(x + shoreProbe, y), H(x - shoreProbe, y)), Mathf.Max(H(x, y + shoreProbe), H(x, y - shoreProbe)));
                    if (nearLand > 0.15f)
                        col = Color.Lerp(shallowWaterCol, surfFoamCol, 0.45f);
                    else
                        col = Color.Lerp(midOceanCol, deepOceanCol, Mathf.Clamp01((-coast - 40f) / 220f));
                }
                else if (isInlandWater)
                {
                    // River, Lil' Loot Lake and the pond: lighter at the edges, deeper blue in the middle
                    col = Color.Lerp(shallowWaterCol, lakeWaterCol, Mathf.Clamp01(-h * 0.4f));
                }
                else
                {
                    // Directional relief normal for Fortnite top-down hill shading
                    float hx = (H(x + 1, y) - H(x - 1, y)) * reliefScale;
                    float hz = (H(x, y + 1) - H(x, y - 1)) * reliefScale;
                    float slope = Mathf.Sqrt(hx * hx + hz * hz) / 8f;
                    float sunLight = Mathf.Clamp((-hx * 0.6f + hz * 0.6f) * 0.12f, -0.18f, 0.18f);

                    if (h < 2.9f)
                    {
                        // Coastal cliff vs golden beach
                        if (slope > 0.72f)
                            col = cliffRockCol * (1f + sunLight);
                        else
                            col = beachSandCol * (1f + sunLight * 0.5f);
                    }
                    else if (slope > 0.85f)
                    {
                        col = Color.Lerp(grassMidCol, cliffRockCol, 0.75f) * (1f + sunLight);
                    }
                    else
                    {
                        float hNorm = Mathf.Clamp01((h - 3f) / 14f);
                        col = Color.Lerp(grassLowCol, grassHighCol, hNorm);
                        float patch = Mathf.PerlinNoise((ux + 400f) * 0.025f, (uz + 400f) * 0.025f);
                        col = Color.Lerp(col, grassMidCol, patch * 0.45f);
                        col *= (1f + sunLight);
                    }
                }

                // Road network overlay (bridges are drawn over the water with white rails)
                if (roadPolylines.Count > 0 && !isOcean && NearRoad(x, y))
                {
                    GetNearestRoadGrade(new Vector2(ux, uz), out float dRoad, out bool onBridge);
                    if (dRoad < 4.4f * K)
                        col = roadAsphaltCol;
                    else if (onBridge && dRoad < 5.6f * K)
                        col = bridgeRailCol;
                    else if (!isInlandWater && dRoad < 5.6f * K)
                        col = Color.Lerp(col, roadEdgeCol, 0.65f);
                }

                if (!isOcean && !isInlandWater && IsFrostSnow(ux, uz))
                {
                    float light = Mathf.Clamp((H(x - 1, y) - H(x + 1, y) + H(x, y + 1) - H(x, y - 1)) * 0.035f, -0.22f, 0.12f);
                    col = new Color(0.79f, 0.88f, 0.96f) * (1f + light);
                }
                col.a = 1f;
                pixels[y * texW + x] = col;
            }
        }

        // Paint Pleasant Park Soccer Pitch, Sandy Sheets Pool, and all Building Rooftops onto the Satellite Map
        void PaintRectOnMap(Vector2 center, Vector2 size, float rotDeg, Color fillCol, Color borderCol)
        {
            float rad = rotDeg * Mathf.Deg2Rad;
            float cos = Mathf.Cos(rad);
            float sin = Mathf.Sin(rad);
            int halfPx = Mathf.CeilToInt(Mathf.Max(size.x, size.y) * 0.75f);
            int cx = Mathf.RoundToInt(((center.x + halfW) / (halfW * 2f)) * (texW - 1));
            int cy = Mathf.RoundToInt(((center.y + halfL) / (halfL * 2f)) * (texH - 1));

            for (int dy = -halfPx; dy <= halfPx; dy++)
            {
                int py = cy + dy;
                if (py < 0 || py >= texH) continue;
                float uz = Mathf.Lerp(-halfL, halfL, (float)py / (texH - 1));
                for (int dx = -halfPx; dx <= halfPx; dx++)
                {
                    int px = cx + dx;
                    if (px < 0 || px >= texW) continue;
                    float ux = Mathf.Lerp(-halfW, halfW, (float)px / (texW - 1));

                    Vector2 rel = new Vector2(ux - center.x, uz - center.y);
                    float lx = Mathf.Abs(rel.x * cos - rel.y * sin);
                    float lz = Mathf.Abs(rel.x * sin + rel.y * cos);
                    if (lx <= size.x * 0.5f && lz <= size.y * 0.5f)
                    {
                        bool isEdge = (lx > size.x * 0.5f - 1.6f * K || lz > size.y * 0.5f - 1.6f * K);
                        pixels[py * texW + px] = isEdge ? borderCol : fillCol;
                    }
                }
            }
        }

        PaintHogwreckMiniMap(pixels, texW, texH);
        PaintBoroughMiniMap(pixels, texW, texH);
        PaintMudFarmMiniMap(pixels, texW, texH);
        PaintUndertideMiniMap(pixels, texW, texH);
        PaintOldTownMiniMap(pixels, texW, texH);
        PaintCloudTempleMiniMap(pixels, texW, texH);
        PaintIronhogMiniMap(pixels, texW, texH);

        // All building rooftops
        for (int i = 0; i < buildingFootprints.Count; i++)
        {
            BuildingFootprint fp = buildingFootprints[i];
            PaintRectOnMap(fp.center, fp.size, fp.rotY, fp.roofMapColor, fp.roofMapColor * 0.72f);
        }

        // Tree canopy dots for authentic Fortnite satellite map texture
        Color treeCanopyCol = new Color(0.16f, 0.46f, 0.14f, 1f);
        for (int i = 0; i < treePositionsUnscaled.Count; i++)
        {
            Vector2 tp = treePositionsUnscaled[i];
            int tx = Mathf.RoundToInt(((tp.x + halfW) / (halfW * 2f)) * (texW - 1));
            int ty = Mathf.RoundToInt(((tp.y + halfL) / (halfL * 2f)) * (texH - 1));
            for (int dy = -2; dy <= 2; dy++)
            {
                for (int dx = -2; dx <= 2; dx++)
                {
                    if (dx * dx + dy * dy <= 4)
                    {
                        int px = Mathf.Clamp(tx + dx, 0, texW - 1);
                        int py = Mathf.Clamp(ty + dy, 0, texH - 1);
                        pixels[py * texW + px] = Color.Lerp(pixels[py * texW + px], treeCanopyCol, 0.65f);
                    }
                }
            }
        }

        miniMapTexture.SetPixels(pixels);
        miniMapTexture.Apply();
    }
}

public class OceanWaveAnimator : MonoBehaviour
{
    private Mesh oceanMesh;
    private Vector3[] baseVertices;
    private Vector3[] displacedVertices;
    private Material waterMaterial;
    private float mapScale = 0.45f;
    private float[] waveAmplitudeMask;   // per vertex 0..1 (0 = calm inland water / over land)
    private float uvScrollX = 0f;
    private float uvScrollY = 0f;

    public void Initialize(Mesh oceanMesh, Mesh foamMesh, Material waterMat, Material foamMat, float mapScale, float[] waveAmplitudeMask)
    {
        this.oceanMesh = oceanMesh;
        this.waterMaterial = waterMat;
        this.mapScale = mapScale;
        this.waveAmplitudeMask = waveAmplitudeMask;

        if (oceanMesh != null)
        {
            baseVertices = oceanMesh.vertices;
            displacedVertices = new Vector3[baseVertices.Length];
            System.Array.Copy(baseVertices, displacedVertices, baseVertices.Length);
        }
    }

    private void Update()
    {
        float t = Time.time;

        if (waterMaterial != null)
        {
            uvScrollX = (t * 0.025f) % 1f;
            uvScrollY = (t * 0.018f) % 1f;
            Vector2 offset = new Vector2(uvScrollX, uvScrollY);
            waterMaterial.mainTextureOffset = offset;
            if (waterMaterial.HasProperty("_BaseMap"))
                waterMaterial.SetTextureOffset("_BaseMap", offset);
        }

        if (oceanMesh != null && baseVertices != null)
        {
            float amp = 0.16f * mapScale;
            for (int i = 0; i < baseVertices.Length; i++)
            {
                Vector3 v = baseVertices[i];
                float localAmp = (waveAmplitudeMask != null && i < waveAmplitudeMask.Length) ? amp * waveAmplitudeMask[i] : amp;
                float wave = Mathf.Sin(v.x * 0.08f + t * 1.6f) * Mathf.Cos(v.z * 0.08f + t * 1.3f) * localAmp;
                displacedVertices[i] = new Vector3(v.x, wave, v.z);
            }
            oceanMesh.vertices = displacedVertices;
        }
    }
}
