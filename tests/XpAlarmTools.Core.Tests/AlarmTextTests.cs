using XpAlarmTools.Core;

namespace XpAlarmTools.Core.Tests;

public class AlarmTextTests
{
    [Theory]
    [InlineData("Door Forced Open (Access Control Events)", "Door Forced Open")]
    [InlineData("Door Forced Open (access control events)", "Door Forced Open")]
    [InlineData("Front Door (Access Control Events) - Main Building", "Front Door - Main Building")]
    [InlineData("Access Granted  (Access Control Events)  ", "Access Granted")]
    [InlineData("Point Alarm · Point 14 (Back Door)", "Point Alarm · Point 14 (Back Door)")]
    [InlineData("Motion Detected", "Motion Detected")]
    [InlineData("", "")]
    public void The_phrase_is_left_out_and_nothing_else_changes(string text, string shown) =>
        Assert.Equal(shown, AlarmText.Clean(text));

    [Fact]
    public void Text_that_is_only_the_phrase_stays_as_it_is()
    {
        Assert.Equal("(Access Control Events)", AlarmText.Clean("(Access Control Events)"));
        Assert.Equal(string.Empty, AlarmText.Clean(null));
    }
}
