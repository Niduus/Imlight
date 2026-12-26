using System.Diagnostics;
using Imlight.Common;

namespace Imlight.Director;

// Durations are measured, not estimated. The total is elapsed time from managed Main entry;
// it deliberately is not a sum of phases, since reading/database/warmup may run concurrently.
internal sealed class StartupTiming {
    private readonly Stopwatch _total = Stopwatch.StartNew();

    internal static void Completed(string phase, long started) {
        Logger.Information("Startup phase {Phase}: {Elapsed} ms.",
            Logger.Args(phase, (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds));
    }

    internal static void ResourceCompleted(long elapsedMilliseconds) {
        Logger.Information("Resource loading completed in {0} ms.", Logger.Args(elapsedMilliseconds));
    }

    // Called only on the normal Director path after successful listener acknowledgement and watcher startup.
    internal void Ready() {
        Logger.Information("Director startup ready in {Elapsed} ms (from managed entry; phases overlap).",
            Logger.Args(_total.ElapsedMilliseconds));
    }
}
