using UnityEngine;

/// <summary>Touch / mobile section of the Settings panel (only drawn on touch devices).</summary>
public partial class MainMenu
{
    public const float TouchSettingsHeight = 340f;

    private float DrawTouchSettings(float sx, float sy, float sw)
    {
        DrawFittedLabel(new Rect(sx, sy, sw, 20f), "TOUCH CONTROLS (MOBILE)", labelBoldStyle, 9);
        sy += 22f;
        if (DrawFittedButton(new Rect(sx, sy, sw, 40f), "EDIT TOUCH LAYOUT (MOVE • RESIZE • OPACITY)", btnFortniteYellowStyle, 8))
        {
            SoundManager.PlayButtonClick();
            PigTouchControls.OpenEditor();
        }
        sy += 46f;

        float look = PigTouchControls.LookSensitivity;
        DrawFittedLabel(new Rect(sx, sy, sw * 0.45f, 22f), $"LOOK SENSITIVITY: {look:0.00}", labelBoldStyle, 8);
        float newLook = GUI.HorizontalSlider(new Rect(sx + sw * 0.47f, sy + 6f, sw * 0.53f, 22f), look, 0.2f, 3f);
        if (Mathf.Abs(newLook - look) > 0.005f) PigTouchControls.LookSensitivity = newLook;
        sy += 30f;

        float ui = PigUI.UserScale;
        DrawFittedLabel(new Rect(sx, sy, sw * 0.45f, 22f), $"UI SIZE: {ui * 100f:0}%", labelBoldStyle, 8);
        float newUi = GUI.HorizontalSlider(new Rect(sx + sw * 0.47f, sy + 6f, sw * 0.53f, 22f), ui, 0.75f, 1.5f);
        // Applied on release so the panel does not resize under the finger mid-drag
        if (Mathf.Abs(newUi - ui) > 0.01f) pendingUiScale = newUi;
        if (pendingUiScale > 0f && Event.current.type == EventType.MouseUp) { PigUI.UserScale = pendingUiScale; pendingUiScale = -1f; }
        sy += 34f;

        float bw = (sw - 16f) / 3f;
        if (DrawFittedButton(new Rect(sx, sy, bw, 34f), "AIM ASSIST: " + (PigTouchControls.AimAssist ? "ON" : "OFF"), PigTouchControls.AimAssist ? btnFortniteGreenStyle : btnFortniteDarkStyle, 8))
        { SoundManager.PlayButtonClick(); PigTouchControls.AimAssist = !PigTouchControls.AimAssist; }
        if (DrawFittedButton(new Rect(sx + bw + 8f, sy, bw, 34f), "VIBRATION: " + (PigTouchControls.Haptics ? "ON" : "OFF"), PigTouchControls.Haptics ? btnFortniteGreenStyle : btnFortniteDarkStyle, 8))
        { SoundManager.PlayButtonClick(); PigTouchControls.Haptics = !PigTouchControls.Haptics; if (PigTouchControls.Haptics) PigHaptics.Pulse(40); }
        if (DrawFittedButton(new Rect(sx + (bw + 8f) * 2f, sy, bw, 34f), "AUTO-SPRINT: " + (PigTouchControls.AutoSprint ? "ON" : "OFF"), PigTouchControls.AutoSprint ? btnFortniteGreenStyle : btnFortniteDarkStyle, 8))
        { SoundManager.PlayButtonClick(); PigTouchControls.AutoSprint = !PigTouchControls.AutoSprint; }
        sy += 42f;

        bool saver = PlayerPrefs.GetInt(PREF_FPS_CAP, 60) == 30;
        if (DrawFittedButton(new Rect(sx, sy, sw, 36f), "BATTERY SAVER (30 FPS, LESS HEAT): " + (saver ? "ON" : "OFF"), saver ? btnFortniteGreenStyle : btnFortniteDarkStyle, 8))
        {
            SoundManager.PlayButtonClick();
            ApplyFpsCapSetting(saver ? 60 : 30, false);
        }
        sy += 44f;
#if UNITY_EDITOR || UNITY_INCLUDE_INSTRUMENTATION || UNITY_ANDROID   // same guard as PigPerformanceReadout.cs
        if (DrawFittedButton(new Rect(sx, sy, sw, 32f), "PERFORMANCE READOUT (FPS, MS, MEMORY): " + (PigPerformanceReadout.IsShown ? "ON" : "OFF"), PigPerformanceReadout.IsShown ? btnFortniteGreenStyle : btnFortniteDarkStyle, 8))
        { SoundManager.PlayButtonClick(); PigPerformanceReadout.Toggle(); }
        sy += 40f;
#endif
        DrawFittedLabel(new Rect(sx, sy, sw, 18f), "LEFT THUMB: MOVE (PUSH TO EDGE = SPRINT) • RIGHT: DRAG TO LOOK • HOLD PING = WHEEL", labelSubtitleStyle, 7);
        sy += 26f;
        return sy;
    }

    private float pendingUiScale = -1f;
}
