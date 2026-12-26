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
using System.Linq;
using System.Security.Cryptography;

namespace Imlight.Setup;

/// <summary>Identity of a server-only build. A version number alone is not enough (in particular local 0.0.0 builds).
/// The one-use ticket binds the same installed manager image and one prepared server across the worker processes.</summary>
internal static class ServerOnlyUpdate {

    private const string RECEIPT = "server-only-build.txt";
    internal const int NotEligible = 4;
    internal const int ReopenForData = 5;

    private static string Receipt(string folder) => Path.Combine(folder, "Pending", RECEIPT);
    private static string Installed(string folder) => Path.Combine(folder, "Imlight.exe");

    internal static string? Capture(string folder, string? processPath) {
        if (!OperatingSystem.IsWindows()) {
            return null;
        }

        return Fingerprint(folder, processPath);
    }

    internal static string? Fingerprint(string folder, string? processPath) {
        try {
            if (processPath is null || !Path.GetFullPath(processPath).Equals(Path.GetFullPath(Installed(folder)), StringComparison.OrdinalIgnoreCase)) {
                return null;
            }

            using var file = File.Open(processPath, FileMode.Open, FileAccess.Read, FileShare.Read);
            return Convert.ToHexString(SHA256.HashData(file));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) {
            return null;
        }
    }

    internal static string? Ticket(string? captured, string folder, string? program) => captured is not null && captured == Capture(folder, program)
        ? Guid.NewGuid().ToString("N") + ":" + captured
        : null;

    internal static bool Valid(string? ticket) => ticket is { Length: 97 } && ticket[32] == ':'
        && Guid.TryParseExact(ticket[..32], "N", out _) && ticket[33..].All(Uri.IsHexDigit);

    internal static void Clear(string folder) {
        if (File.Exists(Receipt(folder))) {
            File.Delete(Receipt(folder));
        }
    }

    // Serializes a managed server start with the stopped-server optimization. A normal background build does not take
    // this lock, so starting a server while its next build is preparing still works as before.
    internal static FileStream? TryTakeServerTransition(string folder) {
        try {
            return File.Open(Path.Combine(folder, "server-start-or-install.lock.tmp"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            return null;
        }
    }

    internal static bool Record(string folder, string? ticket, string? processPath) {
        if (!Valid(ticket) || Fingerprint(folder, processPath) != ticket![33..]) {
            return false;
        }

        File.WriteAllText(Receipt(folder), ticket);
        return true;
    }

    internal static bool Matches(string folder, string? ticket, string? processPath) {
        try {
            return Valid(ticket) && Fingerprint(folder, processPath) == ticket![33..] && File.ReadAllText(Receipt(folder)) == ticket;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            return false;
        }
    }

    // Keep a read-only handle to the verified manager image during installation on Windows. No replacement can start.
    internal static FileStream? HoldImage(string folder, string ticket, string? processPath) {
        if (!OperatingSystem.IsWindows() || !Matches(folder, ticket, processPath)) {
            return null;
        }

        FileStream? file = null;
        try {
            file = File.Open(Installed(folder), FileMode.Open, FileAccess.Read, FileShare.Read);
            if (Convert.ToHexString(SHA256.HashData(file)) == ticket[33..]) {
                var held = file;
                file = null;
                return held;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
        }
        finally {
            file?.Dispose();
        }

        return null;
    }

    // The existing window can stay only when no files it might have cached changed. Unknown paths conservatively
    // require the normal window reopen. Current settings and game-data changes always require a fresh window.
    internal static bool RequiresManagerRefresh(string relative) {
        var name = relative.Replace('\\', '/');
        return !new[] { "Imlight.Director.exe", "Imlight.Director.dll", "Imlight.Director.pdb", "Imlight.CoreLib.dll", "Imlight.CoreLib.pdb",
            "ahziael-version.txt", "live-patches/director-code.txt", "live-patches/source-parts.txt" }.Contains(name, StringComparer.OrdinalIgnoreCase)
            && !(name.StartsWith("live-patches/baseline/", StringComparison.OrdinalIgnoreCase)
                && (name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".pdb", StringComparison.OrdinalIgnoreCase)));
    }
}
