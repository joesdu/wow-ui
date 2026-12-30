using WowUI.Platform.Desktop.MacOs;
using Xunit;

namespace WowUI.Tests;

public sealed class MacOsEventRouterTests
{
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void SharedQueue_DeliversEachEventToItsOwnerRegardlessOfPollingOrder(int poller)
    {
        var router = new MacOsEventRouter();
        var first = new List<nint>();
        var second = new List<nint>();
        router.Register(1, first.Add);
        router.Register(2, second.Add);
        router.Dispatch(2, poller, 11);
        router.Dispatch(1, poller, 12);
        router.Dispatch(2, poller, 13);
        router.Dispatch(99, poller, 14);
        Assert.Equal(new nint[] { 12 }, first);
        Assert.Equal(new nint[] { 11, 13 }, second);
    }

    [Fact]
    public void Dispatch_HandlesWindowlessEventsAndClosingDuringCallback()
    {
        var router = new MacOsEventRouter();
        var received = new List<nint>();
        router.Register(1, received.Add);
        router.Register(2, ev =>
        {
            received.Add(ev);
            router.Unregister(2);
        });
        router.Dispatch(0, 1, 21);
        router.Dispatch(2, 1, 22);
        router.Dispatch(2, 1, 23);
        router.Register(2, received.Add);
        router.Dispatch(2, 1, 24);
        Assert.Equal(new nint[] { 21, 22, 24 }, received);
    }
}
