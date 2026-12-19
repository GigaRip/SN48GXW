// -----------------------------------------------------------------------------
// Copyright © 2026 GigaRip LLC.
//
// Licensed under the MIT License or the Apache License, Version 2.0, at your
// option. See LICENSE-MIT and LICENSE-APACHE in the repository root.
//
// SPDX-License-Identifier: MIT OR Apache-2.0
// -----------------------------------------------------------------------------

using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SN48GX.Engine;

namespace SN48GX.App;

/// <summary>A key in its opening, drawn once as it stands and once as it looks held down.</summary>
internal sealed class KeyCap
{
    public readonly KeySpec Spec;
    /// <summary>The opening in the panel, in points.</summary>
    public readonly Rect Frame;
    /// <summary>Where the pictures go, which is a little more than the opening.</summary>
    public readonly Rect Area;
    public readonly BitmapSource Up;
    public readonly BitmapSource Down;

    public KeyCap(KeySpec spec, double scale)
    {
        Spec = spec;
        Frame = KeyLayout.Frame(spec.Key);
        var around = new Rect(Frame.X - 1, Frame.Y - 1, Frame.Width + 2, Frame.Height + 3);

        var cap = Cap(scale);
        var up = Well(around, scale);
        Area = up.Area;
        var down = up.Copy();
        up.Under(cap);
        Up = up.ToBitmap();

        // Held down, the cap sinks a little and darkens.
        var picture = cap.Brightened(-0.05).ToBitmap();
        var sunk = Layer.Draw(around, scale, context =>
        {
            var centre = new Point(Frame.Left + Frame.Width / 2, Frame.Top + Frame.Height / 2);
            context.PushTransform(new TranslateTransform(0, 1));
            context.PushTransform(new ScaleTransform(0.975, 0.975, centre.X, centre.Y));
            context.DrawImage(picture, cap.Area);
            context.Pop();
            context.Pop();
        });
        Down = down.Under(sunk).ToBitmap();
    }

    /// <summary>The opening in the panel: black, with its lower lip catching the light.</summary>
    private Layer Well(Rect around, double scale) => Layer.Draw(around, scale, context =>
    {
        var lip = Paint.Stroke(Paint.Vertical(Paint.Black(0.75), Paint.Black(0.35), Paint.White(1, 0.20)), 0.75);
        context.DrawRoundedRectangle(Paint.Solid(Paint.White(0.02)), lip, Frame, 8, 8);
    });

    /// <summary>The moulded cap: satin black, its top face tilted towards the user above a darker front.</summary>
    private Layer Cap(double scale)
    {
        var cap = new Rect(Frame.X + 1.5, Frame.Y + 1.5, Frame.Width - 3, Frame.Height - 3);
        var shape = Paint.Rounded(cap, 6.5);
        // The front of the cap shows below its top face.
        var face = new Rect(cap.X + 2.5, cap.Y + 1, cap.Width - 5, cap.Height - 6.5);

        var layer = Layer.Draw(cap, scale, context => context.DrawGeometry(
            Paint.Vertical((Paint.White(0.20), 0), (Paint.White(0.11), 0.55), (Paint.White(0.045), 1)), null, shape));
        var top = Paint.Vertical(
            (Paint.Rgb(0.36, 0.36, 0.375), 0),
            (Paint.Rgb(0.235, 0.235, 0.245), 0.16),
            (Paint.Rgb(0.165, 0.165, 0.172), 0.6),
            (Paint.Rgb(0.125, 0.125, 0.13), 1));
        layer.Under(Layer.Draw(cap, scale, context => context.DrawRoundedRectangle(top, null, face, 5.5, 5.5)).Blurred(0.9));
        // A line of light along the shoulder nearest the display.
        var shine = Paint.Horizontal(
            (Paint.Clear, 0), (Paint.White(1, 0.34), 0.25), (Paint.White(1, 0.34), 0.75), (Paint.Clear, 1));
        layer.Under(
            Layer.Draw(cap, scale, context => context.DrawRoundedRectangle(
                shine, null, new Rect(cap.X + 6.5, cap.Y + 1.3, cap.Width - 13, 1), 0.5, 0.5)).Blurred(0.6));
        layer.Under(Layer.Draw(cap, scale, context => DrawLegend(context, face)));
        return layer.ClippedTo(shape);
    }

    private void DrawLegend(DrawingContext context, Rect face)
    {
        var middle = new Point(face.Left + face.Width / 2, face.Top + face.Height / 2 + 0.5);
        if (KeyLayout.Row(Spec.Key) == 0)
        {
            DrawInlay(context, Palette.Cream, new Size(28.5, 14.5), middle);
        }
        else if (Spec.Key is Key.ShiftLeft or Key.ShiftRight)
        {
            var mirrored = Spec.Key == Key.ShiftRight;
            var inlay = new Rect(middle.X - 14, middle.Y - 10, 28, 20);
            DrawInlay(context, mirrored ? Palette.Teal : Palette.Purple, inlay.Size, middle);
            context.PushClip(Paint.Rounded(inlay, 4));
            if (mirrored) context.PushTransform(new ScaleTransform(-1, 1, middle.X, middle.Y));
            context.DrawGeometry(Paint.Solid(Paint.White(0.09)), null, LegendArt.ShiftArrow(inlay, 2.9));
            if (mirrored) context.Pop();
            context.Pop();
        }
        else
        {
            context.DrawGeometry(Paint.Solid(Palette.Cream), null, Legend.Centred(middle));
        }
    }

    /// <summary>A coloured panel set into the cap.</summary>
    private static void DrawInlay(DrawingContext context, Color color, Size size, Point middle)
    {
        var fill = Paint.Vertical(Paint.Mix(color, Colors.White, 0.14), color, Paint.Mix(color, Colors.Black, 0.10));
        context.DrawRoundedRectangle(
            fill, null, new Rect(middle.X - size.Width / 2, middle.Y - size.Height / 2, size.Width, size.Height), 4, 4);
    }

    private Glyph Legend => Spec.Key switch
    {
        Key.D0 or Key.D1 or Key.D2 or Key.D3 or Key.D4 or Key.D5 or Key.D6 or Key.D7 or Key.D8 or Key.D9 =>
            LegendArt.Legend(Spec.Label, 13.5, 0.92),
        Key.Enter => LegendArt.Legend(Spec.Label, 11.5, 0.96, 0.8),
        Key.On => LegendArt.Legend(Spec.Label, 10.5, 0.74, 1.8),
        Key.Alpha => LegendArt.Legend(Spec.Label, 10),
        _ => LegendArt.Legend(Spec.Label, 10.5, 0.74, 0.5),
    };
}
