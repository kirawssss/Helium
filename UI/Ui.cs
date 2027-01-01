using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Helium.Core;

namespace Helium;

/// <summary>Small building blocks shared by every page.</summary>
internal static class Ui
{
    public static readonly FontFamily Num = new("Bahnschrift, Segoe UI");
    public static readonly FontFamily Icons = new("Segoe Fluent Icons, Segoe MDL2 Assets");
    public static System.Globalization.CultureInfo Culture => Lang.Culture;
    public static string T(string s) => Lang.T(s);
    public static Brush Res(string k) => (Brush)Application.Current.Resources[k];

    public static TextBlock Text(string s, double size = 14, string brush = "Ink", double top = 0, bool bold = false) =>
        new() { Text = T(s), FontSize = size, Foreground = Res(brush), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, top, 0, 0), FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal };
    public static TextBlock Icon(string g, double size = 16, string? key = null) { var t = new TextBlock { Text = g, FontFamily = Icons, FontSize = size, VerticalAlignment = VerticalAlignment.Center, Foreground = Res("Soft") }; if (key != null) t.SetResourceReference(TextBlock.ForegroundProperty, key); return t; }

    public static Button Btn(string s, Func<Task> act, string style = "")
    {
        var b = new Button { Content = T(s), VerticalAlignment = VerticalAlignment.Center };
        if (style != "") b.Style = (Style)Application.Current.Resources[style];
        b.Click += async (_, _) => { b.IsEnabled = false; try { await Guard(act); } finally { b.IsEnabled = true; } };
        return b;
    }
    public static Button Btn(string s, Action act, string style = "") => Btn(s, () => { act(); return Task.CompletedTask; }, style);

    /// <summary>Runs an action and tells the person in plain words when it fails.</summary>
    public static async Task<bool> Guard(Func<Task> act)
    {
        try { await act(); return true; }
        catch (Exception e) { Shell.Current?.Toast(e is UnauthorizedAccessException ? "Windows a refusé cette modification." : e.Message); return false; }
    }

    public static StackPanel Across(params UIElement[] c)
    {
        var p = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var x in c) { if (p.Children.Count > 0 && x is FrameworkElement f) f.Margin = new Thickness(9, 0, 0, 0); p.Children.Add(x); }
        return p;
    }

    public static Border Chip(string s, bool strong = false)
    {
        var t = new TextBlock { Text = T(s), FontSize = 11.5, Foreground = Res("Soft") };
        if (strong) t.SetResourceReference(TextBlock.ForegroundProperty, "Accent");
        return new Border { Child = t, CornerRadius = new CornerRadius(5), Background = Res("Panel"), Padding = new Thickness(7, 2, 7, 3), Margin = new Thickness(9, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
    }

    public static Grid Row(string title, string text, UIElement? right = null, params UIElement[] chips)
    {
        var g = new Grid { Margin = new Thickness(18, 13, 18, 14) };
        g.ColumnDefinitions.Add(new()); g.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        var head = new WrapPanel(); head.Children.Add(Text(title, 14.5)); foreach (var c in chips) head.Children.Add(c);
        var left = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 26, 0) };
        left.Children.Add(head);
        if (text != "") left.Children.Add(Text(text, 13, "Soft", 3));
        left.MaxWidth = 640; left.HorizontalAlignment = HorizontalAlignment.Left;
        g.Children.Add(left);
        if (right != null) { if (right is FrameworkElement f) f.VerticalAlignment = VerticalAlignment.Center; Grid.SetColumn(right, 1); g.Children.Add(right); if (right is Control ctl) System.Windows.Automation.AutomationProperties.SetName(ctl, ctl is Button { Content: string verb } ? T($"{verb} : {title}") : T(title)); }
        return g;
    }
    public static TextBlock RowText(Grid row) => ((StackPanel)row.Children[0]).Children.OfType<TextBlock>().Last();

    /// <summary>Rows on one surface, separated by hairlines.</summary>
    public static Border List(IEnumerable<UIElement> rows)
    {
        var p = new StackPanel();
        foreach (var r in rows) { if (p.Children.Count > 0) p.Children.Add(new Border { Height = 1, Background = Res("Line"), Margin = new Thickness(18, 0, 18, 0) }); p.Children.Add(r); }
        return new Border { Child = p, Background = Res("Panel"), CornerRadius = new CornerRadius(14) };
    }
    public static Border List(params UIElement[] rows) => List((IEnumerable<UIElement>)rows);
    public static TextBlock Head(string s) => new() { Text = T(s), FontFamily = Num, FontSize = 19, Foreground = Res("Ink"), Margin = new Thickness(2, 30, 0, 11) };

    public static CheckBox Switch(bool on, Func<bool, Task> act)
    {
        var c = new CheckBox { IsChecked = on };
        // Checked and Unchecked rather than Click: screen readers toggle without clicking
        bool quiet = false;
        async void Flip(object o, RoutedEventArgs e)
        {
            if (quiet) return;
            var v = c.IsChecked == true; c.IsEnabled = false;
            if (!await Guard(() => act(v))) { quiet = true; c.IsChecked = !v; quiet = false; }
            c.IsEnabled = true;
        }
        c.Checked += Flip; c.Unchecked += Flip;
        return c;
    }
    public static CheckBox Switch(bool on, Action<bool> act) => Switch(on, v => { act(v); return Task.CompletedTask; });

    public static ComboBox Choice(IEnumerable<string> items, int sel, Func<int, Task> act)
    {
        var c = new ComboBox { ItemsSource = items.Select(T).ToList(), SelectedIndex = sel };
        bool quiet = false; int last = sel;
        c.SelectionChanged += async (_, _) =>
        {
            if (quiet || c.SelectedIndex < 0) return;
            c.IsEnabled = false;
            if (await Guard(() => act(c.SelectedIndex))) last = c.SelectedIndex; else { quiet = true; c.SelectedIndex = last; quiet = false; }
            c.IsEnabled = true;
        };
        return c;
    }
    public static ComboBox Choice(IEnumerable<string> items, int sel, Action<int> act) => Choice(items, sel, i => { act(i); return Task.CompletedTask; });

    public static StackPanel Slide(double min, double max, double v, double step, Func<double, string> fmt, Action<double> act)
    {
        var t = new TextBlock { Text = T(fmt(v)), FontFamily = Num, FontSize = 14, Foreground = Res("Ink"), Width = 58, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        var s = new Slider { Minimum = min, Maximum = max, Value = v, SmallChange = step, LargeChange = step * 5, TickFrequency = step, IsSnapToTickEnabled = true };
        s.ValueChanged += (_, e) => { t.Text = T(fmt(e.NewValue)); act(e.NewValue); };
        return Across(s, t);
    }

    /// <summary>Hex field with a swatch that opens the color picker of Windows.</summary>
    public static StackPanel ColorField(string hex, Action<string> act)
    {
        var sw = new Button { Width = 34, Height = 34, Background = new SolidColorBrush(Custom.Hue.Parse(hex)), ToolTip = T("Choisir une couleur") };
        System.Windows.Automation.AutomationProperties.SetName(sw, T("Choisir une couleur"));
        var tb = new TextBox { Text = hex, Width = 96, FontFamily = Num };
        void Set(string h) { sw.Background = new SolidColorBrush(Custom.Hue.Parse(h)); act(h); }
        tb.LostKeyboardFocus += (_, _) => { if (Custom.Hue.TryParse(tb.Text, out var c)) { tb.Text = Custom.Hue.Hex(c); Set(tb.Text); } else tb.Text = hex; };
        tb.KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Enter) sw.Focus(); };
        sw.Click += (_, _) =>
        {
            var c = Custom.Hue.TryParse(tb.Text, out var x) ? x : Custom.Hue.Parse(hex);
            using var d = new System.Windows.Forms.ColorDialog { FullOpen = true, Color = System.Drawing.Color.FromArgb(c.R, c.G, c.B) };
            if (d.ShowDialog() == System.Windows.Forms.DialogResult.OK) { tb.Text = $"#{d.Color.R:X2}{d.Color.G:X2}{d.Color.B:X2}"; Set(tb.Text); }
        };
        return Across(sw, tb);
    }
}

/// <summary>Load over the last minute, drawn like an emission spectrum: each second is a line, brighter and taller with the load.</summary>
internal sealed class Spectrum : FrameworkElement
{
    private readonly Queue<double> _v = new();
    public const int Count = 90;
    public Spectrum() { Height = 64; SnapsToDevicePixels = true; }
    public void Push(double v) { _v.Enqueue(Math.Clamp(v, 0, 100)); while (_v.Count > Count) _v.Dequeue(); InvalidateVisual(); }
    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(150, 5, 3, 4)), null, new Rect(RenderSize), 8, 8);
        if (TryFindResource("Accent") is not SolidColorBrush a || TryFindResource("Accent2") is not SolidColorBrush b) return;
        double step = (ActualWidth - 16) / Count; int i = Count - _v.Count;
        foreach (var v in _v)
        {
            var c = Custom.Hue.Mix(b.Color, a.Color, v / 100);
            var h = 6 + (ActualHeight - 20) * v / 100;
            dc.DrawRectangle(new SolidColorBrush(Color.FromArgb((byte)(70 + 185 * v / 100), c.R, c.G, c.B)), null, new Rect(8 + i * step, (ActualHeight - h) / 2, Math.Max(1.5, step * .42), h));
            i++;
        }
    }
}
