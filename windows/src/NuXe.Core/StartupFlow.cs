namespace NuXe.Core;

public enum SplashPhase
{
    /// <summary>Signed-out or otherwise not eligible for a custom launch overlay.</summary>
    Disabled,
    /// <summary>Signed-in: overlay is covering the loading timeline while waiting for readiness.</summary>
    Waiting,
    /// <summary>X is already showing its own launch animation; never duplicate it.</summary>
    SiteSplash,
    /// <summary>The custom X logo zoom/reveal animation is running.</summary>
    Revealing,
    /// <summary>Overlay has been removed.</summary>
    Complete
}

public enum SplashAction
{
    None,
    /// <summary>Remove our cover immediately so X's own launch animation is visible.</summary>
    DismissForSiteAnimation,
    /// <summary>Start the classic logo enlarge/reveal animation.</summary>
    StartReveal
}

/// <summary>
/// Deterministic startup choreography. The host feeds probe results from the page; the
/// flow ensures the custom overlay never duplicates X's built-in launch animation and
/// still resolves if readiness detection times out.
/// </summary>
public sealed class StartupFlow
{
    public StartupFlow(bool signedIn)
    {
        SignedIn = signedIn;
        Phase = signedIn ? SplashPhase.Waiting : SplashPhase.Disabled;
    }

    public bool SignedIn { get; }

    public SplashPhase Phase { get; private set; }

    public bool IsOverlayActive => Phase is SplashPhase.Waiting or SplashPhase.Revealing;

    public SplashAction Update(bool nativeSplashVisible, bool timelineReady)
    {
        if (!SignedIn || Phase != SplashPhase.Waiting)
        {
            return SplashAction.None;
        }

        if (nativeSplashVisible)
        {
            Phase = SplashPhase.SiteSplash;
            return SplashAction.DismissForSiteAnimation;
        }

        if (timelineReady)
        {
            Phase = SplashPhase.Revealing;
            return SplashAction.StartReveal;
        }

        return SplashAction.None;
    }

    /// <summary>
    /// Called on a navigation failure, a login redirect or a readiness timeout so the user
    /// is never left behind a permanently stuck cover.
    /// </summary>
    public SplashAction AbortOrTimeout()
    {
        if (Phase == SplashPhase.Waiting)
        {
            Phase = SplashPhase.Revealing;
            return SplashAction.StartReveal;
        }

        if (Phase == SplashPhase.Revealing)
        {
            return SplashAction.None;
        }

        if (SignedIn)
        {
            Phase = SplashPhase.Complete;
        }

        return SplashAction.None;
    }

    public void MarkRevealComplete()
    {
        if (Phase is SplashPhase.Waiting or SplashPhase.Revealing or SplashPhase.SiteSplash)
        {
            Phase = SplashPhase.Complete;
        }
    }

    public void MarkSignedOut()
    {
        Phase = SplashPhase.Disabled;
    }
}
