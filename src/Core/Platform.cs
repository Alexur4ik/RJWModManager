using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace RJWModManager
{
    /// <summary>Everything that differs between Windows, Linux and macOS: paths, git, links, trash, opening files.</summary>
    public static class Platform
    {
        public static readonly bool IsWin = OperatingSystem.IsWindows();
        public static readonly bool IsMac = OperatingSystem.IsMacOS();
        public static readonly bool IsLinux = OperatingSystem.IsLinux();
        public static string Name
        {
            get { return (IsWin ? "Windows" : IsMac ? "macOS" : IsLinux ? "Linux" : "?") + " " + RuntimeInformation.OSArchitecture.ToString().ToLowerInvariant(); }
        }
        static string Home { get { return Environment.GetFolderPath(Environment.SpecialFolder.UserProfile); } }

        // ---------------- data folder ----------------
        /// <summary>Where settings, caches and logs live. Portable mode: a settings.json next to the program
        /// (or, on Windows, a writable program folder, as in 1.x) keeps everything there.</summary>
        public static string DefaultDataDir()
        {
            var app = U.AppDir;
            if (File.Exists(Path.Combine(app, "settings.json")) && Writable(app)) return app;
            if (IsWin)
            {
                if (Writable(app) && !app.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), StringComparison.OrdinalIgnoreCase)) return app;
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "RJWModManager");
            }
            if (IsMac) return Path.Combine(Home, "Library", "Application Support", "RJWModManager");
            var xdg = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
            return Path.Combine(string.IsNullOrEmpty(xdg) ? Path.Combine(Home, ".config") : xdg, "RJWModManager");
        }
        static bool Writable(string d)
        {
            try { var t = Path.Combine(d, ".w" + Environment.ProcessId); File.WriteAllText(t, ""); File.Delete(t); return true; }
            catch { return false; }
        }

        // ---------------- Steam / RimWorld paths ----------------
        public static List<string> SteamRoots()
        {
            var res = new List<string>();
            if (IsWin)
            {
                try
                {
                    foreach (var key in new[] { @"SOFTWARE\WOW6432Node\Valve\Steam", @"SOFTWARE\Valve\Steam" })
                        using (var k = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(key))
                            if (k != null && k.GetValue("InstallPath") != null) res.Add(k.GetValue("InstallPath").ToString());
                    using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam"))
                        if (k != null && k.GetValue("SteamPath") != null) res.Add(k.GetValue("SteamPath").ToString().Replace('/', '\\'));
                }
                catch { }
                res.Add(@"C:\Program Files (x86)\Steam");
            }
            else if (IsMac) res.Add(Path.Combine(Home, "Library", "Application Support", "Steam"));
            else
            {
                res.Add(Path.Combine(Home, ".steam", "steam"));
                res.Add(Path.Combine(Home, ".local", "share", "Steam"));
                res.Add(Path.Combine(Home, ".steam", "root"));
                res.Add(Path.Combine(Home, ".var", "app", "com.valvesoftware.Steam", ".local", "share", "Steam"));   // Flatpak
                res.Add(Path.Combine(Home, "snap", "steam", "common", ".local", "share", "Steam"));                 // Snap
            }
            return res.Where(Directory.Exists).Select(Full).Distinct(PathCmp).ToList();
        }
        public static List<string> SteamLibraries()
        {
            var res = new List<string>();
            foreach (var steam in SteamRoots())
            {
                res.Add(steam);
                try
                {
                    var vdf = FindCi(Path.Combine(steam, "steamapps"), "libraryfolders.vdf");
                    if (vdf != null)
                        foreach (Match m in Regex.Matches(File.ReadAllText(vdf), "\"path\"\\s+\"([^\"]+)\""))
                            res.Add(m.Groups[1].Value.Replace("\\\\", "\\"));
                }
                catch { }
            }
            if (IsWin) foreach (var drive in "CDEFGH") res.Add(drive + @":\SteamLibrary");
            return res.Where(Directory.Exists).Select(Full).Distinct(PathCmp).ToList();
        }
        /// <summary>The RimWorld folder: holds Mods, Data and Version.txt. On macOS that is inside RimWorldMac.app.</summary>
        public static string NormalizeGameDir(string g)
        {
            if (string.IsNullOrEmpty(g)) return g;
            if (IsMac || Directory.Exists(Path.Combine(g, "RimWorldMac.app")))
            {
                var app = Path.Combine(g, "RimWorldMac.app");
                if (Directory.Exists(app) && !Directory.Exists(Path.Combine(g, "Data")) && Directory.Exists(Path.Combine(app, "Data"))) return app;
            }
            return g;
        }
        public static string FindGameDir()
        {
            foreach (var lib in SteamLibraries())
            {
                var g = Path.Combine(lib, "steamapps", "common", "RimWorld");
                if (Directory.Exists(g)) return NormalizeGameDir(g);
            }
            // GOG / manual installs
            var guesses = new List<string>();
            if (IsWin) guesses.AddRange(new[] { @"C:\GOG Games\RimWorld", @"C:\Program Files (x86)\GOG Galaxy\Games\RimWorld", @"D:\GOG Games\RimWorld" });
            else if (IsMac) guesses.Add("/Applications/RimWorld");
            else guesses.AddRange(new[] { Path.Combine(Home, "GOG Games", "RimWorld"), Path.Combine(Home, "Games", "RimWorld") });
            foreach (var g in guesses) if (Directory.Exists(g)) return NormalizeGameDir(g);
            return null;
        }
        public static string FindWorkshopDir(string gameDir)
        {
            if (!string.IsNullOrEmpty(gameDir))
            {
                // <library>/steamapps/common/RimWorld[/RimWorldMac.app] → <library>/steamapps/workshop/content/294100
                var d = new DirectoryInfo(gameDir);
                while (d != null && !string.Equals(d.Name, "steamapps", StringComparison.OrdinalIgnoreCase)) d = d.Parent;
                if (d != null)
                {
                    var w = Path.Combine(d.FullName, "workshop", "content", "294100");
                    if (Directory.Exists(w)) return w;
                }
            }
            foreach (var lib in SteamLibraries())
            {
                var w = Path.Combine(lib, "steamapps", "workshop", "content", "294100");
                if (Directory.Exists(w)) return w;
            }
            return null;
        }
        /// <summary>RimWorld's Config folder (ModsConfig.xml). Native builds per system, plus the Windows build under Proton.</summary>
        public static string FindConfigDir()
        {
            const string sub = "Ludeon Studios/RimWorld by Ludeon Studios/Config";
            var c = new List<string>();
            if (IsWin) c.Add(Path.Combine(Home, "AppData", "LocalLow", "Ludeon Studios", "RimWorld by Ludeon Studios", "Config"));
            else if (IsMac) c.Add(Path.Combine(Home, "Library", "Application Support", "RimWorld", "Config"));
            else
            {
                c.Add(Path.Combine(Home, ".config", "unity3d", sub));
                foreach (var lib in SteamLibraries())
                    c.Add(Path.Combine(lib, "steamapps", "compatdata", "294100", "pfx", "drive_c", "users", "steamuser", "AppData", "LocalLow", sub));
            }
            return c.Select(x => x.Replace('/', Path.DirectorySeparatorChar)).FirstOrDefault(Directory.Exists);
        }

        // ---------------- git ----------------
        /// <summary>git that comes with the program (Windows build: git\cmd\git.exe next to it), else the system one.</summary>
        public static List<string> GitCandidates()
        {
            var r = new List<string>();
            var app = U.AppDir;
            if (IsWin)
            {
                r.Add(Path.Combine(app, "git", "cmd", "git.exe"));
                r.Add(Path.Combine(Settings.DataDir, "git", "cmd", "git.exe"));      // downloaded by the program (GitSetup)
                r.Add(Path.Combine(app, "git", "mingw64", "bin", "git.exe"));
            }
            else r.Add(Path.Combine(app, "git", "bin", "git"));
            foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
            {
                if (string.IsNullOrWhiteSpace(dir)) continue;
                r.Add(Path.Combine(dir.Trim('"'), IsWin ? "git.exe" : "git"));
            }
            if (IsWin)
            {
                r.Add(@"C:\Program Files\Git\cmd\git.exe"); r.Add(@"C:\Program Files (x86)\Git\cmd\git.exe");
                r.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Git", "cmd", "git.exe"));
            }
            else if (IsMac)
            {
                r.Add("/opt/homebrew/bin/git"); r.Add("/usr/local/bin/git");
                // /usr/bin/git is only a stub that opens the Xcode tools installer until they are installed
                if (Directory.Exists("/Library/Developer/CommandLineTools") || Directory.Exists("/Applications/Xcode.app")) r.Add("/usr/bin/git");
            }
            else { r.Add("/usr/bin/git"); r.Add("/usr/local/bin/git"); }
            return r.Distinct(PathCmp).ToList();
        }
        public static string GitInstallHint()
        {
            if (IsWin) return L.T("Git не найден. Установите Git for Windows: https://git-scm.com/download/win");
            if (IsMac) return L.T("Git не найден. Выполните в Терминале: xcode-select --install (или brew install git).");
            return L.T("Git не найден. Установите пакет git через менеджер пакетов (например: sudo apt install git, sudo dnf install git, sudo pacman -S git).");
        }

        // ---------------- links ----------------
        public static bool IsLink(string dir)
        {
            try
            {
                var di = new DirectoryInfo(dir);
                return di.Exists && ((di.Attributes & FileAttributes.ReparsePoint) != 0 || di.LinkTarget != null);
            }
            catch { return false; }
        }
        /// <summary>A folder link: a junction on Windows (no admin rights needed), a symlink elsewhere. Returns null or the error.</summary>
        public static string LinkDir(string link, string target)
        {
            try
            {
                if (IsWin)
                {
                    var j = Proc.Run("cmd.exe", "/c mklink /J " + Proc.Q(link) + " " + Proc.Q(target), null, 30000);
                    return j.Exit == 0 ? null : (j.Err ?? j.Out ?? "mklink").Trim();
                }
                Directory.CreateSymbolicLink(link, target);
                return null;
            }
            catch (Exception ex) { return ex.Message; }
        }
        /// <summary>Removes a link without touching what it points to.</summary>
        public static void Unlink(string dir)
        {
            if (IsWin) Directory.Delete(dir, false);
            else File.Delete(dir);          // a symlink to a directory is removed like a file on Unix
        }

        // ---------------- trash ----------------
        /// <summary>Moves a folder to the system Recycle Bin / Trash. Links are only unlinked. Returns null or the error.</summary>
        public static string Trash(string dir)
        {
            try
            {
                if (IsLink(dir)) { Unlink(dir); return null; }
                if (!Directory.Exists(dir) && !File.Exists(dir)) return null;
                if (IsWin) return WinRecycle(dir);
                if (IsMac) return MoveToFolder(dir, Path.Combine(Home, ".Trash"), null);
                return LinuxTrash(dir);
            }
            catch (Exception ex) { return ex.Message; }
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct SHFILEOPSTRUCT
        {
            public IntPtr hwnd; public uint wFunc;
            [MarshalAs(UnmanagedType.LPWStr)] public string pFrom;
            [MarshalAs(UnmanagedType.LPWStr)] public string pTo;
            public ushort fFlags; public int fAnyOperationsAborted; public IntPtr hNameMappings;
            [MarshalAs(UnmanagedType.LPWStr)] public string lpszProgressTitle;
        }
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHFileOperation(ref SHFILEOPSTRUCT op);
        static string WinRecycle(string path)
        {
            const uint FO_DELETE = 3; const ushort FOF_SILENT = 0x4, FOF_NOCONFIRMATION = 0x10, FOF_ALLOWUNDO = 0x40, FOF_NOERRORUI = 0x400;
            var op = new SHFILEOPSTRUCT { wFunc = FO_DELETE, pFrom = Path.GetFullPath(path) + "\0\0", fFlags = (ushort)(FOF_ALLOWUNDO | FOF_NOCONFIRMATION | FOF_SILENT | FOF_NOERRORUI) };
            int r = SHFileOperation(ref op);
            if (r != 0) return "SHFileOperation 0x" + r.ToString("X");
            if (op.fAnyOperationsAborted != 0) return L.T("операция прервана");
            return Directory.Exists(path) ? L.T("папка не ушла в Корзину (возможно, она слишком большая для Корзины)") : null;
        }
        /// <summary>freedesktop.org trash: ~/.local/share/Trash/{files,info}; gio is used when it is installed.</summary>
        static string LinuxTrash(string path)
        {
            var gio = new[] { "/usr/bin/gio", "/bin/gio" }.FirstOrDefault(File.Exists);
            if (gio != null)
            {
                var r = Proc.Run(gio, "trash " + Proc.Q(path), null, 60000);
                if (r.Exit == 0 && !Directory.Exists(path)) return null;
                Log.D("gio trash не сработал: " + r.Err);
            }
            var xdg = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
            var home = Path.Combine(string.IsNullOrEmpty(xdg) ? Path.Combine(Home, ".local", "share") : xdg, "Trash");
            var full = Path.GetFullPath(path).TrimEnd('/');
            Func<string, bool, string> into = (trash, relative) =>
            {
                var mount = relative ? Path.GetDirectoryName(trash) : null;
                var p = relative && full.StartsWith(mount + "/") ? full.Substring(mount.Length + 1) : full;
                var info = "[Trash Info]\nPath=" + Uri.EscapeDataString(p).Replace("%2F", "/") + "\nDeletionDate=" + DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss") + "\n";
                return MoveToFolder(path, Path.Combine(trash, "files"), name => { Directory.CreateDirectory(Path.Combine(trash, "info")); File.WriteAllText(Path.Combine(trash, "info", name + ".trashinfo"), info); });
            };
            if (SameDevice(full, Home)) return into(home, false);
            // another drive: its own trash, <mount>/.Trash-<uid> (freedesktop.org spec), which file managers show too
            var mountPoint = MountOf(full);
            if (mountPoint != null)
            {
                var err = into(Path.Combine(mountPoint, ".Trash-" + Uid()), true);
                if (err == null) return null;
                Log.D("Корзина диска недоступна: " + err);
            }
            return into(home, false);
        }
        static string Stat(string fmt, string path) { var r = Proc.Run("stat", "-c " + fmt + " " + Proc.Q(path), null, 10000); return r.Exit == 0 ? (r.Out ?? "").Trim() : null; }
        static bool SameDevice(string a, string b) { var x = Stat("%d", a); return x != null && x == Stat("%d", b); }
        static string MountOf(string path)
        {
            var r = Proc.Run("df", "--output=target " + Proc.Q(path), null, 10000);
            if (r.Exit != 0) return null;
            var lines = (r.Out ?? "").Split('\n').Select(l => l.Trim()).Where(l => l != "").ToList();
            return lines.Count >= 2 ? lines[1] : null;
        }
        static string Uid() { var r = Proc.Run("id", "-u", null, 5000); return r.Exit == 0 ? (r.Out ?? "").Trim() : "0"; }
        static string MoveToFolder(string path, string folder, Action<string> afterName)
        {
            Directory.CreateDirectory(folder);
            var name = Path.GetFileName(path.TrimEnd('/', '\\')); var n = name; int i = 2;
            while (Directory.Exists(Path.Combine(folder, n)) || File.Exists(Path.Combine(folder, n))) n = name + " " + i++;
            try { Directory.Move(path, Path.Combine(folder, n)); }
            catch (IOException ex) { return L.T("не удалось переместить в корзину (другой диск?): ") + ex.Message; }
            if (afterName != null) try { afterName(n); } catch { }
            return null;
        }

        // ---------------- opening things ----------------
        public static void Open(string pathOrUrl)
        {
            if (string.IsNullOrEmpty(pathOrUrl)) return;
            try
            {
                if (IsWin) Process.Start(new ProcessStartInfo(pathOrUrl) { UseShellExecute = true });
                else if (IsMac) Process.Start("open", Quote(pathOrUrl));
                else Process.Start("xdg-open", Quote(pathOrUrl));
            }
            catch (Exception ex) { Log.E("Открыть " + pathOrUrl, ex); }
        }
        static string Quote(string s) { return "\"" + s.Replace("\"", "\\\"") + "\""; }

        // ---------------- paths ----------------
        public static readonly StringComparer PathCmp = IsLinux ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase;
        public static readonly StringComparison PathCmpKind = IsLinux ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        static string Full(string p) { try { return Path.GetFullPath(p).TrimEnd(Path.DirectorySeparatorChar); } catch { return p; } }

        /// <summary>Case-insensitive lookup of a child file or folder: mods made on Windows often use "about/about.xml",
        /// "patches", "Textures" in any case, which matters on Linux.</summary>
        public static string FindCi(string dir, string name)
        {
            if (string.IsNullOrEmpty(dir)) return null;
            var p = Path.Combine(dir, name);
            if (File.Exists(p) || Directory.Exists(p)) return p;
            if (!IsLinux || !Directory.Exists(dir)) return null;
            try { return Directory.EnumerateFileSystemEntries(dir).FirstOrDefault(e => string.Equals(Path.GetFileName(e), name, StringComparison.OrdinalIgnoreCase)); }
            catch { return null; }
        }
        /// <summary>FindCi for a relative path like "About/About.xml".</summary>
        public static string FindCiPath(string dir, params string[] parts)
        {
            var cur = dir;
            foreach (var p in parts) { cur = FindCi(cur, p); if (cur == null) return null; }
            return cur;
        }
    }
}
