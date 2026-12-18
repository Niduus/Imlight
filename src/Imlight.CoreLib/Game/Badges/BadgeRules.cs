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
 *
 * ========================================================================
 * BADGE RULES
 * ========================================================================
 *
 * PURPOSE:
 * Decides which badges the server earns by checking their own rules (the badge's requirement list), on top of the
 * few the game files mark "auto add".
 *
 * NOTE:
 * In the game files only the "no title" badge is marked auto add, yet about 900 badges carry rules: the school rank
 * badges (Thaumaturge and the others: that school and level 2, so right after the first quest), finishing a street or
 * a world, learning every spell of a school, and so on. The real game checks those rules itself; before this, the
 * server only checked the marked one, so those badges came only from a quest that hands them out.
 *
 * A badge is checked only when every rule in it is one the server can judge for real and that holds for good once
 * true. Rules about where the wizard is standing, the quest step they are on, events and battle tasks are left out,
 * because on their own they would hand the badge out too early. A badge with no rules, a rule that could not be read,
 * or a kill counter (it is earned by its count) is never checked this way.
 */

using System;
using System.Collections.Generic;
using Imcodec.ObjectProperty.TypeCache;
using Imlight.CoreLib.WizardData.Models.World;
using Type = System.Type;

namespace Imlight.CoreLib.Game.Badges;

internal static class BadgeRules {

    // Rules the server answers from the wizard's saved state, which stay true once met.
    private static readonly HashSet<Type> s_checkable = [
        typeof(ReqHasEntry),
        typeof(ReqEntryValue),
        typeof(ReqHasBadge),
        typeof(ReqSchoolOfFocus),
        typeof(ReqIsSchool),
        typeof(ReqMagicLevel),
        typeof(ReqHasSpell),
        typeof(ReqHasSecondarySchool),
    ];

    /// <summary>True when the server should earn this badge by checking its rules.</summary>
    internal static bool IsChecked(BadgeDefinition definition) {
        if (definition is null || definition.Retired || definition.Requirements is null) {
            return false;
        }

        // The game's own "auto add" mark is kept as it was.
        if (definition.AutoAdd) {
            return true;
        }

        // A counted badge (defeat 50 Undead...) is earned by its count.
        if (definition.Max > 0) {
            return false;
        }

        return HasOnlyCheckableRules(definition.Requirements);
    }

    private static bool HasOnlyCheckableRules(RequirementList list) {
        if (list?.m_requirements is not { Count: > 0 } items) {
            return false;
        }

        foreach (var item in items) {
            var known = item switch {
                null => false,
                RequirementList nested => HasOnlyCheckableRules(nested),
                _ => s_checkable.Contains(item.GetType()),
            };

            if (!known) {
                return false;
            }
        }

        return true;
    }

}
