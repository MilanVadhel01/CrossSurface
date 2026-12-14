using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using CrossSurface.Core.Settings;

namespace CrossSurface.App.Config;

public static class SettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public static string ConfigFilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "CrossSurface",
        "config.json");

    public static CrossSurfaceConfig Load()
    {
        try
        {
            if (File.Exists(ConfigFilePath))
            {
                string json = File.ReadAllText(ConfigFilePath);
                var cfg = JsonSerializer.Deserialize<CrossSurfaceConfig>(json, JsonOptions);
                if (cfg != null) return cfg;
            }
        }
        catch
        {
        }

        return new CrossSurfaceConfig();
    }

    public static void Save(CrossSurfaceConfig config)
    {
        string? dir = Path.GetDirectoryName(ConfigFilePath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        string json = JsonSerializer.Serialize(config, JsonOptions);
        File.WriteAllText(ConfigFilePath, json);
    }
}
