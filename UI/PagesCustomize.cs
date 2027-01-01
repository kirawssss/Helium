using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using Helium.Core;
using Helium.Custom;
using Cursors = Helium.Custom.Cursors;

namespace Helium.Pages;

internal sealed class ThemesPage : Page
{
    public ThemesPage() : base("Thèmes", "Couleurs, mode sombre et transparence de Windows en un clic.")
    {
        var s = Settings.Current;
        var tools = Ui.Across(
            Ui.Btn("Créer un thème", () => Edit(Themes.Capture(Ui.T("Mon thème")), null), "Primary"),
            Ui.Btn("Importer…", () =>
            {
                var d = new Microsoft.Win32.OpenFileDialog { Filter = Ui.T("Thème Helium") + "|*.helium" };
                if (d.ShowDialog() == true) { s.Themes = [.. s.Themes, Themes.Import(d.FileName)]; Settings.Save(); Again(); }
            }));
        if (Themes.HasOrigin) tools.Children.Add(Spaced(Ui.Btn("Revenir à mon Windows d'avant", () => { Shell.Current?.EndTrial(false); Themes.RestoreOrigin(); Again(); })));
        Add(tools, 20);

        if (s.Themes.Count > 0) { Add(Ui.Head("Les tiens")); Add(Gallery(s.Themes, true)); Add(Ui.Head("Gaz rares")); } else Add(new Border { Height = 22 });
        Add(Gallery(Themes.Builtin, false));

        Add(Ui.Head("Options"));
        Grid hours = null!;
        var from = Time(s.LightAt, v => s.LightAt = v); var to = Time(s.DarkAt, v => s.DarkAt = v);
        hours = Ui.Row("Horaires", "Clair à partir de, puis sombre à partir de.", Ui.Across(from, to)); hours.IsEnabled = s.DarkSchedule;
        Add(Ui.List(
            Ui.Row("Poser aussi un fond assorti", "Un fond généré aux couleurs du thème, sur chaque écran. Laisse éteint si une autre application gère ton fond.", Ui.Switch(s.ThemeWallpaper, v => { s.ThemeWallpaper = v; Settings.Save(); })),
            Ui.Row("Sombre le soir, clair la journée", "Helium doit rester ouvert.", Ui.Switch(s.DarkSchedule, v => { hours.IsEnabled = v; Custom.Background.SetSchedule(v); })),
            hours));
    }
    private static Button Spaced(Button b) { b.Margin = new Thickness(9, 0, 0, 0); return b; }
    private static void Again() => Shell.Current?.Go(World.Customize, "themes");
    private static TextBox Time(string v, Action<string> set)
    {
        var t = new TextBox { Text = v, Width = 72, FontFamily = Ui.Num };
        t.LostKeyboardFocus += (_, _) => { if (TimeOnly.TryParse(t.Text.Replace('h', ':'), out var x)) { t.Text = x.ToString("HH:mm"); set(t.Text); Settings.Save(); Custom.Background.Schedule(true); } else t.Text = v; };
        return t;
    }

    private UIElementHost Gallery(IReadOnlyList<Theme> l, bool mine)
    {
        var w = new UIElementHost();
        foreach (var t in l)
        {
            var card = new StackPanel { Width = 200, Margin = new Thickness(0, 0, 16, 20) };
            var b = new Button { Padding = new Thickness(0), Height = 122, HorizontalContentAlignment = HorizontalAlignment.Stretch, Content = Mini(t), ToolTip = Ui.T("Appliquer " + Themes.Label(t)) };
            System.Windows.Automation.AutomationProperties.SetName(b, Ui.T("Appliquer le thème " + Themes.Label(t)));
            b.Click += async (_, _) =>
            {
                b.IsEnabled = false; Shell.Current?.EndTrial(false);
                if (await Ui.Guard(() => { Themes.Apply(t, Settings.Current.ThemeWallpaper); return Task.CompletedTask; })) { Again(); Shell.Current?.Toast($"Thème {Themes.Label(t)} appliqué."); }
                b.IsEnabled = true;
            };
            card.Children.Add(b);
            var line = new DockPanel { Margin = new Thickness(3, 7, 0, 0) };
            var more = new Button { Style = (Style)Application.Current.Resources["Chrome"], Content = "\uE712", FontSize = 14, Width = 32, Height = 26, ToolTip = Ui.T("Essayer, modifier, exporter") };
            System.Windows.Automation.AutomationProperties.SetName(more, Ui.T("Options de " + Themes.Label(t)));
            more.Click += (_, _) => Menu(t, mine, more); DockPanel.SetDock(more, Dock.Right); line.Children.Add(more);
            line.Children.Add(new TextBlock { Text = Ui.T(Themes.Label(t)), FontSize = 14, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center });
            card.Children.Add(line); w.Children.Add(card);
        }
        return w;
    }
    private static void Menu(Theme t, bool mine, Button at)
    {
        var p = new System.Windows.Controls.Primitives.Popup { PlacementTarget = at, StaysOpen = false, AllowsTransparency = true };
        var s = new StackPanel(); void I(string n, Action a) { var b = Ui.Btn(n, () => { p.IsOpen = false; a(); }, "Quiet"); b.HorizontalContentAlignment = HorizontalAlignment.Left; s.Children.Add(b); }
        I("Essayer 15 secondes", () =>
        {
            Shell.Current!.EndTrial(false);
            var wall = Settings.Current.ThemeWallpaper; var back = Themes.Remember(wall);
            try { Themes.Apply(t, wall); } catch { back(); throw; }
            Shell.Current.Trial(Themes.Label(t), 15, back);
        });
        I(mine ? "Modifier" : "Modifier une copie", () => Edit(t, mine ? t : null));
        I("Exporter…", () => { var d = new Microsoft.Win32.SaveFileDialog { Filter = Ui.T("Thème Helium") + "|*.helium", FileName = t.Name + ".helium" }; if (d.ShowDialog() == true) { Themes.Export(t, d.FileName); Shell.Current?.Toast("Thème exporté."); } });
        if (mine) I("Supprimer", () => { Settings.Current.Themes = Settings.Current.Themes.Where(x => x != t).ToList(); Settings.Save(); Again(); });
        p.Child = new Border { Child = s, Background = Ui.Res("Pop"), BorderBrush = Ui.Res("Line"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), Padding = new Thickness(5), MinWidth = 170 };
        p.IsOpen = true;
    }

    /// <summary>A tiny desktop: wallpaper, one window, the taskbar, in the colors of the theme.</summary>
    private static UIElement Mini(Theme t)
    {
        Brush B(Color c) => new SolidColorBrush(c);
        var accent = Hue.Parse(t.Accent);
        Color app = t.DarkApps ? Color.FromRgb(38, 34, 36) : Color.FromRgb(250, 248, 246), ink = t.DarkApps ? Color.FromRgb(140, 130, 132) : Color.FromRgb(165, 158, 156);
        var bar = t.AccentOnBar ? Hue.Mix(accent, Colors.Black, .3) : t.DarkSystem ? Color.FromRgb(26, 23, 25) : Color.FromRgb(240, 237, 235);
        var c = new Canvas { Width = 200, Height = 122, Clip = new RectangleGeometry(new Rect(0, 0, 200, 122), 9, 9) };
        void R(double x, double y, double w, double h, Brush f, double r = 2, double o = 1) { var e = new Rectangle { Width = w, Height = h, Fill = f, RadiusX = r, RadiusY = r, Opacity = o }; Canvas.SetLeft(e, x); Canvas.SetTop(e, y); c.Children.Add(e); }
        c.Children.Add(new Image { Source = Themes.Preview(t, 200, 122), Width = 200, Height = 122 });
        R(26, 22, 112, 70, B(app), 5); if (t.AccentOnTitles) R(26, 22, 112, 10, B(accent), 4);
        R(35, 40, 52, 4, B(ink)); R(35, 50, 80, 4, B(ink), 2, .6); R(35, 60, 66, 4, B(ink), 2, .6); R(35, 74, 30, 10, B(accent), 3);
        R(0, 109, 200, 13, B(bar), 0, t.Transparency ? .82 : 1);
        for (int i = 0; i < 5; i++) R(76 + i * 10, 112.5, 6, 6, B(i == 1 ? accent : ink), 1.5);
        return c;
    }

    private static async void Edit(Theme from, Theme? replace)
    {
        var t = new Theme { Name = replace != null ? from.Name : from.Name == Ui.T("Mon thème") ? from.Name : Ui.T(Themes.Label(from)) + (Lang.En ? " copy" : " bis"), Accent = from.Accent, DarkApps = from.DarkApps, DarkSystem = from.DarkSystem, Transparency = from.Transparency, AccentOnBar = from.AccentOnBar, AccentOnTitles = from.AccentOnTitles, Glow = [.. from.Glow] };
        var view = new ContentControl { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 14) };
        void P() => view.Content = Mini(t); P();
        var name = new TextBox { Text = t.Name, Width = 190, MaxLength = 40 }; name.TextChanged += (_, _) => t.Name = name.Text;
        Grid S(string n, bool v, Action<bool> a) => Ui.Row(n, "", Ui.Switch(v, x => { a(x); P(); }));
        var p = new StackPanel { Children = { view, Ui.List(
            Ui.Row("Nom", "", name),
            Ui.Row("Couleur d'accent", "", Ui.ColorField(t.Accent, h => { t.Accent = h; t.Glow = Themes.GlowFor(h, t.DarkSystem); P(); })),
            S("Applications sombres", t.DarkApps, v => t.DarkApps = v),
            S("Barre et menus sombres", t.DarkSystem, v => { t.DarkSystem = v; t.Glow = Themes.GlowFor(t.Accent, v); }),
            S("Transparence", t.Transparency, v => t.Transparency = v),
            S("Accent sur la barre des tâches", t.AccentOnBar, v => t.AccentOnBar = v),
            S("Accent sur les barres de titre", t.AccentOnTitles, v => t.AccentOnTitles = v)) } };
        if (!await Shell.Current!.Ask(replace != null ? "Modifier le thème" : "Nouveau thème", p, "Enregistrer")) return;
        if (string.IsNullOrWhiteSpace(t.Name)) t.Name = Ui.T("Sans nom");
        var l = Settings.Current.Themes.ToList(); var i = replace == null ? -1 : l.IndexOf(replace);
        if (i >= 0) l[i] = t; else l.Add(t);
        Settings.Current.Themes = l; Settings.Save(); Again();
    }
}
internal sealed class UIElementHost : WrapPanel;

internal sealed class WindowsPage : Page
{
    public WindowsPage() : base("Fenêtres", "Contours, coins et matière des fenêtres, appliqués en direct. Tout redevient normal quand tu coupes l'option ou fermes Helium.")
    {
        var s = Settings.Current.Windows;
        void Save() { Settings.Save(); WindowStyler.Update(); }
        StackPanel opts = new() { IsEnabled = s.Enabled, Opacity = s.Enabled ? 1 : .5 };
        Add(Ui.List(Ui.Row("Habiller les fenêtres", "Helium doit rester ouvert.", Ui.Switch(s.Enabled, v => { s.Enabled = v; opts.IsEnabled = v; opts.Opacity = v ? 1 : .5; Save(); }))), 22);
        int[] backs = [0, 2, 3, 4];
        opts.Children.Add(Ui.Head("Contour"));
        opts.Children.Add(Ui.List(
            Ui.Row("Style", "", Ui.Choice(["Celui de Windows", "Aucun", "Couleurs au choix"], s.Border, i => { s.Border = i; Save(); })),
            Ui.Row("Fenêtre active", "", Ui.ColorField(s.Active, h => { s.Active = h; Save(); })),
            Ui.Row("Autres fenêtres", "", Ui.ColorField(s.Inactive, h => { s.Inactive = h; Save(); }))));
        opts.Children.Add(Ui.Head("Forme et matière"));
        opts.Children.Add(Ui.List(
            Ui.Row("Coins", "", Ui.Choice(["Ceux de Windows", "Carrés", "Ronds", "Légèrement ronds"], s.Corner, i => { s.Corner = i; Save(); })),
            Ui.Row("Barre de titre", "Visible sur les applications qui utilisent la barre de titre de Windows.", Ui.Choice(["Celle de Windows", "Mica", "Acrylique", "Mica teinté"], Math.Max(0, Array.IndexOf(backs, s.Backdrop)), i => { s.Backdrop = backs[i]; Save(); }))));
        Add(opts);
    }
}

internal sealed class ZonesPage : Page
{
    public ZonesPage() : base("Zones", "Range tes fenêtres : maintiens Maj en déplaçant une fenêtre et lâche-la dans une zone. Ou utilise Ctrl + Alt + un chiffre du pavé numérique.")
    {
        var s = Settings.Current;
        var note = Ui.Text("", 13, "Soft", 10);
        void Say() => note.Text = Ui.T(s.Zones && Zones.RefusedKeys > 0 ? $"{Zones.RefusedKeys} raccourcis clavier sont déjà pris par une autre application. Le glisser avec Maj fonctionne." : "");
        Add(Ui.List(
            Ui.Row("Activer les zones", "Helium doit rester ouvert.", Ui.Switch(s.Zones, v => { s.Zones = v; Settings.Save(); Zones.Update(); Say(); })),
            Ui.Row("Espace entre les fenêtres", "", Ui.Slide(0, 40, s.ZoneGap, 2, v => $"{v:0} px", v => { s.ZoneGap = (int)v; Settings.Save(); }))), 22);
        Add(note); Say();
        int n = 0;
        foreach (var sc in System.Windows.Forms.Screen.AllScreens.OrderByDescending(x => x.Primary))
        {
            n++;
            var b = sc.Bounds; var tall = b.Height > b.Width;
            Add(Ui.Head($"Écran {n} : {b.Width} × {b.Height}{(sc.Primary ? ", principal" : "")}"));
            var wrap = new WrapPanel();
            var cur = Zones.For(new Native.MONITORINFOEX { szDevice = sc.DeviceName, rcMonitor = new() { Right = b.Width, Bottom = b.Height } });
            foreach (var l in Zones.Layouts)
            {
                var r = new RadioButton { GroupName = "z" + n, IsChecked = l.Id == cur.Id, Style = Tile(), Margin = new Thickness(0, 0, 12, 12), Content = Draw(l, tall) };
                System.Windows.Automation.AutomationProperties.SetName(r, Ui.T(l.Name));
                r.Checked += (_, _) => { s.ZoneLayouts = new(s.ZoneLayouts) { [sc.DeviceName] = l.Id }; Settings.Save(); };
                wrap.Children.Add(r);
            }
            Add(wrap);
        }
    }
    private static Style Tile()
    {
        var st = new Style(typeof(RadioButton)); var tp = new ControlTemplate(typeof(RadioButton));
        var b = new FrameworkElementFactory(typeof(Border), "b"); b.SetValue(Border.CornerRadiusProperty, new CornerRadius(11)); b.SetValue(Border.PaddingProperty, new Thickness(12)); b.SetValue(Border.BackgroundProperty, Ui.Res("Panel")); b.SetValue(Border.BorderThicknessProperty, new Thickness(1.5)); b.SetValue(Border.BorderBrushProperty, Brushes.Transparent);
        b.AppendChild(new FrameworkElementFactory(typeof(ContentPresenter))); tp.VisualTree = b;
        var over = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true }; over.Setters.Add(new Setter(Border.BackgroundProperty, Ui.Res("PanelHi"), "b")); tp.Triggers.Add(over);
        var on = new Trigger { Property = System.Windows.Controls.Primitives.ToggleButton.IsCheckedProperty, Value = true }; on.Setters.Add(new Setter(Border.BorderBrushProperty, new DynamicResourceExtension("Accent"), "b")); tp.Triggers.Add(on);
        st.Setters.Add(new Setter(Control.TemplateProperty, tp)); st.Setters.Add(new Setter(FrameworkElement.CursorProperty, System.Windows.Input.Cursors.Hand)); st.Setters.Add(new Setter(FrameworkElement.FocusVisualStyleProperty, Application.Current.Resources["FocusRing"]));
        return st;
    }
    private static StackPanel Draw(Zones.Layout l, bool tall)
    {
        double w = tall ? 56 : 128, h = tall ? 98 : 72;
        var c = new Canvas { Width = w, Height = h };
        int i = 0;
        foreach (var a in l.Areas)
        {
            i++;
            var g = new Grid { Width = a.Width * w - 3, Height = a.Height * h - 3 };
            var r = new Rectangle { RadiusX = 3, RadiusY = 3, Opacity = .55 }; r.SetResourceReference(Shape.FillProperty, "Accent2"); g.Children.Add(r);
            g.Children.Add(new TextBlock { Text = i.ToString(), Foreground = Ui.Res("Ink"), FontFamily = Ui.Num, FontSize = 12, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
            Canvas.SetLeft(g, a.X * w + 1.5); Canvas.SetTop(g, a.Y * h + 1.5); c.Children.Add(g);
        }
        return new StackPanel { Width = 130, Children = { c, new TextBlock { Text = Ui.T(l.Name), FontSize = 12.5, Foreground = Ui.Res("Ink"), Margin = new Thickness(0, 9, 0, 0), HorizontalAlignment = HorizontalAlignment.Center } } };
    }
}

internal sealed class DetailsPage : Page
{
    public DetailsPage() : base("Curseurs, sons, police")
    {
        void Again() => Shell.Current?.Go(World.Customize, "details");
        var cur = Cursors.Schemes(); var names = cur.Select(c => c.name).ToList();
        Add(Ui.Head("Curseurs"));
        var rows = new List<UIElement>
        {
            Ui.Row("Jeu de curseurs", names.Contains(Cursors.Current) ? "" : "Tes curseurs actuels ne correspondent à aucun jeu connu.", Ui.Choice(names, names.IndexOf(Cursors.Current), i => Cursors.Apply(cur[i].name, cur[i].files))),
            Ui.Row("Importer un dossier", "Un dossier de fichiers .cur ou .ani. Helium reconnaît les rôles d'après leurs noms.", Ui.Btn("Choisir…", () =>
            {
                var d = new Microsoft.Win32.OpenFolderDialog { Title = Ui.T("Dossier de curseurs") };
                if (d.ShowDialog() != true) return;
                var n = Cursors.Import(d.FolderName); Cursors.Apply(n, Cursors.Match(System.IO.Path.Combine(Cursors.Dir, n))); Again(); Shell.Current?.Toast($"Curseurs « {n} » appliqués.");
            }))
        };
        if (Cursors.HasOrigin) rows.Add(Ui.Row("Revenir à mes curseurs d'avant", "", Ui.Btn("Revenir", () => { Cursors.Restore(); Again(); })));
        Add(Ui.List(rows));

        var snd = Sounds.List(); Add(Ui.Head("Sons"));
        rows = [Ui.Row("Sons de Windows", "Notifications, erreurs, branchement d'un appareil.", Ui.Choice(snd.Select(x => x.name), snd.FindIndex(x => x.id == Sounds.Current), i => Sounds.Apply(snd[i].id)))];
        if (Sounds.HasOrigin) rows.Add(Ui.Row("Revenir à mes sons d'avant", "", Ui.Btn("Revenir", () => { Sounds.Restore(); Again(); })));
        Add(Ui.List(rows));

        Add(Ui.Head("Police"));
        var fonts = System.Windows.Media.Fonts.SystemFontFamilies.Select(f => f.Source).Where(f => f.Length < 32).Order().ToList();
        string now; try { now = Custom.Fonts.Current; } catch (InvalidOperationException) { now = ""; }
        rows = [Ui.Row("Police des icônes et des fenêtres classiques", "Noms des icônes du bureau, menus et barres de titre classiques. Les pages modernes de Windows gardent la leur.", Ui.Choice(fonts, fonts.IndexOf(now), i => Custom.Fonts.Apply(fonts[i])))];
        if (Custom.Fonts.HasOrigin) rows.Add(Ui.Row("Revenir à ma police d'avant", "", Ui.Btn("Revenir", () => { Custom.Fonts.Restore(); Again(); })));
        Add(Ui.List(rows));
    }
}

internal sealed class OverlayPage : Page
{
    public OverlayPage() : base("Overlay", "Les mesures de ton PC par-dessus le jeu ou sur le bureau. Rien n'est injecté dans le jeu ; il doit être en fenêtre ou en plein écran sans bordure.")
    {
        Section("En jeu", Settings.Current.GameOverlay, true);
        Section("Sur le bureau", Settings.Current.DeskOverlay, false);
        Add(Ui.Text("La température du processeur n'est pas proposée : la lire demande un pilote noyau que plusieurs anti-triche bloquent.", 13, "Soft", 20));
    }
    private void Section(string title, OverlayConfig c, bool game)
    {
        Add(Ui.Head(title));
        var prev = new ContentControl { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var stage = new Border { CornerRadius = new CornerRadius(14), MinHeight = 190, Padding = new Thickness(18), Margin = new Thickness(0, 0, 0, 12), Child = prev, Background = new LinearGradientBrush(Color.FromRgb(0x4A, 0x5B, 0x66), Color.FromRgb(0x8C, 0x6F, 0x62), 35) };
        void P() { var r = new Readout(c); r.Show(new Sample(38, 52, 16.6, 32, 91, 64, 5.8), "144|112"); prev.Content = r; }
        void Save() { Settings.Save(); P(); Overlays.Update(); }
        P();
        CheckBox K(string n, bool v, Action<bool> a) { var k = new CheckBox { Content = Ui.T(n), IsChecked = v, Margin = new Thickness(0, 5, 24, 5), MinWidth = 150 }; RoutedEventHandler f = (_, _) => { a(k.IsChecked == true); Save(); }; k.Checked += f; k.Unchecked += f; return k; }
        var items = new WrapPanel { Margin = new Thickness(18, 10, 18, 10) };
        if (game) { items.Children.Add(K("Images par seconde", c.Fps, v => c.Fps = v)); items.Children.Add(K("1 % les plus basses", c.Low, v => c.Low = v)); }
        foreach (var k in new[] { K("Carte graphique", c.Gpu, v => c.Gpu = v), K("Température GPU", c.GpuTemp, v => c.GpuTemp = v), K("Mémoire vidéo", c.Vram, v => c.Vram = v), K("Processeur", c.Cpu, v => c.Cpu = v), K("Mémoire", c.Ram, v => c.Ram = v), K("Heure", c.Clock, v => c.Clock = v) }) items.Children.Add(k);
        var rows = new List<UIElement> { Ui.Row(game ? "Afficher en jeu" : "Afficher sur le bureau", "Helium doit rester ouvert.", Ui.Switch(c.Enabled, v => { c.Enabled = v; Save(); })) };
        if (game) rows.Add(Ui.Row("Mesure des images par seconde", "Windows la réserve aux administrateurs : l'autorisation est à donner une fois à chaque lancement de Helium.", Elevated.Connected ? Ui.Chip("Autorisée", true) : Ui.Btn("Autoriser", async () => { await Elevated.Call("fpsstop"); Shell.Current?.Go(World.Customize, "overlay"); })));
        rows.Add(items);
        rows.Add(Ui.Row("Position", "", Ui.Choice(["En haut à gauche", "En haut à droite", "En bas à gauche", "En bas à droite"], c.Corner, i => { c.Corner = i; Save(); })));
        if (!game) { var sc = System.Windows.Forms.Screen.AllScreens; if (sc.Length > 1) rows.Add(Ui.Row("Écran", "", Ui.Choice(sc.Select((x, i) => $"{x.Bounds.Width} × {x.Bounds.Height}{(x.Primary ? ", principal" : "")}"), Math.Clamp(c.Screen, 0, sc.Length - 1), i => { c.Screen = i; Save(); }))); }
        rows.Add(Ui.Row("Disposition", "", Ui.Choice(["En colonne", "En ligne"], c.Column ? 0 : 1, i => { c.Column = i == 0; Save(); })));
        rows.Add(Ui.Row("Couleur", "", Ui.ColorField(c.Color, h => { c.Color = h; Save(); })));
        rows.Add(Ui.Row("Taille", "", Ui.Slide(.7, 2, c.Scale, .1, v => $"{v * 100:0} %", v => { c.Scale = v; Save(); })));
        rows.Add(Ui.Row("Fond", "", Ui.Slide(0, 1, c.Background, .05, v => $"{v * 100:0} %", v => { c.Background = v; Save(); })));
        Add(stage); Add(Ui.List(rows));
    }
}

internal sealed class AppPage : Page
{
    public AppPage() : base("Réglages de Helium")
    {
        var s = Settings.Current;
        int lang = s.Language == "fr" ? 1 : s.Language == "en" ? 2 : 0;
        Add(Ui.List(
            Ui.Row("Langue", "", Ui.Choice(["Celle de Windows", "Français", "English"], lang, i => { s.Language = i == 1 ? "fr" : i == 2 ? "en" : ""; Settings.Save(); Dispatcher.InvokeAsync(App.Relang); })),
            Ui.Row("Démarrer avec Windows", "Discrètement, dans la zone de notification.", Ui.Switch(s.Autostart, v => { App.Autostart(v); s.Autostart = v; Settings.Save(); })),
            Ui.Row("Quitter Helium", "Fermer la fenêtre le laisse dans la zone de notification tant qu'une fonction en a besoin.", Ui.Btn("Quitter", () => App.Quit()))), 22);
        Add(Ui.Head("Mises à jour"));
        Grid row = null!;
        row = Ui.Row($"Version {Updater.Current}", Updater.Available is { } u ? $"La version {u.Version} est disponible." : "Helium cherche une nouvelle version toutes les six heures.", Ui.Btn(Updater.Available != null ? "Mettre à jour" : "Vérifier", async () =>
        {
            if (Updater.Available != null) { await Shell.Current!.OfferUpdate(); return; }
            Update? found;
            try { found = await Updater.Check(); } catch (Exception e) when (e is System.Net.Http.HttpRequestException or OperationCanceledException) { throw new InvalidOperationException("GitHub ne répond pas. Vérifie ta connexion et réessaie."); }
            if (found != null) await Shell.Current!.OfferUpdate(); else Ui.RowText(row).Text = Ui.T("Helium est à jour.");
        }));
        Add(Ui.List(row, Ui.Row("Chercher automatiquement", "Helium interroge GitHub sans rien envoyer sur toi. Rien ne s'installe sans ton accord.", Ui.Switch(s.AutoUpdate, v => { s.AutoUpdate = v; Settings.Save(); }))));
    }
}
