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
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Imlight.Setup.Blocks;

namespace Imlight.Setup;

/// <summary>
/// The first-time setup guide at the top of Home: five steps from no game files to a first wizard, each with a tick
/// that Ahziael checks by itself and the button that does the step. It never asks for a password: the only account it
/// talks about is a new one on this server, made on the Accounts tab. Hidden for good with its own button (a small
/// file in the server's Config folder); the Guides tab can bring it back.
/// </summary>
internal sealed partial class ManagerWindow {

    internal const string SETUP_TITLE = "First-time setup";

    internal const string SETUP_LINE = "New here? Do these five steps once, in order. Each one gets a green tick by itself when it is done.";

    // Steps 1 and 2 are the game files notice's own words (ManagerWindow.GameFilesNotice.cs), without its numbers. A
    // property, not a field: the Guides tab's list (another file) reads it while the class's fields are still being set.
    internal static (string Title, string Text)[] SETUP_STEPS => [
        ("Get Wizard101 from Steam", GAME_FILES_STEP_GAME[3..]),
        ("Download the game files with Aurorium", GAME_FILES_STEP_AURORIUM[3..]),
        ("Start the server", "Press Start server. The first start can take a few minutes. It is ready when " +
            "the line at the top of Home turns green."),
        ("Make your account", "Press Open Accounts. Under New account, type a username and a new password of your choice, pick " +
            "Administrator for your own account (Player for friends) and press Create account."),
        ("Log in for the first time", "Press Play Wizard101. When the game asks you to log in, type the username and password " +
            "from step 4, then make your first wizard."),
    ];

    internal const string SETUP_PASSWORD_WARNING = "The account in step 4 is only for your own server. Never type the username or " +
        "password of your real Wizard101 account into Ahziael or this server. Ahziael never asks for it.";

    private const int SETUP_COUNT = 5;

    private const string SETUP_HIDDEN_FILE = "setup-guide-hidden.txt";
    private const string SHOW_SETUP = "Show the setup guide on Home";

    private readonly Border _setupHost = new();
    private Section? _setupSection;
    private readonly Border[] _setupMarkHosts = new Border[SETUP_COUNT];
    private readonly TextBlock[] _setupNotes = new TextBlock[SETUP_COUNT];
    private readonly bool[] _setupDone = new bool[SETUP_COUNT];
    private DateTime _setupCheckedAt = DateTime.MinValue;
    private bool _setupChecking;
    private bool _setupFoldedWhenDone;

    private string SetupHiddenPath => Path.Combine(_manager.ConfigFolder, SETUP_HIDDEN_FILE);

    private bool SetupHidden {
        get {
            try {
                return File.Exists(SetupHiddenPath);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) {
                return false;
            }
        }
    }

    /// <summary>The Home card. It stays empty while hidden or while managing a server on another PC.</summary>
    private Control HomeSetupGuide() {
        var body = new StackPanel { Spacing = 12 };
        for (var i = 0; i < SETUP_COUNT; i++) {
            body.Children.Add(SetupStepRow(i));
        }

        body.Children.Add(new Border {
            Background = ManagerTheme.Brush(ManagerTheme.WARN, 26), BorderBrush = ManagerTheme.Brush(ManagerTheme.WARN, 140),
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(ManagerTheme.RADIUS_SMALL), Padding = new Thickness(12, 8),
            Child = new DockPanel {
                Children = {
                    WithDock(new Border { Margin = new Thickness(0, 1, 10, 0), VerticalAlignment = VerticalAlignment.Top, Child = ManagerTheme.Icon("key", 16, WARN) }, Dock.Left),
                    new TextBlock { Text = SETUP_PASSWORD_WARNING, TextWrapping = TextWrapping.Wrap },
                },
            },
        });

        var hide = Plain("Hide this guide");
        Action(hide, () => {
            HideSetupGuide(true);

            return Task.CompletedTask;
        });
        var openGuide = Plain("Open the printable guide");
        openGuide.Click += (_, _) => ShowGuide("setup");
        body.Children.Add(new WrapPanel { Children = { Spaced(openGuide), Spaced(hide) } });

        _setupSection = new Section("sparkle", ManagerTheme.Accent("Guides"), SETUP_TITLE, SETUP_LINE, body);
        _setupSection.SetBadge($"0 of {SETUP_COUNT} done");
        _setupHost.Child = SetupHidden || IsRemote ? null : _setupSection;

        return _setupHost;
    }

    /// <summary>One step: its number (a tick once done), what to do, what Ahziael found, and its buttons.</summary>
    private Control SetupStepRow(int index) {
        var (title, text) = SETUP_STEPS[index];
        _setupMarkHosts[index] = new Border { Margin = new Thickness(0, 0, 14, 0), VerticalAlignment = VerticalAlignment.Top };
        _setupMarkHosts[index].Child = SetupNumber(index);
        _setupNotes[index] = new TextBlock { Foreground = MUTED, TextWrapping = TextWrapping.Wrap, FontSize = ManagerTheme.FONT_SMALL, IsVisible = false };

        var buttons = new WrapPanel { Margin = new Thickness(0, 4, 0, 0) };
        foreach (var button in SetupButtons(index)) {
            buttons.Children.Add(Spaced(button));
        }

        return new DockPanel {
            Children = {
                WithDock(_setupMarkHosts[index], Dock.Left),
                new StackPanel {
                    Spacing = 4,
                    Children = {
                        new TextBlock { Text = title, FontWeight = FontWeight.SemiBold, FontSize = ManagerTheme.FONT_HEADING },
                        new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap },
                        _setupNotes[index],
                        buttons,
                    },
                },
            },
        };
    }

    private Button[] SetupButtons(int index) {
        Button Go(string label, bool primary, Func<Task> action) => Action(primary ? Primary(label) : Plain(label), action);
        Task Check() {
            _setupCheckedAt = DateTime.MinValue;
            RefreshSetupGuide(_manager.Status());

            return Task.CompletedTask;
        }

        return index switch {
            0 => [Go("Check again", false, Check)],
            1 => [Go("Go to Game Files", true, () => { SelectTab(GAME_FILES_TAB); return Task.CompletedTask; })],
            2 => [Go("Start server", true, () => Task.FromResult(Say(_manager.StartServer())))],
            3 => [Go("Open Accounts", true, () => { SelectTab("Accounts"); return Task.CompletedTask; })],
            _ => [Go("Play Wizard101", true, async () => Say(await _manager.PlayHereAsync())), Go("Check again", false, Check)],
        };
    }

    private static Control SetupNumber(int index) => new Border {
        Width = 30, Height = 30, CornerRadius = new CornerRadius(15),
        BorderBrush = ManagerTheme.Accent("Guides"), BorderThickness = new Thickness(2),
        Child = new TextBlock {
            Text = (index + 1).ToString(System.Globalization.CultureInfo.InvariantCulture), FontWeight = FontWeight.Bold,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        },
    };

    private static Control SetupTick() => new Border {
        Width = 30, Height = 30, CornerRadius = new CornerRadius(15), Background = ManagerTheme.Brush(ManagerTheme.GOOD, 60),
        Child = new Border {
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            Child = ManagerTheme.Icon("check", 18, GOOD),
        },
    };

    /// <summary>
    /// Checks the steps again, with Home's own server status. The file and account checks run away from the window,
    /// at most every 15 seconds.
    /// </summary>
    private async void RefreshSetupGuide(ServerStatus status) {
        if (_setupSection is null || _setupHost.Child is null || _setupChecking || DateTime.UtcNow - _setupCheckedAt < TimeSpan.FromSeconds(15)) {
            return;
        }

        _setupChecking = true;
        _setupCheckedAt = DateTime.UtcNow;
        try {
            var installFolder = _manager.InstallFolder;
            var (gameNote, auroriumOk, auroriumNote) = await Task.Run(() => {
                string? game = null;
                try {
                    game = !status.ClientFound ? "Ahziael can't find Wizard101 on this PC yet."
                        : GameDownloadCheck.Check(installFolder, false).FirstOrDefault();
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) {
                    // Checked again next time.
                }

                var ok = false;
                string? aurorium = null;
                try {
                    var settings = Aurorium.Load(installFolder);
                    var installed = Aurorium.FindExe(settings.Folder ?? Aurorium.DefaultFolder(installFolder)) is not null;
                    ok = installed && settings.UseForServer;
                    aurorium = !installed ? "Aurorium isn't installed yet."
                        : !settings.UseForServer ? "Aurorium is installed. Turn on \"Server uses Aurorium's files\" when it has finished downloading."
                        : null;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) {
                }

                return (game, ok, aurorium);
            });

            int? accounts = null, wizards = null;
            if (status.Ready) {
                try {
                    using var list = _manager.Accounts();
                    var all = await list.ListAsync();
                    accounts = all.Count;
                    wizards = all.Sum(a => a.Characters);
                }
                catch (Exception) {
                    // The database is still starting; checked again next time.
                }
            }

            ShowSetupStep(0, status.ClientFound && gameNote is null, gameNote);
            ShowSetupStep(1, auroriumOk, auroriumNote);
            ShowSetupStep(2, status.Ready, status.Running && !status.Ready ? "The server is starting…" : null);
            ShowSetupStep(3, accounts > 0, status.Ready ? null : "Start the server first: accounts can only be made while it runs.");
            ShowSetupStep(4, wizards > 0, null);

            var done = _setupDone.Count(d => d);
            _setupSection.SetBadge(done == SETUP_COUNT ? "All done" : $"{done} of {SETUP_COUNT} done",
                done == SETUP_COUNT ? GOOD : null);
            // Once everything is done the guide folds shut by itself, once; it opens again with a click on its title.
            if (done == SETUP_COUNT && !_setupFoldedWhenDone) {
                _setupFoldedWhenDone = true;
                _setupSection.SetOpen(false);
            }
        }
        finally {
            _setupChecking = false;
        }
    }

    private void ShowSetupStep(int index, bool done, string? note) {
        if (_setupDone[index] != done || _setupMarkHosts[index].Child is null) {
            _setupDone[index] = done;
            _setupMarkHosts[index].Child = done ? SetupTick() : SetupNumber(index);
        }

        _setupNotes[index].Text = done ? "" : note ?? "";
        _setupNotes[index].IsVisible = !done && !string.IsNullOrEmpty(note);
    }

    /// <summary>Hides the Home card (and remembers it), or brings it back.</summary>
    private void HideSetupGuide(bool hide) {
        try {
            if (hide) {
                Directory.CreateDirectory(_manager.ConfigFolder);
                File.WriteAllText(SetupHiddenPath, "The first-time setup guide is hidden on Home. Delete this file, or use the Guides tab, to show it again.\n");
            }
            else if (File.Exists(SetupHiddenPath)) {
                File.Delete(SetupHiddenPath);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            // Hidden or shown for this time only.
        }

        _setupHost.Child = hide || IsRemote ? null : _setupSection;
        if (!hide && _setupSection is not null) {
            _setupSection.SetOpen(true);
            _setupCheckedAt = DateTime.MinValue;
            RefreshSetupGuide(_manager.Status());
        }

        Say(hide ? "The setup guide is hidden. Help > Guides > First-time setup brings it back."
            : "The setup guide is back at the top of Home.");
    }

}
