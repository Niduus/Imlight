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
using System.Threading.Tasks;
using Imlight.Setup;

var root = Path.Combine(Path.GetTempPath(), "imlight-source-sync-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(root);
var oldTime = new DateTime(2020, 1, 2, 3, 4, 6, DateTimeKind.Utc);
var newTime = new DateTime(2026, 1, 2, 3, 4, 6, DateTimeKind.Utc);
var tests = 0;
void Check(bool condition, string label) {
    if (!condition) {
        throw new InvalidOperationException(label);
    }
    tests++;
    Console.WriteLine("PASS " + label);
}
static void Put(string dir, string relative, string content, DateTime time) {
    var file = Path.Combine(dir, relative);
    Directory.CreateDirectory(Path.GetDirectoryName(file)!);
    File.WriteAllText(file, content);
    File.SetLastWriteTimeUtc(file, time);
}
static string[] Fingerprints(string dir)
    => Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories)
        .Select(file => Path.GetRelativePath(dir, file) + ":" + Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file))))
        .OrderBy(v => v, StringComparer.Ordinal).ToArray();

static string[] Manifest(string dir)
    => Directory.EnumerateDirectories(dir, "*", SearchOption.AllDirectories)
        .Select(n => Path.GetRelativePath(dir, n) + "/")
        .Concat(Fingerprints(dir)).OrderBy(n => n, StringComparer.Ordinal).ToArray();

static void OldCopy(string from, string to) {
    Directory.CreateDirectory(to);
    foreach (var file in Directory.EnumerateFiles(from)) {
        if (!Path.GetFileName(file).Equals(".git", StringComparison.OrdinalIgnoreCase)) {
            File.Copy(file, Path.Combine(to, Path.GetFileName(file)), overwrite: true);
        }
    }
    foreach (var folder in Directory.EnumerateDirectories(from)) {
        if (!new[] { ".git", "bin", "obj", ".vs", ".idea" }.Contains(Path.GetFileName(folder), StringComparer.OrdinalIgnoreCase)) {
            OldCopy(folder, Path.Combine(to, Path.GetFileName(folder)));
        }
    }
}
void MatchExpected(string checkout, string output, string name) {
    var expected = Path.Combine(root, "expected-" + name);
    OldCopy(checkout, expected);
    Check(Manifest(expected).SequenceEqual(Manifest(output)), name + " selected manifest matches original copy");
}
try {
    // Fresh copy and exact matching old directory with separate generated input and cached projects.
    var a = Path.Combine(root, "checkout-a");
    var b = Path.Combine(root, "old-a");
    var c = Path.Combine(root, "new-a");
    Put(a, "data/small/a.txt", "abc", newTime);
    Put(a, "data/small/empty.txt", "", newTime);
    Directory.CreateDirectory(Path.Combine(a, "data/empty-dir"));
    Put(a, "src/code.cs", "code", newTime);
    Put(a, "submodule/Imcodec/src/Imcodec.ObjectProperty/GeneratorInput/types.json", "input", newTime);
    Put(a, "src/bin/build.dll", "output excluded", newTime);
    Put(a, "src/obj/generated.cs", "output excluded", newTime);
    Put(a, "src/.git", "git excluded", newTime);
    Put(a, ".git/config", "git excluded", newTime);
    Put(a, ".hidden/readme", "hidden included", newTime);
    Put(b, "data/small/a.txt", "abc", oldTime);
    Put(b, "data/small/empty.txt", "", oldTime);
    Directory.CreateDirectory(Path.Combine(b, "data/empty-dir"));
    Put(b, "src/code.cs", "code", oldTime);
    Put(b, "src/bin/build.dll", "old cache", oldTime);
    Put(b, "submodule/Imcodec/src/Imcodec.ObjectProperty/GeneratorInput/types.json", "old input", oldTime);

    var sourceBefore = Manifest(a);
    var cold = Path.Combine(root, "cold");
    Check(LocalSourceCopy.Copy(a, cold, Path.Combine(root, "absent")).Count == 0, "cold copy has no reused paths");
    MatchExpected(a, cold, "cold");
    var reused = LocalSourceCopy.Copy(a, c, b);
    Check(reused.Count == 2 && reused.Contains(Path.Combine(c, "data", "small", "a.txt")), "exact data reuse returns full verified paths");
    Check(!Directory.Exists(Path.Combine(b, "data")) && Directory.Exists(Path.Combine(c, "data/empty-dir")), "matched data tree moved, empty directory retained");
    Check(File.GetLastWriteTimeUtc(Path.Combine(c, "data/small/a.txt")) == oldTime, "matched data timestamp preserved");
    Check(File.Exists(Path.Combine(b, "src/bin/build.dll")) && File.Exists(Path.Combine(b, "src/code.cs")), "ordinary previous project and build cache left intact");
    Check(File.ReadAllText(Path.Combine(c, "submodule/Imcodec/src/Imcodec.ObjectProperty/GeneratorInput/types.json")) == "input"
        && File.Exists(Path.Combine(b, "submodule/Imcodec/src/Imcodec.ObjectProperty/GeneratorInput/types.json")), "generator inputs are copied, not moved or pre-admitted");
    Check(Manifest(a).SequenceEqual(sourceBefore), "authoritative checkout remains byte-identical");
    MatchExpected(a, c, "exact");

    // Same-size same-timestamp change cannot pass byte comparison. Extra/deleted/moved names cannot pass inventory.
    a = Path.Combine(root, "checkout-b"); b = Path.Combine(root, "old-b"); c = Path.Combine(root, "new-b");
    Put(a, "data/changed/file.txt", "new", oldTime);
    Put(b, "data/changed/file.txt", "old", oldTime);
    Put(a, "data/renamed/new.txt", "rename", oldTime);
    Put(b, "data/renamed/old.txt", "rename", oldTime);
    Put(a, "data/added/keep.txt", "keep", oldTime);
    Put(a, "data/added/new.txt", "add", oldTime);
    Put(b, "data/added/keep.txt", "keep", oldTime);
    Put(a, "data/deleted/keep.txt", "keep", oldTime);
    Put(b, "data/deleted/keep.txt", "keep", oldTime);
    Put(b, "data/deleted/extra.txt", "gone", oldTime);
    Put(a, "data/sibling/unchanged.txt", "same", newTime);
    Put(b, "data/sibling/unchanged.txt", "same", oldTime);
    sourceBefore = Manifest(a);
    reused = LocalSourceCopy.Copy(a, c, b);
    Check(reused.Count == 1 && reused.Contains(Path.Combine(c, "data/sibling/unchanged.txt".Replace('/', Path.DirectorySeparatorChar))), "only independently exact sibling reused");
    Check(File.ReadAllText(Path.Combine(c, "data/changed/file.txt")) == "new" && File.Exists(Path.Combine(b, "data/changed/file.txt")), "same length and time, different bytes copied");
    Check(!File.Exists(Path.Combine(c, "data/renamed/old.txt")) && !File.Exists(Path.Combine(c, "data/deleted/extra.txt")), "rename/deletion do not resurrect previous paths");
    MatchExpected(a, c, "changed");
    Check(Manifest(a).SequenceEqual(sourceBefore), "changed checkout remains byte-identical");

    // No admitted hidden or excluded entries can hitch a ride in a moved directory.
    a = Path.Combine(root, "checkout-c"); b = Path.Combine(root, "old-c"); c = Path.Combine(root, "new-c");
    Put(a, "data/dirty/file.txt", "x", newTime);
    Put(b, "data/dirty/file.txt", "x", oldTime);
    Put(a, "data/dirty/bin/ignored.dll", "output", newTime);
    Put(b, "data/dirty/bin/ignored.dll", "old output", oldTime);
    Put(a, "data/dirty/.git", "git", newTime);
    Put(b, "data/dirty/.git", "git", oldTime);
    Put(a, "data/.hidden/included.txt", "hidden", newTime);
    Put(b, "data/.hidden/included.txt", "hidden", oldTime);
    reused = LocalSourceCopy.Copy(a, c, b);
    Check(reused.Count == 0, "excluded or dot-directory entries force ordinary copy");
    Check(File.Exists(Path.Combine(b, "data/dirty/bin/ignored.dll")) && !File.Exists(Path.Combine(c, "data/dirty/bin/ignored.dll")), "build output retained only in former tree");
    Check(File.GetLastWriteTimeUtc(Path.Combine(c, "data/.hidden/included.txt")) == newTime, "hidden directory original copy timestamp behavior");
    MatchExpected(a, c, "skip");

    // A previous file which cannot safely be read is never reused. Windows denies even another read.
    if (OperatingSystem.IsWindows()) {
        a = Path.Combine(root, "checkout-d"); b = Path.Combine(root, "old-d"); c = Path.Combine(root, "new-d");
        Put(a, "data/locked/one.txt", "test", newTime);
        Put(b, "data/locked/one.txt", "test", oldTime);
        using (var held = new FileStream(Path.Combine(b, "data/locked/one.txt"), FileMode.Open, FileAccess.Read, FileShare.None)) {
            reused = LocalSourceCopy.Copy(a, c, b);
            Check(reused.Count == 0 && File.ReadAllText(Path.Combine(c, "data/locked/one.txt")) == "test", "locked previous file falls back to authoritative copy");
        }
    }

    // Optional actual manager integration test: no game/client data and no native process is involved.
    if (args.Length >= 2 && args[0] == "--manager") {
        var manager = Path.GetFullPath(args[1]);
        var resolver = new AssemblyDependencyResolver(manager);
        AssemblyLoadContext.Default.Resolving += (_, name) => {
            var path = resolver.ResolveAssemblyToPath(name);
            return path is null ? null : AssemblyLoadContext.Default.LoadFromAssemblyPath(path);
        };
        var assembly = AssemblyLoadContext.Default.LoadFromAssemblyPath(manager);
        var setup = assembly.GetType("Imlight.Setup.SetupSteps", throwOnError: true)!;
        var options = assembly.GetType("Imlight.Setup.SetupOptions", throwOnError: true)!;
        var flags = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        var checkout = Path.Combine(root, "actual-checkout");
        var install = Path.Combine(root, "actual-install");
        var former = Path.Combine(install, "Source");
        Put(checkout, "data/scene/unchanged.json", "{}", newTime);
        Put(former, "data/scene/unchanged.json", "{}", oldTime);
        Put(checkout, "src/Imlight.Director/Imlight.Director.csproj", "<Project/>", newTime);
        Put(checkout, "src/Imlight.Director/changed.cs", "new", oldTime);
        Put(former, "src/Imlight.Director/changed.cs", "old", oldTime);
        Put(former, "src/Imlight.Director/bin/result.dll", "cached build", oldTime);
        Put(checkout, "submodule/Imcodec/src/Imcodec.ObjectProperty/GeneratorInput/types.json", "input", newTime);
        Put(former, "submodule/Imcodec/src/Imcodec.ObjectProperty/GeneratorInput/types.json", "old", oldTime);
        // This is the actual local source branch of DownloadSourceAsync; a checked-out fixture submodule
        // prevents any network fallback. Simulate later generator writes, then hit actual reuse pass.
        var opts = options.GetMethod("Parse", flags)!.Invoke(null, [new[] { "--prepare-update", "--dir", install, "--source-folder", checkout }]);
        using var steps = (IDisposable)Activator.CreateInstance(setup, flags, null, [opts], null)!;
        await (Task)setup.GetMethod("DownloadSourceAsync", flags)!.Invoke(steps, null)!;
        Check(File.GetLastWriteTimeUtc(Path.Combine(former, "data/scene/unchanged.json")) == oldTime, "actual DownloadSourceAsync transfers verified data without timestamp rewrite");
        Put(former, "submodule/Imcodec/src/Imcodec.ObjectProperty/GeneratorInput/types.json", "generated new", oldTime);
        var result = (bool)setup.GetMethod("ReusePreviousBuild", flags)!.Invoke(steps, null)!;
        Check(result && File.Exists(Path.Combine(former, "src/Imlight.Director/bin/result.dll")), "actual cache reuse transferred previous bin");
        Check(File.GetLastWriteTimeUtc(Path.Combine(former, "data/scene/unchanged.json")) == oldTime, "actual reuse second pass preserves transferred data timestamps");
        Check(File.GetLastWriteTimeUtc(Path.Combine(former, "src/Imlight.Director/changed.cs")) > oldTime, "actual reuse dirties same-timestamp changed source");
        Check(File.GetLastWriteTimeUtc(Path.Combine(former, "submodule/Imcodec/src/Imcodec.ObjectProperty/GeneratorInput/types.json")) > oldTime, "actual reuse dirties later rewritten generator input");
        Check(!Directory.Exists(former + ".previous"), "actual reuse completes prior snapshot cleanup");
    }

    if (args.Contains("--benchmark", StringComparer.Ordinal)) {
        const int count = 4000;
        var checkout = Path.Combine(root, "bench-checkout");
        var oldBaseline = Path.Combine(root, "bench-old-baseline");
        var oldNew = Path.Combine(root, "bench-old-new");
        for (var i = 0; i < count; i++) {
            var path = $"data/f{i / 100:D3}/item{i:D5}.json";
            Put(checkout, path, "synthetic fixture " + i + new string('x', 90), newTime);
        }
        OldCopy(checkout, oldBaseline);
        OldCopy(checkout, oldNew);
        var targetBaseline = Path.Combine(root, "bench-target-baseline");
        var targetNew = Path.Combine(root, "bench-target-new");
        // Baseline includes the existing copy and timestamp-restore pass; identical 80 KiB shared
        // buffers on both sides to avoid attributing a separate buffer-pooling PR to this comparison.
        var clock = Stopwatch.StartNew();
        OldCopy(checkout, targetBaseline);
        var ba = new byte[81920]; var bb = new byte[81920];
        foreach (var old in Directory.EnumerateFiles(oldBaseline, "*", SearchOption.AllDirectories)) {
            var target = Path.Combine(targetBaseline, Path.GetRelativePath(oldBaseline, old));
            using (var sa = File.OpenRead(old))
            using (var sb = File.OpenRead(target)) {
                while (true) {
                    var n = sa.ReadAtLeast(ba, ba.Length, throwOnEndOfStream: false);
                    if (sb.ReadAtLeast(bb, n, throwOnEndOfStream: false) != n || !ba.AsSpan(0, n).SequenceEqual(bb.AsSpan(0, n))) {
                        throw new InvalidDataException("Benchmark expected equal files");
                    }
                    if (n < ba.Length) break;
                }
            }
            File.SetLastWriteTimeUtc(target, File.GetLastWriteTimeUtc(old));
        }
        Directory.Delete(oldBaseline, recursive: true);
        var baselineMs = clock.Elapsed.TotalMilliseconds;
        clock.Restart();
        reused = LocalSourceCopy.Copy(checkout, targetNew, oldNew);
        Directory.Delete(oldNew, recursive: true);
        var newMs = clock.Elapsed.TotalMilliseconds;
        Check(reused.Count == count && Manifest(targetBaseline).SequenceEqual(Manifest(targetNew)), "benchmark exact manifest match");
        Console.WriteLine($"BENCH synthetic unchanged {count} small files: old copy+compare+cleanup {baselineMs:F0} ms; reuse+cleanup {newMs:F0} ms");
    }
    Console.WriteLine($"All {tests} source sync checks passed.");
}
finally {
    // The test root is a unique directory created by this process, never an installation.
    Directory.Delete(root, recursive: true);
}
