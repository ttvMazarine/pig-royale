# Pig Royale

An open-source 3D multiplayer pig battle royale game built in Unity supporting 20-player solo, duo, and squad lobbies.

## Project Overview

**Pig Royale** combines classic battle royale survival with fast-paced platform-fighter knockback combat:
- **20-Player Lobbies:** Supports Solo (1), Duo (2), and Squad (4) team sizes.
- **Custom 3D Pig Fighters:** Stylized 3D pig character models with distinct ability kits.
- **Ability & Ultimate System:** Two active abilities (`Q` / `E`) with cooldown tracking plus a chargeable Ultimate ability.
- **Platform-Fighter Knockback Physics:** Damage increases a fighter's knockback percentage, scaling launch impulses on hit.
- **Interactive Loot Chests:** World-spawned chests that drop randomized weapons, gear, and consumables.
- **Lightweight P2P / Tunneled Networking:** Designed for low-overhead peer-to-peer or tunneled lobby hosting without dedicated servers.

## Architecture

Core C# scripts are organized under `Assets/Scripts/`:

```text
Assets/
└── Scripts/
    ├── Networking/
    │   └── LobbyManager.cs        # 20-player Solo/Duo/Squad lobbies, spawning, match states, P2P sync hooks
    ├── Combat/
    │   └── AbilitySystem.cs       # Q/E active ability cooldowns, Ultimate charge, and execution
    ├── Physics/
    │   └── KnockbackController.cs # Percentage-based knockback scaling and impulse physics
    └── World/
        └── LootChest.cs           # Interactive chest spawning, opening state, and randomized loot drops
```

## Controls

| Action | Input |
| :--- | :--- |
| Move | `W` `A` `S` `D` |
| Jump | `Space` |
| Basic Attack / Aim | `Left Click` / `Mouse` |
| Active Ability 1 | `Q` |
| Active Ability 2 | `E` |
| Ultimate Ability | `R` |
| Interact / Open Loot Chest | `F` |

## Unity Setup Instructions

1. **Requirements:** Install **Unity 2022.3 LTS** (or newer) via Unity Hub.
2. **Clone the Repository:**
   ```bash
   git clone https://github.com/ttvMazarine/pig-royale.git
   ```
3. **Open in Unity:** Launch Unity Hub, click **Add -> Add project from disk**, and select the cloned `pig-royale` folder.
4. **Scene Setup:**
   - Add a `LobbyManager` component to your lobby/match controller GameObject and assign spawn points and the pig player prefab.
   - Attach `AbilitySystem` and `KnockbackController` (with a `Rigidbody` or `CharacterController`) to your pig character prefab.
   - Place `LootChest` prefabs around your arena and populate their loot tables in the Inspector.
5. **Play & Test:** Press **Play** in the Unity Editor to test local spawning, abilities, knockback, and chest interactions, or connect your preferred P2P/tunneled transport to `LobbyManager` events.
