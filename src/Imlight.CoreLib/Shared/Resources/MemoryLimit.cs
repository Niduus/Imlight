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

#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Imlight.CoreLib.Shared.Resources;

/// <summary>
/// A memory limit a program puts on itself ([Memory] ServerLimitMB and AhziaelLimitMB in Imlight.ini), changeable while it
/// runs. Two locks work together:
/// - Windows holds the program (and, for the server, the programs it starts: the player database and the helpers) in a
///   "job" that is never let past the limit, whatever happens.
/// - .NET's own clean-up is told to keep the program's objects under a share of the limit, so it cleans up harder as the
///   limit comes near, long before Windows has to say no.
/// Shared by the server and Ahziael (linked into Imlight.Setup), so it uses nothing else of the server.
/// </summary>
internal static class MemoryLimit {

    /// <summary>The share of the limit .NET's clean-up keeps the program's own objects under; the rest is for the program's
    /// code, threads and pictures, and for the programs it started.</summary>
    internal const double OBJECTS_SHARE = 0.75;

    private static readonly object s_lock = new();
    private static IntPtr s_job;
    private static long s_appliedMb = -1;
    private static long s_waitingMb = -1;

    /// <summary>The limit in use now in MB (0 when there is none).</summary>
    internal static long LimitMb { get; private set; }

    /// <summary>
    /// Puts the limit on this program, or takes it off (0 or less). <paramref name="withChildren"/>: the programs this one
    /// starts count toward the same limit (the server); otherwise they leave it (Ahziael, which starts the server). Only
    /// programs started after the limit first went on count (the server's are, when it is set before the server starts).
    /// Returns what happened in plain words, or null when nothing changed.
    /// </summary>
    internal static string? Apply(long limitMb, long smallestMb, bool withChildren) {
        if (limitMb > 0 && limitMb < smallestMb) {
            limitMb = smallestMb;
        }

        if (limitMb < 0) {
            limitMb = 0;
        }

        lock (s_lock) {
            if (limitMb == s_appliedMb) {
                return null;
            }

            // Never set a limit below what the program already uses: Windows would refuse its next bit of memory at once.
            // It goes on when the use is under it (a restart, or the clean-up near the limit).
            if (limitMb > 0) {
                var inUse = FamilyBytes() / 1048576;
                if (inUse > limitMb * 0.95) {
                    // Said once; looked at again on every check.
                    if (s_waitingMb == limitMb) {
                        return null;
                    }

                    s_waitingMb = limitMb;

                    return $"The memory limit of {limitMb} MB waits: {inUse} MB is in use now. It starts when the use drops under it, or at the next start.";
                }
            }

            s_waitingMb = -1;
            var objectsOk = SetObjectsLimit(limitMb);
            var windowsOk = !OperatingSystem.IsWindows() || SetWindowsLimit(limitMb, withChildren);
            s_appliedMb = limitMb;
            LimitMb = limitMb;

            if (limitMb == 0) {
                return "No memory limit: the program uses what it needs.";
            }

            return $"Memory limit {limitMb} MB is on" + (windowsOk ? "" : " (Windows did not take its part, so only .NET's clean-up keeps to it)")
                   + (objectsOk ? "." : "; .NET's clean-up could not take it this time.");
        }
    }

    /// <summary>
    /// The memory this program uses now, with the programs in its limit (the server's database and helpers): what Windows
    /// counts against the limit.
    /// </summary>
    internal static long FamilyBytes() {
        long total = 0;
        foreach (var id in FamilyIds()) {
            try {
                using var process = Process.GetProcessById(id);
                total += process.PrivateMemorySize64;
            }
            catch {
                // Gone already.
            }
        }

        return total;
    }

    /// <summary>How full the limit is (0 to 1 and over), or 0 when there is no limit.</summary>
    internal static double Fullness() => LimitMb <= 0 ? 0 : FamilyBytes() / (LimitMb * 1048576.0);

    private static List<int> FamilyIds() {
        var ids = new List<int>();
        if (OperatingSystem.IsWindows() && s_job != IntPtr.Zero) {
            try {
                // JobObjectBasicProcessIdList: two counts, then the ids.
                const int MAX = 64;
                var size = (2 * sizeof(uint)) + (MAX * IntPtr.Size);
                var buffer = Marshal.AllocHGlobal(size);
                try {
                    Marshal.WriteInt32(buffer, MAX);
                    if (QueryInformationJobObject(s_job, JOB_OBJECT_BASIC_PROCESS_ID_LIST, buffer, (uint) size, IntPtr.Zero)) {
                        var count = Math.Min(MAX, Marshal.ReadInt32(buffer, sizeof(uint)));
                        for (var i = 0; i < count; i++) {
                            ids.Add((int) Marshal.ReadIntPtr(buffer, (2 * sizeof(uint)) + (i * IntPtr.Size)));
                        }
                    }
                }
                finally {
                    Marshal.FreeHGlobal(buffer);
                }
            }
            catch {
                ids.Clear();
            }
        }

        if (ids.Count == 0) {
            ids.Add(Environment.ProcessId);
        }

        return ids;
    }

    private static bool SetObjectsLimit(long limitMb) {
        try {
            // .NET 8 and later read this again on RefreshMemoryLimit, so the limit changes while the program runs.
            AppContext.SetData("GCHeapHardLimit", limitMb > 0 ? (ulong) (limitMb * OBJECTS_SHARE * 1048576) : 0UL);
            GC.RefreshMemoryLimit();

            return true;
        }
        catch {
            return false;
        }
    }

    private static bool SetWindowsLimit(long limitMb, bool withChildren) {
        try {
            // No limit and none before: nothing to hold the program in.
            if (s_job == IntPtr.Zero && limitMb <= 0) {
                return true;
            }

            if (s_job == IntPtr.Zero) {
                var job = CreateJobObject(IntPtr.Zero, null);
                if (job == IntPtr.Zero) {
                    return false;
                }

                if (!SetLimits(job, 0, withChildren) || !AssignProcessToJobObject(job, Process.GetCurrentProcess().Handle)) {
                    CloseHandle(job);

                    return false;
                }

                // Kept open for the life of the program; closing it would not end the program (no kill-on-close).
                s_job = job;
            }

            return SetLimits(s_job, limitMb, withChildren);
        }
        catch {
            return false;
        }
    }

    private static bool SetLimits(IntPtr job, long limitMb, bool withChildren) {
        var info = new JOBOBJECT_EXTENDED_LIMIT_INFORMATION();
        // Ahziael's own limit is for Ahziael alone: the server and the game it starts leave its job.
        uint flags = withChildren ? 0 : JOB_OBJECT_LIMIT_SILENT_BREAKAWAY_OK;
        if (limitMb > 0) {
            var bytes = (UIntPtr) (ulong) (limitMb * 1048576);
            if (withChildren) {
                flags |= JOB_OBJECT_LIMIT_JOB_MEMORY;
                info.JobMemoryLimit = bytes;
            }
            else {
                flags |= JOB_OBJECT_LIMIT_PROCESS_MEMORY;
                info.ProcessMemoryLimit = bytes;
            }
        }

        info.BasicLimitInformation.LimitFlags = flags;

        return SetInformationJobObject(job, JOB_OBJECT_EXTENDED_LIMIT_INFORMATION_CLASS, ref info, (uint) Marshal.SizeOf<JOBOBJECT_EXTENDED_LIMIT_INFORMATION>());
    }

    // ---------------------------------------------------------------------
    // Windows
    // ---------------------------------------------------------------------

    private const int JOB_OBJECT_BASIC_PROCESS_ID_LIST = 3;
    private const int JOB_OBJECT_EXTENDED_LIMIT_INFORMATION_CLASS = 9;
    private const uint JOB_OBJECT_LIMIT_PROCESS_MEMORY = 0x100;
    private const uint JOB_OBJECT_LIMIT_JOB_MEMORY = 0x200;
    private const uint JOB_OBJECT_LIMIT_SILENT_BREAKAWAY_OK = 0x1000;

    [StructLayout(LayoutKind.Sequential)]
    private struct JOBOBJECT_BASIC_LIMIT_INFORMATION {
        public long PerProcessUserTimeLimit;
        public long PerJobUserTimeLimit;
        public uint LimitFlags;
        public UIntPtr MinimumWorkingSetSize;
        public UIntPtr MaximumWorkingSetSize;
        public uint ActiveProcessLimit;
        public UIntPtr Affinity;
        public uint PriorityClass;
        public uint SchedulingClass;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IO_COUNTERS {
        public ulong ReadOperationCount;
        public ulong WriteOperationCount;
        public ulong OtherOperationCount;
        public ulong ReadTransferCount;
        public ulong WriteTransferCount;
        public ulong OtherTransferCount;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct JOBOBJECT_EXTENDED_LIMIT_INFORMATION {
        public JOBOBJECT_BASIC_LIMIT_INFORMATION BasicLimitInformation;
        public IO_COUNTERS IoInfo;
        public UIntPtr ProcessMemoryLimit;
        public UIntPtr JobMemoryLimit;
        public UIntPtr PeakProcessMemoryUsed;
        public UIntPtr PeakJobMemoryUsed;
    }

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateJobObject(IntPtr attributes, string? name);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetInformationJobObject(IntPtr job, int infoClass, ref JOBOBJECT_EXTENDED_LIMIT_INFORMATION info, uint length);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool QueryInformationJobObject(IntPtr job, int infoClass, IntPtr info, uint length, IntPtr returnLength);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr handle);

}
