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
/// The 49 keys. The raw value is the key's place on the keyboard, row then column, counting
/// from 1, so it also matches the numbering the HP 48 uses for user key assignments.
/// </summary>
public enum Key
{
    A = 11, B, C, D, E, F,
    Mth = 21, Prg, Cst, Variables, Up, Nxt,
    Quote = 31, Sto, Eval, Left, Down, Right,
    Sin = 41, Cos, Tan, SquareRoot, Power, Reciprocal,
    Enter = 51, ChangeSign, Eex, Del, Back,
    Alpha = 61, D7, D8, D9, Divide,
    ShiftLeft = 71, D4, D5, D6, Multiply,
    ShiftRight = 81, D1, D2, D3, Subtract,
    On = 91, D0, Dot, Space, Add,
}

public static class KeyExtensions
{
    /// <summary>Every key, in the order of the keyboard.</summary>
    public static IReadOnlyList<Key> AllCases { get; } = Enum.GetValues<Key>();

    public static int Row(this Key key) => (int)key / 10 - 1;
    public static int Column(this Key key) => (int)key % 10 - 1;

    /// <summary>The row that is driven and the line that answers. ON has neither.</summary>
    public static (int Row, int Line)? Wire(this Key key)
    {
        int? code = key switch
        {
            Key.A => 0x14,
            Key.B => 0x84,
            Key.C => 0x83,
            Key.D => 0x82,
            Key.E => 0x81,
            Key.F => 0x80,
            Key.Mth => 0x24,
            Key.Prg => 0x74,
            Key.Cst => 0x73,
            Key.Variables => 0x72,
            Key.Up => 0x71,
            Key.Nxt => 0x70,
            Key.Quote => 0x04,
            Key.Sto => 0x64,
            Key.Eval => 0x63,
            Key.Left => 0x62,
            Key.Down => 0x61,
            Key.Right => 0x60,
            Key.Sin => 0x34,
            Key.Cos => 0x54,
            Key.Tan => 0x53,
            Key.SquareRoot => 0x52,
            Key.Power => 0x51,
            Key.Reciprocal => 0x50,
            Key.Enter => 0x44,
            Key.ChangeSign => 0x43,
            Key.Eex => 0x42,
            Key.Del => 0x41,
            Key.Back => 0x40,
            Key.Alpha => 0x35,
            Key.D7 => 0x33,
            Key.D8 => 0x32,
            Key.D9 => 0x31,
            Key.Divide => 0x30,
            Key.ShiftLeft => 0x25,
            Key.D4 => 0x23,
            Key.D5 => 0x22,
            Key.D6 => 0x21,
            Key.Multiply => 0x20,
            Key.ShiftRight => 0x15,
            Key.D1 => 0x13,
            Key.D2 => 0x12,
            Key.D3 => 0x11,
            Key.Subtract => 0x10,
            Key.D0 => 0x03,
            Key.Dot => 0x02,
            Key.Space => 0x01,
            Key.Add => 0x00,
            Key.On => null,
            _ => throw new ArgumentOutOfRangeException(nameof(key)),
        };
        return code is { } wire ? (wire >> 4, wire & 0xF) : null;
    }
}

/// <summary>
/// What is printed on and around one key: its own label, the legends above it for the left
/// and right shifts, and the letter at its lower right corner. The engine needs these to type
/// commands and to name the keys. How they are drawn is the app's business.
/// </summary>
public readonly record struct KeyLegend(Key Key, string Label, string? Left = null, string? Right = null, string? Alpha = null);

public static class KeyLegends
{
    /// <summary>In the order of the keyboard, as <c>KeyLayout.keys</c> has them in the Swift.</summary>
    public static IReadOnlyList<KeyLegend> Keys { get; } =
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

        new(Key.Sin, "SIN", Left: "ASIN", Right: "∂", Alpha: "S"),
        new(Key.Cos, "COS", Left: "ACOS", Right: "∫", Alpha: "T"),
        new(Key.Tan, "TAN", Left: "ATAN", Right: "Σ", Alpha: "U"),
        new(Key.SquareRoot, "√x", Left: "x²", Right: "ˣ√y", Alpha: "V"),
        new(Key.Power, "yˣ", Left: "10ˣ", Right: "LOG", Alpha: "W"),
        new(Key.Reciprocal, "1/x", Left: "eˣ", Right: "LN", Alpha: "X"),

        new(Key.Enter, "ENTER", Left: "EQUATION", Right: "MATRIX"),
        new(Key.ChangeSign, "+/−", Left: "EDIT", Right: "CMD", Alpha: "Y"),
        new(Key.Eex, "EEX", Left: "PURG", Right: "ARG", Alpha: "Z"),
        new(Key.Del, "DEL", Left: "CLEAR"),
        new(Key.Back, "←", Left: "DROP"),

        new(Key.Alpha, "α", Left: "USER", Right: "ENTRY"),
        new(Key.D7, "7", Right: "SOLVE"),
        new(Key.D8, "8", Right: "PLOT"),
        new(Key.D9, "9", Right: "SYMBOLIC"),
        new(Key.Divide, "÷", Left: "( )", Right: "#"),

        new(Key.ShiftLeft, "↰"),
        new(Key.D4, "4", Right: "TIME"),
        new(Key.D5, "5", Right: "STAT"),
        new(Key.D6, "6", Right: "UNITS"),
        new(Key.Multiply, "×", Left: "[ ]", Right: "_"),

        new(Key.ShiftRight, "↱"),
        new(Key.D1, "1", Right: "I/O"),
        new(Key.D2, "2", Right: "LIBRARY"),
        new(Key.D3, "3", Right: "EQ LIB"),
        new(Key.Subtract, "−", Left: "« »", Right: "\" \""),

        new(Key.On, "ON", Left: "CONT", Right: "OFF"),
        new(Key.D0, "0", Left: "=", Right: "⟶"),
        new(Key.Dot, "•", Left: ",", Right: "↵"),
        new(Key.Space, "SPC", Left: "π", Right: "∠"),
        new(Key.Add, "+", Left: "{ }", Right: ": :"),
    ];
}
