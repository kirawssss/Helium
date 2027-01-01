# Helium

[English](README.en.md)

Optimise et personnalise Windows, avec deux côtés bien séparés. Chaque réglage est expliqué, et Helium garde la valeur d'origine pour la remettre quand tu l'éteins.

![Accueil : Optimiser d'un côté, Personnaliser de l'autre](docs/accueil.png)

## Installer

1. Télécharge `Helium-Setup.exe` dans la [dernière version](https://github.com/kirawssss/Helium/releases/latest).
2. Lance-le et accepte l'autorisation de Windows.

Il faut Windows 10 (version 2004 ou plus récente) ou Windows 11, en 64 bits. Tout est inclus, .NET compris. Helium parle français et anglais, selon la langue de Windows ou ton choix.

L'installeur n'est pas signé : Windows peut afficher « Éditeur inconnu » ou un avertissement SmartScreen. GitHub affiche l'empreinte SHA-256 du fichier à côté du téléchargement, si tu veux le vérifier.

Pour désinstaller, passe par les Paramètres de Windows. Une case remet les réglages, l'apparence et le DNS comme avant Helium. Les applications que tu as retirées et les fichiers nettoyés ne reviennent pas, et les applications coupées au démarrage le restent.

## Optimiser

![Tout optimiser](docs/tout-optimiser.png)

![Réglages](docs/reglages.png)

- **Tout optimiser** : un seul bouton pour les réglages conseillés et le nettoyage sans risque, avec une seule autorisation. Les réglages s'annulent ensuite d'un clic, même des jours après, depuis l'historique.
- **Réglages** : confidentialité, réactivité, jeux, services et alimentation. Ceux qui conviennent à presque tout le monde sont marqués « Conseillé ».
- **Démarrage** : coupe les applications qui se lancent avec Windows.
- **Nettoyage** : fichiers temporaires, rapports d'erreur, caches. Tu vois la taille avant de supprimer.
- **Applications** : retire les applications préinstallées.
- **Réseau** : mesure plusieurs serveurs DNS depuis ton PC avant d'en changer.
- **Analyse jeu** : cherche ce qui bride vraiment tes jeux (fréquence de l'écran, processeur, batterie, mémoire, carte graphique, disque dur, applications gourmandes) et dit quand il n'y a rien à corriger.
- **Session de jeu** : pendant que tu joues, change le mode d'alimentation, fait passer certaines applications après le jeu et en ferme d'autres. À la fin, tout revient. Le mode Puissance lève les limites du processeur, seulement en jeu et sur secteur. Chaque jeu peut avoir son propre profil.
- **Avant / après** : mesure tes images par seconde pendant une minute avant et après un changement, compte les saccades, et dit si l'écart est réel ou s'il se confond avec les variations normales.
- **Expert** : des réglages qui échangent de la sécurité ou de la stabilité contre un gain souvent faible. Ils sont à part, avec le risque écrit dessus.

Helium refuse les réglages sans effet réel (nettoyer le registre, vider la mémoire, couper SysMain…) et explique pourquoi dans l'application. Il ne désactive jamais Defender ni Windows Update.

## Personnaliser

![Thèmes](docs/themes.png)

- **Thèmes** : huit thèmes fournis, les tiens à créer, importer ou exporter, un essai de 15 secondes avec retour automatique, et le passage automatique du clair au sombre.
- **Barre et menus** : barre des tâches, menu Démarrer, clic droit, Explorateur et bureau.
- **Fenêtres** : contours colorés et forme des coins.
- **Zones** : range tes fenêtres en les déplaçant avec Maj, ou avec Ctrl + Alt + un chiffre du pavé numérique. Chaque écran a sa disposition.
- **Curseurs, sons, police**.
- **Overlay** : images par seconde, processeur, carte graphique et mémoire par-dessus le jeu ou sur le bureau. Rien n'est injecté dans le jeu.

![Zones](docs/zones.png)

![Overlay](docs/overlay.png)

La température du processeur n'est pas affichée : la lire demande un pilote que plusieurs anti-triche bloquent.

## Droits et vie privée

- Helium tourne sans droits administrateur. Les réglages qui en ont besoin passent par un second processus, autorisé une fois par session, qui n'accepte qu'une liste fermée d'actions.
- Aucune statistique, aucun compte. Helium contacte GitHub pour chercher les mises à jour (désactivable), et les serveurs DNS qu'il compare quand tu ouvres la page Réseau.
- Une mise à jour n'est installée qu'avec ton accord, et après vérification de son empreinte.

## Compiler

Avec le [SDK .NET 8](https://dotnet.microsoft.com/download/dotnet/8.0) :

```powershell
dotnet build -c Release
```

Pour fabriquer `dist\Helium-Setup.exe` :

```powershell
powershell -ExecutionPolicy Bypass -File installer\build.ps1
```

Pour lancer les tests, sur une copie jetable du registre :

```powershell
.\bin\Release\net8.0-windows10.0.19041.0\win-x64\Helium.exe --selftest C:\un\dossier\vide
```

| Dossier | Contenu |
|---|---|
| `Core/` | Réglages, sauvegardes, processus administrateur, nettoyage, mesures, mises à jour |
| `Custom/` | Thèmes, fenêtres, zones, overlay |
| `UI/` | Fenêtre et pages |
| `res/en.txt` | Textes anglais |
| `installer/` | Installeur et désinstalleur |

## Licence

[MIT](LICENSE)
