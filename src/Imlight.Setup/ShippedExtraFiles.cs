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
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;

namespace Imlight.Setup;

/// <summary>
/// The spiraldb-extra files each update put in the server folder, by every version of them Imlight ever shipped. A
/// file that is none of those was changed on this PC, so an update keeps it, and a shipped file that is gone was
/// deleted on this PC (such as an area deleted on the Customs tab), so an update does not bring it back. Before the
/// first update with this list, every file counts as shipped.
/// </summary>
internal sealed class ShippedExtraFiles {

    internal const string FILE_NAME = "spiraldb-extra-shipped.json";
    private const string PREFIX = "spiraldb-extra/";

    private readonly Dictionary<string, HashSet<string>> _versions;
    private readonly bool _known;
    // One history instance is used for the sequential install pass. Reuse its buffers; never share them across passes.
    private byte[]? _incomingBuffer;
    private byte[]? _installedBuffer;

    private ShippedExtraFiles(Dictionary<string, HashSet<string>> versions, bool known) {
        _versions = versions;
        _known = known;
    }

    internal static bool Covers(string relative) => relative.StartsWith(PREFIX, StringComparison.OrdinalIgnoreCase);

    internal static ShippedExtraFiles Load(string serverFolder) {
        var versions = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        var file = Path.Combine(serverFolder, FILE_NAME);
        try {
            if (File.Exists(file) && JsonSerializer.Deserialize<Dictionary<string, List<string>>>(File.ReadAllText(file)) is { } saved) {
                foreach (var (path, hashes) in saved) {
                    versions[path] = new HashSet<string>(hashes, StringComparer.OrdinalIgnoreCase);
                }

                return new ShippedExtraFiles(versions, known: true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) {
            SetupLog.Detail($"Could not read {FILE_NAME} ({ex.Message}); this update replaces the shipped files as before.");
        }

        return new ShippedExtraFiles(versions, known: false);
    }

    /// <summary>
    /// Whether the update leaves the file on this PC as it is, and why. Called before the shipped file is copied.
    /// </summary>
    internal string? KeepReason(string relative, string target) {
        if (!_known || !_versions.TryGetValue(relative, out var shipped)) {
            // Not shipped by an earlier update (or no list yet): the shipped file goes in.
            return null;
        }

        if (!File.Exists(target)) {
            return "it was deleted on this PC";
        }

        return shipped.Contains(Hash(target)) ? null : "it was changed on this PC";
    }

    /// <summary>
    /// Whether a spiraldb-extra file was made or changed on this PC rather than shipped as it is (the Share tab's own
    /// customs). Without the list it cannot tell, and says fallback.
    /// </summary>
    internal bool IsOwn(string relative, string file, bool fallback) {
        if (!_known) {
            return fallback;
        }

        return !_versions.TryGetValue(relative, out var shipped) || !shipped.Contains(Hash(file));
    }

    // A backup uses its own loaded, read-only history. Unknown files need no hashing at all.
    internal bool HasHistoryFor(string relative) => _known && _versions.ContainsKey(relative);

    /// <summary>Compares the currently held input stream with the same shipped history as IsOwn.</summary>
    internal bool IsOwnContent(string relative, Stream stream)
        => !_known || !_versions.TryGetValue(relative, out var shipped) || !shipped.Contains(Hash(stream));

    /// <summary>Notes the version this update ships, so a later update knows it as Imlight's own.</summary>
    internal void Add(string relative, string shippedFile) {
        if (!_versions.TryGetValue(relative, out var hashes)) {
            _versions[relative] = hashes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        }

        hashes.Add(Hash(shippedFile));
    }

    /// <summary>
    /// For a file not already explicitly kept, decides whether a previously shipped version must be preserved,
    /// records the incoming version, and checks exact byte equality. Each opened file is read only once.
    /// </summary>
    internal (string? KeepReason, bool SameFile) AssessAndRecord(string relative, string shippedFile, string target) {
        // Check history before recording this update's incoming hash. A locally changed or deleted version stays kept.
        _versions.TryGetValue(relative, out var history);
        var consultHistory = _known && history is not null;
        if (consultHistory && !File.Exists(target)) {
            Add(relative, shippedFile);
            return ("it was deleted on this PC", false);
        }

        // The historical check formerly opened the installed file with FileShare.Read. Failure there still aborts
        // the update. With no history, failure to open/read the target is simply a failed equality comparison.
        using var historicalTarget = consultHistory ? File.OpenRead(target) : null;
        // Recording the incoming hash still requires a readable source and uses the same share mode as Hash().
        using var incoming = File.OpenRead(shippedFile);
        using var comparisonTarget = consultHistory ? null : OpenComparisonTarget(target, incoming.Length);
        var installed = historicalTarget ?? comparisonTarget;
        if (installed is null) {
            Record(relative, FormatHash(SHA256.HashData(incoming)));
            return (null, false);
        }

        var compared = CompareAndHash(incoming, installed, consultHistory);
        var reason = consultHistory && !history!.Contains(compared.InstalledHash!) ? "it was changed on this PC" : null;
        Record(relative, compared.IncomingHash);
        return (reason, reason is null && compared.SameFile);
    }

    private void Record(string relative, string hash) {
        if (!_versions.TryGetValue(relative, out var hashes)) {
            _versions[relative] = hashes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        }

        hashes.Add(hash);
    }

    private static FileStream? OpenComparisonTarget(string target, long length) {
        try {
            var info = new FileInfo(target);
            if (!info.Exists || info.Length != length) {
                return null;
            }

            return new FileStream(target, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            return null;
        }
    }

    // If the target's history matters, both streams must be hashed to completion even after an unequal chunk.
    // Equality is always checked against the actual bytes, not their (truncated or persisted) hashes.
    private (string IncomingHash, string? InstalledHash, bool SameFile) CompareAndHash(Stream incoming, Stream installed, bool hashInstalled) {
        bool equal;
        try {
            equal = incoming.Length == installed.Length;
        }
        catch (Exception ex) when (!hashInstalled && (ex is IOException or UnauthorizedAccessException)) {
            equal = false;
        }

        if (!equal) {
            var installedHash = hashInstalled ? FormatHash(SHA256.HashData(installed)) : null;
            return (FormatHash(SHA256.HashData(incoming)), installedHash, false);
        }

        using var incomingHash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        using var installedHashState = hashInstalled ? IncrementalHash.CreateHash(HashAlgorithmName.SHA256) : null;
        var incomingBytes = _incomingBuffer ??= new byte[81920];
        var installedBytes = _installedBuffer ??= new byte[81920];
        var incomingDone = false;
        var installedDone = false;
        while (!incomingDone || (hashInstalled && !installedDone)) {
            var readIncoming = 0;
            if (!incomingDone) {
                readIncoming = incoming.ReadAtLeast(incomingBytes, incomingBytes.Length, throwOnEndOfStream: false);
                incomingHash.AppendData(incomingBytes, 0, readIncoming);
                incomingDone = readIncoming < incomingBytes.Length;
            }

            var readInstalled = 0;
            if (!installedDone && (hashInstalled || equal)) {
                try {
                    readInstalled = installed.ReadAtLeast(installedBytes, installedBytes.Length, throwOnEndOfStream: false);
                    installedHashState?.AppendData(installedBytes, 0, readInstalled);
                    installedDone = readInstalled < installedBytes.Length;
                }
                catch (Exception ex) when (!hashInstalled && (ex is IOException or UnauthorizedAccessException)) {
                    equal = false;
                    installedDone = true;
                }
            }

            if (equal && (readIncoming != readInstalled || !incomingBytes.AsSpan(0, readIncoming).SequenceEqual(installedBytes.AsSpan(0, readInstalled)))) {
                equal = false;
            }
        }

        return (FormatHash(incomingHash.GetHashAndReset()), installedHashState is not null ? FormatHash(installedHashState.GetHashAndReset()) : null, equal);
    }

    internal void Save(string serverFolder) {
        var file = Path.Combine(serverFolder, FILE_NAME);
        var sorted = _versions.OrderBy(v => v.Key, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(v => v.Key, v => v.Value.Order(StringComparer.OrdinalIgnoreCase).ToList());
        File.WriteAllText(file + ".saving", JsonSerializer.Serialize(sorted));
        File.Move(file + ".saving", file, overwrite: true);
    }

    private static string Hash(string file) {
        using var stream = File.OpenRead(file);

        return Hash(stream);
    }

    private static string Hash(Stream stream) {
        return FormatHash(SHA256.HashData(stream));
    }

    // 16 bytes are plenty to tell versions of one file apart. Actual file equality is still byte-for-byte.
    private static string FormatHash(byte[] hash) => Convert.ToHexString(hash, 0, 16);

}
