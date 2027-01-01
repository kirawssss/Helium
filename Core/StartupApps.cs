using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Microsoft.Win32;

namespace Helium.Core;

public sealed class StartupEntry
{
    public required string Name { get; init; }
    public string Publisher { get; set; } = "";
    public string? Path { get; set; }
    public required string Kind { get; init; }   // run, run32, folder, store
    public required string Key { get; init; }
    public bool Machine { get; init; }
    public bool Enabled { get; set; }
}

/// <summary>Same mechanism as Task Manager: the entry stays in place, only its "approved" flag changes.</summary>
public static class StartupApps
{
    private const string Cv = @"Software\Microsoft\Windows\CurrentVersion";
    private const string Approved = Cv + @"\Explorer\StartupApproved\";
    private const string Store = @"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\SystemAppData";
    private static string Sub(string kind) => kind switch { "run" => "Run", "run32" => "Run32", "folder" => "StartupFolder", _ => throw new ArgumentException("Type inconnu.") };

    public static List<StartupEntry> List()
    {
        var res = new List<StartupEntry>();
        void Run(Scope s, string path, string kind)
        {
            using var k = Reg.Open(s, path);
            foreach (var n in k?.GetValueNames() ?? [])
                if (n != "" && k!.GetValue(n) is string cmd && cmd != "") Add(s, n, n, kind, ExeOf(cmd));
        }
        void Folder(Scope s, Environment.SpecialFolder f)
        {
            var dir = Environment.GetFolderPath(f);
            if (Directory.Exists(dir))
                foreach (var file in Directory.EnumerateFiles(dir).Where(x => !x.EndsWith("desktop.ini", StringComparison.OrdinalIgnoreCase)))
                    Add(s, System.IO.Path.GetFileNameWithoutExtension(file), System.IO.Path.GetFileName(file), "folder", file.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) ? LinkTarget(file) : file);
        }
        void Add(Scope s, string name, string key, string kind, string? exe)
        {
            var flag = Reg.Get(s, Approved + Sub(kind), key) as byte[];
            var e = new StartupEntry { Name = name.Replace("electron.app.", ""), Key = key, Kind = kind, Machine = s == Scope.Machine, Path = exe, Enabled = flag is not { Length: > 0 } || (flag[0] & 1) == 0 };
            try
            {
                if (exe != null && File.Exists(exe))
                {
                    var v = FileVersionInfo.GetVersionInfo(exe);
                    e.Publisher = v.CompanyName?.Trim() ?? "";
                }
            }
            catch (Exception x) when (x is IOException or UnauthorizedAccessException) { }
            res.Add(e);
        }
        Run(Scope.User, Cv + @"\Run", "run");
        Run(Scope.Machine, Cv + @"\Run", "run");
        Run(Scope.Machine, @"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Run", "run32");
        Folder(Scope.User, Environment.SpecialFolder.Startup);
        Folder(Scope.Machine, Environment.SpecialFolder.CommonStartup);

        using (var root = Reg.Open(Scope.User, Store))
            foreach (var pkg in root?.GetSubKeyNames() ?? [])
            {
                using var p = root!.OpenSubKey(pkg);
                foreach (var task in p?.GetSubKeyNames() ?? [])
                {
                    using var t = p!.OpenSubKey(task);
                    if (t?.GetValue("State") is not int st || t.GetValue("LastDisabledTime") == null && t.GetValue("UserEnabledStartupOnce") == null) continue;
                    var nm = pkg.Split('_')[0]; nm = nm[(nm.LastIndexOf('.') + 1)..];
                    res.Add(new() { Name = nm, Publisher = "Microsoft Store", Key = pkg + "\\" + task, Kind = "store", Enabled = st is 2 or 4 });
                }
            }
        return res.OrderByDescending(e => e.Enabled).ThenBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    public static async System.Threading.Tasks.Task Set(StartupEntry e, bool on)
    {
        if (e.Kind == "store") Reg.Set(Scope.User, Store + "\\" + e.Key, "State", on ? 2 : 1, RegistryValueKind.DWord);
        else if (e.Machine) await Elevated.Call("startup", e.Kind, e.Key, on ? "1" : "0");
        else Write(Scope.User, e.Kind, e.Key, on);
        e.Enabled = on;
    }

    internal static void SetMachine(string kind, string key, bool on) => Write(Scope.Machine, kind, key, on);

    private static void Write(Scope s, string kind, string key, bool on)
    {
        var b = new byte[12];
        b[0] = (byte)(on ? 2 : 3);
        if (!on) BitConverter.GetBytes(DateTime.UtcNow.ToFileTimeUtc()).CopyTo(b, 4);
        Reg.Set(s, Approved + Sub(kind), key, b, RegistryValueKind.Binary);
    }

    public static string? ExeOf(string cmd)
    {
        cmd = Environment.ExpandEnvironmentVariables(cmd.Trim());
        if (cmd.StartsWith('"')) { var e = cmd.IndexOf('"', 1); return e > 0 ? cmd[1..e] : null; }
        var i = cmd.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
        return i > 0 ? cmd[..(i + 4)] : cmd;
    }

    private static string? LinkTarget(string lnk)
    {
        try
        {
            dynamic sh = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")!)!;
            return (string)sh.CreateShortcut(lnk).TargetPath;
        }
        catch { return null; }
    }
}
