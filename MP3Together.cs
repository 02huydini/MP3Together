using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using BepInEx;
using BepInEx.Bootstrap;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using LiteNetLib;
using UnityEngine;
using Together;

namespace MP3Together {
    internal class MP3TogetherLog {
        protected const string TAG = "[debug] ";
        public virtual void Info(string message) { MP3TogetherPlugin.Log.LogInfo(TAG + message); }
        public virtual void Warn(string message) { MP3TogetherPlugin.Log.LogWarning(TAG + message); }
        public virtual void Error(string message) { MP3TogetherPlugin.Log.LogError(TAG + message); }
        public virtual void SendStart(ushort syncId, string fileName, int totalBytes) { }
        public virtual void SendChunk(ushort syncId, int chunkIndex, int offset, int length, float elapsedSeconds, float sinceLastSeconds) { }
        public virtual void SendChunkFailed(ushort syncId, int chunkIndex, int offset, Exception e) { Error("send chunk FAILED syncId=" + syncId + " #" + chunkIndex + " offset=" + offset + " : " + e); }
        public virtual void SendProgress(ushort syncId, int sentBytes, int totalBytes, float elapsedSeconds) { }
        public virtual void SendDone(ushort syncId, int totalBytes, float elapsedSeconds) { }
        public virtual void SendAckStalled(ushort syncId) { }
        public virtual void SendCoroutineExit(ushort syncId, string reason) { }
        public virtual void RecvBegin(ushort syncId, int totalBytes, string ext) { }
        public virtual void RecvProgress(ushort syncId, int receivedChunks, int totalChunks, float elapsedSeconds) { }
        public virtual void RecvStalled(ushort syncId, int resendFromOffset) { Warn("recv stalled syncId=" + syncId + " - requesting resend from offset " + resendFromOffset); }
        public virtual void RecvDone(ushort syncId, int totalBytes, float elapsedSeconds) { }
        public virtual void RecvCancelled(ushort syncId) { }
        public virtual void DecodeReplaced(ushort syncId) { }
        public virtual void DecodeDropped(ushort syncId) { }
        public virtual void PreviewStarted(ushort syncId, int prefixBytes, int totalBytes) { }
        public virtual void PreviewPlaying(ushort syncId, float clipSeconds, float decodeSeconds) { }
        public virtual void PreviewDropped(ushort syncId, string reason) { }
        public virtual void SwapDone(ushort syncId, float resumeAt, bool paused) { }
        public virtual void SwapSkipped(ushort syncId, string reason) { }
        public virtual void TransferFrom(ushort sender, ushort syncId, int totalBytes, string ext) { }
        public virtual void TransferRejected(ushort sender, ushort syncId, string reason, int totalBytes) { }
        public virtual void TransferSuperseded(ushort sender, ushort syncId, string reason) { }
        public virtual void ActiveTransfers(int count, long bufferedBytes) { }
        public virtual void FullDecodeFailed(ushort syncId, string error) { }
        public virtual void PreviewFailed(ushort syncId, string error) { }
        public virtual void ClipFreed(ushort syncId, string why) { }
        public virtual void TempSwept(int count, long bytes) { }
        public virtual void CopyHit(ushort syncId, string name, long bytes) { }
        public virtual void CopySaved(string name, long bytes) { }
        public virtual void CopyFailed(string name, string error) { }
        public virtual void OutdatedClient(ushort sender, byte protocol) { }
        public virtual void OpusFailed(string stage, string detail) { }
        public virtual void ErrorCaught(string stage, string detail) { }
        public virtual void SendRejected(ushort syncId, byte reason, int maxBytes) { }
        public virtual void SendBlockedBySize(ushort syncId, long length, long limit) { }
        public virtual void SendAborted(ushort syncId, string reason) { }
        public virtual void SendThrottled(ushort syncId, string reason) { }
        public virtual void SessionStarted() { }
        public virtual void SessionEnded(string reason) { }
        public virtual void TotalsSummary(string reason) { }
        public virtual void RecvDeadlineHit(ushort syncId) { Warn("recv deadline hit syncId=" + syncId + " - finalizing with whatever arrived, likely incomplete/corrupt file"); }
        public virtual void LogItemComponents(object item) { }
        public virtual void Trace(string stage, string detail) { }
        public virtual void UIState(string stage, string detail) { }
        public virtual void NetState(string stage, string detail) { }
        public virtual void PatchedMethodsSummary(List<MethodBase> methods) { }
        public virtual void StateDump(bool networkRunning, bool isServer, bool isClient, float uiVerticalOffset, bool uiOnTop, bool coloredButtons, string hostPluginStatus, string customMusicFolder, int customMusicSongCount, int gatedUIControlsCount, bool libDropdownBuilt, bool wasNetworkRunning) { }
    }
    [BepInPlugin("02dumbass.mp3together", "MP3Together", UpdaterConfig.PLUGIN_VERSION)]
    [BepInDependency("CasualtiesMP", BepInDependency.DependencyFlags.SoftDependency)]
    public class MP3TogetherPlugin : BaseUnityPlugin {
        internal static ManualLogSource Log;
        internal static MP3TogetherPlugin Instance;
        internal static MP3TogetherLog Debug = new MP3TogetherLog();
        internal static ConfigEntry<bool> DebugMode;
        internal static ConfigEntry<bool> AutoLoadMusic;
        internal static ConfigEntry<bool> AutoRequestMusic;
        internal static ConfigEntry<bool> CopyLocal;
        internal static ConfigEntry<float> UIVerticalOffset;
        internal static ConfigEntry<bool> UIOnTop;
        internal static ConfigEntry<bool> ColoredButtons;
        internal static bool? DebugOverride;
        internal static bool StreamProbeOn;
        internal static bool DebugLogging { get { return DebugOverride.HasValue ? DebugOverride.Value : (DebugMode != null && DebugMode.Value); } }

        private static readonly string[] CriticalPatches = { "Patch_BuildSeparateSongUI" };
        private static bool DetectKrok() {
            try {
                return Chainloader.PluginInfos.ContainsKey(Krok.GUID) && AccessTools.TypeByName("Together.Net") != null;
            } catch (Exception) {
                return false;
            }
        }
        public void Awake() {
            Log = Logger;
            Instance = this;
            Krok.Installed = DetectKrok();
            if (!Krok.Installed) Log.LogInfo("mp3together: CasualtiesMP not found, only the library dropdown and Browse load songs into the game music list and play them locally.");
            try {
                AwakeCore();
            } catch (Exception e) {
                CrashLog.Capture("awake", e);
                StartupGuard.Fail(Log, e.GetType().Name + ": " + e.Message);
            }
        }
        private void AwakeCore() {
            DebugMode = Config.Bind("General", "DebugLogging", false, "Debug mode.");
            AutoLoadMusic = Config.Bind("General", "AutoLoadMusic", false, "Bypass pending system.");
            AutoRequestMusic = Config.Bind("General", "AutoRequestMusic", true, "Host only: Always receive pending request when server start, or when Client open MP3Menu");
            CopyLocal = Config.Bind("General", "CopyLocal", false, "Host only: Keep a Client music copy in MP3Together/custommusic_Client");
            UIOnTop = Config.Bind("UI", "UIOnTop", false, "Stick your UI to the ceiling.");
            ColoredButtons = Config.Bind("UI", "ColoredButtons", false, "Give Stop, Pause buttons red, orange background shades.");
            UIVerticalOffset = Config.Bind("UI", "UIVerticalOffset", 80f, "Shifts the menu downward, should only be used if your UI mismatched.");
            Updater.BindConfig(Config);
            DebugMode.SettingChanged += delegate (object sender, EventArgs args) {
                DebugOverride = null;
                Guard.Run("debug logging", MP3TogetherCommands.Sync);
            };
            if (DebugLogging) Debug = new MP3TogetherLogger();
            Updater.MoveIntoFolder(Log);
            Updater.EnsureOriginalBackup(Log);
            StartupGuard.Begin(Log);
            Updater.ApplyPendingIfAny(Log);
            Updater.CleanupLeftovers(Log);
            Updater.ApplyRevertRequestAtStartup(Log);
            if (StartupGuard.SafeMode) {
                Log.LogError("mp3together: safe mode, the features are switched off for this launch while the earlier version is restored.");
                StartCoroutine(MP3Controller.DeferredRegisterCommands());
                StartCoroutine(Updater.ShowNotice(Log, StartupGuard.Notice));
                return;
            }
            DecoderHandler.SweepTempFiles(true);
            if (Krok.Installed) OpusFailure.Preflight();
            var harmony = new Harmony("mp3together");
            foreach (Type patchType in AccessTools.GetTypesFromAssembly(typeof(MP3TogetherPlugin).Assembly)) {
                if (patchType.Name.StartsWith("Patch_Debug")) continue;
                if (!Krok.Installed && Krok.NeedsKrok(patchType)) continue;
                try {
                    harmony.CreateClassProcessor(patchType).Patch();
                } catch (Exception e) {
                    CrashLog.Capture("patch " + patchType.Name, e);
                    if (Array.IndexOf(CriticalPatches, patchType.Name) >= 0) StartupGuard.Fail(Log, "patch " + patchType.Name + " failed");
                }
            }
            LogPatchedMethods(harmony);
            Guard.Run("debug probes", MP3TogetherCommands.Sync);
            MissingFiles.CheckStartup();
            if (StartupGuard.SafeMode) {
                Log.LogError("mp3together: safe mode, a core patch failed and the earlier version is being restored.");
                StartCoroutine(MP3Controller.DeferredRegisterCommands());
                StartCoroutine(Updater.ShowNotice(Log, StartupGuard.Notice));
                return;
            }
            StartCoroutine(Updater.CheckForUpdate(Log));
            StartCoroutine(MP3Controller.DeferredRegisterCommands());
            StartCoroutine(StartupGuard.ConfirmHealthy(Log));
        }
        private static void LogPatchedMethods(Harmony harmony) {
            MP3TogetherPlugin.Debug.PatchedMethodsSummary(harmony.GetPatchedMethods().ToList());
        }
        public void Update() {
            MP3Controller.Tick();
        }
        public void OnDestroy() {
            Debug.SessionEnded("plugin destroyed");
        }
        internal static void DumpState() {
            Debug.StateDump(
                Krok.IsRunning,
                Krok.IsServer,
                Krok.IsClient,
                UIVerticalOffset.Value,
                UIOnTop.Value,
                ColoredButtons.Value,
                HostPluginCheck.CurrentStatus.ToString(),
                CustomMusicFolder.GetPath(),
                CustomMusicFolder.Scan().Count,
                LocalLibraryUI.HostGatedControls.Count,
                LocalLibraryUI.CurrentLibDropdown != null,
                MP3Controller.WasNetworkRunning
            );
        }
    }
}