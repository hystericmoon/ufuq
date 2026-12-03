using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace Ufuq.Core.GitHub;

public enum GitHubBuildState { Running, Failed, Passed }

public sealed record GitHubRun
{
    [JsonPropertyName("id")] public long Id { get; init; }
    [JsonPropertyName("name")] public string? Name { get; init; }
    [JsonPropertyName("head_branch")] public string? HeadBranch { get; init; }
    [JsonPropertyName("head_sha")] public string? HeadSha { get; init; }
    [JsonPropertyName("event")] public string? Event { get; init; }
    [JsonPropertyName("status")] public string? Status { get; init; }
    [JsonPropertyName("conclusion")] public string? Conclusion { get; init; }
    [JsonPropertyName("html_url")] public string? HtmlUrl { get; init; }
    [JsonPropertyName("run_started_at")] public DateTimeOffset? RunStartedAt { get; init; }
    [JsonPropertyName("updated_at")] public DateTimeOffset UpdatedAt { get; init; }
    [JsonPropertyName("actor")] public GitHubActor? Actor { get; init; }
    [JsonPropertyName("pull_requests")] public List<GitHubPrRef>? PullRequests { get; init; }
}

public sealed record GitHubActor([property: JsonPropertyName("login")] string? Login);
public sealed record GitHubPrRef([property: JsonPropertyName("number")] int Number);

public sealed record GitHubBuild(
    string Id,
    string Repo,
    string RepoName,
    string Sha,
    string Event,
    GitHubBuildState State,
    string Branch,
    int? PrNumber,
    int WorkflowCount,
    IReadOnlyList<string> FailedWorkflows,
    DateTimeOffset StartedAt,
    DateTimeOffset UpdatedAt,
    string Url,
    bool IsMine
);

public static class GitHubBuildGrouping
{
    private static readonly HashSet<string> RunningStatuses = ["queued", "in_progress", "waiting", "requested", "pending"];
    private static readonly HashSet<string> FailedConclusions = ["failure", "timed_out", "action_required", "startup_failure"];
    private static readonly HashSet<string> PassedConclusions = ["success", "neutral", "skipped"];

    public static IReadOnlyList<GitHubBuild> Group(string repo, IReadOnlyList<GitHubRun> runs, string? currentUser, DateTimeOffset now)
    {
        var cutoff = now.AddHours(-24);
        var repoName = repo.Contains('/') ? repo[(repo.IndexOf('/') + 1)..] : repo;
        var grouped = runs
            .Where(r => r.UpdatedAt >= cutoff && !string.IsNullOrWhiteSpace(r.HeadSha))
            .GroupBy(r => $"{r.HeadSha}:{r.Event ?? "push"}");

        var builds = new List<GitHubBuild>();
        foreach (var g in grouped)
        {
            var list = g.ToList();
            var anyRunning = list.Any(r => RunningStatuses.Contains((r.Status ?? string.Empty).ToLowerInvariant()));
            var failed = list.Where(r => FailedConclusions.Contains((r.Conclusion ?? string.Empty).ToLowerInvariant())).ToList();
            var anyPassed = list.Any(r => PassedConclusions.Contains((r.Conclusion ?? string.Empty).ToLowerInvariant()));

            GitHubBuildState state;
            if (anyRunning) state = GitHubBuildState.Running;
            else if (failed.Count > 0) state = GitHubBuildState.Failed;
            else if (anyPassed) state = GitHubBuildState.Passed;
            else continue; // cancelled-only dropped

            var first = list[0];
            var branch = first.HeadBranch ?? "main";
            var pr = list.SelectMany(r => r.PullRequests ?? []).FirstOrDefault()?.Number;
            var started = list.Min(r => r.RunStartedAt ?? r.UpdatedAt);
            var updated = list.Max(r => r.UpdatedAt);
            var url = failed.FirstOrDefault()?.HtmlUrl ?? first.HtmlUrl ?? $"https://github.com/{repo}/actions";
            var mine = !string.IsNullOrWhiteSpace(currentUser) &&
                list.Any(r => string.Equals(r.Actor?.Login, currentUser, StringComparison.OrdinalIgnoreCase));

            builds.Add(new GitHubBuild(
                $"{repo}:{g.Key}",
                repo,
                repoName,
                first.HeadSha ?? string.Empty,
                first.Event ?? "push",
                state,
                branch,
                pr,
                list.Count,
                failed.Select(r => r.Name ?? "Workflow").Distinct().ToList(),
                started,
                updated,
                url,
                mine));
        }
        return builds.OrderByDescending(b => b.UpdatedAt).ToList();
    }

    public static string? ParseOwnerRepoFromRemote(string? remoteUrl)
    {
        if (string.IsNullOrWhiteSpace(remoteUrl)) return null;
        var s = remoteUrl.Trim();
        if (s.EndsWith(".git", StringComparison.OrdinalIgnoreCase)) s = s[..^4];
        if (s.StartsWith("git@github.com:", StringComparison.OrdinalIgnoreCase))
            return s["git@github.com:".Length..].Trim('/');
        if (Uri.TryCreate(s, UriKind.Absolute, out var uri) &&
            uri.Host.Contains("github.com", StringComparison.OrdinalIgnoreCase))
        {
            var segs = uri.AbsolutePath.Trim('/').Split('/');
            if (segs.Length >= 2) return $"{segs[0]}/{segs[1]}";
        }
        return null;
    }
}

public sealed class GitHubTokenStore
{
    private readonly string _tokenPath;
    private readonly object _lock = new();
    private string? _cachedToken;
    private DateTimeOffset _cachedAt = DateTimeOffset.MinValue;
    private bool _hasCachedResult;

    public GitHubTokenStore(string tokenPath)
    {
        _tokenPath = tokenPath;
    }

    public static GitHubTokenStore Default()
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var dir = string.IsNullOrWhiteSpace(appData)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config", "ufuq")
            : Path.Combine(appData, "Ufuq");
        return new GitHubTokenStore(Path.Combine(dir, "github-token"));
    }

    public string? GetToken()
    {
        var now = DateTimeOffset.UtcNow;
        lock (_lock)
        {
            if (_hasCachedResult && (now - _cachedAt) < TimeSpan.FromMinutes(10))
                return _cachedToken;
        }

        string? token = TryReadTokenFile();
        if (string.IsNullOrWhiteSpace(token))
        {
            token = TryGhCliToken();
        }

        lock (_lock)
        {
            _cachedToken = string.IsNullOrWhiteSpace(token) ? null : token;
            _cachedAt = DateTimeOffset.UtcNow;
            _hasCachedResult = true;
            return _cachedToken;
        }
    }

    public void SaveToken(string token)
    {
        var trimmed = token.Trim();
        var dir = Path.GetDirectoryName(_tokenPath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        File.WriteAllText(_tokenPath, trimmed);
        lock (_lock)
        {
            _cachedToken = trimmed;
            _cachedAt = DateTimeOffset.UtcNow;
            _hasCachedResult = true;
        }
    }

    private string? TryReadTokenFile()
    {
        try
        {
            if (File.Exists(_tokenPath))
            {
                var t = File.ReadAllText(_tokenPath).Trim();
                if (!string.IsNullOrEmpty(t)) return t;
            }
        }
        catch { }
        return null;
    }

    private static string? TryGhCliToken()
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo("gh", "auth token")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            });
            if (p is null) return null;
            if (!p.WaitForExit(1500))
            {
                try { p.Kill(); } catch { }
                return null;
            }
            if (p.ExitCode != 0) return null;
            var outText = p.StandardOutput.ReadToEnd().Trim();
            return !string.IsNullOrEmpty(outText) ? outText : null;
        }
        catch
        {
            return null;
        }
    }
}

public sealed class GitHubActionsPoller : IDisposable
{
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(10) };
    private readonly GitHubTokenStore _tokens;
    private readonly Dictionary<string, string> _etags = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, IReadOnlyList<GitHubBuild>> _repoBuilds = new(StringComparer.OrdinalIgnoreCase);
    private string? _userLogin;
    private DateTimeOffset _rateLimitedUntil = DateTimeOffset.MinValue;

    public bool IsAuthorized { get; private set; } = true;
    public DateTimeOffset LastPollAt { get; private set; } = DateTimeOffset.MinValue;

    public GitHubActionsPoller(GitHubTokenStore tokens)
    {
        _tokens = tokens;
        _http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("Ufuq-Windows", "1.0"));
        _http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
    }

    public bool ShouldPoll(DateTimeOffset now)
    {
        if (now < _rateLimitedUntil) return false;
        var anyRunning = _repoBuilds.Values.SelectMany(b => b).Any(b => b.State == GitHubBuildState.Running);
        var interval = anyRunning ? TimeSpan.FromSeconds(15) : TimeSpan.FromSeconds(60);
        return (now - LastPollAt) >= interval;
    }

    public async Task<IReadOnlyList<GitHubBuild>> PollAsync(IReadOnlyList<string> repos, DateTimeOffset now, CancellationToken ct = default)
    {
        LastPollAt = now;
        var token = _tokens.GetToken();
        if (string.IsNullOrWhiteSpace(token) || repos.Count == 0)
        {
            IsAuthorized = !string.IsNullOrWhiteSpace(token);
            return [];
        }

        if (_userLogin is null)
        {
            _userLogin = await FetchLoginAsync(token, ct);
        }

        foreach (var repo in repos.Distinct(StringComparer.OrdinalIgnoreCase).Take(10))
        {
            await PollRepoAsync(repo, token, now, ct);
        }

        return _repoBuilds
            .Where(kv => repos.Contains(kv.Key, StringComparer.OrdinalIgnoreCase))
            .SelectMany(kv => kv.Value)
            .OrderByDescending(b => b.UpdatedAt)
            .ToList();
    }

    private async Task<string?> FetchLoginAsync(string token, CancellationToken ct)
    {
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, "https://api.github.com/user");
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var res = await _http.SendAsync(req, ct);
            if (!res.IsSuccessStatusCode) return null;
            var node = JsonNode.Parse(await res.Content.ReadAsStringAsync(ct));
            return node?["login"]?.GetValue<string>();
        }
        catch { return null; }
    }

    private async Task PollRepoAsync(string repo, string token, DateTimeOffset now, CancellationToken ct)
    {
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, $"https://api.github.com/repos/{repo}/actions/runs?per_page=20");
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            if (_etags.TryGetValue(repo, out var etag)) req.Headers.TryAddWithoutValidation("If-None-Match", etag);

            using var res = await _http.SendAsync(req, ct);
            if (res.StatusCode == HttpStatusCode.NotModified) { IsAuthorized = true; return; }
            if (res.StatusCode == HttpStatusCode.Unauthorized) { IsAuthorized = false; return; }
            if (res.StatusCode is HttpStatusCode.Forbidden or (HttpStatusCode)429)
            {
                _rateLimitedUntil = now.AddMinutes(5);
                return;
            }
            if (!res.IsSuccessStatusCode) return;
            IsAuthorized = true;

            if (res.Headers.ETag is not null) _etags[repo] = res.Headers.ETag.ToString();
            var json = await res.Content.ReadAsStringAsync(ct);
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("workflow_runs", out var runsEl)) return;
            var runs = JsonSerializer.Deserialize<List<GitHubRun>>(runsEl.GetRawText()) ?? [];
            _repoBuilds[repo] = GitHubBuildGrouping.Group(repo, runs, _userLogin, now);
        }
        catch { }
    }

    public void Dispose() => _http.Dispose();
}
