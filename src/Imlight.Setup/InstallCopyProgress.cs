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
using System.IO;

namespace Imlight.Setup;

/// <summary>
/// Reports completed decisions in a copy pass, not a predicted percentage. No extra file enumeration, reads or
/// writes are needed; the caller records the outcomes of its existing keep, comparison and copy operations.
/// </summary>
internal sealed class InstallCopyProgress {
    private static readonly TimeSpan s_interval = TimeSpan.FromSeconds(2);
    private readonly TimeProvider _clock;
    private readonly Action<string> _report;
    private readonly long _start;
    private long _lastReport;
    private long _kept;
    private long _unchanged;
    private long _copied;
    private bool _enabled = true;

    internal InstallCopyProgress() : this(TimeProvider.System, SetupLog.Info) { }

    internal InstallCopyProgress(TimeProvider clock, Action<string> report) {
        _clock = clock;
        _report = report;
        _start = _lastReport = clock.GetTimestamp();
        Report(_start, "starting");
    }

    // Record only after that file's existing operation succeeds. A filtered-out file is not a processed file.
    internal void Kept() => Count(ref _kept);
    internal void Unchanged() => Count(ref _unchanged);
    internal void Copied() => Count(ref _copied);

    private void Count(ref long count) {
        count++;
        if (!_enabled) {
            return;
        }

        var now = _clock.GetTimestamp();
        if (_clock.GetElapsedTime(_lastReport, now) >= s_interval) {
            Report(now, "working");
        }
    }

    // A failed pass reports only completed decisions; it never looks like a successful installation.
    internal void Finish(bool complete) => Report(_clock.GetTimestamp(), complete ? "copy pass complete" : "copy pass interrupted");

    private void Report(long now, string phase) {
        if (!_enabled) {
            return;
        }

        _lastReport = now;
        var elapsed = _clock.GetElapsedTime(_start, now);
        try {
            _report($"Installing server files ({phase}): {_kept + _unchanged + _copied:N0} processed, {_kept:N0} kept (config/custom), {_unchanged:N0} unchanged, {_copied:N0} copied; {elapsed.TotalSeconds:F1}s elapsed.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ObjectDisposedException) {
            // Progress is diagnostic only. A closed or unwritable log must not interrupt copying or mask an
            // existing copy error during Finish(). Other existing setup log behavior does not change.
            _enabled = false;
        }
    }
}
