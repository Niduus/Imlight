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
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Threading;

namespace Imlight.Setup;

/// <summary>
/// Runs the AI connector (<see cref="ClaudeServer"/>) in whichever copy is open: Ahziael's window, or the overlay on its
/// own. Ahziael's window goes first, as it has every tool; the overlay on its own serves the game and overlay tools only
/// while Ahziael is closed, and lets go the moment Ahziael opens. Both follow claude-connector.json, so a switch flipped
/// in one copy (or on the game) works in the other within two seconds.
///
/// The own-server rule: while game control is on, every game window on this PC is checked every few seconds, and every
/// click or key is checked first. The first time a game can't be confirmed to play on this PC's own server, the whole
/// connector shuts off (<see cref="Terminate"/>), is saved off, and stays off until it is turned on again by hand.
/// </summary>
internal static class AiConnector {

    /// <summary>Held while Ahziael's window is open, so the overlay on its own leaves the connector to it.</summary>
    private const string WINDOW_MUTEX = "Local\\AhziaelAiConnectorWindow";

    /// <summary>How long a game window may have no link at all (a loading screen) before that counts as a fail.</summary>
    private static readonly TimeSpan s_noLinkGrace = TimeSpan.FromSeconds(10);

    private static string s_installFolder = "";
    private static bool s_isWindow;
    private static Mutex? s_windowMutex;
    private static Func<string, JsonObject, Task<JsonObject>>? s_run;
    private static Timer? s_timer;
    private static ClaudeServer? s_server;
    private static ClaudeConnectorSettings s_settings = new();
    private static DateTime s_settingsTime = DateTime.MinValue;
    private static readonly Dictionary<int, DateTime> s_noLinkSince = [];
    private static readonly List<string> s_heard = [];
    private static readonly object s_lock = new();
    private static string s_client = "";
    private static string s_problem = "";

    /// <summary>Something happened worth showing (on the UI thread): what the AI did, or why it stopped.</summary>
    internal static event Action? Changed;

    /// <summary>The connector shut itself off (on the UI thread), with why.</summary>
    internal static event Action<string>? Terminated;

    internal static ClaudeConnectorSettings Settings => s_settings;

    internal static ClaudeServer? Server => s_server;

    internal static string Problem => s_problem;

    internal static IReadOnlyList<string> Heard {
        get {
            lock (s_lock) {
                return [.. s_heard];
            }
        }
    }

    /// <summary>Reads the saved choices when the connector hasn't started yet (a page shown before it does).</summary>
    internal static void Ensure(string installFolder) {
        if (s_installFolder.Length == 0) {
            s_settings = ClaudeConnectorSettings.Load(installFolder);
        }
    }

    /// <summary>Starts following the settings. <paramref name="run"/> runs a tool on the UI thread.</summary>
    internal static void Start(string installFolder, bool isWindow, Func<string, JsonObject, Task<JsonObject>> run) {
        s_installFolder = installFolder;
        s_isWindow = isWindow;
        s_run = run;
        if (isWindow) {
            try {
                s_windowMutex = new Mutex(true, WINDOW_MUTEX, out _);
            }
            catch (Exception) {
                // The overlay on its own then still yields when it can't take the port.
            }
        }

        s_settings = ClaudeConnectorSettings.Load(installFolder);
        s_settingsTime = ClaudeConnectorSettings.FileTime(installFolder);
        Apply();
        s_timer = new Timer(_ => Dispatcher.UIThread.Post(Tick), null, TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(2));
    }

    internal static void Stop() {
        s_timer?.Dispose();
        s_timer = null;
        s_server?.Dispose();
        s_server = null;
        try {
            s_windowMutex?.ReleaseMutex();
        }
        catch (Exception) {
            // Not ours any more.
        }

        s_windowMutex?.Dispose();
        s_windowMutex = null;
        WriteLive();
    }

    /// <summary>Saves a change to the choices and applies it at once.</summary>
    internal static void Save(Action<ClaudeConnectorSettings> change) {
        // The other copy (or the game's AI bar) may have changed it since the last look.
        s_settings = ClaudeConnectorSettings.Load(s_installFolder);
        change(s_settings);
        if (s_settings.On) {
            s_settings.StoppedBecause = "";
        }

        if (!s_settings.On) {
            s_settings.GameControl = false;
        }

        s_settings.Save(s_installFolder);
        s_settingsTime = ClaudeConnectorSettings.FileTime(s_installFolder);
        Apply();
    }

    /// <summary>
    /// Shuts the whole connector off at once, saved off so every copy stops, with every permission off too. Only a person
    /// turning it on again in Ahziael brings it back.
    /// </summary>
    internal static void Terminate(string why) {
        try {
            s_settings = ClaudeConnectorSettings.Load(s_installFolder);
            s_settings.On = false;
            s_settings.Changes = false;
            s_settings.GameControl = false;
            s_settings.StoppedBecause = why;
            s_settings.Save(s_installFolder);
            s_settingsTime = ClaudeConnectorSettings.FileTime(s_installFolder);
        }
        catch (Exception ex) {
            AppLogs.Error("The AI connector couldn't save that it shut off", ex);
        }
        finally {
            s_server?.Dispose();
            s_server = null;
        }

        AppLogs.Refused("AI connector shut off: " + why);
        Hear("Shut off: " + why);
        AiOverlayMarks.Update(s_installFolder, m => {
            m.On = false;
            m.Changes = false;
            m.GameControl = false;
            m.Notes.Clear();
            m.Points.Clear();
            m.Stopped = why;
            m.StoppedAt = DateTime.UtcNow;
        });
        Dispatcher.UIThread.Post(() => Terminated?.Invoke(why));
    }

    private static void Tick() {
        try {
            var time = ClaudeConnectorSettings.FileTime(s_installFolder);
            if (time != s_settingsTime) {
                s_settingsTime = time;
                s_settings = ClaudeConnectorSettings.Load(s_installFolder);
            }

            Apply();
            if (s_settings.On && s_settings.GameControl && s_server is not null) {
                Watch();
            }
        }
        catch (Exception ex) {
            AppLogs.Error("AI connector check", ex);
        }
    }

    // While game control is on: every game on this PC must play on this PC's own server.
    private static void Watch() {
        var windows = ClaudeGameWindows.List();
        foreach (var pid in windows.Select(w => w.ProcessId).Distinct()) {
            var check = AiOwnServer.Check(s_installFolder, pid);
            if (check.Own) {
                s_noLinkSince.Remove(pid);
                continue;
            }

            if (check.NoLinksYet) {
                if (!s_noLinkSince.TryGetValue(pid, out var since)) {
                    s_noLinkSince[pid] = DateTime.UtcNow;
                    continue;
                }

                if (DateTime.UtcNow - since < s_noLinkGrace) {
                    continue;
                }
            }

            Terminate("a game window couldn't be confirmed to play on your own server (" + check.Why + ")");
            return;
        }

        foreach (var gone in s_noLinkSince.Keys.Where(p => windows.All(w => w.ProcessId != p)).ToList()) {
            s_noLinkSince.Remove(gone);
        }
    }

    /// <summary>The check before a click or key in one game. A fail shuts the connector off and throws.</summary>
    internal static void MustBeOwnServer(ClaudeGameWindows.Window window) {
        var check = AiOwnServer.Check(s_installFolder, window.ProcessId);
        if (!check.Own) {
            Terminate("game window #" + window.Number + " couldn't be confirmed to play on your own server (" + check.Why + ")");
            throw new PanelException("Nothing was pressed: the game couldn't be confirmed to play on Niduus's own server, so the AI connector has shut off.");
        }
    }

    private static bool WindowIsOpen() {
        if (s_isWindow) {
            return false;
        }

        try {
            if (Mutex.TryOpenExisting(WINDOW_MUTEX, out var other)) {
                other.Dispose();
                return true;
            }
        }
        catch (Exception) {
            // Can't tell: keep serving.
        }

        return false;
    }

    private static void Apply() {
        var port = s_settings.UsablePort;
        var wanted = s_settings.On && !WindowIsOpen();
        if (wanted && (s_server is null || s_server.Port != port)) {
            s_server?.Dispose();
            s_server = null;
            try {
                s_server = new ClaudeServer(port, (name, args) => Dispatcher.UIThread.InvokeAsync(() => s_run!(name, args)), Hear, Connected);
                s_problem = "";
            }
            catch (Exception ex) {
                s_server = null;
                // Ahziael's window waits for the overlay on its own to let go (two seconds); anything else is shown.
                s_problem = s_isWindow ? $"Couldn't start on port {port} yet ({ex.Message}). If this stays, pick another port below." : "";
            }

            Dispatcher.UIThread.Post(() => Changed?.Invoke());
        }
        else if (!wanted && s_server is not null) {
            s_server.Dispose();
            s_server = null;
            Dispatcher.UIThread.Post(() => Changed?.Invoke());
        }

        WriteLive();
    }

    private static void Connected(string client) => s_client = AppLogs.Scrub(client.Length > 30 ? client[..30] : client);

    private static void Hear(string said) {
        var line = $"{DateTime.Now:HH:mm:ss}  {(said.Length > 160 ? said[..160] + "…" : said)}";
        lock (s_lock) {
            s_heard.Insert(0, line);
            if (s_heard.Count > 12) {
                s_heard.RemoveAt(s_heard.Count - 1);
            }
        }

        AiOverlayMarks.Update(s_installFolder, m => {
            m.Last = said.Length > 120 ? said[..120] : said;
            m.LastAt = DateTime.UtcNow;
            m.Client = s_client;
        });
        Dispatcher.UIThread.Post(() => Changed?.Invoke());
    }

    private static bool s_wroteOn;
    private static (bool, bool, bool)? s_lastLive;

    // The AI bar on the game reads this: only the copy that serves (or the last one that did) writes it.
    private static void WriteLive() {
        var on = s_server is not null;
        if (!on && !s_wroteOn) {
            return;
        }

        s_wroteOn = on;
        var (changes, control) = (s_settings.Changes, s_settings.GameControl);
        if (s_lastLive == (on, changes, control)) {
            return;
        }

        s_lastLive = (on, changes, control);
        AiOverlayMarks.Update(s_installFolder, m => {
            m.On = on;
            m.Changes = changes;
            m.GameControl = control;
            if (on) {
                m.Stopped = "";
            }
        });
    }
}
#endif
