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
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Imlight.Setup;

/// <summary>
/// Fix my quest, on the My Quests tab: each quest card has a Fix my quest button, and the top row checks every quest at
/// once. The button runs .fixquest in the game for the picked wizard; the server looks at the quest, changes nothing,
/// and writes what it found to quest-fix/&lt;wizard id&gt;.json beside it (Imlight.CoreLib QuestService.FixQuest). The
/// card then says what is wrong in plain words and offers the safe repair, which runs only when it is clicked
/// (.fixquest &lt;code&gt; yes). Start over (.fixquest &lt;code&gt; over) asks first. When the game plays on a server on
/// another PC, the answer shows in the game's chat instead.
/// </summary>
internal sealed partial class ManagerWindow {

    private const string FIX_FOLDER = "quest-fix";

    /// <summary>What the server's check said about one quest.</summary>
    private sealed record MqFix(string Quest, string Title, string Problem, string Repair, string RepairText, bool CanStartOver);

    private Dictionary<string, MqFix> _mqFixes = new(StringComparer.OrdinalIgnoreCase);
    private string _mqFixDone = "", _mqFixFile = "";
    private DateTime _mqFixWritten;
    // The quests whose check or repair was asked for and not answered yet, and when.
    private readonly Dictionary<string, DateTime> _mqFixAsked = new(StringComparer.OrdinalIgnoreCase);
    private const string MQ_FIX_ALL = "*";
    private readonly DateTime _mqFixSince = DateTime.UtcNow;

    private string MqFixFolder => Path.Combine(_manager.ServerFolder, FIX_FOLDER);

    /// <summary>The top row's button: checks every quest the wizard has.</summary>
    private Button MqFixAllButton() {
        var button = Plain("Fix my quest: check them all");
        ToolTip.SetTip(button, "Looks at every quest in your quest book and says, on each card, what keeps it from going on and " +
                               "the safe repair. Checking changes nothing (.fixquest).");

        return Action(button, () => AskMqFix(MQ_FIX_ALL, ".fixquest", "Checking all your quests."));
    }

    /// <summary>The card's button: checks this one quest.</summary>
    private Button MqFixButton(string code, string title) {
        var button = Primary("Fix my quest");
        ToolTip.SetTip(button, "Looks at this quest and says what keeps it from going on, with a safe repair you can run. " +
                               "Checking changes nothing (.fixquest).");

        return Action(button, () => AskMqFix(code, $".fixquest {code}", $"Checking {title}."));
    }

    private Task AskMqFix(string code, string command, string said) {
        _mqFixAsked[code] = DateTime.UtcNow;
        var task = RunMq(command, said);
        RenderMqBook();

        return task;
    }

    /// <summary>
    /// Reads the picked wizard's last Fix my quest answer when the server wrote it since. True when it changed. Runs with the
    /// rest of the tab every two seconds.
    /// </summary>
    private bool LoadMqFix() {
        var wizard = _mqWizard.SelectedItem as QuestWizard;
        var file = wizard is null ? "" : Path.Combine(MqFixFolder, Path.GetFileNameWithoutExtension(wizard.File) + ".json");
        try {
            var written = file.Length > 0 && File.Exists(file) ? File.GetLastWriteTimeUtc(file) : default;
            if (file == _mqFixFile && written == _mqFixWritten) {
                // Nothing came back for a long time: the button stops saying "checking".
                return _mqFixAsked.Count > 0 && ForgetOldMqFixAsks();
            }

            var fixes = new Dictionary<string, MqFix>(StringComparer.OrdinalIgnoreCase);
            var done = "";
            // Only answers written since Ahziael opened: an old one would speak of quests as they were then.
            if (written > _mqFixSince && JsonNode.Parse(File.ReadAllText(file)) is JsonObject answer) {
                done = (string?) answer["done"] ?? "";
                foreach (var node in answer["quests"] as JsonArray ?? []) {
                    if (node is not JsonObject quest || (string?) quest["quest"] is not { Length: > 0 } code) {
                        continue;
                    }

                    fixes[code] = new MqFix(code, (string?) quest["title"] ?? code, (string?) quest["problem"] ?? "",
                        (string?) quest["repair"] ?? "", (string?) quest["repairText"] ?? "", (bool?) quest["canStartOver"] ?? false);
                }
            }

            // A new answer came, or another wizard is picked: nothing asked is waiting any more.
            _mqFixAsked.Clear();
            (_mqFixes, _mqFixDone, _mqFixFile, _mqFixWritten) = (fixes, done, file, written);

            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException) {
            return false;
        }
    }

    private bool ForgetOldMqFixAsks() {
        var old = _mqFixAsked.Where(a => DateTime.UtcNow - a.Value > TimeSpan.FromSeconds(20)).Select(a => a.Key).ToList();
        foreach (var code in old) {
            _mqFixAsked.Remove(code);
        }

        return old.Count > 0;
    }

    /// <summary>What Fix my quest says on a quest's card: waiting, or what was found with its repair. Null when nothing was asked.</summary>
    private Control? MqFixPanel(string code, string title) {
        var waiting = _mqFixAsked.ContainsKey(code) || _mqFixAsked.ContainsKey(MQ_FIX_ALL);
        _mqFixes.TryGetValue(code, out var fix);
        if (!waiting && fix is null) {
            return null;
        }

        var stack = new StackPanel { Spacing = 6 };
        stack.Children.Add(new TextBlock { Text = "FIX MY QUEST", FontSize = 11, FontWeight = FontWeight.Bold, Foreground = ManagerTheme.Accent("Quests") });
        if (waiting) {
            stack.Children.Add(Sub(_manager.TypesIntoGame
                ? "Asked in the game. This server is on another PC, so the answer shows in the game's chat."
                : "Checking in the game… This needs the server running and this wizard logged in."));
        }

        if (fix is not null) {
            if (_mqFixDone.Length > 0 && _mqFixes.Count == 1) {
                stack.Children.Add(new SelectableTextBlock { Text = "Done: " + _mqFixDone, TextWrapping = TextWrapping.Wrap, Foreground = GOOD });
            }

            stack.Children.Add(new SelectableTextBlock { Text = fix.Problem, TextWrapping = TextWrapping.Wrap, FontWeight = FontWeight.SemiBold });
            var buttons = new WrapPanel();
            if (fix.Repair.Length > 0) {
                stack.Children.Add(new SelectableTextBlock { Text = "Safe repair: " + fix.RepairText, TextWrapping = TextWrapping.Wrap });
                var repair = Primary("Do the safe repair");
                ToolTip.SetTip(repair, "Runs the repair above for this quest only (.fixquest " + code + " yes). The server checks the " +
                                       "quest again first, so it only does what the quest still needs. No reward is given twice.");
                buttons.Children.Add(Spaced(Action(repair, () => AskMqFix(code, $".fixquest {code} yes", $"Repairing {title}."))));
            }

            if (fix.CanStartOver) {
                var over = Plain("Start this quest over");
                ToolTip.SetTip(over, "Starts the quest again from its first step (.fixquest " + code + " over). Rewards you already " +
                                     "got from it are not given again. Use it when the repair didn't help.");
                buttons.Children.Add(Spaced(Action(over, async () => {
                    if (await ConfirmAsync($"Start {title} over from its first step? The steps you did in it are forgotten, " +
                                           "and rewards you already got from it are not given again.")) {
                        await AskMqFix(code, $".fixquest {code} over", $"Starting {title} over.");
                    }
                })));
            }

            if (fix.Repair.Length == 0 && !fix.CanStartOver) {
                stack.Children.Add(Sub("There is no repair to run for this. If it still seems stuck, tell the host."));
            }

            if (buttons.Children.Count > 0) {
                stack.Children.Add(buttons);
            }
        }

        return new Border {
            Margin = new Thickness(0, 6, 0, 0), Padding = new Thickness(12, 8), CornerRadius = new CornerRadius(8),
            Background = ManagerTheme.Brush(ManagerTheme.AccentColor("Quests"), 26),
            BorderBrush = fix is { Repair.Length: > 0 } ? ManagerTheme.Brush(ManagerTheme.WARN, 160) : ManagerTheme.Brush(ManagerTheme.AccentColor("Quests"), 90),
            BorderThickness = new Thickness(1),
            Child = stack,
        };
    }

}
