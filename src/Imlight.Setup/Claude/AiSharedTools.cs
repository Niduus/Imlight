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

#if !HELLHOUND
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading.Tasks;

namespace Imlight.Setup;

/// <summary>
/// The AI connector's tools that work in both copies (Ahziael's window and the overlay on its own): the game windows and
/// pictures of them, the overlay's notes, rings and pieces, the game's own log for listening, and the game's mouse and
/// keys. Also the gate every tool call passes first: changes need their switch, the game's mouse and keys need theirs and
/// the own-server check, and the tools that need Ahziael's window say so in the overlay on its own. Runs on the UI thread.
/// </summary>
internal static class AiSharedTools {

    // The size of each game window's last picture, so a spot read from it lands in the right place.
    private static readonly Dictionary<long, (int PictureWidth, int InsideWidth)> s_lastPicture = [];

    // Where the last listen ended, by source: the last line seen.
    private static readonly Dictionary<string, string> s_heardUpTo = [];

    internal static JsonObject Said(string text, bool error = false) => ClaudeTools.Text(AppLogs.Scrub(text), error);

    /// <summary>The gate: null when the tool may run, else the answer that says why not.</summary>
    internal static JsonObject? Gate(string name, bool inWindow) {
        var tool = ClaudeTools.All.FirstOrDefault(t => t.Name == name);
        if (tool is null) {
            return Said("Ahziael doesn't have a tool called " + name, error: true);
        }

        var choices = AiConnector.Settings;
        if (tool.Changes && !choices.Changes) {
            return Said("Changes are off. The player can allow them in Ahziael (Server > Ahziael > AI connector > \"Let the AI make changes too\") or with the Changes button on the AI bar on the game.", error: true);
        }

        if (tool.Control && !choices.GameControl) {
            return Said("Clicking and typing in the game is off. The player can allow it in Ahziael: Server > Ahziael > AI connector > \"Let the AI click and type in the game\".", error: true);
        }

        if (tool.WindowOnly && !inWindow) {
            return Said("Only the overlay is open right now, so " + name + " can't answer. Open Ahziael and try again; the game, overlay and picture tools work now.", error: true);
        }

        return null;
    }

    /// <summary>Runs one of the shared tools; null when <paramref name="name"/> isn't one of them.</summary>
    internal static async Task<JsonObject?> Run(string installFolder, string name, JsonObject a) {
        switch (name) {
            case "list_game_windows": {
                var windows = await Task.Run(ClaudeGameWindows.List);
                return Said(windows.Count == 0
                    ? "No Wizard101 window is open on this PC."
                    : string.Join("\n", windows.Select(w =>
                        $"#{w.Number} \"{w.Title}\" (process {w.ProcessId}): " + (w.Minimized
                            ? "minimized"
                            : $"inside {w.Width} x {w.Height} pixels at ({w.X}, {w.Y}) on the screen, scale {N(w.Scale)}"))));
            }
            case "take_game_picture": {
                var window = await WindowAsync(a);
                var withOverlay = Flag(a, "with_overlay");
                var widest = (int) (Num(a, "max_width") ?? 1280);
                var (png, w, h, how) = await Task.Run(() => ClaudeGameWindows.Picture(window, withOverlay, widest));
                s_lastPicture[window.Handle.ToInt64()] = (w, window.Width);
                return ClaudeTools.Picture(png, $"Game window #{window.Number} \"{window.Title}\", {w} x {h} pixels (its inside is {window.Width} x {window.Height}), {how}. "
                                                + "Spots for point_at_game and game_click are read from this picture.");
            }
            case "get_minimap": {
                var window = await WindowAsync(a);
                return Said(ManagerWindow.ClaudeMinimap(window, Math.Clamp((int) (Num(a, "limit") ?? 80), 1, 500)));
            }
            case "get_quest_tracker": {
                var window = await WindowAsync(a);
                return Said(ManagerWindow.ClaudeQuests(window));
            }
            case "read_game_log": {
                var count = Math.Clamp((int) (Num(a, "lines") ?? 80), 1, 500);
                var words = SearchText.Words(Str(a, "search"));
                var area = (Str(a, "area") ?? "").Trim();
                var log = await Task.Run(() => GameClient.ReadClientLog(installFolder));
                if (log.File is null) {
                    return Said(log.Reason ?? "Wizard101 hasn't written a log yet. Play once first.", error: true);
                }

                var shown = log.Text.Split('\n').Select(l => l.TrimEnd('\r')).Where(l => l.Length > 0
                        && (area.Length == 0 || ManagerWindow.InGameArea(l, area))
                        && (words.Length == 0 || words.All(SearchText.Normalize(l).Contains)))
                    .TakeLast(count).ToList();
                return Said(shown.Count == 0 ? "No line of the game log matches." : string.Join("\n", shown));
            }
            case "show_note_on_game": {
                var text = (Str(a, "text") ?? "").Trim();
                if (text.Length == 0) {
                    return Said("Give the note's words in text.", error: true);
                }

                text = text.Length > 300 ? text[..300] : text;
                var seconds = Math.Clamp((int) (Num(a, "seconds") ?? 20), 3, 300);
                long game = 0;
                var number = (int) (Num(a, "window") ?? 1);
                if (number != 0) {
                    game = (await WindowAsync(a)).Handle.ToInt64();
                }

                AiOverlayMarks.Update(installFolder, m => m.Notes.Add(new AiOverlayMarks.Note {
                    Game = game, Text = AppLogs.Scrub(text), Until = DateTime.UtcNow.AddSeconds(seconds),
                }));
                return Said($"The note shows on {(game == 0 ? "every game window" : "game window #" + number)} for {seconds} seconds"
                            + (OverlayHost.TurnedOff ? ", but the overlay is turned off on this PC, so nobody sees it." : "."));
            }
            case "point_at_game": {
                var window = await WindowAsync(a);
                var (x, y) = Spot(window, a);
                var seconds = Math.Clamp((int) (Num(a, "seconds") ?? 15), 2, 120);
                var label = (Str(a, "label") ?? "").Trim();
                AiOverlayMarks.Update(installFolder, m => m.Points.Add(new AiOverlayMarks.Point {
                    Game = window.Handle.ToInt64(), X = x, Y = y, Label = AppLogs.Scrub(label.Length > 60 ? label[..60] : label),
                    Until = DateTime.UtcNow.AddSeconds(seconds),
                }));
                return Said($"A ring shows at ({x}, {y}) on game window #{window.Number} for {seconds} seconds.");
            }
            case "clear_game_marks": {
                long? only = Num(a, "window") is { } n && n > 0 ? (await WindowAsync(a)).Handle.ToInt64() : null;
                AiOverlayMarks.Update(installFolder, m => {
                    m.Notes.RemoveAll(x => only is null || x.Game == only);
                    m.Points.RemoveAll(x => only is null || x.Game == only);
                });
                return Said("The AI's notes and rings are gone" + (only is null ? "." : " from that window."));
            }
            case "get_custom_overrides":
                return Said(await Task.Run(() => CustomOverrides(installFolder, a["rules"] is null || Flag(a, "rules"))));
            case "list_overlay_pieces":
                return Said(Pieces());
            case "press_overlay_button":
                return await PressAsync(a);
            case "set_overlay_piece":
                return SetPiece(a);
            case "game_click": {
                var window = await WindowAsync(a);
                var (x, y) = Spot(window, a);
                if (x < 0 || y < 0 || x >= window.Width || y >= window.Height) {
                    return Said($"({x}, {y}) is outside game window #{window.Number} (its inside is {window.Width} x {window.Height}).", error: true);
                }

                AiConnector.MustBeOwnServer(window);
                var button = (Str(a, "button") ?? "left").Trim();
                var twice = Flag(a, "double");
                await Task.Run(() => AiGameControl.Click(window.Handle, x, y, button, twice));
                AiOverlayMarks.Update(installFolder, m => m.Points.Add(new AiOverlayMarks.Point {
                    Game = window.Handle.ToInt64(), X = x, Y = y, Until = DateTime.UtcNow.AddSeconds(2),
                }));
                return Said($"{(twice ? "Double-clicked" : "Clicked")} ({button}) at ({x}, {y}) in game window #{window.Number}. Take a picture to see what changed.");
            }
            case "game_press_key": {
                var window = await WindowAsync(a);
                var keys = (Str(a, "keys") ?? "").Trim();
                if (AiGameControl.Refused(keys)) {
                    return Said("Those keys are never pressed (they could close the game or leave it).", error: true);
                }

                if (AiGameControl.Parse(keys) is not { } codes) {
                    return Said($"\"{keys}\" isn't a key Ahziael knows. Use letters, digits, enter, escape, space, tab, up/down/left/right, shift, ctrl, alt, f1-f12, joined with +.", error: true);
                }

                AiConnector.MustBeOwnServer(window);
                var hold = Math.Clamp((int) (Num(a, "hold_ms") ?? 80), 30, AiGameControl.MOST_HOLD_MS);
                await Task.Run(() => AiGameControl.Press(window.Handle, codes, hold));
                return Said($"Pressed {keys} for {hold} ms in game window #{window.Number}.");
            }
            case "game_type": {
                var window = await WindowAsync(a);
                var text = Str(a, "text") ?? "";
                if (text.Length == 0) {
                    return Said("Give the words in text.", error: true);
                }

                AiConnector.MustBeOwnServer(window);
                await Task.Run(() => AiGameControl.Type(window.Handle, text));
                return Said($"Typed {Math.Min(text.Length, AiGameControl.MOST_TYPED)} letters into game window #{window.Number}.");
            }
            default:
                return null;
        }
    }

    // ---------------------------------------------------------------------
    // Listening
    // ---------------------------------------------------------------------

    /// <summary>The new lines of one source since the last listen (the last few the first time).</summary>
    internal static List<string> NewLines(string source, IReadOnlyList<string> lines, string[] words, int most) {
        var start = Math.Max(0, lines.Count - Math.Min(most, 15));
        if (s_heardUpTo.TryGetValue(source, out var last)) {
            var at = -1;
            for (var i = lines.Count - 1; i >= 0; i--) {
                if (lines[i] == last) {
                    at = i;
                    break;
                }
            }

            // Not found: the log started again (a new file), so everything in it is new.
            start = at >= 0 ? at + 1 : 0;
        }

        if (lines.Count > 0) {
            s_heardUpTo[source] = lines[^1];
        }

        return lines.Skip(start).Where(l => l.Length > 0 && (words.Length == 0 || words.All(SearchText.Normalize(l).Contains))).TakeLast(most).ToList();
    }

    /// <summary>The game's part of listen.</summary>
    internal static async Task<string> ListenToGame(string installFolder, string[] words, int most) {
        var log = await Task.Run(() => GameClient.ReadClientLog(installFolder));
        if (log.File is null) {
            return "Game: " + (log.Reason ?? "Wizard101 hasn't written a log yet.");
        }

        var lines = log.Text.Split('\n').Select(l => l.TrimEnd('\r')).ToList();
        var fresh = NewLines("game", lines, words, most);
        return fresh.Count == 0 ? "Game: nothing new." : "Game (" + fresh.Count + " new):\n" + string.Join("\n", fresh);
    }

    // ---------------------------------------------------------------------
    // The Custom Overrides folder (the server's own folder for changes that stand in for Ahziael's files)
    // ---------------------------------------------------------------------

    private static string CustomOverrides(string installFolder, bool rules) {
        var server = InstalledCommands.ServerFolder(installFolder);
        var ini = InstalledCommands.ConfigFile(installFolder);
        var setting = (IniFile.Get(ini, "Custom Overrides", "Folder") ?? "").Trim();
        var enabled = !string.Equals((IniFile.Get(ini, "Custom Overrides", "Enabled") ?? "true").Trim(), "false", StringComparison.OrdinalIgnoreCase);
        var folder = System.IO.Path.GetFullPath(System.IO.Path.Combine(server, setting.Length > 0 ? setting : "Custom Overrides"));
        if (!System.IO.Directory.Exists(folder)) {
            return "This server has no Custom Overrides folder yet (it comes with a newer server). Until then, ask the player before changing game data.";
        }

        var text = new StringBuilder();
        text.AppendLine($"Custom Overrides folder: {folder} ({(enabled ? "in use" : "turned off in [Custom Overrides] Enabled")}).");
        text.AppendLine("Rule: put changes here, never in the base files. A file at the same path as one in spiraldb-extra is read instead of it; a new file in a record folder is added; deleting it brings Ahziael's back.");
        var agents = System.IO.Path.Combine(folder, "AGENTS.md");
        if (rules && System.IO.File.Exists(agents)) {
            var words = System.IO.File.ReadAllText(agents);
            text.AppendLine().AppendLine("AGENTS.md:").AppendLine(words.Length > 12000 ? words[..12000] + "…" : words);
        }

        var files = System.IO.Directory.EnumerateFiles(folder, "*", System.IO.SearchOption.AllDirectories)
            .Select(f => System.IO.Path.GetRelativePath(folder, f)).Where(f => !f.StartsWith("Notes", StringComparison.OrdinalIgnoreCase)).OrderBy(f => f).ToList();
        text.AppendLine().AppendLine(files.Count == 0 ? "No files in it yet." : $"Files ({files.Count}):");
        foreach (var f in files.Take(300)) {
            text.AppendLine("- " + f);
        }

        return AppLogs.Scrub(text.ToString().TrimEnd());
    }

    // ---------------------------------------------------------------------
    // The overlay's pieces
    // ---------------------------------------------------------------------

    private static string Pieces() {
        var design = OverlayHost.Design;
        var text = new StringBuilder();
        text.AppendLine(design.Enabled ? "The player's own pieces show." : "The player's own pieces are hidden (their switch).");
        if (design.Elements.Count == 0) {
            text.AppendLine("The design has no pieces of its own yet (only the Ahziael line).");
        }

        foreach (var e in design.Elements) {
            text.AppendLine($"id {(e.Id.Length > 0 ? e.Id : "(none)")} | {(e.Name.Length > 0 ? e.Name : "(no name)")} | {e.Kind}"
                            + (e.Visible ? "" : " | hidden") + $" | {e.Anchor} at ({N(e.X)}, {N(e.Y)})"
                            + (e.Width > 0 ? $" size {N(e.Width)} x {N(e.Height)}" : "")
                            + (e.IsButton ? $" | button: {e.Action}{(e.Command.Length > 0 ? " " + e.Command : "")}" : "")
                            + (e.Text.Length > 0 ? $" | \"{(e.Text.Length > 60 ? e.Text[..60] + "…" : e.Text)}\"" : ""));
        }

        return AppLogs.Scrub(text.ToString().TrimEnd());
    }

    private static OverlayElement? Piece(OverlayDesign design, string which) {
        which = which.Trim();
        return design.Elements.FirstOrDefault(e => e.Id.Length > 0 && e.Id == which)
               ?? design.Elements.FirstOrDefault(e => string.Equals(e.Name, which, StringComparison.OrdinalIgnoreCase))
               ?? design.Elements.FirstOrDefault(e => e.IsButton && string.Equals(e.Text, which, StringComparison.OrdinalIgnoreCase));
    }

    private static async Task<JsonObject> PressAsync(JsonObject a) {
        var which = Str(a, "button") ?? "";
        if (Piece(OverlayHost.Design, which) is not { IsButton: true } button) {
            return Said($"No button \"{which}\" in the player's design (see list_overlay_pieces).", error: true);
        }

        if (button.Action == OverlayAction.AI_STOP) {
            return Said("The AI can't press the Stop AI button; it is the player's.", error: true);
        }

        var window = await WindowAsync(a);
        var done = new TaskCompletionSource<bool>();
        OverlayButtons.Click(button, false, window.Handle, ok => done.TrySetResult(ok));
        var finished = await Task.WhenAny(done.Task, Task.Delay(TimeSpan.FromSeconds(15)));
        var said = OverlayButtons.LastResult;
        if (finished != done.Task) {
            return Said($"Pressed \"{(button.Name.Length > 0 ? button.Name : button.Text)}\"; no answer yet after 15 seconds." + (said.Length > 0 ? " " + said : ""));
        }

        return Said($"Pressed \"{(button.Name.Length > 0 ? button.Name : button.Text)}\": {(done.Task.Result ? "it worked" : "it didn't work")}." + (said.Length > 0 ? " " + said : ""),
            error: !done.Task.Result);
    }

    private static JsonObject SetPiece(JsonObject a) {
        var design = OverlayHost.Design.Copy();
        var which = Str(a, "piece") ?? "";
        if (Piece(design, which) is not { } piece) {
            return Said($"No piece \"{which}\" in the player's design (see list_overlay_pieces).", error: true);
        }

        if (piece.IsButton && piece.Action == OverlayAction.AI_STOP && a["visible"] is not null && !Flag(a, "visible")) {
            return Said("The AI can't hide the Stop AI button; it is the player's.", error: true);
        }

        var changed = new List<string>();
        if (a["visible"] is not null) {
            piece.Visible = Flag(a, "visible");
            changed.Add(piece.Visible ? "shown" : "hidden");
        }

        if (Num(a, "x") is { } x) {
            piece.X = Math.Clamp(x, -OverlayDesign.REFERENCE_W, OverlayDesign.REFERENCE_W * 2);
            changed.Add($"X {N(piece.X)}");
        }

        if (Num(a, "y") is { } y) {
            piece.Y = Math.Clamp(y, -OverlayDesign.REFERENCE_H, OverlayDesign.REFERENCE_H * 2);
            changed.Add($"Y {N(piece.Y)}");
        }

        if (piece.Locked && changed.Any(c => c.StartsWith('X') || c.StartsWith('Y'))) {
            return Said("That piece is locked in the designer, so it isn't moved.", error: true);
        }

        if (changed.Count == 0) {
            return Said("Nothing to change: give visible, x or y.", error: true);
        }

        OverlayHost.Apply(design);
        return Said($"\"{(piece.Name.Length > 0 ? piece.Name : piece.Kind)}\": {string.Join(", ", changed)}. Saved in the design.");
    }

    // ---------------------------------------------------------------------
    // Helpers
    // ---------------------------------------------------------------------

    internal static async Task<ClaudeGameWindows.Window> WindowAsync(JsonObject a) {
        var windows = await Task.Run(ClaudeGameWindows.List);
        if (windows.Count == 0) {
            throw new PanelException("No Wizard101 window is open on this PC. Start the game first (Play tab).");
        }

        var number = (int) (Num(a, "window") ?? 1);
        if (number == 0) {
            number = 1;
        }

        return windows.FirstOrDefault(w => w.Number == number)
               ?? throw new PanelException($"There is no game window #{number}: the open ones are #1 to #{windows.Count} (see list_game_windows).");
    }

    // A spot from a picture, in the window's own pixels.
    private static (int X, int Y) Spot(ClaudeGameWindows.Window window, JsonObject a) {
        var x = Num(a, "x") ?? 0;
        var y = Num(a, "y") ?? 0;
        var pictureWidth = Num(a, "picture_width")
                           ?? (s_lastPicture.TryGetValue(window.Handle.ToInt64(), out var last) && last.InsideWidth == window.Width ? last.PictureWidth : window.Width);
        var factor = pictureWidth > 0 ? window.Width / pictureWidth : 1;
        return ((int) Math.Round(x * factor), (int) Math.Round(y * factor));
    }

    internal static string N(double v) => v.ToString("0.##", CultureInfo.InvariantCulture);

    internal static double? Num(JsonObject a, string name) {
        try {
            return a[name] is { } v ? v.GetValue<double>() : null;
        }
        catch (Exception) {
            return a[name]?.ToString() is { } s && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : null;
        }
    }

    internal static string? Str(JsonObject a, string name) {
        try {
            return a[name]?.GetValue<string>();
        }
        catch (Exception) {
            return a[name]?.ToString();
        }
    }

    internal static bool Flag(JsonObject a, string name) {
        try {
            return a[name]?.GetValue<bool>() == true;
        }
        catch (Exception) {
            return string.Equals(a[name]?.ToString(), "true", StringComparison.OrdinalIgnoreCase);
        }
    }
}
#endif
