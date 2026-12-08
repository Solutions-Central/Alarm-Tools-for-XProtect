using XpAlarmTools.Core;

namespace XpAlarmTools.Core.Tests;

public class ToolOptionsTests
{
    private static Func<RuleField, string?> Row(string message, string source = "Garage", string priority = "Medium") => field => field switch
    {
        RuleField.Message => message,
        RuleField.Source => source,
        RuleField.Priority => priority,
        _ => null,
    };

    [Fact]
    public void Default_switches_to_alarms_and_has_no_rules()
    {
        var options = ToolOptions.Default;
        Assert.True(options.SwitchToAlarms);
        Assert.Empty(options.Rules);
        Assert.Equal(ExportWindow.Default, options.Window);
    }

    [Fact]
    public void Text_round_trips_with_rules_in_order()
    {
        var rules = new[]
        {
            new ColorRule(RuleField.Message, RuleMatch.Contains, "Door Forced", RuleColor.ByName("Red"), RuleScope.AlarmsAndEvents),
            new ColorRule(RuleField.Source, RuleMatch.StartsWith, "Drive|way \\ North", RuleColor.ByName("Blue"), RuleScope.Events),
        };
        var options = new ToolOptions(new ExportWindow(10, 20), false, rules);
        var back = ToolOptions.Parse(options.ToText());
        Assert.Equal(options.Window, back.Window);
        Assert.False(back.SwitchToAlarms);
        Assert.Equal(rules, back.Rules);
    }

    [Fact]
    public void Old_settings_files_still_read()
    {
        var options = ToolOptions.Parse("before=45\nafter=90\n");
        Assert.Equal(45, options.Window.BeforeSeconds);
        Assert.True(options.SwitchToAlarms);
        Assert.Empty(options.Rules);
    }

    [Theory]
    [InlineData("color=Nope|Is|Both|Red|x")]
    [InlineData("color=Message|Is|AlarmsAndEvents|Red|   ")]
    [InlineData("color=Message|Is")]
    public void Bad_rules_are_skipped(string line) => Assert.Empty(ToolOptions.Parse(line).Rules);

    [Fact]
    public void Unknown_colour_falls_back_to_red() =>
        Assert.Equal("Red", ToolOptions.Parse("color=Message|Is|AlarmsAndEvents|Pink|x").Rules.Single().Color.Name);

    [Fact]
    public void First_matching_rule_wins()
    {
        var rules = new[]
        {
            new ColorRule(RuleField.Priority, RuleMatch.Is, "high", RuleColor.ByName("Red"), RuleScope.Alarms),
            new ColorRule(RuleField.Message, RuleMatch.Is, "defocusstart", RuleColor.ByName("Amber"), RuleScope.AlarmsAndEvents),
            new ColorRule(RuleField.Source, RuleMatch.Contains, "gar", RuleColor.ByName("Blue"), RuleScope.AlarmsAndEvents),
        };
        Assert.Equal("Amber", ColorRules.Pick(rules, false, Row("DefocusStart"))!.Name);
        Assert.Equal("Red", ColorRules.Pick(rules, false, Row("DefocusStart", priority: "High"))!.Name);
        Assert.Equal("Blue", ColorRules.Pick(rules, true, Row("Motion"))!.Name);
        Assert.Null(ColorRules.Pick(rules, true, Row("Motion", source: "Lobby")));
    }

    [Fact]
    public void Scope_limits_rules_to_alarms_or_events()
    {
        var alarmsOnly = new ColorRule(RuleField.Message, RuleMatch.Is, "X", RuleColor.All[0], RuleScope.Alarms);
        var eventsOnly = new ColorRule(RuleField.Message, RuleMatch.Is, "X", RuleColor.All[0], RuleScope.Events);
        Assert.True(alarmsOnly.Matches(false, Row("x")));
        Assert.False(alarmsOnly.Matches(true, Row("x")));
        Assert.True(eventsOnly.Matches(true, Row("x")));
        Assert.False(eventsOnly.Matches(false, Row("x")));
    }

    [Fact]
    public void Describe_reads_naturally() =>
        Assert.Equal("When Source Starts With \"Drive\" · Blue · Alarms and Events",
            new ColorRule(RuleField.Source, RuleMatch.StartsWith, "Drive", RuleColor.ByName("Blue"), RuleScope.AlarmsAndEvents).Describe());
}
