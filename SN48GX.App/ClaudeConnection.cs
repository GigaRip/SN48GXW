// -----------------------------------------------------------------------------
// Copyright © 2026 GigaRip LLC.
//
// Licensed under the MIT License or the Apache License, Version 2.0, at your
// option. See LICENSE-MIT and LICENSE-APACHE in the repository root.
//
// SPDX-License-Identifier: MIT OR Apache-2.0
// -----------------------------------------------------------------------------

using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace SN48GX.App;

/// <summary>
/// Makes what Claude's desktop app installs to find the calculator: a bundle of the kind it
/// opens, holding a description and a script that starts the helper.
/// </summary>
internal static class ClaudeConnection
{
    public sealed class Failure() : Exception("The file for Claude couldn't be written.");

    /// <summary>The bundle, written into a folder. It starts the app from where it is now, unless told of another place.</summary>
    public static string Make(string folder, string? executable = null)
    {
        var manifest = McpHelper.Sorted(Manifest)!.ToJsonString(McpHelper.Pretty);
        var script = Script(executable ?? McpHelper.Executable);
        var icon = Icon;

        Directory.CreateDirectory(folder);
        var bundle = Path.Combine(folder, "SN-48GX.mcpb");
        File.Delete(bundle);
        try
        {
            using var zip = ZipFile.Open(bundle, ZipArchiveMode.Create);
            Add(zip, "manifest.json", Plain.GetBytes(manifest));
            Add(zip, "server/connect.cmd", Plain.GetBytes(script));
            if (icon != null) Add(zip, "icon.png", icon);
        }
        catch (Exception problem) when (problem is IOException or UnauthorizedAccessException or InvalidDataException or NotSupportedException)
        {
            throw new Failure();
        }
        return bundle;
    }

    private static readonly UTF8Encoding Plain = new(encoderShouldEmitUTF8Identifier: false);

    private static void Add(ZipArchive zip, string name, byte[] contents)
    {
        using var entry = zip.CreateEntry(name, CompressionLevel.Optimal).Open();
        entry.Write(contents);
    }

    private static JsonObject Manifest
    {
        get
        {
            var tools = new JsonArray();
            foreach (var tool in McpHelper.Tools)
            {
                tools.Add(new JsonObject { ["name"] = tool["name"]?.DeepClone() ?? "", ["description"] = tool["title"]?.DeepClone() ?? "" });
            }
            return new JsonObject
            {
                ["manifest_version"] = "0.3",
                ["name"] = "sn48gx",
                ["display_name"] = "SN-48GX",
                ["version"] = McpHelper.Version ?? "0.0.0",
                ["description"] = "Explore and use the HP 48GX calculator on your screen by talking to Claude.",
                ["long_description"] =
                    "Lets Claude work SN-48GX, the HP 48GX on your PC: run calculations and programs, plot, look through "
                    + "what is stored, and show how things are done on the keys. SN-48GX has to be open, with AI Control "
                    + "allowed in its right-click menu. Nothing leaves your PC except through Claude.",
                ["author"] = new JsonObject { ["name"] = "GigaRip LLC", ["url"] = "https://sn48gx.com" },
                ["homepage"] = "https://sn48gx.com",
                ["icon"] = "icon.png",
                ["server"] = new JsonObject
                {
                    ["type"] = "binary",
                    ["entry_point"] = "server/connect.cmd",
                    // Run by the command processor, as a script is not a program that can be started by itself.
                    ["mcp_config"] = new JsonObject
                    {
                        ["command"] = "cmd.exe", ["args"] = new JsonArray("/d", "/c", "${__dirname}\\server\\connect.cmd"),
                    },
                },
                ["tools"] = tools,
                ["prompts_generated"] = true,
                ["compatibility"] = new JsonObject { ["platforms"] = new JsonArray("win32") },
            };
        }
    }

    /// <summary>Where the installer puts the app, under the user's local application data.</summary>
    private const string Installed = @"%LOCALAPPDATA%\SN48GX\current\SN48GX.exe";

    /// <summary>Finds the app again if it has been moved since.</summary>
    internal static string Script(string executable)
    {
        // A percent sign would otherwise start the name of a variable.
        var path = executable.Replace("%", "%%");
        string[] lines =
        [
            "@echo off",
            "rem Starts the helper inside SN-48GX, wherever the app is now.",
            // A script is read in the code page of the day, which may have no way to write the path.
            .. path.All(char.IsAscii) ? Array.Empty<string>() : ["chcp 65001 >nul 2>&1"],
            $"set \"app={path}\"",
            "if exist \"%app%\" goto start",
            $"set \"app={Installed}\"",
            "if exist \"%app%\" goto start",
            ">&2 echo SN-48GX can't be found. Open it and choose Connect to Claude again.",
            "exit /b 1",
            ":start",
            "\"%app%\" --mcp",
            "exit /b %ERRORLEVEL%",
            "",
        ];
        return string.Join("\r\n", lines);
    }

    /// <summary>The app's icon as a PNG, or nothing if it can't be had.</summary>
    private static byte[]? Icon
    {
        get
        {
            const int side = 256;
            try
            {
                using var file = IconFile();
                if (file == null) return null;
                var decoder = BitmapDecoder.Create(file, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                BitmapSource? image = decoder.Frames.OrderByDescending(frame => frame.PixelWidth).ThenByDescending(frame => frame.Format.BitsPerPixel).FirstOrDefault();
                if (image == null) return null;
                if (image.PixelWidth != side || image.PixelHeight != side)
                {
                    image = new TransformedBitmap(image, new ScaleTransform((double)side / image.PixelWidth, (double)side / image.PixelHeight));
                }
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(image));
                using var data = new MemoryStream();
                encoder.Save(data);
                return data.ToArray();
            }
            catch (Exception problem) when (problem is IOException or UnauthorizedAccessException or NotSupportedException or InvalidOperationException
                or ArgumentException or UriFormatException or COMException or FileFormatException)
            {
                return null;
            }
        }
    }

    /// <summary>The icon inside the app, or else beside it.</summary>
    private static Stream? IconFile()
    {
        if (Application.Current != null)
        {
            try
            {
                var inside = Application.GetResourceStream(new Uri("pack://application:,,,/SN48GX;component/Assets/SN48GX.ico"));
                if (inside != null) return inside.Stream;
            }
            catch (Exception problem) when (problem is IOException or UriFormatException or NotSupportedException or InvalidOperationException)
            {
                // The one beside the app will do.
            }
        }
        var beside = Path.Combine(AppContext.BaseDirectory, "Assets", "SN48GX.ico");
        return File.Exists(beside) ? File.OpenRead(beside) : null;
    }

    // MARK: - Opening it

    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
    private static extern int AssocQueryString(int flags, int kind, string association, string? extra, [Out] char[]? found, ref int length);

    /// <summary>Whether anything is installed to open a file of this kind. Windows offering to look for something doesn't count.</summary>
    public static bool CanBeOpened(string file)
    {
        const int ignoreUnknown = 0x400, executable = 2;
        var length = 0;
        var kind = Path.GetExtension(file);
        // The first call says how long the answer is.
        AssocQueryString(ignoreUnknown, executable, kind, null, null, ref length);
        if (length <= 0) return false;
        var found = new char[length];
        if (AssocQueryString(ignoreUnknown, executable, kind, null, found, ref length) != 0) return false;
        var program = new string(found).TrimEnd('\0');
        return program.Length != 0 && !Path.GetFileName(program).Equals("OpenWith.exe", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Opens it with whatever opens such files, which is Claude's desktop app.</summary>
    public static void Open(string file)
    {
        using var opened = Process.Start(new ProcessStartInfo(file) { UseShellExecute = true });
    }
}
