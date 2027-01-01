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
    /// <summary>The value belongs to one account, although only an administrator may write it.</summary>
    public virtual bool PerUser => false;
    /// <summary>True when nobody can tell what the value was before: without a backup there is nothing safe to go back to.</summary>
    public virtual bool NoDefault => false;
    public abstract bool IsOn { get; }
    public abstract string Snapshot();
    /// <summary>Completes an earlier snapshot with what this PC did not have yet, such as a second graphics card.</summary>
    public virtual string Merge(string earlier) => earlier;
    public abstract void Apply();
    public abstract void Restore(string snapshot);
    /// <summary>Back to what Windows ships with, used when there is no backup.</summary>
    public abstract void Reset();
}

public sealed class RegOp(Scope scope, string path, string name, object on, object? def = null, RegistryValueKind? kind = null, string? ownedKey = null, object? better = null, bool noDefault = false) : Op
{
    // better: a value that goes further in the same direction, counted as on and never replaced
    private bool Better => better != null && Reg.Same(Reg.Get(scope, path, name), better);
    public override bool NoDefault => noDefault;
    private RegistryValueKind Kind => kind ?? (on is int ? RegistryValueKind.DWord : RegistryValueKind.String);
    public override string Key => scope + "|" + path + "|" + name;
    public override bool Admin => scope != Scope.User;
    public override bool PerUser => scope == Scope.UserAdmin;
    public override bool IsOn => Better || Reg.Same(Reg.Get(scope, path, name) ?? def, on);
    public override string Snapshot() => Reg.Snapshot(scope, path, name);
    public override void Apply() { if (!Better) Reg.Set(scope, path, name, on, Kind); }
    public override void Restore(string snap)
    {
        Reg.Restore(scope, path, name, snap);
        if (snap == "-" && ownedKey != null) Reg.Prune(scope, path, ownedKey);
    }
    public override void Reset()
    {
        if (noDefault) throw new InvalidOperationException("Ce réglage ne vient pas de Helium : il n'y touche pas.");
        if (ownedKey != null) Restore("-");
        else if (def == null) Reg.Delete(scope, path, name);
        else Reg.Set(scope, path, name, def, Kind);
    }
}

/// <summary>One bit of a number kept as text (accessibility flags): switched off, the person's other choices stay.</summary>
public sealed class FlagOffOp(string path, string name, int bit, int def) : Op
{
    private int Now => int.TryParse(Reg.Get(Scope.User, path, name) as string, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : def;
    private void Put(int v) => Reg.Set(Scope.User, path, name, v.ToString(CultureInfo.InvariantCulture), RegistryValueKind.String);
    public override string Key => Scope.User + "|" + path + "|" + name;
    public override bool IsOn => (Now & bit) == 0;
    public override string Snapshot() => Reg.Snapshot(Scope.User, path, name);
    public override void Apply() => Put(Now & ~bit);
    public override void Restore(string s) => Reg.Restore(Scope.User, path, name, s);
    public override void Reset() => Put(Now | bit);
}

/// <summary>Start type of a service: 2 automatic, 3 manual, 4 disabled. In the snapshot, "d" means delayed start, then "r" running or "s" stopped.</summary>
public sealed class ServiceOp(string service, int on, int def) : Op
{
    private string Path => @"SYSTEM\CurrentControlSet\Services\" + service;
    public override string Key => "service|" + service;
    public override bool Admin => true;
    public override bool Available => Reg.Get(Scope.Machine, Path, "Start") is int;
    public override bool IsOn => Reg.GetInt(Scope.Machine, Path, "Start", def) >= on;
    public override string Snapshot() => Reg.GetInt(Scope.Machine, Path, "Start", def) + (Reg.GetInt(Scope.Machine, Path, "DelayedAutostart", 0) == 1 ? "d" : "") + (Reg.TestRoot != null ? "" : Native.ServiceRunning(service) switch { true => "r", false => "s", _ => "" });
    public override void Apply() { Config(on, false); if (on == 4 && Reg.TestRoot == null) Sys.Run("sc.exe", $"stop {service}", false); }
    public override void Restore(string s)
    {
        var (start, delayed, run) = Parse(s); Config(start, delayed);
        if (Reg.TestRoot != null) return;
        var now = Native.ServiceRunning(service);
        if (run && now == false)
        {
            try { Sys.Run("sc.exe", $"start {service}", true); }
            catch (Exception e) when (e is InvalidOperationException or TimeoutException)
            {
                if (Native.ServiceRunning(service) != true) throw new InvalidOperationException($"Le service {service} est réactivé, mais Windows n'a pas pu le démarrer. Redémarre le PC, puis réessaie.");
            }
        }
        else if (!run && now == true) Sys.Run("sc.exe", $"stop {service}", false);
    }
    /// <summary>Backups made before 0.4.1 do not say whether it was running: an automatic service then is.</summary>
    internal static (int start, bool delayed, bool run) Parse(string s) => (s[0] - '0', s.Contains('d'), s.EndsWith('r') || !s.EndsWith('s') && s[0] == '2');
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
    public override string Merge(string earlier) => string.Join('\n', earlier.Split('\n', StringSplitOptions.RemoveEmptyEntries).Concat(Snapshot().Split('\n', StringSplitOptions.RemoveEmptyEntries)).DistinctBy(l => l[..l.LastIndexOf('=')], StringComparer.OrdinalIgnoreCase));
    public override void Apply() { foreach (var p in Gpus()) Reg.Set(Scope.Machine, p, "MSISupported", 1, RegistryValueKind.DWord); }
    public override void Restore(string s)
    {
        foreach (var l in s.Split('\n', StringSplitOptions.RemoveEmptyEntries)) { var i = l.LastIndexOf('='); using (var k = Reg.Open(Scope.Machine, l[..i])) if (k == null) continue; Reg.Restore(Scope.Machine, l[..i], "MSISupported", l[(i + 1)..]); }
    }
    public override bool NoDefault => true; // the driver chooses, card by card
    public override void Reset() => throw new InvalidOperationException("Ce réglage vient du pilote, pas de Helium : il n'y touche pas.");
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
    public bool PerUser => AllOps.Any(o => o.PerUser);
    /// <summary>Already on before Helium, and nothing known to go back to: shown, never switched off.</summary>
    public bool Locked => AllOps.Any(o => o.NoDefault) && IsOn && !Engine.HasBackup(this);
}

public sealed record Change(Tweak Tweak, DateTime When);

/// <summary>Applies and undoes tweaks. The value found before the first change is stored, and comes back on undo.</summary>
public static class Engine
{
    private const string Root = @"Software\Helium\Backup";
    // Backups of administrator tweaks live in HKLM, where an ordinary program cannot forge the values restored with full rights.
    private static Scope Store(Tweak t) => t.Admin ? Scope.Machine : Scope.User;
    // HKLM is shared by every account of the PC: what belongs to one person is kept under their own name.
    private static string BackupPath(Tweak t) => Root + "\\" + t.Id + (t.PerUser ? "@" + (Reg.UserSid ?? System.Security.Principal.WindowsIdentity.GetCurrent().User!.Value) : "");
    // "when" is written last. Without it Helium was cut off while saving, before it changed anything: that backup counts for nothing.
    private static bool Exists(Tweak t, string path) => Reg.Get(Store(t), path, "when") != null;
    /// <summary>Where the backup is, null without one. Before 0.4.1 it had no owner: it is taken as ours only if the tweak is on for us.</summary>
    private static string? Find(Tweak t)
    {
        if (BackupPath(t) is var own && Exists(t, own)) return own;
        return t.PerUser && Exists(t, Root + "\\" + t.Id) && t.IsOn ? Root + "\\" + t.Id : null;
    }

    public static bool HasBackup(Tweak t) => Find(t) != null;

    public static void Apply(Tweak t, int variant = 0)
    {
        var found = Find(t); var fresh = found == null; var path = found ?? BackupPath(t);
        if (fresh) Reg.DeleteTree(Store(t), path);
        using (var k = Reg.Create(Store(t), path))
        {
            // an earlier backup is only completed, with what was not there at the time
            foreach (var op in t.AllOps.Where(o => o.Available))
            {
                var had = k.GetValue(op.Key) as string; var snap = had == null ? op.Snapshot() : op.Merge(had);
                if (snap != had) k.SetValue(op.Key, snap, RegistryValueKind.String);
            }
            if (fresh) k.SetValue("when", DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture), RegistryValueKind.String);
            k.Flush(); // on disk before the change it protects
        }
        try { foreach (var op in t.Variants[variant].Ops.Where(o => o.Available)) op.Apply(); }
        catch { if (fresh) { try { Revert(t); } catch { } } throw; } // never leave half a tweak behind
    }

    public static void Revert(Tweak t, bool saved = false)
    {
        var path = Find(t);
        if (path == null && (saved || !t.IsOn)) return; // already undone, for instance from another session: Windows' defaults are not what was there
        using (var k = path == null ? null : Reg.Open(Store(t), path))
            foreach (var op in t.AllOps.Where(o => o.Available))
            {
                if (k?.GetValue(op.Key) is string s) op.Restore(s); else op.Reset();
            }
        if (path != null) Reg.DeleteTree(Store(t), path);
    }

    public static List<Change> History(World w)
    {
        var res = new List<Change>();
        foreach (var t in Catalog.All.Where(t => t.World == w))
        {
            if (Find(t) is not { } path) continue;
            using var k = Reg.Open(Store(t), path);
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
