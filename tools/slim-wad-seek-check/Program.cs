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
using System.Text;
using System.Threading.Tasks;
using Imlight.CoreLib.Shared.Resources;
using Imcodec.Wad;

const int MIB = 1024 * 1024;
var root = Path.Combine(Path.GetTempPath(), "imlight-wad-seek-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(root);
var checks = 0;
void Check(bool result, string name) {
    if (!result) throw new InvalidOperationException(name);
    checks++;
    Console.WriteLine("PASS " + name);
}

static byte[] Header(IReadOnlyList<Entry> entries) {
    using var memory = new MemoryStream();
    using var writer = new BinaryWriter(memory, Encoding.UTF8, true);
    writer.Write("KIWAD"u8.ToArray());
    writer.Write(2u);
    writer.Write((uint)entries.Count);
    writer.Write((byte)0);
    foreach (var item in entries) {
        writer.Write(item.Offset);
        writer.Write(item.Size);
        writer.Write(item.CompressedSize);
        writer.Write(item.Compressed);
        writer.Write(0u); // Synthetic CRC field; ArchiveParser does not validate it.
        var name = Encoding.UTF8.GetBytes(item.Name + "\0");
        writer.Write(name.Length);
        writer.Write(name);
    }
    writer.Flush();
    return memory.ToArray();
}
static byte[] MakeArchive(int length, params Entry[] entries) {
    var data = new byte[length];
    new Random(981702).NextBytes(data);
    var header = Header(entries);
    if (header.Length > data.Length) throw new ArgumentException("fixture too small for header");
    header.CopyTo(data, 0);
    foreach (var entry in entries) {
        if (entry.Payload is not null) entry.Payload.CopyTo(data, (int)entry.Offset);
    }
    return data;
}
static Entry Plain(string name, uint offset, uint size) => new(name, offset, size, size, false, null);
static byte[] Slice(byte[] bytes, long offset, int count) {
    if (offset < 0 || offset > bytes.Length || count > bytes.Length - offset) throw new EndOfStreamException("Synthetic lazy range ended");
    return bytes.AsSpan((int)offset, count).ToArray();
}
static byte[] ReadAt(Stream stream, long offset, int count) {
    stream.Seek(offset, SeekOrigin.Begin);
    var buffer = new byte[count];
    stream.ReadExactly(buffer);
    return buffer;
}
static string Metadata(Archive archive)
    => string.Join("|", archive.Files.OrderBy(x => x.Key, StringComparer.Ordinal)
        .Select(x => $"{x.Key}:{x.Value.Value.Offset}:{x.Value.Value.UncompressedSize}:{x.Value.Value.CompressedSize}:{x.Value.Value.IsCompressed}:{x.Value.Value.Crc32}"));
static bool SameArchive(Archive expected, Archive actual) {
    return Metadata(expected) == Metadata(actual) && expected.FileCount == actual.FileCount && expected.Size() == actual.Size()
        && expected.Files.Keys.All(name => expected.OpenFile(name)!.Value.Span.SequenceEqual(actual.OpenFile(name)!.Value.Span));
}
static Type Failure(Action action) {
    try { action(); }
    catch (TargetInvocationException e) when (e.InnerException is not null) { return e.InnerException.GetType(); }
    catch (Exception e) { return e.GetType(); }
    throw new InvalidOperationException("Expected an exception");
}
void SameFailure(byte[] bytes, long declaredLength, string label, bool expectNoSeek = false) {
    using var sequential = new CountingStream(new MemoryStream(bytes));
    using var fast = new CountingStream(new MemoryStream(bytes));
    Func<long, int, byte[]> lazy = (offset,count) => Slice(bytes,offset,count);
    var slowType = Failure(() => { using var _ = SlimWadStream.Read(sequential,declaredLength,lazy); });
    var fastType = Failure(() => { using var _ = SlimWadStream.Read(fast,declaredLength,lazy,seekOmittedRanges:true); });
    Check(slowType == fastType && (!expectNoSeek || fast.Seeks == 0), label + " same rejection type " + fastType.Name);
}
long Kept(Stream slim) => (long)slim.GetType().GetProperty("KeptBytes", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!.GetValue(slim)!;

try {
    var raw = Encoding.UTF8.GetBytes(new string('Q', 6000) + "synthetic compressed entry");
    var compressed = ZLibUtility.Deflate(raw).ToArray();
    var fixture = MakeArchive(324096,
        Plain("header-overlap.bin",0,64),
        Plain("small.xml",2048,128),
        Plain("ignored.dds",4096,10000),
        Plain("zone.bin",131072,8192),
        Plain("overlap.dat",135168,8192), // overlaps zone, extends joined range to 143360
        Plain("near.txt",147456,512), // exactly JOIN_GAP (4096)
        Plain("next.txt",152065,128), // gap 4097 -> separate retained range
        Plain("leftout.PNG",260000,4096),
        new Entry("compressed.xml",280000,(uint)raw.Length,(uint)compressed.Length,true,compressed),
        Plain("trailing.ogg",320000,4096),
        Plain("empty.bin",324096,0));
    using var seqSource = new CountingStream(new MemoryStream(fixture));
    using var fastSource = new CountingStream(new MemoryStream(fixture));
    var slowLazy = new List<(long Start,int Count)>();
    var fastLazy = new List<(long Start,int Count)>();
    using var seq = SlimWadStream.Read(seqSource,fixture.Length,(offset,count)=>{slowLazy.Add((offset,count));return Slice(fixture,offset,count);});
    using var fast = SlimWadStream.Read(fastSource,fixture.Length,(offset,count)=>{fastLazy.Add((offset,count));return Slice(fixture,offset,count);},seekOmittedRanges:true);
    Check(slowLazy.Count == 0 && fastLazy.Count == 0 && fastSource.Seeks >= 2 && seqSource.Seeks == 0,
        "large omitted gaps seek only during opt-in load, no eager lazy callbacks");
    Check(fastSource.BytesRead < seqSource.BytesRead && fastSource.LogicalPosition == seqSource.LogicalPosition,
        "skip saves actual stream reads; final source position identical");
    Check(seq.KeptBytes == fast.KeptBytes && seq.Length == fast.Length && fast.Length == fixture.Length,
        "exact retained byte count and archive length");
    var fullArchive = ArchiveParser.Parse(new MemoryStream(fixture))!;
    var seqArchive = ArchiveParser.Parse(seq)!;
    var fastArchive = ArchiveParser.Parse(fast)!;
    Check(SameArchive(fullArchive,seqArchive) && SameArchive(fullArchive,fastArchive),
        "actual parser metadata and every synthetic entry match full archive (overlap/header/compressed/zero/lazy)");
    Check(fastArchive.OpenFile("compressed.xml")!.Value.Span.SequenceEqual(raw), "compressed retained payload exact");
    var asyncLazy = (await fastArchive.OpenFileAsync("trailing.ogg"))!.Value;
    Check(asyncLazy.Span.SequenceEqual(fixture.AsSpan(320000,4096)), "actual parser async lazy omitted file exact");
    // Match callback sequence for the same accesses. Async extra read above is excluded from this comparison.
    _ = await seqArchive.OpenFileAsync("trailing.ogg");
    _ = seqArchive.OpenFile("compressed.xml");
    Check(slowLazy.SequenceEqual(fastLazy), "omitted callback offsets/counts unchanged across identical parser reads");

    foreach (var (start,count) in new[]{(127000L,5000),(143355L,4110),(147960L,4200),(151990L,220),(279990L,64),(320000L,200)}) {
        Check(ReadAt(seq,start,count).AsSpan().SequenceEqual(fixture.AsSpan((int)start,count))
            && ReadAt(fast,start,count).AsSpan().SequenceEqual(fixture.AsSpan((int)start,count)),
            "raw reads exact across retained/omitted boundaries at "+start);
    }
    Check(slowLazy.SequenceEqual(fastLazy), "overlapping/joined/disjoint boundary callback sequence unchanged");

    // Exact small-gap threshold: below 80 KiB uses the old loop; at 80 KiB opt-in seeks.
    const string single = "data.bin";
    int headerLength = Header([Plain(single,0,8)]).Length;
    foreach (int gap in new[]{0,81919,81920}) {
        int offset=headerLength+gap;
        var bytes=MakeArchive(offset+8,Plain(single,(uint)offset,8));
        using var source=new CountingStream(new MemoryStream(bytes));
        using var slim=SlimWadStream.Read(source,bytes.Length,(o,n)=>Slice(bytes,o,n),seekOmittedRanges:true);
        Check(source.Seeks==(gap==81920?1:0) && ReadAt(slim,offset,8).AsSpan().SequenceEqual(bytes.AsSpan(offset,8)),
            "small/threshold gap preserves exact byte read policy "+gap);
    }

    foreach (var behavior in new[]{SeekBehavior.NonSeekable,SeekBehavior.PositionUnsupported,SeekBehavior.LengthUnsupported,
        SeekBehavior.ThrowBefore,SeekBehavior.ReturnWrong,SeekBehavior.ThrowAfter}) {
        using var source=new CountingStream(new MemoryStream(fixture),behavior);
        using var slim=SlimWadStream.Read(source,fixture.Length,(o,n)=>Slice(fixture,o,n),seekOmittedRanges:true);
        Check(slim.KeptBytes==seq.KeptBytes && SameArchive(fullArchive,ArchiveParser.Parse(slim)!)
            && source.LogicalPosition==seqSource.LogicalPosition && source.BytesRead==seqSource.BytesRead,
            behavior+" restores/falls back to old exact sequential reads");
        Check(source.Seeks==(behavior is SeekBehavior.ThrowBefore?1:behavior is SeekBehavior.ReturnWrong or SeekBehavior.ThrowAfter?2:0),
            behavior+" seek disabled after unsuccessful attempt");
    }
    using(var source=new CountingStream(new MemoryStream(fixture),SeekBehavior.Irrecoverable)) {
        Check(Failure(()=>{using var _=SlimWadStream.Read(source,fixture.Length,(o,n)=>Slice(fixture,o,n),seekOmittedRanges:true);})==typeof(IOException),
            "failed seek with irrecoverable position refuses wrong-offset sequential read");
    }
    using(var source=new CountingStream(new MemoryStream(fixture.ToArray()),SeekBehavior.TruncateAfterSeek)) {
        Check(Failure(()=>{using var _=SlimWadStream.Read(source,fixture.Length,(o,n)=>Slice(fixture,o,n),seekOmittedRanges:true);})==typeof(EndOfStreamException),
            "post-seek length change restores and rejects truncation");
    }

    // Nonzero initial stream position cannot be interpreted as archive-relative positions.
    var prefixed=new byte[fixture.Length+37];
    fixture.CopyTo(prefixed,37);
    var inner=new MemoryStream(prefixed);inner.Position=37;
    using(var source=new CountingStream(inner)) {
        using var slim=SlimWadStream.Read(source,fixture.Length,(o,n)=>Slice(fixture,o,n),seekOmittedRanges:true);
        Check(source.Seeks==0 && SameArchive(fullArchive,ArchiveParser.Parse(slim)!),"nonzero starting position stays sequential");
    }
    using(var source=new CountingStream(new MemoryStream(fixture))) {
        using var slim=SlimWadStream.Read(source,fixture.Length+80,(o,n)=>Slice(fixture,o,n),seekOmittedRanges:true);
        Check(source.Seeks==0 && slim.Length==fixture.Length+80 && slim.KeptBytes==seq.KeptBytes,
            "inconsistent declared length uses original sequential behavior, no new acceptance rule");
    }

    var malformed=fixture.ToArray();malformed[0]=0;
    SameFailure(malformed,malformed.Length,"invalid magic",expectNoSeek:true);
    SameFailure(fixture[..8],8,"truncated header",expectNoSeek:true);
    var duplicates=MakeArchive(400,Plain("duplicate.bin",300,8),Plain("duplicate.bin",320,8));
    SameFailure(duplicates,duplicates.Length,"duplicate metadata names",expectNoSeek:true);
    var invalidOffset=MakeArchive(200000,Plain("first.bin",2000,16),Plain("outofrange.bin",300000,16));
    SameFailure(invalidOffset,invalidOffset.Length,"declared retained start beyond EOF",expectNoSeek:true);
    var truncatedGap=fixture[..100000];
    SameFailure(truncatedGap,truncatedGap.Length,"EOF before large omitted gap ends",expectNoSeek:true);
    SameFailure(truncatedGap,fixture.Length,"actual shorter than declared length",expectNoSeek:true);
    var truncatedKept=fixture[..133000];
    SameFailure(truncatedKept,truncatedKept.Length,"retained range extends beyond EOF");
    // An omitted trailing range was already lazy, so initial load retains the same acceptance;
    // a later exact lazy request for missing bytes still fails.
    var trailingTruncated=fixture[..300000];
    using(var a=new CountingStream(new MemoryStream(trailingTruncated)))
    using(var b=new CountingStream(new MemoryStream(trailingTruncated)))
    using(var x=SlimWadStream.Read(a,trailingTruncated.Length,(o,n)=>Slice(trailingTruncated,o,n)))
    using(var y=SlimWadStream.Read(b,trailingTruncated.Length,(o,n)=>Slice(trailingTruncated,o,n),seekOmittedRanges:true)) {
        Check(x.KeptBytes==y.KeptBytes && Failure(()=>{_ = ArchiveParser.Parse(x)!.OpenFile("trailing.ogg");})
            ==Failure(()=>{_ = ArchiveParser.Parse(y)!.OpenFile("trailing.ogg");}),"trailing omitted data retains original lazy failure behavior");
    }
    using(var source=new CountingStream(new MemoryStream(fixture)))
    using(var slim=SlimWadStream.Read(source,fixture.Length,(_,_)=>[],seekOmittedRanges:true)) {
        Check(Failure(()=>{_ = ArchiveParser.Parse(slim)!.OpenFile("trailing.ogg");})==typeof(IOException),
            "short lazy callback still rejected");
    }
    using(var source=new CountingStream(new MemoryStream(fixture)))
    using(var slim=SlimWadStream.Read(source,fixture.Length,(_,_)=>null!,seekOmittedRanges:true)) {
        Check(Failure(()=>{_ = ArchiveParser.Parse(slim)!.OpenFile("trailing.ogg");})==typeof(IOException),
            "null lazy callback still rejected");
    }

    var path=Path.Combine(root,"synthetic.wad");
    File.WriteAllBytes(path,fixture);
    using(var slim=SlimWadStream.ReadPlainFile(path)) {
        Check(SameArchive(fullArchive,ArchiveParser.Parse(slim)!) && slim.KeptBytes==seq.KeptBytes,
            "actual plain-file path closes initial handle and preserves lazy archive bytes");
    }

    if(args.Length>=2) {
        var baseline=new CompiledSlim(args[0],"baseline");
        var candidate=new CompiledSlim(args[1],"candidate");
        using(var slim=candidate.Plain(path)) {
            Check(SameArchive(fullArchive,ArchiveParser.Parse(slim)!) && Kept(slim)==seq.KeptBytes,
                "compiled CoreLib actual plain-file entry point and parser exact, no cache initialization");
        }
        foreach(var api in new[]{baseline,candidate}) {
            using var source=new CountingStream(new MemoryStream(fixture));
            using var slim=api.Read(source,fixture.Length,(o,n)=>Slice(fixture,o,n),api.Name=="candidate");
            Check(Kept(slim)==seq.KeptBytes && SameArchive(fullArchive,ArchiveParser.Parse(slim)!)
                && (api.Name=="candidate"?source.Seeks==fastSource.Seeks && source.BytesRead==fastSource.BytesRead:source.Seeks==0 && source.BytesRead==seqSource.BytesRead),
                api.Name+" actual compiled loader matches source-level bytes and read counts");
            using var shortSource=new CountingStream(new MemoryStream(truncatedGap));
            Check(Failure(()=>{using var _=api.Read(shortSource,fixture.Length,(o,n)=>Slice(truncatedGap,o,n),api.Name=="candidate");})==typeof(EndOfStreamException),
                api.Name+" actual compiled loader rejects truncated gap");
        }

        if(args.Contains("--benchmark",StringComparer.Ordinal)) {
            // 288 MiB non-sparse synthetic WAD, about 39% omitted before kept data, similar retained/omitted
            // proportions to the plain Root.wad path. No real game assets or cache.
            const int length=288*MIB;
            uint offset=4096;
            var largeEntries=new List<Entry>();
            foreach(var (name,size) in new[]{("data1.bin",32*MIB),("model.nif",48*MIB),("data2.bin",64*MIB),
                ("texture.dds",32*MIB),("data3.bin",48*MIB),("audio.wav",32*MIB),("data4.bin",32*MIB-4096)}) {
                largeEntries.Add(Plain(name,offset,(uint)size)); offset+=(uint)size;
            }
            Check(offset==length,"benchmark synthetic archive size exactly 288 MiB");
            var big=Path.Combine(root,"synthetic-large.wad");
            var bigHeader=Header(largeEntries);
            var pattern=new byte[MIB];var random=new Random(7221);
            using(var stream=File.Create(big)) {
                stream.Write(bigHeader);
                long remaining=length-bigHeader.Length;
                while(remaining>0) {
                    random.NextBytes(pattern);
                    int take=(int)Math.Min(remaining,pattern.Length);
                    stream.Write(pattern,0,take);remaining-=take;
                }
            }
            byte[] Lazy(long o,int n) {
                using var stream=File.OpenRead(big);
                stream.Seek(o,SeekOrigin.Begin);var result=new byte[n];stream.ReadExactly(result);return result;
            }
            var samples=largeEntries.Where(e=>!e.Name.EndsWith(".nif",StringComparison.Ordinal)&&!e.Name.EndsWith(".dds",StringComparison.Ordinal)&&!e.Name.EndsWith(".wav",StringComparison.Ordinal))
                .SelectMany(e=>new[]{(Offset:(long)e.Offset,Count:4096),(Offset:(long)e.Offset+e.Size-4096,Count:4096)})
                .Select(e=>(e.Offset,e.Count,Bytes:Lazy(e.Offset,e.Count))).ToArray();
            var timings=new List<(string Name,double Ms,long Bytes,int Reads,int Seeks,long Kept)>();
            // Repeat in reverse order. Collect only managed garbage outside timing to limit retained array
            // memory in this test process; do not clear the OS cache or attempt to simulate a cold disk.
            foreach(var api in new[]{baseline,candidate,candidate,baseline}) {
                GC.Collect();GC.WaitForPendingFinalizers();GC.Collect();
                using var source=new CountingStream(File.OpenRead(big));
                int eager=0;
                var watch=Stopwatch.StartNew();
                using var slim=api.Read(source,length,(o,n)=>{eager++;return Lazy(o,n);},api.Name=="candidate");
                var ms=watch.Elapsed.TotalMilliseconds;
                var kept=Kept(slim);
                Check(eager==0 && slim.Length==length && samples.All(s=>ReadAt(slim,s.Offset,s.Count).AsSpan().SequenceEqual(s.Bytes)),
                    api.Name+" actual 288 MiB retained samples exact and no eager callback");
                timings.Add((api.Name,ms,source.BytesRead,source.Reads,source.Seeks,kept));
                Console.WriteLine($"BENCH {api.Name}: {ms:F1} ms, {source.BytesRead:N0} logical bytes, {source.Reads:N0} reads, {source.Seeks} seeks, {kept:N0} kept bytes");
            }
            var slow=timings.Where(x=>x.Name=="baseline").ToArray();
            var quick=timings.Where(x=>x.Name=="candidate").ToArray();
            Check(slow.All(x=>x.Bytes==length && x.Seeks==0) && quick.All(x=>x.Bytes==length-112L*MIB && x.Kept==x.Bytes-(4096-bigHeader.Length) && x.Seeks==3 && x.Reads<slow[0].Reads)
                && timings.All(x=>x.Kept==slow[0].Kept),"actual benchmark retained bytes identical, omitted 112 MiB not read, no extra seeks");
            Console.WriteLine($"BENCH mean baseline {slow.Average(x=>x.Ms):F1} ms; candidate {quick.Average(x=>x.Ms):F1} ms");
        }
    }
    Console.WriteLine($"All {checks} slim WAD seek checks passed.");
}
finally {
    var resolved=Path.GetFullPath(root);
    if(!resolved.StartsWith(Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar)+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase)
        || !Path.GetFileName(resolved).StartsWith("imlight-wad-seek-",StringComparison.Ordinal))throw new InvalidOperationException("Unsafe fixture root");
    Directory.Delete(resolved,recursive:true);
}

sealed record Entry(string Name,uint Offset,uint Size,uint CompressedSize,bool Compressed,byte[]? Payload);
enum SeekBehavior { Normal,NonSeekable,PositionUnsupported,LengthUnsupported,ThrowBefore,ReturnWrong,ThrowAfter,Irrecoverable,TruncateAfterSeek }

sealed class CountingStream(Stream source,SeekBehavior behavior=SeekBehavior.Normal):Stream {
    internal long BytesRead {get;private set;}
    internal int Reads {get;private set;}
    internal int Seeks {get;private set;}
    internal long LogicalPosition=>source.Position;
    public override bool CanRead=>true;
    public override bool CanSeek=>behavior!=SeekBehavior.NonSeekable;
    public override bool CanWrite=>false;
    public override long Length=>behavior==SeekBehavior.LengthUnsupported?throw new NotSupportedException():source.Length;
    public override long Position{
        get=>behavior==SeekBehavior.PositionUnsupported?throw new NotSupportedException():source.Position;
        set=>Seek(value,SeekOrigin.Begin);
    }
    public override int Read(byte[] buffer,int offset,int count){
        Reads++;var n=source.Read(buffer,offset,count);BytesRead+=n;return n;
    }
    public override int Read(Span<byte> buffer){
        Reads++;var n=source.Read(buffer);BytesRead+=n;return n;
    }
    public override long Seek(long offset,SeekOrigin origin){
        Seeks++;
        if(behavior==SeekBehavior.ThrowBefore || behavior==SeekBehavior.NonSeekable
            || (behavior==SeekBehavior.Irrecoverable && Seeks>1))throw new NotSupportedException();
        var position=source.Seek(offset,origin);
        if(Seeks==1) {
            if(behavior==SeekBehavior.ReturnWrong)return position+1;
            if(behavior==SeekBehavior.ThrowAfter || behavior==SeekBehavior.Irrecoverable)throw new IOException("Synthetic after-move seek failure");
            if(behavior==SeekBehavior.TruncateAfterSeek)source.SetLength(Math.Max(0,position-1));
        }
        return position;
    }
    public override void Flush(){}
    public override void SetLength(long value)=>throw new NotSupportedException();
    public override void Write(byte[] buffer,int offset,int count)=>throw new NotSupportedException();
    protected override void Dispose(bool disposing){if(disposing)source.Dispose();base.Dispose(disposing);}
}

sealed class CompiledSlim {
    private readonly Type type;
    internal CompiledSlim(string coreLibPath,string name) {
        Name=name;
        var full=Path.GetFullPath(coreLibPath);
        var context=new CoreLibContext(full,name);
        type=context.LoadFromAssemblyPath(full).GetType("Imlight.CoreLib.Shared.Resources.SlimWadStream",throwOnError:true)!;
    }
    internal string Name{get;}
    private const BindingFlags Flags=BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic;
    internal Stream Read(Stream source,long length,Func<long,int,byte[]> callback,bool seek) {
        var method=type.GetMethod("Read",Flags)!;
        return (Stream)method.Invoke(null,method.GetParameters().Length==3?[source,length,callback]:[source,length,callback,seek])!;
    }
    internal Stream Plain(string path)=>(Stream)type.GetMethod("ReadPlainFile",Flags)!.Invoke(null,[path])!;
}
sealed class CoreLibContext(string path,string name):AssemblyLoadContext(name){
    private readonly AssemblyDependencyResolver resolver=new(Path.Combine(Path.GetDirectoryName(path)!,"Imlight.Director.dll"));
    private readonly string folder=Path.GetDirectoryName(path)!;
    protected override Assembly? Load(AssemblyName name) {
        var file=resolver.ResolveAssemblyToPath(name);
        if(file is null){var nearby=Path.Combine(folder,name.Name+".dll");if(File.Exists(nearby))file=nearby;}
        return file is null?null:LoadFromAssemblyPath(file);
    }
}
