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
/// Works out the keys that type a piece of text into a program. It has to be a program, opened
/// with "«", as outside one the keys for some functions carry them out instead.
///
/// A character here is what Swift calls one: everything that is read as a single mark, held as
/// a string, since it can be more than one <c>char</c>.
/// </summary>
public static class Typing
{
    public enum ProblemKind { NoKey, Unbalanced }

    public sealed class Problem(ProblemKind kind, string character) : Exception(kind switch
    {
        ProblemKind.NoKey => $"There is no key for \"{character}\" on the calculator.",
        _ => $"{character} has no partner. Brackets, program marks and quotation marks are typed in pairs, "
            + "even inside text. CHR makes a single one: 40 CHR is an opening bracket.",
    }), IEquatable<Problem>
    {
        public ProblemKind Kind { get; } = kind;
        public string Character { get; } = character;

        public static Problem NoKey(string character) => new(ProblemKind.NoKey, character);
        public static Problem Unbalanced(string character) => new(ProblemKind.Unbalanced, character);

        public bool Equals(Problem? other) => other != null && Kind == other.Kind && Character == other.Character;
        public override bool Equals(object? other) => Equals(other as Problem);
        public override int GetHashCode() => HashCode.Combine(Kind, Character);
    }

    private static readonly Key[] Letters =
    [
        Key.A, Key.B, Key.C, Key.D, Key.E, Key.F, Key.Mth, Key.Prg, Key.Cst, Key.Variables, Key.Up, Key.Nxt, Key.Quote, Key.Sto, Key.Eval, Key.Left, Key.Down, Key.Right,
        Key.Sin, Key.Cos, Key.Tan, Key.SquareRoot, Key.Power, Key.Reciprocal, Key.ChangeSign, Key.Eex,
    ];
    private static readonly Key[] Digits = [Key.D0, Key.D1, Key.D2, Key.D3, Key.D4, Key.D5, Key.D6, Key.D7, Key.D8, Key.D9];
    /// <summary>
    /// Keys for the other characters. The brackets come in pairs, with the cursor left between
    /// them, so the closing ones step over what is there already.
    /// </summary>
    private static readonly Dictionary<string, Key[]> Others = new()
    {
        [" "] = [Key.Space], ["."] = [Key.Dot], ["^"] = [Key.Power],
        ["+"] = [Key.Alpha, Key.Add], ["-"] = [Key.Alpha, Key.Subtract], ["*"] = [Key.Alpha, Key.Multiply], ["/"] = [Key.Alpha, Key.Divide],
        ["="] = [Key.Alpha, Key.ShiftLeft, Key.D0], ["<"] = [Key.Alpha, Key.ShiftLeft, Key.D2], ["≤"] = [Key.Alpha, Key.ShiftLeft, Key.D3],
        ["≠"] = [Key.Alpha, Key.ShiftRight, Key.D1], [">"] = [Key.Alpha, Key.ShiftRight, Key.D2], ["≥"] = [Key.Alpha, Key.ShiftRight, Key.D3],
        ["→"] = [Key.Alpha, Key.ShiftRight, Key.D0], ["π"] = [Key.Alpha, Key.ShiftLeft, Key.Space], ["#"] = [Key.Alpha, Key.ShiftRight, Key.Divide],
        ["_"] = [Key.Alpha, Key.ShiftRight, Key.Multiply], [":"] = [Key.Alpha, Key.ShiftRight, Key.Add], ["∡"] = [Key.Alpha, Key.ShiftRight, Key.Space],
        ["%"] = [Key.Alpha, Key.ShiftRight, Key.Tan], ["|"] = [Key.Alpha, Key.ShiftRight, Key.Variables], ["Δ"] = [Key.Alpha, Key.ShiftRight, Key.C],
        ["°"] = [Key.Alpha, Key.ShiftRight, Key.D6], ["∞"] = [Key.Alpha, Key.ShiftRight, Key.Cst], ["Π"] = [Key.Alpha, Key.ShiftRight, Key.Eex], ["↑"] = [Key.Alpha, Key.ShiftRight, Key.Up],
        ["↓"] = [Key.Alpha, Key.ShiftRight, Key.Down], ["←"] = [Key.Alpha, Key.ShiftRight, Key.Left], [","] = [Key.ShiftLeft, Key.Dot],
        ["∂"] = [Key.ShiftRight, Key.Sin], ["√"] = [Key.SquareRoot],
        ["α"] = [Key.Alpha, Key.ShiftRight, Key.A], ["ß"] = [Key.Alpha, Key.ShiftRight, Key.B], ["δ"] = [Key.Alpha, Key.ShiftRight, Key.D],
        ["ε"] = [Key.Alpha, Key.ShiftRight, Key.E], ["θ"] = [Key.Alpha, Key.ShiftRight, Key.F], ["γ"] = [Key.Alpha, Key.ShiftRight, Key.Mth],
        ["η"] = [Key.Alpha, Key.ShiftRight, Key.Prg], ["λ"] = [Key.Alpha, Key.ShiftRight, Key.Nxt], ["µ"] = [Key.Alpha, Key.ShiftRight, Key.Sto],
        ["Ω"] = [Key.Alpha, Key.ShiftRight, Key.Eval], ["ρ"] = [Key.Alpha, Key.ShiftRight, Key.Right], ["σ"] = [Key.Alpha, Key.ShiftRight, Key.Sin],
        ["τ"] = [Key.Alpha, Key.ShiftRight, Key.Cos], ["ω"] = [Key.Alpha, Key.ShiftRight, Key.Power], ["~"] = [Key.Alpha, Key.ShiftRight, Key.SquareRoot],
        ["±"] = [Key.Alpha, Key.ShiftRight, Key.ChangeSign], ["$"] = [Key.Alpha, Key.ShiftLeft, Key.D4], ["£"] = [Key.Alpha, Key.ShiftLeft, Key.D5],
        ["¥"] = [Key.Alpha, Key.ShiftRight, Key.D5], ["¢"] = [Key.Alpha, Key.ShiftRight, Key.D4],
        ["!"] = [Key.Alpha, Key.ShiftLeft, Key.Del], ["?"] = [Key.Alpha, Key.ShiftLeft, Key.Back],
        ["("] = [Key.Alpha, Key.ShiftLeft, Key.Divide], ["["] = [Key.Alpha, Key.ShiftLeft, Key.Multiply], ["{"] = [Key.Alpha, Key.ShiftLeft, Key.Add],
        ["«"] = [Key.Alpha, Key.ShiftLeft, Key.Subtract], [")"] = [Key.Right], ["]"] = [Key.Right], ["}"] = [Key.Right], ["»"] = [Key.Right],
    };
    private static readonly Dictionary<string, string> Pairs = new() { ["("] = ")", ["["] = "]", ["{"] = "}", ["«"] = "»" };

    /// <summary>HP's own spellings of its signs in plain text, and the obvious ones.</summary>
    private static readonly (string, string)[] Spellings =
    [
        ("\\<<", "«"), ("\\>>", "»"), ("\\->", "→"), ("\\<-", "←"), ("\\<=", "≤"), ("\\>=", "≥"), ("\\=/", "≠"),
        ("\\v/", "√"), ("\\.S", "∫"), ("\\GS", "Σ"), ("\\.d", "∂"), ("\\pi", "π"), ("\\oo", "∞"), ("\\GD", "Δ"),
        ("\\<)", "∡"), ("\\^o", "°"), ("<<", "«"), (">>", "»"), ("->", "→"), ("<=", "≤"), (">=", "≥"), ("!=", "≠"),
        ("∠", "∡"), ("−", "-"), ("×", "*"), ("÷", "/"),
    ];

    /// <summary>Text as the calculator writes it. Line breaks count as spaces, as they do between commands.</summary>
    public static string Tidy(string text)
    {
        var spelled = Spellings.Aggregate(text, (result, spelling) => result.Replace(spelling.Item1, spelling.Item2, StringComparison.Ordinal));
        return string.Concat(Characters(spelled).Select(character => IsWhitespace(character) ? " " : character)).Trim(' ');
    }

    public static List<Key> Keys(string text)
    {
        var quotes = new List<string>();
        var brackets = new List<string>();
        var last = " ";
        // Whether what is being typed is a unit, from its "_" to the next space.
        var inUnit = false;
        var keys = new List<Key>();
        foreach (var character in Characters(text))
        {
            keys.AddRange(Keys(character, after: last, inUnit, quotes, brackets));
            inUnit = character == "_" || inUnit && character != " ";
            last = character;
        }
        if (quotes.Count != 0) throw Problem.Unbalanced(quotes[0]);
        // A program's own mark may be left open, as ENTER closes it.
        if (brackets.FindLast(bracket => bracket != "«") is { } open) throw Problem.Unbalanced(open);
        return keys;
    }

    private static Key[] Keys(string character, string after, bool inUnit, List<string> quotes, List<string> brackets)
    {
        var last = after;
        if (Pairs.ContainsKey(character))
        {
            brackets.Add(character);
        }
        else if (Pairs.ContainsValue(character))
        {
            if (brackets.Count == 0) throw Problem.Unbalanced(character);
            var open = brackets[^1];
            brackets.RemoveAt(brackets.Count - 1);
            if (Pairs[open] != character) throw Problem.Unbalanced(character);
        }
        if (character == "Σ" || character == "∫")
        {
            Key[] key = [Key.ShiftRight, character == "Σ" ? Key.Tan : Key.Cos];
            // In an expression these bring their own brackets. Elsewhere they bring spaces.
            if (quotes.Contains("'")) return key;
            return [.. key, Key.Back, .. IsLetter(last) ? [Key.Left, Key.Back, Key.Right] : Array.Empty<Key>()];
        }
        if (character == "^" && (quotes.Contains("\"") || inUnit && !quotes.Contains("'")))
        {
            // As for those, the spaces that it brings are taken out again.
            return [Key.Power, Key.Back, .. last == " " ? Array.Empty<Key>() : [Key.Left, Key.Back, Key.Right]];
        }
        if (character == "'" && quotes.Contains("\"")) return [Key.Alpha, Key.ShiftRight, Key.Quote];
        if (character == "(" && (last == "Σ" || last == "∫") && quotes.Contains("'")) return [];
        if (character.Length == 1 && character[0] < 128)
        {
            var code = character[0];
            if (code is >= (char)48 and <= (char)57) return [Digits[code - 48]];
            if (code is >= (char)65 and <= (char)90) return [Key.Alpha, Letters[code - 65]];
            if (code is >= (char)97 and <= (char)122) return [Key.Alpha, Key.ShiftLeft, Letters[code - 97]];
        }
        if (character == "'" || character == "\"")
        {
            if (quotes.Remove(character)) return [Key.Right];
            quotes.Add(character);
            return character == "'" ? [Key.Quote] : [Key.ShiftRight, Key.Subtract];
        }
        if (!Others.TryGetValue(character, out var keys)) throw Problem.NoKey(character);
        return keys;
    }

    /// <summary>What Swift calls the characters of a string.</summary>
    private static IEnumerable<string> Characters(string text)
    {
        var elements = StringInfo.GetTextElementEnumerator(text);
        while (elements.MoveNext()) yield return elements.GetTextElement();
    }

    /// <summary>Whether a character is white space as Unicode has it, which is Swift's meaning too.</summary>
    private static bool IsWhitespace(string character)
    {
        var first = Rune.GetRuneAt(character, 0);
        return first.IsBmp && IsWhitespace((char)first.Value);
    }

    /// <summary>.NET counts four control characters as white space that Unicode doesn't.</summary>
    internal static bool IsWhitespace(char character) => char.IsWhiteSpace(character) && (character < '\u001C' || character > '\u001F');

    private static bool IsLetter(string character) => Rune.IsLetter(Rune.GetRuneAt(character, 0));
}
