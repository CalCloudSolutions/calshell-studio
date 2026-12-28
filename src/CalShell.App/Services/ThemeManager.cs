using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Xml;
using ICSharpCode.AvalonEdit.Highlighting;
using ICSharpCode.AvalonEdit.Highlighting.Xshd;
using Microsoft.Win32;

namespace CalShell.App.Services;

internal static class ThemeManager
{
    public static IReadOnlyList<string> Preferences { get; } =
        Array.AsReadOnly(new[] { "System", "Light", "Dark", "Evergreen", "Violet", "Terminal Green", "Graphite", "Midnight Violet", "Midnight Blue", "Warm Dark" });
    public static bool IsDark { get; private set; }

    public static void Apply(string preference)
    {
        var name = preference == "System" || !Preferences.Contains(preference)
            ? (SystemUsesDark() ? "Dark" : "Light")
            : preference.Replace(" ", "", StringComparison.Ordinal);
        IsDark = name != "Light";
        var dictionary = new ResourceDictionary { Source = new Uri($"/CalShell;component/Themes/{name}.xaml", UriKind.Relative) };
        var dictionaries = Application.Current.Resources.MergedDictionaries;
        if (dictionaries.Count > 0) dictionaries[0] = dictionary;
        else dictionaries.Add(dictionary);
        foreach (Window window in Application.Current.Windows) ApplyTitleBar(window);
    }

    public static void ApplyTitleBar(Window window)
    {
        var handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero || !OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000)) return;

        const uint useImmersiveDarkMode = 20;
        const uint captionColorAttribute = 35;
        const uint textColorAttribute = 36;
        const uint defaultColor = 0xFFFFFFFF;
        var dark = IsDark && !SystemParameters.HighContrast;
        var darkMode = dark ? 1u : 0u;
        // Set explicit colors so the app's Dark selection also works with Windows set to Light.
        var caption = dark ? ToColorRef((SolidColorBrush)Application.Current.FindResource("ChromeBackground")) : defaultColor;
        var text = dark ? ToColorRef((SolidColorBrush)Application.Current.FindResource("AppForeground")) : defaultColor;
        _ = DwmSetWindowAttribute(handle, useImmersiveDarkMode, in darkMode, sizeof(uint));
        _ = DwmSetWindowAttribute(handle, captionColorAttribute, in caption, sizeof(uint));
        _ = DwmSetWindowAttribute(handle, textColorAttribute, in text, sizeof(uint));
    }

    // COLORREF packs the red, green and blue bytes from least to most significant.
    private static uint ToColorRef(SolidColorBrush brush) =>
        (uint)(brush.Color.R | (brush.Color.G << 8) | (brush.Color.B << 16));

    [DllImport("dwmapi.dll", ExactSpelling = true)]
    private static extern int DwmSetWindowAttribute(IntPtr window, uint attribute, in uint value, uint size);

    private static bool SystemUsesDark()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is int value && value == 0;
        }
        catch { return false; }
    }

    public static IHighlightingDefinition CreatePowerShellHighlighting()
    {
        var comment = SyntaxColor("SyntaxComment");
        var command = SyntaxColor("SyntaxCommand");
        var variable = SyntaxColor("SyntaxVariable");
        var literal = SyntaxColor("SyntaxString");
        var xml = $"""
          <SyntaxDefinition name="PowerShell" extensions=".ps1;.psm1;.psd1" xmlns="http://icsharpcode.net/sharpdevelop/syntaxdefinition/2008">
            <Color name="Comment" foreground="{comment}" />
            <Color name="Command" foreground="{command}" />
            <Color name="Variable" foreground="{variable}" />
            <Color name="String" foreground="{literal}" />
            <Color name="Parameter" foreground="{(IsDark ? "#AFBDD0" : "#4D596A")}" />
            <Color name="Keyword" foreground="{(IsDark ? "#79E69A" : "#146435")}" />
            <Color name="Number" foreground="{(IsDark ? "#92C9FF" : "#174C91")}" />
            <RuleSet ignoreCase="true">
              <Span color="Comment" multiline="true"><Begin>&lt;\#</Begin><End>\#&gt;</End></Span>
              <Span color="Comment"><Begin>\#</Begin></Span>
              <Span color="String"><Begin>"</Begin><End>"</End>
                <RuleSet>
                  <Rule color="String">&#96;.</Rule>
                  <Rule color="Variable">\$[A-Za-z_][\w:]*</Rule>
                </RuleSet>
              </Span>
              <Span color="String"><Begin>'</Begin><End>'</End></Span>
              <Rule color="Variable">\$[A-Za-z_][\w:]*</Rule>
              <Rule color="Command">\b[A-Za-z]+-[A-Za-z][A-Za-z0-9]*\b</Rule>
              <Rule color="Parameter">(?&lt;!\w)-[A-Za-z][\w-]*</Rule>
              <Rule color="Number">\b\d+(?:\.\d+)*\b</Rule>
              <Keywords color="Keyword"><Word>param</Word><Word>function</Word><Word>if</Word><Word>else</Word><Word>elseif</Word><Word>foreach</Word><Word>while</Word><Word>switch</Word><Word>try</Word><Word>catch</Word><Word>finally</Word><Word>throw</Word><Word>return</Word><Word>begin</Word><Word>process</Word><Word>end</Word><Word>class</Word></Keywords>
            </RuleSet>
          </SyntaxDefinition>
          """;
        using var reader = XmlReader.Create(new StringReader(xml), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
        return HighlightingLoader.Load(reader, HighlightingManager.Instance);
    }

    private static string SyntaxColor(string key) => ((SolidColorBrush)Application.Current.FindResource(key)).Color.ToString();
}
