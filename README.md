# Raw & Wriggling

> *“Give it to us raw, and wriggling!”*

A **MelonLoader** VR mod for *A Township Tale* (Mono PCVR) that lets you grab **live Spriggulls** right out of the air or off the ground, hold them squawking and flapping in your hand, toss them back down, or bring them straight to your mouth to eat them alive for a full hunger bar.

## Features
- **Live Spriggull Grabbing (Left or Right Hand):** Press and hold **Grip** with an empty VR hand near a live Spriggull to snatch it. Its AI, pathfinding, and beak attacks are cleanly suspended while its wings keep flapping and it squawks in your grip with subtle controller haptics.
- **Anti-Backpack Protection:** Blocks accidental backpack/shoulder slot grabbing on whichever hand is currently clutching a Spriggull.
- **Toss & Release:** Let go of **Grip** anytime to toss the live Spriggull using your real hand linear and angular velocity. Its AI safely recovers after a brief delay (`0.5s` default).
- **Eat Alive:** Bring a held live Spriggull into your forward mouth zone (with a forward-cone check so reaching behind your head never misfires):
  - Plays ATT's native `SoundEffect.Bite` crunch and a cut-off Spriggull squawk.
  - Emits native `ImpactDetector` feather effects and a burst of eating particles at your mouth.
  - Triggers a strong haptic bite pulse on your controller.
  - Restores your **Hunger** bar to **100% full** (configurable) via ATT's native `StatManager`.
  - Cleanly despawns the Spriggull via `NetworkEntity.SceneDestroy()` with no leftover corpse or loot drops.
- **Edge-Case Safe:** Handles external Spriggull death (drops normally with loot), two-player grab locking, player disconnects, and scene unloads without errors or leaks.

## Installation
1. Ensure **MelonLoader** (`v0.7.x` Mono) is installed in your *A Township Tale* directory.
2. Download `RawAndWriggling.dll` from the [Releases](https://github.com/JonathanDonkerlot/ATT-EatSpriggulsAlive/releases) page.
3. Place `RawAndWriggling.dll` into `<A Township Tale>\Mods\`.
4. Launch the game. Configuration options are created in `UserData/MelonPreferences.cfg` under `[RawAndWriggling]`.

## Configuration (`UserData/MelonPreferences.cfg`)
| Setting | Default | Description |
|---|---|---|
| `GrabRadius` | `0.45` | Max distance (m) from an empty hand grip point to grab a live Spriggull |
| `MouthTriggerRadius` | `0.24` | Radius (m) around the forward mouth zone that triggers eating |
| `HungerRestoreAmount` | `1.0` | Fraction of hunger restored (`1.0` = 100% full) |
| `EnableFlailAudioAndHaptics` | `true` | Toggle squawk audio & struggle haptics while held |
| `RawPenaltyEnabled` | `false` | Optional toggle for minor raw-food poison/nausea and small health damage |
| `AiRecoveryDelaySeconds` | `0.5` | Recovery delay (s) before AI resumes after releasing/throwing |

## Building from Source
See [ARCHITECTURE.md](ARCHITECTURE.md) for reverse-engineered ATT class/patch details and build instructions:
```powershell
dotnet build RawAndWriggling.sln -c Release
dotnet test RawAndWriggling.sln -c Release --no-build
```
