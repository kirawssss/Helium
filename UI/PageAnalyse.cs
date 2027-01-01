using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Helium.Core;

namespace Helium.Pages;

/// <summary>Looks for what really holds games back on this PC, and says so when there is nothing.</summary>
internal sealed class AnalysePage : Page
{
    private readonly StackPanel _zone = new();
    public AnalysePage() : base("Analyse jeu", "Ce qui bride vraiment les jeux sur ce PC, et comment le corriger. Si tout est bien réglé, Helium le dit.")
    {
        Add(_zone, 22);
        bool first = true;
        Loaded += async (_, _) => { if (!first) return; first = false; await Ui.Guard(Look); };
    }

    private async Task Look()
    {
        _zone.Children.Clear(); _zone.Children.Add(Ui.Text("Analyse de ton PC…", 14, "Soft"));
        var s = Settings.Current; var games = s.GamesSeen.Where(x => File.Exists(x) && !s.NotGames.Contains(x, StringComparer.OrdinalIgnoreCase)).ToList();
        var screens = Hardware.Screens();
        var busy = Hardware.Busy();
        var (ram, cards, slow, plan) = await Task.Run(() => (Hardware.Memory(), Hardware.Cards(), games.Where(g => Hardware.Spins(g) == true).ToList(), PowerPlans.Active()));
        Show(screens, ram, cards, games, slow, plan is { } p ? BoostPlan.Limits(p) : default, BoostPlan.OnBattery, await busy);
    }

    internal void Show(List<ScreenRate> screens, List<MemoryStick> ram, List<string> cards, List<string> games, List<string> slow, (bool max, bool turbo, bool cap) cpu, bool battery, List<(string path, double percent)> busy)
    {
        var s = Settings.Current; var fix = new List<UIElement>(); var ok = new List<UIElement>();
        void Good(string title, string text) => ok.Add(Ui.Row(title, text));

        for (int i = 0; i < screens.Count; i++)
        {
            var x = screens[i]; var name = screens.Count == 1 ? "Écran" : $"Écran {i + 1}";
            if (x.Best > x.Now + 1) fix.Add(Ui.Row($"{Ui.T(name)} réglé à {x.Now} Hz au lieu de {x.Best}", "Passer plus haut rend l'image plus fluide et réduit le délai à l'écran. C'est souvent le plus gros gain possible.", Ui.Btn($"Passer à {x.Best} Hz", () => Faster(x), "Primary")));
            else Good($"{Ui.T(name)} à {x.Now} Hz", "C'est sa fréquence la plus haute dans cette définition.");
        }

        if (battery) fix.Add(Ui.Row("PC sur batterie", "Le processeur et la carte graphique sont bridés sans le chargeur. Branche-le pour jouer."));
        if (cpu.max || cpu.turbo || cpu.cap) fix.Add(Ui.Row("Processeur bridé par le mode d'alimentation", cpu.turbo ? "L'accélération automatique du processeur est coupée. Le mode Puissance la rend pendant tes jeux." : "Il n'a pas le droit d'atteindre sa vitesse maximale. Le mode Puissance lève cette limite pendant tes jeux.", s is { GameMode: true, GamePlan: BoostPlan.Choice } ? Ui.Chip("Déjà corrigé en jeu", true) : Ui.Btn("Corriger en jeu", () => { s.GamePlan = BoostPlan.Choice; s.GameMode = true; Settings.Save(); Shell.Current?.Toast("Mode Puissance activé pour tes prochains jeux."); return Look(); })));
        else Good("Processeur libre", "Le mode d'alimentation ne limite ni sa vitesse, ni son accélération.");

        if (cards.Count > 1)
        {
            var left = games.Where(g => !GameGpu.IsFast(g)).ToList();
            if (left.Count > 0) fix.Add(Ui.Row("Deux cartes graphiques", $"{string.Join(", ", left.Take(4).Select(g => Path.GetFileNameWithoutExtension(g)))} : rien ne garantit la plus puissante. Le choix compte au prochain lancement du jeu.", Ui.Btn("Choisir la puissante", () => { foreach (var g in left) GameGpu.Set(g, true); Shell.Current?.Toast("Ce sera la carte puissante au prochain lancement."); return Look(); })));
            else if (games.Count > 0) Good("Carte graphique", "Tes jeux demandent tous la plus puissante.");
        }

        if (ram.Count > 0)
        {
            int now = ram.Min(r => r.Running), sold = ram.Min(r => Math.Max(r.Speed, Hardware.Sold(r.Part)));
            if (now > 0 && now < sold * .96) fix.Add(Ui.Row($"Mémoire à {now} au lieu de {sold} MT/s", "Active le profil EXPO ou XMP dans le BIOS, sous le nom de ta mémoire. Gain surtout visible quand le processeur limite. Si le PC devient instable, remets le réglage d'avant."));
            else if (now > 0) Good($"Mémoire à {now} MT/s", "Windows et la référence des barrettes n'annoncent pas mieux.");
            if (ram.Count == 1) fix.Add(Ui.Row("Une seule barrette de mémoire", "Deux barrettes identiques doublent le débit, et beaucoup de jeux y gagnent nettement."));
        }

        if (slow.Count > 0) fix.Add(Ui.Row("Jeux sur un disque dur", $"{string.Join(", ", slow.Take(4).Select(g => Path.GetFileNameWithoutExtension(g)))} : un SSD raccourcit les chargements et évite des saccades. Steam et les autres savent déplacer un jeu."));
        else if (games.Count > 0) Good("Jeux sur SSD", "Aucun jeu reconnu n'est sur un disque dur.");

        var heavy = busy.Where(b => b.percent >= 4 && !games.Contains(b.path, StringComparer.OrdinalIgnoreCase) && !GameWatcher.LooksLikeGame(b.path, false)).Take(3).ToList();
        foreach (var (path, percent) in heavy)
            fix.Add(Ui.Row($"En fond, {Lang.Raw(Path.GetFileNameWithoutExtension(path))} utilise {percent:0} % du processeur", "En ce moment même. Helium peut le faire passer après le jeu quand le processeur est chargé.", s.GameMode && s.SlowInGame.Contains(path, StringComparer.OrdinalIgnoreCase) ? Ui.Chip("Passe après le jeu", true)
                : Ui.Btn("Passer après le jeu", () => { if (!s.SlowInGame.Contains(path, StringComparer.OrdinalIgnoreCase)) s.SlowInGame = [.. s.SlowInGame, path]; s.GameMode = true; Settings.Save(); Shell.Current?.Toast("Ce sera fait à ton prochain jeu."); return Look(); })));
        if (heavy.Count == 0) Good("Rien ne travaille dans ton dos", "Aucune application n'occupe le processeur en ce moment.");

        _zone.Children.Clear();
        if (fix.Count == 0) _zone.Children.Add(Ui.List(Ui.Row("Ton PC n'est pas bridé", "Helium n'a rien trouvé qui retienne tes jeux. Les gains qui restent sont dans les réglages graphiques de chaque jeu.")));
        else { _zone.Children.Add(Ui.Head("À corriger")); _zone.Children.Add(Ui.List(fix)); }
        if (ok.Count > 0) { _zone.Children.Add(Ui.Head("Déjà bien")); _zone.Children.Add(Ui.List(ok)); }
        _zone.Children.Add(Ui.Head("À régler dans tes jeux"));
        _zone.Children.Add(Ui.List(
            Ui.Row("NVIDIA Reflex ou AMD Anti-Lag 2", "Le vrai remède contre le délai entre ta touche et l'écran : active-le dans chaque jeu qui le propose."),
            Ui.Row("G-SYNC ou FreeSync", "Active-le, puis limite les images par seconde un peu sous la fréquence de l'écran : pas de déchirure, peu de délai."),
            Ui.Row("Clavier et souris", "Aucun réglage de Windows n'accélère de façon prouvée le premier appui sur une touche. Un port USB direct et un clavier à 1000 Hz comptent davantage.")));
        var again = Ui.Btn("Refaire l'analyse", Look); again.HorizontalAlignment = HorizontalAlignment.Left; again.Margin = new Thickness(0, 20, 0, 0); _zone.Children.Add(again);
    }

    private static void Faster(ScreenRate x)
    {
        Shell.Current!.EndTrial(false);
        Hardware.SetRate(x.Device, x.Best, false);
        Shell.Current.Trial($"{x.Best} Hz", 15, () => Hardware.SavedRate(x.Device), () => Hardware.SetRate(x.Device, x.Best, true));
    }
}
