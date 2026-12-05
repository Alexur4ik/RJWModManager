using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace RJWModManager
{
    public class Candidate
    {
        public string Key, Name, Repo, Host, WebUrl, CloneUrl, Branch, Subdir, Description, Author, Category, ZipUrl;
        public DateTime? Updated; public int Stars = -1, Forks = -1;
        public HashSet<string> Sources = new HashSet<string>();
        public string PackageId; public List<string> Versions = new List<string>();
        public AboutInfo About; public string AboutState = "—"; public string AboutXml; public bool AboutTransient, NoAboutFile, AboutTried;
        public string Relation = ""; public int Rank = 9;
        public bool Installed; public Mod InstalledMod; public bool LLDisabled;
        public List<string> IncompatWith = new List<string>();
        public string SourcesText { get { return string.Join(", ", Sources.OrderBy(x => x)); } }
        public bool Has(string ver) { return Versions.Contains(ver); }
        public string DisplayName { get { return About != null && !string.IsNullOrEmpty(About.Name) ? About.Name : Name; } }
    }

    public class Discovery
    {
        readonly Settings s; readonly ModDb db;
        public readonly Dictionary<string, Candidate> C = new Dictionary<string, Candidate>();
        readonly object lk = new object();
        public int Hidden; public List<Rule> WikiRules;
        public List<Rule> CheckRules = new List<Rule>();          // my list + wiki, for incompatibility markers
        public int HiddenCore;
        public readonly List<Tuple<Candidate, string>> HiddenUser = new List<Tuple<Candidate, string>>();
        public DateTime Started = DateTime.Now;
        public Action<string> Progress = x => { };
        public Action<Candidate> Changed = x => { };
        HashSet<string> installedUrls, llIds = new HashSet<string>();
        readonly Dictionary<string, DateTime> hostNext = new Dictionary<string, DateTime>();

        public Discovery(Settings s, ModDb db)
        {
            this.s = s; this.db = db;
            installedUrls = new HashSet<string>(db.All.Where(m => m.Remote != null).Select(m => U.NormUrl(m.Remote)));
        }

        void Throttle(string host, int ms)
        {
            while (true)
            {
                DateTime next; TimeSpan wait;
                lock (hostNext)
                {
                    var now = DateTime.UtcNow;
                    if (!hostNext.TryGetValue(host, out next) || next <= now) { hostNext[host] = now.AddMilliseconds(ms); return; }
                    wait = next - now;
                }
                Thread.Sleep(wait);
            }
        }

        Candidate Upsert(string webUrl, string source)
        {
            var key = U.NormUrl(webUrl);
            if (!Regex.IsMatch(key, @"^https://[^/]+/[^/]+/[^/]+")) return null;
            lock (lk)
            {
                Candidate c;
                if (!C.TryGetValue(key, out c))
                {
                    c = new Candidate { Key = key, WebUrl = key, CloneUrl = key + ".git" };
                    var m = Regex.Match(key, @"^https://([^/]+)/(.+)$");
                    c.Host = m.Groups[1].Value; c.Repo = m.Groups[2].Value;
                    c.Name = c.Repo.Substring(c.Repo.LastIndexOf('/') + 1);
                    C[key] = c;
                }
                c.Sources.Add(source);
                return c;
            }
        }

        public List<string> IgnoredKeywords = new List<string>();
        public static List<string> ParseKeywords(string text, List<string> ignored)
        {
            var res = new List<string>();
            foreach (var raw in (text ?? "").Split(',', ';', '\n', '\r'))
            {
                var k = raw.Trim(); if (k == "") continue;
                if (k.Length < 3) { if (ignored != null) ignored.Add(k); continue; }
                if (!res.Contains(k, StringComparer.OrdinalIgnoreCase)) res.Add(k);
            }
            return res;
        }

        public bool Fresh;                     // ignore the search cache
        public int CacheHits, NetCalls, DroppedNoise;
        /// <summary>Search/catalogue responses are cached on disk (cache\search) for Settings.SearchCacheHours,
        /// so a repeated search does not hit the network again. «Свежий поиск» bypasses it.</summary>
        HttpResult CachedGet(string url, int timeout)
        {
            string file = null;
            if (s.SearchCacheHours > 0)
            {
                using (var md5 = System.Security.Cryptography.MD5.Create())
                    file = Path.Combine(Settings.DataDir, "cache", "search", BitConverter.ToString(md5.ComputeHash(System.Text.Encoding.UTF8.GetBytes(url))).Replace("-", "") + ".json");
                if (!Fresh && File.Exists(file) && (DateTime.Now - File.GetLastWriteTime(file)).TotalHours < s.SearchCacheHours)
                {
                    try { Interlocked.Increment(ref CacheHits); Log.D("Кэш поиска: " + url); return new HttpResult { Code = 200, Body = File.ReadAllText(file) }; } catch { }
                }
            }
            Interlocked.Increment(ref NetCalls);
            var r = Http.Get(url, timeout);
            if (file != null && r.Code == 200 && r.Body != null)
                try { Directory.CreateDirectory(Path.GetDirectoryName(file)); File.WriteAllText(file, r.Body); } catch { }
            return r;
        }
        bool CachedOk(string url)
        {
            if (Fresh || s.SearchCacheHours <= 0) return false;
            using (var md5 = System.Security.Cryptography.MD5.Create())
            {
                var f = Path.Combine(Settings.DataDir, "cache", "search", BitConverter.ToString(md5.ComputeHash(System.Text.Encoding.UTF8.GetBytes(url))).Replace("-", "") + ".json");
                return File.Exists(f) && (DateTime.Now - File.GetLastWriteTime(f)).TotalHours < s.SearchCacheHours;
            }
        }
        public static int ClearSearchCache()
        {
            int n = 0;
            try { var d = Path.Combine(Settings.DataDir, "cache", "search"); if (Directory.Exists(d)) foreach (var f in Directory.GetFiles(d)) { File.Delete(f); n++; } } catch { }
            return n;
        }

        public void Run(CancellationToken ct)
        {
            using (Log.Time("Поиск модов целиком", 120000))
            {
                var baseKw = ParseKeywords(s.Keywords, IgnoredKeywords);
                if (IgnoredKeywords.Count > 0) Log.Warn("Пропущены слишком короткие ключевые слова (меньше 3 символов): " + string.Join(", ", IgnoredKeywords));
                var derived = s.SrcAddonOfAddon ? DerivedKeywords() : new List<string>();
                if (s.SrcAddonOfAddon && derived.Count == 0) Log.Warn("«Аддоны для моих аддонов»: не нашлось установленных RJW-аддонов, по названиям которых можно искать");
                if (derived.Count > 0) Log.W("Поиск аддонов для аддонов: " + derived.Count + " запросов по названиям установленных аддонов");
                if (baseKw.Count == 0) Log.Warn("Ключевые слова не заданы — поиск по GitGud/GitLab/Codeberg/GitHub идёт только по названиям ваших аддонов" + (derived.Count == 0 ? " (их тоже нет, так что только каталог LL и вики)" : ""));
                Log.D("Ключевые слова: " + string.Join(" | ", baseKw) + (derived.Count > 0 ? " ; из аддонов: " + string.Join(" | ", derived) : ""));

                var tasks = new List<Task>();
                Func<string, Action, Task> run = (name, a) => Task.Factory.StartNew(() => { using (Log.Time("Источник " + name, 90000)) Safe(name, a); }, ct);
                if (s.SrcLL) tasks.Add(run("Libidinous Loader", () => LoadLL()));
                if (s.SrcWiki) tasks.Add(run(L.T("вики"), () => LoadWiki()));
                var gg = baseKw.Concat(derived).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                if (s.SrcGitGud && gg.Count > 0) tasks.Add(run("GitGud", () => SearchGitLab("gitgud.io", gg, s.GitGudPages, ct)));
                if (s.SrcGitGud && baseKw.Count > 0) tasks.Add(run("GitLab.com", () => SearchGitLab("gitlab.com", baseKw.Select(k => k.ToLowerInvariant().Contains("rimworld") || k.ToLowerInvariant().Contains("rjw") ? k : "rjw " + k).Distinct().ToList(), 1, ct)));
                if (s.SrcGitHub && gg.Count > 0) tasks.Add(run("GitHub", () => SearchGitHub(baseKw.Concat(derived.Take(25)).ToList(), ct)));
                if (s.SrcGitGud && baseKw.Count > 0) tasks.Add(run("Codeberg", () => SearchCodeberg(baseKw, ct)));
                if (tasks.Count == 0) { Log.Warn("Поиск: не выбрано ни одного источника, по которому есть что искать"); Progress(L.T("Нечего искать: нет ключевых слов и выключены каталог LL / вики / аддоны для аддонов")); return; }
                bool stopped = false;
                try { Task.WaitAll(tasks.ToArray(), ct); }
                catch (OperationCanceledException) { stopped = true; }
                catch (AggregateException ex) { Log.E("Поиск: ошибка источника", ex.InnerException); }
                if (stopped)
                {   // stopped while collecting: what was found so far is still filtered and classified, About.xml is skipped
                    Log.W("Поиск остановлен на сборе репозиториев (собрано " + C.Count + ")");
                    ApplyFilters();
                    foreach (var c in Snapshot()) Classify(c);
                    Progress(L.T("Поиск остановлен: найдено ") + C.Count);
                    return;
                }
                Log.W("Собрано репозиториев: " + C.Count + (DroppedNoise > 0 ? " (отброшено нерелевантных с GitLab.com: " + DroppedNoise + ")" : ""));
                ApplyFilters();
                foreach (var c in Snapshot()) { Classify(c); }
                Progress(L.T("Найдено репозиториев: ") + C.Count + L.T(" (скрыто фильтром: ") + Hidden + L.T("). Читаю About.xml…"));
                using (Log.Time("Чтение About.xml", 60000)) FetchAbouts(ct);
                if (ct.IsCancellationRequested) Log.W("Поиск остановлен на чтении About.xml");
                List<Candidate> hid; lock (lk) hid = HiddenUser.Select(t => t.Item1).Where(c => c.About == null && c.CloneUrl != null).Take(150).ToList();
                if (hid.Count > 0 && !ct.IsCancellationRequested)
                {
                    Progress(L.T("Журнал фильтра: читаю полные названия скрытых (") + hid.Count + ")…");
                    try { Parallel.ForEach(hid, new ParallelOptions { MaxDegreeOfParallelism = 8, CancellationToken = ct }, c => FetchAbout(c, true)); } catch (OperationCanceledException) { }
                }
                AboutCache.Save();
                Log.W("Поиск: запросов в сеть " + NetCalls + ", из кэша поиска " + CacheHits + (Fresh ? " (свежий поиск, кэш не использовался)" : ""));
                Progress(L.T("Готово: ") + C.Count + L.T(" репозиториев, скрыто фильтром: ") + Hidden);
            }
        }

        void Safe(string what, Action a)
        {
            try { a(); } catch (Exception ex) { Log.W("Поиск [" + what + "]: ошибка " + ex.Message); }
        }
        public List<Candidate> Snapshot() { lock (lk) return C.Values.ToList(); }
        public object Sync { get { return lk; } }

        // ---------- Libidinous Loader providers ----------
        public const string LLUrl = "https://gitgud.io/api/v4/projects/AblativeAbsolute%2Flibidinous_loader_providers/packages/generic/provider_nopin/latest/providers.json";
        void LoadLL()
        {
            Progress(L.T("Libidinous Loader: список провайдеров…"));
            var r = CachedGet(LLUrl, 60000);
            if (r.Error != null) { Log.W("LL providers.json: " + r.Error); return; }
            var root = Json.Obj(Json.Parse(r.Body));
            var prov = Json.Obj(Json.Get(root, "providers"));
            int n = 0;
            foreach (var cat in prov)
                foreach (var kv in Json.Obj(cat.Value))
                {
                    var d = Json.Obj(kv.Value); if (d == null) continue;
                    var url = Json.Str(d, "url"); var type = Json.Str(d, "type") ?? "git";
                    Candidate c;
                    if (type == "zip")
                    {
                        var info = Json.Str(d, "info_url");
                        c = Upsert("https://gitgud.io/ll-zip/" + Json.Str(d, "name"), "LL:" + cat.Key);
                        if (c == null) continue;
                        c.ZipUrl = url; c.WebUrl = info ?? url; c.CloneUrl = null;
                    }
                    else { c = Upsert(url, "LL:" + cat.Key); if (c == null) continue; }
                    c.Name = Json.Str(d, "display_name") ?? c.Name;
                    c.Description = Json.Str(d, "description"); c.Category = cat.Key;
                    c.Author = string.Join(", ", Json.StrList(Json.Get(d, "authors")));
                    c.Branch = Json.Str(d, "branch") ?? c.Branch; c.Subdir = Json.Str(d, "subdir");
                    var pid = Json.Str(d, "mod_id"); if (pid != null) { c.PackageId = U.Norm(pid); lock (llIds) llIds.Add(c.PackageId); }
                    foreach (var v in Json.StrList(Json.Get(d, "rimworld_versions"))) if (!c.Versions.Contains(v)) c.Versions.Add(v);
                    var dis = Json.Get(d, "disabled"); if (dis is bool && (bool)dis) c.LLDisabled = true;
                    n++;
                }
            Log.W("Libidinous Loader: " + n + " модов");
        }

        // ---------- wiki (GitLab wikis API) ----------
        static readonly Regex RepoLink = new Regex(@"https?://(gitgud\.io|github\.com|gitlab\.com|codeberg\.org)/([\w.\-]+)/([\w.\-]+)", RegexOptions.IgnoreCase);
        void LoadWiki()
        {
            foreach (var proj in s.WikiProjects.Split(',', ';', '\n').Select(x => x.Trim()).Where(x => x.Contains("/")))
            {
                Progress("Вики " + proj + "…");
                var r = CachedGet("https://gitgud.io/api/v4/projects/" + Uri.EscapeDataString(proj) + "/wikis?with_content=1", 60000);
                if (r.Error != null) { Log.W("Вики " + proj + ": " + r.Error); continue; }
                int n = 0;
                foreach (var p in Json.Arr(Json.Parse(r.Body)))
                {
                    var d = Json.Obj(p); var content = Json.Str(d, "content") ?? ""; var slug = Json.Str(d, "slug") ?? "";
                    if (slug.IndexOf("ncompat", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        var rules = Rules.ParseWikiIncompat(content);
                        if (rules != null) WikiRules = rules;
                    }
                    foreach (Match m in RepoLink.Matches(content))
                    {
                        var owner = m.Groups[2].Value; var repo = m.Groups[3].Value.TrimEnd('.');
                        if (repo == "-" || owner == "-" ) continue;
                        var c = Upsert("https://" + m.Groups[1].Value.ToLowerInvariant() + "/" + owner + "/" + repo, "Вики " + proj);
                        if (c != null) n++;
                    }
                }
                Log.W("Вики " + proj + ": ссылок на репозитории " + n);
            }
        }

        // ---------- GitLab-type search (gitgud.io / gitlab.com) ----------
        // Requests run 4 at a time (network latency is the bottleneck); the shared throttle keeps the rate
        // at ~5 per second per host, below GitLab's limit for anonymous API use.
        void SearchGitLab(string host, IEnumerable<string> kws, int pages, CancellationToken ct)
        {
            try { Parallel.ForEach(kws, new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = ct }, k => SearchGitLabOne(host, k, pages, ct)); }
            catch (OperationCanceledException) { }
        }
        void SearchGitLabOne(string host, string k, int pages, CancellationToken ct)
        {
            {
                for (int page = 1; page <= Math.Max(1, pages); page++)
                {
                    if (ct.IsCancellationRequested) return;
                    var url = "https://" + host + "/api/v4/projects?search=" + Uri.EscapeDataString(k) + "&per_page=100&page=" + page + "&order_by=last_activity_at&sort=desc";
                    Progress(host + ": «" + k + L.T("» стр. ") + page);
                    if (!CachedOk(url)) Throttle(host + "/api", 200);
                    var r = CachedGet("https://" + host + "/api/v4/projects?search=" + Uri.EscapeDataString(k) + "&per_page=100&page=" + page + "&order_by=last_activity_at&sort=desc", 45000);
                    if (r.Error != null) { Log.Warn(host + " «" + k + "»: " + r.Error); if (r.Code == 429) { Log.Warn(host + ": превышен лимит запросов, пауза 30 с"); ct.WaitHandle.WaitOne(30000); } break; }
                    var arr = Json.Arr(Json.Parse(r.Body)).ToList();
                    foreach (var o in arr)
                    {
                        var d = Json.Obj(o);
                        if (host != "gitgud.io")
                        {   // gitlab.com is not RimWorld-specific and its search also matches inside words: drop unrelated noise early
                            var text = (Json.Str(d, "path_with_namespace") + " " + Json.Str(d, "name") + " " + Json.Str(d, "description")).ToLowerInvariant();
                            if (!(text.Contains("rimworld") || RjwName.IsMatch(text))) { Interlocked.Increment(ref DroppedNoise); continue; }
                        }
                        var c = Upsert(Json.Str(d, "web_url"), host == "gitgud.io" ? "GitGud" : "GitLab.com"); if (c == null) continue;
                        if (c.Description == null) c.Description = Json.Str(d, "description");
                        c.Branch = c.Branch ?? Json.Str(d, "default_branch");
                        var la = Json.Str(d, "last_activity_at"); DateTime dt; if (la != null && DateTime.TryParse(la, out dt)) c.Updated = dt;
                        var st = Json.Str(d, "star_count"); int si; if (int.TryParse(st, out si)) c.Stars = si;
                        int fk; if (int.TryParse(Json.Str(d, "forks_count"), out fk)) c.Forks = fk;
                        if (string.IsNullOrEmpty(c.Author)) { var ns = Json.Obj(Json.Get(d, "namespace")); c.Author = Json.Str(ns, "name"); }
                    }
                    if (arr.Count < 100) break;
                }
            }
        }

        // ---------- GitHub (unauthenticated: ~10 searches/min) ----------
        // Unauthenticated GitHub allows ~10 searches/min (30 with a token), so keywords go 5 per query joined with OR,
        // and results are kept only if they look RimWorld/RJW-related or contain one of the batch's words.
        void SearchGitHub(List<string> kws, CancellationToken ct)
        {
            var words = kws.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            int pause = string.IsNullOrEmpty(Http.GitHubToken) ? 6500 : 2100;
            for (int i = 0; i < words.Count; i += 5)
            {
                if (ct.IsCancellationRequested) return;
                var batch = words.Skip(i).Take(5).ToList();
                Progress("GitHub: " + string.Join(", ", batch));
                var q = string.Join(" OR ", batch.Select(k => k.Contains(" ") ? "\"" + k + "\"" : k));
                var ghUrl = "https://api.github.com/search/repositories?q=" + Uri.EscapeDataString(q) + "&sort=updated&per_page=100";
                if (!CachedOk(ghUrl)) Throttle("api.github.com", pause);
                var r = CachedGet("https://api.github.com/search/repositories?q=" + Uri.EscapeDataString(q) + "&sort=updated&per_page=100", 45000);
                if (r.Error != null)
                {
                    Log.Warn("GitHub «" + q + "»: " + r.Error + (r.Code == 403 || r.Code == 429 ? " (лимит запросов, жду минуту; токен GitHub в настройках снимает это ограничение)" : ""));
                    if (r.Code == 403 || r.Code == 429) { if (ct.WaitHandle.WaitOne(60000)) return; i -= 5; }
                    continue;
                }
                int kept = 0, seen = 0;
                foreach (var o in Json.Arr(Json.Get(Json.Obj(Json.Parse(r.Body)), "items")))
                {
                    var d = Json.Obj(o); seen++;
                    var text = (Json.Str(d, "full_name") + " " + Json.Str(d, "description") + " " + string.Join(" ", Json.StrList(Json.Get(d, "topics")))).ToLowerInvariant();
                    if (!(text.Contains("rimworld") || RjwName.IsMatch(text) || batch.Any(b => text.Contains(b.ToLowerInvariant())))) continue;
                    var c = Upsert(Json.Str(d, "html_url"), "GitHub"); if (c == null) continue;
                    kept++;
                    if (c.Description == null) c.Description = Json.Str(d, "description");
                    c.Branch = c.Branch ?? Json.Str(d, "default_branch");
                    var la = Json.Str(d, "pushed_at"); DateTime dt; if (la != null && DateTime.TryParse(la, out dt)) c.Updated = dt;
                    int si; if (int.TryParse(Json.Str(d, "stargazers_count"), out si)) c.Stars = si;
                    int fk; if (int.TryParse(Json.Str(d, "forks_count"), out fk)) c.Forks = fk;
                    if (string.IsNullOrEmpty(c.Author)) c.Author = Json.Str(Json.Obj(Json.Get(d, "owner")), "login");
                }
                Log.D("GitHub «" + q + "»: получено " + seen + ", оставлено " + kept);
            }
        }

        void SearchCodeberg(IEnumerable<string> kws, CancellationToken ct)
        {
            foreach (var k in kws)
            {
                if (ct.IsCancellationRequested) return;
                Throttle("codeberg.org", 1500);
                var r = CachedGet("https://codeberg.org/api/v1/repos/search?q=" + Uri.EscapeDataString(k) + "&limit=50&sort=updated&order=desc", 30000);
                if (r.Error != null) { Log.W("Codeberg «" + k + "»: " + r.Error + (r.Code == 429 ? " — поиск Codeberg временно ограничен, пропускаю" : "")); if (r.Code == 429) return; continue; }
                foreach (var o in Json.Arr(Json.Get(Json.Obj(Json.Parse(r.Body)), "data")))
                {
                    var d = Json.Obj(o);
                    var c = Upsert(Json.Str(d, "html_url"), "Codeberg"); if (c == null) continue;
                    if (c.Description == null) c.Description = Json.Str(d, "description");
                    c.Branch = c.Branch ?? Json.Str(d, "default_branch");
                    var la = Json.Str(d, "updated_at"); DateTime dt; if (la != null && DateTime.TryParse(la, out dt)) c.Updated = dt;
                    int si; if (int.TryParse(Json.Str(d, "stars_count"), out si)) c.Stars = si;
                }
            }
        }

        // ---------- keywords from installed addons ("addons for addons") ----------
        static readonly HashSet<string> Stop = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        { "patch", "patches", "addon", "addons", "core", "framework", "mod", "mods", "the", "and", "for", "edition", "fix", "fixes", "continued", "updated", "unofficial", "tweaks", "compatibility", "support", "extension", "expanded" };
        static readonly HashSet<string> Generic = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        { "race", "races", "animation", "animations", "apparel", "body", "bodies", "textures", "retexture", "genes", "sounds", "events", "traits", "drugs", "milk", "cocoon" };
        public List<string> DerivedKeywords()
        {
            var res = new List<string>();
            foreach (var m in db.All.Where(x => x.RjwRelated && x.Source != "Игра" && x.PackageId != ModDb.RJW))
            {
                var n = m.Name ?? "";
                n = Regex.Replace(n, @"\[[^\]]*\]|\([^)]*\)|\{[^}]*\}", " ");
                n = Regex.Replace(n, @"[^\p{L}\p{N}' ]+", " ");
                n = Regex.Replace(n, @"\b(rjw|rimjobworld|rim job world|rimworld|eltoros?|sa0|sar)\b", " ", RegexOptions.IgnoreCase);
                n = Regex.Replace(n, @"\bv?\d+(\.\d+)*\b", " ");
                var words = n.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).Where(w => !Stop.Contains(w)).ToList();
                var kw = string.Join(" ", words.Take(3)).Trim();
                if (kw.Length >= 5 && !(words.Count == 1 && Generic.Contains(kw))) res.Add(kw);
            }
            return res.Distinct(StringComparer.OrdinalIgnoreCase).Take(80).ToList();
        }

        // ---------- filters & classification ----------
        void ApplyFilters()
        {
            lock (lk) foreach (var key in C.Keys.ToList()) CheckFilter(C[key], false);
        }
        /// <summary>Removes the candidate if it fails the content filter. Core-filter hits are only counted, never named.</summary>
        bool CheckFilter(Candidate c, bool afterAbout)
        {
            string aName = c.About != null ? c.About.Name : null, aDesc = c.About != null ? c.About.Description : null;
            if (U.IsMinorContent(c.Name, c.Repo, c.Description, aName, aDesc))
            {
                lock (lk) { if (C.Remove(c.Key)) { Hidden++; HiddenCore++; } }
                return false;
            }
            var w = U.UserBlockWord(c.Name, c.Repo, c.Description, aName, aDesc);
            if (w != null)
            {
                lock (lk)
                {
                    if (C.Remove(c.Key))
                    {
                        Hidden++;
                        HiddenUser.Add(Tuple.Create(c, L.T("слово «") + w + "»" + (afterAbout ? L.T(" (найдено в About.xml)") : "")));
                    }
                }
                return false;
            }
            return true;
        }

        static string FullName(Candidate c)
        {
            var n = c.DisplayName + (c.PackageId != null ? "  [" + c.PackageId + "]" : "");
            if (c.About == null && c.Name != c.Repo) n += "  (" + c.Repo + ")";
            if (c.About == null && !(c.Sources.Any(x => x.StartsWith("LL:")))) n += L.T("  — полное имя из About.xml не прочитано");
            return n;
        }

        public void WriteFilterLog(string path)
        {
            var list = Snapshot().OrderBy(c => c.DisplayName, StringComparer.CurrentCultureIgnoreCase).ToList();
            // entries whose full About.xml name turned out to hit the built-in filter are counted, never named
            List<Tuple<Candidate, string>> user; lock (lk) user = HiddenUser.ToList();
            var late = user.Where(t => t.Item1.About != null && U.IsMinorContent(t.Item1.About.Name, t.Item1.About.Description)).ToList();
            foreach (var t in late) user.Remove(t);
            int core = HiddenCore + late.Count;
            var sb = new System.Text.StringBuilder();
            sb.AppendLine(L.T("Журнал фильтра поиска — ") + Started.ToString("yyyy-MM-dd HH:mm:ss") + " … " + DateTime.Now.ToString("HH:mm:ss"));
            sb.AppendLine(L.T("Проверяются: название репозитория, путь, описание, а после чтения About.xml — ещё <name> и <description> мода."));
            sb.AppendLine(L.T("Ваши слова для скрытия: ") + (U.ExtraBlock.Count > 0 ? string.Join(", ", U.ExtraBlock) : L.T("(не заданы)")));
            sb.AppendLine();
            sb.AppendLine(L.T("ИТОГО: прошли проверку — ") + list.Count + L.T(", скрыто — ") + Hidden + L.T(" (встроенным фильтром: ") + core + L.T(", вашими словами: ") + user.Count + ")");
            sb.AppendLine();
            sb.AppendLine(L.T("=== СКРЫТЫ ВАШИМИ СЛОВАМИ (") + user.Count + ") ===");
            foreach (var x in user.OrderBy(t => t.Item1.DisplayName, StringComparer.CurrentCultureIgnoreCase))
                sb.AppendLine("  ✗ " + FullName(x.Item1) + "  |  " + x.Item1.WebUrl + "  |  " + x.Item2);
            sb.AppendLine();
            sb.AppendLine(L.T("=== СКРЫТЫ ВСТРОЕННЫМ ФИЛЬТРОМ (") + core + ") ===");
            sb.AppendLine(L.T("  Названия и ссылки этих проектов не записываются — только количество."));
            sb.AppendLine();
            sb.AppendLine(L.T("=== ПРОШЛИ ПРОВЕРКУ (") + list.Count + ") ===");
            foreach (var c in list)
                sb.AppendLine("  ✓ " + FullName(c) + "  |  " + c.WebUrl + "  |  " + c.SourcesText +
                              "  |  " + (c.Installed ? L.T("установлен") : L.T("не установлен")) + "  |  About.xml: " + c.AboutState);
            File.WriteAllText(path, sb.ToString(), new System.Text.UTF8Encoding(true));
        }

        static readonly Regex RjwName = new Regex(@"(\b|_|-)(rjw|rimjobworld|rim-job-world|rimnude|rimnudeworld|licentia|sexperience|cumpilation|sized[\s_-]?apparel|nsfw|lewd|milkable)(\b|_|-)", RegexOptions.IgnoreCase);

        public void Reclassify(Candidate c) { if (CheckFilter(c, true)) Classify(c); }
        void Classify(Candidate c)
        {
            var pid = c.About != null && !string.IsNullOrEmpty(c.About.PackageId) ? c.About.PackageId : c.PackageId;
            if (!string.IsNullOrEmpty(pid)) c.PackageId = pid;
            bool sameRepo = installedUrls.Contains(c.Key);
            c.Installed = sameRepo || (!string.IsNullOrEmpty(pid) && db.IsInstalled(pid));
            c.InstalledMod = sameRepo ? db.All.FirstOrDefault(m => m.Remote != null && U.NormUrl(m.Remote) == c.Key) : (!string.IsNullOrEmpty(pid) ? db.Find(pid) : null);
            if (sameRepo && c.About == null && c.InstalledMod != null && !string.IsNullOrEmpty(c.InstalledMod.PackageId)) { c.About = c.InstalledMod.About; c.AboutState = L.T("локальный"); pid = c.PackageId = c.About.PackageId; }
            if (c.About != null && c.About.Supported.Count > 0) c.Versions = c.About.Supported;
            var refs = c.About != null ? c.About.AllRefs().Distinct().ToList() : new List<string>();
            var mine = refs.Where(r => r != ModDb.RJW && db.All.Any(m => m.RjwRelated && m.PackageId == r)).ToList();
            if (c.Installed)
            {
                c.Rank = 0; c.Relation = L.T("Установлен") + (c.InstalledMod != null && c.InstalledMod.Active ? L.T(" (включён)") : L.T(" (не включён)"));
                if (!sameRepo && c.InstalledMod != null && c.Versions.Contains(db.GameVersion) && !c.InstalledMod.Supports(db.GameVersion))
                { c.Rank = 2; c.Relation = L.T("Форк/копия с поддержкой ") + db.GameVersion + L.T(" — у вас установлена версия без неё (") + (c.InstalledMod.Remote != null ? U.NormUrl(c.InstalledMod.Remote).Replace("https://", "") : c.InstalledMod.Source) + ")"; c.Installed = false; }
                else if (!sameRepo && c.InstalledMod != null && c.InstalledMod.Remote != null) c.Relation += L.T(" — у вас другая копия/форк: ") + U.NormUrl(c.InstalledMod.Remote).Replace("https://", "");
                else if (!sameRepo && c.InstalledMod != null && c.InstalledMod.Source == "Workshop") c.Relation += L.T(" — у вас версия из Workshop");
            }
            else if (mine.Count > 0) { c.Rank = 1; c.Relation = L.T("Аддон для ваших: ") + string.Join(", ", mine.Select(r => db.Find(r).Name)); }
            else if (refs.Contains(ModDb.RJW)) { c.Rank = 2; c.Relation = L.T("Аддон RJW"); }
            else if (refs.Any(r => llIds.Contains(r))) { c.Rank = 3; c.Relation = L.T("Аддон для: ") + string.Join(", ", refs.Where(r => llIds.Contains(r))); }
            else if (c.Sources.Any(x => x.StartsWith("LL:") || x.StartsWith("Вики"))) { c.Rank = 3; c.Relation = L.T("Из каталога ") + (c.Sources.Any(x => x.StartsWith("LL:")) ? "Libidinous Loader" : L.T("вики RJW")); }
            else if (RjwName.IsMatch(c.Name + " " + c.Repo + " " + c.Description)) { c.Rank = 4; c.Relation = L.T("Похоже на RJW (по названию)"); }
            else { c.Rank = 5; c.Relation = c.About != null ? L.T("Не связан с RJW") : "?"; }
            if (c.LLDisabled) c.Relation += L.T(" [отключён в LL]");
            var inc = new List<string>();
            if (c.About != null)
                foreach (var x in c.About.Incompat) if (db.IsInstalled(x)) { var m = db.Find(x); inc.Add(m != null ? m.Name : x); }
            if (!string.IsNullOrEmpty(pid))
            {
                foreach (var m in db.All.Where(m => m.About != null && m.About.Incompat.Contains(pid))) inc.Add(m.Name);
                foreach (var r in CheckRules.Where(r => r.Type == Rule.Incompatible))
                {
                    string other = null;
                    if (U.WildMatch(r.A, pid)) other = r.B; else if (U.WildMatch(r.B, pid)) other = r.A;
                    if (other == null) continue;
                    var om = db.All.FirstOrDefault(m => other.StartsWith("ws:") ? m.WorkshopId == other.Substring(3) : U.WildMatch(other, m.PackageId));
                    if (om != null) inc.Add(om.Name + " (" + r.Origin + ")");
                }
            }
            c.IncompatWith = inc.Distinct().ToList();
        }

        // ---------- About.xml from the repo ----------
        /// <summary>Where a repository's preview picture would be (About/Preview.png, any case variant RimWorld uses).</summary>
        public List<string> PreviewUrls(Candidate c)
        {
            var res = new List<string>();
            if (c.CloneUrl == null) return res;
            var sub = string.IsNullOrEmpty(c.Subdir) ? "" : c.Subdir.Trim('/') + "/";
            foreach (var f in new[] { "About/Preview.png", "About/preview.png", "About/Preview.jpg" }) res.Add(RawUrl(c, c.Branch, sub + f));
            return res;
        }

        string RawUrl(Candidate c, string branch, string path)
        {
            var b = branch ?? "HEAD";
            if (c.Host == "github.com") return "https://raw.githubusercontent.com/" + c.Repo + "/" + b + "/" + path;
            if (c.Host == "codeberg.org") return "https://codeberg.org/" + c.Repo + "/raw/branch/" + (branch ?? "main") + "/" + path;
            return "https://" + c.Host + "/" + c.Repo + "/-/raw/" + b + "/" + path;
        }

        public static string RepoName(Candidate c) { var r = c.Repo ?? ""; return r.Substring(r.LastIndexOf('/') + 1).ToLowerInvariant(); }

        // Forks usually keep the repository name: read About.xml only for the best candidate of each name
        // (LL/wiki entry, most forks, freshest). Copies get About.xml from the cache, or later when their group is opened.
        void FetchAbouts(CancellationToken ct)
        {
            var all = Snapshot().Where(c => c.About == null && c.CloneUrl != null && !installedUrls.Contains(c.Key)).ToList();
            var heads = new List<Candidate>(); var copies = new List<Candidate>();
            var installedNames = new HashSet<string>(Snapshot().Where(c => installedUrls.Contains(c.Key)).Select(RepoName));
            foreach (var g in all.GroupBy(RepoName))
            {
                var ord = g.OrderBy(c => c.Sources.Any(x => x.StartsWith("LL:") || x.StartsWith("Вики")) ? 0 : 1)
                           .ThenByDescending(c => c.Forks).ThenByDescending(c => c.Updated ?? DateTime.MinValue).ToList();
                if (installedNames.Contains(g.Key)) copies.AddRange(ord);           // the original is installed: all of these are copies
                else { heads.Add(ord[0]); copies.AddRange(ord.Skip(1)); }
                foreach (var c in ord.Where(c => c.Sources.Any(x => x.StartsWith("LL:") || x.StartsWith("Вики"))).Skip(heads.Contains(ord[0]) ? 1 : 0))
                    if (copies.Remove(c)) heads.Add(c);                                // catalogue entries are always read
            }
            var list = heads.OrderBy(c => c.Sources.Any(x => x.StartsWith("LL:") || x.StartsWith("Вики")) ? 0 : 1)
                .ThenBy(c => c.Rank).ThenByDescending(c => c.Updated ?? DateTime.MinValue)
                .Take(s.AboutFetchLimit).ToList();
            int fromCache = 0;
            foreach (var c in copies) if (FetchAbout(c, false, true)) { fromCache++; if (CheckFilter(c, true)) Classify(c); }
            Log.W("About.xml: главных репозиториев " + heads.Count + " (читаю " + list.Count + "), копий " + copies.Count + " (из кэша " + fromCache + ", остальные — при раскрытии группы)");
            int done = 0, net = 0;
            try
            {
                Parallel.ForEach(list, new ParallelOptions { MaxDegreeOfParallelism = 8, CancellationToken = ct }, c =>
                {
                    if (!FetchAbout(c, false, true)) { FetchAbout(c); Interlocked.Increment(ref net); }
                    int d = Interlocked.Increment(ref done);
                    if (!CheckFilter(c, true)) return;
                    Classify(c);
                    if (d % 10 == 0) Progress("About.xml: " + d + "/" + list.Count);
                    Changed(c);
                });
            }
            catch (OperationCanceledException) { }
            Log.W("About.xml: прочитано " + done + ", из сети " + net + ", из кэша " + (done - net + fromCache));
        }

        /// <summary>Reads About.xml of the given copies (used when a group is opened).</summary>
        public void FetchMany(List<Candidate> list)
        {
            try
            {
                Parallel.ForEach(list.Where(c => c.About == null && c.CloneUrl != null), new ParallelOptions { MaxDegreeOfParallelism = 8 }, c =>
                {
                    FetchAbout(c); if (CheckFilter(c, true)) Classify(c); Changed(c);
                });
            }
            finally { AboutCache.Save(); }
        }

        /// <summary>Loads About.xml into the candidate. cacheOnly: use only the disk cache (returns false if not cached).</summary>
        public bool FetchAbout(Candidate c, bool forLog = false, bool cacheOnly = false)
        {
            AboutCache.Entry e;
            if (AboutCache.TryGet(c, out e))
            {
                if (e.Xml != null) { try { c.About = AboutInfo.ParseXml(e.Xml, db.GameVerKey); c.AboutState = L.T("ok (кэш)"); c.AboutTried = true; if (e.Sub != null) c.Subdir = c.Subdir ?? e.Sub; c.Branch = c.Branch ?? e.Branch; return true; } catch { } }
                else { c.AboutState = L.T("нет About.xml (кэш)"); c.NoAboutFile = c.AboutTried = true; return true; }
            }
            if (cacheOnly) return false;
            FetchAboutNet(c); c.AboutTried = true;
            AboutCache.Put(c);
            return true;
        }

        void FetchAboutNet(Candidate c)
        {
            var sub = string.IsNullOrEmpty(c.Subdir) ? "" : c.Subdir.Trim('/') + "/";
            var branches = new List<string> { c.Branch };
            if (c.Host == "codeberg.org" && c.Branch == null) branches.Add("master");
            foreach (var br in branches)
            {
                Throttle(c.Host == "github.com" ? "raw.github" : c.Host, 200);
                var r = Http.Get(RawUrl(c, br, sub + "About/About.xml"), 30000);
                if (r.Code == 200 && r.Body != null && r.Body.Contains("<ModMetaData"))
                {
                    try { c.About = AboutInfo.ParseXml(r.Body, db.GameVerKey); c.AboutState = "ok"; c.Branch = c.Branch ?? br; c.AboutXml = r.Body; return; }
                    catch (Exception ex) { c.AboutState = L.T("About.xml с ошибкой: ") + ex.Message; return; }
                }
                if (r.Code != 404 && r.Code != 200) { c.AboutState = L.T("ошибка ") + (r.Error ?? r.Code.ToString()); c.AboutTransient = true; return; }
            }
            // not at the usual place: one tree listing finds a differently-cased About folder or a mod in a subfolder (GitLab-type hosts)
            if (c.Host == "gitgud.io" || c.Host == "gitlab.com")
            {
                Throttle(c.Host + "/api", 250);
                var t = Http.Get("https://" + c.Host + "/api/v4/projects/" + Uri.EscapeDataString(c.Repo) + "/repository/tree?per_page=100" + (c.Branch != null ? "&ref=" + Uri.EscapeDataString(c.Branch) : ""), 30000);
                if (t.Code == 200)
                {
                    var entries = Json.Arr(Json.Parse(t.Body)).Select(Json.Obj).Where(d => Json.Str(d, "type") == "tree").Select(d => Json.Str(d, "path")).ToList();
                    var tries = new List<string>();
                    var aboutDir = entries.FirstOrDefault(n => n.ToLowerInvariant() == "about");
                    if (aboutDir != null) { tries.Add(aboutDir + "/About.xml"); tries.Add(aboutDir + "/about.xml"); }
                    tries.AddRange(entries.Where(n => U.VerKey(n) < 0 && !n.StartsWith(".") && n.ToLowerInvariant() != "about" && n != "Source" && n != "Textures").Take(3).Select(n => n + "/About/About.xml"));
                    foreach (var p in tries)
                    {
                        Throttle(c.Host, 200);
                        var r = Http.Get(RawUrl(c, c.Branch, p), 30000);
                        if (r.Code == 200 && r.Body != null && r.Body.Contains("<ModMetaData"))
                        {
                            try
                            {
                                c.About = AboutInfo.ParseXml(r.Body, db.GameVerKey); c.AboutXml = r.Body;
                                var dir = p.Substring(0, p.IndexOf('/'));
                                if (dir.ToLowerInvariant() != "about") { c.Subdir = c.Subdir ?? dir; c.AboutState = L.T("ok (в папке ") + dir + ")"; } else c.AboutState = "ok";
                                return;
                            }
                            catch { }
                        }
                    }
                }
                else if (t.Code != 404) { c.AboutState = L.T("ошибка ") + (t.Error ?? t.Code.ToString()); c.AboutTransient = true; return; }
            }
            c.AboutState = L.T("нет About.xml"); c.NoAboutFile = true;
        }

        // ---------- install (zip providers) ----------
        public static string InstallZip(string modsDir, Candidate c, string folderName = null)
        {
            var tmp = Path.Combine(modsDir, "_rjwmm_tmp_" + Guid.NewGuid().ToString("N").Substring(0, 8)); // same drive as Mods so Move works
            Directory.CreateDirectory(tmp);
            try
            {
                var zip = Path.Combine(tmp, "mod.zip");
                var err = Http.Download(c.ZipUrl, zip);
                if (err != null) return L.T("ошибка: ") + err;
                var ex = Path.Combine(tmp, "x");
                System.IO.Compression.ZipFile.ExtractToDirectory(zip, ex);
                var src = string.IsNullOrEmpty(c.Subdir) ? ex : Path.Combine(ex, c.Subdir);
                if (!Directory.Exists(src))
                {
                    var found = Directory.GetDirectories(ex, "*", SearchOption.AllDirectories).FirstOrDefault(d => string.Equals(Path.GetFileName(d), c.Subdir, StringComparison.OrdinalIgnoreCase));
                    if (found == null) return L.T("в архиве нет папки ") + c.Subdir;
                    src = found;
                }
                var target = Path.Combine(modsDir, U.SafeName(folderName ?? (string.IsNullOrEmpty(c.Subdir) ? c.Name : c.Subdir)));
                if (Directory.Exists(target)) return L.T("папка уже существует: ") + target;
                Directory.Move(src, target);
                return L.T("установлен в ") + target;
            }
            catch (Exception e) { return L.T("ошибка: ") + e.Message; }
            finally { try { Directory.Delete(tmp, true); } catch { } }
        }
    }
}

namespace RJWModManager
{
    /// <summary>
    /// Disk cache of About.xml per repository (cache\about_cache.json). An entry is reused while the repository's
    /// "last updated" date from the search API is unchanged; without a date it is trusted for 24 hours.
    /// </summary>
    public static class AboutCache
    {
        public class Entry { public string Updated, Branch, Sub, Xml; public DateTime Fetched; }
        static Dictionary<string, Entry> map;
        static readonly object lk = new object();
        static bool dirty;
        public static string FilePath { get { return Path.Combine(Settings.DataDir, "cache", "about_cache.json"); } }

        static void Load()
        {
            if (map != null) return;
            map = new Dictionary<string, Entry>();
            try
            {
                if (!File.Exists(FilePath)) return;
                using (Log.Time("Загрузка кэша About.xml", 2000))
                {
                    var d = Json.Obj(Json.Parse(File.ReadAllText(FilePath)));
                    foreach (var kv in d)
                    {
                        var e = Json.Obj(kv.Value); if (e == null) continue;
                        DateTime f; DateTime.TryParse(Json.Str(e, "f"), null, System.Globalization.DateTimeStyles.RoundtripKind, out f);
                        map[kv.Key] = new Entry { Updated = Json.Str(e, "u"), Branch = Json.Str(e, "b"), Sub = Json.Str(e, "s"), Xml = Json.Str(e, "x"), Fetched = f };
                    }
                    Log.D("Кэш About.xml: записей " + map.Count);
                }
            }
            catch (Exception ex) { Log.E("Кэш About.xml не прочитан (будет создан заново)", ex); map = new Dictionary<string, Entry>(); }
        }
        static string Stamp(Candidate c) { return c.Updated.HasValue ? c.Updated.Value.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ") : null; }

        public static bool TryGet(Candidate c, out Entry e)
        {
            lock (lk)
            {
                Load();
                if (!map.TryGetValue(c.Key, out e)) return false;
                var st = Stamp(c);
                if (st != null ? st == e.Updated : (DateTime.UtcNow - e.Fetched).TotalHours < 24) return true;
                e = null; return false;
            }
        }
        public static void Put(Candidate c)
        {
            if (c.AboutTransient) return;                       // network errors are not cached
            lock (lk)
            {
                Load();
                map[c.Key] = new Entry { Updated = Stamp(c), Branch = c.Branch, Sub = c.Subdir, Xml = c.About != null ? c.AboutXml : null, Fetched = DateTime.UtcNow };
                dirty = true;
            }
        }
        public static void Save()
        {
            lock (lk)
            {
                if (!dirty || map == null) return;
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                    var d = new Dictionary<string, object>();
                    foreach (var kv in map)
                        d[kv.Key] = new Dictionary<string, object> { { "u", kv.Value.Updated }, { "b", kv.Value.Branch }, { "s", kv.Value.Sub }, { "x", kv.Value.Xml }, { "f", kv.Value.Fetched.ToString("o") } };
                    var tmp = FilePath + ".tmp";
                    File.WriteAllText(tmp, Json.Compact(d), new System.Text.UTF8Encoding(false));
                    if (File.Exists(FilePath)) File.Delete(FilePath);
                    File.Move(tmp, FilePath);
                    dirty = false;
                    Log.D("Кэш About.xml сохранён: " + map.Count + " записей");
                }
                catch (Exception ex) { Log.E("Кэш About.xml не сохранён", ex); }
            }
        }
        public static int Clear()
        {
            lock (lk) { int n = map != null ? map.Count : 0; map = new Dictionary<string, Entry>(); dirty = false; try { if (File.Exists(FilePath)) File.Delete(FilePath); } catch { } return n; }
        }
    }
}
