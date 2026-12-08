using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace RJWModManager
{
    public partial class MainWindow
    {
        // ================= Log page =================
        TextBox tbLog; readonly StringBuilder logBuf = new StringBuilder();
        Control LogPage()
        {
            tbLog = new TextBox { IsReadOnly = true, AcceptsReturn = true, TextWrapping = TextWrapping.NoWrap, FontFamily = new FontFamily("Cascadia Mono, Consolas, Menlo, DejaVu Sans Mono, monospace"), FontSize = 12.5 };
            tbLog.Classes.Add("details");
            ScrollViewer.SetHorizontalScrollBarVisibility(tbLog, Avalonia.Controls.Primitives.ScrollBarVisibility.Auto);
            var bar = K.Bar(K.Btn(L.T("Очистить"), () => { logBuf.Clear(); tbLog.Text = ""; }), K.Btn(L.T("Открыть папку логов"), () => Open(Log.Dir)), K.Btn(L.T("Лог этого сеанса"), () => Open(Log.SessionFile)),
                K.Btn(L.T("Журнал фильтра"), () => { if (File.Exists(FilterLogPath)) Open(FilterLogPath); }));
            return K.Page(tbLog, bar);
        }
        void AppendLog(string l)
        {
            logBuf.AppendLine(l);
            if (logBuf.Length > 400000) logBuf.Remove(0, logBuf.Length - 300000);     // keep the page light; the full log is on disk
            tbLog.Text = logBuf.ToString();
            tbLog.CaretIndex = tbLog.Text.Length;
        }

        // ================= Settings page =================
        ComboBox cbLaunch; TextBox tExe, tArgs; CheckBox chkPreLaunch, chkAppUpd;
        TextBox tGame, tWs, tCfg, tVer, tGit, tWiki, tBlock, tToken, nPages, nLimit, nCache; CheckBox chkVerbose, chkAuto; ListBox lbLogs; ComboBox cbLang;

        Grid Section(StackPanel host, string title)
        {
            host.Children.Add(K.Lbl(title, "section"));
            var g = new Grid { ColumnDefinitions = new ColumnDefinitions("320,540,Auto"), Margin = new Thickness(8, 0, 0, 0) };
            host.Children.Add(g);
            return g;
        }
        static void AddRow(Grid g, Control a, Control b, Control c)
        {
            int row = g.RowDefinitions.Count; g.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            foreach (var x in new[] { a, b, c })
            {
                if (x == null) continue;
                Grid.SetRow(x, row); Grid.SetColumn(x, x == a ? 0 : x == b ? 1 : 2);
                x.Margin = new Thickness(0, 4, 10, 4); x.VerticalAlignment = VerticalAlignment.Center;
                g.Children.Add(x);
            }
        }
        TextBox TextRow(Grid g, string label, string val, bool browse)
        {
            var tb = new TextBox { Text = val ?? "", HorizontalAlignment = HorizontalAlignment.Stretch };
            AddRow(g, K.Lbl(label), tb, browse ? K.BtnAsync("…", async () => { var p = await Dlg.PickFolder(tb.Text); if (p != null) tb.Text = p; }) : null);
            return tb;
        }
        static TextBlock Range(int min, int max) { return K.Lbl(L.T("от ") + min + L.T(" до ") + max + L.T(" (макс. ") + max + ")", "muted"); }

        Control SettingsPage()
        {
            var host = new StackPanel { Margin = new Thickness(0, 0, 16, 20) };

            // 1. language & appearance
            var gLang = Section(host, L.T("Язык и оформление"));
            cbLang = K.Combo(260, L.Names);
            cbLang.SelectedIndex = Math.Max(0, Array.IndexOf(L.Codes, L.Lang));
            var aiNote = K.Lbl(L.AiNote(L.Lang) ?? "", "muted");
            cbLang.SelectionChanged += async (s, e) =>
            {
                if (cbLang.SelectedIndex < 0) return;
                var code = L.Codes[cbLang.SelectedIndex];
                aiNote.Text = L.AiNote(code) ?? "";
                if (code == L.Lang) return;
                S.Language = code; try { S.Save(); } catch { }
                Log.W("Язык изменён на " + code + " (после перезапуска)");
                if (await Dlg.YesNo(L.T("Язык изменится после перезапуска программы. Перезапустить сейчас?") + (L.AiNote(code) != null ? "\n\n" + L.AiNote(code) : ""), Title)) Restart();
            };
            AddRow(gLang, K.Lbl(L.T("Язык интерфейса:")), cbLang, aiNote);
            cbTheme2 = ThemeBox(260);
            AddRow(gLang, K.Lbl(L.T("Тема оформления:")), cbTheme2, null);

            // 2. paths
            var gPath = Section(host, L.T("Пути"));
            tGame = TextRow(gPath, L.T("Папка RimWorld:"), S.GameDir, true);
            tWs = TextRow(gPath, "Workshop (…/294100):", S.WorkshopDir, true);
            tCfg = TextRow(gPath, L.T("Папка Config (ModsConfig.xml):"), S.ConfigDir, true);
            tVer = TextRow(gPath, L.T("Версия игры (пусто = из ModsConfig):"), S.GameVersionOverride, false);
            tGit = TextRow(gPath, L.T("Путь к git (пусто = встроенный или системный):"), S.GitExe, false);
            AddRow(gPath, null, K.Btn(L.T("Определить пути автоматически"), () =>
            {
                var x = new Settings(); x.AutoDetect(); tGame.Text = x.GameDir ?? ""; tWs.Text = x.WorkshopDir ?? ""; tCfg.Text = x.ConfigDir ?? "";
            }), null);

            // 3. search
            var gSearch = Section(host, L.T("Поиск модов"));
            nPages = K.NumField(Settings.PagesMin, Settings.PagesMax, S.GitGudPages);
            nCache = K.NumField(Settings.CacheMin, Settings.CacheMax, S.SearchCacheHours);
            nLimit = K.NumField(Settings.AboutMin, Settings.AboutMax, S.AboutFetchLimit);
            AddRow(gSearch, K.Lbl(L.T("Страниц GitGud на запрос (по 100):")), nPages, Range(Settings.PagesMin, Settings.PagesMax));
            AddRow(gSearch, K.Lbl(L.T("Сколько About.xml читать за поиск:")), nLimit, Range(Settings.AboutMin, Settings.AboutMax));
            AddRow(gSearch, K.Lbl(L.T("Хранить результаты поиска, часов (0 = не кэшировать):")), nCache, Range(Settings.CacheMin, Settings.CacheMax));
            foreach (var n in new[] { nPages, nCache, nLimit }) n.HorizontalAlignment = HorizontalAlignment.Left;
            tWiki = TextRow(gSearch, L.T("Вики-проекты GitGud:"), S.WikiProjects, false);
            tToken = TextRow(gSearch, L.T("Токен GitHub (необязательно):"), S.GitHubToken, false); tToken.PasswordChar = '•';
            tBlock = TextRow(gSearch, L.T("Свои слова для скрытия в поиске:"), S.ExtraBlockWords, false);

            // 4. launching the game
            var gRun = Section(host, L.T("Запуск игры"));
            cbLaunch = K.Combo(260, L.T("Автоматически"), L.T("Через Steam"), L.T("Напрямую (exe игры)"));
            cbLaunch.SelectedIndex = Math.Max(0, Array.IndexOf(GameLauncher.Modes, S.LaunchMode));
            var hint = K.Lbl(L.T("«Автоматически»: Steam-копия — через Steam, остальные (GOG, без DRM) — напрямую"), "muted"); hint.MaxWidth = 380;
            AddRow(gRun, K.Lbl(L.T("Как запускать:")), cbLaunch, hint);
            tExe = new TextBox { Text = S.GameExe ?? "", HorizontalAlignment = HorizontalAlignment.Stretch, Watermark = L.T("пусто = найти в папке игры") };
            AddRow(gRun, K.Lbl(L.T("Свой исполняемый файл игры:")), tExe, K.BtnAsync("…", async () => { var f = await Dlg.PickFile(L.T("Исполняемый файл RimWorld")); if (f != null) tExe.Text = f; }));
            tArgs = new TextBox { Text = S.LaunchArgs ?? "", HorizontalAlignment = HorizontalAlignment.Stretch, Watermark = "-popupwindow -logfile …" };
            AddRow(gRun, K.Lbl(L.T("Параметры запуска:")), tArgs, null);
            chkPreLaunch = K.Chk(L.T("проверять список модов перед запуском и предупреждать об ошибках"), S.CheckBeforeLaunch);
            AddRow(gRun, K.Lbl(L.T("Перед запуском:")), chkPreLaunch, null);

            // 5. updates
            var gUpd = Section(host, L.T("Обновления"));
            chkAppUpd = K.Chk(L.T("проверять новую версию программы на GitHub (раз в 12 часов)"), S.CheckAppUpdates);
            chkAuto = K.Chk(L.T("проверять обновления git при запуске (только чтение)"), S.AutoCheckUpdates);
            AddRow(gUpd, K.Lbl(L.T("Автопроверка:")), chkAuto, null);
            AddRow(gUpd, K.Lbl(L.T("Программа:")), chkAppUpd, K.Btn(L.T("Страница релизов"), () => Open(UpdateCheck.ReleasesUrl)));
            gitInfo = K.Lbl(GitInfo(), "muted");
            AddRow(gUpd, K.Lbl("Git:"), gitInfo, GitSetup.Supported ? K.BtnAsync(L.T("Скачать портативный Git"), () => DownloadGit(false)) : null);

            // 6. logs & cache
            var gLog = Section(host, L.T("Логи и кэш"));
            chkVerbose = K.Chk(L.T("подробный лог (каждый HTTP-запрос, команда git, время таблиц)"), S.VerboseLog);
            AddRow(gLog, K.Lbl(L.T("Логи:")), chkVerbose, null);
            var logBtns = K.Bar(
                K.Btn(L.T("Открыть папку логов"), () => Open(Log.Dir)),
                K.Btn(L.T("Лог этого сеанса"), () => Open(Log.SessionFile)),
                K.BtnAsync(L.T("Журнал фильтра"), async () => { if (File.Exists(FilterLogPath)) Open(FilterLogPath); else await Dlg.Info(L.T("Журнал фильтра появится после первого поиска.")); }),
                K.Btn(L.T("Обновить список"), FillLogList),
                K.Btn(L.T("Открыть папку данных"), () => Open(Settings.DataDir)),
                K.Btn(L.T("Очистить кэши"), () =>
                {
                    var n = AboutCache.Clear(); var k = Discovery.ClearSearchCache();
                    Log.W("Кэши очищены: About.xml " + n + ", ответов поиска " + k); SetStatus(L.T("Кэши очищены: About.xml ") + n + L.T(", поиск ") + k);
                }));
            logBtns.Margin = new Thickness(8, 4, 0, 0);
            host.Children.Add(logBtns);
            var lbHint = K.Lbl(L.T("Логи (двойной щелчок — открыть):"), "muted"); lbHint.Margin = new Thickness(8, 6, 0, 2);
            host.Children.Add(lbHint);
            lbLogs = new ListBox { Height = 200, MaxWidth = 1000, HorizontalAlignment = HorizontalAlignment.Left, Width = 960, Margin = new Thickness(8, 0, 0, 4), FontFamily = new FontFamily("Cascadia Mono, Consolas, Menlo, DejaVu Sans Mono, monospace"), FontSize = 12 };
            lbLogs.DoubleTapped += (s, e) => { var f = lbLogs.SelectedItem as LogFile; if (f != null) Open(f.Path); };
            host.Children.Add(lbLogs);

            var info = K.Lbl(
                L.T("Программа читает файлы модов и ModsConfig.xml только для чтения. Файлы меняются лишь по кнопкам «Обновить отмеченные» (git fetch + reset в папке мода) и «Установить отмеченные» (git clone в Mods).") + "\n" +
                L.T("Настройки, списки и журналы хранятся здесь: ") + Settings.DataDir + "\n" +
                L.T("Токен GitHub (классический, без прав) поднимает лимит поиска GitHub с 10 до 30 запросов в минуту; хранится в settings.json открытым текстом.") + "\n" +
                L.T("Свои слова для скрытия — через запятую: репозитории, где слово есть в названии, описании или About.xml, не показываются. Итог каждой проверки записывается в журнал фильтра (logs). Встроенный фильтр контента с несовершеннолетними работает всегда."), "muted");
            info.Margin = new Thickness(0, 16, 0, 0); info.MaxWidth = 1100; info.HorizontalAlignment = HorizontalAlignment.Left;
            host.Children.Add(info);

            var scroll = new ScrollViewer { Content = host, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto };
            return K.Page(scroll, K.Bar(K.Btn(L.T("Сохранить и пересканировать"), SaveSettings, true)));
        }
        TextBlock gitInfo; bool gitAsked;
        static string GitInfo()
        {
            // filled in after the first scan; Git.Available runs `git --version`, so read the state without calling it here
            return Git.Bundled ? L.T("встроенный (идёт с программой)") : L.T("системный или указанный в настройках; проверяется при сканировании");
        }
        /// <summary>No git found after the scan: on Windows offer the portable one, elsewhere say how to install it.</summary>
        async Task OfferGit()
        {
            if (!GitSetup.Supported) { SetStatus(Platform.GitInstallHint()); return; }
            var a = await Dlg.Ask("Git", L.T("Git не найден, а без него нельзя обновлять и устанавливать моды.") + "\n\n" +
                L.T("Скачать портативный Git (MinGit, ~35 МБ) с официальной страницы Git for Windows на GitHub? Он ляжет в папку данных программы и ничего не установит в систему."),
                L.T("Скачать"), L.T("Не сейчас"));
            if (a == 0) await DownloadGit(true);
        }
        /// <summary>Git starts but can't reach the network: a damaged install (a broken DLL in the Git folder, antivirus, an interrupted setup).</summary>
        async Task GitBrokenDialog(string err)
        {
            Log.W("Показано сообщение о повреждённом Git: " + Git.Exe);
            var msg = L.T("Git на этом компьютере повреждён: он запускается, но не может подключиться к серверам (не загружается одна из его библиотек).") + "\n\n" +
                      L.T("Git:") + " " + Git.Exe + "\n" + L.T("Ошибка:") + " " + U.Short(err ?? "", 300) + "\n\n" +
                      L.T("Программа тут ни при чём — так же сломаны все команды git с интернетом. Переустановите Git for Windows (64-bit) с git-scm.com, удалив перед этим оставшуюся папку Git. Если файлы снова портятся — проверьте карантин антивируса.");
            if (!GitSetup.Supported) { await Dlg.Info(msg, "Git"); return; }
            var a = await Dlg.Ask("Git", msg + "\n\n" + L.T("Или скачайте портативный Git (MinGit, ~35 МБ) — программа будет пользоваться им, системный Git трогать не нужно."),
                L.T("Скачать портативный Git"), L.T("Закрыть"));
            if (a == 0) await DownloadGit(true);
        }
        async Task DownloadGit(bool afterAsk)
        {
            if (!afterAsk && !await Dlg.OkCancel(L.T("Скачать портативный Git (MinGit, ~35 МБ) с официальной страницы Git for Windows на GitHub? Он ляжет в папку данных программы и ничего не установит в систему."), "Git")) return;
            string err = null;
            RunBg(L.T("Загрузка Git"), () =>
            {
                err = GitSetup.Install(SetStatus);
                if (err == null)
                {
                    // the downloaded git must win over a path set by hand (which may be the broken system one)
                    if (!string.IsNullOrWhiteSpace(S.GitExe)) { Log.W("Путь к git из настроек сброшен после загрузки портативного Git: " + S.GitExe); S.GitExe = ""; try { S.Save(); } catch { } }
                    Git.Reset(""); var ok = Git.Available;
                }
            }, () =>
            {
                if (err != null) { Dlg.Fire(L.T("Git не скачан: ") + err + "\n\n" + Platform.GitInstallHint(), "Git"); return; }
                if (gitInfo != null) gitInfo.Text = GitInfo(); if (tGit != null) tGit.Text = S.GitExe ?? "";
                SetStatus(Git.Available ? L.T("Git готов: ") + Git.Exe : L.T("Git скачан, но не запускается — подробности в логе"));
            });
        }

        class LogFile
        {
            public string Path, Text;
            public override string ToString() { return Text; }
        }
        void FillLogList()
        {
            if (lbLogs == null || Log.Dir == null) return;
            try
            {
                var items = new List<LogFile>();
                foreach (var f in new DirectoryInfo(Log.Dir).GetFiles().OrderByDescending(x => x.LastWriteTime))
                {
                    var kind = f.Name.StartsWith("session_") ? L.T("сеанс") : f.Name.StartsWith("filter_") ? L.T("фильтр") : f.Name.StartsWith("compat_") ? L.T("совместимость") : "";
                    items.Add(new LogFile { Path = f.FullName, Text = f.LastWriteTime.ToString("yyyy-MM-dd HH:mm:ss") + "   " + kind.PadRight(14) + f.Name + "   (" + (f.Length / 1024 + 1) + L.T(" КБ)") + (f.FullName == Log.SessionFile ? L.T("   ← текущий") : "") });
                }
                lbLogs.ItemsSource = items;
            }
            catch (Exception ex) { Log.E("Список логов", ex); }
        }
        void SaveSettings()
        {
            S.GameDir = Platform.NormalizeGameDir(tGame.Text.Trim()); S.WorkshopDir = tWs.Text.Trim(); S.ConfigDir = tCfg.Text.Trim();
            S.GameVersionOverride = tVer.Text.Trim(); S.GitExe = tGit.Text.Trim(); S.WikiProjects = tWiki.Text.Trim();
            S.ExtraBlockWords = tBlock.Text.Trim(); S.AutoCheckUpdates = chkAuto.On();
            S.VerboseLog = chkVerbose.On(); Log.Verbose = S.VerboseLog; S.GitHubToken = tToken.Text.Trim(); Http.GitHubToken = S.GitHubToken;
            S.GitGudPages = K.NumValue(nPages, Settings.PagesMin, Settings.PagesMax); S.SearchCacheHours = K.NumValue(nCache, Settings.CacheMin, Settings.CacheMax); S.AboutFetchLimit = K.NumValue(nLimit, Settings.AboutMin, Settings.AboutMax);
            S.LaunchMode = GameLauncher.Modes[Math.Max(0, cbLaunch.SelectedIndex)]; S.GameExe = tExe.Text.Trim(); S.LaunchArgs = tArgs.Text.Trim();
            S.CheckBeforeLaunch = chkPreLaunch.On(); S.CheckAppUpdates = chkAppUpd.On();
            U.ExtraBlock = SplitWords(S.ExtraBlockWords);
            Git.Reset(S.GitExe);
            try { S.Save(); SetStatus(L.T("Настройки сохранены: ") + Settings.FilePath); } catch (Exception ex) { Dlg.Fire(ex.Message); }
            Rescan();
        }
        void Restart()
        {
            try
            {
                var exe = Environment.ProcessPath;
                if (exe != null)
                {
                    var psi = new ProcessStartInfo(exe) { UseShellExecute = false };
                    // a framework-dependent debug build runs as "dotnet RJWModManager.dll"
                    if (Path.GetFileNameWithoutExtension(exe).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
                        psi.ArgumentList.Add(typeof(MainWindow).Assembly.Location);
                    Process.Start(psi);
                }
            }
            catch (Exception ex) { Log.E("Перезапуск", ex); }
            Close();
        }
    }
}
