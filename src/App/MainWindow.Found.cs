using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace RJWModManager
{
    public partial class MainWindow
    {
        Table lvFound; TextBox tbKeywords, tbFoundDetails, tbFoundFilter; ComboBox cbFoundFilter;
        CheckBox sLL, sGG, sGH, sWiki, sAoA, sOnlyVer, sCopies, sFresh; TextBlock lblHidden; Preview prevFound;
        readonly Dictionary<string, List<Candidate>> copies = new Dictionary<string, List<Candidate>>();
        readonly HashSet<string> expanded = new HashSet<string>();
        CheckBox sBySource;
        readonly HashSet<string> collapsedSrc = new HashSet<string>();      // source groups the user closed
        readonly HashSet<string> checkedKeys = new HashSet<string>();       // checked mods (by repository), shared by all their rows
        bool syncingChecks;

        /// <summary>A mod row: the same mod can appear under several source groups, so the row is keyed by group too.</summary>
        sealed class FRef
        {
            public readonly Candidate C; public readonly string Grp; public readonly bool Child;
            public FRef(Candidate c, string grp, bool child) { C = c; Grp = grp; Child = child; }
            public override bool Equals(object o) { var x = o as FRef; return x != null && ReferenceEquals(x.C, C) && x.Grp == Grp && x.Child == Child; }
            public override int GetHashCode() { return C.GetHashCode() ^ (Grp ?? "").GetHashCode() ^ (Child ? 1 : 0); }
        }
        /// <summary>The header row of a source group.</summary>
        sealed class GHead
        {
            public readonly string Grp; public GHead(string g) { Grp = g; }
            public override bool Equals(object o) { var x = o as GHead; return x != null && x.Grp == Grp; }
            public override int GetHashCode() { return Grp.GetHashCode() ^ 0x5a5a; }
        }
        static readonly string[] SrcOrder = { "ll", "wiki", "gitgud", "gitlab", "codeberg", "github", "aoa", "other" };
        static string SrcName(string g)
        {
            switch (g)
            {
                case "ll": return L.T("Каталог Libidinous Loader");
                case "wiki": return L.T("Вики RJW");
                case "gitgud": return "GitGud";
                case "gitlab": return "GitLab.com";
                case "codeberg": return "Codeberg";
                case "github": return "GitHub";
                case "aoa": return L.T("Аддоны для ваших модов");
                default: return L.T("Другие");
            }
        }
        /// <summary>Which search points found this mod.</summary>
        static IEnumerable<string> SrcOf(Candidate c)
        {
            bool any = false;
            if (c.Sources.Any(x => x.StartsWith("LL:"))) { any = true; yield return "ll"; }
            if (c.Sources.Any(x => x.StartsWith("Вики"))) { any = true; yield return "wiki"; }
            if (c.Sources.Contains("GitGud")) { any = true; yield return "gitgud"; }
            if (c.Sources.Contains("GitLab.com")) { any = true; yield return "gitlab"; }
            if (c.Sources.Contains("Codeberg")) { any = true; yield return "codeberg"; }
            if (c.Sources.Contains("GitHub")) { any = true; yield return "github"; }
            if (c.Rank == 1) { any = true; yield return "aoa"; }
            if (!any) yield return "other";
        }
        List<Candidate> CheckedCands()
        {
            if (disc == null) return new List<Candidate>();
            return disc.Snapshot().Where(c => checkedKeys.Contains(c.Key)).ToList();
        }
        /// <summary>A check mark on one row of a mod applies to all its rows; on a group header — to every mod of the group.</summary>
        void OnRowChecked(TRow r)
        {
            if (syncingChecks || lvFound == null) return;
            if (r.Tag is GHead)
            {
                var g = ((GHead)r.Tag).Grp;
                foreach (var x in lvFound.Rows.Where(x => x.Tag is FRef && ((FRef)x.Tag).Grp == g && !((FRef)x.Tag).Child))
                    if (r.Checked) checkedKeys.Add(((FRef)x.Tag).C.Key); else checkedKeys.Remove(((FRef)x.Tag).C.Key);
                if (groupMembers.ContainsKey(g)) foreach (var c in groupMembers[g]) if (r.Checked) checkedKeys.Add(c.Key); else checkedKeys.Remove(c.Key);
            }
            else if (r.Tag is FRef)
            {
                var c = ((FRef)r.Tag).C;
                if (r.Checked) checkedKeys.Add(c.Key); else checkedKeys.Remove(c.Key);
            }
            else return;
            SyncChecks();
        }
        readonly Dictionary<string, List<Candidate>> groupMembers = new Dictionary<string, List<Candidate>>();
        void SyncChecks()
        {
            syncingChecks = true;
            try
            {
                foreach (var x in lvFound.Rows)
                {
                    if (x.Tag is FRef) x.Checked = checkedKeys.Contains(((FRef)x.Tag).C.Key);
                    else if (x.Tag is GHead)
                    {
                        List<Candidate> m; groupMembers.TryGetValue(((GHead)x.Tag).Grp, out m);
                        x.Checked = m != null && m.Count > 0 && m.All(c => checkedKeys.Contains(c.Key));
                    }
                }
            }
            finally { syncingChecks = false; }
        }
        void ToggleSource(string g, bool? open = null)
        {
            bool isOpen = !collapsedSrc.Contains(g);
            bool want = open ?? !isOpen;
            if (want == isOpen) return;
            if (want) collapsedSrc.Remove(g); else collapsedSrc.Add(g);
            FillFound();
        }

        readonly HashSet<string> headFetchAsked = new HashSet<string>(); readonly List<Candidate> needHeadAbout = new List<Candidate>();

        Control FoundPage()
        {
            lvFound = new Table(true, "Группа|90", "Название|370", "Установлен|180", "Статус|150", "Несовместим с|210", "Связь|250", "Версии|110", "Дата обновления|130", "★|46", "Источник|150", "Репозиторий|260", "Описание|420");
            lvFound.Sortable = false;      // groups keep their order: main repository first, its copies under it
            tbFoundDetails = K.Details();
            sLL = K.Chk("Libidinous Loader", S.SrcLL); sGG = K.Chk("GitGud / GitLab / Codeberg", S.SrcGitGud); sGH = K.Chk("GitHub", S.SrcGitHub);
            sWiki = K.Chk(L.T("Вики RJW"), S.SrcWiki); sAoA = K.Chk(L.T("Аддоны для моих аддонов"), S.SrcAddonOfAddon);
            sFresh = K.Chk(L.T("свежий поиск (без кэша)"), false);
            tbKeywords = K.Text(760, S.Keywords);
            cbFoundFilter = K.Combo(260, L.T("Всё найденное (моды)"), L.T("Все связанные с RJW"), L.T("Только не установленные"), L.T("Только установленные"), L.T("Аддоны для моих модов"), L.T("С несовместимостями"), L.T("Без About.xml — скорее не моды"));
            cbFoundFilter.SelectionChanged += (s, e) => FillFound();
            sOnlyVer = K.Chk(L.T("только с поддержкой версии игры"), false); sOnlyVer.IsCheckedChanged += (s, e) => FillFound();
            sCopies = K.Chk(L.T("не группировать копии"), false); sCopies.IsCheckedChanged += (s, e) => FillFound();
            sBySource = K.Chk(L.T("по источникам"), S.FoundBySource);
            sBySource.IsCheckedChanged += (s, e) => { S.FoundBySource = sBySource.On(); try { S.Save(); } catch { } FillFound(); };
            TRow.CheckedChanged += OnRowChecked;
            tbFoundFilter = K.Text(180); K.Debounce(tbFoundFilter, FillFound);
            lblHidden = K.Lbl("", "muted");
            Image pic; TextBlock note;
            var split = K.SplitRight(lvFound, tbFoundDetails, out pic, out note, 430);
            prevFound = new Preview(pic, note);
            var bar1 = K.Bar(K.Btn(L.T("Искать"), () => { var _ = StartSearch(); }, true), K.Btn(L.T("Стоп"), () =>
            {
                if (cts == null || cts.IsCancellationRequested || !busy) return;
                cts.Cancel(); Log.W("Поиск: нажат «Стоп»");
                SetStatus(L.T("Останавливаю поиск… (текущие запросы завершатся, до 30–45 с)"));
            }), sLL, sGG, sGH, sWiki, sAoA, sFresh);
            var bar2 = K.Bar(K.Lbl(L.T("Ключевые слова:")), tbKeywords, K.Btn(L.T("Стандартные"), () => { tbKeywords.Text = new Settings().Keywords; }));
            var bar3 = K.Bar(K.BtnAsync(L.T("Установить отмеченные"), InstallChecked, true), K.Btn(L.T("Открыть страницу"), () => { var c = SelCand(); if (c != null) Open(c.WebUrl); }),
                K.BtnAsync(L.T("Копировать ссылку"), async () => { var c = SelCand(); if (c != null) { await Dlg.Copy(c.CloneUrl ?? c.WebUrl); SetStatus(L.T("Ссылка скопирована: ") + (c.CloneUrl ?? c.WebUrl)); } }),
                K.Btn(L.T("Прочитать About.xml выбранных"), FetchSelectedAbout),
                K.BtnAsync(L.T("Журнал фильтра"), async () => { if (File.Exists(FilterLogPath)) Open(FilterLogPath); else await Dlg.Info(L.T("Журнал появится после первого поиска.")); }),
                K.Btn(L.T("Снять выделение"), () => ClearSel(lvFound, tbFoundDetails, prevFound)),
                K.Btn(L.T("Раскрыть копии"), () => { foreach (var k in copies.Where(x => x.Value.Count > 0).Select(x => x.Key)) expanded.Add(k); FillFound(); }),
                K.Btn(L.T("Свернуть копии"), () => { expanded.Clear(); FillFound(); }),
                K.Btn(L.T("Развернуть источники"), () => { collapsedSrc.Clear(); FillFound(); }),
                K.Btn(L.T("Свернуть источники"), () => { foreach (var g in SrcOrder) collapsedSrc.Add(g); FillFound(); }));
            var bar4 = K.Bar(K.Lbl(L.T("Показать:")), cbFoundFilter, K.Lbl(L.T("Поиск:")), tbFoundFilter, sBySource, sCopies, sOnlyVer, lblHidden);

            lvFound.G.SelectionChanged += (s, e) => { var c = SelCand(); if (c != null) ShowCand(c); else tbFoundDetails.Text = ""; };
            lvFound.G.DoubleTapped += (s, e) =>
            {
                var h = lvFound.SelectedTag as GHead; if (h != null) { ToggleSource(h.Grp); return; }
                var c = SelCand(); if (c == null) return; if (IsGroupHead(c)) ToggleGroup(c); else Open(c.WebUrl);
            };
            lvFound.G.CellPointerPressed += (s, e) =>
            {   // a click on the ▶ column opens / closes the group (a source group on its header row)
                if (lvFound.G.Columns.IndexOf(e.Column) != 1) return;
                var r = e.Row.DataContext as TRow; if (r == null || e.PointerPressedEventArgs.ClickCount != 1) return;
                if (r.Tag is GHead) ToggleSource(((GHead)r.Tag).Grp);
                else if (r.Tag is FRef) ToggleGroup(((FRef)r.Tag).C);
            };
            lvFound.G.KeyDown += (s, e) =>
            {
                if (e.Key == Key.Escape) { ClearSel(lvFound, tbFoundDetails, prevFound); checkedKeys.Clear(); SyncChecks(); e.Handled = true; return; }
                var h = lvFound.SelectedTag as GHead;
                if (h != null && (e.Key == Key.Right || e.Key == Key.Left)) { ToggleSource(h.Grp, e.Key == Key.Right); e.Handled = true; return; }
                var c = SelCand(); if (c == null) return;
                if (e.Key == Key.Right) { ToggleGroup(c, true); e.Handled = true; }
                else if (e.Key == Key.Left) { ToggleGroup(c, false); e.Handled = true; }
            };
            return K.Page(split, bar1, bar2, bar3, bar4);
        }
        static string Copies(int n)
        {
            n = n % 100; if (n >= 11 && n <= 14) return L.T("копий");
            n = n % 10; return n == 1 ? L.T("копия") : n >= 2 && n <= 4 ? L.T("копии") : L.T("копий");
        }
        static string FilterLogPath { get { return Path.Combine(Log.Dir ?? Settings.DataDir, "filter_latest.txt"); } }
        static void WriteFilterLogs(Discovery d)
        {
            try
            {
                d.WriteFilterLog(FilterLogPath);
                File.Copy(FilterLogPath, Path.Combine(Log.Dir ?? Settings.DataDir, "filter_" + DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss") + ".txt"), true);
            }
            catch (Exception ex) { Log.E("Журнал фильтра не записан", ex); }
        }
        Candidate SelCand() { var r = lvFound.SelectedTag as FRef; return r != null ? r.C : null; }

        async Task StartSearch()
        {
            if (Db == null) { await Dlg.Info(L.T("Сначала дождитесь сканирования модов.")); return; }
            if (busy) { await Dlg.Info(L.T("Подождите — выполняется другая операция (") + StatusText + ")"); return; }
            S.SrcLL = sLL.On(); S.SrcGitGud = sGG.On(); S.SrcGitHub = sGH.On(); S.SrcWiki = sWiki.On(); S.SrcAddonOfAddon = sAoA.On(); S.Keywords = tbKeywords.Text;
            var ign = new List<string>(); var kw = Discovery.ParseKeywords(S.Keywords, ign);
            bool webSearch = S.SrcGitGud || S.SrcGitHub;
            if (!S.SrcLL && !S.SrcWiki && !webSearch) { await Dlg.Info(L.T("Не выбран ни один источник. Отметьте хотя бы один: Libidinous Loader, GitGud / GitLab / Codeberg, GitHub или вики RJW.")); return; }
            if (kw.Count == 0 && !S.SrcLL && !S.SrcWiki && !S.SrcAddonOfAddon)
            {
                await Dlg.Info(L.T("Ключевые слова не заданы") + (ign.Count > 0 ? L.T(" (слишком короткие пропускаются: ") + string.Join(", ", ign) + ")" : "") +
                    L.T(", а каталог LL, вики и «аддоны для моих аддонов» выключены — искать нечего.\n\nВпишите слова через запятую, нажмите «Стандартные» или включите каталог LL."));
                return;
            }
            if (kw.Count == 0 && webSearch)
            {
                var ans = await Dlg.Ask(L.T("Пустые ключевые слова"), L.T("Ключевые слова не заданы") + (ign.Count > 0 ? L.T(" (слишком короткие пропускаются: ") + string.Join(", ", ign) + ")" : "") + ".\n\n" +
                    L.T("Поиск пойдёт только по каталогу LL, вики") + (S.SrcAddonOfAddon ? L.T(" и по названиям ваших аддонов") : "") + L.T(". Новые моды, которых нет в каталогах, так не найдутся.\n\n"),
                    L.T("Искать так"), L.T("Подставить стандартные слова"), L.T("Отмена"));
                if (ans != 0 && ans != 1) return;
                if (ans == 1) { tbKeywords.Text = S.Keywords = new Settings().Keywords; }
            }
            try { S.Save(); } catch { }
            disc = new Discovery(S, Db);
            disc.CheckRules = MyRules.Concat(WikiRules).ToList();
            disc.Fresh = sFresh.On();
            disc.Progress = SetStatus;
            disc.Changed = c => { foundDirty = true; };
            cts = new CancellationTokenSource();
            var tok = cts.Token; var d = disc; expanded.Clear(); headFetchAsked.Clear(); needHeadAbout.Clear(); checkedKeys.Clear();
            Log.W("Поиск: источники — " + string.Join(", ", new[] { S.SrcLL ? "LL" : null, S.SrcGitGud ? "GitGud/GitLab/Codeberg" : null, S.SrcGitHub ? "GitHub" + (string.IsNullOrEmpty(Http.GitHubToken) ? "" : " (с токеном)") : null, S.SrcWiki ? "вики" : null, S.SrcAddonOfAddon ? "аддоны для аддонов" : null }.Where(x => x != null)));
            RunBg(L.T("Поиск модов"), () =>
            {
                foundDirty = true;
                try { d.Run(tok); }
                finally { WriteFilterLogs(d); }
            }, () =>
            {
                FillFound(); UpdateNav();
                foundDirty = true;            // one more refresh on the next tick in case something changed while filling
                Log.W("После поиска в таблице строк: " + lvFound.Count + " (фильтр «" + cbFoundFilter.SelectedItem + "»)");
                if (d.WikiRules != null) SetWikiRules(d.WikiRules);
                Log.W("Фильтр: прошли " + d.C.Count + ", скрыто " + d.Hidden + " (встроенным " + d.HiddenCore + ", вашими словами " + d.HiddenUser.Count + ") → " + FilterLogPath);
                SetStatus(L.T("Поиск завершён: найдено ") + d.C.Count + L.T(", скрыто фильтром ") + d.Hidden + L.T(" · журнал фильтра: ") + FilterLogPath);
            });
        }

        void FillFound()
        {
            if (disc == null || lvFound == null) return;
            try { using (Ui.Op("Заполнение таблицы «Найденные»")) lock (disc.Sync) FillFoundInner(); }       // search threads add sources to candidates under the same lock
            catch (Exception ex) { Log.E("Заполнение таблицы «Найденные»", ex); foundDirty = true; }   // retried on the next tick
        }
        void FillFoundInner()
        {
            var list = disc.Snapshot();
            var f = NormSearch(tbFoundFilter.Text);
            var sw = Stopwatch.StartNew();
            var outRows = new List<TRow>();
            // repository names whose checked copies all lack About.xml: unchecked copies of them are not mods either
            var notModNames = new HashSet<string>(list.GroupBy(Discovery.RepoName)
                .Where(g => g.Any(NoAbout) && !g.Any(x => x.About != null)).Select(g => g.Key));
            int fi = cbFoundFilter.SelectedIndex;
            var rows = new List<Candidate>();
            foreach (var c in list.OrderBy(x => x.Installed ? 1 : 0).ThenBy(x => x.Rank).ThenByDescending(x => x.Updated ?? DateTime.MinValue))
            {
                // the content filter is also applied here, so nothing unfiltered can appear while a search is still collecting
                if (U.IsMinorContent(c.Name, c.Repo, c.Description, c.About != null ? c.About.Name : null, c.About != null ? c.About.Description : null)) continue;
                if (U.UserBlockWord(c.Name, c.Repo, c.Description, c.About != null ? c.About.Name : null, c.About != null ? c.About.Description : null) != null) continue;
                bool noAbout = NoAbout(c) || (c.About == null && !c.AboutTried && notModNames.Contains(Discovery.RepoName(c)));
                if (fi == 6) { if (!noAbout) continue; }
                else if (noAbout) continue;
                switch (fi)
                {
                    case 1: if (c.Rank > 4) continue; break;
                    case 2: if (c.Rank > 4) continue; break;        // installed / not installed: decided per group below,
                    case 3: break;                                    // so opening a group can't pull in or drop copies
                    case 4: if (c.Rank != 1) continue; break;
                    case 5: if (c.IncompatWith.Count == 0) continue; break;
                }
                if (sOnlyVer.On() && !c.Has(Db.GameVersion)) continue;
                rows.Add(c);
            }
            copies.Clear();
            // repository names of your git mods: copies whose About.xml is not read yet are recognised by them
            var myRepoNames = new HashSet<string>(Db.All.Where(m => m.Remote != null)
                .Select(m => { var u = U.NormUrl(m.Remote).TrimEnd('/'); return u.Substring(u.LastIndexOf('/') + 1).ToLowerInvariant(); }));
            if (sCopies.On() && (fi == 2 || fi == 3))
            {
                Func<Candidate, bool> have = c => c.Installed || IsExactInstall(c) || (string.IsNullOrEmpty(c.PackageId) && myRepoNames.Contains(Discovery.RepoName(c)));
                rows = rows.Where(c => fi == 2 ? !have(c) : (c.Installed || IsExactInstall(c))).ToList();
            }
            if (!sCopies.On())
            {
                // one row per mod: forks / re-uploads with the same packageId (or the same name) are folded into it
                var grouped = new List<Candidate>();
                var pidByRepoName = new Dictionary<string, string>();
                foreach (var c in list.Where(c => !string.IsNullOrEmpty(c.PackageId)))
                { var rn = Discovery.RepoName(c); if (!pidByRepoName.ContainsKey(rn)) pidByRepoName[rn] = c.PackageId; }
                Func<Candidate, string> gkey = c =>
                {
                    if (!string.IsNullOrEmpty(c.PackageId)) return "id:" + c.PackageId;
                    string pid; return pidByRepoName.TryGetValue(Discovery.RepoName(c), out pid) ? "id:" + pid : "repo:" + Discovery.RepoName(c);
                };
                foreach (var g in rows.GroupBy(gkey))
                {
                    if (fi == 2 || fi == 3)
                    {
                        // the whole group is one mod: it counts as installed if you have any copy of it
                        bool have = g.Any(c => c.Installed) || (g.Key.StartsWith("id:") ? Db.IsInstalled(g.Key.Substring(3)) : myRepoNames.Contains(g.Key.Substring(5)));
                        if (fi == 2 && have) continue;
                        if (fi == 3)
                        {
                            if (!have) continue;
                            // only your own copies are shown, without other people's forks
                            var mineCopies = g.Where(IsExactInstall).ToList();
                            if (mineCopies.Count == 0) mineCopies.Add(g.FirstOrDefault(c => c.Installed) ?? g.First());
                            foreach (var m in mineCopies) { copies[m.Key] = new List<Candidate>(); grouped.Add(m); }
                            continue;
                        }
                    }
                    // main = the original: the repo named in the mod's own About.xml <url>, then the LL catalog / wiki entry,
                    // then the repo with the most forks, then your installed copy, then the freshest one
                    var aboutUrls = new HashSet<string>(g.Where(c => c.About != null && !string.IsNullOrEmpty(c.About.Url)).Select(c => U.NormUrl(c.About.Url)));
                    var main = g.OrderBy(c => aboutUrls.Contains(c.Key) ? 0 : 1)
                                .ThenBy(c => c.Sources.Any(x => x.StartsWith("LL:")) ? 0 : c.Sources.Any(x => x.StartsWith("Вики")) ? 1 : 2)
                                .ThenByDescending(c => c.Forks)
                                .ThenBy(c => c.InstalledMod != null && c.InstalledMod.Remote != null && U.NormUrl(c.InstalledMod.Remote) == c.Key ? 0 : 1)
                                .ThenBy(c => c.Has(Db.GameVersion) ? 0 : 1)
                                .ThenByDescending(c => c.Updated ?? DateTime.MinValue).First();
                    copies[main.Key] = g.Where(c => c != main).ToList();
                    grouped.Add(main);
                }
                var order = rows.Select((c, i) => new { c, i }).ToDictionary(x => x.c, x => x.i);
                rows = grouped.OrderBy(c => order[c]).ToList();
            }
            if (f != "")
            {
                Func<Candidate, bool> hit = x => NormSearch(x.DisplayName + " " + x.Repo + " " + x.Description + " " + x.Relation + " " + x.PackageId).Contains(f);
                rows = rows.Where(c => { List<Candidate> g; return hit(c) || (copies.TryGetValue(c.Key, out g) && g.Any(hit)); }).ToList();
            }
            Action<IEnumerable<Candidate>, string> emit = (heads, grp) =>
            {
                foreach (var c in heads)
                {
                    List<Candidate> cp; copies.TryGetValue(c.Key, out cp);
                    bool open = cp != null && cp.Count > 0 && expanded.Contains(c.Key);
                    outRows.Add(FoundRow(c, cp, open, false, grp));
                    if (c.About == null && !c.AboutTried && c.CloneUrl != null && headFetchAsked.Add(c.Key)) needHeadAbout.Add(c);
                    if (open) foreach (var x in cp.OrderByDescending(x => x.Has(Db.GameVersion)).ThenByDescending(x => x.Updated ?? DateTime.MinValue)) outRows.Add(FoundRow(x, null, false, true, grp));
                }
            };
            groupMembers.Clear();
            if (sBySource.On())
            {
                // one group per search point; a mod found by several of them is shown in each (its check mark is shared)
                var t = Pal.Cur;
                foreach (var g in SrcOrder)
                {
                    var heads = rows.Where(c =>
                    {
                        if (SrcOf(c).Contains(g)) return true;
                        List<Candidate> cp; return copies.TryGetValue(c.Key, out cp) && cp.Any(x => SrcOf(x).Contains(g));
                    }).ToList();
                    if (heads.Count == 0) continue;
                    groupMembers[g] = heads;
                    bool open = !collapsedSrc.Contains(g);
                    var cells = new string[12];
                    for (int i = 0; i < cells.Length; i++) cells[i] = "";
                    cells[0] = open ? "▼" : "▶";
                    cells[1] = SrcName(g) + "   —   " + heads.Count + " " + L.T("модов") + (open ? "" : L.T("   (свёрнуто)"));
                    cells[2] = heads.Count(c => c.Installed) > 0 ? L.T("установлено: ") + heads.Count(c => c.Installed) : "";
                    var hr = new TRow(new GHead(g), cells, Pal.Br(t.Fore), Pal.Br(t.Header), L.T("Клик по ▼/▶ или двойной клик — свернуть/развернуть; галочка — отметить все моды группы")) { IsHeader = true };
                    hr.Paint(0, Pal.Br(t.Accent)).Paint(2, Pal.Br(t.Muted)).Bold(1);
                    outRows.Add(hr);
                    if (open) emit(heads, g);
                }
            }
            else emit(rows, "");
            lvFound.SetRows(outRows);
            SyncChecks();
            if (needHeadAbout.Count > 0 && disc != null)
            {   // group heads whose About.xml was never read (their copies came from the cache): read them now
                var need = needHeadAbout.ToList(); needHeadAbout.Clear(); var d = disc;
                Log.D("About.xml главных в группах: " + need.Count);
                Task.Run(() => d.FetchMany(need)).ContinueWith(t => { foundDirty = true; });
            }
            Log.D("Таблица «Найденные»: " + outRows.Count + " строк за " + Log.Ms(sw.ElapsedMilliseconds));
            int noA = list.Count(NoAbout);
            lblHidden.Text = L.T("Показано ") + lvFound.Count + L.T(" из ") + list.Count + (noA > 0 && fi != 6 ? L.T(" · без About.xml (отдельно): ") + noA : "") + (copies.Count > 0 ? L.T(" · групп с копиями: ") + copies.Count(x => x.Value.Count > 0) + L.T(" (копий ") + copies.Values.Sum(x => x.Count) + ")" : "") + L.T(" · не установлено ") + list.Count(x => !x.Installed) + L.T(" · скрыто фильтром: ") + disc.Hidden;
            SetNavText(P_FOUND, list.Count.ToString());
        }

        TRow FoundRow(Candidate c, List<Candidate> cp, bool open, bool child, string grp)
        {
            var t = Pal.Cur;
            int n = cp != null ? cp.Count : 0;
            bool newerCopy = n > 0 && !c.Has(Db.GameVersion) && cp.Any(x => x.Has(Db.GameVersion));
            string arrow = child ? "    └" : n > 0 ? (open ? "▼ " : "▶ ") + (n + 1) : "";
            string owner = c.Repo.Contains("/") ? c.Repo.Substring(0, c.Repo.IndexOf('/')) : c.Repo;
            // a group head stands for the whole group: name from any About.xml in it, installed state of the copy you have
            var withAbout = c.About != null ? c : (cp != null ? cp.FirstOrDefault(x => x.About != null && !string.IsNullOrEmpty(x.About.Name)) : null);
            var display = withAbout != null ? withAbout.DisplayName : c.DisplayName;
            var mine = child ? null : MineInGroup(c);
            string name = child ? L.T("копия: ") + c.DisplayName + "  — " + owner
                        : display + (n > 0 ? L.T("   (главный · +") + n + " " + Copies(n) + (newerCopy ? L.T(", есть с ") + Db.GameVersion : "") + ")" : "");
            Sev si, ss; string inst, st;
            if (!child && mine != null && mine != c)
            {
                var mineOwner = mine.Repo.Contains("/") ? mine.Repo.Substring(0, mine.Repo.IndexOf('/')) : mine.Repo;
                inst = InstalledText(mine, out si) + " · " + L.T("ваша копия: ") + mineOwner; st = CandStatus(mine, out ss);
            }
            else { inst = InstalledText(c, out si); st = CandStatus(c, out ss); }
            var back = c.IncompatWith.Count > 0 ? t.RowErr : c.Rank == 1 && !c.Installed ? t.RowMine : t.Input;
            if (child) back = Pal.Blend(back, t.Fore, 0.05);
            if (grp != "") arrow = "   " + arrow;      // indented under the source header
            var r = new TRow(new FRef(c, grp, child), new[] { arrow, name, inst, st, c.IncompatWith.Count > 0 ? "✖ " + string.Join(", ", c.IncompatWith) : "", c.Relation, string.Join(", ", c.Versions),
                c.Updated.HasValue ? c.Updated.Value.ToString("yyyy-MM-dd") : "", c.Stars >= 0 ? c.Stars.ToString() : "", L.Sources(c.SourcesText), c.Host + "/" + c.Repo, U.Short(c.Description, 200) },
                B(c.Installed ? t.Muted : t.Fore), B(back), c.DisplayName + "\n" + c.WebUrl + (n > 0 ? L.T("\nКлик по ▶ или двойной клик — показать копии") : ""));
            r.Paint(0, B(t.Accent));
            if (child) r.Paint(1, B(t.Muted));
            else if (n > 0) r.Bold(1);
            r.Paint(2, B(si == Sev.Good ? t.TxtOk : si == Sev.Warn ? t.TxtWarn : t.Muted));
            r.Paint(3, SevFore(ss));
            r.Paint(4, B(t.TxtErr));
            if (c.Versions.Count > 0 && !c.Has(Db.GameVersion)) r.Paint(6, B(t.TxtWarn));
            return r;
        }

        /// <summary>Repository checked and has no About.xml: not a RimWorld mod (or not laid out as one).</summary>
        static bool NoAbout(Candidate c) { return c.About == null && c.NoAboutFile && !c.Installed; }
        Candidate MineInGroup(Candidate c)
        {
            if (IsExactInstall(c)) return c;
            List<Candidate> cp; return copies.TryGetValue(c.Key, out cp) ? cp.FirstOrDefault(IsExactInstall) : null;
        }
        string HeadInstalled(Candidate c, out Sev sev)
        {
            var mine = MineInGroup(c);
            if (mine != null && mine != c)
                return InstalledText(mine, out sev) + " · " + L.T("ваша копия: ") + (mine.Repo.Contains("/") ? mine.Repo.Substring(0, mine.Repo.IndexOf('/')) : mine.Repo);
            return InstalledText(c, out sev);
        }
        string HeadStatus(Candidate c, out Sev sev) { var mine = MineInGroup(c); return CandStatus(mine ?? c, out sev); }

        bool IsGroupHead(Candidate c) { List<Candidate> cp; return c != null && copies.TryGetValue(c.Key, out cp) && cp.Count > 0; }
        void ToggleGroup(Candidate c, bool? open = null)
        {
            if (!IsGroupHead(c)) return;
            bool now = expanded.Contains(c.Key);
            bool want = open.HasValue ? open.Value : !now;
            if (want == now) return;
            if (want) expanded.Add(c.Key); else expanded.Remove(c.Key);
            FillFound();
            List<Candidate> cp;
            if (want && copies.TryGetValue(c.Key, out cp) && disc != null)
            {
                var need = cp.Where(x => x.About == null && x.CloneUrl != null).ToList();
                if (need.Count > 0)
                {
                    var d = disc; SetStatus(L.T("Читаю About.xml копий (") + need.Count + ")…");
                    Task.Run(() => { using (Log.Time("About.xml копий группы " + c.DisplayName + " (" + need.Count + ")", 15000)) d.FetchMany(need); })
                        .ContinueWith(t => { if (t.Exception != null) Log.E("About.xml копий", t.Exception.GetBaseException()); foundDirty = true; SetStatus(L.T("About.xml копий прочитан: ") + need.Count); });
                }
            }
        }

        void ShowCand(Candidate c)
        {
            if (c == null) return;
            if (disc != null)
                prevFound.Load(c.InstalledMod != null && c.Installed ? Preview.Local(c.InstalledMod.Folder) : null, disc.PreviewUrls(c));
            var a = c.About; Sev s1, s2;
            var t = new List<string>
            {
                c.DisplayName + (c.PackageId != null ? "   [" + c.PackageId + "]" : ""),
                HeadInstalled(c, out s1) + L.T("   ·   Статус: ") + HeadStatus(c, out s2) + L.T("   ·   Связь: ") + c.Relation,
                L.T("Страница: ") + c.WebUrl + L.T("   ·   Клонировать: ") + (c.CloneUrl ?? c.ZipUrl) + (c.Branch != null ? L.T(" (ветка ") + c.Branch + ")" : "") + (c.Subdir != null ? L.T(" подпапка: ") + c.Subdir : ""),
                L.T("Источники: ") + L.Sources(c.SourcesText) + (c.Category != null ? L.T(" · категория LL: ") + c.Category : "") + L.T("   ·   Автор: ") + ((a != null && !string.IsNullOrEmpty(a.Author)) ? a.Author : c.Author),
                L.T("Версии RimWorld: ") + (c.Versions.Count > 0 ? string.Join(", ", c.Versions) : "?") + "   ·   About.xml: " + c.AboutState,
            };
            if (c.InstalledMod != null) t.Add(L.T("У вас: ") + c.InstalledMod.Name + " — " + c.InstalledMod.Folder);
            if (c.IncompatWith.Count > 0) t.Add(L.T("✖ Несовместим с вашими: ") + string.Join(", ", c.IncompatWith));
            if (a != null)
            {
                if (a.Deps.Count > 0) t.Add(L.T("Зависимости: ") + string.Join(", ", a.Deps.Select(d => (d.DisplayName ?? d.PackageId) + (Db.IsActive(d.PackageId) ? " ✓" : Db.IsInstalled(d.PackageId) ? L.T(" (установлен, выключен)") : L.T(" ✗ нет")))));
                if (a.LoadAfter.Count > 0) t.Add(L.T("Грузится после: ") + string.Join(", ", a.LoadAfter));
            }
            List<Candidate> cp;
            if (copies.TryGetValue(c.Key, out cp) && cp.Count > 0)
            {
                t.Add(""); t.Add(L.T("Это главный репозиторий группы. Другие копии / форки (") + cp.Count + L.T(") — раскройте группу ▶, чтобы выбрать любую:"));
                foreach (var x in cp.OrderByDescending(x => x.Updated ?? DateTime.MinValue))
                    t.Add("   • " + x.WebUrl + L.T("   версии: ") + (x.Versions.Count > 0 ? string.Join(", ", x.Versions) : "?") + L.T("   обновлён: ") + (x.Updated.HasValue ? x.Updated.Value.ToString("yyyy-MM-dd") : "?") + "   " + L.Sources(x.SourcesText));
            }
            t.Add(""); t.Add(U.Short(a != null && !string.IsNullOrEmpty(a.Description) ? a.Description : c.Description, 1500));
            tbFoundDetails.Text = string.Join("\n", t);
        }

        void FetchSelectedAbout()
        {
            var sel = new[] { SelCand() }.Where(x => x != null).Concat(CheckedCands()).Distinct().Where(c => c.CloneUrl != null).ToList();
            if (sel.Count == 0 || disc == null) return;
            var d = disc;
            RunBg(L.T("Чтение About.xml (") + sel.Count + ")", () =>
            {
                foreach (var c in sel) { d.FetchAbout(c); d.Reclassify(c); }
                AboutCache.Save();
                WriteFilterLogs(d);
            }, () => { FillFound(); ShowCand(SelCand()); });
        }

        // ================= install =================
        enum InstallChoice { Skip, Replace, Alongside, CancelAll }

        async Task InstallChecked()
        {
            var sel = CheckedCands();
            if (sel.Count == 0) sel = lvFound.SelectedTags.OfType<FRef>().Select(r => r.C).Distinct().ToList();
            if (sel.Count == 0) { await Dlg.Info(L.T("Отметьте галочками моды для установки.")); return; }
            if (Db == null || !Directory.Exists(Db.ModsDir)) { await Dlg.Info(L.T("Папка Mods не найдена: ") + (Db != null ? Db.ModsDir : "")); return; }
            if (sel.Any(c => c.ZipUrl == null) && !Git.Available) { await Dlg.Info(Platform.GitInstallHint()); return; }
            var warn = sel.Where(c => c.Installed).Select(c => L.T("• уже установлен: ") + c.DisplayName)
                .Concat(sel.Where(c => c.IncompatWith.Count > 0).Select(c => L.T("• ✖ несовместим с ") + string.Join(", ", c.IncompatWith) + ": " + c.DisplayName))
                .Concat(sel.Where(c => c.Versions.Count > 0 && !c.Has(Db.GameVersion)).Select(c => L.T("• нет версии ") + Db.GameVersion + ": " + c.DisplayName))
                .Concat(sel.Where(c => c.Versions.Count == 0).Select(c => L.T("• версия неизвестна (About.xml не прочитан): ") + c.DisplayName)).ToList();
            var msg = L.T("Установить в ") + Db.ModsDir + ":\n\n" + string.Join("\n", sel.Take(25).Select(c => "• " + c.DisplayName + "  ← " + (c.CloneUrl ?? c.ZipUrl))) + (sel.Count > 25 ? "\n…" : "") +
                (warn.Count > 0 ? L.T("\n\nОбратите внимание:\n") + string.Join("\n", warn.Take(15)) : "") +
                L.T("\n\nПосле установки включите моды в игре (менеджер модов RimWorld). Порядок и ModsConfig программа не меняет.");
            if (!await Dlg.OkCancel(msg, L.T("Установка"))) return;

            // ---- already installed: ask what to do (skip / replace / alongside) ----
            var plan = new List<Tuple<Candidate, InstallChoice, Mod>>();
            InstallChoice? forAll = null;
            foreach (var c in sel)
            {
                var old = ExistingFor(c);
                if (old == null) { plan.Add(Tuple.Create(c, InstallChoice.Alongside, (Mod)null)); continue; }
                bool canReplace = old.Source != "Workshop" && old.Source != "Игра";
                InstallChoice ch;
                if (forAll.HasValue) ch = forAll.Value == InstallChoice.Replace && !canReplace ? InstallChoice.Skip : forAll.Value;
                else
                {
                    var text = L.F("«{0}» уже установлен:", c.DisplayName) + "\n\n" +
                               "  " + old.Name + "  [" + old.PackageId + "]\n" +
                               "  " + L.T("Источник: ") + L.T(old.Source) + (old.Remote != null ? "  ·  " + U.NormUrl(old.Remote) : "") + "\n" +
                               "  " + L.T("Папка: ") + old.Folder + (old.Active ? "\n  " + L.T("Мод включён в игре.") : "") + "\n\n" +
                               L.T("Новый источник: ") + (c.CloneUrl ?? c.ZipUrl) + "\n\n" +
                               L.T("«Заменить» — старая папка уйдёт в Корзину, новая версия встанет в ту же папку (порядок модов в игре сохранится). «Поставить рядом» — будет вторая копия, RimWorld загрузит только одну из них.");
                    string note = !canReplace && old.Source == "Workshop" ? L.T("Установленная копия из Workshop — её нельзя заменить отсюда: отпишитесь в Steam, иначе Steam вернёт её.") : null;
                    var r = await ConflictDialog(text, canReplace, note);
                    ch = r.Item1;
                    if (r.Item2 && ch != InstallChoice.CancelAll) forAll = ch;
                }
                if (ch == InstallChoice.CancelAll) { Log.W("Установка отменена в окне «уже установлен»"); SetStatus(L.T("Установка отменена")); return; }
                plan.Add(Tuple.Create(c, ch, old));
            }
            if (plan.All(p => p.Item2 == InstallChoice.Skip)) { SetStatus(L.T("Нечего устанавливать: всё пропущено")); return; }

            var results = new List<string>();
            var cache = Path.Combine(Settings.DataDir, "repos");
            var mods = Db.ModsDir;
            RunBg(L.T("Установка ") + plan.Count(p => p.Item2 != InstallChoice.Skip) + L.T(" модов"), () =>
            {
                foreach (var p in plan)
                {
                    var c = p.Item1; var old = p.Item3;
                    if (p.Item2 == InstallChoice.Skip) { results.Add(c.DisplayName + ": " + L.T("пропущен (уже установлен)")); continue; }
                    SetStatus(L.T("Устанавливаю ") + c.DisplayName + "…");
                    string r;
                    if (p.Item2 == InstallChoice.Replace && old != null) r = ReplaceInstall(c, old, cache, results);
                    else
                    {
                        var name = FreeFolderName(mods, c.ZipUrl != null && !string.IsNullOrEmpty(c.Subdir) ? c.Subdir : c.Name);
                        r = c.ZipUrl != null ? Discovery.InstallZip(mods, c, name) : Git.Install(mods, cache, c.CloneUrl, c.Branch, c.Subdir, name);
                        if (old != null) r += L.T(" (рядом с уже установленной копией)");
                    }
                    results.Add(c.DisplayName + ": " + r); Log.W("  " + c.DisplayName + ": " + r);
                }
            }, async () =>
            {
                await Dlg.Info(string.Join("\n", results), L.T("Установка"));
                var bad = results.FirstOrDefault(Git.LooksBroken);
                if (bad != null) await GitBrokenDialog(bad);
                Rescan();
            });
        }

        /// <summary>Skip / Replace / Install alongside / Cancel, with "the same for the rest".</summary>
        async Task<Tuple<InstallChoice, bool>> ConflictDialog(string text, bool canReplace, string replaceNote)
        {
            var choice = InstallChoice.Skip; bool forAll = false;
            var w = new Window { Title = L.T("Мод уже установлен"), SizeToContent = SizeToContent.WidthAndHeight, CanResize = false, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.CenterOwner, FontFamily = FontFamily, Icon = K.Icon };
            var panel = new StackPanel { Margin = new Thickness(20, 18, 20, 16), Spacing = 10, MaxWidth = 700 };
            panel.Children.Add(new SelectableTextBlock { Text = text, TextWrapping = TextWrapping.Wrap });
            if (replaceNote != null) panel.Children.Add(K.Lbl(replaceNote, "warn"));
            var all = K.Chk(L.T("Сделать так же для остальных уже установленных"), false);
            panel.Children.Add(all);
            var bar = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
            Action<string, InstallChoice, bool, bool> mk = (cap, ch, primary, enabled) =>
            {
                var b = new Button { Content = cap, MinWidth = 110, Margin = new Thickness(0, 0, 8, 0), IsEnabled = enabled, HorizontalContentAlignment = HorizontalAlignment.Center };
                if (primary) { b.Classes.Add("primary"); b.IsDefault = true; }
                b.Click += (s, e) => { choice = ch; forAll = all.On(); w.Close(); };
                bar.Children.Add(b);
            };
            mk(L.T("Пропустить"), InstallChoice.Skip, true, true);
            mk(L.T("Заменить"), InstallChoice.Replace, false, canReplace);
            mk(L.T("Поставить рядом"), InstallChoice.Alongside, false, true);
            mk(L.T("Отменить установку"), InstallChoice.CancelAll, false, true);
            panel.Children.Add(bar);
            w.Content = panel;
            await w.ShowDialog(this);
            return Tuple.Create(choice, forAll);
        }

        /// <summary>The installed mod a candidate would duplicate: same repository, or same packageId.</summary>
        Mod ExistingFor(Candidate c)
        {
            if (Db == null) return null;
            var byUrl = Db.All.FirstOrDefault(m => m.Remote != null && U.NormUrl(m.Remote) == c.Key);
            if (byUrl != null) return byUrl;
            return !string.IsNullOrEmpty(c.PackageId) ? Db.Find(c.PackageId) : null;
        }
        static string FreeFolderName(string mods, string name)
        {
            name = U.SafeName(name); var n = name; int i = 2;
            while (Directory.Exists(Path.Combine(mods, n)) || File.Exists(Path.Combine(mods, n))) n = name + "-" + i++;
            return n;
        }
        /// <summary>The old folder is renamed aside, the new one is installed under the old folder name;
        /// on success the old one goes to the Recycle Bin / Trash, on failure it is put back.</summary>
        static string ReplaceInstall(Candidate c, Mod old, string cache, List<string> results)
        {
            var folderName = Path.GetFileName(old.Folder);
            var parked = old.Folder + ".rjwmm-old";
            try { if (Directory.Exists(parked)) return L.T("ошибка: ") + L.T("папка уже существует: ") + parked; Directory.Move(old.Folder, parked); }
            catch (Exception ex) { return L.T("ошибка: ") + L.T("не удалось отодвинуть старую папку (игра запущена?): ") + ex.Message; }
            string r;
            try
            {
                var modsTarget = Path.GetDirectoryName(old.Folder);    // the old copy may live in Mods or elsewhere — replace it in place
                r = c.ZipUrl != null ? Discovery.InstallZip(modsTarget, c, folderName) : Git.Install(modsTarget, cache, c.CloneUrl, c.Branch, c.Subdir, folderName, true);
            }
            catch (Exception ex) { r = L.T("ошибка: ") + ex.Message; }
            bool ok = Directory.Exists(old.Folder) && Platform.FindCi(old.Folder, "About") != null;
            if (ok)
            {
                var err = Platform.Trash(parked);
                if (err == null) { Log.W("Старая копия в Корзине: " + parked); return r + L.T(" · старая копия → Корзина"); }
                Log.Warn("Старая копия не убрана: " + parked + " — " + err);
                return r + L.T(" · ") + L.T("Старая копия не убрана, удалите вручную: ") + parked;
            }
            try
            {
                if (Directory.Exists(old.Folder))
                {   // a failed link is only unlinked — never recurse through it into the repo cache
                    if (Platform.IsLink(old.Folder)) Platform.Unlink(old.Folder);
                    else Directory.Delete(old.Folder, true);
                }
                Directory.Move(parked, old.Folder);
            }
            catch (Exception ex) { Log.E("Возврат старой папки " + parked, ex); return r + L.T(" · ВНИМАНИЕ: старая копия осталась в ") + parked; }
            return r + L.T(" · старая копия возвращена на место");
        }
    }
}
