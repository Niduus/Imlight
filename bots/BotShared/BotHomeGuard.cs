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
 *
 */

using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using Imlight.Common;

namespace Imlight.CoreLib.Game.BotShared;

/// <summary>
/// The bots stay home. Every bot (Ultimus, the TCO7, the Kitharas Family, True Form, Zoom, the Quest Team, the Bot Players)
/// plays only inside an Imlight server, through the server's own pretend game (headless sessions,
/// Shared/Networking/Server). None of them has a network client, a login to a game's login server or a way to reach the
/// official game. This guard keeps it that way and fails closed: when anything about the place they were started in does
/// not look like Niduus's own Imlight server, no bot starts, no mini server runs, and the reason is written to the log and
/// to logs/bots/home-guard.txt. The CI check tools/bots-home-check/check.ps1 stops a change that would give the bots a way
/// out from being merged or published.
/// </summary>
internal static class BotHomeGuard {

    private const string DATA = "vLWrP7EAmBCRkA6Rg4GprXlvDq1N31sefizORAMiPkec7kMkZTXXvbJ0t9khyVrfKsE9scU47MiDXJsZ6f6IgwX7w5Vdz9F40sYWxATVsESvYgLNlRDMOjHqtSlclEbB//FGvCdFONjWw2W4f9OMv1Xybthx9ksnOq+7usEJiciRfaTL3L2sp4GGc5x14nZVWLztSJO5xhputAiQY4+AtyEvVE2X1ei8+J7p/w4RTcgAoGdw+g3JYvJ9/Yr5iS73kmgWVRwIqbObiDkResRThlIBzxVkFbPuaiYeF9xMpZfEZNeRAZarbKSgwtSfpG9GJqMZaify2LzUeObvUWoxj+qNKSIazSu660d4Wfj/A1x5Jyb5zs8TudMJ4IW1rjJqnm6BFGD1VzB2a8zE/avSvj5bRI8tTs45swwchieMtavMLfoJec7l5H2QM8KU2QNzvtJIXlbFPnQ1bZCSgCEBlRVA3zMCG/58yjXpwdcjdxAd4HxNIIn1TN+4uCGs/E9u5U0AvJQfTkzDicb4ElD3Rx7RsIlJ29N/YSIkUVQnahBGnC0/eVMlR7BnA/mziSXJXUPc2Qd4ZkkWniIb38gh43kWwWMPZEAEmb2URq77X1tiF7SfGf0o5FrHslb8UrLGL2wPJbb4LZCxPALJjssIq8QrRkqEpQ9qhJTKSjN/jOzHRtOviWgyWBOsZA2ZvxW/5JpZoowOwNOvo+Hkx0DSsKW4HE+IUNK6GNGTNTwkkYiCHw/as+Ads0YP+42la9bHnlQlyIenxmCOeD3eVoAPlBKab3ORNRzJwm1jdplbashxhkGvXviYwzGn4eO776pVYR1pHXHMiFYfjrx23z5AogDYntuYnQLtY8yv7RgIZ74=";
    private static readonly byte[] P1 = { 0x73, 0x5E, 0x0C, 0x5B, 0x2B, 0x2A, 0xEB, 0x73, 0x42, 0x42, 0xAC, 0x02, 0xA5, 0xD9, 0x31, 0x30, 0x8E, 0x1F, 0xDC, 0x8B, 0xE0, 0x37, 0xF2, 0x90, 0x01, 0x11, 0x49, 0x7C };
    private static readonly byte[] P2 = { 0x00, 0x2A, 0x6D, 0x22, 0x06, 0x45, 0x85, 0x5E, 0x32, 0x30, 0xC5, 0x74, 0xC4, 0xAD, 0x54, 0x1D, 0xFD, 0x7A, 0xAE, 0xFD, 0x85, 0x45, 0x81, 0xBD, 0x36, 0x72, 0x78, 0x19 };
    private static readonly Lazy<(HashSet<string> Ends, HashSet<string> Full, HashSet<string> Parts)?> s_table = new(LoadTable);

    // The settings that say where Imlight's own servers are.
    private static readonly string[] ADDRESS_SETTINGS = [
        "Game Server.GameServerIP", "Game Server.PublicAddress", "Patch Server.PatchServerInternalUrl",
        "Login Server.LoginServerAddress", "Login Server.PublicAddress",
    ];

    private static readonly object s_lock = new();
    private static bool? s_ok;
    private static string s_why = "";

    /// <summary>True only inside an Imlight server (or one of its own bot mini servers). Checked once, then remembered.</summary>
    internal static bool Home {
        get {
            lock (s_lock) {
                if (s_ok is { } known) {
                    return known;
                }

                var why = new List<string>();
                try {
                    Check(why);
                }
                catch (Exception ex) {
                    why.Add("the check itself failed (" + ex.Message + "), so the bots stay off");
                }

                s_ok = why.Count == 0;
                s_why = string.Join("; ", why);
                if (!s_ok.Value) {
                    Locked();
                }

                return s_ok.Value;
            }
        }
    }

    /// <summary>Why the bots were kept off ("" when they may run).</summary>
    internal static string Why => s_why;

    private static void Check(List<string> why) {
        // 1. The program that loaded the bots is Imlight's own server (Imlight.Director, also used for the mini servers).
        var entry = Assembly.GetEntryAssembly()?.GetName().Name ?? "";
        if (!string.Equals(entry, "Imlight.Director", StringComparison.Ordinal)) {
            why.Add($"they were started by \"{(entry == "" ? "an unknown program" : entry)}\", not by the Imlight server");
        }

        // 2. Imlight's own settings file is there and names Imlight's own servers.
        var game = Setting("Game Server.GameServerName");
        var login = Setting("Login Server.LoginServerName");
        if (string.IsNullOrWhiteSpace(game) || string.IsNullOrWhiteSpace(login)) {
            why.Add("Imlight.ini has no Imlight game and login server in it");
        }

        // 3. None of the server's own addresses points at the official game.
        foreach (var key in ADDRESS_SETTINGS) {
            var value = Setting(key);
            if (Matches(value)) {
                why.Add($"{key} points at the official game ({value})");
            }
        }
    }

    /// <summary>True when the text matches.</summary>
    internal static bool Matches(string text) {
        if (string.IsNullOrWhiteSpace(text)) {
            return false;
        }

        if (s_table.Value is not { } list) {
            return true;
        }

        foreach (var token in System.Text.RegularExpressions.Regex.Split(text.ToLowerInvariant(), "[^a-z0-9.-]+")) {
            var parts = token.Split(new[] { '.' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0) {
                continue;
            }

            if (list.Full.Contains(Tag(string.Join(".", parts)))) {
                return true;
            }

            for (var i = 0; i < parts.Length; i++) {
                if (list.Parts.Contains(Tag(parts[i])) || list.Ends.Contains(Tag(string.Join(".", parts, i, parts.Length - i)))) {
                    return true;
                }
            }
        }

        return false;
    }

    private static byte[] Key(string use) {
        var start = System.Text.Encoding.ASCII.GetBytes(use);
        var both = new byte[start.Length + P1.Length];
        try {
            start.CopyTo(both, 0);
            for (var i = 0; i < P1.Length; i++) {
                both[start.Length + i] = (byte) (P1[i] ^ P2[i]);
            }

            return System.Security.Cryptography.SHA256.HashData(both);
        }
        finally {
            System.Security.Cryptography.CryptographicOperations.ZeroMemory(both);
        }
    }

    private static string Tag(string text)
        => Convert.ToHexString(System.Security.Cryptography.HMACSHA256.HashData(Key("p:"), System.Text.Encoding.UTF8.GetBytes(text))).Substring(0, 32);

    private static (HashSet<string> Ends, HashSet<string> Full, HashSet<string> Parts)? LoadTable() {
        try {
            var raw = Convert.FromBase64String(DATA);
            var iv = raw.AsSpan(0, 16).ToArray();
            var data = raw.AsSpan(16, raw.Length - 48).ToArray();
            var signed = new byte[16 + data.Length];
            iv.CopyTo(signed, 0);
            data.CopyTo(signed, 16);
            var mac = System.Security.Cryptography.HMACSHA256.HashData(Key("m:"), signed);
            if (!System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(mac, raw.AsSpan(raw.Length - 32))) {
                return null;
            }

            using var aes = System.Security.Cryptography.Aes.Create();
            var key = Key("e:");
            aes.Key = key;
            System.Security.Cryptography.CryptographicOperations.ZeroMemory(key);
            var plain = aes.DecryptCbc(data, iv);
            var text = System.Text.Encoding.UTF8.GetString(plain);
            System.Security.Cryptography.CryptographicOperations.ZeroMemory(plain);
            var list = (Ends: new HashSet<string>(), Full: new HashSet<string>(), Parts: new HashSet<string>());
            foreach (var line in text.Split('\n')) {
                if (line.Length < 3) {
                    continue;
                }

                (line[0] switch { 'd' => list.Ends, 'h' => list.Full, _ => list.Parts }).Add(line.Substring(2));
            }

            return list;
        }
        catch (Exception) {
            return null;
        }
    }

    private static string Setting(string key) {
        try {
            return ConfigurationManager.GetSetting(key) ?? "";
        }
        catch (Exception) {
            return "";
        }
    }

    private static void Locked() {
        var line = "BOTS LOCKED: the bots only play on your own Imlight server, and this does not look like one: " + s_why +
                   ". No bot was started.";
        try {
            Logger.Error("{0}", Logger.Args(line));
        }
        catch (Exception) {
            // The log may not be up in a program that is not the Imlight server: the file below still says why.
        }

        try {
            var folder = Path.GetFullPath(BotMistakes.FOLDER);
            Directory.CreateDirectory(folder);
            File.AppendAllText(Path.Combine(folder, "home-guard.txt"), $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {line}{Environment.NewLine}");
        }
        catch (Exception) {
            // Nothing more to do: the bots stay off either way.
        }
    }

}
