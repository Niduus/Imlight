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
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace Imlight.Setup;

/// <summary>
/// The test channel: a few trusted players try a new version before everyone else. Test builds are published as GitHub
/// pre-releases (tags such as v0.11.0-test.2). An Ahziael that is not on the test channel only ever asks GitHub for the
/// latest release, which is never a pre-release, so it can't be offered a test build. Turning the channel on takes the
/// test code the owner gives out; each test release lists the code's fingerprint, and only an Ahziael holding that code
/// takes it. When the real version comes out (v0.11.0), testers move to it like everyone else.
/// </summary>
internal static partial class TestChannel {

    /// <summary>Saved in the install folder while the test channel is on, holding the code's fingerprint, never the code.</summary>
    internal const string ON_FILE = "test-channel-on.txt";

    // The line a test release's notes carry (release.yml writes it from the TEST_CHANNEL_CODE secret).
    private const string CODE_LINE = "Test code fingerprint: ";

    // Test releases further back than this are not looked at.
    private const int RELEASES_LOOKED_AT = 30;

    [GeneratedRegex(@"^v?(\d+\.\d+\.\d+)-test\.(\d+)$", RegexOptions.CultureInvariant)]
    private static partial Regex TestTag();

    [GeneratedRegex(@"-test\.(\d+)(?:\+|$)", RegexOptions.CultureInvariant)]
    private static partial Regex TestPart();

    /// <summary>The install folder whose test channel switch counts; set when the app or setup knows it.</summary>
    internal static string? InstallFolder { get; set; }

    /// <summary>Whether this install is on the test channel.</summary>
    internal static bool IsOn => Fingerprint() is not null;

    /// <summary>Turns the test channel on with a code from the owner. The code itself is never saved.</summary>
    internal static void TurnOn(string installFolder, string code) {
        if (Normal(code).Length < 8) {
            throw new PanelException("That test code is too short. Ask the server owner for the whole code.");
        }

        File.WriteAllText(Path.Combine(installFolder, ON_FILE), FingerprintOf(code));
    }

    internal static void TurnOff(string installFolder) {
        var file = Path.Combine(installFolder, ON_FILE);
        if (File.Exists(file)) {
            File.Delete(file);
        }
    }

    /// <summary>The code's fingerprint as release.yml writes it: SHA-256 of "ahziael-test-channel:" and the code.</summary>
    internal static string FingerprintOf(string code)
        => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("ahziael-test-channel:" + Normal(code)))).ToLowerInvariant();

    // Spaces and letter case don't matter when typing a code in.
    private static string Normal(string code) => code.Replace(" ", "").Trim().ToUpperInvariant();

    private static string? Fingerprint() {
        try {
            var file = InstallFolder is null ? null : Path.Combine(InstallFolder, ON_FILE);

            return file is not null && File.Exists(file) && File.ReadAllText(file).Trim() is { Length: 64 } fingerprint ? fingerprint : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            return null;
        }
    }

    /// <summary>The test number of a version text (2 for "0.11.0-test.2+abc"), or null for a normal release.</summary>
    internal static int? TestNumber(string? version)
        => version is not null && TestPart().Match(version) is { Success: true } match && int.TryParse(match.Groups[1].Value, out var number)
            ? number
            : null;

    /// <summary>A release Ahziael could update to.</summary>
    /// <param name="Release">GitHub's release, kept after its document is gone.</param>
    /// <param name="Version">Its version (0.11.0 for 0.11.0-test.2 too).</param>
    /// <param name="Test">Its test number, or null for a normal release.</param>
    internal sealed record Candidate(JsonElement Release, Version Version, int? Test) {

        /// <summary>"0.11.0" or "0.11.0-test.2".</summary>
        internal string Label => Test is { } test ? $"{Version}-test.{test}" : Version.ToString();

        /// <summary>Newer than the running Ahziael: a higher version, or the same with a later test (the real one is last).</summary>
        internal bool IsNewer => Compare(Version, Test, SelfUpdate.CurrentVersion, SelfUpdate.CurrentTestNumber) > 0
                                 && SelfUpdate.CurrentVersion != new Version(0, 0, 0);

    }

    /// <summary>
    /// Orders versions: 0.11.0-test.1 comes before 0.11.0-test.2, which comes before 0.11.0 (a normal release).
    /// </summary>
    internal static int Compare(Version a, int? aTest, Version b, int? bTest) {
        var byVersion = a.CompareTo(b);

        return byVersion != 0 ? byVersion : (aTest ?? int.MaxValue).CompareTo(bTest ?? int.MaxValue);
    }

    /// <summary>
    /// The newest release for this install: the latest normal release, or on the test channel a newer test build whose
    /// notes carry this install's code fingerprint. Null when GitHub can't be reached.
    /// </summary>
    internal static async Task<Candidate?> NewestAsync(HttpClient http) {
        Candidate? newest = null;
        using (var latest = JsonDocument.Parse(await http.GetStringAsync(
                   $"https://api.github.com/repos/{SelfUpdate.RELEASE_REPOSITORY}/releases/latest"))) {
            if (SelfUpdate.ParseVersion(latest.RootElement.GetProperty("tag_name").GetString()) is { } version) {
                newest = new Candidate(latest.RootElement.Clone(), version, null);
            }
        }

        if (Fingerprint() is not { } fingerprint) {
            return newest;
        }

        try {
            using var list = JsonDocument.Parse(await http.GetStringAsync(
                $"https://api.github.com/repos/{SelfUpdate.RELEASE_REPOSITORY}/releases?per_page={RELEASES_LOOKED_AT}"));
            foreach (var release in list.RootElement.EnumerateArray()) {
                if (TestCandidate(release, fingerprint) is { } test
                    && (newest is null || Compare(test.Version, test.Test, newest.Version, newest.Test) > 0)) {
                    newest = test;
                }
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or KeyNotFoundException
                                       or InvalidOperationException) {
            // The test builds can't be listed now: the normal release still counts.
        }

        return newest;
    }

    /// <summary>A published test build meant for this code, or null.</summary>
    private static Candidate? TestCandidate(JsonElement release, string fingerprint) {
        if (!release.TryGetProperty("prerelease", out var pre) || !pre.GetBoolean()
            || (release.TryGetProperty("draft", out var draft) && draft.GetBoolean())
            || TestTag().Match(release.GetProperty("tag_name").GetString() ?? "") is not { Success: true } tag
            || !Version.TryParse(tag.Groups[1].Value, out var version) || !int.TryParse(tag.Groups[2].Value, out var number)) {
            return null;
        }

        var body = release.TryGetProperty("body", out var text) ? text.GetString() ?? "" : "";

        return FingerprintsIn(body).Contains(fingerprint)
            ? new Candidate(release.Clone(), new Version(version.Major, version.Minor, Math.Max(0, version.Build)), number)
            : null;
    }

    private static HashSet<string> FingerprintsIn(string body) {
        var found = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in body.Split('\n')) {
            var at = line.IndexOf(CODE_LINE, StringComparison.Ordinal);
            if (at >= 0) {
                found.Add(line[(at + CODE_LINE.Length)..].Trim().Trim('`'));
            }
        }

        return found;
    }

}
