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
    public static int Index(NetworkInterface n) => n.GetIPProperties().GetIPv4Properties().Index;
    public static string[] Servers(NetworkInterface n) => n.GetIPProperties().DnsAddresses.Where(a => a.AddressFamily == AddressFamily.InterNetwork).Select(a => a.ToString()).ToArray();
    public static bool HasBackup(NetworkInterface n) => Reg.Get(Scope.Machine, Backup, n.Id) != null;

    internal static IEnumerable<int> Changed()
    {
        foreach (var n in NetworkInterface.GetAllNetworkInterfaces()) if (n.Supports(NetworkInterfaceComponent.IPv4) && HasBackup(n)) yield return Index(n);
    }

    /// <summary>Cards unplugged or removed since: Windows reads these values when they come back.</summary>
    internal static void RestoreAbsent()
    {
        using var k = Reg.Open(Scope.Machine, Backup);
        var here = NetworkInterface.GetAllNetworkInterfaces().Select(n => n.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var id in k?.GetValueNames() ?? [])
        {
            if (here.Contains(id)) continue;
            var parts = ((k!.GetValue(id) as string) ?? "|").Split('|');
            Direct(V4Key(id), parts[0]); Direct(V6Key(id), parts[1]);
            Reg.Delete(Scope.Machine, Backup, id);
        }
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

    /// <summary>Runs in the elevated helper. "restore" puts back the addresses found before the first change.</summary>
    internal static void Set(int index, string id)
    {
        var nic = NetworkInterface.GetAllNetworkInterfaces().FirstOrDefault(n => n.Supports(NetworkInterfaceComponent.IPv4) && Index(n) == index) ?? throw new ArgumentException("Carte réseau introuvable.");
        string[] v4, v6;
        if (id == "restore")
        {
            var parts = ((Reg.Get(Scope.Machine, Backup, nic.Id) as string) ?? "|").Split('|');
            v4 = Addresses(parts[0]); v6 = Addresses(parts[1]);
        }
        else
        {
            var p = Providers.FirstOrDefault(x => x.Id == id) ?? throw new ArgumentException("Serveur inconnu.");
            v4 = p.V4; v6 = p.V6;
            if (Reg.Get(Scope.Machine, Backup, nic.Id) == null)
                Reg.Set(Scope.Machine, Backup, nic.Id, (Reg.Get(Scope.Machine, V4Key(nic.Id), "NameServer") as string ?? "") + "|" + (Reg.Get(Scope.Machine, V6Key(nic.Id), "NameServer") as string ?? ""), RegistryValueKind.String);
        }
        Put("ipv4", index, v4, true);
        Put("ipv6", index, v6, nic.Supports(NetworkInterfaceComponent.IPv6) && id != "restore");
        if (id == "restore")
        {
            // the backup goes away only once both families are seen to be back
            Check(V4Key(nic.Id), v4);
            if (nic.Supports(NetworkInterfaceComponent.IPv6)) Check(V6Key(nic.Id), v6); else Direct(V6Key(nic.Id), string.Join(',', v6));
            Reg.Delete(Scope.Machine, Backup, nic.Id);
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
