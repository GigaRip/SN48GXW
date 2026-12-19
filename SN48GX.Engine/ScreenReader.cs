// -----------------------------------------------------------------------------
// Copyright © 2026 GigaRip LLC.
//
// Licensed under the MIT License or the Apache License, Version 2.0, at your
// option. See LICENSE-MIT and LICENSE-APACHE in the repository root.
//
// SPDX-License-Identifier: MIT OR Apache-2.0
// -----------------------------------------------------------------------------

namespace SN48GX.Engine;

/// <summary>Reads the characters on the display, by comparing their shapes with the fonts in the ROM.</summary>
public sealed class ScreenReader
{
    private const int Columns = 22;

    /// <summary>
    /// The ROM's fonts for the stack and for messages, by the shape of each character. A shape
    /// is its nibbles in order, four bits to each from the lowest up.
    /// </summary>
    private readonly Dictionary<UInt128, char> stackFont;
    private readonly Dictionary<UInt128, char> messageFont;

    /// <summary>Nothing if the ROM hasn't the fonts where they are looked for.</summary>
    public static ScreenReader? Create(ROM rom)
    {
        // Each row is two nibbles, and "0" shows where the stack's font is. It has ten rows to a
        // character, and the messages' font straight after it has eight and starts at code 31.
        var zero = PixelFont.Large.Glyphs['0'].SelectMany(row =>
        {
            var dots = 0;
            for (var offset = 0; offset < row.Length; offset++) dots |= row[offset] == '#' ? 1 << offset : 0;
            return new[] { (byte)(dots & 15), (byte)(dots >> 4) };
        }).ToArray();
        var found = rom.Nibbles.AsSpan().IndexOf(zero);
        if (found < 0) return null;
        var table = found - 48 * 20;
        if (table < 0 || table + 256 * 36 - 31 * 16 > rom.Nibbles.Length) return null;
        return new ScreenReader(rom, table);
    }

    private ScreenReader(ROM rom, int table)
    {
        Dictionary<UInt128, char> Font(int start, int size)
        {
            // The first of two characters with the same shape is the one that is kept.
            var font = new Dictionary<UInt128, char>();
            for (var code = 255; code >= 31; code--)
            {
                font[Shape(rom.Nibbles.AsSpan(start + code * size, size))] = Character(code);
            }
            return font;
        }
        stackFont = Font(table, size: 20);
        messageFont = Font(table + 256 * 20 - 31 * 16, size: 16);
    }

    private static UInt128 Shape(ReadOnlySpan<byte> nibbles)
    {
        UInt128 shape = 0;
        for (var index = 0; index < nibbles.Length; index++) shape |= (UInt128)nibbles[index] << (index * 4);
        return shape;
    }

    /// <summary>HP's character set is Latin-1, apart from a block of mathematical signs.</summary>
    public static char Character(int code)
    {
        const string signs = "∡x∇√∫Σ▶π∂≤≥≠α→←↓↑γδεηθλρστωΔΠΩ■∞";
        if (code == 31) return '…';
        return code is >= 128 and < 160 ? signs[code - 128] : (char)checked((byte)code);
    }

    /// <summary>One line in the stack's font, with nothing for any shape that isn't a character.</summary>
    public char?[] StackLine(Bitmap screen, int top) => Line(screen, top, rows: 10, stackFont);

    /// <summary>One line in the font for messages.</summary>
    public char?[] MessageLine(Bitmap screen, int top) => Line(screen, top, rows: 8, messageFont);

    /// <summary>
    /// The message at the top of the screen, if there is one. The directory and the clock that
    /// are usually there are in a smaller font, which doesn't count.
    /// </summary>
    public string? Message(Bitmap screen)
    {
        char?[][] lines = [MessageLine(screen, top: 0), MessageLine(screen, top: 8)];
        if (lines.Any(line => line.Contains(null))) return null;
        var text = string.Join("\n", lines
            .Select(line => string.Concat(line.Select(character => character!.Value)).Trim(Whitespaces))
            .Where(line => line.Length != 0));
        return text.Length == 0 ? null : text;
    }

    /// <summary>What Foundation's <c>.whitespaces</c> holds: the spaces and the tab.</summary>
    internal static readonly char[] Whitespaces =
        [.. Enumerable.Range(0, 0x10000).Select(code => (char)code).Where(c => c == '\t' || char.GetUnicodeCategory(c) == System.Globalization.UnicodeCategory.SpaceSeparator)];

    private static char?[] Line(Bitmap screen, int top, int rows, Dictionary<UInt128, char> font)
    {
        var line = new char?[Columns];
        for (var cell = 0; cell < Columns; cell++)
        {
            UInt128 shape = 0;
            for (var y = 0; y < rows; y++)
            {
                for (var x = 0; x < 6; x++)
                {
                    if (cell * 6 + x < Bitmap.Width && screen[cell * 6 + x, top + y])
                    {
                        shape |= (UInt128)1 << ((y * 2 + x / 4) * 4 + x % 4);
                    }
                }
            }
            line[cell] = font.TryGetValue(shape, out var character) ? character : null;
        }
        return line;
    }
}
