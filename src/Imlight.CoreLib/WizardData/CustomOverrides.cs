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
using System.IO.Enumeration;
using System.Linq;
using System.Text.Json;
using System.Threading;
using Imlight.Common;
using Imlight.CoreLib.Game.Tools;

namespace Imlight.CoreLib.WizardData;

/// <summary>
/// The server's "Custom Overrides" folder (next to spiraldb-extra): the owner's own changes to the data files Ahziael
/// ships, kept apart from them so an update never touches them and an AI agent never has to edit the base files.
/// <para>
/// The rule is the same for every file: a file at the same place inside Custom Overrides as a file of spiraldb-extra
/// (Shops/live-shop-lists.json, BossCheats/12345.json, QuestTemplates/questtemplates_X.json) is read instead of it. A
/// file with a new name in one of those folders is added. A file that cannot be read (bad JSON) is skipped with a
/// warning and Ahziael's own is used. Taking the file away brings Ahziael's own back.
/// </para>
/// <para>
/// The folder is looked at every few seconds; when something in it changed, the game data is read again while the
/// server runs (<see cref="GameDataReload"/>), so nobody has to log out. [Custom Overrides] Enabled = false turns the
/// whole folder off (live), which shows whether a problem comes from one's own files.
/// </para>
/// Files the app or the server writes themselves (the Customs tab's files, boss changes, player cheats, quest changes,
/// drop odds) are never taken from here: they are already the owner's own, and a copy here would hide their edits.
/// </summary>
public static class CustomOverrides {

    /// <summary>The folder's name next to spiraldb-extra in the server folder.</summary>
    public const string FOLDER_NAME = "Custom Overrides";

    // The folders and files of spiraldb-extra that are the owner's own already (written by Ahziael or the server).
    private static readonly HashSet<string> s_ownFolders = new(StringComparer.OrdinalIgnoreCase) {
        "Customs", "BossOverrides", "Import backups",
        // Not data: the owner's (or an AI's) notes in Custom Overrides.
        "Notes",
    };

    private static readonly HashSet<string> s_ownFiles = new(StringComparer.OrdinalIgnoreCase) {
        "PlayerCheats.json", "PlayerCheatSwitches.json", "CheatVariables.json", "QuestOptions.json", "DropOdds.json",
    };

    // The guides that ship in the folder: they are not data.
    private static readonly HashSet<string> s_guides = new(StringComparer.OrdinalIgnoreCase) {
        "README.md", "AGENTS.md", "CLAUDE.md", "START HERE.txt",
    };

    private static readonly TimeSpan s_lookEvery = TimeSpan.FromSeconds(3);

    private static readonly Lock s_lock = new();

    // Every usable file of the folder by its place relative to it ("Shops/live-shop-lists.json"), and what was seen of
    // every file at the last look (to notice a change).
    private static Dictionary<string, string> s_usable = new(StringComparer.OrdinalIgnoreCase);
    private static Dictionary<string, (DateTime Written, long Length)> s_seen = new(StringComparer.OrdinalIgnoreCase);
    private static bool s_lookedOnce;
    private static bool s_wasOn;
    private static DateTime s_lastLook = DateTime.MinValue;

    /// <summary>Whether the folder is used ([Custom Overrides] Enabled, on by default).</summary>
    public static bool On => ConfigurationManager.GetValue("Custom Overrides.Enabled", true);

    /// <summary>The folder's full path ([Custom Overrides] Folder, ./Custom Overrides by default).</summary>
    public static string Folder => Path.GetFullPath(ConfigurationManager.GetValue("Custom Overrides.Folder", "./" + FOLDER_NAME));

    /// <summary>
    /// For a file of spiraldb-extra the server reads, the file to read: the owner's copy in Custom Overrides when there
    /// is a usable one, else the path itself. Paths outside spiraldb-extra, and the owner's own files, come back as they
    /// are.
    /// </summary>
    public static string Pick(string path) {
        if (string.IsNullOrEmpty(path) || !On) {
            return path;
        }

        var relative = RelativeToExtra(path);
        if (relative is null || !Overridable(relative)) {
            return path;
        }

        return Usable().TryGetValue(relative, out var mine) ? mine : path;
    }

    /// <summary>
    /// The files of one spiraldb-extra folder with the owner's laid over them: a file of the same name in Custom
    /// Overrides is listed instead of Ahziael's, and new ones are added. Only that folder itself, not its sub-folders.
    /// </summary>
    /// <param name="folder">The folder of spiraldb-extra (a full path or one under it).</param>
    /// <param name="pattern">Like Directory.GetFiles: "*.json".</param>
    public static List<string> Files(string folder, string pattern = "*.json") {
        var byName = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try {
            if (Directory.Exists(folder)) {
                foreach (var file in Directory.GetFiles(folder, pattern)) {
                    byName[Path.GetFileName(file)] = file;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            Logger.Warning("Could not list {0}: {1}", Logger.Args(folder, ex.Message));
        }

        foreach (var (name, mine) in MineIn(folder, pattern)) {
            byName[name] = mine;
        }

        return [.. byName.Values];
    }

    /// <summary>
    /// Only the owner's files for one spiraldb-extra folder (not its sub-folders): file name, and its full path in Custom
    /// Overrides. Empty when the folder is off or the place is the owner's own already.
    /// </summary>
    public static Dictionary<string, string> MineIn(string folder, string pattern = "*.json") {
        var mine = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var relativeFolder = On ? RelativeToExtra(folder) : null;
        if (relativeFolder is null || !Overridable(relativeFolder.Length == 0 ? "x.json" : relativeFolder.TrimEnd('/') + "/x.json")) {
            return mine;
        }

        var prefix = relativeFolder.Length == 0 ? "" : relativeFolder.TrimEnd('/') + "/";
        foreach (var (relative, full) in Usable()) {
            if (relative.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                && relative.IndexOf('/', prefix.Length) < 0
                && FileSystemName.MatchesSimpleExpression(pattern, Path.GetFileName(relative))) {
                mine[Path.GetFileName(relative)] = full;
            }
        }

        return mine;
    }

    /// <summary>The usable files of the folder as SpiralDB's loader reads its folders: the folder itself, or null.</summary>
    internal static string LayerFolder => On && Directory.Exists(Folder) ? Folder : null;

    /// <summary>Whether a SpiralDB-format file of the layer folder may be read (usable, and not a guide).</summary>
    internal static bool IsUsable(string fullPath) {
        var relative = Relative(Folder, fullPath);

        return relative is not null && Usable().ContainsKey(relative);
    }

    /// <summary>
    /// Looks at the folder every few seconds (called twice a second by ManagerCommands); when a file was added, changed or
    /// taken away, or the folder was switched on or off, the game data is read again while the server runs.
    /// </summary>
    internal static void Poll() {
        var now = DateTime.UtcNow;
        if (now - s_lastLook < s_lookEvery) {
            return;
        }

        s_lastLook = now;
        var on = On;
        bool changed;
        lock (s_lock) {
            changed = Look() || (s_lookedOnce && on != s_wasOn);
            s_wasOn = on;
            s_lookedOnce = true;
        }

        if (changed) {
            Logger.Information(on
                ? "Custom Overrides: your files changed; reading the game data again while the server keeps running."
                : "Custom Overrides was switched off; reading Ahziael's own game data again.");
            GameDataReload.Request();
        }
    }

    private static Dictionary<string, string> Usable() {
        lock (s_lock) {
            if (!s_lookedOnce) {
                Look();
                s_wasOn = On;
                s_lookedOnce = true;
            }

            return s_usable;
        }
    }

    // Reads the folder's list again; true when it changed since the last look. Call inside s_lock.
    private static bool Look() {
        var folder = Folder;
        var seen = new Dictionary<string, (DateTime Written, long Length)>(StringComparer.OrdinalIgnoreCase);
        try {
            if (Directory.Exists(folder)) {
                foreach (var info in new DirectoryInfo(folder).EnumerateFiles("*", SearchOption.AllDirectories)) {
                    // A link could point anywhere on the PC; only real files of the folder count.
                    if (info.LinkTarget is not null || (info.Attributes & FileAttributes.ReparsePoint) != 0) {
                        continue;
                    }

                    if (Relative(folder, info.FullName) is { } relative) {
                        seen[relative] = (info.LastWriteTimeUtc, info.Length);
                    }
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            Logger.Warning("Custom Overrides: could not look in {0}: {1}", Logger.Args(folder, ex.Message));

            return false;
        }

        if (seen.Count == s_seen.Count && seen.All(s => s_seen.TryGetValue(s.Key, out var was) && was == s.Value)) {
            return false;
        }

        var usable = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var relative in seen.Keys) {
            if (!Overridable(relative) || s_guides.Contains(relative)) {
                continue;
            }

            var full = Path.Combine(folder, relative.Replace('/', Path.DirectorySeparatorChar));
            if (Readable(full, out var why)) {
                usable[relative] = full;
            }
            else {
                Logger.Warning("Custom Overrides: {0} is skipped and Ahziael's own file is used: {1}", Logger.Args(relative, why));
            }
        }

        var hadAny = s_usable.Count > 0;
        s_seen = seen;
        s_usable = usable;
        if (usable.Count > 0 || hadAny) {
            Logger.Information("Custom Overrides: {0} of your files are in use from {1}.", Logger.Args(usable.Count, folder));
        }

        return true;
    }

    // A .json file must be whole JSON; anything else is taken as it is.
    private static bool Readable(string path, out string why) {
        why = "";
        if (!path.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) {
            return true;
        }

        try {
            using var stream = File.OpenRead(path);
            using var _ = JsonDocument.Parse(stream, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });

            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) {
            why = ex.Message;

            return false;
        }
    }

    // Whether a place inside spiraldb-extra may be taken from Custom Overrides.
    private static bool Overridable(string relative) {
        if (relative.Length == 0 || relative.StartsWith("..", StringComparison.Ordinal)) {
            return false;
        }

        var slash = relative.IndexOf('/');
        if (slash < 0) {
            return !s_ownFiles.Contains(relative);
        }

        return !s_ownFolders.Contains(relative[..slash]);
    }

    /// <summary>Whether the path is the folder or inside it.</summary>
    internal static bool Inside(string folder, string path) => Relative(folder, path) is not null;

    private static string RelativeToExtra(string path) => Relative(SpiralDB.ExtraPath, path);

    // The path relative to the folder with forward slashes, or null when it is not inside it.
    private static string Relative(string folder, string path) {
        try {
            var relative = Path.GetRelativePath(Path.GetFullPath(folder), Path.GetFullPath(path));
            if (relative == ".") {
                return "";
            }

            if (Path.IsPathRooted(relative) || relative == ".." || relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal)
                || relative.StartsWith("../", StringComparison.Ordinal)) {
                return null;
            }

            return relative.Replace('\\', '/');
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) {
            return null;
        }
    }

}
