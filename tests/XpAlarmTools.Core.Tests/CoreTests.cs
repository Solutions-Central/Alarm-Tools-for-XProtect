using XpAlarmTools.Core;

namespace XpAlarmTools.Core.Tests;

public class ExportWindowTests
{
    [Fact]
    public void Default_is_30_seconds_before_and_1_minute_after()
    {
        Assert.Equal(30, ExportWindow.Default.BeforeSeconds);
        Assert.Equal(60, ExportWindow.Default.AfterSeconds);
        Assert.Equal("30 s Before to 1 min After", ExportWindow.Default.Describe());
    }

    [Fact]
    public void Text_round_trips()
    {
        var window = new ExportWindow(90, 15);
        Assert.Equal(window, ExportWindow.Parse(window.ToText()));
    }

    [Theory]
    [InlineData(null, 30, 60)]
    [InlineData("", 30, 60)]
    [InlineData("before=10", 10, 60)]
    [InlineData("after=5\r\nbefore=0", 0, 5)]
    [InlineData("before=abc\nafter=-4", 30, 60)]
    [InlineData("before=99999\nafter=3600", 30, 3600)]
    [InlineData(" Before = 45 \n junk \n=7", 45, 60)]
    public void Parse_falls_back_per_value(string? text, int before, int after)
    {
        var window = ExportWindow.Parse(text);
        Assert.Equal(before, window.BeforeSeconds);
        Assert.Equal(after, window.AfterSeconds);
    }

    [Fact]
    public void Constructor_clamps()
    {
        var window = new ExportWindow(-5, 100000);
        Assert.Equal(0, window.BeforeSeconds);
        Assert.Equal(ExportWindow.MaxSeconds, window.AfterSeconds);
    }

    [Fact]
    public void Zero_zero_still_gives_one_second()
    {
        var at = new DateTime(2026, 11, 20, 10, 0, 0, DateTimeKind.Utc);
        var window = new ExportWindow(0, 0);
        Assert.Equal(at, window.From(at));
        Assert.Equal(at.AddSeconds(1), window.To(at));
    }

    [Theory]
    [InlineData(0, "0 s")]
    [InlineData(45, "45 s")]
    [InlineData(60, "1 min")]
    [InlineData(90, "1 min 30 s")]
    [InlineData(3600, "60 min")]
    public void Durations_read_naturally(int seconds, string text) => Assert.Equal(text, DurationText.Of(seconds));
}

public class ClipPlannerTests
{
    private static readonly Guid CamA = new("aaaaaaaa-0000-0000-0000-000000000001");
    private static readonly Guid CamB = new("bbbbbbbb-0000-0000-0000-000000000002");
    private static readonly DateTime T0 = new(2026, 11, 20, 10, 42, 18, DateTimeKind.Utc);

    [Fact]
    public void One_alarm_two_cameras_gives_two_lines()
    {
        var clips = ClipPlanner.Plan(new[] { new ClipSource(T0, new[] { CamA, CamB }) }, ExportWindow.Default);
        Assert.Equal(2, clips.Count);
        Assert.Equal(CamA, clips[0].Camera);
        Assert.Equal(T0.AddSeconds(-30), clips[0].From);
        Assert.Equal(T0.AddSeconds(60), clips[0].To);
        Assert.Equal(CamB, clips[1].Camera);
    }

    [Fact]
    public void Overlapping_alarms_on_one_camera_merge()
    {
        var clips = ClipPlanner.Plan(new[]
        {
            new ClipSource(T0.AddSeconds(40), new[] { CamA }),
            new ClipSource(T0, new[] { CamA }),
        }, ExportWindow.Default);
        var only = Assert.Single(clips);
        Assert.Equal(T0.AddSeconds(-30), only.From);
        Assert.Equal(T0.AddSeconds(100), only.To);
    }

    [Fact]
    public void Touching_stretches_merge_but_gaps_do_not()
    {
        var window = new ExportWindow(0, 10);
        var clips = ClipPlanner.Plan(new[]
        {
            new ClipSource(T0, new[] { CamA }),
            new ClipSource(T0.AddSeconds(10), new[] { CamA }),
            new ClipSource(T0.AddSeconds(25), new[] { CamA }),
        }, window);
        Assert.Equal(2, clips.Count);
        Assert.Equal(T0, clips[0].From);
        Assert.Equal(T0.AddSeconds(20), clips[0].To);
        Assert.Equal(T0.AddSeconds(25), clips[1].From);
    }

    [Fact]
    public void Contained_stretch_does_not_shorten_the_clip()
    {
        var clips = ClipPlanner.Plan(new[]
        {
            new ClipSource(T0, new[] { CamA }),
            new ClipSource(T0.AddSeconds(1), new[] { CamA }),
        }, new ExportWindow(60, 60));
        var only = Assert.Single(clips);
        Assert.Equal(T0.AddSeconds(61), only.To);
    }

    [Fact]
    public void No_cameras_gives_nothing()
    {
        Assert.Empty(ClipPlanner.Plan(new[] { new ClipSource(T0, new[] { Guid.Empty }) }, ExportWindow.Default));
        Assert.Empty(ClipPlanner.Plan(Array.Empty<ClipSource>(), ExportWindow.Default));
    }

    [Fact]
    public void Same_camera_twice_in_one_source_counts_once()
    {
        Assert.Single(ClipPlanner.Plan(new[] { new ClipSource(T0, new[] { CamA, CamA }) }, ExportWindow.Default));
    }
}
