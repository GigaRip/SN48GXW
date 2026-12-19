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
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using SN48GX.Engine;

namespace SN48GX.App;

/// <summary>
/// The helper that an AI app starts, which speaks the Model Context Protocol: one JSON message
/// to a line, in on standard input and out on standard output. It answers for itself what the
/// tools are, and asks the calculator on the screen to carry them out.
/// </summary>
internal static class McpHelper
{
    /// <summary>The newest version of the protocol this follows, and the older ones it makes no difference to.</summary>
    private static readonly string[] Versions = ["2025-06-18", "2025-03-26", "2024-11-05"];

    public static string Executable => Environment.ProcessPath ?? Environment.GetCommandLineArgs()[0];

    /// <summary>The app's version, as the AI apps are told it.</summary>
    internal static string? Version => typeof(McpHelper).Assembly.GetName().Version?.ToString(3);

    /// <summary>
    /// Why AI apps can't be told where the app is, if they can't. An app opened from inside a
    /// zip file runs from a temporary copy that Windows makes, which is gone before long.
    /// </summary>
    public static string? PlacementProblem => PlacementProblemOf(Executable);

    internal static string? PlacementProblemOf(string executable)
    {
        var temporary = Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.GetTempPath())) + Path.DirectorySeparatorChar;
        if (Path.GetFullPath(executable).StartsWith(temporary, StringComparison.OrdinalIgnoreCase))
        {
            return "Windows is running it from a temporary folder, as it was opened from inside a zip file. Extract it to a folder of its own, open it from there, and connect again.";
        }
        return null;
    }

    /// <summary>For Claude Code. Between double quotes, as both PowerShell and the Command Prompt take them.</summary>
    public static string Command => CommandFor(Executable);

    internal static string CommandFor(string executable)
    {
        // A file's name can't have a double quote in it.
        return $"claude mcp add --scope user sn48gx -- \"{executable}\" --mcp";
    }

    public static string Settings => SettingsFor(Executable);

    internal static string SettingsFor(string executable)
    {
        var settings = new JsonObject
        {
            ["mcpServers"] = new JsonObject
            {
                ["sn48gx"] = new JsonObject { ["args"] = new JsonArray("--mcp"), ["command"] = executable },
            },
        };
        return settings.ToJsonString(Pretty);
    }

    /// <summary>For <c>~/.codex/config.toml</c>, which ChatGPT's desktop app shares with Codex.</summary>
    public static string CodexSettings => CodexSettingsFor(Executable);

    internal static string CodexSettingsFor(string executable)
    {
        var path = executable.Replace("\\", "\\\\").Replace("\"", "\\\"");
        return $"[mcp_servers.sn48gx]\ncommand = \"{path}\"\nargs = [\"--mcp\"]\n";
    }

    /// <summary>The helper's whole life: it answers until the AI app closes its end.</summary>
    public static int Run()
    {
        var session = Guid.NewGuid().ToString().ToUpperInvariant();
        var plain = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
        using var input = new StreamReader(Console.OpenStandardInput(), plain, detectEncodingFromByteOrderMarks: false);
        using var output = Console.OpenStandardOutput();
        while (input.ReadLine() is { } line)
        {
            if (line.All(char.IsWhiteSpace) || Answer(plain.GetBytes(line), session, ControlPipe.Ask) is not { } answer) continue;
            output.Write(ControlPipe.Line(answer));
            output.Flush();
        }
        return 0;
    }

    // MARK: - Messages

    /// <summary>Written as it is, with nothing but what JSON needs escaped.</summary>
    private static readonly JsonSerializerOptions Plain = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    internal static readonly JsonSerializerOptions Pretty = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, WriteIndented = true };

    /// <summary>What passes between the helper and the calculator.</summary>
    internal static readonly JsonSerializerOptions Private = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    private static JsonObject Error(int code, string message) => new() { ["code"] = code, ["message"] = message };

    /// <summary>The answer to a message, or nothing if it doesn't want one.</summary>
    public static byte[]? Answer(byte[] message, string session, Func<byte[], byte[]?> ask)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(message);
        }
        catch (JsonException)
        {
            return Encoded(new JsonObject { ["id"] = null, ["error"] = Error(-32700, "That isn't JSON.") });
        }
        using var parsed = document;
        var json = document.RootElement;
        if (json.ValueKind is not (JsonValueKind.Object or JsonValueKind.Array))
        {
            return Encoded(new JsonObject { ["id"] = null, ["error"] = Error(-32700, "That isn't JSON.") });
        }
        if (json.ValueKind != JsonValueKind.Object || !json.TryGetProperty("method", out var named) || named.ValueKind != JsonValueKind.String)
        {
            return Encoded(new JsonObject { ["id"] = null, ["error"] = Error(-32600, "That isn't a request.") });
        }
        var method = named.GetString()!;
        // Without an ID it is a notification.
        if (!json.TryGetProperty("id", out var given)) return null;
        JsonNode? Id() => JsonNode.Parse(given.GetRawText());
        var parameters = json.TryGetProperty("params", out var held) && held.ValueKind == JsonValueKind.Object ? held : (JsonElement?)null;
        JsonElement? Parameter(string name) => parameters is { } all && all.TryGetProperty(name, out var value) ? value : null;
        string? Text(JsonElement? value) => value is { ValueKind: JsonValueKind.String } text ? text.GetString() : null;

        switch (method)
        {
            case "initialize":
                var asked = Text(Parameter("protocolVersion")) ?? "";
                return Encoded(new JsonObject
                {
                    ["id"] = Id(),
                    ["result"] = new JsonObject
                    {
                        ["protocolVersion"] = Versions.Contains(asked) ? asked : Versions[0],
                        ["capabilities"] = new JsonObject { ["tools"] = new JsonObject(), ["prompts"] = new JsonObject() },
                        ["serverInfo"] = new JsonObject { ["name"] = "sn48gx", ["title"] = "SN-48GX", ["version"] = Version ?? "0" },
                        ["instructions"] = Instructions,
                    },
                });
            case "ping":
                return Encoded(new JsonObject { ["id"] = Id(), ["result"] = new JsonObject() });
            case "tools/list":
                return Encoded(new JsonObject { ["id"] = Id(), ["result"] = new JsonObject { ["tools"] = Copy(Tools) } });
            case "prompts/list":
                var listed = Copy(Prompts);
                foreach (var prompt in listed) prompt!.AsObject().Remove("text");
                return Encoded(new JsonObject { ["id"] = Id(), ["result"] = new JsonObject { ["prompts"] = listed } });
            case "prompts/get":
            {
                var wanted = Text(Parameter("name"));
                var prompt = wanted == null ? null : Prompts.FirstOrDefault(each => (string?)each["name"] == wanted);
                if (prompt == null || (string?)prompt["text"] is not { } text)
                {
                    return Encoded(new JsonObject { ["id"] = Id(), ["error"] = Error(-32602, "There is no such prompt.") });
                }
                var arguments = Parameter("arguments") is { ValueKind: JsonValueKind.Object } some ? some : (JsonElement?)null;
                foreach (var argument in prompt["arguments"]?.AsArray() ?? new JsonArray())
                {
                    if ((string?)argument!["name"] is not { } name) continue;
                    var value = (arguments is { } all && all.TryGetProperty(name, out var found) ? Text(found) : null)?.Trim() ?? "";
                    text = text.Replace("{" + name + "}", value.Length == 0 ? (string?)argument["otherwise"] ?? "" : value, StringComparison.Ordinal);
                }
                var said = new JsonObject { ["role"] = "user", ["content"] = new JsonObject { ["type"] = "text", ["text"] = text } };
                return Encoded(new JsonObject
                {
                    ["id"] = Id(),
                    ["result"] = new JsonObject { ["description"] = prompt["description"]?.DeepClone() ?? "", ["messages"] = new JsonArray(said) },
                });
            }
            case "tools/call":
            {
                if (Text(Parameter("name")) is not { } name || !Tools.Any(tool => (string?)tool["name"] == name))
                {
                    return Encoded(new JsonObject { ["id"] = Id(), ["error"] = Error(-32602, "There is no such tool.") });
                }
                var arguments = Parameter("arguments") is { } some ? JsonNode.Parse(some.GetRawText()) : new JsonObject();
                return Encoded(new JsonObject { ["id"] = Id(), ["result"] = Call(name, arguments, session, ask) });
            }
            default:
                return Encoded(new JsonObject { ["id"] = Id(), ["error"] = Error(-32601, $"There is no method called {method}.") });
        }
    }

    private static JsonObject Call(string tool, JsonNode? arguments, string session, Func<byte[], byte[]?> ask)
    {
        AIControl.Answer answer;
        var request = Encoding.UTF8.GetBytes(
            new JsonObject { ["session"] = session, ["tool"] = tool, ["arguments"] = arguments }.ToJsonString(Plain));
        if (request.Length < ControlPipe.LongestLine)
        {
            answer = (ask(request) is { } reply ? AIControl.Answer.Decoded(reply) : null) ?? new AIControl.Answer(Unreachable, isError: true);
        }
        else
        {
            answer = new AIControl.Answer("That is too long.", isError: true);
        }
        var content = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = answer.Text });
        if (answer.Picture is { } picture)
        {
            content.Add(new JsonObject { ["type"] = "image", ["data"] = Convert.ToBase64String(picture), ["mimeType"] = "image/png" });
        }
        return new JsonObject { ["content"] = content, ["isError"] = answer.IsError };
    }

    private static byte[] Encoded(JsonObject message)
    {
        // Written without line breaks, as each message has to be on one line.
        message["jsonrpc"] = "2.0";
        return Encoding.UTF8.GetBytes(Sorted(message)!.ToJsonString(Plain));
    }

    /// <summary>The same with the names in every object in order, as the Mac writes them.</summary>
    internal static JsonNode? Sorted(JsonNode? node)
    {
        switch (node)
        {
            case JsonObject @object:
                var sorted = new JsonObject();
                foreach (var (name, value) in @object.OrderBy(member => member.Key, StringComparer.Ordinal)) sorted[name] = Sorted(value);
                return sorted;
            case JsonArray array:
                var items = new JsonArray();
                foreach (var item in array) items.Add(Sorted(item));
                return items;
            default:
                return node?.DeepClone();
        }
    }

    private static JsonArray Copy(IEnumerable<JsonObject> list)
    {
        var copy = new JsonArray();
        foreach (var item in list) copy.Add(item.DeepClone());
        return copy;
    }

    // MARK: - What it says

    /// <summary>
    /// Text as the Swift has it between three quotation marks: a line that ends in a backslash
    /// runs on into the next, and two backslashes are one.
    /// </summary>
    private static string Lines(string text)
    {
        var result = new StringBuilder(text.Length);
        text = text.Replace("\r\n", "\n");
        for (var index = 0; index < text.Length; index++)
        {
            if (text[index] == '\\' && index + 1 < text.Length && text[index + 1] is '\n' or '\\')
            {
                index++;
                if (text[index] == '\\') result.Append('\\');
            }
            else
            {
                result.Append(text[index]);
            }
        }
        return result.ToString();
    }

    private static readonly string Unreachable = Lines("""
        SN-48GX can't be reached. Ask the user to open SN-48GX, right-click the calculator, and turn on \
        AI Control > Allow an AI to Use the Calculator. Then try again.
        """);

    private static readonly string Instructions = Lines("""
        SN-48GX is an HP 48GX graphing calculator on the user's screen, running HP's own ROM. It is the user's own \
        calculator, with whatever they have stored on it, so don't purge or overwrite variables that you didn't make \
        unless asked to. They can see what you do. It uses RPN and the RPL language, and runs at the speed of the real \
        one, so plots can take a minute: say so before starting something slow. Use run for commands and programs, \
        and press_keys to use menus, forms and plots.

        Many users are exploring a calculator they don't know well. When they want to learn how something is done, \
        rather than only have the answer, show it on the keys with press_keys and slow set, a step at a time, and \
        say what each step does and what to look for on the display. Say which keys you pressed as they are printed \
        on the calculator, where the left shift is purple and the right shift is green. list_variables and \
        read_variable look at what is stored without changing anything. After an error, say what it means.

        The user works the calculator too, and often asks for help part way through something. read_stack, \
        read_modes and read_screen show where they are, without disturbing it. run won't abandon what they are in \
        the middle of. They can take over at any moment by pressing a key, which stops you. If something you did \
        was a mistake, undo puts the calculator back as it was before it.
        """);

    /// <summary>Conversations that an AI app can offer to start. The text is what the user is taken to have said.</summary>
    internal static readonly IReadOnlyList<JsonObject> Prompts =
    [
        new()
        {
            ["name"] = "tour", ["title"] = "Give me a tour",
            ["description"] = "A short guided tour of the calculator, shown on its own keys.",
            ["text"] = Lines("""
                Give me a short tour of my HP 48GX, on the calculator itself. First look at the stack and at what I have \
                stored, without changing them. Then show me, pressing the keys slowly and one idea at a time: how the \
                stack and RPN work, a calculation with units, a little algebra or calculus, and a plot. Tell me what \
                each step does, and after each idea ask whether to go on or to look closer. Put right anything you change.
                """),
        },
        new()
        {
            ["name"] = "learn_rpn", ["title"] = "Teach me RPN",
            ["description"] = "A hands-on lesson in entering calculations the HP way.",
            ["text"] = Lines("""
                Teach me RPN on my HP 48GX. Start with why there is no equals key, then work through a few sums of \
                growing difficulty, pressing the keys slowly so that I can watch the stack. After each, give me one to \
                try myself, and read the stack to see how I did.
                """),
        },
        new()
        {
            ["name"] = "whats_stored", ["title"] = "What's on my calculator?",
            ["description"] = "A look through the stack and everything stored, changing nothing.",
            ["text"] = Lines("""
                Look through my HP 48GX without changing anything: the stack, and what is stored in HOME and the \
                directories inside it. Tell me what is there, what each thing seems to be for, and how much memory is free.
                """),
        },
        new()
        {
            ["name"] = "plot", ["title"] = "Plot something",
            ["description"] = "Plots a function and explains how to explore it.",
            ["arguments"] = new JsonArray(new JsonObject
            {
                ["name"] = "function", ["description"] = "What to plot, such as SIN(X)/X. Left out, one is chosen.", ["required"] = false,
                ["otherwise"] = "an interesting function of your choosing",
            }),
            ["text"] = Lines("""
                Plot {function} on my HP 48GX with a sensible scale, and look at the display to check that it came \
                out well. Then tell me how to trace it and find its roots and areas myself from the plot's menu.
                """),
        },
        new()
        {
            ["name"] = "write_program", ["title"] = "Write a program",
            ["description"] = "Writes, stores and tests an RPL program, and explains it.",
            ["arguments"] = new JsonArray(new JsonObject { ["name"] = "task", ["description"] = "What the program should do.", ["required"] = true }),
            ["text"] = Lines("""
                Write an RPL program on my HP 48GX to do this: {task}. Store it under a short name that I'm not already \
                using, test it, and then explain it to me a line at a time and tell me how to run it from the VAR menu.
                """),
        },
    ];

    private static JsonObject Wait => new()
    {
        ["type"] = "number", ["minimum"] = 0.5, ["maximum"] = AIControl.LongestWait,
        ["description"] = "The most seconds to wait for the calculator to finish. If it takes longer it carries on, and can be looked at later.",
    };

    private static JsonObject Directory => new()
    {
        ["type"] = "string",
        ["description"] = "The names on the way to a directory from HOME, as in HOME WORK. Left out, it is the one the calculator is in.",
    };

    private static JsonObject NoInput => new() { ["type"] = "object", ["properties"] = new JsonObject() };

    internal static readonly IReadOnlyList<JsonObject> Tools =
    [
        new()
        {
            ["name"] = "run", ["title"] = "Run RPL",
            ["description"] = Lines("""
                Types RPL on the calculator, runs it, and gives back the whole stack, as read_stack does, with any error \
                or other message. If the user is in the middle of something that this would abandon, such as typing, a \
                form or a plot, it runs nothing and says so with a picture of the display, unless force is set. Commands are in capitals, \
                separated by spaces, as in: 2 3 + or 'X^2' 'X' ∂ or « → N « N 2 * » » 'TWICE' STO. A program between « » is \
                put on the stack, and EVAL or its name runs it. The signs can also be written << >> -> <= >= != or the way \
                HP spells them, as \\<< \\>> \\-> \\GS \\.S \\.d \\pi \\v/. The angle mode, number format and base are the \
                user's, as read_modes shows, so set them if they matter, and put them back. There are no comments.
                """),
            ["inputSchema"] = new JsonObject
            {
                ["type"] = "object", ["required"] = new JsonArray("text"),
                ["properties"] = new JsonObject
                {
                    ["text"] = new JsonObject { ["type"] = "string", ["description"] = "The commands, up to 4000 characters." },
                    ["force"] = new JsonObject
                    {
                        ["type"] = "boolean",
                        ["description"] = "Presses ON to abandon whatever the user is in the middle of, and runs anyway. Only when they agree.",
                    },
                    ["wait"] = Wait,
                },
            },
        },
        new()
        {
            ["name"] = "read_stack", ["title"] = "Read the stack",
            ["description"] = Lines($$"""
                Gives what is on the stack as text, level 1 first, in full and without the rounding of the display. Up to \
                {{StackContents.MostLevels}} levels are given. A binary integer in another base is given in decimal too, \
                as in # BEEFh = # 48879d. The calculator isn't disturbed.
                """),
            ["inputSchema"] = NoInput,
            ["annotations"] = new JsonObject { ["readOnlyHint"] = true },
        },
        new()
        {
            ["name"] = "read_modes", ["title"] = "Read the modes",
            ["description"] = Lines("""
                Gives the modes that change what commands do and how numbers look: the angle mode, the coordinates, the \
                base and word size of binary integers, the number format and fraction mark, symbolic or numeric \
                results, the user keyboard, whether last arguments are kept, and the directory. Also which annunciators \
                are lit, and whether the user is in the middle of something. The calculator isn't disturbed.
                """),
            ["inputSchema"] = NoInput,
            ["annotations"] = new JsonObject { ["readOnlyHint"] = true },
        },
        new()
        {
            ["name"] = "list_variables", ["title"] = "List what is stored",
            ["description"] = Lines("""
                Lists the variables in a directory with what kind of object each is, and gives the free memory. Without \
                a directory it lists the one the calculator is in. The calculator isn't disturbed, and stays in the \
                directory it was in.
                """),
            ["inputSchema"] = new JsonObject { ["type"] = "object", ["properties"] = new JsonObject { ["directory"] = Directory } },
            ["annotations"] = new JsonObject { ["readOnlyHint"] = true },
        },
        new()
        {
            ["name"] = "read_variable", ["title"] = "Read a variable",
            ["description"] = Lines("""
                Gives what is stored in a variable as text, in full, such as the listing of a program. The calculator \
                isn't disturbed. A directory is given with everything in it.
                """),
            ["inputSchema"] = new JsonObject
            {
                ["type"] = "object", ["required"] = new JsonArray("name"),
                ["properties"] = new JsonObject
                {
                    ["name"] = new JsonObject { ["type"] = "string", ["description"] = "The variable's name, as in PPAR." },
                    ["directory"] = Directory,
                },
            },
            ["annotations"] = new JsonObject { ["readOnlyHint"] = true },
        },
        new()
        {
            ["name"] = "read_screen", ["title"] = "See the display",
            ["description"] = "Gives a picture of the display as it is now, for plots, menus, forms and the EquationWriter.",
            ["inputSchema"] = NoInput,
            ["annotations"] = new JsonObject { ["readOnlyHint"] = true },
        },
        new()
        {
            ["name"] = "press_keys", ["title"] = "Press keys",
            ["description"] = Lines("""
                Presses keys one after another, slowly enough to be followed, and gives back a picture of the display, \
                what is on the stack, and any error. If the user presses a key meanwhile, you stop and the calculator is theirs. A \
                shift is a key of its own, pressed before the one it changes: RSHIFT 8 opens PLOT. A to F are the six \
                white keys under the display, which choose from the menu there. ALPHA before a key types its letter. Set \
                slow to teach: each key is then held long enough to be seen, about a second apiece. The keys, with their legends:
                """) + " " + KeyNames.Guide + ".",
            ["inputSchema"] = new JsonObject
            {
                ["type"] = "object", ["required"] = new JsonArray("keys"),
                ["properties"] = new JsonObject
                {
                    ["keys"] = new JsonObject
                    {
                        ["type"] = "array", ["minItems"] = 1, ["maxItems"] = 100, ["items"] = new JsonObject { ["type"] = "string" },
                        ["description"] = "The names of the keys, as in [\"2\", \"ENTER\", \"SQRT\"].",
                    },
                    ["slow"] = new JsonObject
                    {
                        ["type"] = "boolean",
                        ["description"] = $"Presses at a pace for someone learning to watch. Up to {AIControl.MostSlowKeys} keys at a time.",
                    },
                    ["wait"] = Wait,
                },
            },
        },
        new()
        {
            ["name"] = "undo", ["title"] = "Undo your last change",
            ["description"] = Lines($$"""
                Puts the calculator back exactly as it was before your last run, press_keys or reset: the stack, what is \
                stored, the modes and the display. Each call goes one further back, up to {{AIControl.MostUndoable}}. If the \
                user has pressed keys since, it does nothing, as they would lose what they did. They can undo it \
                themselves from the calculator's AI Control menu.
                """),
            ["inputSchema"] = NoInput,
            ["annotations"] = new JsonObject { ["destructiveHint"] = true },
        },
        new()
        {
            ["name"] = "reset", ["title"] = "Stop and clear the stack",
            ["description"] = Lines("""
                Holds ON and presses C, which stops a program that won't otherwise stop, and clears the stack. What is \
                stored in variables is kept. Pressing ON is enough to stop most things.
                """),
            ["inputSchema"] = NoInput,
            ["annotations"] = new JsonObject { ["destructiveHint"] = true },
        },
    ];
}
