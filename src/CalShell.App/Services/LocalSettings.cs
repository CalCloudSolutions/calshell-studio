using System.IO;
using System.Text.Json;

namespace CalShell.App.Services;

internal sealed class LocalSettings
{
    private bool _administrator;
    public string WorkspaceLayout { get; set; } = "Studio";
    public string Theme { get; set; } = "System";
    public string IgnoredPowerShellVersion { get; set; } = "";
    public string AiModel { get; set; } = "";
    public double EditorFontSize { get; set; } = 14;
    public int TextScale { get; set; } = 100;

#if CALSHELL_LOCAL_PREVIEW
    public static string DataDirectory => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CalCloud", "CalShellStudio-Preview-1.2");
#else
    public static string DataDirectory => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CalCloud", "CalShellStudio");
#endif
    private static string SettingsPath(bool administrator) =>
        Path.Combine(DataDirectory, administrator ? "settings-administrator.json" : "settings.json");

    public static LocalSettings Load(bool administrator = false)
    {
        var settings = new LocalSettings { _administrator = administrator };
        try
        {
            var path = SettingsPath(administrator);
            if (administrator && !File.Exists(path)) path = SettingsPath(false);
            if (!File.Exists(path)) return settings;
            settings = JsonSerializer.Deserialize<LocalSettings>(File.ReadAllText(path)) ?? settings;
            settings._administrator = administrator;
            if (!ThemeManager.Preferences.Contains(settings.Theme)) settings.Theme = "System";
            if (settings.WorkspaceLayout is not ("Studio" or "Client desk" or "Focus")) settings.WorkspaceLayout = "Studio";
            settings.EditorFontSize = Math.Clamp(settings.EditorFontSize, 10, 28);
            settings.TextScale = Math.Clamp(settings.TextScale, 80, 150);
            return settings;
        }
        catch { return new LocalSettings { _administrator = administrator }; }
    }

    public void Save()
    {
        Directory.CreateDirectory(DataDirectory);
        var path = SettingsPath(_administrator);
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temp, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(temp, path, true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
}
