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
using System.IO;
using System.Linq;
using System.Text.Json;

namespace Imlight.Setup;

/// <summary>
/// What the AI shows on the game and how the connector is doing, in ai-overlay.json in the install folder, so whichever
/// copy draws the overlay (Ahziael or the overlay on its own) shows it, whichever copy runs the connector. Notes and
/// pointers go away by themselves. Nothing private is kept here: only the words the AI put on screen and its last action.
/// </summary>
internal sealed class AiOverlayMarks {

    internal const string FILE = "ai-overlay.json";

    /// <summary>The AI bar on the game is hidden while this file is in the install folder.</summary>
    internal const string BAR_OFF_FILE = "overlay-ai-bar-off.txt";

    internal sealed class Note {
        public long Game { get; set; }
        public string Text { get; set; } = "";
        public DateTime Until { get; set; }
    }

    internal sealed class Point {
        public long Game { get; set; }

        /// <summary>The spot in the game window's inside, in its pixels.</summary>
        public int X { get; set; }

        public int Y { get; set; }
        public string Label { get; set; } = "";
        public DateTime Until { get; set; }
    }

    public List<Note> Notes { get; set; } = [];
    public List<Point> Points { get; set; } = [];

    /// <summary>The connector is on (in whichever copy holds it).</summary>
    public bool On { get; set; }

    public bool Changes { get; set; }
    public bool GameControl { get; set; }

    /// <summary>The AI app that last connected, by the name it gave.</summary>
    public string Client { get; set; } = "";

    /// <summary>What the AI did last, in plain words.</summary>
    public string Last { get; set; } = "";

    public DateTime LastAt { get; set; }

    /// <summary>Why the connector last shut itself off, shown on the game once.</summary>
    public string Stopped { get; set; } = "";

    public DateTime StoppedAt { get; set; }

    private static readonly object s_lock = new();

    internal static string PathIn(string installFolder) => Path.Combine(installFolder, FILE);

    internal static AiOverlayMarks Load(string installFolder) {
        lock (s_lock) {
            try {
                var path = PathIn(installFolder);
                if (File.Exists(path) && new FileInfo(path).Length < 512 * 1024) {
                    return JsonSerializer.Deserialize<AiOverlayMarks>(File.ReadAllText(path)) ?? new();
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) {
                // Being written by the other copy: as if empty this once.
            }

            return new();
        }
    }

    /// <summary>Reads the file, lets <paramref name="change"/> change it, drops what has run out and writes it back.</summary>
    internal static void Update(string installFolder, Action<AiOverlayMarks> change) {
        lock (s_lock) {
            var marks = Load(installFolder);
            change(marks);
            var now = DateTime.UtcNow;
            marks.Notes.RemoveAll(n => n.Until < now);
            marks.Points.RemoveAll(p => p.Until < now);
            if (marks.Notes.Count > 20) {
                marks.Notes.RemoveRange(0, marks.Notes.Count - 20);
            }

            if (marks.Points.Count > 20) {
                marks.Points.RemoveRange(0, marks.Points.Count - 20);
            }

            try {
                var path = PathIn(installFolder);
                File.WriteAllText(path + ".new", JsonSerializer.Serialize(marks));
                File.Move(path + ".new", path, overwrite: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
                // Next change writes it again.
            }
        }
    }

    internal static bool BarHidden(string installFolder) => File.Exists(Path.Combine(installFolder, BAR_OFF_FILE));

    internal static void SetBarHidden(string installFolder, bool hidden) {
        var path = Path.Combine(installFolder, BAR_OFF_FILE);
        if (hidden) {
            File.WriteAllText(path, "The AI bar on the game is hidden. Delete this file (or use Play > Overlay > AI bar) to show it again.");
        }
        else if (File.Exists(path)) {
            File.Delete(path);
        }
    }

    // ---------------------------------------------------------------------
    // What the overlay draws for it
    // ---------------------------------------------------------------------

    /// <summary>The AI bar, notes and pointers for one game window, on the overlay's 1280 x 720 reference.</summary>
    internal List<OverlayElement> Elements(IntPtr game, bool barShown) {
        var shown = new List<OverlayElement>();
        var now = DateTime.UtcNow;
        var key = game.ToInt64();
        (int X, int Y, int Width, int Height, double Scale)? client = OverlayHost.GameClient(game);
        double fit = 1, scale = 1;
        if (client is { } c) {
            scale = c.Scale <= 0 ? 1 : c.Scale;
            fit = OverlayDesign.Fit(c.Width / scale, c.Height / scale);
        }

        if (barShown && On) {
            var looking = now - LastAt < TimeSpan.FromSeconds(6);
            var what = Last.Length == 0 ? "connected, waiting" : (Last.Length > 70 ? Last[..70] + "…" : Last);
            shown.Add(new OverlayElement {
                Kind = OverlayElement.TEXT, Name = "AI bar", Anchor = OverlayAnchor.TopRight, X = 12, Y = 10, Size = 13, Bold = true, Padding = 8,
                CornerRadius = 9, Layer = 98, Shadow = true, BorderWidth = 1, BorderColor = looking ? "#C08AF0FF" : "#80FFFFFF",
                Text = $"{(looking ? "◉" : "○")} AI{(Client.Length > 0 ? " (" + Client + ")" : "")}: {what}"
                       + (GameControl ? "  · game control on" : Changes ? "  · changes on" : "  · look only"),
                Fill = new OverlayPaint { Kind = OverlayPaint.SOLID, Color1 = "#FFFFFFFF" },
                Background = new OverlayPaint { Kind = OverlayPaint.SOLID, Color1 = "#D0141028" },
            });
            shown.Add(Button("AI Stop", "Stop AI", OverlayAction.AI_STOP, 12, 46, "#E08E2A2A"));
            shown.Add(Button("AI Changes", Changes ? "Changes: on" : "Changes: off", OverlayAction.AI_CHANGES, 100, 46, "#E0352A6B"));
        }

        if (Stopped.Length > 0 && now - StoppedAt < TimeSpan.FromMinutes(2)) {
            shown.Add(new OverlayElement {
                Kind = OverlayElement.TEXT, Name = "AI stopped", Anchor = OverlayAnchor.Top, Y = 12, Width = 760, Size = 16, Bold = true, Padding = 12,
                CornerRadius = 10, Layer = 99, Shadow = true, Align = "Center", BorderWidth = 1.5, BorderColor = "#C0FF6A6A",
                Text = "The AI connector shut off: " + Stopped + ". Turn it back on in Ahziael when you are ready.",
                Fill = new OverlayPaint { Kind = OverlayPaint.SOLID, Color1 = "#FFFFFFFF" },
                Background = new OverlayPaint { Kind = OverlayPaint.SOLID, Color1 = "#E0401818" },
            });
        }

        var y = 96.0;
        foreach (var note in Notes.Where(n => n.Game == key || n.Game == 0).Where(n => n.Until > now).TakeLast(3)) {
            shown.Add(new OverlayElement {
                Kind = OverlayElement.TEXT, Name = "AI note", Anchor = OverlayAnchor.Top, Y = y, Width = 640, Size = 16, Padding = 10,
                CornerRadius = 10, Layer = 97, Shadow = true, Align = "Center", BorderWidth = 1, BorderColor = "#C08AF0FF",
                Text = "AI: " + note.Text,
                Fill = new OverlayPaint { Kind = OverlayPaint.SOLID, Color1 = "#FFFFFFFF" },
                Background = new OverlayPaint { Kind = OverlayPaint.SOLID, Color1 = "#D01A2440" },
            });
            y += 22 + (Math.Ceiling(note.Text.Length / 70.0) * 22);
        }

        foreach (var point in Points.Where(p => p.Game == key).Where(p => p.Until > now).TakeLast(6)) {
            // From the window's pixels to the overlay's reference.
            var rx = point.X / scale / fit;
            var ry = point.Y / scale / fit;
            const double RING = 44;
            shown.Add(new OverlayElement {
                Kind = OverlayElement.BOX, Name = "AI pointer", Anchor = OverlayAnchor.TopLeft, X = rx - (RING / 2), Y = ry - (RING / 2),
                Width = RING, Height = RING, CornerRadius = RING / 2, BorderWidth = 3, BorderColor = "#FF8AF0FF", Layer = 97, Shadow = true,
                ShadowColor = "#FF000000", ShadowBlur = 6,
                Background = new OverlayPaint { Kind = OverlayPaint.SOLID, Color1 = "#208AF0FF" },
            });
            if (point.Label.Length > 0) {
                shown.Add(new OverlayElement {
                    Kind = OverlayElement.TEXT, Name = "AI pointer words", Anchor = OverlayAnchor.TopLeft, X = rx - 110, Y = ry + (RING / 2) + 4,
                    Width = 220, Size = 13, Bold = true, Padding = 6, CornerRadius = 7, Layer = 97, Align = "Center", Text = point.Label,
                    Fill = new OverlayPaint { Kind = OverlayPaint.SOLID, Color1 = "#FFFFFFFF" },
                    Background = new OverlayPaint { Kind = OverlayPaint.SOLID, Color1 = "#D01A2440" },
                });
            }
        }

        return shown;
    }

    private static OverlayElement Button(string name, string text, string action, double x, double y, string color) => new() {
        Kind = OverlayElement.BUTTON, Name = name, Text = text, Action = action, Anchor = OverlayAnchor.TopRight, X = x, Y = y, Size = 12,
        Bold = true, Padding = 7, CornerRadius = 8, Layer = 98, Shadow = true, BorderWidth = 1, BorderColor = "#80FFFFFF",
        Fill = new OverlayPaint { Kind = OverlayPaint.SOLID, Color1 = "#FFFFFFFF" },
        Background = new OverlayPaint { Kind = OverlayPaint.SOLID, Color1 = color },
    };
}
#endif
