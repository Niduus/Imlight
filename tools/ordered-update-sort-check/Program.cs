using System.Collections.Concurrent;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Imlight.Setup;

int checks = 0;
void Check(bool passed, string label) {
    if (!passed) {
        throw new InvalidOperationException(label);
    }
    Console.WriteLine("PASS " + label);
    checks++;
}
void Throws<T>(Action action, string label) where T : Exception {
    try {
        action();
    }
    catch (T) {
        Check(true, label);
        return;
    }
    throw new InvalidOperationException(label);
}

// Direct production helper controls: an ordered fixed-size result, a hard worker limit, serial fallback and cancellation.
var seen = new int[OrderedReadChecks.MAX_BATCH];
int active = 0, peak = 0;
var bits = OrderedReadChecks.Run(seen.Length, 500, index => {
    var concurrent = Interlocked.Increment(ref active);
    int before;
    do {
        before = Volatile.Read(ref peak);
    } while (concurrent > before && Interlocked.CompareExchange(ref peak, concurrent, before) != before);
    try {
        Thread.Sleep(1);
        Interlocked.Increment(ref seen[index]);
        return index % 5 == 0;
    }
    finally {
        Interlocked.Decrement(ref active);
    }
}, CancellationToken.None);
Check(seen.All(v => v == 1) && bits.Select((v, i) => v == (i % 5 == 0)).All(v => v), "bounded helper keeps exact order despite worker completion order");
Check(peak >= 1 && peak <= OrderedReadChecks.MAX_WORKERS && active == 0, $"hard worker cap, observed peak={peak}, no workers left");
foreach (var (count, workers) in new[] { (16, 4), (64, 1), (0, 4) }) {
    var serial = new List<int>();
    int owner = Environment.CurrentManagedThreadId;
    OrderedReadChecks.Run(count, workers, i => {
        if (Environment.CurrentManagedThreadId != owner) throw new Exception("small/serial work escaped the caller");
        serial.Add(i);
        return false;
    }, CancellationToken.None);
    Check(serial.SequenceEqual(Enumerable.Range(0, count)), $"serial/empty fallback count={count}, workers={workers}");
}
Throws<ArgumentOutOfRangeException>(() => OrderedReadChecks.Run(257, 4, _ => false, CancellationToken.None), "unbounded input rejected");
var replay = new ConcurrentQueue<int>();
int injected = 0;
var afterFallback = OrderedReadChecks.Run(64, 4, i => {
    replay.Enqueue(i);
    if (i == 11 && Interlocked.Exchange(ref injected, 1) == 0) throw new IOException("transient fixture");
    return i % 2 == 0;
}, CancellationToken.None);
Check(injected == 1 && replay.TakeLast(64).SequenceEqual(Enumerable.Range(0, 64)) && afterFallback.Select((v,i) => v == (i % 2 == 0)).All(v => v), "unexpected worker failure joins and replays whole batch in order");
try {
    OrderedReadChecks.Run(64, 4, i => i is 17 or 28 ? throw new InvalidOperationException("failure-" + i) : false, CancellationToken.None);
    throw new Exception("persistent worker failure not surfaced");
}
catch (InvalidOperationException ex) when (ex.Message == "failure-17") {
    Check(true, "persistent error surfaces first original serial exception");
}
using (var stopped = new CancellationTokenSource()) {
    stopped.Cancel();
    Throws<OperationCanceledException>(() => OrderedReadChecks.Run(64, 4, _ => throw new Exception("pre-cancelled check ran"), stopped.Token), "pre-cancelled batch never checks");
}
using (var stopped = new CancellationTokenSource()) {
    active = 0;
    Throws<OperationCanceledException>(() => OrderedReadChecks.Run(256, 4, i => {
        Interlocked.Increment(ref active);
        try {
            if (i == 7) stopped.Cancel();
            Thread.Sleep(2);
            return false;
        }
        finally {
            Interlocked.Decrement(ref active);
        }
    }, stopped.Token), "mid-batch cancellation propagates");
    Check(active == 0, "all worker reads have joined on cancellation");
}

if (args.Length < 2) {
    Console.WriteLine($"TOTAL {checks} helper controls passed. For compiled controls pass baseline and candidate manager DLL paths; use --benchmark for the 21k fixture.");
    return;
}
var qa = new ManagerApi(args[0]);
var candidate = new ManagerApi(args[1]);
Check(qa.SortCore is null && candidate.SortCore is not null, "actual compiled QA baseline and candidate distinct");
var fixture = Path.Combine(AppContext.BaseDirectory, "sort-fixture-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(fixture);
static string At(string root, string path) => Path.Combine(root, path.Replace('/', Path.DirectorySeparatorChar));
static void Put(string root, string path, string content) => PutBytes(root, path, Encoding.UTF8.GetBytes(content));
static void PutBytes(string root, string path, byte[] content) {
    var file = At(root, path);
    Directory.CreateDirectory(Path.GetDirectoryName(file)!);
    File.WriteAllBytes(file, content);
}
static string Read(string root, string path) => File.ReadAllText(At(root, path));
static string Digest(string s) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(s)),0,16);
static Dictionary<string,string> Tree(string root) => Directory.EnumerateFiles(root,"*",SearchOption.AllDirectories)
    .ToDictionary(file => Path.GetRelativePath(root,file).Replace('\\','/'), file => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file))));
static bool EqualTree(Dictionary<string,string> first, Dictionary<string,string> second) => first.Count == second.Count && first.All(k => second.TryGetValue(k.Key,out var v) && v == k.Value);
static string SortSnapshot(ManagerApi api, string build, string server, int? workers = null, CancellationToken token = default) => api.Snapshot(build,server,workers,token);
var oldTime = new DateTime(2020,1,2,3,4,5,DateTimeKind.Utc);
try {
    var sb = Path.Combine(fixture,"sort-build"); var ss=Path.Combine(fixture,"sort-server");
    foreach (var p in new[]{"ahziael-version.txt","server-source-commit.txt","Config/Imlight.ini"}) {
        Put(sb,p,"new"); Put(ss,p,"old");
    }
    Put(sb,"program.bin","new"); Put(ss,"program.bin","old");
    Put(sb,"same.exe","same"); Put(ss,"same.exe","same");
    Put(sb,"missing.dll","x");
    for(int i=0;i<530;i++) {
        var path=$"spiraldb-extra/{(i < 270 ? "QuestTemplates" : "OtherData")}/{i:D4}.json";
        Put(sb,path,"aa");
        if (i % 11 != 0) Put(ss,path,i%13==0 ? "bb" : "aa");
        File.SetLastWriteTimeUtc(At(sb,path),oldTime);
        if (File.Exists(At(ss,path))) File.SetLastWriteTimeUtc(At(ss,path),oldTime);
    }
    var beforeBuild=Tree(sb); var beforeServer=Tree(ss);
    var expected=SortSnapshot(qa,sb,ss);
    foreach(int workers in new[]{1,2,4,128}) Check(SortSnapshot(candidate,sb,ss,workers)==expected,$"actual ordered Sort same categories/paths/order at workers={workers}");
    Check(SortSnapshot(candidate,sb,ss)==expected,"production Sort same ordered result as QA");
    Check(expected.Contains("program.bin") && expected.Contains("missing.dll") && !expected.Contains("same.exe") && !expected.Contains("Imlight.ini") && !expected.Contains("ahziael-version.txt"),"actual program/stamp/config classification unchanged");
    Check(EqualTree(beforeBuild,Tree(sb)) && EqualTree(beforeServer,Tree(ss)) && File.GetLastWriteTimeUtc(At(ss,"spiraldb-extra/QuestTemplates/0001.json"))==oldTime,"actual Sort never changes bytes or mtime");
    using (var stopped = new CancellationTokenSource()) {
        stopped.Cancel();
        try {
            SortSnapshot(candidate,sb,ss,4,stopped.Token);
            throw new Exception("cancelled Sort returned normally");
        }
        catch (TargetInvocationException ex) when (ex.InnerException is OperationCanceledException) {
            Check(true,"actual Sort cancellation propagates without partial result");
        }
    }
    if (OperatingSystem.IsWindows()) {
        using (var locked = new FileStream(At(ss,"spiraldb-extra/QuestTemplates/0001.json"),FileMode.Open,FileAccess.ReadWrite,FileShare.None)) {
            var lockedSort=SortSnapshot(candidate,sb,ss);
            Check(lockedSort==SortSnapshot(qa,sb,ss) && lockedSort.Contains("0001.json"),"actual locked data mismatch is conservative and matches QA");
        }
        Check(SortSnapshot(candidate,sb,ss)==expected,"actual Sort retry rechecks file after lock release");
    }

    // Actual pending installer controls: classify, then change a target AFTER Sort. No classification is ever used
    // as permission to overwrite; the real installer applies current shipped-history/custom/deletion checks.
    var roots=new[]{Path.Combine(fixture,"install-qa"),Path.Combine(fixture,"install-candidate")};
    var apis=new[]{qa,candidate};
    static string Server(string root)=>Path.Combine(root,"Server");
    static string Pending(string root)=>Path.Combine(root,"Pending","Server");
    static void Prepare(string root,string version) {
        var pending=Pending(root);
        Put(pending,"Config/Imlight.ini","[Fixture]\nvalue=default\nadded=true\n");
        Put(pending,"program.dll","program-same");
        Put(pending,"spiraldb-extra/QuestTemplates/historical.json","history-"+version);
        Put(pending,"spiraldb-extra/QuestTemplates/custom.json","custom-"+version);
        Put(pending,"spiraldb-extra/QuestTemplates/deleted.json","deleted-"+version);
        Put(pending,"spiraldb-extra/QuestTemplates/post-sort.json","unchanged");
        Put(pending,"spiraldb-extra/ZoneObjects/edited.json","incoming area");
        Put(pending,"spiraldb-extra/DropOdds.json","new odds");
        for(int i=0;i<300;i++) Put(pending,$"spiraldb-extra/QuestTemplates/f{i:D4}.json","unchanged");
        Put(root,"Pending/server-waits-for-restart.txt","wait");
    }
    for(int i=0;i<roots.Length;i++) {
        var root=roots[i]; var server=Server(root);
        Put(server,"Config/Imlight.ini","[Fixture]\nvalue=operator\n");
        Put(server,"program.dll","program-same");
        Put(server,"spiraldb-extra/QuestTemplates/historical.json","history-old");
        Put(server,"spiraldb-extra/QuestTemplates/custom.json","operator custom");
        Put(server,"spiraldb-extra/QuestTemplates/post-sort.json","unchanged");
        Put(server,"spiraldb-extra/ZoneObjects/edited.json","{\"EditedInManager\":true}");
        Put(server,"spiraldb-extra/DropOdds.json","operator odds");
        var history=new Dictionary<string,List<string>> {
            ["spiraldb-extra/QuestTemplates/historical.json"]=[Digest("history-old")],
            ["spiraldb-extra/QuestTemplates/custom.json"]=[Digest("custom-old")],
            ["spiraldb-extra/QuestTemplates/deleted.json"]=[Digest("deleted-old")],
            ["spiraldb-extra/QuestTemplates/post-sort.json"]=[Digest("unchanged")],
        };
        for(int n=0;n<300;n++) {
            var path=$"spiraldb-extra/QuestTemplates/f{n:D4}.json";
            Put(server,path,"unchanged"); File.SetLastWriteTimeUtc(At(server,path),oldTime); history[path]=[Digest("unchanged")];
        }
        Put(server,"spiraldb-extra-shipped.json",JsonSerializer.Serialize(history));
        Prepare(root,"new");
        Check(!SortSnapshot(apis[i],Pending(root),server).Contains("post-sort.json"),"unchanged target was absent from prior Sort result");
        Put(server,"spiraldb-extra/QuestTemplates/post-sort.json","operator edited after Sort");
        apis[i].Install(root);
        Check(Read(server,"spiraldb-extra/QuestTemplates/post-sort.json")=="operator edited after Sort" && Read(server,"spiraldb-extra/QuestTemplates/custom.json")=="operator custom" && !File.Exists(At(server,"spiraldb-extra/QuestTemplates/deleted.json")),"actual install rechecks and preserves post-Sort/custom edits and deleted data");
        Check(Read(server,"spiraldb-extra/DropOdds.json")=="operator odds" && Read(server,"spiraldb-extra/ZoneObjects/edited.json")=="{\"EditedInManager\":true}" && apis[i].GetConfig(At(server,"Config/Imlight.ini"),"Fixture","value")=="operator" && apis[i].GetConfig(At(server,"Config/Imlight.ini"),"Fixture","added")=="true","actual installed protection and config merge unchanged");
        Check(Read(server,"spiraldb-extra/QuestTemplates/historical.json")=="history-new" && File.GetLastWriteTimeUtc(At(server,"spiraldb-extra/QuestTemplates/f0000.json"))==oldTime,"actual historical update installed and identical file mtime preserved");
        Check(!Directory.Exists(Pending(root)) && !File.Exists(At(root,"Pending/install-not-finished.txt")),"actual pending cleanup unchanged");
    }
    Check(EqualTree(Tree(roots[0]),Tree(roots[1])),"actual complete installed tree and shipped manifest byte-identical");
    if (OperatingSystem.IsWindows()) {
        foreach(var root in roots) Prepare(root,"retry");
        for(int i=0;i<roots.Length;i++) {
            var root=roots[i]; var server=Server(root); var h=Read(server,"spiraldb-extra-shipped.json");
            using(var locked=new FileStream(At(server,"spiraldb-extra/QuestTemplates/historical.json"),FileMode.Open,FileAccess.ReadWrite,FileShare.None)) {
                try {
                    apis[i].Install(root);
                    throw new Exception("locked install did not fail");
                }
                catch(TargetInvocationException ex) when(ex.InnerException is IOException or UnauthorizedAccessException) {
                    Check(true,"actual lock failure propagated");
                }
            }
            Check(Read(server,"spiraldb-extra-shipped.json")==h && Directory.Exists(Pending(root)) && Read(root,"Pending/install-not-finished.txt")==Path.GetFullPath(Pending(root)),"actual interrupted install retains previous manifest and pending target");
            apis[i].Install(root);
            Check(!Directory.Exists(Pending(root)) && !File.Exists(At(root,"Pending/install-not-finished.txt")),"actual retry completes and clears unfinished marker");
        }
        Check(EqualTree(Tree(roots[0]),Tree(roots[1])),"actual retry installed tree and manifest byte-identical");
    }

    // Also exercise the actual selective-copy consumer of Sort (no running server is needed for this fixture).
    var liveRoots = new[]{Path.Combine(fixture,"selective-qa"),Path.Combine(fixture,"selective-candidate")};
    for(int i=0;i<liveRoots.Length;i++) {
        var root=liveRoots[i];var server=Server(root);var pending=Pending(root);
        Put(server,"program.dll","program-old");Put(pending,"program.dll","program-new");
        var liveHistory = new Dictionary<string,List<string>>();
        foreach(string name in new[]{"keep-edit","keep-deletion","apply"}) {
            var rel=$"spiraldb-extra/QuestTemplates/{name}.json";
            Put(server,rel,"old");Put(pending,rel,"new");liveHistory[rel]=[Digest("old")];
        }
        Put(server,"spiraldb-extra-shipped.json",JsonSerializer.Serialize(liveHistory));
        var sort=apis[i].Result(pending,server,null,CancellationToken.None);
        // The already computed changed-file classification is not permission to overwrite these new custom states.
        Put(server,"spiraldb-extra/QuestTemplates/keep-edit.json","operator edited after classification");
        File.Delete(At(server,"spiraldb-extra/QuestTemplates/keep-deletion.json"));
        apis[i].InstallData(root,sort);
        Check(Read(server,"spiraldb-extra/QuestTemplates/keep-edit.json")=="operator edited after classification" && !File.Exists(At(server,"spiraldb-extra/QuestTemplates/keep-deletion.json")),"actual selective Sort consumer rechecks post-classification edit/delete protection");
        Check(Read(server,"spiraldb-extra/QuestTemplates/apply.json")=="new" && Read(server,"program.dll")=="program-old" && Directory.Exists(pending),"actual selective install applies data, not program or pending cleanup");
    }
    Check(EqualTree(Tree(liveRoots[0]),Tree(liveRoots[1])),"actual selective-install trees and history byte-identical");

    if (args.Contains("--benchmark")) {
        // Realistic count (21k) of small synthetic files, 2/4-worker classification; no game assets.
        var build=Path.Combine(fixture,"bench-build"); var server=Path.Combine(fixture,"bench-server");
        var rng=new Random(9421); long bytes=0; const int count=21000;
        Put(build,"program.bin","same"); Put(server,"program.bin","same");
        for(int i=0;i<count;i++) {
            var path=$"spiraldb-extra/{(i % 2 == 0 ? "QuestTemplates" : "OtherData")}/{i/300:D2}/{i:D5}.json";
            var data=new byte[96+rng.Next(4000)]; rng.NextBytes(data); bytes+=data.Length;
            PutBytes(build,path,data);
            if(i%149!=0) { if(i%59==0)data[^1]^=1; PutBytes(server,path,data); }
        }
        Console.WriteLine($"BENCH fixture={count} small files; source bytes={bytes}; actual compiled Sort; same immutable synthetic trees; warm-cache interleaved runs");
        var reference=SortSnapshot(qa,build,server);
        // Alternating ordering provides a comparable warm-cache sequence; no claim about cold storage.
        foreach(var (label,api,workers) in new[]{("QA",qa,(int?)null),("candidate-auto",candidate,(int?)null),("candidate-auto",candidate,(int?)null),("QA",qa,(int?)null),("candidate-serial",candidate,(int?)1),("candidate-2",candidate,(int?)2)}) {
            var watch=Stopwatch.StartNew();var result=SortSnapshot(api,build,server,workers);watch.Stop();
            Check(result==reference,$"realistic fixture exact ordered categories {label}");
            Console.WriteLine($"BENCH {label} {watch.Elapsed.TotalMilliseconds:F1} ms");
        }
    }
    Console.WriteLine($"TOTAL {checks} controls passed");
}
finally {
    // Remove only this newly generated, literal fixture root beneath the check's own bin directory.
    var full=Path.GetFullPath(fixture); var parent=Path.GetFullPath(AppContext.BaseDirectory).TrimEnd(Path.DirectorySeparatorChar)+Path.DirectorySeparatorChar;
    if(!full.StartsWith(parent,StringComparison.OrdinalIgnoreCase) || !Path.GetFileName(full).StartsWith("sort-fixture-",StringComparison.Ordinal))throw new IOException("fixture escaped test directory");
    Directory.Delete(full,true);
}

sealed class ManagerApi {
    private const BindingFlags Flags=BindingFlags.Instance|BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic;
    private readonly Assembly _assembly;
    private readonly MethodInfo _sort;
    internal MethodInfo? SortCore { get; }
    internal ManagerApi(string path) {
        var absolute=Path.GetFullPath(path);
        _assembly=new ManagerLoadContext(absolute).LoadFromAssemblyPath(absolute);
        var type=_assembly.GetType("Imlight.Setup.ServerUpdate",true)!;
        _sort=type.GetMethod("Sort",Flags,null,[typeof(string),typeof(string)],null)!;
        SortCore=type.GetMethod("SortCore",Flags);
    }
    internal string Snapshot(string build,string server,int? workers,CancellationToken token) {
        var result=Result(build,server,workers,token);
        var properties=new[]{"Program","LiveData","LaterData"};
        return string.Join("\n",properties.Select(p=>$"{p}:"+string.Join("\n",(IEnumerable<string>)result.GetType().GetProperty(p,Flags)!.GetValue(result)!)));
    }
    internal object Result(string build,string server,int? workers,CancellationToken token)
        => workers is null?_sort.Invoke(null,[build,server])!:SortCore!.Invoke(null,[build,server,workers.Value,token])!;
    internal string? GetConfig(string file,string section,string key)
        => (string?)_assembly.GetType("Imlight.Setup.IniFile",true)!.GetMethod("Get",Flags)!.Invoke(null,[file,section,key]);
    internal void Install(string root) => InvokeInstaller(root,"InstallPendingServer",null);
    internal void InstallData(string root,object sort) => InvokeInstaller(root,"InstallDataNow",[sort]);
    private void InvokeInstaller(string root,string method, object?[]? parameters) {
        // Construct only fixture options; do not query real install locations or invoke Program.Main/lifecycle.
        var type=_assembly.GetType("Imlight.Setup.SetupOptions",true)!;
        var options=RuntimeHelpers.GetUninitializedObject(type);
        type.GetProperty("InstallFolder",Flags)!.SetValue(options,root);
        if((string?)type.GetProperty("ServerFolder",Flags)!.GetValue(options)!=Path.Combine(root,"Server"))throw new InvalidOperationException("install escaped fixture");
        var stepsType=_assembly.GetType("Imlight.Setup.SetupSteps",true)!;
        using var steps=(IDisposable)Activator.CreateInstance(stepsType,Flags,null,[options],null)!;
        stepsType.GetMethod(method,Flags)!.Invoke(steps,parameters);
    }
}
sealed class ManagerLoadContext(string mainPath):AssemblyLoadContext(isCollectible:true) {
    private readonly AssemblyDependencyResolver _resolver=new(mainPath);
    protected override Assembly? Load(AssemblyName name) {
        var path=_resolver.ResolveAssemblyToPath(name);
        return path is null?null:LoadFromAssemblyPath(path);
    }
}
