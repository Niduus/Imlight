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
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;

namespace Imlight.Setup;

/// <summary>Checks a small window of shipped files concurrently while the backup consumes them in original order.</summary>
internal static class BackupExtraFiles {
    internal const int MAX_WORKERS = 4;
    private const int PROBE_FILES = 128;
    private static readonly TimeSpan s_slowCheck = TimeSpan.FromMilliseconds(0.3);

    private sealed record Pending(string File, string Relative, Task<CheckedFile?> Read);

    // The checked file stays open with File.OpenRead's sharing policy until its ordered backup decision. Windows
    // denies changes, deletion, or renaming that file while its handle is held. If selected, the ZIP reads the same
    // stream, rather than reopening a potentially different version. At most MAX_WORKERS files can be held.
    internal sealed record CheckedFile(bool IsOwn, FileStream Stream) : IDisposable {
        public void Dispose() => Stream.Dispose();
    }

    internal static void Add(string server, string extra, ShippedExtraFiles shipped, bool beforeUpdate, int workers,
        Action<string, string, Stream?> add)
        => AddCore(server, extra, shipped, beforeUpdate, workers, s_slowCheck, add);

    // A zero threshold is useful for deterministic held-handle/ordering controls. The normal call measures serial
    // reads first and tries parallelism only when those reads are making the backup wait.
    internal static void AddCore(string server, string extra, ShippedExtraFiles shipped, bool beforeUpdate, int workers,
        TimeSpan slowCheck, Action<string, string, Stream?> add) {
        workers = Math.Clamp(workers, 1, MAX_WORKERS);
        // Windows sharing is enforced by the OS. Do not depend on the same mandatory sharing semantics on Unix.
        var canTry = beforeUpdate && OperatingSystem.IsWindows() && workers > 1;
        var parallel = canTry && slowCheck == TimeSpan.Zero;
        var probeAllowed = canTry && !parallel;
        var probeCount = 0;
        long probeTicks = 0;
        double serialMean = 0;
        Stopwatch? trial = null;
        var trialCount = 0;
        var pending = new Queue<Pending>(workers);
        var clock = Stopwatch.StartNew();
        long lastProgress = 0;
        var checkedCount = 0;
        var selected = 0;
        void Progress(bool own) {
            checkedCount++;
            if (own) {
                selected++;
            }
            if (beforeUpdate && clock.ElapsedMilliseconds - lastProgress >= 5000) {
                SetupLog.Info($"Backup server data: {checkedCount} files checked, {selected} selected for backup ({clock.Elapsed.TotalSeconds:F1}s).");
                lastProgress = clock.ElapsedMilliseconds;
            }
        }

        void Serial(string file, string relative) {
            var measure = probeAllowed && shipped.HasHistoryFor(relative);
            var started = measure ? Stopwatch.GetTimestamp() : 0;
            var own = shipped.IsOwn(relative, file, fallback: true);
            if (measure) {
                probeTicks += Stopwatch.GetElapsedTime(started).Ticks;
                if (++probeCount == PROBE_FILES) {
                    serialMean = (double)probeTicks / probeCount;
                    if (serialMean >= slowCheck.Ticks) {
                        // Give the slow path one bounded trial. On warm storage continue serially; the added path
                        // safety checks and scheduling need not pay off when file reads are already cheap.
                        probeAllowed = false;
                        parallel = true;
                        trial = Stopwatch.StartNew();
                        SetupLog.Info($"Backup file reads are slow ({serialMean / TimeSpan.TicksPerMillisecond:F2} ms/file); trying {workers} read checks at a time.");
                    }
                    probeCount = 0;
                    probeTicks = 0;
                }
            }
            if (own) {
                add(file, relative, null);
            }
            Progress(own);
        }

        // Every started task is joined and its handle released before replay or unwinding. No backup decision from
        // a failed or ambiguous parallel read is used, and no exception from a later read can hide an earlier one.
        void Drain(Pending item) {
            try {
                item.Read.GetAwaiter().GetResult()?.Dispose();
            }
            catch (Exception) {
                // Serial replay will raise the original failure at that file, or a transient lock has gone away.
                // If the caller is already failing, draining must not replace that earlier exception.
            }
        }

        void ReplaySerial(Pending first) {
            parallel = false;
            probeAllowed = false;
            trial = null;
            var rest = new List<Pending>(pending.Count);
            while (pending.TryDequeue(out var item)) {
                Drain(item);
                rest.Add(item);
            }
            Serial(first.File, first.Relative);
            foreach (var item in rest) {
                Serial(item.File, item.Relative);
            }
        }

        void FinishFirst() {
            var item = pending.Dequeue();
            CheckedFile? result;
            try {
                result = item.Read.GetAwaiter().GetResult();
            }
            catch (Exception) {
                ReplaySerial(item);
                return;
            }
            if (result is null) {
                // A redirected, unsupported, or ambiguous path retains the original serial behavior.
                ReplaySerial(item);
                return;
            }
            // Do not keep unrelated files locked during potentially long ZIP compression of a custom input.
            // Discard (never reuse) their results and classify those paths serially after writing this entry.
            List<Pending>? rest = null;
            using (result) {
                if (result.IsOwn) {
                    rest = new List<Pending>(pending.Count);
                    while (pending.TryDequeue(out var later)) {
                        Drain(later);
                        rest.Add(later);
                    }
                    add(item.File, item.Relative, result.Stream);
                }
                Progress(result.IsOwn);
            }
            if (rest is not null) {
                foreach (var later in rest) {
                    Serial(later.File, later.Relative);
                }
            }
            if (trial is not null && ++trialCount == PROBE_FILES) {
                var parallelMean = (double)trial.Elapsed.Ticks / trialCount;
                // Measured parallel time includes scheduling, path safety checks and serial ZIP work. Require a
                // material improvement rather than assuming that several readers are faster on this drive.
                parallel = parallelMean < serialMean * 0.85;
                SetupLog.Info($"Backup read trial: {parallelMean / TimeSpan.TicksPerMillisecond:F2} ms/file; {(parallel ? "continuing bounded reads" : "returning to serial reads")}.");
                trial = null;
            }
        }

        if (beforeUpdate) {
            SetupLog.Info("Checking locally changed server data for backup.");
        }
        try {
            foreach (var file in Directory.EnumerateFiles(extra, "*", SearchOption.AllDirectories)) {
                var relative = Path.GetRelativePath(server, file).Replace('\\', '/');
                if (!parallel || !shipped.HasHistoryFor(relative)) {
                    // Unknown files never needed hashing; avoid unnecessary background work and preserve order.
                    while (pending.Count > 0) {
                        FinishFirst();
                    }
                    Serial(file, relative);
                    continue;
                }
                pending.Enqueue(new Pending(file, relative, Task.Run(() => CheckFile(shipped, relative, file))));
                if (pending.Count == workers) {
                    FinishFirst();
                }
            }
            while (pending.Count > 0) {
                FinishFirst();
            }
        }
        finally {
            while (pending.TryDequeue(out var item)) {
                Drain(item);
            }
        }
        if (beforeUpdate) {
            SetupLog.Info($"Backup server data: {checkedCount} files checked, {selected} selected for backup ({clock.Elapsed.TotalSeconds:F1}s).");
        }
    }

    internal static CheckedFile? CheckFile(ShippedExtraFiles shipped, string relative, string file) {
        if (!OperatingSystem.IsWindows()) {
            return null;
        }
        var stream = File.OpenRead(file);
        try {
            if (!OpenedPathMatches(stream.SafeFileHandle, file)) {
                stream.Dispose();
                return null;
            }
            var own = shipped.IsOwnContent(relative, stream);
            stream.Position = 0;
            return new CheckedFile(own, stream);
        }
        catch {
            stream.Dispose();
            throw;
        }
    }

    // A handle opened through a junction/link might lock a different path from the enumerated name. Require an
    // exact resolved DOS path; unfamiliar/redirected paths use the original serial checker instead. This is only
    // a safety gate for holding the handle, never evidence that a file matches its shipped bytes.
    private static bool OpenedPathMatches(SafeFileHandle handle, string path) {
        var buffer = new StringBuilder(512);
        var size = GetFinalPathNameByHandle(handle, buffer, (uint)buffer.Capacity, 0);
        if (size == 0 || size > 32768) {
            return false;
        }
        if (size >= buffer.Capacity) {
            buffer = new StringBuilder((int)size + 1);
            size = GetFinalPathNameByHandle(handle, buffer, (uint)buffer.Capacity, 0);
            if (size == 0 || size >= buffer.Capacity) {
                return false;
            }
        }
        var resolved = buffer.ToString();
        const string prefix = @"\\?\";
        if (!resolved.StartsWith(prefix, StringComparison.Ordinal)) {
            return false;
        }
        return string.Equals(resolved[prefix.Length..], Path.GetFullPath(path), StringComparison.Ordinal);
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "GetFinalPathNameByHandleW", ExactSpelling = true)]
    private static extern uint GetFinalPathNameByHandle(SafeFileHandle file, StringBuilder path, uint capacity, uint flags);
}
