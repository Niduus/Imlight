#if !HELLHOUND
using System;
using System.IO;
using System.Text.Json;

namespace Imlight.Setup;

/// <summary>
/// The AI connector's choices (Server > Ahziael > AI connector): on or off, whether the AI may change things, whether it
/// may click and type in the game, and the port on this PC. Kept in claude-connector.json in the install folder, so "Imlight.exe --mcp" (started by Claude desktop)
/// reads the same port. Off until the player turns it on. No key or password is ever kept here.
/// </summary>
internal sealed class ClaudeConnectorSettings {

    internal const string FILE = "claude-connector.json";
    internal const int DEFAULT_PORT = 47102;

    /// <summary>Let Claude use Ahziael (its connector listens on 127.0.0.1 only).</summary>
    public bool On { get; set; }

    /// <summary>Let Claude change things too (run commands, announce, change a setting), not only look.</summary>
    public bool Changes { get; set; }

    /// <summary>
    /// Let the AI click and press keys in a Wizard101 window too. Only ever for a game window whose every link goes to
    /// this PC's own server (<see cref="AiOwnServer"/>); the first time that can't be confirmed, the whole connector
    /// shuts off (<see cref="AiConnector.Terminate"/>). Off by default.
    /// </summary>
    public bool GameControl { get; set; }

    /// <summary>Why the connector last shut itself off (empty: it never did, or it was turned back on since).</summary>
    public string StoppedBecause { get; set; } = "";

    public int Port { get; set; } = DEFAULT_PORT;

    internal int UsablePort => Port is > 1024 and < 65536 ? Port : DEFAULT_PORT;

    internal static DateTime FileTime(string installFolder) {
        try {
            var path = Path.Combine(installFolder, FILE);
            return File.Exists(path) ? File.GetLastWriteTimeUtc(path) : DateTime.MinValue;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            return DateTime.MinValue;
        }
    }

    internal static ClaudeConnectorSettings Load(string installFolder) {
        try {
            var path = Path.Combine(installFolder, FILE);
            return File.Exists(path) ? JsonSerializer.Deserialize<ClaudeConnectorSettings>(File.ReadAllText(path)) ?? new() : new();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) {
            return new();
        }
    }

    internal void Save(string installFolder) {
        try {
            File.WriteAllText(Path.Combine(installFolder, FILE), JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            throw new PanelException($"That choice could not be saved ({ex.Message}). It goes back to how it was the next time Ahziael opens.");
        }
    }

}
#endif
