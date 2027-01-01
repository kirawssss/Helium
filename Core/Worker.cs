using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Helium.Core;

public sealed record Request(string Op, string A = "", string B = "", string C = "");
public sealed record Reply(bool Ok, string Value);

/// <summary>
/// The interface runs with ordinary rights. What needs an administrator goes to a second copy of Helium, started once
/// through UAC, that only knows a closed list of actions: it never takes a registry path, a command or a file to run.
/// </summary>
public static class Elevated
{
    private static NamedPipeServerStream? _pipe;
    private static StreamReader? _r;
    private static StreamWriter? _w;
    private static readonly SemaphoreSlim Gate = new(1, 1);

    public static bool Connected => _pipe?.IsConnected == true;

    public static async Task<string> Call(string op, string a = "", string b = "", string c = "")
    {
        await Gate.WaitAsync();
        try
        {
            if (!Connected) await Start();
            string? line;
            try
            {
                await _w!.WriteLineAsync(JsonSerializer.Serialize(new Request(op, a, b, c)));
                line = await _r!.ReadLineAsync();
            }
            catch (IOException) { line = null; }
            if (line == null) { Drop(); throw new InvalidOperationException("Le processus administrateur de Helium s'est arrêté. Réessaie."); }
            var rep = JsonSerializer.Deserialize<Reply>(line)!;
            return rep.Ok ? rep.Value : throw new InvalidOperationException(rep.Value);
        }
        finally { Gate.Release(); }
    }

    private static void Drop() { _pipe?.Dispose(); _pipe = null; }

    private static async Task Start()
    {
        Drop();
        var name = "helium-" + Guid.NewGuid().ToString("N");
        var pipe = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        try
        {
            Process? p;
            try { p = await Task.Run(() => Process.Start(new ProcessStartInfo(Environment.ProcessPath!, $"--worker {name} {Environment.ProcessId}") { UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden })); }
            catch (Win32Exception e) when (e.NativeErrorCode == 1223) { throw new OperationCanceledException("Autorisation refusée : rien n'a été changé."); }
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            try { await pipe.WaitForConnectionAsync(cts.Token); }
            catch (OperationCanceledException) { throw new InvalidOperationException("Le processus administrateur n'a pas démarré."); }
            if (!Native.GetNamedPipeClientProcessId(pipe.SafePipeHandle.DangerousGetHandle(), out var pid) || p == null || pid != p.Id)
                throw new InvalidOperationException("Connexion inattendue refusée.");
        }
        catch { pipe.Dispose(); throw; }
        _pipe = pipe;
        _r = new StreamReader(pipe, new UTF8Encoding(false));
        _w = new StreamWriter(pipe, new UTF8Encoding(false)) { AutoFlush = true };
    }
}

public static class Worker
{
    public static int Run(string pipeName, int parent)
    {
        using var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut);
        pipe.Connect(10000);
        // Only obey the Helium that started us.
        if (!Native.GetNamedPipeServerProcessId(pipe.SafePipeHandle.DangerousGetHandle(), out var pid) || pid != parent) return 2;
        if (!string.Equals(Native.ProcessPath(pid), Environment.ProcessPath, StringComparison.OrdinalIgnoreCase)) return 3;
        Reg.UserSid = SidOf(pid);
        if (Reg.UserSid == null) return 4;

        using var r = new StreamReader(pipe, new UTF8Encoding(false));
        using var w = new StreamWriter(pipe, new UTF8Encoding(false)) { AutoFlush = true };
        try
        {
            while (r.ReadLine() is { } line)
            {
                Reply rep;
                try { var q = JsonSerializer.Deserialize<Request>(line)!; rep = new(true, q.Op is "apply" or "revert" or "dns" ? Alone(() => Handle(q)) : Handle(q)); }
                catch (Exception e) { rep = new(false, e.Message); }
                w.WriteLine(JsonSerializer.Serialize(rep));
            }
        }
        catch (IOException) { } // the interface closed
        finally { FpsTrace.Stop(); }
        return 0;
    }

    /// <summary>Settings of the whole PC are changed by one session at a time.</summary>
    internal static T Alone<T>(Func<T> act)
    {
        Mutex m;
        try { m = new Mutex(false, @"Global\Helium-Machine"); } catch (UnauthorizedAccessException) { return act(); } // name taken by another program
        using (m)
        {
            bool mine; try { mine = m.WaitOne(60000); } catch (AbandonedMutexException) { mine = true; }
            if (!mine) throw new InvalidOperationException("Une autre session modifie déjà les réglages de ce PC. Réessaie dans un instant.");
            try { return act(); } finally { m.ReleaseMutex(); }
        }
    }

    internal static string? SidOf(uint pid)
    {
        var h = Native.OpenProcess(0x1000, false, pid);
        if (h == IntPtr.Zero) return null;
        try
        {
            if (!Native.OpenProcessToken(h, 8, out var t)) return null;
            try { using var id = new WindowsIdentity(t); return id.User?.Value; } finally { Native.CloseHandle(t); }
        }
        finally { Native.CloseHandle(h); }
    }

    private static Tweak AdminTweak(string id) => Catalog.Find(id) is { Admin: true } t ? t : throw new ArgumentException("Réglage inconnu.");

    private static string Handle(Request q)
    {
        switch (q.Op)
        {
            case "apply":
                var t = AdminTweak(q.A); var v = int.Parse(q.B);
                if (v < 0 || v >= t.Variants.Length) throw new ArgumentException("Choix inconnu.");
                Engine.Apply(t, v); return "";
            case "revert": Engine.Revert(AdminTweak(q.A), q.B == "1"); return "";
            case "startup": StartupApps.SetMachine(q.A, q.B, q.C == "1"); return "";
            case "clean": return Cleaner.CleanMachine(q.A).ToString();
            case "measure": return Cleaner.MeasureMachine(q.A).ToString();
            case "dns": Dns.Set(q.A, q.B); return "";
            case "fps": return FpsTrace.Read(uint.Parse(q.A));
            case "hello": return ""; // only asks for the Windows permission
            case "bench": FpsTrace.BenchBegin(uint.Parse(q.A)); return "";
            case "benchend": return FpsTrace.BenchEnd();
            case "fpsstop": FpsTrace.Stop(); return "";
            case "restorepoint":
                Sys.Run(@"WindowsPowerShell\v1.0\powershell.exe", "-NoProfile -NonInteractive -Command \"$ErrorActionPreference='Stop'; Checkpoint-Computer -Description 'Helium' -RestorePointType MODIFY_SETTINGS -WarningAction Stop\"", true, 180000);
                return "";
            default: throw new ArgumentException("Action inconnue.");
        }
    }
}

/// <summary>Entry point of the interface for any change: picks the right process, then makes the change live.</summary>
public static class Do
{
    public static event Action? Changed;

    public static async Task Apply(Tweak t, int variant = 0)
    {
        if (t.Admin) await Elevated.Call("apply", t.Id, variant.ToString()); else await Task.Run(() => Engine.Apply(t, variant));
        await Settle(t);
    }
    /// <summary>"saved": only if there is still something saved. Asked from a list, which may show what was undone since.</summary>
    public static async Task Revert(Tweak t, bool saved = false)
    {
        if (t.Admin) await Elevated.Call("revert", t.Id, saved ? "1" : ""); else await Task.Run(() => Engine.Revert(t, saved));
        await Settle(t);
    }
    /// <summary>Undoes several tweaks, administrator ones first so that a refusal stops everything. Returns how many failed.</summary>
    public static async Task<(int bad, Restart need)> RevertAll(IEnumerable<Tweak> l)
    {
        int bad = 0; var need = Restart.None;
        foreach (var t in l.OrderByDescending(t => t.Admin))
            try { await Revert(t, true); if (t.Restart > need) need = t.Restart; } catch (OperationCanceledException) { throw; } catch { bad++; }
        return (bad, need);
    }
    private static async Task Settle(Tweak t)
    {
        await Task.Run(() => { t.After?.Invoke(); if (t.Restart is Restart.None or Restart.Explorer) Live.Shell(); });
        Changed?.Invoke();
    }
}
