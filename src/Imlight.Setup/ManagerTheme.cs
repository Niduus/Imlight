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
using Avalonia;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Data;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Transformation;
using Avalonia.Styling;

namespace Imlight.Setup;

/// <summary>
/// The look of the whole Manager in one place: its colours, fonts, sizes, corner radius and icons, and the styles that
/// give every tab's buttons, boxes and switches the same look as the block editor. AreaStyle (the Customs tab's areas)
/// and BlockColors (the block editor) read their colours from here.
/// </summary>
internal static class ManagerTheme {

    // ---------------------------------------------------------------------
    // Colours
    // ---------------------------------------------------------------------

    // The colour set in use (ManagerThemes.cs): J3's Astral Observatory look unless the person picked another one in
    // Settings > Ahziael > Look. Every colour below is read from it, so a new set recolours whatever is built after it.
    private static ThemePalette s_palette = ThemePalette.Observatory;
    private static int s_paletteVersion;

    internal static ThemePalette Palette => s_palette;

    /// <summary>Puts a colour set in use for everything built from now on (ThemeChoice.Load/Save call this).</summary>
    internal static void Use(ThemePalette palette) {
        if (!ReferenceEquals(s_palette, palette)) {
            s_palette = palette;
            s_paletteVersion++;
        }
    }

    /// <summary>
    /// A colour drawn for one page or one moment (the background's page tints, its sparks): unchanged in the Observatory
    /// look, pulled towards the colours of any other look so the background matches it.
    /// </summary>
    internal static Color Tinted(Color color, bool second = false) => ReferenceEquals(s_palette, ThemePalette.Observatory)
        ? color
        : ThemePalette.Mix(color, second ? s_palette.Jade : s_palette.Accent, 0.7);

    // Spiral Atlas & Arcane Scriptorium palette: nocturnal midnight slate-teal, burnished brass, and aether jade.
    internal static Color BACKGROUND => s_palette.Background;
    internal static Color SIDEBAR => s_palette.Sidebar;
    internal static Color DRAWER => s_palette.Drawer;
    internal static Color SURFACE => s_palette.Surface;
    internal static Color SURFACE_HIGH => s_palette.SurfaceHigh;
    internal static Color SURFACE_HOVER => s_palette.SurfaceHover;
    internal static Color FIELD => s_palette.Field;
    internal static Color LINE => s_palette.Line;
    internal static Color LINE_STRONG => s_palette.LineStrong;
    internal static Color TEXT => s_palette.Text;
    internal static Color TEXT_SOFT => s_palette.TextSoft;
    internal static Color MUTED => s_palette.Muted;

    /// <summary>Astral Amethyst: preserved intentionally for the official emblem and focused highlights.</summary>
    internal static Color ACCENT => s_palette.Accent;
    internal static Color ACCENT_LIGHT => s_palette.AccentLight;
    internal static Color ACCENT_DARK => s_palette.AccentDark;

    /// <summary>The second colour of Ahziael's name and banners, which fade from the accent into it.</summary>
    internal static Color ACCENT_GLOW => s_palette.AccentGlow;

    internal static Color ORCHID => s_palette.Orchid;
    internal static Color GOLD => s_palette.Gold;
    internal static Color GOLD_LIGHT => s_palette.GoldLight;
    internal static Color GOLD_DARK => s_palette.GoldDark;
    internal static Color GOLD_INK => s_palette.GoldInk;

    internal static Color JADE => s_palette.Jade;
    internal static Color JADE_LIGHT => s_palette.JadeLight;
    internal static Color JADE_DARK => s_palette.JadeDark;

    internal static Color GOOD => s_palette.Good;
    internal static Color WARN => s_palette.Warn;
    internal static Color BAD => s_palette.Bad;
    internal static Color BAD_TEXT => s_palette.BadText;

    /// <summary>What the code does, in braces after a spell's own words: bright and full strength so it reads well.</summary>
    internal static Color CODE_TEXT => s_palette.CodeText;

    internal static Color LOG_BACK => s_palette.LogBack;
    internal static Color LOG_TEXT => s_palette.LogText;

    // The three kinds of block (Scratch-like: When, If, Do) and their darker edges.
    internal static readonly Color BLOCK_WHEN = Color.FromRgb(224, 163, 35);
    internal static readonly Color BLOCK_WHEN_EDGE = Color.FromRgb(179, 127, 18);
    internal static readonly Color BLOCK_IF = Color.FromRgb(58, 143, 217);
    internal static readonly Color BLOCK_IF_EDGE = Color.FromRgb(36, 104, 166);
    internal static readonly Color BLOCK_DO = Color.FromRgb(139, 92, 214);
    internal static readonly Color BLOCK_DO_EDGE = Color.FromRgb(101, 56, 168);
    // Passive blocks: always true of a combatant, with no When.
    internal static readonly Color BLOCK_PASSIVE = Color.FromRgb(46, 166, 120);
    internal static readonly Color BLOCK_PASSIVE_EDGE = Color.FromRgb(28, 121, 86);

    // The parts of a custom area (the Customs tab).
    internal static readonly Color AREA_ZONE = Color.FromRgb(64, 176, 168);
    internal static readonly Color AREA_GENERAL = Color.FromRgb(140, 150, 165);
    internal static readonly Color AREA_OBJECTS = Color.FromRgb(76, 141, 230);
    internal static readonly Color AREA_SIGIL = Color.FromRgb(226, 180, 60);
    internal static readonly Color AREA_COMBAT = Color.FromRgb(222, 92, 72);
    internal static readonly Color AREA_CREATURES = Color.FromRgb(86, 178, 98);
    internal static readonly Color AREA_REMOVED = Color.FromRgb(200, 84, 110);
    internal static readonly Color AREA_ENCOUNTERS = Color.FromRgb(232, 128, 52);
    internal static readonly Color AREA_DISTINCT = Color.FromRgb(150, 110, 220);
    internal static readonly Color AREA_EXIT = Color.FromRgb(56, 160, 220);
    internal static readonly Color AREA_ADVANCED = Color.FromRgb(120, 128, 140);

    // When a change counts.
    internal static Color TIMING_LIVE => GOOD;
    internal static readonly Color TIMING_NEXT_USE = Color.FromRgb(70, 130, 220);
    internal static Color TIMING_RELOAD => WARN;

    /// <summary>The colour of each tab and each kind of section, by name.</summary>
    private static readonly Dictionary<string, Color> s_accents = new() {
        // The side bar's pages.
        ["Home"] = Color.FromRgb(118, 100, 245),
        ["What's New"] = Color.FromRgb(70, 170, 245),
        ["AI Guide"] = Color.FromRgb(196, 120, 255),
        ["Database"] = Color.FromRgb(58, 143, 217),
        ["Progress"] = Color.FromRgb(240, 170, 60),
        ["Create"] = Color.FromRgb(217, 101, 59),
        ["Game Rules"] = Color.FromRgb(46, 170, 98),
        ["Help"] = Color.FromRgb(46, 160, 140),
        ["Quest Team"] = Color.FromRgb(120, 150, 235),
        ["Bots"] = Color.FromRgb(150, 125, 240),
        ["Street Bots"] = Color.FromRgb(120, 170, 220),
        // The Hive mind, honey gold.
        ["Hive mind"] = Color.FromRgb(232, 176, 44),
        // Tabs.
        ["Play"] = Color.FromRgb(46, 170, 98),
        ["Commands"] = BLOCK_WHEN,
        ["Lookup"] = BLOCK_IF,
        ["Wiki"] = Color.FromRgb(90, 160, 235),
        ["Locations"] = Color.FromRgb(70, 175, 120),
        ["Quests"] = Color.FromRgb(214, 150, 48),
        ["My Quests"] = Color.FromRgb(214, 150, 48),
        ["Phrases"] = Color.FromRgb(150, 110, 210),
        ["Spells"] = Color.FromRgb(196, 74, 112),
        ["Gear"] = Color.FromRgb(52, 170, 200),
        ["Recipes"] = Color.FromRgb(168, 120, 60),
        ["Furniture"] = Color.FromRgb(196, 140, 90),
        ["Items"] = Color.FromRgb(70, 180, 140),
        ["Badges"] = Color.FromRgb(220, 180, 70),
        ["Vendors"] = Color.FromRgb(120, 150, 60),
        ["Pet Talents"] = Color.FromRgb(230, 110, 160),
        ["Pet Derby"] = Color.FromRgb(240, 150, 60),
        ["Fast Forward"] = Color.FromRgb(240, 170, 60),
        ["Bonus Stats"] = Color.FromRgb(240, 170, 60),
        ["Best Gear"] = Color.FromRgb(70, 190, 170),
        ["Collect Spells"] = Color.FromRgb(150, 120, 230),
        ["Unlearn Spells"] = Color.FromRgb(200, 110, 150),
        ["Bosses"] = Color.FromRgb(217, 101, 59),
        ["Player Cheats"] = Color.FromRgb(232, 170, 40),
        ["Boss Test"] = Color.FromRgb(217, 101, 59),
        ["Customs"] = BLOCK_DO,
        ["Share"] = Color.FromRgb(64, 160, 220),
        ["Guides"] = Color.FromRgb(46, 160, 140),
        ["Credits"] = Color.FromRgb(230, 110, 160),
        ["Overview"] = Color.FromRgb(72, 176, 120),
        ["Server"] = Color.FromRgb(63, 167, 160),
        ["Announcements"] = Color.FromRgb(224, 128, 72),
        ["Logs"] = Color.FromRgb(108, 122, 140),
        ["Settings"] = ACCENT,
        ["Accounts"] = Color.FromRgb(199, 92, 154),
        ["Game Files"] = Color.FromRgb(201, 162, 39),
        ["Tools"] = Color.FromRgb(140, 150, 165),
        [Edition.NAME] = Color.FromRgb(140, 150, 165),
        ["Game Modes"] = Color.FromRgb(154, 92, 201),
        ["Battles and World"] = Color.FromRgb(217, 101, 59),
        ["On and Off"] = Color.FromRgb(63, 166, 90),
        ["Teleport Rooms"] = Color.FromRgb(96, 120, 220),
        ["Animations"] = Color.FromRgb(214, 120, 200),
        ["Events"] = Color.FromRgb(70, 130, 220),
        ["Shops and Codes"] = Color.FromRgb(201, 162, 39),
        // The boss editor's sections.
        ["identity"] = Color.FromRgb(63, 167, 160),
        ["stats"] = Color.FromRgb(217, 101, 59),
        ["deck"] = BLOCK_IF,
        ["drops"] = Color.FromRgb(201, 162, 39),
        ["rewards"] = Color.FromRgb(63, 166, 90),
        ["forms"] = Color.FromRgb(154, 92, 201),
        ["cheats"] = BLOCK_WHEN,
        // Other sections.
        ["zone"] = AREA_ZONE,
    };

    internal static Color AccentColor(string name) => name switch {
        "good" => GOOD,
        "warn" => WARN,
        "bad" => BAD,
        "accent" => ACCENT,
        _ => s_accents.TryGetValue(name, out var color) ? color : Color.FromRgb(108, 122, 140),
    };

    internal static IBrush Accent(string name) => Brush(AccentColor(name));

    internal static IBrush Brush(Color color, byte alpha = 255) => new SolidColorBrush(Color.FromArgb(alpha, color.R, color.G, color.B));

    internal static IBrush BACKGROUND_BRUSH => Brush(BACKGROUND);
    internal static IBrush SIDEBAR_BRUSH => Brush(SIDEBAR, 208);
    internal static IBrush DRAWER_BRUSH => Brush(DRAWER, 188);
    internal static IBrush FOLIO_BRUSH => Brush(SURFACE, 174);
    internal static IBrush BRASS_HAIRLINE => Brush(GOLD, 128);

    // Glass and glow: the panels are see-through white over the window's slowly drifting colours
    // (ManagerWindow.Glass.cs), so the colours glow through them. Pop-ups keep solid colours.
    internal static IBrush Glass(byte alpha) => Brush(Colors.White, alpha);

    internal static IBrush SURFACE_BRUSH => Brush(SURFACE, 184);
    internal static IBrush SURFACE_HIGH_BRUSH => Brush(SURFACE_HIGH, 198);
    internal static IBrush LINE_BRUSH => Brush(LINE, 210);
    internal static IBrush TEXT_BRUSH => Brush(TEXT);
    internal static IBrush MUTED_BRUSH => Brush(MUTED);

    // ---------------------------------------------------------------------
    // Fonts, sizes and corners
    // ---------------------------------------------------------------------

    internal static readonly FontFamily MONO = new("Cascadia Mono, Consolas, Menlo, DejaVu Sans Mono, monospace");
    internal static readonly FontFamily SERIF = new("Georgia, Cambria, Palatino Linotype, Times New Roman, serif");

    internal const double FONT_APP = 19;
    internal const double FONT_PAGE = 24;
    internal const double FONT_SECTION = 16;
    internal const double FONT_HEADING = 15;
    internal const double FONT_BODY = 14;
    internal const double FONT_SMALL = 12;

    internal const double RADIUS = 6;
    internal const double RADIUS_SMALL = 5;
    internal const double RADIUS_PILL = 999;

    internal const double GAP = 14;
    internal const double PAD = 18;
    internal const double CONTROL_HEIGHT = 34;
    internal const double PAGE_MAX_WIDTH = 1060;
    internal const double WIDE_PAGE_MAX_WIDTH = 1720;
    // A page of cards in two columns on a wide window (CardColumns), and the lines over it.
    internal const double TWO_COLUMN_MAX_WIDTH = PAGE_MAX_WIDTH * 2 + GAP;

    // ---------------------------------------------------------------------
    // Icons (drawn on a 24 by 24 grid, so they show before the game files are found)
    // ---------------------------------------------------------------------

    private static string F(double value) => value.ToString(CultureInfo.InvariantCulture);

    // A circle and an ellipse as path data.
    private static string C(double x, double y, double r) => E(x, y, r, r);

    private static string E(double x, double y, double rx, double ry)
        => $"M{F(x - rx)} {F(y)}a{F(rx)} {F(ry)} 0 1 0 {F(2 * rx)} 0a{F(rx)} {F(ry)} 0 1 0 {F(-2 * rx)} 0z";

    // Name: (path data, filled). Filled icons are painted, the others drawn as lines.
    private static readonly Dictionary<string, (string Data, bool Filled)> s_icons = new() {
        // Blocks and the boss editor.
        ["flag"] = ("M5 3h2v18H5z M8 4h11l-2.5 4 2.5 4H8z", true),
        ["bolt"] = ("M13 2L4 14h7l-1 8 9-12h-7z", true),
        ["clock"] = (C(12, 12, 9) + " M12 7v5l3.5 2.5", false),
        ["clockend"] = (C(12, 12, 9) + " M12 7v5h-4", false),
        ["heart"] = ("M12 21s-7-4.6-9.3-9.1C1.2 8.9 3 5 6.6 5c2.1 0 3.4 1.2 4.4 2.6C12 6.2 13.3 5 15.4 5 19 5 20.8 8.9 19.3 11.9 17 16.4 12 21 12 21z", true),
        ["heal"] = ("M9 3h6v6h6v6h-6v6H9v-6H3V9h6z", true),
        ["shield"] = ("M12 2l8 3v6c0 5-3.5 9-8 11-4.5-2-8-6-8-11V5z", true),
        ["sword"] = ("M20 4L9.5 14.5 M6.5 12.5l5 5 M4 17l3 3 M20 4v4.5 M20 4h-4.5", false),
        ["skull"] = ("F0 M12 3c-4.4 0-8 3.1-8 7.5 0 2.4 1.1 4 2.5 5V19h3v-2h1v2h3v-2h1v2h3v-3.5c1.4-1 2.5-2.6 2.5-5C20 6.1 16.4 3 12 3z " + C(9, 10.5, 1.8) + " " + C(15, 10.5, 1.8), true),
        ["dice"] = ("F0 M5 3h14a2 2 0 0 1 2 2v14a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2V5a2 2 0 0 1 2-2z " + C(8, 8, 1.6) + " " + C(12, 12, 1.6) + " " + C(16, 16, 1.6), true),
        ["chat"] = ("M4 4h16a1 1 0 0 1 1 1v11a1 1 0 0 1-1 1H9l-5 4v-4a1 1 0 0 1-1-1V5a1 1 0 0 1 1-1z", true),
        ["quote"] = ("M3 5h18v11H10l-5 4v-4H3z M7 9h10 M7 12h6", false),
        // Discord's logo (its "Clyde"), filled, for the header's Discord button.
        ["discord"] = ("M20.317 4.37a19.79 19.79 0 0 0-4.885-1.515.074.074 0 0 0-.079.037c-.21.375-.444.865-.608 1.25a18.27 18.27 0 0 0-5.487 0 12.64 12.64 0 0 0-.617-1.25.077.077 0 0 0-.079-.037A19.74 19.74 0 0 0 3.677 4.37a.07.07 0 0 0-.032.028C.533 9.046-.32 13.58.099 18.058a.082.082 0 0 0 .031.056 19.9 19.9 0 0 0 5.993 3.03.078.078 0 0 0 .084-.028c.462-.63.874-1.295 1.226-1.994a.076.076 0 0 0-.042-.106 13.1 13.1 0 0 1-1.872-.892.077.077 0 0 1-.008-.128c.126-.094.252-.192.372-.291a.074.074 0 0 1 .078-.01c3.928 1.793 8.18 1.793 12.062 0a.074.074 0 0 1 .078.009c.12.099.246.198.373.292a.077.077 0 0 1-.006.127 12.3 12.3 0 0 1-1.873.892.077.077 0 0 0-.041.107c.36.698.772 1.362 1.225 1.993a.076.076 0 0 0 .084.028 19.84 19.84 0 0 0 6.002-3.03.077.077 0 0 0 .032-.054c.5-5.177-.838-9.674-3.549-13.66a.061.061 0 0 0-.031-.029zM8.02 15.331c-1.183 0-2.157-1.086-2.157-2.419 0-1.333.956-2.419 2.157-2.419 1.21 0 2.176 1.095 2.157 2.42 0 1.332-.956 2.418-2.157 2.418zm7.975 0c-1.183 0-2.157-1.086-2.157-2.419 0-1.333.955-2.419 2.157-2.419 1.21 0 2.176 1.095 2.157 2.42 0 1.332-.946 2.418-2.157 2.418z", true),
        ["sparkle"] = ("M12 2l2.4 6.6L21 11l-6.6 2.4L12 20l-2.4-6.6L3 11l6.6-2.4z M19 2l.8 2.2L22 5l-2.2.8L19 8l-.8-2.2L16 5l2.2-.8z", true),
        ["stop"] = ("M8 2h8l6 6v8l-6 6H8l-6-6V8z", true),
        ["repeat"] = ("M17 2l4 4-4 4 M3 11V9a3 3 0 0 1 3-3h15 M7 22l-4-4 4-4 M21 13v2a3 3 0 0 1-3 3H3", false),
        ["target"] = (C(12, 12, 8) + " " + C(12, 12, 3) + " M12 1v4 M12 19v4 M1 12h4 M19 12h4", false),
        ["pips"] = (C(5, 12, 3) + " " + C(12, 12, 3) + " " + C(19, 12, 3), true),
        ["book"] = ("M3 5.5C5.5 4 8.5 4 12 6.2c3.5-2.2 6.5-2.2 9-.7V19c-2.5-1.5-5.5-1.5-9 .7-3.5-2.2-6.5-2.2-9-.7z M12 6.2v13.5", false),
        ["user"] = (C(12, 7.5, 4) + " M4 21c0-4.4 3.6-7.5 8-7.5s8 3.1 8 7.5z", true),
        // Three honeycomb cells (the Hive mind).
        ["hive"] = ("M8 3l4 2.3v4.6L8 12.2 4 9.9V5.3z M16 3l4 2.3v4.6l-4 2.3-4-2.3V5.3z M12 11.8l4 2.3v4.6L12 21l-4-2.3v-4.6z", false),
        ["users"] = (C(9, 8, 3.5) + " M2 20c0-3.9 3.1-6.5 7-6.5s7 2.6 7 6.5z " + C(17, 7, 2.8) + " M17.5 12c2.6.2 4.5 2.4 4.5 5.5h-4.5", true),
        ["swap"] = ("M4 7h14l-3.5-3.5 M20 17H6l3.5 3.5", false),
        ["layers"] = ("M12 2l10 5-10 5L2 7z M2 12l10 5 10-5 M2 17l10 5 10-5", false),
        ["crown"] = ("M3 7l4.5 4L12 4l4.5 7L21 7l-2 12H5z", true),
        ["id"] = ("M3 5h18v14H3z M6.5 9h4v5h-4z M13 10h5 M13 14h4", false),
        ["stats"] = ("M4 20V10h4v10z M10 20V4h4v16z M16 20v-7h4v7z", true),
        ["cards"] = ("M8 3h11a2 2 0 0 1 2 2v12h-2V5H8z M5 7h10a2 2 0 0 1 2 2v11a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2V9a2 2 0 0 1 2-2z", true),
        ["bag"] = ("M4 9h16l-1.5 11a2 2 0 0 1-2 1.7h-9a2 2 0 0 1-2-1.7z M8 9V7a4 4 0 0 1 8 0v2h-2V7a2 2 0 0 0-4 0v2z", true),
        ["puzzle"] = ("M10 3a2 2 0 0 1 4 0v2h5v5h-2a2 2 0 0 0 0 4h2v5h-5v-2a2 2 0 0 0-4 0v2H5v-5h2a2 2 0 0 0 0-4H5V5h5z", true),
        ["broom"] = ("M20 3l-8 8 M7 10l7 7 M7 10c-2 2-4 3-5 8 5-1 6-3 8-5", false),
        ["hourglass"] = ("M6 3h12 M6 21h12 M7 3c0 6 10 5 10 9s-10 3-10 9 M17 3c0 6-10 5-10 9s10 3 10 9", false),
        ["music"] = ("M9 18V5l11-2v13 M9 18a3 3 0 1 1-3-3 3 3 0 0 1 3 3z M20 16a3 3 0 1 1-3-3 3 3 0 0 1 3 3z", false),
        ["once"] = (C(12, 12, 9) + " M10 8.5l2.5-1.5v10", false),
        ["list"] = ("M8 6h13 M8 12h13 M8 18h13 M3 6h1 M3 12h1 M3 18h1", false),
        ["hit"] = ("M12 2l1.8 5.5L19 5l-2.5 5.2L22 12l-5.5 1.8L19 19l-5.2-2.5L12 22l-1.8-5.5L5 19l2.5-5.2L2 12l5.5-1.8L5 5l5.2 2.5z", true),
        ["drop"] = ("M12 3s6 6.5 6 11a6 6 0 0 1-12 0c0-4.5 6-11 6-11z", true),
        ["school"] = ("M12 3l9 4.5-9 4.5-9-4.5z M6 10v5c0 1.7 2.7 3 6 3s6-1.3 6-3v-5", false),
        ["note"] = ("M5 3h10l4 4v14H5z M14 3v5h5 M8 12h8 M8 16h6", false),
        // Toolbars and buttons.
        ["plus"] = ("M12 5v14 M5 12h14", false),
        ["copy"] = ("M8 8h12v12H8z M4 16V4h12", false),
        ["trash"] = ("M4 7h16 M9 7V4h6v3 M6 7l1 13h10l1-13", false),
        ["bin"] = ("M4 7h16 M9 7V4h6v3 M6 7l1 13h10l1-13 M10 11v6 M14 11v6", false),
        ["eye"] = ("M2 12s4-7 10-7 10 7 10 7-4 7-10 7S2 12 2 12z " + C(12, 12, 3), false),
        ["eyeoff"] = ("M2 12s4-7 10-7 10 7 10 7-4 7-10 7S2 12 2 12z M3 3l18 18", false),
        ["grip"] = (C(9, 6, 1.6) + " " + C(15, 6, 1.6) + " " + C(9, 12, 1.6) + " " + C(15, 12, 1.6) + " " + C(9, 18, 1.6) + " " + C(15, 18, 1.6), true),
        ["up"] = ("M6 15l6-6 6 6", false),
        ["down"] = ("M6 9l6 6 6-6", false),
        ["right"] = ("M9 6l6 6-6 6", false),
        ["undo"] = ("M9 14L4 9l5-5 M4 9h10a6 6 0 0 1 0 12h-3", false),
        ["search"] = (C(10.5, 10.5, 6.5) + " M15.5 15.5L21 21", false),
        ["play"] = ("M7 4.5v15a.8.8 0 0 0 1.2.7l12-7.5a.8.8 0 0 0 0-1.4l-12-7.5A.8.8 0 0 0 7 4.5z", true),
        ["square"] = ("M6 5h12a1 1 0 0 1 1 1v12a1 1 0 0 1-1 1H6a1 1 0 0 1-1-1V6a1 1 0 0 1 1-1z", true),
        ["save"] = ("M5 3h11l4 4v12a2 2 0 0 1-2 2H6a2 2 0 0 1-2-2V5a2 2 0 0 1 1-2z M8 3v5h7V3 M7 21v-7h10v7", false),
        ["folder"] = ("M3 7a2 2 0 0 1 2-2h4l2 2h8a2 2 0 0 1 2 2v9a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2z", false),
        ["pencil"] = ("M15.5 4.5l4 4L8 20H4v-4z M13 7l4 4", false),
        ["coin"] = (C(12, 12, 9) + " M12 6.5v11 M14.8 8.8c-.6-.8-1.6-1.2-2.8-1.2-1.6 0-2.8.8-2.8 2s1.2 1.7 2.8 2 2.8.8 2.8 2-1.2 2-2.8 2c-1.3 0-2.4-.5-3-1.4", false),
        ["star"] = ("M12 2l3 6.3 6.9.9-5 4.8 1.2 6.9L12 17.6 5.9 20.9 7.1 14l-5-4.8 6.9-.9z", true),
        ["starline"] = ("M12 2l3 6.3 6.9.9-5 4.8 1.2 6.9L12 17.6 5.9 20.9 7.1 14l-5-4.8 6.9-.9z", false),
        ["card"] = ("M6 2h12a2 2 0 0 1 2 2v16a2 2 0 0 1-2 2H6a2 2 0 0 1-2-2V4a2 2 0 0 1 2-2z M8 6h8v7H8z M8 16h8 M8 18.5h5", false),
        ["refresh"] = ("M20 12a8 8 0 1 1-2.4-5.7 M20 4v4.5h-4.5", false),
        ["power"] = ("M12 3v9 M6.4 6.6a8 8 0 1 0 11.2 0", false),
        ["globe"] = (C(12, 12, 9) + " M3 12h18 M12 3c3 3.5 3 14.5 0 18 M12 3c-3 3.5-3 14.5 0 18", false),
        ["download"] = ("M12 3v12 M7 10l5 5 5-5 M4 20h16", false),
        ["check"] = ("M5 12.5l4.5 4.5L19 7.5", false),
        ["close"] = ("M6 6l12 12 M18 6L6 18", false),
        ["info"] = (C(12, 12, 9) + " M12 11v6 M12 7.5v.5", false),
        ["key"] = (C(8, 15, 4) + " M11 12l9-9 M16.5 6.5l3 3 M14 9l2 2", false),
        ["lock"] = ("M6 11h12v10H6z M8.5 11V8a3.5 3.5 0 0 1 7 0v3", false),
        ["unlock"] = ("M6 11h12v10H6z M8.5 11V8a3.5 3.5 0 0 1 6.8-1.2", false),
        ["gift"] = ("M4 9h16v4H4z M5.5 13h13v8h-13z M12 9v12 M12 9c-1.5-3.5-5.5-4-5.5-1.5S10 9 12 9zm0 0c1.5-3.5 5.5-4 5.5-1.5S14 9 12 9z", false),
        ["link"] = ("M10 14a4.5 4.5 0 0 0 6.4 0l3-3a4.5 4.5 0 0 0-6.4-6.4l-1 1 M14 10a4.5 4.5 0 0 0-6.4 0l-3 3a4.5 4.5 0 0 0 6.4 6.4l1-1", false),
        // Tabs.
        ["terminal"] = ("M4 4h16a1 1 0 0 1 1 1v14a1 1 0 0 1-1 1H4a1 1 0 0 1-1-1V5a1 1 0 0 1 1-1z M7 9l3 3-3 3 M12.5 15H17", false),
        ["server"] = ("M5 4h14a1 1 0 0 1 1 1v4a1 1 0 0 1-1 1H5a1 1 0 0 1-1-1V5a1 1 0 0 1 1-1z M5 14h14a1 1 0 0 1 1 1v4a1 1 0 0 1-1 1H5a1 1 0 0 1-1-1v-4a1 1 0 0 1 1-1z M7.5 7h1 M7.5 17h1 M12 7h4 M12 17h4", false),
        ["log"] = ("M6 3h12a1 1 0 0 1 1 1v16a1 1 0 0 1-1 1H6a1 1 0 0 1-1-1V4a1 1 0 0 1 1-1z M8.5 7.5h7 M8.5 11.5h7 M8.5 15.5h4", false),
        ["gear"] = (C(12, 12, 3.2) + " " + C(12, 12, 7.2) + " M12 2v2.8 M12 19.2V22 M2 12h2.8 M19.2 12H22 M4.9 4.9l2 2 M17.1 17.1l2 2 M4.9 19.1l2-2 M17.1 6.9l2-2", false),
        ["wrench"] = ("M14.7 6.3a1 1 0 0 0 0 1.4l1.6 1.6a1 1 0 0 0 1.4 0l3.4-3.4a6 6 0 0 1-7.9 7.9l-6.9 6.9a2.1 2.1 0 0 1-3-3l6.9-6.9a6 6 0 0 1 7.9-7.9z", false),
        ["home"] = ("M3 11l9-7 9 7 M5.5 9.5V20h13V9.5 M10 20v-6h4v6", false),
        // The parts of a custom area.
        ["pin"] = ("M12 21s-7-6.2-7-12a7 7 0 0 1 14 0c0 5.8-7 12-7 12z " + C(12, 9, 2.5), false),
        ["sliders"] = ("M4 6h9 M17 6h3 M15 4v4 M4 12h3 M11 12h9 M9 10v4 M4 18h11 M19 18h1 M17 16v4", false),
        ["cube"] = ("M12 2.5 20.5 7v10L12 21.5 3.5 17V7z M3.5 7 12 11.5 20.5 7 M12 11.5v10", false),
        ["sigil"] = (C(12, 12, 9) + " M12 5.5l1.9 4.2 4.6.4-3.5 3 1.1 4.5-4.1-2.4-4.1 2.4 1.1-4.5-3.5-3 4.6-.4z", false),
        ["ring"] = (C(12, 12, 9) + " " + C(12, 12, 4.5) + " M12 3v4.5 M12 16.5V21 M3 12h4.5 M16.5 12H21", false),
        ["paw"] = (E(5.8, 10, 1.8, 2.3) + " " + E(9.4, 5.8, 1.8, 2.3) + " " + E(14.6, 5.8, 1.8, 2.3) + " " + E(18.2, 10, 1.8, 2.3)
                   + " M12 11.5c-3 0-6 4-6 6.5 0 1.7 1.5 2.5 3 2.5 1.2 0 2-.6 3-.6s1.8.6 3 .6c1.5 0 3-.8 3-2.5 0-2.5-3-6.5-6-6.5z", true),
        ["arrows"] = ("M7 4 3 8l4 4 M3 8h14 M17 20l4-4-4-4 M21 16H7", false),
        ["ban"] = (C(12, 12, 9) + " M5.6 5.6l12.8 12.8", false),
        ["swords"] = ("M14.5 17.5 3 6V3h3l11.5 11.5 M13 19l6-6 M16 16l4 4 M19 21l2-2 M14.5 6.5 18 3h3v3l-3.5 3.5 M5 14l4 4 M7 17l-3 3 M3 19l2 2", false),
        ["crownline"] = ("M3 8l4.5 4L12 5l4.5 7L21 8l-2 11H5z", false),
        ["shuffle"] = ("M3 6h4l10 12h4 M17 15l3 3-3 3 M3 18h4l3-3.6 M14 9.6 17 6h4 M17 3l3 3-3 3", false),
        ["exit"] = ("M14 3h5a1 1 0 0 1 1 1v16a1 1 0 0 1-1 1h-5 M10 17l5-5-5-5 M15 12H3", false),
        ["radius"] = (C(12, 12, 9) + " M12 12l6.4-6.4 M15 5.6h3.4V9", false),
        ["crosshair"] = (C(12, 12, 8) + " M12 2v4 M12 18v4 M2 12h4 M18 12h4 " + C(12, 12, 1), false),
        ["file"] = ("M14 3H6a1 1 0 0 0-1 1v16a1 1 0 0 0 1 1h12a1 1 0 0 0 1-1V8z M14 3v5h5 M8 13h8 M8 17h6", false),
        ["code"] = ("M8 7l-5 5 5 5 M16 7l5 5-5 5 M14 4l-4 16", false),
        ["branch"] = ("M6 3v12 M18 9a3 3 0 1 0 0-6 3 3 0 0 0 0 6z M6 21a3 3 0 1 0 0-6 3 3 0 0 0 0 6z M18 9a9 9 0 0 1-9 9", false),
        ["map"] = ("M3 7l6-3 6 3 6-3v13l-6 3-6-3-6 3z M9 4v13 M15 7v13", false),
        // The Gear tab's stand-ins for the game's stat and mark pictures.
        ["wing"] = ("M2 19c5 0 9.5-1.6 12.5-4.6C17.4 11.5 19.5 7.6 21 3c-2.4 1.4-4.6 2.3-7 2.6.9.8 1.4 1.8 1.5 3-1.6-.4-3.1-.3-4.6.3 " +
                    "1 .7 1.6 1.6 1.8 2.7-1.7-.2-3.3.1-4.8.9 1 .6 1.6 1.5 1.8 2.6-2.3.3-4.4 1.6-6.7 3.9z", true),
        ["weight"] = ("M9 8.5a3 3 0 1 1 6 0h-1.7a1.3 1.3 0 1 0-2.6 0z M6 9.5h12l2.2 10.5H3.8z", true),
        ["gavel"] = ("M12.5 3.5l6 6 M9.5 6.5l6 6 M11 5l-2.5 2.5 6 6L17 11 M11.8 10.2 4 18l2 2 7.8-7.8 M3 21h8", false),
        ["flask"] = ("M9 3h6 M10 3v6l-5.2 9.2A2 2 0 0 0 6.5 21h11a2 2 0 0 0 1.7-2.8L14 9V3 M7.3 15h9.4", false),
        ["dna"] = ("M7 3c0 6 10 6 10 12 0 2.4-1.2 4.4-3 6 M17 3c0 6-10 6-10 12 0 2.4 1.2 4.4 3 6 M8.5 7h7 M8.5 17h7 M10 12h4", false),
    };

    internal static bool HasIcon(string name) => s_icons.ContainsKey(name);

    /// <summary>An icon as a control, in the given colour and size.</summary>
    internal static Control Icon(string name, double size, IBrush brush) {
        var path = IconPath(name);
        if (s_icons.TryGetValue(name, out var icon) && icon.Filled) {
            path.Fill = brush;
        }
        else {
            path.Stroke = brush;
        }

        return Boxed(path, size);
    }

    /// <summary>
    /// An icon in the colour of the text around it (a button's), so it follows the button when it is pointed at or
    /// switched off.
    /// </summary>
    internal static Control TextIcon(string name, double size) {
        var path = IconPath(name);
        var foreground = new Binding("Foreground") { RelativeSource = new RelativeSource(RelativeSourceMode.FindAncestor) { AncestorType = typeof(ContentPresenter) } };
        path.Bind(s_icons.TryGetValue(name, out var icon) && icon.Filled ? Shape.FillProperty : Shape.StrokeProperty, foreground);

        return Boxed(path, size);
    }

    // Each icon's shape is parsed once and shared: every button, tile and section header draws one.
    private static readonly Dictionary<string, Geometry> s_iconGeometry = [];

    private static Path IconPath(string name) {
        if (!s_icons.ContainsKey(name)) {
            name = "puzzle";
        }

        var (data, filled) = s_icons[name];
        if (!s_iconGeometry.TryGetValue(name, out var geometry)) {
            geometry = StreamGeometry.Parse(data);
            s_iconGeometry[name] = geometry;
        }

        var path = new Path { Data = geometry };
        if (!filled) {
            path.StrokeThickness = 2;
            path.StrokeLineCap = PenLineCap.Round;
            path.StrokeJoin = PenLineJoin.Round;
        }

        return path;
    }

    // A line icon drawn into a box of its own keeps its stroke inside and its proportions.
    private static Control Boxed(Path path, double size)
        => new Viewbox { Width = size, Height = size, Child = new Canvas { Width = 24, Height = 24, Children = { path } } };

    /// <summary>An icon medallion: dark slate well with a subtle rim instead of loud rainbow squares.</summary>
    internal static Border Tile(string name, IBrush background, double size = 34) {
        var tint = (background as ISolidColorBrush)?.Color ?? GOLD;
        var iconBrush = Brush(Mix(tint, TEXT, 0.35));
        return new Border {
            Width = size, Height = size, CornerRadius = new CornerRadius(Math.Max(5, size / 5.0)),
            Background = Brush(SURFACE_HIGH, 210),
            BorderBrush = Brush(Mix(LINE_STRONG, tint, 0.32), 185),
            BorderThickness = new Thickness(1),
            Child = new Border { Padding = new Thickness(size * 0.2), Child = Icon(name, size * 0.56, iconBrush) },
        };
    }

    /// <summary>An engraved folio container with a subtle brass top-edge accent rule.</summary>
    internal static Border Folio(Control content, Color? topAccent = null, Thickness? padding = null) {
        var accent = topAccent ?? GOLD;
        var rule = new Border {
            Height = 2,
            Background = new LinearGradientBrush {
                StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
                EndPoint = new RelativePoint(1, 0, RelativeUnit.Relative),
                GradientStops = {
                    new GradientStop(Color.FromArgb(165, accent.R, accent.G, accent.B), 0),
                    new GradientStop(Color.FromArgb(40, accent.R, accent.G, accent.B), 0.45),
                    new GradientStop(Color.FromArgb(0, accent.R, accent.G, accent.B), 1),
                },
            },
        };
        var body = new Border {
            Padding = padding ?? new Thickness(18, 14),
            Child = content,
        };
        return new Border {
            Background = FOLIO_BRUSH,
            BorderBrush = LINE_BRUSH,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(RADIUS),
            ClipToBounds = true,
            Child = new DockPanel {
                Children = {
                    Docked(rule, Dock.Top),
                    body,
                },
            },
        };
    }

    private const string LOGO_HALO_ARC = "M188.30 88.32 A78.00 78.00 0 1 1 141.68 41.70";
    private const string LOGO_MAIN_STAR = "M115.00 45.00 L119.21 104.84 L139.04 90.96 L125.16 110.79 L185.00 115.00 L125.16 119.21 L139.04 139.04 L119.21 125.16 L115.00 185.00 L110.79 125.16 L90.96 139.04 L104.84 119.21 L45.00 115.00 L104.84 110.79 L90.96 90.96 L110.79 104.84 Z";
    private const string LOGO_SMALL_STAR = "M170.15 42.85 L171.38 56.89 L175.10 54.90 L173.11 58.62 L187.15 59.85 L173.11 61.07 L175.10 64.80 L171.38 62.80 L170.15 76.85 L168.93 62.80 L165.20 64.80 L167.20 61.07 L153.15 59.85 L167.20 58.62 L165.20 54.90 L168.93 56.89 Z";
    private const string LOGO_RULE_STAR = "M11 0 L11.84 8.97 L14.53 7.46 L13.03 10.16 L22 11 L13.03 11.84 L14.53 14.54 L11.84 13.03 L11 22 L10.16 13.03 L7.46 14.54 L8.97 11.84 L0 11 L8.97 10.16 L7.46 7.46 L10.16 8.97 Z";
    private const string LOGO_WORDMARK = "M269.648 74.36 306.272 154.328H286.112L262.816 95.976ZM245.568 146.824Q244.672 149.064 245.232 150.632Q245.792 152.2 247.136 153.04Q248.48 153.88 249.824 153.88H250.832V155.0H226.864V153.88Q226.864 153.88 227.368 153.88Q227.872 153.88 227.872 153.88Q230.448 153.88 233.192 152.256Q235.936 150.632 237.728 146.824ZM269.648 74.36 270.096 88.024 242.32 154.664H234.144L263.152 89.032Q263.488 88.36 264.328 86.512Q265.168 84.664 266.12 82.312Q267.072 79.96 267.856 77.776Q268.64 75.592 268.64 74.36ZM281.408 128.344V133.048H248.48V128.344ZM283.088 146.824H302.688Q304.592 150.632 307.28 152.256Q309.968 153.88 312.544 153.88Q312.544 153.88 312.992 153.88Q313.44 153.88 313.44 153.88V155.0H277.824V153.88H278.832Q281.072 153.88 282.752 152.032Q284.432 150.184 283.088 146.824ZM403.52 76.6V155.0H386.72V76.6ZM350.432 76.6V155.0H333.632V76.6ZM387.728 113.56V118.376H349.312V113.56ZM333.968 146.824V155.0H325.008V153.88Q325.008 153.88 325.736 153.88Q326.464 153.88 326.464 153.88Q329.376 153.88 331.448 151.808Q333.52 149.736 333.632 146.824ZM333.968 84.776H333.632Q333.52 81.864 331.448 79.792Q329.376 77.72 326.464 77.72Q326.464 77.72 325.736 77.72Q325.008 77.72 325.008 77.72V76.6H333.968ZM350.096 146.824H350.432Q350.544 149.736 352.616 151.808Q354.688 153.88 357.6 153.88Q357.6 153.88 358.272 153.88Q358.944 153.88 359.056 153.88V155.0H350.096ZM350.096 84.776V76.6H359.056V77.72Q358.944 77.72 358.272 77.72Q357.6 77.72 357.6 77.72Q354.688 77.72 352.616 79.792Q350.544 81.864 350.432 84.776ZM387.056 146.824V155.0H378.096V153.88Q378.208 153.88 378.88 153.88Q379.552 153.88 379.552 153.88Q382.464 153.88 384.592 151.808Q386.72 149.736 386.72 146.824ZM387.056 84.776H386.72Q386.72 81.864 384.592 79.792Q382.464 77.72 379.552 77.72Q379.552 77.72 378.88 77.72Q378.208 77.72 378.096 77.72V76.6H387.056ZM403.184 146.824H403.52Q403.632 149.736 405.704 151.808Q407.776 153.88 410.688 153.88Q410.688 153.88 411.416 153.88Q412.144 153.88 412.144 153.88V155.0H403.184ZM403.184 84.776V76.6H412.144V77.72Q412.144 77.72 411.416 77.72Q410.688 77.72 410.688 77.72Q407.776 77.72 405.704 79.792Q403.632 81.864 403.52 84.776ZM494.608 75.032Q494.608 75.032 494.608 75.536Q494.608 76.04 494.608 76.04L450.48 155.0H431.888V153.992L472.88 81.192H433.456V76.488H482.736Q484.976 76.488 487.496 76.264Q490.016 76.04 491.976 75.704Q493.936 75.368 494.608 75.032ZM493.376 150.296 492.704 155.0H439.728V150.296ZM497.744 132.488 493.712 155.0H473.216L474.672 151.416L476.464 150.296Q483.856 150.296 489.176 145.424Q494.496 140.552 496.624 132.488ZM445.888 81.192Q440.624 81.304 437.6 84.384Q434.576 87.464 434.576 92.728V94.072H433.456V80.856H445.888ZM433.456 74.472Q434.576 74.92 436.872 75.368Q439.168 75.816 441.968 76.152Q444.768 76.488 447.12 76.488L433.456 77.72ZM541.008 76.6V155.0H524.208V76.6ZM524.544 146.824V155.0H515.584V153.88Q515.584 153.88 516.312 153.88Q517.04 153.88 517.04 153.88Q519.952 153.88 522.024 151.808Q524.096 149.736 524.208 146.824ZM524.544 84.776H524.208Q524.096 81.864 522.024 79.792Q519.952 77.72 517.04 77.72Q517.04 77.72 516.312 77.72Q515.584 77.72 515.584 77.72V76.6H524.544ZM540.672 146.824H541.008Q541.12 149.736 543.192 151.808Q545.264 153.88 548.176 153.88Q548.176 153.88 548.848 153.88Q549.52 153.88 549.632 153.88V155.0H540.672ZM540.672 84.776V76.6H549.632V77.72Q549.52 77.72 548.848 77.72Q548.176 77.72 548.176 77.72Q545.264 77.72 543.192 79.792Q541.12 81.864 541.008 84.776ZM603.872 74.36 640.496 154.328H620.336L597.04 95.976ZM579.792 146.824Q578.896 149.064 579.456 150.632Q580.016 152.2 581.36 153.04Q582.704 153.88 584.048 153.88H585.056V155.0H561.088V153.88Q561.088 153.88 561.592 153.88Q562.096 153.88 562.096 153.88Q564.672 153.88 567.416 152.256Q570.16 150.632 571.952 146.824ZM603.872 74.36 604.32 88.024 576.544 154.664H568.368L597.376 89.032Q597.712 88.36 598.552 86.512Q599.392 84.664 600.344 82.312Q601.296 79.96 602.08 77.776Q602.864 75.592 602.864 74.36ZM615.632 128.344V133.048H582.704V128.344ZM617.312 146.824H636.912Q638.816 150.632 641.504 152.256Q644.192 153.88 646.768 153.88Q646.768 153.88 647.216 153.88Q647.664 153.88 647.664 153.88V155.0H612.048V153.88H613.056Q615.296 153.88 616.976 152.032Q618.656 150.184 617.312 146.824ZM684.656 76.6V155.0H667.856V76.6ZM714.224 150.184 716.912 155.0H684.32V150.184ZM710.08 114.008V118.712H684.32V114.008ZM715.568 76.6V81.416H684.32V76.6ZM722.4 132.04 717.248 155.0H695.296L699.328 150.184Q704.928 150.184 709.184 148.0Q713.44 145.816 716.464 141.728Q719.488 137.64 721.28 132.04ZM710.08 118.488V129.24H708.96V128.344Q708.96 124.2 706.272 121.512Q703.584 118.824 699.44 118.712V118.488ZM710.08 103.48V114.232H699.44V114.008Q703.584 113.896 706.272 111.152Q708.96 108.408 708.96 104.264V103.48ZM715.568 81.08V94.184H714.448V92.84Q714.448 87.688 711.368 84.552Q708.288 81.416 703.024 81.304V81.08ZM715.568 74.584V77.832L701.904 76.6Q704.368 76.6 707.112 76.264Q709.856 75.928 712.208 75.48Q714.56 75.032 715.568 74.584ZM668.192 146.824V155.0H659.232V153.88Q659.232 153.88 659.96 153.88Q660.688 153.88 660.688 153.88Q663.6 153.88 665.672 151.808Q667.744 149.736 667.856 146.824ZM668.192 84.776H667.856Q667.744 81.864 665.672 79.792Q663.6 77.72 660.688 77.72Q660.688 77.72 659.96 77.72Q659.232 77.72 659.232 77.72V76.6H668.192ZM765.44 76.6V155.0H748.64V76.6ZM795.008 150.184 797.696 155.0H765.104V150.184ZM803.184 132.04 798.032 155.0H776.08L780.112 150.184Q785.712 150.184 789.968 148.0Q794.224 145.816 797.248 141.728Q800.272 137.64 802.064 132.04ZM748.976 146.824V155.0H740.016V153.88Q740.016 153.88 740.744 153.88Q741.472 153.88 741.472 153.88Q744.384 153.88 746.456 151.808Q748.528 149.736 748.64 146.824ZM748.976 84.776H748.64Q748.528 81.864 746.456 79.792Q744.384 77.72 741.472 77.72Q741.472 77.72 740.744 77.72Q740.016 77.72 740.016 77.72V76.6H748.976ZM765.104 84.776V76.6H774.064V77.72Q773.952 77.72 773.28 77.72Q772.608 77.72 772.608 77.72Q769.696 77.72 767.624 79.792Q765.552 81.864 765.44 84.776Z";

    private static Geometry? s_haloGeo, s_mainStarGeo, s_smallStarGeo, s_ruleStarGeo, s_wordmarkGeo;

    internal static IBrush BrandHaloGradient() => new LinearGradientBrush {
        StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative),
        GradientStops = {
            new GradientStop(ACCENT_LIGHT, 0),
            new GradientStop(ACCENT_DARK, 1),
        },
    };

    internal static IBrush BrandStarGradient() => new LinearGradientBrush {
        StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
        GradientStops = {
            new GradientStop(GOLD_LIGHT, 0),
            new GradientStop(GOLD, 0.5),
            new GradientStop(GOLD_DARK, 1),
        },
    };

    internal static IBrush BrandRuleGradient(byte alpha = 255) => new LinearGradientBrush {
        StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(1, 0, RelativeUnit.Relative),
        GradientStops = {
            new GradientStop(Color.FromArgb(alpha, ACCENT.R, ACCENT.G, ACCENT.B), 0),
            new GradientStop(Color.FromArgb(alpha, ORCHID.R, ORCHID.G, ORCHID.B), 0.55),
            new GradientStop(Color.FromArgb(alpha, ACCENT_GLOW.R, ACCENT_GLOW.G, ACCENT_GLOW.B), 1),
        },
    };

    internal static Control BrandEmblem(double size, Action<Control>? onOrbitalRing = null) {
        s_haloGeo ??= StreamGeometry.Parse(LOGO_HALO_ARC);
        s_mainStarGeo ??= StreamGeometry.Parse(LOGO_MAIN_STAR);
        s_smallStarGeo ??= StreamGeometry.Parse(LOGO_SMALL_STAR);

        var haloBrush = BrandHaloGradient();
        var starBrush = BrandStarGradient();
        var coreBrush = new RadialGradientBrush {
            Center = new RelativePoint(0.5, 0.5, RelativeUnit.Relative),
            GradientOrigin = new RelativePoint(0.5, 0.5, RelativeUnit.Relative),
            RadiusX = new RelativeScalar(0.5, RelativeUnit.Relative),
            RadiusY = new RelativeScalar(0.5, RelativeUnit.Relative),
            GradientStops = {
                new GradientStop(Colors.White, 0),
                new GradientStop(Color.FromRgb(255, 233, 176), 0.35),
                new GradientStop(Color.FromRgb(239, 164, 50), 1),
            },
        };

        var outerArc = new Path {
            Data = s_haloGeo, Stroke = haloBrush, StrokeThickness = 7, StrokeLineCap = PenLineCap.Round,
        };
        var innerRing = new Ellipse {
            Width = 120, Height = 120, Stroke = haloBrush, StrokeThickness = 2, Opacity = 0.65,
            StrokeDashArray = [8, 6],
        };
        Canvas.SetLeft(innerRing, 55);
        Canvas.SetTop(innerRing, 55);

        var orbitalGroup = new Canvas { Width = 230, Height = 230, Children = { outerArc, innerRing } };
        onOrbitalRing?.Invoke(orbitalGroup);

        var coreDot = new Ellipse { Width = 18, Height = 18, Fill = coreBrush };
        Canvas.SetLeft(coreDot, 106);
        Canvas.SetTop(coreDot, 106);

        var dot1 = new Ellipse { Width = 6.4, Height = 6.4, Fill = starBrush, Opacity = 0.9 };
        Canvas.SetLeft(dot1, 28.66);
        Canvas.SetTop(dot1, 159.8);
        var dot2 = new Ellipse { Width = 4.4, Height = 4.4, Fill = starBrush, Opacity = 0.7 };
        Canvas.SetLeft(dot2, 22.17);
        Canvas.SetTop(dot2, 70.54);
        var dot3 = new Ellipse { Width = 3.6, Height = 3.6, Fill = starBrush, Opacity = 0.6 };
        Canvas.SetLeft(dot3, 70.09);
        Canvas.SetTop(dot3, 205.64);

        var canvas = new Canvas {
            Width = 230, Height = 230,
            Children = {
                orbitalGroup,
                new Path { Data = s_mainStarGeo, Fill = starBrush },
                coreDot,
                new Path { Data = s_smallStarGeo, Fill = starBrush },
                dot1, dot2, dot3,
            },
        };

        return new Viewbox { Width = size, Height = size, Child = canvas };
    }

    internal static Control BrandWordmark(string title, double height = 18) {
        if (!string.Equals(title, "Ahziael", StringComparison.OrdinalIgnoreCase)) {
            return new TextBlock {
                Text = title, FontSize = height, FontWeight = FontWeight.Bold,
                Foreground = BrandRuleGradient(), VerticalAlignment = VerticalAlignment.Center,
            };
        }

        s_wordmarkGeo ??= StreamGeometry.Parse(LOGO_WORDMARK);
        var path = new Path {
            Data = s_wordmarkGeo,
            Fill = BrandRuleGradient(),
            RenderTransform = new TranslateTransform(-226.864, -74.36),
        };
        var canvas = new Canvas { Width = 576.32, Height = 80.64, Children = { path } };
        var width = height * (576.32 / 80.64);

        return new Viewbox { Width = width, Height = height, VerticalAlignment = VerticalAlignment.Center, Child = canvas };
    }

    internal static Control BrandLockup(string title, string? subtitle = null, double emblemSize = 34, double wordHeight = 16, Action<Control>? onOrbitalRing = null) {
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 3 };
        words.Children.Add(BrandWordmark(title, wordHeight));
        if (!string.IsNullOrEmpty(subtitle)) {
            words.Children.Add(new TextBlock {
                Text = subtitle, FontSize = FONT_SMALL, Foreground = MUTED_BRUSH, VerticalAlignment = VerticalAlignment.Center,
            });
        }

        return new StackPanel {
            Orientation = Orientation.Horizontal, Spacing = 10, VerticalAlignment = VerticalAlignment.Center,
            Children = { BrandEmblem(emblemSize, onOrbitalRing), words },
        };
    }

    internal static Control BrandStarRule(double starSize = 14) {
        s_ruleStarGeo ??= StreamGeometry.Parse(LOGO_RULE_STAR);
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,*"), VerticalAlignment = VerticalAlignment.Center };
        var left = new Border {
            Height = 1.5, CornerRadius = new CornerRadius(1), VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 10, 0), Opacity = 0.85,
            Background = new LinearGradientBrush {
                StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(1, 0, RelativeUnit.Relative),
                GradientStops = { new GradientStop(ACCENT, 0), new GradientStop(ORCHID, 1) },
            },
        };
        var star = new Viewbox {
            Width = starSize, Height = starSize, VerticalAlignment = VerticalAlignment.Center,
            Child = new Canvas { Width = 22, Height = 22, Children = { new Path { Data = s_ruleStarGeo, Fill = BrandStarGradient() } } },
        };
        var right = new Border {
            Height = 1.5, CornerRadius = new CornerRadius(1), VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(10, 0, 0, 0), Opacity = 0.85,
            Background = new LinearGradientBrush {
                StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(1, 0, RelativeUnit.Relative),
                GradientStops = { new GradientStop(ORCHID, 0), new GradientStop(ACCENT_GLOW, 1) },
            },
        };
        Grid.SetColumn(left, 0);
        Grid.SetColumn(star, 1);
        Grid.SetColumn(right, 2);
        grid.Children.Add(left);
        grid.Children.Add(star);
        grid.Children.Add(right);

        return grid;
    }

    // ---------------------------------------------------------------------
    // Buttons
    // ---------------------------------------------------------------------

    /// <summary>The icon each button label shows, so the same action looks the same on every tab.</summary>
    private static readonly Dictionary<string, string> s_buttonIcons = new() {
        ["Play Wizard101"] = "play", ["Play"] = "play", ["Run in my game"] = "play", ["Start server"] = "play",
        ["Stop server"] = "square", ["Stop"] = "square", ["Restart"] = "refresh", ["Refresh"] = "refresh",
        ["Update Ahziael"] = "download", ["Uninstall Ahziael"] = "bin",
        ["Save server"] = "save", ["Save changes"] = "save", ["Save shop research"] = "save",
        ["Save log to desktop"] = "download", ["Save game log to desktop"] = "download",
        ["Copy"] = "copy", ["Copy all"] = "copy", ["Copy address"] = "copy", ["Copy command"] = "copy", ["Copy ID"] = "copy",
        ["Copy .joinme"] = "copy", ["Copy X, Y, Z"] = "copy", ["Copy Rotation, Angle, Width"] = "copy", ["Duplicate"] = "copy",
        ["Copy my game files"] = "download", ["Read my copy"] = "file",
        ["Open log folder"] = "folder", ["Open settings folder"] = "folder", ["Open install folder"] = "folder",
        ["Open game log folder"] = "folder", ["Open game files folder"] = "folder", ["Open key details"] = "folder",
        ["Let friends connect"] = "globe", ["Create account"] = "plus", ["Make the custom"] = "plus", ["New custom…"] = "plus", ["New cheat"] = "plus",
        ["Add"] = "plus", ["Add a form"] = "plus", ["Use"] = "check", ["OK"] = "check", ["Cancel"] = "close",
        ["Edit"] = "pencil", ["Edit blocks"] = "puzzle", ["Close"] = "up", ["Open all"] = "down", ["Close all"] = "up",
        ["Delete"] = "bin", ["Remove"] = "bin", ["Discard"] = "undo",
        ["Put back the game's values"] = "undo", ["Put back the game's deck"] = "undo", ["Put back the game's cheats"] = "undo",
        ["New password"] = "key", ["Rename"] = "pencil", ["Show"] = "eye", ["Hide"] = "eyeoff", ["Lock"] = "lock", ["Unlock"] = "unlock",
        ["Learn on my wizard"] = "sparkle", ["What's new"] = "sparkle", ["Send to my gifts"] = "gift",
        ["Export ticked…"] = "download", ["Open a customs file…"] = "file", ["Import ticked"] = "check", ["Undo last import"] = "undo",
        ["Open backups folder"] = "folder", ["Tick all"] = "check", ["Share or import customs…"] = "link", ["Replace all of mine"] = "swap", ["Add all as new ones"] = "plus",
        ["Download my account"] = "download", ["Open an account file…"] = "file", ["Import"] = "check", ["Save as a file…"] = "download",
    };

    /// <summary>A button with its label's icon. Primary ones are filled with the accent colour.</summary>
    internal static Button MakeButton(string text, bool primary) {
        var button = new Button { Content = ButtonContent(text), Classes = { "ui" } };
        if (primary) {
            button.Classes.Add("accent");
        }

        return button;
    }

    /// <summary>A button's label with its icon in front, when the label has one.</summary>
    internal static object ButtonContent(string text) => s_buttonIcons.TryGetValue(text, out var icon)
        ? new StackPanel {
            Orientation = Orientation.Horizontal, Spacing = 7,
            Children = { TextIcon(icon, 15), new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center } },
        }
        : text;

    // ---------------------------------------------------------------------
    // Pieces every tab uses
    // ---------------------------------------------------------------------

    /// <summary>A tab's header: ceremonial serif title with unboxed brass glyph and hairline divider.</summary>
    internal static Control PageHeader(string icon, IBrush accent, string title, string line) => new StackPanel {
        Margin = new Thickness(24, 18, 24, 4), MaxWidth = TWO_COLUMN_MAX_WIDTH, Spacing = 6,
        Children = {
            new StackPanel {
                Orientation = Orientation.Horizontal, Spacing = 10, VerticalAlignment = VerticalAlignment.Center,
                Children = {
                    Icon(icon, 18, Brush(GOLD)),
                    new TextBlock { Text = title, FontFamily = SERIF, FontSize = FONT_PAGE, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center },
                },
            },
            new TextBlock { Text = line, Foreground = MUTED_BRUSH, TextWrapping = TextWrapping.Wrap, FontSize = FONT_SMALL + 1 },
            new Border {
                Height = 1, Margin = new Thickness(0, 4, 0, 0),
                Background = new LinearGradientBrush {
                    StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
                    EndPoint = new RelativePoint(1, 0, RelativeUnit.Relative),
                    GradientStops = {
                        new GradientStop(Color.FromArgb(130, GOLD.R, GOLD.G, GOLD.B), 0),
                        new GradientStop(Color.FromArgb(70, LINE_STRONG.R, LINE_STRONG.G, LINE_STRONG.B), 0.35),
                        new GradientStop(Color.FromArgb(0, LINE.R, LINE.G, LINE.B), 1),
                    },
                },
            },
        },
    };

    /// <summary>The accent fading into the glow colour, left to right: Ahziael's name, logo and banners.</summary>
    internal static IBrush Gradient(byte alpha = 255) => BrandRuleGradient(alpha);

    /// <summary>A soft light around a control, in a colour.</summary>
    internal static IEffect Glow(Color color, double blur, double opacity) => new DropShadowEffect {
        Color = color, BlurRadius = blur, OffsetX = 0, OffsetY = 2, Opacity = opacity,
    };

    /// <summary>A see-through folio panel with a crisp architectural edge.</summary>
    internal static Border GlassPanel(Control child, double radius = RADIUS) => new() {
        Background = FOLIO_BRUSH, BorderBrush = LINE_BRUSH, BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(radius), Child = child,
    };

    /// <summary>A page of the menu along the top: its icon tile and its name.</summary>
    internal static Control NavHeader(string icon, IBrush accent, string title) => new StackPanel {
        Orientation = Orientation.Horizontal, Spacing = 9,
        Children = {
            Tile(icon, accent, 24),
            new TextBlock { Text = title, VerticalAlignment = VerticalAlignment.Center },
        },
    };

    /// <summary>A tab inside a page, along the top: its icon in its colour and its name.</summary>
    internal static Control SubTabHeader(string icon, IBrush accent, string title) => new StackPanel {
        Orientation = Orientation.Horizontal, Spacing = 8,
        Children = {
            Icon(icon, 16, accent),
            new TextBlock { Text = title, VerticalAlignment = VerticalAlignment.Center },
        },
    };

    /// <summary>A tab's name in the side bar, with its icon.</summary>
    internal static Control TabHeader(string icon, IBrush accent, string title) => new StackPanel {
        Orientation = Orientation.Horizontal, Spacing = 12,
        Children = {
            Tile(icon, accent, 28),
            new TextBlock { Text = title, VerticalAlignment = VerticalAlignment.Center },
        },
    };

    /// <summary>A pill with a dot, such as the server's state in the window's header.</summary>
    internal static Border Badge(Border dot, TextBlock text) => new() {
        CornerRadius = new CornerRadius(RADIUS_PILL), Padding = new Thickness(12, 5, 14, 5), BorderThickness = new Thickness(1),
        VerticalAlignment = VerticalAlignment.Center,
        Child = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { dot, text } },
    };

    /// <summary>Colours a badge (and its text) after its dot.</summary>
    internal static void PaintBadge(Border badge, TextBlock text, IBrush? dot) {
        var color = (dot as ISolidColorBrush)?.Color ?? MUTED;
        color = Color.FromRgb(color.R, color.G, color.B);
        badge.Background = Brush(color, 38);
        badge.BorderBrush = Brush(color, 120);
        text.Foreground = Brush(Mix(color, Colors.White, 0.35));
    }

    private static Color Mix(Color a, Color b, double amount) => Color.FromRgb(
        (byte) (a.R + ((b.R - a.R) * amount)), (byte) (a.G + ((b.G - a.G) * amount)), (byte) (a.B + ((b.B - a.B) * amount)));

    /// <summary>A row of a list inside a section: an account, a server, a custom.</summary>
    internal static Border Item(Control content, bool highlighted = false) => new() {
        Background = highlighted ? Brush(ACCENT, 34) : SURFACE_HIGH_BRUSH, CornerRadius = new CornerRadius(RADIUS_SMALL),
        BorderBrush = highlighted ? Brush(ACCENT, 140) : LINE_BRUSH, BorderThickness = new Thickness(1), Padding = new Thickness(12, 8),
        Child = content,
    };

    private static T Docked<T>(T control, Dock dock) where T : Control {
        DockPanel.SetDock(control, dock);

        return control;
    }

    // ---------------------------------------------------------------------
    // Styles
    // ---------------------------------------------------------------------

    private static int s_resourcesVersion = -1;

    /// <summary>
    /// Gives a window the Manager's look. The colours of the app's controls go into the application's resources (the
    /// built-in theme reads them there); the shapes go into the window's styles.
    /// </summary>
    internal static void Apply(Window window) {
        window.Background = BACKGROUND_BRUSH;
        window.FontSize = FONT_BODY;
        // Again after a new look is picked, so the built-in controls (switches, ticks, menus) take its colours too.
        if (s_resourcesVersion != s_paletteVersion && Application.Current is { } app) {
            s_resourcesVersion = s_paletteVersion;
            foreach (var (key, value) in Resources()) {
                app.Resources[key] = value;
            }
        }

        window.Styles.AddRange(Styles());
    }

    private static IEnumerable<(string Key, object Value)> Resources() {
        // The accent the built-in theme builds on (ticks, selections, focus).
        yield return ("SystemAccentColor", ACCENT);
        yield return ("SystemAccentColorDark1", ACCENT_DARK);
        yield return ("SystemAccentColorDark2", ACCENT_DARK);
        yield return ("SystemAccentColorDark3", ACCENT_DARK);
        yield return ("SystemAccentColorLight1", ACCENT_LIGHT);
        yield return ("SystemAccentColorLight2", ACCENT_LIGHT);
        yield return ("SystemAccentColorLight3", ACCENT_LIGHT);
        yield return ("ControlCornerRadius", new CornerRadius(RADIUS_SMALL));
        yield return ("OverlayCornerRadius", new CornerRadius(RADIUS));

        // Buttons: secondary ones are a raised grey, primary ones the accent.
        yield return ("ButtonPadding", new Thickness(14, 7));
        yield return ("ButtonBackground", Brush(SURFACE_HIGH));
        yield return ("ButtonBackgroundPointerOver", Brush(SURFACE_HOVER));
        yield return ("ButtonBackgroundPressed", Brush(SURFACE));
        yield return ("ButtonBackgroundDisabled", Brush(SURFACE, 150));
        yield return ("ButtonBorderBrush", Brush(LINE_STRONG));
        yield return ("ButtonBorderBrushPointerOver", Brush(Mix(LINE_STRONG, ACCENT_LIGHT, 0.35)));
        yield return ("ButtonBorderBrushPressed", Brush(LINE_STRONG));
        yield return ("ButtonBorderBrushDisabled", Brush(LINE));
        yield return ("ButtonForeground", Brush(TEXT));
        yield return ("ButtonForegroundPointerOver", Brush(Colors.White));
        yield return ("ButtonForegroundPressed", Brush(TEXT_SOFT));
        yield return ("ButtonForegroundDisabled", Brush(MUTED, 150));
        yield return ("AccentButtonBackground", Brush(GOLD));
        yield return ("AccentButtonBackgroundPointerOver", Brush(GOLD_LIGHT));
        yield return ("AccentButtonBackgroundPressed", Brush(GOLD_DARK));
        yield return ("AccentButtonBackgroundDisabled", Brush(GOLD, 85));
        yield return ("AccentButtonBorderBrush", Brush(GOLD_LIGHT, 160));
        yield return ("AccentButtonBorderBrushPointerOver", Brush(GOLD_LIGHT));
        yield return ("AccentButtonBorderBrushPressed", Brush(GOLD_DARK));
        yield return ("AccentButtonBorderBrushDisabled", Brush(GOLD, 60));
        yield return ("AccentButtonForeground", Brush(GOLD_INK));
        yield return ("AccentButtonForegroundPointerOver", Brush(GOLD_INK));
        yield return ("AccentButtonForegroundPressed", Brush(GOLD_INK));
        yield return ("AccentButtonForegroundDisabled", Brush(GOLD_INK, 150));

        // Text boxes and drop-downs: a dark well that lights up in the accent when typed in.
        foreach (var state in new[] { "", "PointerOver" }) {
            yield return ($"TextControlBackground{state}", Brush(FIELD));
            yield return ($"ComboBoxBackground{state}", Brush(FIELD));
        }

        yield return ("TextControlBackgroundFocused", Brush(Color.FromRgb(12, 14, 19)));
        yield return ("TextControlBorderBrush", Brush(LINE_STRONG));
        yield return ("TextControlBorderBrushPointerOver", Brush(Mix(LINE_STRONG, Colors.White, 0.15)));
        yield return ("TextControlBorderBrushFocused", Brush(ACCENT));
        yield return ("TextControlForegroundFocused", Brush(TEXT));
        yield return ("TextControlPlaceholderForeground", Brush(MUTED, 190));
        yield return ("TextControlPlaceholderForegroundPointerOver", Brush(MUTED, 220));
        yield return ("TextControlPlaceholderForegroundFocused", Brush(MUTED, 160));
        yield return ("TextControlThemePadding", new Thickness(10, 6));
        yield return ("ComboBoxBackgroundPressed", Brush(FIELD));
        yield return ("ComboBoxBorderBrush", Brush(LINE_STRONG));
        yield return ("ComboBoxBorderBrushPointerOver", Brush(Mix(LINE_STRONG, Colors.White, 0.15)));
        yield return ("ComboBoxDropDownBackground", Brush(SURFACE));
        yield return ("ComboBoxDropDownBorderBrush", Brush(LINE_STRONG));

        // Switches: green when on, so on and off are told apart at a glance.
        var on = GOOD;
        var onLight = Mix(GOOD, Colors.White, 0.15);
        yield return ("ToggleSwitchFillOn", Brush(on));
        yield return ("ToggleSwitchFillOnPointerOver", Brush(onLight));
        yield return ("ToggleSwitchFillOnPressed", Brush(on));
        yield return ("ToggleSwitchStrokeOn", Brush(on));
        yield return ("ToggleSwitchStrokeOnPointerOver", Brush(onLight));
        yield return ("ToggleSwitchStrokeOnPressed", Brush(on));
        yield return ("ToggleSwitchKnobFillOn", Brush(Colors.White));
        yield return ("ToggleSwitchKnobFillOnPointerOver", Brush(Colors.White));
        yield return ("ToggleSwitchKnobFillOnPressed", Brush(Colors.White));
        yield return ("ToggleSwitchFillOff", Brush(FIELD));
        yield return ("ToggleSwitchFillOffPointerOver", Brush(SURFACE_HIGH));
        yield return ("ToggleSwitchFillOffPressed", Brush(SURFACE_HIGH));
        yield return ("ToggleSwitchStrokeOff", Brush(Mix(LINE_STRONG, Colors.White, 0.2)));
        yield return ("ToggleSwitchStrokeOffPointerOver", Brush(Mix(LINE_STRONG, Colors.White, 0.35)));
        yield return ("ToggleSwitchKnobFillOff", Brush(TEXT_SOFT));
        yield return ("ToggleSwitchKnobFillOffPointerOver", Brush(TEXT));
        yield return ("ToggleSwitchContentForeground", Brush(TEXT_SOFT));

        // Check boxes.
        yield return ("CheckBoxCheckBackgroundFillChecked", Brush(ACCENT));
        yield return ("CheckBoxCheckBackgroundFillCheckedPointerOver", Brush(ACCENT_LIGHT));
        yield return ("CheckBoxCheckBackgroundFillCheckedPressed", Brush(ACCENT_DARK));
        yield return ("CheckBoxCheckBackgroundFillUnchecked", Brush(FIELD));
        yield return ("CheckBoxCheckBackgroundStrokeUnchecked", Brush(Mix(LINE_STRONG, Colors.White, 0.2)));

        // The side bar's tabs.
        yield return ("TabItemHeaderBackgroundUnselected", Brushes.Transparent);
        yield return ("TabItemHeaderBackgroundUnselectedPointerOver", Glass(14));
        yield return ("TabItemHeaderBackgroundUnselectedPressed", Glass(14));
        yield return ("TabItemHeaderBackgroundSelected", Glass(26));
        yield return ("TabItemHeaderBackgroundSelectedPointerOver", Glass(32));
        yield return ("TabItemHeaderBackgroundSelectedPressed", Glass(26));
        yield return ("TabItemHeaderForegroundUnselected", Brush(TEXT_SOFT));
        yield return ("TabItemHeaderForegroundUnselectedPointerOver", Brush(TEXT));
        yield return ("TabItemHeaderForegroundUnselectedPressed", Brush(TEXT));
        yield return ("TabItemHeaderForegroundSelected", Brush(Colors.White));
        yield return ("TabItemHeaderForegroundSelectedPointerOver", Brush(Colors.White));
        yield return ("TabItemHeaderForegroundSelectedPressed", Brush(Colors.White));
        yield return ("TabItemHeaderSelectedPipeFill", Brush(ACCENT));

        // Folding panels (the Customs tab's areas).
        yield return ("ExpanderHeaderBackground", Brush(SURFACE));
        yield return ("ExpanderHeaderBackgroundPointerOver", Brush(SURFACE_HIGH));
        yield return ("ExpanderHeaderBackgroundPressed", Brush(SURFACE_HIGH));
        yield return ("ExpanderHeaderBorderBrush", Brush(LINE));
        yield return ("ExpanderHeaderBorderBrushPointerOver", Brush(LINE_STRONG));
        yield return ("ExpanderHeaderBorderBrushPressed", Brush(LINE_STRONG));
        yield return ("ExpanderContentBackground", Brush(Color.FromRgb(22, 26, 33)));
        yield return ("ExpanderContentBorderBrush", Brush(LINE));

        // Lists.
        yield return ("ScrollBarSize", 12.0);
    }

    private static IEnumerable<IStyle> Styles() {
        yield return new Style(x => x.OfType<Button>()) {
            Setters = {
                new Setter(TemplatedControl.FontWeightProperty, FontWeight.Medium),
                new Setter(Visual.RenderTransformOriginProperty, RelativePoint.Center),
                new Setter(Animatable.TransitionsProperty, new Transitions {
                    new BrushTransition { Property = TemplatedControl.BackgroundProperty, Duration = ManagerMotion.MICRO },
                    new BrushTransition { Property = TemplatedControl.BorderBrushProperty, Duration = ManagerMotion.FAST },
                    new TransformOperationsTransition { Property = Visual.RenderTransformProperty, Duration = ManagerMotion.MICRO, Easing = ManagerMotion.EASE_OUT },
                }),
            },
        };

        yield return new Style(x => x.OfType<Button>().Class("ui").Class(":pressed")) {
            Setters = { new Setter(Visual.RenderTransformProperty, TransformOperations.Parse("scale(0.985)")) },
        };

        yield return new Style(x => x.OfType<Button>().Class("accent")) {
            Setters = { new Setter(TemplatedControl.FontWeightProperty, FontWeight.SemiBold) },
        };

        yield return new Style(x => x.OfType<Button>().Class(":focus-visible")) {
            Setters = {
                new Setter(TemplatedControl.BorderBrushProperty, Brush(GOLD)),
                new Setter(TemplatedControl.BorderThicknessProperty, new Thickness(2)),
            },
        };

        yield return new Style(x => x.OfType<Button>().Class("section-header")) {
            Setters = {
                new Setter(TemplatedControl.BackgroundProperty, Brushes.Transparent),
                new Setter(TemplatedControl.BorderBrushProperty, Brushes.Transparent),
                new Setter(TemplatedControl.BorderThicknessProperty, new Thickness(0)),
                new Setter(TemplatedControl.CornerRadiusProperty, new CornerRadius(RADIUS, RADIUS, 0, 0)),
                new Setter(Layoutable.HorizontalAlignmentProperty, HorizontalAlignment.Stretch),
                new Setter(ContentControl.HorizontalContentAlignmentProperty, HorizontalAlignment.Stretch),
                new Setter(TemplatedControl.PaddingProperty, new Thickness(14, 11)),
            },
        };
        yield return new Style(x => x.OfType<Button>().Class("section-header").Class(":pointerover").Template().OfType<ContentPresenter>().Name("PART_ContentPresenter")) {
            Setters = { new Setter(ContentPresenter.BackgroundProperty, Brush(SURFACE_HIGH, 170)) },
        };
        yield return new Style(x => x.OfType<Button>().Class("section-header").Class(":pressed").Template().OfType<ContentPresenter>().Name("PART_ContentPresenter")) {
            Setters = { new Setter(ContentPresenter.BackgroundProperty, Brush(SURFACE_HOVER, 190)) },
        };
        yield return new Style(x => x.OfType<Button>().Class("section-header").Class(":focus-visible")) {
            Setters = {
                new Setter(TemplatedControl.BorderBrushProperty, Brush(GOLD)),
                new Setter(TemplatedControl.BorderThicknessProperty, new Thickness(2)),
            },
        };

        yield return new Style(x => x.OfType<Button>().Class("chrome-chip")) {
            Setters = {
                new Setter(TemplatedControl.BackgroundProperty, Brush(ACCENT, 26)),
                new Setter(TemplatedControl.BorderBrushProperty, Brush(ACCENT_LIGHT, 90)),
                new Setter(TemplatedControl.BorderThicknessProperty, new Thickness(1)),
                new Setter(TemplatedControl.CornerRadiusProperty, new CornerRadius(RADIUS_PILL)),
                new Setter(TemplatedControl.PaddingProperty, new Thickness(4, 3, 10, 3)),
            },
        };
        yield return new Style(x => x.OfType<Button>().Class("chrome-chip").Class(":pointerover").Template().OfType<ContentPresenter>().Name("PART_ContentPresenter")) {
            Setters = {
                new Setter(ContentPresenter.BackgroundProperty, Brush(ACCENT, 55)),
                new Setter(ContentPresenter.BorderBrushProperty, Brush(ACCENT_LIGHT, 160)),
            },
        };

        yield return new Style(x => x.OfType<Button>().Class("spine-btn")) {
            Setters = {
                new Setter(TemplatedControl.BackgroundProperty, Brushes.Transparent),
                new Setter(TemplatedControl.BorderBrushProperty, Brushes.Transparent),
                new Setter(TemplatedControl.BorderThicknessProperty, new Thickness(1)),
                new Setter(TemplatedControl.CornerRadiusProperty, new CornerRadius(RADIUS_SMALL)),
                new Setter(TemplatedControl.PaddingProperty, new Thickness(0)),
                new Setter(Layoutable.HorizontalAlignmentProperty, HorizontalAlignment.Stretch),
                new Setter(Layoutable.HeightProperty, 40.0),
                new Setter(ContentControl.HorizontalContentAlignmentProperty, HorizontalAlignment.Center),
                new Setter(ContentControl.VerticalContentAlignmentProperty, VerticalAlignment.Center),
            },
        };
        yield return new Style(x => x.OfType<Button>().Class("spine-btn").Class(":pointerover").Template().OfType<ContentPresenter>().Name("PART_ContentPresenter")) {
            Setters = {
                new Setter(ContentPresenter.BackgroundProperty, Brush(SURFACE_HIGH, 190)),
                new Setter(ContentPresenter.BorderBrushProperty, Brush(LINE_STRONG, 150)),
            },
        };
        yield return new Style(x => x.OfType<Button>().Class("spine-btn").Class("spine-active")) {
            Setters = {
                new Setter(TemplatedControl.BackgroundProperty, Brush(GOLD, 30)),
                new Setter(TemplatedControl.BorderBrushProperty, Brush(GOLD, 115)),
            },
        };

        yield return new Style(x => x.OfType<Button>().Class("chapter-btn")) {
            Setters = {
                new Setter(TemplatedControl.BackgroundProperty, Brushes.Transparent),
                new Setter(TemplatedControl.BorderBrushProperty, Brushes.Transparent),
                new Setter(TemplatedControl.BorderThicknessProperty, new Thickness(1)),
                new Setter(TemplatedControl.CornerRadiusProperty, new CornerRadius(RADIUS_SMALL)),
                new Setter(Layoutable.HorizontalAlignmentProperty, HorizontalAlignment.Stretch),
                new Setter(ContentControl.HorizontalContentAlignmentProperty, HorizontalAlignment.Stretch),
                new Setter(Layoutable.MinHeightProperty, 32.0),
                new Setter(TemplatedControl.PaddingProperty, new Thickness(8, 5)),
            },
        };
        yield return new Style(x => x.OfType<Button>().Class("chapter-btn").Class(":pointerover").Template().OfType<ContentPresenter>().Name("PART_ContentPresenter")) {
            Setters = {
                new Setter(ContentPresenter.BackgroundProperty, Brush(SURFACE_HIGH, 175)),
            },
        };
        yield return new Style(x => x.OfType<Button>().Class("chapter-btn").Class("chapter-active")) {
            Setters = {
                new Setter(TemplatedControl.BackgroundProperty, Brush(GOLD, 26)),
                new Setter(TemplatedControl.BorderBrushProperty, Brush(GOLD, 105)),
                new Setter(TemplatedControl.FontWeightProperty, FontWeight.SemiBold),
            },
        };

        yield return new Style(x => x.OfType<TextBox>().Class(":focus-visible")) {
            Setters = {
                new Setter(TemplatedControl.BorderBrushProperty, Brush(GOLD)),
                new Setter(TemplatedControl.BorderThicknessProperty, new Thickness(1.5)),
            },
        };
        yield return new Style(x => x.OfType<ComboBox>().Class(":focus-visible")) {
            Setters = {
                new Setter(TemplatedControl.BorderBrushProperty, Brush(GOLD)),
                new Setter(TemplatedControl.BorderThicknessProperty, new Thickness(1.5)),
            },
        };
        yield return new Style(x => x.OfType<CheckBox>().Class(":focus-visible")) {
            Setters = { new Setter(TemplatedControl.BorderBrushProperty, Brush(GOLD)) },
        };
        yield return new Style(x => x.OfType<ToggleSwitch>().Class(":focus-visible")) {
            Setters = { new Setter(TemplatedControl.BorderBrushProperty, Brush(GOLD)) },
        };

        // Danger: a red-tinted button for what cannot be undone.
        var bad = BAD;
        yield return new Style(x => x.OfType<Button>().Class("danger")) {
            Setters = {
                new Setter(TemplatedControl.BackgroundProperty, Brush(bad, 36)),
                new Setter(TemplatedControl.BorderBrushProperty, Brush(bad, 130)),
                new Setter(TemplatedControl.ForegroundProperty, Brush(BAD_TEXT)),
            },
        };
        foreach (var (state, alpha) in new[] { (":pointerover", (byte) 80), (":pressed", (byte) 110) }) {
            yield return new Style(x => x.OfType<Button>().Class("danger").Class(state).Template().OfType<ContentPresenter>().Name("PART_ContentPresenter")) {
                Setters = {
                    new Setter(ContentPresenter.BackgroundProperty, Brush(bad, alpha)),
                    new Setter(ContentPresenter.BorderBrushProperty, Brush(bad)),
                    new Setter(ContentPresenter.ForegroundProperty, Brush(Colors.White)),
                },
            };
        }

        // The menu's pages along the top (mockup L): pills with the icon tile in front, the chosen one lit in the accent.
        yield return new Style(x => x.OfType<TabItem>().Class("nav")) {
            Setters = {
                new Setter(Layoutable.MarginProperty, new Thickness(0, 0, 6, 0)),
                new Setter(TemplatedControl.PaddingProperty, new Thickness(10, 0, 14, 0)),
                new Setter(Layoutable.MinHeightProperty, 40.0),
                new Setter(TemplatedControl.CornerRadiusProperty, new CornerRadius(RADIUS_PILL)),
                new Setter(TemplatedControl.FontSizeProperty, 14.0),
                new Setter(TemplatedControl.FontWeightProperty, FontWeight.SemiBold),
                new Setter(TemplatedControl.BorderThicknessProperty, new Thickness(1)),
                new Setter(TemplatedControl.BorderBrushProperty, Brushes.Transparent),
            },
        };
        yield return new Style(x => x.OfType<TabItem>().Class("nav").Template().OfType<Border>().Name("PART_SelectedPipe")) {
            Setters = { new Setter(Visual.IsVisibleProperty, false) },
        };
        yield return new Style(x => x.OfType<TabItem>().Class("nav").Class(":selected").Template().OfType<Border>().Name("PART_LayoutRoot")) {
            Setters = {
                new Setter(Border.BackgroundProperty, Brush(ACCENT, 70)),
                new Setter(Border.BorderBrushProperty, Brush(ACCENT_LIGHT, 190)),
            },
        };
        // The pages and their tabs are picked in the side bar, so the TabControls' own strips are hidden; the
        // TabControls still hold and switch the tabs.
        yield return new Style(x => x.OfType<TabControl>().Class("topnav").Template().OfType<ItemsPresenter>().Name("PART_ItemsPresenter")) {
            Setters = { new Setter(Visual.IsVisibleProperty, false) },
        };

        // The tabs inside a page: pills along the top, the chosen one lit in the accent.
        yield return new Style(x => x.OfType<TabItem>().Class("sub")) {
            Setters = {
                new Setter(Layoutable.MarginProperty, new Thickness(0, 0, 6, 6)),
                new Setter(TemplatedControl.PaddingProperty, new Thickness(14, 0)),
                new Setter(Layoutable.MinHeightProperty, 36.0),
                new Setter(TemplatedControl.CornerRadiusProperty, new CornerRadius(RADIUS_PILL)),
                new Setter(TemplatedControl.FontSizeProperty, 14.0),
                new Setter(TemplatedControl.FontWeightProperty, FontWeight.SemiBold),
                new Setter(TemplatedControl.BorderThicknessProperty, new Thickness(1)),
                new Setter(TemplatedControl.BorderBrushProperty, Brush(LINE)),
            },
        };
        yield return new Style(x => x.OfType<TabItem>().Class("sub").Template().OfType<Border>().Name("PART_SelectedPipe")) {
            Setters = { new Setter(Visual.IsVisibleProperty, false) },
        };
        yield return new Style(x => x.OfType<TabItem>().Class("sub").Class(":selected").Template().OfType<Border>().Name("PART_LayoutRoot")) {
            Setters = {
                new Setter(Border.BackgroundProperty, Brush(ACCENT, 60)),
                new Setter(Border.BorderBrushProperty, Brush(ACCENT_LIGHT, 170)),
            },
        };
        yield return new Style(x => x.OfType<TabControl>().Class("subnav").Template().OfType<ItemsPresenter>().Name("PART_ItemsPresenter")) {
            Setters = { new Setter(Visual.IsVisibleProperty, false) },
        };

        // The Database lists' rows: less padding around each row, so a third more rows show at once.
        yield return new Style(x => x.OfType<ListBox>().Class("compact").Descendant().OfType<ListBoxItem>()) {
            Setters = {
                new Setter(TemplatedControl.PaddingProperty, new Thickness(8, 4)),
                new Setter(Layoutable.MinHeightProperty, 0.0),
            },
        };

        // The clear button inside search boxes.
        yield return new Style(x => x.OfType<Button>().Class("clear")) {
            Setters = {
                new Setter(TemplatedControl.BackgroundProperty, Brushes.Transparent),
                new Setter(TemplatedControl.BorderThicknessProperty, new Thickness(0)),
                new Setter(TemplatedControl.PaddingProperty, new Thickness(6)),
                new Setter(Layoutable.MarginProperty, new Thickness(0, 0, 4, 0)),
                new Setter(Layoutable.VerticalAlignmentProperty, VerticalAlignment.Center),
            },
        };

        // Buttons, boxes and drop-downs share one height, so a row of them lines up exactly. (The blocks' own small
        // boxes and chips set their sizes themselves and keep them.)
        yield return new Style(x => x.OfType<Button>().Class("ui")) {
            Setters = {
                new Setter(Layoutable.MinHeightProperty, CONTROL_HEIGHT),
                new Setter(ContentControl.VerticalContentAlignmentProperty, VerticalAlignment.Center),
            },
        };
        yield return new Style(x => x.OfType<TextBox>()) {
            Setters = {
                new Setter(TemplatedControl.CornerRadiusProperty, new CornerRadius(RADIUS_SMALL)),
                new Setter(Layoutable.MinHeightProperty, CONTROL_HEIGHT),
            },
        };
        yield return new Style(x => x.OfType<ComboBox>()) {
            Setters = { new Setter(Layoutable.MinHeightProperty, CONTROL_HEIGHT) },
        };
        yield return new Style(x => x.OfType<AutoCompleteBox>()) {
            Setters = { new Setter(Layoutable.MinHeightProperty, CONTROL_HEIGHT) },
        };
        yield return new Style(x => x.OfType<ToggleSwitch>()) {
            Setters = { new Setter(TemplatedControl.FontWeightProperty, FontWeight.Medium) },
        };
    }

}
