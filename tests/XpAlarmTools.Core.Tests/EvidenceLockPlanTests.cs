using XpAlarmTools.Core;

namespace XpAlarmTools.Core.Tests;

public class EvidenceLockPlanTests
{
    private static readonly DateTime Now = new(2026, 11, 20, 15, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Interval_covers_every_alarm_with_the_window_around_it()
    {
        var times = new[] { Now.AddMinutes(-10), Now.AddMinutes(-30), Now.AddMinutes(-20) };
        var (from, to) = EvidenceLockPlan.Interval(times, ExportWindow.Default);
        Assert.Equal(Now.AddMinutes(-30).AddSeconds(-30), from);
        Assert.Equal(Now.AddMinutes(-10).AddSeconds(60), to);
    }

    [Fact]
    public void Interval_needs_a_time() =>
        Assert.Throws<ArgumentException>(() => EvidenceLockPlan.Interval(Array.Empty<DateTime>(), ExportWindow.Default));

    [Theory]
    [InlineData(new[] { "Door Forced Open" }, false, "Door Forced Open")]
    [InlineData(new string[0], false, "Alarm")]
    [InlineData(new[] { "DefocusStart", "DefocusStart", "DefocusStart" }, false, "3 Alarms: DefocusStart")]
    [InlineData(new[] { "A", "B" }, true, "2 Events: A and B")]
    [InlineData(new[] { "A", "B", "C", "D" }, false, "4 Alarms: A, B and 2 More")]
    [InlineData(new[] { " ", "" }, false, "2 Alarms")]
    public void Header_reads_naturally(string[] names, bool events, string expected) =>
        Assert.Equal(expected, EvidenceLockPlan.Header(names, events));

    [Fact]
    public void Header_is_cut_to_the_limit()
    {
        string header = EvidenceLockPlan.Header(new[] { new string('x', 300) }, false);
        Assert.Equal(EvidenceLockPlan.MaxHeaderLength, header.Length);
        Assert.EndsWith("…", header);
    }

    [Fact]
    public void A_complete_lock_has_no_problems()
    {
        Assert.Empty(EvidenceLockPlan.Problems("Header", Now.AddMinutes(-1), Now, 2, RetentionChoice.Default, null, Now));
    }

    [Fact]
    public void Problems_are_named()
    {
        var problems = EvidenceLockPlan.Problems(" ", Now, Now, 0, null, null, Now);
        Assert.Equal(4, problems.Count);
        Assert.Contains("Give the evidence lock a header.", problems);
        Assert.Contains("The end must be after the start.", problems);
        Assert.Contains("Choose at least one camera.", problems);
    }

    [Fact]
    public void Until_a_date_needs_a_future_date()
    {
        var until = RetentionChoice.All.Single(c => c.IsUntilDate);
        Assert.Single(EvidenceLockPlan.Problems("H", Now.AddMinutes(-1), Now, 1, until, null, Now));
        Assert.Single(EvidenceLockPlan.Problems("H", Now.AddMinutes(-1), Now, 1, until, Now.AddDays(-1), Now));
        Assert.Empty(EvidenceLockPlan.Problems("H", Now.AddMinutes(-1), Now, 1, until, Now.AddDays(3), Now));
    }

    [Theory]
    [InlineData("1 Day", 1)]
    [InlineData("2 Weeks", 14)]
    public void Day_and_week_choices_expire_by_days(string label, int days)
    {
        var choice = RetentionChoice.All.Single(c => c.Label == label);
        Assert.Equal(Now.AddDays(days), choice.ExpiresUtc(Now, null));
    }

    [Fact]
    public void Month_year_indefinite_and_date_choices_expire_as_named()
    {
        Assert.Equal(Now.AddMonths(3), RetentionChoice.All.Single(c => c.Label == "3 Months").ExpiresUtc(Now, null));
        Assert.Equal(Now.AddYears(1), RetentionChoice.All.Single(c => c.Label == "1 Year").ExpiresUtc(Now, null));
        var forever = RetentionChoice.All.Single(c => c.IsIndefinite);
        Assert.Equal(-1, forever.Units);
        Assert.Equal(RetentionChoice.IndefiniteExpiry, forever.ExpiresUtc(Now, null));
        Assert.Equal(Now.AddDays(9), RetentionChoice.All.Single(c => c.IsUntilDate).ExpiresUtc(Now, Now.AddDays(9)));
    }

    [Theory]
    [InlineData("1 Month", 0, "\"Months\"")]
    [InlineData("1 Month", 1, "\"months\"")]
    [InlineData("1 Month", 2, "3")]
    [InlineData("Until a Date", 1, "\"userDefined\"")]
    [InlineData("Until a Date", 2, "5")]
    [InlineData("Indefinitely", 2, "6")]
    [InlineData("1 Day", 2, "1")]
    [InlineData("2 Weeks", 0, "\"Weeks\"")]
    public void Type_is_written_in_each_xprotect_form(string label, int style, string json) =>
        Assert.Equal(json, RetentionChoice.All.Single(c => c.Label == label).TypeJson(style));

    [Fact]
    public void Types_are_the_ones_xprotect_documents()
    {
        var allowed = new[] { "Days", "Weeks", "Months", "Years", "Indefinite", "UserDefined" };
        Assert.All(RetentionChoice.All, c => Assert.Contains(c.Type, allowed));
        Assert.Equal("1 Month", RetentionChoice.Default.Label);
    }
}
