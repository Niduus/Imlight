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
 * DUNGEON EXITS
 * ========================================================================
 *
 * PURPOSE:
 * Where a dungeon's way out leads when neither the trigger nor SpiralDB names it: spiraldb-extra/DungeonExits.json,
 * made by tools/dungeon-teleports/wizard404_exits.py from Wizard404's zone records (the zone the dungeon connects to
 * whose sigil leads in, and that zone's spot named for the dungeon or beside the sigil). Spot is empty when the outside
 * zone has none for it: the wizard lands at its start.
 */

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using Imlight.Common;
using Imlight.CoreLib.WizardData;

namespace Imlight.CoreLib.Game.World;

internal static class DungeonExits {

    internal sealed record Exit(string Zone, string ExitZone, string Spot);

    private static readonly Imlight.CoreLib.Game.Tools.ReloadingLazy<Dictionary<string, Exit>> s_exits = new(Load);

    /// <summary>The way out of <paramref name="zonePath"/>, or null when Wizard404 had none.</summary>
    internal static Exit Of(string zonePath)
        => zonePath is not null && s_exits.Value.TryGetValue(zonePath, out var exit) ? exit : null;

    private static Dictionary<string, Exit> Load() {
        var exits = new Dictionary<string, Exit>(StringComparer.OrdinalIgnoreCase);
        var file = CustomOverrides.Pick(Path.Combine(SpiralDB.ExtraPath, "DungeonExits.json"));
        try {
            if (File.Exists(file)) {
                foreach (var exit in JsonSerializer.Deserialize<List<Exit>>(File.ReadAllText(file)) ?? []) {
                    if (!string.IsNullOrEmpty(exit?.Zone) && !string.IsNullOrEmpty(exit.ExitZone)) {
                        exits[exit.Zone] = exit;
                    }
                }
            }
        }
        catch (Exception e) {
            Logger.Warning("Failed to load dungeon exits {0}: {1}", Logger.Args(file, e.Message));
        }

        Logger.Information("Loaded {0} dungeon exits from Wizard404's zone records.", Logger.Args(exits.Count));
        return exits;
    }
}
