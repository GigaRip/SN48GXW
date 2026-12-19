// -----------------------------------------------------------------------------
// Copyright © 2026 GigaRip LLC.
//
// Licensed under the MIT License or the Apache License, Version 2.0, at your
// option. See LICENSE-MIT and LICENSE-APACHE in the repository root.
//
// SPDX-License-Identifier: MIT OR Apache-2.0
// -----------------------------------------------------------------------------

using System.Diagnostics;
using System.Globalization;
using System.Text.Json.Nodes;

namespace SN48GX.Engine.Tests;

/// <summary>
/// What should do no harm: damaged files, long sleeps, mashed keys and a full memory. The
/// Swift's test of keys typed on the Mac's keyboard needs a window, and is with the app's tests.
/// </summary>
[Collection(StorageCollection.Name)]
public class RoughTests : IDisposable
{
    private readonly string folder;
    private string MemoryFile => Path.Combine(folder, "memory.json");
    private string DamagedFile => Path.Combine(folder, "memory-damaged.json");
    /// <summary>The app's own limit on work in a single frame.</summary>
    private const long AwakeLimit = Hardware.ClockRate / 4;

    public RoughTests()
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

    private static Machine Started()
    {
        var rom = BuiltIn;
        var machine = new Machine(new Saturn(new Hardware(rom)), rom);
        machine.Wait(2);
        machine.Press([Key.F]);
        machine.Wait(2);
        return machine;
    }

    private static Machine? Reopened()
    {
        var rom = BuiltIn;
        if (Storage.LoadMemory(rom) is not { } memory) return null;
        return new Machine(new Saturn(new Hardware(rom, memory.Hardware), memory.Processor), rom);
    }

    private static void Run(string text, Machine machine)
    {
        machine.Press([.. Machine.Keys(text), Key.Enter]);
        machine.Settle();
    }

    // MARK: - Files

    [Fact]
    public void DamagedMemoryIsMovedAside()
    {
        var machine = Started();
        Storage.Save(machine.Processor, romVersion: "R");
        var good = File.ReadAllBytes(MemoryFile);
        Assert.NotNull(JsonNode.Parse(good) as JsonObject);

        byte[] Changed(string part, string name, JsonNode value)
        {
            var tree = JsonNode.Parse(good)!.AsObject();
            if (part.Length == 0)
            {
                tree[name] = value;
            }
            else
            {
                var inner = tree[part] as JsonObject;
                Assert.NotNull(inner);
                Assert.True(inner[name] != null, name);
                inner[name] = value;
            }
            return System.Text.Encoding.UTF8.GetBytes(tree.ToJsonString());
        }

        static JsonArray Numbers(IEnumerable<int> numbers) => new([.. numbers.Select(number => (JsonNode)number)]);

        var files = new List<byte[]> { Array.Empty<byte>(), good[..(good.Length / 2)], new byte[good.Length] };
        foreach (var (part, name, value) in new (string, string, JsonNode)[]
        {
            ("processor", "pc", 1 << 20), ("processor", "d0", -1), ("processor", "p", 16), ("processor", "status", -1),
            ("processor", "working", Numbers([1, 2, 3])), ("processor", "scratch", Numbers([])), ("processor", "returnStack", Numbers([])),
            ("hardware", "registers", Numbers([0])), ("hardware", "registers", Numbers(Enumerable.Repeat(16, 64))),
            ("hardware", "devices", Numbers([])), ("hardware", "timer1", -1), ("hardware", "crc", 1 << 16),
            ("", "ram", Convert.ToBase64String(new byte[10])),
            ("", "ram", Convert.ToBase64String(Enumerable.Repeat((byte)16, Hardware.RamSize).ToArray())),
        })
        {
            files.Add(Changed(part, name, value));
        }
        for (var index = 0; index < files.Count; index++)
        {
            var file = files[index];
            File.WriteAllBytes(MemoryFile, file);
            Assert.True(Reopened() == null, $"{index}");
            Assert.False(File.Exists(MemoryFile), $"{index}");
            Assert.True(File.ReadAllBytes(DamagedFile).AsSpan().SequenceEqual(file), $"{index}");
        }
        File.WriteAllBytes(MemoryFile, good);
        Assert.NotNull(Reopened());
    }

    // MARK: - Time

    /// <summary>Time away is made up in one go. HP's clock must come out right whatever it was doing.</summary>
    [Fact]
    public void ClockIsRightAfterTimeAway()
    {
        const string showClock = "40"; // Then the sign and SF, for the flag that shows the clock.
        (string, Action<Machine>)[] cases =
        [
            ("idle", _ => { }),
            ("showing the clock", machine => machine.Press([.. Machine.Keys(showClock), Key.ChangeSign, .. Machine.Keys(" SF"), Key.Enter])),
            ("busy", machine => machine.Press([.. Machine.Keys("« DO UNTIL 0 END » EVAL"), Key.Enter])),
            ("alarm", machine => machine.Press([.. Machine.Keys("TIME .01 HMS+ STOALARM DROP"), Key.Enter])),
        ];
        foreach (var (name, prepare) in cases)
        {
            foreach (var hours in new[] { 1, 100 })
            {
                var machine = Started();
                Run("TICKS 'T' STO", machine);
                prepare(machine);
                machine.Wait(2);
                var began = Stopwatch.StartNew();
                machine.Processor.Run(hours * 3600 * Hardware.ClockRate, awakeLimit: AwakeLimit);
                Assert.True(began.Elapsed.TotalSeconds < 10, name);
                machine.Press([Key.On]);
                machine.Wait(10);
                Run("TICKS T - B→R 8192 /", machine);
                Assert.True(
                    double.TryParse(machine.LevelOne, NumberStyles.Float, CultureInfo.InvariantCulture, out var clock),
                    $"{name} {machine.LevelOne}");
                // The keys take up to half a minute more.
                Assert.True(Math.Abs(clock - (hours * 3600 + 15)) <= 15, $"{name} {hours}: {clock}");
            }
        }
    }

    // MARK: - Keys

    /// <summary>Random keys, several at once, with the calculator saved and reopened along the way.</summary>
    [Fact]
    public void SurvivesMashedKeys()
    {
        var random = new SeededGenerator(48);
        for (var round = 0; round < 5; round++)
        {
            var machine = Started();
            var down = new HashSet<Key>();
            for (var count = 1; count <= 1000; count++)
            {
                var key = KeyExtensions.AllCases[(int)random.Next((ulong)KeyExtensions.AllCases.Count)];
                if (down.Remove(key))
                {
                    machine.Set(key, down: false);
                }
                else
                {
                    machine.Set(key, down: true);
                    down.Add(key);
                }
                machine.Wait(random.NextDouble(0, 0.2));
                if (count % 100 == 0)
                {
                    Storage.Save(machine.Processor, romVersion: "R");
                    var again = Reopened();
                    Assert.NotNull(again);
                    Assert.Equal(machine.Processor.State, again.Processor.State);
                    Assert.Equal(machine.Processor.Hardware.State, again.Processor.Hardware.State);
                    machine = again;
                    down = [];
                }
            }
            Assert.Null(machine.Processor.UnknownInstruction);
            // ON, A and F together clear everything, whatever state it is in.
            machine.Press([Key.On]);
            machine.Wait(1);
            foreach (var (key, isDown) in new[] { (Key.On, true), (Key.A, true), (Key.F, true), (Key.F, false), (Key.A, false), (Key.On, false) })
            {
                machine.Set(key, down: isDown);
                machine.Wait(0.15);
            }
            machine.Wait(3);
            machine.Press([Key.F]);
            machine.Wait(3);
            machine.Press([Key.D3, Key.D5, Key.D5, Key.Enter, Key.D1, Key.D1, Key.D3, Key.Divide]);
            machine.Settle();
            Assert.Equal("3.14159292035", machine.LevelOne);
        }
    }

    // MARK: - Memory

    [Fact]
    public void RecoversFromAFullMemory()
    {
        var machine = Started();
        Run("« \"ABCDEFGH\" DO DUP + UNTIL 0 END »", machine);
        machine.Press([Key.Eval]);
        machine.Settle();
        Assert.True(machine.SecondMessage == "Insufficient Memory", machine.SecondMessage);
        machine.Press([Key.On]);
        Run("CLEAR", machine);
        Run("6 7 *", machine);
        Assert.Equal("42", machine.LevelOne);
    }

    /// <summary>
    /// The same keys every time. The numbers are drawn from it in the way of Swift's standard
    /// library, as near as can be told from here, so that the keys are the Swift test's too.
    /// </summary>
    private sealed class SeededGenerator(ulong state)
    {
        private ulong state = state;

        public ulong Next()
        {
            state ^= state << 13;
            state ^= state >> 7;
            state ^= state << 17;
            return state;
        }

        /// <summary>A whole number below the bound, each as likely as the next.</summary>
        public ulong Next(ulong upperBound)
        {
            var high = Math.BigMul(Next(), upperBound, out var low);
            if (low < upperBound)
            {
                var least = unchecked(0 - upperBound) % upperBound;
                while (low < least) high = Math.BigMul(Next(), upperBound, out low);
            }
            return high;
        }

        /// <summary>A number in a range that includes both of its ends.</summary>
        public double NextDouble(double lower, double upper)
        {
            const ulong most = 1UL << 53;
            var drawn = Next(most + 1);
            if (drawn == most) return upper;
            return (upper - lower) * (drawn * (1.0 / most)) + lower;
        }
    }
}
