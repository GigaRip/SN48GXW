// -----------------------------------------------------------------------------
// Copyright © 2026 GigaRip LLC.
//
// Licensed under the MIT License or the Apache License, Version 2.0, at your
// option. See LICENSE-MIT and LICENSE-APACHE in the repository root.
//
// SPDX-License-Identifier: MIT OR Apache-2.0
// -----------------------------------------------------------------------------

namespace SN48GX.Engine.Tests;

/// <summary>
/// What an AI uses to work the calculator: typing, reading the stack in full, and the rest.
/// These are the tests of the engine's part in it. The helper's and the whole way through
/// the app are tested with the app.
/// </summary>
public class AIControlTests
{
    private static (HardwareState, SaturnState)? start;

    private static Machine Started()
    {
        var rom = Storage.BuiltInROM;
        Assert.NotNull(rom);
        if (start is var (hardware, processor))
        {
            return new Machine(new Saturn(new Hardware(rom, hardware), processor), rom);
        }
        var machine = new Machine(new Saturn(new Hardware(rom)), rom);
        machine.Wait(2);
        machine.Press([Key.F]);
        machine.Settle();
        start = (machine.Processor.Hardware.State.Copy(), machine.Processor.State.Copy());
        return machine;
    }

    private static void Run(string text, Machine machine)
    {
        machine.Press([.. Typing.Keys("«" + Typing.Tidy(text)), Key.Enter]);
        machine.Settle();
        machine.Press([Key.Eval]);
        machine.Settle();
    }

    private static StackContents? Stack(Machine machine) =>
        StackContents.OfCopy(new Saturn(machine.Processor.Hardware.Copy(), machine.Processor.State));

    private static IReadOnlyList<string>? StackAfter(string text)
    {
        var machine = Started();
        Run(text, machine);
        return Stack(machine)?.Levels;
    }

    // MARK: - The stack

    [Fact]
    public void ReadsTheStackInFull()
    {
        Assert.Equal(new StackContents(depth: 0, levels: []), Stack(Started()));
        Assert.Equal(["3", "2", "1"], StackAfter("1 2 3"));
        // Cut short or rounded on the display, but not here.
        Assert.Equal([".333333333333"], StackAfter("2 FIX 1 3 /"));
        Assert.Equal(
            ["{ 1.23456789012 2.34567890123 3.45678901234 }"], StackAfter("{ 1.23456789012 2.34567890123 3.45678901234 }"));
        Assert.Equal(["« DUP * SWAP DROP 'X' STO »"], StackAfter("« DUP * SWAP DROP 'X' STO »"));
        Assert.Equal(["(3,4)", "[ 1 2 3 ]", "\"two words\"", "'X^2+Y'"], StackAfter("'X^2+Y' \"two words\" [1 2 3] (3,4)"));
        Assert.Equal(["# 255d", "'9.8_m/s^2'"], StackAfter("9.8_m/s^2 #FFh"));
    }

    /// <summary>In another base, what a binary integer is in decimal, cut to the word size as the calculator has it.</summary>
    [Fact]
    public void GivesBinaryIntegersInDecimalToo()
    {
        Assert.Equal(["# 2345h = # 9029d", "# BEEFh = # 48879d"], StackAfter("HEX 16 STWS #BEEFh #12345h"));
        Assert.Equal(["\"#5d\"", "# 101b = # 5d"], StackAfter("BIN #5d \"#5d\""));
    }

    [Fact]
    public void ReadsADeepStackAsFarAsItGoes()
    {
        var machine = Started();
        Run("1 30 FOR I I NEXT", machine);
        Assert.Equal(new StackContents(depth: 30, levels: [.. Enumerable.Range(11, 20).Reverse().Select(level => $"{level}")]), Stack(machine));
    }

    /// <summary>Reading is done on a copy, whatever the calculator is in the middle of.</summary>
    [Fact]
    public void ReadingChangesNothing()
    {
        var machine = Started();
        Run("42", machine);
        machine.Press([Key.D1, Key.D2]);
        machine.Settle();
        var before = (machine.Processor.Hardware.State.Copy(), machine.Processor.State.Copy());
        Assert.Equal(["42"], Stack(machine)?.Levels);
        Assert.Equal(before.Item1, machine.Processor.Hardware.State);
        Assert.Equal(before.Item2, machine.Processor.State);
    }

    // MARK: - Typing

    [Fact]
    public void TypesTextWithBracketsAndQuotes()
    {
        foreach (var text in new[] { "\"A(B)C\"", "\"A [1] {2} B\"", "\"IT 'IS' SO\"", "\"a Bc\"", "\"DON'T\"", "\"A^2 B ^ C\"", "\"σ ~$5\"", "'1_kg*m^2/s^2'", "{ { 1 } [ 2 ] 'A(1)' }" })
        {
            Assert.Equal([text], StackAfter(text));
        }
    }

    [Fact]
    public void TakesHPsSpellings()
    {
        // HP's ROM puts the quotes round a unit itself.
        Assert.Equal(["'1_kg*m^2/s^2'"], StackAfter("1_kg*m^2/s^2"));
        Assert.Equal(["10"], StackAfter("\\<< 5 \\-> X \\<< X 2 * \\>> \\>>\nEVAL"));
        Assert.Equal(["10"], StackAfter("<< 5 -> X 'X*2' >> EVAL"));
    }

    [Fact]
    public void RefusesWhatCannotBeTyped()
    {
        Assert.Equal(Typing.Problem.NoKey("@"), Assert.Throws<Typing.Problem>(() => Typing.Keys("5 @ 3")));
        Assert.Equal(Typing.Problem.Unbalanced("{"), Assert.Throws<Typing.Problem>(() => Typing.Keys("«{ 1 2")));
        Assert.Equal(Typing.Problem.Unbalanced("]"), Assert.Throws<Typing.Problem>(() => Typing.Keys("«1 2 ]")));
        Assert.Equal(Typing.Problem.Unbalanced("\""), Assert.Throws<Typing.Problem>(() => Typing.Keys("«\"AB")));
    }

    // MARK: - The helper

    [Fact]
    public void EveryKeyHasAName()
    {
        Assert.Equal(49, KeyNames.All.Count);
        foreach (var key in KeyNames.All) Assert.True(KeyNames.KeyNamed(key.ToLowerInvariant()) != null, key);
    }
}
