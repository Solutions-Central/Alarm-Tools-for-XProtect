using System.Globalization;
using XpAlarmTools.Core;

namespace XpAlarmTools.Core.Tests;

public class IncidentGroupsTests
{
    private static readonly DateTime T0 = new(2026, 11, 20, 22, 32, 10, DateTimeKind.Utc);
    private static readonly Guid CamA = Guid.NewGuid();
    private static readonly Guid CamB = Guid.NewGuid();

    private sealed class Incident
    {
        public Incident(long id) => Id = id;

        public long Id { get; }
    }

    [Fact]
    public void A_source_keeps_its_incident_until_the_grouping_time_passes()
    {
        var groups = new IncidentGroups<Incident>();
        var first = new Incident(142);
        Assert.Null(groups.Current("point-14", T0, TimeSpan.FromHours(1)));

        groups.Start("point-14", first, T0);
        Assert.Same(first, groups.Current("point-14", T0.AddMinutes(59), TimeSpan.FromHours(1)));
        Assert.Same(first, groups.Current("POINT-14", T0.AddMinutes(1), TimeSpan.FromHours(1)));
        Assert.Null(groups.Current("point-14", T0.AddMinutes(60), TimeSpan.FromHours(1)));
        Assert.Null(groups.Current("point-3", T0.AddMinutes(1), TimeSpan.FromHours(1)));

        groups.Forget("point-14");
        Assert.Null(groups.Current("point-14", T0.AddMinutes(1), TimeSpan.FromHours(1)));
    }

    [Fact]
    public void Sources_without_a_name_are_never_grouped()
    {
        var groups = new IncidentGroups<Incident>();
        groups.Start(string.Empty, new Incident(1), T0);
        Assert.Null(groups.Current(string.Empty, T0, TimeSpan.FromHours(1)));
    }

    [Fact]
    public void Only_video_the_incident_does_not_have_yet_is_missing()
    {
        var groups = new IncidentGroups<Incident>();
        groups.Start("point-14", new Incident(142), T0);
        groups.Added("point-14", new[] { new Clip(CamA, T0.AddSeconds(-30), T0.AddSeconds(60)) });

        // The next event 40 s later: camera A overlaps the first clip, camera B is new.
        IReadOnlyList<Clip> missing = groups.Missing("point-14", new[]
        {
            new Clip(CamA, T0.AddSeconds(10), T0.AddSeconds(100)),
            new Clip(CamB, T0.AddSeconds(10), T0.AddSeconds(100)),
        });

        Assert.Equal(2, missing.Count);
        Assert.Equal((CamA, T0.AddSeconds(60), T0.AddSeconds(100)), (missing[0].Camera, missing[0].From, missing[0].To));
        Assert.Equal((CamB, T0.AddSeconds(10), T0.AddSeconds(100)), (missing[1].Camera, missing[1].From, missing[1].To));
    }

    [Fact]
    public void A_gap_between_clips_already_in_the_incident_is_filled()
    {
        var groups = new IncidentGroups<Incident>();
        groups.Start("point-14", new Incident(142), T0);
        groups.Added("point-14", new[] { new Clip(CamA, T0, T0.AddSeconds(30)), new Clip(CamA, T0.AddSeconds(60), T0.AddSeconds(90)) });

        IReadOnlyList<Clip> missing = groups.Missing("point-14", new[] { new Clip(CamA, T0.AddSeconds(-10), T0.AddSeconds(120)) });

        Assert.Equal(new[] { (T0.AddSeconds(-10), T0), (T0.AddSeconds(30), T0.AddSeconds(60)), (T0.AddSeconds(90), T0.AddSeconds(120)) },
            missing.Select(c => (c.From, c.To)));
    }

    [Fact]
    public void Video_already_in_the_incident_or_slivers_are_not_added_again()
    {
        var groups = new IncidentGroups<Incident>();
        groups.Start("point-14", new Incident(142), T0);
        groups.Added("point-14", new[] { new Clip(CamA, T0, T0.AddSeconds(90)) });

        Assert.Empty(groups.Missing("point-14", new[] { new Clip(CamA, T0.AddSeconds(5), T0.AddSeconds(80)) }));
        Assert.Empty(groups.Missing("point-14", new[] { new Clip(CamA, T0.AddSeconds(5), T0.AddSeconds(90.5)) }));
    }

    [Fact]
    public void Without_an_incident_every_clip_is_missing()
    {
        var groups = new IncidentGroups<Incident>();
        var clips = new[] { new Clip(CamA, T0, T0.AddSeconds(90)) };
        Assert.Single(groups.Missing("point-14", clips));
    }

    [Fact]
    public void Starting_again_replaces_the_incident_and_forgets_its_video()
    {
        var groups = new IncidentGroups<Incident>();
        groups.Start("point-14", new Incident(142), T0);
        groups.Added("point-14", new[] { new Clip(CamA, T0, T0.AddSeconds(90)) });
        var second = new Incident(143);
        groups.Start("point-14", second, T0.AddHours(2));

        Assert.Same(second, groups.Current("point-14", T0.AddHours(2).AddMinutes(1), TimeSpan.FromHours(1)));
        Assert.Single(groups.Missing("point-14", new[] { new Clip(CamA, T0, T0.AddSeconds(90)) }));
    }

    [Fact]
    public void The_oldest_sources_are_forgotten_beyond_the_limit()
    {
        var groups = new IncidentGroups<Incident>();
        for (int i = 0; i < IncidentGroups<Incident>.MaxSources; i++) groups.Start("source-" + i, new Incident(i), T0.AddSeconds(i));
        groups.Start("one-more", new Incident(-1), T0.AddHours(1));

        Assert.Null(groups.Current("source-0", T0.AddMinutes(30), TimeSpan.FromDays(1)));
        Assert.NotNull(groups.Current("source-1", T0.AddMinutes(30), TimeSpan.FromDays(1)));
        Assert.NotNull(groups.Current("one-more", T0.AddHours(1), TimeSpan.FromDays(1)));
    }

    [Fact]
    public void Group_choices_read_back_and_fall_back_to_one_hour()
    {
        Assert.Equal("4 Hours", GroupChoice.ByMinutes(240).Label);
        Assert.Equal(60, GroupChoice.ByMinutes(7).Minutes);
        Assert.Equal(15, GroupChoice.ByLabel("15 minutes").Minutes);
        Assert.Equal(60, GroupChoice.ByLabel("whenever").Minutes);
    }

    [Fact]
    public void The_grouping_time_is_saved_with_the_settings()
    {
        ToolOptions options = ToolOptions.Default.With(ruleGroupMinutes: 240);
        Assert.Equal(240, ToolOptions.Parse(options.ToText()).RuleGroupMinutes);
        Assert.Equal(60, ToolOptions.Parse("switchToAlarms=true\n").RuleGroupMinutes);
        Assert.Equal(60, ToolOptions.Parse("ruleIncidentGroup=17\n").RuleGroupMinutes);
        Assert.Equal(1440, ToolOptions.Parse(options.With(ruleGroupMinutes: 1440).ToText()).With(ruleLockKeep: "1 Year").RuleGroupMinutes);
    }

    [Fact]
    public void Alarm_notes_say_what_was_done()
    {
        var culture = CultureInfo.GetCultureInfo("en-US");
        RetentionChoice month = RetentionChoice.All.First(c => c.Label == "1 Month");
        RetentionChoice forever = RetentionChoice.All.First(c => c.IsIndefinite);
        RetentionChoice until = RetentionChoice.All.First(c => c.IsUntilDate);

        Assert.Equal("Evidence lock created: Back Door (EL-42). Kept for 1 month.", AlarmNoteText.EvidenceLock("Evidence lock created: Back Door (EL-42).", month, null, culture));
        Assert.Equal("Evidence lock created: Back Door. Video restricted on 3 devices. Kept indefinitely.",
            AlarmNoteText.EvidenceLock("Evidence lock created: Back Door. Video restricted on 3 devices.", forever, null, culture));
        Assert.Equal("Evidence lock created: Back Door. Kept until 12/30/2026 5:00 PM.",
            AlarmNoteText.EvidenceLock("Evidence lock created: Back Door.", until, new DateTime(2026, 12, 30, 17, 0, 0), culture));
        Assert.Equal("Incident 142 created in Incident Manager with 3 clips.", AlarmNoteText.IncidentCreated(142, 3));
        Assert.Equal("Added to incident 142 in Incident Manager with 1 clip.", AlarmNoteText.AddedToIncident(142, 1));
        Assert.Equal("Added to incident 142 in Incident Manager.", AlarmNoteText.AddedToIncident(142, 0));
    }
}
