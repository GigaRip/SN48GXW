// -----------------------------------------------------------------------------
// Copyright © 2026 GigaRip LLC.
//
// Licensed under the MIT License or the Apache License, Version 2.0, at your
// option. See LICENSE-MIT and LICENSE-APACHE in the repository root.
//
// SPDX-License-Identifier: MIT OR Apache-2.0
// -----------------------------------------------------------------------------

namespace SN48GX.Engine;

/// <summary>An HP 48GX ROM image: 512K, held one nibble to a byte.</summary>
public sealed class ROM
{
    public enum ProblemKind { WrongSize, NotAnHP48GX }

    public sealed class Problem(ProblemKind kind) : Exception(kind switch
    {
        ProblemKind.WrongSize => "An HP 48GX ROM is exactly 512K. This file isn't.",
        _ => "This file isn't an HP 48GX ROM.",
    })
    {
        public ProblemKind Kind { get; } = kind;
    }

    public const int Size = 0x80000;

    /// <summary>For reading only: the hardware made from this ROM shares it.</summary>
    public byte[] Nibbles { get; }
    /// <summary>The letter in the ROM's own version text, as in <c>HP48-R</c>.</summary>
    public string Version { get; }

    /// <summary>Takes an image with the nibbles of each byte in either order.</summary>
    public ROM(ReadOnlySpan<byte> data)
    {
        if (data.Length != Size) throw new Problem(ProblemKind.WrongSize);
        bool highFirst;
        switch (data[0], data[1])
        {
            case (0x32, 0x96): highFirst = false; break;
            case (0x23, 0x69): highFirst = true; break;
            default: throw new Problem(ProblemKind.NotAnHP48GX);
        }
        var nibbles = new byte[Size * 2];
        for (var index = 0; index < data.Length; index++)
        {
            var value = data[index];
            nibbles[index * 2] = (byte)(highFirst ? value >> 4 : value & 0xF);
            nibbles[index * 2 + 1] = (byte)(highFirst ? value & 0xF : value >> 4);
        }
        // Dumps are made with the registers in their usual place, and so hold what those happened
        // to contain instead of the ROM behind them. It is blank, going by the ROM's own checksum.
        nibbles.AsSpan(0x100, 0x40).Clear();
        Nibbles = nibbles;

        // The text sits at the same place in every version.
        var start = 0x7FFAF + "Version HP48-".Length * 2;
        var letter = (char)(nibbles[start] | nibbles[start + 1] << 4);
        Version = letter.ToString();
        if (letter is < 'A' or > 'Z') throw new Problem(ProblemKind.NotAnHP48GX);
    }
}
