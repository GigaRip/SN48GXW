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
/// Everything the processor remembers, so it can be saved between launches. In the Swift this
/// is the value type <c>Saturn.State</c>. Here it is a class, so <see cref="Copy"/> takes the
/// snapshot that an assignment takes there, and equality is by what it holds.
/// </summary>
public sealed class SaturnState : IEquatable<SaturnState>
{
    /// <summary>A, B, C and D.</summary>
    public ulong[] Working = [0, 0, 0, 0];
    /// <summary>R0 to R4.</summary>
    public ulong[] Scratch = [0, 0, 0, 0, 0];
    public int D0;
    public int D1;
    public int Pc;
    public int[] ReturnStack = new int[8];
    public int P;
    public int Status;
    /// <summary>XM, SB, SR and MP, from bit 0.</summary>
    public int HardwareStatus;
    public bool Carry;
    public bool Decimal;
    public int Out;
    /// <summary>Cleared while an interrupt is being serviced, until RTI.</summary>
    public bool InterruptsReady = true;
    public bool KeyboardInterrupts = true;
    public bool KeyInterruptPending;
    public bool Asleep;

    /// <summary>False for what no processor could hold, as when read from a damaged file.</summary>
    public bool IsPossible
    {
        get
        {
            if (Working == null || Scratch == null || ReturnStack == null) return false;
            return Working.Length == 4 && Scratch.Length == 5 && ReturnStack.Length == 8
                && ReturnStack.All(IsAddress) && IsAddress(D0) && IsAddress(D1) && IsAddress(Pc)
                && P is >= 0 and <= 0xF && Status is >= 0 and <= 0xFFFF
                && HardwareStatus is >= 0 and <= 0xF && Out is >= 0 and <= 0xFFF;

            static bool IsAddress(int address) => address is >= 0 and <= 0xFFFFF;
        }
    }

    public SaturnState Copy()
    {
        var copy = (SaturnState)MemberwiseClone();
        copy.Working = [.. Working];
        copy.Scratch = [.. Scratch];
        copy.ReturnStack = [.. ReturnStack];
        return copy;
    }

    public bool Equals(SaturnState? other) =>
        other != null && Working.AsSpan().SequenceEqual(other.Working) && Scratch.AsSpan().SequenceEqual(other.Scratch)
        && D0 == other.D0 && D1 == other.D1 && Pc == other.Pc && ReturnStack.AsSpan().SequenceEqual(other.ReturnStack)
        && P == other.P && Status == other.Status && HardwareStatus == other.HardwareStatus && Carry == other.Carry
        && Decimal == other.Decimal && Out == other.Out && InterruptsReady == other.InterruptsReady
        && KeyboardInterrupts == other.KeyboardInterrupts && KeyInterruptPending == other.KeyInterruptPending
        && Asleep == other.Asleep;

    public override bool Equals(object? other) => Equals(other as SaturnState);
    public override int GetHashCode() => HashCode.Combine(Pc, D0, D1, P, Status, Out);
}

/// <summary>
/// The Saturn processor: 64-bit registers worked on a nibble at a time, in fields, with
/// 20-bit addresses that each name a nibble.
/// </summary>
public sealed partial class Saturn
{
    /// <summary>A run of nibbles in a register.</summary>
    private readonly struct Field(int start, int count)
    {
        public readonly int Start = start;
        public readonly int Count = count;

        public int Shift => Start * 4;
        public ulong Mask => Count == 16 ? ulong.MaxValue : (1UL << (Count * 4)) - 1;

        public static Field Address => new(0, 5);
        public static Field All => new(0, 16);
    }

    private const int A = 0, B = 1, C = 2, D = 3;
    private const int StickyBit = 2;
    /// <summary>How many times its limit of work a catch-up can hold altogether.</summary>
    private const int LongestCatchUp = 240;

    /// <summary>Destination and source for the sixteen forms of each two-register group.</summary>
    private static readonly (int, int)[] Sums = [(A, B), (B, C), (C, A), (D, C), (A, A), (B, B), (C, C), (D, D), (B, A), (C, B), (A, C), (C, D)];
    private static readonly (int, int)[] Copies = [(A, B), (B, C), (C, A), (D, C), (B, A), (C, B), (A, C), (C, D)];
    private static readonly (int, int)[] Exchanges = [(A, B), (B, C), (A, C), (C, D)];
    private static readonly (int, int)[] Equals_ = [(A, B), (B, C), (A, C), (C, D)];
    private static readonly (int, int)[] Orders = [(A, B), (B, C), (C, A), (D, C)];
    /// <summary>Reversed: the register is taken from its partner.</summary>
    private static readonly (int, int)[] Reversed = [(A, B), (B, C), (C, A), (D, C)];

    private SaturnState state;

    /// <summary>
    /// What the processor remembers. This is the state itself and not a copy of it, so what is
    /// changed here is changed in the processor. <see cref="SaturnState.Copy"/> takes a snapshot.
    /// Setting it takes a copy of what is given.
    /// </summary>
    public SaturnState State
    {
        get => state;
        set => state = value.Copy();
    }

    public Hardware Hardware { get; }
    /// <summary>Clock cycles since the machine was made. Instruction timings are approximate.</summary>
    public long Cycles { get; private set; }
    /// <summary>The address and first nibbles of the last instruction that isn't one, for debugging.</summary>
    public (int Address, int Nibble)? UnknownInstruction { get; private set; }

    /// <summary>The state is copied, so the one given can go on being used for something else.</summary>
    public Saturn(Hardware hardware, SaturnState? state = null)
    {
        Hardware = hardware;
        this.state = state?.Copy() ?? new SaturnState();
    }

    // MARK: - Running

    /// <summary>
    /// Runs for a number of clock cycles, keeping the timers in step. Time asleep is free, so
    /// only a long catch-up that turns out to be real work needs a limit. After <paramref name="awakeLimit"/>
    /// cycles without a sleep the work is held still, and time goes on without it to the next
    /// timer. A catch-up with too many of those in it is cut short in the same way.
    /// </summary>
    public void Run(long cycles, long awakeLimit = long.MaxValue)
    {
        var hardware = Hardware;
        var end = Cycles + cycles;
        long awake = 0, worked = 0;
        while (Cycles < end)
        {
            if (awake >= awakeLimit)
            {
                worked += awake;
                awake = 0;
                var isLast = worked / awakeLimit >= LongestCatchUp;
                Cycles = Math.Max(Cycles, hardware.Skip(end, pastTimer: isLast));
                if (isLast) return;
            }
            if (state.Asleep)
            {
                if (hardware.TimerWake || hardware.TimerInterrupt || state.KeyInterruptPending)
                {
                    state.Asleep = false;
                }
                else
                {
                    Cycles = hardware.Sleep(end);
                    worked += awake;
                    awake = 0;
                    if (worked / awakeLimit >= LongestCatchUp) awake = awakeLimit;
                }
            }
            if (!state.Asleep)
            {
                var start = Cycles;
                Step();
                awake += Cycles - start;
            }
            while (Cycles >= hardware.NextTick) hardware.Tick();
        }
    }

    /// <summary>Tells the processor that the keys have changed.</summary>
    public void KeysChanged(bool pressed)
    {
        var lines = Hardware.KeyLines(state.Out);
        if (!pressed || lines == 0) return;
        state.Asleep = false;
        // ON always interrupts. The others do so only when they are allowed to.
        if ((lines & Hardware.OnLine) != 0 || state.KeyboardInterrupts) state.KeyInterruptPending = true;
    }

    public void Step()
    {
        var hardware = Hardware;
        if (hardware.ModulePulled)
        {
            hardware.ModulePulled = false;
            state.HardwareStatus |= 8;
        }
        // One that the ROM asks for while it is servicing another is lost, not kept.
        var softwareInterrupt = hardware.SoftwareInterrupt;
        hardware.SoftwareInterrupt = false;
        if (state.InterruptsReady && (state.KeyInterruptPending || hardware.TimerInterrupt || softwareInterrupt))
        {
            state.KeyInterruptPending = false;
            state.InterruptsReady = false;
            Push(state.Pc);
            state.Pc = 0xF;
        }
        Cycles += 3;
        Execute();
    }

    // MARK: - Fetching

    private int Fetch()
    {
        var nibble = Hardware.Peek(state.Pc);
        state.Pc = (state.Pc + 1) & 0xFFFFF;
        Cycles += 1;
        return nibble;
    }

    private int Fetch(int count)
    {
        var value = 0;
        for (var index = 0; index < count; index++) value |= Fetch() << (index * 4);
        return value;
    }

    private static int Signed(int value, int nibbles)
    {
        var sign = 1 << (nibbles * 4 - 1);
        return (value ^ sign) - sign;
    }

    private void Jump(int from, int by)
    {
        state.Pc = (from + by) & 0xFFFFF;
    }

    private void Push(int address)
    {
        var stack = state.ReturnStack;
        Array.Copy(stack, 1, stack, 0, stack.Length - 1);
        stack[^1] = address;
    }

    private int Pop()
    {
        var stack = state.ReturnStack;
        var address = stack[^1];
        Array.Copy(stack, 0, stack, 1, stack.Length - 1);
        stack[0] = 0;
        return address;
    }

    /// <summary>Finishes a test: go or return if it is true, and either way leave the answer in carry.</summary>
    private void Branch(bool condition)
    {
        state.Carry = condition;
        var from = state.Pc;
        var offset = Fetch(2);
        if (!condition) return;
        if (offset == 0) state.Pc = Pop(); else Jump(from, Signed(offset, 2));
    }

    // MARK: - Fields

    private Field FieldFor(int code) => code switch
    {
        0 => new Field(state.P, 1),
        1 => new Field(0, state.P + 1),
        2 => new Field(2, 1),
        3 => new Field(0, 3),
        4 => new Field(15, 1),
        5 => new Field(3, 12),
        6 => new Field(0, 2),
        7 => Field.All,
        _ => Field.Address,
    };

    private ulong Get(int register, Field field) => (state.Working[register] >> field.Shift) & field.Mask;

    private void Set(int register, Field field, ulong value)
    {
        state.Working[register] = Merged(state.Working[register], field, value);
    }

    private static ulong Merged(ulong old, Field field, ulong value)
    {
        var mask = field.Mask << field.Shift;
        return (old & ~mask) | ((value << field.Shift) & mask);
    }

    private int AddressC
    {
        get => (int)(state.Working[C] & 0xFFFFF);
        set => Set(C, Field.Address, checked((ulong)value));
    }

    private int AddressA
    {
        get => (int)(state.Working[A] & 0xFFFFF);
        set => Set(A, Field.Address, checked((ulong)value));
    }

    // MARK: - Arithmetic

    private ulong Add(ulong x, ulong y, bool carry, Field field, bool @decimal)
    {
        Cycles += field.Count;
        ulong carried = carry ? 1UL : 0UL;
        if (@decimal)
        {
            ulong result = 0;
            for (var shift = 0; shift < field.Count * 4; shift += 4)
            {
                var digit = (x >> shift & 0xF) + (y >> shift & 0xF) + carried;
                carried = digit >= 10 ? 1UL : 0UL;
                if (carried == 1) digit -= 10;
                result |= (digit & 0xF) << shift;
            }
            state.Carry = carried == 1;
            return result;
        }
        // The Swift adds with addingReportingOverflow, which wraps and says whether it did.
        var partial = unchecked(x + y);
        var first = partial < x;
        var sum = unchecked(partial + carried);
        var second = sum < partial;
        state.Carry = field.Count == 16 ? first || second : sum > field.Mask;
        return sum & field.Mask;
    }

    private ulong Subtract(ulong x, ulong y, bool borrow, Field field, bool @decimal)
    {
        Cycles += field.Count;
        if (@decimal)
        {
            var borrowed = borrow ? 1 : 0;
            ulong result = 0;
            for (var shift = 0; shift < field.Count * 4; shift += 4)
            {
                var digit = (int)(x >> shift & 0xF) - (int)(y >> shift & 0xF) - borrowed;
                borrowed = digit < 0 ? 1 : 0;
                if (borrowed == 1) digit += 10;
                result |= (ulong)(digit & 0xF) << shift;
            }
            state.Carry = borrowed == 1;
            return result;
        }
        state.Carry = x < y || (borrow && x == y);
        return unchecked(x - y - (borrow ? 1UL : 0UL)) & field.Mask;
    }

    /// <summary>The <c>A</c> and <c>C</c> opcode groups: sums and decrements.</summary>
    private void SumGroup(int form, Field field)
    {
        if (form < 12)
        {
            var (to, from) = Sums[form];
            Set(to, field, Add(Get(to, field), Get(from, field), carry: false, field, state.Decimal));
        }
        else
        {
            var register = form - 12;
            Set(register, field, Subtract(Get(register, field), 1, borrow: false, field, state.Decimal));
        }
    }

    /// <summary>The second half of <c>A</c>, and <c>D</c>: clears, copies and exchanges.</summary>
    private void CopyGroup(int form, Field field)
    {
        Cycles += field.Count;
        switch (form)
        {
            case < 4:
                Set(form, field, 0);
                break;
            case < 12:
            {
                var (to, from) = Copies[form - 4];
                Set(to, field, Get(from, field));
                break;
            }
            default:
            {
                var (first, second) = Exchanges[form - 12];
                var held = Get(first, field);
                Set(first, field, Get(second, field));
                Set(second, field, held);
                break;
            }
        }
    }

    /// <summary>The <c>B</c> and <c>E</c> opcode groups: differences and increments.</summary>
    private void DifferenceGroup(int form, Field field)
    {
        var @decimal = state.Decimal;
        switch (form)
        {
            case >= 4 and < 8:
            {
                var register = form - 4;
                Set(register, field, Add(Get(register, field), 1, carry: false, field, @decimal));
                break;
            }
            case >= 12 and < 16:
            {
                // Reversed: the register is taken from its partner.
                var (to, from) = Reversed[form - 12];
                Set(to, field, Subtract(Get(from, field), Get(to, field), borrow: false, field, @decimal));
                break;
            }
            default:
            {
                var (to, from) = Sums[form];
                Set(to, field, Subtract(Get(to, field), Get(from, field), borrow: false, field, @decimal));
                break;
            }
        }
    }

    /// <summary>The second half of <c>B</c>, and <c>F</c>: shifts by a nibble, and complements.</summary>
    private void ShiftGroup(int form, Field field)
    {
        var register = form & 3;
        var value = Get(register, field);
        Cycles += field.Count;
        switch (form >> 2)
        {
            case 0:
                Set(register, field, value << 4);
                break;
            case 1:
                if ((value & 0xF) != 0) state.HardwareStatus |= StickyBit;
                Set(register, field, value >> 4);
                break;
            case 2:
            {
                var result = Subtract(0, value, borrow: false, field, state.Decimal);
                Set(register, field, result);
                state.Carry = value != 0;
                break;
            }
            default:
            {
                // Nines' complement in decimal, ones' complement in hexadecimal.
                var nines = state.Decimal ? 0x9999_9999_9999_9999UL : ulong.MaxValue;
                Set(register, field, Subtract(nines & field.Mask, value, borrow: false, field, state.Decimal));
                state.Carry = false;
                break;
            }
        }
    }

    private void Test(int form, Field field)
    {
        Cycles += field.Count;
        bool result;
        if (form < 8)
        {
            var (x, y) = Equals_[form & 3];
            result = (Get(x, field) == Get(y, field)) == (form < 4);
        }
        else
        {
            result = (Get(form & 3, field) == 0) == (form < 12);
        }
        Branch(result);
    }

    private void Compare(int form, Field field)
    {
        Cycles += field.Count;
        var (first, second) = Orders[form & 3];
        ulong x = Get(first, field), y = Get(second, field);
        var result = (form >> 2) switch
        {
            0 => x > y,
            1 => x < y,
            2 => x >= y,
            _ => x <= y,
        };
        Branch(result);
    }

    // MARK: - Memory

    private void Load(int register, Field field, int from)
    {
        ulong value = 0;
        for (var index = 0; index < field.Count; index++)
        {
            value |= (ulong)Hardware.Read((from + index) & 0xFFFFF, Cycles) << (index * 4);
        }
        Cycles += field.Count * 2;
        Set(register, field, value);
    }

    private void Store(int register, Field field, int to)
    {
        var value = Get(register, field);
        for (var index = 0; index < field.Count; index++)
        {
            Hardware.Write((to + index) & 0xFFFFF, (byte)(value >> (index * 4) & 0xF));
        }
        Cycles += field.Count * 2;
    }

    /// <summary>The forms of <c>14</c> and <c>15</c>: which way, which pointer and which register.</summary>
    private void Transfer(int form, Field field)
    {
        var address = (form & 1) == 0 ? state.D0 : state.D1;
        var register = (form & 4) == 0 ? A : C;
        if ((form & 2) == 0) Store(register, field, address); else Load(register, field, address);
    }

    /// <summary>Loads constants into nibbles from P upwards, wrapping at the top of the register.</summary>
    private void LoadConstant(int register)
    {
        var count = Fetch() + 1;
        for (var index = 0; index < count; index++)
        {
            var field = new Field((state.P + index) & 15, 1);
            Set(register, field, (ulong)Fetch());
        }
    }

    private void MovePointer(ref int pointer, int by)
    {
        var moved = pointer + by;
        state.Carry = moved is < 0 or > 0xFFFFF;
        pointer = moved & 0xFFFFF;
    }

    private void LoadPointer(ref int pointer, int nibbles)
    {
        var kept = pointer & ~((1 << (nibbles * 4)) - 1);
        pointer = kept | Fetch(nibbles);
    }

    // MARK: - Decoding

    private void Execute()
    {
        switch (Fetch())
        {
            case 0x0: ReturnsAndLogic(); break;
            case 0x1: PointersAndMemory(); break;
            case 0x2: state.P = Fetch(); break;
            case 0x3: LoadConstant(C); break;
            case 0x4: ConditionalJump(state.Carry); break;
            case 0x5: ConditionalJump(!state.Carry); break;
            case 0x6:
            {
                var from = state.Pc;
                Jump(from, Signed(Fetch(3), 3));
                break;
            }
            case 0x7:
            {
                var offset = Signed(Fetch(3), 3);
                Push(state.Pc);
                Jump(state.Pc, offset);
                break;
            }
            case 0x8: ControlGroup(); break;
            case 0x9:
            {
                int code = Fetch(), form = Fetch();
                if (code < 8) Test(form, FieldFor(code)); else Compare(form, FieldFor(code - 8));
                break;
            }
            case 0xA:
            {
                int code = Fetch(), form = Fetch();
                if (code < 8) SumGroup(form, FieldFor(code)); else CopyGroup(form, FieldFor(code - 8));
                break;
            }
            case 0xB:
            {
                int code = Fetch(), form = Fetch();
                if (code < 8) DifferenceGroup(form, FieldFor(code)); else ShiftGroup(form, FieldFor(code - 8));
                break;
            }
            case 0xC: SumGroup(Fetch(), Field.Address); break;
            case 0xD: CopyGroup(Fetch(), Field.Address); break;
            case 0xE: DifferenceGroup(Fetch(), Field.Address); break;
            default: ShiftGroup(Fetch(), Field.Address); break;
        }
    }

    private void ConditionalJump(bool when)
    {
        var from = state.Pc;
        var offset = Fetch(2);
        if (!when) return;
        if (offset == 0) state.Pc = Pop(); else Jump(from, Signed(offset, 2));
    }

    private void ReturnsAndLogic()
    {
        switch (Fetch())
        {
            case 0x0:
                state.HardwareStatus |= 1;
                state.Pc = Pop();
                break;
            case 0x1: state.Pc = Pop(); break;
            case 0x2:
                state.Carry = true;
                state.Pc = Pop();
                break;
            case 0x3:
                state.Carry = false;
                state.Pc = Pop();
                break;
            case 0x4: state.Decimal = false; break;
            case 0x5: state.Decimal = true; break;
            case 0x6: Push(AddressC); break;
            case 0x7: AddressC = Pop(); break;
            case 0x8: state.Status &= 0xF000; break;
            case 0x9: Set(C, FieldFor(3), (ulong)(state.Status & 0xFFF)); break;
            case 0xA: state.Status = state.Status & 0xF000 | (int)Get(C, FieldFor(3)); break;
            case 0xB:
            {
                var held = state.Status & 0xFFF;
                state.Status = state.Status & 0xF000 | (int)Get(C, FieldFor(3));
                Set(C, FieldFor(3), (ulong)held);
                break;
            }
            case 0xC:
                state.P = (state.P + 1) & 15;
                state.Carry = state.P == 0;
                break;
            case 0xD:
                state.P = (state.P - 1) & 15;
                state.Carry = state.P == 15;
                break;
            case 0xE:
            {
                var field = FieldFor(Fetch());
                var form = Fetch();
                var (to, from) = CopiesForLogic[form & 7];
                ulong x = Get(to, field), y = Get(from, field);
                Set(to, field, form < 8 ? x & y : x | y);
                Cycles += field.Count;
                break;
            }
            default:
                state.InterruptsReady = true;
                state.Pc = Pop();
                break;
        }
    }

    private static readonly (int, int)[] CopiesForLogic = [(A, B), (B, C), (C, A), (D, C), (B, A), (C, B), (A, C), (C, D)];

    private void PointersAndMemory()
    {
        var group = Fetch();
        switch (group)
        {
            case 0x0 or 0x1 or 0x2:
            {
                var form = Fetch();
                var register = form < 8 ? A : C;
                ExchangeScratch(group, register, form & 7, Field.All);
                break;
            }
            case 0x3:
            {
                var form = Fetch();
                ref var pointer = ref (form & 1) == 0 ? ref state.D0 : ref state.D1;
                var register = (form & 4) == 0 ? A : C;
                var field = form < 8 ? Field.Address : new Field(0, 4);
                var held = pointer;
                pointer = held & ~(int)field.Mask | (int)Get(register, field);
                if ((form & 2) != 0) Set(register, field, (ulong)held);
                break;
            }
            case 0x4:
            {
                var form = Fetch();
                Transfer(form & 7, form < 8 ? Field.Address : FieldFor(6));
                break;
            }
            case 0x5:
            {
                int form = Fetch(), size = Fetch();
                Transfer(form & 7, form < 8 ? FieldFor(size) : new Field(0, size + 1));
                break;
            }
            case 0x6: MovePointer(ref state.D0, Fetch() + 1); break;
            case 0x7: MovePointer(ref state.D1, Fetch() + 1); break;
            case 0x8: MovePointer(ref state.D0, -(Fetch() + 1)); break;
            case 0x9: LoadPointer(ref state.D0, 2); break;
            case 0xA: LoadPointer(ref state.D0, 4); break;
            case 0xB: LoadPointer(ref state.D0, 5); break;
            case 0xC: MovePointer(ref state.D1, -(Fetch() + 1)); break;
            case 0xD: LoadPointer(ref state.D1, 2); break;
            case 0xE: LoadPointer(ref state.D1, 4); break;
            default: LoadPointer(ref state.D1, 5); break;
        }
    }

    /// <summary>Stores to, recalls from, or exchanges with a scratch register.</summary>
    private void ExchangeScratch(int operation, int register, int scratch, Field field)
    {
        // The codes after R4 reach R1 to R3 again.
        scratch = scratch < 5 ? scratch : scratch - 4;
        Cycles += field.Count;
        var held = Get(register, field);
        if (operation != 0) Set(register, field, state.Scratch[scratch] >> field.Shift);
        if (operation != 1) state.Scratch[scratch] = Merged(state.Scratch[scratch], field, held);
    }

    private void ControlGroup()
    {
        var group = Fetch();
        switch (group)
        {
            case 0x0: BusGroup(); break;
            case 0x1: RegisterGroup(); break;
            case 0x2: state.HardwareStatus &= ~Fetch(); break;
            case 0x3: Branch((state.HardwareStatus & Fetch()) == 0); break;
            case 0x4: state.Status &= ~(1 << Fetch()); break;
            case 0x5: state.Status |= 1 << Fetch(); break;
            case 0x6: Branch((state.Status & 1 << Fetch()) == 0); break;
            case 0x7: Branch((state.Status & 1 << Fetch()) != 0); break;
            case 0x8: Branch(state.P != Fetch()); break;
            case 0x9: Branch(state.P == Fetch()); break;
            case 0xA: Test(Fetch(), Field.Address); break;
            case 0xB: Compare(Fetch(), Field.Address); break;
            case 0xC:
            {
                var from = state.Pc;
                Jump(from, Signed(Fetch(4), 4));
                break;
            }
            case 0xD: state.Pc = Fetch(5); break;
            case 0xE:
            {
                var offset = Signed(Fetch(4), 4);
                Push(state.Pc);
                Jump(state.Pc, offset);
                break;
            }
            default:
            {
                var target = Fetch(5);
                Push(state.Pc);
                state.Pc = target;
                break;
            }
        }
    }

    private void BusGroup()
    {
        var hardware = Hardware;
        switch (Fetch())
        {
            case 0x0: state.Out = state.Out & 0xFF0 | (int)(state.Working[C] & 0xF); break;
            case 0x1: state.Out = (int)(state.Working[C] & 0xFFF); break;
            case 0x2: Set(A, new Field(0, 4), (ulong)hardware.KeyLines(state.Out)); break;
            case 0x3: Set(C, new Field(0, 4), (ulong)hardware.KeyLines(state.Out)); break;
            case 0x4: hardware.Unconfigure(AddressC); break;
            case 0x5: hardware.Configure(AddressC); break;
            case 0x6: AddressC = hardware.Identify(); break;
            case 0x7: state.Asleep = true; break;
            case 0x8: BitGroup(); break;
            case 0x9:
                Set(C, Field.Address, Add(Get(C, Field.Address), (ulong)state.P, carry: true, Field.Address, @decimal: false));
                break;
            case 0xA: hardware.ResetConfiguration(); break;
            case 0xB: break;
            case 0xC: Set(C, new Field(Fetch(), 1), (ulong)state.P); break;
            case 0xD: state.P = (int)Get(C, new Field(Fetch(), 1)); break;
            case 0xE:
                // Nothing on the bus asks for service.
                Set(C, new Field(0, 1), 0);
                state.HardwareStatus &= ~4;
                break;
            default:
            {
                var nibble = new Field(Fetch(), 1);
                var held = state.P;
                state.P = (int)Get(C, nibble);
                Set(C, nibble, (ulong)held);
                break;
            }
        }
    }

    private void BitGroup()
    {
        var form = Fetch();
        switch (form)
        {
            case 0x0: state.KeyboardInterrupts = true; break;
            case 0x1:
                // Asks again for a key that is still down.
                _ = Fetch();
                if ((Hardware.KeyLines(state.Out) & 0x1FF) != 0) state.KeyInterruptPending = true;
                break;
            case 0x2: LoadConstant(A); break;
            case 0x3 or 0xD: break;
            case >= 0x4 and <= 0xB:
            {
                var register = form < 8 ? A : C;
                var bit = 1UL << Fetch();
                switch (form & 3)
                {
                    case 0: state.Working[register] &= ~bit; break;
                    case 1: state.Working[register] |= bit; break;
                    case 2: Branch((state.Working[register] & bit) == 0); break;
                    default: Branch((state.Working[register] & bit) != 0); break;
                }
                break;
            }
            case 0xC or 0xE:
            {
                var address = form == 0xC ? AddressA : AddressC;
                var target = 0;
                for (var index = 0; index < 5; index++)
                {
                    target |= Hardware.Read((address + index) & 0xFFFFF, Cycles) << (index * 4);
                }
                Cycles += 10;
                state.Pc = target;
                break;
            }
            default: state.KeyboardInterrupts = false; break;
        }
    }

    private void RegisterGroup()
    {
        var form = Fetch();
        switch (form)
        {
            case <= 0x3:
            {
                var value = state.Working[form];
                state.Working[form] = value << 4 | value >> 60;
                break;
            }
            case <= 0x7:
            {
                var value = state.Working[form & 3];
                if ((value & 0xF) != 0) state.HardwareStatus |= StickyBit;
                state.Working[form & 3] = value >> 4 | value << 60;
                break;
            }
            case 0x8:
            {
                var field = FieldFor(Fetch());
                var operation = Fetch();
                var amount = (ulong)(Fetch() + 1);
                var register = operation & 3;
                var value = Get(register, field);
                // The amount can be wider than a one-nibble field, so it is added in two steps.
                var result = operation < 8
                    ? Add(value, amount - 1, carry: true, field, @decimal: false)
                    : Subtract(value, amount - 1, borrow: true, field, @decimal: false);
                Set(register, field, result);
                break;
            }
            case 0x9:
            {
                var field = FieldFor(Fetch());
                ShiftBit(Fetch() & 3, field);
                break;
            }
            case 0xA:
            {
                var field = FieldFor(Fetch());
                int operation = Fetch(), scratch = Fetch();
                if (operation >= 3)
                {
                    Unknown(operation);
                    return;
                }
                ExchangeScratch(operation, scratch < 8 ? A : C, scratch & 7, field);
                break;
            }
            case 0xB:
            {
                var held = state.Pc + 1;
                switch (Fetch())
                {
                    case 0x2: state.Pc = AddressA; break;
                    case 0x3: state.Pc = AddressC; break;
                    case 0x4: AddressA = held; break;
                    case 0x5: AddressC = held; break;
                    case 0x6:
                        state.Pc = AddressA;
                        AddressA = held;
                        break;
                    case 0x7:
                        state.Pc = AddressC;
                        AddressC = held;
                        break;
                    case var other: Unknown(other); break;
                }
                break;
            }
            default: ShiftBit(form & 3, Field.All); break;
        }
    }

    private void ShiftBit(int register, Field field)
    {
        var value = Get(register, field);
        if ((value & 1) != 0) state.HardwareStatus |= StickyBit;
        Set(register, field, value >> 1);
        Cycles += field.Count;
    }

    private void Unknown(int nibble)
    {
        UnknownInstruction = (state.Pc, nibble);
    }
}
