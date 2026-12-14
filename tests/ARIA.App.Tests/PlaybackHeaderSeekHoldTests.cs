namespace Aria.App.Tests;

using Aria.App.Views;

public sealed class PlaybackHeaderSeekHoldTests
{
    [Fact]
    public void CaughtUp_WhenHostPositionMatchesPendingWithinTolerance()
    {
        var duration = TimeSpan.FromSeconds(165);

        Assert.True(PlaybackHeader.SeekPendingCaughtUp(
            TimeSpan.FromSeconds(30.5), TimeSpan.FromSeconds(30), duration));
        Assert.True(PlaybackHeader.SeekPendingCaughtUp(
            TimeSpan.FromSeconds(29.5), TimeSpan.FromSeconds(30), duration));
    }

    [Fact]
    public void NotCaughtUp_WhenHostStillAtPreSeekPosition()
    {
        var duration = TimeSpan.FromSeconds(165);

        Assert.False(PlaybackHeader.SeekPendingCaughtUp(
            TimeSpan.FromSeconds(100), TimeSpan.FromSeconds(30), duration));
        Assert.False(PlaybackHeader.SeekPendingCaughtUp(
            TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(30), duration));
    }

    [Fact]
    public void Tolerance_ScalesWithDurationAndClamps()
    {
        Assert.True(PlaybackHeader.SeekPendingCaughtUp(
            TimeSpan.FromMilliseconds(90), TimeSpan.Zero, TimeSpan.FromSeconds(10)));
        Assert.False(PlaybackHeader.SeekPendingCaughtUp(
            TimeSpan.FromMilliseconds(200), TimeSpan.Zero, TimeSpan.FromSeconds(10)));
        Assert.True(PlaybackHeader.SeekPendingCaughtUp(
            TimeSpan.FromMilliseconds(900), TimeSpan.Zero, TimeSpan.FromSeconds(400)));
        Assert.False(PlaybackHeader.SeekPendingCaughtUp(
            TimeSpan.FromMilliseconds(1100), TimeSpan.Zero, TimeSpan.FromSeconds(400)));
    }

    [Fact]
    public void Clears_OnTimeoutEvenIfHostNeverCatchesUp()
    {
        var duration = TimeSpan.FromSeconds(165);

        Assert.False(PlaybackHeader.ShouldClearPendingSeek(
            TimeSpan.FromSeconds(100), TimeSpan.FromSeconds(30), duration, 2999));
        Assert.True(PlaybackHeader.ShouldClearPendingSeek(
            TimeSpan.FromSeconds(100), TimeSpan.FromSeconds(30), duration, 3000));
        Assert.True(PlaybackHeader.ShouldClearPendingSeek(
            TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(30), duration, 0));
    }
}
