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
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Avalonia.Platform.Storage;

namespace RJWModManager
{
    /// <summary>One table row. Rows are updated in place (same object, new values), so a refresh keeps the scroll
    /// position, the selection and the check marks.</summary>
    public class TRow : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler PropertyChanged;
        public object Tag;
        /// <summary>Raised when the user (or code) changes the check mark.</summary>
        public static event Action<TRow> CheckedChanged;
        public string[] Cells { get; private set; }
        public IBrush[] Fore { get; private set; }
        public FontWeight[] W { get; private set; }
        public IBrush Back { get; private set; }
        public string Tip { get; private set; }
        bool chk;
        public bool Checked { get { return chk; } set { if (chk != value) { chk = value; Raise("Checked"); var h = CheckedChanged; if (h != null) h(this); } } }
        /// <summary>Header rows of groups (not mods) — the Found page uses them for source groups.</summary>
        public bool IsHeader;

        public TRow(object tag, string[] cells, IBrush fore, IBrush back, string tip = null)
        {
            Tag = tag; Cells = cells; Back = back; Tip = tip;
            Fore = Enumerable.Repeat(fore, cells.Length).ToArray();
            W = Enumerable.Repeat(FontWeight.Normal, cells.Length).ToArray();
        }
        public TRow Paint(int col, IBrush fore) { Fore[col] = fore; return this; }
        public TRow Bold(int col) { W[col] = FontWeight.SemiBold; return this; }
        internal void CopyFrom(TRow o)
        {
            Cells = o.Cells; Fore = o.Fore; W = o.W; Back = o.Back; Tip = o.Tip;
            Raise("Cells"); Raise("Fore"); Raise("W"); Raise("Back"); Raise("Tip");
        }
        void Raise(string n) { var h = PropertyChanged; if (h != null) h(this, new PropertyChangedEventArgs(n)); }
    }

    /// <summary>A DataGrid with text columns, optional check boxes, per-cell colours, own sorting and in-place refresh.</summary>
    public class Table : Border
    {
        public readonly DataGrid G;
        ObservableCollection<TRow> items = new ObservableCollection<TRow>();
        readonly bool checks; readonly int first;     // index of the first text column (after the check box column)
        readonly string[] headers;
        int sortCol = -1; bool sortAsc = true;
        public bool Sortable = true;

        public Table(bool checks, params string[] cols)
        {
            this.checks = checks; first = checks ? 1 : 0;
            G = new DataGrid
            {
                ItemsSource = items, IsReadOnly = !checks, SelectionMode = checks ? DataGridSelectionMode.Extended : DataGridSelectionMode.Single,
                CanUserResizeColumns = true, CanUserReorderColumns = true, CanUserSortColumns = true,
                HeadersVisibility = DataGridHeadersVisibility.Column, AutoGenerateColumns = false,
            };
            if (checks)
            {
                // header check box: check / uncheck every row in the table (what the filter shows)
                var all = new CheckBox { MinWidth = 0, MinHeight = 0, Padding = new Thickness(0), Margin = new Thickness(0), IsThreeState = false, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                G.Classes.Add("checks");
                ToolTip.SetTip(all, L.T("Отметить все / снять все"));
                all.Click += (s, e) => { bool v = all.IsChecked == true; foreach (var r in items) if (!r.IsHeader) r.Checked = v; };
                headerCheck = all;
                G.Columns.Add(new DataGridTemplateColumn
                {
                    Header = all, Width = new DataGridLength(58), CanUserSort = false, CanUserResize = false, CanUserReorder = false,
                    CellTemplate = new FuncDataTemplate<TRow>((r, ns) =>
                    {
                        var cb = new CheckBox { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(6, 0, 0, 0), MinWidth = 0 };
                        cb.Bind(CheckBox.IsCheckedProperty, new Binding("Checked") { Mode = BindingMode.TwoWay });
                        return cb;
                    })
                });
            }
            headers = new string[cols.Length];
            for (int i = 0; i < cols.Length; i++)
            {
                var parts = cols[i].Split('|'); int k = i;
                headers[i] = L.T(parts[0]);
                G.Columns.Add(new DataGridTemplateColumn
                {
                    Header = headers[i], IsReadOnly = true, CanUserSort = true, SortMemberPath = "C" + i,
                    Width = parts.Length > 1 && parts[1] == "*" ? new DataGridLength(1, DataGridLengthUnitType.Star) : new DataGridLength(parts.Length > 1 ? double.Parse(parts[1], System.Globalization.CultureInfo.InvariantCulture) : 120),
                    MinWidth = 40,
                    CellTemplate = new FuncDataTemplate<TRow>((r, ns) =>
                    {
                        var tb = new TextBlock(); tb.Classes.Add("cell");
                        tb.Bind(TextBlock.TextProperty, new Binding("Cells[" + k + "]"));
                        tb.Bind(TextBlock.ForegroundProperty, new Binding("Fore[" + k + "]"));
                        tb.Bind(TextBlock.FontWeightProperty, new Binding("W[" + k + "]"));
                        tb.Bind(ToolTip.TipProperty, new Binding("Tip"));
                        return tb;
                    })
                });
            }
            G.LoadingRow += (s, e) => e.Row.Bind(DataGridRow.BackgroundProperty, new Binding("Back"));
            G.Sorting += (s, e) =>
            {
                e.Handled = true;
                if (!Sortable) return;
                int c = G.Columns.IndexOf(e.Column) - first; if (c < 0) return;
                if (sortCol == c) sortAsc = !sortAsc; else { sortCol = c; sortAsc = true; }
                for (int i = 0; i < headers.Length; i++) G.Columns[i + first].Header = headers[i] + (i == sortCol ? (sortAsc ? "  ▲" : "  ▼") : "");
                var sel = G.SelectedItem;
                Swap(Sort(items.ToList()));
                if (sel != null) G.SelectedItem = sel;
            };
            G.KeyDown += (s, e) =>
            {   // space toggles the check marks of the selected rows (all of them get the first one's opposite)
                if (checks && e.Key == Key.Space && G.SelectedItems.Count > 0)
                {
                    var sel = G.SelectedItems.OfType<TRow>().ToList(); bool v = !sel[0].Checked;
                    foreach (var r in sel) r.Checked = v;
                    e.Handled = true;
                }
            };
            if (checks)
            {
                var menu = new ContextMenu();
                Func<string, Action, MenuItem> mi = (t, a) => { var m = new MenuItem { Header = t }; m.Click += (s, e) => a(); return m; };
                menu.Items.Add(mi(L.T("Отметить выделенные"), () => CheckSelected(true)));
                menu.Items.Add(mi(L.T("Снять отметку с выделенных"), () => CheckSelected(false)));
                menu.Items.Add(new Separator());
                menu.Items.Add(mi(L.T("Отметить все"), () => { foreach (var r in items) if (!r.IsHeader) r.Checked = true; }));
                menu.Items.Add(mi(L.T("Снять все отметки"), () => { foreach (var r in items) r.Checked = false; }));
                menu.Items.Add(mi(L.T("Инвертировать отметки"), () => { foreach (var r in items) if (!r.IsHeader) r.Checked = !r.Checked; }));
                menu.Items.Add(new Separator());
                menu.Items.Add(mi(L.T("Выделить все строки (Ctrl+A)"), () => G.SelectAll()));
                G.ContextMenu = menu;
            }
            Child = G;
        }

        List<TRow> Sort(List<TRow> rows)
        {
            if (sortCol < 0 || !Sortable) return rows;
            int c = sortCol;
            Comparison<TRow> cmp = (a, b) =>
            {
                var x = c < a.Cells.Length ? a.Cells[c] : ""; var y = c < b.Cells.Length ? b.Cells[c] : "";
                double dx, dy; int r;
                if (double.TryParse(x, out dx) && double.TryParse(y, out dy)) r = dx.CompareTo(dy);
                else r = string.Compare(x, y, StringComparison.CurrentCultureIgnoreCase);
                return sortAsc ? r : -r;
            };
            var l = rows.ToList();
            // stable sort
            var idx = l.Select((r, i) => new { r, i }).ToList();
            idx.Sort((p, q) => { var r = cmp(p.r, q.r); return r != 0 ? r : p.i.CompareTo(q.i); });
            return idx.Select(p => p.r).ToList();
        }

        TRow FirstVisible()
        {
            try
            {
                return G.GetVisualDescendants().OfType<DataGridRow>().Where(x => x.IsVisible && x.Bounds.Bottom > 2 && x.DataContext is TRow)
                        .OrderBy(x => x.Bounds.Y).Select(x => (TRow)x.DataContext).FirstOrDefault();
            }
            catch { return null; }
        }
        /// <summary>Scrolls so that the row is at the top again: to the end first, then back up to it.</summary>
        void KeepTop(TRow top)
        {
            int idx = items.IndexOf(top);
            if (idx <= 0) return;
            Dispatcher.UIThread.Post(() =>
            {
                try { G.ScrollIntoView(items[items.Count - 1], null); G.UpdateLayout(); G.ScrollIntoView(top, null); } catch { }
            }, DispatcherPriority.Loaded);
        }
        /// <summary>One new collection instead of thousands of single change notifications.</summary>
        void Swap(List<TRow> rows) { items = new ObservableCollection<TRow>(rows); G.ItemsSource = items; G.SelectedItem = null; }
        public IEnumerable<TRow> Rows { get { return items; } }
        public int Count { get { return items.Count; } }
        public object SelectedTag { get { var r = G.SelectedItem as TRow; return r != null ? r.Tag : null; } }
        CheckBox headerCheck;
        public IEnumerable<object> CheckedTags { get { return items.Where(r => r.Checked && !r.IsHeader).Select(r => r.Tag); } }
        public IEnumerable<object> SelectedTags { get { return G.SelectedItems.OfType<TRow>().Where(r => !r.IsHeader).Select(r => r.Tag); } }
        /// <summary>Rows selected with the mouse (Shift / Ctrl) get the check mark set or cleared.</summary>
        public void CheckSelected(bool v) { foreach (var r in G.SelectedItems.OfType<TRow>().ToList()) if (!r.IsHeader) r.Checked = v; }
        public void SetChecked(Func<object, bool> f) { foreach (var r in items) r.Checked = f(r.Tag); }
        public void ClearSelection() { foreach (var r in items) r.Checked = false; G.SelectedItem = null; if (headerCheck != null) headerCheck.IsChecked = false; }
        public void Select(object tag)
        {
            var r = items.FirstOrDefault(x => Equals(x.Tag, tag));
            if (r != null) { G.SelectedItem = r; G.ScrollIntoView(r, null); }
        }

        /// <summary>Puts the new rows in: rows with the same Tag are updated in place, the rest inserted/removed.
        /// A big change (new filter) swaps everything at once.</summary>
        public void SetRows(List<TRow> rows)
        {
            rows = Sort(rows);
            var old = new Dictionary<object, TRow>();
            foreach (var r in items) if (r.Tag != null && !old.ContainsKey(r.Tag)) old[r.Tag] = r;
            var final = new List<TRow>(rows.Count);
            int reused = 0;
            foreach (var r in rows)
            {
                TRow o;
                if (r.Tag != null && old.TryGetValue(r.Tag, out o)) { old.Remove(r.Tag); o.CopyFrom(r); final.Add(o); reused++; }
                else final.Add(r);
            }
            // in place only when the rows that stay keep their order (the DataGrid's view mishandles moves)
            var keep = new HashSet<TRow>(final);
            var stayOld = items.Where(keep.Contains).ToList();
            var present = new HashSet<TRow>(items);
            var stayNew = final.Where(present.Contains).ToList();
            bool sameOrder = stayOld.Count == stayNew.Count && stayOld.SequenceEqual(stayNew);
            if (items.Count == 0 || !sameOrder || reused < Math.Min(items.Count, final.Count) / 2)
            {
                var sel = G.SelectedItem as TRow;
                var top = FirstVisible();
                Swap(final);
                G.SelectedItem = sel != null && final.Contains(sel) ? sel : null;
                if (top != null && final.Contains(top)) KeepTop(top);
                return;
            }
            for (int i = items.Count - 1; i >= 0; i--) if (!keep.Contains(items[i])) items.RemoveAt(i);
            for (int i = 0; i < final.Count; i++)
                if (i >= items.Count || !ReferenceEquals(items[i], final[i])) items.Insert(i, final[i]);
            if (Environment.GetEnvironmentVariable("RJWMM_DEBUG") == "1")
                Dispatcher.UIThread.Post(() =>
                {
                    var vis = G.GetVisualDescendants().OfType<DataGridRow>().Where(x => x.IsVisible).OrderBy(x => x.Bounds.Y).Select(x => x.DataContext is TRow ? ((TRow)x.DataContext).Cells[Math.Min(1, ((TRow)x.DataContext).Cells.Length - 1)] : "?").Take(8);
                    Log.W("DEBUG items[0..7]: " + string.Join(" | ", items.Take(8).Select(x => x.Cells[Math.Min(1, x.Cells.Length - 1)])));
                    Log.W("DEBUG visible: " + string.Join(" | ", vis));
                }, DispatcherPriority.Background);
        }
    }

    public static class K
    {
        static WindowIcon icon;
        public static WindowIcon Icon
        {
            get
            {
                if (icon == null) try { icon = new WindowIcon(Avalonia.Platform.AssetLoader.Open(new Uri("avares://RJWModManager/Assets/icon-256.png"))); } catch { }
                return icon;
            }
        }
        public static Button Btn(string t, Action h, bool primary = false)
        {
            var b = new Button { Content = t };
            if (primary) b.Classes.Add("primary");
            b.Click += (s, e) => { try { h(); } catch (Exception ex) { Log.E("Кнопка «" + t + "»", ex); } };
            return b;
        }
        public static Button BtnAsync(string t, Func<Task> h, bool primary = false)
        {
            var b = new Button { Content = t };
            if (primary) b.Classes.Add("primary");
            b.Click += async (s, e) => { try { await h(); } catch (Exception ex) { Log.E("Кнопка «" + t + "»", ex); } };
            return b;
        }
        public static WrapPanel Bar(params Control[] cs)
        {
            var p = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 4) };
            foreach (var c in cs) { c.Margin = new Thickness(0, 3, 8, 3); c.VerticalAlignment = VerticalAlignment.Center; p.Children.Add(c); }
            return p;
        }
        public static TextBlock Lbl(string t, string cls = null)
        {
            var l = new TextBlock { Text = t, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
            if (cls != null) l.Classes.Add(cls);
            return l;
        }
        public static CheckBox Chk(string t, bool v) { return new CheckBox { Content = t, IsChecked = v }; }
        public static bool On(this CheckBox c) { return c.IsChecked == true; }
        public static ComboBox Combo(double width, params string[] items)
        {
            return new ComboBox { ItemsSource = items.ToList(), SelectedIndex = 0, Width = width };
        }
        public static TextBox Text(double width, string text = "") { return new TextBox { Width = width, Text = text ?? "" }; }
        /// <summary>Runs the action 300 ms after the last keystroke instead of on every letter.</summary>
        public static void Debounce(TextBox tb, Action a)
        {
            var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
            t.Tick += (s, e) => { t.Stop(); a(); };
            tb.TextChanged += (s, e) => { t.Stop(); t.Start(); };
        }
        public static TextBox Details()
        {
            var t = new TextBox { IsReadOnly = true, TextWrapping = TextWrapping.Wrap, AcceptsReturn = true, VerticalContentAlignment = VerticalAlignment.Top };
            t.Classes.Add("details");
            ScrollViewer.SetVerticalScrollBarVisibility(t, Avalonia.Controls.Primitives.ScrollBarVisibility.Auto);
            return t;
        }
        /// <summary>Digits-only field that never holds a value outside [min, max]: a larger number is replaced by the maximum at once.</summary>
        public static TextBox NumField(int min, int max, int value)
        {
            var tb = new TextBox { Width = 120, Text = Math.Max(min, Math.Min(max, value)).ToString() };
            bool busy = false;
            tb.TextChanged += (s, e) =>
            {
                if (busy) return; busy = true;
                try
                {
                    var digits = new string((tb.Text ?? "").Where(char.IsDigit).ToArray());
                    long v;
                    if (digits.Length > 0 && long.TryParse(digits, out v) && v > max) { digits = max.ToString(); Log.D("Значение " + v + " больше максимума " + max + " — поставлен максимум"); }
                    if (digits != tb.Text) { tb.Text = digits; tb.CaretIndex = digits.Length; }
                }
                finally { busy = false; }
            };
            tb.LostFocus += (s, e) => { long v; if (!long.TryParse(tb.Text, out v) || v < min) tb.Text = min.ToString(); };
            return tb;
        }
        public static int NumValue(TextBox tb, int min, int max) { int v; return int.TryParse(tb.Text, out v) ? Math.Max(min, Math.Min(max, v)) : min; }

        /// <summary>Left: the table. Right: a picture (16:9 to the width) with a note under it, then the description.</summary>
        public static Grid SplitRight(Control left, TextBox details, out Image pic, out TextBlock note, double rightWidth)
        {
            var g = new Grid { ColumnDefinitions = new ColumnDefinitions("*,6," + rightWidth.ToString(System.Globalization.CultureInfo.InvariantCulture)) };
            Grid.SetColumn(left, 0); g.Children.Add(left);
            var sp = new GridSplitter { ResizeDirection = GridResizeDirection.Columns }; Grid.SetColumn(sp, 1); g.Children.Add(sp);
            var right = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,*") };
            var p = new Image { Stretch = Stretch.Uniform, Height = 220, HorizontalAlignment = HorizontalAlignment.Stretch, IsVisible = false };
            var n = Lbl("", "muted"); n.Margin = new Thickness(2, 4, 0, 4);
            Grid.SetRow(p, 0); Grid.SetRow(n, 1); Grid.SetRow(details, 2);
            right.Children.Add(p); right.Children.Add(n); right.Children.Add(details);
            right.SizeChanged += (s, e) => { p.Height = Math.Max(110, Math.Min(right.Bounds.Height / 2, (right.Bounds.Width - 4) * 9 / 16)); };
            Grid.SetColumn(right, 2); g.Children.Add(right);
            pic = p; note = n;
            return g;
        }
        public static Grid SplitDown(Control top, Control bottom, double bottomHeight)
        {
            var g = new Grid { RowDefinitions = new RowDefinitions("*,6," + bottomHeight.ToString(System.Globalization.CultureInfo.InvariantCulture)) };
            Grid.SetRow(top, 0); g.Children.Add(top);
            var sp = new GridSplitter { ResizeDirection = GridResizeDirection.Rows }; Grid.SetRow(sp, 1); g.Children.Add(sp);
            Grid.SetRow(bottom, 2); g.Children.Add(bottom);
            return g;
        }
        /// <summary>Toolbar rows docked at the top, the rest fills the page.</summary>
        public static DockPanel Page(Control fill, params Control[] topRows)
        {
            var d = new DockPanel { LastChildFill = true };
            foreach (var r in topRows) { DockPanel.SetDock(r, Dock.Top); d.Children.Add(r); }
            d.Children.Add(fill);
            return d;
        }
        public static string AppFont(string lang)
        {
            // first choice per language (CJK glyphs differ between zh / ja / ko), then fallbacks on every system
            string cjk;
            switch (lang)
            {
                case "zh": cjk = "Microsoft YaHei UI, PingFang SC, Noto Sans CJK SC, Source Han Sans SC, WenQuanYi Micro Hei, "; break;
                case "ja": cjk = "Yu Gothic UI, Meiryo UI, Hiragino Sans, Noto Sans CJK JP, Source Han Sans JP, "; break;
                case "ko": cjk = "Malgun Gothic, Apple SD Gothic Neo, Noto Sans CJK KR, Source Han Sans KR, NanumGothic, "; break;
                default: cjk = ""; break;
            }
            return cjk + "Inter, Segoe UI, Noto Sans, DejaVu Sans, Segoe UI Symbol, Apple Symbols";
        }
    }

    /// <summary>Message boxes and simple question dialogs (Avalonia has none built in).</summary>
    public static class Dlg
    {
        public static Window Owner;
        /// <summary>The window a new dialog belongs on: the topmost open one (a dialog may open from another dialog).</summary>
        static Window Top()
        {
            var o = Owner;
            while (o != null)
            {
                var next = o.OwnedWindows.LastOrDefault(w => w.IsVisible);
                if (next == null) break;
                o = next;
            }
            return o;
        }

        /// <summary>Shows text and buttons; returns the index of the pressed button, -1 when closed.</summary>
        public static async Task<int> Ask(string title, string text, params string[] buttons)
        {
            if (buttons.Length == 0) buttons = new[] { "OK" };
            int result = -1;
            var w = new Window
            {
                Title = title, SizeToContent = SizeToContent.WidthAndHeight, CanResize = false, ShowInTaskbar = false,
                WindowStartupLocation = WindowStartupLocation.CenterOwner, MaxWidth = 900, MaxHeight = 760,
                FontFamily = Owner != null ? Owner.FontFamily : FontFamily.Default, Icon = K.Icon,
            };
            var body = new SelectableTextBlock { Text = text, TextWrapping = TextWrapping.Wrap, MaxWidth = 760 };
            var bar = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8, Margin = new Thickness(0, 16, 0, 0) };
            for (int i = 0; i < buttons.Length; i++)
            {
                int k = i;
                var b = new Button { Content = buttons[i], MinWidth = 96, HorizontalContentAlignment = HorizontalAlignment.Center };
                if (i == 0) { b.Classes.Add("primary"); b.IsDefault = true; }
                b.Click += (s, e) => { result = k; w.Close(); };
                bar.Children.Add(b);
            }
            w.KeyDown += (s, e) => { if (e.Key == Key.Escape) w.Close(); };
            var root = new DockPanel { Margin = new Thickness(20, 18, 20, 16) };
            DockPanel.SetDock(bar, Dock.Bottom); root.Children.Add(bar);
            root.Children.Add(new ScrollViewer { Content = body, MaxHeight = 560, VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto });
            w.Content = root;
            var top = Top();
            if (top != null && top.IsVisible) await w.ShowDialog(top);
            else
            {
                var tcs = new TaskCompletionSource<bool>(); w.Closed += (s, e) => tcs.TrySetResult(true);
                w.WindowStartupLocation = WindowStartupLocation.CenterScreen; w.Show(); await tcs.Task;
            }
            return result;
        }
        /// <summary>One line of text from the user; null when cancelled.</summary>
        public static async Task<string> AskText(string title, string prompt, string def, Window owner = null)
        {
            string result = null;
            var w = new Window { Title = title, SizeToContent = SizeToContent.WidthAndHeight, CanResize = false, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.CenterOwner, Icon = K.Icon, FontFamily = Owner != null ? Owner.FontFamily : FontFamily.Default };
            var tb = new TextBox { Text = def ?? "", Width = 420 };
            var ok = new Button { Content = "OK", MinWidth = 96, IsDefault = true, HorizontalContentAlignment = HorizontalAlignment.Center }; ok.Classes.Add("primary");
            var cancel = new Button { Content = L.T("Отмена"), MinWidth = 96, HorizontalContentAlignment = HorizontalAlignment.Center };
            ok.Click += (s, e) => { result = tb.Text; w.Close(); };
            cancel.Click += (s, e) => w.Close();
            w.KeyDown += (s, e) => { if (e.Key == Key.Escape) w.Close(); };
            var bar = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8, Margin = new Thickness(0, 14, 0, 0) };
            bar.Children.Add(ok); bar.Children.Add(cancel);
            var p = new StackPanel { Margin = new Thickness(20, 18, 20, 16), Spacing = 8 };
            p.Children.Add(new TextBlock { Text = prompt }); p.Children.Add(tb); p.Children.Add(bar);
            w.Content = p;
            w.Opened += (s, e) => { tb.Focus(); tb.SelectAll(); };
            await w.ShowDialog(owner ?? Top());
            return result;
        }
        public static async Task<string> PickFile(string title)
        {
            var top = Top(); if (top == null) return null;
            var r = await top.StorageProvider.OpenFilePickerAsync(new Avalonia.Platform.Storage.FilePickerOpenOptions { Title = title, AllowMultiple = false });
            return r != null && r.Count > 0 ? r[0].TryGetLocalPath() : null;
        }
        public static Task<int> Info(string text, string title = null) { return Ask(title ?? "RJW Mod Manager", text, "OK"); }
        public static async Task<bool> OkCancel(string text, string title) { return await Ask(title, text, "OK", L.T("Отмена")) == 0; }
        public static async Task<bool> YesNo(string text, string title) { return await Ask(title, text, L.T("Да"), L.T("Нет")) == 0; }
        public static void Fire(string text, string title = null) { Dispatcher.UIThread.Post(async () => await Info(text, title)); }

        public static async Task<string> PickFolder(string start)
        {
            if (Owner == null) return null;
            var sp = Owner.StorageProvider;
            Avalonia.Platform.Storage.IStorageFolder startF = null;
            try { if (!string.IsNullOrEmpty(start) && Directory.Exists(start)) startF = await sp.TryGetFolderFromPathAsync(start); } catch { }
            var r = await sp.OpenFolderPickerAsync(new Avalonia.Platform.Storage.FolderPickerOpenOptions { AllowMultiple = false, SuggestedStartLocation = startF });
            return r != null && r.Count > 0 ? r[0].TryGetLocalPath() : null;
        }
        public static async Task<string> SaveFile(string suggestedName, string typeName, string ext)
        {
            if (Owner == null) return null;
            var f = await Owner.StorageProvider.SaveFilePickerAsync(new Avalonia.Platform.Storage.FilePickerSaveOptions
            {
                SuggestedFileName = suggestedName, DefaultExtension = ext,
                FileTypeChoices = new[] { new Avalonia.Platform.Storage.FilePickerFileType(typeName) { Patterns = new[] { "*." + ext } } }
            });
            return f != null ? f.TryGetLocalPath() : null;
        }
        public static async Task Copy(string text)
        {
            try { if (Owner != null && Owner.Clipboard != null) await Owner.Clipboard.SetTextAsync(text); } catch (Exception ex) { Log.E("Буфер обмена", ex); }
        }
    }

    /// <summary>Preview pictures: the mod's own About/Preview.png or the repository's one, cached in cache/previews.</summary>
    public class Preview
    {
        readonly Image pic; readonly TextBlock note; int token;
        public Preview(Image p, TextBlock n) { pic = p; note = n; }
        static string CacheDir { get { return Path.Combine(Settings.DataDir, "cache", "previews"); } }
        public static string Local(string modFolder)
        {
            try
            {
                var about = Platform.FindCi(modFolder, "About");
                if (about == null || !Directory.Exists(about)) return null;
                return Directory.GetFiles(about).FirstOrDefault(f => { var n = Path.GetFileName(f).ToLowerInvariant(); return n == "preview.png" || n == "preview.jpg" || n == "preview.jpeg"; });
            }
            catch { return null; }
        }
        public void Clear() { token++; pic.Source = null; pic.IsVisible = false; note.Text = ""; }
        public void Load(string localFile, List<string> urls)
        {
            int my = ++token;
            pic.Source = null; pic.IsVisible = false;      // no empty box above the description while there is no picture
            if (localFile == null && (urls == null || urls.Count == 0)) { note.Text = L.T("Нет картинки"); return; }
            note.Text = L.T("Загрузка картинки…");
            Task.Run(() =>
            {
                byte[] data = null;
                if (localFile != null) { try { data = File.ReadAllBytes(localFile); } catch { } }
                if (data == null && urls != null)
                    foreach (var u in urls)
                    {
                        string key;
                        using (var md5 = System.Security.Cryptography.MD5.Create()) key = Convert.ToHexString(md5.ComputeHash(System.Text.Encoding.UTF8.GetBytes(u)));
                        var cf = Path.Combine(CacheDir, key + ".img"); var none = Path.Combine(CacheDir, key + ".none");
                        if (File.Exists(cf)) { data = File.ReadAllBytes(cf); break; }
                        if (File.Exists(none) && (DateTime.Now - File.GetLastWriteTime(none)).TotalDays < 3) continue;
                        if (my != token) return null;
                        int code; data = Http.GetBytes(u, out code);
                        try
                        {
                            Directory.CreateDirectory(CacheDir);
                            if (data != null) { File.WriteAllBytes(cf, data); break; }
                            if (code == 404) File.WriteAllText(none, "");
                        }
                        catch { }
                    }
                if (data == null) return null;
                try { using (var ms = new MemoryStream(data)) return Bitmap.DecodeToWidth(ms, 960); }
                catch (Exception ex) { Log.Warn("Картинка не читается: " + ex.Message); return null; }
            }).ContinueWith(t =>
            {
                var bmp = t.Exception == null ? t.Result : null;
                Dispatcher.UIThread.Post(() =>
                {
                    if (my != token) { if (bmp != null) bmp.Dispose(); return; }
                    if (bmp == null) { note.Text = L.T("Нет картинки"); return; }
                    var old = pic.Source as IDisposable; pic.Source = bmp; pic.IsVisible = true; if (old != null) old.Dispose();
                    note.Text = "";
                });
            });
        }
    }
}
