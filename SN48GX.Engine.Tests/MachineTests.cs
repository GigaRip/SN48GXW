// -----------------------------------------------------------------------------
// Copyright © 2026 GigaRip LLC.
//
// Licensed under the MIT License or the Apache License, Version 2.0, at your
// option. See LICENSE-MIT and LICENSE-APACHE in the repository root.
//
// SPDX-License-Identifier: MIT OR Apache-2.0
// -----------------------------------------------------------------------------

using System.Diagnostics;

namespace SN48GX.Engine.Tests;

/// <summary>
/// The whole machine running HP's ROMs. Only version R is in this repository, so the tests of
/// the others are skipped unless their archives are in <c>sn-48gx-documentation</c> beside it.
/// </summary>
[Collection(StorageCollection.Name)]
public class MachineTests : IDisposable
{
    private readonly string folder;

    public MachineTests()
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

    /// <summary>Holds ON while pressing another key, which the ROM looks for as a command.</summary>
    private static void PressWithON(Key key, Machine machine)
    {
        foreach (var (each, down) in new[] { (Key.On, true), (key, true), (key, false), (Key.On, false) })
        {
            machine.Set(each, down);
            machine.Wait(0.15);
        }
    }

    private static ROM Rom(string version)
    {
        if (version == "R") return Storage.BuiltInROM ?? throw new InvalidOperationException("The built-in ROM is missing.");
        return Storage.AdoptROM(Machine.Archive(version));
    }

    /// <summary>A machine that has started and been told not to recover its memory.</summary>
    private static Machine Started(string version = "R")
    {
        var rom = Rom(version);
        var machine = new Machine(new Saturn(new Hardware(rom)), rom);
        machine.Wait(2);
        machine.Press([Key.F]);
        machine.Wait(2);
        return machine;
    }

    [OtherVersionsFact("K", "L", "M", "P")]
    public void EveryVersionStartsAndCalculates()
    {
        foreach (var version in new[] { "K", "L", "M", "P", "R" })
        {
            var rom = Rom(version);
            Assert.Equal(version, rom.Version);
            var machine = Started(version);
            machine.Press([Key.D3, Key.D5, Key.D5, Key.Enter, Key.D1, Key.D1, Key.D3, Key.Divide]);
            machine.Wait(2);
            Assert.Equal("3.14159292035", machine.LevelOne);
            Assert.Null(machine.Processor.UnknownInstruction);
        }
    }

    [OtherVersionsFact("K")]
    public void StartsWithTheBuiltInROMUnlessAnotherIsChosen()
    {
        Assert.Equal("R", Storage.LoadROM()?.Version);
        _ = Rom("K");
        Assert.Equal("K", Storage.LoadROM()?.Version);
    }

    [Fact]
    public void Arithmetic()
    {
        (Key[], string)[] cases =
        [
            ([Key.D2, Key.SquareRoot], "1.41421356237"),
            ([Key.D3, Key.D0, Key.Sin], ".5"),
            ([Key.D4, Key.D5, Key.Tan], "1"),
            ([Key.D1, Key.ShiftLeft, Key.Reciprocal], "2.71828182846"),
            ([Key.D2, Key.ShiftRight, Key.Reciprocal], ".69314718056"),
            ([Key.D2, Key.Enter, Key.Dot, Key.D5, Key.Power], "1.41421356237"),
            ([Key.D7, Key.Reciprocal], ".142857142857"),
            ([Key.D1, Key.D2, Key.Enter, Key.D7, Key.Subtract], "5"),
        ];
        foreach (var (keys, expected) in cases)
        {
            var machine = Started();
            machine.Press(keys);
            machine.Wait(2);
            Assert.Equal(expected, machine.LevelOne);
        }
    }

    /// <summary>Each ROM adds up its own contents, and tries every nibble of the RAM.</summary>
    [Fact]
    public void PassesHPsSelfTest() => CheckSelfTest(["R"]);

    [OtherVersionsFact("K", "L", "M", "P")]
    public void OtherVersionsPassHPsSelfTest() => CheckSelfTest(["K", "L", "M", "P"]);

    private static void CheckSelfTest(string[] versions)
    {
        foreach (var version in versions)
        {
            var machine = Started(version);
            PressWithON(Key.E, machine);
            var seen = new HashSet<string>();
            for (var count = 0; count < 100; count++)
            {
                machine.Wait(0.1);
                seen.Add(machine.Message);
            }
            Assert.True(seen.Contains("OK-48"), $"{version} {string.Join(", ", seen)}");
            Assert.False(seen.Any(message => message.Contains("FAIL")), $"{version} {string.Join(", ", seen)}");
        }
    }

    /// <summary>HP's keyboard test, from the menu of tests that ON and D brings up, wants every key in order.</summary>
    [Fact]
    public void PassesHPsKeyboardTest()
    {
        var wrongOrder = KeyExtensions.AllCases.ToArray();
        (wrongOrder[0], wrongOrder[1]) = (wrongOrder[1], wrongOrder[0]);
        foreach (var (keys, result) in new[] { (KeyExtensions.AllCases, "KBD1 OK"), (wrongOrder, "KBD1 FAIL") })
        {
            var machine = Started();
            PressWithON(Key.D, machine);
            machine.Wait(1.5);
            machine.Press([Key.E]);
            machine.Wait(2);
            foreach (var key in keys)
            {
                machine.Press([key]);
                machine.Wait(2);
            }
            Assert.True(machine.Message.StartsWith(result, StringComparison.Ordinal), machine.Message);
        }
    }

    [Fact]
    public void ONWithCClearsTheStack()
    {
        var machine = Started();
        machine.Press([Key.D4, Key.D2, Key.Enter]);
        machine.Wait(2);
        Assert.Equal("42", machine.LevelOne);
        PressWithON(Key.C, machine);
        machine.Wait(3);
        Assert.Equal("", machine.LevelOne);
    }

    [Fact]
    public void MemorySurvivesARestart()
    {
        var machine = Started();
        machine.Press([Key.D4, Key.D2, Key.Enter]);
        machine.Wait(2);
        Storage.Save(machine.Processor, romVersion: "R");

        var rom = Storage.LoadROM();
        Assert.NotNull(rom);
        var memory = Storage.LoadMemory(rom);
        Assert.NotNull(memory);
        var restored = new Machine(new Saturn(new Hardware(rom, memory.Hardware), memory.Processor), rom);
        restored.Press([Key.D1, Key.Add]);
        restored.Wait(2);
        Assert.Equal("43", restored.LevelOne);
    }

    /// <summary>Time asleep is skipped, which must leave the clock where counting every tick would.</summary>
    [Fact]
    public void ClockKeepsTimeThroughALongSleep()
    {
        var machine = Started();
        var hardware = machine.Processor.Hardware;
        var timer = hardware.State.Timer2;
        machine.Processor.Run(10 * Hardware.CyclesPerTick);
        Assert.Equal(10u, unchecked(timer - hardware.State.Timer2));

        var start = Stopwatch.StartNew();
        machine.Processor.Run(8 * 3600 * Hardware.ClockRate);
        Assert.True(start.Elapsed.TotalSeconds < 10);
        machine.Press([Key.On, Key.On, Key.D6, Key.Enter, Key.D7, Key.Multiply]);
        machine.Wait(2);
        Assert.Equal("42", machine.LevelOne);
    }

    [Fact]
    public void RejectsOtherFiles()
    {
        Assert.Throws<ROM.Problem>(() => new ROM(new byte[100]));
        Assert.Throws<ROM.Problem>(() => new ROM(new byte[ROM.Size]));
    }
}
