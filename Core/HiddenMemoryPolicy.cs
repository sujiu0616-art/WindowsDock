namespace WindowsDock.Core;

/// <summary>Cleanup is useful only after a continuous, completed retract.</summary>
internal static class HiddenMemoryPolicy
{
    public const int DelaySeconds = 45;

    public static bool Eligible(bool canRetract, bool hideRequested, bool settled,
        bool launchpadOpen, bool menuOpen, bool dragging, bool paused) =>
        canRetract && hideRequested && settled && !launchpadOpen && !menuOpen && !dragging && !paused;
}
