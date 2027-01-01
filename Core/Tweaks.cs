using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using Microsoft.Win32;

namespace Helium.Core;

public enum World { Optimize, Customize }
public enum Restart { None, Explorer, SignOut, Reboot }

/// <summary>One reversible change. Key identifies it inside its tweak's backup.</summary>
public abstract class Op
{
    public abstract string Key { get; }
    public virtual bool Admin => false;
    /// <summary>False when this PC has nothing to change here (service absent, no such device).</summary>
    public virtual bool Available => true;
    public abstract bool IsOn { get; }
    public abstract string Snapshot();
    public abstract void Apply();
    public abstract void Restore(string snapshot);
    /// <summary>Back to what Windows ships with, used when there is no backup.</summary>
    public abstract void Reset();
}

public sealed class RegOp(Scope scope, string path, string name, object on, object? def = null, RegistryValueKind? kind = null, string? ownedKey = null) : Op
{
    private RegistryValueKind Kind => kind ?? (on is int ? RegistryValueKind.DWord : RegistryValueKind.String);
    public override string Key => scope + "|" + path + "|" + name;
    public override bool Admin => scope != Scope.User;
    public override bool IsOn => Reg.Same(Reg.Get(scope, path, name) ?? def, on);
    public override string Snapshot() => Reg.Snapshot(scope, path, name);
    public override void Apply() => Reg.Set(scope, path, name, on, Kind);
    public override void Restore(string snap)
    {
        if (snap == "-" && ownedKey != null) Reg.DeleteTree(scope, ownedKey); else Reg.Restore(scope, path, name, snap);
    }
    public override void Reset()
    {
        if (ownedKey != null) Reg.DeleteTree(scope, ownedKey);
        else if (def == null) Reg.Delete(scope, path, name);
        else Reg.Set(scope, path, name, def, Kind);
    }
}

/// <summary>Start type of a service: 2 automatic, 3 manual, 4 disabled. A "d" suffix in the snapshot means delayed start.</summary>
public sealed class ServiceOp(string service, int on, int def) : Op
{
    private string Path => @"SYSTEM\CurrentControlSet\Services\" + service;
    public override string Key => "service|" + service;
    public override bool Admin => true;
    public override bool Available => Reg.Get(Scope.Machine, Path, "Start") is int;
    public override bool IsOn => Reg.GetInt(Scope.Machine, Path, "Start", def) >= on;
    public override string Snapshot() => Reg.GetInt(Scope.Machine, Path, "Start", def) + (Reg.GetInt(Scope.Machine, Path, "DelayedAutostart", 0) == 1 ? "d" : "");
    public override void Apply() { Config(on, false); if (on == 4 && Reg.TestRoot == null) Sys.Run("sc.exe", $"stop {service}", false); }
    public override void Restore(string s) { Config(int.Parse(s.TrimEnd('d')), s.EndsWith('d')); if (s.StartsWith('2') && Reg.TestRoot == null) Sys.Run("sc.exe", $"start {service}", false); }
    public override void Reset() => Restore(def.ToString());
    private void Config(int start, bool delayed)
    {
        if (Reg.TestRoot != null) { Reg.Set(Scope.Machine, Path, "Start", start, RegistryValueKind.DWord); if (delayed) Reg.Set(Scope.Machine, Path, "DelayedAutostart", 1, RegistryValueKind.DWord); else Reg.Delete(Scope.Machine, Path, "DelayedAutostart"); return; }
        Sys.Run("sc.exe", $"config {service} start= {(start == 2 ? delayed ? "delayed-auto" : "auto" : start == 3 ? "demand" : "disabled")}", true);
    }
}

public sealed class HibernateOp : Op
{
    private const string P = @"SYSTEM\CurrentControlSet\Control\Power";
    public override string Key => "hibernate";
    public override bool Admin => true;
    public override bool IsOn => Reg.GetInt(Scope.Machine, P, "HibernateEnabled", Reg.GetInt(Scope.Machine, P, "HibernateEnabledDefault", 1)) == 0;
    public override string Snapshot() => IsOn ? "off" : "on";
    public override void Apply() => Set(false);
    public override void Restore(string s) => Set(s == "on");
    public override void Reset() => Set(true);
    private static void Set(bool on)
    {
        if (Reg.TestRoot != null) Reg.Set(Scope.Machine, P, "HibernateEnabled", on ? 1 : 0, RegistryValueKind.DWord);
        else Sys.Run("powercfg.exe", "/hibernate " + (on ? "on" : "off"), true);
    }
}

/// <summary>One "Name=1;" entry inside a string that holds several (DirectX global settings): the others are kept.</summary>
public sealed class ListEntryOp(string path, string name, string entry, string on) : Op
{
    public override string Key => path + "|" + name + "|" + entry;
    private List<string> Parts() => ((Reg.Get(Scope.User, path, name) as string) ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries).ToList();
    private string? Current => Parts().FirstOrDefault(x => x.StartsWith(entry + "=", StringComparison.OrdinalIgnoreCase))?[(entry.Length + 1)..];
    public override bool IsOn => Current == on;
    public override string Snapshot() => Current ?? "-";
    public override void Apply() => Put(on);
    public override void Restore(string s) => Put(s == "-" ? null : s);
    public override void Reset() => Put(null);
    private void Put(string? v)
    {
        var l = Parts(); l.RemoveAll(x => x.StartsWith(entry + "=", StringComparison.OrdinalIgnoreCase));
        if (v != null) l.Add(entry + "=" + v);
        if (l.Count == 0) Reg.Delete(Scope.User, path, name); else Reg.Set(Scope.User, path, name, string.Join(';', l) + ";", RegistryValueKind.String);
    }
}

/// <summary>Message-signaled interrupts for the graphics cards found in this PC.</summary>
public sealed class GpuMsiOp : Op
{
    private const string Sub = @"\Device Parameters\Interrupt Management\MessageSignaledInterruptProperties";
    public override string Key => "gpu-msi";
    public override bool Admin => true;
    private static List<string> Gpus()
    {
        var res = new List<string>();
        const string root = @"SYSTEM\CurrentControlSet\Enum\PCI";
        using var pci = Reg.Open(Scope.Machine, root);
        foreach (var dev in pci?.GetSubKeyNames() ?? [])
        {
            using var d = Reg.Open(Scope.Machine, root + "\\" + dev);
            foreach (var inst in d?.GetSubKeyNames() ?? [])
            {
                var p = root + "\\" + dev + "\\" + inst;
                if (string.Equals(Reg.Get(Scope.Machine, p, "ClassGUID") as string, "{4d36e968-e325-11ce-bfc1-08002be10318}", StringComparison.OrdinalIgnoreCase)
                    && Reg.Open(Scope.Machine, p + Sub) is { } k) { k.Dispose(); res.Add(p + Sub); }
            }
        }
        return res;
    }
    public override bool Available => Gpus().Count > 0;
    public override bool IsOn => Gpus() is { Count: > 0 } g && g.All(p => Reg.GetInt(Scope.Machine, p, "MSISupported", 0) == 1);
    public override string Snapshot() => string.Join('\n', Gpus().Select(p => p + "=" + Reg.Snapshot(Scope.Machine, p, "MSISupported")));
    public override void Apply() { foreach (var p in Gpus()) Reg.Set(Scope.Machine, p, "MSISupported", 1, RegistryValueKind.DWord); }
    public override void Restore(string s)
    {
        foreach (var l in s.Split('\n', StringSplitOptions.RemoveEmptyEntries)) { var i = l.LastIndexOf('='); Reg.Restore(Scope.Machine, l[..i], "MSISupported", l[(i + 1)..]); }
    }
    public override void Reset() { foreach (var p in Gpus()) Reg.Set(Scope.Machine, p, "MSISupported", 0, RegistryValueKind.DWord); }
}

public sealed record Variant(string Label, Op[] Ops);

public sealed class Tweak
{
    public required string Id { get; init; }
    public World World { get; init; }
    public required string Group { get; init; }
    public required string Title { get; init; }
    public required string Text { get; init; }
    /// <summary>What the person loses or risks. Shown before applying when Expert is set.</summary>
    public string? Warning { get; init; }
    public bool Recommended { get; init; }
    public bool Expert { get; init; }
    public Restart Restart { get; init; }
    public int MinBuild { get; init; }
    /// <summary>One variant: a switch. Several: a choice.</summary>
    public required Variant[] Variants { get; init; }
    /// <summary>Runs in the person's session after a change, to make it live without signing out.</summary>
    public Action? After { get; init; }

    public bool IsChoice => Variants.Length > 1;
    public IEnumerable<Op> AllOps => Variants.SelectMany(v => v.Ops).GroupBy(o => o.Key).Select(g => g.First());
    public bool Admin => AllOps.Any(o => o.Admin);
    public bool Available => Environment.OSVersion.Version.Build >= MinBuild && AllOps.Any(o => o.Available);
    /// <summary>Index of the variant in force, -1 when none.</summary>
    public int Current
    {
        get
        {
            for (int i = 0; i < Variants.Length; i++)
                if (Variants[i].Ops.Where(o => o.Available).ToList() is { Count: > 0 } l && l.All(o => o.IsOn)) return i;
            return -1;
        }
    }
    public bool IsOn => Current >= 0;
}

public sealed record Change(Tweak Tweak, DateTime When);

/// <summary>Applies and undoes tweaks. The value found before the first change is stored, and comes back on undo.</summary>
public static class Engine
{
    private const string Root = @"Software\Helium\Backup";
    // Backups of administrator tweaks live in HKLM, where an ordinary program cannot forge the values restored with full rights.
    private static Scope Store(Tweak t) => t.Admin ? Scope.Machine : Scope.User;
    private static string BackupPath(Tweak t) => Root + "\\" + t.Id;

    public static bool HasBackup(Tweak t) { using var k = Reg.Open(Store(t), BackupPath(t)); return k != null; }

    public static void Apply(Tweak t, int variant = 0)
    {
        var fresh = !HasBackup(t);
        if (fresh)
        {
            foreach (var op in t.AllOps.Where(o => o.Available))
                Reg.Set(Store(t), BackupPath(t), op.Key, op.Snapshot(), RegistryValueKind.String);
            Reg.Set(Store(t), BackupPath(t), "when", DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture), RegistryValueKind.String);
        }
        try { foreach (var op in t.Variants[variant].Ops.Where(o => o.Available)) op.Apply(); }
        catch { if (fresh) { try { Revert(t); } catch { } } throw; } // never leave half a tweak behind
    }

    public static void Revert(Tweak t)
    {
        using (var k = Reg.Open(Store(t), BackupPath(t)))
            foreach (var op in t.AllOps.Where(o => o.Available))
            {
                if (k?.GetValue(op.Key) is string s) op.Restore(s); else op.Reset();
            }
        Reg.DeleteTree(Store(t), BackupPath(t));
    }

    public static List<Change> History(World w)
    {
        var res = new List<Change>();
        foreach (var t in Catalog.All.Where(t => t.World == w))
        {
            using var k = Reg.Open(Store(t), BackupPath(t));
            if (k?.GetValue("when") is string s && DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var d)) res.Add(new(t, d.ToLocalTime()));
        }
        return res.OrderByDescending(c => c.When).ToList();
    }
}

public static class Sys
{
    /// <summary>Runs a Windows tool by its full System32 path, hidden.</summary>
    public static string Run(string exe, string args, bool must, int timeoutMs = 60000)
    {
        var path = Path.Combine(Environment.SystemDirectory, exe);
        using var p = Process.Start(new ProcessStartInfo(path, args) { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true })!;
        var err = p.StandardError.ReadToEndAsync();
        var outp = p.StandardOutput.ReadToEndAsync();
        if (!p.WaitForExit(timeoutMs)) { p.Kill(); if (must) throw new TimeoutException(exe + " ne répond pas."); return ""; }
        if (must && p.ExitCode != 0) throw new InvalidOperationException($"{exe} a échoué (code {p.ExitCode}). {(outp.Result + err.Result).Trim()}");
        return outp.Result;
    }

    public static void Open(string target) { try { Process.Start(new ProcessStartInfo(target) { UseShellExecute = true }); } catch { } }

    /// <summary>Restarts the Windows shell only (folder windows running in other processes are left alone).</summary>
    public static void RestartExplorer()
    {
        Native.GetWindowThreadProcessId(Native.GetShellWindow(), out var pid);
        if (pid == 0) return;
        try { using var p = Process.GetProcessById((int)pid); p.Kill(); p.WaitForExit(4000); } catch { return; }
        System.Threading.Tasks.Task.Run(async () =>
        {
            await System.Threading.Tasks.Task.Delay(2500); // Windows normally brings it back by itself
            if (Native.GetShellWindow() == IntPtr.Zero) Open(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"));
        });
    }
}
