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
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using SN48GX.Engine;
using Xunit;
using CalcKey = SN48GX.Engine.Key;
using WpfKey = System.Windows.Input.Key;

namespace SN48GX.App.Tests;

/// <summary>A thread of the kind WPF needs, on which a test makes and works a window.</summary>
public sealed class WindowThread
{
    /// <summary>The one thread every test uses, as a process can have only one WPF application.</summary>
    public static readonly WindowThread Shared = new();

    private readonly Dispatcher dispatcher;

    private WindowThread()
    {
        using var ready = new ManualResetEventSlim();
        Dispatcher? made = null;
        var thread = new Thread(() =>
        {
            // The application object is what teaches WPF to find the app's own resources.
            _ = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            made = Dispatcher.CurrentDispatcher;
            ready.Set();
            Dispatcher.Run();
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.IsBackground = true;
        thread.Start();
        ready.Wait();
        dispatcher = made!;
    }

    public void Run(Action body)
    {
        ExceptionDispatchInfo? failure = null;
        dispatcher.Invoke(() =>
        {
            try
            {
                body();
            }
            catch (Exception caught)
            {
                failure = ExceptionDispatchInfo.Capture(caught);
            }
        });
        failure?.Throw();
    }

    /// <summary>
    /// Runs something that waits, as for the calculator to finish. The thread goes on working
    /// the calculator while it does, and this returns when it is done.
    /// </summary>
    public void Run(Func<Task> body)
    {
        var done = dispatcher.InvokeAsync(body).Task.Unwrap();
        done.GetAwaiter().GetResult();
    }
}

/// <summary>
/// The tests that run a calculator share one folder setting, so they take turns. Each gives
/// the calculator a folder of its own, and leaves the real one alone.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class CalculatorCollection
{
    public const string Name = "Calculator";
}

/// <summary>
/// Before any test runs, the calculator's files are pointed away from the real ones, so that
/// a calculator that outlives its test can't save over them.
/// </summary>
internal static class AwayFromTheRealFiles
{
    [System.Runtime.CompilerServices.ModuleInitializer]
    internal static void Point() =>
        Storage.Folder = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "SN48GX-tests-shared");
}

public sealed class OwnFolder : IDisposable
{
    private readonly string real = Storage.Folder;
    public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "SN48GX-tests-" + Guid.NewGuid().ToString("N"));

    public OwnFolder()
    {
        Directory.CreateDirectory(Path);
        Storage.Folder = Path;
    }

    public void Dispose()
    {
        Storage.Folder = real;
        try
        {
            Directory.Delete(Path, recursive: true);
        }
        catch (IOException)
        {
            // Left for the system to clear away.
        }
    }
}

[Collection(CalculatorCollection.Name)]
public sealed class WindowTests : IDisposable
{
    private readonly WindowThread thread = WindowThread.Shared;
    private readonly OwnFolder folder = new();

    public void Dispose() => folder.Dispose();

    /// <summary>Runs the calculator in real time until something is so, or gives up.</summary>
    private static bool Until(CalculatorModel model, Func<bool> isSo, double seconds = 20)
    {
        var watch = Stopwatch.StartNew();
        while (watch.Elapsed.TotalSeconds < seconds)
        {
            model.Frame();
            if (isSo()) return true;
            Thread.Sleep(4);
        }
        return false;
    }

    private static readonly Bitmap Blank = new();

    /// <summary>A new calculator, switched on and waiting at the stack.</summary>
    private static CalculatorModel Started()
    {
        var model = CalculatorModel.Restored();
        Assert.NotNull(model.Rom);
        Assert.True(Until(model, () => model.IsOn && !model.IsBusy && !model.Screen.Equals(Blank)), "It didn't start.");
        // A new calculator asks "Try To Recover Memory?", and is told not to.
        Until(model, () => false, seconds: 1);
        model.KeyDown(CalcKey.F, byAI: true);
        Until(model, () => false, seconds: 0.2);
        model.KeyUp(CalcKey.F);
        Until(model, () => false, seconds: 1);
        Assert.True(Until(model, () => !model.IsBusy), "It didn't settle.");
        return model;
    }

    private void WithWindow(Action<MainWindow, CalculatorModel, AIControl> body) => thread.Run(() =>
    {
        var settings = new Settings();
        var model = Started();
        var control = new AIControl(model, settings);
        var window = new MainWindow(model, control, settings) { Told = [] };
        try
        {
            body(window, model, control);
            Assert.Empty(window.Told);
        }
        finally
        {
            try
            {
                window.Close();
            }
            finally
            {
                control.Stop();
                model.Stop();
            }
        }
    });

    private static Point Middle(CalcKey key)
    {
        var frame = KeyLayout.Frame(key);
        return new Point(frame.Left + frame.Width / 2, frame.Top + frame.Height / 2);
    }

    [Fact]
    public void ClickingAKeyPressesItAndTheDisplayFollows() => WithWindow((window, model, _) =>
    {
        var before = model.Screen;
        Assert.True(window.Front.PressAt(Middle(CalcKey.D7)));
        Assert.Contains(CalcKey.D7, model.HeldKeys);
        Assert.Contains(CalcKey.D7, window.Front.HeldKeys);
        window.Front.ReleaseClicked();
        Assert.Empty(model.HeldKeys);
        // The 7 appears on the command line.
        Assert.True(Until(model, () => !model.IsBusy && !model.Screen.Equals(before)));
        Assert.True(window.Front.Lcd.Screen.Equals(model.Screen));
        Assert.Equal(1, model.UserKeyPresses);
    });

    [Fact]
    public void AClickOnTheCaseIsNotAKey() => WithWindow((window, model, _) =>
    {
        Assert.False(window.Front.PressAt(new Point(8, 400)));
        Assert.Empty(model.HeldKeys);
    });

    [Fact]
    public void ThePCKeyboardHoldsKeysDown() => WithWindow((window, model, _) =>
    {
        var before = model.Screen;
        window.PressFromKeyboard(WpfKey.D5, CalcKey.D5);
        window.PressFromKeyboard(WpfKey.Escape, CalcKey.On);
        Assert.Equal(new[] { CalcKey.D5, CalcKey.On }, model.HeldKeys.OrderBy(key => key));
        // Losing the keyboard lets go of them all.
        window.ReleaseKeys();
        Assert.Empty(model.HeldKeys);
        Assert.True(Until(model, () => !model.IsBusy));
    });

    [Fact]
    public void KeyboardShortcutsNameTheRightKeys()
    {
        Assert.Equal(CalcKey.Enter, MainWindow.Shortcut(WpfKey.Return));
        Assert.Equal(CalcKey.Back, MainWindow.Shortcut(WpfKey.Back));
        Assert.Equal(CalcKey.Del, MainWindow.Shortcut(WpfKey.Delete));
        Assert.Equal(CalcKey.On, MainWindow.Shortcut(WpfKey.Escape));
        Assert.Equal(CalcKey.Left, MainWindow.Shortcut(WpfKey.Left));
        Assert.Equal(CalcKey.Space, MainWindow.Shortcut(WpfKey.Space));
        Assert.Null(MainWindow.Shortcut(WpfKey.F1));
        Assert.Equal(CalcKey.D0, MainWindow.Shortcut("0"));
        Assert.Equal(CalcKey.Multiply, MainWindow.Shortcut("*"));
        Assert.Equal(CalcKey.Quote, MainWindow.Shortcut("'"));
        Assert.Equal(CalcKey.Dot, MainWindow.Shortcut("."));
        Assert.Null(MainWindow.Shortcut("a"));
    }

    [Fact]
    public void TheCaseSaysHowMuchMemoryThereIs() => WithWindow((window, model, _) =>
    {
        Assert.Equal("128K RAM", window.Front.Memory);
        model.SetExpanded(true);
        Assert.True(model.IsExpanded);
        Assert.Equal("256K RAM", window.Front.Memory);
        model.SetBigCard(true);
        Assert.Equal("256K + 4M", window.Front.Memory);
        model.SetBigCard(false);
        model.SetExpanded(false);
        Assert.Equal("128K RAM", window.Front.Memory);
    });

    [Fact]
    public void WhatIsOnTheStackIsThereNextTime() => thread.Run(() =>
    {
        var model = Started();
        Bitmap left;
        try
        {
            foreach (var key in new[] { CalcKey.D4, CalcKey.D2, CalcKey.Enter })
            {
                model.KeyDown(key);
                Until(model, () => false, seconds: 0.1);
                model.KeyUp(key);
                Until(model, () => false, seconds: 0.1);
            }
            Assert.True(Until(model, () => !model.IsBusy));
            left = model.Screen;
            Assert.False(left.Equals(Blank), "Nothing was typed.");
        }
        finally
        {
            model.Stop();
        }
        Assert.True(File.Exists(Path.Combine(folder.Path, "memory.json")));

        var next = CalculatorModel.Restored();
        try
        {
            Assert.True(Until(next, () => !next.IsBusy && next.Screen.Equals(left)), "The stack wasn't kept.");
        }
        finally
        {
            next.Stop();
        }
    });

    [Fact]
    public void SettingsAreKeptBetweenLaunches()
    {
        new Settings { KeyClick = true, AllowAIControl = true, Left = 12.5, Top = -40 }.Save();
        var loaded = Settings.Load();
        Assert.True(loaded.KeyClick);
        Assert.True(loaded.AllowAIControl);
        Assert.Equal(12.5, loaded.Left);
        Assert.Equal(-40, loaded.Top);
        File.WriteAllText(Path.Combine(folder.Path, "settings.json"), "{ not json");
        Assert.False(Settings.Load().KeyClick);
    }

    [Fact]
    public void TheFaceIsDrawnWithItsKeysAndDisplay() => thread.Run(() =>
    {
        var front = new FrontView(1);
        front.Lcd.Screen = Bitmap.Sample;
        var plain = Picture(front);
        if (Environment.GetEnvironmentVariable("SN48GX_TEST_PICTURE") is { Length: > 0 } path)
        {
            var size = Metrics.BodySize;
            var shot = BitmapSource.Create((int)size.Width, (int)size.Height, 96, 96, PixelFormats.Pbgra32, null, plain, (int)size.Width * 4);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(shot));
            using var file = File.Create(path);
            encoder.Save(file);
        }
        // The rim is dark, the menu keys cream and the left shift key purple.
        Assert.InRange(Brightness(plain, 3, 400), 0.05, 0.3);
        Assert.True(Brightness(plain, 49, 330) > 0.8);
        var shift = KeyLayout.Frame(CalcKey.ShiftLeft);
        var purple = Colour(plain, (int)shift.Left + 6, (int)shift.Top + 8);
        Assert.True(purple.B > purple.G && purple.B > 150, purple.ToString());
        // The glass is a light green where nothing is showing, and the display's pixels are dark on it.
        var glass = Colour(plain, (int)Metrics.Glass.Left + 150, (int)Metrics.Glass.Top + 10);
        Assert.True(glass.G > glass.B && glass.G > 120, glass.ToString());
        var dark = 0;
        for (var y = (int)Metrics.Glass.Top + 24; y < (int)Metrics.Glass.Bottom - 16; y++)
        {
            for (var x = (int)Metrics.Glass.Left + 18; x < (int)Metrics.Glass.Right - 18; x++)
            {
                if (Brightness(plain, x, y) < 0.3) dark++;
            }
        }
        Assert.InRange(dark, 1500, 12000);

        // A key held down is drawn differently, and nothing else changes.
        front.HeldKeys = new System.Collections.Generic.HashSet<CalcKey> { CalcKey.Enter };
        var held = Picture(front);
        var enter = KeyLayout.Frame(CalcKey.Enter);
        Assert.NotEqual(
            Colour(plain, (int)(enter.Left + enter.Width / 2), (int)enter.Top + 4),
            Colour(held, (int)(enter.Left + enter.Width / 2), (int)enter.Top + 4));
        Assert.Equal(Colour(plain, 200, 330), Colour(held, 200, 330));

        // The nameplate follows the memory and whether an AI is allowed.
        front.HeldKeys = new System.Collections.Generic.HashSet<CalcKey>();
        front.IsAIAllowed = true;
        var allowed = Picture(front);
        Assert.NotEqual(Row(plain, 36, 170, 200), Row(allowed, 36, 170, 200));
    });

    private static byte[] Picture(FrontView front)
    {
        var size = Metrics.BodySize;
        front.Measure(size);
        front.Arrange(new Rect(size));
        front.UpdateLayout();
        var bitmap = new RenderTargetBitmap((int)size.Width, (int)size.Height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(front);
        var pixels = new byte[(int)size.Width * (int)size.Height * 4];
        bitmap.CopyPixels(pixels, (int)size.Width * 4, 0);
        return pixels;
    }

    private static Color Colour(byte[] picture, int x, int y)
    {
        var index = (y * (int)Metrics.BodySize.Width + x) * 4;
        return Color.FromRgb(picture[index + 2], picture[index + 1], picture[index]);
    }

    private static double Brightness(byte[] picture, int x, int y)
    {
        var colour = Colour(picture, x, y);
        return (colour.R + colour.G + colour.B) / 765.0;
    }

    private static string Row(byte[] picture, int y, int from, int to)
    {
        var width = (int)Metrics.BodySize.Width;
        return Convert.ToHexString(picture, (y * width + from) * 4, (to - from) * 4);
    }
}
