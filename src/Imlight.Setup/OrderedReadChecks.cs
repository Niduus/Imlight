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
using System.Threading;
using System.Threading.Tasks;

namespace Imlight.Setup;

/// <summary>Runs a small batch of independent, read-only comparisons, preserving result order and limiting concurrency.</summary>
internal static class OrderedReadChecks {
    internal const int MAX_BATCH = 256;
    internal const int MAX_WORKERS = 4;
    private const int MIN_PARALLEL_BATCH = 32;

    internal static bool[] Run(int count, int workers, Func<int, bool> check, CancellationToken cancellationToken) {
        if (count < 0 || count > MAX_BATCH) {
            throw new ArgumentOutOfRangeException(nameof(count));
        }

        var results = new bool[count];
        workers = Math.Clamp(workers, 1, MAX_WORKERS);
        cancellationToken.ThrowIfCancellationRequested();
        if (count >= MIN_PARALLEL_BATCH && workers > 1) {
            try {
                Parallel.For(0, count, new ParallelOptions {
                    MaxDegreeOfParallelism = workers,
                    CancellationToken = cancellationToken,
                }, index => results[index] = check(index));
                cancellationToken.ThrowIfCancellationRequested();
                return results;
            }
            catch (AggregateException) {
                // All workers have joined. Replay in enumeration order so a failed worker never allows a partial
                // batch result through and the original comparison exception can be raised by the serial path.
                cancellationToken.ThrowIfCancellationRequested();
            }
        }

        for (var i = 0; i < count; i++) {
            cancellationToken.ThrowIfCancellationRequested();
            results[i] = check(i);
        }
        cancellationToken.ThrowIfCancellationRequested();
        return results;
    }
}
