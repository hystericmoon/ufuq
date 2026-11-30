using Windows.Media.Control;

namespace Ufuq.App.Platform;

internal sealed record NowPlayingInfo(string Title, string Artist, bool IsPlaying)
{
    public string WingText => string.IsNullOrWhiteSpace(Artist) ? Title : $"{Title} — {Artist}";
}

internal sealed class MediaService
{
    private GlobalSystemMediaTransportControlsSessionManager? _manager;

    public async Task<NowPlayingInfo?> PollAsync()
    {
        try
        {
            _manager ??= await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            var session = _manager.GetCurrentSession();
            if (session is null) return null;
            var playback = session.GetPlaybackInfo();
            var props = await session.TryGetMediaPropertiesAsync();
            if (string.IsNullOrWhiteSpace(props?.Title)) return null;
            var playing = playback.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
            return new NowPlayingInfo(props.Title.Trim(), props.Artist?.Trim() ?? string.Empty, playing);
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
}
