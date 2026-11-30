using System.Security.Cryptography;

namespace Ufuq.Core.Sync;

public sealed class SyncKeyStore
{
    private readonly string _keyFilePath;

    public SyncKeyStore(string keyFilePath)
    {
        _keyFilePath = keyFilePath;
    }

    public static SyncKeyStore Default()
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var dir = string.IsNullOrWhiteSpace(appData)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config", "ufuq")
            : Path.Combine(appData, "Ufuq");
        return new SyncKeyStore(Path.Combine(dir, "sync-key"));
    }

    public byte[]? LoadKey()
    {
        try
        {
            if (!File.Exists(_keyFilePath)) return null;
            var bytes = File.ReadAllBytes(_keyFilePath);
            return bytes.Length == SyncSealer.KeyLength ? bytes : null;
        }
        catch
        {
            return null;
        }
    }

    public byte[] EnsureKey()
    {
        var existing = LoadKey();
        if (existing is not null) return existing;

        var key = RandomNumberGenerator.GetBytes(SyncSealer.KeyLength);
        var dir = Path.GetDirectoryName(_keyFilePath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        File.WriteAllBytes(_keyFilePath, key);
        return key;
    }

    public void DeleteKey()
    {
        try
        {
            if (File.Exists(_keyFilePath)) File.Delete(_keyFilePath);
        }
        catch { }
    }
}
