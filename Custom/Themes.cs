using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Helium.Core;
using Microsoft.Win32;

namespace Helium.Custom;

public static class Themes
{
    private const string Pers = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
    private const string Dwm = @"Software\Microsoft\Windows\DWM";
    private const string Acc = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Accent";
    private const string Desk = @"Control Panel\Desktop";
    private const string Origin = @"Software\Helium\Origin\Theme";

    public static readonly Theme[] Builtin =
    [
        new() { Name = "Hélium", Accent = "#F08A66", Glow = ["#130C0E", "#FF9E7A", "#B45C8E"] },
        new() { Name = "Néon", Accent = "#F0452E", Glow = ["#140708", "#FF4B2B", "#8E1F2F"] },
        new() { Name = "Argon", Accent = "#5B8DEF", Glow = ["#080C18", "#4F86F7", "#5A3FA8"] },
        new() { Name = "Krypton", Accent = "#4FAE7B", Glow = ["#07120E", "#59C98C", "#2A6F78"] },
        new() { Name = "Xénon", Accent = "#4FA3C7", Glow = ["#071117", "#7FD3F2", "#35608F"] },
        new() { Name = "Radon", Accent = "#C99A2E", Glow = ["#14100A", "#E0B04A", "#7A4A23"] },
        new() { Name = "Papier", Accent = "#B0543A", DarkApps = false, DarkSystem = false, Glow = ["#EFE7DF", "#F4BFA5", "#DCC7D6"] },
        new() { Name = "Brume", Accent = "#4C7396", DarkApps = false, DarkSystem = false, Glow = ["#E3EAF0", "#B5CFE3", "#D3CFE6"] },
    ];

    /// <summary>Name to show: those of Helium's own themes have a translation, those of the person stay as they are.</summary>
    public static string Label(Theme t) => Builtin.Contains(t) ? t.Name : Lang.Raw(t.Name);

    private static IEnumerable<(string path, string name)> Touched() =>
    [
        (Pers, "AppsUseLightTheme"), (Pers, "SystemUsesLightTheme"), (Pers, "EnableTransparency"), (Pers, "ColorPrevalence"),
        (Dwm, "AccentColor"), (Dwm, "ColorizationColor"), (Dwm, "ColorizationAfterglow"), (Dwm, "ColorPrevalence"),
        (Acc, "AccentColorMenu"), (Acc, "StartColorMenu"), (Acc, "AccentPalette"), (Desk, "AutoColorization"),
    ];

    public static bool HasOrigin { get { using var k = Reg.Open(Scope.User, Origin); return k != null; } }

    private static void SaveOrigin()
    {
        if (HasOrigin) return;
        foreach (var (p, n) in Touched()) Reg.Set(Scope.User, Origin, p + "|" + n, Reg.Snapshot(Scope.User, p, n), RegistryValueKind.String);
        // under the evening schedule, the mode in force is not the person's own
        foreach (var n in Modes) if (Reg.Get(Scope.User, ModeOrigin, n) is string own) Reg.Set(Scope.User, Origin, Pers + "|" + n, own, RegistryValueKind.String);
        foreach (var (mon, file) in Wallpaper.Get()) Reg.Set(Scope.User, Origin, "wallpaper|" + mon, file, RegistryValueKind.String);
    }

    /// <summary>Puts back the look found before the first theme.</summary>
    public static void RestoreOrigin()
    {
        using (var k = Reg.Open(Scope.User, Origin))
        {
            if (k == null) return;
            foreach (var (p, n) in Touched()) if (k.GetValue(p + "|" + n) is string s) Reg.Restore(Scope.User, p, n, s);
            if (Reg.Get(Scope.User, Origin, "wallpaperChanged") != null)
                Wallpaper.Put(k.GetValueNames().Where(x => x.StartsWith("wallpaper|")).Select(v => (v["wallpaper|".Length..], k.GetValue(v) as string ?? "")).ToList());
        }
        Reg.DeleteTree(Scope.User, Origin);
        if (HasModeOrigin) SaveMode();
        Refresh();
    }

    /// <summary>The look exactly as it is now, whatever theme it comes from. The returned action puts it back.</summary>
    public static Action Remember(bool wallpaper)
    {
        var vals = Touched().Select(x => (x.path, x.name, s: Reg.Snapshot(Scope.User, x.path, x.name))).ToList();
        var mode = Modes.Select(n => (n, s: Reg.Get(Scope.User, ModeOrigin, n) as string)).ToList();
        var origin = HasOrigin; var changed = Reg.Get(Scope.User, Origin, "wallpaperChanged") != null; var walls = wallpaper ? Wallpaper.Get() : [];
        return () =>
        {
            foreach (var (p, n, s) in vals) Reg.Restore(Scope.User, p, n, s);
            foreach (var (n, s) in mode) if (s != null) Reg.Set(Scope.User, ModeOrigin, n, s, RegistryValueKind.String);
            Wallpaper.Put(walls);
            if (!origin) Reg.DeleteTree(Scope.User, Origin); else if (!changed) Reg.Delete(Scope.User, Origin, "wallpaperChanged");
            Refresh();
        };
    }

    private const string ModeOrigin = @"Software\Helium\Origin\Mode";
    private static readonly string[] Modes = ["AppsUseLightTheme", "SystemUsesLightTheme"];
    public static bool HasModeOrigin { get { using var k = Reg.Open(Scope.User, ModeOrigin); return k != null; } }
    /// <summary>Light or dark as it is now, to come back to when the evening schedule is switched off.</summary>
    public static void SaveMode() { foreach (var n in Modes) Reg.Set(Scope.User, ModeOrigin, n, Reg.Snapshot(Scope.User, Pers, n), RegistryValueKind.String); }
    public static void RestoreMode()
    {
        if (!HasModeOrigin) return;
        foreach (var n in Modes) if (Reg.Get(Scope.User, ModeOrigin, n) is string s) Reg.Restore(Scope.User, Pers, n, s);
        Reg.DeleteTree(Scope.User, ModeOrigin);
        Refresh();
    }

    public static void Apply(Theme t, bool wallpaper)
    {
        SaveOrigin();
        void D(string p, string n, int v) => Reg.Set(Scope.User, p, n, v, RegistryValueKind.DWord);
        var c = Hue.Parse(t.Accent);
        SetDark(t.DarkApps, t.DarkSystem);
        if (HasModeOrigin) SaveMode(); // a theme picked meanwhile is the new choice
        D(Pers, "EnableTransparency", t.Transparency ? 1 : 0);
        D(Pers, "ColorPrevalence", t.AccentOnBar ? 1 : 0);
        D(Dwm, "ColorPrevalence", t.AccentOnTitles ? 1 : 0);
        D(Dwm, "AccentColor", Hue.Abgr(c));
        var argb = unchecked((int)0xC4000000) | c.R << 16 | c.G << 8 | c.B;
        D(Dwm, "ColorizationColor", argb); D(Dwm, "ColorizationAfterglow", argb);
        Reg.Set(Scope.User, Desk, "AutoColorization", "0", RegistryValueKind.String);
        var pal = Palette(c);
        Reg.Set(Scope.User, Acc, "AccentPalette", pal.SelectMany(x => new byte[] { x.R, x.G, x.B, 0 }).ToArray(), RegistryValueKind.Binary);
        D(Acc, "AccentColorMenu", Hue.Abgr(c)); D(Acc, "StartColorMenu", Hue.Abgr(pal[4]));
        if (wallpaper)
        {
            D(Origin, "wallpaperChanged", 1);
            foreach (var (mon, size) in Wallpaper.Monitors()) Wallpaper.Set(mon, Render(t, size.w, size.h));
        }
        Refresh();
    }

    public static void SetDark(bool apps, bool system)
    {
        Reg.Set(Scope.User, Pers, "AppsUseLightTheme", apps ? 0 : 1, RegistryValueKind.DWord);
        Reg.Set(Scope.User, Pers, "SystemUsesLightTheme", system ? 0 : 1, RegistryValueKind.DWord);
    }
    public static void Refresh()
    {
        if (Reg.TestRoot != null) return;
        Native.Broadcast("ImmersiveColorSet");
        Native.Broadcast("WindowsThemeElement");
    }

    /// <summary>Lightest to darkest around the accent (index 3), plus Windows' eighth entry.</summary>
    public static Color[] Palette(Color c) =>
    [
        Hue.Mix(c, Colors.White, .6), Hue.Mix(c, Colors.White, .4), Hue.Mix(c, Colors.White, .2), c,
        Hue.Mix(c, Colors.Black, .2), Hue.Mix(c, Colors.Black, .4), Hue.Mix(c, Colors.Black, .6), Color.FromRgb(0xF7, 0x63, 0x0C)
    ];

    public static Theme Capture(string name)
    {
        var v = Reg.GetInt(Scope.User, Dwm, "AccentColor", unchecked((int)0xFFD47800));
        var accent = Hue.Hex(Color.FromRgb((byte)v, (byte)(v >> 8), (byte)(v >> 16)));
        var dark = Reg.GetInt(Scope.User, Pers, "AppsUseLightTheme", 1) == 0;
        return new()
        {
            Name = name, Accent = accent, DarkApps = dark,
            DarkSystem = Reg.GetInt(Scope.User, Pers, "SystemUsesLightTheme", 1) == 0,
            Transparency = Reg.GetInt(Scope.User, Pers, "EnableTransparency", 1) == 1,
            AccentOnBar = Reg.GetInt(Scope.User, Pers, "ColorPrevalence", 0) == 1,
            AccentOnTitles = Reg.GetInt(Scope.User, Dwm, "ColorPrevalence", 0) == 1,
            Glow = GlowFor(accent, dark),
        };
    }
    public static string[] GlowFor(string accent, bool dark)
    {
        var c = Hue.Parse(accent);
        return dark ? [Hue.Hex(Hue.Mix(c, Color.FromRgb(8, 7, 9), .92)), accent, Hue.Hex(Hue.Mix(c, Color.FromRgb(60, 30, 90), .6))]
                    : [Hue.Hex(Hue.Mix(c, Color.FromRgb(240, 238, 236), .9)), Hue.Hex(Hue.Mix(c, Colors.White, .5)), Hue.Hex(Hue.Mix(c, Color.FromRgb(220, 215, 235), .7))];
    }

    public static void Export(Theme t, string file) => File.WriteAllText(file, JsonSerializer.Serialize(t, Settings.Json));
    /// <summary>A shared theme holds only a name, colors and switches: every field is checked, nothing in it can point to a file.</summary>
    public static Theme Import(string file)
    {
        if (new FileInfo(file).Length > 64 * 1024) throw new InvalidDataException("Ce fichier est trop gros pour être un thème.");
        Theme? t;
        try { t = JsonSerializer.Deserialize<Theme>(File.ReadAllText(file)); } catch (JsonException) { t = null; }
        if (t == null || !Hue.TryParse(t.Accent, out _) || t.Glow is not { Length: 3 } || !t.Glow.All(g => Hue.TryParse(g, out _))) throw new InvalidDataException("Ce fichier n'est pas un thème Helium.");
        t.Name = string.IsNullOrWhiteSpace(t.Name) ? "Thème importé" : t.Name.Trim()[..Math.Min(40, t.Name.Trim().Length)];
        return t;
    }

    public static DrawingImage Preview(Theme t, double w, double h) => new(Paint(t, w, h));
    private static DrawingGroup Paint(Theme t, double w, double h)
    {
        Color b = Hue.Parse(t.Glow[0]), g1 = Hue.Parse(t.Glow[1]), g2 = Hue.Parse(t.Glow[2]);
        var d = new DrawingGroup { ClipGeometry = new RectangleGeometry(new Rect(0, 0, w, h)) };
        using var dc = d.Open();
        dc.DrawRectangle(new SolidColorBrush(b), null, new Rect(0, 0, w, h));
        void Glow(Color c, double x, double y, double r, byte a)
        {
            var br = new RadialGradientBrush();
            // eased falloff: a plain two-stop gradient leaves a visible ring on a dark screen
            foreach (var (o, k) in new[] { (0.0, 1.0), (.25, .72), (.5, .36), (.75, .1), (1.0, 0.0) }) br.GradientStops.Add(new(Color.FromArgb((byte)(a * k), c.R, c.G, c.B), o));
            dc.DrawEllipse(br, null, new Point(x * w, y * h), r * Math.Max(w, h), r * Math.Max(w, h));
        }
        Glow(g2, .12, .95, .62, 190);
        Glow(g1, .82, .18, .5, 200);
        Glow(Hue.Mix(g1, Colors.White, .45), .86, .1, .2, 110);
        return d;
    }
    private static string Render(Theme t, int w, int h)
    {
        var v = new DrawingVisual();
        using (var dc = v.RenderOpen())
        {
            dc.DrawDrawing(Paint(t, w, h));
            // fine grain: hides the banding of large dark gradients
            var px = new byte[256 * 256 * 4]; var rnd = new Random(7);
            for (int i = 0; i < px.Length; i += 4) { var n = (byte)rnd.Next(256); px[i] = px[i + 1] = px[i + 2] = n; px[i + 3] = 255; }
            var noise = BitmapSource.Create(256, 256, 96, 96, PixelFormats.Bgra32, null, px, 1024);
            dc.PushOpacity(.02);
            dc.DrawRectangle(new ImageBrush(noise) { TileMode = TileMode.Tile, Viewport = new Rect(0, 0, 256, 256), ViewportUnits = BrushMappingMode.Absolute }, null, new Rect(0, 0, w, h));
        }
        var bmp = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32); bmp.Render(v);
        var dir = Path.Combine(Settings.Dir, "fonds"); Directory.CreateDirectory(dir);
        var safe = string.Concat(t.Name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
        var file = Path.Combine(dir, $"{safe}-{w}x{h}-{t.Glow[1].TrimStart('#')}.png");
        var enc = new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(bmp));
        using var fs = File.Create(file); enc.Save(fs);
        return file;
    }
}

internal static class Wallpaper
{
    [ComImport, Guid("B92B56A9-8B55-4E14-9A89-0199BBB6F93B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDesktopWallpaper
    {
        void SetWallpaper([MarshalAs(UnmanagedType.LPWStr)] string? monitor, [MarshalAs(UnmanagedType.LPWStr)] string file);
        [return: MarshalAs(UnmanagedType.LPWStr)] string GetWallpaper([MarshalAs(UnmanagedType.LPWStr)] string? monitor);
        [return: MarshalAs(UnmanagedType.LPWStr)] string GetMonitorDevicePathAt(uint i);
        uint GetMonitorDevicePathCount();
        Native.RECT GetMonitorRECT([MarshalAs(UnmanagedType.LPWStr)] string monitor);
    }
    private static IDesktopWallpaper Com() => (IDesktopWallpaper)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("C2CF3110-460E-4fc1-B9D0-8A1C0C9CC4BD"))!)!;

    public static List<(string mon, (int w, int h) size)> Monitors()
    {
        var d = Com(); var res = new List<(string, (int, int))>();
        for (uint i = 0; i < d.GetMonitorDevicePathCount(); i++)
        {
            var m = d.GetMonitorDevicePathAt(i);
            try { var r = d.GetMonitorRECT(m); if (r.Width > 0) res.Add((m, (r.Width, r.Height))); } catch (COMException) { } // unplugged screen
        }
        return res;
    }
    /// <summary>Picture of each screen, empty for a plain color.</summary>
    public static List<(string mon, string file)> Get()
    {
        var d = Com();
        return Monitors().Select(m => (m.mon, d.GetWallpaper(m.mon) ?? "")).ToList();
    }
    public static void Put(List<(string mon, string file)> l)
    {
        if (l.Count > 0 && l.All(x => x.file == "")) { Native.SystemParametersInfo(0x14, 0, "", 3); return; } // no picture at all: the plain color shows again
        foreach (var (mon, file) in l) if (File.Exists(file)) Set(mon, file);
    }
    public static void Set(string mon, string file) { try { Com().SetWallpaper(mon, file); } catch (COMException) { } }
}
