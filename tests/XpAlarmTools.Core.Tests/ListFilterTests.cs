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

    // ---- Columns other plugins supply (Panel, Area) ----

    private static readonly string[] Titles = { "Panel", "Area" };

    private static IReadOnlyDictionary<string, string> Source(string panel, string area) =>
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["Panel"] = panel, ["Area"] = area };

    private static readonly IReadOnlyDictionary<string, string>[] Sources =
    {
        Source("North Building", "A10 - Loading Dock"),
        Source("North Building", "A2 - Lobby"),
        Source("North Building", "A1 - Offices"),
        Source("South Building", "A1 - Warehouse"),
        Source("South Building", ""),
    };

    [Fact]
    public void A_column_choice_filters_on_screen_only_and_clear_takes_it_away()
    {
        var filter = new ListFilter();
        filter.Chosen("Panel").Add("North Building");

        Assert.False(filter.IsEmpty);
        Assert.True(filter.HasColumnChoice);
        Assert.Empty(filter.Terms(false, Array.Empty<string>()));
        Assert.Empty(filter.Terms(true, Array.Empty<string>()));

        filter.Clear();
        Assert.True(filter.IsEmpty);
        Assert.False(filter.HasColumnChoice);
        Assert.Empty(filter.ColumnChoices());
    }

    [Fact]
    public void Rows_pass_when_every_chosen_column_has_one_of_its_values()
    {
        var filter = new ListFilter();
        filter.Chosen("Panel").Add("north building");
        filter.Chosen("Area").UnionWith(new[] { "A1 - Offices", "A2 - Lobby" });
        var choices = filter.ColumnChoices();

        Func<string, string?> Row(string panel, string area) => t => t == "Panel" ? panel : t == "Area" ? area : null;
        Assert.True(ListFilter.ColumnsAllow(choices, Row("North Building", "A2 - Lobby")));
        Assert.False(ListFilter.ColumnsAllow(choices, Row("North Building", "A10 - Loading Dock")));
        Assert.False(ListFilter.ColumnsAllow(choices, Row("South Building", "A1 - Offices")));

        // A row with no value there, such as a camera's event, does not pass.
        Assert.False(ListFilter.ColumnsAllow(choices, Row("", "")));

        // Nothing chosen passes every row, valueless ones too.
        Assert.True(ListFilter.ColumnsAllow(new ListFilter().ColumnChoices(), Row("", "")));
    }

    [Fact]
    public void The_copy_does_not_follow_later_changes()
    {
        var filter = new ListFilter();
        filter.Chosen("Panel").Add("North Building");
        var choices = filter.ColumnChoices();
        string key = filter.ColumnKey;

        filter.Chosen("Panel").Add("South Building");

        Assert.Single(choices[0].Value);
        Assert.NotEqual(key, filter.ColumnKey);
    }

    [Fact]
    public void Area_offers_only_the_chosen_panels_areas_in_natural_order()
    {
        var filter = new ListFilter();
        Assert.Equal(new[] { "North Building", "South Building" }, filter.ChoicesFor("Panel", Titles, Sources));
        Assert.Equal(new[] { "A1 - Offices", "A1 - Warehouse", "A2 - Lobby", "A10 - Loading Dock" }, filter.ChoicesFor("Area", Titles, Sources));

        filter.Chosen("Panel").Add("North Building");
        Assert.Equal(new[] { "A1 - Offices", "A2 - Lobby", "A10 - Loading Dock" }, filter.ChoicesFor("Area", Titles, Sources));

        // Panel is before Area, so an area choice does not narrow the panels.
        filter.Chosen("Area").Add("A2 - Lobby");
        Assert.Equal(new[] { "North Building", "South Building" }, filter.ChoicesFor("Panel", Titles, Sources));
    }

    [Fact]
    public void A_chosen_value_stays_offered_so_it_can_be_unticked()
    {
        var filter = new ListFilter();
        filter.Chosen("Area").Add("A1 - Warehouse");
        filter.Chosen("Panel").Add("North Building");

        Assert.Contains("A1 - Warehouse", filter.ChoicesFor("Area", Titles, Sources));
    }

    [Theory]
    [InlineData(new string[0], "All")]
    [InlineData(new[] { "A2 - Lobby" }, "A2 - Lobby")]
    [InlineData(new[] { "A10 - Loading Dock", "A2 - Lobby", "A1 - Offices" }, "A1 - Offices +2")]
    [InlineData(new[] { "A very long area name that does not fit" }, "A very long area name that does…")]
    public void Column_summary_is_short(string[] chosen, string expected) =>
        Assert.Equal(expected, ListFilter.ColumnSummary(new HashSet<string>(chosen)));

    [Fact]
    public void Natural_order_compares_numbers_as_numbers()
    {
        var sorted = new[] { "Panel 10", "panel 9", "A10", "A2", "A02b", "B", "a1" }.OrderBy(v => v, NaturalOrder.Instance).ToArray();
        Assert.Equal(new[] { "a1", "A2", "A02b", "A10", "B", "panel 9", "Panel 10" }, sorted);
    }
}
