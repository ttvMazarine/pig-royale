using System;
using System.Collections.Generic;
using UnityEngine;

namespace PigRoyale.World
{
    public enum LootRarity
    {
        Common,
        Uncommon,
        Rare,
        Epic,
        Legendary
    }

    /// <summary>
    /// Weighted loot table entry for weapons, gear, or consumables.
    /// </summary>
    [Serializable]
    public class LootDropEntry
    {
        public string ItemName = "Porkchop Launcher";
        public LootRarity Rarity = LootRarity.Common;
        public GameObject ItemPrefab;
        [Range(0.01f, 100f)] public float DropWeight = 10f;
    }

    /// <summary>
    /// Handles interactive loot chest spawning, opening state,
    /// and randomized weapon/item drops in the Pig Royale arena.
    /// </summary>
    public class LootChest : MonoBehaviour
    {
        [Header("Chest Settings")]
        [SerializeField] private int minDrops = 1;
        [SerializeField] private int maxDrops = 3;
        [SerializeField] private float dropSpreadRadius = 1.5f;
        [SerializeField] private float dropLaunchForce = 4f;
        [SerializeField] private Transform dropOrigin;

        [Header("Loot Table")]
        [SerializeField] private List<LootDropEntry> lootTable = new List<LootDropEntry>();

        [Header("Interaction")]
        [SerializeField] private KeyCode interactKey = KeyCode.F;

        public event Action<LootChest> OnChestOpened;
        public event Action<LootDropEntry, GameObject> OnLootSpawned;

        public bool IsOpened { get; private set; }
        private bool _playerInRange;

        private void Update()
        {
            if (!IsOpened && _playerInRange && Input.GetKeyDown(interactKey))
            {
                OpenChest();
            }
        }

        private void OnTriggerEnter(Collider other)
        {
            if (other.CompareTag("Player"))
            {
                _playerInRange = true;
            }
        }

        private void OnTriggerExit(Collider other)
        {
            if (other.CompareTag("Player"))
            {
                _playerInRange = false;
            }
        }

        /// <summary>
        /// Opens the chest once and spawns randomized loot drops from the weighted table.
        /// </summary>
        public void OpenChest()
        {
            if (IsOpened) return;

            IsOpened = true;
            OnChestOpened?.Invoke(this);

            int dropCount = UnityEngine.Random.Range(minDrops, maxDrops + 1);
            for (int i = 0; i < dropCount; i++)
            {
                LootDropEntry selected = PickWeightedLoot();
                if (selected != null)
                {
                    SpawnLootItem(selected);
                }
            }
        }

        /// <summary>
        /// Resets the chest state for a new match or respawned arena round.
        /// </summary>
        public void ResetChest()
        {
            IsOpened = false;
        }

        private LootDropEntry PickWeightedLoot()
        {
            if (lootTable == null || lootTable.Count == 0) return null;

            float totalWeight = 0f;
            foreach (LootDropEntry entry in lootTable)
            {
                totalWeight += Mathf.Max(0f, entry.DropWeight);
            }

            if (totalWeight <= 0f) return lootTable[0];

            float roll = UnityEngine.Random.Range(0f, totalWeight);
            float cumulative = 0f;

            foreach (LootDropEntry entry in lootTable)
            {
                cumulative += Mathf.Max(0f, entry.DropWeight);
                if (roll <= cumulative)
                {
                    return entry;
                }
            }

            return lootTable[lootTable.Count - 1];
        }

        private void SpawnLootItem(LootDropEntry entry)
        {
            Vector3 origin = dropOrigin != null ? dropOrigin.position : transform.position + Vector3.up * 0.5f;
            Vector2 circle = UnityEngine.Random.insideUnitCircle * dropSpreadRadius;
            Vector3 spawnPos = origin + new Vector3(circle.x, 0.25f, circle.y);

            GameObject spawned = null;
            if (entry.ItemPrefab != null)
            {
                spawned = Instantiate(entry.ItemPrefab, spawnPos, Quaternion.identity);
                if (spawned.TryGetComponent<Rigidbody>(out Rigidbody rb))
                {
                    Vector3 popDir = new Vector3(circle.x, 1.2f, circle.y).normalized;
                    rb.AddForce(popDir * dropLaunchForce, ForceMode.Impulse);
                }
            }

            OnLootSpawned?.Invoke(entry, spawned);
        }
    }
}
