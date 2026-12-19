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
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using SN48GX.Engine;

namespace SN48GX.App;

/// <summary>The calculator as it was before something an AI did.</summary>
/// <param name="Before">The whole machine, to be put back.</param>
/// <param name="What">What it did, as the menu names it.</param>
/// <param name="UserKeyPresses">The keys the user had pressed by the time it finished, to tell whether they have pressed one since.</param>
internal sealed record Undoable(CalculatorModel.Snapshot Before, string What, int UserKeyPresses);

/// <summary>
/// Lets an AI work the calculator on the screen, while the user allows it. This carries out the
/// tools that <see cref="McpHelper"/> offers. It belongs to the thread the window is on, where
/// each request from the helper is carried out.
/// </summary>
internal sealed class AIControl
{
    /// <summary>The longest a tool waits for the calculator, in seconds. AI apps give up after a while.</summary>
    public const double LongestWait = 45.0;

    public sealed class Request
    {
        /// <summary>Stands for one run of the helper.</summary>
        [JsonRequired] public string Session { get; set; } = "";
        [JsonRequired] public string Tool { get; set; } = "";
        [JsonRequired] public Arguments Arguments { get; set; } = new();
    }

    public sealed class Arguments
    {
        public List<string>? Keys { get; set; }
        public string? Text { get; set; }
        public double? Wait { get; set; }
        public bool? Slow { get; set; }
        public string? Name { get; set; }
        public string? Directory { get; set; }
        public bool? Force { get; set; }
    }

    [method: JsonConstructor]
    public sealed class Answer(string text, byte[]? picture = null, bool isError = false)
    {
        [JsonRequired] public string Text { get; set; } = text;
        /// <summary>A picture of the display, as a PNG.</summary>
        public byte[]? Picture { get; set; } = picture;
        [JsonRequired] public bool IsError { get; set; } = isError;

        public byte[] Encoded() => JsonSerializer.SerializeToUtf8Bytes(this, McpHelper.Private);

        /// <summary>Nothing if it isn't an answer.</summary>
        public static Answer? Decoded(byte[] data)
        {
            try
            {
                return JsonSerializer.Deserialize<Answer>(data, McpHelper.Private) is { Text: not null } answer ? answer : null;
            }
            catch (JsonException)
            {
                return null;
            }
        }
    }

    public sealed class Refusal(string reason) : Exception(reason);

    /// <summary>The user pressed a key while the AI was at the keys.</summary>
    private sealed class TookOver : Exception;

    /// <summary>How many of an AI's changes can be undone, the latest last. Each holds a copy of the memory.</summary>
    public const int MostUndoable = 20;

    public bool IsAllowed { get; private set; }
    public IReadOnlyList<Storage.KeptMemory> KeptMemories { get; private set; } = Storage.KeptMemories;
    private readonly List<Undoable> undoable = [];
    public IReadOnlyList<Undoable> Undoable => undoable;

    /// <summary>Raised when <see cref="IsAllowed"/>, <see cref="Undoable"/> or <see cref="KeptMemories"/> change.</summary>
    public event Action? Changed;

    private readonly CalculatorModel model;
    private readonly Settings settings;
    /// <summary>The thread that the calculator runs on, where the helper's requests are carried out.</summary>
    private readonly Dispatcher dispatcher = Dispatcher.CurrentDispatcher;
    private ControlListener? listener;
    private bool isWorking;
    private readonly HashSet<string> sessions = [];
    private (string Version, ScreenReader Reader)? reader;

    public AIControl(CalculatorModel model, Settings settings)
    {
        this.model = model;
        this.settings = settings;
    }

    // MARK: - Allowing it

    /// <summary>Carries on as it was left when the app last quit.</summary>
    public void Resume()
    {
        if (settings.AllowAIControl) Allow(true);
    }

    public void Allow(bool allowed)
    {
        if (allowed == IsAllowed) return;
        if (allowed)
        {
            try
            {
                listener = new ControlListener(request => dispatcher.InvokeAsync(() => Respond(request)).Task.Unwrap());
            }
            catch (ControlListener.Failure failure)
            {
                model.Report("AI control can't be turned on", failure.Message);
                return;
            }
        }
        else
        {
            listener?.Stop();
            listener = null;
            model.StopTyping();
        }
        IsAllowed = allowed;
        settings.AllowAIControl = allowed;
        settings.Save();
        Changed?.Invoke();
    }

    /// <summary>
    /// Stops listening, for when the window closes. Whether it is allowed next time is left as
    /// it was.
    /// </summary>
    public void Stop()
    {
        listener?.Stop();
        listener = null;
        model.StopTyping();
        IsAllowed = false;
    }

    /// <summary>
    /// Hands Claude's desktop app what it needs to find the calculator, which it asks the user
    /// to confirm. Asking for this is taken as allowing it.
    /// </summary>
    public void ConnectToClaude()
    {
        if (!PlacementLasts()) return;
        Allow(true);
        if (!IsAllowed) return;
        try
        {
            var bundle = ClaudeConnection.Make(Storage.Folder);
            if (!ClaudeConnection.CanBeOpened(bundle))
            {
                model.Report("Claude's desktop app isn't installed", "Get it from claude.com/download, then choose Connect to Claude again.");
                return;
            }
            ClaudeConnection.Open(bundle);
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException or ClaudeConnection.Failure
            or Win32Exception or InvalidOperationException or NotSupportedException)
        {
            model.Report("The connection to Claude couldn't be made", failure.Message);
        }
    }

    /// <summary>Whether AI apps can be told where the app is. If not, the user is told why.</summary>
    public bool PlacementLasts()
    {
        if (McpHelper.PlacementProblem is not { } problem) return true;
        model.Report("Put SN-48GX somewhere it will stay first", problem);
        return false;
    }

    public void GoBack(Storage.KeptMemory copy)
    {
        model.GoBack(copy);
        KeptMemories = Storage.KeptMemories;
        Changed?.Invoke();
    }

    /// <summary>
    /// Puts the calculator back as it was before the AI's last change. Whatever the user did
    /// since goes too, which they are choosing when they ask for this.
    /// </summary>
    public void Undo()
    {
        if (isWorking || undoable.Count == 0) return;
        try
        {
            Restore(undoable[^1]);
        }
        catch (Refusal refusal)
        {
            model.Report("The AI's change can't be undone", refusal.Message);
        }
    }

    private void Restore(Undoable entry)
    {
        if (!model.Restore(entry.Before))
        {
            undoable.Clear();
            Changed?.Invoke();
            throw new Refusal("The calculator's memory or ROM has been changed since, so what the AI did can't be undone.");
        }
        undoable.RemoveAt(undoable.Count - 1);
        Changed?.Invoke();
    }

    // MARK: - Answering

    /// <summary>What the Mac says of a request that isn't one.</summary>
    private const string NotARequest = "The data couldn’t be read because it isn’t in the correct format.";

    private async Task<byte[]> Respond(byte[] request)
    {
        Answer answer;
        try
        {
            answer = await CarryOut(Decoded(request));
        }
        catch (Exception problem)
        {
            answer = new Answer(problem.Message, isError: true);
        }
        return answer.Encoded();
    }

    private static Request Decoded(byte[] data)
    {
        Request? request;
        try
        {
            request = JsonSerializer.Deserialize<Request>(data, McpHelper.Private);
        }
        catch (JsonException)
        {
            request = null;
        }
        if (request?.Session == null || request.Tool == null || request.Arguments == null || request.Arguments.Keys?.Contains(null!) == true)
        {
            throw new Refusal(NotARequest);
        }
        return request;
    }

    private async Task<Answer> CarryOut(Request request)
    {
        if (isWorking) throw new Refusal("The calculator is already doing something for an AI. Try again in a moment.");
        isWorking = true;
        try
        {
            if (model.Rom == null) throw new Refusal("The calculator has no ROM.");

            var arguments = request.Arguments;
            switch (request.Tool)
            {
                case "read_stack": return await ReadStack();
                case "read_modes": return new Answer(await Modes());
                case "list_variables": return new Answer(await Variables(Path(arguments.Directory), await IdleCopy()));
                case "read_variable":
                {
                    var name = (arguments.Name ?? "").Trim(Whitespaces);
                    if (!IsName(name)) throw new Refusal("Give the name of one variable, as in X or PPAR.");
                    return new Answer(await Variable(name, Path(arguments.Directory), await IdleCopy()));
                }
                case "read_screen": return new Answer(ScreenText(), Picture());
                case "press_keys":
                {
                    var keys = (arguments.Keys ?? []).Select(name =>
                        KeyNames.KeyNamed(name)
                        ?? throw new Refusal($"There is no key called \"{name}\". The keys are: {string.Join(" ", KeyNames.All)}.")).ToList();
                    var slow = arguments.Slow ?? false;
                    if (keys.Count < 1 || keys.Count > (slow ? MostSlowKeys : 100))
                    {
                        throw new Refusal(slow
                            ? $"Give from 1 to {MostSlowKeys} keys to press slowly. Show a longer lesson a step at a time."
                            : "Give from 1 to 100 keys.");
                    }
                    KeepMemory(request.Session);
                    return await Changing("key presses", () => Press(keys, slow, arguments.Wait ?? 5));
                }
                case "run":
                {
                    var text = Typing.Tidy(arguments.Text ?? "");
                    if (text.Length == 0) throw new Refusal("There is nothing to run.");
                    if (Count(text) > 4000) throw new Refusal("That is too long. The most is 4000 characters. Store it in parts.");
                    var keys = Typing.Keys("«" + text);
                    if (!await Settle(1)) throw new Refusal("The calculator is busy. Wait for it to finish, or press ON to stop it.");
                    if (arguments.Force != true && await UserIsInTheMiddle())
                    {
                        return new Answer(InTheMiddle, Picture(), isError: true);
                    }
                    KeepMemory(request.Session);
                    return await Changing(Summary(text), () => Run(keys, arguments.Wait ?? 30));
                }
                case "undo": return await UndoLast();
                case "reset":
                    KeepMemory(request.Session);
                    return await Changing("reset", Reset);
                default: throw new Refusal($"There is no tool called {request.Tool}.");
            }
        }
        finally
        {
            isWorking = false;
        }
    }

    /// <summary>The first time that a helper is about to change anything, the memory is kept as it is.</summary>
    private void KeepMemory(string session)
    {
        if (sessions.Contains(session)) return;
        try
        {
            model.KeepForLater();
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            throw new Refusal($"The calculator's memory couldn't be copied first, so nothing was done. {failure.Message}");
        }
        sessions.Add(session);
        KeptMemories = Storage.KeptMemories;
        Changed?.Invoke();
    }

    /// <summary>
    /// Does what an AI asked, keeping the calculator as it was first, so that it can be undone.
    /// The user can take over at any moment by pressing a key.
    /// </summary>
    private async Task<Answer> Changing(string what, Func<Task<Answer>> body)
    {
        if (model.TakeSnapshot() is not { } before) return await body();
        model.AIBegins();
        try
        {
            return await body();
        }
        catch (TookOver)
        {
            model.AIEnds();
            var stack = "";
            try
            {
                stack = "\n" + await Describe(await IdleCopy());
            }
            catch (Exception problem) when (problem is Refusal or TookOver)
            {
                // The picture shows where it was left.
            }
            return new Answer(TookOverText + stack, Picture(), isError: true);
        }
        finally
        {
            model.AIEnds();
            undoable.Add(new Undoable(before, what, model.UserKeyPresses));
            if (undoable.Count > MostUndoable) undoable.RemoveAt(0);
            Changed?.Invoke();
        }
    }

    private const string TookOverText =
        "The user pressed a key, so you stopped and the calculator is theirs. The picture shows where it was left. Ask "
        + "them before doing more.";

    private static string Summary(string text)
    {
        var line = string.Join(" ", Split(text, IsWhitespace));
        return "“" + (Count(line) > 24 ? Prefix(line, 23) + "…" : line) + "”";
    }

    // MARK: - The tools

    private async Task<Answer> ReadStack() => new(await Describe(await IdleCopy()));

    /// <summary>Undoes only what the AI did. If the user has pressed keys since, it is theirs to decide.</summary>
    private async Task<Answer> UndoLast()
    {
        if (undoable.Count == 0) throw new Refusal("There is nothing of yours left to undo.");
        var last = undoable[^1];
        if (last.UserKeyPresses != model.UserKeyPresses)
        {
            throw new Refusal(
                "Nothing was undone, as the user has pressed keys since and would lose what they did. Ask them: they can "
                + "undo it themselves with AI Control > Undo in the calculator's menu.");
        }
        Restore(last);
        var stack = await Describe(await IdleCopy());
        return new Answer($"Put back as it was before your {last.What}.\n" + stack);
    }

    private async Task<string> Modes()
    {
        if (!model.IsOn) return "The calculator is off.";
        var copy = await IdleCopy();
        var lines = await Task.Run(() => Modes(copy));
        (Annunciators, string)[] names =
        [
            (Annunciators.LeftShift, "left shift"), (Annunciators.RightShift, "right shift"), (Annunciators.Alpha, "alpha"),
            (Annunciators.Alert, "alert"), (Annunciators.Busy, "busy"), (Annunciators.Transmitting, "transmitting"),
        ];
        var lit = names.Where(name => model.Annunciators.HasFlag(name.Item1)).Select(name => name.Item2).ToList();
        lines.Add("Annunciators: " + (lit.Count == 0 ? "none" : string.Join(", ", lit)));
        lines.Add(await UserIsInTheMiddle() ? "The user is in the middle of something, which read_screen shows." : "The display is at the stack.");
        return string.Join("\n", lines);
    }

    // MARK: - What the user is doing

    /// <summary>Worked out away from the window's thread, on a copy, so the calculator's frames go on meanwhile.</summary>
    private async Task<bool> UserIsInTheMiddle()
    {
        if (model.CopyOfMachine() is not { } copy || ScreenReader() is not { } reader) return false;
        return await Task.Run(() => IsInTheMiddle(copy, reader));
    }

    /// <summary>
    /// Whether the calculator is in the middle of something that ON would abandon: typing on the
    /// command line, a form or choose box, a plot, the EquationWriter or the interactive stack.
    /// ON is pressed on a copy, to see whether the display changes. A message over the stack
    /// doesn't count, as ON only clears it. <paramref name="copy"/> must be a copy, as this works it.
    /// </summary>
    internal static bool IsInTheMiddle(Saturn copy, ScreenReader reader)
    {
        if (!copy.Hardware.IsOn) return false;
        if (reader.Message(copy.Hardware.Screen) != null)
        {
            copy.Press([Key.On]);
            if (!copy.Settle(limit: 5)) return true;
        }
        // Both start afresh, so that their timers keep step.
        var left = new Saturn(copy.Hardware.Copy(), copy.State);
        var pressed = new Saturn(copy.Hardware.Copy(), copy.State);
        var start = pressed.Cycles;
        pressed.Press([Key.On]);
        _ = pressed.Settle(limit: 5);
        left.Run(pressed.Cycles - start);
        return !pressed.Hardware.Screen.Equals(left.Hardware.Screen);
    }

    private const string InTheMiddle =
        "Nothing was run, as the user is in the middle of something on the calculator, shown in the picture, which run "
        + "would abandon. Ask them about it, or carry on with it using press_keys. Set force to abandon it and run anyway.";

    /// <summary>A copy to look into, which can only be taken between one thing and the next.</summary>
    private async Task<Saturn> IdleCopy()
    {
        if (!await Settle(1) || model.CopyOfMachine() is not { } copy)
        {
            throw new Refusal("The calculator is busy. Look when it has finished, or press ON to stop it.");
        }
        return copy;
    }

    // MARK: - The modes

    private static readonly int[] ModeFlags = [-17, -18, -16, -15, -11, -12, -49, -50, -45, -46, -47, -48, -51, -3, -2, -62, -55];

    /// <summary>The modes that change what commands do and how numbers look, from the system flags of a copy.</summary>
    internal static List<string> Modes(Saturn copy)
    {
        var flags = string.Join(" ", ModeFlags.Select(flag => flag.ToString(CultureInfo.InvariantCulture)));
        if (StackContents.Results($"PATH RCWS MEM {{ {flags} }} 1 « FS? » DOLIST", copy) is not { Count: 4 } found)
        {
            throw new Refusal("The modes couldn't be read.");
        }
        var values = Split(found[0], character => IsWhitespace(character) || "{}".Contains(character)).Select(value => value == "1").ToList();
        if (values.Count != ModeFlags.Length) throw new Refusal("The modes couldn't be read.");
        var flagIsSet = ModeFlags.Zip(values).ToDictionary(pair => pair.First, pair => pair.Second);
        bool On(int flag) => flagIsSet.GetValueOrDefault(flag);

        // The number of digits is in four flags, -45 the lowest.
        var digits = new[] { -45, -46, -47, -48 }.Select((flag, offset) => On(flag) ? 1 << offset : 0).Sum();
        var format = (On(-49), On(-50)) switch
        {
            (false, false) => "standard",
            (true, false) => $"fixed with {digits} digits",
            (false, true) => $"scientific with {digits} digits",
            (true, true) => $"engineering with {digits} digits",
        };
        var @base = (On(-11), On(-12)) switch
        {
            (false, false) => "decimal",
            (true, false) => "octal",
            (false, true) => "binary",
            (true, true) => "hexadecimal",
        };
        var wordSize = Number(found[2]) is { } size ? Whole(size) : found[2];
        List<string> lines =
        [
            $"Directory: {found[3]}",
            $"Angles: {(On(-17) ? "radians" : On(-18) ? "grads" : "degrees")}",
            $"Coordinates: {(!On(-16) ? "rectangular" : On(-15) ? "spherical" : "cylindrical")}",
            $"Binary integers: {@base}, {wordSize} bits",
            $"Numbers: {format}, with a {(On(-51) ? "comma" : "period")} as the fraction mark",
            $"Results: {(On(-3) ? "numeric" : "symbolic")}, with constants {(On(-2) ? "as numbers" : "as symbols")}",
            $"User keyboard: {(On(-62) ? "on" : "off")}",
            $"Last arguments: {(On(-55) ? "not kept" : "kept")}",
        ];
        if (Number(found[1]) is { } free) lines.Add($"Free memory: {Whole(free)} bytes");
        return lines;
    }

    // MARK: - What is stored

    /// <summary>The most keys that are pressed slowly at a time, as AI apps don't wait long for an answer.</summary>
    public const int MostSlowKeys = 40;

    private static bool IsName(string name) =>
        name.Length != 0 && Count(name) <= 127 && !name.Any(character => IsWhitespace(character) || "'\"«»{}[]()#:;,_".Contains(character));

    /// <summary>The commands that go to a directory, which are the names on the way to it.</summary>
    private static string Path(string? directory)
    {
        var names = Split(directory ?? "", character => IsWhitespace(character) || "{}/".Contains(character));
        if (!names.All(IsName) || names.Count > 20)
        {
            throw new Refusal("Give a directory as the names on the way to it from HOME, as in HOME WORK.");
        }
        return string.Join(" ", names);
    }

    private static readonly string[] Kinds =
    [
        "real number", "complex number", "string", "real array", "complex array", "list", "name", "local name", "program",
        "algebraic", "binary integer", "graphics object", "tagged object", "unit object", "XLIB name", "directory",
        "library", "backup object", "built-in function", "built-in command",
    ];

    /// <summary>Worked out away from the window's thread, as the copy is nobody else's.</summary>
    private static Task<string> Variables(string path, Saturn copy) => Task.Run(() =>
    {
        var commands = $"{path} PATH VARS DUP IF SIZE THEN DUP 1 « VTYPE » DOLIST ELSE {{ }} END MEM";
        if (StackContents.Results(commands, copy) is not { Count: 4 } found)
        {
            throw new Refusal(path.Length == 0
                ? "What is stored couldn't be listed."
                : $"There is no directory {path}. Give the names on the way to it from HOME, as in HOME WORK.");
        }
        static List<string> Items(string list) => Split(list, character => IsWhitespace(character) || "{}".Contains(character));
        List<string> names = Items(found[2]), types = Items(found[1]);
        List<string> lines = [$"Directory: {found[3]}"];
        if (Number(found[0]) is { } free) lines.Add($"Free memory: {Whole(free)} bytes");
        lines.Add(names.Count == 0 ? "Nothing is stored here." : $"{names.Count} stored here, in the order of the VAR menu:");
        foreach (var (name, type) in names.Zip(types))
        {
            var kind = Number(type) is { } number && (long)number is >= 0 and var index && index < Kinds.Length ? Kinds[index] : null;
            lines.Add($"{name}: {kind ?? "system object"}");
        }
        return string.Join("\n", lines);
    });

    private static Task<string> Variable(string name, string path, Saturn copy) => Task.Run(() =>
    {
        if (StackContents.Results($"{path} '{name}' RCL", copy) is not { Count: 1 } found)
        {
            throw new Refusal(
                $"There is no variable called {name} {(path.Length == 0 ? "in the current directory" : $"in {path}")} or the ones above it. "
                + "list_variables shows what there is.");
        }
        return Shortened(found[0]);
    });

    private static Task<string> Describe(Saturn copy) => Task.Run(() =>
    {
        if (StackContents.OfCopy(copy) is not { } stack)
        {
            throw new Refusal("The stack couldn't be written out, perhaps for lack of memory. read_screen shows what is on the display.");
        }
        if (stack.Depth == 0) return "The stack is empty.";
        var lines = stack.Levels.Select((level, offset) => $"{offset + 1}: {Shortened(level)}").ToList();
        if (stack.Depth > stack.Levels.Count) lines.Add($"({stack.Depth} levels in all)");
        return string.Join("\n", lines);
    });

    private static string Shortened(string @object) =>
        Count(@object) > 4000 ? Prefix(@object, 4000) + $"… ({Count(@object)} characters in all)" : @object;

    /// <summary>
    /// At a speed that can be followed on the screen. What is on the stack comes back too, and
    /// any error.
    /// </summary>
    private async Task<Answer> Press(List<Key> keys, bool slowly, double wait)
    {
        foreach (var key in keys)
        {
            CheckAllowed();
            model.KeyDown(key, byAI: true);
            await Sleep(slowly ? 0.3 : 0.12);
            model.KeyUp(key);
            await Sleep(slowly ? 0.5 : 0.1);
        }
        if (!await Settle(wait)) return new Answer(ScreenText() + "\n" + StillBusy, Picture());
        var text = ScreenText();
        if (model.IsOn && model.CopyOfMachine() is { } copy)
        {
            string? stack = null;
            try
            {
                stack = await Describe(copy);
            }
            catch (Refusal)
            {
                // The picture has to do.
            }
            if (stack != null) text += (await UserIsInTheMiddle() ? "\nThe stack under what is open or being typed:\n" : "\nThe stack:\n") + stack;
        }
        return new Answer(text, Picture(), isError: Message()?.Contains("Error:") == true);
    }

    private async Task<Answer> Run(List<Key> keys, double wait)
    {
        if (!model.IsOn) await Type([Key.On]);
        // Leaves whatever was on the screen. The second is for an error message over something else.
        await Type([Key.On, Key.On]);
        if (model.Annunciators.HasFlag(Annunciators.Alpha)) await Type([Key.Alpha]);
        await Type([.. keys, Key.Enter]);
        if (Message() is { } refused)
        {
            // What can't be entered is left to be edited, so it is cleared away.
            await Type([Key.On, Key.On]);
            throw new Refusal($"The calculator couldn't make sense of that: {refused}");
        }
        model.Type([Key.Eval]);
        if (!await Settle(wait)) return new Answer(StillBusy);

        var message = Message();
        var answer = new Answer(message == null ? "" : $"The display says: {message}\n", isError: message?.Contains("Error:") == true);
        if (model.CopyOfMachine() is { } copy) answer.Text += await Describe(copy);
        return answer;
    }

    private async Task<Answer> Reset()
    {
        model.StopTyping();
        foreach (var (key, down) in new[] { (Key.On, true), (Key.C, true), (Key.C, false), (Key.On, false) })
        {
            if (down) model.KeyDown(key, byAI: true);
            else model.KeyUp(key);
            await Sleep(0.15);
        }
        var finished = await Settle(10);
        return new Answer(finished ? "The stack is clear. Everything stored has been kept." : StillBusy);
    }

    private const string StillBusy =
        "The calculator is still working. Use read_screen or read_stack to see whether it has finished, or press ON to stop it.";

    // MARK: - Waiting

    /// <summary>The calculator's frames go on meanwhile, as nothing holds its thread.</summary>
    private static Task Sleep(double seconds) => Task.Delay(TimeSpan.FromSeconds(seconds));

    private void CheckAllowed()
    {
        if (!IsAllowed) throw new Refusal("AI control has been turned off.");
        if (model.UserTookOver) throw new TookOver();
    }

    private async Task Type(IEnumerable<Key> keys)
    {
        model.Type(keys);
        if (!await Settle(LongestWait)) throw new Refusal("The calculator is still working, so nothing was run.");
    }

    /// <summary>Waits for the calculator to finish, and says whether it did.</summary>
    private async Task<bool> Settle(double limit)
    {
        var end = Stopwatch.GetTimestamp() + (long)(Math.Min(Math.Max(limit, 0.5), LongestWait) * Stopwatch.Frequency);
        var idle = 0;
        while (idle < 6)
        {
            CheckAllowed();
            if (Stopwatch.GetTimestamp() >= end) return false;
            await Sleep(0.04);
            idle = await IsStillBusy() ? 0 : idle + 1;
        }
        return true;
    }

    /// <summary>
    /// Whether the calculator is at work on something that lasts. While it waits for a key with
    /// the command line or a form open, HP's ROM works for a few thousandths of a second at each
    /// sixteenth, and Windows runs the calculator's frames by a clock of sixty-four to the second,
    /// which keeps step with that. So frame after frame can end in the middle of that work, for
    /// as long as the two stay in step, and the calculator would seem never to rest. Work that is
    /// real is still going on two frames later.
    /// </summary>
    private async Task<bool> IsStillBusy()
    {
        if (!model.IsBusy) return false;
        await Sleep(0.035);
        return model.IsBusy;
    }

    // MARK: - The display

    private ScreenReader? ScreenReader()
    {
        if (model.Rom is not { } rom) return null;
        if (reader is { } kept && kept.Version == rom.Version) return kept.Reader;
        if (Engine.ScreenReader.Create(rom) is not { } made) return null;
        reader = (rom.Version, made);
        return made;
    }

    private string? Message() => ScreenReader()?.Message(model.Screen);

    private string ScreenText()
    {
        if (!model.IsOn) return "The calculator is off.";
        return Message() is { } message ? $"The display says: {message}" : "The display is in the picture.";
    }

    /// <summary>Three dots of the picture to one of the display's.</summary>
    private byte[]? Picture() => Picture(model.Screen);

    /// <summary>The display in black on white, with a little white round it, as a PNG.</summary>
    internal static byte[]? Picture(Bitmap screen)
    {
        const int scale = 3, margin = 2;
        int width = (Bitmap.Width + margin * 2) * scale, height = (Bitmap.Height + margin * 2) * scale;
        var pixels = new byte[width * height];
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                pixels[y * width + x] = screen[x / scale - margin, y / scale - margin] ? (byte)0 : (byte)255;
            }
        }
        try
        {
            var image = BitmapSource.Create(width, height, 96, 96, PixelFormats.Gray8, null, pixels, width);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(image));
            using var data = new MemoryStream();
            encoder.Save(data);
            return data.ToArray();
        }
        catch (Exception problem) when (problem is InvalidOperationException or NotSupportedException or ArgumentException or IOException
            or System.Runtime.InteropServices.COMException)
        {
            return null;
        }
    }

    // MARK: - Text as Swift has it

    /// <summary>White space as Unicode has it. .NET counts four control characters that Unicode doesn't.</summary>
    private static bool IsWhitespace(char character) => char.IsWhiteSpace(character) && (character < '\u001C' || character > '\u001F');

    /// <summary>The spaces and the tab, which are trimmed from a name.</summary>
    private static readonly char[] Whitespaces =
        [.. Enumerable.Range(0, 0x10000).Select(code => (char)code).Where(character => character == '\t' || char.GetUnicodeCategory(character) == UnicodeCategory.SpaceSeparator)];

    /// <summary>The pieces between separators, leaving out the empty ones.</summary>
    private static List<string> Split(string text, Func<char, bool> isSeparator)
    {
        var pieces = new List<string>();
        var start = 0;
        for (var index = 0; index <= text.Length; index++)
        {
            if (index < text.Length && !isSeparator(text[index])) continue;
            if (index > start) pieces.Add(text[start..index]);
            start = index + 1;
        }
        return pieces;
    }

    /// <summary>How many characters, as a person counts them.</summary>
    private static int Count(string text) => new StringInfo(text).LengthInTextElements;

    private static string Prefix(string text, int count) => new StringInfo(text).SubstringByTextElements(0, count);

    /// <summary>A number as the calculator writes it, or nothing if it isn't one.</summary>
    private static double? Number(string text)
    {
        const NumberStyles plain = NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint | NumberStyles.AllowExponent;
        return double.TryParse(text, plain, CultureInfo.InvariantCulture, out var number) && double.IsFinite(number) ? number : null;
    }

    private static string Whole(double number) => ((long)number).ToString(CultureInfo.InvariantCulture);
}
