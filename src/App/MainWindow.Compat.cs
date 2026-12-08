using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Layout;
using Avalonia.Media;

namespace RJWModManager
{
    public partial class MainWindow
    {
        // ================= Compat page =================
        Table lvCompat; TextBox tbDetails; ComboBox cbLevel; CheckBox cAbout, cOrder, cMy, cWiki, cPatch, cDefs, cOverlap, cOnlyRjw;

        Control CompatPage()
        {
            lvCompat = new Table(false, "Уровень|130", "Тип|190", "Мод|290", "Связан с|240", "Описание|*");
            tbDetails = K.Details(); tbDetails.TextWrapping = TextWrapping.NoWrap;
            ScrollViewer.SetHorizontalScrollBarVisibility(tbDetails, Avalonia.Controls.Primitives.ScrollBarVisibility.Auto);
            cAbout = K.Chk("About.xml", true); cOrder = K.Chk(L.T("Порядок загрузки"), true);
            cMy = K.Chk(L.T("Мой список"), true); cWiki = K.Chk(L.T("Вики RJW"), true); cPatch = K.Chk(L.T("Конфликты патчей"), true);
            cDefs = K.Chk(L.T("Переопределения Def"), true); cOverlap = K.Chk(L.T("+ безопасные пересечения"), false); cOnlyRjw = K.Chk(L.T("Только RJW-моды"), false);
            cbLevel = K.Combo(240, L.T("Все"), L.T("Ошибки"), L.T("Ошибки и предупреждения"), L.T("Только несовместимости"), L.T("Только конфликты патчей"), L.T("Только переопределения Def"));
            cbLevel.SelectionChanged += (s, e) => FillCompat();
            var bar1 = K.Bar(K.Btn(L.T("Полная проверка"), RunCompat, true), cAbout, cOrder, cMy, cWiki, cPatch, cDefs, cOverlap, cOnlyRjw);
            var bar2 = K.Bar(K.Lbl(L.T("Показать:")), cbLevel, K.BtnAsync(L.T("Сохранить отчёт…"), SaveReport),
                K.Btn(L.T("Открыть папку мода"), () => { var f = SelFinding(); if (f != null && f.Mod != null) Open(f.Mod.Folder); }));
            lvCompat.G.SelectionChanged += (s, e) =>
            {
                var f = SelFinding(); if (f == null) return;
                tbDetails.Text = "[" + L.T(f.Level) + "] " + L.Kind(f.Kind) + "\n" + L.T("Мод: ") + f.ModName + (f.Mod != null ? "  (" + f.Mod.PackageId + ", #" + f.Mod.LoadIndex + ", " + f.Mod.Folder + ")" : "") +
                    (string.IsNullOrEmpty(f.Other) ? "" : "\n" + L.T("Связан с: ") + f.Other) + "\n\n" + f.Text + (string.IsNullOrEmpty(f.Details) ? "" : "\n\n" + f.Details.Replace("\r\n", "\n"));
            };
            return K.Page(K.SplitDown(lvCompat, tbDetails, 230), bar1, bar2);
        }
        Finding SelFinding() { return lvCompat.SelectedTag as Finding; }

        void RunCompat()
        {
            if (Db == null) return;
            var o = new CompatOptions { About = cAbout.On(), Order = cOrder.On(), MyRules = cMy.On(), Wiki = cWiki.On(), Patches = cPatch.On(), Defs = cDefs.On(), Overlaps = cOverlap.On(), OnlyRjw = cOnlyRjw.On() };
            var c = new Compat(Db, o) { MyRules = MyRules, WikiRules = WikiRules };
            c.Progress = SetStatus;
            RunBg(L.T("Проверка совместимости"), () => c.Run(), () =>
            {
                lastCompat = c; marks = ModMarks.Build(c.F);
                try { File.WriteAllText(Path.Combine(Log.Dir, "compat_" + DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss") + ".txt"), c.Report(), new System.Text.UTF8Encoding(true)); } catch (Exception ex) { Log.E("Отчёт совместимости в логи", ex); }
                FillCompat(); FillMods(); UpdateNav();
                SetStatus(L.T("Ошибок: ") + c.F.Count(f => f.Level == Finding.Err) + L.T(" · предупреждений: ") + c.F.Count(f => f.Level == Finding.Warn) + L.T(" · инфо: ") + c.F.Count(f => f.Level == Finding.Info) +
                    (o.Patches || o.Defs ? " · Def: " + c.DefCount + L.T(", файлов патчей: ") + c.PatchFiles + L.T(", операций: ") + c.OpCount : "") + L.T(" · маркеры обновлены на «Установленных»"));
            });
        }
        void FillCompat() { using (Ui.Op("Заполнение таблицы «Совместимость»")) FillCompatInner(); }
        void FillCompatInner()
        {
            if (lastCompat == null || lvCompat == null) return;
            var t = Pal.Cur;
            var rows = new List<TRow>();
            var li = cbLevel.SelectedIndex;
            foreach (var f in lastCompat.F)
            {
                if (li == 1 && f.Level != Finding.Err) continue;
                if (li == 2 && f.Level == Finding.Info) continue;
                if (li == 3 && !f.Kind.StartsWith("Несовместимость")) continue;
                if (li == 4 && f.Kind != "Конфликт патчей") continue;
                if (li == 5 && f.Kind != "Переопределение Def") continue;
                var r = new TRow(f, new[] { (f.Level == Finding.Err ? "✖ " : f.Level == Finding.Warn ? "⚠ " : "ℹ ") + L.T(f.Level), L.Kind(f.Kind), f.ModName ?? "", f.Other ?? "", f.Text },
                    B(t.Fore), B(f.Level == Finding.Err ? t.RowErr : f.Level == Finding.Warn ? t.RowWarn : t.Input));
                r.Paint(0, B(f.Level == Finding.Err ? t.TxtErr : f.Level == Finding.Warn ? t.TxtWarn : t.TxtInfo));
                rows.Add(r);
            }
            lvCompat.SetRows(rows);
        }
        async Task SaveReport()
        {
            if (lastCompat == null) { await Dlg.Info(L.T("Сначала нажмите «Полная проверка».")); return; }
            var path = await Dlg.SaveFile(L.T("RJW_совместимость_") + DateTime.Now.ToString("yyyy-MM-dd_HHmm") + ".txt", L.T("Текст"), "txt");
            if (path == null) return;
            File.WriteAllText(path, lastCompat.Report(), new System.Text.UTF8Encoding(true));
            SetStatus(L.T("Отчёт сохранён: ") + path);
        }

        // ================= Rules page =================
        /// <summary>An editable rule row of «Мой список».</summary>
        public class RuleRow : INotifyPropertyChanged
        {
            public event PropertyChangedEventHandler PropertyChanged;
            int type; string a = "", b = "", note = "";
            public int TypeIndex { get { return type; } set { type = value; Raise("TypeIndex"); } }
            public string A { get { return a; } set { a = value; Raise("A"); } }
            public string B { get { return b; } set { b = value; Raise("B"); } }
            public string Note { get { return note; } set { note = value; Raise("Note"); } }
            void Raise(string n) { var h = PropertyChanged; if (h != null) h(this, new PropertyChangedEventArgs(n)); }
        }
        readonly ObservableCollection<RuleRow> ruleRows = new ObservableCollection<RuleRow>();
        DataGrid grid; Table gridWiki;

        Control RulesPage()
        {
            var typeNames = Rule.Types.Select(L.T).ToList();
            grid = new DataGrid { ItemsSource = ruleRows, AutoGenerateColumns = false, CanUserResizeColumns = true, HeadersVisibility = DataGridHeadersVisibility.Column, SelectionMode = DataGridSelectionMode.Extended };
            grid.Columns.Add(new DataGridTemplateColumn
            {
                Header = L.T("Правило"), Width = new DataGridLength(200),
                CellTemplate = new FuncDataTemplate<RuleRow>((r, ns) =>
                {
                    var cb = new ComboBox { ItemsSource = typeNames, HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(2), BorderThickness = new Thickness(0), Background = Brushes.Transparent };
                    cb.Bind(ComboBox.SelectedIndexProperty, new Binding("TypeIndex") { Mode = BindingMode.TwoWay });
                    return cb;
                })
            });
            grid.Columns.Add(new DataGridTextColumn { Header = L.T("Мод A"), Binding = new Binding("A") { Mode = BindingMode.TwoWay }, Width = new DataGridLength(1, DataGridLengthUnitType.Star) });
            grid.Columns.Add(new DataGridTextColumn { Header = L.T("Мод B"), Binding = new Binding("B") { Mode = BindingMode.TwoWay }, Width = new DataGridLength(1, DataGridLengthUnitType.Star) });
            grid.Columns.Add(new DataGridTextColumn { Header = L.T("Комментарий"), Binding = new Binding("Note") { Mode = BindingMode.TwoWay }, Width = new DataGridLength(1.6, DataGridLengthUnitType.Star) });
            foreach (var r in MyRules) ruleRows.Add(new RuleRow { TypeIndex = Math.Max(0, Array.IndexOf(Rule.Types, r.Type)), A = r.A ?? "", B = r.B ?? "", Note = r.Note ?? "" });

            gridWiki = new Table(false, "Правило|170", "Мод A|260", "Мод B|260", "Комментарий|*");
            FillWikiGrid();

            var help = K.Lbl(L.T("Мод указывается packageId (rim.job.world), Workshop-ID через ws: (ws:735106432) или названием через name: (name:Licentia*). Можно * как шаблон.") + "\n" +
                       L.T("«Несовместимы» — ошибка и маркер ✖, если включены оба. «Требует» — ошибка, если A включён без B. «Грузить после» — A должен стоять ниже B. «Заметка» — напоминание, когда включён A (и B, если указан).") + "\n" +
                       L.T("«Грузить в начале» / «Грузить в конце» — для сортировки: мод A ставится в начало (к фреймворкам) или в самый конец списка; B не нужен."), "muted");
            help.Margin = new Thickness(0, 0, 0, 6);
            var bottom = K.Page(gridWiki, K.Bar(K.Lbl(L.T("Несовместимости со страницы вики RJW:")), K.Btn(L.T("Обновить из вики"), RefreshWikiRules)));
            var bar = K.Bar(K.Btn(L.T("Сохранить"), SaveRules, true),
                K.Btn(L.T("Добавить строку"), () => { var r = new RuleRow(); ruleRows.Add(r); grid.SelectedItem = r; grid.ScrollIntoView(r, null); }),
                K.BtnAsync(L.T("Добавить пару из отмеченных модов"), AddRuleFromChecked),
                K.Btn(L.T("Удалить строку"), () => { foreach (var r in grid.SelectedItems.Cast<RuleRow>().ToList()) ruleRows.Remove(r); }));
            return K.Page(K.SplitDown(grid, bottom, 260), help, bar);
        }
        void FillWikiGrid()
        {
            var t = Pal.Cur;
            gridWiki.SetRows(WikiRules.Select(r => new TRow(r, new[] { L.T(r.Type), r.A ?? "", r.B ?? "", r.Note ?? "" }, B(t.Fore), B(t.Input), r.Note)).ToList());
        }
        void SaveRules()
        {
            grid.CommitEdit();
            MyRules = ruleRows.Where(r => !string.IsNullOrWhiteSpace(r.A))
                .Select(r => new Rule { Type = Rule.Types[Math.Max(0, Math.Min(Rule.Types.Length - 1, r.TypeIndex))], A = r.A.Trim(), B = (r.B ?? "").Trim(), Note = (r.Note ?? "").Trim() }).ToList();
            Rules.Save(Rules.FilePath, MyRules);
            SetStatus(L.T("Сохранено правил: ") + MyRules.Count + " → " + Rules.FilePath + L.T(" · нажмите «Пересканировать», чтобы обновить маркеры"));
        }
        async Task AddRuleFromChecked()
        {
            var sel = lvMods.CheckedTags.Cast<Mod>().ToList();
            if (sel.Count < 1) { await Dlg.Info(L.T("Отметьте галочками 1–2 мода на странице «Установленные».")); return; }
            Func<Mod, string> id = m => !string.IsNullOrEmpty(m.PackageId) ? m.PackageId : (m.WorkshopId != null ? "ws:" + m.WorkshopId : "name:" + m.Name);
            var r = new RuleRow
            {
                TypeIndex = Array.IndexOf(Rule.Types, sel.Count >= 2 ? Rule.Incompatible : Rule.NoteT), A = id(sel[0]),
                B = sel.Count >= 2 ? id(sel[1]) : "", Note = sel.Count >= 2 ? sel[0].Name + " ↔ " + sel[1].Name : sel[0].Name
            };
            ruleRows.Add(r); grid.SelectedItem = r; grid.ScrollIntoView(r, null);
        }
        void RefreshWikiRules()
        {
            List<Rule> got = null;
            RunBg(L.T("Чтение вики RJW"), () =>
            {
                var r = Http.Get("https://gitgud.io/api/v4/projects/" + Uri.EscapeDataString("Ed86/rjw") + "/wikis?with_content=1", 60000);
                if (r.Error != null) throw new Exception(L.T("вики: ") + r.Error);
                foreach (var p in Json.Arr(Json.Parse(r.Body)))
                {
                    var d = Json.Obj(p);
                    if ((Json.Str(d, "slug") ?? "").IndexOf("ncompat", StringComparison.OrdinalIgnoreCase) >= 0) got = Rules.ParseWikiIncompat(Json.Str(d, "content") ?? "");
                }
            }, () => SetWikiRules(got));
        }
        void SetWikiRules(List<Rule> got)
        {
            if (got == null || got.Count == 0) { SetStatus(L.T("Вики: правила не найдены, оставлен встроенный список")); return; }
            WikiRules = got; Rules.Save(Rules.WikiCache, got); FillWikiGrid();
            SetStatus(L.T("Вики RJW: несовместимостей ") + got.Count);
        }
    }
}
