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
/// Every instruction, in every field and in both arithmetic modes, checked against a plain
/// model written from the instruction's mnemonic that works one digit at a time.
/// </summary>
public class InstructionTests
{
    private const int Code = 0x90000;
    private const int Data = 0x80010;
    private static readonly char[] Names = ['A', 'B', 'C', 'D'];

    private static readonly string[] Sums =
    [
        "A=A+B", "B=B+C", "C=C+A", "D=D+C", "A=A+A", "B=B+B", "C=C+C", "D=D+D",
        "B=B+A", "C=C+B", "A=A+C", "C=C+D", "A=A-1", "B=B-1", "C=C-1", "D=D-1",
    ];
    private static readonly string[] Copies =
    [
        "A=0", "B=0", "C=0", "D=0", "A=B", "B=C", "C=A", "D=C",
        "B=A", "C=B", "A=C", "C=D", "ABEX", "BCEX", "ACEX", "CDEX",
    ];
    private static readonly string[] Differences =
    [
        "A=A-B", "B=B-C", "C=C-A", "D=D-C", "A=A+1", "B=B+1", "C=C+1", "D=D+1",
        "B=B-A", "C=C-B", "A=A-C", "C=C-D", "A=B-A", "B=C-B", "C=A-C", "D=C-D",
    ];
    private static readonly string[] Shifts =
    [
        "ASL", "BSL", "CSL", "DSL", "ASR", "BSR", "CSR", "DSR",
        "A=-A", "B=-B", "C=-C", "D=-D", "A=-A-1", "B=-B-1", "C=-C-1", "D=-D-1",
    ];
    private static readonly string[] Equalities =
    [
        "A=B", "B=C", "A=C", "C=D", "A#B", "B#C", "A#C", "C#D",
        "A=0", "B=0", "C=0", "D=0", "A#0", "B#0", "C#0", "D#0",
    ];
    private static readonly string[] Orders =
    [
        "A>B", "B>C", "C>A", "D>C", "A<B", "B<C", "C<A", "D<C",
        "A≥B", "B≥C", "C≥A", "D≥C", "A≤B", "B≤C", "C≤A", "D≤C",
    ];
    private static readonly string[] LogicForms = ["A&B", "B&C", "C&A", "D&C", "B&A", "C&B", "A&C", "C&D"];

    private readonly Random random = new();
    private readonly Saturn processor;
    private Hardware Hardware => processor.Hardware;

    /// <summary>A machine with a blank ROM, its registers at 0x100 and its RAM at 0x80000.</summary>
    public InstructionTests()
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
        processor = new Saturn(new Hardware(new ROM(image)));
        Hardware.Configure(0x00100);
        Hardware.Configure(0xC0000);
        Hardware.Configure(0x80000);
    }

    // MARK: - The model

    /// <summary>The digits of a field, as places in a register.</summary>
    private static int[] Places(int field, int p) => field switch
    {
        0 => [p],
        1 => [.. Enumerable.Range(0, p + 1)],
        2 => [2],
        3 => [0, 1, 2],
        4 => [15],
        5 => [.. Enumerable.Range(3, 12)],
        6 => [0, 1],
        7 => [.. Enumerable.Range(0, 16)],
        _ => [0, 1, 2, 3, 4],
    };

    private static int[] Digits(ulong value) => [.. Enumerable.Range(0, 16).Select(place => (int)(value >> (place * 4) & 0xF))];

    private static ulong Value(IEnumerable<int> digits)
    {
        ulong value = 0;
        var offset = 0;
        foreach (var digit in digits) value |= checked((ulong)digit) << (offset++ * 4);
        return value;
    }

    private static int HexDigit(char digit) => Convert.ToInt32(digit.ToString(), 16);

    /// <summary>What an arithmetic, copying or shifting instruction should do.</summary>
    private static void Model(string mnemonic, int[] places, SaturnState state)
    {
        var registers = state.Working.Select(Digits).ToArray();
        var text = mnemonic;
        int Index(char name) => Array.IndexOf(Names, name);
        var to = Index(text[0]);
        var @base = state.Decimal ? 10 : 16;

        // Adds or subtracts digit by digit, with "0" and "1" as constants.
        void Combine(char x, char sign, char y)
        {
            var old = registers.Select(register => register.ToArray()).ToArray();
            var carry = 0;
            for (var position = 0; position < places.Length; position++)
            {
                var place = places[position];
                int Digit(char name) => name == '0' ? 0 : name == '1' ? (position == 0 ? 1 : 0) : old[Index(name)][place];
                var result = sign == '+' ? Digit(x) + Digit(y) + carry : Digit(x) - Digit(y) - carry;
                carry = result < 0 || result >= @base ? 1 : 0;
                result += carry == 0 ? 0 : sign == '+' ? -@base : @base;
                registers[to][place] = result;
            }
            state.Carry = carry == 1;
        }

        if (mnemonic.EndsWith("EX", StringComparison.Ordinal))
        {
            var other = Index(text[1]);
            foreach (var place in places)
            {
                (registers[to][place], registers[other][place]) = (registers[other][place], registers[to][place]);
            }
        }
        else if (mnemonic.EndsWith("SL", StringComparison.Ordinal))
        {
            foreach (var place in places.AsEnumerable().Reverse())
            {
                registers[to][place] = place == places[0] ? 0 : registers[to][place - 1];
            }
        }
        else if (mnemonic.EndsWith("SR", StringComparison.Ordinal))
        {
            if (registers[to][places[0]] != 0) state.HardwareStatus |= 2;
            foreach (var place in places) registers[to][place] = place == places[^1] ? 0 : registers[to][place + 1];
        }
        else if (mnemonic.EndsWith("-1", StringComparison.Ordinal) && text[2] == '-')
        {
            foreach (var place in places) registers[to][place] = @base - 1 - registers[to][place];
            state.Carry = false;
        }
        else if (text[2] == '-')
        {
            Combine('0', '-', text[0]);
        }
        else if (text.Length == 3)
        {
            foreach (var place in places) registers[to][place] = text[2] == '0' ? 0 : registers[Index(text[2])][place];
        }
        else
        {
            Combine(text[2], text[3], text[4]);
        }
        state.Working = registers.Select(digits => Value(digits)).ToArray();
    }

    // MARK: - Running

    private T RandomElement<T>(params T[] choices) => choices[random.Next(choices.Length)];
    private bool RandomBool() => random.Next(2) == 0;

    private SaturnState RandomState(bool @decimal = false)
    {
        var state = new SaturnState();
        var top = @decimal ? 9 : 15;
        // Runs of like digits are common, so that carries travel and registers sometimes match.
        ulong Register() => random.Next(0, 4) switch
        {
            0 => Value(Enumerable.Repeat(RandomElement(0, top), 16)),
            1 => Value(Enumerable.Range(0, 16).Select(_ => RandomElement(0, 0, 0, 1, top)).ToArray()),
            _ => Value(Enumerable.Range(0, 16).Select(_ => random.Next(0, top + 1)).ToArray()),
        };
        state.Working = [.. Enumerable.Range(0, 4).Select(_ => Register())];
        if (RandomBool()) state.Working[1] = state.Working[0];
        if (RandomBool()) state.Working[3] = state.Working[2];
        if (random.Next(0, 4) == 0) state.Working[2] = state.Working[0];
        state.Scratch = [.. Enumerable.Range(0, 5).Select(_ => Register())];
        state.D0 = Data;
        state.D1 = Data + 0x100;
        state.P = random.Next(0, 16);
        state.Status = random.Next(0, 0x10000);
        state.Carry = RandomBool();
        state.Decimal = @decimal;
        state.ReturnStack = [.. Enumerable.Range(0, 8).Select(_ => random.Next(0, 0x100000))];
        state.Pc = Code;
        return state;
    }

    private static string Describe(SaturnState state) =>
        $"working {string.Join(" ", state.Working.Select(value => value.ToString("X16")))} "
        + $"scratch {string.Join(" ", state.Scratch.Select(value => value.ToString("X16")))} "
        + $"d0 {state.D0:X5} d1 {state.D1:X5} pc {state.Pc:X5} "
        + $"returnStack {string.Join(" ", state.ReturnStack.Select(value => value.ToString("X5")))} "
        + $"p {state.P} status {state.Status:X4} hardwareStatus {state.HardwareStatus:X} carry {state.Carry} "
        + $"decimal {state.Decimal} out {state.Out:X3} interruptsReady {state.InterruptsReady} "
        + $"keyboardInterrupts {state.KeyboardInterrupts} keyInterruptPending {state.KeyInterruptPending} asleep {state.Asleep}";

    /// <summary>
    /// Runs one instruction from a random state, and compares everything the processor holds
    /// with what <paramref name="expect"/> makes of the same state. The program counter starts out just past it.
    /// </summary>
    private void Check(
        string opcode, string name, Action<SaturnState> expect, bool @decimal = false, int times = 40,
        Action<SaturnState>? prepare = null)
    {
        for (var offset = 0; offset < opcode.Length; offset++)
        {
            Hardware.Write(Code + offset, (byte)HexDigit(opcode[offset]));
        }
        for (var count = 0; count < times; count++)
        {
            var start = RandomState(@decimal);
            prepare?.Invoke(start);
            var expected = start.Copy();
            expected.Pc = start.Pc + opcode.Length;
            expect(expected);
            processor.State = start;
            processor.Step();
            Assert.True(processor.UnknownInstruction == null, name);
            if (!processor.State.Equals(expected))
            {
                Assert.Fail($"{opcode} {name}\nfrom {Describe(start)}\nto   {Describe(processor.State)}\nnot  {Describe(expected)}");
            }
        }
    }

    private static string Hex(int value) => value.ToString("X");

    // MARK: - Arithmetic

    [Fact]
    public void ArithmeticCopiesAndShifts()
    {
        (string, int, string[])[] groups = [("A", 0, Sums), ("A", 8, Copies), ("B", 0, Differences), ("B", 8, Shifts)];
        foreach (var @decimal in new[] { false, true })
        {
            foreach (var (group, first, names) in groups)
            {
                for (var form = 0; form < names.Length; form++)
                {
                    var name = names[form];
                    for (var each = 0; each < 8; each++)
                    {
                        var field = each;
                        Check(group + Hex(first + field) + Hex(form), name, s => Model(name, Places(field, s.P), s), @decimal);
                    }
                }
            }
            foreach (var (group, names) in new[] { ("C", Sums), ("D", Copies), ("E", Differences), ("F", Shifts) })
            {
                for (var form = 0; form < names.Length; form++)
                {
                    var name = names[form];
                    Check(group + Hex(form), name, s => Model(name, Places(15, 0), s), @decimal);
                }
            }
        }
    }

    [Fact]
    public void Logic()
    {
        foreach (var field in new[] { 0, 1, 2, 3, 4, 5, 6, 7, 15 })
        {
            for (var each = 0; each < 16; each++)
            {
                var form = each;
                var name = LogicForms[form & 7];
                int to = Array.IndexOf(Names, name[0]), from = Array.IndexOf(Names, name[2]);
                Check("0E" + Hex(field) + Hex(form), name, s =>
                {
                    var result = Digits(s.Working[to]);
                    var other = Digits(s.Working[from]);
                    foreach (var place in Places(field, s.P))
                    {
                        result[place] = form < 8 ? result[place] & other[place] : result[place] | other[place];
                    }
                    s.Working[to] = Value(result);
                });
            }
        }
    }

    [Fact]
    public void ConstantsAddedToFields()
    {
        foreach (var field in new[] { 0, 1, 2, 3, 4, 5, 6, 7, 15 })
        {
            for (var eachRegister = 0; eachRegister < 4; eachRegister++)
            {
                for (var eachAmount = 1; eachAmount <= 16; eachAmount++)
                {
                    foreach (var adds in new[] { true, false })
                    {
                        int register = eachRegister, amount = eachAmount;
                        var opcode = "818" + Hex(field) + Hex(register + (adds ? 0 : 8)) + Hex(amount - 1);
                        Check(opcode, "constant", s =>
                        {
                            var places = Places(field, s.P);
                            var result = Digits(s.Working[register]);
                            var left = amount;
                            // A digit at a time, carrying whatever doesn't fit.
                            foreach (var place in places)
                            {
                                var sum = result[place] + (adds ? left : -left);
                                result[place] = sum & 15;
                                left = adds ? sum >> 4 : -(sum >> 4);
                            }
                            s.Carry = left != 0;
                            s.Working[register] = Value(result);
                        }, times: 8);
                    }
                }
            }
        }
    }

    [Fact]
    public void WholeRegisterShifts()
    {
        for (var each = 0; each < 4; each++)
        {
            var register = each;
            Check("81" + Hex(register), "SLC", s =>
            {
                var old = Digits(s.Working[register]);
                s.Working[register] = Value([old[15], .. old[..15]]);
            });
            Check("81" + Hex(register + 4), "SRC", s =>
            {
                var old = Digits(s.Working[register]);
                if (old[0] != 0) s.HardwareStatus |= 2;
                s.Working[register] = Value([.. old[1..], old[0]]);
            });
            Check("81" + Hex(register + 12), "SRB", s =>
            {
                if (s.Working[register] % 2 != 0) s.HardwareStatus |= 2;
                s.Working[register] /= 2;
            });
            foreach (var field in new[] { 0, 1, 2, 3, 4, 5, 6, 7, 15 })
            {
                Check("819" + Hex(field) + Hex(register), "SRB field", s =>
                {
                    var result = Digits(s.Working[register]);
                    var bit = 0;
                    foreach (var place in Places(field, s.P).AsEnumerable().Reverse())
                    {
                        var digit = result[place];
                        result[place] = digit / 2 + bit * 8;
                        bit = digit % 2;
                    }
                    if (bit != 0) s.HardwareStatus |= 2;
                    s.Working[register] = Value(result);
                });
            }
        }
    }

    // MARK: - Tests

    /// <summary>Checks a test both going and returning.</summary>
    private void CheckTest(string opcode, string name, Func<SaturnState, bool> condition)
    {
        Check(opcode + "72", name, s =>
        {
            s.Carry = condition(s);
            if (s.Carry) s.Pc = Code + opcode.Length + 0x27;
        });
        Check(opcode + "0F", name, s =>
        {
            s.Carry = condition(s);
            if (s.Carry) s.Pc = Code + opcode.Length - 0x10;
        });
        Check(opcode + "00", name, s =>
        {
            s.Carry = condition(s);
            if (s.Carry) s.Pc = Pop(s);
        });
    }

    /// <summary>The last address comes off the return stack, and a zero goes in at the other end.</summary>
    private static int Pop(SaturnState state)
    {
        var address = state.ReturnStack[^1];
        state.ReturnStack = [0, .. state.ReturnStack[..^1]];
        return address;
    }

    private static void Push(int address, SaturnState state)
    {
        state.ReturnStack = [.. state.ReturnStack[1..], address];
    }

    [Fact]
    public void Comparisons()
    {
        Func<SaturnState, bool> Condition(string name, int field)
        {
            var text = name;
            return state =>
            {
                var places = Places(field, state.P).AsEnumerable().Reverse().ToArray();
                var x = places.Select(place => Digits(state.Working[Array.IndexOf(Names, text[0])])[place]).ToArray();
                var y = text[2] == '0' ? new int[x.Length]
                    : places.Select(place => Digits(state.Working[Array.IndexOf(Names, text[2])])[place]).ToArray();
                var less = false;
                for (var index = 0; index < x.Length; index++)
                {
                    if (x[index] == y[index]) continue;
                    less = x[index] < y[index];
                    break;
                }
                var same = x.SequenceEqual(y);
                return text[1] switch
                {
                    '=' => same,
                    '#' => !same,
                    '<' => less,
                    '≥' => !less,
                    '>' => !less && !same,
                    _ => less || same,
                };
            };
        }
        for (var form = 0; form < 16; form++)
        {
            for (var field = 0; field < 8; field++)
            {
                CheckTest("9" + Hex(field) + Hex(form), Equalities[form], Condition(Equalities[form], field));
                CheckTest("9" + Hex(field + 8) + Hex(form), Orders[form], Condition(Orders[form], field));
            }
            CheckTest("8A" + Hex(form), Equalities[form], Condition(Equalities[form], 15));
            CheckTest("8B" + Hex(form), Orders[form], Condition(Orders[form], 15));
        }
    }

    [Fact]
    public void BitsStatusAndP()
    {
        for (var each = 0; each < 16; each++)
        {
            var number = each;
            var digit = Hex(number);
            var bit = 1UL << number;
            foreach (var (register, first) in new[] { (0, 4), (2, 8) })
            {
                Check("808" + Hex(first) + digit, "BIT=0", s => s.Working[register] &= ~bit);
                Check("808" + Hex(first + 1) + digit, "BIT=1", s => s.Working[register] |= bit);
                CheckTest("808" + Hex(first + 2) + digit, "?BIT=0", s => (s.Working[register] & bit) == 0);
                CheckTest("808" + Hex(first + 3) + digit, "?BIT=1", s => (s.Working[register] & bit) != 0);
            }
            Check("84" + digit, "ST=0", s => s.Status &= ~(1 << number));
            Check("85" + digit, "ST=1", s => s.Status |= 1 << number);
            CheckTest("86" + digit, "?ST=0", s => (s.Status & 1 << number) == 0);
            CheckTest("87" + digit, "?ST=1", s => (s.Status & 1 << number) != 0);
            CheckTest("88" + digit, "?P#", s => s.P != number);
            CheckTest("89" + digit, "?P=", s => s.P == number);
            Check("2" + digit, "P=", s => s.P = number);
            Action<SaturnState> status = state => state.HardwareStatus = random.Next(0, 16);
            Check("82" + digit, "HST=0", s => s.HardwareStatus &= ~number, prepare: status);
            Check("83" + digit + "72", "?HST=0", s =>
            {
                s.Carry = (s.HardwareStatus & number) == 0;
                if (s.Carry) s.Pc = Code + 3 + 0x27;
            }, prepare: status);
            Check("80C" + digit, "C=P", s =>
            {
                var c = Digits(s.Working[2]);
                c[number] = s.P;
                s.Working[2] = Value(c);
            });
            Check("80D" + digit, "P=C", s => s.P = Digits(s.Working[2])[number]);
            Check("80F" + digit, "CPEX", s =>
            {
                var c = Digits(s.Working[2]);
                (c[number], s.P) = (s.P, c[number]);
                s.Working[2] = Value(c);
            });
        }
        Check("0C", "P=P+1", s =>
        {
            s.Carry = s.P == 15;
            s.P = (s.P + 1) % 16;
        });
        Check("0D", "P=P-1", s =>
        {
            s.Carry = s.P == 0;
            s.P = (s.P + 15) % 16;
        });
        Check("809", "C+P+1", s =>
        {
            var sum = s.Working[2] % 0x100000 + (ulong)s.P + 1;
            s.Carry = sum >= 0x100000;
            s.Working[2] = s.Working[2] / 0x100000 * 0x100000 + sum % 0x100000;
        });
        Check("04", "SETHEX", s => s.Decimal = false, @decimal: true);
        Check("05", "SETDEC", s => s.Decimal = true);
        Check("08", "CLRST", s => s.Status = s.Status / 0x1000 * 0x1000);
        Check("09", "C=ST", s => s.Working[2] = s.Working[2] & ~0xFFFUL | (uint)(s.Status & 0xFFF));
        Check("0A", "ST=C", s => s.Status = s.Status & 0xF000 | (int)(s.Working[2] & 0xFFF));
        Check("0B", "CSTEX", s =>
        {
            var status = s.Status;
            s.Status = status & 0xF000 | (int)(s.Working[2] & 0xFFF);
            s.Working[2] = s.Working[2] & ~0xFFFUL | (uint)(status & 0xFFF);
        });
    }

    // MARK: - Jumps

    [Fact]
    public void Jumps()
    {
        foreach (var (opcode, taken) in new[] { ("4", true), ("5", false) })
        {
            Check(opcode + "32", "GOC", s =>
            {
                if (s.Carry == taken) s.Pc = Code + 1 + 0x23;
            });
            Check(opcode + "0E", "GOC", s =>
            {
                if (s.Carry == taken) s.Pc = Code + 1 - 0x20;
            });
            Check(opcode + "00", "RTNC", s =>
            {
                if (s.Carry == taken) s.Pc = Pop(s);
            });
        }
        Check("6321", "GOTO", s => s.Pc = Code + 1 + 0x123);
        Check("60FF", "GOTO", s => s.Pc = Code + 1 - 0x10);
        Check("7321", "GOSUB", s =>
        {
            Push(Code + 4, s);
            s.Pc = Code + 4 + 0x123;
        });
        Check("70FF", "GOSUB", s =>
        {
            Push(Code + 4, s);
            s.Pc = Code + 4 - 0x10;
        });
        Check("8C4321", "GOLONG", s => s.Pc = Code + 2 + 0x1234);
        Check("8C00FF", "GOLONG", s => s.Pc = Code + 2 - 0x100);
        Check("8D54321", "GOVLNG", s => s.Pc = 0x12345);
        Check("8E4321", "GOSUBL", s =>
        {
            Push(Code + 6, s);
            s.Pc = Code + 6 + 0x1234;
        });
        Check("8E00FF", "GOSUBL", s =>
        {
            Push(Code + 6, s);
            s.Pc = Code + 6 - 0x100;
        });
        Check("8F54321", "GOSBVL", s =>
        {
            Push(Code + 7, s);
            s.Pc = 0x12345;
        });

        Check("00", "RTNSXM", s =>
        {
            s.HardwareStatus |= 1;
            s.Pc = Pop(s);
        });
        Check("01", "RTN", s => s.Pc = Pop(s));
        Check("02", "RTNSC", s =>
        {
            s.Carry = true;
            s.Pc = Pop(s);
        });
        Check("03", "RTNCC", s =>
        {
            s.Carry = false;
            s.Pc = Pop(s);
        });
        Check("0F", "RTI", s =>
        {
            s.InterruptsReady = true;
            s.Pc = Pop(s);
        }, prepare: s => s.InterruptsReady = false);
        Check("06", "RSTK=C", s => Push((int)(s.Working[2] & 0xFFFFF), s));
        Check("07", "C=RSTK", s => s.Working[2] = s.Working[2] & ~0xFFFFFUL | (uint)Pop(s));

        foreach (var (register, odd) in new[] { (0, 0), (2, 1) })
        {
            int Address(SaturnState state) => (int)(state.Working[register] & 0xFFFFF);
            void SetAddress(SaturnState state, int value)
            {
                state.Working[register] = state.Working[register] & ~0xFFFFFUL | (uint)value;
            }
            Check("81B" + Hex(2 + odd), "PC=r", s => s.Pc = Address(s));
            Check("81B" + Hex(4 + odd), "r=PC", s => SetAddress(s, Code + 4));
            Check("81B" + Hex(6 + odd), "rPCEX", s =>
            {
                s.Pc = Address(s);
                SetAddress(s, Code + 4);
            });
            Hardware.Write(Data, 5);
            for (var offset = 1; offset < 5; offset++) Hardware.Write(Data + offset, (byte)(5 - offset));
            Check(register == 0 ? "808C" : "808E", "PC=(r)", s => s.Pc = 0x12345, prepare: s => SetAddress(s, Data));
        }
    }

    // MARK: - Registers and memory

    [Fact]
    public void ScratchRegisters()
    {
        foreach (var (register, first) in new[] { (0, 0), (2, 8) })
        {
            for (var each = 0; each < 5; each++)
            {
                var scratch = each;
                var last = Hex(first + scratch);
                Check("10" + last, "R=r", s => s.Scratch[scratch] = s.Working[register]);
                Check("11" + last, "r=R", s => s.Working[register] = s.Scratch[scratch]);
                Check("12" + last, "rREX", state =>
                {
                    var held = state.Scratch[scratch];
                    state.Scratch[scratch] = state.Working[register];
                    state.Working[register] = held;
                });
                foreach (var field in new[] { 0, 1, 2, 3, 4, 5, 6, 7, 15 })
                {
                    for (var eachOperation = 0; eachOperation < 3; eachOperation++)
                    {
                        var operation = eachOperation;
                        Check("81A" + Hex(field) + Hex(operation) + last, "R.f", s =>
                        {
                            int[] x = Digits(s.Working[register]), y = Digits(s.Scratch[scratch]);
                            foreach (var place in Places(field, s.P))
                            {
                                var (old, kept) = (x[place], y[place]);
                                if (operation != 0) x[place] = kept;
                                if (operation != 1) y[place] = old;
                            }
                            s.Working[register] = Value(x);
                            s.Scratch[scratch] = Value(y);
                        }, times: 10);
                    }
                }
            }
        }
    }

    /// <summary>HP's codes for the scratch registers leave three over, which repeat R1 to R3.</summary>
    [Fact]
    public void SpareScratchCodes()
    {
        foreach (var (code, scratch) in new[] { (5, 1), (6, 2), (7, 3) })
        {
            Check("10" + Hex(code), "R=A", s => s.Scratch[scratch] = s.Working[0]);
            Check("11" + Hex(code + 8), "C=R", s => s.Working[2] = s.Scratch[scratch]);
        }
    }

    /// <summary>
    /// The ROM can interrupt itself, or make it look as if a card has been pulled out, by writing
    /// to the card control register.
    /// </summary>
    [Fact]
    public void InterruptsItself()
    {
        const int card = 0x10E;
        SaturnState Write(ulong nibble, bool ready)
        {
            const string opcode = "15C0";
            for (var offset = 0; offset < opcode.Length; offset++) Hardware.Write(Code + offset, (byte)HexDigit(opcode[offset]));
            var state = new SaturnState();
            state.Working[2] = nibble;
            state.D0 = card;
            state.Pc = Code;
            state.InterruptsReady = ready;
            processor.State = state;
            processor.Step();
            // What follows is a run of RTNSXM, at both addresses.
            processor.Step();
            return processor.State.Copy();
        }
        Assert.False(Write(1, ready: true).InterruptsReady);
        Assert.False(Write(1, ready: false).InterruptsReady);
        Assert.True(Write(0, ready: true).InterruptsReady);
        Assert.Equal(8, Write(2, ready: true).HardwareStatus & 8);
        Assert.Equal(0, Write(0, ready: true).HardwareStatus & 8);
    }

    [Fact]
    public void ConstantsLoadedFromP()
    {
        for (var count = 1; count <= 16; count++)
        {
            var constant = Enumerable.Range(0, count).Select(_ => random.Next(0, 16)).ToArray();
            var text = string.Concat(constant.Select(Hex));
            foreach (var (opcode, register) in new[] { ("3", 2), ("8082", 0) })
            {
                Check(opcode + Hex(count - 1) + text, "constant", s =>
                {
                    var result = Digits(s.Working[register]);
                    for (var offset = 0; offset < constant.Length; offset++) result[(s.P + offset) % 16] = constant[offset];
                    s.Working[register] = Value(result);
                });
            }
        }
    }

    /// <summary>Stands for the key paths to D0 and D1 that the Swift has.</summary>
    private sealed record Pointer(Func<SaturnState, int> Get, Action<SaturnState, int> Set)
    {
        public static readonly Pointer D0 = new(state => state.D0, (state, value) => state.D0 = value);
        public static readonly Pointer D1 = new(state => state.D1, (state, value) => state.D1 = value);
    }

    [Fact]
    public void Pointers()
    {
        Action<SaturnState> anywhere = state =>
        {
            state.D0 = RandomElement(0, 5, 0xFFFFF, 0xFFFF8, 0x12345);
            state.D1 = RandomElement(0, 5, 0xFFFFF, 0xFFFF8, 0x54321);
        };
        string[] names = ["D0=A", "D1=A", "AD0EX", "AD1EX", "D0=C", "D1=C", "CD0EX", "CD1EX"];
        for (var form = 0; form < names.Length; form++)
        {
            var name = names[form];
            foreach (var (first, nibbles) in new[] { (0, 5), (8, 4) })
            {
                var pointer = form % 2 == 0 ? Pointer.D0 : Pointer.D1;
                int register = form < 4 ? 0 : 2, mask = (1 << (nibbles * 4)) - 1;
                Check("13" + Hex(first + form), name, s =>
                {
                    var old = pointer.Get(s);
                    pointer.Set(s, old & ~mask | (int)(s.Working[register] & (ulong)mask));
                    if (name.EndsWith("EX", StringComparison.Ordinal))
                    {
                        s.Working[register] = s.Working[register] & ~(ulong)mask | (uint)(old & mask);
                    }
                }, prepare: anywhere);
            }
        }
        foreach (var (group, pointer, sign) in new[]
        {
            ("6", Pointer.D0, 1), ("7", Pointer.D1, 1), ("8", Pointer.D0, -1), ("C", Pointer.D1, -1),
        })
        {
            for (var each = 1; each <= 16; each++)
            {
                var amount = each;
                Check("1" + group + Hex(amount - 1), "pointer", s =>
                {
                    var moved = pointer.Get(s) + sign * amount;
                    s.Carry = moved < 0 || moved > 0xFFFFF;
                    pointer.Set(s, (moved + 0x100000) % 0x100000);
                }, prepare: anywhere);
            }
        }
        foreach (var (first, pointer) in new[] { (0x9, Pointer.D0), (0xD, Pointer.D1) })
        {
            Check("1" + Hex(first) + "21", "(2)", s => pointer.Set(s, pointer.Get(s) & ~0xFF | 0x12), prepare: anywhere);
            Check("1" + Hex(first + 1) + "4321", "(4)", s => pointer.Set(s, pointer.Get(s) & ~0xFFFF | 0x1234), prepare: anywhere);
            Check("1" + Hex(first + 2) + "54321", "(5)", s => pointer.Set(s, 0x12345), prepare: anywhere);
        }
    }

    [Fact]
    public void MemoryTransfers()
    {
        // The opcode, and the digits it moves for a given P.
        var sizes = new List<(string, Func<int, int[]>)> { ("14", _ => [0, 1, 2, 3, 4]), ("14+", _ => [0, 1]) };
        for (var each = 0; each < 8; each++)
        {
            var field = each;
            sizes.Add(("15" + Hex(field), p => Places(field, p)));
        }
        for (var each = 1; each <= 16; each++)
        {
            var count = each;
            sizes.Add(("15+" + Hex(count - 1), _ => [.. Enumerable.Range(0, count)]));
        }

        foreach (var (size, moved) in sizes)
        {
            for (var each = 0; each < 8; each++)
            {
                var form = each;
                var high = size.Contains('+');
                var digits = size.Replace("+", "");
                var opcode = digits[..2] + Hex(form + (high ? 8 : 0)) + digits[2..];
                var register = form < 4 ? 0 : 2;
                for (var count = 0; count < 10; count++)
                {
                    var before = Enumerable.Range(0, 0x200).Select(_ => (byte)random.Next(0, 16)).ToArray();
                    for (var offset = 0; offset < before.Length; offset++) Hardware.Write(Data - 0x10 + offset, before[offset]);
                    var after = before.ToArray();
                    var start = 0x10 + (form % 2 == 0 ? 0 : 0x100);
                    Check(opcode, "DAT", s =>
                    {
                        var result = Digits(s.Working[register]);
                        var places = moved(s.P);
                        for (var offset = 0; offset < places.Length; offset++)
                        {
                            var place = places[offset];
                            if ((form & 2) != 0)
                            {
                                result[place] = before[start + offset];
                            }
                            else
                            {
                                after[start + offset] = (byte)result[place];
                            }
                        }
                        s.Working[register] = Value(result);
                    }, times: 1);
                    Assert.True(Enumerable.Range(0, 0x200).Select(offset => Hardware.Peek(Data - 0x10 + offset)).SequenceEqual(after), opcode);
                }
            }
        }
    }

    // MARK: - The bus

    [Fact]
    public void KeyboardAndSleep()
    {
        Check("800", "OUT=CS", s => s.Out = s.Out & 0xFF0 | (int)(s.Working[2] & 0xF));
        Check("801", "OUT=C", s => s.Out = (int)(s.Working[2] & 0xFFF));
        Check("8080", "INTON", s => s.KeyboardInterrupts = true, prepare: s => s.KeyboardInterrupts = false);
        Check("808F", "INTOFF", s => s.KeyboardInterrupts = false);
        Check("807", "SHUTDN", s => s.Asleep = true);
        Check("80E", "SREQ?", s => s.Working[2] &= ~0xFUL);
        foreach (var opcode in new[] { "80B", "8083", "808D" }) Check(opcode, "BUSC", _ => { });

        // Enter is on row 4, line 4, and ON answers whatever is driven.
        Hardware.SetKey(Key.Enter, down: true);
        Hardware.SetKey(Key.On, down: true);
        foreach (var (opcode, register) in new[] { ("802", 0), ("803", 2) })
        {
            Check(opcode, "r=IN", s => s.Working[register] = s.Working[register] & ~0xFFFFUL | 0x8010, prepare: s => s.Out = 0x010);
            Check(opcode, "r=IN", s => s.Working[register] = s.Working[register] & ~0xFFFFUL | 0x8000, prepare: s => s.Out = 0x1EF);
        }
        Check("80810", "RSI", s => s.KeyInterruptPending = true, prepare: s => s.Out = 0x1FF);
        Hardware.SetKey(Key.Enter, down: false);
        Hardware.SetKey(Key.On, down: false);
        Check("80810", "RSI", _ => { }, prepare: s => s.Out = 0x1FF);
    }

    [Fact]
    public void ChipsAreConfiguredInTurn()
    {
        // The registers and RAM are placed already, so the bus answers for the next chip.
        Check("806", "C=ID", s => s.Working[2] = s.Working[2] & ~0xFFFFFUL | 0x05, times: 1);
        Check("805", "CONFIG", _ => { }, times: 1, prepare: s => s.Working[2] = 0xFF000);
        Check("806", "C=ID", s => s.Working[2] = s.Working[2] & ~0xFFFFFUL | 0xF6, times: 1);
        Check("805", "CONFIG", _ => { }, times: 1, prepare: s => s.Working[2] = 0x7F000);
        Check("806", "C=ID", s => s.Working[2] = s.Working[2] & ~0xFFFFFUL | 0x07, times: 1);
        Check("804", "UNCNFG", _ => { }, times: 1, prepare: s => s.Working[2] = 0x7F000);
        Check("806", "C=ID", s => s.Working[2] = s.Working[2] & ~0xFFFFFUL | 0x05, times: 1);

        Hardware.Write(0x80000, 7);
        Check("80A", "RESET", _ => { }, times: 1);
        Assert.True(Hardware.Peek(0x80000) == 2, "The ROM shows through until the RAM is configured again.");
        Hardware.Configure(0x00100);
        Hardware.Configure(0xC0000);
        Hardware.Configure(0x80000);
        Assert.Equal(7, Hardware.Peek(0x80000));
    }
}
