using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace RJWModManager
{
    /// <summary>The mod list itself: enable / disable, sorting, profiles, backups, Steam subscriptions, launching the game.</summary>
    public partial class MainWindow
    {
        // ================= toolbar on «Installed» =================
        WrapPanel ModListBar()
        {
            return K.Bar(K.Lbl(L.T("Список модов:"), "muted"),
                K.BtnAsync(L.T("Включить отмеченные"), () => EnableChecked(true)),
                K.BtnAsync(L.T("Выключить отмеченные"), () => EnableChecked(false)),
                K.BtnAsync(L.T("Сортировать…"), SortDialog, true),
                K.BtnAsync(L.T("Профили…"), ProfilesDialog),
                K.BtnAsync(L.T("Резервные копии…"), BackupsDialog),
                K.Lbl("  Steam:", "muted"),
                K.BtnAsync(L.T("Отписаться от отмеченных"), UnsubscribeChecked),
                K.BtnAsync(L.T("Подписаться на недостающие"), SubscribeMissing));
        }

        List<Mod> CheckedOrSelectedMods()
        {
            var l = lvMods.CheckedTags.Cast<Mod>().ToList();
            if (l.Count == 0) l = lvMods.SelectedTags.Cast<Mod>().ToList();
            return l;
        }

        /// <summary>Writes the list (with a backup) in the background, then rescans. The game must be closed.</summary>
        async Task<bool> WriteActive(List<string> ids, string why, string done)
        {
            if (ModList.GameRunning) { await Dlg.Info(L.T("RimWorld запущен — закройте игру: при выходе она перезапишет список модов.")); return false; }
            string err = null;
            var tcs = new TaskCompletionSource<bool>();
            RunBg(L.T("Запись списка модов"), () => { err = ModList.Write(S.ConfigDir, ids, why); }, () =>
            {
                if (err != null) Dlg.Fire(L.T("Список модов не записан: ") + err);
                else { SetStatus(done + L.T(" · резервная копия: «Резервные копии…»")); Rescan(); }
                tcs.TrySetResult(err == null);
            });
            return await tcs.Task;
        }

        async Task EnableChecked(bool on)
        {
            if (Db == null) return;
            var sel = CheckedOrSelectedMods();
            if (sel.Count == 0) { await Dlg.Info(L.T("Отметьте галочками моды (или выделите их).")); return; }
            var ids = ModList.ReadActive(S.ConfigDir);
            var idset = new HashSet<string>(ids, StringComparer.OrdinalIgnoreCase);
            if (on)
            {
                var add = sel.Where(m => !m.Active && m.About != null && !string.IsNullOrEmpty(m.PackageId)).ToList();
                if (add.Count == 0) { await Dlg.Info(L.T("Отмеченные моды уже включены.")); return; }
                // installed but disabled dependencies are offered too
                var deps = new List<Mod>(); var queue = new Queue<Mod>(add);
                while (queue.Count > 0)
                {
                    var m = queue.Dequeue();
                    foreach (var d in m.About.Deps)
                    {
                        if (Db.IsActive(d.PackageId) || d.Alternatives.Any(Db.IsActive)) continue;
                        var x = Db.Find(d.PackageId) ?? d.Alternatives.Select(Db.Find).FirstOrDefault(y => y != null);
                        if (x != null && !add.Contains(x) && !deps.Contains(x)) { deps.Add(x); queue.Enqueue(x); }
                    }
                }
                if (deps.Count > 0)
                {
                    var a = await Dlg.Ask(L.T("Зависимости"), L.T("Этим модам нужны установленные, но выключенные моды:") + "\n\n" + string.Join("\n", deps.Select(d => "• " + d.Name)) + "\n\n" + L.T("Включить и их?"),
                        L.T("Включить вместе с зависимостями"), L.T("Только отмеченные"), L.T("Отмена"));
                    if (a < 0 || a == 2) return;
                    if (a == 0) add = deps.Concat(add).ToList();
                }
                foreach (var m in add) { var id = ModList.IdFor(m, Db); if (idset.Add(id)) ids.Add(id); }
                if (await WriteActive(ids, "включение", L.T("Включено модов: ") + add.Count + L.T(" (добавлены в конец списка — нажмите «Сортировать…»)"))) lvMods.ClearSelection();
            }
            else
            {
                var off = sel.Where(m => m.Active).ToList();
                if (off.Count == 0) { await Dlg.Info(L.T("Отмеченные моды уже выключены.")); return; }
                var offIds = new HashSet<string>(off.Select(m => m.PackageId));
                var broken = Db.ActiveMods.Where(m => !off.Contains(m) && m.About.Deps.Any(d => offIds.Contains(d.PackageId) && !d.Alternatives.Any(x => Db.IsActive(x) && !offIds.Contains(x)))).ToList();
                if (broken.Count > 0 && !await Dlg.OkCancel(L.T("От выключаемых модов зависят включённые — они перестанут работать:") + "\n\n" + string.Join("\n", broken.Take(20).Select(m => "• " + m.Name)) + (broken.Count > 20 ? "\n…" : "") + "\n\n" + L.T("Всё равно выключить?"), L.T("Выключение"))) return;
                var rm = new HashSet<string>(off.Select(m => ModList.IdFor(m, Db)), StringComparer.OrdinalIgnoreCase);
                if (await WriteActive(ids.Where(i => !rm.Contains(i)).ToList(), "выключение", L.T("Выключено модов: ") + off.Count)) lvMods.ClearSelection();
            }
        }

        // ================= sorting =================
        async Task SortDialog()
        {
            if (Db == null) return;
            if (Db.ActiveMods.Count == 0) { await Dlg.Info(L.T("Нет включённых модов.")); return; }
            var t = Pal.Cur;
            var w = new Window { Title = L.T("Сортировка порядка загрузки"), Width = 1220, Height = 780, MinWidth = 900, MinHeight = 500, WindowStartupLocation = WindowStartupLocation.CenterOwner, FontFamily = FontFamily, Icon = K.Icon, ShowInTaskbar = false };
            var cbAlgo = K.Combo(330, L.T("Топологическая (как RimSort)"), L.T("Алфавитная (как RimPy)"));
            cbAlgo.SelectedIndex = S.SortAlgo == "alpha" ? 1 : 0;
            var chKeep = K.Chk(L.T("Как можно меньше перестановок (сохранять текущий порядок, где правила не мешают)"), S.SortKeepCurrent);
            var chMoved = K.Chk(L.T("Показывать только перемещённые"), true);
            var table = new Table(false, "Было|84", "Станет|96", "Сдвиг|90", "Мод|380", "Группа|190", "Почему здесь|*");
            table.Sortable = false;
            var summary = K.Lbl("", null); summary.FontWeight = FontWeight.SemiBold;
            var problems = K.Lbl("", "warn");
            var help = K.Lbl(L.T("Моды делятся на группы: 1) Harmony, ядро и DLC; 2) фреймворки и моды «в начале» из «Моего списка»; 3) остальные; 4) моды «в конце». Внутри группы порядок задают зависимости и loadAfter / loadBefore из About.xml и правила «Грузить после» из «Моего списка». Топологическая сортировка раскладывает моды по уровням зависимостей, алфавитная ставит зависимости прямо перед модом. ModsConfig.xml изменится только по кнопке «Применить», перед этим сохраняется резервная копия."), "muted");
            Sorter.Result res = null;
            string[] tierNames = { L.T("ядро, DLC, Harmony"), L.T("фреймворки / в начале"), L.T("основные"), L.T("в конце") };
            Action recompute = () =>
            {
                var so = new Sorter(Db, Db.ActiveMods, MyRules) { Algo = cbAlgo.SelectedIndex == 1 ? SortAlgo.Alphabetical : SortAlgo.Topological, KeepCurrent = chKeep.On() };
                res = so.Run();
                var rows = new List<TRow>();
                for (int i = 0; i < res.Order.Count; i++)
                {
                    var m = res.Order[i]; int was = Db.ActiveMods.IndexOf(m), d = was - i;
                    if (chMoved.On() && d == 0) continue;
                    List<string> why; res.Reasons.TryGetValue(m, out why);
                    var r = new TRow(m, new[] { (was + 1).ToString(), (i + 1).ToString(), d == 0 ? "—" : (d > 0 ? "↑ " + d : "↓ " + (-d)), m.Name, tierNames[res.Tier[m]], why != null ? string.Join("; ", why.Take(4)) : "" },
                        Pal.Br(t.Fore), Pal.Br(d == 0 ? t.Input : Pal.Blend(t.Input, t.Accent, 0.10)), why != null ? string.Join("\n", why) : null);
                    if (d != 0) r.Paint(2, Pal.Br(d > 0 ? t.TxtOk : t.TxtWarn)).Bold(1);
                    rows.Add(r);
                }
                table.SetRows(rows);
                summary.Text = L.T("Модов: ") + res.Order.Count + L.T(" · переместится: ") + res.Moved + (res.Moved == 0 ? L.T(" — порядок уже правильный") : "");
                problems.Text = res.Problems.Count > 0 ? "⚠ " + string.Join("\n⚠ ", res.Problems.Take(6)) : "";
                problems.IsVisible = res.Problems.Count > 0;
            };
            cbAlgo.SelectionChanged += (s, e) => recompute();
            chKeep.IsCheckedChanged += (s, e) => recompute();
            chMoved.IsCheckedChanged += (s, e) => recompute();
            bool apply = false;
            var bApply = K.Btn(L.T("Применить"), () => { apply = true; w.Close(); }, true);
            var bCancel = K.Btn(L.T("Отмена"), () => w.Close());
            var top = new StackPanel { Spacing = 6 };
            top.Children.Add(help);
            top.Children.Add(K.Bar(K.Lbl(L.T("Алгоритм:")), cbAlgo, chKeep));
            top.Children.Add(K.Bar(summary, chMoved));
            top.Children.Add(problems);
            var bottom = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8, Margin = new Thickness(0, 10, 0, 0) };
            bottom.Children.Add(bApply); bottom.Children.Add(bCancel);
            var root = new DockPanel { Margin = new Thickness(16) };
            DockPanel.SetDock(top, Dock.Top); DockPanel.SetDock(bottom, Dock.Bottom);
            top.Margin = new Thickness(0, 0, 0, 8);
            root.Children.Add(top); root.Children.Add(bottom); root.Children.Add(table);
            w.Content = root;
            w.KeyDown += (s, e) => { if (e.Key == Avalonia.Input.Key.Escape) w.Close(); };
            recompute();
            await w.ShowDialog(this);
            S.SortAlgo = cbAlgo.SelectedIndex == 1 ? "alpha" : "topo"; S.SortKeepCurrent = chKeep.On();
            try { S.Save(); } catch { }
            if (!apply || res == null) return;
            if (res.Moved == 0) { SetStatus(L.T("Порядок уже правильный — ничего не изменено")); return; }
            // mods that are enabled but not installed stay in the list, at the end
            var resolved = new HashSet<string>(Db.ActiveMods.Select(m => ModList.IdFor(m, Db)), StringComparer.OrdinalIgnoreCase);
            var ids = res.Order.Select(m => ModList.IdFor(m, Db)).Concat(ModList.ReadActive(S.ConfigDir).Where(i => !resolved.Contains(i))).ToList();
            await WriteActive(ids, "сортировка", L.T("Порядок загрузки отсортирован: перемещено ") + res.Moved);
        }

        // ================= profiles & backups =================
        async Task ProfilesDialog()
        {
            if (Db == null) return;
            var w = new Window { Title = L.T("Профили списков модов"), Width = 760, Height = 520, WindowStartupLocation = WindowStartupLocation.CenterOwner, FontFamily = FontFamily, Icon = K.Icon, ShowInTaskbar = false };
            var list = new ListBox();
            Action fill = () =>
            {
                list.ItemsSource = ModList.Profiles().Select(p => new Item(p, p.Name + "   ·   " + p.Ids.Count + L.T(" модов") + "   ·   " + (p.Saved == default(DateTime) ? "" : p.Saved.ToString("yyyy-MM-dd HH:mm")) + (string.IsNullOrEmpty(p.GameVersion) ? "" : "   ·   RimWorld " + p.GameVersion))).ToList();
            };
            fill();
            var bSave = K.BtnAsync(L.T("Сохранить текущий список как…"), async () =>
            {
                var name = await Dlg.AskText(L.T("Новый профиль"), L.T("Название профиля:"), "RJW " + DateTime.Now.ToString("yyyy-MM-dd"), w);
                if (string.IsNullOrWhiteSpace(name)) return;
                ModList.SaveProfile(name.Trim(), ModList.ReadActive(S.ConfigDir), Db.GameVersion); fill();
                SetStatus(L.T("Профиль сохранён: ") + name.Trim());
            }, true);
            var bLoad = K.BtnAsync(L.T("Загрузить выбранный"), async () =>
            {
                var it = list.SelectedItem as Item; if (it == null) return;
                var p = (ModList.Profile)it.Value;
                var missing = p.Ids.Where(id => Db.Find(id.EndsWith("_steam") ? id.Substring(0, id.Length - 6) : id) == null && !id.StartsWith("ludeon.")).ToList();
                var msg = L.F("Заменить текущий список модов профилем «{0}» ({1} модов)?", p.Name, p.Ids.Count) +
                          (missing.Count > 0 ? "\n\n" + L.T("Не установлены (игра их пропустит):") + "\n" + string.Join("\n", missing.Take(15).Select(x => "• " + x)) + (missing.Count > 15 ? "\n…" : "") : "") +
                          "\n\n" + L.T("Текущий список сохранится в резервную копию.");
                if (!await Dlg.OkCancel(msg, L.T("Профили"))) return;
                w.Close();
                await WriteActive(p.Ids, "профиль " + p.Name, L.T("Загружен профиль: ") + p.Name);
            });
            var bDel = K.BtnAsync(L.T("Удалить профиль"), async () =>
            {
                var it = list.SelectedItem as Item; if (it == null) return;
                var p = (ModList.Profile)it.Value;
                if (!await Dlg.YesNo(L.F("Удалить профиль «{0}»?", p.Name), L.T("Профили"))) return;
                try { File.Delete(p.Path); } catch (Exception ex) { await Dlg.Info(ex.Message); }
                fill();
            });
            var bOpen = K.Btn(L.T("Открыть папку"), () => { Directory.CreateDirectory(ModList.ProfileDir); Open(ModList.ProfileDir); });
            var info = K.Lbl(L.T("Профиль — это сохранённый набор включённых модов и их порядок. Загрузка профиля переписывает ModsConfig.xml (с резервной копией)."), "muted");
            var root = new DockPanel { Margin = new Thickness(16) };
            var bar = K.Bar(bSave, bLoad, bDel, bOpen, K.Btn(L.T("Закрыть"), () => w.Close()));
            DockPanel.SetDock(info, Dock.Top); DockPanel.SetDock(bar, Dock.Bottom);
            info.Margin = new Thickness(0, 0, 0, 8);
            root.Children.Add(info); root.Children.Add(bar); root.Children.Add(list);
            w.Content = root;
            w.KeyDown += (s, e) => { if (e.Key == Avalonia.Input.Key.Escape) w.Close(); };
            await w.ShowDialog(this);
        }

        async Task BackupsDialog()
        {
            if (Db == null) return;
            var w = new Window { Title = L.T("Резервные копии ModsConfig.xml"), Width = 760, Height = 520, WindowStartupLocation = WindowStartupLocation.CenterOwner, FontFamily = FontFamily, Icon = K.Icon, ShowInTaskbar = false };
            var list = new ListBox();
            list.ItemsSource = ModList.Backups().Select(b => new Item(b, b.Time.ToString("yyyy-MM-dd HH:mm:ss") + "   ·   " + b.Count + L.T(" модов") + (string.IsNullOrEmpty(b.Why) ? "" : "   ·   " + L.T("до: ") + L.T(b.Why)))).ToList();
            var bRestore = K.BtnAsync(L.T("Восстановить выбранную"), async () =>
            {
                var it = list.SelectedItem as Item; if (it == null) return;
                var b = (ModList.BackupInfo)it.Value;
                if (!await Dlg.OkCancel(L.F("Вернуть список модов от {0} ({1} модов)? Текущий список тоже сохранится в копию.", b.Time.ToString("yyyy-MM-dd HH:mm:ss"), b.Count), L.T("Откат"))) return;
                var err = ModList.Restore(S.ConfigDir, b.Path);
                if (err != null) { await Dlg.Info(err); return; }
                w.Close(); SetStatus(L.T("Список модов восстановлен из копии от ") + b.Time.ToString("yyyy-MM-dd HH:mm:ss")); Rescan();
            }, true);
            var bOpen = K.Btn(L.T("Открыть папку"), () => { Directory.CreateDirectory(ModList.BackupDir); Open(ModList.BackupDir); });
            var info = K.Lbl(L.T("Копия ModsConfig.xml делается перед каждым изменением списка модов из программы (хранятся последние 40)."), "muted");
            info.Margin = new Thickness(0, 0, 0, 8);
            var root = new DockPanel { Margin = new Thickness(16) };
            var bar = K.Bar(bRestore, bOpen, K.Btn(L.T("Закрыть"), () => w.Close()));
            DockPanel.SetDock(info, Dock.Top); DockPanel.SetDock(bar, Dock.Bottom);
            root.Children.Add(info); root.Children.Add(bar); root.Children.Add(list);
            w.Content = root;
            w.KeyDown += (s, e) => { if (e.Key == Avalonia.Input.Key.Escape) w.Close(); };
            await w.ShowDialog(this);
        }

        /// <summary>A list item with display text.</summary>
        class Item { public object Value; public string Text; public Item(object v, string t) { Value = v; Text = t; } public override string ToString() { return Text; } }

        // ================= Steam =================
        async Task UnsubscribeChecked() { await Unsubscribe(CheckedOrSelectedMods().Where(m => m.Source == "Workshop" && m.WorkshopId != null).ToList()); }

        async Task Unsubscribe(List<Mod> ws)
        {
            if (ws.Count == 0) { await Dlg.Info(L.T("Отметьте моды из Workshop (источник «Workshop»).")); return; }
            var active = ws.Where(m => m.Active).ToList();
            var msg = L.T("Отписаться в Steam от:") + "\n\n" + string.Join("\n", ws.Take(25).Select(m => "• " + m.Name + (m.Active ? L.T(" (включён)") : ""))) + (ws.Count > 25 ? "\n…" : "") + "\n\n" +
                      L.T("Steam удалит их файлы сам и больше не будет скачивать.") +
                      (active.Count > 0 ? " " + L.T("Включённые из них будут выключены в списке модов (с резервной копией).") : "") + "\n\n" +
                      L.T("Нужен запущенный Steam; на несколько секунд в профиле Steam может появиться «Играет в RimWorld».");
            if (!await Dlg.OkCancel(msg, L.T("Отписка"))) return;
            SteamBridge.OpResult r = null;
            RunBg(L.T("Steam: отписка"), () => { r = SteamBridge.Run(S.GameDir, "unsubscribe", ws.Select(m => ulong.Parse(m.WorkshopId))); }, async () =>
            {
                if (r.Error != null) { await SteamFailed(r.Error, ws.Select(m => m.WorkshopId)); return; }
                int ok = r.Items.Count(x => x.Value.StartsWith("OK"));
                var failed = ws.Where(m => { string v; return !r.Items.TryGetValue(ulong.Parse(m.WorkshopId), out v) || !v.StartsWith("OK"); }).ToList();
                if (active.Count > 0)
                {
                    var rm = new HashSet<string>(active.Where(m => !failed.Contains(m)).Select(m => ModList.IdFor(m, Db)), StringComparer.OrdinalIgnoreCase);
                    if (rm.Count > 0) await WriteActive(ModList.ReadActive(S.ConfigDir).Where(i => !rm.Contains(i)).ToList(), "отписка", L.T("Отписка: ") + ok);
                }
                await Dlg.Info(L.T("Отписано: ") + ok + L.T(" из ") + ws.Count + (failed.Count > 0 ? "\n\n" + L.T("Не получилось:") + "\n" + string.Join("\n", failed.Select(m => "• " + m.Name + " — " + (r.Items.ContainsKey(ulong.Parse(m.WorkshopId)) ? r.Items[ulong.Parse(m.WorkshopId)] : "?"))) : "") +
                    "\n\n" + L.T("Steam может удалить файлы не сразу — нажмите «Пересканировать» чуть позже."), "Steam");
                DispatcherTimer.RunOnce(Rescan, TimeSpan.FromSeconds(4));
            });
        }

        async Task SubscribeMissing()
        {
            if (Db == null) return;
            // dependencies of enabled mods that are not installed and have a Workshop link in About.xml
            var need = new Dictionary<string, string>();       // workshop id → name
            foreach (var m in Db.ActiveMods)
                foreach (var d in m.About.Deps)
                {
                    if (Db.IsInstalled(d.PackageId) || d.Alternatives.Any(Db.IsInstalled)) continue;
                    var id = SteamBridge.IdFromUrl(d.Url);
                    if (id != null && !need.ContainsKey(id)) need[id] = (d.DisplayName ?? d.PackageId) + L.T("  (нужен для ") + m.Name + ")";
                }
            if (need.Count == 0) { await Dlg.Info(L.T("Недостающих зависимостей со ссылкой на Workshop нет.")); return; }
            if (!await Dlg.OkCancel(L.T("Подписаться в Steam на недостающие зависимости:") + "\n\n" + string.Join("\n", need.Values.Take(25).Select(x => "• " + x)) + "\n\n" +
                L.T("Steam скачает их сам. После загрузки нажмите «Пересканировать» и включите их. На несколько секунд в профиле Steam может появиться «Играет в RimWorld»."), L.T("Подписка"))) return;
            SteamBridge.OpResult r = null;
            RunBg(L.T("Steam: подписка"), () => { r = SteamBridge.Run(S.GameDir, "subscribe", need.Keys.Select(ulong.Parse)); }, async () =>
            {
                if (r.Error != null) { await SteamFailed(r.Error, need.Keys); return; }
                int ok = r.Items.Count(x => x.Value.StartsWith("OK"));
                await Dlg.Info(L.T("Подписано: ") + ok + L.T(" из ") + need.Count + "\n\n" + L.T("Steam скачивает их в фоне. Когда загрузка закончится, нажмите «Пересканировать» и включите новые моды."), "Steam");
            });
        }

        /// <summary>No Steam connection: offer the item pages in the Steam client instead.</summary>
        async Task SteamFailed(string error, IEnumerable<string> ids)
        {
            var l = ids.ToList();
            var a = await Dlg.Ask("Steam", L.T("Не удалось выполнить через Steam: ") + error + "\n\n" + L.T("Открыть страницы модов в Steam, чтобы сделать это вручную?"), L.T("Открыть страницы"), L.T("Закрыть"));
            if (a == 0) foreach (var id in l.Take(10)) Open(SteamBridge.ClientUrl(id));
        }

        // ================= launching the game =================
        Button bLaunch, bAppUpdate;
        async Task LaunchGame()
        {
            if (string.IsNullOrEmpty(S.GameDir)) { await Dlg.Info(L.T("Укажите папку RimWorld в настройках.")); return; }
            var running = ModList.GameProcesses();
            if (running.Count > 0) { await Dlg.Info(L.T("RimWorld уже запущен: ") + string.Join(", ", running)); return; }
            if (S.CheckBeforeLaunch && Db != null)
            {
                Compat c = null;
                bLaunch.IsEnabled = false; SetStatus(L.T("Проверка списка модов перед запуском…"));
                try
                {
                    await Task.Run(() =>
                    {
                        c = new Compat(Db, new CompatOptions { Patches = false, Defs = false }) { MyRules = MyRules, WikiRules = WikiRules };
                        c.Run();
                    });
                }
                finally { bLaunch.IsEnabled = true; }
                var errs = c.F.Where(f => f.Level == Finding.Err && (f.Mod == null || f.Mod.Active)).ToList();
                if (errs.Count > 0)
                {
                    var a = await Dlg.Ask(L.T("Проверка перед запуском"), L.T("В списке модов есть ошибки: ") + errs.Count + "\n\n" +
                        string.Join("\n", errs.Take(10).Select(f => "✖ " + f.ModName + ": " + U.Short(f.Text, 160))) + (errs.Count > 10 ? "\n…" : "") + "\n\n" + L.T("Запустить всё равно?"),
                        L.T("Запустить всё равно"), L.T("Показать на «Совместимости»"), L.T("Отмена"));
                    if (a == 1) { lastCompat = c; marks = ModMarks.Build(c.F); cbLevel.SelectedIndex = 1; FillCompat(); ShowPage(P_COMPAT); return; }
                    if (a != 0) { SetStatus(""); return; }
                }
            }
            var err = GameLauncher.Launch(S.GameDir, S.LaunchMode, S.LaunchArgs, S.GameExe);
            if (err != null) await Dlg.Info(L.T("Игра не запустилась: ") + err);
            else SetStatus(L.T("RimWorld запускается…"));
        }

        void CheckAppUpdate()
        {
            if (!S.CheckAppUpdates) return;
            var cur = typeof(MainWindow).Assembly.GetName().Version;
            Task.Run(() => UpdateCheck.Check(cur, false)).ContinueWith(t =>
            {
                var info = t.Exception == null ? t.Result : null;
                if (info == null || !info.Newer) return;
                Dispatcher.UIThread.Post(() =>
                {
                    Log.W("Доступна новая версия программы: " + info.Tag);
                    bAppUpdate.Content = L.T("Доступна версия ") + info.Latest.ToString(3) + " →";
                    bAppUpdate.Tag = info.Url; bAppUpdate.IsVisible = true;
                });
            });
        }
    }
}
