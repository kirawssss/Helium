using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace Helium.Core;

public sealed class OverlayConfig
{
    public bool Enabled { get; set; }
    public bool Fps { get; set; } = true;
    public bool Low { get; set; } = true;
    public bool Cpu { get; set; } = true;
    public bool Gpu { get; set; } = true;
    public bool GpuTemp { get; set; } = true;
    public bool Vram { get; set; }
    public bool Ram { get; set; } = true;
    public bool Clock { get; set; }
    /// <summary>0 top-left, 1 top-right, 2 bottom-left, 3 bottom-right.</summary>
    public int Corner { get; set; }
    public bool Column { get; set; } = true;
    public double Scale { get; set; } = 1;
    public double Background { get; set; } = 0.55;
    public string Color { get; set; } = "#FFB48C";
    public int Screen { get; set; }
}

public sealed class WindowStyle
{
    public bool Enabled { get; set; }
    /// <summary>0 Windows default, 1 none, 2 custom colors.</summary>
    public int Border { get; set; } = 2;
    public string Active { get; set; } = "#FF9E7A";
    public string Inactive { get; set; } = "#3A3033";
    /// <summary>DWM values: 0 default, 1 square, 2 round, 3 small round.</summary>
    public int Corner { get; set; }
    /// <summary>DWM values: 0 default, 2 mica, 3 acrylic, 4 tabbed.</summary>
    public int Backdrop { get; set; }
}

public sealed class Theme
{
    public string Name { get; set; } = "";
    public string Accent { get; set; } = "#FF9E7A";
    public bool DarkApps { get; set; } = true;
    public bool DarkSystem { get; set; } = true;
    public bool Transparency { get; set; } = true;
    public bool AccentOnBar { get; set; }
    public bool AccentOnTitles { get; set; }
    /// <summary>Three colors of the matching generated wallpaper: base, glow, second glow.</summary>
    public string[] Glow { get; set; } = ["#120D10", "#FF9E7A", "#C96BA8"];
}

/// <summary>What one press of "Tout optimiser" changed, to undo it as a whole later.</summary>
public sealed class Batch { public DateTime When { get; set; } public List<string> Ids { get; set; } = []; }

/// <summary>Session settings of one game, in place of the common ones.</summary>
public sealed class GameProfile { public string Plan { get; set; } = ""; public List<string> Close { get; set; } = []; }

public sealed class Settings
{
    /// <summary>"fr", "en", or empty to follow Windows.</summary>
    public string Language { get; set; } = "";
    public List<Batch> Batches { get; set; } = [];
    public Dictionary<string, GameProfile> Profiles { get; set; } = [];
    public List<BenchRun> Runs { get; set; } = [];
    public bool Autostart { get; set; }
    public bool AutoUpdate { get; set; } = true;
    /// <summary>Version that ran last, to say once that an update went through.</summary>
    public string LastVersion { get; set; } = "";
    public bool GameMode { get; set; }
    /// <summary>Power plan used while playing: an identifier, "boost" for Helium's own, empty to leave it alone.</summary>
    public string GamePlan { get; set; } = "";
    /// <summary>Plan to put back. Kept on disk so a crash cannot leave the PC on the game plan.</summary>
    public string PlanToRestore { get; set; } = "";
    /// <summary>Plan the session put on. Another one in force at the end means someone chose it meanwhile: it stays.</summary>
    public string PlanInGame { get; set; } = "";
    /// <summary>Applications that go behind the game, then what was slowed for it and since when.</summary>
    public List<string> SlowInGame { get; set; } = [];
    public List<Lowered> Slowed { get; set; } = [];
    public DateTime SlowedAt { get; set; }
    public List<string> CloseInGame { get; set; } = [];
    public bool Reopen { get; set; } = true;
    /// <summary>Programs taken for games lately, and those the person said are not. Lists are replaced, never edited: the watcher has its own thread.</summary>
    public List<string> GamesSeen { get; set; } = [];
    public List<string> NotGames { get; set; } = [];
    public OverlayConfig GameOverlay { get; set; } = new();
    public OverlayConfig DeskOverlay { get; set; } = new() { Fps = false, Low = false, Corner = 1, Clock = true };
    public WindowStyle Windows { get; set; } = new();
    public bool Zones { get; set; }
    public int ZoneGap { get; set; } = 8;
    public Dictionary<string, string> ZoneLayouts { get; set; } = [];
    public int TaskbarOpacity { get; set; } = 100;
    public bool DarkSchedule { get; set; }
    public string LightAt { get; set; } = "08:00";
    public string DarkAt { get; set; } = "19:30";
    public List<Theme> Themes { get; set; } = [];
    public bool ThemeWallpaper { get; set; }

    public static string Dir => TestDir ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Helium");
    public static string? TestDir;
    private static string FilePath => Path.Combine(Dir, "settings.json");
    public static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    public static Settings Current { get; private set; } = new();

    public static void Load()
    {
        try { if (File.Exists(FilePath)) Current = JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath)) ?? new(); }
        catch (Exception e) when (e is JsonException or IOException)
        {
            // keep the unreadable file for the person instead of overwriting it
            try { File.Copy(FilePath, FilePath + ".illisible", true); } catch { }
            Current = new();
        }
    }
    private static readonly object Saving = new();
    /// <summary>Called from the window and from the game watcher. Lists and dictionaries are replaced, never edited, so that one can be written while the other changes.</summary>
    public static void Save()
    {
        lock (Saving) Write();
    }
    private static void Write()
    {
        Directory.CreateDirectory(Dir);
        var tmp = FilePath + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(Current, Json));
        File.Move(tmp, FilePath, true);
    }
}
