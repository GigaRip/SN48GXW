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
using SN48GX.Engine;

namespace SN48GX.App;

/// <summary>The dot-matrix display under its glass, seen in reflected light.</summary>
internal sealed class LcdView : FrameworkElement
{
    /// <summary>Two points to a pixel, so each is a whole number of device pixels.</summary>
    private const double Pitch = 2;
    /// <summary>The strip above the pixels is where the annunciators go.</summary>
    private static readonly Point Origin = new(15.5, 22.5);

    private static readonly Color InkColor = Paint.Rgb(0.135, 0.140, 0.120);
    private static readonly Brush Ink = Paint.Solid(Color.FromArgb(237, InkColor.R, InkColor.G, InkColor.B));
    private static readonly Brush Shadow = Paint.Solid(Color.FromArgb(41, InkColor.R, InkColor.G, InkColor.B));
    private static readonly Brush Glass = Paint.Vertical(
        Paint.Rgb(0.565, 0.615, 0.470), Paint.Rgb(0.610, 0.660, 0.505), Paint.Rgb(0.630, 0.675, 0.525));
    private static readonly Brush TopShade = Paint.Vertical(Paint.Black(0.42), Paint.Clear);
    private static readonly Brush SideShade = Paint.Horizontal(Paint.Black(0.22), Paint.Clear);
    /// <summary>A faint sheen across the glass.</summary>
    private static readonly Brush Sheen = Paint.Diagonal((Paint.White(1, 0.10), 0), (Paint.Clear, 0.6));

    private static readonly (Annunciators Annunciator, Geometry Shape)[] Symbols =
    [
        (Annunciators.LeftShift, AnnunciatorArt.Shift(mirrored: false)),
        (Annunciators.RightShift, AnnunciatorArt.Shift(mirrored: true)),
        (Annunciators.Alpha, LegendArt.Legend("α", 8).Path),
        (Annunciators.Alert, AnnunciatorArt.Alert),
        (Annunciators.Busy, AnnunciatorArt.Hourglass),
        (Annunciators.Transmitting, AnnunciatorArt.Transmitting),
    ];

    private Bitmap screen = new();
    private Annunciators annunciators;
    private double scale = 1;

    /// <summary>Pixels of the screen to a point, so that the display's pixels can be lined up with them.</summary>
    public double Scale
    {
        get => scale;
        set
        {
            if (scale == value) return;
            scale = value;
            InvalidateVisual();
        }
    }

    /// <summary>What the display shows.</summary>
    public Bitmap Screen
    {
        get => screen;
        set
        {
            screen = value;
            InvalidateVisual();
        }
    }

    public Annunciators Annunciators
    {
        get => annunciators;
        set
        {
            if (annunciators == value) return;
            annunciators = value;
            InvalidateVisual();
        }
    }

    protected override Size MeasureOverride(Size availableSize) => Metrics.Glass.Size;

    protected override void OnRender(DrawingContext context)
    {
        var size = Metrics.Glass.Size;
        context.PushClip(Paint.Rounded(new Rect(size), 4));
        context.DrawRectangle(Glass, null, new Rect(size));

        // Where the glass's half points would leave every pixel of the display straddling two of
        // the screen's, they are moved to the nearest whole one.
        var glass = Metrics.Glass.TopLeft;
        var origin = new Point(
            Math.Round((glass.X + Origin.X) * scale) / scale - glass.X,
            Math.Round((glass.Y + Origin.Y) * scale) / scale - glass.Y);
        var dots = new StreamGeometry { FillRule = FillRule.Nonzero };
        using (var sink = dots.Open())
        {
            for (var y = 0; y < Bitmap.Height; y++)
            {
                for (var x = 0; x < Bitmap.Width; x++)
                {
                    if (!screen[x, y]) continue;
                    // A hairline is left between neighbours, as the electrodes leave it.
                    double left = origin.X + x * Pitch, top = origin.Y + y * Pitch;
                    sink.BeginFigure(new Point(left, top), true, true);
                    sink.LineTo(new Point(left + Pitch - 0.2, top), false, false);
                    sink.LineTo(new Point(left + Pitch - 0.2, top + Pitch - 0.2), false, false);
                    sink.LineTo(new Point(left, top + Pitch - 0.2), false, false);
                }
            }
        }
        dots.Freeze();
        // The ink floats above the reflector and casts a faint shadow on it.
        context.PushTransform(new TranslateTransform(0.8, 0.9));
        context.DrawGeometry(Shadow, null, dots);
        context.Pop();
        context.DrawGeometry(Ink, null, dots);

        for (var index = 0; index < Symbols.Length; index++)
        {
            if (!annunciators.HasFlag(Symbols[index].Annunciator)) continue;
            var bounds = Symbols[index].Shape.Bounds;
            var centre = new Point(Origin.X + 12 + index * 45, 13.5);
            context.PushTransform(new TranslateTransform(
                centre.X - (bounds.Left + bounds.Right) / 2, centre.Y - (bounds.Top + bounds.Bottom) / 2));
            context.DrawGeometry(Ink, null, Symbols[index].Shape);
            context.Pop();
        }

        context.DrawRectangle(TopShade, null, new Rect(0, 0, size.Width, 8));
        context.DrawRectangle(SideShade, null, new Rect(0, 0, 5, size.Height));
        context.DrawRectangle(Sheen, null, new Rect(size));
        context.Pop();
    }
}

/// <summary>
/// The indicators above the pixels. Their shapes and places are from memory of the real
/// machine rather than measured, as the reference photographs show none of them lit.
/// </summary>
internal static class AnnunciatorArt
{
    public static Geometry Shift(bool mirrored)
    {
        var arrow = LegendArt.ShiftArrow(new Rect(0, 0, 13, 9), 1.6);
        return mirrored ? Glyph.Moved(arrow, new ScaleTransform(-1, 1)) : arrow;
    }

    public static readonly Geometry Alert = MakeAlert();

    private static Geometry MakeAlert()
    {
        var waves = LegendArt.Outline(1.1, path =>
        {
            foreach (var radius in new[] { 3.6, 6.2 })
            {
                foreach (var middle in new[] { 0.0, 180.0 })
                {
                    Point At(double degrees) => new(
                        radius * Math.Cos(degrees * Math.PI / 180), radius * Math.Sin(degrees * Math.PI / 180));
                    path.BeginFigure(At(middle - 40), false, false);
                    path.ArcTo(At(middle + 40), new Size(radius, radius), 0, false, SweepDirection.Clockwise, true, false);
                }
            }
        });
        return Glyph.Joined(new EllipseGeometry(new Point(0, 0), 1.4, 1.4), waves);
    }

    public static readonly Geometry Hourglass = Glyph.Joined(
        new RectangleGeometry(new Rect(0, 0, 8, 1.2)),
        new RectangleGeometry(new Rect(0, 9.8, 8, 1.2)),
        Paint.Lines(true, new Point(1, 1.2), new Point(7, 1.2), new Point(4, 5.7)),
        Paint.Lines(true, new Point(1, 9.8), new Point(7, 9.8), new Point(4, 5.3)));

    public static readonly Geometry Transmitting = MakeTransmitting();

    private static Geometry MakeTransmitting()
    {
        var arrow = LegendArt.Legend("⟶", 5.2);
        // The second arrow points the other way, below the first.
        return Glyph.Joined(arrow.Offset(0, -5), Glyph.Moved(arrow.Path, new MatrixTransform(-1, 0, 0, 1, 13, 1)));
    }
}
