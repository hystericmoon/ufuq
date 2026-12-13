using System.Diagnostics;
using System.Security.Cryptography;
using Ufuq.Core.Update;

namespace Ufuq.App.Platform;

internal abstract record UpdateUiState
{
    public sealed record Disabled : UpdateUiState;
    public sealed record Idle : UpdateUiState;
    public sealed record Checking : UpdateUiState;
    public sealed record UpToDate(string Version) : UpdateUiState;
    public sealed record Available(AvailableUpdate Update) : UpdateUiState;
    public sealed record Downloading(AvailableUpdate Update, double Progress) : UpdateUiState;
    public sealed record Ready(AvailableUpdate Update, string InstallerPath) : UpdateUiState;
    public sealed record Failed(string Message) : UpdateUiState;
}

internal sealed class UpdateService
{
    private const string LatestUrl = "https://api.github.com/repos/hystericmoon/ufuq/releases/latest";
    private const string ListUrl = "https://api.github.com/repos/hystericmoon/ufuq/releases?per_page=30";

    private static readonly HttpClient Http = new()
    {
        Timeout = TimeSpan.FromSeconds(20),
    };

    private static readonly HttpClient DownloadHttp = new()
    {
        Timeout = TimeSpan.FromMinutes(10),
    };

    static UpdateService()
    {
        Http.DefaultRequestHeaders.UserAgent.ParseAdd($"Ufuq/{BuildInfo.Version}");
        Http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        DownloadHttp.DefaultRequestHeaders.UserAgent.ParseAdd($"Ufuq/{BuildInfo.Version}");
    }

    public bool Enabled => !string.IsNullOrWhiteSpace(BuildInfo.UpdatePublicKey);
    public UpdateUiState State { get; private set; } = string.IsNullOrWhiteSpace(BuildInfo.UpdatePublicKey)
        ? new UpdateUiState.Disabled()
        : new UpdateUiState.Idle();

    public event Action? StateChanged;

    private void Set(UpdateUiState next)
    {
        State = next;
        StateChanged?.Invoke();
    }

    public async Task CheckAsync(bool includeBeta)
    {
        if (!Enabled) return;
        Set(new UpdateUiState.Checking());
        try
        {
            var json = await Http.GetStringAsync(includeBeta ? ListUrl : LatestUrl);
            var list = includeBeta
                ? GitHubReleases.ParseList(json)
                : (GitHubReleases.ParseLatest(json) is { } single ? new[] { single } : null);
            if (list is null)
            {
                Set(new UpdateUiState.Failed("Could not parse release feed."));
                return;
            }
            var update = GitHubReleases.Pick(list, BuildInfo.Version, includeBeta);
            Set(update is not null ? new UpdateUiState.Available(update) : new UpdateUiState.UpToDate(BuildInfo.Version));
        }
        catch (Exception ex)
        {
            Set(new UpdateUiState.Failed($"Update check failed: {ex.Message}"));
        }
    }

    public async Task DownloadAndVerifyAsync()
    {
        if (State is not UpdateUiState.Available(var update)) return;
        var dir = Path.Combine(Path.GetTempPath(), "Ufuq");
        Directory.CreateDirectory(dir);
        var msiPath = Path.Combine(dir, update.Installer.Name);
        try
        {
            Set(new UpdateUiState.Downloading(update, 0));
            var sigBytes = await DownloadHttp.GetByteArrayAsync(update.Signature.Url);
            using (var resp = await DownloadHttp.GetAsync(update.Installer.Url, HttpCompletionOption.ResponseHeadersRead))
            {
                resp.EnsureSuccessStatusCode();
                var total = resp.Content.Headers.ContentLength ?? update.Installer.Size;
                await using var src = await resp.Content.ReadAsStreamAsync();
                await using var dst = File.Create(msiPath);
                var buf = new byte[65536];
                long done = 0;
                int read;
                while ((read = await src.ReadAsync(buf)) > 0)
                {
                    await dst.WriteAsync(buf.AsMemory(0, read));
                    done += read;
                    if (total > 0) Set(new UpdateUiState.Downloading(update, (double)done / total));
                }
            }

            var msiBytes = await File.ReadAllBytesAsync(msiPath);
            if (!Ed25519Verifier.VerifyRawPublicKey(BuildInfo.UpdatePublicKey, msiBytes, sigBytes))
            {
                File.Delete(msiPath);
                Set(new UpdateUiState.Failed("Installer signature check failed."));
                return;
            }

            if (!string.IsNullOrEmpty(update.Installer.Sha256))
            {
                var hash = Convert.ToHexString(SHA256.HashData(msiBytes)).ToLowerInvariant();
                if (!string.Equals(hash, update.Installer.Sha256, StringComparison.OrdinalIgnoreCase))
                {
                    File.Delete(msiPath);
                    Set(new UpdateUiState.Failed("Installer checksum mismatch."));
                    return;
                }
            }

            Set(new UpdateUiState.Ready(update, msiPath));
        }
        catch (Exception ex)
        {
            if (File.Exists(msiPath)) File.Delete(msiPath);
            Set(new UpdateUiState.Failed($"Download failed: {ex.Message}"));
        }
    }

    public bool LaunchInstallerAndExit(Action exitApp)
    {
        if (State is not UpdateUiState.Ready(_, var path) || !File.Exists(path)) return false;

        var dir = Path.GetDirectoryName(path) ?? Path.Combine(Path.GetTempPath(), "Ufuq");
        Directory.CreateDirectory(dir);
        var scriptPath = Path.Combine(dir, "apply-update.ps1");
        var exePath = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(exePath))
        {
            exePath = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Ufuq",
                "Ufuq.exe");
        }

        const string script = """
            param([int]$OldPid, [string]$MsiPath, [string]$ExePath)
            try { Wait-Process -Id $OldPid -Timeout 10 -ErrorAction SilentlyContinue } catch {}
            Start-Sleep -Milliseconds 400
            $proc = Start-Process -FilePath "msiexec.exe" -ArgumentList @("/i", "`"$MsiPath`"", "/passive", "/norestart") -Wait -PassThru
            if ($proc.ExitCode -eq 0 -and (Test-Path $ExePath)) {
                Start-Process -FilePath $ExePath
            }
            """;
        File.WriteAllText(scriptPath, script);

        Process.Start(new ProcessStartInfo("powershell.exe")
        {
            Arguments = $"-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"{scriptPath}\" -OldPid {Environment.ProcessId} -MsiPath \"{path}\" -ExePath \"{exePath}\"",
            UseShellExecute = false,
            CreateNoWindow = true,
        });
        exitApp();
        return true;
    }
}
