#if !HELLHOUND
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;

namespace Imlight.Setup;

/// <summary>
/// The tools Ahziael offers any AI app through its connector, in one list that Ahziael, the overlay on its own and the
/// "Imlight.exe --mcp" bridge all hand out. Tools that look are there while the connector is on; tools that change
/// something only work while "Let the AI make changes too" is on, and the game's mouse and keys only while "Let the AI
/// click and type in the game" is on and the game plays on this PC's own server. Nothing here reads the game's memory or
/// touches its files: the AI sees what Ahziael already sees (the server, its logs, the game's own log, the game windows on
/// this PC, what the overlay is told and Ahziael's own help).
/// </summary>
internal static class ClaudeTools {

    internal const string SERVER_NAME = "ahziael";

    /// <param name="Changes">Needs "Let the AI make changes too".</param>
    /// <param name="Control">Needs "Let the AI click and type in the game" (and the own-server check before each use).</param>
    /// <param name="WindowOnly">Needs Ahziael's window open (the overlay on its own can't answer it).</param>
    internal sealed record Tool(string Name, string Title, string Description, JsonObject Input, bool Changes = false, bool Control = false,
                                bool WindowOnly = false);

    private static JsonObject Props(params (string Name, string Type, string About)[] props) {
        var p = new JsonObject();
        foreach (var (name, type, about) in props) {
            p[name] = new JsonObject { ["type"] = type, ["description"] = about };
        }

        return new JsonObject { ["type"] = "object", ["properties"] = p };
    }

    private static JsonObject Needs(this JsonObject schema, params string[] names) {
        schema["required"] = new JsonArray(names.Select(n => (JsonNode) n).ToArray());
        return schema;
    }

    private const string WINDOW = "Which game window, by its number from list_game_windows (default: the first one).";
    private const string SPOT = "in the game window's pixels, as take_game_picture shows them (give picture_width when the picture was made smaller).";
    private const string PICTURE_WIDTH = "The width of the picture the spot was read from (default: the last take_game_picture of that window).";

    internal static readonly IReadOnlyList<Tool> All = [
        new("get_status", "What Ahziael sees now",
            "Ahziael's version, whether the server is on and ready (or which other PC's server Ahziael manages), Randomizer and Die Delete, how many players are online, the Wizard101 windows open on this PC, the overlay's link to the server, and what the AI may do (look, change, play).",
            Props()),
        new("list_players", "Who is online",
            "Everyone playing on the server now: account, wizard, level, school, zone (with its place name), whether in a battle, and since when.",
            Props(), WindowOnly: true),
        new("get_positions", "Where each wizard stands",
            "Each wizard's zone, X, Y, Z and facing (radians and degrees), the time of their last move, whether their game runs on this PC, and their wizard id, as the server last wrote them (positions.txt).",
            Props(), WindowOnly: true),
        new("list_game_windows", "The Wizard101 windows on this PC",
            "Each open Wizard101 game window: its number (use it with the other game tools), title, the size of its inside and where that is on the screen, its display scale, whether it is minimized, and the server it is connected to.",
            Props()),
        new("take_game_picture", "Take a picture of a game window",
            "A picture of the inside of one Wizard101 window as it is right now (no window frame). By default the game alone, without Ahziael's overlay; with_overlay shows what the player sees, overlay included (the window must not be covered by another).",
            Props(("window", "integer", WINDOW),
                ("with_overlay", "boolean", "Include Ahziael's overlay (copies the screen there). Default false."),
                ("max_width", "integer", "Widest the picture may be, in pixels (default 1280)."))),
        new("take_ahziael_picture", "Take a picture of Ahziael",
            "A picture of Ahziael's own window as it is on screen now (the page that is open, its cards and messages).",
            Props(("max_width", "integer", "Widest the picture may be, in pixels (default 1280).")), WindowOnly: true),
        new("get_minimap", "What the overlay minimap knows",
            "For one game window: the place, the wizard's spot and facing, and the people, creatures, doors and other marks the server sent the overlay's minimap (name, kind, level, job, X, Y, height). Only while that window's overlay shows a minimap.",
            Props(("window", "integer", WINDOW), ("limit", "integer", "Most marks to list (default 80)."))),
        new("get_quest_tracker", "What the Quest Tracker shows",
            "For one game window: the quests the overlay's Quest Tracker shows (title, kind, world, level), their steps and where each step goes, the picked quest and its way there. Only while that window's overlay shows a Quest Tracker.",
            Props(("window", "integer", WINDOW))),
        new("read_server_log", "Read the server's log",
            "The latest lines of the server's log (repeats folded into one line with a count).",
            Props(("lines", "integer", "How many lines (default 80, most 500)."),
                ("search", "string", "Only lines with all these words (optional)."),
                ("level", "string", "Only this level: INF, WRN, ERR, DBG or FTL (optional).")), WindowOnly: true),
        new("read_game_log", "Read Wizard101's own log",
            "The latest lines of the log Wizard101 writes about itself (WizardClient.log): zones loading, combat windows, quests, cinematics, errors. Read only; Ahziael never changes it.",
            Props(("lines", "integer", "How many lines (default 80, most 500)."),
                ("search", "string", "Only lines with all these words (optional)."),
                ("area", "string", "Only one area of the game, such as ClientDuel, CORE_SEER, CLIENT_QUEST, Cinematics, GUI or Spell (optional)."))),
        new("read_ahziael_events", "Read Ahziael's Logs list",
            "Ahziael's crashes, errors and refusals and the server's crash reports from Server > Logs, newest first.",
            Props(("count", "integer", "How many (default 20).")), WindowOnly: true),
        new("find_settings", "Find server settings",
            "Server settings (Imlight.ini) whose section, name, value or help text has these words, with their values and help. Values that look like passwords or keys are hidden.",
            Props(("search", "string", "Words to look for (empty lists the sections)."), ("limit", "integer", "Most to list (default 40).")), WindowOnly: true),
        new("run_command", "Run a chat command",
            "Runs a chat command (such as .elixir50 or .tp WC_Hub) as the wizard playing on this PC, the way Ahziael's command box does. Needs \"Let the AI make changes too\".",
            Props(("command", "string", "The command, with its dot."), ("wizard_id", "string", "Only this wizard (its id from get_positions) runs it (optional).")).Needs("command"), Changes: true, WindowOnly: true),
        new("announce", "Announce to the server",
            "Shows an announcement to everyone playing: a box on screen, a chat line, or both. Needs \"Let the AI make changes too\".",
            Props(("text", "string", "What to announce."), ("where", "string", "box, chat or both (default both).")).Needs("text"), Changes: true, WindowOnly: true),
        new("change_setting", "Change a server setting",
            "Changes one setting already in Imlight.ini (see find_settings). The server uses most settings at once; the answer says when one waits for a restart. Needs \"Let the AI make changes too\".",
            Props(("section", "string", "The section, as find_settings shows it."), ("key", "string", "The setting's name."), ("value", "string", "Its new value.")).Needs("section", "key", "value"), Changes: true, WindowOnly: true),

        // Ahziael's own help, so the AI can explain how it works. No private values: addresses, keys, passwords and this
        // PC's folder names are blanked.
        new("get_ahziael_guide", "How Ahziael works",
            "Ahziael's own guide: how the app, the server and the game fit together, and every page and tab with what it is for. Read this first to explain Ahziael or to find where something is.",
            Props(), WindowOnly: true),
        new("search_ahziael_help", "Search Ahziael's help",
            "Searches Ahziael's pages, guides, chat commands, what each server setting does, and the latest changes, for these words. Values that could be private are hidden.",
            Props(("search", "string", "Words to look for."), ("limit", "integer", "Most lines to list (default 40).")).Needs("search"), WindowOnly: true),
        new("list_chat_commands", "The chat commands",
            "Every chat command the server knows (typed in the game's chat, with a dot), what it does and who may use it.",
            Props(("search", "string", "Only commands with these words (optional).")), WindowOnly: true),

        new("get_custom_overrides", "The Custom Overrides folder",
            "Where the server's Custom Overrides folder is, its rules for AI agents (AGENTS.md) and the files in it. Make changes to Ahziael's game data there, never in the base files: a file there at the same path is read instead of Ahziael's own, and deleting it brings Ahziael's back.",
            Props(("rules", "boolean", "Include the folder's AGENTS.md rules (default true)."))),

        // Ears: what happened since the AI last listened.
        new("listen", "What happened since last time",
            "New lines since the last listen: the server's log (logins, zones, battles, commands, chat the server writes down) and the game's own log (zones loading, battles, quests, cinematics), with who is online. The first listen gives the last few of each. Ahziael can't hear the game's sound.",
            Props(("only", "string", "server, game or both (default both)."), ("search", "string", "Only lines with all these words (optional)."), ("most", "integer", "Most lines of each (default 60)."))),

        // The overlay: show the player something, and its pieces.
        new("show_note_on_game", "Show a note on the game",
            "Puts a short note at the top of a game window, over the game, marked as from the AI. It goes away by itself.",
            Props(("text", "string", "The note (at most 300 letters)."), ("window", "integer", WINDOW + " 0 shows it on every game window."),
                ("seconds", "integer", "How long it shows (default 20, most 300).")).Needs("text")),
        new("point_at_game", "Point at a spot on the game",
            "Draws a ring at a spot on a game window, with a few words under it, so the player sees what the AI means. It goes away by itself.",
            Props(("x", "integer", "Across, " + SPOT), ("y", "integer", "Down, " + SPOT), ("label", "string", "A few words under the ring (optional)."),
                ("window", "integer", WINDOW), ("seconds", "integer", "How long it shows (default 15, most 120)."), ("picture_width", "integer", PICTURE_WIDTH)).Needs("x", "y")),
        new("clear_game_marks", "Take the AI's notes and rings away",
            "Takes every note and ring the AI put on the game away at once.",
            Props(("window", "integer", "Only this game window (default: all)."))),
        new("list_overlay_pieces", "The overlay's pieces",
            "The player's own overlay design: each text, box, button, minimap and Quest Tracker with its id, name, kind, whether it shows, where it sits and what a button does.",
            Props()),
        new("press_overlay_button", "Press an overlay button",
            "Presses one of the player's own overlay buttons on a game window, as a click would (its command, cheat or action). Needs \"Let the AI make changes too\".",
            Props(("button", "string", "The button's id or name, from list_overlay_pieces."), ("window", "integer", WINDOW)).Needs("button"), Changes: true),
        new("set_overlay_piece", "Show, hide or move an overlay piece",
            "Shows or hides one of the player's own overlay pieces, or moves it (in the overlay's 1280 x 720 design, from its corner). Saved like a change in the designer. Needs \"Let the AI make changes too\".",
            Props(("piece", "string", "The piece's id or name, from list_overlay_pieces."), ("visible", "boolean", "Show (true) or hide (false) (optional)."),
                ("x", "number", "New X in the design (optional)."), ("y", "number", "New Y in the design (optional).")).Needs("piece"), Changes: true),

        // Hands on the game: only with "Let the AI click and type in the game", and only on this PC's own server.
        new("game_click", "Click in the game",
            "Clicks at a spot in a game window, like a person with the mouse (the mouse goes back after). Needs \"Let the AI click and type in the game\"; each click first checks that the game plays on this PC's own server, and if that can't be confirmed the whole connector shuts off.",
            Props(("x", "integer", "Across, " + SPOT), ("y", "integer", "Down, " + SPOT), ("button", "string", "left, right or middle (default left)."),
                ("double", "boolean", "A double click (default false)."), ("window", "integer", WINDOW), ("picture_width", "integer", PICTURE_WIDTH)).Needs("x", "y"), Control: true),
        new("game_press_key", "Press keys in the game",
            "Presses a key or keys together in a game window, such as \"w\" (held to walk), \"space\", \"enter\", \"escape\", \"ctrl+a\" or \"f1\". Alt+F4 and the Windows key are never pressed. Same rules as game_click.",
            Props(("keys", "string", "The key, or keys joined with +."), ("hold_ms", "integer", "How long to hold them, in milliseconds (default 80, most 5000)."), ("window", "integer", WINDOW)).Needs("keys"), Control: true),
        new("game_type", "Type in the game",
            "Types words into a game window, for the chat box once it is open (press enter with game_press_key to open it and to send). Same rules as game_click.",
            Props(("text", "string", "The words (at most 400 letters)."), ("window", "integer", WINDOW)).Needs("text"), Control: true),
    ];

    /// <summary>A tool's arguments, short enough for a line on the card.</summary>
    internal static string Short(JsonObject args) {
        var text = args.Count == 0 ? "" : args.ToJsonString();
        return text.Length > 120 ? text[..120] + "…" : text;
    }

    /// <summary>The tools as MCP's tools/list answer has them.</summary>
    internal static JsonObject ListResult() {
        var tools = new JsonArray();
        foreach (var t in All) {
            tools.Add(new JsonObject {
                ["name"] = t.Name,
                ["title"] = t.Title,
                ["description"] = t.Description,
                ["inputSchema"] = t.Input.DeepClone(),
                ["annotations"] = new JsonObject {
                    ["title"] = t.Title,
                    ["readOnlyHint"] = !t.Changes && !t.Control,
                    ["destructiveHint"] = false,
                    ["openWorldHint"] = false,
                },
            });
        }

        return new JsonObject { ["tools"] = tools };
    }

    internal static readonly string[] Versions = ["2025-11-25", "2025-06-18", "2025-03-26", "2024-11-05"];

    internal static JsonObject InitializeResult(JsonNode? request) {
        var asked = request?["params"]?["protocolVersion"]?.GetValue<string>();
        return new JsonObject {
            ["protocolVersion"] = asked is not null && Versions.Contains(asked) ? asked : Versions[0],
            ["capabilities"] = new JsonObject { ["tools"] = new JsonObject { ["listChanged"] = false } },
            ["serverInfo"] = new JsonObject { ["name"] = SERVER_NAME, ["title"] = Edition.NAME, ["version"] = SelfUpdate.CurrentVersion.ToString() },
            ["instructions"] = "Ahziael is the app, made by Niduus, that runs a personal Wizard101 server (Imlight) on this PC and draws an overlay over the real Wizard101 game. "
                               + "Start with get_status. To explain Ahziael or find where something is, read get_ahziael_guide and search_ahziael_help. "
                               + "Eyes: list_game_windows numbers the game windows; take_game_picture shows one; the minimap, Quest Tracker and positions come from the server. "
                               + "To change game data, read get_custom_overrides first and work only in that folder, never in the base files. "
                               + "Ears: listen gives what happened since last time (server and game logs). "
                               + "Showing the player: show_note_on_game and point_at_game draw on the overlay. "
                               + "Hands: game_click, game_press_key and game_type work only when the player allows them and the game plays on this PC's own server; "
                               + "if that can't be confirmed, the whole connector shuts off at once. "
                               + "Ahziael does not read the game's memory or change its files, so the camera and the game's own windows are only in the pictures. "
                               + "Never ask for or repeat passwords, keys or addresses.",
        };
    }

    internal static JsonObject Text(string text, bool error = false) => new() {
        ["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = text }),
        ["isError"] = error,
    };

    internal static JsonObject Picture(byte[] png, string words) => new() {
        ["content"] = new JsonArray(
            new JsonObject { ["type"] = "image", ["data"] = System.Convert.ToBase64String(png), ["mimeType"] = "image/png" },
            new JsonObject { ["type"] = "text", ["text"] = words }),
        ["isError"] = false,
    };

    internal static JsonObject Reply(JsonNode? id, JsonNode result) => new() { ["jsonrpc"] = "2.0", ["id"] = id?.DeepClone(), ["result"] = result };

    internal static JsonObject Fail(JsonNode? id, int code, string message) => new() {
        ["jsonrpc"] = "2.0", ["id"] = id?.DeepClone(), ["error"] = new JsonObject { ["code"] = code, ["message"] = message },
    };

}
#endif
