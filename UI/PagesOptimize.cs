using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Helium.Core;

namespace Helium.Pages;

internal abstract class Page : StackPanel
{
    private readonly List<(Action on, Action off)> _live = [];
    protected Page(string title, string intro = "")
    {
        Margin = new Thickness(26, 16, 34, 60); MaxWidth = 900; HorizontalAlignment = HorizontalAlignment.Stretch;
        Children.Add(new TextBlock { Text = Ui.T(title), FontFamily = Ui.Num, FontSize = 32, FontWeight = FontWeights.Light });
        if (intro != "") { var t = Ui.Text(intro, 14.5, "Soft", 6); t.MaxWidth = 640; t.HorizontalAlignment = HorizontalAlignment.Left; Children.Add(t); }
        Loaded += (_, _) => { foreach (var l in _live) l.on(); }; Unloaded += (_, _) => { foreach (var l in _live) l.off(); };
    }
    /// <summary>Subscription held only while the page is on screen.</summary>
    protected void WhileShown(Action on, Action off) => _live.Add((on, off));
    protected T Add<T>(T e, double top = 0) where T : FrameworkElement { if (top > 0) e.Margin = new Thickness(e.Margin.Left, top, e.Margin.Right, e.Margin.Bottom); Children.Add(e); return e; }

    public static Grid TweakRow(Tweak t)
    {
        var chips = new List<UIElement>();
        if (t.Recommended) chips.Add(Ui.Chip("Conseillé", true));
        if (t.Restart == Restart.Reboot) chips.Add(Ui.Chip("Redémarrage"));
        if (t.Restart == Restart.SignOut) chips.Add(Ui.Chip("Nouvelle session"));
        if (t.Admin && !Elevated.Connected) chips.Add(Ui.Chip("Administrateur"));
        if (t.Locked) return Ui.Row(t.Title, t.Text + " C'est déjà le cas ici, sans Helium : il n'y touche pas.", null, [Ui.Chip("Déjà actif", true)]);
        Control c;
        if (t.IsChoice) c = Ui.Choice(t.Variants.Select(v => v.Label), t.Current, async i => { await Do.Apply(t, i); Shell.Current?.Need(t.Restart); });
        else c = Ui.Switch(t.IsOn, async on =>
        {
            if (on)
            {
                if (t.Warning != null && Shell.Current is { } s && !await s.Ask(t.Title, t.Warning, t.Expert ? "J'ai compris, appliquer" : "Appliquer")) throw new OperationCanceledException("Rien n'a été changé.");
                await Do.Apply(t);
            }
            else await Do.Revert(t);
            Shell.Current?.Need(t.Restart);
        });
        var row = Ui.Row(t.Title, t.Text, c, chips.ToArray());
        if (t.Warning != null)
        {
            var w = Ui.Text(t.Warning, 13, "Soft", 5); w.SetResourceReference(TextBlock.ForegroundProperty, "Accent");
            ((StackPanel)row.Children[0]).Children.Add(w);
        }
        return row;
    }
}

internal sealed class OverviewPage : Page
{
    public OverviewPage() : base("Vue d'ensemble")
    {
        var cpu = new Spectrum(); var gpu = new Spectrum(); var ram = new Spectrum();
        var (r1, v1, d1) = Meter("Processeur", cpu); var (r2, v2, d2) = Meter("Carte graphique", gpu); var (r3, v3, d3) = Meter("Mémoire", ram);
        Add(r1, 22); Add(r2, 12); Add(r3, 12);
        var fr = Ui.Culture;
        void Paint(Sample s)
        {
            cpu.Push(s.Cpu); gpu.Push(s.Gpu ?? 0); ram.Push(s.Ram);
            v1.Text = Ui.T($"{s.Cpu:0} %"); v2.Text = s.Gpu is { } g ? Ui.T($"{g:0} %") : "–"; v3.Text = Ui.T($"{s.Ram:0} %");
            d1.Text = Environment.ProcessorCount + " threads";
            d2.Text = string.Join(" · ", new[] { s.GpuTemp is { } t ? $"{t:0} °C" : null, s.VramGb is { } m ? Ui.T(m.ToString("0.0", fr) + " Go de VRAM") : null }.Where(x => x != null));
            d3.Text = Ui.T($"{s.RamUsedGb.ToString("0.0", fr)} sur {s.RamTotalGb.ToString("0", fr)} Go");
        }
        void On(Sample s) => Dispatcher.InvokeAsync(() => Paint(s));
        WhileShown(() => Monitor.Updated += On, () => Monitor.Updated -= On);

        var rec = Catalog.All.Where(t => t is { World: World.Optimize, Recommended: true } && t.Available).ToList();
        var todo = rec.Where(t => !t.IsOn).ToList();
        Add(Ui.Head("Réglages conseillés"));
        Add(Ui.List(todo.Count == 0
            ? Ui.Row("Tout est en place", $"Les {rec.Count} réglages conseillés sont actifs.")
            : Ui.Row($"{rec.Count - todo.Count} actifs sur {rec.Count}", "Sans risque, sans perte de fonction utile, annulables un par un.", Ui.Btn($"Voir les {todo.Count} restants", () => ApplyAll(todo), "Primary"))));
        if (Settings.Current.GameMode) Add(Ui.List(Ui.Row("Session de jeu", GameWatcher.Playing is { } p ? $"En cours : {Lang.Raw(p)}" : "Prête. Elle démarre avec ton prochain jeu.")), 12);
    }

    private static (Grid, TextBlock, TextBlock) Meter(string name, Spectrum s)
    {
        var g = new Grid(); g.ColumnDefinitions.Add(new() { Width = new GridLength(190) }); g.ColumnDefinitions.Add(new());
        var v = new TextBlock { Text = "–", FontFamily = Ui.Num, FontSize = 30, FontWeight = FontWeights.Light };
        var d = Ui.Text("", 12.5, "Soft");
        var p = new StackPanel { VerticalAlignment = VerticalAlignment.Center }; var top = new StackPanel { Orientation = Orientation.Horizontal };
        p.Children.Add(Ui.Text(name, 13, "Soft")); p.Children.Add(v); p.Children.Add(d);
        g.Children.Add(p); Grid.SetColumn(s, 1); s.VerticalAlignment = VerticalAlignment.Center; g.Children.Add(s);
        return (g, v, d);
    }

    private static async Task ApplyAll(List<Tweak> todo)
    {
        var sh = Shell.Current!;
        var boxes = todo.Select(t => (t, c: new CheckBox { IsChecked = true, Content = Ui.T(t.Title), Margin = new Thickness(0, 5, 0, 5), ToolTip = Ui.T(t.Text) })).ToList();
        var p = new StackPanel(); p.Children.Add(Ui.Text("Décoche ce que tu veux garder tel quel. Windows demandera une autorisation une seule fois.", 14, "Soft"));
        p.Children.Add(new Border { Height = 8 }); foreach (var b in boxes) p.Children.Add(b.c);
        if (!await sh.Ask("Appliquer les réglages conseillés", p, "Appliquer")) return;
        int ok = 0; var errors = new List<string>(); var need = Restart.None;
        // administrator ones first: a refusal at the UAC prompt then stops everything before any change
        foreach (var (t, _) in boxes.Where(b => b.c.IsChecked == true).OrderByDescending(b => b.t.Admin))
            try { await Do.Apply(t); ok++; if (t.Restart > need) need = t.Restart; }
            catch (OperationCanceledException e) { sh.Toast(e.Message); return; }
            catch (Exception e) { errors.Add($"{t.Title} : {e.Message}"); }
        sh.Go(World.Optimize, "vue");
        sh.Need(need);
        if (errors.Count > 0) sh.Toast($"{ok} appliqués, {errors.Count} en échec. {errors[0]}"); else if (ok > 0) sh.Toast(ok == 1 ? "Un réglage appliqué." : $"{ok} réglages appliqués.");
    }
}

internal sealed class TweaksPage : Page
{
    private readonly StackPanel _list = new();
    public TweaksPage(World w, bool expert) : base(
        w == World.Customize ? "Barre et menus" : expert ? "Expert" : "Réglages",
        w == World.Customize ? "La plupart des changements se voient tout de suite." : expert ? "Ces réglages échangent de la sécurité ou de la stabilité contre des gains souvent faibles. Mesure tes jeux avant et après." : "Éteindre un réglage remet la valeur que Helium avait trouvée.")
    {
        var all = Catalog.All.Where(t => t.World == w && t.Expert == expert && t.Available).ToList();
        if (!expert)
        {
            var q = new TextBox { Tag = Ui.T("Chercher un réglage"), Width = 320, HorizontalAlignment = HorizontalAlignment.Left };
            System.Windows.Automation.AutomationProperties.SetName(q, Ui.T("Chercher un réglage"));
            q.TextChanged += (_, _) => Fill(all, q.Text.Trim(), w);
            Add(q, 18);
        }
        else Add(Ui.List(Ui.Row("Point de restauration", "À créer avant de toucher à cette page. Windows en accepte un par jour.", Ui.Btn("Créer", async () => { Shell.Current!.Toast("Création en cours…"); await Elevated.Call("restorepoint"); Shell.Current!.Toast("Point de restauration créé."); }))), 20);
        Add(_list); Fill(all, "", w, expert);
    }
    private void Fill(List<Tweak> all, string q, World w, bool expert = false)
    {
        _list.Children.Clear();
        var hit = all.Where(t => q == "" || Has(Ui.T(t.Title), q) || Has(Ui.T(t.Text), q) || Has(Ui.T(t.Group), q)).ToList();
        foreach (var g in hit.GroupBy(t => t.Group))
        {
            if (expert) { var l = Ui.List(g.Select(TweakRow)); l.Margin = new Thickness(0, 14, 0, 0); _list.Children.Add(l); continue; }
            _list.Children.Add(Ui.Head(g.Key));
            var rows = g.Select(t => (UIElement)TweakRow(t)).ToList();
            if (g.Key == "Barre des tâches" && q == "") rows.Insert(0, Opacity());
            _list.Children.Add(Ui.List(rows));
        }
        if (hit.Count == 0) _list.Children.Add(Ui.Text($"Aucun réglage ne correspond à « {Lang.Raw(q)} ».", 14, "Soft", 26));
        if (w == World.Optimize && !expert && q == "")
        {
            _list.Children.Add(Ui.Head("Ce que Helium ne fera pas"));
            _list.Children.Add(Ui.List(Catalog.Myths.Select(m => Ui.Row(m.Title, m.Why))));
        }
    }
    private static bool Has(string s, string q) => Ui.Culture.CompareInfo.IndexOf(s, q, System.Globalization.CompareOptions.IgnoreCase | System.Globalization.CompareOptions.IgnoreNonSpace) >= 0;
    private static new Grid Opacity() => Ui.Row("Opacité", "Toute la barre, icônes comprises. Helium doit rester ouvert.", Ui.Slide(20, 100, Settings.Current.TaskbarOpacity, 5, v => $"{v:0} %", v => { Settings.Current.TaskbarOpacity = (int)v; Settings.Save(); Custom.Taskbar.Opacity((int)v); }), Ui.Chip("Expérimental"));
}

internal sealed class StartupPage : Page
{
    public StartupPage() : base("Démarrage", "Ce qui se lance avec Windows. Une application désactivée reste installée et s'ouvre normalement.")
    {
        var load = Add(Ui.Text("Lecture…", 14, "Soft"), 20);
        Loaded += async (_, _) =>
        {
            if (!Children.Contains(load)) return;
            var l = await Task.Run(StartupApps.List);
            Children.Remove(load);
            if (l.Count == 0) { Add(Ui.Text("Aucune application ne se lance avec Windows.", 14, "Soft"), 20); return; }
            Add(Ui.Head($"{l.Count(x => x.Enabled)} actives sur {l.Count}"));
            Add(Ui.List(l.Select(e => Ui.Row(Lang.Raw(e.Name), Lang.Raw(e.Publisher != "" ? e.Publisher : e.Path ?? ""), Ui.Switch(e.Enabled, on => StartupApps.Set(e, on)), e.Machine ? [Ui.Chip("Tous les comptes")] : []))));
        };
    }
}

internal sealed class CleanPage : Page
{
    public CleanPage() : base("Nettoyage", "Seulement des fichiers que Windows et tes applications recréent d'eux-mêmes. Ce qui est en cours d'utilisation est laissé en place.")
    {
        var boxes = new List<(CleanItem i, CheckBox c, TextBlock size, long[] bytes)>();
        var total = new TextBlock { FontFamily = Ui.Num, FontSize = 30, FontWeight = FontWeights.Light, Text = Ui.T("Calcul…"), VerticalAlignment = VerticalAlignment.Center };
        Button go = null!;
        void Sum() { var n = boxes.Where(b => b.c.IsChecked == true).Sum(b => b.bytes[0]); total.Text = Ui.T(n == 0 ? "Rien à nettoyer" : Cleaner.Size(n)); go.IsEnabled = n > 0; }
        // side by side: one huge cache must not hold back the other sizes
        async Task Measure() { await Task.WhenAll(boxes.Select(async b => { b.bytes[0] = await Cleaner.Measure(b.i); b.size.Text = Ui.T(Cleaner.Size(b.bytes[0])); })); Sum(); }
        go = Ui.Btn("Nettoyer la sélection", async () =>
        {
            var sel = boxes.Where(b => b.c.IsChecked == true && b.bytes[0] > 0).ToList();
            if (sel.Any(b => b.i.Id == "bin") && !await Shell.Current!.Ask("Vider la Corbeille ?", "Les fichiers de la Corbeille seront supprimés pour de bon. Le reste de la sélection ne contient aucun document personnel.", "Tout nettoyer")) return;
            long n = 0; foreach (var b in sel) n += await Cleaner.Clean(b.i);
            await Measure();
            Shell.Current?.Toast(n > 0 ? $"{Cleaner.Size(n)} libérés." : "Tout était en cours d'utilisation : rien n'a été supprimé.");
        }, "Primary");
        var top = new DockPanel { LastChildFill = false }; top.Children.Add(total); DockPanel.SetDock(go, Dock.Right); top.Children.Add(go); Add(top, 22);
        foreach (var i in Cleaner.Items)
        {
            var size = new TextBlock { Text = "…", FontFamily = Ui.Num, FontSize = 15, Width = 74, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
            var c = new CheckBox { IsChecked = i.Default }; System.Windows.Automation.AutomationProperties.SetName(c, Ui.T(i.Title)); c.Checked += (_, _) => Sum(); c.Unchecked += (_, _) => Sum();
            boxes.Add((i, c, size, new long[1]));
        }
        Add(Ui.List(boxes.Select(b => Ui.Row(b.i.Title, b.i.Text, Ui.Across(b.size, b.c), b.i.Admin ? [Ui.Chip("Administrateur")] : []))), 16);
        if (Directory.Exists(Path.Combine(Path.GetPathRoot(Environment.SystemDirectory)!, "Windows.old")))
            Add(Ui.List(Ui.Row("Ancienne version de Windows", "Le dossier Windows.old occupe souvent plus de 10 Go. Seul Windows sait le supprimer proprement.", Ui.Btn("Ouvrir dans Paramètres", () => Sys.Open("ms-settings:storagerecommendations")))), 14);
        go.IsEnabled = false;
        bool first = true;
        Loaded += async (_, _) => { if (!first) return; first = false; await Ui.Guard(Measure); };
    }
}

internal sealed class AppsPage : Page
{
    public AppsPage() : base("Applications", "Les applications fournies avec Windows que tu peux enlever sans rien casser. Chacune reste réinstallable depuis le Store.")
    {
        var load = Add(Ui.Text("Lecture…", 14, "Soft"), 20);
        Loaded += async (_, _) =>
        {
            if (!Children.Contains(load)) return;
            List<StoreApp> l = [];
            if (!await Ui.Guard(async () => l = await StoreApps.List())) { load.Text = Ui.T("La liste n'a pas pu être lue."); return; }
            Children.Remove(load);
            foreach (var g in l.GroupBy(a => a.Suggested).OrderByDescending(g => g.Key))
            {
                Add(Ui.Head(g.Key ? "Rarement utiles" : "Selon tes habitudes"));
                Add(Ui.List(g.Select(Row)));
            }
            if (l.Count == 0) Add(Ui.Text("Il ne reste aucune application superflue.", 14, "Soft"), 20);
        };
    }
    private static Grid Row(StoreApp a)
    {
        Grid row = null!;
        row = Ui.Row(a.Name, a.Text, Ui.Btn("Désinstaller", async () =>
        {
            if (!await Shell.Current!.Ask($"Désinstaller {a.Name} ?", "Ses données locales sont supprimées aussi. Tu peux la réinstaller depuis le Microsoft Store.", "Désinstaller")) return;
            await StoreApps.Remove(a);
            row.Children.RemoveAt(1);
            var b = Ui.Btn("Réinstaller", () => StoreApps.Reinstall(a.Family), "Quiet"); Grid.SetColumn(b, 1); row.Children.Add(b);
            Ui.RowText(row).Text = Ui.T("Désinstallée.");
        }));
        return row;
    }
}

internal sealed class NetworkPage : Page
{
    public NetworkPage() : base("Réseau", "Le serveur DNS traduit les noms de sites en adresses. Un plus rapide ouvre les pages plus vite, il ne change pas ton ping en jeu.")
    {
        var nic = Dns.Active();
        if (nic == null) { Add(Ui.Text("Aucune connexion active.", 14, "Soft"), 20); return; }
        var now = Dns.Servers(nic);
        Add(Ui.Head($"{nic.Name} : {(now.Length > 0 ? string.Join(", ", now) : "DNS inconnu")}"));
        var cells = new List<(string ip, TextBlock t)>();
        TextBlock Cell(string ip) { var t = new TextBlock { Text = "…", FontFamily = Ui.Num, FontSize = 15, Width = 74, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center }; cells.Add((ip, t)); return t; }
        async Task Use(string id) { await Elevated.Call("dns", nic.Id, id); await Task.Delay(600); Shell.Current?.Go(World.Optimize, "reseau"); Shell.Current?.Toast(id == "restore" ? "Ton DNS d'origine est revenu." : "DNS changé."); }
        var rows = new List<UIElement>();
        if (now.Length > 0 && !Dns.Providers.Any(p => p.V4.Contains(now[0]))) rows.Add(Ui.Row("DNS actuel", "Celui de ta box ou de ton opérateur.", Cell(now[0])));
        foreach (var p in Dns.Providers)
        {
            var used = now.Length > 0 && p.V4.Contains(now[0]);
            rows.Add(Ui.Row(p.Name, p.Text, Ui.Across(Cell(p.V4[0]), used ? Ui.Chip("Utilisé", true) : Ui.Btn("Utiliser", () => Use(p.Id)))));
        }
        Add(Ui.List(rows));
        if (Dns.HasBackup(nic)) Add(Ui.List(Ui.Row("Revenir à mon DNS d'origine", "Remet les adresses trouvées avant le premier changement.", Ui.Btn("Revenir", () => Use("restore")))), 14);
        bool first = true;
        Loaded += async (_, _) =>
        {
            if (!first) return; first = false;
            foreach (var (ip, t) in cells) { var ms = await Dns.Measure(ip); t.Text = ms is { } v ? $"{v:0} ms" : Ui.T("Muet"); }
        };
    }
}

internal sealed class GamePage : Page
{
    public GamePage() : base("Session de jeu", "Helium reconnaît un jeu quand il passe devant, applique ce que tu choisis ici et remet tout en place quand tu le fermes. Il ne touche jamais au jeu lui-même : aucun souci avec les anti-triche.")
    {
        var s = Settings.Current;
        Add(Ui.List(Ui.Row("Activer la session de jeu", "Helium doit rester ouvert, au besoin dans la zone de notification.", Ui.Switch(s.GameMode, v => { s.GameMode = v; Settings.Save(); }))), 22);
        var plans = PowerPlans.List(); var ids = PlanIds(plans);
        Add(Ui.Head("Pendant que tu joues"));
        Add(Ui.List(
            Ui.Row("Mode d'alimentation", $"En ce moment : {(PowerPlans.Active() is { } a && a == BoostPlan.Id ? "Puissance (Helium)" : plans.FirstOrDefault(p => p.id == PowerPlans.Active()).name ?? "inconnu")}. Puissance lève les limites du processeur, seulement en jeu et sur secteur. Il chauffe un peu plus.", Ui.Choice(PlanNames(plans), Math.Max(0, ids.IndexOf(s.GamePlan)), i => { s.GamePlan = ids[i]; Settings.Save(); })),
            Ui.Row("Rouvrir les applications après", "Relance ce que la session a fermé.", Ui.Switch(s.Reopen, v => { s.Reopen = v; Settings.Save(); }))));
        Add(Ui.Head("Applications qui passent après le jeu"));
        Add(Apps("Elle reste ouverte, mais laisse le processeur au jeu quand il est chargé. Évite Discord et les logiciels d'enregistrement.", () => s.SlowInGame, v => s.SlowInGame = v, "Application à faire passer après le jeu"));
        Add(Ui.Head("Applications à fermer"));
        Add(Apps("Elle reçoit une demande de fermeture normale, rien n'est forcé.", () => s.CloseInGame, v => s.CloseInGame = v, "Application à fermer en jeu"));

        Add(Ui.Head("Reconnus comme des jeux"));
        var seen = s.GamesSeen.Where(File.Exists).ToList();
        Add(Ui.List(seen.Count == 0
            ? [Ui.Row("Rien pour l'instant", "Chaque jeu apparaît ici après son premier lancement. Si une autre application s'y glisse, tu pourras l'exclure.")]
            : seen.Select(x =>
            {
                var name = Path.GetFileNameWithoutExtension(x);
                var on = Ui.Switch(!s.NotGames.Contains(x, StringComparer.OrdinalIgnoreCase), v => { s.NotGames = v ? s.NotGames.Where(y => !y.Equals(x, StringComparison.OrdinalIgnoreCase)).ToList() : [.. s.NotGames, x]; Settings.Save(); });
                var prof = Ui.Btn("Profil…", () => Profile(x, name, plans));
                System.Windows.Automation.AutomationProperties.SetName(on, name); System.Windows.Automation.AutomationProperties.SetName(prof, Ui.T("Profil…") + " " + name);
                return (UIElement)Ui.Row(Lang.Raw(name), Lang.Raw(x), Ui.Across(prof, on), s.Profiles.ContainsKey(x) ? [Ui.Chip("Profil à part", true)] : []);
            })));
        Add(Ui.Text("Éteins ce qui n'est pas un jeu : la session et l'overlay l'ignoreront. Un profil donne à un jeu ses propres réglages de session.", 13, "Soft", 10));
    }

    private static List<string> PlanIds(List<(Guid id, string name)> l) => [.. l.Select(p => p.id.ToString()).Prepend(BoostPlan.Choice).Prepend("")];
    private static IEnumerable<string> PlanNames(List<(Guid id, string name)> l) => l.Select(p => p.name).Prepend("Puissance (Helium)").Prepend("Ne pas changer");
    private static StackPanel Apps(string what, Func<List<string>> get, Action<List<string>> set, string title)
    {
        var host = new StackPanel();
        void Fill()
        {
            host.Children.Clear();
            var rows = get().Select(x => (UIElement)Ui.Row(Lang.Raw(Path.GetFileNameWithoutExtension(x)), Lang.Raw(x), Ui.Btn("Retirer", () => { set(get().Where(y => y != x).ToList()); Settings.Save(); Fill(); }, "Quiet"))).ToList();
            rows.Add(Ui.Row("Ajouter une application", what, Ui.Btn("Choisir…", () =>
            {
                var d = new Microsoft.Win32.OpenFileDialog { Filter = Ui.T("Applications") + "|*.exe", Title = Ui.T(title) };
                if (d.ShowDialog() == true && !get().Contains(d.FileName, StringComparer.OrdinalIgnoreCase)) { set([.. get(), d.FileName]); Settings.Save(); Fill(); }
            })));
            host.Children.Add(Ui.List(rows));
        }
        Fill(); return host;
    }

    private static async Task Profile(string path, string name, List<(Guid id, string name)> plans)
    {
        var s = Settings.Current; var had = s.Profiles.TryGetValue(path, out var old);
        var own = had; var plan = had ? old!.Plan : s.GamePlan; var close = (had ? old!.Close : s.CloseInGame).ToList();
        var ids = PlanIds(plans); var two = Hardware.Cards().Count > 1; var fast = GameGpu.IsFast(path);
        var more = new StackPanel { IsEnabled = own, Opacity = own ? 1 : .5 };
        void Fill()
        {
            more.Children.Clear();
            var rows = new List<UIElement> { Ui.Row("Mode d'alimentation", "", Ui.Choice(PlanNames(plans), Math.Max(0, ids.IndexOf(plan)), i => { plan = ids[i]; })) };
            rows.AddRange(close.Select(x => Ui.Row(Lang.Raw(Path.GetFileNameWithoutExtension(x)), Lang.Raw(x), Ui.Btn("Retirer", () => { close.Remove(x); Fill(); }, "Quiet"))));
            rows.Add(Ui.Row("Application à fermer", "", Ui.Btn("Choisir…", () =>
            {
                var d = new Microsoft.Win32.OpenFileDialog { Filter = Ui.T("Applications") + "|*.exe", Title = Ui.T("Application à fermer en jeu") };
                if (d.ShowDialog() == true && !close.Contains(d.FileName)) { close.Add(d.FileName); Fill(); }
            })));
            var l = Ui.List(rows); l.Margin = new Thickness(0, 12, 0, 0); more.Children.Add(l);
        }
        Fill();
        var p = new StackPanel { Children = { Ui.List(Ui.Row("Réglages propres à ce jeu", "Éteint, il suit les réglages communs de la page.", Ui.Switch(own, v => { own = v; more.IsEnabled = v; more.Opacity = v ? 1 : .5; }))), more } };
        if (two) { var l = Ui.List(Ui.Row("Toujours la carte graphique puissante", "Pour un PC qui en a deux. Compte au prochain lancement du jeu.", Ui.Switch(fast, v => { fast = v; }))); l.Margin = new Thickness(0, 0, 0, 12); p.Children.Insert(0, l); }
        if (!await Shell.Current!.Ask(Lang.Raw(name), p, "Enregistrer")) return;
        if (two) GameGpu.Set(path, fast);
        var all = new Dictionary<string, GameProfile>(s.Profiles); // replaced, never edited: the watcher reads it from its own thread
        if (own) all[path] = new() { Plan = plan, Close = close }; else all.Remove(path);
        s.Profiles = all; Settings.Save(); Shell.Current?.Go(World.Optimize, "jeu");
    }
}

internal sealed class HistoryPage : Page
{
    public HistoryPage(World w) : base("Historique", w == World.Optimize ? "Ce que Helium a changé côté optimisation. Annuler remet la valeur d'avant." : "Ce que Helium a changé dans l'apparence. Annuler remet la valeur d'avant.")
    {
        var h = Engine.History(w);
        var rows = h.Select(c => (UIElement)Ui.Row(c.Tweak.Title, c.When.ToString("g", Ui.Culture), Ui.Btn(Lang.En ? "Undo" : "Annuler", async () => { await Do.Revert(c.Tweak, true); Shell.Current?.Need(c.Tweak.Restart); Again(w); }))).ToList();
        void Extra(bool has, string title, Action undo) { if (has) rows.Add(Ui.Row(title, "", Ui.Btn(Lang.En ? "Undo" : "Annuler", () => { Shell.Current?.EndTrial(false); undo(); Again(w); }))); }
        if (w == World.Optimize) Extra(GameGpu.HasOrigin, "Carte graphique des jeux", GameGpu.Restore);
        if (w == World.Customize)
        {
            Extra(Custom.Themes.HasOrigin, "Thème Helium", Custom.Themes.RestoreOrigin);
            Extra(Custom.Cursors.HasOrigin, "Curseurs", Custom.Cursors.Restore);
            Extra(Custom.Sounds.HasOrigin, "Sons", Custom.Sounds.Restore);
            Extra(Custom.Fonts.HasOrigin, "Police", Custom.Fonts.Restore);
        }
        if (rows.Count == 0) { Add(Ui.Text("Aucun changement pour l'instant.", 14, "Soft"), 24); return; }
        if (h.Count > 1) Add(Ui.Btn(w == World.Optimize ? "Tout annuler" : "Annuler tous ces réglages", async () =>
        {
            if (!await Shell.Current!.Ask("Tout annuler ?", $"Les {h.Count} réglages listés reprennent leur valeur d'avant Helium.", "Tout annuler")) return;
            await Back(h.Select(c => c.Tweak));
        }), 20).HorizontalAlignment = HorizontalAlignment.Left;
        var packs = w != World.Optimize ? [] : Settings.Current.Batches.Select(b => (b, left: AllIn.Remaining(b, h))).Where(x => x.left.Count > 0).ToList();
        if (packs.Count > 0)
            Add(Ui.List(packs.Select(x => (UIElement)Ui.Row("« Tout optimiser »", $"{x.b.When.ToLocalTime().ToString("g", Ui.Culture)} (réglages encore actifs : {x.left.Count})", Ui.Btn("Annuler l'ensemble", () => Back(x.left))))), 18);
        Add(Ui.List(rows), 18);

        async Task Back(IEnumerable<Tweak> l)
        {
            var (bad, need) = await Do.RevertAll(l.ToList());
            Again(w); Shell.Current?.Need(need);
            Shell.Current?.Toast(bad == 0 ? "Tout est revenu comme avant." : $"{bad} réglages n'ont pas pu être annulés, ils restent dans la liste.");
        }
    }
    private static void Again(World w) => Shell.Current?.Go(w, w == World.Optimize ? "histo-o" : "histo-c");
}
