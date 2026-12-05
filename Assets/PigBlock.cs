using UnityEngine;
using System.Collections.Generic;

// All block / parry / guard tunables. Same for every pig.
public static class PigBlockSettings
{
    // ---- Block ----
    public const float BlockDamageMultiplier = 0.5f;     // damage taken while blocking (all directions)
    public const float BlockKnockbackMultiplier = 0.5f;  // knockback taken while blocking
    public const float BlockMoveSpeedMultiplier = 0.5f;  // walk speed while blocking (no sprint / slide / jump)

    // ---- Guard meter ----
    public const float GuardMax = 100f;
    public const float GuardDrainPerDamage = 1f;         // guard lost per point of damage the hit would have done unblocked
    public const float GuardRegenPerSecond = 25f;
    public const float GuardRegenDelay = 1f;             // seconds of not blocking before guard refills
    public const float GuardBreakStun = 1f;              // stun (not frozen) when guard hits 0
    public const float GuardBreakRecoverFraction = 0.3f; // after a break, blocking unlocks again at this guard fraction

    // ---- Parry (stage 2+) ----
    public const float ParryWindow = 0.45f;              // first seconds of a block that count as a parry (was 0.25)
    public const float ParryMissCooldown = 2.5f;         // whiffed parry: no new parry window for this long (was 1)
    public const float MeleeParryStun = 0.8f;            // attacker stun after a parried tackle / dash
    public const float ReflectSpeedMultiplier = 1.15f;   // reflected projectiles fly this much faster
    public const float ReflectMaxSpeed = 80f;            // ping-pong speed cap
    public const float ReflectMinLife = 3f;              // a reflected projectile lives at least this long
    public const float TsunamiReflectExtraDistance = 8f; // flipped wave runs back to its start point plus this

    // ---- Multiplayer (stage 4) ----
    public const float NetParryGrace = 0.08f;            // network hits: a parry window that closed this recently still counts
    public const float NetVerdictTimeout = 0.35f;        // a projectile touching someone else's pig waits this long for their verdict

    // ---- HUD ----
    public const int HintShowCount = 3;                  // "HOLD [Block key] TO BLOCK" hint shows for the first few matches
    public const float GuardMeterLinger = 0.6f;          // meter stays visible this long after guard is full again
}

/// <summary>What a hit can be answered with. Normal = block only (AOE, explosions, ults, fire...).</summary>
public enum PigHitKind : byte { Normal = 0, Melee = 1, Projectile = 2, Rapid = 3 }   // Rapid: minigun rounds (block only, extra guard drain)

// Damage order in TakeDamage (each step multiplies the previous result):
//   attacker bonuses (Angry Pig, Sheriff, Recon mark, Barrage vulnerability)
//   -> Holy Shield (x0.4) -> item bubble (x0.2) -> ult damage-taken multipliers (Halo, Untouchable, frost armor)
//   -> BLOCK (x0.5; guard drains by the damage just before this step) -> shield points -> HP.
// Knockback: Holy Shield -> bubble -> Untouchable (0) -> block (x0.5) -> downed (x0.3) -> HP-based multiplier.
// Hits with no attacker (storm, fall) are never blocked.
public partial class PigFighter
{
    [System.NonSerialized] public bool isBlocking;
    [System.NonSerialized] public float guard = PigBlockSettings.GuardMax;
    [System.NonSerialized] public bool guardBroken;
    [System.NonSerialized] public float guardBreakFlashTimer;   // HUD "GUARD BROKEN"
    [System.NonSerialized] public float blockHitFlashTimer;     // HUD meter pulse on a blocked hit
    [System.NonSerialized] public float guardMeterVisibleTimer; // HUD meter fade-out after refilling
    [System.NonSerialized] public bool aiWantsBlock;            // bots set this (stage 5)
    private float blockHeldTime;                                // seconds since this block started
    private float guardRegenDelayTimer;
    private float animBlockW;
    // Parry: the first ParryWindow seconds of a block, if the parry isn't on cooldown from a whiff
    [System.NonSerialized] public float parryCooldownTimer;
    private bool parryWindowArmed;         // this block started with a parry window
    private bool parryLandedThisWindow;
    private int lastParriedFrame = -1;
    private float parryWindowClosedTime = -99f;
    [System.NonSerialized] public int netShotSeq;   // projectile / wave ids: synced in PR_Ability so every copy gets the same id

    /// <summary>Network id for the next projectile or wave this pig spawns (same on every machine).</summary>
    public int NextProjectileId() => (networkUserIndex << 16) | (++netShotSeq & 0xFFFF);
    private PigFighter lastParriedAttacker;
    private static Material s_ParryGoldMat, s_ParryWhiteMat;

    public bool IsParryWindowOpen => isBlocking && parryWindowArmed && blockHeldTime <= PigBlockSettings.ParryWindow;
    public bool WasParriedBy(PigFighter attacker) => lastParriedFrame == Time.frameCount && lastParriedAttacker == attacker;
    private GameObject blockArcVisual;
    private LineRenderer[] blockArcLines;
    private bool blockArcGold;
    private static Material s_BlockArcGoldMaterial;
    private static Material s_BlockArcMaterial;

    public float GuardRatio => guard / PigBlockSettings.GuardMax;
    public float LastHurtTime => aiLastHurtTime;               // HUD block hint

    private bool CanBlockNow =>
        !isEliminated && !isDowned && !isSkydiving && !isBattleBusPassenger && ridingVehicle == null &&
        !guardBroken && minigunState == 0 && !IsSwarmCommitted && siegeTimer <= 0f && stunTimer <= 0f && slipTimer <= 0f && ultRootTimer <= 0f && derbyTimer <= 0f &&
        !isNitroRamming && !isTackling && !isSlamming && !isDivineAscending && !isSatelliteTargeting &&
        dodgeTimer <= 0f && riptideTimer <= 0f &&
        !(PigGame.Instance != null && (PigGame.Instance.isPaused || PigGame.Instance.isSpectating));

    /// <summary>Local / host-owned pigs: start or stop blocking from the held input. Called once per frame from Update.</summary>
    private void UpdateBlockState(bool held)
    {
        bool want = held && CanBlockNow;
        if (want && !isBlocking)
        {
            isBlocking = true;
            blockHeldTime = 0f;
            parryWindowArmed = parryCooldownTimer <= 0f;   // re-pressing during the whiff cooldown gives no new window
            parryLandedThisWindow = false;
            if (!isAI && !isNetworkRemote) PigCombatFeedback.NoteBlockUsed();
            CancelItemChannel();
            CancelChestOpenHold();
            isSprinting = false; isSliding = false; doubleTapSprintActive = false;
            ClearSlideMomentum();
        }
        else if (!want && isBlocking)
        {
            StopBlocking();
        }
        if (isBlocking)
        {
            blockHeldTime += Time.deltaTime;
            if (parryWindowArmed && blockHeldTime > PigBlockSettings.ParryWindow) CloseParryWindow();
        }
    }

    public void StopBlocking()
    {
        if (isBlocking && parryWindowArmed) CloseParryWindow();   // released inside the window without a parry = whiff
        isBlocking = false;
        blockHeldTime = 0f;
    }

    private void CloseParryWindow()
    {
        parryWindowArmed = false;
        parryWindowClosedTime = Time.time;
        if (!parryLandedThisWindow) parryCooldownTimer = PigBlockSettings.ParryMissCooldown;
    }

    /// <summary>
    /// Called at the top of TakeDamage. True = the hit was parried (no damage at all). Melee: the attacker's dash ends and
    /// they're stunned. Projectile reflection is handled by the projectile (stage 3).
    /// </summary>
    private bool TryParryHit(PigFighter attacker, PigHitKind kind, Vector3 knockDir, bool allowGrace = false)
    {
        if ((kind != PigHitKind.Melee && kind != PigHitKind.Projectile) || attacker == null || attacker == this || IsAlly(attacker)) return false;
        bool open = IsParryWindowOpen ||
            (allowGrace && !parryLandedThisWindow && Time.time - parryWindowClosedTime <= PigBlockSettings.NetParryGrace);
        if (!open || isEliminated || isDowned) return false;
        parryLandedThisWindow = true;
        parryCooldownTimer = 0f;                    // a successful parry refreshes it immediately
        lastParriedFrame = Time.frameCount;
        lastParriedAttacker = attacker;

        Vector3 toAttacker = attacker.transform.position - transform.position;
        toAttacker.y = 0f;
        Vector3 dir = toAttacker.sqrMagnitude > 0.01f ? toAttacker.normalized : -new Vector3(knockDir.x, 0f, knockDir.z).normalized;
        if (dir.sqrMagnitude < 0.01f) dir = transform.forward;
        SpawnParryBurst(transform.position + dir * 0.85f + Vector3.up * 0.8f);
        if (PigGame.Instance != null && PigGame.Instance.playerFighter == this) PigCombatFeedback.ReportParry(false);
        if (PigTraining.Active != null) PigTraining.Active.NotifyParry(this, attacker);
        if (kind == PigHitKind.Melee) attacker.OnMeleeParried(this);
        return true;
    }

    /// <summary>A projectile / tsunami reached me: parry it if my window is open (feedback included). The projectile does the reflecting.</summary>
    public bool TryParryProjectileHit(PigFighter shooter, bool allowGrace = false) => TryParryHit(shooter, PigHitKind.Projectile, Vector3.zero, allowGrace);

    /// <summary>Remote pigs: block pose / guard-broken state from PosSync, PosBatch or the bot batch.</summary>
    public void ApplyBlockStateFromNetwork(bool blocking, bool broken)
    {
        if (!isNetworkRemote) return;
        isBlocking = blocking && !broken;
        if (broken && !guardBroken) PlayGuardBreakFx();
        guardBroken = broken;
    }

    /// <summary>My tackle / ram / dash / smite got parried: the dash ends, I bounce back and I'm stunned.</summary>
    public void OnMeleeParried(PigFighter parrier)
    {
        isTackling = false;
        tackleTimer = 0f;
        currentAttackHitTargets.Clear();
        if (isNitroRamming) EndNitroRam();
        riptideTimer = 0f;
        Vector3 away = transform.position - parrier.transform.position;
        away.y = 0f;
        externalVelocity = (away.sqrMagnitude > 0.01f ? away.normalized : -transform.forward) * 6f;
        ApplyStun(PigBlockSettings.MeleeParryStun, false);   // Untouchable Boss stays immune (ApplyStun handles it)
        if (PigGame.Instance != null && PigGame.Instance.playerFighter == this) PigCombatFeedback.ReportParry(true);
    }

    public static void SpawnParryBurst(Vector3 pos)
    {
        if (s_ParryGoldMat == null) s_ParryGoldMat = PigAbilityVisuals.MakeTranslucent(new Color(1f, 0.82f, 0.3f, 0.55f));
        if (s_ParryWhiteMat == null) s_ParryWhiteMat = PigGame.MakeMaterial(Color.white, null, 0.1f, 0f, new Color(1f, 1f, 0.9f, 1f));

        GameObject ring = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        ring.name = "ParryBurst";
        Object.Destroy(ring.GetComponent<Collider>());
        ring.transform.position = pos;
        ring.GetComponent<Renderer>().sharedMaterial = s_ParryGoldMat;
        ring.AddComponent<ExpandingBlastAnimation>().Init(2.2f, 0.2f);

        GameObject core = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        core.name = "ParryCore";
        Object.Destroy(core.GetComponent<Collider>());
        core.transform.position = pos;
        core.transform.localScale = Vector3.one * 0.7f;
        core.GetComponent<Renderer>().sharedMaterial = s_ParryWhiteMat;
        core.AddComponent<ShrinkingFlashAnimation>().Init(0.16f);

        for (int i = 0; i < 10; i++)
            PigDustFx.Spawn(pos + Random.insideUnitSphere * 0.3f, Random.Range(0.08f, 0.16f), 0.3f, 2f, true);
        SoundManager.PlayParry(pos, null);
        PigCombatFeedback.ReportParryAt(pos);   // gold PARRY! for attacker, victim and anyone watching
    }

    /// <summary>Guard refill and HUD timers. Runs every local frame (also while tackling / ramming).</summary>
    private void TickGuard(float dt)
    {
        if (guardBreakFlashTimer > 0f) guardBreakFlashTimer -= dt;
        if (parryCooldownTimer > 0f) parryCooldownTimer -= dt;
        if (blockHitFlashTimer > 0f) blockHitFlashTimer -= dt;

        if (isBlocking || guard < PigBlockSettings.GuardMax) guardMeterVisibleTimer = PigBlockSettings.GuardMeterLinger;
        else if (guardMeterVisibleTimer > 0f) guardMeterVisibleTimer -= dt;

        if (isBlocking) { guardRegenDelayTimer = PigBlockSettings.GuardRegenDelay; return; }
        if (guardRegenDelayTimer > 0f) { guardRegenDelayTimer -= dt; return; }
        if (guard < PigBlockSettings.GuardMax)
        {
            guard = Mathf.Min(PigBlockSettings.GuardMax, guard + PigBlockSettings.GuardRegenPerSecond * dt);
            if (guardBroken && guard >= PigBlockSettings.GuardMax * PigBlockSettings.GuardBreakRecoverFraction) guardBroken = false;
        }
    }

    private void ResetGuard()
    {
        StopBlocking();
        guard = PigBlockSettings.GuardMax;
        guardBroken = false;
        guardRegenDelayTimer = 0f;
        parryCooldownTimer = 0f;
        parryWindowArmed = false;
        guardBreakFlashTimer = 0f;
        blockHitFlashTimer = 0f;
    }

    /// <summary>A hit landed on a blocking pig: reduce damage and knockback, drain guard, maybe break it.</summary>
    private float ApplyBlockToHit(float amount, ref float force, PigFighter attacker, PigHitKind kind = PigHitKind.Normal)
    {
        float unblocked = amount;
        amount *= PigBlockSettings.BlockDamageMultiplier;
        force *= PigBlockSettings.BlockKnockbackMultiplier;
        bool owned = !isNetworkRemote;   // guard lives on the owner's machine only
        if (owned)
        {
            float drain = unblocked * PigBlockSettings.GuardDrainPerDamage;
            if (kind == PigHitKind.Rapid) drain += PigWarPigSettings.MinigunGuardDrainPerRound;   // suppression breaks guards
            guard = Mathf.Max(0f, guard - drain);
            guardRegenDelayTimer = PigBlockSettings.GuardRegenDelay;
            blockHitFlashTimer = 0.18f;
        }

        Vector3 fwd = transform.forward;
        if (attacker != null)
        {
            Vector3 toAttacker = attacker.transform.position - transform.position;
            toAttacker.y = 0f;
            if (toAttacker.sqrMagnitude > 0.01f) fwd = toAttacker.normalized;
        }
        Vector3 sparkPos = transform.position + fwd * 0.8f + Vector3.up * 0.75f;
        for (int i = 0; i < 4; i++)
            PigDustFx.Spawn(sparkPos + Random.insideUnitSphere * 0.2f, Random.Range(0.06f, 0.11f), 0.2f, 1.1f, true);
        SoundManager.PlayBlockHit(sparkPos, this);

        if (owned && guard <= 0f) GuardBreak();
        return amount;
    }

    private void GuardBreak()
    {
        guard = 0f;
        guardBroken = true;
        guardBreakFlashTimer = 1.4f;
        guardRegenDelayTimer = PigBlockSettings.GuardRegenDelay;
        StopBlocking();
        ApplyStun(PigBlockSettings.GuardBreakStun, false);
        PlayGuardBreakFx();
    }

    private void PlayGuardBreakFx()
    {
        Vector3 p = transform.position + Vector3.up * 0.9f;
        for (int i = 0; i < 8; i++)
            PigDustFx.Spawn(p + Random.insideUnitSphere * 0.45f, Random.Range(0.08f, 0.15f), 0.35f, 1.6f, true);
        SoundManager.PlayGuardBreak(p, this);
        PlayPopAnimation(0.8f, 1.15f);
    }

    // ---- Block pose + shield arc (shared by local and remote pigs; remote isBlocking comes from the network in stage 4) ----
    private const float BLOCK_POSE_RATE = 16f;       // 1/s, ease in / out of the brace
    private const float BLOCK_POSE_DROP = 0.08f;     // crouch
    private const float BLOCK_POSE_LEAN_BACK = 9f;   // degrees
    private const float BLOCK_POSE_SQUASH = 0.9f;
    private const float BLOCK_POSE_WIDEN = 1.05f;

    private float UpdateBlockPoseWeight(float dt)
    {
        animBlockW = AnimApproach(animBlockW, isBlocking ? 1f : 0f, BLOCK_POSE_RATE, dt);
        UpdateBlockArcVisual();
        return animBlockW;
    }

    private void UpdateBlockArcVisual()
    {
        bool show = animBlockW > 0.05f && !isEliminated && !isDowned;
        if (!show)
        {
            if (blockArcVisual != null && blockArcVisual.activeSelf) blockArcVisual.SetActive(false);
            return;
        }
        if (blockArcVisual == null)
        {
            blockArcVisual = CreateBlockArc(transform);
            blockArcLines = blockArcVisual.GetComponentsInChildren<LineRenderer>(true);
            blockArcGold = false;
        }
        if (!blockArcVisual.activeSelf) blockArcVisual.SetActive(true);

        // Gold + bigger while my parry window is live (owner only: remote pigs don't replicate the window)
        bool gold = !isNetworkRemote && IsParryWindowOpen;
        if (gold != blockArcGold)
        {
            blockArcGold = gold;
            if (s_BlockArcGoldMaterial == null)
                s_BlockArcGoldMaterial = PigGame.MakeMaterial(new Color(1f, 0.82f, 0.3f), null, 0.2f, 0f, new Color(1f, 0.85f, 0.35f, 1f));
            for (int i = 0; i < blockArcLines.Length; i++)
            {
                blockArcLines[i].sharedMaterial = gold ? s_BlockArcGoldMaterial : s_BlockArcMaterial;
                blockArcLines[i].widthMultiplier = (i == 1 ? 0.05f : 0.025f) * (gold ? 1.6f : 1f);
            }
        }
        blockArcVisual.transform.localScale = Vector3.one * Mathf.Lerp(0.6f, 1f, animBlockW) * (gold ? 1.12f : 1f);
    }

    private static GameObject CreateBlockArc(Transform parent)
    {
        if (s_BlockArcMaterial == null)
            s_BlockArcMaterial = PigGame.MakeMaterial(new Color(0.55f, 0.85f, 1f), null, 0.2f, 0f, new Color(0.4f, 0.8f, 1f, 1f));
        GameObject root = new GameObject("BlockArc");
        root.transform.SetParent(parent, false);
        root.transform.localPosition = new Vector3(0f, 0.7f, 0f);
        const int points = 14;
        const float radius = 1.0f, arcDeg = 120f;
        for (int row = 0; row < 3; row++)
        {
            GameObject lineObj = new GameObject("ArcLine");
            lineObj.transform.SetParent(root.transform, false);
            LineRenderer line = lineObj.AddComponent<LineRenderer>();
            line.useWorldSpace = false;
            line.positionCount = points;
            line.widthMultiplier = row == 1 ? 0.05f : 0.025f;
            line.sharedMaterial = s_BlockArcMaterial;
            line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            line.receiveShadows = false;
            float y = (row - 1) * 0.32f;
            float r = radius - Mathf.Abs(row - 1) * 0.08f;
            for (int i = 0; i < points; i++)
            {
                float a = Mathf.Deg2Rad * (-arcDeg * 0.5f + arcDeg * i / (points - 1));
                line.SetPosition(i, new Vector3(Mathf.Sin(a) * r, y, Mathf.Cos(a) * r));
            }
        }
        return root;
    }
}

/// <summary>Shared projectile reflection: aims the body back at the shooter's current position and hands it to the parrier.</summary>
public static class PigParry
{
    /// <summary>Offline / owner-local: parry check + reflect in one go. True = reflected (caller swaps its owner).</summary>
    public static bool TryReflectProjectile(PigFighter parrier, PigFighter shooter, Component projectile, Rigidbody body, float speed)
    {
        if (parrier == null || shooter == null || body == null || parrier == shooter) return false;
        if (!parrier.TryParryProjectileHit(shooter)) return false;
        ComputeReflect(parrier, shooter, body.linearVelocity, out Vector3 pos, out Vector3 dir);
        ApplyReflect(projectile, body, shooter, parrier, pos, dir, speed);
        return true;
    }

    /// <summary>Where a parried projectile restarts and which way it flies (at the shooter's current position).</summary>
    public static void ComputeReflect(PigFighter parrier, PigFighter shooter, Vector3 incomingVelocity, out Vector3 pos, out Vector3 dir)
    {
        Vector3 from = parrier.transform.position + Vector3.up * 0.9f;
        Vector3 target = (shooter == null || shooter.isEliminated) ? from - incomingVelocity : shooter.transform.position + Vector3.up * 0.7f;
        dir = target - from;
        if (dir.sqrMagnitude < 0.01f) dir = -incomingVelocity;
        if (dir.sqrMagnitude < 0.01f) dir = parrier.transform.forward;
        dir.Normalize();
        pos = from + dir * 1.7f;   // clear of the parrier's hurtbox
    }

    /// <summary>Next flight speed after a reflect (deterministic, so every machine agrees).</summary>
    public static float ReflectSpeed(float speed) =>
        Mathf.Min(PigBlockSettings.ReflectMaxSpeed, Mathf.Max(20f, speed) * PigBlockSettings.ReflectSpeedMultiplier);

    public static void ApplyReflect(Component projectile, Rigidbody body, PigFighter shooter, PigFighter parrier, Vector3 pos, Vector3 dir, float speed)
    {
        projectile.transform.position = pos;
        projectile.transform.rotation = Quaternion.LookRotation(dir);
        if (body != null) body.linearVelocity = dir * speed;

        PigProjectileRegistry.Remove(projectile);
        PigProjectileRegistry.Add(projectile, parrier);

        // Collide with the old shooter again, never with the new owner
        Collider col = projectile.GetComponent<Collider>();
        if (col != null)
        {
            if (shooter != null) SetIgnoreOwner(col, shooter, false);
            SetIgnoreOwner(col, parrier, true);
        }
    }

    private static readonly List<Collider> s_Cols = new List<Collider>(8);

    private static void SetIgnoreOwner(Collider col, PigFighter f, bool ignore)
    {
        f.GetComponentsInChildren(s_Cols);
        for (int i = 0; i < s_Cols.Count; i++) if (s_Cols[i] != null) Physics.IgnoreCollision(col, s_Cols[i], ignore);
        s_Cols.Clear();
    }
}
