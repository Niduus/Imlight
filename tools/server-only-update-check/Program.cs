using System;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using System.Linq;

// Use the compiled manager itself, not a duplicate implementation. All install and identity fixtures are synthetic.
var assembly = Assembly.Load("ImlightManager");
Type TypeOf(string name) => assembly.GetType("Imlight.Setup." + name, throwOnError: true)!;
const BindingFlags Flags = BindingFlags.Static | BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
object? Invoke(string type, string method, object? instance, params object?[] args) => TypeOf(type).GetMethod(method, Flags)!.Invoke(instance, args);
object? Id(string method, params object?[] args) => Invoke("ServerOnlyUpdate", method, null, args);
void Check(bool okay, string description) {
    if (!okay) throw new Exception(description);
    Console.WriteLine("PASS " + description);
}
var root = Path.Combine(Path.GetTempPath(), "imlight-server-only-check-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(root);
try {
    var manager = Path.Combine(root, "Imlight.exe");
    File.WriteAllText(manager, "image-one");
    var hash = (string?)Id("Fingerprint", root, manager);
    Check(hash?.Length == 64, "exact manager image fingerprint");
    Check(Id("Fingerprint", root, Path.Combine(root, "other.exe")) is null, "different executable path rejected");
    Id("Clear", root); // before Pending exists
    Directory.CreateDirectory(Path.Combine(root, "Pending"));
    string ticket = Guid.NewGuid().ToString("N") + ":" + hash;
    Check((bool)Id("Valid", ticket)! && !(bool)Id("Valid", "bogus")!, "ticket syntax validated");
    Check((bool)Id("Record", root, ticket, manager)! && (bool)Id("Matches", root, ticket, manager)!, "prepared ticket roundtrip");
    var other = Guid.NewGuid().ToString("N") + ":" + hash;
    Check(!(bool)Id("Matches", root, other, manager)!, "same-version other prepare rejected");
    File.WriteAllText(manager, "image-two");
    Check(!(bool)Id("Matches", root, ticket, manager)!, "same-length replaced executable rejected");
    File.WriteAllText(manager, "image-one");
    if (OperatingSystem.IsWindows()) {
        using (var held = (FileStream?)Id("HoldImage", root, ticket, manager)) {
            Check(held is not null, "verified manager image held while installing");
            bool denied = false;
            try { File.WriteAllText(manager, "other"); } catch (IOException) { denied = true; }
            Check(denied, "image replacement blocked while held");
        }
    }
    Id("Clear", root);
    Check(!(bool)Id("Matches", root, ticket, manager)!, "consumed ticket cannot be used twice");
    using (var transition = (FileStream?)Id("TryTakeServerTransition", root)) {
        Check(transition is not null && Id("TryTakeServerTransition", root) is null, "managed start and install mutually exclusive");
    }
    using (var transition = (FileStream?)Id("TryTakeServerTransition", root)) {
        Check(transition is not null, "transition released after operation ends");
    }
    Check(!(bool)Id("RequiresManagerRefresh", "Imlight.CoreLib.dll")!
        && !(bool)Id("RequiresManagerRefresh", "live-patches/baseline/Imlight.CoreLib.dll")!
        && (bool)Id("RequiresManagerRefresh", "spiraldb-extra/Quests/q.json")!
        && (bool)Id("RequiresManagerRefresh", "Config/Imlight.ini")!
        && (bool)Id("RequiresManagerRefresh", "unknown/file.dll")!, "only known uncached server program paths avoid reopen");

    // Construct SetupOptions without reading any registered/global install; only this fixture is populated.
    object Options(bool keepOpen = false) {
        var type = TypeOf("SetupOptions");
        var options = RuntimeHelpers.GetUninitializedObject(type);
        void Set(string property, object? value) => type.GetField("<" + property + ">k__BackingField", Flags)!.SetValue(options, value);
        Set("InstallFolder", root);
        Set("Repository", "Niduus/Imlight");
        Set("Branch", "quality-assurance");
        if (keepOpen) { Set("KeepManagerOpen", true); Set("ServerOnlyTicket", ticket); }
        return options;
    }
    var server = Path.Combine(root, "Server");
    var pending = Path.Combine(root, "Pending", "Server");
    string FileAt(string dir, string rel) => Path.Combine(dir, rel.Replace('/', Path.DirectorySeparatorChar));
    void Put(string dir, string rel, string value) {
        var path = FileAt(dir, rel);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, value);
    }
    string Read(string dir, string rel) => File.ReadAllText(FileAt(dir, rel));
    bool Install() {
        using var steps = (IDisposable)Activator.CreateInstance(TypeOf("SetupSteps"), Flags, null, [Options()], null)!;
        return (bool)Invoke("SetupSteps", "InstallPendingServer", steps)!;
    }
    void Prepare(string binary, string shippedData, string deletion, string config) {
        Put(pending, "Imlight.CoreLib.dll", binary);
        Put(pending, "spiraldb-extra/Quests/a.json", shippedData);
        Put(pending, "spiraldb-extra/Quests/b.json", deletion);
        Put(pending, "Config/Imlight.ini", config);
        Put(pending, "ahziael-version.txt", "0.0.0");
    }
    const string Config = "[Fixture]\nvalue=operator\n";
    Put(server, "Config/Imlight.ini", Config);
    Put(server, "Imlight.CoreLib.dll", "old");
    Put(server, "spiraldb-extra/Quests/a.json", "shipped1");
    Put(server, "spiraldb-extra/Quests/b.json", "b1");
    Prepare("new", "shipped1", "b1", "[Fixture]\nvalue=default\n");
    Check(!Install() && Read(server, "Imlight.CoreLib.dll") == "new" && Read(server, "Config/Imlight.ini") == Config
        && !Directory.Exists(pending), "real pending installation of only server code keeps manager and config");
    Check(!File.Exists(Path.Combine(root, "Pending", "install-not-finished.txt")), "successful install clears interruption mark");
    Prepare("new2", "shipped2", "b2", Config);
    Check(Install() && Read(server, "spiraldb-extra/Quests/a.json") == "shipped2", "real changed shipped data requests manager reopen");
    Put(server, "spiraldb-extra/Quests/a.json", "own-edit");
    File.Delete(FileAt(server, "spiraldb-extra/Quests/b.json"));
    Prepare("new3", "shipped3", "b3", Config);
    Check(!Install() && Read(server, "spiraldb-extra/Quests/a.json") == "own-edit"
        && !File.Exists(FileAt(server, "spiraldb-extra/Quests/b.json")), "custom edit and deletion protected without unnecessary reopen");
    Prepare("new4", "shipped4", "b4", "[Fixture]\nvalue=default\nadded=true\n");
    Check(Install() && (string?)Invoke("IniFile", "Get", null, FileAt(server, "Config/Imlight.ini"), "Fixture", "added") == "true"
        && (string?)Invoke("IniFile", "Get", null, FileAt(server, "Config/Imlight.ini"), "Fixture", "value") == "operator", "merged settings request reopen while preserving operator value");
    Prepare("not-installed", "shipped5", "b5", Config);
    var invalid = (Task<int>)Invoke("Program", "ApplyUpdateAsync", null, Options(keepOpen: true))!;
    Check(await invalid == 4 && Read(server, "Imlight.CoreLib.dll") == "new4" && Directory.Exists(pending)
        && !File.Exists(Path.Combine(root, "update-in-progress.lock")), "actual installer rejects unmatched identity before server mutation and releases lock");
    if (OperatingSystem.IsWindows()) {
        int backupCalls = 0;
        string Backup(string folder) {
            if (folder != root) throw new Exception("backup escaped fixture");
            backupCalls++;
            Put(root, "fixture-backup.txt", Read(server, "Imlight.CoreLib.dll"));
            return FileAt(root, "fixture-backup.txt");
        }
        Prepare("new5", "shipped5", "b5", Config);
        Check((bool)Id("Record", root, ticket, manager)!, "record ticket for actual install core");
        var core = (Task<int>)Invoke("Program", "ApplyUpdateCoreAsync", null, Options(keepOpen: true), manager, (Func<string,string>)Backup)!;
        Check(await core == 0 && backupCalls == 1 && Read(root, "fixture-backup.txt") == "new4"
            && Read(server, "Imlight.CoreLib.dll") == "new5" && !Directory.Exists(pending)
            && !(bool)Id("Matches", root, ticket, manager)! && !File.Exists(Path.Combine(root, "update-in-progress.lock")),
            "actual apply core keeps manager open, calls backup before mutation, consumes ticket and clears lock");
        Prepare("new6", "shipped6", "b6", "[Fixture]\nvalue=default\nadded=true\nnext=1\n");
        Check((bool)Id("Record", root, ticket, manager)!, "record ticket for data refresh core");
        core = (Task<int>)Invoke("Program", "ApplyUpdateCoreAsync", null, Options(keepOpen: true), manager, (Func<string,string>)Backup)!;
        Check(await core == 5 && backupCalls == 2 && Read(server, "Imlight.CoreLib.dll") == "new6"
            && !Directory.Exists(pending), "actual apply core returns only reopen signal for changed settings after successful install");
        Check(!await (Task<bool>)Invoke("Program", "WaitForWindowExitAsync", null, Environment.ProcessId)!, "reopen rejects waiting on itself");
    }
}
finally {
    // This is exclusively the fresh random fixture above, never an existing installation.
    Directory.Delete(root, recursive: true);
}
