using System;
using UnityEngine;

/// <summary>
/// Tweakable numbers for every pig's [Z] Ultimate. Edit the asset at Assets/Resources/PigUltimateSettings.asset in the
/// Inspector. If the asset is missing, the defaults below are used. Add a new [Serializable] block here when another
/// pig gets an ultimate.
/// </summary>
[CreateAssetMenu(fileName = "PigUltimateSettings", menuName = "Pig Royale/Ultimate Settings")]
public class PigUltimateSettings : ScriptableObject
{
    [Serializable]
    public class ChargeRules
    {
        [Tooltip("Seconds to fill the meter from 0% with no combat.")]
        public float passiveChargeSeconds = 60f;
        [Tooltip("Percent of meter gained per point of damage dealt to enemies.")]
        public float chargePercentPerDamage = 0.35f;
        [Tooltip("Percent of meter gained per elimination.")]
        public float chargePercentPerKill = 25f;
    }

    [Serializable]
    public class SatelliteStrikeSettings
    {
        public string displayName = "SATELLITE STRIKE";
        [Tooltip("Enemies within this many meters of Agent 67 are marked through walls.")]
        public float markRange = 80f;
        [Tooltip("How long the marks (and the aiming window) last, in seconds.")]
        public float markDuration = 6f;
        [Tooltip("Farthest point you can drop the strike from Agent 67.")]
        public float maxAimRange = 80f;
        [Tooltip("Seconds the red warning circle is shown before the laser hits.")]
        public float warningDelay = 1.5f;   // buff: 2 -> 1.5
        public float damage = 60f;
        [Tooltip("Blast radius of the laser in meters.")]
        public float radius = 8f;           // buff: 6 -> 8
        public float knockbackForce = 20f;
        [Tooltip("How far away other players can hear the activation cue.")]
        public float activationSoundRange = 90f;
    }

    [Serializable]
    public class DownedSettings
    {
        [Tooltip("Duos/Squads only: 0 HP knocks you down instead of eliminating you while a teammate is still standing.")]
        public bool enabledInTeamModes = true;
        [Tooltip("Extra health pool while downed; enemies must deal this much more to finish you.")]
        public float downedHealth = 100f;
        public float bleedOutSeconds = 30f;
        [Tooltip("Movement speed multiplier while crawling.")]
        public float crawlSpeedMultiplier = 0.3f;
        public float reviveHoldSeconds = 4f;
        public float reviveRange = 2.5f;
        [Tooltip("HP you get back after a teammate revives you.")]
        public float reviveHealth = 30f;
    }

    [Serializable]
    public class HeavensHaloSettings
    {
        public string displayName = "HEAVEN'S HALO";
        [Tooltip("Radius of the golden ring in meters.")]
        public float radius = 10f;
        public float duration = 6f;
        [Tooltip("HP per second healed for the Angel and teammates inside.")]
        public float healPerSecond = 6f;
        [Range(0f, 1f), Tooltip("0.3 = take 30% less damage while inside.")]
        public float damageReduction = 0.3f;
        [Tooltip("The Angel survives one lethal hit at this HP while the Halo is active.")]
        public float lethalSaveHP = 1f;
        [Tooltip("Seconds a downed teammate must stay inside the Halo before being auto-revived.")]
        public float reviveDelaySeconds = 1.5f;
        [Tooltip("HP a downed teammate gets back when auto-revived by the Halo.")]
        public float reviveHealth = 50f;
        public float activationSoundRange = 70f;
    }

    [Serializable]
    public class TsunamiSettings
    {
        public string displayName = "TSUNAMI";
        [Tooltip("Visible wind-up before the wave launches (Aqua is rooted meanwhile).")]
        public float windupSeconds = 1.0f;
        public bool rootDuringWindup = true;
        [Tooltip("Total width of the wave front in meters.")]
        public float width = 18f;
        [Tooltip("Visual height of the wave in meters (a pig is ~1.8m tall).")]
        public float waveHeight = 4.5f;
        [Tooltip("Feet this high above the ground clear the wave. A normal jump peaks at 1.4-2.1m depending on the pig, " +
                 "a double jump at 2.8-4.2m, so 2.4 means only a double jump (or an agile pig's slide-jump) gets over it.")]
        public float jumpClearHeight = 2.4f;
        public float speed = 22f;
        public float travelDistance = 40f;
        public float damage = 25f;
        [Tooltip("Biggest knockback in the game (other projectiles top out around 32).")]
        public float knockbackForce = 45f;
        [Tooltip("Squad bonus: speed multiplier for teammates the wave passes through.")]
        public float allySpeedBoostMultiplier = 1.35f;
        public float allySpeedBoostDuration = 3f;
        public float activationSoundRange = 80f;
    }

    [Serializable]
    public class SiegeModeSettings
    {
        public string displayName = "SIEGE MODE";
        [Tooltip("Seconds the War Pig stays planted as a turret.")]
        public float duration = 7f;
        [Tooltip("Minigun fire rate multiplier while sieged (2 = 20 rounds/s). No overheat or cooldown during the ult.")]
        public float fireRateMultiplier = 2f;
        [Tooltip("Minigun range while sieged (normal: PigWarPigSettings.MinigunRange).")]
        public float range = 70f;
        [Range(0f, 1f), Tooltip("0.25 = 25% less damage from attackers inside the front cone. Also immune to knockback.")]
        public float frontDamageReduction = 0.25f;
        public float frontConeDegrees = 120f;
        [Tooltip("Squad bonus: teammates within this range BEHIND the War Pig take less damage.")]
        public float squadRadius = 6f;
        [Range(0f, 1f)] public float squadDamageReduction = 0.2f;
        public float activationSoundRange = 70f;
        [Tooltip("Local player sees Siege Mode in first person (barrels as a viewmodel). Others still see the turret.")]
        public bool firstPersonCamera = true;
    }

    [Serializable]
    public class UntouchableSettings
    {
        public string displayName = "UNTOUCHABLE";
        public float duration = 7f;
        [Range(0f, 1f), Tooltip("0.4 = Boss takes 40% less damage. Also immune to knockback and slows.")]
        public float damageReduction = 0.4f;
        [Range(0f, 1f), Tooltip("0.2 = Boss moves 20% faster while Untouchable.")]
        public float moveSpeedBonus = 0.2f;
        [Tooltip("Boss's tackle knockback is multiplied by this while Untouchable.")]
        public float tackleKnockbackMultiplier = 2f;
        [Tooltip("Squad bonus: teammates within this range take less damage.")]
        public float squadAuraRadius = 8f;
        [Range(0f, 1f)] public float squadDamageReduction = 0.2f;
        public float activationSoundRange = 70f;
    }

    [Serializable]
    public class DemolitionDerbySettings
    {
        public string displayName = "DEMOLITION DERBY";
        public float duration = 6f;
        public float driveSpeed = 18f;
        [Tooltip("Max turning speed in degrees per second (low = wide turning radius).")]
        public float turnRateDegrees = 70f;
        public float ramDamage = 35f;
        [Tooltip("Launch force applied to rammed enemies (mostly upward).")]
        public float ramLaunchForce = 30f;
        public float ramHitRadius = 2.6f;
        [Tooltip("Seconds before the same enemy can be rammed again.")]
        public float ramRehitCooldown = 0.8f;
        [Tooltip("Hitting a wall stuns Hotrod for this long (the derby keeps going after).")]
        public float wallStunSeconds = 1f;
        public float fireTrailDamagePerSecond = 6f;
        public float fireTrailLifetime = 3f;
        public float fireTrailSpawnInterval = 0.25f;
        public float fireTrailRadius = 1.6f;
        [Tooltip("Squad bonus: teammates within this range can hold the Interact key (default F) to ride on the hood.")]
        public float hoodRideBoardRange = 3f;
        public float hoodRideHoldSeconds = 0.5f;
        public float activationSoundRange = 80f;
    }

    [Serializable]
    public class WhiteoutSettings
    {
        public string displayName = "WHITEOUT";
        [Tooltip("Dome radius in meters (30m wide dome = 15).")]
        public float radius = 15f;              // buff: 7 -> 15
        public float duration = 6f;
        [Tooltip("Enemy movement speed multiplier inside (0.45 = 55% slow).")]
        public float enemySlowMultiplier = 0.45f;   // buff: 0.6 -> 0.45
        public float enemyDamagePerSecond = 5f;
        [Tooltip("Enemies still inside when the dome ends are frozen this long.")]
        public float endFreezeSeconds = 1.0f;
        [Range(0f, 1f), Tooltip("How white the screen gets for enemies inside (reduced vision).")]
        public float enemyVisionWhiteout = 0.6f;
        [Range(0f, 1f), Tooltip("Squad bonus: frost armor damage reduction for teammates inside.")]
        public float allyFrostArmorReduction = 0.25f;
        public float activationSoundRange = 80f;
    }

    [Serializable]
    public class ShowdownSettings
    {
        public string displayName = "SHOWDOWN";
        [Tooltip("Lassoes the nearest enemy within this range. No target = ult isn't spent.")]
        public float searchRange = 30f;
        public float duration = 6f;
        public float startRadius = 12f;
        public float endRadius = 6f;
        [Tooltip("0.1 = Sheriff deals +10% damage to the target inside the ring.")]
        public float sheriffDamageBonus = 0.1f;
        [Tooltip("Strength of the lasso yank pulling the target toward the Sheriff.")]
        public float lassoPullForce = 22f;
        public float activationSoundRange = 80f;
    }

    [Serializable]
    public class JackOBarrageSettings
    {
        public string displayName = "JACK-O'-BARRAGE";
        public int bombCount = 6;
        [Tooltip("Bombs are fired evenly over this many seconds.")]
        public float fireDuration = 3f;
        public float damagePerBomb = 18f;
        public float blastRadius = 4.5f;
        public float fuseSeconds = 1.5f;
        [Tooltip("Unused since bombs fly straight at the crosshair (kept so old settings assets still load).")]
        public float scatterRadius = 4f;
        [Tooltip("Speed of each pumpkin as it flies straight at the crosshair, m/s.")]
        public float shotSpeed = 34f;
        public float maxAimRange = 45f;
        [Tooltip("Pumpkin's speed multiplier while firing.")]
        public float selfSlowMultiplier = 0.5f;
        [Range(0f, 1f), Tooltip("Squad bonus: enemies hit take this much extra damage from the Pumpkin's teammates.")]
        public float vulnerabilityBonus = 0.15f;
        public float vulnerabilityDuration = 4f;
        public float activationSoundRange = 70f;
    }

    public ChargeRules charge = new ChargeRules();
    public DownedSettings downed = new DownedSettings();
    public SatelliteStrikeSettings satelliteStrike = new SatelliteStrikeSettings();
    public HeavensHaloSettings heavensHalo = new HeavensHaloSettings();
    public TsunamiSettings tsunami = new TsunamiSettings();
    public UntouchableSettings untouchable = new UntouchableSettings();
    public DemolitionDerbySettings demolitionDerby = new DemolitionDerbySettings();
    public WhiteoutSettings whiteout = new WhiteoutSettings();
    public ShowdownSettings showdown = new ShowdownSettings();
    public JackOBarrageSettings jackOBarrage = new JackOBarrageSettings();
    public SiegeModeSettings siegeMode = new SiegeModeSettings();

    private static PigUltimateSettings s_Instance;

    public static PigUltimateSettings Get()
    {
        if (s_Instance == null)
        {
            s_Instance = Resources.Load<PigUltimateSettings>("PigUltimateSettings");
            if (s_Instance == null)
            {
                s_Instance = CreateInstance<PigUltimateSettings>(); // code defaults
            }
        }
        return s_Instance;
    }
}
