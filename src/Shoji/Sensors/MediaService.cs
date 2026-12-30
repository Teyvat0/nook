using System;
using System.IO;
using System.Threading.Tasks;
using Windows.Media.Control;
using Shoji.Core;

namespace Shoji.Sensors;

/// <summary>
/// "Now playing" from Windows' global media controls – works with Spotify, browsers (YouTube etc.),
/// Windows Media Player and anything else that shows up in the volume flyout.
/// </summary>
public sealed class MediaService
{
    GlobalSystemMediaTransportControlsSessionManager? _manager;
    string? _thumbKey;
    byte[]? _thumb;

    // Fallback timeline for players (e.g. NetEase Cloud Music) whose SMTC returns 00:00:00 for Start/Position/End.
    readonly object _estGate = new();
    string? _estKey;
    TimeSpan _estBase;
    TimeSpan _estOffset;
    DateTimeOffset _estTick;
    bool _estPlaying;
    string? _knownDurationKey;
    TimeSpan? _knownDuration;

    /// <summary>Supplies the track duration discovered from a lyrics API when SMTC does not report one.</summary>
    public void SetKnownDuration(string title, string artist, TimeSpan duration)
    {
        if (duration <= TimeSpan.Zero || string.IsNullOrEmpty(title))
            return;
        lock (_estGate)
        {
            _knownDurationKey = title + "|" + artist;
            _knownDuration = duration;
        }
    }

    /// <summary>Manually adjusts the estimated lyric/playback position by <paramref name="delta"/>.</summary>
    public void Nudge(TimeSpan delta)
    {
        lock (_estGate)
        {
            AdvanceEstimatedLocked(DateTimeOffset.UtcNow, _estPlaying);
            _estOffset += delta;
        }
    }

    /// <summary>Resets the estimated playback position back to 00:00.</summary>
    public void ResetPosition()
    {
        lock (_estGate)
        {
            _estBase = TimeSpan.Zero;
            _estOffset = TimeSpan.Zero;
            _estTick = DateTimeOffset.UtcNow;
        }
    }

    void AdvanceEstimatedLocked(DateTimeOffset now, bool playing)
    {
        if (_estTick != default && _estPlaying)
        {
            var elapsed = now - _estTick;
            if (elapsed > TimeSpan.Zero && elapsed <= TimeSpan.FromSeconds(5))
                _estBase += elapsed;
        }
        _estTick = now;
        _estPlaying = playing;
    }

    async Task<GlobalSystemMediaTransportControlsSession?> CurrentSessionAsync()
    {
        _manager ??= await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
        return _manager.GetCurrentSession();
    }

    public async Task<MediaInfo?> ReadAsync()
    {
        try
        {
            var session = await CurrentSessionAsync();
            if (session == null)
                return null;

            var props = await session.TryGetMediaPropertiesAsync();
            var playback = session.GetPlaybackInfo();
            var timeline = session.GetTimelineProperties();

            bool playing = playback.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
            string title = props.Title ?? "";
            string artist = string.IsNullOrEmpty(props.Artist) ? props.AlbumArtist ?? "" : props.Artist;
            string key = title + "|" + artist;

            TimeSpan? duration = timeline.EndTime > TimeSpan.Zero ? timeline.EndTime - timeline.StartTime : null;
            TimeSpan? position = null;
            if (duration != null)
            {
                // Apps only report position occasionally; extrapolate while playing.
                var pos = timeline.Position;
                if (playing)
                    pos += DateTimeOffset.Now - timeline.LastUpdatedTime;
                position = pos < TimeSpan.Zero ? TimeSpan.Zero : pos > duration ? duration : pos;
                lock (_estGate)
                {
                    _estKey = key;
                    _estBase = position.Value;
                    _estOffset = TimeSpan.Zero;
                    _estTick = DateTimeOffset.UtcNow;
                    _estPlaying = playing;
                }
            }
            else if (!string.IsNullOrEmpty(title))
            {
                // Player doesn't publish SMTC timeline (NetEase Cloud Music): estimate elapsed time locally.
                var now = DateTimeOffset.UtcNow;
                lock (_estGate)
                {
                    if (key != _estKey)
                    {
                        _estKey = key;
                        _estBase = TimeSpan.Zero;
                        _estOffset = TimeSpan.Zero;
                        _estTick = now;
                        _estPlaying = playing;
                    }
                    else
                    {
                        AdvanceEstimatedLocked(now, playing);
                    }
                    var est = _estBase + _estOffset;
                    position = est < TimeSpan.Zero ? TimeSpan.Zero : est;
                    if (_knownDurationKey == key && _knownDuration is TimeSpan kd && kd > TimeSpan.Zero)
                    {
                        duration = kd;
                        if (position > kd)
                            position = kd;
                    }
                }
            }

            if (key != _thumbKey)
            {
                // Apps often publish the title first and the cover a moment later: only remember the track once it has one.
                _thumb = await ReadThumbnailAsync(props);
                if (_thumb != null)
                    _thumbKey = key;
            }

            return new MediaInfo(
                Title: title,
                Artist: artist,
                App: FriendlyApp(session.SourceAppUserModelId),
                IsPlaying: playing,
                Position: position,
                Duration: duration,
                Thumbnail: _thumb);
        }
        catch (Exception ex)
        {
            // The media session API is flaky when apps open/close; just try again next tick.
            Log.Write($"Media read failed: {ex.Message}");
            _manager = null;
            return null;
        }
    }

    static async Task<byte[]?> ReadThumbnailAsync(GlobalSystemMediaTransportControlsSessionMediaProperties props)
    {
        if (props.Thumbnail == null)
            return null;
        try
        {
            using var winrtStream = await props.Thumbnail.OpenReadAsync();
            using var stream = winrtStream.AsStreamForRead();
            using var ms = new MemoryStream();
            await stream.CopyToAsync(ms);
            return ms.ToArray();
        }
        catch
        {
            return null;
        }
    }

    static string FriendlyApp(string appId)
    {
        if (string.IsNullOrEmpty(appId))
            return "";
        var id = appId.ToLowerInvariant();
        if (id.Contains("cloudmusic") || id.Contains("netease")) return "网易云音乐";
        if (id.Contains("qqmusic")) return "QQ 音乐";
        if (id.Contains("kugou")) return "酷狗音乐";
        if (id.Contains("kuwo")) return "酷我音乐";
        if (id.Contains("qishui") || id.Contains("soda")) return "汽水音乐";
        if (id.Contains("applemusic") || id.Contains("apple.music")) return "Apple Music";
        if (id.Contains("potplayer")) return "PotPlayer";
        if (id.Contains("spotify")) return "Spotify";
        if (id.Contains("chrome")) return "Chrome";
        if (id.Contains("msedge")) return "Edge";
        if (id.Contains("firefox")) return "Firefox";
        if (id.Contains("zunemusic") || id.Contains("mediaplayer")) return "媒体播放器";
        if (id.Contains("vlc")) return "VLC";
        var name = Path.GetFileNameWithoutExtension(appId.Split('!')[0]);
        return name.Length > 20 ? name[..20] : name;
    }

    public Task PlayPauseAsync() => Do(s => s.TryTogglePlayPauseAsync().AsTask());
    public Task NextAsync() => Do(s => s.TrySkipNextAsync().AsTask());
    public Task PreviousAsync() => Do(s => s.TrySkipPreviousAsync().AsTask());

    async Task Do(Func<GlobalSystemMediaTransportControlsSession, Task<bool>> action)
    {
        try
        {
            var session = await CurrentSessionAsync();
            if (session != null)
                await action(session);
        }
        catch (Exception ex)
        {
            Log.Write($"Media command failed: {ex.Message}");
        }
    }
}
