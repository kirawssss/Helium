using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace Helium.Core;

public sealed record MemoryStick(int Speed, int Running, string Part, int Mb);
public sealed record ScreenRate(string Device, int Now, int Best, int Width, int Height);

/// <summary>What the analysis of the PC reads. Nothing here changes anything, except <see cref="SetRate"/>.</summary>
internal static unsafe partial class Hardware
{
    // ---- screens
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DEVMODE
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Name; public ushort Spec, Driver, Size, Extra; public uint Fields; public int X, Y; public uint Orientation, Fixed;
        public short Color, Duplex, YRes, TrueType, Collate; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Form; public ushort LogPixels; public uint Bits, Width, Height, Flags, Hz;
        public uint R1, R2, R3, R4, R5, R6, R7, R8;
    }
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool EnumDisplaySettingsW(string dev, int i, ref DEVMODE m);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int ChangeDisplaySettingsExW(string dev, ref DEVMODE m, IntPtr h, uint flags, IntPtr p);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int ChangeDisplaySettingsExW(string dev, IntPtr m, IntPtr h, uint flags, IntPtr p);
    private static DEVMODE Mode() => new() { Name = "", Form = "", Size = (ushort)Marshal.SizeOf<DEVMODE>() };

    public static List<ScreenRate> Screens()
    {
        var res = new List<ScreenRate>();
        foreach (var s in System.Windows.Forms.Screen.AllScreens)
        {
            var now = Mode(); if (!EnumDisplaySettingsW(s.DeviceName, -1, ref now) || now.Hz < 2) continue;
            uint best = now.Hz; var m = Mode();
            // same picture, only faster: size, colors and progressive scan stay
            for (int i = 0; EnumDisplaySettingsW(s.DeviceName, i, ref m); i++) if (m.Width == now.Width && m.Height == now.Height && m.Bits == now.Bits && (m.Flags & 2) == 0) best = Math.Max(best, m.Hz);
            res.Add(new(s.DeviceName, (int)now.Hz, (int)best, (int)now.Width, (int)now.Height));
        }
        return res;
    }
    /// <summary>Not "lasting": Windows comes back to the previous rate by itself at the next sign-in, whatever happens to Helium.</summary>
    public static void SetRate(string device, int hz, bool lasting)
    {
        var m = Mode(); var rc = -1;
        if (EnumDisplaySettingsW(device, -1, ref m)) { m.Hz = (uint)hz; m.Fields = 0x400000 | 0x80000 | 0x100000 | 0x40000; rc = ChangeDisplaySettingsExW(device, ref m, IntPtr.Zero, lasting ? 1u : 0, IntPtr.Zero); }
        if (rc != 0) throw new InvalidOperationException("L'écran a refusé cette fréquence.");
    }
    public static void SavedRate(string device) => ChangeDisplaySettingsExW(device, IntPtr.Zero, IntPtr.Zero, 0, IntPtr.Zero);

    // ---- memory, from the table the BIOS gives Windows
    [DllImport("kernel32.dll")] private static extern uint GetSystemFirmwareTable(uint provider, uint id, byte* buf, uint size);
    public static List<MemoryStick> Memory()
    {
        const uint rsmb = 0x52534D42; var n = GetSystemFirmwareTable(rsmb, 0, null, 0); if (n < 8) return [];
        var b = new byte[n]; fixed (byte* p = b) if (GetSystemFirmwareTable(rsmb, 0, p, n) != n) return [];
        return Sticks(b.AsSpan(8).ToArray());
    }
    internal static List<MemoryStick> Sticks(byte[] t)
    {
        var res = new List<MemoryStick>();
        for (int i = 0; i + 4 <= t.Length && t[i + 1] >= 4;)
        {
            int len = t[i + 1], text = i + len, end = text; if (text > t.Length) break;
            while (end + 1 < t.Length && (t[end] != 0 || t[end + 1] != 0)) end++;
            int W(int o) => o + 2 <= len ? BitConverter.ToUInt16(t, i + o) : 0;
            if (t[i] == 17 && len >= 0x1B && W(0x0C) is > 0 and not 0xFFFF)
            {
                var mb = W(0x0C) == 0x7FFF && len >= 0x20 ? BitConverter.ToInt32(t, i + 0x1C) : W(0x0C) & 0x7FFF;
                var words = Encoding.ASCII.GetString(t, text, end - text).Split('\0'); int at = t[i + 0x1A];
                res.Add(new(W(0x15), W(0x20), at > 0 && at <= words.Length ? words[at - 1].Trim() : "", mb));
            }
            i = end + 2;
        }
        return res;
    }
    /// <summary>Speed a stick is sold for, read in its reference when the maker writes it there. 0 when unknown.</summary>
    internal static int Sold(string part)
    {
        if (Regex.Match(part, @"^CM\w+?[A-Z](\d{4})[CZ]\d{2}") is { Success: true } corsair) return int.Parse(corsair.Groups[1].Value);
        if (Regex.Match(part, @"^F[45]-(\d{4})") is { Success: true } gskill) return int.Parse(gskill.Groups[1].Value);
        if (Regex.Match(part, @"^KF[45](\d{2})[CSR]\d{2}") is { Success: true } kingston) return int.Parse(kingston.Groups[1].Value) * 100;
        return 0;
    }

    // ---- graphics cards
    [DllImport("dxgi.dll")] private static extern int CreateDXGIFactory1(ref Guid iid, out IntPtr f);
    /// <summary>Real graphics cards, without Windows' software one.</summary>
    public static List<string> Cards()
    {
        var iid = new Guid("770aae78-f26f-4dba-a829-253c83d1b387"); var res = new Dictionary<(uint, uint), string>();
        try { if (CreateDXGIFactory1(ref iid, out var f) != 0) return []; else Each(f, res); } catch (DllNotFoundException) { }
        return [.. res.Values];
    }
    private static void Each(IntPtr f, Dictionary<(uint, uint), string> res)
    {
        static void Free(IntPtr o) => Marshal.Release(o);
        try
        {
            IntPtr a; var d = stackalloc byte[312];
            for (uint i = 0; ((delegate* unmanaged<IntPtr, uint, IntPtr*, int>)(*(void***)f)[12])(f, i, &a) == 0; i++)
            {
                try { if (((delegate* unmanaged<IntPtr, byte*, int>)(*(void***)a)[10])(a, d) == 0 && (*(uint*)(d + 304) & 2) == 0) res[(*(uint*)(d + 256), *(uint*)(d + 260))] = new string((char*)d); }
                finally { Free(a); }
            }
        }
        finally { Free(f); }
    }

    // ---- disks
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool DeviceIoControl(Microsoft.Win32.SafeHandles.SafeFileHandle h, uint code, void* i, uint ni, void* o, uint no, out uint got, IntPtr ov);
    /// <summary>True on a hard disk with a moving head, null when Windows does not say.</summary>
    public static bool? Spins(string path)
    {
        var root = Path.GetPathRoot(path); if (root is not { Length: 3 } || root[1] != ':') return null;
        using var h = Native.CreateFileW(@"\\.\" + root[..2], 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero); if (h.IsInvalid) return null;
        var q = stackalloc uint[3]; q[0] = 7; q[1] = 0; q[2] = 0; var r = stackalloc byte[12]; // seek penalty
        return DeviceIoControl(h, 0x2D1400, q, 12, r, 12, out var n, IntPtr.Zero) && n >= 9 ? r[8] != 0 : null;
    }
}

internal static partial class Hardware
{
    // ---- what uses the processor right now
    public static async Task<List<(string path, double percent)>> Busy(int ms = 2000)
    {
        static Dictionary<int, (string path, TimeSpan t)> Look()
        {
            var d = new Dictionary<int, (string, TimeSpan)>();
            foreach (var p in Process.GetProcesses())
                using (p)
                    try { if (Native.ProcessPath((uint)p.Id) is { } x) d[p.Id] = (x, p.TotalProcessorTime); } catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { }
            return d;
        }
        var sw = Stopwatch.StartNew(); var a = await Task.Run(Look); await Task.Delay(ms); var span = sw.Elapsed; var b = await Task.Run(Look);
        var win = Environment.GetFolderPath(Environment.SpecialFolder.Windows) + "\\";
        return b.Where(x => a.TryGetValue(x.Key, out var y) && y.path == x.Value.path && x.Key != Environment.ProcessId && !x.Value.path.StartsWith(win, StringComparison.OrdinalIgnoreCase))
            .GroupBy(x => x.Value.path, StringComparer.OrdinalIgnoreCase)
            .Select(g => (g.Key, g.Sum(x => (x.Value.t - a[x.Key].t).TotalMilliseconds) / (span.TotalMilliseconds * Environment.ProcessorCount) * 100))
            .OrderByDescending(x => x.Item2).ToList();
    }
}
