using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading.Tasks;

// Synthetic child used to exercise the real BuildServerAsync staging/fresh-install orchestration.
// This does NOT compile a server or start one; no game or client inputs are used.
if (args.Length > 0 && args[0] == "publish") {
    var index = Array.IndexOf(args, "-o");
    if (index < 0 || index == args.Length - 1) return 2;
    var dest = Path.GetFullPath(args[index + 1]);
    Directory.CreateDirectory(Path.Combine(dest, "Config"));
    Directory.CreateDirectory(Path.Combine(dest, "spiraldb-extra", "Quests"));
    File.WriteAllText(Path.Combine(dest, "Config", "Imlight.ini"), "[Fixture]\nvalue=default\n");
    File.WriteAllText(Path.Combine(dest, "Imlight.CoreLib.dll"), "fixture-publish");
    File.WriteAllText(Path.Combine(dest, "spiraldb-extra", "Quests", "fixture.json"), "{\"fixture\":true}");
    return 0;
}

const BindingFlags Flags = BindingFlags.Static | BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
var assembly = Assembly.Load("ImlightManager");
Type TypeOf(string name) => assembly.GetType("Imlight.Setup." + name, throwOnError: true)!;
object? Invoke(string type, string method, object? instance, params object?[] parameters) => TypeOf(type).GetMethod(method, Flags)!.Invoke(instance, parameters);
void Check(bool okay, string name) {
    if (!okay) throw new Exception(name);
    Console.WriteLine("PASS " + name);
}
string At(string folder, string relative) => Path.Combine(folder, relative.Replace('/', Path.DirectorySeparatorChar));
void Put(string folder, string relative, string content) {
    var path = At(folder, relative);
    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
    File.WriteAllText(path, content);
}
string Read(string folder, string relative) => File.ReadAllText(At(folder, relative));
string Root() {
    var path = Path.Combine(Path.GetTempPath(), "imlight-install-timing-check-" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(path);
    return path;
}
void Cleanup(string root) {
    // Only a fresh fixture of our own. No installed Imlight directories are accepted.
    if (!Path.GetFullPath(root).StartsWith(Path.Combine(Path.GetTempPath(), "imlight-install-timing-check-"), StringComparison.OrdinalIgnoreCase))
        throw new Exception("fixture containment failure");
    Directory.Delete(root, recursive: true);
}
object Options(string root, string? built = null) {
    // Avoid SetupOptions' default-install lookup. Only the synthetic install is populated.
    var type = TypeOf("SetupOptions");
    var options = RuntimeHelpers.GetUninitializedObject(type);
    void Set(string property, object? value) => type.GetField("<" + property + ">k__BackingField", Flags)!.SetValue(options, value);
    Set("InstallFolder", root);
    Set("Repository", "Niduus/Imlight");
    Set("Branch", "quality-assurance");
    Set("BuiltServer", built);
    return options;
}
IDisposable Steps(string root, string? built = null) => (IDisposable)Activator.CreateInstance(TypeOf("SetupSteps"), Flags, null, [Options(root, built)], null)!;
IDisposable TakeLock(string root) => (IDisposable)(Invoke("UpdateLock", "TryTake", null, root, "Synthetic installer test") ?? throw new Exception("test lock unavailable"));
void OpenLog(string root) {
    if (!(bool)Invoke("SetupLog", "Open", null, root)!) throw new Exception("test log unavailable");
}
void CloseLog() => Invoke("SetupLog", "Close", null);
string[] Log(string root) => File.ReadLines(At(root, "setup-log.txt")).Where(l => l.TrimStart().StartsWith("Install timing:", StringComparison.Ordinal)).Select(l => l.Trim()).ToArray();
void Timed(string[] log, string phase, bool success = true) => Check(log.Any(l => l.StartsWith("Install timing: " + phase + " = ", StringComparison.Ordinal)
    && l.EndsWith(success ? "(completed)." : "(failed).", StringComparison.Ordinal)), "timing " + phase + (success ? " completed" : " failed"));
void Install(string root) {
    using var held = TakeLock(root);
    using var steps = Steps(root);
    Invoke("SetupSteps", "InstallPendingServer", steps);
}
void Prepare(string root, string program, string data, string config = "[Fixture]\nvalue=default\n") {
    var pending = At(root, "Pending/Server");
    Put(pending, "Imlight.CoreLib.dll", program);
    Put(pending, "spiraldb-extra/Quests/a.json", data);
    Put(pending, "Config/Imlight.ini", config);
    Put(pending, "ahziael-version.txt", "0.0.0");
}
void WaitMark(string root) => Put(root, "Pending/server-waits-for-restart.txt", "0.0.0");
void CompleteMarkers(string root) => Check(!Directory.Exists(At(root, "Pending/Server"))
    && !File.Exists(At(root, "Pending/install-not-finished.txt")) && !File.Exists(At(root, "Pending/server-waits-for-restart.txt")), "completed staging and markers cleaned");
async Task FakeBuild(string root, bool toPending) {
    Directory.CreateDirectory(At(root, "Source"));
    using var held = TakeLock(root);
    using var steps = Steps(root);
    var exe = Environment.ProcessPath ?? throw new Exception("test apphost unavailable");
    if (Path.GetFileNameWithoutExtension(exe).Equals("dotnet", StringComparison.OrdinalIgnoreCase)) throw new Exception("run via dotnet run (apphost), not dotnet DLL");
    await (Task)Invoke("SetupSteps", "BuildServerAsync", steps, exe, toPending)!;
}

if (args.Length == 2 && args[0] == "--benchmark" && int.TryParse(args[1], out var count) && count is >= 1000 and <= 24000) {
    var root = Root();
    try {
        var server = At(root, "Server"); var pending = At(root, "Pending/Server");
        var history = new SortedDictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
        var setup = Stopwatch.StartNew(); long bytes = 0;
        for (var i = 0; i < count; i++) {
            // Thousands of non-game synthetic data files, with realistic small-file fanout and 2-12 KiB contents.
            var relative = $"spiraldb-extra/Quests/folder-{i / 100:D4}/item-{i:D5}.json";
            var old = System.Text.Encoding.UTF8.GetBytes("{\"fixture\":" + i + ",\"value\":\"" + new string((char)('a' + i%26), 2048 + i%10240) + "\"}");
            var newBytes = i % 100 == 0 ? System.Text.Encoding.UTF8.GetBytes("{\"new\":" + i + "}") : old;
            Directory.CreateDirectory(Path.GetDirectoryName(At(server,relative))!);
            Directory.CreateDirectory(Path.GetDirectoryName(At(pending,relative))!);
            File.WriteAllBytes(At(server,relative), old);
            File.WriteAllBytes(At(pending,relative), newBytes);
            history.Add(relative,[Convert.ToHexString(SHA256.HashData(old),0,16)]);
            bytes += old.Length;
            if (i % 137 == 0 && i % 100 != 0) File.WriteAllText(At(server,relative), "{\"local\":true}");
            if (i % 149 == 0 && i % 100 != 0 && i % 137 != 0) File.Delete(At(server,relative));
        }
        Put(server, "spiraldb-extra-shipped.json", JsonSerializer.Serialize(history));
        Put(server,"Config/Imlight.ini","[Fixture]\nvalue=operator\n");
        Put(pending,"Config/Imlight.ini","[Fixture]\nvalue=default\nnew=true\n");
        Put(server,"Imlight.CoreLib.dll","old"); Put(pending,"Imlight.CoreLib.dll","new");
        Put(pending,"ahziael-version.txt","0.0.0"); WaitMark(root);
        Console.WriteLine($"FIXTURE files={count} original_bytes={bytes} setup_ms={setup.ElapsedMilliseconds}");
        OpenLog(root);
        var total=Stopwatch.StartNew();
        try { Install(root); }
        finally { CloseLog(); }
        total.Stop();
        Console.WriteLine($"BENCHMARK total_ms={total.ElapsedMilliseconds}");
        foreach(var line in Log(root)) Console.WriteLine(line);
        CompleteMarkers(root);
        Check(Read(server,"Imlight.CoreLib.dll")=="new" && Read(server,"spiraldb-extra/Quests/folder-0000/item-00000.json")=="{\"new\":0}","benchmark changed files installed");
        Check(Read(server,"spiraldb-extra/Quests/folder-0001/item-00137.json")=="{\"local\":true}" && !File.Exists(At(server,"spiraldb-extra/Quests/folder-0001/item-00149.json")),"benchmark customization and deletion preserved");
    }
    finally { Cleanup(root); }
    return 0;
}

var fixture = Root();
var marker = Path.Combine(AppContext.BaseDirectory, "imlight-install.json");
// Resolve SetupOptions.Parse in FinishInterruptedInstall against the test apphost's own folder, not any registered
// user installation. The fixture --dir then overrides it explicitly.
if (File.Exists(marker)) throw new Exception("unexpected test apphost marker");
File.WriteAllText(marker,"{}");
try {
    OpenLog(fixture);
    var timing = TypeOf("InstallTiming").GetMethods(Flags).Single(m => m.Name=="Measure" && !m.IsGenericMethod);
    var markerError = new IOException("fixture failure");
    try { timing.Invoke(null,["test failure",(Action)(() => throw markerError)]); throw new Exception("expected failure"); }
    catch (TargetInvocationException ex) { Check(ReferenceEquals(ex.InnerException,markerError),"timing preserves original exception"); }
    await (Task)Invoke("InstallTiming","MeasureAsync",null,"test async",(Func<Task>)(() => Task.CompletedTask))!;
    try {
        await (Task)Invoke("InstallTiming","MeasureAsync",null,"test async failure",(Func<Task>)(() => Task.FromException(markerError)))!;
        throw new Exception("expected async failure");
    }
    catch (IOException ex) { Check(ReferenceEquals(ex,markerError),"async timing preserves original exception"); }
    CloseLog();
    Timed(Log(fixture),"test failure",false); Timed(Log(fixture),"test async"); Timed(Log(fixture),"test async failure",false);
    var server=At(fixture,"Server");
    Prepare(fixture,"program1","first"); WaitMark(fixture);
    Put(server,"Config/Imlight.ini","[Fixture]\nvalue=operator\n");
    OpenLog(fixture); try { Install(fixture); } finally { CloseLog(); }
    CompleteMarkers(fixture);
    Check(Read(server,"Imlight.CoreLib.dll")=="program1" && Read(server,"Config/Imlight.ini").Contains("value=operator"),"pending install preserves config and copies program");
    var log=Log(fixture);
    foreach (var phase in new[]{ "load shipped history", "compare/copy server files", "save shipped history", "merge configuration", "clear completed install marker", "cleanup pending build", "clear server waiting marker" }) Timed(log,phase);
    Check(log.ToList().FindIndex(l=>l.Contains("clear completed install marker")) < log.ToList().FindIndex(l=>l.Contains("cleanup pending build")),"existing marker-before-cleanup order reported");
    Put(server,"spiraldb-extra/Quests/a.json","operator-edit");
    Prepare(fixture,"program2","second","[Fixture]\nvalue=default\nadded=fixture\n"); WaitMark(fixture);
    Put(At(fixture,"Pending/Server"),"blocked.dat","content"); Directory.CreateDirectory(At(server,"blocked.dat"));
    OpenLog(fixture);
    try { try { Install(fixture); throw new Exception("expected copy error"); } catch(TargetInvocationException ex) when(ex.InnerException is IOException or UnauthorizedAccessException) { } }
    finally { CloseLog(); }
    Check(Read(fixture,"Pending/install-not-finished.txt")==Path.GetFullPath(At(fixture,"Pending/Server")) && Directory.Exists(At(fixture,"Pending/Server")),"copy failure preserves recovery marker and staging");
    Timed(Log(fixture),"compare/copy server files",false);
    Check(!Log(fixture).Any(l=>l.Contains("cleanup pending build")),"failed copy never reaches cleanup");
    Directory.Delete(At(server,"blocked.dat")); // generated empty fixture directory
    OpenLog(fixture);
    try { using var held=TakeLock(fixture); var repaired=Invoke("SetupSteps","FinishInterruptedInstall",null,fixture); Check(repaired is string,"actual interrupted recovery completed"); }
    finally { CloseLog(); }
    CompleteMarkers(fixture); Timed(Log(fixture),"cleanup recovered build");
    Check(Read(server,"blocked.dat")=="content" && Read(server,"spiraldb-extra/Quests/a.json")=="operator-edit" && Read(server,"Config/Imlight.ini").Contains("added"),"recovery preserves customized data and merges config");
    Check(Read(server,"spiraldb-extra-shipped.json").Contains(Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes("second")),0,16)),"recovery retains shipped version history");
    if(OperatingSystem.IsWindows()) {
        Prepare(fixture,"program3","third"); WaitMark(fixture);
        var pending=At(fixture,"Pending/Server");
        using(var locked=File.Open(At(pending,"Imlight.CoreLib.dll"),FileMode.Open,FileAccess.Read,FileShare.Read)) {
            OpenLog(fixture);
            try { try { Install(fixture); throw new Exception("expected locked cleanup error"); } catch(TargetInvocationException ex) when(ex.InnerException is IOException or UnauthorizedAccessException) { } }
            finally { CloseLog(); }
            Timed(Log(fixture),"cleanup pending build",false);
            Check(Read(server,"Imlight.CoreLib.dll")=="program3" && Read(server,"spiraldb-extra/Quests/a.json")=="operator-edit","cleanup failure occurs only after installed contents are intact");
            Console.WriteLine($"LOCKED CLEANUP marker state: waiting={File.Exists(At(fixture,"Pending/server-waits-for-restart.txt"))}, unfinished={File.Exists(At(fixture,"Pending/install-not-finished.txt"))}");
        }
    }
    // Deliberately seed an old pending build even on platforms without Windows delete-sharing semantics.
    Prepare(fixture,"stale","old-pending"); WaitMark(fixture);
    OpenLog(fixture); try { await FakeBuild(fixture,true); } finally { CloseLog(); }
    Timed(Log(fixture),"replace earlier pending build"); Timed(Log(fixture),"stage pending build");
    var stagingLog=Log(fixture).ToList();
    Check(stagingLog.FindIndex(l=>l.Contains("replace earlier pending build")) < stagingLog.FindIndex(l=>l.Contains("stage pending build")),"old pending cleanup precedes staging new build");
    Check(!File.Exists(At(fixture,"Pending/server-waits-for-restart.txt")) && Read(At(fixture,"Pending/Server"),"Imlight.CoreLib.dll")=="fixture-publish","new prepare replaces old pending and clears waiting marker before staging");
    Check(Read(server,"Imlight.CoreLib.dll") != "fixture-publish","prepare never changes installed server");
    OpenLog(fixture); try { await FakeBuild(fixture,false); } finally { CloseLog(); }
    Timed(Log(fixture),"cleanup fresh build"); Timed(Log(fixture),"cleanup older pending build");
    CompleteMarkers(fixture);
    Check(Read(server,"Imlight.CoreLib.dll")=="fixture-publish" && !Directory.Exists(At(fixture,"Build")),"fresh build install execution and cleanup verified");
    var built=At(fixture,"external-server"); Put(built,"Imlight.CoreLib.dll","untouched");
    Prepare(fixture,"unused","unused");
    OpenLog(fixture); try { using var steps=Steps(fixture,built); Invoke("SetupSteps","InstallPendingServer",steps); } finally { CloseLog(); }
    Check(Read(built,"Imlight.CoreLib.dll")=="untouched" && Directory.Exists(At(fixture,"Pending/Server")) && Log(fixture).Length==0,"run-in-place path remains untouched and unprofiled");
}
finally { File.Delete(marker); Cleanup(fixture); }
return 0;
