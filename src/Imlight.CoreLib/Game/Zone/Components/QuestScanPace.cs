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
using Imcodec.ObjectProperty.TypeCache;

namespace Imlight.CoreLib.Game.Zone.Components;

/// <summary>
/// How often the zone's objects look at a moving wizard's quests: whether a hidden quest item or NPC should come out for
/// them, and which quest mark an NPC shows. Every object of the zone did that for every wizard every one or two seconds,
/// however far away the wizard was, so a wizard on a quest that hides or shows things (a fetch quest's items, a talk
/// step's NPC copies) kept the whole zone busy and everyone in it saw battles and monsters lag.
///
/// Now an object near the wizard looks as often as before. An object far from the wizard looks only now and then, and
/// once the wizard comes near it looks again within the usual time, so far items still come out as the wizard gets close.
/// When the wizard's quests change (a step starts or ends, a quest is taken), every object looks again on the wizard's
/// next move, near or far, so nothing waits for the slow pace.
/// </summary>
internal static class QuestScanPace {

    /// <summary>How near (on the ground) a wizard must be for an object to look at their quests at the usual pace.</summary>
    internal const float NEAR_DISTANCE = 5000f;

    /// <summary>How often an object far from the wizard looks at their quests.</summary>
    internal static readonly TimeSpan FarEvery = TimeSpan.FromSeconds(20);

    // When each wizard's quests last changed (QuestService), by character id: one small entry per wizard who played.
    private static readonly ConcurrentDictionary<ulong, DateTime> s_questsMovedAt = new();

    /// <summary>The wizard's quests changed: every object looks at them again on the wizard's next move.</summary>
    internal static void QuestsMoved(ulong charId) {
        if (charId != 0) {
            s_questsMovedAt[charId] = DateTime.UtcNow;
        }
    }

    /// <summary>The time since <paramref name="start"/> (Stopwatch.GetTimestamp) goes on the lag meter as a quest look.</summary>
    internal static void Took(Imlight.CoreLib.WizardData.Models.Player.Wizard wizard, string place, long start)
        => Imlight.CoreLib.Shared.Resources.LagMeter.NoteQuestLook(wizard, place, System.Diagnostics.Stopwatch.GetTimestamp() - start);

    /// <summary>Whether the object stands near the wizard (on the ground, height left out).</summary>
    internal static bool IsNear(CoreObject player, CoreObject self) {
        if (player is null || self is null) {
            return true;
        }

        var delta = player.m_location - self.m_location;
        return (delta.X * delta.X) + (delta.Y * delta.Y) <= NEAR_DISTANCE * NEAR_DISTANCE;
    }

    /// <summary>
    /// Whether an object that last looked at this wizard's quests at <paramref name="last"/> should look again now:
    /// after <paramref name="nearEvery"/> when it is near, after <see cref="FarEvery"/> when it is far, and at once when
    /// the wizard's quests changed since.
    /// </summary>
    internal static bool IsDue(DateTime last, DateTime now, bool near, TimeSpan nearEvery, ulong charId) {
        if (charId != 0 && s_questsMovedAt.TryGetValue(charId, out var moved) && moved >= last) {
            return true;
        }

        return now - last >= (near ? nearEvery : FarEvery);
    }

}
