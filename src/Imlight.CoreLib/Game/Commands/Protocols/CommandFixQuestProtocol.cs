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
using System.Linq;
using Akka.Actor;
using Imlight.CoreLib.Shared.Packets;

namespace Imlight.CoreLib.Game.Commands.Protocols;

/// <summary>
/// `.fixquest`: Fix my quest (Game/Services/QuestService.FixQuest). `.fixquest` checks every quest you have and
/// `.fixquest &lt;code&gt;` one of them: each says what keeps it from going on and the safe repair, and nothing changes.
/// `.fixquest &lt;code&gt; yes` runs that repair, and `.fixquest &lt;code&gt; over` starts the quest again from its first
/// step (no reward is given twice). Anyone can use it, for their own quests only.
/// </summary>
internal class CommandFixQuestProtocol : CommandProtocol {

    internal override string Group { get; set; } = "";

    [Command("fixquest")]
    [Alias("fixmyquest")]
    private void FixQuestCommand([Remainder] string argument = "") {
        var words = (argument ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var code = words.FirstOrDefault() ?? "";
        var what = words.Length > 1 ? words[1].ToLowerInvariant() : "";
        Context.SessionActor.Tell(new CHARACTER_103_PROTOCOL.MSG_QUESTCOMMAND {
            Action = what switch {
                "yes" or "fix" or "go" => "fixgo",
                "over" or "again" or "restart" => "fixover",
                _ => "fixcheck",
            },
            QuestName = code,
        });
    }

}
