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

using System.Collections.Generic;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Transformation;

namespace Imlight.Setup.Blocks;

/// <summary>
/// A section of an editor page: a card with a coloured icon tile, a title and a line on what it is for, which folds
/// shut when its header is clicked.
/// </summary>
internal sealed class Section : Border {

    private readonly Border _body = new();
    private readonly Control _chevron;
    private readonly TextBlock _badge = new() { FontSize = 12, VerticalAlignment = VerticalAlignment.Center };

    internal string Title { get; }
    internal string Icon { get; }
    internal IBrush Accent { get; }

    internal Section(string icon, IBrush accent, string title, string help, Control content) {
        Title = title;
        Icon = icon;
        Accent = accent;
        // Engraved Manuscript Folio: translucent slate-teal surface, crisp 6px border, subtle top brass hairline, unboxed glyph, serif title.
        Background = ManagerTheme.FOLIO_BRUSH;
        BorderBrush = ManagerTheme.LINE_BRUSH;
        BorderThickness = new Thickness(1);
        CornerRadius = new CornerRadius(ManagerTheme.RADIUS);
        ClipToBounds = true;
        Padding = new Thickness(0);
        // A section with nothing under its header (just a title and its line) needs no room below.
        _body.Padding = content is Panel { Children.Count: 0 } ? new Thickness(0, 0, 0, 2) : new Thickness(18, 6, 18, 16);
        _body.Child = content;
        _chevron = BlockIcons.Icon("down", 14, ManagerTheme.MUTED_BRUSH);
        _chevron.RenderTransformOrigin = RelativePoint.Center;
        _chevron.Transitions = new Transitions {
            new TransformOperationsTransition {
                Property = RenderTransformProperty,
                Duration = ManagerMotion.FAST,
                Easing = ManagerMotion.EASE_OUT,
            },
        };
        var accentColor = (accent as ISolidColorBrush)?.Color ?? ManagerTheme.GOLD;
        var topRule = new Border {
            Height = 2,
            Background = new LinearGradientBrush {
                StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
                EndPoint = new RelativePoint(1, 0, RelativeUnit.Relative),
                GradientStops = {
                    new GradientStop(Color.FromArgb(145, ManagerTheme.GOLD.R, ManagerTheme.GOLD.G, ManagerTheme.GOLD.B), 0),
                    new GradientStop(Color.FromArgb(65, accentColor.R, accentColor.G, accentColor.B), 0.35),
                    new GradientStop(Color.FromArgb(0, accentColor.R, accentColor.G, accentColor.B), 1),
                },
            },
        };
        var glyphColor = Color.FromRgb(
            (byte)((accentColor.R + ManagerTheme.GOLD_LIGHT.R) / 2),
            (byte)((accentColor.G + ManagerTheme.GOLD_LIGHT.G) / 2),
            (byte)((accentColor.B + ManagerTheme.GOLD_LIGHT.B) / 2));
        var header = new Button {
            Classes = { "section-header" },
            Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Hand),
            Content = new DockPanel {
                Children = {
                    Docked(new Border { Margin = new Thickness(0, 1, 11, 0), Child = BlockIcons.Icon(icon, 16, ManagerTheme.Brush(glyphColor)), VerticalAlignment = VerticalAlignment.Center }, Dock.Left),
                    Docked(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, VerticalAlignment = VerticalAlignment.Center, Children = { _badge, _chevron } }, Dock.Right),
                    new StackPanel {
                        VerticalAlignment = VerticalAlignment.Center, Spacing = 2,
                        Children = {
                            new TextBlock { Text = title, FontFamily = ManagerTheme.SERIF, FontSize = ManagerTheme.FONT_SECTION, FontWeight = FontWeight.SemiBold },
                            new TextBlock { Text = help, TextWrapping = TextWrapping.Wrap, FontSize = ManagerTheme.FONT_SMALL, Foreground = ManagerTheme.MUTED_BRUSH, IsVisible = help.Length > 0 },
                        },
                    },
                },
            },
        };
        AutomationProperties.SetName(header, title);
        if (help.Length > 0) {
            AutomationProperties.SetHelpText(header, help);
        }

        ToolTip.SetTip(header, "Toggle section");
        header.Click += (_, _) => SetOpen(!_body.IsVisible, userInitiated: true);
        Child = new StackPanel { Children = { topRule, header, _body } };
    }

    private static T Docked<T>(T control, Dock dock) where T : Control {
        DockPanel.SetDock(control, dock);

        return control;
    }

    internal static event System.Action<Section, bool>? SectionToggled;

    internal void SetOpen(bool open, bool userInitiated = false) {
        var changed = _body.IsVisible != open;
        _body.IsVisible = open;
        _chevron.RenderTransform = TransformOperations.Parse(open ? "rotate(0deg)" : "rotate(-90deg)");
        if (open && changed) {
            ManagerMotion.AnimateEntrance(_body, 4, ManagerMotion.STANDARD);
        }

        if (userInitiated && changed) {
            SectionToggled?.Invoke(this, open);
        }
    }

    /// <summary>A short note in the header, such as "Changed" or "3 cheats".</summary>
    internal void SetBadge(string text, IBrush? brush = null) {
        _badge.Text = text;
        _badge.Foreground = brush ?? ManagerTheme.MUTED_BRUSH;
    }

    /// <summary>A row of chips, one for each section, that open it and scroll to it.</summary>
    internal static Control Nav(IEnumerable<Section> sections) {
        var row = new WrapPanel { Orientation = Orientation.Horizontal };
        foreach (var section in sections) {
            var chip = new Button {
                Padding = new Thickness(8, 4, 12, 4), Margin = new Thickness(0, 0, 8, 6), CornerRadius = new CornerRadius(16),
                Content = new StackPanel {
                    Orientation = Orientation.Horizontal, Spacing = 6,
                    Children = { BlockIcons.Tile(section.Icon, section.Accent, 22), new TextBlock { Text = section.Title, VerticalAlignment = VerticalAlignment.Center } },
                },
            };
            chip.Bind(IsVisibleProperty, section.GetObservable(IsVisibleProperty));
            chip.Click += (_, _) => {
                section.SetOpen(true);
                section.BringIntoView();
            };
            row.Children.Add(chip);
        }

        return row;
    }

}
