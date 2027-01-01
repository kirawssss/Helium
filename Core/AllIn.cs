using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Helium.Core;

/// <summary>Everything that suits almost everyone, in one go: the recommended tweaks, then the default cleaning.</summary>
public static class AllIn
{
    public sealed record Plan(List<Tweak> Tweaks, List<CleanItem> Clean, long Bytes) { public bool Empty => Tweaks.Count == 0 && Clean.Count == 0; }
    public sealed record Result(List<Tweak> Done, long Freed, List<string> Errors, Restart Restart);

    /// <summary>What is left to undo from that press: not what was undone since, nor what was put back by hand afterwards.</summary>
    public static List<Tweak> Remaining(Batch b, IEnumerable<Change> history) => history.Where(c => b.Ids.Contains(c.Tweak.Id) && c.When.ToUniversalTime() <= b.When).Select(c => c.Tweak).ToList();

    public static async Task<Plan> Look()
    {
        var todo = await Task.Run(() => Catalog.All.Where(t => t is { World: World.Optimize, Recommended: true, Expert: false } && t.Available && !t.IsOn).ToList());
        var admin = todo.Any(t => t.Admin) || Elevated.Connected;
        var sizes = await Task.WhenAll(Cleaner.Items.Where(i => i.Default).Select(async i => (i, n: await Cleaner.Measure(i))));
        // Windows hides some folders from ordinary programs: one that looks empty is worth a try only if the permission is asked anyway
        var clean = sizes.Where(x => x.n > 0 || x.i.Admin && admin && todo.Count > 0).ToList();
        return new(todo, clean.Select(x => x.i).ToList(), clean.Sum(x => x.n));
    }

    /// <summary>Administrator work goes first, so that a refusal at the Windows prompt stops everything before any change.</summary>
    public static async Task<Result> Run(Plan p, Func<Tweak, Task> apply, Func<CleanItem, Task<long>> clean, Action<int, int, string> step)
    {
        var done = new List<Tweak>(); var errors = new List<string>(); var need = Restart.None; long freed = 0; int at = 0, total = p.Tweaks.Count + p.Clean.Count; var started = false;
        var work = p.Tweaks.Select(t => (admin: t.Admin, title: t.Title, run: (Func<Task>)(async () => { await apply(t); done.Add(t); if (t.Restart > need) need = t.Restart; })))
            .Concat(p.Clean.Select(c => (admin: c.Admin, title: c.Title, run: (Func<Task>)(async () => freed += await clean(c)))));
        foreach (var w in work.OrderByDescending(w => w.admin))
        {
            step(at++, total, w.title);
            try { await w.run(); started = true; }
            catch (OperationCanceledException) when (!started) { throw; }
            catch (Exception e) { errors.Add($"{w.title} : {e.Message}"); }
        }
        step(total, total, "");
        return new(done, freed, errors, need);
    }
}
