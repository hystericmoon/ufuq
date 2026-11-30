using System.Text.Json;
using System.Text.Json.Serialization;

namespace Ufuq.Core.Agents;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum AgentSessionState
{
    Idle,
    Running,
    Waiting,
    Done,
}

public sealed record AgentSession
{
    public required string Id { get; init; }
    public required string Title { get; init; }
    public required string Cwd { get; init; }
    public required AgentSessionState State { get; init; }
    public required DateTimeOffset UpdatedAt { get; init; }
    public DateTimeOffset? RunningSince { get; init; }
    public DateTimeOffset? FinishedAt { get; init; }
}

public sealed record AgentHookEvent
{
    [JsonPropertyName("session_id")] public string? SessionId { get; init; }
    [JsonPropertyName("hook_event_name")] public string? HookEventName { get; init; }
    [JsonPropertyName("cwd")] public string? Cwd { get; init; }
    [JsonPropertyName("session_title")] public string? SessionTitle { get; init; }
    [JsonPropertyName("notification_type")] public string? NotificationType { get; init; }
    [JsonPropertyName("agent_id")] public string? AgentId { get; init; }
}

public static class AgentStateMachine
{
    public static readonly TimeSpan StaleAfter = TimeSpan.FromHours(6);
    public static readonly TimeSpan PruneAfter = TimeSpan.FromHours(24);
    public static readonly TimeSpan DoneWingWindow = TimeSpan.FromMinutes(5);
    public static readonly TimeSpan DonePeekThreshold = TimeSpan.FromSeconds(30);

    public static AgentSession? Apply(AgentSession? existing, AgentHookEvent ev, DateTimeOffset now)
    {
        var id = ev.SessionId?.Trim();
        var hook = ev.HookEventName?.Trim();
        if (string.IsNullOrEmpty(id) || string.IsNullOrEmpty(hook)) return existing;

        var cwd = !string.IsNullOrWhiteSpace(ev.Cwd) ? ev.Cwd.Trim() : (existing?.Cwd ?? string.Empty);
        var title = !string.IsNullOrWhiteSpace(ev.SessionTitle)
            ? ev.SessionTitle.Trim()
            : (!string.IsNullOrWhiteSpace(existing?.Title) ? existing!.Title : FolderTitle(cwd));

        switch (hook)
        {
            case "SessionStart":
                return new AgentSession
                {
                    Id = id,
                    Title = title,
                    Cwd = cwd,
                    State = AgentSessionState.Idle,
                    UpdatedAt = now,
                };
            case "UserPromptSubmit":
                return new AgentSession
                {
                    Id = id,
                    Title = title,
                    Cwd = cwd,
                    State = AgentSessionState.Running,
                    UpdatedAt = now,
                    RunningSince = existing?.State == AgentSessionState.Running ? (existing.RunningSince ?? now) : now,
                };
            case "PreToolUse":
            case "PostToolUse":
            case "PostToolUseFailure":
                if (existing is null) return null;
                return existing with
                {
                    Title = title,
                    Cwd = cwd,
                    State = AgentSessionState.Running,
                    UpdatedAt = now,
                    RunningSince = existing.RunningSince ?? now,
                    FinishedAt = null,
                };
            case "PermissionRequest":
                return new AgentSession
                {
                    Id = id,
                    Title = title,
                    Cwd = cwd,
                    State = AgentSessionState.Waiting,
                    UpdatedAt = now,
                    RunningSince = existing?.RunningSince,
                };
            case "Notification":
                if (ev.NotificationType is "permission_prompt" or "elicitation_dialog")
                {
                    return new AgentSession
                    {
                        Id = id,
                        Title = title,
                        Cwd = cwd,
                        State = AgentSessionState.Waiting,
                        UpdatedAt = now,
                        RunningSince = existing?.RunningSince,
                    };
                }
                return existing;
            case "Stop":
            case "StopFailure":
                if (existing is null) return null;
                return existing with
                {
                    Title = title,
                    Cwd = cwd,
                    State = AgentSessionState.Done,
                    UpdatedAt = now,
                    FinishedAt = now,
                };
            case "SessionEnd":
                return null;
            default:
                return existing;
        }
    }

    private static string FolderTitle(string cwd)
    {
        if (string.IsNullOrWhiteSpace(cwd)) return "Claude";
        var name = Path.GetFileName(cwd.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        return string.IsNullOrWhiteSpace(name) ? "Claude" : name;
    }

    public static string FormatStateWord(AgentSession session, DateTimeOffset now) => session.State switch
    {
        AgentSessionState.Waiting => "Needs input",
        AgentSessionState.Done => "Done",
        AgentSessionState.Idle => "Idle",
        AgentSessionState.Running => FormatRunning(session.RunningSince ?? session.UpdatedAt, now),
        _ => "Idle",
    };

    private static string FormatRunning(DateTimeOffset since, DateTimeOffset now)
    {
        var elapsed = now - since;
        if (elapsed.TotalMinutes < 1) return "Running <1m";
        if (elapsed.TotalHours < 1) return $"Running {(int)elapsed.TotalMinutes}m";
        return $"Running {(int)elapsed.TotalHours}h {elapsed.Minutes}m";
    }
}

public sealed class AgentStateStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    private readonly string _dir;

    public AgentStateStore(string dir)
    {
        _dir = dir;
    }

    public static AgentStateStore Default()
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var dir = string.IsNullOrWhiteSpace(appData)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config", "ufuq", "agents")
            : Path.Combine(appData, "Ufuq", "agents");
        return new AgentStateStore(dir);
    }

    public void ProcessHookJson(string stdinJson, DateTimeOffset now)
    {
        AgentHookEvent? ev;
        try { ev = JsonSerializer.Deserialize<AgentHookEvent>(stdinJson); }
        catch { return; }
        if (ev is null || string.IsNullOrWhiteSpace(ev.SessionId)) return;

        Directory.CreateDirectory(_dir);
        if (ev.HookEventName == "SessionStart") PruneOlderThan(now - AgentStateMachine.PruneAfter);

        var path = SessionFilePath(ev.SessionId);
        AgentSession? existing = null;
        if (File.Exists(path))
        {
            try { existing = JsonSerializer.Deserialize<AgentSession>(File.ReadAllText(path), JsonOptions); }
            catch { existing = null; }
        }

        var next = AgentStateMachine.Apply(existing, ev, now);
        if (next is null)
        {
            if (ev.HookEventName == "SessionEnd" && File.Exists(path))
            {
                try { File.Delete(path); } catch { }
            }
            return;
        }

        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(next, JsonOptions));
        File.Move(tmp, path, overwrite: true);
    }

    public IReadOnlyList<AgentSession> LoadActive(DateTimeOffset now)
    {
        if (!Directory.Exists(_dir)) return [];
        var cutoff = now - AgentStateMachine.StaleAfter;
        var list = new List<AgentSession>();
        foreach (var file in Directory.EnumerateFiles(_dir, "*.json"))
        {
            try
            {
                var s = JsonSerializer.Deserialize<AgentSession>(File.ReadAllText(file), JsonOptions);
                if (s is null || s.State == AgentSessionState.Idle || s.UpdatedAt < cutoff) continue;
                list.Add(s);
            }
            catch { }
        }
        return list.OrderByDescending(s => s.UpdatedAt).ToList();
    }

    public void PruneOlderThan(DateTimeOffset cutoff)
    {
        if (!Directory.Exists(_dir)) return;
        foreach (var file in Directory.EnumerateFiles(_dir, "*.json"))
        {
            try
            {
                if (File.GetLastWriteTimeUtc(file) < cutoff.UtcDateTime) File.Delete(file);
            }
            catch { }
        }
    }

    private string SessionFilePath(string sessionId)
    {
        var safe = new string(sessionId.Select(c => char.IsLetterOrDigit(c) || c is '-' or '_' ? c : '_').ToArray());
        return Path.Combine(_dir, safe + ".json");
    }
}
