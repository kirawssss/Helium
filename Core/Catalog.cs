using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using static Helium.Core.Scope;

namespace Helium.Core;

public static class Catalog
{
    private const string Cv = @"Software\Microsoft\Windows\CurrentVersion";
    private const string Adv = Cv + @"\Explorer\Advanced";
    private const string Cdm = Cv + @"\ContentDeliveryManager";
    private const string Pol = @"SOFTWARE\Policies\Microsoft";
    private const string Ccs = @"SYSTEM\CurrentControlSet";

    private static Variant[] On(params Op[] ops) => [new("", ops)];
    private static Variant[] Pick(string path, string name, int def, params (string label, int v)[] c) =>
        c.Select(x => new Variant(x.label, [new RegOp(User, path, name, x.v, def)])).ToArray();

    public static readonly IReadOnlyList<Tweak> All = [.. Optimize(), .. Customize()];
    public static Tweak? Find(string id) => All.FirstOrDefault(t => t.Id == id);

    private static IEnumerable<Tweak> Optimize()
    {
        const string priv = "Confidentialité", perf = "Performances", game = "Jeux", svc = "Services", pwr = "Alimentation", exp = "Expert";

        yield return new() { Id = "priv.telemetry", Group = priv, Recommended = true, Title = "Données de diagnostic au minimum", Text = "Windows n'envoie plus que les données requises. Paramètres affichera « géré par votre organisation » sur cette page.", Variants = On(new RegOp(Machine, Pol + @"\Windows\DataCollection", "AllowTelemetry", 1, better: 0)) };
        yield return new() { Id = "priv.adid", Group = priv, Recommended = true, Title = "Couper l'identifiant publicitaire", Text = "Les applications ne peuvent plus te suivre entre elles avec cet identifiant.", Variants = On(new RegOp(User, Cv + @"\AdvertisingInfo", "Enabled", 0, 1)) };
        yield return new() { Id = "priv.tailored", Group = priv, Recommended = true, Title = "Couper les expériences personnalisées", Text = "Tes données de diagnostic ne servent plus à choisir des conseils et des pubs.", Variants = On(new RegOp(User, Cv + @"\Privacy", "TailoredExperiencesWithDiagnosticDataEnabled", 0, 1)) };
        yield return new()
        {
            Id = "priv.suggestions", Group = priv, Recommended = true, Title = "Couper les suggestions et installations surprises",
            Text = "Plus de pubs dans Paramètres, plus de jeux installés tout seuls dans le menu Démarrer.",
            Variants = On(new[] { "SilentInstalledAppsEnabled", "SystemPaneSuggestionsEnabled", "SoftLandingEnabled", "SubscribedContent-338388Enabled", "SubscribedContent-338389Enabled", "SubscribedContent-338393Enabled", "SubscribedContent-353694Enabled", "SubscribedContent-353696Enabled", "SubscribedContent-353698Enabled", "SubscribedContent-310093Enabled" }
                .Select(n => (Op)new RegOp(User, Cdm, n, 0, 1)).ToArray())
        };
        yield return new() { Id = "priv.bing", Group = priv, Recommended = true, Restart = Restart.Explorer, Title = "Recherche locale seulement", Text = "Le menu Démarrer cherche sur ton PC, sans envoyer ce que tu tapes à Bing. Il répond plus vite.", Variants = On(new RegOp(UserAdmin, @"Software\Policies\Microsoft\Windows\Explorer", "DisableSearchBoxSuggestions", 1)) };
        yield return new() { Id = "priv.activity", Group = priv, Recommended = true, Title = "Couper l'historique d'activité", Text = "Windows ne garde plus la liste des applications et fichiers ouverts.", Variants = On(new RegOp(Machine, Pol + @"\Windows\System", "PublishUserActivities", 0), new RegOp(Machine, Pol + @"\Windows\System", "UploadUserActivities", 0)) };
        yield return new() { Id = "priv.recall", Group = priv, Recommended = true, MinBuild = 26100, Title = "Bloquer Recall", Text = "Empêche Windows d'enregistrer des captures de ton écran. Utile surtout sur les PC Copilot+.", Variants = On(new RegOp(Machine, Pol + @"\Windows\WindowsAI", "DisableAIDataAnalysis", 1)) };
        yield return new() { Id = "priv.feedback", Group = priv, Recommended = true, Title = "Ne plus demander mon avis", Text = "Supprime les demandes de commentaires de Windows.", Variants = On(new RegOp(User, @"Software\Microsoft\Siuf\Rules", "NumberOfSIUFInPeriod", 0)) };
        yield return new() { Id = "priv.typing", Group = priv, Recommended = true, Title = "Ne pas envoyer ma frappe", Text = "Microsoft ne reçoit plus d'échantillons de ce que tu écris.", Variants = On(new RegOp(User, @"Software\Microsoft\Input\TIPC", "Enabled", 0, 1)) };

        yield return new() { Id = "perf.startdelay", Group = perf, Recommended = true, Restart = Restart.SignOut, Title = "Lancer les applications de démarrage sans attente", Text = "Windows retarde volontairement leur lancement après l'ouverture de session. Ce réglage retire l'attente.", Variants = On(new RegOp(User, Cv + @"\Explorer\Serialize", "StartupDelayInMSec", 0), new RegOp(User, Cv + @"\Explorer\Serialize", "WaitForIdleState", 0)) };
        yield return new() { Id = "perf.edge", Group = perf, Recommended = true, Title = "Edge ne tourne plus en arrière-plan", Text = "Edge ne se précharge plus au démarrage et se ferme vraiment. Il s'ouvre un peu moins vite.", Variants = On(new RegOp(Machine, Pol + @"\Edge", "StartupBoostEnabled", 0), new RegOp(Machine, Pol + @"\Edge", "BackgroundModeEnabled", 0)) };
        yield return new() { Id = "perf.delivery", Group = perf, Recommended = true, Title = "Ne plus partager les mises à jour", Text = "Ton PC n'envoie plus de morceaux de mises à jour à d'autres PC : ta connexion montante reste libre.", Variants = On(new RegOp(Machine, Pol + @"\Windows\DeliveryOptimization", "DODownloadMode", 0)) };
        yield return new() { Id = "perf.menudelay", Group = perf, Restart = Restart.SignOut, Title = "Sous-menus instantanés", Text = "L'attente avant l'ouverture d'un sous-menu classique passe de 400 à 80 ms.", Variants = On(new RegOp(User, @"Control Panel\Desktop", "MenuShowDelay", "80", "400")) };
        yield return new() { Id = "perf.widgets", Group = perf, Restart = Restart.Explorer, Title = "Supprimer le panneau Widgets", Text = "Retire la météo et les actualités de la barre des tâches, et les processus qui vont avec.", Variants = On(new RegOp(Machine, Pol + @"\Dsh", "AllowNewsAndInterests", 0)) };
        yield return new() { Id = "perf.bgapps", Group = perf, Title = "Bloquer les applications du Store en arrière-plan", Text = "Économise un peu de mémoire.", Warning = "Ces applications n'envoient plus de notifications quand elles sont fermées (Mobile connecté, Alarmes, messageries du Store).", Variants = On(new RegOp(Machine, Pol + @"\Windows\AppPrivacy", "LetAppsRunInBackground", 2)) };

        yield return new() { Id = "game.mode", Group = game, Recommended = true, Title = "Mode Jeu de Windows", Text = "Donne la priorité au jeu et repousse les installations de mises à jour pendant que tu joues.", Variants = On(new RegOp(User, @"Software\Microsoft\GameBar", "AutoGameModeEnabled", 1, 1, noDefault: true)) };
        yield return new() { Id = "game.dvr", Group = game, Recommended = true, Title = "Couper l'enregistrement en arrière-plan de Xbox", Text = "Libère l'encodeur et quelques images par seconde. Medal, OBS et l'application NVIDIA ne sont pas touchés.", Variants = On(new RegOp(User, @"System\GameConfigStore", "GameDVR_Enabled", 0, 1), new RegOp(User, Cv + @"\GameDVR", "AppCaptureEnabled", 0, 1)) };
        yield return new() { Id = "game.windowed", Group = game, Recommended = true, MinBuild = 22000, Title = "Optimiser les jeux en fenêtre", Text = "Réduit la latence des jeux DirectX 10 et 11 en fenêtre ou en plein écran sans bordure.", Variants = On(new ListEntryOp(@"Software\Microsoft\DirectX\UserGpuPreferences", "DirectXUserGlobalSettings", "SwapEffectUpgradeEnable", "1")) };
        yield return new() { Id = "game.hags", Group = game, Restart = Restart.Reboot, Title = "Planification GPU matérielle", Text = "La carte graphique gère sa propre file d'attente. Obligatoire pour la génération d'images DLSS.", Variants = On(new RegOp(Machine, Ccs + @"\Control\GraphicsDrivers", "HwSchMode", 2, 1)) };
        yield return new() { Id = "game.mouse", Group = game, Title = "Couper l'accélération de la souris", Text = "Le curseur suit exactement ta main. Les jeux en entrée brute n'ont jamais d'accélération, réglage ou pas.", Variants = On(new RegOp(User, @"Control Panel\Mouse", "MouseSpeed", "0", "1"), new RegOp(User, @"Control Panel\Mouse", "MouseThreshold1", "0", "6"), new RegOp(User, @"Control Panel\Mouse", "MouseThreshold2", "0", "10")), After = Live.Mouse };
        yield return new() { Id = "game.repeat", Group = game, Title = "Touches maintenues plus rapides", Text = "Une touche gardée enfoncée se répète après 250 ms au lieu de 500, à la vitesse maximale. Utile pour écrire et dans certains jeux ; le premier appui, lui, ne va pas plus vite.", Variants = On(new RegOp(User, @"Control Panel\Keyboard", "KeyboardDelay", "0", "1"), new RegOp(User, @"Control Panel\Keyboard", "KeyboardSpeed", "31", "31")), After = Live.Keyboard };
        yield return new() { Id = "game.sticky", Group = game, Title = "Maj cinq fois n'ouvre plus rien", Text = "Supprime la fenêtre des touches rémanentes qui surgit en plein jeu.", Variants = On(new FlagOffOp(@"Control Panel\Accessibility\StickyKeys", "Flags", 4, 510)), After = Live.StickyKeys };

        yield return new() { Id = "svc.diagtrack", Group = svc, Recommended = true, Title = "Service de télémétrie", Text = "Désactive DiagTrack, le service qui collecte et envoie les données d'utilisation.", Variants = On(new ServiceOp("DiagTrack", 4, 2)) };
        yield return new() { Id = "svc.maps", Group = svc, Recommended = true, Title = "Gestionnaire de cartes téléchargées", Text = "Ne sert qu'aux cartes hors connexion de l'application Cartes.", Variants = On(new ServiceOp("MapsBroker", 4, 2)) };
        yield return new() { Id = "svc.retail", Group = svc, Recommended = true, Title = "Mode démonstration en magasin", Text = "Prévu pour les PC exposés en rayon.", Variants = On(new ServiceOp("RetailDemo", 4, 3)) };
        yield return new() { Id = "svc.spooler", Group = svc, Title = "Service d'impression", Text = "À couper seulement si tu n'imprimes jamais.", Warning = "Plus d'impression du tout, y compris « Imprimer en PDF ».", Variants = On(new ServiceOp("Spooler", 4, 2)) };
        yield return new() { Id = "svc.search", Group = svc, Title = "Indexation des fichiers", Text = "Supprime les lectures disque de l'indexeur.", Warning = "La recherche de fichiers devient nettement plus lente et la recherche d'Outlook est limitée.", Variants = On(new ServiceOp("WSearch", 4, 2)) };

        yield return new() { Id = "pwr.faststart", Group = pwr, Restart = Restart.Reboot, Title = "Vrai arrêt du PC", Text = "Coupe le démarrage rapide : éteindre repart de zéro et règle souvent les soucis de pilotes. Le démarrage prend quelques secondes de plus.", Variants = On(new RegOp(Machine, Ccs + @"\Control\Session Manager\Power", "HiberbootEnabled", 0, 1)) };
        yield return new() { Id = "pwr.hibernate", Group = pwr, Title = "Supprimer la mise en veille prolongée", Text = "Récupère plusieurs Go sur le disque système.", Warning = "Plus de veille prolongée ni de démarrage rapide. À éviter sur un portable.", Variants = On(new HibernateOp()) };
        yield return new() { Id = "pwr.throttling", Group = pwr, Restart = Restart.Reboot, Title = "Ne plus ralentir les applications en arrière-plan", Text = "Pour un PC fixe : les tâches en arrière-plan gardent toute leur vitesse.", Warning = "Consommation plus élevée, à éviter sur batterie.", Variants = On(new RegOp(Machine, Ccs + @"\Control\Power\PowerThrottling", "PowerThrottlingOff", 1, 0)) };

        yield return new() { Id = "exp.hvci", Group = exp, Expert = true, Restart = Restart.Reboot, Title = "Désactiver l'intégrité de la mémoire", Text = "Peut rendre quelques pour cent d'images par seconde, surtout quand le processeur limite.", Warning = "Un pilote malveillant pourra attaquer le noyau de Windows. Certains anti-triche exigent cette protection et refuseront de lancer le jeu.", Variants = On(new RegOp(Machine, Ccs + @"\Control\DeviceGuard\Scenarios\HypervisorEnforcedCodeIntegrity", "Enabled", 0, noDefault: true)) };
        yield return new() { Id = "exp.vbs", Group = exp, Expert = true, Restart = Restart.Reboot, Title = "Désactiver la sécurité par virtualisation (VBS)", Text = "Retire la couche de virtualisation qui isole les secrets de Windows.", Warning = "Tes identifiants Windows sont moins bien protégés en cas d'infection. Sans effet si elle est verrouillée dans le BIOS ou utilisée par Hyper-V ou WSL.", Variants = On(new RegOp(Machine, Ccs + @"\Control\DeviceGuard", "EnableVirtualizationBasedSecurity", 0)) };
        yield return new() { Id = "exp.timer", Group = exp, Expert = true, MinBuild = 22000, Restart = Restart.Reboot, Title = "Minuteur système global", Text = "Une application qui demande un minuteur précis l'obtient pour tout le système, comme avant Windows 10 2004. Aide certains vieux jeux et limiteurs d'images.", Warning = "Consommation au repos plus élevée. Aucun gain dans la plupart des jeux récents.", Variants = On(new RegOp(Machine, Ccs + @"\Control\Session Manager\kernel", "GlobalTimerResolutionRequests", 1, 0)) };
        yield return new() { Id = "exp.responsiveness", Group = exp, Expert = true, Restart = Restart.Reboot, Title = "Réserver moins de processeur au fond", Text = "La part garantie aux tâches de fond pendant une lecture audio ou vidéo passe de 20 à 10 %.", Warning = "Gain faible. Peut faire craquer un flux ou un enregistrement si le processeur est saturé.", Variants = On(new RegOp(Machine, @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile", "SystemResponsiveness", 10, 20)) };
        yield return new() { Id = "exp.msi", Group = exp, Expert = true, Restart = Restart.Reboot, Title = "Interruptions par message pour la carte graphique", Text = "Évite de partager une ligne d'interruption avec un autre appareil. Déjà actif avec la plupart des pilotes récents.", Warning = "Une carte ancienne peut ne plus afficher d'image. Il faudrait alors démarrer en mode sans échec pour annuler.", Variants = On(new GpuMsiOp()) };
        yield return new() { Id = "exp.mpo", Group = exp, Expert = true, Restart = Restart.Reboot, Title = "Désactiver les plans d'affichage multiples (MPO)", Text = "À essayer seulement si tu as des scintillements ou des écrans noirs brefs avec plusieurs écrans.", Warning = "Augmente la latence des jeux en fenêtre sans bordure.", Variants = On(new RegOp(Machine, @"SOFTWARE\Microsoft\Windows\Dwm", "OverlayTestMode", 5)) };
    }

    private static IEnumerable<Tweak> Customize()
    {
        const string bar = "Barre des tâches", start = "Menus", files = "Explorateur", desk = "Bureau";
        const World w = World.Customize;
        const string icons = Cv + @"\Explorer\HideDesktopIcons\NewStartPanel";

        yield return new() { Id = "bar.align", World = w, Group = bar, MinBuild = 22000, Title = "Alignement", Text = "Position des icônes dans la barre.", Variants = Pick(Adv, "TaskbarAl", 1, ("À gauche", 0), ("Au centre", 1)) };
        yield return new() { Id = "bar.search", World = w, Group = bar, Title = "Recherche", Text = "Forme de la recherche dans la barre.", Variants = Pick(Cv + @"\Search", "SearchboxTaskbarMode", 2, ("Masquée", 0), ("Icône", 1), ("Champ", 2), ("Icône et texte", 3)) };
        yield return new() { Id = "bar.combine", World = w, Group = bar, Title = "Regrouper les fenêtres", Text = "Une icône par application, ou chaque fenêtre avec son titre.", Variants = Pick(Adv, "TaskbarGlomLevel", 0, ("Toujours", 0), ("Si c'est plein", 1), ("Jamais", 2)) };
        yield return new() { Id = "bar.size", World = w, Group = bar, MinBuild = 26100, Title = "Petites icônes", Text = "Taille des boutons dans la barre.", Variants = Pick(Adv, "IconSizePreference", 2, ("Toujours", 0), ("Jamais", 1), ("Si c'est plein", 2)) };
        yield return new() { Id = "bar.seconds", World = w, Group = bar, Title = "Afficher les secondes", Text = "Dans l'horloge de la barre.", Variants = On(new RegOp(User, Adv, "ShowSecondsInSystemClock", 1, 0)) };
        yield return new() { Id = "bar.endtask", World = w, Group = bar, MinBuild = 22631, Title = "« Fin de tâche » au clic droit", Text = "Ferme une application bloquée depuis son icône.", Variants = On(new RegOp(User, Adv + @"\TaskbarDeveloperSettings", "TaskbarEndTask", 1, 0)) };
        yield return new() { Id = "bar.taskview", World = w, Group = bar, Title = "Masquer le bouton Vue des tâches", Text = "Win + Tab continue de fonctionner.", Variants = On(new RegOp(User, Adv, "ShowTaskViewButton", 0, 1)) };
        yield return new() { Id = "bar.multi", World = w, Group = bar, Title = "Une seule barre", Text = "Masque la barre sur les écrans secondaires.", Variants = On(new RegOp(User, Adv, "MMTaskbarEnabled", 0, 1)) };

        yield return new() { Id = "menu.classic", World = w, Group = start, MinBuild = 22000, Restart = Restart.Explorer, Title = "Menu clic droit complet", Text = "Retrouve directement toutes les options, sans passer par « Afficher d'autres options ».", Variants = On(new RegOp(User, @"Software\Classes\CLSID\{86ca1aa0-34aa-4e8b-a509-50c905bae2a2}\InprocServer32", "", "", ownedKey: @"Software\Classes\CLSID\{86ca1aa0-34aa-4e8b-a509-50c905bae2a2}")) };
        yield return new() { Id = "menu.layout", World = w, Group = start, MinBuild = 22000, Title = "Menu Démarrer", Text = "Répartition entre tes épingles et les recommandations.", Variants = Pick(Adv, "Start_Layout", 0, ("Équilibré", 0), ("Plus d'épingles", 1), ("Plus de récents", 2)) };
        yield return new() { Id = "menu.iris", World = w, Group = start, MinBuild = 22000, Title = "Retirer les conseils du menu Démarrer", Text = "Plus d'applications suggérées ni de raccourcis proposés.", Variants = On(new RegOp(User, Adv, "Start_IrisRecommendations", 0, 1)) };
        yield return new() { Id = "menu.account", World = w, Group = start, MinBuild = 22000, Title = "Retirer les rappels de compte", Text = "Plus de pastille sur ton profil pour te vendre OneDrive ou Microsoft 365.", Variants = On(new RegOp(User, Adv, "Start_AccountNotifications", 0, 1)) };

        yield return new() { Id = "files.ext", World = w, Group = files, Title = "Afficher les extensions", Text = "« photo.jpg.exe » ne peut plus se faire passer pour une photo.", Variants = On(new RegOp(User, Adv, "HideFileExt", 0, 1)) };
        yield return new() { Id = "files.hidden", World = w, Group = files, Title = "Afficher les fichiers cachés", Text = "Comme AppData. Les fichiers système restent masqués.", Variants = On(new RegOp(User, Adv, "Hidden", 1, 2)) };
        yield return new() { Id = "files.home", World = w, Group = files, Title = "Ouvrir sur", Text = "Ce que montre une nouvelle fenêtre de l'Explorateur.", Variants = Pick(Adv, "LaunchTo", 2, ("Ce PC", 1), ("Accueil", 2), ("Téléchargements", 3)) };
        yield return new() { Id = "files.compact", World = w, Group = files, MinBuild = 22000, Title = "Liste compacte", Text = "Moins d'espace entre les fichiers.", Variants = On(new RegOp(User, Adv, "UseCompactMode", 1, 0)) };
        yield return new() { Id = "files.check", World = w, Group = files, Title = "Retirer les cases à cocher", Text = "Sur les fichiers sélectionnés.", Variants = On(new RegOp(User, Adv, "AutoCheckSelect", 0, 1)) };
        yield return new() { Id = "files.ads", World = w, Group = files, Title = "Retirer les pubs de l'Explorateur", Text = "Coupe les notifications de OneDrive et consorts.", Variants = On(new RegOp(User, Adv, "ShowSyncProviderNotifications", 0, 1)) };

        yield return new() { Id = "desk.icons", World = w, Group = desk, Restart = Restart.Explorer, Title = "Bureau vide", Text = "Masque toutes les icônes. Les fichiers restent dans le dossier Bureau.", Variants = On(new RegOp(User, Adv, "HideIcons", 1, 0)) };
        yield return new() { Id = "desk.thispc", World = w, Group = desk, Title = "Icône Ce PC", Text = "L'ajoute sur le bureau.", Variants = On(new RegOp(User, icons, "{20D04FE0-3AEA-1069-A2D8-08002B30309D}", 0, 1)) };
        yield return new() { Id = "desk.bin", World = w, Group = desk, Title = "Masquer la Corbeille", Text = "Les fichiers supprimés y vont toujours.", Variants = On(new RegOp(User, icons, "{645FF040-5081-101B-9F08-00AA002F954E}", 1, 0)) };
        yield return new() { Id = "desk.jpeg", World = w, Group = desk, Restart = Restart.SignOut, Title = "Fond d'écran sans compression", Text = "Windows réduit les fonds JPEG à 85 % de qualité. Ici, ils restent intacts.", Variants = On(new RegOp(User, @"Control Panel\Desktop", "JPEGImportQuality", 100)) };
        yield return new() { Id = "desk.shake", World = w, Group = desk, Title = "Secouer pour tout réduire", Text = "Secoue la barre de titre d'une fenêtre pour réduire les autres.", Variants = On(new RegOp(User, Adv, "DisallowShaking", 0, 1)) };
    }

    /// <summary>Popular "optimizations" Helium refuses, and why.</summary>
    public static readonly (string Title, string Why)[] Myths =
    [
        ("Nettoyer le registre", "Aucun gain mesurable, et un vrai risque de casser une application."),
        ("Vider la mémoire", "Windows s'en sert comme cache. La vider force à tout relire depuis le disque."),
        ("NetworkThrottlingIndex et Nagle", "Nagle ne concerne que le TCP, et presque tous les jeux en ligne utilisent l'UDP. L'autre ne joue que pendant une lecture audio ou vidéo. Aucun ne baisse ton ping."),
        ("Win32PrioritySeparation = 26", "Écrite en hexadécimal, elle revient à ce que fait déjà Windows sur un PC de bureau. Aucune autre valeur n'a de gain prouvé en jeu."),
        ("Désactiver SysMain", "Sur SSD, il ne coûte presque rien et accélère l'ouverture des applications."),
        ("Désactiver Defender ou Windows Update", "Le gain ne vaut pas un PC infecté."),
    ];
}

/// <summary>Makes a registry change take effect in the running session.</summary>
public static class Live
{
    private static int Num(string path, string name, int def) => int.TryParse(Reg.Get(User, path, name) as string, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : def;
    public static void Mouse()
    {
        const string p = @"Control Panel\Mouse";
        Native.SystemParametersInfo(4, 0, [Num(p, "MouseThreshold1", 6), Num(p, "MouseThreshold2", 10), Num(p, "MouseSpeed", 1)], 2);
    }
    public static void Keyboard()
    {
        const string p = @"Control Panel\Keyboard";
        Native.SystemParametersInfo(0x17, (uint)Num(p, "KeyboardDelay", 1), IntPtr.Zero, 2); Native.SystemParametersInfo(0x0B, (uint)Num(p, "KeyboardSpeed", 31), IntPtr.Zero, 2);
    }
    public static void StickyKeys()
    {
        var s = new Native.STICKYKEYS { cbSize = 8, dwFlags = (uint)Num(@"Control Panel\Accessibility\StickyKeys", "Flags", 510) };
        Native.SystemParametersInfo(0x3B, 8, ref s, 2);
    }
    public static void Shell()
    {
        Native.Broadcast("TraySettings");
        Native.Broadcast("Policy");
        Native.SHChangeNotify(0x08000000, 0x1000, IntPtr.Zero, IntPtr.Zero);
    }
}
