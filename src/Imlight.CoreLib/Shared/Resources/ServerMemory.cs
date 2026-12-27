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
using System.Runtime;
using Imlight.Common;
using Imlight.CoreLib.Game.Zone.Core;

namespace Imlight.CoreLib.Shared.Resources;

/// <summary>
/// The server's memory: its limit ([Memory] ServerLimitMB, changeable while it runs) and what it does near it.
/// Looked at every 5 seconds by ServerHealth.
/// - The limit covers the server with the programs it starts (the player database and the helpers): Windows never lets
///   them past it together (MemoryLimit).
/// - From 90% of the limit the server gives memory back: it lets go of the place files and shapes it keeps for speed (read
///   again when needed), places nobody is in close after a minute instead of [Memory] CloseEmptyPlacesMinutes (Zone), and
///   .NET's clean-up packs everything together and hands the free parts back to Windows. At most every 2 minutes.
/// </summary>
public static class ServerMemory {

    /// <summary>The smallest limit the server takes: under it, the game files and the first places alone would not fit.</summary>
    internal const long SMALLEST_LIMIT_MB = 2048;

    private const double TIGHT_FROM = 0.90;
    private const double EASY_UNDER = 0.80;
    private static readonly TimeSpan s_trimGap = TimeSpan.FromMinutes(2);
    private static readonly Stopwatch s_sinceTrim = new();

    /// <summary>The server is near its memory limit: places nobody is in close sooner (Zone).</summary>
    internal static bool Tight { get; private set; }

    /// <summary>How many minutes a place nobody is in stays loaded (0: always, as before).</summary>
    internal static int CloseEmptyPlacesMinutes => Tight ? 1 : Math.Max(0, ConfigurationManager.GetValue("Memory.CloseEmptyPlacesMinutes", 20));

    public static void Check() {
        try {
            var wanted = ConfigurationManager.GetValue("Memory.ServerLimitMB", 0L);
            var said = MemoryLimit.Apply(wanted, SMALLEST_LIMIT_MB, withChildren: true);
            if (said is not null) {
                Logger.Information("Memory: {0}", Logger.Args(said));
            }

            if (MemoryLimit.LimitMb <= 0) {
                Tight = false;
                // A limit set lower than the server uses now waits (MemoryLimit.Apply): give memory back to get under it.
                if (wanted > 0 && (!s_sinceTrim.IsRunning || s_sinceTrim.Elapsed >= s_trimGap)) {
                    s_sinceTrim.Restart();
                    GiveBack();
                }

                return;
            }

            var fullness = MemoryLimit.Fullness();
            if (fullness < EASY_UNDER) {
                if (Tight) {
                    Logger.Information("Memory: back under {0:0}% of the limit ({1} MB).", Logger.Args(EASY_UNDER * 100, MemoryLimit.LimitMb));
                }

                Tight = false;

                return;
            }

            if (fullness < TIGHT_FROM || (s_sinceTrim.IsRunning && s_sinceTrim.Elapsed < s_trimGap)) {
                return;
            }

            Tight = true;
            s_sinceTrim.Restart();
            var before = MemoryLimit.FamilyBytes() / 1048576;
            GiveBack();
            var after = MemoryLimit.FamilyBytes() / 1048576;
            Logger.Warning("Memory: the server came near its limit ({0} MB of {1} MB) and gave memory back: {2} MB now. "
                           + "Places nobody is in close after a minute until it is under {3:0}% again.",
                Logger.Args(before, MemoryLimit.LimitMb, after, EASY_UNDER * 100));
        }
        catch (Exception ex) {
            Logger.Warning("Memory: could not check the memory limit: {0}", Logger.Args(ex.Message));
        }
    }

    /// <summary>Lets go of everything kept only for speed and packs the rest together.</summary>
    private static void GiveBack() {
        ZoneDataFileCache.Clear();
        ZoneGround.Forget();
        ZoneNav.Forget();
        ZoneCollision.Forget();

        GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
    }

}
