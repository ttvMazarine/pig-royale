using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

[DefaultExecutionOrder(-32000)]
public class RobloxPreInputHelper : MonoBehaviour
{
    [HideInInspector] public RobloxCameraController controller;

    private void Update()
    {
        if (controller != null && controller.isActiveAndEnabled) controller.OnPreUpdate();
    }
}

/// <summary>Camera-only settings that an equipped item can override later; no weapon dependency.</summary>
[System.Serializable]
public class PigAimViewSettings
{
    [Min(0.1f)] public float distance = 2.8f;
    [Min(0f)] public float shoulderOffset = 1.45f;
    [Range(10f, 110f)] public float fieldOfView = 78f;
    [Range(0.1f, 1f)] public float sensitivityMultiplier = 0.65f;
    [Range(0.1f, 1f)] public float walkSpeedMultiplier = 0.8f;
    [Tooltip("Exposes scope intent to a future scope overlay. The camera remains third-person.")]
    public bool useScope;
}

// The scene camera is a local service; remote fighters never acquire an input/camera controller.
[DefaultExecutionOrder(32000)]
[RequireComponent(typeof(Camera), typeof(AudioListener))]
[DisallowMultipleComponent]
public class RobloxCameraController : MonoBehaviour
{
    public const float DefaultFieldOfView = 90f;
    private const float ClassicFieldOfView = 80f;
    public const float MinimumLookPitch = -70f;
    public const float MaximumLookPitch = 80f;
    public static RobloxCameraController Local { get; private set; }

    [Header("Default Right Shoulder View")]
    public Transform target;
    public Vector3 targetOffset = new Vector3(0f, 1.55f, 0f);
    [Min(0.1f)] public float distance = 3.5f;
    [Min(0f)] public float shoulderOffset = 1.35f;
    [Range(50f, 110f)] public float fieldOfView = DefaultFieldOfView;
    public float sensitivity = 0.25f;
    public float minPitch = MinimumLookPitch;
    public float maxPitch = MaximumLookPitch;

    [Header("Aim View (Hold Right Mouse)")]
    public PigAimViewSettings defaultAimView = new PigAimViewSettings();
    [Range(0.15f, 0.2f)] public float aimTransitionSeconds = 0.18f;

    [Header("Damping")]
    [Min(0.001f)] public float lookSmoothTime = 0.035f;
    [Min(0.001f)] public float followSmoothTime = 0.055f;
    [Min(0.001f)] public float collisionInSmoothTime = 0.035f;
    [Min(0.001f)] public float collisionOutSmoothTime = 0.16f;

    [Header("Collision")]
    public LayerMask collisionMask = ~(1 << 2); // Everything except Ignore Raycast, including builds and terrain.
    [Min(0.05f)] public float collisionRadius = 0.25f;
    [Min(0.01f)] public float collisionPadding = 0.12f;

    [Header("Classic Air Camera (Battle Bus & Gliding)")]
    [Tooltip("The original Pig Royale camera, used only on the Battle Bus and while gliding.")]
    public float classicBusDistance = 18f;
    public float classicBusHeight = 3.2f;
    public float classicGlideDistance = 3.8f;
    public float classicGlideShoulder = 0.75f;
    public float classicGlideHeight = 1.35f;
    public float classicMinPitch = -25f;
    public float classicMaxPitch = 75f;

    [HideInInspector] public bool isTrackingBus;
    public bool IsAiming { get; private set; }
    /// <summary>Damped camera yaw in degrees (0 = +Z = north on the compass and mini map). Covers the bus, gliding and spectating.</summary>
    public float CurrentYaw => yaw;
    public float AimBlend { get; private set; }
    public bool ScopeRequested => IsAiming && ActiveAimView.useScope;
    /// <summary>The camera is pressed right up against the followed pig, so its model should fade out.</summary>
    public bool HideTargetModel { get; private set; }
    public PigAimViewSettings ActiveAimView => aimViewOverride ?? defaultAimView;

    private PigAimViewSettings aimViewOverride;
    private Camera camComponent;
    private AudioListener audioListener;
    private SphereCollider collisionProbe;
    private readonly RaycastHit[] castHits = new RaycastHit[32];
    private readonly Collider[] overlaps = new Collider[32];
    private float yaw, pitch = 10f, desiredYaw, desiredPitch = 10f;
    private float yawVelocity, pitchVelocity, fovVelocity, collisionVelocity, shoulderVelocity;
    private float collisionDistance;
    private float shoulderDistance;
    private float aimProgress;
    private float fovDisplayTimer;
    private Vector3 followPosition, followVelocity;
    private bool poseInitialized;
    private int lastInputFrame = -1;
    private GUIStyle cachedFovBoxStyle;

    /// <summary>The fighter the camera is following (player or spectated pig), if any.</summary>
    private PigFighter TargetFighter => target != null ? target.GetComponent<PigFighter>() : null;

    /// <summary>On the bus or gliding: use the classic (original) camera instead of the over-shoulder one.</summary>
    public bool UsingClassicAirCamera
    {
        get
        {
            if (isTrackingBus) return true;
            PigFighter f = TargetFighter;
            return f != null && f.isSkydiving;
        }
    }

    public bool OwnsLook(PigFighter fighter)
    {
        return Local == this && isActiveAndEnabled && fighter != null && !fighter.isAI &&
            !fighter.isNetworkRemote && PigGame.Instance != null &&
            PigGame.Instance.playerFighter == fighter && !PigGame.Instance.isSpectating &&
            !isTrackingBus && target == fighter.transform;
    }

    public float GetWalkSpeedMultiplier(PigFighter fighter)
    {
        return OwnsLook(fighter) && !ShouldUnlockCursorInMatch()
            ? Mathf.Lerp(1f, Mathf.Clamp(ActiveAimView.walkSpeedMultiplier, 0.1f, 1f), AimBlend) : 1f;
    }

    /// <summary>Pass item-specific zoom/scope settings, or null to restore the default view.</summary>
    public void SetAimViewOverride(PigAimViewSettings settings) { aimViewOverride = settings; }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetLocal() { Local = null; }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void AutoSetup()
    {
        Camera cam = Camera.main;
        if (cam == null) cam = FindAnyObjectByType<Camera>();
        if (cam != null && cam.GetComponent<RobloxCameraController>() == null)
            cam.gameObject.AddComponent<RobloxCameraController>();
    }

    private void Awake()
    {
        camComponent = GetComponent<Camera>();
        audioListener = GetComponent<AudioListener>();
        if (audioListener == null) audioListener = gameObject.AddComponent<AudioListener>();
        fieldOfView = PlayerPrefs.GetFloat("PigGame_FOV", DefaultFieldOfView);
        // A small near plane plus the sphere radius protects the corners of the view near walls.
        camComponent.nearClipPlane = Mathf.Min(camComponent.nearClipPlane, 0.08f);
        // The mapScale 0.9 island is ~1.9 km corner to corner: see all of it from the Battle Bus (graphics preset decides)
        PigRenderQuality.ApplySaved();
        PigRenderQuality.ApplyToCamera(camComponent);
        camComponent.fieldOfView = fieldOfView;
        collisionProbe = gameObject.AddComponent<SphereCollider>();
        collisionProbe.enabled = false; // Only used by ComputePenetration, never participates in physics.
        collisionProbe.hideFlags = HideFlags.HideInInspector;
        RobloxPreInputHelper helper = GetComponent<RobloxPreInputHelper>();
        if (helper == null) helper = gameObject.AddComponent<RobloxPreInputHelper>();
        helper.controller = this;
    }

    private void OnEnable()
    {
        // Keep all camera/audio instances attached to remote or AI actors inert.
        PigFighter attachedFighter = GetComponentInParent<PigFighter>();
        if ((attachedFighter != null && (attachedFighter.isNetworkRemote || attachedFighter.isAI ||
             PigGame.Instance == null || PigGame.Instance.playerFighter != attachedFighter)) ||
            (Local != null && Local != this))
        {
            camComponent.enabled = false;
            if (audioListener != null) audioListener.enabled = false;
            enabled = false;
            return;
        }
        Local = this;
        audioListener.enabled = true;
        SoundManager.RegisterListener(audioListener);
        EnsureSkyBackground();
    }

    private void OnDisable()
    {
        ResetAim();
        if (Local != this) return;
        Local = null;
        SoundManager.UnregisterListener(audioListener);
        if (audioListener != null) audioListener.enabled = false;
        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;
    }

    private void OnDestroy()
    {
        if (collisionProbe != null) Destroy(collisionProbe);
    }

    private void EnsureSkyBackground()
    {
        RenderSettings.fog = false;
        QualitySettings.shadowDistance = PigRenderQuality.ShadowDistance;
        QualitySettings.shadowCascades = 1;
        camComponent.clearFlags = CameraClearFlags.SolidColor;
        camComponent.backgroundColor = new Color(0.44f, 0.74f, 0.98f, 1f);
        camComponent.allowHDR = false;
    }

    private void ResetAim()
    {
        IsAiming = false;
        aimProgress = 0f;
        AimBlend = 0f;
    }

    private void ResetFollow(float initialYaw, float initialPitch)
    {
        yaw = desiredYaw = initialYaw;
        pitch = desiredPitch = Mathf.Clamp(initialPitch, minPitch, maxPitch);
        yawVelocity = pitchVelocity = fovVelocity = collisionVelocity = shoulderVelocity = 0f;
        followVelocity = Vector3.zero;
        poseInitialized = false;
        ResetAim();
    }

    public void TrackBattleBus(Transform busTransform)
    {
        if (Local != this || busTransform == null) return;
        target = busTransform;
        isTrackingBus = true;
        ResetFollow(target.eulerAngles.y, 16f);
        EnsureSkyBackground();
    }

    public void TrackPlayer(Transform playerTransform)
    {
        if (Local != this || playerTransform == null || PigGame.Instance == null) return;
        PigGame game = PigGame.Instance;
        PigFighter fighter = playerTransform.GetComponent<PigFighter>();
        bool spectatorTarget = game.isSpectating && game.currentSpectatedFighter == fighter;
        if (fighter == null || (!spectatorTarget &&
            (game.playerFighter != fighter || fighter.isAI || fighter.isNetworkRemote))) return;
        target = playerTransform;
        isTrackingBus = false;
        ResetFollow(target.eulerAngles.y, spectatorTarget ? fighter.lookPitch : 10f);
        EnsureSkyBackground();
    }

    private bool ShouldUnlockCursorInMatch()
    {
        if (!Application.isFocused) return true;
        if (MainMenu.Instance != null && MainMenu.Instance.currentState != MainMenu.MenuState.InGame) return true;
        if (PigLiveUpdater.Instance != null && PigLiveUpdater.Instance.showUpdaterModal) return true;
        if (PigTraining.Active != null && PigTraining.Active.WantsCursor) return true;   // "Training complete!" buttons
        if (PigGame.Instance != null && (PigGame.Instance.isPaused || PigGame.Instance.matchEnded ||
            PigGame.Instance.isSpectating || (PigGame.Instance.playerFighter != null &&
            PigGame.Instance.playerFighter.isEliminated))) return true;
        return PigKeybinds.IsKeyCodePressed(KeyCode.LeftAlt) || PigKeybinds.IsKeyCodePressed(KeyCode.RightAlt);
    }

    // Read and damp look BEFORE PigFighter.Update so movement, facing and the rendered camera share yaw.
    public void OnPreUpdate()
    {
        if (Local != this || !isActiveAndEnabled || lastInputFrame == Time.frameCount) return;
        lastInputFrame = Time.frameCount;
        PigGame game = PigGame.Instance;
        if (game == null || (MainMenu.Instance != null && MainMenu.Instance.currentState != MainMenu.MenuState.InGame))
        {
            target = null;
            isTrackingBus = false;
            ResetAim();
            return;
        }
        game.HandlePauseInput(); // Read ESC before look input on the frame the menu opens.
        if (target == null && !game.isSpectating && game.playerFighter != null)
            TrackPlayer(game.playerFighter.transform);
        bool canLook = target != null && !ShouldUnlockCursorInMatch() &&
            (isTrackingBus || OwnsLook(game.playerFighter));
        bool classic = UsingClassicAirCamera;
        IsAiming = canLook && !classic && PigKeybinds.IsKeyCodePressed(KeyCode.Mouse1);
        // Smoothstep has zero velocity at both ends and completes in the specified 0.18 seconds.
        aimProgress = Mathf.MoveTowards(aimProgress, IsAiming ? 1f : 0f,
            Time.unscaledDeltaTime / Mathf.Max(0.01f, aimTransitionSeconds));
        AimBlend = Mathf.SmoothStep(0f, 1f, aimProgress);
        if (!canLook) return;

        if (!PigTouchControls.TouchMode)
        {
            Cursor.lockState = CursorLockMode.Locked;
            Cursor.visible = false;
        }
        Vector2 mouseDelta = Vector2.zero;
#if ENABLE_INPUT_SYSTEM
        if (Mouse.current != null) mouseDelta = Mouse.current.delta.ReadValue();
#elif ENABLE_LEGACY_INPUT_MANAGER
        mouseDelta = new Vector2(Input.GetAxisRaw("Mouse X") * 10f, Input.GetAxisRaw("Mouse Y") * 10f);
#endif
        // The ping wheel uses the mouse to pick an option, so the view holds still while it is open
        if (PigPingSystem.IsWheelOpen) mouseDelta = Vector2.zero;
        float scale = sensitivity * PlayerPrefs.GetFloat("PigGame_MouseSens", 1f) *
            Mathf.Lerp(1f, Mathf.Clamp(ActiveAimView.sensitivityMultiplier, 0.1f, 1f), AimBlend);
        if (PigTouchControls.TouchMode)
        {
            // Touch: the right-side drag (separate sensitivity) replaces the mouse; aim assist only affects this player.
            mouseDelta = Vector2.zero;
            Vector2 touchDeg = PigTouchControls.ConsumeLookDegrees() *
                Mathf.Lerp(1f, Mathf.Clamp(ActiveAimView.sensitivityMultiplier, 0.1f, 1f), AimBlend);
            if (!isTrackingBus)
            {
                bool active = touchDeg.sqrMagnitude > 0f || PigTouchControls.MoveVector.sqrMagnitude > 0f;
                touchDeg = PigAimAssist.Adjust(game.playerFighter, touchDeg, active);
            }
            desiredYaw += touchDeg.x;
            desiredPitch -= touchDeg.y;
        }
        desiredYaw += mouseDelta.x * scale;
        float lowPitch = classic ? classicMinPitch : minPitch;
        float highPitch = classic ? classicMaxPitch : maxPitch;
        desiredPitch = Mathf.Clamp(desiredPitch - mouseDelta.y * scale, lowPitch, highPitch);
        float dt = Time.deltaTime;
        if (classic)
        {
            // Classic camera: raw, undamped look like the original
            yaw = desiredYaw;
            pitch = desiredPitch;
            yawVelocity = pitchVelocity = 0f;
        }
        else
        {
            yaw = Mathf.SmoothDampAngle(yaw, desiredYaw, ref yawVelocity, lookSmoothTime, Mathf.Infinity, dt);
            pitch = Mathf.SmoothDamp(pitch, desiredPitch, ref pitchVelocity, lookSmoothTime, Mathf.Infinity, dt);
        }
        // Bound accumulation while preserving wrap-around smoothing.
        desiredYaw = yaw + Mathf.DeltaAngle(yaw, desiredYaw);
        if (!isTrackingBus && OwnsLook(game.playerFighter))
        {
            game.playerFighter.lookPitch = pitch;
            if (!game.playerFighter.OverridesCameraYaw)
            {
                Vector3 euler = target.eulerAngles;
                euler.y = yaw;
                target.eulerAngles = euler;
            }
        }
        float fovAdjust = (PigKeybinds.IsKeyCodePressed(KeyCode.RightBracket) ? 1f : 0f) -
            (PigKeybinds.IsKeyCodePressed(KeyCode.LeftBracket) ? 1f : 0f);
        if (fovAdjust != 0f)
        {
            SetFOV(fieldOfView + fovAdjust * 30f * dt);
            PlayerPrefs.SetFloat("PigGame_FOV", fieldOfView);
            fovDisplayTimer = 1.8f;
        }
    }

    private void LateUpdate()
    {
        if (Local != this) return;
        PigGame game = PigGame.Instance;
        if (game == null || (MainMenu.Instance != null && MainMenu.Instance.currentState != MainMenu.MenuState.InGame)) return;
        bool unlock = ShouldUnlockCursorInMatch() || PigTouchControls.TouchMode;
        Cursor.lockState = unlock ? CursorLockMode.None : CursorLockMode.Locked;
        Cursor.visible = unlock;
        if (game.isSpectating && game.currentSpectatedFighter != null)
        {
            PigFighter spec = game.currentSpectatedFighter;
            if (spec.isBattleBusPassenger && BattleBusController.Instance != null)
            {
                if (!isTrackingBus || target != BattleBusController.Instance.transform)
                    TrackBattleBus(BattleBusController.Instance.transform);
                desiredYaw = target.eulerAngles.y;
                desiredPitch = 16f;
            }
            else
            {
                if (isTrackingBus || target != spec.transform) TrackPlayer(spec.transform);
                desiredYaw = spec.transform.eulerAngles.y;
                desiredPitch = Mathf.Clamp(spec.lookPitch, minPitch, maxPitch);
            }
            yaw = Mathf.SmoothDampAngle(yaw, desiredYaw, ref yawVelocity, 0.07f);
            pitch = Mathf.SmoothDamp(pitch, desiredPitch, ref pitchVelocity, 0.07f);
        }
        else if (!isTrackingBus && !OwnsLook(game.playerFighter)) return;
        if (target == null) return;
        fieldOfView = PlayerPrefs.GetFloat("PigGame_FOV", fieldOfView);
        float aimFov = Mathf.Clamp(ActiveAimView.fieldOfView, 10f, Mathf.Max(10f, fieldOfView - 1f));
        // Ground framing has a wider default; preserve the original air FOV and saved user preference.
        float targetFov = UsingClassicAirCamera
            ? PlayerPrefs.GetFloat("PigGame_FOV", ClassicFieldOfView)
            : Mathf.Lerp(fieldOfView, aimFov, AimBlend);
        // AimBlend supplies the transition; additional damping is only needed for profile/FOV changes.
        camComponent.fieldOfView = Mathf.SmoothDamp(camComponent.fieldOfView, targetFov,
            ref fovVelocity, 0.025f, Mathf.Infinity, Time.unscaledDeltaTime);
        ApplyCameraTransform(Time.deltaTime);
        fovDisplayTimer = Mathf.Max(0f, fovDisplayTimer - Time.unscaledDeltaTime);
    }

    public void SetFOV(float fov) { fieldOfView = Mathf.Clamp(fov, 50f, 110f); }

    private bool IsCameraObstacle(Collider collider)
    {
        // Other pigs never push the camera in (like Fortnite, the camera only collides with the world)
        return collider != null && collider != collisionProbe && !collider.transform.IsChildOf(transform) &&
            (target == null || !collider.transform.IsChildOf(target)) && collider.GetComponentInParent<PigFighter>() == null;
    }

    private float GetCollisionRadius()
    {
        // Enclose near-plane corners even at wide FOV / ultrawide aspect ratios.
        float halfHeight = camComponent.nearClipPlane * Mathf.Tan(camComponent.fieldOfView * 0.5f * Mathf.Deg2Rad);
        return Mathf.Max(collisionRadius, Mathf.Sqrt(halfHeight * halfHeight *
            (1f + camComponent.aspect * camComponent.aspect) + camComponent.nearClipPlane * camComponent.nearClipPlane));
    }

    private Vector3 ResolveOverlap(Vector3 position, float radius)
    {
        collisionProbe.radius = radius;
        for (int iteration = 0; iteration < 4; iteration++)
        {
            int count = Physics.OverlapSphereNonAlloc(position, radius, overlaps, collisionMask, QueryTriggerInteraction.Ignore);
            Collider[] candidates = overlaps;
            if (count == overlaps.Length)
            {
                candidates = Physics.OverlapSphere(position, radius, collisionMask, QueryTriggerInteraction.Ignore);
                count = candidates.Length;
            }
            bool moved = false;
            for (int i = 0; i < count; i++)
            {
                Collider obstacle = candidates[i];
                if (!IsCameraObstacle(obstacle)) continue;
                if (Physics.ComputePenetration(collisionProbe, position, Quaternion.identity,
                    obstacle, obstacle.transform.position, obstacle.transform.rotation, out Vector3 direction, out float depth))
                {
                    position += direction * (depth + 0.005f);
                    moved = true;
                }
            }
            if (!moved) break;
        }
        return position;
    }

    private float GetClearDistance(Vector3 origin, Vector3 direction, float length, float radius)
    {
        if (length < 0.0001f) return 0f;
        int count = Physics.SphereCastNonAlloc(origin, radius, direction, castHits, length,
            collisionMask, QueryTriggerInteraction.Ignore);
        RaycastHit[] candidates = castHits;
        if (count == castHits.Length)
        {
            candidates = Physics.SphereCastAll(origin, radius, direction, length, collisionMask, QueryTriggerInteraction.Ignore);
            count = candidates.Length;
        }
        float clear = length;
        for (int i = 0; i < count; i++)
            if (IsCameraObstacle(candidates[i].collider)) clear = Mathf.Min(clear, candidates[i].distance);
        return clear;
    }

    private void ApplyCameraTransform(float dt)
    {
        Quaternion rotation = Quaternion.Euler(pitch, yaw, 0f);
        bool classicGlide = !isTrackingBus && UsingClassicAirCamera;
        Vector3 pivot = target.position + (isTrackingBus ? new Vector3(0f, classicBusHeight, 0f)
            : (classicGlide ? new Vector3(0f, classicGlideHeight, 0f) : targetOffset));
        float arm = isTrackingBus ? classicBusDistance
            : (classicGlide ? classicGlideDistance : Mathf.Lerp(distance, ActiveAimView.distance, AimBlend));
        float shoulder = isTrackingBus ? 0f
            : (classicGlide ? classicGlideShoulder : Mathf.Lerp(shoulderOffset, ActiveAimView.shoulderOffset, AimBlend));
        Vector3 desired = pivot + rotation * new Vector3(shoulder, 0f, -arm);
        if (!poseInitialized)
        {
            followPosition = desired;
            collisionDistance = Vector3.Distance(pivot, desired);
            shoulderDistance = Mathf.Abs(shoulder);
            poseInitialized = true;
        }
        if (isTrackingBus || classicGlide)
        {
            // Classic camera follows rigidly; after landing the damped follow eases in from here to the shoulder view
            followPosition = desired;
            followVelocity = Vector3.zero;
        }
        else
        {
            // Smooth the unconstrained follow pose; collision is resolved AFTER smoothing so damping cannot cross a wall.
            followPosition = Vector3.SmoothDamp(followPosition, desired, ref followVelocity, followSmoothTime, Mathf.Infinity, dt);
        }
        Vector3 position = followPosition;
        HideTargetModel = false;
        if (!isTrackingBus)
        {
            float radius = GetCollisionRadius();
            Vector3 origin = ResolveOverlap(pivot, radius);

            // Fortnite-style: a wall beside the shoulder first slides the camera in behind the head, then the arm is
            // cast straight back from there. In tight rooms and doorways this keeps a full-length view instead of
            // pulling the camera into the pig along the diagonal.
            Vector3 lateral = rotation * Vector3.right;
            float wantShoulder = Vector3.Dot(followPosition - pivot, lateral);
            if (wantShoulder < 0f) { lateral = -lateral; wantShoulder = -wantShoulder; }
            float sideClear = GetClearDistance(origin, lateral, wantShoulder, radius);
            float safeShoulder = Mathf.Max(0f, sideClear - (sideClear < wantShoulder ? collisionPadding : 0f));
            shoulderDistance = Mathf.SmoothDamp(shoulderDistance, safeShoulder, ref shoulderVelocity,
                safeShoulder < shoulderDistance ? collisionInSmoothTime : collisionOutSmoothTime, Mathf.Infinity, dt);
            if (shoulderDistance > sideClear)
            {
                shoulderDistance = sideClear;
                shoulderVelocity = Mathf.Min(0f, shoulderVelocity);
            }
            shoulderDistance = Mathf.Clamp(shoulderDistance, 0f, wantShoulder);
            origin = ResolveOverlap(origin + lateral * shoulderDistance, radius);
            Vector3 armEnd = followPosition + lateral * (shoulderDistance - wantShoulder);

            Vector3 ray = armEnd - origin;
            float length = ray.magnitude;
            Vector3 direction = length > 0.0001f ? ray / length : -(rotation * Vector3.forward);
            float clear = GetClearDistance(origin, direction, length, radius);
            float safeDistance = Mathf.Max(0f, clear - (clear < length ? collisionPadding : 0f));
            collisionDistance = Mathf.SmoothDamp(collisionDistance, safeDistance, ref collisionVelocity,
                safeDistance < collisionDistance ? collisionInSmoothTime : collisionOutSmoothTime, Mathf.Infinity, dt);
            // Safety wins if geometry suddenly enters the camera. Never enforce a minimum arm through a wall.
            if (collisionDistance > clear)
            {
                collisionDistance = clear;
                collisionVelocity = Mathf.Min(0f, collisionVelocity);
            }
            collisionDistance = Mathf.Clamp(collisionDistance, 0f, length);
            position = ResolveOverlap(origin + direction * collisionDistance, radius);

            // Squeezed right up against the pig (back to a wall): fade its model out so it doesn't fill the screen
            HideTargetModel = Vector3.Distance(position, target.position + Vector3.up * 0.9f) < 1.0f;
        }

        // War Pig Siege Mode: first-person turret view, blended in / out (the pig hides its own body)
        PigGame fpGame = PigGame.Instance;
        PigFighter fpFighter = !isTrackingBus && fpGame != null && !fpGame.isSpectating && fpGame.playerFighter != null &&
            fpGame.playerFighter.transform == target ? fpGame.playerFighter : null;
        bool firstPerson = fpFighter != null && fpFighter.WantsFirstPersonSiege;
        FirstPersonBlend = Mathf.MoveTowards(FirstPersonBlend, firstPerson ? 1f : 0f, dt / 0.22f);
        if (FirstPersonBlend > 0.001f && fpFighter != null)
        {
            float b = FirstPersonBlend * FirstPersonBlend * (3f - 2f * FirstPersonBlend);
            position = Vector3.Lerp(position, fpFighter.GetFirstPersonEye(yaw), b);
            HideTargetModel = false;
        }
        transform.SetPositionAndRotation(position, rotation);
        if (fpFighter != null && FirstPersonBlend > 0.5f) fpFighter.PlaceFirstPersonViewmodel(transform);
    }

    /// <summary>0 = normal third-person, 1 = War Pig Siege Mode first-person.</summary>
    public static float FirstPersonBlend { get; private set; }

    public void ClearTarget()
    {
        if (Local != this) return;
        target = null;
        isTrackingBus = false;
        aimViewOverride = null;
        ResetFollow(0f, 10f);
        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;
        RenderSettings.fog = false;
        camComponent.enabled = true;
        camComponent.fieldOfView = fieldOfView;
        camComponent.clearFlags = CameraClearFlags.SolidColor;
        camComponent.backgroundColor = new Color(0.38f, 0.68f, 0.98f, 1f);
        transform.position = new Vector3(0f, 1.48f, -4.55f);
        transform.LookAt(new Vector3(0f, 1.12f, 0.25f));
    }

    private void OnGUI()
    {
        if (Local != this || target == null || isTrackingBus) return;
        if (MainMenu.Instance != null && MainMenu.Instance.currentState != MainMenu.MenuState.InGame) return;
        PigGame game = PigGame.Instance;
        if (game == null || game.isPaused || game.matchEnded) return;
        if (PigLiveUpdater.Instance != null && PigLiveUpdater.Instance.showUpdaterModal) return;
        if (!game.isSpectating && !OwnsLook(game.playerFighter)) return;
        // Draw in physical screen coordinates even if another HUD changed GUI.matrix.
        Matrix4x4 previousMatrix = GUI.matrix;
        Color previousColor = GUI.color;
        GUI.matrix = PigUI.Matrix;
        float cx = PigUI.Width * 0.5f;
        if (!game.isSpectating) PigCombatFeedback.DrawScreenFlashes();
        if (!game.isSpectating && camComponent != null) PigCombatFeedback.DrawDamageNumbers(camComponent);
        PigCombatFeedback.DrawCrosshair(game.isSpectating ? null : game.playerFighter);
        GUI.color = Color.white;
        if (fovDisplayTimer > 0f)
        {
            if (cachedFovBoxStyle == null)
                cachedFovBoxStyle = new GUIStyle(GUI.skin.box) { fontSize = 13, alignment = TextAnchor.MiddleCenter };
            GUI.Box(new Rect(cx - 130f, 58f + game.HudTopShift, 260f, 28f), $"FOV: {(int)fieldOfView}°  ([ / ] TO TUNE)", cachedFovBoxStyle);
        }
        GUI.color = previousColor;
        GUI.matrix = previousMatrix;
    }
}
