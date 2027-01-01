using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace Helium.Core;

/// <summary>A copy of the power plan in use, without its limits on the processor. It exists only while a game runs; the person's own plan is never edited.</summary>
internal static class BoostPlan
{
    /// <summary>What the settings hold in place of a plan identifier.</summary>
    public const string Choice = "boost";
    // always the same identifier: what a crash leaves behind is recognised and removed at the next start
    public static readonly Guid Id = new("6d0e2f5a-48e2-4c0b-9a3f-0be11a5e0002");
    private static readonly Guid Cpu = new("54533251-82be-4824-96c1-47b60b740d00");
    private static readonly Guid Max = new("bc5038f7-23e0-4960-96da-33abaf5935ec"), Turbo = new("be337238-0d82-4146-a960-4f3749d470c7"), Eager = new("36687f9e-e3a5-4dbf-b1dc-15eb381c6863"), Mhz = new("75b0ae3f-bce0-45a7-8c89-c9611c25e100");

    [DllImport("powrprof.dll")] private static extern uint PowerDuplicateScheme(IntPtr root, ref Guid from, ref IntPtr to);
    [DllImport("powrprof.dll")] private static extern uint PowerDeleteScheme(IntPtr root, ref Guid g);
    [DllImport("powrprof.dll")] private static extern uint PowerReadACValueIndex(IntPtr root, ref Guid scheme, ref Guid sub, ref Guid setting, out uint v);
    [DllImport("powrprof.dll")] private static extern uint PowerWriteACValueIndex(IntPtr root, ref Guid scheme, ref Guid sub, ref Guid setting, uint v);
    [DllImport("powrprof.dll", CharSet = CharSet.Unicode)] private static extern uint PowerWriteFriendlyName(IntPtr root, ref Guid scheme, IntPtr sub, IntPtr setting, string name, uint size);
    [StructLayout(LayoutKind.Sequential)] private struct Battery { public byte Ac, Flag, Percent, Saver; public int Left, Full; }
    [DllImport("kernel32.dll")] private static extern bool GetSystemPowerStatus(out Battery b);

    /// <summary>False when Windows cannot tell: a desktop is never on battery.</summary>
    public static bool OnBattery => GetSystemPowerStatus(out var b) && b.Ac == 0;

    /// <summary>The same setting for the other kind of cores, on processors that mix two.</summary>
    private static Guid Second(Guid g) { var b = g.ToByteArray(); b[15]++; return new(b); }
    private static uint? Get(Guid plan, Guid what) { var s = Cpu; return PowerReadACValueIndex(IntPtr.Zero, ref plan, ref s, ref what, out var v) == 0 ? v : null; }
    private static void Put(Guid plan, Guid what, uint v) { var s = Cpu; PowerWriteACValueIndex(IntPtr.Zero, ref plan, ref s, ref what, v); }

    /// <summary>Plugged in, what this plan holds back: highest state under 100 %, turbo off, or a frequency cap.</summary>
    public static (bool max, bool turbo, bool cap) Limits(Guid plan) =>
        (Get(plan, Max) < 100 || Get(plan, Second(Max)) < 100, Get(plan, Turbo) == 0, Get(plan, Mhz) > 0 || Get(plan, Second(Mhz)) > 0);

    public static bool Create(Guid from)
    {
        Delete();
        Reg.Set(Scope.User, Origin, "Plan", from.ToString(), RegistryValueKind.String); // for an uninstall after a crash, when the settings file is out of reach
        var at = Marshal.AllocHGlobal(16);
        try
        {
            Marshal.StructureToPtr(Id, at, false); var to = at;
            if (PowerDuplicateScheme(IntPtr.Zero, ref from, ref to) != 0) return false;
        }
        finally { Marshal.FreeHGlobal(at); }
        var id = Id; var name = Lang.En ? "Helium (in game)" : "Helium (en jeu)"; PowerWriteFriendlyName(IntPtr.Zero, ref id, IntPtr.Zero, IntPtr.Zero, name, (uint)(name.Length + 1) * 2);
        // only what Windows knows on this processor is written, and the parking of the cores is left alone: some processors rely on it
        foreach (var g in new[] { Max, Second(Max) }) if (Get(id, g) < 100) Put(id, g, 100);
        foreach (var g in new[] { Mhz, Second(Mhz) }) if (Get(id, g) > 0) Put(id, g, 0);
        foreach (var g in new[] { Eager, Second(Eager) }) if (Get(id, g) > 0) Put(id, g, 0);
        if (Get(id, Turbo) == 0) Put(id, Turbo, 2);
        return true;
    }
    internal static uint? Eagerness(Guid plan) => Get(plan, Eager);
    /// <summary>Refused by Windows while the plan is in use.</summary>
    public static bool Delete()
    {
        var g = Id; if (PowerDeleteScheme(IntPtr.Zero, ref g) != 0) return false;
        Reg.Delete(Scope.User, Origin, "Plan"); return true;
    }
    private const string Origin = @"Software\Helium\Origin";
    /// <summary>Nothing of it stays behind. Without a plan to go back to, Windows' balanced one takes over.</summary>
    public static void Leave()
    {
        if (PowerPlans.Active() == Id && !(Guid.TryParse(Reg.Get(Scope.User, Origin, "Plan") as string, out var g) && PowerPlans.Set(g))) PowerPlans.Set(new("381b4222-f694-41f0-9685-ff5bb260df2e"));
        Delete();
    }
}

/// <summary>Process put behind the game, kept on disk so that a crash does not leave it slow.</summary>
public sealed class Lowered { public int Pid { get; set; } public long Start { get; set; } public string Path { get; set; } = ""; }

/// <summary>Applications chosen by the person go behind the game when the processor is short. The game itself is never touched.</summary>
internal static class Priorities
{
    private static IEnumerable<Process> Running(string exe)
    {
        foreach (var p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(exe)))
            if (string.Equals(Native.ProcessPath((uint)p.Id), exe, StringComparison.OrdinalIgnoreCase)) yield return p; else p.Dispose();
    }
    private static bool Try(Action a) { try { a(); return true; } catch (Exception e) when (e is Win32Exception or InvalidOperationException or NotSupportedException) { return false; } } // closed meanwhile, or protected

    public static void Lower(IEnumerable<string> apps, string? game)
    {
        var s = Settings.Current; var l = s.Slowed.ToList(); var todo = new List<Process>();
        foreach (var exe in apps.Where(x => !x.Equals(game, StringComparison.OrdinalIgnoreCase)))
            foreach (var p in Running(exe))
                if (!Try(() => { if (p.PriorityClass != ProcessPriorityClass.Normal) { p.Dispose(); return; } l.Add(new() { Pid = p.Id, Start = p.StartTime.ToUniversalTime().Ticks, Path = exe }); todo.Add(p); })) p.Dispose();
        if (todo.Count == 0) return;
        if (s.Slowed.Count == 0) s.SlowedAt = DateTime.UtcNow;
        s.Slowed = l; Settings.Save(); // written down before anything changes
        foreach (var p in todo) { Try(() => p.PriorityClass = ProcessPriorityClass.BelowNormal); p.Dispose(); }
    }

    public static void Restore()
    {
        var s = Settings.Current; if (s.Slowed.Count == 0) return;
        foreach (var exe in s.Slowed.Select(x => x.Path).Distinct(StringComparer.OrdinalIgnoreCase))
            foreach (var p in Running(exe))
            {
                // a process started by a slowed one inherits its priority: it comes back too
                Try(() =>
                {
                    var t = p.StartTime.ToUniversalTime();
                    if (p.PriorityClass == ProcessPriorityClass.BelowNormal && (t > s.SlowedAt || s.Slowed.Any(x => x.Pid == p.Id && x.Start == t.Ticks))) p.PriorityClass = ProcessPriorityClass.Normal;
                });
                p.Dispose();
            }
        s.Slowed = []; Settings.Save();
    }
}

/// <summary>Which graphics card a game uses, as in Windows' own graphics settings. Counts from the next launch of the game.</summary>
internal static class GameGpu
{
    private const string Path = @"Software\Microsoft\DirectX\UserGpuPreferences", Origin = @"Software\Helium\Origin\Gpu", Entry = "GpuPreference=";
    private static List<string> Parts(string exe) => ((Reg.Get(Scope.User, Path, exe) as string) ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries).ToList();
    public static bool IsFast(string exe) => Parts(exe).Contains(Entry + "2");
    public static void Set(string exe, bool fast)
    {
        if (IsFast(exe) == fast) return;
        if (Reg.Get(Scope.User, Origin, exe) == null) Reg.Set(Scope.User, Origin, exe, Reg.Snapshot(Scope.User, Path, exe), RegistryValueKind.String);
        var l = Parts(exe); l.RemoveAll(x => x.StartsWith(Entry, StringComparison.Ordinal)); if (fast) l.Add(Entry + "2");
        if (l.Count == 0) Reg.Delete(Scope.User, Path, exe); else Reg.Set(Scope.User, Path, exe, string.Join(';', l) + ";", RegistryValueKind.String);
    }
    public static bool HasOrigin { get { using var k = Reg.Open(Scope.User, Origin); return k?.ValueCount > 0; } }
    public static void Restore()
    {
        using (var k = Reg.Open(Scope.User, Origin)) foreach (var n in k?.GetValueNames() ?? []) Reg.Restore(Scope.User, Path, n, (string)k!.GetValue(n)!);
        Reg.DeleteTree(Scope.User, Origin);
    }
}
