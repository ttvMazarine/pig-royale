using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

/// <summary>
/// Controls the iconic Battle Bus in Pig Royale (up to PigGame.MAX_MATCH_PLAYERS fighters).
/// Handles flight route across the map, passenger boarding, player [SPACE] jump,
/// smart AI void-aware drops, team squad clustering, and forced end-of-route ejection.
/// </summary>
public class BattleBusController : MonoBehaviour
{
    public static BattleBusController Instance { get; private set; }

    [Serializable]
    public class BusPassenger
    {
        public PigFighter fighter;
        public bool isPlayer;
        public bool isAI;
        public bool hasJumped;
        public float plannedJumpPercent; // 0.15 to 0.85
        public int teamId;
        public float teamStaggerDelay;   // Stagger within squad (0s, 0.2s, 0.4s...)
    }

    [Header("Flight Parameters")]
    public Vector3 startPos;
    public Vector3 endPos;
    public float flightSpeed = 24f;   // ~41 s across the mapScale 0.9 island
    public float flightProgress = 0f;
    public float totalFlightDistance = 120f;
    public bool isDeparting = false;

    [Header("Passengers")]
    public List<BusPassenger> passengers = new List<BusPassenger>();
    public BusPassenger playerPassenger;

    private float departureTimer = 3.0f;
    private bool playedHorn = false;
    private GameObject thrusterVisual;
    private Light cabinLight;

    public static BattleBusController Create(Vector3 start, Vector3 end)
    {
        // Guarantee island is loaded and ready before Battle Bus launches
        BlitzIslandGenerator.EnsureIslandExists();

        GameObject busRoot = new GameObject("BattleBusRoot");
        busRoot.transform.position = start;
        Vector3 dir = (end - start).normalized;
        if (dir.sqrMagnitude > 0.001f)
            busRoot.transform.rotation = Quaternion.LookRotation(dir);

        GameObject busVisual = PigGame.LoadBattleBusModel();
        if (busVisual != null)
        {
            busVisual.transform.SetParent(busRoot.transform, false);
            busVisual.transform.localPosition = Vector3.zero;
            busVisual.transform.localRotation = Quaternion.identity;

            Bounds b = PigGame.GetModelBounds(busVisual);
            float maxDim = Mathf.Max(b.size.x, b.size.y, b.size.z);
            if (maxDim > 0.001f)
            {
                // Normalize bus length to approx 13.5 meters
                busVisual.transform.localScale = Vector3.one * (13.5f / maxDim);
            }
            b = PigGame.GetModelBounds(busVisual);
            Vector3 localCenter = busRoot.transform.InverseTransformPoint(b.center);
            Vector3 localMin = busRoot.transform.InverseTransformPoint(b.min);
            busVisual.transform.localPosition = new Vector3(-localCenter.x, -localMin.y, -localCenter.z);
        }

        BattleBusController controller = busRoot.AddComponent<BattleBusController>();
        controller.startPos = start;
        controller.endPos = end;
        controller.totalFlightDistance = Mathf.Max(10f, Vector3.Distance(start, end));

        controller.SetupVisualEffects(busRoot);

        Instance = controller;
        return controller;
    }

    private void SetupVisualEffects(GameObject busRoot)
    {
        // 1. Rear glowing thruster
        thrusterVisual = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        thrusterVisual.name = "BusThrusterGlow";
        thrusterVisual.transform.SetParent(busRoot.transform, false);
        thrusterVisual.transform.localPosition = new Vector3(0f, 1.2f, -5.5f);
        thrusterVisual.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
        thrusterVisual.transform.localScale = new Vector3(1.1f, 0.4f, 1.1f);
        Destroy(thrusterVisual.GetComponent<Collider>());
        thrusterVisual.GetComponent<Renderer>().material = PigGame.MakeMaterial(
            new Color(0f, 0.85f, 1f), null, 0.9f, 0.1f, new Color(0f, 0.6f, 1f));
    }

    private void Awake()
    {
        if (Instance == null) Instance = this;
    }

    public void BoardFighter(PigFighter fighter, bool isPlayer, int teamId)
    {
        if (fighter == null) return;

        BusPassenger p = new BusPassenger
        {
            fighter = fighter,
            isPlayer = isPlayer,
            isAI = fighter.isAI && !fighter.isNetworkRemote,
            hasJumped = false,
            teamId = teamId,
            plannedJumpPercent = UnityEngine.Random.Range(0.24f, 0.76f),
            teamStaggerDelay = 0f
        };

        if (isPlayer)
        {
            playerPassenger = p;
        }

        fighter.isBattleBusPassenger = true;
        if (fighter.characterController != null)
            fighter.characterController.enabled = false;

        fighter.transform.position = transform.position;
        fighter.transform.SetParent(transform, true);

        if (fighter.modelVisual != null)
            fighter.modelVisual.gameObject.SetActive(false);

        passengers.Add(p);
    }

    public void GroupTeamJumpTimes()
    {
        // In Duos/Squads, synchronize team drop targets so teammates land in the same area
        Dictionary<int, float> teamDropTargets = new Dictionary<int, float>();
        Dictionary<int, int> teamMemberCount = new Dictionary<int, int>();

        foreach (var p in passengers)
        {
            if (p.isAI)
            {
                if (!teamDropTargets.ContainsKey(p.teamId))
                {
                    teamDropTargets[p.teamId] = UnityEngine.Random.Range(0.25f, 0.75f);
                    teamMemberCount[p.teamId] = 0;
                }

                int memberIdx = teamMemberCount[p.teamId]++;
                p.plannedJumpPercent = teamDropTargets[p.teamId];
                p.teamStaggerDelay = memberIdx * 0.22f; // Slight stagger so pigs don't clip in mid-air
            }
        }
    }

    private void Update()
    {
        if (Time.deltaTime <= 0f || (PigGame.Instance != null && PigGame.Instance.IsOfflinePaused)) return; // Offline pause freezes flight and passenger ejection.
        // Clamp deltaTime so a first-match load or update freeze never teleports the Battle Bus to the end of its route!
        float dt = Mathf.Min(Time.deltaTime, 0.05f);

        // Play Battle Bus horn sound shortly after departing map border
        if (!playedHorn && flightProgress > 0.02f)
        {
            playedHorn = true;
            SoundManager.PlayBusHorn();
        }

        if (isDeparting)
        {
            // Accelerated climb into the clouds after all passengers have been ejected
            transform.position += (transform.forward * 32f + Vector3.up * 8f) * dt;
            departureTimer -= dt;
            if (departureTimer <= 0f)
            {
                Destroy(gameObject);
            }
            return;
        }

        // 1. Flight Trajectory Translation (Moves immediately on spawn — zero stationary wait!)
        transform.position = Vector3.MoveTowards(transform.position, endPos, flightSpeed * dt);

        float currentDist = Vector3.Distance(startPos, transform.position);
        flightProgress = Mathf.Clamp01(currentDist / totalFlightDistance);

        // Gentle hot-air balloon wobble
        float wobble = Mathf.Sin(Time.time * 2.2f) * 0.08f;
        transform.position += Vector3.up * wobble * dt;

        // 2. Player Jump Input (uses customized Jump bind or Space)
        bool spacePressed = !(PigGame.Instance != null && PigGame.Instance.isPaused) && PigKeybinds.WasPressedThisFrame(PigBindAction.Jump);

        if (spacePressed && playerPassenger != null && !playerPassenger.hasJumped)
        {
            EjectPassenger(playerPassenger);
        }

        // 3. Smart AI Passengers Jump Logic (Void & Deep Ocean Aware)
        UpdateAiPassengers(dt);

        // 4. End of Route Check: Force Eject All Remaining Players while still over the island (84% route)
        if (flightProgress >= 0.84f || Vector3.Distance(transform.position, endPos) < 18.0f)
        {
            ForceEjectAllRemaining();
            isDeparting = true;
            departureTimer = 2.8f;
        }
    }

    private void UpdateAiPassengers(float dt)
    {
        bool isSolidBelow = IsOverSolidLand(transform.position);

        for (int i = 0; i < passengers.Count; i++)
        {
            BusPassenger p = passengers[i];
            if (p == null || p.hasJumped || !p.isAI || p.fighter == null) continue;

            if (p.teamStaggerDelay > 0f)
            {
                p.teamStaggerDelay -= dt;
                continue;
            }

            // Has reached planned drop progress
            if (flightProgress >= p.plannedJumpPercent)
            {
                // CRITICAL: Smart AI only jumps when over solid island land, never over the deep ocean!
                if (isSolidBelow)
                {
                    EjectPassenger(p);
                }
            }
        }
    }

    public static bool IsOverSolidLand(Vector3 checkPos)
    {
        if (BlitzIslandGenerator.Instance != null)
        {
            if (BlitzIslandGenerator.Instance.IsDeepOceanOutOfBounds(checkPos))
                return false;
            float islandY = BlitzIslandGenerator.Instance.GetWorldHeight(checkPos.x, checkPos.z);
            return islandY > 1.25f;
        }

        float groundY = PigFighter.GetGroundHeight(checkPos, null, 85f);
        if (groundY <= -800f || groundY < 0.8f) return false;

        float maxR = PigGame.GetPlayableArenaRadius() * 0.85f;
        if (new Vector2(checkPos.x, checkPos.z).magnitude > maxR) return false;

        return true;
    }

    public void EjectPlayer()
    {
        if (playerPassenger != null && !playerPassenger.hasJumped)
        {
            EjectPassenger(playerPassenger);
        }
    }

    public void EjectPassenger(BusPassenger p, bool forced = false)
    {
        if (p == null || p.hasJumped || p.fighter == null) return;
        p.hasJumped = true;

        PigFighter fighter = p.fighter;
        fighter.isBattleBusPassenger = false;
        fighter.transform.SetParent(null, true);

        // Position just below and behind bus — and guarantee ejectPos is strictly inside the safe island coastline!
        Vector3 ejectPos = transform.position - transform.forward * 2.5f - Vector3.up * 1.5f;
        float safeMaxR = PigGame.GetPlayableArenaRadius() * 0.72f;
        Vector2 horiz = new Vector2(ejectPos.x, ejectPos.z);
        if (horiz.magnitude > safeMaxR || (BlitzIslandGenerator.Instance != null && BlitzIslandGenerator.Instance.IsOverOpenOcean(ejectPos)))
        {
            Vector2 clamped = horiz.sqrMagnitude > 0.01f ? horiz.normalized * (safeMaxR * 0.85f) : Vector2.zero;
            ejectPos.x = clamped.x;
            ejectPos.z = clamped.y;
        }

        // Unique grid slots keep a simultaneous forced eject from stacking controllers.
        int slot = Mathf.Max(0, passengers.IndexOf(p));
        ejectPos += transform.right * ((slot % 10 - 4.5f) * 1.8f)
            - transform.forward * ((slot / 10) * 1.8f);
        fighter.transform.position = ejectPos;
        fighter.transform.rotation = transform.rotation;

        if (fighter.modelVisual != null)
            fighter.modelVisual.gameObject.SetActive(true);

        if (fighter.characterController != null)
            fighter.characterController.enabled = true;

        // Inherit forward momentum from Battle Bus + inward guidance toward island center
        Vector3 toCenter = (Vector3.zero - ejectPos);
        toCenter.y = 0f;
        Vector3 launchVelocity = toCenter.sqrMagnitude > 1f
            ? toCenter.normalized * 10.0f
            : transform.forward * (flightSpeed * 0.55f);

        fighter.externalVelocity = launchVelocity;
        fighter.BeginBusDrop();

        if (p.isPlayer)
        {
            SoundManager.PlayJump(ejectPos, fighter);
            RobloxCameraController cam = FindAnyObjectByType<RobloxCameraController>();
            if (cam != null)
            {
                cam.TrackPlayer(fighter.transform);
            }
        }
        else
        {
            SoundManager.PlayJump(ejectPos, fighter);
        }

        if (!fighter.isNetworkRemote && PigMultiplayerController.Instance != null && PigMultiplayerController.Instance.isInMatch)
        {
            PigMultiplayerController.Instance.SendBusJump(fighter.networkUserIndex, launchVelocity);
        }
    }

    public void ForceEjectAllRemaining()
    {
        for (int i = 0; i < passengers.Count; i++)
        {
            BusPassenger p = passengers[i];
            if (p != null && !p.hasJumped && p.fighter != null)
            {
                EjectPassenger(p, forced: true);
            }
        }
    }

    public int GetAboardCount()
    {
        int count = 0;
        for (int i = 0; i < passengers.Count; i++)
        {
            if (passengers[i] != null && !passengers[i].hasJumped)
                count++;
        }
        return count;
    }

    // ======================== FORTNITE BATTLE BUS HUD ========================

    private void OnGUI()
    {
        PigUI.Apply();
        if (playerPassenger == null || playerPassenger.hasJumped) return;

        MainMenu.EnsureStylesInitialized();
        Font fnFont = MainMenu.GetFortniteFont();

        int aboardCount = GetAboardCount();
        bool isSolidBelow = IsOverSolidLand(transform.position);

        // 1. Top Flight Route Tracker Bar (positioned below PigGame's top status bar so they never overlap)
        float barW = 460f;
        float barH = 50f;
        float barX = (PigUI.Width - barW) * 0.5f;
        float barY = 78f + (PigGame.Instance != null ? PigGame.Instance.HudTopShift : 0f);

        GUIStyle trackerBox = MainMenu.cardStyle != null ? MainMenu.cardStyle : new GUIStyle(GUI.skin.box);
        GUI.Box(new Rect(barX, barY, barW, barH), GUIContent.none, trackerBox);

        GUIStyle titleStyle = new GUIStyle(GUI.skin.label)
        {
            font = fnFont,
            fontSize = 17,
            fontStyle = FontStyle.Bold,
            alignment = TextAnchor.MiddleCenter,
            normal = { textColor = Color.white }
        };
        MainMenu.DrawFittedLabel(new Rect(barX + 8f, barY + 4f, barW - 16f, 22f), $"BATTLE BUS IN FLIGHT  •  {aboardCount}/{passengers.Count} ABOARD", titleStyle, 10);

        // Mini route progress line
        float linePad = 25f;
        float lineW = barW - (linePad * 2f);
        float lineY = barY + 28f;
        float lineH = 6f;

        GUI.Box(new Rect(barX + linePad, lineY, lineW, lineH), GUIContent.none);
        Color prevGuiCol = GUI.color;
        GUI.color = isSolidBelow ? new Color(0.2f, 0.95f, 0.4f) : new Color(1f, 0.3f, 0.3f);
        GUI.DrawTexture(new Rect(barX + linePad, lineY, lineW * flightProgress, lineH), Texture2D.whiteTexture);
        GUI.color = prevGuiCol;

        // Bus marker indicator along route
        float iconX = (barX + linePad + lineW * flightProgress) - 18f;
        GUIStyle iconStyle = new GUIStyle(GUI.skin.label) { font = fnFont, fontSize = 11, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
        MainMenu.DrawFittedLabel(new Rect(iconX, lineY - 8f, 36f, 20f), "BUS", iconStyle, 8);

        // 2. Drop Zone Safety Badge
        float badgeW = 240f;
        float badgeH = 26f;
        float badgeX = (PigUI.Width - badgeW) * 0.5f;
        float badgeY = barY + barH + 8f;

        GUIStyle badgeBox = new GUIStyle(GUI.skin.box);
        string badgeText = isSolidBelow ? "SAFE DROP ZONE" : "WARNING: OVER VOID";
        Color badgeTextColor = isSolidBelow ? new Color(0.25f, 1f, 0.5f) : new Color(1f, 0.4f, 0.35f);
        GUIStyle badgeLabel = new GUIStyle(GUI.skin.label)
        {
            font = fnFont,
            fontSize = 13,
            fontStyle = FontStyle.Bold,
            alignment = TextAnchor.MiddleCenter,
            normal = { textColor = badgeTextColor }
        };
        GUI.Box(new Rect(badgeX, badgeY, badgeW, badgeH), GUIContent.none, badgeBox);
        MainMenu.DrawFittedLabel(new Rect(badgeX + 6f, badgeY + 3f, badgeW - 12f, 20f), badgeText, badgeLabel, 9);

        // 3. The Iconic Giant [SPACE] Jump Button (Bottom Center)
        float btnW = 460f;
        float btnH = 68f;
        float btnX = (PigUI.Width - btnW) * 0.5f;
        float btnY = PigUI.Height - btnH - 35f;

        GUIStyle jumpBtnStyle = MainMenu.btnFortniteBigPlayStyle != null
            ? new GUIStyle(MainMenu.btnFortniteBigPlayStyle)
            : (MainMenu.btnFortniteYellowStyle != null ? new GUIStyle(MainMenu.btnFortniteYellowStyle) : new GUIStyle(GUI.skin.button));

        jumpBtnStyle.font = fnFont;
        jumpBtnStyle.fontSize = 26;
        jumpBtnStyle.fontStyle = FontStyle.Bold;
        jumpBtnStyle.alignment = TextAnchor.MiddleCenter;

        // Pulsing scale/text effect
        float pulse = Mathf.PingPong(Time.time * 3f, 1f);
        string jumpKey = PigKeybinds.GetBindDisplayString(PigBindAction.Jump);
        string jumpLabel = (pulse > 0.5f)
            ? $"▼   PRESS [ {jumpKey} ] TO JUMP   ▼"
            : $"PRESS [ {jumpKey} ] TO JUMP";

        if (MainMenu.DrawFittedButton(new Rect(btnX, btnY, btnW, btnH), jumpLabel, jumpBtnStyle, 14))
        {
            EjectPlayer();
        }
    }
}
