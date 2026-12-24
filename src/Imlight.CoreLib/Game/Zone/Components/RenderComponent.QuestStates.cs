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

using System.Collections.Generic;
using Akka.Actor;
using Imcodec.Cryptography;
using Imcodec.IO;
using Imcodec.MessageLayer.Generated;
using Imcodec.Types;
using Imlight.Common;
using Imlight.CoreLib.Shared.Networking;
using Imlight.CoreLib.Shared.Packets;

namespace Imlight.CoreLib.Game.Zone.Components;

/// <summary>
/// Objects whose look follows each wizard's own quests (spiraldb-extra/ZoneObjects "StateOnQuest"). Olde Town's three
/// street gates (Triton Avenue, Firecat Alley, Cyclops Lane) came with a game update; the game files give them only a
/// closed and an open look and nothing that says when to open them, as the live server keeps that itself. So they stood
/// half raised (Triton, Firecat: no start look at all) or shut for everyone, for good (issue #1779). Each wizard is now
/// sent the look that fits their own quests when the object reaches them, and a wizard who finishes the quest while
/// there sees it play its way open (the state set's in-between state first, then the end state).
/// </summary>
internal sealed partial class RenderComponent {

    // The look each player was last sent by a StateOnQuest rule.
    private readonly Dictionary<IActorRef, string> _questStateSent = [];

    private const string QUEST_STATE_TIMER = "QuestStatePass";

    private sealed record QuestStatePassDone(IActorRef Player, string State);

    private void SendQuestStateTo(IActorRef player, bool animate) {
        try {
            if (player is null || Entity.Info is null || Entity.ActiveGameObject is null) {
                return;
            }

            var zonePath = Entity.Zone?.ZonePath;
            var tag = (string) Entity.Info.m_zoneTag;
            var rule = Core.ZoneObjects.StateOnQuestFor(zonePath, tag);
            if (rule is null) {
                return;
            }

            var wizard = _lastSeen.GetValueOrDefault(player).Wizard;
            if (wizard is null) {
                return;
            }

            var state = Core.ZoneObjects.StateOnQuestFor(rule, wizard, player, Entity.ZoneRef);
            if (string.IsNullOrEmpty(state)) {
                return;
            }

            var had = _questStateSent.GetValueOrDefault(player);
            _questStateSent[player] = state;
            if (animate && string.Equals(had, state, System.StringComparison.OrdinalIgnoreCase)) {
                return;
            }

            // Changed while the wizard is here: the object plays its way there (the gate's Open on the way to IdleOpen).
            if (animate && !string.IsNullOrEmpty(had)
                && Imlight.CoreLib.Game.States.StateTransitions.TryFind(zonePath, tag, had, state, out var passState, out var wait)) {
                Logger.Information("Object {0} in {1}: plays {2} on its way to {3} for {4}, their quests call for it.",
                    Logger.Args(tag, zonePath, passState, state, wizard.CharId));
                Tell(player, passState);
                Timers.StartSingleTimer($"{QUEST_STATE_TIMER}{player.Path}", new QuestStatePassDone(player, state), wait);

                return;
            }

            Timers.Cancel($"{QUEST_STATE_TIMER}{player.Path}");
            Logger.Debug("Object {0} in {1}: sent as {2} to {3}, by their quests.", Logger.Args(tag, zonePath, state, wizard.CharId));
            Tell(player, state);
        }
        catch (System.Exception ex) {
            Logger.Warning("Object {0}: could not send its quest look: {1}", Logger.Args(Entity.Info?.m_zoneTag, ex.Message));
        }
    }

    [MessageHandler(typeof(QuestStatePassDone))]
    private void ReceiveQuestStatePassDone(QuestStatePassDone message) {
        if (message.Player is null || !_sentTo.Contains(message.Player)
            || !string.Equals(_questStateSent.GetValueOrDefault(message.Player), message.State, System.StringComparison.OrdinalIgnoreCase)) {
            return;
        }

        Tell(message.Player, message.State);
    }

    private void ForgetQuestState(IActorRef player) {
        if (player is not null && _questStateSent.Remove(player)) {
            Timers.Cancel($"{QUEST_STATE_TIMER}{player.Path}");
        }
    }

    private void Tell(IActorRef player, string state)
        => player.Tell(new GAME_5_PROTOCOL.MSG_ENTERSTATE {
            GameObjectID = Entity.ActiveGameObject.m_globalID,
            State = StringHash.Compute(state),
            Data = new ByteString(),
        });
}
