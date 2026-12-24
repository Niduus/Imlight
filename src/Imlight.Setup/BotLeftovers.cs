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
using System.IO.Compression;
using System.Linq;

namespace Imlight.Setup;

/// <summary>
/// The bots' files on this PC, kept whole and tidied so the bots' own app reads them right. It first puts a dated safe copy
/// of everything the bots wrote in "Bot backups" beside the server, then moves seat folders that have not changed in
/// <see cref="STALE_DAYS"/> days (bots that no longer play) into that backup, so they stop showing as extra bots. Nothing is
/// ever deleted. Keys, the bots' sign-in lease and their checked Hive Mind file are never moved, and bots still playing are
/// left as they are.
/// </summary>
internal static class BotLeftovers {

    /// <summary>A seat folder untouched this long belongs to a bot that no longer plays.</summary>
    internal const int STALE_DAYS = 14;

    internal const string BACKUPS_FOLDER = "Bot backups";

    // The bots' own folders under the server's logs folder.
    private static readonly string[] s_logFolders =
        ["ultimus", "tco7", "kitharas", "quest-team", "zoom", "savitar", "trueform", "bot-players", "bots", "hive-mind", "routes"];

    // Never copied: keys of any kind.
    private static bool Secret(string file) {
        var name = Path.GetFileName(file);

        return name.EndsWith("keys.json", StringComparison.OrdinalIgnoreCase) || name.EndsWith("key.txt", StringComparison.OrdinalIgnoreCase)
               || name.EndsWith(".pem", StringComparison.OrdinalIgnoreCase) || name.Equals("hellhound-lease.json", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>What was found: the files the safe copy takes, their size, and the old seat folders.</summary>
    internal sealed record Found(List<string> Files, long Bytes, List<string> OldSeats);

    /// <summary>Whether this server has any of the bots' files at all.</summary>
    internal static bool Any(string serverFolder)
        => Directory.Exists(Path.Combine(serverFolder, "bots")) || s_logFolders.Any(f => Directory.Exists(Path.Combine(serverFolder, "logs", f)));

    internal static Found Find(string serverFolder) {
        var files = new List<string>();
        var bots = Path.Combine(serverFolder, "bots");
        if (Directory.Exists(bots)) {
            // What the bots keep (state, Hive Mind file, picked update), not their program or downloaded updates.
            files.AddRange(Directory.EnumerateFiles(bots).Where(f => !f.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)
                                                                     && !f.EndsWith(".pdb", StringComparison.OrdinalIgnoreCase)));
        }

        var oldSeats = new List<string>();
        var staleBefore = DateTime.Now - TimeSpan.FromDays(STALE_DAYS);
        foreach (var name in s_logFolders) {
            var folder = Path.Combine(serverFolder, "logs", name);
            if (!Directory.Exists(folder)) {
                continue;
            }

            files.AddRange(Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories));
            foreach (var seat in Directory.EnumerateDirectories(folder)) {
                var isSeat = File.Exists(Path.Combine(seat, "status.json")) || File.Exists(Path.Combine(seat, "paused.txt"));
                if (isSeat && Newest(seat) < staleBefore) {
                    oldSeats.Add(seat);
                }
            }
        }

        var ini = Path.Combine(serverFolder, "Config", "Imlight.ini");
        if (File.Exists(ini)) {
            files.Add(ini);
        }

        files = [.. files.Where(f => !Secret(f)).Distinct(StringComparer.OrdinalIgnoreCase)];
        var bytes = files.Sum(f => {
            try {
                return new FileInfo(f).Length;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
                return 0L;
            }
        });

        return new Found(files, bytes, oldSeats);
    }

    /// <summary>
    /// Makes the safe copy, then moves the old seat folders into it. Returns where the copy is, how many files it holds,
    /// how many could not be read (being written right now), and how many old seats were moved.
    /// </summary>
    internal static (string Folder, int Copied, int Skipped, int Moved) Tidy(string installFolder, string serverFolder, Found found) {
        var folder = Path.Combine(installFolder, BACKUPS_FOLDER, $"bots-{DateTime.Now:yyyyMMdd-HHmmss}");
        Directory.CreateDirectory(folder);
        int copied = 0, skipped = 0;
        using (var zip = ZipFile.Open(Path.Combine(folder, "bot-files.zip"), ZipArchiveMode.Create)) {
            foreach (var file in found.Files) {
                try {
                    // The server may be writing it: read it shared, as it is now.
                    using var source = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                    var entry = zip.CreateEntry(Path.GetRelativePath(serverFolder, file).Replace('\\', '/'), CompressionLevel.Optimal);
                    entry.LastWriteTime = File.GetLastWriteTime(file);
                    using var target = entry.Open();
                    source.CopyTo(target);
                    copied++;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
                    skipped++;
                }
            }
        }

        var moved = 0;
        foreach (var seat in found.OldSeats) {
            try {
                var to = Path.Combine(folder, "old seats", Path.GetRelativePath(Path.Combine(serverFolder, "logs"), seat));
                Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                Directory.Move(seat, to);
                moved++;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
                // Still in use: it stays where it is.
            }
        }

        File.WriteAllText(Path.Combine(folder, "read me.txt"),
            $"A safe copy of the bots' files from {DateTime.Now:yyyy-MM-dd HH:mm}, made by Ahziael.\r\n" +
            "bot-files.zip holds every file the bots wrote, as it was. \"old seats\" holds seat folders that had not changed in " +
            $"{STALE_DAYS} days; to bring one back, move its folder back into the server's logs folder under the same name.\r\n");

        return (folder, copied, skipped, moved);
    }

    private static DateTime Newest(string folder) {
        try {
            var times = Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Select(File.GetLastWriteTime).ToList();

            return times.Count > 0 ? times.Max() : Directory.GetLastWriteTime(folder);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            return DateTime.MaxValue;
        }
    }

}
