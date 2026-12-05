using UnityEngine;

// Smart-bot teamwork in Duos/Squads (Stage 5): squad leader (a human teammate first), regrouping and following,
// helping a teammate under attack, guarding revives, support abilities and enemy pings. Tunables in PigBotSkill.
public partial class PigFighter
{
    private PigFighter aiTeamLeader;      // null = no team, or this bot leads
    private PigFighter aiAllyInDanger;    // teammate hit in the last 3 s (within DefendRange)
    private PigFighter aiAllyAttacker;    // ...and who hit it
    private PigFighter aiGuardDowned;     // downed teammate another teammate is reviving
    private float aiNextBotPingTime;
    private bool aiFollowOffsetSet;
    private Vector3 aiFollowOffset;

    /// <summary>Think-rate team scan: leader, teammate under attack, and the Angel's Holy Shield for hurt teammates.</summary>
    private void UpdateAiTeam()
    {
        aiTeamLeader = null;
        aiAllyInDanger = null;
        aiAllyAttacker = null;
        PigGame game = PigGame.Instance;
        if (game == null || game.allFighters == null || game.currentPartyMode == BattlePartyMode.Solo) return;

        var list = game.allFighters;
        PigFighter human = null, firstBot = null;
        int firstBotIndex = int.MaxValue, selfIndex = -1;
        float newestHurt = 3f;
        float defendSq = PigBotSkill.DefendRange * PigBotSkill.DefendRange;
        for (int i = 0; i < list.Count; i++)
        {
            PigFighter f = list[i];
            if (f == this) { selfIndex = i; continue; }
            if (f == null || f.isEliminated || f.isDowned || f.isSkydiving || f.isBattleBusPassenger || !IsAlly(f)) continue;
            if (!f.isAI) { if (human == null) human = f; }
            else if (firstBot == null) { firstBot = f; firstBotIndex = i; }

            float since = Time.time - f.aiLastHurtTime;
            PigFighter attacker = f.lastAttacker;
            if (since < newestHurt && attacker != null && !attacker.isEliminated && !attacker.isDowned && !IsAlly(attacker) &&
                (f.transform.position - transform.position).sqrMagnitude < defendSq)
            {
                newestHurt = since;
                aiAllyInDanger = f;
                aiAllyAttacker = attacker;
            }
        }
        if (aiAllyInDanger != null && Random.value >= aiProfile.teamwork + 0.3f) aiAllyInDanger = null;   // loners don't come to help (still prefer the attacker as a target)
        // A human teammate leads; otherwise the first living bot of the team in the fighter list
        aiTeamLeader = human != null ? human : (firstBot != null && firstBotIndex < selfIndex ? firstBot : null);

        if (abilityType == PigAbilityType.DivineAscent && secondaryAbilityCooldown <= 0f && !isHolyShieldActive &&
            Random.value < aiProfile.teamwork && AiHurtAllyNear(HOLY_SHIELD_TEAM_HEAL_RADIUS * 0.8f, PigBotSkill.HurtAllyRatio))
            ActivateSecondaryAbility();
    }

    private bool AiHurtAllyNear(float radius, float ratio)
    {
        if (PigGame.Instance == null || PigGame.Instance.allFighters == null) return false;
        var list = PigGame.Instance.allFighters;
        float r2 = radius * radius;
        for (int i = 0; i < list.Count; i++)
        {
            PigFighter f = list[i];
            if (f == null || f == this || f.isEliminated || f.isDowned || !IsAlly(f)) continue;
            if ((f.currentHP + f.shieldPoints) / Mathf.Max(1f, f.maxHP) >= ratio) continue;
            if ((f.transform.position - transform.position).sqrMagnitude <= r2) return true;
        }
        return false;
    }

    private bool AiAnotherAllyReviving(PigFighter downed)
    {
        var list = PigGame.Instance != null ? PigGame.Instance.allFighters : null;
        if (list == null) return false;
        for (int i = 0; i < list.Count; i++)
        {
            PigFighter f = list[i];
            if (f != null && f != this && !f.isEliminated && !f.isDowned && f.activeReviveTarget == downed && IsAlly(f)) return true;
        }
        return false;
    }

    private bool AiAllyRevivingNear(float radius)
    {
        var list = PigGame.Instance != null ? PigGame.Instance.allFighters : null;
        if (list == null) return false;
        float r2 = radius * radius;
        for (int i = 0; i < list.Count; i++)
        {
            PigFighter f = list[i];
            if (f == null || f == this || f.isEliminated || f.activeReviveTarget == null || !IsAlly(f)) continue;
            if ((f.transform.position - transform.position).sqrMagnitude <= r2) return true;
        }
        return false;
    }

    /// <summary>Ultimates that help the squad: Heaven's Halo, Untouchable's squad aura, Whiteout over a revive.</summary>
    private bool AiUltSupportsTeam()
    {
        var ult = PigUltimateSettings.Get();
        switch (abilityType)
        {
            case PigAbilityType.DivineAscent:
                float r = ult.heavensHalo.radius * 0.8f;
                return FindNearestDownedAlly(r) != null || AiHurtAllyNear(r, 0.45f);
            case PigAbilityType.HostileTakeover:
                return CountAlliesNear(ult.untouchable.squadAuraRadius) > 0 && CountEnemiesNearPoint(transform.position, 15f) > 0;
            case PigAbilityType.BlizzardSlam:
                return AiAllyRevivingNear(ult.whiteout.radius * 0.7f) && CountEnemiesNearPoint(transform.position, 25f) > 0;
        }
        return false;
    }

    // ---------- Movement while roaming ----------

    private bool AiMoveTo(Vector3 point, float stopDistance, out float move, out float turn)
    {
        move = 0f;
        turn = 0f;
        Vector3 to = point - transform.position;
        to.y = 0f;
        float d = to.magnitude;
        if (d <= stopDistance) return false;
        turn = Mathf.Clamp(Vector3.SignedAngle(transform.forward, to / d, Vector3.up) * 0.07f, -1f, 1f);
        move = d > 4f ? 1f : 0.6f;
        if (d > 10f) doubleTapSprintActive = true;
        return true;
    }

    /// <summary>Guard a teammate's revive, run to a teammate under attack, or regroup when past the leash.</summary>
    private bool AiTeamUrgentMovement(out float move, out float turn)
    {
        move = 0f;
        turn = 0f;
        if (aiGuardDowned != null && (aiGuardDowned.isEliminated || !aiGuardDowned.isDowned)) aiGuardDowned = null;
        if (aiGuardDowned != null)
        {
            aiState = PigBotState.Regrouping;
            if (!AiMoveTo(aiGuardDowned.transform.position, 4f, out move, out turn))
                turn = 0.35f;   // in position: look around for threats
            return true;
        }

        if (aiAllyInDanger != null && !aiAllyInDanger.isEliminated)
        {
            aiState = PigBotState.Regrouping;
            if (AiMoveTo(aiAllyInDanger.transform.position, 6f, out move, out turn)) return true;
        }

        PigFighter leader = aiTeamLeader;
        if (leader == null || leader.isEliminated || leader.isDowned) return false;
        float leash = Mathf.Lerp(PigBotSkill.TeamLeash.x, PigBotSkill.TeamLeash.y, aiProfile.teamwork);
        Vector3 to = leader.transform.position - transform.position;
        to.y = 0f;
        if (to.magnitude <= leash) return false;
        aiState = PigBotState.Regrouping;
        return AiMoveTo(leader.transform.position, leash * 0.5f, out move, out turn);
    }

    /// <summary>Team players stay at a spot around the leader (outdoors); loose ones roam on their own inside the leash.</summary>
    private bool AiTeamFollowMovement(BlitzIslandGenerator island, out float move, out float turn)
    {
        move = 0f;
        turn = 0f;
        PigFighter leader = aiTeamLeader;
        if (leader == null || leader.isEliminated || leader.isDowned || aiProfile.teamwork < PigBotSkill.FollowMinTeamwork) return false;
        Vector3 lp = leader.transform.position;
        if (island != null && island.FindBuildingAt(lp) != null) return false;   // leader indoors: roam nearby instead
        if (!aiFollowOffsetSet)
        {
            aiFollowOffsetSet = true;
            aiFollowOffset = new Vector3(Mathf.Cos(aiWanderAngle), 0f, Mathf.Sin(aiWanderAngle)) * PigBotSkill.FollowOffset;
        }
        aiState = PigBotState.Regrouping;
        if (!AiMoveTo(lp + aiFollowOffset, 2.5f, out move, out turn))
            turn = Mathf.Clamp(Vector3.SignedAngle(transform.forward, leader.transform.forward, Vector3.up) * 0.03f, -0.5f, 0.5f);
        return true;
    }

    // ---------- Pings ----------

    /// <summary>A bot on the local player's team pings an enemy it just spotted (rate-limited per bot and per team).</summary>
    private void AiMaybePingEnemy(PigFighter enemy)
    {
        if (Time.time < aiNextBotPingTime || enemy == null) return;
        PigGame game = PigGame.Instance;
        PigPingSystem pings = PigPingSystem.Instance;
        if (game == null || pings == null || game.currentPartyMode == BattlePartyMode.Solo) return;
        PigFighter player = game.playerFighter;
        if (player == null || player == this || player.isEliminated || !IsAlly(player)) return;
        if ((enemy.transform.position - player.transform.position).sqrMagnitude < 64f) return;   // the player is right there
        if (Random.value >= aiProfile.teamwork || !PigBotSkill.TryTeamPing(teamId)) return;
        aiNextBotPingTime = Time.time + PigBotSkill.BotPingCooldown;
        pings.PlaceBotPing(this, PigPingType.Enemy, enemy.transform.position);
    }
}
