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

namespace Imlight.Setup;

/// <summary>Materializes the current authoritative generator inputs, retaining only exact matches.</summary>
internal static class GeneratorInputFiles {
    private const string TYPE_INPUT = "submodule/Imcodec/src/Imcodec.ObjectProperty/GeneratorInput";
    private const string MESSAGE_INPUT = "submodule/Imcodec/src/Imcodec.MessageLayer/GeneratorInput";

    internal static bool SyncTypeDump(string source, string directory) {
        Directory.CreateDirectory(directory);
        var name = Path.GetFileName(source);
        // Preserve the existing type-dump selection rule; no other dump from a prior version remains here.
        foreach (var stale in Directory.EnumerateFiles(directory, "*.json")) {
            if (!string.Equals(Path.GetFileName(stale), name, StringComparison.OrdinalIgnoreCase)) {
                File.Delete(stale);
            }
        }

        var target = Path.Combine(directory, name);
        if (File.Exists(target) && SameBytes(source, target)) {
            return false;
        }

        File.Copy(source, target, overwrite: true);
        // File.Copy carries the source's old time, which might be older than a cached compilation.
        File.SetLastWriteTimeUtc(target, DateTime.UtcNow);
        return true;
    }

    internal static int SyncMessages(string directory, IReadOnlyList<(string Name, byte[] Bytes)> inputs) {
        Directory.CreateDirectory(directory);
        // Exact casing matches the original extraction, including on case-sensitive systems.
        var names = inputs.Select(input => input.Name).ToHashSet(StringComparer.Ordinal);
        // If the archive itself contains case variants, follow the old clear-and-write sequence exactly.
        var ambiguousCase = names.Count != names.ToHashSet(StringComparer.OrdinalIgnoreCase).Count;
        foreach (var stale in Directory.EnumerateFiles(directory, "*.xml")) {
            if (ambiguousCase || !names.Contains(Path.GetFileName(stale))) {
                File.Delete(stale);
            }
        }

        var written = 0;
        // Preserve archive order and the original precedence when multiple entries have the same base name.
        foreach (var (name, bytes) in inputs) {
            var target = Path.Combine(directory, name);
            if (File.Exists(target) && SameBytes(target, bytes)) {
                continue;
            }

            File.WriteAllBytes(target, bytes);
            written++;
        }

        return written;
    }

    // All comparisons read exact bytes; timestamps and sizes alone never authorize reuse.
    private static bool SameBytes(string first, string second) {
        using var a = File.OpenRead(first);
        using var b = File.OpenRead(second);
        if (a.Length != b.Length) {
            return false;
        }

        Span<byte> bufferA = stackalloc byte[8192];
        Span<byte> bufferB = stackalloc byte[8192];
        while (true) {
            var read = a.ReadAtLeast(bufferA, bufferA.Length, throwOnEndOfStream: false);
            if (b.ReadAtLeast(bufferB, read, throwOnEndOfStream: false) != read
                || !bufferA[..read].SequenceEqual(bufferB[..read])) {
                return false;
            }
            if (read < bufferA.Length) {
                return b.ReadByte() == -1;
            }
        }
    }

    private static bool SameBytes(string path, ReadOnlySpan<byte> expected) {
        using var stream = File.OpenRead(path);
        if (stream.Length != expected.Length) {
            return false;
        }

        Span<byte> buffer = stackalloc byte[8192];
        while (!expected.IsEmpty) {
            var count = Math.Min(buffer.Length, expected.Length);
            if (stream.ReadAtLeast(buffer, count, throwOnEndOfStream: false) != count
                || !buffer[..count].SequenceEqual(expected[..count])) {
                return false;
            }
            expected = expected[count..];
        }

        return stream.ReadByte() == -1;
    }

    /// <summary>CoreCompile cannot notice a removed AdditionalFile by comparing its timestamp.</summary>
    internal static bool HasRemovedInputs(string previousSource, string currentSource) {
        try {
            return Removed(previousSource, currentSource, TYPE_INPUT, "*.json", SearchOption.AllDirectories)
                || Removed(previousSource, currentSource, MESSAGE_INPUT, "*.xml", SearchOption.TopDirectoryOnly);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            // When we cannot prove the input set is safe, use a clean build.
            return true;
        }
    }

    private static bool Removed(string previousSource, string currentSource, string relative, string pattern, SearchOption search) {
        var previous = InputNames(Path.Combine(previousSource, relative), pattern, search);
        var current = InputNames(Path.Combine(currentSource, relative), pattern, search);
        return !previous.IsSubsetOf(current);
    }

    private static HashSet<string> InputNames(string directory, string pattern, SearchOption search) {
        try {
            if ((File.GetAttributes(directory) & FileAttributes.Directory) == 0) {
                throw new IOException($"The generator input path is not a directory: {directory}");
            }
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) {
            return new HashSet<string>(StringComparer.Ordinal);
        }

        return Directory.EnumerateFiles(directory, pattern, search)
            .Select(file => Path.GetRelativePath(directory, file)).ToHashSet(StringComparer.Ordinal);
    }
}
