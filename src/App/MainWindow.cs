using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace RJWModManager
{
    public partial class MainWindow : Window
    {
        Settings S; ModDb Db; List<Rule> MyRules = new List<Rule>(), WikiRules;
        Compat lastCompat; Dictionary<Mod, ModMarks> marks = new Dictionary<Mod, ModMarks>();
        Discovery disc; CancellationTokenSource cts;
        bool busy, sideBusy, autoChecked; int running; volatile bool foundDirty;

        // shell
        StackPanel nav; Panel pages; TextBlock title, subtitle, brandSub, status; ProgressBar prog;
        readonly List<Button> navButtons = new List<Button>(); readonly List<Control> pageList = new List<Control>();
        readonly List<string> pageTitles = new List<string>(), pageSubs = new List<string>();
        ComboBox cbTheme, cbTheme2;
        readonly DispatcherTimer refreshTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };

        const int P_INST = 0, P_COMPAT = 1, P_RULES = 2, P_FOUND = 3, P_LOG = 4, P_SET = 5;
        readonly Stopwatch startWatch = Stopwatch.StartNew();
        bool closed;

        public MainWindow()
        {
            Title = "RJW Mod Manager"; Icon = K.Icon;
            Width = 1440; Height = 900; MinWidth = 1000; MinHeight = 620;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            FontFamily = new FontFamily(K.AppFont(L.Lang));
            Dlg.Owner = this;
            S = Settings.Load();
            Log.Verbose = S.VerboseLog; Http.GitHubToken = S.GitHubToken;
            Log.D("Настройки: игра=" + S.GameDir + " | workshop=" + S.WorkshopDir + " | config=" + S.ConfigDir + " | тема=" + S.Theme);
            Git.Reset(S.GitExe);
            U.ExtraBlock = SplitWords(S.ExtraBlockWords);
            MyRules = Rules.Load(Rules.FilePath);
            WikiRules = Rules.Load(Rules.WikiCache); if (WikiRules.Count == 0) WikiRules = Rules.WikiBuiltin();
            foreach (var r in WikiRules) r.Origin = "вики RJW";
            Pal.Apply(Pal.Get(S.Theme));

            BuildShell();
            AddPage(L.T("Установленные"), L.T("Моды в Mods, Workshop и игре — статус, несовместимости, обновление через git"), InstalledPage());
            AddPage(L.T("Совместимость"), L.T("About.xml, порядок загрузки, ваш список, вики RJW, конфликты патчей и Def"), CompatPage());
            AddPage(L.T("Мой список"), L.T("Свои правила для сборки"), RulesPage());
            AddPage(L.T("Найденные моды"), L.T("Каталог Libidinous Loader, GitGud / GitLab / Codeberg / GitHub, вики RJW, аддоны для ваших аддонов"), FoundPage());
            AddPage(L.T("Журнал"), L.T("Что делала программа"), LogPage());
            AddPage(L.T("Настройки"), L.T("Пути, источники, фильтр, тема"), SettingsPage());
            ShowPage(P_INST);

            Log.Line += l => Dispatcher.UIThread.Post(() => AppendLog(l));
            refreshTimer.Tick += (s, e) => { if (foundDirty && CurPage == P_FOUND) { foundDirty = false; FillFound(); } };
            refreshTimer.Start();
            Closed += (s, e) => { closed = true; refreshTimer.Stop(); };
            Opened += (s, e) =>
            {
                Log.D("Окно показано через " + Log.Ms(startWatch.ElapsedMilliseconds) + " после создания");
                SetStatus(L.T("Загрузка…"));
                Ui.StartWatchdog(a => Dispatcher.UIThread.Post(a), () => !closed);
                // let the window paint first, then start the background work
                DispatcherTimer.RunOnce(async () =>
                {
                    if (string.IsNullOrEmpty(S.GameDir) || !Directory.Exists(S.GameDir))
                    {
                        ShowPage(P_SET);
                        await Dlg.Info(L.T("Не удалось найти папку RimWorld автоматически — укажите пути в «Настройках»."));
                    }
                    else Rescan();
                }, TimeSpan.FromMilliseconds(150));
            };
        }

        static List<string> SplitWords(string s) { return (s ?? "").Split(',', ';', '\n').Select(x => x.Trim()).Where(x => x != "").ToList(); }

        // ================= shell / navigation / theme =================
        void BuildShell()
        {
            // sidebar
            var side = new DockPanel { Width = 250, LastChildFill = true };
            var brand = new StackPanel { Margin = new Thickness(18, 16, 12, 12) };
            var bt = K.Lbl("RJW Mod Manager", "brand");
            brandSub = K.Lbl(L.T("сканирование…"), "muted"); brandSub.FontSize = 12.5; brandSub.Margin = new Thickness(1, 4, 0, 0);
            brand.Children.Add(bt); brand.Children.Add(brandSub);
            bLaunch = new Button { Content = "▶  " + L.T("Запустить RimWorld"), HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center, Padding = new Thickness(10, 9), Margin = new Thickness(0, 12, 0, 0), FontSize = 14.5 };
            bLaunch.Classes.Add("primary");
            bLaunch.Click += async (s, e) => { try { await LaunchGame(); } catch (Exception ex) { Log.E("Запуск игры", ex); } };
            bAppUpdate = new Button { HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0, 6, 0, 0), IsVisible = false, FontSize = 12.5 };
            bAppUpdate.Click += (s, e) => { if (bAppUpdate.Tag is string) Open((string)bAppUpdate.Tag); };
            brand.Children.Add(bLaunch); brand.Children.Add(bAppUpdate);
            DockPanel.SetDock(brand, Dock.Top); side.Children.Add(brand);

            var bottom = new StackPanel { Margin = new Thickness(16, 6, 16, 14), Spacing = 4 };
            if (L.AiNote(L.Lang) != null) { var ai = K.Lbl(L.AiNote(L.Lang), "muted"); ai.FontSize = 11.5; ai.Margin = new Thickness(0, 0, 0, 8); bottom.Children.Add(ai); }
            bottom.Children.Add(K.Lbl(L.T("Тема"), "muted"));
            cbTheme = ThemeBox(218); bottom.Children.Add(cbTheme);
            bottom.Children.Add(new TextBlock { Text = Platform.Name + " · v" + typeof(MainWindow).Assembly.GetName().Version.ToString(3), FontSize = 11, Classes = { "muted" }, Margin = new Thickness(0, 6, 0, 0) });
            DockPanel.SetDock(bottom, Dock.Bottom); side.Children.Add(bottom);
            nav = new StackPanel();
            side.Children.Add(nav);
            var sideBorder = new Border { Child = side }; sideBorder.Classes.Add("side");

            // header + pages
            var head = new StackPanel { Margin = new Thickness(0, 6, 0, 8) };
            title = K.Lbl("", "title"); subtitle = K.Lbl("", "muted"); subtitle.Margin = new Thickness(1, 2, 0, 0);
            head.Children.Add(title); head.Children.Add(subtitle);
            pages = new Panel();
            var content = new DockPanel { Margin = new Thickness(16, 8, 16, 8) };
            DockPanel.SetDock(head, Dock.Top); content.Children.Add(head); content.Children.Add(pages);

            // status bar
            status = K.Lbl("", null); status.TextTrimming = TextTrimming.CharacterEllipsis; status.TextWrapping = TextWrapping.NoWrap;
            prog = new ProgressBar { IsIndeterminate = true, Width = 160, IsVisible = false, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
            var sb = new DockPanel { Margin = new Thickness(12, 5, 12, 5) };
            DockPanel.SetDock(prog, Dock.Right); sb.Children.Add(prog); sb.Children.Add(status);
            var sbBorder = new Border { Child = sb }; sbBorder.Classes.Add("status");

            var root = new DockPanel();
            DockPanel.SetDock(sbBorder, Dock.Bottom); root.Children.Add(sbBorder);
            DockPanel.SetDock(sideBorder, Dock.Left); root.Children.Add(sideBorder);
            root.Children.Add(content);
            Content = root;
        }

        void AddPage(string name, string sub, Control page)
        {
            int idx = pageList.Count;
            page.IsVisible = false;
            pages.Children.Add(page); pageList.Add(page); pageTitles.Add(name); pageSubs.Add(sub);
            var b = new Button { Content = name };
            b.Classes.Add("nav");
            b.Click += (s, e) => ShowPage(idx);
            navButtons.Add(b); nav.Children.Add(b);
        }

        void ShowPage(int i)
        {
            for (int k = 0; k < pageList.Count; k++)
            {
                pageList[k].IsVisible = k == i;
                navButtons[k].Classes.Set("on", k == i);
            }
            title.Text = pageTitles[i]; subtitle.Text = pageSubs[i];
            if (i == P_FOUND && foundDirty) { foundDirty = false; FillFound(); }
            if (i == P_SET) FillLogList();
            Log.D("Страница: " + pageTitles[i]);
        }
        int CurPage { get { return pageList.FindIndex(p => p.IsVisible); } }
        void SetNavText(int i, string extra) { navButtons[i].Content = pageTitles[i] + (string.IsNullOrEmpty(extra) ? "" : "   " + extra); }

        ComboBox ThemeBox(double width)
        {
            var cb = K.Combo(width, Pal.All.Select(x => L.T(x.Name)).ToArray());
            cb.SelectedIndex = Math.Max(0, Pal.All.IndexOf(Pal.Get(S.Theme)));
            cb.SelectionChanged += (s, e) => { if (cb.SelectedIndex >= 0 && Pal.All[cb.SelectedIndex].Name != Pal.Cur.Name) ApplyTheme(Pal.All[cb.SelectedIndex].Name); };
            return cb;
        }
        void ApplyTheme(string name)
        {
            using (Ui.Op("Применение темы"))
            {
                Pal.Apply(Pal.Get(name));
                S.Theme = Pal.Cur.Name;
                var ti = Pal.All.IndexOf(Pal.Cur);
                if (cbTheme != null && cbTheme.SelectedIndex != ti) cbTheme.SelectedIndex = ti;
                if (cbTheme2 != null && cbTheme2.SelectedIndex != ti) cbTheme2.SelectedIndex = ti;
                try { S.Save(); } catch { }
                FillMods(); FillCompat(); FillFound();     // row colours come from the palette
            }
        }

        // ================= helpers =================
        void SetStatus(string t)
        {
            if (Dispatcher.UIThread.CheckAccess()) status.Text = t;
            else Dispatcher.UIThread.Post(() => status.Text = t);
        }
        string StatusText { get { return status.Text; } }

        /// <summary>Runs work in the background. Exclusive operations (scan, search, install, update…) run one at a time;
        /// a side operation (the read-only update check) runs next to them and only blocks another copy of itself.</summary>
        void RunBg(string what, Action work, Action after = null, bool side = false)
        {
            if (side ? sideBusy : busy) { Dlg.Fire(L.T("Подождите — выполняется другая операция (") + StatusText + ")"); return; }
            if (side) sideBusy = true; else busy = true;
            running++; prog.IsVisible = true; SetStatus(what + "…"); Log.W(what + "…");
            Task.Run(() => { using (Log.Time(what, 20000)) work(); }).ContinueWith(t => Dispatcher.UIThread.Post(() =>
            {
                if (side) sideBusy = false; else busy = false;
                running--; prog.IsVisible = running > 0;
                if (t.Exception != null)
                {
                    var ex = t.Exception.GetBaseException();
                    Log.E(what, ex);
                    SetStatus(what + L.T(": ошибка — ") + ex.Message);
                    Dlg.Fire(ex.Message, what);
                }
                else if (after != null)
                {
                    try { using (Ui.Op(what + " — вывод результата")) after(); }
                    catch (Exception ex) { Log.E(what + " (обработка результата)", ex); Dlg.Fire(ex.Message + L.T("\n\nПодробности в логе: ") + Log.SessionFile, what); }
                }
            }));
        }
        static void Open(string target) { Platform.Open(target); }

        // ================= status logic =================
        enum Sev { Bad, Warn, Good, Neutral }
        ModMarks MarksOf(Mod m) { ModMarks x; return m != null && marks.TryGetValue(m, out x) ? x : null; }
        static IBrush B(Color c) { return Pal.Br(c); }

        string ModStatus(Mod m, out Sev sev)
        {
            var mk = MarksOf(m);
            if (m.About == null || string.IsNullOrEmpty(m.PackageId)) { sev = Sev.Bad; return L.T("Нерабочий (нет About.xml)"); }
            if (mk != null && mk.Broken != null) { sev = Sev.Bad; return L.T("Нерабочий"); }
            if (m.JustUpdated) { sev = Sev.Good; return L.T("Обновлён"); }
            if (m.UpdateAvailable) { sev = Sev.Warn; return L.T("Есть обновление"); }
            if (m.IsGit)
            {
                if (m.Check == 1) { sev = Sev.Good; return L.T("Актуален"); }
                if (m.Check == 2) { sev = Sev.Warn; return L.T("Ошибка проверки"); }
                if (m.Remote == null) { sev = Sev.Neutral; return L.T("git без источника"); }
                sev = Sev.Neutral; return L.T("Не проверен");
            }
            sev = Sev.Neutral;
            return m.Source == "Workshop" ? "Workshop (Steam)" : m.Source == "Игра" ? L.T("Игра / DLC") : L.T("Без git");
        }
        IBrush SevFore(Sev s)
        {
            var t = Pal.Cur;
            return B(s == Sev.Bad ? t.TxtErr : s == Sev.Warn ? t.TxtWarn : s == Sev.Good ? t.TxtOk : t.Muted);
        }
        string CandStatus(Candidate c, out Sev sev)
        {
            if (IsExactInstall(c)) return ModStatus(c.InstalledMod, out sev);      // only your own copy has your mod's status
            if (c.NoAboutFile) { sev = Sev.Bad; return L.T("Не мод (нет About.xml)"); }
            if (c.LLDisabled) { sev = Sev.Bad; return L.T("Нерабочий (отключён в LL)"); }
            if (Db != null && c.Versions.Count > 0 && !c.Has(Db.GameVersion)) { sev = Sev.Warn; return L.T("Устарел (нет ") + Db.GameVersion + ")"; }
            if (Db != null && c.Has(Db.GameVersion)) { sev = Sev.Good; return L.T("Актуален"); }
            sev = Sev.Neutral; return L.T("Не проверен");
        }
        /// <summary>Text search that treats "-", "_" and "." like spaces: "sized apparel extended" finds "sized-apparel-extended".</summary>
        static string NormSearch(string s) { return System.Text.RegularExpressions.Regex.Replace((s ?? "").ToLowerInvariant(), @"[\s\-_\.]+", " ").Trim(); }
        /// <summary>True if this very repository is the one installed (not just a mod with the same packageId).</summary>
        static bool IsExactInstall(Candidate c)
        {
            if (!c.Installed || c.InstalledMod == null) return false;
            return c.InstalledMod.Remote == null || U.NormUrl(c.InstalledMod.Remote) == c.Key;   // no git remote: can't tell, treat as this one
        }
        string InstalledText(Candidate c, out Sev sev)
        {
            if (c.Installed && c.InstalledMod != null && !IsExactInstall(c))
            {
                sev = Sev.Warn;
                var r = c.InstalledMod.Remote != null ? U.NormUrl(c.InstalledMod.Remote) : "";
                var owner = r.Split('/').Reverse().Skip(1).FirstOrDefault() ?? "";
                return L.T("Установлена другая копия") + (owner != "" ? " (" + owner + ")" : "");
            }
            if (c.Installed && c.InstalledMod != null) { sev = Sev.Good; return c.InstalledMod.Active ? L.T("Установлен · включён") : L.T("Установлен · выключен"); }
            if (c.Installed) { sev = Sev.Good; return L.T("Установлен"); }
            if (c.InstalledMod != null) { sev = Sev.Warn; return L.T("Не установлен (есть другая копия)"); }
            sev = Sev.Neutral; return L.T("Не установлен");
        }

        void UpdateNav()
        {
            if (Db == null) return;
            brandSub.Text = "RimWorld " + Db.GameVersion + L.T(" · модов ") + Db.All.Count + "\n" + L.T("включено ") + Db.ActiveMods.Count + " · git " + Db.All.Count(m => m.IsGit);
            Sev sv;
            int bad = Db.All.Count(m => ModStatus(m, out sv) != null && sv == Sev.Bad), upd = Db.All.Count(m => m.UpdateAvailable);   // same set as the «Нерабочие» filter
            SetNavText(P_INST, Db.All.Count + (bad > 0 ? "  ✖" + bad : "") + (upd > 0 ? "  ↑" + upd : ""));
            if (lastCompat != null) SetNavText(P_COMPAT, "✖" + lastCompat.F.Count(f => f.Level == Finding.Err) + "  ⚠" + lastCompat.F.Count(f => f.Level == Finding.Warn));
            if (disc != null) SetNavText(P_FOUND, disc.C.Count.ToString());
        }
    }
}
