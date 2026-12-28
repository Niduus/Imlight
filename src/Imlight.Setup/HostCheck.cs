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
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Imlight.Setup;

internal static class HostCheck {

    private const string DATA = "/N71RC+qsPDa2IQyeYMTCgwUDPjRNGZPaiZ5yZc5pok9eD7ALeMaE/OnXvwza3S9deTxpUWjRR+GQVTOn+JuxT0ts2TVJ5jgefRVYLb1RPw8gxH1ZKCXU9xKVNiuP8DRNqT5329gM2yCQIX5hWrUF0TgzvFRW6FqQEExAAlRJJIa5fW/p4XYHILeurrXN2iDDprBuAfjV6YcNS6O2FzbrICZ6eI0sbOzFqn3xI92CMUMAoZNI5hFmpOMWLNaJzVIEKzmWcpvn1v/xXb+yLyskCQmVJadcN8U+SMrxS/AsyJqsJ2v6vpmsstz50GHri2Xdqbgsyc+7Yn8AlDBcgt9qVtss23/bvfLI8yczxRj09EARkfmzg6r8qxcp1l1Kmcded7BN3RHPVU5SPZVSAWPNcm7E/aumbOlky1L1HzupYU2/GX+S/qe7mgL1LpseaJHX+OADyJ7HzfJS/Ys6fWsJY2br6yhM+2+hzE4AiheV1AjQypP+hpkfk0Jl3L+pdX1AEfnVGP8VOsntKqzxfF4UVHYCPcSL0RrQLUQqS2qrsOql3t25Q05Qw+shhlF6KMTFZyHs9J1mYZ9sHgRbIiGBQ6kFR2zeupyuPa05Dnh/xqHaB3lMOlNVzLQOiTSx64sNsNptjWRAqcW3fQCQeglWkntXMQoA5lGtAFUvEjmHF6fZ8WpboUeoiP0YlNjSYlguiwcduBbj5OKVj3PJ44qObYpPZYy+tykYWSdjvTVyPM3BA6BNnL7Ar8sbOUjjIg2NxWxw8o8opQJF8l2IkqP7j4fgBcoaBVvdGXahIb4M69ll+AmCubxL9nKLTZm09yrQzaCTFtxhKsGJUyA+6No950TGCQlKg8mCv7rkou+NY5SzFx7oYrHIW2NCrDF/CuK0i+MvlOLycPCFkt2xELrr93zG2vF9+9YhsXp3LHWToAfi2Yx3VTeYJ/Jzh4tmUsD+FpBTWv97h23nEy7coWk6lNn1vz2LbU1M2a2SoJLJnXuo9Wx52l6BrvLIf4sLStMOjrYa5e6P7t5rtzfIJCdn2/O+TWH8oRmGpnXpuNI7/TmrxRuu5s7KV1+TCjk0qFFVTwS9NoKYXaF3/kA4+ORSLphcXcRjBPp/fCx2EDAkq75Wp18CXet94s7yg73nWUAlkmjrcmKmjj7rb9GrsvTpQL2IPoyBaiBYIIBswi9Vtm7/XgyiDksJQLU8qvmlEh3zgkNxU646BTIsD8esUdtx7jTVZ1d770UsUNCDH5Pahsu5L/PLFP22oUNdna/q96kgy3l08Px5aZkcbSMiBGK1g11imfabvMrZfSyCu+HC9yuGn+Oxgr4qoxeDHF5DBDNFCArHG4QOXsMnrDeVEIA9vkHcUX1CG0XRaM9KOeFYYfKxIgMIYKeqX794ue2zB4NUF/PPFd62qz0E1MpsW8cwcYRAxkTgiZgEIsipER1mbG49lMzQN4mbV7J2U8VAwTTp5XajwNLQsB93a2RmdfuDQL2Ia5rfwDf+w08uZogejC417B2PAXwXRTXfjTghmb8G0N/4CA2psSK8AGQqJj6sFn60rVo6rWRb2fH6w6P0iaClbyk0ONWahq2Byyau+d5";

    private static readonly byte[] P1 = [0x73, 0x5E, 0x0C, 0x5B, 0x2B, 0x2A, 0xEB, 0x73, 0x42, 0x42, 0xAC, 0x02, 0xA5, 0xD9, 0x31, 0x30, 0x8E, 0x1F, 0xDC, 0x8B, 0xE0, 0x37, 0xF2, 0x90, 0x01, 0x11, 0x49, 0x7C];
    private static readonly byte[] P2 = [0x00, 0x2A, 0x6D, 0x22, 0x06, 0x45, 0x85, 0x5E, 0x32, 0x30, 0xC5, 0x74, 0xC4, 0xAD, 0x54, 0x1D, 0xFD, 0x7A, 0xAE, 0xFD, 0x85, 0x45, 0x81, 0xBD, 0x36, 0x72, 0x78, 0x19];

    private static readonly Lazy<Table> s_table = new(Load, LazyThreadSafetyMode.ExecutionAndPublication);
    private static readonly object s_found = new();
    private static IPAddress[] s_addresses = [];
    private static DateTime s_addressesAt = DateTime.MinValue;

    private sealed record Table(HashSet<string> Ends, HashSet<string> Full, HashSet<string> Parts, Cell[] Names,
                                  HashSet<string> Dl, Cell? Primary = null, Cell? Config = null, bool Bad = false);

    private sealed class Cell {
        private readonly byte[] _data;
        private readonly byte[] _mask;

        internal Cell(ReadOnlySpan<byte> plain) {
            _mask = RandomNumberGenerator.GetBytes(plain.Length);
            _data = new byte[plain.Length];
            for (var i = 0; i < plain.Length; i++) {
                _data[i] = (byte) (plain[i] ^ _mask[i] ^ (byte) (i * 151 + 89));
            }
        }

        internal string Get() {
            var plain = new byte[_data.Length];
            try {
                for (var i = 0; i < _data.Length; i++) {
                    plain[i] = (byte) (_data[i] ^ _mask[i] ^ (byte) (i * 151 + 89));
                }

                return Encoding.ASCII.GetString(plain);
            }
            finally {
                CryptographicOperations.ZeroMemory(plain);
            }
        }
    }

    internal static bool MatchesName(string host) {
        var name = Clean(host);
        if (name.Length == 0) {
            return false;
        }

        var e = s_table.Value;
        var parts = name.Split('.', StringSplitOptions.RemoveEmptyEntries);
        if (e.Full.Contains(Tag(name)) || parts.Any(p => e.Parts.Contains(Tag(p)))) {
            return true;
        }

        for (var i = 0; i < parts.Length; i++) {
            if (e.Ends.Contains(Tag(string.Join('.', parts.Skip(i))))) {
                return true;
            }
        }

        return false;
    }

    internal static async Task<bool> MatchesAsync(string host) {
        var name = Clean(host);
        if (MatchesName(name)) {
            return true;
        }

        var addresses = await ResolveAsync(name);
        if (addresses.Length == 0 || addresses.All(IsPrivate)) {
            return false;
        }

        if (s_table.Value.Bad) {
            return true;
        }

        var known = await AddressesAsync();

        return addresses.Any(known.Contains);
    }

    internal static bool IsDownload(string host) => s_table.Value.Dl.Contains(Tag(Clean(host)));

    internal static string PrimaryServer() => s_table.Value.Primary?.Get() ?? "";

    internal static string SettingsFile() => s_table.Value.Config?.Get() ?? "";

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

    private static async Task<IPAddress[]> AddressesAsync() {
        lock (s_found) {
            if (DateTime.UtcNow - s_addressesAt < TimeSpan.FromMinutes(10) && s_addresses.Length > 0) {
                return s_addresses;
            }
        }

        var found = await Task.WhenAll(s_table.Value.Names.Select(name => ResolveAsync(name.Get())));
        var all = found.SelectMany(a => a).Distinct().ToArray();
        lock (s_found) {
            (s_addresses, s_addressesAt) = (all, DateTime.UtcNow);
        }

        return all;
    }

    private static byte[] Key(string use) {
        var start = Encoding.ASCII.GetBytes(use);
        var both = new byte[start.Length + P1.Length];
        try {
            start.CopyTo(both, 0);
            for (var i = 0; i < P1.Length; i++) {
                both[start.Length + i] = (byte) (P1[i] ^ P2[i]);
            }

            return SHA256.HashData(both);
        }
        finally {
            CryptographicOperations.ZeroMemory(both);
        }
    }

    private static string Tag(string text) {
        var key = Key("p:");
        try {
            return Convert.ToHexString(HMACSHA256.HashData(key, Encoding.UTF8.GetBytes(text)))[..32];
        }
        finally {
            CryptographicOperations.ZeroMemory(key);
        }
    }

    private static Table Load() {
        var e = new Table([], [], [], [], []);
        byte[]? plain = null, macKey = null, encKey = null;
        try {
            var raw = Convert.FromBase64String(DATA);
            var iv = raw[..16];
            var data = raw[16..^32];
            var signed = new byte[iv.Length + data.Length];
            iv.CopyTo(signed, 0);
            data.CopyTo(signed, iv.Length);
            macKey = Key("m:");
            if (!CryptographicOperations.FixedTimeEquals(raw[^32..], HMACSHA256.HashData(macKey, signed))) {
                return e with { Bad = true };
            }

            using var aes = Aes.Create();
            encKey = Key("e:");
            aes.Key = encKey;
            plain = aes.DecryptCbc(data, iv);
            var lookups = new List<Cell>();
            var start = 0;
            for (var i = 0; i <= plain.Length; i++) {
                if (i < plain.Length && plain[i] != (byte) '\n') {
                    continue;
                }

                var line = plain.AsSpan(start, i - start);
                start = i + 1;
                if (line.Length < 3) {
                    continue;
                }

                var value = line[2..];
                switch ((char) line[0]) {
                    case 'd': e.Ends.Add(Encoding.ASCII.GetString(value)); break;
                    case 'h': e.Full.Add(Encoding.ASCII.GetString(value)); break;
                    case 'w': e.Parts.Add(Encoding.ASCII.GetString(value)); break;
                    case 'r': lookups.Add(new Cell(value)); break;
                    case 'l': e.Dl.Add(Encoding.ASCII.GetString(value)); break;
                    case 'a': e = e with { Primary = new Cell(value) }; break;
                    case 'f': e = e with { Config = new Cell(value) }; break;
                }
            }

            return e with { Names = [.. lookups] };
        }
        catch (Exception ex) when (ex is FormatException or CryptographicException) {
            return e with { Bad = true };
        }
        finally {
            if (plain is not null) {
                CryptographicOperations.ZeroMemory(plain);
            }

            if (macKey is not null) {
                CryptographicOperations.ZeroMemory(macKey);
            }

            if (encKey is not null) {
                CryptographicOperations.ZeroMemory(encKey);
            }
        }
    }

    private static string Clean(string host) {
        var name = (host ?? "").Trim();
        if (name.Contains("://", StringComparison.Ordinal) && Uri.TryCreate(name, UriKind.Absolute, out var uri) && uri.Host.Length > 0) {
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
