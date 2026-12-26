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
/// Exact comparison of larger program components. A wider read reduces synchronous I/O calls on
/// unchanged runtime binaries; small files and shipped game data still use their usual comparison.
/// One instance belongs to one sequential sort or installation pass.
/// </summary>
internal sealed class ProgramFileComparer {
    private const int SMALL_READ = 81920;
    private const int LARGE_READ = 1024 * 1024;
    private byte[]? _bufferA;
    private byte[]? _bufferB;

    // These names only choose how to read a file, never whether its contents need checking.
    private static bool IsRuntimeComponent(string relative)
        => !relative.StartsWith("spiraldb-extra/", StringComparison.OrdinalIgnoreCase)
            && (relative.StartsWith("RavenDBServer/", StringComparison.OrdinalIgnoreCase)
                || relative.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)
                || relative.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
                || relative.EndsWith(".pdb", StringComparison.OrdinalIgnoreCase)
                || relative.EndsWith(".so", StringComparison.OrdinalIgnoreCase)
                || relative.EndsWith(".dylib", StringComparison.OrdinalIgnoreCase));

    internal bool SameFile(string relative, string source, string target, Func<string, string, bool> usualCompare) {
        if (!IsRuntimeComponent(relative)) {
            return usualCompare(source, target);
        }

        try {
            var info = new FileInfo(target);
            if (!info.Exists) {
                return false;
            }

            if (info.Length < LARGE_READ) {
                return usualCompare(source, target);
            }

            if (info.Length != new FileInfo(source).Length) {
                return false;
            }

            // The caller may be comparing a running server. Use the same sharing policy as the
            // ordinary comparison, and still read both files, not a potentially stale build receipt.
            using var a = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, bufferSize: 1);
            using var b = new FileStream(target, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, bufferSize: 1);
            if (a.Length != b.Length) {
                return false;
            }

            var bufferA = _bufferA ??= new byte[LARGE_READ];
            var bufferB = _bufferB ??= new byte[LARGE_READ];
            // Retain a short first read to reject an early mismatch without reading a whole MiB.
            var length = SMALL_READ;
            long compared = 0;
            while (true) {
                var readA = a.ReadAtLeast(bufferA.AsSpan(0, length), length, throwOnEndOfStream: false);
                var readB = b.ReadAtLeast(bufferB.AsSpan(0, length), length, throwOnEndOfStream: false);
                if (readA != readB || !bufferA.AsSpan(0, readA).SequenceEqual(bufferB.AsSpan(0, readB))) {
                    return false;
                }

                compared += readA;
                if (readA < length) {
                    // Both streams reached EOF. Reject a change in observed length during comparison too.
                    return a.Length == compared && b.Length == compared;
                }

                length = LARGE_READ;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            return false;
        }
    }
}
