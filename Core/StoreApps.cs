using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Windows.Management.Deployment;

namespace Helium.Core;

public sealed record StoreApp(string Name, string Text, bool Suggested, string FullName, string Family);

/// <summary>Preinstalled applications that can go safely. Anything Windows or games rely on is not in the list.</summary>
public static class StoreApps
{
    private static readonly (string id, string name, string text, bool sug)[] Known =
    [
        ("Microsoft.BingNews", "Actualités", "Articles de MSN.", true),
        ("Microsoft.BingWeather", "Météo", "Application Météo de MSN.", true),
        ("Microsoft.BingSearch", "Recherche Bing", "Résultats web dans la recherche Windows.", true),
        ("Microsoft.MicrosoftSolitaireCollection", "Solitaire Collection", "Jeux de cartes avec publicités.", true),
        ("Microsoft.WindowsFeedbackHub", "Hub de commentaires", "Envoi d'avis à Microsoft.", true),
        ("Microsoft.GetHelp", "Obtenir de l'aide", "Assistance en ligne de Microsoft.", true),
        ("Microsoft.Getstarted", "Conseils", "Visite guidée de Windows.", true),
        ("Microsoft.MicrosoftOfficeHub", "Microsoft 365 Copilot", "Portail vers Office en ligne. Word et Excel restent installés.", true),
        ("Microsoft.PowerAutomateDesktop", "Power Automate", "Automatisation de tâches.", true),
        ("Microsoft.Windows.DevHome", "Dev Home", "Abandonné par Microsoft.", true),
        ("MicrosoftCorporationII.MicrosoftFamily", "Family Safety", "Contrôle parental.", true),
        ("Clipchamp.Clipchamp", "Clipchamp", "Montage vidéo.", true),
        ("Microsoft.StartExperiencesApp", "Start Experiences", "Contenus du panneau Widgets.", true),
        ("Microsoft.Copilot", "Copilot", "Assistant de Microsoft.", false),
        ("MSTeams", "Teams", "Réunions et messagerie.", false),
        ("Microsoft.OutlookForWindows", "Outlook (nouveau)", "Messagerie.", false),
        ("Microsoft.Todos", "To Do", "Listes de tâches.", false),
        ("Microsoft.MicrosoftStickyNotes", "Pense-bêtes", "Notes sur le bureau.", false),
        ("Microsoft.YourPhone", "Mobile connecté", "Lien avec ton téléphone.", false),
        ("Microsoft.ZuneMusic", "Lecteur multimédia", "Musique et vidéos.", false),
        ("Microsoft.WindowsSoundRecorder", "Enregistreur vocal", "Prise de son simple.", false),
        ("Microsoft.WindowsAlarms", "Horloge", "Alarmes et minuteurs.", false),
        ("Microsoft.WindowsCamera", "Caméra", "Photos avec la webcam.", false),
        ("Microsoft.WindowsMaps", "Cartes", "Cartes de Bing.", false),
        ("MicrosoftCorporationII.QuickAssist", "Assistance rapide", "Prise en main à distance.", false),
        ("Microsoft.549981C3F5F10", "Cortana", "Ancien assistant vocal.", true),
        ("Microsoft.People", "Contacts", "Carnet d'adresses.", true),
        ("Microsoft.SkypeApp", "Skype", "Service fermé par Microsoft.", true),
        ("Microsoft.MixedReality.Portal", "Portail de réalité mixte", "Casques VR abandonnés.", true),
    ];

    public static Task<List<StoreApp>> List() => Task.Run(() =>
    {
        var pm = new PackageManager();
        var found = pm.FindPackagesForUser("").Where(p => !p.IsFramework).GroupBy(p => p.Id.Name).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        return Known.Where(k => found.ContainsKey(k.id)).Select(k => new StoreApp(k.name, k.text, k.sug, found[k.id].Id.FullName, found[k.id].Id.FamilyName)).ToList();
    });

    public static async Task Remove(StoreApp a)
    {
        var r = await new PackageManager().RemovePackageAsync(a.FullName);
        if (r.ExtendedErrorCode != null) throw new InvalidOperationException($"{a.Name} n'a pas pu être désinstallée. {r.ErrorText}".Trim());
    }
    public static void Reinstall(string family) => Sys.Open("ms-windows-store://pdp/?PFN=" + Uri.EscapeDataString(family));
}
