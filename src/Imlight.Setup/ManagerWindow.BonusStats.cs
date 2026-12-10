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
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace Imlight.Setup;

/// <summary>
/// Progress > Bonus Stats: pick everyone, or an account and then one of its wizards, and give them extra stats (or
/// lower them with a number below 0). Kept in spiraldb-extra/Customs/BonusStats.json; the server's BonusStats.cs reads
/// it when it changes, and each wizard gets the new numbers on the next zone change, with no restart.
/// </summary>
internal sealed partial class ManagerWindow {

    private const string BONUS_STATS = "Bonus Stats";
    private const string BONUS_STATS_FILE = "BonusStats.json";
    private const string BS_EVERYONE = "Everyone (every player)";

    // Kind as the file keeps it, words shown, whether it is a percent, whether a school can be picked.
    private static readonly (string Kind, string Words, bool Percent, bool HasSchool)[] s_bsKinds = [
        ("damage", "Damage", true, true),
        ("flatdamage", "Flat damage", false, true),
        ("resist", "Resist", true, true),
        ("flatresist", "Flat resist", false, true),
        ("accuracy", "Accuracy", true, true),
        ("pierce", "Pierce", true, true),
        ("critical", "Critical rating", false, true),
        ("block", "Block rating", false, true),
        ("pipconversion", "Pip conversion rating", false, true),
        ("health", "Max health", false, false),
        ("mana", "Max mana", false, false),
        ("powerpip", "Power pip chance", true, false),
        ("healing", "Outgoing healing", true, false),
        ("incominghealing", "Incoming healing", true, false),
        ("stunresist", "Stun resist", true, false),
        ("shadowpip", "Shadow pip rating", false, false),
        ("archmastery", "Archmastery", false, false),
    ];

    private static readonly string[] s_bsSchools = ["All", "Fire", "Ice", "Storm", "Myth", "Life", "Death", "Balance", "Shadow"];

    private sealed record BonusStat(string Kind, string School, double Value);

    private readonly ComboBox _bsAccount = new() { MinWidth = 240 };
    private readonly ComboBox _bsWizard = new() { MinWidth = 260 };
    private readonly ComboBox _bsKind = new() { MinWidth = 200 };
    private readonly ComboBox _bsSchool = new() { MinWidth = 120 };
    private readonly TextBox _bsValue = new() { Width = 90, Watermark = "10 or -10" };
    private readonly StackPanel _bsList = new() { Spacing = 6 };
    private readonly TextBlock _bsWho = new() { TextWrapping = TextWrapping.Wrap, FontWeight = FontWeight.SemiBold };
    private readonly TextBlock _bsSummary = new() { TextWrapping = TextWrapping.Wrap, Opacity = 0.8 };
    private bool _bsFilling;
    private bool _bsBuilt;

    private string BonusStatsPath => Path.Combine(_manager.CustomsFolder, BONUS_STATS_FILE);

    private Control BonusStatsTab() {
        _bsKind.ItemsSource = s_bsKinds.Select(k => k.Words).ToList();
        _bsKind.SelectedIndex = 0;
        _bsSchool.ItemsSource = s_bsSchools;
        _bsSchool.SelectedIndex = 0;
        _bsKind.SelectionChanged += (_, _) => _bsSchool.IsEnabled = _bsKind.SelectedIndex >= 0 && s_bsKinds[_bsKind.SelectedIndex].HasSchool;
        _bsAccount.SelectionChanged += (_, _) => {
            if (!_bsFilling) {
                FillBonusWizards();
                RenderBonusStats();
            }
        };
        _bsWizard.SelectionChanged += (_, _) => {
            if (!_bsFilling) {
                RenderBonusStats();
            }
        };

        var add = Primary("Add");
        ToolTip.SetTip(add, "Gives the stat. If the same stat and school is already there, its number is replaced.");
        var refresh = Plain("Refresh the account list");
        ToolTip.SetTip(refresh, "Reads the server's account and wizard list again. A wizard made a moment ago shows once it has logged in.");

        return Page(Fold("bolt", "Progress", "Give bonus stats",
            "Give every player, or one wizard, extra stats such as damage, resist, critical or health. A number below 0 lowers " +
            "the stat. They count in battle and on the spellbook's stats page. Because the game cannot say where a number came " +
            "from, the player gets a notice listing their Ahziael bonus stats when they enter the game, and .bonus shows them " +
            "any time. A player gets new numbers when they next change zones, with no restart. The game's files are never changed.",
            WithHint(new WrapPanel {
                Children = {
                    Spaced(WithCenter(new TextBlock { Text = "Who:" })),
                    Spaced(_bsAccount),
                    Spaced(_bsWizard),
                    Spaced(Action(refresh, () => { LoadBonusStats(); return Task.CompletedTask; })),
                },
            }, "Pick Everyone for every player, or an account and then one of its wizards. A wizard's own number wins over " +
               "Everyone's for the same stat and school. Wizards the server plays itself never get bonus stats."),
            WithMargin(_bsWho, new Thickness(0, 6, 0, 0)),
            _bsList,
            WithHint(new WrapPanel {
                Children = {
                    Spaced(WithCenter(new TextBlock { Text = "Add:" })),
                    Spaced(_bsValue),
                    Spaced(_bsKind),
                    Spaced(WithCenter(new TextBlock { Text = "school" })),
                    Spaced(_bsSchool),
                    Spaced(Action(add, () => { AddBonusStat(); return Task.CompletedTask; })),
                },
            }, "Type a number: 10 means +10% for a percent stat (damage, resist, accuracy, pierce, healing...) and +10 for a rating " +
               "or health. -10 lowers it. School is for school stats: All counts for every school."),
            _bsSummary));
    }

    /// <summary>Fills the account box from the server's list and shows the picked one's bonuses. Runs when the page shows.</summary>
    private void LoadBonusStats() {
        _bsBuilt = true;
        _bsFilling = true;
        try {
            var picked = _bsAccount.SelectedItem as string;
            var accounts = new List<string> { BS_EVERYONE };
            accounts.AddRange((WizardListNow() ?? []).Where(a => a.Wizards.Count > 0).Select(a => a.Account));
            _bsAccount.ItemsSource = accounts;
            _bsAccount.SelectedItem = picked is not null && accounts.Contains(picked) ? picked : BS_EVERYONE;
            FillBonusWizards();
        }
        finally {
            _bsFilling = false;
        }

        RenderBonusStats();
    }

    private void FillBonusWizards() {
        var wasFilling = _bsFilling;
        _bsFilling = true;
        try {
            var account = _bsAccount.SelectedItem as string;
            var picked = (_bsWizard.SelectedItem as BonusWizardChoice)?.Id;
            var wizards = account is null or BS_EVERYONE
                ? []
                : (WizardListNow() ?? []).FirstOrDefault(a => a.Account == account)?.Wizards ?? [];
            var choices = wizards.Select(w => new BonusWizardChoice(w.Id, w.Name, account ?? "",
                $"{w.Name}  ·  {(w.School.Length > 0 ? w.School : "no school")}, level {w.Level}")).ToList();
            _bsWizard.ItemsSource = choices;
            _bsWizard.IsVisible = choices.Count > 0;
            _bsWizard.SelectedItem = choices.FirstOrDefault(c => c.Id == picked) ?? choices.FirstOrDefault();
        }
        finally {
            _bsFilling = wasFilling;
        }
    }

    private sealed record BonusWizardChoice(string Id, string Name, string Account, string Shown) {
        public override string ToString() => Shown;
    }

    // Null for everyone; a wizard picked otherwise. False when an account is picked but no wizard yet.
    private bool BonusTarget(out BonusWizardChoice? wizard) {
        wizard = null;
        if (_bsAccount.SelectedItem is not string account || account == BS_EVERYONE) {
            return true;
        }

        wizard = _bsWizard.SelectedItem as BonusWizardChoice;

        return wizard is not null;
    }

    private void RenderBonusStats() {
        if (!_bsBuilt) {
            return;
        }

        _bsList.Children.Clear();
        var file = ReadBonusStats();
        if (!BonusTarget(out var wizard)) {
            _bsWho.Text = "Pick one of this account's wizards.";
            BonusSummary(file);

            return;
        }

        var stats = BonusStatsOf(file, wizard?.Id);
        _bsWho.Text = wizard is null
            ? $"Every player has {Count(stats.Count)}:"
            : $"{wizard.Name} has {Count(stats.Count)} of their own:";
        foreach (var stat in stats) {
            var remove = Plain("Remove");
            var shown = stat;
            _bsList.Children.Add(new DockPanel {
                Children = {
                    WithDock(Action(remove, () => { RemoveBonusStat(shown); return Task.CompletedTask; }), Dock.Right),
                    WithCenter(new TextBlock {
                        Text = DescribeBonus(stat), FontSize = 15,
                        Foreground = stat.Value < 0 ? new SolidColorBrush(Color.FromRgb(230, 90, 90)) : new SolidColorBrush(Color.FromRgb(110, 200, 120)),
                    }),
                },
            });
        }

        if (wizard is not null && BonusStatsOf(file, null) is { Count: > 0 } everyone) {
            _bsList.Children.Add(new TextBlock {
                Text = "Also from Everyone: " + string.Join(", ", everyone.Select(DescribeBonus)) + ".",
                TextWrapping = TextWrapping.Wrap, Opacity = 0.75,
            });
        }

        BonusSummary(file);

        static string Count(int n) => n == 0 ? "no bonus stats" : $"{n} bonus stat{(n == 1 ? "" : "s")}";
    }

    private void BonusSummary(JsonObject file) {
        var named = (file["Wizards"] as JsonObject ?? []).Count(w => (w.Value?["Stats"] as JsonArray)?.Count > 0);
        _bsSummary.Text = $"{(file["Everyone"] as JsonArray)?.Count ?? 0} for everyone, and {named} wizard{(named == 1 ? " has" : "s have")} bonus stats of their own.";
    }

    private static string DescribeBonus(BonusStat stat) {
        var kind = s_bsKinds.FirstOrDefault(k => k.Kind == stat.Kind);
        var school = kind.HasSchool && stat.School != "All" ? stat.School + " " : kind.HasSchool ? "All schools " : "";
        var number = stat.Value.ToString("0.##", CultureInfo.InvariantCulture);

        return $"{(stat.Value > 0 ? "+" : "")}{number}{(kind.Percent ? "%" : "")} {school}{(kind.Words ?? stat.Kind).ToLowerInvariant()}";
    }

    private void AddBonusStat() {
        if (!BonusTarget(out var wizard)) {
            Say("Pick a wizard first.", isError: true);

            return;
        }

        if (!double.TryParse((_bsValue.Text ?? "").Trim().TrimEnd('%').Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var value) || value == 0) {
            Say("Type a number other than 0, such as 10 or -10.", isError: true);

            return;
        }

        if (_bsKind.SelectedIndex < 0) {
            return;
        }

        var kind = s_bsKinds[_bsKind.SelectedIndex];
        var school = kind.HasSchool ? (_bsSchool.SelectedItem as string ?? "All") : "All";
        var stat = new BonusStat(kind.Kind, school, value);
        ChangeBonusStats(wizard, list => {
            list.RemoveAll(s => s.Kind == stat.Kind && s.School == stat.School);
            list.Add(stat);
        });
        Say($"Gave {(wizard is null ? "every player" : wizard.Name)} {DescribeBonus(stat)}. It counts when they next change zones.");
    }

    private void RemoveBonusStat(BonusStat stat) {
        if (!BonusTarget(out var wizard)) {
            return;
        }

        ChangeBonusStats(wizard, list => list.RemoveAll(s => s.Kind == stat.Kind && s.School == stat.School));
        Say($"Took {DescribeBonus(stat)} off {(wizard is null ? "every player" : wizard.Name)}.");
    }

    private void ChangeBonusStats(BonusWizardChoice? wizard, Action<List<BonusStat>> change) {
        try {
            var file = ReadBonusStats();
            var list = BonusStatsOf(file, wizard?.Id);
            change(list);
            var array = new JsonArray([
                .. list.Select(s => (JsonNode) new JsonObject { ["Kind"] = s.Kind, ["School"] = s.School, ["Value"] = s.Value }),
            ]);
            if (wizard is null) {
                file["Everyone"] = array;
            }
            else {
                var named = file["Wizards"] as JsonObject ?? [];
                file["Wizards"] = named;
                if (list.Count == 0) {
                    named.Remove(wizard.Id);
                }
                else {
                    named[wizard.Id] = new JsonObject { ["Name"] = wizard.Name, ["Account"] = wizard.Account, ["Stats"] = array };
                }
            }

            Directory.CreateDirectory(_manager.CustomsFolder);
            var path = BonusStatsPath;
            File.WriteAllText(path + ".saving", file.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
            File.Move(path + ".saving", path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException) {
            Say($"Could not save {BONUS_STATS_FILE}: {ex.Message}", isError: true);
        }

        RenderBonusStats();
    }

    private JsonObject ReadBonusStats() {
        try {
            if (File.Exists(BonusStatsPath)
                && JsonNode.Parse(File.ReadAllText(BonusStatsPath), documentOptions: new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip }) is JsonObject read) {
                return read;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) {
            Say($"Could not read {BONUS_STATS_FILE}: {ex.Message}", isError: true);
        }

        return new JsonObject { ["Everyone"] = new JsonArray(), ["Wizards"] = new JsonObject() };
    }

    // Everyone's (id null) or one wizard's bonuses, as a list to change.
    private static List<BonusStat> BonusStatsOf(JsonObject file, string? id) {
        var array = id is null ? file["Everyone"] as JsonArray : file["Wizards"]?[id]?["Stats"] as JsonArray;
        var list = new List<BonusStat>();
        foreach (var node in (array ?? []).OfType<JsonObject>()) {
            try {
                var kind = ((string?) node["Kind"] ?? "").Trim().ToLowerInvariant();
                if (kind.Length > 0) {
                    list.Add(new BonusStat(kind, (string?) node["School"] ?? "All", (double?) node["Value"] ?? 0));
                }
            }
            catch (Exception ex) when (ex is InvalidOperationException or FormatException) {
                // A hand-typed line the page cannot read is left out, and is gone from the file after the next save.
            }
        }

        return list;
    }

}
