using System.IO;
using System.Text.Json;

namespace AstroneerTrainer.Services;

public sealed class PinnedWaypoint
{
    public string Label { get; set; } = "İşaretli Konum";
    public float X { get; set; }
    public float Y { get; set; }
    public float Z { get; set; }
}

public sealed class TrainerSettings
{
    public bool AlwaysOnTop { get; set; }
    public bool SoundEnabled { get; set; } = true;
    public float OxygenUseMultiplier { get; set; } = 1.0f;
    public int BytesToAdd { get; set; } = 5000;
    public float DigSpeedMultiplier { get; set; } = 3.0f;
    public float BrushSizeMultiplier { get; set; } = 1.5f;
    public float ToolRangeMultiplier { get; set; } = 2.0f;
    public float GameSpeed { get; set; } = 1.0f;
    public float LightIntensityMultiplier { get; set; } = 1.0f;
    public float JumpMultiplier { get; set; } = 2.0f;
    public float WalkSpeedMultiplier { get; set; } = 2.0f;
    public float SprintSpeedMultiplier { get; set; } = 2.0f;
    public float GravityMultiplier { get; set; } = 0.35f;
    public bool TracerShowLines { get; set; } = true;
    public bool TracerShowResources { get; set; } = true;
    public bool TracerShowPlatformsAndRuby { get; set; } = true;
    public float TracerMaxDistance { get; set; } = 150.0f;
    public List<PinnedWaypoint> PinnedWaypoints { get; set; } = new();
    public Dictionary<string, int> Hotkeys { get; set; } = new();
}

public static class SettingsService
{
    private static readonly string SettingsPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "AstroneerTrainer",
        "settings.json");

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    public static TrainerSettings Load()
    {
        try
        {
            if (File.Exists(SettingsPath))
            {
                string json = File.ReadAllText(SettingsPath);
                return JsonSerializer.Deserialize<TrainerSettings>(json) ?? new TrainerSettings();
            }
        }
        catch
        {
            // Fallback to defaults
        }
        return new TrainerSettings();
    }

    public static void Save(TrainerSettings settings)
    {
        try
        {
            string? dir = Path.GetDirectoryName(SettingsPath);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);
            File.WriteAllText(SettingsPath, JsonSerializer.Serialize(settings, JsonOptions));
        }
        catch
        {
            // Non-critical persistence failure
        }
    }
}
