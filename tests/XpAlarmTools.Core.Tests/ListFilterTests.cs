using XpAlarmTools.Core;

namespace XpAlarmTools.Core.Tests;

public class ListFilterTests
{
    [Fact]
    public void A_new_filter_adds_nothing()
    {
        var filter = new ListFilter();
        Assert.True(filter.IsEmpty);
        Assert.Empty(filter.Terms(false, Array.Empty<string>()));
        Assert.Empty(filter.Terms(true, Array.Empty<string>()));
    }

    [Fact]
    public void Unticked_states_and_priorities_become_not_equals_with_int_levels()
    {
        var filter = new ListFilter();
        filter.States.Remove(11);
        filter.Priorities.Remove(3);
        var terms = filter.Terms(false, Array.Empty<string>());
        Assert.Contains(new FilterTerm("State", "NotEquals", 11), terms);
        Assert.Contains(new FilterTerm("Priority", "NotEquals", 3), terms);
        Assert.All(terms, t => Assert.IsType<int>(t.Value));
        Assert.False(filter.IsEmpty);
    }

    [Fact]
    public void Events_never_get_state_or_priority()
    {
        var filter = new ListFilter();
        filter.States.Clear();
        filter.Priorities.Clear();
        Assert.Empty(filter.Terms(true, Array.Empty<string>()));
    }

    [Fact]
    public void Hidden_messages_become_not_equals_once_each()
    {
        var terms = new ListFilter().Terms(true, new[] { "Database Deleting Recordings Before Set Retention Size", " database deleting recordings before set retention size ", " " });
        var only = Assert.Single(terms);
        Assert.Equal(new FilterTerm("Message", "NotEquals", "Database Deleting Recordings Before Set Retention Size"), only);
    }

    [Fact]
    public void Clear_puts_everything_back()
    {
        var filter = new ListFilter();
        filter.States.Clear();
        filter.Priorities.Remove(2);
        Assert.False(filter.IsEmpty);
        filter.Clear();
        Assert.True(filter.IsEmpty);
    }

    [Theory]
    [InlineData(new[] { 1, 4, 9, 11 }, "All")]
    [InlineData(new int[0], "None")]
    [InlineData(new[] { 4, 1 }, "New, In Progress")]
    public void Summary_reads_naturally(int[] chosen, string expected) =>
        Assert.Equal(expected, ListFilter.Summary(FilterChoice.States, new HashSet<int>(chosen)));

    [Fact]
    public void Terms_judge_rows_like_xprotect()
    {
        var hide = new FilterTerm("Message", "NotEquals", "Database Deleting Recordings Before Set Retention Size");
        Assert.False(hide.Allows(_ => "database deleting recordings before set retention size"));
        Assert.True(hide.Allows(_ => "Point Faulted (Intrusion)"));
        Assert.True(hide.Allows(_ => null));

        var notClosed = new FilterTerm("State", "NotEquals", 11);
        Assert.False(notClosed.Allows(_ => 11));
        Assert.True(notClosed.Allows(_ => 1));
        Assert.False(notClosed.Allows(_ => "11"));

        var contains = new FilterTerm("SourceName", "Contains", "garage");
        Assert.True(contains.Allows(_ => "Point 11 · Garage to House Door"));
        Assert.False(contains.Allows(_ => null));
    }

    private const string Deleting = "Database Deleting Recordings Before Set Retention Size";

    [Fact]
    public void Leftovers_saved_by_earlier_builds_are_found_in_both_forms()
    {
        // As XProtect saved an events page: its read-back "contains", then the bar's "is not" again.
        var saved = new[]
        {
            new FilterTerm("Message", "Contains", Deleting),
            new FilterTerm("Message", "NotEquals", Deleting),
        };
        Assert.Equal(new[] { 0, 1 }, LeftoverConditions.Find(saved, Array.Empty<string>()));
    }

    [Fact]
    public void A_page_asking_only_for_a_hidden_message_is_a_leftover()
    {
        var onScreen = new[] { new FilterTerm("Message", "Equals", " database deleting recordings before set retention size ") };
        Assert.Equal(new[] { 0 }, LeftoverConditions.Find(onScreen, new[] { Deleting }));
        Assert.Empty(LeftoverConditions.Find(onScreen, new[] { "Door Forced Open" }));
    }

    [Fact]
    public void XProtects_own_conditions_stay()
    {
        var own = new[]
        {
            new FilterTerm("State", "Equals", 1),
            new FilterTerm("State", "NotEquals", 11),
            new FilterTerm("Priority", "Equals", 2),
            new FilterTerm("Message", "Contains", "Motion"),
        };
        Assert.Empty(LeftoverConditions.Find(own, new[] { Deleting }));
    }

    [Fact]
    public void Bar_states_and_priorities_and_their_read_back_go()
    {
        var saved = new[]
        {
            new FilterTerm("State", "NotEquals", 4),
            new FilterTerm("Priority", "Equals", 3),
            new FilterTerm("Priority", "NotEquals", 3),
            new FilterTerm("State", "NotEquals", 11),
        };
        Assert.Equal(new[] { 0, 1, 2 }, LeftoverConditions.Find(saved, Array.Empty<string>()));
    }

    [Fact]
    public void Escaped_brackets_still_match_a_hidden_message() =>
        Assert.Single(LeftoverConditions.Find(new[] { new FilterTerm("Message", "Contains", "Point [[]1] Fault") }, new[] { "Point [1] Fault" }));

    [Fact]
    public void Hidden_messages_round_trip_in_settings()
    {
        var options = ToolOptions.Default.With(hidden: new[] { "Database Deleting Recordings Before Set Retention Size", "A\\B" });
        var back = ToolOptions.Parse(options.ToText());
        Assert.Equal(options.Hidden, back.Hidden);
    }

    [Fact]
    public void Profile_options_become_choices_in_order()
    {
        var choices = RetentionChoice.FromProfile(new[] { "Days;1", "Weeks;1", "Month;1", "Years;1", "Indefinite;-1", "UserDefined;-1", "Years;2", "Years;5", "Years;2", "Bogus;3" });
        Assert.Equal(new[] { "1 Day", "1 Week", "1 Month", "1 Year", "2 Years", "5 Years", "Indefinitely", "Until a Date" }, choices.Select(c => c.Label));
        Assert.Equal("Months", choices[2].Type);
        Assert.Equal(3, choices[2].TypeNumber);
        Assert.Equal(5, choices.Single(c => c.Label == "5 Years").Units);
    }

    [Fact]
    public void Unreadable_profile_gives_nothing() => Assert.Empty(RetentionChoice.FromProfile(new[] { "", "Hours;2", "Days;0" }));
}
