#if !HELLHOUND
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;

namespace Imlight.Setup;

/// <summary>
/// Server > Ahziael > AI connector: Ahziael's own MCP connector for any AI app that speaks MCP (<see cref="AiConnector"/>,
/// tools in <see cref="ClaudeTools"/>). The AI sees what Ahziael sees: the server, who is online and where, its logs, the
/// game's own log, the game windows on this PC (and pictures of them), what the overlay's minimap and Quest Tracker are told,
/// and Ahziael's own help. Off by default, this PC only, and every switch works at once. It never reads the game's memory or
/// changes its files, and no key or password goes through it.
/// </summary>
internal sealed partial class ManagerWindow {

    private readonly TextBlock _claudeState = new() { Foreground = MUTED, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _claudeActivity = new() { Foreground = MUTED, TextWrapping = TextWrapping.Wrap, FontFamily = MONO, FontSize = 12 };
    private ToggleSwitch? _claudeOn;
    private ToggleSwitch? _claudeChanges;
    private ToggleSwitch? _claudeControl;
    private bool _claudeShowing;

    private static ClaudeConnectorSettings ClaudeChoices => AiConnector.Settings;

    private Control ClaudeCard() {
        AiConnector.Ensure(_manager.InstallFolder);
        var choices = ClaudeChoices;
        var on = _claudeOn = new ToggleSwitch { OnContent = "On", OffContent = "Off", IsChecked = choices.On };
        var changes = _claudeChanges = new ToggleSwitch { OnContent = "On", OffContent = "Off", IsChecked = choices.Changes };
        var control = _claudeControl = new ToggleSwitch { OnContent = "On", OffContent = "Off", IsChecked = choices.GameControl, IsEnabled = choices.On };
        var bar = new ToggleSwitch { OnContent = "Shown", OffContent = "Hidden", IsChecked = !AiOverlayMarks.BarHidden(_manager.InstallFolder) };
        var port = new NumericUpDown { Minimum = 1025, Maximum = 65535, Increment = 1, Value = choices.UsablePort, FormatString = "0", Width = 150 };
        var line = Sub(ClaudeSetup.ClaudeCodeLine(choices.UsablePort));

        on.IsCheckedChanged += (_, _) => _ = Guard(() => {
            if (_claudeShowing || (on.IsChecked == true) == ClaudeChoices.On) {
                return Task.CompletedTask;
            }

            AiConnector.Save(c => c.On = on.IsChecked == true);
            ShowClaudeState();
            Say(ClaudeChoices.On ? "AI apps can use Ahziael now, on this PC only." : "AI apps can't use Ahziael any more.");
            return Task.CompletedTask;
        });
        changes.IsCheckedChanged += (_, _) => _ = Guard(() => {
            if (_claudeShowing || (changes.IsChecked == true) == ClaudeChoices.Changes) {
                return Task.CompletedTask;
            }

            AiConnector.Save(c => c.Changes = changes.IsChecked == true);
            ShowClaudeState();
            Say(ClaudeChoices.Changes
                ? "The AI may run commands, announce, change settings and use your overlay buttons now, while the connector is on."
                : "The AI can only look now.");
            return Task.CompletedTask;
        });
        control.IsCheckedChanged += async (_, _) => await Guard(async () => {
            if (_claudeShowing || (control.IsChecked == true) == ClaudeChoices.GameControl) {
                return;
            }

            if (control.IsChecked == true && !await ConfirmAsync(
                    "Let the AI click and press keys in your Wizard101 windows?\n\nIt only works while every game window plays on your own server. "
                    + "The first time that can't be confirmed, the whole AI connector shuts off and stays off until you turn it on again here.")) {
                ShowClaudeState();
                return;
            }

            AiConnector.Save(c => c.GameControl = control.IsChecked == true);
            ShowClaudeState();
            Say(ClaudeChoices.GameControl ? "The AI may click and type in games on your own server now." : "The AI can't touch the game any more.");
        });
        bar.IsCheckedChanged += (_, _) => _ = Guard(() => {
            AiOverlayMarks.SetBarHidden(_manager.InstallFolder, bar.IsChecked != true);
            return Task.CompletedTask;
        });
        port.ValueChanged += (_, _) => _ = Guard(() => {
            if (port.Value is not { } v || (int) v == ClaudeChoices.Port) {
                return Task.CompletedTask;
            }

            AiConnector.Save(c => c.Port = (int) v);
            line.Text = ClaudeSetup.ClaudeCodeLine(ClaudeChoices.UsablePort);
            ShowClaudeState();
            return Task.CompletedTask;
        });

        ShowClaudeState();

        return Shut(Fold("link", "Settings", "AI connector",
            "Let an AI app (Claude, or any app that supports MCP) see Ahziael, the server and the Wizard101 windows on this PC, explain how Ahziael works, "
            + "and help you on the overlay. Off until you turn it on.",
            SwitchRow("Let AI apps use Ahziael", on,
                "The AI can see the server's state, who is online and where, the server's and the game's logs, Ahziael's window and its help, take pictures "
                + "of the game windows, and put notes and pointers on the overlay. Only programs on this PC can reach it."),
            SwitchRow("Let the AI make changes too", changes,
                "The AI may also run chat commands as your wizard, send announcements, change server settings and press or move your overlay buttons. Off: it can only look."),
            SwitchRow("Let the AI click and type in the game", control,
                "The AI may click and press keys in a Wizard101 window, like a person would. Only while every game window plays on your own server: "
                + "the first time that can't be confirmed, the whole connector shuts off. Off by default."),
            SwitchRow("AI bar on the game", bar,
                "While the connector is on, a small bar at the top right of the game shows what the AI is doing, with a Stop AI button and a Changes switch."),
            _claudeState,
            WithHint(Row(
                    Action(Primary("Add Ahziael to Claude desktop"), async () => {
                        var folder = _manager.InstallFolder;
                        Say(await Task.Run(() => ClaudeSetup.AddToClaudeDesktop(folder)));
                    }),
                    Action(Plain("Copy setup for other AI apps"), () => CopyAsync(ClaudeSetup.OtherAppsSetup(_manager.InstallFolder, ClaudeChoices.UsablePort))),
                    Action(Plain("Copy the Claude Code line"), () => CopyAsync(ClaudeSetup.ClaudeCodeLine(ClaudeChoices.UsablePort)))),
                "\"Add Ahziael to Claude desktop\" puts Ahziael in Claude desktop's connectors (a copy of its settings file is kept as it was); quit Claude desktop fully "
                + "and open it again after. \"Copy setup for other AI apps\" copies the lines most other MCP apps take (paste them where the app lists its MCP servers). "
                + "Claude Code uses the line below."),
            line,
            SwitchRow("Port on this PC", port, "Only change it if another program already uses this port. It works at once."),
            Sub("What the AI did last (kept only while Ahziael is open):"),
            _claudeActivity,
            Sub("Ahziael never reads the game's memory or changes Wizard101's files: the AI sees the game windows the way a screenshot does, "
                + "and everything else comes from your server, the logs and Ahziael's own help. API keys, passwords, addresses and this PC's folder names are never sent.")));
    }

    /// <summary>Starts following the connector's choices; called once when Ahziael opens.</summary>
    private void ApplyClaude() {
        AiConnector.Changed += ShowClaudeState;
        AiConnector.Terminated += why => {
            ShowClaudeState();
            Say("The AI connector shut itself off: " + why + ". Turn it back on in Server > Ahziael > AI connector when you are ready.", isError: true);
        };
        AiConnector.Start(_manager.InstallFolder, isWindow: true, RunClaudeTool);
        ShowClaudeState();
    }

    private static void StopClaude() => AiConnector.Stop();

    private void ShowClaudeState() {
        var choices = ClaudeChoices;
        _claudeShowing = true;
        try {
            if (_claudeOn is not null) {
                _claudeOn.IsChecked = choices.On;
            }

            if (_claudeChanges is not null) {
                _claudeChanges.IsChecked = choices.Changes;
            }

            if (_claudeControl is not null) {
                _claudeControl.IsChecked = choices.GameControl;
                _claudeControl.IsEnabled = choices.On;
            }
        }
        finally {
            _claudeShowing = false;
        }

        var server = AiConnector.Server;
        _claudeState.Foreground = server is not null ? GOOD : MUTED;
        _claudeState.Text = AiConnector.Problem.Length > 0 && server is null && choices.On
            ? AiConnector.Problem
            : server is { } c
                ? $"● On, at {c.Address} (this PC only). " + (choices.GameControl ? "The AI may make changes and use the game." : choices.Changes ? "The AI may make changes." : "The AI can only look.")
                : choices.StoppedBecause.Length > 0
                    ? "● Off: it shut itself off because " + choices.StoppedBecause + "."
                    : "● Off.";
        var heard = AiConnector.Heard;
        _claudeActivity.Text = heard.Count == 0 ? "Nothing yet." : string.Join("\n", heard);
    }

    // ---------------------------------------------------------------------
    // The tools
    // ---------------------------------------------------------------------

    private static JsonObject ClaudeSaid(string text, bool error = false) => AiSharedTools.Said(text, error);

    private async Task<JsonObject> RunClaudeTool(string name, JsonObject a) {
        if (AiSharedTools.Gate(name, inWindow: true) is { } refused) {
            return refused;
        }

        var tool = ClaudeTools.All.First(t => t.Name == name);
        if (tool.Changes && IsRemote && tool.WindowOnly) {
            return ClaudeSaid("Ahziael is managing another PC's server right now; the AI's changes only work on this PC's own server.", error: true);
        }

        try {
            return await AiSharedTools.Run(_manager.InstallFolder, name, a) ?? await ClaudeTool(name, a);
        }
        catch (PanelException ex) {
            return ClaudeSaid(ex.Message, error: true);
        }
    }

    private async Task<JsonObject> ClaudeTool(string name, JsonObject a) {
        var manager = _manager;
        switch (name) {
            case "get_status":
                return ClaudeSaid(await ClaudeStatusAsync());
            case "list_players":
                return ClaudeSaid(ClaudePlayers());
            case "get_positions": {
                var file = PositionFile;
                var lines = await Task.Run(() => File.Exists(file) ? File.ReadAllLines(file) : []);
                return ClaudeSaid(ClaudePositions(lines));
            }
            case "take_ahziael_picture": {
                var (png, w, h) = PictureOfAhziael((int) (AiSharedTools.Num(a, "max_width") ?? 1280));
                return ClaudeTools.Picture(png, $"Ahziael's window, {w} x {h} pixels.");
            }
            case "read_server_log": {
                var count = Math.Clamp((int) (AiSharedTools.Num(a, "lines") ?? 80), 1, 500);
                var words = SearchText.Words(AiSharedTools.Str(a, "search"));
                var level = (AiSharedTools.Str(a, "level") ?? "").Trim();
                var lines = await Task.Run(() => manager.ReadLog());
                var shown = lines.Where(l => (level.Length == 0 || l.Level.Equals(level, StringComparison.OrdinalIgnoreCase))
                                             && (words.Length == 0 || words.All(SearchText.Normalize(l.Text).Contains)))
                    .TakeLast(count).Select(l => l.Count > 1 ? $"{l.Text}  (x{l.Count})" : l.Text).ToList();
                return ClaudeSaid(shown.Count == 0 ? (lines.Count == 0 ? "The server hasn't written a log yet." : "No log line matches.") : string.Join("\n", shown));
            }
            case "listen": {
                var only = (AiSharedTools.Str(a, "only") ?? "both").Trim().ToLowerInvariant();
                var words = SearchText.Words(AiSharedTools.Str(a, "search"));
                var most = Math.Clamp((int) (AiSharedTools.Num(a, "most") ?? 60), 1, 300);
                var said = new List<string>();
                if (only is "server" or "both") {
                    var lines = await Task.Run(() => manager.ReadLog());
                    var fresh = AiSharedTools.NewLines("server", lines.Select(l => l.Count > 1 ? $"{l.Text}  (x{l.Count})" : l.Text).ToList(), words, most);
                    said.Add(fresh.Count == 0 ? "Server: nothing new." : "Server (" + fresh.Count + " new):\n" + string.Join("\n", fresh));
                }

                if (only is "game" or "both") {
                    said.Add(await AiSharedTools.ListenToGame(manager.InstallFolder, words, most));
                }

                said.Add(_onlineLatest.Count == 0 ? "Online: nobody." : "Online: " + string.Join(", ", _onlineLatest.Select(p =>
                    (p.Wizard.Length > 0 ? p.Wizard : "(picking a wizard)") + (p.Zone.Length > 0 ? " in " + PlaceInWords(p.Zone) : "") + (p.InBattle ? " (in a battle)" : ""))));
                return ClaudeSaid(string.Join("\n\n", said));
            }
            case "read_ahziael_events": {
                var count = Math.Clamp((int) (AiSharedTools.Num(a, "count") ?? 20), 1, 200);
                var folder = manager.InstallFolder;
                var events = await Task.Run(() => AppLogs.ReadEvents(folder));
                return ClaudeSaid(events.Count == 0
                    ? "The Logs list is empty."
                    : string.Join("\n\n", events.Take(count).Select(e =>
                        $"{e.Time:yyyy-MM-dd HH:mm:ss} {e.Kind}: {e.What}" + (e.Version.Length > 0 ? $" (version {e.Version})" : "")
                        + (e.Details.Length > 0 ? "\n" + (e.Details.Length > 1500 ? e.Details[..1500] + "…" : e.Details) : ""))));
            }
            case "find_settings":
                return ClaudeSaid(await Task.Run(() => ClaudeSettings(manager, AiSharedTools.Str(a, "search") ?? "", Math.Clamp((int) (AiSharedTools.Num(a, "limit") ?? 40), 1, 300))));
            case "get_ahziael_guide":
                return ClaudeSaid(await Task.Run(() => AiGuideOverview() + "\n\n" + AiPagesText()));
            case "search_ahziael_help": {
                var limit = Math.Clamp((int) (AiSharedTools.Num(a, "limit") ?? 40), 1, 300);
                var search = AiSharedTools.Str(a, "search") ?? "";
                return ClaudeSaid(await Task.Run(() => AiSearchHelp(search, limit)));
            }
            case "list_chat_commands": {
                var words = SearchText.Words(AiSharedTools.Str(a, "search"));
                var found = AiCommandLines().Where(l => words.Length == 0 || words.All(SearchText.Normalize(l).Contains)).ToList();
                return ClaudeSaid(found.Count == 0 ? "No chat command matches." : string.Join("\n", found));
            }
            case "run_command": {
                var command = (AiSharedTools.Str(a, "command") ?? "").Trim();
                var wizard = (AiSharedTools.Str(a, "wizard_id") ?? "").Trim();
                manager.SendCommand(command, wizard.Length > 0 ? wizard : null!);
                Say($"The AI ran {command}");
                return ClaudeSaid(manager.TypesIntoGame
                    ? $"Typed {command} into the game's chat (the game plays on another server)."
                    : $"Sent {command} to the server; it runs as {(wizard.Length > 0 ? "wizard " + wizard : "the wizard playing on this PC")}. read_server_log shows the answer.");
            }
            case "announce": {
                var where = (AiSharedTools.Str(a, "where") ?? "both").Trim().ToLowerInvariant();
                manager.Announce(AiSharedTools.Str(a, "text") ?? "", where is "box" or "both", where is "chat" or "both");
                Say("The AI sent an announcement.");
                return ClaudeSaid($"Announced ({where}).");
            }
            case "change_setting": {
                var section = (AiSharedTools.Str(a, "section") ?? "").Trim();
                var key = (AiSharedTools.Str(a, "key") ?? "").Trim();
                var value = (AiSharedTools.Str(a, "value") ?? "").Trim();
                if (SecretSetting(key) || AiPrivateSetting(section, key)) {
                    return ClaudeSaid("The AI can't change passwords, keys or addresses. Change that one yourself on the Settings tab.", error: true);
                }

                var old = manager.GetSetting(section, key);
                var restart = await Task.Run(() => manager.SaveSettings([new Setting(section, key, value, "")]));
                Say($"The AI changed {section} > {key}.");
                return ClaudeSaid($"{section} > {key}: {old} -> {value}. " + (restart
                    ? "The server reads this one only when it starts, so it waits for a restart."
                    : InstalledCommands.IsServerRunning(manager.InstallFolder) ? "It is in use now." : "Saved; the server uses it when it starts."));
            }
            default:
                return ClaudeSaid("Ahziael doesn't have a tool called " + name, error: true);
        }
    }

    private async Task<string> ClaudeStatusAsync() {
        var manager = _manager;
        var (status, windows) = await Task.Run(() => (manager.Status(), ClaudeGameWindows.List()));
        var text = new StringBuilder();
        text.AppendLine($"{Edition.NAME} {SelfUpdate.CurrentVersion}.");
        text.AppendLine(RemoteSession.Current is { } remote
            ? $"Managing another PC's server ({remote.Label}): " + (status.Running ? "connected." : "not connected.")
            : "This PC's server is " + (status.Running ? status.Ready ? "on and ready." : "starting." : "off."));
        if (status.Randomizer is { } randomizer) {
            text.AppendLine("Randomizer: " + (randomizer ? "on." : "off."));
        }

        if (status.DieDelete is { } dieDelete) {
            text.AppendLine("Die Delete: " + (dieDelete ? "on." : "off."));
        }

        text.AppendLine(_onlineLatest.Count == 1 ? "1 player is online (list_players)." : $"{_onlineLatest.Count} players are online (list_players).");
        text.AppendLine(windows.Count == 0 ? "No Wizard101 window is open on this PC." : $"{windows.Count} Wizard101 window(s) open on this PC (list_game_windows).");
        text.AppendLine("Overlay: " + (OverlayHost.IsDrawing ? $"drawing on {OverlayHost.GameWindows} game window(s). " : "not drawing here. ") + OverlayHost.Link.Status);
        text.Append(AiStatusLine());
        return text.ToString();
    }

    /// <summary>What the AI may do, for get_status in both copies.</summary>
    internal static string AiStatusLine() {
        var c = ClaudeChoices;
        return (c.Changes ? "The AI may make changes" : "The AI can only look (changes are off)")
               + (c.GameControl ? "; it may also click and type in games on the player's own server." : "; clicking and typing in the game is off.");
    }

    // "11/23/26 20:40:58 [STAT] CORE_SEER ...": the fourth word is the area (cut to 15 letters by the game).
    internal static bool InGameArea(string line, string area) {
        var parts = line.Split(' ', 5, StringSplitOptions.RemoveEmptyEntries);
        return parts.Length > 3 && (parts[3].StartsWith(area, StringComparison.OrdinalIgnoreCase) || area.StartsWith(parts[3], StringComparison.OrdinalIgnoreCase));
    }

    private string ClaudePlayers() {
        if (_onlineLatest.Count == 0) {
            return "Nobody is online (or the server is off).";
        }

        return string.Join("\n", _onlineLatest.Select(p =>
            (p.Wizard.Length == 0 ? "(picking a wizard)" : p.Wizard)
            + $" | account {(p.Account.Length > 0 ? p.Account : "?")}"
            + (p.Level > 0 ? $" | level {p.Level}" : "") + (p.School.Length > 0 ? $" {p.School}" : "")
            + (p.Zone.Length > 0 ? $" | {PlaceInWords(p.Zone)} ({p.Zone})" : "")
            + (p.InBattle ? " | in a battle" : "")
            + (p.Since is { } since ? $" | online since {since:HH:mm}" : "")));
    }

    private static string ClaudePositions(string[] lines) {
        var shown = new List<string>();
        foreach (var line in lines) {
            var parts = line.Split('\t');
            if (parts.Length < 7) {
                continue;
            }

            var radians = double.TryParse(parts[5], NumberStyles.Float, CultureInfo.InvariantCulture, out var r) ? r : 0;
            shown.Add($"{parts[0]} | zone {parts[1]} | X {parts[2]} Y {parts[3]} Z {parts[4]} | facing {parts[5]} rad ({AiSharedTools.N(radians * 180 / Math.PI % 360)}°)"
                      + $" | last move {parts[6]}" + (parts.Length > 7 ? $" | {(parts[7] == "local" ? "plays on this PC" : "plays on another PC")}" : "")
                      + (parts.Length > 8 ? $" | wizard id {parts[8]}" : ""));
        }

        return shown.Count == 0 ? "No positions yet: nobody has moved since the server started (or it is off)." : string.Join("\n", shown);
    }

    internal static string ClaudeMinimap(ClaudeGameWindows.Window window, int limit) {
        if (OverlayMinimapData.For(window.Handle.ToInt64()) is not { } map) {
            return $"Game window #{window.Number} has no minimap data. The overlay only asks the server while its design shows a minimap (Play > Overlay).";
        }

        var text = new StringBuilder();
        text.AppendLine($"{map.Place}{(map.Zone.Length > 0 ? $" ({map.Zone})" : "")}: the wizard is at X {AiSharedTools.N(map.X)} Y {AiSharedTools.N(map.Y)}, facing {AiSharedTools.N(map.Yaw)} rad."
                        + (map.Stale ? " (Old: the server hasn't sent a new map for a while.)" : ""));
        if (map.Note.Length > 0) {
            text.AppendLine(map.Note);
        }

        foreach (var m in map.Marks.OrderBy(m => (m.X - map.X) * (m.X - map.X) + (m.Y - map.Y) * (m.Y - map.Y)).Take(limit)) {
            text.AppendLine($"{m.Kind} \"{m.Name}\"" + (m.Level > 0 ? $" level {m.Level}" : "") + (m.Job.Length > 0 ? $" ({m.Job})" : "")
                            + $" at X {AiSharedTools.N(m.X)} Y {AiSharedTools.N(m.Y)}" + (Math.Abs(m.Height) > 1 ? $", {AiSharedTools.N(m.Height)} {(m.Height > 0 ? "above" : "below")}" : ""));
        }

        if (map.Marks.Count > limit) {
            text.AppendLine($"…and {map.Marks.Count - limit} more further away.");
        }

        return text.ToString().TrimEnd();
    }

    internal static string ClaudeQuests(ClaudeGameWindows.Window window) {
        var key = window.Handle.ToInt64();
        if (OverlayQuestData.For(key) is not { } list) {
            return $"Game window #{window.Number} has no Quest Tracker data. The overlay only asks the server while its design shows a Quest Tracker (Play > Overlay).";
        }

        var text = new StringBuilder();
        text.AppendLine($"In {list.Place}." + (list.Stale ? " (Old: the server hasn't sent the quests for a while.)" : ""));
        if (list.Note.Length > 0) {
            text.AppendLine(list.Note);
        }

        var picked = OverlayQuestData.Pick(key);
        foreach (var q in list.Quests) {
            text.AppendLine($"{(q.Id == picked ? "[picked] " : "")}{q.Title} ({q.Kind}{(q.World.Length > 0 ? ", " + q.World : "")}{(q.Level > 0 ? $", level {q.Level}" : "")}){(q.Here ? ", something to do here" : "")}");
            foreach (var s in q.Steps) {
                text.AppendLine($"   - {s.Text}{(s.Where.Length > 0 ? $" ({s.Where})" : "")}{(s.Here ? " [here]" : "")}");
            }

            if (q.Way.Count > 0) {
                text.AppendLine("   way: " + string.Join(" > ", q.Way));
            }
        }

        if (OverlayQuestData.RouteFor(key) is { } route) {
            text.AppendLine($"Arrow: toward {route.To}{(route.Via.Length > 0 ? $" via {route.Via}" : "")} for {route.Title}; step spots: "
                            + string.Join(", ", route.Points.Take(8).Select(p => $"{p.Name} ({AiSharedTools.N(p.X)}, {AiSharedTools.N(p.Y)})")));
        }

        return text.ToString().TrimEnd();
    }

    private static readonly Regex s_secretKey = new("pass|secret|token|apikey|api_key|privatekey", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static bool SecretSetting(string key) => s_secretKey.IsMatch(key);

    private static string ClaudeSettings(ServerManager manager, string search, int limit) {
        if (!manager.IsInstalled) {
            throw new PanelException("Imlight.ini isn't there yet: the server isn't set up on this PC.");
        }

        var sections = manager.ReadSettings();
        var words = SearchText.Words(search);
        if (words.Length == 0) {
            return "Sections: " + string.Join(", ", sections.Select(s => $"{s.Section} ({s.Settings.Count})")) + ". Search for words to see settings.";
        }

        var found = sections.SelectMany(s => s.Settings)
            .Where(s => words.All(SearchText.Normalize($"{s.Section} {s.Key} {s.Value} {s.Help}").Contains)).ToList();
        if (found.Count == 0) {
            return "No setting matches.";
        }

        return string.Join("\n", found.Take(limit).Select(s =>
                   $"[{s.Section}] {s.Key} = {AiSafeValue(s.Section, s.Key, s.Value)}" + (ServerManager.NeedsRestart(s.Section, s.Key) ? " (needs a restart)" : "")
                   + (s.Help.Length > 0 ? $"\n   {(s.Help.Length > 400 ? s.Help[..400] + "…" : s.Help)}" : "")))
               + (found.Count > limit ? $"\n…and {found.Count - limit} more." : "");
    }

    private (byte[] Png, int Width, int Height) PictureOfAhziael(int maxWidth) {
        var scale = RenderScaling;
        var size = new PixelSize(Math.Max(1, (int) (ClientSize.Width * scale)), Math.Max(1, (int) (ClientSize.Height * scale)));
        var fit = Math.Min(1, Math.Max(200, maxWidth) / (double) size.Width);
        var outSize = new PixelSize(Math.Max(1, (int) (size.Width * fit)), Math.Max(1, (int) (size.Height * fit)));
        // The window's content first, at full size, then drawn over its background at the size asked for.
        using var layers = new RenderTargetBitmap(size, new Vector(96 * scale, 96 * scale));
        layers.Render(Content as Visual ?? this);
        using var picture = new RenderTargetBitmap(outSize, new Vector(96 * scale * fit, 96 * scale * fit));
        using (var ctx = picture.CreateDrawingContext()) {
            var all = new Rect(0, 0, ClientSize.Width, ClientSize.Height);
            ctx.FillRectangle(Background ?? Brushes.Black, all);
            ctx.DrawImage(layers, new Rect(0, 0, size.Width, size.Height), all);
        }

        using var stream = new MemoryStream();
        picture.Save(stream);
        return (stream.ToArray(), outSize.Width, outSize.Height);
    }

}
#endif
