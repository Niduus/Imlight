/*
 * Imlight
 * Copyright (C) 2025 Revive101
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
 */
using System;
using System.IO;
using Imlight.Common;

namespace Imlight.CoreLib.Game.BotShared;

/// <summary>
/// Casual bots: on a server set up without the full bots, only the street Bot Players ([BotPlayers]) and Ultimus
/// ([Ultimus]) play, each still behind its own switch in Imlight.ini. Every other bot stays off, and Ultimus keeps what he
/// already knows but learns nothing new: no lessons, no deck mix changes, no kept answers and no scored fixes.
/// Turn them off with [CasualBots] Enabled = false.
/// </summary>
internal static class BotCasual {

    private const string STATE_FILE = "casual-bots.txt";
    private static readonly object s_lock = new();
    private static bool? s_on;

    /// <summary>True when only the casual bots play on this server. Checked once, then remembered.</summary>
    internal static bool On {
        get {
            lock (s_lock) {
                if (s_on is { } known) {
                    return known;
                }

                bool on;
                string why;
                try {
                    var casualServer = !File.Exists(BotHive.FilePath);
                    var wanted = ConfigurationManager.GetValue("CasualBots.Enabled", true);
                    on = casualServer && wanted;
                    why = !casualServer ? "this server is set up for the full bots"
                        : wanted ? "casual bots: street bots and Ultimus may play, each by its own switch, and nothing new is learned"
                        : "[CasualBots] Enabled is off, so no bot plays";
                }
                catch (Exception e) {
                    on = false;
                    why = "the casual bots check failed (" + e.Message + "), so they stay off";
                }

                s_on = on;
                Note(why);

                return on;
            }
        }
    }

    /// <summary>False while the casual bots play: what a bot does is not kept as a lesson for later.</summary>
    internal static bool Learns => !On;

    private static void Note(string why) {
        try {
            var folder = Path.GetFullPath(BotMistakes.FOLDER);
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, STATE_FILE), $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {why}{Environment.NewLine}");
        }
        catch (Exception) {
            // Only the note is lost.
        }
    }

}
