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
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;

namespace Imlight.Setup;

/// <summary>
/// The check that a game window plays on this PC's own server, before the AI may click or type in it. It looks only at
/// the game's network links (Windows' own list of which program talks to which address), never at the game's memory or
/// files. A game passes only when it has at least one link to the server's login or game port on an address that is
/// this PC's own (or the address set as the server's public one), and no link at all to any other address. Anything
/// else, including not being able to read the list, is a fail: the caller then shuts the whole connector off.
/// </summary>
internal static class AiOwnServer {

    internal sealed record Result(bool Own, bool NoLinksYet, string Why);

    /// <summary>The ports the server listens on, from its Imlight.ini (the shipped defaults when the file is missing).</summary>
    private static HashSet<int> ServerPorts(string installFolder) {
        var ports = new HashSet<int>();
        try {
            var ini = InstalledCommands.ConfigFile(installFolder);
            foreach (var (section, key, fallback) in new[] { ("Login Server", "LoginServerPort", 12000), ("Game Server", "GameServerPort", 12333) }) {
                ports.Add(int.TryParse(IniFile.Get(ini, section, key), out var p) && p is > 0 and < 65536 ? p : fallback);
            }
        }
        catch (Exception) {
            ports.Add(12000);
            ports.Add(12333);
        }

        return ports;
    }

    /// <summary>This PC's own addresses, and the server's public address when one is set.</summary>
    private static HashSet<IPAddress> OwnAddresses(string installFolder) {
        var own = new HashSet<IPAddress> { IPAddress.Loopback, IPAddress.IPv6Loopback };
        try {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces()) {
                foreach (var a in nic.GetIPProperties().UnicastAddresses) {
                    own.Add(a.Address.IsIPv4MappedToIPv6 ? a.Address.MapToIPv4() : a.Address);
                }
            }
        }
        catch (Exception) {
            // Only loopback then: stricter, never looser.
        }

        try {
            var ini = InstalledCommands.ConfigFile(installFolder);
            var publicAddress = (IniFile.Get(ini, "Game Server", "PublicAddress") ?? "").Trim();
            if (publicAddress.Length > 0) {
                if (IPAddress.TryParse(publicAddress, out var ip)) {
                    own.Add(ip);
                }
                else {
                    foreach (var resolved in Dns.GetHostAddresses(publicAddress)) {
                        own.Add(resolved);
                    }
                }
            }
        }
        catch (Exception) {
            // No public address: this PC's own only.
        }

        return own;
    }

    private static bool IsOwn(IPAddress address, HashSet<IPAddress> own)
        => IPAddress.IsLoopback(address) || own.Contains(address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address);

    /// <summary>Checks the game program with this process id.</summary>
    internal static Result Check(string installFolder, int processId) {
        if (!OperatingSystem.IsWindows()) {
            return new Result(false, false, "the check only works on Windows");
        }

        List<(IPAddress Address, int Port, uint State)> links;
        try {
            links = Links((uint) processId);
        }
        catch (Exception ex) {
            return new Result(false, false, "Windows' list of network links couldn't be read (" + ex.Message + ")");
        }

        var own = OwnAddresses(installFolder);
        var ports = ServerPorts(installFolder);
        var live = links.Where(l => l.State is Native.ESTABLISHED or Native.SYN_SENT or Native.SYN_RCVD).ToList();
        foreach (var link in live) {
            if (!IsOwn(link.Address, own)) {
                // Never name the address: only that it isn't this PC's server.
                return new Result(false, false, "the game is linked to a server that isn't yours");
            }
        }

        if (live.Count == 0) {
            return new Result(false, true, "the game has no link to any server yet");
        }

        if (!live.Any(l => ports.Contains(l.Port))) {
            return new Result(false, false, "the game isn't linked to your server's login or game port");
        }

        return new Result(true, false, "the game plays on your own server");
    }

    // ---------------------------------------------------------------------
    // Windows' table of TCP links with the program that owns each one
    // ---------------------------------------------------------------------

    private static List<(IPAddress Address, int Port, uint State)> Links(uint pid) {
        var found = new List<(IPAddress, int, uint)>();
        Read(Native.AF_INET, rowSize: 24, row => {
            // MIB_TCPROW_OWNER_PID: state, local addr, local port, remote addr, remote port, pid.
            var state = (uint) Marshal.ReadInt32(row, 0);
            var remote = new IPAddress(BitConverter.GetBytes(Marshal.ReadInt32(row, 12)));
            var port = PortOf(Marshal.ReadInt32(row, 16));
            var owner = (uint) Marshal.ReadInt32(row, 20);
            if (owner == pid) {
                found.Add((remote, port, state));
            }
        });
        Read(Native.AF_INET6, rowSize: 56, row => {
            // MIB_TCP6ROW_OWNER_PID: local addr[16], scope, local port, remote addr[16], scope, remote port, state, pid.
            var bytes = new byte[16];
            Marshal.Copy(row + 24, bytes, 0, 16);
            var remote = new IPAddress(bytes);
            var port = PortOf(Marshal.ReadInt32(row, 44));
            var state = (uint) Marshal.ReadInt32(row, 48);
            var owner = (uint) Marshal.ReadInt32(row, 52);
            if (owner == pid) {
                found.Add((remote, port, state));
            }
        });

        return found;
    }

    private static int PortOf(int raw) => ((raw & 0xFF) << 8) | ((raw >> 8) & 0xFF);

    private static void Read(int family, int rowSize, Action<IntPtr> each) {
        var size = 0;
        Native.GetExtendedTcpTable(IntPtr.Zero, ref size, false, family, Native.TCP_TABLE_OWNER_PID_ALL, 0);
        for (var attempt = 0; attempt < 4; attempt++) {
            var buffer = Marshal.AllocHGlobal(Math.Max(size, 4));
            try {
                var result = Native.GetExtendedTcpTable(buffer, ref size, false, family, Native.TCP_TABLE_OWNER_PID_ALL, 0);
                if (result == Native.ERROR_INSUFFICIENT_BUFFER) {
                    continue;
                }

                if (result != 0) {
                    throw new InvalidOperationException($"error {result}");
                }

                var count = Marshal.ReadInt32(buffer);
                for (var i = 0; i < count; i++) {
                    each(buffer + 4 + (i * rowSize));
                }

                return;
            }
            finally {
                Marshal.FreeHGlobal(buffer);
            }
        }

        throw new InvalidOperationException("the list kept growing");
    }

    private static class Native {
        internal const int AF_INET = 2;
        internal const int AF_INET6 = 23;
        internal const int TCP_TABLE_OWNER_PID_ALL = 5;
        internal const uint ERROR_INSUFFICIENT_BUFFER = 122;
        internal const uint SYN_SENT = 3;
        internal const uint SYN_RCVD = 4;
        internal const uint ESTABLISHED = 5;

        [DllImport("iphlpapi.dll", SetLastError = true)]
        internal static extern uint GetExtendedTcpTable(IntPtr table, ref int size, bool sort, int family, int tableClass, uint reserved);
    }
}
#endif
