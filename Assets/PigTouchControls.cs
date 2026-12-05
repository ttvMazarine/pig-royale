using System;
using System.Collections.Generic;
using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem.EnhancedTouch;
#endif

/// <summary>
/// Fortnite-mobile style touch controls (Android, and the Editor's Device Simulator).
/// Touch buttons press the same keys the PC bindings use (virtual keys read through PigKeybinds), the joystick feeds
/// the same move axes, and right-side drags feed the camera, so gameplay and networking never fork per platform.
/// Desktop: TouchMode is false and nothing here runs.
/// </summary>
[DefaultExecutionOrder(-32500)]   // before the camera pre-input pass (-32000), which also handles pause
public sealed class PigTouchControls : MonoBehaviour
{
    public static PigTouchControls Instance { get; private set; }

    /// <summary>True on Android players and in the Device Simulator (which reports Android).</summary>
    public static bool TouchMode => PigPlatform.IsAndroid;

    // ---------------- settings (saved per device) ----------------
    private const string PrefLayout = "PigTouchLayout_v1", PrefLookSens = "PigTouch_LookSens", PrefAimAssist = "PigTouch_AimAssist",
        PrefHaptics = "PigTouch_Haptics", PrefAutoSprint = "PigTouch_AutoSprint", PrefOpacity = "PigTouch_Opacity";
    private static float lookSens = -1f, globalOpacity = -1f;
    private static int aimAssist = -1, haptics = -1, autoSprint = -1;

    public static float LookSensitivity { get => Get(ref lookSens, PrefLookSens, 1f); set => Set(ref lookSens, PrefLookSens, Mathf.Clamp(value, 0.2f, 3f)); }
    public static float GlobalOpacity { get => Get(ref globalOpacity, PrefOpacity, 0.85f); set => Set(ref globalOpacity, PrefOpacity, Mathf.Clamp(value, 0.2f, 1f)); }
    public static bool AimAssist { get => GetB(ref aimAssist, PrefAimAssist, true); set => SetB(ref aimAssist, PrefAimAssist, value); }
    public static bool Haptics { get => GetB(ref haptics, PrefHaptics, true); set => SetB(ref haptics, PrefHaptics, value); }
    public static bool AutoSprint { get => GetB(ref autoSprint, PrefAutoSprint, false); set => SetB(ref autoSprint, PrefAutoSprint, value); }

    private static float Get(ref float f, string k, float d) { if (f < 0f) f = PlayerPrefs.GetFloat(k, d); return f; }
    private static void Set(ref float f, string k, float v) { f = v; PlayerPrefs.SetFloat(k, v); PlayerPrefs.Save(); }
    private static bool GetB(ref int f, string k, bool d) { if (f < 0) f = PlayerPrefs.GetInt(k, d ? 1 : 0); return f == 1; }
    private static void SetB(ref int f, string k, bool v) { f = v ? 1 : 0; PlayerPrefs.SetInt(k, f); PlayerPrefs.Save(); }

    // ---------------- outputs read by gameplay ----------------
    private static readonly HashSet<KeyCode> held = new HashSet<KeyCode>(), heldNext = new HashSet<KeyCode>(), down = new HashSet<KeyCode>();
    private static int downFrame = -1;
    private static Vector2 lookDegrees, pingDrag;

    /// <summary>Joystick: x = strafe, y = forward, magnitude 0..1.</summary>
    public static Vector2 MoveVector { get; private set; }
    public static bool SprintHeld { get; private set; }

    public static bool IsVirtualKeyHeld(KeyCode k) => TouchMode && held.Contains(k);
    public static bool WasVirtualKeyPressed(KeyCode k) => TouchMode && downFrame == Time.frameCount && down.Contains(k);

    /// <summary>Look input since the last call, in degrees (x = yaw right, y = pitch up).</summary>
    public static Vector2 ConsumeLookDegrees() { Vector2 v = lookDegrees; lookDegrees = Vector2.zero; return v; }

    /// <summary>Drag of the finger holding Ping, in mouse-delta convention (GUI units, y up), for the ping wheel.</summary>
    public static Vector2 ConsumePingDrag() { Vector2 v = pingDrag; pingDrag = Vector2.zero; return v; }

    /// <summary>Keyboard axes plus the joystick (x = right, y = forward).</summary>
    public static Vector2 MoveAxes()
    {
        float f = (PigKeybinds.IsPressed(PigBindAction.MoveForward) ? 1f : 0f) - (PigKeybinds.IsPressed(PigBindAction.MoveBackward) ? 1f : 0f);
        float r = (PigKeybinds.IsPressed(PigBindAction.MoveRight) ? 1f : 0f) - (PigKeybinds.IsPressed(PigBindAction.MoveLeft) ? 1f : 0f);
        if (TouchMode && MoveVector.sqrMagnitude > 0.0001f) { f = MoveVector.y; r = MoveVector.x; }
        return new Vector2(r, f);
    }

    /// <summary>Name shown instead of a keyboard key in hints, the Codex and training when playing with touch.</summary>
    public static string ButtonName(PigBindAction a)
    {
        switch (a)
        {
            case PigBindAction.MoveForward: return "STICK UP";
            case PigBindAction.MoveBackward: return "STICK DOWN";
            case PigBindAction.MoveLeft: return "STICK LEFT";
            case PigBindAction.MoveRight: return "STICK RIGHT";
            case PigBindAction.Jump: return "JUMP";
            case PigBindAction.Sprint: return "STICK TO EDGE";
            case PigBindAction.Slide: return "SLIDE";
            case PigBindAction.Tackle: return "ATTACK";
            case PigBindAction.AbilityPrimary: return "Q";
            case PigBindAction.AbilitySecondary: return "E";
            case PigBindAction.AbilityUltimate: return "Z";
            case PigBindAction.ToggleMap: return "MAP";
            case PigBindAction.Slot1: return "SLOT 1";
            case PigBindAction.Slot2: return "SLOT 2";
            case PigBindAction.Slot3: return "SLOT 3";
            case PigBindAction.Ping: return "PING";
            case PigBindAction.DropItem: return "DROP";
            case PigBindAction.Block: return "BLOCK";
            case PigBindAction.Interact: return "INTERACT";
            default: return a.ToString().ToUpperInvariant();
        }
    }

    // ---------------- buttons ----------------
    private enum Ctx { None, Ground, Air, Bus, Map, Spectate }
    [Flags] private enum Show { Ground = 1, Air = 2, Bus = 4, Map = 8, Spectate = 16 }

    private sealed class Btn
    {
        public string id, label;
        public Func<KeyCode> key;
        public KeyCode extraKey = KeyCode.None;
        public float defX, defY, defSize, defOpacity = 1f;
        public float x, y, size, opacity;
        public Show show;
        public bool toggle, toggled, aimDrag, isPing, contextual;
        public int finger = -1;
        public Vector2 lastPos;
        public Func<PigFighter, float> ring;   // 0..1 remaining cooldown, or -1 for none
        public Color ringColor = new Color(1f, 0.85f, 0.2f);
        public Func<PigFighter, string> dynLabel;
    }

    [Serializable] private class LayoutEntry { public string id; public float x, y, size, opacity; }
    [Serializable] private class LayoutData { public List<LayoutEntry> buttons = new List<LayoutEntry>(); }

    private readonly List<Btn> buttons = new List<Btn>();
    private Ctx ctx = Ctx.None;
    private PigFighter me;
    private int moveFinger = -1, lookFinger = -1;
    private Vector2 moveOrigin, moveCur, lookLast;
    private Texture2D discTex, ringTex;
    private GUIStyle labelStyle;
    private readonly HashSet<int> liveFingers = new HashSet<int>();

    private const float JoystickRadiusMm = 12f;
    private const float LookDegreesPerInch = 40f;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Boot()
    {
        if (Instance != null) return;
        if (!Application.isEditor && !PigPlatform.IsAndroid) return;   // desktop players never create it
        var go = new GameObject("PigTouchControls");
        DontDestroyOnLoad(go);
        go.AddComponent<PigTouchControls>();
    }

    private void Awake()
    {
        Instance = this;
#if ENABLE_LEGACY_INPUT_MANAGER
        try { Input.multiTouchEnabled = true; } catch (Exception) { }   // throws when only the new Input System is active
#endif
#if ENABLE_INPUT_SYSTEM
        if (!EnhancedTouchSupport.enabled) EnhancedTouchSupport.Enable();
#endif
        BuildButtons();
        LoadLayout();
        discTex = MakeCircle(false);
        ringTex = MakeCircle(true);
    }

    private static float Mm(float mm) => mm * (Screen.dpi > 1f ? Screen.dpi : 320f) / 25.4f;

    private void BuildButtons()
    {
        KeyCode K(PigBindAction a) => PigKeybinds.GetKey(a);
        Show combat = Show.Ground;
        buttons.Add(new Btn { id = "fire", label = "ATTACK", key = () => K(PigBindAction.Tackle), extraKey = PigKeybinds.ConfirmAimKey, defX = 0.87f, defY = 0.70f, defSize = 17f, show = combat, aimDrag = true,
            dynLabel = f => f == null ? "ATTACK" : f.selectedInventorySlot == 2 ? "EAT" : f.selectedInventorySlot == 3 ? "SHIELD" : "ATTACK" });
        buttons.Add(new Btn { id = "jump", label = "JUMP", key = () => K(PigBindAction.Jump), defX = 0.96f, defY = 0.55f, defSize = 12f, show = Show.Ground | Show.Air,
            dynLabel = f => f != null && f.isSkydiving ? (f.isGliding ? "DIVE" : "GLIDE") : "JUMP" });
        buttons.Add(new Btn { id = "slide", label = "SLIDE", key = () => K(PigBindAction.Slide), defX = 0.96f, defY = 0.87f, defSize = 11f, show = combat });
        buttons.Add(new Btn { id = "block", label = "BLOCK", key = () => K(PigBindAction.Block), defX = 0.78f, defY = 0.88f, defSize = 11f, show = combat, aimDrag = true });
        buttons.Add(new Btn { id = "aim", label = "AIM", key = () => KeyCode.Mouse1, defX = 0.755f, defY = 0.68f, defSize = 10f, show = combat, toggle = true });
        buttons.Add(new Btn { id = "q", label = "Q", key = () => K(PigBindAction.AbilityPrimary), defX = 0.765f, defY = 0.49f, defSize = 10f, show = combat, aimDrag = true,
            ring = f => f.maxAbilityCooldown > 0.01f ? Mathf.Clamp01(f.abilityCooldown / f.maxAbilityCooldown) : 0f });
        buttons.Add(new Btn { id = "e", label = "E", key = () => K(PigBindAction.AbilitySecondary), defX = 0.845f, defY = 0.43f, defSize = 10f, show = combat, aimDrag = true,
            ring = f => f.maxSecondaryAbilityCooldown > 0.01f ? Mathf.Clamp01(f.secondaryAbilityCooldown / f.maxSecondaryAbilityCooldown) : 0f });
        buttons.Add(new Btn { id = "z", label = "Z", key = () => K(PigBindAction.AbilityUltimate), defX = 0.925f, defY = 0.40f, defSize = 11f, show = combat, aimDrag = true,
            ring = f => 1f - Mathf.Clamp01(f.ultCharge / 100f), ringColor = new Color(0.75f, 0.45f, 1f) });
        buttons.Add(new Btn { id = "ping", label = "PING", key = () => K(PigBindAction.Ping), defX = 0.69f, defY = 0.28f, defSize = 9f, show = Show.Ground | Show.Air, isPing = true });
        buttons.Add(new Btn { id = "interact", label = "OPEN", key = () => K(PigBindAction.Interact), defX = 0.66f, defY = 0.45f, defSize = 13f, show = combat, contextual = true,
            dynLabel = f => f == null ? "USE" : f.nearestDownedAlly != null ? "REVIVE" : f.nearestRideableCar != null ? "RIDE" : "OPEN" });
        buttons.Add(new Btn { id = "slot1", label = "1", key = () => K(PigBindAction.Slot1), defX = 0.41f, defY = 0.60f, defSize = 9f, defOpacity = 0.35f, show = combat });
        buttons.Add(new Btn { id = "slot2", label = "2", key = () => K(PigBindAction.Slot2), defX = 0.50f, defY = 0.60f, defSize = 9f, defOpacity = 0.35f, show = combat });
        buttons.Add(new Btn { id = "slot3", label = "3", key = () => K(PigBindAction.Slot3), defX = 0.59f, defY = 0.60f, defSize = 9f, defOpacity = 0.35f, show = combat });
        buttons.Add(new Btn { id = "drop", label = "DROP", key = () => K(PigBindAction.DropItem), defX = 0.67f, defY = 0.62f, defSize = 8f, show = combat });
        buttons.Add(new Btn { id = "map", label = "MAP", key = () => K(PigBindAction.ToggleMap), defX = 0.82f, defY = 0.07f, defSize = 8f, show = Show.Ground | Show.Air | Show.Bus | Show.Map });
        buttons.Add(new Btn { id = "pause", label = "II", key = () => PigKeybinds.PauseKey, defX = 0.035f, defY = 0.08f, defSize = 8f, show = Show.Ground | Show.Air | Show.Bus | Show.Map | Show.Spectate });
        buttons.Add(new Btn { id = "busjump", label = "JUMP", key = () => K(PigBindAction.Jump), defX = 0.86f, defY = 0.68f, defSize = 22f, show = Show.Bus });
        buttons.Add(new Btn { id = "specprev", label = "<", key = () => K(PigBindAction.MoveLeft), defX = 0.06f, defY = 0.5f, defSize = 10f, show = Show.Spectate });
        buttons.Add(new Btn { id = "specnext", label = ">", key = () => K(PigBindAction.MoveRight), defX = 0.94f, defY = 0.5f, defSize = 10f, show = Show.Spectate });
        ResetLayoutValues();
    }

    private void ResetLayoutValues()
    {
        foreach (Btn b in buttons) { b.x = b.defX; b.y = b.defY; b.size = b.defSize; b.opacity = b.defOpacity; }
    }

    private void LoadLayout()
    {
        string json = PlayerPrefs.GetString(PrefLayout, "");
        if (string.IsNullOrEmpty(json)) return;
        try
        {
            LayoutData data = JsonUtility.FromJson<LayoutData>(json);
            if (data?.buttons == null) return;
            foreach (LayoutEntry e in data.buttons)
            {
                Btn b = buttons.Find(x => x.id == e.id);
                if (b == null) continue;
                b.x = Mathf.Clamp01(e.x); b.y = Mathf.Clamp01(e.y);
                b.size = Mathf.Clamp(e.size, 6f, 28f); b.opacity = Mathf.Clamp(e.opacity, 0.1f, 1f);
            }
        }
        catch (Exception ex) { Debug.LogWarning("[PigTouch] layout load failed: " + ex.Message); }
    }

    private void SaveLayout()
    {
        var data = new LayoutData();
        foreach (Btn b in buttons) data.buttons.Add(new LayoutEntry { id = b.id, x = b.x, y = b.y, size = b.size, opacity = b.opacity });
        PlayerPrefs.SetString(PrefLayout, JsonUtility.ToJson(data));
        PlayerPrefs.Save();
    }

    // ---------------- per frame ----------------
    private void Update()
    {
        if (!TouchMode) { ReleaseAll(); held.Clear(); return; }
        ctx = editorOpen ? Ctx.None : ComputeContext(out me);
        ProcessTouches();

        heldNext.Clear();
        foreach (Btn b in buttons)
        {
            if (!IsVisible(b)) { b.finger = -1; b.toggled = false; continue; }
            if (b.finger >= 0 || (b.toggle && b.toggled))
            {
                KeyCode k = b.key();
                if (k != KeyCode.None) heldNext.Add(k);
                if (b.extraKey != KeyCode.None) heldNext.Add(b.extraKey);
            }
        }

        // Joystick
        Vector2 mv = Vector2.zero;
        if (moveFinger >= 0 && (ctx == Ctx.Ground || ctx == Ctx.Air))
        {
            float r = Mm(JoystickRadiusMm);
            Vector2 off = moveCur - moveOrigin;
            if (off.magnitude > r) { moveOrigin = moveCur - off.normalized * r; off = moveCur - moveOrigin; }   // floating stick follows the thumb
            mv = new Vector2(off.x, -off.y) / r;
            if (mv.magnitude < 0.12f) mv = Vector2.zero;
        }
        MoveVector = mv;
        SprintHeld = ctx == Ctx.Ground && mv.y > 0.35f && (AutoSprint ? mv.magnitude > 0.5f : mv.magnitude > 0.97f && mv.y > 0.55f);

        down.Clear();
        foreach (KeyCode k in heldNext) if (!held.Contains(k)) down.Add(k);
        held.Clear();
        foreach (KeyCode k in heldNext) held.Add(k);
        downFrame = Time.frameCount;
    }

    private static Ctx ComputeContext(out PigFighter fighter)
    {
        fighter = null;
        if (MainMenu.Instance == null || MainMenu.Instance.currentState != MainMenu.MenuState.InGame) return Ctx.None;
        PigGame g = PigGame.Instance;
        if (g == null || g.isPaused || g.matchEnded) return Ctx.None;
        if (PigTraining.Active != null && PigTraining.Active.WantsCursor) return Ctx.None;
        fighter = g.playerFighter;
        if (g.isSpectating || fighter == null || fighter.isEliminated) return Ctx.Spectate;
        if (g.IsTacticalMapOpen) return Ctx.Map;
        if (fighter.isBattleBusPassenger) return Ctx.Bus;
        if (fighter.isSkydiving) return Ctx.Air;
        return Ctx.Ground;
    }

    private bool IsVisible(Btn b)
    {
        if (ctx == Ctx.None) return false;
        Show s = ctx == Ctx.Ground ? Show.Ground : ctx == Ctx.Air ? Show.Air : ctx == Ctx.Bus ? Show.Bus : ctx == Ctx.Map ? Show.Map : Show.Spectate;
        if ((b.show & s) == 0) return false;
        if (b.contextual)
        {
            if (me == null) return false;
            return (me.nearestUnopenedChest != null && !me.nearestUnopenedChest.isOpened) || me.nearestDownedAlly != null || me.nearestRideableCar != null;
        }
        return true;
    }

    private Vector2 Center(Btn b)
    {
        Rect s = PigUI.SafePixelsTopLeft;
        return new Vector2(s.x + b.x * s.width, s.y + b.y * s.height);
    }

    private Btn HitTest(Vector2 p, bool includeHidden)
    {
        Btn best = null;
        float bestD = float.MaxValue;
        foreach (Btn b in buttons)
        {
            if (!includeHidden && !IsVisible(b)) continue;
            float r = Mm(b.size) * 0.5f + Mm(1.5f);   // a little forgiveness around the edge
            float d = Vector2.Distance(p, Center(b));
            if (d <= r && d < bestD) { best = b; bestD = d; }
        }
        return best;
    }

    private void ProcessTouches()
    {
        liveFingers.Clear();
        bool canMove = ctx == Ctx.Ground || ctx == Ctx.Air;
        bool canLook = ctx == Ctx.Ground || ctx == Ctx.Air || ctx == Ctx.Bus;
        Rect safe = PigUI.SafePixelsTopLeft;
        float degPerPx = LookDegreesPerInch * LookSensitivity / (Screen.dpi > 1f ? Screen.dpi : 320f);

        GatherTouches();
        for (int i = 0; i < rawTouches.Count; i++)
        {
            RawTouch t = rawTouches[i];
            Vector2 p = new Vector2(t.pos.x, Screen.height - t.pos.y);   // top-left pixels
            int id = t.id;
            liveFingers.Add(id);

            if (t.began)
            {
                if (ctx == Ctx.None) continue;
                Btn hit = HitTest(p, false);
                if (hit != null)
                {
                    hit.finger = id;
                    hit.lastPos = p;
                    if (hit.toggle) hit.toggled = !hit.toggled;
                }
                else if (canMove && moveFinger < 0 && p.x < safe.x + safe.width * 0.40f && p.y > safe.y + safe.height * 0.18f)
                {
                    moveFinger = id;
                    moveOrigin = moveCur = p;
                }
                else if (canLook && lookFinger < 0)
                {
                    lookFinger = id;
                    lookLast = p;
                }
                continue;
            }

            bool ended = t.ended;
            if (id == moveFinger) { moveCur = p; if (ended) moveFinger = -1; continue; }
            if (id == lookFinger)
            {
                Vector2 d = p - lookLast;
                lookLast = p;
                if (canLook) lookDegrees += new Vector2(d.x, -d.y) * degPerPx;
                if (ended) lookFinger = -1;
                continue;
            }
            foreach (Btn b in buttons)
            {
                if (b.finger != id) continue;
                Vector2 d = p - b.lastPos;
                b.lastPos = p;
                if (b.aimDrag && canLook) lookDegrees += new Vector2(d.x, -d.y) * degPerPx;
                if (b.isPing) pingDrag += new Vector2(d.x, -d.y) / Mathf.Max(0.01f, PigUI.Scale);
                if (ended) b.finger = -1;
            }
        }

        // Fingers that vanished without an Ended phase (app paused, OS gesture) release their controls
        if (moveFinger >= 0 && !liveFingers.Contains(moveFinger)) moveFinger = -1;
        if (lookFinger >= 0 && !liveFingers.Contains(lookFinger)) lookFinger = -1;
        foreach (Btn b in buttons) if (b.finger >= 0 && !liveFingers.Contains(b.finger)) b.finger = -1;
        if (!canLook) lookDegrees = Vector2.zero;
    }

    private struct RawTouch { public int id; public Vector2 pos; public bool began, ended; }
    private readonly List<RawTouch> rawTouches = new List<RawTouch>();

    /// <summary>Touches from the new Input System (Player Settings: Input System Package), else the old Input Manager.</summary>
    private void GatherTouches()
    {
        rawTouches.Clear();
#if ENABLE_INPUT_SYSTEM
        if (!EnhancedTouchSupport.enabled) EnhancedTouchSupport.Enable();
        foreach (var et in UnityEngine.InputSystem.EnhancedTouch.Touch.activeTouches)
        {
            var ph = et.phase;
            rawTouches.Add(new RawTouch
            {
                id = et.touchId,
                pos = et.screenPosition,
                began = ph == UnityEngine.InputSystem.TouchPhase.Began,
                ended = ph == UnityEngine.InputSystem.TouchPhase.Ended || ph == UnityEngine.InputSystem.TouchPhase.Canceled
            });
        }
        if (rawTouches.Count > 0) return;
#endif
#if ENABLE_LEGACY_INPUT_MANAGER
        try
        {
            for (int i = 0; i < Input.touchCount; i++)
            {
                UnityEngine.Touch t = Input.GetTouch(i);
                rawTouches.Add(new RawTouch
                {
                    id = t.fingerId,
                    pos = t.position,
                    began = t.phase == UnityEngine.TouchPhase.Began,
                    ended = t.phase == UnityEngine.TouchPhase.Ended || t.phase == UnityEngine.TouchPhase.Canceled
                });
            }
        }
        catch (Exception) { }
#endif
    }

    private void ReleaseAll()
    {
        moveFinger = lookFinger = -1;
        foreach (Btn b in buttons) { b.finger = -1; b.toggled = false; }
        MoveVector = Vector2.zero;
        SprintHeld = false;
        lookDegrees = pingDrag = Vector2.zero;
    }

    private void OnApplicationPause(bool paused) { if (paused) { ReleaseAll(); held.Clear(); } }

    // ---------------- drawing ----------------
    private void OnGUI()
    {
        if (!TouchMode) return;
        GUI.depth = -60;
        Matrix4x4 prevM = GUI.matrix;
        Color prevC = GUI.color;
        GUI.matrix = Matrix4x4.identity;   // buttons are sized in millimetres, drawn in physical pixels
        EnsureStyle();

        if (editorOpen) DrawEditor();
        else if (ctx != Ctx.None)
        {
            float op = GlobalOpacity;
            if (ctx == Ctx.Ground || ctx == Ctx.Air)
            {
                float r = Mm(JoystickRadiusMm);
                Rect s = PigUI.SafePixelsTopLeft;
                Vector2 o = moveFinger >= 0 ? moveOrigin : new Vector2(s.x + s.width * 0.15f, s.y + s.height * 0.72f);
                GUI.color = new Color(0f, 0f, 0f, (moveFinger >= 0 ? 0.30f : 0.15f) * op);
                GUI.DrawTexture(Circle(o, r), discTex);
                GUI.color = SprintHeld ? new Color(1f, 0.85f, 0.2f, 0.9f * op) : new Color(1f, 1f, 1f, (moveFinger >= 0 ? 0.6f : 0.25f) * op);
                GUI.DrawTexture(Circle(o, r), ringTex);
                Vector2 knob = moveFinger >= 0 ? moveCur : o;
                GUI.color = new Color(1f, 1f, 1f, (moveFinger >= 0 ? 0.75f : 0.3f) * op);
                GUI.DrawTexture(Circle(knob, r * 0.42f), discTex);
            }
            foreach (Btn b in buttons) if (IsVisible(b)) DrawButton(b, op, false);
        }
        GUI.color = prevC;
        GUI.matrix = prevM;
    }

    private void DrawButton(Btn b, float globalOp, bool editing)
    {
        Vector2 c = Center(b);
        float r = Mm(b.size) * 0.5f;
        float op = Mathf.Clamp01(b.opacity * globalOp);
        bool pressed = b.finger >= 0 || (b.toggle && b.toggled);
        GUI.color = new Color(0f, 0f, 0f, (pressed ? 0.55f : 0.32f) * op);
        GUI.DrawTexture(Circle(c, r), discTex);
        GUI.color = pressed ? new Color(1f, 0.85f, 0.2f, Mathf.Max(0.6f, op)) : new Color(1f, 1f, 1f, 0.85f * op);
        if (editing && b == selected) GUI.color = new Color(0.3f, 1f, 0.5f, 1f);
        GUI.DrawTexture(Circle(c, r), ringTex);

        if (!editing && b.ring != null && me != null)
        {
            float remaining = b.ring(me);
            const int dots = 24;
            float dotR = Mathf.Max(2f, r * 0.09f);
            int lit = Mathf.RoundToInt((1f - remaining) * dots);
            for (int i = 0; i < dots; i++)
            {
                float a = (i / (float)dots) * Mathf.PI * 2f;
                Vector2 p = c + new Vector2(Mathf.Sin(a), -Mathf.Cos(a)) * (r * 0.84f);
                Color rc = b.ringColor;
                GUI.color = i < lit ? new Color(rc.r, rc.g, rc.b, Mathf.Max(0.7f, op)) : new Color(0.3f, 0.3f, 0.3f, 0.6f * op);
                GUI.DrawTexture(Circle(p, dotR), discTex);
            }
        }

        string text = b.dynLabel != null ? b.dynLabel(me) : b.label;
        labelStyle.fontSize = Mathf.Clamp(Mathf.RoundToInt(r * (text.Length <= 2 ? 0.7f : 0.36f)), 10, 64);
        GUI.color = new Color(1f, 1f, 1f, Mathf.Max(0.55f, op));
        GUI.Label(Circle(c, r), text, labelStyle);
    }

    private static Rect Circle(Vector2 c, float r) => new Rect(c.x - r, c.y - r, r * 2f, r * 2f);

    private void EnsureStyle()
    {
        if (labelStyle != null) return;
        labelStyle = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter, fontStyle = FontStyle.Bold, wordWrap = false, clipping = TextClipping.Overflow };
        labelStyle.normal.textColor = Color.white;
        Font f = MainMenu.GetFortniteFont();
        if (f != null) labelStyle.font = f;
    }

    private static Texture2D MakeCircle(bool ring)
    {
        const int n = 128;
        var tex = new Texture2D(n, n, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
        var px = new Color32[n * n];
        float c = (n - 1) * 0.5f, outer = n * 0.5f - 1f, inner = outer - n * 0.06f;
        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                float d = Mathf.Sqrt((x - c) * (x - c) + (y - c) * (y - c));
                float a = Mathf.Clamp01(outer - d + 0.5f);
                if (ring) a *= Mathf.Clamp01(d - inner + 0.5f);
                px[y * n + x] = new Color32(255, 255, 255, (byte)(a * 255f));
            }
        tex.SetPixels32(px);
        tex.Apply(false, true);
        return tex;
    }

    // ---------------- layout editor ----------------
    private static bool editorOpen;
    private Btn selected;
    private bool dragging;
    private Vector2 dragOffset;
    private GUIStyle panelLabel;

    public static bool EditorOpen => editorOpen;

    public static void OpenEditor()
    {
        if (Instance == null) return;
        Instance.ReleaseAll();
        Instance.selected = Instance.buttons.Find(b => b.id == "fire");
        editorOpen = true;
    }

    private void CloseEditor()
    {
        SaveLayout();
        editorOpen = false;
        dragging = false;
    }

    private void DrawEditor()
    {
        GUI.color = new Color(0.02f, 0.03f, 0.06f, 0.78f);
        GUI.DrawTexture(new Rect(0f, 0f, Screen.width, Screen.height), Texture2D.whiteTexture);
        GUI.color = Color.white;

        // Settings panel (virtual units so it reads like the rest of the UI)
        float s = PigUI.Scale;
        Rect safe = PigUI.SafePixelsTopLeft;
        float pw = 420f, ph = 200f;
        Rect panelV = new Rect((PigUI.Width - pw) * 0.5f, PigUI.Height * 0.30f, pw, ph);
        Rect panelPx = new Rect(safe.x + panelV.x * s, safe.y + panelV.y * s, pw * s, ph * s);

        Event e = Event.current;
        if (e.isMouse && !panelPx.Contains(e.mousePosition))
        {
            if (e.type == EventType.MouseDown)
            {
                Btn hit = HitTest(e.mousePosition, true);
                if (hit != null) { selected = hit; dragging = true; dragOffset = Center(hit) - e.mousePosition; }
                e.Use();
            }
            else if (e.type == EventType.MouseDrag && dragging && selected != null)
            {
                Vector2 c = e.mousePosition + dragOffset;
                selected.x = Mathf.Clamp01((c.x - safe.x) / safe.width);
                selected.y = Mathf.Clamp01((c.y - safe.y) / safe.height);
                e.Use();
            }
            else if (e.type == EventType.MouseUp) { dragging = false; e.Use(); }
        }

        GUI.color = new Color(1f, 1f, 1f, 0.35f);
        float jr = Mm(JoystickRadiusMm);
        GUI.DrawTexture(Circle(new Vector2(safe.x + safe.width * 0.15f, safe.y + safe.height * 0.72f), jr), ringTex);
        foreach (Btn b in buttons) DrawButton(b, 1f, true);

        GUI.matrix = PigUI.Matrix;
        GUI.color = Color.white;
        if (panelLabel == null) { panelLabel = new GUIStyle(GUI.skin.label) { fontSize = 13, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleLeft }; panelLabel.normal.textColor = Color.white; }
        GUI.Box(panelV, GUIContent.none, MainMenu.cardStyle != null ? MainMenu.cardStyle : GUI.skin.box);
        float x = panelV.x + 14f, y = panelV.y + 10f, w = pw - 28f;
        GUI.Label(new Rect(x, y, w, 22f), "EDIT TOUCH LAYOUT — drag buttons to move them", panelLabel);
        y += 26f;
        if (selected != null)
        {
            GUI.Label(new Rect(x, y, 150f, 22f), "SIZE (" + selected.id.ToUpperInvariant() + ")", panelLabel);
            selected.size = GUI.HorizontalSlider(new Rect(x + 150f, y + 6f, w - 150f, 20f), selected.size, 6f, 28f);
            y += 28f;
            GUI.Label(new Rect(x, y, 150f, 22f), "OPACITY", panelLabel);
            selected.opacity = GUI.HorizontalSlider(new Rect(x + 150f, y + 6f, w - 150f, 20f), selected.opacity, 0.1f, 1f);
            y += 28f;
        }
        GUI.Label(new Rect(x, y, 150f, 22f), "ALL BUTTONS", panelLabel);
        GlobalOpacity = GUI.HorizontalSlider(new Rect(x + 150f, y + 6f, w - 150f, 20f), GlobalOpacity, 0.2f, 1f);
        y += 34f;
        float bw = (w - 10f) * 0.5f;
        if (MainMenu.DrawFittedButton(new Rect(x, y, bw, 40f), "RESET TO DEFAULT", MainMenu.btnFortniteDarkStyle ?? GUI.skin.button, 8))
        {
            ResetLayoutValues();
            GlobalOpacity = 0.85f;
        }
        if (MainMenu.DrawFittedButton(new Rect(x + bw + 10f, y, bw, 40f), "DONE", MainMenu.btnFortniteGreenStyle ?? GUI.skin.button, 8))
            CloseEditor();
        GUI.matrix = Matrix4x4.identity;
    }
}

/// <summary>Light touch-only aim assist: slows the look near an enemy and gently pulls toward one close to the crosshair.</summary>
public static class PigAimAssist
{
    private const float SlowCone = 7f, PullCone = 5f, MaxRange = 40f, PullDegPerSec = 6f, MinSlow = 0.6f;

    public static Vector2 Adjust(PigFighter me, Vector2 lookDeg, bool userActive)
    {
        if (!PigTouchControls.TouchMode || !PigTouchControls.AimAssist || me == null || me.isBattleBusPassenger || me.isSkydiving) return lookDeg;
        Camera cam = Camera.main;
        PigGame g = PigGame.Instance;
        if (cam == null || g == null || g.allFighters == null) return lookDeg;
        Vector3 camPos = cam.transform.position, fwd = cam.transform.forward;
        float myDist = Vector3.Distance(camPos, me.transform.position);
        PigFighter best = null;
        float bestAngle = SlowCone;
        Vector3 bestDir = Vector3.zero;
        for (int i = 0; i < g.allFighters.Count; i++)
        {
            PigFighter f = g.allFighters[i];
            if (f == null || f == me || f.isEliminated || me.IsAlly(f)) continue;
            Vector3 to = f.transform.position + Vector3.up * 0.9f - camPos;
            float dist = to.magnitude;
            if (dist > MaxRange + myDist || dist < myDist) continue;   // in front of our own pig, within range
            float ang = Vector3.Angle(fwd, to);
            if (ang < bestAngle) { best = f; bestAngle = ang; bestDir = to; }
        }
        if (best == null) return lookDeg;

        float t = bestAngle / SlowCone;
        lookDeg *= Mathf.Lerp(MinSlow, 1f, t);
        if (userActive && bestAngle < PullCone)
        {
            Vector3 d = bestDir.normalized;
            float yawNeed = Mathf.DeltaAngle(cam.transform.eulerAngles.y, Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg);
            float pitchNow = cam.transform.eulerAngles.x;
            if (pitchNow > 180f) pitchNow -= 360f;
            float pitchNeed = -Mathf.Asin(Mathf.Clamp(d.y, -1f, 1f)) * Mathf.Rad2Deg - pitchNow;   // + = look down
            float rate = PullDegPerSec * (1f - bestAngle / PullCone * 0.5f) * Time.deltaTime;
            lookDeg.x += Mathf.Clamp(yawNeed, -rate, rate);
            lookDeg.y += Mathf.Clamp(-pitchNeed, -rate, rate) * 0.5f;
        }
        return lookDeg;
    }
}

/// <summary>Short vibrations on hit, parry and shield break (touch devices, toggle in Settings).</summary>
public static class PigHaptics
{
    private static float lastPulse;
#if UNITY_ANDROID && !UNITY_EDITOR
    private static AndroidJavaObject vibrator;
    private static bool initDone;
    private static bool allowLongFallback = false;   // non-const so the Handheld.Vibrate reference (VIBRATE permission) stays
#endif

    public static void Pulse(int ms)
    {
        if (!PigTouchControls.TouchMode || !PigTouchControls.Haptics) return;
        if (Time.unscaledTime - lastPulse < 0.06f) return;
        lastPulse = Time.unscaledTime;
#if UNITY_ANDROID && !UNITY_EDITOR
        try
        {
            if (!initDone)
            {
                initDone = true;
                using (var unityPlayer = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
                {
                    AndroidJavaObject activity = unityPlayer.GetStatic<AndroidJavaObject>("currentActivity");
                    vibrator = activity?.Call<AndroidJavaObject>("getSystemService", "vibrator");
                }
            }
            if (vibrator != null) vibrator.Call("vibrate", (long)ms);
            else if (allowLongFallback) Handheld.Vibrate();
        }
        catch (Exception) { vibrator = null; }
#endif
    }
}
