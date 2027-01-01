using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Helium.Core;

/// <summary>The source texts are French. res/en.txt holds their English version, one "français => English" per line, with {0} where a value goes.</summary>
public static class Lang
{
    public static bool En { get; private set; }
    public static CultureInfo Culture { get; private set; } = CultureInfo.GetCultureInfo("fr-FR");
    private static readonly CultureInfo Windows = CultureInfo.CurrentUICulture, Formats = CultureInfo.CurrentCulture;
    private static readonly Lazy<(Dictionary<string, string> exact, List<(Regex fr, string en)> with)> Table = new(Load);
    /// <summary>French texts that were shown without a translation, for the tests.</summary>
    internal static readonly HashSet<string> Missing = [];

    /// <summary>"fr", "en", or anything else to follow Windows.</summary>
    public static void Use(string choice)
    {
        En = choice == "en" || choice != "fr" && Windows.TwoLetterISOLanguageName != "fr";
        var two = En ? "en" : "fr";
        Culture = Formats.TwoLetterISOLanguageName == two ? Formats : CultureInfo.GetCultureInfo(En ? "en-US" : "fr-FR");
        CultureInfo.CurrentCulture = CultureInfo.DefaultThreadCurrentCulture = Culture;
    }

    private static (Dictionary<string, string>, List<(Regex, string)>) Load()
    {
        var exact = new Dictionary<string, string>(StringComparer.Ordinal); var with = new List<(int len, Regex fr, string en)>();
        foreach (var (fr, en) in Lines())
            if (!fr.Contains("{0}")) exact.Add(fr, en);
            else with.Add((Regex.Replace(fr, @"\{\d\}", "").Length, new Regex("^" + Regex.Replace(Regex.Escape(fr), @"\\\{(\d)}", "(?<v$1>.+?)") + "$", RegexOptions.Singleline | RegexOptions.CultureInvariant), en));
        return (exact, with.OrderByDescending(w => w.len).Select(w => (w.fr, w.en)).ToList()); // the most precise sentence wins
    }
    internal static IEnumerable<(string fr, string en)> Lines()
    {
        using var r = new StreamReader(typeof(Lang).Assembly.GetManifestResourceStream("en.txt")!);
        while (r.ReadLine() is { } l)
        {
            if (l == "" || l[0] == '#') continue;
            var i = l.IndexOf(" => ", StringComparison.Ordinal); yield return (l[..i], l[(i + 4)..]);
        }
    }

    private const char Mark = '\u0001';
    /// <summary>A name given by someone (file, theme, application): shown as it is, even inside a translated sentence. T removes the mark.</summary>
    public static string Raw(string s) => Mark + s;

    public static string T(string s) => Put(s).Replace(Mark.ToString(), "");
    private static string Put(string s)
    {
        if (!En || s.Length == 0 || s[0] == Mark) return s;
        if (Try(s) is { } t) return t;
        lock (Missing) Missing.Add(s);
        return s;
    }
    private static string? Try(string s)
    {
        if (s.Length > 0 && s[0] == Mark) return s;
        if (Table.Value.exact.TryGetValue(s, out var t)) return t;
        foreach (var (fr, en) in Table.Value.with)
            if (fr.Match(s) is { Success: true } m)
                return Regex.Replace(en, @"\{(\d)\}", x => { var v = m.Groups["v" + x.Groups[1].Value].Value; return Try(v) ?? v; });
        return null;
    }

    /// <summary>Release notes carry both languages, the English part under its own heading.</summary>
    internal static string Notes(string body)
    {
        var p = Regex.Split(body.Replace("\r\n", "\n"), @"^## English[ ]*$", RegexOptions.Multiline);
        return Regex.Replace(En && p.Length > 1 ? p[1] : p[0], @"^## Français[ ]*$", "", RegexOptions.Multiline).Trim();
    }
}
