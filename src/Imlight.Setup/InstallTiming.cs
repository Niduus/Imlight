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
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;

namespace Imlight.Setup;

/// <summary>Per-operation timings in setup-log.txt. They use a monotonic clock, never change the operation's result,
/// and include failed attempts. These are measured phases, not predicted progress or time remaining.</summary>
internal static class InstallTiming {

    internal static T Measure<T>(string phase, Func<T> action) {
        var timer = Stopwatch.StartNew();
        var completed = false;
        try {
            var result = action();
            completed = true;
            return result;
        }
        finally {
            Record(phase, timer, completed);
        }
    }

    internal static async Task MeasureAsync(string phase, Func<Task> action) {
        var timer = Stopwatch.StartNew();
        var completed = false;
        try {
            await action();
            completed = true;
        }
        finally {
            Record(phase, timer, completed);
        }
    }

    private static void Record(string phase, Stopwatch timer, bool completed) {
        // A timing message is diagnostic: it must never mask an installation error or fail a completed step.
        try {
            SetupLog.Detail($"Install timing: {phase} = {timer.ElapsedMilliseconds} ms ({(completed ? "completed" : "failed")}).");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ObjectDisposedException) {
        }
    }

    internal static void Measure(string phase, Action action) => Measure(phase, () => {
        action();
        return true;
    });
}
