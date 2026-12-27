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
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace Imlight.Setup;

/// <summary>
/// Server > Overview "Lag meter": which places keep the server busiest and what work it is, and whose quests the places
/// spend the most time looking at, with the quests that wizard is on. The server writes lag-meter.json every 10 seconds
/// (Shared/Resources/LagMeter); the card reads it with the 2-second status check, only when the file changed.
/// </summary>
internal sealed partial class ManagerWindow {

    private const string LAG_FILE = "lag-meter.json";
    // A place busy this many milliseconds of every second is marked as lagging: a fifth of one processor core.
    private const double LAG_BUSY_MS = 200;
    private const double LAG_WATCH_MS = 50;

    private readonly TextBlock _lagLine = new() { Foreground = MUTED, TextWrapping = TextWrapping.Wrap };
    private readonly StackPanel _lagPlaces = new() { Spacing = 8 };
    private readonly StackPanel _lagWizards = new() { Spacing = 8 };
    private DateTime _lagFileTime;
    private bool _lagReading;

    private sealed record LagKind(string Kind, double MsPerSecond);
    private sealed record LagPlaceRow(string Zone, double MsPerSecond, double MessagesPerSecond, List<LagKind> Busiest);
    private sealed record LagWizardRow(string Wizard, string Zone, double QuestMsPerSecond, double LooksPerSecond, List<string> Quests);
    private sealed record LagReport(double Seconds, List<LagPlaceRow> Places, List<LagWizardRow> Wizards);

    private Control LagMeterCard() {
        _lagLine.Text = "Start the server to see what keeps it busy.";

        return Fold("clock", OVERVIEW, "Lag meter",
            "Which places keep your server busiest right now, what work it is, and whose quests take the most looking at. " +
            "The server measures it all the time and this updates every 10 seconds. A place in orange or red is where lag " +
            "would come from.",
            _lagLine,
            new TextBlock { Text = "Busiest places", FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 6, 0, 0) },
            _lagPlaces,
            new TextBlock { Text = "Quests that take the most looking at", FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 6, 0, 0) },
            _lagWizards);
    }

    /// <summary>With every status check: reads the meter when the server wrote a new one.</summary>
    private async void RefreshLagMeter(bool running) {
        if (_lagReading) {
            return;
        }

        if (IsRemote) {
            _lagLine.Text = "The lag meter shows this PC's own server. Click \"Back to my PC\" to see it.";
            _lagPlaces.Children.Clear();
            _lagWizards.Children.Clear();

            return;
        }

        if (!running) {
            if (_lagFileTime != DateTime.MinValue || _lagPlaces.Children.Count > 0) {
                _lagFileTime = DateTime.MinValue;
                _lagPlaces.Children.Clear();
                _lagWizards.Children.Clear();
            }

            _lagLine.Text = "● The server is off. Start it and the lag meter fills in within 10 seconds.";
            _lagLine.Foreground = MUTED;

            return;
        }

        _lagReading = true;
        try {
            var file = Path.Combine(_manager.ServerFolder, LAG_FILE);
            var time = File.Exists(file) ? File.GetLastWriteTimeUtc(file) : DateTime.MinValue;
            if (time == _lagFileTime && _lagFileTime != DateTime.MinValue) {
                return;
            }

            var (report, serverHasIt) = await Task.Run(() => (ReadLag(file), _manager.HasLagMeter));
            _lagFileTime = time;
            ShowLag(report, serverHasIt);
        }
        catch (Exception) {
            // The server is writing it (or the disk is busy): the next check reads it. Never take the window down.
        }
        finally {
            _lagReading = false;
        }
    }

    // Null when the server hasn't written one (an older server, or one that started less than 10 seconds ago).
    private static LagReport? ReadLag(string file) {
        if (!File.Exists(file)) {
            return null;
        }

        try {
            using var document = JsonDocument.Parse(File.ReadAllText(file));
            var root = document.RootElement;

            return new LagReport(
                Number(root, "Seconds"),
                [.. Items(root, "Places").Select(p => new LagPlaceRow(
                    Text(p, "Zone"), Number(p, "MsPerSecond"), Number(p, "MessagesPerSecond"),
                    [.. Items(p, "Busiest").Select(k => new LagKind(Text(k, "Kind"), Number(k, "MsPerSecond")))]))],
                [.. Items(root, "Wizards").Select(w => new LagWizardRow(
                    Text(w, "Wizard"), Text(w, "Zone"), Number(w, "QuestMsPerSecond"), Number(w, "LooksPerSecond"),
                    [.. Items(w, "Quests").Where(q => q.ValueKind == JsonValueKind.String).Select(q => q.GetString() ?? "")]))]);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or KeyNotFoundException) {
            return null;
        }

        static IEnumerable<JsonElement> Items(JsonElement element, string name)
            => element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Array ? value.EnumerateArray() : [];

        static string Text(JsonElement element, string name)
            => element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() ?? "" : "";

        static double Number(JsonElement element, string name)
            => element.TryGetProperty(name, out var value) && value.TryGetDouble(out var number) ? number : 0;
    }

    private void ShowLag(LagReport? report, bool serverHasIt) {
        _lagPlaces.Children.Clear();
        _lagWizards.Children.Clear();
        if (report is null) {
            _lagLine.Text = serverHasIt
                ? "● The server is on. The lag meter fills in within 10 seconds of a start."
                : "● The server is on, but this server copy has no lag meter yet. Click \"Update Ahziael\" at the top to get it.";
            _lagLine.Foreground = MUTED;

            return;
        }

        var busiest = report.Places.FirstOrDefault();
        if (busiest is null || busiest.MsPerSecond < LAG_WATCH_MS) {
            _lagLine.Text = "● Nothing is keeping the server busy right now.";
            _lagLine.Foreground = GOOD;
        }
        else if (busiest.MsPerSecond < LAG_BUSY_MS) {
            _lagLine.Text = $"● {PlaceInWords(busiest.Zone)} is the busiest place, but nothing is lagging.";
            _lagLine.Foreground = GOOD;
        }
        else {
            _lagLine.Text = $"● {PlaceInWords(busiest.Zone)} is keeping the server very busy. Players there may see lag.";
            _lagLine.Foreground = WARN;
        }

        if (report.Places.Count == 0) {
            _lagPlaces.Children.Add(new TextBlock { Text = "No place has done any work in the last 10 seconds.", Foreground = MUTED });
        }

        foreach (var place in report.Places.Where(p => p.MsPerSecond >= 1)) {
            var work = string.Join(" · ", place.Busiest.Where(k => k.MsPerSecond >= 0.5).Select(k => $"{WorkInWords(k.Kind)} {k.MsPerSecond:0.#} ms"));
            _lagPlaces.Children.Add(LagRow(PlaceInWords(place.Zone), place.Zone, place.MsPerSecond,
                work.Length > 0 ? "Busiest with: " + work : $"{place.MessagesPerSecond:0} small jobs a second"));
        }

        if (report.Wizards.Count == 0) {
            _lagWizards.Children.Add(new TextBlock { Text = "Nobody's quests took any looking at in the last 10 seconds.", Foreground = MUTED });
        }

        foreach (var wizard in report.Wizards.Where(w => w.QuestMsPerSecond >= 0.5)) {
            var quests = wizard.Quests.Count > 0 ? "On: " + string.Join(", ", wizard.Quests) : "On no quest";
            _lagWizards.Children.Add(LagRow(wizard.Wizard.Length > 0 ? wizard.Wizard : "A wizard", wizard.Zone, wizard.QuestMsPerSecond,
                $"{PlaceInWords(wizard.Zone)} · {quests}"));
        }
    }

    // One row: a name, a line under it, and how busy, coloured green, orange or red.
    private static Control LagRow(string title, string zone, double msPerSecond, string detail) {
        var color = msPerSecond >= LAG_BUSY_MS ? ManagerTheme.BAD
            : msPerSecond >= LAG_WATCH_MS ? ManagerTheme.WARN
            : ManagerTheme.GOOD;
        var lines = new StackPanel { Spacing = 2 };
        lines.Children.Add(new TextBlock { Text = title, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap });
        lines.Children.Add(new TextBlock { Text = detail, FontSize = ManagerTheme.FONT_SMALL, Foreground = MUTED, TextWrapping = TextWrapping.Wrap });
        if (zone.Length > 0) {
            ToolTip.SetTip(lines, $"Zone {zone}");
        }

        var amount = new TextBlock {
            Text = $"{msPerSecond:0.#} ms/s", FontFamily = MONO, FontWeight = FontWeight.Bold, VerticalAlignment = VerticalAlignment.Center,
            Foreground = ManagerTheme.Brush(color),
        };
        ToolTip.SetTip(amount, "Milliseconds of work in every second. 1000 would be one whole processor core kept busy.");

        return new Border {
            Background = ManagerTheme.Brush(ManagerTheme.SURFACE_HIGH, 200), BorderBrush = LINE, BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(ManagerTheme.RADIUS_SMALL), Padding = new Thickness(12, 9),
            Child = new DockPanel {
                Children = {
                    WithDock(WithMargin(amount, new Thickness(12, 0, 0, 0)), Dock.Right),
                    lines,
                },
            },
        };
    }

    // The server's names for its work, in plain words.
    private static string WorkInWords(string kind) => kind switch {
        "PLAYERMOVE" or "ZONEBROADCAST" or "FLUSHMOVES" => "players moving",
        "CREATUREMOVE" or "CREATUREMOVEINTERVAL" or "CREATUREFISHINTERACTIONINTERVAL" => "monsters walking",
        "WIZBANGUPDATEINTERVAL" or "WIZBANG_UPDATE_RESULT" => "quest marks",
        "POSTEVENT" => "quest and trigger events",
        _ when kind.Contains("COMBAT", StringComparison.Ordinal) || kind.Contains("DUEL", StringComparison.Ordinal) => "battles",
        _ => kind.ToLowerInvariant().Replace('_', ' '),
    };

}
