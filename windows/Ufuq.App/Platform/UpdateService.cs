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

    static UpdateService()
    {
        Http.DefaultRequestHeaders.UserAgent.ParseAdd($"Ufuq/{BuildInfo.Version}");
        Http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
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
            var sigBytes = await Http.GetByteArrayAsync(update.Signature.Url);
            using (var resp = await Http.GetAsync(update.Installer.Url, HttpCompletionOption.ResponseHeadersRead))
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
        Process.Start(new ProcessStartInfo("msiexec", $"/i \"{path}\" /passive /norestart") { UseShellExecute = true });
        exitApp();
        return true;
    }
}
