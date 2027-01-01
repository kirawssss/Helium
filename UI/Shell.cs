using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Shell;
using System.Windows.Threading;
using Helium.Core;
using Helium.Pages;

namespace Helium;

internal sealed record PageDef(string Id, string Name, string Glyph, Func<UIElement> Make);

/// <summary>Main window. Two separate worlds share it: each has its own pages, its own color and its own history.</summary>
internal sealed class Shell : Window
{
    public static Shell? Current;
    private static readonly Color[] Peach = [Color.FromRgb(0xFF, 0xB8, 0x92), Color.FromRgb(0xFF, 0x7D, 0x58)];
    private static readonly Color[] Rose = [Color.FromRgb(0xF7, 0xA9, 0xD3), Color.FromRgb(0xB4, 0x86, 0xF0)];

    public static readonly PageDef[] OptPages =
    [
        new("vue", "Vue d'ensemble", "\uE9D9", () => new OverviewPage()),
        new("clic", "Tout optimiser", "\uE945", AllInPage.Open),
        new("reglages", "Réglages", "\uE9E9", () => new TweaksPage(World.Optimize, false)),
        new("demarrage", "Démarrage", "\uE7E8", () => new StartupPage()),
        new("nettoyage", "Nettoyage", "\uE74D", () => new CleanPage()),
        new("applis", "Applications", "\uE71D", () => new AppsPage()),
        new("reseau", "Réseau", "\uE968", () => new NetworkPage()),
        new("analyse", "Analyse jeu", "\uEC4A", () => new AnalysePage()),
        new("jeu", "Session de jeu", "\uE7FC", () => new GamePage()),
        new("mesure", "Avant / après", "\uE9D2", () => new BenchPage()),
        new("expert", "Expert", "\uE7BA", () => new TweaksPage(World.Optimize, true)),
        new("histo-o", "Historique", "\uE81C", () => new HistoryPage(World.Optimize)),
    ];
    public static readonly PageDef[] CusPages =
    [
        new("themes", "Thèmes", "\uE790", () => new ThemesPage()),
        new("barre", "Barre et menus", "\uE90E", () => new TweaksPage(World.Customize, false)),
        new("fenetres", "Fenêtres", "\uE737", () => new WindowsPage()),
        new("zones", "Zones", "\uF0E2", () => new ZonesPage()),
        new("details", "Curseurs, sons, police", "\uE962", () => new DetailsPage()),
        new("overlay", "Overlay", "\uE7F4", () => new OverlayPage()),
        new("histo-c", "Historique", "\uE81C", () => new HistoryPage(World.Customize)),
    ];

    private readonly GradientStop _g1 = new(Peach[1], 0), _g2 = new(Peach[0], 1);
    private readonly GradientStop _amb1 = new(Color.FromArgb(70, Peach[1].R, Peach[1].G, Peach[1].B), 0), _amb2 = new(Color.FromArgb(24, Peach[1].R, Peach[1].G, Peach[1].B), .45);
    private readonly StackPanel _nav = new() { Margin = new Thickness(14, 10, 8, 14) };
    private readonly ScrollViewer _scroll = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
    private readonly Grid _body = new(), _root = new(), _modal = new() { Visibility = Visibility.Collapsed };
    private readonly Border _toast;
    private readonly TextBlock _toastText = Ui.Text("", 13.5);
    private readonly Border _reboot;
    private readonly Button _update;
    private readonly Border _trialBar;
    private readonly TranslateTransform _tube = new();
    private readonly TextBlock _tabO, _tabC;
    private readonly Border _tubeGlow;
    private readonly DispatcherTimer _toastTimer = new() { Interval = TimeSpan.FromSeconds(6) };
    private readonly Dictionary<World, string> _last = new() { [World.Optimize] = "vue", [World.Customize] = "themes" };
    public static bool Motion => SystemParameters.ClientAreaAnimation && !App.Still;

    public Shell()
    {
        Current = this;
        Title = "Helium"; Width = 1220; Height = 800; MinWidth = 940; MinHeight = 600; WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = new SolidColorBrush(Color.FromRgb(0x10, 0x0B, 0x0D)); Foreground = Ui.Res("Ink"); FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI"); FontSize = 14;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Ideal); UseLayoutRounding = true;
        WindowStyle = System.Windows.WindowStyle.None;
        WindowChrome.SetWindowChrome(this, new WindowChrome { CaptionHeight = 54, ResizeBorderThickness = new Thickness(6), GlassFrameThickness = new Thickness(0, 0, 0, 1), CornerRadius = new CornerRadius(0), UseAeroCaptionButtons = false });
        Paint(Peach);

        _root.Background = Background;
        var ambient = new RadialGradientBrush(new GradientStopCollection { _amb1, _amb2, new(Colors.Transparent, 1) }) { Center = new Point(.5, 0), GradientOrigin = new Point(.5, 0), RadiusX = .75, RadiusY = .62 };
        _root.Children.Add(new Rectangle { Fill = ambient, IsHitTestVisible = false });

        var layout = new Grid();
        layout.RowDefinitions.Add(new() { Height = new GridLength(54) }); layout.RowDefinitions.Add(new());
        _root.Children.Add(layout);

        // title bar
        var bar = new Grid();
        var logo = new Button { Style = (Style)Application.Current.Resources["Quiet"], HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(12, 0, 0, 0), Padding = new Thickness(8, 4, 12, 4), VerticalAlignment = VerticalAlignment.Center, ToolTip = Ui.T("Accueil"), Content = Ui.Across(Element(28), new TextBlock { Text = "Helium", FontFamily = Ui.Num, FontSize = 17, VerticalAlignment = VerticalAlignment.Center }) };
        logo.Click += (_, _) => Home(); bar.Children.Add(logo); WindowChrome.SetIsHitTestVisibleInChrome(logo, true);

        // the tube: gas lights the side you are on
        _tubeGlow = new Border { Width = 148, HorizontalAlignment = HorizontalAlignment.Left, CornerRadius = new CornerRadius(15), Margin = new Thickness(3), RenderTransform = _tube };
        _tubeGlow.Background = new LinearGradientBrush(new GradientStopCollection { _g1, _g2 }, 0);
        _tubeGlow.Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 26, ShadowDepth = 0, Opacity = .75, Color = Peach[1] };
        TextBlock Tab(string s, int col) { var t = new TextBlock { Text = Ui.T(s), FontFamily = Ui.Num, FontSize = 15, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }; Grid.SetColumn(t, col); return t; }
        _tabO = Tab("Optimiser", 0); _tabC = Tab("Personnaliser", 1);
        var tabs = new Grid(); tabs.ColumnDefinitions.Add(new()); tabs.ColumnDefinitions.Add(new());
        Button Hit(int col, World w, string n) { var b = new Button { Opacity = 0, Style = (Style)Application.Current.Resources["Quiet"] }; System.Windows.Automation.AutomationProperties.SetName(b, Ui.T(n)); b.Click += (_, _) => Go(w); b.GotKeyboardFocus += (_, _) => { if (Keyboard.IsKeyDown(Key.Tab)) b.Opacity = .3; }; b.LostKeyboardFocus += (_, _) => b.Opacity = 0; Grid.SetColumn(b, col); return b; }
        tabs.Children.Add(_tabO); tabs.Children.Add(_tabC); tabs.Children.Add(Hit(0, World.Optimize, "Optimiser")); tabs.Children.Add(Hit(1, World.Customize, "Personnaliser"));
        var tube = new Border { Width = 304, Height = 36, CornerRadius = new CornerRadius(18), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, BorderThickness = new Thickness(1), BorderBrush = new LinearGradientBrush(Color.FromArgb(0x66, 255, 240, 234), Color.FromArgb(0x1E, 255, 240, 234), 90), Background = new SolidColorBrush(Color.FromArgb(0x66, 6, 4, 5)), Child = new Grid { Children = { _tubeGlow, tabs } } };
        WindowChrome.SetIsHitTestVisibleInChrome(tube, true); bar.Children.Add(tube);

        var chrome = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
        void C(string g, string name, Action a) { var b = Ui.Btn(g, a, "Chrome"); b.ToolTip = Ui.T(name); System.Windows.Automation.AutomationProperties.SetName(b, Ui.T(name)); WindowChrome.SetIsHitTestVisibleInChrome(b, true); chrome.Children.Add(b); }
        C("\uE713", "Réglages de Helium", ShowAppPage);
        ((Button)chrome.Children[0]).FontSize = 15;
        C("\uE921", "Réduire", () => WindowState = WindowState.Minimized); C("\uE922", "Agrandir", () => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized); C("\uE8BB", "Fermer", Close);
        _update = Ui.Btn("", OfferUpdate, "Primary"); _update.Padding = new Thickness(12, 5, 12, 6); _update.FontSize = 12.5; _update.Margin = new Thickness(0, 0, 6, 0); _update.Visibility = Visibility.Collapsed;
        WindowChrome.SetIsHitTestVisibleInChrome(_update, true); chrome.Children.Insert(0, _update);
        void News() => Dispatcher.InvokeAsync(() => ShowUpdate(Updater.Available, Updater.Progress));
        Updater.Changed += News; Closed += (_, _) => Updater.Changed -= News; ShowUpdate(Updater.Available, Updater.Progress);
        bar.Children.Add(chrome); layout.Children.Add(bar);

        Grid.SetRow(_body, 1); layout.Children.Add(_body);

        _reboot = new Border { Visibility = Visibility.Collapsed, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 26, 22), Background = Ui.Res("Pop"), CornerRadius = new CornerRadius(12), Padding = new Thickness(16, 10, 10, 10) };
        Grid.SetRow(_reboot, 1); layout.Children.Add(_reboot);
        _trialBar = new Border { Visibility = Visibility.Collapsed, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 84), Background = Ui.Res("Pop"), BorderBrush = Ui.Res("Line"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12), Padding = new Thickness(18, 11, 11, 11) };
        Grid.SetRow(_trialBar, 1); layout.Children.Add(_trialBar);
        Closing += (_, _) => EndTrial(false);
        _toast = new Border { Visibility = Visibility.Collapsed, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(24, 0, 24, 24), Background = Ui.Res("Pop"), BorderBrush = Ui.Res("Line"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12), Padding = new Thickness(18, 12, 18, 13), MaxWidth = 640, Child = _toastText };
        System.Windows.Automation.AutomationProperties.SetLiveSetting(_toastText, System.Windows.Automation.AutomationLiveSetting.Polite);
        Grid.SetRow(_toast, 1); layout.Children.Add(_toast);
        _toastTimer.Tick += (_, _) => { _toastTimer.Stop(); _toast.Visibility = Visibility.Collapsed; };
        _root.Children.Add(_modal);
        Content = _root;
        StateChanged += (_, _) => _root.Margin = WindowState == WindowState.Maximized ? new Thickness(7) : new Thickness(0);
        Closed += (_, _) => { if (Current == this) Current = null; Show(new Grid()); };
        Home();
    }

    /// <summary>The mark: helium's tile in the periodic table.</summary>
    public static Border Element(double size)
    {
        var g = new Grid();
        g.Children.Add(new TextBlock { Text = "2", FontFamily = Ui.Num, FontSize = size * .27, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(size * .11, size * .05, 0, 0), Foreground = Ui.Res("OnAccent") });
        g.Children.Add(new TextBlock { Text = "He", FontFamily = Ui.Num, FontWeight = FontWeights.SemiBold, FontSize = size * .54, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, size * .04), Foreground = Ui.Res("OnAccent") });
        return new Border { Width = size, Height = size, CornerRadius = new CornerRadius(size * .22), Child = g, Background = new LinearGradientBrush(Peach[0], Peach[1], 60) };
    }

    /// <summary>Replaced rather than animated: WPF freezes brushes that templates share.</summary>
    private void Paint(Color[] c)
    {
        Resources["Accent"] = new SolidColorBrush(c[0]); Resources["Accent2"] = new SolidColorBrush(c[1]);
        Resources["AccentRun"] = new LinearGradientBrush(c[1], c[0], 0);
    }

    private void Light(World? w)
    {
        var c = w == World.Customize ? Rose : Peach;
        void To(Animatable t, DependencyProperty p, Color v) { if (Motion) t.BeginAnimation(p, new ColorAnimation(v, TimeSpan.FromMilliseconds(420)) { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut } }); else { t.BeginAnimation(p, null); t.SetValue(p, v); } }
        Paint(c);
        To(_g1, GradientStop.ColorProperty, c[1]); To(_g2, GradientStop.ColorProperty, c[0]);
        To(_amb1, GradientStop.ColorProperty, Color.FromArgb(w == null ? (byte)0 : (byte)70, c[1].R, c[1].G, c[1].B)); To(_amb2, GradientStop.ColorProperty, Color.FromArgb(w == null ? (byte)0 : (byte)24, c[1].R, c[1].G, c[1].B));
        ((System.Windows.Media.Effects.DropShadowEffect)_tubeGlow.Effect).Color = c[1];
        _tubeGlow.Visibility = w == null ? Visibility.Hidden : Visibility.Visible;
        var x = w == World.Customize ? 148.0 : 0;
        if (Motion) _tube.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(x, TimeSpan.FromMilliseconds(260)) { EasingFunction = new QuarticEase { EasingMode = EasingMode.EaseOut } }); else { _tube.BeginAnimation(TranslateTransform.XProperty, null); _tube.X = x; }
        _tabO.Foreground = w == World.Optimize ? Ui.Res("OnAccent") : Ui.Res("Ink"); _tabC.Foreground = w == World.Customize ? Ui.Res("OnAccent") : Ui.Res("Ink");
    }

    public void Home()
    {
        Light(null);
        Detach(); _body.ColumnDefinitions.Clear(); _body.Children.Clear();
        _body.Children.Add(new HomePage(this));
    }

    public void Go(World w, string? page = null)
    {
        Light(w);
        page ??= _last[w];
        var pages = w == World.Optimize ? OptPages : CusPages;
        _nav.Children.Clear();
        foreach (var p in pages)
        {
            var r = new RadioButton { Style = (Style)Application.Current.Resources["Nav"], Content = Ui.T(p.Name), Tag = p.Glyph, GroupName = "nav", IsChecked = p.Id == page };
            r.Checked += (_, _) => { _last[w] = p.Id; Show(p.Make()); };
            _nav.Children.Add(r);
        }
        _last[w] = page;
        Show(pages.First(p => p.Id == page).Make());
    }

    internal object Page => _scroll.Content;
    private (DispatcherTimer timer, Action back, Action? keep)? _trial;
    /// <summary>The change is already in place: it stays only if the person says so in time. Closing the window counts as a no.</summary>
    public void Trial(string name, int seconds, Action back, Action? keep = null)
    {
        EndTrial(false);
        var t = Ui.Text("", 14); t.VerticalAlignment = VerticalAlignment.Center;
        void Say() => t.Text = Ui.T($"Garder {name} ? Retour dans {seconds} s.");
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        timer.Tick += (_, _) => { if (--seconds <= 0) EndTrial(false); else Say(); };
        _trial = (timer, back, keep); Say();
        _trialBar.Child = Ui.Across(t, Ui.Btn("Revenir", () => EndTrial(false)), Ui.Btn("Garder", () => EndTrial(true), "Primary"));
        _trialBar.Visibility = Visibility.Visible; timer.Start();
    }
    public void EndTrial(bool keep)
    {
        if (_trial is not { } x) return;
        _trial = null; x.timer.Stop(); _trialBar.Visibility = Visibility.Collapsed;
        _ = Ui.Guard(() => { if (keep) x.keep?.Invoke(); else x.back(); return Task.CompletedTask; });
        if (_scroll.Content is Pages.ThemesPage) Go(World.Customize, "themes");
        if (_scroll.Content is Pages.AnalysePage && IsVisible) Go(World.Optimize, "analyse");
    }

    public void ShowAppPage() { _nav.Children.Clear(); Show(new AppPage()); }
    private void Detach() { _scroll.Content = null; }
    private void Show(UIElement page)
    {
        if (!_body.Children.Contains(_scroll))
        {
            _body.Children.Clear(); _body.ColumnDefinitions.Clear();
            _body.ColumnDefinitions.Add(new() { Width = new GridLength(232) }); _body.ColumnDefinitions.Add(new());
            _body.Children.Add(_nav); Grid.SetColumn(_scroll, 1); _body.Children.Add(_scroll);
        }
        _scroll.ScrollToTop(); _scroll.Content = page;
        if (Motion) { page.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(140))); }
    }

    public void Toast(string s) { _toastText.Text = Ui.T(s); _toast.Visibility = Visibility.Visible; _toastTimer.Stop(); _toastTimer.Start(); }

    /// <summary>Says what is left to do for a change to show, without ever restarting anything alone.</summary>
    public void Need(Restart r)
    {
        if (r == Restart.None) return;
        UIElement act = r switch
        {
            Restart.Explorer => Ui.Btn("Relancer l'Explorateur", () => { Sys.RestartExplorer(); _reboot.Visibility = Visibility.Collapsed; }, "Primary"),
            _ => Ui.Btn("Plus tard", () => { _reboot.Visibility = Visibility.Collapsed; })
        };
        var t = Ui.Text(r switch { Restart.Explorer => "Visible après un redémarrage de l'Explorateur.", Restart.SignOut => "Visible à ta prochaine ouverture de session.", _ => "Actif au prochain redémarrage du PC." }, 13.5);
        t.VerticalAlignment = VerticalAlignment.Center;
        _reboot.Child = Ui.Across(t, act); _reboot.Visibility = Visibility.Visible;
    }

    internal void ShowUpdate(Update? u, int progress)
    {
        _update.Visibility = u == null ? Visibility.Collapsed : Visibility.Visible;
        _update.Content = Ui.T(progress >= 0 ? $"Téléchargement {progress} %" : $"Version {u?.Version} disponible");
    }
    public async Task OfferUpdate()
    {
        if (Updater.Available is not { } u) return;
        var p = new StackPanel();
        p.Children.Add(Ui.Text($"Téléchargement de {Cleaner.Size(u.Size)}, puis une autorisation Windows. Helium se ferme et se rouvre tout seul, tes réglages restent.", 14, "Soft"));
        if (u.Notes != "") { p.Children.Add(Ui.Text("Nouveautés", 14, "Ink", 16, true)); p.Children.Add(Ui.Text(u.Notes, 13.5, "Soft", 4)); }
        if (await Ask($"Passer à la version {u.Version}", p, "Mettre à jour")) await Updater.Install();
    }

    public Task<bool> Ask(string title, UIElement content, string ok)
    {
        var done = new TaskCompletionSource<bool>();
        var before = Keyboard.FocusedElement;
        void End(bool v) { _modal.Visibility = Visibility.Collapsed; _modal.Children.Clear(); before?.Focus(); done.TrySetResult(v); }
        var cancel = Ui.Btn("Annuler", () => End(false)); var yes = Ui.Btn(ok, () => End(true), "Primary");
        cancel.IsCancel = true;
        var foot = Ui.Across(cancel, yes); foot.HorizontalAlignment = HorizontalAlignment.Right; foot.Margin = new Thickness(0, 22, 0, 0);
        var p = new DockPanel { LastChildFill = true };
        var h = new TextBlock { Text = Ui.T(title), FontFamily = Ui.Num, FontSize = 22, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 12) };
        DockPanel.SetDock(h, Dock.Top); DockPanel.SetDock(foot, Dock.Bottom); p.Children.Add(h); p.Children.Add(foot);
        p.Children.Add(new ScrollViewer { Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false });
        _modal.Children.Clear();
        _modal.Children.Add(new Rectangle { Fill = new SolidColorBrush(Color.FromArgb(170, 6, 4, 5)) });
        _modal.Children.Add(new Border { Child = p, Background = Ui.Res("Pop"), CornerRadius = new CornerRadius(16), Padding = new Thickness(26, 22, 26, 22), Width = 560, MaxHeight = 600, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center });
        KeyboardNavigation.SetTabNavigation(_modal, KeyboardNavigationMode.Cycle);
        _modal.Visibility = Visibility.Visible; Dispatcher.InvokeAsync(() => yes.Focus(), DispatcherPriority.Input);
        return done.Task;
    }
    public Task<bool> Ask(string title, string text, string ok) => Ask(title, Ui.Text(text, 14, "Soft"), ok);
}

internal sealed class HomePage : Grid
{
    public HomePage(Shell sh)
    {
        ColumnDefinitions.Add(new()); ColumnDefinitions.Add(new());
        Margin = new Thickness(18, 4, 18, 18);
        var o = Catalog.All.Where(t => t.World == World.Optimize && t.Recommended && t.Available).ToList();
        Children.Add(Half(sh, World.Optimize, 0, "Optimiser", "Vitesse, jeux, vie privée, nettoyage.", $"{o.Count(t => t.IsOn)} réglages conseillés actifs sur {o.Count}", Color.FromRgb(0xFF, 0x7D, 0x58), Color.FromRgb(0xFF, 0xB8, 0x92)));
        var all = Ui.Btn("Tout optimiser", () => sh.Go(World.Optimize, "clic"), "Primary");
        all.FontSize = 15.5; all.Padding = new Thickness(22, 11, 22, 12); all.HorizontalAlignment = HorizontalAlignment.Right; all.VerticalAlignment = VerticalAlignment.Bottom; all.Margin = new Thickness(0, 0, 38, 36);
        Children.Add(all);
        Children.Add(Half(sh, World.Customize, 1, "Personnaliser", "Thèmes, barre des tâches, fenêtres, overlay.", Custom.Themes.HasOrigin ? "Un thème Helium est en place" : "Windows a son apparence d'origine", Color.FromRgb(0xB4, 0x86, 0xF0), Color.FromRgb(0xF7, 0xA9, 0xD3)));
    }
    private static Button Half(Shell sh, World w, int col, string title, string text, string state, Color c1, Color c2)
    {
        var canvas = new Canvas { ClipToBounds = false, IsHitTestVisible = false };
        // a few bubbles of gas that rise slowly; still when Windows animations are off
        var rnd = new Random(col + 3);
        var orb = new Ellipse { Width = 620, Height = 620, Fill = new RadialGradientBrush(new GradientStopCollection { new(Color.FromArgb(190, c2.R, c2.G, c2.B), 0), new(Color.FromArgb(120, c1.R, c1.G, c1.B), .28), new(Color.FromArgb(36, c1.R, c1.G, c1.B), .62), new(Color.FromArgb(0, c1.R, c1.G, c1.B), 1) }) };
        var move = new TranslateTransform(); var grow = new ScaleTransform(1, 1, 310, 310);
        orb.RenderTransform = new TransformGroup { Children = { grow, move } };
        Canvas.SetLeft(orb, -20); Canvas.SetTop(orb, -210); canvas.Children.Add(orb);
        if (Shell.Motion) move.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(-14, 18, TimeSpan.FromSeconds(7 + col)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } });
        for (int i = 0; i < 9; i++)
        {
            double s = 3 + rnd.NextDouble() * 6, x = 60 + rnd.NextDouble() * 430, y = 60 + rnd.NextDouble() * 320;
            var e = new Ellipse { Width = s, Height = s, Fill = new SolidColorBrush(Color.FromArgb(190, 255, 240, 232)) }; var t = new TranslateTransform(); e.RenderTransform = t; Canvas.SetLeft(e, x); Canvas.SetTop(e, y); canvas.Children.Add(e);
            if (Shell.Motion) t.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(24, -34, TimeSpan.FromSeconds(6 + rnd.NextDouble() * 6)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } });
        }
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(38, 0, 30, 36) };
        words.Children.Add(new TextBlock { Text = Ui.T(title), FontFamily = Ui.Num, FontSize = 50, FontWeight = FontWeights.Light });
        words.Children.Add(Ui.Text(text, 16, "Ink", 6));
        words.Children.Add(Ui.Text(state, 13.5, "Soft", 14));
        var g = new Grid { Children = { canvas, words } };
        var b = new Button { Margin = new Thickness(col == 0 ? 0 : 8, 0, col == 0 ? 8 : 0, 0), Cursor = Cursors.Hand };
        System.Windows.Automation.AutomationProperties.SetName(b, Ui.T(title));
        var tpl = new ControlTemplate(typeof(Button)); var bd = new FrameworkElementFactory(typeof(Border)); bd.SetValue(Border.CornerRadiusProperty, new CornerRadius(20)); bd.SetValue(Border.BackgroundProperty, new SolidColorBrush(Color.FromArgb(0x0C, 255, 239, 232))); bd.AppendChild(new FrameworkElementFactory(typeof(ContentPresenter))); tpl.VisualTree = bd; b.Template = tpl;
        b.Content = g; g.SizeChanged += (_, e) => g.Clip = new RectangleGeometry(new Rect(e.NewSize), 20, 20);
        b.HorizontalContentAlignment = HorizontalAlignment.Stretch; b.VerticalContentAlignment = VerticalAlignment.Stretch;
        void Grow(double k) { if (!Shell.Motion) return; var a = new DoubleAnimation(k, TimeSpan.FromMilliseconds(380)) { EasingFunction = new QuarticEase { EasingMode = EasingMode.EaseOut } }; grow.BeginAnimation(ScaleTransform.ScaleXProperty, a); grow.BeginAnimation(ScaleTransform.ScaleYProperty, a); }
        b.MouseEnter += (_, _) => Grow(1.14); b.MouseLeave += (_, _) => Grow(1);
        b.Click += (_, _) => sh.Go(w);
        SetColumn(b, col);
        return b;
    }
}
