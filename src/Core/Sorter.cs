using System;
using System.Collections.Generic;
using System.Linq;

namespace RJWModManager
{
    public enum SortAlgo { Topological, Alphabetical }

    /// <summary>
    /// Load-order sorting in the spirit of RimSort / RimPy.
    /// The enabled mods are split into tiers — 0: Harmony, Prepatcher, Core, DLC; 1: frameworks and «load first» mods;
    /// 2: everything else; 3: «load last» mods — and each tier is sorted on its own by the rules:
    /// About.xml dependencies, loadAfter / loadBefore (and their force… variants), the «Load after» rules of My list.
    /// Topological: Kahn's algorithm by levels, alphabetical inside a level (RimSort's default).
    /// Alphabetical: mods in alphabetical order, each one's prerequisites inserted right before it (RimPy).
    /// KeepCurrent: instead of names, the current position breaks ties — as few moves as the rules allow.
    /// </summary>
    public class Sorter
    {
        public class Edge { public Mod Before, After; public string Why; public int Strength; }   // strength: 3 my rule / dependency, 2 force, 1 load rule
        public class Result
        {
            public List<Mod> Order = new List<Mod>();
            public Dictionary<Mod, int> Tier = new Dictionary<Mod, int>();
            public Dictionary<Mod, List<string>> Reasons = new Dictionary<Mod, List<string>>();
            public List<string> Problems = new List<string>();
            public int Moved;
        }

        static readonly string[] Tier0Fixed = { "brrainz.harmony", "zetrar.prepatcher", "ludeon.rimworld", "ludeon.rimworld.royalty", "ludeon.rimworld.ideology", "ludeon.rimworld.biotech", "ludeon.rimworld.anomaly", "ludeon.rimworld.odyssey" };
        /// <summary>Libraries that everything else builds on.</summary>
        public static readonly string[] Frameworks =
        {
            "unlimitedhugs.hugslib", "oskarpotocki.vanillafactionsexpanded.core", "imranfish.xmlextensions", "erdelf.humanoidalienraces",
        };

        readonly ModDb db; readonly List<Mod> mods; readonly List<Rule> rules;
        readonly Dictionary<Mod, int> cur = new Dictionary<Mod, int>();
        readonly List<Edge> edges = new List<Edge>();
        readonly Result res = new Result();
        public SortAlgo Algo = SortAlgo.Topological;
        public bool KeepCurrent;

        public Sorter(ModDb db, List<Mod> activeInOrder, List<Rule> myRules)
        {
            this.db = db; mods = activeInOrder.Distinct().ToList(); rules = myRules ?? new List<Rule>();
            for (int i = 0; i < mods.Count; i++) cur[mods[i]] = i;
        }

        public Result Run()
        {
            BuildEdges();
            AssignTiers();
            foreach (var t in Enumerable.Range(0, 4))
            {
                var group = mods.Where(m => res.Tier[m] == t).ToList();
                if (group.Count == 0) continue;
                var set = new HashSet<Mod>(group);
                var es = edges.Where(e => set.Contains(e.Before) && set.Contains(e.After)).ToList();
                res.Order.AddRange(Algo == SortAlgo.Alphabetical ? Alphabetical(group, es) : Topological(group, es));
            }
            for (int i = 0; i < res.Order.Count; i++) if (cur[res.Order[i]] != i) res.Moved++;
            return res;
        }

        // ---------------- rules → edges ----------------
        void Add(Mod before, Mod after, string why, int strength)
        {
            if (before == null || after == null || before == after) return;
            if (edges.Any(e => e.Before == before && e.After == after)) return;
            edges.Add(new Edge { Before = before, After = after, Why = why, Strength = strength });
        }
        List<Mod> ById(string id)
        {
            id = U.Norm(id ?? ""); if (id.EndsWith("_steam")) id = id.Substring(0, id.Length - 6);
            return mods.Where(m => m.PackageId == id).ToList();
        }
        void BuildEdges()
        {
            foreach (var m in mods)
            {
                var a = m.About; if (a == null) continue;
                foreach (var d in a.Deps)
                    foreach (var id in new[] { d.PackageId }.Concat(d.Alternatives))
                        foreach (var x in ById(id)) Add(x, m, L.T("зависимость: ") + x.Name, 3);
                foreach (var id in a.ForceLoadAfter) foreach (var x in ById(id)) Add(x, m, L.T("после ") + x.Name + " (forceLoadAfter)", 2);
                foreach (var id in a.ForceLoadBefore) foreach (var x in ById(id)) Add(m, x, L.T("перед ") + x.Name + " (forceLoadBefore)", 2);
                foreach (var id in a.LoadAfter) foreach (var x in ById(id)) Add(x, m, L.T("после ") + x.Name + " (loadAfter)", 1);
                foreach (var id in a.LoadBefore) foreach (var x in ById(id)) Add(m, x, L.T("перед ") + x.Name + " (loadBefore)", 1);
            }
            foreach (var r in rules.Where(r => r.Type == Rule.After && !string.IsNullOrWhiteSpace(r.A) && !string.IsNullOrWhiteSpace(r.B)))
                foreach (var a in mods.Where(m => Compat.RuleMatch(r.A, m)))
                    foreach (var b in mods.Where(m => Compat.RuleMatch(r.B, m)))
                        Add(b, a, L.T("после ") + b.Name + L.T(" (мой список)"), 3);
            // the game's own order: Harmony and Prepatcher before Core, Core before the DLCs, the DLCs in release order
            var fixedMods = Tier0Fixed.Select(id => mods.FirstOrDefault(m => m.PackageId == id)).Where(m => m != null).ToList();
            for (int i = 1; i < fixedMods.Count; i++) Add(fixedMods[i - 1], fixedMods[i], L.T("порядок игры: после ") + fixedMods[i - 1].Name, 3);
        }

        // ---------------- tiers ----------------
        void AssignTiers()
        {
            var top = new HashSet<Mod>(); var bottom = new HashSet<Mod>();
            foreach (var r in rules)
            {
                if (r.Type == Rule.Top) foreach (var m in mods.Where(m => Compat.RuleMatch(r.A, m))) top.Add(m);
                if (r.Type == Rule.Bottom) foreach (var m in mods.Where(m => Compat.RuleMatch(r.A, m))) bottom.Add(m);
            }
            foreach (var m in mods)
            {
                int t = 2;
                if (Tier0Fixed.Contains(m.PackageId)) t = 0;
                else if (bottom.Contains(m)) t = 3;
                else if (Frameworks.Contains(m.PackageId) || top.Contains(m)) t = 1;
                res.Tier[m] = t;
                if (t == 0) Reason(m, L.T("ядро игры / Harmony — в самом начале"));
                else if (t == 1) Reason(m, top.Contains(m) ? L.T("«в начале» (мой список)") : L.T("фреймворк — в начале"));
                else if (t == 3) Reason(m, L.T("«в конце» (мой список)"));
            }
            // a mod that must load before a higher-tier one is pulled up to that tier; one that must load after
            // a «load last» mod is pushed down with it
            for (bool changed = true; changed;)
            {
                changed = false;
                foreach (var e in edges)
                {
                    int tb = res.Tier[e.Before], ta = res.Tier[e.After];
                    if (tb <= ta) continue;
                    if (tb == 3 && bottom.Contains(e.Before)) { res.Tier[e.After] = 3; Reason(e.After, L.T("в конце вслед за ") + e.Before.Name); }
                    else { res.Tier[e.Before] = ta; Reason(e.Before, L.T("поднят выше: его требует ") + e.After.Name); }
                    changed = true;
                }
            }
        }

        // ---------------- algorithms ----------------
        IComparer<Mod> TieBreak()
        {
            if (KeepCurrent) return Comparer<Mod>.Create((x, y) => cur[x].CompareTo(cur[y]));
            return Comparer<Mod>.Create((x, y) =>
            {
                int fx = Array.IndexOf(Tier0Fixed, x.PackageId), fy = Array.IndexOf(Tier0Fixed, y.PackageId);
                if (fx >= 0 || fy >= 0) return (fx < 0 ? 99 : fx).CompareTo(fy < 0 ? 99 : fy);
                int c = string.Compare(x.Name, y.Name, StringComparison.OrdinalIgnoreCase);
                return c != 0 ? c : string.CompareOrdinal(x.PackageId, y.PackageId);
            });
        }

        List<Mod> Topological(List<Mod> group, List<Edge> es)
        {
            var cmp = TieBreak();
            var preds = group.ToDictionary(m => m, m => new HashSet<Mod>());
            foreach (var e in es) preds[e.After].Add(e.Before);
            var outList = new List<Mod>(); var left = new HashSet<Mod>(group);
            while (left.Count > 0)
            {
                var ready = left.Where(m => preds[m].All(p => !left.Contains(p))).ToList();
                if (ready.Count == 0) { BreakCycle(left, preds, es, cmp); continue; }
                if (KeepCurrent)
                {   // one at a time: the earliest available mod in the current order → as few moves as possible
                    var m = ready.OrderBy(x => x, cmp).First();
                    outList.Add(m); left.Remove(m);
                }
                else
                {   // a whole level at once, alphabetically (RimSort)
                    ready.Sort(cmp);
                    outList.AddRange(ready); foreach (var m in ready) left.Remove(m);
                }
            }
            foreach (var m in outList) ExplainPreds(m, preds[m], es);
            return outList;
        }

        List<Mod> Alphabetical(List<Mod> group, List<Edge> es)
        {
            var cmp = TieBreak();
            var preds = group.ToDictionary(m => m, m => new HashSet<Mod>());
            foreach (var e in es) preds[e.After].Add(e.Before);
            var outList = new List<Mod>(); var placed = new HashSet<Mod>(); var visiting = new HashSet<Mod>();
            Action<Mod> insert = null;
            insert = m =>
            {
                if (placed.Contains(m)) return;
                if (!visiting.Add(m)) { Problem(L.T("Цикл правил порядка через «") + m.Name + L.T("» — одно правило пропущено")); return; }
                foreach (var p in preds[m].OrderBy(x => x, cmp)) insert(p);       // prerequisites right before the mod (RimPy)
                visiting.Remove(m);
                if (placed.Add(m)) outList.Add(m);
            };
            foreach (var m in group.OrderBy(x => x, cmp)) insert(m);
            foreach (var m in outList) ExplainPreds(m, preds[m], es);
            return outList;
        }

        /// <summary>No mod is free: rules form a loop. The weakest rule inside the loop is dropped and reported.</summary>
        void BreakCycle(HashSet<Mod> left, Dictionary<Mod, HashSet<Mod>> preds, List<Edge> es, IComparer<Mod> cmp)
        {
            var inLoop = es.Where(e => left.Contains(e.Before) && left.Contains(e.After) && preds[e.After].Contains(e.Before))
                           .OrderBy(e => e.Strength).ThenByDescending(e => e.After, cmp).FirstOrDefault();
            if (inLoop == null) { var m = left.OrderBy(x => x, cmp).First(); preds[m].Clear(); return; }
            preds[inLoop.After].Remove(inLoop.Before);
            Problem(L.T("Правила порядка противоречат друг другу (цикл). Пропущено: «") + inLoop.After.Name + "» " + inLoop.Why);
        }

        void ExplainPreds(Mod m, HashSet<Mod> preds, List<Edge> es)
        {
            foreach (var e in es.Where(e => e.After == m && preds.Contains(e.Before)).OrderByDescending(e => e.Strength).Take(3)) Reason(m, e.Why);
            foreach (var e in es.Where(e => e.Before == m).OrderByDescending(e => e.Strength).Take(2)) Reason(m, L.T("перед ") + e.After.Name);
        }
        void Reason(Mod m, string why)
        {
            List<string> l; if (!res.Reasons.TryGetValue(m, out l)) res.Reasons[m] = l = new List<string>();
            if (!l.Contains(why)) l.Add(why);
        }
        void Problem(string p) { if (!res.Problems.Contains(p)) { res.Problems.Add(p); Log.Warn("Сортировка: " + p); } }
    }
}
