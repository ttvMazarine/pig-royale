using UnityEngine;

/// <summary>
/// Base [Q] / [E] numbers for every pig. Gameplay (PigFighter) and the Locker / Codex text both read these,
/// so the descriptions can never drift from the real values. Ultimates live in PigUltimateSettings,
/// War Pig's minigun / Swarm Rockets in PigWarPigSettings.
/// </summary>
public static class PigAbilityStats
{
    // ---- [Q] signature powers ----
    public const float BellySlamDamage = 36f, BellySlamForce = 24f;
    public const float PresentDamage = 40f, PresentForce = 23f, PresentRadius = 8.5f;
    public const float PumpkinDamage = 52f, PumpkinForce = 26f, PumpkinRadius = 8f;
    public const float HolySmiteDamage = 26f, HolySmiteForce = 18f;
    public const float RocketDamage = 30f, RocketForce = 20f, RocketRadius = 6f;
    public const float LassoDamage = 20f, LassoRange = 20f;
    public const float BubbleDamage = 32f, BubbleForce = 32f, BubbleRadius = 7f;
    public const int MoneyBagCount = 3;
    public const float MoneyBagDamage = 20f, MoneyBagForce = 16f, MoneyBagRadius = 4.5f;
    public const float NitroSpeed = 26f, NitroDuration = 1.2f, NitroRamDamage = 38f, NitroRamForce = 26f;

    // ---- [E] second powers ----
    public const float HolyShieldDuration = 4.2f;           // Angel's own Holy Shield
    public const float HolyShieldFallbackDuration = 3.2f;   // any other pig given a Holy Shield
    public const float HolyShieldDamageTaken = 0.40f;       // damage AND knockback still taken while shielded
    public const float IceWallDuration = 7f, IceWallWidth = 8f, IceWallHeight = 3.4f, IceWallDepth = 1f;
    public const float OilDuration = 6f, OilRadius = 3.4f, OilSpinOut = 0.8f;
    public const float PhaseDuration = 2f;
    public const float RiptideDamage = 10f, RiptideForce = 18f;
    public const int GoonCount = 2;
    public const float GoonDuration = 8f, GoonPunchDamage = 6f;
    public const float MudDuration = 4f, MudRadius = 4.6f, MudSlowMultiplier = 0.5f, MudHealPerSecond = 4f;

    /// <summary>Base [Q] cooldown per class (live-patch multipliers are applied on top).</summary>
    public static float PrimaryCooldown(PigAbilityType t)
    {
        switch (t)
        {
            case PigAbilityType.BellySlam:          return 4.2f;
            case PigAbilityType.BlizzardSlam:       return 4.0f;
            case PigAbilityType.PumpkinBomb:        return 3.5f;
            case PigAbilityType.DivineAscent:       return 4.2f;
            case PigAbilityType.AppleRocket:        return 3.5f;   // rebalance: 3.0 -> 3.5
            case PigAbilityType.WildWestLasso:      return 3.2f;
            case PigAbilityType.TidalBubble:        return 3.8f;
            case PigAbilityType.HostileTakeover:    return 4.6f;
            case PigAbilityType.NitroRam:           return 3.6f;
            case PigAbilityType.MinigunSuppression: return PigWarPigSettings.MinigunCooldown;
            default:                                return 4.0f;
        }
    }

    /// <summary>[E] cooldown per class.</summary>
    public static float SecondaryCooldown(PigAbilityType t)
    {
        switch (t)
        {
            case PigAbilityType.BellySlam:          return 10f;    // Mud Wallow
            case PigAbilityType.BlizzardSlam:       return 11f;    // Ice Wall (rebalance: 9 -> 11)
            case PigAbilityType.PumpkinBomb:        return 9f;     // Phantom Phase
            case PigAbilityType.DivineAscent:       return 6.5f;   // Holy Shield
            case PigAbilityType.AppleRocket:        return 12f;    // Recon Pulse
            case PigAbilityType.WildWestLasso:      return 6f;     // Quick-Draw Dodge Roll (rebalance: 4.5 -> 6)
            case PigAbilityType.TidalBubble:        return 6f;     // Riptide Dash
            case PigAbilityType.HostileTakeover:    return 12f;    // Hired Goons (rebalance: 15 -> 12)
            case PigAbilityType.NitroRam:           return 12f;    // Oil Slick (rebalance: 8 -> 12)
            case PigAbilityType.MinigunSuppression: return PigWarPigSettings.SwarmCooldown;
            default:                                return 10f;
        }
    }

    /// <summary>"4.2s" style number without trailing zeros.</summary>
    public static string Sec(float s) => s.ToString("0.##") + "s";
    public static string Pct(float fraction) => Mathf.RoundToInt(fraction * 100f) + "%";
}
