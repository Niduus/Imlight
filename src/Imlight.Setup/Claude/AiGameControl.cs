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

#if !HELLHOUND
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;

namespace Imlight.Setup;

/// <summary>
/// The AI's hands on a game window: a click at a spot, a key press, a key held for a while (to walk), and typing. It works
/// the way a person does, through Windows' own mouse and keyboard input to the window in front, so it never touches the
/// game's memory or files. Every action first passes <see cref="AiOwnServer"/>; the caller has done that and holds the
/// result. The mouse goes back where it was after a click.
/// </summary>
internal static class AiGameControl {

    /// <summary>Most time a key may be held in one go.</summary>
    internal const int MOST_HOLD_MS = 5000;

    /// <summary>Most letters typed in one go.</summary>
    internal const int MOST_TYPED = 400;

    /// <summary>Keys by the names the AI uses (as on the keyboard), with their Windows key codes.</summary>
    private static readonly Dictionary<string, ushort> s_keys = new(StringComparer.OrdinalIgnoreCase) {
        ["enter"] = 0x0D, ["return"] = 0x0D, ["escape"] = 0x1B, ["esc"] = 0x1B, ["tab"] = 0x09, ["space"] = 0x20, ["backspace"] = 0x08,
        ["delete"] = 0x2E, ["up"] = 0x26, ["down"] = 0x28, ["left"] = 0x25, ["right"] = 0x27, ["home"] = 0x24, ["end"] = 0x23,
        ["pageup"] = 0x21, ["pagedown"] = 0x22, ["shift"] = 0x10, ["ctrl"] = 0x11, ["control"] = 0x11, ["alt"] = 0x12,
        ["f1"] = 0x70, ["f2"] = 0x71, ["f3"] = 0x72, ["f4"] = 0x73, ["f5"] = 0x74, ["f6"] = 0x75, ["f7"] = 0x76, ["f8"] = 0x77,
        ["f9"] = 0x78, ["f10"] = 0x79, ["f11"] = 0x7A, ["f12"] = 0x7B,
    };

    /// <summary>Alt+F4 and the Windows key are never pressed: they could close the game or leave it.</summary>
    internal static bool Refused(string keys) {
        var k = keys.Replace(" ", "").ToLowerInvariant();
        return k.Contains("win") || (k.Contains("alt") && k.Contains("f4")) || (k.Contains("ctrl") && k.Contains("alt") && k.Contains("delete"));
    }

    /// <summary>The key codes for "w", "ctrl+a", "enter" and the like; null when one isn't known.</summary>
    internal static List<ushort>? Parse(string keys) {
        var codes = new List<ushort>();
        foreach (var part in keys.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)) {
            if (s_keys.TryGetValue(part, out var code)) {
                codes.Add(code);
            }
            else if (part.Length == 1 && char.IsAsciiLetterOrDigit(part[0])) {
                codes.Add(char.ToUpperInvariant(part[0]));
            }
            else {
                return null;
            }
        }

        return codes.Count == 0 ? null : codes;
    }

    /// <summary>Clicks inside the game window, at a spot in its inside's pixels (as a picture of it has them).</summary>
    internal static void Click(IntPtr game, int x, int y, string button, bool twice) {
        Front(game);
        var point = new Native.POINT { X = x, Y = y };
        Native.ClientToScreen(game, ref point);
        Native.GetCursorPos(out var before);
        Native.SetCursorPos(point.X, point.Y);
        Thread.Sleep(40);
        var (down, up) = button.ToLowerInvariant() switch {
            "right" => (Native.MOUSEEVENTF_RIGHTDOWN, Native.MOUSEEVENTF_RIGHTUP),
            "middle" => (Native.MOUSEEVENTF_MIDDLEDOWN, Native.MOUSEEVENTF_MIDDLEUP),
            _ => (Native.MOUSEEVENTF_LEFTDOWN, Native.MOUSEEVENTF_LEFTUP),
        };
        for (var i = 0; i < (twice ? 2 : 1); i++) {
            Mouse(down);
            Thread.Sleep(30);
            Mouse(up);
            Thread.Sleep(twice ? 60 : 30);
        }

        Thread.Sleep(40);
        Native.SetCursorPos(before.X, before.Y);
    }

    /// <summary>Presses keys together (such as "ctrl+a"), holding them <paramref name="holdMs"/> before letting go.</summary>
    internal static void Press(IntPtr game, List<ushort> codes, int holdMs) {
        Front(game);
        foreach (var code in codes) {
            Key(code, up: false);
            Thread.Sleep(15);
        }

        Thread.Sleep(Math.Clamp(holdMs, 30, MOST_HOLD_MS));
        for (var i = codes.Count - 1; i >= 0; i--) {
            Key(codes[i], up: true);
            Thread.Sleep(15);
        }
    }

    /// <summary>Types the words as letters (for the chat box once it is open).</summary>
    internal static void Type(IntPtr game, string text) {
        Front(game);
        foreach (var c in text.Length > MOST_TYPED ? text[..MOST_TYPED] : text) {
            if (c is '\r' or '\n') {
                continue;
            }

            var inputs = new[] {
                Native.Unicode(c, up: false),
                Native.Unicode(c, up: true),
            };
            Native.SendInput((uint) inputs.Length, inputs, Marshal.SizeOf<Native.INPUT>());
            Thread.Sleep(12);
        }
    }

    private static void Front(IntPtr game) {
        if (Native.IsIconic(game)) {
            Native.ShowWindow(game, Native.SW_RESTORE);
        }

        if (Native.GetForegroundWindow() != game) {
            Native.SetForegroundWindow(game);
            Thread.Sleep(120);
        }

        if (Native.GetForegroundWindow() != game) {
            throw new PanelException("The game window couldn't be brought to the front, so nothing was pressed. Click on the game once, then try again.");
        }
    }

    private static void Mouse(uint flags) {
        var inputs = new[] { new Native.INPUT { Type = Native.INPUT_MOUSE, U = new Native.InputUnion { Mouse = new Native.MOUSEINPUT { Flags = flags } } } };
        Native.SendInput(1, inputs, Marshal.SizeOf<Native.INPUT>());
    }

    private static void Key(ushort code, bool up) {
        var scan = (ushort) Native.MapVirtualKeyW(code, 0);
        var flags = Native.KEYEVENTF_SCANCODE | (up ? Native.KEYEVENTF_KEYUP : 0);
        if (code is >= 0x21 and <= 0x2E) {
            flags |= Native.KEYEVENTF_EXTENDEDKEY;
        }

        var inputs = new[] {
            new Native.INPUT { Type = Native.INPUT_KEYBOARD, U = new Native.InputUnion { Keyboard = new Native.KEYBDINPUT { Vk = code, Scan = scan, Flags = flags } } },
        };
        Native.SendInput(1, inputs, Marshal.SizeOf<Native.INPUT>());
    }

    private static class Native {
        internal const uint INPUT_MOUSE = 0;
        internal const uint INPUT_KEYBOARD = 1;
        internal const uint MOUSEEVENTF_LEFTDOWN = 0x0002;
        internal const uint MOUSEEVENTF_LEFTUP = 0x0004;
        internal const uint MOUSEEVENTF_RIGHTDOWN = 0x0008;
        internal const uint MOUSEEVENTF_RIGHTUP = 0x0010;
        internal const uint MOUSEEVENTF_MIDDLEDOWN = 0x0020;
        internal const uint MOUSEEVENTF_MIDDLEUP = 0x0040;
        internal const uint KEYEVENTF_EXTENDEDKEY = 0x0001;
        internal const uint KEYEVENTF_KEYUP = 0x0002;
        internal const uint KEYEVENTF_UNICODE = 0x0004;
        internal const uint KEYEVENTF_SCANCODE = 0x0008;
        internal const int SW_RESTORE = 9;

        [StructLayout(LayoutKind.Sequential)]
        internal struct POINT {
            public int X;
            public int Y;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct MOUSEINPUT {
            public int Dx;
            public int Dy;
            public uint MouseData;
            public uint Flags;
            public uint Time;
            public IntPtr ExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct KEYBDINPUT {
            public ushort Vk;
            public ushort Scan;
            public uint Flags;
            public uint Time;
            public IntPtr ExtraInfo;
        }

        [StructLayout(LayoutKind.Explicit)]
        internal struct InputUnion {
            [FieldOffset(0)] public MOUSEINPUT Mouse;
            [FieldOffset(0)] public KEYBDINPUT Keyboard;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct INPUT {
            public uint Type;
            public InputUnion U;
        }

        internal static INPUT Unicode(char c, bool up) => new() {
            Type = INPUT_KEYBOARD,
            U = new InputUnion { Keyboard = new KEYBDINPUT { Scan = c, Flags = KEYEVENTF_UNICODE | (up ? KEYEVENTF_KEYUP : 0) } },
        };

        [DllImport("user32.dll", SetLastError = true)]
        internal static extern uint SendInput(uint count, INPUT[] inputs, int size);

        [DllImport("user32.dll")]
        internal static extern bool SetCursorPos(int x, int y);

        [DllImport("user32.dll")]
        internal static extern bool GetCursorPos(out POINT point);

        [DllImport("user32.dll")]
        internal static extern bool ClientToScreen(IntPtr hwnd, ref POINT point);

        [DllImport("user32.dll")]
        internal static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        internal static extern bool SetForegroundWindow(IntPtr hwnd);

        [DllImport("user32.dll")]
        internal static extern bool IsIconic(IntPtr hwnd);

        [DllImport("user32.dll")]
        internal static extern bool ShowWindow(IntPtr hwnd, int command);

        [DllImport("user32.dll")]
        internal static extern uint MapVirtualKeyW(uint code, uint mapType);
    }
}
#endif
