using UnityEngine;
using System.Collections.Generic;

// Render distance (visual only). Combined static meshes are split by size category onto render-only layers that the
// camera culls by distance (PigRenderQuality), the terrain gets LOD tiles drawn instead of the one full-detail mesh, and
// default-sphere visuals use a low-poly sphere. No collider, chest, door or navigation object is moved, disabled or
// re-layered: only renderer-only objects created here use the new layers.
public partial class BlitzIslandGenerator
{
    public const int RenderLayerSmall = 20, RenderLayerInterior = 21, RenderLayerMedium = 22;   // 0 (Default) = Large

    /// <summary>Combined-mesh cell size per layer: small cells for short cull distances so a cell's centre is a good distance proxy.</summary>
    private static float RenderCellSize(int layer) =>
        layer == RenderLayerSmall || layer == RenderLayerInterior ? 40f : layer == RenderLayerMedium ? 80f : 160f;

    /// <summary>
    /// Deterministic category for one static renderer (bounds in world space). Solid structure stays Large so building
    /// shells never get holes; trim/windows/lamps (non-solid) and small solid props are culled closer.
    /// </summary>
    private int ClassifyRenderLayer(MeshRenderer mr, bool solid)
    {
        Bounds b = mr.bounds;
        float size = Mathf.Max(b.size.x, Mathf.Max(b.size.y, b.size.z));
        // Interior = inside a footprint AND under a ceiling/roof, so rooftop details and tower crowns stay visible.
        if (size < 6f && IsInsideBuildingFootprint(b.center) &&
            Physics.Raycast(new Vector3(b.center.x, b.max.y + 0.05f, b.center.z), Vector3.up, 40f, ~(1 << 2), QueryTriggerInteraction.Ignore))
            return RenderLayerInterior;
        if (solid) return size < 1.5f ? RenderLayerSmall : 0;
        return size < 4f ? RenderLayerMedium : 0;
    }

    /// <summary>True when a world point is inside a building footprint, 1 m in from its outer walls.</summary>
    private bool IsInsideBuildingFootprint(Vector3 world)
    {
        Vector2 p = new Vector2(world.x, world.z) / mapScale;
        float margin = 1f / mapScale;
        for (int i = 0; i < buildingFootprints.Count; i++)
        {
            BuildingFootprint fp = buildingFootprints[i];
            Vector2 d = p - fp.center;
            float rad = fp.rotY * Mathf.Deg2Rad;
            float lx = Mathf.Abs(d.x * Mathf.Cos(rad) - d.y * Mathf.Sin(rad));
            float lz = Mathf.Abs(d.x * Mathf.Sin(rad) + d.y * Mathf.Cos(rad));
            if (lx < fp.size.x * 0.5f - margin && lz < fp.size.y * 0.5f - margin) return true;
        }
        return false;
    }

    private static Mesh s_LowPolySphere;
    /// <summary>Unity's default sphere is 768 triangles; boulders and blobs only need ~140. Same 0.5 radius.</summary>
    private static Mesh RenderSphereMesh(Mesh source)
    {
        if (source == null || source.name != "Sphere" || source.vertexCount != 515) return source;
        if (s_LowPolySphere != null) return s_LowPolySphere;
        const int seg = 12, rings = 7;
        var v = new List<Vector3>(); var t = new List<int>();
        for (int r = 0; r <= rings; r++)
        {
            float phi = Mathf.PI * r / rings;
            for (int s = 0; s <= seg; s++)
            {
                float th = 2f * Mathf.PI * s / seg;
                v.Add(new Vector3(Mathf.Sin(phi) * Mathf.Cos(th), Mathf.Cos(phi), Mathf.Sin(phi) * Mathf.Sin(th)) * 0.5f);
            }
        }
        for (int r = 0; r < rings; r++)
            for (int s = 0; s < seg; s++)
            {
                int a = r * (seg + 1) + s, b = a + seg + 1;
                if (r > 0) t.AddRange(new[] { a, a + 1, b });
                if (r < rings - 1) t.AddRange(new[] { a + 1, b + 1, b });
            }
        s_LowPolySphere = new Mesh { name = "LowPolySphere" };
        s_LowPolySphere.SetVertices(v); s_LowPolySphere.SetTriangles(t, 0);
        s_LowPolySphere.RecalculateNormals(); s_LowPolySphere.RecalculateBounds();
        return s_LowPolySphere;
    }

    /// <summary>World-space signs (TextMesh, no colliders) are trim: cull them with the Medium layer.</summary>
    private void AssignSignTextRenderLayer()
    {
        foreach (TextMesh text in mapRoot.GetComponentsInChildren<TextMesh>(true))
            if (text.GetComponent<Collider>() == null) text.gameObject.layer = RenderLayerMedium;
    }

    private void EnsureRenderDistanceManager()
    {
        PigRenderQuality.ApplySaved();
        PigRenderDistance manager = GetComponent<PigRenderDistance>();
        if (manager == null) manager = gameObject.AddComponent<PigRenderDistance>();
        manager.Init(this);
    }

    // ---------------- Terrain LOD tiles ----------------
    private const int TerrainTileCells = 50;
    private static readonly int[] TerrainLodSteps = { 1, 2, 5 };
    private static readonly float[] TerrainLodDistances = { 200f, 500f };   // metres to tile centre, scaled by the preset LOD bias

    // LODGroup is stripped from the shipped player, so tiles switch levels here (forceRenderingOff on the others).
    private sealed class TerrainLodTile { public Vector3 center; public Renderer[] levels; public int active = -1; }
    private readonly List<TerrainLodTile> terrainLodTiles = new List<TerrainLodTile>();

    /// <summary>Picks each terrain tile's level from the viewer distance (10 m hysteresis). Called every frame, no allocations.</summary>
    public void UpdateTerrainLods(Vector3 viewer)
    {
        float bias = PigRenderQuality.LodBias;
        for (int t = 0; t < terrainLodTiles.Count; t++)
        {
            TerrainLodTile tile = terrainLodTiles[t];
            float d = Vector3.Distance(viewer, tile.center);
            int want = TerrainLodDistances.Length;
            for (int i = 0; i < TerrainLodDistances.Length; i++)
            {
                float limit = TerrainLodDistances[i] * bias + (tile.active >= 0 && tile.active <= i ? 10f : -10f);
                if (d < limit) { want = i; break; }
            }
            if (want == tile.active) continue;
            tile.active = want;
            for (int i = 0; i < tile.levels.Length; i++) tile.levels[i].forceRenderingOff = i != want;
        }
    }

    /// <summary>
    /// Draws the island terrain as LOD tiles (full, 1/2 and 1/5 resolution, with skirts against cracks) and stops
    /// drawing the single full mesh. Its MeshCollider and mesh are unchanged, so physics and every height query are
    /// exactly as before. Holes (deep ocean, the Undertide shore ring) are kept at full resolution.
    /// </summary>
    private void BuildTerrainLodTiles()
    {
        Transform terrain = mapRoot != null ? mapRoot.Find("IslandTerrain") : null;
        if (terrain == null) return;
        MeshFilter mf = terrain.GetComponent<MeshFilter>();
        MeshRenderer mr = terrain.GetComponent<MeshRenderer>();
        Mesh src = mf != null ? mf.sharedMesh : null;
        int res = terrainResolution, vpr = res + 1;
        if (src == null || mr == null || src.vertexCount != vpr * vpr || src.subMeshCount > 8) return;

        Vector3[] v = src.vertices; Vector3[] n = src.normals; Vector2[] uv = src.uv;
        int subs = src.subMeshCount;
        sbyte[] cellSub = new sbyte[res * res];
        for (int i = 0; i < cellSub.Length; i++) cellSub[i] = -1;
        for (int s = 0; s < subs; s++)
        {
            int[] tris = src.GetTriangles(s);
            for (int k = 0; k + 5 < tris.Length; k += 6)
            {
                int i0 = tris[k], x = i0 % vpr, z = i0 / vpr;
                if (x < res && z < res) cellSub[z * res + x] = (sbyte)s;
            }
        }

        Transform tilesRoot = new GameObject("TerrainLodTiles").transform;
        tilesRoot.SetParent(mapRoot, false);
        Material[] mats = mr.sharedMaterials;
        int tilesPerSide = (res + TerrainTileCells - 1) / TerrainTileCells;
        int built = 0;
        terrainLodTiles.Clear();
        var verts = new List<Vector3>(4096); var norms = new List<Vector3>(4096); var uvs = new List<Vector2>(4096);
        var idx = new List<int>[subs];
        for (int s = 0; s < subs; s++) idx[s] = new List<int>(8192);
        var localOf = new Dictionary<int, int>(4096);
        int[] counts = new int[subs];

        for (int tz = 0; tz < tilesPerSide; tz++)
            for (int tx = 0; tx < tilesPerSide; tx++)
            {
                int x0 = tx * TerrainTileCells, z0 = tz * TerrainTileCells;
                int x1 = Mathf.Min(res, x0 + TerrainTileCells), z1 = Mathf.Min(res, z0 + TerrainTileCells);
                bool any = false;
                for (int z = z0; z < z1 && !any; z++) for (int x = x0; x < x1; x++) if (cellSub[z * res + x] >= 0) { any = true; break; }
                if (!any) continue;

                GameObject tile = new GameObject($"TerrainLod_{tx}_{tz}");
                tile.transform.SetParent(tilesRoot, false);
                var levels = new Renderer[TerrainLodSteps.Length];
                for (int l = 0; l < TerrainLodSteps.Length; l++)
                {
                    int step = TerrainLodSteps[l];
                    verts.Clear(); norms.Clear(); uvs.Clear(); localOf.Clear();
                    for (int s = 0; s < subs; s++) idx[s].Clear();
                    int V(int gx, int gz)
                    {
                        int g = gz * vpr + gx;
                        if (localOf.TryGetValue(g, out int li)) return li;
                        li = verts.Count; localOf[g] = li;
                        verts.Add(v[g]); norms.Add(n[g]); uvs.Add(uv[g]);
                        return li;
                    }
                    void Quad(int ax, int az, int bx, int bz, int sub)
                    {
                        int i0 = V(ax, az), i1 = V(bx, az), i2 = V(ax, bz), i3 = V(bx, bz);
                        idx[sub].Add(i0); idx[sub].Add(i2); idx[sub].Add(i1);
                        idx[sub].Add(i1); idx[sub].Add(i2); idx[sub].Add(i3);
                    }
                    for (int bz = z0; bz < z1; bz += step)
                        for (int bx = x0; bx < x1; bx += step)
                        {
                            int ex = Mathf.Min(x1, bx + step), ez = Mathf.Min(z1, bz + step);
                            bool full = true;
                            for (int s = 0; s < subs; s++) counts[s] = 0;
                            for (int z = bz; z < ez; z++)
                                for (int x = bx; x < ex; x++)
                                {
                                    int cs = cellSub[z * res + x];
                                    if (cs < 0) full = false; else counts[cs]++;
                                }
                            if (full)
                            {
                                int best = 0;
                                for (int s = 1; s < subs; s++) if (counts[s] > counts[best]) best = s;
                                Quad(bx, bz, ex, ez, best);
                            }
                            else
                            {
                                for (int z = bz; z < ez; z++)
                                    for (int x = bx; x < ex; x++)
                                    {
                                        int cs = cellSub[z * res + x];
                                        if (cs >= 0) Quad(x, z, x + 1, z + 1, cs);
                                    }
                            }
                        }
                    // Skirts along the tile border hide cracks against neighbours drawn at another LOD.
                    float depth = 2f + step * 1.2f;
                    void Skirt(int ax, int az, int bx, int bz, int cellX, int cellZ)
                    {
                        int cs = cellSub[cellZ * res + cellX];
                        if (cs < 0) return;
                        int ta = V(ax, az), tb = V(bx, bz);
                        int da = verts.Count; verts.Add(verts[ta] + Vector3.down * depth); norms.Add(norms[ta]); uvs.Add(uvs[ta]);
                        int db = verts.Count; verts.Add(verts[tb] + Vector3.down * depth); norms.Add(norms[tb]); uvs.Add(uvs[tb]);
                        var list = idx[cs];
                        list.Add(ta); list.Add(tb); list.Add(da); list.Add(tb); list.Add(db); list.Add(da);   // both sides
                        list.Add(ta); list.Add(da); list.Add(tb); list.Add(tb); list.Add(da); list.Add(db);
                    }
                    for (int x = x0; x < x1; x += step)
                    {
                        int ex = Mathf.Min(x1, x + step);
                        Skirt(x, z0, ex, z0, x, z0);
                        Skirt(x, z1, ex, z1, x, z1 - 1);
                    }
                    for (int z = z0; z < z1; z += step)
                    {
                        int ez = Mathf.Min(z1, z + step);
                        Skirt(x0, z, x0, ez, x0, z);
                        Skirt(x1, z, x1, ez, x1 - 1, z);
                    }

                    var mesh = new Mesh { name = $"TerrainLod_{tx}_{tz}_L{l}" };
                    if (verts.Count > 65000) mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
                    mesh.SetVertices(verts); mesh.SetNormals(norms); mesh.SetUVs(0, uvs);
                    mesh.subMeshCount = subs;
                    for (int s = 0; s < subs; s++) mesh.SetTriangles(idx[s], s);
                    mesh.RecalculateBounds();

                    GameObject lodObj = new GameObject("L" + l);
                    lodObj.transform.SetParent(tile.transform, false);
                    lodObj.AddComponent<MeshFilter>().sharedMesh = mesh;
                    MeshRenderer r = lodObj.AddComponent<MeshRenderer>();
                    r.sharedMaterials = mats;
                    r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    r.receiveShadows = true;
                    r.forceRenderingOff = l != TerrainLodSteps.Length - 1;   // far level until the first update
                    levels[l] = r;
                }
                terrainLodTiles.Add(new TerrainLodTile { center = levels[0].bounds.center, levels = levels, active = TerrainLodSteps.Length - 1 });
                built++;
            }
        // The full-resolution mesh keeps its collider and stays the source of truth; it just isn't drawn any more.
        if (built > 0) mr.forceRenderingOff = true;
        Debug.Log($"[RenderLod] terrain: {built} LOD tiles ({TerrainTileCells} cells, steps 1/2/5)");
    }
}
