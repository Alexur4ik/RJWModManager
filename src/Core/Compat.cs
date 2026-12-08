using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Threading;
using System.Threading.Tasks;

namespace RJWModManager
{
    public class Finding
    {
        public const string Err = "Ошибка", Warn = "Предупреждение", Info = "Инфо";
        public string Level, Kind, ModName, Other, Text, Details;
        public Mod Mod, OtherMod;
        public int Rank { get { return Level == Err ? 0 : Level == Warn ? 1 : 2; } }
    }

    public class CompatOptions
    {
        public bool About = true, Order = true, MyRules = true, Wiki = true, Patches = true, Defs = true, Overlaps = false, OnlyRjw = false;
    }

    public class Compat
    {
        readonly ModDb db; readonly CompatOptions o;
        public List<Finding> F = new List<Finding>();
        public List<Rule> MyRules = new List<Rule>(), WikiRules = new List<Rule>();
        public Action<string> Progress = s => { };

        public Compat(ModDb db, CompatOptions o) { this.db = db; this.o = o; }

        void Add(string lvl, string kind, Mod m, string other, string text, string details = null, Mod om = null)
        {
            F.Add(new Finding { Level = lvl, Kind = kind, Mod = m, OtherMod = om, ModName = m != null ? m.Name : other, Other = m != null ? other : "", Text = text, Details = details });
        }
        static string N(ModDb db, string id) { var m = db.Find(id); return m != null ? m.Name + " (" + id + ")" : id; }

        public List<Finding> Run()
        {
            if (o.About) { Progress("About.xml…"); CheckAbout(); }
            if (o.Order) { Progress(L.T("Порядок загрузки…")); CheckOrder(); }
            if (o.MyRules) { Progress(L.T("Мой список…")); CheckRules(MyRules); }
            if (o.Wiki) { Progress(L.T("Вики RJW…")); CheckRules(WikiRules); }
            if (o.Patches || o.Defs) CheckXml();
            if (o.OnlyRjw) F = F.Where(f => f.Mod == null || f.Mod.RjwRelated || (f.Other ?? "").ToLowerInvariant().Contains("rjw")).ToList();
            F = F.OrderBy(f => f.Rank).ThenBy(f => f.Kind).ThenBy(f => f.Mod != null ? f.Mod.LoadIndex : -1).ToList();
            Progress(L.T("Готово: ошибок ") + F.Count(f => f.Level == Finding.Err) + L.T(", предупреждений ") + F.Count(f => f.Level == Finding.Warn) + L.T(", инфо ") + F.Count(f => f.Level == Finding.Info));
            return F;
        }

        // ---------------- About.xml ----------------
        void CheckAbout()
        {
            foreach (var id in db.MissingActive)
                Add(Finding.Err, "Не найден", null, id, L.T("Мод включён в ModsConfig.xml, но не найден ни в Mods, ни в Workshop: ") + id);

            foreach (var m in db.ActiveMods)
            {
                var a = m.About;
                foreach (var d in a.Deps)
                {
                    var ids = new[] { d.PackageId }.Concat(d.Alternatives).ToList();
                    if (ids.Any(x => db.IsActive(x))) continue;
                    var inst = ids.FirstOrDefault(x => db.IsInstalled(x));
                    if (inst != null) Add(Finding.Err, "Зависимость", m, N(db, inst), L.T("Нужен мод «") + (d.DisplayName ?? inst) + L.T("» — установлен, но не включён"));
                    else Add(Finding.Err, "Зависимость", m, d.DisplayName ?? d.PackageId, L.T("Нужен мод «") + (d.DisplayName ?? d.PackageId) + "» (" + d.PackageId + L.T(") — не установлен") + (d.Url != null ? L.T(". Где взять: ") + d.Url : ""));
                }
                foreach (var x in a.Incompat)
                    if (db.IsActive(x)) Add(Finding.Err, "Несовместимость (About)", m, N(db, x), L.T("В About.xml указан как несовместимый с ") + N(db, x), null, db.Find(x));
                if (m.Source != "Игра" && !m.Supports(db.GameVersion))
                    Add(Finding.Warn, "Версия игры", m, "", L.T("В supportedVersions нет ") + db.GameVersion + (a.Supported.Count > 0 ? L.T(" (есть: ") + string.Join(", ", a.Supported) + ")" : L.T(" (список пуст / нет About.xml)")));
                if (string.IsNullOrEmpty(m.PackageId))
                    Add(Finding.Warn, "About.xml", m, "", L.T("Нет packageId или About.xml: ") + m.Folder);
            }
            foreach (var kv in db.ById.Where(k => k.Value.Count > 1))
            {
                var act = kv.Value.FirstOrDefault(x => x.Active);
                Add(Finding.Info, "Дубликат", act ?? kv.Value[0], "", "packageId " + kv.Key + L.T(" установлен ") + kv.Value.Count + L.T(" раза: ") +
                    string.Join("; ", kv.Value.Select(x => L.T(x.Source) + ": " + x.FolderName + (x.Active ? L.T(" (включён)") : ""))),
                    string.Join("\r\n", kv.Value.Select(x => x.Folder)));
            }
        }

        // ---------------- load order ----------------
        void CheckOrder()
        {
            Func<string, Mod> act = id => db.ActiveMods.FirstOrDefault(x => x.PackageId == U.Norm(id));
            foreach (var m in db.ActiveMods)
            {
                var a = m.About;
                foreach (var d in a.Deps)
                {
                    var dm = act(d.PackageId) ?? d.Alternatives.Select(act).FirstOrDefault(x => x != null);
                    if (dm != null && dm.LoadIndex > m.LoadIndex)
                        Add(Finding.Warn, "Порядок загрузки", m, dm.Name, L.T("Зависимость «") + dm.Name + "» (#" + dm.LoadIndex + L.T(") загружается ПОСЛЕ этого мода (#") + m.LoadIndex + ")", null, dm);
                }
                foreach (var x in a.LoadAfter.Concat(a.ForceLoadAfter).Distinct())
                {
                    var om = act(x); if (om == null || om == m) continue;
                    if (om.LoadIndex > m.LoadIndex)
                        Add(a.ForceLoadAfter.Contains(x) ? Finding.Err : Finding.Warn, "Порядок загрузки", m, om.Name,
                            L.T("Должен грузиться после «") + om.Name + "» (#" + om.LoadIndex + L.T("), а стоит на #") + m.LoadIndex, null, om);
                }
                foreach (var x in a.LoadBefore.Concat(a.ForceLoadBefore).Distinct())
                {
                    var om = act(x); if (om == null || om == m) continue;
                    if (om.LoadIndex < m.LoadIndex)
                        Add(a.ForceLoadBefore.Contains(x) ? Finding.Err : Finding.Warn, "Порядок загрузки", m, om.Name,
                            L.T("Должен грузиться перед «") + om.Name + "» (#" + om.LoadIndex + L.T("), а стоит на #") + m.LoadIndex, null, om);
                }
            }
        }

        // ---------------- rules (my list / wiki) ----------------
        bool Match(string pat, Mod m) { return RuleMatch(pat, m); }
        /// <summary>packageId (with *), ws:&lt;Workshop ID&gt; or name:&lt;name&gt;.</summary>
        public static bool RuleMatch(string pat, Mod m)
        {
            pat = (pat ?? "").Trim(); if (pat == "") return false;
            if (pat.StartsWith("ws:", StringComparison.OrdinalIgnoreCase)) return m.WorkshopId == pat.Substring(3).Trim();
            if (pat.StartsWith("name:", StringComparison.OrdinalIgnoreCase)) return U.WildMatch(pat.Substring(5), m.Name);
            return U.WildMatch(pat, m.PackageId);
        }
        List<Mod> ActiveMatching(string pat) { return db.ActiveMods.Where(m => Match(pat, m)).ToList(); }

        void CheckRules(List<Rule> rules)
        {
            foreach (var r in rules)
            {
                if (string.IsNullOrWhiteSpace(r.A)) continue;
                var A = ActiveMatching(r.A); var B = string.IsNullOrWhiteSpace(r.B) ? null : ActiveMatching(r.B);
                string src = "[" + L.T(r.Origin) + "] ";
                string note = string.IsNullOrWhiteSpace(r.Note) ? "" : " — " + r.Note;
                switch (r.Type)
                {
                    case Rule.Incompatible:
                        if (A.Count > 0 && B != null && B.Count > 0)
                            foreach (var b in B) Add(Finding.Err, "Несовместимость (" + r.Origin + ")", b, A[0].Name, src + L.T("Несовместим с «") + A[0].Name + "»" + note, null, A[0]);
                        break;
                    case Rule.Requires:
                        if (A.Count > 0 && B != null && B.Count == 0)
                            foreach (var a in A) Add(Finding.Err, "Требование (" + r.Origin + ")", a, r.B, src + L.T("Требует ") + r.B + L.T(" — не включён") + note);
                        break;
                    case Rule.After:
                        if (A.Count > 0 && B != null)
                            foreach (var a in A) foreach (var b in B)
                                    if (a.LoadIndex < b.LoadIndex) Add(Finding.Warn, "Порядок (" + r.Origin + ")", a, b.Name, src + L.T("Должен грузиться после «") + b.Name + "» (#" + b.LoadIndex + L.T("), стоит на #") + a.LoadIndex + note, null, b);
                        break;
                    case Rule.Top: case Rule.Bottom:
                        break;      // used only by the load-order sorting
                    default:
                        if (A.Count > 0 && (B == null || B.Count > 0))
                            foreach (var a in A) Add(Finding.Info, "Заметка (" + r.Origin + ")", a, B != null && B.Count > 0 ? B[0].Name : "", src + (r.Note ?? ""));
                        break;
                }
            }
        }

        // ---------------- patches & defs ----------------
        class Hit
        {
            public Mod Mod; public string File, Cls, Type, DefName, Sub, XPath; public bool Destructive, Removes, Cond;
        }
        readonly List<Hit> hits = new List<Hit>();
        readonly Dictionary<string, List<KeyValuePair<Mod, string>>> defOwners = new Dictionary<string, List<KeyValuePair<Mod, string>>>();
        public int DefCount, PatchFiles, OpCount;

        /// <summary>Everything parsed from one mod's Defs and Patches.</summary>
        class ModXml
        {
            public string Stamp; public int Defs, PatchFiles, Ops, Files;
            public List<Hit> Hits = new List<Hit>();
            public List<KeyValuePair<string, string>> DefList = new List<KeyValuePair<string, string>>();  // key, file
        }
        // Parsed mods survive between checks in one session; a mod is parsed again only if its files,
        // load folders or the set of active mods (which FindMod / MayRequire depend on) changed.
        static readonly Dictionary<string, ModXml> xmlCache = new Dictionary<string, ModXml>();

        void CheckXml()
        {
            var mods = db.ActiveMods.Where(m => m.Source != "Игра").ToList();
            var res = new ModXml[mods.Count];
            int done = 0, cached = 0;
            var activeHash = string.Join(",", db.ActiveIds.OrderBy(x => x)).GetHashCode().ToString("x8") + "|" + db.GameVersion;
            using (Log.Time("Разбор XML " + mods.Count + " модов (" + Environment.ProcessorCount + " потоков)", 15000))
                Parallel.For(0, mods.Count, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(2, Environment.ProcessorCount) }, i =>
                {
                    bool fromCache;
                    try { res[i] = ParseMod(mods[i], activeHash, out fromCache); if (fromCache) Interlocked.Increment(ref cached); }
                    catch (Exception ex) { Log.E("Разбор XML мода " + mods[i].Name, ex); res[i] = new ModXml(); }
                    var d = Interlocked.Increment(ref done);
                    if (d % 20 == 0) Progress(L.T("Разбор XML: ") + d + "/" + mods.Count);
                });
            for (int i = 0; i < mods.Count; i++)
            {
                var x = res[i]; var m = mods[i];
                DefCount += x.Defs; PatchFiles += x.PatchFiles; OpCount += x.Ops;
                foreach (var h in x.Hits) { h.Mod = m; hits.Add(h); }
                if (o.Defs)
                    foreach (var kv in x.DefList)
                    {
                        List<KeyValuePair<Mod, string>> l;
                        if (!defOwners.TryGetValue(kv.Key, out l)) defOwners[kv.Key] = l = new List<KeyValuePair<Mod, string>>();
                        l.Add(new KeyValuePair<Mod, string>(m, kv.Value));
                    }
            }
            if (!o.Patches) hits.Clear();
            Log.W("XML: def " + DefCount + ", файлов патчей " + PatchFiles + ", операций с xpath " + OpCount + "; из кэша сессии модов: " + cached + " из " + mods.Count);
            if (o.Patches) { Progress(L.T("Поиск конфликтов патчей…")); PatchConflicts(); }
            if (o.Defs) { Progress(L.T("Переопределения Def…")); DefOverrides(); }
        }

        static string[] XmlFiles(string d)
        {
            if (d == null || !Directory.Exists(d)) return new string[0];
            try { return Directory.GetFiles(d, "*.xml", SearchOption.AllDirectories); } catch { return new string[0]; }
        }

        ModXml ParseMod(Mod m, string activeHash, out bool fromCache)
        {
            var dirs = db.LoadDirs(m);
            var defFiles = dirs.SelectMany(d => XmlFiles(Platform.FindCi(d, "Defs"))).ToArray();
            var patchFiles = dirs.SelectMany(d => XmlFiles(Platform.FindCi(d, "Patches"))).ToArray();
            long newest = 0;
            foreach (var f in defFiles.Concat(patchFiles)) { try { var t = File.GetLastWriteTimeUtc(f).Ticks; if (t > newest) newest = t; } catch { } }
            var stamp = activeHash + "|" + string.Join(";", dirs) + "|" + defFiles.Length + "|" + patchFiles.Length + "|" + newest;
            lock (xmlCache)
            {
                ModXml c;
                if (xmlCache.TryGetValue(m.Folder, out c) && c.Stamp == stamp) { fromCache = true; return c; }
            }
            fromCache = false;
            var acc = new ModXml { Stamp = stamp, Files = defFiles.Length + patchFiles.Length };
            var sw = System.Diagnostics.Stopwatch.StartNew();
            foreach (var f in defFiles) ReadDefs(m, f, acc);
            foreach (var f in patchFiles) ReadPatches(m, f, acc);
            if (sw.ElapsedMilliseconds > 3000) Log.Warn("Долгий разбор XML: " + m.Name + " — " + acc.Files + " файлов за " + Log.Ms(sw.ElapsedMilliseconds));
            lock (xmlCache) xmlCache[m.Folder] = acc;
            return acc;
        }
        string Rel(Mod m, string f) { return f.StartsWith(m.Folder) ? f.Substring(m.Folder.Length).TrimStart('\\', '/') : f; }

        void ReadDefs(Mod m, string f, ModXml acc)
        {
            var doc = Xml.Load(f); if (doc == null || doc.DocumentElement == null) return;
            foreach (XmlNode e in doc.DocumentElement.ChildNodes)
            {
                if (e.NodeType != XmlNodeType.Element) continue;
                if (!db.MayRequireOk(e)) continue;
                var dn = e.SelectSingleNode("defName"); if (dn == null) continue;
                var ab = e.Attributes != null ? e.Attributes["Abstract"] : null;
                if (ab != null && ab.Value.Trim().ToLowerInvariant() == "true") continue;
                acc.Defs++;
                acc.DefList.Add(new KeyValuePair<string, string>(TypeKey(e.Name) + "/" + dn.InnerText.Trim(), Rel(m, f)));
            }
        }
        static string TypeKey(string t) { var i = t.LastIndexOf('.'); if (i >= 0) t = t.Substring(i + 1); if (t == "ThingDef_AlienRace") t = "ThingDef"; return t; }

        void ReadPatches(Mod m, string f, ModXml acc)
        {
            var doc = Xml.Load(f); if (doc == null || doc.DocumentElement == null) return;
            acc.PatchFiles++;
            foreach (XmlNode op in doc.DocumentElement.ChildNodes)
                if (op.NodeType == XmlNodeType.Element) Walk(m, Rel(m, f), op, false, 0, acc);
        }

        static string Cls(XmlNode n)
        {
            var c = n.Attributes != null ? n.Attributes["Class"] : null; if (c == null) return "";
            var v = c.Value.Trim(); var i = v.LastIndexOf('.'); return i >= 0 ? v.Substring(i + 1) : v;
        }
        static readonly string[] ContainerNames = { "operations", "apply", "caseTrue", "caseFalse", "match", "nomatch", "operation" };

        void Walk(Mod m, string file, XmlNode op, bool cond, int depth, ModXml acc)
        {
            if (op == null || depth > 30 || op.NodeType != XmlNodeType.Element) return;
            if (!db.MayRequireOk(op)) return;
            var cls = Cls(op);
            if (cls == "PatchOperationFindMod" || cls == "FindMod")
            {
                var names = new List<string>();
                var ms = op.SelectSingleNode("mods");
                if (ms != null) foreach (XmlNode li in ms.ChildNodes) if (li.NodeType == XmlNodeType.Element) names.Add(li.InnerText.Trim());
                bool any = names.Any(n => db.ActiveNames.Contains(n) || db.IsActive(n));
                Walk(m, file, op.SelectSingleNode(any ? "match" : "nomatch"), cond, depth + 1, acc);
                Walk(m, file, op.SelectSingleNode(any ? "caseTrue" : "caseFalse"), cond, depth + 1, acc);
                return;
            }
            bool isCond = cls == "PatchOperationConditional" || cls.StartsWith("Conditional");
            var xp = op.SelectSingleNode("xpath");
            if (xp != null && !isCond)
            {
                var at = cls.Contains("Attribute") ? op.SelectSingleNode("attribute") : null;
                Record(m, file, cls, xp.InnerText, cond, at != null ? at.InnerText.Trim() : null, acc);
            }
            foreach (var cn in ContainerNames)
            {
                var c = op.SelectSingleNode(cn); if (c == null) continue;
                if (cn == "operations" || cn == "apply")
                {
                    foreach (XmlNode li in c.ChildNodes) Walk(m, file, li, cond || isCond, depth + 1, acc);
                    if (Cls(c) != "") Walk(m, file, c, cond || isCond, depth + 1, acc);
                }
                else Walk(m, file, c, cond || isCond, depth + 1, acc);
            }
        }

        static readonly Regex DefNameRx = new Regex(@"defName\s*=\s*[""']([^""']+)[""']", RegexOptions.Compiled);

        void Record(Mod m, string file, string cls, string xpath, bool cond, string attr, ModXml acc)
        {
            xpath = Regex.Replace(xpath ?? "", @"\s+", " ").Trim();
            if (xpath == "") return;
            bool destr = cls.Contains("Replace") || cls.Contains("Remove") || cls.Contains("AttributeSet") || cls.Contains("SetName");
            bool removes = cls.Contains("Remove") && !cls.Contains("Attribute");
            foreach (var part in SplitUnion(xpath))
            {
                // find first predicate that names a def
                int p = part.IndexOf('[');
                while (p >= 0)
                {
                    int close = Close(part, p);
                    if (close < 0) break;
                    var pred = part.Substring(p + 1, close - p - 1);
                    var names = DefNameRx.Matches(pred).Cast<Match>().Select(x => x.Groups[1].Value).ToList();
                    if (names.Count > 0)
                    {
                        var before = part.Substring(0, p);
                        var type = TypeKey(Regex.Match(before, @"([\w\.\*]+)\s*$").Groups[1].Value);
                        var sub = Regex.Replace(part.Substring(close + 1), @"\s+", "");
                        if (attr != null) sub += "/@" + attr;
                        foreach (var dn in names)
                        {
                            acc.Ops++;
                            acc.Hits.Add(new Hit { Mod = m, File = file, Cls = cls, Type = type, DefName = dn, Sub = sub, XPath = part, Destructive = destr, Removes = removes, Cond = cond });
                        }
                        break;
                    }
                    p = part.IndexOf('[', close);
                }
            }
        }
        static IEnumerable<string> SplitUnion(string x)
        {
            int depth = 0, start = 0; bool q1 = false, q2 = false;
            for (int i = 0; i < x.Length; i++)
            {
                char c = x[i];
                if (c == '"' && !q1) q2 = !q2; else if (c == '\'' && !q2) q1 = !q1;
                else if (!q1 && !q2) { if (c == '[') depth++; else if (c == ']') depth--; else if (c == '|' && depth == 0) { yield return x.Substring(start, i - start).Trim(); start = i + 1; } }
            }
            yield return x.Substring(start).Trim();
        }
        static int Close(string s, int open)
        {
            int d = 0; bool q1 = false, q2 = false;
            for (int i = open; i < s.Length; i++)
            {
                char c = s[i];
                if (c == '"' && !q1) q2 = !q2; else if (c == '\'' && !q2) q1 = !q1;
                else if (!q1 && !q2) { if (c == '[') d++; else if (c == ']') { d--; if (d == 0) return i; } }
            }
            return -1;
        }
        static bool Under(string parent, string child) { return parent == child || child.StartsWith(parent + "/") || child.StartsWith(parent + "["); }
        static string Desc(Hit h) { return h.Cls.Replace("PatchOperation", "") + (h.Cond ? L.T(" (условно)") : ""); }

        void PatchConflicts()
        {
            var groups = new Dictionary<string, List<string>>(); // (modA|modB|kind) -> lines
            var pairMods = new Dictionary<string, Tuple<Mod, Mod, string, string>>();
            foreach (var g in hits.GroupBy(h => (h.Type == "*" || h.Type == "" ? "?" : h.Type) + "/" + h.DefName))
            {
                var list = g.OrderBy(h => h.Mod.LoadIndex).ToList();
                if (list.Select(h => h.Mod).Distinct().Count() < 2) continue;
                for (int i = 0; i < list.Count; i++)
                    for (int j = i + 1; j < list.Count; j++)
                    {
                        var a = list[i]; var b = list[j];
                        if (a.Mod == b.Mod) continue;
                        string kind = null, lvl = null;
                        if (a.Destructive && b.Destructive && (Under(a.Sub, b.Sub) || Under(b.Sub, a.Sub)))
                        { kind = L.T("Оба меняют/удаляют один узел — побеждает тот, кто грузится позже"); lvl = Finding.Warn; }
                        else if (!a.Destructive && b.Destructive && Under(b.Sub, a.Sub))
                        { kind = L.T("Позже загружаемый мод заменяет/удаляет узел, в который ранний мод добавлял данные — его изменения теряются"); lvl = Finding.Warn; }
                        else if (a.Removes && Under(a.Sub, b.Sub) && a.Sub != b.Sub)
                        { kind = L.T("Ранний мод удаляет узел, а поздний патчит внутри него — патч не найдёт цель"); lvl = Finding.Warn; }
                        else if (o.Overlaps && a.Sub == b.Sub)
                        { kind = L.T("Оба патчат один узел (добавления, обычно безопасно)"); lvl = Finding.Info; }
                        if (kind == null) continue;
                        var key = a.Mod.PackageId + "|" + b.Mod.PackageId + "|" + kind;
                        List<string> l; if (!groups.TryGetValue(key, out l)) { groups[key] = l = new List<string>(); pairMods[key] = Tuple.Create(a.Mod, b.Mod, kind, lvl); }
                        l.Add(g.Key + "\r\n    #" + a.Mod.LoadIndex + " " + a.Mod.Name + ": " + Desc(a) + "  " + a.XPath + "   [" + a.File + "]" +
                              "\r\n    #" + b.Mod.LoadIndex + " " + b.Mod.Name + ": " + Desc(b) + "  " + b.XPath + "   [" + b.File + "]");
                    }
            }
            foreach (var kv in groups)
            {
                var t = pairMods[kv.Key];
                var defs = kv.Value.Select(x => x.Substring(0, x.IndexOf('\r'))).Distinct().ToList();
                Add(t.Item4, L.T("Конфликт патчей"), t.Item2, t.Item1.Name,
                    L.T("С «") + t.Item1.Name + "»: " + t.Item3 + ". Def (" + defs.Count + "): " + U.Short(string.Join(", ", defs), 200),
                    string.Join("\r\n\r\n", kv.Value.Distinct().Take(300)), t.Item1);
            }
        }

        void DefOverrides()
        {
            var pairs = new Dictionary<string, List<string>>();
            var pm = new Dictionary<string, Tuple<Mod, Mod>>();
            foreach (var kv in defOwners)
            {
                var mods = kv.Value.Select(x => x.Key).Distinct().OrderBy(x => x.LoadIndex).ToList();
                if (mods.Count < 2) continue;
                var last = mods[mods.Count - 1];
                foreach (var e in mods.Take(mods.Count - 1))
                {
                    var key = e.PackageId + "|" + last.PackageId;
                    List<string> l; if (!pairs.TryGetValue(key, out l)) { pairs[key] = l = new List<string>(); pm[key] = Tuple.Create(e, last); }
                    l.Add(kv.Key + "   [" + string.Join(" ; ", kv.Value.Select(x => x.Key.Name + ": " + x.Value)) + "]");
                }
            }
            foreach (var kv in pairs)
            {
                var a = pm[kv.Key].Item1; var b = pm[kv.Key].Item2;
                bool intended = b.About.AllRefs().Contains(a.PackageId);
                Add(intended ? Finding.Info : Finding.Warn, "Переопределение Def", b, a.Name,
                    L.T("Определяет те же Def, что и «") + a.Name + L.T("» — действует версия загружаемого позже (") + kv.Value.Count + L.T(" шт.)") + (intended ? L.T(" — похоже на задуманное (мод ссылается на него в About.xml)") : ""),
                    string.Join("\r\n", kv.Value.Take(500)), a);
            }
        }

        public string Report()
        {
            var sb = new StringBuilder();
            sb.AppendLine(L.T("Отчёт совместимости — ") + DateTime.Now + " — RimWorld " + db.GameVersion + L.T(", активных модов ") + db.ActiveMods.Count);
            foreach (var f in F)
            {
                sb.AppendLine();
                sb.AppendLine("[" + L.T(f.Level) + "] " + L.Kind(f.Kind) + " | " + f.ModName + (string.IsNullOrEmpty(f.Other) ? "" : " ↔ " + f.Other));
                sb.AppendLine("  " + f.Text);
                if (!string.IsNullOrEmpty(f.Details)) sb.AppendLine("  " + f.Details.Replace("\n", "\n  "));
            }
            return sb.ToString();
        }
    }

    public class ModMarks
    {
        public List<string> Incompat = new List<string>(), Missing = new List<string>(), Conflicts = new List<string>(), Order = new List<string>();
        public string Broken;   // reason the mod cannot work as is, or null
        public string Text
        {
            get
            {
                var p = new List<string>();
                if (Incompat.Count > 0) p.Add(L.T("✖ несовместим: ") + string.Join(", ", Incompat.Distinct()));
                if (Missing.Count > 0) p.Add(L.T("✗ нет: ") + string.Join(", ", Missing.Distinct()));
                if (Conflicts.Count > 0) p.Add(L.T("⚠ конфликт: ") + string.Join(", ", Conflicts.Distinct()));
                if (Order.Count > 0) p.Add(L.T("↕ порядок: ") + string.Join(", ", Order.Distinct()));
                return string.Join("  ", p);
            }
        }
        public static Dictionary<Mod, ModMarks> Build(IEnumerable<Finding> fs)
        {
            var d = new Dictionary<Mod, ModMarks>();
            Func<Mod, ModMarks> g = m => { ModMarks x; if (!d.TryGetValue(m, out x)) d[m] = x = new ModMarks(); return x; };
            foreach (var f in fs)
            {
                if (f.Mod == null) continue;
                var me = g(f.Mod); var other = f.OtherMod != null ? f.OtherMod.Name : f.Other;
                if (f.Kind.StartsWith("Несовместимость"))
                {
                    me.Incompat.Add(other); me.Broken = me.Broken ?? L.T("несовместим с ") + other;
                    if (f.OtherMod != null) { var o = g(f.OtherMod); o.Incompat.Add(f.Mod.Name); o.Broken = o.Broken ?? L.T("несовместим с ") + f.Mod.Name; }
                }
                else if (f.Kind == "Зависимость" || f.Kind.StartsWith("Требование"))
                { me.Missing.Add(other); me.Broken = me.Broken ?? L.T("нет зависимости ") + other; }
                else if (f.Kind == "Конфликт патчей" || (f.Kind == "Переопределение Def" && f.Level == Finding.Warn))
                {
                    var tag = f.Kind == "Конфликт патчей" ? L.T("патчи ") : "Def ";
                    me.Conflicts.Add(tag + other);
                    if (f.OtherMod != null) g(f.OtherMod).Conflicts.Add(tag + f.Mod.Name);
                }
                else if (f.Kind.StartsWith("Порядок"))
                { me.Order.Add(other); if (f.Level == Finding.Err) me.Broken = me.Broken ?? L.T("неверный порядок (force) относительно ") + other; }
                else if (f.Kind == "About.xml") me.Broken = me.Broken ?? L.T("нет About.xml / packageId");
            }
            return d;
        }
    }
}
