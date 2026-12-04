using System;
using UnityEngine;

namespace PigRoyale.Physics
{
    /// <summary>
    /// Implements platform-fighter percentage-based knockback scaling and impulse physics
    /// supporting both Rigidbody and CharacterController components.
    /// </summary>
    public class KnockbackController : MonoBehaviour
    {
        [Header("Knockback Scaling")]
        [SerializeField] private float weight = 100f;
        [SerializeField] private float percentageScaleFactor = 0.015f;
        [SerializeField] private float upwardLiftBias = 0.35f;
        [SerializeField] private float maxKnockbackPercentage = 999f;

        [Header("CharacterController Decay")]
        [SerializeField] private float impactDecayRate = 8f;
        [SerializeField] private float gravity = -24f;

        public event Action<float> OnPercentageChanged;
        public event Action<Vector3> OnKnockbackApplied;

        private Rigidbody _rigidbody;
        private CharacterController _characterController;
        private Vector3 _externalVelocity;
        private float _currentPercentage;

        public float CurrentPercentage => _currentPercentage;

        private void Awake()
        {
            _rigidbody = GetComponent<Rigidbody>();
            _characterController = GetComponent<CharacterController>();
        }

        private void Update()
        {
            // Apply decaying impulse velocity when using a CharacterController
            if (_characterController != null && _rigidbody == null)
            {
                if (!_characterController.isGrounded)
                {
                    _externalVelocity.y += gravity * Time.deltaTime;
                }
                else if (_externalVelocity.y < 0f)
                {
                    _externalVelocity.y = -1f;
                }

                if (_externalVelocity.sqrMagnitude > 0.001f)
                {
                    _characterController.Move(_externalVelocity * Time.deltaTime);
                    _externalVelocity.x = Mathf.Lerp(_externalVelocity.x, 0f, impactDecayRate * Time.deltaTime);
                    _externalVelocity.z = Mathf.Lerp(_externalVelocity.z, 0f, impactDecayRate * Time.deltaTime);
                }
            }
        }

        /// <summary>
        /// Applies damage to increase knockback percentage, then launches the pig fighter.
        /// </summary>
        public void ApplyHit(Vector3 hitDirection, float damage, float baseKnockback, float knockbackGrowth = 1f)
        {
            AddDamage(damage);

            float weightMultiplier = 100f / Mathf.Max(20f, weight);
            float percentMultiplier = 1f + (_currentPercentage * percentageScaleFactor * knockbackGrowth);
            float totalMagnitude = baseKnockback * percentMultiplier * weightMultiplier;

            Vector3 dir = hitDirection.normalized;
            dir.y = Mathf.Max(dir.y, upwardLiftBias);
            Vector3 impulse = dir.normalized * totalMagnitude;

            ApplyImpulse(impulse);
        }

        /// <summary>
        /// Adds percentage damage without applying an impulse.
        /// </summary>
        public void AddDamage(float damage)
        {
            if (damage <= 0f) return;
            _currentPercentage = Mathf.Clamp(_currentPercentage + damage, 0f, maxKnockbackPercentage);
            OnPercentageChanged?.Invoke(_currentPercentage);
        }

        /// <summary>
        /// Resets knockback percentage and velocity (e.g., on respawn).
        /// </summary>
        public void ResetKnockback()
        {
            _currentPercentage = 0f;
            _externalVelocity = Vector3.zero;
            if (_rigidbody != null)
            {
                _rigidbody.velocity = Vector3.zero;
            }
            OnPercentageChanged?.Invoke(0f);
        }

        private void ApplyImpulse(Vector3 impulse)
        {
            if (_rigidbody != null)
            {
                _rigidbody.AddForce(impulse, ForceMode.Impulse);
            }
            else if (_characterController != null)
            {
                _externalVelocity += impulse;
            }
            else
            {
                Debug.LogWarning("[KnockbackController] No Rigidbody or CharacterController found.");
            }

            OnKnockbackApplied?.Invoke(impulse);
        }
    }
}
