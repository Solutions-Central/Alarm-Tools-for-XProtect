using XpAlarmTools.Core;

namespace XpAlarmTools.Core.Tests;

public class SourceCamerasTests
{
    private static readonly Guid Publisher = Guid.NewGuid();
    private static readonly Guid PointA = Guid.NewGuid();
    private static readonly Guid PointB = Guid.NewGuid();
    private static readonly Guid Cam1 = Guid.NewGuid();
    private static readonly Guid Cam2 = Guid.NewGuid();

    [Fact]
    public void A_list_round_trips()
    {
        var sources = new Dictionary<Guid, IReadOnlyList<Guid>> { [PointA] = new[] { Cam1, Cam2 }, [PointB] = new[] { Cam2 } };
        Assert.True(SourceCameras.TryRead(SourceCameras.Write(Publisher, sources), out Guid publisher, out var back));
        Assert.Equal(Publisher, publisher);
        Assert.Equal(new[] { Cam1, Cam2 }, back[PointA]);
        Assert.Equal(new[] { Cam2 }, back[PointB]);
    }

    [Fact]
    public void Sources_without_cameras_and_repeats_are_left_out()
    {
        var sources = new Dictionary<Guid, IReadOnlyList<Guid>> { [PointA] = new[] { Cam1, Cam1, Guid.Empty }, [PointB] = Array.Empty<Guid>() };
        Assert.True(SourceCameras.TryRead(SourceCameras.Write(Publisher, sources), out _, out var back));
        Assert.Equal(new[] { Cam1 }, back[PointA]);
        Assert.False(back.ContainsKey(PointB));
    }

    [Fact]
    public void An_empty_list_is_still_a_list()
    {
        Assert.True(SourceCameras.TryRead(SourceCameras.Write(Publisher, Array.Empty<KeyValuePair<Guid, IReadOnlyList<Guid>>>()), out Guid publisher, out var back));
        Assert.Equal(Publisher, publisher);
        Assert.Empty(back);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("v2\n8f6a2c41-3b7d-4e95-a0c2-6d1f4b8e7a35\n")]
    [InlineData("v1\nnot-a-guid\n")]
    public void Other_text_is_refused(string? text) => Assert.False(SourceCameras.TryRead(text, out _, out _));

    [Fact]
    public void Lines_it_cannot_read_are_skipped()
    {
        string text = "v1\r\n" + Publisher + "\r\nnonsense\r\n" + PointA + "|" + Cam1 + ", bad ," + Cam2 + "\r\n|" + Cam1 + "\r\n";
        Assert.True(SourceCameras.TryRead(text, out _, out var back));
        Assert.Single(back);
        Assert.Equal(new[] { Cam1, Cam2 }, back[PointA]);
    }
}
