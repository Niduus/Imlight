/*
 * Imlight
 * Copyright (C) 2026 Niduus
 *
 * This program is free software: you can redistribute it and/or modify
 * it under the terms of the GNU Affero General Public License as published by
 * the Free Software Foundation, either version 3 of the License, or
 * (at your option) any later version.
 *
 * This program is distributed in the hope that it will be useful,
 * but WITHOUT ANY WARRANTY; without even the implied warranty of
 * MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE. See the
 * GNU Affero General Public License for more details.
 *
 * You should have received a copy of the GNU Affero General Public License
 * along with this program. If not, see <http://www.gnu.org/licenses/>.
 */

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Loader;
using System.Security.Cryptography;
using Imlight.Setup;

const int MIB = 1024 * 1024;
var root = Path.Combine(Path.GetTempPath(), "imlight-program-compare-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(root);
var oldTime = new DateTime(2020, 1, 2, 3, 4, 6, DateTimeKind.Utc);
var newTime = new DateTime(2026, 1, 2, 3, 4, 6, DateTimeKind.Utc);
int tests = 0;
void Check(bool result, string label) {
    if (!result) throw new InvalidOperationException(label);
    tests++;
    Console.WriteLine("PASS " + label);
}

static string Child(string folder, string name) => Path.Combine(folder, name.Replace('/', Path.DirectorySeparatorChar));
void Put(string folder, string name, string content) {
    var p = Child(folder, name);
    Directory.CreateDirectory(Path.GetDirectoryName(p)!);
    File.WriteAllText(p, content);
    File.SetLastWriteTimeUtc(p, oldTime);
}
void Pair(string sourceDir, string targetDir, string name, int size, int seed) {
    var a = Child(sourceDir, name);
    var b = Child(targetDir, name);
    Directory.CreateDirectory(Path.GetDirectoryName(a)!);
    Directory.CreateDirectory(Path.GetDirectoryName(b)!);
    var random = new Random(seed);
    var bytes = new byte[Math.Min(size, MIB)];
    using (var x = File.Create(a))
    using (var y = File.Create(b)) {
        int remaining = size;
        while (remaining > 0) {
            random.NextBytes(bytes);
            int n = Math.Min(remaining, bytes.Length);
            x.Write(bytes, 0, n);
            y.Write(bytes, 0, n);
            remaining -= n;
        }
    }
    File.SetLastWriteTimeUtc(a, newTime);
    File.SetLastWriteTimeUtc(b, oldTime);
}
static void Change(string path, long offset) {
    using var stream = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
    stream.Position = offset;
    int value = stream.ReadByte();
    if (value < 0) throw new InvalidDataException("Bad fixture offset");
    stream.Position = offset;
    stream.WriteByte((byte)(value ^ 0xA5));
}
static string Hash(string path) {
    using var s = File.OpenRead(path);
    return Convert.ToHexString(SHA256.HashData(s));
}
static string[] Manifest(string folder)
    => Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)
        .Select(file => Path.GetRelativePath(folder, file) + ":" + Hash(file))
        .OrderBy(x => x, StringComparer.Ordinal).ToArray();

var generic = new GenericCompare();
try {
    var from = Child(root, "direct-new");
    var to = Child(root, "direct-old");
    var comparer = new ProgramFileComparer();
    bool Same(string name) => comparer.SameFile(name, Child(from,name), Child(to,name), generic.SameFile);
    Pair(from,to,"RavenDBServer/Raven.synthetic.dll",2*MIB+7, 8);
    Check(Same("RavenDBServer/Raven.synthetic.dll"),"equal large program bytes");
    Change(Child(to,"RavenDBServer/Raven.synthetic.dll"),2*MIB+6);
    File.SetLastWriteTimeUtc(Child(to,"RavenDBServer/Raven.synthetic.dll"), newTime);
    Check(!Same("RavenDBServer/Raven.synthetic.dll"),"same size/timestamp, final byte changed");
    File.Copy(Child(from,"RavenDBServer/Raven.synthetic.dll"),Child(to,"RavenDBServer/Raven.synthetic.dll"),true);
    Change(Child(to,"RavenDBServer/Raven.synthetic.dll"),0);
    Check(!Same("RavenDBServer/Raven.synthetic.dll"),"first byte changed");
    File.Copy(Child(from,"RavenDBServer/Raven.synthetic.dll"),Child(to,"RavenDBServer/Raven.synthetic.dll"),true);
    using (var stream = File.OpenWrite(Child(to,"RavenDBServer/Raven.synthetic.dll"))) stream.SetLength(MIB);
    Check(!Same("RavenDBServer/Raven.synthetic.dll"),"truncated target rejected");
    File.Delete(Child(to,"RavenDBServer/Raven.synthetic.dll"));
    Check(!Same("RavenDBServer/Raven.synthetic.dll"),"missing target rejected");
    File.Copy(Child(from,"RavenDBServer/Raven.synthetic.dll"),Child(to,"RavenDBServer/Raven.synthetic.dll"));
    Check(Same("RavenDBServer/Raven.synthetic.dll"),"restored target accepted");
    Pair(from,to,"Core.dll",81920+2*MIB,9);
    Check(Same("Core.dll"),"exact read boundary reaches both EOFs");
    Change(Child(to,"Core.dll"),81920);
    Check(!Same("Core.dll"),"difference at switch to large reads rejected");
    Pair(from,to,"Empty.dll",0,10);
    Check(Same("Empty.dll"),"empty files still use ordinary comparison");
    Put(to,"Empty.dll","not empty");
    Check(!Same("Empty.dll"),"only one empty file differs");
    Pair(from,to,"smaller-than-threshold.dll",MIB-1,11);
    int fallbackCalls=0;
    Check(comparer.SameFile("smaller-than-threshold.dll", Child(from,"smaller-than-threshold.dll"),Child(to,"smaller-than-threshold.dll"),(a,b)=>{fallbackCalls++;return generic.SameFile(a,b);}) && fallbackCalls==1,"small runtime file stays on ordinary comparison");
    Pair(from,to,"spiraldb-extra/ZoneObjects/synthetic.dll",2*MIB,12);
    fallbackCalls=0;
    Check(comparer.SameFile("spiraldb-extra/ZoneObjects/synthetic.dll", Child(from,"spiraldb-extra/ZoneObjects/synthetic.dll"),Child(to,"spiraldb-extra/ZoneObjects/synthetic.dll"),(a,b)=>{fallbackCalls++;return generic.SameFile(a,b);}) && fallbackCalls==1,"shipped extra never takes large program path");
    Pair(from,to,"ordinary.bin",2*MIB,13);
    fallbackCalls=0;
    Check(comparer.SameFile("ordinary.bin", Child(from,"ordinary.bin"),Child(to,"ordinary.bin"),(a,b)=>{fallbackCalls++;return generic.SameFile(a,b);}) && fallbackCalls==1,"non-runtime file remains on ordinary path");
    if(OperatingSystem.IsWindows()) {
        using(var locked = new FileStream(Child(to,"RavenDBServer/Raven.synthetic.dll"),FileMode.Open,FileAccess.Read,FileShare.None)) {
            Check(!Same("RavenDBServer/Raven.synthetic.dll"),"exclusive lock fails closed");
        }
        Check(Same("RavenDBServer/Raven.synthetic.dll"),"comparison succeeds after lock release");
    }

    ManagerApi? baseline = null, candidate = null;
    if(args.Length>=2 && args[0]=="--baseline") {
        if(args.Length<4 || args[2]!="--candidate")throw new ArgumentException("Use --baseline <dll> --candidate <dll> [--benchmark]");
        baseline = new ManagerApi(args[1], "baseline");
        candidate = new ManagerApi(args[3], "candidate");
    }
    if(baseline is not null && candidate is not null) {
        foreach(var api in new[]{baseline,candidate}) {
            var build=Child(root,api.Name+"-build");
            var server=Child(root,api.Name+"-server");
            Pair(build,server,"RavenDBServer/unchanged.dll",3*MIB+33,31);
            Pair(build,server,"RavenDBServer/changed.dll",2*MIB,32);
            Change(Child(server,"RavenDBServer/changed.dll"),2*MIB-1);
            File.SetLastWriteTimeUtc(Child(server,"RavenDBServer/changed.dll"),newTime);
            Pair(build,server,"missing.dll",MIB+3,33);
            File.Delete(Child(server,"missing.dll"));
            Pair(build,server,"truncated.dll",2*MIB,34);
            using(var stream=File.OpenWrite(Child(server,"truncated.dll")))stream.SetLength(MIB);
            Pair(build,server,"empty.dll",0,35);
            Pair(build,server,"small.dll",123,36);
            Put(build,"Config/Imlight.ini","default");
            Put(server,"Config/Imlight.ini","owner config");
            Put(build,"spiraldb-extra/ZoneObjects/owned.json","new shipped");
            Put(server,"spiraldb-extra/ZoneObjects/owned.json","{\"EditedInManager\":true}");
            Put(build,"spiraldb-extra/QuestTemplates/live.json","new live data");
            Put(server,"spiraldb-extra/QuestTemplates/live.json","old live data");
            Put(build,"spiraldb-extra/Other/future.json","new later data");
            Put(server,"spiraldb-extra/Other/future.json","old later data");
            var sort=api.Sort(build,server);
            var programExpected=new[]{"RavenDBServer/changed.dll","missing.dll","truncated.dll"}.Order().ToArray();
            Check(sort.Program.Order().SequenceEqual(programExpected),api.Name+" actual Sort classifies changed/missing/truncated program only");
            Check(sort.Live.Contains("spiraldb-extra/QuestTemplates/live.json") && sort.Later.Contains("spiraldb-extra/Other/future.json"),api.Name+" actual Sort preserves data classes");
            var before=File.GetLastWriteTimeUtc(Child(server,"RavenDBServer/unchanged.dll"));
            var sourceBefore=Manifest(build);
            api.CopyFolder(build,server);
            Check(File.GetLastWriteTimeUtc(Child(server,"RavenDBServer/unchanged.dll"))==before,api.Name+" actual install does not rewrite verified identical program");
            Check(programExpected.All(n=>Hash(Child(build,n))==Hash(Child(server,n))),api.Name+" actual install copies changed/missing/truncated bytes exactly");
            Check(File.ReadAllText(Child(server,"Config/Imlight.ini"))=="owner config" && File.ReadAllText(Child(server,"spiraldb-extra/ZoneObjects/owned.json"))=="{\"EditedInManager\":true}",api.Name+" actual install keeps config/custom data");
            Check(Manifest(build).SequenceEqual(sourceBefore),api.Name+" actual install leaves staging source unchanged");
            if(OperatingSystem.IsWindows()) {
                var lockedName="locked.dll";
                Pair(build,server,lockedName,2*MIB,37);
                Change(Child(server,lockedName),2*MIB-2);
                using(var held=new FileStream(Child(server,lockedName),FileMode.Open,FileAccess.Read,FileShare.None)) {
                    Check(api.Sort(build,server).Program.Contains(lockedName),api.Name+" actual Sort marks unreadable target changed");
                    bool failed=false;
                    try { api.CopyFolder(build,server); }
                    catch(TargetInvocationException ex) when(ex.InnerException is IOException or UnauthorizedAccessException){failed=true;}
                    Check(failed,api.Name+" actual installer refuses to claim locked target success");
                }
                api.CopyFolder(build,server);
                Check(Hash(Child(build,lockedName))==Hash(Child(server,lockedName)),api.Name+" actual installer recovers after lock release");
            }
        }
        Check(Manifest(Child(root,"baseline-server")).SequenceEqual(Manifest(Child(root,"candidate-server"))),"baseline and candidate final installed manifests identical");

        if(args.Contains("--benchmark",StringComparer.Ordinal)) {
            // Realistic aggregate of large binaries: 1+8+32+96+128 MiB, same fixture on each pass.
            // All bytes synthetic, non-sparse, warm file cache, no client/runtime installation access.
            var build=Child(root,"bench-build"); var server=Child(root,"bench-server");
            var large=new[]{1,8,32,96,128};
            var names=large.Select(m=>$"RavenDBServer/file-{m}.dll").ToList();
            for(int i=0;i<large.Length;i++)Pair(build,server,names[i],large[i]*MIB,100+i);
            var timers=new Dictionary<string,List<double>>();
            var bench=new (string Name,Action Run)[] {
                ("baseline-sort",()=>{if(baseline.Sort(build,server).Program.Length!=0)throw new Exception("Sort not empty");}),
                ("candidate-sort",()=>{if(candidate.Sort(build,server).Program.Length!=0)throw new Exception("Sort not empty");}),
                ("baseline-install",()=>baseline.CopyFolder(build,server)),
                ("candidate-install",()=>candidate.CopyFolder(build,server)),
                ("80k-reused-reference",()=>{var c=new GenericCompare();foreach(var n in names)if(!c.SameFile(Child(build,n),Child(server,n)))throw new Exception("Reference mismatch");}),
                ("1MiB-exact-candidate",()=>{var c=new ProgramFileComparer();var fallback=new GenericCompare();foreach(var n in names)if(!c.SameFile(n,Child(build,n),Child(server,n),fallback.SameFile))throw new Exception("Candidate mismatch");})
            };
            foreach(var op in bench)timers[op.Name]=[];
            for(int pass=-1;pass<5;pass++) {
                for(int j=0;j<bench.Length;j++) {
                    var op=bench[(j+Math.Max(pass,0))%bench.Length];
                    var sw=Stopwatch.StartNew();op.Run();
                    if(pass>=0)timers[op.Name].Add(sw.Elapsed.TotalMilliseconds);
                }
            }
            foreach(var kv in timers)Console.WriteLine($"BENCH large 265 MiB {kv.Key} samples={string.Join(",",kv.Value.Select(v=>v.ToString("F1",System.Globalization.CultureInfo.InvariantCulture)))} median={kv.Value.Order().ElementAt(2):F1} ms");
            Check(Manifest(build).SequenceEqual(Manifest(server)),"large benchmark actual installed manifests exact");

            // Mixed workload detects overhead from selecting the large path for small runtime binaries.
            for(int i=0;i<120;i++)Pair(build,server,$"RavenDBServer/small-{i:D3}.dll",8192,400+i);
            for(int i=0;i<80;i++)Pair(build,server,$"misc/note-{i:D3}.txt",256,600+i);
            foreach(var kv in timers)kv.Value.Clear();
            for(int pass=-1;pass<5;pass++) {
                for(int j=0;j<4;j++) {
                    var op=bench[(j+Math.Max(pass,0))%4];
                    var sw=Stopwatch.StartNew();op.Run();
                    if(pass>=0)timers[op.Name].Add(sw.Elapsed.TotalMilliseconds);
                }
            }
            foreach(var kv in timers.Where(kv=>kv.Value.Count!=0))Console.WriteLine($"BENCH mixed {kv.Key} samples={string.Join(",",kv.Value.Select(v=>v.ToString("F1",System.Globalization.CultureInfo.InvariantCulture)))} median={kv.Value.Order().ElementAt(2):F1} ms");
            Check(Manifest(build).SequenceEqual(Manifest(server)),"mixed benchmark actual installed manifests exact");
        }
    }
    Console.WriteLine($"All {tests} program file comparison checks passed.");
}
finally {
    var resolved=Path.GetFullPath(root);
    if(!resolved.StartsWith(Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar)+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase)
        || !Path.GetFileName(resolved).StartsWith("imlight-program-compare-",StringComparison.Ordinal))throw new InvalidOperationException("Unsafe fixture root");
    Directory.Delete(resolved,recursive:true);
}

// Reuse 80 KiB buffers just as the independent generic comparison-buffer optimization does.
// Comparison still checks both files. This reference isolates the large-read change from allocation reduction.
sealed class GenericCompare {
    private readonly byte[] a=new byte[81920],b=new byte[81920];
    internal bool SameFile(string source,string target) {
        try {
            var info=new FileInfo(target);
            if(!info.Exists || info.Length!=new FileInfo(source).Length)return false;
            using var x=new FileStream(source,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
            using var y=new FileStream(target,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
            while(true) {
                var n=x.ReadAtLeast(a,a.Length,throwOnEndOfStream:false);
                var m=y.ReadAtLeast(b,n,throwOnEndOfStream:false);
                if(n!=m || !a.AsSpan(0,n).SequenceEqual(b.AsSpan(0,n)))return false;
                if(n<a.Length)return true;
            }
        }catch(Exception ex)when(ex is IOException or UnauthorizedAccessException){return false;}
    }
}

sealed class ManagerApi {
    private static readonly BindingFlags Flags=BindingFlags.Static|BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic;
    private readonly Type _updates,_steps,_shipped;
    internal ManagerApi(string assemblyPath,string name) {
        Name=name;
        var full=Path.GetFullPath(assemblyPath);
        var context=new ManagerContext(full,name);
        var assembly=context.LoadFromAssemblyPath(full);
        _updates=assembly.GetType("Imlight.Setup.ServerUpdate",throwOnError:true)!;
        _steps=assembly.GetType("Imlight.Setup.SetupSteps",throwOnError:true)!;
        _shipped=assembly.GetType("Imlight.Setup.ShippedExtraFiles",throwOnError:true)!;
    }
    internal string Name {get;}
    internal (string[] Program,string[] Live,string[] Later) Sort(string build,string server) {
        var result=_updates.GetMethod("Sort",Flags)!.Invoke(null,[build,server])!;
        string[] Get(string name)=>((IEnumerable<string>)result.GetType().GetProperty(name,Flags)!.GetValue(result)!).ToArray();
        return(Get("Program"),Get("LiveData"),Get("LaterData"));
    }
    internal void CopyFolder(string build,string server) {
        var shipped=_shipped.GetMethod("Load",Flags)!.Invoke(null,[server]);
        _steps.GetMethod("CopyFolder",Flags)!.Invoke(null,[build,server,new[]{"Config/Imlight.ini","spiraldb-extra/DropOdds.json"},shipped,null]);
    }
}
sealed class ManagerContext(string assemblyPath,string name):AssemblyLoadContext(name) {
    private readonly AssemblyDependencyResolver _resolver=new(assemblyPath);
    protected override Assembly? Load(AssemblyName name) {
        var path=_resolver.ResolveAssemblyToPath(name);
        return path is null?null:LoadFromAssemblyPath(path);
    }
}
