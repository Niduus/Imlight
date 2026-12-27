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

using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace Imlight.Setup;

/// <summary>
/// "Before you report a bug": where to get every game file. Many reports come from a game or server that is missing game
/// files, so the notice sits at the top of Home and the Discord button asks about it before it opens.
/// </summary>
internal sealed partial class ManagerWindow {

    private const string GAME_FILES_TAB = "Game Files";

    internal const string GAME_FILES_TITLE = "Before you report a bug: install all the game files";

    internal const string GAME_FILES_WHY = "Many bugs only happen because a game file is missing on that PC, such as wizards " +
        "showing as a floating head and hands, creatures you can't see, or places and quests that don't load. Do both steps " +
        "below first. If the bug is still there, then please report it.";

    // The Steam version downloads every game file when it installs; the regular KingsIsle launcher only fetches them as
    // you play, which leaves files missing.
    internal const string GAME_FILES_STEP_GAME = "1. Install the Steam version of Wizard101 and open it once from Steam. " +
        "Let it finish downloading everything before you close it. The regular KingsIsle launcher only downloads files as " +
        "you play, so it can leave some missing.";

    internal const string GAME_FILES_STEP_AURORIUM = "2. In Ahziael, go to Server > Game Files > Aurorium. Click Install " +
        "Aurorium, then Start Aurorium, and leave it open until it stops downloading. Then turn on \"Server uses Aurorium's files\".";

    /// <summary>Compact expandable brass-amber Setup Checklist Folio for the Home telemetry rail, preserving all text and actions.</summary>
    private Control HomeGameFilesNotice() {
        var warn = ManagerTheme.WARN;
        var goToFiles = Primary("Go to Game Files");
        goToFiles.Click += (_, _) => SelectTab(GAME_FILES_TAB);
        var discord = Plain("Report a bug on Discord");
        Action(discord, OpenDiscordAsync);

        static TextBlock Line(string text, bool strong = false) => new() {
            Text = text, TextWrapping = TextWrapping.Wrap,
            FontSize = ManagerTheme.FONT_SMALL + 0.5,
            Foreground = strong ? ManagerTheme.TEXT_BRUSH : ManagerTheme.Brush(ManagerTheme.TEXT_SOFT),
            FontWeight = strong ? FontWeight.Medium : FontWeight.Normal,
        };

        var detailsBody = new StackPanel {
            Spacing = 7,
            Children = {
                Line(GAME_FILES_WHY),
                Line(GAME_FILES_STEP_GAME, true),
                Line(GAME_FILES_STEP_AURORIUM, true),
                new WrapPanel {
                    Margin = new Thickness(0, 4, 0, 0),
                    Children = { Spaced(goToFiles), Spaced(discord) },
                },
            },
        };

        var chevron = ManagerTheme.Icon("down", 13, ManagerTheme.Brush(warn));
        var headerBtn = new Button {
            Classes = { "section-header" },
            Padding = new Thickness(14, 10),
            Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Hand),
            Content = new DockPanel {
                Children = {
                    WithDock(new Border { Margin = new Thickness(0, 1, 9, 0), VerticalAlignment = VerticalAlignment.Center, Child = ManagerTheme.Icon("info", 16, ManagerTheme.Brush(warn)) }, Dock.Left),
                    WithDock(new Border { Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Child = chevron }, Dock.Right),
                    new TextBlock {
                        Text = GAME_FILES_TITLE,
                        FontFamily = ManagerTheme.SERIF,
                        FontSize = ManagerTheme.FONT_HEADING,
                        FontWeight = FontWeight.SemiBold,
                        Foreground = ManagerTheme.Brush(ManagerTheme.GOLD_LIGHT),
                        TextWrapping = TextWrapping.Wrap,
                    },
                },
            },
        };
        Avalonia.Automation.AutomationProperties.SetName(headerBtn, GAME_FILES_TITLE);
        ToolTip.SetTip(headerBtn, "Expand or collapse the game files checklist");

        var bodyWrap = new Border { Padding = new Thickness(14, 2, 14, 12), Child = detailsBody };
        headerBtn.Click += (_, _) => {
            bodyWrap.IsVisible = !bodyWrap.IsVisible;
            chevron.RenderTransform = Avalonia.Media.Transformation.TransformOperations.Parse(bodyWrap.IsVisible ? "rotate(0deg)" : "rotate(-90deg)");
        };

        var topRule = new Border {
            Height = 2,
            Background = new LinearGradientBrush {
                StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
                EndPoint = new RelativePoint(1, 0, RelativeUnit.Relative),
                GradientStops = {
                    new GradientStop(Color.FromArgb(220, warn.R, warn.G, warn.B), 0),
                    new GradientStop(Color.FromArgb(80, warn.R, warn.G, warn.B), 0.6),
                    new GradientStop(Color.FromArgb(0, warn.R, warn.G, warn.B), 1),
                },
            },
        };

        return new Border {
            Background = ManagerTheme.Brush(Color.FromRgb(32, 26, 18), 228),
            BorderBrush = ManagerTheme.Brush(warn, 165),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(ManagerTheme.RADIUS),
            ClipToBounds = true,
            Child = new StackPanel { Children = { topRule, headerBtn, bodyWrap } },
        };
    }

    /// <summary>
    /// The Discord button (header and Home): asks first whether both game file steps are done. No goes to Game Files.
    /// </summary>
    private async Task OpenDiscordAsync() {
        var done = await ConfirmAsync(GAME_FILES_TITLE + "\n\n" + GAME_FILES_STEP_GAME + "\n\n" + GAME_FILES_STEP_AURORIUM +
            "\n\nOK opens Discord. Cancel takes you to Game Files.");
        if (done) {
            OpenInBrowser(DISCORD_URL);
        }
        else {
            SelectTab(GAME_FILES_TAB);
        }
    }

}
