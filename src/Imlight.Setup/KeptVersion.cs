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
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Threading.Tasks;

namespace Imlight.Setup;

/// <summary>
/// The version an update replaced, kept so Ahziael can go back to it in one click (Server > Ahziael > Updates). Each
/// update keeps the Ahziael program it replaces in the "Previous version" folder, with what it was and which player
/// database it used. Going back runs that program the way an update runs a new one: it builds its own server from its
/// own code (each release builds the commit it was made from), then installs it and itself.
/// </summary>
internal static class KeptVersion {

    internal const string FOLDER = "Previous version";
    private const string INFO_FILE = "previous-version.json";

    // The player database's program, beside the server. A database written by a newer one may not open in an older one.
    private const string DATABASE_PROGRAM = "Raven.Client.dll";

    /// <summary>What the last update replaced.</summary>
    /// <param name="Version">Its full version, such as 0.10.997 or 0.11.0-test.2.</param>
    /// <param name="Replaced">When the update replaced it.</param>
    /// <param name="Database">The version of the player database program its server used, or null when unknown.</param>
    /// <param name="Program">The kept program, in the Previous version folder.</param>
    internal sealed record Info(string Version, DateTime Replaced, string? Database, string Program);

    internal static string Folder(string installFolder) => Path.Combine(installFolder, FOLDER);

    /// <summary>
    /// Called while an update installs, before the new Ahziael replaces Imlight.exe: keeps the one there now. An update
    /// that puts the same version in again (a repair) keeps what was kept before.
    /// </summary>
    internal static void Keep(string installFolder) {
        if (!Edition.IS_MANAGER || Edition.NAME != "Ahziael") {
            return;
        }

        var exe = Path.Combine(installFolder, InstalledCommands.INSTALLED_EXE);
        if (!File.Exists(exe)) {
            return;
        }

        var version = FullVersion(FileVersionInfo.GetVersionInfo(exe).ProductVersion);
        if (version is null || version == FullVersion(SelfUpdate.InformationalVersion)) {
            return;
        }

        var folder = Folder(installFolder);
        Directory.CreateDirectory(folder);
        var program = Path.Combine(folder, $"ImlightManager-{version}.exe");
        File.Copy(exe, program + ".part", overwrite: true);
        File.Move(program + ".part", program, overwrite: true);
        foreach (var old in Directory.EnumerateFiles(folder, "*.exe").Where(f => !Same(f, program))) {
            TryDelete(old);
        }

        var info = new Info(version, DateTime.Now, DatabaseVersion(InstalledCommands.ServerFolder(installFolder)), Path.GetFileName(program));
        File.WriteAllText(Path.Combine(folder, INFO_FILE), JsonSerializer.Serialize(info));
    }

    /// <summary>What the last update replaced, or null when nothing was kept (or it is the version running now).</summary>
    internal static Info? Read(string installFolder) {
        try {
            var file = Path.Combine(Folder(installFolder), INFO_FILE);
            if (!File.Exists(file)) {
                return null;
            }

            var info = JsonSerializer.Deserialize<Info>(File.ReadAllText(file));

            return info is null || info.Version == FullVersion(SelfUpdate.InformationalVersion) ? null : info;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) {
            return null;
        }
    }

    /// <summary>
    /// Why the wizards as they are now can't go along to the older version, or null when they can: its player database
    /// program is older in its first two numbers (a database a newer one wrote may not open in it).
    /// </summary>
    internal static string? WhyWizardsCantStay(string installFolder, Info previous) {
        var now = DatabaseVersion(InstalledCommands.ServerFolder(installFolder));
        if (now is null || previous.Database is null) {
            return null;
        }

        if (!Version.TryParse(now, out var nowVersion) || !Version.TryParse(previous.Database, out var thenVersion)) {
            return null;
        }

        return (thenVersion.Major, thenVersion.Minor).CompareTo((nowVersion.Major, nowVersion.Minor)) < 0
            ? $"this version saves wizards with a newer player database ({nowVersion.Major}.{nowVersion.Minor}) than {previous.Version} can read ({thenVersion.Major}.{thenVersion.Minor})"
            : null;
    }

    /// <summary>
    /// The kept program, or the same version downloaded from its release when the kept one is gone. Null when neither
    /// is there.
    /// </summary>
    internal static async Task<string?> ProgramAsync(string installFolder, Info previous) {
        var program = Path.Combine(Folder(installFolder), previous.Program);
        if (File.Exists(program)) {
            return program;
        }

        try {
            using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
            http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("ImlightSetup", SelfUpdate.CurrentVersion.ToString()));
            http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
            using var document = JsonDocument.Parse(await http.GetStringAsync(
                $"https://api.github.com/repos/{SelfUpdate.RELEASE_REPOSITORY}/releases/tags/v{Uri.EscapeDataString(previous.Version)}"));
            var asset = document.RootElement.GetProperty("assets").EnumerateArray()
                .FirstOrDefault(a => string.Equals(a.GetProperty("name").GetString(), Edition.RELEASE_ASSET, StringComparison.OrdinalIgnoreCase));
            if (asset.ValueKind != JsonValueKind.Object) {
                return null;
            }

            var bytes = await http.GetByteArrayAsync(asset.GetProperty("browser_download_url").GetString());
            if (!SelfUpdate.IsWholeDownload(bytes, asset.TryGetProperty("size", out var size) && size.TryGetInt64(out var s) ? s : 0, null,
                    asset.TryGetProperty("digest", out var digest) ? digest.GetString() : null)) {
                return null;
            }

            Directory.CreateDirectory(Folder(installFolder));
            await File.WriteAllBytesAsync(program + ".part", bytes);
            File.Move(program + ".part", program, overwrite: true);

            return program;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or KeyNotFoundException
                                       or IOException or InvalidOperationException or UnauthorizedAccessException) {
            return null;
        }
    }

    /// <summary>The version of the player database program in a server folder, or null.</summary>
    internal static string? DatabaseVersion(string serverFolder) {
        try {
            var dll = Path.Combine(serverFolder, DATABASE_PROGRAM);

            return File.Exists(dll) && FileVersionInfo.GetVersionInfo(dll) is { FileMajorPart: > 0 } info
                ? $"{info.FileMajorPart}.{info.FileMinorPart}.{info.FileBuildPart}"
                : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) {
            return null;
        }
    }

    /// <summary>"0.10.997" or "0.11.0-test.2" from an informational version ("0.11.0-test.2+abc123"), or null.</summary>
    internal static string? FullVersion(string? informational) {
        if (string.IsNullOrWhiteSpace(informational)) {
            return null;
        }

        var text = informational.Trim().TrimStart('v', 'V');
        var plus = text.IndexOf('+');
        if (plus >= 0) {
            text = text[..plus];
        }

        return SelfUpdate.ParseVersion(text) is { } parsed && parsed != new Version(0, 0, 0) ? text : null;
    }

    private static bool Same(string a, string b)
        => Path.GetFullPath(a).Equals(Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);

    private static void TryDelete(string file) {
        try {
            File.Delete(file);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            // Still in use; removed next time.
        }
    }

}
