// -----------------------------------------------------------------------------
// Copyright © 2026 GigaRip LLC.
//
// Licensed under the MIT License or the Apache License, Version 2.0, at your
// option. See LICENSE-MIT and LICENSE-APACHE in the repository root.
//
// SPDX-License-Identifier: MIT OR Apache-2.0
// -----------------------------------------------------------------------------

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Microsoft.Win32;
using SN48GX.Engine;
using CalcKey = SN48GX.Engine.Key;
using WpfKey = System.Windows.Input.Key;

namespace SN48GX.App;

internal sealed class MainWindow : Window
{
    /// <summary>Clear room around the case for its shadow.</summary>
    private const double Surround = 44;

    private readonly CalculatorModel model;
    private readonly AIControl control;
    private readonly Settings settings;
    private readonly Updater? updater;
    private MenuItem? updateItem;
    private readonly FrontView front = new();

    /// <summary>The keys of the PC keyboard that are down, with the calculator key each one pressed.</summary>
    private readonly Dictionary<WpfKey, CalcKey> held = [];
    /// <summary>A key that has gone down and whose character is still to come.</summary>
    private WpfKey? pending;

    internal FrontView Front => front;

    /// <param name="updater">Looks for newer versions; left out, the window never asks.</param>
    public MainWindow(CalculatorModel model, AIControl control, Settings settings, Updater? updater = null)
    {
        this.model = model;
        this.control = control;
        this.settings = settings;
        this.updater = updater;

        Title = "SN-48GX";
        Icon = BitmapFrame.Create(new Uri("pack://application:,,,/SN48GX;component/Assets/SN48GX.ico"));
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.CanMinimize;
        SizeToContent = SizeToContent.WidthAndHeight;
        UseLayoutRounding = true;
        Focusable = true;
        PlaceOnScreen();

        // A frameless transparent window gets no shadow from Windows, so it is drawn here.
        var shadow = new Path
        {
            Data = Faceplate.BodyShape,
            Width = Metrics.BodySize.Width,
            Height = Metrics.BodySize.Height,
            Fill = Brushes.Black,
            Opacity = 0.5,
            IsHitTestVisible = false,
            Effect = new BlurEffect { Radius = 30, KernelType = KernelType.Gaussian },
            RenderTransform = new TranslateTransform(0, 10),
        };

        var root = new Grid
        {
            Width = Metrics.BodySize.Width + 2 * Surround, Height = Metrics.BodySize.Height + 2 * Surround,
        };
        foreach (var layer in new FrameworkElement[] { shadow, front })
        {
            layer.HorizontalAlignment = HorizontalAlignment.Center;
            layer.VerticalAlignment = VerticalAlignment.Center;
            root.Children.Add(layer);
        }
        Content = root;

        // With no title bar, the window controls live in a right-click menu on the case.
        ContextMenu = new ContextMenu();
        ContextMenu.Opened += (_, _) => FillMenu();
        FillMenu();
        if (updater is { IsAvailable: true })
        {
            updater.BecameReady += FillMenu;
            Loaded += async (_, _) => await WatchForUpdates();
        }

        front.KeyPressed += key => model.KeyDown(key);
        front.KeyReleased += model.KeyUp;
        front.MemoryClicked += ShowMemoryChoices;
        model.KeyWentDown += KeySound.Play;
        model.Changed += Present;
        model.Problem += Tell;
        control.Changed += Present;
        Present();

        Loaded += (_, _) => Keyboard.Focus(this);
        Deactivated += (_, _) => ReleaseKeys();
        Closing += (_, _) =>
        {
            ReleaseKeys();
            // A window that was never shown has no place.
            if (WindowState == WindowState.Normal && double.IsFinite(Left) && double.IsFinite(Top))
            {
                settings.Left = Left;
                settings.Top = Top;
            }
            settings.Save();
            control.Stop();
            model.Stop();
        };
    }

    /// <summary>Back where it was last time, if that is still on a screen. Otherwise in the middle.</summary>
    private void PlaceOnScreen()
    {
        var screens = new Rect(
            SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop,
            SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
        if (settings.Left is { } left && settings.Top is { } top
            && screens.IntersectsWith(new Rect(left + Surround, top + Surround, Metrics.BodySize.Width, 60)))
        {
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = left;
            Top = top;
        }
        else
        {
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }
    }

    /// <summary>Puts on the face what the model has to show.</summary>
    private void Present()
    {
        front.Lcd.Screen = model.Screen;
        // The transmit annunciator is the 48's own sign that something outside is driving it, as
        // in a transfer, so it is lit while an AI is at the keys.
        front.Lcd.Annunciators = model.Annunciators
            | (model.AIIsAtTheKeys ? Annunciators.Transmitting : 0);
        front.HeldKeys = model.HeldKeys;
        front.Memory = Memory;
        front.IsAIAllowed = control.IsAllowed;
    }

    /// <summary>What is printed on the case.</summary>
    private string Memory
    {
        get
        {
            var own = model.IsExpanded ? "256K" : "128K";
            return model.HasBigCard ? own + " + 4M" : own + " RAM";
        }
    }

    /// <summary>
    /// Set by tests, which have nobody to dismiss a dialog. What would have been shown is
    /// listed here in its place.
    /// </summary>
    internal System.Collections.Generic.List<string>? Told { get; set; }

    private void Tell(string title, string reason)
    {
        if (Told != null)
        {
            Told.Add(title + ": " + reason);
            return;
        }
        MessageBox.Show(this, reason, title, MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    // ---- Menu ----

    private static MenuItem Item(string header, Action? action = null, bool? isChecked = null, bool enabled = true)
    {
        var item = new MenuItem { Header = header, IsEnabled = enabled, IsChecked = isChecked ?? false };
        if (action != null) item.Click += (_, _) => action();
        return item;
    }

    private static MenuItem Submenu(string header, params object[] items)
    {
        var menu = new MenuItem { Header = header };
        foreach (var item in items) menu.Items.Add(item);
        return menu;
    }

    /// <summary>The menu is made afresh each time it opens, as much of it says how things stand.</summary>
    private void FillMenu()
    {
        var items = ContextMenu!.Items;
        items.Clear();
        items.Add(Item("About SN-48GX", ShowAbout));
        if (updater is { IsAvailable: true })
        {
            updateItem = Item(
                updater.ReadyVersion is { } version ? $"Restart to Update to {version}" : "Check for Updates…",
                async () => await CheckForUpdates());
            items.Add(updateItem);
        }
        items.Add(Item("Minimize", () => WindowState = WindowState.Minimized));
        items.Add(new Separator());
        items.Add(Item("Key Click", ToggleKeyClick, settings.KeyClick));
        items.Add(new Separator());
        items.Add(Submenu("Memory", MemoryChoices()));
        items.Add(Submenu("AI Control", AIChoices()));
        items.Add(Item("Choose ROM…", ChooseRom));
        items.Add(Item("Reset Calculator", model.Reset));
        items.Add(new Separator());
        var quit = Item("Quit SN-48GX", Close);
        quit.InputGestureText = "Ctrl+W";
        items.Add(quit);
    }

    private void ToggleKeyClick()
    {
        settings.KeyClick = !settings.KeyClick;
        KeySound.IsEnabled = settings.KeyClick;
        settings.Save();
    }

    private object[] MemoryChoices() =>
    [
        Item("128K", () => ChooseExpanded(false), !model.IsExpanded),
        Item("256K, with a Memory Card", () => ChooseExpanded(true), model.IsExpanded),
        new Separator(),
        Item("4 MB Card in Port 2", () => model.SetBigCard(!model.HasBigCard), model.HasBigCard),
    ];

    private void ChooseExpanded(bool expanded)
    {
        if (expanded)
        {
            model.SetExpanded(true);
        }
        else if (model.IsExpanded)
        {
            var answer = MessageBox.Show(
                this, "Everything stored is kept if it fits in 128K. If it doesn't, nothing is changed.",
                "Go back to 128K?", MessageBoxButton.OKCancel, MessageBoxImage.Question);
            if (answer == MessageBoxResult.OK) model.SetExpanded(false);
        }
    }

    /// <summary>The memory size printed on the case doubles as a menu to change it.</summary>
    private void ShowMemoryChoices()
    {
        var menu = new ContextMenu
        {
            PlacementTarget = front,
            Placement = PlacementMode.Relative,
            HorizontalOffset = Metrics.MemoryLabel.Left,
            VerticalOffset = Metrics.MemoryLabel.Bottom,
        };
        foreach (var item in MemoryChoices()) menu.Items.Add(item);
        menu.IsOpen = true;
    }

    private object[] AIChoices()
    {
        var undo = control.Undoable.Count > 0 ? $"Undo the AI's {control.Undoable[^1].What}" : "Undo the AI's Last Change";
        var kept = Submenu("Go Back to Before an AI's Changes");
        foreach (var memory in control.KeptMemories)
        {
            kept.Items.Add(Item(memory.Date.ToLocalTime().ToString("d MMM yyyy, h:mm tt"), () => control.GoBack(memory)));
        }
        kept.IsEnabled = control.KeptMemories.Count > 0;
        return
        [
            Item("Allow an AI to Use the Calculator", () => control.Allow(!control.IsAllowed), control.IsAllowed),
            new Separator(),
            Item("Connect to Claude…", control.ConnectToClaude),
            Submenu(
                "Other AI Apps",
                // What is copied names where the app is, so it is no use if that won't last.
                Item("Copy Command for Claude Code", () => Copy(McpHelper.Command)),
                Item("Copy Settings for ChatGPT and Codex", () => Copy(McpHelper.CodexSettings)),
                Item("Copy Settings as JSON", () => Copy(McpHelper.Settings))),
            new Separator(),
            Item(undo, control.Undo, enabled: control.Undoable.Count > 0),
            kept,
        ];
    }

    private void Copy(string text)
    {
        if (!control.PlacementLasts()) return;
        try
        {
            Clipboard.SetText(text);
        }
        catch (System.Runtime.InteropServices.ExternalException)
        {
            // Another program has the clipboard open. Asking again will do.
        }
    }

    private void ChooseRom()
    {
        var panel = new OpenFileDialog
        {
            Title = "Choose an HP 48GX ROM image, or a zip archive of one.",
            Filter = "All files (*.*)|*.*",
            CheckFileExists = true,
        };
        if (panel.ShowDialog(this) == true) model.UseRom(panel.FileName);
    }

    // ---- Updates ----

    /// <summary>
    /// Looks quietly soon after launch and once a day after that. A version found is
    /// downloaded and goes in when the calculator is next closed; nothing interrupts.
    /// </summary>
    private async Task WatchForUpdates()
    {
        await Task.Delay(TimeSpan.FromSeconds(5));
        while (updater is { ReadyVersion: null })
        {
            await updater.Check();
            await Task.Delay(TimeSpan.FromDays(1));
        }
    }

    /// <summary>The menu command: looks now and says what it found.</summary>
    private async Task CheckForUpdates()
    {
        if (updater == null) return;
        if (updateItem != null) updateItem.IsEnabled = false;
        var outcome = await updater.Check();
        if (updateItem != null) updateItem.IsEnabled = true;
        var current = Assembly.GetExecutingAssembly().GetName().Version?.ToString(3);
        switch (outcome)
        {
            case UpdateOutcome.Current:
                MessageBox.Show(
                    this, $"SN-48GX {current} is the newest version.", "SN-48GX",
                    MessageBoxButton.OK, MessageBoxImage.None);
                break;
            case UpdateOutcome.Failed:
                MessageBox.Show(
                    this, $"SN-48GX couldn't check for updates.\n\n{updater.Failure}", "SN-48GX",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                break;
            case UpdateOutcome.Ready:
                var notes = updater.ReadyNotes;
                var answer = MessageBox.Show(
                    this,
                    $"SN-48GX {updater.ReadyVersion} is ready to install. You have {current}.\n\n"
                    + (notes.Length > 0 ? notes + "\n\n" : "")
                    + "Restart SN-48GX now? Otherwise it is installed when you quit.",
                    "SN-48GX", MessageBoxButton.YesNo, MessageBoxImage.None);
                if (answer == MessageBoxResult.Yes)
                {
                    // Closing the usual way keeps the settings; the swap happens once the app has gone.
                    updater.RestartAfterwards = true;
                    Close();
                }
                break;
        }
    }

    private void ShowAbout()
    {
        var version = Assembly.GetExecutingAssembly().GetName().Version;
        MessageBox.Show(
            this,
            $"SN-48GX\nVersion {version?.ToString(3)}\n\nAn HP 48GX graphing calculator.\n\n"
            + "Copyright © 2026 GigaRip LLC\nThe calculator's ROM is copyright Hewlett-Packard.",
            "About SN-48GX", MessageBoxButton.OK, MessageBoxImage.None);
    }

    // ---- Pointer ----

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (e.Handled || e.ButtonState != MouseButtonState.Pressed) return;
        // The case itself is the drag handle. Keys still take their own clicks.
        try
        {
            DragMove();
        }
        catch (InvalidOperationException)
        {
            // The button came up before the drag began.
        }
    }

    // ---- Keyboard ----

    /// <summary>PC keyboard shortcuts for the unshifted keys that type a character.</summary>
    internal static CalcKey? Shortcut(string characters) => characters switch
    {
        "0" => CalcKey.D0,
        "1" => CalcKey.D1,
        "2" => CalcKey.D2,
        "3" => CalcKey.D3,
        "4" => CalcKey.D4,
        "5" => CalcKey.D5,
        "6" => CalcKey.D6,
        "7" => CalcKey.D7,
        "8" => CalcKey.D8,
        "9" => CalcKey.D9,
        "+" => CalcKey.Add,
        "-" => CalcKey.Subtract,
        "*" => CalcKey.Multiply,
        "/" => CalcKey.Divide,
        "." => CalcKey.Dot,
        "'" => CalcKey.Quote,
        _ => null,
    };

    /// <summary>The shortcuts that are keys in their own right.</summary>
    internal static CalcKey? Shortcut(WpfKey key) => key switch
    {
        WpfKey.Return => CalcKey.Enter,
        WpfKey.Back => CalcKey.Back,
        WpfKey.Delete => CalcKey.Del,
        WpfKey.Escape => CalcKey.On,
        WpfKey.Up => CalcKey.Up,
        WpfKey.Down => CalcKey.Down,
        WpfKey.Left => CalcKey.Left,
        WpfKey.Right => CalcKey.Right,
        WpfKey.Space => CalcKey.Space,
        _ => null,
    };

    // Down and up are reported separately so a key can be held; the system's own key
    // repeat is left out. A key that types a character is known by that character, which
    // arrives just after the key goes down.
    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        var key = e.Key == WpfKey.System ? e.SystemKey : e.Key;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
        {
            // There is no window to close separately from the app, so Ctrl-W quits.
            if (key == WpfKey.W && !e.IsRepeat)
            {
                e.Handled = true;
                Close();
            }
            return;
        }
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Alt)) return;
        if (e.IsRepeat)
        {
            e.Handled = held.ContainsKey(key);
            return;
        }
        if (Shortcut(key) is { } calculatorKey)
        {
            pending = null;
            e.Handled = true;
            PressFromKeyboard(key, calculatorKey);
        }
        else
        {
            pending = key;
        }
    }

    protected override void OnPreviewTextInput(TextCompositionEventArgs e)
    {
        base.OnPreviewTextInput(e);
        if (pending is not { } key) return;
        pending = null;
        if (Shortcut(e.Text) is not { } calculatorKey) return;
        e.Handled = true;
        PressFromKeyboard(key, calculatorKey);
    }

    protected override void OnPreviewKeyUp(KeyEventArgs e)
    {
        base.OnPreviewKeyUp(e);
        var key = e.Key == WpfKey.System ? e.SystemKey : e.Key;
        if (pending == key) pending = null;
        if (!held.Remove(key, out var calculatorKey)) return;
        e.Handled = true;
        model.KeyUp(calculatorKey);
    }

    internal void PressFromKeyboard(WpfKey key, CalcKey calculatorKey)
    {
        held[key] = calculatorKey;
        model.KeyDown(calculatorKey);
    }

    /// <summary>Lets go of every key held on the PC keyboard, as when the window loses the keyboard.</summary>
    internal void ReleaseKeys()
    {
        pending = null;
        foreach (var calculatorKey in held.Values.ToList()) model.KeyUp(calculatorKey);
        held.Clear();
        front.ReleaseClicked();
    }
}
