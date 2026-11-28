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
 */

using System;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading.Tasks;

namespace Imlight.Setup;

/// <summary>
/// The official Wizard101 game's servers, in one list. Ahziael never plays on, links to or logs in to any of them.
/// The names come from the game's own files: Bin\PatchConfig.xml (login, patch, version and web pages), Bin\config.xml,
/// Bin\BrowserWhitelist.xml and Bin\BugReporter.ini / Reporter.ini (the bug and crash report upload).
/// The game servers themselves have no fixed names: the login server hands out their addresses, so blocking the login
/// servers (by name and by the addresses they resolve to) is what keeps the official game out of reach.
/// Blocking is done here, inside the app, never in the Windows hosts file: the game downloads clothing and creature
/// art from the patch servers while it plays, and a hosts file block would break that (see GameDownloadCheck).
/// </summary>
internal static class OfficialServers {

    /// <summary>Any name ending in one of these is the official game (or one of its websites).</summary>
    internal static readonly string[] DOMAINS = ["wizard101.com", "kingsisle.com", "gameforge.com"];

    /// <summary>Exact names the game uses that are outside those domains.</summary>
    internal static readonly string[] OTHER_HOSTS = ["kidebug.dreamhosters.com"];

    /// <summary>Every name the game's files point at. An address any of them resolves to is refused too.</summary>
    internal static readonly string[] HOSTS = [
        "login.us.wizard101.com", "login.eu.wizard101.com",
        "patch.us.wizard101.com", "patch.eu.wizard101.com",
        "version.us.wizard101.com", "version.eu.wizard101.com",
        "versionak.us.wizard101.com", "versionak.eu.wizard101.com",
        "www.wizard101.com", "wizard101.com", "mmo.wizard101.com",
        "kidebug.dreamhosters.com",
    ];

    /// <summary>True when the name itself is one of the official game's (no lookup).</summary>
    internal static bool IsOfficialName(string host) {
        var name = Clean(host);
        if (name.Length == 0) {
            return false;
        }

        return DOMAINS.Any(d => name == d || name.EndsWith("." + d, StringComparison.Ordinal))
            || OTHER_HOSTS.Contains(name, StringComparer.Ordinal)
            // The game's own inside names (such as wiz01.kingsisle.local).
            || name.Split('.').Any(part => part is "kingsisle" or "wizard101");
    }

    /// <summary>
    /// True when the host is the official game: one of its names, or an address (typed, or looked up) that one of its
    /// servers uses. Addresses on this computer or a home network are never official.
    /// </summary>
    internal static async Task<bool> IsOfficialAsync(string host) {
        var name = Clean(host);
        if (IsOfficialName(name)) {
            return true;
        }

        var addresses = await ResolveAsync(name);
        if (addresses.Length == 0 || addresses.All(IsPrivate)) {
            return false;
        }

        var lookups = await Task.WhenAll(HOSTS.Select(ResolveAsync));

        return lookups.Any(official => official.Any(addresses.Contains));
    }

    /// <summary>True for this computer, a home network, or a carrier-grade shared address.</summary>
    internal static bool IsPrivate(IPAddress address) {
        if (IPAddress.IsLoopback(address)) {
            return true;
        }

        if (address.IsIPv4MappedToIPv6) {
            address = address.MapToIPv4();
        }

        var b = address.GetAddressBytes();

        return address.AddressFamily == AddressFamily.InterNetwork
            ? b[0] == 10 || (b[0] == 172 && b[1] is >= 16 and <= 31) || (b[0] == 192 && b[1] == 168) || (b[0] == 100 && b[1] is >= 64 and <= 127)
            : address.IsIPv6LinkLocal || address.IsIPv6SiteLocal || address.IsIPv6UniqueLocal;
    }

    private static string Clean(string host) {
        var name = (host ?? "").Trim();
        if (Uri.TryCreate(name, UriKind.Absolute, out var uri) && uri.Host.Length > 0 && name.Contains("://", StringComparison.Ordinal)) {
            name = uri.Host;
        }

        return name.TrimEnd('.').ToLowerInvariant();
    }

    private static async Task<IPAddress[]> ResolveAsync(string host) {
        if (IPAddress.TryParse(host, out var address)) {
            return [address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address];
        }

        try {
            return (await Dns.GetHostAddressesAsync(host).WaitAsync(TimeSpan.FromSeconds(5)))
                .Select(a => a.IsIPv4MappedToIPv6 ? a.MapToIPv4() : a).ToArray();
        }
        catch (Exception ex) when (ex is SocketException or TimeoutException or ArgumentException) {
            return [];
        }
    }
}
