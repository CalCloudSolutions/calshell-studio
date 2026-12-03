using System.IO;
using System.Windows;
using System.Xml;
using ICSharpCode.AvalonEdit.Highlighting;
using ICSharpCode.AvalonEdit.Highlighting.Xshd;
using Microsoft.Win32;

namespace CalShell.App.Services;

internal static class ThemeManager
{
    public static bool IsDark { get; private set; }

    public static void Apply(string preference)
    {
        IsDark = preference == "Dark" || (preference == "System" && SystemUsesDark());
        var name = IsDark ? "Dark" : "Light";
        var dictionary = new ResourceDictionary { Source = new Uri($"/CalShell;component/Themes/{name}.xaml", UriKind.Relative) };
        var dictionaries = Application.Current.Resources.MergedDictionaries;
        if (dictionaries.Count > 0) dictionaries[0] = dictionary;
        else dictionaries.Add(dictionary);
    }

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
        var comment = IsDark ? "#83AD9D" : "#49765F";
        var command = IsDark ? "#8EBDED" : "#225F9E";
        var variable = IsDark ? "#CBA8EF" : "#784A9B";
        var literal = IsDark ? "#DFB783" : "#8D591F";
        var xml = $"""
          <SyntaxDefinition name="PowerShell" extensions=".ps1;.psm1;.psd1" xmlns="http://icsharpcode.net/sharpdevelop/syntaxdefinition/2008">
            <Color name="Comment" foreground="{comment}" />
            <Color name="Command" foreground="{command}" />
            <Color name="Variable" foreground="{variable}" />
            <Color name="String" foreground="{literal}" />
            <RuleSet ignoreCase="true">
              <Span color="Comment" multiline="true"><Begin>&lt;\#</Begin><End>\#&gt;</End></Span>
              <Span color="Comment"><Begin>\#</Begin></Span>
              <Span color="String"><Begin>"</Begin><End>"</End></Span>
              <Span color="String"><Begin>'</Begin><End>'</End></Span>
              <Rule color="Variable">\$[A-Za-z_][\w:]*</Rule>
              <Rule color="Command">\b[A-Za-z]+-[A-Za-z][A-Za-z0-9]*\b</Rule>
              <Keywords color="Command"><Word>param</Word><Word>function</Word><Word>if</Word><Word>else</Word><Word>elseif</Word><Word>foreach</Word><Word>while</Word><Word>switch</Word><Word>try</Word><Word>catch</Word><Word>finally</Word><Word>throw</Word><Word>return</Word><Word>begin</Word><Word>process</Word><Word>end</Word><Word>class</Word></Keywords>
            </RuleSet>
          </SyntaxDefinition>
          """;
        using var reader = XmlReader.Create(new StringReader(xml), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
        return HighlightingLoader.Load(reader, HighlightingManager.Instance);
    }
}
