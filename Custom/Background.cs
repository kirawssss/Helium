using System;
using System.Windows.Threading;
using Helium.Core;
using Microsoft.Win32;

namespace Helium.Custom;

/// <summary>What keeps running while Helium sits in the notification area.</summary>
public static class Background
{
    private static DispatcherTimer? _t;
    private static bool? _dark;
    private static IntPtr _bar;

    public static bool Needed { get { var s = Settings.Current; return s.GameMode || s.GameOverlay.Enabled || s.DeskOverlay.Enabled || s.Windows.Enabled || s.Zones || s.DarkSchedule || s.TaskbarOpacity < 100 || Bench.Busy || Pages.AllInPage.Running; } }

    public static void Start()
    {
        GameWatcher.Start(); WindowStyler.Update(); Zones.Update(); Overlays.Update();
        _t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        _t.Tick += (_, _) => Tick(); _t.Start(); Tick();
    }
    public static void Stop() { _t?.Stop(); Overlays.Close(); GameWatcher.Stop(); if (Settings.Current.Windows.Enabled) WindowStyler.Stop(); Zones.Stop(); if (Settings.Current.TaskbarOpacity < 100) Taskbar.Opacity(100); }

    private static void Tick()
    {
        Schedule(false);
        if (Settings.Current.TaskbarOpacity < 100)
        {
            var b = Native.FindWindow("Shell_TrayWnd", null); // a new handle means Explorer restarted
            if (b != _bar) { _bar = b; Taskbar.Opacity(Settings.Current.TaskbarOpacity); }
        }
    }

    public static bool IsDark(TimeOnly now, TimeOnly light, TimeOnly dark) => light < dark ? now < light || now >= dark : now >= dark && now < light;

    public static void SetSchedule(bool on)
    {
        if (on && !Themes.HasModeOrigin) Themes.SaveMode();
        Settings.Current.DarkSchedule = on; Settings.Save();
        Schedule(true);
        if (!on) Themes.RestoreMode();
    }

    /// <summary>Switches only when the period changes, so a manual change holds until the next one.</summary>
    public static void Schedule(bool force)
    {
        var s = Settings.Current;
        if (!s.DarkSchedule) { _dark = null; return; }
        if (!TimeOnly.TryParse(s.LightAt, out var l) || !TimeOnly.TryParse(s.DarkAt, out var d)) return;
        var v = IsDark(TimeOnly.FromDateTime(DateTime.Now), l, d);
        if (v == _dark && !force) return;
        _dark = v; Themes.SetDark(v, v); Themes.Refresh();
    }
}
