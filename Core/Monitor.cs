using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32;

namespace Helium.Core;

public sealed record Sample(double Cpu, double Ram, double RamUsedGb, double RamTotalGb, double? Gpu, double? GpuTemp, double? VramGb);

/// <summary>Reads the machine once a second, only while someone is listening.</summary>
public static class Monitor
{
    private static Action<Sample>? _h;
    private static Timer? _t;
    private static readonly object Lock = new();
    private static long _idle, _busy;
    public static Sample? Last { get; private set; }

    public static event Action<Sample> Updated
    {
        add { lock (Lock) { _h += value; _t ??= new Timer(_ => Tick(), null, 0, 1000); } }
        remove { lock (Lock) { _h -= value; if (_h == null) { _t?.Dispose(); _t = null; } } }
    }
    private static int _running;
    private static void Tick()
    {
        if (Interlocked.Exchange(ref _running, 1) == 1) return;
        try { var s = Read(); Last = s; _h?.Invoke(s); }
        catch (Exception e) when (e is not OutOfMemoryException) { }
        finally { _running = 0; }
    }

    public static Sample Read()
    {
        Native.GetSystemTimes(out var idle, out var kernel, out var user);
        var total = kernel + user; // kernel time includes idle time
        double cpu = total > _busy && _busy > 0 ? 100.0 * (1 - (double)(idle - _idle) / (total - _busy)) : 0;
        _idle = idle; _busy = total;
        var m = new Native.MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<Native.MEMORYSTATUSEX>() };
        Native.GlobalMemoryStatusEx(ref m);
        const double gb = 1 << 30;
        var (gpu, vram) = GpuLoad.Read();
        return new(Math.Clamp(cpu, 0, 100), m.dwMemoryLoad, (m.ullTotalPhys - m.ullAvailPhys) / gb, m.ullTotalPhys / gb, gpu, GpuTemp.Read(), vram / gb);
    }
}

/// <summary>GPU load and video memory from Windows' own counters: any brand, no driver to install.</summary>
internal static unsafe class GpuLoad
{
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] private static extern int PdhOpenQuery(string? src, IntPtr user, out IntPtr q);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] private static extern int PdhAddEnglishCounter(IntPtr q, string path, IntPtr user, out IntPtr c);
    [DllImport("pdh.dll")] private static extern int PdhCollectQueryData(IntPtr q);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] private static extern int PdhGetFormattedCounterArray(IntPtr c, uint fmt, ref uint size, out uint count, IntPtr buf);
    private static IntPtr _q, _load, _mem;
    private static bool _failed;

    public static (double? load, double? vram) Read()
    {
        if (_failed) return (null, null);
        if (_q == IntPtr.Zero)
        {
            if (PdhOpenQuery(null, IntPtr.Zero, out _q) != 0
                | PdhAddEnglishCounter(_q, @"\GPU Engine(*engtype_3D)\Utilization Percentage", IntPtr.Zero, out _load) != 0
                | PdhAddEnglishCounter(_q, @"\GPU Adapter Memory(*)\Dedicated Usage", IntPtr.Zero, out _mem) != 0) { _failed = true; return (null, null); }
        }
        PdhCollectQueryData(_q);
        return (Max(_load, true), Max(_mem, false));
    }

    /// <summary>Highest total per graphics card. Instances look like "pid_1_luid_0x0_0x1_phys_0_eng_0_engtype_3D".</summary>
    private static double? Max(IntPtr c, bool percent)
    {
        uint size = 0;
        PdhGetFormattedCounterArray(c, 0x200, ref size, out _, IntPtr.Zero);
        if (size == 0) return null;
        var buf = Marshal.AllocHGlobal((int)size);
        try
        {
            if (PdhGetFormattedCounterArray(c, 0x200, ref size, out var n, buf) != 0) return null;
            var sums = new Dictionary<string, double>();
            for (int i = 0; i < n; i++)
            {
                var item = (byte*)buf + i * 24; // name pointer, status, double
                if (*(uint*)(item + 8) > 1) continue;
                var name = Marshal.PtrToStringUni(*(IntPtr*)item) ?? "";
                var at = name.IndexOf("luid", StringComparison.Ordinal);
                if (at < 0) continue;
                var key = percent ? name[at..] : name;
                sums[key] = sums.GetValueOrDefault(key) + *(double*)(item + 16);
            }
            double best = 0;
            foreach (var v in sums.Values) best = Math.Max(best, v);
            return percent ? Math.Min(100, best) : best;
        }
        finally { Marshal.FreeHGlobal(buf); }
    }
}

/// <summary>GPU temperature through the Windows display kernel interface, the one Task Manager uses.</summary>
internal static unsafe class GpuTemp
{
    [StructLayout(LayoutKind.Sequential)] private struct Info { public uint Handle; public uint LuidLow; public int LuidHigh; public uint Sources; public int Precise; }
    [StructLayout(LayoutKind.Sequential)] private struct Enum2 { public uint Count; public Info* List; }
    [StructLayout(LayoutKind.Sequential)] private struct Query { public uint Handle; public int Type; public void* Data; public uint Size; }
    [StructLayout(LayoutKind.Sequential)] private struct Perf { public uint Index; public ulong Mem, MaxMem, MaxMemOc, MemBand, Pcie; public uint Fan, Power, Temp; public byte State; }
    [DllImport("gdi32.dll")] private static extern int D3DKMTEnumAdapters2(ref Enum2 e);
    [DllImport("gdi32.dll")] private static extern int D3DKMTQueryAdapterInfo(ref Query q);
    private static uint[]? _adapters;

    public static double? Read()
    {
        if (_adapters == null)
        {
            var e = new Enum2();
            if (D3DKMTEnumAdapters2(ref e) != 0) { _adapters = []; return null; }
            var list = new Info[e.Count];
            fixed (Info* p = list) { e.List = p; if (D3DKMTEnumAdapters2(ref e) != 0) { _adapters = []; return null; } }
            _adapters = new uint[e.Count];
            for (int i = 0; i < e.Count; i++) _adapters[i] = list[i].Handle;
        }
        double best = 0;
        foreach (var a in _adapters)
        {
            var d = new Perf();
            var q = new Query { Handle = a, Type = 62, Data = &d, Size = (uint)sizeof(Perf) };
            if (D3DKMTQueryAdapterInfo(ref q) == 0) best = Math.Max(best, d.Temp / 10.0);
        }
        return best > 0 && best < 130 ? best : null;
    }
}
