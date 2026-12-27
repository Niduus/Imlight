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
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Threading;
using Anthropic;
using Anthropic.Exceptions;
using Anthropic.Models.Messages;

namespace Imlight.Setup;

/// <summary>One line of an AI Guide chat: who said it and what.</summary>
internal sealed record AiGuideTurn(bool FromPlayer, string Text);

/// <summary>
/// The AI Guide's talk with an AI. Two ways, the person's pick: a free AI that runs on this PC (Ollama), so nothing leaves
/// the PC and no key is needed, or Claude with the person's own Anthropic key, saved in the install folder and sent nowhere
/// but to Anthropic. The guide is given no tools at all, so it can only answer in words: it cannot change Ahziael, the
/// server, its settings or any file. What it reads has private values blanked (<see cref="ManagerWindow.AiSafeValue"/>),
/// and every question is blanked the same way before it is sent.
/// </summary>
internal static class AiGuide {

    private const string SETTINGS_FILE = "ai-guide.json";

    internal const string LOCAL = "local";
    internal const string ANTHROPIC = "anthropic";

    /// <summary>Where a new key is made.</summary>
    internal const string KEYS_PAGE = "https://console.anthropic.com/settings/keys";

    /// <summary>Where credit is added (the API is paid as you go, apart from a Claude.ai subscription).</summary>
    internal const string BILLING_PAGE = "https://console.anthropic.com/settings/billing";

    /// <summary>Where the free AI that runs on this PC is downloaded.</summary>
    internal const string OLLAMA_PAGE = "https://ollama.com/download";

    /// <summary>The free AI on this PC answers here (Ollama's own address, this PC only).</summary>
    private const string OLLAMA_ADDRESS = "http://127.0.0.1:11434";

    /// <summary>The Claude models offered: its ID, the name the app shows, and a line on cost.</summary>
    internal static readonly (string Id, string Name, string Line)[] MODELS = [
        ("claude-sonnet-5-6", "Claude Sonnet 5.6 (balanced)",
            "Very good answers for a small price: a few cents for the first question, then about a cent each while you keep asking."),
        ("claude-opus-5-6", "Claude Opus 5.6 (best answers)",
            "The smartest, and the dearest: about twice Sonnet's price."),
        ("claude-haiku-5-5", "Claude Haiku 5.5 (cheapest)",
            "Quick and very cheap, for simple questions: well under a cent a question."),
    ];

    /// <summary>Free models for this PC, smallest first: its name in Ollama, the name the app shows, and what it needs.</summary>
    internal static readonly (string Id, string Name, string Line)[] LOCAL_MODELS = [
        ("qwen3.5:4b", "Qwen 3.5, 4B (recommended)", "Good answers on most gaming PCs (about 3 GB download, 6 GB of graphics memory is plenty)."),
        ("qwen3.5:0.8b", "Qwen 3.5, 0.8B (smallest)", "For older PCs: quick, but simpler answers (about 1 GB)."),
        ("qwen3.5:9b", "Qwen 3.5, 9B (better)", "Better answers for strong PCs (about 6 GB, 10 GB of graphics memory or more)."),
        ("gemma4:e4b", "Gemma 4, E4B", "Another good choice for most PCs (about 3 GB)."),
    ];

    internal sealed record Settings(string Provider, string Key, string Model, string LocalModel) {
        internal bool Ready => Provider == LOCAL || Key.Length > 0;
    }

    internal static Settings Load(string installFolder) {
        try {
            var path = Path.Combine(installFolder, SETTINGS_FILE);
            if (File.Exists(path)) {
                using var document = JsonDocument.Parse(File.ReadAllText(path));
                var root = document.RootElement;
                string Read(string name) => root.TryGetProperty(name, out var v) ? v.GetString() ?? "" : "";
                var key = Read("Key");
                var model = Read("Model");
                var local = Read("LocalModel");
                var saved = Read("Provider");
                var provider = saved is LOCAL or ANTHROPIC ? saved : key.Length > 0 ? ANTHROPIC : LOCAL;

                return new Settings(provider, key, Array.Exists(MODELS, x => x.Id == model) ? model : MODELS[0].Id,
                    local.Length > 0 ? local : LOCAL_MODELS[0].Id);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) {
            // A broken file counts as no choice yet; saving again replaces it.
        }

        return new Settings(LOCAL, "", MODELS[0].Id, LOCAL_MODELS[0].Id);
    }

    internal static void Save(string installFolder, Settings settings) {
        Directory.CreateDirectory(installFolder);
        File.WriteAllText(Path.Combine(installFolder, SETTINGS_FILE), JsonSerializer.Serialize(new Dictionary<string, string> {
            ["Provider"] = settings.Provider, ["Key"] = settings.Key, ["Model"] = settings.Model, ["LocalModel"] = settings.LocalModel,
        }));
    }

    /// <summary>Takes the saved key away (the other choices stay).</summary>
    internal static void Forget(string installFolder) {
        var kept = Load(installFolder);
        Save(installFolder, kept with { Key = "", Provider = LOCAL });
    }

    /// <summary>Whether a key looks like an Anthropic API key (they start "sk-ant-").</summary>
    internal static bool LooksLikeKey(string key) => key.StartsWith("sk-ant-", StringComparison.Ordinal) && key.Length > 20;

    /// <summary>The answer to the last question in the chat, a piece at a time as it is written.</summary>
    internal static IAsyncEnumerable<string> AskAsync(Settings settings, string reference, IReadOnlyList<AiGuideTurn> chat, CancellationToken cancel) {
        // The person's words are blanked like everything else before they leave Ahziael.
        var safe = chat.Select(t => t with { Text = AppLogs.Scrub(t.Text) }).ToList();
        return settings.Provider == ANTHROPIC ? AskClaudeAsync(settings, reference, safe, cancel) : AskLocalAsync(settings, reference, safe, cancel);
    }

    /// <summary>Whether the free AI is running on this PC, and which models it has.</summary>
    internal static async Task<(bool Running, List<string> Models)> LocalStateAsync() {
        try {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(3) };
            var json = JsonNode.Parse(await http.GetStringAsync(OLLAMA_ADDRESS + "/api/tags"));
            var models = (json?["models"] as JsonArray ?? []).Select(m => (string?) m?["name"] ?? "").Where(n => n.Length > 0).ToList();
            return (true, models);
        }
        catch (Exception) {
            return (false, []);
        }
    }

    private static async IAsyncEnumerable<string> AskLocalAsync(Settings settings, string reference, IReadOnlyList<AiGuideTurn> chat,
        [EnumeratorCancellation] CancellationToken cancel) {
        var messages = new JsonArray { new JsonObject { ["role"] = "system", ["content"] = reference } };
        foreach (var turn in chat) {
            messages.Add(new JsonObject { ["role"] = turn.FromPlayer ? "user" : "assistant", ["content"] = turn.Text });
        }

        var body = new JsonObject { ["model"] = settings.LocalModel, ["messages"] = messages, ["stream"] = true }.ToJsonString();
        using var http = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
        using var request = new HttpRequestMessage(HttpMethod.Post, OLLAMA_ADDRESS + "/api/chat") {
            Content = new StringContent(body, Encoding.UTF8, "application/json"),
        };
        HttpResponseMessage response;
        try {
            response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancel);
        }
        catch (HttpRequestException) {
            throw new PanelException("The free AI isn't running on this PC. Install Ollama with Get the free AI, open it once, then ask again.");
        }

        using var _ = response;
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound) {
            throw new PanelException($"The free AI doesn't have the model {settings.LocalModel} yet. Press Download the model, wait for it to finish, then ask again.");
        }

        if (!response.IsSuccessStatusCode) {
            throw new PanelException($"The free AI said no ({(int) response.StatusCode}). Open Ollama once and try again.");
        }

        using var stream = await response.Content.ReadAsStreamAsync(cancel);
        using var reader = new StreamReader(stream);
        while (await reader.ReadLineAsync(cancel) is { } line) {
            if (line.Length == 0) {
                continue;
            }

            JsonNode? piece;
            try {
                piece = JsonNode.Parse(line);
            }
            catch (JsonException) {
                continue;
            }

            if ((string?) piece?["error"] is { Length: > 0 } error) {
                throw new PanelException("The free AI stopped: " + AppLogs.Scrub(error));
            }

            if ((string?) piece?["message"]?["content"] is { Length: > 0 } text) {
                yield return text;
            }

            if ((bool?) piece?["done"] == true) {
                yield break;
            }
        }
    }

    /// <summary>Downloads a model into the free AI on this PC, saying how far it is.</summary>
    internal static async Task PullAsync(string model, Action<string> progress, CancellationToken cancel) {
        using var http = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
        using var request = new HttpRequestMessage(HttpMethod.Post, OLLAMA_ADDRESS + "/api/pull") {
            Content = new StringContent(new JsonObject { ["model"] = model, ["stream"] = true }.ToJsonString(), Encoding.UTF8, "application/json"),
        };
        HttpResponseMessage response;
        try {
            response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancel);
        }
        catch (HttpRequestException) {
            throw new PanelException("The free AI isn't running on this PC. Install Ollama with Get the free AI, open it once, then try again.");
        }

        using var _ = response;
        using var stream = await response.Content.ReadAsStreamAsync(cancel);
        using var reader = new StreamReader(stream);
        while (await reader.ReadLineAsync(cancel) is { } line) {
            JsonNode? piece;
            try {
                piece = JsonNode.Parse(line);
            }
            catch (JsonException) {
                continue;
            }

            if ((string?) piece?["error"] is { Length: > 0 } error) {
                throw new PanelException("The download stopped: " + AppLogs.Scrub(error));
            }

            var status = (string?) piece?["status"] ?? "";
            var total = (double?) piece?["total"] ?? 0;
            var done = (double?) piece?["completed"] ?? 0;
            progress(total > 0 ? $"{status}: {done / total:P0}" : status);
        }
    }

    private static async IAsyncEnumerable<string> AskClaudeAsync(Settings settings, string reference, IReadOnlyList<AiGuideTurn> chat,
        [EnumeratorCancellation] CancellationToken cancel) {
        var client = new AnthropicClient { ApiKey = settings.Key, BaseUrl = "https://api.anthropic.com" };
        // Always Anthropic itself: a base address set on the PC for other tools is not used, so the key goes nowhere else.
        var messages = new List<MessageParam>();
        foreach (var turn in chat) {
            messages.Add(turn.FromPlayer
                ? new UserMessageParam { Content = turn.Text }
                : new AssistantMessageParam { Content = turn.Text });
        }

        var parameters = new MessageCreateParams {
            Model = settings.Model,
            MaxTokens = 16000,
            System = new List<TextBlockParam> { new() { Text = reference, CacheControl = new CacheControlEphemeral() } },
            // The chat so far is cached too, so each new question only pays in full for itself.
            CacheControl = new CacheControlEphemeral(),
            OutputConfig = new OutputConfig { Effort = Effort.Low },
            Messages = messages,
        };

        var stream = client.Messages.CreateStreaming(parameters, cancel).GetAsyncEnumerator(cancel);
        var refused = false;
        try {
            while (true) {
                try {
                    if (!await stream.MoveNextAsync()) {
                        break;
                    }
                }
                catch (AnthropicUnauthorizedException) {
                    throw new PanelException("Anthropic did not accept the key. Check that it was copied whole, or make a new one with Get a key.");
                }
                catch (AnthropicForbiddenException) {
                    throw new PanelException("This key may not use that model. Pick another model, or check the key on Anthropic's site.");
                }
                catch (AnthropicRateLimitException) {
                    throw new PanelException("Anthropic says too many questions at once, or the account is out of credit. Wait a minute, " +
                                             "or add credit with Add credit.");
                }
                catch (AnthropicBadRequestException ex) when (ex.Message.Contains("credit", StringComparison.OrdinalIgnoreCase)) {
                    throw new PanelException("The Anthropic account has no credit left. Add some with Add credit, then ask again.");
                }
                catch (Anthropic5xxException) {
                    throw new PanelException("Anthropic is busy or down right now. Try again in a minute.");
                }
                catch (AnthropicIOException) {
                    throw new PanelException("Could not reach Anthropic. Check the internet connection and try again.");
                }

                var piece = stream.Current;
                if (piece.TryPickContentBlockDelta(out var delta) && delta.Delta.TryPickText(out var text)) {
                    yield return text.Text;
                }
                else if (piece.TryPickDelta(out var end) && end.Delta.StopReason is { } reason && reason.Raw() == "refusal") {
                    refused = true;
                }
            }
        }
        finally {
            await stream.DisposeAsync();
        }

        if (refused) {
            yield return "\n\n(The guide stopped here and would not answer this one. Try asking it another way.)";
        }
    }

}
