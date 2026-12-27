using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using System.Reflection;
using System.Linq;
using System.Threading;
using System.Text.Json;

var assembly = Assembly.Load("ImlightManager");
var optionsType = assembly.GetType("Imlight.Setup.SetupOptions", true)!;
var stepsType = assembly.GetType("Imlight.Setup.SetupSteps", true)!;
var progressType = assembly.GetType("Imlight.Setup.InstallProgress", true)!;
var flags = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
if (args.Length > 0 && args[0] == "--progress-child") {
    progressType.GetMethod("BeginPublisher", flags)!.Invoke(null, null);
    progressType.GetMethod("Report", flags)!.Invoke(null, ["Backup", "Classifying backup candidates."]);
    progressType.GetMethod("BackupChecked", flags)!.Invoke(null, null);
    progressType.GetMethod("BackupCount", flags)!.Invoke(null, [1]);
    progressType.GetMethod("CountKept", flags)!.Invoke(null, null);
    progressType.GetMethod("CountUnchanged", flags)!.Invoke(null, null);
    progressType.GetMethod("CountCopied", flags)!.Invoke(null, null);
    var ok = args.Length < 2 || args[1] == "success";
    progressType.GetMethod("Finish", flags)!.Invoke(null, [ok, ok ? "Synthetic installer complete." : "Synthetic install failed.", null]);
    return;
}
if (args.Length > 0 && args[0] == "--progress-deferred") {
    progressType.GetMethod("BeginPublisher", flags)!.Invoke(null, null);
    progressType.GetMethod("Report", flags)!.Invoke(null, ["Compare and copy", "Leaving program files for restart."]);
    progressType.GetMethod("Finish", flags)!.Invoke(null, [true, "The update is prepared; the server will apply its program files on restart.", "Update waiting for restart"]);
    return;
}
if (args.Length > 0 && args[0] == "--progress-burst") {
    progressType.GetMethod("BeginPublisher", flags)!.Invoke(null, null);
    progressType.GetMethod("Report", flags)!.Invoke(null, ["Backup", "Classifying backup candidates."]);
    for (var i = 0; i < 10000; i++) progressType.GetMethod("CountCopied", flags)!.Invoke(null, null);
    Thread.Sleep(230);
    for (var i = 0; i < 10000; i++) progressType.GetMethod("CountCopied", flags)!.Invoke(null, null);
    progressType.GetMethod("Finish", flags)!.Invoke(null, [true, "Synthetic burst complete.", null]);
    return;
}
// Exercise production publisher and receiver across a separate process stdout pipe.
progressType.GetMethod("BeginReceiver", flags)!.Invoke(null, null);
var childStart = new System.Diagnostics.ProcessStartInfo("dotnet") { UseShellExecute=false, CreateNoWindow=true, RedirectStandardOutput=true, RedirectStandardError=true };
childStart.ArgumentList.Add(Assembly.GetExecutingAssembly().Location);
childStart.ArgumentList.Add("--progress-child");
using (var child = System.Diagnostics.Process.Start(childStart)!) {
    var wireLines = child.StandardOutput.ReadToEnd().Split(["\r\n", "\n"], StringSplitOptions.RemoveEmptyEntries);
    child.WaitForExit();
    if (child.ExitCode != 0) throw new Exception("Progress publisher child failed: " + child.StandardError.ReadToEnd());
    var receiver = progressType.GetMethod("TryApplyWire", flags)!;
    foreach (var line in wireLines.Where(line => line.StartsWith("@@AHZIAEL_PROGRESS|", StringComparison.Ordinal))) receiver.Invoke(null, [line]);
    var snapshot = progressType.GetMethod("Read", flags)!.Invoke(null, null)!;
    int Count(string key) => (int)snapshot.GetType().GetProperty(key)!.GetValue(snapshot)!;
    if ((string)snapshot.GetType().GetProperty("Phase")!.GetValue(snapshot)! != "Update finished" || Count("BackupChecked") != 1 || Count("Backup") != 1 || Count("Kept") != 1 || Count("Unchanged") != 1 || Count("Copied") != 1 || !(bool)snapshot.GetType().GetProperty("Success")!.GetValue(snapshot)!) throw new Exception("Child snapshot counts or terminal state were lost.");
    var before = snapshot.ToString();
    receiver.Invoke(null, ["@@AHZIAEL_PROGRESS|garbage"]);
    receiver.Invoke(null, ["@@AHZIAEL_PROGRESS|eyJQaGFzZSI6Ik5vU3VjaFBoYXNlIn0="]);
    if (!Equals(before, progressType.GetMethod("Read", flags)!.Invoke(null, null)!.ToString())) throw new Exception("Malformed event changed progress state");
}
// A separate failed child must publish failure as terminal, never success.
progressType.GetMethod("BeginReceiver", flags)!.Invoke(null, null);
var failedStart = new System.Diagnostics.ProcessStartInfo("dotnet") { UseShellExecute=false, CreateNoWindow=true, RedirectStandardOutput=true, RedirectStandardError=true };
failedStart.ArgumentList.Add(Assembly.GetExecutingAssembly().Location);
failedStart.ArgumentList.Add("--progress-child");
failedStart.ArgumentList.Add("failure");
using (var failedChild = System.Diagnostics.Process.Start(failedStart)!) {
    foreach (var line in failedChild.StandardOutput.ReadToEnd().Split(["\r\n", "\n"], StringSplitOptions.RemoveEmptyEntries).Where(line => line.StartsWith("@@AHZIAEL_PROGRESS|", StringComparison.Ordinal))) progressType.GetMethod("TryApplyWire", flags)!.Invoke(null, [line]);
    failedChild.WaitForExit();
}
var failedSnapshot = progressType.GetMethod("Read", flags)!.Invoke(null, null)!;
if (!(bool)failedSnapshot.GetType().GetProperty("Finished")!.GetValue(failedSnapshot)! || (bool)failedSnapshot.GetType().GetProperty("Success")!.GetValue(failedSnapshot)!) throw new Exception("Failed child terminal state was lost");
// Deferred success has its own terminal label and is never presented as fully applied.
progressType.GetMethod("BeginReceiver", flags)!.Invoke(null, null);
var deferredStart = new System.Diagnostics.ProcessStartInfo("dotnet") { UseShellExecute=false, CreateNoWindow=true, RedirectStandardOutput=true, RedirectStandardError=true };
deferredStart.ArgumentList.Add(Assembly.GetExecutingAssembly().Location); deferredStart.ArgumentList.Add("--progress-deferred");
using (var deferred = System.Diagnostics.Process.Start(deferredStart)!) {
    foreach (var line in deferred.StandardOutput.ReadToEnd().Split(["\r\n", "\n"], StringSplitOptions.RemoveEmptyEntries).Where(line => line.StartsWith("@@AHZIAEL_PROGRESS|", StringComparison.Ordinal))) progressType.GetMethod("TryApplyWire", flags)!.Invoke(null, [line]);
    deferred.WaitForExit();
}
var deferredSnapshot = progressType.GetMethod("Read", flags)!.Invoke(null, null)!;
if ((string)deferredSnapshot.GetType().GetProperty("Phase")!.GetValue(deferredSnapshot)! != "Update waiting for restart" || !(bool)deferredSnapshot.GetType().GetProperty("Success")!.GetValue(deferredSnapshot)!) throw new Exception("Deferred update was reported as fully installed or failed");

// Validate nullable, decreasing-count and decreasing-elapsed payloads without relying on malformed base64 alone.
string Wire(object value) => "@@AHZIAEL_PROGRESS|" + Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(JsonSerializer.Serialize(value)));
progressType.GetMethod("BeginReceiver", flags)!.Invoke(null, null);
var valid = new { Phase="Backup", Detail="Checking", Warning="", History="", Backup=1, BackupChecked=2, Kept=0, Unchanged=0, Copied=0, Elapsed=TimeSpan.FromSeconds(2), Finished=false, Success=false };
var applyWire = progressType.GetMethod("TryApplyWire", flags)!;
if (!(bool)applyWire.Invoke(null, [Wire(valid)])!) throw new Exception("Valid baseline wire snapshot rejected");
var invalidNullDetail = new { valid.Phase, Detail=(string?)null, valid.Warning, valid.History, valid.Backup, valid.BackupChecked, valid.Kept, valid.Unchanged, valid.Copied, valid.Elapsed, valid.Finished, valid.Success };
var invalidNullWarning = new { valid.Phase, valid.Detail, Warning=(string?)null, valid.History, valid.Backup, valid.BackupChecked, valid.Kept, valid.Unchanged, valid.Copied, valid.Elapsed, valid.Finished, valid.Success };
var invalidNullHistory = new { valid.Phase, valid.Detail, valid.Warning, History=(string?)null, valid.Backup, valid.BackupChecked, valid.Kept, valid.Unchanged, valid.Copied, valid.Elapsed, valid.Finished, valid.Success };
var decreasing = new { valid.Phase, valid.Detail, valid.Warning, valid.History, Backup=0, BackupChecked=1, valid.Kept, valid.Unchanged, valid.Copied, Elapsed=TimeSpan.FromSeconds(1), valid.Finished, valid.Success };
if ((bool)applyWire.Invoke(null, [Wire(invalidNullDetail)])! || (bool)applyWire.Invoke(null, [Wire(invalidNullWarning)])! || (bool)applyWire.Invoke(null, [Wire(invalidNullHistory)])! || (bool)applyWire.Invoke(null, [Wire(decreasing)])!) throw new Exception("Null or decreasing snapshot was accepted");
Thread.Sleep(80);
var activeElapsed = (TimeSpan)progressType.GetMethod("Read", flags)!.Invoke(null, null)!.GetType().GetProperty("Elapsed")!.GetValue(progressType.GetMethod("Read", flags)!.Invoke(null, null)!)!;
if (activeElapsed <= TimeSpan.FromSeconds(2)) throw new Exception("Receiver elapsed did not advance from child time");
var terminal = new { Phase="Update finished", Detail="Installed", Warning="", History="", Backup=1, BackupChecked=2, Kept=0, Unchanged=0, Copied=0, Elapsed=TimeSpan.FromSeconds(3), Finished=true, Success=true };
if (!(bool)applyWire.Invoke(null, [Wire(terminal)])!) throw new Exception("Valid terminal snapshot rejected");
var exactElapsed = (TimeSpan)progressType.GetMethod("Read", flags)!.Invoke(null, null)!.GetType().GetProperty("Elapsed")!.GetValue(progressType.GetMethod("Read", flags)!.Invoke(null, null)!)!;
if (exactElapsed != TimeSpan.FromSeconds(3)) throw new Exception("Terminal elapsed did not preserve sender time");
Console.WriteLine("PASS: null/decreasing wire snapshots rejected, active elapsed advances, terminal elapsed is exact; deferred terminal remains distinct");
Console.WriteLine("PASS: separate success and failure publisher processes delivered truthful terminal snapshots; malformed events ignored");
progressType.GetMethod("BeginReceiver", flags)!.Invoke(null, null);

var root = Path.Combine(Path.GetTempPath(), "ahziael-progress-check-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(root);
try {
    progressType.GetMethod("BeginPublisher", flags)!.Invoke(null, null);
    var pending = Path.Combine(root, "Pending", "Server");
    var server = Path.Combine(root, "Server");
    Directory.CreateDirectory(Path.Combine(pending, "Config"));
    Directory.CreateDirectory(Path.Combine(server, "Config"));
    File.WriteAllText(Path.Combine(pending, "Config", "Imlight.ini"), "[Example]\nValue=default\n");
    File.WriteAllText(Path.Combine(server, "Config", "Imlight.ini"), "[Example]\nValue=personal\n");
    File.WriteAllText(Path.Combine(pending, "same.txt"), "same");
    File.WriteAllText(Path.Combine(server, "same.txt"), "same");
    File.WriteAllText(Path.Combine(pending, "new.txt"), "new");
    var options = optionsType.GetMethod("Parse", flags)!.Invoke(null, [new[] { "--dir", root }]);
    using var steps = (IDisposable) Activator.CreateInstance(stepsType, flags, null, [options], null)!;
    stepsType.GetMethod("InstallPendingServer", flags)!.Invoke(steps, null);
    var snapshot = progressType.GetMethod("Read", flags)!.Invoke(null, null)!;
    int Count(string name) => (int) snapshot.GetType().GetProperty(name)!.GetValue(snapshot)!;
    if (Count("Kept") != 1 || Count("Unchanged") != 1 || Count("Copied") != 1) throw new Exception($"Wrong counts: {snapshot}");
    if (!File.ReadAllText(Path.Combine(server, "Config", "Imlight.ini")).Contains("personal")) throw new Exception("Configuration was replaced");
    if (File.ReadAllText(Path.Combine(server, "new.txt")) != "new" || Directory.Exists(pending)) throw new Exception("Install or cleanup failed");
    if (File.Exists(Path.Combine(root, "Pending", "install-not-finished.txt"))) throw new Exception("Recovery mark remains after success");
    Console.WriteLine("PASS: real InstallPendingServer preserves config, counts completed decisions and cleans up");

    Directory.CreateDirectory(pending);
    File.WriteAllText(Path.Combine(pending, "blocked.txt"), "new");
    Directory.CreateDirectory(Path.Combine(server, "blocked.txt"));
    try {
        stepsType.GetMethod("InstallPendingServer", flags)!.Invoke(steps, null);
        throw new Exception("Expected copy failure");
    }
    catch (TargetInvocationException ex) when (ex.InnerException is IOException or UnauthorizedAccessException) { }
    if (!File.Exists(Path.Combine(root, "Pending", "install-not-finished.txt")) || !Directory.Exists(pending)) throw new Exception("Recovery information lost after copy failure");
    Console.WriteLine("PASS: copy failure retains recovery mark and prepared files");

    // Exercise the actual CLI handoff without a GUI or backup: version mismatch must fail before either.
    var selfUpdate = assembly.GetType("Imlight.Setup.SelfUpdate", true)!;
    var version = (Version) selfUpdate.GetProperty("CurrentVersion", flags)!.GetValue(null)!;
    if (version != new Version(0, 0, 0)) {
        var cliRoot = Path.Combine(root, "cli");
        var cliPending = Path.Combine(cliRoot, "Pending", "Server");
        Directory.CreateDirectory(cliPending);
        File.WriteAllText(Path.Combine(cliPending, "ahziael-version.txt"), "99.0.0");
        File.WriteAllText(Path.Combine(cliPending, "untouched.txt"), "fixture");
        var start = new System.Diagnostics.ProcessStartInfo("dotnet") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var arg in new[] { assembly.Location, "--apply-update", "--dir", cliRoot }) start.ArgumentList.Add(arg);
        using var process = System.Diagnostics.Process.Start(start)!;
        var output = process.StandardOutput.ReadToEnd() + process.StandardError.ReadToEnd();
        process.WaitForExit();
        if (process.ExitCode == 0 || !output.Contains("not", StringComparison.OrdinalIgnoreCase)) throw new Exception("CLI did not reject the mismatched build: " + output);
        if (!File.Exists(Path.Combine(cliPending, "untouched.txt")) || File.Exists(Path.Combine(cliRoot, "Pending", "install-not-finished.txt")) || File.Exists(Path.Combine(cliRoot, "update-in-progress.lock"))) throw new Exception("CLI mismatch changed files or left its lock held");
        Console.WriteLine("PASS: compiled --apply-update rejects a mismatched build and releases its lock");
    }
    else Console.WriteLine("SKIP: CLI version mismatch test requires -p:Version=1.2.3");
}
finally {
    progressType.GetMethod("Finish", flags)!.Invoke(null, [false, "Test complete.", null]);
    Directory.Delete(root, recursive: true);
}

// 20,000 decisions over more than 200ms stay at <=5 snapshots/second plus phase/terminal flushes.
progressType.GetMethod("BeginReceiver", flags)!.Invoke(null, null);
var burstStart = new System.Diagnostics.ProcessStartInfo("dotnet") { UseShellExecute=false, CreateNoWindow=true, RedirectStandardOutput=true, RedirectStandardError=true };
burstStart.ArgumentList.Add(Assembly.GetExecutingAssembly().Location); burstStart.ArgumentList.Add("--progress-burst");
using (var burst = System.Diagnostics.Process.Start(burstStart)!) {
    var lines = burst.StandardOutput.ReadToEnd().Split(["\r\n", "\n"], StringSplitOptions.RemoveEmptyEntries).Where(line => line.StartsWith("@@AHZIAEL_PROGRESS|", StringComparison.Ordinal)).ToArray();
    burst.WaitForExit();
    if (burst.ExitCode != 0 || lines.Length > 5) throw new Exception($"Burst publisher was not coalesced: {lines.Length} snapshots");
    foreach (var line in lines) progressType.GetMethod("TryApplyWire", flags)!.Invoke(null, [line]);
    var state = progressType.GetMethod("Read", flags)!.Invoke(null, null)!;
    if ((int)state.GetType().GetProperty("Copied")!.GetValue(state)! != 20000 || !(bool)state.GetType().GetProperty("Finished")!.GetValue(state)!) throw new Exception("Burst final counters or terminal state missing");
    Console.WriteLine($"PASS: 20,000 decisions were coalesced to {lines.Length} events with a final flush");
}

// The same window class is exercised on Avalonia's headless platform; no desktop window is created.
AppBuilder.Configure<TestApp>().UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false }).SetupWithoutStarting();
progressType.GetMethod("BeginPublisher", flags)!.Invoke(null, null);
progressType.GetMethod("Report", flags)!.Invoke(null, ["Backup", "Saving your settings."]);
var windowType = assembly.GetType("Imlight.Setup.InstallProgressWindow", true)!;
var window = (Window) Activator.CreateInstance(windowType, flags, null, [], null)!;
window.Show();
Dispatcher.UIThread.RunJobs();
if (!window.IsVisible) throw new Exception("Progress window did not show");
window.Close();
if (!window.IsVisible) throw new Exception("An active installation could be closed");
var controlType = assembly.GetType("Imlight.Setup.InstallProgressControl", true)!;
foreach (var state in new[] { ("idle", "Preparing", "Waiting for installation."), ("backup", "Backup", "Checking backup files."), ("copy", "Compare and copy", "Copying prepared files."), ("success", "Update finished", "The server update is installed."), ("failure", "Installation needs attention", "See setup-log.txt."), ("deferred", "Update waiting for restart", "Restart to apply program files.") }) {
    progressType.GetMethod("BeginPublisher", flags)!.Invoke(null, null);
    if (state.Item1 != "idle") {
        for (var i = 0; i < 12; i++) progressType.GetMethod("BackupChecked", flags)!.Invoke(null, null);
        progressType.GetMethod("BackupCount", flags)!.Invoke(null, [3]);
        for (var i = 0; i < 2; i++) progressType.GetMethod("CountKept", flags)!.Invoke(null, null);
        for (var i = 0; i < 4; i++) progressType.GetMethod("CountUnchanged", flags)!.Invoke(null, null);
        for (var i = 0; i < 5; i++) progressType.GetMethod("CountCopied", flags)!.Invoke(null, null);
    }
    if (state.Item1 is "success" or "failure" or "deferred") {
        progressType.GetMethod("Report", flags)!.Invoke(null, ["Backup", "Verified backup files."]);
        progressType.GetMethod("Report", flags)!.Invoke(null, ["Compare and copy", "Copying prepared files."]);
    } else progressType.GetMethod("Report", flags)!.Invoke(null, [state.Item2, state.Item3]);
    if (state.Item1 == "success") progressType.GetMethod("Finish", flags)!.Invoke(null, [true, state.Item3, null]);
    if (state.Item1 == "failure") {
        progressType.GetMethod("Warning", flags)!.Invoke(null, ["The update could not finish. Existing settings remain intact."]);
        progressType.GetMethod("Finish", flags)!.Invoke(null, [false, state.Item3, null]);
    }
    if (state.Item1 == "deferred") progressType.GetMethod("Finish", flags)!.Invoke(null, [true, state.Item3, state.Item2]);
    foreach (var size in new[] { new Size(900, 650), new Size(480, 400) }) {
        var host = new Window { Width = size.Width, Height = size.Height, Content = Activator.CreateInstance(controlType, flags, null, [], null) as Control };
        var metrics = (Panel)controlType.GetField("_metrics", flags)!.GetValue(host.Content)!;
        var labels = string.Join(" ", metrics.Children.OfType<Border>().SelectMany(b => ((StackPanel)b.Child!).Children.OfType<TextBlock>().Select(t => t.Text)));
        var steps = (Panel)controlType.GetField("_steps", flags)!.GetValue(host.Content)!;
        var stepLabels = string.Join(" ", steps.Children.OfType<TextBlock>().Select(t => t.Text));
        if (!labels.Contains("Verified") || !labels.Contains("Archived") || !labels.Contains("Kept") || !labels.Contains("Unchanged") || !labels.Contains("Copied") || (state.Item1 == "idle" ? !labels.Contains("Verified 0 Archived 0 Kept 0 Unchanged 0 Copied 0") : !labels.Contains("Verified 12 Archived 3 Kept 2 Unchanged 4 Copied 5")) || !stepLabels.Contains("Recovery") || !stepLabels.Contains("Backup") || !stepLabels.Contains("History and settings") || !stepLabels.Contains("Cleanup")) throw new Exception("Metric or phase labels missing: " + labels + " / " + stepLabels);
        assembly.GetType("Imlight.Setup.ManagerTheme", true)!.GetMethod("Apply", flags)!.Invoke(null, [host]);
        host.Show();
        Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick(2);
        T Field<T>(string name) => (T)controlType.GetField(name, flags)!.GetValue(host.Content)!;
        var finished = state.Item1 is "success" or "failure" or "deferred";
        var expectedPill = state.Item1 switch { "success" => "Update complete", "failure" => "Needs attention", "deferred" => "Restart required", _ => "Updating" };
        if (Field<TextBlock>("_phase").Text != state.Item2 || Field<TextBlock>("_statusPillText").Text != expectedPill || Field<Button>("_done").IsVisible != finished || Field<ProgressBar>("_bar").IsVisible == finished || !Field<ProgressBar>("_bar").IsIndeterminate) throw new Exception("Incorrect truthful phase/status presentation");
        if (Field<TextBlock>("_warning").IsVisible != (state.Item1 == "failure")) throw new Exception("Warning visibility does not reflect installer state");
        if (Field<Grid>("_metrics").ColumnDefinitions.Count != (size.Width < 580 ? 3 : 5)) throw new Exception("Metric ledger not responsive");
        var rows = Field<StackPanel>("_steps").Children.OfType<TextBlock>().Select(t => t.Text!).ToArray();
        if (state.Item1 == "backup" && !rows.Contains("\u2726   Backup")) throw new Exception("Active backup phase missing");
        if (finished && !rows.Contains("\u2713   Backup")) throw new Exception("Visited backup step missing");
        if (state.Item1 == "failure" && !rows.Contains("!   Compare and copy")) throw new Exception("Failed step not marked");
        var bus = Field<object>("_observatoryBus");
        long EventCount() => (long)bus.GetType().GetProperty("TotalEmittedCount", flags)!.GetValue(bus)!;
        var initial = EventCount();
        var refresh = controlType.GetMethod("Refresh", flags)!;
        refresh.Invoke(host.Content, null);
        if (initial < 1 || EventCount() != initial) throw new Exception("Repeated snapshot emitted a duplicate visual impulse");
        if (!finished && size.Width < 580) {
            var firstStep = Field<StackPanel>("_steps").Children[0];
            progressType.GetMethod("CountCopied", flags)!.Invoke(null, null);
            refresh.Invoke(host.Content, null);
            if (!ReferenceEquals(firstStep, Field<StackPanel>("_steps").Children[0])) throw new Exception("Counter-only update rebuilt phase rows");
            if (EventCount() != initial + 1) throw new Exception("Actual copy tick failed to emit one visual impulse");
        }
        if (finished && (bool)Field<object>("_installerBackdrop").GetType().GetProperty("IsMotionActive", flags)!.GetValue(Field<object>("_installerBackdrop"))!) throw new Exception("Terminal motion did not stop");
        Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick(2);
        if (size.Width < 580 && state.Item1 is "copy" or "failure" or "deferred" && Field<ScrollViewer>("_stepsScroll").Offset.Y <= 0) throw new Exception("Compact step list did not reveal active or failed phase");
        using var frame = host.CaptureRenderedFrame();
        if (frame is null || frame.PixelSize.Width <= 0 || frame.PixelSize.Height <= 0) throw new Exception("Headless render failed");
        var renderFolder = Path.Combine(AppContext.BaseDirectory, "install-progress-renders");
        Directory.CreateDirectory(renderFolder);
        frame.Save(Path.Combine(renderFolder, $"{state.Item1}-{(int)size.Width}.png"));
        if (state.Item1 == "copy" && size.Width < 580) {
            var beforePhase = EventCount();
            progressType.GetMethod("Report", flags)!.Invoke(null, ["Cleanup", "Removing temporary update files."]);
            refresh.Invoke(host.Content, null);
            if (EventCount() != beforePhase + 1 || Field<TextBlock>("_phase").Text != "Cleanup" || !Field<StackPanel>("_steps").Children.OfType<TextBlock>().Any(t => t.Text == "\u2726   Cleanup")) throw new Exception("Real phase change did not update presentation once");
            refresh.Invoke(host.Content, null);
            if (EventCount() != beforePhase + 1) throw new Exception("Repeated phase duplicated its visual impulse");
        }
        host.Close();
    }
}
Console.WriteLine("PASS: twelve themed headless renders, exact phase and warning state, real tick impulses, responsive metrics, terminal motion and close guard");

var motionType = assembly.GetType("Imlight.Setup.ManagerMotion", true)!;
var motionFolder = Path.Combine(Path.GetTempPath(), "installer-motion-check-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(motionFolder);
var motionMarker = Path.Combine(motionFolder, "reduced-motion.txt");
try {
    File.WriteAllText(motionMarker, "");
    motionType.GetMethod("Load", flags)!.Invoke(null, [motionFolder]);
    progressType.GetMethod("BeginPublisher", flags)!.Invoke(null, null);
    var reduced = (Control)Activator.CreateInstance(controlType, flags, null, [], null)!;
    var reducedHost = new Window { Width = 900, Height = 650, Content = reduced };
    reducedHost.Show();
    Dispatcher.UIThread.RunJobs();
    var reducedBackdrop = controlType.GetField("_installerBackdrop", flags)!.GetValue(reduced)!;
    if ((bool)reducedBackdrop.GetType().GetProperty("IsMotionActive", flags)!.GetValue(reducedBackdrop)!) throw new Exception("Reduced-motion preference did not disable decorative backdrop");
    var reducedPhase = (TextBlock)controlType.GetField("_phase", flags)!.GetValue(reduced)!;
    if (reducedPhase.Opacity != 1 || reducedPhase.RenderTransform is not null) throw new Exception("Reduced-motion preference did not disable phase entrance");
    reducedHost.Close();
    Console.WriteLine("PASS: standalone installer respects the persisted reduced-motion preference");
}
finally {
    File.Delete(motionMarker);
    Directory.Delete(motionFolder);
    motionType.GetMethod("Load", flags)!.Invoke(null, [motionFolder]);
}
public sealed class TestApp : Application {
    public override void Initialize() => Styles.Add(new FluentTheme());
}
