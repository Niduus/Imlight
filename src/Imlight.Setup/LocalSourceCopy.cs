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

/// <summary>
/// Copies an editable local checkout into a fresh working tree. Reuse is deliberately limited to the
/// large data tree: generator inputs and build outputs elsewhere are still handled by setup's existing
/// prepare/reuse sequence. Only an exact, ordinary directory tree in the private previous snapshot can
/// be moved, and a failed match takes the ordinary copy path.
/// </summary>
internal static class LocalSourceCopy {
    private static readonly string[] SKIPPED_FOLDERS = [".git", "bin", "obj", ".vs", ".idea"];

    /// <returns>Full paths whose original build timestamps were preserved by exact data-tree reuse.</returns>
    internal static HashSet<string> Copy(string from, string to, string previous) {
        var reused = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var buffers = (A: new byte[81920], B: new byte[81920]);
        var eligible = OrdinaryDirectory(from) && OrdinaryDirectory(previous);
        CopyTree(from, to, previous, reused, buffers, isRoot: true, insideData: false, eligible);

        return reused;
    }

    private static bool SkipFolder(string name)
        => SKIPPED_FOLDERS.Contains(name, StringComparer.OrdinalIgnoreCase);

    private static void CopyTree(string from, string to, string previous, HashSet<string> reused,
        (byte[] A, byte[] B) buffers, bool isRoot, bool insideData, bool eligible) {
        Directory.CreateDirectory(to);
        eligible = eligible && OrdinaryDirectory(from) && OrdinaryDirectory(to) && OrdinaryDirectory(previous);
        foreach (var file in Directory.EnumerateFiles(from)) {
            // A submodule's .git is a file pointing into the parent's .git folder.
            if (!Path.GetFileName(file).Equals(".git", StringComparison.OrdinalIgnoreCase)) {
                File.Copy(file, Path.Combine(to, Path.GetFileName(file)), overwrite: true);
            }
        }

        foreach (var folder in Directory.EnumerateDirectories(from)) {
            var name = Path.GetFileName(folder);
            if (SkipFolder(name)) {
                continue;
            }

            var target = Path.Combine(to, name);
            var old = Path.Combine(previous, name);
            var data = insideData || (isRoot && name.Equals("data", StringComparison.Ordinal));
            // ReusePreviousBuild never walks into dot-directories. Keep that timestamp behavior, and never
            // relocate a reparse point or a tree overlapping another non-ordinary filesystem entry.
            var canReuse = eligible && data && !name.StartsWith('.');
            if (canReuse && TryReuseDirectory(folder, target, old, reused, buffers)) {
                continue;
            }

            CopyTree(folder, target, old, reused, buffers, isRoot: false, insideData: data,
                eligible: canReuse);
        }
    }

    /// <summary>
    /// Move only a complete matched subtree of the app's own previous snapshot, never the checkout.
    /// Neither names nor timestamps alone can admit a file. Changed, deleted, added or unrecognized
    /// entries take the normal copy path, leaving the previous tree for normal build-cache reuse.
    /// </summary>
    private static bool TryReuseDirectory(string from, string to, string previous, HashSet<string> reused,
        (byte[] A, byte[] B) buffers) {
        if (Directory.Exists(to) || File.Exists(to)) {
            return false;
        }

        var matched = new List<string>();
        try {
            if (!MatchTree(from, to, previous, matched, buffers)) {
                return false;
            }

            Directory.Move(previous, to);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            // An ordinary locked or missing previous snapshot is just not reusable. Do not write through
            // an unexpected destination if the rename reported failure.
            if (Directory.Exists(to) || File.Exists(to)) {
                throw;
            }

            return false;
        }

        reused.UnionWith(matched);

        return true;
    }

    private static bool MatchTree(string from, string to, string previous, List<string> matched,
        (byte[] A, byte[] B) buffers) {
        if (!OrdinaryDirectory(from) || !OrdinaryDirectory(previous)) {
            return false;
        }

        if (!OperatingSystem.IsWindows() && File.GetUnixFileMode(from) != File.GetUnixFileMode(previous)) {
            return false;
        }

        // Ordinal names matter even on a case-insensitive filesystem: a case-only rename must not
        // resurrect an old spelling. Extra old entries cannot travel into the new snapshot.
        var current = new DirectoryInfo(from).GetFileSystemInfos().OrderBy(f => f.Name, StringComparer.Ordinal).ToArray();
        var old = new DirectoryInfo(previous).GetFileSystemInfos().OrderBy(f => f.Name, StringComparer.Ordinal).ToArray();
        if (current.Length != old.Length) {
            return false;
        }

        for (var i = 0; i < current.Length; i++) {
            var a = current[i];
            var b = old[i];
            if (!a.Name.Equals(b.Name, StringComparison.Ordinal)) {
                return false;
            }

            var target = Path.Combine(to, a.Name);
            if (a is DirectoryInfo && b is DirectoryInfo) {
                if (SkipFolder(a.Name) || a.Name.StartsWith('.') || !MatchTree(a.FullName, target, b.FullName, matched, buffers)) {
                    return false;
                }
            }
            else if (a is FileInfo fa && b is FileInfo fb) {
                if (a.Name.Equals(".git", StringComparison.OrdinalIgnoreCase) || !OrdinaryFile(fa)
                    || fa.Attributes != fb.Attributes || !SameFile(fa, fb, buffers)) {
                    return false;
                }

                matched.Add(Path.GetFullPath(target));
            }
            else {
                return false;
            }
        }

        return true;
    }

    private static bool OrdinaryDirectory(string path) {
        try {
            return Directory.Exists(path) && File.GetAttributes(path) == FileAttributes.Directory;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            return false;
        }
    }

    private static bool OrdinaryFile(FileInfo file)
        => (file.Attributes & ~(FileAttributes.Normal | FileAttributes.Archive)) == 0;

    private static bool SameFile(FileInfo a, FileInfo b, (byte[] A, byte[] B) buffers) {
        if (a.Length != b.Length || (!OperatingSystem.IsWindows() && File.GetUnixFileMode(a.FullName) != File.GetUnixFileMode(b.FullName))) {
            return false;
        }

        using var streamA = a.OpenRead();
        using var streamB = b.OpenRead();
        while (true) {
            var read = streamA.ReadAtLeast(buffers.A, buffers.A.Length, throwOnEndOfStream: false);
            if (streamB.ReadAtLeast(buffers.B, read, throwOnEndOfStream: false) != read
                || !buffers.A.AsSpan(0, read).SequenceEqual(buffers.B.AsSpan(0, read))) {
                return false;
            }
            if (read < buffers.A.Length) {
                return streamB.ReadByte() == -1;
            }
        }
    }
}
