using UnityEngine;

/// <summary>
/// IMGUI scaling for phones. Desktop: Scale = 1, no offset, Width/Height = Screen.width/height, so PC is unchanged.
/// Touch devices: the HUD and menus are laid out in a virtual screen sized from the physical display (DPI) and drawn
/// inside Screen.safeArea (notch / rounded corners) through one GUI.matrix.
/// Every OnGUI starts with <see cref="Apply"/>; layout code uses Width/Height instead of Screen.width/height.
/// </summary>
public static class PigUI
{
    private const string PrefUserScale = "PigUI_UserScale";

    private static int cachedFrame = -1;
    private static float scale = 1f;
    private static Rect safe;            // physical pixels, bottom-left origin (Screen.safeArea)
    private static float safeTopInset;   // physical pixels from the top edge to the safe area
    private static int width, height;
    private static Matrix4x4 matrix = Matrix4x4.identity;
    private static float userScale = -1f;

    public static bool Scaled => PigTouchControls.TouchMode;

    /// <summary>Player's "UI SIZE" multiplier (touch devices only).</summary>
    public static float UserScale
    {
        get { if (userScale < 0f) userScale = Mathf.Clamp(PlayerPrefs.GetFloat(PrefUserScale, 1f), 0.75f, 1.5f); return userScale; }
        set { userScale = Mathf.Clamp(value, 0.75f, 1.5f); PlayerPrefs.SetFloat(PrefUserScale, userScale); cachedFrame = -1; }
    }

    private static void Refresh()
    {
        if (cachedFrame == Time.frameCount) return;
        cachedFrame = Time.frameCount;
        if (!Scaled)
        {
            scale = 1f;
            safe = new Rect(0f, 0f, Screen.width, Screen.height);
            safeTopInset = 0f;
            width = Screen.width;
            height = Screen.height;
            matrix = Matrix4x4.identity;
            return;
        }
        Rect sa = Screen.safeArea;
        if (sa.width < 16f || sa.height < 16f) sa = new Rect(0f, 0f, Screen.width, Screen.height);
        float dpi = Screen.dpi > 1f ? Screen.dpi : 320f;
        float inchesTall = sa.height / dpi;
        // ~200 virtual px per inch of screen height: a 6.5" phone in landscape gets a ~560 px tall virtual screen.
        float virtualHeight = Mathf.Clamp(inchesTall * 200f, 500f, 820f) / UserScale;
        scale = Mathf.Max(0.5f, sa.height / virtualHeight);
        safe = sa;
        safeTopInset = Screen.height - sa.yMax;
        width = Mathf.RoundToInt(sa.width / scale);
        height = Mathf.RoundToInt(sa.height / scale);
        matrix = Matrix4x4.TRS(new Vector3(sa.x, safeTopInset, 0f), Quaternion.identity, new Vector3(scale, scale, 1f));
    }

    public static float Scale { get { Refresh(); return scale; } }
    public static int Width { get { Refresh(); return width; } }
    public static int Height { get { Refresh(); return height; } }
    public static Matrix4x4 Matrix { get { Refresh(); return matrix; } }

    /// <summary>Safe area in physical pixels, top-left origin (for touch hit tests).</summary>
    public static Rect SafePixelsTopLeft { get { Refresh(); return new Rect(safe.x, safeTopInset, safe.width, safe.height); } }

    public static void Apply() => GUI.matrix = Matrix;

    /// <summary>
    /// Converts a Camera.WorldToScreenPoint result into the same bottom-left convention in virtual units, so existing
    /// "Height - sp.y" code keeps working. z is unchanged. Identity on desktop.
    /// </summary>
    public static Vector3 FromScreen(Vector3 sp)
    {
        Refresh();
        if (!Scaled) return sp;
        return new Vector3((sp.x - safe.x) / scale, (sp.y - safe.y) / scale, sp.z);
    }

    /// <summary>Physical touch position (bottom-left) to GUI coordinates under <see cref="Matrix"/>.</summary>
    public static Vector2 TouchToGui(Vector2 p)
    {
        Refresh();
        return new Vector2((p.x - safe.x) / scale, (safe.yMax - p.y) / scale);
    }

    // ---------- Drag-to-scroll for GUI.BeginScrollView on touch screens ----------
    private static Rect dragView;
    private static bool dragActive;
    private static float dragMoved;
    private static Vector2 dragTotal;
    private static int dragAxis;   // 0 undecided, 1 vertical scroll, 2 horizontal (left to sliders)
    private const float DragThreshold = 10f;

    /// <summary>Call right before GUI.BeginScrollView with the same view rect and scroll position.</summary>
    public static void TouchScroll(Rect view, ref Vector2 scroll)
    {
        if (!Scaled) return;
        Event e = Event.current;
        if (e == null) return;
        switch (e.type)
        {
            case EventType.MouseDown:
                if (view.Contains(e.mousePosition)) { dragView = view; dragActive = true; dragMoved = 0f; dragTotal = Vector2.zero; dragAxis = 0; }
                break;
            case EventType.MouseDrag:
                if (dragActive && SameRect(dragView, view))
                {
                    dragTotal += e.delta;
                    if (dragAxis == 0 && dragTotal.magnitude > DragThreshold)
                        dragAxis = Mathf.Abs(dragTotal.y) >= Mathf.Abs(dragTotal.x) ? 1 : 2;
                    if (dragAxis == 1)
                    {
                        dragMoved += Mathf.Abs(e.delta.y);
                        scroll.y = Mathf.Max(0f, scroll.y - e.delta.y);
                        GUIUtility.hotControl = 0;   // the button under the finger must not fire
                        e.Use();
                    }
                }
                break;
            case EventType.MouseUp:
                if (dragActive && SameRect(dragView, view))
                {
                    dragActive = false;
                    if (dragAxis == 1) { GUIUtility.hotControl = 0; e.Use(); } // a scroll is not a tap
                }
                break;
        }
    }

    private static bool SameRect(Rect a, Rect b) =>
        Mathf.Abs(a.x - b.x) < 1f && Mathf.Abs(a.y - b.y) < 1f && Mathf.Abs(a.width - b.width) < 1f && Mathf.Abs(a.height - b.height) < 1f;
}
