using WindowsDock.Core;

namespace WindowsDock.Tests;

public class LaunchObservationTests
{
    [Theory]
    [InlineData(true, true, false, nameof(LaunchObservation.WindowAppeared))]
    [InlineData(false, true, false, nameof(LaunchObservation.ForegroundChanged))]
    [InlineData(false, false, false, nameof(LaunchObservation.ProcessExited))]
    [InlineData(false, false, true, nameof(LaunchObservation.Pending))]
    [InlineData(false, false, null, nameof(LaunchObservation.Pending))]
    public void Observations_prioritize_window_and_keep_unknown_processes_pending(
        bool window, bool foreground, bool? alive, string expected)
    {
        Assert.Equal(expected, LaunchObservationPolicy.Decide(window, foreground, alive).ToString());
    }
}
