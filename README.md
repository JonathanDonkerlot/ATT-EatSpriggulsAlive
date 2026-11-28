# Raw & Wriggling

> *“Give it to us raw, and wriggling!”*

A **100% server-authoritative MelonLoader** VR mod for *A Township Tale* (Mono PCVR / dedicated server) — **zero client installation required**. Players on completely vanilla clients can grab **live Spriggulls** with one or **both VR hands**, toss them, or slowly chomp through them alive with replicated SFX, feather/crumb VFX, and progressive hunger restoration.

## Features
- **Server-Side Only (Zero Client Install Required):**
  - Runs purely on the server (`NetworkSceneManager.IsServer`), reading replicated VR hand poses/grips and streaming live kinematic squirming, `NetworkAnimator` wing-flailing, networked squawks, `ImpactDetector` feather bursts, and native `EdibleObject` bite crunch SFX & crumb particles to all vanilla clients.
  - Works equally on dedicated servers and local/hosted PCVR sessions.
- **Two-Handed & One-Handed Grabbing:**
  - Grab a live Spriggull with **both hands at once**, grab with **one hand** and seamlessly add your second hand to hold it steady with both palms, or configure `RequireTwoHandsToGrab` / `RequireTwoHandsToEat`.
  - Anti-backpack protection cancels accidental shoulder/backpack grabs on both local and remote vanilla-client hands holding a Spriggull.
- **Slow Multi-Bite Live Eating:**
  - Hold the squawking bird in your forward mouth zone to take **4 rhythmic bites** (configurable `BitesToEat` & `BiteIntervalSeconds`).
  - Each bite pulls the Spriggull closer, triggers a visible chomp recoil jolt, emits bite crunch SFX + mouth crumbs + Spriggull feather bursts, squawks on intermediate bites, and gradually restores Hunger before topping it to **100% full** and cleanly despawning the Spriggull on the final bite (no corpse or loot drops).
  - Pull away mid-eat to pause/abort, or release Grip to toss the surviving Spriggull with combined hand velocity (`0.5s` AI recovery delay).

## Installation
1. Ensure **MelonLoader** (`v0.7.x` Mono) is installed on your *A Township Tale* server (or local game folder for solo/hosted play).
2. Download `RawAndWriggling.dll` from [Releases](https://github.com/JonathanDonkerlot/ATT-EatSpriggulsAlive/releases).
3. Place `RawAndWriggling.dll` into `<ServerOrGameRoot>\Mods\`. Vanilla clients do **not** need to install anything.

## Key Configuration (`UserData/MelonPreferences.cfg` -> `[RawAndWriggling]`)
| Setting | Default | Description |
|---|---|---|
| `GrabRadius` | `0.45` | Max distance (m) from empty hand grip point to grab a live Spriggull |
| `MouthTriggerRadius` | `0.26` | Radius (m) around forward mouth zone to trigger biting |
| `RequireTwoHandsToGrab` | `false` | Require both hands gripping to grab a Spriggull |
| `RequireTwoHandsToEat` | `false` | Require holding with both hands to eat |
| `MaxHandSeparation` | `1.10` | Max distance (m) between hands for a two-handed hold |
| `BitesToEat` | `4` | Number of rhythmic bites to finish eating a live Spriggull |
| `BiteIntervalSeconds` | `0.65` | Time (s) between consecutive bites |
| `EatProgressResetGraceSeconds` | `1.50` | Grace time (s) after pulling away from mouth before bite progress resets |
| `IncrementalHungerRestore` | `true` | Restore hunger incrementally per bite before topping off on the final bite |
| `HungerRestoreAmount` | `1.0` | Total hunger bar fraction restored (`1.0` = 100% full) |
| `EnableVanillaClientEffectsProxy` | `true` | Broadcast native crunch SFX, crumb VFX, and feather bursts to unmodded clients |
| `EnableFlailAudioAndHaptics` | `true` | Enable squawk audio and controller haptic feedback |
| `RawPenaltyEnabled` | `false` | Optional minor raw-food poison & small non-lethal damage on final bite |

## Building from Source
See [ARCHITECTURE.md](ARCHITECTURE.md) for reverse-engineered ATT internals and Harmony patch targets:
```powershell
dotnet build RawAndWriggling.sln -c Release
dotnet test RawAndWriggling.sln -c Release --no-build
```
