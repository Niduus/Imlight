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
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Layout;
using Avalonia.Media;

namespace Imlight.Setup;

/// <summary>
/// Settings > Ahziael > Look: the theme picker (the Astral Observatory look, the classic purple, or your own colours)
/// and Calm mode. Every look keeps the same layout; only the colours change. A new look shows at once: the window opens
/// again in the same place, on the same page.
/// </summary>
internal sealed partial class ManagerWindow {

    /// <summary>True for a window opened again to show a new look: the start-up work already ran in the first one.</summary>
    private bool _reopenedForLook;

    // The six colour boxes of "My own colors".
    private ColorPicker? _customBackground, _customPanels, _customMain, _customHighlight, _customSecond, _customText;
    private Border? _customPreview;

    /// <summary>The Look card: Calm mode, the three looks, your own colours, and the finer motion switches.</summary>
    private Control LookCard() {
        var calm = new ToggleSwitch { OnContent = "On", OffContent = "Off", IsChecked = ManagerMotion.Calm };
        var fine = new StackPanel {
            Spacing = 10,
            Children = {
                SwitchRow("Moving celestial background", _movingBackground,
                    "Shows gently drifting stars and orbital observatory arcs behind the workspace. Automatically switches to a static frame when off or when Reduced motion is on."),
                SwitchRow("Pause background when unfocused", _pauseBackgroundUnfocused,
                    "Off by default (slows gently to ~11 FPS while unfocused beside Wizard101). Turn on to freeze background motion whenever Ahziael loses focus."),
                ReducedMotionRow(),
            },
        };
        var fineNote = Sub("Calm mode is on, so these three wait until it is off.");
        void ShowCalm() {
            fine.IsEnabled = !ManagerMotion.Calm;
            fine.Opacity = ManagerMotion.Calm ? 0.55 : 1;
            fineNote.IsVisible = ManagerMotion.Calm;
        }

        calm.IsCheckedChanged += (_, _) => {
            ManagerMotion.SetCalm(_manager.InstallFolder, calm.IsChecked == true);
            ShowCalm();
            Say(ManagerMotion.Calm
                ? "Calm mode is on: the background is still and plain, and nothing moves."
                : "Calm mode is off: the background is back.");
        };
        ShowCalm();

        return Fold("sliders", "What's New", "Look",
            "Pick Ahziael's colors, or turn on Calm mode for a slower PC. Every look keeps the same pages and buttons; only the colors change.",
            SwitchRow("Calm mode", calm,
                "For slower PCs: the background stays still and plain, and nothing on the window moves or glows. Changes right away."),
            LookHeading("Colors"),
            LookChoices(),
            CustomColorsPanel(),
            LookHeading("Motion"),
            fineNote,
            fine);
    }

    private static TextBlock LookHeading(string text) => new() {
        Text = text, FontWeight = FontWeight.SemiBold, FontSize = ManagerTheme.FONT_HEADING, Margin = new Thickness(0, 6, 0, 0),
    };

    /// <summary>The three looks side by side, each a small picture of the window in its colours; the one in use is marked.</summary>
    private Control LookChoices() {
        var row = new WrapPanel { Orientation = Orientation.Horizontal };
        foreach (var kind in new[] { ThemeKind.Observatory, ThemeKind.Classic, ThemeKind.Custom }) {
            var palette = kind switch {
                ThemeKind.Classic => ThemePalette.Classic,
                ThemeKind.Custom => ThemePalette.FromCustom(ThemeChoice.Custom),
                _ => ThemePalette.Observatory,
            };
            var inUse = ThemeChoice.Kind == kind;
            var caption = new StackPanel {
                Spacing = 1,
                Children = {
                    new TextBlock { Text = ThemeChoice.Label(kind), FontWeight = FontWeight.SemiBold },
                    Sub(kind switch {
                        ThemeKind.Classic => "Ahziael's purple and blue from before",
                        ThemeKind.Custom => "The six colors below",
                        _ => "J3's new look (the default)",
                    }),
                },
            };
            if (inUse) {
                caption.Children.Add(new TextBlock { Text = "✓ In use", Foreground = GOOD, FontSize = ManagerTheme.FONT_SMALL });
            }

            var button = new Button {
                Classes = { "ui" },
                Padding = new Thickness(8),
                Margin = new Thickness(0, 0, 10, 10),
                Width = 236,
                Height = 196,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                VerticalContentAlignment = VerticalAlignment.Top,
                BorderThickness = new Thickness(inUse ? 2 : 1),
                BorderBrush = inUse ? ManagerTheme.Brush(ManagerTheme.GOLD_LIGHT) : LINE,
                Content = new StackPanel { Spacing = 8, Children = { LookPicture(palette, 218, 96), caption } },
            };
            AutomationProperties.SetName(button, ThemeChoice.Label(kind));
            button.Click += (_, _) => {
                if (ThemeChoice.Kind != kind) {
                    UseLook(kind, kind == ThemeKind.Custom ? CustomFromBoxes() : null);
                }
            };
            row.Children.Add(button);
        }

        return row;
    }

    /// <summary>"My own colors": a box for each of the six colours, a picture of them together, and Use.</summary>
    private Control CustomColorsPanel() {
        var start = ThemeChoice.Custom;
        _customBackground = ColorBox(start.Background);
        _customPanels = ColorBox(start.Panels);
        _customMain = ColorBox(start.Main);
        _customHighlight = ColorBox(start.Highlight);
        _customSecond = ColorBox(start.Second);
        _customText = ColorBox(start.Text);
        _customPreview = new Border { Child = LookPicture(ThemePalette.FromCustom(start), 300, 132) };

        var grid = new Grid {
            ColumnDefinitions = new ColumnDefinitions("Auto,12,Auto"),
            RowDefinitions = new RowDefinitions("Auto,Auto,Auto,Auto,Auto,Auto"),
            RowSpacing = 6,
        };
        var rows = new (string Name, string What, ColorPicker Box)[] {
            ("Background", "behind everything", _customBackground),
            ("Panels", "cards and the side bar", _customPanels),
            ("Main color", "switches, ticks, selections", _customMain),
            ("Highlight", "titles, main buttons, edges", _customHighlight),
            ("Second color", "the background's arcs, good news", _customSecond),
            ("Text", "words everywhere", _customText),
        };
        for (var i = 0; i < rows.Length; i++) {
            var (name, what, box) = rows[i];
            var label = new StackPanel {
                VerticalAlignment = VerticalAlignment.Center,
                Children = { new TextBlock { Text = name }, new TextBlock { Text = what, Foreground = MUTED, FontSize = ManagerTheme.FONT_SMALL } },
            };
            Grid.SetRow(label, i);
            Grid.SetRow(box, i);
            Grid.SetColumn(box, 2);
            grid.Children.Add(label);
            grid.Children.Add(box);
            box.ColorChanged += (_, _) => RefreshCustomPreview();
        }

        var use = Primary(ThemeChoice.Kind == ThemeKind.Custom ? "Use these colors" : "Use my own colors");
        use.Click += (_, _) => UseLook(ThemeKind.Custom, CustomFromBoxes());
        var fromObservatory = Plain("Start from Astral Observatory");
        fromObservatory.Click += (_, _) => FillCustomBoxes(ThemePalette.Observatory.AsCustom());
        var fromClassic = Plain("Start from Classic purple");
        fromClassic.Click += (_, _) => FillCustomBoxes(ThemePalette.Classic.AsCustom());

        var panel = new StackPanel {
            Spacing = 10,
            Children = {
                new TextBlock { Text = "My own colors", FontWeight = FontWeight.SemiBold },
                Sub("Click a color to change it (the box under the colors takes a code like #9E7BFF too). " +
                    "The picture shows how they look together; nothing changes until you click Use."),
                new WrapPanel {
                    Children = {
                        WithMargin(grid, new Thickness(0, 0, 24, 8)),
                        _customPreview,
                    },
                },
                new WrapPanel {
                    Children = { WithMargin(use, new Thickness(0, 0, 8, 0)), WithMargin(fromObservatory, new Thickness(0, 0, 8, 0)), fromClassic },
                },
            },
        };

        return new Border {
            Background = ManagerTheme.Brush(ManagerTheme.SURFACE, 150),
            BorderBrush = LINE,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(ManagerTheme.RADIUS),
            Padding = new Thickness(12),
            Child = panel,
        };
    }

    private static ColorPicker ColorBox(Color start) => new() {
        Color = start,
        IsAlphaEnabled = false,
        IsAlphaVisible = false,
        IsColorPaletteVisible = true,
        MinWidth = 120,
        VerticalAlignment = VerticalAlignment.Center,
    };

    private CustomColors CustomFromBoxes() {
        var d = ThemeChoice.Custom;

        return new CustomColors(
            _customBackground?.Color ?? d.Background, _customPanels?.Color ?? d.Panels, _customMain?.Color ?? d.Main,
            _customHighlight?.Color ?? d.Highlight, _customSecond?.Color ?? d.Second, _customText?.Color ?? d.Text);
    }

    private void FillCustomBoxes(CustomColors colors) {
        if (_customBackground is null) {
            return;
        }

        _customBackground.Color = colors.Background;
        _customPanels!.Color = colors.Panels;
        _customMain!.Color = colors.Main;
        _customHighlight!.Color = colors.Highlight;
        _customSecond!.Color = colors.Second;
        _customText!.Color = colors.Text;
        RefreshCustomPreview();
    }

    private void RefreshCustomPreview() {
        if (_customPreview is not null) {
            _customPreview.Child = LookPicture(ThemePalette.FromCustom(CustomFromBoxes()), 300, 132);
        }
    }

    /// <summary>
    /// A small picture of the window in a colour set: the background, the side bar, a card with a title and lines of
    /// text, a switch and a main button. Drawn from the set itself, so it is exactly what the look will be.
    /// </summary>
    internal static Control LookPicture(ThemePalette p, double width, double height) {
        static IBrush B(Color c, byte a = 255) => ManagerTheme.Brush(c, a);
        var side = width * 0.2;
        var canvas = new Canvas { Width = width, Height = height, ClipToBounds = true };
        void Add(Control c, double x, double y) {
            Canvas.SetLeft(c, x);
            Canvas.SetTop(c, y);
            canvas.Children.Add(c);
        }

        Border Box(double w, double h, IBrush fill, double r = 3, IBrush? edge = null) => new() {
            Width = w, Height = h, Background = fill, CornerRadius = new CornerRadius(r),
            BorderBrush = edge, BorderThickness = new Thickness(edge is null ? 0 : 1),
        };

        // Background with a soft wash of the page tint, as the real background has.
        canvas.Background = new LinearGradientBrush {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
            EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative),
            GradientStops = {
                new GradientStop(ThemePalette.Mix(p.Background, p.JadeDark, 0.3), 0),
                new GradientStop(p.Background, 0.55),
                new GradientStop(ThemePalette.Mix(p.Background, p.GoldDark, 0.25), 1),
            },
        };
        // The side bar and its items, one picked.
        Add(Box(side, height, B(p.Sidebar, 220), 0), 0, 0);
        for (var i = 0; i < 5; i++) {
            var picked = i == 1;
            Add(Box(side - 12, 7, picked ? B(p.Accent, 200) : B(p.Muted, 90), 2), 6, 10 + i * 13);
        }

        // A card with a title, two lines of text, a switch and a main button.
        var cardX = side + 10;
        var cardW = width - cardX - 10;
        Add(Box(cardW, height - 20, B(p.Surface, 235), 4, B(p.Line)), cardX, 10);
        Add(Box(cardW * 0.42, 8, B(p.GoldLight), 2), cardX + 10, 20);
        Add(Box(cardW * 0.78, 5, B(p.TextSoft, 200), 2), cardX + 10, 36);
        Add(Box(cardW * 0.62, 5, B(p.Muted, 170), 2), cardX + 10, 46);
        Add(Box(24, 12, B(p.Accent), 6), cardX + 10, height - 34);
        Add(Box(8, 8, B(Colors.White), 4), cardX + 24, height - 32);
        var button = Box(cardW * 0.34, 16, B(p.Gold), 3);
        button.Child = new Border { Width = cardW * 0.18, Height = 4, Background = B(p.GoldInk, 200), CornerRadius = new CornerRadius(2), VerticalAlignment = VerticalAlignment.Center };
        Add(button, cardX + cardW - cardW * 0.34 - 10, height - 36);
        Add(Box(6, 6, B(p.Jade), 3), cardX + cardW - 18, 20);

        return new Border {
            CornerRadius = new CornerRadius(ManagerTheme.RADIUS_SMALL),
            ClipToBounds = true,
            BorderBrush = B(p.LineStrong),
            BorderThickness = new Thickness(1),
            Child = canvas,
            HorizontalAlignment = HorizontalAlignment.Left,
        };
    }

    /// <summary>Saves a look and opens the window again in its colours, in the same place and on the same page.</summary>
    private void UseLook(ThemeKind kind, CustomColors? custom) {
        ThemeChoice.Save(_manager.InstallFolder, kind, custom);
        var page = ShownPage() ?? HOME;
        var installFolder = _manager.InstallFolder;
        var next = new ManagerWindow(_manager) {
            WindowStartupLocation = WindowStartupLocation.Manual, Position = Position, Width = Width, Height = Height,
            _reopenedForLook = true,
        };
        if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop) {
            desktop.MainWindow = next;
        }

        next.Opened += (_, _) => next.SelectTab(page);
        // This window's own clean-up stops the game overlay and the Claude connector when it closes; the new window starts
        // them again once it has (the handlers run in the order they were added, so this one runs last).
        Closed += (_, _) => next.TakeOverAfterLookChange(installFolder);
        next.Show();
        next.WindowState = WindowState;
        Close();
    }

    private void TakeOverAfterLookChange(string installFolder) {
#if HELLHOUND
        var port = int.TryParse(_manager.GetSetting("Game Server", "GameServerPort"), out var set) && set is > 0 and < 65536 ? set : 12333;
        OverlayHost.Link.Here(port);
#else
        if (!ManagerApp.SafeStart) {
            OverlayHost.Start(installFolder);
        }

        ApplyClaude();
#endif
        Say($"Now using {ThemeChoice.Label(ThemeChoice.Kind)}.");
    }
}
