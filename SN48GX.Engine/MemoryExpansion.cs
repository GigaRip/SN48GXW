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
/// Fits and removes memory cards: one of 128K in port 1, which HP's own commands merge with the
/// memory already there, and one of 4 MB in port 2, which can only be used as it is, in ports
/// numbered from 2. It is all done on a copy, with keys pressed as a person would, so
/// the calculator itself is never left half changed.
///
/// A real 48GX starts afresh when it finds a card put in or taken out, which clears the stack.
/// So the stack is stored first, with the menu and the current directory, and put back after.
/// </summary>
public static class MemoryExpansion
{
    /// <summary>Where the stack is kept meanwhile.</summary>
    private const string Store = "PATH RCLMENU DEPTH →LIST HOME 'SNSTACK' STO";
    private const string Recall = "HOME SNSTACK 'SNSTACK' PURGE OBJ→ DROP MENU EVAL";

    public enum ProblemKind { Busy, NotAtTheStack, StackTooBig, TooFull, Refused, Unsaved }

    public sealed class Problem(ProblemKind kind) : Exception(Description(kind))
    {
        public ProblemKind Kind { get; } = kind;

        public static string Description(ProblemKind kind) => kind switch
        {
            ProblemKind.Busy => "The calculator is busy. Wait for it to finish, or press ON to stop it.",
            ProblemKind.NotAtTheStack => "Press ON until only the stack is showing, then try again.",
            ProblemKind.StackTooBig =>
                "The stack takes up so much memory that there is no room to keep it safe. Drop or store some of it first.",
            ProblemKind.TooFull => "What is stored doesn't fit in 128K. Nothing has been changed.",
            ProblemKind.Unsaved => "What is on the card couldn't be saved, so it has been left in. Check that the disk isn't full.",
            ProblemKind.Refused =>
                "The calculator didn't accept the command. Nothing has been changed. Check that User mode and the alpha lock are off.",
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };
    }

    /// <summary>The calculator with 256K, or back with its own 128K, or a reason why it can't be.</summary>
    public static Saturn Change(Saturn original, bool toExpanded)
    {
        var expanded = toExpanded;
        return Change(original, processor =>
        {
            var hardware = processor.Hardware;
            if (expanded && !hardware.HasCard)
            {
                WhileOff(processor, () => hardware.SetCard(true));
            }
            if (!hardware.CardIsMerged)
            {
                // What a card holds of its own is brought into memory by this, so it is done even
                // before removing one.
                Type("MERGE1", processor);
                if (!hardware.CardIsMerged) throw new Problem(ProblemKind.Refused);
            }
            if (!expanded)
            {
                // The list is of what to leave on the card, which is nothing.
                Type("{}FREE1", processor);
                if (hardware.CardIsMerged) throw new Problem(ProblemKind.TooFull);
                WhileOff(processor, () => hardware.SetCard(false));
            }
        });
    }

    /// <summary>
    /// The calculator with a 4 MB card holding <paramref name="bigCard"/>, or with port 2 empty. A blank card
    /// needs no preparing, as HP's ROM takes a port full of zeros to be an empty one.
    /// </summary>
    public static Saturn Change(Saturn original, byte[]? bigCard)
    {
        return Change(original, processor =>
        {
            WhileOff(processor, () => processor.Hardware.SetBigCard(bigCard));
        });
    }

    /// <summary>Makes a change to a copy of the calculator, with the stack put away meanwhile.</summary>
    private static Saturn Change(Saturn original, Action<Saturn> by)
    {
        if (!original.State.Asleep) throw new Problem(ProblemKind.Busy);
        var processor = new Saturn(original.Hardware.Copy(), original.State);
        var hardware = processor.Hardware;
        var wasOn = hardware.IsOn;

        if (!wasOn) Press([Key.On], processor);
        // ON stops whatever is going on, so if it changes anything there is work to be lost.
        // It takes a second press if there is an error message to clear first.
        var before = hardware.Screen;
        Press([Key.On, Key.On], processor);
        if (!ShowSameStack(before, hardware.Screen)) throw new Problem(ProblemKind.NotAtTheStack);

        // This needs room for a copy of the stack. Without it the stack stays where it is.
        try
        {
            Type(Store, processor);
        }
        catch (Problem)
        {
            throw new Problem(ProblemKind.StackTooBig);
        }
        if (!ShowsEmptyStack(hardware.Screen)) throw new Problem(ProblemKind.StackTooBig);
        by(processor);
        Type(Recall, processor);
        if (!ShowSameStack(before, hardware.Screen)) throw new Problem(ProblemKind.Refused);

        // None of that time has really passed. The clock is put back while the calculator is on,
        // as it then sets its timer for minutes ahead, and when off for as far as it will go.
        hardware.RewindClock(processor.Cycles);
        if (!wasOn) Press([Key.ShiftRight, Key.On], processor);
        return processor;
    }

    private static void WhileOff(Saturn processor, Action swap)
    {
        Press([Key.ShiftRight, Key.On], processor);
        if (processor.Hardware.IsOn) throw new Problem(ProblemKind.Refused);
        swap();
        Press([Key.On], processor);
    }

    /// <summary>
    /// Whether two screens show the same stack and menu. The two lines above them are left out,
    /// as the clock may be showing there.
    /// </summary>
    private static bool ShowSameStack(Bitmap one, Bitmap other)
    {
        for (var y = 16; y < Bitmap.Height; y++)
        {
            for (var x = 0; x < Bitmap.Width; x++)
            {
                if (one[x, y] != other[x, y]) return false;
            }
        }
        return true;
    }

    /// <summary>Whether there is nothing to the right of the level numbers.</summary>
    private static bool ShowsEmptyStack(Bitmap screen)
    {
        for (var y = 16; y < 56; y++)
        {
            for (var x = 18; x < Bitmap.Width; x++)
            {
                if (screen[x, y]) return false;
            }
        }
        return true;
    }

    private static void Type(string commands, Saturn processor)
    {
        var isQuoted = false;
        var keys = new List<Key>();
        foreach (var character in commands)
        {
            switch (character)
            {
                case ' ':
                    keys.Add(Key.Space);
                    break;
                case '→':
                    keys.AddRange([Key.Alpha, Key.ShiftRight, Key.D0]);
                    break;
                case '{':
                    keys.AddRange([Key.ShiftLeft, Key.Add]);
                    break;
                case '}':
                    keys.Add(Key.Right);
                    break;
                case '\'':
                    // The closing one comes with the first.
                    isQuoted = !isQuoted;
                    keys.Add(isQuoted ? Key.Quote : Key.Right);
                    break;
                default:
                {
                    var name = character.ToString();
                    var letter = KeyLegends.Keys.Where(spec => spec.Alpha == name).Select(spec => (Key?)spec.Key).FirstOrDefault();
                    if (letter is { } found)
                    {
                        keys.AddRange([Key.Alpha, found]);
                    }
                    else
                    {
                        keys.AddRange(KeyLegends.Keys.Where(spec => spec.Label == name).Select(spec => spec.Key));
                    }
                    break;
                }
            }
        }
        keys.Add(Key.Enter);
        Press(keys, processor);
    }

    /// <summary>Presses keys one after another, then waits until the calculator has nothing left to do.</summary>
    private static void Press(IReadOnlyList<Key> keys, Saturn processor)
    {
        const long moment = Hardware.ClockRate / 20;
        foreach (var key in keys)
        {
            processor.Hardware.SetKey(key, down: true);
            processor.KeysChanged(pressed: true);
            processor.Run(moment);
            processor.Hardware.SetKey(key, down: false);
            processor.KeysChanged(pressed: false);
            processor.Run(moment);
        }
        var idle = 0;
        // A full memory can take HP's ROM some minutes to move, which is a second or two here.
        for (var count = 0; count < 12_000; count++)
        {
            processor.Run(moment);
            idle = processor.State.Asleep ? idle + 1 : 0;
            if (idle == 10) return;
        }
        throw new Problem(ProblemKind.Refused);
    }
}
