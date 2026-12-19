// -----------------------------------------------------------------------------
// Copyright © 2026 GigaRip LLC.
//
// Licensed under the MIT License or the Apache License, Version 2.0, at your
// option. See LICENSE-MIT and LICENSE-APACHE in the repository root.
//
// SPDX-License-Identifier: MIT OR Apache-2.0
// -----------------------------------------------------------------------------

using System;

namespace SN48GX.App;

/// <summary>
/// The moulded texture of the case: smoothed noise lit from one side, made here rather than
/// shipped as a picture. It tiles, and is laid over a surface to lighten and darken it.
/// </summary>
internal static class Grain
{
    public const int Side = 256;
    /// <summary>Texels to a point: the tile is 64 points across.</summary>
    public const double TexelsPerPoint = 4;

    /// <summary>The tile's brightness, from 0 to 1, row by row.</summary>
    public static readonly float[] Tile = MakeTile();

    private static int At(int x, int y) => (y + Side) % Side * Side + (x + Side) % Side;

    private static float[] MakeTile()
    {
        // A fixed seed keeps the texture the same on every launch.
        ulong seed = 0x48;
        var height = new float[Side * Side];
        for (var index = 0; index < height.Length; index++)
        {
            unchecked
            {
                seed = seed * 6364136223846793005 + 1442695040888963407;
            }
            height[index] = (float)(seed >> 33) / (1u << 31);
        }
        for (var pass = 0; pass < 2; pass++)
        {
            var source = (float[])height.Clone();
            for (var y = 0; y < Side; y++)
            {
                for (var x = 0; x < Side; x++)
                {
                    float sum = 0;
                    for (var dy = -1; dy <= 1; dy++)
                    {
                        for (var dx = -1; dx <= 1; dx++) sum += source[At(x + dx, y + dy)];
                    }
                    height[At(x, y)] = sum / 9;
                }
            }
        }
        var pixels = new float[Side * Side];
        for (var y = 0; y < Side; y++)
        {
            for (var x = 0; x < Side; x++)
            {
                var slope = height[At(x + 1, y + 1)] - height[At(x - 1, y - 1)];
                pixels[At(x, y)] = (byte)Math.Max(0, Math.Min(255, 128 + slope * 420)) / 255f;
            }
        }
        return pixels;
    }

    /// <summary>The tile's brightness at a place in points, smoothed between texels.</summary>
    public static float Sample(double x, double y)
    {
        var u = x * TexelsPerPoint - 0.5;
        var v = y * TexelsPerPoint - 0.5;
        var x0 = (int)Math.Floor(u);
        var y0 = (int)Math.Floor(v);
        var fx = (float)(u - x0);
        var fy = (float)(v - y0);
        x0 = (x0 % Side + Side) % Side;
        y0 = (y0 % Side + Side) % Side;
        var top = Tile[At(x0, y0)] * (1 - fx) + Tile[At(x0 + 1, y0)] * fx;
        var bottom = Tile[At(x0, y0 + 1)] * (1 - fx) + Tile[At(x0 + 1, y0 + 1)] * fx;
        return top * (1 - fy) + bottom * fy;
    }
}
