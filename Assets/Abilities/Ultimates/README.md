# Ultimate [Z] 3D Models

Drop real 3D models for the ultimates in this folder. Use the exact file names below.

- **Format:** `.glb` (preferred, with textures embedded) or `.fbx`.
- **Names:** all lowercase, underscores, no spaces.
- **Pattern:** `ult_<pig>_<part>.glb`.
- **Orientation:** Y is up, +Z is forward.
- **Pivot:** at the base center (where it touches the ground) unless noted otherwise.
- **Scale:** 1 unit = 1 meter. The game resizes ground rings, domes and walls to the ult's radius at runtime, so build those at the "unit" size given and they'll stretch to fit.

Only ult art goes here. Q and E power models (e.g. Agent 67's Golden Apple **missile**, the pumpkin bomb for Q, the force field) stay in `Assets/Abilities/`.

## How it works
- **Drop a file in, and it replaces the placeholder.** Each file swaps out only its own placeholder shape. Parts without a file keep the built-in placeholder, so you can add models one at a time.
- **In the Editor:** new files are picked up within about 5 seconds, even during Play mode.
- **In builds:** files here are copied into `StreamingAssets/Abilities/Ultimates` automatically when you publish an Instant Patch or build. Friends get them through the live updater.
- **Load failures:** if a file fails to load, the game logs a warning and keeps the placeholder.
- **Colliders:** colliders, cameras and lights inside the model are stripped automatically.

## Classic Shaded Pig: Angry Pig
| File | What it is | Notes |
|---|---|---|
| *(already done)* `Assets/Abilities/angry pig.fbx` | The Angry Pig transformation | Already used by the game |

## Agent 67 Pig: Satellite Strike
| File | What it is | Notes |
|---|---|---|
| `ult_67_aim_marker.glb` | Crosshair ring that follows your aim | Flat on the ground, built at **1m radius** |
| `ult_67_warning_circle.glb` | Red danger circle shown for 2s before impact | Flat, **1m radius** (scaled to 6m) |
| `ult_67_laser_beam.glb` | The orbital laser column | Pivot at the **bottom** of the beam, about 80m tall, **1m radius** |
| `ult_67_impact.glb` | Scorch mark / crater left on the ground | Flat, **1m radius** |
| `ult_67_satellite.glb` *(optional)* | Satellite in the sky that fires the laser | Pivot at center; would hover above the target |

## Celestial Angel Pig: Heaven's Halo
| File | What it is | Notes |
|---|---|---|
| `ult_angel_halo_ring.glb` | Golden ground ring with light pillars | Flat, **1m radius** (scaled to 10m); pillars about 5m tall |

## Deep Sea Aqua Pig: Tsunami
| File | What it is | Notes |
|---|---|---|
| `ult_aqua_windup.glb` | Water swirling up around Aqua during the wind-up | About 2m wide, 2m tall (grows taller with the wave height) |
| `ult_aqua_wave.glb` | The travelling wave | Pivot at **base center of the front edge**, wave curls toward **+Z**, built **1m wide x 1.6m tall** (stretched to 25m wide and to the wave height, 4.5m by default) |

## Big Boss Pig: Untouchable
| File | What it is | Notes |
|---|---|---|
| `ult_boss_armor.glb` | Gold armor shell / glow around the Boss | Wraps a pig about 2.6m tall, pivot at the feet |
| `ult_boss_aura_ring.glb` | Ground ring showing the 8m squad aura | Flat, **1m radius** |

## Hotrod Car Pig: Demolition Derby
| File | What it is | Notes |
|---|---|---|
| `ult_hotrod_ram_kit.glb` | Spiked ram bumper + exhaust flames attached to the car | Pivot at the car's center on the ground; bumper at about +1.5m Z |
| `ult_hotrod_fire.glb` | One piece of the burning fire trail | Flat patch, **1m radius** (scaled to 1.6m) |

## Holiday Blizzard Pig: Whiteout
| File | What it is | Notes |
|---|---|---|
| `ult_holiday_snow_dome.glb` | The snow dome | Pivot at **center of the base**, half-sphere, **1m radius** (scaled to 10m), should be see-through |
| `ult_holiday_ice_block.glb` | Ice block around a frozen enemy | Encloses a pig about 2.2m tall, pivot at the feet |
| `ult_holiday_snowflake.glb` | A single falling snowflake | Small (about 0.15m) |

## Sheriff Cowboy Pig: Showdown
| File | What it is | Notes |
|---|---|---|
| `ult_cowboy_ring.glb` | Duel arena ring (fence posts + rope) | Pivot at center, **1m radius** (scaled from 14m down to 6m), about 3m tall |
| `ult_cowboy_lasso_rope.glb` | Rope stretched between the Sheriff and the target | Pivot at **one end**, **1m long along +Y** (stretched to the distance) |

## Spooky Pumpkin Pig: Jack-o'-Barrage
| File | What it is | Notes |
|---|---|---|
| `ult_pumpkin_barrage_bomb.glb` | Glowing bouncing pumpkin bomb | Pivot at center, about 1m across (different from the Q pumpkin bomb) |
