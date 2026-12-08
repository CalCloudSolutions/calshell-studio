using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using ICSharpCode.AvalonEdit;

namespace CalShell.App.Models;

internal sealed record RecoveryEntry(string DisplayName, string? FilePath, string Text, int CodePage, bool HasBom, string? OriginalHash);

internal sealed class ScriptDocument : INotifyPropertyChanged
{
    public const int MaximumFileBytes = 5 * 1024 * 1024;
    private string _savedText;
    private bool _forceDirty;
    public TextEditor Editor { get; }
    public string? FilePath { get; private set; }
    public string DisplayName { get; private set; }
    public Encoding Encoding { get; private set; }
    public bool HasBom { get; private set; }
    public string? OriginalHash { get; private set; }
    public bool IsDirty { get; private set; }
    public bool IsPowerShell => FilePath is null || IsPowerShellPath(FilePath);
    public string EncodingLabel => Encoding.WebName.ToUpperInvariant() + (HasBom ? " BOM" : "");
    public event PropertyChangedEventHandler? PropertyChanged;

    private ScriptDocument(string name, string? path, string text, Encoding encoding, bool hasBom, string? originalHash, bool recovered = false)
    {
        DisplayName = name; FilePath = path; Encoding = encoding; HasBom = hasBom; OriginalHash = originalHash;
        _savedText = text; _forceDirty = recovered; IsDirty = recovered;
        Editor = new TextEditor { ShowLineNumbers = true, FontFamily = new System.Windows.Media.FontFamily("Cascadia Code, Consolas"), FontSize = 14, Text = text, HorizontalScrollBarVisibility = System.Windows.Controls.ScrollBarVisibility.Auto, VerticalScrollBarVisibility = System.Windows.Controls.ScrollBarVisibility.Auto };
        Editor.Options.ConvertTabsToSpaces = true;
        Editor.Options.IndentationSize = 4;
        Editor.Options.EnableHyperlinks = false;
        Editor.Options.EnableEmailHyperlinks = false;
        Editor.TextChanged += (_, _) => RefreshDirtyState();
    }

    public static bool IsPowerShellPath(string path) => Path.GetExtension(path).ToLowerInvariant() is ".ps1" or ".psm1" or ".psd1" or ".ps1xml";

    public static ScriptDocument New(int sequence) => new($"Untitled-{sequence}.ps1", null, "", new UTF8Encoding(true, true), true, null);

    public static async Task<ScriptDocument> OpenAsync(string path)
    {
        var info = new FileInfo(path);
        if (info.Length > MaximumFileBytes) throw new IOException("This alpha opens scripts up to 5 MB. Choose a smaller file.");
        var bytes = await File.ReadAllBytesAsync(path);
        var (encoding, offset, bom) = DetectEncoding(bytes);
        var text = encoding.GetString(bytes, offset, bytes.Length - offset);
        return new(Path.GetFileName(path), Path.GetFullPath(path), text, encoding, bom, Convert.ToHexString(SHA256.HashData(bytes)));
    }

    public static ScriptDocument Recover(RecoveryEntry entry)
    {
        var encoding = System.Text.Encoding.GetEncoding(entry.CodePage, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);
        return new(entry.DisplayName, entry.FilePath, entry.Text, encoding, entry.HasBom, entry.OriginalHash, true);
    }

    public RecoveryEntry Recovery() => new(DisplayName, FilePath, Editor.Text, Encoding.CodePage, HasBom, OriginalHash);

    public async Task<bool> ChangedOnDiskAsync(string path)
    {
        if (OriginalHash is null || !string.Equals(path, FilePath, StringComparison.OrdinalIgnoreCase)) return false;
        if (!File.Exists(path)) return true;
        var bytes = await File.ReadAllBytesAsync(path);
        return !string.Equals(Convert.ToHexString(SHA256.HashData(bytes)), OriginalHash, StringComparison.Ordinal);
    }

    public async Task SaveAsync(string path)
    {
        var text = Editor.Text;
        var body = Encoding.GetBytes(text);
        var preamble = HasBom ? GetPreamble(Encoding.CodePage) : [];
        var bytes = new byte[preamble.Length + body.Length];
        preamble.CopyTo(bytes, 0); body.CopyTo(bytes, preamble.Length);
        var full = Path.GetFullPath(path);
        var temp = Path.Combine(Path.GetDirectoryName(full)!, "." + Path.GetFileName(full) + "." + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            await File.WriteAllBytesAsync(temp, bytes);
            // ReplaceFile preserves destination metadata, including its security information
            // and named streams. Do not strip Mark-of-the-Web by replacing via delete/move.
            if (File.Exists(full)) File.Replace(temp, full, null, ignoreMetadataErrors: false);
            else File.Move(temp, full);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
        FilePath = full; DisplayName = Path.GetFileName(full); _savedText = text; _forceDirty = false;
        OriginalHash = Convert.ToHexString(SHA256.HashData(bytes));
        PropertyChanged?.Invoke(this, new(nameof(FilePath)));
        PropertyChanged?.Invoke(this, new(nameof(DisplayName)));
        RefreshDirtyState();
    }

    private void RefreshDirtyState()
    {
        var dirty = _forceDirty || Editor.Document.TextLength != _savedText.Length
            || !string.Equals(Editor.Text, _savedText, StringComparison.Ordinal);
        if (dirty == IsDirty) return;
        IsDirty = dirty;
        PropertyChanged?.Invoke(this, new(nameof(IsDirty)));
    }

    private static byte[] GetPreamble(int codePage) => codePage switch
    {
        65001 => [0xEF, 0xBB, 0xBF], 1200 => [0xFF, 0xFE], 1201 => [0xFE, 0xFF],
        12000 => [0xFF, 0xFE, 0, 0], 12001 => [0, 0, 0xFE, 0xFF], _ => []
    };

    private static (Encoding Encoding, int Offset, bool Bom) DetectEncoding(byte[] bytes)
    {
        if (bytes.AsSpan().StartsWith(new byte[] { 0, 0, 0xFE, 0xFF })) return (new UTF32Encoding(true, true, true), 4, true);
        if (bytes.AsSpan().StartsWith(new byte[] { 0xFF, 0xFE, 0, 0 })) return (new UTF32Encoding(false, true, true), 4, true);
        if (bytes.AsSpan().StartsWith(new byte[] { 0xEF, 0xBB, 0xBF })) return (new UTF8Encoding(true, true), 3, true);
        if (bytes.AsSpan().StartsWith(new byte[] { 0xFF, 0xFE })) return (new UnicodeEncoding(false, true, true), 2, true);
        if (bytes.AsSpan().StartsWith(new byte[] { 0xFE, 0xFF })) return (new UnicodeEncoding(true, true, true), 2, true);
        var utf8 = new UTF8Encoding(false, true);
        try { _ = utf8.GetString(bytes); return (utf8, 0, false); }
        catch (DecoderFallbackException)
        {
            return (System.Text.Encoding.GetEncoding(CultureInfo.CurrentCulture.TextInfo.ANSICodePage, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback), 0, false);
        }
    }
}
