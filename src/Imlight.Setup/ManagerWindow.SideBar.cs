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
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace Imlight.Setup;

/// <summary>
/// The side bar: every page and tab is always listed on the left, so nothing hides behind a menu. Pages starred with the
/// star over a tab are pinned at the top, the last few tabs opened are under Recent, and the bar over each tab has Back
/// and Forward and says where you are ("Quests › My Quests"). The pages' own tab strips are hidden (ManagerTheme), but
/// the tabs are the same TabControls, so SelectTab and PageChanged work as before.
/// </summary>
internal sealed partial class ManagerWindow {

    // Kept next to the app on this PC, one tab name a line; updates never touch them.
    private const string PINNED_FILE = "pinned-pages.txt";
    private const string RECENT_FILE = "recent-pages.txt";
    private const int RECENT_COUNT = 5;
    private const double SPINE_WIDTH = 58;
    private const double SIDE_WIDTH = 212;
    private const double SIDE_COMPACT_WIDTH = 184;

    private readonly List<string> _pinned = [];
    private readonly List<string> _recent = [];
    private readonly List<string> _back = [];
    private readonly List<string> _forward = [];
    private readonly HashSet<string> _openGroups = [];
    private bool _historyMove;
    private bool _sideCollapsed;
    private bool _userToggledDrawer;
    private Border? _sideBorder;
    private readonly Button _sideToggleButton = Plain("«");
    private string? _lastShown;
    private string? _lastRealm;

    private const double SIDE_ROW_GAP = 3;
    private const double SIDE_BOTTOM_ROOM = 72;

    private readonly StackPanel _spineList = new() { Spacing = 4 };
    private readonly StackPanel _sideList = new() { Spacing = SIDE_ROW_GAP };
    private readonly ScrollViewer _sideScroll = new() { HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
    // The parts of a page (the Bots page's Ultimus, TCO7, Quest Team and Street bots) that are open in the side bar.
    private readonly HashSet<string> _openParts = [];
    private readonly Button _backButton = Plain("‹");
    private readonly Button _forwardButton = Plain("›");
    private readonly Button _pinButton = Plain("Pin");
    private readonly TextBlock _crumbGroup = new() { Foreground = MUTED, VerticalAlignment = VerticalAlignment.Center, FontSize = ManagerTheme.FONT_SMALL + 1 };
    private readonly TextBlock _crumbArrow = new() { Text = "›", Foreground = MUTED, Margin = new Thickness(6, 0), VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _crumbTab = new() { FontFamily = ManagerTheme.SERIF, FontSize = 15, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center };

    /// <summary>Navigation controls embedded directly inside the slim Top Command Ribbon.</summary>
    private Control CreateRibbonNavCluster() {
        AutomationProperties.SetName(_backButton, "Back");
        AutomationProperties.SetName(_forwardButton, "Forward");
        AutomationProperties.SetName(_pinButton, "Pin current tab");
        AutomationProperties.SetName(_sideToggleButton, "Toggle chapter drawer");
        ToolTip.SetTip(_backButton, "Back to previous tab (Alt+Left)");
        ToolTip.SetTip(_forwardButton, "Forward again (Alt+Right)");
        ToolTip.SetTip(_sideToggleButton, "Show or hide the contextual chapter drawer");
        _backButton.Click += (_, _) => GoBack();
        _forwardButton.Click += (_, _) => GoForward();
        _pinButton.Click += (_, _) => TogglePin(ShownPage());
        foreach (var button in new[] { _sideToggleButton, _backButton, _forwardButton }) {
            button.FontSize = 15;
            button.MinHeight = 30;
            button.Padding = new Thickness(8, 0, 8, 2);
        }
        _pinButton.MinHeight = 30;
        _pinButton.Padding = new Thickness(8, 0);

        var crumbs = new StackPanel {
            Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 8, 0),
            Children = { _crumbGroup, _crumbArrow, _crumbTab },
        };

        return new StackPanel {
            Orientation = Orientation.Horizontal, Spacing = 4, VerticalAlignment = VerticalAlignment.Center,
            Children = { _sideToggleButton, _backButton, _forwardButton, crumbs, _pinButton },
        };
    }

    private void SyncDrawerVisibility() {
        if (_sideBorder is null) {
            return;
        }

        var windowWidth = Bounds.Width > 0 ? Bounds.Width : Width;
        var shown = _lastShown ?? HOME;
        var onHome = shown == HOME || shown == AI_GUIDE;
        var shouldShow = !_sideCollapsed && !(onHome && !_userToggledDrawer);
        _sideBorder.IsVisible = shouldShow;
        _sideBorder.Width = windowWidth < 1040 ? SIDE_COMPACT_WIDTH : SIDE_WIDTH;
        _sideToggleButton.Content = shouldShow ? "«" : "»";
        AutomationProperties.SetName(_sideToggleButton, shouldShow ? "Collapse chapter drawer" : "Expand chapter drawer");
    }

    /// <summary>Two-tier navigation shell: 58px Realm Icon Spine + contextual collapsible Chapter Drawer beside the workspace.</summary>
    private Control SideBarLayout(Control nav) {
        _pinned.AddRange(ReadPageList(PINNED_FILE));
        _recent.AddRange(ReadPageList(RECENT_FILE).Take(RECENT_COUNT));

        var spineScroll = new ScrollViewer {
            VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = _spineList,
        };

        var utilityDock = new StackPanel {
            Spacing = 4,
            Margin = new Thickness(0, 8, 0, 0),
            Children = {
                new Border { Height = 1, Background = ManagerTheme.LINE_BRUSH, Margin = new Thickness(6, 2, 6, 4) },
            },
        };
        var whatsNewSpine = new Button {
            Classes = { "spine-btn" },
            Height = 36,
            Cursor = new Cursor(StandardCursorType.Hand),
            Content = ManagerTheme.Icon("sparkle", 16, ManagerTheme.Brush(ManagerTheme.GOLD)),
        };
        AutomationProperties.SetName(whatsNewSpine, "What's new");
        ToolTip.SetTip(whatsNewSpine, "What's new in Ahziael");
        whatsNewSpine.Click += (_, _) => SelectTab(WHATS_NEW);
        utilityDock.Children.Add(whatsNewSpine);
#if !HELLHOUND
        utilityDock.Children.Add(DiscordSpineButton());
#endif
        utilityDock.Children.Add(CreditSpineButton());

        var spine = new Border {
            Width = SPINE_WIDTH,
            Background = ManagerTheme.SIDEBAR_BRUSH,
            BorderBrush = ManagerTheme.LINE_BRUSH,
            BorderThickness = new Thickness(0, 0, 1, 0),
            Padding = new Thickness(6, 10, 6, 10),
            Child = new DockPanel {
                Children = {
                    WithDock(utilityDock, Dock.Bottom),
                    spineScroll,
                },
            },
        };

        _sideScroll.Padding = new Thickness(10, 12, 6, 0);
        _sideScroll.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        _sideScroll.AllowAutoHide = false;
        _sideList.Margin = new Thickness(0, 0, 6, SIDE_BOTTOM_ROOM);
        _sideScroll.Content = _sideList;
        var drawer = new Border {
            Background = ManagerTheme.DRAWER_BRUSH,
            BorderBrush = ManagerTheme.LINE_BRUSH,
            BorderThickness = new Thickness(0, 0, 1, 0),
            Width = SIDE_WIDTH,
            Child = _sideScroll,
        };
        _sideBorder = drawer;

        _sideToggleButton.Click += (_, _) => {
            var currentlyVisible = drawer.IsVisible;
            _userToggledDrawer = true;
            _sideCollapsed = currentlyVisible;
            SyncDrawerVisibility();
            if (drawer.IsVisible) {
                ManagerMotion.AnimateEntrance(drawer, 0, ManagerMotion.FAST);
                _observatoryBus.Emit(ObservatoryImpulseKind.ChapterStep, new Rect(0, 0, 0, 0));
            }
        };

        SizeChanged += (_, _) => SyncDrawerVisibility();

        AddHandler(KeyDownEvent, (_, e) => {
            if (e.KeyModifiers == KeyModifiers.Alt && e.Key == Key.Left) {
                GoBack();
                e.Handled = true;
            }
            else if (e.KeyModifiers == KeyModifiers.Alt && e.Key == Key.Right) {
                GoForward();
                e.Handled = true;
            }
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);

        SideBarShown(ShownPage() ?? HOME);

        return new DockPanel {
            Children = {
                WithDock(spine, Dock.Left),
                WithDock(drawer, Dock.Left),
                nav,
            },
        };
    }

    /// <summary>A tab came into view: History, Recent, Command Ribbon breadcrumbs, Realm Spine and Chapter Drawer follow it.</summary>
    private void SideBarShown(string? shown) {
        shown ??= HOME;
        if (_lastShown is not null && _lastShown != shown && !_historyMove) {
            _back.Add(_lastShown);
            if (_back.Count > 50) {
                _back.RemoveAt(0);
            }

            _forward.Clear();
        }

        _historyMove = false;
        _lastShown = shown;
        if (shown != HOME) {
            _recent.Remove(shown);
            _recent.Insert(0, shown);
            if (_recent.Count > RECENT_COUNT) {
                _recent.RemoveRange(RECENT_COUNT, _recent.Count - RECENT_COUNT);
            }

            WritePageList(RECENT_FILE, _recent);
        }

        var group = GroupOf(shown);
        var currentRealm = group ?? shown;
        var targetRealm = ObservatoryEventBus.RealmOf(currentRealm);
        if (_lastRealm is not null && _lastRealm != currentRealm) {
            _observatoryBus.SetRealm(targetRealm);
        }
        else if (_lastRealm is not null) {
            _observatoryBus.Emit(ObservatoryImpulseKind.ChapterStep, new Rect(0, 0, 0, 0));
        }
        else {
            _observatoryBus.SetRealm(targetRealm);
        }
        _lastRealm = currentRealm;

        _openGroups.Clear();
        _openParts.Clear();
        if (group is not null) {
            _openGroups.Add(group);
            foreach (var part in PartsOf(group) ?? []) {
                if (part.Tabs.Contains(shown)) {
                    _openParts.Add(part.Name);
                }
            }
        }

        _crumbGroup.Text = group ?? "";
        var showGroupCrumb = group is not null && (Bounds.Width <= 0 || Bounds.Width >= 860);
        _crumbGroup.IsVisible = showGroupCrumb;
        _crumbArrow.IsVisible = showGroupCrumb;
        _crumbTab.Text = shown;
        _backButton.IsEnabled = _back.Count > 0;
        _forwardButton.IsEnabled = _forward.Count > 0;
        _pinButton.IsVisible = shown != HOME;
        _pinButton.Content = PinContent(_pinned.Contains(shown), compact: Bounds.Width > 0 && Bounds.Width < 860);
        ToolTip.SetTip(_pinButton, _pinned.Contains(shown) ? "Remove from Pinned chapters" : "Pin this chapter to the drawer");
        RenderSideBar();
        SyncDrawerVisibility();
    }

    private static object PinContent(bool pinned, bool compact = false) => compact
        ? ManagerTheme.Icon(pinned ? "star" : "starline", 14, pinned ? ManagerTheme.Brush(ManagerTheme.GOLD) : MUTED)
        : new StackPanel {
            Orientation = Orientation.Horizontal, Spacing = 6,
            Children = {
                ManagerTheme.Icon(pinned ? "star" : "starline", 14, pinned ? ManagerTheme.Brush(ManagerTheme.GOLD) : MUTED),
                new TextBlock { Text = pinned ? "Pinned" : "Pin", VerticalAlignment = VerticalAlignment.Center },
            },
        };

    private static string? GroupOf(string tab) => tab is HOME or AI_GUIDE ? null : s_groups.FirstOrDefault(g => g.Tabs.Contains(tab)).Name;

    private void GoBack() {
        if (_back.Count == 0 || _lastShown is null) {
            return;
        }

        var to = _back[^1];
        _back.RemoveAt(_back.Count - 1);
        _forward.Add(_lastShown);
        _historyMove = true;
        SelectTab(to);
    }

    private void GoForward() {
        if (_forward.Count == 0 || _lastShown is null) {
            return;
        }

        var to = _forward[^1];
        _forward.RemoveAt(_forward.Count - 1);
        _back.Add(_lastShown);
        _historyMove = true;
        SelectTab(to);
    }

    private void TogglePin(string? tab) {
        if (tab is null or HOME) {
            return;
        }

        if (!_pinned.Remove(tab)) {
            _pinned.Add(tab);
        }

        WritePageList(PINNED_FILE, _pinned);
        SideBarShown(_lastShown);
    }

    /// <summary>Renders the 58px Realm Icon Spine and the Contextual Chapter Drawer for the active realm.</summary>
    private void RenderSideBar() {
        var shown = _lastShown ?? HOME;
        var activeGroup = GroupOf(shown);

        _spineList.Children.Clear();
        _spineList.Children.Add(SpineItem(HOME, "home", shown == HOME, "Home — Spiral Desk, server controls and live telemetry", () => {
            _userToggledDrawer = false;
            SelectTab(HOME);
        }));
        if (AI_GUIDE_ON) {
            _spineList.Children.Add(SpineItem(AI_GUIDE, "chat", shown == AI_GUIDE, "AI Guide", () => SelectTab(AI_GUIDE)));
        }
        _spineList.Children.Add(new Border { Height = 1, Background = ManagerTheme.LINE_BRUSH, Margin = new Thickness(8, 3, 8, 3) });

        foreach (var group in s_groups) {
            var g = group;
            var isCurrent = activeGroup == g.Name;
            _spineList.Children.Add(SpineItem(g.Name, g.Icon, isCurrent, $"{g.Name} — {g.Line}", () => {
                _userToggledDrawer = false;
                _sideCollapsed = false;
                if (isCurrent) {
                    SyncDrawerVisibility();
                    return;
                }
                var target = g.Tabs.FirstOrDefault();
                if (target is not null) {
                    SelectTab(target);
                }
            }));
        }

        _sideList.Children.Clear();

        if (activeGroup is not null) {
            var groupDef = s_groups.First(g => g.Name == activeGroup);
            _sideList.Children.Add(new StackPanel {
                Spacing = 2,
                Margin = new Thickness(4, 0, 4, 8),
                Children = {
                    new TextBlock {
                        Text = groupDef.Name,
                        FontFamily = ManagerTheme.SERIF,
                        FontSize = 17,
                        FontWeight = FontWeight.SemiBold,
                        Foreground = ManagerTheme.Brush(ManagerTheme.GOLD_LIGHT),
                    },
                    new TextBlock {
                        Text = groupDef.Line,
                        FontSize = 11.5,
                        Foreground = MUTED,
                        TextWrapping = TextWrapping.Wrap,
                    },
                    new Border {
                        Height = 1,
                        Margin = new Thickness(0, 6, 0, 0),
                        Background = ManagerTheme.BRASS_HAIRLINE,
                    },
                },
            });

            if (PartsOf(activeGroup) is { } parts) {
                foreach (var part in parts) {
                    var partName = part.Name;
                    var partOpen = _openParts.Contains(partName);
                    _sideList.Children.Add(SidePart(partName, part.Icon, part.Tabs.Contains(shown), partOpen, () => {
                        if (!_openParts.Remove(partName)) {
                            _openParts.Add(partName);
                        }

                        RenderSideBar();
                    }));
                    if (!partOpen) {
                        continue;
                    }

                    foreach (var tab in part.Tabs) {
                        _sideList.Children.Add(SideSubTab(tab, tab == shown, left: 22));
                    }
                }
            }
            else {
                foreach (var tab in groupDef.Tabs) {
                    _sideList.Children.Add(SideSubTab(tab, tab == shown, left: 6));
                }
            }
        }
        else {
            _sideList.Children.Add(new StackPanel {
                Spacing = 2,
                Margin = new Thickness(4, 0, 4, 8),
                Children = {
                    new TextBlock {
                        Text = "Spiral Atlas",
                        FontFamily = ManagerTheme.SERIF,
                        FontSize = 17,
                        FontWeight = FontWeight.SemiBold,
                        Foreground = ManagerTheme.Brush(ManagerTheme.GOLD_LIGHT),
                    },
                    new TextBlock {
                        Text = "Choose a realm on the left spine or jump to a pinned chapter.",
                        FontSize = 11.5,
                        Foreground = MUTED,
                        TextWrapping = TextWrapping.Wrap,
                    },
                    new Border { Height = 1, Margin = new Thickness(0, 6, 0, 0), Background = ManagerTheme.BRASS_HAIRLINE },
                },
            });
            foreach (var group in s_groups) {
                var g = group;
                _sideList.Children.Add(SidePage(g.Name, g.Icon, false, open: null, () => {
                    _userToggledDrawer = false;
                    _sideCollapsed = false;
                    if (g.Tabs.Length > 0) {
                        SelectTab(g.Tabs[0]);
                    }
                }));
            }
        }

        var pinned = _pinned.Where(s_tabs.ContainsKey).ToList();
        if (pinned.Count > 0) {
            _sideList.Children.Add(SideHeading("Pinned"));
            foreach (var tab in pinned) {
                _sideList.Children.Add(SideTab(tab, shown, pinnedRow: true));
            }
        }

        var recent = _recent.Where(t => s_tabs.ContainsKey(t) && !pinned.Contains(t)).Take(4).ToList();
        if (recent.Count > 0) {
            _sideList.Children.Add(SideHeading("Recent"));
            foreach (var tab in recent) {
                _sideList.Children.Add(SideTab(tab, shown, pinnedRow: false));
            }
        }
    }

    private static Button SpineItem(string name, string icon, bool active, string tip, Action click) {
        var indicator = new Border {
            Width = 3,
            Height = 20,
            CornerRadius = new CornerRadius(2),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center,
            Background = active ? ManagerTheme.Brush(ManagerTheme.GOLD) : Brushes.Transparent,
        };
        var glyph = ManagerTheme.Icon(icon, 18, active ? ManagerTheme.Brush(ManagerTheme.GOLD_LIGHT) : ManagerTheme.Brush(ManagerTheme.TEXT_SOFT));
        var grid = new Grid {
            Width = 44,
            Height = 38,
            Children = { indicator, glyph },
        };
        var button = new Button {
            Classes = { "spine-btn" },
            Cursor = new Cursor(StandardCursorType.Hand),
            Content = grid,
        };
        if (active) {
            button.Classes.Add("spine-active");
        }
        AutomationProperties.SetName(button, name);
        ToolTip.SetTip(button, tip);
        button.Click += (_, _) => click();
        return button;
    }

    /// <summary>A part of a page in the side bar (Bots: Ultimus, TCO7, Quest Team, Street bots); clicking it opens or folds its tabs.</summary>
    private static Button SidePart(string name, string icon, bool holdsShown, bool open, Action click) {
        var button = SideButton(new DockPanel {
            Children = {
                WithDock(new TextBlock { Text = open ? "⌄" : "›", Foreground = MUTED, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 2, 0) }, Dock.Right),
                WithDock(new Border { Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center, Child = ManagerTheme.Icon(icon, 14, ManagerTheme.Accent(name)) }, Dock.Left),
                new TextBlock {
                    Text = name, FontSize = 13, FontWeight = holdsShown ? FontWeight.SemiBold : FontWeight.Normal,
                    VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis,
                },
            },
        }, lit: false, click, left: 30);
        ToolTip.SetTip(button, open ? $"Fold {name}'s tabs" : $"Show {name}'s tabs");

        return button;
    }

    private static TextBlock SideHeading(string text) => new() {
        Text = text, FontSize = 11.5, FontWeight = FontWeight.SemiBold, Foreground = MUTED,
        Margin = new Thickness(10, 12, 0, 4),
    };

    private static Button SideButton(Control content, bool lit, Action click, double left = 8) {
        var inner = new DockPanel {
            Children = {
                WithDock(new Border {
                    Width = 3,
                    CornerRadius = new CornerRadius(2),
                    Margin = new Thickness(0, 2, 8, 2),
                    Background = lit ? ManagerTheme.Brush(ManagerTheme.GOLD) : Brushes.Transparent,
                }, Dock.Left),
                content,
            },
        };
        var button = new Button {
            Classes = { "chapter-btn" }, Content = inner, HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(Math.Max(4, left - 4), 5, 8, 5), MinHeight = 32,
            FontWeight = lit ? FontWeight.SemiBold : FontWeight.Normal,
        };
        if (lit) {
            button.Classes.Add("chapter-active");
        }
        button.Click += (_, _) => click();

        return button;
    }

    /// <summary>A page of the side bar: its icon tile and name; clicking it opens or folds its tabs.</summary>
    private static Button SidePage(string name, string icon, bool lit, bool? open, Action click) {
        var row = new DockPanel {
            Children = {
                WithDock(new Border {
                    Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center,
                    Child = ManagerTheme.Icon(icon, 15, lit ? ManagerTheme.Brush(ManagerTheme.GOLD) : ManagerTheme.Brush(ManagerTheme.TEXT_SOFT)),
                }, Dock.Left),
            },
        };
        if (open is { } isOpen) {
            row.Children.Add(WithDock(new TextBlock { Text = isOpen ? "⌄" : "›", Foreground = MUTED, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 2, 0) }, Dock.Right));
        }

        row.Children.Add(new TextBlock { Text = name, VerticalAlignment = VerticalAlignment.Center, FontSize = 14, FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
        var button = SideButton(row, lit && open is null, click);
        ToolTip.SetTip(button, name == HOME ? "Start here: run the server and search everything." : s_groups.FirstOrDefault(g => g.Name == name).About);

        return button;
    }

    /// <summary>A tab under its page in the side bar.</summary>
    private Button SideSubTab(string tab, bool lit, double left = 36) {
        var (icon, line) = s_tabs[tab];
        var button = SideButton(new DockPanel {
            Children = {
                WithDock(new Border { Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center, Child = ManagerTheme.Icon(icon, 13, ManagerTheme.Accent(tab)) }, Dock.Left),
                new TextBlock { Text = tab, FontSize = 13, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis },
            },
        }, lit, () => SelectTab(tab), left: left);
        ToolTip.SetTip(button, line);

        return button;
    }

    /// <summary>A tab under Pinned or Recent: its icon and name, and which page it is on.</summary>
    private Button SideTab(string tab, string shown, bool pinnedRow) {
        var (icon, line) = s_tabs[tab];
        var button = SideButton(new DockPanel {
            Children = {
                WithDock(new Border {
                    Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center,
                    Child = pinnedRow ? ManagerTheme.Icon("star", 13, ManagerTheme.Brush(ManagerTheme.BLOCK_WHEN)) : ManagerTheme.Icon(icon, 13, ManagerTheme.Accent(tab)),
                }, Dock.Left),
                new StackPanel {
                    Children = {
                        new TextBlock { Text = tab, FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis },
                        new TextBlock { Text = GroupOf(tab) ?? "", FontSize = 11, Foreground = MUTED },
                    },
                },
            },
        }, tab == shown, () => SelectTab(tab));
        ToolTip.SetTip(button, line);

        return button;
    }

    /// <summary>
    /// Makes the window no bigger than the screen it opened on (less the taskbar). It opens 1240 by 840; on a laptop screen,
    /// or with Windows' text made bigger, that ran past the bottom of the screen, so the side bar's last rows were under the
    /// taskbar and could not be clicked or scrolled to.
    /// </summary>
    private void FitToScreen() {
        try {
            if ((Screens.ScreenFromWindow(this) ?? Screens.Primary) is not { } screen) {
                return;
            }

            var area = screen.WorkingArea;
            var scale = screen.Scaling > 0 ? screen.Scaling : 1;
            var roomWide = area.Width / scale - 12;
            var roomHigh = area.Height / scale - 12;
            if (Width <= roomWide && Height <= roomHigh) {
                return;
            }

            Width = Math.Max(MinWidth, Math.Min(Width, roomWide));
            Height = Math.Max(MinHeight, Math.Min(Height, roomHigh));
            Position = new PixelPoint(
                area.X + Math.Max(0, (int) ((area.Width - Width * scale) / 2)),
                area.Y + Math.Max(0, (int) ((area.Height - Height * scale) / 2)));
        }
        catch (InvalidOperationException) {
            // Left as it opened.
        }
    }

    private List<string> ReadPageList(string file) {
        try {
            var path = Path.Combine(_manager.InstallFolder, file);
            return File.Exists(path) ? [.. File.ReadAllLines(path).Select(l => l.Trim()).Where(l => l.Length > 0).Distinct()] : [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            return [];
        }
    }

    private void WritePageList(string file, List<string> tabs) {
        try {
            File.WriteAllLines(Path.Combine(_manager.InstallFolder, file), tabs);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            // Not kept this time; the side bar still shows it until the app closes.
        }
    }

}
