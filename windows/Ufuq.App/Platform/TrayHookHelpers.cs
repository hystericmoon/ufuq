using System.Diagnostics;
using System.Text.Json.Nodes;
using Ufuq.Core.GitHub;
using Windows.Graphics.Imaging;

namespace Ufuq.App.Platform;

internal static class TrayHookHelpers
{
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
        if (string.IsNullOrWhiteSpace(cwd) || !Directory.Exists(cwd)) return null;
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
            var url = p.StandardOutput.ReadToEnd().Trim();
            p.WaitForExit(1500);
            return p.ExitCode == 0 ? GitHubBuildGrouping.ParseOwnerRepoFromRemote(url) : null;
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
