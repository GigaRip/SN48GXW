// -----------------------------------------------------------------------------
// Copyright © 2026 GigaRip LLC.
//
// Licensed under the MIT License or the Apache License, Version 2.0, at your
// option. See LICENSE-MIT and LICENSE-APACHE in the repository root.
//
// SPDX-License-Identifier: MIT OR Apache-2.0
// -----------------------------------------------------------------------------

using System.Runtime.CompilerServices;

namespace SN48GX.Engine.Tests;

/// <summary>A calculator without a window, worked by pressing its keys and reading its screen.</summary>
public sealed class Machine
{
    public Saturn Processor { get; }
    private readonly ScreenReader reader;

    public Machine(Saturn processor, ROM rom)
    {
        Processor = processor;
        reader = ScreenReader.Create(rom)!;
    }

    // MARK: - Keys

    public void Wait(double seconds) => Processor.Run((long)(seconds * Hardware.ClockRate));

    /// <summary>Waits for the calculator to finish what it is doing, and says whether it did.</summary>
    public bool Settle(double limit = 60)
    {
        var idle = 0;
        var waited = 0.0;
        while (idle < 4 && waited < limit)
        {
            Wait(0.05);
            waited += 0.05;
            idle = Processor.State.Asleep ? idle + 1 : 0;
        }
        return idle >= 4;
    }

    public void Set(Key key, bool down)
    {
        Processor.Hardware.SetKey(key, down);
        Processor.KeysChanged(pressed: down);
    }

    /// <summary>Presses keys a tenth of a second apart, as the app does for quick clicks.</summary>
    public void Press(IEnumerable<Key> keys)
    {
        foreach (var key in keys)
        {
            Set(key, down: true);
            Wait(0.05);
            Set(key, down: false);
            Wait(0.05);
        }
    }

    // MARK: - The screen

    /// <summary>One line of the stack, with "?" for any shape that isn't a character.</summary>
    public string Text(int top) => Text(reader.StackLine(Processor.Hardware.Screen, top));

    /// <summary>The first line of a message at the top of the screen.</summary>
    public string Message => MessageLine(top: 0);

    /// <summary>The second, which for an error says what is wrong.</summary>
    public string SecondMessage => MessageLine(top: 8);

    private string MessageLine(int top) => Text(reader.MessageLine(Processor.Hardware.Screen, top)).Trim();

    private static string Text(char?[] line) => string.Concat(line.Select(character => character ?? '?'));

    /// <summary>Whatever level 1 of the stack shows, with a long object's lines run together.</summary>
    public string LevelOne
    {
        get
        {
            var lines = new[] { 16, 26, 36, 46 }.Select(top => Text(top)).ToList();
            var first = lines.FindLastIndex(line => line.StartsWith("1:", StringComparison.Ordinal));
            if (first < 0) return string.Join("|", lines);
            return string.Join(" ", lines.Skip(first).Select(line => line[2..].Trim()));
        }
    }

    // MARK: - Typing

    public static List<Key> Keys(string text) => Typing.Keys(text);

    // MARK: - Other ROMs

    /// <summary>
    /// Only version R is in this repository. The archives of the others are looked for in
    /// <c>sn-48gx-documentation</c> beside it.
    /// </summary>
    public static string Archives([CallerFilePath] string file = "") =>
        Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(Path.GetDirectoryName(file)!)!)!, "sn-48gx-documentation");

    /// <summary>The archive of a version other than R, which may not be there.</summary>
    public static string Archive(string version) => Path.Combine(Archives(), $"gxrom-{version.ToLowerInvariant()}.zip");
}

/// <summary>
/// A test that needs the ROMs of other versions, and is skipped unless their archives are
/// there, as XCTSkipUnless does in the Swift. xUnit can't skip a test once it has started,
/// so this is settled before it does.
/// </summary>
public sealed class OtherVersionsFactAttribute : FactAttribute
{
    public OtherVersionsFactAttribute(params string[] versions)
    {
        if (!versions.All(version => File.Exists(Machine.Archive(version)))) Skip = "No ROM to test with.";
    }
}

/// <summary>
/// The tests that point <see cref="Storage.Folder"/> at a folder of their own are in this
/// collection, so that none of them runs while another is using it.
/// </summary>
[CollectionDefinition(Name)]
public sealed class StorageCollection
{
    public const string Name = "Storage";
}

/// <summary>
/// Before any test runs, the calculator's files are pointed away from the real ones, so that
/// no test can save over them by leaving the folder as it found it.
/// </summary>
internal static class AwayFromTheRealFiles
{
    [System.Runtime.CompilerServices.ModuleInitializer]
    internal static void Point() =>
        Storage.Folder = Path.Combine(Path.GetTempPath(), "SN48GX-engine-tests-shared");
}
