using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Shoji.Core;

namespace Shoji.Sensors;

/// <summary>
/// Background poller for an online service: fetches every <c>interval</c>, keeps the last good result,
/// and records a short error message when something fails. Subclasses call <see cref="Start"/> last in their constructor.
/// </summary>
public abstract class Poller<T> : IDisposable where T : class
{
    protected static readonly HttpClient Http = CreateClient();

    readonly TimeSpan _interval;
    readonly CancellationTokenSource _cts = new();
    volatile TaskCompletionSource _wake = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public T? State { get; private set; }
    public string? Error { get; private set; }

    /// <summary>Set by a fetch that only partly worked (e.g. rate-limited): the result is kept and this shows as the error.</summary>
    protected string? Warning { get; set; }

    protected Poller(TimeSpan interval) => _interval = interval;

    static HttpClient CreateClient()
    {
var c = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("Nook/1.0.0");
        return c;
    }

    protected void Start() => _ = Task.Run(() => LoopAsync(_cts.Token));

    /// <summary>Fetch again now (e.g. right after toggling a light).</summary>
    public void Refresh() => _wake.TrySetResult();

    protected abstract Task<T> FetchAsync(CancellationToken ct);

    async Task LoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            // New wake-up signal *before* fetching, so a Refresh() during the fetch triggers another one right after.
            _wake = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            try
            {
                Warning = null;
                State = await FetchAsync(ct);
                Error = Warning;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                Error = ex is HttpRequestException { StatusCode: { } code } ? $"HTTP {(int)code}" : ex.Message;
                Log.Write($"{GetType().Name}: {ex.Message}");
            }

            try { await Task.WhenAny(Task.Delay(_interval, ct), _wake.Task); }
            catch (OperationCanceledException) { return; }
        }
    }

    public virtual void Dispose() => _cts.Cancel();
}

// The calendar (iCal) service lives in Calendars.cs.

// ---------------------------------------------------------------- GitHub

public sealed record RepoStatus(string Repo, string? Workflow, string? Branch, string? Status, string? Conclusion, DateTime? When, int OpenPulls, string? Error);

public sealed class GitHubService : Poller<IReadOnlyList<RepoStatus>>
{
    readonly List<string> _repos;
    readonly string? _token;
    readonly Dictionary<string, (EntityTagHeaderValue ETag, string Body)> _cache = new();
    DateTime _limitedUntil; // UTC; no requests before this

    sealed class RateLimitedException : Exception { }

    public GitHubService(List<string> repos, string? token) : base(Interval(repos.Count, token))
    {
        _repos = repos;
        _token = token;
        Start();
    }

    /// <summary>
    /// Two requests per repository per poll. Without a token GitHub allows 60 an hour, so with more repositories
    /// it polls less often (keeping ~50 an hour, leaving room for a refresh).
    /// </summary>
    static TimeSpan Interval(int repos, string? token) => string.IsNullOrEmpty(token)
        ? TimeSpan.FromMinutes(Math.Max(5, repos * 2 * 60 / 50.0))
        : TimeSpan.FromMinutes(2);

    string LimitText => L.F("rate-limited, retry in {0} min", Math.Max(1, (int)Math.Ceiling((_limitedUntil - DateTime.UtcNow).TotalMinutes)));

    async Task<JsonDocument> GetAsync(string path, CancellationToken ct)
    {
        if (DateTime.UtcNow < _limitedUntil)
            throw new RateLimitedException();
        using var r = new HttpRequestMessage(HttpMethod.Get, "https://api.github.com" + path);
        r.Headers.Accept.ParseAdd("application/vnd.github+json");
        if (!string.IsNullOrEmpty(_token))
            r.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _token);
        // Ask "has it changed?": an unchanged answer is an empty 304 (which with a token doesn't count against the limit).
        bool cached = _cache.TryGetValue(path, out var last);
        if (cached)
            r.Headers.IfNoneMatch.Add(last.ETag);
        using var resp = await Http.SendAsync(r, ct);
        bool limited = NoteLimits(resp);
        if (resp.StatusCode == System.Net.HttpStatusCode.NotModified && cached)
            return JsonDocument.Parse(last.Body);
        if (limited && !resp.IsSuccessStatusCode)
            throw new RateLimitedException();
        resp.EnsureSuccessStatusCode();
        string body = await resp.Content.ReadAsStringAsync(ct);
        if (resp.Headers.ETag is { } etag)
            _cache[path] = (etag, body);
        return JsonDocument.Parse(body);
    }

    /// <summary>Reads GitHub's rate-limit headers. Returns true (and stops polling until the reset) when the limit is used up.</summary>
    bool NoteLimits(HttpResponseMessage resp)
    {
        var now = DateTime.UtcNow;
        DateTime? until = null;
        if (resp.StatusCode is System.Net.HttpStatusCode.Forbidden or System.Net.HttpStatusCode.TooManyRequests && resp.Headers.RetryAfter is { } retry)
            until = retry.Delta is TimeSpan d ? now + d : retry.Date?.UtcDateTime;
        if (until == null && Header(resp, "x-ratelimit-remaining") == "0" && long.TryParse(Header(resp, "x-ratelimit-reset"), out long reset))
            until = DateTimeOffset.FromUnixTimeSeconds(reset).UtcDateTime;
        if (until is not DateTime u || u <= now)
            return false;
        // Never trust a wild value (a wrong clock, a bad header) for more than the hour the limit covers.
        u = u > now.AddMinutes(65) ? now.AddMinutes(65) : u;
        if (u > _limitedUntil)
            _limitedUntil = u;
        return true;
    }

    static string? Header(HttpResponseMessage resp, string name) =>
        resp.Headers.TryGetValues(name, out var values) ? values.FirstOrDefault()?.Trim() : null;

    protected override async Task<IReadOnlyList<RepoStatus>> FetchAsync(CancellationToken ct)
    {
        var list = new List<RepoStatus>();
        bool limited = false;
        foreach (var repo in _repos)
        {
            try
            {
                using var runs = await GetAsync($"/repos/{repo}/actions/runs?per_page=1", ct);
                using var pulls = await GetAsync($"/repos/{repo}/pulls?state=open&per_page=100", ct);
                var arr = runs.RootElement.GetProperty("workflow_runs");
                if (arr.GetArrayLength() == 0)
                {
                    list.Add(new RepoStatus(repo, null, null, null, null, null, pulls.RootElement.GetArrayLength(), null));
                    continue;
                }
                var run = arr[0];
                list.Add(new RepoStatus(repo,
                    run.GetProperty("name").GetString(),
                    run.GetProperty("head_branch").GetString(),
                    run.GetProperty("status").GetString(),
                    run.GetProperty("conclusion").ValueKind == JsonValueKind.String ? run.GetProperty("conclusion").GetString() : null,
                    run.GetProperty("updated_at").GetDateTime().ToLocalTime(),
                    pulls.RootElement.GetArrayLength(), null));
            }
            catch (RateLimitedException)
            {
                // Keep showing what we had for this repository; the tile's status line says why it isn't updating.
                limited = true;
                list.Add(State?.FirstOrDefault(s => s.Repo == repo && s.Error == null)
                         ?? new RepoStatus(repo, null, null, null, null, null, 0, LimitText));
            }
            catch (HttpRequestException ex)
            {
                list.Add(new RepoStatus(repo, null, null, null, null, null, 0,
                    ex.StatusCode is { } c ? (int)c == 404 ? L.T("not found (private? add a token)") : $"HTTP {(int)c}" : L.T("offline")));
            }
        }
        if (limited)
            Warning = "GitHub " + LimitText + (string.IsNullOrEmpty(_token) ? L.T(" (a token raises the limit)") : "");
        return list;
    }
}

// ---------------------------------------------------------------- lyrics

public sealed record LyricLine(TimeSpan Time, string Text);
public sealed record Lyrics(string Key, IReadOnlyList<LyricLine> Synced, string? Plain, TimeSpan? Duration = null, string? Source = null);

/// <summary>Synced lyrics: NetEase Cloud Music first (best for Chinese songs), falling back to lrclib.net.</summary>
public sealed class LyricsService : IDisposable
{
    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(15) };
    readonly Dictionary<string, Lyrics?> _cache = new();
    readonly HashSet<string> _loading = new();
    readonly Dictionary<string, DateTime> _failed = new();

    static LyricsService() => Http.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) Nook/1.0.0");

    /// <summary>Lyrics for the song, or null while loading / when there are none. Starts the download on first ask.</summary>
    public Lyrics? Get(string artist, string title, TimeSpan? duration, out bool loading)
    {
        string key = artist + "|" + title;
        lock (_cache)
        {
            loading = _loading.Contains(key);
            if (_cache.TryGetValue(key, out var hit))
                return hit;
            if (_failed.TryGetValue(key, out var failedAt) && DateTime.UtcNow - failedAt < TimeSpan.FromMinutes(1))
                return null;
            if (!loading)
            {
                _loading.Add(key);
                loading = true;
                _ = LoadAsync(key, artist, title, duration);
            }
            return null;
        }
    }

    async Task LoadAsync(string key, string artist, string title, TimeSpan? duration)
    {
        Lyrics? result = null;
        bool answered = false;

        // 1. NetEase Cloud Music (fast in China, great Chinese & international coverage).
        try
        {
            var (neResult, neAnswered) = await TryNetEaseAsync(key, artist, title);
            if (neResult != null)
            {
                result = neResult;
                answered = true;
            }
            else if (neAnswered)
            {
                answered = true;
            }
        }
        catch (Exception ex)
        {
            Log.Write($"NetEase lyrics failed: {ex.Message}");
        }

        // 2. Fallback to lrclib.net if NetEase had no lyrics.
        if (result == null)
        {
            try
            {
                string q = $"artist_name={Uri.EscapeDataString(artist)}&track_name={Uri.EscapeDataString(Clean(title))}";
                if (duration is TimeSpan d)
                    q += $"&duration={(int)d.TotalSeconds}";
                using var resp = await Http.GetAsync("https://lrclib.net/api/get?" + q);
                if (!resp.IsSuccessStatusCode)
                {
                    using var search = await Http.GetAsync($"https://lrclib.net/api/search?track_name={Uri.EscapeDataString(Clean(title))}&artist_name={Uri.EscapeDataString(artist)}");
                    if (search.IsSuccessStatusCode)
                    {
                        answered = true;
                        using var sdoc = JsonDocument.Parse(await search.Content.ReadAsStringAsync());
                        if (sdoc.RootElement.GetArrayLength() > 0)
                            result = Parse(key, sdoc.RootElement[0], duration);
                    }
                }
                else
                {
                    using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
                    result = Parse(key, doc.RootElement, duration);
                    answered = true;
                }
            }
            catch (Exception ex)
            {
                Log.Write($"LRCLIB lyrics failed: {ex.Message}");
            }
        }

        lock (_cache)
        {
            _loading.Remove(key);
            if (!answered && result == null)
            {
                if (_failed.Count > 50)
                    _failed.Clear();
                _failed[key] = DateTime.UtcNow;
                return;
            }
            _failed.Remove(key);
            if (_cache.Count > 50)
                _cache.Clear();
            _cache[key] = result;
        }
    }

    static async Task<(Lyrics? Lyrics, bool Answered)> TryNetEaseAsync(string key, string artist, string title)
    {
        string cleanTitle = Clean(title);
        string query = string.IsNullOrWhiteSpace(artist) ? cleanTitle : $"{cleanTitle} {artist}";
        using var searchReq = new HttpRequestMessage(HttpMethod.Get,
            $"https://music.163.com/api/search/get/web?s={Uri.EscapeDataString(query)}&type=1&limit=5");
        searchReq.Headers.Referrer = new Uri("https://music.163.com/");
        using var searchResp = await Http.SendAsync(searchReq);
        if (!searchResp.IsSuccessStatusCode)
            return (null, false);

        using var sdoc = JsonDocument.Parse(await searchResp.Content.ReadAsStringAsync());
        if (!sdoc.RootElement.TryGetProperty("result", out var res) || !res.TryGetProperty("songs", out var songs) || songs.GetArrayLength() == 0)
            return (null, true);

        // Pick best matching song id (prefer exact title + artist match).
        long songId = 0;
        TimeSpan? songDuration = null;
        int bestScore = -1;
        string wantTitle = cleanTitle.ToLowerInvariant();
        string wantArtist = (artist ?? "").ToLowerInvariant();
        foreach (var song in songs.EnumerateArray())
        {
            if (!song.TryGetProperty("id", out var idEl))
                continue;
            long id = idEl.GetInt64();
            string name = (song.TryGetProperty("name", out var nEl) ? nEl.GetString() ?? "" : "").ToLowerInvariant();
            int score = 0;
            if (name == wantTitle) score += 10;
            else if (name.Contains(wantTitle) || wantTitle.Contains(name)) score += 5;
            if (!string.IsNullOrEmpty(wantArtist) && song.TryGetProperty("artists", out var arts))
            {
                foreach (var a in arts.EnumerateArray())
                {
                    string an = (a.TryGetProperty("name", out var anEl) ? anEl.GetString() ?? "" : "").ToLowerInvariant();
                    if (!string.IsNullOrEmpty(an) && (an == wantArtist || wantArtist.Contains(an) || an.Contains(wantArtist)))
                    {
                        score += 10;
                        break;
                    }
                }
            }
            if (score > bestScore)
            {
                bestScore = score;
                songId = id;
                songDuration = song.TryGetProperty("duration", out var dEl) && dEl.ValueKind == JsonValueKind.Number
                    ? TimeSpan.FromMilliseconds(dEl.GetDouble())
                    : null;
            }
        }
        if (songId == 0)
            return (null, true);

        using var lyrReq = new HttpRequestMessage(HttpMethod.Get,
            $"https://music.163.com/api/song/lyric?id={songId}&lv=1&tv=1");
        lyrReq.Headers.Referrer = new Uri("https://music.163.com/");
        using var lyrResp = await Http.SendAsync(lyrReq);
        if (!lyrResp.IsSuccessStatusCode)
            return (null, false);

        using var ldoc = JsonDocument.Parse(await lyrResp.Content.ReadAsStringAsync());
        if (!ldoc.RootElement.TryGetProperty("lrc", out var lrcObj) || !lrcObj.TryGetProperty("lyric", out var lrcEl))
            return (null, true);
        string? raw = lrcEl.GetString();
        if (string.IsNullOrWhiteSpace(raw))
            return (null, true);
        return (ParseLrc(key, raw, null, songDuration, "NetEase Cloud Music"), true);
    }

    // "Song (Remastered 2011)" / "Song - Live" → "Song"
    static string Clean(string title) => Regex.Replace(title, @"\s*(\(.*?\)|\[.*?\]|-\s*(Remaster|Live|Radio|Single|Mono|Stereo).*)$", "", RegexOptions.IgnoreCase).Trim();

    static Lyrics? Parse(string key, JsonElement e, TimeSpan? fallbackDuration = null)
    {
        string? synced = e.TryGetProperty("syncedLyrics", out var s) ? s.GetString() : null;
        string? plain = e.TryGetProperty("plainLyrics", out var p) ? p.GetString() : null;
        TimeSpan? dur = e.TryGetProperty("duration", out var dEl) && dEl.ValueKind == JsonValueKind.Number && dEl.GetDouble() > 0
            ? TimeSpan.FromSeconds(dEl.GetDouble())
            : fallbackDuration;
        return ParseLrc(key, synced, plain, dur, "LRCLIB");
    }

    static Lyrics? ParseLrc(string key, string? synced, string? plain, TimeSpan? duration = null, string? source = null)
    {
        var lines = new List<LyricLine>();
        var timeTag = new Regex(@"\[(\d+):(\d+(?:\.\d+)?)\]");
        foreach (var rawLine in (synced ?? "").Split('\n'))
        {
            var line = rawLine.Trim();
            if (line.Length == 0)
                continue;
            var matches = timeTag.Matches(line);
            if (matches.Count == 0)
                continue;
            int lastEnd = matches[^1].Index + matches[^1].Length;
            string text = line[lastEnd..].Trim();
            foreach (Match m in matches)
            {
                var ts = TimeSpan.FromMinutes(int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture))
                       + TimeSpan.FromSeconds(double.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture));
                lines.Add(new LyricLine(ts, text));
            }
        }
        lines.Sort((a, b) => a.Time.CompareTo(b.Time));
        return lines.Count == 0 && string.IsNullOrWhiteSpace(plain) ? null : new Lyrics(key, lines, plain, duration, source);
    }

    public void Dispose() { }
}

// ---------------------------------------------------------------- focus timer

/// <summary>Pomodoro: focus / break cycles. Kept outside the tile so changing theme or page doesn't reset it.</summary>
public sealed class FocusTimer : IDisposable
{
    public TimeSpan Focus { get; }
    public TimeSpan Break { get; }
    public bool OnBreak { get; private set; }
    public bool Running { get; private set; }
    public int Completed { get; private set; }

    TimeSpan _remaining;
    DateTime _endsAt;

    public FocusTimer(int focusMinutes, int breakMinutes)
    {
        Focus = TimeSpan.FromMinutes(Math.Clamp(focusMinutes, 1, 180));
        Break = TimeSpan.FromMinutes(Math.Clamp(breakMinutes, 1, 60));
        _remaining = Focus;
    }

    public TimeSpan Length => OnBreak ? Break : Focus;

    /// <summary>Time left; moves to the next phase (and plays a sound) when one ends.</summary>
    public TimeSpan Remaining
    {
        get
        {
            if (!Running)
                return _remaining;
            var left = _endsAt - DateTime.UtcNow;
            if (left > TimeSpan.Zero)
                return left;
            if (!OnBreak)
                Completed++;
            OnBreak = !OnBreak;
            _remaining = Length;
            _endsAt = DateTime.UtcNow + _remaining;
System.Media.SystemSounds.Asterisk.Play();
            return _remaining;
        }
    }

    public void StartPause()
    {
        if (Running)
        {
            _remaining = Remaining;
            Running = false;
        }
        else
        {
            _endsAt = DateTime.UtcNow + _remaining;
            Running = true;
        }
    }

    public void Reset()
    {
        Running = false;
        OnBreak = false;
        _remaining = Focus;
    }

    public void Skip()
    {
        bool wasRunning = Running;
        OnBreak = !OnBreak;
        _remaining = Length;
        _endsAt = DateTime.UtcNow + _remaining;
        Running = wasRunning;
    }

    public void Dispose() { }
}
