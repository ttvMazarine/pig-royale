using System.Collections.Generic;
using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

/// <summary>How a pig was hit / downed / eliminated, for the elimination feed. Sent over the network: append only.</summary>
public enum PigKillCause : byte
{
    Unknown = 0,
    Tackle = 1,
    Ability = 2,      // [Q]
    Secondary = 3,    // [E]
    Ultimate = 4,     // [Z]
    Storm = 5,
    Fall = 6,
    BleedOut = 7,
    SquadWipe = 8,
    Bumper = 9,
    FireTrail = 10,   // Hotrod's Demolition Derby fire trail
    Disconnected = 11 // the player left the match
}

public enum PigAbilityType
{
    BellySlam,      // Classic Pig
    NitroRam,       // Hotrod Car Pig
    PumpkinBomb,    // Spooky Halloween Pig
    AppleRocket,    // Agent 67 Pig
    WildWestLasso,  // Sheriff Cowboy Pig
    BlizzardSlam,   // Holiday Blizzard Pig
    DivineAscent,   // Celestial Angel Pig
    TidalBubble,    // Deep Sea Aqua Pig (new values go at the end: the int is sent over the network)
    HostileTakeover, // Big Boss Pig
    MinigunSuppression // War Pig
}

public partial class PigFighter : MonoBehaviour
{
    [Header("Fighter Identity")]
    public bool isAI = false;
    public string fighterName = "Player";
    public PigAbilityType abilityType = PigAbilityType.BellySlam;
    public int teamId = 0;
    public Transform modelVisual;

    public bool IsAlly(PigFighter other)
    {
        if (other == null || other == this) return true;
        return other.teamId == this.teamId;
    }

    [Header("Stats")]
    public float currentHP = 100f;
    public float maxHP = 100f;
    public bool isEliminated = false;
    public int kills = 0;

    [Header("Combat Cooldowns")]
    public float tackleCooldown = 0f;
    public float maxTackleCooldown = 0.9f;
    public float abilityCooldown = 0f;
    public float maxAbilityCooldown = 4.0f;
    public float secondaryAbilityCooldown = 0f;
    public float maxSecondaryAbilityCooldown = 6.5f;

    [Header("Movement & Physics")]
    public const float DEFAULT_BASE_MOVE_SPEED = 5.6f;
    public const float SPRINT_SPEED_MULTIPLIER = 1.75f; // 5.6 * 1.75 = 9.8 m/s sprint speed
    public const float GLIDE_SPEED_SCALE = 1.5f;        // glider horizontal speed multiplier (mapScale 0.9 island)
    public const float FREEFALL_SPEED = 22f;
    public const float FREEFALL_DIVE_SPEED = 32f;
    public const float FREEFALL_STEERING_SPEED = 7f;
    public const float FREEFALL_ACCELERATION = 24f;
    public const float GLIDER_DESCENT_SPEED = 7.8f;
    public const float GLIDER_AUTO_DEPLOY_HEIGHT = 35f;
    public const float GLIDER_RECLOSE_HEIGHT = 45f;
    public const float AI_GLIDER_MAX_DEPLOY_HEIGHT = 120f;
    private const float DROP_LANDING_DISTANCE = 0.65f;
    private const float DROP_MAX_DELTA_TIME = 0.05f;
    public const float MAX_STAMINA = 100f;
    public const float STAMINA_DRAIN_RATE = 21.5f;      // ~4.65s of continuous sprint from 100 -> 0 (14% slower than 25)
    public const float STAMINA_JUMP_COST = 8.0f;        // each ground / swim jump
    public const float STAMINA_AIR_JUMP_COST = 12.0f;   // the mid-air double jump (needs this much stamina to fire)
    public const float STAMINA_REGEN_RATE = 22.0f;      // ~4.5s to refill 0 -> 100 after delay
    public const float STAMINA_REGEN_DELAY = 1.25f;     // 1.25s delay after sprinting ends before regen starts
    public const float STAMINA_MIN_TO_START = 10.0f;    // Minimum stamina required to initiate sprint
    public const float STAMINA_EXHAUSTION_RECOVERY = 20.0f; // Must recover to 20% after hitting 0 before sprinting again

    public float moveSpeed = DEFAULT_BASE_MOVE_SPEED;
    public float agilityMultiplier = 1.0f;
    public float turnSpeed = 140f;
    public Vector3 externalVelocity = Vector3.zero;
    public float verticalVelocity = 0f;
    private bool isGrounded = true;
    public bool IsGrounded => isGrounded; // read by the crosshair's air spread

    // Swimming: all water is swimmable (only the world edge is out of bounds)
    public bool isSwimming = false;
    public const float SWIM_SPEED_MULTIPLIER = 0.6f;
    private const float SWIM_FLOAT_DEPTH = 0.95f;   // feet sit this far below the surface while floating, so the head stays above
    private float swimBobPhase = 0f;

    // Advanced Movement: Double Jump, Power Slide & Tactical Sprint
    public int airJumpsRemaining = 1;
    // Training mode (PigTraining): event counters for the step checks, and the target dummy flag
    [System.NonSerialized] public int trainJumpCount, trainDoubleJumpCount, trainSlideCount;
    [System.NonSerialized] public bool isTrainingDummy;
    public bool isSliding = false;
    private float slideTimer = 0f;
    private float slideCooldown = 0f;
    private Vector3 slideDirection = Vector3.forward;

    // Slide-jump momentum (Fortnite/Apex feel): slide speed carries through a jump and eases back to normal speed
    private const float SLIDE_DURATION = 0.5f;              // Maximum flat burst duration; only real downhills sustain it.
    private const float SLIDE_COOLDOWN = 0.95f;             // Seconds between slide starts.
    private const float SLIDE_START_SPEED_MULT = 1f;        // Keep actual entry speed: no free speed kick on flat ground.
    private const float SLIDE_START_SPRINT_CAP = 1f;     // Entry cap relative to this pig's sprint speed.
    private const float SLIDE_FLAT_FRICTION = 1.5f;         // Walk speeds/s: sprint (1.75 walk) reaches walk in about 0.5 s.
    private const float SLIDE_DOWNHILL_FRICTION = 2f;        // m/s² on genuine downhill slopes.
    private const float SLIDE_GRAVITY = 13f;                // m/s² along the slope, half the old downhill gravity.
    private const float SLIDE_UPHILL_MULT = 4f;             // Strong uphill braking; about 0.25–0.35 s at 6–10 degrees.
    private const float SLIDE_DOWNHILL_FULL_SIN = 0.208f;    // ~12 degrees reaches full downhill friction reduction.
    private const float SLIDE_SUSTAIN_MIN_SIN = 0.105f;      // Just over 6 degrees: gentler slopes cannot sustain sliding.
    private const float SLIDE_MAX_SPEED_MULT = 1.2f;        // Downhill cap relative to sprint speed, for every pig.
    private const float SLIDE_MIN_SPEED_RATIO = 1f;         // End at walking speed (relative to moveSpeed).
    private const float SLIDE_AGILITY_FRICTION_WEIGHT = 0.2f; // Small agility influence on braking, never on speed caps.
    private const float SLIDE_MAX_STICK_DROP = 1.2f;         // Cap on downhill ground stick, drop per meter.
    private const float SLIDE_AIR_END_TIME = 0.15f;          // airborne this long (off a ledge) ends the slide into air momentum
    private const float SLIDE_GROUND_PROBE = 1.4f;           // raycast length below the pig for the ground normal
    private const float SLIDE_MAX_GROUND_ANGLE_COS = 0.45f;  // ignore hits steeper than ~63 deg (walls)
    private float slideAirTimer = 0f;
    private float slideSlopeDrop = 0f;                       // ground drop per meter along the slide (+ = downhill), for the ground stick
    private bool slideStickThisFrame = false;                // the extra stick isn't a real landing (no land sound)
    private readonly RaycastHit[] slideGroundHits = new RaycastHit[8];
    private const float SLIDE_STEER_SPEED = 2.5f;            // WASD direction bias, clamped to the current slide speed
    private const float SLIDE_JUMP_BOOST = 1f;               // Multiplicative carry factor: preserve speed, never add a flat hop boost
    private const float SLIDE_JUMP_GRACE = 0.12f;            // jumping this soon after a slide ends still counts as a slide-jump
    private const float SLIDE_INPUT_BUFFER = 0.2f;           // a slide press this long before landing still starts a slide
    private const float SLIDE_MOMENTUM_MAX_MULT = 1.1f;      // Downhill carried speed cap relative to sprint speed
    private const float SLIDE_CHAIN_KEEP = 0.95f;            // fraction of carried speed a chained (landing) slide keeps
    private const float SLIDE_CHAIN_CAP_DECAY = 0.9f;        // Each further chain lowers the cap (never below sprint).
    private const float MOMENTUM_AIR_HOLD = 0.2f;            // full speed kept this long after a slide-jump
    private const float MOMENTUM_AIR_DECEL = 9f;             // m/s^2 easing toward air speed (~1.4 s from a slide-jump)
    private const float MOMENTUM_GROUND_DECEL = 16f;         // m/s^2 easing toward walk/sprint speed after landing
    private const float MOMENTUM_BRAKE_DECEL = 22f;          // m/s^2 while holding the opposite direction
    private const float MOMENTUM_AIR_STEER = 110f;           // deg/s the carried direction turns toward WASD in the air
    private const float MOMENTUM_GROUND_STEER = 540f;        // deg/s on the ground
    private const float MOMENTUM_BRAKE_DOT = -0.35f;         // input this far against the motion brakes instead of steering
    private bool momentumActive = false;
    private Vector3 carryVelocity = Vector3.zero;            // horizontal velocity carried while momentumActive
    private float momentumHoldTimer = 0f;
    private bool slideHopAirborne;
    private float slideHopSpeedCap;
    private float slideStartSpeed;
    private float slideCurrentSpeed = 0f;
    private float lastSlideEndTime = -10f;
    private float slideBufferTimer = 0f;
    private int slideChainCount = 0;

    private void ClearSlideMomentum()
    {
        momentumActive = false;
        carryVelocity = Vector3.zero;
        momentumHoldTimer = 0f;
        slideChainCount = 0;
        slideHopAirborne = false;
    }

    private float GetSlideSprintSpeed() => moveSpeed * SPRINT_SPEED_MULTIPLIER;

    private Vector3 GetSlideMotion(Vector3 inputDir)
    {
        // Steering changes direction, never adds speed on top of the slide.
        return Vector3.ClampMagnitude(slideDirection * slideCurrentSpeed + inputDir * SLIDE_STEER_SPEED, slideCurrentSpeed);
    }

    private float GetSlideMomentumCap(bool downhill)
    {
        return GetSlideSprintSpeed() * (downhill ? SLIDE_MOMENTUM_MAX_MULT : 1f);
    }

    private bool showSlideDebug;
    private GUIStyle slideDebugStyle;
    private const float SLIDE_DEBUG_WIDTH = 390f; // Diagnostics panel size in screen pixels.
    private const float SLIDE_DEBUG_HEIGHT = 148f; // Room for speed, slope and movement state.

    private void OnGUI()
    {
        PigUI.Apply();
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        if (!showSlideDebug || isAI || isNetworkRemote || PigGame.Instance == null || PigGame.Instance.playerFighter != this) return;
        if (slideDebugStyle == null)
        {
            slideDebugStyle = new GUIStyle(GUI.skin.box) { alignment = TextAnchor.UpperLeft, fontSize = 14 };
            slideDebugStyle.normal.textColor = Color.white;
        }
        Vector3 v = characterController != null && characterController.enabled ? characterController.velocity : Vector3.zero;
        v.y = 0f;
        Vector3 normal = SampleSlideGroundNormal();
        string state = isSliding ? "SLIDING" : momentumActive ? "CARRIED MOMENTUM" : isSprinting ? "SPRINTING" : "NORMAL";
        GUI.Box(new Rect(20f, PigUI.Height - SLIDE_DEBUG_HEIGHT - 20f, SLIDE_DEBUG_WIDTH, SLIDE_DEBUG_HEIGHT),
            $"SLIDE DEBUG [F8]\nHorizontal: {v.magnitude:F2} m/s\nSprint: {GetSlideSprintSpeed():F2} m/s\nSlide: {slideCurrentSpeed:F2} m/s\nGround slope: {Vector3.Angle(normal, Vector3.up):F1}°\nState: {state}", slideDebugStyle);
#endif
    }

    public bool isSprinting = false;
    public float stamina = MAX_STAMINA;
    public float maxStamina = MAX_STAMINA;
    public float staminaRegenDelayTimer = 0f;
    public bool isStaminaExhausted = false;

    /// <summary>Spends jump stamina and restarts the regen delay. Ground jumps always fire (so nobody gets stuck in a pit).</summary>
    private void SpendJumpStamina(float cost)
    {
        stamina = Mathf.Max(0f, stamina - cost);
        staminaRegenDelayTimer = STAMINA_REGEN_DELAY;
        if (stamina <= 0.01f) { stamina = 0f; isStaminaExhausted = true; }
    }
    private float lastWPressTime = -10f;
    private bool doubleTapSprintActive = false;

    // Tackle state
    public bool isTackling = false;
    public float tackleDamage = 16f;
    private float tackleTimer = 0f;

    // Melee combo (replaced the dash tackle): no lunge, 3 quick swings where the 3rd hits hardest.
    // isTackling / StartTackle keep their names because the network and AI already use them; they now mean "swinging".
    private const float MELEE_ACTIVE_TIME = 0.18f;      // hit window of each swing
    private const float MELEE_SWING_INTERVAL = 0.35f;   // time between swings 1 -> 2 -> 3
    private const float MELEE_FINISHER_RECOVERY = 0.7f; // pause after the 3rd swing
    private const float MELEE_COMBO_WINDOW = 0.75f;     // click again within this to continue the combo
    private const float MELEE_RANGE = 2.6f;
    private const float MELEE_ARC_ANGLE = 55f;
    private const float MELEE_LIGHT_DAMAGE_SCALE = 0.4f;   // x the pig's class melee (old tackle) damage
    private const float MELEE_FINISHER_DAMAGE_SCALE = 0.85f;
    private const float MELEE_LIGHT_KNOCKBACK = 3f;        // old tackle was 14
    private const float MELEE_FINISHER_KNOCKBACK = 8f;
    private int meleeComboStep = 0;
    private float meleeComboWindowTimer = 0f;
    private float meleeSwingDamage = 0f;
    private float meleeSwingForce = 0f;
    private HashSet<PigFighter> currentAttackHitTargets = new HashSet<PigFighter>();

    // Nitro Ram state
    public bool isNitroRamming = false;
    private float nitroTimer = 0f;
    private GameObject nitroBoostersObj;

    // Belly Slam state
    public bool isSlamming = false;
    private float slamTimer = 0f;

    // Divine Ascent & Winged Glide state
    public bool isDivineAscending = false;
    public bool isDivingSmite = false;
    private float divineTimer = 0f;
    private GameObject divineWingsObj;

    // Secondary / Defensive Ability State (Holy Shield [E] & Character Shields)
    public bool isHolyShieldActive = false;
    private float holyShieldTimer = 0f;
    private float holyShieldPulseTimer = 0f;
    private GameObject activeHolyShieldObj;

    // Secondary [E] ability state & status effects (shared by all pigs except Angel Pig's Holy Shield)
    public float slowTimer = 0f;            // Mud Wallow: movement slowed
    public float slowMultiplier = 1f;
    public float slipTimer = 0f;            // Oil Slick: spinning out, no control
    public float speedBoostTimer = 0f;      // Ult squad bonuses (e.g. Tsunami): faster movement
    public float speedBoostMultiplier = 1f;
    public float ultRootTimer = 0f;         // Rooted during an ult wind-up (e.g. Tsunami): no moving or attacking
    public float stunTimer = 0f;            // Stunned / frozen (Whiteout freeze, Derby wall crash): no moving or attacking
    private GameObject frozenIceVisual;
    public float whiteoutBlindTimer = 0f;   // Local player inside an enemy Whiteout: screen goes white
    public float vulnerableTimer = 0f;      // Jack-o'-Barrage squad bonus: takes extra damage from that team
    [System.NonSerialized] public float nextBurnTickTime = 0f;
    [System.NonSerialized] public float nextWhiteoutTickTime = 0f;
    public int vulnerableToTeamId = int.MinValue;

    // Ult state replicated on every machine through PR_Ability 200+type
    public float untouchableTimer = 0f;     // Boss: Untouchable
    private GameObject untouchableAuraVisual;
    public float derbyTimer = 0f;           // Hotrod: Demolition Derby
    private GameObject derbyKitVisual;
    private float derbyFireSpawnTimer = 0f;
    private readonly Dictionary<PigFighter, float> derbyRamCooldowns = new Dictionary<PigFighter, float>();
    public float barrageTimer = 0f;         // Pumpkin: Jack-o'-Barrage firing window

    // Hood riding (Demolition Derby squad bonus)
    [System.NonSerialized] public PigFighter ridingVehicle;     // local: the Hotrod we're riding
    [System.NonSerialized] public bool isRidingVehicle = false; // replicated via position sync
    [System.NonSerialized] public PigFighter nearestRideableCar; // local player: [F] prompt
    [System.NonSerialized] public float hoodBoardProgress = 0f;

    /// <summary>True while this pig's facing is driven by its ult (Derby steering / riding), not by the camera.</summary>
    public bool OverridesCameraYaw => derbyTimer > 0f || ridingVehicle != null;

    public float GetTackleKnockbackMultiplier()
    {
        return untouchableTimer > 0f ? PigUltimateSettings.Get().untouchable.tackleKnockbackMultiplier : 1f;
    }
    private float slipImmunityTimer = 0f;
    public float invulnerableTimer = 0f;    // Phantom Phase / Dodge Roll: ignores all damage
    public float phaseTimer = 0f;           // Phantom Phase: ghostly & passes through pigs
    public float reconRevealTimer = 0f;     // Recon Pulse: nearby enemies shown on HUD & minimap
    public float reconMarkTimer = 0f;       // Marked by an enemy's Recon Pulse: +15% damage taken, "scanned" warning
    public int reconMarkedByTeam = -1;      // team of the pig whose pulse marked this one
    private float dodgeTimer = 0f;
    private Vector3 dodgeDirection = Vector3.forward;
    private float riptideTimer = 0f;
    private Vector3 riptideDirection = Vector3.forward;
    private readonly HashSet<PigFighter> riptideHitTargets = new HashSet<PigFighter>();
    private float phaseFlickerTimer = 0f;
    private bool phaseCollisionsIgnored = false;

    // Agent 67 [Z] Satellite Strike state (numbers live in PigUltimateSettings)
    public bool isSatelliteTargeting = false;
    public float satelliteTargetingTimer = 0f;
    public float satelliteMarkTimer = 0f;      // > 0: enemies near this pig are marked for it and its teammates
    private int satelliteConfirmFrame = -1;
    private GameObject satelliteAimMarker;
    private Vector3 satelliteAimPoint;

    // Heaven's Halo: one lethal hit is survived while this is active (set on every machine when the ult is replicated)
    public int lethalSaveCharges = 0;
    public float lethalSaveTimer = 0f;

    /// <summary>Damage-taken multiplier from active ultimates (Heaven's Halo; later ults plug in here).</summary>
    private float GetUltimateDamageTakenMultiplier()
    {
        float mult = HeavensHaloZone.GetDamageTakenMultiplier(this);
        mult *= WhiteoutDome.GetDamageTakenMultiplier(this);

        // War Pig Siege Mode squad bonus: close behind a sieged teammate
        if (IsShelteredBySiege()) mult *= 1f - Mathf.Clamp01(PigUltimateSettings.Get().siegeMode.squadDamageReduction);

        var unt = PigUltimateSettings.Get().untouchable;
        if (untouchableTimer > 0f)
        {
            mult *= 1f - Mathf.Clamp01(unt.damageReduction);
        }
        else if (PigGame.Instance != null)
        {
            // Squad bonus: standing near a teammate Boss who is Untouchable
            var all = PigGame.Instance.allFighters;
            for (int i = 0; i < all.Count; i++)
            {
                PigFighter b = all[i];
                if (b == null || b == this || b.isEliminated || b.untouchableTimer <= 0f || !IsAlly(b)) continue;
                if (Vector3.Distance(b.transform.position, transform.position) <= unt.squadAuraRadius)
                {
                    mult *= 1f - Mathf.Clamp01(unt.squadDamageReduction);
                    break;
                }
            }
        }
        return mult;
    }

    public const float DODGE_DURATION = 0.42f;
    public const float DODGE_INVULN_SECONDS = 0.4f;   // rebalance: only the first 0.4s of the roll is invulnerable
    public const float RIPTIDE_DURATION = 0.45f;
    public const float RECON_DURATION = 5f;
    public const float RECON_RANGE = 45f;   // rebalance: 40 -> 30, bigger map: 30 -> 45
    public const float RECON_MARK_DAMAGE_BONUS = 0.15f;   // marked pigs take +15% damage from anyone

    // Classic Pig Ultimate State (Angry Pig Transformation [Z] — 8s duration, 60s passive charge + faster on damage & kills)
    public const int ULT_REQUIRED_KILLS = 5;
    public const float ULT_CHARGE_SECONDS = 60.0f;
    public const float ULT_DURATION = 8.0f;              // rebalance: capped to the 6-8s ult window
    public const float ANGRY_PIG_BONUS_HP = 75f;          // rebalance: +75 HP instead of a flat 200 HP
    public const float ANGRY_PIG_DAMAGE_MULTIPLIER = 1.4f; // rebalance: +40% damage instead of double
    public float ultCharge = 0f; // 0 to 100%
    public int ultKillsCharge = 0;
    public bool isUltimateActive = false;
    public float ultimateTimer = 0f;
    private float preUltimateMaxHP = 0f;
    private GameObject angryPigVisualObj;
    private Transform originalModelVisual;
    private Vector3 originalModelBaseLocalPos;
    private Quaternion originalModelBaseLocalRot;
    private Vector3 originalModelBaseLocalScale;
    private bool hasSavedOriginalModelPose = false;

    // Loot Chest Interaction State (Hold [F] to Open)
    public PigLootChest nearestUnopenedChest;
    public PigLootChest activeOpeningChest;
    public float chestOpenProgress = 0f;

    [Header("Multiplayer Replication")]
    public bool isNetworkRemote = false;
    public ushort networkUserIndex = 0;
    public Vector3 netTargetPos = Vector3.zero;
    public Quaternion netTargetRot = Quaternion.identity;
    private const float REMOTE_TURN_RATE = 30f;   // 1/s, replica yaw follow speed
    public float lookPitch = 16f;
    public float netTargetPitch = 16f;
    public string lastAttackerName = "";
    public PigKillCause lastDamageCause = PigKillCause.Unknown;
    public PigFighter lastAttacker;

    [Header("Battle Bus & Skydiving")]
    public bool isBattleBusPassenger = false;
    public bool isSkydiving = false; // Entire bus drop: both freefall and gliding.
    public bool isGliding = false;   // false + isSkydiving means freefall; both false means landed.
    private int busDropStartFrame = -1;
    private float dropStuckTimer = 0f;
    private float aiGliderDeployHeight;
    public float spawnDropGraceTimer = 18.0f;
    public GameObject activeGliderObj;

    // Walk animation
    private Vector3 modelBaseLocalPos;
    private Quaternion modelBaseLocalRot;
    private Vector3 modelBaseLocalScale;
    private float walkAnimTime = 0f;
    private bool walkAnimBaseSet = false;
    private float waddleTime = 0f;

    // Car vehicle animation & suspension
    private float currentCarPitch = 0f;
    private float currentCarRoll = 0f;
    private float tireSmokeTimer = 0f;

    // AI steering & island POI roaming
    private PigFighter currentAiTarget;
    private float aiThinkTimer = 0f;
    private float aiWanderAngle = 0f;
    private Vector3 aiRoamTarget = Vector3.zero;
    private bool hasAiRoamTarget = false;
    private readonly Vector3[] aiBridgePath = new Vector3[2];   // near end, far end of a bridge the bot is crossing
    private int aiBridgeStep = -1;
    private float aiBridgeTimer = 0f;
    private float aiRoamTimer = 0f;
    private float aiStrafeSign = 1f;

    // AI building routes (doors, rooms and ramps of enterable buildings), bush hiding and lost-target search
    private readonly List<Vector3> aiNavPath = new List<Vector3>();
    private int aiNavIndex = 0;
    private bool aiNavFirstLegOutside = false;   // first leg walks up to a door from outside (normal obstacle avoidance)
    private bool aiNavIsVisit = false;           // route ends in a room the bot came to look around
    private float aiNavRepathTimer = 0f;
    private float aiNavStuckTimer = 0f;
    private float aiNavBestDist = float.MaxValue;
    private float aiNavLingerTimer = 0f;
    private PigBuildingNav aiNavPendingBuilding;
    private int aiNavPendingRoom = -1;
    private PigBush aiHideBush;
    private float aiHideTimer = 0f;
    private PigFighter aiLastTarget;
    private Vector3 aiLastSeenTargetPos;
    private float aiInvestigateTimer = 0f;
    private float aiLastHurtTime = -99f;

    // Bot skill (PigBotSkill rolls it at spawn on the host; -1 = not rolled yet) and the F10 overlay state
    [System.NonSerialized] public float aiSkill = -1f;
    [System.NonSerialized] public PigBotProfile aiProfile;
    [System.NonSerialized] public PigBotState aiState = PigBotState.Roaming;
    private float aiReactionTimer = 0f;          // a newly seen target isn't attacked until this runs out
    private string aiDebugLabel;
    private PigBotState aiDebugLabelState = (PigBotState)(-1);

    /// <summary>Overlay text; rebuilt only when the shown state changes, so it doesn't allocate every frame.</summary>
    public string GetAiDebugLabel()
    {
        PigBotState shown = channelSlot != 0 ? PigBotState.Healing : activeOpeningChest != null ? PigBotState.Looting : aiState;
        if (aiDebugLabel == null || shown != aiDebugLabelState)
        {
            aiDebugLabelState = shown;
            aiDebugLabel = $"{PigBotSkill.TierName(aiSkill)} {aiSkill:F2} (eff {aiProfile.skill:F2})\n{shown}";
        }
        return aiDebugLabel;
    }

    // Visual Flash on Hit
    private float damageFlashTimer = 0f;
    private Renderer[] modelRenderers;
    private Collider myCollider;
    [HideInInspector] public CharacterController characterController;

    private void Start()
    {
        characterController = GetComponent<CharacterController>();
        myCollider = characterController != null ? (Collider)characterController : GetComponent<Collider>();
        if (modelVisual != null && !walkAnimBaseSet)
        {
            modelBaseLocalPos = modelVisual.localPosition;
            modelBaseLocalRot = modelVisual.localRotation;
            modelBaseLocalScale = modelVisual.localScale;
            walkAnimBaseSet = true;
        }
        modelRenderers = GetComponentsInChildren<Renderer>();

        aiWanderAngle = UnityEngine.Random.Range(0f, 100f);
        aiStrafeSign = UnityEngine.Random.value > 0.5f ? 1f : -1f;
        PickNewAiRoamWaypoint();
        ApplyClassBalanceStats();
    }

    // ======================== COMPETITIVE REBALANCE: 300-POINT STAT BUDGET ========================
    // Every pig's four ratings (0-100) add up to exactly 300. These ratings are the single source of truth: the Locker
    // stat bars read them, and ApplyClassBalanceStats() converts them into real gameplay numbers below.
    public struct PigStatRatings
    {
        public float speed, ramForce, agility, durability;
        public PigStatRatings(float speed, float ramForce, float agility, float durability)
        { this.speed = speed; this.ramForce = ramForce; this.agility = agility; this.durability = durability; }
        public float Total => speed + ramForce + agility + durability;
    }

    public static PigStatRatings GetStatRatings(PigAbilityType type)
    {
        switch (type)
        {                                                                 // Speed  Ram  Agility  Durability
            case PigAbilityType.BellySlam:       return new PigStatRatings(60f,   85f,  60f,     95f);  // Classic Shaded: Tank / sustain
            case PigAbilityType.HostileTakeover: return new PigStatRatings(58f,   90f,  54f,     98f);  // Big Boss: Tank / anchor
            case PigAbilityType.BlizzardSlam:    return new PigStatRatings(65f,   78f,  65f,     92f);  // Holiday Blizzard: Zone control
            case PigAbilityType.TidalBubble:     return new PigStatRatings(70f,   82f,  70f,     78f);  // Deep Sea Aqua: Knockback bruiser
            case PigAbilityType.AppleRocket:     return new PigStatRatings(75f,   75f,  75f,     75f);  // Agent 67: Ranged / recon
            case PigAbilityType.PumpkinBomb:     return new PigStatRatings(78f,   70f,  82f,     70f);  // Spooky Pumpkin: Burst
            case PigAbilityType.DivineAscent:    return new PigStatRatings(80f,   55f,  95f,     70f);  // Celestial Angel: Support
            case PigAbilityType.WildWestLasso:   return new PigStatRatings(82f,   62f,  88f,     68f);  // Sheriff Cowboy: Pick / duelist
            case PigAbilityType.NitroRam:        return new PigStatRatings(100f,  72f,  76f,     52f);  // Hotrod Car: Mobility / engage
            case PigAbilityType.MinigunSuppression: return new PigStatRatings(66f, 78f,  62f,     94f);  // War Pig: Suppression / juggernaut
            default:                             return new PigStatRatings(75f,   75f,  75f,     75f);
        }
    }

    /// <summary>
    /// Converts ratings into gameplay stats. The formulas are fitted to the old hand-tuned values, so a rating means the
    /// same thing it did before the rebalance (e.g. Speed 100 = 6.8 m/s, Durability 98 = 140 HP).
    /// </summary>
    private void ApplyStatRatings(PigStatRatings r)
    {
        moveSpeed = 2.2f + 0.046f * r.speed;                          // 58 -> 4.9 m/s, 75 -> 5.65, 100 -> 6.8
        maxHP = Mathf.Round((20f + 1.22f * r.durability) / 5f) * 5f;  // 52 -> 85 HP, 75 -> 110, 98 -> 140
        agilityMultiplier = 1f + (r.agility - 75f) * 0.0072f;         // 52 -> 0.83x, 75 -> 1.0x, 95 -> 1.14x
        turnSpeed = 140f + (r.agility - 75f) * 0.7f;                  // 52 -> 124 deg/s, 95 -> 154 deg/s
        tackleDamage = 15f + (r.ramForce - 75f) * 0.25f;              // 55 -> 10 DMG, 75 -> 15, 90 -> 18.75
    }

    public void ApplyClassBalanceStats()
    {
        // Per-class cooldowns live in PigAbilityStats (shared with the Locker / Codex text)
        maxAbilityCooldown = PigAbilityStats.PrimaryCooldown(abilityType);
        maxSecondaryAbilityCooldown = PigAbilityStats.SecondaryCooldown(abilityType);
        ApplyStatRatings(GetStatRatings(abilityType));
        currentHP = maxHP;

        baseClassMoveSpeed = moveSpeed;
        baseClassTackleDamage = tackleDamage;
        baseClassTackleCooldown = maxTackleCooldown;
        baseClassAbilityCooldown = maxAbilityCooldown;
        hasBaseClassStats = true;
        if (PigLiveUpdater.Instance != null) ApplyLiveTuning(PigLiveUpdater.Instance.currentConfig);
    }

    // Class stats before live-patch tuning multipliers are applied
    private bool hasBaseClassStats = false;
    private float baseClassMoveSpeed = DEFAULT_BASE_MOVE_SPEED;
    private float baseClassTackleDamage = 16f;
    private float baseClassTackleCooldown = 0.9f;
    private float baseClassAbilityCooldown = 4.0f;
    private float liveJumpMultiplier = 1f;
    private float liveGravityMultiplier = 1f;

    /// <summary>Applies live-patch tuning multipliers on top of this fighter's class stats (never replacing them).</summary>
    public void ApplyLiveTuning(PigLivePatchConfig cfg)
    {
        if (cfg == null || !hasBaseClassStats) return;
        moveSpeed = baseClassMoveSpeed * Mathf.Clamp(cfg.moveSpeedMultiplier, 0.5f, 2.5f);
        tackleDamage = baseClassTackleDamage * Mathf.Clamp(cfg.tackleDamageMultiplier, 0.25f, 3.0f);
        maxTackleCooldown = baseClassTackleCooldown * Mathf.Clamp(cfg.tackleCooldownMultiplier, 0.2f, 3.0f);
        maxAbilityCooldown = baseClassAbilityCooldown * Mathf.Clamp(cfg.abilityCooldownMultiplier, 0.2f, 3.0f);
        liveJumpMultiplier = Mathf.Clamp(cfg.jumpForceMultiplier, 0.5f, 2.0f);
        liveGravityMultiplier = Mathf.Clamp(cfg.gravityMultiplier, 0.5f, 2.0f);
    }

    /// <summary>
    /// Pigs that have a [Z] Ultimate. To give another pig an ult: add it here, add a case in ActivateUltimateAbility(),
    /// a name in GetUltimateDisplayName(), and its numbers in PigUltimateSettings.
    /// </summary>
    public bool HasUltimate
    {
        get
        {
            switch (abilityType)
            {
                case PigAbilityType.BellySlam:
                case PigAbilityType.AppleRocket:
                case PigAbilityType.DivineAscent:
                case PigAbilityType.TidalBubble:
                case PigAbilityType.HostileTakeover:
                case PigAbilityType.NitroRam:
                case PigAbilityType.BlizzardSlam:
                case PigAbilityType.WildWestLasso:
                case PigAbilityType.PumpkinBomb:
                case PigAbilityType.MinigunSuppression:
                    return true;
                default:
                    return false;
            }
        }
    }

    /// <summary>True while an ult is in progress (charging is paused): Angry Pig mode, or Satellite Strike aiming.</summary>
    public bool IsUltimateInProgress => isUltimateActive || isSatelliteTargeting || untouchableTimer > 0f || derbyTimer > 0f || barrageTimer > 0f || siegeTimer > 0f;

    /// <summary>Seconds left on a self-buff ult (for the HUD meter), or 0.</summary>
    public float GetActiveUltimateTimeRemaining()
    {
        if (untouchableTimer > 0f) return untouchableTimer;
        if (derbyTimer > 0f) return derbyTimer;
        if (barrageTimer > 0f) return barrageTimer;
        if (siegeTimer > 0f) return siegeTimer;
        return 0f;
    }

    public static string GetUltimateDisplayName(PigAbilityType type)
    {
        switch (type)
        {
            case PigAbilityType.BellySlam:   return "ANGRY PIG ULT";
            case PigAbilityType.AppleRocket: return PigUltimateSettings.Get().satelliteStrike.displayName;
            case PigAbilityType.DivineAscent: return PigUltimateSettings.Get().heavensHalo.displayName;
            case PigAbilityType.TidalBubble:  return PigUltimateSettings.Get().tsunami.displayName;
            case PigAbilityType.HostileTakeover: return PigUltimateSettings.Get().untouchable.displayName;
            case PigAbilityType.NitroRam:     return PigUltimateSettings.Get().demolitionDerby.displayName;
            case PigAbilityType.BlizzardSlam: return PigUltimateSettings.Get().whiteout.displayName;
            case PigAbilityType.WildWestLasso: return PigUltimateSettings.Get().showdown.displayName;
            case PigAbilityType.PumpkinBomb:  return PigUltimateSettings.Get().jackOBarrage.displayName;
            case PigAbilityType.MinigunSuppression: return PigUltimateSettings.Get().siegeMode.displayName;
            default:                         return "ULTIMATE";
        }
    }

    public void AddUltimateCharge(float percentAmount)
    {
        if (!HasUltimate || IsUltimateInProgress || isEliminated) return;
        ultCharge = Mathf.Clamp(ultCharge + percentAmount, 0f, 100f);
        ultKillsCharge = Mathf.FloorToInt((ultCharge / 100f) * ULT_REQUIRED_KILLS);
    }

    private void PickNewAiRoamWaypoint()
    {
        BlitzIslandGenerator island = BlitzIslandGenerator.Instance;
        float s = island != null ? island.mapScale : 0.45f;     // map spread (POI centers)
        float ps = island != null ? island.propScale : 0.45f;   // town size (scatter around a POI center)
        Vector2[] poiCenters = island != null ? island.PoiCentersUnscaled : new Vector2[]
        {
            new Vector2(-240f, 60f), new Vector2(210f, -240f), new Vector2(-95f, 220f), new Vector2(65f, 250f),
            new Vector2(115f, -150f), new Vector2(-70f, -180f), new Vector2(120f, 60f)
        };

        aiNavPendingBuilding = null;
        Vector3 visitDoor = Vector3.zero;
        if (UnityEngine.Random.value < 0.68f)
        {
            Vector2 chosenPoi = poiCenters[UnityEngine.Random.Range(0, poiCenters.Length)] * s + UnityEngine.Random.insideUnitCircle * (24f * ps);
            aiRoamTarget = new Vector3(chosenPoi.x, 0f, chosenPoi.y);

            // About half the time, go into one of the town's buildings and look around a room
            PigBuildingNav building = (island != null && UnityEngine.Random.value < 0.45f) ? island.PickBuildingNear(aiRoamTarget, 110f * ps) : null;
            if (building != null && building.rooms.Count > 0 && building.exits.Count > 0)
            {
                int door = building.NearestExit(transform.position);
                visitDoor = building.nodes[door];
                aiRoamTarget = new Vector3(visitDoor.x, 0f, visitDoor.z);
                aiNavPendingBuilding = building;
                aiNavPendingRoom = building.rooms[UnityEngine.Random.Range(0, building.rooms.Count)];
            }
        }
        else
        {
            // Random spot on the island (a few tries to avoid picking somewhere out at sea)
            Vector2 rnd = Vector2.zero;
            for (int attempt = 0; attempt < 6; attempt++)
            {
                rnd = UnityEngine.Random.insideUnitCircle * (PigGame.GetPlayableArenaRadius() * 0.75f);
                if (island == null || !island.IsOverOpenOcean(new Vector3(rnd.x, 0f, rnd.y))) break;
            }
            aiRoamTarget = new Vector3(rnd.x, 0f, rnd.y);
        }

        // Always keep AI roam waypoints inside the current/next Storm Safe Zone!
        if (PigGame.Instance != null)
        {
            aiRoamTarget = PigGame.Instance.ClampPointInsideSafeZone(aiRoamTarget, 6f);
        }

        hasAiRoamTarget = true;
        // Long enough to actually get there on the big island (walking ~5 m/s), so bots travel between POIs
        float roamDist = new Vector2(aiRoamTarget.x - transform.position.x, aiRoamTarget.z - transform.position.z).magnitude;
        aiRoamTimer = Mathf.Clamp(roamDist / 4.5f, 6f, 90f) + UnityEngine.Random.Range(0f, 6f);
        if (aiNavPendingBuilding != null)
        {
            // The storm moved the waypoint off the building's door: skip the visit
            if (new Vector2(aiRoamTarget.x - visitDoor.x, aiRoamTarget.z - visitDoor.z).sqrMagnitude > 1f) aiNavPendingBuilding = null;
            else aiRoamTimer = Mathf.Max(aiRoamTimer, 35f);   // long enough to walk there
        }
    }

    private static readonly RaycastHit[] sharedRaycastHits = new RaycastHit[16];
    private static int s_AimRayMask = -1;
    private static readonly RaycastHit[] sharedSphereCastHits = new RaycastHit[12];
    private float aiObstacleCheckTimer = 0f;
    private bool cachedObstacleAhead = false;

    public static float GetGroundHeight(Vector3 pos, Collider ignoreCollider = null, float castHeight = 2.5f, float maxDropDistance = 80f)
    {
        float rayDist = Mathf.Max(60f, castHeight + maxDropDistance);
        int hitCount = Physics.RaycastNonAlloc(pos + Vector3.up * castHeight, Vector3.down, sharedRaycastHits, rayDist, ~LayerMask.GetMask("Ignore Raycast"));
        // NonAlloc results are unordered. A full buffer may omit the terrain beneath a crowd.
        RaycastHit[] hits = hitCount == sharedRaycastHits.Length
            ? Physics.RaycastAll(pos + Vector3.up * castHeight, Vector3.down, rayDist,
                ~LayerMask.GetMask("Ignore Raycast"), QueryTriggerInteraction.Ignore)
            : sharedRaycastHits;
        if (hits != sharedRaycastHits) hitCount = hits.Length;
        float bestGroundY = -999f;
        for (int i = 0; i < hitCount; i++)
        {
            RaycastHit h = hits[i];
            if (h.collider == null || h.collider.isTrigger) continue;
            if (ignoreCollider != null && (h.collider == ignoreCollider || h.collider.transform.IsChildOf(ignoreCollider.transform))) continue;
            if (h.collider.GetComponentInParent<PigFighter>() != null) continue;
            // Rocks have solid MeshColliders/SphereColliders and can be stood on cleanly
            if (h.collider.GetComponentInParent<BattleBusController>() != null) continue;
            bool isTree = false;
            for (Transform t = h.collider.transform; t != null; t = t.parent)
            {
                if (t.name == "Trees" || t.name.StartsWith("Tree_")) { isTree = true; break; }
            }
            if (isTree) continue;

            if (h.point.y > bestGroundY && h.point.y <= pos.y + castHeight - 0.02f)
            {
                bestGroundY = h.point.y;
            }
        }
        return bestGroundY;
    }

    public float GetCurrentGroundHeight()
    {
        return GetGroundHeight(transform.position, myCollider, 2.5f);
    }

    private void Update()
    {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        if (!isAI && !isNetworkRemote && !PigKeybinds.IsKeyBoundToAnyAction(KeyCode.F8) && PigKeybinds.WasKeyCodePressedThisFrame(KeyCode.F8)) showSlideDebug = !showSlideDebug;
        if (!isAI && !isNetworkRemote && !PigKeybinds.IsKeyBoundToAnyAction(KeyCode.F10) && PigKeybinds.WasKeyCodePressedThisFrame(KeyCode.F10)) PigBotDebugOverlay.Toggle();
#endif
        if (Time.deltaTime <= 0f || (PigGame.Instance != null && PigGame.Instance.IsOfflinePaused)) return; // Offline pause freezes simulation, including inventory channels.
        TickInventory();
        UpdateDefenseFx();
        if (isBattleBusPassenger)
        {
            isTackling = false;
            isNitroRamming = false;
            isSlamming = false;
            isSliding = false;
            return;
        }
        if (isEliminated) return;

        // If this pig is controlled by a remote player across the network
        if (isNetworkRemote)
        {
            UpdateNetworkRemote();
            return;
        }

        // Downed (Duos/Squads): crawl, bleed out, wait for a revive
        if (isDowned)
        {
            UpdateDownedLocal();
            return;
        }

        // Riding on a teammate Hotrod's hood (Demolition Derby squad bonus)
        if (ridingVehicle != null)
        {
            UpdateRidingLocal();
            return;
        }

        if (spawnDropGraceTimer > 0f)
        {
            spawnDropGraceTimer -= Mathf.Min(Time.deltaTime, 0.05f);
        }

        UpdateSwimState();

        // Check Ring-out (falling out of the world OR swimming past the world edge)
        bool inDeepOceanWater = !isSkydiving && !isDivineAscending &&
            BlitzIslandGenerator.Instance != null &&
            BlitzIslandGenerator.Instance.IsDeepOceanOutOfBounds(transform.position) &&
            transform.position.y <= 0.35f;

        if ((transform.position.y < -4.0f && !(BlitzIslandGenerator.Instance != null && BlitzIslandGenerator.Instance.IsInsideUndertide(transform.position))) || inDeepOceanWater)
        {
            // Rescue any fighter during initial Battle Bus drop / lag-freeze recovery so nobody ever dies from a load freeze!
            if (isSkydiving || spawnDropGraceTimer > 0f)
            {
                Vector2 horiz = new Vector2(transform.position.x, transform.position.z);
                float safeR = PigGame.GetPlayableArenaRadius() * 0.58f;
                if (horiz.magnitude > safeR || (BlitzIslandGenerator.Instance != null && BlitzIslandGenerator.Instance.IsDeepOceanOutOfBounds(transform.position)))
                {
                    horiz = horiz.sqrMagnitude > 0.01f ? horiz.normalized * (safeR * 0.75f) : Vector2.zero;
                }
                float safeY = (BlitzIslandGenerator.Instance != null)
                    ? Mathf.Max(2.2f, BlitzIslandGenerator.Instance.GetWorldHeight(horiz.x, horiz.y))
                    : 2.5f;
                // Include roofs and water at the rescue point before completing the drop.
                Vector3 rescueProbe = new Vector3(horiz.x, Mathf.Max(200f, safeY + 100f), horiz.y);
                float rescueSurfaceY = GetDropSurfaceHeight(rescueProbe);
                if (rescueSurfaceY > -800f) safeY = rescueSurfaceY;
                if (characterController != null) characterController.enabled = false;
                transform.position = new Vector3(horiz.x, safeY + 0.35f, horiz.y);
                if (characterController != null) characterController.enabled = true;
                verticalVelocity = 0f;
                externalVelocity = Vector3.zero;
                if (isSkydiving) LandFromSkydiving(safeY);
                return;
            }

            lastDamageCause = PigKillCause.Fall;
            EliminatePig();
            return;
        }

        // Tick Cooldowns
        if (tackleCooldown > 0f) tackleCooldown -= Time.deltaTime;
        if (meleeComboWindowTimer > 0f) meleeComboWindowTimer -= Time.deltaTime;
        if (abilityCooldown > 0f) abilityCooldown -= Time.deltaTime;
        if (secondaryAbilityCooldown > 0f) secondaryAbilityCooldown -= Time.deltaTime;
        if (slideCooldown > 0f) slideCooldown -= Time.deltaTime;
        UpdateAngelTeamHeal(Time.deltaTime, true);

        // Tick Active Secondary / Holy Shield State
        if (isHolyShieldActive)
        {
            UpdateHolyShieldState();
        }
        UpdateSecondaryStatusEffects(Time.deltaTime);
        TickGuard(Time.deltaTime);

        // Tick Active Classic Pig Ultimate (Angry Pig 30s Timer) or passive 60-second Ultimate charge
        if (isUltimateActive)
        {
            UpdateUltimateState();
        }
        else if (!isSkydiving && HasUltimate)
        {
            AddUltimateCharge((100f / Mathf.Max(1f, PigUltimateSettings.Get().charge.passiveChargeSeconds)) * Time.deltaTime);
        }

        // Agent 67 Satellite Strike aiming (reads its own confirm input; tackle is suppressed while aiming)
        if (isSatelliteTargeting)
        {
            UpdateSatelliteTargeting(Time.deltaTime);
        }

        // Tick Damage Flash
        if (damageFlashTimer > 0f)
        {
            damageFlashTimer -= Time.deltaTime;
            if (damageFlashTimer <= 0f) ResetRendererColor();
        }

        // Store base pose on first frame
        if (modelVisual != null && !walkAnimBaseSet)
        {
            modelBaseLocalPos = modelVisual.localPosition;
            modelBaseLocalRot = modelVisual.localRotation;
            modelBaseLocalScale = modelVisual.localScale;
            walkAnimBaseSet = true;
        }

        // Movement Inputs
        float move = 0f;
        float strafe = 0f;
        float turn = 0f;
        bool jump = false;
        bool slidePressed = false;
        bool sprintHeld = false;
        bool attackTackle = false;
        bool useAbility = false;
        bool useSecondaryAbility = false;
        bool useUltimateAbility = false;

        if (isSkydiving)
        {
            CancelChestOpenHold();
            nearestUnopenedChest = null;
            ClearSlideMomentum();
            if (!isAI)
                HandlePlayerInput(out move, out strafe, out turn, out jump, out slidePressed, out sprintHeld, out attackTackle, out useAbility, out useSecondaryAbility, out useUltimateAbility);
            else
            {
                long aiCpuStart = PigBotSkill.CpuBegin();
                HandleAiBehavior(out move, out strafe, out turn, out jump, out attackTackle, out useAbility);
                PigBotSkill.CpuEnd(aiCpuStart);
            }

            if (Mathf.Abs(turn) > 0.01f)
            {
                transform.Rotate(Vector3.up * turn * turnSpeed * Mathf.Min(Time.deltaTime, DROP_MAX_DELTA_TIME));
            }

            // The bus-jump press must not also deploy on the same frame (Update order varies).
            if (!isAI && jump && Time.frameCount > busDropStartFrame)
            {
                if (!isGliding) DeployGlider();
                else if (GetDropHeight() > GLIDER_RECLOSE_HEIGHT) CloseGlider();
            }
            UpdateSkydivingState(move, strafe);
            return;
        }

        // Update proximity & Hold [F] to Open Chest interaction before reading tackle input
        if (!isAI && !isNetworkRemote)
        {
            UpdateChestInteraction();
        }

        // Handle Active Action States
        if (isSlamming)
        {
            UpdateBellySlamTimer();
        }

        if (isDivineAscending)
        {
            UpdateDivineAscent(move, strafe);
        }

        if (isSliding)
        {
            // Burst timer only; slope physics and ending the slide happen in the movement step (UpdateSlidePhysics)
            if (slideTimer > 0f) slideTimer -= Time.deltaTime;
            if (abilityType == PigAbilityType.NitroRam && UnityEngine.Random.value < 0.35f)
            {
                CreateTireSmoke(transform.position - slideDirection * 0.6f);
            }
        }

        if (isNitroRamming)
        {
            UpdateNitroRamState();
        }
        else if (isTackling)
        {
            UpdateTackleState();
        }

        if (!isNitroRamming && !isTackling)
        {
            if (!isAI)
            {
                HandlePlayerInput(out move, out strafe, out turn, out jump, out slidePressed, out sprintHeld, out attackTackle, out useAbility, out useSecondaryAbility, out useUltimateAbility);
            }
            else if (isTrainingDummy)
            {
                turn = PigTraining.DummyTurn(this);   // stands still and faces the trainee; PigTraining fires its shots
            }
            else
            {
                long aiCpuStart = PigBotSkill.CpuBegin();
                HandleAiBehavior(out move, out strafe, out turn, out jump, out attackTackle, out useAbility);
                if (CanActivateUltimate() && AiUltimateMomentIsGood() && ShouldAiUseUltimate())
                {
                    useUltimateAbility = true;
                    OnAiUltimateUsed();
                }
                ApplyAiDodge(ref move, ref strafe, ref jump);
                AiUpdateBlock(ref move, ref strafe, ref attackTackle, ref useAbility);
                if (abilityType == PigAbilityType.MinigunSuppression) AiUpdateWarPig();
                PigBotSkill.CpuEnd(aiCpuStart);
            }

            // Hold [Block] (default V): halves damage, walk only. Releasing it lets you act on the same frame.
            UpdateBlockState(isAI ? aiWantsBlock : PigKeybinds.IsPressed(PigBindAction.Block));
            if (isBlocking)
            {
                jump = false; slidePressed = false; sprintHeld = false; doubleTapSprintActive = false;
                attackTackle = false; useAbility = false; useSecondaryAbility = false; useUltimateAbility = false;
                slideBufferTimer = 0f; aiWantsSlide = false;
            }
            // War Pig minigun spinning / firing: walk only, nothing else (Q itself is read in UpdateMinigun).
            // Swarm Rockets launching / steering: walk only, no other actions (Siege Mode: planted).
            if (IsSwarmCommitted || siegeTimer > 0f) { jump = false; }
            if (minigunState != 0 || IsSwarmCommitted || siegeTimer > 0f)
            {
                slidePressed = false; sprintHeld = false; doubleTapSprintActive = false;
                attackTackle = false; useAbility = false; useSecondaryAbility = false; useUltimateAbility = false;
                slideBufferTimer = 0f; aiWantsSlide = false;
            }

            HandleInventoryActions(ref attackTackle, ref useAbility, ref useSecondaryAbility, ref useUltimateAbility);

            // Spinning out on an Oil Slick (or rooted in an ult wind-up): no steering, attacks or abilities until it wears off
            if (slipTimer > 0f || ultRootTimer > 0f || stunTimer > 0f || derbyTimer > 0f)
            {
                move = 0f; strafe = 0f; turn = 0f; jump = false; slidePressed = false; sprintHeld = false;
                attackTackle = false; useAbility = false; useSecondaryAbility = false; useUltimateAbility = false;
            }

            // Swimming: no tackles, slides or sprinting in the water (abilities still work)
            if (isSwimming)
            {
                attackTackle = false; slidePressed = false; sprintHeld = false;
            }

            if (useUltimateAbility && CanActivateUltimate())
            {
                isSliding = false;
                ActivateUltimateAbility();
            }

            if (isDivineAscending && (attackTackle || jump || useAbility))
            {
                StartDivineDiveSmite();
            }
            else
            {
                if (attackTackle && tackleCooldown <= 0f)
                {
                    isSliding = false;
                    StartTackle();
                }

                if (useAbility && abilityCooldown <= 0f)
                {
                    isSliding = false;
                    ActivateSignatureAbility();
                }

                if (useSecondaryAbility && secondaryAbilityCooldown <= 0f)
                {
                    isSliding = false;
                    ActivateSecondaryAbility();
                }
            }
        }

        if (!isAI && PigGame.Instance != null && PigGame.Instance.isPaused)
        {
            move = strafe = turn = 0f;
            jump = slidePressed = sprintHeld = attackTackle = useAbility = useSecondaryAbility = useUltimateAbility = false;
            doubleTapSprintActive = false;
            isSliding = false;
            slideBufferTimer = 0f;
            ClearSlideMomentum();
        }

        AdvanceItemChannel();

        // Turn rotation
        if (!isNitroRamming && Mathf.Abs(turn) > 0.01f)
        {
            transform.Rotate(Vector3.up * turn * turnSpeed * Time.deltaTime);
        }

        // Demolition Derby: wide-radius steering toward the camera (player) or target (bot), plus ram hits
        if (derbyTimer > 0f && stunTimer <= 0f)
        {
            UpdateDerbyDrivingLocal(Time.deltaTime);
        }

        // Calculate Horizontal Motion & Complex Movement (Sprint, Slide, Air Control)
        Vector3 inputDir = (transform.forward * move) + (transform.right * strafe);
        if (inputDir.sqrMagnitude > 1.0f) inputDir.Normalize();

        bool grounded = (characterController != null) ? characterController.isGrounded : isGrounded;
        if (grounded) slideHopAirborne = false;

        // Power Slide trigger ([Left Ctrl] or [C] while moving on ground). A press just before landing is buffered.
        if (slidePressed && !grounded) slideBufferTimer = SLIDE_INPUT_BUFFER;
        else if (slideBufferTimer > 0f) slideBufferTimer -= Time.deltaTime;
        bool hasSlideDir = inputDir.sqrMagnitude > 0.1f || (momentumActive && carryVelocity.sqrMagnitude > 1f);
        bool aiSlide = isAI && aiWantsSlide;
        aiWantsSlide = false;
        if ((isAI ? aiSlide : (slidePressed || slideBufferTimer > 0f)) && grounded && !isSliding && slideCooldown <= 0f && hasSlideDir)
        {
            isSliding = true;
            trainSlideCount++;
            slideTimer = SLIDE_DURATION;
            slideCooldown = SLIDE_COOLDOWN;
            slideBufferTimer = 0f;
            slideDirection = inputDir.sqrMagnitude > 0.1f ? inputDir.normalized : carryVelocity.normalized;
            float sprintSpeed = GetSlideSprintSpeed();
            Vector3 entryVelocity = characterController != null && characterController.enabled
                ? characterController.velocity : slideDirection * animHorizSpeed;
            entryVelocity.y = 0f;
            slideStartSpeed = Mathf.Min(entryVelocity.magnitude * SLIDE_START_SPEED_MULT, sprintSpeed * SLIDE_START_SPRINT_CAP);
            if (momentumActive)
            {
                // A landing chain can retain speed, but cannot manufacture a fresh burst.
                slideChainCount++;
                float cap = Mathf.Max(sprintSpeed, sprintSpeed * SLIDE_MOMENTUM_MAX_MULT * Mathf.Pow(SLIDE_CHAIN_CAP_DECAY, slideChainCount - 1));
                slideStartSpeed = Mathf.Min(slideStartSpeed, carryVelocity.magnitude * SLIDE_CHAIN_KEEP, cap);
            }
            else slideChainCount = 0;
            momentumActive = false;
            slideCurrentSpeed = slideStartSpeed;
            slideAirTimer = 0f;
            slideSlopeDrop = 0f;
            PlayPopAnimation(0.68f, 1.28f);
            SoundManager.PlaySlide(transform.position, this);
        }
        if (grounded && !isSliding && !momentumActive) slideChainCount = 0;

        if (IsUsingItem) { sprintHeld = false; doubleTapSprintActive = false; isSliding = false; }

        // Tactical Sprint management ([Left Shift] or Double-Tap W), gated behind Stamina (0-100) with post-sprint regen delay
        bool wantsSprint = (sprintHeld || doubleTapSprintActive) && move > 0.1f && !isSliding && !isSwimming;
        if (!wantsSprint && move <= 0.05f) doubleTapSprintActive = false;

        bool canSprintWithStamina = !isStaminaExhausted && (isSprinting ? (stamina > 0f) : (stamina >= STAMINA_MIN_TO_START));
        if (wantsSprint && canSprintWithStamina)
        {
            isSprinting = true;
            staminaRegenDelayTimer = STAMINA_REGEN_DELAY;
            stamina = Mathf.Max(0f, stamina - STAMINA_DRAIN_RATE * Time.deltaTime);
            if (stamina <= 0.01f)
            {
                stamina = 0f;
                isSprinting = false;
                doubleTapSprintActive = false;
                isStaminaExhausted = true;
            }
        }
        else
        {
            isSprinting = false;
            if (!sprintHeld) doubleTapSprintActive = false;

            if (staminaRegenDelayTimer > 0f)
            {
                staminaRegenDelayTimer = Mathf.Max(0f, staminaRegenDelayTimer - Time.deltaTime);
            }
            else if (stamina < maxStamina)
            {
                stamina = Mathf.Min(maxStamina, stamina + STAMINA_REGEN_RATE * Time.deltaTime);
                if (isStaminaExhausted && stamina >= STAMINA_EXHAUSTION_RECOVERY)
                {
                    isStaminaExhausted = false;
                }
            }
        }

        Vector3 horizMotion = Vector3.zero;

        // Abilities, stuns and swimming own the motion: drop any carried slide momentum
        if (stunTimer > 0f || derbyTimer > 0f || isNitroRamming || dodgeTimer > 0f || riptideTimer > 0f || isSwimming)
            ClearSlideMomentum();

        if (stunTimer > 0f)
        {
            horizMotion = Vector3.zero; // stunned / frozen in place (knockback still applies below)
        }
        else if (derbyTimer > 0f)
        {
            horizMotion = transform.forward * PigUltimateSettings.Get().demolitionDerby.driveSpeed;
        }
        else if (isNitroRamming)
        {
            horizMotion = transform.forward * PigAbilityStats.NitroSpeed;
        }
        else if (dodgeTimer > 0f)
        {
            horizMotion = dodgeDirection * 17f;
        }
        else if (riptideTimer > 0f)
        {
            horizMotion = riptideDirection * 21f;
        }
        else if (siegeTimer > 0f)
        {
            horizMotion = Vector3.zero;   // War Pig Siege Mode: planted (turning and aiming still work)
        }
        else if (isSliding)
        {
            UpdateSlidePhysics(grounded);
            horizMotion = GetSlideMotion(inputDir);
        }
        else
        {
            float activeSpeed = isSprinting ? (moveSpeed * SPRINT_SPEED_MULTIPLIER) : moveSpeed;
            // Only normal local walking is slowed by aim; ability motion and replicated actors are untouched.
            if (!isSprinting && !isSwimming && RobloxCameraController.Local != null)
                activeSpeed *= RobloxCameraController.Local.GetWalkSpeedMultiplier(this);
            if (isSwimming) activeSpeed = moveSpeed * SWIM_SPEED_MULTIPLIER;
            if (slowTimer > 0f) activeSpeed *= slowMultiplier;
            if (speedBoostTimer > 0f) activeSpeed *= speedBoostMultiplier;
            if (untouchableTimer > 0f) activeSpeed *= 1f + PigUltimateSettings.Get().untouchable.moveSpeedBonus; // Big Boss ult: +20% move speed
            if (!grounded && !isSwimming) activeSpeed *= (1.08f * agilityMultiplier); // Responsive air strafing scaled by agility
            if (IsUsingItem) activeSpeed *= PigInventorySettings.ChannelMoveMultiplier;
            if (isBlocking) activeSpeed *= PigBlockSettings.BlockMoveSpeedMultiplier;
            if (minigunState != 0) activeSpeed *= PigWarPigSettings.MinigunMoveMultiplier;
            horizMotion = inputDir * activeSpeed;
            if (momentumActive) horizMotion = ApplySlideMomentum(inputDir, horizMotion, grounded);
            // Normal agility air-control must not re-add speed once slide carry has decayed.
            if (slideHopAirborne && !grounded) horizMotion = Vector3.ClampMagnitude(horizMotion, slideHopSpeedCap);
        }

        // External Knockback Physics
        if (externalVelocity.sqrMagnitude > 0.01f)
        {
            horizMotion += new Vector3(externalVelocity.x, 0f, externalVelocity.z);
            verticalVelocity += externalVelocity.y;
            externalVelocity.y = 0f;
            externalVelocity = Vector3.Lerp(externalVelocity, Vector3.zero, Time.deltaTime * 6.5f);
        }

        // Vertical Gravity, Slopes, Single Jump, Slide-Jump & Double Jump!
        slideStickThisFrame = false;
        if (isSlamming)
        {
            // Belly slam downward velocity is managed in UpdateBellySlamTimer
        }
        else if (isSwimming)
        {
            airJumpsRemaining = 1;

            // Jump out of the water, or climb out automatically when swimming into a low bank
            bool climbOut = false;
            if (!jump && BlitzIslandGenerator.Instance != null && horizMotion.sqrMagnitude > 0.5f)
            {
                Vector3 ahead = transform.position + new Vector3(horizMotion.x, 0f, horizMotion.z).normalized * 1.1f;
                float aheadGround = BlitzIslandGenerator.Instance.GetWorldHeight(ahead.x, ahead.z);
                float stepUp = characterController != null ? characterController.stepOffset : 0.45f;
                climbOut = aheadGround > transform.position.y + stepUp && aheadGround < BlitzIslandGenerator.WATER_SURFACE_Y + 1.1f;
            }

            if (jump || climbOut)
            {
                if (jump) SpendJumpStamina(STAMINA_JUMP_COST);
                isSwimming = false;
                verticalVelocity = 9.6f * Mathf.Lerp(1f, agilityMultiplier, 0.55f) * liveJumpMultiplier;
                PlayPopAnimation(1.20f, 0.85f);
                SoundManager.PlayJump(transform.position, this);
            }
            else if (verticalVelocity > 4f)
            {
                isSwimming = false; // knocked up out of the water: fall back in under normal gravity
            }
            else
            {
                // Float at the surface with a gentle bob
                float floatY = BlitzIslandGenerator.WATER_SURFACE_Y - SWIM_FLOAT_DEPTH + Mathf.Sin(Time.time * 2.2f + swimBobPhase) * 0.05f;
                verticalVelocity = Mathf.Lerp(verticalVelocity, (floatY - transform.position.y) * 6f, Time.deltaTime * 10f);
            }
            isGrounded = isSwimming; // counts as grounded for the paddling animation
        }
        else if (grounded)
        {
            airJumpsRemaining = 1;

            if (jump)
            {
                bool justLeftSlide = momentumActive && Time.time - lastSlideEndTime <= SLIDE_JUMP_GRACE;
                if (isSliding || justLeftSlide)
                {
                    // High-momentum Slide-Jump: the slide speed (plus a small boost) carries into the air
                    Vector3 slideVel = isSliding ? GetSlideMotion(inputDir) : carryVelocity;
                    slideVel.y = 0f;
                    Vector3 jumpNormal = SampleSlideGroundNormal();
                    Vector3 jumpDir = slideVel.sqrMagnitude > 0f ? slideVel.normalized : slideDirection;
                    bool downhillJump = Vector3.Dot(jumpNormal, jumpDir) >= SLIDE_SUSTAIN_MIN_SIN;
                    float cap = GetSlideMomentumCap(downhillJump);
                    slideHopAirborne = true;
                    slideHopSpeedCap = cap;
                    float carried = Mathf.Min(slideVel.magnitude * SLIDE_JUMP_BOOST, cap);
                    isSliding = false;
                    momentumActive = carried > 0.1f;
                    carryVelocity = slideVel.sqrMagnitude > 0.0001f ? slideVel.normalized * carried : Vector3.zero;
                    momentumHoldTimer = MOMENTUM_AIR_HOLD;
                    slideFlipTimer = SLIDE_FLIP_DURATION;
                    verticalVelocity = 11.2f * Mathf.Lerp(1f, agilityMultiplier, 0.55f) * liveJumpMultiplier;
                    PlayPopAnimation(1.32f, 0.78f);
                }
                else
                {
                    verticalVelocity = 9.6f * Mathf.Lerp(1f, agilityMultiplier, 0.55f) * liveJumpMultiplier;
                    PlayPopAnimation(1.20f, 0.85f);
                }
                isGrounded = false;
                SpendJumpStamina(STAMINA_JUMP_COST);
                trainJumpCount++;
                SoundManager.PlayJump(transform.position, this);
            }
            else
            {
                // Firm downward stick to prevent floating off descending ramps
                verticalVelocity = -4.0f;
                // Fast downhill slides need a stronger stick or they'd launch off the slope
                if (isSliding && slideSlopeDrop > 0f)
                {
                    verticalVelocity -= slideCurrentSpeed * Mathf.Min(slideSlopeDrop, SLIDE_MAX_STICK_DROP);
                    slideStickThisFrame = true;
                }
                isGrounded = true;
            }
        }
        else
        {
            // Mid-Air Double Jump / Air Flip Boost!
            if (jump && airJumpsRemaining > 0 && !isDivineAscending && !isStaminaExhausted && stamina >= STAMINA_AIR_JUMP_COST)
            {
                SpendJumpStamina(STAMINA_AIR_JUMP_COST);
                airJumpsRemaining--;
                trainDoubleJumpCount++;
                verticalVelocity = 9.4f * Mathf.Lerp(1f, agilityMultiplier, 0.6f) * liveJumpMultiplier;
                Vector3 airBoostDir = inputDir.sqrMagnitude > 0.05f ? inputDir.normalized : transform.forward;
                externalVelocity += airBoostDir * (5.2f * agilityMultiplier);
                PlayPopAnimation(1.30f, 0.75f);
                CreateShockwaveVisual(transform.position, 1.35f, new Color(0.3f, 0.9f, 1.0f, 0.65f));
                SoundManager.PlayJump(transform.position, this);
            }

            verticalVelocity -= 26f * liveGravityMultiplier * Time.deltaTime;
            isGrounded = false;
        }

        // Continuous swept movement via CharacterController (never clips through walls, ramps, or floors!)
        if(BlitzIslandGenerator.Instance!=null && (BlitzIslandGenerator.Instance.TryCloudWaterfallLift(transform.position,out Vector3 current) || BlitzIslandGenerator.Instance.TryUndertideLift(transform.position,out current)))
        {
            verticalVelocity=current.y;horizMotion+=new Vector3(current.x,0,current.z);isSwimming=false;
        }
        Vector3 totalDelta = (horizMotion + Vector3.up * verticalVelocity) * Time.deltaTime;
        CollisionFlags flags = CollisionFlags.None;

        if (characterController != null && characterController.enabled)
        {
            flags = characterController.Move(totalDelta);
        }
        else
        {
            transform.position += totalDelta;
        }

        // Ground Contact & Landing Resolution
        if ((flags & CollisionFlags.Below) != 0)
        {
            if (verticalVelocity < -6.5f && !slideStickThisFrame)
            {
                SoundManager.PlayLand(transform.position, this);
            }
            verticalVelocity = -2.0f;
            isGrounded = true;
            airJumpsRemaining = 1;

            if (isSlamming)
            {
                isSlamming = false;
                TriggerBellySlamImpact();
            }

            if (isDivineAscending || isDivingSmite)
            {
                TriggerDivineSmite();
            }
        }

        // Anti-stuck terrain floor safety check (only on island land/shallow lake, NEVER deep ocean floor!)
        float terrainY = (BlitzIslandGenerator.Instance != null)
            ? BlitzIslandGenerator.Instance.GetWorldHeight(transform.position.x, transform.position.z)
            : GetCurrentGroundHeight();
        // Undertide shore: the terrain under the collar is cut away, so snap back onto the collar's surface, not the buried
        // slope. A wider margin there because the collar mesh is interpolated between the sampled heights.
        float floorSnapMargin = 0.35f;
        if (BlitzIslandGenerator.Instance != null &&
            BlitzIslandGenerator.Instance.TryGetUndertideShoreHeight(transform.position.x, transform.position.z, out float shoreY))
        {
            terrainY = shoreY;
            floorSnapMargin = 1.0f;
        }

        if (terrainY > -2.5f && transform.position.y < terrainY - floorSnapMargin)
        {
            if (characterController != null) characterController.enabled = false;
            transform.position = new Vector3(transform.position.x, terrainY + 0.15f, transform.position.z);
            if (characterController != null) characterController.enabled = true;
            if (verticalVelocity < 0f) verticalVelocity = 0f;
            isGrounded = true;
            airJumpsRemaining = 1;
        }

        // Obstacle & Wall Impact Resolution
        if ((flags & CollisionFlags.Sides) != 0)
        {
            // Demolition Derby: crashing into a wall stuns Hotrod (the derby continues afterwards)
            if (derbyTimer > 0f && stunTimer <= 0f && CheckObstacleInDirection(transform.forward, 1.6f))
            {
                SoundManager.PlayTackleHit(transform.position, this);
                stunTimer = PigUltimateSettings.Get().demolitionDerby.wallStunSeconds;
                externalVelocity = -transform.forward * 5f + Vector3.up * 2f;
                PigAbilityVisuals.CreateHighQualityExplosion(transform.position + transform.forward * 1.2f + Vector3.up * 0.6f, 1.4f, new Color(1f, 0.6f, 0.2f), false);
            }

            if (isNitroRamming)
            {
                SoundManager.PlayTackleHit(transform.position, this);
                EndNitroRam();
                externalVelocity = -transform.forward * 4.5f + Vector3.up * 2f;
            }
        }

        // Visual animations
        animHorizSpeed = new Vector2(horizMotion.x, horizMotion.z).magnitude;
        bool isMoving = (horizMotion.sqrMagnitude > 0.1f) && isGrounded;
        float animMove = Mathf.Abs(move) > 0.01f ? move : (Mathf.Abs(strafe) > 0.01f ? 1f : 0f);
        float animTurn = Mathf.Abs(turn) > 0.01f ? turn : strafe;
        ApplyMovementAnimation(isMoving, animMove, animTurn);
        ApplyDodgeRollVisual();
    }

    /// <summary>
    /// Carried slide momentum: keeps the carried speed, turning it toward WASD at a limited rate and easing it down to
    /// targetSpeed (normal walk/sprint/air speed). Hands back to normal control once it gets there.
    /// </summary>
    private Vector3 ApplySlideMomentum(Vector3 inputDir, Vector3 normalMotion, bool grounded)
    {
        float dt = Time.deltaTime;
        float cap = GetSlideMomentumCap(true);
        if (grounded)
        {
            Vector3 n = SampleSlideGroundNormal();
            Vector3 d = carryVelocity.sqrMagnitude > 0f ? carryVelocity.normalized : slideDirection;
            if (Vector3.Dot(n, d) < SLIDE_SUSTAIN_MIN_SIN) cap = GetSlideMomentumCap(false);
        }
        normalMotion = Vector3.ClampMagnitude(normalMotion, GetSlideSprintSpeed());
        float targetSpeed = normalMotion.magnitude;
        float speed = Mathf.Min(carryVelocity.magnitude, cap);
        if (speed <= targetSpeed + 0.05f || speed < 0.1f)
        {
            momentumActive = false;
            return normalMotion;
        }

        Vector3 dir = carryVelocity / speed;
        float decel = grounded ? MOMENTUM_GROUND_DECEL : MOMENTUM_AIR_DECEL;
        if (inputDir.sqrMagnitude > 0.01f)
        {
            Vector3 wish = inputDir.normalized;
            if (Vector3.Dot(wish, dir) < MOMENTUM_BRAKE_DOT)
                decel = Mathf.Max(decel, MOMENTUM_BRAKE_DECEL);   // pulling back: slow down, don't spin around
            else
                dir = Vector3.RotateTowards(dir, wish, (grounded ? MOMENTUM_GROUND_STEER : MOMENTUM_AIR_STEER) * Mathf.Deg2Rad * dt, 0f);
        }

        if (momentumHoldTimer > 0f && !grounded) momentumHoldTimer -= dt;
        else speed -= decel * dt;

        speed = Mathf.Max(speed, targetSpeed);
        carryVelocity = dir * speed;
        if (speed <= targetSpeed + 0.05f) momentumActive = false;
        return carryVelocity;
    }

    /// <summary>Ground normal under the pig from a short downward raycast (works on terrain, roofs and ramps). Up if nothing usable.</summary>
    private Vector3 SampleSlideGroundNormal()
    {
        Vector3 origin = transform.position + Vector3.up * 0.5f;
        int n = Physics.RaycastNonAlloc(origin, Vector3.down, slideGroundHits, 0.5f + SLIDE_GROUND_PROBE, ~(1 << 2), QueryTriggerInteraction.Ignore);
        float best = float.MaxValue;
        Vector3 normal = Vector3.up;
        for (int i = 0; i < n; i++)
        {
            RaycastHit h = slideGroundHits[i];
            if (h.distance >= best || h.normal.y < SLIDE_MAX_GROUND_ANGLE_COS) continue;
            if (h.collider.transform.IsChildOf(transform) || h.collider.GetComponentInParent<PigFighter>() != null) continue;
            best = h.distance;
            normal = h.normal;
        }
        return normal;
    }

    /// <summary>
    /// Slide speed from slope + friction. Downhill speeds up (gravity along the slope), flat bleeds speed like the old
    /// fixed slide, uphill kills it fast. Ends the slide (handing off to momentum) when it runs out.
    /// </summary>
    private void UpdateSlidePhysics(bool grounded)
    {
        float dt = Time.deltaTime;
        float sprintSpeed = GetSlideSprintSpeed();
        float flatFriction = SLIDE_FLAT_FRICTION * moveSpeed * Mathf.Lerp(1f, agilityMultiplier, SLIDE_AGILITY_FRICTION_WEIGHT);
        float sinAlong = 0f;
        slideSlopeDrop = 0f;

        if (grounded)
        {
            slideAirTimer = 0f;
            Vector3 n = SampleSlideGroundNormal();
            Vector3 d = slideDirection;
            d.y = 0f;
            if (d.sqrMagnitude > 0.0001f && n.y > 0.01f)
            {
                d.Normalize();
                // Height lost per meter travelled along d on this plane (+ = downhill)
                slideSlopeDrop = (n.x * d.x + n.z * d.z) / n.y;
                sinAlong = slideSlopeDrop / Mathf.Sqrt(1f + slideSlopeDrop * slideSlopeDrop);
            }

            float accel;
            if (sinAlong >= 0f)
            {
                float slopeBlend = Mathf.InverseLerp(SLIDE_SUSTAIN_MIN_SIN, SLIDE_DOWNHILL_FULL_SIN, sinAlong);
                float friction = Mathf.Lerp(flatFriction, SLIDE_DOWNHILL_FRICTION, slopeBlend);
                accel = SLIDE_GRAVITY * sinAlong - friction;
            }
            else
            {
                accel = SLIDE_GRAVITY * sinAlong * SLIDE_UPHILL_MULT - flatFriction;
            }
            slideCurrentSpeed = Mathf.Clamp(slideCurrentSpeed + accel * dt, 0f, sprintSpeed * SLIDE_MAX_SPEED_MULT);
        }
        else
        {
            slideAirTimer += dt;
        }

        bool held = !isAI && !isNetworkRemote && (PigKeybinds.IsPressed(PigBindAction.Slide) ||
            (PigKeybinds.GetKey(PigBindAction.Slide) == KeyCode.C && !PigKeybinds.IsKeyBoundToAnyAction(KeyCode.LeftControl) && PigKeybinds.IsKeyCodePressed(KeyCode.LeftControl)));
        bool burstOver = slideTimer <= 0f;
        bool sustain = held && grounded && sinAlong >= SLIDE_SUSTAIN_MIN_SIN;

        bool end = slideCurrentSpeed <= moveSpeed * SLIDE_MIN_SPEED_RATIO || (burstOver && !sustain) || slideAirTimer > SLIDE_AIR_END_TIME;
        if (!end) return;

        // Hand off to carried momentum so the pig eases to walk/air speed instead of stopping dead
        isSliding = false;
        slideSlopeDrop = 0f;
        momentumActive = true;
        carryVelocity = slideDirection * Mathf.Min(Mathf.Max(0f, slideCurrentSpeed), GetSlideMomentumCap(sinAlong >= SLIDE_SUSTAIN_MIN_SIN));
        momentumHoldTimer = 0f;
        lastSlideEndTime = Time.time;
    }

    private void UpdateNetworkRemote()
    {
        // Ensure remote fighter is visible if it already left the Battle Bus
        if (!isBattleBusPassenger && modelVisual != null && !modelVisual.gameObject.activeSelf)
        {
            modelVisual.gameObject.SetActive(true);
        }

        // Smoothly interpolate position, yaw rotation, and lookPitch (so spectating a remote player shows their exact view!)
        if (netTargetPos != Vector3.zero)
        {
            transform.position = Vector3.Lerp(transform.position, netTargetPos, Time.deltaTime * 18f);
            // Faster than position so the facing keeps up with flick turns (was 18/s); frame-rate independent
            transform.rotation = Quaternion.Slerp(transform.rotation, netTargetRot, 1f - Mathf.Exp(-REMOTE_TURN_RATE * Time.deltaTime));
        }
        lookPitch = Mathf.Lerp(lookPitch, netTargetPitch, Time.deltaTime * 14f);

        // Tick damage flash
        if (damageFlashTimer > 0f)
        {
            damageFlashTimer -= Time.deltaTime;
            if (damageFlashTimer <= 0f) ResetRendererColor();
        }

        // Tick remote ability timers so Car Pig NitroRam, Angel Pig DivineAscent, and Classic Pig Ultimate end cleanly on remote clients
        if (isNitroRamming)
        {
            nitroTimer -= Time.deltaTime;
            if (nitroTimer <= 0f)
            {
                EndNitroRam();
            }
        }

        if (isDivineAscending)
        {
            divineTimer -= Time.deltaTime;
            if (divineTimer <= 0f)
            {
                isDivineAscending = false;
                isDivingSmite = false;
                if (divineWingsObj != null)
                {
                    Destroy(divineWingsObj);
                    divineWingsObj = null;
                }
            }
        }

        if (isUltimateActive)
        {
            UpdateUltimateState();
        }

        // Replicated [E] effects: invulnerability windows, phasing visuals and timers expire on every machine
        UpdateSecondaryStatusEffects(Time.deltaTime);

        // Expire replicated shields (visual + damage reduction); the owner's machine handles the damage pulses
        if (isHolyShieldActive)
        {
            holyShieldTimer -= Time.deltaTime;
            if (activeHolyShieldObj != null && abilityType != PigAbilityType.DivineAscent)
            {
                activeHolyShieldObj.transform.Rotate(0f, 55f * Time.deltaTime, 0f, Space.Self);
            }
            UpdateAngelAuraVisual();
            if (holyShieldTimer <= 0f)
            {
                EndHolyShield();
            }
        }
        // Remote pigs: their own machine applies the heal; here we only show the sparkle
        UpdateAngelTeamHeal(Time.deltaTime, false);

        // Replicated belly slams never touch down locally, so clear the flag after the slam window
        if (isSlamming)
        {
            slamTimer -= Time.deltaTime;
            if (slamTimer <= -0.5f) isSlamming = false;
        }

        // Store base pose on first frame
        if (modelVisual != null && !walkAnimBaseSet)
        {
            modelBaseLocalPos = modelVisual.localPosition;
            modelBaseLocalRot = modelVisual.localRotation;
            modelBaseLocalScale = modelVisual.localScale;
            walkAnimBaseSet = true;
        }

        // Remote car pigs skip the shared pose below: still ease their block shield arc in / out
        if (abilityType == PigAbilityType.NitroRam) UpdateBlockPoseWeight(Time.deltaTime);

        // Animate walk waddle if moving & always restore scale so remote pigs never stay stretched or squished
        Vector3 disp = netTargetPos - transform.position;
        disp.y = 0f;
        UpdateRemoteMotionEstimate();
        if (modelVisual != null && walkAnimBaseSet && abilityType != PigAbilityType.NitroRam && !isSkydiving && !isDowned)
        {
            // Same procedural walk / sprint / slide / flip as the local pig, driven by the replicated flags
            if (netSlidingPrev && !netSliding) remoteFlipCheckTimer = REMOTE_FLIP_DETECT_TIME;
            netSlidingPrev = netSliding;
            if (remoteFlipCheckTimer > 0f)
            {
                remoteFlipCheckTimer -= Time.deltaTime;
                if (remoteVerticalSpeed > REMOTE_FLIP_RISE_SPEED) { slideFlipTimer = SLIDE_FLIP_DURATION; remoteFlipCheckTimer = 0f; }
            }
            ApplyPigLocomotionPose(disp.magnitude > 0.05f, netSprinting, netSliding,
                Mathf.Abs(remoteVerticalSpeed) < REMOTE_GROUNDED_MAX_VY, remoteHorizSpeed, false);
        }
        else if (modelVisual != null && walkAnimBaseSet)
        {
            if (disp.magnitude > 0.05f)
            {
                walkAnimTime += Time.deltaTime * 14f;
                float roll = Mathf.Sin(walkAnimTime) * 6f;
                float bounce = Mathf.Abs(Mathf.Sin(walkAnimTime * 2f)) * 0.12f;
                modelVisual.localPosition = modelBaseLocalPos + new Vector3(0f, bounce, 0f);
                modelVisual.localRotation = modelBaseLocalRot * Quaternion.Euler(0f, 0f, roll);
            }
            else
            {
                modelVisual.localPosition = Vector3.Lerp(modelVisual.localPosition, modelBaseLocalPos, Time.deltaTime * 10f);
                modelVisual.localRotation = Quaternion.Slerp(modelVisual.localRotation, modelBaseLocalRot, Time.deltaTime * 10f);
            }

            Vector3 targetRemoteScale = isNitroRamming
                ? Vector3.Scale(modelBaseLocalScale, new Vector3(1.28f, 0.72f, 1.28f))
                : modelBaseLocalScale;
            modelVisual.localScale = Vector3.Lerp(modelVisual.localScale, targetRemoteScale, Time.deltaTime * 10f);
        }

        // Replicated downed pose (the owner's machine decides bleed-out)
        if (isDowned)
        {
            bleedOutTimer -= Time.deltaTime;
            ApplyDownedPose();
        }

        // Only the owner decides landing. Interpolation and incidental contacts cannot end a remote drop.
        if (isSkydiving)
        {
            if (isGliding) DeployGlider();
            else if (activeGliderObj != null) activeGliderObj.SetActive(false);
            ApplyDropPose(0f, Mathf.Min(Time.deltaTime, DROP_MAX_DELTA_TIME));
        }
        else if (activeGliderObj != null)
        {
            ForceCleanupGlider();
        }
    }

    private bool CheckObstacleInDirection(Vector3 direction, float distance)
    {
        int hitCount = Physics.SphereCastNonAlloc(
            transform.position + Vector3.up * 0.8f,
            0.45f,
            direction.normalized,
            sharedRaycastHits,
            distance,
            ~LayerMask.GetMask("Ignore Raycast"),
            QueryTriggerInteraction.Ignore);

        for (int i = 0; i < hitCount; i++)
        {
            RaycastHit h = sharedRaycastHits[i];
            if (h.collider == null || h.collider.isTrigger) continue;
            if (myCollider != null && (h.collider == myCollider || h.collider.transform.IsChildOf(transform))) continue;
            if (h.collider.GetComponentInParent<PigFighter>() != null) continue;
            return true;
        }
        return false;
    }

    // ======================== INPUT HANDLING (CUSTOMIZABLE KEYBINDS) ========================

    private void HandlePlayerInput(out float move, out float strafe, out float turn, out bool jump, out bool slidePressed, out bool sprintHeld, out bool attackTackle, out bool useAbility, out bool useSecondaryAbility, out bool useUltimateAbility)
    {
        move = 0f;
        strafe = 0f;
        turn = 0f;
        jump = false;
        slidePressed = false;
        sprintHeld = false;
        attackTackle = false;
        useAbility = false;
        useSecondaryAbility = false;
        useUltimateAbility = false;

        if (isBattleBusPassenger) return;
        if (PigGame.Instance != null && (PigGame.Instance.isPaused || PigGame.Instance.isSpectating)) return;

        if (PigKeybinds.IsPressed(PigBindAction.MoveForward))  move += 1f;
        if (PigKeybinds.IsPressed(PigBindAction.MoveBackward)) move -= 1f;
        if (PigKeybinds.IsPressed(PigBindAction.MoveLeft))     strafe -= 1f;
        if (PigKeybinds.IsPressed(PigBindAction.MoveRight))    strafe += 1f;

        bool forwardPressedThisFrame = PigKeybinds.WasPressedThisFrame(PigBindAction.MoveForward);
        jump = PigKeybinds.WasPressedThisFrame(PigBindAction.Jump);
        slidePressed = PigKeybinds.WasPressedThisFrame(PigBindAction.Slide);
        sprintHeld = PigKeybinds.IsPressed(PigBindAction.Sprint); // Default: LeftShift!
        if (PigTouchControls.TouchMode)
        {
            Vector2 stick = PigTouchControls.MoveVector;
            if (stick.sqrMagnitude > 0.0001f) { move = stick.y; strafe = stick.x; }
            sprintHeld |= PigTouchControls.SprintHeld;
        }

        // Melee is Left Click / V. Interact (default F) handles chests, revives and cars; if melee shares the
        // Interact key, interacting wins when something is in range.
        bool interactInRange = (nearestUnopenedChest != null && !nearestUnopenedChest.isOpened) || nearestDownedAlly != null || nearestRideableCar != null;
        attackTackle = PigKeybinds.WasPressedThisFrame(PigBindAction.Tackle);
        if (attackTackle && interactInRange && PigKeybinds.WasPressedThisFrame(PigBindAction.Interact) && PigKeybinds.GetKey(PigBindAction.Tackle) == PigKeybinds.GetKey(PigBindAction.Interact)) attackTackle = false;

        useAbility = PigKeybinds.WasPressedThisFrame(PigBindAction.AbilityPrimary); // Default: Q
        useSecondaryAbility = PigKeybinds.WasPressedThisFrame(PigBindAction.AbilitySecondary); // Default: E
        useUltimateAbility = PigKeybinds.WasPressedThisFrame(PigBindAction.AbilityUltimate); // Default: Z

        // While aiming Satellite Strike (and on the frame the drop is confirmed), Left-Click / Z belong to the strike:
        // a left-click must never also swing a melee attack, and Z must not re-trigger the ult.
        if (isSatelliteTargeting || satelliteConfirmFrame == Time.frameCount)
        {
            if (attackTackle && PigKeybinds.WasKeyCodePressedThisFrame(PigKeybinds.ConfirmAimKey)) attackTackle = false;
            useUltimateAbility = false;
        }

        if (forwardPressedThisFrame)
        {
            if (Time.time - lastWPressTime < 0.32f)
            {
                doubleTapSprintActive = true;
            }
            lastWPressTime = Time.time;
        }
    }

    // ======================== AI BEHAVIOR (POI ROAMING & TACTICAL COMBAT) ========================

    private void HandleAiBehavior(out float move, out float strafe, out float turn, out bool jump, out bool attackTackle, out bool useAbility)
    {
        move = 0f;
        strafe = 0f;
        turn = 0f;
        jump = false;
        attackTackle = false;
        useAbility = false;

        if (aiSkill < 0f) PigBotSkill.Assign(this);
        if (!hasAiRoamTarget) PickNewAiRoamWaypoint();

        // 1. Skydiving: steer toward each bot's chosen POI landing zone inside the safe zone
        if (isSkydiving)
        {
            aiState = PigBotState.Skydiving;
            lookPitch = Mathf.Lerp(lookPitch, 28f, Time.deltaTime * 6f);
            Vector3 toLanding = (aiRoamTarget - transform.position);
            toLanding.y = 0f;
            if (toLanding.sqrMagnitude < 25f)
            {
                move = 0.3f;
                return;
            }
            float angle = Vector3.SignedAngle(transform.forward, toLanding.normalized, Vector3.up);
            turn = Mathf.Clamp(angle * 0.05f, -1f, 1f);
            move = 1f;
            return;
        }

        // Revive a downed teammate first if the coast is clear
        if (TryAiRevive(out move, out turn)) { aiState = PigBotState.Reviving; return; }

        if (isDivineAscending)
        {
            lookPitch = Mathf.Lerp(lookPitch, 26f, Time.deltaTime * 6f);
        }

        aiThinkTimer -= Time.deltaTime;
        if (aiThinkTimer <= 0f || currentAiTarget == null || currentAiTarget.isEliminated || currentAiTarget.isSkydiving || currentAiTarget.isBattleBusPassenger)
        {
            aiThinkTimer = aiProfile.thinkInterval * UnityEngine.Random.Range(0.8f, 1.25f);
            if (UnityEngine.Random.value < aiProfile.strafeFlipChance) aiStrafeSign = -aiStrafeSign;
            PigFighter previousTarget = currentAiTarget;
            UpdateAiTeam();   // leader, teammate under attack, support [E] (PigBotTeam.cs)
            FindBestAiTarget();
            // Reaction time: a newly spotted target isn't attacked straight away (faster at higher skill)
            if (currentAiTarget != null && currentAiTarget != previousTarget && currentAiTarget != aiLastTarget)
            {
                aiReactionTimer = aiProfile.reactionTime * UnityEngine.Random.Range(0.8f, 1.2f);
                AiMaybePingEnemy(currentAiTarget);
            }
        }
        if (aiReactionTimer > 0f) aiReactionTimer -= Time.deltaTime;
        aiState = PigBotState.Roaming;   // overridden below by whatever branch the bot takes

        BlitzIslandGenerator island = BlitzIslandGenerator.Instance;
        PigBuildingNav selfBuilding = island != null ? island.FindBuildingAt(transform.position) : null;

        // 1b. Fortnite Storm Escape: If outside or right on the edge of the Storm Eye, prioritize running into the Safe Zone!
        if (PigGame.Instance != null)
        {
            Vector2 pos2D = new Vector2(transform.position.x, transform.position.z);
            float distToStormCenter = Vector2.Distance(pos2D, PigGame.Instance.currentStormCenter);
            if (distToStormCenter > PigGame.Instance.currentStormRadius * 0.94f)
            {
                Vector2 safeCenter = PigGame.Instance.nextStormCenter;
                Vector3 toSafe = new Vector3(safeCenter.x - transform.position.x, 0f, safeCenter.y - transform.position.z);
                if (toSafe.sqrMagnitude > 1f)
                {
                    aiHideBush = null;
                    aiState = PigBotState.Rotating;
                    // Indoors: out through the door closest to safety first
                    aiNavRepathTimer -= Time.deltaTime;
                    if (selfBuilding != null && TryAiLeaveBuilding(selfBuilding, new Vector3(safeCenter.x, transform.position.y, safeCenter.y), out move, out turn, out jump))
                    {
                        doubleTapSprintActive = true;
                        return;
                    }
                    float stormAngle = Vector3.SignedAngle(transform.forward, toSafe.normalized, Vector3.up);
                    turn = Mathf.Clamp(stormAngle * 0.075f, -1f, 1f);
                    move = 1f;
                    doubleTapSprintActive = true;
                    lookPitch = Mathf.Lerp(lookPitch, 14f, Time.deltaTime * 6f);
                    return;
                }
            }
        }

        // 2. Ocean / Island Perimeter Safety: only turn back if approaching water or extreme island edge
        float mapLimit = PigGame.GetPlayableArenaRadius();
        float distToCenter = new Vector2(transform.position.x, transform.position.z).magnitude;
        Vector3 aheadPos = transform.position + transform.forward * 4.0f;
        float terrainAheadY = (BlitzIslandGenerator.Instance != null)
            ? BlitzIslandGenerator.Instance.GetWorldHeight(aheadPos.x, aheadPos.z)
            : GetGroundHeight(aheadPos, null, 15f);

        // Only the open sea turns bots back: rivers, the lake and the pond are swum across
        bool waterOrCliffAhead = (terrainAheadY < 1.15f) && (island == null || island.IsOverOpenOcean(aheadPos));
        bool outsideIsland = (distToCenter > mapLimit * (island != null ? 1.12f : 0.94f));

        if (waterOrCliffAhead || outsideIsland)
        {
            // On land, re-pick to turn away from the shore. While swimming, keep heading for a waypoint on land
            // (re-picking every frame would just spin the bot in circles)
            if (!isSwimming || !hasAiRoamTarget || island == null || island.IsOverOpenOcean(aiRoamTarget))
            {
                PickNewAiRoamWaypoint();
            }
            Vector3 dirInward = (aiRoamTarget - transform.position);
            dirInward.y = 0f;
            if (dirInward.sqrMagnitude < 1f) dirInward = -transform.position;
            float angleToInward = Vector3.SignedAngle(transform.forward, dirInward.normalized, Vector3.up);
            turn = Mathf.Clamp(angleToInward * 0.08f, -1f, 1f);
            move = 1f;
            lookPitch = Mathf.Lerp(lookPitch, 16f, Time.deltaTime * 6f);
            return;
        }

        // 3. Buildings: indoors (or chasing a pig indoors) follow the building's door-and-ramp route
        UpdateAiHighGround(island, selfBuilding);
        if (island != null && !aiHoldHighGround && TryAiBuildingNavigation(island, selfBuilding, out move, out turn, out jump)) return;

        // 3b. Obstacle Avoidance & Jump-Over (throttled to save CPU). Outdoors only: indoors walls are always close and
        // the route handles them, and it's skipped on the final approach to a door the bot is about to walk through.
        bool nearVisitDoor = aiNavPendingBuilding != null && new Vector2(aiRoamTarget.x - transform.position.x, aiRoamTarget.z - transform.position.z).sqrMagnitude < 64f;
        aiObstacleCheckTimer -= Time.deltaTime;
        if (aiObstacleCheckTimer <= 0f)
        {
            aiObstacleCheckTimer = 0.12f;
            cachedObstacleAhead = selfBuilding == null && !nearVisitDoor && CheckObstacleInDirection(transform.forward, 2.1f);
        }
        if (cachedObstacleAhead)
        {
            if (UnityEngine.Random.value < 0.08f) jump = true;
            turn = aiStrafeSign * 0.85f;
            strafe = aiStrafeSign * 0.6f;
            move = 0.7f;
            lookPitch = Mathf.Lerp(lookPitch, 12f, Time.deltaTime * 6f);
            return;
        }

        // 4. Active Combat vs Nearby Enemy (within 42m, or only close by while lying in wait in a bush)
        if (currentAiTarget != null && !CanAiSee(currentAiTarget))
        {
            // It slipped into a bush out of sight: go and check where it was last seen
            if (aiLastTarget == currentAiTarget) aiInvestigateTimer = 6f;
            currentAiTarget = null;
        }
        if (currentAiTarget != null && !currentAiTarget.isSkydiving && !currentAiTarget.isBattleBusPassenger)
        {
            Vector3 targetPos = currentAiTarget.transform.position;
            float vertDiff = Mathf.Abs(targetPos.y - transform.position.y);
            Vector3 toTarget = (targetPos - transform.position);
            toTarget.y = 0f;
            float dist = toTarget.magnitude;

            if (dist <= AiEngageRange())
            {
                // Ambush / engage: leave the bush, stop searching
                aiState = PigBotState.Fighting;
                aiHideBush = null;
                aiInvestigateTimer = 0f;
                aiLastTarget = currentAiTarget;
                aiLastSeenTargetPos = targetPos;

                // Update AI lookPitch toward the enemy so spectating this AI shows what they are aiming at!
                float aimPitch = Mathf.Clamp(-Mathf.Atan2(targetPos.y - transform.position.y, Mathf.Max(1.5f, dist)) * Mathf.Rad2Deg + 16f, -12f, 42f);
                lookPitch = Mathf.Lerp(lookPitch, aimPitch, Time.deltaTime * 8f);

                float angle = Vector3.SignedAngle(transform.forward, toTarget.normalized, Vector3.up);
                turn = Mathf.Clamp(angle * 0.065f, -1f, 1f);

                // Track the target's movement for leading shots, and refresh the throttled clear-shot check
                UpdateAiCombatAim();

                // Cover / disengage when outnumbered (PigBotMovement.cs), else role-based spacing with zig-zags
                if (!AiRetreatMovement(dist, ref move, ref strafe, ref turn) && !AiTacticalMovement(dist, ref move, ref strafe, ref turn))
                    AiCombatMovement(dist, ref move, ref strafe, ref jump);

                // Lasso combo: sprint in to swing at the pig it just pulled
                if (aiComboChaseTimer > 0f && dist > 2.2f)
                {
                    move = 1f;
                    strafe = 0f;
                    doubleTapSprintActive = true;
                }

                // Still reacting to a target it only just noticed: track it, but don't swing or cast yet
                if (aiReactionTimer > 0f && !isDivineAscending) return;

                AiCheckComboWindow();
                if (dist < (aiComboChaseTimer > 0f ? 3.4f : 2.9f) && vertDiff < 2.2f && Mathf.Abs(angle) < 45f && tackleCooldown <= 0f)
                {
                    attackTackle = true;
                }

                // If Angel Pig is already airborne in Divine Ascent and positioned over the target, trigger Dive Smite!
                if (isDivineAscending && (dist <= 6.0f || divineTimer < 0.75f))
                {
                    useAbility = true;
                }

                // Throttled periodic AI Tactical Ability Check (runs every 0.35s - 0.48s instead of every frame)
                aiAbilityDecisionTimer -= Time.deltaTime;
                if (aiAbilityDecisionTimer <= 0f)
                {
                    aiAbilityDecisionTimer = aiProfile.abilityDecisionInterval * UnityEngine.Random.Range(0.85f, 1.15f);

                    float hpRatio = currentHP / Mathf.Max(1f, maxHP);

                    // Secondary [E] ability, used in the situation each pig's ability is designed for
                    if (secondaryAbilityCooldown <= 0f && ShouldAiUseSecondary(dist, angle, hpRatio))
                    {
                        ActivateSecondaryAbility();
                    }

                    if (abilityCooldown <= 0f && AiPrimaryShotAllowed(dist))
                    {
                        int nearbySelfCluster = CountEnemiesNearPoint(transform.position, 7.5f);
                        int nearbyTargetCluster = CountEnemiesNearPoint(targetPos, 8.0f);

                        switch (abilityType)
                        {
                            case PigAbilityType.BellySlam:
                                // Classic Shaded Pig (Tank/AOE): slam when 2+ enemies cluster nearby or target is within 5.5m shockwave zone
                                if (nearbySelfCluster >= 2 || (dist <= 5.5f && vertDiff < 2.8f))
                                    useAbility = true;
                                break;

                            case PigAbilityType.BlizzardSlam:
                                // Holiday Blizzard Pig (Area Control): mortar when 2+ enemies group near target, or enemy approaches at 3.5m-18m, or to slow a chaser when low HP
                                if ((nearbyTargetCluster >= 2 && dist <= 24f && Mathf.Abs(angle) < 24f) ||
                                    (dist >= 3.5f && dist <= 18.5f && Mathf.Abs(angle) < 20f && vertDiff < 5.5f) ||
                                    (hpRatio < 0.45f && dist < 9.5f && Mathf.Abs(angle) < 32f))
                                    useAbility = true;
                                break;

                            case PigAbilityType.PumpkinBomb:
                                // Spooky Pumpkin Pig (Glass Cannon 52 DMG Burst): fire when lined up at 4m-22m or into a multi-enemy cluster
                                if ((dist >= 4.0f && dist <= 22.0f && Mathf.Abs(angle) < 18f && vertDiff < 6.0f) ||
                                    (nearbyTargetCluster >= 2 && dist <= 25.0f && Mathf.Abs(angle) < 24f) ||
                                    (dist < 4.0f && Mathf.Abs(angle) < 28f))
                                    useAbility = true;
                                break;

                            case PigAbilityType.DivineAscent:
                                // Celestial Angel Pig (Reposition / escape): ascend when HP <= 65%, when 2+ enemies surround bot, or when pressured in melee
                                if ((hpRatio <= 0.65f && dist <= 20.0f) ||
                                    nearbySelfCluster >= 2 ||
                                    (dist <= 4.5f && hpRatio < 0.85f))
                                    useAbility = true;
                                break;

                            case PigAbilityType.AppleRocket:
                                // Agent 67 Pig (Recon / Ranged Poke): fire precision rocket on 3.0s CD at 5m-30m with clear line of sight, or close-range peel
                                if ((dist >= 5.0f && dist <= 30.0f && Mathf.Abs(angle) < 15f && !cachedObstacleAhead) ||
                                    (dist < 5.0f && Mathf.Abs(angle) < 22f))
                                    useAbility = true;
                                break;

                            case PigAbilityType.WildWestLasso:
                                // Sheriff Cowboy Pig (Control Pull/Dash): yank targets at 6m-19.5m (within 20m max range) or interrupt charging enemies
                                if ((dist >= 6.0f && dist <= 19.5f && Mathf.Abs(angle) < 16f && vertDiff < 4.0f) ||
                                    ((currentAiTarget.isTackling || currentAiTarget.isNitroRamming) && dist <= 16.0f && Mathf.Abs(angle) < 24f))
                                    useAbility = true;
                                break;

                            case PigAbilityType.TidalBubble:
                                // Aqua Pig (Control): fire the bubble torpedo when lined up at mid range, or to blast a melee threat away
                                if ((dist >= 5.0f && dist <= 26.0f && Mathf.Abs(angle) < 16f && !cachedObstacleAhead) ||
                                    (dist < 5.0f && Mathf.Abs(angle) < 26f && hpRatio < 0.6f) ||
                                    (nearbyTargetCluster >= 2 && dist <= 24f && Mathf.Abs(angle) < 20f))
                                    useAbility = true;
                                break;

                            case PigAbilityType.HostileTakeover:
                                // Boss Pig (Tank): the money-bag fan is strongest at mid range or into groups
                                if ((dist >= 4.0f && dist <= 20.0f && Mathf.Abs(angle) < 22f && vertDiff < 6.0f) ||
                                    (nearbyTargetCluster >= 2 && dist <= 22.0f && Mathf.Abs(angle) < 26f))
                                    useAbility = true;
                                break;

                            case PigAbilityType.MinigunSuppression:
                                // War Pig: open up at mid range with a clear shot (held by AiUpdateWarPig while it stays visible)
                                if (dist >= 10.0f && dist <= 35.0f && Mathf.Abs(angle) < 25f && vertDiff < 8.0f)
                                    useAbility = true;
                                break;

                            case PigAbilityType.NitroRam:
                                // Hotrod Car Pig (Mobility / 38 DMG Ram): escape when <40% HP and chased, or ram at 26 m/s when lined up at 3m-18m
                                if (hpRatio < 0.40f && dist < 11.0f)
                                {
                                    transform.Rotate(Vector3.up * 150f * Time.deltaTime);
                                    useAbility = true;
                                }
                                else if (dist >= 3.0f && dist <= 18.0f && Mathf.Abs(angle) < 18f && vertDiff < 2.2f && !cachedObstacleAhead)
                                {
                                    useAbility = true;
                                }
                                break;
                        }
                        if (useAbility) OnAiPrimaryFired();
                    }
                }
                return;
            }
        }

        // 5. POI Roaming & Patrol across the Island
        lookPitch = Mathf.Lerp(lookPitch, 16f, Time.deltaTime * 6f);

        // 5a. Lost a target: walk to where it was last seen (stepping into its bush reveals it), then look around
        if (aiInvestigateTimer > 0f)
        {
            aiState = PigBotState.Searching;
            aiInvestigateTimer -= Time.deltaTime;
            Vector3 toSeen = aiLastSeenTargetPos - transform.position;
            toSeen.y = 0f;
            if (toSeen.sqrMagnitude > 0.8f)
            {
                turn = Mathf.Clamp(Vector3.SignedAngle(transform.forward, toSeen.normalized, Vector3.up) * 0.07f, -1f, 1f);
                move = 1f;
                return;
            }
            aiInvestigateTimer = Mathf.Min(aiInvestigateTimer, 1.2f);
            turn = 0.6f;
            return;
        }

        // 5b. Hiding in a bush: walk in, then hold still and watch (combat above springs the ambush)
        if (aiHideBush != null)
        {
            aiState = PigBotState.Hiding;
            if (ScannedByEnemyRecon())
            {
                // Spotted by a recon scan: hiding here is pointless now
                aiHideBush = null;
                PickNewAiRoamWaypoint();
            }
            else
            {
                Vector3 toBush = aiHideBush.Center - transform.position;
                toBush.y = 0f;
                if (PigStealth.GetHidingBush(this) != aiHideBush && toBush.magnitude > 0.35f)
                {
                    turn = Mathf.Clamp(Vector3.SignedAngle(transform.forward, toBush.normalized, Vector3.up) * 0.07f, -1f, 1f);
                    move = toBush.magnitude > 1.2f ? 0.9f : 0.35f;
                    aiHideTimer -= Time.deltaTime * 0.25f;   // give up if it can't get in
                }
                else
                {
                    aiHideTimer -= Time.deltaTime;
                    turn = Mathf.Sin(Time.time * 0.6f + aiWanderAngle) * 0.25f;
                }
                if (aiHideTimer <= 0f)
                {
                    aiHideBush = null;
                    PickNewAiRoamWaypoint();
                }
                return;
            }
        }

        aiState = PigBotState.Roaming;
        if (AiTeamUrgentMovement(out move, out turn)) return;                 // guard a revive, help, regroup (PigBotTeam.cs)
        if (AiLootMovement(island, selfBuilding, out move, out turn)) return;   // calm: walk to nearby loot (PigBotRetreat.cs)
        if (AiTeamFollowMovement(island, out move, out turn)) return;         // stick close to the squad leader
        AiConsiderThirdParty();   // skilled bots head for a visible fight further out (PigBotMovement.cs)
        aiRoamTimer -= Time.deltaTime;
        Vector3 toRoam = aiRoamTarget - transform.position;
        toRoam.y = 0f;
        if (aiRoamTimer <= 0f || toRoam.sqrMagnitude < 16f)
        {
            if (TryStartAiBushHide()) return;
            PickNewAiRoamWaypoint();
            toRoam = aiRoamTarget - transform.position;
            toRoam.y = 0f;
            aiBridgeStep = -1;
        }

        // River or lake ahead: walk over a nearby bridge that leads toward the waypoint instead of swimming
        if (aiBridgeStep < 0 && island != null && !isSwimming && terrainAheadY < 0.2f &&
            island.GetWaterDepth(transform.position.x, transform.position.z) <= 0f &&
            island.TryGetBridgeRoute(transform.position, aiRoamTarget, 32f, out Vector3 bridgeNear, out Vector3 bridgeFar))
        {
            aiBridgePath[0] = bridgeNear;
            aiBridgePath[1] = bridgeFar;
            aiBridgeStep = 0;
            aiBridgeTimer = 25f;
        }
        if (aiBridgeStep >= 0)
        {
            aiBridgeTimer -= Time.deltaTime;
            Vector3 toBridge = aiBridgePath[aiBridgeStep] - transform.position;
            toBridge.y = 0f;
            if (toBridge.sqrMagnitude < 2.5f) aiBridgeStep++;
            if (aiBridgeStep >= aiBridgePath.Length || aiBridgeTimer <= 0f || isSwimming)
            {
                aiBridgeStep = -1;
            }
            else
            {
                toRoam = aiBridgePath[aiBridgeStep] - transform.position;
                toRoam.y = 0f;
            }
        }

        float roamAngle = Vector3.SignedAngle(transform.forward, toRoam.normalized, Vector3.up);
        turn = Mathf.Clamp(roamAngle * 0.055f, -1f, 1f);
        move = 0.88f;
    }

    // ======================== AI: BUILDINGS, BUSHES & LINE OF SIGHT ========================

    /// <summary>Bots can't see pigs hidden in bushes either, except one that just hit them.</summary>
    private bool CanAiSee(PigFighter p)
    {
        if (!PigStealth.IsHiddenFrom(p, this)) return true;
        return p == lastAttacker && Time.time - aiLastHurtTime < 2.5f;
    }

    /// <summary>How close an enemy has to be before the bot fights: lying in wait in a bush it only springs on close ones.</summary>
    private float AiEngageRange()
    {
        bool lyingInWait = aiHideBush != null && PigStealth.GetHidingBush(this) == aiHideBush;
        return lyingInWait && Time.time - aiLastHurtTime > 1.5f ? 9f : 42f;
    }

    /// <summary>An enemy's Recon Pulse or Satellite Strike currently marks this bot.</summary>
    private bool ScannedByEnemyRecon()
    {
        if (PigGame.Instance == null || PigGame.Instance.allFighters == null) return false;
        if (reconMarkTimer > 0f) return true;   // got the "scanned" warning
        float markRange = PigUltimateSettings.Get().satelliteStrike.markRange;
        List<PigFighter> fighters = PigGame.Instance.allFighters;
        for (int i = 0; i < fighters.Count; i++)
        {
            PigFighter f = fighters[i];
            if (f == null || f == this || f.isEliminated || IsAlly(f)) continue;
            if (f.satelliteMarkTimer > 0f && Vector3.Distance(f.transform.position, transform.position) <= markRange) return true;
        }
        return false;
    }

    /// <summary>Now and then (much more often when hurt) duck into a nearby bush and lie in wait.</summary>
    private bool TryStartAiBushHide()
    {
        float hpRatio = currentHP / Mathf.Max(1f, maxHP);
        float chance = hpRatio < 0.5f ? 0.7f : 0.15f;
        if (UnityEngine.Random.value >= chance) return false;
        PigBush bush = PigBush.FindNearest(transform.position, 30f);
        if (bush == null) return false;
        if (PigGame.Instance != null)
        {
            Vector2 c = PigGame.Instance.currentStormCenter;
            if (Vector2.Distance(new Vector2(bush.Center.x, bush.Center.z), c) > PigGame.Instance.currentStormRadius * 0.85f) return false;
        }
        aiHideBush = bush;
        aiHideTimer = UnityEngine.Random.Range(6f, 12f);
        ClearAiNav();
        return true;
    }

    private void ClearAiNav()
    {
        aiNavPath.Clear();
        aiNavIndex = 0;
        aiNavIsVisit = false;
        aiNavFirstLegOutside = false;
    }

    /// <summary>Route through a building from one of its nodes to another (the start node is walked to first).</summary>
    private bool PlanAiRoute(PigBuildingNav nav, int from, int to, bool firstLegOutside)
    {
        ClearAiNav();
        if (nav == null || from < 0 || to < 0 || !nav.FindPath(from, to, aiNavPath)) return false;
        aiNavPath.Insert(0, nav.nodes[from]);
        aiNavFirstLegOutside = firstLegOutside;
        aiNavStuckTimer = 0f;
        aiNavBestDist = float.MaxValue;
        return true;
    }

    /// <summary>Steer along the planned route. False once it's finished (or abandoned because the bot got stuck).</summary>
    private bool FollowAiRoute(out float move, out float turn, out bool jump)
    {
        move = 0f;
        turn = 0f;
        jump = false;
        while (aiNavIndex < aiNavPath.Count)
        {
            Vector3 to = aiNavPath[aiNavIndex] - transform.position;
            to.y = 0f;
            float reach = aiNavIndex == aiNavPath.Count - 1 ? 0.9f : 0.75f;
            if (to.magnitude > reach) break;
            aiNavIndex++;
            aiNavBestDist = float.MaxValue;
            aiNavStuckTimer = 0f;
            aiNavFirstLegOutside = false;
        }
        if (aiNavIndex >= aiNavPath.Count) return false;

        Vector3 toNode = aiNavPath[aiNavIndex] - transform.position;
        toNode.y = 0f;
        float d = toNode.magnitude;

        // Stuck on something: hop after a moment, give the route up if that doesn't help
        if (d < aiNavBestDist - 0.25f)
        {
            aiNavBestDist = d;
            aiNavStuckTimer = 0f;
        }
        else
        {
            aiNavStuckTimer += Time.deltaTime;
            if (aiNavStuckTimer > 1.5f && UnityEngine.Random.value < 0.05f) jump = true;
            if (aiNavStuckTimer > 4f)
            {
                ClearAiNav();
                aiNavRepathTimer = 1.5f;
                return false;
            }
        }

        float angle = Vector3.SignedAngle(transform.forward, toNode / Mathf.Max(0.001f, d), Vector3.up);
        float absAngle = Mathf.Abs(angle);
        turn = Mathf.Clamp(angle * 0.08f, -1f, 1f);
        move = absAngle > 70f ? 0.1f : (absAngle > 35f ? 0.45f : 0.9f);

        // Walking up to the door from outside: the usual obstacle avoidance still applies
        if (aiNavFirstLegOutside && aiNavIndex == 0)
        {
            aiObstacleCheckTimer -= Time.deltaTime;
            if (aiObstacleCheckTimer <= 0f)
            {
                aiObstacleCheckTimer = 0.12f;
                cachedObstacleAhead = d > 2.5f && CheckObstacleInDirection(transform.forward, 2.1f);
            }
            if (cachedObstacleAhead)
            {
                turn = aiStrafeSign * 0.85f;
                move = 0.7f;
            }
        }
        else
        {
            cachedObstacleAhead = false;
        }
        lookPitch = Mathf.Lerp(lookPitch, 14f, Time.deltaTime * 6f);
        return true;
    }

    /// <summary>Indoors: head out through the door closest to the goal.</summary>
    private bool TryAiLeaveBuilding(PigBuildingNav building, Vector3 goal, out float move, out float turn, out bool jump)
    {
        move = 0f;
        turn = 0f;
        jump = false;
        if (aiNavIndex >= aiNavPath.Count || aiNavIsVisit)
        {
            if (aiNavRepathTimer > 0f) return false;
            aiNavRepathTimer = 1.0f;
            if (!PlanAiRoute(building, building.NearestNode(transform.position), building.NearestExit(goal), false)) return false;
        }
        return FollowAiRoute(out move, out turn, out jump);
    }

    /// <summary>
    /// Building routes: chase a pig into (or out of) a building when there's no straight line to it, walk in to look
    /// around a room, and leave again afterwards. False when the normal outdoor steering should take over.
    /// </summary>
    private bool TryAiBuildingNavigation(BlitzIslandGenerator island, PigBuildingNav selfBuilding, out float move, out float turn, out bool jump)
    {
        move = 0f;
        turn = 0f;
        jump = false;
        aiNavRepathTimer -= Time.deltaTime;

        // a) Chasing a pig that is indoors (or while we are), with no clear straight line to it
        PigFighter t = currentAiTarget;
        if (t != null && !t.isSkydiving && !t.isBattleBusPassenger && CanAiSee(t))
        {
            Vector3 tp = t.transform.position;
            float dist = new Vector2(tp.x - transform.position.x, tp.z - transform.position.z).magnitude;
            if (dist <= AiEngageRange())
            {
                aiHideBush = null;
                aiNavPendingBuilding = null;
                aiNavLingerTimer = 0f;
                PigBuildingNav targetBuilding = island.FindBuildingAt(tp);
                if (targetBuilding == null && selfBuilding == null)
                {
                    ClearAiNav();
                    return false;
                }
                if ((targetBuilding == selfBuilding || dist < 4f) && PigBuildingNav.IsClearWalk(transform.position, tp))
                {
                    ClearAiNav();
                    return false;
                }
                if (aiNavRepathTimer <= 0f || aiNavIndex >= aiNavPath.Count)
                {
                    aiNavRepathTimer = 0.6f;
                    if (selfBuilding != null && selfBuilding != targetBuilding)
                        PlanAiRoute(selfBuilding, selfBuilding.NearestNode(transform.position), selfBuilding.NearestExit(tp), false);
                    else if (selfBuilding == targetBuilding)
                        PlanAiRoute(targetBuilding, targetBuilding.NearestNode(transform.position), targetBuilding.NearestNode(tp), false);
                    else
                        PlanAiRoute(targetBuilding, targetBuilding.NearestExit(transform.position), targetBuilding.NearestNode(tp), true);
                }
                if (FollowAiRoute(out move, out turn, out jump)) return true;
                ClearAiNav();
                return false;
            }
        }

        // b) Looking around the room it came to visit
        if (aiNavLingerTimer > 0f)
        {
            aiNavLingerTimer -= Time.deltaTime;
            turn = Mathf.Sin(Time.time * 0.8f + aiWanderAngle) * 0.4f;
            lookPitch = Mathf.Lerp(lookPitch, 12f, Time.deltaTime * 4f);
            return true;
        }

        // c) Following a route
        if (aiNavIndex < aiNavPath.Count)
        {
            bool visit = aiNavIsVisit;
            if (FollowAiRoute(out move, out turn, out jump)) return true;
            bool arrived = aiNavPath.Count > 0 && aiNavIndex >= aiNavPath.Count;
            ClearAiNav();
            if (arrived && visit)
            {
                aiNavLingerTimer = UnityEngine.Random.Range(2f, 5f);
                PickNewAiRoamWaypoint();
                return true;
            }
            return false;
        }

        // d) At the door of the building it set out to visit: walk in to the room (from outside; indoors it leaves first)
        if (aiNavPendingBuilding != null && selfBuilding == null)
        {
            PigBuildingNav b = aiNavPendingBuilding;
            int door = b.NearestExit(transform.position);
            if (door >= 0 && new Vector2(b.nodes[door].x - transform.position.x, b.nodes[door].z - transform.position.z).sqrMagnitude < 4.5f * 4.5f)
            {
                aiNavPendingBuilding = null;
                if (PlanAiRoute(b, door, aiNavPendingRoom, true))
                {
                    aiNavIsVisit = true;
                    return FollowAiRoute(out move, out turn, out jump);
                }
            }
            return false;   // still on the way: the normal roaming steers toward the door
        }

        // e) Indoors with nothing to do here: out through the door closest to where it's headed
        if (selfBuilding != null)
        {
            Vector3 goal = aiInvestigateTimer > 0f ? aiLastSeenTargetPos : (aiHideBush != null ? aiHideBush.Center : aiRoamTarget);
            return TryAiLeaveBuilding(selfBuilding, goal, out move, out turn, out jump);
        }
        return false;
    }

    private float aiAbilityDecisionTimer = 0f;

    private int CountEnemiesNearPoint(Vector3 center, float radius)
    {
        if (PigGame.Instance == null || PigGame.Instance.allFighters == null) return 0;
        float radSq = radius * radius;
        int count = 0;
        List<PigFighter> fighters = PigGame.Instance.allFighters;
        for (int i = 0; i < fighters.Count; i++)
        {
            PigFighter f = fighters[i];
            if (f == null || f == this || f.isEliminated || f.isDowned || f.isSkydiving || f.isBattleBusPassenger || IsAlly(f))
                continue;
            Vector3 diff = f.transform.position - center;
            diff.y = 0f;
            if (diff.sqrMagnitude <= radSq)
                count++;
        }
        return count;
    }

    private void FindBestAiTarget()
    {
        // Skilled bots weigh more than distance: they finish low-HP pigs and third-party pigs already in a fight.
        // Pigs beyond engage range only count as a fallback. A visible fight further out is remembered for roaming.
        PigFighter previous = currentAiTarget;
        currentAiTarget = null;
        aiThirdPartyTarget = null;
        float bestScore = float.MaxValue;
        float bestThirdParty = float.MaxValue;
        float s = aiProfile.skill;
        float engage = AiEngageRange();
        PigFighter teamFocus = PigBotSkill.GetTeamFocus(teamId);

        if (PigGame.Instance != null && PigGame.Instance.allFighters != null)
        {
            var list = PigGame.Instance.allFighters;
            for (int i = 0; i < list.Count; i++)
            {
                PigFighter p = list[i];
                if (p == null || p == this || p.isEliminated || p.isDowned || p.isSkydiving || p.isBattleBusPassenger || IsAlly(p)) continue;
                if (!CanAiSee(p)) continue;
                float d = Vector3.Distance(transform.position, p.transform.position);
                bool inFight = Time.time - p.aiLastHurtTime < 3f && p.lastAttacker != this;
                if (d > engage)
                {
                    if (inFight && d <= PigBotSkill.ThirdPartyRange && d < bestThirdParty)
                    {
                        bestThirdParty = d;
                        aiThirdPartyTarget = p;
                    }
                    d += 1000f;
                }
                float hpRatio = (p.currentHP + p.shieldPoints) / Mathf.Max(1f, p.maxHP);
                float score = d - s * (14f * (1f - Mathf.Clamp01(hpRatio)) + (inFight ? 8f : 0f) + (p == previous ? 4f : 0f))
                              - aiProfile.teamwork * ((p == teamFocus ? PigBotSkill.FocusBonus : 0f) + (p == aiAllyAttacker ? PigBotSkill.DefendBonus : 0f));
                if (score < bestScore)
                {
                    bestScore = score;
                    currentAiTarget = p;
                }
            }
        }
        // Share the target with the team (refreshes the focus while the team keeps fighting it)
        if (currentAiTarget != null && bestScore < 1000f && (teamFocus == null || teamFocus == currentAiTarget))
            PigBotSkill.SetTeamFocus(teamId, currentAiTarget);
    }

    // ======================== ATTACK LOGIC ========================

    /// <summary>Melee swing (kept the old name: the network and AI call it). Remote replicas replay it for visuals only.</summary>
    public void StartTackle()
    {
        CancelItemChannel();
        if (isBattleBusPassenger || isSkydiving) return;

        if (meleeComboWindowTimer <= 0f) meleeComboStep = 0;
        int step = meleeComboStep;
        bool finisher = step >= 2;

        // Live balance config scales the whole combo's timing like it used to scale the tackle cooldown
        float timingScale = Mathf.Max(0.2f, maxTackleCooldown / 0.9f);
        isTackling = true;
        tackleTimer = MELEE_ACTIVE_TIME;
        tackleCooldown = (finisher ? MELEE_FINISHER_RECOVERY : MELEE_SWING_INTERVAL) * timingScale;
        meleeComboStep = finisher ? 0 : step + 1;
        meleeComboWindowTimer = finisher ? 0f : MELEE_COMBO_WINDOW;
        meleeSwingDamage = tackleDamage * (finisher ? MELEE_FINISHER_DAMAGE_SCALE : MELEE_LIGHT_DAMAGE_SCALE);
        meleeSwingForce = (finisher ? MELEE_FINISHER_KNOCKBACK : MELEE_LIGHT_KNOCKBACK) * GetTackleKnockbackMultiplier();
        currentAttackHitTargets.Clear();

        if (finisher) PlayPopAnimation(1.22f, 0.82f);
        else PlayPopAnimation(1.08f, 0.94f);
        SoundManager.PlayTackleDash(transform.position, this);
        CreateMeleeSwingVisual(step);

        CheckMeleeHit(MELEE_RANGE, MELEE_ARC_ANGLE, meleeSwingDamage, meleeSwingForce);

        if (!isNetworkRemote && PigMultiplayerController.Instance != null && PigMultiplayerController.Instance.isInMatch)
        {
            PigMultiplayerController.Instance.SendPlayerAttack(networkUserIndex);
        }
    }

    /// <summary>Short-lived arc of light in front of the pig: right-to-left, left-to-right, then a wide orange finisher.</summary>
    private void CreateMeleeSwingVisual(int step)
    {
        bool finisher = step >= 2;
        GameObject arc = new GameObject("MeleeSwingArc");
        arc.transform.position = transform.position + Vector3.up * 0.9f;
        arc.transform.rotation = transform.rotation;
        Material mat = PigAbilityVisuals.MakeTranslucent(finisher ? new Color(1f, 0.7f, 0.25f, 0.75f) : new Color(1f, 1f, 1f, 0.6f));
        const int pieces = 7;
        float spread = finisher ? 140f : 100f;
        float dir = (step == 1) ? -1f : 1f;
        for (int i = 0; i < pieces; i++)
        {
            float t = (float)i / (pieces - 1);
            float ang = (t - 0.5f) * spread * dir;
            Quaternion q = Quaternion.Euler(finisher ? 0f : (t - 0.5f) * 25f * dir, ang, 0f);
            GameObject piece = GameObject.CreatePrimitive(PrimitiveType.Cube);
            Destroy(piece.GetComponent<Collider>());
            piece.transform.SetParent(arc.transform, false);
            piece.transform.localRotation = q;
            piece.transform.localPosition = q * new Vector3(0f, 0f, MELEE_RANGE * 0.7f);
            piece.transform.localScale = new Vector3(finisher ? 0.5f : 0.35f, 0.06f, 0.12f);
            piece.GetComponent<Renderer>().sharedMaterial = mat;
        }
        Destroy(arc, finisher ? 0.18f : 0.13f);
    }

    private void UpdateTackleState()
    {
        tackleTimer -= Time.deltaTime;
        CheckMeleeHit(MELEE_RANGE, MELEE_ARC_ANGLE, meleeSwingDamage, meleeSwingForce);

        if (tackleTimer <= 0f)
        {
            isTackling = false;
            currentAttackHitTargets.Clear();
        }
    }

    public void ActivateSignatureAbility()
    {
        CancelItemChannel();
        if (isBattleBusPassenger || isSkydiving) { shotOverride = false; return; }
        if (PigTraining.Active != null) PigTraining.Active.NotifyAbility(this, 0);

        abilityCooldown = maxAbilityCooldown;

        // Owner: lock in the real shot (origin, yaw, crosshair / bot aim point); replicas got it from PR_Ability
        if (!isNetworkRemote) CaptureShot();

        if (!isNetworkRemote && PigMultiplayerController.Instance != null && PigMultiplayerController.Instance.isInMatch)
        {
            PigMultiplayerController.Instance.SendPlayerAbility(networkUserIndex, (int)abilityType);
        }

        switch (abilityType)
        {
            case PigAbilityType.BellySlam:
                StartBellySlam();
                break;
            case PigAbilityType.NitroRam:
                StartNitroRam();
                break;
            case PigAbilityType.PumpkinBomb:
                FirePumpkinBomb();
                break;
            case PigAbilityType.AppleRocket:
                FireAppleRocket();
                break;
            case PigAbilityType.WildWestLasso:
                StartWildWestLasso();
                break;
            case PigAbilityType.BlizzardSlam:
                FirePresentMortar();
                break;
            case PigAbilityType.DivineAscent:
                StartDivineAscent();
                break;
            case PigAbilityType.TidalBubble:
                FireTidalBubble();
                break;
            case PigAbilityType.MinigunSuppression:
                StartMinigun();   // hold [Q]: spins up, fires while held (UpdateMinigun)
                break;
            case PigAbilityType.HostileTakeover:
                ThrowMoneyBagBarrage();
                break;
        }
        shotOverride = false;
    }

    /// <summary>
    /// Secondary / Defensive Ability (Default Keybind: [E]).
    /// For Celestial Angel Pig: Spawns the 3D Holy Shield model ("Celestial angel pig ability.glb" from Assets/Abilities/)
    /// granting a radiant celestial barrier that blocks 60% of incoming damage, grants knockback immunity, heals +15 HP,
    /// and repels nearby enemies! Also supports custom ability .glb models in Assets/Abilities/ for all other characters.
    /// </summary>
    public void ActivateSecondaryAbility()
    {
        CancelItemChannel();
        if (isBattleBusPassenger || isSkydiving) return;
        if (PigTraining.Active != null) PigTraining.Active.NotifyAbility(this, 1);

        secondaryAbilityCooldown = maxSecondaryAbilityCooldown;

        if (!isNetworkRemote && PigMultiplayerController.Instance != null && PigMultiplayerController.Instance.isInMatch)
        {
            PigMultiplayerController.Instance.SendPlayerAbility(networkUserIndex, 100 + (int)abilityType);
        }

        switch (abilityType)
        {
            case PigAbilityType.BellySlam:       StartMudWallow(); break;
            case PigAbilityType.NitroRam:        DropOilSlick(); break;
            case PigAbilityType.PumpkinBomb:     StartPhantomPhase(); break;
            case PigAbilityType.AppleRocket:     StartReconPulse(); break;
            case PigAbilityType.WildWestLasso:   StartDodgeRoll(); break;
            case PigAbilityType.BlizzardSlam:    RaiseIceWall(); break;
            case PigAbilityType.TidalBubble:     StartRiptideDash(); break;
            case PigAbilityType.HostileTakeover: CallHiredGoons(); break;
            case PigAbilityType.MinigunSuppression: StartSwarmRockets(); break;
            // Angel Pig keeps the Holy Shield. StartHolyShield / Force field.fbx stay in the project for future use.
            default:                             StartHolyShield(); break;
        }
    }

    public static string GetSecondaryAbilityModelFileName(PigAbilityType type)
    {
        switch (type)
        {
            case PigAbilityType.DivineAscent: return "Celestial angel pig ability.glb";
            default:                          return "Force field.fbx";
        }
    }

    private void StartHolyShield()
    {
        isHolyShieldActive = true;
        holyShieldTimer = (abilityType == PigAbilityType.DivineAscent) ? PigAbilityStats.HolyShieldDuration : PigAbilityStats.HolyShieldFallbackDuration;
        holyShieldPulseTimer = 0.1f;

        // Celestial Angel Pig only gets a small regen while shielded (see UpdateHolyShieldState); no instant heal
        PlayPopAnimation(1.18f, 0.88f);
        SoundManager.PlayDivineChoir(transform.position, this);

        if (activeHolyShieldObj != null)
        {
            Destroy(activeHolyShieldObj);
            activeHolyShieldObj = null;
        }

        activeHolyShieldObj = new GameObject("SecondaryDefensiveShield");
        activeHolyShieldObj.transform.SetParent(transform, false);
        activeHolyShieldObj.transform.localPosition = Vector3.zero;
        activeHolyShieldObj.transform.localRotation = Quaternion.identity;

        string modelFile = GetSecondaryAbilityModelFileName(abilityType);
        GameObject loadedAbilityGlb = PigGame.LoadAbilityModel(modelFile);

        if (loadedAbilityGlb != null)
        {
            loadedAbilityGlb.transform.SetParent(activeHolyShieldObj.transform, false);
            loadedAbilityGlb.transform.localPosition = Vector3.zero;
            loadedAbilityGlb.transform.localRotation = Quaternion.identity;

            GlbNodeAnimationPlayer glbAnim = loadedAbilityGlb.GetComponent<GlbNodeAnimationPlayer>();

            if (abilityType == PigAbilityType.DivineAscent)
            {
                // In Celestial angel pig ability.glb, the magic circles (Nodes 4 & 6) are already at local (0, 0, 0)
                // on the horizontal XZ ground plane, and the light column (Node 10 & liang beams) rises directly above (0, 0, 0).
                // Keep localPosition anchored right under the pig's feet (y = 0.06f) so the circle is under the pig
                // and the pig stands inside the rising column of light!
                loadedAbilityGlb.transform.localScale = Vector3.one * 1.25f;
                loadedAbilityGlb.transform.localPosition = new Vector3(0f, 0.06f, 0f);
                loadedAbilityGlb.transform.localRotation = Quaternion.identity;

                if (glbAnim != null)
                {
                    glbAnim.animTime = 1.15f;
                    glbAnim.EvaluateAtTime(1.15f);
                }
            }
            else
            {
                Bounds b = PigGame.GetModelBounds(loadedAbilityGlb);
                float horizSpan = Mathf.Max(b.size.x, b.size.z);
                float maxDim = Mathf.Max(horizSpan, b.size.y);

                // Scale Force field.fbx relative to its existing import localScale (never overwriting 0.01 FBX unit scale with Vector3.one!)
                if (maxDim > 0.001f)
                {
                    loadedAbilityGlb.transform.localScale *= (3.45f / maxDim);
                }
                b = PigGame.GetModelBounds(loadedAbilityGlb);
                Vector3 localCenter = activeHolyShieldObj.transform.InverseTransformPoint(b.center);
                loadedAbilityGlb.transform.localPosition = new Vector3(-localCenter.x, 1.0f - localCenter.y, -localCenter.z);
            }

            Collider[] cols = loadedAbilityGlb.GetComponentsInChildren<Collider>(true);
            for (int i = 0; i < cols.Length; i++)
            {
                if (cols[i] != null) Destroy(cols[i]);
            }
        }
    }

    private void UpdateHolyShieldState()
    {
        holyShieldTimer -= Time.deltaTime;
        holyShieldPulseTimer -= Time.deltaTime;

        // Only rotate non-GLB force fields; Celestial angel pig ability.glb plays its own built-in glTF keyframe animation
        if (activeHolyShieldObj != null && abilityType != PigAbilityType.DivineAscent)
        {
            activeHolyShieldObj.transform.Rotate(0f, 55f * Time.deltaTime, 0f, Space.Self);
        }

        // Gentle silent continuous regeneration ONLY for Celestial Angel Pig while shield is active
        if (abilityType == PigAbilityType.DivineAscent)
        {
            currentHP = Mathf.Min(maxHP, currentHP + HOLY_SHIELD_REGEN_PER_SEC * Time.deltaTime);
        }
        UpdateAngelAuraVisual();

        if (holyShieldTimer <= 0f)
        {
            EndHolyShield();
        }
    }

    // ---- Celestial Angel: Holy Shield heals nearby teammates ----
    public const float HOLY_SHIELD_REGEN_PER_SEC = 2.5f;         // Angel's own regen AND the team heal (one constant keeps them in sync)
    public const float HOLY_SHIELD_TEAM_HEAL_RADIUS = 10f;
    private const float HOLY_SHIELD_AURA_RING_WIDTH = 0.25f;
    private const float HOLY_SHIELD_SPARKLE_INTERVAL = 0.3f;     // seconds between heal sparkles on a healed teammate
    private static readonly List<PigFighter> s_ActiveAngelShields = new List<PigFighter>();
    private PigGroundDecal angelAuraRing;
    private float angelSparkleTimer;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetAngelShields() { s_ActiveAngelShields.Clear(); }

    private bool IsTeamMode => PigGame.Instance != null && PigGame.Instance.currentPartyMode != BattlePartyMode.Solo;

    /// <summary>Strongest heal rate from a teammate Angel's Holy Shield reaching this pig (0 if none). Doesn't stack.</summary>
    private float GetAngelTeamHealRate()
    {
        if (s_ActiveAngelShields.Count == 0 || isEliminated || isDowned || !IsTeamMode) return 0f;
        float best = 0f;
        float r2 = HOLY_SHIELD_TEAM_HEAL_RADIUS * HOLY_SHIELD_TEAM_HEAL_RADIUS;
        for (int i = s_ActiveAngelShields.Count - 1; i >= 0; i--)
        {
            PigFighter a = s_ActiveAngelShields[i];
            if (a == null || !a.isHolyShieldActive || a.isEliminated) { s_ActiveAngelShields.RemoveAt(i); continue; }
            if (a == this || a.teamId != teamId) continue;   // the Angel heals itself in UpdateHolyShieldState
            if ((a.transform.position - transform.position).sqrMagnitude > r2) continue;
            best = Mathf.Max(best, HOLY_SHIELD_REGEN_PER_SEC);
        }
        return best;
    }

    /// <summary>Owned pigs (own player / host's bots) get the HP; every machine shows the sparkle.</summary>
    private void UpdateAngelTeamHeal(float dt, bool applyHeal)
    {
        float rate = GetAngelTeamHealRate();
        if (rate <= 0f) return;
        if (applyHeal) currentHP = Mathf.Min(maxHP, currentHP + rate * dt);
        angelSparkleTimer -= dt;
        if (angelSparkleTimer <= 0f)
        {
            angelSparkleTimer = HOLY_SHIELD_SPARKLE_INTERVAL;
            Vector2 r = UnityEngine.Random.insideUnitCircle * 0.45f;
            PigDustFx.SpawnHeal(transform.position + new Vector3(r.x, UnityEngine.Random.Range(0.4f, 1.2f), r.y),
                UnityEngine.Random.Range(0.1f, 0.16f), 0.6f, 1.3f);
        }
    }

    /// <summary>Soft gold 10 m ring on the ground around a shielded Angel (team modes only), on every machine.</summary>
    private void UpdateAngelAuraVisual()
    {
        bool show = isHolyShieldActive && abilityType == PigAbilityType.DivineAscent && !isEliminated && IsTeamMode;
        if (show && !s_ActiveAngelShields.Contains(this)) s_ActiveAngelShields.Add(this);
        if (!show)
        {
            if (angelAuraRing != null) { Destroy(angelAuraRing.gameObject); angelAuraRing = null; }
            return;
        }
        if (angelAuraRing == null)
        {
            Material gold = PigGame.MakeMaterial(new Color(1f, 0.9f, 0.5f), null, 0.2f, 0f, new Color(1f, 0.85f, 0.35f) * 1.2f);
            angelAuraRing = PigGroundDecal.CreateRing(null, transform.position, HOLY_SHIELD_TEAM_HEAL_RADIUS,
                HOLY_SHIELD_AURA_RING_WIDTH, gold, "AngelTeamHealRing", follow: true);
        }
        angelAuraRing.FollowTo(transform.position);
    }

    public void EndHolyShield()
    {
        isHolyShieldActive = false;
        holyShieldTimer = 0f;
        s_ActiveAngelShields.Remove(this);
        if (angelAuraRing != null) { Destroy(angelAuraRing.gameObject); angelAuraRing = null; }
        if (activeHolyShieldObj != null)
        {
            Destroy(activeHolyShieldObj);
            activeHolyShieldObj = null;
        }
    }

    // ======================== SECONDARY [E] ABILITIES ========================

    private bool ShouldAiUseSecondary(float dist, float angle, float hpRatio)
    {
        switch (abilityType)
        {
            case PigAbilityType.BellySlam:       // Mud Wallow: when brawling or hurt
                return (dist < 5f && CountEnemiesNearPoint(transform.position, 5f) >= 1) || (hpRatio < 0.55f && dist < 8f);
            case PigAbilityType.NitroRam:        // Oil Slick: to escape while being chased
                return hpRatio < 0.5f && dist < 10f;
            case PigAbilityType.PumpkinBomb:     // Phantom Phase: when about to die up close
                return hpRatio < 0.45f && dist < 6f;
            case PigAbilityType.AppleRocket:     // Recon Pulse: mark the target (+15% damage) once it's in range
                return dist <= RECON_RANGE * 0.9f && currentAiTarget != null && currentAiTarget.reconMarkTimer <= 0f;
            case PigAbilityType.WildWestLasso:   // Dodge Roll: dodge incoming charges or when low
                return (currentAiTarget != null && (currentAiTarget.isTackling || currentAiTarget.isNitroRamming) && dist < 6f) || (hpRatio < 0.5f && dist < 4f);
            case PigAbilityType.BlizzardSlam:    // Ice Wall: block a chaser
                return hpRatio < 0.5f && dist < 12f && Mathf.Abs(angle) < 40f;
            case PigAbilityType.TidalBubble:     // Riptide Dash: barrel through an enemy in front
                return dist < 5f && Mathf.Abs(angle) < 30f;
            case PigAbilityType.HostileTakeover: // Hired Goons: as soon as a fight starts
                return dist < 15f;
            case PigAbilityType.MinigunSuppression: // Swarm Rockets: 15-45 m; skilled bots also fire at a target hiding behind cover
                return minigunState == 0 && siegeTimer <= 0f && dist >= 15f && dist <= 45f && Mathf.Abs(angle) < 35f &&
                    (aiHasClearShot || aiProfile.skill >= PigWarPigSettings.SwarmCurveMinSkill);
            default:                             // Angel Pig Holy Shield (unchanged behaviour)
                return !isHolyShieldActive && dist < 5.5f && hpRatio < 0.65f;
        }
    }

    public void ApplySlow(float multiplier, float duration)
    {
        if (invulnerableTimer > 0f || untouchableTimer > 0f) return;
        slowMultiplier = Mathf.Min(slowTimer > 0f ? slowMultiplier : 1f, multiplier);
        slowTimer = Mathf.Max(slowTimer, duration);
    }

    /// <summary>Stun / freeze: no movement, attacks or abilities. frozen = show an ice block around the pig.</summary>
    public void ApplyStun(float duration, bool frozen)
    {
        if (isEliminated || invulnerableTimer > 0f || untouchableTimer > 0f) return;
        CancelItemChannel();
        StopBlocking();
        EndSwarmRockets();
        stunTimer = Mathf.Max(stunTimer, duration);
        isTackling = false; isSliding = false; isSprinting = false;
        ClearSlideMomentum();
        if (frozen)
        {
            if (frozenIceVisual != null) Destroy(frozenIceVisual);
            frozenIceVisual = PigAbilityVisuals.CreateFrozenIceBlock(transform);
        }
    }

    public void ApplyVulnerability(int fromTeamId, float duration)
    {
        vulnerableToTeamId = fromTeamId;
        vulnerableTimer = Mathf.Max(vulnerableTimer, duration);
    }

    /// <summary>Temporary movement speed boost (keeps the strongest active boost).</summary>
    public void ApplySpeedBoost(float multiplier, float duration)
    {
        speedBoostMultiplier = Mathf.Max(speedBoostTimer > 0f ? speedBoostMultiplier : 1f, multiplier);
        speedBoostTimer = Mathf.Max(speedBoostTimer, duration);
    }

    public void ApplySlip(float duration)
    {
        if (invulnerableTimer > 0f || untouchableTimer > 0f || slipTimer > 0f || slipImmunityTimer > 0f) return;
        slipTimer = duration;
        slipImmunityTimer = duration + 1.5f;
        isSprinting = false;
        isSliding = false;
        // Keep sliding forward with the momentum you had when you hit the oil
        externalVelocity += transform.forward * 7f;
        SoundManager.PlaySlide(transform.position, this);
    }

    private void UpdateSecondaryStatusEffects(float dt)
    {
        if (slowTimer > 0f)
        {
            slowTimer -= dt;
            if (slowTimer <= 0f) slowMultiplier = 1f;
        }
        if (slipImmunityTimer > 0f) slipImmunityTimer -= dt;
        if (speedBoostTimer > 0f) { speedBoostTimer -= dt; if (speedBoostTimer <= 0f) speedBoostMultiplier = 1f; }
        if (ultRootTimer > 0f) ultRootTimer -= dt;
        if (stunTimer > 0f)
        {
            stunTimer -= dt;
            if (stunTimer <= 0f && frozenIceVisual != null) { Destroy(frozenIceVisual); frozenIceVisual = null; }
        }
        if (whiteoutBlindTimer > 0f) whiteoutBlindTimer -= dt;
        if (vulnerableTimer > 0f) vulnerableTimer -= dt;
        if (untouchableTimer > 0f)
        {
            untouchableTimer -= dt;
            if (untouchableTimer <= 0f) EndUntouchable();
        }
        if (barrageTimer > 0f) barrageTimer -= dt;
        if (derbyTimer > 0f)
        {
            derbyTimer -= dt;
            UpdateDerbyFireTrail(dt);
            if (derbyTimer <= 0f) EndDemolitionDerby();
        }
        if (slipTimer > 0f)
        {
            slipTimer -= dt;
            if (!isNetworkRemote) transform.Rotate(0f, 620f * dt, 0f); // spinning out
        }
        if (reconRevealTimer > 0f) reconRevealTimer -= dt;
        if (reconMarkTimer > 0f) reconMarkTimer -= dt;
        if (satelliteMarkTimer > 0f) satelliteMarkTimer -= dt;
        if (lethalSaveTimer > 0f) { lethalSaveTimer -= dt; if (lethalSaveTimer <= 0f) lethalSaveCharges = 0; }
        if (dodgeTimer > 0f) dodgeTimer -= dt;
        if (invulnerableTimer > 0f) invulnerableTimer -= dt;

        if (riptideTimer > 0f)
        {
            riptideTimer -= dt;
            UpdateRiptideDash();
        }

        if (phaseTimer > 0f)
        {
            phaseTimer -= dt;
            phaseFlickerTimer -= dt;
            if (phaseFlickerTimer <= 0f)
            {
                phaseFlickerTimer = 0.09f;
                SetModelVisible(!IsModelVisible());
            }
            if (phaseTimer <= 0f) EndPhantomPhase();
        }

        UpdateSiegeMode(dt);
        UpdateMinigun(dt);
        UpdateSwarmRockets(dt);
    }

    private void ClearSecondaryStatusEffects()
    {
        slowTimer = 0f; slowMultiplier = 1f; slipTimer = 0f; dodgeTimer = 0f; riptideTimer = 0f;
        speedBoostTimer = 0f; speedBoostMultiplier = 1f; ultRootTimer = 0f;
        stunTimer = 0f; whiteoutBlindTimer = 0f; vulnerableTimer = 0f;
        ResetGuard();
        StopMinigun();
        EndSwarmRockets();
        EndSiegeMode();
        if (frozenIceVisual != null) { Destroy(frozenIceVisual); frozenIceVisual = null; }
        if (untouchableTimer > 0f) { untouchableTimer = 0f; EndUntouchable(); }
        if (derbyTimer > 0f) { derbyTimer = 0f; EndDemolitionDerby(); }
        barrageTimer = 0f;
        if (ridingVehicle != null) DismountVehicle();
        invulnerableTimer = 0f; reconRevealTimer = 0f; reconMarkTimer = 0f; satelliteMarkTimer = 0f;
        CancelSatelliteTargeting();
        if (phaseTimer > 0f || phaseCollisionsIgnored) { phaseTimer = 0f; EndPhantomPhase(); }
    }

    // --- Classic Shaded Pig: Mud Wallow ---
    private void StartMudWallow()
    {
        PlayPopAnimation(0.82f, 1.22f);
        SoundManager.PlayAbilityCue("Land", transform.position, this);
        PigEffectZone.Spawn(PigEffectZone.ZoneType.Mud, this, transform.position, PigAbilityStats.MudRadius, PigAbilityStats.MudDuration);
    }

    // --- Hotrod Car Pig: Oil Slick ---
    private void DropOilSlick()
    {
        SoundManager.PlayNitroRam(transform.position, this);
        PigEffectZone.Spawn(PigEffectZone.ZoneType.Oil, this, transform.position - transform.forward * 2.6f, PigAbilityStats.OilRadius, PigAbilityStats.OilDuration);
    }

    // --- Spooky Pumpkin Pig: Phantom Phase ---
    private void StartPhantomPhase()
    {
        phaseTimer = PigAbilityStats.PhaseDuration;
        invulnerableTimer = PigAbilityStats.PhaseDuration;
        phaseFlickerTimer = 0f;
        SoundManager.PlayDivineChoir(transform.position, this);
        SetGhostTint(true);

        // Pass straight through other pigs while phased
        if (characterController != null && PigGame.Instance != null)
        {
            var all = PigGame.Instance.allFighters;
            for (int i = 0; i < all.Count; i++)
            {
                if (all[i] != null && all[i] != this && all[i].characterController != null)
                    Physics.IgnoreCollision(characterController, all[i].characterController, true);
            }
            phaseCollisionsIgnored = true;
        }
    }

    private void EndPhantomPhase()
    {
        SetModelVisible(!isEliminated && !isBattleBusPassenger);
        SetGhostTint(false);
        if (phaseCollisionsIgnored && characterController != null && PigGame.Instance != null)
        {
            var all = PigGame.Instance.allFighters;
            for (int i = 0; i < all.Count; i++)
            {
                if (all[i] != null && all[i] != this && all[i].characterController != null)
                    Physics.IgnoreCollision(characterController, all[i].characterController, false);
            }
        }
        phaseCollisionsIgnored = false;
    }

    private bool IsModelVisible()
    {
        return modelRenderers != null && modelRenderers.Length > 0 && modelRenderers[0] != null && modelRenderers[0].enabled;
    }

    private void SetModelVisible(bool visible)
    {
        if (modelRenderers == null) return;
        foreach (var r in modelRenderers) if (r != null) r.enabled = visible;
    }

    private void SetGhostTint(bool ghost)
    {
        if (ghost) SetRendererColor(new Color(0.72f, 0.62f, 1f));
        else ResetRendererColor();
    }

    // --- Agent 67 Pig: Recon Pulse ---
    private void StartReconPulse()
    {
        reconRevealTimer = RECON_DURATION;
        SoundManager.PlayMissileLaunch(transform.position, this);
        PigAbilityVisuals.CreateScanWallVFX(transform.position, RECON_RANGE,
            PigAbilityVisuals.RECON_SCAN_WALL_HEIGHT, PigAbilityVisuals.RECON_SCAN_WALL_GROW_SECONDS);

        // Mark every enemy in range for the pulse's duration: +15% damage taken from anyone, and a "scanned" warning for
        // the marked pig. The ability is replicated, so this runs on every machine and they all agree on who is marked.
        if (PigGame.Instance == null || PigGame.Instance.allFighters == null) return;
        List<PigFighter> fighters = PigGame.Instance.allFighters;
        for (int i = 0; i < fighters.Count; i++)
        {
            PigFighter f = fighters[i];
            if (f == null || f == this || f.isEliminated || f.isBattleBusPassenger || f.isSkydiving || IsAlly(f)) continue;
            if (Vector3.Distance(f.transform.position, transform.position) > RECON_RANGE) continue;
            bool newlyMarked = f.reconMarkTimer <= 0f;
            f.reconMarkTimer = RECON_DURATION;
            f.reconMarkedByTeam = teamId;
            if (newlyMarked && f == PigGame.Instance.playerFighter) SoundManager.PlaySatelliteLock(f.transform.position, 60f, f);
        }
    }

    // --- Sheriff Cowboy Pig: Quick-Draw Dodge Roll ---
    private void StartDodgeRoll()
    {
        Vector3 dir = Vector3.zero;
        if (!isAI && !isNetworkRemote)
        {
            Vector2 axes = PigTouchControls.MoveAxes();
            dir = transform.forward * axes.y + transform.right * axes.x;
        }
        else if (isAI)
        {
            dir = transform.right * aiStrafeSign;
        }
        if (dir.sqrMagnitude < 0.01f) dir = transform.forward;
        dir.y = 0f;
        dodgeDirection = dir.normalized;
        dodgeTimer = DODGE_DURATION;
        invulnerableTimer = DODGE_INVULN_SECONDS;
        isSliding = false;
        SoundManager.PlaySlide(transform.position, this);
    }

    private void ApplyDodgeRollVisual()
    {
        if (dodgeTimer <= 0f || modelVisual == null || !walkAnimBaseSet) return;
        float t = 1f - Mathf.Clamp01(dodgeTimer / DODGE_DURATION);
        Vector3 localDir = transform.InverseTransformDirection(dodgeDirection);
        Vector3 rollAxis = Vector3.Cross(Vector3.up, localDir).normalized;
        if (rollAxis.sqrMagnitude < 0.01f) rollAxis = Vector3.right;
        modelVisual.localRotation = Quaternion.AngleAxis(360f * t, rollAxis) * modelBaseLocalRot;
    }

    // --- Holiday Blizzard Pig: Ice Wall ---
    private void RaiseIceWall()
    {
        SoundManager.PlayHolidayJingle(transform.position, this);
        Vector3 pos = transform.position + transform.forward * 3.5f;
        float groundY = GetGroundHeight(pos, myCollider, 3f);
        if (groundY > -800f) pos.y = groundY;
        PigAbilityVisuals.CreateIceWall(pos, Quaternion.Euler(0f, transform.eulerAngles.y, 0f), PigAbilityStats.IceWallDuration);   // buff: 4 -> 7 s
    }

    // --- Deep Sea Aqua Pig: Riptide Dash ---
    private void StartRiptideDash()
    {
        riptideDirection = transform.forward;
        riptideDirection.y = 0f;
        riptideDirection.Normalize();
        riptideTimer = RIPTIDE_DURATION;
        riptideHitTargets.Clear();
        isSliding = false;
        SoundManager.PlayNitroRam(transform.position, this);
    }

    private void UpdateRiptideDash()
    {
        PigAbilityVisuals.SpawnWaterSpray(transform.position + Vector3.up * 0.3f - riptideDirection * 0.8f);

        if (PigGame.Instance == null) return;
        var all = PigGame.Instance.allFighters;
        for (int i = 0; i < all.Count; i++)
        {
            PigFighter p = all[i];
            if (p == null || p == this || p.isEliminated || p.isSkydiving || p.isBattleBusPassenger || IsAlly(p)) continue;
            if (riptideHitTargets.Contains(p)) continue;
            Vector3 offset = p.transform.position - transform.position;
            offset.y = 0f;
            if (offset.magnitude > 2.6f) continue;

            riptideHitTargets.Add(p);
            // Shove to whichever side of the wave they're on
            float side = Vector3.Dot(offset, Vector3.Cross(Vector3.up, riptideDirection)) >= 0f ? 1f : -1f;
            Vector3 pushDir = (Vector3.Cross(Vector3.up, riptideDirection) * side + riptideDirection * 0.4f + Vector3.up * 0.35f).normalized;
            p.TakeDamage(PigAbilityStats.RiptideDamage, pushDir, PigAbilityStats.RiptideForce, this, cause: PigKillCause.Secondary, hitKind: PigHitKind.Melee);
            if (p.WasParriedBy(this)) return;   // parried: dash over
        }
    }

    // --- Big Boss Pig: Hired Goons ---
    private void CallHiredGoons()
    {
        SoundManager.PlayAbilityCue("BusHorn", transform.position, this);
        for (int i = 0; i < PigAbilityStats.GoonCount; i++)
        {
            Vector3 offset = transform.right * (i % 2 == 0 ? -1.8f : 1.8f) - transform.forward * 0.6f;
            BossGoonMinion.Spawn(this, transform.position + offset, PigAbilityStats.GoonDuration);
        }
    }

    // ======================== CLASSIC PIG ULTIMATE: ANGRY PIG [Z] ========================

    public bool CanActivateUltimate()
    {
        return HasUltimate &&
               !IsUltimateInProgress &&
               (ultCharge >= 99.9f || ultKillsCharge >= ULT_REQUIRED_KILLS) &&
               !isBattleBusPassenger &&
               !isSkydiving &&
               !isEliminated;
    }

    /// <summary>[Z] entry point for every pig (local input, AI, and network replicas via PR_Ability 200+type).</summary>
    public void ActivateUltimateAbility()
    {
        CancelItemChannel();
        if (isBattleBusPassenger || isSkydiving || isEliminated) return;
        if (PigTraining.Active != null) PigTraining.Active.NotifyAbility(this, 2);
        switch (abilityType)
        {
            case PigAbilityType.BellySlam:    ActivateAngryPigUltimate(); break;
            case PigAbilityType.AppleRocket:  StartSatelliteStrike(); break;
            case PigAbilityType.DivineAscent: StartHeavensHalo(); break;
            case PigAbilityType.TidalBubble:  StartTsunami(); break;
            case PigAbilityType.HostileTakeover: StartUntouchable(); break;
            case PigAbilityType.NitroRam:     StartDemolitionDerby(); break;
            case PigAbilityType.BlizzardSlam: StartWhiteout(); break;
            case PigAbilityType.WildWestLasso: StartShowdown(); break;
            case PigAbilityType.PumpkinBomb:  StartJackOBarrage(); break;
            case PigAbilityType.MinigunSuppression: StartSiegeMode(); break;
        }
    }

    /// <summary>
    /// A remote caster's ult target arrived (PR_UltStrike): spawn that ult's replica effect. Visual/zone only:
    /// the caster's own machine deals the damage, and each machine applies zone effects to the pigs it owns.
    /// </summary>
    public void ApplyUltimateTargetFromNetwork(Vector3 point, float yaw, int targetUser)
    {
        // Face the cast like the owner did: the Tsunami's own yaw, otherwise toward the strike point
        if (abilityType == PigAbilityType.TidalBubble) SnapFacingYaw(yaw);
        else
        {
            Vector3 to = point - transform.position;
            to.y = 0f;
            if (to.sqrMagnitude > 1f) SnapFacingYaw(Quaternion.LookRotation(to).eulerAngles.y);
        }

        switch (abilityType)
        {
            case PigAbilityType.AppleRocket:  SatelliteStrikeZone.Spawn(this, point); break;
            case PigAbilityType.DivineAscent: HeavensHaloZone.Spawn(this, point); break;
            case PigAbilityType.TidalBubble:  TsunamiWave.Spawn(this, point, yaw); break;
            case PigAbilityType.BlizzardSlam: WhiteoutDome.Spawn(this, point); break;
            case PigAbilityType.WildWestLasso:
                PigFighter target = PigGame.Instance != null && targetUser >= 0 ? PigGame.Instance.GetFighterByNetworkUserIndex((ushort)targetUser) : null;
                if (target != null) ShowdownRing.Spawn(this, target, point);
                break;
            case PigAbilityType.PumpkinBomb:  JackOBarrage.Spawn(this, point); break;
        }
    }

    /// <summary>Sends the PR_Ability 200+type activation (sound cue, replica state) for a locally cast ult.</summary>
    private void BroadcastUltimateActivation()
    {
        if (!isNetworkRemote && PigMultiplayerController.Instance != null && PigMultiplayerController.Instance.isInMatch)
        {
            PigMultiplayerController.Instance.SendPlayerAbility(networkUserIndex, 200 + (int)abilityType);
        }
    }

    /// <summary>Shared bookkeeping for a locally cast ult: spend the meter and replicate the activation.</summary>
    private void SpendUltimateAndBroadcast()
    {
        ultCharge = 0f;
        ultKillsCharge = 0;
        BroadcastUltimateActivation();
    }

    private Vector3 GroundPointBelow(Vector3 p)
    {
        float gy = GetGroundHeight(new Vector3(p.x, p.y + 3f, p.z), myCollider, 6f);
        if (gy > -800f) p.y = gy;
        return p;
    }

    // ======================== BIG BOSS PIG ULTIMATE: UNTOUCHABLE [Z] ========================

    private void StartUntouchable()
    {
        var cfg = PigUltimateSettings.Get().untouchable;
        SoundManager.PlayUltimateCue("UltGong", transform.position, cfg.activationSoundRange, 0.9f, this);

        // Every machine tracks the buff so knockback/slow immunity and damage reduction are consistent everywhere
        untouchableTimer = cfg.duration;
        slowTimer = 0f; slowMultiplier = 1f; slipTimer = 0f; stunTimer = 0f;
        if (untouchableAuraVisual != null) Destroy(untouchableAuraVisual);
        untouchableAuraVisual = PigAbilityVisuals.CreateUntouchableAura(transform, cfg.squadAuraRadius);
        PlayPopAnimation(1.25f, 1.15f);

        if (isNetworkRemote) return;
        SpendUltimateAndBroadcast();
    }

    private void EndUntouchable()
    {
        untouchableTimer = 0f;
        if (untouchableAuraVisual != null)
        {
            Destroy(untouchableAuraVisual);
            untouchableAuraVisual = null;
        }
    }

    // ======================== HOTROD CAR PIG ULTIMATE: DEMOLITION DERBY [Z] ========================

    private void StartDemolitionDerby()
    {
        var cfg = PigUltimateSettings.Get().demolitionDerby;
        SoundManager.PlayUltimateCue("DerbyEngine", transform.position, cfg.activationSoundRange, 1f, this);

        derbyTimer = cfg.duration;
        derbyFireSpawnTimer = 0f;
        derbyRamCooldowns.Clear();
        EndNitroRam();
        if (derbyKitVisual != null) Destroy(derbyKitVisual);
        derbyKitVisual = PigAbilityVisuals.CreateDerbyKit(transform);

        if (isNetworkRemote) return;
        isSliding = false; isTackling = false;
        SpendUltimateAndBroadcast();
    }

    private void EndDemolitionDerby()
    {
        derbyTimer = 0f;
        if (derbyKitVisual != null)
        {
            Destroy(derbyKitVisual);
            derbyKitVisual = null;
        }
    }

    /// <summary>Local driver: limited turn rate toward the camera (player) / target (bot), and ram enemies in front.</summary>
    private void UpdateDerbyDrivingLocal(float dt)
    {
        var cfg = PigUltimateSettings.Get().demolitionDerby;

        float desiredYaw = transform.eulerAngles.y;
        if (!isAI)
        {
            Camera cam = Camera.main;
            if (cam != null) desiredYaw = cam.transform.eulerAngles.y;
        }
        else if (currentAiTarget != null)
        {
            Vector3 to = currentAiTarget.transform.position - transform.position;
            to.y = 0f;
            if (to.sqrMagnitude > 0.1f) desiredYaw = Quaternion.LookRotation(to).eulerAngles.y;
        }
        float newYaw = Mathf.MoveTowardsAngle(transform.eulerAngles.y, desiredYaw, cfg.turnRateDegrees * dt);
        transform.rotation = Quaternion.Euler(0f, newYaw, 0f);

        // Rams: enemies in front of the bumper get hit and launched (each one at most every ramRehitCooldown seconds)
        if (PigGame.Instance == null) return;
        var all = PigGame.Instance.allFighters;
        for (int i = 0; i < all.Count; i++)
        {
            PigFighter p = all[i];
            if (p == null || p == this || p.isEliminated || p.isSkydiving || p.isBattleBusPassenger || IsAlly(p)) continue;
            Vector3 rel = p.transform.position - transform.position;
            if (Mathf.Abs(rel.y) > 2.5f) continue;
            rel.y = 0f;
            if (rel.magnitude > cfg.ramHitRadius || Vector3.Dot(rel, transform.forward) < -0.3f) continue;
            if (derbyRamCooldowns.TryGetValue(p, out float until) && Time.time < until) continue;
            derbyRamCooldowns[p] = Time.time + cfg.ramRehitCooldown;

            Vector3 launch = (transform.forward * 0.6f + Vector3.up).normalized;
            p.TakeDamage(cfg.ramDamage, launch, cfg.ramLaunchForce, this, cause: PigKillCause.Ultimate);
            SoundManager.PlayTackleHit(p.transform.position, this);
        }
    }

    /// <summary>Every machine drops the fire trail behind its copy of Hotrod (each machine burns only the pigs it owns).</summary>
    private void UpdateDerbyFireTrail(float dt)
    {
        var cfg = PigUltimateSettings.Get().demolitionDerby;
        derbyFireSpawnTimer -= dt;
        if (derbyFireSpawnTimer > 0f) return;
        derbyFireSpawnTimer = cfg.fireTrailSpawnInterval;
        PigEffectZone.Spawn(PigEffectZone.ZoneType.Fire, this, transform.position - transform.forward * 1.6f, cfg.fireTrailRadius, cfg.fireTrailLifetime);
    }

    /// <summary>Local player: hold [F] near a teammate's Demolition Derby car to hop on the hood (one rider at a time).</summary>
    private bool UpdateHoodRideInteraction()
    {
        var cfg = PigUltimateSettings.Get().demolitionDerby;
        nearestRideableCar = null;
        if (PigGame.Instance == null || currentPartyMode() == BattlePartyMode.Solo) { hoodBoardProgress = 0f; return false; }

        var all = PigGame.Instance.allFighters;
        float best = cfg.hoodRideBoardRange;
        for (int i = 0; i < all.Count; i++)
        {
            PigFighter car = all[i];
            if (car == null || car == this || car.isEliminated || car.derbyTimer <= 0.3f || !IsAlly(car)) continue;
            if (IsHoodTaken(car)) continue;
            float d = Vector3.Distance(car.transform.position, transform.position);
            if (d < best) { best = d; nearestRideableCar = car; }
        }
        if (nearestRideableCar == null) { hoodBoardProgress = 0f; return false; }

        if (PigKeybinds.IsPressed(PigBindAction.Interact))
        {
            hoodBoardProgress += Time.deltaTime;
            if (hoodBoardProgress >= cfg.hoodRideHoldSeconds)
            {
                hoodBoardProgress = 0f;
                MountVehicle(nearestRideableCar);
            }
        }
        else
        {
            hoodBoardProgress = 0f;
        }
        return true;
    }

    private static BattlePartyMode currentPartyMode()
    {
        return PigGame.Instance != null ? PigGame.Instance.currentPartyMode : BattlePartyMode.Solo;
    }

    private static bool IsHoodTaken(PigFighter car)
    {
        if (PigGame.Instance == null) return false;
        var all = PigGame.Instance.allFighters;
        for (int i = 0; i < all.Count; i++)
        {
            PigFighter f = all[i];
            if (f == null || f == car || f.isEliminated) continue;
            if (f.ridingVehicle == car) return true;
            if (f.isRidingVehicle && Vector3.Distance(f.transform.position, car.transform.position) < 2.5f) return true; // replica rider
        }
        return false;
    }

    private void MountVehicle(PigFighter car)
    {
        ridingVehicle = car;
        isRidingVehicle = true;
        isSliding = false; isTackling = false; isSprinting = false;
        ClearSlideMomentum();
        CancelChestOpenHold();
        if (characterController != null) characterController.enabled = false;
        SoundManager.PlayJump(transform.position, this);
    }

    public void DismountVehicle()
    {
        PigFighter car = ridingVehicle;
        ridingVehicle = null;
        isRidingVehicle = false;
        if (car != null)
        {
            transform.position = car.transform.position - car.transform.right * 1.8f + Vector3.up * 0.6f;
        }
        transform.rotation = Quaternion.Euler(0f, transform.eulerAngles.y, 0f);
        if (characterController != null && !isEliminated) characterController.enabled = true;
        verticalVelocity = 5f;
        externalVelocity = Vector3.zero;
    }

    private void UpdateRidingLocal()
    {
        PigFighter car = ridingVehicle;
        bool jumpOff = !isAI && !(PigGame.Instance != null && PigGame.Instance.isPaused) && PigKeybinds.WasPressedThisFrame(PigBindAction.Jump);
        if (car == null || car.isEliminated || car.isDowned || car.derbyTimer <= 0f || jumpOff)
        {
            DismountVehicle();
            return;
        }
        if (damageFlashTimer > 0f) { damageFlashTimer -= Time.deltaTime; if (damageFlashTimer <= 0f) ResetRendererColor(); }

        // Sit on the hood, facing where the car is going
        transform.position = car.transform.position + Vector3.up * 1.35f + car.transform.forward * 0.9f;
        transform.rotation = Quaternion.Euler(0f, car.transform.eulerAngles.y, 0f);
        if (modelVisual != null && walkAnimBaseSet)
        {
            modelVisual.localPosition = modelBaseLocalPos;
            modelVisual.localRotation = modelBaseLocalRot;
        }
    }

    // ======================== HOLIDAY BLIZZARD PIG ULTIMATE: WHITEOUT [Z] ========================

    private void StartWhiteout()
    {
        var cfg = PigUltimateSettings.Get().whiteout;
        SoundManager.PlayUltimateCue("HolidayJingle", transform.position, cfg.activationSoundRange, 0.6f, this);

        if (isNetworkRemote) return; // the dome arrives via PR_UltStrike at the exact spot
        SpendUltimateAndBroadcast();
        Vector3 ground = GroundPointBelow(transform.position);
        WhiteoutDome.Spawn(this, ground);
        if (PigMultiplayerController.Instance != null && PigMultiplayerController.Instance.isInMatch)
        {
            PigMultiplayerController.Instance.SendUltimateStrike(networkUserIndex, ground);
        }
    }

    // ======================== SHERIFF COWBOY PIG ULTIMATE: SHOWDOWN [Z] ========================

    private void StartShowdown()
    {
        var cfg = PigUltimateSettings.Get().showdown;
        SoundManager.PlayUltimateCue("LassoWhip", transform.position, cfg.activationSoundRange, 0.7f, this);

        if (isNetworkRemote) return; // the ring + target arrive via PR_UltStrike

        // Lasso the nearest enemy in range. No target: tell the player and keep the meter full.
        PigFighter target = null;
        float best = cfg.searchRange;
        if (PigGame.Instance != null)
        {
            var all = PigGame.Instance.allFighters;
            for (int i = 0; i < all.Count; i++)
            {
                PigFighter p = all[i];
                if (p == null || p == this || p.isEliminated || p.isDowned || p.isSkydiving || p.isBattleBusPassenger || IsAlly(p)) continue;
                if (ShowdownRing.IsInAnyDuel(p)) continue;
                float d = Vector3.Distance(p.transform.position, transform.position);
                if (d < best) { best = d; target = p; }
            }
        }
        if (target == null)
        {
            if (!isAI && PigGame.Instance != null)
            {
                PigGame.Instance.announcementText = $"SHOWDOWN: NO ENEMY WITHIN {cfg.searchRange:0}m!";
                PigGame.Instance.announcementTimer = 2f;
            }
            return;
        }

        SpendUltimateAndBroadcast();
        Vector3 center = GroundPointBelow((transform.position + target.transform.position) * 0.5f);
        ShowdownRing.Spawn(this, target, center);
        if (PigMultiplayerController.Instance != null && PigMultiplayerController.Instance.isInMatch)
        {
            PigMultiplayerController.Instance.SendUltimateStrike(networkUserIndex, center, 0f, target.networkUserIndex);
        }
    }

    // ======================== SPOOKY PUMPKIN PIG ULTIMATE: JACK-O'-BARRAGE [Z] ========================

    private void StartJackOBarrage()
    {
        var cfg = PigUltimateSettings.Get().jackOBarrage;
        SoundManager.PlayUltimateCue("Explosion", transform.position, cfg.activationSoundRange, 0.55f, this);
        barrageTimer = cfg.fireDuration;

        if (isNetworkRemote) return; // the aim point arrives via PR_UltStrike

        SpendUltimateAndBroadcast();
        ApplySlowSelf(cfg.selfSlowMultiplier, cfg.fireDuration);

        Vector3 aim = isAI && currentAiTarget != null ? AiPredictedAimPoint(0f, false, 0.6f) : GetAimTargetPoint(cfg.maxAimRange);
        Vector3 flat = aim - transform.position;
        flat.y = 0f;
        if (flat.magnitude > cfg.maxAimRange) aim = transform.position + flat.normalized * cfg.maxAimRange;
        aim = GroundPointBelow(aim);

        JackOBarrage.Spawn(this, aim);
        if (PigMultiplayerController.Instance != null && PigMultiplayerController.Instance.isInMatch)
        {
            PigMultiplayerController.Instance.SendUltimateStrike(networkUserIndex, aim);
        }
    }

    /// <summary>Self-inflicted slow (ignores Untouchable/invulnerability since the pig chose it).</summary>
    private void ApplySlowSelf(float multiplier, float duration)
    {
        slowMultiplier = Mathf.Min(slowTimer > 0f ? slowMultiplier : 1f, multiplier);
        slowTimer = Mathf.Max(slowTimer, duration);
    }

    // ======================== DEEP SEA AQUA PIG ULTIMATE: TSUNAMI [Z] ========================

    private void StartTsunami()
    {
        var cfg = PigUltimateSettings.Get().tsunami;

        // Every machine: the roar cue tells nearby players a wave is coming
        SoundManager.PlayUltimateCue("TsunamiRoar", transform.position, cfg.activationSoundRange, 1f, this);

        if (isNetworkRemote) return; // the wave arrives via PR_UltStrike with the exact origin + direction

        ultCharge = 0f;
        ultKillsCharge = 0;
        if (cfg.rootDuringWindup) ultRootTimer = cfg.windupSeconds;
        isSliding = false;
        BroadcastUltimateActivation();

        Vector3 origin = transform.position;
        float gy = GetGroundHeight(origin, myCollider, 2.5f);
        if (gy > -800f) origin.y = gy;
        float yaw = transform.eulerAngles.y;
        TsunamiWave.Spawn(this, origin, yaw);
        if (PigMultiplayerController.Instance != null && PigMultiplayerController.Instance.isInMatch)
        {
            PigMultiplayerController.Instance.SendUltimateStrike(networkUserIndex, origin, yaw);
        }
    }

    // ======================== CELESTIAL ANGEL PIG ULTIMATE: HEAVEN'S HALO [Z] ========================

    private void StartHeavensHalo()
    {
        var cfg = PigUltimateSettings.Get().heavensHalo;

        // Every machine: audible choir cue + the Angel's one-time lethal save for the Halo's duration
        SoundManager.PlayUltimateCue("DivineChoir", transform.position, cfg.activationSoundRange, 0.72f, this);
        lethalSaveCharges = 1;
        lethalSaveTimer = cfg.duration;

        if (isNetworkRemote) return; // the ring itself arrives via PR_UltStrike at the exact spot

        ultCharge = 0f;
        ultKillsCharge = 0;
        PlayPopAnimation(1.2f, 0.9f);
        BroadcastUltimateActivation();

        Vector3 ground = transform.position;
        float gy = GetGroundHeight(ground, myCollider, 2.5f);
        if (gy > -800f) ground.y = gy;
        HeavensHaloZone.Spawn(this, ground);
        if (PigMultiplayerController.Instance != null && PigMultiplayerController.Instance.isInMatch)
        {
            PigMultiplayerController.Instance.SendUltimateStrike(networkUserIndex, ground);
        }
    }

    private bool ShouldAiUseUltimate()
    {
        float targetDist = currentAiTarget != null && !currentAiTarget.isEliminated
            ? Vector3.Distance(transform.position, currentAiTarget.transform.position) : float.MaxValue;
        switch (abilityType)
        {
            case PigAbilityType.HostileTakeover: return targetDist < 15f || AiUltSupportsTeam();   // Untouchable squad aura
            case PigAbilityType.NitroRam:        return targetDist < 18f;
            case PigAbilityType.BlizzardSlam:    return targetDist < PigUltimateSettings.Get().whiteout.radius * 0.8f || CountEnemiesNearPoint(transform.position, 10f) >= 2 || AiUltSupportsTeam();
            case PigAbilityType.WildWestLasso:   return targetDist < PigUltimateSettings.Get().showdown.searchRange * 0.7f;
            case PigAbilityType.PumpkinBomb:     return targetDist < PigUltimateSettings.Get().jackOBarrage.maxAimRange * 0.75f;
            case PigAbilityType.MinigunSuppression: return AiWantsSiegeMode();
        }
        if (abilityType == PigAbilityType.TidalBubble)
        {
            // Aqua bots launch the wave when an enemy is roughly in front and within its reach
            if (currentAiTarget == null || currentAiTarget.isEliminated) return false;
            Vector3 to = currentAiTarget.transform.position - transform.position;
            to.y = 0f;
            return to.magnitude <= PigUltimateSettings.Get().tsunami.travelDistance * 0.6f &&
                   Vector3.Angle(transform.forward, to) < 25f;
        }
        if (abilityType == PigAbilityType.DivineAscent)
        {
            // Angel bots drop the Halo when hurt in a fight, or to pick up a downed teammate
            float r = PigUltimateSettings.Get().heavensHalo.radius;
            bool hurtInFight = currentHP / Mathf.Max(1f, maxHP) < 0.5f && currentAiTarget != null &&
                               Vector3.Distance(transform.position, currentAiTarget.transform.position) < 15f;
            return hurtInFight || FindNearestDownedAlly(r * 0.8f) != null || AiHurtAllyNear(r * 0.8f, 0.45f);
        }
        if (abilityType == PigAbilityType.AppleRocket)
        {
            // Bots only call the satellite down on a target they can reach
            return currentAiTarget != null && !currentAiTarget.isEliminated && !currentAiTarget.isSkydiving &&
                   Vector3.Distance(transform.position, currentAiTarget.transform.position) <= PigUltimateSettings.Get().satelliteStrike.maxAimRange;
        }
        return true;
    }

    // ======================== AGENT 67 PIG ULTIMATE: SATELLITE STRIKE [Z] ========================

    private void StartSatelliteStrike()
    {
        var cfg = PigUltimateSettings.Get().satelliteStrike;

        // Every machine (including replicas of this pig): audible lock-on cue + enemy marks for the caster and teammates
        satelliteMarkTimer = cfg.markDuration;
        SoundManager.PlaySatelliteLock(transform.position, cfg.activationSoundRange, this);
        PigAbilityVisuals.CreateScanWallVFX(transform.position, cfg.markRange,
            PigAbilityVisuals.SATELLITE_SCAN_WALL_HEIGHT, PigAbilityVisuals.SATELLITE_SCAN_WALL_GROW_SECONDS);

        if (isNetworkRemote) return; // the owner's machine picks the target and replicates it via PR_UltStrike

        ultCharge = 0f;
        ultKillsCharge = 0;
        PlayPopAnimation(1.15f, 0.9f);

        if (PigMultiplayerController.Instance != null && PigMultiplayerController.Instance.isInMatch)
        {
            PigMultiplayerController.Instance.SendPlayerAbility(networkUserIndex, 200 + (int)abilityType);
        }

        if (isAI)
        {
            // Bots drop it straight on their target (the 2s warning circle still gives that target time to dodge)
            Vector3 aim = currentAiTarget != null ? AiPredictedAimPoint(0f, false, 1f) : transform.position + transform.forward * 12f;
            DropSatelliteStrike(SnapStrikePointToGround(aim));
            return;
        }

        isSatelliteTargeting = true;
        satelliteTargetingTimer = cfg.markDuration;
        satelliteAimPoint = ComputeSatelliteAimPoint();
        if (satelliteAimMarker != null) Destroy(satelliteAimMarker);
        satelliteAimMarker = PigAbilityVisuals.CreateSatelliteAimMarker(cfg.radius);
        satelliteAimMarker.transform.position = satelliteAimPoint;
    }

    private void UpdateSatelliteTargeting(float dt)
    {
        satelliteTargetingTimer -= dt;
        satelliteAimPoint = ComputeSatelliteAimPoint();
        if (satelliteAimMarker != null) satelliteAimMarker.transform.position = satelliteAimPoint;

        bool menusOpen = PigGame.Instance != null && (PigGame.Instance.isPaused || PigGame.Instance.isSpectating);
        bool confirm = !menusOpen &&
                       (PigKeybinds.WasKeyCodePressedThisFrame(PigKeybinds.ConfirmAimKey) || PigKeybinds.WasPressedThisFrame(PigBindAction.AbilityUltimate));

        // Confirm with Left-Click or Z; if the aiming window runs out, drop where you're aiming so the ult isn't wasted
        if (confirm || satelliteTargetingTimer <= 0f)
        {
            satelliteConfirmFrame = Time.frameCount; // HandlePlayerInput ignores this frame's click/Z for tackle & ult
            DropSatelliteStrike(satelliteAimPoint);
        }
    }

    private Vector3 ComputeSatelliteAimPoint()
    {
        var cfg = PigUltimateSettings.Get().satelliteStrike;
        Vector3 aim = GetAimTargetPoint(cfg.maxAimRange);
        Vector3 flat = aim - transform.position;
        flat.y = 0f;
        if (flat.magnitude > cfg.maxAimRange)
        {
            aim = transform.position + flat.normalized * cfg.maxAimRange;
        }
        return SnapStrikePointToGround(aim);
    }

    private Vector3 SnapStrikePointToGround(Vector3 p)
    {
        float groundY = GetGroundHeight(new Vector3(p.x, p.y + 20f, p.z), null, 40f);
        if (groundY > -800f) p.y = groundY;
        return p;
    }

    private void DropSatelliteStrike(Vector3 point)
    {
        CancelSatelliteTargeting();
        SatelliteStrikeZone.Spawn(this, point);
        if (PigMultiplayerController.Instance != null && PigMultiplayerController.Instance.isInMatch)
        {
            PigMultiplayerController.Instance.SendUltimateStrike(networkUserIndex, point);
        }
    }

    private void CancelSatelliteTargeting()
    {
        isSatelliteTargeting = false;
        satelliteTargetingTimer = 0f;
        if (satelliteAimMarker != null)
        {
            Destroy(satelliteAimMarker);
            satelliteAimMarker = null;
        }
    }

    private void ActivateAngryPigUltimate()
    {
        isUltimateActive = true;
        ultimateTimer = ULT_DURATION;
        ultCharge = 0f;
        ultKillsCharge = 0;

        // Stats: +75 max HP (and +75 current HP) & +40% damage for the ultimate duration
        // (remember the class max HP to restore afterwards)
        preUltimateMaxHP = maxHP;
        maxHP = preUltimateMaxHP + ANGRY_PIG_BONUS_HP;
        currentHP = Mathf.Min(maxHP, currentHP + ANGRY_PIG_BONUS_HP);

        if (!isNetworkRemote && PigMultiplayerController.Instance != null && PigMultiplayerController.Instance.isInMatch)
        {
            PigMultiplayerController.Instance.SendPlayerAbility(networkUserIndex, 200 + (int)abilityType);
        }

        // Save original Classic Pig visual pose before swapping to Angry Pig
        if (!hasSavedOriginalModelPose && modelVisual != null)
        {
            originalModelVisual = modelVisual;
            originalModelBaseLocalPos = walkAnimBaseSet ? modelBaseLocalPos : modelVisual.localPosition;
            originalModelBaseLocalRot = walkAnimBaseSet ? modelBaseLocalRot : modelVisual.localRotation;
            originalModelBaseLocalScale = walkAnimBaseSet ? modelBaseLocalScale : modelVisual.localScale;
            hasSavedOriginalModelPose = true;
        }

        if (originalModelVisual != null)
        {
            originalModelVisual.gameObject.SetActive(false);
        }

        if (angryPigVisualObj != null)
        {
            Destroy(angryPigVisualObj);
            angryPigVisualObj = null;
        }

        GameObject loadedAngry = PigGame.LoadAbilityModel("angry pig.fbx");
        if (loadedAngry != null)
        {
            // Normalize bounds at world origin with identity rotation so scale/offset match SpawnSingleFighter
            loadedAngry.transform.SetParent(null, false);
            loadedAngry.transform.position = Vector3.zero;
            loadedAngry.transform.rotation = Quaternion.identity;
            loadedAngry.transform.localScale = Vector3.one;

            Bounds b = PigGame.GetModelBounds(loadedAngry);
            float maxDim = Mathf.Max(b.size.x, b.size.y, b.size.z);
            if (maxDim > 0.0001f)
            {
                loadedAngry.transform.localScale = Vector3.one * (2.6f / maxDim);
            }
            b = PigGame.GetModelBounds(loadedAngry);
            Vector3 normPos = new Vector3(-b.center.x, -b.min.y, -b.center.z);
            Vector3 normScale = loadedAngry.transform.localScale;

            Collider[] cols = loadedAngry.GetComponentsInChildren<Collider>(true);
            for (int i = 0; i < cols.Length; i++)
            {
                if (cols[i] != null) Destroy(cols[i]);
            }

            loadedAngry.transform.SetParent(transform, false);
            loadedAngry.transform.localPosition = normPos;
            loadedAngry.transform.localRotation = Quaternion.identity;
            loadedAngry.transform.localScale = normScale;

            angryPigVisualObj = loadedAngry;
            modelVisual = angryPigVisualObj.transform;
            modelBaseLocalPos = normPos;
            modelBaseLocalRot = Quaternion.identity;
            modelBaseLocalScale = normScale;
            walkAnimBaseSet = true;
            RefreshModelRenderers();
        }
        else if (originalModelVisual != null)
        {
            // Fallback if model wasn't found
            originalModelVisual.gameObject.SetActive(true);
        }

        PlayPopAnimation(1.30f, 1.25f);
        CreateShockwaveVisual(transform.position, 3.8f, new Color(1.0f, 0.25f, 0.08f, 0.85f));
        SoundManager.PlayBellySlamBoom(transform.position, this);
    }

    private void UpdateUltimateState()
    {
        ultimateTimer -= Time.deltaTime;
        if (ultimateTimer <= 0f)
        {
            EndUltimateAbility();
        }
    }

    public void EndUltimateAbility()
    {
        if (!isUltimateActive && angryPigVisualObj == null) return;

        isUltimateActive = false;
        ultimateTimer = 0f;

        // Revert max HP back to this class's normal value (e.g. 135 for the Classic tank pig)
        maxHP = preUltimateMaxHP > 0f ? preUltimateMaxHP : 100f;
        if (!isEliminated)
        {
            currentHP = Mathf.Min(currentHP, maxHP);
        }

        if (angryPigVisualObj != null)
        {
            Destroy(angryPigVisualObj);
            angryPigVisualObj = null;
        }

        if (originalModelVisual != null)
        {
            modelVisual = originalModelVisual;
            modelBaseLocalPos = originalModelBaseLocalPos;
            modelBaseLocalRot = originalModelBaseLocalRot;
            modelBaseLocalScale = originalModelBaseLocalScale;
            modelVisual.localPosition = modelBaseLocalPos;
            modelVisual.localRotation = modelBaseLocalRot;
            modelVisual.localScale = modelBaseLocalScale;
            walkAnimBaseSet = true;

            if (!isEliminated && !isBattleBusPassenger)
            {
                modelVisual.gameObject.SetActive(true);
            }
            RefreshModelRenderers();
        }
    }

    private void RefreshModelRenderers()
    {
        if (modelVisual != null)
        {
            modelRenderers = modelVisual.GetComponentsInChildren<Renderer>(true);
        }
        else
        {
            modelRenderers = GetComponentsInChildren<Renderer>(true);
        }

    }

    // ======================== 3D CAMERA CROSSHAIR AIMING MECHANICS ========================

    /// <summary>
    /// Computes the exact 3D world point that this fighter is aiming at.
    /// For the local player, casts a ray directly through the center of the camera crosshair (including vertical pitch!)
    /// with gentle aim-assist onto enemy fighters near the reticle.
    /// </summary>
    public Vector3 GetAimTargetPoint(float maxRange = 65f)
    {
        if (shotOverride) return shotAim;   // replaying (or firing) a captured shot: same aim point on every machine
        if (!isAI && !isNetworkRemote)
        {
            Camera cam = Camera.main;
            if (cam != null)
            {
                Ray ray = cam.ViewportPointToRay(new Vector3(0.5f, 0.5f, 0f));

                // 1. Check if an enemy fighter is near the 3D crosshair ray (subtle magnetic aim assist so fast pigs are aimable!)
                if (PigGame.Instance != null && PigGame.Instance.allFighters != null)
                {
                    PigFighter bestTarget = null;
                    float bestPerpDist = 1.45f;
                    float bestRayDist = maxRange;

                    for (int i = 0; i < PigGame.Instance.allFighters.Count; i++)
                    {
                        PigFighter f = PigGame.Instance.allFighters[i];
                        if (f == null || f == this || f.isEliminated || f.isSkydiving || f.isBattleBusPassenger || IsAlly(f)) continue;

                        Vector3 enemyCenter = f.transform.position + Vector3.up * 0.85f;
                        Vector3 toEnemy = enemyCenter - ray.origin;
                        float alongRay = Vector3.Dot(toEnemy, ray.direction);
                        if (alongRay < 2.0f || alongRay > maxRange) continue;

                        Vector3 closestOnRay = ray.origin + ray.direction * alongRay;
                        float perpDist = Vector3.Distance(enemyCenter, closestOnRay);
                        if (perpDist < bestPerpDist && alongRay < bestRayDist)
                        {
                            bestPerpDist = perpDist;
                            bestRayDist = alongRay;
                            bestTarget = f;
                        }
                    }

                    if (bestTarget != null)
                    {
                        return bestTarget.transform.position + Vector3.up * 0.75f;
                    }
                }

                // 2. Raycast against world geometry (terrain, houses, obstacles) along the camera crosshair ray
                if (s_AimRayMask == -1) s_AimRayMask = ~LayerMask.GetMask("Ignore Raycast");   // cached: GetMask allocates
                int hitCount = Physics.RaycastNonAlloc(ray, sharedRaycastHits, maxRange, s_AimRayMask, QueryTriggerInteraction.Ignore);
                float closestDist = maxRange;
                Vector3 hitPoint = ray.origin + ray.direction * maxRange;
                bool foundHit = false;

                for (int i = 0; i < hitCount; i++)
                {
                    RaycastHit h = sharedRaycastHits[i];
                    if (h.collider == null) continue;
                    if (h.collider == myCollider || h.collider.transform.IsChildOf(transform)) continue;
                    if (h.distance < 1.8f) continue; // Ignore anything behind the player's own back
                    if (h.distance < closestDist)
                    {
                        closestDist = h.distance;
                        hitPoint = h.point;
                        foundHit = true;
                    }
                }

                if (foundHit) return hitPoint;
                return ray.origin + ray.direction * maxRange;
            }
        }

        if (isAI && currentAiTarget != null && !currentAiTarget.isEliminated)
        {
            return AiAimTargetPoint();   // lead + skill-based aim error (PigBotBrain.cs)
        }

        // Remote player (only when nothing replayed the exact shot): the replicated crosshair look direction
        if (isNetworkRemote) return GetReplicatedAimPoint(maxRange);
        Quaternion aimRot = Quaternion.Euler(Mathf.Clamp(lookPitch - 14f, -35f, 35f), transform.eulerAngles.y, 0f);
        return transform.position + Vector3.up * 1.1f + (aimRot * Vector3.forward) * 28f;
    }

    public Vector3 GetAimDirection(Vector3 spawnPos, float maxRange = 65f)
    {
        Vector3 targetPoint = GetAimTargetPoint(maxRange);
        Vector3 delta = targetPoint - spawnPos;
        if (delta.sqrMagnitude < 0.25f)
        {
            return transform.forward;
        }
        return delta.normalized;
    }

    /// <summary>
    /// Computes a ballistic launch velocity from spawnPos so a gravity-affected projectile (Pumpkin Bomb, Holiday Present)
    /// lands accurately at the aimed 3D crosshair point!
    /// </summary>
    public Vector3 CalculateBallisticVelocity(Vector3 spawnPos, Vector3 targetPoint, float baseSpeed, float maxDist = 42f)
    {
        Vector3 toTarget = targetPoint - spawnPos;
        Vector3 horiz = new Vector3(toTarget.x, 0f, toTarget.z);
        float horizDist = Mathf.Clamp(horiz.magnitude, 2.5f, maxDist);
        Vector3 horizDir = horiz.sqrMagnitude > 0.001f ? horiz.normalized : transform.forward;

        float flightTime = Mathf.Clamp(horizDist / Mathf.Max(8f, baseSpeed), 0.18f, 1.85f);
        float g = Mathf.Abs(Physics.gravity.y);
        float vy = (toTarget.y / flightTime) + (0.5f * g * flightTime);
        vy = Mathf.Clamp(vy, -12f, 18f);

        float vx = horizDist / flightTime;
        return (horizDir * vx) + (Vector3.up * vy);
    }

    // --- Ability 1: Mega Belly Slam ---
    private void StartBellySlam()
    {
        isSlamming = true;
        slamTimer = 0.6f;
        verticalVelocity = 11.0f;
        isGrounded = false;
        PlayPopAnimation(1.35f, 0.7f);
        SoundManager.PlayBellySlamLaunch(transform.position, this);
    }

    private void UpdateBellySlamTimer()
    {
        slamTimer -= Time.deltaTime;
        if (slamTimer <= 0.25f)
        {
            verticalVelocity = -26f; // Rapid downward impact
        }
    }

    private void TriggerBellySlamImpact()
    {
        PigAbilityVisuals.CreateSeismicSlamVFX(transform.position, 9.5f);
        SoundManager.PlayBellySlamBoom(transform.position, this);

        if (PigGame.Instance != null && PigGame.Instance.allFighters != null)
        {
            var allPigs = PigGame.Instance.allFighters;
            for (int i = 0; i < allPigs.Count; i++)
            {
                PigFighter p = allPigs[i];
                if (p == null || p == this || p.isEliminated || p.isSkydiving || p.isBattleBusPassenger || IsAlly(p)) continue;
                float vertDiff = Mathf.Abs(p.transform.position.y - transform.position.y);
                if (vertDiff > 3.2f) continue;
                float dist = Vector3.Distance(transform.position, p.transform.position);
                if (dist < 7.5f)
                {
                    Vector3 knockDir = (p.transform.position - transform.position).normalized;
                    knockDir.y = 0.5f;
                    float falloff = 1f - (dist / 7.5f);
                    p.TakeDamage(PigAbilityStats.BellySlamDamage * falloff, knockDir, PigAbilityStats.BellySlamForce * falloff, this, cause: PigKillCause.Ability); // Mega Belly Slam (rebalance: 42 -> 36)
                }
            }
        }
    }

    // --- Ability 2: Nitro Turbo Ram ---
    private void StartNitroRam()
    {
        isNitroRamming = true;
        nitroTimer = PigAbilityStats.NitroDuration;
        currentAttackHitTargets.Clear();
        PlayPopAnimation(0.9f, 1.35f);
        SoundManager.PlayNitroRam(transform.position, this);

        if (nitroBoostersObj != null) Destroy(nitroBoostersObj);
        nitroBoostersObj = PigAbilityVisuals.AttachNitroBoosters(this);
    }

    private void EndNitroRam()
    {
        if (!isNitroRamming && nitroBoostersObj == null) return;
        isNitroRamming = false;
        currentAttackHitTargets.Clear();
        if (nitroBoostersObj != null)
        {
            Destroy(nitroBoostersObj);
            nitroBoostersObj = null;
        }
    }

    private void UpdateNitroRamState()
    {
        nitroTimer -= Time.deltaTime;

        // Exhaust flame trail
        CreateTrailSpark(transform.position + Vector3.up * 0.4f - transform.forward * 1.0f);

        // Ram hit (accurate 3D hitbox & single hit per target)
        CheckMeleeHit(2.65f, 55f, PigAbilityStats.NitroRamDamage, PigAbilityStats.NitroRamForce, PigKillCause.Ability); // Turbo Nitro Ram (rebalance: 44 -> 38)

        if (nitroTimer <= 0f)
        {
            EndNitroRam();
        }
    }

    // --- Ability 3: Cursed Pumpkin Bomb (Direct 3D Crosshair Aim: flies straight, bursts on impact) ---
    private void FirePumpkinBomb()
    {
        Vector3 spawnPos = ShotPos + ShotFwd * 2.1f + Vector3.up * 1.25f;
        Vector3 aimDir = GetAimDirection(spawnPos, 60f);
        Vector3 launchVel = aimDir * 30f;

        GameObject bomb = new GameObject("CursedPumpkinBomb");
        bomb.transform.position = spawnPos;
        bomb.transform.rotation = launchVel.sqrMagnitude > 0.1f ? Quaternion.LookRotation(launchVel.normalized) : transform.rotation;
        bomb.transform.localScale = Vector3.one * 1.15f;

        PigAbilityVisuals.BuildPumpkinModel(bomb);

        SphereCollider col = bomb.AddComponent<SphereCollider>();
        col.radius = 0.6f;

        Rigidbody rb = bomb.AddComponent<Rigidbody>();
        rb.useGravity = false;                                     // straight line, no arc
        rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
        rb.linearVelocity = launchVel;
        rb.angularVelocity = new Vector3(0f, 0f, 10f);             // spins around its flight axis (looks good, path stays straight)

        ArenaProjectile proj = bomb.AddComponent<ArenaProjectile>();
        proj.Init(this, PigAbilityStats.PumpkinDamage, PigAbilityStats.PumpkinForce, PigAbilityStats.PumpkinRadius, new Color(1f, 0.45f, 0.05f), true);
        SoundManager.PlayMissileLaunch(transform.position, this);
    }

    // --- Ability 4: Golden Apple Missile (67 Pig — Direct 3D Crosshair Aim!) ---
    private void FireAppleRocket()
    {
        Vector3 spawnPos = ShotPos + ShotFwd * 2.3f + Vector3.up * 1.15f;
        Vector3 aimDir = GetAimDirection(spawnPos, 75f);

        GameObject rocket = new GameObject("GoldenAppleRocket");
        rocket.transform.position = spawnPos;
        rocket.transform.rotation = Quaternion.LookRotation(aimDir);
        rocket.transform.localScale = Vector3.one * 1.2f;

        PigAbilityVisuals.BuildRocketModel(rocket);

        CapsuleCollider col = rocket.AddComponent<CapsuleCollider>();
        col.direction = 2; // Z-axis forward
        col.radius = 0.35f;
        col.height = 1.8f;

        Rigidbody rb = rocket.AddComponent<Rigidbody>();
        rb.useGravity = false;
        rb.linearVelocity = aimDir * 38f;

        ArenaProjectile proj = rocket.AddComponent<ArenaProjectile>();
        proj.Init(this, PigAbilityStats.RocketDamage, PigAbilityStats.RocketForce, PigAbilityStats.RocketRadius, new Color(1f, 0.85f, 0.15f), false);
        SoundManager.PlayMissileLaunch(transform.position, this);
    }

    // --- Ability 5: Wild West Lasso (Direct 3D Crosshair Aim!) ---
    private void StartWildWestLasso()
    {
        Vector3 spawnPos = ShotPos + ShotFwd * 1.8f + Vector3.up * 1.05f;
        Vector3 aimDir = GetAimDirection(spawnPos, 45f);

        GameObject lassoObj = new GameObject("WildWestLasso");
        lassoObj.transform.position = spawnPos;
        lassoObj.transform.rotation = Quaternion.LookRotation(aimDir);
        lassoObj.transform.localScale = Vector3.one * 1.3f;

        PigAbilityVisuals.BuildLassoModel(lassoObj);

        SphereCollider col = lassoObj.AddComponent<SphereCollider>();
        col.radius = 0.6f;

        Rigidbody rb = lassoObj.AddComponent<Rigidbody>();
        rb.useGravity = false;
        rb.linearVelocity = aimDir * 30f;

        LassoProjectile lasso = lassoObj.AddComponent<LassoProjectile>();
        lasso.Init(this, PigAbilityStats.LassoDamage, PigAbilityStats.LassoRange);
        SoundManager.PlayLassoWhip(transform.position, this);
    }

    // --- Ability 6: Holiday Present (Christmas Pig — Direct 3D Crosshair Aim: flies straight, bursts on impact) ---
    private void FirePresentMortar()
    {
        Vector3 spawnPos = ShotPos + ShotFwd * 2.1f + Vector3.up * 1.25f;
        Vector3 aimDir = GetAimDirection(spawnPos, 60f);
        Vector3 launchVel = aimDir * 28f;

        GameObject presentObj = new GameObject("HolidayPresentBomb");
        presentObj.transform.position = spawnPos;
        presentObj.transform.rotation = launchVel.sqrMagnitude > 0.1f ? Quaternion.LookRotation(launchVel.normalized) : transform.rotation;
        presentObj.transform.localScale = Vector3.one * 1.25f;

        PigAbilityVisuals.BuildHolidayPresentModel(presentObj);

        BoxCollider col = presentObj.AddComponent<BoxCollider>();
        col.size = Vector3.one * 0.95f;

        Rigidbody rb = presentObj.AddComponent<Rigidbody>();
        rb.useGravity = false;                                     // straight line, no arc
        rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
        rb.linearVelocity = launchVel;
        rb.angularVelocity = new Vector3(0f, 0f, 12f);             // spins around its flight axis

        HolidayPresentBomb bomb = presentObj.AddComponent<HolidayPresentBomb>();
        bomb.Init(this, PigAbilityStats.PresentDamage, PigAbilityStats.PresentForce, PigAbilityStats.PresentRadius);
        SoundManager.PlayHolidayJingle(transform.position, this);
    }

    // --- Ability 8: Tidal Bubble Torpedo (Aqua Pig — Direct 3D Crosshair Aim!) ---
    private void FireTidalBubble()
    {
        Vector3 spawnPos = ShotPos + ShotFwd * 2.2f + Vector3.up * 1.2f;
        Vector3 aimDir = GetAimDirection(spawnPos, 60f);

        GameObject bubble = new GameObject("TidalBubbleTorpedo");
        bubble.transform.position = spawnPos;
        bubble.transform.rotation = Quaternion.LookRotation(aimDir);
        bubble.transform.localScale = Vector3.one * 1.25f;

        PigAbilityVisuals.BuildTidalBubbleModel(bubble);

        SphereCollider col = bubble.AddComponent<SphereCollider>();
        col.radius = 0.55f;

        Rigidbody rb = bubble.AddComponent<Rigidbody>();
        rb.useGravity = false;
        rb.linearVelocity = aimDir * 24f;

        // Lower damage than a rocket, but a wide splash and the biggest knockback of any projectile (knocks rivals out of cover)
        ArenaProjectile proj = bubble.AddComponent<ArenaProjectile>();
        proj.Init(this, PigAbilityStats.BubbleDamage, PigAbilityStats.BubbleForce, PigAbilityStats.BubbleRadius, new Color(0.25f, 0.75f, 1f), false, ArenaProjectile.TrailStyle.Bubbles);
        SoundManager.PlayMissileLaunch(transform.position, this);
    }

    // --- Ability 9: Hostile Takeover (Boss Pig — fan of 3 exploding money bags, 3D Crosshair Ballistic Aim!) ---
    private void ThrowMoneyBagBarrage()
    {
        Vector3 aimTarget = GetAimTargetPoint(40f);
        float[] fanAngles = { -14f, 0f, 14f };   // PigAbilityStats.MoneyBagCount bags

        for (int i = 0; i < fanAngles.Length; i++)
        {
            Quaternion fanRot = Quaternion.Euler(0f, fanAngles[i], 0f);
            Vector3 spawnPos = ShotPos + (fanRot * ShotFwd) * 1.9f + Vector3.up * 1.3f;
            Vector3 fanTarget = ShotPos + fanRot * (aimTarget - ShotPos);
            Vector3 launchVel = CalculateBallisticVelocity(spawnPos, fanTarget, 22f, 36f);

            GameObject bag = new GameObject("BossMoneyBag");
            bag.transform.position = spawnPos;
            bag.transform.rotation = launchVel.sqrMagnitude > 0.1f ? Quaternion.LookRotation(launchVel.normalized) : transform.rotation;
            bag.transform.localScale = Vector3.one * 0.95f;

            PigAbilityVisuals.BuildMoneyBagModel(bag);

            SphereCollider col = bag.AddComponent<SphereCollider>();
            col.radius = 0.5f;

            Rigidbody rb = bag.AddComponent<Rigidbody>();
            rb.linearVelocity = launchVel;
            rb.angularVelocity = new Vector3(UnityEngine.Random.Range(-3f, 3f), 8f, UnityEngine.Random.Range(-3f, 3f));

            ArenaProjectile proj = bag.AddComponent<ArenaProjectile>();
            proj.Init(this, PigAbilityStats.MoneyBagDamage, PigAbilityStats.MoneyBagForce, PigAbilityStats.MoneyBagRadius, new Color(1f, 0.82f, 0.25f), false, ArenaProjectile.TrailStyle.Coins);
        }
        SoundManager.PlayMissileLaunch(transform.position, this);
    }

    // --- Ability 7: Divine Ascent & Holy Smite ---
    private void StartDivineAscent()
    {
        isDivineAscending = true;
        isDivingSmite = false;
        divineTimer = 2.8f;
        verticalVelocity = 15.5f;
        isGrounded = false;

        PlayPopAnimation(0.9f, 1.4f);
        SoundManager.PlayDivineChoir(transform.position, this);

        if (divineWingsObj != null) Destroy(divineWingsObj);
        divineWingsObj = PigAbilityVisuals.AttachDivineWings(this);
    }

    private void UpdateDivineAscent(float move, float strafe)
    {
        divineTimer -= Time.deltaTime;

        if (isDivingSmite)
        {
            verticalVelocity = -28f;
            CreateTrailSpark(transform.position + Vector3.up * 0.5f);
            return;
        }

        // Winged Glide: smooth air control and gentle descent
        if (verticalVelocity < -2.8f)
        {
            verticalVelocity = -2.8f;
        }

        externalVelocity += (transform.forward * Mathf.Clamp01(move) + transform.right * strafe) * (8.5f * Time.deltaTime);

        if (UnityEngine.Random.value > 0.6f)
        {
            CreateTrailSpark(transform.position + Vector3.up * 1.2f + UnityEngine.Random.insideUnitSphere * 0.6f);
        }

        if (divineTimer <= 0f)
        {
            StartDivineDiveSmite();
        }
    }

    public void StartDivineDiveSmite()
    {
        if (!isDivineAscending || isDivingSmite) return;
        isDivingSmite = true;
        verticalVelocity = -28f;
        PlayPopAnimation(1.3f, 0.7f);
        SoundManager.PlayBellySlamLaunch(transform.position, this);
    }

    private void TriggerDivineSmite()
    {
        isDivineAscending = false;
        isDivingSmite = false;

        if (divineWingsObj != null)
        {
            Destroy(divineWingsObj);
            divineWingsObj = null;
        }

        PigAbilityVisuals.CreateDivineSmiteVFX(transform.position, 8.5f);
        SoundManager.PlayBellySlamBoom(transform.position, this);
        SoundManager.PlayDivineChoir(transform.position, this);


        if (PigGame.Instance != null && PigGame.Instance.allFighters != null)
        {
            var allPigs = PigGame.Instance.allFighters;
            for (int i = 0; i < allPigs.Count; i++)
            {
                PigFighter p = allPigs[i];
                if (p == null || p == this || p.isEliminated || p.isSkydiving || p.isBattleBusPassenger || IsAlly(p)) continue;
                float vertDiff = Mathf.Abs(p.transform.position.y - transform.position.y);
                if (vertDiff > 3.8f) continue;
                float dist = Vector3.Distance(transform.position, p.transform.position);
                if (dist < 8.5f)
                {
                    Vector3 knockDir = (p.transform.position - transform.position).normalized;
                    knockDir.y = 0.6f;
                    float falloff = 1f - (dist / 8.5f);
                    p.TakeDamage(PigAbilityStats.HolySmiteDamage * falloff, knockDir, PigAbilityStats.HolySmiteForce * falloff, this, cause: PigKillCause.Ability, hitKind: PigHitKind.Melee); // Holy Smite (rebalance: 20 -> 26)
                }
            }
        }
    }

    private void CheckMeleeHit(float radius, float maxAngle, float damage, float force, PigKillCause cause = PigKillCause.Tackle)
    {
        if (isSkydiving || isBattleBusPassenger) return;
        if (PigGame.Instance == null || PigGame.Instance.allFighters == null) return;

        // Forward snout/body hitbox center + generous body-capsule hurtbox check
        Vector3 snoutOrigin = transform.position + transform.forward * 1.1f + Vector3.up * 0.65f;
        Vector3 bodyOrigin = transform.position + Vector3.up * 0.65f;
        var allPigs = PigGame.Instance.allFighters;

        for (int i = 0; i < allPigs.Count; i++)
        {
            PigFighter p = allPigs[i];
            if (p == null || p == this || p.isEliminated || p.isSkydiving || p.isBattleBusPassenger || IsAlly(p)) continue;
            if (currentAttackHitTargets.Contains(p)) continue;

            Vector3 targetBody = p.transform.position + Vector3.up * 0.65f;
            Vector3 fullOffset = targetBody - bodyOrigin;
            if (Mathf.Abs(fullOffset.y) > 2.25f) continue;

            Vector3 horizToTarget = new Vector3(fullOffset.x, 0f, fullOffset.z);
            float horizDist = horizToTarget.magnitude;
            float snoutDist = Vector3.Distance(snoutOrigin, targetBody);

            // Hit if inside the forward snout hurtbox sphere OR inside the forward tackle cone
            bool hitBySnoutSphere = snoutDist <= (radius * 0.72f + 0.55f);
            bool hitByCone = false;
            if (horizDist <= radius + 0.45f)
            {
                float angle = horizDist > 0.05f
                    ? Vector3.Angle(transform.forward, horizToTarget.normalized)
                    : 0f;
                if (angle <= maxAngle + 16f || horizDist <= 1.25f)
                {
                    hitByCone = true;
                }
            }

            if (hitBySnoutSphere || hitByCone)
            {
                currentAttackHitTargets.Add(p);
                Vector3 pushHoriz = horizDist > 0.05f ? horizToTarget.normalized : transform.forward;
                Vector3 knockDir = (pushHoriz + Vector3.up * 0.35f).normalized;
                p.TakeDamage(damage, knockDir, force, this, cause: cause, hitKind: PigHitKind.Melee);
                if (p.WasParriedBy(this)) return;   // parried: my swing / ram is over
                SoundManager.PlayTackleHit(p.transform.position, this);
            }
        }
    }

    // ======================== LOOT CHEST INTERACTION (HOLD [F] TO OPEN) ========================

    public void CancelChestOpenHold()
    {
        activeOpeningChest = null;
        chestOpenProgress = 0f;
    }

    private void UpdateChestInteraction()
    {
        if (isBattleBusPassenger || isSkydiving || isEliminated ||
            (PigGame.Instance != null && (PigGame.Instance.isPaused || PigGame.Instance.isSpectating || PigGame.Instance.matchEnded)))
        {
            nearestUnopenedChest = null;
            nearestDownedAlly = null;
            nearestRideableCar = null;
            reviveProgress = 0f;
            CancelChestOpenHold();
            return;
        }

        // A downed teammate in range takes priority over chests for [F], then hopping on a teammate's Derby car
        bool revivePriority = UpdateReviveInteraction();
        if (revivePriority) nearestRideableCar = null;
        if (revivePriority || UpdateHoodRideInteraction())
        {
            nearestUnopenedChest = null;
            CancelChestOpenHold();
            return;
        }

        UpdatePendingChestOpen();
        nearestUnopenedChest = (BlitzIslandGenerator.Instance != null)
            ? BlitzIslandGenerator.Instance.FindNearestUnopenedChest(transform.position, PigLootChest.INTERACT_RANGE)
            : null;

        if (nearestUnopenedChest == null || nearestUnopenedChest.isOpened ||
            isTackling || isNitroRamming || isSlamming || isDivineAscending || isBlocking)
        {
            CancelChestOpenHold();
            return;
        }

        bool holdF = !IsUsingItem && PigKeybinds.IsPressed(PigBindAction.Interact);
        if (!holdF)
        {
            // Releasing F early resets progress to zero immediately (does not pause/resume)
            CancelChestOpenHold();
            return;
        }

        if (activeOpeningChest != nearestUnopenedChest)
        {
            activeOpeningChest = nearestUnopenedChest;
            chestOpenProgress = 0f;
        }

        chestOpenProgress += Time.deltaTime;
        if (chestOpenProgress >= PigLootChest.HOLD_DURATION)
        {
            PigLootChest openedChest = activeOpeningChest;
            if (openedChest != null && !openedChest.isOpened)
            {
                // Looks like it's opening right away; locked (can't be re-held) until the host answers.
                // Set before Request: on the host the answer comes back inside Request.
                PendingOpenChest = openedChest;
                pendingChestOpenSince = Time.time;
                openedChest.SetOpeningPending(true);
                if (!PigInventoryWorld.Ensure().Request(this, PigInventoryCommand.OpenChest, openedChest.chestIndex))
                {
                    // Another inventory transaction (e.g. a pickup) is in flight: keep the bar full and try again next frame
                    openedChest.SetOpeningPending(false);
                    PendingOpenChest = null;
                    chestOpenProgress = PigLootChest.HOLD_DURATION;
                    return;
                }
                PlayPopAnimation(1.22f, 0.86f);
            }
            CancelChestOpenHold();
            nearestUnopenedChest = null;
        }
    }

    // ---- Chest open waiting for the host ----
    private const float CHEST_PENDING_TIMEOUT = 4f;   // safety: un-lock the chest visual if the host never answers
    public PigLootChest PendingOpenChest { get; private set; }
    private float pendingChestOpenSince;

    private void UpdatePendingChestOpen()
    {
        if (PendingOpenChest == null) return;
        if (PendingOpenChest.isOpened) { PendingOpenChest = null; return; }   // the world event got here first
        if (Time.time - pendingChestOpenSince > CHEST_PENDING_TIMEOUT)
        {
            PendingOpenChest.SetOpeningPending(false);
            PendingOpenChest = null;
        }
    }

    /// <summary>The host answered our OpenChest. Accepted: open it now (don't wait for the world event). Rejected: roll back.</summary>
    public void CompleteChestOpen(int chestIndex, bool accepted, int reason)
    {
        PigLootChest chest = BlitzIslandGenerator.Instance != null ? BlitzIslandGenerator.Instance.GetChestByIndex(chestIndex) : null;
        if (PendingOpenChest == chest) PendingOpenChest = null;
        if (chest == null) return;
        if (accepted) { chest.MarkOpened(true); return; }
        chest.SetOpeningPending(false);
        if (reason == PigInventoryWorld.ChestRejectAlreadyOpened) { chest.MarkOpened(); ShowInventoryMessage("ALREADY OPENED"); }
        else if (reason == PigInventoryWorld.ChestRejectTooFar) ShowInventoryMessage("TOO FAR");
        else if (reason == PigInventoryWorld.ChestRejectBlocked) ShowInventoryMessage("CAN'T REACH");
        else ShowInventoryMessage("CAN'T OPEN");
    }

    // ======================== DAMAGE & KNOCKBACK ========================

    /// <summary>Attacker-side multipliers, applied once on the attacker's machine before the hit is replicated.</summary>
    private float ApplyAttackerDamageBonuses(float amount, PigFighter attacker)
    {
        if (attacker == null || attacker == this) return amount;
        if (attacker.isUltimateActive) amount *= ANGRY_PIG_DAMAGE_MULTIPLIER;
        // Showdown: Sheriff +25% vs the lassoed target. Jack-o'-Barrage: +15% from the Pumpkin's teammates.
        amount *= ShowdownRing.GetSheriffDamageMultiplier(attacker, this);
        // Recon Pulse mark: +15% from anyone while marked
        if (reconMarkTimer > 0f && !IsAlly(attacker)) amount *= 1f + RECON_MARK_DAMAGE_BONUS;
        if (vulnerableTimer > 0f && attacker.teamId == vulnerableToTeamId && attacker.abilityType != PigAbilityType.PumpkinBomb)
        {
            amount *= 1f + PigUltimateSettings.Get().jackOBarrage.vulnerabilityBonus;
        }
        return amount;
    }

    public void TakeDamage(float amount, Vector3 knockDir, float baseForce, PigFighter attacker, bool fromNetwork = false,
        PigKillCause cause = PigKillCause.Unknown, PigHitKind hitKind = PigHitKind.Normal,
        bool resolveRequest = false, bool netBlocked = false, int srcId = 0)
    {
        // fromNetwork + resolveRequest: I own this pig and am resolving an attacker's PR_HitReq (block / parry decided here).
        // fromNetwork only: a resolved result from the pig's owner; netBlocked says whether it was blocked.
        // The storm is true damage: no i-frames, drop states, shields-up abilities or ultimates escape it, otherwise a pig
        // stuck in one of those states outlasts everyone once the circle has fully closed.
        bool stormDamage = cause == PigKillCause.Storm;
        if (isEliminated || isBattleBusPassenger || (isSkydiving && !stormDamage)) return;

        // Phantom Phase / Dodge Roll: completely untouchable (shown as IMMUNE to the attacker and to me)
        if (invulnerableTimer > 0f && !stormDamage)
        {
            if (attacker != null && attacker != this && amount > 0f) PigCombatFeedback.ReportImmuneHit(this, attacker);
            return;
        }

        // In multiplayer, the attacker's own machine is authoritative for its hits and replicates them via PR_TakeDamage.
        // Hits simulated locally by a remote attacker's replica (re-played tackles, projectiles, slams) are ignored,
        // otherwise every hit would be applied twice.
        bool inNetworkMatch = PigMultiplayerController.Instance != null && PigMultiplayerController.Instance.isInMatch;
        if (!fromNetwork && inNetworkMatch && attacker != null && attacker.isNetworkRemote) return;

        // Showdown: true 1v1. Nothing crosses the ring in either direction.
        if (ShowdownRing.BlocksDamage(attacker, this)) return;

        // Victim-side resolution: a pig another machine owns (remote player, or the host's bot on a client) decides its
        // own block / parry with its real input, then broadcasts the result. Attacker bonuses are applied here, once.
        if (!fromNetwork && inNetworkMatch && isNetworkRemote && attacker != null && attacker != this)
        {
            PigParryNet.SendHitRequest(this, attacker, ApplyAttackerDamageBonuses(amount, attacker), knockDir, baseForce, cause, hitKind, srcId);
            return;
        }

        // Parry (first moments of a block): melee / projectiles do nothing to me and the attacker pays for it.
        // Only the pig's owner decides (local hit, or resolving a request with a small latency grace).
        if (hitKind != PigHitKind.Normal && (!fromNetwork || resolveRequest) && TryParryHit(attacker, hitKind, knockDir, resolveRequest))
        {
            PigParryNet.BroadcastParry(this, attacker, hitKind);
            return;
        }

        // Getting hit/interrupted while holding F to open a chest immediately resets progress to zero
        if (amount > 0f)
        {
            CancelChestOpenHold();
            CancelItemChannel();
        }

        // Classic Pig Angry Ultimate grants +40% damage on all attacks (see ANGRY_PIG_DAMAGE_MULTIPLIER)
        if (attacker != null && attacker != this && !IsAlly(attacker) && attacker.HasUltimate && !attacker.IsUltimateInProgress)
        {
            attacker.AddUltimateCharge(amount * PigUltimateSettings.Get().charge.chargePercentPerDamage);
        }
        if (!fromNetwork) amount = ApplyAttackerDamageBonuses(amount, attacker);

        // Replicate the pre-shield values so each machine applies the shield reduction exactly once
        float replicatedAmount = amount;
        float replicatedForce = baseForce;

        // If Holy Shield / Secondary Defensive Ability is active, absorb 60% of incoming damage and 60% of knockback
        // (rebalance: knockback used to be fully blocked)
        if (isHolyShieldActive && !stormDamage)
        {
            amount *= PigAbilityStats.HolyShieldDamageTaken;
            baseForce *= PigAbilityStats.HolyShieldDamageTaken;
        }

        if (ItemBubbleRemaining > 0f && !stormDamage)
        {
            amount *= 1f - PigInventorySettings.BubbleReduction;
            baseForce *= 1f - PigInventorySettings.BubbleReduction;
        }

        // War Pig Siege Mode: front plating, planted (no knockback).
        if (siegeTimer > 0f) { amount *= SiegeDamageMultiplier(attacker); baseForce = 0f; }

        // Untouchable (Boss ult): immune to knockback
        if (untouchableTimer > 0f) baseForce = 0f;

        // Ultimate damage modifiers (Halo, Untouchable + its squad aura, Whiteout frost armor): applied on every machine, once
        if (!stormDamage) amount *= GetUltimateDamageTakenMultiplier();

        // Block: last reduction before shield points / HP (order documented in PigBlock.cs). Storm / fall are never blocked.
        // The owner decides; everyone else follows its replicated verdict so all machines apply the same amount.
        // (Zones like fire trails / Whiteout damage each machine's own pigs with fromNetwork: those owners decide too.)
        bool blockedHit = (fromNetwork && !resolveRequest && isNetworkRemote)
            ? netBlocked && amount > 0f
            : isBlocking && !isDowned && amount > 0f && attacker != null && attacker != this;
        if (blockedHit)
        {
            amount = ApplyBlockToHit(amount, ref baseForce, attacker, hitKind);
        }

        if (isDowned)
        {
            // Downed pigs lose their separate "downed HP" pool; knockback is reduced while crawling
            downedHealth = Mathf.Max(0f, downedHealth - amount);
            baseForce *= 0.3f;
        }
        float shieldDamage = 0f;   // inventory shield points this hit removed
        bool shieldBroke = false;
        if (!isDowned)
        {
            float shieldBefore = shieldPoints;
            shieldDamage = Mathf.Min(shieldPoints, amount);
            shieldPoints -= shieldDamage;
            currentHP = Mathf.Max(0f, currentHP - (amount - shieldDamage));
            PigBotStats.RecordDamage(attacker, this, amount);
            shieldBroke = shieldBefore > 0f && shieldDamage > 0f && shieldPoints <= 0.001f;
        }
        float hpDamage = amount - shieldDamage;   // HP (or downed HP) this hit removed

        if (shieldBroke) PlayShieldBreakFx(attacker);

        // Fortnite-style damage numbers + hit marker for hits the local player lands
        if (attacker != null && attacker != this && amount > 0f && PigGame.Instance != null
            && attacker == PigGame.Instance.playerFighter && !attacker.IsAlly(this))
        {
            bool lethal = isDowned ? downedHealth <= 0f : (currentHP <= 0f && !(lethalSaveCharges > 0 && lethalSaveTimer > 0f));
            PigGame.Instance.playerMatchDamage += amount;
            PigCombatFeedback.ReportDamageDealt(this, shieldDamage, hpDamage, blockedHit, lethal);
        }
        if (amount > 0f && PigGame.Instance != null && this == PigGame.Instance.playerFighter)
            PigGame.Instance.RecordLocalDamageTaken(attacker, cause, amount);
        if (PigTraining.Active != null) PigTraining.Active.NotifyDamage(this, attacker, cause, amount, blockedHit);   // results screen: damage taken + recap
        // ...and what the local player feels when they are the one getting hit
        if (amount > 0f && PigGame.Instance != null && this == PigGame.Instance.playerFighter && attacker != null && attacker != this)
        {
            PigCombatFeedback.ReportDamageTaken(shieldDamage, hpDamage, blockedHit);
        }

        float damageRatio = (maxHP - currentHP) / maxHP;
        float knockbackMultiplier = 1.0f + (damageRatio * 2.4f);
        float totalForce = baseForce * knockbackMultiplier;

        if (totalForce > 0.01f)
        {
            externalVelocity += knockDir * totalForce;
            if (knockDir.y > 0.1f)
            {
                verticalVelocity = knockDir.y * totalForce * 0.7f;
                isGrounded = false;
            }
        }

        FlashDamage();

        if (attacker != null && attacker != this)
        {
            aiLastHurtTime = Time.time;
            lastAttacker = attacker;
            lastAttackerName = attacker.fighterName;
            lastDamageCause = cause;
        }
        else if (cause != PigKillCause.Unknown)
        {
            lastDamageCause = cause; // storm, bumper
        }

        // Broadcast the resolved hit: my own hits on pigs I own, or a request I just resolved for my pig
        if (inNetworkMatch && attacker != null && (resolveRequest || (!fromNetwork && !attacker.isNetworkRemote)))
        {
            PigMultiplayerController.Instance.SendPlayerDamage(networkUserIndex, replicatedAmount, knockDir, replicatedForce, attacker.networkUserIndex, cause, blockedHit);
        }

        if (isDowned)
        {
            if (downedHealth <= 0f) EliminatePig(fromNetwork); // finished off while downed
            return;
        }

        if (currentHP <= 0f)
        {
            // Heaven's Halo: the Angel survives one lethal hit
            if (lethalSaveCharges > 0 && lethalSaveTimer > 0f)
            {
                lethalSaveCharges = 0;
                currentHP = Mathf.Max(1f, PigUltimateSettings.Get().heavensHalo.lethalSaveHP);
                FlashHeal();
                SoundManager.PlayDivineChoir(transform.position, this);
                return;
            }

            // Duos/Squads: knocked down instead of eliminated while a teammate is still standing.
            // Only the fighter's own machine decides (and broadcasts it); replicas wait for PR_Downed / position sync.
            if (CanEnterDowned())
            {
                if (!inNetworkMatch || !isNetworkRemote) EnterDowned(true);
                return;
            }

            // Eliminated on 0 Health!
            EliminatePig(fromNetwork);
        }
    }

    // ======================== DOWNED STATE (DUOS / SQUADS) ========================

    public bool isDowned = false;
    public float downedHealth = 0f;
    public float bleedOutTimer = 0f;
    [System.NonSerialized] public PigFighter nearestDownedAlly;   // local player: who [F] would revive
    [System.NonSerialized] public float reviveProgress = 0f;      // 0..reviveHoldSeconds while holding [F]
    private PigFighter activeReviveTarget;

    public bool CanEnterDowned()
    {
        var cfg = PigUltimateSettings.Get().downed;
        if (!cfg.enabledInTeamModes || PigGame.Instance == null || PigGame.Instance.currentPartyMode == BattlePartyMode.Solo) return false;
        var all = PigGame.Instance.allFighters;
        for (int i = 0; i < all.Count; i++)
        {
            PigFighter f = all[i];
            if (f != null && f != this && !f.isEliminated && !f.isDowned && IsAlly(f)) return true;
        }
        return false;
    }

    /// <summary>Knock this pig down. broadcast = this machine owns the fighter and tells everyone else.</summary>
    public void EnterDowned(bool broadcast)
    {
        if (isDowned || isEliminated) return;
        var cfg = PigUltimateSettings.Get().downed;
        ClearItemShield();
        isDowned = true;
        currentHP = 0f;
        downedHealth = cfg.downedHealth;
        bleedOutTimer = cfg.bleedOutSeconds;
        reviveProgress = 0f;
        activeReviveTarget = null;

        // Cancel everything in progress
        StopBlocking();
        isTackling = false; isSliding = false; isSprinting = false; isSlamming = false;
        isDivineAscending = false; isDivingSmite = false;
        ClearSlideMomentum();
        if (divineWingsObj != null) { Destroy(divineWingsObj); divineWingsObj = null; }
        EndNitroRam();
        EndHolyShield();
        EndUltimateAbility();
        ClearSecondaryStatusEffects();
        CancelChestOpenHold();
        externalVelocity *= 0.3f;

        SoundManager.PlayKnockout(transform.position, this);
        if (broadcast && PigMultiplayerController.Instance != null && PigMultiplayerController.Instance.isInMatch)
        {
            PigMultiplayerController.Instance.SendDowned(networkUserIndex, lastAttackerName, lastDamageCause);
        }
        if (PigGame.Instance != null) PigGame.Instance.OnPigDowned(this);
    }

    /// <summary>Applies the owner's downed flag on a replica (PR_Downed, position sync, AI batch).</summary>
    public void SetDownedFromNetwork(bool down, float syncedDownedHealth)
    {
        if (isEliminated || !isNetworkRemote) return;
        if (down && !isDowned) EnterDowned(false);
        else if (!down && isDowned) Revive(fromNetwork: true);
        if (isDowned && syncedDownedHealth >= 0f) downedHealth = syncedDownedHealth;
    }

    /// <summary>Brings a downed pig back up. fromNetwork = applying someone else's revive message.</summary>
    public void Revive(bool fromNetwork, float hp = -1f)
    {
        if (!isDowned || isEliminated) return;
        isDowned = false;
        bleedOutTimer = 0f;
        downedHealth = 0f;
        currentHP = Mathf.Clamp(hp > 0f ? hp : PigUltimateSettings.Get().downed.reviveHealth, 1f, maxHP);
        verticalVelocity = 0f;
        if (modelVisual != null && walkAnimBaseSet)
        {
            modelVisual.localPosition = modelBaseLocalPos;
            modelVisual.localRotation = modelBaseLocalRot;
        }
        FlashHeal();
        SoundManager.PlayDivineChoir(transform.position, this);
        PlayPopAnimation(1.2f, 0.9f);

        if (!fromNetwork && PigMultiplayerController.Instance != null && PigMultiplayerController.Instance.isInMatch)
        {
            PigMultiplayerController.Instance.SendRevive(networkUserIndex);
        }
    }

    /// <summary>
    /// Starts / stops floating from the water depth under the pig (local pigs only; remote pigs just follow
    /// their synced position). Returns true while swimming.
    /// </summary>
    private bool UpdateSwimState()
    {
        BlitzIslandGenerator island = BlitzIslandGenerator.Instance;
        if (island == null || isSkydiving || isBattleBusPassenger || ridingVehicle != null)
        {
            isSwimming = false;
            return false;
        }

        Vector3 pos = transform.position;
        float depth = island.GetWaterDepth(pos.x, pos.z);
        float floatY = BlitzIslandGenerator.WATER_SURFACE_Y - SWIM_FLOAT_DEPTH;

        if (isSwimming)
        {
            // Feet reached the bottom (wade out onto the beach) or launched well clear of the water
            if (depth < SWIM_FLOAT_DEPTH + 0.05f || pos.y > floatY + 1.0f) isSwimming = false;
        }
        else if (depth > SWIM_FLOAT_DEPTH + 0.2f && pos.y < floatY + 0.15f)
        {
            isSwimming = true;
            OnEnterWater();
        }

        if (isSwimming && pos.y < floatY - 1.2f)
        {
            // Never sink far enough to count as falling out of the world
            if (characterController != null) characterController.enabled = false;
            transform.position = new Vector3(pos.x, floatY - 1.2f, pos.z);
            if (characterController != null) characterController.enabled = true;
            if (verticalVelocity < 0f) verticalVelocity = 0f;
        }
        return isSwimming;
    }

    private void OnEnterWater()
    {
        swimBobPhase = transform.position.x * 0.37f + transform.position.z * 0.61f;
        Vector3 splashPos = new Vector3(transform.position.x, BlitzIslandGenerator.WATER_SURFACE_Y, transform.position.z);
        CreateShockwaveVisual(splashPos, 1.4f, new Color(0.78f, 0.93f, 1f, 0.7f));
        if (verticalVelocity < -6.5f) SoundManager.PlayLand(transform.position, this);

        isSprinting = false;
        doubleTapSprintActive = false;
        isSliding = false;

        // Slams and dives that end in the water still go off at the surface
        if (isSlamming)
        {
            isSlamming = false;
            TriggerBellySlamImpact();
        }
        if (isDivineAscending)
        {
            TriggerDivineSmite();
        }
    }

    /// <summary>Local downed pig: crawl (or float in water) and bleed out.</summary>
    private void UpdateDownedLocal()
    {
        var cfg = PigUltimateSettings.Get().downed;
        float dt = Time.deltaTime;
        if (damageFlashTimer > 0f) { damageFlashTimer -= dt; if (damageFlashTimer <= 0f) ResetRendererColor(); }

        bleedOutTimer -= dt;
        bool floating = UpdateSwimState();
        bool inDeepOcean = BlitzIslandGenerator.Instance != null && BlitzIslandGenerator.Instance.IsDeepOceanOutOfBounds(transform.position) && transform.position.y <= 0.35f;
        if (bleedOutTimer <= 0f || (transform.position.y < -4f && !(BlitzIslandGenerator.Instance != null && BlitzIslandGenerator.Instance.IsInsideUndertide(transform.position))) || inDeepOcean)
        {
            lastDamageCause = bleedOutTimer <= 0f ? PigKillCause.BleedOut : PigKillCause.Fall;
            EliminatePig();
            return;
        }

        // Crawl input: player keys, or bots crawl toward the nearest standing teammate
        Vector3 dir = Vector3.zero;
        float turn = 0f;
        if (!isAI)
        {
            if (PigGame.Instance == null || (!PigGame.Instance.isPaused && !PigGame.Instance.isSpectating))
            {
                Vector2 axes = PigTouchControls.MoveAxes();
                dir = transform.forward * axes.y + transform.right * axes.x;
            }
        }
        else
        {
            PigFighter helper = FindNearestStandingAlly(40f);
            if (helper != null)
            {
                Vector3 to = helper.transform.position - transform.position;
                to.y = 0f;
                if (to.magnitude > cfg.reviveRange * 0.6f)
                {
                    turn = Mathf.Clamp(Vector3.SignedAngle(transform.forward, to.normalized, Vector3.up) * 0.05f, -1f, 1f);
                    dir = transform.forward;
                }
            }
        }
        if (Mathf.Abs(turn) > 0.01f) transform.Rotate(Vector3.up * turn * turnSpeed * dt);
        if (dir.sqrMagnitude > 1f) dir.Normalize();

        bool grounded = characterController != null ? characterController.isGrounded : true;
        if (floating)
        {
            // Downed pigs float at the surface instead of sinking
            float floatY = BlitzIslandGenerator.WATER_SURFACE_Y - SWIM_FLOAT_DEPTH;
            verticalVelocity = Mathf.Lerp(verticalVelocity, (floatY - transform.position.y) * 6f, dt * 10f);
        }
        else
        {
            verticalVelocity = grounded ? -4f : verticalVelocity - 26f * dt;
        }
        Vector3 horiz = dir * (moveSpeed * cfg.crawlSpeedMultiplier) + new Vector3(externalVelocity.x, 0f, externalVelocity.z);
        externalVelocity = Vector3.Lerp(externalVelocity, Vector3.zero, dt * 6.5f);
        Vector3 delta = (horiz + Vector3.up * verticalVelocity) * dt;
        if (characterController != null && characterController.enabled) characterController.Move(delta);
        else transform.position += delta;

        ApplyDownedPose();
    }

    private void ApplyDownedPose()
    {
        if (modelVisual == null || !walkAnimBaseSet) return;
        float crawl = Mathf.Sin(Time.time * 6f) * 4f;
        modelVisual.localRotation = modelBaseLocalRot * Quaternion.Euler(62f, 0f, crawl);
        modelVisual.localPosition = modelBaseLocalPos + new Vector3(0f, -0.25f, 0f);
    }

    private PigFighter FindNearestStandingAlly(float maxDist)
    {
        if (PigGame.Instance == null) return null;
        PigFighter best = null;
        float bestD = maxDist;
        var all = PigGame.Instance.allFighters;
        for (int i = 0; i < all.Count; i++)
        {
            PigFighter f = all[i];
            if (f == null || f == this || f.isEliminated || f.isDowned || !IsAlly(f)) continue;
            float d = Vector3.Distance(f.transform.position, transform.position);
            if (d < bestD) { bestD = d; best = f; }
        }
        return best;
    }

    private PigFighter FindNearestDownedAlly(float maxDist)
    {
        if (PigGame.Instance == null) return null;
        PigFighter best = null;
        float bestD = maxDist;
        var all = PigGame.Instance.allFighters;
        for (int i = 0; i < all.Count; i++)
        {
            PigFighter f = all[i];
            if (f == null || f == this || f.isEliminated || !f.isDowned || !IsAlly(f)) continue;
            float d = Vector3.Distance(f.transform.position, transform.position);
            if (d < bestD) { bestD = d; best = f; }
        }
        return best;
    }

    /// <summary>Local player: hold [F] next to a downed teammate to revive them. Returns true while a revive has priority over chests.</summary>
    private bool UpdateReviveInteraction()
    {
        var cfg = PigUltimateSettings.Get().downed;
        nearestDownedAlly = FindNearestDownedAlly(cfg.reviveRange);
        if (nearestDownedAlly == null)
        {
            reviveProgress = 0f;
            activeReviveTarget = null;
            return false;
        }

        bool holdF = !(PigGame.Instance != null && (PigGame.Instance.isPaused || PigGame.Instance.matchEnded)) && PigKeybinds.IsPressed(PigBindAction.Interact);
        if (!holdF || activeReviveTarget != nearestDownedAlly)
        {
            reviveProgress = 0f;
            activeReviveTarget = holdF ? nearestDownedAlly : null;
            return true;
        }

        reviveProgress += Time.deltaTime;
        if (reviveProgress >= cfg.reviveHoldSeconds)
        {
            reviveProgress = 0f;
            activeReviveTarget = null;
            nearestDownedAlly.Revive(fromNetwork: false);
        }
        return true;
    }

    /// <summary>Bots revive downed teammates when no enemy is close. Returns true while reviving (bot stands still).</summary>
    private bool TryAiRevive(out float move, out float turn)
    {
        move = 0f; turn = 0f;
        var cfg = PigUltimateSettings.Get().downed;
        PigFighter downedAlly = FindNearestDownedAlly(25f);
        // A teammate is already reviving it: guard instead (PigBotTeam.cs)
        aiGuardDowned = downedAlly != null && AiAnotherAllyReviving(downedAlly) ? downedAlly : null;
        // With a teammate guarding, team players risk a revive with one enemy around
        int enemiesAllowed = downedAlly != null && aiProfile.teamwork > 0.6f && CountAlliesNear(10f) > 0 ? 1 : 0;
        if (downedAlly == null || aiGuardDowned == downedAlly || CountEnemiesNearPoint(transform.position, 12f) > enemiesAllowed)
        {
            if (activeReviveTarget != null) { activeReviveTarget = null; reviveProgress = 0f; }
            return false;
        }

        Vector3 to = downedAlly.transform.position - transform.position;
        to.y = 0f;
        if (to.magnitude > cfg.reviveRange * 0.8f)
        {
            turn = Mathf.Clamp(Vector3.SignedAngle(transform.forward, to.normalized, Vector3.up) * 0.07f, -1f, 1f);
            move = 1f;
            reviveProgress = 0f;
            activeReviveTarget = null;
            return true;
        }

        if (activeReviveTarget != downedAlly) { activeReviveTarget = downedAlly; reviveProgress = 0f; }
        reviveProgress += Time.deltaTime;
        if (reviveProgress >= cfg.reviveHoldSeconds)
        {
            reviveProgress = 0f;
            activeReviveTarget = null;
            downedAlly.Revive(fromNetwork: false);
        }
        return true;
    }

    public void Heal(float amount)
    {
        currentHP = Mathf.Min(maxHP, currentHP + amount);
        FlashHeal();
        SoundManager.PlayApplePickup(transform.position, this);
    }

    private void FlashDamage()
    {
        damageFlashTimer = 0.18f;
        SetRendererColor(new Color(1f, 0.2f, 0.2f));
    }

    private void FlashHeal()
    {
        damageFlashTimer = 0.25f;
        SetRendererColor(new Color(0.2f, 1f, 0.4f));
    }

    private static MaterialPropertyBlock flashPropertyBlock;

    // Tints via a property block: every renderer keeps its own material/colour and no material copies are created
    private void SetRendererColor(Color col)
    {
        if (modelRenderers == null) return;
        if (flashPropertyBlock == null) flashPropertyBlock = new MaterialPropertyBlock();
        flashPropertyBlock.Clear();
        flashPropertyBlock.SetColor("_BaseColor", col);
        flashPropertyBlock.SetColor("_Color", col);
        foreach (var r in modelRenderers)
        {
            if (r != null) r.SetPropertyBlock(flashPropertyBlock);
        }
    }

    private void ResetRendererColor()
    {
        if (modelRenderers == null) return;
        foreach (var r in modelRenderers)
        {
            if (r != null) r.SetPropertyBlock(null);
        }
    }

    public void EliminatePig(bool fromNetwork = false)
    {
        if (isEliminated) return;
        if (PigTraining.Active != null && PigTraining.Active.InterceptElimination(this)) return;   // training: respawn instead
        ClearItemShield();
        isEliminated = true;
        SetInventory(0, 0);
        isDowned = false;
        reviveProgress = 0f;
        isSkydiving = false;
        isGliding = false;
        externalVelocity = Vector3.zero;
        CancelChestOpenHold();
        nearestUnopenedChest = null;
        EndNitroRam();
        EndHolyShield();
        EndUltimateAbility();
        ClearSecondaryStatusEffects();
        if (divineWingsObj != null)
        {
            Destroy(divineWingsObj);
            divineWingsObj = null;
        }
        isDivineAscending = false;
        isDivingSmite = false;
        ForceCleanupGlider();
        SoundManager.PlayKnockout(transform.position, this);

        // Credit the attacker with a kill (works for both 0-HP kills and falls out of the world)
        // Storm deaths aren't credited to whoever last hit the pig
        bool environmentalDeath = lastDamageCause == PigKillCause.Storm;
        PigFighter creditedAttacker = environmentalDeath ? null : lastAttacker;
        if (creditedAttacker == null && !environmentalDeath && !string.IsNullOrEmpty(lastAttackerName) && PigGame.Instance != null && PigGame.Instance.allFighters != null)
        {
            for (int i = 0; i < PigGame.Instance.allFighters.Count; i++)
            {
                PigFighter f = PigGame.Instance.allFighters[i];
                if (f != null && f != this && string.Equals(f.fighterName, lastAttackerName, System.StringComparison.OrdinalIgnoreCase))
                {
                    creditedAttacker = f;
                    break;
                }
            }
        }
        if (creditedAttacker != null && creditedAttacker != this)
        {
            creditedAttacker.kills++;
            if (creditedAttacker.HasUltimate && !creditedAttacker.IsUltimateInProgress)
            {
                creditedAttacker.AddUltimateCharge(PigUltimateSettings.Get().charge.chargePercentPerKill);
            }
            if (PigGame.Instance != null && creditedAttacker == PigGame.Instance.playerFighter)
            {
                MainMenu.RecordPlayerKill();
            }
        }

        // Broadcast when the elimination happened locally, or when this machine owns the fighter (its own player,
        // or the Host's AI) even if the killing blow arrived over the network, so every replica is eliminated.
        if ((!fromNetwork || !isNetworkRemote) && PigMultiplayerController.Instance != null && PigMultiplayerController.Instance.isInMatch)
        {
            PigMultiplayerController.Instance.SendPlayerEliminated(networkUserIndex, lastAttackerName, lastDamageCause);
        }

        // Spectacular KO blast VFX
        PigAbilityVisuals.CreateHighQualityExplosion(transform.position + Vector3.up * 0.8f, 3.8f, new Color(1f, 0.25f, 0.25f), false);

        if (characterController != null)
        {
            characterController.enabled = false;
        }

        PigGame arena = FindAnyObjectByType<PigGame>();
        if (arena != null)
        {
            arena.OnPigEliminated(this);
        }

        if (modelVisual != null) modelVisual.gameObject.SetActive(false);
    }

    private void OnDestroy()
    {
        DestroyDefenseFx();
        ClearItemShield();
        s_ActiveAngelShields.Remove(this);
        if (angelAuraRing != null) { Destroy(angelAuraRing.gameObject); angelAuraRing = null; }
        EndNitroRam();
        EndUltimateAbility();
        CancelSatelliteTargeting();
        if (activeGliderObj != null)
        {
            Destroy(activeGliderObj);
            activeGliderObj = null;
        }
    }

    // ======================== VISUAL ANIMATION ========================

    private void ApplyMovementAnimation(bool isMoving, float move, float turn)
    {
        if (modelVisual == null || !walkAnimBaseSet) return;

        if (abilityType == PigAbilityType.NitroRam)
        {
            ApplyCarAnimation(isMoving, move, turn);
        }
        else
        {
            ApplyPigWalkAnimation(isMoving, move);
        }
    }

    private void ApplyCarAnimation(bool isMoving, float move, float turn)
    {
        float targetPitch = -move * 5.0f;
        currentCarPitch = Mathf.Lerp(currentCarPitch, targetPitch, Time.deltaTime * 9f);

        float targetRoll = -turn * 8.5f;
        currentCarRoll = Mathf.Lerp(currentCarRoll, targetRoll, Time.deltaTime * 8f);

        float rumbleY = 0f;
        float rumblePitch = 0f;

        if (isMoving)
        {
            rumbleY = Mathf.Sin(Time.time * 36f) * 0.022f;
            rumblePitch = Mathf.Sin(Time.time * 26f) * 0.9f;

            if (Mathf.Abs(turn) > 0.35f || isNitroRamming)
            {
                tireSmokeTimer -= Time.deltaTime;
                if (tireSmokeTimer <= 0f)
                {
                    tireSmokeTimer = 0.05f;
                    Vector3 backLeft = transform.position - transform.forward * 1.0f - transform.right * 0.5f;
                    Vector3 backRight = transform.position - transform.forward * 1.0f + transform.right * 0.5f;
                    CreateTireSmoke(backLeft);
                    CreateTireSmoke(backRight);
                }
            }
        }
        else
        {
            rumbleY = Mathf.Sin(Time.time * 28f) * 0.007f;
            rumblePitch = Mathf.Sin(Time.time * 18f) * 0.35f;
        }

        float nitroSquat = isNitroRamming ? -0.07f : 0f;
        float nitroPitch = isNitroRamming ? -3.5f : 0f;
        float blockW = UpdateBlockPoseWeight(Time.deltaTime);   // car pig: squat + arc while blocking
        nitroSquat -= BLOCK_POSE_DROP * blockW;
        nitroPitch -= BLOCK_POSE_LEAN_BACK * 0.5f * blockW;

        modelVisual.localPosition = modelBaseLocalPos + new Vector3(0f, rumbleY + nitroSquat, 0f);
        modelVisual.localRotation = modelBaseLocalRot * Quaternion.Euler(currentCarPitch + rumblePitch + nitroPitch, 0f, currentCarRoll);
        Vector3 targetCarScale = isNitroRamming
            ? Vector3.Scale(modelBaseLocalScale, new Vector3(1.28f, 0.72f, 1.28f))
            : modelBaseLocalScale;
        modelVisual.localScale = Vector3.Lerp(modelVisual.localScale, targetCarScale, Time.deltaTime * 10f);

        transform.rotation = Quaternion.Euler(0f, transform.eulerAngles.y, 0f);
    }

    private static Material sharedSmokeMat;
    private static Material sharedSparkMat;

    private void CreateTireSmoke(Vector3 pos)
    {
        GameObject smoke = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        smoke.name = "TireSmoke";
        smoke.transform.position = pos + Vector3.up * 0.12f + UnityEngine.Random.insideUnitSphere * 0.08f;
        smoke.transform.localScale = Vector3.one * UnityEngine.Random.Range(0.25f, 0.45f);
        Destroy(smoke.GetComponent<Collider>());

        if (sharedSmokeMat == null)
            sharedSmokeMat = PigGame.MakeMaterial(new Color(0.85f, 0.85f, 0.85f, 0.55f), null, 0.1f);
        smoke.GetComponent<Renderer>().sharedMaterial = sharedSmokeMat;
        Destroy(smoke, 0.22f);
    }

    private void ApplyPigWalkAnimation(bool isMoving, float move)
    {
        ApplyPigLocomotionPose(isMoving, isSprinting, isSliding, isGrounded, animHorizSpeed, true);
    }

    // ---- Procedural locomotion (idle / walk / sprint / slide / slide-jump flip), shared by local and remote pigs ----
    private const float ANIM_MOVE_BLEND_RATE = 10f;        // 1/s, idle <-> walk
    private const float ANIM_SPRINT_BLEND_RATE = 8f;       // 1/s, walk <-> sprint
    private const float ANIM_SLIDE_IN_RATE = 14f;          // 1/s, ease into the slide pose
    private const float ANIM_SLIDE_OUT_RATE = 7f;          // 1/s, ease out when the slide ends
    private const float ANIM_POSE_SMOOTH = 25f;            // 1/s, final pose smoothing so state switches never pop
    private const float WALK_CYCLE_SPEED = 12f;            // waddle phase speed (same as before)
    private const float SPRINT_CYCLE_SPEED = 17f;          // faster waddle while sprinting
    private const float SPRINT_WADDLE_AMP = 1.45f;         // bigger waddle while sprinting
    private const float SPRINT_LEAN_DEG = 9f;              // extra forward lean while sprinting (on top of the walk lean: ~13 deg total)
    private const float SPRINT_GALLOP = 0.07f;             // extra up-down bounce while sprinting
    private const float SPRINT_DUST_INTERVAL = 0.26f;      // seconds between foot dust puffs
    private const float SLIDE_POSE_DROP = 0.12f;           // model drops this low
    private const float SLIDE_POSE_TILT_BACK_DEG = 22f;    // leans back like a baseball slide
    private const float SLIDE_POSE_SQUASH = 0.76f;         // vertical squash
    private const float SLIDE_POSE_STRETCH = 1.2f;         // forward stretch
    private const float SLIDE_POSE_WIDEN = 1.06f;
    private const float SLIDE_WOBBLE_DEG = 3f;
    private const float SLIDE_WOBBLE_FREQ = 22f;
    private const float SLIDE_TRAIL_INTERVAL = 0.045f;     // seconds between slide dust puffs
    private const float SLIDE_SPARK_SPEED_RATIO = 1.1f;    // sparks join the trail above this x base slide speed (fast downhill)
    private const float SLIDE_FLIP_DURATION = 0.45f;       // forward flip when jumping out of a slide
    private const float SLIDE_FLIP_TUCK = 0.14f;           // squash mid-flip
    private const float SLIDE_FLIP_PIVOT_HEIGHT = 0.45f;   // flip turns around this point above the model origin
    private const float REMOTE_FLIP_DETECT_TIME = 0.25f;   // remote: slide ended and the pig rose within this -> flip
    private const float REMOTE_FLIP_RISE_SPEED = 3f;       // m/s upward that counts as a slide-jump
    private const float REMOTE_GROUNDED_MAX_VY = 2.5f;     // remote: slower vertical motion than this counts as grounded (dust)

    [System.NonSerialized] public bool netSprinting, netSliding; // replicated (PosSync / PosBatch) for remote pigs
    private bool netSlidingPrev;
    private float remoteFlipCheckTimer, remoteVerticalSpeed, remoteHorizSpeed;
    private Vector3 remoteLastPos;
    private bool remoteLastPosSet;
    private float animHorizSpeed;
    private float animMoveW, animSprintW, animSlideW;
    private float slideFlipTimer;
    private Vector3 animPopScale = Vector3.one;
    private Quaternion animLastFlip = Quaternion.identity;
    private Vector3 animLastFlipOffset = Vector3.zero;
    private Transform animModelRef;
    private float sprintDustTimer, slideTrailTimer;
    private bool sprintDustLeft;

    public void ApplyMoveAnimStateFromNetwork(bool sprinting, bool sliding)
    {
        netSprinting = sprinting;
        netSliding = sliding;
    }

    private void UpdateRemoteMotionEstimate()
    {
        float dt = Time.deltaTime;
        Vector3 pos = transform.position;
        if (!remoteLastPosSet || dt <= 0.0001f) { remoteLastPos = pos; remoteLastPosSet = true; return; }
        Vector3 v = (pos - remoteLastPos) / dt;
        remoteLastPos = pos;
        float k = 1f - Mathf.Exp(-10f * dt);
        remoteVerticalSpeed = Mathf.Lerp(remoteVerticalSpeed, v.y, k);
        remoteHorizSpeed = Mathf.Lerp(remoteHorizSpeed, new Vector2(v.x, v.z).magnitude, k);
    }

    private static float AnimApproach(float current, float target, float rate, float dt)
    {
        return Mathf.Lerp(current, target, 1f - Mathf.Exp(-rate * dt));
    }

    /// <summary>
    /// Blended procedural pose on modelVisual: walk waddle (unchanged numbers) grows into a leaning, galloping sprint;
    /// the slide squashes, stretches and tilts back; a slide-jump does a quick forward flip. Weights and the final pose
    /// are smoothed so switching states never pops. Pops (PlayPopAnimation) are layered on top.
    /// </summary>
    private void ApplyPigLocomotionPose(bool isMoving, bool sprinting, bool sliding, bool grounded, float horizSpeed, bool rollOnRoot)
    {
        if (modelVisual == null || !walkAnimBaseSet) return;
        float dt = Time.deltaTime;
        if (modelVisual != animModelRef)
        {
            animModelRef = modelVisual;   // Angry Pig swap or restore: new model, no flip baked into it
            animLastFlip = Quaternion.identity;
            animLastFlipOffset = Vector3.zero;
        }

        bool walking = isMoving && !sliding;
        animMoveW = AnimApproach(animMoveW, walking ? 1f : 0f, ANIM_MOVE_BLEND_RATE, dt);
        animSprintW = AnimApproach(animSprintW, walking && sprinting ? 1f : 0f, ANIM_SPRINT_BLEND_RATE, dt);
        animSlideW = AnimApproach(animSlideW, sliding ? 1f : 0f, sliding ? ANIM_SLIDE_IN_RATE : ANIM_SLIDE_OUT_RATE, dt);
        animPopScale = Vector3.Lerp(animPopScale, Vector3.one, dt * 10f);

        if (animMoveW > 0.01f)
        {
            walkAnimTime += dt * Mathf.Lerp(WALK_CYCLE_SPEED, SPRINT_CYCLE_SPEED, animSprintW);
            waddleTime += dt * Mathf.Lerp(14f, 19f, animSprintW);
        }
        else
        {
            walkAnimTime = 0f;
        }

        // Walk / sprint
        float t = walkAnimTime;
        float sn = Mathf.Sin(t);
        float ab = Mathf.Abs(sn);
        float amp = animMoveW * Mathf.Lerp(1f, SPRINT_WADDLE_AMP, animSprintW);
        float sprintAmt = animSprintW * animMoveW;
        float bob = ab * 0.12f * amp + Mathf.Pow(ab, 0.6f) * SPRINT_GALLOP * sprintAmt;
        float lean = (sn * 4f + 3f) * amp + SPRINT_LEAN_DEG * sprintAmt;
        float rock = Mathf.Sin(t * 0.5f) * 5f * amp;
        float squash = 1f + ab * 0.05f * amp;
        float stretch = 1f - ab * 0.03f * amp;
        float rootRoll = Mathf.Sin(waddleTime) * 4.5f * amp;

        // Slide (baseball slide: low, leaning back, squashed and stretched, slight wobble)
        float sw = animSlideW;
        bob -= SLIDE_POSE_DROP * sw;
        lean -= SLIDE_POSE_TILT_BACK_DEG * sw;
        rock += Mathf.Sin(Time.time * SLIDE_WOBBLE_FREQ) * SLIDE_WOBBLE_DEG * sw;
        Vector3 scaleMul = new Vector3(
            stretch * Mathf.Lerp(1f, SLIDE_POSE_WIDEN, sw),
            squash * Mathf.Lerp(1f, SLIDE_POSE_SQUASH, sw),
            stretch * Mathf.Lerp(1f, SLIDE_POSE_STRETCH, sw));

        // Block brace: crouch, lean back a little, squat wider
        float bw = UpdateBlockPoseWeight(dt);
        bob -= BLOCK_POSE_DROP * bw;
        lean -= BLOCK_POSE_LEAN_BACK * bw;
        scaleMul.x *= Mathf.Lerp(1f, BLOCK_POSE_WIDEN, bw);
        scaleMul.y *= Mathf.Lerp(1f, BLOCK_POSE_SQUASH, bw);

        // Siege Mode: legs planted wide, low and braced
        if (siegeTimer > 0f && !InFirstPerson)   // first person: the body is hidden and carries the barrel viewmodel
        {
            bob -= 0.1f;
            lean -= 3f;
            scaleMul.x *= 1.08f; scaleMul.z *= 1.06f; scaleMul.y *= 0.92f;
        }

        // Slide-jump forward flip with a tuck
        Quaternion flip = Quaternion.identity;
        if (slideFlipTimer > 0f)
        {
            slideFlipTimer -= dt;
            float p = 1f - Mathf.Clamp01(slideFlipTimer / SLIDE_FLIP_DURATION);
            float e = p * p * (3f - 2f * p);
            flip = Quaternion.Euler(360f * e, 0f, 0f);
            float tuck = Mathf.Sin(p * Mathf.PI) * SLIDE_FLIP_TUCK;
            scaleMul.y *= 1f - tuck;
            scaleMul.z *= 1f - tuck * 0.5f;
        }

        Vector3 targetPos = modelBaseLocalPos + new Vector3(0f, bob, 0f);
        Quaternion targetRot = modelBaseLocalRot * Quaternion.Euler(lean, 0f, rock + (rollOnRoot ? 0f : rootRoll));
        Vector3 targetScale = Vector3.Scale(Vector3.Scale(modelBaseLocalScale, scaleMul), animPopScale);

        // Smooth from whatever is on the model now (downed pose, dodge roll, drop pose...) minus last frame's flip
        float k = 1f - Mathf.Exp(-ANIM_POSE_SMOOTH * dt);
        Vector3 curPos = modelVisual.localPosition - animLastFlipOffset;
        Quaternion curRot = Quaternion.Inverse(animLastFlip) * modelVisual.localRotation;
        Vector3 pos = Vector3.Lerp(curPos, targetPos, k);
        Quaternion rot = Quaternion.Slerp(curRot, targetRot, k);
        Vector3 pivot = Vector3.up * SLIDE_FLIP_PIVOT_HEIGHT;
        Vector3 flipOffset = pivot - flip * pivot;

        modelVisual.localPosition = pos + flipOffset;
        modelVisual.localRotation = flip * rot;
        modelVisual.localScale = Vector3.Lerp(modelVisual.localScale, targetScale, k);
        animLastFlip = flip;
        animLastFlipOffset = flipOffset;

        if (rollOnRoot) transform.rotation = Quaternion.Euler(0f, transform.eulerAngles.y, rootRoll);

        // Dust: puffs at the feet while sprinting, a trail (plus sparks when fast) while sliding. Pooled, not per frame.
        Vector3 feet = transform.position;
        Vector3 fwd = transform.forward;
        fwd.y = 0f;
        if (fwd.sqrMagnitude < 0.0001f) fwd = Vector3.forward;
        fwd.Normalize();
        Vector3 right = new Vector3(fwd.z, 0f, -fwd.x);
        if (sliding && grounded)
        {
            slideTrailTimer -= dt;
            if (slideTrailTimer <= 0f)
            {
                slideTrailTimer = SLIDE_TRAIL_INTERVAL;
                Vector3 back = feet - fwd * 0.55f + right * UnityEngine.Random.Range(-0.25f, 0.25f) + Vector3.up * 0.08f;
                PigDustFx.Spawn(back, UnityEngine.Random.Range(0.28f, 0.42f), 0.4f, 0.6f, false);
                if (horizSpeed > GetSlideSprintSpeed() * SLIDE_SPARK_SPEED_RATIO)
                    PigDustFx.Spawn(back + Vector3.up * 0.05f, UnityEngine.Random.Range(0.08f, 0.14f), 0.22f, 1.4f, true);
            }
        }
        else if (sprinting && walking && grounded && animSprintW > 0.6f)
        {
            sprintDustTimer -= dt;
            if (sprintDustTimer <= 0f)
            {
                sprintDustTimer = SPRINT_DUST_INTERVAL;
                sprintDustLeft = !sprintDustLeft;
                Vector3 foot = feet - fwd * 0.35f + right * (sprintDustLeft ? -0.22f : 0.22f) + Vector3.up * 0.05f;
                PigDustFx.Spawn(foot, UnityEngine.Random.Range(0.2f, 0.3f), 0.45f, 0.5f, false);
            }
        }
    }

    private void PlayPopAnimation(float yScale, float xzScale)
    {
        if (modelVisual != null && !walkAnimBaseSet)
        {
            modelBaseLocalPos = modelVisual.localPosition;
            modelBaseLocalRot = modelVisual.localRotation;
            modelBaseLocalScale = modelVisual.localScale;
            walkAnimBaseSet = true;
        }
        if (modelVisual != null && walkAnimBaseSet)
        {
            modelVisual.localScale = Vector3.Scale(modelBaseLocalScale, new Vector3(xzScale, yScale, xzScale));
            animPopScale = new Vector3(xzScale, yScale, xzScale);   // layered into the locomotion pose so pops show while moving too
        }
    }

    private void CreateShockwaveVisual(Vector3 center, float radius, Color color)
    {
        GameObject ring = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        ring.name = "ShockwaveVisual";
        ring.transform.position = center + Vector3.up * 0.05f;
        ring.transform.localScale = new Vector3(radius * 2f, 0.05f, radius * 2f);
        Destroy(ring.GetComponent<Collider>());

        // MakeMaterial caches per colour, so each shockwave keeps its own tint (cyan double-jump, red ultimate...)
        ring.GetComponent<Renderer>().sharedMaterial = PigGame.MakeMaterial(color, null, 0.1f);

        Destroy(ring, 0.35f);
    }

    private void CreateTrailSpark(Vector3 pos)
    {
        GameObject spark = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        spark.transform.position = pos + UnityEngine.Random.insideUnitSphere * 0.2f;
        spark.transform.localScale = Vector3.one * UnityEngine.Random.Range(0.2f, 0.4f);
        Destroy(spark.GetComponent<Collider>());

        if (sharedSparkMat == null)
            sharedSparkMat = PigGame.MakeMaterial(new Color(1f, 0.55f, 0.08f), null, 0.1f);
        spark.GetComponent<Renderer>().sharedMaterial = sharedSparkMat;
        Destroy(spark, 0.25f);
    }

    // ======================== BATTLE BUS & SKYDIVING ========================

    // Called only when leaving the bus; ordinary jumps never arm the drop again.
    public void BeginBusDrop()
    {
        ForceCleanupGlider();
        isSkydiving = true;
        isGliding = false;
        busDropStartFrame = Time.frameCount;
        dropStuckTimer = 0f;
        aiGliderDeployHeight = Random.Range(GLIDER_AUTO_DEPLOY_HEIGHT, AI_GLIDER_MAX_DEPLOY_HEIGHT);
        verticalVelocity = -4f;
    }

    public void ApplyDropStateFromNetwork(bool skydiving, bool gliding)
    {
        if (!isNetworkRemote) return;
        bool wasSkydiving = isSkydiving;
        isSkydiving = skydiving && !isEliminated;
        isGliding = isSkydiving && gliding;
        if (!isSkydiving)
        {
            ForceCleanupGlider();
            if (wasSkydiving) RestoreDropPose();
        }
        else if (isGliding) DeployGlider();
        else if (activeGliderObj != null) activeGliderObj.SetActive(false);
    }

    private float GetDropSurfaceHeight(Vector3 pos)
    {
        // Start just above the feet: ceilings above the pig must not count as landing surfaces.
        float groundY = GetGroundHeight(pos, myCollider, 0.15f, Mathf.Max(512f, pos.y + 100f));
        BlitzIslandGenerator island = BlitzIslandGenerator.Instance;
        if (island != null && island.GetWaterDepth(pos.x, pos.z) > 0f)
            groundY = Mathf.Max(groundY, BlitzIslandGenerator.WATER_SURFACE_Y);
        return groundY;
    }

    public float GetDropHeight()
    {
        float surfaceY = GetDropSurfaceHeight(transform.position);
        return surfaceY > -800f ? Mathf.Max(0f, transform.position.y - surfaceY) : float.PositiveInfinity;
    }

    private void CloseGlider()
    {
        isGliding = false;
        if (activeGliderObj != null) activeGliderObj.SetActive(false);
    }

    private void ApplyDropPose(float strafe, float dt)
    {
        if (modelVisual == null || !walkAnimBaseSet) return;
        modelVisual.localPosition = modelBaseLocalPos;
        modelVisual.localRotation = Quaternion.Slerp(modelVisual.localRotation,
            modelBaseLocalRot * Quaternion.Euler(isGliding ? 0f : 65f, 0f, -strafe * 10f), dt * 8f);
    }

    private void RestoreDropPose()
    {
        if (modelVisual == null || !walkAnimBaseSet) return;
        modelVisual.localPosition = modelBaseLocalPos;
        modelVisual.localRotation = modelBaseLocalRot;
        modelVisual.localScale = modelBaseLocalScale;
    }

    public void DeployGlider()
    {
        if (!isSkydiving || isEliminated) return;
        isGliding = true;
        if (activeGliderObj != null)
        {
            if (!activeGliderObj.activeSelf) activeGliderObj.SetActive(true);
            return;
        }

        activeGliderObj = new GameObject("PigGlider");
        activeGliderObj.transform.SetParent(transform, false);
        activeGliderObj.transform.localPosition = new Vector3(0f, 1.45f, -0.1f);
        activeGliderObj.transform.localRotation = Quaternion.identity;

        Color gliderColor = (teamId == 0)
            ? new Color(0.12f, 0.85f, 1.0f) // Cyan / electric blue for player & allies
            : Color.HSVToRGB(((teamId * 47) % 360) / 360f, 0.85f, 0.95f); // Distinct colors for teams

        Color accentColor = Color.Lerp(gliderColor, Color.white, 0.55f);
        Material sailMat = PigGame.MakeMaterial(gliderColor, null, 0.65f, 0.22f, gliderColor * 0.18f);
        Material carbonMat = PigGame.MakeMaterial(new Color(0.13f, 0.15f, 0.19f), null, 0.82f, 0.65f);
        Material goldMat = PigGame.MakeMaterial(new Color(0.96f, 0.78f, 0.16f), null, 0.85f, 0.80f);
        Material glowMat = PigGame.MakeMaterial(accentColor, null, 0.25f, 0.0f, gliderColor * 2.1f);

        // 1. Custom 3D Swept Gull-Wing Delta Canopy Mesh (replaces the flat rectangle cube)
        GameObject wing = new GameObject("GliderWing");
        wing.transform.SetParent(activeGliderObj.transform, false);
        wing.transform.localPosition = new Vector3(0f, 0.36f, 0.08f);
        wing.transform.localRotation = Quaternion.Euler(6f, 0f, 0f);
        MeshFilter wingMf = wing.AddComponent<MeshFilter>();
        MeshRenderer wingMr = wing.AddComponent<MeshRenderer>();
        wingMf.sharedMesh = GetOrCreateSweptGliderWingMesh();
        wingMr.material = sailMat;

        // 2. Swept Leading-Edge Frame Spars, Structural Ribs & Wingtip Winglets
        for (int side = -1; side <= 1; side += 2)
        {
            string sTag = side > 0 ? "R" : "L";

            // Inner swept leading-edge tube (nose prow -> gull-wing peak)
            CreateGliderRod(wing.transform, "LeadingEdgeInner_" + sTag,
                new Vector3(0f, 0.04f, 0.92f),
                new Vector3(side * 0.58f, 0.16f, 0.62f),
                0.042f, carbonMat);

            // Outer swept leading-edge tube (gull-wing peak -> outer wingtip)
            CreateGliderRod(wing.transform, "LeadingEdgeOuter_" + sTag,
                new Vector3(side * 0.58f, 0.16f, 0.62f),
                new Vector3(side * 1.86f, -0.08f, -0.24f),
                0.036f, carbonMat);

            // Inner & mid structural battens along the canopy ribs
            CreateGliderRod(wing.transform, "CanopyRibInner_" + sTag,
                new Vector3(side * 0.58f, 0.165f, 0.60f),
                new Vector3(side * 0.58f, 0.115f, -0.58f),
                0.026f, carbonMat);

            CreateGliderRod(wing.transform, "CanopyRibMid_" + sTag,
                new Vector3(side * 1.22f, 0.095f, 0.18f),
                new Vector3(side * 1.22f, 0.055f, -0.44f),
                0.022f, goldMat);

            // Glowing swept chevron stripe on upper/lower wing
            CreateGliderRod(wing.transform, "WingChevronGlow_" + sTag,
                new Vector3(side * 0.30f, 0.12f, 0.34f),
                new Vector3(side * 1.54f, 0.01f, -0.28f),
                0.028f, glowMat);

            // Aerodynamic outer wingtip winglet + navigation light
            GameObject winglet = GameObject.CreatePrimitive(PrimitiveType.Cube);
            winglet.name = "GliderWingTip_" + sTag;
            winglet.transform.SetParent(wing.transform, false);
            winglet.transform.localPosition = new Vector3(side * 1.86f, -0.02f, -0.48f);
            winglet.transform.localRotation = Quaternion.Euler(-18f, side * -8f, side * -22f);
            winglet.transform.localScale = new Vector3(0.04f, 0.28f, 0.54f);
            Destroy(winglet.GetComponent<Collider>());
            winglet.GetComponent<Renderer>().material = carbonMat;

            GameObject navLight = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            navLight.name = "WingTipLight_" + sTag;
            navLight.transform.SetParent(wing.transform, false);
            navLight.transform.localPosition = new Vector3(side * 1.88f, -0.10f, -0.72f);
            navLight.transform.localScale = new Vector3(0.06f, 0.06f, 0.16f);
            Destroy(navLight.GetComponent<Collider>());
            navLight.GetComponent<Renderer>().material = glowMat;

            // Twin vertical dorsal tail fins on the inner trailing peaks
            GameObject tailFin = GameObject.CreatePrimitive(PrimitiveType.Cube);
            tailFin.name = "GliderTailFin_" + sTag;
            tailFin.transform.SetParent(wing.transform, false);
            tailFin.transform.localPosition = new Vector3(side * 0.58f, 0.22f, -0.44f);
            tailFin.transform.localRotation = Quaternion.Euler(-24f, 0f, side * -12f);
            tailFin.transform.localScale = new Vector3(0.032f, 0.22f, 0.34f);
            Destroy(tailFin.GetComponent<Collider>());
            tailFin.GetComponent<Renderer>().material = goldMat;
        }

        // 3. Central Keel Pod, Nose Cone & Twin Rear Jet Thrusters
        CreateGliderRod(wing.transform, "GliderSpine",
            new Vector3(0f, 0.04f, -0.36f),
            new Vector3(0f, 0.05f, 0.96f),
            0.055f, carbonMat);

        GameObject noseCone = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        noseCone.name = "GliderNoseCone";
        noseCone.transform.SetParent(wing.transform, false);
        noseCone.transform.localPosition = new Vector3(0f, 0.045f, 0.96f);
        noseCone.transform.localScale = new Vector3(0.12f, 0.09f, 0.28f);
        Destroy(noseCone.GetComponent<Collider>());
        noseCone.GetComponent<Renderer>().material = goldMat;

        for (int side = -1; side <= 1; side += 2)
        {
            string sTag = side > 0 ? "R" : "L";
            GameObject thruster = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            thruster.name = "GliderThruster_" + sTag;
            thruster.transform.SetParent(wing.transform, false);
            thruster.transform.localPosition = new Vector3(side * 0.15f, 0.06f, -0.24f);
            thruster.transform.localRotation = Quaternion.Euler(90f, side * 4f, 0f);
            thruster.transform.localScale = new Vector3(0.11f, 0.18f, 0.11f);
            Destroy(thruster.GetComponent<Collider>());
            thruster.GetComponent<Renderer>().material = carbonMat;

            GameObject exhaust = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            exhaust.name = "GliderThrusterGlow_" + sTag;
            exhaust.transform.SetParent(wing.transform, false);
            exhaust.transform.localPosition = new Vector3(side * 0.16f, 0.06f, -0.42f);
            exhaust.transform.localScale = new Vector3(0.085f, 0.085f, 0.22f);
            Destroy(exhaust.GetComponent<Collider>());
            exhaust.GetComponent<Renderer>().material = glowMat;
        }

        // 4. A-Frame Suspension Struts & Forward Rigging Wires
        for (int side = -1; side <= 1; side += 2)
        {
            string sTag = side > 0 ? "R" : "L";
            CreateGliderRod(activeGliderObj.transform, "GliderStrut_" + sTag,
                new Vector3(side * 0.54f, 0.48f, 0.18f),
                new Vector3(side * 0.36f, -0.22f, 0.08f),
                0.032f, carbonMat);

            CreateGliderRod(activeGliderObj.transform, "GliderFrontCable_" + sTag,
                new Vector3(0f, 0.40f, 0.96f),
                new Vector3(side * 0.36f, -0.22f, 0.08f),
                0.014f, goldMat);
        }

        // 5. Ergonomic Control Handlebar & Padded Grips
        CreateGliderRod(activeGliderObj.transform, "GliderHandlebar",
            new Vector3(-0.44f, -0.22f, 0.08f),
            new Vector3(0.44f, -0.22f, 0.08f),
            0.036f, goldMat);

        for (int side = -1; side <= 1; side += 2)
        {
            GameObject grip = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            grip.name = "GliderGrip_" + (side > 0 ? "R" : "L");
            grip.transform.SetParent(activeGliderObj.transform, false);
            grip.transform.localPosition = new Vector3(side * 0.26f, -0.22f, 0.08f);
            grip.transform.localRotation = Quaternion.Euler(0f, 0f, 90f);
            grip.transform.localScale = new Vector3(0.058f, 0.11f, 0.058f);
            Destroy(grip.GetComponent<Collider>());
            grip.GetComponent<Renderer>().material = carbonMat;
        }
    }

    private static Mesh s_SweptGliderWingMesh;

    private static void CreateGliderRod(Transform parent, string name, Vector3 a, Vector3 b, float diameter, Material mat)
    {
        Vector3 delta = b - a;
        float len = delta.magnitude;
        if (len < 0.001f) return;
        GameObject rod = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        rod.name = name;
        rod.transform.SetParent(parent, false);
        rod.transform.localPosition = (a + b) * 0.5f;
        rod.transform.localRotation = Quaternion.FromToRotation(Vector3.up, delta / len);
        rod.transform.localScale = new Vector3(diameter, len * 0.5f, diameter);
        Destroy(rod.GetComponent<Collider>());
        rod.GetComponent<Renderer>().material = mat;
    }

    private static Mesh GetOrCreateSweptGliderWingMesh()
    {
        if (s_SweptGliderWingMesh != null) return s_SweptGliderWingMesh;

        Mesh mesh = new Mesh();
        mesh.name = "SweptGullWingGliderCanopy";

        // 7 spanwise stations from Left Tip (-3) to Right Tip (+3), each with a Leading Edge (front) and Trailing Edge (back)
        float[] sx = { -1.86f, -1.22f, -0.58f,  0.00f,  0.58f,  1.22f,  1.86f };
        float[] sy = { -0.08f,  0.09f,  0.16f,  0.04f,  0.16f,  0.09f, -0.08f };
        float[] zF = { -0.24f,  0.20f,  0.62f,  0.92f,  0.62f,  0.20f, -0.24f };
        float[] zB = { -0.74f, -0.44f, -0.58f, -0.22f, -0.58f, -0.44f, -0.74f };
        const float halfThick = 0.026f;

        // 7 stations * 4 vertices per station (TopFront, TopBack, BotFront, BotBack) = 28 vertices
        Vector3[] verts = new Vector3[28];
        Vector2[] uvs = new Vector2[28];
        for (int i = 0; i < 7; i++)
        {
            int b = i * 4;
            verts[b + 0] = new Vector3(sx[i], sy[i] + halfThick, zF[i]);
            verts[b + 1] = new Vector3(sx[i], sy[i] + halfThick * 0.6f, zB[i]);
            verts[b + 2] = new Vector3(sx[i], sy[i] - halfThick, zF[i]);
            verts[b + 3] = new Vector3(sx[i], sy[i] - halfThick * 0.6f, zB[i]);

            float u = (sx[i] + 1.86f) / 3.72f;
            uvs[b + 0] = new Vector2(u, 1f);
            uvs[b + 1] = new Vector2(u, 0f);
            uvs[b + 2] = new Vector2(u, 1f);
            uvs[b + 3] = new Vector2(u, 0f);
        }

        List<int> tris = new List<int>(168);
        for (int i = 0; i < 6; i++)
        {
            int a = i * 4;
            int c = (i + 1) * 4;

            // Top surface (+Y normal: looking from above, +X is right, +Z is up)
            tris.Add(a + 1); tris.Add(a + 0); tris.Add(c + 0);
            tris.Add(a + 1); tris.Add(c + 0); tris.Add(c + 1);

            // Bottom surface (-Y normal)
            tris.Add(a + 2); tris.Add(a + 3); tris.Add(c + 3);
            tris.Add(a + 2); tris.Add(c + 3); tris.Add(c + 2);

            // Leading edge (+Z normal)
            tris.Add(a + 0); tris.Add(a + 2); tris.Add(c + 2);
            tris.Add(a + 0); tris.Add(c + 2); tris.Add(c + 0);

            // Trailing edge (-Z normal)
            tris.Add(a + 3); tris.Add(a + 1); tris.Add(c + 1);
            tris.Add(a + 3); tris.Add(c + 1); tris.Add(c + 3);
        }

        // Left wingtip cap (station 0, -X normal)
        tris.Add(0); tris.Add(1); tris.Add(3);
        tris.Add(0); tris.Add(3); tris.Add(2);

        // Right wingtip cap (station 6, +X normal)
        int r = 6 * 4;
        tris.Add(r + 1); tris.Add(r + 0); tris.Add(r + 2);
        tris.Add(r + 1); tris.Add(r + 2); tris.Add(r + 3);

        mesh.vertices = verts;
        mesh.uv = uvs;
        mesh.triangles = tris.ToArray();
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        s_SweptGliderWingMesh = mesh;
        return mesh;
    }

    public void UpdateSkydivingState(float move, float strafe)
    {
        if (!isSkydiving || isNetworkRemote) return;
        float dt = Mathf.Min(Time.deltaTime, DROP_MAX_DELTA_TIME);
        float height = GetDropHeight();
        if (!isGliding)
        {
            bool aiNeedsGlider = false;
            if (isAI && hasAiRoamTarget)
            {
                Vector3 toLanding = aiRoamTarget - transform.position;
                toLanding.y = 0f;
                // Open early enough to preserve range to distant POIs, including the turn toward them.
                float glideRange = height / GLIDER_DESCENT_SPEED * (14.5f * GLIDE_SPEED_SCALE);
                aiNeedsGlider = height <= aiGliderDeployHeight || toLanding.magnitude + 70f >= glideRange * 0.8f;
            }
            if (height <= GLIDER_AUTO_DEPLOY_HEIGHT || aiNeedsGlider) DeployGlider();
        }

        bool diving = !isGliding && move > 0.1f && lookPitch >= 45f;
        float descentSpeed = isGliding ? GLIDER_DESCENT_SPEED : (diving ? FREEFALL_DIVE_SPEED : FREEFALL_SPEED);
        verticalVelocity = Mathf.MoveTowards(verticalVelocity, -descentSpeed,
            dt * (isGliding ? 16f : FREEFALL_ACCELERATION));

        // Keep original glide speeds and descent for the full bus-to-POI reach.
        float forwardSpeed = isGliding
            ? ((move > 0.1f) ? 14.5f : (move < -0.1f ? 5.5f : 10f)) * GLIDE_SPEED_SCALE
            : move * FREEFALL_STEERING_SPEED;
        float strafeSpeed = isGliding ? 8.5f * GLIDE_SPEED_SCALE : FREEFALL_STEERING_SPEED;
        Vector3 glideHoriz = transform.forward * forwardSpeed + transform.right * strafe * strafeSpeed;
        if (!isGliding) glideHoriz = Vector3.ClampMagnitude(glideHoriz, FREEFALL_STEERING_SPEED);
        if (externalVelocity.sqrMagnitude > 0.01f)
        {
            glideHoriz += new Vector3(externalVelocity.x, 0f, externalVelocity.z);
            externalVelocity = Vector3.Lerp(externalVelocity, Vector3.zero, dt * 4f);
        }
        if (isGliding && activeGliderObj != null)
            activeGliderObj.transform.localRotation = Quaternion.Slerp(activeGliderObj.transform.localRotation,
                Quaternion.Euler(0f, 0f, -strafe * 18f), dt * 8f);
        ApplyDropPose(strafe, dt);

        Vector3 totalDelta = (glideHoriz + Vector3.up * verticalVelocity) * dt;
        // Clamp against the destination surface as well as sweeping the CharacterController.
        float destinationY = GetDropSurfaceHeight(transform.position + new Vector3(totalDelta.x, 0f, totalDelta.z));
        if (destinationY > -800f && transform.position.y >= destinationY)
            totalDelta.y = Mathf.Max(totalDelta.y, destinationY - transform.position.y);
        float startY = transform.position.y;
        bool usedController = characterController != null && characterController.enabled;
        if (usedController)
            characterController.Move(totalDelta);
        else
            transform.position += totalDelta;

        float surfaceY = GetDropSurfaceHeight(transform.position);
        // Below also means "on another pig / bus / tree". Only surface proximity can finish a drop.
        if (surfaceY > -800f && Mathf.Abs(transform.position.y - surfaceY) <= DROP_LANDING_DISTANCE)
        {
            LandFromSkydiving(surfaceY);
            return;
        }

        // Resting on a roof edge or ledge: the centre ray misses the roof, so probe the capsule footprint.
        bool touchingSomething = usedController &&
            (characterController.collisionFlags & (CollisionFlags.Below | CollisionFlags.Sides)) != 0;
        if (usedController && (characterController.collisionFlags & CollisionFlags.Below) != 0)
        {
            float r = characterController.radius * 0.9f;
            for (int i = 0; i < 8; i++)
            {
                float a = i * (Mathf.PI * 0.25f);
                Vector3 probe = transform.position + new Vector3(Mathf.Cos(a) * r, 0f, Mathf.Sin(a) * r);
                float edgeY = GetDropSurfaceHeight(probe);
                if (edgeY > -800f && Mathf.Abs(transform.position.y - edgeY) <= DROP_LANDING_DISTANCE)
                {
                    LandFromSkydiving(edgeY, true);
                    return;
                }
            }
        }

        // Last resort: pinned on geometry and not descending (eaves, wall corners, props) -> end the drop
        // so normal walking physics take over instead of gliding in place forever.
        float wantedDown = -totalDelta.y;
        float actualDown = startY - transform.position.y;
        if (touchingSomething && wantedDown > 0.001f && actualDown < wantedDown * 0.25f)
            dropStuckTimer += dt;
        else
            dropStuckTimer = 0f;
        if (dropStuckTimer >= 0.5f)
            LandFromSkydiving(surfaceY, true);
    }

    public void ForceCleanupGlider()
    {
        if (activeGliderObj != null)
        {
            Destroy(activeGliderObj);
            activeGliderObj = null;
        }
    }

    public void LandFromSkydiving(float groundY, bool force = false)
    {
        if (!isSkydiving || isNetworkRemote) return;
        if (!force)
        {
            float surfaceY = GetDropSurfaceHeight(transform.position);
            if (surfaceY <= -800f || Mathf.Abs(transform.position.y - surfaceY) > DROP_LANDING_DISTANCE) return;
        }
        dropStuckTimer = 0f;
        isSkydiving = false;
        isGliding = false;
        spawnDropGraceTimer = 0f;
        RestoreDropPose();
        verticalVelocity = -2.0f;
        externalVelocity = Vector3.zero;
        isGrounded = true;

        ForceCleanupGlider();

        SoundManager.PlayLand(transform.position, this);

        // Landing dust poof
        for (int i = 0; i < 6; i++)
        {
            GameObject dust = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            dust.transform.position = transform.position + UnityEngine.Random.insideUnitSphere * 0.45f;
            dust.transform.localScale = Vector3.one * UnityEngine.Random.Range(0.25f, 0.45f);
            Destroy(dust.GetComponent<Collider>());
            dust.GetComponent<Renderer>().material = PigGame.MakeMaterial(new Color(0.85f, 0.85f, 0.80f, 0.6f), null, 0.1f);
            Destroy(dust, 0.35f);
        }
    }
}

// ======================== PROJECTILE COMPONENT ========================

public class ArenaProjectile : MonoBehaviour, IPigParryable
{
    private PigFighter owner;
    private float damage;
    private float force;
    private float blastRadius;
    private Color blastColor;
    private bool isPumpkin = false;
    private TrailStyle trailStyle = TrailStyle.Rocket;
    private float lifeTimer = 4.0f;

    public enum TrailStyle { Rocket, Pumpkin, Bubbles, Coins }
    private bool hasExploded = false;
    private float trailTimer = 0f;
    private Rigidbody body;
    private float flightSpeed = 30f;
    private int netId, netGen;
    private readonly PigNetHold hold = new PigNetHold();

    public int NetId => netId;
    public int NetGen => netGen;
    public PigFighter NetOwner => owner;
    public PigNetHold Hold => hold;
    public Rigidbody NetBody => body;

    private void OnDestroy() { PigProjectileRegistry.Remove(this); PigParryNet.Unregister(netId); }

    /// <summary>Parried: fly back at the shooter as the parrier's projectile (same damage, parrier's team and credit).</summary>
    public void NetReflect(PigFighter parrier, Vector3 pos, Vector3 dir)
    {
        if (hasExploded || parrier == null) return;
        PigFighter shooter = owner;
        flightSpeed = PigParry.ReflectSpeed(flightSpeed);
        PigParry.ApplyReflect(this, body, shooter, parrier, pos, dir, flightSpeed);
        owner = parrier;
        netGen++;
        hold.active = false;
        lifeTimer = Mathf.Max(lifeTimer, PigBlockSettings.ReflectMinLife);
    }

    public void NetHit(PigFighter victim, Vector3 pos)
    {
        if (hasExploded) return;
        if (victim != null) transform.position = pos;
        Explode();
    }

    public void Init(PigFighter shooter, float dmg, float pForce, float radius, Color color, bool pumpkin = false, TrailStyle? style = null)
    {
        owner = shooter;
        PigProjectileRegistry.Add(this, shooter);
        body = GetComponent<Rigidbody>();
        if (body != null && body.linearVelocity.sqrMagnitude > 0.01f) flightSpeed = body.linearVelocity.magnitude;
        netId = PigParryNet.Register(this, shooter);
        damage = dmg;
        force = pForce;
        blastRadius = radius;
        blastColor = color;
        isPumpkin = pumpkin;
        trailStyle = style ?? (pumpkin ? TrailStyle.Pumpkin : TrailStyle.Rocket);

        // Ignore collision with all colliders of the shooter
        Collider projCol = GetComponent<Collider>();
        if (projCol != null && owner != null)
        {
            Collider[] ownerCols = owner.GetComponentsInChildren<Collider>();
            foreach (var c in ownerCols)
            {
                if (c != null) Physics.IgnoreCollision(projCol, c);
            }
        }
    }

    private void Update()
    {
        if (PigParryNet.TickHold(this, Time.deltaTime)) return;   // waiting for the victim owner's verdict
        lifeTimer -= Time.deltaTime;
        if (lifeTimer <= 0f && !hasExploded)
        {
            Explode();
            return;
        }

        // Continuous pig hurtbox check so fast projectiles never pass through CharacterControllers
        if (!hasExploded && PigGame.Instance != null && PigGame.Instance.allFighters != null)
        {
            var allPigs = PigGame.Instance.allFighters;
            for (int i = 0; i < allPigs.Count; i++)
            {
                PigFighter p = allPigs[i];
                if (p == null || p == owner || p.isEliminated || p.isSkydiving || p.isBattleBusPassenger || (owner != null && owner.IsAlly(p))) continue;
                Vector3 pigCenter = p.transform.position + Vector3.up * 0.7f;
                if (Vector3.Distance(transform.position, pigCenter) <= 1.25f)
                {
                    if (PigParryNet.Contact(this, p)) return;
                    Explode();
                    return;
                }
            }
        }

        // In-flight trail VFX
        trailTimer -= Time.deltaTime;
        if (trailTimer <= 0f)
        {
            trailTimer = 0.045f;
            SpawnInFlightTrail();
        }
    }

    private void SpawnInFlightTrail()
    {
        if (trailStyle == TrailStyle.Bubbles || trailStyle == TrailStyle.Coins)
        {
            bool bubbles = trailStyle == TrailStyle.Bubbles;
            GameObject p = GameObject.CreatePrimitive(bubbles ? PrimitiveType.Sphere : PrimitiveType.Cylinder);
            p.name = bubbles ? "TrailBubble" : "TrailCoin";
            p.transform.position = transform.position + UnityEngine.Random.insideUnitSphere * 0.35f;
            p.transform.localScale = bubbles
                ? Vector3.one * UnityEngine.Random.Range(0.10f, 0.26f)
                : new Vector3(0.18f, 0.02f, 0.18f);
            p.transform.rotation = UnityEngine.Random.rotation;
            Destroy(p.GetComponent<Collider>());
            Color c = bubbles ? new Color(0.70f, 0.92f, 1f) : new Color(1f, 0.84f, 0.2f);
            p.GetComponent<Renderer>().sharedMaterial = PigGame.MakeMaterial(c, null, 0.9f, bubbles ? 0f : 0.9f, c * 1.4f);
            Destroy(p, bubbles ? 0.45f : 0.35f);
            return;
        }

        if (isPumpkin)
        {
            // Orange & purple mystic cursed ember sparks
            GameObject spark = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            spark.name = "PumpkinEmber";
            spark.transform.position = transform.position + UnityEngine.Random.insideUnitSphere * 0.25f;
            spark.transform.localScale = Vector3.one * UnityEngine.Random.Range(0.16f, 0.32f);
            Destroy(spark.GetComponent<Collider>());
            Color col = UnityEngine.Random.value > 0.5f ? new Color(1f, 0.45f, 0f) : new Color(0.85f, 0.2f, 0.95f);
            spark.GetComponent<Renderer>().material = PigGame.MakeMaterial(col, null, 0.1f, 0f, col * 2.5f);
            Destroy(spark, 0.28f);
        }
        else
        {
            // Supersonic jet flame and smoke contrail
            Vector3 exhaustPos = transform.position - transform.forward * 0.9f;

            // Cyan plasma flame puff
            GameObject flame = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            flame.name = "ContrailFlame";
            flame.transform.position = exhaustPos;
            flame.transform.localScale = Vector3.one * UnityEngine.Random.Range(0.2f, 0.35f);
            Destroy(flame.GetComponent<Collider>());
            Color flameCol = new Color(0.15f, 0.85f, 1f);
            flame.GetComponent<Renderer>().material = PigGame.MakeMaterial(flameCol, null, 0.1f, 0f, flameCol * 2.5f);
            Destroy(flame, 0.15f);

            // Expanding smoke cloud
            GameObject smoke = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            smoke.name = "RocketSmoke";
            smoke.transform.position = exhaustPos + UnityEngine.Random.insideUnitSphere * 0.12f;
            smoke.transform.localScale = Vector3.one * UnityEngine.Random.Range(0.3f, 0.52f);
            Destroy(smoke.GetComponent<Collider>());
            smoke.GetComponent<Renderer>().material = PigGame.MakeMaterial(new Color(0.85f, 0.88f, 0.92f, 0.55f), null, 0.1f);
            Destroy(smoke, 0.32f);
        }
    }

    private void OnCollisionEnter(Collision collision)
    {
        if (hasExploded || hold.active) return;

        // Don't collide with shooter or teammates
        if (owner != null)
        {
            if (collision.transform == owner.transform || collision.transform.IsChildOf(owner.transform))
                return;

            PigFighter hitPig = collision.gameObject.GetComponentInParent<PigFighter>();
            if (hitPig != null && owner.IsAlly(hitPig))
                return;
            if (hitPig != null && PigParryNet.Contact(this, hitPig)) return;
        }

        Explode();
    }

    private void Explode()
    {
        if (hasExploded) return;
        hasExploded = true;
        SoundManager.PlayExplosion(transform.position, owner);

        PigAbilityVisuals.CreateHighQualityExplosion(transform.position, blastRadius, blastColor, isPumpkin);

        if (PigGame.Instance != null && PigGame.Instance.allFighters != null)
        {
            var pigs = PigGame.Instance.allFighters;
            for (int i = 0; i < pigs.Count; i++)
            {
                PigFighter p = pigs[i];
                if (p == null || p == owner || p.isEliminated || p.isSkydiving || p.isBattleBusPassenger || (owner != null && owner.IsAlly(p))) continue;
                float d = Vector3.Distance(transform.position, p.transform.position + Vector3.up * 0.65f);
                if (d <= blastRadius)
                {
                    Vector3 dir = (p.transform.position - transform.position).normalized;
                    dir.y = 0.45f;
                    float falloff = 1f - (d / blastRadius);
                    p.TakeDamage(damage * falloff, dir, force * falloff, owner, cause: PigKillCause.Ability);
                }
            }
        }

        Destroy(gameObject);
    }
}

public class LassoProjectile : MonoBehaviour, IPigParryable
{
    private PigFighter owner;
    private float damage;
    private float range;
    private float traveledDist = 0f;
    private Vector3 startPos;
    private bool hasHit = false;
    private bool reflected = false;   // parried: now owned by the parrier, yanks the Sheriff toward them
    private Rigidbody body;
    private float flightSpeed = 30f;
    private int netId, netGen;
    private readonly PigNetHold hold = new PigNetHold();

    public int NetId => netId;
    public int NetGen => netGen;
    public PigFighter NetOwner => owner;
    public PigNetHold Hold => hold;
    public Rigidbody NetBody => body;

    private void OnDestroy() { PigProjectileRegistry.Remove(this); PigParryNet.Unregister(netId); }

    public void NetReflect(PigFighter parrier, Vector3 pos, Vector3 dir)
    {
        if (hasHit || parrier == null) return;
        PigFighter sheriff = owner;
        flightSpeed = PigParry.ReflectSpeed(flightSpeed);
        PigParry.ApplyReflect(this, body, sheriff, parrier, pos, dir, flightSpeed);
        owner = parrier;
        reflected = true;
        netGen++;
        hold.active = false;
        startPos = pos;
        if (sheriff != null) range = Mathf.Max(range, Vector3.Distance(pos, sheriff.transform.position) + 4f);
    }

    public void NetHit(PigFighter victim, Vector3 pos)
    {
        if (hasHit) return;
        if (victim != null && owner != null && !victim.isEliminated) LassoHit(victim);
        else { hasHit = true; Destroy(gameObject); }
    }

    /// <summary>Lasso connects: target is pulled toward the owner. A normal lasso also pulls the Sheriff in; a reflected one doesn't move the parrier.</summary>
    private void LassoHit(PigFighter hitPig)
    {
        hasHit = true;
        Vector3 pullDir = (owner.transform.position - hitPig.transform.position).normalized;
        pullDir.y = 0.25f;
        hitPig.TakeDamage(damage, pullDir, 18f, owner, cause: PigKillCause.Ability);
        SoundManager.PlayLassoWhip(hitPig.transform.position, owner);
        if (!reflected) owner.externalVelocity += (hitPig.transform.position - owner.transform.position).normalized * 12f;
        Destroy(gameObject);
    }

    public void Init(PigFighter shooter, float dmg, float maxRange)
    {
        owner = shooter;
        PigProjectileRegistry.Add(this, shooter);
        body = GetComponent<Rigidbody>();
        if (body != null && body.linearVelocity.sqrMagnitude > 0.01f) flightSpeed = body.linearVelocity.magnitude;
        netId = PigParryNet.Register(this, shooter);
        damage = dmg;
        range = maxRange;
        startPos = transform.position;

        Collider col = GetComponent<Collider>();
        if (col != null && owner != null)
        {
            Collider[] ownerCols = owner.GetComponentsInChildren<Collider>();
            foreach (var c in ownerCols)
            {
                if (c != null) Physics.IgnoreCollision(col, c);
            }
        }
    }

    private void Update()
    {
        if (PigParryNet.TickHold(this, Time.deltaTime)) return;
        transform.Rotate(Vector3.forward * 480f * Time.deltaTime, Space.Self);
        traveledDist = Vector3.Distance(startPos, transform.position);

        if (!hasHit && owner != null && PigGame.Instance != null && PigGame.Instance.allFighters != null)
        {
            var allPigs = PigGame.Instance.allFighters;
            for (int i = 0; i < allPigs.Count; i++)
            {
                PigFighter hitPig = allPigs[i];
                if (hitPig == null || hitPig == owner || hitPig.isEliminated || hitPig.isSkydiving || hitPig.isBattleBusPassenger || owner.IsAlly(hitPig)) continue;
                Vector3 pigCenter = hitPig.transform.position + Vector3.up * 0.7f;
                if (Vector3.Distance(transform.position, pigCenter) <= 1.35f)
                {
                    if (PigParryNet.Contact(this, hitPig)) return;
                    LassoHit(hitPig);
                    return;
                }
            }
        }

        if (traveledDist >= range && !hasHit)
        {
            TriggerSlingshot();
            return;
        }

        if (UnityEngine.Random.value > 0.5f)
        {
            GameObject spark = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            spark.transform.position = transform.position + UnityEngine.Random.insideUnitSphere * 0.2f;
            spark.transform.localScale = Vector3.one * UnityEngine.Random.Range(0.12f, 0.22f);
            Destroy(spark.GetComponent<Collider>());
            Color gold = new Color(0.95f, 0.75f, 0.25f);
            spark.GetComponent<Renderer>().material = PigGame.MakeMaterial(gold, null, 0.1f, 0f, gold * 2.5f);
            Destroy(spark, 0.2f);
        }
    }

    private void OnCollisionEnter(Collision col)
    {
        if (hasHit || hold.active) return;

        if (owner != null)
        {
            if (col.transform == owner.transform || col.transform.IsChildOf(owner.transform)) return;
            PigFighter hitPig = col.gameObject.GetComponentInParent<PigFighter>();
            if (hitPig != null)
            {
                if (owner.IsAlly(hitPig)) return;
                if (PigParryNet.Contact(this, hitPig)) return;
                LassoHit(hitPig);
                return;
            }
        }

        TriggerSlingshot();
    }

    private void TriggerSlingshot()
    {
        if (hasHit) return;
        hasHit = true;

        if (owner != null && !reflected)
        {
            owner.externalVelocity += owner.transform.forward * 20f + Vector3.up * 3f;
            SoundManager.PlayLassoWhip(owner.transform.position, owner);
        }

        Destroy(gameObject);
    }
}

public class HolidayPresentBomb : MonoBehaviour, IPigParryable
{
    private PigFighter owner;
    private float damage;
    private float force;
    private float radius;
    private float lifeTimer = 3.0f;
    private bool hasExploded = false;
    private Rigidbody body;
    private float flightSpeed = 30f;
    private int netId, netGen;
    private readonly PigNetHold hold = new PigNetHold();

    public int NetId => netId;
    public int NetGen => netGen;
    public PigFighter NetOwner => owner;
    public PigNetHold Hold => hold;
    public Rigidbody NetBody => body;

    private void OnDestroy() { PigProjectileRegistry.Remove(this); PigParryNet.Unregister(netId); }

    public void NetReflect(PigFighter parrier, Vector3 pos, Vector3 dir)
    {
        if (hasExploded || parrier == null) return;
        PigFighter shooter = owner;
        flightSpeed = PigParry.ReflectSpeed(flightSpeed);
        PigParry.ApplyReflect(this, body, shooter, parrier, pos, dir, flightSpeed);
        owner = parrier;
        netGen++;
        hold.active = false;
        lifeTimer = Mathf.Max(lifeTimer, PigBlockSettings.ReflectMinLife);
    }

    public void NetHit(PigFighter victim, Vector3 pos)
    {
        if (hasExploded) return;
        if (victim != null) transform.position = pos;
        Explode();
    }

    public void Init(PigFighter shooter, float dmg, float f, float rad)
    {
        owner = shooter;
        PigProjectileRegistry.Add(this, shooter);
        body = GetComponent<Rigidbody>();
        if (body != null && body.linearVelocity.sqrMagnitude > 0.01f) flightSpeed = body.linearVelocity.magnitude;
        netId = PigParryNet.Register(this, shooter);
        damage = dmg;
        force = f;
        radius = rad;

        Collider col = GetComponent<Collider>();
        if (col != null && owner != null)
        {
            Collider[] ownerCols = owner.GetComponentsInChildren<Collider>();
            foreach (var c in ownerCols)
            {
                if (c != null) Physics.IgnoreCollision(col, c);
            }
        }
    }

    private void Update()
    {
        if (PigParryNet.TickHold(this, Time.deltaTime)) return;
        lifeTimer -= Time.deltaTime;
        if (lifeTimer <= 0f && !hasExploded)
        {
            Explode();
            return;
        }

        if (!hasExploded && owner != null && PigGame.Instance != null && PigGame.Instance.allFighters != null)
        {
            var allPigs = PigGame.Instance.allFighters;
            for (int i = 0; i < allPigs.Count; i++)
            {
                PigFighter p = allPigs[i];
                if (p == null || p == owner || p.isEliminated || p.isSkydiving || p.isBattleBusPassenger || owner.IsAlly(p)) continue;
                if (Vector3.Distance(transform.position, p.transform.position + Vector3.up * 0.7f) <= 1.3f)
                {
                    if (PigParryNet.Contact(this, p)) return;
                    Explode();
                    return;
                }
            }
        }

        if (UnityEngine.Random.value > 0.45f)
        {
            GameObject spark = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            spark.transform.position = transform.position + UnityEngine.Random.insideUnitSphere * 0.35f;
            spark.transform.localScale = Vector3.one * UnityEngine.Random.Range(0.14f, 0.26f);
            Destroy(spark.GetComponent<Collider>());
            Color frost = new Color(0.4f, 0.9f, 1f);
            spark.GetComponent<Renderer>().material = PigGame.MakeMaterial(frost, null, 0.1f, 0f, Color.white * 2f);
            Destroy(spark, 0.25f);
        }
    }

    private void OnCollisionEnter(Collision col)
    {
        if (hasExploded || hold.active) return;

        if (owner != null)
        {
            if (col.transform == owner.transform || col.transform.IsChildOf(owner.transform)) return;
            PigFighter hitPig = col.gameObject.GetComponentInParent<PigFighter>();
            if (hitPig != null && owner.IsAlly(hitPig)) return; // flies past teammates
            if (hitPig != null && PigParryNet.Contact(this, hitPig)) return;
        }

        // Bursts on the first thing it touches (ground, wall, tree, enemy pig); it never bounces
        Explode();
    }

    private void Explode()
    {
        if (hasExploded) return;
        hasExploded = true;

        SoundManager.PlayExplosion(transform.position, owner);
        SoundManager.PlayHolidayJingle(transform.position, owner);

        PigAbilityVisuals.CreateBlizzardExplosion(transform.position, radius);

        if (PigGame.Instance != null && PigGame.Instance.allFighters != null)
        {
            var pigs = PigGame.Instance.allFighters;
            for (int i = 0; i < pigs.Count; i++)
            {
                PigFighter p = pigs[i];
                if (p == null || p == owner || p.isEliminated || p.isSkydiving || p.isBattleBusPassenger || (owner != null && owner.IsAlly(p))) continue;
                float d = Vector3.Distance(transform.position, p.transform.position + Vector3.up * 0.65f);
                if (d <= radius)
                {
                    Vector3 dir = (p.transform.position - transform.position).normalized;
                    dir.y = 0.5f;
                    float falloff = 1f - (d / radius);
                    p.TakeDamage(damage * falloff, dir, force * falloff, owner, cause: PigKillCause.Ability);
                }
            }
        }

        Destroy(gameObject);
    }
}

// ======================== [E] GROUND ZONES: MUD WALLOW & OIL SLICK ========================

/// <summary>
/// Ground puddle left by a secondary ability. Every machine spawns the same puddle (abilities are replicated),
/// but each machine only applies effects to the fighters it owns (its own player, or the Host's AI),
/// so slows / spin-outs happen exactly once per fighter.
/// </summary>
public class PigEffectZone : MonoBehaviour
{
    public enum ZoneType { Mud, Oil, Fire }

    private ZoneType zoneType;
    private PigFighter owner;
    private float radius;
    private float lifetime;
    private float timer = 0f;
    private readonly List<Transform> bubbles = new List<Transform>();
    private readonly List<float> bubbleBaseY = new List<float>();
    private readonly List<Vector3> bubbleBaseScale = new List<Vector3>();
    private PigGroundDecal ground;   // the puddle drawn on the surface; also answers "is this pig standing in it?"
    private bool modelVisual;        // fire trail art model: fades by transform scale instead of the decal

    // A pig counts as inside when its feet are this close to the effect's surface (not on the floor above/below)
    private const float ZONE_FEET_BELOW = 0.6f;
    private const float ZONE_FEET_ABOVE = 1.5f;

    public static PigEffectZone Spawn(ZoneType type, PigFighter owner, Vector3 center, float radius, float duration)
    {
        float groundY = PigFighter.GetGroundHeight(center, null, 3f);
        if (groundY > -800f) center.y = groundY;

        GameObject root = new GameObject(type == ZoneType.Mud ? "MudWallowZone" : (type == ZoneType.Oil ? "OilSlickZone" : "DerbyFireTrail"));
        root.transform.position = center;

        bool mud = type == ZoneType.Mud;
        bool fire = type == ZoneType.Fire;

        // Demolition Derby fire trail: real art (Assets/Abilities/Ultimates/ult_hotrod_fire) if present
        if (fire)
        {
            GameObject fireModel = PigAbilityVisuals.TryInstantiateUltModel("ult_hotrod_fire", root.transform);
            if (fireModel != null)
            {
                fireModel.transform.localScale = new Vector3(radius, 1f, radius);
                PigEffectZone modelZone = root.AddComponent<PigEffectZone>();
                modelZone.zoneType = type;
                modelZone.owner = owner;
                modelZone.radius = radius;
                modelZone.lifetime = duration;
                modelZone.modelVisual = true;
                modelZone.ground = PigGroundDecal.CreateDisc(root.transform, center, radius, null, "FireGroundSampler");
                return modelZone;
            }
        }

        Material puddleMat = fire
            ? PigGame.MakeMaterial(new Color(0.25f, 0.06f, 0.02f), null, 0.2f, 0f, new Color(0.9f, 0.25f, 0.05f) * 0.8f)
            : (mud
                ? PigGame.MakeMaterial(new Color(0.30f, 0.20f, 0.11f), null, 0.55f)
                : PigGame.MakeMaterial(new Color(0.04f, 0.04f, 0.06f), null, 0.97f, 0.6f));

        PigEffectZone zone = root.AddComponent<PigEffectZone>();
        zone.zoneType = type;
        zone.owner = owner;
        zone.radius = radius;
        zone.lifetime = duration;
        zone.ground = PigGroundDecal.CreateDisc(root.transform, center, radius, puddleMat, "Puddle");

        // Mud: bubbling blobs. Oil: rainbow sheen patches.
        Color[] sheen = { new Color(0.55f, 0.25f, 0.9f), new Color(0.1f, 0.75f, 0.7f), new Color(0.9f, 0.6f, 0.15f) };
        // Fire: a few flickering flame blobs (PLACEHOLDER: replace with a fire particle system)
        Color[] flames = { new Color(1f, 0.45f, 0.05f), new Color(1f, 0.8f, 0.15f), new Color(0.95f, 0.2f, 0.05f) };
        int blobCount = fire ? 3 : 6;
        for (int i = 0; i < blobCount; i++)
        {
            GameObject blob = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            blob.name = fire ? "Flame" : (mud ? "MudBubble" : "OilSheen");
            blob.transform.SetParent(root.transform, false);
            Vector2 r = UnityEngine.Random.insideUnitCircle * radius * 0.75f;
            float baseY = zone.ground.TryGetSurfaceY(center + new Vector3(r.x, 0f, r.y), out float sy) ? sy - center.y + 0.03f : 0.03f;
            blob.transform.localPosition = new Vector3(r.x, baseY, r.y);
            zone.bubbleBaseY.Add(baseY);
            blob.transform.localScale = fire ? new Vector3(0.45f, 0.9f, 0.45f)
                : (mud ? Vector3.one * UnityEngine.Random.Range(0.2f, 0.4f) : new Vector3(0.9f, 0.01f, 0.6f));
            Object.Destroy(blob.GetComponent<Collider>());
            blob.GetComponent<Renderer>().sharedMaterial = fire
                ? PigGame.MakeMaterial(flames[i % flames.Length], null, 0.1f, 0f, flames[i % flames.Length] * 2.5f)
                : mud
                ? PigGame.MakeMaterial(new Color(0.38f, 0.26f, 0.15f), null, 0.7f)
                : PigGame.MakeMaterial(sheen[i % sheen.Length], null, 0.95f, 0.5f, sheen[i % sheen.Length] * 0.6f);
            zone.bubbles.Add(blob.transform);
            zone.bubbleBaseScale.Add(blob.transform.localScale);
        }
        return zone;
    }

    private void Update()
    {
        float dt = Time.deltaTime;
        timer += dt;
        if (timer >= lifetime || PigGame.Instance == null)
        {
            Destroy(gameObject);
            return;
        }

        // Fade out over the last half second, bob the mud bubbles
        float fade = Mathf.Clamp01((lifetime - timer) / 0.5f);
        if (modelVisual) transform.localScale = new Vector3(fade, 1f, fade);
        if (ground != null) ground.SetRadiusScale(fade);   // stays on the surface while shrinking
        if (zoneType == ZoneType.Mud || zoneType == ZoneType.Fire)
        {
            for (int i = 0; i < bubbles.Count; i++)
            {
                if (bubbles[i] == null) continue;
                Vector3 lp = bubbles[i].localPosition;
                lp.y = bubbleBaseY[i] + Mathf.Abs(Mathf.Sin(Time.time * 3f + i)) * 0.12f;
                bubbles[i].localPosition = lp;
                if (!modelVisual) bubbles[i].localScale = bubbleBaseScale[i] * fade;   // shrink with the puddle
            }
        }

        bool inNetworkMatch = PigMultiplayerController.Instance != null && PigMultiplayerController.Instance.isInMatch;
        var all = PigGame.Instance.allFighters;
        for (int i = 0; i < all.Count; i++)
        {
            PigFighter f = all[i];
            if (f == null || f.isEliminated || f.isSkydiving || f.isBattleBusPassenger) continue;
            if (inNetworkMatch && f.isNetworkRemote) continue; // that fighter's own machine applies the effect

            // On the surface the effect is drawn on (stairs/slopes), not on the floor above or below
            if (ground != null ? !ground.Contains(f.transform.position, ZONE_FEET_BELOW, ZONE_FEET_ABOVE)
                               : (f.transform.position - transform.position).magnitude > radius * fade) continue;

            if (f == owner)
            {
                // Classic Pig wallows to recover: +4 HP/s while standing in its own mud (rebalance: 6 -> 4)
                if (zoneType == ZoneType.Mud) f.currentHP = Mathf.Min(f.maxHP, f.currentHP + PigAbilityStats.MudHealPerSecond * dt);
                continue;
            }
            if (owner != null && owner.IsAlly(f)) continue;

            if (zoneType == ZoneType.Mud) f.ApplySlow(PigAbilityStats.MudSlowMultiplier, 0.25f);
            else if (zoneType == ZoneType.Oil) f.ApplySlip(PigAbilityStats.OilSpinOut); // rebalance: 1.5s -> 0.8s spin-out
            else if (Time.time >= f.nextBurnTickTime)
            {
                // Derby fire trail: burn ticks every 0.5s (overlapping trail pieces don't stack), applied by the victim's
                // own machine and credited to Hotrod
                f.nextBurnTickTime = Time.time + 0.5f;
                float dps = PigUltimateSettings.Get().demolitionDerby.fireTrailDamagePerSecond;
                f.TakeDamage(dps * 0.5f, Vector3.zero, 0f, owner, fromNetwork: true, cause: PigKillCause.FireTrail);
            }
        }
    }
}

// ======================== BIG BOSS PIG: HIRED GOONS ========================

/// <summary>
/// Small bodyguard pig that brawls the Boss's nearest enemy, then vanishes. Damage is credited to the Boss and,
/// like every hit, only counts on the Boss owner's machine (replicas on other machines are visual only).
/// </summary>
public class BossGoonMinion : MonoBehaviour
{
    private PigFighter owner;
    private float lifetime;
    private float timer = 0f;
    private float hitCooldown = 0.6f;
    private float retargetTimer = 0f;
    private PigFighter target;
    private Transform body;
    private float sideOffset;

    private const float MOVE_SPEED = 6.8f;
    private const float AGGRO_RANGE = 22f;
    private const float PUNCH_RANGE = 1.5f;
    private const float PUNCH_DAMAGE = PigAbilityStats.GoonPunchDamage;

    public static BossGoonMinion Spawn(PigFighter owner, Vector3 pos, float duration)
    {
        GameObject root = new GameObject("BossHiredGoon");
        float groundY = PigFighter.GetGroundHeight(pos, null, 3f);
        if (groundY > -800f) pos.y = groundY;
        root.transform.position = pos;
        root.transform.rotation = owner != null ? owner.transform.rotation : Quaternion.identity;

        BossGoonMinion goon = root.AddComponent<BossGoonMinion>();
        goon.owner = owner;
        goon.lifetime = duration;
        goon.sideOffset = UnityEngine.Random.value > 0.5f ? 1.8f : -1.8f;
        goon.body = BuildGoonModel(root.transform);
        PigAbilityVisuals.CreateHighQualityExplosion(pos + Vector3.up * 0.6f, 1.2f, new Color(0.25f, 0.25f, 0.28f), false);
        return goon;
    }

    private static Transform BuildGoonModel(Transform parent)
    {
        Material suit = PigGame.MakeMaterial(new Color(0.15f, 0.15f, 0.17f), null, 0.3f);
        Material skin = PigGame.MakeMaterial(new Color(0.93f, 0.72f, 0.70f), null, 0.25f);
        Material black = PigGame.MakeMaterial(new Color(0.05f, 0.05f, 0.06f), null, 0.6f);
        Material shirt = PigGame.MakeMaterial(new Color(0.92f, 0.92f, 0.94f), null, 0.2f);

        GameObject model = new GameObject("GoonModel");
        model.transform.SetParent(parent, false);
        model.transform.localScale = Vector3.one * 0.85f;

        GameObject Part(PrimitiveType t, string n, Vector3 lp, Vector3 ls, Material m, Vector3? euler = null)
        {
            GameObject g = GameObject.CreatePrimitive(t);
            g.name = n;
            g.transform.SetParent(model.transform, false);
            g.transform.localPosition = lp;
            g.transform.localScale = ls;
            if (euler.HasValue) g.transform.localRotation = Quaternion.Euler(euler.Value);
            Object.Destroy(g.GetComponent<Collider>());
            g.GetComponent<Renderer>().sharedMaterial = m;
            return g;
        }

        Part(PrimitiveType.Sphere, "SuitBody", new Vector3(0f, 0.75f, 0f), new Vector3(0.95f, 0.9f, 0.85f), suit);
        Part(PrimitiveType.Cube, "ShirtFront", new Vector3(0f, 0.85f, 0.38f), new Vector3(0.22f, 0.45f, 0.06f), shirt);
        Part(PrimitiveType.Sphere, "Head", new Vector3(0f, 1.42f, 0.05f), new Vector3(0.62f, 0.58f, 0.6f), skin);
        Part(PrimitiveType.Cylinder, "Snout", new Vector3(0f, 1.36f, 0.38f), new Vector3(0.26f, 0.08f, 0.22f), skin, new Vector3(90f, 0f, 0f));
        Part(PrimitiveType.Cube, "Sunglasses", new Vector3(0f, 1.52f, 0.31f), new Vector3(0.46f, 0.08f, 0.04f), black);
        Part(PrimitiveType.Cylinder, "HatBrim", new Vector3(0f, 1.70f, 0.02f), new Vector3(0.6f, 0.02f, 0.6f), black);
        Part(PrimitiveType.Sphere, "HatCrown", new Vector3(0f, 1.80f, 0.02f), new Vector3(0.40f, 0.26f, 0.40f), black);
        Part(PrimitiveType.Cylinder, "LegL", new Vector3(-0.2f, 0.2f, 0f), new Vector3(0.16f, 0.2f, 0.16f), suit);
        Part(PrimitiveType.Cylinder, "LegR", new Vector3(0.2f, 0.2f, 0f), new Vector3(0.16f, 0.2f, 0.16f), suit);
        return model.transform;
    }

    private void Update()
    {
        float dt = Time.deltaTime;
        timer += dt;
        hitCooldown -= dt;
        if (owner == null || owner.isEliminated || timer >= lifetime || PigGame.Instance == null)
        {
            PigAbilityVisuals.CreateHighQualityExplosion(transform.position + Vector3.up * 0.6f, 1.2f, new Color(0.25f, 0.25f, 0.28f), false);
            Destroy(gameObject);
            return;
        }

        retargetTimer -= dt;
        if (retargetTimer <= 0f || target == null || target.isEliminated || target.isSkydiving || target.isBattleBusPassenger)
        {
            retargetTimer = 0.4f;
            target = FindNearestEnemy();
        }

        Vector3 goal = target != null
            ? target.transform.position
            : owner.transform.position + owner.transform.right * sideOffset - owner.transform.forward * 1.2f;
        Vector3 toGoal = goal - transform.position;
        toGoal.y = 0f;
        float dist = toGoal.magnitude;

        float stopDist = target != null ? PUNCH_RANGE * 0.8f : 0.6f;
        if (dist > stopDist)
        {
            Vector3 step = toGoal.normalized * Mathf.Min(dist - stopDist, MOVE_SPEED * dt);
            Vector3 next = transform.position + step;
            float gy = PigFighter.GetGroundHeight(next, null, 2.5f);
            if (gy > -800f) next.y = gy;
            transform.position = next;
        }
        if (dist > 0.05f) transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.LookRotation(toGoal.normalized), dt * 12f);

        // Waddle
        if (body != null) body.localRotation = Quaternion.Euler(0f, 0f, Mathf.Sin(timer * 14f) * 6f);

        if (target != null && dist <= PUNCH_RANGE && hitCooldown <= 0f)
        {
            hitCooldown = 1.0f;
            Vector3 knock = (toGoal.normalized + Vector3.up * 0.3f).normalized;
            target.TakeDamage(PUNCH_DAMAGE, knock, 10f, owner, cause: PigKillCause.Secondary);
            SoundManager.PlayTackleHit(target.transform.position, owner);
            if (body != null) body.localScale = new Vector3(0.95f, 0.75f, 0.95f);
        }
        if (body != null) body.localScale = Vector3.Lerp(body.localScale, Vector3.one * 0.85f, dt * 10f);
    }

    private PigFighter FindNearestEnemy()
    {
        PigFighter best = null;
        float bestDist = AGGRO_RANGE;
        var all = PigGame.Instance.allFighters;
        for (int i = 0; i < all.Count; i++)
        {
            PigFighter f = all[i];
            if (f == null || f == owner || f.isEliminated || f.isSkydiving || f.isBattleBusPassenger || owner.IsAlly(f)) continue;
            float d = Vector3.Distance(transform.position, f.transform.position);
            if (d < bestDist) { bestDist = d; best = f; }
        }
        return best;
    }
}

// ======================== AGENT 67 ULT: SATELLITE STRIKE IMPACT ========================

/// <summary>
/// Red warning circle that becomes an orbital laser after PigUltimateSettings.satelliteStrike.warningDelay.
/// Spawned on every machine (locally by the caster, and from PR_UltStrike elsewhere). Only the caster's own
/// machine applies the damage, exactly like every other power, so nobody is hit twice.
/// PLACEHOLDER ART: ring/disc warning + cylinder beam + existing explosion. Replace with real VFX later.
/// </summary>
public class SatelliteStrikeZone : MonoBehaviour
{
    private PigGroundDecal warningDecal;
    private PigFighter owner;
    private float timer = 0f;
    private bool hasFired = false;
    private float warningDelay;
    private float radius;
    private GameObject warningRoot;
    private Transform warningDisc;
    private GameObject beamRoot;

    public static SatelliteStrikeZone Spawn(PigFighter owner, Vector3 groundPoint)
    {
        var cfg = PigUltimateSettings.Get().satelliteStrike;
        GameObject root = new GameObject("SatelliteStrike");
        root.transform.position = groundPoint;
        SatelliteStrikeZone zone = root.AddComponent<SatelliteStrikeZone>();
        zone.owner = owner;
        zone.warningDelay = Mathf.Max(0.1f, cfg.warningDelay);
        zone.radius = cfg.radius;
        zone.warningRoot = PigAbilityVisuals.CreateSatelliteWarningCircle(root.transform, cfg.radius, out zone.warningDisc);
        SoundManager.PlaySatelliteLock(groundPoint, cfg.activationSoundRange * 0.5f, owner);
        return zone;
    }

    private void Update()
    {
        timer += Time.deltaTime;

        if (!hasFired)
        {
            // Warning disc grows from the centre and pulses faster as impact approaches
            float t = Mathf.Clamp01(timer / warningDelay);
            if (warningDisc != null)
            {
                float pulse = 1f + Mathf.Sin(timer * Mathf.Lerp(6f, 22f, t)) * 0.04f;
                if (warningDecal == null) warningDecal = warningDisc.GetComponent<PigGroundDecal>();
                if (warningDecal != null) warningDecal.SetRadiusScale(t * pulse);   // grows over stairs/slopes
                else
                {
                    float d = radius * 2f * t * pulse;
                    warningDisc.localScale = new Vector3(d, 0.015f, d);
                }
            }
            else if (warningRoot != null)
            {
                // Real warning-circle art: shown at full size, pulsing faster as impact approaches
                float pulse = 1f + Mathf.Sin(timer * Mathf.Lerp(6f, 22f, t)) * 0.05f;
                warningRoot.transform.localScale = new Vector3(pulse, 1f, pulse);
            }
            if (timer >= warningDelay) Fire();
            return;
        }

        // Beam fades out over 0.6s
        float fade = 1f - Mathf.Clamp01((timer - warningDelay) / 0.6f);
        if (beamRoot != null) beamRoot.transform.localScale = new Vector3(fade, 1f, fade);
        if (fade <= 0f) Destroy(gameObject);
    }

    private void Fire()
    {
        hasFired = true;
        if (warningRoot != null) Destroy(warningRoot);

        var cfg = PigUltimateSettings.Get().satelliteStrike;
        Vector3 center = transform.position;
        beamRoot = PigAbilityVisuals.CreateSatelliteBeam(transform, cfg.radius);
        PigAbilityVisuals.CreateHighQualityExplosion(center + Vector3.up * 0.5f, cfg.radius, new Color(1f, 0.2f, 0.15f), false);
        SoundManager.PlayExplosion(center, owner);
        SoundManager.PlayBellySlamBoom(center, owner);

        // Damage: only the caster's machine (TakeDamage also ignores hits from a remote caster's replica)
        if (owner == null || owner.isNetworkRemote || PigGame.Instance == null) return;
        var all = PigGame.Instance.allFighters;
        for (int i = 0; i < all.Count; i++)
        {
            PigFighter p = all[i];
            if (p == null || p == owner || p.isEliminated || p.isSkydiving || p.isBattleBusPassenger || owner.IsAlly(p)) continue;
            Vector3 offset = p.transform.position - center;
            if (Mathf.Abs(offset.y) > cfg.radius) continue;
            Vector3 flat = new Vector3(offset.x, 0f, offset.z);
            if (flat.magnitude > cfg.radius) continue;
            Vector3 knock = ((flat.sqrMagnitude > 0.01f ? flat.normalized : Vector3.forward) + Vector3.up * 0.6f).normalized;
            p.TakeDamage(cfg.damage, knock, cfg.knockbackForce, owner, cause: PigKillCause.Ultimate);
        }
    }
}

// ======================== CELESTIAL ANGEL PIG ULT: HEAVEN'S HALO ========================

/// <summary>
/// Golden ring that stays in place. The Angel and its teammates inside heal, take less damage, and downed teammates
/// who stay inside for reviveDelaySeconds (1.5s) are auto-revived. Spawned on every machine (PR_UltStrike); each machine heals/revives only the pigs it
/// owns, while the damage reduction is checked geometrically on whichever machine processes a hit.
/// PLACEHOLDER ART: segmented gold ring + soft disc + light pillars + rising motes.
/// </summary>
public class HeavensHaloZone : MonoBehaviour
{
    private static readonly List<HeavensHaloZone> s_Active = new List<HeavensHaloZone>();

    private PigFighter owner;
    private int ownerTeamId;
    private float radius;
    private float lifetime;
    private float timer = 0f;
    private GameObject visual;
    private readonly Dictionary<PigFighter, float> reviveProgress = new Dictionary<PigFighter, float>();

    public static HeavensHaloZone Spawn(PigFighter owner, Vector3 groundPoint)
    {
        var cfg = PigUltimateSettings.Get().heavensHalo;
        GameObject root = new GameObject("HeavensHalo");
        root.transform.position = groundPoint;
        HeavensHaloZone zone = root.AddComponent<HeavensHaloZone>();
        zone.owner = owner;
        zone.ownerTeamId = owner != null ? owner.teamId : int.MinValue;
        zone.radius = cfg.radius;
        zone.lifetime = cfg.duration;
        zone.visual = PigAbilityVisuals.CreateHeavensHaloVisual(root.transform, cfg.radius);
        zone.ground = PigGroundDecal.CreateDisc(root.transform, groundPoint, cfg.radius, null, "HaloGroundSampler");
        s_Active.Add(zone);
        return zone;
    }

    // Feet within this of the halo's ground (generous above: jumping / hovering Angels still count), not other floors
    private const float HALO_FEET_BELOW = 1f;
    private const float HALO_FEET_ABOVE = 3f;
    private PigGroundDecal ground;

    private bool IsInside(PigFighter f)
    {
        if (ground != null) return ground.Contains(f.transform.position, HALO_FEET_BELOW, HALO_FEET_ABOVE);
        Vector3 d = f.transform.position - transform.position;
        if (d.y < -3f || d.y > 6f) return false;
        d.y = 0f;
        return d.magnitude <= radius;
    }

    private bool IsFriendly(PigFighter f) => f != null && (f == owner || f.teamId == ownerTeamId);

    /// <summary>Multiplier for damage taken by f: the strongest Halo it stands in (they don't stack).</summary>
    public static float GetDamageTakenMultiplier(PigFighter f)
    {
        if (f == null || s_Active.Count == 0) return 1f;
        float reduction = 0f;
        float cfgReduction = Mathf.Clamp01(PigUltimateSettings.Get().heavensHalo.damageReduction);
        for (int i = s_Active.Count - 1; i >= 0; i--)
        {
            HeavensHaloZone z = s_Active[i];
            if (z == null) { s_Active.RemoveAt(i); continue; }
            if (z.IsFriendly(f) && z.IsInside(f)) reduction = Mathf.Max(reduction, cfgReduction);
        }
        return 1f - reduction;
    }

    private void OnDestroy()
    {
        s_Active.Remove(this);
    }

    private void Update()
    {
        float dt = Time.deltaTime;
        timer += dt;
        if (timer >= lifetime || PigGame.Instance == null)
        {
            Destroy(gameObject);
            return;
        }

        // Grow in, spin, then shrink out over the last half second
        float scale = Mathf.Min(1f, timer / 0.25f) * Mathf.Clamp01((lifetime - timer) / 0.5f);
        if (visual != null)
        {
            visual.transform.localScale = new Vector3(Mathf.Max(0.01f, scale), 1f, Mathf.Max(0.01f, scale));
            visual.transform.Rotate(0f, 25f * dt, 0f);
        }

        var cfg = PigUltimateSettings.Get().heavensHalo;
        bool inNetworkMatch = PigMultiplayerController.Instance != null && PigMultiplayerController.Instance.isInMatch;
        var all = PigGame.Instance.allFighters;
        for (int i = 0; i < all.Count; i++)
        {
            PigFighter f = all[i];
            if (f == null || f.isEliminated || f.isBattleBusPassenger || !IsFriendly(f)) continue;
            if (inNetworkMatch && f.isNetworkRemote) continue; // that pig's own machine heals/revives it
            if (!IsInside(f)) { reviveProgress.Remove(f); continue; }

            if (f.isDowned)
            {
                // Squad bonus: downed teammates who stay inside for reviveDelaySeconds get back up automatically
                reviveProgress.TryGetValue(f, out float progress);
                progress += dt;
                if (progress >= cfg.reviveDelaySeconds)
                {
                    reviveProgress.Remove(f);
                    f.Revive(fromNetwork: false, hp: cfg.reviveHealth);
                }
                else
                {
                    reviveProgress[f] = progress;
                }
            }
            else
            {
                f.currentHP = Mathf.Min(f.maxHP, f.currentHP + cfg.healPerSecond * dt);
            }
        }
    }
}

// ======================== DEEP SEA AQUA PIG ULT: TSUNAMI ========================

/// <summary>
/// Wind-up, then a wide wave that sweeps forward. Spawned on every machine (PR_UltStrike carries origin + yaw).
/// Damage/knockback to enemies is applied only on the caster's machine; each machine gives the squad speed boost to the
/// teammates it owns. Pigs whose feet are high enough above the ground when it passes jump clean over it.
/// PLACEHOLDER ART: rising water column for the wind-up; curved box wall with foam crest + spray for the wave.
/// </summary>
public class TsunamiWave : MonoBehaviour
{
    private PigFighter owner;
    private int ownerTeamId;
    private Vector3 origin;
    private Vector3 forward;
    private float timer = 0f;
    private float traveled = 0f;
    private bool launched = false;
    private GameObject windupVisual;
    private GameObject waveVisual;
    private readonly HashSet<PigFighter> processed = new HashSet<PigFighter>();
    private bool reflected = false;     // one parry per wave
    private float travelLimit = -1f;    // < 0: cfg.travelDistance
    private int netId;                  // same on every machine (PigParryNet)

    private void OnDestroy() { PigParryNet.UnregisterWave(netId); }

    /// <summary>Host-accepted parry from the network: flip at the parry point.</summary>
    public void ApplyNetReflect(PigFighter parrier, Vector3 point)
    {
        if (reflected || parrier == null) return;
        Reflect(parrier, point);
    }

    public static TsunamiWave Spawn(PigFighter owner, Vector3 groundOrigin, float yaw)
    {
        GameObject root = new GameObject("Tsunami");
        root.transform.position = groundOrigin;
        root.transform.rotation = Quaternion.Euler(0f, yaw, 0f);
        TsunamiWave wave = root.AddComponent<TsunamiWave>();
        wave.owner = owner;
        wave.ownerTeamId = owner != null ? owner.teamId : int.MinValue;
        wave.origin = groundOrigin;
        wave.forward = root.transform.forward;
        wave.windupVisual = PigAbilityVisuals.CreateTsunamiWindupVisual(root.transform);
        wave.netId = PigParryNet.RegisterWave(wave, owner);
        return wave;
    }

    private void Update()
    {
        var cfg = PigUltimateSettings.Get().tsunami;
        float dt = Time.deltaTime;
        timer += dt;

        if (!launched)
        {
            // Wind-up: the water column swells for windupSeconds (everyone can see it coming)
            float t = Mathf.Clamp01(timer / Mathf.Max(0.05f, cfg.windupSeconds));
            if (windupVisual != null) windupVisual.transform.localScale = new Vector3(0.6f + t, (0.2f + t * 1.6f) * Mathf.Max(1f, cfg.waveHeight / 1.6f), 0.6f + t);
            if (timer >= cfg.windupSeconds)
            {
                launched = true;
                if (windupVisual != null) Destroy(windupVisual);
                waveVisual = PigAbilityVisuals.CreateTsunamiWaveVisual(transform, cfg.width, cfg.waveHeight);
                SoundManager.PlayExplosion(transform.position, owner);
            }
            return;
        }

        float limit = travelLimit > 0f ? travelLimit : cfg.travelDistance;
        float prevTraveled = traveled;
        traveled = Mathf.Min(limit, traveled + cfg.speed * dt);

        // Move the wave front and hug the terrain
        Vector3 front = origin + forward * traveled;
        float gy = PigFighter.GetGroundHeight(front + Vector3.up * 10f, null, 20f);
        if (gy > -800f) front.y = Mathf.Max(gy, 0f);
        if (waveVisual != null)
        {
            waveVisual.transform.position = front;
            float fade = Mathf.Clamp01((limit - traveled) / 6f);
            waveVisual.transform.localScale = new Vector3(1f, Mathf.Max(0.05f, fade), 1f);
            if (UnityEngine.Random.value < 0.7f)
            {
                Vector3 right = Vector3.Cross(Vector3.up, forward);
                PigAbilityVisuals.SpawnWaterSpray(front + right * UnityEngine.Random.Range(-cfg.width * 0.5f, cfg.width * 0.5f) + Vector3.up * cfg.waveHeight);
            }
        }

        SweepFighters(prevTraveled, traveled, cfg);

        if (traveled >= limit) Destroy(gameObject);
    }

    /// <summary>
    /// Parried: the wave turns around at the parry point and runs back past where it started, now the parrier's wave
    /// (hits the Aqua Pig and their team, speeds up the parrier's team).
    /// </summary>
    private void Reflect(PigFighter parrier, Vector3 point)
    {
        reflected = true;
        // Flip where the parrier stood (the same point on every machine), then run back past the start
        float along = Mathf.Max(0f, Vector3.Dot(point - origin, forward));
        Vector3 front = origin + forward * along;
        float back = along + PigBlockSettings.TsunamiReflectExtraDistance;
        owner = parrier;
        ownerTeamId = parrier.teamId;
        origin = new Vector3(front.x, origin.y, front.z);
        forward = -forward;
        traveled = 0f;
        travelLimit = back;
        transform.rotation = Quaternion.LookRotation(forward);
        processed.Clear();
        processed.Add(parrier);
    }

    private void SweepFighters(float fromDist, float toDist, PigUltimateSettings.TsunamiSettings cfg)
    {
        if (PigGame.Instance == null) return;
        bool inNetworkMatch = PigMultiplayerController.Instance != null && PigMultiplayerController.Instance.isInMatch;
        bool casterIsLocal = owner != null && !owner.isNetworkRemote;
        Vector3 right = Vector3.Cross(Vector3.up, forward);
        var all = PigGame.Instance.allFighters;

        for (int i = 0; i < all.Count; i++)
        {
            PigFighter f = all[i];
            if (f == null || f == owner || f.isEliminated || f.isBattleBusPassenger || f.isSkydiving || processed.Contains(f)) continue;

            Vector3 rel = f.transform.position - origin;
            float along = Vector3.Dot(rel, forward);
            float lateral = Vector3.Dot(rel, right);
            if (along < fromDist - 0.5f || along > toDist + 0.5f || Mathf.Abs(lateral) > cfg.width * 0.5f) continue;

            processed.Add(f);
            bool friendly = f.teamId == ownerTeamId;

            if (friendly)
            {
                // Squad bonus: speed boost, applied by whichever machine owns that teammate
                if (!inNetworkMatch || !f.isNetworkRemote) f.ApplySpeedBoost(cfg.allySpeedBoostMultiplier, cfg.allySpeedBoostDuration);
                continue;
            }

            // Clearing it: feet far enough above the ground as the wave passes (takes a double jump at the default 2.4m)
            float groundY = PigFighter.GetGroundHeight(f.transform.position, f.characterController, 2.5f);
            if (groundY > -800f && f.transform.position.y - groundY >= cfg.jumpClearHeight) continue;

            // Parry: the wave flips back at the Aqua Pig (once per wave). Only the parrier's own machine decides;
            // online the host accepts it and flips the wave everywhere (PigParryNet).
            if (!reflected && !f.isNetworkRemote)
            {
                if (!inNetworkMatch || netId == 0)
                {
                    if (f.TryParryProjectileHit(owner)) { Reflect(f, f.transform.position); return; }
                }
                else if (PigParryNet.WaveContact(netId, f, owner))
                {
                    return;
                }
            }

            if (!casterIsLocal) continue; // only the caster's machine applies the hit

            Vector3 knock = (forward + Vector3.up * 0.55f).normalized;
            // Someone else's pig: its owner can still parry when the hit request arrives (srcId = this wave)
            f.TakeDamage(cfg.damage, knock, cfg.knockbackForce, owner, cause: PigKillCause.Ultimate,
                hitKind: f.isNetworkRemote ? PigHitKind.Projectile : PigHitKind.Normal, srcId: netId);
        }
    }
}

// ======================== HOLIDAY BLIZZARD PIG ULT: WHITEOUT ========================

/// <summary>
/// Stationary snow dome. Enemies inside are slowed, blinded (white screen) and take damage over time; enemies still
/// inside at the end are frozen. Teammates inside aren't slowed and get frost armor. Spawned on every machine; each
/// machine applies effects to the pigs it owns (damage credited to the Holiday Pig), frost armor is checked geometrically.
/// PLACEHOLDER ART: translucent sphere dome, ground ring and falling snow cubes.
/// </summary>
public class WhiteoutDome : MonoBehaviour
{
    private static readonly List<WhiteoutDome> s_Active = new List<WhiteoutDome>();

    private PigFighter owner;
    private int ownerTeamId;
    private float radius;
    private float lifetime;
    private float timer = 0f;
    private float snowTimer = 0f;
    private GameObject visual;

    public static WhiteoutDome Spawn(PigFighter owner, Vector3 groundPoint)
    {
        var cfg = PigUltimateSettings.Get().whiteout;
        GameObject root = new GameObject("WhiteoutDome");
        root.transform.position = groundPoint;
        WhiteoutDome dome = root.AddComponent<WhiteoutDome>();
        dome.owner = owner;
        dome.ownerTeamId = owner != null ? owner.teamId : int.MinValue;
        dome.radius = cfg.radius;
        dome.lifetime = cfg.duration;
        dome.visual = PigAbilityVisuals.CreateWhiteoutDomeVisual(root.transform, cfg.radius);
        s_Active.Add(dome);
        return dome;
    }

    private bool IsInside(PigFighter f)
    {
        Vector3 d = f.transform.position - transform.position;
        return d.magnitude <= radius; // a dome: true 3D distance
    }

    public static float GetDamageTakenMultiplier(PigFighter f)
    {
        if (f == null || s_Active.Count == 0) return 1f;
        float armor = Mathf.Clamp01(PigUltimateSettings.Get().whiteout.allyFrostArmorReduction);
        for (int i = s_Active.Count - 1; i >= 0; i--)
        {
            WhiteoutDome d = s_Active[i];
            if (d == null) { s_Active.RemoveAt(i); continue; }
            if (f.teamId == d.ownerTeamId && d.IsInside(f)) return 1f - armor;
        }
        return 1f;
    }

    private void OnDestroy()
    {
        s_Active.Remove(this);
    }

    private void Update()
    {
        var cfg = PigUltimateSettings.Get().whiteout;
        float dt = Time.deltaTime;
        timer += dt;
        if (PigGame.Instance == null) { Destroy(gameObject); return; }

        float grow = Mathf.Min(1f, timer / 0.4f);
        if (visual != null) visual.transform.localScale = Vector3.one * Mathf.Max(0.01f, grow);

        snowTimer -= dt;
        if (snowTimer <= 0f)
        {
            snowTimer = 0.05f;
            Vector2 r = UnityEngine.Random.insideUnitCircle * radius * 0.9f;
            PigAbilityVisuals.SpawnSnowflake(transform.position + new Vector3(r.x, radius * 0.8f, r.y));
        }

        bool inNetworkMatch = PigMultiplayerController.Instance != null && PigMultiplayerController.Instance.isInMatch;
        var all = PigGame.Instance.allFighters;

        if (timer >= lifetime)
        {
            // Enemies still inside when the storm ends are frozen solid (shown on every machine; enforced by the owner's)
            for (int i = 0; i < all.Count; i++)
            {
                PigFighter f = all[i];
                if (f == null || f.isEliminated || f.isBattleBusPassenger || f.teamId == ownerTeamId || !IsInside(f)) continue;
                f.ApplyStun(cfg.endFreezeSeconds, frozen: true);
            }
            Destroy(gameObject);
            return;
        }

        for (int i = 0; i < all.Count; i++)
        {
            PigFighter f = all[i];
            if (f == null || f.isEliminated || f.isBattleBusPassenger || f.isSkydiving) continue;
            if (inNetworkMatch && f.isNetworkRemote) continue;
            if (f.teamId == ownerTeamId || !IsInside(f)) continue; // teammates: not slowed (frost armor is in the damage path)

            f.ApplySlow(cfg.enemySlowMultiplier, 0.25f);
            if (!f.isAI) f.whiteoutBlindTimer = 0.2f;
            if (Time.time >= f.nextWhiteoutTickTime)
            {
                f.nextWhiteoutTickTime = Time.time + 1f;
                f.TakeDamage(cfg.enemyDamagePerSecond, Vector3.zero, 0f, owner, fromNetwork: true, cause: PigKillCause.Ultimate);
            }
        }
    }
}

// ======================== SHERIFF COWBOY PIG ULT: SHOWDOWN ========================

/// <summary>
/// 1v1 ring between the Sheriff and the lassoed target that shrinks over time. Duelists can't leave, others can't
/// enter, and no damage crosses the ring either way. The Sheriff deals bonus damage to the target.
/// Spawned on every machine; each machine moves only the pigs it owns.
/// PLACEHOLDER ART: post-and-rope ring with a translucent amber wall + a lasso rope at the start.
/// </summary>
public class ShowdownRing : MonoBehaviour
{
    private static readonly List<ShowdownRing> s_Active = new List<ShowdownRing>();

    private PigFighter owner;
    private PigFighter target;
    private float timer = 0f;
    private float currentRadius;
    private bool pulled = false;
    private GameObject visual;
    private GameObject lassoRope;

    public static ShowdownRing Spawn(PigFighter owner, PigFighter target, Vector3 center)
    {
        var cfg = PigUltimateSettings.Get().showdown;
        GameObject root = new GameObject("ShowdownRing");
        root.transform.position = center;
        ShowdownRing ring = root.AddComponent<ShowdownRing>();
        ring.owner = owner;
        ring.target = target;
        ring.currentRadius = cfg.startRadius;
        ring.visual = PigAbilityVisuals.CreateShowdownRingVisual(root.transform);
        ring.lassoRope = PigAbilityVisuals.CreateLassoRope();
        s_Active.Add(ring);
        return ring;
    }

    private bool IsDuelist(PigFighter f) => f != null && (f == owner || f == target);

    public static bool IsInAnyDuel(PigFighter f)
    {
        for (int i = 0; i < s_Active.Count; i++) if (s_Active[i] != null && s_Active[i].IsDuelist(f)) return true;
        return false;
    }

    /// <summary>True 1v1: blocks any damage between a duelist and someone outside their duel.</summary>
    public static bool BlocksDamage(PigFighter attacker, PigFighter victim)
    {
        if (attacker == null || victim == null || attacker == victim) return false;
        for (int i = s_Active.Count - 1; i >= 0; i--)
        {
            ShowdownRing r = s_Active[i];
            if (r == null) { s_Active.RemoveAt(i); continue; }
            if (r.IsDuelist(attacker) != r.IsDuelist(victim)) return true;
        }
        return false;
    }

    public static float GetSheriffDamageMultiplier(PigFighter attacker, PigFighter victim)
    {
        for (int i = 0; i < s_Active.Count; i++)
        {
            ShowdownRing r = s_Active[i];
            if (r != null && r.owner == attacker && r.target == victim)
                return 1f + PigUltimateSettings.Get().showdown.sheriffDamageBonus;
        }
        return 1f;
    }

    private void OnDestroy()
    {
        s_Active.Remove(this);
        if (lassoRope != null) Destroy(lassoRope);
    }

    private void Update()
    {
        var cfg = PigUltimateSettings.Get().showdown;
        float dt = Time.deltaTime;
        timer += dt;

        if (timer >= cfg.duration || owner == null || target == null || owner.isEliminated || target.isEliminated || PigGame.Instance == null)
        {
            Destroy(gameObject);
            return;
        }

        currentRadius = Mathf.Lerp(cfg.startRadius, cfg.endRadius, Mathf.Clamp01(timer / cfg.duration));
        if (visual != null) visual.transform.localScale = new Vector3(currentRadius, 1f, currentRadius);

        bool inNetworkMatch = PigMultiplayerController.Instance != null && PigMultiplayerController.Instance.isInMatch;

        // Lasso yank toward the Sheriff (applied by the target's own machine) + a rope for the first moment
        if (!pulled)
        {
            pulled = true;
            if (!inNetworkMatch || !target.isNetworkRemote)
            {
                Vector3 to = owner.transform.position - target.transform.position;
                to.y = 0f;
                target.externalVelocity += to.normalized * cfg.lassoPullForce + Vector3.up * 3f;
            }
        }
        if (lassoRope != null)
        {
            if (timer < 0.7f) PigAbilityVisuals.StretchRope(lassoRope, owner.transform.position + Vector3.up, target.transform.position + Vector3.up);
            else { Destroy(lassoRope); lassoRope = null; }
        }

        Vector3 center = transform.position;
        var all = PigGame.Instance.allFighters;
        for (int i = 0; i < all.Count; i++)
        {
            PigFighter f = all[i];
            if (f == null || f.isEliminated || f.isBattleBusPassenger || f.isSkydiving) continue;
            if (inNetworkMatch && f.isNetworkRemote) continue;

            Vector3 flat = f.transform.position - center;
            flat.y = 0f;
            float d = flat.magnitude;
            Vector3 dir = d > 0.01f ? flat / d : Vector3.forward;

            if (IsDuelist(f))
            {
                if (d > currentRadius - 0.6f) MoveFighterTo(f, center + dir * (currentRadius - 0.8f));
            }
            else if (d < currentRadius + 1f)
            {
                MoveFighterTo(f, center + dir * (currentRadius + 1.5f));
            }
        }
    }

    private static void MoveFighterTo(PigFighter f, Vector3 flatPos)
    {
        Vector3 p = new Vector3(flatPos.x, f.transform.position.y, flatPos.z);
        float gy = PigFighter.GetGroundHeight(new Vector3(p.x, p.y + 2f, p.z), f.characterController, 4f);
        if (gy > -800f && p.y < gy + 0.1f) p.y = gy + 0.1f;
        bool hadCc = f.characterController != null && f.characterController.enabled;
        if (hadCc) f.characterController.enabled = false;
        f.transform.position = p;
        if (hadCc) f.characterController.enabled = true;
        f.externalVelocity = new Vector3(0f, f.externalVelocity.y, 0f);
    }
}

// ======================== SPOOKY PUMPKIN PIG ULT: JACK-O'-BARRAGE ========================

/// <summary>
/// Fires glowing bouncing pumpkin bombs over a few seconds at the aim point. Spawned on every machine with the same
/// scatter pattern (seeded from the aim point); only the caster's machine deals damage, while the squad-bonus
/// vulnerability mark is applied on every machine so teammates' hits get the bonus.
/// </summary>
public class JackOBarrage : MonoBehaviour
{
    private PigFighter owner;
    private Vector3 aimPoint;
    private int fired = 0;
    private float timer = 0f;
    private System.Random scatterRng;

    public static JackOBarrage Spawn(PigFighter owner, Vector3 aimPoint)
    {
        GameObject root = new GameObject("JackOBarrage");
        JackOBarrage b = root.AddComponent<JackOBarrage>();
        b.owner = owner;
        b.aimPoint = aimPoint;
        int seed = Mathf.RoundToInt(aimPoint.x * 10f) * 73856093 ^ Mathf.RoundToInt(aimPoint.z * 10f) * 19349663;
        b.scatterRng = new System.Random(seed);
        return b;
    }

    private void Update()
    {
        var cfg = PigUltimateSettings.Get().jackOBarrage;
        if (owner == null || owner.isEliminated || owner.isDowned || fired >= cfg.bombCount)
        {
            Destroy(gameObject);
            return;
        }

        timer += Time.deltaTime;
        if (owner.isNetworkRemote)
        {
            // Replica: the owner sends each bomb's exact spawn + velocity (PR_Shot); never re-aim here
            if (timer > cfg.fireDuration + 0.5f) Destroy(gameObject);
            return;
        }
        float interval = cfg.fireDuration / Mathf.Max(1, cfg.bombCount);
        while (fired < cfg.bombCount && timer >= fired * interval)
        {
            FireOne(cfg);
            fired++;
        }
    }

    private void FireOne(PigUltimateSettings.JackOBarrageSettings cfg)
    {
        // Each shot flies straight at wherever the crosshair is right now (bots: their target; remote copies: the
        // synced look direction), so the barrage can be swept across the 3 seconds. No arc, no scatter.
        Vector3 spawn = owner.transform.position + owner.transform.forward * 1.6f + Vector3.up * 1.6f;
        Vector3 target = owner.GetAimTargetPoint(cfg.maxAimRange);
        Vector3 dir = target - spawn;
        if (dir.sqrMagnitude < 0.01f) dir = owner.transform.forward;
        Vector3 vel = dir.normalized * Mathf.Max(5f, cfg.shotSpeed);
        BarragePumpkinBomb.Launch(owner, spawn, vel);
        SoundManager.PlayMissileLaunch(owner.transform.position, owner);
        if (PigMultiplayerController.Instance != null && PigMultiplayerController.Instance.isInMatch)
            PigMultiplayerController.Instance.SendShot(owner.networkUserIndex, PigMultiplayerController.ShotBarrageBomb, spawn, vel);
    }
}

public class BarragePumpkinBomb : MonoBehaviour
{
    private PigFighter owner;
    private int ownerTeamId;
    private float fuse;
    private float timer = 0f;
    private Transform glow;
    private float glowBaseScale = 1.15f;
    private float glowPulseAmount = 0.35f;
    private static PhysicsMaterial s_BouncyMaterial;

    public static BarragePumpkinBomb Launch(PigFighter owner, Vector3 pos, Vector3 velocity)
    {
        var cfg = PigUltimateSettings.Get().jackOBarrage;
        GameObject bombObj = new GameObject("BarragePumpkinBomb");
        bombObj.transform.position = pos;
        bombObj.transform.localScale = Vector3.one * 0.95f;

        // Real art (ult_pumpkin_barrage_bomb) pulses itself; the placeholder uses a pumpkin + translucent glow shell
        GameObject glowObj = PigAbilityVisuals.TryInstantiateUltModel("ult_pumpkin_barrage_bomb", bombObj.transform);
        float glowBaseScale = 1f;
        if (glowObj == null)
        {
            PigAbilityVisuals.BuildPumpkinModel(bombObj);
            glowObj = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            glowObj.name = "BarrageGlow";
            glowObj.transform.SetParent(bombObj.transform, false);
            glowObj.transform.localScale = Vector3.one * 1.25f;
            Object.Destroy(glowObj.GetComponent<Collider>());
            glowObj.GetComponent<Renderer>().sharedMaterial = PigAbilityVisuals.MakeTranslucent(new Color(1f, 0.55f, 0.1f, 0.35f));
            glowBaseScale = 1.15f;
        }

        if (s_BouncyMaterial == null)
        {
            s_BouncyMaterial = new PhysicsMaterial("PumpkinBounce")
            {
                bounciness = 0.6f,
                bounceCombine = PhysicsMaterialCombine.Maximum,
                dynamicFriction = 0.3f,
                staticFriction = 0.3f
            };
        }
        SphereCollider col = bombObj.AddComponent<SphereCollider>();
        col.radius = 0.55f;
        col.sharedMaterial = s_BouncyMaterial;
        if (owner != null)
        {
            foreach (var c in owner.GetComponentsInChildren<Collider>()) if (c != null) Physics.IgnoreCollision(col, c);
        }

        Rigidbody rb = bombObj.AddComponent<Rigidbody>();
        rb.useGravity = false; // flies straight until it hits something, then drops and bounces on its fuse
        rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
        rb.linearVelocity = velocity;
        rb.angularVelocity = new Vector3(UnityEngine.Random.Range(-4f, 4f), 9f, UnityEngine.Random.Range(-4f, 4f));

        BarragePumpkinBomb bomb = bombObj.AddComponent<BarragePumpkinBomb>();
        bomb.owner = owner;
        bomb.ownerTeamId = owner != null ? owner.teamId : int.MinValue;
        bomb.fuse = cfg.fuseSeconds;
        bomb.glow = glowObj.transform;
        bomb.glowBaseScale = glowBaseScale;
        bomb.glowPulseAmount = glowBaseScale > 1f ? 0.35f : 0.12f;
        bomb.body = rb;
        bomb.launchPos = pos;
        return bomb;
    }

    private Rigidbody body;
    private Vector3 launchPos;
    private bool falling = false;

    private void StartFalling()
    {
        if (falling || body == null) return;
        falling = true;
        body.useGravity = true;
    }

    private void OnCollisionEnter(Collision collision)
    {
        StartFalling();
    }

    private void Update()
    {
        timer += Time.deltaTime;
        // Past max range without hitting anything: drop like a normal bomb
        if (!falling && (transform.position - launchPos).sqrMagnitude > PigUltimateSettings.Get().jackOBarrage.maxAimRange * PigUltimateSettings.Get().jackOBarrage.maxAimRange)
            StartFalling();
        if (glow != null)
        {
            float pulse = glowBaseScale + Mathf.Abs(Mathf.Sin(timer * Mathf.Lerp(6f, 24f, timer / fuse))) * glowPulseAmount;
            glow.localScale = Vector3.one * pulse;
        }
        if (timer >= fuse) Explode();
    }

    private void Explode()
    {
        var cfg = PigUltimateSettings.Get().jackOBarrage;
        Vector3 c = transform.position;
        SoundManager.PlayExplosion(c, owner);
        PigAbilityVisuals.CreateHighQualityExplosion(c, cfg.blastRadius, new Color(1f, 0.45f, 0.05f), true);

        if (PigGame.Instance != null)
        {
            bool casterIsLocal = owner != null && !owner.isNetworkRemote;
            var all = PigGame.Instance.allFighters;
            for (int i = 0; i < all.Count; i++)
            {
                PigFighter p = all[i];
                if (p == null || p == owner || p.isEliminated || p.isSkydiving || p.isBattleBusPassenger || p.teamId == ownerTeamId) continue;
                if (Vector3.Distance(c, p.transform.position + Vector3.up * 0.65f) > cfg.blastRadius) continue;

                // Squad bonus mark (every machine), damage (caster's machine only)
                p.ApplyVulnerability(ownerTeamId, cfg.vulnerabilityDuration);
                if (casterIsLocal)
                {
                    Vector3 dir = (p.transform.position - c).normalized;
                    dir.y = 0.45f;
                    p.TakeDamage(cfg.damagePerBomb, dir.normalized, 16f, owner, cause: PigKillCause.Ultimate);
                }
            }
        }
        Destroy(gameObject);
    }
}
