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
 * SPELLBOOK REQUIREMENTS
 * ========================================================================
 *
 * PURPOSE:
 * ReqHasSpell (the wizard has learned the spell of that name) and ReqHasSecondarySchool (the wizard's second school,
 * picked at a trainer, is that school). Badges use them: "Master of Ice" asks for every Ice spell up to level 50, the
 * weaving badges ask for the second school. Before these handlers both always answered no.
 */

using System;
using Imcodec.ObjectProperty.TypeCache;
using Imlight.CoreLib.Game.World;

namespace Imlight.CoreLib.Game.Requirements.Handlers;

internal sealed class ReqHasSpellHandler : BaseRequirementHandler<ReqHasSpell> {

    public override bool Evaluate(IRequirementContext context) {
        var wizard = context.GetWizard();
        var name = (string) Requirement?.m_spellName;
        if (wizard is null || string.IsNullOrEmpty(name)) {
            return false;
        }

        return VanillaTrainers.KnownNames(wizard).Contains(name);
    }

}

internal sealed class ReqHasSecondarySchoolHandler : BaseRequirementHandler<ReqHasSecondarySchool> {

    public override bool Evaluate(IRequirementContext context) {
        var wizard = context.GetWizard();
        var school = (string) Requirement?.m_secondarySchool;
        if (wizard is null || string.IsNullOrEmpty(school)) {
            return false;
        }

        return string.Equals(VanillaTrainers.SecondarySchoolOf(wizard), school, StringComparison.OrdinalIgnoreCase);
    }

}
