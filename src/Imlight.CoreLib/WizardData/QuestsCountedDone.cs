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
using Imlight.Common;

namespace Imlight.CoreLib.WizardData;

/// <summary>
/// Quests of the live game the server has no quest file for, while the game's own files wait on them being done
/// (spiraldb-extra/QuestsCountedDone.json). Each counts as finished for every wizard as long as the server has no quest of
/// that code. Cyclops Lane's chariot to Aquila and Aquila's first quest wait for "WC-PreAQ-C02-002_Complete", from an
/// intro quest the server never had: the chariot never offered Press X and the only way in was .teleport (2026-12-18).
/// </summary>
public static class QuestsCountedDone {

    internal const string FILE_NAME = "QuestsCountedDone.json";

    private static HashSet<string> s_done = new(StringComparer.OrdinalIgnoreCase);

    private sealed record FileModel(Dictionary<string, string> Quests);

    /// <summary>Reads the list. Runs after SpiralDB loads; a code the server has a quest for is left out.</summary>
    public static void Load(string extraPath) {
        try {
            var path = CustomOverrides.Pick(Path.Combine(extraPath ?? "", FILE_NAME));
            if (!File.Exists(path)) {
                s_done = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                return;
            }

            var read = JsonSerializer.Deserialize<FileModel>(File.ReadAllText(path),
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            s_done = new HashSet<string>((read?.Quests?.Keys ?? Enumerable.Empty<string>())
                .Where(code => !string.IsNullOrWhiteSpace(code) && !SpiralDB.QuestExists(code)), StringComparer.OrdinalIgnoreCase);
            Logger.Information("Quests counted as done: {0} quests the server has no file for.", Logger.Args(s_done.Count));
        } catch (Exception ex) {
            Logger.Warning("Quests counted as done could not be read: {0}", Logger.Args(ex.Message));
        }
    }

    /// <summary>Whether the quest <paramref name="questName"/> counts as finished for every wizard.</summary>
    public static bool Has(string questName) => !string.IsNullOrEmpty(questName) && s_done.Contains(questName);

}
