// -----------------------------------------------------------------------------
// Copyright © 2026 GigaRip LLC.
//
// Licensed under the MIT License or the Apache License, Version 2.0, at your
// option. See LICENSE-MIT and LICENSE-APACHE in the repository root.
//
// SPDX-License-Identifier: MIT OR Apache-2.0
// -----------------------------------------------------------------------------

namespace SN48GX.Engine;

/// <summary>
/// The display's 131 × 64 pixels. This is all the face needs from an emulator: whatever
/// is set here is what the LCD shows.
/// </summary>
public sealed class Bitmap : IEquatable<Bitmap>
{
    public const int Width = 131;
    public const int Height = 64;

    private readonly bool[] pixels = new bool[Width * Height];

    /// <summary>Reading outside the display gives a clear pixel, and writing there does nothing.</summary>
    public bool this[int x, int y]
    {
        get => Contains(x, y) && pixels[y * Width + x];
        set
        {
            if (Contains(x, y)) pixels[y * Width + x] = value;
        }
    }

    /// <summary>Every pixel, a row at a time from the top, for drawing them without asking for each.</summary>
    public ReadOnlySpan<bool> Pixels => pixels;

    private static bool Contains(int x, int y) => x >= 0 && x < Width && y >= 0 && y < Height;

    public void Fill(int x, int y, int width, int height, bool with = true)
    {
        for (var row = y; row < y + height; row++)
        {
            for (var column = x; column < x + width; column++) this[column, row] = with;
        }
    }

    public void Draw(string text, int x, int y, PixelFont font, bool value = true)
    {
        for (var index = 0; index < text.Length; index++)
        {
            if (!font.Glyphs.TryGetValue(text[index], out var glyph)) continue;
            for (var row = 0; row < glyph.Length; row++)
            {
                var line = glyph[row];
                for (var column = 0; column < line.Length; column++)
                {
                    if (line[column] == '#') this[x + index * font.Advance + column, y + row] = value;
                }
            }
        }
    }

    /// <summary>In the Swift this is a value, and an assignment copies it.</summary>
    public Bitmap Copy()
    {
        var copy = new Bitmap();
        pixels.CopyTo(copy.pixels, 0);
        return copy;
    }

    public bool Equals(Bitmap? other) => other != null && pixels.AsSpan().SequenceEqual(other.pixels);
    public override bool Equals(object? other) => Equals(other as Bitmap);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.AddBytes(System.Runtime.InteropServices.MemoryMarshal.AsBytes(pixels.AsSpan()));
        return hash.ToHashCode();
    }

    /// <summary>
    /// What the README's screenshot shows, so that it needs no ROM: the MTH menu with π, e
    /// and √2 on the stack, as in the reference photograph.
    /// </summary>
    public static Bitmap Sample { get; } = MakeSample();

    private static Bitmap MakeSample()
    {
        var screen = new Bitmap();
        screen.Draw("{ HOME }", x: 0, y: 7, PixelFont.Small);
        var clock = "12/15/26 02:29:55P";
        screen.Draw(clock, x: Width - clock.Length * 4, y: 7, PixelFont.Small);
        screen.Fill(x: 0, y: 14, width: Width, height: 1);

        string[] stack = ["", "3.14159265359", "2.71828182846", "1.41421356237"];
        for (var index = 0; index < stack.Length; index++)
        {
            var value = stack[index];
            var y = 16 + index * 10;
            screen.Draw($"{4 - index}:", x: 0, y: y, PixelFont.Large);
            // The blank column after the last character falls off the display's edge.
            screen.Draw(value, x: 132 - value.Length * 6, y: y, PixelFont.Large);
        }
        string[] labels = ["VECTR", "MATR", "LIST", "HYP", "REAL", "BASE"];
        for (var index = 0; index < labels.Length; index++)
        {
            var label = labels[index];
            var x = index * 22;
            screen.Fill(x: x, y: 57, width: 21, height: 7);
            // The tab marks a label that opens another menu.
            screen.Fill(x: x + 1, y: 56, width: 5, height: 1);
            screen.Draw(label, x: x + (22 - label.Length * 4) / 2, y: 58, PixelFont.Small, value: false);
        }
        return screen;
    }
}

/// <summary>The few characters the sample screen needs, as the ROM draws them.</summary>
public sealed class PixelFont
{
    public int Advance { get; }
    public IReadOnlyDictionary<char, string[]> Glyphs { get; }

    private PixelFont(int advance, Dictionary<char, string> glyphs)
    {
        Advance = advance;
        Glyphs = glyphs.ToDictionary(glyph => glyph.Key, glyph => glyph.Value.Split('/'));
    }

    /// <summary>The stack's font, five pixels by nine.</summary>
    public static PixelFont Large { get; } = new(advance: 6, new()
    {
        ['0'] = ".###./#...#/#...#/#..##/#.#.#/##..#/#...#/#...#/.###.",
        ['1'] = "..#../.##../..#../..#../..#../..#../..#../..#../.###.",
        ['2'] = ".###./#...#/#...#/...#./..#../.#.../#..../#..../#####",
        ['3'] = ".###./#...#/....#/....#/.###./....#/....#/#...#/.###.",
        ['4'] = "...#./..##./.#.#./#..#./#####/...#./...#./...#./...#.",
        ['5'] = "#####/#..../#..../####./....#/....#/....#/#...#/.###.",
        ['6'] = "..##./.#.../#..../#..../####./#...#/#...#/#...#/.###.",
        ['7'] = "#####/....#/....#/...#./..#../.#.../.#.../.#.../.#...",
        ['8'] = ".###./#...#/#...#/#...#/.###./#...#/#...#/#...#/.###.",
        ['9'] = ".###./#...#/#...#/#...#/.####/....#/....#/...#./.##..",
        ['.'] = "...../...../...../...../...../...../...../.##../.##..",
        [':'] = "...../...../.##../.##../...../.##../.##../...../.....",
    });

    /// <summary>The header's and the menu's font, three pixels by five.</summary>
    public static PixelFont Small { get; } = new(advance: 4, new()
    {
        ['0'] = ".#./#.#/#.#/#.#/.#.", ['1'] = "##./.#./.#./.#./###", ['2'] = "###/..#/###/#../###",
        ['3'] = "###/..#/.##/..#/###", ['4'] = "#.#/#.#/###/..#/..#", ['5'] = "###/#../###/..#/###",
        ['6'] = "###/#../###/#.#/###", ['7'] = "###/..#/..#/.#./.#.", ['8'] = "###/#.#/###/#.#/###",
        ['9'] = "###/#.#/###/..#/###", ['/'] = "..#/..#/.#./#../#..", [':'] = ".../.#./.../.#./...",
        ['{'] = ".##/.#./#../.#./.##", ['}'] = "##./.#./..#/.#./##.",
        ['A'] = ".#./#.#/###/#.#/#.#", ['B'] = "##./#.#/##./#.#/##.", ['C'] = ".##/#../#../#../.##",
        ['E'] = "###/#../##./#../###", ['H'] = "#.#/#.#/###/#.#/#.#", ['I'] = "###/.#./.#./.#./###",
        ['L'] = "#../#../#../#../###", ['M'] = "#.#/###/###/#.#/#.#", ['O'] = "###/#.#/#.#/#.#/###",
        ['P'] = "###/#.#/###/#../#..", ['R'] = "##./#.#/##./#.#/#.#", ['S'] = ".##/#../.#./..#/##.",
        ['T'] = "###/.#./.#./.#./.#.", ['V'] = "#.#/#.#/#.#/#.#/.#.", ['X'] = "#.#/#.#/.#./#.#/#.#",
        ['Y'] = "#.#/#.#/.#./.#./.#.",
    });
}
