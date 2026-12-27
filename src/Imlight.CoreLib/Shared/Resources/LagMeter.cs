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
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using Imlight.CoreLib.WizardData.Models.Player;

namespace Imlight.CoreLib.Shared.Resources;

/// <summary>
/// The lag meter: which place, and which wizard's quests, keep the server busy. Every message a place (its zone, its
/// objects, people and monsters) handles is timed, and so is every look an object takes at a wizard's quests. Every 10
/// seconds the totals go to lag-meter.json next to the server, for Ahziael's Server > Overview "Lag meter" card, and start
/// again from zero. Timing a message costs far less than the message itself.
/// </summary>
internal static class LagMeter {

    private const string FILE = "lag-meter.json";
    private static readonly TimeSpan s_every = TimeSpan.FromSeconds(10);
    private const int PLACES_SHOWN = 12;
    private const int KINDS_SHOWN = 4;
    private const int WIZARDS_SHOWN = 8;
    private const int QUESTS_SHOWN = 6;

    private sealed class PlaceTotals {
        public long Ticks;
        public long Messages;
        public readonly ConcurrentDictionary<string, long> TicksByKind = new(StringComparer.Ordinal);
    }

    private sealed class WizardTotals {
        public long Ticks;
        public long Looks;
        public Wizard Wizard;
        public string Place;
    }

    private static ConcurrentDictionary<string, PlaceTotals> s_places = new(StringComparer.OrdinalIgnoreCase);
    private static ConcurrentDictionary<ulong, WizardTotals> s_wizards = new();
    private static Timer s_timer;
    private static long s_since = Stopwatch.GetTimestamp();

    /// <summary>Starts writing the meter. Calling it again does nothing.</summary>
    internal static void Start() {
        var timer = new Timer(_ => Write());
        if (Interlocked.CompareExchange(ref s_timer, timer, null) is not null) {
            timer.Dispose();

            return;
        }

        // A meter left from the last run is old.
        try {
            File.Delete(FILE);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
        }

        timer.Change(s_every, s_every);
    }

    /// <summary>A place handled a message; <paramref name="ticks"/> is how long it took (Stopwatch ticks).</summary>
    internal static void Note(string place, object message, long ticks) {
        if (string.IsNullOrEmpty(place) || ticks <= 0) {
            return;
        }

        var totals = s_places.GetOrAdd(place, _ => new PlaceTotals());
        Interlocked.Add(ref totals.Ticks, ticks);
        Interlocked.Increment(ref totals.Messages);
        totals.TicksByKind.AddOrUpdate(KindOf(message), ticks, (_, had) => had + ticks);
    }

    /// <summary>An object of <paramref name="place"/> looked at <paramref name="wizard"/>'s quests; it took <paramref name="ticks"/>.</summary>
    internal static void NoteQuestLook(Wizard wizard, string place, long ticks) {
        if (wizard is null || wizard.CharId == 0 || ticks <= 0) {
            return;
        }

        var totals = s_wizards.GetOrAdd(wizard.CharId, _ => new WizardTotals());
        Interlocked.Add(ref totals.Ticks, ticks);
        Interlocked.Increment(ref totals.Looks);
        totals.Wizard = wizard;
        totals.Place = place;
    }

    // "MSG_PLAYERMOVE", "CombatDuelComponent work" and so on: what kind of work it was.
    private static string KindOf(object message) {
        var name = message?.GetType().Name ?? "?";
        return name.StartsWith("MSG_", StringComparison.Ordinal) ? name[4..] : name;
    }

    private static double Ms(long ticks) => ticks * 1000.0 / Stopwatch.Frequency;

    private static void Write() {
        try {
            var now = Stopwatch.GetTimestamp();
            var seconds = Math.Max(0.001, (now - Interlocked.Exchange(ref s_since, now)) / (double) Stopwatch.Frequency);
            var places = Interlocked.Exchange(ref s_places, new ConcurrentDictionary<string, PlaceTotals>(StringComparer.OrdinalIgnoreCase));
            var wizards = Interlocked.Exchange(ref s_wizards, new ConcurrentDictionary<ulong, WizardTotals>());

            var report = new {
                At = DateTime.UtcNow.ToString("o"),
                Seconds = Math.Round(seconds, 1),
                // Milliseconds of work per second: 1000 would be one whole processor core kept busy by that place.
                Places = places
                    .Select(p => (Zone: p.Key, Totals: p.Value))
                    .OrderByDescending(p => p.Totals.Ticks)
                    .Take(PLACES_SHOWN)
                    .Select(p => new {
                        p.Zone,
                        MsPerSecond = Math.Round(Ms(p.Totals.Ticks) / seconds, 1),
                        MessagesPerSecond = Math.Round(p.Totals.Messages / seconds, 1),
                        Busiest = p.Totals.TicksByKind.OrderByDescending(k => k.Value).Take(KINDS_SHOWN)
                            .Select(k => new { Kind = k.Key, MsPerSecond = Math.Round(Ms(k.Value) / seconds, 1) }).ToList(),
                    })
                    .ToList(),
                Wizards = wizards.Values
                    .Where(w => w.Wizard is not null)
                    .OrderByDescending(w => w.Ticks)
                    .Take(WIZARDS_SHOWN)
                    .Select(w => new {
                        Wizard = NameOf(w.Wizard),
                        Zone = w.Place ?? "",
                        QuestMsPerSecond = Math.Round(Ms(w.Ticks) / seconds, 1),
                        LooksPerSecond = Math.Round(w.Looks / seconds, 1),
                        Quests = QuestsOf(w.Wizard),
                    })
                    .ToList(),
            };

            var json = JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true });
            var temp = FILE + ".tmp";
            File.WriteAllText(temp, json);
            File.Move(temp, FILE, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException) {
            // A busy disk: the next round writes it.
        }
    }

    private static string NameOf(Wizard wizard) {
        try {
            return wizard.PlayerNameBehavior?.GetWizardName() ?? "";
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or NullReferenceException) {
            return "";
        }
    }

    // The quests the wizard is on now (their codes), read while the game may be changing them.
    private static List<string> QuestsOf(Wizard wizard) {
        try {
            return [.. (wizard.QuestBehavior?.CurrentQuestInstances ?? []).ToList()
                .Where(q => q is not null && !string.IsNullOrEmpty(q.QuestName))
                .Select(q => q.QuestName).Take(QUESTS_SHOWN)];
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or NullReferenceException) {
            return [];
        }
    }

}
