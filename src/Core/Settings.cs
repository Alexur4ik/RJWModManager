using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace RJWModManager
{
    public class Settings
    {
        public string GameDir, WorkshopDir, ConfigDir, GameVersionOverride, GitExe;
        public string Keywords = "rjw, rimjobworld, rimworld rjw, licentia, sexperience, cumpilation, milkable, sexpanded, rimnudeworld, sized apparel, rjw animation, rjw race support, rjw genes, rjw patch, nsfw rimworld";
        public string ExtraBlockWords = "";
        public string Theme = "Тёмная";
        public bool AutoCheckUpdates = true;
        public bool VerboseLog = true;
        public string Language = "";      // empty = ask on first start
        // game launch: auto (Steam copy → through Steam) / steam / direct; own exe and parameters
        public string LaunchMode = "auto", LaunchArgs = "", GameExe = "";
        public bool CheckBeforeLaunch = true, CheckAppUpdates = true;
        // load-order sorting
        public string SortAlgo = "topo"; public bool SortKeepCurrent = true;
        public bool FoundBySource = true;
        public int SearchCacheHours = 6;
        public string GitHubToken = "";
        public string WikiProjects = "Ed86/rjw";
        public bool SrcLL = true, SrcGitGud = true, SrcGitHub = true, SrcWiki = true, SrcAddonOfAddon = true;
        public int GitGudPages = 1;
        public int AboutFetchLimit = 600;
        public static string FilePath { get { return Path.Combine(DataDir, "settings.json"); } }
        // limits of the numeric settings (shown next to the fields; values outside are clamped on load and while typing)
        public const int AboutMin = 0, AboutMax = 5000, PagesMin = 1, PagesMax = 15, CacheMin = 0, CacheMax = 168;
        static string dataDir;
        /// <summary>See Platform.DefaultDataDir. Decided once per run.</summary>
        public static string DataDir
        {
            get
            {
                if (dataDir != null) return dataDir;
                var d = Platform.DefaultDataDir();
                Directory.CreateDirectory(d);
                return dataDir = d;
            }
        }

        public static Settings Load()
        {
            var s = new Settings();
            try
            {
                if (File.Exists(FilePath))
                {
                    var d = Json.Obj(Json.Parse(File.ReadAllText(FilePath)));
                    foreach (var f in typeof(Settings).GetFields())
                    {
                        if (f.IsStatic || !d.ContainsKey(f.Name) || d[f.Name] == null) continue;
                        f.SetValue(s, Convert.ChangeType(d[f.Name], f.FieldType));
                    }
                }
            }
            catch (Exception ex) { Log.W("settings.json не прочитан: " + ex.Message); }
            s.AboutFetchLimit = Math.Max(AboutMin, Math.Min(AboutMax, s.AboutFetchLimit));
            s.GitGudPages = Math.Max(PagesMin, Math.Min(PagesMax, s.GitGudPages));
            s.SearchCacheHours = Math.Max(CacheMin, Math.Min(CacheMax, s.SearchCacheHours));
            s.AutoDetect();
            return s;
        }
        public void Save()
        {
            var d = new Dictionary<string, object>();
            foreach (var f in typeof(Settings).GetFields()) if (!f.IsStatic) d[f.Name] = f.GetValue(this);
            File.WriteAllText(FilePath, Json.Write(d), new UTF8Encoding(false));
        }

        public void AutoDetect()
        {
            try
            {
                if (string.IsNullOrEmpty(GameDir)) GameDir = Platform.FindGameDir();
                else GameDir = Platform.NormalizeGameDir(GameDir);
                if (string.IsNullOrEmpty(ConfigDir)) ConfigDir = Platform.FindConfigDir();
                if (string.IsNullOrEmpty(WorkshopDir)) WorkshopDir = Platform.FindWorkshopDir(GameDir);
            }
            catch (Exception ex) { Log.E("Поиск папок игры", ex); }
        }
    }

    public class Rule
    {
        public string Type, A, B, Note;
        public const string Incompatible = "Несовместимы", Requires = "Требует", After = "Грузить после", NoteT = "Заметка",
                            Top = "Грузить в начале", Bottom = "Грузить в конце";
        public static readonly string[] Types = { Incompatible, Requires, After, NoteT, Top, Bottom };
        public string Origin = "мой список";
    }

    public static class Rules
    {
        public static string FilePath { get { return Path.Combine(Settings.DataDir, "my_rules.json"); } }
        public static string WikiCache { get { return Path.Combine(Settings.DataDir, "wiki_incompat.json"); } }

        public static List<Rule> Load(string path)
        {
            var res = new List<Rule>();
            try
            {
                if (!File.Exists(path)) return res;
                foreach (var o in Json.Arr(Json.Parse(File.ReadAllText(path))))
                {
                    var d = Json.Obj(o); if (d == null) continue;
                    res.Add(new Rule { Type = Json.Str(d, "type") ?? Rule.NoteT, A = Json.Str(d, "a") ?? "", B = Json.Str(d, "b") ?? "", Note = Json.Str(d, "note") ?? "" });
                }
            }
            catch (Exception ex) { Log.W("Не прочитан " + path + ": " + ex.Message); }
            return res;
        }
        public static void Save(string path, List<Rule> rules)
        {
            var arr = rules.Select(r => (object)new Dictionary<string, object> { { "type", r.Type }, { "a", r.A }, { "b", r.B }, { "note", r.Note } }).ToArray();
            File.WriteAllText(path, Json.Write(arr), new UTF8Encoding(false));
        }

        /// <summary>Built-in list from the RJW wiki page "Incompatibilities and conflicts" (refreshable online).</summary>
        public static List<Rule> WikiBuiltin()
        {
            Func<string, string, string, Rule> r = (ws, name, note) => new Rule { Type = Rule.Incompatible, A = DbRjw, B = "ws:" + ws, Note = name + " — " + note, Origin = "вики RJW" };
            return new List<Rule>
            {
                r("1847010407", "Lost Forest", L.T("автор намеренно ломает работу с RJW: ошибки, неубиваемые рейды")),
                r("2006250853", "Garam, Race Addon", L.T("меняет генерацию пешек, ломает назначение гениталий")),
                r("735106432",  "Prepare Carefully", L.T("ломает гедиффы RJW, части тела, может сделать всех асексуальными; используйте Character Editor")),
                r("2260097569", "Re-Growth", L.T("ломает hump shrooms")),
                r("1386412863", "Android Tiers", L.T("подменяет генерацию пешек, ломает беременность")),
                r("2263021260", "Real Faction Guest", L.T("подменяет генерацию пешек случайными расами, ломает беременность")),
            };
        }
        public const string DbRjw = "rim.job.world";

        /// <summary>Parse the live wiki page; returns null if nothing usable.</summary>
        public static List<Rule> ParseWikiIncompat(string markdown)
        {
            var res = new List<Rule>();
            foreach (Match m in Regex.Matches(markdown, @"\[\**([^\]\*]+?)\**\]\((https://steamcommunity\.com/[^)]*?id=(\d+))\)\s*(?:&\s*[^-\n]*)?-?\s*([^\n]*)"))
            {
                res.Add(new Rule { Type = Rule.Incompatible, A = DbRjw, B = "ws:" + m.Groups[3].Value, Note = m.Groups[1].Value.Trim() + " — " + U.Short(m.Groups[4].Value.Replace("*", "").Replace("_", ""), 160), Origin = "вики RJW" });
            }
            if (res.Count == 0) return null;
            var ru = WikiBuiltin().ToDictionary(r => r.B, r => r.Note);   // keep Russian notes for known entries
            foreach (var r in res) { string n; if (ru.TryGetValue(r.B, out n)) r.Note = n; }
            return res;
        }
    }
}
