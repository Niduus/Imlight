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
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace Imlight.Setup;

/// <summary>
/// Server > Ahziael > Updates: Go back (one click back to the version the last update replaced) and the test channel
/// (a few trusted players get test builds before everyone else).
/// </summary>
internal sealed partial class ManagerWindow {

    // ---------------------------------------------------------------------
    // Go back
    // ---------------------------------------------------------------------

    private Control GoBackRow() {
        if (IsRemote || Edition.NAME != "Ahziael") {
            return new Panel();
        }

        var previous = KeptVersion.Read(_manager.InstallFolder);
        if (previous is null) {
            return SwitchRow("Go back", Sub("Nothing to go back to yet."),
                "After the next update, a button here puts the version you had before back in one click.");
        }

        var older = SelfUpdate.ParseVersion(previous.Version) is { } version
                    && TestChannel.Compare(version, TestChannel.TestNumber(previous.Version), SelfUpdate.CurrentVersion, SelfUpdate.CurrentTestNumber) < 0;
        var label = older ? $"Go back to {previous.Version}" : $"Switch to {previous.Version}";

        return SwitchRow("Go back", Action(Plain(label), () => GoBackAsync(previous)),
            $"Puts back {Edition.NAME} {previous.Version}, which you had until {previous.Replaced:yyyy-MM-dd HH:mm}, if this update went wrong. " +
            "The server stops, a backup with every account and character is made first, and you choose whether your wizards stay " +
            "as they are now or go back to how they were before the update.");
    }

    private async Task GoBackAsync(KeptVersion.Info previous) {
        var install = _manager.InstallFolder;
        if (_preparingUpdate || await Task.Run(() => UpdateLock.IsHeld(install))) {
            Say("An update is being put together right now. Wait until it is done, then click Go back again.");

            return;
        }

        // The wizards as they are now, or as the backup made right before the update had them.
        var whyNotKeep = KeptVersion.WhyWizardsCantStay(install, previous);
        var beforeUpdate = (await Task.Run(() => ServerBackup.List(install)))
            .FirstOrDefault(b => b.Kind == ServerBackup.BEFORE_UPDATE && b.HasDatabase
                                 && b.Made <= previous.Replaced.AddMinutes(1) && b.Made >= previous.Replaced.AddHours(-2));
        var choices = new List<(string Text, bool Enabled)> {
            (whyNotKeep is null
                ? "Keep my wizards as they are now (recommended). Anything they did since the update stays. A few things only the newer version knows about may not show."
                : $"Keep my wizards as they are now: not possible, because {whyNotKeep}.", whyNotKeep is null),
            (beforeUpdate is not null
                ? $"Put my wizards back to how they were before the update ({beforeUpdate.Made:yyyy-MM-dd HH:mm}). Everything done since then is lost."
                : "Put my wizards back to how they were before the update: not possible, no backup from then has the characters.", beforeUpdate is not null),
        };
        if (!choices.Any(c => c.Enabled)) {
            throw new PanelException($"{previous.Version} can't be put back safely: {whyNotKeep}, and no backup from before the update has the " +
                "characters. Nothing was changed.");
        }

        var pick = await ChooseAsync($"Go back to {Edition.NAME} {previous.Version}? The server stops now, and a backup of everything " +
            "(every account and character too) is made first. Automatic updates are turned off, so it isn't updated again by itself.",
            choices);
        if (pick is not { } chosen) {
            return;
        }

        Say($"Getting {Edition.NAME} {previous.Version} ready…");
        var program = await KeptVersion.ProgramAsync(install, previous)
            ?? throw new PanelException($"{Edition.NAME} {previous.Version} is not on this PC any more and could not be downloaded. Check your " +
                "internet connection and try again. Nothing was changed.");

        Say(await Task.Run(() => _manager.StopServer($"The server is going back to an earlier version now. Log in again in a few minutes.")));
        Say("Making a backup of everything first…");
        var backup = await Task.Run(() => ServerBackup.Make(install, ServerBackup.BEFORE_GO_BACK));
        AppLogs.Error($"Going back to {previous.Version} (backup {System.IO.Path.GetFileName(backup)})", null, kind: AppLogs.BACKUP_AND_GO_BACK);
        if (chosen == 1 && beforeUpdate is not null) {
            Say($"Putting the wizards back to {beforeUpdate.Made:yyyy-MM-dd HH:mm}…");
            await Task.Run(() => ServerBackup.Restore(install, beforeUpdate.Path));
        }

        // Otherwise the older version would update itself again straight away.
        _manager.AutoUpdate = false;
        _manager.AutoInstallUpdates = false;
        _manager.InstantUpdate = false;
        Say($"Building {Edition.NAME} {previous.Version} in the background. This takes a few minutes; Ahziael asks to restart into it when it is ready.");
        await BuildPendingAsync(program, $"{Edition.NAME} {previous.Version}", SelfUpdate.ParseVersion(previous.Version));
    }

    /// <summary>A question with a few answers to pick from; returns the picked one's place, or null for Cancel.</summary>
    private async Task<int?> ChooseAsync(string question, IReadOnlyList<(string Text, bool Enabled)> choices) {
        var buttons = choices.Select(c => new RadioButton {
            Content = new TextBlock { Text = c.Text, TextWrapping = TextWrapping.Wrap },
            GroupName = "choice", IsEnabled = c.Enabled,
        }).ToList();
        if (buttons.FirstOrDefault(b => b.IsEnabled) is { } first) {
            first.IsChecked = true;
        }

        var list = new StackPanel { Spacing = 8 };
        foreach (var button in buttons) {
            list.Children.Add(button);
        }

        var dialog = Dialog(question, list, out _);
        dialog.Width = 520;
        if (!await dialog.ShowDialog<bool>(this)) {
            return null;
        }

        var picked = buttons.FindIndex(b => b.IsChecked == true);

        return picked >= 0 ? picked : null;
    }

    // ---------------------------------------------------------------------
    // Test channel
    // ---------------------------------------------------------------------

    private Control TestChannelRow() {
        if (IsRemote || Edition.NAME != "Ahziael") {
            return new Panel();
        }

        var toggle = new ToggleSwitch { OnContent = "On", OffContent = "Off", IsChecked = TestChannel.IsOn };
        var settingBack = false;
        toggle.IsCheckedChanged += async (_, _) => {
            if (settingBack) {
                return;
            }

            await Guard(async () => {
                if (toggle.IsChecked != true) {
                    TestChannel.TurnOff(_manager.InstallFolder);
                    Say("The test channel is off. You get the next normal release; until then you keep the version you have.");

                    return;
                }

                var code = await AskAsync("Type the test code the server owner gave you. Test builds are new and may have bugs: " +
                    "a backup is made before each one goes in, and Go back puts the last version back.", secret: false);
                if (string.IsNullOrWhiteSpace(code)) {
                    settingBack = true;
                    toggle.IsChecked = false;
                    settingBack = false;

                    return;
                }

                try {
                    TestChannel.TurnOn(_manager.InstallFolder, code);
                }
                catch {
                    settingBack = true;
                    toggle.IsChecked = false;
                    settingBack = false;
                    throw;
                }

                Say("The test channel is on. Click Update Ahziael at the top to look for a test build now. A wrong code is never " +
                    "told apart from no test build: if none comes, check the code with the server owner.");
            });
        };

        return SwitchRow("Test channel", toggle,
            "For a few trusted players chosen by the server owner: get test builds of the next version before everyone else. " +
            "Needs the owner's test code. Everyone else never sees test builds. When the real version comes out, you get it too.");
    }

}
