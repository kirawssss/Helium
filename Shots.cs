using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Helium.Core;

namespace Helium;

/// <summary>Development helpers: draws the icon, and every page off screen.</summary>
internal static class Shots
{
    private static void Save(FrameworkElement e, double scale, string file)
    {
        var b = new RenderTargetBitmap((int)Math.Round(e.ActualWidth * scale), (int)Math.Round(e.ActualHeight * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        b.Render(e); var p = new PngBitmapEncoder(); p.Frames.Add(BitmapFrame.Create(b)); using var f = File.Create(file); p.Save(f);
    }
    public static int Icon(string dir)
    {
        int[] sizes = [16, 20, 24, 32, 48, 64, 256];
        var png = sizes.Select(s =>
        {
            var e = Shell.Element(s); e.Measure(new Size(s, s)); e.Arrange(new Rect(0, 0, s, s)); e.UpdateLayout();
            var f = Path.Combine(dir, s + ".png"); Save(e, 1, f); var d = File.ReadAllBytes(f); File.Delete(f); return d;
        }).ToArray();
        using var w = new BinaryWriter(File.Create(Path.Combine(dir, "helium.ico")));
        w.Write((short)0); w.Write((short)1); w.Write((short)sizes.Length);
        int at = 6 + 16 * sizes.Length;
        for (int i = 0; i < sizes.Length; i++) { w.Write((byte)sizes[i]); w.Write((byte)sizes[i]); w.Write((short)0); w.Write((short)1); w.Write((short)32); w.Write(png[i].Length); w.Write(at); at += png[i].Length; }
        foreach (var p in png) w.Write(p);
        return 0;
    }
    /// <summary>"only" limits the run to some pages, so that several runs can share the work.</summary>
    public static int All(string dir, string[] only)
    {
        if (only.Contains("en")) { Lang.Use("en"); only = only.Where(x => x != "en").ToArray(); }
        var s = new Shell { Left = -6000, Top = -6000, WindowStartupLocation = WindowStartupLocation.Manual, ShowInTaskbar = false, ShowActivated = false };
        s.Show();
        void Wait(int ms) { var f = new DispatcherFrame(); new DispatcherTimer(TimeSpan.FromMilliseconds(ms), DispatcherPriority.Background, (t, _) => { ((DispatcherTimer)t!).Stop(); f.Continue = false; }, s.Dispatcher).Start(); Dispatcher.PushFrame(f); }
        void Shot(string n, int ms) { Wait(ms); Save((FrameworkElement)s.Content, 1, Path.Combine(dir, n + ".png")); }
        if (only.Length == 0 || only.Contains("accueil")) Shot("accueil", 400);
        foreach (var (w, pages) in new[] { (World.Optimize, Shell.OptPages), (World.Customize, Shell.CusPages) })
            foreach (var p in pages.Where(p => only.Length == 0 || only.Contains(p.Id))) { s.Go(w, p.Id); Shot(p.Id, p.Id switch { "vue" => 4500, "clic" or "demarrage" or "nettoyage" or "applis" or "reseau" or "analyse" => 5000, _ => 900 }); }
        if (only.Contains("maj"))
        {
            s.ShowUpdate(new Update(new(9, 9, 0), "", "", 1, ""), -1); s.Go(World.Optimize, "vue"); Shot("maj", 300);
            s.ShowAppPage(); Shot("maj-page", 500);
        }
        if (only.Contains("clic"))
        {
            // the three states with made-up work: nothing is applied or deleted
            var plan = new AllIn.Plan(Catalog.All.Where(t => t is { World: World.Optimize, Recommended: true }).ToList(), Cleaner.Items.Where(i => i.Default).ToList(), 7_600_000_000);
            s.Go(World.Optimize, "clic"); var pg = (Pages.AllInPage)s.Page; Wait(4000); pg.Offer(plan); Shot("clic-1", 300);
            s.Dispatcher.InvokeAsync(() => pg.Start(plan, t => System.Threading.Tasks.Task.Delay(60), async c => { await System.Threading.Tasks.Task.Delay(60); return c.Id == "temp" ? 4_100_000_000 : 0; }));
            Shot("clic-2", 700); Shot("clic-3", 4500);
        }
        if (only.Contains("analyse2"))
        {
            // made-up PC with everything wrong
            s.Go(World.Optimize, "analyse"); var an = (Pages.AnalysePage)s.Page; Wait(4000);
            an.Show([new("x", 60, 180, 2560, 1440), new("y", 60, 60, 1080, 1920)], [new(4800, 4800, "CMH32GX5M2E6000C36", 16384)], ["A", "B"], [@"C:\Jeux\Exemple.exe"], [@"C:\Jeux\Exemple.exe"], (false, true, false), true, [(@"C:\x\Navigateur.exe", 12)]);
            Shot("analyse-2", 400);
        }
        if (only.Contains("mesure2"))
        {
            BenchRun R(bool after, double fps) => new() { Game = @"C:\Jeux\Exemple\Exemple.exe", After = after, When = DateTime.Now, Cpu = 41, Gpu = 97, Low = fps * .74, Hitches = after ? 2 : 5, Slices = Enumerable.Range(0, 11).Select(i => fps + i % 3).ToList() };
            Settings.Current.Runs = [R(false, 118), R(false, 119), R(true, 131), R(true, 130)];
            s.Go(World.Optimize, "mesure"); Shot("mesure-2", 400);
            s.Go(World.Customize, "themes"); s.Trial("Néon", 15, () => { }); Shot("essai", 400); s.EndTrial(true);
            int undone = 0; s.Trial("Néon", 1, () => undone++); Wait(1800); s.Trial("Néon", 1, () => undone += 10); s.EndTrial(true); Wait(1500);
            if (undone != 1) return 3; // comes back alone, once, and never after "keep"
        }
        s.Close();
        if (Lang.En) lock (Lang.Missing) File.WriteAllLines(Path.Combine(dir, $"sans-anglais-{only.FirstOrDefault()}.txt"), Lang.Missing);
        return 0;
    }
}
