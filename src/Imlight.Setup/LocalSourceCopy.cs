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
using System.Threading;
using System.Threading.Tasks;

namespace Imlight.Setup;

/// <summary>
/// Copies an editable local checkout into a fresh working tree. Reuse is deliberately limited to the
/// large data tree: generator inputs and build outputs elsewhere are still handled by setup's existing
/// prepare/reuse sequence. Only an exact, ordinary directory tree in the private previous snapshot can
/// be moved, and a failed match takes the ordinary copy path.
/// </summary>
internal static class LocalSourceCopy {
    private static readonly string[] SKIPPED_FOLDERS = [".git", "bin", "obj", ".vs", ".idea"];
    private const int BUFFER_SIZE = 81920;
    private const int MAX_COMPARE_WORKERS = 4;
    private const int PARALLEL_MIN_FILES = 128;

    /// <returns>Full paths whose original build timestamps were preserved by exact data-tree reuse.</returns>
    internal static HashSet<string> Copy(string from, string to, string previous, Action<string>? progress = null) {
        var reused = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var reporter = new ComparisonContext(progress);
        var eligible = OrdinaryDirectory(from) && OrdinaryDirectory(previous);
        CopyTree(from, to, previous, reused, reporter, isRoot: true, insideData: false, eligible);
        reporter.Finish(reused.Count);

        return reused;
    }

    private static bool SkipFolder(string name)
        => SKIPPED_FOLDERS.Contains(name, StringComparer.OrdinalIgnoreCase);

    internal static int CompareWorkerCount(int fileCount, int processorCount)
        // Leave CPU capacity for the game/server and avoid task overhead on tiny subtrees.
        => fileCount < PARALLEL_MIN_FILES ? 1 : Math.Min(MAX_COMPARE_WORKERS, Math.Max(1, processorCount / 2));

    private static void CopyTree(string from, string to, string previous, HashSet<string> reused,
        ComparisonContext progress, bool isRoot, bool insideData, bool eligible) {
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
            if (canReuse && TryReuseDirectory(folder, target, old, reused, progress)) {
                continue;
            }

            CopyTree(folder, target, old, reused, progress, isRoot: false, insideData: data,
                eligible: canReuse);
        }
    }

    /// <summary>
    /// Move only a complete matched subtree of the app's own previous snapshot, never the checkout.
    /// Neither names nor timestamps alone can admit a file. Changed, deleted, added or unrecognized
    /// entries take the normal copy path, leaving the previous tree for normal build-cache reuse.
    /// </summary>
    private static bool TryReuseDirectory(string from, string to, string previous, HashSet<string> reused,
        ComparisonContext progress) {
        if (Directory.Exists(to) || File.Exists(to)) {
            return false;
        }

        var files = new List<FilePair>();
        var directories = new List<string>();
        try {
            // First collect a complete eligible inventory, then compare bytes with a bounded number of
            // read-only workers. All workers finish before the calling thread can move anything.
            if (!PlanTree(from, to, previous, files, directories)
                || !MatchFiles(files, Path.GetFileName(from), progress)) {
                return false;
            }

            // Detect ordinary additions, removals, renamed entries, attribute/mode or metadata changes
            // while the workers were reading. This is an additional rejection gate, NOT the equality
            // test: every accepted file has already had both byte streams compared.
            var currentFiles = new List<FilePair>();
            var currentDirectories = new List<string>();
            if (!PlanTree(from, to, previous, currentFiles, currentDirectories)
                || !directories.SequenceEqual(currentDirectories, StringComparer.Ordinal)
                || files.Count != currentFiles.Count) {
                return false;
            }

            for (var i = 0; i < files.Count; i++) {
                if (!files[i].SamePlan(currentFiles[i])) {
                    return false;
                }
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

        foreach (var file in files) {
            reused.Add(file.Target);
        }

        return true;
    }

    private sealed record FilePair(FileInfo Current, FileInfo Previous, string Target, FileAttributes Attributes,
        long Length, DateTime CurrentWriteTime, DateTime PreviousWriteTime, UnixFileMode? UnixMode) {
        internal bool SamePlan(FilePair other)
            => Target.Equals(other.Target, StringComparison.Ordinal) && Attributes == other.Attributes
                && Length == other.Length && CurrentWriteTime == other.CurrentWriteTime
                && PreviousWriteTime == other.PreviousWriteTime && UnixMode == other.UnixMode;
    }

    private static bool PlanTree(string from, string to, string previous, List<FilePair> files, List<string> directories) {
        if (!OrdinaryDirectory(from) || !OrdinaryDirectory(previous)) {
            return false;
        }

        if (!OperatingSystem.IsWindows() && File.GetUnixFileMode(from) != File.GetUnixFileMode(previous)) {
            return false;
        }

        directories.Add(Path.GetFullPath(to));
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
                if (SkipFolder(a.Name) || a.Name.StartsWith('.') || !PlanTree(a.FullName, target, b.FullName, files, directories)) {
                    return false;
                }
            }
            else if (a is FileInfo fa && b is FileInfo fb) {
                if (fa.Name.Equals(".git", StringComparison.OrdinalIgnoreCase) || !OrdinaryFile(fa)
                    || fa.Attributes != fb.Attributes || fa.Length != fb.Length) {
                    return false;
                }

                UnixFileMode? mode = null;
                if (!OperatingSystem.IsWindows()) {
                    mode = File.GetUnixFileMode(fa.FullName);
                    if (mode != File.GetUnixFileMode(fb.FullName)) {
                        return false;
                    }
                }

                files.Add(new FilePair(fa, fb, Path.GetFullPath(target), fa.Attributes, fa.Length,
                    fa.LastWriteTimeUtc, fb.LastWriteTimeUtc, mode));
            }
            else {
                return false;
            }
        }

        return true;
    }

    private static bool MatchFiles(List<FilePair> files, string label, ComparisonContext progress) {
        if (files.Count == 0) {
            return true;
        }

        var workers = CompareWorkerCount(files.Count, Environment.ProcessorCount);
        var next = -1;
        var mismatch = 0;
        var completed = 0;
        progress.Check(label, 0, files.Count, workers);

        void CompareWorker(int worker) {
            // One exclusive slot per worker index; slots are reused in later attempts only after
            // this pass has joined. Never share streams, buffers or FileInfo instances concurrently.
            var (a, b) = progress.Buffers(worker);
            while (Volatile.Read(ref mismatch) == 0) {
                var index = Interlocked.Increment(ref next);
                if (index >= files.Count) {
                    return;
                }

                try {
                    if (!SameFile(files[index], a, b)) {
                        Interlocked.Exchange(ref mismatch, 1);
                        return;
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
                    Interlocked.Exchange(ref mismatch, 1);
                    return;
                }

                var count = Interlocked.Increment(ref completed);
                if (count % 32 == 0 || count == files.Count) {
                    progress.Check(label, count, files.Count, workers);
                }
            }
        }

        if (workers == 1) {
            CompareWorker(0);
        }
        else {
            // One work loop and buffer pair per worker, not a task/allocation per file. Parallel.For
            // waits for in-flight reads even if one worker finds a mismatch; no mutation occurs here.
            Parallel.For(0, workers, new ParallelOptions { MaxDegreeOfParallelism = workers }, CompareWorker);
        }

        return mismatch == 0 && completed == files.Count;
    }

    private sealed class ComparisonContext(Action<string>? report) {
        private readonly Stopwatch clock = Stopwatch.StartNew();
        private readonly object gate = new();
        private readonly (byte[]? A, byte[]? B)[] buffers = new (byte[]?, byte[]?)[MAX_COMPARE_WORKERS];
        private long nextReport;
        private bool reported;

        internal (byte[] A, byte[] B) Buffers(int worker) {
            var (a, b) = buffers[worker];
            if (a is null || b is null) {
                a = new byte[BUFFER_SIZE];
                b = new byte[BUFFER_SIZE];
                buffers[worker] = (a, b);
            }

            return (a, b);
        }

        internal void Check(string label, int completed, int total, int workers) {
            if (report is null || total < PARALLEL_MIN_FILES || clock.ElapsedMilliseconds < Volatile.Read(ref nextReport)) {
                return;
            }

            lock (gate) {
                if (clock.ElapsedMilliseconds < nextReport) {
                    return;
                }

                nextReport = clock.ElapsedMilliseconds + 2000;
                reported = true;
                // SetupLog writes to a single StreamWriter: progress is serialized as well as throttled.
                report($"Checking local data ({label}): {completed:N0} / {total:N0} files, up to {workers} workers.");
            }
        }

        internal void Finish(int reused) {
            if (reported) {
                report?.Invoke($"Local data check finished; reused {reused:N0} byte-identical files.");
            }
        }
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

    private static bool SameFile(FilePair pair, byte[] bufferA, byte[] bufferB) {
        var a = pair.Current;
        var b = pair.Previous;
        // Recheck the file type and metadata as close to opening as possible. The private previous
        // snapshot is owned by the installer under the existing update lock, as in serial reuse.
        a.Refresh();
        b.Refresh();
        if (!a.Exists || !b.Exists || !OrdinaryFile(a) || a.Attributes != pair.Attributes
            || b.Attributes != pair.Attributes || a.Length != pair.Length || b.Length != pair.Length
            || a.LastWriteTimeUtc != pair.CurrentWriteTime || b.LastWriteTimeUtc != pair.PreviousWriteTime
            || (!OperatingSystem.IsWindows() && (File.GetUnixFileMode(a.FullName) != pair.UnixMode
                || File.GetUnixFileMode(b.FullName) != pair.UnixMode))) {
            return false;
        }

        using var streamA = a.OpenRead();
        using var streamB = b.OpenRead();
        if (streamA.Length != pair.Length || streamB.Length != pair.Length) {
            return false;
        }

        long compared = 0;
        while (true) {
            var read = streamA.ReadAtLeast(bufferA, bufferA.Length, throwOnEndOfStream: false);
            if (streamB.ReadAtLeast(bufferB, read, throwOnEndOfStream: false) != read
                || !bufferA.AsSpan(0, read).SequenceEqual(bufferB.AsSpan(0, read))) {
                return false;
            }
            compared += read;
            if (read < bufferA.Length) {
                return streamB.ReadByte() == -1 && compared == pair.Length
                    && streamA.Length == compared && streamB.Length == compared;
            }
        }
    }
}
