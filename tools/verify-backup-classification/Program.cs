using System.Diagnostics;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.Loader;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

int passed=0;
void Check(bool condition,string label) {
    if(!condition) throw new InvalidOperationException(label);
    Console.WriteLine("PASS "+label); passed++;
}
static string At(string root,string name)=>Path.Combine(root,name.Replace('/',Path.DirectorySeparatorChar));
static void Put(string root,string name,string value)=>PutBytes(root,name,Encoding.UTF8.GetBytes(value));
static void PutBytes(string root,string name,byte[] value){var file=At(root,name);Directory.CreateDirectory(Path.GetDirectoryName(file)!);File.WriteAllBytes(file,value);}
static string Digest(byte[] bytes)=>Convert.ToHexString(SHA256.HashData(bytes),0,16);
static string DigestText(string value)=>Digest(Encoding.UTF8.GetBytes(value));
static string Text(byte[] value)=>Encoding.UTF8.GetString(value).TrimStart('\uFEFF');
static (string Name,byte[] Bytes)[] Entries(string file){using var zip=ZipFile.OpenRead(file);return zip.Entries.Select(entry=>{using var from=entry.Open();using var ms=new MemoryStream();from.CopyTo(ms);return (entry.FullName,ms.ToArray());}).ToArray();}
static bool Equivalent((string Name,byte[] Bytes)[] a,(string Name,byte[] Bytes)[] b) {
    if(a.Length!=b.Length)return false;
    for(int i=0;i<a.Length;i++){
        if(a[i].Name!=b[i].Name)return false;
        if(a[i].Name=="What is in this backup.txt"){
            // Date on the first line is the only allowed content difference; counts and database wording must match.
            var x=Text(a[i].Bytes);var y=Text(b[i].Bytes);if(x[(x.IndexOf('\n')+1)..]!=y[(y.IndexOf('\n')+1)..])return false;
        }else if(!a[i].Bytes.AsSpan().SequenceEqual(b[i].Bytes))return false;
    }
    return true;
}
if(args.Length<2)throw new ArgumentException("Pass serial and candidate manager DLLs with fixture-only MakeCore seam.");
var qa=new BackupApi(args[0]);var candidate=new BackupApi(args[1]);
Check(qa.ExtraType is null && candidate.ExtraType is not null,"compiled serial baseline seam and candidate distinct");
var root=Path.Combine(AppContext.BaseDirectory,"backup-fixture-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);
string Dest(string name){var path=Path.Combine(root,name);Directory.CreateDirectory(path);return path;}
var install=Dest("install");var server=At(install,"Server");var db=At(install,"ImlightEmbeddedDatabase");
static void SetupSmall(string install,string server,string db) {
    Put(install,"settings.json","app settings");Put(install,"Favorites/favs.json","app favorites");Put(install,"Source/ignored.txt","discard source");Put(install,"Game files/discard.txt","discard game cache");Put(install,"Logs/log.txt","discard logs");Put(install,"Imlight.exe","binary");Put(install,".hidden","hidden");Put(install,"leftover.part","unfinished");
    Put(server,"Config/Imlight.ini","[Fixture]\nvalue=custom\n");Put(server,"events.json","event data");Put(server,"program.dll","not saved");Put(server,"appsettings.json","not saved");
    Put(db,"data/account.bin","synthetic account");Put(db,"data/character.bin","synthetic character");
    var history=new Dictionary<string,List<string>>(StringComparer.OrdinalIgnoreCase){
        ["spiraldb-extra/QuestTemplates/historical.json"]=[DigestText("old"),DigestText("new")],
        ["spiraldb-extra/QuestTemplates/current.json"]=[DigestText("shipped")],
        ["spiraldb-extra/QuestTemplates/modified.json"]=[DigestText("old")],
        ["spiraldb-extra/QuestTemplates/deleted.json"]=[DigestText("old deleted")],
    };
    Put(server,"spiraldb-extra/QuestTemplates/historical.json","old");Put(server,"spiraldb-extra/QuestTemplates/current.json","shipped");Put(server,"spiraldb-extra/QuestTemplates/modified.json","operator modified");Put(server,"spiraldb-extra/QuestTemplates/unrecognized.json","operator new");
    for(int i=0;i<96;i++){
        var path=$"spiraldb-extra/ZoneObjects/{i:D3}.json";var value=$"known-{i}";history[path]=[DigestText(value)];Put(server,path,i%11==0?"custom-"+i:value);
    }
    Put(server,"spiraldb-extra-shipped.json",JsonSerializer.Serialize(history));
}
try{
    SetupSmall(install,server,db);
    string Run(BackupApi api,string folder,bool withDb,string kind="Before update",int workers=4)=>api.Make(install,kind,server,db,withDb,folder,workers,root);
    foreach(bool withDb in new[]{false,true}) {
        string a=Run(qa,Dest("serial-"+withDb),withDb);string b=Run(candidate,Dest("parallel-"+withDb),withDb);
        var x=Entries(a);var y=Entries(b);
        Check(Equivalent(x,y),$"actual backup order and entry bytes except date match QA, database={withDb}");
        var names=y.Select(e=>e.Name).ToHashSet();
        Check(names.Contains("Ahziael/settings.json")&&names.Contains("Ahziael/Favorites/favs.json")&&!names.Any(n=>n.Contains("ignored")||n.Contains("discard")||n.EndsWith(".exe")||n.EndsWith(".part")||n.EndsWith(".hidden")),"app exclusions unchanged");
        Check(names.Contains("Server/spiraldb-extra/QuestTemplates/modified.json")&&names.Contains("Server/spiraldb-extra/QuestTemplates/unrecognized.json")&&!names.Contains("Server/spiraldb-extra/QuestTemplates/historical.json")&&!names.Contains("Server/spiraldb-extra/QuestTemplates/current.json")&&!names.Any(n=>n.EndsWith("deleted.json")),"historical/current hashes omitted, custom/unrecognized backed up, deleted history remains absent");
        Check(names.Contains("Server/Config/Imlight.ini")&&names.Contains("Server/events.json")&&names.Contains("Server/spiraldb-extra-shipped.json"),"server config/save/history unchanged");
        Check(names.Any(n=>n.StartsWith("Database/"))==withDb&&!names.Any(n=>n.StartsWith("Ahziael/ImlightEmbeddedDatabase/")),"DB inclusion flag and skip from app unchanged");
        Check(File.Exists(a)&&File.Exists(b)&&!File.Exists(b+".part"),"atomic finished archive and no part");
    }
    string serialDaily=Run(qa,Dest("daily-qa"),false,"Daily");string candidateDaily=Run(candidate,Dest("daily-candidate"),false,"Daily");
    Check(Equivalent(Entries(serialDaily),Entries(candidateDaily)),"actual daily backup remains serial with equivalent contents");
    // A missing or unreadable ledger deliberately backs up all extant extra files, with no history assumption.
    var ledger=At(server,"spiraldb-extra-shipped.json");var savedLedger=File.ReadAllBytes(ledger);File.Delete(ledger);
    var unknownQa=Entries(Run(qa,Dest("unknown-qa"),false));var unknownNew=Entries(Run(candidate,Dest("unknown-new"),false));
    Check(Equivalent(unknownQa,unknownNew)&&unknownNew.Any(e=>e.Name.EndsWith("historical.json")),"missing history falls back to original backup all policy");
    File.WriteAllBytes(ledger,savedLedger);
    if(OperatingSystem.IsWindows()) {
        var known=At(server,"spiraldb-extra/QuestTemplates/current.json");
        using(var held=candidate.Check(known,"spiraldb-extra/QuestTemplates/current.json",server)) {
            Check(held is not null && !candidate.IsOwn(held),"known shipped bytes classified with real held matching path");
            var blocked=false;try{using var write=new FileStream(known,FileMode.Open,FileAccess.Write,FileShare.ReadWrite|FileShare.Delete);}catch(IOException){blocked=true;}
            Check(blocked,"held comparison denies concurrent write before omission decision");
            blocked=false;try{Directory.Move(Path.GetDirectoryName(known)!,Path.GetDirectoryName(known)!+"-moved");}catch(IOException){blocked=true;}
            Check(blocked,"held comparison denies parent rename before omission decision");
        }
        Put(server,"spiraldb-extra/QuestTemplates/current.json","edited after decision");
        using(var held=candidate.Check(known,"spiraldb-extra/QuestTemplates/current.json",server)) {
            Check(held is not null&&candidate.IsOwn(held),"next comparison rechecks changed bytes, no cached omission");
            var stream=candidate.Stream(held!);using var ms=new MemoryStream();stream.CopyTo(ms);Check(Text(ms.ToArray())=="edited after decision","held custom stream is the exact selected content");
        }
        Put(server,"spiraldb-extra/QuestTemplates/current.json","shipped");
        string unknown=At(server,"spiraldb-extra/QuestTemplates/unrecognized.json");
        using(var locked=new FileStream(unknown,FileMode.Open,FileAccess.ReadWrite,FileShare.None)){
            var a=Entries(Run(qa,Dest("locked-unknown-qa"),false));var b=Entries(Run(candidate,Dest("locked-unknown-new"),false));
            Check(Equivalent(a,b)&&!b.Any(e=>e.Name.EndsWith("unrecognized.json")),"locked unknown skipped as original Add policy");
        }
        foreach(var (api,name) in new[]{(qa,"qa"),(candidate,"candidate")}){
            var folder=Dest("fail-"+name);Put(folder,"Ahziael backup 2020-01-01 00-00-00 - Daily.zip","prior fixture backup");
            bool failed=false;
            using(var locked=new FileStream(known,FileMode.Open,FileAccess.ReadWrite,FileShare.None)){
                try{Run(api,folder,false);}catch(TargetInvocationException ex) when(ex.InnerException is IOException or UnauthorizedAccessException){failed=true;}
            }
            Check(failed,"persistent known-file lock aborts backup as baseline");
            Check(!Directory.EnumerateFiles(folder,"*.part").Any()&&Directory.EnumerateFiles(folder,"*.zip").Count()==1&&File.ReadAllText(At(folder,"Ahziael backup 2020-01-01 00-00-00 - Daily.zip"))=="prior fixture backup","failed backup removes own part and preserves prior backup");
            // All queued handles must have been joined/disposed; retry and write access succeed.
            foreach(var file in Directory.EnumerateFiles(At(server,"spiraldb-extra"),"*",SearchOption.AllDirectories))using(var write=new FileStream(file,FileMode.Open,FileAccess.Write,FileShare.ReadWrite|FileShare.Delete)){}
            Check(File.Exists(Run(api,Dest("retry-"+name),false)),"all handles released and lock retry succeeds");
        }
    }
    if(OperatingSystem.IsWindows()) {
        var forced=Dest("forced-window");var extra=At(forced,"spiraldb-extra");
        var h=new Dictionary<string,List<string>>();
        for(int i=0;i<32;i++){
            var rel=$"spiraldb-extra/{i:D3}.json";h[rel]=[DigestText("shipped")];Put(forced,rel,"custom-"+i);
        }
        Put(forced,"spiraldb-extra-shipped.json",JsonSerializer.Serialize(h));
        var ordered=Directory.EnumerateFiles(extra,"*",SearchOption.AllDirectories).Select(path=>Path.GetRelativePath(forced,path).Replace('\\','/')).ToArray();
        var observed=new List<string>();int heldCount=0;int caller=Environment.CurrentManagedThreadId;
        candidate.ForceAdd(forced,extra,999,(file,rel,stream)=>{
            if(Environment.CurrentManagedThreadId!=caller)throw new Exception("ZIP callback left calling thread");
            observed.Add(rel);
            if(stream is not null){heldCount++;using var read=new StreamReader(stream,Encoding.UTF8,leaveOpen:true);Check(read.ReadToEnd()==File.ReadAllText(file),"actual held custom bytes delivered to serial consumer");}
            // Other queued handles were released before this custom entry could spend time compressing.
            foreach(var later in Directory.EnumerateFiles(extra).Where(p=>p!=file))using(var write=new FileStream(later,FileMode.Open,FileAccess.Write,FileShare.ReadWrite|FileShare.Delete)){}
        });
        Check(observed.SequenceEqual(ordered)&&heldCount>0&&heldCount<observed.Count,"actual forced bounded path selected held and replayed files in original order, released unrelated handles");
        var failed=false;var lockedFile=At(forced,ordered[5]);observed.Clear();
        using(var locked=new FileStream(lockedFile,FileMode.Open,FileAccess.ReadWrite,FileShare.None)){
            try{candidate.ForceAdd(forced,extra,4,(file,rel,stream)=>observed.Add(rel));}
            catch(TargetInvocationException ex) when(ex.InnerException is IOException or UnauthorizedAccessException){failed=true;}
        }
        Check(failed&&observed.SequenceEqual(ordered.Take(5)),"actual lock in forced path replays in original order then raises original failure");
        foreach(var file in Directory.EnumerateFiles(extra))using(var write=new FileStream(file,FileMode.Open,FileAccess.Write,FileShare.ReadWrite|FileShare.Delete)){}
        observed.Clear();candidate.ForceAdd(forced,extra,4,(file,rel,stream)=>observed.Add(rel));
        Check(observed.SequenceEqual(ordered),"actual forced-path failure releases every handle, retry preserves order");
    }
    // Actual private-folder retention uses the same production prune logic; unrelated/manual backups and fresh parts stay.
    foreach(var (api,name) in new[]{(qa,"qa"),(candidate,"candidate")}){
        var folder=Dest("retention-"+name);
        foreach(var kind in new[]{"Daily","Before update","Before restore"})for(int i=1;i<=9;i++)Put(folder,$"Ahziael backup 2020-01-{i:D2} 00-00-00 - {kind}.zip","fixture");
        Put(folder,"Ahziael backup 2020-01-01 00-00-00 - Saved by you.zip","manual");Put(folder,"Ahziael backup 2020-01-01 00-00-00 - Before uninstall.zip","uninstall");
        Put(folder,"Ahziael backup stale.part","stale");File.SetLastWriteTime(At(folder,"Ahziael backup stale.part"),DateTime.Now.AddHours(-2));Put(folder,"Ahziael backup fresh.part","fresh");
        Run(api,folder,false);
        Check(Directory.EnumerateFiles(folder,"* - Daily.zip").Count()==7&&Directory.EnumerateFiles(folder,"* - Before restore.zip").Count()==7&&Directory.EnumerateFiles(folder,"* - Before update*.zip").Count()==7,"automatic retention remains seven per kind");
        Check(File.Exists(At(folder,"Ahziael backup 2020-01-01 00-00-00 - Saved by you.zip"))&&File.Exists(At(folder,"Ahziael backup 2020-01-01 00-00-00 - Before uninstall.zip"))&&!File.Exists(At(folder,"Ahziael backup stale.part"))&&File.Exists(At(folder,"Ahziael backup fresh.part")),"manual/uninstall retention, stale vs fresh parts unchanged");
    }
    if(args.Contains("--benchmark")){
        var bi=Dest("bench-install");var bs=At(bi,"Server");var bd=At(bi,"Database");
        const int count=21186;var rng=new Random(17739);long bytes=0;
        var history=new Dictionary<string,List<string>>(StringComparer.OrdinalIgnoreCase);
        for(int i=0;i<count;i++){
            var rel=$"spiraldb-extra/QuestTemplates/{i/300:D2}/{i:D5}.json";
            var data=new byte[100+rng.Next(4000)];rng.NextBytes(data);bytes+=data.Length;
            history[rel]=[Digest(data)];if(i%177==0)data[^1]^=1;PutBytes(bs,rel,data);
        }
        Put(bs,"spiraldb-extra-shipped.json",JsonSerializer.Serialize(history));Put(bs,"Config/Imlight.ini","[Fixture]\nvalue=1\n");Put(bi,"settings.json","synthetic settings");
        Console.WriteLine($"BENCH fixture={count} extant small files sourceBytes={bytes}; historical mostly unchanged, actual private backup ZIPs; first observation after creation then warm interleaved ABBA; no cache flushing or claimed cold storage");
        (string Name,byte[] Bytes)[]? expected=null;
        foreach(var (label,api,workers) in new[]{("QA",qa,1),("candidate-4",candidate,4),("candidate-4",candidate,4),("QA",qa,1),("candidate-1",candidate,1),("candidate-2",candidate,2)}){
            var destination=Dest("bench-"+Guid.NewGuid().ToString("N"));var watch=Stopwatch.StartNew();var zip=api.Make(bi,"Before update",bs,bd,false,destination,workers,root);watch.Stop();var entries=Entries(zip);expected??=entries;
            Check(Equivalent(expected,entries),$"actual large backup ZIP exact entries {label}");Console.WriteLine($"BENCH {label} {watch.Elapsed.TotalMilliseconds:F1} ms ZIP={new FileInfo(zip).Length} entries={entries.Length}");
        }
    }
    if(args.Contains("--slow-benchmark")) {
        // Separate path snapshots, each independently populated. Costlier hashes, not a claim of reproducing a
        // particular cold disk or the live 94-second backup. Keep total synthetic data under 1 GiB.
        const int count=512,size=786432;var layouts=new List<(string Install,string Server,string Db)>();
        for(int n=0;n<2;n++){
            var bi=Dest("costly-"+n);var bs=At(bi,"Server");var bd=At(bi,"Database");var h=new Dictionary<string,List<string>>(StringComparer.OrdinalIgnoreCase);var rng=new Random(9217);
            for(int i=0;i<count;i++){
                var rel=$"spiraldb-extra/QuestTemplates/{i/32:D2}/{i:D4}.json";
                var data=new byte[size];rng.NextBytes(data);h[rel]=[Digest(data)];if(i==197)data[^1]^=1;PutBytes(bs,rel,data);
            }
            Put(bs,"spiraldb-extra-shipped.json",JsonSerializer.Serialize(h));Put(bs,"Config/Imlight.ini","[Fixture]\nvalue=1\n");layouts.Add((bi,bs,bd));
        }
        Console.WriteLine($"SLOW PROXY two independently created path snapshots x{count} files of {size} bytes; actual backup hashes, no cache flush; path A/B first observation then crossed warm repeat");
        (string Name,byte[] Bytes)[]? expected=null;
        foreach(var (label,api,workers,index) in new[]{("QA-A-first",qa,1,0),("candidate-B-first",candidate,4,1),("candidate-A-repeat",candidate,4,0),("QA-B-repeat",qa,1,1),("candidate-A-serial",candidate,1,0)}){
            var f=layouts[index];var dest=Dest("costly-zip-"+Guid.NewGuid().ToString("N"));var watch=Stopwatch.StartNew();var zip=api.Make(f.Install,"Before update",f.Server,f.Db,false,dest,workers,root);watch.Stop();var entries=Entries(zip);expected??=entries;
            Check(Equivalent(expected,entries),$"actual costlier hash backup exact entries {label}");Console.WriteLine($"SLOW BENCH {label} {watch.Elapsed.TotalMilliseconds:F1} ms ZIP={new FileInfo(zip).Length} entries={entries.Length}");
        }
    }
    Console.WriteLine($"TOTAL {passed} controls passed");
}finally{
    var full=Path.GetFullPath(root);var parent=Path.GetFullPath(AppContext.BaseDirectory).TrimEnd(Path.DirectorySeparatorChar)+Path.DirectorySeparatorChar;
    if(!full.StartsWith(parent,StringComparison.OrdinalIgnoreCase)||!Path.GetFileName(full).StartsWith("backup-fixture-",StringComparison.Ordinal))throw new IOException("fixture escaped test directory");
    Directory.Delete(full,true);
}
sealed class BackupApi {
    private const BindingFlags Flags=BindingFlags.Instance|BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic;
    private readonly Assembly _assembly;
    private readonly MethodInfo _make;
    internal Type? ExtraType {get;}
    internal BackupApi(string assemblyPath){var path=Path.GetFullPath(assemblyPath);_assembly=new ManagerLoadContext(path).LoadFromAssemblyPath(path);_make=_assembly.GetType("Imlight.Setup.ServerBackup",true)!.GetMethod("MakeCore",Flags)!;ExtraType=_assembly.GetType("Imlight.Setup.BackupExtraFiles");}
    internal string Make(string install,string kind,string server,string db,bool withDb,string folder,int workers,string fixture){
        var full=Path.GetFullPath(fixture).TrimEnd(Path.DirectorySeparatorChar)+Path.DirectorySeparatorChar;
        foreach(var path in new[]{install,server,db,folder})if(!Path.GetFullPath(path).StartsWith(full,StringComparison.OrdinalIgnoreCase))throw new Exception("backup escaped fixture");
        var result=(string)_make.Invoke(null,[install,kind,server,db,withDb,folder,workers])!;
        if(!Path.GetFullPath(result).StartsWith(Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar)+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))throw new Exception("archive escaped fixture");return result;
    }
    internal void ForceAdd(string server,string extra,int workers,Action<string,string,Stream?> add){var shipped=_assembly.GetType("Imlight.Setup.ShippedExtraFiles",true)!.GetMethod("Load",Flags)!.Invoke(null,[server]);ExtraType!.GetMethod("AddCore",Flags)!.Invoke(null,[server,extra,shipped,true,workers,TimeSpan.Zero,add]);}
    internal IDisposable? Check(string file,string relative,string server){var shipped=_assembly.GetType("Imlight.Setup.ShippedExtraFiles",true)!.GetMethod("Load",Flags)!.Invoke(null,[server]);return (IDisposable?)ExtraType!.GetMethod("CheckFile",Flags)!.Invoke(null,[shipped,relative,file]);}
    internal bool IsOwn(IDisposable checkedFile)=>(bool)checkedFile.GetType().GetProperty("IsOwn",Flags)!.GetValue(checkedFile)!;
    internal Stream Stream(IDisposable checkedFile)=>(Stream)checkedFile.GetType().GetProperty("Stream",Flags)!.GetValue(checkedFile)!;
}
sealed class ManagerLoadContext(string mainPath):AssemblyLoadContext(isCollectible:true){private readonly AssemblyDependencyResolver _resolver=new(mainPath);protected override Assembly? Load(AssemblyName name){var path=_resolver.ResolveAssemblyToPath(name);return path is null?null:LoadFromAssemblyPath(path);}}
