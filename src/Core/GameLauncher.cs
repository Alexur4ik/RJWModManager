using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;

namespace RJWModManager
{
    /// <summary>
    /// Starts RimWorld: through Steam (steam -applaunch 294100) or directly from the game folder (GOG, DRM-free,
    /// any copy). «Auto» goes through Steam only when the game lives in a Steam library.
    /// </summary>
    public static class GameLauncher
    {
        public const string AppId = "294100";
        public static readonly string[] Modes = { "auto", "steam", "direct" };

        public static bool IsSteamCopy(string gameDir)
        {
            if (string.IsNullOrEmpty(gameDir)) return false;
            var p = gameDir.Replace('\\', '/').ToLowerInvariant();
            return p.Contains("/steamapps/common/");
        }

        /// <summary>The game's executable in its folder, per system (on macOS the .app bundle).</summary>
        public static string FindExe(string gameDir)
        {
            if (string.IsNullOrEmpty(gameDir) || !Directory.Exists(gameDir)) return null;
            var root = gameDir;
            // NormalizeGameDir points at RimWorldMac.app on macOS; the bundle itself is what gets opened
            if (root.EndsWith(".app", StringComparison.OrdinalIgnoreCase)) return root;
            string[] names;
            if (Platform.IsWin) names = new[] { "RimWorldWin64.exe", "RimWorldWin.exe" };
            else if (Platform.IsMac) names = new[] { "RimWorldMac.app" };
            else names = new[] { "RimWorldLinux", "start_RimWorld.sh", "RimWorldWin64.exe" };
            foreach (var n in names) { var f = Platform.FindCi(root, n); if (f != null) return f; }
            return null;
        }

        static string SteamExe()
        {
            if (Platform.IsWin)
                foreach (var r in Platform.SteamRoots()) { var e = Path.Combine(r, "steam.exe"); if (File.Exists(e)) return e; }
            if (Platform.IsLinux)
                foreach (var e in new[] { "/usr/bin/steam", "/usr/games/steam", "/usr/local/bin/steam" }) if (File.Exists(e)) return e;
            return null;
        }

        /// <summary>Returns null on success, else the error text.</summary>
        public static string Launch(string gameDir, string mode, string args, string customExe)
        {
            args = (args ?? "").Trim();
            bool steam = mode == "steam" || (mode != "direct" && IsSteamCopy(gameDir) && string.IsNullOrEmpty(customExe));
            try
            {
                if (steam)
                {
                    var exe = SteamExe();
                    if (exe != null)
                    {
                        Start(exe, "-applaunch " + AppId + (args != "" ? " " + args : ""));
                        Log.W("Запуск через Steam: " + exe + " -applaunch " + AppId + " " + args);
                        return null;
                    }
                    if (Platform.IsLinux && File.Exists("/usr/bin/flatpak") && Directory.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".var", "app", "com.valvesoftware.Steam")))
                    {
                        Start("/usr/bin/flatpak", "run com.valvesoftware.Steam -applaunch " + AppId + (args != "" ? " " + args : ""));
                        Log.W("Запуск через Steam (Flatpak)");
                        return null;
                    }
                    // the URL handler works everywhere Steam is installed, but cannot pass parameters
                    Platform.Open("steam://rungameid/" + AppId);
                    Log.W("Запуск через steam://rungameid/" + AppId + (args != "" ? " (параметры запуска так не передаются — укажите их в свойствах игры в Steam)" : ""));
                    return null;
                }
                var target = !string.IsNullOrEmpty(customExe) ? customExe : FindExe(gameDir);
                if (target == null || (!File.Exists(target) && !Directory.Exists(target)))
                    return L.T("Не найден исполняемый файл игры в ") + gameDir + L.T(". Укажите его в настройках («Запуск игры»).");
                if (Platform.IsMac && target.EndsWith(".app", StringComparison.OrdinalIgnoreCase))
                    Start("/usr/bin/open", "-a " + Proc.Q(target) + (args != "" ? " --args " + args : ""));
                else if (Platform.IsLinux && target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                    return L.T("Это Windows-версия игры — на Linux её запускают через Steam (Proton). Выберите в настройках запуск через Steam.");
                else
                {
                    if (!Platform.IsWin) EnsureExecutable(target);
                    Start(target, args, Path.GetDirectoryName(target));
                }
                Log.W("Запуск напрямую: " + target + " " + args);
                return null;
            }
            catch (Exception ex) { Log.E("Запуск игры", ex); return ex.Message; }
        }

        static void Start(string exe, string args, string workDir = null)
        {
            var psi = new ProcessStartInfo(exe, args ?? "") { UseShellExecute = false };
            if (workDir != null) psi.WorkingDirectory = workDir;
            Process.Start(psi);
        }
        static void EnsureExecutable(string f)
        {
            try
            {
                var m = File.GetUnixFileMode(f);
                if ((m & UnixFileMode.UserExecute) == 0) File.SetUnixFileMode(f, m | UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute);
            }
            catch { }
        }
    }
}
