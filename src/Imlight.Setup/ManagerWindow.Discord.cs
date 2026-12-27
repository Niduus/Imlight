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

using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace Imlight.Setup;

/// <summary>
/// The Discord button in the header: Discord's own blue, its logo and the word, between the search box and the server
/// light, so it shows on every page. Clicking it asks whether all the game files are installed, then opens the invite in
/// the default browser.
/// </summary>
internal sealed partial class ManagerWindow {

    /// <summary>The project's Discord invite: news, updates and bug reports.</summary>
    internal const string DISCORD_URL = "https://discord.gg/FtVU6dEerP";

    // Discord's brand blue ("Blurple"), and a lighter one for its edge and when pointed at.
    private static readonly Color s_discordBlue = Color.FromRgb(88, 101, 242);
    private static readonly Color s_discordLight = Color.FromRgb(121, 131, 245);

    private TextBlock? _discordWord;

    /// <summary>The header's Discord button.</summary>
    private Button DiscordButton() {
        _discordWord = new TextBlock {
            Text = "Discord", FontSize = ManagerTheme.FONT_SMALL + 1, FontWeight = FontWeight.SemiBold,
            Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center,
        };
        var button = new Button {
            Classes = { "ui" },
            CornerRadius = new CornerRadius(ManagerTheme.RADIUS_SMALL), Padding = new Thickness(10, 0), Height = ManagerTheme.CONTROL_HEIGHT,
            Margin = new Thickness(8, 0, 8, 0),
            Background = new SolidColorBrush(s_discordBlue),
            BorderBrush = new SolidColorBrush(s_discordLight),
            BorderThickness = new Thickness(1),
            VerticalAlignment = VerticalAlignment.Center, Cursor = new Cursor(StandardCursorType.Hand),
            Content = new StackPanel {
                Orientation = Orientation.Horizontal, Spacing = 7, VerticalAlignment = VerticalAlignment.Center,
                Children = { ManagerTheme.Icon("discord", 16, Brushes.White), _discordWord },
            },
        };
        AutomationProperties.SetName(button, "Join the Ahziael Discord");
        ToolTip.SetTip(button, "Join the Ahziael Discord\nNews, updates and bug reports. Opens in your web browser.");
        button.Click += (_, _) => _ = Guard(OpenDiscordAsync);

        return button;
    }

    private Button DiscordSpineButton() {
        var button = new Button {
            Classes = { "spine-btn" },
            Height = 38,
            Cursor = new Cursor(StandardCursorType.Hand),
            Content = ManagerTheme.Icon("discord", 18, new SolidColorBrush(s_discordLight)),
        };
        AutomationProperties.SetName(button, "Join the Ahziael Discord");
        ToolTip.SetTip(button, "Join the Ahziael Discord\nNews, updates and bug reports. Opens in your web browser.");
        button.Click += (_, _) => _ = Guard(OpenDiscordAsync);
        return button;
    }
}
