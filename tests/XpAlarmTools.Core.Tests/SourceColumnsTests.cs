using XpAlarmTools.Core;

namespace XpAlarmTools.Core.Tests;

public class SourceColumnsTests
{
    private static readonly Guid Publisher = Guid.NewGuid();
    private static readonly Guid Point = Guid.NewGuid();
    private static readonly Guid Panel = Guid.NewGuid();

    [Fact]
    public void A_table_round_trips()
    {
        var rows = new Dictionary<Guid, IReadOnlyList<string>> { [Point] = new[] { "Main Building", "A2 · Lobby" }, [Panel] = new[] { "Main Building", "" } };
        Assert.True(SourceColumns.TryRead(SourceColumns.Write(Publisher, new[] { "Panel", "Area" }, rows), out Guid publisher, out var table));
        Assert.Equal(Publisher, publisher);
        Assert.Equal(new[] { "Panel", "Area" }, table.Titles);
        Assert.Equal("A2 · Lobby", table.ValueOf(Point, "Area"));
        Assert.Equal("Main Building", table.ValueOf(Panel, "panel"));
        Assert.Equal(string.Empty, table.ValueOf(Panel, "Area"));
        Assert.Equal(string.Empty, table.ValueOf(Guid.NewGuid(), "Panel"));
        Assert.Equal(string.Empty, table.ValueOf(Point, "Zone"));
    }

    [Fact]
    public void Separators_backslashes_and_line_breaks_survive()
    {
        var rows = new Dictionary<Guid, IReadOnlyList<string>> { [Point] = new[] { "North|South \\ Annex", "Two\nLines" } };
        Assert.True(SourceColumns.TryRead(SourceColumns.Write(Publisher, new[] { "Panel|Name", "Area" }, rows), out _, out var table));
        Assert.Equal(new[] { "Panel|Name", "Area" }, table.Titles);
        Assert.Equal("North|South \\ Annex", table.ValueOf(Point, "Panel|Name"));
        Assert.Equal("Two\nLines", table.ValueOf(Point, "Area"));
    }

    [Fact]
    public void Sources_with_no_values_are_left_out_and_short_lines_padded()
    {
        var rows = new Dictionary<Guid, IReadOnlyList<string>> { [Point] = new[] { "", " " } };
        Assert.True(SourceColumns.TryRead(SourceColumns.Write(Publisher, new[] { "Panel", "Area" }, rows), out _, out var empty));
        Assert.Empty(empty.Rows);

        Assert.True(SourceColumns.TryRead("v1\n" + Publisher + "\nPanel|Area\n" + Point + "|Main Building\n", out _, out var padded));
        Assert.Equal(new[] { "Main Building", "" }, padded.Rows[Point]);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("v1\nnot-a-guid\nPanel\n")]
    [InlineData("v2\n8f6a2c41-3b7d-4e95-a0c2-6d1f4b8e7a35\nPanel\n")]
    [InlineData("v1\n8f6a2c41-3b7d-4e95-a0c2-6d1f4b8e7a35\n")]
    [InlineData("v1\n8f6a2c41-3b7d-4e95-a0c2-6d1f4b8e7a35\nPanel||Area\n")]
    public void Other_text_is_refused(string? text) => Assert.False(SourceColumns.TryRead(text, out _, out _));
}
