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
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Imlight.Setup;

/// <summary>
/// What an AI may read about Ahziael, for the AI Guide box and the AI connector's help tools alike: how it all fits
/// together, every page and tab, the chat commands, the guides, what each server setting does and the latest changes. All
/// of it comes from the app, so it follows the version installed. The privacy lock is here too: a setting whose name or
/// value could be private (addresses, passwords, keys, accounts, folders and files, web links) shows as "(private)", and
/// everything passes <see cref="AppLogs.Scrub"/>, which blanks this PC's user folder, addresses and key-shaped text.
/// </summary>
internal sealed partial class ManagerWindow {

    // Setting names that can hold something private.
    private static readonly Regex s_privateName = new(
        "pass|secret|token|key|cert|address|addr|host|\\bip|ip$|url|uri|link|path|folder|dir|file|database|connection|email|mail|user|account|login|owner|webhook|discord|domain|name$|motd",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    // Values that look private whatever the setting is called: paths, web links, addresses, e-mail, long text.
    private static readonly Regex s_privateValue = new(
        @"[\\/]|://|@|\b\d{1,3}(\.\d{1,3}){3}\b|[A-Za-z]:|\.(com|net|org|io|gg|dev|app)\b|\b(sk|pk|rk|gsk|ghp)[-_]|[A-Za-z0-9_\-]{24,}",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>A setting the AI may read the name and help of, but never the value of, and never change.</summary>
    internal static bool AiPrivateSetting(string section, string key)
        => s_privateName.IsMatch(key) || s_privateName.IsMatch(section) && section.Contains("Database", StringComparison.OrdinalIgnoreCase);

    /// <summary>A setting's value as the AI may see it: plain switches, numbers and short words; anything else is "(private)".</summary>
    internal static string AiSafeValue(string section, string key, string value) {
        if (value.Length == 0) {
            return "(empty)";
        }

        if (AiPrivateSetting(section, key) || s_privateValue.IsMatch(value) || value.Length > 48) {
            return "(private)";
        }

        return AppLogs.Scrub(value);
    }

    /// <summary>How Ahziael, the server and the game fit together, in plain words.</summary>
    internal static string AiGuideOverview() => $"""
        {Edition.NAME} is a Windows app created by Niduus. It runs a personal Wizard101 server called Imlight on the player's own PC, lets them play on it,
        change it and make their own content, and draws an overlay over the real game.

        How it all fits together:
        - Wizard101 (the game) runs on this PC as normal. It is never modified: {Edition.NAME} never changes the game's files or reads its memory.
        - The Imlight server also runs on this PC. It does all the game's thinking: logins, characters, battles, spells, quests, drops, shops, pets,
          houses, creatures and the extra features and cheats. Start and stop it on Home or the Server page.
        - {Edition.NAME} is the window around it all: it starts the server, opens the game pointed at it, shows the server's settings with what each does,
          and has pages for looking things up, making customs and cheats, and reading logs.
        - Settings live in a file called Imlight.ini; {Edition.NAME} shows each one on the Settings tab. Saved settings are used by the running server
          straight away, with no restart (the few that need one say so).
        - Chat commands are typed in the game's chat box and start with a dot. Most need a permission level on the account, set on the Accounts tab.
        - Customs (custom mobs, bosses, areas, drop tables) are kept in the server's own folders and never change the game's own creatures. The Guides
          tab has step-by-step guides for making them.
        - The overlay (Play > Overlay) draws texts, boxes, buttons, a minimap and a Quest Tracker over the game, designed without code.
        - The AI connector (Server > Ahziael > AI connector) lets AI apps that support MCP see Ahziael and help, and the AI Guide page answers questions
          inside {Edition.NAME}.
        - {Edition.NAME} updates itself from the update panel at the top of the window; What's New lists every version's changes.
        """;

    /// <summary>Every page and tab with what it is for.</summary>
    internal string AiPagesText() {
        var text = new StringBuilder();
        text.AppendLine("Pages and tabs:");
        text.AppendLine("Home: Start here. Play, start or stop the server, see who is online, and search everything.");
        text.AppendLine("What's New: Every version's changes.");
        text.AppendLine($"{AI_GUIDE}: Ask the AI Guide about {Edition.NAME} in plain words.");
        foreach (var group in s_groups) {
            text.AppendLine($"{group.Name} page: {group.About} Tabs:");
            foreach (var name in group.Tabs) {
                text.AppendLine(s_tabs.TryGetValue(name, out var tab) ? $"- {name}: {tab.Line}" : $"- {name}");
            }
        }

        return text.ToString().TrimEnd();
    }

    internal static IEnumerable<string> AiCommandLines()
        => Lookup.COMMANDS.Select(c => AppLogs.Scrub($"{c.Name}: {c.Typed}. {c.Help} Who: {c.Detail}."));

    internal IEnumerable<string> AiSettingLines() {
        if (!_manager.IsInstalled) {
            yield break;
        }

        List<(string Section, List<Setting> Settings)> sections;
        try {
            sections = _manager.ReadSettings();
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException) {
            yield break;
        }

        foreach (var (section, settings) in sections) {
            foreach (var s in settings) {
                yield return AppLogs.Scrub($"[{section}] {s.Key} = {AiSafeValue(section, s.Key, s.Value)}" + (s.Help.Length > 0 ? $": {s.Help}" : ""));
            }
        }
    }

    internal IEnumerable<string> AiChangeLines(int versions) {
        var notes = _notes.Count > 0 ? _notes : BuiltInNotes();
        foreach (var version in notes.OrderByDescending(n => n.Version).Take(versions)) {
            foreach (var change in version.Changes) {
                yield return AppLogs.Scrub($"{version.Version}: {change}");
            }
        }
    }

    internal static string AiGuidesText() => AppLogs.Scrub(GuidesMarkdown());

    /// <summary>The help lines with all these words, from every part, labelled by where they come from.</summary>
    internal string AiSearchHelp(string search, int limit) {
        var words = SearchText.Words(search);
        if (words.Length == 0) {
            return "Give some words to look for.";
        }

        var parts = new List<(string From, IEnumerable<string> Lines)> {
            ("Page", AiPagesText().Split('\n')),
            ("Command", AiCommandLines()),
            ("Guide", AiGuidesText().Split("\n\n").Select(p => p.Replace('\n', ' ').Trim())),
            ("Setting", AiSettingLines()),
            ("Change", AiChangeLines(80)),
        };
        var found = new List<string>();
        foreach (var (from, lines) in parts) {
            foreach (var line in lines) {
                if (line.Length > 0 && words.All(SearchText.Normalize(line).Contains)) {
                    found.Add($"{from}: {(line.Length > 700 ? line[..700] + "…" : line)}");
                }
            }
        }

        return found.Count == 0
            ? "Nothing in Ahziael's help has all those words. Try fewer or other words."
            : string.Join("\n", found.Take(limit)) + (found.Count > limit ? $"\n…and {found.Count - limit} more." : "");
    }
}
