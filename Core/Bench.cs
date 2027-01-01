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
    /// <summary>Frames that stayed on screen more than 50 ms. Null in measures made before 0.6.</summary>
    public int? Hitches { get; set; }
    public double Cpu { get; set; }
    public double? Gpu { get; set; }
    /// <summary>Frames per second over each slice of five seconds: their spread tells how far the result can be trusted.</summary>
    public List<double> Slices { get; set; } = [];
}

/// <summary>Same scene, before and after a change: says whether the difference is real or just noise.</summary>
public static class Bench
{
    public enum Step { Idle, Waiting, Running }
    public sealed record Verdict(double Before, double After, double Percent, bool Real, bool Enough);

    public const int Seconds = 60;
    public static Step State { get; private set; }
    public static int Left { get; private set; }
    public static bool IsAfter { get; private set; }
    /// <summary>Raised on any thread.</summary>
    public static event Action? Changed;
    private static CancellationTokenSource? _stop;
    private static int _taken;
    /// <summary>From the press on the button to the end of the cleaning up, the wait for the Windows permission included.</summary>
    public static bool Busy => _taken != 0;

    public static void Cancel() => _stop?.Cancel();

    public static async Task<BenchRun> Measure(bool after)
    {
        if (Interlocked.Exchange(ref _taken, 1) != 0) throw new InvalidOperationException("Une mesure est déjà en cours.");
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
            Monitor.Updated -= On; _stop = null;
            if (Elevated.Connected) try { await Elevated.Call("benchend"); } catch (Exception e) when (e is InvalidOperationException or IOException or ObjectDisposedException) { }
            _taken = 0; Set(Step.Idle, 0);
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

    /// <summary>Frame times (100 ns) between two instants to "1% low|slice,slice…". Empty when the frames stop long before the end.</summary>
    internal static string Compute(List<long> t, long start, long end)
    {
        t = t.Where(x => x >= start && x <= end).Order().ToList();
        const long slice = 50_000_000;
        if (t.Count < 100 || end - start < 3 * slice || t[0] > start + slice || t[^1] < end - slice) return "";
        var gaps = new List<long>(t.Count); for (int i = 1; i < t.Count; i++) if (t[i] > t[i - 1]) gaps.Add(t[i] - t[i - 1]);
        gaps.Sort();
        var worst = gaps.Skip((int)(gaps.Count * .99)).DefaultIfEmpty(gaps[^1]).Average();
        var slices = new List<double>();
        for (long from = start; from + slice <= end; from += slice) slices.Add(t.Count(x => x >= from && x < from + slice) / 5.0);
        var c = CultureInfo.InvariantCulture;
        return (1e7 / worst).ToString("0.0", c) + "|" + string.Join(',', slices.Select(x => x.ToString("0.0", c))) + "|" + gaps.Count(x => x > 500_000).ToString(c);
    }
    internal static BenchRun Parse(string s)
    {
        var p = s.Split('|'); var c = CultureInfo.InvariantCulture;
        return new() { Low = double.Parse(p[0], c), Slices = p[1].Split(',').Select(x => double.Parse(x, c)).ToList(), Hitches = p.Length > 2 ? int.Parse(p[2], c) : null };
    }

    // how many times the spread between measures a difference must exceed, for 2, 3, 4… degrees of freedom (Student, 95 %)
    private static readonly double[] Sure = [4.30, 3.18, 2.78, 2.57, 2.45, 2.36, 2.31];
    /// <summary>
    /// Real only if it is large enough to matter (3 %), larger than the noise inside the measures, and larger than what separates two
    /// measures of the same side. That last one needs two measures on each side: without them there is no verdict.
    /// </summary>
    public static Verdict? Compare(IEnumerable<BenchRun> runs)
    {
        var ra = runs.Where(r => !r.After && r.Slices.Count > 0).Select(r => r.Slices.Average()).ToList(); var rb = runs.Where(r => r.After && r.Slices.Count > 0).Select(r => r.Slices.Average()).ToList();
        var a = runs.Where(r => !r.After).SelectMany(r => r.Slices).ToList(); var b = runs.Where(r => r.After).SelectMany(r => r.Slices).ToList();
        if (a.Count < 3 || b.Count < 3) return null;
        double ma = a.Average(), mb = b.Average();
        static double Var(List<double> l, double m) => l.Sum(x => (x - m) * (x - m)) / (l.Count - 1);
        var noise = Math.Sqrt(Var(a, ma) / a.Count + Var(b, mb) / b.Count);
        var d = mb - ma; var enough = ra.Count > 1 && rb.Count > 1; double between = 0;
        if (enough)
        {
            int free = ra.Count + rb.Count - 2; double pa = ra.Average(), pb = rb.Average();
            var spread = (ra.Sum(x => (x - pa) * (x - pa)) + rb.Sum(x => (x - pb) * (x - pb))) / free;
            between = Sure[Math.Min(free - 2, Sure.Length - 1)] * Math.Sqrt(spread * (1.0 / ra.Count + 1.0 / rb.Count));
        }
        return new(ma, mb, ma > 0 ? d / ma * 100 : 0, enough && Math.Abs(d) > Math.Max(.03 * ma, Math.Max(2.5 * noise, between)), enough);
    }
}
