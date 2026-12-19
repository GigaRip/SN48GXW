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
using System.Runtime.InteropServices;

namespace SN48GX.App;

/// <summary>
/// The key click. The sound is synthesised here rather than shipped as a
/// recording: a short burst of noise for the snap, over a quick low thud.
/// </summary>
internal static class KeySound
{
    private const uint Async = 0x0001;
    private const uint NoDefault = 0x0002;
    private const uint Memory = 0x0004;

    [DllImport("winmm.dll", EntryPoint = "PlaySoundW", SetLastError = false)]
    private static extern bool PlaySound(IntPtr sound, IntPtr module, uint flags);

    // The sound plays from this memory after the call returns, so it is pinned for good.
    private static readonly GCHandle Click = GCHandle.Alloc(ClickWav(), GCHandleType.Pinned);

    /// <summary>The click is off unless it is turned on.</summary>
    public static bool IsEnabled { get; set; }

    public static void Play()
    {
        if (!IsEnabled) return;
        PlaySound(Click.AddrOfPinnedObject(), IntPtr.Zero, Async | NoDefault | Memory);
    }

    /// <summary>A 40 ms mono 16-bit WAV file holding the click.</summary>
    public static byte[] ClickWav()
    {
        const double sampleRate = 44_100.0;
        var count = (int)(sampleRate * 0.040);

        ulong seed = 0x48;
        double Noise()
        {
            unchecked
            {
                seed = seed * 6364136223846793005 + 1442695040888963407;
            }
            return (seed >> 33) / (double)(1 << 30) - 1;
        }

        var samples = new short[count];
        var previous = 0.0;
        for (var index = 0; index < count; index++)
        {
            var t = index / sampleRate;
            // Differencing the noise takes out its low end, leaving a crisp tick.
            var raw = Noise();
            var snap = (raw - previous) * 0.5 * Math.Exp(-t / 0.0022);
            previous = raw;
            var thud = Math.Sin(2 * Math.PI * 950 * t) * 0.45 * Math.Exp(-t / 0.007);
            var value = Math.Clamp(snap * 0.8 + thud, -1, 1);
            // The Mac plays the click at six tenths of its volume.
            samples[index] = (short)(value * 26_000 * 0.6);
        }

        var dataSize = (uint)(samples.Length * 2);
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write("RIFF"u8);
        writer.Write(36 + dataSize);
        writer.Write("WAVEfmt "u8);
        writer.Write(16u);
        writer.Write((ushort)1);
        writer.Write((ushort)1);
        writer.Write((uint)sampleRate);
        writer.Write((uint)sampleRate * 2);
        writer.Write((ushort)2);
        writer.Write((ushort)16);
        writer.Write("data"u8);
        writer.Write(dataSize);
        foreach (var sample in samples) writer.Write(sample);
        writer.Flush();
        return stream.ToArray();
    }
}
