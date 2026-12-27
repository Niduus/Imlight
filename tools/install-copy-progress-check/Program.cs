using System.Diagnostics;
using System.Globalization;
using Imlight.Setup;

static void Check(bool condition, string name) {
    if (!condition) {
        throw new InvalidOperationException(name);
    }

    Console.WriteLine("PASS " + name);
}

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
var clock = new ManualClock();
var messages = new List<string>();
var progress = new InstallCopyProgress(clock, messages.Add);
Check(messages.Count == 1 && messages[0].Contains("starting") && messages[0].Contains("0 processed, 0 kept"), "initial real zero-count line");
progress.Kept();
clock.Advance(TimeSpan.FromSeconds(1.99));
progress.Unchanged();
Check(messages.Count == 1, "updates suppressed before two seconds");
clock.Advance(TimeSpan.FromSeconds(0.01));
progress.Copied();
Check(messages.Count == 2 && messages[^1].Contains("3 processed, 1 kept (config/custom), 1 unchanged, 1 copied") && messages[^1].Contains("2.0s elapsed"), "threshold line contains actual completed counts and elapsed time");
progress.Copied();
clock.Advance(TimeSpan.FromSeconds(1.99));
progress.Unchanged();
Check(messages.Count == 2, "busy interval does not emit per-file lines");
clock.Advance(TimeSpan.FromSeconds(0.01));
progress.Kept();
Check(messages.Count == 3 && messages[^1].Contains("6 processed, 2 kept (config/custom), 2 unchanged, 2 copied") && messages[^1].Contains("4.0s elapsed"), "cumulative counts at second real interval");
progress.Finish(complete: true);
Check(messages.Count == 4 && messages[^1].Contains("copy pass complete") && messages[^1].Contains("6 processed"), "completion summary even before next interval");
Check(messages.All(x => !x.Contains('%') && !x.Contains("remaining", StringComparison.OrdinalIgnoreCase)), "progress never predicts percentage or remaining time");
var interrupted = new List<string>();
var stopped = new InstallCopyProgress(clock, interrupted.Add);
stopped.Copied();
clock.Advance(TimeSpan.FromSeconds(0.8));
stopped.Finish(complete: false);
Check(interrupted.Count == 2 && interrupted[^1].Contains("copy pass interrupted") && interrupted[^1].Contains("1 processed, 0 kept (config/custom), 0 unchanged, 1 copied") && !interrupted.Any(s => s.Contains("copy pass complete")), "interrupted pass reports only completed actions and no false success");
var attempts = 0;
var failedLog = new InstallCopyProgress(clock, _ => { attempts++; throw new IOException("synthetic log failure"); });
failedLog.Kept();
clock.Advance(TimeSpan.FromSeconds(5));
failedLog.Copied();
failedLog.Finish(complete: false);
Check(attempts == 1, "failed progress log never interrupts or masks a copy failure and stops retrying");
var lateAttempts = 0;
var lateLog = new InstallCopyProgress(clock, _ => { if (++lateAttempts == 2) throw new ObjectDisposedException("log"); });
clock.Advance(TimeSpan.FromSeconds(2));
lateLog.Unchanged();
clock.Advance(TimeSpan.FromSeconds(2));
lateLog.Copied();
lateLog.Finish(complete: true);
Check(lateAttempts == 2, "closed log mid-pass disables only progress reporting");
var finalAttempts = 0;
var failOnFinish = new InstallCopyProgress(clock, _ => { if (++finalAttempts == 2) throw new IOException("progress output failure"); });
try {
    try {
        throw new InvalidOperationException("copy failure");
    }
    finally {
        failOnFinish.Finish(complete: false);
    }
}
catch (InvalidOperationException original) when (original.Message == "copy failure") {
    Check(finalAttempts == 2, "failure writing interrupted line never masks original copy failure");
}
var burst = new List<string>();
var fast = new InstallCopyProgress(clock, burst.Add);
for (int i = 0; i < 100_000; i++) fast.Unchanged();
fast.Finish(complete: true);
Check(burst.Count == 2 && burst[^1].Contains("100,000 processed") && burst[^1].Contains("100,000 unchanged"), "100k quiet-clock decisions emit just start and finish");
const int count = 1_000_000;
var reportCount = 0;
var liveClock = new InstallCopyProgress(TimeProvider.System, _ => reportCount++);
var sw = Stopwatch.StartNew();
var before = GC.GetAllocatedBytesForCurrentThread();
for (int i = 0; i < count; i++) liveClock.Unchanged();
var after = GC.GetAllocatedBytesForCurrentThread();
sw.Stop();
liveClock.Finish(complete: true);
Check(reportCount <= 2 + (int)(sw.Elapsed.TotalSeconds / 2), "real-clock throttling bounds updates by elapsed time, not file count");
Console.WriteLine($"Measured {count:N0} actual-clock records in {sw.Elapsed.TotalMilliseconds:F2} ms, {after - before:N0} bytes allocated during loop (no file I/O).");

sealed class ManualClock : TimeProvider {
    private long _ticks;
    public override long TimestampFrequency => TimeSpan.TicksPerSecond;
    public override long GetTimestamp() => _ticks;
    internal void Advance(TimeSpan elapsed) => _ticks += elapsed.Ticks;
}
