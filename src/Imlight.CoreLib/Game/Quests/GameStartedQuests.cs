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
using System.Linq;
using Imlight.CoreLib.WizardData.Models.Player;

namespace Imlight.CoreLib.Game.Quests;

/// <summary>
/// Quests the game starts by itself, which no NPC ever offers. The quest data names an NPC in its first "Prep" line and
/// asks for nothing, so the NPC offered it to every new wizard: Merle Ambrose offered Advanced Placement from level 1,
/// while on live only the Level 50 Elixir starts it (the elixir's own game file names the quest). Each quest here is
/// started instead once the wizard has the registry entry the game sets for it.
/// </summary>
internal static class GameStartedQuests {

    /// <summary>The registry entry the Level 50 Elixir sets (its game file names it), which starts Advanced Placement.</summary>
    internal const string LEVEL_50_ELIXIR_USED = "Level50ElixirUsed";

    // Quest -> the wizard registry entry that starts it.
    private static readonly Dictionary<string, string> s_quests = new(StringComparer.OrdinalIgnoreCase) {
        ["WC-BOOST-MAIN-001"] = LEVEL_50_ELIXIR_USED,
    };

    /// <summary>True for a quest only the game starts: no NPC offers it.</summary>
    internal static bool IsGameStarted(string questName)
        => !string.IsNullOrEmpty(questName) && s_quests.ContainsKey(questName);

    /// <summary>The quests on the list whose starting entry the wizard has.</summary>
    internal static IEnumerable<string> DueFor(Wizard wizard)
        => wizard is null ? [] : s_quests.Where(q => wizard.HasRegistryValue(q.Value)).Select(q => q.Key);
}
