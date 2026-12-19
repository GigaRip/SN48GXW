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
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.IO.Pipes;
using System.Linq;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;
using SN48GX.Engine;
using Xunit;

namespace SN48GX.App.Tests;

/// <summary>
/// What an AI uses to work the calculator: the helper, what Claude installs, and the connection.
/// The Swift's tests of typing, of reading the stack and of the keys' names are with the engine's.
/// </summary>
[Collection(CalculatorCollection.Name)]
public sealed class AIControlTests : IDisposable
{
    private readonly WindowThread thread = WindowThread.Shared;
    private readonly OwnFolder folder = new();

    public void Dispose() => folder.Dispose();

    // MARK: - The helper

    private static JsonObject Reply(string message, Func<byte[], byte[]?>? ask = null)
    {
        var data = McpHelper.Answer(Encoding.UTF8.GetBytes(message), "S", ask ?? (_ => null));
        Assert.NotNull(data);
        Assert.False(data.Contains((byte)10), "A message must be on one line.");
        return Assert.IsType<JsonObject>(JsonNode.Parse(data));
    }

    [Fact]
    public void IntroducesItself()
    {
        const string hello = """{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-03-26"}}""";
        var result = Assert.IsType<JsonObject>(Reply(hello)["result"]);
        Assert.Equal("2025-03-26", (string?)result["protocolVersion"]);
        var future = hello.Replace("2025-03-26", "2099-01-01");
        Assert.Equal("2025-06-18", (string?)Reply(future)["result"]?["protocolVersion"]);
        Assert.Null(McpHelper.Answer("""{"jsonrpc":"2.0","method":"notifications/initialized"}"""u8.ToArray(), "S", _ => null));

        var list = Assert.IsType<JsonObject>(Reply("""{"jsonrpc":"2.0","id":"two","method":"tools/list"}""")["result"]);
        var names = Assert.IsType<JsonArray>(list["tools"]).Select(tool => (string?)tool?["name"]);
        Assert.Equal(["run", "read_stack", "read_modes", "list_variables", "read_variable", "read_screen", "press_keys", "undo", "reset"], names);
    }

    [Fact]
    public void ReportsWhatItCannotDo()
    {
        static int? Code(string message) => (int?)Reply(message)["error"]?["code"];
        Assert.Equal(-32700, Code("nonsense"));
        Assert.Equal(-32600, Code("[1]"));
        Assert.Equal(-32601, Code("""{"id":1,"method":"resources/list"}"""));
        Assert.Equal(-32602, Code("""{"id":1,"method":"tools/call","params":{"name":"launch"}}"""));
        // With no calculator there to ask, it says how to turn it on.
        var result = Reply("""{"id":1,"method":"tools/call","params":{"name":"read_stack"}}""")["result"];
        Assert.True((bool?)result?["isError"]);
        Assert.Contains("Allow an AI", result?["content"]?.ToJsonString());
    }

    [Fact]
    public void OffersWaysToStart()
    {
        var list = Assert.IsType<JsonObject>(Reply("""{"id":1,"method":"prompts/list"}""")["result"]);
        var prompts = Assert.IsType<JsonArray>(list["prompts"]);
        Assert.Equal(["tour", "learn_rpn", "whats_stored", "plot", "write_program"], prompts.Select(prompt => (string?)prompt?["name"]));
        Assert.All(prompts, prompt => Assert.Null(prompt?["text"]));

        static string Text(string parameters)
        {
            var result = Assert.IsType<JsonObject>(Reply($$"""{"id":1,"method":"prompts/get","params":{{parameters}}}""")["result"]);
            var message = Assert.IsType<JsonArray>(result["messages"])[0];
            Assert.NotNull(message);
            Assert.Equal("user", (string?)message["role"]);
            var text = (string?)message["content"]?["text"];
            Assert.NotNull(text);
            return text;
        }
        Assert.StartsWith("Plot X^2 on", Text("""{"name":"plot","arguments":{"function":"X^2"}}"""));
        Assert.StartsWith("Plot an interesting function", Text("""{"name":"plot"}"""));
        Assert.DoesNotContain("{", Text("""{"name":"tour"}"""));
        Assert.NotNull(Reply("""{"id":1,"method":"prompts/get","params":{"name":"none"}}""")["error"]);
    }

    /// <summary>Starts a program, gives it something to read, and waits for what it writes.</summary>
    private static (int Code, byte[] Output, string Errors) Output(
        string tool, IEnumerable<string> arguments, string input = "", (string Name, string Value)? setting = null)
    {
        var how = new ProcessStartInfo(tool)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
        };
        foreach (var argument in arguments) how.ArgumentList.Add(argument);
        if (setting is var (name, value)) how.Environment[name] = value;
        using var process = Process.Start(how);
        Assert.NotNull(process);
        var output = new MemoryStream();
        var copying = process.StandardOutput.BaseStream.CopyToAsync(output);
        var errors = process.StandardError.ReadToEndAsync();
        process.StandardInput.BaseStream.Write(Encoding.UTF8.GetBytes(input));
        process.StandardInput.Close();
        if (!process.WaitForExit(60_000))
        {
            process.Kill(entireProcessTree: true);
            Assert.Fail($"{tool} didn't finish.");
        }
        copying.Wait();
        return (process.ExitCode, output.ToArray(), errors.Result);
    }

    /// <summary>The app as it was built beside these tests, which is what an AI app would start.</summary>
    private static string App
    {
        get
        {
            var app = Path.Combine(AppContext.BaseDirectory, "SN48GX.exe");
            Assert.True(File.Exists(app), $"{app} isn't there.");
            return app;
        }
    }

    /// <summary>What Claude's desktop app is given has to start the helper by itself.</summary>
    [Fact]
    public void MakesWhatClaudeInstalls() => thread.Run(() =>
    {
        var folder = Path.Combine(this.folder.Path, "sn48-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(folder);
        var bundle = ClaudeConnection.Make(folder, App);
        Assert.Equal(["SN-48GX.mcpb"], Directory.GetFileSystemEntries(folder).Select(Path.GetFileName));

        var @out = Path.Combine(folder, "out");
        ZipFile.ExtractToDirectory(bundle, @out);
        var manifest = Assert.IsType<JsonObject>(JsonNode.Parse(File.ReadAllBytes(Path.Combine(@out, "manifest.json"))));
        foreach (var key in new[] { "manifest_version", "name", "version", "description", "author", "server" }) Assert.NotNull(manifest[key]);
        Assert.Equal(McpHelper.Tools.Count, (manifest["tools"] as JsonArray)?.Count);
        var icon = BitmapDecoder.Create(new Uri(Path.Combine(@out, "icon.png")), BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0];
        Assert.Equal((256, 256), (icon.PixelWidth, icon.PixelHeight));

        var configuration = Assert.IsType<JsonObject>(manifest["server"]?["mcp_config"]);
        var arguments = Assert.IsType<JsonArray>(configuration["args"]).Select(argument => ((string?)argument)!.Replace("${__dirname}", @out));
        var command = (string?)configuration["command"];
        Assert.NotNull(command);
        var answer = Output(command, arguments, input: """{"id":7,"method":"ping"}""" + "\n");
        Assert.Equal(0, answer.Code);
        Assert.Equal(7, (int?)JsonNode.Parse(answer.Output)?["id"]);
    });

    // MARK: - On Windows

    /// <summary>The bundle holds what Claude's desktop app looks for, and says that it is for Windows.</summary>
    [Fact]
    public void TheBundleIsForWindows() => thread.Run(() =>
    {
        var app = @"C:\Program Files\SN-48GX\SN48GX.exe";
        var bundle = ClaudeConnection.Make(folder.Path, app);
        using var zip = ZipFile.OpenRead(bundle);
        Assert.Equal(["icon.png", "manifest.json", "server/connect.cmd"], zip.Entries.Select(entry => entry.FullName).Order(StringComparer.Ordinal));

        byte[] Contents(string name)
        {
            using var entry = zip.GetEntry(name)!.Open();
            var data = new MemoryStream();
            entry.CopyTo(data);
            return data.ToArray();
        }
        var manifest = Assert.IsType<JsonObject>(JsonNode.Parse(Contents("manifest.json")));
        Assert.Equal("0.3", (string?)manifest["manifest_version"]);
        Assert.Equal("sn48gx", (string?)manifest["name"]);
        Assert.Equal("SN-48GX", (string?)manifest["display_name"]);
        Assert.Equal(typeof(McpHelper).Assembly.GetName().Version!.ToString(3), (string?)manifest["version"]);
        Assert.Equal("Explore and use the HP 48GX calculator on your screen by talking to Claude.", (string?)manifest["description"]);
        Assert.Contains("the HP 48GX on your PC:", (string?)manifest["long_description"]);
        Assert.Contains("Nothing leaves your PC except through Claude.", (string?)manifest["long_description"]);
        Assert.DoesNotContain("Mac", (string?)manifest["long_description"]);
        Assert.Equal("""{"name":"GigaRip LLC","url":"https://sn48gx.com"}""", manifest["author"]?.ToJsonString());
        Assert.Equal("https://sn48gx.com", (string?)manifest["homepage"]);
        Assert.Equal("icon.png", (string?)manifest["icon"]);
        Assert.Equal("binary", (string?)manifest["server"]?["type"]);
        Assert.Equal("server/connect.cmd", (string?)manifest["server"]?["entry_point"]);
        Assert.Equal("cmd.exe", (string?)manifest["server"]?["mcp_config"]?["command"]);
        Assert.Equal(
            ["/d", "/c", @"${__dirname}\server\connect.cmd"], manifest["server"]?["mcp_config"]?["args"]?.AsArray().Select(argument => (string?)argument));
        Assert.Equal("""{"description":"Run RPL","name":"run"}""", manifest["tools"]?[0]?.ToJsonString());
        Assert.True((bool?)manifest["prompts_generated"]);
        Assert.Equal("""{"platforms":["win32"]}""", manifest["compatibility"]?.ToJsonString());

        var script = Encoding.UTF8.GetString(Contents("server/connect.cmd"));
        Assert.Equal(
            "@echo off\r\n"
            + "rem Starts the helper inside SN-48GX, wherever the app is now.\r\n"
            + "set \"app=C:\\Program Files\\SN-48GX\\SN48GX.exe\"\r\n"
            + "if exist \"%app%\" goto start\r\n"
            + "set \"app=%LOCALAPPDATA%\\SN48GX\\current\\SN48GX.exe\"\r\n"
            + "if exist \"%app%\" goto start\r\n"
            + ">&2 echo SN-48GX can't be found. Open it and choose Connect to Claude again.\r\n"
            + "exit /b 1\r\n"
            + ":start\r\n"
            + "\"%app%\" --mcp\r\n"
            + "exit /b %ERRORLEVEL%\r\n",
            script);
        // A percent sign in the path is not the start of a variable, and other alphabets are read as they were written.
        Assert.Contains("set \"app=C:\\100%% Björk\\SN48GX.exe\"\r\n", ClaudeConnection.Script(@"C:\100% Björk\SN48GX.exe"));
        Assert.Contains("\r\nchcp 65001 >nul 2>&1\r\n", ClaudeConnection.Script(@"C:\100% Björk\SN48GX.exe"));
    });

    /// <summary>The script finds the app where the installer puts it if it has gone from where it was, and says so if it is nowhere.</summary>
    [Fact]
    public void TheScriptFindsTheAppAgain()
    {
        var script = Path.Combine(folder.Path, "connect.cmd");
        File.WriteAllText(script, ClaudeConnection.Script(Path.Combine(folder.Path, "gone", "SN48GX.exe")), new UTF8Encoding(false));
        var local = Path.Combine(folder.Path, "Local");
        Directory.CreateDirectory(local);
        var nowhere = Output("cmd.exe", ["/d", "/c", script], setting: ("LOCALAPPDATA", local));
        Assert.Equal(1, nowhere.Code);
        Assert.Empty(nowhere.Output);
        Assert.Equal("SN-48GX can't be found. Open it and choose Connect to Claude again.", nowhere.Errors.Trim());

        // A copy of the app where the installer would have put it.
        static void CopyApp(string to)
        {
            Directory.CreateDirectory(to);
            foreach (var file in Directory.GetFiles(Path.GetDirectoryName(App)!, "SN48GX.*").Append(Path.Combine(Path.GetDirectoryName(App)!, "Velopack.dll")))
            {
                if (!Path.GetFileName(file).StartsWith("SN48GX.App.Tests", StringComparison.Ordinal)) File.Copy(file, Path.Combine(to, Path.GetFileName(file)));
            }
        }
        var installed = Path.Combine(local, "SN48GX", "current");
        CopyApp(installed);
        var found = Output("cmd.exe", ["/d", "/c", script], input: """{"id":8,"method":"ping"}""" + "\n", setting: ("LOCALAPPDATA", local));
        Assert.Equal(0, found.Code);
        Assert.Equal(8, (int?)JsonNode.Parse(found.Output)?["id"]);

        // Where it was comes first, while it is still there, even in a folder with awkward characters in its name.
        var awkward = Path.Combine(folder.Path, "It's 100% (here) & thére");
        CopyApp(awkward);
        Directory.Delete(installed, recursive: true);
        File.WriteAllText(script, ClaudeConnection.Script(Path.Combine(awkward, "SN48GX.exe")), new UTF8Encoding(false));
        found = Output("cmd.exe", ["/d", "/c", script], input: """{"id":9,"method":"ping"}""" + "\n", setting: ("LOCALAPPDATA", local));
        Assert.Equal("", found.Errors);
        Assert.Equal(0, found.Code);
        Assert.Equal(9, (int?)JsonNode.Parse(found.Output)?["id"]);
    }

    /// <summary>What is copied for other AI apps, each quoted in its own way.</summary>
    [Fact]
    public void WritesTheSettingsForOtherApps()
    {
        const string app = @"C:\Users\Some One\Apps\SN48GX.exe";
        Assert.Equal("""claude mcp add --scope user sn48gx -- "C:\Users\Some One\Apps\SN48GX.exe" --mcp""", McpHelper.CommandFor(app));
        Assert.Equal(
            "[mcp_servers.sn48gx]\ncommand = \"C:\\\\Users\\\\Some One\\\\Apps\\\\SN48GX.exe\"\nargs = [\"--mcp\"]\n", McpHelper.CodexSettingsFor(app));
        var settings = McpHelper.SettingsFor(app);
        Assert.Equal(
            """
            {
              "mcpServers": {
                "sn48gx": {
                  "args": [
                    "--mcp"
                  ],
                  "command": "C:\\Users\\Some One\\Apps\\SN48GX.exe"
                }
              }
            }
            """.ReplaceLineEndings("\n"),
            settings.ReplaceLineEndings("\n"));
        Assert.Equal(app, (string?)JsonNode.Parse(settings)?["mcpServers"]?["sn48gx"]?["command"]);

        // What the menu copies names the program that is running.
        Assert.Equal(Environment.ProcessPath, McpHelper.Executable);
        Assert.Equal(McpHelper.CommandFor(McpHelper.Executable), McpHelper.Command);
        Assert.Equal(McpHelper.CodexSettingsFor(McpHelper.Executable), McpHelper.CodexSettings);
        Assert.Equal(McpHelper.SettingsFor(McpHelper.Executable), McpHelper.Settings);
    }

    /// <summary>An app run from inside a zip file is in a temporary folder, which AI apps can't be told of.</summary>
    [Fact]
    public void AnAppInATemporaryFolderWillNotStay()
    {
        Assert.NotNull(McpHelper.PlacementProblemOf(Path.Combine(Path.GetTempPath(), "Temp1_SN48GX.zip", "SN48GX.exe")));
        Assert.Null(McpHelper.PlacementProblemOf(@"C:\Program Files\SN-48GX\SN48GX.exe"));
        Assert.Null(McpHelper.PlacementProblemOf(
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SN48GX", "current", "SN48GX.exe")));
        // A folder that only starts with the same letters is somewhere else.
        Assert.Null(McpHelper.PlacementProblemOf(Path.TrimEndingDirectorySeparator(Path.GetTempPath()) + @"orary\SN48GX.exe"));
    }

    /// <summary>The connection carries a line each way, to whoever has the same folder, and several at once.</summary>
    [Fact]
    public async Task ThePipeCarriesARequestAndItsAnswer()
    {
        // With nobody listening there is no answer, and no long wait for one.
        Assert.False(ControlPipe.IsListening);
        var watch = Stopwatch.StartNew();
        Assert.Null(ControlPipe.Ask("{}"u8.ToArray()));
        Assert.True(watch.Elapsed.TotalSeconds < 1);

        Assert.StartsWith("SN48GX-control-", ControlPipe.Name);
        Assert.Equal(31, ControlPipe.Name.Length);
        var listener = new ControlListener(async request =>
        {
            await Task.Delay(300);
            return [.. Enumerable.Reverse(request)];
        });
        try
        {
            Assert.True(ControlPipe.IsListening);
            Assert.Equal("cba"u8.ToArray(), ControlPipe.Ask("abc"u8.ToArray()));
            // A long one, of more than the pipe holds at a time.
            var longOne = Enumerable.Range(0, 300_000).Select(index => (byte)('a' + index % 26)).ToArray();
            Assert.Equal(Enumerable.Reverse(longOne), ControlPipe.Ask(longOne));

            watch.Restart();
            var several = await Task.WhenAll(Enumerable.Range(0, 5).Select(index => Task.Run(() => ControlPipe.Ask([(byte)('0' + index), (byte)'x']))));
            Assert.Equal(["x0", "x1", "x2", "x3", "x4"], several.Select(answer => Encoding.UTF8.GetString(answer!)));
            Assert.True(watch.Elapsed.TotalSeconds < 1.4, "They were answered one after another.");

            // Another folder's calculator is another pipe.
            var mine = ControlPipe.Name;
            using (new OwnFolder())
            {
                Assert.NotEqual(mine, ControlPipe.Name);
                Assert.Null(ControlPipe.Ask("abc"u8.ToArray()));
            }
            Assert.Equal(mine, ControlPipe.Name);
        }
        finally
        {
            listener.Stop();
        }
        Assert.False(ControlPipe.IsListening);
        Assert.Null(ControlPipe.Ask("abc"u8.ToArray()));
    }

    /// <summary>A calculator that stops before it answers leaves the helper with nothing, not waiting.</summary>
    [Fact]
    public void AnAnswerThatNeverComesIsNothing()
    {
        var listener = new ControlListener(_ => throw new InvalidOperationException());
        try
        {
            Assert.Null(ControlPipe.Ask("abc"u8.ToArray()));
        }
        finally
        {
            listener.Stop();
        }
    }

    /// <summary>Whether anything opens a kind of file is asked of Windows, which offering to look for something doesn't count as.</summary>
    [Fact]
    public void KnowsWhetherAnythingOpensAFile()
    {
        Assert.True(ClaudeConnection.CanBeOpened(@"C:\somewhere\notes.txt"));
        Assert.False(ClaudeConnection.CanBeOpened(@"C:\somewhere\SN-48GX.sn48gx-nothing-opens-this"));
    }

    /// <summary>The picture of the display is three dots to one, in black on white with a white edge.</summary>
    [Fact]
    public void DrawsTheDisplayAsAPicture()
    {
        var screen = new Bitmap();
        screen[0, 0] = true;
        screen[130, 63] = true;
        var data = AIControl.Picture(screen);
        Assert.NotNull(data);
        Assert.Equal(new byte[] { 0x89, (byte)'P', (byte)'N', (byte)'G' }, data[..4]);
        var picture = new FormatConvertedBitmap(
            BitmapDecoder.Create(new MemoryStream(data), BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad).Frames[0],
            System.Windows.Media.PixelFormats.Gray8, null, 0);
        Assert.Equal((405, 204), (picture.PixelWidth, picture.PixelHeight));
        var pixels = new byte[405 * 204];
        picture.CopyPixels(pixels, 405, 0);
        byte At(int x, int y) => pixels[y * 405 + x];
        Assert.Equal(255, At(0, 0));
        Assert.Equal(255, At(5, 5));
        Assert.Equal(0, At(6, 6));
        Assert.Equal(0, At(8, 8));
        Assert.Equal(255, At(9, 9));
        Assert.Equal(0, At(398, 197));
        Assert.Equal(255, At(399, 198));
        Assert.Equal(2 * 3 * 3, pixels.Count(pixel => pixel == 0));
    }

    /// <summary>The app itself, started as an AI app starts it, speaks the protocol on its standard input and output.</summary>
    [Fact]
    public void TheAppItselfIsTheHelper()
    {
        var said = string.Join("\n", [
            """{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-06-18","capabilities":{},"clientInfo":{"name":"test","version":"1"}}}""",
            """{"jsonrpc":"2.0","method":"notifications/initialized"}""",
            "",
            """{"jsonrpc":"2.0","id":2,"method":"tools/list"}""",
            """{"jsonrpc":"2.0","id":"three","method":"prompts/get","params":{"name":"plot","arguments":{"function":"'X^2' → «»"}}}""",
            "nonsense",
            """{"jsonrpc":"2.0","id":4,"method":"ping"}""",
        ]) + "\r\n";
        var answer = Output(App, ["--mcp"], input: said);
        Assert.Equal(0, answer.Code);
        Assert.Equal("", answer.Errors);
        // Nothing but the messages is written, with no mark at the start, and each is on a line of its own.
        Assert.Equal((byte)'{', answer.Output[0]);
        Assert.Equal((byte)'\n', answer.Output[^1]);
        Assert.DoesNotContain((byte)'\r', answer.Output);
        var lines = Encoding.UTF8.GetString(answer.Output).Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line => JsonNode.Parse(line)!).ToList();
        Assert.Equal(5, lines.Count);
        Assert.All(lines, line => Assert.Equal("2.0", (string?)line["jsonrpc"]));
        Assert.Equal(1, (int?)lines[0]["id"]);
        Assert.Equal("2025-06-18", (string?)lines[0]["result"]?["protocolVersion"]);
        Assert.Equal("sn48gx", (string?)lines[0]["result"]?["serverInfo"]?["name"]);
        Assert.Equal(typeof(McpHelper).Assembly.GetName().Version!.ToString(3), (string?)lines[0]["result"]?["serverInfo"]?["version"]);
        Assert.Equal(2, (int?)lines[1]["id"]);
        Assert.Equal(9, lines[1]["result"]?["tools"]?.AsArray().Count);
        Assert.Equal("three", (string?)lines[2]["id"]);
        Assert.StartsWith("Plot 'X^2' → «» on my HP 48GX", (string?)lines[2]["result"]?["messages"]?[0]?["content"]?["text"]);
        Assert.Equal(-32700, (int?)lines[3]["error"]?["code"]);
        Assert.Equal(4, (int?)lines[4]["id"]);
    }
}

/// <summary>The whole way from the helper to a running calculator and back.</summary>
[Collection(CalculatorCollection.Name)]
public sealed class AIControlWholeTests : IDisposable
{
    private readonly WindowThread thread = WindowThread.Shared;
    // The pipe is named after the folder, so each test's calculator has a pipe of its own.
    private readonly OwnFolder folder = new();
    private readonly List<(string Title, string Reason)> problems = [];

    public void Dispose() => folder.Dispose();

    /// <summary>What the Swift does before and after each test, round the test itself.</summary>
    private void Whole(Func<CalculatorModel, AIControl, Task> body) => thread.Run(async () =>
    {
        var model = CalculatorModel.Restored();
        model.Problem += (title, reason) => problems.Add((title, reason));
        var control = new AIControl(model, new Settings());
        try
        {
            control.Allow(true);
            Assert.Empty(problems);
            await Task.Delay(TimeSpan.FromSeconds(2));
            // Answers "Try To Recover Memory?", if a new calculator asks.
            model.KeyDown(Key.F);
            await Task.Delay(TimeSpan.FromSeconds(0.2));
            model.KeyUp(Key.F);
            await Task.Delay(TimeSpan.FromSeconds(1));

            await body(model, control);
        }
        finally
        {
            control.Allow(false);
            model.Stop();
        }
    });

    private static async Task<(string Text, bool Failed, byte[]? Picture)> Call(string tool, object? arguments = null, string session = "one")
    {
        var message = JsonSerializer.SerializeToUtf8Bytes(
            new { id = 1, method = "tools/call", @params = new { name = tool, arguments = arguments ?? new { } } });
        var data = await Task.Run(() => McpHelper.Answer(message, session, ControlPipe.Ask));
        Assert.NotNull(data);
        var reply = Assert.IsType<JsonObject>(JsonNode.Parse(data));
        var result = reply["result"] as JsonObject;
        Assert.True(result != null, reply.ToJsonString());
        var content = Assert.IsType<JsonArray>(result["content"]);
        return (
            (string?)content[0]?["text"] ?? "", (bool?)result["isError"] ?? false,
            content.Count > 1 ? Convert.FromBase64String((string?)content[1]?["data"] ?? "") : null);
    }

    /// <summary>Whether it is a picture of the display.</summary>
    private static bool IsPicture(byte[]? data)
    {
        if (data == null) return false;
        var frame = BitmapDecoder.Create(new MemoryStream(data), BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0];
        return frame.PixelWidth == (Bitmap.Width + 4) * 3 && frame.PixelHeight == (Bitmap.Height + 4) * 3;
    }

    [Fact]
    public void RunsAndReads() => Whole(async (_, _) =>
    {
        var answer = await Call("run", new { text = "2 3 + 'A B' SIZE" });
        Assert.True(answer.Failed, answer.Text);
        answer = await Call("run", new { text = "2 3 + \"two words\"" });
        Assert.Equal("1: \"two words\"\n2: 5", answer.Text);
        answer = await Call("run", new { text = "CLEAR <<  -> N << N 2 * >> >> 'TWICE' STO 72 TWICE" });
        Assert.Equal("1: 144", answer.Text);
        answer = await Call("run", new { text = "CLEAR +" });
        Assert.True(answer.Failed);
        Assert.Contains("Too Few Arguments", answer.Text);
        // And carries on after the error.
        answer = await Call("run", new { text = "7" });
        Assert.Equal("1: 7", answer.Text);
        answer = await Call("press_keys", new { keys = new[] { "8", "ENTER", "+" } });
        Assert.True(IsPicture(answer.Picture));
        answer = await Call("read_stack");
        Assert.Equal("1: 15", answer.Text);
        answer = await Call("press_keys", new { keys = new[] { "BOGUS" } });
        Assert.True(answer.Failed);
    });

    [Fact]
    public void StopsWhatIsTakingTooLong() => Whole(async (_, _) =>
    {
        var answer = await Call("run", new { text = "5 DO UNTIL 0 END", wait = 1 });
        Assert.Contains("still working", answer.Text);
        answer = await Call("run", new { text = "1" });
        Assert.True(answer.Failed);
        answer = await Call("press_keys", new { keys = new[] { "ON" } });
        answer = await Call("read_stack");
        // ON may have stopped it with the 0 on the stack too.
        Assert.EndsWith(": 5", answer.Text);
        answer = await Call("reset");
        answer = await Call("read_stack");
        Assert.Equal("The stack is empty.", answer.Text);
        // A wait isn't the end of the program, though the processor sleeps through it.
        answer = await Call("run", new { text = "1 WAIT 9" });
        Assert.Equal("1: 9", answer.Text);
    });

    [Fact]
    public void LooksAtWhatIsStored() => Whole(async (_, control) =>
    {
        var answer = await Call("list_variables");
        Assert.Contains("Directory: { HOME }", answer.Text);
        Assert.Contains("Nothing is stored here.", answer.Text);
        await Call("run", new { text = "<< DUP * >> 'SQ2' STO 9.5_m 'LEN' STO 'WORK' CRDIR WORK \"deep\" 'NOTE' STO 5 6" });
        Assert.Single(control.KeptMemories);

        // The calculator is in WORK, and stays there with its stack however it is looked at.
        answer = await Call("list_variables");
        Assert.Contains("Directory: { HOME WORK }\n", answer.Text);
        Assert.EndsWith("1 stored here, in the order of the VAR menu:\nNOTE: string", answer.Text);
        answer = await Call("list_variables", new { directory = "HOME" });
        Assert.EndsWith("WORK: directory\nLEN: unit object\nSQ2: program", answer.Text);
        Assert.Contains("Free memory: ", answer.Text);
        answer = await Call("read_variable", new { name = "SQ2" });
        Assert.Equal("« DUP * »", answer.Text);
        answer = await Call("read_variable", new { name = "NOTE", directory = "{ HOME WORK }" });
        Assert.Equal("\"deep\"", answer.Text);
        answer = await Call("read_variable", new { name = "NOTE", directory = "HOME" });
        Assert.True(answer.Failed);
        answer = await Call("list_variables", new { directory = "HOME NONE" });
        Assert.True(answer.Failed);
        answer = await Call("read_variable", new { name = "1 2 +" });
        Assert.True(answer.Failed);
        answer = await Call("run", new { text = "PATH" });
        Assert.Equal("1: { HOME WORK }\n2: 6\n3: 5", answer.Text);
        // Only the one that changed things had the memory kept for it.
        Assert.Single(control.KeptMemories);
    });

    [Fact]
    public void PressesSlowlyToTeach() => Whole(async (_, _) =>
    {
        var start = Stopwatch.StartNew();
        var answer = await Call("press_keys", new { keys = new[] { "4", "ENTER", "5", "*" }, slow = true });
        Assert.True(start.Elapsed.TotalSeconds > 3);
        answer = await Call("read_stack");
        Assert.Equal("1: 20", answer.Text);
        answer = await Call("press_keys", new { keys = Enumerable.Repeat("1", 41), slow = true });
        Assert.True(answer.Failed);
    });

    [Fact]
    public void TurnsItselfOn() => Whole(async (model, _) =>
    {
        await Call("run", new { text = "3" });
        await Call("press_keys", new { keys = new[] { "RSHIFT", "ON" } });
        Assert.False(model.IsOn);
        var answer = await Call("run", new { text = "4" });
        Assert.Equal("1: 4\n2: 3", answer.Text);
    });

    [Fact]
    public void GoesBack() => Whole(async (_, control) =>
    {
        await Call("run", new { text = "77 'MINE' STO 42" }, session: "one");
        Assert.Single(control.KeptMemories);
        await Task.Delay(TimeSpan.FromSeconds(0.1));
        await Call("run", new { text = "'MINE' PURGE CLEAR" }, session: "two");
        Assert.Equal(2, control.KeptMemories.Count);
        await Call("run", new { text = "1 2 3" }, session: "two");
        Assert.Equal(2, control.KeptMemories.Count);
        control.GoBack(control.KeptMemories[0]);
        Assert.Empty(problems);
        // What was there before going back is kept as well.
        Assert.Equal(3, control.KeptMemories.Count);
        var answer = await Call("read_stack");
        Assert.Equal("1: 42", answer.Text);
        answer = await Call("run", new { text = "MINE" }, session: "two");
        Assert.Equal("1: 77\n2: 42", answer.Text);
    });

    [Fact]
    public void LeavesWhatTheUserIsDoing() => Whole(async (_, _) =>
    {
        await Call("run", new { text = "6" });
        await Call("press_keys", new { keys = new[] { "1", "2" } });
        var answer = await Call("run", new { text = "7" });
        Assert.True(answer.Failed, answer.Text);
        Assert.NotNull(answer.Picture);
        answer = await Call("read_modes");
        Assert.Contains("in the middle of something", answer.Text);
        answer = await Call("run", new { text = "7", force = true });
        Assert.Equal("1: 7\n2: 6", answer.Text);
        // An error message alone is cleared, as before.
        answer = await Call("run", new { text = "DROP2 DROP" });
        Assert.True(answer.Failed, answer.Text);
        answer = await Call("run", new { text = "8" });
        Assert.Equal("1: 8", answer.Text);
        // A form is something in the middle too.
        await Call("press_keys", new { keys = new[] { "RSHIFT", "8" } });
        answer = await Call("run", new { text = "9" });
        Assert.True(answer.Failed, answer.Text);
    });

    [Fact]
    public void TheUserCanTakeOver() => Whole(async (model, _) =>
    {
        await Call("run", new { text = "1" });
        var pressing = Call("press_keys", new { keys = new[] { "2", "ENTER", "3", "ENTER", "4", "ENTER", "5", "ENTER" }, slow = true });
        await Task.Delay(TimeSpan.FromSeconds(1.5));
        Assert.True(model.AIIsAtTheKeys);
        model.KeyDown(Key.D9);
        await Task.Delay(TimeSpan.FromSeconds(0.2));
        model.KeyUp(Key.D9);
        var answer = await pressing;
        Assert.True(answer.Failed, answer.Text);
        Assert.Contains("The user pressed a key", answer.Text);
        Assert.False(model.AIIsAtTheKeys);
        // The AI got no further than where the user came in, and the user's key is there.
        var stack = await Call("press_keys", new { keys = new[] { "ENTER" } });
        Assert.DoesNotContain("1: 5", stack.Text);
        Assert.True(stack.Text.Contains(": 9") || stack.Text.Contains(": 29"), stack.Text);
    });

    [Fact]
    public void KeysGiveBackTheStackAndErrors() => Whole(async (_, _) =>
    {
        var answer = await Call("press_keys", new { keys = new[] { "4", "ENTER", "5", "*" } });
        Assert.EndsWith("1: 20", answer.Text);
        answer = await Call("press_keys", new { keys = new[] { "+" } });
        Assert.True(answer.Failed, answer.Text);
        Assert.Contains("Too Few Arguments", answer.Text);
    });

    [Fact]
    public void ReadsTheModes() => Whole(async (_, _) =>
    {
        var answer = await Call("read_modes");
        foreach (var line in new[] { "Angles: degrees", "Binary integers: decimal, 64 bits", "Numbers: standard", "The display is at the stack." })
        {
            Assert.Contains(line, answer.Text);
        }
        await Call("run", new { text = "RAD CYLIN HEX 16 STWS 3 FIX" });
        answer = await Call("read_modes");
        foreach (var line in new[] { "Angles: radians", "Coordinates: cylindrical", "Binary integers: hexadecimal, 16 bits", "Numbers: fixed with 3 digits" })
        {
            Assert.Contains(line, answer.Text);
        }
    });

    [Fact]
    public void UndoesWhatTheAIDid() => Whole(async (model, control) =>
    {
        await Call("run", new { text = "1 2" });
        await Call("run", new { text = "+ 'SUM' STO 9" });
        Assert.Equal(["“1 2”", "“+ 'SUM' STO 9”"], control.Undoable.Select(entry => entry.What));
        var answer = await Call("undo");
        Assert.Equal("Put back as it was before your “+ 'SUM' STO 9”.\n1: 2\n2: 1", answer.Text);
        answer = await Call("list_variables");
        Assert.DoesNotContain("SUM", answer.Text);

        // Not once the user has pressed a key, as that would lose what they did.
        model.KeyDown(Key.D5);
        await Task.Delay(TimeSpan.FromSeconds(0.2));
        model.KeyUp(Key.D5);
        await Task.Delay(TimeSpan.FromSeconds(0.3));
        answer = await Call("undo");
        Assert.True(answer.Failed, answer.Text);
        // But the user can.
        control.Undo();
        answer = await Call("read_stack");
        Assert.Equal("The stack is empty.", answer.Text);
        answer = await Call("undo");
        Assert.True(answer.Failed, answer.Text);
    });

    /// <summary>Putting the machine back mustn't put its clock back.</summary>
    [Fact]
    public void UndoKeepsTheClockRight() => Whole(async (_, _) =>
    {
        await Call("run", new { text = "TICKS 'T0' STO" });
        var start = Stopwatch.StartNew();
        await Call("run", new { text = "1" });
        await Task.Delay(TimeSpan.FromSeconds(2));
        await Call("undo");
        var answer = await Call("run", new { text = "TICKS T0 - B→R 8192 /" });
        Assert.True(double.TryParse(answer.Text[Math.Min(3, answer.Text.Length)..], CultureInfo.InvariantCulture, out var calculator), answer.Text);
        Assert.InRange(calculator - start.Elapsed.TotalSeconds, -1.5, 1.5);
    });

    [Fact]
    public void OffMeansOff() => Whole(async (_, control) =>
    {
        control.Allow(false);
        Assert.False(ControlPipe.IsListening);
        var answer = await Call("read_stack");
        Assert.True(answer.Failed);
        control.Allow(true);
        answer = await Call("read_stack");
        Assert.False(answer.Failed, answer.Text);
        // Where the Mac's socket is a file that only its owner can open, the pipe is this user's and nobody else's.
        Assert.True(ControlPipe.IsListening);
        using var pipe = new NamedPipeClientStream(".", ControlPipe.Name, PipeDirection.InOut, PipeOptions.CurrentUserOnly);
        pipe.Connect(2000);
        var security = pipe.GetAccessControl();
        var me = WindowsIdentity.GetCurrent().User;
        Assert.Equal(me, security.GetOwner(typeof(SecurityIdentifier)));
        var rules = security.GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<PipeAccessRule>().ToList();
        Assert.NotEmpty(rules);
        Assert.All(rules, rule => Assert.True(rule.AccessControlType == AccessControlType.Allow && rule.IdentityReference.Equals(me), rule.IdentityReference.Value));
    });

    /// <summary>Typing much faster than real time mustn't put the calculator's clock ahead.</summary>
    [Fact]
    public void ClockIsUnmovedByTyping() => Whole(async (_, _) =>
    {
        await Call("run", new { text = "TICKS 'T0' STO" });
        var start = Stopwatch.StartNew();
        await Call("run", new { text = "\"" + string.Concat(Enumerable.Repeat("ABCDE", 60)) + "\" DROP" });
        var answer = await Call("run", new { text = "TICKS T0 - B→R 8192 /" });
        var passed = start.Elapsed.TotalSeconds;
        Assert.True(double.TryParse(answer.Text[Math.Min(3, answer.Text.Length)..], CultureInfo.InvariantCulture, out var calculator), answer.Text);
        Assert.InRange(calculator - passed, -1.5, 1.5);
    });
}
