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

    // Real bounded-worker admission; tiny subtrees and one-CPU hosts stay serial, large hosts cap at four.
    Check(LocalSourceCopy.CompareWorkerCount(127, 32) == 1 && LocalSourceCopy.CompareWorkerCount(128, 1) == 1
        && LocalSourceCopy.CompareWorkerCount(4000, 4) == 2 && LocalSourceCopy.CompareWorkerCount(4000, 8) == 4
        && LocalSourceCopy.CompareWorkerCount(4000, 128) == 4, "worker cap and small-tree threshold");

    void ParallelFixture(string sourceDir, string previousDir, int count, string subtree = "data") {
        for (var i = 0; i < count; i++) {
            var name = $"{subtree}/item-{i:D3}.json";
            var content = "synthetic " + i.ToString("D3") + new string('x', 4096);
            Put(sourceDir, name, content, newTime);
            Put(previousDir, name, content, oldTime);
        }
    }

    a = Path.Combine(root, "parallel-checkout"); b = Path.Combine(root, "parallel-old"); c = Path.Combine(root, "parallel-new");
    ParallelFixture(a, b, 192);
    var messages = new List<string>();
    var progressClock = Stopwatch.StartNew();
    reused = LocalSourceCopy.Copy(a, c, b, messages.Add);
    Check(reused.Count == 192 && File.GetLastWriteTimeUtc(Path.Combine(c, "data/item-000.json")) == oldTime,
        "parallel exact files reuse and preserve old timestamps");
    Check(Manifest(a).SequenceEqual(Manifest(c)) && !Directory.Exists(Path.Combine(b, "data")),
        "parallel exact manifest and single-threaded directory move");
    var periodic = messages.Count(m => m.StartsWith("Checking local data", StringComparison.Ordinal));
    Check(messages.Any(m => m.Contains($"up to {LocalSourceCopy.CompareWorkerCount(192, Environment.ProcessorCount)} workers"))
        && messages.Last().Contains("192") && periodic <= 1 + progressClock.ElapsedMilliseconds / 2000,
        "throttled progress reports actual worker cap and reused count");

    // A mismatch in a parallel subtree cannot move it; the identical sibling still reuses independently.
    a = Path.Combine(root, "parallel-mismatch-checkout"); b = Path.Combine(root, "parallel-mismatch-old"); c = Path.Combine(root, "parallel-mismatch-new");
    ParallelFixture(a, b, 128, "data/bad");
    ParallelFixture(a, b, 128, "data/good");
    var badFile = Path.Combine(b, "data/bad/item-057.json");
    var badText = File.ReadAllText(badFile);
    Put(b, "data/bad/item-057.json", "Z" + badText[1..], newTime); // equal length and timestamp, different bytes
    var independentPrevious = Path.Combine(root, "parallel-mismatch-old-repeat");
    OldCopy(b, independentPrevious);
    reused = LocalSourceCopy.Copy(a, c, b);
    var repeated = Path.Combine(root, "parallel-mismatch-new-repeat");
    var reusedAgain = LocalSourceCopy.Copy(a, repeated, independentPrevious);
    Check(reused.Count == 128 && reusedAgain.Count == 128 && Directory.Exists(Path.Combine(b, "data/bad"))
        && !Directory.Exists(Path.Combine(b, "data/good")), "parallel mismatch fails closed and independently matched sibling reuses");
    Check(Manifest(a).SequenceEqual(Manifest(c)) && Manifest(c).SequenceEqual(Manifest(repeated)),
        "parallel fallback is byte-exact and deterministic across independent snapshots");

    // Test a namespace change after the plan was built but before workers compare. The second inventory
    // gate must catch the extra old entry, even though every planned pair still compares equal.
    a = Path.Combine(root, "parallel-stale-checkout"); b = Path.Combine(root, "parallel-stale-old"); c = Path.Combine(root, "parallel-stale-new");
    ParallelFixture(a, b, 128);
    var injected = false;
    reused = LocalSourceCopy.Copy(a, c, b, message => {
        if (!injected && message.StartsWith("Checking local data", StringComparison.Ordinal)) {
            injected = true;
            Put(b, "data/late-extra.json", "not in checkout", oldTime);
        }
    });
    Check(injected && reused.Count == 0 && File.Exists(Path.Combine(b, "data/late-extra.json"))
        && !File.Exists(Path.Combine(c, "data/late-extra.json")) && Manifest(a).SequenceEqual(Manifest(c)),
        "late extra old entry cannot move after all planned byte comparisons pass");

    // A content change after inventory, with unchanged size and timestamp, must still be read exactly.
    a = Path.Combine(root, "parallel-content-checkout"); b = Path.Combine(root, "parallel-content-old"); c = Path.Combine(root, "parallel-content-new");
    ParallelFixture(a, b, 128);
    injected = false;
    reused = LocalSourceCopy.Copy(a, c, b, message => {
        if (!injected && message.StartsWith("Checking local data", StringComparison.Ordinal)) {
            injected = true;
            var text = File.ReadAllText(Path.Combine(b, "data/item-100.json"));
            Put(b, "data/item-100.json", "Z" + text[1..], oldTime);
        }
    });
    Check(injected && reused.Count == 0 && Manifest(a).SequenceEqual(Manifest(c)),
        "same-size same-time edit between inventory and read is not trusted");

    // Inventory exclusions include entry type, exact spelling, and file attributes/mode.
    a = Path.Combine(root, "type-checkout"); b = Path.Combine(root, "type-old"); c = Path.Combine(root, "type-new");
    Put(a, "data/item.json", "file", newTime);
    Put(b, "data/item.json/old.txt", "directory", oldTime);
    reused = LocalSourceCopy.Copy(a, c, b);
    Check(reused.Count == 0 && File.ReadAllText(Path.Combine(c, "data/item.json")) == "file",
        "file versus directory type mismatch rejects relocation");

    a = Path.Combine(root, "case-checkout"); b = Path.Combine(root, "case-old"); c = Path.Combine(root, "case-new");
    Put(a, "data/Upper.json", "same", newTime);
    Put(b, "data/upper.json", "same", oldTime);
    reused = LocalSourceCopy.Copy(a, c, b);
    Check(reused.Count == 0 && Path.GetFileName(Directory.EnumerateFiles(Path.Combine(c, "data")).Single()) == "Upper.json",
        "ordinal case-only rename keeps authoritative spelling");

    a = Path.Combine(root, "attribute-checkout"); b = Path.Combine(root, "attribute-old"); c = Path.Combine(root, "attribute-new");
    Put(a, "data/file.json", "same", newTime);
    Put(b, "data/file.json", "same", oldTime);
    var attrPath = Path.Combine(b, "data/file.json");
    if (OperatingSystem.IsWindows()) {
        var attrs = File.GetAttributes(attrPath);
        File.SetAttributes(attrPath, attrs | FileAttributes.ReadOnly);
        try {
            reused = LocalSourceCopy.Copy(a, c, b);
            Check(reused.Count == 0 && File.ReadAllText(Path.Combine(c, "data/file.json")) == "same",
                "non-ordinary previous file attributes force copy");
        }
        finally {
            File.SetAttributes(attrPath, attrs);
        }
    }
    else {
        File.SetUnixFileMode(attrPath, UnixFileMode.UserRead);
        reused = LocalSourceCopy.Copy(a, c, b);
        Check(reused.Count == 0 && File.ReadAllText(Path.Combine(c, "data/file.json")) == "same",
            "Unix mode mismatch forces copy");
    }

    // A reparse directory points only to another synthetic fixture inside the unique test root.
    a = Path.Combine(root, "reparse-checkout"); b = Path.Combine(root, "reparse-old"); c = Path.Combine(root, "reparse-new");
    var linkTarget = Path.Combine(root, "reparse-target");
    Put(linkTarget, "file.json", "fixture", oldTime);
    Put(a, "data/link/file.json", "fixture", newTime);
    var link = Path.Combine(b, "data/link");
    Directory.CreateDirectory(Path.GetDirectoryName(link)!);
    if (OperatingSystem.IsWindows()) {
        // A normal in-fixture directory junction does not require developer-mode symlink privilege.
        var start = new ProcessStartInfo("powershell.exe") { UseShellExecute = false, CreateNoWindow = true };
        foreach (var arg in new[] { "-NoProfile", "-NonInteractive", "-Command",
            "New-Item -ItemType Junction -Path $env:IMLIGHT_FIXTURE_LINK -Target $env:IMLIGHT_FIXTURE_TARGET -ErrorAction Stop | Out-Null" }) {
            start.ArgumentList.Add(arg);
        }
        start.Environment["IMLIGHT_FIXTURE_LINK"] = link;
        start.Environment["IMLIGHT_FIXTURE_TARGET"] = linkTarget;
        using var process = Process.Start(start) ?? throw new InvalidOperationException("Fixture junction process failed");
        process.WaitForExit();
        if (process.ExitCode != 0) throw new InvalidOperationException("Fixture junction creation failed");
    }
    else {
        Directory.CreateSymbolicLink(link, linkTarget);
    }
    try {
        Check(File.GetAttributes(link).HasFlag(FileAttributes.ReparsePoint), "synthetic previous reparse confirmed");
        reused = LocalSourceCopy.Copy(a, c, b);
        Check(reused.Count == 0 && File.GetAttributes(link).HasFlag(FileAttributes.ReparsePoint)
            && !File.GetAttributes(Path.Combine(c, "data/link")).HasFlag(FileAttributes.ReparsePoint)
            && Manifest(a).SequenceEqual(Manifest(c)), "reparse previous subtree rejected, new tree ordinary and exact");
    }
    finally {
        // Remove only the link, not the in-fixture target.
        if (Directory.Exists(link)) Directory.Delete(link);
    }

    if (OperatingSystem.IsWindows()) {
        a = Path.Combine(root, "parallel-lock-checkout"); b = Path.Combine(root, "parallel-lock-old"); c = Path.Combine(root, "parallel-lock-new");
        ParallelFixture(a, b, 128);
        using (var held = new FileStream(Path.Combine(b, "data/item-077.json"), FileMode.Open, FileAccess.Read, FileShare.None)) {
            reused = LocalSourceCopy.Copy(a, c, b);
            Check(reused.Count == 0 && Directory.Exists(Path.Combine(b, "data"))
                && Manifest(a).SequenceEqual(Manifest(c)), "parallel locked previous read fails without moving any part of subtree");
        }
    }

    // Compare the actual local DownloadSourceAsync + ReusePreviousBuild entry points of the exact QA,
    // serial foundation, and candidate assemblies. No real game/client input or server process.
    if ((args.Length == 4 || args.Length == 5) && args[0] == "--compare-managers") {
        var count = args.Length == 5 ? int.Parse(args[4], System.Globalization.CultureInfo.InvariantCulture) : 4000;
        if (count < 128 || count > 10000) throw new ArgumentOutOfRangeException(nameof(count));
        var checkout = Path.Combine(root, "manager-bench-checkout");
        for (var i = 0; i < count; i++) {
            var content = "synthetic item " + i + new string('x', 3000 + i % 9 * 1000);
            Put(checkout, $"data/spiraldb/z{i / 25:D3}/item{i:D5}.json", content, newTime);
        }
        Put(checkout, "src/Imlight.Director/Imlight.Director.csproj", "<Project/>", newTime);
        Put(checkout, "src/Imlight.Director/changed.cs", "new", oldTime);
        Put(checkout, "submodule/Imcodec/src/Imcodec.ObjectProperty/GeneratorInput/types.json", "input", newTime);
        var checkoutBefore = Manifest(checkout);
        var apis = new[] {
            new SourceManagerApi(args[1], "qa"),
            new SourceManagerApi(args[2], "serial"),
            new SourceManagerApi(args[3], "parallel"),
            new SourceManagerApi(args[3], "parallel-repeat"),
            new SourceManagerApi(args[2], "serial-repeat"),
        };
        // Repeated rebuilds on the same private fixture, with the same pre-update contents and old data
        // timestamps restored by the real reuse path. Keep fixture setup outside timing and avoid writing
        // five redundant 4,000-file copies just to measure a read-heavy optimization.
        var install = Path.Combine(root, "manager-bench-install");
        var former = Path.Combine(install, "Source");
        OldCopy(checkout, former);
        foreach (var file in Directory.EnumerateFiles(Path.Combine(former, "data"), "*", SearchOption.AllDirectories)) {
            File.SetLastWriteTimeUtc(file, oldTime);
        }
        Put(former, "src/Imlight.Director/bin/result.dll", "cached build", oldTime);
        string[]? expected = null;
        foreach (var api in apis) {
            // Recreate the same changed-code and generator mismatch for the next update. All unchanged
            // data bytes/timestamps and the prior build cache are checked after each measured pass.
            Put(former, "src/Imlight.Director/changed.cs", "old", oldTime);
            Put(former, "submodule/Imcodec/src/Imcodec.ObjectProperty/GeneratorInput/types.json", "old", oldTime);
            using var steps = api.CreateSteps(install, checkout);
            var clock = Stopwatch.StartNew();
            await api.Prepare(steps);
            var prepareMs = clock.Elapsed.TotalMilliseconds;
            Put(former, "submodule/Imcodec/src/Imcodec.ObjectProperty/GeneratorInput/types.json", "generated new", oldTime);
            clock.Restart();
            var reusedBuild = api.Reuse(steps);
            var reuseMs = clock.Elapsed.TotalMilliseconds;
            var installed = Manifest(former);
            expected ??= installed;
            Check(expected.SequenceEqual(installed), api.Name + " actual compiled source copy+reuse manifest matches QA");
            Check(reusedBuild && File.Exists(Path.Combine(former, "src/Imlight.Director/bin/result.dll"))
                && Directory.EnumerateFiles(Path.Combine(former, "data"), "*", SearchOption.AllDirectories).All(file => File.GetLastWriteTimeUtc(file) == oldTime)
                && File.GetLastWriteTimeUtc(Path.Combine(former, "src/Imlight.Director/changed.cs")) > oldTime
                && File.GetLastWriteTimeUtc(Path.Combine(former, "submodule/Imcodec/src/Imcodec.ObjectProperty/GeneratorInput/types.json")) > oldTime
                && !Directory.Exists(former + ".previous"), api.Name + " actual build cache/all data timestamps/generated rewrite and cleanup");
            Console.WriteLine($"BENCH {api.Name}: {count} varied 3-11 KB data files; prepare={prepareMs:F0} ms, reuse={reuseMs:F0} ms, total={prepareMs+reuseMs:F0} ms");
        }
        Check(Manifest(checkout).SequenceEqual(checkoutBefore), "all actual compiled benchmark source copies leave checkout intact");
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
    var resolved = Path.GetFullPath(root);
    if (!resolved.StartsWith(Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
        || !Path.GetFileName(resolved).StartsWith("imlight-source-sync-", StringComparison.Ordinal)) {
        throw new InvalidOperationException("Unsafe fixture root");
    }
    Directory.Delete(resolved, recursive: true);
}

sealed class SourceManagerApi {
    private static readonly BindingFlags Flags = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
    private readonly Type setup;
    private readonly Type options;

    internal SourceManagerApi(string assemblyPath, string name) {
        Name = name;
        var full = Path.GetFullPath(assemblyPath);
        var context = new SourceManagerContext(full, name);
        var assembly = context.LoadFromAssemblyPath(full);
        setup = assembly.GetType("Imlight.Setup.SetupSteps", throwOnError: true)!;
        options = assembly.GetType("Imlight.Setup.SetupOptions", throwOnError: true)!;
    }

    internal string Name { get; }
    internal IDisposable CreateSteps(string install, string checkout) {
        var opts = options.GetMethod("Parse", Flags)!.Invoke(null, [new[] { "--prepare-update", "--dir", install, "--source-folder", checkout }]);
        return (IDisposable)Activator.CreateInstance(setup, Flags, null, [opts], null)!;
    }
    internal Task Prepare(IDisposable steps) => (Task)setup.GetMethod("DownloadSourceAsync", Flags)!.Invoke(steps, null)!;
    internal bool Reuse(IDisposable steps) => (bool)setup.GetMethod("ReusePreviousBuild", Flags)!.Invoke(steps, null)!;
}

sealed class SourceManagerContext(string assemblyPath, string name) : AssemblyLoadContext(name) {
    private readonly AssemblyDependencyResolver resolver = new(assemblyPath);
    protected override Assembly? Load(AssemblyName name) {
        var path = resolver.ResolveAssemblyToPath(name);
        return path is null ? null : LoadFromAssemblyPath(path);
    }
}
