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
using Avalonia.Automation;
using Avalonia.Controls;
using Ellipse = Avalonia.Controls.Shapes.Ellipse;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace Imlight.Setup;

/// <summary>
/// Glass and glow: soft colours drifting behind see-through panels, a pulsing server light, and the header: the name
/// with "Created by Niduus" in one panel, and the update panel in the middle of the window on every page.
/// </summary>
internal sealed partial class ManagerWindow {

    /// <summary>When this file is in the install folder the colours stay still and the server light does not pulse.</summary>
    private const string MOVING_BACKGROUND_OFF = "moving-background-off.txt";

    // The drifting colours: where each sits (a share of the window's width and height), its size, colour and how it moves.
    private static (double X, double Y, double Size, Color Color, double Speed, double Phase)[] s_blobs => [
        (0.30, -0.10, 760, ManagerTheme.ACCENT, 0.07, 0.0),
        (0.85, 0.45, 680, ManagerTheme.ACCENT_GLOW, 0.05, 2.1),
        (0.55, 0.95, 560, Color.FromRgb(194, 91, 224), 0.06, 4.2),
        (-0.05, 0.70, 520, Color.FromRgb(70, 120, 245), 0.045, 1.3),
    ];

    private readonly Panel _backdrop = new() { IsHitTestVisible = false };
    private readonly ObservatoryEventBus _observatoryBus = new();
    private readonly AstralBackdropControl _astralBackdrop = new();
    private ObservatoryEchoOverlay? _echoOverlay;
    private ObservatoryInteractionCoordinator? _interactionCoordinator;
    private readonly ToggleSwitch _movingBackground = new() { OnContent = "On", OffContent = "Off" };
    private readonly ToggleSwitch _pauseBackgroundUnfocused = new() { OnContent = "On", OffContent = "Off" };
    private Button? _headerOverflowButton;
    private bool _initializingBackdropControls;

    // The update panel in the header.
    private readonly TextBlock _updateLine = new() { FontSize = ManagerTheme.FONT_SMALL, Foreground = MUTED, TextWrapping = TextWrapping.NoWrap, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 240 };
    private readonly TextBlock _updateTitle = new() { FontWeight = FontWeight.SemiBold, FontSize = ManagerTheme.FONT_SMALL + 1 };
    private Border? _updatePanel;
    private Version? _newerRelease;
    private bool _updateChecked;
    private readonly DispatcherTimer _updateCheckTimer = new() { Interval = TimeSpan.FromMinutes(30) };

    private bool MovingBackgroundOff => File.Exists(Path.Combine(_manager.InstallFolder, MOVING_BACKGROUND_OFF));

    /// <summary>The colours behind everything, and what keeps them drifting while this window is the one in front.</summary>
    private Control Backdrop() {
        _astralBackdrop.AttachEventBus(_observatoryBus);
        _backdrop.Children.Add(_astralBackdrop);

        void SyncBackdrop() {
            using (ObservatoryInteraction.SuppressScope()) {
                _initializingBackdropControls = true;
                _pauseBackgroundUnfocused.IsChecked = ManagerMotion.PauseBackgroundWhenUnfocused;
                _initializingBackdropControls = false;
            }
            var moving = _movingBackground.IsChecked == true && !ManagerMotion.Calm;
            // Calm mode: nothing is drawn behind the pages at all, only the window's plain colour.
            _astralBackdrop.IsVisible = !ManagerMotion.Calm;
            if (_echoOverlay is not null) {
                _echoOverlay.IsVisible = !ManagerMotion.Calm;
            }

            _astralBackdrop.SetMovingEnabled(moving);
            _astralBackdrop.SetPauseWhenUnfocused(ManagerMotion.PauseBackgroundWhenUnfocused);
            _echoOverlay?.SetMovingEnabled(moving);
        }

        void OnMotionChanged() => Dispatcher.UIThread.Post(SyncBackdrop);
        ManagerMotion.Changed += OnMotionChanged;
        Closed += (_, _) => {
            _updateCheckTimer.Stop();
            ManagerMotion.Changed -= OnMotionChanged;
            _astralBackdrop.DisposeResources();
            _echoOverlay?.DisposeResources();
            _interactionCoordinator?.Dispose();
        };

        using (ObservatoryInteraction.SuppressScope()) {
            _initializingBackdropControls = true;
            _movingBackground.IsChecked = !MovingBackgroundOff;
            _pauseBackgroundUnfocused.IsChecked = ManagerMotion.PauseBackgroundWhenUnfocused;
            _initializingBackdropControls = false;
        }
        SyncBackdrop();

        _movingBackground.IsCheckedChanged += (_, _) => {
            if (_initializingBackdropControls) {
                return;
            }

            var on = _movingBackground.IsChecked == true;
            var path = Path.Combine(_manager.InstallFolder, MOVING_BACKGROUND_OFF);
            try {
                if (on) {
                    if (File.Exists(path)) {
                        File.Delete(path);
                    }
                }
                else {
                    File.WriteAllText(path, "Delete this file to re-enable Ahziael's moving celestial background.");
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            }

            SyncBackdrop();
        };

        _pauseBackgroundUnfocused.IsCheckedChanged += (_, _) => {
            if (_initializingBackdropControls) {
                return;
            }

            var pause = _pauseBackgroundUnfocused.IsChecked == true;
            ManagerMotion.SetPauseBackgroundWhenUnfocused(_manager.InstallFolder, pause);
            SyncBackdrop();
        };

        return _backdrop;
    }

    /// <summary>
    /// Slim 44px Top Command Ribbon: crest, integrated navigation/breadcrumbs, Ctrl+K command trigger, update cluster, and live server orb.
    /// </summary>
    private Control Header() {
        var brandWordmark = ManagerTheme.BrandWordmark(Edition.NAME, 13);
        // "Created by Niduus" stays readable beside the name in the top bar (it folds away only in a narrow window).
        var brandCredit = new TextBlock {
            Text = "Created by Niduus", FontSize = ManagerTheme.FONT_SMALL, Foreground = MUTED,
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(2, 1, 0, 0),
        };
        var brandButton = new Button {
            Classes = { "spine-btn" },
            Width = double.NaN,
            Height = 32,
            Padding = new Thickness(4, 2, 8, 2),
            HorizontalAlignment = HorizontalAlignment.Left,
            Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Hand),
            Content = new StackPanel {
                Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center,
                Children = { ManagerTheme.BrandEmblem(24), brandWordmark, brandCredit },
            },
        };
        AutomationProperties.SetName(brandButton, $"{Edition.NAME} Home");
        ToolTip.SetTip(brandButton, $"{Edition.NAME} {SelfUpdate.CurrentVersion} — return to Home");
        brandButton.Click += (_, _) => SelectTab(HOME);

        var ribbonDivider = new Border {
            Width = 1, Height = 20, Background = ManagerTheme.LINE_BRUSH,
            Margin = new Thickness(6, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center,
        };

        var navCluster = CreateRibbonNavCluster();

        var livePatches = LivePatchesSwitch();
        var overflow = HeaderOverflowButton();
        _headerOverflowButton = overflow;
        var updateWords = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 0, Margin = new Thickness(0, 0, 8, 0), Children = { _updateTitle, _updateLine } };
        _updatePanel = new Border {
            Background = ManagerTheme.Brush(ManagerTheme.SURFACE_HIGH, 170),
            BorderBrush = ManagerTheme.LINE_BRUSH,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(ManagerTheme.RADIUS_SMALL),
            Padding = new Thickness(6, 3),
            Margin = new Thickness(0, 0, 8, 0),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            Child = new StackPanel {
                Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center,
                Children = { updateWords, Action(_updateButton, UpdateAsync), livePatches, overflow },
            },
        };
        ToolTip.SetTip(_updatePanel, "Updates and live server patches. Manage automatic updates in Server > Ahziael.");
        _updateButton.PropertyChanged += (_, e) => {
            if (e.Property == ContentControl.ContentProperty) {
                RefreshUpdatePanel();
            }
        };
        _updateCheckTimer.Tick += async (_, _) => await Guard(CheckForUpdateAsync);
        _updateCheckTimer.Start();
        RefreshUpdatePanel();

        var statusButton = new Button {
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(0),
            VerticalAlignment = VerticalAlignment.Center,
            Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Hand),
            Content = _statusBadge,
        };
        AutomationProperties.SetName(statusButton, "Server status — open Overview");
        ToolTip.SetTip(statusButton, "Click to open Server > Overview");
        statusButton.Click += (_, _) => SelectTab(OVERVIEW);

        var rightCluster = new StackPanel {
            Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center,
            Children = {
                JumpBox(),
                _updatePanel,
                statusButton,
            },
        };

        var leftCluster = new StackPanel {
            Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center,
            Children = {
                brandButton,
                ribbonDivider,
                navCluster,
            },
        };

        var ribbonGrid = new Grid {
            ColumnDefinitions = new ColumnDefinitions("*,Auto"),
        };
        leftCluster.ClipToBounds = true;
        Grid.SetColumn(leftCluster, 0);
        Grid.SetColumn(rightCluster, 1);
        ribbonGrid.Children.Add(leftCluster);
        ribbonGrid.Children.Add(rightCluster);

        var bar = new Border {
            Background = ManagerTheme.SIDEBAR_BRUSH,
            BorderBrush = ManagerTheme.LINE_BRUSH,
            BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(10, 6, 12, 6),
            MinHeight = 46,
            Child = ribbonGrid,
        };

        void ApplyHeaderLayout(double width) {
            brandWordmark.IsVisible = width >= 900;
            brandCredit.IsVisible = width >= 1100;
            updateWords.IsVisible = width >= 1520;
            livePatches.IsVisible = width >= 1180;
            overflow.IsVisible = width < 1180;
            _jumpBox.MinWidth = 92;
            _jumpBox.Width = width >= 1340 ? 220 : width >= 980 ? 168 : 100;
            _jumpBox.Watermark = width >= 1340
                ? "Search everything (Ctrl+K)"
                : width >= 980
                    ? "Search (Ctrl+K)"
                    : "Search";
            _crumbGroup.IsVisible = width >= 900 && !string.IsNullOrEmpty(_crumbGroup.Text);
            _crumbArrow.IsVisible = _crumbGroup.IsVisible;
            _crumbTab.MaxWidth = width < 900 ? 112 : double.PositiveInfinity;
            _crumbTab.TextTrimming = TextTrimming.CharacterEllipsis;
            if (_pinButton.IsVisible) {
                _pinButton.Content = PinContent(_pinned.Contains(_lastShown ?? HOME), compact: width > 0 && width < 860);
            }
        }

        ApplyHeaderLayout(Width);
        SizeChanged += (_, e) => ApplyHeaderLayout(e.NewSize.Width);

        return bar;
    }

    private Button HeaderOverflowButton() {
        var overflow = Plain("More");
        overflow.Padding = new Thickness(10, 0);
        AutomationProperties.SetName(overflow, "More header actions (Live patches, What's new, Credits)");
        ToolTip.SetTip(overflow, "Live patches, What's new, Created by Niduus, and keyboard shortcuts");

        var flyout = new Flyout { Placement = PlacementMode.BottomEdgeAlignedRight };

        var whatsNewItem = Plain("What's new");
        whatsNewItem.HorizontalAlignment = HorizontalAlignment.Stretch;
        whatsNewItem.HorizontalContentAlignment = HorizontalAlignment.Left;
        AutomationProperties.SetName(whatsNewItem, "Open What's new");
        whatsNewItem.Click += (_, _) => {
            flyout.Hide();
            SelectTab(WHATS_NEW);
        };

        var creditItem = Plain("Created by Niduus");
        creditItem.HorizontalAlignment = HorizontalAlignment.Stretch;
        creditItem.HorizontalContentAlignment = HorizontalAlignment.Left;
        AutomationProperties.SetName(creditItem, "Created by Niduus — open GitHub");
        creditItem.Click += (_, _) => {
            flyout.Hide();
            OpenInBrowser(CREDIT_URL);
        };

        var liveRow = SwitchRow("Live patches", CreateSyncedLivePatchesToggle(),
            "Apply server fixes while running without restarting.");

        var shortcuts = Sub("Shortcuts: Ctrl+K Search · Ctrl+F Find on page · Alt+← / Alt+→ History");
        shortcuts.FontSize = ManagerTheme.FONT_SMALL;

        flyout.Content = new Border {
            Width = 300,
            Padding = new Thickness(12),
            Background = ManagerTheme.SURFACE_BRUSH,
            BorderBrush = ManagerTheme.Brush(ManagerTheme.LINE_STRONG),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(ManagerTheme.RADIUS_SMALL),
            Child = new StackPanel {
                Spacing = 8,
                Children = {
                    liveRow,
                    whatsNewItem,
                    creditItem,
                    shortcuts,
                },
            },
        };
        overflow.Flyout = flyout;
        return overflow;
    }

    /// <summary>Asks GitHub whether a newer Ahziael is out, for the update panel.</summary>
    private async Task CheckForUpdateAsync() {
        _newerRelease = await SelfUpdate.NewerReleaseAsync();
        _updateChecked = true;
        RefreshUpdatePanel();
    }

    /// <summary>The update panel's words, lit up in the accent when there is something new to get.</summary>
    private void RefreshUpdatePanel() {
        if (_updatePanel is null) {
            return;
        }

        var current = SelfUpdate.CurrentVersion;
        var busy = _updateButton.Content is string label && (label.StartsWith("Downloading", StringComparison.Ordinal) || label.StartsWith("Building", StringComparison.Ordinal));
        string title;
        string line;
        var lit = true;
        if (_readyUpdate is { } ready) {
            title = "Update ready";
            line = $"{ready.Name} is ready. Click Restart to update to start using it.";
        }
        else if (ServerNeedsRestartForUpdate() && !_preparingUpdate && !busy) {
            title = "Server update waiting";
            line = _restartPlan == ServerRestartPlan.None
                ? "Everything else is in. The server needs one restart; click the button to pick when."
                : "Everything else is in. The server restarts for it when it is safe.";
        }
        else if (busy || _preparingUpdate) {
            title = "Updating in the background";
            line = InstallsWithoutAsking ? "Keep playing. It restarts into it by itself when it is ready." : "Keep playing. It asks to restart when it is ready.";
        }
        else if (_newerRelease is { } newer) {
            title = $"Version {newer} is out";
            line = $"You have {current}. Click Update Ahziael to get it.";
        }
        else {
            lit = false;
            title = $"Version {current}";
            line = _updateChecked ? "You have the newest version." : "Checking for updates...";
        }

        _updateTitle.Text = title;
        _updateLine.Text = line;
        _updatePanel.BorderBrush = lit ? ManagerTheme.Brush(ManagerTheme.GOLD, 180) : ManagerTheme.LINE_BRUSH;
        _updatePanel.Background = lit ? ManagerTheme.Brush(ManagerTheme.ACCENT, 34) : ManagerTheme.SURFACE_BRUSH;
        _updatePanel.Effect = null;
    }

    /// <summary>What's new in this version, near the top of Home: its changes, and a button to every version's.</summary>
    private Control HomeWhatsNew() {
        var current = SelfUpdate.CurrentVersion;
        var notes = BuiltInNotes().Where(n => n.Version <= current).OrderByDescending(n => n.Version).FirstOrDefault();
        var lines = new StackPanel { Spacing = 6 };
        if (notes is null || notes.Changes.Count == 0) {
            lines.Children.Add(Sub("The notes for this version show on the What's New page."));
        }
        else {
            foreach (var change in notes.Changes.Take(5)) {
                lines.Children.Add(new DockPanel {
                    Children = {
                        WithDock(new Border {
                            Width = 7, Height = 7, CornerRadius = new CornerRadius(4), Margin = new Thickness(2, 7, 10, 0), VerticalAlignment = VerticalAlignment.Top,
                            Background = ManagerTheme.Accent("What's New"),
                        }, Dock.Left),
                        new TextBlock { Text = change, TextWrapping = TextWrapping.Wrap },
                    },
                });
            }

            if (notes.Changes.Count > 5) {
                lines.Children.Add(Sub($"And {notes.Changes.Count - 5} more."));
            }
        }

        return Fold("sparkle", "What's New", notes is null ? "What's new" : $"What's new in {notes.Version}",
            "The newest changes. Every version's are on the What's New page.",
            lines,
            Row(Action(Plain("See every version"), () => {
                SelectTab(WHATS_NEW);

                return Task.CompletedTask;
            })));
    }

}
