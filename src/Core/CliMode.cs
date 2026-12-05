using System;
using System.IO;
using System.Linq;
using System.Threading;

namespace RJWModManager
{
    /// <summary>Console mode for testing:  &lt;compat|search|mods|update|paths&gt; &lt;gameDir&gt; &lt;workshopDir&gt; &lt;configDir&gt; [version] ...</summary>
    public static class CliMode
    {
        /// <summary>a[0] = "--cli", a[1] = command.</summary>
        public static int Run(string[] a)
        {
            var args = a.Skip(1).ToArray();
            if (args.Length > 0 && args[0] == "paths")
            {
                Console.WriteLine("platform: " + Platform.Name);
                Console.WriteLine("data: " + Settings.DataDir);
                var st = Settings.Load();
                Console.WriteLine("game: " + st.GameDir + "\nworkshop: " + st.WorkshopDir + "\nconfig: " + st.ConfigDir);
                Console.WriteLine("git ok: " + Git.Available + " " + Git.Exe);
                return 0;
            }
            // platform checks: trash <path> | link <link> <target> | unlink <link>
            if (args.Length > 1 && args[0] == "trash") { Console.WriteLine("trash: " + (Platform.Trash(args[1]) ?? "ok")); return 0; }
            if (args.Length > 2 && args[0] == "link") { Console.WriteLine("link: " + (Platform.LinkDir(args[1], args[2]) ?? "ok") + " isLink=" + Platform.IsLink(args[1])); return 0; }
            if (args.Length > 1 && args[0] == "unlink") { Platform.Unlink(args[1]); Console.WriteLine("unlinked, exists=" + Directory.Exists(args[1])); return 0; }
            if (args.Length > 4 && args[0] == "install") { Console.WriteLine("install: " + Git.Install(args[1], args[2], args[3], null, args[4] == "-" ? null : args[4], args.Length > 5 ? args[5] : "Inst")); return 0; }
            if (args.Length > 2 && args[0] == "mingit-pick") { string e; var x = GitSetup.Pick(File.ReadAllText(args[1]), args[2] == "arm64", out e); Console.WriteLine(x == null ? "none: " + e : x.Name + " " + x.Size + " " + x.Sha256 + " " + x.Url); return 0; }
            if (args.Length < 4) { Console.WriteLine("usage: --cli <mods|compat|search|update|paths> <gameDir> <workshopDir> <configDir> [version] ..."); return 2; }
            Log.Init(Settings.DataDir);
            return Cli(a);
        }
        // Console mode for testing:  --cli <compat|search|mods> <gameDir> <workshopDir> <configDir> [version]
        static int Cli(string[] a)
        {
            Console.OutputEncoding = System.Text.Encoding.UTF8;
            L.Lang = Environment.GetEnvironmentVariable("RJWMM_LANG") ?? "ru";
            Log.Line += Console.WriteLine;
            var s = new Settings { GameDir = a[2], WorkshopDir = a[3], ConfigDir = a[4], GameVersionOverride = a.Length > 5 ? a[5] : null };
            var db = ModDb.Scan(s);
            if (a[1] == "mods")
            {
                foreach (var m in db.All.OrderBy(m => m.Active ? m.LoadIndex : 9999))
                    Console.WriteLine((m.Active ? m.LoadIndex.ToString("000") : "---") + " " + m.Source + " " + m.PackageId + " | " + m.Name + " | 1.7:" + m.Supports(db.GameVersion) + " | git:" + m.Branch + " " + (m.Head ?? "").Substring(0, Math.Min(7, (m.Head ?? "").Length)) + " " + m.Remote + (m.RjwRelated ? " [RJW]" : ""));
                if (a.Length > 6 && a[6] == "check") { Git.CheckUpdates(db.All.Where(m => m.IsGit).Take(10).ToList(), m => Console.WriteLine("  " + m.Name + ": " + m.GitState), CancellationToken.None); }
            }
            else if (a[1] == "update")
            {
                var m = db.Find(a[6]);
                Git.CheckUpdates(new System.Collections.Generic.List<Mod> { m }, x => Console.WriteLine("check: " + x.GitState + " " + x.Head + " -> " + x.RemoteHead), CancellationToken.None);
                Console.WriteLine("update: " + Git.Update(m, false) + " head=" + m.Head);
            }
            else if (a[1] == "compat")
            {
                var c = new Compat(db, new CompatOptions { Overlaps = false });
                c.Progress = Console.WriteLine;
                c.WikiRules = Rules.WikiBuiltin();
                c.MyRules = Rules.Load(Rules.FilePath);
                var sw = System.Diagnostics.Stopwatch.StartNew(); c.Run(); Console.WriteLine("compat #1: " + sw.ElapsedMilliseconds + " ms");
                sw.Restart(); var c2 = new Compat(db, new CompatOptions()) { WikiRules = c.WikiRules, MyRules = c.MyRules }; c2.Run(); Console.WriteLine(L.T("compat #2 (кэш): ") + sw.ElapsedMilliseconds + L.T(" ms, находок ") + c2.F.Count + " vs " + c.F.Count);
                File.WriteAllText("/tmp/compat_report.txt", c.Report());
                foreach (var g in c.F.GroupBy(f => f.Level + " / " + f.Kind)) Console.WriteLine(g.Count().ToString().PadLeft(5) + "  " + g.Key);
            }
            else if (a[1] == "search")
            {
                s.SrcGitHub = a.Contains("gh"); s.AboutFetchLimit = 150;
                if (a.Contains("quick")) { s.Keywords = "rjw, licentia"; s.SrcAddonOfAddon = false; }
                var d = new Discovery(s, db); d.Progress = Console.WriteLine;
                if (a.Contains("block")) U.ExtraBlock = new System.Collections.Generic.List<string> { "passer", "licentia" };
                var sw = System.Diagnostics.Stopwatch.StartNew();
                var cts = new CancellationTokenSource();
                var stopArg = a.FirstOrDefault(x => x.StartsWith("stop"));
                if (stopArg != null) cts.CancelAfter(int.Parse(stopArg.Substring(4)) * 1000);
                d.Run(cts.Token);
                Console.WriteLine("search: " + sw.ElapsedMilliseconds + " ms");
                d.WriteFilterLog("/tmp/filter_test.txt");
                foreach (var c in d.Snapshot().OrderBy(x => x.Rank).ThenByDescending(x => x.Updated))
                    Console.WriteLine(c.Rank + " | " + c.DisplayName + " | " + c.Relation + " | " + string.Join(",", c.Versions) + " | " + c.SourcesText + " | " + c.WebUrl + " | " + c.AboutState);
                Console.WriteLine("hidden " + d.Hidden + ", derived: " + string.Join("; ", d.DerivedKeywords().Take(30)));
            }
            return 0;
        }
    }
}
