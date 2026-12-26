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
/// Buffers reused within one sequential update operation. Each comparison still checks actual bytes;
/// never share an instance between concurrent operations.
/// </summary>
internal sealed class FileByteComparer {
    private readonly byte[] bufferA = new byte[81920];
    private readonly byte[] bufferB = new byte[81920];

    internal bool SameSourceBytes(string a, string b) {
        var infoA = new FileInfo(a);
        var infoB = new FileInfo(b);
        if (infoA.Length != infoB.Length) {
            return false;
        }

        using var streamA = infoA.OpenRead();
        using var streamB = infoB.OpenRead();
        int read;
        while ((read = streamA.Read(bufferA, 0, bufferA.Length)) > 0) {
            var readB = 0;
            while (readB < read) {
                var got = streamB.Read(bufferB, readB, read - readB);
                if (got == 0) {
                    return false;
                }

                readB += got;
            }

            if (!bufferA.AsSpan(0, read).SequenceEqual(bufferB.AsSpan(0, read))) {
                return false;
            }
        }

        return true;
    }

    internal bool SameInstalledFile(string source, string target) {
        try {
            var info = new FileInfo(target);
            if (!info.Exists || info.Length != new FileInfo(source).Length) {
                return false;
            }

            using var a = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var b = new FileStream(target, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            while (true) {
                var read = a.ReadAtLeast(bufferA, bufferA.Length, throwOnEndOfStream: false);
                if (b.ReadAtLeast(bufferB, read, throwOnEndOfStream: false) != read
                    || !bufferA.AsSpan(0, read).SequenceEqual(bufferB.AsSpan(0, read))) {
                    return false;
                }

                if (read < bufferA.Length) {
                    return true;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            return false;
        }
    }
}
