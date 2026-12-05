using UnityEngine;

// Smart-bot movement (Stage 3): role spacing, zig-zags, jumps and slides, projectile dodging, cover and peeking,
// disengaging when outnumbered, third-partying and holding upstairs rooms. Host-side only; tunables in PigBotSkill.
public partial class PigFighter
{
    private float aiZigTimer;
    private float aiZigSign = 1f;
    private bool aiWantsSlide;                // consumed by the slide trigger in the movement code
    private float aiBackCheckTimer;
    private bool aiBackUnsafe;
    private float aiDodgeScanTimer;
    private float aiDodgeTimer;
    private Vector3 aiDodgeDir;
    private bool aiDodgeJump, aiDodgeSlide;
    private Component aiLastJudgedProjectile;
    private float aiTacticTimer;
    private float aiCoverTimer;
    private float aiCoverSearchCooldown;
    private Vector3 aiCoverPoint;
    private float aiDisengageTimer;
    private float aiHighGroundTimer;
    private bool aiHoldHighGround;
    private bool aiIndoors;
    private PigFighter aiThirdPartyTarget;
    private float aiThirdPartyCooldown;

    private float AiSelfHealthRatio() => (currentHP + shieldPoints) / Mathf.Max(1f, maxHP);

    private int CountAlliesNear(float radius)
    {
        if (PigGame.Instance == null || PigGame.Instance.allFighters == null) return 0;
        float radSq = radius * radius;
        int count = 0;
        var fighters = PigGame.Instance.allFighters;
        for (int i = 0; i < fighters.Count; i++)
        {
            PigFighter f = fighters[i];
            if (f == null || f == this || f.isEliminated || f.isDowned || f.isSkydiving || f.isBattleBusPassenger || !IsAlly(f)) continue;
            Vector3 d = f.transform.position - transform.position;
            d.y = 0f;
            if (d.sqrMagnitude <= radSq) count++;
        }
        return count;
    }

    // ---------- Fighting movement ----------

    /// <summary>
    /// Ranged pigs (Agent 67, Pumpkin, Blizzard, Aqua) keep RangedMin..MaxRange and back off from brawlers;
    /// brawlers close in. Everyone zig-zags instead of running straight, and skilled bots mix in jumps and slides.
    /// </summary>
    private void AiCombatMovement(float dist, ref float move, ref float strafe, ref bool jump)
    {
        float s = aiProfile.skill;
        bool flip = false;
        aiZigTimer -= Time.deltaTime;
        if (aiZigTimer <= 0f)
        {
            aiZigTimer = Mathf.Lerp(PigBotSkill.ZigInterval.x, PigBotSkill.ZigInterval.y, s) * Random.Range(0.7f, 1.3f);
            aiZigSign = -aiZigSign;
            flip = true;
        }
        if (aiHoldHighGround)
        {
            move = 0f;
            strafe = 0f;
            return;
        }

        float strength = aiProfile.strafeStrength;
        if (dist <= 3.2f)
        {
            // Close-quarters strafing & jumping
            move = 0.55f;
            strafe = aiStrafeSign * strength;
            if (flip && Random.value < 0.2f + 0.35f * s) jump = true;
            return;
        }

        PigFighter t = currentAiTarget;
        if (PigBotSkill.IsRangedPig(abilityType))
        {
            UpdateAiBackSafety();
            float minRange = Mathf.Lerp(3.5f, PigBotSkill.RangedMinRange, s);
            bool brawlerThreat = !PigBotSkill.IsRangedPig(t.abilityType);
            if (dist < minRange && brawlerThreat)
            {
                move = aiBackUnsafe ? 0.2f : -0.85f;   // can't back up: circle instead
                strafe = aiZigSign * (aiBackUnsafe ? 1f : strength);
                return;
            }
            if (dist <= PigBotSkill.RangedMaxRange)
            {
                move = dist < (minRange + PigBotSkill.RangedMaxRange) * 0.5f ? (aiBackUnsafe ? 0f : -0.15f) : 0.25f;
                strafe = aiZigSign * strength;
                return;
            }
        }

        // Closing in: zig-zag, sprint from afar, jumps and slides on direction changes
        move = 1f;
        strafe = aiZigSign * strength * 0.8f;
        if (dist > 8f) doubleTapSprintActive = true;
        if (flip && dist > 5f)
        {
            if (dist < 14f && Random.value < aiProfile.slideChance) aiWantsSlide = true;
            else if (Random.value < Mathf.Lerp(PigBotSkill.ApproachJumpChance.x, PigBotSkill.ApproachJumpChance.y, s)) jump = true;
        }
    }

    /// <summary>Throttled: is backing up 4 m about to put the bot in the sea, the storm or a wall?</summary>
    private void UpdateAiBackSafety()
    {
        aiBackCheckTimer -= Time.deltaTime;
        if (aiBackCheckTimer > 0f) return;
        aiBackCheckTimer = 0.25f * Random.Range(0.8f, 1.2f);
        Vector3 behind = transform.position - transform.forward * 4f;
        BlitzIslandGenerator island = BlitzIslandGenerator.Instance;
        bool unsafeSpot = island != null && island.GetWorldHeight(behind.x, behind.z) < 1.15f && island.IsOverOpenOcean(behind);
        PigGame game = PigGame.Instance;
        if (!unsafeSpot && game != null)
            unsafeSpot = Vector2.Distance(new Vector2(behind.x, behind.z), game.currentStormCenter) > game.currentStormRadius * 0.94f;
        aiBackUnsafe = unsafeSpot || CheckObstacleInDirection(-transform.forward, 1.6f);
    }

    /// <summary>
    /// Cover and disengaging (decided every TacticInterval): duck behind something that blocks the target's view when
    /// hurt or waiting on a cooldown and peek once ready; back off from 2+ enemies alone. True = movement was set.
    /// </summary>
    private bool AiTacticalMovement(float dist, ref float move, ref float strafe, ref float turn)
    {
        float dt = Time.deltaTime;
        if (aiCoverTimer > 0f) aiCoverTimer -= dt;
        if (aiDisengageTimer > 0f) aiDisengageTimer -= dt;
        if (aiCoverSearchCooldown > 0f) aiCoverSearchCooldown -= dt;
        PigFighter t = currentAiTarget;
        float selfRatio = AiSelfHealthRatio();
        float s = aiProfile.skill;

        aiTacticTimer -= dt;
        if (aiTacticTimer <= 0f)
        {
            aiTacticTimer = PigBotSkill.TacticInterval * Random.Range(0.8f, 1.2f);

            // Outnumbered alone: back off unless clearly healthier
            if (aiDisengageTimer <= 0f && s >= PigBotSkill.OutnumberedMinSkill &&
                CountEnemiesNearPoint(transform.position, 14f) >= 2 && CountAlliesNear(15f) == 0)
            {
                float targetRatio = (t.currentHP + t.shieldPoints) / Mathf.Max(1f, t.maxHP);
                if (selfRatio < targetRatio + 0.4f && Random.value < s + 0.2f)
                {
                    aiDisengageTimer = Random.Range(2.5f, 3.5f);
                    AiTryStartCover(t, 3.5f);
                }
            }

            // Cover while hurt, or (ranged) while waiting on the [Q] cooldown
            if (aiCoverTimer <= 0f && aiDisengageTimer <= 0f && !aiHoldHighGround && dist > 5f)
            {
                bool ranged = PigBotSkill.IsRangedPig(abilityType);
                bool waiting = ranged && abilityCooldown > 1.5f && selfRatio < 0.75f;
                bool hurt = selfRatio < 0.5f;
                if ((waiting || hurt) && Random.value < aiProfile.coverUse)
                    AiTryStartCover(t, hurt ? PigBotSkill.CoverMaxTime : abilityCooldown + 0.3f);
            }

            // Peek: the [Q] is back and the bot isn't badly hurt
            if (aiCoverTimer > 0f && aiDisengageTimer <= 0f && abilityCooldown <= 0f && selfRatio >= 0.5f) aiCoverTimer = 0f;
        }

        if (aiCoverTimer > 0f)
        {
            if (dist < 4.5f)
            {
                aiCoverTimer = 0f;   // they came round the corner: fight
                return false;
            }
            aiState = PigBotState.Retreating;
            AiMoveToCover(ref move, ref strafe, ref turn);
            return true;
        }

        if (aiDisengageTimer > 0f)
        {
            aiState = PigBotState.Retreating;
            Vector3 away = transform.position - t.transform.position;
            away.y = 0f;
            if (away.sqrMagnitude < 0.01f) away = -transform.forward;
            turn = Mathf.Clamp(Vector3.SignedAngle(transform.forward, away.normalized, Vector3.up) * 0.07f, -1f, 1f);
            move = 1f;
            strafe = aiZigSign * 0.4f;
            doubleTapSprintActive = true;
            return true;
        }
        return false;
    }

    /// <summary>Sprint to the cover point; once there stand still, facing the target (turn already set) to peek.</summary>
    private void AiMoveToCover(ref float move, ref float strafe, ref float turn)
    {
        Vector3 to = aiCoverPoint - transform.position;
        to.y = 0f;
        strafe = 0f;
        if (to.sqrMagnitude > 1.44f)
        {
            turn = Mathf.Clamp(Vector3.SignedAngle(transform.forward, to.normalized, Vector3.up) * 0.07f, -1f, 1f);
            move = 1f;
            doubleTapSprintActive = true;
        }
        else
        {
            move = 0f;
        }
    }

    private bool AiTryStartCover(PigFighter threat, float duration)
    {
        if (aiCoverSearchCooldown > 0f || aiIndoors || threat == null) return false;
        aiCoverSearchCooldown = PigBotSkill.CoverSearchCooldown;
        if (!AiFindCover(threat.transform.position, out Vector3 point)) return false;
        aiCoverPoint = point;
        aiCoverTimer = Mathf.Min(duration, PigBotSkill.CoverMaxTime);
        return true;
    }

    /// <summary>
    /// Up to 8 spots CoverSearchRadius away (never toward the threat): one the bot can walk straight to and the threat
    /// can't see. At most 16 raycasts, and only when a bot actually wants cover.
    /// </summary>
    private bool AiFindCover(Vector3 threatPos, out Vector3 point)
    {
        point = Vector3.zero;
        BlitzIslandGenerator island = BlitzIslandGenerator.Instance;
        if (island == null) return false;
        Vector3 pos = transform.position;
        Vector3 eye = threatPos + Vector3.up * 1.2f;
        Vector3 me = pos + Vector3.up * 1.0f;
        Vector3 toThreat = threatPos - pos;
        toThreat.y = 0f;
        toThreat = toThreat.sqrMagnitude > 0.01f ? toThreat.normalized : transform.forward;
        float start = Random.Range(0f, 45f);
        float bestDot = 2f;
        bool found = false;
        for (int i = 0; i < 8; i++)
        {
            Vector3 dir = Quaternion.Euler(0f, start + i * 45f, 0f) * Vector3.forward;
            float d = Vector3.Dot(dir, toThreat);
            if (d > 0.35f) continue;
            Vector3 c = pos + dir * PigBotSkill.CoverSearchRadius;
            c.y = island.GetWorldHeight(c.x, c.z);
            if (c.y < 1.15f && island.IsOverOpenOcean(c)) continue;
            Vector3 chest = c + Vector3.up * 1.0f;
            if (AiRayBlocked(me, chest)) continue;      // can't walk straight there
            if (!AiRayBlocked(eye, chest)) continue;    // the threat would still see it
            if (d < bestDot)
            {
                bestDot = d;
                point = c;
                found = true;
            }
        }
        return found;
    }

    // ---------- Upstairs defense ----------

    /// <summary>
    /// Skilled bots in an upstairs room with a target outside hold the room and shoot from the window instead of
    /// running down and out (brawlers only while hurt). Re-checked every TacticInterval.
    /// </summary>
    private void UpdateAiHighGround(BlitzIslandGenerator island, PigBuildingNav selfBuilding)
    {
        aiIndoors = selfBuilding != null;
        aiHighGroundTimer -= Time.deltaTime;
        if (aiHighGroundTimer > 0f) return;
        aiHighGroundTimer = PigBotSkill.TacticInterval * Random.Range(0.8f, 1.2f);
        aiHoldHighGround = false;

        PigFighter t = currentAiTarget;
        if (aiProfile.skill < PigBotSkill.HighGroundMinSkill || selfBuilding == null || island == null) return;
        if (t == null || t.isEliminated || t.isSkydiving || t.isBattleBusPassenger || !CanAiSee(t)) return;
        Vector3 pos = transform.position;
        Vector3 tp = t.transform.position;
        float dist = new Vector2(tp.x - pos.x, tp.z - pos.z).magnitude;
        if (dist < 6f || dist > 35f) return;
        if (pos.y - island.GetWorldHeight(pos.x, pos.z) < 2.5f) return;           // not upstairs
        if (!PigBotSkill.IsRangedPig(abilityType) && AiSelfHealthRatio() > 0.6f) return;
        if (island.FindBuildingAt(tp) == selfBuilding) return;                   // same building: chase as usual
        aiHoldHighGround = AiHasClearShotTo(t);
    }

    // ---------- Projectile dodging ----------

    /// <summary>
    /// After the bot decides its inputs: a throttled scan for enemy projectiles about to hit it; if it notices one
    /// (dodge chance from skill) it sidesteps off the flight path, jumping lobs and sometimes sliding.
    /// </summary>
    private void ApplyAiDodge(ref float move, ref float strafe, ref bool jump)
    {
        if (isSkydiving || isSwimming || isDowned) return;
        float dt = Time.deltaTime;
        aiDodgeScanTimer -= dt;
        if (aiDodgeTimer <= 0f && aiDodgeScanTimer <= 0f)
        {
            aiDodgeScanTimer = PigBotSkill.DodgeScanInterval * Random.Range(0.8f, 1.2f);
            AiScanProjectiles();
        }
        if (aiDodgeTimer <= 0f) return;

        aiDodgeTimer -= dt;
        float m = Vector3.Dot(aiDodgeDir, transform.forward);
        float st = Vector3.Dot(aiDodgeDir, transform.right);
        float scale = 1f / Mathf.Max(0.01f, Mathf.Max(Mathf.Abs(m), Mathf.Abs(st)));
        move = m * scale;
        strafe = st * scale;
        doubleTapSprintActive = true;
        if (aiDodgeJump) { jump = true; aiDodgeJump = false; }
        if (aiDodgeSlide) { aiWantsSlide = true; aiDodgeSlide = false; }
    }

    private void AiScanProjectiles()
    {
        var live = PigProjectileRegistry.Live;
        Vector3 me = transform.position + Vector3.up * 0.9f;
        float lookahead = PigBotSkill.DodgeLookahead;
        float radiusSq = PigBotSkill.DodgeRadius * PigBotSkill.DodgeRadius;
        for (int i = 0; i < live.Count; i++)
        {
            PigProjectileRegistry.Entry e = live[i];
            if (e.projectile == null || e.body == null || e.owner == this || (e.owner != null && IsAlly(e.owner))) continue;
            if (e.projectile == aiLastJudgedProjectile) continue;
            Vector3 v = e.body.linearVelocity;
            float v2 = v.sqrMagnitude;
            if (v2 < 4f) continue;
            Vector3 rel = me - e.body.position;
            if (rel.sqrMagnitude > 2025f) continue;   // > 45 m away
            float tHit = Vector3.Dot(rel, v) / v2;
            if (tHit <= 0f || tHit > lookahead) continue;
            Vector3 miss = rel - v * tHit;
            if (miss.sqrMagnitude > radiusSq) continue;

            aiLastJudgedProjectile = e.projectile;   // one roll per projectile
            if (Random.value >= aiProfile.dodgeChance) { AiConsiderBlockingProjectile(tHit); continue; }   // can't dodge: block / parry

            Vector3 vFlat = v;
            vFlat.y = 0f;
            Vector3 side = miss;
            side.y = 0f;
            if (vFlat.sqrMagnitude > 0.01f) side -= vFlat.normalized * Vector3.Dot(side, vFlat.normalized);
            if (side.sqrMagnitude < 0.04f)
            {
                side = Vector3.Cross(Vector3.up, vFlat.sqrMagnitude > 0.01f ? vFlat : transform.forward);
                if (Random.value < 0.5f) side = -side;
            }
            aiDodgeDir = side.normalized;
            aiDodgeTimer = PigBotSkill.DodgeDuration;
            aiDodgeJump = e.body.useGravity || Random.value < 0.15f + 0.25f * aiProfile.skill;
            aiDodgeSlide = !aiDodgeJump && Random.value < aiProfile.slideChance;
            return;
        }
    }

    // ---------- Third-partying ----------

    /// <summary>While roaming: skilled bots head for a visible fight further out (spotted during target picking).</summary>
    private void AiConsiderThirdParty()
    {
        aiThirdPartyCooldown -= Time.deltaTime;
        if (aiThirdPartyCooldown > 0f || aiThirdPartyTarget == null || aiThirdPartyTarget.isEliminated) return;
        aiThirdPartyCooldown = 3f;
        PigFighter t = aiThirdPartyTarget;
        aiThirdPartyTarget = null;
        if (Random.value >= aiProfile.skill) return;
        Vector3 tp = t.transform.position;
        BlitzIslandGenerator island = BlitzIslandGenerator.Instance;
        if (island != null && island.IsOverOpenOcean(tp)) return;
        aiRoamTarget = tp;
        hasAiRoamTarget = true;
        aiRoamTimer = 8f;
        aiNavPendingBuilding = null;
        aiBridgeStep = -1;
        aiHideBush = null;
    }
}
