using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml;

namespace RJWModManager
{
    public class Dep
    {
        public string PackageId; public string DisplayName; public List<string> Alternatives = new List<string>();
        public string Url;
    }

    public class AboutInfo
    {
        public string PackageIdRaw, PackageId, Name, Author, Url, Description, ModVersion;
        public List<string> Supported = new List<string>();
        public List<Dep> Deps = new List<Dep>();
        public List<string> LoadBefore = new List<string>(), LoadAfter = new List<string>(),
            ForceLoadBefore = new List<string>(), ForceLoadAfter = new List<string>(), Incompat = new List<string>();

        public IEnumerable<string> AllRefs()
        {
            foreach (var d in Deps) { yield return d.PackageId; foreach (var a in d.Alternatives) yield return a; }
            foreach (var x in LoadAfter) yield return x;
            foreach (var x in ForceLoadAfter) yield return x;
            foreach (var x in LoadBefore) yield return x;
            foreach (var x in ForceLoadBefore) yield return x;
        }

        static List<string> Lis(XmlNode n)
        {
            var r = new List<string>(); if (n == null) return r;
            foreach (XmlNode li in n.ChildNodes)
                if (li.NodeType == XmlNodeType.Element && !string.IsNullOrWhiteSpace(li.InnerText)) r.Add(U.Norm(li.InnerText));
            return r;
        }
        // <xByVersion><v1.7>..</v1.7></xByVersion> overrides base list for the running version
        static XmlNode ByVer(XmlNode root, string name, int gameVer)
        {
            var bv = root.SelectSingleNode(name + "ByVersion");
            if (bv != null)
                foreach (XmlNode c in bv.ChildNodes)
                    if (c.NodeType == XmlNodeType.Element && U.VerKey(c.Name) == gameVer) return c;
            return root.SelectSingleNode(name);
        }
        static List<Dep> Deps_(XmlNode n)
        {
            var r = new List<Dep>(); if (n == null) return r;
            foreach (XmlNode li in n.ChildNodes)
            {
                if (li.NodeType != XmlNodeType.Element) continue;
                var pid = li.SelectSingleNode("packageId");
                if (pid == null || string.IsNullOrWhiteSpace(pid.InnerText)) continue;
                var d = new Dep { PackageId = U.Norm(pid.InnerText) };
                var dn = li.SelectSingleNode("displayName"); if (dn != null) d.DisplayName = dn.InnerText.Trim();
                var du = li.SelectSingleNode("downloadUrl") ?? li.SelectSingleNode("steamWorkshopUrl"); if (du != null) d.Url = du.InnerText.Trim();
                d.Alternatives = Lis(li.SelectSingleNode("alternativePackageIds"));
                r.Add(d);
            }
            return r;
        }

        public static AboutInfo ParseXml(string xml, int gameVer)
        {
            var doc = new XmlDocument();
            doc.LoadXml(xml.TrimStart('﻿', ' ', '\r', '\n', '\t'));
            return FromDoc(doc, gameVer);
        }
        public static AboutInfo Load(string path, int gameVer)
        {
            var doc = Xml.Load(path); if (doc == null) return null;
            return FromDoc(doc, gameVer);
        }
        static AboutInfo FromDoc(XmlDocument doc, int gameVer)
        {
            var root = doc.DocumentElement; if (root == null) return null;
            var a = new AboutInfo();
            Func<string, string> t = n => { var x = root.SelectSingleNode(n); return x == null ? null : x.InnerText.Trim(); };
            a.PackageIdRaw = t("packageId"); a.PackageId = U.Norm(a.PackageIdRaw);
            a.Name = t("name"); a.Author = t("author") ?? string.Join(", ", Lis(root.SelectSingleNode("authors")));
            a.Url = t("url"); a.Description = t("description"); a.ModVersion = t("modVersion");
            a.Supported = Lis(root.SelectSingleNode("supportedVersions"));
            a.Deps = Deps_(ByVer(root, "modDependencies", gameVer));
            a.LoadBefore = Lis(ByVer(root, "loadBefore", gameVer));
            a.LoadAfter = Lis(ByVer(root, "loadAfter", gameVer));
            a.ForceLoadBefore = Lis(root.SelectSingleNode("forceLoadBefore"));
            a.ForceLoadAfter = Lis(root.SelectSingleNode("forceLoadAfter"));
            a.Incompat = Lis(ByVer(root, "incompatibleWith", gameVer));
            return a;
        }
    }

    public class Mod
    {
        public string Folder, FolderName, Source; // Source: Игра / Local / Workshop
        public string WorkshopId;
        public AboutInfo About;
        public string PackageId { get { return About != null ? About.PackageId : ""; } }
        public string Name { get { return About != null && !string.IsNullOrEmpty(About.Name) ? About.Name : FolderName; } }
        public string ActiveId; // id as written in ModsConfig (may have _steam suffix)
        public bool Active; public int LoadIndex = -1;
        // git
        public bool IsGit; public string GitDir, GitTop, Remote, Branch, Head, RemoteHead, GitState;
        public bool UpdateAvailable, JustUpdated, Detached;
        public int Check;   // update check: 0 = not checked, 1 = ok, 2 = error
        public DateTime? Added, Updated;   // when the folder appeared / when it was last updated (git reflog or About.xml time)
        public bool RjwRelated;

        public bool Supports(string gameVer)
        {
            if (About == null || About.Supported.Count == 0) return false;
            return About.Supported.Any(v => v == gameVer);
        }
        public string WebUrl
        {
            get
            {
                if (!string.IsNullOrEmpty(Remote)) return U.NormUrl(Remote);
                if (WorkshopId != null) return "https://steamcommunity.com/sharedfiles/filedetails/?id=" + WorkshopId;
                return About != null ? About.Url : null;
            }
        }
        public override string ToString() { return Name + " [" + PackageId + "]"; }
    }

    public static class Xml
    {
        public static XmlDocument Load(string path)
        {
            try
            {
                var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, IgnoreComments = true, XmlResolver = null };
                var doc = new XmlDocument(); doc.XmlResolver = null;
                using (var r = XmlReader.Create(path, settings)) doc.Load(r);
                return doc;
            }
            catch
            {
                try
                {   // tolerate junk such as stray BOMs / leading whitespace
                    var txt = File.ReadAllText(path).TrimStart('﻿', ' ', '\r', '\n', '\t');
                    var doc = new XmlDocument(); doc.XmlResolver = null; doc.LoadXml(txt); return doc;
                }
                catch { return null; }
            }
        }
    }

    public class ModDb
    {
        public string GameDir, WorkshopDir, ConfigDir;
        public string GameVersion = "1.7"; public int GameVerKey = 107;
        public string GameVersionFull;
        public List<Mod> All = new List<Mod>();
        public List<string> ActiveOrder = new List<string>();     // as in ModsConfig, normalized
        public List<Mod> ActiveMods = new List<Mod>();             // resolved, in load order
        public List<string> MissingActive = new List<string>();
        public Dictionary<string, List<Mod>> ById = new Dictionary<string, List<Mod>>();
        public HashSet<string> ActiveIds = new HashSet<string>();
        public HashSet<string> ActiveNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public bool CoreScanned;

        public string ModsDir { get { return Path.Combine(GameDir ?? "", "Mods"); } }

        public static ModDb Scan(Settings s)
        {
            var db = new ModDb { GameDir = s.GameDir, WorkshopDir = s.WorkshopDir, ConfigDir = s.ConfigDir };
            db.ReadModsConfig(s.GameVersionOverride);
            if (!string.IsNullOrEmpty(db.GameDir))
            {
                var data = Path.Combine(db.GameDir, "Data");
                if (Directory.Exists(data)) { db.CoreScanned = true; foreach (var d in SafeDirs(data)) db.AddMod(d, "Игра"); }
                foreach (var d in SafeDirs(db.ModsDir)) db.AddMod(d, "Local");
            }
            if (!string.IsNullOrEmpty(db.WorkshopDir)) foreach (var d in SafeDirs(db.WorkshopDir)) db.AddMod(d, "Workshop");
            db.Index();
            db.ResolveActive();
            Git.FillInfo(db.All.Where(m => m.Source != "Игра"));
            db.MarkRjw();
            Log.W("Найдено модов: " + db.All.Count + ", активных: " + db.ActiveMods.Count + ", версия игры " + db.GameVersion);
            return db;
        }

        static IEnumerable<string> SafeDirs(string p)
        {
            try { return Directory.Exists(p) ? Directory.GetDirectories(p) : new string[0]; } catch { return new string[0]; }
        }

        void ReadModsConfig(string overrideVer)
        {
            var p = Path.Combine(ConfigDir ?? "", "ModsConfig.xml");
            if (File.Exists(p))
            {
                var doc = Xml.Load(p);
                if (doc != null)
                {
                    var v = doc.SelectSingleNode("/ModsConfigData/version");
                    if (v != null) GameVersionFull = v.InnerText.Trim();
                    foreach (XmlNode li in doc.SelectNodes("/ModsConfigData/activeMods/li")) ActiveOrder.Add(U.Norm(li.InnerText));
                }
            }
            else Log.W("ModsConfig.xml не найден: " + p);
            string ver = overrideVer;
            if (string.IsNullOrEmpty(ver) && GameVersionFull != null)
            {
                var m = Regex.Match(GameVersionFull, @"^(\d+\.\d+)"); if (m.Success) ver = m.Groups[1].Value;
            }
            if (string.IsNullOrEmpty(ver) && GameDir != null)
            {
                var vt = Platform.FindCi(GameDir, "Version.txt");
                if (vt != null && File.Exists(vt)) { var m = Regex.Match(File.ReadAllText(vt), @"(\d+\.\d+)"); if (m.Success) ver = m.Groups[1].Value; }
            }
            if (!string.IsNullOrEmpty(ver)) { GameVersion = ver; GameVerKey = U.VerKey(ver); }
        }

        void AddMod(string dir, string source)
        {
            var m = new Mod { Folder = dir, FolderName = Path.GetFileName(dir), Source = source };
            var about = FindAbout(dir);
            try
            {
                m.Added = Directory.GetCreationTime(dir);
                // Steam / manual updates rewrite About.xml: a time clearly after the folder appeared counts as an update
                if (about != null) { var t = File.GetLastWriteTime(about); if (t > m.Added.Value.AddMinutes(10)) m.Updated = t; }
            }
            catch { }
            if (about != null) { try { m.About = AboutInfo.Load(about, GameVerKey); } catch (Exception ex) { Log.W("About.xml не читается: " + about + " — " + ex.Message); } }
            if (m.About == null && source == "Игра") return;
            if (source == "Workshop" && Regex.IsMatch(m.FolderName, @"^\d+$")) m.WorkshopId = m.FolderName;
            if (source != "Workshop")
            {
                var pf = Platform.FindCiPath(dir, "About", "PublishedFileId.txt");
                if (pf != null && File.Exists(pf)) { try { var t = File.ReadAllText(pf).Trim(); if (Regex.IsMatch(t, @"^\d+$")) m.WorkshopId = t; } catch { } }
            }
            if (m.About == null) m.About = new AboutInfo { Name = m.FolderName };
            All.Add(m);
        }

        static string FindAbout(string dir)
        {
            var p = Platform.FindCiPath(dir, "About", "About.xml");
            if (p != null && File.Exists(p)) return p;
            try
            {
                var ad = Platform.FindCi(dir, "About");
                if (ad != null && Directory.Exists(ad)) foreach (var f in Directory.GetFiles(ad)) if (Path.GetFileName(f).ToLowerInvariant() == "about.xml") return f;
            }
            catch { }
            return null;
        }

        void Index()
        {
            ById.Clear();
            foreach (var m in All)
            {
                if (string.IsNullOrEmpty(m.PackageId)) continue;
                List<Mod> l; if (!ById.TryGetValue(m.PackageId, out l)) ById[m.PackageId] = l = new List<Mod>();
                l.Add(m);
            }
        }

        public Mod Find(string id)
        {
            id = U.Norm(id); List<Mod> l;
            if (ById.TryGetValue(id, out l))
            {
                var a = l.FirstOrDefault(x => x.Active); return a ?? l[0];
            }
            return null;
        }
        public bool IsInstalled(string id)
        {
            id = U.Norm(id);
            if (ById.ContainsKey(id)) return true;
            if (!CoreScanned && id.StartsWith("ludeon.rimworld")) return true;
            return false;
        }
        public bool IsActive(string id) { return ActiveIds.Contains(U.Norm(id)); }

        void ResolveActive()
        {
            int i = 0;
            foreach (var raw in ActiveOrder)
            {
                string id = raw; bool steam = false;
                if (id.EndsWith("_steam")) { steam = true; id = id.Substring(0, id.Length - 6); }
                List<Mod> l; Mod m = null;
                if (ById.TryGetValue(id, out l))
                {
                    if (steam) m = l.FirstOrDefault(x => x.Source == "Workshop");
                    if (m == null) m = l.FirstOrDefault(x => x.Source == "Игра") ?? l.FirstOrDefault(x => x.Source == "Local") ?? l[0];
                }
                ActiveIds.Add(id);
                if (m == null)
                {
                    if (!(id.StartsWith("ludeon.rimworld") && !CoreScanned)) MissingActive.Add(raw);
                    i++; continue;
                }
                m.Active = true; m.LoadIndex = i++; m.ActiveId = raw;
                ActiveMods.Add(m);
                if (!string.IsNullOrEmpty(m.About.Name)) ActiveNames.Add(m.About.Name.Trim());
            }
        }

        public const string RJW = "rim.job.world";
        void MarkRjw()
        {
            // RJW + everything that (transitively) depends on / loads after it
            var eco = new HashSet<string> { RJW };
            bool changed = true;
            while (changed)
            {
                changed = false;
                foreach (var m in All)
                {
                    if (m.RjwRelated || string.IsNullOrEmpty(m.PackageId)) continue;
                    if (m.PackageId == RJW || m.About.AllRefs().Any(r => eco.Contains(r)) ||
                        Regex.IsMatch(m.Name + " " + m.PackageId, @"\b(rjw|rimjobworld|rimnudeworld|licentia|sexperience)\b", RegexOptions.IgnoreCase))
                    { m.RjwRelated = true; eco.Add(m.PackageId); changed = true; }
                }
            }
        }
        public HashSet<string> RjwEcosystem()
        {
            var s = new HashSet<string>(All.Where(m => m.RjwRelated && !string.IsNullOrEmpty(m.PackageId)).Select(m => m.PackageId));
            s.Add(RJW); return s;
        }

        // ---------- load folders (what RimWorld actually loads for a mod) ----------
        public List<string> LoadDirs(Mod m)
        {
            var res = new List<string>();
            string baseDir = m.Folder;
            string lf = Platform.FindCi(baseDir, "LoadFolders.xml");
            if (lf != null && File.Exists(lf))
            {
                var doc = Xml.Load(lf);
                if (doc != null && doc.DocumentElement != null)
                {
                    XmlNode best = null; int bestK = -1;
                    foreach (XmlNode c in doc.DocumentElement.ChildNodes)
                    {
                        if (c.NodeType != XmlNodeType.Element) continue;
                        int k = U.VerKey(c.Name);
                        if (k == GameVerKey) { best = c; bestK = k; break; }
                    }
                    if (best == null) // RimWorld falls back to "default" or the newest lower
                        foreach (XmlNode c in doc.DocumentElement.ChildNodes)
                        {
                            if (c.NodeType != XmlNodeType.Element) continue;
                            int k = U.VerKey(c.Name);
                            if (c.Name.ToLowerInvariant() == "default" && best == null) { best = c; bestK = 0; }
                            else if (k > bestK && k <= GameVerKey) { best = c; bestK = k; }
                        }
                    if (best != null)
                    {
                        foreach (XmlNode li in best.ChildNodes)
                        {
                            if (li.NodeType != XmlNodeType.Element) continue;
                            if (!CondOk(li)) continue;
                            var rel = (li.InnerText ?? "").Trim().Trim('/', '\\');
                            res.Add(rel == "" ? baseDir : (Platform.FindCiPath(baseDir, rel.Split(new[] { '/', '\\' }, StringSplitOptions.RemoveEmptyEntries))
                                                           ?? Path.Combine(baseDir, rel.Replace('\\', '/').Replace('/', Path.DirectorySeparatorChar))));
                        }
                        return res;
                    }
                }
            }
            res.Add(baseDir);
            var common = Platform.FindCi(baseDir, "Common");
            if (common != null && Directory.Exists(common)) res.Add(common);
            string bestDir = null; int bk = -1;
            foreach (var d in SafeDirs(baseDir))
            {
                int k = U.VerKey(Path.GetFileName(d));
                if (k > bk && k <= GameVerKey) { bk = k; bestDir = d; }
            }
            if (bestDir != null) res.Add(bestDir);
            return res;
        }

        bool CondOk(XmlNode li)
        {
            Func<string, string> at = k => li.Attributes != null && li.Attributes[k] != null ? li.Attributes[k].Value : null;
            var a = at("IfModActive");
            if (a != null && !a.Split(',').Any(x => IsActive(x))) return false;
            var aa = at("IfModActiveAll");
            if (aa != null && !aa.Split(',').All(x => IsActive(x))) return false;
            var n = at("IfModNotActive");
            if (n != null && n.Split(',').Any(x => IsActive(x))) return false;
            return true;
        }

        public bool MayRequireOk(XmlNode n)
        {
            if (n == null || n.Attributes == null) return true;
            var mr = n.Attributes["MayRequire"];
            if (mr != null && !mr.Value.Split(',').All(x => IsActive(x))) return false;
            var any = n.Attributes["MayRequireAnyOf"];
            if (any != null && !any.Value.Split(',').Any(x => IsActive(x))) return false;
            return true;
        }
    }
}
