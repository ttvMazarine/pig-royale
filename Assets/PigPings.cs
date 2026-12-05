using System.Collections.Generic;
using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

public enum PigPingType
{
    Location = 0,
    Enemy = 1,
    Chest = 2,
    Item = 3,
    Danger = 4,
    // Ping wheel callouts
    GoingHere = 5,
    EnemySpotted = 6,
    LootHere = 7,
    NeedHeals = 8,
    DefendHere = 9,
    WatchOut = 10
}

/// <summary>
/// Fortnite-style team pings. One instance on the match's PigGame (like PigInventoryWorld).
/// Tap [Ping] = smart ping at the crosshair, double-tap = danger, hold = ping wheel.
/// Only you and your teammates see pings; they replicate through one small PR_Ping RPC, filtered by team on receive.
/// PigGame draws the world markers, wheel and feed from its OnGUI, plus the compass, minimap and big map icons.
/// </summary>
public sealed class PigPingSystem : MonoBehaviour
{
    // ---- Tuning ----
    public const float PING_MAX_DISTANCE = 300f;          // crosshair raycast range on foot
    public const float PING_MAX_DISTANCE_AIR = 900f;      // while skydiving, so you can mark a landing spot
    public const float PING_HOLD_TIME = 0.25f;            // hold this long to open the wheel
    public const float PING_DOUBLE_TAP_WINDOW = 0.3f;     // second tap within this = danger ping
    public const int PING_MAX_PER_PLAYER = 3;             // the oldest is removed when a 4th is placed
    public const float PING_LIFETIME_LOCATION = 15f;
    public const float PING_LIFETIME_THREAT = 8f;         // enemy, danger, enemy spotted, watch out
    public const int PING_RATE_LIMIT_COUNT = 4;           // at most this many pings ...
    public const float PING_RATE_LIMIT_WINDOW = 2f;       // ... per this many seconds
    public const float PING_SAME_SPOT_RADIUS = 2.5f;      // re-pinging within this removes your ping ...
    public const float PING_SAME_SPOT_RADIUS_PER_M = 0.03f; // ... plus this much per meter of distance
    public const float PING_ENEMY_SNAP_RADIUS = 1.2f;     // an enemy this close to the crosshair ray counts as hit
    public const float PING_CHEST_SNAP_RADIUS = 2.5f;
    public const float PING_ITEM_SNAP_RADIUS = 2f;
    public const float PING_MARKER_HEIGHT = 1.0f;         // world marker floats this far above the ping point
    public const float PING_MARKER_SIZE = 26f;            // world marker icon, at 1080p
    public const float PING_WHEEL_RADIUS = 125f;          // at 1080p
    public const float PING_WHEEL_DEADZONE = 22f;         // virtual cursor distance before an option is picked
    public const int PING_FEED_MAX_LINES = 4;
    public const float PING_FEED_LIFETIME = 5f;
    private const int PING_REMOVE_TYPE = 99;              // wire value for "remove my ping with this id"
    private const int RAY_BUFFER_SIZE = 64;

    public sealed class Ping
    {
        public PigFighter sender;
        public int id;
        public PigPingType type;
        public Vector3 position;
        public int targetId = -1;    // chest index or ground item id
        public float created;
        public float expires;
        public string senderName;
        public string itemName;      // Item pings: what is lying there, e.g. "GOLDEN APPLE"
    }

    private struct FeedLine
    {
        public string text;
        public Color color;
        public float time;
    }

    public static PigPingSystem Instance { get; private set; }
    public static bool IsWheelOpen { get; private set; }
    public static Texture2D PinIcon { get; private set; }

    public readonly List<Ping> ActivePings = new List<Ping>();

    private static readonly PigPingType[] WheelOptions =
    {
        PigPingType.GoingHere, PigPingType.EnemySpotted, PigPingType.LootHere,
        PigPingType.NeedHeals, PigPingType.DefendHere, PigPingType.WatchOut
    };

    private readonly List<FeedLine> feed = new List<FeedLine>();
    private readonly RaycastHit[] rayHits = new RaycastHit[RAY_BUFFER_SIZE];
    private readonly float[] recentSends = new float[PING_RATE_LIMIT_COUNT];
    private int recentSendIndex;
    private int nextPingId = 1;
    private bool keyWasDown, pressActive;
    private float pressStart;
    private float lastTapTime = -10f;
    private int lastTapPingId = -1;
    private bool wheelOpen;
    private Vector2 wheelCursor;
    private int wheelSelection = -1;
    private PigInventoryWorld inventoryWorld;
    private RobloxCameraController cachedCamController;
    private Camera cachedCam;
    private GUIStyle labelStyle, nameStyle, distStyle, wheelStyle, wheelCenterStyle, feedStyle;
    private readonly GUIContent tmpContent = new GUIContent();
    private static Texture2D s_WheelDisk;
    private static string[] s_DistStrings;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() { Instance = null; IsWheelOpen = false; }

    public static PigPingSystem Ensure()
    {
        if (PigGame.Instance == null) return null;
        if (Instance != null && Instance.gameObject == PigGame.Instance.gameObject) return Instance;
        PigPingSystem sys = PigGame.Instance.GetComponent<PigPingSystem>();
        return sys != null ? sys : PigGame.Instance.gameObject.AddComponent<PigPingSystem>();
    }

    private void Awake()
    {
        Instance = this;
        for (int i = 0; i < recentSends.Length; i++) recentSends[i] = -100f;
    }

    private void OnDisable() { CloseWheel(); }

    private void OnDestroy()
    {
        CloseWheel();
        if (Instance == this) Instance = null;
    }

    // ======================== TYPE INFO ========================

    public static bool IsThreat(PigPingType t) =>
        t == PigPingType.Enemy || t == PigPingType.Danger || t == PigPingType.EnemySpotted || t == PigPingType.WatchOut;

    public static Color GetPingColor(PigPingType t)
    {
        switch (t)
        {
            case PigPingType.Enemy:        return new Color(1f, 0.26f, 0.24f);
            case PigPingType.Danger:       return new Color(1f, 0.12f, 0.12f);
            case PigPingType.Chest:        return new Color(1f, 0.84f, 0.18f);
            case PigPingType.Item:         return new Color(0.42f, 0.86f, 1f);
            case PigPingType.GoingHere:    return new Color(0.30f, 0.95f, 0.62f);
            case PigPingType.EnemySpotted: return new Color(1f, 0.36f, 0.30f);
            case PigPingType.LootHere:     return new Color(1f, 0.74f, 0.20f);
            case PigPingType.NeedHeals:    return new Color(0.55f, 1f, 0.40f);
            case PigPingType.DefendHere:   return new Color(0.38f, 0.62f, 1f);
            case PigPingType.WatchOut:     return new Color(1f, 0.58f, 0.14f);
            default:                       return Color.white;
        }
    }

    /// <summary>Text over the world marker (null = distance only).</summary>
    public static string GetItemName(PigInventoryItem kind)
    {
        switch (kind)
        {
            case PigInventoryItem.Apple:  return "GOLDEN APPLE";
            case PigInventoryItem.Shield: return "SHIELD";
            default:                      return "ITEM";
        }
    }

    public static string GetPingLabel(PigPingType t)
    {
        switch (t)
        {
            case PigPingType.Enemy:        return "ENEMY";
            case PigPingType.Danger:       return "DANGER";
            case PigPingType.Chest:        return "CHEST";
            case PigPingType.Item:         return "ITEM";
            case PigPingType.GoingHere:    return "GOING HERE";
            case PigPingType.EnemySpotted: return "ENEMY SPOTTED";
            case PigPingType.LootHere:     return "LOOT HERE";
            case PigPingType.NeedHeals:    return "NEED HEALS";
            case PigPingType.DefendHere:   return "DEFEND HERE";
            case PigPingType.WatchOut:     return "WATCH OUT";
            default:                       return null;
        }
    }

    private static string GetFeedName(PigPingType t)
    {
        switch (t)
        {
            case PigPingType.Enemy:        return "Enemy";
            case PigPingType.Danger:       return "Danger";
            case PigPingType.Chest:        return "Chest";
            case PigPingType.Item:         return "Item";
            case PigPingType.GoingHere:    return "Going here";
            case PigPingType.EnemySpotted: return "Enemy spotted";
            case PigPingType.LootHere:     return "Loot here";
            case PigPingType.NeedHeals:    return "Need heals";
            case PigPingType.DefendHere:   return "Defend here";
            case PigPingType.WatchOut:     return "Watch out";
            default:                       return "Location";
        }
    }

    private static float GetLifetime(PigPingType t) => IsThreat(t) ? PING_LIFETIME_THREAT : PING_LIFETIME_LOCATION;

    // ======================== UPDATE ========================

    private void Update()
    {
        ExpirePings();
        UpdateInput();
    }

    private void ExpirePings()
    {
        float now = Time.time;
        BlitzIslandGenerator blitz = BlitzIslandGenerator.Instance;
        if (inventoryWorld == null && PigGame.Instance != null) inventoryWorld = PigGame.Instance.GetComponent<PigInventoryWorld>();
        for (int i = ActivePings.Count - 1; i >= 0; i--)
        {
            Ping p = ActivePings[i];
            bool gone = now >= p.expires;
            if (!gone && p.type == PigPingType.Chest)
            {
                PigLootChest chest = blitz != null ? blitz.GetChestByIndex(p.targetId) : null;
                gone = chest == null || chest.isOpened;
            }
            else if (!gone && p.type == PigPingType.Item)
            {
                gone = inventoryWorld != null && !inventoryWorld.HasDrop(p.targetId);
            }
            if (gone) ActivePings.RemoveAt(i);
        }
        for (int i = feed.Count - 1; i >= 0; i--)
            if (now - feed[i].time > PING_FEED_LIFETIME) feed.RemoveAt(i);
    }

    private bool CanLocalPing(out PigFighter me, out Transform camT)
    {
        me = null;
        camT = null;
        PigGame game = PigGame.Instance;
        if (game == null || game.isPaused || game.matchEnded || game.isSpectating || game.IsTacticalMapOpen) return false;
        me = game.playerFighter;
        if (me == null || me.isEliminated || me.isBattleBusPassenger) return false;
        RobloxCameraController cam = RobloxCameraController.Local;
        if (cam == null || !cam.OwnsLook(me) || (Cursor.lockState != CursorLockMode.Locked && !PigTouchControls.TouchMode)) return false;
        camT = cam.transform;
        return true;
    }

    private void UpdateInput()
    {
        if (!CanLocalPing(out PigFighter me, out Transform camT))
        {
            CloseWheel();
            keyWasDown = false;
            pressActive = false;
            return;
        }

        bool down = PigKeybinds.IsPressed(PigBindAction.Ping);
        float now = Time.unscaledTime;
        if (down && !keyWasDown)
        {
            pressActive = true;
            pressStart = now;
        }
        if (down && pressActive && !wheelOpen && now - pressStart >= PING_HOLD_TIME)
        {
            wheelOpen = true;
            IsWheelOpen = true;
            wheelCursor = Vector2.zero;
            wheelSelection = -1;
        }
        if (wheelOpen) UpdateWheelCursor();

        if (!down && keyWasDown && pressActive)
        {
            pressActive = false;
            if (wheelOpen)
            {
                int sel = wheelSelection;
                CloseWheel();
                if (sel >= 0) PlaceWheelPing(me, camT, WheelOptions[sel]);
            }
            else
            {
                HandleTap(me, camT, now);
            }
        }
        keyWasDown = down;
    }

    private void CloseWheel()
    {
        wheelOpen = false;
        wheelSelection = -1;
        if (Instance == this || Instance == null) IsWheelOpen = false;
    }

    private void UpdateWheelCursor()
    {
        Vector2 delta = Vector2.zero;
#if ENABLE_INPUT_SYSTEM
        if (Mouse.current != null) delta = Mouse.current.delta.ReadValue();
#elif ENABLE_LEGACY_INPUT_MANAGER
        delta = new Vector2(Input.GetAxisRaw("Mouse X") * 10f, Input.GetAxisRaw("Mouse Y") * 10f);
#endif
        if (PigTouchControls.TouchMode) delta = PigTouchControls.ConsumePingDrag();   // drag the finger holding PING
        float s = GetHudScale();
        wheelCursor += new Vector2(delta.x, -delta.y);   // GUI space: y grows downward
        wheelCursor = Vector2.ClampMagnitude(wheelCursor, PING_WHEEL_RADIUS * s);
        if (wheelCursor.magnitude < PING_WHEEL_DEADZONE * s) { wheelSelection = -1; return; }
        // 0° = straight up, clockwise; option 0 sits at the top
        float deg = Mathf.Atan2(wheelCursor.x, -wheelCursor.y) * Mathf.Rad2Deg;
        if (deg < 0f) deg += 360f;
        float sector = 360f / WheelOptions.Length;
        wheelSelection = Mathf.FloorToInt((deg + sector * 0.5f) / sector) % WheelOptions.Length;
    }

    // ======================== PLACING ========================

    private void HandleTap(PigFighter me, Transform camT, float now)
    {
        bool doubleTap = now - lastTapTime <= PING_DOUBLE_TAP_WINDOW;
        lastTapTime = doubleTap ? -10f : now;   // a third tap starts a new sequence
        if (!TryAim(me, camT, out Vector3 point, out PigFighter enemy)) { lastTapPingId = -1; return; }

        if (doubleTap)
        {
            // Double-tap upgrades the first tap's ping into a danger ping
            if (lastTapPingId > 0) RemoveLocalPing(me, lastTapPingId);
            lastTapPingId = -1;
            PlaceLocalPing(me, PigPingType.Danger, point, -1, false);
            return;
        }

        PigPingType type = PigPingType.Location;
        Vector3 pos = point;
        int targetId = -1;
        if (enemy != null)
        {
            type = PigPingType.Enemy;
            pos = enemy.transform.position + Vector3.up * 0.6f;   // marks the spot; does not follow the enemy
        }
        else if (TryFindChest(point, out PigLootChest chest))
        {
            type = PigPingType.Chest;
            pos = chest.worldPosition + Vector3.up * 0.5f;
            targetId = chest.chestIndex;
        }
        else if (TryFindItem(point, out int dropId, out Vector3 dropPos))
        {
            type = PigPingType.Item;
            pos = dropPos;
            targetId = dropId;
        }
        lastTapPingId = PlaceLocalPing(me, type, pos, targetId, true);
    }

    private void PlaceWheelPing(PigFighter me, Transform camT, PigPingType type)
    {
        Vector3 pos;
        if (type == PigPingType.NeedHeals || !TryAim(me, camT, out pos, out _))
            pos = me.transform.position;   // "Need heals" (or no target in range) marks where you are
        PlaceLocalPing(me, type, pos, -1, false);
    }

    /// <summary>Places (or, when allowToggle and you already pinged this spot, removes) one of your pings. Returns the new ping id, or -1.</summary>
    private int PlaceLocalPing(PigFighter me, PigPingType type, Vector3 pos, int targetId, bool allowToggle)
    {
        if (allowToggle)
        {
            float dist = Vector3.Distance(me.transform.position, pos);
            float radius = PING_SAME_SPOT_RADIUS + dist * PING_SAME_SPOT_RADIUS_PER_M;
            for (int i = ActivePings.Count - 1; i >= 0; i--)
            {
                Ping p = ActivePings[i];
                if (p.sender != me) continue;
                bool sameTarget = targetId >= 0 && p.type == type && p.targetId == targetId;
                if (sameTarget || (p.position - pos).sqrMagnitude <= radius * radius)
                {
                    RemoveLocalPing(me, p.id);
                    return -1;
                }
            }
        }

        // Spam guard: at most PING_RATE_LIMIT_COUNT placements per PING_RATE_LIMIT_WINDOW
        float now = Time.unscaledTime;
        if (now - recentSends[recentSendIndex] < PING_RATE_LIMIT_WINDOW) return -1;
        recentSends[recentSendIndex] = now;
        recentSendIndex = (recentSendIndex + 1) % recentSends.Length;

        int id = nextPingId++;
        AddPing(me, id, type, pos, targetId);
        SendToNetwork(me, (int)type, id, targetId, pos);
        return id;
    }

    /// <summary>
    /// A bot on the local player's team calls out an enemy. Shown on the host only: bots have no network user to
    /// replicate as, so this adds no network traffic (rate limits live in PigBotSkill).
    /// </summary>
    public void PlaceBotPing(PigFighter bot, PigPingType type, Vector3 pos)
    {
        AddPing(bot, nextPingId++, type, pos, -1);
    }

    private void RemoveLocalPing(PigFighter me, int id)
    {
        if (RemovePing(me, id)) SendToNetwork(me, PING_REMOVE_TYPE, id, -1, Vector3.zero);
    }

    private static void SendToNetwork(PigFighter me, int type, int id, int targetId, Vector3 pos)
    {
        PigMultiplayerController net = PigMultiplayerController.Instance;
        if (net == null || !net.InRoom || !net.isInMatch) return;
        net.SendPing(me.networkUserIndex, type, id, targetId, pos);
    }

    /// <summary>Crosshair raycast from the camera. Skips your own pig; enemies close to the ray (and in front of the hit) count as hit.</summary>
    private bool TryAim(PigFighter me, Transform camT, out Vector3 point, out PigFighter enemy)
    {
        point = Vector3.zero;
        enemy = null;
        Vector3 origin = camT.position;
        Vector3 dir = camT.forward;
        float maxDist = me.isSkydiving ? PING_MAX_DISTANCE_AIR : PING_MAX_DISTANCE;
        int n = Physics.RaycastNonAlloc(origin, dir, rayHits, maxDist, ~(1 << 2), QueryTriggerInteraction.Ignore);
        float best = float.MaxValue;
        Collider bestCol = null;
        for (int i = 0; i < n; i++)
        {
            if (rayHits[i].distance >= best) continue;
            PigFighter owner = rayHits[i].collider.GetComponentInParent<PigFighter>();
            if (owner == me) continue;
            best = rayHits[i].distance;
            point = rayHits[i].point;
            bestCol = rayHits[i].collider;
        }
        float limit = bestCol != null ? best : maxDist;

        PigFighter hitFighter = bestCol != null ? bestCol.GetComponentInParent<PigFighter>() : null;
        if (hitFighter != null && IsPingableEnemy(me, hitFighter)) { enemy = hitFighter; return true; }

        // Forgiving enemy ping: nearest enemy within PING_ENEMY_SNAP_RADIUS of the ray, not behind what the ray hit
        PigGame game = PigGame.Instance;
        if (game != null)
        {
            float bestAlong = limit;
            for (int i = 0; i < game.allFighters.Count; i++)
            {
                PigFighter f = game.allFighters[i];
                if (!IsPingableEnemy(me, f)) continue;
                Vector3 to = f.transform.position + Vector3.up * 0.6f - origin;
                float along = Vector3.Dot(to, dir);
                if (along <= 0f || along > bestAlong) continue;
                if ((to - dir * along).sqrMagnitude > PING_ENEMY_SNAP_RADIUS * PING_ENEMY_SNAP_RADIUS) continue;
                bestAlong = along;
                enemy = f;
            }
            if (enemy != null) { point = enemy.transform.position; return true; }
        }
        return bestCol != null;
    }

    private static bool IsPingableEnemy(PigFighter me, PigFighter f)
    {
        // Pigs hidden in a bush can't be pinged (that would reveal them)
        return f != null && f != me && !f.isEliminated && !f.isBattleBusPassenger && !me.IsAlly(f) && !PigStealth.IsHiddenFrom(f, me);
    }

    private static bool TryFindChest(Vector3 point, out PigLootChest found)
    {
        found = null;
        BlitzIslandGenerator blitz = BlitzIslandGenerator.Instance;
        if (blitz == null) return false;
        float best = PING_CHEST_SNAP_RADIUS * PING_CHEST_SNAP_RADIUS;
        List<PigLootChest> chests = blitz.lootChests;
        for (int i = 0; i < chests.Count; i++)
        {
            PigLootChest c = chests[i];
            if (c == null || c.isOpened) continue;
            float d = (c.worldPosition - point).sqrMagnitude;
            if (d <= best) { best = d; found = c; }
        }
        return found != null;
    }

    private bool TryFindItem(Vector3 point, out int dropId, out Vector3 dropPos)
    {
        dropId = -1;
        dropPos = Vector3.zero;
        if (inventoryWorld == null && PigGame.Instance != null) inventoryWorld = PigGame.Instance.GetComponent<PigInventoryWorld>();
        return inventoryWorld != null && inventoryWorld.TryFindDropNear(point, PING_ITEM_SNAP_RADIUS, out dropId, out dropPos);
    }

    // ======================== STORAGE / NETWORK ========================

    private void AddPing(PigFighter sender, int id, PigPingType type, Vector3 pos, int targetId)
    {
        RemovePing(sender, id);
        // Per-player cap: the oldest goes when a new one is placed
        int count = 0, oldest = -1;
        for (int i = 0; i < ActivePings.Count; i++)
        {
            if (ActivePings[i].sender != sender) continue;
            count++;
            if (oldest < 0 || ActivePings[i].created < ActivePings[oldest].created) oldest = i;
        }
        if (count >= PING_MAX_PER_PLAYER && oldest >= 0) ActivePings.RemoveAt(oldest);

        PigGame game = PigGame.Instance;
        string name = game != null ? game.GetFighterDisplayName(sender) : sender.fighterName;
        float now = Time.time;
        if (inventoryWorld == null && PigGame.Instance != null) inventoryWorld = PigGame.Instance.GetComponent<PigInventoryWorld>();
        string itemName = null;
        if (type == PigPingType.Item && inventoryWorld != null && inventoryWorld.TryGetDropKind(targetId, out PigInventoryItem kind))
            itemName = GetItemName(kind);
        ActivePings.Add(new Ping
        {
            sender = sender, id = id, type = type, position = pos, targetId = targetId,
            created = now, expires = now + GetLifetime(type), senderName = name, itemName = itemName
        });

        string feedName = itemName != null ? itemName.Substring(0, 1) + itemName.Substring(1).ToLowerInvariant() : GetFeedName(type);
        feed.Add(new FeedLine { text = name + " pinged: " + feedName, color = GetPingColor(type), time = now });
        while (feed.Count > PING_FEED_MAX_LINES) feed.RemoveAt(0);
        PlayPingSound(type);
    }

    private bool RemovePing(PigFighter sender, int id)
    {
        for (int i = ActivePings.Count - 1; i >= 0; i--)
        {
            if (ActivePings[i].sender == sender && ActivePings[i].id == id)
            {
                ActivePings.RemoveAt(i);
                return true;
            }
        }
        return false;
    }

    private static void PlayPingSound(PigPingType type)
    {
        if (IsThreat(type)) SoundManager.PlayTabSwitch();
        else SoundManager.PlayButtonClick();
    }

    /// <summary>PR_Ping arrived. Pings are broadcast; only the sender's teammates keep them (never in Solos).</summary>
    public void ReceiveNetworkPing(ushort senderUser, int type, int id, int targetId, Vector3 pos)
    {
        PigGame game = PigGame.Instance;
        if (game == null || game.currentPartyMode == BattlePartyMode.Solo) return;
        PigFighter me = game.playerFighter;
        PigFighter sender = game.GetFighterByNetworkUserIndex(senderUser);
        if (me == null || sender == null || sender == me || !sender.isNetworkRemote || sender.teamId != me.teamId) return;
        if (type == PING_REMOVE_TYPE) { RemovePing(sender, id); return; }
        if (type < 0 || type > (int)PigPingType.WatchOut) return;
        if (float.IsNaN(pos.x) || float.IsNaN(pos.y) || float.IsNaN(pos.z)) return;
        AddPing(sender, id, (PigPingType)type, pos, targetId);
    }

    // ======================== DRAWING (called from PigGame.OnGUI) ========================

    public static float GetHudScale() => Mathf.Clamp(PigUI.Height / 1080f, 0.8f, 2f);

    private static string DistString(int meters)
    {
        if (s_DistStrings == null) s_DistStrings = new string[5000];
        meters = Mathf.Clamp(meters, 0, s_DistStrings.Length - 1);
        return s_DistStrings[meters] ?? (s_DistStrings[meters] = meters + " m");
    }

    private static void EnsureTextures()
    {
        if (PinIcon != null) return;
        // Map-pin teardrop with a hole, white with alpha (tinted when drawn)
        PinIcon = BuildTexture("PingPin", 48, (x, y) =>
        {
            float dx = x - 24f, dy = y - 31f;
            float r2 = dx * dx + dy * dy;
            if (r2 <= 6f * 6f) return 0f;
            if (r2 <= 15f * 15f) return 1f;
            // Tapered stem down to the tip at (24, 2)
            if (y < 31f && y >= 2f)
            {
                float half = 13f * (y - 2f) / 29f;
                return Mathf.Abs(dx) <= half ? 1f : 0f;
            }
            return 0f;
        });
        s_WheelDisk = BuildTexture("PingWheelDisk", 128, (x, y) =>
        {
            float d = Vector2.Distance(new Vector2(x, y), new Vector2(64f, 64f));
            return Mathf.Clamp01((63f - d) / 2f);
        });
    }

    private delegate float Shape(float x, float y);

    private static Texture2D BuildTexture(string name, int size, Shape shape)
    {
        Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false) { name = name, wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
        Color[] px = new Color[size * size];
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float cov = 0f;
                for (int sy = 0; sy < 3; sy++)
                    for (int sx = 0; sx < 3; sx++)
                        cov += shape(x + (sx + 0.5f) / 3f, y + (sy + 0.5f) / 3f);
                px[y * size + x] = new Color(1f, 1f, 1f, cov / 9f);
            }
        tex.SetPixels(px);
        tex.Apply();
        return tex;
    }

    private void EnsureStyles(Font font)
    {
        EnsureTextures();
        if (labelStyle != null) return;
        labelStyle = new GUIStyle(GUI.skin.label) { font = font, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter, padding = new RectOffset(0, 0, 0, 0), clipping = TextClipping.Overflow, wordWrap = false };
        nameStyle = new GUIStyle(labelStyle) { fontStyle = FontStyle.Normal };
        distStyle = new GUIStyle(labelStyle);
        wheelStyle = new GUIStyle(labelStyle);
        wheelCenterStyle = new GUIStyle(labelStyle);
        feedStyle = new GUIStyle(labelStyle) { alignment = TextAnchor.MiddleLeft, padding = new RectOffset(8, 8, 0, 0) };
    }

    private static void ShadowLabel(Rect r, string text, GUIStyle style, Color col)
    {
        Color prev = GUI.color;
        GUI.color = Color.white;
        style.normal.textColor = new Color(0f, 0f, 0f, 0.85f * col.a);
        GUI.Label(new Rect(r.x + 1f, r.y + 1f, r.width, r.height), text, style);
        style.normal.textColor = col;
        GUI.Label(r, text, style);
        GUI.color = prev;
    }

    /// <summary>Draws a tinted pin with its tip at (tipX, tipY), with a drop shadow. Used by the world markers and both maps.</summary>
    public static void DrawPin(float tipX, float tipY, float size, Color col)
    {
        EnsureTextures();
        Rect r = new Rect(tipX - size * 0.5f, tipY - size, size, size);
        Color prev = GUI.color;
        GUI.color = new Color(0f, 0f, 0f, 0.6f * col.a);
        GUI.DrawTexture(new Rect(r.x + 1f, r.y + 1f, r.width, r.height), PinIcon);
        GUI.color = col;
        GUI.DrawTexture(r, PinIcon);
        GUI.color = prev;
    }

    private Camera GetCamera()
    {
        RobloxCameraController ctrl = RobloxCameraController.Local;
        if (ctrl != cachedCamController)
        {
            cachedCamController = ctrl;
            cachedCam = ctrl != null ? ctrl.GetComponent<Camera>() : null;
        }
        return cachedCam != null ? cachedCam : Camera.main;
    }

    /// <summary>On-screen markers for every visible ping, clamped to the screen edge when off-screen or behind you.</summary>
    public void DrawWorldMarkers(Vector3 viewerPos, Font font, float topMargin)
    {
        if (ActivePings.Count == 0) return;
        Camera cam = GetCamera();
        if (cam == null) return;
        EnsureStyles(font);
        float s = GetHudScale();
        labelStyle.fontSize = Mathf.RoundToInt(14f * s);
        nameStyle.fontSize = Mathf.RoundToInt(11f * s);
        distStyle.fontSize = Mathf.RoundToInt(13f * s);

        float margin = 36f * s;
        Rect safe = Rect.MinMaxRect(margin, Mathf.Max(margin, topMargin), PigUI.Width - margin, PigUI.Height - margin);
        Vector2 center = safe.center;
        float now = Time.time;

        for (int i = 0; i < ActivePings.Count; i++)
        {
            Ping p = ActivePings[i];
            Vector3 sp = PigUI.FromScreen(cam.WorldToScreenPoint(p.position + Vector3.up * PING_MARKER_HEIGHT));
            Vector2 gp = new Vector2(sp.x, PigUI.Height - sp.y);
            bool behind = sp.z < 0.01f;
            if (behind) gp = new Vector2(PigUI.Width - gp.x, PigUI.Height - gp.y);
            bool clamped = behind || !safe.Contains(gp);
            if (clamped)
            {
                Vector2 d = gp - center;
                if (d.sqrMagnitude < 1f) d = new Vector2(0f, 1f);
                float tx = Mathf.Abs(d.x) > 0.001f ? (safe.width * 0.5f) / Mathf.Abs(d.x) : float.MaxValue;
                float ty = Mathf.Abs(d.y) > 0.001f ? (safe.height * 0.5f) / Mathf.Abs(d.y) : float.MaxValue;
                gp = center + d * Mathf.Min(tx, ty);
            }

            Color col = GetPingColor(p.type);
            float age = now - p.created;
            col.a = Mathf.Clamp01((p.expires - now) / 1f) * Mathf.Clamp01(age / 0.12f);
            float pop = 1f + 0.35f * Mathf.Clamp01(1f - age / 0.25f);   // brief pop-in
            float size = PING_MARKER_SIZE * s * pop * (clamped ? 0.8f : 1f);

            DrawPin(gp.x, gp.y, size, col);
            int meters = Mathf.RoundToInt(Vector3.Distance(viewerPos, p.position));
            ShadowLabel(new Rect(gp.x - 50f * s, gp.y + 1f, 100f * s, 16f * s), DistString(meters), distStyle, new Color(1f, 1f, 1f, col.a));
            if (clamped) continue;

            float textY = gp.y - size - 17f * s;
            string label = p.itemName ?? GetPingLabel(p.type);
            if (label != null)
            {
                ShadowLabel(new Rect(gp.x - 90f * s, textY, 180f * s, 17f * s), label, labelStyle, col);
                textY -= 14f * s;
            }
            ShadowLabel(new Rect(gp.x - 90f * s, textY, 180f * s, 14f * s), p.senderName, nameStyle, new Color(0.9f, 0.92f, 0.95f, col.a * 0.85f));
        }
    }

    /// <summary>Radial ping wheel in the middle of the screen while [Ping] is held.</summary>
    public void DrawWheel(Font font)
    {
        if (!wheelOpen) return;
        EnsureStyles(font);
        float s = GetHudScale();
        Vector2 c = new Vector2(PigUI.Width * 0.5f, PigUI.Height * 0.5f);
        float R = PING_WHEEL_RADIUS * s;
        Color prev = GUI.color;

        float diskR = R * 1.55f;
        GUI.color = new Color(0f, 0f, 0f, 0.5f);
        GUI.DrawTexture(new Rect(c.x - diskR, c.y - diskR, diskR * 2f, diskR * 2f), s_WheelDisk);

        wheelStyle.fontSize = Mathf.RoundToInt(13f * s);
        wheelCenterStyle.fontSize = Mathf.RoundToInt(15f * s);
        float chipW = 124f * s, chipH = 32f * s;
        float sector = 360f / WheelOptions.Length;
        for (int i = 0; i < WheelOptions.Length; i++)
        {
            float a = i * sector * Mathf.Deg2Rad;
            Vector2 pos = c + new Vector2(Mathf.Sin(a), -Mathf.Cos(a)) * R;
            Rect chip = new Rect(pos.x - chipW * 0.5f, pos.y - chipH * 0.5f, chipW, chipH);
            Color oc = GetPingColor(WheelOptions[i]);
            bool sel = i == wheelSelection;
            if (sel) { chip.x -= 6f * s; chip.y -= 3f * s; chip.width += 12f * s; chip.height += 6f * s; }
            GUI.color = sel ? new Color(oc.r * 0.55f, oc.g * 0.55f, oc.b * 0.55f, 0.95f) : new Color(0.05f, 0.07f, 0.1f, 0.85f);
            GUI.DrawTexture(chip, Texture2D.whiteTexture);
            GUI.color = oc;
            GUI.DrawTexture(new Rect(chip.x, chip.y, 5f * s, chip.height), Texture2D.whiteTexture);
            ShadowLabel(new Rect(chip.x + 5f * s, chip.y, chip.width - 5f * s, chip.height), GetPingLabel(WheelOptions[i]), wheelStyle,
                sel ? Color.white : new Color(0.88f, 0.9f, 0.93f));
        }

        string centerText = wheelSelection >= 0 ? GetPingLabel(WheelOptions[wheelSelection]) : "PING";
        Color centerCol = wheelSelection >= 0 ? GetPingColor(WheelOptions[wheelSelection]) : Color.white;
        ShadowLabel(new Rect(c.x - 100f * s, c.y - 12f * s, 200f * s, 22f * s), centerText, wheelCenterStyle, centerCol);

        // Virtual cursor
        float dot = 8f * s;
        GUI.color = Color.white;
        GUI.DrawTexture(new Rect(c.x + wheelCursor.x - dot * 0.5f, c.y + wheelCursor.y - dot * 0.5f, dot, dot), s_WheelDisk);
        GUI.color = prev;
    }

    /// <summary>"Name pinged: X" lines, bottom-left, stacked upward from bottomY.</summary>
    public void DrawFeed(float bottomY, Font font)
    {
        if (feed.Count == 0) return;
        EnsureStyles(font);
        feedStyle.fontSize = 13;
        const float lineH = 22f, gap = 3f;
        float now = Time.time;
        Color prev = GUI.color;
        for (int i = 0; i < feed.Count; i++)
        {
            FeedLine line = feed[i];
            float age = now - line.time;
            float alpha = Mathf.Clamp01((PING_FEED_LIFETIME - age) / 1f) * Mathf.Clamp01(age / 0.15f);
            float y = bottomY - (feed.Count - i) * (lineH + gap);
            tmpContent.text = line.text;
            float w = Mathf.Min(360f, feedStyle.CalcSize(tmpContent).x + 4f);
            Rect r = new Rect(20f, y, w, lineH);
            GUI.color = new Color(0f, 0f, 0f, 0.5f * alpha);
            GUI.DrawTexture(r, Texture2D.whiteTexture);
            GUI.color = new Color(line.color.r, line.color.g, line.color.b, alpha);
            GUI.DrawTexture(new Rect(r.x, r.y, 3f, r.height), Texture2D.whiteTexture);
            ShadowLabel(r, line.text, feedStyle, new Color(1f, 1f, 1f, alpha));
        }
        GUI.color = prev;
    }
}
