namespace SandboxLauncher.Core.Agent;

/// <summary>Decides when the helper may finish by itself: everything the file started has closed and stayed quiet.</summary>
public static class FinishPolicy
{
    public static bool ShouldFinish(ProcessTracker tracker, DateTimeOffset now, int quietSeconds)
    {
        if (!tracker.AnyTreeProcessSeen || tracker.TreeAlive || tracker.LastTreeActivity is not { } last)
        {
            return false;
        }

        return now - last >= TimeSpan.FromSeconds(quietSeconds);
    }

    /// <summary>Seconds left before finishing, or null while something is still running.</summary>
    public static int? SecondsLeft(ProcessTracker tracker, DateTimeOffset now, int quietSeconds)
    {
        if (!tracker.AnyTreeProcessSeen || tracker.TreeAlive || tracker.LastTreeActivity is not { } last)
        {
            return null;
        }

        var left = quietSeconds - (now - last).TotalSeconds;
        return Math.Max(0, (int)Math.Ceiling(left));
    }
}
