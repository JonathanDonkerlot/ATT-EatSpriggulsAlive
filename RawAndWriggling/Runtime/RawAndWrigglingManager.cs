using System;
using System.Collections.Generic;
using Alta.Character;
using Alta.Networking;
using Alta.Networking.Scripts.Player;
using MelonLoader;
using RawAndWriggling.Config;
using RawAndWriggling.Core.Config;
using RawAndWriggling.Core.State;
using RawAndWriggling.Feedback;
using UnityEngine;

namespace RawAndWriggling.Runtime
{
    /// <summary>
    /// Server-authoritative coordinator for per-player VR Spriggull handlers, atomic ownership locks,
    /// post-throw AI recovery timers, transient bite-proxy cleanup, and entity/player/scene lifecycle cleanup.
    /// </summary>
    internal sealed class RawAndWrigglingManager
    {
        private sealed class ScheduledAudioStop
        {
            public AudioControl Control;
            public float RemainingSeconds;
        }

        private sealed class ScheduledProxyDestroy
        {
            public int EntityInstanceId;
            public NetworkEntity Entity;
            public float RemainingSeconds;
        }

        public static RawAndWrigglingManager Instance { get; private set; }

        private readonly Dictionary<int, PlayerEatHandler> _players = new Dictionary<int, PlayerEatHandler>();
        private readonly Dictionary<int, RecoveringSpriggullTracker> _recovering = new Dictionary<int, RecoveringSpriggullTracker>();
        private readonly SpriggullOwnershipRegistry _ownership = new SpriggullOwnershipRegistry();
        private readonly HashSet<int> _biteProxyIds = new HashSet<int>();
        private readonly List<ScheduledProxyDestroy> _proxyDestroys = new List<ScheduledProxyDestroy>();
        private readonly List<ScheduledAudioStop> _audioStops = new List<ScheduledAudioStop>();
        private readonly List<int> _pruneBuffer = new List<int>();

        private readonly ModConfig _config;
        private readonly MelonLogger.Instance _log;

        public RawAndWrigglingManager(ModConfig config, MelonLogger.Instance log)
        {
            _config = config;
            _log = log;
            Instance = this;
        }

        public void LogError(string message) => _log?.Error(message);

        public void ReconcilePlayers()
        {
            try
            {
                if (!NetworkSceneManager.IsServer)
                {
                    if (_players.Count > 0 || _ownership.Count > 0)
                        ClearAll();
                    return;
                }

                _pruneBuffer.Clear();
                foreach (KeyValuePair<int, PlayerEatHandler> kvp in _players)
                {
                    if (kvp.Value.Player == null || !kvp.Value.Player.gameObject.activeInHierarchy)
                        _pruneBuffer.Add(kvp.Key);
                }

                for (int i = 0; i < _pruneBuffer.Count; i++)
                {
                    int id = _pruneBuffer[i];
                    if (_players.TryGetValue(id, out PlayerEatHandler handler))
                    {
                        handler.AbortAllHolds();
                        _players.Remove(id);
                    }
                }

                HashSet<IPlayer> allPlayers = Player.AllPlayers;
                if (allPlayers == null)
                    return;

                foreach (IPlayer iplayer in allPlayers)
                {
                    if (iplayer is Player p && p != null && p.PlayerController != null)
                        RegisterPlayer(p.PlayerController);
                }
            }
            catch (Exception ex)
            {
                _log?.Warning($"[RawAndWriggling] Error reconciling players: {ex.Message}");
            }
        }

        public void RegisterPlayer(PlayerController pc)
        {
            if (pc == null || !(pc is PlayerCharacter))
                return;

            int id = pc.GetInstanceID();
            if (_players.ContainsKey(id))
                return;

            _players[id] = new PlayerEatHandler(pc, this, _log);
        }

        public void UnregisterPlayer(Player player)
        {
            if (player == null || player.PlayerController == null)
                return;

            int id = player.PlayerController.GetInstanceID();
            if (_players.TryGetValue(id, out PlayerEatHandler handler))
            {
                handler.AbortAllHolds();
                _players.Remove(id);
            }
        }

        public void TickAll()
        {
            if (!NetworkSceneManager.IsServer)
                return;

            RawConfigSnapshot cfg = _config.Snapshot;
            float dt = Time.unscaledDeltaTime;

            foreach (KeyValuePair<int, PlayerEatHandler> kvp in _players)
            {
                try
                {
                    kvp.Value.Tick(cfg);
                }
                catch (Exception ex)
                {
                    _log?.Error($"[RawAndWriggling] Error ticking PlayerEatHandler: {ex}");
                }
            }

            TickRecoveringTrackers(dt);
            TickScheduledProxyDestroys(dt);
            TickScheduledAudioStops(dt);
        }

        public void FixedTickAll()
        {
            if (!NetworkSceneManager.IsServer)
                return;

            foreach (KeyValuePair<int, PlayerEatHandler> kvp in _players)
            {
                try
                {
                    kvp.Value.FixedTick();
                }
                catch (Exception ex)
                {
                    _log?.Error($"[RawAndWriggling] Error in FixedTickAll: {ex}");
                }
            }
        }

        public void LateTickAll()
        {
            if (!NetworkSceneManager.IsServer)
                return;

            foreach (KeyValuePair<int, PlayerEatHandler> kvp in _players)
            {
                try
                {
                    kvp.Value.LateTick();
                }
                catch (Exception ex)
                {
                    _log?.Error($"[RawAndWriggling] Error in LateTickAll: {ex}");
                }
            }
        }

        public bool TryAcquireOwnership(int rootInstanceId, int ownerPlayerId) =>
            _ownership.TryAcquire(rootInstanceId, ownerPlayerId);

        public void ReleaseOwnership(int rootInstanceId, int ownerPlayerId) =>
            _ownership.Release(rootInstanceId, ownerPlayerId);

        public void ForceReleaseOwnership(int rootInstanceId) =>
            _ownership.ForceRelease(rootInstanceId);

        public bool IsSpriggullHeld(int rootInstanceId) =>
            _ownership.IsHeld(rootInstanceId);

        public bool IsComponentEntityHeldOrRecovering(Component comp)
        {
            if ((_ownership.Count == 0 && _recovering.Count == 0) || comp == null)
                return false;

            int directId = comp.gameObject.GetInstanceID();
            if (IsIdHeldOrRecovering(directId))
                return true;

            NetworkEntity net = comp as NetworkEntity ?? comp.GetComponentInParent<NetworkEntity>();
            if (net != null)
            {
                NetworkEntity prefabRoot = net.PrefabRoot != null ? net.PrefabRoot : net;
                if (prefabRoot != null && IsIdHeldOrRecovering(prefabRoot.gameObject.GetInstanceID()))
                    return true;
            }

            Transform root = comp.transform.root;
            return root != null && IsIdHeldOrRecovering(root.gameObject.GetInstanceID());
        }

        public bool IsComponentEntityHeld(Component comp)
        {
            if (_ownership.Count == 0 || comp == null)
                return false;

            if (_ownership.IsHeld(comp.gameObject.GetInstanceID()))
                return true;

            NetworkEntity net = comp as NetworkEntity ?? comp.GetComponentInParent<NetworkEntity>();
            if (net != null)
            {
                NetworkEntity prefabRoot = net.PrefabRoot != null ? net.PrefabRoot : net;
                if (prefabRoot != null && _ownership.IsHeld(prefabRoot.gameObject.GetInstanceID()))
                    return true;
            }

            Transform root = comp.transform.root;
            return root != null && _ownership.IsHeld(root.gameObject.GetInstanceID());
        }

        public bool IsInteractorHoldingSpriggull(Interactor interactor)
        {
            if (interactor == null || _players.Count == 0)
                return false;

            foreach (KeyValuePair<int, PlayerEatHandler> kvp in _players)
            {
                if (kvp.Value.IsInteractorHoldingSpriggull(interactor))
                    return true;
            }

            return false;
        }

        public void RegisterBiteProxy(NetworkEntity entity, float lifetimeSeconds)
        {
            if (entity == null)
                return;

            NetworkEntity root = entity.PrefabRoot != null ? entity.PrefabRoot : entity;
            int id = root.gameObject.GetInstanceID();
            _biteProxyIds.Add(id);
            _proxyDestroys.Add(new ScheduledProxyDestroy
            {
                EntityInstanceId = id,
                Entity = root,
                RemainingSeconds = lifetimeSeconds
            });
        }

        public bool IsBiteProxyEntity(Component comp)
        {
            if (_biteProxyIds.Count == 0 || comp == null)
                return false;

            if (_biteProxyIds.Contains(comp.gameObject.GetInstanceID()))
                return true;

            NetworkEntity net = comp as NetworkEntity ?? comp.GetComponentInParent<NetworkEntity>();
            if (net != null)
            {
                NetworkEntity root = net.PrefabRoot != null ? net.PrefabRoot : net;
                if (root != null && _biteProxyIds.Contains(root.gameObject.GetInstanceID()))
                    return true;
            }

            return false;
        }

        public void RegisterRecoveryTracker(SavedSpriggullAiState state, float delaySeconds)
        {
            if (state == null || state.SpriggullRoot == null)
                return;

            int id = state.SpriggullRoot.GetInstanceID();
            CancelRecoveryTracker(id);
            _recovering[id] = new RecoveringSpriggullTracker(state, delaySeconds);
        }

        public void CancelRecoveryTracker(int rootInstanceId)
        {
            if (_recovering.TryGetValue(rootInstanceId, out RecoveringSpriggullTracker existing))
            {
                existing.CancelAndRestoreColliders();
                _recovering.Remove(rootInstanceId);
            }
        }

        public void ScheduleAudioStop(AudioControl control, float delaySeconds)
        {
            if (control == null)
                return;

            _audioStops.Add(new ScheduledAudioStop
            {
                Control = control,
                RemainingSeconds = delaySeconds
            });
        }

        public void HandleEntityKilled(HealthObject health)
        {
            if (health == null)
                return;

            NetworkEntity net = health.Entity != null ? health.Entity : health.GetComponentInParent<NetworkEntity>();
            GameObject root = net != null && net.PrefabRoot != null ? net.PrefabRoot.gameObject : health.gameObject;
            if (root == null)
                return;

            int id = root.GetInstanceID();
            AbortHoldsForEntity(id);
            CancelRecoveryTracker(id);
        }

        public void HandleEntityDespawn(Component comp)
        {
            if (comp == null)
                return;

            NetworkEntity net = comp as NetworkEntity ?? comp.GetComponentInParent<NetworkEntity>();
            GameObject root = net != null && net.PrefabRoot != null ? net.PrefabRoot.gameObject : comp.gameObject;
            if (root == null)
                return;

            int id = root.GetInstanceID();
            _biteProxyIds.Remove(id);
            AbortHoldsForEntity(id);
            CancelRecoveryTracker(id);
        }

        public void ClearAll()
        {
            foreach (KeyValuePair<int, PlayerEatHandler> kvp in _players)
                kvp.Value.AbortAllHolds();
            _players.Clear();

            foreach (KeyValuePair<int, RecoveringSpriggullTracker> kvp in _recovering)
                kvp.Value.CancelAndRestoreColliders();
            _recovering.Clear();

            for (int i = 0; i < _proxyDestroys.Count; i++)
                DestroyProxySafely(_proxyDestroys[i].Entity);
            _proxyDestroys.Clear();
            _biteProxyIds.Clear();

            for (int i = 0; i < _audioStops.Count; i++)
                EatingAndSquawkFeedback.StopAudioControl(_audioStops[i].Control);
            _audioStops.Clear();

            _ownership.Clear();
            _pruneBuffer.Clear();
        }

        private bool IsIdHeldOrRecovering(int id) =>
            _ownership.IsHeld(id) || _recovering.ContainsKey(id);

        private void AbortHoldsForEntity(int rootInstanceId)
        {
            foreach (KeyValuePair<int, PlayerEatHandler> kvp in _players)
                kvp.Value.AbortIfHoldingEntity(rootInstanceId);

            _ownership.ForceRelease(rootInstanceId);
        }

        private void TickRecoveringTrackers(float dt)
        {
            if (_recovering.Count == 0)
                return;

            _pruneBuffer.Clear();
            foreach (KeyValuePair<int, RecoveringSpriggullTracker> kvp in _recovering)
            {
                if (kvp.Value.Tick(dt))
                    _pruneBuffer.Add(kvp.Key);
            }

            for (int i = 0; i < _pruneBuffer.Count; i++)
                _recovering.Remove(_pruneBuffer[i]);
        }

        private void TickScheduledProxyDestroys(float dt)
        {
            for (int i = _proxyDestroys.Count - 1; i >= 0; i--)
            {
                ScheduledProxyDestroy item = _proxyDestroys[i];
                item.RemainingSeconds -= dt;
                if (item.RemainingSeconds <= 0f)
                {
                    _biteProxyIds.Remove(item.EntityInstanceId);
                    DestroyProxySafely(item.Entity);
                    _proxyDestroys.RemoveAt(i);
                }
            }
        }

        private static void DestroyProxySafely(NetworkEntity entity)
        {
            if (entity == null || entity.IsBeingDestroyed)
                return;

            try
            {
                if (NetworkSceneManager.IsServer)
                    entity.SceneDestroy();
            }
            catch
            {
                // Ignore if already destroyed by scene unload.
            }
        }

        private void TickScheduledAudioStops(float dt)
        {
            for (int i = _audioStops.Count - 1; i >= 0; i--)
            {
                ScheduledAudioStop item = _audioStops[i];
                item.RemainingSeconds -= dt;
                if (item.RemainingSeconds <= 0f)
                {
                    EatingAndSquawkFeedback.StopAudioControl(item.Control);
                    _audioStops.RemoveAt(i);
                }
            }
        }
    }
}
