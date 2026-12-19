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
using System.IO.Pipes;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using SN48GX.Engine;

namespace SN48GX.App;

/// <summary>
/// The private connection between the helper an AI starts and the calculator on the screen. It
/// is a named pipe that only this user can open, so nothing outside this PC or this user can
/// reach it. Each request is one line of JSON, as is its answer, and then the connection closes.
/// </summary>
internal static class ControlPipe
{
    public const int LongestLine = 1 << 20;

    /// <summary>How long the helper waits for a calculator that is listening to take its call, in milliseconds.</summary>
    private const int ConnectTimeout = 2000;

    /// <summary>
    /// Named after the app's own folder, as the Mac's socket is a file in it. A calculator with
    /// its files somewhere else has a pipe of its own.
    /// </summary>
    public static string Name
    {
        get
        {
            var folder = Path.GetFullPath(Storage.Folder).ToLowerInvariant();
            var hash = SHA256.HashData(Encoding.UTF8.GetBytes(folder));
            return "SN48GX-control-" + Convert.ToHexString(hash, 0, 8).ToLowerInvariant();
        }
    }

    /// <summary>Only this user can open either end, which is what the Mac's file mode and its check of who is calling do.</summary>
    internal const PipeOptions Options = PipeOptions.CurrentUserOnly | PipeOptions.Asynchronous;

    /// <summary>
    /// Whether a calculator is listening. The pipes are listed rather than this one tried, as
    /// trying it would use up a connection.
    /// </summary>
    public static bool IsListening
    {
        get
        {
            var name = Name;
            try
            {
                return Directory.EnumerateFiles(@"\\.\pipe\").Any(pipe => Path.GetFileName(pipe).Equals(name, StringComparison.OrdinalIgnoreCase));
            }
            catch (Exception problem) when (problem is IOException or UnauthorizedAccessException or ArgumentException)
            {
                // If they can't be listed, connecting will tell.
                return true;
            }
        }
    }

    /// <summary>Reads up to a line break, or gives nothing if the connection closes before one.</summary>
    internal static byte[]? ReadLine(Stream pipe)
    {
        var line = new MemoryStream();
        var buffer = new byte[65536];
        while (line.Length <= (long)LongestLine * 8)
        {
            var count = pipe.Read(buffer, 0, buffer.Length);
            if (count <= 0) return null;
            line.Write(buffer, 0, count);
            if (buffer[count - 1] == 10) return line.GetBuffer().AsSpan(0, (int)line.Length - 1).ToArray();
        }
        return null;
    }

    internal static async Task<byte[]?> ReadLineAsync(Stream pipe, CancellationToken stopped)
    {
        var line = new MemoryStream();
        var buffer = new byte[65536];
        while (line.Length <= (long)LongestLine * 8)
        {
            var count = await pipe.ReadAsync(buffer, stopped).ConfigureAwait(false);
            if (count <= 0) return null;
            line.Write(buffer, 0, count);
            if (buffer[count - 1] == 10) return line.GetBuffer().AsSpan(0, (int)line.Length - 1).ToArray();
        }
        return null;
    }

    internal static byte[] Line(byte[] data)
    {
        var line = new byte[data.Length + 1];
        data.CopyTo(line, 0);
        line[^1] = 10;
        return line;
    }

    /// <summary>
    /// Sends a request and waits for the answer. Used by the helper. Nothing means that no
    /// calculator is listening, or that it stopped before it answered.
    /// </summary>
    public static byte[]? Ask(byte[] request)
    {
        // Connecting to a pipe that isn't there would wait out its whole time.
        if (!IsListening) return null;
        try
        {
            using var pipe = new NamedPipeClientStream(".", Name, PipeDirection.InOut, Options);
            pipe.Connect(ConnectTimeout);
            pipe.Write(Line(request));
            pipe.Flush();
            return ReadLine(pipe);
        }
        catch (Exception problem) when (problem is IOException or TimeoutException or UnauthorizedAccessException
            or ObjectDisposedException or InvalidOperationException)
        {
            return null;
        }
    }
}

/// <summary>Listens for the helper's requests, while the user allows it.</summary>
internal sealed class ControlListener
{
    private readonly string name = ControlPipe.Name;
    private readonly Func<byte[], Task<byte[]>> answer;
    private readonly CancellationTokenSource stopped = new();
    private readonly object guard = new();
    /// <summary>The end of the pipe that is waiting for the next helper to call.</summary>
    private NamedPipeServerStream? waiting;

    /// <summary><paramref name="answer"/> is given each request and whoever made it is sent what it returns.</summary>
    public ControlListener(Func<byte[], Task<byte[]>> answer)
    {
        this.answer = answer;
        try
        {
            waiting = MakePipe();
        }
        catch (Exception problem) when (problem is IOException or UnauthorizedAccessException)
        {
            throw new Failure("The connection can't be made", problem);
        }
        _ = Task.Run(Listen);
    }

    public sealed class Failure(string what, Exception problem) : Exception($"{what}: {problem.Message}", problem);

    private NamedPipeServerStream MakePipe() =>
        new(name, PipeDirection.InOut, NamedPipeServerStream.MaxAllowedServerInstances, PipeTransmissionMode.Byte, ControlPipe.Options);

    /// <summary>Takes each call as it comes. Several can be answered at once.</summary>
    private async Task Listen()
    {
        while (true)
        {
            NamedPipeServerStream? pipe;
            lock (guard) pipe = waiting;
            if (pipe == null) return;
            try
            {
                await pipe.WaitForConnectionAsync(stopped.Token).ConfigureAwait(false);
            }
            catch (Exception problem) when (problem is IOException or OperationCanceledException or ObjectDisposedException)
            {
                // One that hung up before it was answered. The next is waited for with a new end.
                pipe.Dispose();
                pipe = null;
            }
            lock (guard)
            {
                if (stopped.IsCancellationRequested)
                {
                    pipe?.Dispose();
                    return;
                }
                try
                {
                    waiting = MakePipe();
                }
                catch (Exception problem) when (problem is IOException or UnauthorizedAccessException)
                {
                    // Nothing more can be listened for. Whoever is on the line is still answered.
                    waiting = null;
                }
            }
            if (pipe != null) _ = Serve(pipe);
        }
    }

    private async Task Serve(NamedPipeServerStream pipe)
    {
        try
        {
            if (await ControlPipe.ReadLineAsync(pipe, stopped.Token).ConfigureAwait(false) is not { } request) return;
            var reply = ControlPipe.Line(await answer(request).ConfigureAwait(false));
            await pipe.WriteAsync(reply).ConfigureAwait(false);
            await pipe.FlushAsync().ConfigureAwait(false);
            // The helper has it all before this end goes.
            if (OperatingSystem.IsWindows()) pipe.WaitForPipeDrain();
        }
        catch (Exception)
        {
            // Whoever asked has gone, or the calculator has. The helper says it can't be reached.
        }
        finally
        {
            pipe.Dispose();
        }
    }

    public void Stop()
    {
        lock (guard)
        {
            stopped.Cancel();
            // Gone at once, so that nobody can call from now on.
            waiting?.Dispose();
            waiting = null;
        }
    }
}
