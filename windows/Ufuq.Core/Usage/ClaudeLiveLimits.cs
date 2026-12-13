using System.Globalization;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Ufuq.Core.Usage;

/// <summary>
/// Opt-in live Claude OAuth usage limits client matching macOS ClaudeKeychainLimitSource 1:1.
/// Reads an imported token from private app storage (%APPDATA%\Ufuq\claude-oauth-token) or
/// explicitly imports from Claude Code's Windows credentials file (%USERPROFILE%\.claude\.credentials.json).
/// </summary>
public static class ClaudeLiveLimits
{
    private const string UsageEndpoint = "https://api.anthropic.com/api/oauth/usage";
    private const string TokenFileName = "claude-oauth-token";

    private static readonly HttpClient SharedHttp = new() { Timeout = TimeSpan.FromSeconds(8) };

    private sealed class CredentialsDto
    {
        [JsonPropertyName("claudeAiOauth")] public OAuthSection? ClaudeAiOauth { get; init; }
        [JsonPropertyName("accessToken")] public string? AccessToken { get; init; }
        [JsonPropertyName("oauth_token")] public string? OAuthToken { get; init; }
    }

    private sealed class OAuthSection
    {
        [JsonPropertyName("accessToken")] public string? AccessToken { get; init; }
    }

    private sealed class UsageResponseDto
    {
        [JsonPropertyName("five_hour")] public UsageWindowDto? FiveHour { get; init; }
        [JsonPropertyName("seven_day")] public UsageWindowDto? SevenDay { get; init; }
    }

    private sealed class UsageWindowDto
    {
        [JsonPropertyName("utilization")] public double Utilization { get; init; }
        [JsonPropertyName("resets_at")] public string? ResetsAt { get; init; }
    }

    public static string DefaultTokenFilePath()
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var dir = string.IsNullOrWhiteSpace(appData)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config", "ufuq")
            : Path.Combine(appData, "Ufuq");
        return Path.Combine(dir, TokenFileName);
    }

    public static string DefaultClaudeCredentialsPath() =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude", ".credentials.json");

    public static string? ExtractTokenFromCredentialsJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            var dto = JsonSerializer.Deserialize<CredentialsDto>(json);
            var token = dto?.ClaudeAiOauth?.AccessToken ?? dto?.AccessToken ?? dto?.OAuthToken;
            return string.IsNullOrWhiteSpace(token) ? null : token.Trim();
        }
        catch
        {
            return null;
        }
    }

    public static (bool Ok, string Message) ImportTokenFromClaudeCredentials(string? credentialsPath = null, string? tokenFilePath = null)
    {
        var src = credentialsPath ?? DefaultClaudeCredentialsPath();
        if (!File.Exists(src))
        {
            return (false, "No Claude Code credentials found (.claude\\.credentials.json). Sign in to Claude Code first.");
        }
        try
        {
            var raw = File.ReadAllText(src);
            var token = ExtractTokenFromCredentialsJson(raw);
            if (string.IsNullOrWhiteSpace(token))
            {
                return (false, "Found Claude credentials file, but no OAuth access token was present.");
            }
            SaveToken(token, tokenFilePath);
            return (true, "Connected to Claude live usage limits.");
        }
        catch
        {
            return (false, "Could not read Claude Code credentials.");
        }
    }

    public static bool SaveToken(string token, string? tokenFilePath = null)
    {
        var trimmed = token.Trim();
        if (string.IsNullOrEmpty(trimmed)) return false;
        try
        {
            var path = tokenFilePath ?? DefaultTokenFilePath();
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(path, trimmed);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static void ClearToken(string? tokenFilePath = null)
    {
        try
        {
            var path = tokenFilePath ?? DefaultTokenFilePath();
            if (File.Exists(path)) File.Delete(path);
        }
        catch { }
    }

    public static string? ReadSavedToken(string? tokenFilePath = null)
    {
        try
        {
            var path = tokenFilePath ?? DefaultTokenFilePath();
            if (!File.Exists(path)) return null;
            var raw = File.ReadAllText(path).Trim();
            return string.IsNullOrEmpty(raw) ? null : raw;
        }
        catch
        {
            return null;
        }
    }

    public static IReadOnlyList<AiUsageSample> ParseUsageResponseJson(string json, DateTimeOffset now)
    {
        var list = new List<AiUsageSample>(2);
        try
        {
            var dto = JsonSerializer.Deserialize<UsageResponseDto>(json);
            if (dto is null) return list;

            if (dto.FiveHour is { } five)
            {
                var resetsIn = ParseResetsIn(five.ResetsAt, now);
                list.Add(new AiUsageSample(
                    Provider: "Claude",
                    Kind: UsageProvider.Claude,
                    Fraction: Math.Clamp(five.Utilization / 100.0, 0.0, 1.0),
                    ResetsIn: resetsIn,
                    Window: "5-hour"));
            }

            if (dto.SevenDay is { } seven)
            {
                var resetsIn = ParseResetsIn(seven.ResetsAt, now);
                list.Add(new AiUsageSample(
                    Provider: "Claude",
                    Kind: UsageProvider.Claude,
                    Fraction: Math.Clamp(seven.Utilization / 100.0, 0.0, 1.0),
                    ResetsIn: resetsIn,
                    Window: "Week"));
            }
        }
        catch { }
        return list;
    }

    private static TimeSpan? ParseResetsIn(string? iso, DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(iso)) return null;
        if (DateTimeOffset.TryParse(iso, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var parsed)
            && parsed > now)
        {
            return parsed - now;
        }
        return null;
    }

    public static async Task<(IReadOnlyList<AiUsageSample>? Samples, bool AuthExpired)> FetchLiveAsync(
        DateTimeOffset now,
        string? tokenFilePath = null,
        CancellationToken ct = default)
    {
        var token = ReadSavedToken(tokenFilePath);
        if (string.IsNullOrWhiteSpace(token)) return (null, false);

        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, UsageEndpoint);
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            req.Headers.TryAddWithoutValidation("anthropic-beta", "oauth-2025-04-20");
            req.Headers.TryAddWithoutValidation("User-Agent", "claude-code/2.1.0");

            using var resp = await SharedHttp.SendAsync(req, ct);
            if ((int)resp.StatusCode is 401 or 403)
            {
                return (null, true);
            }
            if (!resp.IsSuccessStatusCode) return (null, false);

            var body = await resp.Content.ReadAsStringAsync(ct);
            var parsed = ParseUsageResponseJson(body, now);
            return (parsed.Count > 0 ? parsed : null, false);
        }
        catch
        {
            return (null, false);
        }
    }
}
