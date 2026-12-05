using UnityEngine;
using System.Collections.Generic;
using System.Text;

/// <summary>
/// Stage 3 results screen: placement, kills, damage dealt / taken, survival time, who eliminated you (killer, their pig,
/// finishing ability, named like the kill feed) and a recap of the last hits you took. Stays up until the player
/// picks Spectate / Play again (host-led in multiplayer, clients ready up) / Back to lobby. Victory gets a banner,
/// confetti and a gold burst on the pig.
/// All data is local-player only and comes from this machine's own pig (which it owns in every mode), so clients
/// get correct numbers without extra network traffic.
/// </summary>
public partial class PigGame
{
    // ======================== TRACKED STATS ========================

    public float playerMatchDamageTaken;
    private float matchStartTime;
    private float localSurvivalSeconds = -1f;   // frozen when the local player is eliminated (or the match ends)

    private struct HitRecord
    {
        public string attackerName;
        public PigAbilityType attackerAbility;
        public bool hasAttacker;
        public PigKillCause cause;
        public float amount;
        public float time;
    }

    private const int RECENT_HIT_CAPACITY = 8;
    private const int RECENT_HIT_SHOWN = 5;
    private const float RECENT_HIT_MERGE_WINDOW = 0.5f;   // storm ticks, minigun rounds, fire trails fold into one row
    private readonly HitRecord[] recentHits = new HitRecord[RECENT_HIT_CAPACITY];
    private int recentHitHead, recentHitCount;

    private bool localDeathRecorded;
    private string deathLine = "";

    /// <summary>Called from PigFighter.TakeDamage for every hit the local player actually receives (after reductions).</summary>
    public void RecordLocalDamageTaken(PigFighter attacker, PigKillCause cause, float amount)
    {
        if (amount <= 0f || localDeathRecorded) return;
        playerMatchDamageTaken += amount;
        bool hasAttacker = attacker != null && attacker != playerFighter;
        string name = hasAttacker ? attacker.fighterName : null;
        float now = Time.time;

        if (recentHitCount > 0)
        {
            int last = (recentHitHead - 1 + RECENT_HIT_CAPACITY) % RECENT_HIT_CAPACITY;
            HitRecord r = recentHits[last];
            if (r.cause == cause && r.hasAttacker == hasAttacker && r.attackerName == name && now - r.time < RECENT_HIT_MERGE_WINDOW)
            {
                r.amount += amount;
                r.time = now;
                recentHits[last] = r;
                return;
            }
        }
        recentHits[recentHitHead] = new HitRecord
        {
            attackerName = name,
            attackerAbility = hasAttacker ? attacker.abilityType : PigAbilityType.BellySlam,
            hasAttacker = hasAttacker,
            cause = cause,
            amount = amount,
            time = now
        };
        recentHitHead = (recentHitHead + 1) % RECENT_HIT_CAPACITY;
        if (recentHitCount < RECENT_HIT_CAPACITY) recentHitCount++;
    }

    /// <summary>Freeze survival time and capture who / what eliminated the local player (once).</summary>
    private void RecordLocalDeath()
    {
        if (localDeathRecorded || playerFighter == null) return;
        localDeathRecorded = true;
        localSurvivalSeconds = Time.time - matchStartTime;

        PigKillCause cause = playerFighter.lastDamageCause;
        PigFighter killer = cause == PigKillCause.Storm ? null
            : (playerFighter.lastAttacker != null ? playerFighter.lastAttacker : FindFighterByName(playerFighter.lastAttackerName));
        if (killer == playerFighter) killer = null;

        switch (cause)
        {
            case PigKillCause.Storm:        deathLine = "LOST TO THE STORM"; return;
            case PigKillCause.Fall:         if (killer == null) { deathLine = "FELL OUT OF THE WORLD"; return; } break;
            case PigKillCause.Disconnected: deathLine = "LEFT THE MATCH"; return;
        }
        if (killer == null && string.IsNullOrEmpty(playerFighter.lastAttackerName))
        {
            deathLine = cause == PigKillCause.BleedOut ? "BLED OUT" : "ELIMINATED";
            return;
        }
        string killerName = killer != null ? killer.fighterName : playerFighter.lastAttackerName;
        string pig = killer != null ? GetPigNameForAbility(killer.abilityType) : "";
        string how = killer != null ? GetCauseName(cause, killer.abilityType) : GetCauseName(cause, PigAbilityType.BellySlam);
        var sb = new StringBuilder("ELIMINATED BY ");
        sb.Append(FeedSafeName(killerName).ToUpperInvariant());
        if (pig.Length > 0) sb.Append("  •  ").Append(pig.ToUpperInvariant());
        if (how.Length > 0) sb.Append("  •  ").Append(how.ToUpperInvariant());
        deathLine = sb.ToString();
    }

    public static string GetPigNameForAbility(PigAbilityType t)
    {
        switch (t)
        {
            case PigAbilityType.WildWestLasso:      return "Sheriff Cowboy Pig";
            case PigAbilityType.BlizzardSlam:       return "Holiday Blizzard Pig";
            case PigAbilityType.DivineAscent:       return "Celestial Angel Pig";
            case PigAbilityType.NitroRam:           return "Hotrod Car Pig";
            case PigAbilityType.PumpkinBomb:        return "Spooky Pumpkin Pig";
            case PigAbilityType.AppleRocket:        return "Agent 67 Pig";
            case PigAbilityType.TidalBubble:        return "Deep Sea Aqua Pig";
            case PigAbilityType.HostileTakeover:    return "Big Boss Pig";
            case PigAbilityType.MinigunSuppression: return "War Pig";
            default:                                return "Classic Pig";
        }
    }

    /// <summary>Short name of what hit you, taken from the kill-feed wording ("Pumpkin Bomb", "Melee hit", "Storm").</summary>
    private string GetCauseName(PigKillCause cause, PigAbilityType ab)
    {
        switch (cause)
        {
            case PigKillCause.Storm:        return "Storm";
            case PigKillCause.Fall:         return "Knocked out of the world";
            case PigKillCause.BleedOut:     return "Bled out";
            case PigKillCause.SquadWipe:    return "Squad wiped";
            case PigKillCause.Bumper:       return "Bumper";
            case PigKillCause.Disconnected: return "Left the match";
            case PigKillCause.Unknown:      return "Hit";
        }
        GetFeedPhrase(cause, ab, true, out string verb, out string suffix);
        string s = suffix ?? "";
        string[] prefixes = { " with an ", " with a ", " with the ", " with ", " from the " };
        for (int i = 0; i < prefixes.Length; i++)
        {
            if (s.StartsWith(prefixes[i])) { s = s.Substring(prefixes[i].Length); break; }
        }
        s = s.Trim();
        if (s.Length == 0)
        {
            switch (cause)
            {
                case PigKillCause.Tackle:    s = "Melee"; break;
                case PigKillCause.Ability:   s = GetAbilityDisplayName(ab); break;
                case PigKillCause.Secondary: s = GetSecondaryAbilityDisplayName(ab); break;
                case PigKillCause.Ultimate:  s = PigFighter.GetUltimateDisplayName(ab); break;
                default:                     s = "Hit"; break;
            }
        }
        return s.Length > 0 ? char.ToUpperInvariant(s[0]) + s.Substring(1) : s;
    }

    // ======================== RESULTS TEXT (rebuilt only when the outcome changes) ========================

    private int resultsKey = int.MinValue;
    private string resTitle = "", resSubtitle = "", resPlace = "", resKills = "", resDealt = "", resTaken = "", resTime = "";
    private string resRecapHeader = "";
    private readonly List<string> resRecapRows = new List<string>(RECENT_HIT_SHOWN);
    private int resEntrants;

    private void RefreshResultsText()
    {
        bool dead = playerFighter != null && playerFighter.isEliminated;
        int kills = GetPlayerKills();
        int key = (matchEnded ? 1 : 0) | (playerWon ? 2 : 0) | (dead ? 4 : 0) | (playerRank << 3) | (kills << 16);
        if (key == resultsKey) return;
        resultsKey = key;

        if (dead) RecordLocalDeath();
        if (localSurvivalSeconds < 0f && matchEnded) localSurvivalSeconds = Time.time - matchStartTime;
        float survived = localSurvivalSeconds >= 0f ? localSurvivalSeconds : Time.time - matchStartTime;

        bool isTeamMode = currentPartyMode != BattlePartyMode.Solo;
        if (resEntrants <= 0)
        {
            if (isTeamMode)
            {
                var teams = new HashSet<int>();
                for (int i = 0; i < allFighters.Count; i++) if (allFighters[i] != null) teams.Add(allFighters[i].teamId);
                resEntrants = teams.Count;
            }
            else resEntrants = allFighters.Count;
        }

        resTitle = playerWon ? "VICTORY ROYALE"
            : (matchEnded ? $"MATCH OVER — #{playerRank}" : (isTeamMode ? $"SQUAD ELIMINATED — #{playerRank}" : $"ELIMINATED — #{playerRank}"));

        if (playerWon) resSubtitle = $"{currentPartyMode.ToString().ToUpperInvariant()} CHAMPION — YOU'RE THE LAST PIG STANDING!";
        else if (dead && deathLine.Length > 0) resSubtitle = matchEnded && !string.IsNullOrEmpty(matchWinnerName)
            ? $"{deathLine}\nCHAMPION: {matchWinnerName.ToUpperInvariant()}"
            : deathLine;
        else resSubtitle = !string.IsNullOrEmpty(matchWinnerName) ? $"CHAMPION: {matchWinnerName.ToUpperInvariant()}" : "";

        resPlace = resEntrants > 0 ? $"#{playerRank} / {resEntrants}" : $"#{playerRank}";
        resKills = kills.ToString();
        resDealt = Mathf.RoundToInt(playerMatchDamage).ToString();
        resTaken = Mathf.RoundToInt(playerMatchDamageTaken).ToString();
        int secs = Mathf.Max(0, Mathf.FloorToInt(survived));
        resTime = $"{secs / 60}:{secs % 60:00}";

        resRecapRows.Clear();
        resRecapHeader = "";
        if (dead && !playerWon && recentHitCount > 0)
        {
            float deathTime = matchStartTime + localSurvivalSeconds;
            int shown = Mathf.Min(RECENT_HIT_SHOWN, recentHitCount);
            resRecapHeader = "LAST HITS YOU TOOK";
            for (int n = 0; n < shown; n++)
            {
                // newest last, so the killing blow sits at the bottom of the list
                int idx = (recentHitHead - shown + n + RECENT_HIT_CAPACITY * 2) % RECENT_HIT_CAPACITY;
                HitRecord r = recentHits[idx];
                string who = r.hasAttacker ? FeedSafeName(r.attackerName) : "—";
                string what = GetCauseName(r.cause, r.attackerAbility);
                if (r.hasAttacker) what = GetPigNameForAbility(r.attackerAbility) + " • " + what;
                float before = Mathf.Max(0f, deathTime - r.time);
                resRecapRows.Add($"-{before:0.0}s    {who}    {what}    {Mathf.Max(1, Mathf.RoundToInt(r.amount))} DMG");
            }
        }
    }

    // ======================== VICTORY CONFETTI ========================

    private struct Confetto { public Vector2 pos, vel; public float phase, spin, size; public Color color; }
    private const int CONFETTI_COUNT = 140;
    private readonly Confetto[] confetti = new Confetto[CONFETTI_COUNT];
    private bool confettiStarted;
    private float confettiStartTime;
    private static readonly Color[] CONFETTI_COLORS =
    {
        new Color(1f, 0.85f, 0.15f), new Color(0.3f, 0.8f, 1f), new Color(1f, 0.35f, 0.5f),
        new Color(0.45f, 1f, 0.45f), new Color(0.85f, 0.5f, 1f), Color.white
    };

    private void StartVictoryCelebration()
    {
        if (confettiStarted) return;
        confettiStarted = true;
        confettiStartTime = Time.unscaledTime;
        for (int i = 0; i < CONFETTI_COUNT; i++)
        {
            bool left = (i & 1) == 0;
            confetti[i] = new Confetto
            {
                pos = new Vector2(left ? -10f : PigUI.Width + 10f, PigUI.Height * Random.Range(0.55f, 0.9f)),
                vel = new Vector2((left ? 1f : -1f) * Random.Range(250f, 700f), -Random.Range(500f, 1000f)),
                phase = Random.Range(0f, 6.28f),
                spin = Random.Range(6f, 14f),
                size = Random.Range(7f, 13f),
                color = CONFETTI_COLORS[i % CONFETTI_COLORS.Length]
            };
        }
        // Gold burst on the winning pig (seen in world space behind the banner)
        if (playerFighter != null)
        {
            Vector3 p = playerFighter.transform.position + Vector3.up * 1.2f;
            for (int i = 0; i < 36; i++)
                PigDustFx.Spawn(p + Random.insideUnitSphere * 0.8f, Random.Range(0.12f, 0.24f), 1.1f, 3.5f, true);
            PigFighter.SpawnParryBurst(p);   // gold ring flash
        }
    }

    private void DrawConfetti()
    {
        if (!confettiStarted || Event.current.type != EventType.Repaint) return;
        float age = Time.unscaledTime - confettiStartTime;
        if (age > 7f) return;
        float dt = Mathf.Min(Time.unscaledDeltaTime, 0.05f);
        float fade = age > 5.5f ? 1f - (age - 5.5f) / 1.5f : 1f;
        Color prev = GUI.color;
        for (int i = 0; i < CONFETTI_COUNT; i++)
        {
            Confetto c = confetti[i];
            c.vel.y += 900f * dt;                         // gravity
            c.vel *= 1f - 1.6f * dt;                      // air drag
            c.vel.y = Mathf.Min(c.vel.y, 160f);           // flutter-down speed
            c.pos += c.vel * dt;
            c.phase += c.spin * dt;
            confetti[i] = c;
            float w = c.size * Mathf.Abs(Mathf.Cos(c.phase)) + 2f;
            Color col = c.color; col.a = fade;
            GUI.color = col;
            GUI.DrawTexture(new Rect(c.pos.x - w * 0.5f, c.pos.y - c.size * 0.3f, w, c.size * 0.6f), Texture2D.whiteTexture);
        }
        GUI.color = prev;
    }

    // ======================== RESULTS MODAL ========================

    private GUIStyle resTitleStyle, resSubStyle, resStatValueStyle, resStatLabelStyle, resRecapStyle, resNoteStyle;
    private string resReadyLine = "";
    private int resReadyMask = -1;

    private void EnsureResultsStyles()
    {
        if (resTitleStyle != null) return;
        Font f = MainMenu.GetFortniteFont();
        resTitleStyle = new GUIStyle(GUI.skin.label) { font = f, fontSize = 40, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
        resSubStyle = new GUIStyle(GUI.skin.label) { font = f, fontSize = 15, fontStyle = FontStyle.Bold, wordWrap = true, alignment = TextAnchor.MiddleCenter, normal = { textColor = new Color(0.8f, 0.86f, 0.95f) } };
        resStatValueStyle = new GUIStyle(GUI.skin.label) { font = f, fontSize = 24, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter, normal = { textColor = Color.white } };
        resStatLabelStyle = new GUIStyle(GUI.skin.label) { font = f, fontSize = 11, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter, normal = { textColor = new Color(0.6f, 0.7f, 0.82f) } };
        resRecapStyle = new GUIStyle(GUI.skin.label) { font = f, fontSize = 13, alignment = TextAnchor.MiddleLeft, normal = { textColor = new Color(0.9f, 0.92f, 0.96f) } };
        resNoteStyle = new GUIStyle(GUI.skin.label) { font = f, fontSize = 12, fontStyle = FontStyle.Bold, wordWrap = true, alignment = TextAnchor.MiddleCenter, normal = { textColor = new Color(0.7f, 0.78f, 0.88f) } };
    }

    private static readonly string[] StatLabels = { "PLACE", "KILLS", "DAMAGE DEALT", "DAMAGE TAKEN", "SURVIVED" };

    private void DrawMatchEndModal()
    {
        EnsureResultsStyles();
        RefreshResultsText();
        if (playerWon) StartVictoryCelebration();

        PigMultiplayerController net = PigMultiplayerController.Instance;
        bool inRoom = net != null && net.InRoom;
        bool isTeamMode = currentPartyMode != BattlePartyMode.Solo;
        List<PigFighter> spectatable = GetSpectatableFighters();
        bool canSpectate = !playerWon && !matchEnded && spectatable.Count > 0;

        float modalW = Mathf.Min(680f, PigUI.Width - 40f);
        float recapH = resRecapRows.Count > 0 ? 30f + resRecapRows.Count * 22f : 0f;
        float modalH = 330f + recapH + (inRoom && matchEnded ? 26f : 0f);
        float modalX = (PigUI.Width - modalW) * 0.5f;
        float modalY = Mathf.Max(10f, (PigUI.Height - modalH) * 0.5f);

        GUIStyle modalBox = MainMenu.cardStyle != null ? MainMenu.cardStyle : GUI.skin.box;
        GUI.Box(new Rect(modalX, modalY, modalW, modalH), GUIContent.none, modalBox);

        // Title (victory pops in and gently pulses)
        Color titleColor = playerWon ? new Color(1f, 0.86f, 0.1f) : new Color(0.95f, 0.27f, 0.25f);
        float scale = 1f;
        if (playerWon)
        {
            float age = Time.unscaledTime - confettiStartTime;
            scale = age < 0.35f ? Mathf.Lerp(1.6f, 1f, age / 0.35f) : 1f + 0.03f * Mathf.Sin(Time.unscaledTime * 3f);
        }
        resTitleStyle.fontSize = Mathf.RoundToInt((playerWon ? 46f : 34f) * scale);
        MainMenu.DrawFortniteShadowLabel(new Rect(modalX + 10f, modalY + 14f, modalW - 20f, 54f), resTitle, resTitleStyle, titleColor, 3f);
        if (playerWon)
            MainMenu.DrawFittedLabel(new Rect(modalX + 10f, modalY + 64f, modalW - 20f, 18f), "#1", resStatLabelStyle, 9);

        float y = modalY + 84f;
        if (resSubtitle.Length > 0)
        {
            MainMenu.DrawFittedLabel(new Rect(modalX + 20f, y, modalW - 40f, 40f), resSubtitle, resSubStyle, 9, allowWrap: true);
        }
        y += 48f;

        // Stat tiles
        float gap = 8f;
        float tileW = (modalW - 40f - gap * 4f) / 5f;
        string[] values = { resPlace, resKills, resDealt, resTaken, resTime };
        Color prev = GUI.color;
        for (int i = 0; i < 5; i++)
        {
            Rect t = new Rect(modalX + 20f + i * (tileW + gap), y, tileW, 64f);
            GUI.color = new Color(0f, 0f, 0f, 0.35f);
            GUI.DrawTexture(t, Texture2D.whiteTexture);
            GUI.color = prev;
            resStatValueStyle.normal.textColor = i == 0 && playerWon ? new Color(1f, 0.86f, 0.1f) : Color.white;
            MainMenu.DrawFittedLabel(new Rect(t.x + 4f, t.y + 6f, t.width - 8f, 32f), values[i], resStatValueStyle, 10);
            MainMenu.DrawFittedLabel(new Rect(t.x + 4f, t.y + 40f, t.width - 8f, 18f), StatLabels[i], resStatLabelStyle, 7);
        }
        y += 76f;

        // Recent-damage recap
        if (resRecapRows.Count > 0)
        {
            MainMenu.DrawFittedLabel(new Rect(modalX + 24f, y, modalW - 48f, 22f), resRecapHeader, resStatLabelStyle, 8);
            y += 26f;
            for (int i = 0; i < resRecapRows.Count; i++)
            {
                bool killingBlow = i == resRecapRows.Count - 1;
                resRecapStyle.normal.textColor = killingBlow ? new Color(1f, 0.5f, 0.4f) : new Color(0.9f, 0.92f, 0.96f);
                MainMenu.DrawFittedLabel(new Rect(modalX + 30f, y, modalW - 60f, 20f), resRecapRows[i], resRecapStyle, 8);
                y += 22f;
            }
            y += 4f;
        }

        // Party readiness (multiplayer, after the match)
        if (inRoom && matchEnded)
        {
            RefreshReadyLine(net);
            MainMenu.DrawFittedLabel(new Rect(modalX + 20f, y, modalW - 40f, 22f), resReadyLine, resNoteStyle, 8);
            y += 26f;
        }

        // Buttons
        GUIStyle yellow = MainMenu.btnFortniteYellowStyle != null ? MainMenu.btnFortniteYellowStyle : GUI.skin.button;
        GUIStyle dark = MainMenu.btnFortniteDarkStyle != null ? MainMenu.btnFortniteDarkStyle : GUI.skin.button;
        GUIStyle cyan = MainMenu.btnFortniteCyanStyle != null ? MainMenu.btnFortniteCyanStyle : GUI.skin.button;

        float btnW = (modalW - 40f - gap * 2f) / 3f;
        float btnH = 46f;
        float bx = modalX + 20f;
        float by = modalY + modalH - btnH - 18f;

        // 1. Spectate (only while the match is still going)
        bool oldEnabled = GUI.enabled;
        GUI.enabled = canSpectate;
        if (MainMenu.DrawFittedButton(new Rect(bx, by, btnW, btnH), isTeamMode ? "SPECTATE TEAMMATE" : "SPECTATE", canSpectate ? cyan : dark, 9))
        {
            StartSpectating();
        }
        GUI.enabled = oldEnabled;
        bx += btnW + gap;

        // 2. Play again
        if (!inRoom)
        {
            if (MainMenu.DrawFittedButton(new Rect(bx, by, btnW, btnH), "PLAY AGAIN", yellow, 9))
                pendingRestart = true;   // deferred to Update: restarting destroys this object
        }
        else if (net.IsHost)
        {
            bool allReady = net.AreAllPartyMembersReady();
            GUI.enabled = matchEnded && allReady;
            string label = !matchEnded ? "PLAY AGAIN (AFTER MATCH)" : (allReady ? "START NEXT MATCH" : "WAITING FOR PARTY");
            if (MainMenu.DrawFittedButton(new Rect(bx, by, btnW, btnH), label, GUI.enabled ? yellow : dark, 8))
                pendingRestart = true;
            GUI.enabled = oldEnabled;
        }
        else
        {
            GUI.enabled = matchEnded;
            string label = !matchEnded ? "MATCH IN PROGRESS" : (net.isLocalReady ? "READY ✓ (CANCEL)" : "READY FOR NEXT MATCH");
            if (MainMenu.DrawFittedButton(new Rect(bx, by, btnW, btnH), label, net.isLocalReady ? cyan : yellow, 8))
                net.ToggleReady();
            GUI.enabled = oldEnabled;
        }
        bx += btnW + gap;

        // 3. Back to lobby
        if (MainMenu.DrawFittedButton(new Rect(bx, by, btnW, btnH), "BACK TO LOBBY", dark, 9))
        {
            ReturnToLobbyFromMatch();
        }

        DrawConfetti();
    }

    /// <summary>"READY: Alice ✓  Bob …" for the host; "Waiting for the host…" for clients. Rebuilt only when readiness changes.</summary>
    private void RefreshReadyLine(PigMultiplayerController net)
    {
        int mask = net.IsHost ? 1 : 0;
        var players = net.lobbyPlayers;
        for (int i = 0; i < players.Count && i < 28; i++)
            if (players[i] != null && (players[i].isHost || players[i].isReady)) mask |= 2 << i;
        mask ^= players.Count << 29;
        if (mask == resReadyMask) return;
        resReadyMask = mask;

        if (!net.IsHost)
        {
            resReadyLine = net.isLocalReady ? "YOU'RE READY — WAITING FOR THE HOST TO START THE NEXT MATCH" : "READY UP SO THE HOST CAN START THE NEXT MATCH";
            return;
        }
        var sb = new StringBuilder("READY: ");
        int ready = 0, total = 0;
        for (int i = 0; i < players.Count; i++)
        {
            var p = players[i];
            if (p == null || p.isHost) continue;
            total++;
            if (p.isReady) ready++;
            sb.Append(FeedSafeName(p.name)).Append(p.isReady ? " ✓   " : " …   ");
        }
        resReadyLine = total == 0 ? "NO OTHER PLAYERS IN THE PARTY" : sb.Append($"({ready}/{total})").ToString();
    }
}
