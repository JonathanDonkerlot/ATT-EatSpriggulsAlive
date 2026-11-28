using System;
using System.Collections.Generic;
using Alta.Global;
using Alta.Impact;
using Alta.Intelligence;
using Alta.Networking;
using Alta.StatSystem;
using ATT.Saving;
using HarmonyLib;
using RawAndWriggling.Input;
using RawAndWriggling.Runtime;
using UnityEngine;

namespace RawAndWriggling.Feedback
{
    /// <summary>
    /// Server-authoritative SFX and VFX dispatcher capable of triggering authentic bite crunch audio,
    /// mouth eating crumbs, Spriggull feather bursts, and Spriggull squawks on unmodded vanilla clients
    /// without requiring any client-side mod installation.
    /// </summary>
    internal static class ServerEffectsDispatcher
    {
        private const float ProxyScale = 0.03f;
        private const float ProxyLifetimeSeconds = 0.24f;

        private static readonly AccessTools.FieldRef<Agent, Dictionary<HookEventChannel, Agent.ChannelEvent>> AgentEventMapRef =
            CreateFieldRef<Agent, Dictionary<HookEventChannel, Agent.ChannelEvent>>("eventMap");

        private static readonly AccessTools.FieldRef<ImpactDetector, ImpactDetectorCentral> DetectorCentralRef =
            CreateFieldRef<ImpactDetector, ImpactDetectorCentral>("detectorCentral");

        private static readonly AccessTools.FieldRef<ImpactDetector, MethodSyncStruct<ImpactDetector.ImpactSyncArguments>> SyncImpactRef =
            CreateFieldRef<ImpactDetector, MethodSyncStruct<ImpactDetector.ImpactSyncArguments>>("syncImpact");

        private static NetworkPrefab _cachedBiteProxyPrefab;
        private static bool _biteProxyLookupAttempted;

        private static AccessTools.FieldRef<TType, TField> CreateFieldRef<TType, TField>(string fieldName)
        {
            try
            {
                return AccessTools.FieldRefAccess<TType, TField>(fieldName);
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// Fires a networked <see cref="Agent.ChannelEvent"/> on the Spriggull so all vanilla clients hear
        /// native Wwise creature audio, falling back to local <see cref="EatingAndSquawkFeedback"/> on listen servers.
        /// </summary>
        public static AudioControl PlayNetworkedOrLocalSquawk(Spriggull agent, GameObject spriggullRoot)
        {
            bool sentNetworkEvent = false;
            if (NetworkSceneManager.IsServer && agent != null && AgentEventMapRef != null)
            {
                try
                {
                    Dictionary<HookEventChannel, Agent.ChannelEvent> map = AgentEventMapRef(agent);
                    if (map != null && map.Count > 0)
                    {
                        foreach (KeyValuePair<HookEventChannel, Agent.ChannelEvent> kvp in map)
                        {
                            if (kvp.Value != null && kvp.Value.IsNetworked)
                            {
                                agent.FireChannelEvent(kvp.Key, null);
                                sentNetworkEvent = true;
                                break;
                            }
                        }
                    }
                }
                catch
                {
                    // Fall back to local squawk on listen server.
                }
            }

            if (!ApplicationManager.IsHeadless && !sentNetworkEvent)
                return EatingAndSquawkFeedback.PlayHeldSquawk(spriggullRoot);

            return null;
        }

        /// <summary>
        /// Triggers per-bite audio, feather/eating VFX, and local controller haptics across both
        /// remote vanilla clients and listen-server hosts.
        /// </summary>
        public static void DispatchBiteEffects(
            PlayerController player,
            GameObject spriggullRoot,
            Spriggull agent,
            Vector3 mouthPos,
            Vector3 headForward,
            AudioControl activeLocalSquawk,
            bool isFinalBite,
            bool enableVanillaProxy,
            bool enableHapticsAndAudio,
            bool holdingLeft,
            bool holdingRight,
            RawAndWrigglingManager manager)
        {
            if (player == null)
                return;

            // 1. Broadcast zero-damage native Spriggull feather impact VFX to all vanilla clients.
            TryBroadcastFeatherImpactVfx(player, spriggullRoot, mouthPos, headForward, isFinalBite ? 1.0f : 0.65f);

            // 2. Spawn a brief tiny EdibleObject proxy at the player's mouth so vanilla clients play
            //    native SoundEffect.Bite crunch and native mouth eating particles.
            bool spawnedProxy = false;
            if (enableVanillaProxy && NetworkSceneManager.IsServer)
            {
                spawnedProxy = TrySpawnBiteFeedbackProxy(player, mouthPos, manager);
            }

            // 3. On intermediate bites, emit a squawk (avoid starting a fresh long squawk on final gulp).
            if (!isFinalBite && enableHapticsAndAudio)
            {
                PlayNetworkedOrLocalSquawk(agent, spriggullRoot);
            }

            // 4. Listen-server / local host polish (haptics + guaranteed crisp local SFX/VFX).
            if (!ApplicationManager.IsHeadless)
            {
                if (enableHapticsAndAudio)
                {
                    if (isFinalBite)
                    {
                        EatingAndSquawkFeedback.PlayEatCrunchAndCutoffSquawk(
                            spriggullRoot,
                            mouthPos,
                            player.gameObject,
                            activeLocalSquawk,
                            manager != null ? manager.ScheduleAudioStop : null);
                    }
                    else if (!spawnedProxy)
                    {
                        EatingAndSquawkFeedback.PlayEatCrunchAndCutoffSquawk(
                            spriggullRoot,
                            mouthPos,
                            player.gameObject,
                            activeLocalSquawk,
                            manager != null ? manager.ScheduleAudioStop : null);
                    }

                    float strength = isFinalBite ? 0.95f : 0.55f;
                    float duration = isFinalBite ? 0.18f : 0.09f;
                    float freq = isFinalBite ? 165f : 120f;

                    if (holdingLeft)
                        VrHandInputReader.TryPulseHaptic(player, player.LeftController, strength, duration, freq);
                    if (holdingRight)
                        VrHandInputReader.TryPulseHaptic(player, player.RightController, strength, duration, freq);
                }

                EatingAndSquawkFeedback.SpawnEatingParticles(spriggullRoot, mouthPos, headForward);
            }
        }

        private static void TryBroadcastFeatherImpactVfx(
            PlayerController player,
            GameObject spriggullRoot,
            Vector3 mouthPos,
            Vector3 headForward,
            float effectiveness)
        {
            if (!NetworkSceneManager.IsServer || spriggullRoot == null)
                return;

            try
            {
                ImpactDetector detector = spriggullRoot.GetComponentInChildren<ImpactDetector>(true);
                if (detector == null)
                    return;

                uint toolEntityId = FindValidImpactToolEntityId(spriggullRoot, player);
                if (toolEntityId == 0)
                    return;

                Vector3 safeFwd = headForward.sqrMagnitude > 1e-4f ? headForward.normalized : Vector3.forward;

                var args = new ImpactDetector.ImpactSyncArguments
                {
                    impactToolIdentifier = toolEntityId,
                    impactorIndex = 0,
                    channelIndex = 0,
                    effectiveness = effectiveness,
                    point = mouthPos,
                    normal = -safeFwd
                };

                ImpactDetectorCentral central = DetectorCentralRef != null ? DetectorCentralRef(detector) : null;
                if (central != null)
                {
                    central.SendArguments(detector, args);
                    return;
                }

                if (SyncImpactRef != null)
                {
                    MethodSyncStruct<ImpactDetector.ImpactSyncArguments> sync = SyncImpactRef(detector);
                    sync?.SendToChunks(args, Array.Empty<Alta.Networking.Scripts.Player.IPlayer>());
                }
            }
            catch
            {
                // Ignore if prefab lacks networked impactor/tool setup.
            }
        }

        private static uint FindValidImpactToolEntityId(GameObject spriggullRoot, PlayerController player)
        {
            if (spriggullRoot != null)
            {
                NetworkEntity birdNet = spriggullRoot.GetComponentInParent<NetworkEntity>();
                if (birdNet != null && birdNet.CommonImpactTool != null && birdNet.Identifier != 0 && !birdNet.IsBeingDestroyed)
                    return birdNet.Identifier;

                ImpactTool[] birdTools = spriggullRoot.GetComponentsInChildren<ImpactTool>(true);
                for (int i = 0; i < birdTools.Length; i++)
                {
                    ImpactTool tool = birdTools[i];
                    if (tool != null && tool.Entity != null && tool.Entity.CommonImpactTool != null && tool.Entity.Identifier != 0)
                        return tool.Entity.Identifier;
                }
            }

            if (player != null)
            {
                if (player.Entity != null && player.Entity.CommonImpactTool != null && player.Entity.Identifier != 0)
                    return player.Entity.Identifier;

                ImpactTool[] playerTools = player.GetComponentsInChildren<ImpactTool>(true);
                for (int i = 0; i < playerTools.Length; i++)
                {
                    ImpactTool tool = playerTools[i];
                    if (tool != null && tool.Entity != null && tool.Entity.CommonImpactTool != null && tool.Entity.Identifier != 0)
                        return tool.Entity.Identifier;
                }
            }

            return 0;
        }

        private static bool TrySpawnBiteFeedbackProxy(
            PlayerController player,
            Vector3 mouthPos,
            RawAndWrigglingManager manager)
        {
            if (player == null || manager == null || !CanPlayerTriggerVanillaEdibleBite(player))
                return false;

            NetworkPrefab prefab = ResolveBiteProxyPrefab();
            if (prefab == null)
                return false;

            try
            {
                NetworkEntity spawned = SpawnHelper.Spawn(
                    prefab,
                    SpawnData.DontGenerate,
                    chunkingParent: player.Entity,
                    saveMode: SaveMode.Ignore,
                    position: mouthPos,
                    rotation: Quaternion.identity,
                    preChunking: entity =>
                    {
                        if (entity == null)
                            return;

                        entity.transform.localScale = new Vector3(ProxyScale, ProxyScale, ProxyScale);
                        Rigidbody rb = entity.GetComponent<Rigidbody>();
                        if (rb != null)
                        {
                            rb.useGravity = false;
                            rb.isKinematic = true;
                        }

                        manager.RegisterBiteProxy(entity, ProxyLifetimeSeconds);
                    });

                return spawned != null;
            }
            catch
            {
                return false;
            }
        }

        private static bool CanPlayerTriggerVanillaEdibleBite(PlayerController player)
        {
            try
            {
                StatManager statManager = player.Health != null ? player.Health.StatManager : null;
                if (statManager != null && statManager.GetStat("Hunger", out Stat hunger) && hunger != null)
                {
                    return hunger.Value < (hunger.Maximum - 0.01f);
                }
            }
            catch
            {
                // Default to false if stats are unavailable.
            }

            return false;
        }

        private static NetworkPrefab ResolveBiteProxyPrefab()
        {
            if (_biteProxyLookupAttempted)
                return _cachedBiteProxyPrefab;

            _biteProxyLookupAttempted = true;

            try
            {
                IEnumerable<NetworkPrefab> allPrefabs = PrefabManager.AllPrefabs;
                if (allPrefabs == null)
                    return null;

                NetworkPrefab spriggullFood = null;
                NetworkPrefab meatFood = null;
                NetworkPrefab anyEdible = null;

                foreach (NetworkPrefab prefab in allPrefabs)
                {
                    if (prefab == null || prefab.IsServerOnly)
                        continue;

                    EdibleObject edible = prefab.GetComponentInPrefab<EdibleObject>();
                    if (edible == null)
                        continue;

                    if (anyEdible == null)
                        anyEdible = prefab;

                    string name = prefab.name ?? string.Empty;
                    if (name.IndexOf("Spriggull", StringComparison.OrdinalIgnoreCase) >= 0 &&
                        (name.IndexOf("Leg", StringComparison.OrdinalIgnoreCase) >= 0 ||
                         name.IndexOf("Meat", StringComparison.OrdinalIgnoreCase) >= 0 ||
                         name.IndexOf("Drumstick", StringComparison.OrdinalIgnoreCase) >= 0))
                    {
                        spriggullFood = prefab;
                        break;
                    }

                    if (meatFood == null && name.IndexOf("Meat", StringComparison.OrdinalIgnoreCase) >= 0)
                        meatFood = prefab;
                }

                _cachedBiteProxyPrefab = spriggullFood ?? meatFood ?? anyEdible;
            }
            catch
            {
                _cachedBiteProxyPrefab = null;
            }

            return _cachedBiteProxyPrefab;
        }
    }
}
