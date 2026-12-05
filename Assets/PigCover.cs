using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Fortnite-style hiding bush: walk-through foliage (no collider). A pig whose whole body is inside one (within its
/// radius and under its top) can't be seen by enemies, unless they're standing in the same bush. The bush shakes
/// while a pig moves through it, so careful players can still spot movement. Placed by BlitzIslandGenerator.
/// </summary>
public class PigBush : MonoBehaviour
{
    public static readonly List<PigBush> All = new List<PigBush>();

    public float radius;    // world units
    public float height;    // world units above the ground point
    public Vector3 Center => transform.position;

    private float shake;
    private Quaternion baseRot;
    private Vector3 baseScale;
    private MeshRenderer meshRenderer;
    private Material solidMat;
    private Material seeThroughMat;

    public void Init(float bushRadius, float bushHeight)
    {
        radius = bushRadius;
        height = bushHeight;
        baseRot = transform.localRotation;
        baseScale = transform.localScale;
        meshRenderer = GetComponent<MeshRenderer>();
        if (meshRenderer != null) solidMat = meshRenderer.sharedMaterial;
    }

    private void OnEnable() { if (!All.Contains(this)) All.Add(this); }
    private void OnDisable() { All.Remove(this); }

    /// <summary>The body sits completely inside the bush (nothing poking out of the sides or the top).</summary>
    public bool FullyContains(Bounds body)
    {
        Vector3 c = Center;
        float dx = body.center.x - c.x;
        float dz = body.center.z - c.z;
        float halfW = Mathf.Max(body.extents.x, body.extents.z);
        return Mathf.Sqrt(dx * dx + dz * dz) + halfW <= radius &&
               body.max.y <= c.y + height && body.min.y >= c.y - 1.5f;
    }

    /// <summary>The point is somewhere in the bush's leaves (used for "standing in the same bush" and rustling).</summary>
    public bool Touches(Vector3 p)
    {
        Vector3 c = Center;
        float dx = p.x - c.x;
        float dz = p.z - c.z;
        return dx * dx + dz * dz <= radius * radius && p.y <= c.y + height && p.y >= c.y - 1.5f;
    }

    public void Rustle(float amount) { shake = Mathf.Max(shake, Mathf.Clamp01(amount)); }

    /// <summary>The local viewer is inside: show the leaves see-through so they can still see out.</summary>
    public void SetSeeThrough(bool on)
    {
        if (meshRenderer == null || solidMat == null) return;
        if (on && seeThroughMat == null)
        {
            Color c = solidMat.HasProperty("_BaseColor") ? solidMat.GetColor("_BaseColor") : solidMat.color;
            seeThroughMat = PigAbilityVisuals.MakeTranslucent(new Color(c.r, c.g, c.b, 0.32f));
        }
        meshRenderer.sharedMaterial = on ? seeThroughMat : solidMat;
    }

    private void Update()
    {
        if (shake <= 0f) return;
        shake = Mathf.MoveTowards(shake, 0f, Time.deltaTime * 1.6f);
        float t = Time.time * 21f;
        float a = 7f * shake;
        transform.localRotation = baseRot * Quaternion.Euler(Mathf.Sin(t) * a, 0f, Mathf.Cos(t * 1.31f) * a);
        transform.localScale = baseScale * (1f + Mathf.Sin(t * 0.73f) * 0.035f * shake);
        if (shake <= 0f)
        {
            transform.localRotation = baseRot;
            transform.localScale = baseScale;
        }
    }

    public static PigBush FindNearest(Vector3 pos, float maxDist)
    {
        PigBush best = null;
        float bestSq = maxDist * maxDist;
        for (int i = 0; i < All.Count; i++)
        {
            PigBush b = All[i];
            if (b == null) continue;
            Vector3 d = b.Center - pos;
            d.y = 0f;
            if (d.sqrMagnitude < bestSq) { bestSq = d.sqrMagnitude; best = b; }
        }
        return best;
    }
}

/// <summary>Who can see whom: bush hiding rules shared by the renderer (players) and the bots.</summary>
public static class PigStealth
{
    private sealed class State
    {
        public int frame = -1;
        public PigBush hidingIn;     // bush fully containing the body, if any
        public PigBush touching;     // bush the pig is standing in, if any
        public Vector3 lastPos;
        public float lastTime;
        public Vector3 boundsOffset;
        public Vector3 boundsSize;
        public float boundsTimer;
    }

    private static readonly Dictionary<PigFighter, State> states = new Dictionary<PigFighter, State>();
    private static readonly List<PigFighter> deadKeys = new List<PigFighter>();

    /// <summary>The bush hiding this pig right now, or null.</summary>
    public static PigBush GetHidingBush(PigFighter f) { return f != null ? Get(f).hidingIn : null; }

    /// <summary>The bush this pig is standing in (fully hidden or not), or null.</summary>
    public static PigBush GetTouchingBush(PigFighter f) { return f != null ? Get(f).touching : null; }

    /// <summary>True if the target is hidden in a bush from this viewer (allies always see each other).</summary>
    public static bool IsHiddenFrom(PigFighter target, PigFighter viewer)
    {
        if (target == null || viewer == null || target == viewer || target.IsAlly(viewer)) return false;
        PigBush bush = GetHidingBush(target);
        if (bush == null) return false;
        return Get(viewer).touching != bush;   // anyone in the same bush sees you
    }

    private static State Get(PigFighter f)
    {
        if (!states.TryGetValue(f, out State s))
        {
            s = new State { lastPos = f.transform.position, lastTime = Time.time };
            states[f] = s;
        }
        if (s.frame != Time.frameCount) Refresh(f, s);
        return s;
    }

    private static void Refresh(PigFighter f, State s)
    {
        s.frame = Time.frameCount;
        s.hidingIn = null;
        s.touching = null;
        Vector3 pos = f.transform.position;
        float elapsed = Time.time - s.lastTime;
        float speed = elapsed > 0.0001f ? new Vector2(pos.x - s.lastPos.x, pos.z - s.lastPos.z).magnitude / elapsed : 0f;
        s.lastPos = pos;
        s.lastTime = Time.time;
        if (f.isEliminated || f.isSkydiving || f.isBattleBusPassenger || PigBush.All.Count == 0) return;

        Bounds body = GetBodyBounds(f, s);
        for (int i = 0; i < PigBush.All.Count; i++)
        {
            PigBush b = PigBush.All[i];
            if (b == null || !b.Touches(body.center)) continue;
            if (s.touching == null) s.touching = b;
            if (b.FullyContains(body))
            {
                // Bushes in a patch can overlap: the one actually hiding the pig is the one it's "in"
                s.touching = b;
                s.hidingIn = b;
                break;
            }
        }
        if (s.touching != null && speed > 1.2f && speed < 40f) s.touching.Rustle(0.25f + speed / 8f);
    }

    /// <summary>Character controller plus the visible model (re-measured twice a second, then moved with the pig).</summary>
    private static Bounds GetBodyBounds(PigFighter f, State s)
    {
        Vector3 pos = f.transform.position;
        s.boundsTimer -= Time.deltaTime;
        if (s.boundsTimer <= 0f || s.boundsSize == Vector3.zero)
        {
            s.boundsTimer = 0.5f;
            Bounds b = f.characterController != null ? f.characterController.bounds : new Bounds(pos + Vector3.up * 0.92f, new Vector3(1.36f, 1.84f, 1.36f));
            if (f.modelVisual != null)
            {
                Renderer[] rends = f.modelVisual.GetComponentsInChildren<Renderer>();
                for (int i = 0; i < rends.Length; i++)
                {
                    // Skip particle effects and big ability visuals: only the pig's own body counts
                    if (rends[i] == null || rends[i] is ParticleSystemRenderer) continue;
                    Bounds rb = rends[i].bounds;
                    if (rb.size.magnitude > 6f) continue;
                    b.Encapsulate(rb);
                }
            }
            s.boundsOffset = b.center - pos;
            s.boundsSize = b.size;
        }
        return new Bounds(pos + s.boundsOffset, s.boundsSize);
    }

    /// <summary>Drop state for fighters that no longer exist.</summary>
    public static void Prune()
    {
        deadKeys.Clear();
        foreach (var kv in states) if (kv.Key == null) deadKeys.Add(kv.Key);
        for (int i = 0; i < deadKeys.Count; i++) states.Remove(deadKeys[i]);
    }
}

/// <summary>
/// Applies visibility on this client: enemies hidden in bushes stop rendering for the local viewer (the player, or the
/// pig being spectated), the viewer's own pig fades out when the camera is squeezed right up against it, and the
/// bush the viewer is standing in turns see-through.
/// </summary>
[DefaultExecutionOrder(32100)]   // after RobloxCameraController's LateUpdate
public class PigVisibilityManager : MonoBehaviour
{
    private readonly Dictionary<PigFighter, bool> applied = new Dictionary<PigFighter, bool>();
    private readonly List<PigFighter> stale = new List<PigFighter>();
    private PigBush seeThroughBush;
    private float reapplyTimer;
    private float pruneTimer;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Create()
    {
        if (FindAnyObjectByType<PigVisibilityManager>() != null) return;
        GameObject go = new GameObject("PigVisibilityManager");
        DontDestroyOnLoad(go);
        go.AddComponent<PigVisibilityManager>();
    }

    private void LateUpdate()
    {
        PigGame game = PigGame.Instance;
        if (game == null || game.allFighters == null) return;
        PigFighter viewer = game.isSpectating ? game.currentSpectatedFighter : game.playerFighter;
        RobloxCameraController cam = RobloxCameraController.Local;

        // Re-apply hidden pigs now and then so newly attached renderers (effects, swapped models) stay hidden too
        reapplyTimer -= Time.deltaTime;
        bool reapply = reapplyTimer <= 0f;
        if (reapply) reapplyTimer = 0.5f;

        List<PigFighter> fighters = game.allFighters;
        for (int i = 0; i < fighters.Count; i++)
        {
            PigFighter f = fighters[i];
            if (f == null) continue;
            bool hide = f == viewer
                ? cam != null && cam.HideTargetModel && cam.target == f.transform
                : PigStealth.IsHiddenFrom(f, viewer);
            applied.TryGetValue(f, out bool wasHidden);
            if (hide != wasHidden || (hide && reapply))
            {
                Renderer[] rends = f.GetComponentsInChildren<Renderer>(true);
                for (int r = 0; r < rends.Length; r++) if (rends[r] != null) rends[r].forceRenderingOff = hide;
                applied[f] = hide;
            }
        }

        PigBush inBush = viewer != null ? PigStealth.GetTouchingBush(viewer) : null;
        if (inBush != seeThroughBush)
        {
            if (seeThroughBush != null) seeThroughBush.SetSeeThrough(false);
            if (inBush != null) inBush.SetSeeThrough(true);
            seeThroughBush = inBush;
        }

        pruneTimer -= Time.deltaTime;
        if (pruneTimer <= 0f)
        {
            pruneTimer = 5f;
            stale.Clear();
            foreach (var kv in applied) if (kv.Key == null) stale.Add(kv.Key);
            for (int i = 0; i < stale.Count; i++) applied.Remove(stale[i]);
            PigStealth.Prune();
        }
    }
}
