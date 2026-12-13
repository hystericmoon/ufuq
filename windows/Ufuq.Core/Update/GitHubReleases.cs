using System.Text.Json;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;

namespace Ufuq.Core.Update;

public readonly record struct SemVer(int Major, int Minor, int Patch, string? PreRelease = null) : IComparable<SemVer>
{
    public bool IsPreRelease => !string.IsNullOrEmpty(PreRelease);

    public static SemVer? Parse(string raw)
    {
        var s = raw.Trim();
        if (s.StartsWith("v", StringComparison.OrdinalIgnoreCase)) s = s[1..];
        var plus = s.IndexOf('+');
        if (plus >= 0) s = s[..plus];
        var dash = s.IndexOf('-');
        string? pre = null;
        if (dash >= 0)
        {
            pre = s[(dash + 1)..];
            s = s[..dash];
        }
        var parts = s.Split('.');
        if (parts.Length is < 2 or > 3) return null;
        if (!int.TryParse(parts[0], out var maj) || !int.TryParse(parts[1], out var min)) return null;
        var pat = 0;
        if (parts.Length == 3 && !int.TryParse(parts[2], out pat)) return null;
        if (maj < 0 || min < 0 || pat < 0) return null;
        return new SemVer(maj, min, pat, string.IsNullOrWhiteSpace(pre) ? null : pre);
    }

    public int CompareTo(SemVer other)
    {
        var c = Major.CompareTo(other.Major);
        if (c != 0) return c;
        c = Minor.CompareTo(other.Minor);
        if (c != 0) return c;
        c = Patch.CompareTo(other.Patch);
        if (c != 0) return c;
        if (!IsPreRelease && !other.IsPreRelease) return 0;
        if (!IsPreRelease) return 1;
        if (!other.IsPreRelease) return -1;
        return string.CompareOrdinal(PreRelease, other.PreRelease);
    }
}

public sealed record ReleaseAsset(string Name, string Url, long Size, string? Sha256 = null);

public sealed record ReleaseInfo(
    string TagName,
    SemVer Version,
    bool PreRelease,
    string Notes,
    IReadOnlyList<ReleaseAsset> Assets);

public sealed record AvailableUpdate(ReleaseInfo Release, ReleaseAsset Installer, ReleaseAsset Signature);

public static class GitHubReleases
{
    public static IReadOnlyList<ReleaseInfo>? ParseList(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Array) return null;
            var list = new List<ReleaseInfo>();
            foreach (var el in doc.RootElement.EnumerateArray())
            {
                if (ParseRelease(el) is { } r) list.Add(r);
            }
            return list;
        }
        catch
        {
            return null;
        }
    }

    public static ReleaseInfo? ParseLatest(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            return ParseRelease(doc.RootElement);
        }
        catch
        {
            return null;
        }
    }

    public static AvailableUpdate? Pick(IReadOnlyList<ReleaseInfo> releases, string currentVersion, bool includePreReleases)
    {
        var current = SemVer.Parse(currentVersion);
        if (current is null) return null;

        AvailableUpdate? best = null;
        foreach (var r in releases)
        {
            if (r.PreRelease && !includePreReleases) continue;
            if (r.Version.CompareTo(current.Value) <= 0) continue;
            var msiName = $"Ufuq-{r.TagName.TrimStart('v', 'V')}.msi";
            var sigName = $"{msiName}.sig";
            var installer = r.Assets.FirstOrDefault(a => string.Equals(a.Name, msiName, StringComparison.OrdinalIgnoreCase));
            var sig = r.Assets.FirstOrDefault(a => string.Equals(a.Name, sigName, StringComparison.OrdinalIgnoreCase));
            if (installer is null || sig is null) continue;
            if (best is null || r.Version.CompareTo(best.Release.Version) > 0)
            {
                best = new AvailableUpdate(r, installer, sig);
            }
        }
        return best;
    }

    private static ReleaseInfo? ParseRelease(JsonElement el)
    {
        if (el.ValueKind != JsonValueKind.Object) return null;
        if (el.TryGetProperty("draft", out var draft) && draft.ValueKind == JsonValueKind.True) return null;
        var tag = el.TryGetProperty("tag_name", out var tagEl) ? tagEl.GetString() : null;
        if (string.IsNullOrWhiteSpace(tag)) return null;
        var ver = SemVer.Parse(tag);
        if (ver is null) return null;
        var pre = (el.TryGetProperty("prerelease", out var preEl) && preEl.ValueKind == JsonValueKind.True) || ver.Value.IsPreRelease;
        var body = el.TryGetProperty("body", out var bodyEl) ? bodyEl.GetString() ?? string.Empty : string.Empty;
        var assets = new List<ReleaseAsset>();
        if (el.TryGetProperty("assets", out var assetsEl) && assetsEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var a in assetsEl.EnumerateArray())
            {
                var name = a.TryGetProperty("name", out var nEl) ? nEl.GetString() : null;
                var url = a.TryGetProperty("browser_download_url", out var uEl) ? uEl.GetString() : null;
                var size = a.TryGetProperty("size", out var sEl) && sEl.TryGetInt64(out var sz) ? sz : 0L;
                var digest = a.TryGetProperty("digest", out var dEl) ? dEl.GetString() : null;
                var sha = digest is not null && digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase) ? digest[7..] : null;
                if (!string.IsNullOrEmpty(name) && !string.IsNullOrEmpty(url))
                {
                    assets.Add(new ReleaseAsset(name, url, size, sha));
                }
            }
        }
        return new ReleaseInfo(tag, ver.Value, pre, body, assets);
    }
}

public static class Ed25519Verifier
{
    public static bool VerifyRawPublicKey(string base64PublicKey, byte[] data, byte[] signature)
    {
        try
        {
            var rawKey = Convert.FromBase64String(base64PublicKey.Trim());
            if (rawKey.Length != 32) return false;
            var rawSig = DecodeSignatureBytes(signature);
            if (rawSig is null || rawSig.Length != 64) return false;
            var pub = new Ed25519PublicKeyParameters(rawKey, 0);
            var verifier = new Ed25519Signer();
            verifier.Init(false, pub);
            verifier.BlockUpdate(data, 0, data.Length);
            return verifier.VerifySignature(rawSig);
        }
        catch
        {
            return false;
        }
    }

    private static byte[]? DecodeSignatureBytes(byte[] signature)
    {
        if (signature.Length == 64) return signature;
        if (signature.Length is < 80 or > 128) return null;
        var text = System.Text.Encoding.UTF8.GetString(signature).Trim('\uFEFF', ' ', '\t', '\r', '\n');
        var decoded = Convert.FromBase64String(text);
        return decoded.Length == 64 ? decoded : null;
    }
}
