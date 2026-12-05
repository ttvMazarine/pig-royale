# Pig Royale

Pig Royale is a 3D battle royale game built in Unity. Pig fighters use abilities, weapons, and knockback in solo, duo, and squad matches. The project includes a local training mode and multiplayer over LAN or Unity Relay.

## Run locally

1. Install Unity **6000.6.5f1** using Unity Hub.
2. Clone the repository with `git clone https://github.com/ttvMazarine/pig-royale.git`.
3. In Unity Hub, choose **Add project from disk** and select the cloned `pig-royale` folder. Let Unity import the assets and resolve packages.
4. Open `Assets/Scenes/SampleScene.unity` and press **Play**. The game initializes its menu automatically. Choose **Training** to try the controls offline.

## Multiplayer and builds

- For LAN, open **Multiplayer** and choose **Host Local Wi-Fi / LAN Server** or **Join LAN IP**. For Unity Relay, link the checkout to a Unity Cloud project with Relay and Authentication enabled. Everyone in a Relay match should use builds linked to the same project and environment.
- Install the Unity Hub build support module for your target where needed. Use the **Pig Royale** menu for Windows, macOS, and Android builds. The Android build command generates the streaming asset manifest for the APK.

## Project layout

- `Assets/` contains the scene, game scripts, and art. `MainMenu.cs`, `PigGame.cs`, and `multiplayer.cs` are the main entry points. The original repository examples live in `Assets/Scripts/`.
- `Packages/` records the Unity package dependencies and lockfile. `ProjectSettings/` records the editor version and game settings.
- [Third-party credits](THIRD_PARTY_NOTICES.md) covers the bundled display font and models with attribution details.
