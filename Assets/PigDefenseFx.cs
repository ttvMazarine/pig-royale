using UnityEngine;

/// <summary>
/// Defensive-state visuals that every machine plays for every pig (stage 2 readability pass):
///  - Shield break: blue glass shards + glassy crack when inventory shield points hit 0 from a hit
///  - Invulnerable shimmer: pale pulsing shell while a hit would do nothing (Phantom Phase, Dodge Roll i-frames)
/// Both are driven from state each machine already has (shieldPoints is reduced in TakeDamage on every copy,
/// invulnerableTimer is set by the replicated E ability), so attacker, victim and spectators see the same thing.
/// </summary>
public partial class PigFighter
{
    private const float SHIMMER_SCALE = 2.25f;
    private const float SHIMMER_PULSE_SPEED = 9f;
    private const float SHIMMER_ALPHA_MIN = 0.10f, SHIMMER_ALPHA_MAX = 0.30f;
    private const int SHIELD_SHARD_COUNT = 12;

    private static readonly Color SHIMMER_COLOR = new Color(0.85f, 0.95f, 1f, 0.2f);
    private static readonly Color SHIELD_SHARD_COLOR = new Color(0.35f, 0.75f, 1f, 1f);
    private static Material s_ShieldShardMat, s_ShieldBurstMat;

    private GameObject invulnShimmer;
    private Material invulnShimmerMat;

    /// <summary>True while hits on this pig are ignored entirely (shown as IMMUNE).</summary>
    public bool IsInvulnerable => invulnerableTimer > 0f;

    /// <summary>Called every frame from Update (local, AI and network replicas).</summary>
    private void UpdateDefenseFx()
    {
        bool show = invulnerableTimer > 0f && !isEliminated && !isBattleBusPassenger && !isSkydiving;
        if (!show)
        {
            if (invulnShimmer != null && invulnShimmer.activeSelf) invulnShimmer.SetActive(false);
            return;
        }
        if (invulnShimmer == null)
        {
            invulnShimmer = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            invulnShimmer.name = "InvulnShimmer";
            Destroy(invulnShimmer.GetComponent<Collider>());
            // Not parented: the pig's renderer lists (damage flash / ghost tint) are gathered from its children
            invulnShimmerMat = PigAbilityVisuals.MakeTranslucent(SHIMMER_COLOR);
            Renderer r = invulnShimmer.GetComponent<Renderer>();
            r.sharedMaterial = invulnShimmerMat;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
        }
        if (!invulnShimmer.activeSelf) invulnShimmer.SetActive(true);
        invulnShimmer.transform.position = transform.position + Vector3.up * 0.9f;
        float pulse = 0.5f + 0.5f * Mathf.Sin(Time.time * SHIMMER_PULSE_SPEED);
        Color c = SHIMMER_COLOR;
        c.a = Mathf.Lerp(SHIMMER_ALPHA_MIN, SHIMMER_ALPHA_MAX, pulse);
        invulnShimmerMat.color = c;
        invulnShimmer.transform.localScale = Vector3.one * (SHIMMER_SCALE * (0.97f + 0.06f * pulse));
    }

    /// <summary>Called from PigFighter.OnDestroy.</summary>
    private void DestroyDefenseFx()
    {
        if (invulnShimmer != null) Destroy(invulnShimmer);
        if (invulnShimmerMat != null) Destroy(invulnShimmerMat);
    }

    /// <summary>Shield points just hit 0 from a hit: blue shards + glass crack, plus HUD feedback for the local player.</summary>
    private void PlayShieldBreakFx(PigFighter attacker)
    {
        Vector3 p = transform.position + Vector3.up * 0.95f;
        if (s_ShieldShardMat == null) s_ShieldShardMat = PigGame.MakeMaterial(SHIELD_SHARD_COLOR, null, 0.95f, 0.2f, SHIELD_SHARD_COLOR * 1.6f);
        if (s_ShieldBurstMat == null) s_ShieldBurstMat = PigAbilityVisuals.MakeTranslucent(new Color(0.35f, 0.75f, 1f, 0.45f));

        GameObject burst = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        burst.name = "ShieldBreakBurst";
        Destroy(burst.GetComponent<Collider>());
        burst.transform.position = p;
        burst.GetComponent<Renderer>().sharedMaterial = s_ShieldBurstMat;
        burst.AddComponent<ExpandingBlastAnimation>().Init(2.6f, 0.22f);

        for (int i = 0; i < SHIELD_SHARD_COUNT; i++)
        {
            GameObject shard = GameObject.CreatePrimitive(PrimitiveType.Cube);
            shard.name = "ShieldShard";
            Destroy(shard.GetComponent<Collider>());
            Vector3 dir = Random.onUnitSphere;
            dir.y = Mathf.Abs(dir.y) * 0.8f + 0.2f;
            shard.transform.position = p + dir * 0.6f;
            shard.transform.rotation = Random.rotation;
            shard.transform.localScale = new Vector3(Random.Range(0.12f, 0.22f), Random.Range(0.12f, 0.22f), 0.03f);
            shard.GetComponent<Renderer>().sharedMaterial = s_ShieldShardMat;
            shard.AddComponent<FlingSparkAnimation>().Init(dir * Random.Range(5f, 8f), Random.Range(0.5f, 0.75f));
        }
        SoundManager.PlayShieldBreak(p, this);

        PigFighter me = PigGame.Instance != null ? PigGame.Instance.playerFighter : null;
        if (me == null) return;
        if (me == this) PigCombatFeedback.ReportShieldBrokenOnMe();
        else if (attacker == me) PigCombatFeedback.ReportShieldBroken(this);
    }
}
