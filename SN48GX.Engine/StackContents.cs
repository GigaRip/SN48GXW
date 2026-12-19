// -----------------------------------------------------------------------------
// Copyright © 2026 GigaRip LLC.
//
// Licensed under the MIT License or the Apache License, Version 2.0, at your
// option. See LICENSE-MIT and LICENSE-APACHE in the repository root.
//
// SPDX-License-Identifier: MIT OR Apache-2.0
// -----------------------------------------------------------------------------

using System.Globalization;
using System.Text;

namespace SN48GX.Engine;

/// <summary>
/// What is on the stack, in full and without rounding. The display shows four levels at most
/// and cuts long objects short, so this has a copy of the calculator write it all out as text.
/// The calculator itself is left alone.
/// </summary>
public sealed class StackContents : IEquatable<StackContents>
{
    /// <summary>The most levels that are written out.</summary>
    public const int MostLevels = 20;

    public int Depth { get; }
    /// <summary>Level 1 first.</summary>
    public IReadOnlyList<string> Levels { get; }

    public StackContents(int depth, IReadOnlyList<string> levels)
    {
        Depth = depth;
        Levels = levels;
    }

    public bool Equals(StackContents? other) => other != null && Depth == other.Depth && Levels.SequenceEqual(other.Levels);
    public override bool Equals(object? other) => Equals(other as StackContents);
    public override int GetHashCode() => HashCode.Combine(Depth, Levels.Count);

    private const string Start = "SN48Q:";
    private const char Separator = '\u001F', End = '\u001E';
    /// <summary>
    /// The quotes are put round strings here, as →STR leaves them off. A binary integer in
    /// another base is given in decimal too, as in # BEEFh = # 48879d.
    /// </summary>
    private static readonly string Program =
        $"« STD DEPTH →LIST 'SNL' STO \"{Start}\" SNL SIZE →STR + 31 CHR + "
        + $"IF SNL SIZE THEN SNL SIZE DUP {MostLevels - 1} - 1 MAX FOR I "
        + "SNL I GET DUP TYPE CASE DUP 2 == THEN DROP 34 CHR SWAP + 34 CHR + END "
        + "10 == -11 FS? -12 FS? OR AND THEN DUP →STR \" = \" + SWAP RCLF SWAP DEC →STR SWAP STOF + END →STR END "
        + "+ 31 CHR + -1 STEP END 30 CHR +";

    /// <summary>
    /// Nothing if the calculator is busy, or hasn't the memory to write its stack out. <paramref name="copy"/>
    /// must be a copy, as this works it by its keys.
    /// </summary>
    public static StackContents? OfCopy(Saturn copy)
    {
        if (!Run(Program, copy, limit: 300) || Written(copy.Hardware) is not { } text) return null;

        var parts = text[Start.Length..^1].Split(Separator);
        if (!int.TryParse(parts[0], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var depth)) return null;
        return new StackContents(depth, [.. parts.Skip(1).SkipLast(1).Select(Tidy)]);
    }

    /// <summary>
    /// What commands leave on the stack of a copy, level 1 first, or nothing if they fail. This
    /// is for looking at what is stored without disturbing the calculator.
    /// </summary>
    public static IReadOnlyList<string>? Results(string commands, Saturn onCopy)
    {
        const string done = "SN48OK";
        if (!Run($"« CLEAR {commands} \"{done}\"", onCopy, limit: 60) || OfCopy(onCopy) is not { } stack
            || stack.Levels.FirstOrDefault() != $"\"{done}\"")
        {
            return null;
        }
        return [.. stack.Levels.Skip(1)];
    }

    /// <summary>Types a program and runs it, and says whether it came to an end.</summary>
    private static bool Run(string program, Saturn copy, int limit)
    {
        // A copy taken as the calculator wakes for its clock is let finish first.
        List<Key> keys;
        try
        {
            keys = Typing.Keys(program);
        }
        catch (Typing.Problem)
        {
            return false;
        }
        if (!copy.Settle(limit: 5)) return false;
        if (!copy.Hardware.IsOn) copy.Press([Key.On]);
        // The second clears an error message, if there was one over something else.
        copy.Press([Key.On, Key.On]);
        if (!copy.Settle()) return false;
        if ((copy.Hardware.Annunciators & Annunciators.Alpha) != 0) copy.Press([Key.Alpha]);
        copy.Press([.. keys, Key.Enter]);
        if (!copy.Settle()) return false;
        copy.Press([Key.Eval]);
        return copy.Settle(limit: limit);
    }

    /// <summary>Takes the line breaks out of a program.</summary>
    private static string Tidy(string @object)
    {
        if (@object.StartsWith('"')) return @object;
        var words = new List<string>();
        var word = new StringBuilder();
        foreach (var character in @object)
        {
            if (!Typing.IsWhitespace(character))
            {
                word.Append(character);
            }
            else if (word.Length != 0)
            {
                words.Add(word.ToString());
                word.Clear();
            }
        }
        if (word.Length != 0) words.Add(word.ToString());
        return string.Join(" ", words);
    }

    /// <summary>
    /// The finished string, found by how it starts and ends. The ones it was built up from are
    /// still in memory too, but don't have the ending. The memory is read as it is held rather
    /// than at its addresses, which depend on how the ROM has the memory controllers set.
    /// </summary>
    private static string? Written(Hardware hardware)
    {
        // A string is the address 02A2C, then its length including this, then its characters.
        ReadOnlySpan<byte> prologue = [0xC, 2, 0xA, 2, 0];
        var first = Encoding.UTF8.GetBytes(Start).SelectMany(code => new[] { (byte)(code & 15), (byte)(code >> 4) }).ToArray();
        // A card that counts as ordinary memory carries on from the end of the calculator's own.
        var state = hardware.State;
        ReadOnlySpan<byte> memory = hardware.CardIsMerged && state.Card != null ? state.Ram.Concat(state.Card).ToArray() : state.Ram;

        var index = -1;
        while (true)
        {
            var next = memory[(index + 1)..].IndexOf(prologue);
            if (next < 0) return null;
            index += 1 + next;
            if (index + 10 + first.Length > memory.Length || !memory.Slice(index + 10, first.Length).SequenceEqual(first)) continue;
            var length = 0;
            for (var place = index + 9; place >= index + 5; place--) length = length << 4 | memory[place];
            // Shorter than its own start is no string of ours. The Swift would stop at one.
            if (length < 10 || index + 5 + length > memory.Length) continue;
            var nibbles = memory[(index + 10)..(index + 5 + length)];
            var text = new StringBuilder(nibbles.Length / 2);
            for (var place = 0; place < nibbles.Length - 1; place += 2)
            {
                var code = nibbles[place] | nibbles[place + 1] << 4;
                // Control characters stay as they are, as the marks between objects are two of them.
                text.Append(code < 32 ? (char)code : ScreenReader.Character(code));
            }
            if (text.Length != 0 && text[^1] == End) return text.ToString();
        }
    }
}

public sealed partial class Saturn
{
    private const long Moment = Hardware.ClockRate / 20;

    public void Set(Key key, bool down)
    {
        Hardware.SetKey(key, down);
        KeysChanged(pressed: down);
    }

    /// <summary>Presses keys one after another, at once rather than in real time.</summary>
    public void Press(IEnumerable<Key> keys)
    {
        foreach (var key in keys)
        {
            Set(key, down: true);
            Run(Moment);
            Set(key, down: false);
            Run(Moment);
        }
    }

    /// <summary>
    /// Waits until there is nothing left to do, and says whether that happened. The limit is in
    /// the calculator's own seconds.
    /// </summary>
    public bool Settle(int limit = 60)
    {
        var idle = 0;
        for (var count = 0; count < limit * 20; count++)
        {
            Run(Moment);
            idle = state.Asleep && (Hardware.Annunciators & Annunciators.Busy) == 0 ? idle + 1 : 0;
            if (idle == 5) return true;
        }
        return false;
    }
}
