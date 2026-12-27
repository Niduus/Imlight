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
using System.Text;
using Avalonia.Media;

namespace Imlight.Setup;

/// <summary>Which colour set the window uses (Settings > Ahziael > Look).</summary>
internal enum ThemeKind {
    /// <summary>The Astral Observatory look: midnight slate, brass and jade. The default.</summary>
    Observatory,
    /// <summary>The purple and blue colours Ahziael had before the Observatory look.</summary>
    Classic,
    /// <summary>The person's own colours.</summary>
    Custom,
}

/// <summary>
/// One full set of the window's colours. ManagerTheme reads every colour from the set in use, so swapping the set and
/// opening the window again (ManagerWindow.Themes.cs) recolours every page, pop-up and the background.
/// </summary>
internal sealed record ThemePalette(
    Color Background, Color Sidebar, Color Drawer,
    Color Surface, Color SurfaceHigh, Color SurfaceHover, Color Field,
    Color Line, Color LineStrong,
    Color Text, Color TextSoft, Color Muted,
    Color Accent, Color AccentLight, Color AccentDark, Color AccentGlow, Color Orchid,
    Color Gold, Color GoldLight, Color GoldDark, Color GoldInk,
    Color Jade, Color JadeLight, Color JadeDark,
    Color Good, Color Warn, Color Bad, Color BadText,
    Color CodeText, Color LogBack, Color LogText) {

    /// <summary>J3's Astral Observatory colours (PR #1843), exactly as they were drawn.</summary>
    internal static readonly ThemePalette Observatory = new(
        Background: Color.FromRgb(10, 14, 20), Sidebar: Color.FromRgb(15, 20, 29), Drawer: Color.FromRgb(17, 23, 34),
        Surface: Color.FromRgb(20, 27, 39), SurfaceHigh: Color.FromRgb(27, 36, 52), SurfaceHover: Color.FromRgb(35, 46, 66),
        Field: Color.FromRgb(8, 11, 16),
        Line: Color.FromRgb(37, 48, 68), LineStrong: Color.FromRgb(54, 70, 99),
        Text: Color.FromRgb(242, 239, 230), TextSoft: Color.FromRgb(184, 192, 206), Muted: Color.FromRgb(131, 143, 164),
        Accent: Color.FromRgb(158, 123, 255), AccentLight: Color.FromRgb(185, 158, 255), AccentDark: Color.FromRgb(104, 71, 224),
        AccentGlow: Color.FromRgb(229, 181, 92), Orchid: Color.FromRgb(181, 128, 242),
        Gold: Color.FromRgb(229, 181, 92), GoldLight: Color.FromRgb(247, 215, 140), GoldDark: Color.FromRgb(168, 124, 50),
        GoldInk: Color.FromRgb(20, 16, 8),
        Jade: Color.FromRgb(76, 201, 176), JadeLight: Color.FromRgb(126, 224, 204), JadeDark: Color.FromRgb(43, 138, 120),
        Good: Color.FromRgb(76, 201, 176), Warn: Color.FromRgb(226, 162, 66), Bad: Color.FromRgb(223, 94, 94),
        BadText: Color.FromRgb(255, 176, 176),
        CodeText: Color.FromRgb(138, 204, 255), LogBack: Color.FromRgb(8, 11, 16), LogText: Color.FromRgb(220, 226, 236));

    /// <summary>
    /// The classic purple: the colours of v0.10.997 and before. The Observatory look's brass highlights become lavender
    /// and its jade becomes the old sky blue, so the new layout keeps the old feel.
    /// </summary>
    internal static readonly ThemePalette Classic = new(
        Background: Color.FromRgb(16, 18, 27), Sidebar: Color.FromRgb(11, 13, 20), Drawer: Color.FromRgb(19, 21, 31),
        Surface: Color.FromRgb(24, 27, 39), SurfaceHigh: Color.FromRgb(33, 37, 53), SurfaceHover: Color.FromRgb(43, 48, 67),
        Field: Color.FromRgb(13, 15, 23),
        Line: Color.FromRgb(39, 44, 62), LineStrong: Color.FromRgb(57, 63, 87),
        Text: Color.FromRgb(234, 236, 245), TextSoft: Color.FromRgb(180, 186, 205), Muted: Color.FromRgb(140, 148, 172),
        Accent: Color.FromRgb(118, 100, 245), AccentLight: Color.FromRgb(144, 128, 250), AccentDark: Color.FromRgb(94, 76, 212),
        AccentGlow: Color.FromRgb(70, 170, 245), Orchid: Color.FromRgb(196, 120, 255),
        Gold: Color.FromRgb(144, 128, 250), GoldLight: Color.FromRgb(190, 180, 255), GoldDark: Color.FromRgb(94, 76, 212),
        GoldInk: Color.FromRgb(250, 250, 255),
        Jade: Color.FromRgb(70, 170, 245), JadeLight: Color.FromRgb(130, 200, 250), JadeDark: Color.FromRgb(40, 110, 180),
        Good: Color.FromRgb(46, 170, 98), Warn: Color.FromRgb(221, 156, 44), Bad: Color.FromRgb(224, 80, 68),
        BadText: Color.FromRgb(255, 150, 140),
        CodeText: Color.FromRgb(120, 205, 255), LogBack: Color.FromRgb(13, 16, 21), LogText: Color.FromRgb(216, 222, 233));

    /// <summary>
    /// A whole set made from the five colours a person picks; every other shade is worked out from them, so any five
    /// colours give a window where text stays readable.
    /// </summary>
    internal static ThemePalette FromCustom(CustomColors c) {
        var bg = c.Background;
        var panel = c.Panels;
        var text = c.Text;
        var dark = Luminance(bg) < 0.5;
        var inkOnHighlight = Luminance(c.Highlight) > 0.55 ? Shade(c.Highlight, -0.88) : Color.FromRgb(250, 250, 255);

        return Observatory with {
            Background = bg,
            Sidebar = Shade(bg, dark ? 0.05 : -0.05),
            Drawer = Mix(bg, panel, 0.5),
            Surface = panel,
            SurfaceHigh = Shade(panel, dark ? 0.08 : -0.06),
            SurfaceHover = Shade(panel, dark ? 0.16 : -0.12),
            Field = Shade(bg, dark ? -0.35 : 0.35),
            Line = Mix(panel, text, 0.12),
            LineStrong = Mix(panel, text, 0.24),
            Text = text,
            TextSoft = Mix(text, bg, 0.24),
            Muted = Mix(text, bg, 0.45),
            Accent = c.Main,
            AccentLight = Shade(c.Main, 0.25),
            AccentDark = Shade(c.Main, -0.25),
            AccentGlow = c.Highlight,
            Orchid = Mix(c.Main, Colors.White, 0.15),
            Gold = c.Highlight,
            GoldLight = Shade(c.Highlight, 0.3),
            GoldDark = Shade(c.Highlight, -0.3),
            GoldInk = inkOnHighlight,
            Jade = c.Second,
            JadeLight = Shade(c.Second, 0.3),
            JadeDark = Shade(c.Second, -0.3),
            Good = c.Second,
            LogBack = Shade(bg, dark ? -0.35 : 0.35),
            LogText = Mix(text, bg, 0.08),
        };
    }

    /// <summary>The five colours of a set, as the custom colour boxes start them.</summary>
    internal CustomColors AsCustom() => new(Background, Surface, Accent, Gold, Jade, Text);

    internal static double Luminance(Color c) => (0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B) / 255.0;

    internal static Color Mix(Color a, Color b, double t) => Color.FromRgb(
        (byte)Math.Round(a.R + (b.R - a.R) * t),
        (byte)Math.Round(a.G + (b.G - a.G) * t),
        (byte)Math.Round(a.B + (b.B - a.B) * t));

    /// <summary>Lighter (towards white) for an amount above 0, darker (towards black) below 0.</summary>
    internal static Color Shade(Color c, double amount) => amount >= 0 ? Mix(c, Colors.White, amount) : Mix(c, Colors.Black, -amount);
}

/// <summary>The colours a person picks for their own look.</summary>
internal sealed record CustomColors(Color Background, Color Panels, Color Main, Color Highlight, Color Second, Color Text);

/// <summary>
/// The look a person picked, kept in theme.txt in the install folder: a few plain "name = value" lines, like the
/// other files Ahziael keeps there, and read before the window is built.
/// </summary>
internal static class ThemeChoice {

    internal const string FILE = "theme.txt";

    internal static ThemeKind Kind { get; private set; } = ThemeKind.Observatory;

    internal static CustomColors Custom { get; private set; } = ThemePalette.Observatory.AsCustom();

    internal static ThemePalette Palette => Kind switch {
        ThemeKind.Classic => ThemePalette.Classic,
        ThemeKind.Custom => ThemePalette.FromCustom(Custom),
        _ => ThemePalette.Observatory,
    };

    internal static string Label(ThemeKind kind) => kind switch {
        ThemeKind.Classic => "Classic purple",
        ThemeKind.Custom => "My own colors",
        _ => "Astral Observatory",
    };

    /// <summary>Reads theme.txt; a missing or damaged file means the Observatory look.</summary>
    internal static void Load(string installFolder) {
        Kind = ThemeKind.Observatory;
        Custom = ThemePalette.Observatory.AsCustom();
        try {
            var path = Path.Combine(installFolder, FILE);
            if (!File.Exists(path)) {
                ManagerTheme.Use(Palette);
                return;
            }

            var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var line in File.ReadAllLines(path)) {
                var eq = line.IndexOf('=');
                if (eq > 0 && !line.TrimStart().StartsWith('#')) {
                    values[line[..eq].Trim()] = line[(eq + 1)..].Trim();
                }
            }

            if (values.TryGetValue("look", out var look) && Enum.TryParse<ThemeKind>(look, true, out var kind)) {
                Kind = kind;
            }

            var d = Custom;
            Custom = new CustomColors(
                Read(values, "background", d.Background), Read(values, "panels", d.Panels), Read(values, "main", d.Main),
                Read(values, "highlight", d.Highlight), Read(values, "second", d.Second), Read(values, "text", d.Text));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            Kind = ThemeKind.Observatory;
        }

        ManagerTheme.Use(Palette);
    }

    /// <summary>Saves a look and puts it in use; the window shows it once it is opened again.</summary>
    internal static void Save(string installFolder, ThemeKind kind, CustomColors? custom = null) {
        Kind = kind;
        if (custom is not null) {
            Custom = custom;
        }

        var text = new StringBuilder()
            .AppendLine("# Ahziael's look (Settings > Ahziael > Look). Delete this file to go back to the Astral Observatory look.")
            .AppendLine($"look = {Kind}")
            .AppendLine($"background = {Hex(Custom.Background)}")
            .AppendLine($"panels = {Hex(Custom.Panels)}")
            .AppendLine($"main = {Hex(Custom.Main)}")
            .AppendLine($"highlight = {Hex(Custom.Highlight)}")
            .AppendLine($"second = {Hex(Custom.Second)}")
            .AppendLine($"text = {Hex(Custom.Text)}");
        try {
            File.WriteAllText(Path.Combine(installFolder, FILE), text.ToString());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
        }

        ManagerTheme.Use(Palette);
    }

    internal static string Hex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";

    /// <summary>"#RRGGBB" or "RRGGBB" (any case) as a colour, or null when it isn't one.</summary>
    internal static Color? ParseHex(string? text) {
        var s = text?.Trim().TrimStart('#') ?? "";
        if (s.Length != 6 || !uint.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var v)) {
            return null;
        }

        return Color.FromRgb((byte)(v >> 16), (byte)(v >> 8), (byte)v);
    }

    private static Color Read(Dictionary<string, string> values, string key, Color fallback)
        => values.TryGetValue(key, out var text) && ParseHex(text) is { } c ? c : fallback;
}
