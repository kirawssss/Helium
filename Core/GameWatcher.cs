using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;

namespace Helium.Core;

public static class PowerPlans
{
    public static Guid? Active()
    {
        if (Native.PowerGetActiveScheme(IntPtr.Zero, out var p) != 0) return null;
        try { return Marshal.PtrToStructure<Guid>(p); } finally { Native.LocalFree(p); }
    }
    public static bool Set(Guid g) => Native.PowerSetActiveScheme(IntPtr.Zero, ref g) == 0;
    public static List<(Guid id, string name)> List()
    {
        var res = new List<(Guid, string)>();
        for (uint i = 0; ; i++)
        {
            uint n = 16; var b = Marshal.AllocHGlobal(16);
            try
            {
                if (Native.PowerEnumerate(IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 16, i, b, ref n) != 0) return res;
                var g = Marshal.PtrToStructure<Guid>(b);
                uint len = 0; Native.PowerReadFriendlyName(IntPtr.Zero, ref g, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, ref len);
                var nb = Marshal.AllocHGlobal((int)len + 2);
                try { Native.PowerReadFriendlyName(IntPtr.Zero, ref g, IntPtr.Zero, IntPtr.Zero, nb, ref len); res.Add((g, Marshal.PtrToStringUni(nb) ?? g.ToString())); }
                finally { Marshal.FreeHGlobal(nb); }
            }
            finally { Marshal.FreeHGlobal(b); }
        }
    }
}

/// <summary>Knows when a game is in front, and applies the game session settings. The game itself is never touched.</summary>
public static class GameWatcher
{
    private static readonly string[] Folders = [@"\steamapps\common\", @"\Epic Games\", @"\Riot Games\", @"\XboxGames\", @"\GOG Games\", @"\.minecraft\", @"\Ubisoft Game Launcher\games\", @"\EA Games\"];
    private static readonly string[] NotGames = ["explorer", "chrome", "msedge", "firefox", "brave", "opera", "vivaldi", "vlc", "mpc-hc64", "mpv", "Helium", "Hikari", "obs64", "ApplicationFrameHost", "SearchHost", "StartMenuExperienceHost", "ShellExperienceHost", "LockApp", "LogonUI", "powerpnt", "Discord", "Spotify", "Code", "devenv", "steam", "steamwebhelper", "wallpaper32", "wallpaper64", "EpicGamesLauncher", "EpicWebHelper", "RiotClientServices", "RiotClientUx", "Riot Client", "LeagueClientUx", "LeagueClient", "Medal", "Photos", "WindowsTerminal", "mstsc", "Moonlight", "MinecraftLauncher"];

    private static Timer? _t;
    private static int _busy;
    private static readonly HashSet<uint> Games = [];
    private static readonly List<string> Closed = [];

    /// <summary>Process of the game in front right now, 0 when there is none.</summary>
    public static uint ForegroundGame { get; private set; }
    public static IntPtr ForegroundWindow { get; private set; }
    public static string? Playing { get; private set; }
    public static event Action? Changed;

    public static void Start()
    {
        RestorePlan();
        _t ??= new Timer(_ => { if (Interlocked.Exchange(ref _busy, 1) == 0) try { Tick(); } catch { } finally { _busy = 0; } }, null, 1000, 1500);
    }
    public static void Stop() { _t?.Dispose(); _t = null; EndSession(); }

    public static bool LooksLikeGame(string path, bool fullscreen)
    {
        var name = Path.GetFileNameWithoutExtension(path);
        if (NotGames.Contains(name, StringComparer.OrdinalIgnoreCase) || Ignored(path)) return false;
        return fullscreen || Folders.Any(f => path.Contains(f, StringComparison.OrdinalIgnoreCase));
    }
    private static bool Ignored(string? path) => path != null && Settings.Current.NotGames.Contains(path, StringComparer.OrdinalIgnoreCase);
    /// <summary>The session lasts from the first game to the last one, whichever is in front.</summary>
    internal static (bool begin, bool end) Track(HashSet<uint> games, uint front, Func<uint, bool> alive)
    {
        var had = games.Count > 0;
        if (front != 0) games.Add(front);
        games.RemoveWhere(p => p != front && !alive(p));
        return (!had && games.Count > 0, had && games.Count == 0);
    }
    private static void Remember(string path)
    {
        var s = Settings.Current;
        if (s.GamesSeen.Contains(path, StringComparer.OrdinalIgnoreCase)) return;
        // the excluded ones stay listed, or there would be no way to allow them again
        s.GamesSeen = [path, .. s.GamesSeen.Where((x, i) => i < 11 || Ignored(x))]; Settings.Save();
    }
    private static bool Fullscreen(IntPtr h)
    {
        if (((long)Native.GetWindowLongPtr(h, Native.GWL_STYLE) & Native.WS_CAPTION) == Native.WS_CAPTION || !Native.GetWindowRect(h, out var r)) return false;
        var m = Native.MonitorInfo(Native.MonitorFromWindow(h, 2)).rcMonitor;
        return r.Left <= m.Left && r.Top <= m.Top && r.Right >= m.Right && r.Bottom >= m.Bottom;
    }

    private static void Tick()
    {
        var h = Native.GetForegroundWindow();
        uint pid = 0; string? path = null;
        if (h != IntPtr.Zero && h != Native.GetShellWindow()) { Native.GetWindowThreadProcessId(h, out pid); path = Native.ProcessPath(pid); }
        var game = path != null && LooksLikeGame(path, Fullscreen(h));
        var before = (ForegroundGame, Playing);
        ForegroundGame = game ? pid : 0; ForegroundWindow = game ? h : IntPtr.Zero;
        if (game) { Playing = Path.GetFileNameWithoutExtension(path); Remember(path!); }
        var (begin, end) = Track(Games, ForegroundGame, p => Alive(p) && !Ignored(Native.ProcessPath(p)));
        if (begin && Settings.Current.GameMode) BeginSession(path!);
        if (end) { Playing = null; EndSession(); }
        if (before != (ForegroundGame, Playing)) Changed?.Invoke();
    }
    private static bool Alive(uint pid) { try { using var p = Process.GetProcessById((int)pid); return true; } catch (ArgumentException) { return false; } }

    internal static GameProfile ProfileFor(Settings s, string path) => s.Profiles.FirstOrDefault(p => p.Key.Equals(path, StringComparison.OrdinalIgnoreCase)).Value ?? new() { Plan = s.GamePlan, Close = s.CloseInGame.ToList() };
    private static void BeginSession(string path)
    {
        var s = Settings.Current; var p0 = ProfileFor(s, path);
        if (Guid.TryParse(p0.Plan, out var plan) && PowerPlans.Active() is { } now && now != plan && s.PlanToRestore == "")
        {
            s.PlanToRestore = now.ToString(); Settings.Save();
            PowerPlans.Set(plan);
        }
        foreach (var exe in p0.Close)
            foreach (var p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(exe)))
                using (p)
                {
                    // Asked politely: an application with unsaved work can still show its question.
                    if (string.Equals(Native.ProcessPath((uint)p.Id), exe, StringComparison.OrdinalIgnoreCase) && p.CloseMainWindow() && !Closed.Contains(exe)) Closed.Add(exe);
                }
    }
    private static void EndSession()
    {
        RestorePlan();
        if (Settings.Current.Reopen) foreach (var exe in Closed.Where(File.Exists)) Sys.Open(exe);
        Closed.Clear();
    }
    private static void RestorePlan()
    {
        if (!Guid.TryParse(Settings.Current.PlanToRestore, out var g)) return;
        PowerPlans.Set(g);
        Settings.Current.PlanToRestore = ""; Settings.Save();
    }
}
