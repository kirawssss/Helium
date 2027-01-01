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
        if (Fake != null) return Fake;
        if (Native.PowerGetActiveScheme(IntPtr.Zero, out var p) != 0) return null;
        try { return Marshal.PtrToStructure<Guid>(p); } finally { Native.LocalFree(p); }
    }
    /// <summary>Tests only: a plan in force that is not the real one.</summary>
    internal static Guid? Fake;
    public static bool Set(Guid g) => Fake != null ? (Fake = g) == g : Native.PowerSetActiveScheme(IntPtr.Zero, ref g) == 0;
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
                if (g != BoostPlan.Id) res.Add((g, Name(g))); // Helium's own is not a choice, it only exists in a game
            }
            finally { Marshal.FreeHGlobal(b); }
        }
    }
    private static string Name(Guid g)
    {
        uint len = 1024; var b = Marshal.AllocHGlobal((int)len);
        try { return Native.PowerReadFriendlyName(IntPtr.Zero, ref g, IntPtr.Zero, IntPtr.Zero, b, ref len) == 0 && len is > 2 and <= 1024 ? Marshal.PtrToStringUni(b, (int)len / 2).TrimEnd('\0') : g.ToString(); }
        finally { Marshal.FreeHGlobal(b); }
    }
}

/// <summary>Knows when a game is in front, and applies the game session settings. The game itself is never touched.</summary>
public static class GameWatcher
{
    private static readonly string[] Folders = [@"\steamapps\common\", @"\Epic Games\", @"\Riot Games\", @"\XboxGames\", @"\GOG Games\", @"\.minecraft\", @"\Ubisoft Game Launcher\games\", @"\EA Games\"];
    private static readonly string[] NotGames = ["explorer", "chrome", "msedge", "firefox", "brave", "opera", "vivaldi", "vlc", "mpc-hc64", "mpv", "Helium", "Hikari", "obs64", "ApplicationFrameHost", "SearchHost", "StartMenuExperienceHost", "ShellExperienceHost", "LockApp", "LogonUI", "powerpnt", "Discord", "Spotify", "Code", "devenv", "steam", "steamwebhelper", "wallpaper32", "wallpaper64", "EpicGamesLauncher", "EpicWebHelper", "RiotClientServices", "RiotClientUx", "Riot Client", "LeagueClientUx", "LeagueClient", "Medal", "Photos", "WindowsTerminal", "mstsc", "Moonlight", "MinecraftLauncher"];

    private static Timer? _t;
    private static int _busy;
    private static readonly object Turn = new();
    private static bool _stopped;
    /// <summary>Game whose settings are in force, null outside a session.</summary>
    private static string? _session;
    private static readonly HashSet<uint> Games = [];
    private static readonly List<string> Closed = [];

    /// <summary>Process of the game in front right now, 0 when there is none.</summary>
    public static uint ForegroundGame { get; private set; }
    public static IntPtr ForegroundWindow { get; private set; }
    public static string? Playing { get; private set; }
    public static event Action? Changed;

    public static void Start()
    {
        RestorePlan(); Priorities.Restore();
        _t ??= new Timer(_ => { if (Interlocked.Exchange(ref _busy, 1) == 0) try { lock (Turn) if (!_stopped) Tick(); } catch { } finally { _busy = 0; } }, null, 1000, 1500);
    }
    /// <summary>Waits for the check in progress: it could otherwise put the game's power plan on right after this took it off.</summary>
    public static void Stop() { _stopped = true; _t?.Dispose(); _t = null; lock (Turn) EndSession(); }

    public static bool LooksLikeGame(string path, bool fullscreen)
    {
        var name = Path.GetFileNameWithoutExtension(path);
        if (NotGames.Contains(name, StringComparer.OrdinalIgnoreCase) || Ignored(path)) return false;
        return fullscreen || Folders.Any(f => path.Contains(f, StringComparison.OrdinalIgnoreCase));
    }
    private static bool Ignored(string? path) => path != null && Settings.Current.NotGames.Contains(path, StringComparer.OrdinalIgnoreCase);
    /// <summary>The session lasts from the first game to the last one, whichever is in front. True when it just ended.</summary>
    internal static bool Track(HashSet<uint> games, uint front, Func<uint, bool> alive)
    {
        var had = games.Count > 0;
        if (front != 0) games.Add(front);
        games.RemoveWhere(p => p != front && !alive(p));
        return had && games.Count == 0;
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
        var end = Track(Games, ForegroundGame, p => Alive(p) && !Ignored(Native.ProcessPath(p)));
        // a launcher taken for a game, then the game itself: the one in front decides
        if (game && Settings.Current.GameMode && !string.Equals(path, _session, StringComparison.OrdinalIgnoreCase)) { BeginSession(path!); _session = path; } // in this order: an error is tried again at the next check
        if (end) { Playing = null; EndSession(); }
        if (before != (ForegroundGame, Playing)) Changed?.Invoke();
    }
    private static bool Alive(uint pid) { try { using var p = Process.GetProcessById((int)pid); return true; } catch (ArgumentException) { return false; } }

    internal static GameProfile ProfileFor(Settings s, string path) => s.Profiles.FirstOrDefault(p => p.Key.Equals(path, StringComparison.OrdinalIgnoreCase)).Value ?? new() { Plan = s.GamePlan, Close = s.CloseInGame.ToList() };
    internal static void BeginSession(string path)
    {
        var s = Settings.Current; var p0 = ProfileFor(s, path);
        if (p0.Plan == BoostPlan.Choice) { if (PowerPlans.Active() != BoostPlan.Id) { RestorePlan(); if (!BoostPlan.OnBattery && PowerPlans.Active() is { } own && own != BoostPlan.Id) Use(own, BoostPlan.Id, () => BoostPlan.Create(own)); } }
        else
        {
            RestorePlan();
            if (Guid.TryParse(p0.Plan, out var plan) && PowerPlans.Active() is { } now && now != plan) Use(now, plan, () => true);
        }
        Priorities.Lower(s.SlowInGame, path);
        foreach (var exe in p0.Close)
            foreach (var p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(exe)))
                using (p)
                {
                    // Asked politely: an application with unsaved work can still show its question.
                    if (string.Equals(Native.ProcessPath((uint)p.Id), exe, StringComparison.OrdinalIgnoreCase) && p.CloseMainWindow() && !Closed.Contains(exe)) Closed.Add(exe);
                }
    }
    /// <summary>The way back is on disk before the plan changes.</summary>
    private static void Use(Guid now, Guid plan, Func<bool> ready)
    {
        var s = Settings.Current; if (s.PlanToRestore != "") return; // the previous return has not worked yet
        s.PlanToRestore = now.ToString(); s.PlanInGame = plan.ToString(); Settings.Save();
        if (!ready() || !PowerPlans.Set(plan)) RestorePlan();
    }
    internal static void EndSession()
    {
        _session = null;
        RestorePlan(); Priorities.Restore();
        if (Settings.Current.Reopen) foreach (var exe in Closed.Where(File.Exists)) Sys.Open(exe);
        Closed.Clear();
    }
    internal static void RestorePlan()
    {
        var s = Settings.Current; var active = PowerPlans.Active();
        if (Guid.TryParse(s.PlanToRestore, out var g))
        {
            // changed by the person or another program during the game: that choice stays
            if (!Guid.TryParse(s.PlanInGame, out var ours) || active == ours)
                if (!PowerPlans.Set(g) && PowerPlans.List().Any(p => p.id == g)) return; // refused for now: tried again at the next session or start
        }
        BoostPlan.Leave();
        if (s.PlanToRestore != "" || s.PlanInGame != "") { s.PlanToRestore = s.PlanInGame = ""; Settings.Save(); }
    }
}
