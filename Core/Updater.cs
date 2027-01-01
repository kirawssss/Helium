using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Helium.Core;

public sealed record Update(Version Version, string Notes, string Url, long Size, string Sha256);

/// <summary>
/// Looks for a newer release on GitHub, downloads its installer, checks it against the fingerprint GitHub publishes,
/// and starts it once the person agrees. Nothing about the person or the PC is sent.
/// </summary>
public static class Updater
{
    public const string Repo = "kirawssss/Helium", Asset = "Helium-Setup.exe";
    private const string Api = "https://api.github.com/repos/" + Repo + "/releases/latest", Files = "https://github.com/" + Repo + "/releases/download/";
    private const long MaxSize = 400L << 20;

    public static Version Current => typeof(Updater).Assembly.GetName().Version is { } v ? new(v.Major, v.Minor, v.Build) : new(0, 0, 0);
    public static Update? Available { get; private set; }
    /// <summary>Download progress in percent, -1 when idle.</summary>
    public static int Progress { get; private set; } = -1;
    /// <summary>Raised on any thread.</summary>
    public static event Action? Changed;

    private static readonly HttpClient Http = Client();
    private static HttpClient Client()
    {
        var h = new HttpClient { Timeout = TimeSpan.FromMinutes(20) };
        h.DefaultRequestHeaders.UserAgent.ParseAdd("Helium-Updater/" + Current);
        return h;
    }
    private static string Folder => Path.Combine(Settings.TestDir ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Helium"), "maj");
    private static Timer? _timer;

    public static void Start()
    {
        try { if (Directory.Exists(Folder)) foreach (var f in Directory.EnumerateFiles(Folder, "Helium-Setup*")) File.Delete(f); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        _timer = new Timer(async _ =>
        {
            if (!Settings.Current.AutoUpdate || Progress >= 0) return;
            try { await Check(); } catch (Exception e) when (e is HttpRequestException or InvalidDataException or OperationCanceledException) { } // offline: next time
        }, null, TimeSpan.FromSeconds(15), TimeSpan.FromHours(6));
    }

    public static async Task<Update?> Check()
    {
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        Available = await Latest(Api, Files, stop.Token);
        Changed?.Invoke();
        return Available;
    }

    /// <summary>The newer release, or null. A release without our installer or without its fingerprint is ignored.</summary>
    internal static async Task<Update?> Latest(string api, string files, CancellationToken stop)
    {
        using var r = await Http.GetAsync(api, stop);
        if (r.StatusCode == HttpStatusCode.NotFound) return null; // nothing published yet
        r.EnsureSuccessStatusCode();
        try
        {
            using var d = JsonDocument.Parse(await r.Content.ReadAsStringAsync(stop));
            var o = d.RootElement;
            if (!Version.TryParse(o.GetProperty("tag_name").GetString()?.TrimStart('v'), out var v)) return null;
            v = new(v.Major, v.Minor, Math.Max(0, v.Build));
            if (v <= Current) return null;
            var a = o.GetProperty("assets").EnumerateArray().FirstOrDefault(x => x.GetProperty("name").GetString() == Asset);
            if (a.ValueKind != JsonValueKind.Object) return null;
            var url = a.GetProperty("browser_download_url").GetString() ?? "";
            var sum = a.TryGetProperty("digest", out var g) ? g.GetString() ?? "" : "";
            var size = a.GetProperty("size").GetInt64();
            if (!url.StartsWith(files, StringComparison.Ordinal) || !sum.StartsWith("sha256:") || sum.Length != 71 || size is <= 0 or > MaxSize) return null;
            var notes = o.TryGetProperty("body", out var b) ? Lang.Notes(b.GetString() ?? "") : "";
            return new(v, notes.Length > 1500 ? notes[..1500] + "…" : notes, url, size, sum[7..]);
        }
        catch (Exception e) when (e is JsonException or System.Collections.Generic.KeyNotFoundException or InvalidOperationException or FormatException) { throw new InvalidDataException("Réponse de GitHub illisible.", e); }
    }

    /// <summary>Downloads and verifies. The returned file stays open so nothing can swap it before it runs.</summary>
    internal static async Task<FileStream> Download(Update u, Action<int> progress)
    {
        Directory.CreateDirectory(Folder);
        var path = Path.Combine(Folder, $"Helium-Setup-{Guid.NewGuid():N}.exe");
        FileStream? held = null;
        try
        {
            using (var r = await Http.GetAsync(u.Url, HttpCompletionOption.ResponseHeadersRead))
            {
                r.EnsureSuccessStatusCode();
                await using var i = await r.Content.ReadAsStreamAsync();
                await using var o = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                var b = new byte[1 << 17]; long at = 0; int n, last = -1;
                while ((n = await i.ReadAsync(b).AsTask().WaitAsync(TimeSpan.FromSeconds(60))) > 0)
                {
                    at += n;
                    if (at > u.Size) throw new InvalidDataException("Le fichier reçu ne correspond pas à celui publié. Rien n'a été installé.");
                    await o.WriteAsync(b.AsMemory(0, n));
                    var p = (int)(at * 100 / u.Size); if (p != last) progress(last = p);
                }
            }
            held = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (!Convert.ToHexString(await SHA256.HashDataAsync(held)).Equals(u.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Le fichier reçu ne correspond pas à celui publié. Rien n'a été installé.");
            return held;
        }
        catch { held?.Dispose(); try { File.Delete(path); } catch (IOException) { } throw; }
    }

    /// <summary>Hands over to the installer, which closes Helium, replaces it and opens it again.</summary>
    public static async Task Install()
    {
        if (Available is not { } u || Progress >= 0) return;
        Progress = 0; Changed?.Invoke();
        try
        {
            using var file = await Download(u, p => { Progress = p; Changed?.Invoke(); });
            try { using var p = await Task.Run(() => Process.Start(new ProcessStartInfo(file.Name, "/update") { UseShellExecute = true })); }
            catch (Win32Exception e) when (e.NativeErrorCode == 1223) { throw new OperationCanceledException("Autorisation refusée : Helium reste dans sa version actuelle."); }
        }
        catch (Exception e) when (e is HttpRequestException or TimeoutException or TaskCanceledException) { throw new InvalidOperationException("Le téléchargement a échoué. Vérifie ta connexion et réessaie."); }
        finally { Progress = -1; Changed?.Invoke(); }
    }
}
