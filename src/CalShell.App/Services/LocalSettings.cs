using System.IO;
using System.Text.Json;

namespace CalShell.App.Services;

internal sealed class LocalSettings
{
    public string Theme { get; set; } = "System";
    public string AiModel { get; set; } = "";
    public double EditorFontSize { get; set; } = 14;
    public int TextScale { get; set; } = 100;

    public static string DataDirectory => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CalCloud", "CalShellStudio");
    private static string SettingsPath => Path.Combine(DataDirectory, "settings.json");

    public static LocalSettings Load()
    {
        try
        {
            if (!File.Exists(SettingsPath)) return new();
            var settings = JsonSerializer.Deserialize<LocalSettings>(File.ReadAllText(SettingsPath)) ?? new();
            if (!ThemeManager.Preferences.Contains(settings.Theme)) settings.Theme = "System";
            settings.EditorFontSize = Math.Clamp(settings.EditorFontSize, 10, 28);
            settings.TextScale = Math.Clamp(settings.TextScale, 80, 150);
            return settings;
        }
        catch { return new(); }
    }

    public void Save()
    {
        Directory.CreateDirectory(DataDirectory);
        var temp = SettingsPath + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        File.Move(temp, SettingsPath, true);
    }
}
