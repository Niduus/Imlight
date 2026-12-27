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
using System.Linq;
using System.Text.Json;

namespace Imlight.Setup;

/// <summary>
/// Ahziael's side of the server's Custom Overrides folder (the server's rules are in CoreLib WizardData/CustomOverrides):
/// where it is, which of the owner's files there the server uses and which it skips, and why. The Create > Custom
/// Overrides tab shows this list; backups take the owner's files along.
/// </summary>
internal static class CustomOverridesFolder {

    /// <summary>The folder's name in the server folder (and in an update's build).</summary>
    internal const string NAME = "Custom Overrides";

    internal const string SECTION = "Custom Overrides";

    /// <summary>The guides that ship in the folder; they are Ahziael's, not the owner's.</summary>
    internal static readonly HashSet<string> Guides = new(StringComparer.OrdinalIgnoreCase) {
        "README.md", "AGENTS.md", "CLAUDE.md", "Notes/About this folder.txt",
    };

    // The same lists as the server's: places in spiraldb-extra that are the owner's own already, so never taken from here.
    private static readonly HashSet<string> s_ownFolders = new(StringComparer.OrdinalIgnoreCase) {
        "Customs", "BossOverrides", "Import backups", "Notes",
    };

    private static readonly HashSet<string> s_ownFiles = new(StringComparer.OrdinalIgnoreCase) {
        "PlayerCheats.json", "PlayerCheatSwitches.json", "CheatVariables.json", "QuestOptions.json", "DropOdds.json",
    };

    // Folders where a file with a new name is added (SpiralDB's record folders, boss cheats, drop tables, dungeon teleports).
    private static readonly HashSet<string> s_addFolders = new(StringComparer.OrdinalIgnoreCase) {
        "QuestTemplates", "DropTables", "CreatureSpellbook", "NpcInventory", "NpcSpellInventory", "NpcDropTable",
        "TreasureCardInventory", "NpcSeamstress", "BadgeDefinitions", "ZoneTransfer", "DungeonTeleports", "BossCheats",
    };

    // Ahziael's own whole files the server reads from here, and whether a change counts while it runs.
    private static readonly Dictionary<string, bool> s_files = new(StringComparer.OrdinalIgnoreCase) {
        ["Shops/live-shop-lists.json"] = true, ["Shops/npc-zones.json"] = false,
        ["VanillaTrainers/Trainers.json"] = true, ["TradeTrainers/Trainers.json"] = true,
        ["Gardening/Spells.json"] = true, ["Gardening/Harvests.json"] = true, ["Packs/SagaSpellements.json"] = true,
        ["Zones/zone-details.json"] = true, ["Zones/zone-links.json"] = true, ["Zones/zone-encounters.json"] = true,
        ["WoodenChests/WoodenChests.json"] = true, ["DungeonExits.json"] = true,
        ["QuestFixes.json"] = true, ["QuestGoalEvents.json"] = true, ["QuestSpellRewards.json"] = true,
        ["QuestStepRenames.json"] = true, ["QuestsCountedDone.json"] = true, ["QuestCodeAliases.json"] = true,
        ["Housing/gauntlet-sigils.json"] = true, ["CrownShop/GameFileItems.json"] = false,
        ["GuildMuseum/Galleries.json"] = false, ["Presets/VanillaTrainers.json"] = false, ["Routes/proven-routes.json"] = false,
    };

    internal enum Use { Used, UsedAtStart, Broken, NotRead }

    /// <summary>One of the owner's files: its place in the folder, whether it replaces Ahziael's file or adds one, and how the server takes it.</summary>
    internal sealed record Entry(string Relative, bool Replaces, Use Use, string Why, DateTime Written);

    /// <summary>The folder for a server folder, as its Imlight.ini says ([Custom Overrides] Folder).</summary>
    internal static string Folder(string serverFolder, string configFile)
        => Path.GetFullPath(Path.Combine(serverFolder, File.Exists(configFile) ? IniFile.Get(configFile, SECTION, "Folder") ?? "./" + NAME : "./" + NAME));

    /// <summary>Whether the server uses the folder ([Custom Overrides] Enabled, on unless set to false).</summary>
    internal static bool Enabled(string configFile)
        => !File.Exists(configFile) || !string.Equals(IniFile.Get(configFile, SECTION, "Enabled")?.Trim(), "false", StringComparison.OrdinalIgnoreCase);

    /// <summary>The owner's files in the folder (not the guides), with how the server takes each.</summary>
    internal static List<Entry> List(string folder, string extraFolder) {
        var entries = new List<Entry>();
        if (!Directory.Exists(folder)) {
            return entries;
        }

        foreach (var info in new DirectoryInfo(folder).EnumerateFiles("*", SearchOption.AllDirectories)) {
            var relative = Path.GetRelativePath(folder, info.FullName).Replace('\\', '/');
            if (Guides.Contains(relative) || relative.StartsWith("Notes/", StringComparison.OrdinalIgnoreCase)) {
                continue;
            }

            var replaces = File.Exists(Path.Combine(extraFolder, relative));
            entries.Add(Judge(info, relative, replaces));
        }

        return [.. entries.OrderBy(e => e.Use == Use.Broken ? 0 : e.Use == Use.NotRead ? 1 : 2).ThenBy(e => e.Relative, StringComparer.OrdinalIgnoreCase)];
    }

    private static Entry Judge(FileInfo info, string relative, bool replaces) {
        var written = info.LastWriteTime;
        if (info.LinkTarget is not null || (info.Attributes & FileAttributes.ReparsePoint) != 0) {
            return new Entry(relative, replaces, Use.NotRead, "It is a link to somewhere else; only real files are read.", written);
        }

        var slash = relative.IndexOf('/');
        var top = slash < 0 ? "" : relative[..slash];
        if ((slash < 0 && s_ownFiles.Contains(relative)) || s_ownFolders.Contains(top)) {
            return new Entry(relative, replaces, Use.NotRead,
                "This one is already yours in spiraldb-extra and Ahziael saves it there; change it in Ahziael instead.", written);
        }

        var inAddFolder = slash > 0 && relative.IndexOf('/', slash + 1) < 0 && s_addFolders.Contains(top);
        var whole = s_files.TryGetValue(relative, out var live);
        if (!inAddFolder && !whole) {
            return new Entry(relative, replaces, Use.NotRead, replaces
                ? "The server does not read this file from here yet (see README.md for the list)."
                : "Ahziael has no data file at this place, so nothing reads it. Check the folder and file name.", written);
        }

        if (relative.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) {
            try {
                using var stream = info.OpenRead();
                using var _ = JsonDocument.Parse(stream, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) {
                return new Entry(relative, replaces, Use.Broken, "Not whole JSON, so Ahziael's own is used: " + ex.Message, written);
            }
        }

        return inAddFolder || live
            ? new Entry(relative, replaces, Use.Used, replaces ? "In use instead of Ahziael's." : "In use, added to Ahziael's.", written)
            : new Entry(relative, replaces, Use.UsedAtStart, "In use from the next server start.", written);
    }

    /// <summary>Makes the folder if it is missing (the guides come with the server's next update).</summary>
    internal static void Make(string folder) => Directory.CreateDirectory(folder);

}
