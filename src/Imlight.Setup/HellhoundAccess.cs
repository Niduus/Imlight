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

#if HELLHOUND
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace Imlight.Setup;

/// <summary>
/// Hellhound's access to Niduus's live files, through the Hellhound helper; it holds no GitHub key. Every minute it asks the
/// helper (with the access key Niduus gave its user, when keys are on). While the answer is yes it keeps the bots' lease
/// fresh (bots\hellhound-lease.json) and the signed file the bots check (bots\hive-mind.ahzhive), and shows the
/// live files, the bots' brain included, from memory without saving them.
/// </summary>
internal static class HellhoundAccess {

    // The helper's address (its code is hellhound-helper in the bots repo).
    internal const string HELPER = "https://hellhound-helper.ahziael.workers.dev";

    private const string HIVE_PATH = "live/hive-mind.ahzhive";
    private const long SHOW_AT_MOST = 4 * 1024 * 1024;
    private static readonly TimeSpan s_every = TimeSpan.FromMinutes(1);
    private static readonly HttpClient s_http = new() { Timeout = TimeSpan.FromSeconds(60) };
    private static readonly SemaphoreSlim s_one = new(1, 1);
    private static readonly Dictionary<string, (string Sha, byte[] Data)> s_files = new(StringComparer.Ordinal);
    private static string s_serverFolder = "";

    /// <summary>True while the helper last said yes and the lease it gave has not run out.</summary>
    internal static bool Allowed => DateTime.UtcNow < Until;

    internal static DateTime Until { get; private set; } = DateTime.MinValue;

    internal static string State { get; private set; } = "Not looked yet.";

    internal static string Name { get; private set; } = "";

    /// <summary>Goes up each time the live files change, so a page can paint them again.</summary>
    internal static int Version { get; private set; }

    internal static bool HasKey => Key() is not null;

    private static string KeyFile => Path.Combine(HellhoundStart.DataFolder, "access-key.txt");

    private static string LeaseFile => Path.Combine(s_serverFolder, "bots", "hellhound-lease.json");

    /// <summary>The live files the helper lists, by path, and their text when they are small enough to show.</summary>
    internal static List<(string Path, string? Text)> Files {
        get {
            lock (s_files) {
                return s_files.OrderBy(f => f.Key, StringComparer.Ordinal)
                    .Select(f => (f.Key, f.Value.Data.Length == 0 ? null : System.Text.Encoding.UTF8.GetString(f.Value.Data))).ToList();
            }
        }
    }

    internal static void Start(string serverFolder) {
        s_serverFolder = serverFolder;
        _ = Task.Run(async () => {
            while (true) {
                await CheckAsync();
                await Task.Delay(s_every);
            }
        });
    }

    /// <summary>Saves the typed key (after the helper says it is on) and uses it at once.</summary>
    internal static async Task<string> SaveKeyAsync(string key) {
        key = (key ?? "").Trim();
        if (key.Length is < 20 or > 200) {
            return "That doesn't look like a Hellhound access key. Type it exactly as Niduus gave it to you.";
        }

        var (ok, why, _) = await AskAsync(key);
        if (!ok) {
            return why;
        }

        Directory.CreateDirectory(HellhoundStart.DataFolder);
        await File.WriteAllTextAsync(KeyFile, key);
        await CheckAsync();

        return "Key saved and on. The bots may play while Hellhound is open.";
    }

    internal static async Task CheckAsync() {
        if (!await s_one.WaitAsync(0)) {
            return;
        }

        try {
            await CheckOnceAsync();
        }
        catch (Exception e) {
            // No answer (no internet, the helper down): the lease already given runs out by itself.
            State = "Could not reach the Hellhound helper: " + e.Message + (Allowed ? " The bots keep their lease until it runs out." : "");
        }
        finally {
            s_one.Release();
        }
    }

    private static async Task CheckOnceAsync() {
        if (HELPER.Length == 0) {
            Stop("The Hellhound lock is not set up yet in this copy of Hellhound.");
            return;
        }

        // No key saved: Hellhound asks without one. That works while Niduus has access keys turned off.
        var key = Key() ?? "";
        var (ok, why, answer) = await AskAsync(key);
        if (!ok || answer is null) {
            Stop(why);
            return;
        }

        Name = (string?) answer["name"] ?? "";
        var lease = new JsonObject { ["lease"] = (string?) answer["lease"], ["sig"] = (string?) answer["sig"] };
        Directory.CreateDirectory(Path.GetDirectoryName(LeaseFile)!);
        var temp = LeaseFile + ".new";
        await File.WriteAllTextAsync(temp, lease.ToJsonString());
        File.Move(temp, LeaseFile, true);
        Until = DateTime.TryParse((string?) answer["until"], null, System.Globalization.DateTimeStyles.AdjustToUniversal, out var until)
            ? until : DateTime.UtcNow.AddMinutes(3);
        State = $"On{(Name.Length > 0 ? $" ({Name})" : "")}. The bots may play. Looked at {DateTime.Now:HH:mm}.";

        await SyncFilesAsync(key, answer["files"] as JsonArray ?? []);
    }

    // The live files: the signed brain file to the bots when it is newer, everything else kept in memory to be shown.
    private static async Task SyncFilesAsync(string key, JsonArray list) {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var changed = false;
        foreach (var item in list) {
            var path = (string?) item?["path"];
            var sha = (string?) item?["sha"] ?? "";
            var size = (long?) item?["size"] ?? 0;
            if (path is null) {
                continue;
            }

            seen.Add(path);
            lock (s_files) {
                if (s_files.TryGetValue(path, out var known) && known.Sha == sha) {
                    continue;
                }
            }

            var data = path == HIVE_PATH || size <= SHOW_AT_MOST ? await GetFileAsync(key, path) : [];
            if (path == HIVE_PATH) {
                PlaceHive(data);
                ShowHive(data);
                data = [];
            }

            lock (s_files) {
                s_files[path] = (sha, data);
            }

            changed = true;
        }

        lock (s_files) {
            foreach (var gone in s_files.Keys.Where(k => !seen.Contains(k) && (!k.StartsWith("hive/", StringComparison.Ordinal) || !seen.Contains(HIVE_PATH))).ToList()) {
                s_files.Remove(gone);
                changed = true;
            }
        }

        if (changed) {
            Version++;
        }
    }

    // The bots check Niduus's signature themselves; this only keeps an older file from replacing a newer one.
    private static void PlaceHive(byte[] data) {
        var target = Path.Combine(s_serverFolder, "bots", HellhoundKillSwitch.FILE_NAME);
        var temp = target + ".new";
        File.WriteAllBytes(temp, data);
        var made = HellhoundKillSwitch.Made(temp);
        var mine = HellhoundKillSwitch.Made(target);
        if (made is null || (mine is not null && mine >= made)) {
            File.Delete(temp);
            return;
        }

        File.Move(temp, target, true);
        HellhoundStart.Log($"Took the newer signed brain file (made {made:yyyy-MM-dd HH:mm} UTC).");
    }

    // The bots' brain, shown live: each signed file it holds, from memory (hive/<file>).
    private static void ShowHive(byte[] data) {
        var shown = new Dictionary<string, (string, byte[])>(StringComparer.Ordinal);
        try {
            using var zip = new System.IO.Compression.ZipArchive(new MemoryStream(data), System.IO.Compression.ZipArchiveMode.Read);
            foreach (var entry in zip.Entries.Where(e => e.FullName.StartsWith("brain/", StringComparison.Ordinal) && e.Length <= SHOW_AT_MOST)) {
                using var stream = entry.Open();
                using var copy = new MemoryStream();
                stream.CopyTo(copy);
                shown["hive/" + entry.FullName["brain/".Length..]] = (entry.Crc32.ToString(), copy.ToArray());
            }
        }
        catch (Exception) {
            // Not a brain file: nothing more to show.
        }

        lock (s_files) {
            foreach (var old in s_files.Keys.Where(k => k.StartsWith("hive/", StringComparison.Ordinal)).ToList()) {
                s_files.Remove(old);
            }

            foreach (var (name, file) in shown) {
                s_files[name] = file;
            }
        }
    }

    private static void Stop(string why) {
        Until = DateTime.MinValue;
        State = "Off: " + why;
        try {
            if (s_serverFolder.Length > 0 && File.Exists(LeaseFile)) {
                File.Delete(LeaseFile);
            }
        }
        catch (Exception) {
            // The lease runs out by itself within minutes.
        }

        lock (s_files) {
            if (s_files.Count > 0) {
                s_files.Clear();
                Version++;
            }
        }
    }

    private static async Task<(bool Ok, string Why, JsonNode? Answer)> AskAsync(string key) {
        using var request = new HttpRequestMessage(HttpMethod.Post, HELPER.TrimEnd('/') + "/v1/lease");
        if (key.Length > 0) {
            request.Headers.Authorization = new AuthenticationHeaderValue("Hellhound", key);
        }

        using var answer = await s_http.SendAsync(request);
        var body = JsonNode.Parse(await answer.Content.ReadAsStringAsync());
        if (answer.IsSuccessStatusCode && body?["ok"]?.GetValue<bool>() == true) {
            return (true, "", body);
        }

        var why = (string?) body?["why"] ?? $"The helper said {(int) answer.StatusCode}.";
        if (answer.StatusCode is not (HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.ServiceUnavailable)) {
            throw new HttpRequestException(why);
        }

        return (false, why, null);
    }

    private static async Task<byte[]> GetFileAsync(string key, string path) {
        using var request = new HttpRequestMessage(HttpMethod.Get, HELPER.TrimEnd('/') + "/v1/file?path=" + Uri.EscapeDataString(path));
        if (key.Length > 0) {
            request.Headers.Authorization = new AuthenticationHeaderValue("Hellhound", key);
        }

        using var answer = await s_http.SendAsync(request);
        answer.EnsureSuccessStatusCode();

        return await answer.Content.ReadAsByteArrayAsync();
    }

    private static string? Key() {
        try {
            return File.Exists(KeyFile) && File.ReadAllText(KeyFile).Trim() is { Length: >= 20 and <= 200 } key ? key : null;
        }
        catch (Exception) {
            return null;
        }
    }

}
#endif
