// -----------------------------------------------------------------------------
// Copyright © 2026 GigaRip LLC.
//
// Licensed under the MIT License or the Apache License, Version 2.0, at your
// option. See LICENSE-MIT and LICENSE-APACHE in the repository root.
//
// SPDX-License-Identifier: MIT OR Apache-2.0
// -----------------------------------------------------------------------------

using System.Globalization;

namespace SN48GX.Engine.Tests;

/// <summary>The memory card that takes the calculator from 128K to 256K and back.</summary>
[Collection(StorageCollection.Name)]
public class MemoryTests : IDisposable
{
    private readonly string folder;

    public MemoryTests()
    {
        folder = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString());
        Storage.Folder = folder;
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(folder, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    private static ROM BuiltIn => Storage.BuiltInROM ?? throw new InvalidOperationException("The built-in ROM is missing.");

    private static Machine Started(ROM? rom = null)
    {
        rom ??= BuiltIn;
        var machine = new Machine(new Saturn(new Hardware(rom)), rom);
        machine.Wait(2);
        machine.Press([Key.F]);
        machine.Wait(2);
        return machine;
    }

    private static void Run(string text, Machine machine)
    {
        machine.Press([.. Machine.Keys(text), Key.Enter]);
        machine.Settle();
    }

    private static Machine Changed(Machine machine, bool toExpanded)
    {
        var rom = BuiltIn;
        return new Machine(MemoryExpansion.Change(machine.Processor, toExpanded: toExpanded), rom);
    }

    private static double Number(string text)
    {
        Assert.True(double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var number), text);
        return number;
    }

    private static double Memory(Machine machine)
    {
        Run("MEM", machine);
        var free = Number(machine.LevelOne);
        Run("DROP", machine);
        return free;
    }

    private static MemoryExpansion.ProblemKind? Refusal(Machine machine, bool toExpanded)
    {
        try
        {
            _ = MemoryExpansion.Change(machine.Processor, toExpanded: toExpanded);
            return null;
        }
        catch (MemoryExpansion.Problem problem)
        {
            return problem.Kind;
        }
    }

    private static void CheckThereAndBack(ROM rom)
    {
        var machine = Started(rom);
        Run("77 'KEEP' STO 42", machine);
        Assert.False(machine.Processor.Hardware.CardIsMerged);
        var before = Memory(machine);

        machine = Changed(machine, toExpanded: true);
        Assert.True(machine.Processor.Hardware.CardIsMerged);
        Assert.Equal("42", machine.LevelOne);
        Assert.InRange(Memory(machine), before + 131072 - 100, before + 131072 + 100);

        // More than would fit without the card, and all of it must come back as it went in.
        Run("\"ABCDEFGH\" 1 14 START DUP + NEXT 'BIG' STO", machine);
        machine.Press([Key.On]);
        machine.Settle();
        Assert.True(machine.Processor.Hardware.CardIsMerged);
        Assert.Equal(MemoryExpansion.ProblemKind.TooFull, Refusal(machine, toExpanded: false));
        Run("BIG SIZE", machine);
        Assert.Equal("131072", machine.LevelOne);
        Run("DROP 'BIG' PURGE", machine);

        machine = Changed(machine, toExpanded: false);
        Assert.False(machine.Processor.Hardware.HasCard);
        Assert.Equal("42", machine.LevelOne);
        Assert.InRange(Memory(machine), before - 100, before + 100);
        Run("KEEP +", machine);
        Assert.Equal("119", machine.LevelOne);
        Assert.Null(machine.Processor.UnknownInstruction);
    }

    [Fact]
    public void ThereAndBack() => CheckThereAndBack(BuiltIn);

    [OtherVersionsFact("k", "l", "m", "p")]
    public void ThereAndBackOnOtherVersions()
    {
        foreach (var version in new[] { "k", "l", "m", "p" })
        {
            CheckThereAndBack(Storage.AdoptROM(Machine.Archive(version)));
        }
    }

    /// <summary>A long stack is the slowest thing to put away and bring back.</summary>
    [Fact]
    public void MovesALongStack()
    {
        var machine = Started();
        Run("« 1 3000 FOR I I NEXT »", machine);
        machine.Press([Key.Eval]);
        machine.Settle();
        foreach (var expanded in new[] { true, false })
        {
            machine = Changed(machine, toExpanded: expanded);
            Assert.Equal(expanded, machine.Processor.Hardware.CardIsMerged);
            Assert.Equal("3000", machine.LevelOne);
        }
        Run("DEPTH", machine);
        Assert.Equal("3000", machine.LevelOne);
        Run("DROP 3000 ROLL", machine);
        Assert.Equal("1", machine.LevelOne);
        // With half of the memory taken up by the stack there is no room for a copy.
        machine = Started();
        Run("« 1 8000 FOR I I NEXT »", machine);
        machine.Press([Key.Eval]);
        machine.Settle(limit: 600);
        Assert.Equal(MemoryExpansion.ProblemKind.StackTooBig, Refusal(machine, toExpanded: true));
        machine = Started();
        machine = Changed(machine, toExpanded: true);
        Run("« 1 14000 FOR I I NEXT »", machine);
        machine.Press([Key.Eval]);
        machine.Settle(limit: 600);
        Assert.Equal("14000", machine.LevelOne);
        Assert.Equal(MemoryExpansion.ProblemKind.StackTooBig, Refusal(machine, toExpanded: false));
    }

    [Fact]
    public void StaysOffIfItWasOff()
    {
        var machine = Started();
        Run("42", machine);
        foreach (var expanded in new[] { true, false })
        {
            machine.Press([Key.ShiftRight, Key.On]);
            machine.Wait(1);
            machine = Changed(machine, toExpanded: expanded);
            Assert.False(machine.Processor.Hardware.IsOn);
            machine.Press([Key.On]);
            machine.Wait(1);
            Assert.Equal("42", machine.LevelOne);
        }
    }

    [Fact]
    public void ClockIsUnmoved()
    {
        foreach (var isOn in new[] { true, false })
        {
            var machine = Started();
            Run("TICKS 'T' STO", machine);
            var start = machine.Processor.Cycles;
            if (!isOn) machine.Press([Key.ShiftRight, Key.On]);
            machine.Wait(1);
            var cycles = machine.Processor.Cycles - start;
            machine = Changed(machine, toExpanded: true);
            var resumed = machine.Processor.Cycles;
            if (!isOn) machine.Press([Key.On]);
            machine.Wait(1);
            Run("TICKS", machine);
            cycles += machine.Processor.Cycles - resumed;
            Run("T - B→R 8192 /", machine);
            var clock = Number(machine.LevelOne);
            var expected = (double)cycles / Hardware.ClockRate;
            Assert.True(Math.Abs(clock - expected) <= 1.5, $"{isOn}: {clock} is not {expected}");
        }
    }

    /// <summary>A real one loses the first three of these when a card is put in.</summary>
    [Fact]
    public void KeepsTheStackMenuDirectoryAndModes()
    {
        foreach (var isFull in new[] { true, false })
        {
            var machine = Started();
            Run("'DDD' CRDIR DDD 5 'INNER' STO 3 FIX", machine);
            if (isFull) Run("1 \"TEXT\" { 2 X } « 4 + » 'A+B' 1 2 3 / /", machine);
            machine.Press([Key.Mth]);
            machine.Settle();
            var screen = machine.Processor.Hardware.Screen;
            foreach (var expanded in new[] { true, false })
            {
                machine = Changed(machine, toExpanded: expanded);
                Assert.Equal(screen, machine.Processor.Hardware.Screen);
            }
            Run("DEPTH", machine);
            Assert.Equal(isFull ? "6.000" : "0.000", machine.LevelOne);
            Run("PATH", machine);
            Assert.Equal("{ HOME DDD }", machine.LevelOne);
            Run("HOME VARS", machine);
            Assert.Equal("{ DDD }", machine.LevelOne);
        }
    }

    /// <summary>Anything that pressing ON would lose is left for its owner to finish.</summary>
    [Fact]
    public void RefusesInTheMiddleOfSomething()
    {
        var machine = Started();
        machine.Press([Key.D1, Key.D2]);
        machine.Settle();
        var state = machine.Processor.State.Copy();
        var hardware = machine.Processor.Hardware.State.Copy();
        Assert.Equal(MemoryExpansion.ProblemKind.NotAtTheStack, Refusal(machine, toExpanded: true));
        Assert.Equal(state, machine.Processor.State);
        Assert.Equal(hardware, machine.Processor.Hardware.State);
        // The same with an error message over it, which the first ON only clears.
        machine.Press([Key.On, Key.Quote, Key.Add, Key.Enter]);
        machine.Settle();
        Assert.Equal("Invalid Syntax", machine.Message);
        Assert.Equal(MemoryExpansion.ProblemKind.NotAtTheStack, Refusal(machine, toExpanded: true));
        machine.Press([Key.On, Key.On, Key.On]);
        machine.Settle();
        Run("« DO UNTIL 0 END »", machine);
        machine.Press([Key.Eval]);
        machine.Wait(1);
        Assert.Equal(MemoryExpansion.ProblemKind.Busy, Refusal(machine, toExpanded: true));
    }

    /// <summary>A card used as a port of its own is merged before it is taken out, so its contents stay.</summary>
    [Fact]
    public void KeepsWhatIsStoredInThePort()
    {
        var machine = Changed(Started(), toExpanded: true);
        Run("{ } FREE1", machine);
        Assert.True(machine.Processor.Hardware.HasCard);
        Assert.False(machine.Processor.Hardware.CardIsMerged);
        Run("55 :1:SAVED STO", machine);
        machine = Changed(machine, toExpanded: true);
        machine = Changed(machine, toExpanded: false);
        Run(":0:SAVED RCL", machine);
        Assert.Equal("55", machine.LevelOne);
    }

    [Fact]
    public void CardIsSaved()
    {
        var machine = Changed(Started(), toExpanded: true);
        Run("\"ABCDEFGH\" 1 14 START DUP + NEXT 'BIG' STO", machine);
        Storage.Save(machine.Processor, romVersion: "R");
        var rom = BuiltIn;
        var memory = Storage.LoadMemory(rom);
        Assert.NotNull(memory);
        Assert.Equal(machine.Processor.Hardware.State, memory.Hardware);
        var restored = new Machine(new Saturn(new Hardware(rom, memory.Hardware), memory.Processor), rom);
        Run("BIG SIZE", restored);
        Assert.Equal("131072", restored.LevelOne);
    }

    /// <summary>HP's self-test also tries every nibble of a card.</summary>
    [Fact]
    public void PassesHPsSelfTestWithACard()
    {
        var machine = Changed(Started(), toExpanded: true);
        foreach (var (key, down) in new[] { (Key.On, true), (Key.E, true), (Key.E, false), (Key.On, false) })
        {
            machine.Set(key, down);
            machine.Wait(0.15);
        }
        var seen = new HashSet<string>();
        for (var count = 0; count < 200; count++)
        {
            machine.Wait(0.1);
            seen.Add(machine.Message);
        }
        Assert.True(seen.Contains("OK-48"), string.Join(", ", seen));
        Assert.False(seen.Any(message => message.Contains("FAIL")), string.Join(", ", seen));
    }

    // MARK: - The 4 MB card

    private static Machine WithBigCard(bool isIn, Machine machine, ROM? rom = null)
    {
        Storage.Save(machine.Processor, romVersion: "R");
        Assert.False(machine.Processor.Hardware.BigCardIsUnsaved);
        rom ??= BuiltIn;
        return new Machine(MemoryExpansion.Change(machine.Processor, bigCard: isIn ? Storage.LoadBigCard() : null), rom);
    }

    private void CheckBigCard(ROM rom)
    {
        var machine = Started(rom);
        Run("77 'KEEP' STO 42", machine);
        var before = Memory(machine);
        machine = WithBigCard(true, machine, rom);
        Assert.Equal("42", machine.LevelOne);
        Assert.InRange(Memory(machine), before - 100, before + 100);

        // HP's ROM can't use the last of the 32 banks, on a real card either.
        for (var port = 2; port <= 32; port++)
        {
            Run($"{port} PVARS", machine);
            Assert.True(machine.LevelOne == "131072", $"{port}");
            Run($"DROP2 {port * 3} :{port}:N STO", machine);
        }
        Run("33 PVARS", machine);
        Assert.Equal("Invalid Card Data", machine.SecondMessage);
        machine.Press([Key.On]);
        Run("CLEAR", machine);
        // Half of a bank, next to others in use.
        Run("\"ABCDEFGH\" 1 13 START DUP + NEXT :17:BIG STO", machine);
        for (var port = 2; port <= 32; port++)
        {
            Run($":{port}:N RCL", machine);
            Assert.Equal($"{port * 3}", machine.LevelOne);
            Run("DROP", machine);
        }
        Run("42", machine);

        // Out, and then back with everything still on it.
        machine = WithBigCard(false, machine, rom);
        Assert.False(machine.Processor.Hardware.HasBigCard);
        Assert.Equal("42", machine.LevelOne);
        Run("2 PVARS", machine);
        Assert.Equal("Port Not Available", machine.SecondMessage);
        machine.Press([Key.On]);
        Run("CLEAR KEEP", machine);
        Assert.Equal("77", machine.LevelOne);
        machine = WithBigCard(true, machine, rom);
        Run(":17:BIG RCL SIZE", machine);
        Assert.Equal("65536", machine.LevelOne);
        Run(":32:N RCL", machine);
        Assert.Equal("96", machine.LevelOne);
        Assert.Null(machine.Processor.UnknownInstruction);
        File.Delete(Path.Combine(folder, "port2"));
    }

    [Fact]
    public void BigCard() => CheckBigCard(BuiltIn);

    [OtherVersionsFact("k", "l", "m", "p")]
    public void BigCardOnOtherVersions()
    {
        foreach (var version in new[] { "k", "l", "m", "p" })
        {
            CheckBigCard(Storage.AdoptROM(Machine.Archive(version)));
        }
    }

    /// <summary>The two share an address, so HP's ROM has to move them about to reach both.</summary>
    [Fact]
    public void BothCards()
    {
        foreach (var mergedFirst in new[] { true, false })
        {
            var machine = Started();
            Run("42", machine);
            if (mergedFirst) machine = Changed(machine, toExpanded: true);
            machine = WithBigCard(true, machine);
            if (!mergedFirst) machine = Changed(machine, toExpanded: true);
            Assert.True(Memory(machine) > 258_000);
            Run("\"ABCDEFGH\" 1 13 START DUP + NEXT 'BIG' STO", machine);
            Run("BIG :5:A STO BIG :30:B STO BIG 1 + 'BIG' STO", machine);
            Run(":5:A RCL :30:B RCL SAME :5:A RCL SIZE BIG SIZE →LIST", machine);
            Run("DROP 3 →LIST", machine);
            Run("CLEAR :5:A RCL :30:B RCL SAME", machine);
            Assert.Equal("1", machine.LevelOne);
            Run("CLEAR BIG SIZE", machine);
            Assert.Equal("65537", machine.LevelOne);
            Run("CLEAR { :5:A :30:B BIG } PURGE CLEAR 42", machine);
            machine = WithBigCard(false, machine);
            Assert.True(machine.Processor.Hardware.CardIsMerged);
            machine = Changed(machine, toExpanded: false);
            Assert.Equal("42", machine.LevelOne);
            Assert.Null(machine.Processor.UnknownInstruction);
            File.Delete(Path.Combine(folder, "port2"));
        }
    }

    [Fact]
    public void BigCardIsSaved()
    {
        var rom = BuiltIn;
        var file = Path.Combine(folder, "port2");
        var machine = WithBigCard(true, Started());
        Run("55 :9:SAVED STO", machine);
        Assert.True(machine.Processor.Hardware.BigCardIsUnsaved);
        Storage.Save(machine.Processor, romVersion: "R");
        Machine Reopened()
        {
            var memory = Storage.LoadMemory(rom);
            Assert.NotNull(memory);
            return new Machine(new Saturn(new Hardware(rom, memory.Hardware), memory.Processor), rom);
        }
        var restored = Reopened();
        Assert.Equal(machine.Processor.Hardware.State, restored.Processor.Hardware.State);
        Run(":9:SAVED RCL", restored);
        Assert.Equal("55", restored.LevelOne);

        // It isn't written again for nothing.
        File.SetLastWriteTimeUtc(file, DateTime.UnixEpoch);
        Storage.Save(restored.Processor, romVersion: "R");
        var date = File.GetLastWriteTimeUtc(file);
        Assert.Equal(DateTime.UnixEpoch, date);

        // Cut short, it is as if those ports had been lost, and the rest of the calculator is well.
        File.WriteAllBytes(file, File.ReadAllBytes(file)[..(0x20000 * 5)]);
        restored = Reopened();
        Assert.True(File.Exists(Path.Combine(folder, "port2-damaged")));
        restored.Press([Key.ShiftRight, Key.On]);
        restored.Wait(1);
        restored.Press([Key.On]);
        restored.Settle();
        Run("CLEAR 9 PVARS", restored);
        Assert.Equal("131072", restored.LevelOne);
        // As is nonsense, which HP's ROM finds for itself.
        var nonsense = new byte[Hardware.BigCardSize / 2];
        for (var index = 0; index < nonsense.Length; index++) nonsense[index] = unchecked((byte)((long)index * (2_654_435_761 >> 9)));
        File.WriteAllBytes(file, nonsense);
        restored = Reopened();
        restored.Press([Key.ShiftRight, Key.On]);
        restored.Wait(1);
        restored.Press([Key.On]);
        restored.Settle(limit: 600);
        Run("CLEAR 2 3 +", restored);
        Assert.Equal("5", restored.LevelOne);
        Assert.Null(restored.Processor.UnknownInstruction);
    }

    [Fact]
    public void PassesHPsSelfTestWithTheBigCard()
    {
        var machine = WithBigCard(true, Started());
        Run("55 :9:SAVED STO", machine);
        foreach (var (key, down) in new[] { (Key.On, true), (Key.E, true), (Key.E, false), (Key.On, false) })
        {
            machine.Set(key, down);
            machine.Wait(0.15);
        }
        var seen = new HashSet<string>();
        for (var count = 0; count < 600; count++)
        {
            machine.Wait(0.1);
            seen.Add(machine.Message);
        }
        Assert.True(seen.Contains("OK-48"), string.Join(", ", seen));
        Assert.False(seen.Any(message => message.Contains("FAIL")), string.Join(", ", seen));
    }
}
