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
using System.Globalization;
using System.Linq;
using Akka.Actor;
using Imlight.CoreLib.Auth;
using Imlight.CoreLib.Game.Effects;
using Imlight.CoreLib.Game.Equipment;
using Imlight.CoreLib.WizardData.Models.Player;

namespace Imlight.CoreLib.Game.Commands.Protocols;

/// <summary>
/// `.bonus`: lists the Ahziael bonus stats your wizard gets (Game/Effects/BonusStats.cs). Quality assurance and higher
/// can also change them for themselves or for everyone: `.bonus add 10 damage fire`, `.bonus add -200 health everyone`,
/// `.bonus remove damage fire`, `.bonus clear`. Other wizards' bonuses are set on Ahziael's Bonus Stats page.
/// </summary>
internal class CommandBonusProtocol : CommandProtocol {

    internal override string Group { get; set; } = "";

    [Command("bonus")]
    [Alias("bonusstats")]
    private void BonusCommand([Remainder] string text = "") {
        var wizard = Context.Character;
        var words = (text ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
        if (words.Count == 0) {
            var mine = BonusStats.For(wizard);
            InformSenderClient(mine.Count == 0
                ? "Your wizard has no Ahziael bonus stats."
                : $"Your Ahziael bonus stats: {BonusStats.Describe(mine)}.");

            return;
        }

        var action = words[0].ToLowerInvariant();
        if (action is not ("add" or "set" or "remove" or "take" or "clear")) {
            InformSenderClient(Usage);

            return;
        }

        if (!AuthorityRequester.RequestAuthority(AuthLevel.QualityAssurance, Context.Account, "Command bonus")) {
            InformSenderClient("Only quality assurance or higher can change bonus stats.");

            return;
        }

        words.RemoveAt(0);
        var everyone = words.Count > 0 && words[^1].Equals("everyone", StringComparison.OrdinalIgnoreCase);
        if (everyone) {
            words.RemoveAt(words.Count - 1);
        }

        var target = everyone ? null : wizard;
        var who = everyone ? "everyone" : "you";
        switch (action) {
            case "clear": {
                var count = BonusStats.Clear(target);
                Done($"Took {count} bonus stat{(count == 1 ? "" : "s")} off {who}.");

                return;
            }
            case "remove" or "take": {
                var school = words.Count > 1 ? BonusStats.SchoolOf(words[^1]) : null;
                var kind = BonusStats.KindOf(string.Join("", school is null ? words : words.Take(words.Count - 1)));
                if (kind is null) {
                    InformSenderClient($"That stat is not known. Stats: {BonusStats.KindList}.");

                    return;
                }

                var count = BonusStats.Remove(target, kind, BonusStats.HasSchool(kind) ? school : null);
                Done(count == 0 ? $"There was no such bonus on {who}." : $"Took {count} bonus stat{(count == 1 ? "" : "s")} off {who}.");

                return;
            }
            default: {
                if (words.Count < 2 || !float.TryParse(words[0].TrimEnd('%'), NumberStyles.Float, CultureInfo.InvariantCulture, out var value)) {
                    InformSenderClient(Usage);

                    return;
                }

                words.RemoveAt(0);
                var school = words.Count > 1 ? BonusStats.SchoolOf(words[^1]) : null;
                var kind = BonusStats.KindOf(string.Join("", school is null ? words : words.Take(words.Count - 1)));
                if (kind is null) {
                    InformSenderClient($"That stat is not known. Stats: {BonusStats.KindList}.");

                    return;
                }

                var stat = new CustomGear.Stat(kind, BonusStats.HasSchool(kind) ? school ?? "All" : "All", value);
                BonusStats.Set(target, stat);
                Done($"Gave {who} {BonusStats.Describe(stat)}.");

                return;
            }
        }

        void Done(string answer) {
            // Your own stats change at once; everyone else's when they next change zones.
            EquipmentExtras.Refresh(wizard);
            foreach (var message in EquipmentExtras.TakeCardEffectMessages(wizard)) {
                Context.SessionActor.Tell(message);
            }

            InformSenderClient(answer + (everyone ? " Other players get it when they next change zones." : " Health and mana show after a zone change."));
        }
    }

    private const string Usage = ".bonus lists your bonus stats. To change them: .bonus add <number> <stat> [school] [everyone], "
                                 + ".bonus remove <stat> [school] [everyone], or .bonus clear [everyone]. A number below 0 lowers the stat.";

}
