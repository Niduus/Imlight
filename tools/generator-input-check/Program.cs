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

using System.Diagnostics;
using Imlight.Setup;

int passed = 0;
void Check(bool pass, string name) {
    if (!pass) throw new Exception(name);
    Console.WriteLine("PASS " + name);
    passed++;
}
void Exact(string path, byte[] bytes) => Check(File.ReadAllBytes(path).SequenceEqual(bytes), "exact bytes " + Path.GetFileName(path));
string root = Path.Combine(AppContext.BaseDirectory, "fixture-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(root);
try {
    var source = Path.Combine(root,"dump-source"); Directory.CreateDirectory(source);
    var type = Path.Combine(root,"type"); Directory.CreateDirectory(type);
    var msg = Path.Combine(root,"msg"); Directory.CreateDirectory(msg);
    var dump = Path.Combine(source,"r20_test.json");
    var data = Enumerable.Range(0,16384).Select(x=>(byte)(x%251)).ToArray();
    File.WriteAllBytes(dump,data);
    File.WriteAllText(Path.Combine(type,"r10_old.json"),"stale");
    File.WriteAllText(Path.Combine(type,"note.txt"),"keep");
    Check(GeneratorInputFiles.SyncTypeDump(dump,type),"cold dump materialization");
    string target = Path.Combine(type,Path.GetFileName(dump));
    Exact(target,data);
    Check(!File.Exists(Path.Combine(type,"r10_old.json")) && File.Exists(Path.Combine(type,"note.txt")),"only stale dump removed");
    var old = new DateTime(2020,1,2,3,4,5,DateTimeKind.Utc);
    File.SetLastWriteTimeUtc(target,old);
    Check(!GeneratorInputFiles.SyncTypeDump(dump,type) && File.GetLastWriteTimeUtc(target)==old,"unchanged dump skips write and preserves time");
    data[8192]^=0x55;
    File.WriteAllBytes(dump,data); File.SetLastWriteTimeUtc(dump,old);
    Check(GeneratorInputFiles.SyncTypeDump(dump,type),"same-size same-time changed dump rewritten"); Exact(target,data);
    Check(File.GetLastWriteTimeUtc(target)>old,"changed dump gets fresh time even with old source timestamp");
    Check(!GeneratorInputFiles.SyncTypeDump(dump,type),"exact chunk boundary equality");
    File.WriteAllBytes(dump,Array.Empty<byte>()); Check(GeneratorInputFiles.SyncTypeDump(dump,type),"empty changed dump written");
    Check(!GeneratorInputFiles.SyncTypeDump(dump,type),"empty exact dump reused");
    var one = new byte[8193]; for(int i=0;i<one.Length;i++) one[i]=(byte)(i%251);
    var two = new byte[]{3,4,5};
    var inputs = new List<(string, byte[])> { ("AMessages.xml",one), ("BMessages.xml",two), ("EmptyMessages.xml",Array.Empty<byte>()) };
    File.WriteAllText(Path.Combine(msg,"OldMessages.xml"),"stale");
    File.WriteAllText(Path.Combine(msg,"note.txt"),"keep");
    Check(GeneratorInputFiles.SyncMessages(msg,inputs)==3,"cold message files written");
    Check(!File.Exists(Path.Combine(msg,"OldMessages.xml")) && File.Exists(Path.Combine(msg,"note.txt")),"stale XML removed but other files preserved");
    foreach(var (name,bytes) in inputs) { Exact(Path.Combine(msg,name),bytes); File.SetLastWriteTimeUtc(Path.Combine(msg,name),old); }
    Check(GeneratorInputFiles.SyncMessages(msg,inputs)==0,"all unchanged messages skip writes");
    Check(inputs.All(x=>File.GetLastWriteTimeUtc(Path.Combine(msg,x.Item1))==old),"message times preserved");
    one[8192]^=1;
    var modified = new List<(string,byte[])>{("AMessages.xml",one),("NewMessages.xml",two)};
    Check(GeneratorInputFiles.SyncMessages(msg,modified)==2,"changed same-size bytes and new file rewritten");
    Check(!File.Exists(Path.Combine(msg,"BMessages.xml")) && !File.Exists(Path.Combine(msg,"EmptyMessages.xml")),"deleted message files removed"); Exact(Path.Combine(msg,"AMessages.xml"),one);
    var duplicate = new List<(string,byte[])>{("AMessages.xml",one),("AMessages.xml",two)};
    GeneratorInputFiles.SyncMessages(msg,duplicate); Exact(Path.Combine(msg,"AMessages.xml"),two);
    File.WriteAllText(Path.Combine(msg,"messages.xml"),"wrong content and case");
    var caseInputs = new List<(string,byte[])>{("Messages.xml",one),("MESSAGES.xml",two)};
    GeneratorInputFiles.SyncMessages(msg,caseInputs);
    Check(File.ReadAllBytes(Path.Combine(msg,"MESSAGES.xml")).SequenceEqual(two),"case-variant archive fallback last entry authoritative");
    var previous = Path.Combine(root,"previous"); var current = Path.Combine(root,"current");
    string typ = "submodule/Imcodec/src/Imcodec.ObjectProperty/GeneratorInput";
    string mes = "submodule/Imcodec/src/Imcodec.MessageLayer/GeneratorInput";
    foreach(var dir in new[]{previous,current}){Directory.CreateDirectory(Path.Combine(dir,typ,"nested"));Directory.CreateDirectory(Path.Combine(dir,mes));File.WriteAllText(Path.Combine(dir,typ,"nested","a.json"),"a");File.WriteAllText(Path.Combine(dir,mes,"M.xml"),"m");}
    Check(!GeneratorInputFiles.HasRemovedInputs(previous,current),"same generator input names permit existing byte/timestamp checks");
    File.WriteAllText(Path.Combine(current,mes,"N.xml"),"new");
    Check(!GeneratorInputFiles.HasRemovedInputs(previous,current),"new-only inputs use existing changed-input handling");
    File.Delete(Path.Combine(current,mes,"M.xml"));
    Check(GeneratorInputFiles.HasRemovedInputs(previous,current),"deleted XML invalidates prior build output");
    File.WriteAllText(Path.Combine(current,mes,"M.xml"),"m"); File.Delete(Path.Combine(current,typ,"nested","a.json"));
    Check(GeneratorInputFiles.HasRemovedInputs(previous,current),"deleted recursive type input invalidates prior build output");
    Check(!GeneratorInputFiles.HasRemovedInputs(Path.Combine(root,"absent"),current),"no previous source does not require cache invalidation");
    // Synthetic throughput: same 29 inputs, same byte contents, cold setup vs warm identical input stage.
    var bench = Path.Combine(root,"bench"); Directory.CreateDirectory(bench);
    var rng=new Random(1771); var batch = new List<(string,byte[])>();
    for(int i=0;i<29;i++){var bytes=new byte[24576+i*173];rng.NextBytes(bytes);batch.Add(($"{i:D2}Messages.xml",bytes));}
    GeneratorInputFiles.SyncMessages(bench,batch);
    const int iterations=25;
    var watch=Stopwatch.StartNew();
    for(int i=0;i<iterations;i++){foreach(var stale in Directory.EnumerateFiles(bench,"*.xml"))File.Delete(stale);foreach(var (name,bytes) in batch)File.WriteAllBytes(Path.Combine(bench,name),bytes);}
    watch.Stop(); double baselineMs=watch.Elapsed.TotalMilliseconds;
    watch.Restart();int writes=0;
    for(int i=0;i<iterations;i++)writes+=GeneratorInputFiles.SyncMessages(bench,batch);
    watch.Stop();
    Check(writes==0,"warm benchmark performs zero writes");
    Console.WriteLine($"BENCH 29 files {batch.Sum(x=>x.Item2.Length)} bytes x{iterations}; old delete/write {baselineMs:F1}ms; exact-verify warm {watch.Elapsed.TotalMilliseconds:F1}ms; old writes={29*iterations} new writes={writes}");
    Console.WriteLine($"TOTAL {passed} checks passed");
} finally {
    if (!Path.GetFullPath(root).StartsWith(Path.GetFullPath(AppContext.BaseDirectory), StringComparison.OrdinalIgnoreCase)) throw new IOException("Fixture path escaped its test directory");
    Directory.Delete(root,true);
}
