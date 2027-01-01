using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using Helium.Core;
using Microsoft.Win32;

namespace Helium;

public sealed class App : Application
{
    /// <summary>No animation: used for captures.</summary>
    public static bool Still;
    private static System.Windows.Forms.NotifyIcon? _tray;
    private static bool _quitting;

    [STAThread]
    public static int Main(string[] a)
    {
        if (a is ["--worker", var pipe, var pid] && int.TryParse(pid, out var p)) return Worker.Run(pipe, p);
        if (a.Length > 1 && a[0] == "--selftest") return Tests.Run(a[1]);
        if (a.Length > 1 && a[0] is "--shots" or "--icon") { Still = true; Settings.TestDir = Path.Combine(a[1], "donnees"); return New().Dev(a); }

        if (a.Length > 0 && a[0] == "--uninstall") return Undo.Uninstall(a.Contains("undo"));

        if (Environment.GetEnvironmentVariable("HELIUM_ESSAI") is { Length: > 0 } essai && essai.All(c => char.IsLetterOrDigit(c) || c == '-'))
            Settings.TestDir = Path.Combine(Path.GetTempPath(), "helium-essai" + essai); // tests never read or write the person's own settings

        using var one = new Mutex(true, Obj("Running"), out var first);
        using var show = new EventWaitHandle(false, EventResetMode.AutoReset, Obj("Show"));
        using var quit = new EventWaitHandle(false, EventResetMode.AutoReset, Obj("Quit")); // set by the installer
        if (!first) { show.Set(); return 0; }
        Settings.Load(); Lang.Use(Settings.Current.Language);
        var app = New();
        app.DispatcherUnhandledException += (_, e) =>
        {
            try { Directory.CreateDirectory(Settings.Dir); File.AppendAllText(Path.Combine(Settings.Dir, "erreurs.log"), $"{DateTime.Now:s} {e.Exception}\n\n"); } catch (IOException) { }
            Shell.Current?.Toast("Une erreur est survenue : " + e.Exception.Message); e.Handled = true;
        };
        ThreadPool.RegisterWaitForSingleObject(show, (_, _) => app.Dispatcher.InvokeAsync(OpenWindow), null, -1, false);
        ThreadPool.RegisterWaitForSingleObject(quit, (_, _) => app.Dispatcher.InvokeAsync(Quit), null, -1, true);
        if (Settings.Current.Autostart) Autostart(true); // the program may have moved since
        Custom.Background.Start();
        Tray();
        Updater.Changed += () => app.Dispatcher.InvokeAsync(Announce);
        Updater.Start();
        var now = Updater.Current.ToString(); var was = Settings.Current.LastVersion;
        if (was != now) { Settings.Current.LastVersion = now; Settings.Save(); }
        if (!a.Contains("--tray")) OpenWindow();
        if (was != "" && was != now) Shell.Current?.Toast($"Helium est passé à la version {now}.");
        app.SessionEnding += (_, _) => Cleanup();
        app.Run();
        Cleanup();
        return 0;
    }

    /// <summary>The variable gives tests their own instance, next to the one the person is using.</summary>
    private static string Obj(string n) => @"Local\Helium-" + n + Environment.GetEnvironmentVariable("HELIUM_ESSAI");

    private static App New()
    {
        var app = new App { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/Helium;component/UI/Theme.xaml") });
        return app;
    }

    private static bool _relang;
    /// <summary>Everything on screen is built with its texts, so a new language means a new window, at the same place.</summary>
    public static void Relang()
    {
        Lang.Use(Settings.Current.Language);
        _tray?.Dispose(); Tray(); Custom.Overlays.Update();
        if (Shell.Current is not { } old) return;
        _relang = true;
        try { OpenWindow(new Shell { WindowStartupLocation = WindowStartupLocation.Manual, Left = old.RestoreBounds.Left, Top = old.RestoreBounds.Top, Width = old.RestoreBounds.Width, Height = old.RestoreBounds.Height, WindowState = old.WindowState }); Shell.Current.ShowAppPage(); old.Close(); }
        finally { _relang = false; }
    }

    private static void OpenWindow()
    {
        if (Shell.Current is { } s) { if (s.WindowState == WindowState.Minimized) s.WindowState = WindowState.Normal; s.Activate(); return; }
        OpenWindow(new Shell());
    }
    private static void OpenWindow(Shell w)
    {
        w.Closed += (_, _) => { if (!_quitting && !_relang && !Custom.Background.Needed && !Settings.Current.Autostart) Quit(); };
        w.Show(); w.Activate();
    }
    private static void Tray()
    {
        var res = GetResourceStream(new Uri("pack://application:,,,/Helium;component/res/helium.ico"))!;
        _tray = new() { Text = "Helium", Icon = new System.Drawing.Icon(res.Stream), Visible = true, ContextMenuStrip = new() };
        void I(string n, Action act) => _tray!.ContextMenuStrip!.Items.Add(Ui.T(n), null, (_, _) => act());
        var menu = _tray.ContextMenuStrip!;
        I("Optimiser", () => { OpenWindow(); Shell.Current!.Go(World.Optimize); });
        I("Personnaliser", () => { OpenWindow(); Shell.Current!.Go(World.Customize); });
        I("Mesurer les FPS de cette session", async () => { try { await Elevated.Call("fpsstop"); } catch (Exception) { } });
        menu.Items.Add(new System.Windows.Forms.ToolStripSeparator());
        I("Quitter", Quit);
        _tray.BalloonTipClicked += (_, _) => OpenWindow();
        _tray.MouseClick += (_, e) => { if (e.Button == System.Windows.Forms.MouseButtons.Left) OpenWindow(); };
    }
    private static Version? _told;
    /// <summary>One discreet notification per version, only when the window is closed.</summary>
    private static void Announce()
    {
        if (Shell.Current != null || Updater.Available is not { } u || u.Version == _told || _tray == null) return;
        _told = u.Version;
        _tray.ShowBalloonTip(8000, "Helium", Ui.T($"La version {u.Version} est disponible."), System.Windows.Forms.ToolTipIcon.None);
    }
    public static void Quit() { _quitting = true; Shell.Current?.Close(); Current.Shutdown(); }
    private static bool _clean;
    private static void Cleanup() { if (_clean) return; _clean = true; _tray?.Dispose(); Custom.Background.Stop(); }

    public static void Autostart(bool on)
    {
        const string run = @"Software\Microsoft\Windows\CurrentVersion\Run";
        if (on) Reg.Set(Scope.User, run, "Helium", $"\"{Environment.ProcessPath}\" --tray", RegistryValueKind.String); else Reg.Delete(Scope.User, run, "Helium");
    }

    private int Dev(string[] a) => a[0] == "--icon" ? Shots.Icon(a[1]) : Shots.All(a[1], a[2..]);
}
