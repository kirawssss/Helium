using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Helium.Core;

public sealed class BenchRun
{
    public string Game { get; set; } = "";
    public bool After { get; set; }
    public DateTime When { get; set; }
    public double Low { get; set; }
    public double Cpu { get; set; }
    public double? Gpu { get; set; }
    /// <summary>Frames per second over each slice of five seconds: their spread tells how far the result can be trusted.</summary>
    public List<double> Slices { get; set; } = [];
}

/// <summary>Same scene, before and after a change: says whether the difference is real or just noise.</summary>
public static class Bench
{
    public enum Step { Idle, Waiting, Running }
    public sealed record Verdict(double Before, double After, double Percent, bool Real);

    public const int Seconds = 60;
    public static Step State { get; private set; }
    public static int Left { get; private set; }
    public static bool IsAfter { get; private set; }
    /// <summary>Raised on any thread.</summary>
    public static event Action? Changed;
    private static CancellationTokenSource? _stop;

    public static void Cancel() => _stop?.Cancel();

    public static async Task<BenchRun> Measure(bool after)
    {
        if (State != Step.Idle) throw new InvalidOperationException("Une mesure est déjà en cours.");
        using var stop = _stop = new CancellationTokenSource();
        double cpu = 0, gpu = 0; int n = 0, ng = 0;
        void On(Sample s) { if (State != Step.Running) return; cpu += s.Cpu; n++; if (s.Gpu is { } g) { gpu += g; ng++; } }
        Monitor.Updated += On; IsAfter = after;
        try
        {
            var (pid, text) = await Run((op, a) => Elevated.Call(op, a), () => GameWatcher.ForegroundGame, 1000, stop.Token);
            var path = Native.ProcessPath(pid) ?? throw new InvalidOperationException("Le jeu s'est fermé avant la fin de la mesure.");
            var run = Parse(text); run.Game = path; run.After = after; run.When = DateTime.Now; run.Cpu = n > 0 ? cpu / n : 0; run.Gpu = ng > 0 ? gpu / ng : null;
            Settings.Current.Runs = [.. Settings.Current.Runs, run]; Settings.Save();
            return run;
        }
        catch (TaskCanceledException) { throw new OperationCanceledException("Mesure annulée."); }
        finally
        {
            Monitor.Updated -= On; _stop = null; Set(Step.Idle, 0);
            if (Elevated.Connected) try { await Elevated.Call(Settings.Current.GameOverlay.Enabled ? "benchend" : "fpsstop"); } catch (InvalidOperationException) { }
        }
    }
    private static void Set(Step s, int left) { State = s; Left = left; Changed?.Invoke(); }

    /// <summary>Waits for a game to stay in front five seconds, then counts its frames for a minute. "second" is shorter in tests.</summary>
    internal static async Task<(uint pid, string result)> Run(Func<string, string, Task<string>> call, Func<uint> front, int second, CancellationToken stop)
    {
        await call("bench", "0"); // asks for the Windows permission now, not in the middle of the game
        Set(Step.Waiting, 0);
        uint pid = 0; int steady = 0;
        for (int i = 0; steady < 5; i++)
        {
            if (i >= 300) throw new InvalidOperationException("Aucun jeu n'est passé au premier plan : la mesure est annulée.");
            await Task.Delay(second, stop);
            var f = front(); steady = f != 0 && f == pid ? steady + 1 : 0; pid = f;
        }
        await call("bench", pid.ToString(CultureInfo.InvariantCulture));
        if (second == 1000) System.Media.SystemSounds.Asterisk.Play();
        int away = 0;
        for (int left = Seconds; left > 0; left--)
        {
            Set(Step.Running, left);
            await Task.Delay(second, stop);
            if ((away = front() == pid ? 0 : away + 1) >= 3) throw new InvalidOperationException("Tu as quitté le jeu pendant la mesure : elle est annulée.");
        }
        var r = await call("benchend", "");
        if (second == 1000) System.Media.SystemSounds.Asterisk.Play();
        if (r == "") throw new InvalidOperationException("Aucune image mesurée : ce jeu n'est pas lisible de cette façon.");
        return (pid, r);
    }

    /// <summary>Frame times (100 ns) to "1% low|slice,slice…".</summary>
    internal static string Compute(List<long> t)
    {
        t.Sort();
        const long slice = 50_000_000;
        if (t.Count < 100 || t[^1] - t[0] < 3 * slice) return "";
        var gaps = new List<long>(t.Count); for (int i = 1; i < t.Count; i++) if (t[i] > t[i - 1]) gaps.Add(t[i] - t[i - 1]);
        gaps.Sort();
        var worst = gaps.Skip((int)(gaps.Count * .99)).DefaultIfEmpty(gaps[^1]).Average();
        var slices = new List<double>();
        for (long from = t[0]; from + slice <= t[^1]; from += slice) slices.Add(t.Count(x => x >= from && x < from + slice) / 5.0);
        var c = CultureInfo.InvariantCulture;
        return (1e7 / worst).ToString("0.0", c) + "|" + string.Join(',', slices.Select(x => x.ToString("0.0", c)));
    }
    internal static BenchRun Parse(string s)
    {
        var p = s.Split('|'); var c = CultureInfo.InvariantCulture;
        return new() { Low = double.Parse(p[0], c), Slices = p[1].Split(',').Select(x => double.Parse(x, c)).ToList() };
    }

    /// <summary>Real only if it is both larger than the noise of the measure and large enough to matter (3 %).</summary>
    public static Verdict? Compare(IEnumerable<BenchRun> runs)
    {
        var a = runs.Where(r => !r.After).SelectMany(r => r.Slices).ToList(); var b = runs.Where(r => r.After).SelectMany(r => r.Slices).ToList();
        if (a.Count < 3 || b.Count < 3) return null;
        double ma = a.Average(), mb = b.Average();
        static double Var(List<double> l, double m) => l.Sum(x => (x - m) * (x - m)) / (l.Count - 1);
        var noise = Math.Sqrt(Var(a, ma) / a.Count + Var(b, mb) / b.Count);
        var d = mb - ma;
        return new(ma, mb, ma > 0 ? d / ma * 100 : 0, Math.Abs(d) > Math.Max(.03 * ma, 2.5 * noise));
    }
}
