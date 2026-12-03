using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Media.Control;
using Windows.Storage.Streams;

namespace Ufuq.App.Platform;

internal sealed record NowPlayingInfo(
    string Title,
    string Artist,
    string? Album,
    string? AppName,
    bool IsPlaying,
    double? DurationSeconds,
    double? ElapsedSeconds,
    DateTimeOffset? Timestamp,
    byte[]? ArtworkBytes)
{
    public string WingText => string.IsNullOrWhiteSpace(Artist) ? Title : $"{Title} — {Artist}";

    public double CurrentElapsed(DateTimeOffset now)
    {
        var basePos = ElapsedSeconds ?? 0;
        if (!IsPlaying || Timestamp is not { } ts) return Math.Max(0, basePos);
        var pos = basePos + (now - ts).TotalSeconds;
        return DurationSeconds is { } dur && dur > 0 ? Math.Clamp(pos, 0, dur) : Math.Max(0, pos);
    }
}

internal sealed class MediaService
{
    private GlobalSystemMediaTransportControlsSessionManager? _manager;
    private string? _lastArtKey;
    private byte[]? _lastArtBytes;
    private NowPlayingInfo? _lastInfo;

    public async Task<NowPlayingInfo?> PollAsync()
    {
        try
        {
            _manager ??= await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            var session = _manager.GetCurrentSession();
            if (session is null)
            {
                ClearCache();
                return null;
            }
            var playback = session.GetPlaybackInfo();
            var props = await session.TryGetMediaPropertiesAsync();
            if (string.IsNullOrWhiteSpace(props?.Title))
            {
                ClearCache();
                return null;
            }

            var title = props.Title.Trim();
            var artist = props.Artist?.Trim() ?? string.Empty;
            var album = string.IsNullOrWhiteSpace(props.AlbumTitle) ? null : props.AlbumTitle.Trim();
            var appName = string.IsNullOrWhiteSpace(session.SourceAppUserModelId) ? null : session.SourceAppUserModelId;
            var playing = playback.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;

            var tl = session.GetTimelineProperties();
            double? dur = tl.EndTime > tl.StartTime ? (tl.EndTime - tl.StartTime).TotalSeconds : null;
            double? elapsed = tl.EndTime > tl.StartTime ? Math.Max(0, (tl.Position - tl.StartTime).TotalSeconds) : null;
            var ts = tl.LastUpdatedTime != default ? tl.LastUpdatedTime : DateTimeOffset.UtcNow;

            var artKey = $"{title}|{artist}|{album}";
            if (artKey != _lastArtKey)
            {
                _lastArtKey = artKey;
                _lastArtBytes = await ReadThumbnailAsync(props.Thumbnail);
            }

            if (_lastInfo is { } prev &&
                prev.Title == title &&
                prev.Artist == artist &&
                prev.Album == album &&
                prev.AppName == appName &&
                prev.IsPlaying == playing &&
                Nullable.Equals(prev.DurationSeconds, dur) &&
                Nullable.Equals(prev.ElapsedSeconds, elapsed) &&
                Nullable.Equals(prev.Timestamp, ts) &&
                ReferenceEquals(prev.ArtworkBytes, _lastArtBytes))
            {
                return prev;
            }

            _lastInfo = new NowPlayingInfo(title, artist, album, appName, playing, dur, elapsed, ts, _lastArtBytes);
            return _lastInfo;
        }
        catch
        {
            return null;
        }
    }

    private void ClearCache()
    {
        _lastArtKey = null;
        _lastArtBytes = null;
        _lastInfo = null;
    }

    private static async Task<byte[]?> ReadThumbnailAsync(IRandomAccessStreamReference? thumbRef)
    {
        if (thumbRef is null) return null;
        try
        {
            using var stream = await thumbRef.OpenReadAsync();
            if (stream.Size == 0 || stream.Size > 4 * 1024 * 1024) return null;
            var bytes = new byte[stream.Size];
            await stream.ReadAsync(bytes.AsBuffer(), (uint)stream.Size, InputStreamOptions.None);
            return bytes;
        }
        catch
        {
            return null;
        }
    }

    public async Task TogglePlayPauseAsync()
    {
        try
        {
            var session = _manager?.GetCurrentSession();
            if (session is not null) await session.TryTogglePlayPauseAsync();
        }
        catch { }
    }

    public async Task NextAsync()
    {
        try
        {
            var session = _manager?.GetCurrentSession();
            if (session is not null) await session.TrySkipNextAsync();
        }
        catch { }
    }

    public async Task PreviousAsync()
    {
        try
        {
            var session = _manager?.GetCurrentSession();
            if (session is not null) await session.TrySkipPreviousAsync();
        }
        catch { }
    }

    public async Task SeekAsync(double seconds)
    {
        try
        {
            var session = _manager?.GetCurrentSession();
            if (session is null) return;
            var tl = session.GetTimelineProperties();
            var target = tl.StartTime + TimeSpan.FromSeconds(Math.Max(0, seconds));
            await session.TryChangePlaybackPositionAsync(target.Ticks);
        }
        catch { }
    }
}
