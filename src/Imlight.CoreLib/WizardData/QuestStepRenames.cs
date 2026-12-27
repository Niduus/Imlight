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

/*
 * Quest steps that changed their names. A wizard's saved quest keeps the names of its steps; when a quest file is
 * replaced and its steps are named anew ("1_WizardQuestGoalsTalkNPC" became "Goal"), a wizard who was partway through
 * still holds the old name. The server can't find that step, the quest book shows the quest with no step, and it never
 * moves on. spiraldb-extra/QuestStepRenames.json (made by tools/quest-step-renames/make_table.py from the history of
 * the quest files) says which old name is which new one, and which quests changed too much to match and start again.
 */

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Imcodec.ObjectProperty.TypeCache;
using Imlight.Common;
using Imlight.CoreLib.WizardData.Models.Player;

namespace Imlight.CoreLib.WizardData;

public static class QuestStepRenames {

    internal const string FILE_NAME = "QuestStepRenames.json";

    private sealed class Table {
        public Dictionary<string, Dictionary<string, string>> renames { get; set; }
        public List<string> restart { get; set; }
    }

    private static Dictionary<string, Dictionary<string, string>> s_renames = new(StringComparer.OrdinalIgnoreCase);
    private static HashSet<string> s_restart = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Reads the table. Runs when SpiralDB loads.</summary>
    public static void Load(string extraPath) {
        try {
            var path = CustomOverrides.Pick(Path.Combine(extraPath ?? "", FILE_NAME));
            if (!File.Exists(path)) {
                return;
            }

            var table = JsonSerializer.Deserialize<Table>(File.ReadAllText(path));
            var renames = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
            foreach (var (quest, steps) in table?.renames ?? []) {
                if (!string.IsNullOrEmpty(quest) && steps is { Count: > 0 }) {
                    renames[quest] = new Dictionary<string, string>(steps, StringComparer.Ordinal);
                }
            }

            s_renames = renames;
            s_restart = new HashSet<string>(table?.restart ?? [], StringComparer.OrdinalIgnoreCase);
            Logger.Information("Quest step renames: {0} quests with renamed steps, {1} that start again.",
                Logger.Args(renames.Count, s_restart.Count));
        } catch (Exception ex) {
            Logger.Warning("Quest step renames could not be read: {0}", Logger.Args(ex.Message));
        }
    }

    /// <summary>The name a step of <paramref name="questName"/> once called <paramref name="oldName"/> has now.</summary>
    public static bool TryGetNewName(string questName, string oldName, out string newName) {
        newName = null;
        return !string.IsNullOrEmpty(questName) && !string.IsNullOrEmpty(oldName)
            && s_renames.TryGetValue(questName, out var steps) && steps.TryGetValue(oldName, out newName);
    }

    /// <summary>The quest's steps changed too much to match old ones to new ones: it starts again from its first step.</summary>
    public static bool StartsAgain(string questName)
        => !string.IsNullOrEmpty(questName) && s_restart.Contains(questName);

    /// <summary>
    /// A wizard's saved steps of a quest, brought up to date with the quest as it is now. Steps under an old name take
    /// the new name and keep their progress; an old step never started is dropped. When the quest changed too much to
    /// match (the "restart" list), or a started step has a name the quest doesn't know at all, the quest starts again
    /// from its first step (<paramref name="startedAgain"/>). Null when the saved steps are already fine.
    /// </summary>
    public static GoalInstance[] Repair(QuestTemplate quest, IEnumerable<GoalInstance> saved, ulong charId,
                                        out bool startedAgain, out List<string> renamed) {
        startedAgain = false;
        renamed = [];
        if (quest?.m_goals is not { Count: > 0 }) {
            return null;
        }

        var templates = quest.m_goals.Where(g => g is not null).ToList();
        var names = templates.Select(g => (string) g.m_goalName).ToHashSet(StringComparer.Ordinal);
        var goals = (saved ?? []).Where(g => g is not null).ToList();
        if (goals.All(g => names.Contains(g.GoalName ?? ""))) {
            return null;
        }

        string questName = quest.m_questName;
        startedAgain = StartsAgain(questName);
        if (!startedAgain) {
            foreach (var goal in goals.Where(g => !names.Contains(g.GoalName ?? "")).ToList()) {
                if (!TryGetNewName(questName, goal.GoalName, out var newName) || !names.Contains(newName)) {
                    continue;
                }

                // A not-yet-started copy of the new step (the "new steps" guard adds them) gives way to the old one.
                var twin = goals.FirstOrDefault(g => g.GoalName == newName);
                if (twin is not null) {
                    if (!goal.DoesPlayerHaveGoal() || twin.DoesPlayerHaveGoal()) {
                        goals.Remove(goal);
                        continue;
                    }

                    goals.Remove(twin);
                }

                renamed.Add($"{goal.GoalName} -> {newName}");
                goal.GoalName = newName;
                goal.GoalType = templates.First(g => (string) g.m_goalName == newName).m_goalType;
            }

            // Old names left: one never started is dropped; a started one means the wizard's place is lost.
            goals.RemoveAll(g => !names.Contains(g.GoalName ?? "") && !g.DoesPlayerHaveGoal());
            startedAgain = goals.Any(g => !names.Contains(g.GoalName ?? ""));
        }

        if (startedAgain) {
            goals = templates.Select(g => new GoalInstance(g, charId)).ToList();
            var first = (quest.m_startGoals ?? []).Select(n => (string) n).ToHashSet(StringComparer.Ordinal);
            foreach (var goal in goals.Where(g => first.Contains(g.GoalName))) {
                goal.BeginGoal();
            }
        }

        return [.. goals];
    }
}
