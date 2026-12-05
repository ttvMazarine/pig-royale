using UnityEngine;

/// <summary>
/// A ground disc or ring whose vertices are raycast down onto whatever is under it (terrain, stairs, slopes, roofs,
/// ramps) once at spawn, instead of a flat cylinder that floats or cuts through. It also keeps those heights so
/// zones can ask "is this pig standing on the effect?" with the same shape the player sees.
/// Built once (no per-frame allocation); SetRadiusScale re-uses the cached heights for fades and growing discs.
/// With a null material it is sampling-only (no renderer), for zones whose visual is an art model.
/// </summary>
public sealed class PigGroundDecal : MonoBehaviour
{
    private const float PROBE_UP = 1.2f;          // rays start this far above the centre (steps / slopes up to this high)
    private const float PROBE_DOWN = 1.5f;        // ... and search this far below it
    private const float MAX_DROP = 1.2f;          // points lower than this below the centre are off a ledge: not drawn
    private const float SURFACE_LIFT = 0.04f;     // drawn this far above the surface (no z-fighting)
    private const float RING_SPACING = 0.4f;      // meters between rings of sample points
    private const float SEG_SPACING = 0.5f;       // meters between points around the edge
    private const int MIN_RINGS = 3, MAX_RINGS = 10, MIN_SEGS = 16, MAX_SEGS = 40;
    private const float FOLLOW_RESAMPLE_DISTANCE = 0.3f;   // follow mode: re-drape after moving this far

    private static readonly RaycastHit[] probeHits = new RaycastHit[12];

    private int rows, segs;
    private bool hasCenter;
    private float innerRadius, outerRadius;
    private float[] heights;          // local y of each sample (relative to this transform)
    private bool[] valid;
    private Vector3[] verts;
    private Mesh mesh;
    private float currentScale = 1f;
    private bool follow;              // moves with a pig: every point is kept (no gaps), re-draped as it moves
    private Vector3 lastSamplePos;

    public float Radius => outerRadius;

    public static PigGroundDecal CreateDisc(Transform parent, Vector3 worldCenter, float radius, Material mat, string name)
    {
        int rings = Mathf.Clamp(Mathf.CeilToInt(radius / RING_SPACING), MIN_RINGS, MAX_RINGS);
        return Create(parent, worldCenter, 0f, radius, rings, mat, name);
    }

    /// <param name="follow">For a ring that moves with a pig (call FollowTo each frame): no gaps, re-draped as it moves.</param>
    public static PigGroundDecal CreateRing(Transform parent, Vector3 worldCenter, float radius, float thickness, Material mat, string name, bool follow = false)
    {
        return Create(parent, worldCenter, Mathf.Max(0f, radius - thickness * 0.5f), radius + thickness * 0.5f, 1, mat, name, follow);
    }

    private static PigGroundDecal Create(Transform parent, Vector3 worldCenter, float inner, float outer, int rings, Material mat, string name, bool follow = false)
    {
        GameObject go = new GameObject(name);
        if (parent != null) go.transform.SetParent(parent, false);
        go.transform.position = worldCenter;
        go.transform.rotation = Quaternion.identity;
        PigGroundDecal d = go.AddComponent<PigGroundDecal>();
        d.follow = follow;
        d.Build(inner, outer, rings, mat);
        return d;
    }

    /// <summary>Follow mode: move the centre; the shape is re-draped onto the surface once it has moved far enough.</summary>
    public void FollowTo(Vector3 worldCenter)
    {
        transform.position = worldCenter;
        if ((worldCenter - lastSamplePos).sqrMagnitude < FOLLOW_RESAMPLE_DISTANCE * FOLLOW_RESAMPLE_DISTANCE) return;
        SampleAll();
        if (mesh == null) return;
        mesh.vertices = verts;
        mesh.RecalculateBounds();
    }

    private int Index(int row, int seg) => (hasCenter ? 1 : 0) + row * segs + seg;

    private float RowRadius(int row)
    {
        // Disc: rows are rings 1..N (the centre is its own point). Ring: rows span inner..outer.
        return hasCenter ? outerRadius * (row + 1) / rows : Mathf.Lerp(innerRadius, outerRadius, rows > 1 ? row / (float)(rows - 1) : 0f);
    }

    private void Build(float inner, float outer, int rings, Material mat)
    {
        innerRadius = inner;
        outerRadius = Mathf.Max(0.05f, outer);
        hasCenter = inner <= 0.001f;
        rows = hasCenter ? rings : rings + 1;
        segs = Mathf.Clamp(Mathf.CeilToInt(2f * Mathf.PI * outerRadius / SEG_SPACING), MIN_SEGS, MAX_SEGS);
        int count = (hasCenter ? 1 : 0) + rows * segs;
        heights = new float[count];
        valid = new bool[count];
        verts = new Vector3[count];

        SampleAll();
        if (mat == null) return;   // sampling-only

        // Triangles; any triangle touching a point that fell off a ledge is left out
        int[] tris = new int[(hasCenter ? segs * 3 : 0) + (rows - 1) * segs * 6];
        int t = 0;
        for (int s = 0; s < segs; s++)
        {
            int s1 = (s + 1) % segs;
            if (hasCenter) t = AddTri(tris, t, 0, Index(0, s1), Index(0, s));
            for (int r = 0; r < rows - 1; r++)
            {
                int a = Index(r, s), b = Index(r, s1), cc = Index(r + 1, s1), dd = Index(r + 1, s);
                t = AddTri(tris, t, a, b, cc);
                t = AddTri(tris, t, a, cc, dd);
            }
        }
        System.Array.Resize(ref tris, t);

        Vector2[] uvs = new Vector2[count];
        for (int i = 0; i < count; i++) uvs[i] = new Vector2(verts[i].x / (2f * outerRadius) + 0.5f, verts[i].z / (2f * outerRadius) + 0.5f);

        mesh = new Mesh { name = gameObject.name + "_Conform" };
        mesh.MarkDynamic();
        mesh.vertices = verts;
        mesh.uv = uvs;
        mesh.triangles = tris;
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        gameObject.AddComponent<MeshFilter>().sharedMesh = mesh;
        MeshRenderer mr = gameObject.AddComponent<MeshRenderer>();
        mr.sharedMaterial = mat;
        mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
    }

    private void SampleAll()
    {
        Vector3 c = transform.position;
        lastSamplePos = c;
        if (hasCenter) { valid[0] = SamplePoint(c, c.x, c.z, out heights[0]); verts[0] = new Vector3(0f, heights[0] + SURFACE_LIFT, 0f); }
        for (int r = 0; r < rows; r++)
        {
            float rad = RowRadius(r) * currentScale;
            for (int s = 0; s < segs; s++)
            {
                float a = s * Mathf.PI * 2f / segs;
                float x = Mathf.Cos(a) * rad, z = Mathf.Sin(a) * rad;
                int i = Index(r, s);
                valid[i] = SamplePoint(c, c.x + x, c.z + z, out heights[i]);
                verts[i] = new Vector3(x, heights[i] + SURFACE_LIFT, z);
            }
        }
    }

    private bool SamplePoint(Vector3 center, float x, float z, out float localY)
    {
        if (SampleLocalY(center, x, z, out localY)) return true;
        if (!follow) return false;
        localY = 0f;   // follow mode keeps every point: off a ledge it just stays level with the pig
        return true;
    }

    private int AddTri(int[] tris, int t, int a, int b, int c)
    {
        if (!valid[a] || !valid[b] || !valid[c]) return t;
        tris[t] = a; tris[t + 1] = b; tris[t + 2] = c;
        return t + 3;
    }

    /// <summary>Surface height at (x, z) relative to the centre, from a short downward raycast. False if off a ledge / nothing there.</summary>
    private static bool SampleLocalY(Vector3 center, float x, float z, out float localY)
    {
        localY = 0f;
        Vector3 origin = new Vector3(x, center.y + PROBE_UP, z);
        int n = Physics.RaycastNonAlloc(origin, Vector3.down, probeHits, PROBE_UP + PROBE_DOWN, ~(1 << 2), QueryTriggerInteraction.Ignore);
        float best = float.MaxValue;
        for (int i = 0; i < n; i++)
        {
            if (probeHits[i].distance >= best || probeHits[i].collider.GetComponentInParent<PigFighter>() != null) continue;
            best = probeHits[i].distance;
            localY = probeHits[i].point.y - center.y;
        }
        return best < float.MaxValue && localY >= -MAX_DROP;
    }

    /// <summary>Surface height (world y) under a world point, interpolated from the samples. False if outside or off a ledge.</summary>
    public bool TryGetSurfaceY(Vector3 worldPos, out float worldY)
    {
        worldY = 0f;
        if (!TryGetLocalHeight(worldPos.x - transform.position.x, worldPos.z - transform.position.z, out float h)) return false;
        worldY = transform.position.y + h;
        return true;
    }

    private bool TryGetLocalHeight(float x, float z, out float h)
    {
        h = 0f;
        float dist = Mathf.Sqrt(x * x + z * z);
        if (dist > outerRadius + 0.001f || heights == null) return false;
        float ang = Mathf.Atan2(z, x);
        if (ang < 0f) ang += Mathf.PI * 2f;
        float fs = ang / (Mathf.PI * 2f) * segs;
        int s0 = Mathf.FloorToInt(fs) % segs, s1 = (s0 + 1) % segs;
        float ts = fs - Mathf.Floor(fs);

        if (hasCenter)
        {
            float fr = dist / outerRadius * rows - 1f;   // -1 = centre, 0 = first ring
            if (fr < 0f)
            {
                float edge = Lerp2(Index(0, s0), Index(0, s1), ts, out bool ok);
                if (!valid[0] || !ok) { h = heights[0]; return valid[0]; }
                h = Mathf.Lerp(heights[0], edge, fr + 1f);
                return true;
            }
            int r0 = Mathf.Min(rows - 1, Mathf.FloorToInt(fr)), r1 = Mathf.Min(rows - 1, r0 + 1);
            float a = Lerp2(Index(r0, s0), Index(r0, s1), ts, out bool okA);
            float b = Lerp2(Index(r1, s0), Index(r1, s1), ts, out bool okB);
            if (!okA && !okB) return false;
            h = okA && okB ? Mathf.Lerp(a, b, fr - r0) : (okA ? a : b);
            return true;
        }
        float e = Lerp2(Index(0, s0), Index(0, s1), ts, out bool okE);
        h = e;
        return okE;
    }

    private float Lerp2(int i0, int i1, float t, out bool ok)
    {
        ok = valid[i0] || valid[i1];
        if (valid[i0] && valid[i1]) return Mathf.Lerp(heights[i0], heights[i1], t);
        return valid[i0] ? heights[i0] : heights[i1];
    }

    /// <summary>Is a pig standing on the effect? Inside the (scaled) radius and its feet near the surface under it, so pigs on the
    /// floor above or below don't count. below/above = how far under / over the surface the feet may be.</summary>
    public bool Contains(Vector3 feet, float below, float above)
    {
        float dx = feet.x - transform.position.x, dz = feet.z - transform.position.z;
        float r = outerRadius * currentScale;
        if (dx * dx + dz * dz > r * r) return false;
        if (!TryGetLocalHeight(dx, dz, out float h)) return false;
        float dy = feet.y - (transform.position.y + h);
        return dy >= -below && dy <= above;
    }

    /// <summary>Shrinks/grows the drawn shape around its centre while keeping it on the surface (fades, growing warning discs).</summary>
    public void SetRadiusScale(float scale)
    {
        scale = Mathf.Clamp(scale, 0f, 1f);
        if (Mathf.Abs(scale - currentScale) < 0.001f) return;
        currentScale = scale;
        if (mesh == null) return;
        for (int r = 0; r < rows; r++)
        {
            float rad = RowRadius(r) * scale;
            for (int s = 0; s < segs; s++)
            {
                float a = s * Mathf.PI * 2f / segs;
                float x = Mathf.Cos(a) * rad, z = Mathf.Sin(a) * rad;
                int i = Index(r, s);
                verts[i].x = x;
                verts[i].z = z;
                verts[i].y = (TryGetLocalHeight(x, z, out float h) ? h : heights[i]) + SURFACE_LIFT;
            }
        }
        if (hasCenter) verts[0].y = heights[0] + SURFACE_LIFT;
        mesh.vertices = verts;
        mesh.RecalculateBounds();
    }

    private void OnDestroy()
    {
        if (mesh != null) Destroy(mesh);
    }
}
