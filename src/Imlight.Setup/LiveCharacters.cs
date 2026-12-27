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
using System.Globalization;
using System.IO;
using System.Threading;

namespace Imlight.Setup;

/// <summary>
/// Gets a copy of every account and character from the running server, for a backup. The database's folder can't be
/// copied while the server uses it, and updates keep the server running, so backups made before an update used to hold
/// no characters at all. The server (CharacterExport in the server's code) writes an export of its database when asked.
/// Servers from before v0.11.0 can't, and are never asked: the backup is then made without the characters, as before.
/// </summary>
internal static class LiveCharacters {

    // The same names as the server's CharacterExport.
    internal const string REQUEST_FILE = "export-characters.txt";
    internal const string READY_FILE = "export-characters-ready.txt";
    internal const string FAILED_FILE = "export-characters-failed.txt";
    internal const string IMPORT_FILE = "import-characters.ravendbdump";

    // The server takes a request within a second; one still there after this is not being read.
    private static readonly TimeSpan s_taken = TimeSpan.FromSeconds(15);

    // Exporting a big database takes a while; a backup never waits longer than this for it.
    private static readonly TimeSpan s_finished = TimeSpan.FromMinutes(10);

    /// <summary>
    /// Whether the server running from this install can make an export: it says so in its ready file, with its process id,
    /// and that process is still running.
    /// </summary>
    internal static bool CanExport(string installFolder) {
        try {
            var ready = Path.Combine(InstalledCommands.ServerFolder(installFolder), READY_FILE);
            if (RemoteSession.Current is not null || !File.Exists(ready)
                || !int.TryParse(File.ReadAllText(ready).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var pid)) {
                return false;
            }

            using var process = Process.GetProcessById(pid);

            return !process.HasExited && InstalledCommands.IsServerRunning(installFolder);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException
                                       or System.ComponentModel.Win32Exception) {
            return false;
        }
    }

    /// <summary>
    /// Asks the running server for an export of its database into <paramref name="folder"/> and waits for it.
    /// </summary>
    /// <returns>The export, or null when the server can't make one or it failed (why goes to <paramref name="why"/>).</returns>
    internal static string? TryExport(string installFolder, string folder, out string? why) {
        why = null;
        if (!CanExport(installFolder)) {
            why = "the server running now is older than v0.11.0 or is not this PC's";

            return null;
        }

        var server = InstalledCommands.ServerFolder(installFolder);
        var request = Path.Combine(server, REQUEST_FILE);
        var failed = Path.Combine(server, FAILED_FILE);
        Directory.CreateDirectory(folder);
        var target = Path.Combine(folder, $"characters {DateTime.Now:yyyy-MM-dd HH-mm-ss}.ravendbdump");
        try {
            File.Delete(failed);
            // Written beside it and renamed, so the server never reads half a path.
            File.WriteAllText(request + ".tmp", target);
            File.Move(request + ".tmp", request, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            why = ex.Message;

            return null;
        }

        var started = DateTime.UtcNow;
        while (File.Exists(request)) {
            if (DateTime.UtcNow - started > s_taken) {
                TryDelete(request);
                why = "the server did not answer";

                return null;
            }

            Thread.Sleep(250);
        }

        while (DateTime.UtcNow - started < s_finished) {
            if (File.Exists(target)) {
                return target;
            }

            if (File.Exists(failed)) {
                why = ReadQuietly(failed) ?? "the server could not save them";

                return null;
            }

            if (!InstalledCommands.IsServerRunning(installFolder)) {
                why = "the server stopped while it saved them";

                return null;
            }

            Thread.Sleep(500);
        }

        why = "saving them took longer than 10 minutes";

        return null;
    }

    private static string? ReadQuietly(string file) {
        try {
            return File.ReadAllText(file).Trim();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            return null;
        }
    }

    internal static void TryDelete(string file) {
        try {
            File.Delete(file);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
        }
    }

}
