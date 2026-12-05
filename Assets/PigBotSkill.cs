using System.Collections.Generic;
using UnityEngine;

/// <summary>What a bot is busy with, for the F10 debug overlay.</summary>
public enum PigBotState { Roaming, Skydiving, Fighting, Retreating, Healing, Regrouping, Looting, Rotating, Reviving, Hiding, Searching }

/// <summary>Everything a bot's skill (0-1) turns into. Built once per bot by PigBotSkill.MakeProfile.</summary>
public struct PigBotProfile
{
    public float skill;                  // effective skill after the global difficulty knob
    public float reactionTime;           // seconds before it acts on a newly seen target
    public float thinkInterval;          // seconds between target re-evaluations
    public float abilityDecisionInterval;// seconds between [Q]/[E] decisions
    public float aimErrorDeg;            // base aim error (Stage 2)
    public float leadAccuracy;           // 0 = aims at the body, 1 = perfect lead (Stage 2)
    public float dodgeChance;            // chance to dodge a detected projectile (Stage 3)
    public float retreatThreshold;       // (HP + shield) / max HP fraction that triggers a retreat (Stage 4)
    public float coverUse;               // chance to break line of sight via cover (Stage 3/4)
    public float strafeFlipChance;       // chance per think to flip strafe direction
    public float strafeStrength;         // strafe input while fighting
    public float slideChance;            // chance to slide/jump during a fight (Stage 3)
    public float abilityTiming;          // 0 = fires whenever possible, 1 = waits for good moments (Stage 2)
    public float teamwork;               // how strongly it sticks with / helps its team (Stage 5)
}

/// <summary>
/// Bot skill levels, like Fortnite's mixed lobbies: every bot rolls a skill at spawn and that one number drives
/// its whole profile. ALL bot difficulty tunables live here.
/// </summary>
public static class PigBotSkill
{
    // ---------- Global difficulty knobs ----------
    public static float GlobalDifficulty = 1f;       // multiplies every bot's skill (0.5 = easier lobby, 1.3 = sweatier)
    public static float LowShare = 0.50f;             // share of low-skill bots...
    public static float MediumShare = 0.35f;          // ...medium (the rest are high)
    public static readonly Vector2 LowRange = new Vector2(0.10f, 0.40f);
    public static readonly Vector2 MediumRange = new Vector2(0.40f, 0.70f);
    public static readonly Vector2 HighRange = new Vector2(0.70f, 0.95f);
    public static float SquadSkillSpread = 0.08f;     // teammates land within +/- this of their team's skill

    // ---------- Profile ranges: value at skill 0 -> value at skill 1 ----------
    public static Vector2 ReactionTime = new Vector2(0.60f, 0.15f);
    public static Vector2 ThinkInterval = new Vector2(0.70f, 0.30f);
    public static Vector2 AbilityDecisionInterval = new Vector2(0.75f, 0.30f);
    public static Vector2 AimErrorDeg = new Vector2(14f, 2.5f);
    public static Vector2 LeadAccuracy = new Vector2(0.15f, 0.95f);
    public static Vector2 DodgeChance = new Vector2(0.05f, 0.75f);
    public static Vector2 RetreatThreshold = new Vector2(0.15f, 0.45f);
    public static Vector2 CoverUse = new Vector2(0.05f, 0.85f);
    public static Vector2 StrafeFlipChance = new Vector2(0.12f, 0.45f);
    public static Vector2 StrafeStrength = new Vector2(0.35f, 0.90f);
    public static Vector2 SlideChance = new Vector2(0.00f, 0.50f);
    public static Vector2 AbilityTiming = new Vector2(0.20f, 1.00f);
    public static Vector2 Teamwork = new Vector2(0.20f, 1.00f);

    // ---------- Movement (Stage 3) ----------
    public static float RangedMinRange = 9f;          // ranged pigs back off from brawlers inside this (low skill: 3.5 m)
    public static float RangedMaxRange = 17f;         // ...and close in beyond this
    public static Vector2 ZigInterval = new Vector2(1.1f, 0.45f);    // seconds between zig-zag direction flips
    public static Vector2 ApproachJumpChance = new Vector2(0.08f, 0.35f); // per zig flip while closing in
    public static float DodgeScanInterval = 0.15f;    // projectile scan per bot (staggered)
    public static float DodgeLookahead = 1.0f;        // react to projectiles that reach the bot within this many seconds
    public static float DodgeRadius = 2.6f;           // ...and would pass this close
    public static float DodgeDuration = 0.45f;
    // Block / parry (PigBotBlock.cs). Vector2 = (lowest skill, highest skill).
    public static Vector2 BlockChance = new Vector2(0.05f, 0.85f);      // hold block vs a hit it can't dodge
    public static Vector2 ParryChance = new Vector2(0.00f, 0.45f);      // time a parry instead (needs reaction time)
    public static Vector2 GuardReleaseRatio = new Vector2(0.00f, 0.35f); // let go of block below this guard (low skill: never)
    public static float BlockScanInterval = 0.1f;     // melee-threat scan per bot
    public static float PunishMinSkill = 0.3f;        // bots at or above this rush a stunned enemy
    public static float RespectBlockMinSkill = 0.4f;  // ...stop feeding a fresh block / circle a blocking target
    public static float BaitMinSkill = 0.7f;          // ...step out to bait parries and keep pressuring a guard
    public static float WaitOutGuardTime = 1.5f;      // seconds a blocking target is circled before attacking anyway
    public static float CoverSearchRadius = 7f;
    public static float CoverSearchCooldown = 1.5f;   // at most one cover search (<=16 raycasts) per bot per this
    public static float CoverMaxTime = 4f;
    public static float OutnumberedMinSkill = 0.3f;   // bots below this happily fight 2+ enemies alone
    public static float ThirdPartyRange = 75f;        // skilled roaming bots head for visible fights within this
    public static float HighGroundMinSkill = 0.7f;    // bots at or above this hold upstairs rooms vs targets outside
    public static float TacticInterval = 0.5f;        // cover / outnumbered / high-ground decisions

    // ---------- Retreat, heal and loot (Stage 4) ----------
    public static float RetreatRecoverMargin = 0.35f;  // stop retreating at retreat threshold + this (HP + shield)
    public static float RetreatMaxTime = 12f;
    public static float RetreatCooldown = 4f;          // after giving up a retreat, fight at least this long
    public static Vector2 HealSafeTime = new Vector2(1.0f, 2.5f);      // seconds since last hit before channeling
    public static Vector2 HealSafeDistance = new Vector2(12f, 25f);    // nearest target further than this = safe
    public static float LootRange = 30f;               // calm bots walk to items / chests within this
    public static float LootRangeWhenEmpty = 45f;      // ...or this with no apples and no shields
    public static float LootScanInterval = 2f;

    // ---------- Teamwork (Stage 5) ----------
    public static Vector2 TeamLeash = new Vector2(30f, 15f);  // max distance from the squad leader (teamwork 0 -> 1)
    public static float FollowMinTeamwork = 0.35f;     // below this, bots only regroup past the leash (no close follow)
    public static float FollowOffset = 5f;              // followers spread this far around the leader
    public static float DefendRange = 80f;              // go help a teammate under attack within this
    public static float FocusBonus = 10f;               // target score bonus (meters, x teamwork) for the team's focus
    public static float DefendBonus = 18f;              // ...and for whoever is hitting a teammate
    public static float FocusStaleTime = 5f;
    public static float HurtAllyRatio = 0.6f;           // Holy Shield for teammates below this
    public static float BotPingCooldown = 10f;          // per bot
    public static float TeamPingCooldown = 4f;          // per team

    private static readonly Dictionary<int, PigFighter> teamFocus = new Dictionary<int, PigFighter>();
    private static readonly Dictionary<int, float> teamFocusTime = new Dictionary<int, float>();
    private static readonly Dictionary<int, float> teamPingTime = new Dictionary<int, float>();

    public static PigFighter GetTeamFocus(int team)
    {
        if (!teamFocus.TryGetValue(team, out PigFighter f) || f == null || f.isEliminated || f.isDowned) return null;
        return Time.time - teamFocusTime[team] > FocusStaleTime ? null : f;
    }

    public static void SetTeamFocus(int team, PigFighter target)
    {
        teamFocus[team] = target;
        teamFocusTime[team] = Time.time;
    }

    public static bool TryTeamPing(int team)
    {
        if (teamPingTime.TryGetValue(team, out float last) && Time.time - last < TeamPingCooldown) return false;
        teamPingTime[team] = Time.time;
        return true;
    }

    public static bool IsRangedPig(PigAbilityType t) =>
        t == PigAbilityType.AppleRocket || t == PigAbilityType.PumpkinBomb || t == PigAbilityType.BlizzardSlam || t == PigAbilityType.TidalBubble ||
        t == PigAbilityType.MinigunSuppression;   // War Pig keeps mid range

    private static readonly Dictionary<int, float> teamSkill = new Dictionary<int, float>();
    private static System.Random rng = new System.Random();

    /// <summary>New match: forget team skills. Uses its own RNG so it never shifts the match's seeded Unity Random.</summary>
    public static void BeginMatch(int seed)
    {
        teamSkill.Clear();
        PigBotStats.BeginMatch();
        teamFocus.Clear();
        teamFocusTime.Clear();
        teamPingTime.Clear();
        rng = new System.Random(seed ^ 0x5B07);
    }

    private static float Rand(float a, float b) => a + (float)rng.NextDouble() * (b - a);

    private static float RollDistribution()
    {
        float r = (float)rng.NextDouble();
        Vector2 range = r < LowShare ? LowRange : r < LowShare + MediumShare ? MediumRange : HighRange;
        return Rand(range.x, range.y);
    }

    /// <summary>Rolls this bot's skill (teammates share a team skill with a small spread) and builds its profile.</summary>
    public static void Assign(PigFighter bot)
    {
        if (!teamSkill.TryGetValue(bot.teamId, out float baseSkill))
        {
            baseSkill = RollDistribution();
            teamSkill[bot.teamId] = baseSkill;
        }
        float raw = Mathf.Clamp(baseSkill + Rand(-SquadSkillSpread, SquadSkillSpread), 0.05f, 0.97f);
        bot.aiSkill = raw;
        bot.aiProfile = MakeProfile(raw);
    }

    public static PigBotProfile MakeProfile(float rawSkill)
    {
        float s = Mathf.Clamp01(rawSkill * GlobalDifficulty);
        return new PigBotProfile
        {
            skill = s,
            reactionTime = L(ReactionTime, s),
            thinkInterval = L(ThinkInterval, s),
            abilityDecisionInterval = L(AbilityDecisionInterval, s),
            aimErrorDeg = L(AimErrorDeg, s),
            leadAccuracy = L(LeadAccuracy, s),
            dodgeChance = L(DodgeChance, s),
            retreatThreshold = L(RetreatThreshold, s),
            coverUse = L(CoverUse, s),
            strafeFlipChance = L(StrafeFlipChance, s),
            strafeStrength = L(StrafeStrength, s),
            slideChance = L(SlideChance, s),
            abilityTiming = L(AbilityTiming, s),
            teamwork = L(Teamwork, s),
        };
    }

    private static float L(Vector2 range, float s) => Mathf.Lerp(range.x, range.y, s);

    public static string TierName(float skill) => skill >= HighRange.x ? "HIGH" : skill >= MediumRange.x ? "MED" : "LOW";

    // ---------- Bot CPU timing (read by PigPerformanceReadout; no allocations) ----------
    private static long cpuTicks;
    private static int cpuCalls;
    public static long CpuBegin() => System.Diagnostics.Stopwatch.GetTimestamp();
    public static void CpuEnd(long start)
    {
        cpuTicks += System.Diagnostics.Stopwatch.GetTimestamp() - start;
        cpuCalls++;
    }
    /// <summary>Total bot-AI milliseconds and bot updates since the last call, then resets.</summary>
    public static double ConsumeCpu(out int calls)
    {
        double ms = cpuTicks * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
        calls = cpuCalls;
        cpuTicks = 0;
        cpuCalls = 0;
        return ms;
    }
}

/// <summary>Live projectiles bots can see coming and dodge. Projectiles add themselves in Init and leave in OnDestroy.</summary>
public static class PigProjectileRegistry
{
    public struct Entry { public Component projectile; public Rigidbody body; public PigFighter owner; }
    public static readonly List<Entry> Live = new List<Entry>(64);

    public static void Add(Component projectile, PigFighter owner)
    {
        Live.Add(new Entry { projectile = projectile, body = projectile.GetComponent<Rigidbody>(), owner = owner });
    }

    public static void Remove(Component projectile)
    {
        for (int i = Live.Count - 1; i >= 0; i--)
        {
            if (Live[i].projectile != projectile) continue;
            Live[i] = Live[Live.Count - 1];
            Live.RemoveAt(Live.Count - 1);
            return;
        }
    }
}

/// <summary>F10: each bot's skill and current state above its head. Off by default; bots only have skills on the host.</summary>
public sealed class PigBotDebugOverlay : MonoBehaviour
{
    private static PigBotDebugOverlay instance;
    private GUIStyle style;

    public static void Toggle()
    {
        if (instance == null)
        {
            var go = new GameObject("Pig Bot Debug Overlay");
            go.hideFlags = HideFlags.DontSave;
            instance = go.AddComponent<PigBotDebugOverlay>();
            return;
        }
        instance.enabled = !instance.enabled;
    }

    private void OnDestroy()
    {
        if (instance == this) instance = null;
    }

    private void OnGUI()
    {
        PigUI.Apply();
        PigGame game = PigGame.Instance;
        Camera cam = Camera.main;
        if (game == null || game.allFighters == null || cam == null) return;
        if (style == null)
        {
            style = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.LowerCenter, fontSize = 13, fontStyle = FontStyle.Bold };
        }
        GUI.Label(new Rect(10f, 10f, 400f, 22f), "BOT SKILL OVERLAY [F10] (host only)");

        List<PigFighter> list = game.allFighters;
        for (int i = 0; i < list.Count; i++)
        {
            PigFighter f = list[i];
            if (f == null || !f.isAI || f.aiSkill < 0f || f.isEliminated) continue;
            Vector3 world = f.transform.position + Vector3.up * 2.8f;
            Vector3 sp = PigUI.FromScreen(cam.WorldToScreenPoint(world));
            if (sp.z <= 0f || sp.z > 140f) continue;
            string label = f.GetAiDebugLabel();
            float y = PigUI.Height - sp.y;
            Rect r = new Rect(sp.x - 80f, y - 40f, 160f, 40f);
            style.normal.textColor = Color.black;
            GUI.Label(new Rect(r.x + 1f, r.y + 1f, r.width, r.height), label, style);
            style.normal.textColor = f.aiSkill >= PigBotSkill.HighRange.x ? new Color(1f, 0.35f, 0.3f)
                : f.aiSkill >= PigBotSkill.MediumRange.x ? new Color(1f, 0.85f, 0.3f) : new Color(0.6f, 1f, 0.6f);
            GUI.Label(r, label, style);
        }
    }
}
