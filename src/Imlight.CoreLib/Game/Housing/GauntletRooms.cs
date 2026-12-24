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
 *
 * ========================================================================
 * GAUNTLET ROOMS
 * ========================================================================
 *
 * PURPOSE: Where a teleporter inside a housing gauntlet leads when it names no destination. No teleport of any
 * Housing_*Gauntlet room was ever recorded, and the rules for other dungeons only look at "Interiors" folders, so the
 * wizard stood still on every room teleporter (issue #1787). The rooms of one gauntlet share a folder; the teleporter's
 * own name says which of them it goes to.
 *
 * USAGE EXAMPLE:
 * if (GauntletRooms.Destination("Housing_Gauntlet/KH_Gauntlet01/KH_Gauntlet01_02", "To_01_03") is { } room) {
 *     // go to room (Housing_Gauntlet/KH_Gauntlet01/KH_Gauntlet01_03), at its start
 * }
 *
 * NOTE:
 * - The names, read from every gauntlet's zone files (12/18/2026), in the order they are tried:
 *   1. The room's own code name: "TR_Teleport_to_TheaterGauntlet_G01_Int02".
 *   2. A word some gauntlets use for their first room ("BackToTourney", "To_Hall", "Exit_to_Lobby", "ReturnTo_Shore"),
 *      and three names no room carries (Sky Train "CarRoof" and "LastStation", Swamp "SecretBossInt").
 *   3. A room number: "To_01_03", "To_01", "ToLevel3", "BackToRoom5", "Room2TeleportTrigger (1)", "Teleport Deck 02",
 *      "TeleportSource_to_Room_03_01". The room whose code name ends in that number.
 *   4. The place the name goes to, by the room's game name: "Teleport_to_Castle" (Banrigh's Castle),
 *      "TR_Teleport_to_ValleyofSun" (Valley of the Sun), "TR_Teleport_Ferros" (Ferros Harbor). Only when one room fits.
 *   5. The Great Clock's "Trigger Teleport" (opens after the room's fight) goes on a room, its "Teleport location" back
 *      one; the Kalypso voyage's plain teleporters go on a room.
 * - Null when nothing fits (a ladder or a stone inside one room, a teleporter its quest steers): the other rules decide.
 * - The wizard lands at the room's start.
 *
 * Created by: Claude
 * Version: KALI 1.0
 * Last Updated: 12/18/2026
 */

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Imlight.CoreLib.Game.World;

namespace Imlight.CoreLib.Game.Housing;

internal static class GauntletRooms {

    // Words a gauntlet uses for its first room.
    private static readonly string[] s_firstRoomWords = ["tourney", "hall", "lobby", "shore"];

    // Names no room carries, by gauntlet folder: the word in the teleporter's name and the room it leads to.
    private static readonly Dictionary<string, Dictionary<string, string>> s_aliases = new(StringComparer.OrdinalIgnoreCase) {
        ["Housing_Gauntlet_Train"] = new(StringComparer.OrdinalIgnoreCase) {
            ["carroof"] = "HG_Gauntlet_Train_Int03",      // Lounge Car's "To_CarRoof1": the Train Roof
            ["laststation"] = "HG_Gauntlet_Train_Int07",  // First Class Car's "To_LastStation": Dusty Springfield Station
        },
        ["Housing_Gauntlet_Swamp"] = new(StringComparer.OrdinalIgnoreCase) {
            ["secretbossint"] = "HG_Gauntlet_Swamp_Int04", // Wrecked Riverboat's way down to the Riverboat Lab
        },
    };

    private static readonly Regex s_copyNumber = new(@"\s*\(\d+\)\s*$", RegexOptions.Compiled);
    private static readonly Regex s_twoNumbers = new(@"(?:^|[_\s])to[_\s]?(\d+)_(\d+)", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex s_oneNumber = new(@"(?:level|room|deck|(?:^|[_\s])(?:back)?to)[_\s]?(\d+)", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex s_toWord = new(@"(?:^|[_\s]|(?<=[a-z]))(?:back|return)?to[_\s]?([A-Za-z][A-Za-z0-9]*)", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex s_lastWord = new(@"([A-Za-z][A-Za-z0-9]*)[^A-Za-z]*$", RegexOptions.Compiled);
    private static readonly Regex s_endNumber = new(@"(\d+)$", RegexOptions.Compiled);

    /// <summary>Whether a zone is a room of a housing gauntlet.</summary>
    internal static bool IsGauntletRoom(string zone)
        => !string.IsNullOrEmpty(zone) && zone.StartsWith("Housing_", StringComparison.OrdinalIgnoreCase)
           && zone.Split('/')[0].Contains("Gauntlet", StringComparison.OrdinalIgnoreCase) && zone.Contains('/');

    /// <summary>
    /// The room of the same gauntlet a teleporter that names no destination goes to, or <c>null</c> when its name does not
    /// say (or says this same room).
    /// </summary>
    /// <param name="zone">The gauntlet room the wizard is in.</param>
    /// <param name="triggerName">The teleporter's trigger.</param>
    internal static string Destination(string zone, string triggerName) {
        if (!IsGauntletRoom(zone) || string.IsNullOrWhiteSpace(triggerName)) {
            return null;
        }

        var rooms = RoomsOf(zone);
        if (rooms.Count < 2) {
            return null;
        }

        var picked = Pick(zone, s_copyNumber.Replace(triggerName, ""), rooms);

        return picked is not null && !picked.Equals(zone, StringComparison.OrdinalIgnoreCase) ? picked : null;
    }

    private static string Pick(string zone, string name, IReadOnlyList<(string Code, string Name)> rooms) {
        var folder = zone[..zone.LastIndexOf('/')];
        var flat = Flat(name);

        // 1. The room's own code name.
        var byCode = rooms.Where(r => flat.Contains(Flat(Leaf(r.Code)), StringComparison.Ordinal)).ToList();
        if (byCode.Count > 0) {
            return byCode.OrderByDescending(r => Leaf(r.Code).Length).First().Code;
        }

        // 2. The first room's words, and names no room carries.
        if (s_firstRoomWords.Any(w => flat.Contains(w, StringComparison.Ordinal))) {
            return rooms[0].Code;
        }

        var top = folder.Split('/')[0];
        if (s_aliases.TryGetValue(top, out var aliases)) {
            foreach (var (alias, leaf) in aliases) {
                if (flat.Contains(alias, StringComparison.Ordinal)) {
                    return rooms.FirstOrDefault(r => Leaf(r.Code).Equals(leaf, StringComparison.OrdinalIgnoreCase)).Code;
                }
            }
        }

        // 3. The plain teleporters of the Great Clock and the Kalypso voyage ("Trigger Teleport Deck 02" too).
        var here = rooms.ToList().FindIndex(r => r.Code.Equals(zone, StringComparison.OrdinalIgnoreCase));
        var plainName = name.Trim();
        var isOn = plainName.Equals("Trigger Teleport", StringComparison.OrdinalIgnoreCase)
                   || plainName.StartsWith("Trigger Teleport ", StringComparison.OrdinalIgnoreCase);
        var isBack = plainName.Equals("Teleport location", StringComparison.OrdinalIgnoreCase);
        if (here >= 0 && (isOn || isBack)) {
            if (top.Equals("Housing_VA_Gauntlet", StringComparison.OrdinalIgnoreCase)) {
                var step = isOn ? here + 1 : here - 1;
                return step >= 0 && step < rooms.Count ? rooms[step].Code : null;
            }

            if (top.Equals("Housing_Gauntlet_Voyage", StringComparison.OrdinalIgnoreCase) && here + 1 < rooms.Count) {
                return rooms[here + 1].Code;
            }
        }

        // 4. A room number.
        var two = s_twoNumbers.Match(name);
        var number = two.Success ? two.Groups[2].Value : s_oneNumber.Match(name) is { Success: true } one ? one.Groups[1].Value : null;
        if (number is not null && int.TryParse(number, out var wanted)) {
            var numbered = rooms.Where(r => s_endNumber.Match(Leaf(r.Code)) is { Success: true } end
                                            && int.TryParse(end.Groups[1].Value, out var n) && n == wanted).ToList();
            if (numbered.Count == 1) {
                return numbered[0].Code;
            }
        }

        // 5. The place the name goes to, by the rooms' game names (one room only).
        var toWords = s_toWord.Matches(name);
        var word = toWords.Count > 0 ? toWords[^1].Groups[1].Value : s_lastWord.Match(name) is { Success: true } last ? last.Groups[1].Value : "";
        var place = Plain(word);
        if (place.Length >= 4 && place.Any(char.IsLetter)) {
            var exact = rooms.Where(r => Plain(r.Name) == place).ToList();
            if (exact.Count == 1) {
                return exact[0].Code;
            }

            var close = rooms.Where(r => Plain(r.Name) is { Length: >= 4 } shown && (shown.Contains(place, StringComparison.Ordinal)
                                                                                     || place.Contains(shown, StringComparison.Ordinal)))
                .Select(r => r.Code).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (close.Count == 1) {
                return close[0];
            }
        }

        return null;
    }

    // The rooms of the gauntlet, first room first: the zones of the same folder, in their code names' order.
    private static List<(string Code, string Name)> RoomsOf(string zone) {
        var folder = zone[..(zone.LastIndexOf('/') + 1)];

        return [.. ZoneNames.All
            .Where(z => z.Code.StartsWith(folder, StringComparison.OrdinalIgnoreCase) && z.Code.IndexOf('/', folder.Length) < 0)
            .Select(z => (z.Code, z.Name ?? ""))
            .OrderBy(r => r.Code, StringComparer.OrdinalIgnoreCase)];
    }

    private static string Leaf(string code) => code[(code.LastIndexOf('/') + 1)..];

    // Lower case letters and digits only.
    private static string Flat(string text) => new([.. (text ?? "").ToLowerInvariant().Where(char.IsLetterOrDigit)]);

    // A place name to compare: lower case letters only, without "the" and "of" ("Temple of the Sands" = "TempleofSands").
    private static string Plain(string text)
        => new string([.. (text ?? "").ToLowerInvariant().Where(char.IsLetter)]).Replace("the", "").Replace("of", "");

}
