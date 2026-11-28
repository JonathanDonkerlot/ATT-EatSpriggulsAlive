using System;
using System.IO;
using Alta.Networking.Scripts.Player;
using MelonLoader;
using MelonLoader.Utils;
using RawAndWriggling.Config;
using RawAndWriggling.Core.Config;
using RawAndWriggling.Patches;
using RawAndWriggling.Runtime;
using UnityEngine;

namespace RawAndWriggling
{
    /// <summary>
    /// MelonLoader entry point for "Raw &amp; Wriggling" — grab live Spriggulls in VR, toss them,
    /// or bring them to your mouth to eat them alive and restore hunger.
    /// </summary>
    public sealed class RawAndWrigglingMod : MelonMod
    {
        private const float ReconcileIntervalSeconds = 1.5f;

        private readonly ModConfig _config = new ModConfig();
        private RawAndWrigglingManager _manager;
        private float _reconcileTimer;
        private bool _abortedIl2Cpp;

        public override void OnInitializeMelon()
        {
            if (File.Exists(Path.Combine(MelonEnvironment.GameRootDirectory, "GameAssembly.dll")))
            {
                _abortedIl2Cpp = true;
                LoggerInstance.Error("[RawAndWriggling] IL2CPP GameAssembly.dll detected; this mod targets Mono PCVR only and will remain inactive.");
                return;
            }

            _config.Initialize();
            _manager = new RawAndWrigglingManager(_config, LoggerInstance);

            HarmonyPatches.Apply(HarmonyInstance, LoggerInstance);

            try
            {
                Player.OnPlayerRemoved += OnPlayerRemoved;
            }
            catch (Exception ex)
            {
                LoggerInstance.Warning($"[RawAndWriggling] Could not subscribe to Player.OnPlayerRemoved: {ex.Message}");
            }

            RawConfigSnapshot snap = _config.Snapshot;
            LoggerInstance.Msg(
                $"[RawAndWriggling] v1.1.0 Initialized (Server-Authoritative | Zero Client Install Required) | " +
                $"GrabRadius={snap.GrabRadius:F2}m, MouthRadius={snap.MouthTriggerRadius:F2}m, " +
                $"Bites={snap.BitesToEat}x{snap.BiteIntervalSeconds:F2}s, Require2Hands={snap.RequireTwoHandsToGrab}, " +
                $"HungerRestore={snap.HungerRestoreAmount:P0}, VanillaProxy={snap.EnableVanillaClientEffectsProxy}, " +
                $"RawPenalty={snap.RawPenaltyEnabled}");
        }

        public override void OnPreferencesLoaded()
        {
            if (_abortedIl2Cpp)
                return;

            _config.Refresh();
        }

        public override void OnUpdate()
        {
            if (_abortedIl2Cpp || _manager == null)
                return;

            _reconcileTimer += Time.unscaledDeltaTime;
            if (_reconcileTimer >= ReconcileIntervalSeconds)
            {
                _reconcileTimer = 0f;
                _manager.ReconcilePlayers();
            }

            _manager.TickAll();
        }

        public override void OnFixedUpdate()
        {
            if (_abortedIl2Cpp || _manager == null)
                return;

            _manager.FixedTickAll();
        }

        public override void OnLateUpdate()
        {
            if (_abortedIl2Cpp || _manager == null)
                return;

            _manager.LateTickAll();
        }

        public override void OnSceneWasUnloaded(int buildIndex, string sceneName)
        {
            if (_abortedIl2Cpp)
                return;

            _reconcileTimer = 0f;
            _manager?.ClearAll();
        }

        public override void OnDeinitializeMelon()
        {
            if (_abortedIl2Cpp)
                return;

            try
            {
                Player.OnPlayerRemoved -= OnPlayerRemoved;
            }
            catch
            {
                // Ignore during shutdown.
            }

            _manager?.ClearAll();

            try
            {
                HarmonyInstance?.UnpatchSelf();
            }
            catch
            {
                // Ignore during shutdown.
            }
        }

        private void OnPlayerRemoved(Player player)
        {
            _manager?.UnregisterPlayer(player);
        }
    }
}
