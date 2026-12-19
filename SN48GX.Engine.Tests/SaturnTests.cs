// -----------------------------------------------------------------------------
// Copyright © 2026 GigaRip LLC.
//
// Licensed under the MIT License or the Apache License, Version 2.0, at your
// option. See LICENSE-MIT and LICENSE-APACHE in the repository root.
//
// SPDX-License-Identifier: MIT OR Apache-2.0
// -----------------------------------------------------------------------------

namespace SN48GX.Engine.Tests;

/// <summary>Single instructions, run from RAM on a machine whose ROM is blank.</summary>
public class SaturnTests
{
    /// <summary>Runs one instruction written as its nibbles, with the registers as given.</summary>
    private static SaturnState Run(string code, Action<SaturnState>? prepare = null)
    {
        var image = new byte[ROM.Size];
        image[0] = 0x32;
        image[1] = 0x96;
        var version = "Version HP48-T"u8;
        for (var index = 0; index < version.Length; index++)
        {
            var nibble = 0x7FFAF + index * 2;
            image[nibble / 2] |= (byte)((version[index] & 0xF) << 4);
            image[nibble / 2 + 1] |= (byte)(version[index] >> 4);
        }
        for (var index = 0; index < code.Length; index++)
        {
            image[0x800 + index / 2] |= (byte)(Convert.ToInt32(code[index].ToString(), 16) << (index % 2 * 4));
        }
        var processor = new Saturn(new Hardware(new ROM(image)));
        processor.State.Pc = 0x1000;
        prepare?.Invoke(processor.State);
        processor.Step();
        Assert.Null(processor.UnknownInstruction);
        return processor.State;
    }

    [Fact]
    public void HexadecimalAndDecimalSums()
    {
        var state = Run("C0", s => s.Working = [0xFFFFF, 1, 0, 0]);
        Assert.Equal(0UL, state.Working[0]);
        Assert.True(state.Carry);

        state = Run("A70", s =>
        {
            s.Working = [0x0999_9999_9999_9999, 1, 0, 0];
            s.Decimal = true;
        });
        Assert.Equal(0x1000_0000_0000_0000UL, state.Working[0]);
        Assert.False(state.Carry);
    }

    [Fact]
    public void FieldLeavesTheRestAlone()
    {
        // A=A-1 in the exponent field, borrowing no further than its end.
        var state = Run("A3C", s => s.Working[0] = 0x1234_0000_0000_5000);
        Assert.Equal(0x1234_0000_0000_5FFFUL, state.Working[0]);
        Assert.True(state.Carry);
    }

    [Fact]
    public void DecimalDifferencesAndComplements()
    {
        var state = Run("B30", s =>
        {
            s.Working = [0x012, 0x034, 0, 0];
            s.Decimal = true;
        });
        Assert.Equal(0x978UL, state.Working[0]);
        Assert.True(state.Carry);

        state = Run("BBA", s =>
        {
            s.Working[2] = 0x001;
            s.Decimal = true;
        });
        Assert.Equal(0x999UL, state.Working[2]);
        state = Run("BBE", s =>
        {
            s.Working[2] = 0x123;
            s.Decimal = true;
        });
        Assert.Equal(0x876UL, state.Working[2]);
        Assert.False(state.Carry);
    }

    [Fact]
    public void ShiftsSetTheStickyBit()
    {
        Assert.Equal(2, Run("F4", s => s.Working[0] = 0x12345).HardwareStatus);
        Assert.Equal(0, Run("F4", s => s.Working[0] = 0x12340).HardwareStatus);
        Assert.Equal(0x1FUL, Run("810", s => s.Working[0] = 0xF000_0000_0000_0001).Working[0]);
    }

    [Fact]
    public void ConstantsWrapRoundFromP()
    {
        var state = Run("3321AB", s => s.P = 14);
        Assert.Equal(0x1200_0000_0000_00BAUL, state.Working[2]);
    }

    [Fact]
    public void JumpsAndReturns()
    {
        Assert.Equal(0x1013, Run("6210").Pc);
        Assert.Equal(0x1000, Run("6FFF").Pc);
        var called = Run("8F54321");
        Assert.Equal(0x12345, called.Pc);
        Assert.Equal(0x1007, called.ReturnStack[^1]);
        Assert.Equal(0xABCDE, Run("01", s => s.ReturnStack[7] = 0xABCDE).Pc);
        // A true test with no distance to go returns.
        Assert.Equal(0x777, Run("8A800", s => s.ReturnStack[7] = 0x777).Pc);
    }

    [Fact]
    public void Pointers()
    {
        var state = Run("180", s => s.D0 = 0);
        Assert.Equal(0xFFFFF, state.D0);
        Assert.True(state.Carry);
        Assert.Equal(0xABC12, Run("1921", s => s.D0 = 0xABCDE).D0);
    }
}
