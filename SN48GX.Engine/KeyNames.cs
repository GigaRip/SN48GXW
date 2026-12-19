// -----------------------------------------------------------------------------
// Copyright © 2026 GigaRip LLC.
//
// Licensed under the MIT License or the Apache License, Version 2.0, at your
// option. See LICENSE-MIT and LICENSE-APACHE in the repository root.
//
// SPDX-License-Identifier: MIT OR Apache-2.0
// -----------------------------------------------------------------------------

namespace SN48GX.Engine;

/// <summary>What an AI calls the keys.</summary>
public static class KeyNames
{
    private static readonly Dictionary<Key, string> Special = new()
    {
        [Key.A] = "A", [Key.B] = "B", [Key.C] = "C", [Key.D] = "D", [Key.E] = "E", [Key.F] = "F", [Key.Up] = "UP", [Key.Down] = "DOWN", [Key.Left] = "LEFT", [Key.Right] = "RIGHT",
        [Key.SquareRoot] = "SQRT", [Key.Power] = "Y^X", [Key.Reciprocal] = "1/X", [Key.ChangeSign] = "+/-", [Key.Back] = "BACKSPACE", [Key.Alpha] = "ALPHA",
        [Key.ShiftLeft] = "LSHIFT", [Key.ShiftRight] = "RSHIFT", [Key.Divide] = "/", [Key.Multiply] = "*", [Key.Subtract] = "-", [Key.Dot] = ".",
    };
    private static readonly Dictionary<Key, string> Names =
        KeyLegends.Keys.ToDictionary(spec => spec.Key, spec => Special.GetValueOrDefault(spec.Key) ?? spec.Label);
    private static readonly Dictionary<string, Key> Keys = Names.ToDictionary(name => name.Value, name => name.Key);

    public static IReadOnlyList<string> All => [.. KeyLegends.Keys.Select(spec => Names[spec.Key])];
    public static Key? KeyNamed(string name) => Keys.TryGetValue(name.ToUpperInvariant(), out var key) ? key : null;

    /// <summary>Every key with what the shifts and ALPHA make of it, taken from what is printed on the case.</summary>
    public static string Guide =>
        string.Join("; ", KeyLegends.Keys.Select(spec =>
        {
            (string Shift, string? Legend)[] all = [("LSHIFT", spec.Left), ("RSHIFT", spec.Right), ("ALPHA", spec.Alpha)];
            var others = all.Where(other => other.Legend != null).Select(other => $"{other.Shift} {other.Legend}").ToArray();
            return Names[spec.Key] + (others.Length == 0 ? "" : $" ({string.Join(", ", others)})");
        }));
}
