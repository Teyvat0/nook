using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Shoji.Core;
using Shoji.Sensors;
using Xunit;

namespace Shoji.Tests;

public sealed class LyricsAndMediaTests
{
    [Fact]
    public void Lyrics_record_preserves_source_and_duration()
    {
        var lines = new[] { new LyricLine(TimeSpan.FromSeconds(12), "第一句歌词") };
        var lyrics = new Lyrics("许嵩|心安之地", lines, null, TimeSpan.FromMinutes(4), "NetEase Cloud Music");

        Assert.Equal("NetEase Cloud Music", lyrics.Source);
        Assert.Equal(TimeSpan.FromMinutes(4), lyrics.Duration);
        Assert.Single(lyrics.Synced);
    }

    [Fact]
    public void MediaService_accepts_known_duration_and_nudge_safely()
    {
        var media = new MediaService();
        media.SetKnownDuration("心安之地", "许嵩", TimeSpan.FromSeconds(240));
        media.SetKnownDuration("", "许嵩", TimeSpan.FromSeconds(240));
        media.SetKnownDuration("心安之地", "许嵩", TimeSpan.Zero);
        media.Nudge(TimeSpan.FromSeconds(5));
        media.Nudge(TimeSpan.FromSeconds(-2));
        media.ResetPosition();
    }

    [Fact]
    public void ModuleCatalog_lyrics_exposes_font_size_choices()
    {
        var info = ModuleCatalog.Find("lyrics");
        Assert.NotNull(info);
        var opt = info!.OptionList.FirstOrDefault(o => o.Key == "FontSize");
        Assert.NotNull(opt);
        Assert.NotNull(opt!.Choices);
        Assert.Contains(opt.Choices!, c => c.Value == "100");
        Assert.Contains(opt.Choices!, c => c.Value == "150");
    }

    [Fact]
    public void ZhCn_language_file_is_valid_and_contains_lyrics_keys()
    {
        string? dir = AppContext.BaseDirectory;
        string? path = null;
        while (dir != null)
        {
            string candidate = Path.Combine(dir, "src", "Shoji", "Lang", "zh-cn.json");
            if (File.Exists(candidate))
            {
                path = candidate;
                break;
            }
            dir = Directory.GetParent(dir)?.FullName;
        }
        Assert.NotNull(path);

        var dict = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(path!));
        Assert.NotNull(dict);
        Assert.True(dict!.ContainsKey("Lyrics size"));
        Assert.True(dict.ContainsKey("NetEase Cloud Music"));
        Assert.True(dict.ContainsKey("LRCLIB"));
        Assert.True(dict.ContainsKey("Extra large (150%)"));
        Assert.True(dict.ContainsKey("Huge (175%)"));
    }
}
