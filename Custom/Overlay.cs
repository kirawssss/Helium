using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using Helium.Core;

namespace Helium.Custom;

/// <summary>The readout itself, used by the overlay windows and by the preview in the page.</summary>
public sealed class Readout : Border
{
    private readonly Dictionary<string, TextBlock> _v = [];
    private readonly Panel _p;

    public Readout(OverlayConfig c)
    {
        CornerRadius = new CornerRadius(7); Padding = new Thickness(11, 7, 11, 8);
        Background = new SolidColorBrush(Color.FromArgb((byte)(255 * Math.Clamp(c.Background, 0, 1)), 14, 10, 12));
        LayoutTransform = new ScaleTransform(c.Scale, c.Scale);
        _p = c.Column ? new StackPanel() : new StackPanel { Orientation = Orientation.Horizontal };
        Child = _p;
        var accent = new SolidColorBrush(Hue.Parse(c.Color)); accent.Freeze();
        void Add(bool on, string id, string label)
        {
            if (!on) return;
            var g = new Grid { Margin = c.Column ? new Thickness(0, 1, 0, 1) : new Thickness(_p.Children.Count == 0 ? 0 : 16, 0, 0, 0), MinWidth = c.Column ? 104 : 0 };
            g.ColumnDefinitions.Add(new() { Width = GridLength.Auto }); g.ColumnDefinitions.Add(new());
            g.Children.Add(new TextBlock { Text = Ui.T(label), FontFamily = Ui.Num, FontSize = 12, Foreground = accent, Margin = new Thickness(0, 0, 9, 0), VerticalAlignment = VerticalAlignment.Center });
            var v = new TextBlock { Text = "–", FontFamily = Ui.Num, FontSize = 15, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(v, 1); g.Children.Add(v);
            _p.Children.Add(g); _v[id] = v;
        }
        Add(c.Fps, "fps", "FPS"); Add(c.Low, "low", "1 % bas"); Add(c.Gpu, "gpu", "GPU"); Add(c.GpuTemp, "temp", "GPU °C"); Add(c.Vram, "vram", "VRAM");
        Add(c.Cpu, "cpu", "CPU"); Add(c.Ram, "ram", "RAM"); Add(c.Clock, "clock", "Heure");
    }
    private void Put(string id, string t) { if (_v.TryGetValue(id, out var b) && b.Text != t) b.Text = t; }
    public void Show(Sample s, string fps)
    {
        var fr = Ui.Culture;
        var f = fps.Split('|');
        Put("fps", f.Length == 2 ? f[0] : "–"); Put("low", f.Length == 2 ? f[1] : "–");
        Put("gpu", s.Gpu is { } g ? Ui.T($"{g:0} %") : "–"); Put("temp", s.GpuTemp is { } t ? $"{t:0}" : "–");
        Put("vram", s.VramGb is { } v ? Ui.T(v.ToString("0.0", fr) + " Go") : "–"); Put("cpu", Ui.T($"{s.Cpu:0} %")); Put("ram", Ui.T(s.RamUsedGb.ToString("0.0", fr) + " Go"));
        Put("clock", DateTime.Now.ToString(Lang.En ? "t" : "HH:mm", fr));
    }
}

public static class Overlays
{
    private sealed class Win : Window
    {
        private readonly bool _desk;
        public Win(bool desk)
        {
            _desk = desk;
            WindowStyle = System.Windows.WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent; Topmost = !desk; ShowInTaskbar = false; ShowActivated = false; IsHitTestVisible = false;
            ResizeMode = ResizeMode.NoResize; SizeToContent = SizeToContent.WidthAndHeight; Title = "Helium Overlay";
        }
        protected override void OnSourceInitialized(EventArgs e) { base.OnSourceInitialized(e); ClickThrough.Make(this); }
        public void Place(Native.RECT area, int corner)
        {
            var h = new WindowInteropHelper(this).Handle;
            Native.GetWindowRect(h, out var me);
            const int m = 18;
            int x = corner is 0 or 2 ? area.Left + m : area.Right - me.Width - m, y = corner is 0 or 1 ? area.Top + m : area.Bottom - me.Height - m;
            if (_desk || me.Left != x || me.Top != y) Native.SetWindowPos(h, (IntPtr)(_desk ? 1 : -1), x, y, 0, 0, Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
        }
    }

    private static Win? _game, _desk;
    private static Readout? _gameR, _deskR;
    private static bool _listening;
    private static int _asking;
    private static string _fps = "";

    /// <summary>Rebuilds the overlays from the settings.</summary>
    public static void Update()
    {
        var s = Settings.Current;
        _game?.Close(); _game = null; _desk?.Close(); _desk = null; _gameR = _deskR = null;
        if (s.GameOverlay.Enabled) { _gameR = new(s.GameOverlay); _game = new(false) { Content = _gameR }; }
        if (s.DeskOverlay.Enabled) { _deskR = new(s.DeskOverlay); _desk = new(true) { Content = _deskR }; _desk.Show(); }
        var need = _game != null || _desk != null;
        if (need && !_listening) Monitor.Updated += OnSample;
        if (!need && _listening) Monitor.Updated -= OnSample;
        _listening = need;
        if (Monitor.Last is { } l) Paint(l);
        if (!(s.GameOverlay is { Enabled: true } g && (g.Fps || g.Low)) && Elevated.Connected && Bench.State == Bench.Step.Idle) _ = Elevated.Call("fpsstop");
    }
    public static void Close() { if (_listening) Monitor.Updated -= OnSample; _listening = false; _game?.Close(); _desk?.Close(); }

    private static async void OnSample(Sample s)
    {
        var g = Settings.Current.GameOverlay;
        if (g.Enabled && (g.Fps || g.Low) && GameWatcher.ForegroundGame != 0 && Elevated.Connected && System.Threading.Interlocked.Exchange(ref _asking, 1) == 0)
        {
            try { _fps = await Elevated.Call("fps", GameWatcher.ForegroundGame.ToString()); } catch { _fps = ""; } finally { _asking = 0; }
        }
        else if (GameWatcher.ForegroundGame == 0) _fps = "";
        _ = Application.Current?.Dispatcher.InvokeAsync(() => Paint(s));
    }
    private static void Paint(Sample s)
    {
        if (_game != null)
        {
            var h = GameWatcher.ForegroundWindow;
            if (h == IntPtr.Zero) { if (_game.IsVisible) _game.Hide(); }
            else
            {
                _gameR!.Show(s, _fps);
                if (!_game.IsVisible) _game.Show();
                if (Native.GetWindowRect(h, out var r)) _game.Place(r, Settings.Current.GameOverlay.Corner);
            }
        }
        if (_desk != null)
        {
            _deskR!.Show(s, "");
            var all = System.Windows.Forms.Screen.AllScreens;
            var b = all[Math.Clamp(Settings.Current.DeskOverlay.Screen, 0, all.Length - 1)].WorkingArea;
            _desk.Place(new() { Left = b.Left, Top = b.Top, Right = b.Right, Bottom = b.Bottom }, Settings.Current.DeskOverlay.Corner);
        }
    }
}
