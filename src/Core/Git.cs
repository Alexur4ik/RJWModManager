using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace RJWModManager
{
    public static class Git
    {
        public static string Exe = "git";
        static bool? available;

        public static bool Available
        {
            get
            {
                if (available == null)
                {
                    ProcResult r = null;
                    // a path set in the settings wins; then git shipped with the program; then the system one
                    var tries = new List<string>();
                    if (Exe != "git") tries.Add(Exe);
                    tries.AddRange(Platform.GitCandidates().Where(File.Exists));
                    foreach (var c in tries.Distinct())
                    {
                        r = Proc.Run(c, "--version", null, 15000);
                        if (r.Exit == 0) { Exe = c; break; }
                    }
                    available = r != null && r.Exit == 0;
                    Bundled = available.Value && (Exe.StartsWith(U.AppDir, Platform.PathCmpKind) || Exe.StartsWith(Settings.DataDir, Platform.PathCmpKind));
                    Log.W(available.Value ? "git: " + (r.Out ?? "").Trim() + " (" + Exe + ")" : "git не найден — обновление и установка недоступны. " + Platform.GitInstallHint());
                }
                return available.Value;
            }
        }
        public static bool Bundled;
        /// <summary>Set when git itself is broken (a damaged DLL, wrong architecture): every network command would fail the same way.</summary>
        public static string Broken;
        static readonly Regex brokenRx = new Regex(@"failed to load library|LoadLibraryExW|remote helper '?https?'? aborted|0xc000012f|0xc000007b|0xc0000135|not a valid Win32|не является приложением Win32|не предназначена для выполнения", RegexOptions.IgnoreCase);
        public static bool LooksBroken(string err) { return !string.IsNullOrEmpty(err) && brokenRx.IsMatch(err); }
        public static void Reset(string exe) { Exe = string.IsNullOrWhiteSpace(exe) ? "git" : exe; available = null; }

        public static ProcResult Run(string dir, string args, int timeout = 600000)
        {
            return Proc.Run(Exe, "-c core.quotepath=off -c safe.directory=* " + args, dir, timeout);
        }

        // ---- fast, read-only info straight from .git files ----
        public static void FillInfo(IEnumerable<Mod> mods)
        {
            foreach (var m in mods)
            {
                try { ReadInfo(m); } catch (Exception ex) { m.GitState = L.T("ошибка чтения .git: ") + ex.Message; }
            }
        }

        static string FindGitDir(string dir, out string top)
        {
            top = null;
            var d = new DirectoryInfo(dir);
            for (int i = 0; i < 3 && d != null; i++, d = d.Parent)
            {
                var g = Path.Combine(d.FullName, ".git");
                if (Directory.Exists(g)) { top = d.FullName; return g; }
                if (File.Exists(g))
                {
                    var t = File.ReadAllText(g).Trim();
                    if (t.StartsWith("gitdir:"))
                    {
                        var p = t.Substring(7).Trim();
                        if (!Path.IsPathRooted(p)) p = Path.GetFullPath(Path.Combine(d.FullName, p));
                        top = d.FullName; return p;
                    }
                }
                // never climb into Mods / workshop / game folders themselves
                if (i == 0 && d.Parent != null)
                {
                    var pn = d.Parent.Name.ToLowerInvariant();
                    if (pn == "mods" || pn == "294100") break;
                }
            }
            return null;
        }

        static void ReadInfo(Mod m)
        {
            string top; var gd = FindGitDir(m.Folder, out top);
            if (gd == null)
            {
                // junction to a repo kept elsewhere (installs with subdir)
                if (Platform.IsLink(m.Folder) && Available)
                {
                    var r = Run(m.Folder, "rev-parse --show-toplevel --absolute-git-dir", 20000);
                    if (r.Exit == 0)
                    {
                        var ls = r.Out.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                        if (ls.Length >= 2) { top = ls[0].Trim(); gd = ls[1].Trim(); }
                    }
                }
                if (gd == null) return;
            }
            m.IsGit = true; m.GitDir = gd; m.GitTop = top;
            var head = File.ReadAllText(Path.Combine(gd, "HEAD")).Trim();
            if (head.StartsWith("ref:"))
            {
                var rf = head.Substring(4).Trim();
                m.Branch = rf.StartsWith("refs/heads/") ? rf.Substring(11) : rf;
                m.Head = ReadRef(gd, rf);
            }
            else { m.Detached = true; m.Head = head; }      // e.g. mods installed by Libidinous Loader: commit checked out directly
            var cfg = Path.Combine(gd, "config");
            if (!File.Exists(cfg) && File.Exists(Path.Combine(gd, "commondir")))
                cfg = Path.Combine(Path.GetFullPath(Path.Combine(gd, File.ReadAllText(Path.Combine(gd, "commondir")).Trim())), "config");
            if (File.Exists(cfg))
            {
                var txt = File.ReadAllText(cfg);
                var mm = Regex.Match(txt, @"\[remote ""origin""\][^\[]*?url\s*=\s*(\S+)", RegexOptions.Singleline);
                if (!mm.Success) mm = Regex.Match(txt, @"\[remote ""[^""]+""\][^\[]*?url\s*=\s*(\S+)", RegexOptions.Singleline);
                if (mm.Success) m.Remote = mm.Groups[1].Value.Trim();
                if (m.Detached)
                {   // the branch the clone was made from is still recorded in config ([branch "main"] merge = refs/heads/main)
                    var bm = Regex.Match(txt, @"\[branch ""([^""]+)""\][^\[]*?merge\s*=\s*refs/heads/(\S+)", RegexOptions.Singleline);
                    if (!bm.Success) bm = Regex.Match(txt, @"\[branch ""([^""]+)""\]");
                    m.Branch = bm.Success ? (bm.Groups.Count > 2 && bm.Groups[2].Success ? bm.Groups[2].Value : bm.Groups[1].Value) : null;
                }
            }
            m.GitState = m.Remote == null ? L.T("git без remote") : L.T("не проверено");
            ReadReflog(m, gd);
        }

        /// <summary>
        /// .git/logs/HEAD records every clone / reset / checkout with a unix time. The first entry is when the mod was
        /// cloned; a later entry more than 10 minutes after it is the last update.
        /// </summary>
        static void ReadReflog(Mod m, string gd)
        {
            try
            {
                var p = Path.Combine(gd, "logs", "HEAD");
                if (!File.Exists(p)) return;
                DateTime? first = null, last = null;
                foreach (var line in File.ReadAllLines(p))
                {
                    var mm = Regex.Match(line, @"> (\d{9,11}) [+-]\d{4}\t");
                    if (!mm.Success) continue;
                    var t = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(long.Parse(mm.Groups[1].Value)).ToLocalTime();
                    if (first == null) first = t; last = t;
                }
                if (first != null && (m.Added == null || first < m.Added)) m.Added = first;
                if (first != null && last != null && last.Value > first.Value.AddMinutes(10)) m.Updated = last;
                else if (first != null) m.Updated = null;    // only the clone itself: never updated
            }
            catch { }
        }

        static string ReadRef(string gd, string rf)
        {
            var p = Path.Combine(gd, rf.Replace('/', Path.DirectorySeparatorChar));
            if (File.Exists(p)) return File.ReadAllText(p).Trim();
            var pr = Path.Combine(gd, "packed-refs");
            if (File.Exists(pr))
                foreach (var l in File.ReadAllLines(pr))
                {
                    var parts = l.Split(' ');
                    if (parts.Length == 2 && parts[1].Trim() == rf) return parts[0].Trim();
                }
            return null;
        }

        // ---- network: compare HEAD with remote branch tip (read-only) ----
        public static void CheckUpdates(List<Mod> mods, Action<Mod> done, CancellationToken ct)
        {
            if (!Available) return;
            Broken = null; int brokenHits = 0;
            using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
            // 8 git processes at a time: more makes Windows (and antivirus scanning each git.exe start) sluggish
            var opts = new ParallelOptions { MaxDegreeOfParallelism = 8, CancellationToken = stop.Token };
            try
            {
                Parallel.ForEach(mods.Where(x => x.IsGit && x.Remote != null), opts, m =>
                {
                    string br = m.Branch;
                    // no known branch (detached clone without branch record): compare with the server's default branch
                    var r = string.IsNullOrEmpty(br) ? Run(m.GitTop, "ls-remote origin HEAD", 60000) : Run(m.GitTop, "ls-remote --heads origin " + Proc.Q(br), 60000);
                    if (r.Exit != 0 && LooksBroken(r.Err))
                    {
                        // the same failure would repeat for every repository: stop after a few
                        if (Interlocked.Increment(ref brokenHits) >= 3 && Broken == null) { Broken = U.Short(r.Err, 300); Log.Warn("git не может работать с сетью (повреждена установка Git: " + Exe + ") — проверка остановлена"); stop.Cancel(); }
                        m.Check = 2; m.GitState = L.T("ошибка: Git повреждён"); done(m); return;
                    }
                    if (r.Exit != 0) { m.Check = 2; m.GitState = L.T("ошибка: ") + U.Short(r.Err, 120); Log.Warn("Проверка обновлений " + m.Name + ": " + U.Short(r.Err, 300)); done(m); return; }
                    var line = (r.Out ?? "").Split('\n').Select(x => x.Trim()).FirstOrDefault(x => string.IsNullOrEmpty(br) ? x.EndsWith("HEAD") : x.EndsWith("refs/heads/" + br));
                    if (line == null) { m.Check = 2; m.GitState = L.T("ветка ") + (br ?? "HEAD") + L.T(" не найдена на сервере"); Log.Warn("Проверка обновлений " + m.Name + ": " + m.GitState); done(m); return; }
                    m.RemoteHead = line.Split('\t', ' ')[0];
                    m.UpdateAvailable = !string.Equals(m.RemoteHead, m.Head, StringComparison.OrdinalIgnoreCase);
                    m.GitState = m.UpdateAvailable ? L.T("есть обновление") : L.T("актуален"); m.Check = 1;
                    CheckCache.Put(m);
                    done(m);
                });
            }
            catch (OperationCanceledException) { }
            CheckCache.Save();
        }

        // ---- write: only when the user presses the button ----
        public static string Update(Mod m, bool force)
        {
            if (!m.IsGit || m.Remote == null) return L.T("не git");
            if (!force && m.RemoteHead != null && string.Equals(m.RemoteHead, m.Head, StringComparison.OrdinalIgnoreCase)) return L.T("уже актуален, пропущен");
            var st = Run(m.GitTop, "status --porcelain --untracked-files=no", 120000);
            if (st.Exit != 0) return L.T("ошибка status: ") + U.Short(st.Err, 200);
            if (!string.IsNullOrWhiteSpace(st.Out) && !force) return L.T("пропущен: есть локальные изменения (") + st.Out.Split('\n').Count(l => l.Trim() != "") + L.T(" файлов)");
            var br = string.IsNullOrEmpty(m.Branch) ? "HEAD" : m.Branch;
            var f = Run(m.GitTop, "fetch --depth 1 --no-tags origin " + Proc.Q(br), 1800000);
            if (f.Exit != 0) return L.T("ошибка fetch: ") + U.Short(f.Err, 300);
            var rs = Run(m.GitTop, "reset --hard FETCH_HEAD", 600000);
            if (rs.Exit != 0) return L.T("ошибка reset: ") + U.Short(rs.Err, 300);
            ReadInfo(m);
            m.UpdateAvailable = false; m.JustUpdated = true; m.GitState = L.T("обновлён"); m.Updated = DateTime.Now;
            return L.T("обновлён → ") + (m.Head ?? "").Substring(0, Math.Min(8, (m.Head ?? "").Length));
        }

        /// <summary>Clone a mod. When subdir is set, the repo goes to a cache folder and Mods\name is a junction to the subdir.</summary>
        public static string Install(string modsDir, string cacheDir, string cloneUrl, string branch, string subdir, string folderName, bool refreshCache = false)
        {
            folderName = U.SafeName(folderName);
            var target = Path.Combine(modsDir, folderName);
            if (Directory.Exists(target)) return L.T("папка уже существует: ") + target;
            string br = string.IsNullOrEmpty(branch) ? "" : "-b " + Proc.Q(branch) + " ";
            if (string.IsNullOrEmpty(subdir))
            {
                var r = Run(modsDir, "clone --depth 1 --single-branch " + br + Proc.Q(cloneUrl) + " " + Proc.Q(target), 3600000);
                return r.Exit == 0 ? L.T("установлен в ") + target : L.T("ошибка clone: ") + U.Short(r.Err, 400);
            }
            Directory.CreateDirectory(cacheDir);
            var repo = Path.Combine(cacheDir, folderName);
            if (!Directory.Exists(repo))
            {
                var r = Run(cacheDir, "clone --depth 1 --single-branch " + br + Proc.Q(cloneUrl) + " " + Proc.Q(repo), 3600000);
                if (r.Exit != 0) return L.T("ошибка clone: ") + U.Short(r.Err, 400);
            }
            else if (refreshCache)
            {
                // replacing: the cached repo may be old or from another fork — point it at this source and pull it fresh
                Run(repo, "remote set-url origin " + Proc.Q(cloneUrl), 30000);
                var f = Run(repo, "fetch --depth 1 origin " + (string.IsNullOrEmpty(branch) ? "HEAD" : Proc.Q(branch)), 3600000);
                if (f.Exit != 0) return L.T("ошибка fetch: ") + U.Short(f.Err, 400);
                var rs = Run(repo, "reset --hard FETCH_HEAD", 120000);
                if (rs.Exit != 0) return L.T("ошибка reset: ") + U.Short(rs.Err, 400);
            }
            var src = Path.Combine(repo, subdir.Replace('/', Path.DirectorySeparatorChar));
            if (!Directory.Exists(src)) return L.T("в репозитории нет папки ") + subdir;
            var err = Platform.LinkDir(target, src);
            return err == null ? L.T("установлен: ") + target + " → " + src : L.T("ошибка создания ссылки на папку: ") + err;
        }
    }

    /// <summary>Last update-check result per mod folder (cache\update_check.json), shown right after start;
    /// valid only while the local commit is the same as when it was checked.</summary>
    public static class CheckCache
    {
        class E { public string Head, Remote; public DateTime When; }
        static Dictionary<string, E> map;
        static readonly object lk = new object();
        static string FilePath { get { return Path.Combine(Settings.DataDir, "cache", "update_check.json"); } }
        static void Load()
        {
            if (map != null) return;
            map = new Dictionary<string, E>(StringComparer.OrdinalIgnoreCase);
            try
            {
                if (!File.Exists(FilePath)) return;
                foreach (var kv in Json.Obj(Json.Parse(File.ReadAllText(FilePath))))
                {
                    var d = Json.Obj(kv.Value); DateTime w;
                    DateTime.TryParse(Json.Str(d, "w"), null, System.Globalization.DateTimeStyles.RoundtripKind, out w);
                    map[kv.Key] = new E { Head = Json.Str(d, "h"), Remote = Json.Str(d, "r"), When = w };
                }
            }
            catch (Exception ex) { Log.E("Кэш проверки обновлений не прочитан", ex); }
        }
        public static void Put(Mod m) { lock (lk) { Load(); map[m.Folder] = new E { Head = m.Head, Remote = m.RemoteHead, When = DateTime.UtcNow }; } }
        public static void Save()
        {
            lock (lk)
            {
                if (map == null) return;
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                    var d = map.ToDictionary(kv => kv.Key, kv => (object)new Dictionary<string, object> { { "h", kv.Value.Head }, { "r", kv.Value.Remote }, { "w", kv.Value.When.ToString("o") } });
                    File.WriteAllText(FilePath, Json.Compact(d));
                }
                catch (Exception ex) { Log.E("Кэш проверки обновлений не сохранён", ex); }
            }
        }
        /// <summary>Applies stored results to freshly scanned mods; returns the age of the oldest applied result.</summary>
        public static TimeSpan? Apply(IEnumerable<Mod> mods)
        {
            lock (lk)
            {
                Load(); DateTime? oldest = null; int n = 0;
                foreach (var m in mods.Where(x => x.IsGit && x.Remote != null))
                {
                    E e;
                    if (!map.TryGetValue(m.Folder, out e) || e.Head != m.Head || e.Remote == null) continue;
                    m.RemoteHead = e.Remote;
                    m.UpdateAvailable = !string.Equals(e.Remote, m.Head, StringComparison.OrdinalIgnoreCase);
                    var mins = (int)(DateTime.UtcNow - e.When).TotalMinutes;
                    m.Check = 1;
                    m.GitState = (m.UpdateAvailable ? L.T("есть обновление") : L.T("актуален")) + L.T(" (проверено ") + (mins < 60 ? mins + L.T(" мин") : mins / 60 + L.T(" ч")) + L.T(" назад)");
                    if (oldest == null || e.When < oldest) oldest = e.When;
                    n++;
                }
                Log.D("Кэш проверки обновлений применён к " + n + " модам");
                return oldest.HasValue ? DateTime.UtcNow - oldest.Value : (TimeSpan?)null;
            }
        }
    }
}
