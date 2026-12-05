using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;

/// <summary>
/// Stage 6 bot tuning: per-fighter kills, damage dealt, time alive and placement for every match, printed to the
/// Console at match end and appended to a CSV (Editor: Logs/PigBotStats.csv; builds: persistentDataPath).
/// Host-side; records only small structs during the match, and allocates only when the report is written.
/// </summary>
public static class PigBotStats
{
    private sealed class Row
    {
        public int kills;
        public float damage;
        public float eliminatedAt = -1f;
    }

    private static readonly Dictionary<PigFighter, Row> rows = new Dictionary<PigFighter, Row>();
    private static float matchStart;
    private static bool reported;

    public static void BeginMatch()
    {
        rows.Clear();
        matchStart = Time.time;
        reported = false;
    }

    private static Row Get(PigFighter f)
    {
        if (!rows.TryGetValue(f, out Row r))
        {
            r = new Row();
            rows[f] = r;
        }
        return r;
    }

    public static void RecordDamage(PigFighter attacker, PigFighter victim, float amount)
    {
        if (attacker == null || attacker == victim || amount <= 0f || attacker.IsAlly(victim)) return;
        Get(attacker).damage += amount;
    }

    public static void RecordElimination(PigFighter pig)
    {
        if (pig == null) return;
        Row r = Get(pig);
        if (r.eliminatedAt < 0f) r.eliminatedAt = Time.time;
        PigFighter killer = pig.lastAttacker;
        if (killer != null && killer != pig && pig.lastDamageCause != PigKillCause.Storm && !killer.IsAlly(pig)) Get(killer).kills++;
    }

    /// <summary>Placement per team: 1 + teams that outlasted it (a team is out when its last member is eliminated).</summary>
    public static void WriteReport(List<PigFighter> fighters, BattlePartyMode mode)
    {
        if (reported || fighters == null || fighters.Count == 0) return;
        reported = true;
        float now = Time.time;

        var teamOut = new Dictionary<int, float>();   // team -> time its last member went out (+inf = alive)
        foreach (PigFighter f in fighters)
        {
            if (f == null) continue;
            float outAt = f.isEliminated ? (rows.TryGetValue(f, out Row r) && r.eliminatedAt >= 0f ? r.eliminatedAt : now) : float.PositiveInfinity;
            teamOut[f.teamId] = teamOut.TryGetValue(f.teamId, out float t) ? Mathf.Max(t, outAt) : outAt;
        }

        var lines = new List<(int place, PigFighter f, Row r)>();
        foreach (PigFighter f in fighters)
        {
            if (f == null) continue;
            float mine = teamOut[f.teamId];
            int place = 1;
            foreach (var pair in teamOut) if (pair.Key != f.teamId && pair.Value > mine) place++;
            lines.Add((place, f, Get(f)));
        }
        lines.Sort((a, b) => a.place != b.place ? a.place.CompareTo(b.place) : b.r.kills.CompareTo(a.r.kills));

        CultureInfo inv = CultureInfo.InvariantCulture;
        var sb = new StringBuilder();
        sb.AppendLine($"=== PIG BOT MATCH REPORT | {mode} | {fighters.Count} fighters | difficulty x{PigBotSkill.GlobalDifficulty.ToString("F2", inv)} ===");
        sb.AppendLine("Place | Name                 | Tier | Skill | Pig             | Kills | Damage | Alive s");
        var csv = new StringBuilder();
        string matchId = System.DateTime.Now.ToString("yyyyMMdd-HHmmss", inv);
        float[] tierKills = new float[4], tierDamage = new float[4], tierAlive = new float[4], tierPlace = new float[4];
        int[] tierCount = new int[4];
        foreach (var (place, f, r) in lines)
        {
            bool bot = f.isAI && f.aiSkill >= 0f;
            string tier = bot ? PigBotSkill.TierName(f.aiSkill) : "HUMAN";
            int ti = !bot ? 3 : tier == "HIGH" ? 2 : tier == "MED" ? 1 : 0;
            float alive = (r.eliminatedAt >= 0f ? r.eliminatedAt : now) - matchStart;
            tierKills[ti] += r.kills; tierDamage[ti] += r.damage; tierAlive[ti] += alive; tierPlace[ti] += place; tierCount[ti]++;
            string skill = bot ? f.aiSkill.ToString("F2", inv) : "  -  ";
            sb.AppendLine($"{place,5} | {Trim(f.fighterName, 20),-20} | {tier,-4} | {skill,5} | {f.abilityType,-15} | {r.kills,5} | {r.damage.ToString("F0", inv),6} | {alive.ToString("F0", inv),7}");
            csv.AppendLine(string.Join(",", matchId, mode, PigBotSkill.GlobalDifficulty.ToString("F2", inv), Csv(f.fighterName), bot ? "bot" : "human",
                bot ? f.aiSkill.ToString("F3", inv) : "", tier, f.teamId.ToString(inv), f.abilityType, r.kills.ToString(inv),
                r.damage.ToString("F1", inv), alive.ToString("F1", inv), place.ToString(inv)));
        }
        sb.AppendLine("By tier (averages):");
        string[] names = { "LOW", "MED", "HIGH", "HUMAN" };
        for (int i = 0; i < 4; i++)
        {
            int n = tierCount[i];
            if (n == 0) continue;
            sb.AppendLine($"  {names[i],-5} n={n,2} | kills {(tierKills[i] / n).ToString("F2", inv)} | damage {(tierDamage[i] / n).ToString("F0", inv)} | alive {(tierAlive[i] / n).ToString("F0", inv)} s | place {(tierPlace[i] / n).ToString("F1", inv)}");
        }
        Debug.Log(sb.ToString());

        try
        {
            string path = Application.isEditor ? Path.Combine("Logs", "PigBotStats.csv") : Path.Combine(Application.persistentDataPath, "PigBotStats.csv");
            string dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            if (!File.Exists(path)) File.WriteAllText(path, "match,mode,difficulty,name,kind,skill,tier,team,pig,kills,damage,alive_s,placement\n");
            File.AppendAllText(path, csv.ToString());
            Debug.Log("Bot stats appended to " + Path.GetFullPath(path));
        }
        catch (System.Exception e)
        {
            Debug.LogWarning("Could not write bot stats CSV: " + e.Message);
        }
    }

    private static string Trim(string s, int max) => string.IsNullOrEmpty(s) ? "?" : s.Length <= max ? s : s.Substring(0, max);
    private static string Csv(string s) => "\"" + (s ?? "").Replace("\"", "'") + "\"";

#if UNITY_EDITOR
    // ---------- Bots-only test helpers (Play mode) ----------
    [UnityEditor.MenuItem("Tools/Pig Royale/Bots/Bot Test: Leave Match And Spectate")]
    private static void LeaveAndSpectate()
    {
        PigGame game = PigGame.Instance;
        if (!Application.isPlaying || game == null || game.playerFighter == null || game.playerFighter.isEliminated)
        {
            Debug.Log("Start a match (after the bus drop) first.");
            return;
        }
        game.playerFighter.EliminatePig();   // normal elimination: the bots play the match out and the report prints at the end
        game.StartSpectating();
    }

    [UnityEditor.MenuItem("Tools/Pig Royale/Bots/Time Scale x1")] private static void Speed1() => Time.timeScale = 1f;
    [UnityEditor.MenuItem("Tools/Pig Royale/Bots/Time Scale x3")] private static void Speed3() => Time.timeScale = 3f;

    [UnityEditor.MenuItem("Tools/Pig Royale/Bots/Difficulty: Easy (x0.7)")] private static void Easy() => SetDifficulty(0.7f);
    [UnityEditor.MenuItem("Tools/Pig Royale/Bots/Difficulty: Normal (x1.0)")] private static void Normal() => SetDifficulty(1f);
    [UnityEditor.MenuItem("Tools/Pig Royale/Bots/Difficulty: Hard (x1.3)")] private static void Hard() => SetDifficulty(1.3f);

    private static void SetDifficulty(float v)
    {
        PigBotSkill.GlobalDifficulty = v;
        Debug.Log($"Bot difficulty x{v} (applies to bots spawned from the next match on).");
    }
#endif
}
