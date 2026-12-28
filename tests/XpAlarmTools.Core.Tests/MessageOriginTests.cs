using XpAlarmTools.Core;

namespace XpAlarmTools.Core.Tests;

public class MessageOriginTests
{
    private static readonly Guid Server = Guid.Parse("6f0c2a8e-3d1b-4c55-9a7e-1b2c3d4e5f60");

    [Fact]
    public void A_message_stamped_with_the_message_servers_endpoint_is_the_event_servers() =>
        Assert.True(MessageOrigin.IsEventServer(Server, Server));

    [Fact]
    public void A_message_from_any_other_endpoint_is_not() =>
        Assert.False(MessageOrigin.IsEventServer(Guid.NewGuid(), Server));

    [Fact]
    public void Without_a_stamp_or_a_known_server_nothing_is_trusted()
    {
        Assert.False(MessageOrigin.IsEventServer(Guid.Empty, Server));
        Assert.False(MessageOrigin.IsEventServer(Server, Guid.Empty));
        Assert.False(MessageOrigin.IsEventServer(Guid.Empty, Guid.Empty));
    }
}
