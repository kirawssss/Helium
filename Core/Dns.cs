using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace Helium.Core;

public sealed record DnsProvider(string Id, string Name, string Text, string[] V4, string[] V6);

public static class Dns
{
    public static readonly DnsProvider[] Providers =
    [
        new("cloudflare", "Cloudflare", "Rapide, ne garde pas d'historique nominatif.", ["1.1.1.1", "1.0.0.1"], ["2606:4700:4700::1111", "2606:4700:4700::1001"]),
        new("quad9", "Quad9", "Bloque les sites malveillants connus.", ["9.9.9.9", "149.112.112.112"], ["2620:fe::fe", "2620:fe::9"]),
        new("google", "Google", "Très stable, garde des journaux temporaires.", ["8.8.8.8", "8.8.4.4"], ["2001:4860:4860::8888", "2001:4860:4860::8844"]),
        new("adguard", "AdGuard", "Bloque une partie des publicités et des traqueurs.", ["94.140.14.14", "94.140.15.15"], ["2a10:50c0::ad1:ff", "2a10:50c0::ad2:ff"]),
    ];
    private const string Backup = @"Software\Helium\Dns";
    private static string V4Key(string guid) => @"SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\Interfaces\" + guid;
    private static string V6Key(string guid) => @"SYSTEM\CurrentControlSet\Services\Tcpip6\Parameters\Interfaces\" + guid;

    /// <summary>The card that really carries internet traffic (not a VPN or virtual machine adapter).</summary>
    public static NetworkInterface? Active()
    {
        try
        {
            using var s = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, 0);
            s.Connect("1.1.1.1", 53); // no packet is sent: this only asks Windows for the route
            var ip = ((IPEndPoint)s.LocalEndPoint!).Address;
            return NetworkInterface.GetAllNetworkInterfaces().FirstOrDefault(n => n.GetIPProperties().UnicastAddresses.Any(a => a.Address.Equals(ip)));
        }
        catch (SocketException) { return null; }
    }
    private static int Index(NetworkInterface n) => n.Supports(NetworkInterfaceComponent.IPv4) ? n.GetIPProperties().GetIPv4Properties().Index : n.GetIPProperties().GetIPv6Properties().Index;
    public static string[] Servers(NetworkInterface n) => n.GetIPProperties().DnsAddresses.Where(a => a.AddressFamily == AddressFamily.InterNetwork).Select(a => a.ToString()).ToArray();
    public static bool HasBackup(NetworkInterface n) => Reg.Get(Scope.Machine, Backup, n.Id) != null;

    /// <summary>Every card Helium changed, plugged in or not.</summary>
    internal static List<string> Changed() { using var k = Reg.Open(Scope.Machine, Backup); return [.. k?.GetValueNames() ?? []]; }

    private static NetworkInterface? Card(string guid) => NetworkInterface.GetAllNetworkInterfaces().FirstOrDefault(n => string.Equals(n.Id, guid, StringComparison.OrdinalIgnoreCase));

    /// <summary>Puts back the addresses found before the first change. The backup goes away only once both families are seen to be back.</summary>
    internal static void Restore(string guid)
    {
        if ((Reg.Get(Scope.Machine, Backup, guid) as string)?.Split('|') is not [var a, var b]) throw new InvalidOperationException("Il n'y a plus de DNS d'origine à remettre pour cette carte : c'est déjà fait.");
        var nic = Card(guid);
        void Family(NetworkInterfaceComponent c, string name, string key, string saved)
        {
            // card unplugged, or this protocol switched off on it: Windows reads the value when it comes back
            if (nic?.Supports(c) != true) { Direct(key, saved); return; }
            var want = Addresses(saved); Put(name, Index(nic), want, false); Check(key, want);
        }
        Family(NetworkInterfaceComponent.IPv4, "ipv4", V4Key(guid), a); Family(NetworkInterfaceComponent.IPv6, "ipv6", V6Key(guid), b);
        Reg.Delete(Scope.Machine, Backup, guid);
    }
    private static void Direct(string path, string servers) { using (var k = Reg.Open(Scope.Machine, path)) if (k == null) return; Reg.Set(Scope.Machine, path, "NameServer", servers, RegistryValueKind.String); }

    /// <summary>Median answer time in milliseconds over five questions, null when the server does not answer.</summary>
    public static async Task<double?> Measure(string server)
    {
        if (!IPAddress.TryParse(server, out var ip)) return null;
        var times = new System.Collections.Generic.List<double>();
        string[] names = ["example.com", "wikipedia.org", "github.com", "microsoft.com", "mozilla.org"];
        foreach (var name in names)
        {
            try
            {
                using var u = new UdpClient(ip.AddressFamily);
                u.Connect(ip, 53);
                var sw = Stopwatch.StartNew();
                await u.SendAsync(Query(name));
                await u.ReceiveAsync().WaitAsync(TimeSpan.FromMilliseconds(900));
                times.Add(sw.Elapsed.TotalMilliseconds);
            }
            catch (Exception e) when (e is SocketException or TimeoutException) { }
        }
        if (times.Count < 3) return null;
        times.Sort();
        return times[times.Count / 2];
    }
    private static byte[] Query(string host)
    {
        var b = new System.Collections.Generic.List<byte> { (byte)Random.Shared.Next(256), (byte)Random.Shared.Next(256), 1, 0, 0, 1, 0, 0, 0, 0, 0, 0 };
        foreach (var l in host.Split('.')) { b.Add((byte)l.Length); b.AddRange(System.Text.Encoding.ASCII.GetBytes(l)); }
        b.AddRange(new byte[] { 0, 0, 1, 0, 1 });
        return b.ToArray();
    }

    /// <summary>Runs in the elevated helper, for the card with this identifier. "restore" puts back what was there before the first change.</summary>
    internal static void Set(string guid, string id)
    {
        if (id == "restore") Restore(guid);
        else
        {
            var p = Providers.FirstOrDefault(x => x.Id == id) ?? throw new ArgumentException("Serveur inconnu.");
            var nic = Card(guid); if (nic?.Supports(NetworkInterfaceComponent.IPv4) != true) throw new ArgumentException("Carte réseau introuvable.");
            if (!HasBackup(nic))
                Reg.Set(Scope.Machine, Backup, nic.Id, (Reg.Get(Scope.Machine, V4Key(nic.Id), "NameServer") as string ?? "") + "|" + (Reg.Get(Scope.Machine, V6Key(nic.Id), "NameServer") as string ?? ""), RegistryValueKind.String);
            Put("ipv4", Index(nic), p.V4, true);
            Put("ipv6", Index(nic), p.V6, nic.Supports(NetworkInterfaceComponent.IPv6));
        }
        Sys.Run("ipconfig.exe", "/flushdns", false);
    }
    internal static bool SameServers(string? now, string[] want) => Addresses(now ?? "").Select(IPAddress.Parse).SequenceEqual(want.Select(IPAddress.Parse));
    private static void Check(string path, string[] want)
    {
        for (int i = 0; i < 10; i++) { if (SameServers(Reg.Get(Scope.Machine, path, "NameServer") as string, want)) return; System.Threading.Thread.Sleep(200); }
        throw new InvalidOperationException("Le DNS d'origine n'est pas entièrement revenu. Sa sauvegarde est gardée : réessaie.");
    }
    private static string[] Addresses(string s) => s.Split([',', ' '], StringSplitOptions.RemoveEmptyEntries).Where(x => IPAddress.TryParse(x, out _)).ToArray();
    private static void Put(string family, int index, string[] a, bool must)
    {
        if (a.Length == 0) { Sys.Run("netsh.exe", $"interface {family} set dnsservers name={index} source=dhcp", must); return; }
        Sys.Run("netsh.exe", $"interface {family} set dnsservers name={index} source=static address={a[0]} validate=no", must);
        for (int i = 1; i < a.Length; i++) Sys.Run("netsh.exe", $"interface {family} add dnsservers name={index} address={a[i]} index={i + 1} validate=no", must);
    }
}
