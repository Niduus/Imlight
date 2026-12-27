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
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using Akka.Actor;
using Imcodec.ObjectProperty.TypeCache;
using Imlight.Common;
using Imlight.CoreLib.Game.Quests;
using Imlight.CoreLib.Shared.Packets;
using Imlight.CoreLib.WizardData.Collections;
using Imlight.CoreLib.WizardData.Models.Player;

namespace Imlight.CoreLib.Game.Services;

/// <summary>
/// Fix my quest (.fixquest, and the Fix my quest button on Ahziael's My Quests tab). The check looks at a quest the wizard
/// holds and changes nothing: it says, in plain words, what keeps the quest from going on and which safe repair puts it
/// right. The repair only runs when the player asks for it, and the check runs again first, so a repair is never done on
/// an old answer. Every repair is one the quest safety guards (QuestSafety) already trust: rewards already given are never
/// given twice, and no quest is finished for the player. The answer is said in chat and written to
/// quest-fix/&lt;wizard id&gt;.json beside the server, which the button reads.
/// </summary>
internal partial class QuestService {

    private const string FIX_FOLDER = "quest-fix";

    // The repairs, from the least to the most a repair changes. "" = nothing to repair.
    internal const string FIX_NONE = "";
    internal const string FIX_OLD_STEP_NAMES = "stepnames";
    internal const string FIX_NEW_STEPS = "newsteps";
    internal const string FIX_NOTHING_TO_DO = "moveon";
    internal const string FIX_USED_OBJECT = "objectback";
    internal const string FIX_TURNED_OFF = "turnedoff";
    internal const string FIX_COUNT_MET = "countmet";
    internal const string FIX_ELSEWHERE = "goto";
    internal const string FIX_GONE = "remove";
    internal const string FIX_START_OVER = "startover";

    /// <summary>What the check found for one quest.</summary>
    private sealed record QuestFixFinding(string Quest, string Title, string Problem, string Repair, string RepairText,
                                          bool CanStartOver, string Step, string Zone);

    /// <summary>
    /// The MSG_QUESTCOMMAND actions of Fix my quest: "fixcheck" (one quest, or every quest when no code is given),
    /// "fixgo" (that quest's repair) and "fixover" (start that quest over from its first step).
    /// </summary>
    private void CommandFixQuest(Wizard wizard, string action, string code) {
        try {
            if (wizard?.QuestBehavior is null) {
                return;
            }

            // The host switched the quest safety guards off: Fix my quest is one of them.
            if (!QuestSafety.Enabled) {
                const string off = "The quest safety guards are switched off on this server, so Fix my quest can't run. The host can switch them on in Ahziael's Settings ([QuestSafety] Enabled).";
                CommandReply(off);
                WriteFixAnswer(wizard, [], off);
                return;
            }

            code = (code ?? "").Trim();
            var held = wizard.QuestBehavior.CurrentQuestInstances.Where(q => q is not null).ToList();
            if (held.Count == 0) {
                CommandReply("Fix my quest: you have no quests right now.");
                WriteFixAnswer(wizard, [], "You have no quests right now.");
                return;
            }

            var picked = code.Length == 0
                ? held
                : held.Where(q => q.QuestName.Equals(code, StringComparison.OrdinalIgnoreCase)).ToList();
            if (picked.Count == 0) {
                var said = $"You don't have the quest {code} right now, so there is nothing to fix.";
                CommandReply("Fix my quest: " + said);
                WriteFixAnswer(wizard, [], said);
                return;
            }

            if (action == "fixcheck") {
                var findings = picked.Select(q => CheckQuestForFix(wizard, q)).ToList();
                foreach (var finding in findings) {
                    SayFinding(finding);
                }

                WriteFixAnswer(wizard, findings, null);
                return;
            }

            if (code.Length == 0 || picked.Count != 1) {
                CommandReply("Fix my quest: say which quest to repair, for example .fixquest WC-MAIN-C01-001 yes");
                return;
            }

            var instance = picked[0];
            // The check runs again now: the repair is the one the quest needs at this moment, not an old answer.
            var now = CheckQuestForFix(wizard, instance);
            var done = action == "fixover" ? StartQuestOver(wizard, instance, now) : RunFixRepair(wizard, instance, now);
            CommandReply("Fix my quest: " + done);
            Logger.Information("Fix my quest: {0} {1} '{2}' ({3}): {4}",
                Logger.Args(wizard.CharId, action, instance.QuestName, now.Repair, done));
            NoteProgress(wizard);

            // What the quest looks like after the repair, so the button shows it straight away.
            var after = wizard.QuestBehavior.CurrentQuestInstances.FirstOrDefault(q => q is not null
                && q.QuestName.Equals(now.Quest, StringComparison.OrdinalIgnoreCase));
            WriteFixAnswer(wizard, after is null ? [] : [CheckQuestForFix(wizard, after)], done);
        }
        catch (Exception ex) {
            Logger.Error("Fix my quest failed for {0} ({1} {2}): {3} {4}", Logger.Args(wizard?.CharId, action, code, ex.Message, ex.StackTrace));
            CommandReply("Fix my quest couldn't look at this quest. Nothing was changed. Try .stuck, or tell the host.");
        }
    }

    /// <summary>Looks at one held quest and says what keeps it from going on. Changes nothing.</summary>
    private QuestFixFinding CheckQuestForFix(Wizard wizard, QuestInstance instance) {
        string quest = instance.QuestName;
        var template = GetQuestTemplate(quest);
        if (template?.m_goals is null) {
            return new QuestFixFinding(quest, quest,
                "This quest is no longer on the server, so it can never go on.",
                FIX_GONE, "Take it out of your quest book. If the server gets it back, it can be offered to you again.",
                false, "", "");
        }

        string title = QuestTitleOf(template);
        var canStartOver = CanStartOver(template);
        var goals = (instance.GoalProgress ?? []).Where(g => g is not null).ToList();
        var names = template.m_goals.Where(g => g is not null).Select(g => (string) g.m_goalName).ToHashSet(StringComparer.Ordinal);
        var active = template.m_goals.Where(g => g is not null && instance.IsGoalActive(g.m_goalName)).ToList();
        var step = active.Count > 0 ? QuestSafety.StepTitleOf(active[0]) : "";
        var zone = active.Select(QuestSafety.ZoneOf).FirstOrDefault(z => z.Length > 0) ?? "";
        QuestFixFinding Found(string problem, string repair, string repairText)
            => new(quest, title, problem, repair, repairText, canStartOver, step, zone);

        // A step saved under a name the quest no longer has: the quest book shows the quest with no step.
        if (goals.Any(g => !names.Contains(g.GoalName ?? "") && g.DoesPlayerHaveGoal())) {
            return Found("The quest was changed after you started it, and the step you were on has a new name, so the quest book shows no step.",
                FIX_OLD_STEP_NAMES, "Give your steps their new names and keep what you did. If they can't be matched, the quest starts again from its first step (no reward is given twice).");
        }

        if (DungeonQuestIndex.IsDungeonQuest(quest) || s_tutorialControlQuests.Contains(quest)) {
            return Found(active.Count > 0
                    ? $"Nothing looks broken. This quest goes on inside its dungeon or the tutorial, so only playing it there moves it on. You are on '{step}'."
                    : "This quest goes on inside its dungeon or the tutorial, so it moves on when you play it there.",
                FIX_NONE, "") with { CanStartOver = false };
        }

        if (_pendingGoalCompletions.Any(p => p.QuestId == instance.ID)) {
            return Found("A step just finished and its talk is still waiting for you. Talk to the NPC again, or leave the area and come back.",
                FIX_NONE, "");
        }

        // Steps the quest got since the wizard started it: its next step could never start.
        if (goals.Count > 0 && template.m_goals.Any(g => g is not null && goals.All(p => p.GoalName != g.m_goalName))) {
            return Found("The quest got new steps after you started it, and your copy doesn't have them, so the next step can't start.",
                FIX_NEW_STEPS, "Add the new steps to your copy of the quest. What you did stays done.");
        }

        if (active.Count == 0) {
            return Found("The quest has no step for you to do right now, so it can't move on by itself.",
                FIX_NOTHING_TO_DO, "Move the quest on: its next step starts, or, if every step is done, the quest is finished as it should have been.");
        }

        foreach (var goal in active) {
            var (why, zoneOnly) = QuestSafety.WhyTurnedOff(quest, goal);
            if (why is null) {
                continue;
            }

            return zoneOnly
                ? Found($"The step '{QuestSafety.StepTitleOf(goal)}' can't be done right now, because {why}. It waits for you until the host turns it back on (Ahziael, Game Rules, On and Off).",
                    FIX_NONE, "")
                : Found($"The step '{QuestSafety.StepTitleOf(goal)}' can't be done, because {why}.",
                    FIX_TURNED_OFF, "Count this one step as done for you, so the quest goes on to its next step.");
        }

        var objects = QuestSafety.UsedLooksNeededAgain(wizard, (q, g) => IsActiveUseStep(wizard, q, g));
        if (objects.Count > 0) {
            var named = string.Join(", ", objects.Select(QuestSafety.NameOf).Distinct());
            return Found($"Your step needs {named}, but it still looks used up from before, so you can't use it again.",
                FIX_USED_OBJECT, $"Bring {named} back so you can use it for this step.");
        }

        foreach (var goal in active.Where(IsTalliedGoal)) {
            var progress = goals.FirstOrDefault(g => g.GoalName == goal.m_goalName);
            var total = (int) Madlibs.QuestMadlibs.GetGoalTotal(goal);
            if (progress is not null && total > 0 && progress.CurrentProgress >= total && !progress.IsGoalCompleted()) {
                return Found($"You already have {progress.CurrentProgress} of {total} for '{QuestSafety.StepTitleOf(goal)}', but the step didn't finish.",
                    FIX_COUNT_MET, "Finish this step, since you already have the full count. The quest goes on to its next step.");
            }
        }

        var here = wizard.Zone ?? "";
        if (zone.Length > 0 && !zone.Equals(here, StringComparison.OrdinalIgnoreCase)
            && StepSpotFor(template, instance) is { } spot && !spot.Zone.Equals(here, StringComparison.OrdinalIgnoreCase)) {
            return Found($"Nothing looks broken. Your step '{step}' happens in {World.ZoneNames.Shown(spot.Zone)}, and you are somewhere else.",
                FIX_ELSEWHERE, $"Take you to {World.ZoneNames.Shown(spot.Zone)}, {spot.How}.");
        }

        return Found($"Nothing looks broken. You are on '{step}'{(zone.Length > 0 ? $" ({World.ZoneNames.Shown(zone)})" : "")}.",
            FIX_NONE, "");
    }

    // A quest whose first step can be started again safely: not a dungeon's, the tutorial's or one that repeats, and only
    // while rewards are given once (QuestSafety.RewardsOnce), so starting over never gives a reward again.
    private static bool CanStartOver(QuestTemplate template)
        => QuestSafety.RewardsOnce && template?.m_goals is { Count: > 0 } && template.m_startGoals is { Count: > 0 }
           && !DungeonQuestIndex.IsDungeonQuest(template.m_questName) && !s_tutorialControlQuests.Contains((string) template.m_questName)
           && template.m_questRepeat == 0 && !QuestOptions.IsRepeatable(template.m_questName);

    // Where the step the wizard is on happens (QuestStepSpots, as the My Quests tab's Go there button), or null.
    private static Tools.QuestStepSpots.Spot StepSpotFor(QuestTemplate template, QuestInstance instance) {
        var goals = template.m_goals ?? [];
        for (var i = 0; i < goals.Count; i++) {
            if (goals[i] is not null && instance.IsGoalActive(goals[i].m_goalName)) {
                return Tools.QuestStepSpots.Find(template, i + 1);
            }
        }

        return null;
    }

    /// <summary>Runs the repair the check found. Returns what was done, for the chat and the button.</summary>
    private string RunFixRepair(Wizard wizard, QuestInstance instance, QuestFixFinding found) {
        var template = GetQuestTemplate(instance.QuestName);
        switch (found.Repair) {
            case FIX_NONE:
                return $"{found.Title}: {found.Problem} Nothing was changed.";

            case FIX_GONE: {
                if (wizard.RemoveQuest(instance.QuestName)) {
                    SendRemoveQuest(instance.ID);
                }

                WizardCollection.UpdateCharacterQuestBehavior(wizard);
                return $"{found.Title} is out of your quest book.";
            }

            case FIX_OLD_STEP_NAMES:
                BringStepNamesUpToDate(wizard);
                return $"{found.Title}: your steps match the quest again (if they couldn't be matched, it started again from its first step, and no reward is given twice). Leave the area and come back to see it in your quest book.";

            case FIX_NEW_STEPS: {
                var known = (instance.GoalProgress ?? []).Where(g => g is not null).Select(g => g.GoalName).ToHashSet(StringComparer.Ordinal);
                var missing = template.m_goals.Where(g => g is not null && !known.Contains(g.m_goalName))
                    .Select(g => new GoalInstance(g, wizard.CharId)).ToList();
                instance.GoalProgress = [.. instance.GoalProgress ?? [], .. missing];
                QuestInstanceCollection.AddMissingGoals(instance.ID, missing);
                // With the steps in place, a quest with nothing to do moves on as it should.
                var moved = template.m_goals.Any(g => g is not null && instance.IsGoalActive(g.m_goalName))
                    ? null
                    : FixQuestWithNothingToDo(wizard, instance, template);
                return $"{found.Title}: {missing.Count} new step{(missing.Count == 1 ? "" : "s")} added.{(moved is null ? "" : " Then " + moved)}";
            }

            case FIX_NOTHING_TO_DO: {
                var line = FixQuestWithNothingToDo(wizard, instance, template);
                return line is null
                    ? $"{found.Title}: the quest's next step couldn't be worked out, so nothing was changed. You can start it over from its first step instead."
                    : $"{found.Title}: {line}";
            }

            case FIX_USED_OBJECT: {
                var restored = QuestSafety.RestoreUsedLooks(wizard, (q, g) => IsActiveUseStep(wizard, q, g));
                if (restored.Count > 0) {
                    SessionActor.ActorRef.Tell(new RestoreQuestObjectLooks { Looks = [.. restored.Select(r => (r.Tag, r.State))] });
                }

                return restored.Count == 0
                    ? $"{found.Title}: the object was already back. Leave the area and come back if you can't see it."
                    : $"{found.Title}: {string.Join(", ", restored.Select(r => QuestSafety.NameOf(r.TemplateId)).Distinct())} is back. Leave the area and come back if you can't see it.";
            }

            case FIX_TURNED_OFF: {
                foreach (var goal in template.m_goals.Where(g => g is not null && instance.IsGoalActive(g.m_goalName)).ToList()) {
                    var (why, zoneOnly) = QuestSafety.WhyTurnedOff(instance.QuestName, goal);
                    if (why is not null && !zoneOnly) {
                        CompleteGoal(instance, goal, showCompletionDialogue: false);
                        return $"{found.Title}: the step '{QuestSafety.StepTitleOf(goal)}' counts as done, because {why}.";
                    }
                }

                return $"{found.Title}: nothing needed doing any more.";
            }

            case FIX_COUNT_MET: {
                foreach (var goal in template.m_goals.Where(g => g is not null && instance.IsGoalActive(g.m_goalName) && IsTalliedGoal(g)).ToList()) {
                    var progress = instance.GoalProgress?.FirstOrDefault(g => g is not null && g.GoalName == goal.m_goalName);
                    var total = (int) Madlibs.QuestMadlibs.GetGoalTotal(goal);
                    if (progress is not null && total > 0 && progress.CurrentProgress >= total) {
                        CompleteGoal(instance, goal);
                        return $"{found.Title}: the step '{QuestSafety.StepTitleOf(goal)}' is done.";
                    }
                }

                return $"{found.Title}: nothing needed doing any more.";
            }

            case FIX_ELSEWHERE: {
                if (StepSpotFor(template, instance) is not { } spot) {
                    return $"{found.Title}: the server doesn't know where your step is any more, so you stay where you are.";
                }

                if (World.TeleportRooms.Refusal(spot.Zone, wizard.Zone) is { } closed) {
                    return $"{found.Title}: your step is in {World.ZoneNames.Shown(spot.Zone)}. {closed}";
                }

                SessionActor.ActorRef.Tell(new ZONE_102_PROTOCOL.MSG_ZONETRANSFER {
                    DestinationZone = spot.Zone,
                    DestinationLocation = spot.Location,
                    SendToClient = true,
                    OwnerCharId = wizard.CharId,
                });
                return $"{found.Title}: taking you to {World.ZoneNames.Shown(spot.Zone)}, {spot.How}.";
            }
        }

        return $"{found.Title}: nothing was changed.";
    }

    /// <summary>
    /// Starts a held quest again from its first step, as .quest forcegrant does for a finished one: what the old run
    /// already gave is written down first (QuestSafety, RewardsOnce), so no reward comes twice. Never for a dungeon's,
    /// the tutorial's or a repeating quest.
    /// </summary>
    private string StartQuestOver(Wizard wizard, QuestInstance instance, QuestFixFinding found) {
        var template = GetQuestTemplate(instance.QuestName);
        if (!CanStartOver(template)) {
            return $"{found.Title} can't be started over here: a dungeon's, the tutorial's or a repeating quest moves on where it is played, and starting over needs the server's \"rewards once\" guard on. Nothing was changed.";
        }

        string quest = template.m_questName;
        QuestSafety.RememberRewardsBeforeReset(wizard, quest);
        if (wizard.RemoveQuest(instance.QuestName)) {
            SendRemoveQuest(instance.ID);
        }

        wizard.QuestBehavior.RemoveAllQuestRegistryEntries(quest);
        WizardCollection.UpdateCharacterQuestBehavior(wizard);
        StartQuest(template, wizard);

        return wizard.HasQuest(quest)
            ? $"{found.Title} starts again from its first step. Rewards you already got from it are not given again."
            : $"{found.Title} couldn't start again. Ask the host to give it to you on Ahziael's My Quests tab.";
    }

    private void SayFinding(QuestFixFinding finding) {
        CommandReply($"Fix my quest, {finding.Title}: {finding.Problem}");
        if (finding.Repair.Length > 0) {
            CommandReply($"  Safe repair: {finding.RepairText} Type .fixquest {finding.Quest} yes to do it.");
        }
        else if (finding.CanStartOver) {
            CommandReply($"  If you still can't go on, .fixquest {finding.Quest} over starts it again from its first step (no reward is given twice).");
        }
    }

    // quest-fix/<wizard id>.json beside the server: what the last check found, and what the last repair did.
    private static void WriteFixAnswer(Wizard wizard, List<QuestFixFinding> findings, string done) {
        try {
            var list = new JsonArray();
            foreach (var f in findings) {
                list.Add(new JsonObject {
                    ["quest"] = f.Quest, ["title"] = f.Title, ["problem"] = f.Problem, ["repair"] = f.Repair,
                    ["repairText"] = f.RepairText, ["canStartOver"] = f.CanStartOver, ["step"] = f.Step, ["zone"] = f.Zone,
                });
            }

            var answer = new JsonObject {
                ["updated"] = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
                ["wizard"] = wizard.PlayerNameBehavior?.GetWizardName() ?? "",
                ["done"] = done ?? "",
                ["quests"] = list,
            };

            var folder = Path.Combine(Directory.GetCurrentDirectory(), FIX_FOLDER);
            Directory.CreateDirectory(folder);
            var path = Path.Combine(folder, wizard.CharId.ToString(CultureInfo.InvariantCulture) + ".json");
            File.WriteAllText(path + ".tmp", answer.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
            File.Move(path + ".tmp", path, overwrite: true);
        }
        catch (Exception ex) {
            Logger.Debug("Fix my quest: the answer for Ahziael was not written: {0}", Logger.Args(ex.Message));
        }
    }

}
