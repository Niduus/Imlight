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

using System.Globalization;
using Imlight.CoreLib.Shared.Resources;

namespace Imlight.Setup;

/// <summary>
/// Applies Ahziael's process memory policy before the UI starts. Keep this type free of Avalonia controls:
/// touching ManagerWindow (a Window subclass) before platform setup can bind the dispatcher too early.
/// </summary>
internal static class ManagerMemoryPolicy {
    internal const string SECTION = "Memory";
    internal const long SMALLEST_LIMIT_MB = 512;

    /// <summary>Puts Ahziael's own memory limit on when the window opens (Program).</summary>
    internal static void ApplyOnStartup(string installFolder) {
        try {
            var config = InstalledCommands.ConfigFile(installFolder);
            if (long.TryParse(IniFile.Get(config, SECTION, "AhziaelLimitMB"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var mb)) {
                MemoryLimit.Apply(mb, SMALLEST_LIMIT_MB, withChildren: false);
            }
        }
        catch {
            // No settings yet (a first install): no limit.
        }
    }

}
