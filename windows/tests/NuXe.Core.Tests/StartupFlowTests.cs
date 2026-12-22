using NuXe.Core;
using Xunit;

namespace NuXe.Core.Tests;

public sealed class StartupFlowTests
{
    [Fact]
    public void SignedOutUsersNeverSeeTheCustomOverlayFlow()
    {
        var flow = new StartupFlow(signedIn: false);

        Assert.Equal(SplashPhase.Disabled, flow.Phase);
        Assert.False(flow.IsOverlayActive);
        Assert.Equal(SplashAction.None, flow.Update(nativeSplashVisible: false, timelineReady: true));
        Assert.Equal(SplashAction.None, flow.AbortOrTimeout());
    }

    [Fact]
    public void SignedInFlowWaitsForTimelineReadyThenReveals()
    {
        var flow = new StartupFlow(signedIn: true);

        Assert.True(flow.IsOverlayActive);
        Assert.Equal(SplashAction.None, flow.Update(nativeSplashVisible: false, timelineReady: false));
        Assert.Equal(SplashPhase.Waiting, flow.Phase);

        Assert.Equal(SplashAction.StartReveal, flow.Update(nativeSplashVisible: false, timelineReady: true));
        Assert.Equal(SplashPhase.Revealing, flow.Phase);
        Assert.Equal(SplashAction.None, flow.Update(nativeSplashVisible: false, timelineReady: true));
    }

    [Fact]
    public void XsOwnLaunchAnimationIsNeverDuplicated()
    {
        var flow = new StartupFlow(signedIn: true);

        Assert.Equal(SplashAction.DismissForSiteAnimation, flow.Update(nativeSplashVisible: true, timelineReady: false));
        Assert.Equal(SplashPhase.SiteSplash, flow.Phase);
        Assert.False(flow.IsOverlayActive);

        // Even after the timeline becomes ready, our custom reveal must not run on top.
        Assert.Equal(SplashAction.None, flow.Update(nativeSplashVisible: true, timelineReady: true));
        Assert.Equal(SplashAction.None, flow.Update(nativeSplashVisible: false, timelineReady: true));
        Assert.Equal(SplashAction.None, flow.AbortOrTimeout());
    }

    [Fact]
    public void TimeoutRevealsInsteadOfLeavingAStuckSplash()
    {
        var flow = new StartupFlow(signedIn: true);

        Assert.Equal(SplashAction.StartReveal, flow.AbortOrTimeout());
        Assert.Equal(SplashPhase.Revealing, flow.Phase);
        Assert.Equal(SplashAction.None, flow.AbortOrTimeout());
    }

    [Fact]
    public void TimeoutAfterSiteSplashIsANoOp()
    {
        var flow = new StartupFlow(signedIn: true);
        flow.Update(nativeSplashVisible: true, timelineReady: false);

        Assert.Equal(SplashAction.None, flow.AbortOrTimeout());
    }

    [Fact]
    public void CompletingTheRevealClosesTheFlow()
    {
        var flow = new StartupFlow(signedIn: true);
        flow.Update(nativeSplashVisible: false, timelineReady: true);
        flow.MarkRevealComplete();

        Assert.Equal(SplashPhase.Complete, flow.Phase);
        Assert.False(flow.IsOverlayActive);
    }

    [Fact]
    public void MarkingSignedOutDisablesTheFlow()
    {
        var flow = new StartupFlow(signedIn: true);
        flow.MarkSignedOut();

        Assert.Equal(SplashPhase.Disabled, flow.Phase);
    }
}
