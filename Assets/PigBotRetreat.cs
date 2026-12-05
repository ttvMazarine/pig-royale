using UnityEngine;

// Smart-bot retreat, healing and looting (Stage 4). Host-side only; tunables in PigBotSkill.
public partial class PigFighter
{
    private bool aiRetreating;
    private float aiRetreatTimer;
    private float aiRetreatCooldownUntil;
    private float aiLootScanTimer;
    private bool aiHasLootTarget;
    private Vector3 aiLootPoint;
    private float aiLootStopDistance;
    private float aiLootTimer;

    /// <summary>
    /// Below the retreat threshold (HP + shield) with something to heal with: use an escape [E], break line of sight
    /// (cover, else run away, leaning toward the safe zone) and heal there. Cornered or chased by a faster pig: fight.
    /// True = movement was set.
    /// </summary>
    private bool AiRetreatMovement(float dist, ref float move, ref float strafe, ref float turn)
    {
        PigFighter t = currentAiTarget;
        float ratio = AiSelfHealthRatio();
        bool hasHeals = goldenApples > 0 || shieldItems > 0 || IsUsingItem;
        if (!aiRetreating)
        {
            if (ratio >= aiProfile.retreatThreshold || !hasHeals || Time.time < aiRetreatCooldownUntil) return false;
            aiRetreating = true;
            aiRetreatTimer = PigBotSkill.RetreatMaxTime;
            aiCoverTimer = 0f;
            aiCoverSearchCooldown = 0f;   // look for cover right away
        }

        aiRetreatTimer -= Time.deltaTime;
        if (ratio >= Mathf.Min(0.95f, aiProfile.retreatThreshold + PigBotSkill.RetreatRecoverMargin) || !hasHeals || aiRetreatTimer <= 0f)
        {
            aiRetreating = false;
            aiCoverTimer = 0f;
            aiRetreatCooldownUntil = Time.time + PigBotSkill.RetreatCooldown;
            return false;
        }

        // Cornered, or it can't outrun this pig: turn and fight
        bool enemyFaster = t.moveSpeed > moveSpeed * 1.05f || t.isNitroRamming;
        if (dist < 3.5f && (enemyFaster || aiBackUnsafe)) return false;

        aiState = PigBotState.Retreating;
        if (secondaryAbilityCooldown <= 0f && dist < 12f && AiHasEscapeSecondary()) ActivateSecondaryAbility();

        // Cover: keep it until healed, find a new spot if the target can see it again
        if (aiCoverTimer > 0f && aiHasClearShot && (aiCoverPoint - transform.position).sqrMagnitude < 2f) aiCoverTimer = 0f;
        if (aiCoverTimer <= 0f) AiTryStartCover(t, PigBotSkill.CoverMaxTime);
        if (aiCoverTimer > 0f)
        {
            AiMoveToCover(ref move, ref strafe, ref turn);
            return true;
        }

        // No cover: run away from the target, leaning toward the storm's center when far out
        Vector3 away = transform.position - t.transform.position;
        away.y = 0f;
        away = away.sqrMagnitude > 0.01f ? away.normalized : -transform.forward;
        PigGame game = PigGame.Instance;
        if (game != null)
        {
            Vector3 toCenter = new Vector3(game.currentStormCenter.x - transform.position.x, 0f, game.currentStormCenter.y - transform.position.z);
            if (toCenter.magnitude > game.currentStormRadius * 0.6f) away += toCenter.normalized * 0.7f;
        }
        turn = Mathf.Clamp(Vector3.SignedAngle(transform.forward, away.normalized, Vector3.up) * 0.07f, -1f, 1f);
        move = 1f;
        strafe = aiZigSign * aiProfile.strafeStrength * 0.5f;   // still weave while running
        doubleTapSprintActive = true;
        return true;
    }

    /// <summary>[E]s that help a getaway (Ice Wall is left out: raised in front, it would block the bot's own path).</summary>
    private bool AiHasEscapeSecondary()
    {
        switch (abilityType)
        {
            case PigAbilityType.PumpkinBomb:     // Phantom Phase
            case PigAbilityType.WildWestLasso:   // Dodge Roll
            case PigAbilityType.TidalBubble:     // Riptide Dash (the bot faces away while fleeing)
            case PigAbilityType.NitroRam:        // Oil Slick behind it
            case PigAbilityType.HostileTakeover: // Hired Goons as a distraction
                return true;
            // War Pig: no escape [E]; it retreats on foot to cover (or Siege Mode when cornered, AiWantsSiegeMode)
            case PigAbilityType.DivineAscent:    // Holy Shield
                return !isHolyShieldActive;
        }
        return false;
    }

    /// <summary>
    /// Channel apples/shields only when nobody is shooting: not hit for a while (longer for skilled bots), and the
    /// target is far away or has no line on the bot.
    /// </summary>
    private bool AiSafeToHeal()
    {
        float s = aiProfile.skill;
        if (Time.time - aiLastHurtTime < Mathf.Lerp(PigBotSkill.HealSafeTime.x, PigBotSkill.HealSafeTime.y, s)) return false;
        PigFighter t = currentAiTarget;
        if (t == null || t.isEliminated || t.isDowned) return true;
        float d = Vector3.Distance(transform.position, t.transform.position);
        if (d > Mathf.Lerp(PigBotSkill.HealSafeDistance.x, PigBotSkill.HealSafeDistance.y, s)) return true;
        return aiTrackedTarget == t && !aiHasClearShot && d > 6f;
    }

    /// <summary>
    /// Calm and short on apples/shields: walk to the nearest ground item, else an unopened chest in sight, in the same
    /// building (or both outdoors). Scans every LootScanInterval; opening/pickup is the existing pickup scan.
    /// </summary>
    private bool AiLootMovement(BlitzIslandGenerator island, PigBuildingNav selfBuilding, out float move, out float turn)
    {
        move = 0f;
        turn = 0f;
        if (goldenApples >= PigInventorySettings.AppleStack && shieldItems >= PigInventorySettings.ShieldStack)
        {
            aiHasLootTarget = false;
            return false;
        }

        aiLootScanTimer -= Time.deltaTime;
        if (aiLootScanTimer <= 0f)
        {
            aiLootScanTimer = PigBotSkill.LootScanInterval * Random.Range(0.8f, 1.2f);
            aiHasLootTarget = false;
            if (island != null && Time.time - aiLastHurtTime > 3f)
            {
                float range = goldenApples == 0 && shieldItems == 0 ? PigBotSkill.LootRangeWhenEmpty : PigBotSkill.LootRange;
                if (PigInventoryWorld.Ensure().TryFindNearestDrop(this, range, out Vector3 dropPos) && island.FindBuildingAt(dropPos) == selfBuilding)
                {
                    aiLootPoint = dropPos;
                    aiLootStopDistance = 0.8f;
                    aiHasLootTarget = true;
                }
                else
                {
                    PigLootChest chest = island.FindNearestUnopenedChest(transform.position, range, true);
                    if (chest != null && island.FindBuildingAt(chest.transform.position) == selfBuilding)
                    {
                        aiLootPoint = chest.transform.position;
                        aiLootStopDistance = PigLootChest.INTERACT_RANGE * 0.6f;
                        aiHasLootTarget = true;
                    }
                }
                aiLootTimer = 12f;
            }
        }
        if (!aiHasLootTarget) return false;

        aiLootTimer -= Time.deltaTime;
        Vector3 to = aiLootPoint - transform.position;
        to.y = 0f;
        if (to.magnitude <= aiLootStopDistance || aiLootTimer <= 0f)
        {
            aiHasLootTarget = false;
            return false;
        }
        aiState = PigBotState.Looting;
        turn = Mathf.Clamp(Vector3.SignedAngle(transform.forward, to.normalized, Vector3.up) * 0.07f, -1f, 1f);
        move = to.magnitude > 3f ? 0.95f : 0.5f;
        return true;
    }
}
