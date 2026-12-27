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

namespace Imlight.Setup;

// Read-only view of live build messages. No predicted total build progress.
internal sealed class BuildProgress {
    private readonly object _gate = new();
    private string _stage = "Preparing";
    private string _line = "Starting the update worker.";
    private int _projects;

    internal void Observe(string? value) {
        if (string.IsNullOrWhiteSpace(value)) {
            return;
        }
        var line = value.Trim();
        lock (_gate) {
            foreach (var phase in new[] { "Preparing", "Reusing", "Hashing", "Compiling", "Staging" }) {
                if (line.StartsWith(phase + ":", StringComparison.Ordinal)) {
                    _stage = phase;
                    if (phase == "Compiling") {
                        _projects = 0;
                    }
                    break;
                }
            }
            if (_stage == "Compiling" && line.Contains(" -> ", StringComparison.Ordinal) && line.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)) {
                _projects++;
            }
            _line = line.Length > 240 ? line[..240] + "..." : line;
        }
    }

    internal (string Button, string Detail) Snapshot(TimeSpan elapsed) {
        lock (_gate) {
            var time = $"{(int)elapsed.TotalMinutes}:{elapsed.Seconds:00}";
            var projects = _stage == "Compiling" ? $" ({_projects} project outputs)" : "";
            return ($"{_stage} {time}", $"{_stage}{projects} | elapsed {time} | {_line}");
        }
    }
}
