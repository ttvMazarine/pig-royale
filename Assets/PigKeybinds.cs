using System;
using System.Collections.Generic;
using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
#endif

public enum PigBindAction
{
    MoveForward = 0,
    MoveBackward = 1,
    MoveLeft = 2,
    MoveRight = 3,
    Jump = 4,
    Sprint = 5,
    Slide = 6,
    Tackle = 7,
    AbilityPrimary = 8,
    AbilitySecondary = 9,
    ToggleMap = 10,
    AbilityUltimate = 11,
    Slot1 = 12,
    Slot2 = 13,
    Slot3 = 14,
    Ping = 15,
    DropItem = 16,
    Block = 17,
    Interact = 18     // hold: open chests, revive teammates, ride the Hotrod's hood
}

/// <summary>
/// Centralized Customizable Keybinds System for Pig Royale.
/// Persists all bindings in PlayerPrefs and supports both Unity InputSystem and legacy Input.
/// Default Sprint is LeftShift; Default Primary Ability is Q; Default Secondary/Defensive Ability is E; Default Ultimate is Z.
/// </summary>
public static class PigKeybinds
{
    private const string PREF_PREFIX = "PigRoyale_Bind_v2_";
    private static bool isLoaded = false;

    private static readonly Dictionary<PigBindAction, KeyCode> currentBinds = new Dictionary<PigBindAction, KeyCode>();

    public static readonly PigBindAction[] AllActions = new PigBindAction[]
    {
        PigBindAction.MoveForward,
        PigBindAction.MoveBackward,
        PigBindAction.MoveLeft,
        PigBindAction.MoveRight,
        PigBindAction.Jump,
        PigBindAction.Sprint,
        PigBindAction.Slide,
        PigBindAction.Tackle,
        PigBindAction.AbilityPrimary,
        PigBindAction.AbilitySecondary,
        PigBindAction.AbilityUltimate,
        PigBindAction.ToggleMap,
        PigBindAction.Slot1,
        PigBindAction.Slot2,
        PigBindAction.Slot3,
        PigBindAction.Ping,
        PigBindAction.DropItem,
        PigBindAction.Block,
        PigBindAction.Interact
    };

    public static KeyCode GetDefaultKey(PigBindAction action)
    {
        switch (action)
        {
            case PigBindAction.MoveForward:      return KeyCode.W;
            case PigBindAction.MoveBackward:     return KeyCode.S;
            case PigBindAction.MoveLeft:         return KeyCode.A;
            case PigBindAction.MoveRight:        return KeyCode.D;
            case PigBindAction.Jump:             return KeyCode.Space;
            case PigBindAction.Sprint:           return KeyCode.LeftShift; // Default Sprint = Shift!
            case PigBindAction.Slide:            return KeyCode.C;
            case PigBindAction.Tackle:           return KeyCode.Mouse0;
            case PigBindAction.AbilityPrimary:   return KeyCode.Q;
            case PigBindAction.AbilitySecondary: return KeyCode.E;
            case PigBindAction.AbilityUltimate:  return KeyCode.Z;
            case PigBindAction.Slot1: return KeyCode.Alpha1;
            case PigBindAction.Slot2: return KeyCode.Alpha2;
            case PigBindAction.Slot3: return KeyCode.Alpha3;
            case PigBindAction.ToggleMap:        return KeyCode.Tab;
            case PigBindAction.Ping:             return KeyCode.Mouse2;
            case PigBindAction.DropItem:         return KeyCode.G;
            case PigBindAction.Block:            return KeyCode.V;
            case PigBindAction.Interact:         return KeyCode.F;
            default:                             return KeyCode.None;
        }
    }

    public static string GetActionLabel(PigBindAction action)
    {
        switch (action)
        {
            case PigBindAction.MoveForward:      return "MOVE FORWARD";
            case PigBindAction.MoveBackward:     return "MOVE BACKWARD";
            case PigBindAction.MoveLeft:         return "STRAFE LEFT";
            case PigBindAction.MoveRight:        return "STRAFE RIGHT";
            case PigBindAction.Jump:             return "JUMP / GLIDER";
            case PigBindAction.Sprint:           return "SPRINT (HOLD)";
            case PigBindAction.Slide:            return "POWER SLIDE";
            case PigBindAction.Tackle:           return "MELEE ATTACK";
            case PigBindAction.AbilityPrimary:   return "ABILITY 1 (OFFENSE)";
            case PigBindAction.AbilitySecondary: return "ABILITY 2 (DEFENSE)";
            case PigBindAction.AbilityUltimate:  return "ULTIMATE ABILITY";
            case PigBindAction.Slot1: return "SLOT 1: TACKLE";
            case PigBindAction.Slot2: return "SLOT 2: APPLES";
            case PigBindAction.Slot3: return "SLOT 3: SHIELD";
            case PigBindAction.ToggleMap:        return "TACTICAL MAP";
            case PigBindAction.Ping:             return "PING (HOLD: WHEEL)";
            case PigBindAction.DropItem:         return "DROP ITEM (HOLD: ALL)";
            case PigBindAction.Block:            return "BLOCK / PARRY (HOLD)";
            case PigBindAction.Interact:         return "INTERACT (HOLD: CHEST / REVIVE / RIDE)";
            default:                             return action.ToString().ToUpperInvariant();
        }
    }

    private static int s_TouchModeSeen = -1;

    public static void EnsureLoaded()
    {
        // Key names switch to touch-button names on phones; rebuild cached hint text when that changes.
        int touch = PigTouchControls.TouchMode ? 1 : 0;
        if (touch != s_TouchModeSeen) { s_TouchModeSeen = touch; BindVersion++; }
        if (isLoaded) return;
        isLoaded = true;
        for (int i = 0; i < AllActions.Length; i++)
        {
            PigBindAction act = AllActions[i];
            int defaultVal = (int)GetDefaultKey(act);
            int savedVal = PlayerPrefs.GetInt(PREF_PREFIX + act, defaultVal);
            currentBinds[act] = (KeyCode)savedVal;
        }
        BindVersion++;
    }

    public static KeyCode GetKey(PigBindAction action)
    {
        EnsureLoaded();
        return currentBinds.TryGetValue(action, out KeyCode k) ? k : GetDefaultKey(action);
    }

    public static void SetKey(PigBindAction action, KeyCode newKey)
    {
        EnsureLoaded();
        currentBinds[action] = newKey;
        PlayerPrefs.SetInt(PREF_PREFIX + action, (int)newKey);
        PlayerPrefs.Save();
        BindVersion++;
    }

    public static void ResetToDefaults()
    {
        isLoaded = true;
        for (int i = 0; i < AllActions.Length; i++)
        {
            PigBindAction act = AllActions[i];
            KeyCode def = GetDefaultKey(act);
            currentBinds[act] = def;
            PlayerPrefs.SetInt(PREF_PREFIX + act, (int)def);
        }
        PlayerPrefs.Save();
        BindVersion++;
    }

    public static string GetFriendlyKeyName(KeyCode key)
    {
        switch (key)
        {
            case KeyCode.LeftShift:    return "SHIFT";
            case KeyCode.RightShift:   return "R-SHIFT";
            case KeyCode.LeftControl:  return "CTRL";
            case KeyCode.RightControl: return "R-CTRL";
            case KeyCode.LeftAlt:      return "ALT";
            case KeyCode.RightAlt:     return "R-ALT";
            case KeyCode.Space:        return "SPACE";
            case KeyCode.Tab:          return "TAB";
            case KeyCode.Return:       return "ENTER";
            case KeyCode.Mouse0:       return "L-CLICK";
            case KeyCode.Mouse1:       return "R-CLICK";
            case KeyCode.Mouse2:       return "M-CLICK";
            case KeyCode.Mouse3:       return "MOUSE 4";
            case KeyCode.Mouse4:       return "MOUSE 5";
            case KeyCode.Mouse5:       return "MOUSE 6";
            case KeyCode.Mouse6:       return "MOUSE 7";
            case KeyCode.UpArrow:      return "UP";
            case KeyCode.DownArrow:    return "DOWN";
            case KeyCode.LeftArrow:    return "LEFT";
            case KeyCode.RightArrow:   return "RIGHT";
            case KeyCode.Alpha0:       return "0";
            case KeyCode.Alpha1:       return "1";
            case KeyCode.Alpha2:       return "2";
            case KeyCode.Alpha3:       return "3";
            case KeyCode.Alpha4:       return "4";
            case KeyCode.Alpha5:       return "5";
            case KeyCode.Alpha6:       return "6";
            case KeyCode.Alpha7:       return "7";
            case KeyCode.Alpha8:       return "8";
            case KeyCode.Alpha9:       return "9";
            default:                   return key.ToString().ToUpperInvariant();
        }
    }

    public static string GetBindDisplayString(PigBindAction action)
    {
        if (PigTouchControls.TouchMode) return PigTouchControls.ButtonName(action);
        return GetFriendlyKeyName(GetKey(action));
    }

    /// <summary>Bumped whenever any binding changes; text built from key names can cache against it.</summary>
    public static int BindVersion { get; private set; }

    private static string[] s_KeyLabels, s_KeyNames;
    private static int s_KeyLabelVersion = -1;

    private static void RefreshKeyLabelCache()
    {
        EnsureLoaded();
        if (s_KeyLabelVersion == BindVersion && s_KeyLabels != null) return;
        int n = 0;
        for (int i = 0; i < AllActions.Length; i++) n = Mathf.Max(n, (int)AllActions[i] + 1);
        if (s_KeyLabels == null || s_KeyLabels.Length < n) { s_KeyLabels = new string[n]; s_KeyNames = new string[n]; }
        for (int i = 0; i < AllActions.Length; i++)
        {
            PigBindAction a = AllActions[i];
            string name = GetBindDisplayString(a);
            // Built-in fallbacks the game also accepts (see IsPressed / WasPressedThisFrame)
            bool touch = PigTouchControls.TouchMode;
            if (!touch && a == PigBindAction.Slide && GetKey(a) == KeyCode.C && !IsKeyBoundToAnyAction(KeyCode.LeftControl)) name += " / CTRL";
            if (!touch && a == PigBindAction.ToggleMap && GetKey(a) == KeyCode.Tab && !IsKeyBoundToAnyAction(KeyCode.M)) name += " / M";
            s_KeyNames[(int)a] = name;
            s_KeyLabels[(int)a] = "[" + name + "]";
        }
        s_KeyLabelVersion = BindVersion;
    }

    /// <summary>Current key for an action in brackets, e.g. "[Q]" or "[C / CTRL]". Cached: no allocation per call.</summary>
    public static string KeyLabel(PigBindAction action)
    {
        RefreshKeyLabelCache();
        return s_KeyLabels[(int)action];
    }

    /// <summary>Same as KeyLabel without the brackets, e.g. "SHIFT".</summary>
    public static string KeyName(PigBindAction action)
    {
        RefreshKeyLabelCache();
        return s_KeyNames[(int)action];
    }

    /// <summary>Fixed (non-rebindable) menu keys, referenced by every hint that mentions them.</summary>
    public const KeyCode PauseKey = KeyCode.Escape, PauseAltKey = KeyCode.P;
    public const string PauseKeyName = "ESC", PauseAltKeyName = "P";
    /// <summary>Confirms an aimed ultimate (Satellite Strike) together with the Ultimate key.</summary>
    public const KeyCode ConfirmAimKey = KeyCode.Mouse0;
    public static string ConfirmAimKeyName => PigTouchControls.TouchMode ? "ATTACK" : GetFriendlyKeyName(ConfirmAimKey);

    public static bool IsPressed(PigBindAction action)
    {
        KeyCode k = GetKey(action);
        if (IsKeyCodePressed(k)) return true;

        // Built-in secondary fallbacks for arrow keys on movement
        if (action == PigBindAction.MoveForward && !IsKeyBoundToAnyAction(KeyCode.UpArrow) && IsKeyCodePressed(KeyCode.UpArrow)) return true;
        if (action == PigBindAction.MoveBackward && !IsKeyBoundToAnyAction(KeyCode.DownArrow) && IsKeyCodePressed(KeyCode.DownArrow)) return true;
        if (action == PigBindAction.MoveLeft && !IsKeyBoundToAnyAction(KeyCode.LeftArrow) && IsKeyCodePressed(KeyCode.LeftArrow)) return true;
        if (action == PigBindAction.MoveRight && !IsKeyBoundToAnyAction(KeyCode.RightArrow) && IsKeyCodePressed(KeyCode.RightArrow)) return true;
        if (action == PigBindAction.Sprint && k == KeyCode.LeftShift && !IsKeyBoundToAnyAction(KeyCode.RightShift) && IsKeyCodePressed(KeyCode.RightShift)) return true;

        return false;
    }

    public static bool WasPressedThisFrame(PigBindAction action)
    {
        KeyCode k = GetKey(action);
        if (WasKeyCodePressedThisFrame(k)) return true;

        if (action == PigBindAction.MoveForward && !IsKeyBoundToAnyAction(KeyCode.UpArrow) && WasKeyCodePressedThisFrame(KeyCode.UpArrow)) return true;
        if (action == PigBindAction.MoveBackward && !IsKeyBoundToAnyAction(KeyCode.DownArrow) && WasKeyCodePressedThisFrame(KeyCode.DownArrow)) return true;
        if (action == PigBindAction.MoveLeft && !IsKeyBoundToAnyAction(KeyCode.LeftArrow) && WasKeyCodePressedThisFrame(KeyCode.LeftArrow)) return true;
        if (action == PigBindAction.MoveRight && !IsKeyBoundToAnyAction(KeyCode.RightArrow) && WasKeyCodePressedThisFrame(KeyCode.RightArrow)) return true;
        if (action == PigBindAction.Slide && k == KeyCode.C && !IsKeyBoundToAnyAction(KeyCode.LeftControl) && WasKeyCodePressedThisFrame(KeyCode.LeftControl)) return true;
        // Melee: Left Click plus V as a fixed alternate (F is left free for chests, revives and cars),
        // unless V is the Block key (its default) or V is bound to anything else
        if (action == PigBindAction.Tackle && k == KeyCode.Mouse0 && WasKeyCodePressedThisFrame(KeyCode.V) && !IsKeyBoundToAnyAction(KeyCode.V)) return true;
        if (action == PigBindAction.ToggleMap && k == KeyCode.Tab && !IsKeyBoundToAnyAction(KeyCode.M) && WasKeyCodePressedThisFrame(KeyCode.M)) return true;

        return false;
    }

    public static bool IsKeyBoundToAnyAction(KeyCode k)
    {
        for (int i = 0; i < AllActions.Length; i++) if (GetKey(AllActions[i]) == k) return true;
        return false;
    }

    public static bool IsKeyCodePressed(KeyCode k) => ReadKey(k, false);

    public static bool WasKeyCodePressedThisFrame(KeyCode k) => ReadKey(k, true);

    private static bool ReadKey(KeyCode k, bool pressedThisFrame)
    {
        if (k == KeyCode.None) return false;
        if (PigTouchControls.TouchMode)
        {
            // Touch buttons press virtual keys. Touches also emulate the mouse, so mouse buttons only come from them.
            if (pressedThisFrame ? PigTouchControls.WasVirtualKeyPressed(k) : PigTouchControls.IsVirtualKeyHeld(k)) return true;
            if (k >= KeyCode.Mouse0 && k <= KeyCode.Mouse6) return false;
        }
#if ENABLE_INPUT_SYSTEM
        ButtonControl control = Mouse.current != null ? MapMouseButton(Mouse.current, k) : null;
        if (control == null && Keyboard.current != null) control = MapKeyCodeToInputSystem(Keyboard.current, k);
        if (control != null) return pressedThisFrame ? control.wasPressedThisFrame : control.isPressed;
#endif
#if ENABLE_LEGACY_INPUT_MANAGER
        return pressedThisFrame ? Input.GetKeyDown(k) : Input.GetKey(k);
#else
        return false;
#endif
    }

    // Physical keys only: shifted characters (such as ! and +) share their base key.
    private static readonly KeyCode[] CandidateRebindKeys = BuildCandidateRebindKeys();
    private static KeyCode[] BuildCandidateRebindKeys()
    {
        var keys = new List<KeyCode>();
        void Range(KeyCode first, KeyCode last)
        {
            for (int value = (int)first; value <= (int)last; value++) keys.Add((KeyCode)value);
        }
        Range(KeyCode.A, KeyCode.Z);
        Range(KeyCode.Alpha0, KeyCode.Alpha9);
        Range(KeyCode.F1, KeyCode.F15);
        Range(KeyCode.Keypad0, KeyCode.KeypadEquals);
        keys.AddRange(new[] {
            KeyCode.Space, KeyCode.Return, KeyCode.Tab, KeyCode.Backspace,
            KeyCode.BackQuote, KeyCode.Quote, KeyCode.Semicolon, KeyCode.Comma, KeyCode.Period,
            KeyCode.Slash, KeyCode.Backslash, KeyCode.LeftBracket, KeyCode.RightBracket, KeyCode.Minus, KeyCode.Equals,
            KeyCode.LeftShift, KeyCode.RightShift, KeyCode.LeftControl, KeyCode.RightControl,
            KeyCode.LeftAlt, KeyCode.RightAlt, KeyCode.AltGr, KeyCode.LeftCommand, KeyCode.RightCommand,
            KeyCode.LeftWindows, KeyCode.RightWindows, KeyCode.Menu,
            KeyCode.UpArrow, KeyCode.DownArrow, KeyCode.LeftArrow, KeyCode.RightArrow,
            KeyCode.Home, KeyCode.End, KeyCode.PageUp, KeyCode.PageDown, KeyCode.Insert, KeyCode.Delete,
            KeyCode.CapsLock, KeyCode.Numlock, KeyCode.ScrollLock, KeyCode.Print, KeyCode.Pause
        });
        Range(KeyCode.Mouse0, KeyCode.Mouse6);
        return keys.ToArray();
    }

    public static bool TryDetectAnyPressedKey(out KeyCode detected)
    {
        detected = KeyCode.None;
        for (int i = 0; i < CandidateRebindKeys.Length; i++)
        {
            KeyCode key = CandidateRebindKeys[i];
            if (!WasKeyCodePressedThisFrame(key)) continue;
            detected = key;
            return true;
        }
        return false;
    }

#if ENABLE_INPUT_SYSTEM
    private static ButtonControl MapMouseButton(Mouse mouse, KeyCode key)
    {
        switch (key)
        {
            case KeyCode.Mouse0: return mouse.leftButton;
            case KeyCode.Mouse1: return mouse.rightButton;
            case KeyCode.Mouse2: return mouse.middleButton;
            case KeyCode.Mouse3: return mouse.backButton;
            case KeyCode.Mouse4: return mouse.forwardButton;
            default: return null; // Extra buttons can still be supplied by the legacy backend.
        }
    }

    private static KeyControl MapKeyCodeToInputSystem(Keyboard kb, KeyCode key)
    {
        if (key >= KeyCode.A && key <= KeyCode.Z) return kb[(Key)((int)Key.A + (int)key - (int)KeyCode.A)];
        if (key >= KeyCode.Alpha1 && key <= KeyCode.Alpha9) return kb[(Key)((int)Key.Digit1 + (int)key - (int)KeyCode.Alpha1)];
        if (key >= KeyCode.F1 && key <= KeyCode.F12) return kb[(Key)((int)Key.F1 + (int)key - (int)KeyCode.F1)];
        if (key >= KeyCode.F13 && key <= KeyCode.F15) return kb[(Key)((int)Key.F13 + (int)key - (int)KeyCode.F13)];
        if (key >= KeyCode.Keypad0 && key <= KeyCode.Keypad9) return kb[(Key)((int)Key.Numpad0 + (int)key - (int)KeyCode.Keypad0)];
        switch (key)
        {
            case KeyCode.Alpha0: return kb.digit0Key;
            case KeyCode.Space: return kb.spaceKey;
            case KeyCode.Return: return kb.enterKey;
            case KeyCode.Tab: return kb.tabKey;
            case KeyCode.Escape: return kb.escapeKey;
            case KeyCode.Backspace: return kb.backspaceKey;
            case KeyCode.BackQuote: return kb.backquoteKey;
            case KeyCode.Quote: return kb.quoteKey;
            case KeyCode.Semicolon: return kb.semicolonKey;
            case KeyCode.Comma: return kb.commaKey;
            case KeyCode.Period: return kb.periodKey;
            case KeyCode.Slash: return kb.slashKey;
            case KeyCode.Backslash: return kb.backslashKey;
            case KeyCode.LeftBracket: return kb.leftBracketKey;
            case KeyCode.RightBracket: return kb.rightBracketKey;
            case KeyCode.Minus: return kb.minusKey;
            case KeyCode.Equals: return kb.equalsKey;
            case KeyCode.LeftShift: return kb.leftShiftKey;
            case KeyCode.RightShift: return kb.rightShiftKey;
            case KeyCode.LeftControl: return kb.leftCtrlKey;
            case KeyCode.RightControl: return kb.rightCtrlKey;
            case KeyCode.LeftAlt: return kb.leftAltKey;
            case KeyCode.RightAlt: case KeyCode.AltGr: return kb.rightAltKey;
            case KeyCode.LeftCommand: case KeyCode.LeftWindows: return kb.leftMetaKey;
            case KeyCode.RightCommand: case KeyCode.RightWindows: return kb.rightMetaKey;
            case KeyCode.Menu: return kb.contextMenuKey;
            case KeyCode.UpArrow: return kb.upArrowKey;
            case KeyCode.DownArrow: return kb.downArrowKey;
            case KeyCode.LeftArrow: return kb.leftArrowKey;
            case KeyCode.RightArrow: return kb.rightArrowKey;
            case KeyCode.Home: return kb.homeKey;
            case KeyCode.End: return kb.endKey;
            case KeyCode.PageUp: return kb.pageUpKey;
            case KeyCode.PageDown: return kb.pageDownKey;
            case KeyCode.Insert: return kb.insertKey;
            case KeyCode.Delete: return kb.deleteKey;
            case KeyCode.CapsLock: return kb.capsLockKey;
            case KeyCode.Numlock: return kb.numLockKey;
            case KeyCode.ScrollLock: return kb.scrollLockKey;
            case KeyCode.Print: return kb.printScreenKey;
            case KeyCode.Pause: return kb.pauseKey;
            case KeyCode.KeypadEnter: return kb.numpadEnterKey;
            case KeyCode.KeypadDivide: return kb.numpadDivideKey;
            case KeyCode.KeypadMultiply: return kb.numpadMultiplyKey;
            case KeyCode.KeypadPlus: return kb.numpadPlusKey;
            case KeyCode.KeypadMinus: return kb.numpadMinusKey;
            case KeyCode.KeypadPeriod: return kb.numpadPeriodKey;
            case KeyCode.KeypadEquals: return kb.numpadEqualsKey;
            default: return null;
        }
    }
#endif
}

/// <summary>
/// Player-facing key hints built from the current bindings. Rebuilt only when a binding changes
/// (PigKeybinds.BindVersion), so OnGUI can read them every frame without allocating.
/// </summary>
public static class PigKeyHints
{
    private static int s_Version = -1;
    private static string s_Menu, s_MapOpen, s_MapClose, s_MapFooter, s_OpenChest, s_RideHood, s_JumpOffHood,
        s_SpecPrev, s_SpecNext, s_SpecPrevTeam, s_SpecNextTeam, s_RevivePrefix;

    private static void Refresh()
    {
        if (s_Version == PigKeybinds.BindVersion && s_Menu != null) return;
        PigKeybinds.EnsureLoaded();
        bool touch = PigTouchControls.TouchMode;
        string pause = touch ? "II" : PigKeybinds.IsKeyBoundToAnyAction(PigKeybinds.PauseAltKey)
            ? PigKeybinds.PauseKeyName
            : PigKeybinds.PauseKeyName + " / " + PigKeybinds.PauseAltKeyName;
        string map = PigKeybinds.KeyLabel(PigBindAction.ToggleMap);
        string interact = PigKeybinds.KeyLabel(PigBindAction.Interact);
        string left = PigKeybinds.KeyLabel(PigBindAction.MoveLeft), right = PigKeybinds.KeyLabel(PigBindAction.MoveRight);
        s_Menu = "MENU [" + pause + "]";
        s_MapOpen = "🗺 MAP " + map;
        s_MapClose = "CLOSE MAP " + map;
        s_MapFooter = "PRESS " + map + " OR [" + (touch ? "II" : PigKeybinds.PauseKeyName) + "] TO CLOSE FORTNITE TACTICAL MAP";
        s_OpenChest = "HOLD " + interact + " TO OPEN CHEST";
        s_RideHood = "HOLD " + interact + " TO RIDE THE HOOD!";
        s_JumpOffHood = "RIDING THE HOOD! PRESS " + PigKeybinds.KeyLabel(PigBindAction.Jump) + " TO JUMP OFF";
        s_RevivePrefix = "HOLD " + interact + " TO REVIVE ";
        s_SpecPrev = "< PREV " + left; s_SpecNext = "NEXT " + right + " >";
        s_SpecPrevTeam = "< PREV TEAMMATE " + left; s_SpecNextTeam = "NEXT TEAMMATE " + right + " >";
        s_Version = PigKeybinds.BindVersion;
    }

    public static string MenuButton { get { Refresh(); return s_Menu; } }
    public static string MapButton(bool open) { Refresh(); return open ? s_MapClose : s_MapOpen; }
    public static string MapFooter { get { Refresh(); return s_MapFooter; } }
    public static string OpenChest { get { Refresh(); return s_OpenChest; } }
    public static string RideHood { get { Refresh(); return s_RideHood; } }
    public static string JumpOffHood { get { Refresh(); return s_JumpOffHood; } }
    public static string RevivePrefix { get { Refresh(); return s_RevivePrefix; } }
    public static string SpectatePrev(bool team) { Refresh(); return team ? s_SpecPrevTeam : s_SpecPrev; }
    public static string SpectateNext(bool team) { Refresh(); return team ? s_SpecNextTeam : s_SpecNext; }
}
