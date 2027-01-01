using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Helium.Core;

namespace Helium.Custom;

/// <summary>Borders, corners and title bar material of every window, through the public window manager attributes.</summary>
public static class WindowStyler
{
    private static Native.WinEventProc? _cb;
    private static readonly List<IntPtr> Hooks = [];
    private static IntPtr _active;

    public static void Update()
    {
        if (!Settings.Current.Windows.Enabled) { if (_cb != null) Stop(); return; }
        if (_cb == null)
        {
            _cb = OnEvent;
            Hooks.Add(Native.SetWinEventHook(3, 3, IntPtr.Zero, _cb, 0, 0, 0));           // foreground
            Hooks.Add(Native.SetWinEventHook(0x8002, 0x8002, IntPtr.Zero, _cb, 0, 0, 0)); // shown
        }
        _active = Native.GetForegroundWindow();
        All(h => Style(h, h == _active));
    }
    public static void Stop()
    {
        foreach (var h in Hooks) Native.UnhookWinEvent(h);
        Hooks.Clear(); _cb = null;
        All(h => { Set(h, 34, -1); Set(h, 33, 0); Set(h, 38, 0); });
    }
    private static void OnEvent(IntPtr hook, uint ev, IntPtr h, int obj, int child, uint t, uint time)
    {
        if (obj != 0 || child != 0) return;
        if (ev == 3)
        {
            var old = _active; _active = h;
            if (old != IntPtr.Zero && old != h && Eligible(old)) Style(old, false);
            if (Eligible(h)) Style(h, true);
        }
        else if (Eligible(h)) Style(h, h == _active);
    }
    private static void All(Action<IntPtr> a) => Native.EnumWindows((h, _) => { if (Eligible(h)) a(h); return true; }, IntPtr.Zero);
    private static bool Eligible(IntPtr h)
    {
        if (!Native.IsWindowVisible(h)) return false;
        var st = (long)Native.GetWindowLongPtr(h, Native.GWL_STYLE);
        return (st & Native.WS_CHILD) == 0 && (st & (Native.WS_CAPTION | Native.WS_THICKFRAME)) != 0 && ((long)Native.GetWindowLongPtr(h, Native.GWL_EXSTYLE) & Native.WS_EX_TOOLWINDOW) == 0;
    }
    private static void Style(IntPtr h, bool active)
    {
        var s = Settings.Current.Windows;
        Set(h, 34, s.Border switch { 0 => -1, 1 => -2, _ => Hue.Ref(Hue.Parse(active ? s.Active : s.Inactive)) });
        Set(h, 33, s.Corner);
        Set(h, 38, s.Backdrop);
    }
    private static void Set(IntPtr h, int attr, int v) => Native.DwmSetWindowAttribute(h, attr, ref v, 4);
}

public static class Zones
{
    public sealed record Layout(string Id, string Name, Rect[] Areas);
    private static Rect[] Split(bool rows, params double[] parts)
    {
        double at = 0;
        return parts.Select(p => { var r = rows ? new Rect(0, at, 1, p) : new Rect(at, 0, p, 1); at += p; return r; }).ToArray();
    }
    public static readonly Layout[] Layouts =
    [
        new("half", "Moitiés", Split(false, .5, .5)),
        new("main", "Grande à gauche", [new(0, 0, .66, 1), new(.66, 0, .34, .5), new(.66, .5, .34, .5)]),
        new("center", "Grande au centre", Split(false, .22, .56, .22)),
        new("thirds", "Tiers", Split(false, 1 / 3.0, 1 / 3.0, 1 / 3.0)),
        new("grid", "Quarts", [new(0, 0, .5, .5), new(.5, 0, .5, .5), new(0, .5, .5, .5), new(.5, .5, .5, .5)]),
        new("rows2", "Deux étages", Split(true, .5, .5)),
        new("rows3", "Trois étages", Split(true, 1 / 3.0, 1 / 3.0, 1 / 3.0)),
        new("video", "Vidéo et discussion", Split(true, .36, .64)),
    ];

    private static Native.WinEventProc? _cb;
    private static IntPtr _hook;
    private static HwndSource? _keys;
    private static ZoneOverlay? _overlay;
    private static DispatcherTimer? _timer;
    private static IntPtr _dragged;

    /// <summary>Shortcuts another application already owns, for the page to say so.</summary>
    public static int RefusedKeys { get; private set; }

    internal static Layout For(Native.MONITORINFOEX m) => Layouts.FirstOrDefault(l => Settings.Current.ZoneLayouts.GetValueOrDefault(m.szDevice) == l.Id) ?? (m.rcMonitor.Height > m.rcMonitor.Width ? Layouts[5] : Layouts[0]);

    public static void Update()
    {
        if (!Settings.Current.Zones) { Stop(); return; }
        if (_cb != null) return;
        _cb = (_, ev, h, _, _, _, _) => { if (ev == 10) Begin(h); else End(); };
        _hook = Native.SetWinEventHook(10, 11, IntPtr.Zero, _cb, 0, 0, 0);
        _keys = new HwndSource(new HwndSourceParameters("HeliumKeys") { ParentWindow = (IntPtr)(-3) });
        _keys.AddHook((IntPtr h, int msg, IntPtr w, IntPtr l, ref bool done) => { if (msg == 0x312) { SendTo(Native.GetForegroundWindow(), (int)w - 1); done = true; } return IntPtr.Zero; });
        RefusedKeys = 0;
        for (int i = 1; i <= 9; i++) if (!Native.RegisterHotKey(_keys.Handle, i, 0x4003, (uint)(0x60 + i))) RefusedKeys++;
    }
    public static void Stop()
    {
        if (_cb == null) return;
        End();
        Native.UnhookWinEvent(_hook); _cb = null;
        if (_keys != null) { for (int i = 1; i <= 9; i++) Native.UnregisterHotKey(_keys.Handle, i); _keys.Dispose(); _keys = null; }
        _overlay?.Close(); _overlay = null;
    }

    private static bool Shift => (Native.GetAsyncKeyState(0x10) & 0x8000) != 0;
    private static (Native.MONITORINFOEX mon, int zone) UnderCursor()
    {
        Native.GetCursorPos(out var p);
        var m = Native.MonitorInfo(Native.MonitorFromPoint(p, 2));
        double x = (p.X - m.rcWork.Left) / (double)Math.Max(1, m.rcWork.Width), y = (p.Y - m.rcWork.Top) / (double)Math.Max(1, m.rcWork.Height);
        return (m, Array.FindIndex(For(m).Areas, r => r.Contains(Math.Clamp(x, 0, .9999), Math.Clamp(y, 0, .9999))));
    }
    private static void Begin(IntPtr h)
    {
        _dragged = h;
        _timer ??= new DispatcherTimer(TimeSpan.FromMilliseconds(30), DispatcherPriority.Input, (_, _) => Track(), Dispatcher.CurrentDispatcher);
        _timer.Start();
    }
    private static void Track()
    {
        if (!Shift) { _overlay?.Hide(); return; }
        var (m, z) = UnderCursor();
        (_overlay ??= new ZoneOverlay()).ShowOn(m, For(m), z);
    }
    private static void End()
    {
        _timer?.Stop();
        var h = _dragged; _dragged = IntPtr.Zero;
        _overlay?.Hide();
        if (h == IntPtr.Zero || !Shift) return;
        var (m, z) = UnderCursor();
        if (z >= 0) Place(h, m, For(m).Areas[z]);
    }
    private static void SendTo(IntPtr h, int zone)
    {
        if (h == IntPtr.Zero || h == Native.GetShellWindow()) return;
        var m = Native.MonitorInfo(Native.MonitorFromWindow(h, 2));
        var a = For(m).Areas;
        if (zone < a.Length) Place(h, m, a[zone]);
    }

    /// <summary>Pixels of a zone. The gap is the same between two windows as along the screen edge.</summary>
    internal static Native.RECT Pixels(Native.RECT work, Rect a, int gap)
    {
        double w = work.Width - gap, h = work.Height - gap;
        int l = work.Left + gap + (int)Math.Round(a.X * w), t = work.Top + gap + (int)Math.Round(a.Y * h);
        return new() { Left = l, Top = t, Right = work.Left + (int)Math.Round((a.X + a.Width) * w), Bottom = work.Top + (int)Math.Round((a.Y + a.Height) * h) };
    }
    private static void Place(IntPtr h, Native.MONITORINFOEX m, Rect a)
    {
        if (Native.IsZoomed(h)) Native.ShowWindow(h, 9);
        var r = Pixels(m.rcWork, a, Settings.Current.ZoneGap);
        for (int pass = 0; pass < 2; pass++) // the second pass corrects the invisible border after a change of screen scale
        {
            Native.GetWindowRect(h, out var o);
            var f = Native.DwmGetWindowAttribute(h, 9, out Native.RECT v, 16) == 0 ? v : o;
            Native.SetWindowPos(h, IntPtr.Zero, r.Left - (f.Left - o.Left), r.Top - (f.Top - o.Top), r.Width + (f.Left - o.Left) + (o.Right - f.Right), r.Height + (f.Top - o.Top) + (o.Bottom - f.Bottom), Native.SWP_NOZORDER | Native.SWP_NOACTIVATE);
        }
    }
}

internal sealed class ZoneOverlay : Window
{
    private readonly Canvas _c = new();
    private string _shown = "";
    public ZoneOverlay()
    {
        WindowStyle = System.Windows.WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent; Topmost = true; ShowInTaskbar = false; ShowActivated = false; IsHitTestVisible = false;
        ResizeMode = ResizeMode.NoResize; Content = _c; Left = Top = 0; Width = Height = 10;
        SizeChanged += (_, _) => _shown = "";
    }
    protected override void OnSourceInitialized(EventArgs e) { base.OnSourceInitialized(e); ClickThrough.Make(this); }
    public void ShowOn(Native.MONITORINFOEX m, Zones.Layout l, int hot)
    {
        if (!IsVisible) Show();
        var w = m.rcWork;
        Native.SetWindowPos(new WindowInteropHelper(this).Handle, (IntPtr)(-1), w.Left, w.Top, w.Width, w.Height, Native.SWP_NOACTIVATE);
        var key = m.szDevice + l.Id + hot + ActualWidth;
        if (key == _shown) return;
        _shown = key;
        _c.Children.Clear();
        var c = Hue.Parse(Settings.Current.Windows.Active);
        double k = w.Width / Math.Max(1, ActualWidth);
        for (int i = 0; i < l.Areas.Length; i++)
        {
            var p = Zones.Pixels(w, l.Areas[i], Settings.Current.ZoneGap);
            var r = new Rectangle { Width = Math.Max(1, p.Width / k), Height = Math.Max(1, p.Height / k), RadiusX = 8, RadiusY = 8, StrokeThickness = i == hot ? 2 : 1, Stroke = new SolidColorBrush(Color.FromArgb(i == hot ? (byte)255 : (byte)110, c.R, c.G, c.B)), Fill = new SolidColorBrush(i == hot ? Color.FromArgb(90, c.R, c.G, c.B) : Color.FromArgb(70, 18, 13, 16)) };
            Canvas.SetLeft(r, (p.Left - w.Left) / k); Canvas.SetTop(r, (p.Top - w.Top) / k);
            _c.Children.Add(r);
        }
    }
}

internal static class ClickThrough
{
    public static void Make(Window w)
    {
        var h = new WindowInteropHelper(w).Handle;
        var ex = (long)Native.GetWindowLongPtr(h, Native.GWL_EXSTYLE);
        Native.SetWindowLongPtr(h, Native.GWL_EXSTYLE, (IntPtr)(ex | Native.WS_EX_TRANSPARENT | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE | Native.WS_EX_LAYERED));
    }
}
