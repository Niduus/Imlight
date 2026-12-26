using System.Security.Cryptography;
using System.Text.Json;
using Imlight.Setup;

static void Check(bool condition, string name) {
    if (!condition) {
        throw new InvalidOperationException(name);
    }

    Console.WriteLine("PASS " + name);
}

static string Digest(byte[] data) => Convert.ToHexString(SHA256.HashData(data), 0, 16);

// All files in this check are synthetic and stay in a new, test-owned folder.
var root = Path.Combine(Path.GetTempPath(), "imlight-install-copy-check-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(root);
try {
    var source = Path.Combine(root, "incoming.bin");
    var target = Path.Combine(root, "installed.bin");
    var manifestPath = Path.Combine(root, ShippedExtraFiles.FILE_NAME);
    var shipped = ShippedExtraFiles.Load(root);
    var sample = new byte[81920 * 2];
    new Random(123).NextBytes(sample);

    foreach (var size in new[] { 0, 3, 81919, 81920, 81921, sample.Length }) {
        var data = sample[..size];
        File.WriteAllBytes(source, data);
        File.WriteAllBytes(target, data);
        var relative = $"spiraldb-extra/equal-{size}.bin";
        Check(shipped.AddAndCompare(relative, source, target), $"equal bytes: {size}");
        shipped.Save(root);
        var inventory = JsonSerializer.Deserialize<Dictionary<string, List<string>>>(File.ReadAllText(manifestPath))!;
        Check(inventory[relative].SequenceEqual(new[] { Digest(data) }), $"record exact incoming hash: {size}");
        if (size > 0) {
            var different = (byte[])data.Clone();
            different[^1] ^= 1;
            File.WriteAllBytes(target, different);
            Check(!shipped.AddAndCompare(relative, source, target), $"different final byte: {size}");
        }
    }

    File.WriteAllBytes(source, sample);
    File.WriteAllBytes(target, new byte[1]);
    Check(!shipped.AddAndCompare("spiraldb-extra/different-size", source, target), "different length");
    Check(!shipped.AddAndCompare("spiraldb-extra/missing-target", source, Path.Combine(root, "missing")), "missing target");
    bool threw = false;
    try {
        shipped.AddAndCompare("spiraldb-extra/missing-source", Path.Combine(root, "missing"), target);
    }
    catch (IOException) {
        threw = true;
    }

    Check(threw, "incoming hash failures propagate");

    if (OperatingSystem.IsWindows()) {
        File.WriteAllBytes(target, sample);
        using var locked = new FileStream(target, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Check(!shipped.AddAndCompare("spiraldb-extra/locked-target", source, target), "locked comparison target");
    }

    var relativeKnown = "spiraldb-extra/known";
    File.WriteAllBytes(target, sample);
    shipped.Add(relativeKnown, source);
    shipped.Save(root);
    var previous = ShippedExtraFiles.Load(root);
    Check(previous.KeepReason(relativeKnown, target) is null, "known unchanged version not protected from update");
    File.WriteAllBytes(target, new byte[] { 1, 2, 3 });
    Check(previous.KeepReason(relativeKnown, target) is not null, "modified historical file protected");
    File.Delete(target);
    Check(previous.KeepReason(relativeKnown, target) is not null, "deleted historical file protected");
    previous.Save(root);
    var recorded = JsonSerializer.Deserialize<Dictionary<string, List<string>>>(File.ReadAllText(manifestPath))!;
    Check(recorded["spiraldb-extra/different-size"].Contains(Digest(sample)), "length mismatch still records incoming hash");
    Check(recorded["spiraldb-extra/missing-target"].Contains(Digest(sample)), "missing target still records incoming hash");
    Check(!OperatingSystem.IsWindows() || recorded["spiraldb-extra/locked-target"].Contains(Digest(sample)), "comparison failure still records incoming hash");
}
finally {
    // No subdirectories are created by this check; remove only its known test files.
    foreach (var name in new[] { "incoming.bin", "installed.bin", ShippedExtraFiles.FILE_NAME, ShippedExtraFiles.FILE_NAME + ".saving" }) {
        File.Delete(Path.Combine(root, name));
    }

    Directory.Delete(root);
}
