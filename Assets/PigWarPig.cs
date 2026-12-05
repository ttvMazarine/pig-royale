using UnityEngine;

// War Pig (Suppression / Juggernaut): [Q] Shoulder Minigun, [E] Swarm Rockets. [Z] Siege Mode numbers live in
// PigUltimateSettings (siegeMode). Every War Pig number is here so Locker / Codex text and gameplay match.
public static class PigWarPigSettings
{
    // ---- [Q] Shoulder Minigun (hold) ----
    public const float MinigunSpinUp = 0.4f;            // seconds of whir before the first round
    public const float MinigunFireRate = 10f;           // rounds per second
    public const float MinigunDamagePerRound = 3f;
    public const float MinigunMaxFireTime = 2.5f;       // seconds of fire per burst (75 DMG if every round hits)
    public const float MinigunRange = 45f;
    public const float MinigunFalloffStart = 30f;       // damage falls off linearly past this...
    public const float MinigunFalloffMinMultiplier = 0.4f; // ...down to this at max range
    public const float MinigunSpreadStartDeg = 0.6f;    // cone half-angle at the first round
    public const float MinigunSpreadEndDeg = 4.5f;      // ...growing to this by the end of the burst
    public const float MinigunMoveMultiplier = 0.6f;    // 40% slower while spinning or firing
    public const float MinigunCooldown = 6f;            // starts when firing stops (full burst or early release)
    public const float MinigunWhirRange = 35f;          // 3D audio range of the spin-up / fire loop
    public const float MinigunGuardDrainPerRound = 4f;  // extra guard drained per round that hits a block

    // ---- [E] Swarm Rockets (hold to steer) ----
    public const int SwarmRocketCount = 4;              // one per barrel, cycling
    public const float SwarmLaunchInterval = 0.15f;     // seconds between rockets
    public const float SwarmSpeed = 22f;                // m/s (Agent 67's rocket: 38): slow enough to dodge
    public const float SwarmTurnRate = 120f;            // deg/s toward the crosshair while steering
    public const float SwarmSteerTime = 2.5f;           // steering ends after this (or when [E] is released)
    public const float SwarmLife = 4f;                  // seconds before a rocket self-detonates
    public const float SwarmDamage = 12f;               // per rocket (48 if all 4 hit); splash falls off to 40%
    public const float SwarmBlastRadius = 2.5f;
    public const float SwarmKnockback = 8f;
    public const float SwarmAimRange = 80f;             // crosshair ray length used for the steering point
    public const float SwarmAimSendRate = 12f;          // Hz: steering point updates to other machines
    public const float SwarmCooldown = 9f;              // starts when the last rocket leaves
    public const float SwarmCurveMinSkill = 0.6f;       // bots at or above this curve rockets onto a target behind cover

    // ---- Siege Mode visuals ----
    public const float SiegeBarrelScale = 1.8f;         // third person: barrel cluster grows this much while sieged
    public const float ViewmodelScale = 0.95f;          // first person: barrels at this fraction of their in-world size
    public static readonly Vector3 ViewmodelOffset = new Vector3(0.55f, -0.55f, 0.8f);   // camera space: lower right
}

// ======================== [Q] SHOULDER MINIGUN ========================
// Owner: hold Q -> spin-up -> hitscan rounds toward the crosshair (bots: their aim) with growing spread. Only the owner
// deals damage (attacker-authoritative, TakeDamage routes hits on remote pigs to their owner). Replicas get the start
// via PR_Ability, then low-rate aim updates and the stop via PR_Shot, and draw the same stream (visual only).
public partial class PigFighter
{
    // 0 = idle, 1 = spinning up, 2 = firing
    [System.NonSerialized] public int minigunState;
    private float minigunSpinTimer, minigunFireTime, minigunRoundAccum, minigunAimSendTimer, minigunReplicaSafety;
    [System.NonSerialized] public bool aiMinigunHold;           // bots: keep firing (PigBotBrain decides, stage 5)
    private Vector3 minigunAimPoint, minigunNetAim;
    private bool minigunNetAimSet;
    private AudioSource minigunAudio;
    private GameObject minigunFlash;
    private float minigunFlashTimer;
    private static int s_MinigunMask = -1;
    // Measured from WarPig.fbx (mesh space of modelVisual, after the loader's Z-up -> Y-up conversion): the gun lies
    // across the back and its barrels point out of the pig's left side. The mesh is one welded piece, so a procedural
    // barrel cluster sits over the modelled barrels and spins.
    private static readonly Vector3 BarrelStartModel = new Vector3(-0.325f, 1.208f, -0.240f);
    private static readonly Vector3 MuzzleModel = new Vector3(-0.556f, 1.164f, -0.214f);
    private const float BarrelRadiusModel = 0.088f;
    private const float BarrelMaxSpinDeg = 1800f;   // deg/s at full fire
    private Transform minigunRig, minigunSpinner;
    private Quaternion minigunRigLocalRot;
    private float minigunRigLength;
    private Renderer[] fpBodyRenderers;
    private bool fpBodyHidden;
    private float rigScale = 1f;
    private float barrelSpinSpeed, barrelAngle;
    private static Material s_GunMetalMat, s_GunDarkMat;

    /// <summary>World position of the barrel tip (falls back to above the left shoulder before the model exists).</summary>
    private Vector3 MinigunMuzzleWorld =>
        modelVisual != null ? modelVisual.TransformPoint(MuzzleModel) : transform.TransformPoint(new Vector3(-1f, 2.1f, -0.4f));

    public bool IsMinigunActive => minigunState != 0;

    public void StartMinigunFromNetwork()
    {
        if (isNetworkRemote && abilityType == PigAbilityType.MinigunSuppression) StartMinigun();
    }

    /// <summary>[Q] pressed (owner) or replicated start (PR_Ability): begin spinning up.</summary>
    private void StartMinigun()
    {
        if (minigunState != 0) return;
        minigunState = 1;
        minigunSpinTimer = 0f;
        minigunFireTime = 0f;
        minigunRoundAccum = 0f;
        minigunAimSendTimer = 0f;
        minigunReplicaSafety = PigWarPigSettings.MinigunSpinUp + PigWarPigSettings.MinigunMaxFireTime + 1f;
        minigunNetAimSet = false;
        aiMinigunHold = isAI;
        isSprinting = false; isSliding = false;
        CancelItemChannel();
        CancelChestOpenHold();
        StopBlocking();
        EnsureMinigunAudio();
        if (minigunAudio != null)
        {
            minigunAudio.clip = SoundManager.GetMinigunWhirClip();
            minigunAudio.pitch = 0.45f;
            minigunAudio.volume = 0f;
            minigunAudio.Play();
        }
    }

    /// <summary>Stops the stream. Owner: the full cooldown starts now, and replicas are told.</summary>
    public void StopMinigun(bool broadcast = true)
    {
        if (minigunState == 0) return;
        minigunState = 0;
        bool siegeStream = minigunSiegeStream;
        minigunSiegeStream = false;
        if (!isNetworkRemote)
        {
            if (!siegeStream) abilityCooldown = maxAbilityCooldown;   // full cooldown from the moment firing stops (siege: none)
            if (broadcast && PigMultiplayerController.Instance != null && PigMultiplayerController.Instance.isInMatch)
                PigMultiplayerController.Instance.SendShot(networkUserIndex, PigMultiplayerController.ShotMinigunStop, transform.position, Vector3.zero);
        }
        if (minigunAudio != null) minigunAudio.Stop();
        if (minigunFlash != null) minigunFlash.SetActive(false);
    }

    /// <summary>Replica: the owner's aim point while firing (PR_Shot, ~5 Hz).</summary>
    public void SetMinigunNetAim(Vector3 aim)
    {
        minigunNetAim = aim;
        if (!minigunNetAimSet) minigunAimPoint = aim;
        minigunNetAimSet = true;
        minigunReplicaSafety = Mathf.Max(minigunReplicaSafety, 1f);   // stop ~1s after the last aim if the stop is lost
    }

    private bool MinigunBlocked =>
        isEliminated || isDowned || isSkydiving || isBattleBusPassenger || stunTimer > 0f || slipTimer > 0f || ridingVehicle != null;

    /// <summary>Every frame for local and remote War Pigs (from UpdateSecondaryStatusEffects).</summary>
    private void UpdateMinigun(float dt)
    {
        if (abilityType == PigAbilityType.MinigunSuppression) UpdateMinigunBarrels(dt);
        // Ticks even while the minigun is idle: Swarm Rocket launches reuse this muzzle flash.
        if (minigunFlashTimer > 0f) { minigunFlashTimer -= dt; if (minigunFlashTimer <= 0f && minigunFlash != null) minigunFlash.SetActive(false); }
        if (minigunState == 0) return;
        if (MinigunBlocked) { StopMinigun(); return; }

        bool owner = !isNetworkRemote;
        if (owner)
        {
            if (minigunSiegeStream && siegeTimer <= 0f) { StopMinigun(); return; }
            if (!minigunSiegeStream) abilityCooldown = maxAbilityCooldown;   // [Q] locked until the stream stops
            bool paused = !isAI && PigGame.Instance != null && (PigGame.Instance.isPaused || PigGame.Instance.isSpectating);
            bool held = minigunSiegeStream ? MinigunSiegeFireHeld(paused)
                : isAI ? aiMinigunHold : (!paused && PigKeybinds.IsPressed(PigBindAction.AbilityPrimary));
            if (!held) { StopMinigun(); return; }
        }
        else
        {
            minigunReplicaSafety -= dt;   // never stream forever if the stop message is lost
            if (minigunReplicaSafety <= 0f) { StopMinigun(false); return; }
        }

        // Spin-up whir rises, then the fire loop
        if (minigunState == 1)
        {
            minigunSpinTimer += dt;
            float p = Mathf.Clamp01(minigunSpinTimer / PigWarPigSettings.MinigunSpinUp);
            if (minigunAudio != null) { minigunAudio.pitch = Mathf.Lerp(0.45f, 1f, p); minigunAudio.volume = Mathf.Lerp(0.15f, 0.6f, p) * SoundManager.masterVolume * SoundManager.sfxVolume; }
            if (minigunSpinTimer < PigWarPigSettings.MinigunSpinUp) return;
            minigunState = 2;
            if (minigunAudio != null)
            {
                minigunAudio.clip = SoundManager.GetMinigunLoopClip();
                minigunAudio.pitch = siegeTimer > 0f ? 1.5f : 1f;
                minigunAudio.volume = 0.6f * SoundManager.masterVolume * SoundManager.sfxVolume;
                minigunAudio.Play();
            }
        }

        minigunFireTime += dt;
        if (owner && !minigunSiegeStream && minigunFireTime >= PigWarPigSettings.MinigunMaxFireTime) { StopMinigun(); return; }

        // Aim: owner tracks its crosshair / bot aim every frame; replicas ease toward the last synced aim point
        bool sieged = siegeTimer > 0f;
        var siegeCfg = PigUltimateSettings.Get().siegeMode;
        float range = sieged ? siegeCfg.range : PigWarPigSettings.MinigunRange;
        if (owner)
        {
            minigunAimPoint = GetAimTargetPoint(range);
            minigunAimSendTimer -= dt;
            if (minigunAimSendTimer <= 0f && PigMultiplayerController.Instance != null && PigMultiplayerController.Instance.isInMatch)
            {
                minigunAimSendTimer = 0.2f;
                PigMultiplayerController.Instance.SendShot(networkUserIndex, PigMultiplayerController.ShotMinigunAim, transform.position, minigunAimPoint);
            }
        }
        else
        {
            Vector3 target = minigunNetAimSet ? minigunNetAim : GetAimTargetPoint(range);
            minigunAimPoint = minigunNetAimSet ? Vector3.Lerp(minigunAimPoint, target, 1f - Mathf.Exp(-12f * dt)) : target;
        }

        minigunRoundAccum += dt * PigWarPigSettings.MinigunFireRate * (sieged ? siegeCfg.fireRateMultiplier : 1f);
        int rounds = Mathf.Min(6, (int)minigunRoundAccum);
        minigunRoundAccum -= rounds;
        for (int i = 0; i < rounds; i++) FireMinigunRound(owner, range);
    }

    private void FireMinigunRound(bool dealDamage, float range)
    {
        Vector3 muzzle = MinigunMuzzleWorld;
        Vector3 dir = minigunAimPoint - muzzle;
        if (dir.sqrMagnitude < 0.25f) dir = transform.forward;
        dir.Normalize();

        // Spread grows over the burst
        float t = Mathf.Clamp01(minigunFireTime / PigWarPigSettings.MinigunMaxFireTime) * (siegeTimer > 0f ? 0.6f : 1f);
        float spread = Mathf.Lerp(PigWarPigSettings.MinigunSpreadStartDeg, PigWarPigSettings.MinigunSpreadEndDeg, t);
        Vector2 jitter = Random.insideUnitCircle * spread;
        Vector3 right = Vector3.Cross(Vector3.up, dir);
        if (right.sqrMagnitude < 0.001f) right = transform.right;
        right.Normalize();
        Vector3 up = Vector3.Cross(dir, right);
        dir = Quaternion.AngleAxis(jitter.x, up) * Quaternion.AngleAxis(jitter.y, right) * dir;

        if (s_MinigunMask == -1) s_MinigunMask = ~LayerMask.GetMask("Ignore Raycast");
        int n = Physics.RaycastNonAlloc(muzzle, dir, sharedRaycastHits, range, s_MinigunMask, QueryTriggerInteraction.Ignore);
        float best = range;
        PigFighter hitPig = null;
        Vector3 hitPoint = muzzle + dir * range;
        bool hitSomething = false;
        for (int i = 0; i < n; i++)
        {
            RaycastHit h = sharedRaycastHits[i];
            if (h.collider == null || h.distance >= best) continue;
            if (h.collider.transform == transform || h.collider.transform.IsChildOf(transform)) continue;
            PigFighter p = h.collider.GetComponentInParent<PigFighter>();
            if (p != null && (p.isEliminated || p.isSkydiving || p.isBattleBusPassenger || IsAlly(p))) continue;   // shoots past allies
            best = h.distance;
            hitPig = p;
            hitPoint = h.point;
            hitSomething = true;
        }

        if (dealDamage && hitPig != null)
        {
            float falloff = best <= PigWarPigSettings.MinigunFalloffStart ? 1f
                : Mathf.Lerp(1f, PigWarPigSettings.MinigunFalloffMinMultiplier,
                    (best - PigWarPigSettings.MinigunFalloffStart) / Mathf.Max(1f, range - PigWarPigSettings.MinigunFalloffStart));
            Vector3 knock = new Vector3(dir.x, 0.1f, dir.z).normalized;
            hitPig.TakeDamage(PigWarPigSettings.MinigunDamagePerRound * falloff, knock, 1.2f, this,
                cause: siegeTimer > 0f ? PigKillCause.Ultimate : PigKillCause.Ability, hitKind: PigHitKind.Rapid);
        }

        Vector3 tracerStart = MinigunTracerStart(muzzle);
        PigMinigunFx.Tracer(tracerStart, hitPoint);
        if (hitSomething) PigMinigunFx.Impact(hitPoint, hitPig != null);
        ShowMinigunFlash(tracerStart);
    }

    private void ShowMinigunFlash(Vector3 muzzle)
    {
        if (minigunFlash == null)
        {
            minigunFlash = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            minigunFlash.name = "MinigunFlash";
            Object.Destroy(minigunFlash.GetComponent<Collider>());
            minigunFlash.GetComponent<Renderer>().sharedMaterial = PigMinigunFx.FlashMaterial;
            minigunFlash.transform.SetParent(transform, false);
        }
        minigunFlash.transform.position = muzzle;
        minigunFlash.transform.localScale = Vector3.one * Random.Range(0.28f, 0.46f);
        // Barrel kick
        if (minigunRig != null && !InFirstPerson) minigunRig.localPosition = BarrelStartModel - minigunRig.localRotation * Vector3.forward * Random.Range(0.006f, 0.016f);
        minigunFlash.SetActive(true);
        minigunFlashTimer = 0.035f;
    }

    /// <summary>Spins the barrel cluster: winds up with the spin-up, full speed while firing, coasts down after.</summary>
    private void UpdateMinigunBarrels(float dt)
    {
        if (modelVisual == null) return;
        if (minigunRig == null || minigunRig.parent != modelVisual) BuildMinigunRig();
        UpdateFirstPersonViewmodel();
        float target = minigunState == 2 ? BarrelMaxSpinDeg
            : minigunState == 1 ? BarrelMaxSpinDeg * Mathf.Clamp01(minigunSpinTimer / PigWarPigSettings.MinigunSpinUp) : 0f;
        // Siege Mode: the gun swells to a heavy turret (eases in / out); first person sizes the viewmodel itself
        rigScale = Mathf.Lerp(rigScale, siegeTimer > 0f ? PigWarPigSettings.SiegeBarrelScale : 1f, 1f - Mathf.Exp(-8f * dt));
        if (minigunRig != null && !InFirstPerson) minigunRig.localScale = Vector3.one * rigScale;

        float rate = target > barrelSpinSpeed ? 6f : 1.6f;   // spins up fast, coasts down slowly
        barrelSpinSpeed = Mathf.Lerp(barrelSpinSpeed, target, 1f - Mathf.Exp(-rate * dt));
        if (barrelSpinSpeed < 1f && minigunState == 0) return;
        barrelAngle = (barrelAngle + barrelSpinSpeed * dt) % 360f;
        if (minigunSpinner != null) minigunSpinner.localRotation = Quaternion.Euler(0f, 0f, barrelAngle);
        if (minigunState == 0 && minigunRig != null && !InFirstPerson) minigunRig.localPosition = BarrelStartModel;
    }

    // ---- Siege Mode first person (local player only) ----
    public bool WantsFirstPersonSiege =>
        siegeTimer > 0f && !isAI && !isNetworkRemote && PigUltimateSettings.Get().siegeMode.firstPersonCamera;

    private bool InFirstPerson =>
        !isAI && !isNetworkRemote && PigGame.Instance != null && PigGame.Instance.playerFighter == this && RobloxCameraController.FirstPersonBlend > 0.5f;

    /// <summary>Camera eye for the first-person turret view: above the snout, following the camera yaw.</summary>
    public Vector3 GetFirstPersonEye(float yaw) =>
        transform.position + Vector3.up * 1.95f + Quaternion.Euler(0f, yaw, 0f) * Vector3.forward * 0.4f;

    /// <summary>In first person the barrels become a viewmodel at the lower right of the screen; the body is hidden.</summary>
    private void UpdateFirstPersonViewmodel()
    {
        bool fp = InFirstPerson;
        if (fp != fpBodyHidden)
        {
            fpBodyHidden = fp;
            if (fpBodyRenderers == null) fpBodyRenderers = CollectBodyRenderers();
            for (int i = 0; i < fpBodyRenderers.Length; i++) if (fpBodyRenderers[i] != null) fpBodyRenderers[i].forceRenderingOff = fp;
            if (!fp && minigunRig != null)
            {
                minigunRig.localPosition = BarrelStartModel;
                minigunRig.localRotation = minigunRigLocalRot;
                minigunRig.localScale = Vector3.one;
            }
        }
    }

    /// <summary>Called by the camera right after it moves (no one-frame lag): barrels at the lower right of the view.</summary>
    public void PlaceFirstPersonViewmodel(Transform cam)
    {
        if (!fpBodyHidden || minigunRig == null || cam == null) return;
        float kick = minigunState == 2 ? Random.Range(0.004f, 0.012f) : 0f;
        minigunRig.SetPositionAndRotation(cam.position + cam.rotation * (PigWarPigSettings.ViewmodelOffset - Vector3.forward * kick), cam.rotation);
        minigunRig.localScale = Vector3.one * PigWarPigSettings.ViewmodelScale;   // body pose isn't squashed in first person, so this stays uniform
    }

    private Renderer[] CollectBodyRenderers()
    {
        Renderer[] all = GetComponentsInChildren<Renderer>(true);
        int n = 0;
        for (int i = 0; i < all.Length; i++) if (minigunRig == null || !all[i].transform.IsChildOf(minigunRig)) all[n++] = all[i];
        System.Array.Resize(ref all, n);
        return all;
    }

    /// <summary>Where tracers start on this screen: the viewmodel tip in first person, else the real muzzle.</summary>
    private Vector3 MinigunTracerStart(Vector3 muzzle) =>
        minigunRig != null ? minigunRig.TransformPoint(new Vector3(0f, 0f, minigunRigLength)) : muzzle;

    private void BuildMinigunRig()
    {
        if (minigunRig != null) Object.Destroy(minigunRig.gameObject);
        if (s_GunMetalMat == null) s_GunMetalMat = PigGame.MakeMaterial(new Color(0.30f, 0.31f, 0.33f), null, 0.7f, 0.85f);
        if (s_GunDarkMat == null) s_GunDarkMat = PigGame.MakeMaterial(new Color(0.12f, 0.12f, 0.13f), null, 0.5f, 0.7f);

        Vector3 axis = MuzzleModel - BarrelStartModel;
        float length = axis.magnitude + 0.015f;
        GameObject rig = new GameObject("MinigunBarrels");
        rig.transform.SetParent(modelVisual, false);
        rig.transform.localPosition = BarrelStartModel;
        rig.transform.localRotation = Quaternion.LookRotation(axis.normalized, Vector3.up);
        minigunRig = rig.transform;
        minigunRigLocalRot = rig.transform.localRotation;
        minigunRigLength = length;
        fpBodyRenderers = null;   // rebuilt without the rig next time first person starts

        GameObject spinner = new GameObject("Spinner");
        spinner.transform.SetParent(minigunRig, false);
        minigunSpinner = spinner.transform;

        // 6 barrels around the axis (Unity cylinders are 2 units tall along Y: rotate onto Z)
        float r = BarrelRadiusModel;
        for (int i = 0; i < 6; i++)
        {
            float a = i * Mathf.PI / 3f;
            AddRigPart(PrimitiveType.Cylinder, minigunSpinner, new Vector3(Mathf.Cos(a) * r * 0.58f, Mathf.Sin(a) * r * 0.58f, length * 0.5f),
                new Vector3(r * 0.42f, length * 0.5f, r * 0.42f), s_GunMetalMat);
        }
        // Clamp rings that turn with the barrels, plus a dark core
        AddRigPart(PrimitiveType.Cylinder, minigunSpinner, new Vector3(0f, 0f, length * 0.88f), new Vector3(r * 2.15f, 0.012f, r * 2.15f), s_GunDarkMat);
        AddRigPart(PrimitiveType.Cylinder, minigunSpinner, new Vector3(0f, 0f, length * 0.45f), new Vector3(r * 2.05f, 0.012f, r * 2.05f), s_GunDarkMat);
        AddRigPart(PrimitiveType.Cylinder, minigunSpinner, new Vector3(0f, 0f, length * 0.5f), new Vector3(r * 0.5f, length * 0.5f, r * 0.5f), s_GunDarkMat);
    }

    private static void AddRigPart(PrimitiveType type, Transform parent, Vector3 pos, Vector3 scale, Material mat)
    {
        GameObject g = GameObject.CreatePrimitive(type);
        Object.Destroy(g.GetComponent<Collider>());
        g.transform.SetParent(parent, false);
        g.transform.localPosition = pos;
        g.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
        g.transform.localScale = scale;
        Renderer rend = g.GetComponent<Renderer>();
        rend.sharedMaterial = mat;
        rend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
    }

    private void EnsureMinigunAudio()
    {
        if (minigunAudio != null) return;
        GameObject go = new GameObject("MinigunAudio");
        go.transform.SetParent(transform, false);
        go.transform.position = MinigunMuzzleWorld;
        minigunAudio = go.AddComponent<AudioSource>();
        minigunAudio.loop = true;
        minigunAudio.playOnAwake = false;
        minigunAudio.dopplerLevel = 0f;
        bool local = PigGame.Instance != null && PigGame.Instance.playerFighter == this;
        minigunAudio.spatialBlend = local ? 0f : 1f;
        minigunAudio.rolloffMode = AudioRolloffMode.Linear;
        minigunAudio.minDistance = 3f;
        minigunAudio.maxDistance = PigWarPigSettings.MinigunWhirRange;   // nearby enemies hear it coming
    }
}

/// <summary>
/// Pooled minigun tracers: glowing tapered streaks that travel from the muzzle to the impact (LineRenderers updated in
/// place), plus impact sparks from the PigDustFx pool. Nothing is created per round.
/// </summary>
public sealed class PigMinigunFx : MonoBehaviour
{
    private const int PoolSize = 72;
    private const float BulletSpeed = 240f;     // m/s visual travel speed
    private const float StreakLength = 4.5f;    // m
    private static PigMinigunFx instance;
    private static Material s_TracerMat, s_FlashMat;
    private readonly LineRenderer[] lines = new LineRenderer[PoolSize];
    private readonly Vector3[] from = new Vector3[PoolSize], to = new Vector3[PoolSize];
    private readonly float[] born = new float[PoolSize], life = new float[PoolSize];
    private int next;

    public static Material FlashMaterial
    {
        get
        {
            if (s_FlashMat == null) s_FlashMat = PigAbilityVisuals.MakeTranslucent(new Color(1f, 0.82f, 0.42f, 0.85f));
            return s_FlashMat;
        }
    }

    /// <summary>Soft glow texture: transparent tail (u = 0) to a white-hot head (u = 1), soft edges across the width.</summary>
    private static Texture2D MakeTracerTexture()
    {
        const int w = 64, h = 16;
        Texture2D tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
        tex.wrapMode = TextureWrapMode.Clamp;
        tex.filterMode = FilterMode.Bilinear;
        Color[] px = new Color[w * h];
        for (int y = 0; y < h; y++)
        {
            float v = (y + 0.5f) / h * 2f - 1f;
            float edge = Mathf.Exp(-v * v * 4.5f);                 // glow across the width
            float core = Mathf.Exp(-v * v * 30f);                  // bright thin core
            for (int x = 0; x < w; x++)
            {
                float u = (x + 0.5f) / w;
                float along = u * u;                               // fades out toward the tail
                float head = Mathf.Clamp01((u - 0.82f) / 0.18f);   // hot tip
                Color c = Color.Lerp(new Color(1f, 0.55f, 0.15f), new Color(1f, 0.97f, 0.85f), Mathf.Max(core, head));
                c.a = Mathf.Clamp01((edge * 0.75f + core) * along + head * edge);
                px[y * w + x] = c;
            }
        }
        tex.SetPixels(px);
        tex.Apply(false);
        return tex;
    }

    private static PigMinigunFx Ensure()
    {
        if (instance != null) return instance;
        GameObject go = new GameObject("PigMinigunFx");
        instance = go.AddComponent<PigMinigunFx>();
        if (s_TracerMat == null)
        {
            Shader sh = Shader.Find("Sprites/Default") ?? Shader.Find("Unlit/Transparent");
            s_TracerMat = sh != null ? new Material(sh) : PigGame.MakeMaterial(new Color(1f, 0.9f, 0.5f), null, 0.1f, 0f, new Color(1f, 0.85f, 0.4f, 1f));
            s_TracerMat.mainTexture = MakeTracerTexture();
            s_TracerMat.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent + 10;
        }
        AnimationCurve taper = new AnimationCurve(new Keyframe(0f, 0.25f), new Keyframe(1f, 1f));
        for (int i = 0; i < PoolSize; i++)
        {
            GameObject l = new GameObject("Tracer");
            l.transform.SetParent(go.transform, false);
            LineRenderer lr = l.AddComponent<LineRenderer>();
            lr.positionCount = 2;
            lr.useWorldSpace = true;
            lr.textureMode = LineTextureMode.Stretch;
            lr.alignment = LineAlignment.View;
            lr.widthMultiplier = 0.11f;
            lr.widthCurve = taper;
            lr.startColor = Color.white;
            lr.endColor = Color.white;
            lr.sharedMaterial = s_TracerMat;
            lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            lr.receiveShadows = false;
            lr.enabled = false;
            instance.lines[i] = lr;
        }
        return instance;
    }

    public static void Tracer(Vector3 start, Vector3 end)
    {
        PigMinigunFx fx = Ensure();
        int i = fx.next;
        fx.next = (fx.next + 1) % PoolSize;
        fx.from[i] = start;
        fx.to[i] = end;
        fx.born[i] = Time.time;
        fx.life[i] = Mathf.Max(0.03f, Vector3.Distance(start, end) / BulletSpeed);
        fx.Place(i, 0f);
        fx.lines[i].enabled = true;
    }

    private void Place(int i, float t)
    {
        Vector3 a = from[i], b = to[i];
        float len = Vector3.Distance(a, b);
        if (len < 0.01f) { lines[i].SetPosition(0, a); lines[i].SetPosition(1, b); return; }
        Vector3 dir = (b - a) / len;
        float headD = Mathf.Min(len, len * t + StreakLength * 0.35f);
        float tailD = Mathf.Max(0f, headD - StreakLength);
        lines[i].SetPosition(0, a + dir * tailD);   // tail (faded end of the texture)
        lines[i].SetPosition(1, a + dir * headD);   // hot head
    }

    public static void Impact(Vector3 pos, bool onPig)
    {
        PigDustFx.Spawn(pos, Random.Range(0.05f, 0.09f), 0.15f, 1.2f, true);
        if (!onPig && Random.value < 0.4f) PigDustFx.Spawn(pos, Random.Range(0.12f, 0.2f), 0.3f, 0.4f, false);
    }

    private void Update()
    {
        float now = Time.time;
        for (int i = 0; i < PoolSize; i++)
        {
            LineRenderer lr = lines[i];
            if (!lr.enabled) continue;
            float t = (now - born[i]) / life[i];
            if (t >= 1f) { lr.enabled = false; continue; }
            Place(i, t);
        }
    }
}

// ======================== [E] SWARM ROCKETS ========================
// 4 rockets, one per barrel, SwarmLaunchInterval apart. While [E] is held (up to SwarmSteerTime) every rocket of this
// War Pig turns toward the current crosshair point at SwarmTurnRate. Only the owner deals damage. Replicas get the start
// via PR_Ability 100+type, each launch (spawn, velocity, network id) plus the steering point (~12 Hz) and the
// "steering ended" via PR_Shot, and fly the same rockets toward the same point.
public partial class PigFighter
{
    [System.NonSerialized] public bool aiSwarmHold;   // bots: keep steering (AiUpdateWarPig)
    private bool swarmActive, swarmSteering;
    private int swarmLaunched;
    private float swarmLaunchTimer, swarmSteerTime, swarmAimSendTimer, swarmNetAimTime;
    private Vector3 swarmAim;

    /// <summary>Launching or steering: walk only, nothing else (a commitment).</summary>
    public bool IsSwarmCommitted => swarmActive;
    public bool SwarmSteering => swarmSteering;
    public Vector3 SwarmAimPoint => swarmAim;

    private void StartSwarmRockets()
    {
        StopMinigun();
        StopBlocking();
        isSprinting = false; isSliding = false;
        CancelItemChannel();
        CancelChestOpenHold();
        swarmActive = true;
        swarmSteering = true;
        swarmLaunched = 0;
        swarmLaunchTimer = 0f;
        swarmSteerTime = 0f;
        swarmAimSendTimer = 0f;
        swarmNetAimTime = Time.time;
        aiSwarmHold = isAI;
        swarmAim = isNetworkRemote ? transform.position + Vector3.up * 1.5f + transform.forward * 30f
            : (isAI ? AiSwarmAimPoint() : GetAimTargetPoint(PigWarPigSettings.SwarmAimRange));
    }

    /// <summary>Stops launching / steering (stun, down, Siege). Rockets already flying keep going straight.</summary>
    public void EndSwarmRockets()
    {
        if (!swarmActive) return;
        bool wasSteering = swarmSteering;
        swarmActive = false;
        swarmSteering = false;
        if (!isNetworkRemote)
        {
            if (swarmLaunched < PigWarPigSettings.SwarmRocketCount) secondaryAbilityCooldown = maxSecondaryAbilityCooldown;
            if (wasSteering) SendSwarm(PigMultiplayerController.ShotSwarmSteerEnd, transform.position, Vector3.zero, 0);
        }
    }

    private void SendSwarm(int type, Vector3 a, Vector3 b, int id)
    {
        if (PigMultiplayerController.Instance != null && PigMultiplayerController.Instance.isInMatch)
            PigMultiplayerController.Instance.SendShot(networkUserIndex, type, a, b, id);
    }

    /// <summary>Every frame for local and remote War Pigs (from UpdateSecondaryStatusEffects).</summary>
    private void UpdateSwarmRockets(float dt)
    {
        if (!swarmActive) return;
        if (isEliminated || isDowned || isSkydiving || isBattleBusPassenger || stunTimer > 0f || ridingVehicle != null) { EndSwarmRockets(); return; }
        int count = PigWarPigSettings.SwarmRocketCount;
        swarmSteerTime += dt;

        if (isNetworkRemote)
        {
            // Steering point comes from the owner; if it goes quiet, stop steering (lost "ended" message)
            if (swarmSteering && Time.time - swarmNetAimTime > 0.6f) swarmSteering = false;
            if (!swarmSteering && swarmSteerTime > count * PigWarPigSettings.SwarmLaunchInterval + 0.3f) swarmActive = false;
            return;
        }

        if (swarmLaunched < count) secondaryAbilityCooldown = maxSecondaryAbilityCooldown;   // cooldown starts after the last rocket
        bool paused = !isAI && PigGame.Instance != null && (PigGame.Instance.isPaused || PigGame.Instance.isSpectating);
        bool held = isAI ? aiSwarmHold : (!paused && PigKeybinds.IsPressed(PigBindAction.AbilitySecondary));
        bool steer = held && swarmSteerTime < PigWarPigSettings.SwarmSteerTime;
        if (steer)
        {
            swarmAim = isAI ? AiSwarmAimPoint() : GetAimTargetPoint(PigWarPigSettings.SwarmAimRange);
            swarmAimSendTimer -= dt;
            if (swarmAimSendTimer <= 0f)
            {
                swarmAimSendTimer = 1f / PigWarPigSettings.SwarmAimSendRate;
                SendSwarm(PigMultiplayerController.ShotSwarmAim, transform.position, swarmAim, 0);
            }
        }
        else if (swarmSteering)
        {
            swarmSteering = false;
            SendSwarm(PigMultiplayerController.ShotSwarmSteerEnd, transform.position, Vector3.zero, 0);
        }

        swarmLaunchTimer -= dt;
        while (swarmLaunched < count && swarmLaunchTimer <= 0f)
        {
            LaunchSwarmRocket(swarmLaunched);
            swarmLaunched++;
            swarmLaunchTimer += PigWarPigSettings.SwarmLaunchInterval;
        }
        if (swarmLaunched >= count && !swarmSteering) swarmActive = false;
    }

    /// <summary>Barrel i's tip (cycling 4 barrels around the cluster axis), in modelVisual space.</summary>
    private static Vector3 SwarmBarrelTipModel(int i, out Vector3 sideOffset)
    {
        Vector3 axis = (MuzzleModel - BarrelStartModel).normalized;
        Vector3 u = Vector3.Cross(axis, Vector3.up).normalized;
        Vector3 w = Vector3.Cross(axis, u);
        float a = (i % 4) * Mathf.PI * 0.5f;
        sideOffset = (u * Mathf.Cos(a) + w * Mathf.Sin(a)) * BarrelRadiusModel * 0.58f;
        return MuzzleModel + sideOffset;
    }

    private void LaunchSwarmRocket(int i)
    {
        Vector3 spawn = modelVisual != null ? modelVisual.TransformPoint(SwarmBarrelTipModel(i, out _)) : MinigunMuzzleWorld;
        Vector3 dir = swarmAim - spawn;
        if (dir.sqrMagnitude < 1f) dir = transform.forward;
        Vector3 vel = dir.normalized * PigWarPigSettings.SwarmSpeed;
        SwarmRocket r = SwarmRocket.Launch(this, spawn, vel, -1);
        SendSwarm(PigMultiplayerController.ShotSwarmLaunch, spawn, vel, r != null ? r.NetId : 0);
        SwarmLaunchFx(i, spawn);
    }

    /// <summary>Replica: one rocket exactly as the owner launched it.</summary>
    public void OnNetSwarmLaunch(Vector3 spawn, Vector3 vel, int id)
    {
        if (!swarmActive) StartSwarmRockets();   // the start (PR_Ability) was lost or late
        SwarmRocket.Launch(this, spawn, vel, id);
        SwarmLaunchFx(swarmLaunched, spawn);
        swarmLaunched++;
    }

    /// <summary>Replica: the owner's steering point / steering ended.</summary>
    public void SetSwarmNetAim(Vector3 aim)
    {
        swarmAim = aim;
        swarmSteering = true;
        swarmNetAimTime = Time.time;
        if (!swarmActive) { swarmActive = true; swarmSteerTime = 0f; }
    }

    public void EndSwarmSteeringFromNetwork() { swarmSteering = false; }

    private void SwarmLaunchFx(int i, Vector3 spawn)
    {
        // First person: flash the viewmodel barrel; otherwise the real barrel tip
        Vector3 flash = spawn;
        if (InFirstPerson && minigunRig != null)
        {
            float a = (i % 4) * Mathf.PI * 0.5f;
            flash = minigunRig.TransformPoint(new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f) * BarrelRadiusModel * 0.58f + Vector3.forward * minigunRigLength);
        }
        ShowMinigunFlash(flash);
        PigDustFx.Spawn(spawn, Random.Range(0.25f, 0.35f), 0.4f, 0.5f, false);
        SoundManager.PlayMissileLaunch(spawn, this);
    }

    /// <summary>Bots: the target (lead + skill error) while visible; skilled bots curve onto where a hiding target was last seen.</summary>
    private Vector3 AiSwarmAimPoint()
    {
        PigFighter t = currentAiTarget;
        if (t == null || t.isEliminated) return transform.position + Vector3.up * 1.5f + transform.forward * 30f;
        if (aiHasClearShot) return GetAimTargetPoint(PigWarPigSettings.SwarmAimRange);
        return aiLastSeenTargetPos + Vector3.up * 1.2f;
    }
}

/// <summary>
/// One pooled swarm rocket. Steers toward its War Pig's swarm aim point while that pig is steering (never after a
/// reflect), explodes on impact / after SwarmLife. Parryable like any projectile (PigParryNet verdicts online).
/// </summary>
public sealed class SwarmRocket : MonoBehaviour, IPigParryable
{
    private static readonly System.Collections.Generic.List<SwarmRocket> s_Free = new System.Collections.Generic.List<SwarmRocket>(16);
    private static readonly System.Collections.Generic.List<Collider> s_Cols = new System.Collections.Generic.List<Collider>(8);
    private static readonly Color BlastColor = new Color(1f, 0.6f, 0.2f);

    private PigFighter owner, steerer, ignoredOwner;
    private Rigidbody body;
    private Collider col;
    private float life, speed, trailTimer;
    private int netId, netGen;
    private bool live;
    private readonly PigNetHold hold = new PigNetHold();

    public int NetId => netId;
    public int NetGen => netGen;
    public PigFighter NetOwner => owner;
    public PigNetHold Hold => hold;
    public Rigidbody NetBody => body;

    /// <summary>Owner: netIdOrNew = -1 (assigns the next id). Replica: the owner's id from PR_Shot.</summary>
    public static SwarmRocket Launch(PigFighter owner, Vector3 pos, Vector3 velocity, int netIdOrNew)
    {
        SwarmRocket r = null;
        while (s_Free.Count > 0 && r == null) { r = s_Free[s_Free.Count - 1]; s_Free.RemoveAt(s_Free.Count - 1); }
        if (r == null) r = Create();
        r.Begin(owner, pos, velocity, netIdOrNew);
        return r;
    }

    private static SwarmRocket Create()
    {
        GameObject go = new GameObject("SwarmRocket");
        go.transform.localScale = Vector3.one * 0.55f;
        PigAbilityVisuals.BuildRocketModel(go);
        foreach (Collider c in go.GetComponentsInChildren<Collider>(true)) Destroy(c);
        SphereCollider sc = go.AddComponent<SphereCollider>();
        sc.radius = 0.45f;
        Rigidbody rb = go.AddComponent<Rigidbody>();
        rb.useGravity = false;
        rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
        SwarmRocket r = go.AddComponent<SwarmRocket>();
        r.body = rb;
        r.col = sc;
        return r;
    }

    private void Begin(PigFighter shooter, Vector3 pos, Vector3 velocity, int netIdOrNew)
    {
        owner = shooter;
        steerer = shooter;
        speed = PigWarPigSettings.SwarmSpeed;
        life = PigWarPigSettings.SwarmLife;
        netGen = 0;
        hold.active = false;
        trailTimer = 0f;
        transform.SetPositionAndRotation(pos, Quaternion.LookRotation(velocity.sqrMagnitude > 0.01f ? velocity : Vector3.forward));
        gameObject.SetActive(true);
        body.linearVelocity = velocity;
        body.angularVelocity = Vector3.zero;
        IgnoreOwner(shooter);
        PigProjectileRegistry.Add(this, shooter);
        netId = netIdOrNew < 0 ? PigParryNet.Register(this, shooter) : netIdOrNew;
        if (netIdOrNew > 0) PigParryNet.RegisterWithId(this, netIdOrNew);
        live = true;
    }

    private void IgnoreOwner(PigFighter f)
    {
        if (ignoredOwner == f) return;
        if (ignoredOwner != null) SetIgnore(ignoredOwner, false);
        if (f != null) SetIgnore(f, true);
        ignoredOwner = f;
    }

    private void SetIgnore(PigFighter f, bool ignore)
    {
        f.GetComponentsInChildren(s_Cols);
        for (int i = 0; i < s_Cols.Count; i++) if (s_Cols[i] != null) Physics.IgnoreCollision(col, s_Cols[i], ignore);
        s_Cols.Clear();
    }

    private void Update()
    {
        if (!live) return;
        float dt = Time.deltaTime;
        if (PigParryNet.TickHold(this, dt)) return;   // waiting for the victim owner's parry verdict
        life -= dt;
        if (life <= 0f) { Explode(null); return; }

        // Follow the War Pig's crosshair while it steers (limited turn rate = curves)
        if (steerer != null && steerer.SwarmSteering && !steerer.isEliminated)
        {
            Vector3 to = steerer.SwarmAimPoint - transform.position;
            Vector3 v = body.linearVelocity;
            if (to.sqrMagnitude > 1f && v.sqrMagnitude > 0.01f)
            {
                Vector3 dir = Vector3.RotateTowards(v.normalized, to.normalized, PigWarPigSettings.SwarmTurnRate * Mathf.Deg2Rad * dt, 0f);
                body.linearVelocity = dir * speed;
                transform.rotation = Quaternion.LookRotation(dir);
            }
        }

        // Pig hurtbox check (fast enough to miss a CharacterController otherwise)
        if (PigGame.Instance != null && PigGame.Instance.allFighters != null)
        {
            var all = PigGame.Instance.allFighters;
            for (int i = 0; i < all.Count; i++)
            {
                PigFighter p = all[i];
                if (p == null || p == owner || p.isEliminated || p.isSkydiving || p.isBattleBusPassenger || (owner != null && owner.IsAlly(p))) continue;
                if ((transform.position - (p.transform.position + Vector3.up * 0.7f)).sqrMagnitude <= 1.1f * 1.1f)
                {
                    if (PigParryNet.Contact(this, p)) return;
                    Explode(p);
                    return;
                }
            }
        }

        // Thin smoke trail (pooled puffs)
        trailTimer -= dt;
        if (trailTimer <= 0f)
        {
            trailTimer = 0.04f;
            PigDustFx.Spawn(transform.position - transform.forward * 0.35f, Random.Range(0.1f, 0.16f), 0.35f, 0.25f, false);
        }
    }

    private void OnCollisionEnter(Collision collision)
    {
        if (!live || hold.active) return;
        PigFighter hitPig = collision.gameObject.GetComponentInParent<PigFighter>();
        if (hitPig != null)
        {
            if (hitPig == owner || (owner != null && owner.IsAlly(hitPig))) return;
            if (PigParryNet.Contact(this, hitPig)) return;
        }
        Explode(hitPig);
    }

    public void NetReflect(PigFighter parrier, Vector3 pos, Vector3 dir)
    {
        if (!live || parrier == null) return;
        steerer = null;   // a reflected rocket stops following the War Pig's crosshair
        speed = PigParry.ReflectSpeed(speed);
        PigParry.ApplyReflect(this, body, owner, parrier, pos, dir, speed);
        ignoredOwner = parrier;
        owner = parrier;
        netGen++;
        hold.active = false;
        life = Mathf.Max(life, PigBlockSettings.ReflectMinLife);
    }

    public void NetHit(PigFighter victim, Vector3 pos)
    {
        if (!live) return;
        if (victim != null) transform.position = pos;
        Explode(victim);
    }

    private void Explode(PigFighter direct)
    {
        if (!live) return;
        live = false;
        Vector3 pos = transform.position;
        PigAbilityVisuals.CreateHighQualityExplosion(pos, PigWarPigSettings.SwarmBlastRadius, BlastColor, false);
        SoundManager.PlayExplosion(pos, owner);

        // Damage only on the owner's machine (TakeDamage routes hits on other machines' pigs to their owners)
        if (owner != null && !owner.isNetworkRemote && PigGame.Instance != null && PigGame.Instance.allFighters != null)
        {
            float r = PigWarPigSettings.SwarmBlastRadius;
            var all = PigGame.Instance.allFighters;
            for (int i = 0; i < all.Count; i++)
            {
                PigFighter p = all[i];
                if (p == null || p == owner || p.isEliminated || p.isSkydiving || p.isBattleBusPassenger || owner.IsAlly(p)) continue;
                float d = Vector3.Distance(pos, p.transform.position + Vector3.up * 0.65f);
                if (p != direct && d > r) continue;
                float falloff = p == direct ? 1f : Mathf.Lerp(1f, 0.4f, d / r);
                Vector3 knock = (p.transform.position - pos);
                knock.y = 0f;
                knock = (knock.sqrMagnitude > 0.01f ? knock.normalized : owner.transform.forward) + Vector3.up * 0.35f;
                p.TakeDamage(PigWarPigSettings.SwarmDamage * falloff, knock.normalized, PigWarPigSettings.SwarmKnockback * falloff, owner,
                    cause: PigKillCause.Secondary);
            }
        }

        PigProjectileRegistry.Remove(this);
        PigParryNet.Unregister(netId);
        netId = 0;
        body.linearVelocity = Vector3.zero;
        gameObject.SetActive(false);
        s_Free.Add(this);
    }
}
// ======================== [Z] SIEGE MODE ========================
// Plants as a turret for PigUltimateSettings.siegeMode.duration: can't move but turns and aims freely. The minigun
// fires while Z or left-click is held at fireRateMultiplier x rate and longer range, with no overheat or cooldown.
// Immune to knockback, less damage from the front; teammates close behind take less damage. Every machine tracks
// siegeTimer (PR_Ability 200+type) so the damage rules and the stream rate match everywhere.
public partial class PigFighter
{
    [System.NonSerialized] public float siegeTimer;
    [System.NonSerialized] public bool aiSiegeFire;      // bots: fire the turret (PigBotBrain, stage 5)
    private bool minigunSiegeStream;                     // this stream belongs to Siege Mode (no cooldown, no time limit)
    private bool siegeSpunUp;                            // barrels already hot this siege: later streams skip the spin-up
    private GameObject siegeArcVisual;

    private void StartSiegeMode()
    {
        var cfg = PigUltimateSettings.Get().siegeMode;
        SoundManager.PlayUltimateCue("UltGong", transform.position, cfg.activationSoundRange, 0.75f, this);
        siegeTimer = cfg.duration;
        siegeSpunUp = false;
        StopMinigun();
        EndSwarmRockets();
        StopBlocking();
        isSliding = false; isSprinting = false;
        ClearSlideMomentum();
        externalVelocity = Vector3.zero;
        if (siegeArcVisual != null) Destroy(siegeArcVisual);
        siegeArcVisual = CreateSiegeArc(transform, cfg.squadRadius);
        PlayPopAnimation(0.78f, 1.22f);

        if (isNetworkRemote) return;
        SpendUltimateAndBroadcast();
    }

    private void EndSiegeMode()
    {
        siegeTimer = 0f;
        if (minigunSiegeStream) StopMinigun();
        minigunSiegeStream = false;
        if (siegeArcVisual != null) { Destroy(siegeArcVisual); siegeArcVisual = null; }
    }

    /// <summary>Every frame for local and remote War Pigs (from UpdateSecondaryStatusEffects).</summary>
    private void UpdateSiegeMode(float dt)
    {
        if (siegeTimer <= 0f) return;
        if (isEliminated || isDowned || isSkydiving || isBattleBusPassenger) { EndSiegeMode(); return; }
        siegeTimer -= dt;
        if (siegeTimer <= 0f) { EndSiegeMode(); return; }

        if (isNetworkRemote) return;   // replicas start / stop their stream from the owner's aim messages
        bool paused = !isAI && PigGame.Instance != null && (PigGame.Instance.isPaused || PigGame.Instance.isSpectating);
        bool fire = isAI ? aiSiegeFire
            : !paused && (PigKeybinds.IsPressed(PigBindAction.AbilityUltimate) || PigKeybinds.IsPressed(PigBindAction.Tackle));
        if (fire && minigunState == 0 && stunTimer <= 0f)
        {
            StartMinigun();
            minigunSiegeStream = true;
            if (siegeSpunUp) minigunSpinTimer = PigWarPigSettings.MinigunSpinUp;   // barrels still turning: fire at once
            siegeSpunUp = true;
        }
    }

    /// <summary>Owner: is the fire input for the current stream still held?</summary>
    private bool MinigunSiegeFireHeld(bool paused) => isAI ? aiSiegeFire
        : !paused && (PigKeybinds.IsPressed(PigBindAction.AbilityUltimate) || PigKeybinds.IsPressed(PigBindAction.Tackle));

    /// <summary>Front-cone armor while sieged (victim side, every machine).</summary>
    private float SiegeDamageMultiplier(PigFighter attacker)
    {
        if (siegeTimer <= 0f || attacker == null || attacker == this) return 1f;
        var cfg = PigUltimateSettings.Get().siegeMode;
        Vector3 to = attacker.transform.position - transform.position;
        to.y = 0f;
        if (to.sqrMagnitude < 0.01f) return 1f;
        return Vector3.Angle(transform.forward, to) <= cfg.frontConeDegrees * 0.5f ? 1f - Mathf.Clamp01(cfg.frontDamageReduction) : 1f;
    }

    /// <summary>Squad bonus: I'm a teammate standing close behind a sieged War Pig.</summary>
    private bool IsShelteredBySiege()
    {
        if (PigGame.Instance == null) return false;
        var cfg = PigUltimateSettings.Get().siegeMode;
        var all = PigGame.Instance.allFighters;
        for (int i = 0; i < all.Count; i++)
        {
            PigFighter w = all[i];
            if (w == null || w == this || w.isEliminated || w.siegeTimer <= 0f || !IsAlly(w)) continue;
            Vector3 off = transform.position - w.transform.position;
            off.y = 0f;
            if (off.sqrMagnitude <= cfg.squadRadius * cfg.squadRadius && Vector3.Dot(off, w.transform.forward) < 0f) return true;
        }
        return false;
    }

    /// <summary>Faint shield arc behind the turret plus a ground arc marking the sheltered zone.</summary>
    private static GameObject CreateSiegeArc(Transform parent, float radius)
    {
        GameObject root = new GameObject("SiegeShelter");
        root.transform.SetParent(parent, false);
        Material mat = PigAbilityVisuals.MakeTranslucent(new Color(1f, 0.85f, 0.45f, 0.35f));
        AddArcLine(root.transform, mat, 1.5f, 1.1f, 150f, 0.07f, 18);   // shield arc at the War Pig's back
        AddArcLine(root.transform, mat, 1.5f, 0.5f, 150f, 0.04f, 18);
        AddArcLine(root.transform, mat, radius, 0.08f, 180f, 0.06f, 32); // sheltered zone on the ground
        return root;
    }

    private static void AddArcLine(Transform parent, Material mat, float r, float y, float arcDeg, float width, int points)
    {
        GameObject g = new GameObject("Arc");
        g.transform.SetParent(parent, false);
        LineRenderer lr = g.AddComponent<LineRenderer>();
        lr.useWorldSpace = false;
        lr.positionCount = points;
        lr.widthMultiplier = width;
        lr.sharedMaterial = mat;
        lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        lr.receiveShadows = false;
        for (int i = 0; i < points; i++)
        {
            float a = Mathf.Deg2Rad * (180f - arcDeg * 0.5f + arcDeg * i / (points - 1));   // centred behind (-Z)
            lr.SetPosition(i, new Vector3(Mathf.Sin(a) * r, y, Mathf.Cos(a) * r));
        }
    }
}

// ======================== WAR PIG BOTS (host only) ========================
// [Q] opened at 10-35 m with a clear shot (PigFighter Q switch); held while the target stays visible and in range.
// [E] Swarm Rockets at 15-45 m, steered at the target while visible (skilled bots curve them onto a hiding target).
// No fast escape any more: retreats go on foot to cover, or Siege Mode when cornered (AiWantsSiegeMode).
// [Z] Siege Mode with 2+ enemies in front within 40 m or over a teammate's revive; never flanked or in the storm.
public partial class PigFighter
{
    private const float AI_MINIGUN_KEEP_RANGE = 40f;   // keep firing a little past the 35 m opening range
    private const float AI_SIEGE_FRONT_RANGE = 40f;

    /// <summary>Per frame for War Pig bots, right after their movement / attack decisions.</summary>
    private void AiUpdateWarPig()
    {
        PigFighter t = currentAiTarget;
        bool valid = t != null && !t.isEliminated && !t.isSkydiving && !t.isBattleBusPassenger && aiHasClearShot;
        float dist = valid ? Vector3.Distance(transform.position, t.transform.position) : float.MaxValue;

        // Stop wasting rounds once the target breaks line of sight or leaves range
        aiMinigunHold = valid && dist <= AI_MINIGUN_KEEP_RANGE;

        // Swarm Rockets: keep steering while the target is visible; skilled bots keep curving onto a target behind cover
        bool alive = t != null && !t.isEliminated && !t.isSkydiving && !t.isBattleBusPassenger;
        float tDist = alive ? Vector3.Distance(transform.position, t.transform.position) : float.MaxValue;
        aiSwarmHold = alive && tDist <= 55f && (aiHasClearShot || aiProfile.skill >= PigWarPigSettings.SwarmCurveMinSkill);
        aiSiegeFire = siegeTimer > 0f && valid && dist <= PigUltimateSettings.Get().siegeMode.range;
    }

    /// <summary>Siege is worth it: 2+ enemies in front within 40 m, or guarding a teammate's revive. Never flanked / in the storm.</summary>
    private bool AiWantsSiegeMode()
    {
        if (PigGame.Instance == null) return false;
        if (PigGame.Instance.IsPositionOutsideStorm(transform.position)) return false;
        // Cornered while retreating (no escape [E] any more): dig in and fight back
        if (aiState == PigBotState.Retreating && currentAiTarget != null && !currentAiTarget.isEliminated &&
            Vector3.Distance(transform.position, currentAiTarget.transform.position) < 15f) return true;
        int front = 0;
        bool flanked = false;
        var all = PigGame.Instance.allFighters;
        Vector3 me = transform.position;
        Vector3 fwd = transform.forward;
        float halfCone = PigUltimateSettings.Get().siegeMode.frontConeDegrees * 0.5f;
        for (int i = 0; i < all.Count; i++)
        {
            PigFighter e = all[i];
            if (e == null || e == this || e.isEliminated || e.isDowned || e.isSkydiving || e.isBattleBusPassenger || IsAlly(e)) continue;
            Vector3 to = e.transform.position - me;
            to.y = 0f;
            float d = to.magnitude;
            if (d > AI_SIEGE_FRONT_RANGE) continue;
            float ang = Vector3.Angle(fwd, to);
            if (ang <= halfCone) front++;
            else if (ang >= 110f && d < 15f) flanked = true;   // someone close behind: a planted turret dies here
        }
        if (flanked) return false;
        if (front >= 2) return true;
        return AiAllyRevivingNear(PigUltimateSettings.Get().siegeMode.squadRadius + 2f) && front >= 1;
    }
}
