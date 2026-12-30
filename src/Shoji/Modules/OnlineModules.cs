using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Shoji.Core;
using Shoji.Sensors;
using Shoji.UI;

namespace Shoji.Modules;

/// <summary>Shared bits for tiles that show data from an online service.</summary>
public abstract class OnlineModule : Module
{
    protected readonly TextBlock Status;

    protected OnlineModule(ModuleConfig config, string title) : base(config, title)
    {
        Status = W.Text("", Theme.Small, Theme.Dim);
        Status.TextWrapping = TextWrapping.Wrap;
    }

    /// <summary>Text shown when the tile still needs settings.</summary>
    protected static TextBlock SetupHint(string what) =>
        new()
        {
            Text = L.F("Set {0} in Settings → Pages → this tile.", what),
            Foreground = Theme.Dim, FontSize = Theme.Small, FontFamily = Theme.Font, TextWrapping = TextWrapping.Wrap,
        };

    /// <summary>
    /// Text shown when the tile's token (or other credential) could not be read from the system's credential store:
    /// it is locked or not running, or the entry is gone. Said on the tile, so it isn't mistaken for a wrong token.
    /// </summary>
    protected static TextBlock SecretHint(string what, string? problem) =>
        new()
        {
            Text = $"{L.T(what)}: {problem}",
            Foreground = Theme.Warn, FontSize = Theme.Small, FontFamily = Theme.Font, TextWrapping = TextWrapping.Wrap,
        };

    protected static string Ago(DateTime t)
    {
        var d = DateTime.Now - t;
        return d.TotalMinutes < 1 ? L.T("just now") : d.TotalHours < 1 ? L.F("{0}m ago", (int)d.TotalMinutes) : d.TotalDays < 1 ? L.F("{0}h ago", (int)d.TotalHours) : L.F("{0}d ago", (int)d.TotalDays);
    }

    protected static BitmapImage? Image(byte[]? bytes, int width)
    {
        if (bytes == null)
            return null;
        try
        {
            var img = new BitmapImage();
            img.BeginInit();
            img.CacheOption = BitmapCacheOption.OnLoad;
            img.DecodePixelWidth = width;
            img.StreamSource = new System.IO.MemoryStream(bytes);
            img.EndInit();
            img.Freeze();
            return img;
        }
        catch
        {
            return null;
        }
    }
}

/// <summary>Upcoming events from iCal feeds.</summary>
public sealed class AgendaModule : OnlineModule
{
    readonly AgendaService? _agenda;
    readonly int _days;
    readonly StackPanel _list = new();
    string _shown = "";

    public AgendaModule(ModuleConfig config, AppConfig app) : base(config, "Agenda")
    {
        // The tile's own links, else the calendars from Settings → Weather & time (shared with Clock and Calendar).
        _agenda = CalendarFeeds.Service(CalendarFeeds.For(config, app));
        if (_agenda == null)
        {
            View = MakeTile(new TextBlock
            {
                Text = L.T("Add your calendar's iCal link in Settings → Weather & time → Calendars (Google Calendar: Settings → your calendar → Secret address in iCal format)."),
                Foreground = Theme.Dim, FontSize = Theme.Small, FontFamily = Theme.Font, TextWrapping = TextWrapping.Wrap,
            });
            return;
        }
        _days = Math.Clamp(config.OptInt("Days", 3), 1, 31);
        View = MakeTile(new ScrollViewer { Content = _list, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden }.FadeOverflow(), Status);
    }

    /// <summary>A calendar's colour: its own from Settings, else one of the theme's by its place in the list.</summary>
    public static Brush CalendarBrush(AgendaService? agenda, int calendar)
    {
        if (agenda != null && calendar < agenda.Feeds.Count && agenda.Feeds[calendar].Color is { Length: > 0 } hex)
            return Theme.Freeze(new SolidColorBrush(Theme.Parse(hex, "#888888")));
        return (calendar % 4) switch { 0 => Theme.Accent, 1 => Theme.Accent2, 2 => Theme.Good, _ => Theme.Warn };
    }

    public override void Update(Snapshot s)
    {
        if (_agenda == null)
            return;
        Status.Text = _agenda.Error ?? "";
        Status.Foreground = Theme.Warn;
        var all = _agenda.State;
        if (all == null)
            return;
        // The shared service holds the whole month; this tile shows what's still ahead within its days. Something
        // that began earlier but is still on (a conference, a holiday week) is listed under today.
        var now = DateTime.Now;
        var events = all.Where(e => e.Until > now && e.Start < DateTime.Today.AddDays(_days)).ToList();
        bool colours = _agenda.Feeds.Count > 1;

        // Rebuild only when something changed (or the minute did, for "in 5 min").
        string key = s.Time.ToString("HHmm") + string.Join("|", events.Select(e => e.Start.Ticks + e.Title));
        if (key == _shown)
            return;
        _shown = key;
        _list.Children.Clear();

        if (events.Count == 0)
            _list.Children.Add(W.Empty("\uE787", L.T("Nothing coming up.")));

        foreach (var day in events.GroupBy(e => e.Start.Date < DateTime.Today ? DateTime.Today : e.Start.Date))
        {
            string heading = day.Key == DateTime.Today ? L.T("Today") : day.Key == DateTime.Today.AddDays(1) ? L.T("Tomorrow") : day.Key.ToString(L.T("dddd d MMM"), L.Culture);
            var h = W.Text(heading, Theme.Small, Theme.Accent, FontWeights.SemiBold);
            h.Margin = new Thickness(0, _list.Children.Count == 0 ? 0 : 6, 0, 2);
            _list.Children.Add(h);
            foreach (var e in day)
            {
                string time = e.AllDay ? L.T("all day") : e.Start < DateTime.Today ? "→ " + e.Until.ToString(Theme.Current.Japanese ? "H:mm" : "t") : e.Start.ToString(Theme.Current.Japanese ? "H:mm" : "t");
                var row = W.Row("", out var title, out var when);
                when.Text = time;
                when.Width = 64;
                Grid.SetColumn(when, 0);
                Grid.SetColumn(title, 1);
                row.ColumnDefinitions[0].Width = GridLength.Auto;
                row.ColumnDefinitions[1].Width = new GridLength(1, GridUnitType.Star);
                title.HorizontalAlignment = HorizontalAlignment.Left;
                title.Text = e.Title;
                title.ToolTip = e.Location;
                if (colours)
                    when.Foreground = CalendarBrush(_agenda, e.Calendar); // which calendar it's from
                // The next timed event today stands out, with a countdown when it's close.
                if (!e.AllDay && e.Start.Date == DateTime.Today && e.Start > DateTime.Now && e.Start - DateTime.Now < TimeSpan.FromHours(1))
                {
                    title.Foreground = Theme.Warn;
                    when.Text = L.F("in {0}m", (int)(e.Start - DateTime.Now).TotalMinutes + 1);
                    when.Foreground = Theme.Warn;
                }
                _list.Children.Add(row);
            }
        }
    }
}

/// <summary>CI status and open pull requests per repository.</summary>
public sealed class GitHubModule : OnlineModule
{
    readonly GitHubService? _gh;
    readonly RowList _list = new();

    public GitHubModule(ModuleConfig config, Collector collector) : base(config, "GitHub")
    {
        var repos = config.OptList("Repos");
        if (repos.Count == 0)
        {
            View = MakeTile(SetupHint(L.T("one or more repositories (owner/repo)")));
            return;
        }
        if (!Secrets.TryReveal(config.Opt("Token"), out string? token, out string? problem))
        {
            View = MakeTile(SecretHint("Token", problem));
            return;
        }
        _gh = collector.Service($"github:{string.Join(",", repos)}:{token?.GetHashCode()}", () => new GitHubService(repos, token));
        View = MakeTile(_list, Status);
    }

    public override void Update(Snapshot s)
    {
        if (_gh == null)
            return;
        Status.Text = _gh.Error ?? "";
        var repos = _gh.State;
        if (repos == null)
            return;

        for (int i = 0; i < repos.Count; i++)
        {
            var r = repos[i];
            string name = r.Repo.Contains('/') ? r.Repo[(r.Repo.IndexOf('/') + 1)..] : r.Repo;
            if (r.Error != null)
            {
                _list.Set(i, name, r.Error, valueColor: Theme.Warn);
                continue;
            }
            var (mark, color) = (r.Status, r.Conclusion) switch
            {
                ("completed", "success") => ("✓", Theme.Good),
                ("completed", "failure" or "timed_out" or "startup_failure") => ("✗", Theme.Crit),
                ("completed", _) => ("–", Theme.Dim),
                (null, _) => ("", Theme.Dim),
                _ => ("●", Theme.Warn), // queued / in progress
            };
            string prs = r.OpenPulls == 0 ? "" : $"  ·  {r.OpenPulls} PR{(r.OpenPulls == 1 ? "" : "s")}";
            string when = r.When is DateTime t ? "  " + Ago(t) : "";
            _list.Set(i, $"{name}  {r.Branch}", $"{mark}{when}{prs}", valueColor: color);
        }
        _list.Trim(repos.Count);
    }
}

/// <summary>Synced lyrics for what's playing, karaoke style: 5 evenly spaced lines, responsive size controls, smooth transitions and manual offset nudges.</summary>
public sealed class LyricsModule : Module
{
    static readonly int[] SizeSteps = { 75, 90, 100, 115, 130, 150, 175 };

    readonly LyricsService _lyrics;
    readonly MediaService _media;
    readonly TextBlock _prev2, _prev, _current, _next, _next2, _sourceLabel, _posLabel, _sizeLabel;
    readonly ScrollViewer _plainScroll;
    readonly TextBlock _plain;
    readonly StackPanel _synced;
    readonly Grid _center;
    readonly TranslateTransform _syncedShift = new();
    readonly ScaleTransform _currentScale = new(1, 1);
    readonly System.Windows.Media.Effects.DropShadowEffect _currentGlow;
    readonly FrameworkElement _nudgeBar;
    readonly System.Windows.Threading.DispatcherTimer _tick;
    readonly System.Windows.Threading.DispatcherTimer _saveTimer;

    Lyrics? _activeLyrics;
    MediaInfo? _lastMedia;
    string? _lastTrackKey;
    int _lastLineIndex = -2;
    int _fontPercent;
    double _curFontSize = 32;
    TimeSpan _basePos;
    long _baseStamp;
    bool _isPlaying;

    public LyricsModule(ModuleConfig config, Collector collector) : base(config, "Lyrics")
    {
        _lyrics = collector.Service("lyrics", () => new LyricsService());
        _media = collector.Media;
        _fontPercent = Math.Clamp(config.OptInt("FontSize", 100), 75, 175);

        _sourceLabel = W.Text("", Theme.Small, Theme.Dim);
        _posLabel = W.Text("", 14, Theme.Text, mono: true);
        _posLabel.Opacity = 0.78;
        _posLabel.VerticalAlignment = VerticalAlignment.Center;
        _posLabel.Margin = new Thickness(8, 0, 8, 0);

        _currentGlow = new System.Windows.Media.Effects.DropShadowEffect
        {
            Color = Theme.AccentColor, BlurRadius = 18, ShadowDepth = 0, Opacity = 0.50,
        };
        _currentGlow.Freeze();

        _prev2 = Line(16, Theme.Dim, 0.28);
        _prev = Line(22, Theme.Text, 0.54);
        _prev.FontWeight = FontWeights.Medium;
        _current = Line(32, Theme.Text, 1.0);
        _current.FontFamily = Theme.Display;
        _current.FontWeight = FontWeights.Bold;
        _current.Effect = _currentGlow;
        _current.RenderTransformOrigin = new Point(0.5, 0.5);
        _current.RenderTransform = _currentScale;
        _next = Line(22, Theme.Text, 0.54);
        _next.FontWeight = FontWeights.Medium;
        _next2 = Line(16, Theme.Dim, 0.28);

        _synced = new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            RenderTransform = _syncedShift,
            Children = { _prev2, _prev, _current, _next, _next2 },
        };

        _plain = W.Text("", 22, Theme.Text);
        _plain.TextWrapping = TextWrapping.Wrap;
        _plain.TextTrimming = TextTrimming.None;
        _plain.TextAlignment = TextAlignment.Center;
        _plain.Margin = new Thickness(20, 12, 20, 12);
        _plainScroll = new ScrollViewer { Content = _plain, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, Visibility = Visibility.Collapsed };

        var fadeMask = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
        fadeMask.GradientStops.Add(new GradientStop(Colors.Transparent, 0.0));
        fadeMask.GradientStops.Add(new GradientStop(Colors.Black, 0.09));
        fadeMask.GradientStops.Add(new GradientStop(Colors.Black, 0.91));
        fadeMask.GradientStops.Add(new GradientStop(Colors.Transparent, 1.0));
        fadeMask.Freeze();

        _center = new Grid { ClipToBounds = true, OpacityMask = fadeMask };
        _center.Children.Add(_synced);
        _center.Children.Add(_plainScroll);
        _center.SizeChanged += (_, _) => ApplyTypography();

        var pillFill = Theme.Freeze(new SolidColorBrush(Theme.WithAlpha(Theme.TextColor, 0x12)));

        // Sync offset nudge controls (shown when synced lyrics are active).
        var nudge = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        nudge.Children.Add(NudgeBtn("−5s", TimeSpan.FromSeconds(-5), pillFill));
        nudge.Children.Add(NudgeBtn("−1s", TimeSpan.FromSeconds(-1), pillFill));
        nudge.Children.Add(_posLabel);
        nudge.Children.Add(NudgeBtn("+1s", TimeSpan.FromSeconds(1), pillFill));
        nudge.Children.Add(NudgeBtn("+5s", TimeSpan.FromSeconds(5), pillFill));
        _nudgeBar = nudge;
        _nudgeBar.Visibility = Visibility.Collapsed;

        // Font size controls (always visible on the right of the footer).
        _sizeLabel = W.Text($"{_fontPercent}%", 14, Theme.Text, weight: FontWeights.SemiBold, mono: true);
        _sizeLabel.HorizontalAlignment = HorizontalAlignment.Center;
        _sizeLabel.VerticalAlignment = VerticalAlignment.Center;
        var sizeReset = new Border
        {
            Child = _sizeLabel, MinWidth = 54, Height = 34, Padding = new Thickness(8, 0, 8, 0),
            Margin = new Thickness(3, 0, 3, 0), CornerRadius = new CornerRadius(9),
            Background = Brushes.Transparent, Cursor = System.Windows.Input.Cursors.Hand,
        };
        Tap.On(sizeReset, () => ChangeFontSize(100));

        var sizeGroup = new Border
        {
            Background = pillFill,
            CornerRadius = new CornerRadius(11),
            Padding = new Thickness(2),
            Child = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Children =
                {
                    SizeBtn("A−", () => StepFontSize(-1)),
                    sizeReset,
                    SizeBtn("A+", () => StepFontSize(1)),
                },
            },
        };

        var footer = new DockPanel { Margin = new Thickness(4, 10, 4, 2), LastChildFill = true };
        DockPanel.SetDock(sizeGroup, Dock.Right);
        footer.Children.Add(sizeGroup);
        footer.Children.Add(_nudgeBar);

        var body = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(footer, Dock.Bottom);
        body.Children.Add(footer);
        body.Children.Add(_center);

        _tick = new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(300),
        };
        _tick.Tick += (_, _) => RenderSynced();

        _saveTimer = new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(600),
        };
        _saveTimer.Tick += (_, _) => SaveFontSize();

        ApplyTypography();

        var tile = MakeTile(body, _sourceLabel, translucent: true);
        tile.IsVisibleChanged += (_, _) => SyncTimer();
        tile.Unloaded += (_, _) =>
        {
            _tick.Stop();
            _saveTimer.Stop();
        };
        View = tile;
    }

    Border SizeBtn(string label, Action onClick)
    {
        var t = W.Text(label, 14, Theme.Text, weight: FontWeights.SemiBold);
        t.HorizontalAlignment = HorizontalAlignment.Center;
        t.VerticalAlignment = VerticalAlignment.Center;
        var b = new Border
        {
            Child = t, MinWidth = 38, Height = 34, Padding = new Thickness(8, 0, 8, 0),
            CornerRadius = new CornerRadius(9), Background = Brushes.Transparent,
            Cursor = System.Windows.Input.Cursors.Hand,
        };
        return Tap.On(b, onClick);
    }

    Border NudgeBtn(string label, TimeSpan delta, Brush fill)
    {
        var t = W.Text(label, 13.5, Theme.Text, mono: true);
        t.Opacity = 0.85;
        t.HorizontalAlignment = HorizontalAlignment.Center;
        t.VerticalAlignment = VerticalAlignment.Center;
        var b = new Border
        {
            Child = t, Height = 34, Padding = new Thickness(11, 0, 11, 0), Margin = new Thickness(0, 0, 5, 0),
            CornerRadius = new CornerRadius(9), Background = fill, Cursor = System.Windows.Input.Cursors.Hand,
        };
        return Tap.On(b, () =>
        {
            _media.Nudge(delta);
            _basePos += delta;
            if (_basePos < TimeSpan.Zero) _basePos = TimeSpan.Zero;
            _baseStamp = System.Diagnostics.Stopwatch.GetTimestamp();
            RenderSynced();
        });
    }

    void StepFontSize(int direction)
    {
        int nearest = 0;
        int bestDiff = int.MaxValue;
        for (int i = 0; i < SizeSteps.Length; i++)
        {
            int diff = Math.Abs(SizeSteps[i] - _fontPercent);
            if (diff < bestDiff)
            {
                bestDiff = diff;
                nearest = i;
            }
        }
        int nextIdx = Math.Clamp(nearest + direction, 0, SizeSteps.Length - 1);
        ChangeFontSize(SizeSteps[nextIdx]);
    }

    void ChangeFontSize(int percent)
    {
        percent = Math.Clamp(percent, 75, 175);
        if (percent == _fontPercent)
            return;
        _fontPercent = percent;
        _sizeLabel.Text = $"{_fontPercent}%";
        ApplyTypography();
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    void SaveFontSize()
    {
        _saveTimer.Stop();
        int percent = _fontPercent;
        string? value = percent == 100 ? null : percent.ToString();
        string? title = Config.Title;
        AppConfig.Edit(c =>
        {
            var allLyrics = c.AllModules.Where(m => m.Type.Equals("lyrics", StringComparison.OrdinalIgnoreCase)).ToList();
            if (allLyrics.Count == 1)
            {
                allLyrics[0].SetOpt("FontSize", value);
                return;
            }
            foreach (var m in allLyrics)
            {
                if (string.Equals(m.Title, title, StringComparison.Ordinal))
                    m.SetOpt("FontSize", value);
            }
        });
    }

    void ApplyTypography()
    {
        double w = _center.ActualWidth > 0 ? _center.ActualWidth : 700;
        double h = _center.ActualHeight > 0 ? _center.ActualHeight : 520;
        double baseCur = Math.Clamp(Math.Min(w * 0.056, h * 0.078), 24, 46);
        double scale = _fontPercent / 100.0;
        _curFontSize = Math.Clamp(baseCur * scale, 18, 76);
        double adjSize = Math.Max(14, _curFontSize * 0.62);
        double farSize = Math.Max(12, _curFontSize * 0.48);

        if (_message)
        {
            _current.FontSize = Math.Clamp(baseCur * 0.68, 18, 30);
            _current.Margin = new Thickness(20, 12, 20, 12);
        }
        else
        {
            _current.FontSize = _curFontSize;
            _current.Margin = new Thickness(20, Math.Round(_curFontSize * 0.34), 20, Math.Round(_curFontSize * 0.34));
        }

        _prev.FontSize = _next.FontSize = adjSize;
        _prev.Margin = _next.Margin = new Thickness(24, Math.Round(adjSize * 0.28), 24, Math.Round(adjSize * 0.28));

        _prev2.FontSize = _next2.FontSize = farSize;
        _prev2.Margin = _next2.Margin = new Thickness(28, Math.Round(farSize * 0.24), 28, Math.Round(farSize * 0.24));

        _plain.FontSize = Math.Clamp(22 * scale, 14, 44);
    }

    void SyncTimer()
    {
        if (View.IsVisible && _isPlaying && _activeLyrics is { Synced.Count: > 0 })
            _tick.Start();
        else
            _tick.Stop();
    }

    static TextBlock Line(double size, Brush color, double opacity = 1.0)
    {
        var t = W.Text("", size, color);
        t.Opacity = opacity;
        t.TextWrapping = TextWrapping.Wrap;
        t.TextTrimming = TextTrimming.None;
        t.TextAlignment = TextAlignment.Center;
        t.HorizontalAlignment = HorizontalAlignment.Center;
        return t;
    }

    public override void Update(Snapshot s)
    {
        var m = s.Media;
        _lastMedia = m;
        if (m == null || string.IsNullOrEmpty(m.Title))
        {
            _activeLyrics = null;
            _lastTrackKey = null;
            _lastLineIndex = -2;
            _isPlaying = false;
            ResetMotion();
            _nudgeBar.Visibility = Visibility.Collapsed;
            Show("", "", L.T("Play some music"), "", "", null, message: true);
            _sourceLabel.Text = "";
            SyncTimer();
            return;
        }
        string trackKey = m.Artist + "|" + m.Title;
        if (trackKey != _lastTrackKey)
        {
            _lastTrackKey = trackKey;
            _lastLineIndex = -2;
            ResetMotion();
        }
        _isPlaying = m.IsPlaying;
        _basePos = m.Position ?? TimeSpan.Zero;
        _baseStamp = System.Diagnostics.Stopwatch.GetTimestamp();

        var lyrics = _lyrics.Get(m.Artist, m.Title, m.Duration, out bool loading);
        _activeLyrics = lyrics;
        if (lyrics?.Duration is TimeSpan ld && ld > TimeSpan.Zero)
            _media.SetKnownDuration(m.Title, m.Artist, ld);

        _sourceLabel.Text = lyrics?.Source is { Length: > 0 } src ? L.T(src) : "";
        if (lyrics == null)
        {
            _nudgeBar.Visibility = Visibility.Collapsed;
            Show("", "", loading ? L.T("Looking for lyrics…") : L.T("No lyrics found"), "", "", null, message: true);
            SyncTimer();
            return;
        }
        if (lyrics.Synced.Count == 0)
        {
            _nudgeBar.Visibility = Visibility.Collapsed;
            Show("", "", "", "", "", lyrics.Plain);
            SyncTimer();
            return;
        }

        _nudgeBar.Visibility = Visibility.Visible;
        RenderSynced();
        SyncTimer();
    }

    void RenderSynced()
    {
        var lyrics = _activeLyrics;
        if (lyrics == null || lyrics.Synced.Count == 0)
            return;
        var pos = _basePos;
        if (_isPlaying && _baseStamp != 0)
            pos += System.Diagnostics.Stopwatch.GetElapsedTime(_baseStamp);
        if (pos < TimeSpan.Zero) pos = TimeSpan.Zero;

        var total = _lastMedia?.Duration ?? lyrics.Duration;
        _posLabel.Text = total is TimeSpan d && d > TimeSpan.Zero
            ? $"{pos:m\\:ss} / {d:m\\:ss}"
            : $"{pos:m\\:ss}";

        int i = -1;
        for (int k = 0; k < lyrics.Synced.Count && lyrics.Synced[k].Time <= pos; k++)
            i = k;
        int prevIndex = _lastLineIndex;
        _lastLineIndex = i;
        string Text(int k) => k >= 0 && k < lyrics.Synced.Count ? (lyrics.Synced[k].Text.Length == 0 ? "♪" : lyrics.Synced[k].Text) : "";
        Show(Text(i - 2), Text(i - 1), i < 0 ? "♪" : Text(i), Text(i + 1), Text(i + 2), null);
        if (prevIndex != -2 && prevIndex != i && Theme.Animate && View.IsVisible)
            AnimateLineChange(direction: i > prevIndex ? 1 : -1);
    }

    void ResetMotion()
    {
        _syncedShift.BeginAnimation(TranslateTransform.YProperty, null);
        _syncedShift.Y = 0;
        _current.BeginAnimation(UIElement.OpacityProperty, null);
        _current.Opacity = 1;
        _currentScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        _currentScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
        _currentScale.ScaleX = _currentScale.ScaleY = 1;
    }

    void AnimateLineChange(int direction)
    {
        var ease = new System.Windows.Media.Animation.CubicEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut };
        var dur = TimeSpan.FromMilliseconds(280);
        double offset = Math.Clamp(_curFontSize * 0.72, 22, 52);
        var slide = new System.Windows.Media.Animation.DoubleAnimation(direction * offset, 0, dur) { EasingFunction = ease };
        var fade = new System.Windows.Media.Animation.DoubleAnimation(0.32, 1.0, dur) { EasingFunction = ease };
        var zoom = new System.Windows.Media.Animation.DoubleAnimation(0.93, 1.0, dur) { EasingFunction = ease };
        _syncedShift.BeginAnimation(TranslateTransform.YProperty, slide);
        _current.BeginAnimation(UIElement.OpacityProperty, fade);
        _currentScale.BeginAnimation(ScaleTransform.ScaleXProperty, zoom);
        _currentScale.BeginAnimation(ScaleTransform.ScaleYProperty, zoom);
    }

    protected override void OnDispose()
    {
        _tick.Stop();
        _saveTimer.Stop();
    }

    bool _message;

    void Show(string prev2, string prev, string current, string next, string next2, string? plain, bool message = false)
    {
        if (message != _message)
        {
            _message = message;
            _current.Foreground = message ? Theme.Dim : Theme.Text;
            _current.FontFamily = message ? Theme.Font : Theme.Display;
            _current.FontWeight = message ? FontWeights.Normal : FontWeights.Bold;
            _current.Effect = message ? null : _currentGlow;
            ApplyTypography();
        }
        _synced.Visibility = plain == null ? Visibility.Visible : Visibility.Collapsed;
        _plainScroll.Visibility = plain == null ? Visibility.Collapsed : Visibility.Visible;
        if (plain != null)
        {
            if (_plain.Text != plain)
                _plain.Text = plain;
            return;
        }
        if (_prev2.Text != prev2) _prev2.Text = prev2;
        if (_prev.Text != prev) _prev.Text = prev;
        if (_current.Text != current) _current.Text = current;
        if (_next.Text != next) _next.Text = next;
        if (_next2.Text != next2) _next2.Text = next2;
    }
}
