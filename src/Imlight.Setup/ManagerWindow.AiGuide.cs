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
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Imlight.Setup.Blocks;

namespace Imlight.Setup;

/// <summary>
/// The AI Guide page: ask an AI what Ahziael can do, where things are and what the server does, with a free AI on this PC
/// or Claude with your own key. It is a guide only: it is given no tools, so its answers are words and nothing it says is
/// run. The reference it reads is made from what the app already knows (its pages, commands, guides, settings and patch
/// notes, through <see cref="AiGuideOverview"/> and the other help parts), with private values blanked, so its answers
/// follow the app as it changes and never hold an address, key, password or this PC's folder names.
/// </summary>
internal sealed partial class ManagerWindow {

    private const string AI_GUIDE = "AI Guide";

    /// <summary>
    /// Whether the AI Guide shows. Off: no menu button, no search result and nothing is ever sent anywhere. Back on in
    /// v0.11.0, with the privacy lock (private values blanked in everything it reads and every question) and a free AI
    /// that runs on this PC.
    /// </summary>
#if HELLHOUND
    private static readonly bool AI_GUIDE_ON = false;
#else
    private static readonly bool AI_GUIDE_ON = true;
#endif

    private readonly ComboBox _aiProvider = new() { MinWidth = 260 };
    private readonly ComboBox _aiLocalModel = new() { MinWidth = 260 };
    private readonly TextBlock _aiLocalLine = new() { Foreground = MUTED, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _aiLocalState = new() { TextWrapping = TextWrapping.Wrap };
    private Section? _aiLocalCard;

    private readonly TextBox _aiKey = new() { Watermark = "Paste your key here (it starts with sk-ant-)", PasswordChar = '•', MinWidth = 320 };
    private readonly ComboBox _aiModel = new() { MinWidth = 260 };
    private readonly TextBlock _aiModelLine = new() { Foreground = MUTED, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _aiKeyState = new() { TextWrapping = TextWrapping.Wrap };
    private readonly StackPanel _aiChat = new() { Spacing = 10 };
    private readonly ScrollViewer _aiChatScroll = new() { MinHeight = 260, MaxHeight = 560 };
    private readonly WrapPanel _aiStarters = new();
    private readonly TextBox _aiQuestion = new() {
        Watermark = "Ask anything about Ahziael or your server. Enter sends; Shift+Enter starts a new line.",
        AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 44, MaxHeight = 140,
    };
    private readonly Button _aiAsk = Primary("Ask");
    private readonly Button _aiStop = Plain("Stop");
    private Section? _aiKeyCard;
    private readonly List<AiGuideTurn> _aiTurns = [];
    private CancellationTokenSource? _aiCancel;
    private string? _aiReference;

    private static readonly string[] s_aiStarters = [
        "What can Ahziael do?",
        "How do I start the server and play?",
        "How do I make a custom boss?",
        "Which settings change how battles work?",
        "How do I let a friend join my server?",
        "What does randomizer mode change?",
    ];

    private Control AiGuidePage() {
        var settings = AiGuide.Load(_manager.InstallFolder);
        string[] providers = [AiGuide.LOCAL, AiGuide.ANTHROPIC];
        _aiProvider.ItemsSource = new[] { "Free AI on this PC (nothing leaves the PC)", "Claude, with my own Anthropic key" };
        _aiProvider.SelectedIndex = Math.Max(0, Array.IndexOf(providers, settings.Provider));
        _aiLocalModel.ItemsSource = AiGuide.LOCAL_MODELS.Select(m => m.Name).ToArray();
        _aiLocalModel.SelectedIndex = Math.Max(0, Array.FindIndex(AiGuide.LOCAL_MODELS, m => m.Id == settings.LocalModel));
        _aiLocalLine.Text = AiGuide.LOCAL_MODELS[_aiLocalModel.SelectedIndex].Line;
        _aiKey.Text = settings.Key;
        _aiModel.ItemsSource = AiGuide.MODELS.Select(m => m.Name).ToArray();
        _aiModel.SelectedIndex = Math.Max(0, Array.FindIndex(AiGuide.MODELS, m => m.Id == settings.Model));
        _aiModelLine.Text = AiGuide.MODELS[_aiModel.SelectedIndex].Line;

        void Keep(Func<AiGuide.Settings, AiGuide.Settings> change) => _ = Guard(() => {
            AiGuide.Save(_manager.InstallFolder, change(AiGuide.Load(_manager.InstallFolder)));
            return Task.CompletedTask;
        });

        _aiProvider.SelectionChanged += (_, _) => {
            if (_aiProvider.SelectedIndex < 0) {
                return;
            }

            var provider = providers[_aiProvider.SelectedIndex];
            Keep(s => s with { Provider = provider });
            ShowAiProvider(provider);
        };
        _aiLocalModel.SelectionChanged += (_, _) => {
            if (_aiLocalModel.SelectedIndex < 0) {
                return;
            }

            _aiLocalLine.Text = AiGuide.LOCAL_MODELS[_aiLocalModel.SelectedIndex].Line;
            var model = AiGuide.LOCAL_MODELS[_aiLocalModel.SelectedIndex].Id;
            Keep(s => s with { LocalModel = model });
            _ = Guard(ShowAiLocalStateAsync);
        };
        _aiModel.SelectionChanged += (_, _) => {
            if (_aiModel.SelectedIndex < 0) {
                return;
            }

            _aiModelLine.Text = AiGuide.MODELS[_aiModel.SelectedIndex].Line;
            var model = AiGuide.MODELS[_aiModel.SelectedIndex].Id;
            Keep(s => s with { Model = model });
        };

        var whichCard = Fold("chat", AI_GUIDE, "Which AI",
            "Pick the AI that answers. The free one runs on this PC, needs no account and sends nothing anywhere. Claude gives better answers and needs your own key.",
            SwitchRow("The AI", _aiProvider, null),
            Sub("Whichever you pick, what the guide reads has every private value blanked first (addresses, passwords, keys, accounts and your PC's folder names), "
                + "and so does every question you ask."));

        string[] localHowTo = [
            "Press Get the free AI. Ollama's website opens; download it for Windows and install it (it is free and runs on this PC).",
            "Pick a model below (the recommended one suits most PCs) and press Download the model. It downloads once, a few GB.",
            "Ask away. Answers come from your own PC, so they are free and private; a weaker PC answers more slowly.",
        ];
        var localSteps = new StackPanel { Spacing = 4 };
        for (var i = 0; i < localHowTo.Length; i++) {
            localSteps.Children.Add(new TextBlock { Text = $"{i + 1}. {localHowTo[i]}", TextWrapping = TextWrapping.Wrap });
        }

        var pull = Primary("Download the model");
        _aiLocalCard = Fold("download", AI_GUIDE, "The free AI on this PC",
            "Ollama runs AI models on your own PC. Ahziael talks to it on this PC only.",
            _aiLocalState,
            localSteps,
            new WrapPanel {
                Children = {
                    Spaced(Action(Plain("Get the free AI"), () => { OpenInBrowser(AiGuide.OLLAMA_PAGE); return Task.CompletedTask; })),
                    Spaced(Action(pull, async () => {
                        var model = AiGuide.LOCAL_MODELS[Math.Max(0, _aiLocalModel.SelectedIndex)].Id;
                        pull.IsEnabled = false;
                        try {
                            await AiGuide.PullAsync(model, said => Dispatcher.UIThread.Post(() => _aiLocalState.Text = said), CancellationToken.None);
                            Say($"{model} is ready. Ask the guide anything.");
                        }
                        finally {
                            pull.IsEnabled = true;
                            await ShowAiLocalStateAsync();
                        }
                    })),
                    Spaced(Action(Plain("Check again"), ShowAiLocalStateAsync)),
                },
            },
            SwitchRow("Model", _aiLocalModel, null),
            _aiLocalLine);

        var steps = new StackPanel { Spacing = 4 };
        string[] howTo = [
            "Press Get a key. Anthropic's website opens in your browser. Sign up, or log in if you have an account (an email address is enough).",
            "Press Add credit and add a small amount, such as $5. You pay only for the questions you ask. A Claude.ai Pro or Max plan does not cover this; it is billed separately.",
            "On the API keys page, press Create Key, name it Ahziael, and press Copy. The key starts with sk-ant- and is only shown once.",
            "Paste it in the box below and press Save key. That's it: ask away.",
        ];
        for (var i = 0; i < howTo.Length; i++) {
            steps.Children.Add(new TextBlock { Text = $"{i + 1}. {howTo[i]}", TextWrapping = TextWrapping.Wrap });
        }

        _aiKeyCard = Fold("key", AI_GUIDE, "Your Claude key",
            "Claude, made by Anthropic, with your own key. No key comes with Ahziael.",
            _aiKeyState,
            Sub("No key yet? Four steps:"),
            steps,
            new WrapPanel {
                Children = {
                    Spaced(Action(Plain("Get a key"), () => { OpenInBrowser(AiGuide.KEYS_PAGE); return Task.CompletedTask; })),
                    Spaced(Action(Plain("Add credit"), () => { OpenInBrowser(AiGuide.BILLING_PAGE); return Task.CompletedTask; })),
                },
            },
            new WrapPanel {
                Children = {
                    Spaced(_aiKey),
                    Spaced(Action(Primary("Save key"), SaveAiKeyAsync)),
                    Spaced(Danger(Action(Plain("Remove key"), RemoveAiKeyAsync))),
                },
            },
            SwitchRow("Model", _aiModel, null),
            _aiModelLine,
            Sub("The guide reads all of Ahziael's help with every chat, which is why the first question costs more. After about five minutes " +
                "without a question, the next one costs like a first one again."),
            Sub("Your key is saved only on this PC, in Ahziael's own folder, and is sent only to Anthropic when you ask a question."));
        ShowAiKeyState(settings.Key);
        ShowAiProvider(settings.Provider);
        _ = Guard(ShowAiLocalStateAsync);

        foreach (var starter in s_aiStarters) {
            var question = starter;
            _aiStarters.Children.Add(Spaced(Action(Plain(question), () => AskAiAsync(question))));
        }

        Action(_aiAsk, () => AskAiAsync(_aiQuestion.Text ?? ""));
        Action(_aiStop, () => {
            _aiCancel?.Cancel();

            return Task.CompletedTask;
        });
        _aiStop.IsVisible = false;
        _aiQuestion.AddHandler(KeyDownEvent, (_, e) => {
            if (e.Key == Key.Enter && !e.KeyModifiers.HasFlag(KeyModifiers.Shift)) {
                e.Handled = true;
                if (_aiAsk.IsEnabled && _aiCancel is null) {
                    _ = Guard(() => AskAiAsync(_aiQuestion.Text ?? ""));
                }
            }
        }, RoutingStrategies.Tunnel);

        _aiChatScroll.Content = _aiChat;
        ShowAiWelcome();

        var chatCard = Fold("chat", AI_GUIDE, "Ask the guide",
            "It explains Ahziael and the server in plain words, and tells you where to click. It only reads and explains: it cannot change Ahziael, " +
            "your settings, the server or any file.",
            _aiStarters,
            Card(_aiChatScroll),
            new DockPanel {
                Children = {
                    WithDock(WithMargin(new StackPanel {
                        Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Bottom,
                        Children = { _aiStop, _aiAsk, Action(Plain("New chat"), NewAiChatAsync) },
                    }, new Thickness(10, 0, 0, 0)), Dock.Right),
                    _aiQuestion,
                },
            },
            Sub("The guide knows Ahziael's pages, chat commands, guides, your server's settings and the latest changes. It can still be wrong now and then, " +
                "so check before relying on it."));

        return new DockPanel {
            Children = {
                WithDock(ManagerTheme.PageHeader("chat", ManagerTheme.Accent(AI_GUIDE), AI_GUIDE,
                    "Ask anything about " + Edition.NAME + " and your server, in plain words. It explains; it never changes anything."), Dock.Top),
                Page(whichCard, _aiLocalCard, _aiKeyCard, chatCard),
            },
        };
    }

    private void ShowAiProvider(string provider) {
        _aiLocalCard!.IsVisible = provider == AiGuide.LOCAL;
        _aiKeyCard!.IsVisible = provider == AiGuide.ANTHROPIC;
    }

    private async Task ShowAiLocalStateAsync() {
        var (running, models) = await AiGuide.LocalStateAsync();
        var wanted = AiGuide.LOCAL_MODELS[Math.Max(0, _aiLocalModel.SelectedIndex)].Id;
        var has = models.Any(m => m == wanted || m == wanted + ":latest");
        _aiLocalState.Text = !running
            ? "The free AI isn't running on this PC yet. Follow the steps below (if it is installed, open Ollama once)."
            : has ? $"Ready: the free AI is running and has {wanted}." : $"The free AI is running, but {wanted} isn't downloaded yet: press Download the model.";
        _aiLocalState.Foreground = running && has ? ManagerTheme.Accent("good") : ManagerTheme.Accent("warn");
        _aiLocalCard?.SetOpen(!(running && has));
    }

    private void ShowAiKeyState(string key) {
        var has = key.Length > 0;
        _aiKeyState.Text = has
            ? "A key is saved. You're ready to ask."
            : "No key saved yet. Follow the steps below to get one; it takes a few minutes.";
        _aiKeyState.Foreground = has ? ManagerTheme.Accent("good") : ManagerTheme.Accent("warn");
        // With a key saved the section folds shut, so the chat has the room.
        _aiKeyCard?.SetOpen(!has);
    }

    private Task SaveAiKeyAsync() {
        var key = (_aiKey.Text ?? "").Trim();
        if (!AiGuide.LooksLikeKey(key)) {
            throw new PanelException("That doesn't look like an Anthropic key. It starts with sk-ant- and is long; copy it again with the Copy button.");
        }

        var model = AiGuide.MODELS[Math.Max(0, _aiModel.SelectedIndex)].Id;
        AiGuide.Save(_manager.InstallFolder, AiGuide.Load(_manager.InstallFolder) with { Provider = AiGuide.ANTHROPIC, Key = key, Model = model });
        _aiKey.Text = key;
        ShowAiKeyState(key);
        Say("Key saved on this PC. Ask the guide anything.");

        return Task.CompletedTask;
    }

    private async Task RemoveAiKeyAsync() {
        if (!await ConfirmAsync("Remove the saved key from this PC? The key itself keeps working on Anthropic's site until you delete it there.")) {
            return;
        }

        AiGuide.Forget(_manager.InstallFolder);
        _aiKey.Text = "";
        ShowAiKeyState("");
        Say("Key removed from this PC.");
    }

    private Task NewAiChatAsync() {
        _aiCancel?.Cancel();
        _aiTurns.Clear();
        // The settings may have changed since; the next question reads them again.
        _aiReference = null;
        ShowAiWelcome();

        return Task.CompletedTask;
    }

    private void ShowAiWelcome() {
        _aiChat.Children.Clear();
        _aiChat.Children.Add(AiBubble(false,
            $"Hi! I'm the {Edition.NAME} guide. Ask me what any page or setting does, how to make customs or cheats, which chat command does what, " +
            "or what the server is doing behind the scenes. I can't change anything myself, but I'll tell you exactly where to click."));
        _aiStarters.IsVisible = true;
    }

    private static Border AiBubble(bool fromPlayer, string text) => new() {
        Background = fromPlayer ? ManagerTheme.Brush(ManagerTheme.AccentColor(AI_GUIDE), 46) : ManagerTheme.SURFACE_HIGH_BRUSH,
        CornerRadius = new CornerRadius(ManagerTheme.RADIUS_SMALL), Padding = new Thickness(14, 10),
        HorizontalAlignment = fromPlayer ? HorizontalAlignment.Right : HorizontalAlignment.Left,
        Margin = fromPlayer ? new Thickness(80, 0, 0, 0) : new Thickness(0, 0, 80, 0),
        Child = new SelectableTextBlock { Text = text, TextWrapping = TextWrapping.Wrap },
    };

    private async Task AskAiAsync(string question) {
        question = question.Trim();
        if (question.Length == 0 || _aiCancel is not null) {
            return;
        }

        var settings = AiGuide.Load(_manager.InstallFolder);
        if (!settings.Ready) {
            _aiKeyCard?.SetOpen(true);
            throw new PanelException("Save your Anthropic key first (Your Claude key, above), or pick the free AI on this PC.");
        }

        _aiStarters.IsVisible = false;
        _aiQuestion.Text = "";
        _aiTurns.Add(new AiGuideTurn(true, question));
        _aiChat.Children.Add(AiBubble(true, question));
        var bubble = AiBubble(false, "Thinking…");
        var answerText = (SelectableTextBlock) bubble.Child!;
        _aiChat.Children.Add(bubble);
        _aiChatScroll.ScrollToEnd();

        _aiCancel = new CancellationTokenSource();
        _aiAsk.IsEnabled = false;
        _aiStop.IsVisible = true;
        var answer = new StringBuilder();
        try {
            _aiReference ??= await Task.Run(BuildAiReference);
            await foreach (var piece in AiGuide.AskAsync(settings, _aiReference, _aiTurns, _aiCancel.Token)) {
                answer.Append(piece);
                answerText.Text = answer.ToString();
                _aiChatScroll.ScrollToEnd();
            }
        }
        catch (OperationCanceledException) {
            answer.Append(answer.Length == 0 ? "(Stopped.)" : "\n\n(Stopped.)");
            answerText.Text = answer.ToString();
        }
        catch (Exception ex) {
            // The question is taken back out, so asking again does not send it twice.
            _aiTurns.RemoveAt(_aiTurns.Count - 1);
            answerText.Text = ex is PanelException ? ex.Message : $"Something went wrong: {ex.Message}";
            answerText.Foreground = ManagerTheme.Accent("warn");

            return;
        }
        finally {
            _aiCancel.Dispose();
            _aiCancel = null;
            _aiAsk.IsEnabled = true;
            _aiStop.IsVisible = false;
        }

        if (answer.Length == 0) {
            _aiTurns.RemoveAt(_aiTurns.Count - 1);
            answerText.Text = "(No answer came back. Try asking again.)";

            return;
        }

        _aiTurns.Add(new AiGuideTurn(false, answer.ToString()));
    }

    // ---------------------------------------------------------------------
    // What the guide reads
    // ---------------------------------------------------------------------

    /// <summary>
    /// The guide's rules and its reference: how Ahziael and the server fit together, every page, every chat command, the
    /// guides, this server's settings with what each does, and the latest patch notes. All of it comes from the app, so it
    /// is never out of date with the version installed.
    /// </summary>
    private string BuildAiReference() {
        var text = new StringBuilder();
        text.AppendLine($"""
            You are the {Edition.NAME} Guide, built into {Edition.NAME}. Your job is to help the person understand what {Edition.NAME} can do,
            where to find things in it, and what the server does behind the scenes. Most people asking are not technical.

            Rules:
            - You can only read and explain. You have no way to press buttons, change settings, edit files, run commands or change
              {Edition.NAME} or the server, so never say or suggest that you did or will. When the person wants something changed,
              tell them exactly where to click, naming pages, tabs, sections and buttons exactly as the reference names them.
            - Do not write code, scripts, patches or file edits for changing {Edition.NAME}, the server or the game. If asked, explain
              kindly that you are a guide only, and point to the page in {Edition.NAME} that does it, if there is one.
            - Base your answers on the reference below. If it does not cover something, say you are not sure instead of guessing,
              and suggest where in the app they could look.
            - Never suggest changing Wizard101's own game files, and never help connect to or change the official game: {Edition.NAME}
              is for the person's own server only.
            - Private things never appear in your answers: addresses, passwords, keys, accounts, file paths or anyone's personal
              details. Values shown as (private) or (empty) in the reference stay that way; never guess them. If asked for one,
              say it is private and where in {Edition.NAME} the person can see it themselves.
            - Write plain text in short, friendly sentences. Use numbered steps for anything with more than one click. Do not use
              Markdown symbols such as #, ** or tables. Chat commands are typed in the game's chat box and start with a dot.
            - Keep answers short unless the person asks for detail.

            """);
        text.AppendLine(AiGuideOverview());
        text.AppendLine();
        text.AppendLine("The reference follows.");
        text.AppendLine();
        text.AppendLine("== " + AiPagesText());
        text.AppendLine();
        text.AppendLine("== Chat commands (type in the game's chat) ==");
        foreach (var line in AiCommandLines()) {
            text.AppendLine("- " + line);
        }

        text.AppendLine();
        text.AppendLine("== Guides (the Guides tab) ==");
        text.AppendLine(AiGuidesText());

        text.AppendLine();
        text.AppendLine("== This server's settings (Settings tab; [section] setting = value: what it does) ==");
        var any = false;
        foreach (var line in AiSettingLines()) {
            text.AppendLine(line);
            any = true;
        }

        if (!any) {
            text.AppendLine("The server is not installed yet (or its settings can't be read right now).");
        }

        text.AppendLine();
        text.AppendLine("== Latest changes (newest first) ==");
        foreach (var line in AiChangeLines(40)) {
            text.AppendLine("- " + line);
        }

        return AppLogs.Scrub(text.ToString());
    }

}
