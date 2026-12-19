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
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SN48GX.Engine;
using Velopack;

namespace SN48GX.App;

/// <summary>
/// The same program is both the calculator and, when an AI starts it with <c>--mcp</c>, the helper
/// that the AI talks to. The helper has no window, and passes on what it is asked to the
/// calculator on the screen.
/// </summary>
internal static class Program
{
    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr window);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr window, int command);

    private const int Restore = 9;

    [STAThread]
    private static int Main(string[] arguments)
    {
        // The installer and its updater start the app with orders of their own, when it is
        // installed, updated or removed. This carries them out, and must come first.
        VelopackApp.Build().Run();

        if (arguments.FirstOrDefault() == "--mcp") return McpHelper.Run();

        // SN48GX --render <folder> draws the face to a PNG file and exits. Used for screenshots.
        if (arguments.Length >= 2 && arguments[0] == "--render") return Render(arguments[1]);

        // One calculator, with one memory: a second launch brings the first to the front.
        using var single = new Mutex(true, @"Local\SN48GX.GigaRip", out var first);
        if (!first)
        {
            var mine = Environment.ProcessId;
            var running = Process.GetProcessesByName(Process.GetCurrentProcess().ProcessName)
                .FirstOrDefault(process => process.Id != mine && process.MainWindowHandle != IntPtr.Zero);
            if (running != null)
            {
                ShowWindow(running.MainWindowHandle, Restore);
                SetForegroundWindow(running.MainWindowHandle);
            }
            return 0;
        }

        var application = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
        var settings = Settings.Load();
        KeySound.IsEnabled = settings.KeyClick;
        var model = CalculatorModel.Restored();
        var control = new AIControl(model, settings);
        control.Resume();
        var updater = new Updater();
        var result = application.Run(new MainWindow(model, control, settings, updater));
        updater.ApplyOnExit();
        return result;
    }

    /// <summary>What the README's screenshot shows, which needs no ROM.</summary>
    private static int Render(string folder)
    {
        const double scale = 2;
        var front = new FrontView(scale);
        front.Lcd.Screen = Bitmap.Sample;
        var size = Metrics.BodySize;
        front.Measure(size);
        front.Arrange(new Rect(size));
        front.UpdateLayout();
        var bitmap = new RenderTargetBitmap(
            (int)(size.Width * scale), (int)(size.Height * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        bitmap.Render(front);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        Directory.CreateDirectory(folder);
        using var file = File.Create(Path.Combine(folder, "front.png"));
        encoder.Save(file);
        return 0;
    }
}
