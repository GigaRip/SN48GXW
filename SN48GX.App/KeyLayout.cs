// -----------------------------------------------------------------------------
// Copyright © 2026 GigaRip LLC.
//
// Licensed under the MIT License or the Apache License, Version 2.0, at your
// option. See LICENSE-MIT and LICENSE-APACHE in the repository root.
//
// SPDX-License-Identifier: MIT OR Apache-2.0
// -----------------------------------------------------------------------------

using System.Collections.Generic;
using System.Windows;
using SN48GX.Engine;

namespace SN48GX.App;

/// <summary>The legends belonging to one key. Symbols such as <c>√x</c> are drawn by <see cref="LegendArt"/>.</summary>
/// <param name="Left">The purple legend above the key, for the left shift.</param>
/// <param name="Right">The teal legend above the key, for the right shift.</param>
/// <param name="Alpha">The letter printed at the key's lower right corner.</param>
/// <param name="Gap">Space between the two shifted legends.</param>
/// <param name="Shift">Moves the shifted legends sideways from the key's centre.</param>
internal sealed record KeySpec(
    Key Key, string Label, string? Left = null, string? Right = null, string? Alpha = null, double Gap = 5.5,
    double Shift = 0);

/// <summary>
/// Positions in points, measured on a photograph of an HP 48GX corrected to a plan view.
/// The case is 81 × 180 mm, drawn at about 4.54 points to the millimetre.
/// </summary>
internal static class Metrics
{
    public static readonly Size BodySize = new(368, 818);
    public static readonly Rect Panel = new(15, 12, 338, 788);
    /// <summary>The crease below the display, and the step below the menu keys.</summary>
    public const double CreaseY = 296;
    public const double StepY = 352.5;

    public static readonly Rect Recess = new(27, 66, 314, 196);
    /// <summary>The emblem and the memory size printed under it, which are clicked as one.</summary>
    public static readonly Rect MemoryLabel = new(283.5, 18, 52, 48);
    public static readonly Rect Glass = new(37.5, 82, 293, 164);

    public const double KeyHeight = 30.5;
    public const double MenuKeyHeight = 26.5;
    public const double RowPitch = 53.5;
    /// <summary>Baseline of the shifted legends, above the top of the key.</summary>
    public const double LegendLift = 4.5;
}

internal static class KeyLayout
{
    public static readonly IReadOnlyList<KeySpec> Keys =
    [
        new(Key.A, "", Alpha: "A"),
        new(Key.B, "", Alpha: "B"),
        new(Key.C, "", Alpha: "C"),
        new(Key.D, "", Alpha: "D"),
        new(Key.E, "", Alpha: "E"),
        new(Key.F, "", Alpha: "F"),

        new(Key.Mth, "MTH", Left: "RAD", Right: "POLAR", Alpha: "G"),
        new(Key.Prg, "PRG", Right: "CHARS", Alpha: "H"),
        new(Key.Cst, "CST", Right: "MODES", Alpha: "I"),
        new(Key.Variables, "VAR", Right: "MEMORY", Alpha: "J"),
        new(Key.Up, "▲", Right: "STACK", Alpha: "K"),
        new(Key.Nxt, "NXT", Left: "PREV", Right: "MENU", Alpha: "L"),

        new(Key.Quote, "'", Left: "UP", Right: "HOME", Alpha: "M"),
        new(Key.Sto, "STO", Left: "DEF", Right: "RCL", Alpha: "N"),
        new(Key.Eval, "EVAL", Left: "→NUM", Right: "UNDO", Alpha: "O"),
        new(Key.Left, "◀", Left: "PICTURE", Alpha: "P"),
        new(Key.Down, "▼", Left: "VIEW", Alpha: "Q"),
        new(Key.Right, "▶", Left: "SWAP", Alpha: "R"),

        new(Key.Sin, "SIN", Left: "ASIN", Right: "∂", Alpha: "S", Gap: 8.5),
        new(Key.Cos, "COS", Left: "ACOS", Right: "∫", Alpha: "T", Gap: 6.5),
        new(Key.Tan, "TAN", Left: "ATAN", Right: "Σ", Alpha: "U", Gap: 6),
        new(Key.SquareRoot, "√x", Left: "x²", Right: "ˣ√y", Alpha: "V", Gap: 8),
        new(Key.Power, "yˣ", Left: "10ˣ", Right: "LOG", Alpha: "W"),
        new(Key.Reciprocal, "1/x", Left: "eˣ", Right: "LN", Alpha: "X"),

        new(Key.Enter, "ENTER", Left: "EQUATION", Right: "MATRIX", Gap: 7.5),
        new(Key.ChangeSign, "+/−", Left: "EDIT", Right: "CMD", Alpha: "Y"),
        new(Key.Eex, "EEX", Left: "PURG", Right: "ARG", Alpha: "Z"),
        new(Key.Del, "DEL", Left: "CLEAR"),
        new(Key.Back, "←", Left: "DROP"),

        new(Key.Alpha, "α", Left: "USER", Right: "ENTRY", Shift: 1.5),
        new(Key.D7, "7", Right: "SOLVE"),
        new(Key.D8, "8", Right: "PLOT"),
        new(Key.D9, "9", Right: "SYMBOLIC"),
        new(Key.Divide, "÷", Left: "( )", Right: "#", Gap: 8.5),

        new(Key.ShiftLeft, "↰"),
        new(Key.D4, "4", Right: "TIME"),
        new(Key.D5, "5", Right: "STAT"),
        new(Key.D6, "6", Right: "UNITS"),
        new(Key.Multiply, "×", Left: "[ ]", Right: "_", Gap: 10),

        new(Key.ShiftRight, "↱"),
        new(Key.D1, "1", Right: "I/O"),
        new(Key.D2, "2", Right: "LIBRARY"),
        new(Key.D3, "3", Right: "EQ LIB"),
        new(Key.Subtract, "−", Left: "« »", Right: "\" \"", Gap: 7),

        new(Key.On, "ON", Left: "CONT", Right: "OFF"),
        new(Key.D0, "0", Left: "=", Right: "⟶", Gap: 8),
        new(Key.Dot, "•", Left: ",", Right: "↵", Gap: 11),
        new(Key.Space, "SPC", Left: "π", Right: "∠", Gap: 10),
        new(Key.Add, "+", Left: "{ }", Right: ": :", Gap: 8),
    ];

    /// <summary>The key's row on the keyboard, counting from 0 at the menu keys.</summary>
    public static int Row(Key key) => (int)key / 10 - 1;

    public static int Column(Key key) => (int)key % 10 - 1;

    /// <summary>
    /// The opening in the panel that a key sits in. Six columns above and including the
    /// ENTER row, then one narrow and four wide ones.
    /// </summary>
    public static Rect Frame(Key key)
    {
        int row = Row(key), column = Column(key);
        if (row == 0) return new Rect(29 + 54 * column, 317.5, 40, Metrics.MenuKeyHeight);
        var y = 372 + Metrics.RowPitch * (row - 1);
        double x, width;
        switch (row)
        {
            case 4:
                // ENTER takes the first two of the six columns.
                x = key == Key.Enter ? 29 : 83 + 54 * column;
                width = key == Key.Enter ? 94 : 40;
                break;
            case >= 5:
                x = column == 0 ? 29 : 89.5 + 66 * (column - 1);
                width = column == 0 ? 40 : 51.5;
                break;
            default:
                x = 29 + 54 * column;
                width = 40;
                break;
        }
        return new Rect(x, y, width, Metrics.KeyHeight);
    }

    /// <summary>The lighter printed tile behind a digit from 1 to 9 and behind the right shift key.</summary>
    public static Rect? Tile(Key key)
    {
        var frame = Frame(key);
        switch (key)
        {
            case Key.D1 or Key.D2 or Key.D3 or Key.D4 or Key.D5 or Key.D6 or Key.D7 or Key.D8 or Key.D9:
                return new Rect(frame.X + frame.Width / 2 - 32, frame.Y - 15.5, 64, 51.5);
            case Key.ShiftRight:
                return new Rect(19.5, frame.Y - 15.5, 61.75, 51.5);
            default:
                return null;
        }
    }
}
