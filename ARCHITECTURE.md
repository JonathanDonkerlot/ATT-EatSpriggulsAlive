# Architecture — "Raw & Wriggling" v1.1.0 (Server-Authoritative Live Spriggull Grabbing & Eating Mod)

This document records the reverse-engineered *A Township Tale* (ATT) runtime architecture and explains how **Raw & Wriggling v1.1.0** runs **100% server-side** (zero client mod install required) while delivering two-handed grabbing, slow multi-bite eating, and authentic SFX/VFX to all vanilla clients.

---

## 1. Phase 1 Discovery Findings (`Root.Township.dll` & Runtime)

### 1.1 Modding Runtime & Build Target
- **Game Engine:** Unity `2020.3.23f1` (`MonoBleedingEdge` x64, Game Version `main-1.7.2.1.42203`).
- **Mod Loader:** `MelonLoader v0.7.3 Open-Beta` (`MelonLoader/net35/MelonLoader.dll`, `0Harmony.dll`).
- **Mod Target Framework:** `net472` (`RawAndWriggling.csproj`), referencing game assemblies from `A Township Tale_Data/Managed/` with `<Private>false</Private>`. Pure logic lives in `RawAndWriggling.Core` (`netstandard2.0`) and is compiled directly into `RawAndWriggling.dll` as a single standalone `.dll`.

### 1.2 Server-Side Only Authority Model (Zero Client Install Needed)
- `RawAndWrigglingManager` operates strictly when `NetworkSceneManager.IsServer == true` (covering both dedicated headless servers and local singleplayer/hosted servers, while remaining inactive on remote clients).
- **Kinematic Carry Sync (`NetworkRigidbody.PrepareForWrite`):**
  - Vanilla `NetworkRigidbody.PrepareForWrite(bool isWriteFull)` stops streaming updates when `Topic.isKinematic == true` because Unity reports `Topic.IsSleeping() == true`.
  - A Harmony Postfix forces `__result = true` for held Spriggulls on the server so `NetworkRigidbody.Serialize` streams `syncKinematic = true` plus live wriggle/bite position & rotation to **every vanilla client**.
- **Remote VR Grip Input (`HandGestureController`):**
  - Vanilla clients continuously stream `gripAxis`, `isFreeGestureMode`, and `skeletonInput[0..4]` to the server; `LeftController.GripPoint`, `RightController.GripPoint`, `Head`, and `Eater` exist in world space on the server.
- **Remote Backpack / Shoulder Unequip Protection (`Interactor.SyncStart` / `SyncStartGrabPoint`):**
  - Harmony Postfixes on `Interactor.SyncStart` and `Interactor.SyncStartGrabPoint` check if an incoming grab belongs to a hand currently clutching a Spriggull and immediately invoke `StopInteract(isFromServer: true, isForced: true)` so vanilla clients cancel accidental shoulder/backpack grabs cleanly.

### 1.3 Spriggull Entity & AI System
- **`Alta.Intelligence.Spriggull`** (`Agent<Spriggull>` -> `Agent` -> `Target`):
  - Exposes `Body`, `BeginFlail(float)`, private `beak` (`FixedImpactor`), `IsEnabled`, `CancelCurrentAction()`, `NetworkAnimator`, `Walker`, `Director`, and `Rigidbody`.
  - **Harmony Constraint:** `Agent.ChangeAction()` is **`abstract`** (`HasBody == false`). Harmony patches target concrete explicit `ILinkedAgent` methods on `Agent`: `Alta.Intelligence.ILinkedAgent.CheckChange` and `Alta.Intelligence.ILinkedAgent.UpdateAgent`.
- **Flail Animation:** `Agent.NetworkAnimator.GetBool("IsFlailing").Value = true` replicates wing-flailing across all vanilla clients.

---

## 2. Two-Handed Grabbing & Slow Multi-Bite Eating Pipeline

### 2.1 Unified 1-Hand & 2-Hand Hold State Machine (`PlayerEatHandler` + `HeldSpriggullSession`)
- **Immediate Two-Handed Grab:** Pressing Grip with both empty hands within `GrabRadius` and `MaxHandSeparation` (`1.10m`) grabs the Spriggull with both hands.
- **Seamless 1-to-2-Hand Upgrade:** Grabbing with one hand and bringing the second empty gripping hand near the Spriggull upgrades the session to two-handed (unless `RequireTwoHandsToGrab = true`). Releasing one hand downgrades smoothly to 1-hand; releasing all holding hands throws the bird using combined `HandMotionBuffer` linear & angular velocity and schedules `RecoveringSpriggullTracker` (`0.5s` default AI recovery).
- **Pose & Chomp Recoil:** Two-handed carry centers the Spriggull at the hand midpoint facing across the player's gaze; during slow eating, the bird pulls progressively closer toward the mouth (`biteProgress01`) and recoils cleanly on every bite (`chompRecoil01`), all replicated via `NetworkRigidbody`.

### 2.2 Slow Multi-Bite Eating (`SlowEatTracker`)
- `MouthZoneEvaluator` checks both forward-cone alignment (`Dot(fromHeadToBird, headForward) >= 0.25`) and distance (`<= MouthTriggerRadius`) to `Eater` / forward `Head` offset so reaching behind the head never triggers eating.
- While in the mouth zone, `SlowEatTracker` executes `BitesToEat` bites (`4` default) at `BiteIntervalSeconds` (`0.65s`, quick `0.18s` initial bite).
- Pulling away pauses progress for `EatProgressResetGraceSeconds` (`1.50s`) before resetting; releasing Grip mid-eat throws the surviving Spriggull safely.
- **Incremental Hunger:** Intermediate bites call `HungerCalculator.ComputeIntermediateBiteBase` (capped at `Maximum - 0.05f` when below max so vanilla `ConsumptionManager.CanConsumeEdible` keeps accepting bite proxies), and the final bite restores hunger to `Maximum` (or configured `HungerRestoreAmount`), optionally applies `RawPenaltyEnabled` (`EffectHandler.PoisonOverTime` + minor `DamageSource.Poison`), and despawns the bird cleanly via `NetworkEntity.SceneDestroy()` (zero corpse/loot drops).

### 2.3 4-Layer Server-Side Vanilla-Client SFX & VFX (`ServerEffectsDispatcher`)
1. **Bite Crunch SFX + Eating Crumb Particles:** Spawns a `0.03x` scaled, `SaveMode.Ignore`, kinematic vanilla `EdibleObject` proxy at the mouth via `SpawnHelper.Spawn(...)` for `0.24s` (registered in `RawAndWrigglingManager` and blocked on headless servers via `EdibleObject.StartEat` prefix). Vanilla clients' `Eater.OnTriggerEnter` triggers native `SoundEffect.Bite` (`19`) and `biteEffects.BiteEffect` crumbs at the mouth before `SceneDestroy()` removes the proxy prior to completion.
2. **Spriggull Feather Burst VFX:** Broadcasts zero-damage `ImpactDetector.ImpactSyncArguments` via `ImpactDetectorCentral.SendArguments` / `ImpactDetector.syncImpact.SendToChunks` so vanilla clients invoke `ImpactDetector.Settings.PlayEffects` and burst feathers at the mouth on every bite.
3. **Networked Squawks:** Invokes `Agent.FireChannelEvent` on networked `HookEventChannel`s while held and on intermediate bites, cutting off on final-bite `SceneDestroy()`.
4. **Listen-Server Local Polish:** When `!ApplicationManager.IsHeadless`, adds escalating controller haptics (`0.55` bite / `0.95` final gulp), `EatingAndSquawkFeedback` cut-off squawk/crunch fallback, and local particle bursts.

---

## 3. Harmony Patches (`HarmonyPatches.cs`, 16/16 Concrete Targets)

| Target Type | Method | Patch | Purpose |
|---|---|---|---|
| `Alta.Networking.NetworkRigidbody` | `PrepareForWrite(bool)` | Postfix | Force kinematic held-pose replication to all vanilla clients |
| `Alta.Networking.NetworkRigidbody` | `ClientUpdate()` | Prefix | Prevent client sync overwrites while held |
| `Alta.Networking.NetworkRigidbody` | `ApplySerializedValues(bool)` | Prefix | Prevent serialized snap-back while held |
| `Alta.Pathfinding.Walker` | `FixedUpdate()` | Prefix | Suppress locomotion forces while held/recovering |
| `Alta.Intelligence.Agent` | `Alta.Intelligence.ILinkedAgent.CheckChange()` | Prefix | Suppress AI action selection while held/recovering |
| `Alta.Intelligence.Agent` | `Alta.Intelligence.ILinkedAgent.UpdateAgent()` | Prefix | Suppress active AI tick while held/recovering |
| `Alta.Intelligence.Spriggull` | `BeginFlail(float)` | Prefix | Prevent ground flail overrides while held/recovering |
| `Interactor` | `CheckHold(PlayerInput)` | Prefix | Block local shoulder/backpack grabs on holding hand |
| `Interactor` | `StartInteract(Interactable, bool, bool, bool)` | Prefix | Block local forced grabs on holding hand |
| `Interactor` | `SyncStart(IPlayer, Stream, InteractArguments)` | Postfix | Cancel remote vanilla-client grabs on holding hand |
| `Interactor` | `SyncStartGrabPoint(IPlayer, Stream, GrabPointArguments)` | Postfix | Cancel remote vanilla-client grab-point grabs on holding hand |
| `EdibleObject` | `StartEat(ConsumptionManager, Transform)` | Prefix | Prevent headless server self-eating of VFX bite proxies |
| `HealthObject` | `OnKilled()` | Postfix | Release grip immediately on external death (normal loot) |
| `Alta.Networking.NetworkEntity` | `OnDestroyedByScene(bool)` | Prefix | Clean up held/recovering/proxy state on despawn |
| `Alta.Networking.NetworkEntity` | `OnDestroy()` | Prefix | Clean up held/recovering/proxy state on Unity destroy |
| `PooledObject` | `OnReleased()` | Prefix | Clean up state on pool recycle |

---

## 4. Building & Testing
```powershell
dotnet build RawAndWriggling.sln -c Release
dotnet test RawAndWriggling.sln -c Release --no-build
```
The compiled `RawAndWriggling.dll` at `RawAndWriggling/bin/Release/net472/RawAndWriggling.dll` is self-contained and installs into `<ServerOrGameRoot>/Mods/RawAndWriggling.dll`.
