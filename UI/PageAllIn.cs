using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Helium.Core;

namespace Helium.Pages;

/// <summary>One button for people who do not want to choose. What it will do is on screen before it is pressed.</summary>
internal sealed class AllInPage : Page
{
    private static AllInPage? _busy;
    /// <summary>Closing the window in the middle must not stop it.</summary>
    public static bool Running => _busy != null;
    /// <summary>The page at work if there is one: leaving it does not stop it, coming back shows where it is.</summary>
    public static AllInPage Open()
    {
        if (_busy is not { } b) return new();
        if (b.Parent is ContentControl c) c.Content = null; // may still belong to a window closed since
        return b;
    }

    private readonly StackPanel _zone = new() { Margin = new Thickness(0, 22, 0, 0) };
    public AllInPage() : base("Tout optimiser", "Un seul bouton : Helium applique tout ce qui est utile et sans risque pour presque tout le monde.")
    {
        Add(_zone, 22);
        bool first = true;
        Loaded += async (_, _) => { if (!first || _zone.Children.Count > 0) return; first = false; await Ui.Guard(Look); };
    }

    private async Task Look()
    {
        _zone.Children.Clear(); _zone.Children.Add(Ui.Text("Analyse de ton PC…", 14, "Soft"));
        var p = await AllIn.Look();
        Offer(p);
    }

    internal void Offer(AllIn.Plan p)
    {
        _zone.Children.Clear();
        if (p.Empty)
        {
            _zone.Children.Add(Ui.List(Ui.Row("Tout est déjà optimisé", "Les réglages conseillés sont actifs et il n'y a rien à nettoyer.")));
            _zone.Children.Add(Rest()); return;
        }
        var clean = p.Clean.Count > 0;
        var rows = new List<UIElement>();
        if (p.Tweaks.Count > 0)
            rows.Add(Ui.Row(p.Tweaks.Count == 1 ? "1 réglage conseillé" : $"{p.Tweaks.Count} réglages conseillés", string.Join(", ", p.Tweaks.GroupBy(t => t.Group).Select(g => $"{Ui.T(g.Key)} ({g.Count()})")) + ". Tu pourras tout annuler.", Ui.Btn("Voir la liste", () => Shell.Current?.Go(World.Optimize, "reglages"))));
        if (clean)
            rows.Add(Ui.Row(p.Bytes > 0 ? $"Nettoyage : {Cleaner.Size(p.Bytes)}" : "Nettoyage", string.Join(", ", p.Clean.Select(c => Ui.T(c.Title)).Select((c, i) => i == 0 || Lang.En ? c : char.ToLower(c[0]) + c[1..])) + ". Ces fichiers sont supprimés pour de bon, tes documents ne sont pas touchés.", Ui.Switch(true, v => { clean = v; })));
        _zone.Children.Add(Ui.List(rows));
        var go = Ui.Btn("Tout optimiser", async () =>
        {
            var plan = clean ? p : p with { Clean = [], Bytes = 0 };
            if (plan.Empty) throw new InvalidOperationException("Il n'y a rien à faire sans le nettoyage.");
            await Start(plan, t => Do.Apply(t), Cleaner.Clean);
        }, "Primary");
        go.FontSize = 17; go.Padding = new Thickness(30, 13, 30, 14); go.HorizontalAlignment = HorizontalAlignment.Left; go.Margin = new Thickness(0, 20, 0, 0);
        _zone.Children.Add(go);
        if (p.Tweaks.Any(t => t.Admin) || p.Clean.Any(c => c.Admin)) _zone.Children.Add(Ui.Text("Windows demandera une autorisation, une seule fois.", 13, "Soft", 10));
        _zone.Children.Add(Rest());
    }

    private static StackPanel Rest()
    {
        var p = new StackPanel(); p.Children.Add(Ui.Head("Ce que ce bouton ne fait pas"));
        p.Children.Add(Ui.List(Ui.Row("Ce qui dépend de toi", "Il ne coupe aucune application au démarrage, n'en désinstalle aucune, ne change pas ton DNS et n'active aucun réglage Expert.")));
        return p;
    }

    internal async Task Start(AllIn.Plan plan, Func<Tweak, Task> apply, Func<CleanItem, Task<long>> clean)
    {
        if (_busy != null) return;
        _busy = this;
        try
        {
            var n = new TextBlock { FontFamily = Ui.Num, FontSize = 44, FontWeight = FontWeights.Light };
            var what = Ui.Text("", 14, "Soft", 2);
            var left = new ColumnDefinition(); var right = new ColumnDefinition();
            var fill = new Border { CornerRadius = new CornerRadius(4) }; fill.SetResourceReference(Border.BackgroundProperty, "Accent");
            var back = new Border { CornerRadius = new CornerRadius(4), Background = Ui.Res("Line") }; Grid.SetColumnSpan(back, 2);
            var bar = new Grid { Height = 8, Margin = new Thickness(0, 16, 0, 0), ColumnDefinitions = { left, right }, Children = { back, fill } };
            _zone.Children.Clear(); _zone.Children.Add(n); _zone.Children.Add(what); _zone.Children.Add(bar);
            AllIn.Result r; var ids = new List<string>(); var before = Settings.Current.Batches.Take(9).ToList();
            // noted as it goes: what was done can be undone as a whole even if Helium is stopped halfway
            async Task Noted(Tweak t) { await apply(t); ids.Add(t.Id); Settings.Current.Batches = [new() { When = DateTime.UtcNow, Ids = ids.ToList() }, .. before]; Settings.Save(); }
            try
            {
                r = await AllIn.Run(plan, Noted, clean, (at, total, title) =>
                {
                    n.Text = Ui.T($"{at * 100 / total} %"); what.Text = Ui.T(title);
                    left.Width = new GridLength(at, GridUnitType.Star); right.Width = new GridLength(total - at, GridUnitType.Star);
                });
            }
            catch { Offer(plan); throw; }
            await Report(r);
        }
        finally { _busy = null; }
    }

    private async Task Report(AllIn.Result r)
    {
        int apps = 0; try { apps = await Task.Run(() => StartupApps.List().Count(x => x.Enabled)); } catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException) { }
        _zone.Children.Clear();
        _zone.Children.Add(new TextBlock { Text = Ui.T(r.Errors.Count == 0 ? "C'est fait" : "C'est fait, sauf une partie"), FontFamily = Ui.Num, FontSize = 26, Margin = new Thickness(0, 0, 0, 14) });
        var rows = new List<UIElement>();
        if (r.Done.Count > 0)
            rows.Add(Ui.Row(r.Done.Count == 1 ? "1 réglage appliqué" : $"{r.Done.Count} réglages appliqués", "L'historique permet aussi de les annuler plus tard, ensemble ou un par un.", Ui.Btn("Annuler ces réglages", () => Back(r.Done))));
        if (r.Freed > 0) rows.Add(Ui.Row($"{Cleaner.Size(r.Freed)} libérés", "Ce qui était en cours d'utilisation est resté en place."));
        foreach (var e in r.Errors) rows.Add(Ui.Row("Non appliqué", e));
        if (rows.Count == 0) rows.Add(Ui.Row("Rien à supprimer", "Tout était en cours d'utilisation."));
        _zone.Children.Add(Ui.List(rows));
        if (apps > 0)
        {
            _zone.Children.Add(Ui.Head("Pour aller plus loin"));
            _zone.Children.Add(Ui.List(Ui.Row(apps == 1 ? "1 application se lance avec Windows" : $"{apps} applications se lancent avec Windows", "Coupe celles dont tu ne te sers pas tous les jours. Helium ne peut pas le deviner à ta place.", Ui.Btn("Choisir", () => Shell.Current?.Go(World.Optimize, "demarrage")))));
        }
        Shell.Current?.Need(r.Restart);
    }

    private async Task Back(List<Tweak> done)
    {
        var (bad, need) = await Do.RevertAll(done);
        Shell.Current?.Need(need);
        Shell.Current?.Toast(bad == 0 ? "Les réglages sont revenus comme avant." : $"{bad} réglages n'ont pas pu être annulés, ils restent dans l'historique.");
        await Look();
    }
}
