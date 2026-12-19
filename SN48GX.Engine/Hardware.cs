// -----------------------------------------------------------------------------
// Copyright © 2026 GigaRip LLC.
//
// Licensed under the MIT License or the Apache License, Version 2.0, at your
// option. See LICENSE-MIT and LICENSE-APACHE in the repository root.
//
// SPDX-License-Identifier: MIT OR Apache-2.0
// -----------------------------------------------------------------------------

using System.Text.Json;
using System.Text.Json.Serialization;

namespace SN48GX.Engine;

/// <summary>
/// What the hardware remembers. In the Swift this is the value type <c>Hardware.State</c>.
/// Here it is a class, so <see cref="Copy"/> takes the snapshot that an assignment takes there,
/// and equality is by what it holds.
/// </summary>
public sealed class HardwareState : IEquatable<HardwareState>
{
    /// <summary>The RAM and the cards are left out of a saved file, as they are saved far more compactly by themselves.</summary>
    [JsonIgnore]
    public byte[] Ram = new byte[Hardware.RamSize];
    /// <summary>The memory card in port 1, if there is one.</summary>
    [JsonIgnore]
    public byte[]? Card { get; internal set; }
    /// <summary>The 4 MB card in port 2, if there is one.</summary>
    [JsonIgnore]
    public byte[]? BigCard { get; internal set; }
    /// <summary>
    /// Where the bank switch was last touched, which says what part of that card is showing.
    /// Missing from files saved before there was such a card.
    /// </summary>
    [JsonInclude]
    public int? BankAddress { get; internal set; }
    [JsonConverter(typeof(NibblesConverter))]
    public byte[] Registers = new byte[64];
    public Hardware.Device[] Devices = Hardware.Device.Unconfigured;
    public int Crc;
    public int Timer1;
    public uint Timer2;

    /// <summary>Puts back what was saved apart from the rest.</summary>
    public void Restore(byte[] ram, byte[]? card, byte[]? bigCard)
    {
        Ram = ram;
        Card = card;
        BigCard = bigCard;
    }

    /// <summary>False for what no machine could hold, as when read from a damaged file.</summary>
    public bool IsPossible
    {
        get
        {
            if (Ram == null || Registers == null || Devices == null) return false;
            return Ram.Length == Hardware.RamSize && AreNibbles(Ram) && AreNibbles(Registers) && Registers.Length == 64
                && Devices.Select(device => device.Identity).SequenceEqual(Hardware.Device.Unconfigured.Select(device => device.Identity))
                && Devices.All(device => device.IsPossible)
                && Crc is >= 0 and <= 0xFFFF && Timer1 is >= 0 and <= 0xF
                && (Card == null || (Card.Length == Hardware.RamSize && AreNibbles(Card)))
                && (BigCard == null || BigCard.Length == Hardware.BigCardSize)
                && (BankAddress == null || BankAddress is >= 0 and < Hardware.PageSize);

            static bool AreNibbles(ReadOnlySpan<byte> memory) => !memory.ContainsAnyExceptInRange((byte)0, (byte)15);
        }
    }

    public HardwareState Copy()
    {
        var copy = (HardwareState)MemberwiseClone();
        copy.Ram = [.. Ram];
        copy.Card = Card == null ? null : [.. Card];
        copy.BigCard = BigCard == null ? null : [.. BigCard];
        copy.Registers = [.. Registers];
        copy.Devices = [.. Devices];
        return copy;
    }

    public bool Equals(HardwareState? other) =>
        other != null && Same(Ram, other.Ram) && Same(Card, other.Card) && Same(BigCard, other.BigCard)
        && BankAddress == other.BankAddress && Same(Registers, other.Registers) && Devices.AsSpan().SequenceEqual(other.Devices)
        && Crc == other.Crc && Timer1 == other.Timer1 && Timer2 == other.Timer2;

    private static bool Same(byte[]? one, byte[]? other) =>
        one == null || other == null ? one == other : one.AsSpan().SequenceEqual(other);

    public override bool Equals(object? other) => Equals(other as HardwareState);
    public override int GetHashCode() => HashCode.Combine(Crc, Timer1, Timer2, BankAddress);

    /// <summary>
    /// The registers as a list of their nibbles, as the Swift saves them. Left alone, a byte
    /// array would be written as one Base64 string.
    /// </summary>
    private sealed class NibblesConverter : JsonConverter<byte[]>
    {
        public override byte[] Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
        {
            if (reader.TokenType != JsonTokenType.StartArray) throw new JsonException();
            var nibbles = new List<byte>();
            while (reader.Read() && reader.TokenType != JsonTokenType.EndArray) nibbles.Add(reader.GetByte());
            return [.. nibbles];
        }

        public override void Write(Utf8JsonWriter writer, byte[] value, JsonSerializerOptions options)
        {
            writer.WriteStartArray();
            foreach (var nibble in value) writer.WriteNumberValue(nibble);
            writer.WriteEndArray();
        }
    }
}

/// <summary>The indicators along the top of the display.</summary>
[Flags]
public enum Annunciators
{
    None = 0,
    LeftShift = 1,
    RightShift = 2,
    Alpha = 4,
    Alert = 8,
    Busy = 16,
    Transmitting = 32,
}

/// <summary>
/// Everything on the HP 48GX's bus: the ROM, 128K of RAM, any memory cards, and
/// the chip that looks after the display, the timers and the keyboard. Every address names a nibble.
/// </summary>
public sealed class Hardware
{
    /// <summary>A chip that the ROM gives a place in memory as it starts.</summary>
    public struct Device : IEquatable<Device>
    {
        public int Identity { get; init; }
        /// <summary>The chip of registers is told only where to go. The rest are told their size first.</summary>
        public int Steps { get; init; }
        public int StepsLeft;
        public int Mask;
        public int Base;

        public readonly bool IsPlaced => StepsLeft == 0;
        internal readonly bool IsPossible =>
            Steps == (Identity == 0x19 ? 1 : 2) && StepsLeft >= 0 && StepsLeft <= Steps
            && Mask is >= 0 and <= 0xFFFFF && Base is >= 0 and <= 0xFFFFF;

        private Device(int identity, int steps)
        {
            Identity = identity;
            Steps = steps;
            StepsLeft = steps;
        }

        public readonly bool Contains(int address) => IsPlaced && (address & Mask) == Base;

        /// <summary>In the order they are configured: registers, RAM, bank switch, port 1 and port 2.</summary>
        public static Device[] Unconfigured =>
        [
            new Device(0x19, 1), new Device(0x03, 2),
            new Device(0x05, 2), new Device(0x07, 2),
            new Device(0x01, 2),
        ];

        public readonly bool Equals(Device other) =>
            Identity == other.Identity && Steps == other.Steps && StepsLeft == other.StepsLeft && Mask == other.Mask && Base == other.Base;

        public override readonly bool Equals(object? other) => other is Device device && Equals(device);
        public override readonly int GetHashCode() => HashCode.Combine(Identity, Steps, StepsLeft, Mask, Base);
        public static bool operator ==(Device one, Device other) => one.Equals(other);
        public static bool operator !=(Device one, Device other) => !one.Equals(other);
    }

    private static class Register
    {
        public const int BitOffset = 0x00, Crc = 0x04, Annunciators = 0x0B, CardControl = 0x0E, CardStatus = 0x0F;
        public const int Requests = 0x19;
        public const int DisplayStart = 0x20, LineOffset = 0x25, LineCount = 0x28;
        public const int Timer1Control = 0x2E, Timer2Control = 0x2F, MenuStart = 0x30;
        public const int Timer1 = 0x37, Timer2 = 0x38;
    }

    public const int RamSize = 0x40000;
    /// <summary>Thirty-two banks of 128K, seen one at a time.</summary>
    public const int BigCardSize = 32 * RamSize;
    public const int OnLine = 0x8000;
    /// <summary>
    /// The processor's clock, and how many of its cycles pass between counts of timer 2. These
    /// are 64-bit, as Swift's Int is, so that hours of cycles can be worked out from them.
    /// </summary>
    public const long ClockRate = 3_932_160;
    public const long CyclesPerTick = ClockRate / 8192;

    internal const int PageSize = 0x1000;

    private enum PageKind : byte { Empty, Rom, Ram, Card, BigCard }

    /// <summary>What a 4K page shows: which memory, and where in it the page starts.</summary>
    private struct Page
    {
        public byte[]? Memory;
        public int Start;
        public PageKind Kind;
    }

    /// <summary>Where HP's ROM keeps the address that its memory ends at, and what that is without a card.</summary>
    private const int MemoryEndStart = 0x7E8, MemoryEndEnd = 0x7ED;
    private const int OwnMemoryEnd = 0xC0000;

    private readonly HardwareState state;
    private readonly byte[] rom;
    private readonly Page[] pages = new Page[256];
    private int registerBase = -1;
    private int bankSwitchPage = -1;
    private readonly int[] keyRows = new int[9];
    private bool onIsDown;
    private long ticks;

    /// <summary>
    /// What the hardware remembers. This is the state itself and not a copy of it, and is for
    /// reading only: the hardware keeps track of where its memory is. <see cref="HardwareState.Copy"/>
    /// takes a snapshot.
    /// </summary>
    public HardwareState State => state;

    /// <summary>Whether the card in port 2 has been written to since it was last saved.</summary>
    public bool BigCardIsUnsaved { get; private set; }

    public long NextTick { get; private set; } = CyclesPerTick;
    public bool TimerInterrupt { get; private set; }
    public bool TimerWake { get; private set; }
    /// <summary>Raised when the ROM interrupts itself, and lowered by the processor once it has seen it.</summary>
    public bool SoftwareInterrupt;
    /// <summary>Raised when the ROM asks for it to look as if a card has been pulled out.</summary>
    public bool ModulePulled;

    /// <summary>The state is copied, so the one given can go on being used for something else.</summary>
    public Hardware(ROM rom, HardwareState? state = null) : this(rom.Nibbles, state ?? new HardwareState()) { }

    public Hardware Copy()
    {
        var copy = new Hardware(rom, state);
        copy.BigCardIsUnsaved = BigCardIsUnsaved;
        return copy;
    }

    private Hardware(byte[] rom, HardwareState state)
    {
        this.rom = rom;
        this.state = state.Copy();
        MapPages();
        UpdateTimerRequests();
    }

    // MARK: - The cards

    public bool HasCard => state.Card != null;
    public bool HasBigCard => state.BigCard != null;

    /// <summary>Whether the card counts as ordinary memory, rather than as a port of its own.</summary>
    public bool CardIsMerged
    {
        get
        {
            if (!HasCard) return false;
            var end = 0;
            for (var index = MemoryEndEnd - 1; index >= MemoryEndStart; index--) end = end << 4 | state.Ram[index];
            return end > OwnMemoryEnd;
        }
    }

    /// <summary>
    /// Puts a blank 128K card in port 1, or takes out the one there. HP says to do so only
    /// with the calculator off.
    /// </summary>
    public void SetCard(bool isIn)
    {
        state.Card = isIn ? new byte[RamSize] : null;
        MapPages();
    }

    /// <summary>
    /// Puts a 4 MB card in port 2 with what it holds already, or takes out the one there. The
    /// contents are copied.
    /// </summary>
    public void SetBigCard(byte[]? contents)
    {
        if (contents != null && contents.Length != BigCardSize) throw new ArgumentException("A 4 MB card is exactly that.", nameof(contents));
        state.BigCard = contents == null ? null : [.. contents];
        BigCardIsUnsaved = false;
        MapPages();
    }

    public void BigCardWasSaved() => BigCardIsUnsaved = false;

    /// <summary>For a card put back from a copy, which may not be what was saved last.</summary>
    public void BigCardMayHaveChanged() => BigCardIsUnsaved = state.BigCard != null;

    /// <summary>
    /// The card's bank is chosen by the address the ROM touches here, whatever it reads or
    /// writes. Bit 6 is clear to put the card away, and show the ROM that shares its place.
    /// </summary>
    private void SwitchBank(int address)
    {
        // The lowest bit does nothing, and the ROM touches two nibbles at a time.
        address &= 0x7E;
        if (address == state.BankAddress) return;
        state.BankAddress = address;
        if (HasBigCard) MapPages();
    }

    // MARK: - Memory

    /// <summary>
    /// Works out what each 4K page shows. The registers are smaller than a page, so they
    /// are looked for separately.
    /// </summary>
    private void MapPages()
    {
        var devices = state.Devices;
        registerBase = devices[0].IsPlaced ? devices[0].Base : -1;
        // Without this bit the upper half of the ROM can't be seen, and the lower is repeated.
        var wholeROM = (state.Registers[Register.LineCount + 1] & 8) != 0;
        bankSwitchPage = devices[2].IsPlaced ? devices[2].Base / PageSize : -1;
        var bankAddress = state.BankAddress ?? 0;
        for (var index = 0; index < pages.Length; index++)
        {
            var address = index * PageSize;
            var romPage = new Page { Memory = rom, Start = wholeROM ? address : address & 0x7FFFF, Kind = PageKind.Rom };
            if (devices[1].Contains(address))
            {
                pages[index] = new Page { Memory = state.Ram, Start = address & (RamSize - 1), Kind = PageKind.Ram };
            }
            else if (HasCard && devices[3].Contains(address))
            {
                pages[index] = new Page { Memory = state.Card, Start = address & (RamSize - 1), Kind = PageKind.Card };
            }
            else if (HasBigCard && devices[4].Contains(address) && !devices[2].Contains(address))
            {
                var bank = bankAddress >> 1 & 31;
                pages[index] = (bankAddress & 0x40) != 0
                    ? new Page { Memory = state.BigCard, Start = bank * RamSize | address & (RamSize - 1), Kind = PageKind.BigCard }
                    : romPage;
            }
            else if (devices[2].Contains(address) || devices[3].Contains(address) || devices[4].Contains(address))
            {
                // An empty port, or the bank switch, which has nothing to read.
                pages[index] = default;
            }
            else
            {
                pages[index] = romPage;
            }
        }
    }

    /// <summary>Reads without the side effects of a data read, as for instructions and the display.</summary>
    public byte Peek(int address)
    {
        if ((address & ~63) == registerBase) return state.Registers[address & 63];
        ref readonly var page = ref pages[address >> 12];
        var memory = page.Memory;
        return memory == null ? (byte)0 : memory[page.Start | address & 0xFFF];
    }

    public byte Read(int address, long cycles)
    {
        if ((address & ~63) == registerBase) return ReadRegister(address & 63, cycles);
        if (address >> 12 == bankSwitchPage) SwitchBank(address);
        var nibble = Peek(address);
        // The chip keeps a running check of everything read, which the ROM uses to test itself.
        state.Crc = (state.Crc >> 4) ^ (((state.Crc ^ nibble) & 0xF) * 0x1081);
        return nibble;
    }

    public void Write(int address, byte nibble)
    {
        if ((address & ~63) == registerBase)
        {
            WriteRegister(address & 63, nibble);
            return;
        }
        if (address >> 12 == bankSwitchPage) SwitchBank(address);
        ref readonly var page = ref pages[address >> 12];
        switch (page.Kind)
        {
            case PageKind.Ram:
            case PageKind.Card:
                page.Memory![page.Start | address & 0xFFF] = nibble;
                break;
            case PageKind.BigCard:
                page.Memory![page.Start | address & 0xFFF] = nibble;
                BigCardIsUnsaved = true;
                break;
            case PageKind.Rom:
            case PageKind.Empty:
                break;
        }
    }

    // MARK: - Configuration

    public void Configure(int value)
    {
        var devices = state.Devices;
        var index = Array.FindIndex(devices, device => !device.IsPlaced);
        if (index < 0) return;
        if (devices[index].Steps == 1)
        {
            devices[index].Mask = 0xFFFC0;
            devices[index].Base = value & 0xFFFC0;
        }
        else if (devices[index].StepsLeft == 2)
        {
            devices[index].Mask = value & 0xFF000;
        }
        else
        {
            devices[index].Base = value & devices[index].Mask;
        }
        devices[index].StepsLeft -= 1;
        MapPages();
    }

    public void Unconfigure(int address)
    {
        var devices = state.Devices;
        var index = Array.FindIndex(devices, device => device.Contains(address));
        if (index < 0) return;
        devices[index].StepsLeft = devices[index].Steps;
        MapPages();
    }

    public void ResetConfiguration()
    {
        state.Devices = Device.Unconfigured;
        MapPages();
    }

    /// <summary>What the next chip to be configured says it is, or zero once all have a place.</summary>
    public int Identify()
    {
        var devices = state.Devices;
        var index = Array.FindIndex(devices, device => !device.IsPlaced);
        if (index < 0) return 0;
        var device = devices[index];
        // Once told its size, a chip answers with the second half of its identity.
        return device.StepsLeft == device.Steps ? device.Identity : (0xF0 | device.Identity) + 1;
    }

    // MARK: - Registers

    private int RegisterValue(int start, int nibbles)
    {
        var value = 0;
        for (var index = 0; index < nibbles; index++) value |= state.Registers[start + index] << (index * 4);
        return value;
    }

    private byte ReadRegister(int index, long cycles)
    {
        switch (index)
        {
            case >= Register.Crc and < Register.Crc + 4:
                return (byte)(state.Crc >> ((index - Register.Crc) * 4) & 0xF);
            case Register.CardStatus:
                // For each port, one bit for a card in it, and one for its being writable.
                return (byte)((HasCard ? 0b1010 : 0) | (HasBigCard ? 0b0101 : 0));
            case 0x08 or 0x11 or 0x12 or 0x14 or 0x15 or 0x18:
                // Good batteries, and nothing on the serial port.
                return 0;
            case Register.Requests:
                return (byte)(AnyKeyDown ? 8 : 0);
            case Register.LineCount or Register.LineCount + 1:
            {
                // The line being drawn, counting down from 63 sixty-four times a second.
                var line = (int)(63 - cycles / (ClockRate / 4096) % 64);
                return index == Register.LineCount
                    ? (byte)(line & 0xF) : (byte)((byte)(line >> 4) | state.Registers[index] & 0xC);
            }
            case Register.Timer1Control:
                return (byte)(state.Registers[index] & 7 | (Timer1Asks ? 8 : 0));
            case Register.Timer2Control:
                return (byte)(state.Registers[index] & 7 | (Timer2Asks ? 8 : 0));
            case Register.Timer1:
                return (byte)state.Timer1;
            case >= Register.Timer2:
                return (byte)(state.Timer2 >> ((index - Register.Timer2) * 4) & 0xF);
            default:
                return state.Registers[index];
        }
    }

    private void WriteRegister(int index, byte nibble)
    {
        state.Registers[index] = nibble;
        switch (index)
        {
            case >= Register.Crc and < Register.Crc + 4:
            {
                var shift = (index - Register.Crc) * 4;
                state.Crc = state.Crc & ~(0xF << shift) | nibble << shift;
                break;
            }
            case Register.CardControl:
                if ((nibble & 1) != 0) SoftwareInterrupt = true;
                if ((nibble & 2) != 0) ModulePulled = true;
                break;
            case Register.LineCount + 1:
                MapPages();
                break;
            case Register.Timer1:
                state.Timer1 = nibble;
                UpdateTimerRequests();
                break;
            case >= Register.Timer2:
            {
                var shift = (index - Register.Timer2) * 4;
                state.Timer2 = state.Timer2 & ~(0xFu << shift) | (uint)nibble << shift;
                UpdateTimerRequests();
                break;
            }
            case Register.Timer1Control or Register.Timer2Control:
                UpdateTimerRequests();
                break;
            default:
                break;
        }
    }

    // MARK: - Timers

    private bool Timer1Asks => (state.Timer1 & 8) != 0 && (state.Registers[Register.Timer1Control] & 6) != 0;

    private bool Timer2Asks => state.Timer2 >> 31 != 0 && (state.Registers[Register.Timer2Control] & 6) != 0;

    /// <summary>A timer asks for attention for as long as its top bit is set.</summary>
    private void UpdateTimerRequests()
    {
        var first = Timer1Asks ? state.Registers[Register.Timer1Control] : 0;
        var second = Timer2Asks ? state.Registers[Register.Timer2Control] : 0;
        TimerInterrupt = ((first | second) & 2) != 0;
        TimerWake = ((first | second) & 4) != 0;
    }

    /// <summary>One count of timer 2, at 8192 Hz. Timer 1 counts at 16 Hz.</summary>
    public void Tick()
    {
        NextTick += CyclesPerTick;
        ticks += 1;
        if ((state.Registers[Register.Timer2Control] & 1) != 0) state.Timer2 = unchecked(state.Timer2 - 1);
        if (ticks % 512 == 0) state.Timer1 = (state.Timer1 - 1) & 0xF;
        UpdateTimerRequests();
    }

    /// <summary>
    /// Lets time pass up to the next tick that could matter to a sleeping processor, but
    /// not beyond <paramref name="end"/>, and returns the time reached.
    /// </summary>
    public long Sleep(long end)
    {
        var tick2 = (state.Registers[Register.Timer2Control] & 1) != 0 && state.Timer2 >> 31 == 0;
        var count = (end - NextTick) / CyclesPerTick;
        if (tick2) count = Math.Min(count, state.Timer2);
        // Timer 1 is only ever a sixteenth of a second from its next count.
        if ((state.Registers[Register.Timer1Control] & 6) != 0) count = Math.Min(count, 511 - ticks % 512);
        Advance(count);
        return Math.Min(end, NextTick);
    }

    /// <summary>
    /// Lets time pass for a busy processor that is being held still, up to the next time that
    /// timer 2 runs out, and returns the time reached. If it already has, as while an alarm
    /// sounds, the ROM must be left to deal with it. Going past the timer leaves it negative,
    /// which the ROM reads as late. It can be told of just under three days like that.
    /// </summary>
    public long Skip(long end, bool pastTimer)
    {
        var count = (end - NextTick) / CyclesPerTick;
        if ((state.Registers[Register.Timer2Control] & 1) != 0)
        {
            long left = unchecked((int)state.Timer2);
            var latest = int.MinValue + 3600L * 8192;
            count = Math.Min(count, pastTimer ? left - latest : left);
        }
        Advance(count);
        return Math.Min(end, NextTick);
    }

    /// <summary>Puts the clock back, after time has been let run that was not really there.</summary>
    public void RewindClock(long cycles)
    {
        var counts = (uint)(cycles / CyclesPerTick);
        state.Timer2 = unchecked(state.Timer2 + counts);
    }

    private void Advance(long count)
    {
        if (count <= 0) return;
        NextTick += count * CyclesPerTick;
        var counts = (ticks + count) / 512 - ticks / 512;
        ticks += count;
        state.Timer1 = (int)((state.Timer1 - counts) & 0xF);
        if ((state.Registers[Register.Timer2Control] & 1) != 0) state.Timer2 = unchecked(state.Timer2 - (uint)count);
        UpdateTimerRequests();
    }

    // MARK: - Keyboard

    private bool AnyKeyDown
    {
        get
        {
            if (onIsDown) return true;
            foreach (var keys in keyRows) if (keys != 0) return true;
            return false;
        }
    }

    public void SetKey(Key key, bool down)
    {
        if (key.Wire() is not { } wire)
        {
            onIsDown = down;
            return;
        }
        if (down) keyRows[wire.Row] |= 1 << wire.Line; else keyRows[wire.Row] &= ~(1 << wire.Line);
    }

    /// <summary>What the keyboard answers when the given rows are driven. ON has a line of its own.</summary>
    public int KeyLines(int @out)
    {
        var lines = onIsDown ? OnLine : 0;
        for (var row = 0; row < keyRows.Length; row++)
        {
            if ((@out & 1 << row) != 0) lines |= keyRows[row];
        }
        return lines;
    }

    // MARK: - Display

    public bool IsOn => (RegisterValue(Register.BitOffset, 1) & 8) != 0;

    public Annunciators Annunciators
    {
        get
        {
            var value = RegisterValue(Register.Annunciators, 2);
            return (value & 0x80) == 0 ? Annunciators.None : (Annunciators)(value & 0x3F);
        }
    }

    /// <summary>The pixels now showing: the main area, then the menu, each read from its own address.</summary>
    public Bitmap Screen
    {
        get
        {
            var bitmap = new Bitmap();
            var control = RegisterValue(Register.BitOffset, 1);
            if (!IsOn) return bitmap;
            var offset = control & 7;
            var menuLine = (RegisterValue(Register.LineCount, 2) & 0x3F) + 1;
            // Signed, twelve bits.
            var extra = (RegisterValue(Register.LineOffset, 3) ^ 0x800) - 0x800;
            var stride = 34 + (extra & ~1) + ((offset & 4) != 0 ? 2 : 0);
            var main = RegisterValue(Register.DisplayStart, 5) & ~1;
            var menu = RegisterValue(Register.MenuStart, 5) & ~1;
            for (var y = 0; y < Bitmap.Height; y++)
            {
                var inMain = y < menuLine || menuLine == 1;
                var start = inMain ? main + y * stride : menu + (y - menuLine) * 34;
                var shift = inMain ? offset : 0;
                for (var x = 0; x < Bitmap.Width; x++)
                {
                    var bit = x + shift;
                    if ((Peek((start + bit / 4) & 0xFFFFF) >> (bit % 4) & 1) != 0) bitmap[x, y] = true;
                }
            }
            return bitmap;
        }
    }
}
