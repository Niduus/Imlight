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
using System.Threading.Tasks;
using Imlight.Setup;

static void Check(bool condition, string name) {
    if (!condition) throw new InvalidOperationException(name);
    Console.WriteLine("PASS " + name);
}
var temp = Path.Combine(Path.GetTempPath(), "imlight-file-compare-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(temp);
try {
    var left = Path.Combine(temp, "a.bin");
    var right = Path.Combine(temp, "b.bin");
    var comparer = new FileByteComparer();
    var rng = new Random(744);
    foreach (var length in new[] { 0, 1, 100, 81919, 81920, 81921, 163840, 163841, 1000000 }) {
        var bytes = new byte[length]; rng.NextBytes(bytes);
        File.WriteAllBytes(left, bytes); File.WriteAllBytes(right, bytes);
        Check(comparer.SameSourceBytes(left, right) && comparer.SameInstalledFile(left, right), $"equal {length}");
        if (length > 0) {
            foreach (var index in new HashSet<int> { 0, length / 2, length - 1 }) {
                bytes[index] ^= 1; File.WriteAllBytes(right, bytes);
                Check(!comparer.SameSourceBytes(left, right) && !comparer.SameInstalledFile(left, right), $"different {length} at {index}");
                bytes[index] ^= 1;
            }
        }
        File.WriteAllBytes(right, new byte[length + 1]);
        Check(!comparer.SameSourceBytes(left, right) && !comparer.SameInstalledFile(left, right), $"different length {length}");
    }
    File.Delete(right);
    Check(!comparer.SameInstalledFile(left, right), "missing installed target is false");
    bool missing = false;
    try { comparer.SameSourceBytes(left, right); } catch (IOException) { missing = true; }
    Check(missing, "missing source-copy comparison preserves exception for fallback");
    File.WriteAllBytes(left, [1,2,3]); File.WriteAllBytes(right, [1,2,3]);
    Check(comparer.SameSourceBytes(left,right) && comparer.SameInstalledFile(left,right), "buffers reusable after error");
    Check(Parallel.For(0, 16, i => { var c = new FileByteComparer(); if (!c.SameSourceBytes(left,right)) throw new Exception("parallel mismatch"); }).IsCompleted, "independent operation buffers");
    // Same exact routine, comparing a small realistic file repeatedly: only allocation policy differs.
    const int count = 3000;
    (long bytes, double ms) Measure(bool reuse) {
        var watch = Stopwatch.StartNew();
        long allocated = GC.GetAllocatedBytesForCurrentThread();
        for(int i=0; i<count; i++) {
            var c = reuse ? comparer : new FileByteComparer();
            if (!c.SameSourceBytes(left,right) || !c.SameInstalledFile(left,right)) throw new Exception("benchmark mismatch");
        }
        return (GC.GetAllocatedBytesForCurrentThread()-allocated, watch.Elapsed.TotalMilliseconds);
    }
    var old = Measure(false); var next = Measure(true);
    Console.WriteLine($"{count * 2} exact comparisons: per-iteration buffers {old.bytes:N0} bytes, {old.ms:F1} ms; reused {next.bytes:N0} bytes, {next.ms:F1} ms");
    Check(next.bytes < old.bytes / 10, "allocation reduced at least 90%");
}
finally { Directory.Delete(temp, recursive:true); }
