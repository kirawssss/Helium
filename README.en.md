# Helium

[Français](README.md)

Optimizes and customizes Windows, with two clearly separate sides. Every setting is explained, and Helium keeps the original value so it can put it back when you turn the setting off.

![Home: Optimize on one side, Customize on the other](docs/en/accueil.png)

## Install

1. Download `Helium-Setup.exe` from the [latest release](https://github.com/kirawssss/Helium/releases/latest).
2. Run it and accept the Windows permission prompt.

You need Windows 10 (version 2004 or later) or Windows 11, 64-bit. Everything is included, .NET too. Helium speaks English and French, following Windows or your choice.

The installer is not signed: Windows may show "Unknown publisher" or a SmartScreen warning. GitHub shows the file's SHA-256 fingerprint next to the download if you want to check it.

To uninstall, use Windows Settings. A check box puts settings, appearance and DNS back as they were before Helium. Apps you removed and files you cleaned up do not come back, and startup apps you turned off stay off.

## Optimize

![Optimize everything](docs/en/tout-optimiser.png)

- **Optimize everything**: one button for the recommended settings and the safe cleanup, with a single permission prompt. You can undo the settings in one click, even days later, from History.
- **Settings**: privacy, responsiveness, games, services and power. Those that suit almost everyone are marked "Recommended".
- **Startup**: turns off apps that start with Windows.
- **Cleanup**: temporary files, crash reports, caches. You see the size before deleting.
- **Apps**: removes preinstalled apps.
- **Network**: measures several DNS servers from your PC before you switch.
- **Game check**: looks for what really holds your games back (screen rate, processor, battery, memory, graphics card, hard disk, demanding apps) and says so when there is nothing to fix.
- **Game session**: while you play, changes the power plan, puts some apps behind the game and closes others. Everything comes back afterwards. The Power plan lifts the processor's limits, only in games and when plugged in. Each game can have its own profile.
- **Before / after**: measures your frames per second for a minute before and after a change, counts stutters, and says whether the gap is real or just normal variation.
- **Expert**: settings that trade security or stability for gains that are often small. They are kept apart, with the risk written on them.

Helium refuses settings with no real effect (cleaning the registry, emptying the memory, turning off SysMain…) and explains why in the app. It never turns off Defender or Windows Update.

## Customize

![Themes](docs/en/themes.png)

- **Themes**: eight included, plus your own to create, import or export, a 15-second trial that reverts by itself, and automatic switching between light and dark.
- **Taskbar and menus**: taskbar, Start menu, right-click menu, Explorer and desktop.
- **Windows**: colored borders and corner shapes.
- **Zones**: arrange windows by dragging them with Shift, or with Ctrl + Alt + a number on the numeric keypad. Each screen has its own layout.
- **Cursors, sounds, font**.
- **Overlay**: frames per second, processor, graphics card and memory on top of the game or on the desktop. Nothing is injected into the game.

Processor temperature is not shown: reading it needs a driver that several anti-cheat systems block.

## Permissions and privacy

- Helium runs without administrator rights. Settings that need them go through a second process, approved once per session, which only accepts a closed list of actions.
- No statistics, no account. Helium contacts GitHub to look for updates (you can turn this off), and the DNS servers it compares when you open the Network page.
- An update is only installed with your approval, and after its fingerprint has been checked.

## Build

With the [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0):

```powershell
dotnet build -c Release
```

To make `dist\Helium-Setup.exe`:

```powershell
powershell -ExecutionPolicy Bypass -File installer\build.ps1
```

The code and its comments are in English. The source texts of the interface are in French, with their English version in `res/en.txt`.

## License

[MIT](LICENSE)
