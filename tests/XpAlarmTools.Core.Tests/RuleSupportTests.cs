using XpAlarmTools.Core;

namespace XpAlarmTools.Core.Tests;

public class RuleSupportTests
{
    private static readonly DateTime T0 = new(2026, 11, 20, 22, 32, 10, DateTimeKind.Utc);

    [Fact]
    public void Clip_messages_round_trip()
    {
        var clips = new[] { new Clip(Guid.NewGuid(), T0, T0.AddSeconds(90)), new Clip(Guid.NewGuid(), T0.AddSeconds(-30), T0.AddMinutes(1)) };
        string text = ClipMessage.Write("Point Alarm\n· Point 14", clips);
        Assert.True(ClipMessage.TryRead(text, out string title, out IReadOnlyList<Clip> back));
        Assert.Equal("Point Alarm · Point 14", title);
        Assert.Equal(clips.Select(c => (c.Camera, c.From, c.To)), back.Select(c => (c.Camera, c.From, c.To)));
        Assert.All(back, c => Assert.Equal(DateTimeKind.Utc, c.From.Kind));
    }

    [Fact]
    public void Clip_messages_refuse_other_text_and_skip_bad_lines()
    {
        Assert.False(ClipMessage.TryRead("hello", out _, out _));
        Assert.False(ClipMessage.TryRead(null, out _, out _));
        Assert.True(ClipMessage.TryRead("v1\nTitle\nnot-a-guid|1|2\n" + Guid.NewGuid() + "|5|3\n", out string title, out IReadOnlyList<Clip> clips));
        Assert.Equal("Title", title);
        Assert.Empty(clips);
    }

    [Fact]
    public void The_throttle_allows_so_many_per_window_per_action()
    {
        var throttle = new RuleThrottle(2, TimeSpan.FromMinutes(1));
        Assert.True(throttle.Allow("lock", T0));
        Assert.True(throttle.Allow("lock", T0.AddSeconds(1)));
        Assert.False(throttle.Allow("lock", T0.AddSeconds(2)));
        Assert.True(throttle.Allow("incident", T0.AddSeconds(2)));
        Assert.True(throttle.Allow("lock", T0.AddSeconds(61)));
    }

    [Fact]
    public void Rule_headers_name_the_event_and_fit()
    {
        Assert.Equal("Point Alarm · Point 14 · Back Door", RuleText.Header(" Point Alarm ", "Point 14 · Back Door"));
        Assert.Equal("Event", RuleText.Header("", ""));
        Assert.Equal(EvidenceLockPlan.MaxHeaderLength, RuleText.Header(new string('x', 300), "y").Length);
    }

    [Theory]
    [InlineData("1 Week", "1 Week")]
    [InlineData("indefinitely", "Indefinitely")]
    [InlineData("5 Years", "5 Years")]
    [InlineData("Until a Date", "1 Month")]
    [InlineData("", "1 Month")]
    [InlineData("soon", "1 Month")]
    public void Rule_locks_keep_what_settings_name(string label, string expected) => Assert.Equal(expected, RuleText.Keep(label).Label);

    [Fact]
    public void Rule_settings_round_trip_and_default()
    {
        Assert.Equal("1 Month", ToolOptions.Default.RuleLockKeep);
        Assert.Equal(string.Empty, ToolOptions.Default.RuleIncidentType);
        var options = ToolOptions.Default.With(ruleLockKeep: "1 Week", ruleIncidentType: "Intrusion");
        var back = ToolOptions.Parse(options.ToText());
        Assert.Equal("1 Week", back.RuleLockKeep);
        Assert.Equal("Intrusion", back.RuleIncidentType);
    }
}
