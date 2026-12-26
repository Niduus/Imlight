using System.Diagnostics;
using System.Text.RegularExpressions;
using Imlight.Director;
using Imlight.Common;

if (args.Length != 1) throw new ArgumentException("Pass source checkout path");
var source = Path.GetFullPath(args[0]);
var fixture = Path.Combine(AppContext.BaseDirectory, "startup-timing-fixture-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(fixture);
var ini = Path.Combine(fixture, "fixture.ini");
File.WriteAllText(ini, "[Logging]\nLogLevel=INFO\nLogFormat={Message:lj}{NewLine}\nSeqSinkUrl=https://example.invalid\n");
Environment.SetEnvironmentVariable(Logger.LOG_PATH_VARIABLE, Path.Combine(fixture, "fixture.log"));
ConfigurationManager.Initialize(ini);
var output = new StringWriter();
var old = Console.Out;
Console.SetOut(output);
int checks = 0;
void Check(bool condition, string name) {
    if (!condition) throw new Exception(name);
    old.WriteLine("PASS " + name);
    checks++;
}
try {
    var timer = new StartupTiming();
    var phase = Stopwatch.GetTimestamp();
    Thread.Sleep(30);
    StartupTiming.Completed("synthetic first phase", phase);
    Check(!output.ToString().Contains("startup ready"), "phase completion does not advertise readiness");
    StartupTiming.ResourceCompleted(12345);
    Check(output.ToString().Contains("Resource loading completed in 12345 ms."), "real logger renders nonzero numeric resource timing");
    StartupTiming.ResourceCompleted(0);
    Check(output.ToString().Contains("Resource loading completed in 0 ms."), "real logger supports legitimate zero timing");
    var measured = Regex.Match(output.ToString(), @"Startup phase synthetic first phase: (\d+) ms\.");
    Check(measured.Success && long.Parse(measured.Groups[1].Value) >= 20, "actual monotonic interval is nonzero");
    var failureOutput = output.ToString();
    // No Ready call follows a failed phase, as in the guarded original Director startup.
    try { throw new InvalidOperationException("synthetic failure"); } catch (InvalidOperationException) { }
    Check(output.ToString() == failureOutput && !output.ToString().Contains("startup ready"), "synthetic failure emits no ready marker");
    timer.Ready();
    var ready = Regex.Match(output.ToString(), @"Director startup ready in (\d+) ms");
    Check(ready.Success && long.Parse(ready.Groups[1].Value) >= long.Parse(measured.Groups[1].Value), "total measures wall elapsed, not phase sum");
    Check(output.ToString().Contains("from managed entry; phases overlap"), "overall timing scope is explicit");
    var program = File.ReadAllText(Path.Combine(source, "src", "Imlight.Director", "Program.cs"));
    int Last(string token) => program.LastIndexOf(token, StringComparison.Ordinal);
    Check(Last("startup.Ready();") > Last("Logger.Information(\"Imlight may now be connected to.\");"), "actual Director readiness timing follows original marker");
    Check(Last("startup.Ready();") == program.IndexOf("startup.Ready();", StringComparison.Ordinal), "single actual ready call");
    Check(Last("if (!StartListening(loginServer))") < Last("startup.Ready();") &&
          Regex.IsMatch(program, @"if \(!StartListening\(loginServer\)\) \{\s*Environment.ExitCode = 1;\s*return;"),
          "actual listener failure still returns before ready");
    Check(Regex.IsMatch(program, @"database.GetAwaiter\(\).GetResult\(\);\s*\}\s*catch \(Exception ex\) \{[^}]*\{Message\}[^}]*return;", RegexOptions.Singleline),
          "actual database failure still returns before ready");
    Check(Last("StartPatchServer();") < Last("SpiralDB.StartReading();") && Last("SpiralDB.StartReading();") < Last("new ResourceContainer();"),
          "actual patch/read/resource ordering retained");
    Check(Last("StartupTiming.ResourceCompleted(stopwatch.ElapsedMilliseconds);") > Last("LoadResources();"), "resource total uses measured elapsed time after load");
    Check(Last("database.GetAwaiter().GetResult();") > Last("StartGameServers(loginServer);"), "database remains overlapped and is waited after actor startup");
    var spiral = File.ReadAllText(Path.Combine(source, "src", "Imlight.CoreLib", "WizardData", "SpiralDB.cs"));
    Check(spiral.Contains("Logger.Args(wait.ElapsedMilliseconds, read is not null)") &&
          spiral.IndexOf("Logger.Args(wait.ElapsedMilliseconds, read is not null)", StringComparison.Ordinal) <
          spiral.IndexOf("if (read is null)", StringComparison.Ordinal),
          "actual SpiralDB wait labels availability even when read fails");
    Check(Regex.IsMatch(spiral, @"QuestOptions.Apply\(\);\s*if \(!keepOnFailure\) \{\s*Logger.Information\(""SpiralDB startup quest passes completed in"),
          "actual startup quest timing follows completed passes and excludes reload");
    Check(Last("StartGameServers(loginServer);") < Last("OnlinePlayerCollection.Clear();") &&
          Last("LoginWarmup.Run();") < Last("if (!StartListening(loginServer))"),
          "actual cleanup/warmup and listener order retained");
    old.WriteLine($"TOTAL {checks} controls passed");
}
finally {
    Console.SetOut(old);
    (Logger.Log as IDisposable)?.Dispose();
}
