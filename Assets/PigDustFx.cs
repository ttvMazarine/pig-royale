using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Pooled dust puffs and sparks for the procedural sprint / slide animations. A fixed ring of spheres is reused
/// (oldest first), so spawning never creates GameObjects once the pool has filled.
/// </summary>
public sealed class PigDustFx : MonoBehaviour
{
    private const int POOL_SIZE = 64;
    private static readonly Color DustColor = new Color(0.80f, 0.72f, 0.60f, 0.6f);
    private static readonly Color SparkColor = new Color(1f, 0.62f, 0.15f, 1f);
    private static readonly Color HealColor = new Color(1f, 0.92f, 0.45f, 1f);

    private sealed class Puff
    {
        public Transform t;
        public Renderer r;
        public float age, life, size, rise;
        public bool active;
    }

    private static PigDustFx s_Instance;
    private static Material s_DustMat, s_SparkMat, s_HealMat;
    private readonly Puff[] puffs = new Puff[POOL_SIZE];
    private int next;

    public static void Spawn(Vector3 pos, float size, float life, float rise, bool spark)
    {
        if (s_Instance == null)
        {
            GameObject go = new GameObject("PigDustFx");
            s_Instance = go.AddComponent<PigDustFx>();
        }
        s_Instance.SpawnInternal(pos, size, life, rise, spark ? 1 : 0);
    }

    /// <summary>Glowing gold mote that floats up (healing sparkle).</summary>
    public static void SpawnHeal(Vector3 pos, float size, float life, float rise)
    {
        if (s_Instance == null)
        {
            GameObject go = new GameObject("PigDustFx");
            s_Instance = go.AddComponent<PigDustFx>();
        }
        s_Instance.SpawnInternal(pos, size, life, rise, 2);
    }

    private void SpawnInternal(Vector3 pos, float size, float life, float rise, int kind)
    {
        if (s_DustMat == null) s_DustMat = PigGame.MakeMaterial(DustColor, null, 0.1f);
        if (s_SparkMat == null) s_SparkMat = PigGame.MakeMaterial(SparkColor, null, 0.1f);
        if (s_HealMat == null) s_HealMat = PigGame.MakeMaterial(HealColor, null, 0.1f, 0f, HealColor * 2.2f);

        Puff p = puffs[next];
        if (p == null)
        {
            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            go.name = "DustPuff";
            Collider c = go.GetComponent<Collider>();
            if (c != null) Destroy(c);
            go.transform.SetParent(transform, false);
            Renderer r = go.GetComponent<Renderer>();
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = false;
            p = new Puff { t = go.transform, r = r };
            puffs[next] = p;
        }
        next = (next + 1) % POOL_SIZE;

        p.r.sharedMaterial = kind == 2 ? s_HealMat : kind == 1 ? s_SparkMat : s_DustMat;
        p.t.position = pos;
        p.t.localScale = Vector3.one * (size * 0.5f);
        p.age = 0f;
        p.life = Mathf.Max(0.05f, life);
        p.size = size;
        p.rise = rise;
        p.active = true;
        if (!p.t.gameObject.activeSelf) p.t.gameObject.SetActive(true);
    }

    private void Update()
    {
        float dt = Time.deltaTime;
        for (int i = 0; i < puffs.Length; i++)
        {
            Puff p = puffs[i];
            if (p == null || !p.active) continue;
            p.age += dt;
            if (p.age >= p.life)
            {
                p.active = false;
                p.t.gameObject.SetActive(false);
                continue;
            }
            float k = p.age / p.life;
            // Puff out, then shrink away (shared materials can't fade, so size does the fading)
            p.t.localScale = Vector3.one * (p.size * (0.5f + k) * (1f - k * k * k));
            p.t.position += Vector3.up * (p.rise * dt);
        }
    }

    private void OnDestroy()
    {
        if (s_Instance == this) s_Instance = null;
    }
}
