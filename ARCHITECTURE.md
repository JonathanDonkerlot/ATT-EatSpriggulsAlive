# Architecture — "Raw & Wriggling" (ATT Live Spriggull Grabbing & Eating Mod)

This document records the reverse-engineered *A Township Tale* (ATT) runtime architecture and explains how **Raw & Wriggling** integrates with ATT's creature AI, VR hand input, eating/particle/audio pipelines, stat system, and networked entity lifecycle.

---

## 1. Phase 1 Discovery Findings (`Root.Township.dll` & Runtime)

### 1.1 Modding Runtime & Build Target
- **Game Engine:** Unity `2020.3.23f1` (`MonoBleedingEdge` x64, Game Version `main-1.7.2.1.42203`).
- **Mod Loader:** `MelonLoader v0.7.3 Open-Beta` (`MelonLoader/net35/MelonLoader.dll`, `0Harmony.dll`).
- **Mod Target Framework:** `net472` (`RawAndWriggling.csproj`), referencing game assemblies from `A Township Tale_Data/Managed/` with `<Private>false</Private>`. Pure logic lives in `RawAndWriggling.Core` (`netstandard2.0`) and is compiled directly into `RawAndWriggling.dll` so the mod distributes as a single standalone `.dll`.

### 1.2 Spriggull Entity & AI System
Inspected in `Root.Township.dll`:
- **`Alta.Intelligence.Spriggull`** (inherits `Alta.Intelligence.Agent<Spriggull>` -> `Alta.Intelligence.Agent` -> `Alta.Intelligence.Target`):
  - Exposes `Body` (`Transform`), `BeginFlail(float strength)`, and private field `beak` (`Alta.Impact.FixedImpactor`).
  - `Agent` exposes `IsEnabled`, `CancelCurrentAction()`, `NetworkAnimator`, `Walker`, `Director`, and `Rigidbody`.
  - **Crucial Harmony Discovery:** `Agent.ChangeAction()` is **`abstract`** (`HasBody == false`). Patching `Agent.ChangeAction` raises `BadImageFormatException: Method has no body`. Instead, `Agent` implements `ILinkedAgent` via concrete explicit methods:
    - `Alta.Intelligence.ILinkedAgent.CheckChange` (`HasBody == true`, returns `bool`)
    - `Alta.Intelligence.ILinkedAgent.UpdateAgent` (`HasBody == true`, returns `void`)
- **`Alta.Intelligence.SpriggullFlail`:** `MonoBehaviour` handling `OnCollisionEnter` flail triggers.
- **`Alta.Pathfinding.Walker` / `Navigator` / `Director`:** Movement and steering controllers (`Walker.FixedUpdate`, `Walker.StopNormalizedMove()`, `Walker.ClearBlocked()`, `Navigator.Stop()`, `Navigator.ResetPosition()`, `Director.Stop()`).
- **Flail Animation:** `Spriggull.Killed` sets `Agent.NetworkAnimator.GetBool("IsFlailing").Value = true`. While carried, we enable `IsFlailing` and boost `Animator.speed = 1.65f` so the bird visibly flaps/struggles.
- **`Alta.Networking.NetworkRigidbody`:** Replicates physics state via `ClientUpdate()` and `ApplySerializedValues(bool)`.

### 1.3 VR Hand, Grip Input & Dock Protection
- **`PlayerController` / `Alta.Character.PlayerCharacter`:**
  - Exposes `Current`, `IsLocalPlayer`, `IsAlive`, `IsDowned`, `IsSpirit`, `LeftController`, `RightController`, `Head`, `Health`, `NetworkPlayer`.
  - Server player enumeration via `Player.AllPlayers` (`HashSet<IPlayer>`) and `Player.OnPlayerRemoved`.
- **`Controller` & `Interactor`:**
  - Anchor point: `controller.GripPoint ?? controller.transform`.
  - Empty hand verification: `!controller.Interactor.IsInteracting && controller.Interactor.InteractingWith == null` and `!controller.TryGetHeldPickup(out Pickup p) || p == null`.
  - Local VR grip: `controller.PlayerInput.RawInput.Grab.State` or `RawInput.GrabAxis >= 0.70f` (with `UnityEngine.XR.InputDevices.GetDeviceAtXRNode` fallback).
  - Server-side remote VR grip: `HandGestureController` private fields `gripAxis`, `isFreeGestureMode`, `skeletonInput` accessed via `HarmonyLib.AccessTools.FieldRefAccess`.
  - Haptics: `Controller.TriggerHaptic(float strength, float duration, float frequency)`.
  - **Anti-Backpack / Shoulder Unequip Protection:** Harmony prefixes on `Interactor.CheckHold(PlayerInput)` and `Interactor.StartInteract(Interactable, bool, bool, bool)` reject interactions for any `Interactor` belonging to a hand currently holding a live Spriggull.

### 1.4 Native Eating, Audio, Particles & Hunger System
- **`Eater` & `EdibleObject`:**
  - `Eater` lives on the player head/mouth collider and listens for `EdibleObject` triggers.
  - `EdibleObject.BiteEffects()` plays `SoundEffect.Bite` (`19`) at `transform.position` via `AudioManager.Instance.PlaySoundEffectAt(...)`.
  - `EdibleObject.StartEating` destroys finished food cleanly on the server via `Entity.SceneDestroy()` (NOT `HealthObject.Die()`).
- **`AudioManager` & `SoundEffect`:**
  - `SoundEffect.Bite` (`19`) — native eating/crunching sound.
  - `SoundEffect.SpriggullFlail` (`843`) & `SoundEffect.SpriggullAlert` (`844`) — native Spriggull squawks.
  - `PlaySoundEffectOnObject` / `PlaySoundEffectAt` output an `AudioControl` handle with `.Stop()`, allowing an authentic cut-off squawk (`0.16s` duration) when bitten.
- **Particles:**
  - `ImpactDetector.Settings.PlayEffects(ImpactHit, 1.0f)` triggers the Spriggull prefab's native feather/impact burst without dealing damage.
  - Supplemented with a short-lived procedural `ParticleSystem` burst (`RawAndWriggling_EatBurst`) at the mouth position, auto-destroyed after `1.5s`. All audio and VFX calls are guarded by `!ApplicationManager.IsHeadless`.
- **`Alta.StatSystem.StatManager` & `HungerStat`:**
  - `PlayerController.Health.StatManager.GetStat("Hunger", out Stat hungerStat)` retrieves the live hunger stat (case-insensitive lookup).
  - `HungerStat` counts **down** from `Maximum` toward `0` (`base -= ServerConfig.Settings.HungerTick`).
  - Restoring hunger sets `hungerStat.Base = Clamp(hungerStat.Base + (hungerStat.Maximum - hungerStat.Minimum) * HungerRestoreAmount, hungerStat.Minimum, hungerStat.Maximum)` and calls `hungerStat.ForceServerUpdate()` on `NetworkSceneManager.IsServer`.
- **Optional Raw Penalty (`EffectHandler`):**
  - `HealthObject.EffectHandler.PoisonOverTime(float strength)` applies ATT's native poison/nausea effect over time, optionally paired with a small non-lethal `HealthObject.ReceiveDamage(..., new DamageData(DamageSource.Poison))`.

### 1.5 Networking & Despawn Authority
- **`NetworkSceneManager.IsServer`** governs authoritative AI suppression (`Agent.IsEnabled`, `Walker`, `Navigator`), stat updates (`Stat.ForceServerUpdate()`), raw poison/damage, and entity lifecycle.
- **`NetworkEntity.SceneDestroy()`** invokes `SpawnManager.Destroy(entity, false)` on the server, despawning the eaten Spriggull across the network **without** invoking `HealthObject.OnKilled()` and **without** spawning meat/feather loot drops.

---

## 2. Mod Runtime Architecture

### 2.1 Capture & Eating State Machine (`HandHoldStateMachine` + `HeldSpriggullSession`)
Each player (`PlayerEatHandler`) manages independent **Left** and **Right** hand slots:
1. **`Idle` -> `Held`:**
   - Triggered on a rising-edge **Grip** press when the hand is empty (`VrHandInputReader.IsHandEmpty`) and a live (`Health > 0`), non-pickup Spriggull is within `GrabRadius`.
   - `SpriggullOwnershipRegistry.TryAcquire(entityId, playerId)` atomically locks the Spriggull to the first grabber (resolving two-player grab contention cleanly).
   - `HeldSpriggullSession` snapshots and suppresses `Agent`, `Walker`, `Navigator`, `Director`, `SpriggullFlail`, `beak`, all Spriggull `Collider`s, and `NetworkRigidbody` (client-side), pins the `Rigidbody` as kinematic, enables `IsFlailing` animation, and drives wriggle/squawk/haptic feedback.
   - Instead of calling `transform.SetParent(...)` on a `NetworkEntity` (which can interfere with ATT's `ChunkingParent` and `ParentChanged` replication), the held pose is pinned in `Update`, `FixedUpdate`, and `LateUpdate` relative to `handAnchor.TransformPoint(localOffset)` and `handAnchor.rotation`.
2. **`Held` -> `Recovering` -> `Idle` (Release / Throw):**
   - Triggered when Grip is released outside the mouth zone.
   - `HandMotionBuffer` computes clamped linear (`<= 18 m/s`) and angular (`<= 20 rad/s`) release velocities from a rolling 140 ms sample window.
   - Colliders and gravity are restored immediately, while `Physics.IgnoreCollision` temporarily isolates the bird from the throwing player's colliders so fast throws never collide with the thrower's hand/torso.
   - `RecoveringSpriggullTracker` waits `AiRecoveryDelaySeconds` (default `0.5s`) before clearing collider ignores and re-enabling `Walker`, `Navigator`, `Director`, `SpriggullFlail`, `beak`, and `Agent.IsEnabled`.
3. **`Held` -> `Consumed` -> `Idle` (Eat Alive):**
   - `MouthZoneEvaluator` checks both:
     1. A forward-cone dot check (`Dot(dirFromHeadToBird, headForward) >= 0.25`) so reaching behind the head toward shoulder/backpack slots never triggers eating.
     2. Distance `<= MouthTriggerRadius` to the native `Eater` transform (if present) or forward-offset mouth point (`Head.position + Head.forward * 0.14 - Head.up * 0.08`).
   - Triggers `SoundEffect.Bite`, a `0.16s` cut-off `SoundEffect.SpriggullAlert` squawk, native `ImpactDetector` feather effects + mouth particle burst, strong haptic pulse, authoritative `Hunger` restoration, optional raw penalty, and clean `NetworkEntity.SceneDestroy()`.

### 2.2 Harmony Patches (`HarmonyPatches.cs`)
All 12 patches are applied explicitly in `HarmonyPatches.Apply` (avoiding duplicate MelonLoader auto-patching):

| Target Type | Method | Patch | Purpose |
|---|---|---|---|
| `Alta.Networking.NetworkRigidbody` | `ClientUpdate()` | Prefix | Prevent server position overwrites on held Spriggull |
| `Alta.Networking.NetworkRigidbody` | `ApplySerializedValues(bool)` | Prefix | Prevent serialized snap-back while held |
| `Alta.Pathfinding.Walker` | `FixedUpdate()` | Prefix | Suppress locomotion forces while held/recovering |
| `Alta.Intelligence.Agent` | `Alta.Intelligence.ILinkedAgent.CheckChange()` | Prefix | Suppress AI action selection while held/recovering |
| `Alta.Intelligence.Agent` | `Alta.Intelligence.ILinkedAgent.UpdateAgent()` | Prefix | Suppress active AI tick while held/recovering |
| `Alta.Intelligence.Spriggull` | `BeginFlail(float)` | Prefix | Prevent re-triggering ground flail action while held/recovering |
| `Interactor` | `CheckHold(PlayerInput)` | Prefix | Block backpack/shoulder unequipping on hand holding a Spriggull |
| `Interactor` | `StartInteract(Interactable, bool, bool, bool)` | Prefix | Block forced interactions on hand holding a Spriggull |
| `HealthObject` | `OnKilled()` | Postfix | Release grip immediately if bird dies externally (allows normal loot) |
| `Alta.Networking.NetworkEntity` | `OnDestroyedByScene(bool)` | Prefix | Clean up held/recovering state on despawn |
| `Alta.Networking.NetworkEntity` | `OnDestroy()` | Prefix | Clean up held/recovering state on Unity destroy |
| `PooledObject` | `OnReleased()` | Prefix | Clean up held/recovering state on pool recycle |

---

## 3. Configuration (`UserData/MelonPreferences.cfg` -> `[RawAndWriggling]`)

| Key | Default | Description |
|---|---|---|
| `GrabRadius` | `0.45` | Max distance (m) from empty VR hand grip point to grab a live Spriggull |
| `MouthTriggerRadius` | `0.24` | Radius (m) around forward mouth zone to trigger eating |
| `HungerRestoreAmount` | `1.0` | Fraction of hunger bar restored (`1.0` = 100% full) |
| `EnableFlailAudioAndHaptics` | `true` | Toggle squawk audio and controller struggle haptics while holding |
| `RawPenaltyEnabled` | `false` | Optional raw-food penalty (minor `PoisonOverTime` + small non-lethal damage) |
| `AiRecoveryDelaySeconds` | `0.5` | Delay (s) before AI resumes after releasing/throwing |
| `ThrowVelocityMultiplier` | `1.15` | Multiplier for hand throw velocity on release |
| `HoldOffsetX` / `Y` / `Z` | `0.0` / `-0.08` / `0.08` | Local hand hold offsets (m) |
| `MouthForwardOffset` / `VerticalOffset` | `0.14` / `-0.08` | Forward/vertical mouth offsets from `Head` transform (m) |
| `RawPenaltyPoisonStrength` / `Damage` | `0.40` / `0.10` | Penalty tuning when `RawPenaltyEnabled = true` |
| `EnableDebugLogging` | `false` | Verbose MelonLoader log output |

---

## 4. Building & Testing
```powershell
dotnet build RawAndWriggling.sln -c Release
dotnet test RawAndWriggling.sln -c Release --no-build
```
The compiled `RawAndWriggling.dll` at `RawAndWriggling/bin/Release/net472/RawAndWriggling.dll` is self-contained (zero external mod dependencies) and installs directly into `<GameRoot>/Mods/RawAndWriggling.dll`.
