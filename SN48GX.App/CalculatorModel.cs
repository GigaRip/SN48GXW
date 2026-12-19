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
using System.Diagnostics;
using System.Linq;
using System.Windows.Media;
using System.Windows.Threading;
using SN48GX.Engine;

namespace SN48GX.App;

/// <summary>Runs the emulated machine in real time, and passes keys to it and its display to the face.</summary>
internal sealed class CalculatorModel
{
    private const double FrameRate = 60.0;
    /// <summary>
    /// How many frames a key stays down or up at least. A click can be over sooner than the
    /// ROM looks at the keyboard.
    /// </summary>
    private const int FramesPerKeyEvent = 3;
    private const double SecondsBetweenSaves = 30.0;
    private const double LongestAway = 10.0 * 365 * 24 * 3600;

    public Bitmap Screen { get; private set; }
    public Annunciators Annunciators { get; private set; }
    private readonly HashSet<Key> heldKeys = [];
    /// <summary>Keys now down, whether by the mouse or on the PC keyboard.</summary>
    public IReadOnlySet<Key> HeldKeys => heldKeys;
    /// <summary>True while a memory card is doubling the calculator's 128K.</summary>
    public bool IsExpanded { get; private set; }
    /// <summary>True while there is a 4 MB card in port 2.</summary>
    public bool HasBigCard { get; private set; }

    /// <summary>Something the face shows has changed.</summary>
    public event Action? Changed;
    /// <summary>What was last asked for can't be done: a title, and the reason.</summary>
    public event Action<string, string>? Problem;
    /// <summary>A key went down, whoever pressed it.</summary>
    public event Action? KeyWentDown;

    private Saturn? processor;
    private string romVersion = "";
    /// <summary>The ROM now running, for reading its fonts.</summary>
    public ROM? Rom { get; private set; }
    /// <summary>Keys still to be typed faster than anyone could, for an AI.</summary>
    private List<Key> typing = [];
    private int keysPerFrame = 1;
    private Key? lastTyped;
    private readonly Queue<(Key Key, bool Down)> keyEvents = new();
    private int framesSinceKeyEvent;
    /// <summary>
    /// When the last frame was, in seconds on a clock that counts while the PC sleeps, and
    /// takes no notice of its clock being set.
    /// </summary>
    private double lastFrame = Now;
    private DateTime lastSave = DateTime.UtcNow;
    private DispatcherTimer? timer;
    private bool isRunning;
    /// <summary>True while an AI is pressing keys or typing, which the face shows.</summary>
    public bool AIIsAtTheKeys { get; private set; }
    /// <summary>Set when the user presses a key while an AI is at the keys, which stops the AI.</summary>
    public bool UserTookOver { get; private set; }
    /// <summary>Counts the keys the user has pressed, to tell whether they have used the calculator since an AI did.</summary>
    public int UserKeyPresses { get; private set; }
    /// <summary>
    /// Changes when the machine is replaced, as by another ROM or a memory card. A snapshot
    /// from before can't be put back.
    /// </summary>
    private int generation;

    private static double Now => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;

    /// <summary>A face showing a given screen with nothing behind it, as for a screenshot.</summary>
    public CalculatorModel(Bitmap? screen = null)
    {
        Screen = screen ?? new Bitmap();
    }

    /// <summary>The calculator as it was left, or a new one.</summary>
    public static CalculatorModel Restored()
    {
        var model = new CalculatorModel();
        if (Storage.LoadROM() is { } rom) model.Start(rom);
        return model;
    }

    private void Report(string title, Exception failure) => Problem?.Invoke(title, failure.Message);

    /// <summary>Tells the user of something that can't be done, for whatever else works the calculator.</summary>
    internal void Report(string title, string reason) => Problem?.Invoke(title, reason);

    // ---- ROM ----

    /// <summary>Changes to an HP 48GX ROM image, or a zip archive of one, that the user chose.</summary>
    public void UseRom(string path)
    {
        // The memory belongs to the ROM now running, so it is saved before changing.
        Save();
        try
        {
            Start(Storage.AdoptROM(path));
        }
        catch (Exception failure)
        {
            Report("The ROM can't be used", failure);
        }
    }

    // ---- Memory ----

    /// <summary>Gives the calculator 256K, or takes it back to 128K, keeping all that is in it.</summary>
    public void SetExpanded(bool expanded)
    {
        if (expanded == IsExpanded) return;
        ChangeMemory(machine => MemoryExpansion.Change(machine, toExpanded: expanded));
    }

    /// <summary>Puts the 4 MB card in port 2, or takes it out. It keeps what is on it either way.</summary>
    public void SetBigCard(bool isIn)
    {
        if (isIn == HasBigCard) return;
        ChangeMemory(machine =>
        {
            // Saved first, as what is on the card leaves with it.
            Save();
            if (machine.Hardware.BigCardIsUnsaved) throw new MemoryExpansion.Problem(MemoryExpansion.ProblemKind.Unsaved);
            return MemoryExpansion.Change(machine, bigCard: isIn ? Storage.LoadBigCard() : null);
        });
    }

    private void ChangeMemory(Func<Saturn, Saturn> change)
    {
        if (processor == null) return;
        try
        {
            processor = change(processor);
            generation++;
            keyEvents.Clear();
            StopTyping();
            Save();
            Refresh();
        }
        catch (Exception failure)
        {
            Report("The memory can't be changed", failure);
        }
    }

    // ---- Starting ----

    /// <summary>Starts the machine. Its memory is kept unless it was left by a different ROM version.</summary>
    private void Start(ROM rom)
    {
        var memory = Storage.LoadMemory(rom);
        var hardware = new Hardware(rom, memory?.Hardware);
        processor = new Saturn(hardware, memory?.Processor);
        romVersion = rom.Version;
        Rom = rom;
        generation++;
        keyEvents.Clear();
        StopTyping();
        // The first frame makes up the time since it was saved, which keeps its clock right.
        // Beyond ten years the date is more likely wrong than the calculator neglected.
        var away = memory is { } left ? (DateTimeOffset.UtcNow - left.Date).TotalSeconds : 0;
        lastFrame = Now - (away is >= 0 and <= LongestAway ? away : 0);
        lastSave = DateTime.UtcNow;
        Run();
    }

    /// <summary>
    /// Sets the machine going, if it isn't. A frame is run as each picture is drawn, and by a
    /// timer too, so that it runs on while the window is minimized.
    /// </summary>
    private void Run()
    {
        if (isRunning || Dispatcher.FromThread(System.Threading.Thread.CurrentThread) == null) return;
        isRunning = true;
        CompositionTarget.Rendering += Tick;
        timer = new DispatcherTimer(TimeSpan.FromMilliseconds(10), DispatcherPriority.Background, Tick, Dispatcher.CurrentDispatcher);
    }

    private double lastTick;

    private void Tick(object? sender, EventArgs e)
    {
        // Pictures may be drawn more often than the calculator's sixty frames a second.
        var now = Now;
        if (now - lastTick < 0.9 / FrameRate) return;
        lastTick = now;
        Frame();
    }

    /// <summary>Stops for good, saving what there is to save.</summary>
    public void Stop()
    {
        Save();
        if (isRunning) CompositionTarget.Rendering -= Tick;
        timer?.Stop();
        isRunning = false;
        processor = null;
    }

    /// <summary>Restarts the processor, leaving the RAM for the ROM to recover if it can.</summary>
    public void Reset()
    {
        if (processor == null) return;
        processor.Hardware.ResetConfiguration();
        processor.State = new SaturnState();
    }

    public void Save()
    {
        if (processor == null) return;
        Storage.Save(processor, romVersion);
        lastSave = DateTime.UtcNow;
    }

    // ---- Running ----

    /// <summary>One sixtieth of a second of the calculator's life, or as long as it has really been.</summary>
    internal void Frame()
    {
        if (processor == null) return;
        framesSinceKeyEvent++;
        if (framesSinceKeyEvent >= FramesPerKeyEvent && keyEvents.Count > 0)
        {
            var (key, down) = keyEvents.Dequeue();
            framesSinceKeyEvent = 0;
            processor.Hardware.SetKey(key, down);
            processor.KeysChanged(down);
        }

        TypeNextKeys(processor);

        var now = Now;
        var elapsed = now - lastFrame;
        lastFrame = now;
        // A long gap, as when the PC has slept, is made up at once if the calculator slept
        // through it too. If it was busy, it carries on from where it was, with its clock right.
        processor.Run((long)(elapsed * Hardware.ClockRate), Hardware.ClockRate / 4);

        Refresh();
        if (Math.Abs((DateTime.UtcNow - lastSave).TotalSeconds) > SecondsBetweenSaves) Save();
    }

    /// <summary>Views are redrawn only when what they show has changed.</summary>
    private void Refresh()
    {
        if (processor == null) return;
        var changed = heldChanged;
        heldChanged = false;
        var newScreen = processor.Hardware.Screen;
        if (!newScreen.Equals(Screen))
        {
            Screen = newScreen;
            changed = true;
        }
        var newAnnunciators = processor.Hardware.Annunciators;
        if (newAnnunciators != Annunciators)
        {
            Annunciators = newAnnunciators;
            changed = true;
        }
        if (processor.Hardware.CardIsMerged != IsExpanded)
        {
            IsExpanded = !IsExpanded;
            changed = true;
        }
        if (processor.Hardware.HasBigCard != HasBigCard)
        {
            HasBigCard = !HasBigCard;
            changed = true;
        }
        if (changed) Changed?.Invoke();
    }

    private bool heldChanged;

    // ---- Keys ----

    public void KeyDown(Key key, bool byAI = false)
    {
        if (!heldKeys.Add(key)) return;
        if (!byAI)
        {
            UserKeyPresses++;
            // The user's key goes through, and whatever the AI had still to type doesn't.
            if (AIIsAtTheKeys && !UserTookOver)
            {
                UserTookOver = true;
                StopTyping();
            }
        }
        KeyWentDown?.Invoke();
        if (processor != null) keyEvents.Enqueue((key, true));
        Changed?.Invoke();
    }

    public void KeyUp(Key key)
    {
        if (!heldKeys.Remove(key)) return;
        if (processor != null) keyEvents.Enqueue((key, false));
        Changed?.Invoke();
    }

    // ---- For an AI ----

    public bool IsOn => processor?.Hardware.IsOn ?? false;

    /// <summary>Whether it is calculating, or has keys still to come.</summary>
    public bool IsBusy =>
        processor != null && (typing.Count > 0 || keyEvents.Count > 0 || !processor.State.Asleep
            || processor.Hardware.Annunciators.HasFlag(Annunciators.Busy));

    /// <summary>The calculator as it is now, to be worked without touching this one.</summary>
    public Saturn? CopyOfMachine() =>
        processor == null ? null : new Saturn(processor.Hardware.Copy(), processor.State);

    public void AIBegins()
    {
        AIIsAtTheKeys = true;
        UserTookOver = false;
        Changed?.Invoke();
    }

    public void AIEnds()
    {
        AIIsAtTheKeys = false;
        UserTookOver = false;
        Changed?.Invoke();
    }

    /// <summary>The whole machine at a moment, to be put back exactly.</summary>
    public sealed class Snapshot
    {
        internal Saturn Processor { get; init; } = null!;
        /// <summary>The time its clock was at.</summary>
        internal double Taken { get; init; }
        internal int Generation { get; init; }
    }

    public Snapshot? TakeSnapshot() =>
        CopyOfMachine() is { } copy ? new Snapshot { Processor = copy, Taken = lastFrame, Generation = generation } : null;

    /// <summary>
    /// Puts the machine back as it was, and says whether it could. It runs on from when the
    /// snapshot was taken, as when the app opens, which brings its clock up to now.
    /// </summary>
    public bool Restore(Snapshot snapshot)
    {
        if (processor == null || snapshot.Generation != generation) return false;
        var restored = new Saturn(snapshot.Processor.Hardware.Copy(), snapshot.Processor.State);
        // What is saved of the card may be newer than the snapshot.
        restored.Hardware.BigCardMayHaveChanged();
        processor = restored;
        keyEvents.Clear();
        StopTyping();
        heldKeys.Clear();
        lastFrame = snapshot.Taken;
        Save();
        Changed?.Invoke();
        return true;
    }

    /// <summary>Types a long text in some seconds, which at a person's speed would take minutes.</summary>
    public void Type(IEnumerable<Key> keys)
    {
        typing = keys.ToList();
        keysPerFrame = typing.Count / 400 + 1;
    }

    public void StopTyping()
    {
        typing = [];
        if (lastTyped is { } key && heldKeys.Remove(key)) heldChanged = true;
        lastTyped = null;
    }

    private void TypeNextKeys(Saturn machine)
    {
        if (lastTyped is { } shown && heldKeys.Remove(shown)) heldChanged = true;
        lastTyped = null;
        var next = typing.Take(keysPerFrame).ToList();
        foreach (var key in next)
        {
            var cycles = machine.Cycles;
            machine.Press([key]);
            // None of that time has really passed, so the calculator's clock is put back.
            machine.Hardware.RewindClock(machine.Cycles - cycles);
        }
        // The last of them shows as pressed until the next frame.
        if (next.Count > 0 && heldKeys.Add(next[^1]))
        {
            lastTyped = next[^1];
            heldChanged = true;
        }
        typing.RemoveRange(0, next.Count);
    }

    /// <summary>Keeps a copy of the memory as it is, to go back to if what an AI does is not wanted.</summary>
    public void KeepForLater()
    {
        Save();
        Storage.KeepMemory();
    }

    /// <summary>Puts the memory back as it was when a copy was kept. The memory it replaces is kept too.</summary>
    public void GoBack(Storage.KeptMemory copy)
    {
        if (Rom is not { } rom) return;
        try
        {
            KeepForLater();
            Storage.Restore(copy, rom);
            Start(rom);
        }
        catch (Exception failure)
        {
            Report("The memory can't be put back", failure);
        }
    }
}
