using UnityEngine;
using System.Collections.Generic;

/// <summary>
/// Fortnite-style combat feedback for the local player:
///  - Floating damage numbers over pigs you hit (OFF / LIST / CUMULATIVE, saved in PlayerPrefs)
///  - Fortnite cross crosshair with dynamic movement/air spread
///  - Hit marker (white X on hit, red X on knock/elimination) + hit tick sound
/// Fed by PigFighter.TakeDamage, drawn from RobloxCameraController.OnGUI.
/// </summary>
public static class PigCombatFeedback
{
    public const string PREF_DAMAGE_NUMBERS = "PigGame_DamageNumbers";

    public enum DamageNumberMode { Off = 0, List = 1, Cumulative = 2 }

    public static readonly string[] ModeLabels = { "OFF", "LIST", "CUMULATIVE" };

    private static int cachedMode = -1;

    public static DamageNumberMode Mode
    {
        get
        {
            if (cachedMode < 0) cachedMode = Mathf.Clamp(PlayerPrefs.GetInt(PREF_DAMAGE_NUMBERS, (int)DamageNumberMode.List), 0, 2);
            return (DamageNumberMode)cachedMode;
        }
        set
        {
            cachedMode = (int)value;
            PlayerPrefs.SetInt(PREF_DAMAGE_NUMBERS, cachedMode);
            PlayerPrefs.Save();
            popups.Clear();
        }
    }

    // ======================== DAMAGE NUMBERS ========================

    private const float BIG_HIT_THRESHOLD = 30f;
    private const float LIST_LIFETIME = 0.95f;
    private const float LIST_MERGE_WINDOW = 0.4f;      // rapid hits/ticks on the same pig fold into one LIST number
    private const float CUMULATIVE_HOLD = 1.5f;        // CUMULATIVE number keeps adding until this long after the last hit
    private const float FADE_TIME = 0.3f;
    private const float POP_TIME = 0.14f;
    private const int MAX_POPUPS = 40;

    private static readonly Color COLOR_NORMAL = Color.white;
    private static readonly Color COLOR_BIG = new Color(1f, 0.86f, 0.15f);
    private static readonly Color COLOR_SHIELD = new Color(0.35f, 0.75f, 1f);
    private static readonly Color COLOR_LETHAL = new Color(1f, 0.38f, 0.18f);
    private static readonly Color COLOR_BLOCKED = new Color(0.72f, 0.74f, 0.78f);
    private static readonly Color COLOR_PARRY = new Color(1f, 0.8f, 0.2f);
    private static readonly Color COLOR_IMMUNE = new Color(0.86f, 0.93f, 1f);
    private static readonly Color COLOR_SHIELD_BREAK = new Color(0.45f, 0.85f, 1f);

    private const float SPLIT_OFFSET_X = 24f;      // shield + HP numbers from one hit sit side by side
    private const float WORD_POPUP_LIFETIME = 1.1f;
    private const float PARRY_POPUP_RANGE = 45f;   // PARRY! shows to anyone this close to the burst

    /// <summary>What a floating number says. Only popups of the same kind on the same pig merge.</summary>
    private enum PopupKind { Hp, Shield, Blocked, Parry, Immune, ShieldBreak }

    private class DamagePopup
    {
        public PigFighter target;     // null for world-position popups (PARRY!)
        public Vector3 anchor;        // world position at spawn (LIST numbers stay where the hit landed)
        public PopupKind kind;
        public float amount;
        public float spawnTime;
        public float lastHitTime;
        public bool lethal;
        public float jitterX;
        public float offsetX;
        public int shownAmount = -1;  // text is rebuilt only when the rounded amount changes
        public string text;
    }

    private static readonly List<DamagePopup> popups = new List<DamagePopup>();

    // ======================== HIT MARKER / SOUND ========================

    private const float HIT_MARKER_TIME = 0.16f;
    private const float KILL_MARKER_TIME = 0.4f;
    private const float HIT_SOUND_MIN_INTERVAL = 0.06f;

    private static float lastHitMarkerTime = -10f;
    private static float lastKillMarkerTime = -10f;
    private static float lastHitSoundTime = -10f;

    // ======================== CROSSHAIR SPREAD ========================

    private static float currentSpread;
    private static float lastSpreadSampleTime = -1f;
    private static Vector3 lastSpreadSamplePos;
    private static PigFighter lastSpreadFighter;

    private static GUIStyle numberStyle;

    /// <summary>
    /// Called by PigFighter.TakeDamage when the local player lands a hit. shieldDamage = inventory shield points removed,
    /// hpDamage = HP (or downed HP) removed; a split hit shows both numbers. blocked = the victim's block reduced it.
    /// </summary>
    public static void ReportDamageDealt(PigFighter victim, float shieldDamage, float hpDamage, bool blocked, bool lethal)
    {
        float total = shieldDamage + hpDamage;
        if (victim == null || total <= 0f) return;
        PigHaptics.Pulse(lethal ? 45 : 18);
        float now = Time.time;

        // Hit marker + tick sound (a knock/elimination upgrades to the red marker and deeper sound)
        lastHitMarkerTime = now;
        if (lethal)
        {
            lastKillMarkerTime = now;
            SoundManager.PlayKillMarker();
            lastHitSoundTime = now;
        }
        else if (now - lastHitSoundTime >= HIT_SOUND_MIN_INTERVAL)
        {
            SoundManager.PlayHitMarker();
            lastHitSoundTime = now;
        }

        if (blocked)
        {
            AddPopup(victim, PopupKind.Blocked, total, lethal, 0f);
            return;
        }
        bool split = shieldDamage > 0f && hpDamage > 0f;
        if (shieldDamage > 0f) AddPopup(victim, PopupKind.Shield, shieldDamage, false, split ? -SPLIT_OFFSET_X : 0f);
        if (hpDamage > 0f) AddPopup(victim, PopupKind.Hp, hpDamage, lethal, split ? SPLIT_OFFSET_X : 0f);
    }

    /// <summary>A hit did nothing because the target was invulnerable. Shown to the attacker (local player) and to the target (local player).</summary>
    public static void ReportImmuneHit(PigFighter target, PigFighter attacker)
    {
        PigFighter me = PigGame.Instance != null ? PigGame.Instance.playerFighter : null;
        if (me == null || target == null) return;
        if (attacker == me ? attacker.IsAlly(target) : target != me) return;
        AddPopup(target, PopupKind.Immune, 0f, false, 0f);
    }

    /// <summary>The local player's hit emptied the target's shield.</summary>
    public static void ReportShieldBroken(PigFighter victim) { PigHaptics.Pulse(40); AddPopup(victim, PopupKind.ShieldBreak, 0f, false, 0f); }

    /// <summary>A parry burst played at pos (local or replicated): show PARRY! there if the local player is nearby.</summary>
    public static void ReportParryAt(Vector3 pos)
    {
        PigFighter me = PigGame.Instance != null ? PigGame.Instance.playerFighter : null;
        if (me == null || (me.transform.position - pos).sqrMagnitude > PARRY_POPUP_RANGE * PARRY_POPUP_RANGE) return;
        AddPopup(null, PopupKind.Parry, 0f, false, 0f, pos + Vector3.up * 0.9f);
    }

    private static void AddPopup(PigFighter target, PopupKind kind, float amount, bool lethal, float offsetX, Vector3? worldPos = null)
    {
        DamageNumberMode mode = Mode;
        if (mode == DamageNumberMode.Off) return;
        float now = Time.time;
        bool isNumber = kind == PopupKind.Hp || kind == PopupKind.Shield || kind == PopupKind.Blocked;

        if (target != null)
        {
            DamagePopup existing = null;
            for (int i = popups.Count - 1; i >= 0; i--)
            {
                DamagePopup p = popups[i];
                if (p.target != target || p.kind != kind) continue;
                bool canMerge = isNumber && mode == DamageNumberMode.Cumulative
                    ? (now - p.lastHitTime) < CUMULATIVE_HOLD
                    : (now - p.spawnTime) < LIST_MERGE_WINDOW;
                if (canMerge) existing = p;
                break;
            }
            if (existing != null)
            {
                existing.amount += amount;
                existing.lastHitTime = now;
                existing.lethal |= lethal;
                existing.anchor = GetHeadPosition(target);
                return;
            }
        }

        if (popups.Count >= MAX_POPUPS) popups.RemoveAt(0);
        float rise = kind == PopupKind.ShieldBreak ? 0.45f : 0f;
        popups.Add(new DamagePopup
        {
            target = target,
            anchor = worldPos ?? (GetHeadPosition(target) + Vector3.up * rise),
            kind = kind,
            amount = amount,
            spawnTime = now,
            lastHitTime = now,
            lethal = lethal,
            offsetX = offsetX,
            jitterX = mode == DamageNumberMode.List && isNumber ? Random.Range(-20f, 20f) : 0f
        });
    }

    private static string PopupText(DamagePopup p)
    {
        switch (p.kind)
        {
            case PopupKind.Parry:       return "PARRY!";
            case PopupKind.Immune:      return "IMMUNE";
            case PopupKind.ShieldBreak: return "SHIELD BROKEN";
        }
        int n = Mathf.Max(1, Mathf.RoundToInt(p.amount));
        if (n != p.shownAmount || p.text == null)
        {
            p.shownAmount = n;
            p.text = p.kind == PopupKind.Blocked ? "BLOCKED " + n : n.ToString();
        }
        return p.text;
    }

    private static Color PopupColor(DamagePopup p, bool big)
    {
        switch (p.kind)
        {
            case PopupKind.Shield:      return COLOR_SHIELD;
            case PopupKind.Blocked:     return COLOR_BLOCKED;
            case PopupKind.Parry:       return COLOR_PARRY;
            case PopupKind.Immune:      return COLOR_IMMUNE;
            case PopupKind.ShieldBreak: return COLOR_SHIELD_BREAK;
            default:                    return p.lethal ? COLOR_LETHAL : (big ? COLOR_BIG : COLOR_NORMAL);
        }
    }

    /// <summary>Drop all floating numbers (match start / return to lobby).</summary>
    public static void Clear()
    {
        popups.Clear();
        shieldHitFlashUntil = shieldBreakFlashUntil = blockedTagUntil = -10f;
        lastHitMarkerTime = -10f;
        lastKillMarkerTime = -10f;
        lastSpreadFighter = null;
        currentSpread = 0f;
    }

    private static Vector3 GetHeadPosition(PigFighter f)
    {
        Transform t = f.modelVisual != null ? f.modelVisual : f.transform;
        return t.position + Vector3.up * 2.0f;
    }

    /// <summary>Draws floating damage numbers. Call from OnGUI under the PigUI matrix (identity on PC).</summary>
    public static void DrawDamageNumbers(Camera cam)
    {
        if (popups.Count == 0) return;
        if (Event.current.type != EventType.Repaint) return;

        DamageNumberMode mode = Mode;
        float now = Time.time;

        if (numberStyle == null)
        {
            numberStyle = new GUIStyle(GUI.skin.label)
            {
                font = MainMenu.GetFortniteFont(),
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleCenter,
                clipping = TextClipping.Overflow,
                wordWrap = false
            };
        }

        Color prevColor = GUI.color;
        for (int i = popups.Count - 1; i >= 0; i--)
        {
            DamagePopup p = popups[i];
            float age = now - p.spawnTime;
            float sinceHit = now - p.lastHitTime;
            float alpha;
            float rise;

            bool isWord = p.kind == PopupKind.Parry || p.kind == PopupKind.Immune || p.kind == PopupKind.ShieldBreak;
            if (isWord)
            {
                if (age > WORD_POPUP_LIFETIME) { popups.RemoveAt(i); continue; }
                alpha = age > WORD_POPUP_LIFETIME - FADE_TIME ? 1f - (age - (WORD_POPUP_LIFETIME - FADE_TIME)) / FADE_TIME : 1f;
                rise = Mathf.Sqrt(age / WORD_POPUP_LIFETIME) * 35f;
                if (p.target != null && !p.target.isEliminated) p.anchor = GetHeadPosition(p.target) + Vector3.up * (p.kind == PopupKind.ShieldBreak ? 0.45f : 0f);
            }
            else if (mode == DamageNumberMode.Cumulative)
            {
                if (sinceHit > CUMULATIVE_HOLD + FADE_TIME || p.target == null) { popups.RemoveAt(i); continue; }
                alpha = sinceHit > CUMULATIVE_HOLD ? 1f - (sinceHit - CUMULATIVE_HOLD) / FADE_TIME : 1f;
                rise = sinceHit > CUMULATIVE_HOLD ? (sinceHit - CUMULATIVE_HOLD) * 60f : 0f;
                // Follow the pig while the total is still counting up
                if (p.target != null && !p.target.isEliminated) p.anchor = GetHeadPosition(p.target);
            }
            else
            {
                if (age > LIST_LIFETIME) { popups.RemoveAt(i); continue; }
                alpha = age > LIST_LIFETIME - FADE_TIME ? 1f - (age - (LIST_LIFETIME - FADE_TIME)) / FADE_TIME : 1f;
                rise = Mathf.Sqrt(age / LIST_LIFETIME) * 55f;
            }

            Vector3 sp = PigUI.FromScreen(cam.WorldToScreenPoint(p.anchor));
            if (sp.z < 0.5f) continue;

            float distScale = Mathf.Clamp(1.15f - sp.z / 90f, 0.6f, 1.15f);
            float pop = sinceHit < POP_TIME ? 1f + 0.45f * (1f - sinceHit / POP_TIME) : 1f;
            bool big = p.kind == PopupKind.Hp && p.amount >= BIG_HIT_THRESHOLD;
            float baseSize = isWord ? (p.kind == PopupKind.Parry ? 34f : 26f) : (p.kind == PopupKind.Blocked ? 24f : (big ? 36f : 30f));
            int fontSize = Mathf.Max(12, Mathf.RoundToInt(baseSize * distScale * pop));

            Color col = PopupColor(p, big);
            col.a = Mathf.Clamp01(alpha);

            string text = PopupText(p);
            float x = sp.x + (p.jitterX + p.offsetX) * distScale;
            float y = PigUI.Height - sp.y - rise;
            DrawOutlinedNumber(new Rect(x - 110f, y - 30f, 220f, 60f), text, fontSize, col);
        }
        GUI.color = prevColor;
    }

    private static void DrawOutlinedNumber(Rect r, string text, int fontSize, Color col)
    {
        numberStyle.fontSize = fontSize;
        float o = Mathf.Max(1.5f, fontSize / 14f);
        Color outline = new Color(0f, 0f, 0f, col.a * 0.9f);
        numberStyle.normal.textColor = outline;
        GUI.color = Color.white;
        for (int dx = -1; dx <= 1; dx++)
        {
            for (int dy = -1; dy <= 1; dy++)
            {
                if (dx == 0 && dy == 0) continue;
                GUI.Label(new Rect(r.x + dx * o, r.y + dy * o, r.width, r.height), text, numberStyle);
            }
        }
        numberStyle.normal.textColor = col;
        GUI.Label(r, text, numberStyle);
    }

    // ======================== CROSSHAIR ========================

    /// <summary>
    /// Fortnite cross: four outlined lines around a centre dot. The gap opens while the fighter moves or is airborne.
    /// Call from OnGUI under the PigUI matrix (identity on PC). spreadFighter may be null (no spread, e.g. spectating).
    /// </summary>
    public static void DrawCrosshair(PigFighter spreadFighter)
    {
        float cx = Mathf.Round(PigUI.Width * 0.5f);
        float cy = Mathf.Round(PigUI.Height * 0.5f);
        float ui = Mathf.Clamp(PigUI.Height / 1080f, 0.8f, 1.6f);

        if (Event.current.type == EventType.Repaint) UpdateSpread(spreadFighter);

        float gap = (5f + currentSpread) * ui;
        float len = 8f * ui;
        float thick = Mathf.Max(2f, Mathf.Round(2f * ui));
        float half = thick * 0.5f;
        Color outline = new Color(0f, 0f, 0f, 0.75f);
        Color fill = Color.white;

        // Outlines first so neighbouring lines never cover each other's fill
        for (int pass = 0; pass < 2; pass++)
        {
            float pad = pass == 0 ? 1f : 0f;
            Color c = pass == 0 ? outline : fill;
            FillRect(new Rect(cx - gap - len - pad, cy - half - pad, len + pad * 2f, thick + pad * 2f), c); // left
            FillRect(new Rect(cx + gap - pad, cy - half - pad, len + pad * 2f, thick + pad * 2f), c);       // right
            FillRect(new Rect(cx - half - pad, cy - gap - len - pad, thick + pad * 2f, len + pad * 2f), c); // top
            FillRect(new Rect(cx - half - pad, cy + gap - pad, thick + pad * 2f, len + pad * 2f), c);       // bottom
            FillRect(new Rect(cx - half - pad, cy - half - pad, thick + pad * 2f, thick + pad * 2f), c);    // dot
        }

        DrawHitMarker(cx, cy, ui);
        DrawGuardMeter(spreadFighter, cx, cy, ui);
        DrawParryFlash(cx, cy, ui);
    }

    // ======================== PARRY FLASH ========================

    private const float PARRY_FLASH_TIME = 0.35f;
    private static float lastParryTime = -99f;
    private static bool lastParryWasAgainstMe;

    /// <summary>Local player parried (gotParried = false) or got parried (true).</summary>
    // ======================== VICTIM SCREEN FEEDBACK ========================
    // What the local player sees when THEY get hit: blue edge tint for shield damage, a strong blue/white flash
    // + "SHIELD BROKEN" when their shield empties, and a grey "BLOCKED" tag under the crosshair for blocked hits.

    private const float SHIELD_HIT_FLASH_TIME = 0.3f;
    private const float SHIELD_BREAK_FLASH_TIME = 0.75f;
    private const float BLOCKED_TAG_TIME = 0.5f;
    private const int EDGE_BANDS = 5;

    private static float shieldHitFlashUntil = -10f, shieldBreakFlashUntil = -10f, blockedTagUntil = -10f;
    private static GUIStyle victimTagStyle;

    /// <summary>The local player took a hit (amounts after every reduction).</summary>
    public static void ReportDamageTaken(float shieldDamage, float hpDamage, bool blocked)
    {
        float now = Time.time;
        if (shieldDamage > 0f) shieldHitFlashUntil = now + SHIELD_HIT_FLASH_TIME;
        if (blocked) blockedTagUntil = now + BLOCKED_TAG_TIME;
    }

    /// <summary>The local player's own shield just broke.</summary>
    public static void ReportShieldBrokenOnMe() { PigHaptics.Pulse(60); shieldBreakFlashUntil = Time.time + SHIELD_BREAK_FLASH_TIME; }

    /// <summary>Screen-edge flashes and tags for the local player. Call from OnGUI under the PigUI matrix (identity on PC).</summary>
    public static void DrawScreenFlashes()
    {
        if (Event.current.type != EventType.Repaint) return;
        float now = Time.time;
        float breakT = (shieldBreakFlashUntil - now) / SHIELD_BREAK_FLASH_TIME;
        float hitT = (shieldHitFlashUntil - now) / SHIELD_HIT_FLASH_TIME;
        float blockT = (blockedTagUntil - now) / BLOCKED_TAG_TIME;
        if (breakT <= 0f && hitT <= 0f && blockT <= 0f) return;

        Color prev = GUI.color;
        float ui = Mathf.Max(0.6f, PigUI.Height / 1080f);
        if (breakT > 0f || hitT > 0f)
        {
            bool broke = breakT > 0f;
            float a = broke ? Mathf.Clamp01(breakT) * 0.55f : Mathf.Clamp01(hitT) * 0.28f;
            Color edge = broke ? Color.Lerp(COLOR_SHIELD, Color.white, 0.35f) : COLOR_SHIELD;
            float band = (broke ? 70f : 45f) * ui / EDGE_BANDS;
            for (int b = 0; b < EDGE_BANDS; b++)
            {
                edge.a = a * (1f - (float)b / EDGE_BANDS);
                float o = b * band;
                FillRect(new Rect(0f, o, PigUI.Width, band), edge);                                   // top
                FillRect(new Rect(0f, PigUI.Height - o - band, PigUI.Width, band), edge);            // bottom
                FillRect(new Rect(o, 0f, band, PigUI.Height), edge);                                   // left
                FillRect(new Rect(PigUI.Width - o - band, 0f, band, PigUI.Height), edge);            // right
            }
        }

        if (victimTagStyle == null)
        {
            victimTagStyle = new GUIStyle(GUI.skin.label)
            {
                font = MainMenu.GetFortniteFont(),
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleCenter,
                clipping = TextClipping.Overflow,
                wordWrap = false
            };
        }
        float cx = PigUI.Width * 0.5f, cy = PigUI.Height * 0.5f;
        if (breakT > 0f)
        {
            Color c = COLOR_SHIELD_BREAK; c.a = Mathf.Clamp01(breakT * 1.6f);
            DrawTag(new Rect(cx - 200f * ui, cy - 120f * ui, 400f * ui, 40f * ui), "SHIELD BROKEN", Mathf.RoundToInt(30f * ui), c);
        }
        else if (blockT > 0f)
        {
            Color c = COLOR_BLOCKED; c.a = Mathf.Clamp01(blockT * 2f);
            DrawTag(new Rect(cx - 120f * ui, cy + 56f * ui, 240f * ui, 26f * ui), "BLOCKED", Mathf.RoundToInt(18f * ui), c);
        }
        GUI.color = prev;
    }

    private static void DrawTag(Rect r, string text, int fontSize, Color col)
    {
        victimTagStyle.fontSize = fontSize;
        victimTagStyle.normal.textColor = new Color(0f, 0f, 0f, col.a * 0.85f);
        GUI.color = Color.white;
        GUI.Label(new Rect(r.x + 2f, r.y + 2f, r.width, r.height), text, victimTagStyle);
        victimTagStyle.normal.textColor = col;
        GUI.Label(r, text, victimTagStyle);
    }

    public static void ReportParry(bool gotParried)
    {
        lastParryTime = Time.time;
        lastParryWasAgainstMe = gotParried;
        PigHaptics.Pulse(gotParried ? 50 : 30);
    }

    private static void DrawParryFlash(float cx, float cy, float ui)
    {
        float age = Time.time - lastParryTime;
        if (age >= PARRY_FLASH_TIME || age < 0f) return;
        float t = age / PARRY_FLASH_TIME;
        float a = 1f - t;
        if (guardStyle == null) return;
        if (!lastParryWasAgainstMe)
        {
            // Short gold screen pulse for the parrier
            FillRect(new Rect(0f, 0f, PigUI.Width, PigUI.Height), new Color(1f, 0.85f, 0.4f, 0.22f * a * a));
        }
        int prevSize = guardStyle.fontSize;
        guardStyle.fontSize = Mathf.RoundToInt((lastParryWasAgainstMe ? 18f : 26f) * ui * (1f + 0.25f * (1f - t)));
        guardStyle.normal.textColor = lastParryWasAgainstMe ? new Color(1f, 0.45f, 0.3f, a) : new Color(1f, 0.92f, 0.45f, a);
        GUI.color = Color.white;
        GUI.Label(new Rect(cx - 150f * ui, cy - 70f * ui, 300f * ui, 40f * ui), lastParryWasAgainstMe ? "PARRIED!" : "PARRY!", guardStyle);
        guardStyle.fontSize = prevSize;
        GUI.color = Color.white;
    }

    // ======================== GUARD METER (block) ========================

    private static GUIStyle guardStyle;
    private static string blockHintText;
    private static KeyCode blockHintKey = KeyCode.None;
    public const string BlockHintPrefKey = "PigRoyale_BlockHintCount";
    private static int blockHintCount = -1;

    /// <summary>Local player started a block: counts toward hiding the HUD hint.</summary>
    public static void NoteBlockUsed()
    {
        if (blockHintCount < 0) blockHintCount = PlayerPrefs.GetInt(BlockHintPrefKey, 0);
        if (blockHintCount >= PigBlockSettings.HintShowCount) return;
        blockHintCount++;
        PlayerPrefs.SetInt(BlockHintPrefKey, blockHintCount);
    }

    /// <summary>Thin guard bar under the crosshair while blocking / refilling, "GUARD BROKEN" flash, and a first-time hint.</summary>
    private static void DrawGuardMeter(PigFighter f, float cx, float cy, float ui)
    {
        if (f == null || f.isEliminated || f.isDowned || f.isSkydiving || f.isBattleBusPassenger) return;
        if (guardStyle == null)
        {
            guardStyle = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter, fontStyle = FontStyle.Bold };
        }
        guardStyle.fontSize = Mathf.RoundToInt(13f * ui);

        float w = 90f * ui, h = Mathf.Max(4f, Mathf.Round(5f * ui));
        float y = cy + 34f * ui;

        if (f.guardMeterVisibleTimer > 0f || f.guardBroken)
        {
            float fade = Mathf.Clamp01(f.guardMeterVisibleTimer / PigBlockSettings.GuardMeterLinger);
            if (f.guardBroken || f.isBlocking) fade = 1f;
            float ratio = Mathf.Clamp01(f.GuardRatio);
            Rect bg = new Rect(cx - w * 0.5f - 1f, y - 1f, w + 2f, h + 2f);
            FillRect(bg, new Color(0f, 0f, 0f, 0.6f * fade));
            Color fill = f.guardBroken ? new Color(0.95f, 0.25f, 0.2f, fade)
                : Color.Lerp(new Color(1f, 0.55f, 0.15f, fade), new Color(0.55f, 0.85f, 1f, fade), ratio);
            if (f.blockHitFlashTimer > 0f) fill = Color.Lerp(fill, new Color(1f, 1f, 1f, fade), f.blockHitFlashTimer / 0.18f);
            FillRect(new Rect(cx - w * 0.5f, y, w * ratio, h), fill);
            // Parry pip: gold while the window is open, dim while a whiffed parry cools down
            float pip = h + 2f;
            Color pipCol = f.IsParryWindowOpen ? new Color(1f, 0.85f, 0.3f, fade)
                : f.parryCooldownTimer > 0f ? new Color(0.35f, 0.35f, 0.38f, fade) : new Color(0.85f, 0.85f, 0.9f, 0.7f * fade);
            FillRect(new Rect(cx - w * 0.5f - pip - 5f, y - 1f, pip, pip), pipCol);
            if (f.guardBroken)
            {
                // Marker where blocking unlocks again
                float mx = cx - w * 0.5f + w * PigBlockSettings.GuardBreakRecoverFraction;
                FillRect(new Rect(mx - 1f, y - 2f, 2f, h + 4f), new Color(1f, 1f, 1f, 0.8f));
            }
        }

        if (f.guardBreakFlashTimer > 0f)
        {
            float a = Mathf.Clamp01(f.guardBreakFlashTimer / 0.5f);
            float shake = Mathf.Sin(Time.time * 60f) * 2f * ui * a;
            guardStyle.normal.textColor = new Color(1f, 0.3f, 0.2f, a);
            GUI.color = Color.white;
            GUI.Label(new Rect(cx - 120f * ui + shake, y + h + 4f * ui, 240f * ui, 22f * ui), "GUARD BROKEN", guardStyle);
        }
        else if (!f.isBlocking && Time.time - f.LastHurtTime < 3f)
        {
            if (blockHintCount < 0) blockHintCount = PlayerPrefs.GetInt(BlockHintPrefKey, 0);
            if (blockHintCount < PigBlockSettings.HintShowCount)
            {
                KeyCode k = PigKeybinds.GetKey(PigBindAction.Block);
                if (blockHintText == null || k != blockHintKey)
                {
                    blockHintKey = k;
                    blockHintText = "HOLD [" + PigKeybinds.GetBindDisplayString(PigBindAction.Block) + "] TO BLOCK";
                }
                guardStyle.normal.textColor = new Color(1f, 1f, 1f, 0.85f);
                GUI.color = Color.white;
                GUI.Label(new Rect(cx - 120f * ui, y + h + 4f * ui, 240f * ui, 22f * ui), blockHintText, guardStyle);
            }
        }
        GUI.color = Color.white;
    }

    private static void UpdateSpread(PigFighter f)
    {
        float now = Time.unscaledTime;
        float target = 0f;
        if (f != null && !f.isEliminated)
        {
            Vector3 pos = f.transform.position;
            if (f == lastSpreadFighter && lastSpreadSampleTime > 0f)
            {
                float dt = now - lastSpreadSampleTime;
                if (dt > 0.0001f)
                {
                    Vector3 d = pos - lastSpreadSamplePos;
                    d.y = 0f;
                    float speed = d.magnitude / dt;
                    if (speed < 40f) target = Mathf.Clamp01(speed / 8f) * 8f; // ignore teleports/respawns
                }
            }
            if (!f.IsGrounded) target += 7f;
            lastSpreadFighter = f;
            lastSpreadSamplePos = pos;
        }
        else
        {
            lastSpreadFighter = null;
        }

        float step = Mathf.Clamp(now - lastSpreadSampleTime, 0f, 0.1f);
        lastSpreadSampleTime = now;
        float rate = target > currentSpread ? 18f : 9f; // open fast, settle a bit slower
        currentSpread = Mathf.Lerp(currentSpread, target, 1f - Mathf.Exp(-rate * step));
    }

    private static void DrawHitMarker(float cx, float cy, float ui)
    {
        float now = Time.time;
        float killAge = now - lastKillMarkerTime;
        float hitAge = now - lastHitMarkerTime;
        bool kill = killAge < KILL_MARKER_TIME;
        if (!kill && hitAge >= HIT_MARKER_TIME) return;

        float t = kill ? killAge / KILL_MARKER_TIME : hitAge / HIT_MARKER_TIME;
        float alpha = 1f - t * t;
        float inner = (kill ? 9f : 7f) * ui;
        float len = (kill ? 10f : 7f) * ui * (1f + 0.25f * (1f - t));
        float thick = Mathf.Max(2f, Mathf.Round((kill ? 3f : 2f) * ui));
        Color fill = kill ? new Color(1f, 0.2f, 0.15f, alpha) : new Color(1f, 1f, 1f, alpha);
        Color outline = new Color(0f, 0f, 0f, 0.7f * alpha);

        Matrix4x4 prev = GUI.matrix;
        Vector2 pivot = new Vector2(cx, cy);
        for (int pass = 0; pass < 2; pass++)
        {
            float pad = pass == 0 ? 1f : 0f;
            Color c = pass == 0 ? outline : fill;
            for (int k = 0; k < 4; k++)
            {
                GUI.matrix = prev;
                GUIUtility.RotateAroundPivot(45f + 90f * k, pivot);
                FillRect(new Rect(cx + inner - pad, cy - thick * 0.5f - pad, len + pad * 2f, thick + pad * 2f), c);
            }
        }
        GUI.matrix = prev;
    }

    private static void FillRect(Rect r, Color c)
    {
        GUI.color = c;
        GUI.DrawTexture(r, Texture2D.whiteTexture);
    }
}
