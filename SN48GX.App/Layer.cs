// -----------------------------------------------------------------------------
// Copyright © 2026 GigaRip LLC.
//
// Licensed under the MIT License or the Apache License, Version 2.0, at your
// option. See LICENSE-MIT and LICENSE-APACHE in the repository root.
//
// SPDX-License-Identifier: MIT OR Apache-2.0
// -----------------------------------------------------------------------------

using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace SN48GX.App;

/// <summary>
/// A picture of part of the face, in the pixels of the screen it is for. The case and the
/// keys are built up from these, because what gives them their look — soft edges and the
/// moulded texture — are things WPF can't draw directly.
/// </summary>
internal sealed class Layer
{
    /// <summary>Where the picture's first pixel is on the face, in pixels.</summary>
    public readonly int X, Y;
    public readonly int Width, Height;
    /// <summary>Pixels to a point.</summary>
    public readonly double Scale;
    /// <summary>Blue, green, red and alpha, the colours already multiplied by the alpha.</summary>
    private readonly byte[] pixels;

    private Layer(int x, int y, int width, int height, double scale, byte[] pixels)
    {
        X = x;
        Y = y;
        Width = width;
        Height = height;
        Scale = scale;
        this.pixels = pixels;
    }

    /// <summary>What <paramref name="draw"/> draws within an area of the face, given in points.</summary>
    public static Layer Draw(Rect area, double scale, Action<DrawingContext> draw)
    {
        var x = (int)Math.Floor(area.Left * scale + 1e-6);
        var y = (int)Math.Floor(area.Top * scale + 1e-6);
        var width = Math.Max(1, (int)Math.Ceiling(area.Right * scale - 1e-6) - x);
        var height = Math.Max(1, (int)Math.Ceiling(area.Bottom * scale - 1e-6) - y);

        var visual = new DrawingVisual();
        using (var context = visual.RenderOpen())
        {
            context.PushTransform(new TranslateTransform(-x / scale, -y / scale));
            draw(context);
            context.Pop();
        }
        var bitmap = new RenderTargetBitmap(width, height, 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var pixels = new byte[width * height * 4];
        bitmap.CopyPixels(pixels, width * 4, 0);
        return new Layer(x, y, width, height, scale, pixels);
    }

    /// <summary>The area the picture covers, in points.</summary>
    public Rect Area => new(X / Scale, Y / Scale, Width / Scale, Height / Scale);

    /// <summary>
    /// The picture out of focus, as the Mac blurs it: each pixel spread in a bell curve whose
    /// standard deviation is <paramref name="radius"/> points. It grows to hold what spreads past its edges.
    /// </summary>
    public Layer Blurred(double radius)
    {
        var sigma = radius * Scale;
        var reach = (int)Math.Ceiling(sigma * 3);
        if (reach < 1) return this;
        var kernel = new float[reach * 2 + 1];
        float total = 0;
        for (var index = -reach; index <= reach; index++)
        {
            total += kernel[index + reach] = (float)Math.Exp(-index * index / (2 * sigma * sigma));
        }
        for (var index = 0; index < kernel.Length; index++) kernel[index] /= total;

        int width = Width + 2 * reach, height = Height + 2 * reach;
        // Across, into a picture wider by the reach on each side.
        var across = new float[width * Height * 4];
        for (var y = 0; y < Height; y++)
        {
            for (var x = 0; x < Width; x++)
            {
                var source = (y * Width + x) * 4;
                if (pixels[source + 3] == 0) continue;
                for (var tap = 0; tap < kernel.Length; tap++)
                {
                    var target = (y * width + x + tap) * 4;
                    var weight = kernel[tap];
                    across[target] += pixels[source] * weight;
                    across[target + 1] += pixels[source + 1] * weight;
                    across[target + 2] += pixels[source + 2] * weight;
                    across[target + 3] += pixels[source + 3] * weight;
                }
            }
        }
        // Then down.
        var result = new float[width * height * 4];
        for (var y = 0; y < Height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var source = (y * width + x) * 4;
                if (across[source + 3] == 0) continue;
                for (var tap = 0; tap < kernel.Length; tap++)
                {
                    var target = ((y + tap) * width + x) * 4;
                    var weight = kernel[tap];
                    result[target] += across[source] * weight;
                    result[target + 1] += across[source + 1] * weight;
                    result[target + 2] += across[source + 2] * weight;
                    result[target + 3] += across[source + 3] * weight;
                }
            }
        }
        var blurred = new byte[result.Length];
        for (var index = 0; index < result.Length; index++) blurred[index] = (byte)Math.Min(255f, result[index] + 0.5f);
        return new Layer(X - reach, Y - reach, width, height, Scale, blurred);
    }

    /// <summary>Lays another picture on top of this one, where they overlap.</summary>
    public Layer Under(Layer top, double opacity = 1)
    {
        var strength = (float)opacity;
        int left = Math.Max(X, top.X), right = Math.Min(X + Width, top.X + top.Width);
        int first = Math.Max(Y, top.Y), last = Math.Min(Y + Height, top.Y + top.Height);
        for (var y = first; y < last; y++)
        {
            for (var x = left; x < right; x++)
            {
                var source = ((y - top.Y) * top.Width + x - top.X) * 4;
                var alpha = top.pixels[source + 3] * strength;
                if (alpha <= 0) continue;
                var target = ((y - Y) * Width + x - X) * 4;
                var keep = 1 - alpha / 255f;
                for (var channel = 0; channel < 4; channel++)
                {
                    pixels[target + channel] = (byte)Math.Min(
                        255f, top.pixels[source + channel] * strength + pixels[target + channel] * keep + 0.5f);
                }
            }
        }
        return this;
    }

    /// <summary>Keeps only what lies inside a shape, given in points on the face.</summary>
    public Layer ClippedTo(Geometry shape)
    {
        var mask = Draw(Area, Scale, context => context.DrawGeometry(Brushes.White, null, shape));
        for (var index = 0; index < pixels.Length; index += 4)
        {
            var alpha = mask.pixels[index + 3];
            if (alpha == 255) continue;
            for (var channel = 0; channel < 4; channel++)
            {
                pixels[index + channel] = (byte)((pixels[index + channel] * alpha + 127) / 255);
            }
        }
        return this;
    }

    /// <summary>
    /// Lays the case's texture over the picture so that it lightens and darkens what is there:
    /// the "overlay" way of mixing, which WPF hasn't got. The tile starts at <paramref name="origin"/>.
    /// </summary>
    public Layer Textured(double opacity, Point origin)
    {
        var strength = (float)opacity;
        for (var y = 0; y < Height; y++)
        {
            for (var x = 0; x < Width; x++)
            {
                var index = (y * Width + x) * 4;
                var alpha = pixels[index + 3];
                if (alpha == 0) continue;
                var grain = Grain.Sample((X + x + 0.5) / Scale - origin.X, (Y + y + 0.5) / Scale - origin.Y);
                for (var channel = 0; channel < 3; channel++)
                {
                    var colour = pixels[index + channel] / (float)alpha;
                    var mixed = colour < 0.5f ? 2 * colour * grain : 1 - 2 * (1 - colour) * (1 - grain);
                    colour += (mixed - colour) * strength;
                    pixels[index + channel] = (byte)Math.Clamp(colour * alpha + 0.5f, 0f, alpha);
                }
            }
        }
        return this;
    }

    /// <summary>Makes every colour lighter, or darker, by the same amount.</summary>
    public Layer Brightened(double amount)
    {
        var change = (float)amount;
        for (var index = 0; index < pixels.Length; index += 4)
        {
            var alpha = pixels[index + 3];
            if (alpha == 0) continue;
            for (var channel = 0; channel < 3; channel++)
            {
                var colour = pixels[index + channel] / (float)alpha + change;
                pixels[index + channel] = (byte)Math.Clamp(colour * alpha + 0.5f, 0f, alpha);
            }
        }
        return this;
    }

    public Layer Copy() => new(X, Y, Width, Height, Scale, (byte[])pixels.Clone());

    /// <summary>The picture, to be drawn over <see cref="Area"/>.</summary>
    public BitmapSource ToBitmap()
    {
        var bitmap = BitmapSource.Create(
            Width, Height, 96 * Scale, 96 * Scale, PixelFormats.Pbgra32, null, pixels, Width * 4);
        bitmap.Freeze();
        return bitmap;
    }
}
