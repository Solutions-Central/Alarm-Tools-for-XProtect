using System.Globalization;
using XpAlarmTools.Core;

namespace XpAlarmTools.Core.Tests;

public class IncidentPlanTests
{
    private static readonly DateTime T0 = new(2026, 11, 20, 22, 32, 10, DateTimeKind.Utc);
    private static readonly Guid BackDoor = Guid.NewGuid();
    private static readonly Guid Driveway = Guid.NewGuid();
    private static readonly Guid SideYard = Guid.NewGuid();

    [Theory]
    [InlineData("30", 30)]
    [InlineData("30 s", 30)]
    [InlineData("45sec", 45)]
    [InlineData("1 min", 60)]
    [InlineData("2m", 120)]
    [InlineData("1 min 30 s", 90)]
    [InlineData("1:30", 90)]
    [InlineData(" 0 ", 0)]
    public void Durations_read_as_typed(string text, int seconds)
    {
        Assert.True(DurationText.TryParse(text, out int read));
        Assert.Equal(seconds, read);
    }

    [Theory]
    [InlineData("")]
    [InlineData("soon")]
    [InlineData("1 hour")]
    [InlineData("61 min")]
    [InlineData("1:75")]
    [InlineData("-5")]
    public void Unreadable_durations_are_refused(string text) => Assert.False(DurationText.TryParse(text, out _));

    [Fact]
    public void Durations_written_read_back() => Assert.All(new[] { 0, 30, 60, 90, 3600 }, s =>
    {
        Assert.True(DurationText.TryParse(DurationText.Of(s), out int read));
        Assert.Equal(s, read);
    });

    [Fact]
    public void Removed_cameras_go_and_added_ones_cover_the_whole_selection()
    {
        var sources = new[]
        {
            new ClipSource(T0, new[] { BackDoor }),
            new ClipSource(T0.AddSeconds(52), new[] { Driveway, BackDoor }),
        };
        var clips = IncidentPlan.Clips(sources, ExportWindow.Default, new[] { Driveway }, new[] { SideYard, BackDoor });

        Assert.Equal(new[] { BackDoor, SideYard }, clips.Select(c => c.Camera));
        Assert.Equal(T0.AddSeconds(-30), clips[0].From);              // both back door stretches overlap: one clip
        Assert.Equal(T0.AddSeconds(52 + 60), clips[0].To);
        Assert.Equal((T0.AddSeconds(-30), T0.AddSeconds(112)), (clips[1].From, clips[1].To));
    }

    [Fact]
    public void Span_follows_the_clips_or_the_alarms()
    {
        var clips = new[] { new Clip(BackDoor, T0, T0.AddMinutes(1)), new Clip(Driveway, T0.AddSeconds(-10), T0.AddSeconds(20)) };
        Assert.Equal((T0.AddSeconds(-10), T0.AddMinutes(1)), IncidentPlan.Span(clips, new[] { T0 }, ExportWindow.Default));
        Assert.Equal((T0.AddSeconds(-30), T0.AddSeconds(60)), IncidentPlan.Span(Array.Empty<Clip>(), new[] { T0 }, ExportWindow.Default));
    }

    [Fact]
    public void The_find_box_matches_number_type_status_or_text()
    {
        var choice = new IncidentChoice(1042, "Intrusion", "In Progress", null, "Back door forced open\nPolice called", 4);
        Assert.True(choice.Matches(""));
        Assert.True(choice.Matches("#104"));
        Assert.True(choice.Matches("intru"));
        Assert.True(choice.Matches("progress"));
        Assert.True(choice.Matches("POLICE"));
        Assert.False(choice.Matches("garage"));
        Assert.Equal("Back door forced open", choice.FirstLine);
    }

    [Fact]
    public void Start_times_read_naturally()
    {
        var culture = CultureInfo.GetCultureInfo("en-US");
        var now = new DateTime(2026, 11, 20, 17, 0, 0);
        Assert.Equal("Today 4:20 PM", IncidentChoice.When(new DateTime(2026, 11, 20, 16, 20, 0), now, culture));
        Assert.Equal("Yesterday 11:48 PM", IncidentChoice.When(new DateTime(2026, 11, 19, 23, 48, 0), now, culture));
        Assert.Equal("Nov 18 9:12 AM", IncidentChoice.When(new DateTime(2026, 11, 18, 9, 12, 0), now, culture));
        Assert.Equal("Dec 30, 2025 2:30 AM", IncidentChoice.When(new DateTime(2025, 12, 30, 2, 30, 0), now, culture));
        Assert.Equal(string.Empty, IncidentChoice.When(null, now, culture));
    }
}
