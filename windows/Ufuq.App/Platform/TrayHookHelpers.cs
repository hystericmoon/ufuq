using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json.Nodes;
using Ufuq.Core.GitHub;
using Windows.Graphics.Imaging;

namespace Ufuq.App.Platform;

internal static class TrayHookHelpers
{
    private static readonly ConcurrentDictionary<string, (string? Repo, DateTimeOffset ExpiresAt)> RepoCache =
        new(StringComparer.OrdinalIgnoreCase);
    private static readonly TimeSpan RepoCacheTtl = TimeSpan.FromMinutes(5);
    public static async Task<string?> ConvertImageAsync(string sourcePath, bool toPng)
    {
        try
        {
            if (!File.Exists(sourcePath)) return null;
            using var inStream = File.OpenRead(sourcePath);
            var decoder = await BitmapDecoder.CreateAsync(inStream.AsRandomAccessStream());
            var softwareBitmap = await decoder.GetSoftwareBitmapAsync();

            var ext = toPng ? ".png" : ".jpg";
            var dir = Path.GetDirectoryName(sourcePath) ?? Path.GetTempPath();
            var stem = Path.GetFileNameWithoutExtension(sourcePath);
            var outPath = Path.Combine(dir, $"{stem}{ext}");
            var i = 1;
            while (File.Exists(outPath))
            {
                outPath = Path.Combine(dir, $"{stem} ({i++}){ext}");
            }

            using var outStream = File.Create(outPath);
            var encoderId = toPng ? BitmapEncoder.PngEncoderId : BitmapEncoder.JpegEncoderId;
            var encoder = await BitmapEncoder.CreateAsync(encoderId, outStream.AsRandomAccessStream());
            encoder.SetSoftwareBitmap(softwareBitmap);
            await encoder.FlushAsync();
            return outPath;
        }
        catch
        {
            return null;
        }
    }

    public static void OpenPath(string path)
    {
        try
        {
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch { }
    }

    public static void RevealInExplorer(string path)
    {
        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true });
        }
        catch { }
    }

    public static string? ResolveGitHubRepo(string cwd)
    {
        if (string.IsNullOrWhiteSpace(cwd)) return null;
        string normalized;
        try { normalized = Path.GetFullPath(cwd.Trim()); }
        catch { return null; }

        var now = DateTimeOffset.UtcNow;
        if (RepoCache.TryGetValue(normalized, out var cached) && cached.ExpiresAt > now)
        {
            return cached.Repo;
        }

        if (!Directory.Exists(normalized))
        {
            CacheRepo(normalized, null, now);
            return null;
        }

        string? resolved = null;
        if (TryResolveGitHubRepoFromConfig(normalized, out var fromConfig))
        {
            resolved = fromConfig;
        }
        else
        {
            resolved = TryResolveGitHubRepoWithGit(normalized);
        }

        CacheRepo(normalized, resolved, now);
        return resolved;
    }

    private static void CacheRepo(string key, string? repo, DateTimeOffset now)
    {
        if (RepoCache.Count > 256) RepoCache.Clear();
        RepoCache[key] = (repo, now + RepoCacheTtl);
    }

    private static bool TryResolveGitHubRepoFromConfig(string cwd, out string? repo)
    {
        repo = null;
        try
        {
            var dir = new DirectoryInfo(cwd);
            while (dir is not null)
            {
                var dotGit = Path.Combine(dir.FullName, ".git");
                string? configPath = null;
                if (Directory.Exists(dotGit))
                {
                    configPath = Path.Combine(dotGit, "config");
                }
                else if (File.Exists(dotGit))
                {
                    var line = File.ReadLines(dotGit).FirstOrDefault()?.Trim();
                    if (line is not null && line.StartsWith("gitdir:", StringComparison.OrdinalIgnoreCase))
                    {
                        var gitDir = line["gitdir:".Length..].Trim();
                        if (!Path.IsPathRooted(gitDir)) gitDir = Path.GetFullPath(Path.Combine(dir.FullName, gitDir));
                        var commonDirFile = Path.Combine(gitDir, "commondir");
                        if (File.Exists(commonDirFile))
                        {
                            var commonRel = File.ReadAllText(commonDirFile).Trim();
                            var commonDir = Path.IsPathRooted(commonRel) ? commonRel : Path.GetFullPath(Path.Combine(gitDir, commonRel));
                            configPath = Path.Combine(commonDir, "config");
                        }
                        else
                        {
                            configPath = Path.Combine(gitDir, "config");
                        }
                    }
                }

                if (configPath is not null)
                {
                    if (!File.Exists(configPath)) return false;
                    return TryParseGitConfigOrigin(configPath, out repo);
                }
                dir = dir.Parent;
            }
        }
        catch { }
        return false;
    }

    private static bool TryParseGitConfigOrigin(string configPath, out string? repo)
    {
        repo = null;
        var inOrigin = false;
        foreach (var rawLine in File.ReadLines(configPath))
        {
            var line = rawLine.Trim();
            if (line.Length == 0 || line[0] is '#' or ';') continue;
            if (line[0] == '[')
            {
                inOrigin = line.Equals("[remote \"origin\"]", StringComparison.OrdinalIgnoreCase);
                continue;
            }
            if (!inOrigin) continue;
            var eq = line.IndexOf('=');
            if (eq <= 0) continue;
            var key = line[..eq].Trim();
            if (key.Equals("url", StringComparison.OrdinalIgnoreCase))
            {
                var url = line[(eq + 1)..].Trim();
                repo = GitHubBuildGrouping.ParseOwnerRepoFromRemote(url);
                return true;
            }
        }
        return false;
    }

    private static string? TryResolveGitHubRepoWithGit(string cwd)
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo("git", $"-C \"{cwd}\" remote get-url origin")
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
            var url = p.StandardOutput.ReadToEnd().Trim();
            return GitHubBuildGrouping.ParseOwnerRepoFromRemote(url);
        }
        catch
        {
            return null;
        }
    }
}

internal static class ClaudeHookInstaller
{
    private static readonly string[] HookEvents =
    [
        "SessionStart", "UserPromptSubmit", "PreToolUse", "PostToolUse",
        "PostToolUseFailure", "PermissionRequest", "Notification",
        "Stop", "StopFailure", "SessionEnd"
    ];

    public static string DefaultClaudeDir() =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude");

    public static bool IsInstalled(string claudeDir)
    {
        var path = Path.Combine(claudeDir, "settings.json");
        if (!File.Exists(path)) return false;
        try
        {
            return File.ReadAllText(path).Contains("--hook", StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    public static bool Install(string claudeDir)
    {
        var exe = Environment.ProcessPath;
        if (string.IsNullOrEmpty(exe)) return false;
        var settingsPath = Path.Combine(claudeDir, "settings.json");
        try
        {
            Directory.CreateDirectory(claudeDir);
            JsonObject root;
            if (File.Exists(settingsPath))
            {
                var raw = File.ReadAllText(settingsPath);
                var backup = settingsPath + ".ufuq-backup";
                if (!File.Exists(backup)) File.WriteAllText(backup, raw);
                root = JsonNode.Parse(raw) as JsonObject ?? [];
            }
            else
            {
                root = [];
            }

            var hooks = root["hooks"] as JsonObject ?? [];
            root["hooks"] = hooks;

            var cmd = $"\"{exe}\" --hook";
            foreach (var evName in HookEvents)
            {
                var arr = hooks[evName] as JsonArray ?? [];
                hooks[evName] = arr;
                var already = arr.Any(n => n?.ToJsonString().Contains("--hook", StringComparison.OrdinalIgnoreCase) == true);
                if (!already)
                {
                    arr.Add(new JsonObject
                    {
                        ["hooks"] = new JsonArray
                        {
                            new JsonObject
                            {
                                ["type"] = "command",
                                ["command"] = cmd,
                            }
                        }
                    });
                }
            }

            File.WriteAllText(settingsPath, root.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
            return true;
        }
        catch
        {
            return false;
        }
    }
}
