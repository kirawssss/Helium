using System;
using System.Globalization;
using System.Windows.Media;

namespace Helium.Custom;

public static class Hue
{
    public static bool TryParse(string? s, out Color c)
    {
        c = default;
        s = s?.Trim().TrimStart('#');
        if (s is not { Length: 6 } || !uint.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var v)) return false;
        c = Color.FromRgb((byte)(v >> 16), (byte)(v >> 8), (byte)v);
        return true;
    }
    public static Color Parse(string s) => TryParse(s, out var c) ? c : Color.FromRgb(0xFF, 0x9E, 0x7A);
    public static string Hex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";
    /// <summary>COLORREF, 0x00BBGGRR.</summary>
    public static int Ref(Color c) => c.R | c.G << 8 | c.B << 16;
    public static int Abgr(Color c) => unchecked((int)0xFF000000) | Ref(c);
    public static Color Mix(Color a, Color b, double t) => Color.FromRgb((byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));
}
