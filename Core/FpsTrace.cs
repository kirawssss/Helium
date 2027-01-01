using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;

namespace Helium.Core;

/// <summary>
/// Counts presented frames from Windows' event tracing, like PresentMon. Nothing is injected into the game and its process
/// is never opened. Needs administrator rights, so it runs in the helper.
/// </summary>
internal static unsafe class FpsTrace
{
    private const string Session = "Helium-Fps";
    private static readonly Guid Dxgi = new("CA11C036-0102-4A2D-A6AD-F03CFED5D3C9");
    private static readonly Guid D3D9 = new("783ACA0A-790E-4D7F-8451-AA850511C6B9");
    private static readonly Guid Kernel = new("802EC45A-1E99-4B83-9920-87C98277BA9D"); // covers OpenGL and Vulkan

    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate void RecordCallback(byte* rec);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode)] private static extern int StartTraceW(out ulong h, string name, byte* props);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode)] private static extern int ControlTraceW(ulong h, string name, byte* props, uint code);
    [DllImport("advapi32.dll")] private static extern int EnableTraceEx2(ulong h, ref Guid provider, uint code, byte level, ulong any, ulong all, uint timeout, byte* p);
    [DllImport("advapi32.dll", SetLastError = true)] private static extern ulong OpenTraceW(byte* log);
    [DllImport("advapi32.dll")] private static extern int ProcessTrace(ulong* h, uint n, IntPtr a, IntPtr b);
    [DllImport("advapi32.dll")] private static extern int CloseTrace(ulong h);

    private static ulong _session, _trace;
    private static RecordCallback? _cb;
    private static uint _pid;
    /// <summary>When a frame was presented (100 ns, on a clock that never jumps), and through which swap chain.</summary>
    internal readonly record struct Frame(long At, ulong Chain);
    private static readonly List<Frame> Api = [], Kern = [];
    private static readonly double Ticks = 1e7 / System.Diagnostics.Stopwatch.Frequency;
    internal static long Now => (long)(System.Diagnostics.Stopwatch.GetTimestamp() * Ticks);
    /// <summary>One request at a time: the idle check below has its own thread.</summary>
    private static readonly object Turn = new();
    private static long _asked;
    private static Timer? _idle;

    // a whole measure, kept apart from the live reading
    private static uint _benchPid;
    private static long _benchFrom;
    private static readonly List<Frame> BenchApi = [], BenchKern = [];
    /// <summary>0 only starts the tracing; a process starts a measure.</summary>
    public static void BenchBegin(uint pid)
    {
        lock (Turn) { _asked = Now; if (_session == 0) Start(); lock (Api) { BenchApi.Clear(); BenchKern.Clear(); _benchFrom = Now; _benchPid = pid; } }
    }
    public static string BenchEnd()
    {
        lock (Turn)
        {
            _asked = Now; if (_benchPid == 0) return ""; // never started, or cut off on the way
            var end = Now;
            fixed (byte* p = Props()) ControlTraceW(_session, Session, p, 3); // the last frames still wait in Windows' buffers
            Thread.Sleep(400);
            lock (Api) { _benchPid = 0; var r = Bench.Compute(Busiest(BenchApi.Count > 100 ? BenchApi : BenchKern, 0), _benchFrom, end); BenchApi.Clear(); BenchKern.Clear(); return r; }
        }
    }
    /// <summary>A game may present small side windows too: only its busiest swap chain counts.</summary>
    internal static List<long> Busiest(List<Frame> l, long since)
    {
        var chain = l.Where(f => f.At >= since).GroupBy(f => f.Chain).OrderByDescending(g => g.Count()).FirstOrDefault()?.Key;
        return l.Where(f => f.Chain == chain).Select(f => f.At).ToList();
    }

    private static byte[] Props()
    {
        var b = new byte[120 + 2 * 128];
        fixed (byte* p = b)
        {
            *(uint*)p = (uint)b.Length;
            *(uint*)(p + 40) = 1;          // timestamps: performance counter, which a clock correction does not move
            *(uint*)(p + 44) = 0x20000;    // WNODE_FLAG_TRACED_GUID
            *(uint*)(p + 48) = 64;         // buffer size, KB
            *(uint*)(p + 64) = 0x100;      // real time
            *(uint*)(p + 68) = 1;          // flush every second
            *(uint*)(p + 116) = 120;       // logger name offset
        }
        return b;
    }

    private static void Enable(Guid g, ulong keyword, params ushort[] ids)
    {
        var filter = stackalloc byte[4 + 2 * ids.Length];
        filter[0] = 1; filter[1] = 0; *(ushort*)(filter + 2) = (ushort)ids.Length;
        for (int i = 0; i < ids.Length; i++) *(ushort*)(filter + 4 + 2 * i) = ids[i];
        var desc = stackalloc byte[16];
        *(ulong*)desc = (ulong)filter; *(uint*)(desc + 8) = (uint)(4 + 2 * ids.Length); *(uint*)(desc + 12) = 0x80000200;
        var par = stackalloc byte[48];
        new Span<byte>(par, 48).Clear();
        *(uint*)par = 2; *(ulong*)(par + 32) = (ulong)desc; *(uint*)(par + 40) = 1;
        var rc = EnableTraceEx2(_session, ref g, 1, 4, keyword, 0, 0, par);
        if (rc != 0) throw new InvalidOperationException($"Mesure des images impossible (erreur {rc}).");
    }

    private static void Start()
    {
        fixed (byte* p = Props()) ControlTraceW(0, Session, p, 1); // left over from a crash
        int rc;
        fixed (byte* p = Props()) rc = StartTraceW(out _session, Session, p);
        if (rc != 0) throw new InvalidOperationException($"Mesure des images impossible (erreur {rc}).");
        try
        {
            Enable(Dxgi, 0, 42, 55);
            Enable(D3D9, 0, 1);
            Enable(Kernel, 0x8000000, 184);
            _cb = OnRecord;
            var log = stackalloc byte[448];
            new Span<byte>(log, 448).Clear();
            var name = Marshal.StringToHGlobalUni(Session);
            *(IntPtr*)(log + 8) = name;
            *(uint*)(log + 28) = 0x10001100; // real time, event records, raw timestamps
            *(IntPtr*)(log + 424) = Marshal.GetFunctionPointerForDelegate(_cb);
            _trace = OpenTraceW(log);
            Marshal.FreeHGlobal(name);
            if (_trace == ulong.MaxValue) throw new InvalidOperationException("Mesure des images impossible.");
            var t = _trace;
            new Thread(() => { var h = t; ProcessTrace(&h, 1, IntPtr.Zero, IntPtr.Zero); }) { IsBackground = true, Name = "ETW" }.Start();
        }
        catch { Stop(); throw; }
        // nobody has asked for anything in a while (game closed): stop watching every program of the PC
        _idle ??= new Timer(_ => { lock (Turn) if (_session != 0 && _benchPid == 0 && Now - _asked > 150_000_000) Stop(); }, null, 5000, 5000);
    }

    private static void OnRecord(byte* r)
    {
        var from = *(uint*)(r + 12);
        if (from == 0 || from != _pid && from != _benchPid) return;
        var who = *(Guid*)(r + 24); var kern = who == Kernel; var list = kern ? Kern : Api;
        var f = new Frame((long)(*(long*)(r + 16) * Ticks), 0);
        if (!kern)
        {
            // both DirectX events start with the swap chain, then the flags
            var size = (*(ushort*)(r + 4) & 0x20) != 0 ? 4 : 8; var data = *(byte**)(r + 96);
            if (*(ushort*)(r + 86) >= size + 4)
            {
                if (who == Dxgi && (*(uint*)(data + size) & 1) != 0) return; // DXGI_PRESENT_TEST: a question, no image
                f = f with { Chain = size == 4 ? *(uint*)data : *(ulong*)data };
            }
        }
        lock (Api)
        {
            if (from == _benchPid && f.At >= _benchFrom) { var l = kern ? BenchKern : BenchApi; if (l.Count < 600_000) l.Add(f); }
            if (from != _pid) return;
            list.Add(f); if (list.Count > 20000) list.RemoveRange(0, 10000);
        }
    }

    /// <summary>"fps|1% low" over the last seconds, or "" while there is no frame.</summary>
    public static string Read(uint pid)
    {
        lock (Turn)
        {
            _asked = Now; if (_session == 0) Start();
            lock (Api)
            {
                if (pid != _pid) { _pid = pid; Api.Clear(); Kern.Clear(); return ""; }
                Api.RemoveAll(f => f.At < _asked - 110_000_000); Kern.RemoveAll(f => f.At < _asked - 110_000_000);
                return Compute(Busiest(Api.Count > 10 ? Api : Kern, _asked - 30_000_000), _asked);
            }
        }
    }

    internal static string Compute(List<long> t, long now)
    {
        if (t.Count < 3) return "";
        t.Sort();
        var end = t[^1];
        if (now - end > 30_000_000) return ""; // nothing for 3 s
        t.RemoveAll(x => x < end - 100_000_000); // ten seconds for the lows
        var last = t.Where(x => x > end - 10_000_000).ToList();
        if (last.Count < 2) return "";
        double fps = (last.Count - 1) * 1e7 / Math.Max(1, last[^1] - last[0]);
        var gaps = new List<long>();
        for (int i = 1; i < t.Count; i++) if (t[i] > t[i - 1]) gaps.Add(t[i] - t[i - 1]);
        gaps.Sort();
        var worst = gaps.Skip((int)(gaps.Count * 0.99)).DefaultIfEmpty(gaps.Count > 0 ? gaps[^1] : 1).Average();
        return string.Create(CultureInfo.InvariantCulture, $"{fps:0}|{1e7 / worst:0}");
    }

    public static void Stop()
    {
        lock (Turn)
        {
            if (_session == 0) return;
            fixed (byte* p = Props()) ControlTraceW(_session, Session, p, 1);
            if (_trace is not 0 and not ulong.MaxValue) CloseTrace(_trace);
            _session = 0; _trace = 0; _pid = 0; _benchPid = 0;
        }
    }
}
