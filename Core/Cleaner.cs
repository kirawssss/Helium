using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace Helium.Core;

public sealed record CleanItem(string Id, string Title, string Text, bool Default, bool Admin = false);

/// <summary>Deletes only files that Windows or applications rebuild by themselves. Never follows links, skips what is in use.</summary>
public static class Cleaner
{
    private static string Local => Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    private static string Win => Environment.GetFolderPath(Environment.SpecialFolder.Windows);

    public static readonly CleanItem[] Items =
    [
        new("temp", "Fichiers temporaires", "Laissés par les applications, vieux de plus de deux jours.", true),
        new("wtemp", "Fichiers temporaires de Windows", "Vieux de plus de deux jours.", true, true),
        new("wupdate", "Téléchargements de Windows Update", "Il reprendra ceux qu'il n'a pas encore installés. Utile surtout quand une mise à jour reste bloquée.", false, true),
        new("dumps", "Rapports de plantage", "Utiles seulement pour enquêter sur un crash.", true),
        new("browsers", "Cache des navigateurs", "Chrome, Edge, Brave et Firefox. Tes mots de passe, onglets et sessions restent.", false),
        new("thumbs", "Miniatures de l'Explorateur", "Recréées à l'ouverture des dossiers.", false),
        new("shaders", "Cache des shaders", "Recréé par les jeux, avec des saccades au premier lancement. Utile après un changement de pilote.", false),
        new("bin", "Corbeille", "Suppression définitive.", false),
    ];

    private static IEnumerable<(string dir, TimeSpan age, string pattern)> Targets(string id)
    {
        var old = TimeSpan.FromDays(2);
        switch (id)
        {
            case "temp": yield return (Path.Combine(Local, "Temp"), old, "*"); break;
            case "wtemp": yield return (Path.Combine(Win, "Temp"), old, "*"); break;
            case "wupdate": yield return (Path.Combine(Win, "SoftwareDistribution", "Download"), TimeSpan.Zero, "*"); break;
            case "dumps":
                yield return (Path.Combine(Local, "CrashDumps"), TimeSpan.Zero, "*");
                yield return (Path.Combine(Local, "Microsoft", "Windows", "WER", "ReportArchive"), TimeSpan.Zero, "*");
                yield return (Path.Combine(Local, "Microsoft", "Windows", "WER", "ReportQueue"), TimeSpan.Zero, "*");
                break;
            case "thumbs": yield return (Path.Combine(Local, "Microsoft", "Windows", "Explorer"), TimeSpan.Zero, "thumbcache_*.db"); break;
            case "shaders":
                yield return (Path.Combine(Local, "D3DSCache"), TimeSpan.Zero, "*");
                yield return (Path.Combine(Local, "NVIDIA", "DXCache"), TimeSpan.Zero, "*");
                yield return (Path.Combine(Local, "NVIDIA", "GLCache"), TimeSpan.Zero, "*");
                yield return (Path.Combine(Local, "AMD", "DxCache"), TimeSpan.Zero, "*");
                break;
            case "browsers":
                foreach (var root in new[] { @"Google\Chrome\User Data", @"Microsoft\Edge\User Data", @"BraveSoftware\Brave-Browser\User Data" }.Select(x => Path.Combine(Local, x)).Where(Directory.Exists))
                    foreach (var prof in Directory.EnumerateDirectories(root))
                        foreach (var c in new[] { "Cache", "Code Cache", "GPUCache" })
                            yield return (Path.Combine(prof, c), TimeSpan.Zero, "*");
                var ff = Path.Combine(Local, @"Mozilla\Firefox\Profiles");
                if (Directory.Exists(ff)) foreach (var prof in Directory.EnumerateDirectories(ff)) yield return (Path.Combine(prof, "cache2"), TimeSpan.Zero, "*");
                break;
        }
    }

    public static async Task<long> Measure(CleanItem i)
    {
        if (i.Id == "bin")
        {
            var q = new Native.SHQUERYRBINFO { cbSize = Marshal.SizeOf<Native.SHQUERYRBINFO>() };
            return Native.SHQueryRecycleBin(null, ref q) == 0 ? q.i64Size : 0;
        }
        if (i.Admin && Elevated.Connected) return long.Parse(await Elevated.Call("measure", i.Id));
        return await Task.Run(() => Walk(i.Id, false));
    }
    public static async Task<long> Clean(CleanItem i)
    {
        if (i.Id == "bin") { var size = await Measure(i); return Native.SHEmptyRecycleBin(IntPtr.Zero, null, 7) == 0 ? size : 0; }
        if (i.Admin) return long.Parse(await Elevated.Call("clean", i.Id));
        return await Task.Run(() => Walk(i.Id, true));
    }
    private static void CheckMachine(string id) { if (Items.FirstOrDefault(x => x.Id == id) is not { Admin: true }) throw new ArgumentException("Élément inconnu."); }
    internal static long MeasureMachine(string id) { CheckMachine(id); return Walk(id, false); }
    internal static long CleanMachine(string id)
    {
        CheckMachine(id);
        if (id != "wupdate") return Walk(id, true);
        var was = Native.ServiceRunning("wuauserv") == true;
        if (was) Sys.Run("net.exe", "stop wuauserv /y", false);
        try
        {
            if (Native.ServiceRunning("wuauserv") != false) throw new InvalidOperationException("Windows Update travaille en ce moment. Réessaie plus tard.");
            return Walk(id, true);
        }
        finally { if (was && Native.ServiceRunning("wuauserv") == false) Sys.Run("net.exe", "start wuauserv", false); }
    }

    private static long Walk(string id, bool delete) => Targets(id).Where(t => Direct(t.dir, t.dir.StartsWith(Win, StringComparison.OrdinalIgnoreCase) ? Win : Local)).Sum(t => Folder(t.dir, t.age, t.pattern, delete));

    /// <summary>True when no folder between the root and this one is a link leading somewhere else.</summary>
    internal static bool Direct(string dir, string root) => Native.RealPath(root) is { } r && string.Equals(Native.RealPath(dir), r + dir[root.Length..], StringComparison.OrdinalIgnoreCase);

    /// <summary>Size of what matches, and its deletion when asked. Counts only what was really deleted.</summary>
    public static long Folder(string dir, TimeSpan age, string pattern, bool delete) => Folder(dir, age, pattern, delete, delete ? Native.RealPath(dir) : null);

    private static long Folder(string dir, TimeSpan age, string pattern, bool delete, string? real)
    {
        if (delete && real == null) return 0;
        var root = new DirectoryInfo(dir);
        if (!root.Exists || root.Attributes.HasFlag(FileAttributes.ReparsePoint)) return 0;
        long total = 0;
        var limit = DateTime.UtcNow - age;
        try
        {
            foreach (var f in root.EnumerateFiles(pattern))
            {
                try
                {
                    if (f.Attributes.HasFlag(FileAttributes.ReparsePoint) || age > TimeSpan.Zero && (f.LastWriteTimeUtc > limit || f.CreationTimeUtc > limit)) continue;
                    var n = f.Length;
                    if (delete && !Native.DeleteAt(f.FullName, real + "\\" + f.Name, age > TimeSpan.Zero ? limit : null)) continue;
                    total += n;
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            }
            if (pattern == "*")
                foreach (var d in root.EnumerateDirectories())
                {
                    if (d.Attributes.HasFlag(FileAttributes.ReparsePoint)) continue;
                    total += Folder(d.FullName, age, pattern, delete, real + "\\" + d.Name);
                    if (delete && (age == TimeSpan.Zero || d.CreationTimeUtc < limit)) Native.DeleteAt(d.FullName, real + "\\" + d.Name); // refused by Windows when not empty
                }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return total;
    }

    public static string Size(long b) => b >= 1L << 30 ? $"{b / (double)(1L << 30):0.0} Go" : b >= 1 << 20 ? $"{b / (double)(1 << 20):0} Mo" : b > 0 ? $"{Math.Max(1, b / 1024)} Ko" : "Vide";
}
