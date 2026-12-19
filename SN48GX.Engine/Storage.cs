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
using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace SN48GX.Engine;

/// <summary>
/// The files kept between launches, in the user's application data folder: a private
/// copy of the ROM if they chose their own, and the calculator's memory.
/// </summary>
public static class Storage
{
    /// <summary>Everything needed to carry on where the calculator left off.</summary>
    public sealed class Memory
    {
        [JsonRequired] public SaturnState Processor = new();
        [JsonRequired] public HardwareState Hardware = new();
        /// <summary>One nibble to a byte, as it is held.</summary>
        [JsonRequired] public byte[] Ram = [];
        /// <summary>Missing from files saved before there were cards.</summary>
        public byte[]? Card;
        /// <summary>Whether the 4 MB card is in port 2. What it holds has a file of its own.</summary>
        public bool? HasBigCard;
        [JsonRequired] public string RomVersion = "";
        [JsonRequired] public DateTimeOffset Date;
    }

    /// <summary>
    /// The Swift keeps this as a property list. Here it is JSON with the same names, in which
    /// the RAM and the card are Base64 and the registers a list of their nibbles.
    /// </summary>
    private static readonly JsonSerializerOptions Options = new()
    {
        IncludeFields = true,
        IgnoreReadOnlyProperties = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    /// <summary>
    /// <c>%APPDATA%\SN48GX</c>. Changed only by tests, which must not touch the real
    /// calculator's memory, and by an app that wants its files somewhere else.
    /// </summary>
    public static string Folder { get; set; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SN48GX");
    private static string RomFile => Path.Combine(Folder, "rom");
    private static string MemoryFile => Path.Combine(Folder, "memory.json");
    private static string BigCardFile => Path.Combine(Folder, "port2");
    private static string DamagedFile => Path.Combine(Folder, "memory-damaged.json");

    /// <summary>The ROM the user chose, or else the one built into the app.</summary>
    public static ROM? LoadROM()
    {
        try
        {
            return new ROM(File.ReadAllBytes(RomFile));
        }
        catch (Exception problem) when (problem is IOException or UnauthorizedAccessException or ROM.Problem)
        {
            return BuiltInROM;
        }
    }

    /// <summary>HP's version R, the last one made. It is read once and kept.</summary>
    public static ROM? BuiltInROM => BuiltIn.Value;

    private static readonly Lazy<ROM?> BuiltIn = new(() =>
    {
        using var stream = typeof(Storage).Assembly.GetManifestResourceStream("HP48GX-R.rom");
        if (stream == null) return null;
        var data = new byte[stream.Length];
        stream.ReadExactly(data);
        try
        {
            return new ROM(data);
        }
        catch (ROM.Problem)
        {
            return null;
        }
    });

    /// <summary>Reads a ROM image, or a zip archive holding one, and keeps a copy.</summary>
    public static ROM AdoptROM(string from)
    {
        var data = File.ReadAllBytes(from);
        if (data.AsSpan().StartsWith("PK\u0003\u0004"u8)) data = Unzip(data);
        var rom = new ROM(data);
        Directory.CreateDirectory(Folder);
        WriteAtomically(RomFile, data);
        return rom;
    }

    /// <summary>
    /// The contents of an archive's files, which for a ROM is just the one, read without
    /// writing anything to disk. Nothing beyond the size of a ROM is of any use.
    /// </summary>
    private static byte[] Unzip(byte[] zipped)
    {
        var data = new MemoryStream();
        try
        {
            using var archive = new ZipArchive(new MemoryStream(zipped), ZipArchiveMode.Read);
            var piece = new byte[0x10000];
            foreach (var entry in archive.Entries)
            {
                using var contents = entry.Open();
                while (data.Length <= ROM.Size)
                {
                    var count = contents.Read(piece, 0, piece.Length);
                    if (count == 0) break;
                    data.Write(piece, 0, count);
                }
                if (data.Length > ROM.Size) break;
            }
        }
        catch (InvalidDataException)
        {
            // What a damaged archive gave before it went wrong is all there is, as with unzip.
        }
        return data.ToArray();
    }

    /// <summary>
    /// The memory as it was saved, unless there is none or it was left by another ROM version.
    /// A damaged file is moved aside, as the next save would replace it.
    /// </summary>
    public static Memory? LoadMemory(ROM rom)
    {
        byte[] data;
        try
        {
            data = File.ReadAllBytes(MemoryFile);
        }
        catch (Exception problem) when (problem is IOException or UnauthorizedAccessException)
        {
            return null;
        }
        if (Decoded(data) is { } memory)
        {
            memory.Hardware.Restore(memory.Ram, memory.Card, memory.HasBigCard == true ? LoadBigCard() : null);
            if (memory.Hardware.IsPossible && memory.Processor.IsPossible)
            {
                return memory.RomVersion == rom.Version ? memory : null;
            }
        }
        Trace.WriteLine("The calculator's saved memory is damaged, so it has been moved aside.");
        Try(() => File.Delete(DamagedFile));
        Try(() => File.Move(MemoryFile, DamagedFile));
        return null;
    }

    /// <summary>What a memory file holds, or nothing if it can't be read as one.</summary>
    private static Memory? Decoded(byte[] data)
    {
        try
        {
            var memory = JsonSerializer.Deserialize<Memory>(data, Options);
            if (memory?.Processor == null || memory.Hardware == null || memory.Ram == null || memory.RomVersion == null) return null;
            return memory;
        }
        catch (Exception problem) when (problem is JsonException or NotSupportedException or FormatException
            or OverflowException or ArgumentException or InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>
    /// What the 4 MB card holds, or a blank one. It is kept while the card is out, as the card's
    /// own battery would. Each byte of the file is two nibbles, the lower one first.
    /// </summary>
    public static byte[] LoadBigCard()
    {
        byte[] data;
        try
        {
            data = File.ReadAllBytes(BigCardFile);
        }
        catch (Exception problem) when (problem is IOException or UnauthorizedAccessException)
        {
            data = [];
        }
        if (data.Length != Hardware.BigCardSize / 2)
        {
            // Moved aside if it is there at all, as the next save would replace it.
            var damaged = Path.Combine(Folder, "port2-damaged");
            if (File.Exists(BigCardFile))
            {
                Try(() => File.Delete(damaged));
                Try(() => File.Move(BigCardFile, damaged));
            }
        }
        var nibbles = new byte[Hardware.BigCardSize];
        // A file cut short is of use as far as it goes. HP's ROM checks each port itself.
        var count = Math.Min(data.Length, Hardware.BigCardSize / 2);
        for (var index = 0; index < count; index++)
        {
            var value = data[index];
            nibbles[index * 2] = (byte)(value & 15);
            nibbles[index * 2 + 1] = (byte)(value >> 4);
        }
        return nibbles;
    }

    private static void SaveBigCard(byte[] nibbles)
    {
        var bytes = new byte[nibbles.Length / 2];
        for (var index = 0; index < bytes.Length; index++)
        {
            bytes[index] = (byte)(nibbles[index * 2] | nibbles[index * 2 + 1] << 4);
        }
        WriteAtomically(BigCardFile, bytes);
    }

    public static void Save(Saturn processor, string romVersion)
    {
        var hardware = processor.Hardware.State;
        var memory = new Memory
        {
            Processor = processor.State, Hardware = hardware, Ram = hardware.Ram,
            Card = hardware.Card, HasBigCard = hardware.BigCard != null, RomVersion = romVersion, Date = DateTimeOffset.UtcNow,
        };
        try
        {
            Directory.CreateDirectory(Folder);
            // The big card is written only when it has changed, as it is large.
            if (processor.Hardware.BigCardIsUnsaved && hardware.BigCard is { } card)
            {
                SaveBigCard(card);
                processor.Hardware.BigCardWasSaved();
            }
            WriteAtomically(MemoryFile, JsonSerializer.SerializeToUtf8Bytes(memory, Options));
        }
        catch (Exception problem) when (problem is IOException or UnauthorizedAccessException)
        {
            Trace.WriteLine($"The calculator's memory could not be saved: {problem.Message}");
        }
    }

    // MARK: - Before an AI's changes

    /// <summary>A copy of the memory kept from before an AI worked the calculator.</summary>
    public readonly record struct KeptMemory(string Folder, DateTimeOffset Date)
    {
        public string Id => Folder;
    }

    public sealed class KeptProblem(string version) : Exception($"It was left by ROM version {version}. Choose that ROM first.")
    {
        /// <summary>The version of the ROM that left the copy.</summary>
        public string OtherVersion { get; } = version;
    }

    private const int MostKept = 10;
    private static string KeptFolder => Path.Combine(Folder, "before-ai");

    /// <summary>The copies kept, the latest first. Each folder is named by when it was made.</summary>
    public static IReadOnlyList<KeptMemory> KeptMemories
    {
        get
        {
            string[] folders;
            try
            {
                folders = Directory.GetFileSystemEntries(KeptFolder);
            }
            catch (Exception problem) when (problem is IOException or UnauthorizedAccessException)
            {
                folders = [];
            }
            var kept = new List<KeptMemory>();
            foreach (var folder in folders)
            {
                const NumberStyles plain = NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint | NumberStyles.AllowExponent;
                if (!double.TryParse(Path.GetFileName(folder), plain, CultureInfo.InvariantCulture, out var seconds)) continue;
                if (Math.Abs(seconds) > 100_000_000_000) continue;
                kept.Add(new KeptMemory(folder, DateTimeOffset.UnixEpoch.AddTicks((long)Math.Round(seconds * TimeSpan.TicksPerSecond))));
            }
            return [.. kept.OrderByDescending(copy => copy.Date)];
        }
    }

    /// <summary>Copies the files last saved. The 4 MB card is included even while it is out.</summary>
    public static void KeepMemory(DateTimeOffset? at = null)
    {
        var date = at ?? DateTimeOffset.UtcNow;
        var seconds = (date - DateTimeOffset.UnixEpoch).Ticks / (double)TimeSpan.TicksPerSecond;
        var copy = Path.Combine(KeptFolder, seconds.ToString("F3", CultureInfo.InvariantCulture));
        Directory.CreateDirectory(copy);
        foreach (var file in new[] { MemoryFile, BigCardFile })
        {
            if (File.Exists(file)) File.Copy(file, Path.Combine(copy, Path.GetFileName(file)));
        }
        foreach (var old in KeptMemories.Skip(MostKept)) Try(() => Directory.Delete(old.Folder, recursive: true));
    }

    /// <summary>Puts a copy's files in place of the ones last saved.</summary>
    public static void Restore(KeptMemory copy, ROM rom)
    {
        var memory = File.ReadAllBytes(Path.Combine(copy.Folder, Path.GetFileName(MemoryFile)));
        var version = JsonSerializer.Deserialize<Memory>(memory, Options)?.RomVersion ?? throw new JsonException();
        if (version != rom.Version) throw new KeptProblem(version);
        // The card goes first, so that nothing has changed if there is no room for it.
        byte[]? card = null;
        try
        {
            card = File.ReadAllBytes(Path.Combine(copy.Folder, Path.GetFileName(BigCardFile)));
        }
        catch (Exception problem) when (problem is IOException or UnauthorizedAccessException)
        {
        }
        if (card != null) WriteAtomically(BigCardFile, card);
        WriteAtomically(MemoryFile, memory);
    }

    // MARK: - Files

    /// <summary>Writes beside the file and then puts that in its place, so that it is never left half written.</summary>
    private static void WriteAtomically(string file, byte[] data)
    {
        var beside = file + ".new";
        File.WriteAllBytes(beside, data);
        File.Move(beside, file, overwrite: true);
    }

    private static void Try(Action work)
    {
        try
        {
            work();
        }
        catch (Exception problem) when (problem is IOException or UnauthorizedAccessException)
        {
        }
    }
}
