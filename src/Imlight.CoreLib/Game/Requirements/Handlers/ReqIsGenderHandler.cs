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
using Imcodec.ObjectProperty.TypeCache;

namespace Imlight.CoreLib.Game.Requirements.Handlers;

/// <summary>
/// ReqIsGender (m_playerGender): the wizard is the named gender. With no handler the requirement always failed, so the
/// dorm's two exit doors (one for girls, one for boys) let nobody out. The look's gender is read first, because the Magic
/// Mirror's .mirror girl/boy changes only the look; the name's gender is the fallback.
/// </summary>
internal sealed class ReqIsGenderHandler : BaseRequirementHandler<ReqIsGender> {

    public override bool Evaluate(IRequirementContext context) {
        var wizard = context.GetWizard();
        string required = Requirement is null ? null : (string) Requirement.m_playerGender;
        if (wizard is null || string.IsNullOrEmpty(required)) {
            return false;
        }

        var gender = wizard.WizardAvatar?.m_eGender ?? wizard.PlayerNameBehavior?.Gender;
        if (gender is null) {
            return false;
        }

        // The game may write "Male" or "eGender::Male"; only the last part counts.
        var name = required[(required.LastIndexOfAny([':', '.']) + 1)..];

        return string.Equals(gender.Value.ToString(), name, StringComparison.OrdinalIgnoreCase);
    }

}
