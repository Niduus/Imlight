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
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using Imcodec.MessageLayer.Generated;
using Imcodec.ObjectProperty.TypeCache;
using Imlight.Common;
using Imlight.CoreLib.Game.Equipment;
using Imlight.CoreLib.WizardData;
using Imlight.CoreLib.WizardData.Models.Player;

namespace Imlight.CoreLib.Game.Effects;

/// <summary>
/// Ahziael bonus stats: extra stats the server gives to every player or to named wizards, on top of gear, pets and
/// jewels. They use the game's own stat kinds (the same list as Blood Moon gear, <see cref="CustomGear.Effect"/>), so
/// battles use them and the spellbook stats page counts them. The game cannot say where a number came from, so the
/// wizard is told in a notice when entering the game, and `.bonus` lists them any time.
/// </summary>
/// <remarks>
/// Kept in Customs/BonusStats.json: { "Everyone": [ { "Kind", "School", "Value" } ],
/// "Wizards": { "<character id>": { "Name", "Account", "Stats": [ ... ] } } }. Ahziael's Bonus Stats page writes it.
/// The file is read again whenever it changes, and each wizard gets the new bonuses on the next zone change.
/// </remarks>
internal static class BonusStats {

    internal const string FILE = "BonusStats.json";
    internal const string EVERYONE = "Everyone";

    private static string FilePath => Path.Combine(SpiralDB.ExtraPath, "Customs", FILE);

    private static readonly object s_lock = new();
    private static DateTime s_checked = DateTime.MinValue;
    private static DateTime s_fileTime = DateTime.MinValue;
    private static Table s_table = new([], []);

    /// <summary>Everyone's bonuses, and each wizard's by character id.</summary>
    internal sealed record Table(List<CustomGear.Stat> Everyone, Dictionary<ulong, Entry> Wizards);

    /// <summary>One wizard's own bonuses; the name and account are kept only so the file reads well.</summary>
    internal sealed record Entry(string Name, string Account, List<CustomGear.Stat> Stats);

    private sealed class Applied {
        internal readonly List<(string Name, WizStatisticEffect Effect, WizStatisticEffect Shown)> Effects = [];
    }

    private static readonly ConditionalWeakTable<Wizard, Applied> s_applied = new();
    private static readonly ConditionalWeakTable<Wizard, StrongBox<string>> s_told = new();

    // ------------------------------------------------------------------ putting them on and taking them off

    /// <summary>
    /// The bonuses this wizard gets: everyone's first, then the wizard's own. A kind and school in both counts once,
    /// with the wizard's own number. Server-played wizards get none.
    /// </summary>
    internal static List<CustomGear.Stat> For(Wizard wizard) {
        if (wizard is null || wizard.IsBot) {
            return [];
        }

        var table = Current;
        var own = table.Wizards.TryGetValue(wizard.CharId, out var entry) ? entry.Stats : [];
        var result = table.Everyone.Where(e => !own.Any(o => Same(o, e))).ToList();
        result.AddRange(own);

        return result;
    }

    /// <summary>Adds the wizard's bonuses to the battle stats and lists them as effects so the stats page counts them.</summary>
    internal static void Apply(Wizard wizard) {
        var applied = s_applied.GetValue(wizard, _ => new Applied());
        foreach (var stat in For(wizard)) {
            if (stat.Value == 0 || CustomGear.Effect(stat) is not var (name, effect)) {
                continue;
            }

            CharacterEffectHelper.AddStatisticEffectToStats(wizard.GameStats, name, effect);
            // Slot 0: not bound to a worn item, like the run speed effect.
            var shown = effect with { m_itemSlotID = 0, m_internalID = wizard.NextEffectId() };
            wizard.GameEffects.Add(shown);
            wizard.AddedCardEffects.Add(shown);
            applied.Effects.Add((name, effect, shown));
        }
    }

    /// <summary>Takes off what <see cref="Apply"/> put on.</summary>
    internal static void Undo(Wizard wizard) {
        if (!s_applied.TryGetValue(wizard, out var applied)) {
            return;
        }

        foreach (var (name, effect, shown) in applied.Effects) {
            CharacterEffectHelper.RemoveStatisticEffectFromStats(wizard.GameStats, name, effect);
            wizard.GameEffects.Remove(shown);
            if (!wizard.AddedCardEffects.Remove(shown)) {
                wizard.RemovedCardEffects.Add(shown);
            }
        }

        applied.Effects.Clear();
    }

    /// <summary>Forgets what was put on without taking it off, for when the stats were just rebuilt from scratch.</summary>
    internal static void Forget(Wizard wizard) {
        if (s_applied.TryGetValue(wizard, out var applied)) {
            applied.Effects.Clear();
        }
    }

    /// <summary>
    /// The notice that lists the wizard's Ahziael bonuses, when they have any and it was not shown for these same
    /// bonuses yet. Called when the wizard comes into a zone, so it shows once after entering the game and again
    /// only when the bonuses change.
    /// </summary>
    internal static EXTENDEDBASE_2_PROTOCOL.MSG_SERVERMESSAGE NoticeIfNew(Wizard wizard) {
        var stats = For(wizard);
        var text = stats.Count == 0 ? "" : "Ahziael bonus stats: " + Describe(stats) + ". Type .bonus to see them again.";
        var told = s_told.GetValue(wizard, _ => new StrongBox<string>(""));
        if (text == told.Value) {
            return null;
        }

        told.Value = text;

        return text.Length == 0 ? null : new EXTENDEDBASE_2_PROTOCOL.MSG_SERVERMESSAGE { Message = text, Modal = 0 };
    }

    // ------------------------------------------------------------------ words

    private static readonly string[] s_schools = ["Fire", "Ice", "Storm", "Myth", "Life", "Death", "Balance", "Shadow"];

    private static readonly (string Kind, string Words, bool Percent, bool HasSchool)[] s_kinds = [
        ("damage", "damage", true, true),
        ("flatdamage", "flat damage", false, true),
        ("resist", "resist", true, true),
        ("flatresist", "flat resist", false, true),
        ("accuracy", "accuracy", true, true),
        ("pierce", "pierce", true, true),
        ("critical", "critical", false, true),
        ("block", "block", false, true),
        ("pipconversion", "pip conversion", false, true),
        ("health", "max health", false, false),
        ("mana", "max mana", false, false),
        ("powerpip", "power pip chance", true, false),
        ("healing", "outgoing healing", true, false),
        ("incominghealing", "incoming healing", true, false),
        ("stunresist", "stun resist", true, false),
        ("shadowpip", "shadow pip rating", false, false),
        ("archmastery", "archmastery", false, false),
    ];

    /// <summary>The kinds `.bonus add` takes, for its help line.</summary>
    internal static string KindList => string.Join(", ", s_kinds.Select(k => k.Words));

    /// <summary>The kind as stored ("flatdamage"), from what was typed ("flat damage", "crit", "hp"...), or null.</summary>
    internal static string KindOf(string typed) {
        var t = (typed ?? "").Replace(" ", "").ToLowerInvariant();
        t = t switch {
            "crit" or "criticalhit" => "critical",
            "hp" or "hitpoints" or "maxhealth" => "health",
            "maxmana" => "mana",
            "resistance" or "reducedamage" => "resist",
            "flatresistance" or "flatreducedamage" => "flatresist",
            "armorpiercing" => "pierce",
            "outgoinghealing" => "healing",
            "inchealing" => "incominghealing",
            "stunresistance" => "stunresist",
            "shadowpiprating" => "shadowpip",
            "powerpipchance" => "powerpip",
            _ => t,
        };

        return s_kinds.Any(k => k.Kind == t) ? t : null;
    }

    /// <summary>The school as stored ("Fire"), or null when the word is no school. "all" is every school.</summary>
    internal static string SchoolOf(string typed) {
        if (string.Equals(typed, "all", StringComparison.OrdinalIgnoreCase)) {
            return "All";
        }

        return s_schools.FirstOrDefault(s => s.Equals(typed, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Whether the kind is one schools can split (damage, resist...), unlike health or mana.</summary>
    internal static bool HasSchool(string kind) => s_kinds.FirstOrDefault(k => k.Kind == kind).HasSchool;

    /// <summary>"+10% Fire damage, +500 max health".</summary>
    internal static string Describe(IEnumerable<CustomGear.Stat> stats)
        => string.Join(", ", stats.Select(Describe));

    internal static string Describe(CustomGear.Stat stat) {
        var kind = s_kinds.FirstOrDefault(k => k.Kind == stat.Kind);
        var number = stat.Value.ToString("0.##", CultureInfo.InvariantCulture);
        var sign = stat.Value > 0 ? "+" : "";
        var school = kind.HasSchool ? (stat.School == "All" ? "" : stat.School + " ") : "";

        return $"{sign}{number}{(kind.Percent ? "%" : "")} {school}{kind.Words ?? stat.Kind}";
    }

    // ------------------------------------------------------------------ changes from `.bonus`

    /// <summary>Puts a bonus on a wizard, or on everyone when wizard is null, replacing one of the same kind and school.</summary>
    internal static void Set(Wizard wizard, CustomGear.Stat stat) => Change(wizard, list => {
        list.RemoveAll(s => Same(s, stat));
        list.Add(stat);
    });

    /// <summary>Takes a bonus of this kind (and school, unless null) off; says how many went.</summary>
    internal static int Remove(Wizard wizard, string kind, string school) {
        var removed = 0;
        Change(wizard, list => removed = list.RemoveAll(s => s.Kind == kind && (school is null || s.School == school)));

        return removed;
    }

    /// <summary>Takes every bonus off a wizard or off everyone; says how many went.</summary>
    internal static int Clear(Wizard wizard) {
        var removed = 0;
        Change(wizard, list => {
            removed = list.Count;
            list.Clear();
        });

        return removed;
    }

    /// <summary>Everyone's bonuses.</summary>
    internal static List<CustomGear.Stat> Everyone() => [.. Current.Everyone];

    /// <summary>How many wizards have bonuses of their own.</summary>
    internal static int WizardCount() => Current.Wizards.Count(w => w.Value.Stats.Count > 0);

    private static string NameOf(Wizard wizard) {
        try {
            return wizard?.PlayerNameBehavior?.GetWizardName()?.Trim() ?? "";
        }
        catch (Exception) {
            return "";
        }
    }

    private static bool Same(CustomGear.Stat a, CustomGear.Stat b) => a.Kind == b.Kind && a.School == b.School;

    private static void Change(Wizard wizard, Action<List<CustomGear.Stat>> change) {
        lock (s_lock) {
            s_checked = DateTime.MinValue;
            var table = Current;
            var everyone = table.Everyone.ToList();
            var wizards = table.Wizards.ToDictionary(w => w.Key, w => w.Value with { Stats = [.. w.Value.Stats] });
            if (wizard is null) {
                change(everyone);
            }
            else {
                if (!wizards.TryGetValue(wizard.CharId, out var entry)) {
                    entry = new Entry("", "", []);
                }

                entry = entry with { Name = NameOf(wizard) };
                change(entry.Stats);
                if (entry.Stats.Count == 0) {
                    wizards.Remove(wizard.CharId);
                }
                else {
                    wizards[wizard.CharId] = entry;
                }
            }

            s_table = new Table(everyone, wizards);
            Write(s_table);
            s_fileTime = File.Exists(FilePath) ? File.GetLastWriteTimeUtc(FilePath) : DateTime.MinValue;
        }
    }

    // ------------------------------------------------------------------ the file

    private static Table Current {
        get {
            Reload();

            return s_table;
        }
    }

    private static void Reload() {
        lock (s_lock) {
            var now = DateTime.UtcNow;
            if (now - s_checked < TimeSpan.FromSeconds(2)) {
                return;
            }

            s_checked = now;
            try {
                var time = File.Exists(FilePath) ? File.GetLastWriteTimeUtc(FilePath) : DateTime.MinValue;
                if (time == s_fileTime) {
                    return;
                }

                s_fileTime = time;
                s_table = time == DateTime.MinValue ? new([], []) : Read(File.ReadAllText(FilePath));
                Logger.Information("Bonus stats: {0} for everyone and {1} wizards read from {2}.",
                    Logger.Args(s_table.Everyone.Count, s_table.Wizards.Count, FILE));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException) {
                // Half written or mistyped: read again on the next check, keeping the last good bonuses.
                s_fileTime = DateTime.MinValue;
                Logger.Warning("Bonus stats: {0} could not be read: {1}", Logger.Args(FILE, ex.Message));
            }
        }
    }

    internal static Table Read(string json) {
        var root = JsonNode.Parse(json, documentOptions: new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
        var wizards = new Dictionary<ulong, Entry>();
        if (root?["Wizards"] is JsonObject named) {
            foreach (var (id, node) in named) {
                if (ulong.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out var charId) && node is JsonObject entry) {
                    wizards[charId] = new Entry((string) entry["Name"] ?? "", (string) entry["Account"] ?? "", Stats(entry["Stats"] as JsonArray));
                }
            }
        }

        return new Table(Stats(root?["Everyone"] as JsonArray), wizards);
    }

    private static List<CustomGear.Stat> Stats(JsonArray array) {
        var list = new List<CustomGear.Stat>();
        foreach (var node in (array ?? []).OfType<JsonObject>()) {
            var kind = KindOf((string) node["Kind"]);
            if (kind is null) {
                Logger.Warning("Bonus stats: kind {0} is not known; left out.", Logger.Args((string) node["Kind"]));
                continue;
            }

            var school = HasSchool(kind) ? SchoolOf((string) node["School"] ?? "All") ?? "All" : "All";
            var value = (float?) (double?) node["Value"] ?? 0;
            list.Add(new CustomGear.Stat(kind, school, value));
        }

        return list;
    }

    private static void Write(Table table) {
        static JsonArray Array(List<CustomGear.Stat> stats) => [
            .. stats.Select(s => (JsonNode) new JsonObject { ["Kind"] = s.Kind, ["School"] = s.School, ["Value"] = s.Value }),
        ];

        var named = new JsonObject();
        foreach (var (id, entry) in table.Wizards.OrderBy(w => w.Value.Name, StringComparer.OrdinalIgnoreCase)) {
            named[id.ToString(CultureInfo.InvariantCulture)] = new JsonObject {
                ["Name"] = entry.Name, ["Account"] = entry.Account, ["Stats"] = Array(entry.Stats),
            };
        }

        var root = new JsonObject { ["Everyone"] = Array(table.Everyone), ["Wizards"] = named };
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        var temp = FilePath + ".tmp";
        File.WriteAllText(temp, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        File.Move(temp, FilePath, overwrite: true);
    }

}
