using System.Text.Json;

namespace OWHudVisualizer.Models;

public class HudConfig
{
    public static string ConfigDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "OWHudVisualizer");

    public static string ConfigPath => Path.Combine(ConfigDir, "config.json");

    // Overlay window position & behavior
    public bool OverlayEnabled { get; set; } = true;
    public bool ClickThrough { get; set; } = true;
    public int PosX { get; set; } = -118;
    public int PosY { get; set; } = 867;

    // 3D Overwatch 2 HUD perspective transform
    public double Scale { get; set; } = 0.74;
    public double RotateY { get; set; } = 0.0;
    public double RotateZ { get; set; } = 0.0;
    public double SkewX { get; set; } = 0.0;
    public double Opacity { get; set; } = 1.0;

    // Visual appearance
    public string HudStyle { get; set; } = "pulse"; // pulse | eva
    public bool LowPowerMode { get; set; } = false; // 30 FPS & reduced GPU effects
    public string Theme { get; set; } = "adaptive"; // ow2-cyan | adaptive | mercy-gold | sombra-violet | signal-amber | talon-red | eva-01 | eva-00 | eva-mark06 | eva-nerv
    public string WaveStyle { get; set; } = "harmonics"; // ow2-bars | mirror-bars | pulse-wave | terrain | ribbon | oscilloscope | harmonics | prism | matrix | eva-sync
    public int BarCount { get; set; } = 44;
    public double Sensitivity { get; set; } = 2.0;
    public double Smoothing { get; set; } = 0.73;
    public double GlowIntensity { get; set; } = 1.0;
    public double Sharpness { get; set; } = 1.15; // 1.0 .. 2.0 supersampling & crispness
    public string TimeDisplay { get; set; } = "none"; // track | none
    public string ClockPosition { get; set; } = "above"; // none | above | below | left | right
    public bool ClockShowDate { get; set; } = true;

    // Visibility toggles
    public bool ShowCover { get; set; } = true;
    public string CoverPosition { get; set; } = "left"; // right | left
    public bool ShowLyrics { get; set; } = false;
    public string LyricsPosition { get; set; } = "right"; // above | below | left | right
    public string LyricsMode { get; set; } = "karaoke_flat"; // classic | typing | letters | karaoke | jump | karaoke_flat
    public string LyricsHighlightColor { get; set; } = "white"; // white | accent
    public bool LyricsShowPrev { get; set; } = true;
    public bool LyricsShowNext { get; set; } = false;
    public double LyricsOffsetSec { get; set; } = 0.4;
    public bool ShowRequester { get; set; } = false;
    public string RequesterLabel { get; set; } = "SONG REQUESTED BY:";
    public string RequesterName { get; set; } = "EXAMPLETTVUSER67";
    public bool AutoHideWhenPaused { get; set; } = false;
    public bool ToastMode { get; set; } = false;
    public int ToastDurationSec { get; set; } = 7;
    public bool ShowAlignmentGhost { get; set; } = true;

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public static HudConfig Load()
    {
        try
        {
            if (File.Exists(ConfigPath))
            {
                var json = File.ReadAllText(ConfigPath);
                var cfg = JsonSerializer.Deserialize<HudConfig>(json, JsonOpts);
                if (cfg != null) return cfg;
            }
        }
        catch { }
        return new HudConfig();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(ConfigDir);
            File.WriteAllText(ConfigPath, JsonSerializer.Serialize(this, JsonOpts));
        }
        catch { }
    }
}

public class MediaTrackState
{
    public string Title { get; set; } = "";
    public string Artist { get; set; } = "";
    public string Album { get; set; } = "";
    public string SourceApp { get; set; } = "";
    public bool IsPlaying { get; set; }
    public double PositionSec { get; set; }
    public double DurationSec { get; set; }
    public string CoverVersion { get; set; } = "";
    public bool HasCover { get; set; }
    public string LyricsVersion { get; set; } = "";
    public bool HasLyrics { get; set; }
    public string TrackKey => $"{Title}||{Artist}";
}
