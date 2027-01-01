using System;
using System.Globalization;
using Microsoft.Win32;

namespace Helium.Core;

/// <summary>User: the person's own hive. UserAdmin: their hive, in a place only an administrator may write (Policies). Machine: HKLM.</summary>
public enum Scope { User, UserAdmin, Machine }

public static class Reg
{
    /// <summary>When set, every path is redirected under this HKCU key: the self-test never touches real settings.</summary>
    public static string? TestRoot;
    /// <summary>Set in the elevated helper, whose own HKCU may be another account's.</summary>
    public static string? UserSid;

    private static (RegistryKey root, string path) Map(Scope s, string path)
    {
        if (TestRoot != null) return (Registry.CurrentUser, TestRoot + "\\" + (s == Scope.Machine ? "Machine" : "User") + "\\" + path);
        if (s == Scope.Machine) return (Registry.LocalMachine, path);
        return UserSid != null ? (Registry.Users, UserSid + "\\" + path) : (Registry.CurrentUser, path);
    }

    public static RegistryKey? Open(Scope s, string path, bool write = false)
    {
        var (r, p) = Map(s, path);
        try { return r.OpenSubKey(p, write); } catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException) { if (write) throw; return null; }
    }
    public static RegistryKey Create(Scope s, string path) { var (r, p) = Map(s, path); return r.CreateSubKey(p, true); }

    public static object? Get(Scope s, string path, string name)
    {
        using var k = Open(s, path);
        return k?.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
    }
    public static int GetInt(Scope s, string path, string name, int def) => Get(s, path, name) is int i ? i : def;
    public static void Set(Scope s, string path, string name, object v, RegistryValueKind kind) { using var k = Create(s, path); k.SetValue(name, v, kind); }
    public static void Delete(Scope s, string path, string name) { using var k = Open(s, path, true); k?.DeleteValue(name, false); }
    public static void DeleteTree(Scope s, string path) { var (r, p) = Map(s, path); r.DeleteSubKeyTree(p, false); }

    /// <summary>Removes the keys left empty from <paramref name="path"/> up to <paramref name="top"/>: one that holds anything else stays.</summary>
    public static void Prune(Scope s, string path, string top)
    {
        for (; path.Length >= top.Length; path = path[..path.LastIndexOf('\\')])
        {
            using (var k = Open(s, path)) if (k is { ValueCount: > 0 } or { SubKeyCount: > 0 }) return;
            DeleteTree(s, path);
        }
    }

    public static bool Same(object? a, object? b)
    {
        if (a == null || b == null) return a == null && b == null;
        if (a is byte[] x && b is byte[] y) return x.AsSpan().SequenceEqual(y);
        return string.Equals(Convert.ToString(a, CultureInfo.InvariantCulture), Convert.ToString(b, CultureInfo.InvariantCulture), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>"-" when the value does not exist, otherwise "Kind:text".</summary>
    public static string Snapshot(Scope s, string path, string name)
    {
        using var k = Open(s, path);
        var v = k?.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
        if (v == null) return "-";
        var kind = k!.GetValueKind(name);
        var text = v switch
        {
            byte[] b => Convert.ToHexString(b),
            string[] a => string.Join('\u001f', a),
            _ => Convert.ToString(v, CultureInfo.InvariantCulture)
        };
        return kind + ":" + text;
    }

    public static void Restore(Scope s, string path, string name, string snap)
    {
        if (snap == "-") { Delete(s, path, name); return; }
        var i = snap.IndexOf(':');
        var kind = Enum.Parse<RegistryValueKind>(snap[..i]);
        var t = snap[(i + 1)..];
        object v = kind switch
        {
            RegistryValueKind.DWord => int.Parse(t, CultureInfo.InvariantCulture),
            RegistryValueKind.QWord => long.Parse(t, CultureInfo.InvariantCulture),
            RegistryValueKind.Binary or RegistryValueKind.None => Convert.FromHexString(t),
            RegistryValueKind.MultiString => t.Split('\u001f'),
            _ => t
        };
        Set(s, path, name, v, kind);
    }
}
