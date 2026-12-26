using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using System.Reflection;

var assembly = Assembly.Load("ImlightManager");
var optionsType = assembly.GetType("Imlight.Setup.SetupOptions", true)!;
var stepsType = assembly.GetType("Imlight.Setup.SetupSteps", true)!;
var progressType = assembly.GetType("Imlight.Setup.InstallProgress", true)!;
var flags = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
var root = Path.Combine(Path.GetTempPath(), "ahziael-progress-check-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(root);
try {
    progressType.GetField("s_enabled", flags)!.SetValue(null, true);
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
    progressType.GetField("s_enabled", flags)!.SetValue(null, false);
    Directory.Delete(root, recursive: true);
}

// The same window class is exercised on Avalonia's headless platform; no desktop window is created.
AppBuilder.Configure<TestApp>().UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false }).SetupWithoutStarting();
progressType.GetField("s_enabled", flags)!.SetValue(null, true);
progressType.GetMethod("Report", flags)!.Invoke(null, ["Backup", "Saving your settings."]);
var windowType = assembly.GetType("Imlight.Setup.InstallProgressWindow", true)!;
var window = (Window) Activator.CreateInstance(windowType, flags, null, [], null)!;
window.Show();
Dispatcher.UIThread.RunJobs();
if (!window.IsVisible) throw new Exception("Progress window did not show");
window.Close();
if (!window.IsVisible) throw new Exception("An active installation could be closed");
foreach (var size in new[] { new Size(900, 650), new Size(480, 400) }) {
    window.Width = size.Width;
    window.Height = size.Height;
    Dispatcher.UIThread.RunJobs();
    using var frame = window.CaptureRenderedFrame();
    if (frame is null || frame.PixelSize.Width <= 0 || frame.PixelSize.Height <= 0) throw new Exception("Headless render failed");
}
progressType.GetMethod("Finish", flags)!.Invoke(null, [false, "Test failure"]);
windowType.GetMethod("Refresh", flags)!.Invoke(window, null);
window.Close();
if (window.IsVisible) throw new Exception("Finished window could not close");
Console.WriteLine("PASS: headless window renders at wide and minimum sizes and rejects close until finished");

public sealed class TestApp : Application {
    public override void Initialize() => Styles.Add(new FluentTheme());
}
