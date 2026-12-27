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
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Imlight.Common;
using Imlight.CoreLib.WizardData.Databases;
using Raven.Client.Documents;
using Raven.Client.Documents.Smuggler;

namespace Imlight.CoreLib.WizardData;

/// <summary>
/// Copies of every account and character while the server runs, for Ahziael's backups. The database's own folder can't
/// be copied safely while it is in use, so a backup made with the server on used to leave the characters out, and an
/// update (which keeps the server running) never had them. Ahziael writes <see cref="REQUEST_FILE"/> next to the server,
/// naming a file; the server writes the database's export there. A backup brought back puts the export at
/// <see cref="IMPORT_FILE"/>, and the server reads it into the (then empty) database at its next start, before anyone
/// can log in.
/// </summary>
public static class CharacterExport {

    /// <summary>Ahziael's request: one line, the full path the export goes to.</summary>
    public const string REQUEST_FILE = "export-characters.txt";

    /// <summary>Written while the server runs, holding its process id, so Ahziael knows this server can make exports.</summary>
    public const string READY_FILE = "export-characters-ready.txt";

    /// <summary>Written when an export failed, holding why.</summary>
    public const string FAILED_FILE = "export-characters-failed.txt";

    /// <summary>An export to read into the database at the next start (a restored backup).</summary>
    public const string IMPORT_FILE = "import-characters.ravendbdump";

    private static int s_running;

    /// <summary>Called once the database is up: says this server can make exports, and forgets a request from before.</summary>
    public static void Started() {
        TryDelete(REQUEST_FILE);
        try {
            File.WriteAllText(READY_FILE, Environment.ProcessId.ToString());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            Logger.Warning("Ahziael's backups can't ask this server for the characters: {0}", Logger.Args(ex.Message));
        }
    }

    /// <summary>Called twice a second (ManagerCommands); starts an export when Ahziael asked for one.</summary>
    public static void Poll() {
        string target;
        try {
            if (!File.Exists(REQUEST_FILE) || Volatile.Read(ref s_running) != 0) {
                return;
            }

            target = File.ReadAllText(REQUEST_FILE).Trim();
            File.Delete(REQUEST_FILE);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            // Ahziael is still writing it; taken next round.
            return;
        }

        if (target.Length == 0 || !Path.IsPathFullyQualified(target) || Interlocked.Exchange(ref s_running, 1) != 0) {
            return;
        }

        _ = Task.Run(async () => {
            var part = target + ".part";
            try {
                TryDelete(FAILED_FILE);
                var stopwatch = Stopwatch.StartNew();
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                var store = PlayerDatabase.Instance.Store;
                // Everything in the database (accounts, characters, item history, its indexes), as RavenDB exports it.
                var operation = await store.Smuggler.ExportAsync(new DatabaseSmugglerExportOptions(), part);
                await operation.WaitForCompletionAsync(TimeSpan.FromMinutes(10));
                File.Move(part, target, overwrite: true);
                Logger.Information("Saved every account and character for Ahziael's backup in {0} ms.", Logger.Args(stopwatch.ElapsedMilliseconds));
            }
            catch (Exception ex) {
                TryDelete(part);
                Logger.Error("The accounts and characters could not be saved for Ahziael's backup: {0}", Logger.Args(ex.Message));
                try {
                    File.WriteAllText(FAILED_FILE, ex.Message);
                }
                catch (Exception) {
                    // Ahziael stops waiting by itself.
                }
            }
            finally {
                Volatile.Write(ref s_running, 0);
            }
        });
    }

    /// <summary>
    /// Reads a restored backup's accounts and characters into the database, before anyone can log in. Throws when it
    /// can't, so the server never opens with an empty database where the characters should be; the file stays for the
    /// next start.
    /// </summary>
    public static void ImportIfAsked(IDocumentStore store) {
        if (!File.Exists(IMPORT_FILE)) {
            return;
        }

        Logger.Information("Bringing back the accounts and characters of a restored Ahziael backup..");
        var stopwatch = Stopwatch.StartNew();
        try {
            var operation = store.Smuggler.ImportAsync(new DatabaseSmugglerImportOptions(), IMPORT_FILE).GetAwaiter().GetResult();
            operation.WaitForCompletion(TimeSpan.FromMinutes(30));
        }
        catch (Exception ex) {
            throw new InvalidOperationException("The restored backup's accounts and characters could not be read into the " +
                $"database ({ex.Message}). Nothing was opened to players. In Ahziael, restore the \"Before restore\" backup to " +
                "go back to how it was.", ex);
        }

        // Kept beside it under another name until the next restore, in case it is needed again.
        File.Move(IMPORT_FILE, IMPORT_FILE + ".done", overwrite: true);
        Logger.Information("The restored backup's accounts and characters are back ({0} ms).", Logger.Args(stopwatch.ElapsedMilliseconds));
    }

    private static void TryDelete(string file) {
        try {
            File.Delete(file);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
        }
    }

}
