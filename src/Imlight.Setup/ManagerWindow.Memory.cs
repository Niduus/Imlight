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
using System.Diagnostics;
using System.Globalization;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using Imlight.CoreLib.Shared.Resources;

namespace Imlight.Setup;

/// <summary>
/// The Memory card on the Ahziael tab: how much memory the server and Ahziael use right now, and the limits they may not go
/// past (Imlight.ini [Memory] ServerLimitMB and AhziaelLimitMB, in GB here), with how long a place nobody is in stays
/// loaded (CloseEmptyPlacesMinutes). The server takes a change within 5 seconds, Ahziael at once (MemoryLimit).
/// </summary>
internal sealed partial class ManagerWindow {

    private const string MEMORY_SECTION = "Memory";
    private const long AHZIAEL_SMALLEST_LIMIT_MB = 512;

    private readonly TextBlock _memoryNow = new() { TextWrapping = TextWrapping.Wrap, FontWeight = FontWeight.SemiBold };
    private readonly NumericUpDown _serverLimit = new() { Minimum = 0, Maximum = 256, Increment = 0.5m, FormatString = "0.0", Width = 140 };
    private readonly NumericUpDown _ahziaelLimit = new() { Minimum = 0, Maximum = 64, Increment = 0.5m, FormatString = "0.0", Width = 140 };
    private readonly NumericUpDown _emptyPlaceMinutes = new() { Minimum = 0, Maximum = 1440, Increment = 5, FormatString = "0", Width = 140 };
    private readonly DispatcherTimer _memoryTimer = new() { Interval = TimeSpan.FromSeconds(5) };
    private bool _showingMemory;

    /// <summary>Puts Ahziael's own memory limit on when the window opens (Program).</summary>
    internal static void ApplyAhziaelMemoryLimit(string installFolder) {
        try {
            var config = InstalledCommands.ConfigFile(installFolder);
            if (long.TryParse(IniFile.Get(config, MEMORY_SECTION, "AhziaelLimitMB"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var mb)) {
                MemoryLimit.Apply(mb, AHZIAEL_SMALLEST_LIMIT_MB, withChildren: false);
            }
        }
        catch {
            // No settings yet (a first install): no limit.
        }
    }

    private Control MemoryCard() {
        LoadMemorySettings();
        foreach (var (box, key, mbPerUnit) in new[] {
                     (_serverLimit, "ServerLimitMB", 1024m), (_ahziaelLimit, "AhziaelLimitMB", 1024m), (_emptyPlaceMinutes, "CloseEmptyPlacesMinutes", 1m),
                 }) {
            box.ValueChanged += (_, _) => {
                if (!_showingMemory && box.Value is { } value) {
                    _ = Guard(() => SaveMemoryNumberAsync(key, (long) Math.Round(value * mbPerUnit)));
                }
            };
        }

        _memoryTimer.Tick += (_, _) => RefreshMemoryNow();
        _memoryTimer.Start();
        RefreshMemoryNow();

        return Fold("stats", "Settings", "Memory",
            "How much of your PC's memory the server and Ahziael may use. 0 means no limit (as before). Changes count within a few seconds, no restart needed.",
            _memoryNow,
            SwitchRow("Server memory limit (GB)", _serverLimit,
                "The server, its player database and its helpers together never go past this. Near it, the server gives memory back by itself. " +
                "Smallest: 2 GB. Too small a limit can stop the server if it truly needs more, so leave room: about 1.5 times what it uses on a busy day."),
            SwitchRow("Ahziael memory limit (GB)", _ahziaelLimit,
                "Ahziael's own window never goes past this. The server and the game are not part of it. Smallest: 0.5 GB."),
            SwitchRow("Close empty places after (minutes)", _emptyPlaceMinutes,
                "A place in the world (not a dungeon) nobody has been in for this long closes to save memory. The next wizard to go there loads it again, fresh. 0 keeps every place loaded."));
    }

    private void LoadMemorySettings() {
        _showingMemory = true;
        try {
            _serverLimit.Value = MemoryNumber("ServerLimitMB", 0) / 1024m;
            _ahziaelLimit.Value = MemoryNumber("AhziaelLimitMB", 0) / 1024m;
            _emptyPlaceMinutes.Value = MemoryNumber("CloseEmptyPlacesMinutes", 20);
        }
        finally {
            _showingMemory = false;
        }
    }

    private decimal MemoryNumber(string key, decimal fallback)
        => decimal.TryParse(_manager.GetSetting(MEMORY_SECTION, key), NumberStyles.Number, CultureInfo.InvariantCulture, out var value) ? value : fallback;

    private Task SaveMemoryNumberAsync(string key, long value) {
        if (!_manager.HasSetting(MEMORY_SECTION, key)) {
            throw new PanelException("This server's Imlight.ini has no [Memory] " + key + " yet. Click \"Update Ahziael\" once, then try again.");
        }

        if (_manager.GetSetting(MEMORY_SECTION, key) == value.ToString(CultureInfo.InvariantCulture)) {
            return Task.CompletedTask;
        }

        _manager.SaveSettings([new Setting(MEMORY_SECTION, key, value.ToString(CultureInfo.InvariantCulture), "")]);
        _settings = [];
        if (key == "AhziaelLimitMB") {
            Say(MemoryLimit.Apply(value, AHZIAEL_SMALLEST_LIMIT_MB, withChildren: false) ?? "Saved.");
        }
        else {
            Say(key == "ServerLimitMB"
                ? value > 0 ? $"Saved. The server keeps to {value / 1024.0:0.#} GB within 5 seconds." : "Saved. The server has no memory limit now."
                : "Saved. The server uses it right away.");
        }

        RefreshMemoryNow();

        return Task.CompletedTask;
    }

    private void RefreshMemoryNow() {
        try {
            long server = 0;
            var programs = 0;
            foreach (var process in Process.GetProcessesByName("Imlight.Director")) {
                using (process) {
                    try {
                        server += process.PrivateMemorySize64;
                        programs++;
                    }
                    catch {
                        // Just closed.
                    }
                }
            }

            long ahziael;
            using (var self = Process.GetCurrentProcess()) {
                ahziael = self.PrivateMemorySize64;
            }

            var serverText = programs == 0 ? "the server is not running" : $"the server uses {Gb(server)}" + (programs > 1 ? $" (with {programs - 1} helper program(s))" : "");
            _memoryNow.Text = $"Right now {serverText}; Ahziael uses {Gb(ahziael)}.";
        }
        catch {
            _memoryNow.Text = "Memory use could not be read just now.";
        }

        static string Gb(long bytes) => bytes >= 1L << 30 ? $"{bytes / (double) (1L << 30):0.0} GB" : $"{bytes >> 20} MB";
    }

}
