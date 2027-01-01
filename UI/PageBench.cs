using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Helium.Core;

namespace Helium.Pages;

internal sealed class BenchPage : Page
{
    private readonly StackPanel _state = new(), _results = new();
    public BenchPage() : base("Avant / après", "Mesure tes images par seconde avant et après un changement, au lieu de croire les promesses. Les mesures restent, même après un redémarrage.")
    {
        Add(_state, 22);
        Add(Ui.Head("Pour une mesure juste"));
        Add(Ui.List(
            Ui.Row("1. Choisis une scène", "Toujours la même : un test intégré au jeu, ou un endroit que tu peux refaire à l'identique. Coupe la limite d'images et la synchronisation verticale."),
            Ui.Row("2. Mesure avant, deux fois", "Lance la mesure, retourne dans le jeu. Un son marque le début, un autre la fin, une minute plus tard."),
            Ui.Row("3. Change un seul réglage, puis mesure après", "Redémarre si le réglage le demande. Là aussi, deux fois.")));
        Add(_results);
        void On() => Dispatcher.InvokeAsync(() => { State(); if (Bench.State == Bench.Step.Idle) Results(); });
        WhileShown(() => Bench.Changed += On, () => Bench.Changed -= On);
        State(); Results();
    }

    private void State()
    {
        _state.Children.Clear();
        if (Bench.State == Bench.Step.Idle)
        {
            Button B(string s, bool after) => Ui.Btn(s, async () => { await Bench.Measure(after); Results(); Shell.Current?.Toast("Mesure terminée."); }, "Primary");
            _state.Children.Add(Ui.Across(B("Mesurer avant", false), B("Mesurer après", true)));
            if (!Elevated.Connected) _state.Children.Add(Ui.Text("Windows demandera une autorisation : il réserve cette mesure aux administrateurs. Rien n'est injecté dans le jeu.", 13, "Soft", 10));
            return;
        }
        _state.Children.Add(Ui.List(Ui.Row(Bench.State == Bench.Step.Waiting ? "Retourne dans le jeu" : $"Mesure en cours : {Bench.Left} s",
            Bench.State == Bench.Step.Waiting ? "La mesure part cinq secondes après son passage au premier plan." : "Reste dans le jeu jusqu'au son de fin.", Ui.Btn("Annuler", Bench.Cancel), Ui.Chip(Bench.IsAfter ? "Après" : "Avant", true))));
    }

    private void Results()
    {
        _results.Children.Clear();
        foreach (var g in Settings.Current.Runs.GroupBy(r => r.Game, StringComparer.OrdinalIgnoreCase).OrderByDescending(g => g.Max(r => r.When)))
        {
            _results.Children.Add(Ui.Head(Lang.Raw(Path.GetFileNameWithoutExtension(g.Key))));
            var v = Bench.Compare(g);
            string title = v == null ? "Il manque l'autre mesure" : !v.Enough ? "Pas encore de verdict" : !v.Real ? "Aucune différence mesurable" : v.Percent > 0 ? $"{v.Percent:0} % d'images en plus" : $"{-v.Percent:0} % d'images en moins";
            string text = v == null ? "Mesure avant et après pour comparer." : !v.Enough ? "Il faut deux mesures de chaque côté : une seule ne dit pas si l'écart vient du réglage ou du hasard." : v.Real ? "L'écart dépasse les variations normales de la mesure." : "L'écart est trop petit ou se confond avec les variations normales. Ce changement n'apporte rien ici.";
            var rows = new List<UIElement> { Ui.Row(title, text, Ui.Btn("Effacer", () => { Settings.Current.Runs = Settings.Current.Runs.Where(r => !r.Game.Equals(g.Key, StringComparison.OrdinalIgnoreCase)).ToList(); Settings.Save(); Results(); }, "Quiet")) };
            var max = g.Max(r => r.Slices.Average());
            foreach (var side in g.GroupBy(r => r.After).OrderBy(x => x.Key)) rows.Add(Bar(side.Key ? "Après" : "Avant", side.ToList(), max));
            _results.Children.Add(Ui.List(rows));
        }
    }

    private static Grid Bar(string name, List<BenchRun> l, double max)
    {
        double fps = l.SelectMany(r => r.Slices).Average(), low = l.Average(r => r.Low);
        var fill = new Border { Height = 10, CornerRadius = new CornerRadius(5) }; fill.SetResourceReference(Border.BackgroundProperty, name == "Après" ? "Accent" : "Accent2");
        var bar = new Grid { Margin = new Thickness(0, 9, 0, 0), ColumnDefinitions = { new() { Width = new GridLength(fps, GridUnitType.Star) }, new() { Width = new GridLength(Math.Max(0, max - fps), GridUnitType.Star) } }, Children = { fill } };
        var gpu = l.Where(r => r.Gpu != null).Select(r => r.Gpu!.Value).DefaultIfEmpty(-1).Average();
        var info = Ui.Text(Ui.T($"1 % les plus basses : {low:0}") + (l.All(r => r.Hitches != null) ? " · " + Ui.T($"Saccades : {l.Average(r => r.Hitches!.Value).ToString("0.#", Ui.Culture)}") : "") + " · " + Ui.T($"Processeur {l.Average(r => r.Cpu):0} %") + (gpu >= 0 ? " · " + Ui.T($"Carte graphique {gpu:0} %") : "") + " · " + Ui.T(l.Count == 1 ? "1 mesure" : $"{l.Count} mesures"), 13, "Soft", 7);
        var n = new TextBlock { Text = $"{fps:0} FPS", FontFamily = Ui.Num, FontSize = 24, FontWeight = FontWeights.Light, HorizontalAlignment = HorizontalAlignment.Right };
        return new Grid { Margin = new Thickness(18, 13, 18, 14), Children = { new StackPanel { Children = { new Grid { Children = { Ui.Text(name, 14.5), n } }, bar, info } } } };
    }
}
