using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;

namespace RJWModManager
{
    /// <summary>
    /// Subscribing / unsubscribing Workshop items through the running Steam client, the same way the game does it.
    /// Uses the steam_api library that ships inside the game folder (nothing from Valve is bundled with this program)
    /// and talks to it through Steam's flat C API. The work happens in a short-lived child process
    /// (RJWModManager --steam …), so Steam shows "playing RimWorld" only for those few seconds.
    /// </summary>
    public static unsafe class SteamBridge
    {
        public class OpResult { public bool Ok; public string Error; public Dictionary<ulong, string> Items = new Dictionary<ulong, string>(); }

        // ---------------- parent side ----------------
        /// <summary>op: subscribe | unsubscribe. Runs the child process and parses its answer.</summary>
        public static OpResult Run(string gameDir, string op, IEnumerable<ulong> ids)
        {
            var res = new OpResult();
            var lib = FindLibrary(gameDir);
            if (lib == null) { res.Error = L.T("в папке игры нет библиотеки Steam (steam_api) — это не Steam-версия или Windows-версия под Proton"); return res; }
            var exe = Environment.ProcessPath;
            if (string.IsNullOrEmpty(exe)) { res.Error = "ProcessPath"; return res; }
            var psi = new ProcessStartInfo(exe) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
            if (Path.GetFileNameWithoutExtension(exe).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
                psi.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory, "RJWModManager.dll"));     // debug build
            psi.ArgumentList.Add("--steam"); psi.ArgumentList.Add(op); psi.ArgumentList.Add(lib);
            psi.ArgumentList.Add(string.Join(",", ids));
            Log.W("Steam: " + op + " " + string.Join(",", ids) + " через " + lib);
            try
            {
                using (var p = Process.Start(psi))
                {
                    var outText = p.StandardOutput.ReadToEnd(); var err = p.StandardError.ReadToEnd();
                    if (!p.WaitForExit(120000)) { try { p.Kill(); } catch { } res.Error = L.T("Steam не ответил за 2 минуты"); return res; }
                    foreach (var line in outText.Split('\n').Select(l => l.Trim()).Where(l => l != ""))
                    {
                        Log.D("Steam> " + line);
                        var parts = line.Split(new[] { ' ' }, 3);
                        ulong id;
                        if (parts[0] == "ERROR") res.Error = line.Substring(6);
                        else if (parts.Length >= 2 && ulong.TryParse(parts[1], out id)) res.Items[id] = parts[0] + (parts.Length > 2 ? " " + parts[2] : "");
                    }
                    if (!string.IsNullOrWhiteSpace(err)) Log.D("Steam stderr: " + err.Trim());
                    res.Ok = res.Error == null;
                }
            }
            catch (Exception ex) { Log.E("Steam", ex); res.Error = ex.Message; }
            return res;
        }

        /// <summary>steam_api from the game's own folder (Windows dll / Linux so / macOS dylib in the .app).</summary>
        public static string FindLibrary(string gameDir)
        {
            if (string.IsNullOrEmpty(gameDir) || !Directory.Exists(gameDir)) return null;
            string want = Platform.IsWin ? (Environment.Is64BitProcess ? "steam_api64.dll" : "steam_api.dll") : Platform.IsMac ? "libsteam_api.dylib" : "libsteam_api.so";
            var root = gameDir;
            if (Platform.IsMac && !root.EndsWith(".app", StringComparison.OrdinalIgnoreCase) && Directory.Exists(Path.Combine(root, "RimWorldMac.app"))) root = Path.Combine(root, "RimWorldMac.app");
            try
            {
                var opts = new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 7, MatchCasing = MatchCasing.CaseInsensitive, IgnoreInaccessible = true };
                var found = Directory.EnumerateFiles(root, want, opts).ToList();
                // 64-bit first (Unity puts it in Plugins/x86_64)
                return found.OrderByDescending(f => f.Contains("x86_64") || f.Contains("64")).FirstOrDefault();
            }
            catch { return null; }
        }

        public static string WorkshopUrl(string id) { return "https://steamcommunity.com/sharedfiles/filedetails/?id=" + id; }
        /// <summary>Steam's own page for the item (opens in the Steam client).</summary>
        public static string ClientUrl(string id) { return "steam://url/CommunityFilePage/" + id; }

        /// <summary>Workshop id from a dependency's steamWorkshopUrl (…/filedetails/?id=123 or steam://url/CommunityFilePage/123).</summary>
        public static string IdFromUrl(string url)
        {
            if (string.IsNullOrEmpty(url)) return null;
            var m = System.Text.RegularExpressions.Regex.Match(url, @"(?:[?&]id=|CommunityFilePage/)(\d{5,})");
            return m.Success ? m.Groups[1].Value : null;
        }

        // ---------------- child side: RJWModManager --steam <op> <library> <ids> ----------------
        const uint StateSubscribed = 1, StateInstalled = 4, StateDownloading = 16, StateDownloadPending = 32;

        public static int ChildMain(string[] a)
        {
            if (a.Length < 4) { Console.WriteLine("ERROR usage"); return 2; }
            string op = a[1], lib = a[2];
            var ids = a[3].Split(',').Select(x => { ulong v; return ulong.TryParse(x.Trim(), out v) ? v : 0; }).Where(v => v != 0).ToList();
            Environment.SetEnvironmentVariable("SteamAppId", GameLauncher.AppId);
            Environment.SetEnvironmentVariable("SteamGameId", GameLauncher.AppId);
            IntPtr h;
            try { h = NativeLibrary.Load(lib); }
            catch (Exception ex) { Console.WriteLine("ERROR " + L.T("библиотека Steam не загрузилась: ") + ex.Message); return 1; }
            try
            {
                if (!Init(h, out var why)) { Console.WriteLine("ERROR " + why); return 1; }
                try
                {
                    var ugc = Ugc(h);
                    if (ugc == IntPtr.Zero) { Console.WriteLine("ERROR " + L.T("эта версия библиотеки Steam не поддерживается (нет ISteamUGC)")); return 1; }
                    var run = (delegate* unmanaged[Cdecl]<void>)Export(h, "SteamAPI_RunCallbacks");
                    var state = (delegate* unmanaged[Cdecl]<IntPtr, ulong, uint>)Export(h, "SteamAPI_ISteamUGC_GetItemState");
                    var sub = (delegate* unmanaged[Cdecl]<IntPtr, ulong, ulong>)Export(h, "SteamAPI_ISteamUGC_SubscribeItem");
                    var unsub = (delegate* unmanaged[Cdecl]<IntPtr, ulong, ulong>)Export(h, "SteamAPI_ISteamUGC_UnsubscribeItem");
                    if (state == null || sub == null || unsub == null) { Console.WriteLine("ERROR " + L.T("в библиотеке Steam нет нужных функций")); return 1; }
                    bool want = op == "subscribe";
                    foreach (var id in ids) { var call = want ? sub(ugc, id) : unsub(ugc, id); if (call == 0) Console.WriteLine("FAIL " + id + " " + L.T("Steam отклонил запрос")); }
                    // wait until Steam reflects the new state of every item (or 40 s)
                    var sw = Stopwatch.StartNew(); var left = new HashSet<ulong>(ids);
                    while (left.Count > 0 && sw.ElapsedMilliseconds < 40000)
                    {
                        if (run != null) run();
                        foreach (var id in left.ToList())
                        {
                            bool subscribed = (state(ugc, id) & StateSubscribed) != 0;
                            if (subscribed == want) { Console.WriteLine("OK " + id + " " + (want ? "subscribed" : "unsubscribed")); left.Remove(id); }
                        }
                        Thread.Sleep(200);
                    }
                    foreach (var id in left) Console.WriteLine("FAIL " + id + " " + L.T("Steam не подтвердил за 40 с"));
                    return 0;
                }
                finally
                {
                    var shut = (delegate* unmanaged[Cdecl]<void>)Export(h, "SteamAPI_Shutdown");
                    if (shut != null) shut();
                }
            }
            catch (Exception ex) { Console.WriteLine("ERROR " + ex.Message); return 1; }
        }

        static void* Export(IntPtr h, string name) { IntPtr p; return NativeLibrary.TryGetExport(h, name, out p) ? (void*)p : null; }

        /// <summary>SteamAPI_InitFlat (SDK 1.59+) or the older SteamAPI_Init.</summary>
        static bool Init(IntPtr h, out string why)
        {
            why = null;
            var isRunning = (delegate* unmanaged[Cdecl]<byte>)Export(h, "SteamAPI_IsSteamRunning");
            if (isRunning != null && isRunning() == 0) { why = L.T("Steam не запущен — запустите Steam и войдите в аккаунт"); return false; }
            var flat = (delegate* unmanaged[Cdecl]<byte*, int>)Export(h, "SteamAPI_InitFlat");
            if (flat != null)
            {
                var buf = stackalloc byte[1024];
                int r = flat(buf);
                if (r == 0) return true;
                why = L.T("Steam не подключился: ") + Marshal.PtrToStringUTF8((IntPtr)buf) + " (" + r + ")";
                return false;
            }
            var init = (delegate* unmanaged[Cdecl]<byte>)Export(h, "SteamAPI_Init");
            if (init == null) { why = L.T("в библиотеке Steam нет SteamAPI_Init"); return false; }
            if (init() != 0) return true;
            why = L.T("Steam не подключился (запущен ли Steam и куплена ли игра на этом аккаунте?)");
            return false;
        }
        static IntPtr Ugc(IntPtr h)
        {
            for (int v = 25; v >= 12; v--)
            {
                var f = (delegate* unmanaged[Cdecl]<IntPtr>)Export(h, "SteamAPI_SteamUGC_v0" + v.ToString("00"));
                if (f != null) { var p = f(); if (p != IntPtr.Zero) return p; }
            }
            return IntPtr.Zero;
        }
    }
}
