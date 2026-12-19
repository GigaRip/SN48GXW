// -----------------------------------------------------------------------------
// Copyright © 2026 GigaRip LLC.
//
// Licensed under the MIT License or the Apache License, Version 2.0, at your
// option. See LICENSE-MIT and LICENSE-APACHE in the repository root.
//
// SPDX-License-Identifier: MIT OR Apache-2.0
// -----------------------------------------------------------------------------

using System;
using System.IO;
using System.Text.Json;
using SN48GX.Engine;

namespace SN48GX.App;

/// <summary>What the app remembers between launches, apart from the calculator's own memory.</summary>
internal sealed class Settings
{
    public bool KeyClick { get; set; }
    /// <summary>Whether an AI may use the calculator.</summary>
    public bool AllowAIControl { get; set; }
    /// <summary>Where the window was, if it has been anywhere.</summary>
    public double? Left { get; set; }
    public double? Top { get; set; }

    /// <summary>Kept beside the calculator's memory.</summary>
    private static string File => Path.Combine(Storage.Folder, "settings.json");

    public static Settings Load()
    {
        try
        {
            if (System.IO.File.Exists(File))
            {
                return JsonSerializer.Deserialize<Settings>(System.IO.File.ReadAllText(File)) ?? new Settings();
            }
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException or JsonException)
        {
            // Settings that can't be read are as good as none.
        }
        return new Settings();
    }

    /// <summary>Writes the whole file or leaves the old one: a file half written is never left in its place.</summary>
    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Storage.Folder);
            var temporary = File + ".new";
            System.IO.File.WriteAllText(temporary, JsonSerializer.Serialize(this));
            System.IO.File.Move(temporary, File, overwrite: true);
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            // The calculator works without its settings being kept.
        }
    }
}
