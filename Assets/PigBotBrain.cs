using UnityEngine;

// Smart-bot combat brain (aim, shot timing, combos, ultimate timing). Host-side only; all numbers come from the
// bot's PigBotProfile (PigBotSkill.cs). Bots only use what a player could see: the target's observed movement.
public partial class PigFighter
{
    // Target tracking: velocity is measured from the target's observed positions, and the bot's belief of it lags
    // behind by its reaction time (so sharp direction changes fool slower bots for a moment)
    private PigFighter aiTrackedTarget;
    private Vector3 aiTrackedLastPos;
    private Vector3 aiTargetVelocity;
    private Vector3 aiPerceivedVelocity;
    private float aiAimSettleTimer;          // direct shots wait this long after the target cut sharply
    private bool aiHasClearShot;
    private float aiClearShotTimer;
    private float aiComboChaseTimer;         // after a Lasso: sprint in and swing
    private float aiUltCheckTimer;
    private bool aiUltMomentGood;
    private float aiUltReadyTime = -1f;
    private static readonly RaycastHit[] aiLosHits = new RaycastHit[8];

    private const float AI_CLEAR_SHOT_INTERVAL = 0.25f;   // line-of-sight raycast per bot at most 4x a second
    private const float AI_ULT_CHECK_INTERVAL = 0.4f;

    /// <summary>Every frame while fighting: track the target's movement and refresh the (throttled) clear-shot check.</summary>
    private void UpdateAiCombatAim()
    {
        float dt = Time.deltaTime;
        PigFighter t = currentAiTarget;
        if (aiAimSettleTimer > 0f) aiAimSettleTimer -= dt;
        if (aiComboChaseTimer > 0f) aiComboChaseTimer -= dt;
        if (t == null) return;

        Vector3 pos = t.transform.position;
        if (t != aiTrackedTarget)
        {
            aiTrackedTarget = t;
            aiTrackedLastPos = pos;
            aiTargetVelocity = aiPerceivedVelocity = Vector3.zero;
            aiClearShotTimer = 0f;
            aiCoverTimer = aiDisengageTimer = 0f;   // new fight: re-decide cover / disengage
        }
        else if (dt > 0f)
        {
            Vector3 v = (pos - aiTrackedLastPos) / dt;
            v.y = 0f;
            if (v.sqrMagnitude > 900f) v = v.normalized * 30f;   // knockback spikes / network snaps
            aiTrackedLastPos = pos;
            aiTargetVelocity = Vector3.Lerp(aiTargetVelocity, v, 1f - Mathf.Exp(-dt * 7f));
            aiPerceivedVelocity = Vector3.Lerp(aiPerceivedVelocity, aiTargetVelocity,
                1f - Mathf.Exp(-dt / Mathf.Max(0.05f, aiProfile.reactionTime * 0.5f)));

            // A sharp cut the bot hasn't caught up with yet: hold direct shots for a moment
            if (aiAimSettleTimer <= 0f && aiTargetVelocity.sqrMagnitude > 9f && aiPerceivedVelocity.sqrMagnitude > 4f &&
                Vector3.Dot(aiTargetVelocity.normalized, aiPerceivedVelocity.normalized) < 0.3f)
                aiAimSettleTimer = aiProfile.reactionTime * 0.6f;
        }

        aiClearShotTimer -= dt;
        if (aiClearShotTimer <= 0f)
        {
            aiClearShotTimer = AI_CLEAR_SHOT_INTERVAL * Random.Range(0.8f, 1.2f);   // jitter keeps 49 bots staggered
            aiHasClearShot = AiHasClearShotTo(t);
        }
    }

    /// <summary>One ray from the bot's eyes to the target's chest; other pigs don't block it, walls and terrain do.</summary>
    private bool AiHasClearShotTo(PigFighter t)
    {
        return !AiRayBlocked(transform.position + Vector3.up * 1.2f, t.transform.position + Vector3.up * 0.9f);
    }

    /// <summary>Is anything but a pig between a and b? (non-alloc; triggers and the Ignore Raycast layer don't count)</summary>
    private static bool AiRayBlocked(Vector3 a, Vector3 b)
    {
        Vector3 delta = b - a;
        float full = delta.magnitude;
        float len = full - 0.4f;
        if (len <= 0.05f) return false;
        int n = Physics.RaycastNonAlloc(a, delta / full, aiLosHits, len, ~(1 << 2), QueryTriggerInteraction.Ignore);
        for (int i = 0; i < n; i++)
        {
            Collider c = aiLosHits[i].collider;
            if (c == null || c.GetComponentInParent<PigFighter>() != null) continue;
            return true;
        }
        return false;
    }

    private static bool AiIsDirectShot(PigAbilityType type)
    {
        switch (type)
        {
            case PigAbilityType.PumpkinBomb:
            case PigAbilityType.AppleRocket:
            case PigAbilityType.WildWestLasso:
            case PigAbilityType.BlizzardSlam:    // the Present flies straight
            case PigAbilityType.TidalBubble:
            case PigAbilityType.MinigunSuppression:
                return true;
        }
        return false;
    }

    /// <summary>Projectile speed of this pig's [Q] (0 = not a projectile) and whether it arcs.</summary>
    private float AiPrimaryProjectileSpeed(out bool arc)
    {
        arc = false;
        switch (abilityType)
        {
            case PigAbilityType.PumpkinBomb:     return 30f;
            case PigAbilityType.AppleRocket:     return 38f;
            case PigAbilityType.WildWestLasso:   return 30f;
            case PigAbilityType.BlizzardSlam:    return 28f;
            case PigAbilityType.TidalBubble:     return 24f;
            case PigAbilityType.HostileTakeover: arc = true; return 22f;
            case PigAbilityType.MinigunSuppression: return 400f;   // hitscan: almost no lead
        }
        return 30f;
    }

    /// <summary>Stunned, spinning, rooted, slowed or channeling: an easy shot, and a combo opener.</summary>
    private static bool AiTargetIsDisabled(PigFighter t)
    {
        return t != null && (t.stunTimer > 0f || t.slipTimer > 0f || t.ultRootTimer > 0f || t.slowTimer > 0f || t.channelSlot != 0);
    }

    private float AiTargetLateralSpeed()
    {
        if (currentAiTarget == null) return 0f;
        Vector3 los = currentAiTarget.transform.position - transform.position;
        los.y = 0f;
        if (los.sqrMagnitude < 0.01f) return aiTargetVelocity.magnitude;
        return Vector3.Cross(los.normalized, aiTargetVelocity).magnitude;
    }

    /// <summary>
    /// Where the bot aims: the target's chest plus a lead (projectile flight time x the movement it believes it saw,
    /// scaled by skill), then rotated by an aim error that grows with distance and against strafing/jumping targets.
    /// fixedDelay >= 0 leads by that many seconds instead (zone ultimates).
    /// </summary>
    private Vector3 AiPredictedAimPoint(float projectileSpeed, bool arc, float fixedDelay = -1f)
    {
        PigFighter t = currentAiTarget;
        Vector3 origin = transform.position + Vector3.up * 1.2f;
        Vector3 chest = t.transform.position + Vector3.up * 0.75f;
        Vector3 vel = aiTrackedTarget == t ? aiPerceivedVelocity : Vector3.zero;
        Vector3 flat = chest - origin;
        flat.y = 0f;
        float dist = flat.magnitude;

        float skill = aiProfile.skill;
        float lead = aiProfile.leadAccuracy * (1f + Random.Range(-0.3f, 0.3f) * (1f - skill));
        float time;
        if (fixedDelay >= 0f) time = fixedDelay;
        else if (arc) time = Mathf.Clamp(Mathf.Clamp(dist, 2.5f, 36f) / Mathf.Max(8f, projectileSpeed), 0.18f, 1.85f);
        else
        {
            time = dist / Mathf.Max(1f, projectileSpeed);
            time = Vector3.Distance(origin, chest + vel * time * lead) / Mathf.Max(1f, projectileSpeed);   // one refinement
        }
        Vector3 point = chest + vel * (time * lead);

        // Aim error (degrees): worse with distance, against strafing targets and against targets in the air
        float lateral = Mathf.Clamp01(AiTargetLateralSpeed() / 6f);
        float err = aiProfile.aimErrorDeg * (1f + dist / 30f) * (1f + 0.6f * lateral + (t.isGrounded ? 0f : 0.5f));
        float yaw = AiGaussian() * err;
        float pitch = AiGaussian() * err * 0.4f;
        Vector3 offset = point - origin;
        offset = Quaternion.AngleAxis(yaw, Vector3.up) * offset;
        Vector3 right = Vector3.Cross(Vector3.up, offset);
        if (right.sqrMagnitude > 0.0001f) offset = Quaternion.AngleAxis(pitch, right.normalized) * offset;
        if (arc) offset *= 1f + AiGaussian() * err / 60f;   // lobs also miss long or short
        return origin + offset;
    }

    private static float AiGaussian() => (Random.value + Random.value + Random.value - 1.5f) * 2f;   // ~N(0,1), clipped at 3

    /// <summary>GetAimTargetPoint for bots: their [Q]'s lead and aim error.</summary>
    private Vector3 AiAimTargetPoint()
    {
        float speed = AiPrimaryProjectileSpeed(out bool arc);
        return AiPredictedAimPoint(speed, arc);
    }

    /// <summary>
    /// Should the bot fire its [Q] now? Direct shots need a clear line and a settled read on the target. Skilled bots
    /// also hold shots that are likely to miss (far + strafing / airborne) unless the target is disabled.
    /// </summary>
    private bool AiPrimaryShotAllowed(float dist)
    {
        PigFighter t = currentAiTarget;
        if (t == null) return false;
        if (AiIsDirectShot(abilityType))
        {
            if (!aiHasClearShot) return false;
            if (aiAimSettleTimer > 0f) return false;
        }
        if (AiTargetIsDisabled(t)) return true;
        float difficulty = Mathf.Clamp01(dist / 22f) * Mathf.Clamp01(AiTargetLateralSpeed() / 5f) + (t.isGrounded ? 0f : 0.25f);
        return Random.value >= Mathf.Min(0.85f, aiProfile.abilityTiming * difficulty);
    }

    /// <summary>A disabled target is a combo window: skilled bots act on it right away instead of waiting for the next think.</summary>
    private void AiCheckComboWindow()
    {
        if (AiTargetIsDisabled(currentAiTarget) && Random.value < aiProfile.abilityTiming * Time.deltaTime * 6f)
            aiAbilityDecisionTimer = Mathf.Min(aiAbilityDecisionTimer, 0.02f);
    }

    /// <summary>Follow-ups after the bot fires its [Q] (Lasso pull -> sprint in and swing).</summary>
    private void OnAiPrimaryFired()
    {
        if (abilityType == PigAbilityType.WildWestLasso && Random.value < aiProfile.abilityTiming)
            aiComboChaseTimer = 1.3f;
    }

    /// <summary>
    /// Ultimate timing (throttled): low-skill bots fire as soon as the old rules allow; skilled bots save it for a group,
    /// a finish, or to save themselves, and use it anyway once they've held it a while.
    /// </summary>
    private bool AiUltimateMomentIsGood()
    {
        if (aiUltReadyTime < 0f) aiUltReadyTime = Time.time;
        aiUltCheckTimer -= Time.deltaTime;
        if (aiUltCheckTimer > 0f) return aiUltMomentGood;
        aiUltCheckTimer = AI_ULT_CHECK_INTERVAL * Random.Range(0.8f, 1.2f);

        PigFighter t = currentAiTarget;
        float targetDist = t != null && !t.isEliminated ? Vector3.Distance(transform.position, t.transform.position) : float.MaxValue;
        bool teamSupport = AiUltSupportsTeam();   // Halo for hurt/downed teammates, Untouchable aura, Whiteout over a revive
        if (targetDist > 20f && !teamSupport) { aiUltMomentGood = false; return false; }

        float selfRatio = (currentHP + shieldPoints) / Mathf.Max(1f, maxHP);
        bool group = CountEnemiesNearPoint(transform.position, 12f) >= 2 || (t != null && CountEnemiesNearPoint(t.transform.position, 8f) >= 2);
        bool finish = t != null && t.currentHP / Mathf.Max(1f, t.maxHP) < 0.45f && targetDist < 15f;
        bool saveSelf = selfRatio < 0.4f && targetDist < 10f;
        float patience = aiProfile.abilityTiming * 20f;
        aiUltMomentGood = teamSupport || group || finish || saveSelf || Time.time - aiUltReadyTime > patience;
        return aiUltMomentGood;
    }

    private void OnAiUltimateUsed()
    {
        aiUltReadyTime = -1f;
        aiUltMomentGood = false;
    }
}
