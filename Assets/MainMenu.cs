using UnityEngine;
using UnityEngine.Rendering;
using System.Collections.Generic;
using System.IO;
using System;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif
#if UNITY_EDITOR
using UnityEditor;
#endif

public partial class MainMenu : MonoBehaviour
{
    public static MainMenu Instance { get; private set; }

    public enum MenuState
    {
        Play,
        Multiplayer,
        Locker,
        Codex,
        Settings,
        InGame,
        Career,
        // Legacy aliases for backward compatibility
        Main = Play,
        HowToPlay = Codex
    }

    [System.Serializable]
    public class SkinInfo
    {
        public string displayName;
        public string description;
        public string abilityName;
        public string abilityDesc;
        public string secondaryName = "Mud Wallow";    // [E] ability
        public string secondaryDesc = "";
        public string ultimateName = "";    // [Z] ability ("" = none yet)
        public string ultimateDesc = "";
        public string rarity;

        private string cachedPowersText, cachedPowersHeader;
        private int cachedPowersVersion = -1;

        /// <summary>Codex / Locker text: "[Q] ...", "[E] ..." and, if the pig has one, "[Z] ..." lines, with the current key names.</summary>
        public string GetPowersText() { RefreshPowersCache(); return cachedPowersText; }

        public string GetPowersHeader() { RefreshPowersCache(); return cachedPowersHeader; }

        private void RefreshPowersCache()
        {
            if (cachedPowersVersion == PigKeybinds.BindVersion && cachedPowersText != null) return;
            string q = PigKeybinds.KeyLabel(PigBindAction.AbilityPrimary), e = PigKeybinds.KeyLabel(PigBindAction.AbilitySecondary), z = PigKeybinds.KeyLabel(PigBindAction.AbilityUltimate);
            string text = $"{q} {ApplyKeyTokens(abilityDesc)}\n{e} {secondaryName.ToUpper()}: {ApplyKeyTokens(secondaryDesc)}";
            if (!string.IsNullOrEmpty(ultimateName)) text += $"\n{z} {ultimateName.ToUpper()}: {ApplyKeyTokens(ultimateDesc)}";
            string header = $"{q} {abilityName.ToUpper()}   •   {e} {secondaryName.ToUpper()}";
            if (!string.IsNullOrEmpty(ultimateName)) header += $"   •   {z} {ultimateName.ToUpper()}";
            cachedPowersText = text;
            cachedPowersHeader = header;
            cachedPowersVersion = PigKeybinds.BindVersion;
        }       // Role label shown on the Locker badge (e.g. "TANK / SUSTAIN"); rarity tiers were removed
        public Color rarityColor;
        public float speedRating;    // 0 - 100
        public float powerRating;
        public float agilityRating;
        public float armorRating;
        public string filePath;
        public string fileName;
    }

    public MenuState currentState = MenuState.Play;
    public List<SkinInfo> skins = new List<SkinInfo>();
    public int previewSkinIndex = 0;
    public int equippedSkinIndex = 0;

    // 3D Scene Objects
    private GameObject menuPreviewPig;
    private GameObject cyberPedestal;
    private GameObject activePigPlayer;
    private RarityAuraController activeAura;
    private float previewRotation = 180f;
    private bool isDraggingPreview = false;
    private Vector2 lastMousePos = Vector2.zero;

    // Party Formation & Fill Mode
    public static BattlePartyMode selectedPartyMode = BattlePartyMode.Solo;
    public static bool fillAi = true;

    // Settings
    private float masterVol = 1.0f;
    private float sfxVol = 1.0f;
    private float cameraSensitivity = 1.0f;

    // Fortnite Font & Fullscreen Cache
    private static Font fortniteFont;
#if UNITY_EDITOR
    private static bool editorFullscreenMaximized = false;
#endif

    // GUI Style cache
    private bool stylesInitialized = false;
    private GUIStyle headerTitleStyle;
    private GUIStyle headerBadgeStyle;
    private GUIStyle tabActiveStyle;
    private GUIStyle tabInactiveStyle;
    public static GUIStyle cardStyle;
    private GUIStyle cardInnerStyle;
    private GUIStyle cardGlassStyle;
    private GUIStyle buttonPrimaryStyle;
    private GUIStyle buttonSecondaryStyle;
    private GUIStyle buttonDangerStyle;
    private GUIStyle buttonEquippedStyle;
    private GUIStyle labelRegularStyle;
    private GUIStyle labelBoldStyle;
    private GUIStyle labelTitleStyle;
    private GUIStyle labelSubtitleStyle;
    private GUIStyle statBarFillStyle;
    private GUIStyle statBarBgStyle;

    // Fortnite 3D Button Styles
    public static GUIStyle btnFortniteBigPlayStyle;
    public static GUIStyle btnFortniteYellowStyle;
    public static GUIStyle btnFortniteWhiteStyle;
    public static GUIStyle btnFortniteCyanStyle;
    public static GUIStyle btnFortniteGreenStyle;
    public static GUIStyle btnFortnitePurpleStyle;
    public static GUIStyle btnFortniteRedStyle;
    public static GUIStyle btnFortniteDarkStyle;

    // Procedural Textures
    private Texture2D headerBgTex;
    private Texture2D tabActiveTex;
    private Texture2D tabInactiveTex;
    private Texture2D bgBoxTex;
    private Texture2D bgInnerTex;
    private Texture2D bgGlassTex;
    private Texture2D btnPrimaryTex;
    private Texture2D btnPrimaryHoverTex;
    private Texture2D btnSecondaryTex;
    private Texture2D btnSecondaryHoverTex;
    private Texture2D btnDangerTex;
    private Texture2D btnEquippedTex;
    private Texture2D statFillTex;
    private Texture2D statBgTex;
    private Texture2D accentLineTex;

    // Fortnite 3D Textures
    private Texture2D btnYellowTex, btnYellowHoverTex;
    private Texture2D btnWhiteTex, btnWhiteHoverTex;
    private Texture2D btnCyanTex, btnCyanHoverTex;
    private Texture2D btnGreenTex, btnGreenHoverTex;
    private Texture2D btnPurpleTex, btnPurpleHoverTex;
    private Texture2D btnRedTex, btnRedHoverTex;
    private Texture2D btnDarkTex, btnDarkHoverTex;
    private Texture2D cardFortniteTex;

    private const string PREF_EQUIPPED_SKIN = "PigGame_EquippedSkin";
    private const string PREF_SENSITIVITY = "PigGame_MouseSens";
    public const string PREF_FOV = "PigGame_FOV";
    private float cameraFov = RobloxCameraController.DefaultFieldOfView;

    // ======================== FORTNITE FONT & FULLSCREEN SYSTEM ========================

    public static Font GetFortniteFont()
    {
        if (fortniteFont != null) return fortniteFont;

#if UNITY_EDITOR
        fortniteFont = AssetDatabase.LoadAssetAtPath<Font>("Assets/Fonts/BurbankBigCondensed-Black.otf");
        if (fortniteFont != null) return fortniteFont;
        fortniteFont = AssetDatabase.LoadAssetAtPath<Font>("Assets/Fonts/FortniteFont.ttf");
        if (fortniteFont != null) return fortniteFont;
#endif
        fortniteFont = Resources.Load<Font>("BurbankBigCondensed-Black");
        if (fortniteFont != null) return fortniteFont;
        fortniteFont = Resources.Load<Font>("FortniteFont");
        if (fortniteFont != null) return fortniteFont;

        fortniteFont = Resources.Load<Font>("BarlowCondensed-ExtraBold");
        if (fortniteFont != null) return fortniteFont;

        // Fallback to high-impact condensed system fonts
        string[] osFontCandidates = new string[] {
            "Burbank Big Condensed Black",
            "Burbank Big Condensed",
            "Impact",
            "DIN Condensed Bold",
            "Arial Black"
        };
        try
        {
            fortniteFont = Font.CreateDynamicFontFromOSFont(osFontCandidates, 26);
        }
        catch { }

        return fortniteFont;
    }

    public const string PREF_FPS_CAP = "PigGame_FpsCap";
    public const string PREF_VSYNC = "PigGame_VSync";
    public const string PREF_WINDOW_MODE = "PigGame_WindowMode";
    public const string PREF_WINDOW_W = "PigGame_WindowW";
    public const string PREF_WINDOW_H = "PigGame_WindowH";

    // Persistent Career & Profile PlayerPrefs keys
    public const string PREF_CAREER_WINS = "PigRoyale_CareerWins";
    public const string PREF_CAREER_KILLS = "PigRoyale_CareerKills";
    public const string PREF_CAREER_MATCHES = "PigRoyale_CareerMatches";
    public const string PREF_CAREER_XP = "PigRoyale_CareerXP";
    public const string PREF_CAREER_COINS = "PigRoyale_CareerCoins";
    public const string PREF_PLAYER_CALLSIGN = "PigMultiplayer_PlayerName";

    private bool showProfilePopover = false;
    private string profileNameEditBuffer = "";

    public static string GetProfileName()
    {
        string savedCallsign = PlayerPrefs.GetString(PREF_PLAYER_CALLSIGN, "");
        if (!string.IsNullOrWhiteSpace(savedCallsign))
        {
            string trimmed = savedCallsign.Trim();
            if (PigMultiplayerController.Instance != null && PigMultiplayerController.Instance.localPlayerName != trimmed)
            {
                PigMultiplayerController.Instance.localPlayerName = trimmed;
            }
            return trimmed;
        }

        string savedNick = PlayerPrefs.GetString("PigRoyale_Nick", "");
        if (!string.IsNullOrWhiteSpace(savedNick) && savedNick != "Pig_Warrior")
        {
            return savedNick.Trim();
        }

        if (PigMultiplayerController.Instance != null && !string.IsNullOrWhiteSpace(PigMultiplayerController.Instance.localPlayerName))
        {
            return PigMultiplayerController.Instance.localPlayerName.Trim();
        }

        string sysUser = Environment.UserName;
        if (string.IsNullOrWhiteSpace(sysUser)) sysUser = "PigFighter";
        return sysUser;
    }

    public static void SetProfileName(string newName, bool updateEditBuffers = true)
    {
        if (string.IsNullOrWhiteSpace(newName)) return;
        string clean = newName.Trim();
        if (clean.Length > 18) clean = clean.Substring(0, 18);
        PlayerPrefs.SetString(PREF_PLAYER_CALLSIGN, clean);
        PlayerPrefs.SetString("PigRoyale_Nick", clean);
        PlayerPrefs.Save();

        // While the player is typing, keep their raw text (so spaces between words aren't eaten by Trim)
        if (Instance != null && updateEditBuffers)
        {
            Instance.tempNickname = clean;
            Instance.profileNameEditBuffer = clean;
        }

        if (PigMultiplayerController.Instance != null)
        {
            // SetPlayerNickname already re-broadcasts our name/skin when in a room
            PigMultiplayerController.Instance.SetPlayerNickname(clean);
        }

        if (PigGame.Instance != null && PigGame.Instance.playerFighter != null)
        {
            PigGame.Instance.playerFighter.fighterName = clean;
        }
    }

    // ---- Codex text: built from the real settings and the current key bindings (rebuilt only when a binding changes) ----
    private static string[,] s_CodexControlRows, s_CodexGuideRows;
    private static int s_CodexVersion = -1;

    public static string ApplyKeyTokens(string text)
    {
        if (string.IsNullOrEmpty(text)) return text ?? "";
        return text.Replace("%ULT%", PigKeybinds.KeyName(PigBindAction.AbilityUltimate))
                   .Replace("%TACKLE%", PigKeybinds.KeyName(PigBindAction.Tackle))
                   .Replace("%CONFIRM%", PigKeybinds.ConfirmAimKeyName);
    }

    private static void RefreshCodexText()
    {
        if (s_CodexVersion == PigKeybinds.BindVersion && s_CodexControlRows != null) return;
        string K(PigBindAction a) => PigKeybinds.KeyName(a);
        string L(PigBindAction a) => PigKeybinds.KeyLabel(a);
        bool touch = PigTouchControls.TouchMode;
        string move = touch ? "LEFT STICK" : $"{K(PigBindAction.MoveForward)} {K(PigBindAction.MoveLeft)} {K(PigBindAction.MoveBackward)} {K(PigBindAction.MoveRight)}";
        string pause = touch ? "II BUTTON / BACK" : PigKeybinds.IsKeyBoundToAnyAction(PigKeybinds.PauseAltKey) ? PigKeybinds.PauseKeyName : PigKeybinds.PauseKeyName + " / " + PigKeybinds.PauseAltKeyName;

        s_CodexControlRows = new string[,]
        {
            { touch ? "[ DRAG RIGHT SIDE ]" : "[ MOUSE AIM ]",   "Auto-Locked Over-Shoulder Crosshair Aim (In Match)" },
            { $"[ {pause} ]",                                touch ? "Pause Match" : "Pause Match & Unlock Mouse Cursor to Click Buttons" },
            { $"[ {move} ]",                                 "360° Camera-Aligned Strafe & Mid-Air Control" },
            { $"[ {K(PigBindAction.Jump)} / x2 ]",           "Jump, Sky-Drop from Bus, Glider & Double-Jump Flip" },
            { $"[ {K(PigBindAction.Slide)} ]",               "Power Slide Burst (Jump while sliding for Super-Jump!)" },
            { $"[ HOLD {K(PigBindAction.Sprint)} / {K(PigBindAction.MoveForward)} x2 ]", $"Sprint ({PigFighter.SPRINT_SPEED_MULTIPLIER:0.##}x Speed, uses Stamina)" },
            { $"[ {K(PigBindAction.Tackle)} ]",              "Melee Combo: 3 quick hits, the 3rd hits hardest" },
            { $"[ HOLD {K(PigBindAction.Block)} ]",          $"Block (-{(1f - PigBlockSettings.BlockDamageMultiplier) * 100f:0}% damage) • press just as a hit lands to Parry" },
            { L(PigBindAction.AbilityPrimary),               "Signature Power (each pig has its own)" },
            { L(PigBindAction.AbilitySecondary),             "Second Power: Dodge, Wall, Oil, Phase, Recon, Goons & more" },
            { L(PigBindAction.AbilityUltimate),              "Ultimate: charges over time, faster on hits & kills" },
            { $"[ {K(PigBindAction.Slot1)} / {K(PigBindAction.Slot2)} / {K(PigBindAction.Slot3)} ]", "Inventory: Tackle • Golden Apple • Shield" },
            { $"[ {K(PigBindAction.DropItem)} ]",            "Drop selected item (hold: drop the whole stack)" },
            { $"[ {K(PigBindAction.Ping)} ]",                "Ping (hold: ping wheel)" },
            { $"[ HOLD {K(PigBindAction.Interact)} ]",       "Open loot chests • Revive a downed teammate (Duos/Squads)" },
            { $"[ {K(PigBindAction.ToggleMap)} ]",           "Toggle Full Fortnite Tactical Island & Storm Map" },
            { "[ F11 / F7 ]",                                "Fullscreen  |  Toggle FPS counter" }
        };

        var dmg = new System.Text.StringBuilder();
        for (int i = 0; i < PigGame.STORM_TICK_DAMAGES.Length; i++)
        {
            if (i > 0) dmg.Append(" → ");
            dmg.Append(PigGame.STORM_TICK_DAMAGES[i].ToString("0.#"));
        }
        float waitTotal = 0f, shrinkTotal = 0f;
        for (int i = 0; i < PigGame.STORM_WAIT_TIMES.Length; i++) waitTotal += PigGame.STORM_WAIT_TIMES[i];
        for (int i = 0; i < PigGame.STORM_SHRINK_TIMES.Length; i++) shrinkTotal += PigGame.STORM_SHRINK_TIMES[i];
        string interact = L(PigBindAction.Interact);
        string block = L(PigBindAction.Block);

        s_CodexGuideRows = new string[,]
        {
            { "1. BATTLE BUS SKY-DROP & GLIDER", $"All {PigGame.MAX_MATCH_PLAYERS} fighters board the flying Battle Bus. Press {L(PigBindAction.Jump)} to skydive onto Blitz Island and {L(PigBindAction.Jump)} in mid-air to deploy your glider parachute." },
            { "2. SHRINKING STORM EYE & SHORELINE", $"Check your minimap or press {L(PigBindAction.ToggleMap)} to track the safe zone. The purple Storm shrinks across {PigGame.MAX_STORM_PHASES} phases with escalating damage ticks ({dmg} HP/s). Each phase waits {PigGame.STORM_WAIT_TIMES[0]:0}s → {PigGame.STORM_WAIT_TIMES[PigGame.STORM_WAIT_TIMES.Length - 1]:0}s, then shrinks over {PigGame.STORM_SHRINK_TIMES[0]:0}s → {PigGame.STORM_SHRINK_TIMES[PigGame.STORM_SHRINK_TIMES.Length - 1]:0}s (at least {waitTotal + shrinkTotal:0}s in total; bigger maps shrink a little slower)." },
            { "3. LOOT CHESTS, GOLDEN APPLES & SHIELDS", $"Hold {interact} next to a chest (inside houses and stores, near every town, and out in the wilds) to loot it. Golden Apples ({L(PigBindAction.Slot2)}) restore +{PigInventorySettings.AppleHeal:0} HP (stack of {PigInventorySettings.AppleStack}); Shields ({L(PigBindAction.Slot3)}) add +{PigInventorySettings.ShieldGain:0} shield, up to {PigInventorySettings.MaxShield:0}, which soaks damage before your HP. Damaged fighters take amplified knockback from Tackles and Powers." },
            { "4. BLOCK, PARRY & GUARD", $"Hold {block} to block: -{(1f - PigBlockSettings.BlockDamageMultiplier) * 100f:0}% damage and -{(1f - PigBlockSettings.BlockKnockbackMultiplier) * 100f:0}% knockback from every direction, but you only walk at {PigBlockSettings.BlockMoveSpeedMultiplier * 100f:0}% speed (no sprint, slide, jump, melee, powers, items or chests). Each blocked hit drains your Guard; at 0 it breaks and you're stunned for {PigBlockSettings.GuardBreakStun:0.#}s. Guard refills after {PigBlockSettings.GuardRegenDelay:0.#}s without blocking. The first {PigBlockSettings.ParryWindow:0.##}s of a block is a PARRY (your shield glows gold): melee (tackles, Nitro Ram, Riptide, Smite) does nothing and stuns the attacker for {PigBlockSettings.MeleeParryStun:0.#}s; projectiles (rockets, pumpkins, bubbles, money bags, presents, lassos, even the Tsunami) fly back at the shooter as yours. Explosions, AOE and other ultimates can only be blocked. Miss a parry and it needs {PigBlockSettings.ParryMissCooldown:0.#}s before it works again (landing one resets it)." },
            { "5. CAREER LEVEL, XP & COINS REWARDS", $"Earn +{KillCoins} Coins & +{KillXP} XP per Elimination, +{WinCoins} Coins & +{WinXP} XP per Victory Royale, and +{MatchCoins} Coins & +{MatchXP} XP per Match ({XpPerLevel} XP per Level)." }
        };
        s_CodexVersion = PigKeybinds.BindVersion;
    }

    private static string[,] GetCodexControlRows() { RefreshCodexText(); return s_CodexControlRows; }
    private static string[,] GetCodexGuideRows() { RefreshCodexText(); return s_CodexGuideRows; }

    // ---- Career rewards (shared by RecordPlayerKill / RecordMatchOutcome and the Codex) ----
    public const int KillXP = 100, KillCoins = 50, WinXP = 400, WinCoins = 250, MatchXP = 100, MatchCoins = 25, XpPerLevel = 500;

    public static int GetCareerWins() => PigCareer.Totals.wins;
    public static int GetCareerKills() => PigCareer.Totals.kills;
    public static int GetCareerMatches() => PigCareer.Totals.matches;
    public static int GetCareerXP() => PigCareer.Totals.xp;
    public static int GetCareerCoins() => PigCareer.Totals.coins;
    public static int GetPlayerLevel() => 1 + (GetCareerXP() / XpPerLevel);

    public static void RecordPlayerKill()
    {
        PigCareer.RecordKill();
    }

    public static void RecordMatchOutcome(bool won)
    {
        PigCareer.RecordMatch(won);
    }

    public static void ApplyFpsCapSetting(int cap, bool vsync)
    {
        PlayerPrefs.SetInt(PREF_FPS_CAP, cap);
        PlayerPrefs.SetInt(PREF_VSYNC, vsync ? 1 : 0);
        PlayerPrefs.Save();

        QualitySettings.vSyncCount = vsync ? 1 : 0;
        Application.targetFrameRate = (cap <= 0) ? -1 : cap;
        // Phones always vsync and treat -1 as 30 FPS, so "unlimited" means the display's 60.
        if (PigPlatform.IsAndroid)
        {
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = (cap <= 0) ? 60 : cap;
        }
    }

    public static void ToggleWindowedMode()
    {
        if (Screen.fullScreen || Screen.fullScreenMode != FullScreenMode.Windowed)
        {
            SetDisplayWindowMode(FullScreenMode.Windowed);
        }
        else
        {
            SetDisplayWindowMode(FullScreenMode.FullScreenWindow);
        }
    }

    public static void SetWindowedResolution(int width, int height)
    {
        SoundManager.PlayButtonClick();
        PlayerPrefs.SetInt(PREF_WINDOW_W, width);
        PlayerPrefs.SetInt(PREF_WINDOW_H, height);
        PlayerPrefs.SetInt(PREF_WINDOW_MODE, (int)FullScreenMode.Windowed);
        PlayerPrefs.Save();

        Screen.fullScreenMode = FullScreenMode.Windowed;
        Screen.SetResolution(width, height, FullScreenMode.Windowed);
        Screen.fullScreen = false;

        if (Instance != null)
        {
            Instance.stylesInitialized = false;
            if (Instance.currentState != MenuState.InGame)
            {
                Instance.SetMenuCamera();
            }
        }
    }

    public static void SetDisplayWindowMode(FullScreenMode mode)
    {
        SoundManager.PlayButtonClick();
        PlayerPrefs.SetInt(PREF_WINDOW_MODE, (int)mode);
        PlayerPrefs.Save();

#if UNITY_EDITOR
        try
        {
            Type gameViewType = Type.GetType("UnityEditor.GameView,UnityEditor");
            if (gameViewType != null)
            {
                EditorWindow gameView = EditorWindow.GetWindow(gameViewType);
                if (gameView != null)
                {
                    bool wantMax = (mode != FullScreenMode.Windowed);
                    gameView.maximized = wantMax;
                    editorFullscreenMaximized = wantMax;
                    return;
                }
            }
        }
        catch { }
#endif

        int nativeW = Display.main != null ? Display.main.systemWidth : Screen.currentResolution.width;
        int nativeH = Display.main != null ? Display.main.systemHeight : Screen.currentResolution.height;
        if (nativeW < 800) nativeW = 1920;
        if (nativeH < 600) nativeH = 1080;

        if (mode == FullScreenMode.Windowed)
        {
            int savedW = PlayerPrefs.GetInt(PREF_WINDOW_W, 1600);
            int savedH = PlayerPrefs.GetInt(PREF_WINDOW_H, 900);
            int winW = Mathf.Clamp(savedW, 960, Mathf.Max(1280, nativeW - 60));
            int winH = Mathf.Clamp(savedH, 540, Mathf.Max(720, nativeH - 60));
            Screen.fullScreenMode = FullScreenMode.Windowed;
            Screen.SetResolution(winW, winH, FullScreenMode.Windowed);
            Screen.fullScreen = false;
        }
        else
        {
            // Default to Borderless Fullscreen (FullScreenMode.FullScreenWindow) for instant, zero-black-screen switching
            Screen.fullScreenMode = mode;
            Screen.SetResolution(nativeW, nativeH, mode);
            Screen.fullScreen = true;
        }

        if (Instance != null)
        {
            Instance.stylesInitialized = false;
            if (Instance.currentState != MenuState.InGame)
            {
                Instance.SetMenuCamera();
            }
        }
    }

    public static void ToggleFullscreen()
    {
        if (!IsFullscreenActive())
        {
            SetDisplayWindowMode(FullScreenMode.FullScreenWindow); // Borderless Fullscreen
        }
        else
        {
            SetDisplayWindowMode(FullScreenMode.Windowed);
        }
    }

    public static bool IsFullscreenActive()
    {
#if UNITY_EDITOR
        try
        {
            Type gameViewType = Type.GetType("UnityEditor.GameView,UnityEditor");
            if (gameViewType != null)
            {
                EditorWindow gameView = EditorWindow.GetWindow(gameViewType);
                if (gameView != null) return gameView.maximized;
            }
        }
        catch { }
        return editorFullscreenMaximized;
#else
        return Screen.fullScreen && Screen.fullScreenMode != FullScreenMode.Windowed;
#endif
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void AutoInit()
    {
        if (Instance != null) return;

        EnsureEnvironment();

        GameObject menuObj = new GameObject("MainMenuController");
        DontDestroyOnLoad(menuObj);
        Instance = menuObj.AddComponent<MainMenu>();
    }

    public static void EnsureEnvironment()
    {
        // 1. Destroy any flat placeholder AutoFloor plane or old PrototypeMap
        GameObject floor = GameObject.Find("AutoFloor");
        if (floor != null) Destroy(floor);
        GameObject oldPlat = GameObject.Find("ArenaPlatform");
        if (oldPlat != null) Destroy(oldPlat);
        GameObject oldProto = GameObject.Find("PrototypeMap") ?? GameObject.Find("Prototype Map");
        if (oldProto != null) Destroy(oldProto);

        // 2. Show the display-only Cloud Temple courtyard and hide the playable island.
        PigGame.EnsureLobbyLandscape(true);

        if (BlitzIslandGenerator.Instance != null && BlitzIslandGenerator.Instance.gameObject.activeSelf)
        {
            BlitzIslandGenerator.Instance.gameObject.SetActive(false);
        }
        else
        {
            GameObject islandObj = GameObject.Find("BlitzRoyaleIsland");
            if (islandObj != null && islandObj.activeSelf) islandObj.SetActive(false);
        }

        // 3. Ensure Directional Light exists
        Light[] lights = FindObjectsByType<Light>();
        if (lights.Length == 0)
        {
            GameObject lightObj = new GameObject("MainDirectionalLight");
            Light light = lightObj.AddComponent<Light>();
            light.type = LightType.Directional;
            light.color = new Color(1f, 0.96f, 0.90f);
            light.intensity = 1.3f;
            lightObj.transform.rotation = Quaternion.Euler(50f, -30f, 0f);
        }
    }

    private void Awake()
    {
        if (Instance == null) Instance = this;
        else if (Instance != this) { Destroy(gameObject); return; }

        PigCareer.Initialize();

        masterVol = PlayerPrefs.GetFloat("PigGame_MasterVolume", 1.0f);
        sfxVol = PlayerPrefs.GetFloat("PigGame_SfxVolume", 1.0f);
        cameraSensitivity = PlayerPrefs.GetFloat(PREF_SENSITIVITY, 1.0f);
        cameraFov = PlayerPrefs.GetFloat(PREF_FOV, RobloxCameraController.DefaultFieldOfView);
        ApplyFOV(cameraFov);

        // Apply saved FPS cap (default 60 FPS) & VSync so GPU/CPU never run uncapped at 99%!
        int savedFpsCap = PlayerPrefs.GetInt(PREF_FPS_CAP, 60);
        bool savedVsync = PlayerPrefs.GetInt(PREF_VSYNC, 0) == 1;
        ApplyFpsCapSetting(savedFpsCap, savedVsync);

        // Apply saved Windowed / Fullscreen preference if previously set
        if (PlayerPrefs.HasKey(PREF_WINDOW_MODE))
        {
            FullScreenMode savedMode = (FullScreenMode)PlayerPrefs.GetInt(PREF_WINDOW_MODE, (int)FullScreenMode.Windowed);
            if (savedMode == FullScreenMode.Windowed)
            {
                int w = PlayerPrefs.GetInt(PREF_WINDOW_W, 1600);
                int h = PlayerPrefs.GetInt(PREF_WINDOW_H, 900);
                Screen.fullScreenMode = FullScreenMode.Windowed;
                Screen.SetResolution(w, h, FullScreenMode.Windowed);
                Screen.fullScreen = false;
            }
        }

        DiscoverSkins();
        LoadEquippedPreference();
    }

    public static float GetCameraFOV()
    {
        return PlayerPrefs.GetFloat(PREF_FOV, RobloxCameraController.DefaultFieldOfView);
    }

    public static void ApplyFOV(float fov)
    {
        fov = Mathf.Clamp(fov, 50f, 110f);
        Camera[] cams = FindObjectsByType<Camera>();
        foreach (var c in cams)
        {
            if (c == null) continue;
            RobloxCameraController controller = c.GetComponent<RobloxCameraController>();
            if (controller != null && controller.target != null) controller.SetFOV(fov);
            else c.fieldOfView = fov;
        }
    }

    private static bool s_HasPrewarmedFirstMatchAssets = false;

    private void Start()
    {
        PigRenderQuality.ApplySaved();   // saved graphics preset (device default on first launch)
        SetMenuCamera();
        SpawnPreviewPig();
        if (!s_HasPrewarmedFirstMatchAssets)
        {
            s_HasPrewarmedFirstMatchAssets = true;
            StartCoroutine(PrewarmFirstMatchAssetsCoroutine());
        }
    }

    private System.Collections.IEnumerator PrewarmFirstMatchAssetsCoroutine()
    {
        // Wait 2 frames so Main Menu UI renders immediately
        yield return null;
        yield return null;

        // 1. Pre-generate the Blitz Royale Island in the background while in the Main Menu (and keep it hidden until match starts!)
        if (currentState != MenuState.InGame)
        {
            try
            {
                BlitzIslandGenerator blitz = BlitzIslandGenerator.EnsureIslandExists();
                if (blitz != null && currentState != MenuState.InGame)
                {
                    blitz.gameObject.SetActive(false);
                }
            }
            catch {}
        }
        yield return null;

        // 2. Pre-warm Battle Bus & Celestial Angel Holy Shield ability templates into memory
        try
        {
            GameObject tmpBus = PigGame.LoadBattleBusModel();
            if (tmpBus != null) Destroy(tmpBus);
        }
        catch {}
        yield return null;

        try
        {
            GameObject tmpShield = PigGame.LoadAbilityModel("Celestial angel pig ability.glb");
            if (tmpShield != null) Destroy(tmpShield);
        }
        catch {}
        yield return null;

        try
        {
            GameObject tmpAngry = PigGame.LoadAbilityModel("angry pig.fbx");
            if (tmpAngry != null) Destroy(tmpAngry);
        }
        catch {}
        yield return null;

        // 3. Pre-warm each character skin template 1 per frame so clicking PLAY has zero model-parse hitch!
        if (skins != null)
        {
            for (int i = 0; i < skins.Count; i++)
            {
                if (currentState == MenuState.InGame) yield break;
                string path = skins[i].filePath;
                if (!string.IsNullOrEmpty(path))
                {
                    try
                    {
                        GameObject tmpPig = PigGame.LoadCharacterModel(path);
                        if (tmpPig != null) Destroy(tmpPig);
                    }
                    catch {}
                }
                yield return null;
            }
        }
    }

    private void DiscoverSkins()
    {
        skins.Clear();

        List<string> foundPaths = PigGame.GetAllSkinGlbPaths();

        foreach (string path in foundPaths)
        {
            string fileName = Path.GetFileName(path);
            SkinInfo info = new SkinInfo();
            info.filePath = path;
            info.fileName = fileName;

            string lower = fileName.ToLowerInvariant();
            if (lower.Contains("cowboy"))
            {
                info.displayName = "Sheriff Cowboy Pig";
                info.description = "Pick / Duelist • Isolates single targets and repositions fights with high agility and lasso utility; weaker raw damage.";
                info.abilityName = "Wild West Lasso";
                info.abilityDesc = $"Lashes a spinning lasso loop dealing {PigAbilityStats.LassoDamage:0} DMG and yanking rivals inward, or slingshots forward across {PigAbilityStats.LassoRange:0}m.";
                var sd = PigUltimateSettings.Get().showdown;
                info.ultimateName = sd.displayName;
                info.ultimateDesc = $"Lassoes the nearest enemy within {sd.searchRange:0}m into a 1v1 ring for {sd.duration:0}s that shrinks from {sd.startRadius:0}m to {sd.endRadius:0}m. Nobody else can enter and no damage crosses the ring. You deal +{sd.sheriffDamageBonus * 100f:0}% damage to your target inside.";
                info.rarity = "PICK / DUELIST"; // role label (rarity was removed in the competitive rebalance)
                info.rarityColor = new Color(0.96f, 0.64f, 0.14f); // Warm Sunset Amber
                ApplyStatRatings(info, PigFighter.GetStatRatings(PigAbilityType.WildWestLasso));
            }
            else if (lower.Contains("chris") || lower.Contains("xmas") || lower.Contains("holiday"))
            {
                info.displayName = "Holiday Blizzard Pig";
                info.description = "Zone Control • Zone-denial via blizzard slow and high armor; great at holding chokepoints, slow at chasing.";
                info.abilityName = "Holiday Present Mortar";
                info.abilityDesc = $"Fires a wrapped present straight at your crosshair that bursts into a {PigAbilityStats.PresentRadius:0.#}m blizzard blast on impact for {PigAbilityStats.PresentDamage:0} DMG.";
                var wo = PigUltimateSettings.Get().whiteout;
                info.ultimateName = wo.displayName;
                info.ultimateDesc = $"Summons a {wo.radius * 2f:0}m snow dome for {wo.duration:0}s: enemies inside are slowed {(1f - wo.enemySlowMultiplier) * 100f:0}%, half-blinded and take {wo.enemyDamagePerSecond:0} DMG/s; anyone still inside at the end is frozen for {wo.endFreezeSeconds:0.#}s. Squad: teammates inside aren't slowed and get {wo.allyFrostArmorReduction * 100f:0}% frost armor.";
                info.rarity = "ZONE CONTROL"; // role label (rarity was removed in the competitive rebalance)
                info.rarityColor = new Color(1.0f, 0.24f, 0.32f); // Candy Cane Crimson
                ApplyStatRatings(info, PigFighter.GetStatRatings(PigAbilityType.BlizzardSlam));
            }
            else if (lower.Contains("angel"))
            {
                info.displayName = "Celestial Angel Pig";
                info.description = "Support • Best sustain and repositioning via flight and healing, but weaker raw damage in a straight fight.";
                info.abilityName = "Divine Ascent & Holy Smite";
                info.abilityDesc = $"Soars skyward with feathered wings, then dive-bombs into a holy crater dealing {PigAbilityStats.HolySmiteDamage:0} AOE DMG.";
                var halo = PigUltimateSettings.Get().heavensHalo;
                info.ultimateName = halo.displayName;
                info.ultimateDesc = $"Drops a {halo.radius:0}m golden ring for {halo.duration:0}s: you and your squad inside heal {halo.healPerSecond:0} HP/s and take {halo.damageReduction * 100f:0}% less damage, and you survive one lethal hit at {halo.lethalSaveHP:0} HP. Squad: downed teammates who stay inside for {halo.reviveDelaySeconds:0.#}s are auto-revived.";
                info.rarity = "SUPPORT"; // role label (rarity was removed in the competitive rebalance)
                info.rarityColor = new Color(1.0f, 0.90f, 0.40f); // Luminescent Celestial Gold
                ApplyStatRatings(info, PigFighter.GetStatRatings(PigAbilityType.DivineAscent));
            }
            else if (lower.Contains("car_pig") || lower.Contains("carpig"))
            {
                info.displayName = "Hotrod Car Pig";
                info.description = "Mobility / Engage • Fastest pig in the game and the best at starting fights, but squishy when focused.";
                info.abilityName = "Turbo Nitro Ram";
                info.abilityDesc = $"Engages dual rocket thrusters at {PigAbilityStats.NitroSpeed:0} m/s for {PigAbilityStats.NitroDuration:0.#}s, dealing {PigAbilityStats.NitroRamDamage:0} ram DMG and smashing rivals across the arena.";
                var dd = PigUltimateSettings.Get().demolitionDerby;
                info.ultimateName = dd.displayName;
                info.ultimateDesc = $"Becomes an armored car for {dd.duration:0}s: drives at {dd.driveSpeed:0} m/s with a wide turning radius, rams deal {dd.ramDamage:0} DMG and launch enemies, and leaves a burning trail. Crashing into a wall stuns you for {dd.wallStunSeconds:0.#}s. Squad: one teammate can hold [F] to ride on the hood.";
                info.rarity = "MOBILITY / ENGAGE"; // role label (rarity was removed in the competitive rebalance)
                info.rarityColor = new Color(1.0f, 0.82f, 0.15f); // Gold
                ApplyStatRatings(info, PigFighter.GetStatRatings(PigAbilityType.NitroRam));
            }
            else if (lower.Contains("halloween"))
            {
                info.displayName = "Spooky Pumpkin Pig";
                info.description = "Burst • The biggest single-bomb burst in the game, backed by balanced ram force and durability.";
                info.abilityName = "Cursed Pumpkin Bomb";
                info.abilityDesc = $"Fires a pumpkin bomb straight at your crosshair that bursts on impact for {PigAbilityStats.PumpkinDamage:0} DMG (highest burst in the game).";
                var jb = PigUltimateSettings.Get().jackOBarrage;
                info.ultimateName = jb.displayName;
                info.ultimateDesc = $"Lobs {jb.bombCount} glowing bouncing pumpkin bombs at your aim point over {jb.fireDuration:0}s ({jb.damagePerBomb:0} DMG each, {jb.fuseSeconds:0.#}s fuse). You move slowly while firing. Squad: enemies hit take +{jb.vulnerabilityBonus * 100f:0}% damage from your teammates for {jb.vulnerabilityDuration:0}s.";
                info.rarity = "BURST"; // role label (rarity was removed in the competitive rebalance)
                info.rarityColor = new Color(0.78f, 0.45f, 1.0f); // Purple
                ApplyStatRatings(info, PigFighter.GetStatRatings(PigAbilityType.PumpkinBomb));
            }
            else if (lower.Contains("67pig") || lower.Contains("67_pig"))
            {
                info.displayName = "Agent 67 Pig";
                info.description = "Ranged / Recon • Perfectly balanced poke pick: 75 in every stat and no bad matchups.";
                info.abilityName = "Golden Apple Rocket";
                info.abilityDesc = $"Fires a reliable precision rocket on a {PigAbilityStats.PrimaryCooldown(PigAbilityType.AppleRocket):0.#}s cooldown dealing {PigAbilityStats.RocketDamage:0} DMG and knockback.";
                var sat = PigUltimateSettings.Get().satelliteStrike;
                info.ultimateName = sat.displayName;
                info.ultimateDesc = $"Marks every enemy within {sat.markRange:0}m through walls for {sat.markDuration:0}s (your squad sees the marks too), then aim and press %CONFIRM% / %ULT%: a red circle warns for {sat.warningDelay:0.#}s before an orbital laser deals {sat.damage:0} DMG in a {sat.radius:0}m radius. Charges in {PigUltimateSettings.Get().charge.passiveChargeSeconds:0}s, faster with damage & kills.";
                info.rarity = "RANGED / RECON"; // role label (rarity was removed in the competitive rebalance)
                info.rarityColor = new Color(0.2f, 0.85f, 1.0f); // Neon Cyan
                ApplyStatRatings(info, PigFighter.GetStatRatings(PigAbilityType.AppleRocket));
            }
            else if (lower.Contains("aqua"))
            {
                info.displayName = "Deep Sea Aqua Pig";
                info.description = "Knockback Bruiser • Armored brass diving suit and the biggest projectile knockback in the game — perfect for blasting rivals off rooftops and into the water; a little slow on land.";
                info.abilityName = "Tidal Bubble Torpedo";
                info.abilityDesc = $"Fires a brass-ringed water bubble that bursts into a {PigAbilityStats.BubbleRadius:0}m tidal splash dealing {PigAbilityStats.BubbleDamage:0} DMG with massive knockback.";
                var tsu = PigUltimateSettings.Get().tsunami;
                info.ultimateName = tsu.displayName;
                info.ultimateDesc = $"After a {tsu.windupSeconds:0.##}s wind-up, sends a {tsu.width:0}m-wide, {tsu.waveHeight:0.#}m-tall wave forward dealing {tsu.damage:0} DMG with the biggest knockback in the game. Only a double jump clears it! Squad: teammates it passes get +{(tsu.allySpeedBoostMultiplier - 1f) * 100f:0}% speed for {tsu.allySpeedBoostDuration:0}s.";
                info.rarity = "KNOCKBACK BRUISER"; // role label (rarity was removed in the competitive rebalance)
                info.rarityColor = new Color(0.25f, 0.78f, 1.0f); // Deep Ocean Aqua
                ApplyStatRatings(info, PigFighter.GetStatRatings(PigAbilityType.TidalBubble));
            }
            else if (lower.Contains("boss_pig") || lower.Contains("bosspig"))
            {
                info.displayName = "Big Boss Pig";
                info.description = "Tank / Anchor • The toughest pig on the island with a crushing multi-hit barrage, but the slowest.";
                info.abilityName = "Hostile Takeover";
                info.abilityDesc = $"Tosses a fan of {PigAbilityStats.MoneyBagCount} exploding money bags, each dealing {PigAbilityStats.MoneyBagDamage:0} blast DMG (up to {PigAbilityStats.MoneyBagDamage * PigAbilityStats.MoneyBagCount:0} if all hit one rival).";
                var un = PigUltimateSettings.Get().untouchable;
                info.ultimateName = un.displayName;
                info.ultimateDesc = $"For {un.duration:0}s: immune to knockback and slows, takes {un.damageReduction * 100f:0}% less damage, and melee hits knock enemies {un.tackleKnockbackMultiplier:0.#}x as far, and you move {un.moveSpeedBonus * 100f:0}% faster. Squad: teammates within {un.squadAuraRadius:0}m take {un.squadDamageReduction * 100f:0}% less damage.";
                info.rarity = "TANK / ANCHOR"; // role label (rarity was removed in the competitive rebalance)
                info.rarityColor = new Color(0.86f, 0.74f, 0.40f); // Old Money Gold
                ApplyStatRatings(info, PigFighter.GetStatRatings(PigAbilityType.HostileTakeover));
            }
            else if (lower.Contains("warpig") || lower.Contains("war_pig"))
            {
                info.displayName = "War Pig";
                info.description = "Armored suppression pig. Shreds anything that stays in the open with its back-mounted minigun, but it's slow to chase and vulnerable while spinning up.";
                info.abilityName = "Shoulder Minigun";
                info.abilityDesc = $"Hold to fire: {PigWarPigSettings.MinigunSpinUp:0.#}s spin-up, then {PigWarPigSettings.MinigunFireRate:0} rounds/s for up to {PigWarPigSettings.MinigunMaxFireTime:0.#}s ({PigWarPigSettings.MinigunDamagePerRound:0} DMG each, {PigWarPigSettings.MinigunDamagePerRound * PigWarPigSettings.MinigunFireRate * PigWarPigSettings.MinigunMaxFireTime:0} max). {PigWarPigSettings.MinigunRange:0}m range, spread grows as you hold. You move {(1f - PigWarPigSettings.MinigunMoveMultiplier) * 100f:0}% slower while it spins. {PigWarPigSettings.MinigunCooldown:0}s cooldown after it stops.";
                var sg = PigUltimateSettings.Get().siegeMode;
                info.ultimateName = sg.displayName;
                info.ultimateDesc = $"Plants its legs for {sg.duration:0}s and becomes a turret: can't move but aims freely, and the minigun fires while %ULT% or %TACKLE% is held at {sg.fireRateMultiplier:0.#}x rate with {sg.range:0}m range and no overheat. Immune to knockback and takes {sg.frontDamageReduction * 100f:0}% less damage from the front. Squad: teammates within {sg.squadRadius:0}m behind it take {sg.squadDamageReduction * 100f:0}% less damage.";
                info.rarity = "SUPPRESSION / JUGGERNAUT"; // role label
                info.rarityColor = new Color(0.62f, 0.66f, 0.42f); // Olive Drab
                ApplyStatRatings(info, PigFighter.GetStatRatings(PigAbilityType.MinigunSuppression));
            }
            else if (lower.Contains("shaded_pig") || lower.Contains("shadedpig"))
            {
                info.displayName = "Classic Shaded Pig";
                info.description = "Tank / Sustain • Ground-pound tank that heals in its own mud; high armor and power, but low speed and agility.";
                info.abilityName = "Mega Belly Slam";
                info.abilityDesc = $"Deals {PigAbilityStats.BellySlamDamage:0} AOE ground-pound DMG to everything around you.";
                info.ultimateName = "Angry Pig";
                info.ultimateDesc = $"Transforms into the Angry Pig for {PigFighter.ULT_DURATION:0}s: +{PigFighter.ANGRY_PIG_BONUS_HP:0} HP and +{(PigFighter.ANGRY_PIG_DAMAGE_MULTIPLIER - 1f) * 100f:0}% damage on every attack. Charges in {PigUltimateSettings.Get().charge.passiveChargeSeconds:0}s, faster with damage & kills.";
                info.rarity = "TANK / SUSTAIN"; // role label (rarity was removed in the competitive rebalance)
                info.rarityColor = new Color(0.4f, 0.95f, 0.70f); // Mint Green
                ApplyStatRatings(info, PigFighter.GetStatRatings(PigAbilityType.BellySlam));
            }
            else
            {
                string cleanName = Path.GetFileNameWithoutExtension(fileName).Replace('_', ' ').Replace('-', ' ');
                info.displayName = System.Globalization.CultureInfo.CurrentCulture.TextInfo.ToTitleCase(cleanName);
                info.description = "Combat-ready 3D warrior pig discovered in sector storage.";
                info.abilityName = "Mega Belly Slam";
                info.abilityDesc = "Launches skyward and creates a devastating 360° ground seismic shockwave.";
                info.rarity = "ALL-ROUNDER";
                info.rarityColor = new Color(0.2f, 0.85f, 1.0f);
                ApplyStatRatings(info, PigFighter.GetStatRatings(PigAbilityType.BellySlam));
            }

            ApplySecondaryAbilityInfo(info, lower);
            skins.Add(info);
        }

        if (skins.Count == 0)
        {
            skins.Add(new SkinInfo
            {
                displayName = "Classic Pig",
                description = "Default arena challenger.",
                abilityName = "Mega Belly Slam",
                abilityDesc = "Ground shockwave attack.",
                rarity = "TANK / SUSTAIN",
                rarityColor = new Color(0.4f, 0.95f, 0.70f),
                speedRating = 60f,
                powerRating = 85f,
                agilityRating = 60f,
                armorRating = 95f,
                filePath = "",
                fileName = "classic"
            });
        }
    }

    /// <summary>Copies a pig's 300-point competitive ratings (defined in PigFighter.GetStatRatings) onto its Locker card.</summary>
    private static void ApplyStatRatings(SkinInfo info, PigFighter.PigStatRatings r)
    {
        info.speedRating = r.speed;
        info.powerRating = r.ramForce;
        info.agilityRating = r.agility;
        info.armorRating = r.durability;
    }

    /// <summary>Fills in each pig's [E] ability name/description for the Locker and Codex.</summary>
    private static void ApplySecondaryAbilityInfo(SkinInfo info, string lowerFileName)
    {
        string l = lowerFileName ?? "";
        if (l.Contains("angel"))
        { info.secondaryName = "Holy Shield"; info.secondaryDesc = $"Summons a radiant barrier for {PigAbilityStats.HolyShieldDuration:0.#}s that blocks {(1f - PigAbilityStats.HolyShieldDamageTaken) * 100f:0}% of damage and knockback, and regenerates {PigFighter.HOLY_SHIELD_REGEN_PER_SEC:0.#} HP/s (~{PigFighter.HOLY_SHIELD_REGEN_PER_SEC * PigAbilityStats.HolyShieldDuration:0} HP) while it lasts. Teammates within {PigFighter.HOLY_SHIELD_TEAM_HEAL_RADIUS:0} m heal at the same rate. {PigAbilityStats.SecondaryCooldown(PigAbilityType.DivineAscent):0.#}s cooldown."; }
        else if (l.Contains("cowboy"))
        { info.secondaryName = "Quick-Draw Dodge Roll"; info.secondaryDesc = $"Rolls fast in the direction you're moving and dodges ALL damage for the first {PigFighter.DODGE_INVULN_SECONDS:0.##}s. {PigAbilityStats.SecondaryCooldown(PigAbilityType.WildWestLasso):0.#}s cooldown."; }
        else if (l.Contains("chris") || l.Contains("xmas") || l.Contains("holiday"))
        { info.secondaryName = "Ice Wall"; info.secondaryDesc = $"Raises a big solid wall of ice ({PigAbilityStats.IceWallWidth:0}m wide) in front of you for {PigAbilityStats.IceWallDuration:0}s that blocks pigs, projectiles and minigun fire. {PigAbilityStats.SecondaryCooldown(PigAbilityType.BlizzardSlam):0.#}s cooldown."; }
        else if (l.Contains("car_pig") || l.Contains("carpig"))
        { info.secondaryName = "Oil Slick"; info.secondaryDesc = $"Dumps an oil puddle behind you for {PigAbilityStats.OilDuration:0}s; enemies who touch it spin out with no control for {PigAbilityStats.OilSpinOut:0.#}s. {PigAbilityStats.SecondaryCooldown(PigAbilityType.NitroRam):0.#}s cooldown."; }
        else if (l.Contains("halloween"))
        { info.secondaryName = "Phantom Phase"; info.secondaryDesc = $"Turns ghostly for {PigAbilityStats.PhaseDuration:0.#}s: takes no damage and passes straight through other pigs. {PigAbilityStats.SecondaryCooldown(PigAbilityType.PumpkinBomb):0.#}s cooldown."; }
        else if (l.Contains("67pig") || l.Contains("67_pig"))
        { info.secondaryName = "Recon Pulse"; info.secondaryDesc = $"Radar sweep that marks every enemy within {PigFighter.RECON_RANGE:0}m on your screen and minimap (through walls) for {PigFighter.RECON_DURATION:0}s. Marked enemies take +{PigFighter.RECON_MARK_DAMAGE_BONUS * 100f:0}% damage from everyone and are warned they've been scanned. {PigAbilityStats.SecondaryCooldown(PigAbilityType.AppleRocket):0.#}s cooldown."; }
        else if (l.Contains("aqua"))
        { info.secondaryName = "Riptide Dash"; info.secondaryDesc = $"Surges forward on a wave, shoving enemies aside for {PigAbilityStats.RiptideDamage:0} DMG with knockback. {PigAbilityStats.SecondaryCooldown(PigAbilityType.TidalBubble):0.#}s cooldown."; }
        else if (l.Contains("boss_pig") || l.Contains("bosspig"))
        { info.secondaryName = "Hired Goons"; info.secondaryDesc = $"Calls in {PigAbilityStats.GoonCount} bodyguard pigs for {PigAbilityStats.GoonDuration:0}s that chase down and punch nearby enemies ({PigAbilityStats.GoonPunchDamage:0} DMG per hit). {PigAbilityStats.SecondaryCooldown(PigAbilityType.HostileTakeover):0.#}s cooldown."; }
        else if (l.Contains("warpig") || l.Contains("war_pig"))
        { info.secondaryName = "Swarm Rockets"; info.secondaryDesc = $"Fires {PigWarPigSettings.SwarmRocketCount} rockets from the barrels, {PigWarPigSettings.SwarmLaunchInterval:0.##}s apart. Hold to steer them onto your crosshair for up to {PigWarPigSettings.SwarmSteerTime:0.#}s (they curve, they don't snap). {PigWarPigSettings.SwarmDamage:0} DMG each with a {PigWarPigSettings.SwarmBlastRadius:0.#}m blast ({PigWarPigSettings.SwarmDamage * PigWarPigSettings.SwarmRocketCount:0} if all hit). Walk only while steering. Parryable. {PigWarPigSettings.SwarmCooldown:0}s cooldown after the last rocket."; }
        else
        { info.secondaryName = "Mud Wallow"; info.secondaryDesc = $"Drops a mud pit for {PigAbilityStats.MudDuration:0}s that slows enemies inside by {(1f - PigAbilityStats.MudSlowMultiplier) * 100f:0}% and heals you +{PigAbilityStats.MudHealPerSecond:0} HP/s while you stand in it. {PigAbilityStats.SecondaryCooldown(PigAbilityType.BellySlam):0.#}s cooldown."; }
    }

    private void LoadEquippedPreference()
    {
        string savedName = PlayerPrefs.GetString(PREF_EQUIPPED_SKIN, "");
        if (!string.IsNullOrEmpty(savedName))
        {
            for (int i = 0; i < skins.Count; i++)
            {
                if (skins[i].fileName == savedName)
                {
                    equippedSkinIndex = i;
                    previewSkinIndex = i;
                    return;
                }
            }
        }
        equippedSkinIndex = 0;
        previewSkinIndex = 0;
    }

    private void SaveEquippedPreference()
    {
        if (equippedSkinIndex >= 0 && equippedSkinIndex < skins.Count)
        {
            PlayerPrefs.SetString(PREF_EQUIPPED_SKIN, skins[equippedSkinIndex].fileName);
            PlayerPrefs.Save();
        }
    }

    private void Update()
    {
        if (currentState == MenuState.Settings) ProcessSettingsRebindInput();
        bool toggleFullscreenPressed = false;
        bool playPressed = false;
        bool mouseLeftDown = false;
        bool mouseLeftUp = false;
        bool mouseLeftHeld = false;
        Vector2 mousePos = Vector2.zero;
        bool hasMousePos = false;

#if ENABLE_INPUT_SYSTEM
        var kb = Keyboard.current;
        if (kb != null)
        {
            if (kb.f11Key.wasPressedThisFrame ||
                (kb.altKey.isPressed && (kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame)) ||
                ((kb.ctrlKey.isPressed || (kb.leftMetaKey != null && kb.leftMetaKey.isPressed) || (kb.rightMetaKey != null && kb.rightMetaKey.isPressed)) && kb.fKey.wasPressedThisFrame))
            {
                toggleFullscreenPressed = true;
            }

            if (currentState == MenuState.Play)
            {
                if (kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame || kb.spaceKey.wasPressedThisFrame)
                {
                    playPressed = true;
                }
            }
        }

        var mouse = Mouse.current;
        if (mouse != null)
        {
            mouseLeftDown = mouse.leftButton.wasPressedThisFrame;
            mouseLeftUp = mouse.leftButton.wasReleasedThisFrame;
            mouseLeftHeld = mouse.leftButton.isPressed;
            mousePos = mouse.position.ReadValue();
            hasMousePos = true;
        }
        else if (UnityEngine.InputSystem.Touchscreen.current != null)
        {
            var touch = UnityEngine.InputSystem.Touchscreen.current.primaryTouch;
            mouseLeftDown = touch.press.wasPressedThisFrame;
            mouseLeftUp = touch.press.wasReleasedThisFrame;
            mouseLeftHeld = touch.press.isPressed;
            mousePos = touch.position.ReadValue();
            hasMousePos = true;
        }
#endif

        // Legacy Input fallback wrapped in try/catch to never throw InvalidOperationException
        try
        {
            if (!toggleFullscreenPressed)
            {
                if (Input.GetKeyDown(KeyCode.F11) ||
                    ((Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt)) && Input.GetKeyDown(KeyCode.Return)) ||
                    ((Input.GetKey(KeyCode.LeftCommand) || Input.GetKey(KeyCode.RightCommand) || Input.GetKey(KeyCode.LeftControl)) && Input.GetKeyDown(KeyCode.F)))
                {
                    toggleFullscreenPressed = true;
                }
            }

            if (!playPressed && currentState == MenuState.Play)
            {
                if (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter) || Input.GetKeyDown(KeyCode.Space))
                {
                    playPressed = true;
                }
            }

            if (!hasMousePos)
            {
                mousePos = Input.mousePosition;
                hasMousePos = true;
                mouseLeftDown = Input.GetMouseButtonDown(0);
                mouseLeftUp = Input.GetMouseButtonUp(0);
                mouseLeftHeld = Input.GetMouseButton(0);
            }
        }
        catch (System.Exception) {}

        if (toggleFullscreenPressed)
        {
            ToggleFullscreen();
        }

        // Typing in a text field (e.g. a name with a space, or Enter to confirm) must not start a match / toggle Ready
        if (GUIUtility.keyboardControl != 0)
        {
            playPressed = false;
        }

        if (currentState != MenuState.InGame)
        {
            if (playPressed && currentState == MenuState.Play)
            {
                StartGameWithEquippedSkin();
                return;
            }

            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;

            // Handle Mouse Drag on the 3D Stage
            if (mouseLeftDown && hasMousePos)
            {
                if (mousePos.x > Screen.width * 0.35f && mousePos.x < Screen.width * 0.70f && mousePos.y < Screen.height - 65f)
                {
                    isDraggingPreview = true;
                    lastMousePos = mousePos;
                }
            }
            else if (mouseLeftUp)
            {
                isDraggingPreview = false;
            }

            if (isDraggingPreview && mouseLeftHeld && hasMousePos)
            {
                float deltaX = mousePos.x - lastMousePos.x;
                previewRotation -= deltaX * 0.75f;
                lastMousePos = mousePos;
            }
            else if (currentState == MenuState.Locker)
            {
                // In Locker: smooth continuous turntable rotation to inspect the pig & rarity aura!
                previewRotation += 38f * Time.deltaTime;
            }
            else if (currentState == MenuState.Play)
            {
                // In Play tab: smoothly face forward towards the camera (180 deg)
                previewRotation = Mathf.LerpAngle(previewRotation, 180f, Time.deltaTime * 6f);
            }

            if (menuPreviewPig == null)
            {
                EnsureEnvironment();
                SetMenuCamera();
                SpawnPreviewPig();
            }

            if (menuPreviewPig != null)
            {
                // Idle breathing & floating
                float bob = Mathf.Sin(Time.time * 2.8f) * 0.04f;
                Vector3 p = menuPreviewPig.transform.position;
                p.y = previewBaseY + bob;
                menuPreviewPig.transform.position = p;
                menuPreviewPig.transform.rotation = Quaternion.Euler(0f, previewRotation, 0f);
            }

            // Synchronize Fortnite-style 3D Party Members on the Main Menu stage!
            SyncPartyLobbyPreviewPigs();
        }
    }

    private float previewBaseY = 0f;

    private class PartyMemberPreviewSlot
    {
        public ushort userIndex;
        public string playerName;
        public string skinFileName;
        public bool isHost;
        public bool isReady;
        public GameObject pigRoot;
        public GameObject pedestalObj;
        public Vector3 basePosition;
        public float baseYaw;
    }

    private readonly List<PartyMemberPreviewSlot> partyPreviewSlots = new List<PartyMemberPreviewSlot>();

    // Wide Fortnite-style Squad Stage Offsets around center pedestal (0, 0, 0)
    // Center pedestal diameter is 3.2m (radius 1.6m) and party pedestals are 2.6m (radius 1.3m),
    // so each slot has >3.3m spacing with zero overlap and a clean V-formation behind the leader.
    private static readonly Vector3[] PARTY_STAGE_OFFSETS = new Vector3[]
    {
        new Vector3( 3.25f, 0f, 1.15f),
        new Vector3(-3.25f, 0f, 1.15f),
        new Vector3( 5.85f, 0f, 2.35f),
        new Vector3(-5.85f, 0f, 2.35f),
        new Vector3( 2.10f, 0f, 3.35f),
        new Vector3(-2.10f, 0f, 3.35f)
    };

    private static readonly float[] PARTY_STAGE_YAWS = new float[]
    {
        196f,
        164f,
        204f,
        156f,
        190f,
        170f
    };

    private void SyncPartyLobbyPreviewPigs()
    {
        PigMultiplayerController net = PigMultiplayerController.Instance;
        bool showPartyOnStage = (net != null && net.InRoom && currentState != MenuState.InGame && currentState != MenuState.Locker && net.lobbyPlayers.Count > 1);

        if (!showPartyOnStage)
        {
            if (partyPreviewSlots.Count > 0)
            {
                CleanupPartyMemberPreviews();
                SetMenuCamera();
            }
            return;
        }

        ushort myIdx = net.LocalUserIndex;
        string myName = net.localPlayerName ?? "";
        List<PigMultiplayerController.NetworkPlayerEntry> remoteMembers = new List<PigMultiplayerController.NetworkPlayerEntry>();
        HashSet<ushort> seenIndices = new HashSet<ushort>();
        HashSet<string> seenNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        for (int i = 0; i < net.lobbyPlayers.Count; i++)
        {
            var entry = net.lobbyPlayers[i];
            if (entry == null) continue;
            if (entry.index == myIdx) continue;
            // Guard against shadow/clone entries of local player or duplicate remote entries
            if (net.IsHost && entry.isHost) continue;
            if (!seenIndices.Add(entry.index)) continue;
            string key = $"{entry.index}_{entry.name}";
            if (!seenNames.Add(key)) continue;

            remoteMembers.Add(entry);
        }

        // Deterministic sort by user index so party members stay anchored to their assigned pedestal
        remoteMembers.Sort((a, b) => a.index.CompareTo(b.index));

        // Remove slots for players who left the party
        bool countChanged = false;
        for (int i = partyPreviewSlots.Count - 1; i >= 0; i--)
        {
            ushort slotUser = partyPreviewSlots[i].userIndex;
            if (!remoteMembers.Exists(r => r.index == slotUser))
            {
                if (partyPreviewSlots[i].pigRoot != null) Destroy(partyPreviewSlots[i].pigRoot);
                if (partyPreviewSlots[i].pedestalObj != null) Destroy(partyPreviewSlots[i].pedestalObj);
                partyPreviewSlots.RemoveAt(i);
                countChanged = true;
            }
        }

        const float groundY = 0f;

        // Add or update slots for each remote party member
        for (int i = 0; i < remoteMembers.Count; i++)
        {
            var member = remoteMembers[i];
            string desiredSkin = !string.IsNullOrEmpty(member.skinPath)
                ? Path.GetFileName(member.skinPath.Replace('\\', '/'))
                : ((skins.Count > 0) ? skins[0].fileName : "");

            PartyMemberPreviewSlot slot = partyPreviewSlots.Find(s => s.userIndex == member.index);
            Vector3 offset = PARTY_STAGE_OFFSETS[i % PARTY_STAGE_OFFSETS.Length];
            float yaw = PARTY_STAGE_YAWS[i % PARTY_STAGE_YAWS.Length];
            Vector3 slotWorldPos = new Vector3(offset.x, groundY + 0.15f, offset.z);

            if (slot == null)
            {
                slot = new PartyMemberPreviewSlot
                {
                    userIndex = member.index,
                    playerName = member.name,
                    skinFileName = desiredSkin,
                    isHost = member.isHost,
                    isReady = member.isReady,
                    basePosition = slotWorldPos,
                    baseYaw = yaw
                };
                SpawnPartyMemberModel(slot, groundY);
                partyPreviewSlots.Add(slot);
                countChanged = true;
            }
            else
            {
                slot.playerName = member.name;
                slot.isHost = member.isHost;
                slot.isReady = member.isReady;
                slot.basePosition = slotWorldPos;
                slot.baseYaw = yaw;

                if (slot.pedestalObj != null)
                {
                    slot.pedestalObj.transform.position = new Vector3(slotWorldPos.x, groundY - 0.12f, slotWorldPos.z);
                }

                // Live skin update: if the party member changed their skin in the Locker, rebuild their 3D model immediately!
                if (!string.Equals(slot.skinFileName, desiredSkin, StringComparison.OrdinalIgnoreCase) || slot.pigRoot == null)
                {
                    slot.skinFileName = desiredSkin;
                    SpawnPartyMemberModel(slot, groundY);
                }
            }

            // Animate gentle idle bobbing for party member
            if (slot.pigRoot != null)
            {
                float bob = Mathf.Sin(Time.time * 2.8f + (i + 1) * 1.3f) * 0.04f;
                slot.pigRoot.transform.position = new Vector3(slot.basePosition.x, slot.basePosition.y + bob, slot.basePosition.z);
                slot.pigRoot.transform.rotation = Quaternion.Euler(0f, slot.baseYaw, 0f);
            }
        }

        if (countChanged)
        {
            SetMenuCamera();
        }
    }

    private void SpawnPartyMemberModel(PartyMemberPreviewSlot slot, float groundY)
    {
        if (slot == null) return;
        if (slot.pigRoot != null)
        {
            Destroy(slot.pigRoot);
            slot.pigRoot = null;
        }

        if (slot.pedestalObj == null)
        {
            slot.pedestalObj = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            slot.pedestalObj.name = $"PartyPedestal_{slot.userIndex}";
            slot.pedestalObj.transform.position = new Vector3(slot.basePosition.x, groundY - 0.12f, slot.basePosition.z);
            slot.pedestalObj.transform.localScale = new Vector3(2.6f, 0.18f, 2.6f);
            Destroy(slot.pedestalObj.GetComponent<Collider>());
            slot.pedestalObj.GetComponent<Renderer>().material = PigGame.MakeMaterial(new Color(0.10f, 0.12f, 0.18f), null, 0.4f);

            GameObject ring = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            ring.name = "PartyPedestalNeonRing";
            ring.transform.SetParent(slot.pedestalObj.transform, false);
            ring.transform.localPosition = new Vector3(0f, 0.52f, 0f);
            ring.transform.localScale = new Vector3(1.03f, 0.05f, 1.03f);
            Destroy(ring.GetComponent<Collider>());
            Color ringCol = slot.isHost ? new Color(1f, 0.88f, 0.15f) : new Color(0.2f, 0.95f, 0.55f);
            ring.GetComponent<Renderer>().material = PigGame.MakeMaterial(ringCol, null, 0.98f);
        }

        string resolvedPath = slot.skinFileName;
        if (string.IsNullOrEmpty(resolvedPath) && skins.Count > 0)
        {
            resolvedPath = skins[0].filePath;
        }

        GameObject loadedGlb = !string.IsNullOrEmpty(resolvedPath) ? PigGame.LoadGlbFromPath(resolvedPath) : null;

        slot.pigRoot = new GameObject($"PartyPreviewPig_{slot.userIndex}_{slot.playerName}");
        slot.pigRoot.transform.position = Vector3.zero;
        slot.pigRoot.transform.rotation = Quaternion.identity;

        if (loadedGlb != null)
        {
            loadedGlb.transform.SetParent(slot.pigRoot.transform, false);
            loadedGlb.transform.localPosition = Vector3.zero;
            loadedGlb.transform.localRotation = Quaternion.identity;

            Bounds b = PigGame.GetModelBounds(loadedGlb);
            float maxDim = Mathf.Max(b.size.x, b.size.y, b.size.z);
            if (maxDim > 0.0001f) loadedGlb.transform.localScale = Vector3.one * (2.40f / maxDim);

            b = PigGame.GetModelBounds(loadedGlb);
            loadedGlb.transform.localPosition = new Vector3(-b.center.x, -b.min.y, -b.center.z);
        }
        else
        {
            GameObject sphere = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            sphere.transform.SetParent(slot.pigRoot.transform, false);
            sphere.transform.localPosition = new Vector3(0f, 1.0f, 0f);
            sphere.GetComponent<Renderer>().material = PigGame.MakeMaterial(new Color(0.85f, 0.70f, 0.61f));
        }

        slot.pigRoot.transform.position = slot.basePosition;
        slot.pigRoot.transform.rotation = Quaternion.Euler(0f, slot.baseYaw, 0f);
    }

    public void CleanupPartyMemberPreviews()
    {
        for (int i = 0; i < partyPreviewSlots.Count; i++)
        {
            if (partyPreviewSlots[i].pigRoot != null) Destroy(partyPreviewSlots[i].pigRoot);
            if (partyPreviewSlots[i].pedestalObj != null) Destroy(partyPreviewSlots[i].pedestalObj);
        }
        partyPreviewSlots.Clear();

        // Also sweep any orphaned PartyPreviewPig_* or PartyPedestal_* objects so shadow/clone pigs never linger
        GameObject[] allRoots = UnityEngine.SceneManagement.SceneManager.GetActiveScene().GetRootGameObjects();
        for (int i = 0; i < allRoots.Length; i++)
        {
            GameObject go = allRoots[i];
            if (go != null && (go.name.StartsWith("PartyPreviewPig_") || go.name.StartsWith("PartyPedestal_")))
            {
                Destroy(go);
            }
        }
    }

    private void SetMenuCamera()
    {
        Camera cam = Camera.main;
        if (cam == null) cam = FindAnyObjectByType<Camera>();
        if (cam == null)
        {
            GameObject camObj = new GameObject("Main Camera");
            camObj.tag = "MainCamera";
            cam = camObj.AddComponent<Camera>();
            camObj.AddComponent<AudioListener>();
        }

        if (cam != null)
        {
            cam.enabled = true;
            cam.gameObject.SetActive(true);
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.38f, 0.68f, 0.98f, 1f);

            RobloxCameraController camCtrl = cam.GetComponent<RobloxCameraController>();
            if (camCtrl != null)
            {
                camCtrl.target = null;
                camCtrl.isTrackingBus = false;
            }

            const float groundY = 0f;

            // Pull camera back when party members are standing on stage so the full spaced-out Fortnite squad
            // and the Cloud Temple backdrop are cleanly framed!
            bool hasPartyOnStage = (partyPreviewSlots.Count > 0 && currentState != MenuState.Locker);
            if (hasPartyOnStage)
            {
                float zBack = partyPreviewSlots.Count > 2 ? -7.25f : -6.25f;
                float yUp = partyPreviewSlots.Count > 2 ? 1.95f : 1.72f;
                cam.transform.position = new Vector3(0f, groundY + yUp, zBack);
                cam.transform.LookAt(new Vector3(0f, groundY + 1.18f, 0.85f));
            }
            else
            {
                cam.transform.position = new Vector3(0f, groundY + 1.48f, -4.55f);
                cam.transform.LookAt(new Vector3(0f, groundY + 1.12f, 0.25f));
            }
        }
    }

    private void SpawnPreviewPig()
    {
        if (menuPreviewPig != null)
        {
            Destroy(menuPreviewPig);
            menuPreviewPig = null;
        }

        if (skins.Count == 0) return;

        const float groundY = 0f;
        previewBaseY = groundY + 0.15f;

        // 1. Create or reposition Cyber Pedestal at the exact center (0, 0)
        if (cyberPedestal == null)
        {
            cyberPedestal = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            cyberPedestal.name = "MenuCyberPedestal";
            cyberPedestal.transform.position = new Vector3(0f, groundY - 0.12f, 0f);
            cyberPedestal.transform.localScale = new Vector3(3.2f, 0.2f, 3.2f);
            Destroy(cyberPedestal.GetComponent<Collider>());
            cyberPedestal.GetComponent<Renderer>().material = PigGame.MakeMaterial(new Color(0.10f, 0.12f, 0.18f), null, 0.4f);

            GameObject ring = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            ring.name = "PedestalNeonRing";
            ring.transform.SetParent(cyberPedestal.transform, false);
            ring.transform.localPosition = new Vector3(0f, 0.52f, 0f);
            ring.transform.localScale = new Vector3(1.03f, 0.05f, 1.03f);
            Destroy(ring.GetComponent<Collider>());
            ring.GetComponent<Renderer>().material = PigGame.MakeMaterial(new Color(0f, 0.95f, 1f), null, 0.98f);
        }
        else
        {
            cyberPedestal.transform.position = new Vector3(0f, groundY - 0.12f, 0f);
        }

        // 2. Instantiate 3D Preview Pig in middle of platform
        string glbPath = skins[previewSkinIndex].filePath;
        GameObject loadedGlb = null;
        if (!string.IsNullOrEmpty(glbPath))
            loadedGlb = PigGame.LoadGlbFromPath(glbPath);

        menuPreviewPig = new GameObject("MenuPreviewPig");
        menuPreviewPig.transform.position = Vector3.zero;
        menuPreviewPig.transform.rotation = Quaternion.identity;

        if (loadedGlb != null)
        {
            loadedGlb.transform.SetParent(menuPreviewPig.transform, false);
            loadedGlb.transform.localPosition = Vector3.zero;
            loadedGlb.transform.localRotation = Quaternion.identity;

            Bounds b = PigGame.GetModelBounds(loadedGlb);
            float maxDim = Mathf.Max(b.size.x, b.size.y, b.size.z);
            if (maxDim > 0.0001f) loadedGlb.transform.localScale = Vector3.one * (2.6f / maxDim);

            b = PigGame.GetModelBounds(loadedGlb);
            loadedGlb.transform.localPosition = new Vector3(-b.center.x, -b.min.y, -b.center.z);
        }
        else
        {
            GameObject sphere = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            sphere.transform.SetParent(menuPreviewPig.transform, false);
            sphere.transform.localPosition = new Vector3(0f, 1.0f, 0f);
            sphere.GetComponent<Renderer>().material = PigGame.MakeMaterial(new Color(0.85f, 0.70f, 0.61f));
        }

        menuPreviewPig.transform.position = new Vector3(0f, previewBaseY, 0f);
        menuPreviewPig.transform.rotation = Quaternion.Euler(0f, previewRotation, 0f);

        // 3. Attach / Update Rarity Aura
        UpdatePreviewAura();
    }

    private void UpdatePreviewAura()
    {
        if (menuPreviewPig == null || skins.Count == 0) return;

        SkinInfo skin = skins[previewSkinIndex];
        if (activeAura == null)
        {
            activeAura = PigAbilityVisuals.AttachRarityAura(menuPreviewPig, skin.rarityColor, skin.rarity);
        }
        else
        {
            activeAura.transform.SetParent(menuPreviewPig.transform, false);
            activeAura.transform.localPosition = Vector3.zero;
            activeAura.UpdateColor(skin.rarityColor, skin.rarity);
        }

        if (activeAura != null)
        {
            activeAura.gameObject.SetActive(currentState == MenuState.Locker);
        }
    }

    public void CleanupMenuPreviewPig()
    {
        if (menuPreviewPig != null)
        {
            Destroy(menuPreviewPig);
            menuPreviewPig = null;
        }
        if (cyberPedestal != null)
        {
            Destroy(cyberPedestal);
            cyberPedestal = null;
        }
        if (activeAura != null)
        {
            Destroy(activeAura.gameObject);
            activeAura = null;
        }
        CleanupPartyMemberPreviews();
        PigGame.EnsureLobbyLandscape(false);

        GameObject floor = GameObject.Find("AutoFloor");
        if (floor != null) Destroy(floor);
    }

    public void StartGameWithEquippedSkin()
    {
        SoundManager.PlayButtonClick();

        // If in a multiplayer party, only the Host can start the match! Non-hosts toggle Ready status.
        if (PigMultiplayerController.Instance != null && PigMultiplayerController.Instance.InRoom)
        {
            if (PigMultiplayerController.Instance.IsHost)
            {
                PigMultiplayerController.Instance.StartMatch();
            }
            else
            {
                PigMultiplayerController.Instance.ToggleReady();
            }
            return;
        }

        CleanupMenuPreviewPig();

        string skinPath = (equippedSkinIndex >= 0 && equippedSkinIndex < skins.Count)
            ? skins[equippedSkinIndex].filePath
            : "";

        try
        {
            activePigPlayer = PigGame.StartGame(skinPath, selectedPartyMode, fillAi);
            currentState = MenuState.InGame;
        }
        catch (Exception ex)
        {
            Debug.LogError("Error starting match: " + ex);
        }
    }

    private static bool InParty => PigMultiplayerController.Instance != null && PigMultiplayerController.Instance.InRoom;

    /// <summary>Offline training as the given pig. Doesn't change the equipped pig.</summary>
    public void StartTraining(int skinIndex)
    {
        if (InParty) return;   // training is offline only
        SoundManager.PlayButtonClick();
        CleanupMenuPreviewPig();
        string skinPath = (skinIndex >= 0 && skinIndex < skins.Count) ? skins[skinIndex].filePath : "";
        try
        {
            activePigPlayer = PigGame.StartTraining(skinPath);
            currentState = MenuState.InGame;
        }
        catch (Exception ex)
        {
            Debug.LogError("Error starting training: " + ex);
        }
    }

    public void RefreshSkinsAfterLiveUpdate()
    {
        try
        {
            PigGame.ClearModelAndTextureCaches();
            DiscoverSkins();
            if (currentState != MenuState.InGame)
            {
                SpawnPreviewPig();
                SyncPartyLobbyPreviewPigs();
            }
        }
        catch {}
    }

    public static void ReturnToMenu()
    {
        Time.timeScale = 1.0f;
        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;

        if (Instance == null)
        {
            Instance = FindAnyObjectByType<MainMenu>(FindObjectsInactive.Include);
        }
        if (Instance != null)
        {
            if (!Instance.gameObject.activeSelf) Instance.gameObject.SetActive(true);
            Instance.HandleReturnToMenu();
        }
    }

    private void HandleReturnToMenu()
    {
        // Set state and unlock cursor FIRST so even if any model/scene cleanup step throws on another Mac,
        // the player is ALWAYS immediately returned to the Main Menu Lobby and never trapped in-game!
        Time.timeScale = 1.0f;
        currentState = MenuState.Play;
        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;

        try
        {
            if (PigMultiplayerController.Instance != null && PigMultiplayerController.Instance.InRoom)
            {
                if (PigMultiplayerController.Instance.IsHost && PigMultiplayerController.Instance.isInMatch)
                {
                    PigMultiplayerController.Instance.SendReturnToLobby();
                }
                else
                {
                    PigMultiplayerController.Instance.isInMatch = false;
                }
            }
        }
        catch {}

        try
        {
            if (PigGame.Instance != null)
            {
                PigGame.Instance.CleanupGame();
            }
            else if (activePigPlayer != null)
            {
                Destroy(activePigPlayer);
            }
            activePigPlayer = null;
        }
        catch {}

        try
        {
            if (BattleBusController.Instance != null)
            {
                DestroyImmediate(BattleBusController.Instance.gameObject);
            }
        }
        catch {}

        try
        {
            GameObject floor = GameObject.Find("AutoFloor");
            if (floor != null) Destroy(floor);
        }
        catch {}

        try
        {
            RobloxCameraController camCtrl = FindAnyObjectByType<RobloxCameraController>();
            if (camCtrl != null)
            {
                camCtrl.ClearTarget();
            }
        }
        catch {}

        // Guarantee island and lighting are present in lobby
        try { EnsureEnvironment(); } catch {}
        previewSkinIndex = equippedSkinIndex;
        previewRotation = 180f;
        try { SpawnPreviewPig(); } catch {}
        try { if (activeAura != null) activeAura.gameObject.SetActive(false); } catch {}
        try { SyncPartyLobbyPreviewPigs(); } catch {}
        try { SetMenuCamera(); } catch {}

        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;
        currentState = MenuState.Play;

        // Free per-match meshes/textures/materials that are no longer referenced
        try { Resources.UnloadUnusedAssets(); } catch {}
    }

    // ======================== FORTNITE AAA GUI RENDERING ========================

    private Texture2D MakeSolidTex(int w, int h, Color col)
    {
        Color[] pix = new Color[w * h];
        for (int i = 0; i < pix.Length; ++i) pix[i] = col;
        Texture2D tex = new Texture2D(w, h);
        tex.SetPixels(pix);
        tex.Apply();
        return tex;
    }

    private Texture2D MakeBorderedTex(int w, int h, Color bg, Color border, int bThickness)
    {
        Texture2D tex = new Texture2D(w, h);
        Color[] pix = new Color[w * h];
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                bool isB = (x < bThickness || x >= w - bThickness || y < bThickness || y >= h - bThickness);
                pix[y * w + x] = isB ? border : bg;
            }
        }
        tex.SetPixels(pix);
        tex.Apply();
        return tex;
    }

    private Texture2D MakeFortniteRoundedTex(int w, int h, float radius, Color fillCol, Color outerBorderCol, Color innerBorderCol)
    {
        Texture2D tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
        Color[] pix = new Color[w * h];
        float halfW = (w - 1) * 0.5f;
        float halfH = (h - 1) * 0.5f;
        float innerBoxW = halfW - radius;
        float innerBoxH = halfH - radius;

        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                float dx = Mathf.Max(0f, Mathf.Abs(x - halfW) - innerBoxW);
                float dy = Mathf.Max(0f, Mathf.Abs(y - halfH) - innerBoxH);
                float dist = Mathf.Sqrt(dx * dx + dy * dy);

                if (dist > radius + 0.5f)
                {
                    pix[y * w + x] = Color.clear;
                }
                else
                {
                    float edgeAlpha = Mathf.Clamp01((radius + 0.5f) - dist);

                    if (dist > radius - 2.5f)
                    {
                        Color c = outerBorderCol;
                        c.a *= edgeAlpha;
                        pix[y * w + x] = c;
                    }
                    else if (dist > radius - 4.5f)
                    {
                        pix[y * w + x] = innerBorderCol;
                    }
                    else
                    {
                        pix[y * w + x] = fillCol;
                    }
                }
            }
        }
        tex.SetPixels(pix);
        tex.Apply();
        return tex;
    }

    private Texture2D MakeFortniteCardTex(int w, int h, Color bg, Color borderCol, Color topAccent, int topAccentH = 4, int bThick = 2)
    {
        Texture2D tex = new Texture2D(w, h);
        Color[] pix = new Color[w * h];

        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                bool isBorder = (x < bThick || x >= w - bThick || y < bThick || y >= h - bThick);
                if (isBorder)
                {
                    pix[y * w + x] = borderCol;
                }
                else if (y >= h - bThick - topAccentH)
                {
                    pix[y * w + x] = topAccent;
                }
                else
                {
                    float t = (float)y / h;
                    pix[y * w + x] = Color.Lerp(bg * 0.85f, bg * 1.15f, t);
                }
            }
        }
        tex.SetPixels(pix);
        tex.Apply();
        return tex;
    }

    public static void EnsureStylesInitialized()
    {
        if (Instance != null) Instance.InitStyles();
    }

    public void InitStyles()
    {
        if (stylesInitialized && btnFortniteBigPlayStyle != null && btnFortniteYellowStyle != null && btnFortniteYellowStyle.normal.background != null && btnFortniteYellowStyle.fontSize == 15) return;

        sharedBioStyle = sharedWrapStyle = sharedKeyBadgeStyle = null;
        Font font = GetFortniteFont();

        // 1. Procedural Fortnite Rounded Button Textures (Matches User Reference Image)
        // Yellow PLAY Button (Fluorescent Lemon Yellow, Metallic Outer Rim, Dark Inner Divider)
        btnYellowTex = MakeFortniteRoundedTex(64, 64, 14f, new Color(0.98f, 0.95f, 0.08f), new Color(0.50f, 0.58f, 0.70f, 0.95f), new Color(0.08f, 0.10f, 0.14f));
        btnYellowHoverTex = MakeFortniteRoundedTex(64, 64, 14f, new Color(1.0f, 0.99f, 0.30f), Color.white, new Color(0.12f, 0.15f, 0.20f));

        // White Mode Card Button ("RANKED: OFF / SOLO" in Reference Image)
        btnWhiteTex = MakeFortniteRoundedTex(64, 64, 14f, new Color(0.93f, 0.95f, 0.97f), new Color(0.38f, 0.45f, 0.55f, 0.90f), new Color(0.12f, 0.15f, 0.20f));
        btnWhiteHoverTex = MakeFortniteRoundedTex(64, 64, 14f, Color.white, new Color(0.0f, 0.85f, 1f, 1f), new Color(0.15f, 0.18f, 0.24f));

        // Cyan (Equip / Action Buttons)
        btnCyanTex = MakeFortniteRoundedTex(64, 64, 14f, new Color(0.0f, 0.72f, 0.92f), new Color(0.40f, 0.85f, 1.0f, 0.95f), new Color(0.02f, 0.10f, 0.18f));
        btnCyanHoverTex = MakeFortniteRoundedTex(64, 64, 14f, new Color(0.25f, 0.85f, 0.98f), Color.white, new Color(0.05f, 0.15f, 0.24f));

        // Green (Fill AI ON)
        btnGreenTex = MakeFortniteRoundedTex(64, 64, 14f, new Color(0.18f, 0.80f, 0.44f), new Color(0.40f, 0.95f, 0.60f, 0.9f), new Color(0.04f, 0.20f, 0.10f));
        btnGreenHoverTex = MakeFortniteRoundedTex(64, 64, 14f, new Color(0.32f, 0.92f, 0.55f), Color.white, new Color(0.06f, 0.25f, 0.12f));

        // Purple (Epic)
        btnPurpleTex = MakeFortniteRoundedTex(64, 64, 14f, new Color(0.65f, 0.32f, 0.90f), new Color(0.85f, 0.55f, 1.0f, 0.95f), new Color(0.15f, 0.0f, 0.26f));
        btnPurpleHoverTex = MakeFortniteRoundedTex(64, 64, 14f, new Color(0.78f, 0.48f, 0.98f), Color.white, new Color(0.20f, 0.05f, 0.32f));

        // Red (Danger / Quit)
        btnRedTex = MakeFortniteRoundedTex(64, 64, 14f, new Color(0.85f, 0.18f, 0.22f), new Color(0.95f, 0.40f, 0.45f, 0.9f), new Color(0.18f, 0.02f, 0.04f));
        btnRedHoverTex = MakeFortniteRoundedTex(64, 64, 14f, new Color(0.98f, 0.35f, 0.40f), Color.white, new Color(0.25f, 0.04f, 0.06f));

        // Dark Slate (Inactive Tab / Button)
        btnDarkTex = MakeFortniteRoundedTex(64, 64, 14f, new Color(0.11f, 0.14f, 0.20f, 0.94f), new Color(0.25f, 0.32f, 0.45f, 0.8f), new Color(0.06f, 0.08f, 0.12f));
        btnDarkHoverTex = MakeFortniteRoundedTex(64, 64, 14f, new Color(0.18f, 0.24f, 0.35f, 0.96f), Color.white, new Color(0.08f, 0.12f, 0.18f));

        // Cards & Panels
        cardFortniteTex = MakeFortniteCardTex(32, 32, new Color(0.07f, 0.09f, 0.14f, 0.94f), new Color(0.20f, 0.26f, 0.38f, 0.9f), new Color(0.0f, 0.85f, 1f), 3, 2);
        bgInnerTex = MakeBorderedTex(8, 8, new Color(0.10f, 0.13f, 0.19f, 0.88f), new Color(0.18f, 0.24f, 0.35f, 0.75f), 1);
        bgGlassTex = MakeBorderedTex(8, 8, new Color(0.05f, 0.07f, 0.11f, 0.82f), new Color(0.22f, 0.32f, 0.48f, 0.7f), 1);
        statFillTex = MakeSolidTex(2, 2, new Color(0.98f, 0.95f, 0.08f)); // Yellow progress bar
        statBgTex = MakeSolidTex(2, 2, new Color(0.06f, 0.08f, 0.12f, 1f));

        // 2. Button Styles with 9-Sliced Rounded Corners & Compact Inner Padding
        btnFortniteBigPlayStyle = new GUIStyle(GUI.skin.button)
        {
            font = font,
            fontSize = 28,
            fontStyle = FontStyle.Bold,
            alignment = TextAnchor.MiddleCenter,
            richText = true,
            border = new RectOffset(16, 16, 16, 16),
            padding = new RectOffset(8, 8, 2, 2),
            normal = { background = btnYellowTex, textColor = Color.black },
            hover = { background = btnYellowHoverTex, textColor = Color.black },
            active = { background = btnYellowHoverTex, textColor = Color.black }
        };

        btnFortniteYellowStyle = new GUIStyle(GUI.skin.button)
        {
            font = font,
            fontSize = 15,
            fontStyle = FontStyle.Bold,
            alignment = TextAnchor.MiddleCenter,
            richText = true,
            border = new RectOffset(16, 16, 16, 16),
            padding = new RectOffset(6, 6, 2, 2),
            normal = { background = btnYellowTex, textColor = Color.black },
            hover = { background = btnYellowHoverTex, textColor = Color.black },
            active = { background = btnYellowHoverTex, textColor = Color.black }
        };

        btnFortniteWhiteStyle = new GUIStyle(GUI.skin.button)
        {
            font = font,
            fontSize = 17,
            fontStyle = FontStyle.Bold,
            alignment = TextAnchor.MiddleCenter,
            richText = true,
            border = new RectOffset(16, 16, 16, 16),
            padding = new RectOffset(6, 6, 2, 2),
            normal = { background = btnWhiteTex, textColor = new Color(0.10f, 0.12f, 0.16f) },
            hover = { background = btnWhiteHoverTex, textColor = Color.black },
            active = { background = btnWhiteHoverTex, textColor = Color.black }
        };

        btnFortniteCyanStyle = new GUIStyle(GUI.skin.button)
        {
            font = font,
            fontSize = 15,
            fontStyle = FontStyle.Bold,
            alignment = TextAnchor.MiddleCenter,
            richText = true,
            border = new RectOffset(16, 16, 16, 16),
            padding = new RectOffset(6, 6, 2, 2),
            normal = { background = btnCyanTex, textColor = Color.white },
            hover = { background = btnCyanHoverTex, textColor = Color.white }
        };

        btnFortniteGreenStyle = new GUIStyle(GUI.skin.button)
        {
            font = font,
            fontSize = 15,
            fontStyle = FontStyle.Bold,
            alignment = TextAnchor.MiddleCenter,
            richText = true,
            border = new RectOffset(16, 16, 16, 16),
            padding = new RectOffset(6, 6, 2, 2),
            normal = { background = btnGreenTex, textColor = Color.white },
            hover = { background = btnGreenHoverTex, textColor = Color.white }
        };

        btnFortnitePurpleStyle = new GUIStyle(GUI.skin.button)
        {
            font = font,
            fontSize = 15,
            fontStyle = FontStyle.Bold,
            alignment = TextAnchor.MiddleCenter,
            richText = true,
            border = new RectOffset(16, 16, 16, 16),
            padding = new RectOffset(6, 6, 2, 2),
            normal = { background = btnPurpleTex, textColor = Color.white },
            hover = { background = btnPurpleHoverTex, textColor = Color.white }
        };

        btnFortniteRedStyle = new GUIStyle(GUI.skin.button)
        {
            font = font,
            fontSize = 15,
            fontStyle = FontStyle.Bold,
            alignment = TextAnchor.MiddleCenter,
            richText = true,
            border = new RectOffset(16, 16, 16, 16),
            padding = new RectOffset(6, 6, 2, 2),
            normal = { background = btnRedTex, textColor = Color.white },
            hover = { background = btnRedHoverTex, textColor = Color.white }
        };

        btnFortniteDarkStyle = new GUIStyle(GUI.skin.button)
        {
            font = font,
            fontSize = 15,
            fontStyle = FontStyle.Bold,
            alignment = TextAnchor.MiddleCenter,
            richText = true,
            border = new RectOffset(16, 16, 16, 16),
            padding = new RectOffset(6, 6, 2, 2),
            normal = { background = btnDarkTex, textColor = new Color(0.72f, 0.78f, 0.88f) },
            hover = { background = btnDarkHoverTex, textColor = Color.white }
        };

        tabActiveStyle = new GUIStyle(GUI.skin.button)
        {
            font = font,
            fontSize = 16,
            fontStyle = FontStyle.Bold,
            alignment = TextAnchor.MiddleCenter,
            richText = true,
            border = new RectOffset(16, 16, 16, 16),
            padding = new RectOffset(6, 6, 2, 2),
            normal = { background = btnYellowTex, textColor = Color.black },
            hover = { background = btnYellowHoverTex, textColor = Color.black }
        };

        tabInactiveStyle = new GUIStyle(GUI.skin.button)
        {
            font = font,
            fontSize = 15,
            fontStyle = FontStyle.Bold,
            alignment = TextAnchor.MiddleCenter,
            richText = true,
            border = new RectOffset(16, 16, 16, 16),
            padding = new RectOffset(6, 6, 2, 2),
            normal = { background = btnDarkTex, textColor = new Color(0.70f, 0.78f, 0.88f) },
            hover = { background = btnDarkHoverTex, textColor = Color.white }
        };

        cardStyle = new GUIStyle(GUI.skin.box)
        {
            normal = { background = cardFortniteTex },
            border = new RectOffset(6, 6, 6, 6),
            padding = new RectOffset(4, 4, 2, 2)
        };

        cardInnerStyle = new GUIStyle(GUI.skin.box)
        {
            normal = { background = bgInnerTex },
            border = new RectOffset(4, 4, 4, 4),
            padding = new RectOffset(4, 4, 2, 2)
        };

        cardGlassStyle = new GUIStyle(GUI.skin.box)
        {
            normal = { background = bgGlassTex },
            border = new RectOffset(4, 4, 4, 4),
            padding = new RectOffset(4, 4, 2, 2)
        };

        headerTitleStyle = new GUIStyle(GUI.skin.label)
        {
            font = font,
            fontSize = 24,
            fontStyle = FontStyle.Bold,
            alignment = TextAnchor.MiddleLeft,
            richText = true,
            padding = new RectOffset(1, 1, 0, 0),
            normal = { textColor = new Color(1f, 0.88f, 0.10f) }
        };

        headerBadgeStyle = new GUIStyle(GUI.skin.label)
        {
            font = font,
            fontSize = 12,
            fontStyle = FontStyle.Bold,
            alignment = TextAnchor.MiddleLeft,
            richText = true,
            padding = new RectOffset(1, 1, 0, 0),
            normal = { textColor = new Color(0.35f, 0.95f, 1f) }
        };

        labelTitleStyle = new GUIStyle(GUI.skin.label)
        {
            font = font,
            fontSize = 24,
            fontStyle = FontStyle.Bold,
            alignment = TextAnchor.MiddleLeft,
            richText = true,
            padding = new RectOffset(1, 1, 0, 0),
            normal = { textColor = Color.white }
        };

        labelSubtitleStyle = new GUIStyle(GUI.skin.label)
        {
            font = font,
            fontSize = 13,
            fontStyle = FontStyle.Bold,
            alignment = TextAnchor.MiddleLeft,
            richText = true,
            padding = new RectOffset(1, 1, 0, 0),
            normal = { textColor = new Color(0.68f, 0.76f, 0.88f) }
        };

        labelBoldStyle = new GUIStyle(GUI.skin.label)
        {
            font = font,
            fontSize = 15,
            fontStyle = FontStyle.Bold,
            richText = true,
            padding = new RectOffset(1, 1, 0, 0),
            normal = { textColor = Color.white }
        };

        labelRegularStyle = new GUIStyle(GUI.skin.label)
        {
            font = font,
            fontSize = 13,
            richText = true,
            padding = new RectOffset(1, 1, 0, 0),
            normal = { textColor = new Color(0.85f, 0.90f, 0.96f) }
        };

        statBarFillStyle = new GUIStyle(GUI.skin.box) { normal = { background = statFillTex } };
        statBarBgStyle = new GUIStyle(GUI.skin.box) { normal = { background = statBgTex } };

        buttonPrimaryStyle = btnFortniteYellowStyle;
        buttonSecondaryStyle = btnFortniteCyanStyle;
        buttonDangerStyle = btnFortniteRedStyle;
        buttonEquippedStyle = btnFortniteDarkStyle;

        stylesInitialized = true;
    }

    private GUIStyle sharedBioStyle, sharedWrapStyle, sharedKeyBadgeStyle;
    public GUIStyle PanelTitleStyle => labelTitleStyle;
    public GUIStyle PanelTextStyle => labelRegularStyle;
    private void EnsureSharedPanelStyles()
    {
        if (sharedBioStyle != null) return;
        sharedBioStyle = new GUIStyle(labelRegularStyle) { wordWrap = true };
        sharedWrapStyle = new GUIStyle(headerBadgeStyle) { wordWrap = true };
        sharedKeyBadgeStyle = new GUIStyle(headerBadgeStyle) { fontSize = 11, fontStyle = FontStyle.Bold };
        sharedKeyBadgeStyle.normal.textColor = new Color(0.35f, 0.95f, 1f);
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<GUIStyle, GUIStyle> fittedStyleCache = new System.Runtime.CompilerServices.ConditionalWeakTable<GUIStyle, GUIStyle>();

    public static GUIStyle FitStyleToRect(GUIStyle baseStyle, string text, Rect rect, int minFontSize = 8, bool allowWrap = false)
    {
        if (baseStyle == null) baseStyle = GUI.skin.label;
        if (!fittedStyleCache.TryGetValue(baseStyle, out GUIStyle s))
        {
            s = new GUIStyle(baseStyle);
            fittedStyleCache.Add(baseStyle, s);
        }
        s.font = baseStyle.font;
        s.fontStyle = baseStyle.fontStyle;
        s.alignment = baseStyle.alignment;
        s.fontSize = baseStyle.fontSize;
        s.normal.textColor = baseStyle.normal.textColor;
        if (s.font == null) s.font = GetFortniteFont();
        s.richText = true;
        s.wordWrap = allowWrap;
        s.clipping = TextClipping.Clip;

        bool hasBg = s.normal.background != null;
        int padH = hasBg ? Mathf.Clamp((int)(rect.width * 0.03f), 4, 8) : 1;
        int padV = hasBg ? 2 : 0;
        s.padding.left = s.padding.right = padH;
        s.padding.top = s.padding.bottom = padV;

        if (string.IsNullOrEmpty(text)) return s;

        int startSize = s.fontSize > 0 ? s.fontSize : 14;
        float maxW = Mathf.Max(14f, rect.width - 2f);
        float maxH = Mathf.Max(10f, rect.height + 2f);

        GUIContent content = new GUIContent(text);
        for (int sz = startSize; sz >= minFontSize; sz--)
        {
            s.fontSize = sz;
            if (!allowWrap)
            {
                Vector2 measured = s.CalcSize(content);
                if (measured.x <= maxW && measured.y <= maxH)
                {
                    return s;
                }
            }
            else
            {
                Vector2 unWrap = s.CalcSize(content);
                float wrappedH = s.CalcHeight(content, maxW);
                if (wrappedH <= maxH && (text.Contains(" ") || text.Contains("\n") || unWrap.x <= maxW))
                {
                    return s;
                }
            }
        }

        s.fontSize = minFontSize;
        if (!allowWrap && rect.height >= 28f && text.Contains(" "))
        {
            Vector2 minMeasured = s.CalcSize(content);
            if (minMeasured.x > maxW)
            {
                s.wordWrap = true;
            }
        }
        return s;
    }

    public static bool DrawFittedButton(Rect rect, string text, GUIStyle style, int minFontSize = 8, bool allowWrap = false)
    {
        GUIStyle fitted = FitStyleToRect(style, text, rect, minFontSize, allowWrap);
        return GUI.Button(rect, text, fitted);
    }

    public static void DrawFittedBox(Rect rect, string text, GUIStyle style, int minFontSize = 8, bool allowWrap = false)
    {
        GUIStyle fitted = FitStyleToRect(style, text, rect, minFontSize, allowWrap);
        GUI.Box(rect, text, fitted);
    }

    public static void DrawFittedLabel(Rect rect, string text, GUIStyle style, int minFontSize = 8, bool allowWrap = false)
    {
        GUIStyle fitted = FitStyleToRect(style, text, rect, minFontSize, allowWrap);
        GUI.Label(rect, text, fitted);
    }

    public static void DrawFortniteShadowLabel(Rect rect, string text, GUIStyle style, Color textColor, float shadowOffset = 2f)
    {
        GUIStyle fitted = FitStyleToRect(style, text, rect, 9, style != null && style.wordWrap);
        fitted.normal.textColor = new Color(0.04f, 0.05f, 0.08f, 0.95f);
        GUI.Label(new Rect(rect.x + shadowOffset, rect.y + shadowOffset, rect.width, rect.height), text, fitted);
        fitted.normal.textColor = textColor;
        GUI.Label(rect, text, fitted);
    }

    public const string GAME_VERSION = "v0.64.0 BETA";

    public static string GetDisplayVersion()
    {
        if (!PigLiveUpdater.FeatureEnabled) return GAME_VERSION;
        int patchVer = (PigLiveUpdater.Instance != null && PigLiveUpdater.Instance.currentConfig != null && PigLiveUpdater.Instance.currentConfig.patchVersion > 0)
            ? PigLiveUpdater.Instance.currentConfig.patchVersion
            : 62;
        return $"v0.{patchVer:D2}.0 BETA";
    }

    private void OnGUI()
    {
        PigUI.Apply();
        if (currentState == MenuState.InGame)
        {
            if (PigGame.Instance == null && BattleBusController.Instance == null)
            {
                HandleReturnToMenu();
            }
            else
            {
                return;
            }
        }

        InitStyles();
        HandlePartyJoinedTransition();

        // 0. Draw Fortnite 3D Party Overhead Name & Skin Tags on the Main Menu Stage
        if (currentState == MenuState.Play)
        {
            DrawPartyStageOverheadTags();
        }

        // 1. Draw Fortnite Top Header Navigation Bar
        DrawTopHeaderBar();

        // 2. Draw Left Panel based on Current Tab
        switch (currentState)
        {
            case MenuState.Play:
                DrawPlayScreen();
                break;
            case MenuState.Multiplayer:
                DrawMultiplayerScreen();
                break;
            case MenuState.Locker:
                DrawLockerScreen();
                break;
            case MenuState.Codex:
                DrawCodexScreen();
                break;
            case MenuState.Settings:
                DrawSettingsScreen();
                break;
            case MenuState.Career:
                DrawCareerScreen();
                break;
        }

        // 3. Draw 3D Hero Stage Hologram Card Overlay (Only in Locker tab)
        if (currentState == MenuState.Locker && !showProfilePopover)
        {
            DrawStageHologramCard();
        }

        // 4. Bottom-Right Beta Version Badge
        float verW = 240f;
        float verH = 26f;
        float verX = PigUI.Width - verW - 35f;
        float verY = PigUI.Height - verH - 10f;
        GUI.Box(new Rect(verX, verY, verW, verH), GUIContent.none, cardInnerStyle);
        DrawFittedLabel(new Rect(verX + 10f, verY + 3f, verW - 20f, 20f), $"PIG ROYALE  •  {GetDisplayVersion()}", headerBadgeStyle, 9);

        // 5. Draw Career Profile & Callsign Popover on top of all panels when open
        if (showProfilePopover)
        {
            float profW = 250f;
            float profX = PigUI.Width - profW - 15f;
            DrawProfileCareerPopover(profX, profW);
        }

        // Esc key closes profile popover or returns to Play tab
        if (Event.current.type == EventType.KeyDown && Event.current.keyCode == KeyCode.Escape && !IsRebindingKey && !RebindHandledThisFrame)
        {
            if (showProfilePopover)
            {
                showProfilePopover = false;
                SoundManager.PlayButtonClick();
            }
            else if (currentState != MenuState.Play)
            {
                SoundManager.PlayButtonClick();
                currentState = MenuState.Play;
                if (previewSkinIndex != equippedSkinIndex)
                {
                    previewSkinIndex = equippedSkinIndex;
                    SpawnPreviewPig();
                }
                previewRotation = 180f;
                if (activeAura != null) activeAura.gameObject.SetActive(false);
                SetMenuCamera();
            }
        }
    }

    private string GetFriendlySkinName(string fileNameOrPath)
    {
        if (string.IsNullOrEmpty(fileNameOrPath)) return "Classic Pig";
        string fn = Path.GetFileName(fileNameOrPath.Replace('\\', '/'));
        for (int i = 0; i < skins.Count; i++)
        {
            if (string.Equals(skins[i].fileName, fn, StringComparison.OrdinalIgnoreCase))
            {
                return skins[i].displayName;
            }
        }
        string lower = fn.ToLowerInvariant();
        if (lower.Contains("cowboy")) return "Sheriff Cowboy Pig";
        if (lower.Contains("chris") || lower.Contains("xmas") || lower.Contains("holiday")) return "Holiday Blizzard Pig";
        if (lower.Contains("angel")) return "Celestial Angel Pig";
        if (lower.Contains("car_pig") || lower.Contains("carpig")) return "Hotrod Car Pig";
        if (lower.Contains("halloween")) return "Spooky Pumpkin Pig";
        if (lower.Contains("67pig") || lower.Contains("67_pig")) return "Agent 67 Pig";
        if (lower.Contains("aqua")) return "Deep Sea Aqua Pig";
        if (lower.Contains("boss_pig") || lower.Contains("bosspig")) return "Big Boss Pig";
        if (lower.Contains("warpig") || lower.Contains("war_pig")) return "War Pig";
        return "Classic Pig";
    }

    private void DrawPartyStageOverheadTags()
    {
        Camera cam = Camera.main;
        if (cam == null) return;

        PigMultiplayerController net = PigMultiplayerController.Instance;
        bool inParty = (net != null && net.InRoom);

        // 1. Local Player Overhead Tag
        if (menuPreviewPig != null && (inParty || skins.Count > 0))
        {
            string myName = GetProfileName();
            if (string.IsNullOrWhiteSpace(myName)) myName = "Player";
            string myRole = (inParty && net.IsHost) ? "[HOST] " : (inParty ? "[YOU] " : "");
            string mySkinName = (equippedSkinIndex >= 0 && equippedSkinIndex < skins.Count) ? skins[equippedSkinIndex].displayName : "Classic Pig";
            bool myReady = !inParty || net.IsHost || net.isLocalReady;
            DrawSingleStageOverheadTag(cam, menuPreviewPig.transform.position + Vector3.up * 2.45f, myRole + myName, mySkinName, myReady, inParty && net.IsHost);
        }

        // 2. Remote Party Members Overhead Tags
        for (int i = 0; i < partyPreviewSlots.Count; i++)
        {
            var slot = partyPreviewSlots[i];
            if (slot == null || slot.pigRoot == null) continue;
            string rolePrefix = slot.isHost ? "[HOST] " : "[PARTY] ";
            string skinDisplay = GetFriendlySkinName(slot.skinFileName);
            DrawSingleStageOverheadTag(cam, slot.pigRoot.transform.position + Vector3.up * 2.35f, rolePrefix + slot.playerName, skinDisplay, slot.isReady, slot.isHost);
        }
    }

    private void DrawSingleStageOverheadTag(Camera cam, Vector3 worldPos, string titleText, string skinSubText, bool isReady, bool isHost)
    {
        Vector3 sp = PigUI.FromScreen(cam.WorldToScreenPoint(worldPos));
        if (sp.z <= 0.5f) return;

        GUIStyle nameStyle = new GUIStyle(labelBoldStyle)
        {
            fontSize = 13,
            alignment = TextAnchor.MiddleCenter,
            normal = { textColor = isHost ? new Color(1f, 0.90f, 0.20f) : Color.white }
        };

        string statusSuffix = isReady ? " • READY" : " • NOT READY";
        string fullSubText = skinSubText.ToUpperInvariant() + statusSuffix;
        GUIStyle subStyle = new GUIStyle(headerBadgeStyle)
        {
            fontSize = 11,
            alignment = TextAnchor.MiddleCenter,
            normal = { textColor = isReady ? new Color(0.25f, 1f, 0.55f) : new Color(0.55f, 0.90f, 1f) }
        };

        float reqNameW = nameStyle.CalcSize(new GUIContent(titleText)).x + 24f;
        float reqSubW = subStyle.CalcSize(new GUIContent(fullSubText)).x + 24f;
        float tagW = Mathf.Clamp(Mathf.Max(205f, Mathf.Max(reqNameW, reqSubW)), 205f, 320f);
        float tagH = 46f;
        float tagX = sp.x - tagW * 0.5f;
        float tagY = (PigUI.Height - sp.y) - tagH;

        GUI.Box(new Rect(tagX, tagY, tagW, tagH), GUIContent.none, cardInnerStyle);
        DrawFittedLabel(new Rect(tagX + 6f, tagY + 4f, tagW - 12f, 20f), titleText, nameStyle, 9);
        DrawFittedLabel(new Rect(tagX + 6f, tagY + 23f, tagW - 12f, 18f), fullSubText, subStyle, 8);
    }

    // ======================== TOP NAVIGATION BAR ========================

    private void DrawTopHeaderBar()
    {
        float barH = 60f;
        GUI.Box(new Rect(0, 0, PigUI.Width, barH), GUIContent.none, cardStyle);

        // Left Brand Logo & Season Badge
        float logoW = Mathf.Clamp(PigUI.Width * 0.16f, 165f, 225f);
        DrawFortniteShadowLabel(new Rect(18f, 10f, logoW, 26f), "PIG ROYALE", headerTitleStyle, new Color(1f, 0.88f, 0.10f), 2f);
        DrawFittedLabel(new Rect(20f, 36f, logoW + 30f, 18f), $"SEASON {PigCareer.CurrentSeasonNumber}: {PigCareer.CurrentSeasonName}", headerBadgeStyle, 8);

        // Right Quick Fullscreen Toggle + Profile Badge
        bool isFull = IsFullscreenActive();
        float profW = Mathf.Clamp(PigUI.Width * 0.19f, 210f, 250f);
        float fsW = Mathf.Clamp(PigUI.Width * 0.105f, 112f, 138f);
        float profX = PigUI.Width - profW - 14f;
        float rightX = profX - fsW - 8f;

        // Center Fortnite Navigation Tabs (responsively fitted between left logo and right controls)
        string[] tabNames = new string[] { "PLAY", "MULTIPLAYER", "LOCKER", "CAREER", "CODEX", "SETTINGS" };
        MenuState[] tabStates = new MenuState[] { MenuState.Play, MenuState.Multiplayer, MenuState.Locker, MenuState.Career, MenuState.Codex, MenuState.Settings };

        float minStartX = logoW + 28f;
        float maxEndX = rightX - 10f;
        float availCenterW = Mathf.Max(340f, maxEndX - minStartX);
        float tabGap = 6f;
        float tabW = Mathf.Clamp((availCenterW - tabGap * (tabNames.Length - 1)) / tabNames.Length, 68f, 130f);
        float tabTotalW = tabW * tabNames.Length + tabGap * (tabNames.Length - 1);
        float startX = Mathf.Clamp((PigUI.Width - tabTotalW) * 0.5f, minStartX, Mathf.Max(minStartX, maxEndX - tabTotalW));

        for (int i = 0; i < tabNames.Length; i++)
        {
            bool isActive = (currentState == tabStates[i]);
            Rect tabRect = new Rect(startX + i * (tabW + tabGap), 10f, tabW, 40f);

            GUIStyle tStyle = isActive ? tabActiveStyle : tabInactiveStyle;
            if (DrawFittedButton(tabRect, tabNames[i], tStyle, 9))
            {
                if (!isActive)
                {
                    SoundManager.PlayTabSwitch();
                    showProfilePopover = false;
                    currentState = tabStates[i];
                    if (currentState == MenuState.Locker)
                    {
                        previewSkinIndex = equippedSkinIndex;
                        SpawnPreviewPig();
                        if (activeAura != null) activeAura.gameObject.SetActive(true);
                        SetMenuCamera();
                    }
                    else
                    {
                        if (previewSkinIndex != equippedSkinIndex)
                        {
                            previewSkinIndex = equippedSkinIndex;
                            SpawnPreviewPig();
                        }
                        if (activeAura != null) activeAura.gameObject.SetActive(false);
                        if (currentState == MenuState.Play)
                        {
                            previewRotation = 180f;
                        }
                        SyncPartyLobbyPreviewPigs();
                        SetMenuCamera();
                    }
                }
                else if (tabStates[i] == MenuState.Play)
                {
                    StartGameWithEquippedSkin();
                }
            }
        }

        // Quick Fullscreen Toggle Button in header
        string fsText = isFull ? "FULLSCREEN: [ON]" : "FULLSCREEN: [OFF]";
        GUIStyle fsStyle = isFull ? btnFortniteYellowStyle : btnFortniteDarkStyle;
        if (DrawFittedButton(new Rect(rightX, 10f, fsW, 40f), fsText, fsStyle, 8))
        {
            ToggleFullscreen();
        }

        // Dynamic Career Profile Badge Capsule (click to edit callsign & view career stats)
        Rect profRect = new Rect(profX, 10f, profW, 40f);
        GUI.Box(profRect, GUIContent.none, cardInnerStyle);

        string livePlayerName = GetProfileName().ToUpperInvariant();
        int liveLevel = GetPlayerLevel();
        int liveWins = GetCareerWins();
        int liveKills = GetCareerKills();
        int liveCoins = GetCareerCoins();
        string winLabel = liveWins == 1 ? "1 WIN" : $"{liveWins} WINS";

        float coinColW = 78f;
        float leftInfoW = profW - coinColW - 18f;
        DrawFittedLabel(new Rect(profX + 10f, 12f, leftInfoW, 18f), livePlayerName, labelBoldStyle, 9);
        DrawFittedLabel(new Rect(profX + 10f, 29f, leftInfoW, 16f), $"LVL {liveLevel} • {winLabel} • {liveKills} KILLS", headerBadgeStyle, 8);

        GUIStyle coinStyle = new GUIStyle(labelBoldStyle)
        {
            alignment = TextAnchor.MiddleRight,
            normal = { textColor = new Color(1f, 0.88f, 0.15f) }
        };
        DrawFittedLabel(new Rect(profX + profW - coinColW - 8f, 17f, coinColW, 24f), $"{liveCoins:N0} COINS", coinStyle, 8);

        if (GUI.Button(profRect, GUIContent.none, GUIStyle.none))
        {
            SoundManager.PlayButtonClick();
            showProfilePopover = !showProfilePopover;
            if (showProfilePopover)
            {
                profileNameEditBuffer = GetProfileName();
            }
        }
    }

    private void DrawProfileCareerPopover(float profX, float profW)
    {
        float popW = 310f;
        float popH = 224f;
        float popX = Mathf.Min(profX, PigUI.Width - popW - 15f);
        float popY = 56f;

        GUI.Box(new Rect(popX, popY, popW, popH), GUIContent.none, cardStyle);

        float ix = popX + 14f;
        float iy = popY + 12f;
        float iw = popW - 28f;

        DrawFittedLabel(new Rect(ix, iy, iw, 20f), "CAREER PROFILE & CALLSIGN", labelSubtitleStyle, 9);
        iy += 24f;

        DrawFittedLabel(new Rect(ix, iy, 76f, 24f), "CALLSIGN:", labelRegularStyle, 9);
        if (string.IsNullOrEmpty(profileNameEditBuffer)) profileNameEditBuffer = GetProfileName();
        string editedCallsign = GUI.TextField(new Rect(ix + 78f, iy, iw - 146f, 24f), profileNameEditBuffer ?? "", 18);
        if (editedCallsign != profileNameEditBuffer)
        {
            profileNameEditBuffer = editedCallsign;
            if (!string.IsNullOrWhiteSpace(editedCallsign))
                SetProfileName(editedCallsign, updateEditBuffers: false);
        }
        if (DrawFittedButton(new Rect(ix + iw - 62f, iy, 62f, 24f), "SAVE", btnFortniteYellowStyle, 9))
        {
            SoundManager.PlayButtonClick();
            SetProfileName(profileNameEditBuffer);
        }
        iy += 32f;

        int xp = GetCareerXP();
        int lvl = GetPlayerLevel();
        int xpInLevel = xp % XpPerLevel;
        float xpFrac = Mathf.Clamp01(xpInLevel / (float)XpPerLevel);

        DrawFittedLabel(new Rect(ix, iy, iw, 18f), $"LEVEL {lvl}  ({xpInLevel} / {XpPerLevel} XP TO NEXT LEVEL)", headerBadgeStyle, 8);
        iy += 20f;
        GUI.Box(new Rect(ix, iy, iw, 10f), GUIContent.none, statBarBgStyle);
        if (xpFrac > 0.005f)
        {
            GUI.Box(new Rect(ix, iy, iw * xpFrac, 10f), GUIContent.none, statBarFillStyle);
        }
        iy += 18f;

        int wins = GetCareerWins();
        int kills = GetCareerKills();
        int matches = GetCareerMatches();
        int coins = GetCareerCoins();

        DrawFittedLabel(new Rect(ix, iy, iw * 0.5f - 4f, 20f), $"VICTORIES: {wins}", labelBoldStyle, 9);
        DrawFittedLabel(new Rect(ix + iw * 0.5f, iy, iw * 0.5f, 20f), $"ELIMINATIONS: {kills}", labelBoldStyle, 9);
        iy += 20f;
        DrawFittedLabel(new Rect(ix, iy, iw * 0.5f - 4f, 20f), $"MATCHES: {matches}", labelRegularStyle, 9);
        DrawFittedLabel(new Rect(ix + iw * 0.5f, iy, iw * 0.5f, 20f), $"COINS: {coins:N0}", labelRegularStyle, 9);
        iy += 26f;

        if (DrawFittedButton(new Rect(ix, iy, iw, 28f), "VIEW FULL CAREER", btnFortniteCyanStyle, 9))
        {
            SoundManager.PlayButtonClick();
            showProfilePopover = false;
            currentState = MenuState.Career;
        }
    }

    // ======================== TAB 1: PLAY SCREEN ========================

    private void DrawPlayScreen()
    {
        PigMultiplayerController net = PigMultiplayerController.Instance;
        bool inParty = (net != null && net.InRoom);
        bool isPartyHost = !inParty || net.IsHost;
        BattlePartyMode activeMode = inParty ? net.roomPartyMode : selectedPartyMode;
        bool activeFillAi = inParty ? net.roomFillAi : fillAi;
        bool allPartyReady = !inParty || net.AreAllPartyMembersReady();
        int readyCount = inParty ? net.GetReadyPartyCount() : 1;
        int totalPartyCount = inParty ? Mathf.Max(1, net.lobbyPlayers.Count) : 1;

        // ==================== 1. LEFT MISSION BRIEFING & PARTY CARD ====================
        float pX = 35f;
        float pY = 75f;
        float pW = Mathf.Clamp(PigUI.Width * 0.36f, 420f, 460f);
        float cx = pX + 20f;
        float cw = pW - 40f;

        string deployTitle = inParty ? $"P2P PARTY LOBBY ({totalPartyCount}/{PigGame.MAX_MATCH_PLAYERS})" : "PIG ROYALE LOBBY";
        string deploySub = inParty
            ? (isPartyHost
                ? (allPartyReady ? $"All {totalPartyCount} party members READY! Click PLAY at bottom-right." : $"Waiting for party members to Ready Up ({readyCount}/{totalPartyCount} Ready)...")
                : (net.isLocalReady ? "You are READY! Waiting for Party Host to launch match..." : "Click READY UP at bottom-right so the Host can start!"))
            : "Select Solo/Duos/Squads and click PLAY at bottom-right.";

        GUIStyle subWrapStyle = new GUIStyle(labelSubtitleStyle) { wordWrap = true };
        float subH = Mathf.Clamp(subWrapStyle.CalcHeight(new GUIContent(deploySub), cw) + 4f, 20f, 38f);
        float dosH = 82f;
        float pH = 18f + 30f + subH + 6f + 34f + dosH + 12f + 44f + 42f + 42f + 14f;   // last row: Leave Party, or Training when solo

        GUI.Box(new Rect(pX, pY, pW, pH), GUIContent.none, cardStyle);

        float cy = pY + 18f;

        // Header Title & Wrapped Subtitle
        DrawFortniteShadowLabel(new Rect(cx, cy, cw, 28f), deployTitle, labelTitleStyle, Color.white, 2f);
        cy += 30f;
        DrawFittedLabel(new Rect(cx, cy, cw, subH), deploySub, subWrapStyle, 9, allowWrap: true);
        cy += subH + 6f;

        // Direct Callsign / Name Bar on Play Screen
        if (string.IsNullOrEmpty(profileNameEditBuffer)) profileNameEditBuffer = GetProfileName();
        DrawFittedLabel(new Rect(cx, cy + 2f, 92f, 24f), "YOUR NAME:", labelBoldStyle, 9);
        string newPlayName = GUI.TextField(new Rect(cx + 96f, cy + 1f, cw - 166f, 26f), profileNameEditBuffer ?? "", 18);
        if (newPlayName != profileNameEditBuffer)
        {
            profileNameEditBuffer = newPlayName;
            if (!string.IsNullOrWhiteSpace(newPlayName))
                SetProfileName(newPlayName, updateEditBuffers: false);
        }
        if (DrawFittedButton(new Rect(cx + cw - 64f, cy + 1f, 64f, 26f), "SAVE", btnFortniteYellowStyle, 9))
        {
            SoundManager.PlayButtonClick();
            SetProfileName(profileNameEditBuffer);
        }
        cy += 34f;

        // Party / Mission Status Card
        GUI.Box(new Rect(cx, cy, cw, dosH), GUIContent.none, cardInnerStyle);
        if (inParty)
        {
            string inviteCode = GetPartyInviteCode(net);
            bool copiedRecently = Time.time < partyCodeCopiedUntil;
            string hostInfo = net.IsHost ? $"INVITE CODE: {inviteCode}" : $"CONNECTED TO HOST ({net.connectedHostIp})";
            float copyW = net.IsHost ? 78f : 0f;
            DrawFortniteShadowLabel(new Rect(cx + 12f, cy + 7f, cw - 24f - copyW, 20f), hostInfo, labelBoldStyle, new Color(0.25f, 0.95f, 1f), 1.5f);
            if (net.IsHost && DrawFittedButton(new Rect(cx + cw - 12f - copyW + 6f, cy + 4f, copyW - 6f, 24f), copiedRecently ? "COPIED!" : "COPY", copiedRecently ? btnFortniteGreenStyle : btnFortniteYellowStyle, 8))
            {
                SoundManager.PlayButtonClick();
                CopyPartyInviteCode(net);
            }
            DrawFittedLabel(new Rect(cx + 12f, cy + 31f, cw - 24f, 20f), $"• PARTY READY STATUS: {readyCount} / {totalPartyCount} PLAYERS READY", headerBadgeStyle, 8);
            DrawFittedLabel(new Rect(cx + 12f, cy + 53f, cw - 24f, 20f), "• HOST CONTROLS FORMATION & LAUNCH • LOCKER SKINS SYNC LIVE", headerBadgeStyle, 8);
        }
        else
        {
            DrawFortniteShadowLabel(new Rect(cx + 12f, cy + 7f, cw - 24f, 20f), "BLITZ ISLAND BATTLE DISTRICT", labelBoldStyle, new Color(1f, 0.88f, 0.15f), 1.5f);
            DrawFittedLabel(new Rect(cx + 12f, cy + 31f, cw - 24f, 20f), $"• {PigGame.MAX_MATCH_PLAYERS} FIGHTERS ABOARD BATTLE BUS • SPACE TO SKY-DROP", headerBadgeStyle, 8);
            DrawFittedLabel(new Rect(cx + 12f, cy + 53f, cw - 24f, 20f), "• HOST OR JOIN FRIENDS VIA DIRECT IP IN MULTIPLAYER TAB", headerBadgeStyle, 8);
        }
        cy += dosH + 12f;

        // Matchmaking AI Fill Switch (Host-only in Party)
        string fillTitle = activeFillAi ? "AI BOTS FILL: [ ON ]" : "AI BOTS FILL: [ OFF ]";
        string fillSub = activeFillAi ? $"Fills remaining slots up to {PigGame.MAX_MATCH_PLAYERS} fighters" : "Human party players only (No AI bots)";
        GUIStyle fillBtnStyle = activeFillAi ? btnFortniteGreenStyle : btnFortniteDarkStyle;

        if (DrawFittedButton(new Rect(cx, cy, cw, 38f), $"{fillTitle}  •  {fillSub}", fillBtnStyle, 9))
        {
            if (isPartyHost)
            {
                fillAi = !activeFillAi;
                if (inParty) net.ToggleFillAiInLobby();
                SoundManager.PlayButtonClick();
            }
        }
        cy += 44f;

        // Quick P2P Party / Multiplayer Button
        string mpBtnLabel = inParty
            ? $"MANAGE P2P PARTY ({readyCount}/{totalPartyCount} READY)"
            : "HOST OR JOIN P2P PARTY (DIRECT IP / LAN)";
        if (DrawFittedButton(new Rect(cx, cy, cw, 36f), mpBtnLabel, btnFortniteCyanStyle, 9))
        {
            SoundManager.PlayTabSwitch();
            currentState = MenuState.Multiplayer;
        }
        cy += 42f;

        if (inParty)
        {
            string leaveTxt = isPartyHost ? "DISBAND PARTY" : "LEAVE PARTY";
            if (DrawFittedButton(new Rect(cx, cy, cw, 36f), leaveTxt, btnFortniteRedStyle, 9))
            {
                SoundManager.PlayButtonClick();
                net.LeaveRoom();
                CleanupPartyMemberPreviews();
                SetMenuCamera();
            }
        }
        else
        {
            // Offline training with the equipped pig (not available while in a party)
            if (DrawFittedButton(new Rect(cx, cy, cw, 36f), "TRAINING  •  LEARN THE CONTROLS WITH A DUMMY", btnFortniteYellowStyle, 9))
            {
                StartTraining(equippedSkinIndex);
            }
        }

        // ==================== 2. THE ICONIC FORTNITE BOTTOM-RIGHT PLAY & READY WIDGET ====================
        float stackW = 350f;
        float stackH = 192f;
        float stackX = PigUI.Width - stackW - 35f;
        float stackY = PigUI.Height - stackH - 46f;

        GUIStyle brTitleStyle = new GUIStyle(GUI.skin.label)
        {
            font = GetFortniteFont(),
            fontSize = 30,
            fontStyle = FontStyle.Bold,
            alignment = TextAnchor.MiddleCenter
        };
        DrawFortniteShadowLabel(new Rect(stackX, stackY, stackW, 32f), "BATTLE ROYALE", brTitleStyle, Color.white, 2f);
        stackY += 34f;

        string modeName = activeMode == BattlePartyMode.Squad ? "SQUADS" : (activeMode == BattlePartyMode.Duo ? "DUOS" : "SOLO");
        string rankedOrFill = inParty
            ? $"PARTY ({readyCount}/{totalPartyCount} READY) • {(activeFillAi ? "AI BOTS ON" : "NO AI")}"
            : $"LOCAL MATCH • {(activeFillAi ? $"{PigGame.MAX_MATCH_PLAYERS} FIGHTERS" : "SOLO")}";

        Rect modeBtnRect = new Rect(stackX, stackY, stackW, 56f);
        if (GUI.Button(modeBtnRect, GUIContent.none, btnFortniteWhiteStyle))
        {
            if (isPartyHost)
            {
                SoundManager.PlayButtonClick();
                BattlePartyMode nextMode = activeMode == BattlePartyMode.Solo ? BattlePartyMode.Duo : (activeMode == BattlePartyMode.Duo ? BattlePartyMode.Squad : BattlePartyMode.Solo);
                selectedPartyMode = nextMode;
                if (inParty) net.SetPartyModeInLobby(nextMode);
            }
        }

        GUIStyle modeTopStyle = new GUIStyle(labelBoldStyle)
        {
            fontSize = 12,
            alignment = TextAnchor.MiddleCenter,
            normal = { textColor = new Color(0.18f, 0.22f, 0.30f) }
        };
        GUIStyle modeBotStyle = new GUIStyle(labelBoldStyle)
        {
            fontSize = 20,
            alignment = TextAnchor.MiddleCenter,
            normal = { textColor = new Color(0.06f, 0.08f, 0.12f) }
        };
        DrawFittedLabel(new Rect(stackX + 12f, stackY + 6f, stackW - 24f, 18f), rankedOrFill, modeTopStyle, 8);
        DrawFittedLabel(new Rect(stackX + 12f, stackY + 24f, stackW - 24f, 26f), modeName, modeBotStyle, 11);
        stackY += 62f;

        // Primary Bottom-Right Button:
        // - Solo (not in party): PLAY
        // - Party Host: START MATCH (when all party members are Ready) or WAITING FOR READY (X/Y)
        // - Party Member (Client): READY UP / READY (CLICK TO CANCEL)
        string playLabel;
        GUIStyle bigPlayStyle;
        if (!inParty)
        {
            playLabel = "P L A Y";
            bigPlayStyle = btnFortniteBigPlayStyle;
        }
        else if (isPartyHost)
        {
            playLabel = allPartyReady ? "S T A R T   M A T C H" : $"WAITING FOR READY ({readyCount}/{totalPartyCount})";
            bigPlayStyle = allPartyReady ? btnFortniteBigPlayStyle : btnFortniteDarkStyle;
        }
        else
        {
            playLabel = net.isLocalReady ? "READY! (CLICK TO UNREADY)" : "R E A D Y   U P";
            bigPlayStyle = net.isLocalReady ? btnFortniteGreenStyle : btnFortniteCyanStyle;
        }

        if (DrawFittedButton(new Rect(stackX, stackY, stackW, 64f), playLabel, bigPlayStyle, 12))
        {
            StartGameWithEquippedSkin();
        }

        // ==================== 3. HOST: CLICK A PARTY MEMBER'S PIG TO KICK THEM ====================
        DrawPartyKickInteraction(net);
    }

    // ======================== TAB: MULTIPLAYER ARENA ========================

    private string customRoomName = "Pig Arena #1";
    private BattlePartyMode customRoomMode = BattlePartyMode.Solo;
    private bool customRoomFillAi = true;
    private Vector2 mpLeftScroll = Vector2.zero;
    private Vector2 mpGuideScroll = Vector2.zero;
    private Vector2 lobbyListScroll = Vector2.zero;
    private string tempNickname = "";

    // ======================== PARTY LOBBY HELPERS ========================

    private bool wasInPartyRoom = false;
    private float partyCodeCopiedUntil = 0f;
    private ushort kickMenuUserIndex = 0;
    private bool kickMenuOpen = false;
    private Vector2 kickMenuScreenPos;

    /// <summary>The code friends use to join: the Relay join code, or IP:port for Direct IP.</summary>
    private static string GetPartyInviteCode(PigMultiplayerController net)
    {
        if (net == null) return "";
        if (net.isRelayHost && !string.IsNullOrEmpty(net.relayJoinCode)) return net.relayJoinCode;
        return $"{net.GetLanShareIp()}:{net.activeDirectIpPort}";
    }

    private void CopyPartyInviteCode(PigMultiplayerController net)
    {
        string code = GetPartyInviteCode(net);
        if (string.IsNullOrEmpty(code)) return;
        GUIUtility.systemCopyBuffer = code;
        partyCodeCopiedUntil = Time.time + 2.5f;
    }

    /// <summary>
    /// When you host or join a party you land in the 3D lobby (Play screen) with your party on stage.
    /// The host's invite code is copied to the clipboard automatically.
    /// </summary>
    private void HandlePartyJoinedTransition()
    {
        PigMultiplayerController net = PigMultiplayerController.Instance;
        bool inRoom = net != null && net.InRoom && !net.isLocalOfflineRoom;
        if (inRoom && !wasInPartyRoom)
        {
            if (net.IsHost) CopyPartyInviteCode(net);
            if (currentState == MenuState.Multiplayer)
            {
                currentState = MenuState.Play;
                SetMenuCamera();
            }
        }
        if (!inRoom) kickMenuOpen = false;
        wasInPartyRoom = inRoom;
    }

    private void DrawPartyKickInteraction(PigMultiplayerController net)
    {
        if (net == null || !net.InRoom || !net.IsHost)
        {
            kickMenuOpen = false;
            return;
        }
        Camera cam = Camera.main;
        if (cam == null) return;

        // Open the menu when the host clicks near a party member's pig (screen-space test around its body)
        Event ev = Event.current;
        if (ev != null && ev.type == EventType.MouseDown && ev.button == 0 && !kickMenuOpen)
        {
            float bestDist = 70f;
            PartyMemberPreviewSlot best = null;
            for (int i = 0; i < partyPreviewSlots.Count; i++)
            {
                PartyMemberPreviewSlot slot = partyPreviewSlots[i];
                if (slot == null || slot.pigRoot == null || slot.isHost || slot.userIndex == net.LocalUserIndex) continue;
                Vector3 sp = PigUI.FromScreen(cam.WorldToScreenPoint(slot.pigRoot.transform.position + Vector3.up * 1.1f));
                if (sp.z <= 0f) continue;
                Vector2 guiPos = new Vector2(sp.x, PigUI.Height - sp.y);
                float d = Vector2.Distance(guiPos, ev.mousePosition);
                if (d < bestDist)
                {
                    bestDist = d;
                    best = slot;
                }
            }
            if (best != null)
            {
                kickMenuOpen = true;
                kickMenuUserIndex = best.userIndex;
                kickMenuScreenPos = ev.mousePosition;
                SoundManager.PlayButtonClick();
                ev.Use();
            }
        }

        if (!kickMenuOpen) return;
        PartyMemberPreviewSlot target = partyPreviewSlots.Find(sl => sl.userIndex == kickMenuUserIndex);
        if (target == null)
        {
            kickMenuOpen = false;
            return;
        }

        const float menuW = 190f;
        const float menuH = 104f;
        float mx = Mathf.Clamp(kickMenuScreenPos.x - menuW * 0.5f, 10f, PigUI.Width - menuW - 10f);
        float my = Mathf.Clamp(kickMenuScreenPos.y + 12f, 10f, PigUI.Height - menuH - 10f);
        Rect menuRect = new Rect(mx, my, menuW, menuH);
        GUI.Box(menuRect, GUIContent.none, cardStyle);
        DrawFittedLabel(new Rect(mx + 10f, my + 8f, menuW - 20f, 22f), target.playerName ?? "Player", labelBoldStyle, 9);
        if (DrawFittedButton(new Rect(mx + 10f, my + 36f, menuW - 20f, 28f), "KICK FROM PARTY", btnFortniteRedStyle, 9))
        {
            SoundManager.PlayButtonClick();
            net.KickPlayerFromParty(target.userIndex);
            kickMenuOpen = false;
        }
        if (DrawFittedButton(new Rect(mx + 10f, my + 68f, menuW - 20f, 26f), "CANCEL", btnFortniteDarkStyle, 9))
        {
            SoundManager.PlayButtonClick();
            kickMenuOpen = false;
        }

        // Clicking anywhere else closes it
        if (ev != null && ev.type == EventType.MouseDown && !menuRect.Contains(ev.mousePosition))
        {
            kickMenuOpen = false;
        }
    }

    private string directIpJoinInput = "";
    private bool directIpInputInitialized = false;
    private string relayJoinCodeInput = "";
    private bool relayInputInitialized = false;
    private float copyFeedbackTimer = 0f;
    private float copyIpFeedbackTimer = 0f;
    private float copyRelayFeedbackTimer = 0f;

    private async void StartHostViaRelayAsync(PigMultiplayerController net, string roomName, BattlePartyMode mode, bool fillAiMode)
    {
        if (net == null || net.isRelayConnecting) return;
        string code = await net.HostViaRelay(roomName, mode, fillAiMode, PigGame.MAX_MATCH_PLAYERS - 1);
        if (!string.IsNullOrEmpty(code))
        {
            GUIUtility.systemCopyBuffer = code;
            copyRelayFeedbackTimer = Time.time + 3.0f;
        }
    }

    private async void StartJoinViaRelayAsync(PigMultiplayerController net, string joinCode)
    {
        if (net == null || net.isRelayConnecting) return;
        await net.JoinViaRelay(joinCode);
    }

    private void DrawMultiplayerScreen()
    {
        PigMultiplayerController net = PigMultiplayerController.Instance;
        if (net == null)
        {
            DrawFittedLabel(new Rect(50, 100, 400, 30), "Initializing Multiplayer...", headerTitleStyle, 12);
            return;
        }

        if (string.IsNullOrEmpty(tempNickname))
        {
            tempNickname = net.localPlayerName;
        }
        if (!directIpInputInitialized)
        {
            directIpInputInitialized = true;
            directIpJoinInput = !string.IsNullOrEmpty(net.lastJoinIpInput) ? net.lastJoinIpInput : "";
        }
        if (!relayInputInitialized)
        {
            relayInputInitialized = true;
            relayJoinCodeInput = !string.IsNullOrEmpty(net.lastRelayJoinCodeInput) ? net.lastRelayJoinCodeInput : "";
        }

        // ==================== LEFT COLUMN: STATUS, HOST SERVER & ROOM SETUP ====================
        float leftX = 35f;
        float leftY = 75f;
        float leftW = Mathf.Clamp(PigUI.Width * 0.36f, 415f, 455f);
        float leftH = PigUI.Height - leftY - 25f;

        GUI.Box(new Rect(leftX, leftY, leftW, leftH), GUIContent.none, cardStyle);

        // Connection Status Banner calculation
        bool isOnline = net.IsDirectIpActive || net.status == PigMultiplayerController.NetworkStatus.Online;
        string statusText = !string.IsNullOrEmpty(net.statusMessage) ? net.statusMessage.ToUpperInvariant() : (isOnline ? "READY TO PLAY" : "CONNECTING...");
        Color statusCol = (net.isDirectIpConnecting || net.isRelayConnecting) ? new Color(1f, 0.9f, 0.2f) : (isOnline ? new Color(0.2f, 1f, 0.4f) : new Color(1f, 0.75f, 0.25f));
        GUIStyle statStyle = new GUIStyle(headerBadgeStyle)
        {
            alignment = TextAnchor.MiddleCenter,
            fontSize = 11,
            fontStyle = FontStyle.Bold,
            wordWrap = true,
            normal = { textColor = statusCol }
        };

        float innerViewW = leftW - 28f;
        float statH = Mathf.Clamp(statStyle.CalcHeight(new GUIContent(statusText), innerViewW - 20f) + 6f, 22f, 48f);
        float estLeftContentH = 465f + statH;
        bool needLeftScroll = estLeftContentH > (leftH - 20f);
        float cw = needLeftScroll ? (innerViewW - 18f) : (leftW - 40f);

        Rect leftViewRect = new Rect(leftX + 14f, leftY + 12f, leftW - 20f, leftH - 24f);
        Rect leftContentRect = new Rect(0f, 0f, cw, Mathf.Max(leftH - 24f, estLeftContentH));
        if (needLeftScroll)
        {
            PigUI.TouchScroll(leftViewRect, ref mpLeftScroll);
            mpLeftScroll = GUI.BeginScrollView(leftViewRect, mpLeftScroll, leftContentRect);
        }

        float cx = needLeftScroll ? 4f : (leftX + 20f);
        float cy = needLeftScroll ? 4f : (leftY + 16f);

        // Title
        DrawFortniteShadowLabel(new Rect(cx, cy, cw, 28f), "MULTIPLAYER ARENA", labelTitleStyle, new Color(0.2f, 0.95f, 1f), 2f);
        cy += 28f;
        DrawFittedLabel(new Rect(cx, cy, cw, 18f), "UNITY RELAY (INTERNET) + LOCAL WI-FI (LAN)", headerBadgeStyle, 9);
        cy += 20f;

        // Wrapped Connection Status Banner
        DrawFittedLabel(new Rect(cx, cy, cw, statH), statusText, statStyle, 8, allowWrap: true);
        cy += statH + 4f;

        // Address Display Banner: Relay Join Code & Local Wi-Fi
        float ipBoxH = 76f;
        GUI.Box(new Rect(cx, cy, cw, ipBoxH), GUIContent.none, cardInnerStyle);

        // Row 1: Unity Relay Join Code
        bool hasRelayCode = !string.IsNullOrWhiteSpace(net.relayJoinCode);
        string relayDisplay = hasRelayCode
            ? $"RELAY CODE: {net.relayJoinCode} (WORKS ANYWHERE)"
            : "RELAY CODE: (click HOST VIA RELAY below)";
        DrawFittedLabel(new Rect(cx + 10f, cy + 5f, cw - 126f, 20f), relayDisplay, labelBoldStyle, 8);
        string copyRelayLabel = (Time.time < copyRelayFeedbackTimer) ? "COPIED!" : (hasRelayCode ? "COPY RELAY CODE" : "NO CODE");
        GUIStyle copyRelayStyle = (Time.time < copyRelayFeedbackTimer) ? btnFortniteGreenStyle : (hasRelayCode ? btnFortniteCyanStyle : btnFortniteDarkStyle);
        if (DrawFittedButton(new Rect(cx + cw - 112f, cy + 4f, 104f, 25f), copyRelayLabel, copyRelayStyle, 8))
        {
            if (hasRelayCode)
            {
                GUIUtility.systemCopyBuffer = net.relayJoinCode;
                copyRelayFeedbackTimer = Time.time + 2.5f;
                SoundManager.PlayButtonClick();
            }
        }

        // Row 2: LAN IP (Same Wi-Fi)
        string lanDisplay = $"LAN (WI-FI): {net.GetLanShareIp()}:{net.activeDirectIpPort}";
        DrawFittedLabel(new Rect(cx + 10f, cy + 31f, cw - 126f, 20f), lanDisplay, headerBadgeStyle, 8);
        string copyLanLabel = (Time.time < copyIpFeedbackTimer) ? "COPIED!" : "COPY LAN";
        GUIStyle copyLanStyle = (Time.time < copyIpFeedbackTimer) ? btnFortniteGreenStyle : btnFortniteDarkStyle;
        if (DrawFittedButton(new Rect(cx + cw - 112f, cy + 30f, 104f, 25f), copyLanLabel, copyLanStyle, 8))
        {
            GUIUtility.systemCopyBuffer = $"{net.GetLanShareIp()}:{net.activeDirectIpPort}";
            copyIpFeedbackTimer = Time.time + 2.5f;
            SoundManager.PlayButtonClick();
        }

        // Row 3: LAN Auto-Discovery hint
        GUIStyle hintStyle = new GUIStyle(headerBadgeStyle) { fontSize = 10, normal = { textColor = new Color(0.2f, 1f, 0.4f) } };
        DrawFittedLabel(new Rect(cx + 10f, cy + 54f, cw - 118f, 18f), "Wi-Fi: Games auto-appear on right! (Minecraft style)", hintStyle, 8);
        cy += ipBoxH + 8f;

        // Player Nickname Editor
        DrawFittedLabel(new Rect(cx, cy, 108f, 24f), "FIGHTER TAG:", labelBoldStyle, 9);
        string newMpNick = GUI.TextField(new Rect(cx + 112f, cy - 1f, cw - 190f, 26f), tempNickname ?? "", 18);
        if (newMpNick != tempNickname)
        {
            tempNickname = newMpNick;
            if (!string.IsNullOrWhiteSpace(newMpNick))
                SetProfileName(newMpNick, updateEditBuffers: false);
        }
        if (DrawFittedButton(new Rect(cx + cw - 72f, cy - 1f, 72f, 26f), "SAVE", btnFortniteDarkStyle, 9))
        {
            SetProfileName(tempNickname);
            SoundManager.PlayButtonClick();
        }
        cy += 32f;

        if (!net.InRoom)
        {
            // --- HOST A RELAY OR LAN SERVER (ANY PLAYER CAN HOST) ---
            GUI.Box(new Rect(cx, cy, cw, 24f), GUIContent.none, cardInnerStyle);
            GUIStyle subHead = new GUIStyle(headerBadgeStyle)
            {
                alignment = TextAnchor.MiddleCenter,
                fontSize = 11,
                fontStyle = FontStyle.Bold,
                normal = { textColor = new Color(1f, 0.9f, 0.2f) }
            };
            DrawFittedLabel(new Rect(cx + 6f, cy + 3f, cw - 12f, 18f), "HOST A PARTY (RELAY CODE OR LOCAL WI-FI)", subHead, 8);
            cy += 28f;

            // Room Name input
            DrawFittedLabel(new Rect(cx, cy, 96f, 22f), "ROOM NAME:", headerBadgeStyle, 9);
            customRoomName = GUI.TextField(new Rect(cx + 100f, cy - 2f, cw - 100f, 24f), customRoomName, 20);
            cy += 28f;

            // Mode Selector
            BattlePartyMode[] modes = new BattlePartyMode[] { BattlePartyMode.Solo, BattlePartyMode.Duo, BattlePartyMode.Squad };
            string[] modeLabels = new string[] { "SOLO (FFA)", "DUO (2P)", "SQUAD (4P)" };
            float mBtnW = (cw - 12f) / 3f;

            for (int i = 0; i < modes.Length; i++)
            {
                bool isMActive = (customRoomMode == modes[i]);
                GUIStyle mStyle = isMActive ? btnFortniteYellowStyle : btnFortniteDarkStyle;
                if (DrawFittedButton(new Rect(cx + i * (mBtnW + 6f), cy, mBtnW, 28f), modeLabels[i], mStyle, 8))
                {
                    customRoomMode = modes[i];
                    selectedPartyMode = modes[i];
                    SoundManager.PlayButtonClick();
                }
            }
            cy += 34f;

            // Fill AI Toggle
            string fillText = customRoomFillAi ? $"FILL WITH AI: [ ON ] ({PigGame.MAX_MATCH_PLAYERS} FIGHTERS)" : "FILL WITH AI: [ OFF ] (PLAYERS ONLY)";
            GUIStyle fillStyle = customRoomFillAi ? btnFortniteGreenStyle : btnFortniteDarkStyle;
            if (DrawFittedButton(new Rect(cx, cy, cw, 28f), fillText, fillStyle, 8))
            {
                customRoomFillAi = !customRoomFillAi;
                fillAi = customRoomFillAi;
                SoundManager.PlayButtonClick();
            }
            cy += 34f;

            // Host via Unity Relay Action (Zero Port-Forwarding / Works Anywhere)
            string relayHostBtnLabel = net.isRelayConnecting
                ? "STARTING RELAY SERVER..."
                : "HOST VIA RELAY (WORKS ANYWHERE)";
            if (DrawFittedButton(new Rect(cx, cy, cw, 40f), relayHostBtnLabel, btnFortniteCyanStyle, 9))
            {
                if (!net.isRelayConnecting)
                {
                    SoundManager.PlayButtonClick();
                    net.SetPlayerNickname(tempNickname);
                    StartHostViaRelayAsync(net, customRoomName, customRoomMode, customRoomFillAi);
                }
            }
            cy += 44f;

            // Host Local Wi-Fi / LAN Server Action
            if (DrawFittedButton(new Rect(cx, cy, cw, 38f), "HOST LOCAL WI-FI / LAN SERVER", btnFortniteGreenStyle, 9))
            {
                SoundManager.PlayButtonClick();
                net.SetPlayerNickname(tempNickname);
                net.HostByIp(customRoomName, customRoomMode, customRoomFillAi);
                GUIUtility.systemCopyBuffer = $"{net.GetLanShareIp()}:{net.activeDirectIpPort}";
                copyIpFeedbackTimer = Time.time + 3.0f;
            }
            cy += 42f;
        }
        else
        {
            // --- IN A ROOM: LOBBY STATUS, READY UP & LAUNCH CONTROLS ---
            GUI.Box(new Rect(cx, cy, cw, 28f), GUIContent.none, cardInnerStyle);
            GUIStyle subHead = new GUIStyle(headerBadgeStyle)
            {
                alignment = TextAnchor.MiddleCenter,
                fontSize = 11,
                fontStyle = FontStyle.Bold,
                normal = { textColor = new Color(1f, 0.88f, 0.1f) }
            };
            string lobbyHeader = net.isRelayHost
                ? $"RELAY HOST ACTIVE (CODE: {net.relayJoinCode} • PKTS: {net.totalUdpPacketsReceived})"
                : (net.isRelayClient
                    ? $"CONNECTED VIA RELAY (CODE: {net.relayJoinCode})"
                    : (net.isDirectIpHost
                        ? $"LAN SERVER ACTIVE ({net.GetLanShareIp()}:{net.activeDirectIpPort} • PKTS: {net.totalUdpPacketsReceived})"
                        : (net.isDirectIpClient ? $"CONNECTED TO: {net.connectedHostIp}:{net.activeDirectIpPort}" : $"ROOM: \"{net.currentRoomName}\"")));
            DrawFittedLabel(new Rect(cx + 6f, cy + 4f, cw - 12f, 20f), lobbyHeader, subHead, 8);
            cy += 32f;

            if (net.isRelayHost || net.isRelayClient)
            {
                string copyRelayLobby = (Time.time < copyRelayFeedbackTimer)
                    ? $"COPIED RELAY CODE ({net.relayJoinCode})!"
                    : $"COPY RELAY CODE ({net.relayJoinCode})";
                GUIStyle copyRelayLobbyStyle = (Time.time < copyRelayFeedbackTimer) ? btnFortniteGreenStyle : btnFortniteCyanStyle;
                if (DrawFittedButton(new Rect(cx, cy, cw, 28f), copyRelayLobby, copyRelayLobbyStyle, 8))
                {
                    GUIUtility.systemCopyBuffer = net.relayJoinCode;
                    copyRelayFeedbackTimer = Time.time + 2.5f;
                    SoundManager.PlayButtonClick();
                }
                cy += 34f;
            }
            else if (net.isDirectIpHost)
            {
                string copyLanLobby = (Time.time < copyIpFeedbackTimer) ? "COPIED LAN IP!" : $"COPY LAN IP ({net.GetLanShareIp()}:{net.activeDirectIpPort})";
                GUIStyle copyLanLobbyStyle = (Time.time < copyIpFeedbackTimer) ? btnFortniteGreenStyle : btnFortniteDarkStyle;
                if (DrawFittedButton(new Rect(cx, cy, cw, 28f), copyLanLobby, copyLanLobbyStyle, 8))
                {
                    GUIUtility.systemCopyBuffer = $"{net.GetLanShareIp()}:{net.activeDirectIpPort}";
                    copyIpFeedbackTimer = Time.time + 2.5f;
                    SoundManager.PlayButtonClick();
                }
                cy += 34f;
            }
            else
            {
                string shareValue = net.IsDirectIpActive ? net.connectedHostIp : net.currentRoomName;
                string copyBtnLabel = (Time.time < copyFeedbackTimer)
                    ? $"COPIED ({shareValue})!"
                    : $"COPY SERVER IP ({net.connectedHostIp})";
                GUIStyle copyStyle = (Time.time < copyFeedbackTimer) ? btnFortniteGreenStyle : btnFortniteDarkStyle;
                if (DrawFittedButton(new Rect(cx, cy, cw, 28f), copyBtnLabel, copyStyle, 8))
                {
                    GUIUtility.systemCopyBuffer = net.connectedHostIp;
                    copyFeedbackTimer = Time.time + 2.5f;
                    SoundManager.PlayButtonClick();
                }
                cy += 34f;
            }

            int readyCnt = net.GetReadyPartyCount();
            int totalCnt = Mathf.Max(1, net.lobbyPlayers.Count);
            bool allReady = net.AreAllPartyMembersReady();

            DrawFittedLabel(new Rect(cx, cy, cw, 20f), $"MODE: {net.roomPartyMode.ToString().ToUpperInvariant()}  •  {(net.roomFillAi ? "FILL 20 AI" : "HUMANS ONLY")}  •  READY: {readyCnt}/{totalCnt}", headerBadgeStyle, 8);
            cy += 24f;

            // Strictly only the Host can start the match (once all party members are Ready); non-host party members Ready Up!
            if (net.IsHost)
            {
                string startTxt = allReady ? "START MATCH (HOST ONLY)" : $"WAITING FOR PARTY READY ({readyCnt}/{totalCnt})";
                GUIStyle startStyle = allReady ? btnFortniteYellowStyle : btnFortniteDarkStyle;
                if (DrawFittedButton(new Rect(cx, cy, cw, 42f), startTxt, startStyle, 9))
                {
                    SoundManager.PlayButtonClick();
                    net.StartMatch();
                }
                cy += 48f;

                string aiToggleText = net.roomFillAi ? "FILL SLOTS WITH AI: [ ON ]" : "FILL SLOTS WITH AI: [ OFF ]";
                GUIStyle aiStyle = net.roomFillAi ? btnFortniteGreenStyle : btnFortniteDarkStyle;
                if (DrawFittedButton(new Rect(cx, cy, cw, 30f), aiToggleText, aiStyle, 8))
                {
                    SoundManager.PlayButtonClick();
                    net.ToggleFillAiInLobby();
                }
                cy += 36f;
            }
            else
            {
                string readyLabel = net.isLocalReady ? "READY! (WAITING FOR HOST TO START)" : "CLICK TO READY UP";
                GUIStyle readyBtnStyle = net.isLocalReady ? btnFortniteGreenStyle : btnFortniteCyanStyle;
                if (DrawFittedButton(new Rect(cx, cy, cw, 42f), readyLabel, readyBtnStyle, 9))
                {
                    SoundManager.PlayButtonClick();
                    net.ToggleReady();
                }
                cy += 48f;
            }

            // Button to view the Fortnite-style 3D Party Stage on the Main Menu
            if (DrawFittedButton(new Rect(cx, cy, cw, 32f), "VIEW 3D PARTY ON MAIN MENU", btnFortniteCyanStyle, 8))
            {
                SoundManager.PlayTabSwitch();
                currentState = MenuState.Play;
                previewRotation = 180f;
                SyncPartyLobbyPreviewPigs();
                SetMenuCamera();
            }
            cy += 38f;

            // Leave Room Button
            string leaveLabel = net.IsHost ? "CLOSE PARTY (KICKS ALL)" : "LEAVE PARTY";
            if (DrawFittedButton(new Rect(cx, cy, cw, 34f), leaveLabel, btnFortniteRedStyle, 9))
            {
                SoundManager.PlayButtonClick();
                net.LeaveRoom();
                CleanupPartyMemberPreviews();
                SetMenuCamera();
            }
        }

        if (needLeftScroll)
        {
            GUI.EndScrollView();
        }

        // ==================== RIGHT COLUMN: JOIN BY RELAY / LAN & ROOM BROWSER / LOBBY ROSTER ====================
        float rightX = leftX + leftW + 18f;
        float rightY = leftY;
        float rightW = Mathf.Max(340f, PigUI.Width - rightX - 35f);
        float rightH = leftH;

        GUI.Box(new Rect(rightX, rightY, rightW, rightH), GUIContent.none, cardStyle);

        float rx = rightX + 20f;
        float ry = rightY + 18f;
        float rw = rightW - 40f;

        if (!net.InRoom)
        {
            // --- 1. JOIN VIA UNITY RELAY CODE (WORKS ANYWHERE / NO PORT FORWARDING) ---
            DrawFortniteShadowLabel(new Rect(rx, ry, rw, 26f), "JOIN VIA RELAY CODE (WORKS ANYWHERE)", labelTitleStyle, new Color(0.25f, 0.95f, 1f), 2f);
            ry += 28f;

            GUI.Box(new Rect(rx, ry, rw, 48f), GUIContent.none, cardInnerStyle);
            DrawFittedLabel(new Rect(rx + 12f, ry + 12f, 96f, 24f), "RELAY CODE:", labelBoldStyle, 9);
            relayJoinCodeInput = GUI.TextField(new Rect(rx + 112f, ry + 10f, Mathf.Max(80f, rw - 284f), 28f), (relayJoinCodeInput ?? "").ToUpperInvariant(), 16);

            string joinRelayBtnText = net.isRelayConnecting ? "JOINING..." : "JOIN VIA RELAY CODE";
            if (DrawFittedButton(new Rect(rx + rw - 164f, ry + 8f, 152f, 32f), joinRelayBtnText, btnFortniteCyanStyle, 8))
            {
                if (!string.IsNullOrWhiteSpace(relayJoinCodeInput) && !net.isRelayConnecting)
                {
                    SoundManager.PlayButtonClick();
                    net.SetPlayerNickname(tempNickname);
                    StartJoinViaRelayAsync(net, relayJoinCodeInput);
                }
            }
            ry += 56f;

            // --- 2. LOCAL WI-FI GAMES (MINECRAFT / L4D2 AUTO-DISCOVERY) ---
            var lanServers = PigLanDiscovery.GetActiveServers();
            if (lanServers.Count > 0)
            {
                DrawFortniteShadowLabel(new Rect(rx, ry, rw, 26f), $"LOCAL WI-FI GAMES ({lanServers.Count}) - AUTO DISCOVERY", labelTitleStyle, new Color(1f, 0.88f, 0.15f), 2f);
                ry += 28f;

                for (int i = 0; i < lanServers.Count; i++)
                {
                    var srv = lanServers[i];
                    float cardH = 54f;
                    GUI.Box(new Rect(rx, ry, rw, cardH), GUIContent.none, cardInnerStyle);

                    string srvTitle = $"{srv.hostName}'s Arena";
                    DrawFittedLabel(new Rect(rx + 12f, ry + 6f, rw - 146f, 20f), srvTitle, labelBoldStyle, 9);

                    string srvDetail = $"LAN IP: {srv.ipAddress}:{srv.port}  •  MODE: {srv.mode.ToString().ToUpperInvariant()}  •  {srv.playerCount} PLAYER(S)";
                    DrawFittedLabel(new Rect(rx + 12f, ry + 28f, rw - 146f, 18f), srvDetail, headerBadgeStyle, 8);

                    if (DrawFittedButton(new Rect(rx + rw - 134f, ry + 8f, 122f, 38f), "1-CLICK JOIN", btnFortniteGreenStyle, 9))
                    {
                        SoundManager.PlayButtonClick();
                        net.SetPlayerNickname(tempNickname);
                        net.ConnectByIp($"{srv.ipAddress}:{srv.port}");
                    }
                    ry += cardH + 8f;
                }
            }
            else
            {
                GUI.Box(new Rect(rx, ry, rw, 36f), GUIContent.none, cardInnerStyle);
                GUIStyle searchingStyle = new GUIStyle(headerBadgeStyle)
                {
                    alignment = TextAnchor.MiddleCenter,
                    fontSize = 11,
                    wordWrap = true,
                    normal = { textColor = new Color(0.7f, 0.85f, 1f) }
                };
                DrawFittedLabel(new Rect(rx + 10f, ry + 4f, rw - 20f, 28f), "LOCAL WI-FI: Scanning... (Matches on same Wi-Fi appear here automatically)", searchingStyle, 8, allowWrap: true);
                ry += 42f;
            }

            // --- 3. MANUAL LAN IP CONNECT (FALLBACK FOR SAME WI-FI) ---
            DrawFortniteShadowLabel(new Rect(rx, ry, rw, 26f), "MANUAL LAN IP CONNECT (SAME WI-FI FALLBACK)", labelTitleStyle, new Color(0.3f, 1f, 0.55f), 2f);
            ry += 28f;

            GUI.Box(new Rect(rx, ry, rw, 48f), GUIContent.none, cardInnerStyle);
            DrawFittedLabel(new Rect(rx + 12f, ry + 12f, 96f, 24f), "LAN IP:", labelBoldStyle, 9);
            directIpJoinInput = GUI.TextField(new Rect(rx + 112f, ry + 10f, Mathf.Max(80f, rw - 248f), 28f), directIpJoinInput ?? "", 128);

            if (DrawFittedButton(new Rect(rx + rw - 128f, ry + 8f, 116f, 32f), "JOIN LAN IP", btnFortniteGreenStyle, 9))
            {
                if (!string.IsNullOrWhiteSpace(directIpJoinInput))
                {
                    SoundManager.PlayButtonClick();
                    net.SetPlayerNickname(tempNickname);
                    net.ConnectByIp(directIpJoinInput);
                }
            }
            ry += 56f;

            // --- 4. MULTIPLAYER GUIDE (UNITY RELAY & LOCAL WI-FI) ---
            DrawFortniteShadowLabel(new Rect(rx, ry, rw, 28f), "HOW TO HOST & JOIN (RELAY & WI-FI)", labelTitleStyle, Color.white, 2f);
            ry += 32f;

            float guideH = Mathf.Max(110f, rightH - (ry - rightY) - 18f);
            GUI.Box(new Rect(rx, ry, rw, guideH), GUIContent.none, cardInnerStyle);

            GUIStyle guideTitleStyle = new GUIStyle(labelBoldStyle)
            {
                fontSize = 13,
                wordWrap = true,
                normal = { textColor = new Color(1f, 0.88f, 0.15f) }
            };
            GUIStyle guideItemStyle = new GUIStyle(headerBadgeStyle)
            {
                fontSize = 11,
                wordWrap = true,
                normal = { textColor = Color.white }
            };

            string gTitle = "TWO WAYS TO PLAY WITH FRIENDS:";
            string[] gItems = new string[]
            {
                "• Play Over the Internet (Anywhere): Click 'HOST VIA RELAY' on the left to get a 6-character Relay Code, then share that code with your friends to paste into 'RELAY CODE' above.",
                "• Play on the Same Wi-Fi (LAN): Click 'HOST LOCAL WI-FI / LAN SERVER' on the left. Friends on your Wi-Fi will see your game appear automatically under 'LOCAL WI-FI GAMES' for 1-click joining.",
                "• Manual LAN Fallback: If your Wi-Fi blocks broadcast packets, type the host's LAN (WI-FI) IP:port into the 'LAN IP' box above and click 'JOIN LAN IP'."
            };

            float textW = rw - 36f;
            float totalGuideTextH = Mathf.Max(22f, guideTitleStyle.CalcHeight(new GUIContent(gTitle), textW) + 4f) + 6f;
            for (int i = 0; i < gItems.Length; i++)
            {
                totalGuideTextH += Mathf.Max(20f, guideItemStyle.CalcHeight(new GUIContent(gItems[i]), textW) + 4f) + 4f;
            }

            Rect guideViewRect = new Rect(rx + 6f, ry + 8f, rw - 12f, guideH - 16f);
            Rect guideContentRect = new Rect(0f, 0f, textW, Mathf.Max(guideH - 16f, totalGuideTextH));
            PigUI.TouchScroll(guideViewRect, ref mpGuideScroll);
            mpGuideScroll = GUI.BeginScrollView(guideViewRect, mpGuideScroll, guideContentRect);

            float gy = 2f;
            float titleH = Mathf.Max(22f, guideTitleStyle.CalcHeight(new GUIContent(gTitle), textW) + 4f);
            DrawFittedLabel(new Rect(8f, gy, textW - 8f, titleH), gTitle, guideTitleStyle, 9, allowWrap: true);
            gy += titleH + 4f;

            for (int i = 0; i < gItems.Length; i++)
            {
                float lineH = Mathf.Max(20f, guideItemStyle.CalcHeight(new GUIContent(gItems[i]), textW) + 4f);
                DrawFittedLabel(new Rect(8f, gy, textW - 8f, lineH), gItems[i], guideItemStyle, 8, allowWrap: true);
                gy += lineH + 3f;
            }

            GUI.EndScrollView();
        }
        else
        {
            // Lobby Connected Players Roster + Host Kick Controls
            int readyCnt = net.GetReadyPartyCount();
            DrawFortniteShadowLabel(new Rect(rx, ry, rw, 30f), $"PLAYERS IN LOBBY ({net.lobbyPlayers.Count}/{PigGame.MAX_MATCH_PLAYERS}  •  {readyCnt} READY)", labelTitleStyle, Color.white, 2f);
            ry += 38f;

            float listH = rightH - 75f;
            Rect viewRect = new Rect(rx, ry, rw, listH);
            float totalContentH = Mathf.Max(listH, net.lobbyPlayers.Count * 56f + 10f);
            Rect scrollContentRect = new Rect(0, 0, rw - 20f, totalContentH);

            PigUI.TouchScroll(viewRect, ref lobbyListScroll);

            lobbyListScroll = GUI.BeginScrollView(viewRect, lobbyListScroll, scrollContentRect);

            for (int i = 0; i < net.lobbyPlayers.Count; i++)
            {
                var p = net.lobbyPlayers[i];
                if (p == null) continue;
                float rowY = i * 54f + 4f;

                GUI.Box(new Rect(0, rowY, rw - 24f, 48f), GUIContent.none, cardInnerStyle);

                string prefix = p.isHost ? "[HOST]" : $"#{i + 1}";
                string skinDisplay = GetFriendlySkinName(p.skinPath);
                string nameDisplay = $"{prefix}  {p.name}  •  <color=#59e6ff>{skinDisplay}</color>";

                bool canKickThisPlayer = net.IsHost && !p.isHost && p.index != net.LocalUserIndex;
                float nameMaxW = canKickThisPlayer ? (rw - 240f) : (rw - 165f);
                DrawFittedLabel(new Rect(14f, rowY + 13f, Mathf.Max(120f, nameMaxW), 22f), nameDisplay, labelBoldStyle, 9);

                string readyTxt = p.isReady ? "READY" : "NOT READY";
                Color readyCol = p.isReady ? new Color(0.2f, 1f, 0.4f) : new Color(1f, 0.8f, 0.2f);
                GUIStyle rBadgeStyle = new GUIStyle(headerBadgeStyle)
                {
                    alignment = TextAnchor.MiddleRight,
                    fontSize = 12,
                    fontStyle = FontStyle.Bold,
                    normal = { textColor = readyCol }
                };

                float badgeRightOffset = canKickThisPlayer ? 220f : 145f;
                DrawFittedLabel(new Rect(rw - badgeRightOffset, rowY + 13f, 110f, 22f), readyTxt, rBadgeStyle, 8);

                if (canKickThisPlayer)
                {
                    if (DrawFittedButton(new Rect(rw - 102f, rowY + 9f, 68f, 30f), "KICK", btnFortniteRedStyle, 9))
                    {
                        SoundManager.PlayButtonClick();
                        net.KickPlayerFromParty(p.index);
                        break; // lobbyPlayers just changed; redraw next frame
                    }
                }
            }

            GUI.EndScrollView();
        }
    }

    // ======================== TAB 2: HERO LOCKER ========================

    private Vector2 lockerScroll = Vector2.zero;

    private void DrawLockerScreen() => DrawLockerPanel(new Rect(35f, 75f, Mathf.Clamp(PigUI.Width * 0.40f, 440f, 500f), PigUI.Height - 100f));

    public void DrawLockerPanel(Rect area, bool nextMatch = false)
    {
        EnsureSharedPanelStyles();
        if (skins.Count == 0) return;
        float pX = area.x;
        float pY = area.y;
        float pW = area.width;
        float pH = area.height;

        GUI.Box(new Rect(pX, pY, pW, pH), GUIContent.none, cardStyle);

        float cx = pX + 22f;
        float cy = pY + 20f;
        float cw = pW - 44f;

        DrawFortniteShadowLabel(new Rect(cx, cy, cw, 30f), "HERO LOCKER & CUSTOMIZER", labelTitleStyle, Color.white, 2f);
        cy += 30f;
        DrawFittedLabel(new Rect(cx, cy, cw, 20f), $"SELECT YOUR FIGHTER ({skins.Count} SKINS) • {(nextMatch ? "APPLIES NEXT MATCH" : "SCROLL & DRAG TO ROTATE 360°")}", labelSubtitleStyle, 8);
        cy += 26f;

        // Reserve dedicated space at bottom for the Equip button + Quick Skin Bio box so it never gets squashed
        SkinInfo curPreview = skins[previewSkinIndex];
        GUIStyle bioStyle = sharedBioStyle;
        string lockerBio = $"SPEED: {curPreview.speedRating}  POWER: {curPreview.powerRating}  AGILITY: {curPreview.agilityRating}  ARMOR: {curPreview.armorRating}\n{curPreview.GetPowersText()}";
        float neededBioDescH = Mathf.Max(46f, bioStyle.CalcHeight(new GUIContent(lockerBio), cw - 30f) + 6f);
        float bioBoxH = Mathf.Max(96f, neededBioDescH + 44f);
        float listH = Mathf.Max(120f, pH - (cy - pY) - 62f - bioBoxH - 22f);

        // Scrollable Skin Cards Carousel / List (shows ALL 7 pigs!)
        GUI.Box(new Rect(cx, cy, cw, listH), GUIContent.none, cardInnerStyle);

        float cardItemH = 50f;
        float contentH = Mathf.Max(listH - 12f, skins.Count * (cardItemH + 8f) + 12f);
        Rect scrollViewRect = new Rect(cx + 4f, cy + 4f, cw - 8f, listH - 8f);
        Rect scrollContentRect = new Rect(0f, 0f, cw - 28f, contentH);

        PigUI.TouchScroll(scrollViewRect, ref lockerScroll);

        lockerScroll = GUI.BeginScrollView(scrollViewRect, lockerScroll, scrollContentRect);
        for (int i = 0; i < skins.Count; i++)
        {
            SkinInfo skin = skins[i];
            bool isSelected = (previewSkinIndex == i);
            bool isEquipped = (equippedSkinIndex == i);

            float itemY = 6f + i * (cardItemH + 8f);
            bool canTry = !nextMatch && !InParty;
            Rect itemRect = new Rect(6f, itemY, cw - 36f - (canTry ? 78f : 0f), cardItemH);
            if (canTry && DrawFittedButton(new Rect(itemRect.xMax + 6f, itemY + 6f, 72f, cardItemH - 12f), "TRY", btnFortniteCyanStyle, 8))
            {
                StartTraining(i);   // trains as this pig without changing the equipped one
            }

            GUIStyle itemStyle = isSelected ? btnFortniteYellowStyle : btnFortniteDarkStyle;
            string equipBadge = isEquipped ? " [EQUIPPED]" : "";
            string itemLabel = $"{skin.displayName.ToUpper()}  •  {skin.rarity}{equipBadge}";

            if (DrawFittedButton(itemRect, itemLabel, itemStyle, 9))
            {
                if (previewSkinIndex != i || equippedSkinIndex != i)
                {
                    SoundManager.PlayEquip();
                    previewSkinIndex = i;
                    equippedSkinIndex = i;
                    SaveEquippedPreference();
                    if (!nextMatch) SpawnPreviewPig();
                    // Skin broadcasts update the lobby roster, never the current fighter.
                    if (PigMultiplayerController.Instance != null)
                    {
                        PigMultiplayerController.Instance.BroadcastLocalSkin();
                    }
                }
            }
        }
        GUI.EndScrollView();
        cy += listH + 14f;

        // Big Fortnite Equip Button (+ TRY THIS PIG when offline)
        bool alreadyEquipped = (equippedSkinIndex == previewSkinIndex);
        if (!nextMatch && !InParty)
        {
            float tryW = Mathf.Min(150f, cw * 0.36f);
            if (DrawFittedButton(new Rect(cx + cw - tryW, cy, tryW, 48f), "TRY THIS PIG", btnFortniteYellowStyle, 8))
                StartTraining(previewSkinIndex);
            cw -= tryW + 8f;
        }

        if (alreadyEquipped)
        {
            DrawFittedBox(new Rect(cx, cy, cw, 48f), nextMatch ? "EQUIPPED FOR NEXT MATCH" : "CURRENTLY EQUIPPED IN BATTLE (SYNCED TO PARTY)", btnFortniteGreenStyle, 9);
        }
        else
        {
            if (DrawFittedButton(new Rect(cx, cy, cw, 48f), $"EQUIP {curPreview.displayName.ToUpper()}", btnFortniteCyanStyle, 9))
            {
                SoundManager.PlayEquip();
                equippedSkinIndex = previewSkinIndex;
                SaveEquippedPreference();
                if (PigMultiplayerController.Instance != null)
                {
                    PigMultiplayerController.Instance.BroadcastLocalSkin();
                }
            }
        }
        cy += 58f;
        cw = pW - 44f;

        // Quick Skin Bio
        float finalBioH = Mathf.Max(88f, pH - (cy - pY) - 16f);
        GUI.Box(new Rect(cx, cy, cw, finalBioH), GUIContent.none, cardInnerStyle);
        DrawFortniteShadowLabel(new Rect(cx + 14f, cy + 10f, cw - 28f, 22f), $"SIGNATURE POWER: {curPreview.abilityName.ToUpper()}", labelBoldStyle, new Color(1f, 0.88f, 0.15f), 1.5f);

        DrawFittedLabel(new Rect(cx + 14f, cy + 34f, cw - 28f, finalBioH - 42f), lockerBio, bioStyle, 9, allowWrap: true);
    }

    // ======================== TAB 3: COMBAT CODEX ========================

    private Vector2 codexLeftScroll = Vector2.zero;
    private Vector2 codexRightScroll = Vector2.zero;

    private void DrawCodexScreen() => DrawCodexPanel(new Rect(35f, 75f, PigUI.Width - 70f, PigUI.Height - 120f));

    public void DrawCodexPanel(Rect area, bool nextMatch = false)
    {
        EnsureSharedPanelStyles();
        float pY = area.y;
        float pH = area.height;

        // ==================== 1. LEFT PANEL: CONTROLS, MOVEMENT TECH & BATTLE ROYALE RULES ====================
        float leftX = area.x;
        float leftW = (area.width - 18f) * 0.48f;
        GUI.Box(new Rect(leftX, pY, leftW, pH), GUIContent.none, cardStyle);

        float lx = leftX + 20f;
        float ly = pY + 18f;
        float lw = leftW - 40f;

        DrawFortniteShadowLabel(new Rect(lx, ly, lw, 28f), "TACTICAL COMBAT CODEX", labelTitleStyle, Color.white, 2f);
        ly += 30f;
        DrawFittedLabel(new Rect(lx, ly, lw, 18f), "Controls, advanced movement tech, island rules & career rewards.", labelSubtitleStyle, 8);
        ly += 24f;

        string[,] controlRows = GetCodexControlRows();

        float sw = lw - 22f;
        float keyColW = 132f;
        float descColW = sw - keyColW - 28f;
        float keyH = 38f + controlRows.GetLength(0) * 20f;

        GUIStyle wrapGuideStyle = sharedWrapStyle;
        string[,] guideRows = GetCodexGuideRows();

        float totalGuideH = 0f;
        for (int g = 0; g < guideRows.GetLength(0); g++)
        {
            float dH = Mathf.Max(34f, wrapGuideStyle.CalcHeight(new GUIContent(guideRows[g, 1]), sw - 20f) + 6f);
            totalGuideH += (dH + 28f) + 8f;
        }

        float totalLeftScrollH = keyH + 14f + 26f + totalGuideH + 12f;
        Rect leftViewRect = new Rect(lx, ly, lw, pH - 68f);
        Rect leftContentRect = new Rect(0f, 0f, lw - 20f, Mathf.Max(pH - 68f, totalLeftScrollH));
        PigUI.TouchScroll(leftViewRect, ref codexLeftScroll);
        codexLeftScroll = GUI.BeginScrollView(leftViewRect, codexLeftScroll, leftContentRect);

        float sx = 0f;
        float sy = 0f;

        // Controls Card (2-column aligned & fitted)
        GUI.Box(new Rect(sx, sy, sw, keyH), GUIContent.none, cardInnerStyle);
        DrawFortniteShadowLabel(new Rect(sx + 12f, sy + 8f, sw - 24f, 20f), "FORTNITE-STYLE AIM & MOVEMENT CONTROLS", labelBoldStyle, new Color(1f, 0.88f, 0.15f), 1.5f);

        GUIStyle keyBadgeStyle = sharedKeyBadgeStyle;

        float rowY = sy + 32f;
        for (int r = 0; r < controlRows.GetLength(0); r++)
        {
            DrawFittedLabel(new Rect(sx + 12f, rowY, keyColW, 18f), controlRows[r, 0], keyBadgeStyle, 8);
            DrawFittedLabel(new Rect(sx + 16f + keyColW, rowY, descColW, 18f), controlRows[r, 1], labelRegularStyle, 8);
            rowY += 20f;
        }
        sy += keyH + 14f;

        DrawFortniteShadowLabel(new Rect(sx, sy, sw, 22f), "BATTLE ROYALE & ISLAND SURVIVAL GUIDE", labelBoldStyle, new Color(0.25f, 0.95f, 1f), 1.5f);
        sy += 26f;

        for (int g = 0; g < guideRows.GetLength(0); g++)
        {
            DrawAbilityRow(sx, ref sy, sw, guideRows[g, 0], guideRows[g, 1]);
        }

        GUI.EndScrollView();

        // ==================== 2. RIGHT PANEL: COMPLETE FIGHTER ROSTER & SIGNATURE POWERS ====================
        float rightX = leftX + leftW + 18f;
        float rightW = area.xMax - rightX;

        GUI.Box(new Rect(rightX, pY, rightW, pH), GUIContent.none, cardStyle);

        float rx = rightX + 20f;
        float ry = pY + 18f;
        float rw = rightW - 40f;

        DrawFortniteShadowLabel(new Rect(rx, ry, rw, 28f), $"FIGHTER ROSTER & POWERS ({skins.Count} PIGS)", labelTitleStyle, Color.white, 2f);
        ry += 30f;
        DrawFittedLabel(new Rect(rx, ry, rw, 18f), nextMatch ? "Equip a fighter for your next match. Your current pig stays in battle." : "Click any fighter below to preview on the 3D stage or equip for battle.", labelSubtitleStyle, 8);
        ry += 24f;

        GUIStyle wrapDescStyle = sharedWrapStyle;
        float cardW = rw - 22f;
        float rightViewH = pH - 68f;

        float rightContentH = 8f;
        for (int i = 0; i < skins.Count; i++)
        {
            float dH = Mathf.Max(52f, wrapDescStyle.CalcHeight(new GUIContent($"{skins[i].description}\n{skins[i].GetPowersText()}"), cardW - 24f) + 8f);
            rightContentH += (82f + dH) + 10f;
        }

        Rect rightViewRect = new Rect(rx, ry, rw, rightViewH);
        Rect rightContentRect = new Rect(0f, 0f, rw - 20f, Mathf.Max(rightViewH, rightContentH));

        PigUI.TouchScroll(rightViewRect, ref codexRightScroll);

        codexRightScroll = GUI.BeginScrollView(rightViewRect, codexRightScroll, rightContentRect);

        float cardY = 0f;
        for (int i = 0; i < skins.Count; i++)
        {
            SkinInfo s = skins[i];
            bool isPreviewed = (previewSkinIndex == i);
            bool isEquipped = (equippedSkinIndex == i);

            string fullCodexText = $"{s.description}\n{s.GetPowersText()}";
            float descH = Mathf.Max(52f, wrapDescStyle.CalcHeight(new GUIContent(fullCodexText), cardW - 24f) + 8f);
            float itemH = 82f + descH;

            GUI.Box(new Rect(0f, cardY, cardW, itemH), GUIContent.none, cardInnerStyle);

            // Header line: Fighter Name + Rarity
            string statusTag = isEquipped ? "  [EQUIPPED]" : (isPreviewed ? "  [PREVIEWING]" : "");
            DrawFortniteShadowLabel(new Rect(12f, cardY + 8f, cardW - 140f, 22f), $"{s.displayName.ToUpper()} • {s.rarity}{statusTag}", labelBoldStyle, s.rarityColor, 1.2f);

            // Preview / Equip action button
            string btnTxt = isEquipped ? (nextMatch ? "NEXT MATCH" : "EQUIPPED") : (isPreviewed ? "EQUIP NOW" : "PREVIEW");
            GUIStyle btnSt = isEquipped ? btnFortniteGreenStyle : (isPreviewed ? btnFortniteYellowStyle : btnFortniteCyanStyle);
            if (DrawFittedButton(new Rect(cardW - 122f, cardY + 7f, 110f, 26f), btnTxt, btnSt, 8))
            {
                SoundManager.PlayEquip();
                previewSkinIndex = i;
                equippedSkinIndex = i;
                SaveEquippedPreference();
                if (!nextMatch) SpawnPreviewPig();
                if (PigMultiplayerController.Instance != null)
                {
                    PigMultiplayerController.Instance.BroadcastLocalSkin();
                }
            }

            // Ability name & description
            DrawFittedLabel(new Rect(12f, cardY + 33f, cardW - 24f, 18f), s.GetPowersHeader(), labelBoldStyle, 9);
            DrawFittedLabel(new Rect(12f, cardY + 52f, cardW - 24f, descH), fullCodexText, wrapDescStyle, 8, allowWrap: true);

            // Compact stat summary line
            DrawFittedLabel(
                new Rect(12f, cardY + 54f + descH, cardW - 24f, 20f),
                $"STATS  —  SPEED: {(int)s.speedRating}   •   RAM FORCE: {(int)s.powerRating}   •   AGILITY: {(int)s.agilityRating}   •   DURABILITY: {(int)s.armorRating}",
                labelRegularStyle, 8);

            cardY += itemH + 10f;
        }

        GUI.EndScrollView();
    }

    private void DrawAbilityRow(float cx, ref float cy, float cw, string title, string desc)
    {
        EnsureSharedPanelStyles();
        GUIStyle wrapStyle = sharedWrapStyle;
        float descH = Mathf.Max(34f, wrapStyle.CalcHeight(new GUIContent(desc), cw - 20f) + 6f);
        float h = descH + 28f;
        GUI.Box(new Rect(cx, cy, cw, h), GUIContent.none, cardInnerStyle);
        DrawFittedLabel(new Rect(cx + 10f, cy + 5f, cw - 20f, 18f), title, labelBoldStyle, 9);
        DrawFittedLabel(new Rect(cx + 10f, cy + 24f, cw - 20f, descH), desc, wrapStyle, 8, allowWrap: true);
        cy += h + 8f;
    }

    // ======================== TAB 4: SETTINGS & CUSTOMIZABLE KEY BINDS ========================

    private Vector2 settingsScroll = Vector2.zero;
    private Vector2 keybindsScroll = Vector2.zero;
    private int waitingForRebindIndex = -1;

    public bool IsRebindingKey => waitingForRebindIndex >= 0;
    private int rebindInputFrame = -1;
    private int rebindStartedFrame = -1;
    private int rebindFinishedFrame = -1;
    public bool RebindHandledThisFrame => rebindFinishedFrame == Time.frameCount;
    public void CancelKeyRebind()
    {
        if (IsRebindingKey) rebindFinishedFrame = Time.frameCount;
        waitingForRebindIndex = -1;
    }

    public void ProcessSettingsRebindInput()
    {
        if (!IsRebindingKey || Time.frameCount <= rebindStartedFrame || rebindInputFrame == Time.frameCount) return;
        rebindInputFrame = Time.frameCount;
        if (PigKeybinds.WasKeyCodePressedThisFrame(KeyCode.Escape)) CancelKeyRebind();
        else if (PigKeybinds.TryDetectAnyPressedKey(out KeyCode pressedKey))
        {
            PigKeybinds.SetKey(PigKeybinds.AllActions[waitingForRebindIndex], pressedKey);
            CancelKeyRebind();
            SoundManager.PlayEquip();
        }
    }

    private void DrawSettingsScreen() => DrawSettingsPanel(new Rect(35f, 75f, PigUI.Width - 70f, PigUI.Height - 100f));

    public void DrawSettingsPanel(Rect area, Action requestQuit = null)
    {
        float pX = area.x;
        float pY = area.y;
        float pW = (area.width - 18f) * 0.48f;
        float pH = area.height;

        GUI.Box(new Rect(pX, pY, pW, pH), GUIContent.none, cardStyle);

        float cx = pX + 20f;
        float cy = pY + 18f;
        float cw = pW - 40f;

        DrawFortniteShadowLabel(new Rect(cx, cy, cw, 28f), "SYSTEM, FPS CAP & DISPLAY SETTINGS", labelTitleStyle, Color.white, 2f);
        cy += 30f;
        DrawFittedLabel(new Rect(cx, cy, cw, 18f), "CONFIGURE FPS CAP, RESIZABLE WINDOWED MODE, GRAPHICS & AUDIO.", labelSubtitleStyle, 8);
        cy += 24f;

        Rect viewRect = new Rect(cx, cy, cw, pH - 80f);
        Rect contentRect = new Rect(0f, 0f, cw - 20f, 695f + (PigTouchControls.TouchMode ? TouchSettingsHeight : 0f));
        PigUI.TouchScroll(viewRect, ref settingsScroll);
        settingsScroll = GUI.BeginScrollView(viewRect, settingsScroll, contentRect);

        float sx = 0f;
        float sy = 0f;
        float sw = cw - 24f;

        // 1. FPS Cap & VSync (Fixes 99% GPU / 50% CPU usage!)
        int curFpsCap = PlayerPrefs.GetInt(PREF_FPS_CAP, 60);
        bool curVsync = PlayerPrefs.GetInt(PREF_VSYNC, 0) == 1;
        string fpsDisplay = curFpsCap <= 0 ? "UNLIMITED" : $"{curFpsCap} FPS";
        DrawFittedLabel(new Rect(sx, sy, sw, 20f), $"FRAME RATE CAP (CURRENT: {fpsDisplay} • VSYNC {(curVsync ? "ON" : "OFF")}):", labelBoldStyle, 9);
        sy += 22f;

        int[] fpsOptions = new int[] { 30, 60, 120, 144, 240, -1 };
        string[] fpsLabels = new string[] { "30", "60", "120", "144", "240", "UNLIM" };
        float fpsBtnW = (sw - 30f) / 6f;
        for (int i = 0; i < fpsOptions.Length; i++)
        {
            bool isSel = (curFpsCap == fpsOptions[i]);
            GUIStyle fStyle = isSel ? btnFortniteYellowStyle : btnFortniteDarkStyle;
            if (DrawFittedButton(new Rect(sx + i * (fpsBtnW + 6f), sy, fpsBtnW, 32f), fpsLabels[i], fStyle, 8))
            {
                SoundManager.PlayButtonClick();
                ApplyFpsCapSetting(fpsOptions[i], curVsync);
            }
        }
        sy += 38f;

        string vsyncLabel = curVsync ? "VSYNC: [ ON ] (SYNC TO MONITOR REFRESH)" : "VSYNC: [ OFF ] (USE EXACT FPS CAP ABOVE)";
        if (DrawFittedButton(new Rect(sx, sy, sw, 30f), vsyncLabel, curVsync ? btnFortniteGreenStyle : btnFortniteDarkStyle, 8))
        {
            SoundManager.PlayButtonClick();
            ApplyFpsCapSetting(curFpsCap, !curVsync);
        }
        sy += 38f;

        if (DrawFittedButton(new Rect(sx, sy, sw, 30f), "SHOW FPS COUNTER: " + (PigFpsCounter.Visible ? "ON" : "OFF") + "  [F7]", PigFpsCounter.Visible ? btnFortniteGreenStyle : btnFortniteDarkStyle, 8))
        {
            SoundManager.PlayButtonClick();PigFpsCounter.Visible = !PigFpsCounter.Visible;
        }
        sy += 38f;

        // 2. Display Mode & Fixed Windowed Resizable Presets
        DrawFittedLabel(new Rect(sx, sy, sw, 20f), "DISPLAY MODE & WINDOWED RESIZING (F11 / ALT+ENTER):", labelBoldStyle, 9);
        sy += 22f;
        float dmBtnW = (sw - 16f) / 3f;
        FullScreenMode curMode = Screen.fullScreenMode;
        bool isBorderless = Screen.fullScreen && (curMode == FullScreenMode.FullScreenWindow || curMode == FullScreenMode.MaximizedWindow);
        bool isExclusive = Screen.fullScreen && curMode == FullScreenMode.ExclusiveFullScreen;
        bool isWindowed = !Screen.fullScreen || curMode == FullScreenMode.Windowed;

        if (DrawFittedButton(new Rect(sx, sy, dmBtnW, 34f), "BORDERLESS", isBorderless ? btnFortniteYellowStyle : btnFortniteDarkStyle, 8))
        {
            SetDisplayWindowMode(FullScreenMode.FullScreenWindow);
        }
        if (DrawFittedButton(new Rect(sx + dmBtnW + 8f, sy, dmBtnW, 34f), "FULLSCREEN", isExclusive ? btnFortniteYellowStyle : btnFortniteDarkStyle, 8))
        {
            SetDisplayWindowMode(FullScreenMode.ExclusiveFullScreen);
        }
        if (DrawFittedButton(new Rect(sx + (dmBtnW + 8f) * 2f, sy, dmBtnW, 34f), "WINDOWED", isWindowed ? btnFortniteYellowStyle : btnFortniteDarkStyle, 8))
        {
            SetDisplayWindowMode(FullScreenMode.Windowed);
        }
        sy += 40f;

        DrawFittedLabel(new Rect(sx, sy, sw, 18f), "WINDOWED SIZE PRESETS (DRAG CORNERS TO RESIZE ANYTIME):", headerBadgeStyle, 8);
        sy += 20f;
        int[,] winPresets = new int[,] { { 1280, 720 }, { 1600, 900 }, { 1920, 1080 } };
        string[] winLabels = new string[] { "1280 x 720 (HD)", "1600 x 900 (HD+)", "1920 x 1080 (FHD)" };
        for (int i = 0; i < 3; i++)
        {
            int pw = winPresets[i, 0];
            int ph = winPresets[i, 1];
            bool activePreset = isWindowed && Mathf.Abs(Screen.width - pw) < 25 && Mathf.Abs(Screen.height - ph) < 25;
            if (DrawFittedButton(new Rect(sx + i * (dmBtnW + 8f), sy, dmBtnW, 30f), winLabels[i], activePreset ? btnFortniteCyanStyle : btnFortniteDarkStyle, 8))
            {
                SetWindowedResolution(pw, ph);
            }
        }
        sy += 38f;

        // 3. Master & SFX Volume Sliders
        DrawFittedLabel(new Rect(sx, sy, sw, 20f), $"MASTER AUDIO VOLUME: {(int)(masterVol * 100f)}%", labelBoldStyle, 9);
        sy += 22f;
        float newMaster = GUI.HorizontalSlider(new Rect(sx, sy, sw, 20f), masterVol, 0f, 1.0f);
        if (Mathf.Abs(newMaster - masterVol) > 0.01f)
        {
            masterVol = newMaster;
            SoundManager.SetMasterVolume(masterVol);
        }
        sy += 26f;

        DrawFittedLabel(new Rect(sx, sy, sw, 20f), $"SFX & COMBAT VOLUME: {(int)(sfxVol * 100f)}%", labelBoldStyle, 9);
        sy += 22f;
        float newSfx = GUI.HorizontalSlider(new Rect(sx, sy, sw, 20f), sfxVol, 0f, 1.0f);
        if (Mathf.Abs(newSfx - sfxVol) > 0.01f)
        {
            sfxVol = newSfx;
            SoundManager.SetSfxVolume(sfxVol);
        }
        sy += 28f;

        // 4. Mouse Sensitivity & Camera FOV
        DrawFittedLabel(new Rect(sx, sy, sw, 20f), $"CAMERA SENSITIVITY: {cameraSensitivity:F1}X", labelBoldStyle, 9);
        sy += 22f;
        cameraSensitivity = GUI.HorizontalSlider(new Rect(sx, sy, sw, 20f), cameraSensitivity, 0.2f, 2.5f);
        PlayerPrefs.SetFloat(PREF_SENSITIVITY, cameraSensitivity);
        sy += 26f;

        string fovTag = Mathf.Abs(cameraFov - RobloxCameraController.DefaultFieldOfView) < 2f
            ? "[ DEFAULT ]" : (cameraFov <= 60f ? "[ TIGHT ]" : (cameraFov <= 90f ? "[ WIDE ]" : "[ ULTRA-WIDE ]"));
        DrawFittedLabel(new Rect(sx, sy, sw, 20f), $"FIELD OF VIEW (FOV): {(int)cameraFov}°  <color=#00e5ff>{fovTag}</color>", labelBoldStyle, 9);
        sy += 22f;

        float newFov = GUI.HorizontalSlider(new Rect(sx, sy, sw, 20f), cameraFov, 50f, 110f);
        if (Mathf.Abs(newFov - cameraFov) > 0.4f)
        {
            cameraFov = newFov;
            PlayerPrefs.SetFloat(PREF_FOV, cameraFov);
            ApplyFOV(cameraFov);
        }
        sy += 24f;

        float[] fovPresets = new float[] { 60f, 75f, RobloxCameraController.DefaultFieldOfView, 100f };
        string[] fovLabels = new string[] { "60° NARROW", "75° WIDE", "90° DEFAULT", "100° PRO" };
        float fovBtnW = (sw - 18f) / 4f;
        for (int i = 0; i < 4; i++)
        {
            bool isCurrent = Mathf.Abs(cameraFov - fovPresets[i]) < 2f;
            GUIStyle fStyle = isCurrent ? btnFortniteCyanStyle : btnFortniteDarkStyle;
            if (DrawFittedButton(new Rect(sx + i * (fovBtnW + 6f), sy, fovBtnW, 28f), fovLabels[i], fStyle, 8))
            {
                cameraFov = fovPresets[i];
                PlayerPrefs.SetFloat(PREF_FOV, cameraFov);
                ApplyFOV(cameraFov);
                SoundManager.PlayButtonClick();
            }
        }
        sy += 34f;

        // Damage Numbers (Fortnite-style floating hit numbers)
        DrawFittedLabel(new Rect(sx, sy, sw, 20f), "DAMAGE NUMBERS (LIST = EVERY HIT • CUMULATIVE = RUNNING TOTAL PER PIG):", labelBoldStyle, 9);
        sy += 22f;
        int curDmgMode = (int)PigCombatFeedback.Mode;
        float dmgBtnW = (sw - 16f) / 3f;
        for (int i = 0; i < 3; i++)
        {
            GUIStyle dStyle = curDmgMode == i ? btnFortniteYellowStyle : btnFortniteDarkStyle;
            if (DrawFittedButton(new Rect(sx + i * (dmgBtnW + 8f), sy, dmgBtnW, 32f), PigCombatFeedback.ModeLabels[i], dStyle, 8))
            {
                SoundManager.PlayButtonClick();
                PigCombatFeedback.Mode = (PigCombatFeedback.DamageNumberMode)i;
            }
        }
        sy += 40f;

        // 5. Graphics Quality Presets (render distance, LOD, shadows, far clip; saved)
        DrawFittedLabel(new Rect(sx, sy, sw, 20f), "GRAPHICS PRESET", labelBoldStyle, 9);
        sy += 22f;
        PigRenderQuality.ApplySaved();
        int presetCount = PigRenderQuality.Names.Length;
        float gBtnW = (sw - 8f * (presetCount - 1)) / presetCount;
        for (int i = 0; i < presetCount; i++)
        {
            bool isSel = PigRenderQuality.Current == i;
            GUIStyle gpStyle = isSel ? btnFortniteCyanStyle : btnFortniteDarkStyle;
            if (DrawFittedButton(new Rect(sx + i * (gBtnW + 8f), sy, gBtnW, 32f), PigRenderQuality.Names[i], gpStyle, 8))
            {
                SoundManager.PlayButtonClick();
                PigRenderQuality.Apply(i);
                ApplyFpsCapSetting(PlayerPrefs.GetInt(PREF_FPS_CAP, 60), PlayerPrefs.GetInt(PREF_VSYNC, 0) == 1);
            }
        }
        sy += 40f;

        if (PigTouchControls.TouchMode) sy = DrawTouchSettings(sx, sy, sw);

        // Reset to Defaults & Quit Game Buttons
        if (DrawFittedButton(new Rect(sx, sy, sw, 36f), "RESTORE SYSTEM DEFAULTS", btnFortniteDarkStyle, 9))
        {
            SoundManager.PlayButtonClick();
            masterVol = 1.0f;
            sfxVol = 1.0f;
            cameraSensitivity = 1.0f;
            cameraFov = RobloxCameraController.DefaultFieldOfView;
            SoundManager.SetMasterVolume(1.0f);
            SoundManager.SetSfxVolume(1.0f);
            PlayerPrefs.SetFloat(PREF_SENSITIVITY, 1.0f);
            PlayerPrefs.SetFloat(PREF_FOV, cameraFov);
            ApplyFOV(cameraFov);
            ApplyFpsCapSetting(60, false);
            PigCombatFeedback.Mode = PigCombatFeedback.DamageNumberMode.List;
        }
        sy += 44f;

        if (DrawFittedButton(new Rect(sx, sy, sw, 42f), PigTouchControls.TouchMode ? "QUIT GAME" : "QUIT GAME TO DESKTOP", btnFortniteRedStyle, 9))
        {
            SoundManager.PlayButtonClick();
            if (requestQuit != null) requestQuit();
            else QuitGame();
        }

        GUI.EndScrollView();

        // ==================== RIGHT PANEL: CUSTOMIZABLE KEY BINDS ====================
        float rightX = pX + pW + 18f;
        float rightW = area.xMax - rightX;
        GUI.Box(new Rect(rightX, pY, rightW, pH), GUIContent.none, cardStyle);

        float rx = rightX + 20f;
        float ry = pY + 18f;
        float rw = rightW - 40f;

        DrawFortniteShadowLabel(new Rect(rx, ry, rw, 28f), "CUSTOMIZABLE KEY BINDS", labelTitleStyle, new Color(1f, 0.88f, 0.15f), 2f);
        ry += 30f;
        DrawFittedLabel(new Rect(rx, ry, rw, 18f), "CLICK ANY ACTION BELOW AND PRESS A KEY OR MOUSE BUTTON TO REBIND.", labelSubtitleStyle, 8);
        ry += 24f;

        float kbListH = pH - 122f;
        float rowH = 38f;
        float totalKbH = PigKeybinds.AllActions.Length * (rowH + 6f) + 12f;

        Rect kbViewRect = new Rect(rx, ry, rw, kbListH);
        Rect kbContentRect = new Rect(0f, 0f, rw - 20f, Mathf.Max(kbListH, totalKbH));
        PigUI.TouchScroll(kbViewRect, ref keybindsScroll);
        keybindsScroll = GUI.BeginScrollView(kbViewRect, keybindsScroll, kbContentRect);

        float ky = 0f;
        float rowW = rw - 22f;
        for (int i = 0; i < PigKeybinds.AllActions.Length; i++)
        {
            PigBindAction act = PigKeybinds.AllActions[i];
            bool isWaiting = (waitingForRebindIndex == i);

            GUI.Box(new Rect(0f, ky, rowW, rowH), GUIContent.none, cardInnerStyle);
            DrawFittedLabel(new Rect(12f, ky + 9f, rowW - 170f, 20f), PigKeybinds.GetActionLabel(act), labelBoldStyle, 9);

            string keyLabel = isWaiting ? "KEY / MOUSE..." : PigKeybinds.GetBindDisplayString(act);
            GUIStyle keyBtnStyle = isWaiting ? btnFortniteYellowStyle : btnFortniteCyanStyle;
            if (DrawFittedButton(new Rect(rowW - 150f, ky + 5f, 138f, 28f), keyLabel, keyBtnStyle, 8) && !RebindHandledThisFrame)
            {
                SoundManager.PlayButtonClick();
                if (isWaiting) CancelKeyRebind();
                else { waitingForRebindIndex = i; rebindStartedFrame = Time.frameCount; }
            }

            ky += rowH + 6f;
        }

        GUI.EndScrollView();

        if (DrawFittedButton(new Rect(rx, pY + pH - 48f, rw, 34f), "RESET KEY BINDS TO DEFAULTS", btnFortniteDarkStyle, 8))
        {
            SoundManager.PlayButtonClick();
            waitingForRebindIndex = -1;
            PigKeybinds.ResetToDefaults();
        }
    }

    // ======================== 3D STAGE HOLOGRAM STAT CARD ========================

    private void DrawStageHologramCard()
    {
        if (currentState != MenuState.Locker || showProfilePopover) return;
        if (skins.Count == 0 || previewSkinIndex >= skins.Count) return;

        SkinInfo hero = skins[previewSkinIndex];

        float cardW = 340f;
        float cardH = 265f;
        float cardX = PigUI.Width - cardW - 35f;
        float cardY = 85f;

        // Sleek Glassmorphic Floating Overlay
        GUI.Box(new Rect(cardX, cardY, cardW, cardH), GUIContent.none, cardGlassStyle);

        float cx = cardX + 18f;
        float cy = cardY + 16f;
        float cw = cardW - 36f;

        // Rarity Badge (Gold/Purple/Cyan Pill)
        GUIStyle rStyle = new GUIStyle(labelBoldStyle)
        {
            fontSize = 12,
            alignment = TextAnchor.MiddleCenter,
            normal = { textColor = hero.rarityColor }
        };
        float pillW = Mathf.Max(120f, rStyle.CalcSize(new GUIContent(hero.rarity)).x + 24f);
        GUI.Box(new Rect(cx, cy, pillW, 24f), GUIContent.none, cardInnerStyle);
        DrawFittedLabel(new Rect(cx + 6f, cy + 2f, pillW - 12f, 20f), hero.rarity, rStyle, 9);
        cy += 30f;

        // Hero Title in Fortnite Font
        DrawFortniteShadowLabel(new Rect(cx, cy, cw, 28f), hero.displayName.ToUpper(), labelTitleStyle, Color.white, 2f);
        cy += 30f;

        // Signature Ability Tag
        DrawFittedLabel(new Rect(cx, cy, cw, 20f), hero.GetPowersHeader(), headerBadgeStyle, 9);
        cy += 26f;

        // 4 Stat Progress Bars
        DrawStatBar(cx, ref cy, cw, "SPEED", hero.speedRating);
        DrawStatBar(cx, ref cy, cw, "RAM FORCE", hero.powerRating);
        DrawStatBar(cx, ref cy, cw, "AGILITY", hero.agilityRating);
        DrawStatBar(cx, ref cy, cw, "DURABILITY", hero.armorRating);

        // Drag Hint at bottom of stage
        GUIStyle hintStyle = new GUIStyle(labelSubtitleStyle)
        {
            fontSize = 11,
            alignment = TextAnchor.MiddleCenter,
            normal = { textColor = new Color(0.6f, 0.7f, 0.85f, 0.85f) }
        };
        DrawFittedLabel(new Rect(cardX, cardY + cardH + 10f, cardW, 20f), "CLICK & DRAG TO ROTATE 360 DEG", hintStyle, 9);
    }

    private void DrawStatBar(float cx, ref float cy, float cw, string statName, float value)
    {
        float barH = 14f;
        float labelW = 90f;
        float barW = cw - labelW - 40f;

        DrawFittedLabel(new Rect(cx, cy, labelW, barH + 4f), statName, labelRegularStyle, 9);

        // Background Track
        GUI.Box(new Rect(cx + labelW, cy + 2f, barW, barH), GUIContent.none, statBarBgStyle);

        // Fill Progress
        float fillW = barW * Mathf.Clamp01(value / 100f);
        GUI.Box(new Rect(cx + labelW, cy + 2f, fillW, barH), GUIContent.none, statBarFillStyle);

        // Percentage Text
        GUIStyle valStyle = new GUIStyle(labelRegularStyle)
        {
            fontSize = 11,
            alignment = TextAnchor.MiddleRight,
            normal = { textColor = Color.white }
        };
        DrawFittedLabel(new Rect(cx + labelW + barW + 5f, cy, 35f, barH + 4f), $"{(int)value}", valStyle, 9);

        cy += barH + 8f;
    }

    private void QuitGame()
    {
#if UNITY_EDITOR
        UnityEditor.EditorApplication.isPlaying = false;
#else
        Application.Quit();
#endif
    }
}
