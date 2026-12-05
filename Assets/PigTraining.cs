using UnityEngine;
using System.Collections.Generic;

/// <summary>
/// Offline training mode (stage 4): a quiet flat spot on Blitz Island, no storm, no bus, no bots except a target dummy.
/// One instruction at a time; each step completes from real game events (PigFighter / PigBlock / PigInventory call
/// the Notify* hooks below), never from timers. Every key name comes from the current bindings.
/// Lives on the PigGame object, so leaving training (or starting a match) destroys it with the match.
/// </summary>
public class PigTraining : MonoBehaviour
{
    public static PigTraining Active { get; private set; }

    private enum Step { Move, Jump, SprintSlide, Tackle, Primary, Secondary, Block, Parry, Loot, Ultimate, Complete }
    private const int STEP_COUNT = 11;   // "Step n / 11" (Complete is the 11th)

    // ---- Tunables (training only; no gameplay numbers change) ----
    private const float DUMMY_DISTANCE = 9f;
    private const float DUMMY_LEASH = 4f;              // knocked further than this from its spot: put back
    private const float DUMMY_SHOT_INTERVAL = 4f;
    private const float DUMMY_SHOT_TELEGRAPH = 1.3f;
    private const float DUMMY_SHOT_SPEED = 11f;        // slow, readable projectile
    private const float DUMMY_SHOT_DAMAGE = 8f, DUMMY_SHOT_FORCE = 4f, DUMMY_SHOT_RADIUS = 2.2f;
    private const float MOVE_DISTANCE_GOAL = 8f;
    private const float LOOK_DEGREES_GOAL = 150f;
    private const float SPRINT_SECONDS_GOAL = 0.5f;
    private const float PLAYER_RESET_RANGE = 40f;      // wandered / fell this far: back to the training spot
    private const float STEP_DONE_PAUSE = 1.1f;        // "✓ DONE" shows this long before the next instruction

    private PigFighter player, dummy;
    private Vector3 spot, dummyHome;
    private float spotYaw;
    private Step step = Step.Move;
    private float stepDoneTime = -1f;
    private string pigName = "", qName = "", eName = "", zName = "", qDesc = "", eDesc = "";

    // per-step progress
    private float moveDistance, lookDegrees, lastCamYaw, sprintSeconds;
    private bool flagA, flagB, flagC, flagD;
    private int baseJumps, baseDoubleJumps, baseSlides;
    private float lastQUseTime = -10f;
    private string tipText = "";
    private float tipUntil;

    // dummy attack
    private float nextShotTime, chargeStart = -1f;
    private GameObject liveShot;

    // lesson chest (moved next to the trainee, restored when training ends)
    private PigLootChest lessonChest;
    private Vector3 lessonChestOriginalPos;
    private Quaternion lessonChestOriginalRot;

    public bool WantsCursor => step == Step.Complete;
    public bool IsLessonChest(PigLootChest c) => c != null && c == lessonChest;

    // ======================== SETUP ========================

    public void Init(PigFighter trainee, PigFighter target, Vector3 trainingSpot, float yaw)
    {
        Active = this;
        player = trainee;
        dummy = target;
        spot = trainingSpot;
        spotYaw = yaw;
        dummyHome = target.transform.position;

        PigAbilityType t = player.abilityType;
        PigGame game = PigGame.Instance;
        MainMenu.SkinInfo info = FindSkinInfo(t);
        pigName = info != null ? info.displayName : PigGame.GetPigNameForAbility(t);
        qName = info != null ? info.abilityName : game.GetTrainingAbilityName(0, t);
        eName = info != null ? info.secondaryName : game.GetTrainingAbilityName(1, t);
        zName = info != null && !string.IsNullOrEmpty(info.ultimateName) ? info.ultimateName : PigFighter.GetUltimateDisplayName(t);
        qDesc = info != null ? info.abilityDesc : "";
        eDesc = info != null ? info.secondaryDesc : "";
        EnterStep(Step.Move);
    }

    private static MainMenu.SkinInfo FindSkinInfo(PigAbilityType t)
    {
        MainMenu menu = MainMenu.Instance;
        if (menu == null || menu.skins == null || PigGame.Instance == null) return null;
        for (int i = 0; i < menu.skins.Count; i++)
            if (menu.skins[i] != null && PigGame.Instance.GetTrainingAbilityTypeForSkin(menu.skins[i].filePath) == t) return menu.skins[i];
        return null;
    }

    private void OnDestroy()
    {
        if (Active == this) Active = null;
        RestoreLessonChest();
        if (liveShot != null) Destroy(liveShot);
    }

    // ======================== STEP FLOW ========================

    private void EnterStep(Step s)
    {
        step = s;
        stepDoneTime = -1f;
        flagA = flagB = flagC = flagD = false;
        moveDistance = lookDegrees = sprintSeconds = 0f;
        lastCamYaw = CamYaw();
        baseJumps = player.trainJumpCount;
        baseDoubleJumps = player.trainDoubleJumpCount;
        baseSlides = player.trainSlideCount;
        chargeStart = -1f;
        nextShotTime = Time.time + 2f;
        tipText = "";

        if (s == Step.Loot) SetupLootStep();
        if (s == Step.Ultimate)
        {
            if (!player.HasUltimate) { EnterStep(Step.Complete); return; }
            player.ultCharge = 100f;   // pre-charged in training
        }
        if (s == Step.Complete) SoundManager.PlayVictory();
        textDirty = true;
    }

    public void SkipStep()
    {
        if (step == Step.Complete) return;
        EnterStep(step + 1);
    }

    private void MarkStepDone()
    {
        if (stepDoneTime >= 0f) return;
        stepDoneTime = Time.time;
        SoundManager.PlayEquip();
        textDirty = true;
    }

    private void Update()
    {
        if (player == null || dummy == null || PigGame.Instance == null || PigGame.Instance.isPaused) return;

        if (stepDoneTime >= 0f && Time.time - stepDoneTime >= STEP_DONE_PAUSE && step != Step.Complete)
        {
            EnterStep(step + 1);
            return;
        }
        if (stepDoneTime < 0f) PollStep();

        KeepDummyHome();
        UpdateDummyAttack();
        if (textBindVersion != PigKeybinds.BindVersion) textDirty = true;
    }

    private void PollStep()
    {
        switch (step)
        {
            case Step.Move:
            {
                Vector3 v = player.transform.position - lastPlayerPos; v.y = 0f;
                if (v.magnitude < 3f) moveDistance += v.magnitude;   // ignore teleports
                float yaw = CamYaw();
                lookDegrees += Mathf.Abs(Mathf.DeltaAngle(lastCamYaw, yaw));
                lastCamYaw = yaw;
                bool moved = moveDistance >= MOVE_DISTANCE_GOAL, looked = lookDegrees >= LOOK_DEGREES_GOAL;
                if (moved != flagA || looked != flagB) { flagA = moved; flagB = looked; textDirty = true; }
                if (flagA && flagB) MarkStepDone();
                break;
            }
            case Step.Jump:
            {
                bool j = player.trainJumpCount > baseJumps, dj = player.trainDoubleJumpCount > baseDoubleJumps;
                if (j != flagA || dj != flagB) { flagA = j; flagB = dj; textDirty = true; }
                if (flagA && flagB) MarkStepDone();
                break;
            }
            case Step.SprintSlide:
                if (player.isSprinting) sprintSeconds += Time.deltaTime;
                if (!flagA && sprintSeconds >= SPRINT_SECONDS_GOAL) { flagA = true; baseSlides = player.trainSlideCount; textDirty = true; }
                if (flagA && player.trainSlideCount > baseSlides) { flagB = true; MarkStepDone(); }
                break;
            case Step.Primary:
                if (lastQUseTime > 0f && Time.time - lastQUseTime > 2.5f)
                {
                    lastQUseTime = -10f;
                    ShowTip(PrimaryIsMelee() ? "Missed! Get right next to the dummy." : "Missed! Put your crosshair on the dummy.");
                }
                break;
            case Step.Loot:
                if (!flagA && lessonChest != null && lessonChest.isOpened) { flagA = true; textDirty = true; }
                if (!flagB && flagA && (player.goldenApples > 0 || flagC) && (player.shieldItems > 0 || flagD)) { flagB = true; textDirty = true; }
                if (flagA && flagB && flagC && flagD) MarkStepDone();
                break;
            case Step.Ultimate:
                if (player.ultCharge < 100f && !player.IsUltimateInProgress) player.ultCharge = 100f;
                break;
        }
        lastPlayerPos = player.transform.position;
    }

    private Vector3 lastPlayerPos;

    private static float CamYaw()
    {
        Camera c = Camera.main;
        return c != null ? c.transform.eulerAngles.y : 0f;
    }

    private void ShowTip(string text)
    {
        tipText = text;
        tipUntil = Time.time + 3f;
    }

    // ======================== EVENTS FROM GAMEPLAY ========================

    public void NotifyDamage(PigFighter victim, PigFighter attacker, PigKillCause cause, float amount, bool blocked)
    {
        if (stepDoneTime >= 0f || amount <= 0f) return;
        if (victim == dummy && attacker == player)
        {
            if (step == Step.Tackle && cause == PigKillCause.Tackle) MarkStepDone();
            else if (step == Step.Primary && cause == PigKillCause.Ability) MarkStepDone();
            else if (step == Step.Secondary && cause == PigKillCause.Secondary && SecondaryNeedsHit()) MarkStepDone();
        }
        else if (victim == player && attacker == dummy && step == Step.Block)
        {
            if (blocked) MarkStepDone();
            else ShowTip("Hold " + PigKeybinds.KeyLabel(PigBindAction.Block) + " BEFORE the shot reaches you, and keep holding.");
        }
        else if (victim == player && attacker == dummy && step == Step.Parry)
        {
            ShowTip(blocked ? "That was a block: press a little LATER, right as it hits." : "Too late! Press just before it hits.");
        }
    }

    public void NotifyParry(PigFighter parrier, PigFighter attacker)
    {
        if (parrier != player || stepDoneTime >= 0f) return;
        if (step == Step.Parry) MarkStepDone();
        else if (step == Step.Block) ShowTip("Nice parry! For this step, hold block EARLY so it's a normal block.");
    }

    /// <summary>slot 0 = [Q], 1 = [E], 2 = [Z].</summary>
    public void NotifyAbility(PigFighter f, int slot)
    {
        if (f != player || stepDoneTime >= 0f) return;
        if (step == Step.Primary && slot == 0) lastQUseTime = Time.time;
        if (step == Step.Secondary && slot == 1 && !SecondaryNeedsHit()) MarkStepDone();
        if (step == Step.Ultimate && slot == 2) MarkStepDone();
    }

    public void NotifyItemUsed(PigFighter f, PigInventoryCommand command, float hpGained, float shieldGained)
    {
        if (f != player || step != Step.Loot || stepDoneTime >= 0f) return;
        if (command == PigInventoryCommand.UseApple && hpGained > 0f) { flagC = true; textDirty = true; }
        if (command == PigInventoryCommand.UseShield && shieldGained > 0f) { flagD = true; textDirty = true; }
    }

    /// <summary>Training never eliminates anyone: the dummy resets, the trainee is patched up (and brought back if lost).</summary>
    public bool InterceptElimination(PigFighter f)
    {
        if (f == dummy)
        {
            f.currentHP = f.maxHP;
            f.shieldPoints = 0f;
            ShowTip("Dummy knocked out! It's back up with full HP.");
            return true;
        }
        if (f == player)
        {
            f.currentHP = step == Step.Loot && !flagC ? f.maxHP * 0.5f : f.maxHP;
            f.TrainingTeleport(spot, spotYaw);
            ShowTip("Ouch! You're back at the training spot.");
            return true;
        }
        return false;
    }

    // ======================== PIG-SPECIFIC ABILITY RULES ========================

    private bool PrimaryIsMelee()
    {
        PigAbilityType t = player.abilityType;
        return t == PigAbilityType.BellySlam || t == PigAbilityType.NitroRam || t == PigAbilityType.DivineAscent;
    }

    /// <summary>[E] powers that deal damage must actually hit the dummy; defensive / movement / zone / utility ones just need using.</summary>
    private bool SecondaryNeedsHit()
    {
        PigAbilityType t = player.abilityType;
        return t == PigAbilityType.TidalBubble || t == PigAbilityType.HostileTakeover || t == PigAbilityType.MinigunSuppression;
    }

    private string PrimaryHowTo(string q)
    {
        switch (player.abilityType)
        {
            case PigAbilityType.BellySlam:          return $"It's a close-range blast: walk up to the dummy and press {q}.";
            case PigAbilityType.NitroRam:           return $"It's a MOVEMENT attack: face the dummy and press {q} to ram into it.";
            case PigAbilityType.DivineAscent:       return $"It's a MOVEMENT attack: press {q} to fly up, then you dive down. Land next to the dummy.";
            case PigAbilityType.WildWestLasso:      return $"Put your crosshair on the dummy and press {q} to lasso it.";
            case PigAbilityType.MinigunSuppression: return $"HOLD {q} to spin up the minigun and keep it on the dummy.";
            default:                                return $"Put your crosshair on the dummy and press {q} to fire.";
        }
    }

    private string SecondaryHowTo(string e)
    {
        switch (player.abilityType)
        {
            case PigAbilityType.DivineAscent:
            case PigAbilityType.BlizzardSlam:
            case PigAbilityType.PumpkinBomb:        return $"This is a DEFENSIVE power: it protects you. Press {e} to use it.";
            case PigAbilityType.WildWestLasso:      return $"This is a MOVEMENT + DEFENSIVE power: hold a direction and press {e} to roll (you can't be hit during the first part).";
            case PigAbilityType.TidalBubble:        return $"This is a MOVEMENT attack: face the dummy and press {e} to dash through it.";
            case PigAbilityType.HostileTakeover:    return $"This calls helpers: press {e} near the dummy and let your goons punch it.";
            case PigAbilityType.MinigunSuppression: return $"HOLD {e} to fire the rockets and steer them onto the dummy with your crosshair.";
            case PigAbilityType.AppleRocket:        return $"This is a SCOUTING power: press {e} to scan the area and mark the dummy.";
            default:                                return $"This drops a zone on the ground: press {e} to use it.";
        }
    }

    // ======================== DUMMY ========================

    /// <summary>Called by the dummy's PigFighter instead of the bot brain: face the trainee.</summary>
    public static float DummyTurn(PigFighter self)
    {
        if (Active == null || Active.player == null) return 0f;
        Vector3 to = Active.player.transform.position - self.transform.position;
        to.y = 0f;
        if (to.sqrMagnitude < 0.01f) return 0f;
        float angle = Vector3.SignedAngle(self.transform.forward, to, Vector3.up);
        return Mathf.Clamp(angle / 25f, -1f, 1f);
    }

    private void KeepDummyHome()
    {
        Vector3 d = dummy.transform.position - dummyHome; d.y = 0f;
        if (d.sqrMagnitude > DUMMY_LEASH * DUMMY_LEASH) dummy.TrainingTeleport(dummyHome, dummy.transform.eulerAngles.y);
        Vector3 p = player.transform.position - spot; p.y = 0f;
        if (p.sqrMagnitude > PLAYER_RESET_RANGE * PLAYER_RESET_RANGE) { player.TrainingTeleport(spot, spotYaw); ShowTip("Stay near the dummy!"); }
    }

    private bool DummyAttacks => (step == Step.Block || step == Step.Parry) && stepDoneTime < 0f;

    private void UpdateDummyAttack()
    {
        if (!DummyAttacks) { chargeStart = -1f; return; }
        if (chargeStart < 0f && Time.time >= nextShotTime && liveShot == null)
        {
            chargeStart = Time.time;
            SoundManager.PlayAbilityCue("SatelliteLock", dummy.transform.position, dummy);
        }
        if (chargeStart >= 0f)
        {
            if (Random.value < 0.35f)
                PigDustFx.Spawn(DummyMuzzle() + Random.insideUnitSphere * 0.25f, Random.Range(0.06f, 0.12f), 0.25f, 0.8f, true);
            if (Time.time - chargeStart >= DUMMY_SHOT_TELEGRAPH)
            {
                FireDummyShot();
                chargeStart = -1f;
                nextShotTime = Time.time + DUMMY_SHOT_INTERVAL;
            }
        }
    }

    private Vector3 DummyMuzzle()
    {
        Vector3 to = player.transform.position - dummy.transform.position; to.y = 0f;
        Vector3 fwd = to.sqrMagnitude > 0.01f ? to.normalized : dummy.transform.forward;
        return dummy.transform.position + fwd * 1.8f + Vector3.up * 1.1f;
    }

    private void FireDummyShot()
    {
        Vector3 spawn = DummyMuzzle();
        Vector3 dir = (player.transform.position + Vector3.up * 0.9f - spawn).normalized;
        GameObject shot = new GameObject("TrainingDummyShot");
        shot.transform.position = spawn;
        shot.transform.rotation = Quaternion.LookRotation(dir);
        PigAbilityVisuals.BuildRocketModel(shot);
        CapsuleCollider col = shot.AddComponent<CapsuleCollider>();
        col.direction = 2;
        col.radius = 0.35f;
        col.height = 1.8f;
        Rigidbody rb = shot.AddComponent<Rigidbody>();
        rb.useGravity = false;
        rb.linearVelocity = dir * DUMMY_SHOT_SPEED;
        ArenaProjectile proj = shot.AddComponent<ArenaProjectile>();
        proj.Init(dummy, DUMMY_SHOT_DAMAGE, DUMMY_SHOT_FORCE, DUMMY_SHOT_RADIUS, new Color(1f, 0.3f, 0.2f), false);
        SoundManager.PlayMissileLaunch(spawn, dummy);
        liveShot = shot;
    }

    /// <summary>Seconds until the live dummy shot reaches the trainee (-1 when none is flying at them).</summary>
    private float ShotTimeToImpact()
    {
        if (liveShot == null) return -1f;
        float d = Vector3.Distance(liveShot.transform.position, player.transform.position + Vector3.up * 0.9f) - 1.2f;
        return Mathf.Max(0f, d) / DUMMY_SHOT_SPEED;
    }

    // ======================== LOOT STEP ========================

    private void SetupLootStep()
    {
        player.currentHP = Mathf.Max(1f, player.maxHP * 0.5f);   // start hurt so the apple matters
        player.shieldPoints = 0f;
        BlitzIslandGenerator isl = BlitzIslandGenerator.Instance;
        if (isl == null) return;
        if (lessonChest == null)
        {
            for (int i = 0; i < isl.lootChests.Count; i++)
            {
                PigLootChest c = isl.lootChests[i];
                if (c == null || c.isOpened) continue;
                lessonChest = c;
                lessonChestOriginalPos = c.transform.position;
                lessonChestOriginalRot = c.transform.rotation;
                break;
            }
        }
        if (lessonChest == null) return;
        Quaternion face = Quaternion.Euler(0f, spotYaw, 0f);
        Vector3 pos = player.transform.position + face * new Vector3(3.5f, 0f, 2f);
        pos.y = isl.GetWorldHeight(pos.x, pos.z);
        lessonChest.transform.position = pos;
        lessonChest.transform.rotation = Quaternion.Euler(0f, spotYaw + 180f, 0f);
        lessonChest.worldPosition = pos;
    }

    private void RestoreLessonChest()
    {
        if (lessonChest == null) return;
        lessonChest.transform.position = lessonChestOriginalPos;
        lessonChest.transform.rotation = lessonChestOriginalRot;
        lessonChest.worldPosition = lessonChestOriginalPos;
        lessonChest.ResetChest();
        lessonChest = null;
    }

    // ======================== HUD ========================

    private bool textDirty = true;
    private int textBindVersion = -1;
    private string hudProgress = "", hudTitle = "", hudBody = "", hudChecklist = "";
    private GUIStyle panelTitle, panelBody, panelSmall, bigCallout, completeTitle;
    private static readonly string[] StepTitles =
    {
        "MOVE & LOOK AROUND", "JUMP & DOUBLE JUMP", "SPRINT, THEN SLIDE", "TACKLE THE DUMMY", "SIGNATURE POWER",
        "SECOND POWER", "BLOCK", "PARRY", "LOOT, HEAL & SHIELD", "ULTIMATE", "TRAINING COMPLETE!"
    };

    private static string Check(bool done) => done ? "✓ " : "○ ";

    private void RebuildText()
    {
        textDirty = false;
        textBindVersion = PigKeybinds.BindVersion;
        string K(PigBindAction a) => PigKeybinds.KeyLabel(a);
        int n = (int)step + 1;
        hudProgress = $"TRAINING  •  {pigName.ToUpperInvariant()}  •  STEP {n} / {STEP_COUNT}";
        hudTitle = StepTitles[(int)step];
        hudChecklist = "";
        switch (step)
        {
            case Step.Move:
                hudBody = PigTouchControls.TouchMode
                    ? "Walk with the left stick and drag on the right side of the screen to look around."
                    : $"Walk with {K(PigBindAction.MoveForward)} {K(PigBindAction.MoveLeft)} {K(PigBindAction.MoveBackward)} {K(PigBindAction.MoveRight)} and move the mouse to look around.";
                hudChecklist = Check(flagA) + "Move around\n" + Check(flagB) + "Look around";
                break;
            case Step.Jump:
                hudBody = $"Press {K(PigBindAction.Jump)} to jump, then press {K(PigBindAction.Jump)} again in the air to double jump.";
                hudChecklist = Check(flagA) + "Jump\n" + Check(flagB) + "Double jump";
                break;
            case Step.SprintSlide:
                hudBody = $"Hold {K(PigBindAction.Sprint)} while moving forward to sprint (or double-tap {K(PigBindAction.MoveForward)}). While sprinting, press {K(PigBindAction.Slide)} to slide.";
                hudChecklist = Check(flagA) + "Sprint\n" + Check(flagB) + "Slide";
                break;
            case Step.Tackle:
                hudBody = $"Walk up to the dummy and press {K(PigBindAction.Tackle)} to hit it. Press it 3 times quickly: the 3rd hit is the strongest.";
                break;
            case Step.Primary:
                hudBody = $"{K(PigBindAction.AbilityPrimary)} {qName.ToUpperInvariant()}: {PrimaryHowTo(K(PigBindAction.AbilityPrimary))}" +
                          (qDesc.Length > 0 ? "\n" + MainMenu.ApplyKeyTokens(qDesc) : "");
                break;
            case Step.Secondary:
                hudBody = $"{K(PigBindAction.AbilitySecondary)} {eName.ToUpperInvariant()}: {SecondaryHowTo(K(PigBindAction.AbilitySecondary))}" +
                          (eDesc.Length > 0 ? "\n" + MainMenu.ApplyKeyTokens(eDesc) : "");
                break;
            case Step.Block:
                hudBody = $"The dummy fires a slow shot every few seconds. Hold {K(PigBindAction.Block)} BEFORE it reaches you and keep holding: blocking cuts damage by {(1f - PigBlockSettings.BlockDamageMultiplier) * 100f:0}%.";
                break;
            case Step.Parry:
                hudBody = $"Now press {K(PigBindAction.Block)} right as the shot hits you. The first {PigBlockSettings.ParryWindow:0.##}s of a block is a PARRY: the shot flies back at the dummy. Wait for \"NOW!\".";
                break;
            case Step.Loot:
                hudBody = $"You're hurt. Hold {K(PigBindAction.Interact)} at the chest beside you, walk over the items to pick them up, then select the apple with {K(PigBindAction.Slot2)} and press {K(PigBindAction.Tackle)} to eat it. Select the shield with {K(PigBindAction.Slot3)} and press {K(PigBindAction.Tackle)} to use it.";
                hudChecklist = Check(flagA) + "Open the chest\n" + Check(flagB) + "Pick up the apple and the shield\n" + Check(flagC) + $"Eat the apple (+{PigInventorySettings.AppleHeal:0} HP)\n" + Check(flagD) + $"Use the shield (+{PigInventorySettings.ShieldGain:0} shield)";
                break;
            case Step.Ultimate:
                hudBody = $"Your ultimate is charged (in matches it charges over time, faster with hits and kills). Press {K(PigBindAction.AbilityUltimate)} to use {zName.ToUpperInvariant()}.";
                break;
            case Step.Complete:
                hudBody = $"You know the basics of the {pigName}. Pick what's next:";
                break;
        }
        if (stepDoneTime >= 0f && step != Step.Complete) hudChecklist = "✓ DONE!";
    }

    private void EnsureStyles()
    {
        if (panelTitle != null) return;
        Font f = MainMenu.GetFortniteFont();
        panelSmall = new GUIStyle(GUI.skin.label) { font = f, fontSize = 11, fontStyle = FontStyle.Bold, wordWrap = true, normal = { textColor = new Color(0.65f, 0.75f, 0.9f) } };
        panelTitle = new GUIStyle(GUI.skin.label) { font = f, fontSize = 22, fontStyle = FontStyle.Bold, wordWrap = true, normal = { textColor = new Color(1f, 0.86f, 0.15f) } };
        panelBody = new GUIStyle(GUI.skin.label) { font = f, fontSize = 14, wordWrap = true, normal = { textColor = Color.white } };
        bigCallout = new GUIStyle(GUI.skin.label) { font = f, fontSize = 34, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter, clipping = TextClipping.Overflow };
        completeTitle = new GUIStyle(GUI.skin.label) { font = f, fontSize = 40, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
    }

    private void OnGUI()
    {
        if (player == null || PigGame.Instance == null || PigGame.Instance.isPaused) return;
        EnsureStyles();
        if (textDirty) RebuildText();

        Matrix4x4 prevMatrix = GUI.matrix;
        GUI.matrix = PigUI.Matrix;
        Color prev = GUI.color;

        if (step == Step.Complete) { DrawComplete(); GUI.matrix = prevMatrix; return; }

        // Instruction card (left side, clear of the crosshair, minimap and combat HUD)
        float w = Mathf.Min(400f, PigUI.Width * 0.32f);
        float x = 20f, y = PigUI.Height * 0.24f;
        float bodyH = panelBody.CalcHeight(new GUIContent(hudBody), w - 28f);
        float listH = hudChecklist.Length > 0 ? panelBody.CalcHeight(new GUIContent(hudChecklist), w - 28f) + 6f : 0f;
        float tipH = tipText.Length > 0 && Time.time < tipUntil ? 40f : 0f;
        float h = 20f + 30f + bodyH + 8f + listH + tipH + 26f;
        GUI.color = new Color(0.03f, 0.05f, 0.1f, 0.82f);
        GUI.DrawTexture(new Rect(x, y, w, h), Texture2D.whiteTexture);
        GUI.color = new Color(1f, 0.86f, 0.15f, 0.95f);
        GUI.DrawTexture(new Rect(x, y, 4f, h), Texture2D.whiteTexture);
        // progress bar
        GUI.color = new Color(1f, 1f, 1f, 0.12f);
        GUI.DrawTexture(new Rect(x + 4f, y, w - 4f, 3f), Texture2D.whiteTexture);
        GUI.color = new Color(1f, 0.86f, 0.15f, 0.95f);
        GUI.DrawTexture(new Rect(x + 4f, y, (w - 4f) * ((int)step / (float)(STEP_COUNT - 1)), 3f), Texture2D.whiteTexture);
        GUI.color = prev;

        float cy = y + 8f;
        GUI.Label(new Rect(x + 14f, cy, w - 28f, 16f), hudProgress, panelSmall); cy += 18f;
        GUI.Label(new Rect(x + 14f, cy, w - 28f, 30f), hudTitle, panelTitle); cy += 30f;
        GUI.Label(new Rect(x + 14f, cy, w - 28f, bodyH), hudBody, panelBody); cy += bodyH + 8f;
        if (listH > 0f)
        {
            panelBody.normal.textColor = stepDoneTime >= 0f ? new Color(0.45f, 1f, 0.5f) : new Color(0.85f, 0.95f, 1f);
            GUI.Label(new Rect(x + 14f, cy, w - 28f, listH), hudChecklist, panelBody);
            panelBody.normal.textColor = Color.white;
            cy += listH;
        }
        else if (stepDoneTime >= 0f)
        {
            panelBody.normal.textColor = new Color(0.45f, 1f, 0.5f);
            GUI.Label(new Rect(x + 14f, cy - 4f, w - 28f, 22f), "✓ DONE!", panelBody);
            panelBody.normal.textColor = Color.white;
        }
        if (tipH > 0f)
        {
            panelBody.normal.textColor = new Color(1f, 0.7f, 0.4f);
            GUI.Label(new Rect(x + 14f, cy + 4f, w - 28f, 36f), tipText, panelBody);
            panelBody.normal.textColor = Color.white;
            cy += tipH;
        }
        GUI.Label(new Rect(x + 14f, y + h - 20f, w - 28f, 16f), skipHint, panelSmall);
        if (skipHintVersion != PigKeybinds.BindVersion) { skipHintVersion = PigKeybinds.BindVersion; skipHint = "[" + PigKeybinds.PauseKeyName + "] MENU: SKIP STEP OR LEAVE TRAINING"; }

        DrawShotCallout();
        GUI.color = prev;
        GUI.matrix = prevMatrix;
    }

    private string skipHint = "";
    private int skipHintVersion = -1;

    /// <summary>"INCOMING" while the dummy charges / the shot flies, and the parry timing cue.</summary>
    private void DrawShotCallout()
    {
        if (!DummyAttacks) return;
        float cx = PigUI.Width * 0.5f, cy = PigUI.Height * 0.5f + 90f;
        string text = null;
        Color col = Color.white;
        float tti = ShotTimeToImpact();
        if (chargeStart >= 0f) { text = "INCOMING SHOT…"; col = new Color(1f, 0.55f, 0.3f); }
        else if (tti >= 0f)
        {
            if (step == Step.Parry)
            {
                bool now = tti <= PigBlockSettings.ParryWindow - 0.1f;
                text = now ? "NOW!" : "WAIT…";
                col = now ? new Color(1f, 0.82f, 0.2f) : new Color(1f, 1f, 1f, 0.8f);
            }
            else { text = "HOLD " + PigKeybinds.KeyLabel(PigBindAction.Block) + "!"; col = new Color(0.7f, 0.85f, 1f); }
        }
        if (text == null) return;
        bigCallout.normal.textColor = new Color(0f, 0f, 0f, 0.8f);
        GUI.Label(new Rect(cx - 200f + 2f, cy + 2f, 400f, 44f), text, bigCallout);
        bigCallout.normal.textColor = col;
        GUI.Label(new Rect(cx - 200f, cy, 400f, 44f), text, bigCallout);
    }

    private void DrawComplete()
    {
        Color prev = GUI.color;
        GUI.color = new Color(0f, 0f, 0f, 0.55f);
        GUI.DrawTexture(new Rect(0f, 0f, PigUI.Width, PigUI.Height), Texture2D.whiteTexture);
        GUI.color = prev;
        float w = Mathf.Min(560f, PigUI.Width - 40f), h = 250f;
        float x = (PigUI.Width - w) * 0.5f, y = (PigUI.Height - h) * 0.5f;
        GUI.Box(new Rect(x, y, w, h), GUIContent.none, MainMenu.cardStyle != null ? MainMenu.cardStyle : GUI.skin.box);
        MainMenu.DrawFortniteShadowLabel(new Rect(x + 10f, y + 18f, w - 20f, 50f), "TRAINING COMPLETE!", completeTitle, new Color(1f, 0.86f, 0.15f), 3f);
        panelBody.alignment = TextAnchor.MiddleCenter;
        GUI.Label(new Rect(x + 20f, y + 76f, w - 40f, 40f), hudBody, panelBody);
        panelBody.alignment = TextAnchor.UpperLeft;

        GUIStyle yellow = MainMenu.btnFortniteYellowStyle != null ? MainMenu.btnFortniteYellowStyle : GUI.skin.button;
        GUIStyle dark = MainMenu.btnFortniteDarkStyle != null ? MainMenu.btnFortniteDarkStyle : GUI.skin.button;
        GUIStyle cyan = MainMenu.btnFortniteCyanStyle != null ? MainMenu.btnFortniteCyanStyle : GUI.skin.button;
        float gap = 10f, bw = (w - 40f - gap * 2f) / 3f, by = y + h - 70f;
        if (MainMenu.DrawFittedButton(new Rect(x + 20f, by, bw, 50f), "TRY ANOTHER PIG", cyan, 9))
        {
            PigGame.ReturnToLobbyFromMatch();
            if (MainMenu.Instance != null) MainMenu.Instance.currentState = MainMenu.MenuState.Locker;
        }
        if (MainMenu.DrawFittedButton(new Rect(x + 20f + bw + gap, by, bw, 50f), "PLAY A MATCH", yellow, 9))
        {
            PigGame.Instance.RequestRestart();   // offline restart = a normal match with the equipped pig
        }
        if (MainMenu.DrawFittedButton(new Rect(x + 20f + (bw + gap) * 2f, by, bw, 50f), "BACK TO MENU", dark, 9))
        {
            PigGame.ReturnToLobbyFromMatch();
        }
    }
}

public partial class PigFighter
{
    /// <summary>Training only: put this pig at a spot, standing still.</summary>
    public void TrainingTeleport(Vector3 pos, float yaw)
    {
        if (characterController != null) characterController.enabled = false;
        transform.position = pos;
        transform.rotation = Quaternion.Euler(0f, yaw, 0f);
        if (characterController != null) characterController.enabled = true;
        externalVelocity = Vector3.zero;
        verticalVelocity = 0f;
    }
}

public partial class PigGame
{
    [System.NonSerialized] public bool isTrainingMode;

    /// <summary>Offline training: island (quiet flat spot), no storm, no bus, one target dummy.</summary>
    public static GameObject StartTraining(string playerGlbPath)
    {
        if (Instance != null) Instance.CleanupGameImmediate();

        GameObject arenaControllerObj = new GameObject("ArenaGameController");
        PigGame arena = arenaControllerObj.AddComponent<PigGame>();
        Instance = arena;
        arena.currentPartyMode = BattlePartyMode.Solo;
        arena.isFillAi = false;
        arena.isTrainingMode = true;

        arena.BuildArenaColosseum();
        arena.currentStormRadius = 1e6f;   // no storm: nothing is ever "outside" it
        arena.nextStormRadius = 1e6f;
        arena.SpawnTrainingFighters(playerGlbPath);
        return arena.playerFighter != null ? arena.playerFighter.gameObject : arenaControllerObj;
    }

    private void SpawnTrainingFighters(string playerGlbPath)
    {
        allFighters.Clear();
        Vector3 spot = FindTrainingSpot(out float yaw);
        Quaternion face = Quaternion.Euler(0f, yaw, 0f);

        string callsign = MainMenu.GetProfileName();
        if (string.IsNullOrWhiteSpace(callsign)) callsign = "Player";
        playerFighter = SpawnSingleFighter(playerGlbPath, spot, face, false, callsign, 0);
        allFighters.Add(playerFighter);

        // Dummy: a Classic Pig standing still in front of you
        string dummyPath = "";
        List<string> pool = GetAllSkinGlbPaths();
        for (int i = 0; i < pool.Count; i++)
            if (GetAbilityTypeForSkin(pool[i]) == PigAbilityType.BellySlam) { dummyPath = pool[i]; break; }
        Vector3 dummyPos = spot + face * Vector3.forward * 9f;
        if (BlitzIslandGenerator.Instance != null) dummyPos.y = BlitzIslandGenerator.Instance.GetWorldHeight(dummyPos.x, dummyPos.z) + 0.1f;
        PigFighter dummy = SpawnSingleFighter(dummyPath, dummyPos, Quaternion.Euler(0f, yaw + 180f, 0f), true, "TRAINING DUMMY", 1);
        dummy.isTrainingDummy = true;
        allFighters.Add(dummy);

        RobloxCameraController cam = FindAnyObjectByType<RobloxCameraController>();
        if (cam != null) cam.TrackPlayer(playerFighter.transform);

        gameObject.AddComponent<PigTraining>().Init(playerFighter, dummy, spot, yaw);
    }

    /// <summary>A flat, open patch of land (no trees, buildings or water within ~11 m), same every time.</summary>
    private static Vector3 FindTrainingSpot(out float yaw)
    {
        BlitzIslandGenerator isl = BlitzIslandGenerator.Instance;
        yaw = 0f;
        if (isl == null) return new Vector3(0f, 1f, 0f);
        float radius = GetPlayableArenaRadius();
        System.Random rng = new System.Random(4242);
        for (int attempt = 0; attempt < 240; attempt++)
        {
            float ang = (float)(rng.NextDouble() * Mathf.PI * 2.0);
            float r = radius * (0.12f + 0.55f * (float)rng.NextDouble());
            Vector3 c = new Vector3(Mathf.Cos(ang) * r, 0f, Mathf.Sin(ang) * r);
            if (!IsOpenFlatSpot(isl, c, out float h)) continue;
            yaw = ang * Mathf.Rad2Deg;
            return new Vector3(c.x, h + 0.1f, c.z);
        }
        float h0 = isl.GetWorldHeight(0f, 0f);
        return new Vector3(0f, h0 + 0.5f, 0f);
    }

    private static bool IsOpenFlatSpot(BlitzIslandGenerator isl, Vector3 c, out float h0)
    {
        h0 = isl.GetWorldHeight(c.x, c.z);
        if (isl.IsOverOpenOcean(c) || isl.GetWaterDepth(c.x, c.z) > 0f || isl.FindBuildingAt(c) != null) return false;
        for (int ring = 0; ring < 2; ring++)
        {
            float rr = ring == 0 ? 5f : 11f;
            for (int k = 0; k < 8; k++)
            {
                float a = k * Mathf.PI * 0.25f;
                Vector3 p = new Vector3(c.x + Mathf.Cos(a) * rr, 0f, c.z + Mathf.Sin(a) * rr);
                float h = isl.GetWorldHeight(p.x, p.z);
                if (Mathf.Abs(h - h0) > 0.6f || isl.GetWaterDepth(p.x, p.z) > 0f || isl.FindBuildingAt(p) != null) return false;
                if (Physics.Raycast(new Vector3(p.x, h + 30f, p.z), Vector3.down, out RaycastHit hit, 40f, ~0, QueryTriggerInteraction.Ignore)
                    && hit.point.y > h + 0.5f) return false;   // tree, rock, fence or roof in the way
            }
        }
        return true;
    }

    public void RequestRestart() => pendingRestart = true;

    public string GetTrainingAbilityName(int slot, PigAbilityType t) =>
        slot == 0 ? GetAbilityDisplayName(t) : (slot == 1 ? GetSecondaryAbilityDisplayName(t) : PigFighter.GetUltimateDisplayName(t));

    public PigAbilityType GetTrainingAbilityTypeForSkin(string path) => GetAbilityTypeForSkin(path);
}
