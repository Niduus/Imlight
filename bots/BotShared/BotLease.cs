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
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json.Nodes;

namespace Imlight.CoreLib.Game.BotShared;

/// <summary>
/// The Hellhound lease: the bots play only while Hellhound keeps a fresh, signed lease in Server\bots\hellhound-lease.json.
/// </summary>
internal static class BotLease {

    internal const string FILE_NAME = "hellhound-lease.json";
    private const string FORMAT = "hellhound-lease/1";
    private const int STALE_MINUTES = 4;

    // The lease key's public half (ECDSA P-256, SubjectPublicKeyInfo, base64).
    internal const string PUBLIC_KEY = "MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAE7oi6kWDVlHG/KlHyhUK3xYyNMNpBSIYSBKv193ZxuV9BJgd5RJ5GMbeuKX05LW2Ej16VVNOPgw9L1YnSr94CjA==";

    private static string s_lastSig = "";
    private static long s_lastSeen;

    internal static string FilePath => Path.Combine(AppContext.BaseDirectory, "bots", FILE_NAME);

    /// <summary>True when a fresh, signed lease is there; why says what was found.</summary>
    internal static bool Fresh(out string why) => Fresh(FilePath, PUBLIC_KEY, DateTime.UtcNow, Environment.TickCount64, out why);

    internal static bool Fresh(string path, string publicKey, DateTime now, long ticks, out string why) {
        try {
            if (publicKey.Length == 0) {
                why = "the Hellhound lock is not set up yet (no lease key in the bots)";
                return false;
            }

            if (!File.Exists(path)) {
                why = "Hellhound has not handed the bots a lease (is Hellhound open, with an access key that is on?)";
                return false;
            }

            var file = JsonNode.Parse(File.ReadAllText(path));
            var leaseText = (string) file?["lease"];
            var sigText = (string) file?["sig"];
            if (leaseText is null || sigText is null) {
                why = "the Hellhound lease is not complete";
                return false;
            }

            var lease = Convert.FromBase64String(leaseText);
            using var key = ECDsa.Create();
            key.ImportSubjectPublicKeyInfo(Convert.FromBase64String(publicKey), out _);
            if (!key.VerifyData(lease, Convert.FromBase64String(sigText), HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation)) {
                why = "the Hellhound lease is not signed by the helper";
                return false;
            }

            var info = JsonNode.Parse(lease);
            if ((string) info?["format"] != FORMAT || info["ok"]?.GetValue<bool>() != true
                || !DateTime.TryParse((string) info["until"], CultureInfo.InvariantCulture,
                    DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var until)) {
                why = "the Hellhound lease is of an unknown kind";
                return false;
            }

            if (now > until) {
                why = $"the Hellhound lease ran out at {until:HH:mm} UTC";
                return false;
            }

            if (sigText != s_lastSig) {
                s_lastSig = sigText;
                s_lastSeen = ticks;
            }
            else if (ticks - s_lastSeen > STALE_MINUTES * 60_000L) {
                why = $"Hellhound has not brought a new lease for {STALE_MINUTES} minutes";
                return false;
            }

            why = $"Hellhound lease good until {until:HH:mm} UTC";
            return true;
        }
        catch (Exception ex) {
            why = "the Hellhound lease could not be read (" + ex.Message + ")";
            return false;
        }
    }

}
