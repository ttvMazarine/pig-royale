using System;
using UnityEngine;

namespace PigRoyale.Combat
{
    public enum AbilitySlot
    {
        PrimaryQ,
        SecondaryE,
        UltimateR
    }

    /// <summary>
    /// Serializable configuration for a pig fighter ability.
    /// </summary>
    [Serializable]
    public class AbilityData
    {
        public string AbilityName = "Pig Dash";
        public float Cooldown = 6f;
        public float Range = 5f;
        public float Damage = 15f;
        public float KnockbackForce = 10f;
    }

    /// <summary>
    /// Handles Q and E active abilities plus Ultimate charge/cooldown management
    /// and ability execution for pig fighters.
    /// </summary>
    public class AbilitySystem : MonoBehaviour
    {
        [Header("Active Abilities")]
        [SerializeField] private AbilityData abilityQ = new AbilityData { AbilityName = "Truffle Charge", Cooldown = 5f, Damage = 18f, KnockbackForce = 12f };
        [SerializeField] private AbilityData abilityE = new AbilityData { AbilityName = "Mud Slam", Cooldown = 8f, Damage = 24f, KnockbackForce = 16f };

        [Header("Ultimate Ability")]
        [SerializeField] private AbilityData ultimateR = new AbilityData { AbilityName = "Boar Stampede", Cooldown = 2f, Damage = 45f, KnockbackForce = 28f };
        [SerializeField] private float maxUltimateCharge = 100f;
        [SerializeField] private float passiveChargePerSecond = 2f;

        [Header("Input")]
        [SerializeField] private KeyCode keyQ = KeyCode.Q;
        [SerializeField] private KeyCode keyE = KeyCode.E;
        [SerializeField] private KeyCode keyUltimate = KeyCode.R;

        public event Action<AbilitySlot, AbilityData> OnAbilityExecuted;
        public event Action<float> OnUltimateChargeChanged;

        private float _cooldownQ;
        private float _cooldownE;
        private float _cooldownUltimate;
        private float _currentUltimateCharge;

        public float CooldownRemainingQ => Mathf.Max(0f, _cooldownQ);
        public float CooldownRemainingE => Mathf.Max(0f, _cooldownE);
        public float UltimateChargePercent => maxUltimateCharge > 0f ? (_currentUltimateCharge / maxUltimateCharge) * 100f : 0f;
        public bool IsUltimateReady => _currentUltimateCharge >= maxUltimateCharge && _cooldownUltimate <= 0f;

        private void Update()
        {
            TickCooldowns(Time.deltaTime);
            AddUltimateCharge(passiveChargePerSecond * Time.deltaTime);
            HandleInput();
        }

        private void TickCooldowns(float deltaTime)
        {
            if (_cooldownQ > 0f) _cooldownQ = Mathf.Max(0f, _cooldownQ - deltaTime);
            if (_cooldownE > 0f) _cooldownE = Mathf.Max(0f, _cooldownE - deltaTime);
            if (_cooldownUltimate > 0f) _cooldownUltimate = Mathf.Max(0f, _cooldownUltimate - deltaTime);
        }

        private void HandleInput()
        {
            if (Input.GetKeyDown(keyQ)) TryUseAbility(AbilitySlot.PrimaryQ);
            if (Input.GetKeyDown(keyE)) TryUseAbility(AbilitySlot.SecondaryE);
            if (Input.GetKeyDown(keyUltimate)) TryUseAbility(AbilitySlot.UltimateR);
        }

        /// <summary>
        /// Attempts to execute the requested ability slot if off cooldown / charged.
        /// </summary>
        public bool TryUseAbility(AbilitySlot slot)
        {
            switch (slot)
            {
                case AbilitySlot.PrimaryQ:
                    if (_cooldownQ > 0f) return false;
                    _cooldownQ = abilityQ.Cooldown;
                    ExecuteAbility(slot, abilityQ);
                    return true;

                case AbilitySlot.SecondaryE:
                    if (_cooldownE > 0f) return false;
                    _cooldownE = abilityE.Cooldown;
                    ExecuteAbility(slot, abilityE);
                    return true;

                case AbilitySlot.UltimateR:
                    if (!IsUltimateReady) return false;
                    _currentUltimateCharge = 0f;
                    _cooldownUltimate = ultimateR.Cooldown;
                    OnUltimateChargeChanged?.Invoke(0f);
                    ExecuteAbility(slot, ultimateR);
                    return true;

                default:
                    return false;
            }
        }

        /// <summary>
        /// Adds charge toward the pig fighter's Ultimate (e.g., from dealing damage or picking up orbs).
        /// </summary>
        public void AddUltimateCharge(float amount)
        {
            if (amount <= 0f || _currentUltimateCharge >= maxUltimateCharge) return;

            _currentUltimateCharge = Mathf.Clamp(_currentUltimateCharge + amount, 0f, maxUltimateCharge);
            OnUltimateChargeChanged?.Invoke(UltimateChargePercent);
        }

        protected virtual void ExecuteAbility(AbilitySlot slot, AbilityData data)
        {
            // Trigger animations, VFX, or hitboxes via listeners or subclass overrides
            OnAbilityExecuted?.Invoke(slot, data);
        }
    }
}
