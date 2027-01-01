using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Helium.Core;

namespace Helium;

/// <summary>Called by the uninstaller, with administrator rights, once Helium is closed.</summary>
internal static class Undo
{
    public static int Uninstall(bool undo)
    {
        // The administrator who approved may be another account: act on the hive of the person at the screen.
        Native.GetWindowThreadProcessId(Native.GetShellWindow(), out var pid);
        Reg.UserSid = pid == 0 ? null : Worker.SidOf(pid);
        Lang.Use("");
        if (undo)
        {
            var bad = All();
            foreach (var i in Dns.Changed().ToList()) Try("DNS", () => Dns.Set(i, "restore"), bad);
            Try("DNS", Dns.RestoreAbsent, bad);
            if (bad.Count > 0)
            {
                try { File.WriteAllLines(Path.Combine(Path.GetTempPath(), "helium-annulation.txt"), bad.Select(Lang.T)); } catch (IOException) { }
                return 10;
            }
            if (!Others()) Reg.DeleteTree(Scope.Machine, @"Software\Helium");
            Reg.DeleteTree(Scope.User, @"Software\Helium");
        }
        Reg.Delete(Scope.User, @"Software\Microsoft\Windows\CurrentVersion\Run", "Helium");
        return 0;
    }

    /// <summary>Backups of other accounts of this PC: they are the only way for them to go back.</summary>
    internal static bool Others() { using var k = Reg.Open(Scope.Machine, @"Software\Helium\Backup"); return k?.SubKeyCount > 0; }

    /// <summary>Undoes every tweak and every look. Returns what could not be undone.</summary>
    public static List<string> All()
    {
        var bad = new List<string>();
        foreach (var w in new[] { World.Optimize, World.Customize })
            foreach (var c in Engine.History(w)) Try(c.Tweak.Title, () => { Engine.Revert(c.Tweak); if (Reg.TestRoot == null) c.Tweak.After?.Invoke(); }, bad);
        if (Custom.Themes.HasModeOrigin) Try("Mode sombre", Custom.Themes.RestoreMode, bad);
        if (Custom.Themes.HasOrigin) Try("Thème", Custom.Themes.RestoreOrigin, bad);
        if (Custom.Cursors.HasOrigin) Try("Curseurs", Custom.Cursors.Restore, bad);
        if (Custom.Sounds.HasOrigin) Try("Sons", Custom.Sounds.Restore, bad);
        if (Custom.Fonts.HasOrigin) Try("Police", Custom.Fonts.Restore, bad);
        if (Reg.TestRoot == null) Live.Shell();
        return bad;
    }
    private static void Try(string what, Action a, List<string> bad) { try { a(); } catch (Exception e) { bad.Add($"{what} : {e.Message}"); } }
}
