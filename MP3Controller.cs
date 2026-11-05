using System;
using System.Collections;
using System.Collections.Concurrent;
using LiteNetLib;
using UnityEngine;
using UnityEngine.SceneManagement;
using Together;

namespace MP3Together {
    internal static class MP3Controller {
        private static readonly ConcurrentQueue<Action> mainThreadQueue = new ConcurrentQueue<Action>();
        private static float nextSweep;
        private static bool wasNetworkRunning;
        internal static bool WasNetworkRunning { get { return wasNetworkRunning; } }
        internal static void RunOnMainThread(Action a) {
            mainThreadQueue.Enqueue(a);
        }
        internal static void Tick() {
            if (StartupGuard.SafeMode) return;
            Action a;
            while (mainThreadQueue.TryDequeue(out a)) Guard.Run("main thread action", a);
            if (Krok.Installed) Guard.Run("volume bars", KrokBridge.VolumeTick);
            bool nowRunning = Krok.IsRunning;
            if (nowRunning && !wasNetworkRunning) {
                wasNetworkRunning = true;
                Guard.Run("session start", delegate () {
                    HeadlessMusicLoader.ResetMusicStatics();
                    ResetPerSessionState();
                });
            } else if (!nowRunning && wasNetworkRunning) {
                wasNetworkRunning = false;
                Guard.Run("session end", delegate () {
                    HeadlessMusicLoader.ResetMusicStatics();
                    MP3TogetherPlugin.Debug.SessionEnded("network stopped");
                });
            }
            if (Time.unscaledTime >= nextSweep) {
                nextSweep = Time.unscaledTime + Protocol.SWEEP_INTERVAL_SECONDS;
                if (Krok.Installed) Guard.Run("network sweep", KrokBridge.Sweep);
            }
        }
        private static void ResetPerSessionState() {
            MP3TogetherPlugin.Debug.Trace("ResetPerSessionState", "new session detected (network_system_is_running false->true) - resetting per-session state so it doesn't carry over from a previous session in the same game process");
            HostPluginCheck.ResetForNewSession();
            Patch_RegisterServerReceivers.ResetForNewSession();
            Patch_BuildSeparateSongUI.ResetForNewSession();
            Patch_GateNativeMusicListRequest.ResetForNewSession();
            HostPlayback.Reset();
            InstanceVolume.ResetForNewSession();
            LocalLibraryUI.ResetForNewSession();
            Patch_RegisterClientReceivers.ResetForNewSession();
            MP3TogetherPlugin.Debug.SessionStarted();
            OpusFailure.ReportSessionStart();
            MP3TogetherPlugin.Instance.StartCoroutine(HostPluginCheck.PingAfterJoin());
            if (Net.IsServer) {
                HeadlessMusicLoader.EnsureBaseGamePopulated();
                if (MP3TogetherPlugin.AutoLoadMusic.Value) {
                    MP3TogetherPlugin.Log.LogInfo("mp3together: AutoLoadMusic is on - loading device folder music without a prompt");
                    HeadlessMusicLoader.EnsureDeviceFolderPopulated();
                } else {
                    SendPendingRequest(true);
                }
            }
        }
        internal static void PostHudOnlyStatus(string msg) {
            Multiplayer.multiplayerStatusMessage = msg;
            Multiplayer.lastMultiplayerStatusMessageChangeTime = Time.realtimeSinceStartupAsDouble;
        }
        internal static void SendPendingRequest(bool automatic) {
            if (Net.IsServer) {
                if (automatic && !MP3TogetherPlugin.AutoRequestMusic.Value) {
                    MP3TogetherPlugin.Log.LogInfo("mp3together: host self launch-trigger skipped - AutoRequestMusic is off");
                    return;
                }
                MP3TogetherPlugin.Log.LogInfo("mp3together: host self-triggered load, automatic=" + automatic);
                Patch_RegisterServerReceivers.Server_HandleLoadRequest(null);
            } else {
                MP3TogetherPlugin.Log.LogInfo("mp3together: sending pending request to host, automatic=" + automatic);
                var writer = Protocol.Writer(Protocol.MSG_ASK_LOAD);
                writer.Put(automatic);
                var dm = DeliveryMethod.ReliableOrdered;
                Net.Client_Send(in dm, in writer);
            }
        }
        internal static IEnumerator DeferredRegisterCommands() {
            while (!SceneManager.GetActiveScene().isLoaded) yield return null;
            yield return null;
            if (!Krok.Installed) {
                while (!ConsoleCommands.Ready) yield return null;
            }
            Guard.Run("register commands", MP3Console.RegisterAll);
            if (StartupGuard.SafeMode) yield break;
            if (Krok.Installed) Guard.Run("register network handlers", KrokBridge.RegisterHandlers);
            Guard.Run("debug state", MP3TogetherCommands.Sync);
        }
    }
}
