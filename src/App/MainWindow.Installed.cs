using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;

namespace RJWModManager
{
    public partial class MainWindow
    {
        bool appUpdateChecked;
        Table lvMods; ComboBox cbModFilter; TextBox tbModFilter, tbModDetails; CheckBox chkForce; Preview prevMods;

        Control InstalledPage()
        {
            lvMods = new Table(true, "#|50", "Название|340", "Статус|150", "Добавлен|108", "Обновлён (дата)|130", "Несовместимости и конфликты|330", "Версия|72", "Источник|96", "packageId|220", "Ветка|90", "Папка|320");
            tbModDetails = K.Details();
            cbModFilter = K.Combo(270, L.T("Все"), L.T("Включённые"), L.T("RJW и аддоны"), L.T("Git-репозитории"), L.T("С обновлениями"), L.T("Нерабочие"), L.T("С несовместимостями / конфликтами"), L.T("Без поддержки версии игры"), L.T("Выключенные"));
            cbModFilter.SelectionChanged += (s, e) => FillMods();
            tbModFilter = K.Text(220); K.Debounce(tbModFilter, FillMods);
            chkForce = K.Chk(L.T("Обновлять даже с локальными изменениями (сбросит их)"), false);
            Image pic; TextBlock note;
            var split = K.SplitRight(lvMods, tbModDetails, out pic, out note, 430);
            prevMods = new Preview(pic, note);
            var bar1 = K.Bar(K.Btn(L.T("Пересканировать"), Rescan),
                K.Btn(L.T("Проверить обновления"), () => CheckUpdates(true), true),
                K.Btn(L.T("Отметить с обновлениями"), () => lvMods.SetChecked(t => ((Mod)t).UpdateAvailable)),
                K.BtnAsync(L.T("Обновить отмеченные"), UpdateChecked, true),
                K.Btn(L.T("Снять выделение"), () => ClearSel(lvMods, tbModDetails, prevMods)),
                K.BtnAsync(L.T("Удалить"), DeleteMods),
                K.Btn(L.T("Открыть папку"), () => { var m = SelMod(); if (m != null) Open(m.Folder); }),
                K.Btn(L.T("Открыть страницу"), () => { var m = SelMod(); if (m != null) Open(m.WebUrl); }));
            var bar2 = K.Bar(K.Lbl(L.T("Показать:")), cbModFilter, K.Lbl(L.T("Поиск:")), tbModFilter, chkForce);
            var bar3 = ModListBar();
            lvMods.G.DoubleTapped += (s, e) => { var m = SelMod(); if (m != null) Open(m.Folder); };
            lvMods.G.SelectionChanged += (s, e) => { var m = SelMod(); if (m != null) ShowMod(m); else tbModDetails.Text = ""; };
            lvMods.G.KeyDown += (s, e) => { if (e.Key == Key.Escape) { ClearSel(lvMods, tbModDetails, prevMods); e.Handled = true; } };
            return K.Page(split, bar1, bar3, bar2);
        }
        Mod SelMod() { return lvMods.SelectedTag as Mod; }

        void ClearSel(Table t, TextBox details, Preview p)
        {
            t.ClearSelection();
            if (details != null) details.Text = "";
            if (p != null) p.Clear();
            SetStatus(L.T("Выделение и отметки сняты"));
        }

        void Rescan()
        {
            ModDb ndb = null; Compat quick = null; TimeSpan? age = null;
            RunBg(L.T("Сканирование модов"), () =>
            {
                using (Log.Time("Сканирование папок модов", 10000)) ndb = ModDb.Scan(S);
                using (Log.Time("Поиск git", 3000)) { var g = Git.Available; }   // the first `git --version` can take seconds — never on the UI thread
                age = CheckCache.Apply(ndb.All);
                quick = new Compat(ndb, new CompatOptions { Patches = false, Defs = false }) { MyRules = MyRules, WikiRules = WikiRules };
                using (Log.Time("Быстрая проверка совместимости", 5000)) quick.Run();
            }, () =>
            {
                Db = ndb; lastCompat = quick; marks = ModMarks.Build(quick.F);
                FillMods(); FillCompat(); UpdateNav();
                SetStatus(L.T("Модов: ") + Db.All.Count + L.T(", включено: ") + Db.ActiveMods.Count + ", git: " + Db.All.Count(m => m.IsGit) + L.T(", RJW-связанных: ") + Db.All.Count(m => m.RjwRelated) +
                          L.T(" · быстрая проверка: проблем ") + quick.F.Count(f => f.Level != Finding.Info) + L.T(" (конфликты патчей — на странице «Совместимость»)") + (Git.Available ? "" : L.T(" · git не найден!")));
                if (!Git.Available && !gitAsked) { gitAsked = true; var _ = OfferGit(); }
                if (S.AutoCheckUpdates && Git.Available && !autoChecked)
                {
                    autoChecked = true;
                    if (age.HasValue && age.Value.TotalMinutes < 30) Log.W("Автопроверка обновлений пропущена: последняя была " + (int)age.Value.TotalMinutes + " мин назад (кнопка «Проверить обновления» проверит заново)");
                    else Avalonia.Threading.DispatcherTimer.RunOnce(() => { if (!busy) CheckUpdates(false); else Log.D("Автопроверка отложена: идёт другая операция"); }, TimeSpan.FromMilliseconds(2500));
                }
                if (!appUpdateChecked) { appUpdateChecked = true; CheckAppUpdate(); }
            });
        }

        void FillMods() { using (Ui.Op("Заполнение таблицы «Установленные»")) FillModsInner(); }
        void FillModsInner()
        {
            if (Db == null || lvMods == null) return;
            var t = Pal.Cur;
            var f = NormSearch(tbModFilter.Text);
            var sw = Stopwatch.StartNew();
            var rows = new List<TRow>();
            foreach (var m in Db.All.OrderBy(m => m.Active ? m.LoadIndex : 100000).ThenBy(m => m.Name))
            {
                bool sup = m.Source == "Игра" || m.Supports(Db.GameVersion);
                Sev sev; var st = ModStatus(m, out sev);
                var mk = MarksOf(m); var mkText = mk != null ? mk.Text : "";
                List<Mod> same;
                if (!string.IsNullOrEmpty(m.PackageId) && Db.ById.TryGetValue(m.PackageId, out same) && same.Count > 1)
                    mkText = (L.T("⧉ копия на диске: ") + string.Join(", ", same.Where(x => x != m).Select(x => x.Source + (x.Active ? L.T(" (включена)") : "")))
                              + (m.Active ? L.T(" — игра грузит эту") : L.T(" — игра её не грузит")) + "  " + mkText).Trim();
                switch (cbModFilter.SelectedIndex)
                {
                    case 1: if (!m.Active) continue; break;
                    case 2: if (!m.RjwRelated) continue; break;
                    case 3: if (!m.IsGit) continue; break;
                    case 4: if (!m.UpdateAvailable) continue; break;
                    case 5: if (sev != Sev.Bad) continue; break;
                    case 6: if (mkText == "") continue; break;
                    case 7: if (sup) continue; break;
                    case 8: if (m.Active) continue; break;
                }
                if (f != "" && !NormSearch(m.Name + " " + m.PackageId + " " + m.FolderName + " " + mkText).Contains(f)) continue;
                var back = sev == Sev.Bad && m.Active ? t.RowErr : m.UpdateAvailable ? t.RowWarn : m.JustUpdated ? t.RowOk : t.Input;
                var r = new TRow(m, new[] { m.Active ? m.LoadIndex.ToString() : "—", m.Name, st,
                    m.Added.HasValue ? m.Added.Value.ToString("yyyy-MM-dd") : "", m.Updated.HasValue ? m.Updated.Value.ToString("yyyy-MM-dd") : "—",
                    mkText, sup ? Db.GameVersion : L.T("нет ") + Db.GameVersion,
                    L.T(m.Source), m.About.PackageIdRaw ?? "", m.IsGit ? (m.Branch ?? "?") + (m.Detached ? " · detached" : "") : "", m.Folder },
                    B(m.Active ? t.Fore : t.Muted), B(back), m.Name + (mkText != "" ? "\n" + mkText : ""));
                r.Paint(2, SevFore(sev));
                if (mk != null) r.Paint(5, B(mk.Incompat.Count > 0 || mk.Missing.Count > 0 ? t.TxtErr : t.TxtWarn));
                if (!sup) r.Paint(6, B(t.TxtWarn));
                if (m.Updated.HasValue && m.Updated.Value > DateTime.Now.AddDays(-7)) r.Paint(4, B(t.TxtOk));   // updated this week
                if (m.RjwRelated) r.Bold(1);
                rows.Add(r);
            }
            lvMods.SetRows(rows);
            Log.D("Таблица «Установленные»: " + rows.Count + " строк за " + Log.Ms(sw.ElapsedMilliseconds));
        }

        void ShowMod(Mod m)
        {
            if (m == null) return;
            prevMods.Load(Preview.Local(m.Folder), null);
            Sev sev; var st = ModStatus(m, out sev); var mk = MarksOf(m); var a = m.About;
            var l = new List<string>
            {
                m.Name + "   [" + (a.PackageIdRaw ?? L.T("нет packageId")) + "]" + (a.ModVersion != null ? "   v" + a.ModVersion : ""),
                L.T("Статус: ") + st + (mk != null && mk.Broken != null ? " — " + mk.Broken : "") + "   ·   " + (m.Active ? L.T("включён, позиция #") + m.LoadIndex : L.T("выключен")),
                L.T("Источник: ") + L.T(m.Source) + (m.WorkshopId != null ? " (Workshop " + m.WorkshopId + ")" : "") + L.T("   ·   Папка: ") + m.Folder,
                L.T("Добавлен: ") + (m.Added.HasValue ? m.Added.Value.ToString("yyyy-MM-dd HH:mm") : "?") + L.T("   ·   Обновлён: ") + (m.Updated.HasValue ? m.Updated.Value.ToString("yyyy-MM-dd HH:mm") : L.T("не обновлялся")),
                L.T("Версии: ") + (a.Supported.Count > 0 ? string.Join(", ", a.Supported) : "?") + L.T("   ·   Автор: ") + a.Author,
            };
            if (m.IsGit) l.Add("Git: " + U.NormUrl(m.Remote) + L.T("  ветка ") + (m.Branch ?? L.T("по умолчанию")) + (m.Detached ? L.T(" (коммит закреплён — так ставит Libidinous Loader)") : "") + "  " + (m.Head ?? "").Substring(0, Math.Min(10, (m.Head ?? "").Length)) + "  — " + m.GitState);
            if (a.Deps.Count > 0) l.Add(L.T("Зависимости: ") + string.Join(", ", a.Deps.Select(d => (d.DisplayName ?? d.PackageId) + (Db.IsActive(d.PackageId) ? " ✓" : Db.IsInstalled(d.PackageId) ? L.T(" (выключен)") : " ✗"))));
            if (a.Incompat.Count > 0) l.Add(L.T("Несовместим (About.xml): ") + string.Join(", ", a.Incompat));
            if (mk != null)
            {
                if (mk.Incompat.Count > 0) l.Add(L.T("✖ Несовместим с: ") + string.Join(", ", mk.Incompat.Distinct()));
                if (mk.Missing.Count > 0) l.Add(L.T("✗ Не хватает: ") + string.Join(", ", mk.Missing.Distinct()));
                if (mk.Conflicts.Count > 0) l.Add(L.T("⚠ Конфликты: ") + string.Join(", ", mk.Conflicts.Distinct()));
                if (mk.Order.Count > 0) l.Add(L.T("↕ Порядок загрузки относительно: ") + string.Join(", ", mk.Order.Distinct()));
            }
            tbModDetails.Text = string.Join("\n", l);
        }

        /// <summary>Deletes the checked (or the selected) mods: local folders go to the Recycle Bin / Trash, links made by
        /// «Install» are just unlinked. Workshop mods are not deleted (Steam would download them again). ModsConfig is not touched.</summary>
        async Task DeleteMods()
        {
            if (Db == null) return;
            var sel = lvMods.CheckedTags.Cast<Mod>().ToList();
            if (sel.Count == 0 && SelMod() != null) sel.Add(SelMod());
            if (sel.Count == 0) { await Dlg.Info(L.T("Отметьте галочками моды для удаления или выделите один.")); return; }
            var game = sel.Where(m => m.Source == "Игра").ToList();
            var ws = sel.Where(m => m.Source == "Workshop").ToList();
            var local = sel.Where(m => m.Source != "Игра" && m.Source != "Workshop").ToList();
            if (local.Count == 0)
            {
                if (ws.Count > 0)
                {   // deleting a Workshop folder is pointless: Steam downloads it again while you are subscribed
                    var a = await Dlg.Ask(L.T("Удаление модов"), (game.Count > 0 ? L.T("Игру и DLC удалить нельзя.") + "\n\n" : "") +
                        L.T("Моды из Workshop удаляются отпиской в Steam, иначе Steam скачает их снова:") + "\n" + string.Join("\n", ws.Take(20).Select(m => "• " + m.Name)),
                        L.T("Отписаться в Steam"), L.T("Отмена"));
                    if (a == 0) await Unsubscribe(ws.Where(m => m.WorkshopId != null).ToList());
                }
                else await Dlg.Info(L.T("Игру и DLC удалить нельзя."));
                return;
            }
            Func<Mod, List<string>> dependents = m => Db.ActiveMods.Where(a => a != m && a.About.Deps.Any(d => d.PackageId == m.PackageId || d.Alternatives.Contains(m.PackageId))).Select(a => a.Name).ToList();
            var lines = local.Take(25).Select(m =>
            {
                var dep = dependents(m);
                return "• " + m.Name + (m.Active ? L.T(" (включён)") : "") + (dep.Count > 0 ? "\n     " + L.T("от него зависят: ") + string.Join(", ", dep.Take(5)) + (dep.Count > 5 ? "…" : "") : "");
            });
            var msg = L.T("Переместить в Корзину:") + "\n\n" + string.Join("\n", lines) + (local.Count > 25 ? "\n…" : "") +
                      (local.Any(m => m.Active) ? "\n\n" + L.T("Включённые моды останутся в списке ModsConfig — RimWorld при запуске сообщит, что их нет. Список модов программа не меняет.") : "") +
                      (ws.Count > 0 ? "\n\n" + L.T("Моды из Workshop пропущены — отпишитесь от них в Steam.") : "") +
                      "\n\n" + L.T("Игра должна быть закрыта.");
            if (!await Dlg.OkCancel(msg, L.T("Удаление модов"))) return;
            var results = new List<string>();
            RunBg(L.T("Удаление модов"), () =>
            {
                foreach (var m in local)
                {
                    try
                    {
                        bool link = Platform.IsLink(m.Folder);
                        var err = Platform.Trash(m.Folder);
                        if (err != null) { results.Add(m.Name + ": " + L.T("ошибка: ") + err); Log.Warn("Мод не удалён: " + m.Folder + " — " + err); continue; }
                        results.Add(m.Name + ": " + (link ? L.T("ссылка удалена (сам репозиторий остался в папке программы repos)") : L.T("в Корзине")));
                        Log.W("Удалён мод: " + m.Name + " [" + m.PackageId + "] " + m.Folder);
                    }
                    catch (Exception ex) { results.Add(m.Name + ": " + L.T("ошибка: ") + ex.Message); Log.E("Удаление мода " + m.Folder, ex); }
                }
            }, async () => { await Dlg.Info(string.Join("\n", results), L.T("Удаление модов")); Rescan(); });
        }

        void CheckUpdates(bool showOnly)
        {
            if (Db == null) return;
            if (!Git.Available) { Dlg.Fire(Platform.GitInstallHint() + "\n\n" + L.T("Путь к git можно указать в настройках.")); return; }
            var list = Db.All.Where(m => m.IsGit && m.Remote != null).ToList();
            int n = 0; var dbAtStart = Db;
            RunBg(L.T("Проверка обновлений (") + list.Count + L.T(" репозиториев)"), () =>
            {
                Git.CheckUpdates(list, m =>
                {
                    var k = Interlocked.Increment(ref n);
                    if (!busy && (k % 5 == 0 || k == list.Count)) SetStatus(L.T("Проверено ") + k + "/" + list.Count + ": " + m.Name + " — " + m.GitState);   // don't overwrite a running search's status
                }, CancellationToken.None);
            }, () =>
            {
                if (Db != dbAtStart) { Log.W("Проверка обновлений завершилась после пересканирования — результат применится при следующей проверке"); return; }
                FillMods(); UpdateNav();
                if (Git.Broken != null) { SetStatus(L.T("Проверка остановлена: Git повреждён")); var _ = GitBrokenDialog(Git.Broken); return; }
                var upd = list.Count(m => m.UpdateAvailable);
                SetStatus(L.T("Обновления есть у ") + upd + L.T(" из ") + list.Count + L.T(" git-модов"));
                Log.W("Есть обновления: " + string.Join(", ", list.Where(m => m.UpdateAvailable).Select(m => m.Name)));
                if (upd > 0 && showOnly) cbModFilter.SelectedIndex = 4;
            }, side: true);
        }

        async Task UpdateChecked()
        {
            var sel = lvMods.CheckedTags.Cast<Mod>().Where(m => m.IsGit && m.Remote != null).ToList();
            if (sel.Count == 0) { await Dlg.Info(L.T("Отметьте галочками git-моды для обновления (кнопка «Отметить с обновлениями»).")); return; }
            if (!Git.Available) { await Dlg.Info(Platform.GitInstallHint()); return; }
            bool force = chkForce.On();
            var msg = L.T("Обновить ") + sel.Count + L.T(" мод(ов) до последней версии ветки?\n\n") + string.Join("\n", sel.Take(25).Select(m => "• " + m.Name + " (" + m.Branch + ")")) + (sel.Count > 25 ? "\n…" : "") +
                (force ? L.T("\n\nВНИМАНИЕ: локальные изменения в этих папках будут сброшены!") : L.T("\n\nМоды с локальными изменениями будут пропущены.")) + L.T("\n\nИгра должна быть закрыта.");
            if (!await Dlg.OkCancel(msg, L.T("Обновление"))) return;
            var results = new List<string>();
            RunBg(L.T("Обновление ") + sel.Count + L.T(" модов"), () =>
            {
                Parallel.ForEach(sel, new ParallelOptions { MaxDegreeOfParallelism = 4 }, m =>
                {
                    SetStatus(L.T("Обновляю ") + m.Name + "…");
                    var r = Git.Update(m, force);
                    lock (results) results.Add(m.Name + ": " + r);
                    Log.W("  " + m.Name + ": " + r);
                });
            }, () =>
            {
                FillMods(); UpdateNav();
                var ok = results.Count(r => r.Contains(L.T("обновлён → ").Trim()));
                Dlg.Fire(L.T("Обновлено: ") + ok + L.T(" из ") + sel.Count + "\n\n" + string.Join("\n", results.Where(r => !r.Contains(L.T("обновлён → ").Trim())).Take(30)), L.T("Обновление"));
                SetStatus(L.T("Обновлено ") + ok + L.T(" из ") + sel.Count);
                var bad = results.FirstOrDefault(Git.LooksBroken);
                if (bad != null) { var _ = GitBrokenDialog(bad); }
            });
        }
    }
}
