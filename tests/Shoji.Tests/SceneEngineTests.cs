using System;
using System.Linq;
using Shoji.Core;
using Shoji.Sensors;
using Xunit;

namespace Shoji.Tests;

public sealed class SceneEngineTests
{
    static Snapshot MakeSnapshot(bool isFullscreen, bool isPlaying, string processName = "chrome") => new()
    {
        Time = new DateTime(2026, 12, 30, 23, 0, 0),
        Foreground = new ForegroundInfo(123, processName, null, "", isFullscreen),
        Media = new MediaInfo("心安之地", "许嵩", "网易云音乐", isPlaying, TimeSpan.FromSeconds(30), TimeSpan.FromMinutes(4), null),
    };

    [Fact]
    public void MediaPlaying_matches_in_background_and_stops_when_paused()
    {
        var scene = new SceneConfig { Name = "正在听歌", MediaPlaying = true, Page = "歌词" };

        Assert.True(SceneEngine.Matches(scene, MakeSnapshot(isFullscreen: false, isPlaying: true, processName: "code")));
        Assert.False(SceneEngine.Matches(scene, MakeSnapshot(isFullscreen: false, isPlaying: false, processName: "cloudmusic")));
    }

    [Fact]
    public void Default_scenes_prioritize_gaming_over_music()
    {
        var scenes = AppConfig.DefaultScenes();
        var gamingAndMusic = MakeSnapshot(isFullscreen: true, isPlaying: true, processName: "eldenring");
        var onlyMusic = MakeSnapshot(isFullscreen: false, isPlaying: true, processName: "chrome");

        Assert.Equal("游戏监控", scenes.First(sc => sc.Enabled && SceneEngine.Matches(sc, gamingAndMusic)).Name);
        Assert.Equal("正在听歌", scenes.First(sc => sc.Enabled && SceneEngine.Matches(sc, onlyMusic)).Name);
    }
}
