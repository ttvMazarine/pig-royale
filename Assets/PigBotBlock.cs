using UnityEngine;

// Bots and block / parry (host only, like all bot logic). Tunables live in PigBotSkill ("Block / parry").
//   Defense: block shots they couldn't dodge and telegraphed dashes, time parries with a reaction-time-based chance,
//            let go before the guard breaks, and punish a stunned attacker.
//   Offense: don't feed a fresh block (likely parry window), step out to bait the parry, circle a blocking target
//            and wait out the guard (skilled bots keep pressuring it after the window).
public partial class PigFighter
{
    private float aiBlockUntil;              // hold block until this time
    private float aiParryPressAt = -1f;      // a fresh block press scheduled so the parry window covers the hit
    private float aiBlockScanTimer;
    private PigFighter aiJudgedAttacker;     // one roll per incoming melee attack
    private float aiJudgedAttackerTime;
    private PigFighter aiBlockWatchTarget;   // my target, and when it started blocking
    private bool aiTargetWasBlocking;
    private float aiTargetBlockStart;
    private float aiFlankSign = 1f;

    /// <summary>Called from Update right after the bot's movement / attack decisions; sets aiWantsBlock.</summary>
    private void AiUpdateBlock(ref float move, ref float strafe, ref bool attackTackle, ref bool useAbility)
    {
        aiWantsBlock = false;
        if (isSkydiving || isDowned || isBattleBusPassenger || PigGame.Instance == null)
        {
            aiBlockUntil = 0f; aiParryPressAt = -1f;
            return;
        }
        float now = Time.time;
        float s = aiProfile.skill;

        // Punish: a stunned enemy close by (my parry, their guard break) -> drop the block and hit it
        if (AiPunishStunned(s, ref attackTackle)) return;

        aiBlockScanTimer -= Time.deltaTime;
        if (aiBlockScanTimer <= 0f)
        {
            aiBlockScanTimer = PigBotSkill.BlockScanInterval * Random.Range(0.8f, 1.2f);
            AiScanMeleeThreats(now, s);
        }

        bool want = now < aiBlockUntil;
        if (aiParryPressAt > 0f)
        {
            if (now >= aiParryPressAt)
            {
                aiParryPressAt = -1f;
                aiBlockUntil = Mathf.Max(aiBlockUntil, now + PigBlockSettings.ParryWindow + 0.2f);
                want = true;
            }
            else if (isBlocking && aiParryPressAt - now < 0.35f)
            {
                want = false;   // let go so the scheduled press opens a new window
            }
        }

        // Guard management: skilled bots let go before it breaks
        if (want && isBlocking && aiParryPressAt < 0f && GuardRatio < Mathf.Lerp(PigBotSkill.GuardReleaseRatio.x, PigBotSkill.GuardReleaseRatio.y, s))
        {
            want = false;
            aiBlockUntil = 0f;
        }
        if (guardBroken) want = false;
        aiWantsBlock = want;

        AiRespectBlockingTarget(now, s, ref move, ref strafe, ref attackTackle, ref useAbility);
    }

    /// <summary>Something will hit me in tHit seconds: maybe time a parry (fresh press), else maybe hold block.</summary>
    private void AiReactToIncoming(float tHit, float parryChanceScale)
    {
        float now = Time.time;
        float s = aiProfile.skill;
        float parryChance = Mathf.Lerp(PigBotSkill.ParryChance.x, PigBotSkill.ParryChance.y, s) * parryChanceScale;
        if (parryCooldownTimer <= 0f && tHit >= aiProfile.reactionTime * 0.5f && Random.value < parryChance)
        {
            aiParryPressAt = now + Mathf.Max(0.02f, tHit - PigBlockSettings.ParryWindow * 0.5f);
            return;
        }
        if (Random.value < Mathf.Lerp(PigBotSkill.BlockChance.x, PigBotSkill.BlockChance.y, s))
            aiBlockUntil = Mathf.Max(aiBlockUntil, now + tHit + Mathf.Lerp(0.6f, 0.35f, s));
    }

    /// <summary>From the projectile scan: this one will hit and the dodge roll failed.</summary>
    private void AiConsiderBlockingProjectile(float tHit)
    {
        if (!guardBroken) AiReactToIncoming(tHit, 1f);
    }

    private void AiScanMeleeThreats(float now, float s)
    {
        if (guardBroken) return;
        var all = PigGame.Instance.allFighters;
        Vector3 me = transform.position;
        for (int i = 0; i < all.Count; i++)
        {
            PigFighter e = all[i];
            if (e == null || e == this || e.isEliminated || e.isDowned || e.isSkydiving || e.isBattleBusPassenger || IsAlly(e)) continue;
            Vector3 to = me - e.transform.position;
            to.y = 0f;
            float d = to.magnitude;
            if (d > 14f || d < 0.01f) continue;

            bool dashing = e.isNitroRamming || e.riptideTimer > 0f || e.isDivingSmite;   // swarm rockets come through the projectile scan
            Vector3 dashDir = e.riptideTimer > 0f ? e.riptideDirection : e.transform.forward;
            if (dashing && !e.isDivingSmite && Vector3.Angle(dashDir, to) > 40f) dashing = false;
            bool swinging = e.isTackling && d < 3.2f;
            bool closeAndFacing = d < 3f && Vector3.Angle(e.transform.forward, to) < 45f;
            if (!dashing && !swinging && !closeAndFacing) continue;
            if (e == aiJudgedAttacker && now - aiJudgedAttackerTime < 0.8f) continue;
            aiJudgedAttacker = e;
            aiJudgedAttackerTime = now;

            if (dashing)
            {
                float speed = e.isNitroRamming ? 26f : e.riptideTimer > 0f ? 21f : 28f;
                AiReactToIncoming(d / speed, 1f);
            }
            else if (swinging) AiReactToIncoming(0.15f, 0.6f);      // combo follow-up
            else AiReactToIncoming(0.2f, 0.35f);                     // brawl: a parry is a guess
            return;
        }
    }

    private bool AiPunishStunned(float s, ref bool attackTackle)
    {
        if (s < PigBotSkill.PunishMinSkill) return false;
        PigFighter t = currentAiTarget;
        if (t == null || t.isEliminated || t.isDowned || t.stunTimer <= 0f || IsAlly(t))
        {
            t = lastAttacker;
            if (t == null || t.isEliminated || t.isDowned || t.stunTimer <= 0f || IsAlly(t)) return false;
        }
        Vector3 to = t.transform.position - transform.position;
        to.y = 0f;
        float d = to.magnitude;
        if (d > 7f) return false;
        currentAiTarget = t;
        aiBlockUntil = 0f;
        aiParryPressAt = -1f;
        if (d <= MELEE_RANGE + 0.6f && tackleCooldown <= 0f) attackTackle = true;
        return true;
    }

    private void AiRespectBlockingTarget(float now, float s, ref float move, ref float strafe, ref bool attackTackle, ref bool useAbility)
    {
        PigFighter t = currentAiTarget;
        if (t == null || t.isEliminated || IsAlly(t)) { aiBlockWatchTarget = null; return; }
        if (t != aiBlockWatchTarget)
        {
            aiBlockWatchTarget = t;
            aiTargetWasBlocking = false;
            aiFlankSign = Random.value < 0.5f ? -1f : 1f;
        }
        if (t.isBlocking && !aiTargetWasBlocking) aiTargetBlockStart = now;
        aiTargetWasBlocking = t.isBlocking;
        if (!t.isBlocking || s < PigBotSkill.RespectBlockMinSkill) return;

        float age = now - aiTargetBlockStart;
        Vector3 to = t.transform.position - transform.position;
        to.y = 0f;
        float d = to.magnitude;

        if (age < PigBlockSettings.ParryWindow + 0.1f)
        {
            // Fresh block = parry window: don't feed it. Skilled melee bots step out to make it whiff.
            attackTackle = false;
            useAbility = false;
            if (s >= PigBotSkill.BaitMinSkill && d < 4f) move = -0.8f;
            return;
        }
        if (age < PigBotSkill.WaitOutGuardTime)
        {
            // Circle to a new angle; mid-skill bots wait out the guard, skilled ones keep pressuring it
            if (d < 6f) { strafe = aiFlankSign; move = Mathf.Min(move, 0.3f); }
            if (s < PigBotSkill.BaitMinSkill) attackTackle = false;
        }
    }
}
