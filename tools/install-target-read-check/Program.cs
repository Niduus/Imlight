using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Security.Cryptography;
using System.Text.Json;
using Imlight.Setup;

static void Check(bool condition, string label) {
    if (!condition) {
        throw new InvalidOperationException(label);
    }

    Console.WriteLine("PASS " + label);
}

static string Digest(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes), 0, 16);

// Exercise the actual read loop with counting streams as well as the file-based entry point below.
var pair = typeof(ShippedExtraFiles).GetMethod("CompareAndHash", BindingFlags.Instance | BindingFlags.NonPublic)
    ?? throw new InvalidOperationException("Comparison method missing");
var comparisonHistory = ShippedExtraFiles.Load(Path.Combine(Path.GetTempPath(), "imlight-target-read-counter-" + Guid.NewGuid().ToString("N")));
var incomingBuffer = typeof(ShippedExtraFiles).GetField("_incomingBuffer", BindingFlags.Instance | BindingFlags.NonPublic)!;
var installedBuffer = typeof(ShippedExtraFiles).GetField("_installedBuffer", BindingFlags.Instance | BindingFlags.NonPublic)!;
Check(incomingBuffer.GetValue(comparisonHistory) is null && installedBuffer.GetValue(comparisonHistory) is null, "comparison buffers allocated lazily");
(string IncomingHash, string? InstalledHash, bool SameFile) Compare(Stream incoming, Stream installed, bool known) {
    try {
        return ((string, string?, bool))pair.Invoke(comparisonHistory, [incoming, installed, known])!;
    }
    catch (TargetInvocationException ex) when (ex.InnerException is not null) {
        ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
        throw;
    }
}

var sample = new byte[81920 * 2 + 1];
new Random(42).NextBytes(sample);
foreach (var length in new[] { 0, 1, 81919, 81920, 81921, sample.Length }) {
    var data = sample[..length];
    using var incoming = new CountingStream(data);
    using var installed = new CountingStream(data);
    var result = Compare(incoming, installed, known: true);
    Check(result.SameFile && result.IncomingHash == Digest(data) && result.InstalledHash == Digest(data), $"exact equality and both hashes: {length}");
    Check(incoming.BytesRead == length && installed.BytesRead == length, $"one complete read of each stream: {length}");
}

var firstIncomingBuffer = incomingBuffer.GetValue(comparisonHistory);
var firstInstalledBuffer = installedBuffer.GetValue(comparisonHistory);
using (var incoming = new CountingStream(sample))
using (var installed = new CountingStream(sample)) {
    Compare(incoming, installed, known: true);
}
Check(ReferenceEquals(firstIncomingBuffer, incomingBuffer.GetValue(comparisonHistory)) && ReferenceEquals(firstInstalledBuffer, installedBuffer.GetValue(comparisonHistory)), "same install reuses both fixed buffers");
var separateHistory = ShippedExtraFiles.Load(Path.Combine(Path.GetTempPath(), "imlight-target-read-separate-" + Guid.NewGuid().ToString("N")));
using (var incoming = new CountingStream(sample))
using (var installed = new CountingStream(sample)) {
    pair.Invoke(separateHistory, [incoming, installed, true]);
}
Check(!ReferenceEquals(firstIncomingBuffer, incomingBuffer.GetValue(separateHistory)) && !ReferenceEquals(firstInstalledBuffer, installedBuffer.GetValue(separateHistory)), "distinct install passes never share buffers");

var changed = (byte[])sample.Clone();
changed[0] ^= 1;
using (var incoming = new CountingStream(sample))
using (var installed = new CountingStream(changed)) {
    var result = Compare(incoming, installed, known: true);
    Check(!result.SameFile && result.IncomingHash == Digest(sample) && result.InstalledHash == Digest(changed), "early mismatch still hashes both complete files");
    Check(incoming.BytesRead == sample.Length && installed.BytesRead == changed.Length, "both files read exactly once even with early mismatch");
}

using (var incoming = new CountingStream(sample))
using (var installed = new CountingStream(changed[..(changed.Length - 1)])) {
    var result = Compare(incoming, installed, known: true);
    Check(!result.SameFile && result.IncomingHash == Digest(sample) && result.InstalledHash == Digest(changed[..(changed.Length - 1)]), "different length still hashes both historical files");
    Check(incoming.BytesRead == sample.Length && installed.BytesRead == changed.Length - 1, "different length requires only a single full read");
}

using (var incoming = new CountingStream(sample))
using (var installed = new CountingStream(changed, failAfter: 81920)) {
    bool threw = false;
    try {
        Compare(incoming, installed, known: true);
    }
    catch (IOException) {
        threw = true;
    }

    Check(threw, "historical target mid-read failure propagates");
}

using (var incoming = new CountingStream(sample))
using (var installed = new CountingStream(sample, failAfter: 81920)) {
    var result = Compare(incoming, installed, known: false);
    Check(!result.SameFile && result.IncomingHash == Digest(sample) && result.InstalledHash is null && incoming.BytesRead == sample.Length, "ordinary target read failure returns false and finishes incoming hash");
}

using (var incoming = new CountingStream(sample, failAfter: 81920))
using (var installed = new CountingStream(sample)) {
    bool threw = false;
    try {
        Compare(incoming, installed, known: false);
    }
    catch (IOException) {
        threw = true;
    }

    Check(threw, "incoming mid-read failure propagates");
}

var root = Path.Combine(Path.GetTempPath(), "imlight-target-read-check-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(root);
try {
    var source = Path.Combine(root, "incoming.bin");
    var target = Path.Combine(root, "installed.bin");
    var manifestPath = Path.Combine(root, ShippedExtraFiles.FILE_NAME);
    var relative = "spiraldb-extra/example.bin";
    File.WriteAllBytes(source, sample);
    File.WriteAllBytes(target, sample);
    var cold = ShippedExtraFiles.Load(root);
    var decision = cold.AssessAndRecord(relative, source, target);
    Check(decision.KeepReason is null && decision.SameFile, "first-run equality without stored history");
    cold.Save(root);
    var recorded = JsonSerializer.Deserialize<Dictionary<string, List<string>>>(File.ReadAllText(manifestPath))!;
    Check(recorded[relative].SequenceEqual(new[] { Digest(sample) }), "legacy-compatible saved history format");

    var old = ShippedExtraFiles.Load(root);
    File.WriteAllBytes(source, changed);
    decision = old.AssessAndRecord(relative, source, target);
    Check(decision.KeepReason is null && !decision.SameFile, "recognized historical version eligible for replacement");
    old.Save(root);
    var older = ShippedExtraFiles.Load(root);
    decision = older.AssessAndRecord(relative, source, target);
    Check(decision.KeepReason is null && !decision.SameFile, "older version remains recognized after a newer hash recorded");

    var custom = (byte[])changed.Clone();
    custom[^1] ^= 1;
    File.WriteAllBytes(target, custom);
    File.WriteAllBytes(source, custom);
    decision = older.AssessAndRecord(relative, source, target);
    Check(decision.KeepReason == "it was changed on this PC" && !decision.SameFile, "custom target remains protected even when it equals incoming bytes");
    older.Save(root);
    var deleted = ShippedExtraFiles.Load(root);
    File.Delete(target);
    decision = deleted.AssessAndRecord(relative, source, target);
    Check(decision.KeepReason == "it was deleted on this PC" && !decision.SameFile, "deleted historical target remains deleted");
    Check(!deleted.AssessAndRecord("spiraldb-extra/no-history", source, target).SameFile, "unknown missing target is eligible for copy");

    File.WriteAllBytes(target, sample);
    if (OperatingSystem.IsWindows()) {
        using (var locked = new FileStream(target, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) {
            bool threw = false;
            try {
                deleted.AssessAndRecord(relative, source, target);
            }
            catch (IOException) {
                threw = true;
            }

            Check(threw, "known locked target still aborts historical hash");
            Check(!deleted.AssessAndRecord("spiraldb-extra/no-history-lock", source, target).SameFile, "unknown locked target only fails exact comparison");
        }

        using (var locked = new FileStream(source, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) {
            bool threw = false;
            try {
                deleted.AssessAndRecord(relative, source, target);
            }
            catch (IOException) {
                threw = true;
            }

            Check(threw, "locked incoming file still aborts update");
        }
    }

    File.Delete(source);
    bool missingThrew = false;
    try {
        deleted.AssessAndRecord(relative, source, target);
    }
    catch (IOException) {
        missingThrew = true;
    }

    Check(missingThrew, "missing incoming file still aborts update");
    bool invalidSourceThrew = false;
    try {
        deleted.AssessAndRecord(relative, root, target);
    }
    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
        invalidSourceThrew = true;
    }

    Check(invalidSourceThrew, "directory as incoming file still aborts update");
    File.WriteAllBytes(source, sample);
    Check(!deleted.AssessAndRecord("spiraldb-extra/unknown-directory", source, root).SameFile, "directory as unknown target is never equal to a file");
    Check(deleted.AssessAndRecord(relative, source, root).KeepReason == "it was deleted on this PC", "directory as historical target remains treated as a deleted file");
}
finally {
    // Only the explicitly named synthetic test files in the new test-owned directory are removed.
    foreach (var name in new[] { "incoming.bin", "installed.bin", ShippedExtraFiles.FILE_NAME, ShippedExtraFiles.FILE_NAME + ".saving" }) {
        File.Delete(Path.Combine(root, name));
    }

    Directory.Delete(root);
}

sealed class CountingStream(byte[] data, int? failAfter = null) : Stream {
    private readonly MemoryStream _inner = new(data, writable: false);
    internal long BytesRead { get; private set; }
    public override bool CanRead => true;
    public override bool CanSeek => true;
    public override bool CanWrite => false;
    public override long Length => _inner.Length;
    public override long Position { get => _inner.Position; set => _inner.Position = value; }
    public override int Read(Span<byte> buffer) {
        if (failAfter is int limit && BytesRead >= limit) {
            throw new IOException("synthetic read failure");
        }

        var read = _inner.Read(buffer);
        BytesRead += read;
        return read;
    }

    public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));
    public override long Seek(long offset, SeekOrigin origin) => _inner.Seek(offset, origin);
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Flush() { }
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    protected override void Dispose(bool disposing) {
        if (disposing) {
            _inner.Dispose();
        }

        base.Dispose(disposing);
    }
}
