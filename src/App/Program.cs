using System;
using System.Globalization;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Layout;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using Avalonia.Threading;

namespace RJWModManager
{
    static class Program
    {
        [System.Runtime.InteropServices.DllImport("kernel32.dll")] static extern uint SetErrorMode(uint mode);

        [STAThread]
        static int Main(string[] args)
        {
            if (OperatingSystem.IsWindows()) { try { SetErrorMode(0x0001 | 0x0002 | 0x8000); } catch { } }   // FAILCRITICALERRORS | NOGPFAULTERRORBOX | NOOPENFILEERRORBOX
            if (args.Length > 0 && args[0] == "--cli") return CliMode.Run(args);
            if (args.Length > 0 && args[0] == "--steam") return SteamBridge.ChildMain(args);     // short-lived Steam helper (see SteamBridge)
            Log.Init(Settings.DataDir);
            AppDomain.CurrentDomain.UnhandledException += (s, e) => Log.E("Необработанное исключение (фатальное=" + e.IsTerminating + ")", e.ExceptionObject as Exception);
            System.Threading.Tasks.TaskScheduler.UnobservedTaskException += (s, e) => { Log.E("Необработанное исключение в фоновой задаче", e.Exception); e.SetObserved(); };
            Log.W("Запуск на " + Platform.Name + ". Данные: " + Settings.DataDir + ". Логи: " + Log.Dir);
            try { BuildAvaloniaApp().StartWithClassicDesktopLifetime(args, ShutdownMode.OnExplicitShutdown); }
            catch (Exception ex) { Log.E("Сбой интерфейса", ex); return 1; }
            Log.W("Выход. Ошибок за сессию: " + Log.Errors + ", медленных операций: " + Log.Slow);
            return 0;
        }

        public static AppBuilder BuildAvaloniaApp()
        {
            return AppBuilder.Configure<App>()
                .UsePlatformDetect()
                .WithInterFont()
                .With(new FontManagerOptions
                {
                    // glyphs missing from the UI font (CJK, symbols) come from these, whichever the system has
                    FontFallbacks = new[]
                    {
                        "Segoe UI Symbol", "Segoe UI Emoji", "Microsoft YaHei UI", "Yu Gothic UI", "Malgun Gothic",
                        "PingFang SC", "Hiragino Sans", "Apple SD Gothic Neo", "Apple Symbols",
                        "Noto Sans CJK SC", "Noto Sans CJK JP", "Noto Sans CJK KR", "Noto Sans Symbols 2", "DejaVu Sans",
                    }.Select(f => new FontFallback { FontFamily = new FontFamily(f) }).ToArray()
                })
                .LogToTrace();
        }
    }

    public class App : Application
    {
        public override void Initialize() { AvaloniaXamlLoader.Load(this); }

        public override void OnFrameworkInitializationCompleted()
        {
            var desktop = ApplicationLifetime as IClassicDesktopStyleApplicationLifetime;
            if (desktop != null)
            {
                Dispatcher.UIThread.UnhandledException += (s, e) =>
                {
                    Log.E("Ошибка в интерфейсе", e.Exception); e.Handled = true;
                    Dlg.Fire(e.Exception.Message + L.T("\n\nПодробности записаны в лог:\n") + Log.SessionFile, L.T("Ошибка"));
                };
                var st = Settings.Load();
                Pal.Apply(Pal.Get(st.Theme));
                if (string.IsNullOrEmpty(st.Language) || Array.IndexOf(L.Codes, st.Language) < 0)
                {
                    var lw = new LanguageWindow();
                    lw.Closed += (s, e) =>
                    {
                        st.Language = lw.Code;
                        try { st.Save(); } catch (Exception ex) { Log.E("Сохранение выбора языка", ex); }
                        Log.W("Первый запуск: выбран язык " + st.Language);
                        StartMain(desktop, st.Language);
                    };
                    desktop.MainWindow = lw;
                    lw.Show();
                }
                else StartMain(desktop, st.Language);
            }
            base.OnFrameworkInitializationCompleted();
        }

        static void StartMain(IClassicDesktopStyleApplicationLifetime desktop, string lang)
        {
            L.Lang = lang;
            var w = new MainWindow();
            desktop.MainWindow = w;
            w.Closed += (s, e) => desktop.Shutdown();
            w.Show();
        }
    }

    /// <summary>First-start language choice. Asian languages carry a note that their translation was made with AI.</summary>
    public class LanguageWindow : Window
    {
        public string Code = "en";
        public LanguageWindow()
        {
            Title = "RJW Mod Manager — Language / Язык / 语言 / 言語 / 언어"; Icon = K.Icon;
            SizeToContent = SizeToContent.WidthAndHeight; CanResize = false; WindowStartupLocation = WindowStartupLocation.CenterScreen;
            FontFamily = new FontFamily(K.AppFont("en"));
            var p = new StackPanel { Margin = new Thickness(24, 20, 24, 20), Spacing = 4, MinWidth = 460 };
            p.Children.Add(new TextBlock { Text = "Choose the interface language", FontSize = 20, FontWeight = FontWeight.SemiBold });
            var sub = K.Lbl("Выберите язык · 选择语言 · 言語を選択 · 언어 선택", "muted"); sub.Margin = new Thickness(0, 0, 0, 12); p.Children.Add(sub);
            string sys = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
            int def = Array.IndexOf(L.Codes, sys); if (def < 0) def = 0;
            Code = L.Codes[def];
            for (int i = 0; i < L.Codes.Length; i++)
            {
                var code = L.Codes[i];
                var rb = new RadioButton { Content = L.Names[i], GroupName = "lang", IsChecked = i == def, FontSize = 15, FontFamily = new FontFamily(K.AppFont(code)) };
                rb.IsCheckedChanged += (s, e) => { if (rb.IsChecked == true) Code = code; };
                p.Children.Add(rb);
                var note = L.AiNote(code);
                if (note != null)
                {
                    var n = K.Lbl(note + "  (AI translation, may contain errors)", "warn");
                    n.FontSize = 12; n.Margin = new Thickness(30, -4, 0, 4); n.FontFamily = new FontFamily(K.AppFont(code));
                    p.Children.Add(n);
                }
            }
            var later = K.Lbl("You can change it later in Settings · Можно поменять позже в настройках", "muted"); later.Margin = new Thickness(0, 12, 0, 8); p.Children.Add(later);
            var ok = new Button { Content = "OK", MinWidth = 120, HorizontalContentAlignment = HorizontalAlignment.Center, IsDefault = true };
            ok.Classes.Add("primary");
            ok.Click += (s, e) => Close();
            p.Children.Add(ok);
            Content = p;
        }
    }
}
