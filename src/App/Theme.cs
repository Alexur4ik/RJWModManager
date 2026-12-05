using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Media.Immutable;

namespace RJWModManager
{
    /// <summary>Colour themes. Apply() puts the palette into the application resources: styles (App.axaml) refer to them
    /// with DynamicResource, so a theme switch repaints everything at once.</summary>
    public class Pal
    {
        public string Name; public bool Dark;
        public Color Back, Side, Panel, Fore, Muted, Accent, AccentFore, Border, Input, Header, Sel, SelFore;
        public Color RowErr, RowWarn, RowOk, RowInfo, RowMine, TxtErr, TxtWarn, TxtOk, TxtInfo;

        static Color H(string hex) { return Color.Parse(hex); }

        public static readonly List<Pal> All = new List<Pal>
        {
            new Pal { Name = "Тёмная", Dark = true,
                Back = H("#1e1f24"), Side = H("#16171b"), Panel = H("#2a2c33"), Fore = H("#ececf0"), Muted = H("#a8aab4"),
                Accent = H("#c2477a"), AccentFore = Colors.White, Border = H("#3a3d46"), Input = H("#24262c"), Header = H("#2f323a"),
                Sel = H("#5a2a40"), SelFore = Colors.White,
                RowErr = H("#4a2328"), RowWarn = H("#46391f"), RowOk = H("#1f3d2b"), RowInfo = H("#22324a"), RowMine = H("#2a2f4d"),
                TxtErr = H("#ff7b86"), TxtWarn = H("#f2c14e"), TxtOk = H("#6fd39a"), TxtInfo = H("#7fb2ff") },
            new Pal { Name = "Светлая", Dark = false,
                Back = H("#f6f6f8"), Side = H("#ecebf0"), Panel = H("#ffffff"), Fore = H("#1f2024"), Muted = H("#6b6d76"),
                Accent = H("#b0336a"), AccentFore = Colors.White, Border = H("#d3d3da"), Input = H("#ffffff"), Header = H("#ebeaf0"),
                Sel = H("#f3cfe0"), SelFore = H("#1f2024"),
                RowErr = H("#ffe1e3"), RowWarn = H("#fff3d1"), RowOk = H("#dff5e6"), RowInfo = H("#e3eeff"), RowMine = H("#e6eaff"),
                TxtErr = H("#c0242f"), TxtWarn = H("#a86b00"), TxtOk = H("#1d8a4b"), TxtInfo = H("#2a62c9") },
            new Pal { Name = "RimWorld", Dark = true,
                Back = H("#23211c"), Side = H("#1a1915"), Panel = H("#33302a"), Fore = H("#efe9d8"), Muted = H("#b3ac9a"),
                Accent = H("#8a6d3b"), AccentFore = H("#fff6e0"), Border = H("#4a4539"), Input = H("#2b2924"), Header = H("#3b372f"),
                Sel = H("#5b4a2a"), SelFore = H("#fff6e0"),
                RowErr = H("#4d2622"), RowWarn = H("#4a3d1e"), RowOk = H("#2c3d22"), RowInfo = H("#263644"), RowMine = H("#3a3324"),
                TxtErr = H("#ff8a7a"), TxtWarn = H("#e8c46a"), TxtOk = H("#9bd26f"), TxtInfo = H("#8fc0e8") },
            new Pal { Name = "Сирень", Dark = true,
                Back = H("#211d2b"), Side = H("#19161f"), Panel = H("#2e2939"), Fore = H("#f1ecf8"), Muted = H("#b0a7c2"),
                Accent = H("#8e5cd9"), AccentFore = Colors.White, Border = H("#3f3850"), Input = H("#27222f"), Header = H("#352f42"),
                Sel = H("#4b3570"), SelFore = Colors.White,
                RowErr = H("#4a2433"), RowWarn = H("#463a24"), RowOk = H("#213d34"), RowInfo = H("#26304d"), RowMine = H("#32295a"),
                TxtErr = H("#ff7fa0"), TxtWarn = H("#f0c35c"), TxtOk = H("#72d6a8"), TxtInfo = H("#94b4ff") },
        };
        public static Pal Get(string name) { return All.FirstOrDefault(t => t.Name == name) ?? All[0]; }
        public static Pal Cur = All[0];

        public static Color Blend(Color a, Color b, double k)
        {
            Func<byte, byte, byte> m = (x, y) => (byte)Math.Round(x + (y - x) * k);
            return Color.FromRgb(m(a.R, b.R), m(a.G, b.G), m(a.B, b.B));
        }

        static readonly Dictionary<uint, IBrush> brushes = new Dictionary<uint, IBrush>();
        /// <summary>Shared immutable brush per colour (tables create thousands of cells).</summary>
        public static IBrush Br(Color c)
        {
            lock (brushes)
            {
                IBrush b; var k = c.ToUInt32();
                if (!brushes.TryGetValue(k, out b)) brushes[k] = b = new ImmutableSolidColorBrush(c);
                return b;
            }
        }

        public static void Apply(Pal t)
        {
            Cur = t;
            var app = Application.Current; if (app == null) return;
            app.RequestedThemeVariant = t.Dark ? ThemeVariant.Dark : ThemeVariant.Light;
            var r = app.Resources;
            Action<string, Color> B = (k, c) => r[k] = new SolidColorBrush(c);
            B("Back", t.Back); B("Side", t.Side); B("Panel", t.Panel); B("Fore", t.Fore); B("Muted", t.Muted);
            B("Accent", t.Accent); B("AccentFore", t.AccentFore); B("Border", t.Border); B("Input", t.Input); B("Header", t.Header);
            B("Sel", t.Sel); B("SelFore", t.SelFore); B("TxtWarn", t.TxtWarn); B("TxtErr", t.TxtErr); B("TxtOk", t.TxtOk);
            B("NavHover", Blend(t.Side, t.Accent, 0.22));
            B("AccentHover", Blend(t.Accent, t.Dark ? Colors.White : Colors.Black, 0.12));
            B("AccentPressed", Blend(t.Accent, Colors.Black, 0.2));
            B("RowHover", Blend(t.Input, t.Accent, 0.12));
            B("GridLine", Blend(t.Input, t.Border, 0.6));

            // Fluent's own controls
            r["SystemAccentColor"] = t.Accent;
            r["SystemAccentColorDark1"] = Blend(t.Accent, Colors.Black, 0.15); r["SystemAccentColorDark2"] = Blend(t.Accent, Colors.Black, 0.3); r["SystemAccentColorDark3"] = Blend(t.Accent, Colors.Black, 0.45);
            r["SystemAccentColorLight1"] = Blend(t.Accent, Colors.White, 0.15); r["SystemAccentColorLight2"] = Blend(t.Accent, Colors.White, 0.3); r["SystemAccentColorLight3"] = Blend(t.Accent, Colors.White, 0.45);
            B("TextControlBackground", t.Input); B("TextControlBackgroundPointerOver", Blend(t.Input, t.Fore, 0.05)); B("TextControlBackgroundFocused", t.Input);
            B("TextControlForeground", t.Fore); B("TextControlForegroundPointerOver", t.Fore); B("TextControlForegroundFocused", t.Fore);
            B("TextControlBorderBrush", t.Border); B("TextControlBorderBrushPointerOver", Blend(t.Border, t.Accent, 0.4));
            B("TextControlSelectionHighlightColor", t.Accent);
            B("ComboBoxBackground", t.Input); B("ComboBoxBackgroundPointerOver", Blend(t.Input, t.Accent, 0.15)); B("ComboBoxBorderBrush", t.Border);
            B("ComboBoxDropDownBackground", t.Panel); B("ComboBoxForeground", t.Fore);
            B("ButtonBackground", t.Panel); B("ButtonBackgroundPointerOver", Blend(t.Panel, t.Accent, 0.22)); B("ButtonBackgroundPressed", Blend(t.Panel, t.Accent, 0.4));
            B("ButtonForeground", t.Fore); B("ButtonForegroundPointerOver", t.Fore); B("ButtonForegroundPressed", t.Fore);
            B("ButtonBorderBrush", t.Border); B("ButtonBorderBrushPointerOver", Blend(t.Border, t.Accent, 0.5));
            B("CheckBoxForegroundUnchecked", t.Fore); B("CheckBoxForegroundChecked", t.Fore); B("CheckBoxForegroundUncheckedPointerOver", t.Fore); B("CheckBoxForegroundCheckedPointerOver", t.Fore);
            r["DataGridCellFocusVisualPrimaryBrush"] = Brushes.Transparent; r["DataGridCellFocusVisualSecondaryBrush"] = Brushes.Transparent;   // no frame around the clicked cell
            B("DataGridRowSelectedUnfocusedBackgroundBrush", t.Sel); B("DataGridRowSelectedHoveredUnfocusedBackgroundBrush", t.Sel);
            B("ToolTipBackground", t.Panel); B("ToolTipForeground", t.Fore); B("ToolTipBorderBrush", t.Border);
            B("ScrollBarThumbFill", Blend(t.Input, t.Fore, 0.3)); B("ScrollBarThumbFillPointerOver", Blend(t.Input, t.Fore, 0.45));
        }
    }
}
