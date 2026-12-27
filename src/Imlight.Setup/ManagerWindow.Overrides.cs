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
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;

namespace Imlight.Setup;

/// <summary>
/// The Create > Custom Overrides tab: the server's Custom Overrides folder, where the owner (or an AI agent working for
/// them) keeps their own copies of Ahziael's data files instead of changing the base files. Open it, read its guides,
/// copy one of Ahziael's files in to change it, switch the whole folder off to check a problem, and see which of the
/// files the server uses, which it skips and why (CustomOverridesFolder).
/// </summary>
internal sealed partial class ManagerWindow {

    private const string OVERRIDES_TAB = "Custom Overrides";

    private readonly ToggleSwitch _overridesOn = new() { OnContent = "On", OffContent = "Off" };
    private readonly StackPanel _overridesRows = new() { Spacing = 6 };
    private readonly TextBlock _overridesCount = Sub("");
    private bool _showingOverrides;

    private Control OverridesTab() {
        _overridesOn.IsCheckedChanged += async (_, _) => {
            if (!_showingOverrides) {
                await Guard(() => SetOverridesOnAsync(_overridesOn.IsChecked == true));
            }
        };

        return Page(
            MissingNote("the Custom Overrides folder needs a server from Ahziael v0.11.0 or newer. Update the server first.",
                () => !_manager.HasOverridesFolder),
            Fold("folder", "Share", "Your Custom Overrides folder",
                "Your own changes to Ahziael's data files go here, not in Ahziael's own files. Put a file in this folder at the " +
                "same place and with the same name as one of Ahziael's (in spiraldb-extra), and the server uses yours instead; " +
                "a new file in a data folder (a new quest, a new drop table) is added. Delete your file and Ahziael's own comes " +
                "back. Updates never touch your files, the server reads a change within a few seconds without anyone logging " +
                "out, and your files go into your backups.",
                Buttons(
                    Action(Primary("Open my overrides folder"), OpenOverridesFolderAsync),
                    Action(Plain("Copy one of Ahziael's files in to change it…"), CopyBaseFileInAsync),
                    Action(Plain("Open the guide"), () => OpenOverridesFileAsync("README.md")),
                    Action(Plain("Open the guide for AIs"), () => OpenOverridesFileAsync("AGENTS.md")),
                    Action(Plain("Copy the folder's place"), () => CopyAsync(_manager.OverridesFolder, "The folder's place is copied."))),
                SwitchRow("Use my overrides", _overridesOn,
                    "Off makes the server read only Ahziael's own files, within a few seconds and with nobody logged out. Use it to " +
                    "check whether a problem comes from one of your files; switch it on again to get them back. Your files stay.")),
            Fold("list", "Share", "Your files",
                "Every file of yours in the folder and what the server does with it. Red: it is not whole JSON, so Ahziael's own " +
                "is used until you fix it. Yellow: nothing reads it (a wrong folder or name, or one Ahziael already saves for you).",
                new DockPanel {
                    Children = {
                        WithDock(Action(Plain("Look again"), () => {
                            RenderOverrides();

                            return Task.CompletedTask;
                        }), Dock.Right),
                        WithCenter(_overridesCount),
                    },
                },
                _overridesRows),
            Shut(Fold("info", "Share", "What can and can't be overridden",
                "Every data file the server reads from spiraldb-extra can be overridden, apart from a few. The guide in the folder " +
                "(README.md) lists them all and says which ones count only from the next server start.",
                Sub("Can: quests, drop tables, creature decks, shop and trainer lists, boss cheats, zone names and connections, " +
                    "dungeon exits and teleports, wooden chest loot, gardening, packs, quest repairs, house gauntlet sigils."),
                Sub("No need: what you make in Ahziael (Customs, boss changes, player cheats, quest changes, drop odds) and your " +
                    "settings are already yours and kept through every update. Zone objects and the Loyalty Store are changed in " +
                    "Ahziael itself."),
                Sub("Can't: the server program itself (code goes in the Plugins folder) and the game's own files, which nothing " +
                    "in Ahziael ever changes."))));
    }

    private static WrapPanel Buttons(params Control[] buttons) {
        var panel = new WrapPanel { Orientation = Orientation.Horizontal };
        foreach (var button in buttons) {
            button.Margin = new Thickness(0, 0, 10, 8);
            panel.Children.Add(button);
        }

        return panel;
    }

    private void LoadOverrides() {
        _showingOverrides = true;
        try {
            _overridesOn.IsChecked = CustomOverridesFolder.Enabled(_manager.ConfigFile);
            _overridesOn.IsEnabled = RemoteSession.Current is null && _manager.HasSetting(CustomOverridesFolder.SECTION, "Enabled");
        }
        finally {
            _showingOverrides = false;
        }

        RenderOverrides();
    }

    private void RenderOverrides() {
        _overridesRows.Children.Clear();
        if (RemoteSession.Current is not null) {
            _overridesCount.Text = "The Custom Overrides folder is on the server's own PC. Open it there.";

            return;
        }

        var folder = _manager.OverridesFolder;
        List<CustomOverridesFolder.Entry> entries;
        try {
            entries = CustomOverridesFolder.List(folder, _manager.ExtraFolder);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            _overridesCount.Text = "The folder could not be read: " + ex.Message;

            return;
        }

        var used = entries.Count(e => e.Use is CustomOverridesFolder.Use.Used or CustomOverridesFolder.Use.UsedAtStart);
        _overridesCount.Text = entries.Count == 0
            ? "No files of yours yet. Copy one of Ahziael's files in to change it, or open the folder and its guide."
            : $"{used} of your {entries.Count} {(entries.Count == 1 ? "file is" : "files are")} in use" +
              (CustomOverridesFolder.Enabled(_manager.ConfigFile) ? "." : ", once you switch Use my overrides on again.");
        foreach (var entry in entries) {
            var colour = entry.Use switch {
                CustomOverridesFolder.Use.Broken => BAD,
                CustomOverridesFolder.Use.NotRead => WARN,
                _ => GOOD,
            };
            var what = entry.Replaces ? "replaces Ahziael's" : "new";
            _overridesRows.Children.Add(new Border {
                Background = ManagerTheme.SURFACE_HIGH_BRUSH, CornerRadius = new CornerRadius(ManagerTheme.RADIUS_SMALL),
                BorderBrush = colour, BorderThickness = new Thickness(3, 0, 0, 0), Padding = new Thickness(12, 6),
                Child = new StackPanel {
                    Spacing = 2,
                    Children = {
                        new TextBlock { Text = entry.Relative.Replace('/', '\\'), FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap },
                        new TextBlock { Text = entry.Why, Foreground = colour, TextWrapping = TextWrapping.Wrap },
                        Sub($"{what} · changed {entry.Written.ToString("g", CultureInfo.CurrentCulture)}"),
                    },
                },
            });
        }
    }

    private Task OpenOverridesFolderAsync() {
        if (RemoteSession.Current is not null) {
            throw new PanelException("The Custom Overrides folder is on the server's own PC. Open it there.");
        }

        var folder = _manager.OverridesFolder;
        CustomOverridesFolder.Make(folder);

        return Open(folder);
    }

    private Task OpenOverridesFileAsync(string name) {
        var file = Path.Combine(_manager.OverridesFolder, name);
        if (!File.Exists(file)) {
            throw new PanelException($"{name} is not in the folder yet. It comes with the server's next update.");
        }

        return Open(file);
    }

    // Picks a file of spiraldb-extra and copies it to the same place in Custom Overrides, where it can be changed.
    private async Task CopyBaseFileInAsync() {
        if (RemoteSession.Current is not null) {
            throw new PanelException("The Custom Overrides folder is on the server's own PC. Do this there.");
        }

        var extra = _manager.ExtraFolder;
        if (!Directory.Exists(extra)) {
            throw new PanelException("The server's data folder (spiraldb-extra) was not found. Install the server first.");
        }

        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions {
            Title = "Pick the Ahziael file to change (it is copied, never changed)", AllowMultiple = false,
            SuggestedStartLocation = await StorageProvider.TryGetFolderFromPathAsync(extra),
            FileTypeFilter = [new FilePickerFileType("Data files") { Patterns = ["*.json"] }, FilePickerFileTypes.All],
        });
        if (files.Count == 0) {
            return;
        }

        var picked = files[0].TryGetLocalPath() ?? throw new PanelException("Pick a file on this computer.");
        var relative = Path.GetRelativePath(Path.GetFullPath(extra), Path.GetFullPath(picked));
        if (Path.IsPathRooted(relative) || relative.StartsWith("..", StringComparison.Ordinal)) {
            throw new PanelException("Pick a file inside the server's spiraldb-extra folder: that is where Ahziael's own data files are.");
        }

        var target = Path.Combine(_manager.OverridesFolder, relative);
        if (File.Exists(target) && !await ConfirmAsync($"You already have your own {relative}. Replace it with a fresh copy of Ahziael's?")) {
            return;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        File.Copy(picked, target, overwrite: true);
        RenderOverrides();
        Say($"Copied {relative} into your overrides. Change that copy; the server uses it within a few seconds.");
        await Open(target);
    }

    private async Task SetOverridesOnAsync(bool on) {
        await SetSwitchAsync(CustomOverridesFolder.SECTION, "Enabled", "Use my overrides", on);
        RenderOverrides();
    }

}
