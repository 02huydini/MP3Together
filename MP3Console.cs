using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Together;

namespace MP3Together {
    internal static class MP3Console {
        internal static readonly List<string> PendingIdHints = new List<string> { "list" };
        private static List<string> L(params string[] values) {
            return new List<string>(values);
        }
        private static Dictionary<int, List<string>> Fill(params List<string>[] lists) {
            var fill = new Dictionary<int, List<string>>();
            for (int i = 0; i < lists.Length; i++) {
                if (lists[i] != null) fill[i] = lists[i];
            }
            return fill;
        }
        private static ValueTuple<string, string> Arg(string shortDesc, string longDesc) {
            return new ValueTuple<string, string>(shortDesc, longDesc);
        }
        private static void Add(string name, string help, Action<string[]> run, Dictionary<int, List<string>> fill, params ValueTuple<string, string>[] arguments) {
            try {
                ConsoleCommands.Add(name, help, run, fill, arguments);
            } catch (Exception e) {
                CrashLog.Capture("command " + name, e);
            }
        }
        internal static void RegisterAll() {
            Add("MP3version", "Version controls.", VersionCommand, Fill(L("check", "status", "revert")),
                Arg("string id", "action"));
            Add("MP3autoUpdate", "Toggle auto updater.", AutoUpdateCommand, null,
                Arg("bool", "Toggle auto updater."));
            if (StartupGuard.SafeMode) return;
            Add("MP3cleanMemory", "Frees memory holds on your device.", delegate (string[] args) {
                MemoryCleaner.Run();
            }, null);
            Add("MP3debugMode", "Debug mode.", MP3TogetherCommands.ModeCommand, Fill(L("true", "false", "config")),
                Arg("string", "Debug mode."));
            Add("MP3debugProbe", "Probe log mode.", MP3TogetherCommands.ProbeCommand, null,
                Arg("bool", "Probe log mode."));
            Add("MP3debug", "Debug controls.", MP3TogetherCommands.DebugCommand, Fill(L("audio", "clips", "status", "total", "state")),
                Arg("string id", "Debug controls."));
            if (!Krok.Installed) return;
            Add("MP3mute", "Mute controls.", MP3ConsoleKrok.Mute, Fill(L("mute", "request")),
                Arg("string id", "Mute controls."),
                Arg("player", "Player."),
                Arg("bool", "State."));
            Add("MP3mutePending", "Answer a pending mute request.", MP3ConsoleKrok.MutePending, Fill(PendingIdHints, L("accept", "reject")),
                Arg("string id", "List of pending requests."),
                Arg("string id", "Accept or reject."));
            Add("MP3load", "Load controls.", MP3ConsoleKrok.Load, Fill(L("request")),
                Arg("string id", "Request (ask for a music load)"));
            Add("MP3stop", "Stop controls.", MP3ConsoleKrok.Stop, Fill(L("song", "load")),
                Arg("string id", "Stop controls."),
                Arg("player", "Player."),
                Arg("bool", "State."));
        }
        private static void VersionCommand(string[] args) {
            string what = args != null && args.Length > 1 ? args[1].ToLowerInvariant() : "check";
            if (what == "status") Updater.Info(Updater.VersionText());
            else if (what == "check") MP3TogetherPlugin.Instance.StartCoroutine(Updater.ManualCheck(MP3TogetherPlugin.Log));
            else if (what == "revert") Updater.Revert(MP3TogetherPlugin.Log);
            else ConsoleOut.Error("mp3together: usage: MP3version [check|status|revert]");
        }
        private static void AutoUpdateCommand(string[] args) {
            bool enable = !Updater.AutoEnabled;
            if (args != null && args.Length > 1) {
                string arg = args[1].ToLowerInvariant();
                if (arg == "on" || arg == "true" || arg == "1") enable = true;
                else if (arg == "off" || arg == "false" || arg == "0") enable = false;
            }
            ConsoleOut.Info("mp3together: " + Updater.SetAuto(enable));
        }
    }
    internal static class MP3ConsoleKrok {
        private static bool TryBool(string text, out bool value) {
            string t = text.ToLowerInvariant();
            value = t == "true" || t == "on" || t == "1" || t == "yes";
            return value || t == "false" || t == "off" || t == "0" || t == "no";
        }
        private static ScavPlayer Resolve(string query, out string problem) {
            problem = null;
            List<ScavPlayer> found = null;
            try {
                found = Con.GetPlayersForCommand(query, ScavPlayer.LocalPlayer, true, true, null);
            } catch (Exception) { }
            if (found != null && found.Count > 0 && found[0] != null) return found[0];
            problem = "no player matches \"" + query + "\".";
            return null;
        }
        private static ScavPlayer Target(string[] args, int first, string usage, bool allowBool, bool hostOnly, out bool? value) {
            value = null;
            if (hostOnly ? !Krok.IsServer : !Krok.IsRunning) {
                Msg.Error(hostOnly ? "mp3together: only Host can run this." : "mp3together: this command needs a running session.");
                return null;
            }
            if (args == null || args.Length <= first) {
                Msg.Log("mp3together: usage: " + usage);
                return null;
            }
            int end = args.Length;
            bool parsed;
            if (allowBool && args.Length > first + 1 && TryBool(args[end - 1], out parsed)) {
                value = parsed;
                end--;
            }
            string problem;
            ScavPlayer target = Resolve(string.Join(" ", args, first, end - first).Trim(), out problem);
            if (target == null) {
                Msg.Error("mp3together: " + problem);
                return null;
            }
            return target;
        }
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void Mute(string[] args) {
            string action = args != null && args.Length > 1 ? args[1].ToLowerInvariant() : "";
            bool? value;
            if (action == "mute") {
                ScavPlayer target = Target(args, 2, "MP3mute mute <player> [true|false]", true, true, out value);
                if (target != null) MuteList.ApplyMute(target, value.HasValue ? value.Value : !MuteList.IsMuted(target.playerId));
            } else if (action == "request") {
                ScavPlayer target = Target(args, 2, "MP3mute request <player>", false, false, out value);
                if (target != null) MuteList.AskHostToMute(target);
            } else {
                Msg.Log("mp3together: usage: MP3mute mute|request <player> [true|false], MP3mutePending list, MP3mutePending <ID> accept|reject");
            }
        }
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void MutePending(string[] args) {
            if (!Krok.IsServer) {
                Msg.Error("mp3together: only Host can run this.");
                return;
            }
            string sub = args != null && args.Length > 1 ? args[1].ToLowerInvariant() : "";
            if (sub == "list") {
                MuteList.ListPending();
                return;
            }
            string choice = args.Length > 2 ? args[2].ToLowerInvariant() : "";
            int id;
            if (!int.TryParse(sub, out id) || (choice != "accept" && choice != "reject")) {
                Msg.Log("mp3together: usage: MP3mutePending list, MP3mutePending <ID> accept|reject");
                return;
            }
            MuteList.AnswerPending(id, choice == "accept");
        }
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void Stop(string[] args) {
            string action = args != null && args.Length > 1 ? args[1].ToLowerInvariant() : "";
            bool? value;
            if (action == "song") {
                ScavPlayer target = Target(args, 2, "MP3stop song <player>", false, true, out value);
                if (target != null) MuteList.StopPlayer(target);
            } else if (action == "load") {
                ScavPlayer target = Target(args, 2, "MP3stop load <player> [true|false]", true, true, out value);
                if (target != null) MuteList.SetSongLoadBlocked(target, value.HasValue ? value.Value : !MuteList.IsSongLoadBlocked(target.playerId));
            } else {
                Msg.Log("mp3together: usage: MP3stop song <player>, MP3stop load <player> [true|false]");
            }
        }
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void Load(string[] args) {
            KrokBridge.RequestLoad();
        }
    }
}