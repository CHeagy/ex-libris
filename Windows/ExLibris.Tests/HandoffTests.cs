using ExLibris.Core.Playback;

namespace ExLibris.Tests;

public class HandoffTests
{
    private static readonly Func<string, bool> Mine = id => id is "mine" or "mine-earlier";
    private static readonly TimeSpan Settled = TimeSpan.FromMinutes(5);

    [Fact]
    public void AnotherDevicesSessionPausesPlayback() =>
        Assert.True(Handoff.ShouldPause(true, true, "phone", Mine, Settled));

    [Fact]
    public void OwnSessionsNeverPause()
    {
        Assert.False(Handoff.ShouldPause(true, true, "mine", Mine, Settled));
        Assert.False(Handoff.ShouldPause(true, true, "mine-earlier", Mine, Settled));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void UpdatesWithoutASessionNeverPause(string? sessionId) =>
        Assert.False(Handoff.ShouldPause(true, true, sessionId, Mine, Settled));

    [Fact]
    public void OffOrNotPlayingNeverPauses()
    {
        Assert.False(Handoff.ShouldPause(false, true, "phone", Mine, Settled));
        Assert.False(Handoff.ShouldPause(true, false, "phone", Mine, Settled));
    }

    [Fact]
    public void JustStartedIgnoresTheOtherDevicesLastUpdate()
    {
        Assert.False(Handoff.ShouldPause(true, true, "phone", Mine, TimeSpan.FromSeconds(1)));
        Assert.True(Handoff.ShouldPause(true, true, "phone", Mine, Handoff.Grace));
    }

    [Fact]
    public void NotYetReportedIgnoresOtherDevices() =>
        Assert.False(Handoff.ShouldPause(true, true, "phone", Mine, null));
}
