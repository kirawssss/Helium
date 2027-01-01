using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using Helium.Core;
using Microsoft.Win32;

namespace Helium.Custom;

/// <summary>Remembers registry values before the first change of a feature, and puts them back.</summary>
internal static class OriginStore
{
    public static bool Has(string area) { using var k = Reg.Open(Scope.User, @"Software\Helium\Origin\" + area); return k != null; }
    public static void Save(string area, IEnumerable<(string path, string name)> values)
    {
        if (Has(area)) return;
        Reg.Create(Scope.User, @"Software\Helium\Origin\" + area).Dispose();
        foreach (var (p, n) in values) Reg.Set(Scope.User, @"Software\Helium\Origin\" + area, p + "|" + n, Reg.Snapshot(Scope.User, p, n), RegistryValueKind.String);
    }
    public static void Restore(string area)
    {
        using (var k = Reg.Open(Scope.User, @"Software\Helium\Origin\" + area))
            foreach (var key in k?.GetValueNames() ?? []) { var i = key.LastIndexOf('|'); if (i > 0) Reg.Restore(Scope.User, key[..i], key[(i + 1)..], (string)k!.GetValue(key)!); }
        Reg.DeleteTree(Scope.User, @"Software\Helium\Origin\" + area);
    }
}

public static class Cursors
{
    private const string P = @"Control Panel\Cursors";
    /// <summary>Order used by Windows cursor schemes.</summary>
    private static readonly string[] Roles = ["Arrow", "Help", "AppStarting", "Wait", "Crosshair", "IBeam", "NWPen", "No", "SizeNS", "SizeWE", "SizeNWSE", "SizeNESW", "SizeAll", "UpArrow", "Hand"];
    private static readonly Dictionary<string, string[]> Hints = new()
    {
        ["Arrow"] = ["arrow", "normal", "pointer", "default"], ["Help"] = ["help"], ["AppStarting"] = ["appstarting", "working", "background"], ["Wait"] = ["wait", "busy"],
        ["Crosshair"] = ["cross", "precision"], ["IBeam"] = ["ibeam", "beam", "text"], ["NWPen"] = ["pen", "handwriting"], ["No"] = ["unavailable", "forbidden", "no"],
        ["SizeNS"] = ["sizens", "vertical", "ns"], ["SizeWE"] = ["sizewe", "horizontal", "ew", "we"], ["SizeNWSE"] = ["nwse", "diagonal1", "dgn1"], ["SizeNESW"] = ["nesw", "diagonal2", "dgn2"],
        ["SizeAll"] = ["sizeall", "move"], ["UpArrow"] = ["uparrow", "alternate", "up"], ["Hand"] = ["hand", "link"],
    };
    public static string Dir => Path.Combine(Settings.Dir, "curseurs");
    public static string Current => Reg.Get(Scope.User, P, "") as string ?? "";
    public static bool HasOrigin => OriginStore.Has("Cursors");

    public static List<(string name, string[] files)> Schemes()
    {
        var res = new List<(string, string[])>();
        foreach (var (s, p) in new[] { (Scope.Machine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Control Panel\Cursors\Schemes"), (Scope.User, P + @"\Schemes") })
        {
            using var k = Reg.Open(s, p);
            foreach (var n in k?.GetValueNames() ?? []) if (n != "" && k!.GetValue(n) is string v) res.Add((Clean(n), v.Split(',')));
        }
        if (Directory.Exists(Dir)) foreach (var d in Directory.EnumerateDirectories(Dir)) res.Add((Path.GetFileName(d), Match(d)));
        return res.DistinctBy(x => x.Item1).ToList();
    }
    private static string Clean(string n) => n.StartsWith('@') ? Path.GetFileName(n) : n;

    public static string[] Match(string dir)
    {
        var files = Directory.EnumerateFiles(dir).Where(f => Path.GetExtension(f).ToLowerInvariant() is ".cur" or ".ani").ToList();
        var used = new HashSet<string>();
        var found = new Dictionary<string, string>();
        // two passes: exact names first, so "uparrow" never takes the place of "arrow"
        foreach (var exact in new[] { true, false })
            foreach (var role in Roles.Where(r => !found.ContainsKey(r)))
                foreach (var hint in Hints[role])
                {
                    var f = files.FirstOrDefault(x => !used.Contains(x) && Path.GetFileNameWithoutExtension(x).ToLowerInvariant() is var n && (exact ? n == hint || n == role.ToLowerInvariant() : hint.Length > 2 && n.Contains(hint)));
                    if (f == null) continue;
                    found[role] = f; used.Add(f); break;
                }
        return Roles.Select(r => found.GetValueOrDefault(r, "")).ToArray();
    }

    public static string Import(string folder)
    {
        var files = Directory.EnumerateFiles(folder).Where(f => Path.GetExtension(f).ToLowerInvariant() is ".cur" or ".ani").ToList();
        if (files.Count == 0) throw new InvalidDataException("Ce dossier ne contient aucun curseur (.cur ou .ani).");
        if (Match(folder)[0] == "") throw new InvalidDataException("Curseur principal introuvable. Nomme-le « arrow » ou « normal » dans le dossier.");
        var name = Path.GetFileName(folder.TrimEnd('\\')); var dst = Path.Combine(Dir, name);
        Directory.CreateDirectory(dst);
        foreach (var f in files) File.Copy(f, Path.Combine(dst, Path.GetFileName(f)), true);
        return name;
    }

    public static void Apply(string name, string[] files)
    {
        OriginStore.Save("Cursors", Roles.Append("").Append("Scheme Source").Select(r => (P, r)));
        for (int i = 0; i < Roles.Length; i++) Reg.Set(Scope.User, P, Roles[i], i < files.Length ? files[i].Trim() : "", RegistryValueKind.ExpandString);
        Reg.Set(Scope.User, P, "", name, RegistryValueKind.String);
        Reload();
    }
    public static void Restore() { OriginStore.Restore("Cursors"); Reload(); }
    private static void Reload() { if (Reg.TestRoot == null) Native.SystemParametersInfo(0x57, 0, IntPtr.Zero, 3); }
}

public static class Sounds
{
    private const string Root = @"AppEvents\Schemes";
    public static bool HasOrigin => OriginStore.Has("Sounds");
    public static string Current => Reg.Get(Scope.User, Root, "") as string ?? "";

    public static List<(string id, string name)> List()
    {
        var res = new List<(string, string)>();
        using var k = Reg.Open(Scope.User, Root + @"\Names");
        foreach (var n in k?.GetSubKeyNames() ?? [])
        {
            if (n is ".None" or ".Current") continue;
            var t = Reg.Get(Scope.User, Root + @"\Names\" + n, "") as string ?? n;
            res.Add((n, t.StartsWith('@') ? n == ".Default" ? "Windows" : n.Trim('.') : t));
        }
        res.Add((".None", "Aucun son"));
        return res;
    }
    private static IEnumerable<string> Events()
    {
        using var apps = Reg.Open(Scope.User, Root + @"\Apps");
        foreach (var a in apps?.GetSubKeyNames() ?? [])
        {
            using var k = apps!.OpenSubKey(a);
            foreach (var e in k?.GetSubKeyNames() ?? []) yield return $@"{Root}\Apps\{a}\{e}";
        }
    }
    public static void Apply(string id)
    {
        var ev = Events().ToList();
        OriginStore.Save("Sounds", ev.Select(e => (e + @"\.Current", "")).Append((Root, "")));
        foreach (var e in ev) Reg.Set(Scope.User, e + @"\.Current", "", id == ".None" ? "" : Reg.Get(Scope.User, e + "\\" + id, "") as string ?? "", RegistryValueKind.ExpandString);
        Reg.Set(Scope.User, Root, "", id, RegistryValueKind.String);
    }
    public static void Restore() => OriginStore.Restore("Sounds");
}

/// <summary>Font of desktop icons, classic title bars and menus. Modern Windows pages choose their own font.</summary>
public static class Fonts
{
    private static readonly int[] Faces = [24 + 28, 124 + 28, 224 + 28, 316 + 28, 408 + 28];
    private const string Store = @"Software\Helium\Origin\Fonts";
    public static bool HasOrigin { get { using var k = Reg.Open(Scope.User, Store); return k != null; } }

    private static byte[] Read(uint action, int size, bool header)
    {
        var p = Marshal.AllocHGlobal(size);
        try
        {
            Marshal.WriteInt32(p, header ? size : 0);
            if (!Native.SystemParametersInfo(action, (uint)size, p, 0)) throw new InvalidOperationException("Windows refuse de lire ses polices.");
            var b = new byte[size]; Marshal.Copy(p, b, 0, size); return b;
        }
        finally { Marshal.FreeHGlobal(p); }
    }
    private static void Write(uint action, byte[] b)
    {
        var p = Marshal.AllocHGlobal(b.Length);
        try { Marshal.Copy(b, 0, p, b.Length); if (!Native.SystemParametersInfo(action, (uint)b.Length, p, 3)) throw new InvalidOperationException("Windows refuse cette police."); }
        finally { Marshal.FreeHGlobal(p); }
    }
    private static string Face(byte[] b, int at) => Encoding.Unicode.GetString(b, at, 64).Split('\0')[0];
    private static void Face(byte[] b, int at, string f) { Array.Clear(b, at, 64); Encoding.Unicode.GetBytes(f[..Math.Min(31, f.Length)]).CopyTo(b, at); }

    public static string Current => Face(Read(0x1F, 92, false), 28);
    public static void Apply(string font)
    {
        var m = Read(0x29, 504, true); var ic = Read(0x1F, 92, false);
        if (!HasOrigin) Reg.Set(Scope.User, Store, "faces", string.Join('|', Faces.Select(a => Face(m, a)).Append(Face(ic, 28))), RegistryValueKind.String);
        foreach (var a in Faces) Face(m, a, font);
        Face(ic, 28, font);
        Write(0x2A, m); Write(0x22, ic);
    }
    public static void Restore()
    {
        if (Reg.Get(Scope.User, Store, "faces") is string s && s.Split('|') is { Length: 6 } f)
        {
            var m = Read(0x29, 504, true); var ic = Read(0x1F, 92, false);
            for (int i = 0; i < 5; i++) Face(m, Faces[i], f[i]);
            Face(ic, 28, f[5]);
            Write(0x2A, m); Write(0x22, ic);
        }
        Reg.DeleteTree(Scope.User, Store);
    }
}

public static class Taskbar
{
    /// <summary>Opacity of every taskbar, icons included. Windows forgets it when Explorer restarts, so it is re-applied.</summary>
    public static void Opacity(int percent)
    {
        foreach (var h in Bars())
        {
            var ex = (long)Native.GetWindowLongPtr(h, Native.GWL_EXSTYLE);
            if (percent >= 100)
            {
                if ((ex & Native.WS_EX_LAYERED) != 0) { Native.SetLayeredWindowAttributes(h, 0, 255, 2); Native.SetWindowLongPtr(h, Native.GWL_EXSTYLE, (IntPtr)(ex & ~Native.WS_EX_LAYERED)); }
                continue;
            }
            if ((ex & Native.WS_EX_LAYERED) == 0) Native.SetWindowLongPtr(h, Native.GWL_EXSTYLE, (IntPtr)(ex | Native.WS_EX_LAYERED));
            Native.SetLayeredWindowAttributes(h, 0, (byte)(255 * Math.Max(20, percent) / 100), 2);
        }
    }
    private static IEnumerable<IntPtr> Bars()
    {
        var main = Native.FindWindow("Shell_TrayWnd", null);
        if (main != IntPtr.Zero) yield return main;
        for (var h = IntPtr.Zero; (h = Native.FindWindowEx(IntPtr.Zero, h, "Shell_SecondaryTrayWnd", null)) != IntPtr.Zero;) yield return h;
    }
}
