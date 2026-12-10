using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using CalShell.App.Models;

namespace CalShell.App.Services;

internal sealed class SecureLocalStore(bool administrator = false)
{
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("CalShell.Studio.v1.local-user");
    private readonly SemaphoreSlim _gate = new(1, 1);
    private string RecoveryPath => Path.Combine(LocalSettings.DataDirectory, administrator ? "drafts-administrator.dpapi" : "drafts.dpapi");
    private string KeyPath => Path.Combine(LocalSettings.DataDirectory, administrator ? "openai-key-administrator.dpapi" : "openai-key.dpapi");

    public string? ReadApiKey()
    {
        if (!File.Exists(KeyPath)) return null;
        var plain = ProtectedData.Unprotect(File.ReadAllBytes(KeyPath), Entropy, DataProtectionScope.CurrentUser);
        try { return Encoding.UTF8.GetString(plain); }
        finally { CryptographicOperations.ZeroMemory(plain); }
    }

    public async Task SaveApiKeyAsync(string apiKey)
    {
        await WriteProtectedAsync(KeyPath, Encoding.UTF8.GetBytes(apiKey));
    }

    public void ForgetApiKey()
    {
        if (File.Exists(KeyPath)) File.Delete(KeyPath);
    }

    public IReadOnlyList<RecoveryEntry> ReadRecovery()
    {
        if (!File.Exists(RecoveryPath)) return [];
        var plain = ProtectedData.Unprotect(File.ReadAllBytes(RecoveryPath), Entropy, DataProtectionScope.CurrentUser);
        try { return JsonSerializer.Deserialize<List<RecoveryEntry>>(plain) ?? []; }
        finally { CryptographicOperations.ZeroMemory(plain); }
    }

    public async Task SaveRecoveryAsync(IReadOnlyList<RecoveryEntry> entries)
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            await Task.Run(async () =>
            {
                if (entries.Count == 0)
                {
                    if (File.Exists(RecoveryPath)) File.Delete(RecoveryPath);
                    return;
                }
                await WriteProtectedAsync(RecoveryPath, JsonSerializer.SerializeToUtf8Bytes(entries)).ConfigureAwait(false);
            }).ConfigureAwait(false);
        }
        finally { _gate.Release(); }
    }

    private static async Task WriteProtectedAsync(string path, byte[] plain)
    {
        byte[] encrypted;
        try { encrypted = ProtectedData.Protect(plain, Entropy, DataProtectionScope.CurrentUser); }
        finally { CryptographicOperations.ZeroMemory(plain); }
        Directory.CreateDirectory(LocalSettings.DataDirectory);
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await File.WriteAllBytesAsync(temp, encrypted);
            File.Move(temp, path, true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
}
