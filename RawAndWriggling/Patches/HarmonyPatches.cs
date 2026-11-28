using System;
using System.Reflection;
using Alta.Global;
using Alta.Intelligence;
using Alta.Networking;
using Alta.Networking.Scripts.Player;
using Alta.Pathfinding;
using Alta.Serialization;
using HarmonyLib;
using MelonLoader;
using RawAndWriggling.Runtime;
using UnityEngine;

namespace RawAndWriggling.Patches
{
    /// <summary>
    /// Explicit Harmony patches verified against Root.Township.dll:
    /// - Forces NetworkRigidbody.PrepareForWrite to stream live kinematic held poses to vanilla clients.
    /// - Blocks Spriggull AI, pathfinding, flail, and NetworkRigidbody overwrites while held/recovering.
    /// - Blocks local and remote Interactor grabs (e.g. shoulder/backpack slots) while a hand holds a Spriggull.
    /// - Prevents headless server self-eating of transient vanilla VFX bite proxies.
    /// - Hooks entity death, scene destruction, and pool release for leak-free cleanup.
    /// </summary>
    internal static class HarmonyPatches
    {
        public static void Apply(HarmonyLib.Harmony harmony, MelonLogger.Instance log)
        {
            if (harmony == null)
                return;

            int applied = 0;

            applied += PatchMethod(
                harmony, log,
                typeof(NetworkRigidbody), nameof(NetworkRigidbody.PrepareForWrite), new[] { typeof(bool) },
                postfix: nameof(NetworkRigidbodyPrepareForWritePostfix));

            applied += PatchMethod(
                harmony, log,
                typeof(NetworkRigidbody), "ClientUpdate", Type.EmptyTypes,
                prefix: nameof(NetworkRigidbodyClientUpdatePrefix));

            applied += PatchMethod(
                harmony, log,
                typeof(NetworkRigidbody), "ApplySerializedValues", new[] { typeof(bool) },
                prefix: nameof(NetworkRigidbodyApplySerializedValuesPrefix));

            applied += PatchMethod(
                harmony, log,
                typeof(Walker), "FixedUpdate", Type.EmptyTypes,
                prefix: nameof(WalkerFixedUpdatePrefix));

            applied += PatchMethod(
                harmony, log,
                typeof(Agent), "Alta.Intelligence.ILinkedAgent.CheckChange", Type.EmptyTypes,
                prefix: nameof(AgentCheckChangePrefix));

            applied += PatchMethod(
                harmony, log,
                typeof(Agent), "Alta.Intelligence.ILinkedAgent.UpdateAgent", Type.EmptyTypes,
                prefix: nameof(AgentUpdateAgentPrefix));

            applied += PatchMethod(
                harmony, log,
                typeof(Spriggull), nameof(Spriggull.BeginFlail), new[] { typeof(float) },
                prefix: nameof(SpriggullBeginFlailPrefix));

            applied += PatchMethod(
                harmony, log,
                typeof(Interactor), nameof(Interactor.CheckHold), new[] { typeof(PlayerInput) },
                prefix: nameof(InteractorCheckHoldPrefix));

            applied += PatchMethod(
                harmony, log,
                typeof(Interactor), nameof(Interactor.StartInteract),
                new[] { typeof(Interactable), typeof(bool), typeof(bool), typeof(bool) },
                prefix: nameof(InteractorStartInteractPrefix));

            applied += PatchMethod(
                harmony, log,
                typeof(Interactor), "SyncStart",
                new[] { typeof(IPlayer), typeof(Stream), typeof(InteractArguments) },
                postfix: nameof(InteractorSyncStartPostfix));

            applied += PatchMethod(
                harmony, log,
                typeof(Interactor), "SyncStartGrabPoint",
                new[] { typeof(IPlayer), typeof(Stream), typeof(GrabPointArguments) },
                postfix: nameof(InteractorSyncStartPostfix));

            applied += PatchMethod(
                harmony, log,
                typeof(EdibleObject), nameof(EdibleObject.StartEat),
                new[] { typeof(ConsumptionManager), typeof(Transform) },
                prefix: nameof(EdibleObjectStartEatPrefix));

            applied += PatchMethod(
                harmony, log,
                typeof(HealthObject), nameof(HealthObject.OnKilled), Type.EmptyTypes,
                postfix: nameof(HealthObjectOnKilledPostfix));

            applied += PatchMethod(
                harmony, log,
                typeof(NetworkEntity), nameof(NetworkEntity.OnDestroyedByScene), new[] { typeof(bool) },
                prefix: nameof(NetworkEntityOnDestroyedByScenePrefix));

            applied += PatchMethod(
                harmony, log,
                typeof(NetworkEntity), "OnDestroy", Type.EmptyTypes,
                prefix: nameof(NetworkEntityOnDestroyPrefix));

            applied += PatchMethod(
                harmony, log,
                typeof(PooledObject), "OnReleased", Type.EmptyTypes,
                prefix: nameof(PooledObjectOnReleasedPrefix));

            log?.Msg($"[RawAndWriggling] Applied {applied}/16 Harmony patches.");
        }

        private static int PatchMethod(
            HarmonyLib.Harmony harmony,
            MelonLogger.Instance log,
            Type targetType,
            string methodName,
            Type[] paramTypes,
            string prefix = null,
            string postfix = null)
        {
            try
            {
                MethodInfo target = AccessTools.Method(targetType, methodName, paramTypes);
                if (target == null)
                {
                    log?.Warning($"[RawAndWriggling] Patch target not found: {targetType.FullName}.{methodName}");
                    return 0;
                }

                HarmonyMethod pre = prefix != null
                    ? new HarmonyMethod(typeof(HarmonyPatches), prefix)
                    : null;
                HarmonyMethod post = postfix != null
                    ? new HarmonyMethod(typeof(HarmonyPatches), postfix)
                    : null;

                harmony.Patch(target, prefix: pre, postfix: post);
                return 1;
            }
            catch (Exception ex)
            {
                log?.Error($"[RawAndWriggling] Failed patching {targetType.FullName}.{methodName}: {ex}");
                return 0;
            }
        }

        private static void NetworkRigidbodyPrepareForWritePostfix(
            NetworkRigidbody __instance,
            bool isWriteFull,
            ref bool __result)
        {
            try
            {
                if (!__result &&
                    !isWriteFull &&
                    NetworkSceneManager.IsServer &&
                    RawAndWrigglingManager.Instance != null &&
                    RawAndWrigglingManager.Instance.IsComponentEntityHeld(__instance))
                {
                    __result = true;
                }
            }
            catch
            {
                // Leave original result untouched on error.
            }
        }

        private static bool NetworkRigidbodyClientUpdatePrefix(NetworkRigidbody __instance)
        {
            try
            {
                return RawAndWrigglingManager.Instance == null ||
                       !RawAndWrigglingManager.Instance.IsComponentEntityHeld(__instance);
            }
            catch
            {
                return true;
            }
        }

        private static bool NetworkRigidbodyApplySerializedValuesPrefix(NetworkRigidbody __instance)
        {
            try
            {
                return RawAndWrigglingManager.Instance == null ||
                       !RawAndWrigglingManager.Instance.IsComponentEntityHeld(__instance);
            }
            catch
            {
                return true;
            }
        }

        private static bool WalkerFixedUpdatePrefix(Walker __instance)
        {
            try
            {
                return RawAndWrigglingManager.Instance == null ||
                       !RawAndWrigglingManager.Instance.IsComponentEntityHeldOrRecovering(__instance);
            }
            catch
            {
                return true;
            }
        }

        private static bool AgentCheckChangePrefix(Agent __instance, ref bool __result)
        {
            try
            {
                if (RawAndWrigglingManager.Instance != null &&
                    RawAndWrigglingManager.Instance.IsComponentEntityHeldOrRecovering(__instance))
                {
                    __result = false;
                    return false;
                }
            }
            catch
            {
                // Fall back to original on error.
            }
            return true;
        }

        private static bool AgentUpdateAgentPrefix(Agent __instance)
        {
            try
            {
                return RawAndWrigglingManager.Instance == null ||
                       !RawAndWrigglingManager.Instance.IsComponentEntityHeldOrRecovering(__instance);
            }
            catch
            {
                return true;
            }
        }

        private static bool SpriggullBeginFlailPrefix(Spriggull __instance)
        {
            try
            {
                return RawAndWrigglingManager.Instance == null ||
                       !RawAndWrigglingManager.Instance.IsComponentEntityHeldOrRecovering(__instance);
            }
            catch
            {
                return true;
            }
        }

        private static bool InteractorCheckHoldPrefix(Interactor __instance)
        {
            try
            {
                return RawAndWrigglingManager.Instance == null ||
                       !RawAndWrigglingManager.Instance.IsInteractorHoldingSpriggull(__instance);
            }
            catch
            {
                return true;
            }
        }

        private static bool InteractorStartInteractPrefix(Interactor __instance, ref Interactable __result)
        {
            try
            {
                if (RawAndWrigglingManager.Instance != null &&
                    RawAndWrigglingManager.Instance.IsInteractorHoldingSpriggull(__instance))
                {
                    __result = null;
                    return false;
                }
            }
            catch
            {
                // Allow normal interaction on error.
            }
            return true;
        }

        private static void InteractorSyncStartPostfix(Interactor __instance, Stream stream)
        {
            try
            {
                if (NetworkSceneManager.IsServer &&
                    stream != null &&
                    !stream.IsWriting &&
                    __instance != null &&
                    __instance.IsInteracting &&
                    RawAndWrigglingManager.Instance != null &&
                    RawAndWrigglingManager.Instance.IsInteractorHoldingSpriggull(__instance))
                {
                    __instance.StopInteract(isFromServer: true, isForced: true);
                }
            }
            catch
            {
                // Ignore sync cancellation errors.
            }
        }

        private static bool EdibleObjectStartEatPrefix(EdibleObject __instance, ref bool __result)
        {
            try
            {
                if (NetworkSceneManager.IsServer &&
                    ApplicationManager.IsHeadless &&
                    RawAndWrigglingManager.Instance != null &&
                    RawAndWrigglingManager.Instance.IsBiteProxyEntity(__instance))
                {
                    __result = false;
                    return false;
                }
            }
            catch
            {
                // Fall back to default behavior.
            }
            return true;
        }

        private static void HealthObjectOnKilledPostfix(HealthObject __instance)
        {
            try
            {
                RawAndWrigglingManager.Instance?.HandleEntityKilled(__instance);
            }
            catch (Exception ex)
            {
                RawAndWrigglingManager.Instance?.LogError($"[RawAndWriggling] Error in HealthObject.OnKilled postfix: {ex}");
            }
        }

        private static void NetworkEntityOnDestroyedByScenePrefix(NetworkEntity __instance)
        {
            try
            {
                RawAndWrigglingManager.Instance?.HandleEntityDespawn(__instance);
            }
            catch (Exception ex)
            {
                RawAndWrigglingManager.Instance?.LogError($"[RawAndWriggling] Error in NetworkEntity.OnDestroyedByScene prefix: {ex}");
            }
        }

        private static void NetworkEntityOnDestroyPrefix(NetworkEntity __instance)
        {
            try
            {
                RawAndWrigglingManager.Instance?.HandleEntityDespawn(__instance);
            }
            catch (Exception ex)
            {
                RawAndWrigglingManager.Instance?.LogError($"[RawAndWriggling] Error in NetworkEntity.OnDestroy prefix: {ex}");
            }
        }

        private static void PooledObjectOnReleasedPrefix(PooledObject __instance)
        {
            try
            {
                RawAndWrigglingManager.Instance?.HandleEntityDespawn(__instance);
            }
            catch (Exception ex)
            {
                RawAndWrigglingManager.Instance?.LogError($"[RawAndWriggling] Error in PooledObject.OnReleased prefix: {ex}");
            }
        }
    }
}
