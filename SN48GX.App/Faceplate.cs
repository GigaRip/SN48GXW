// -----------------------------------------------------------------------------
// Copyright © 2026 GigaRip LLC.
//
// Licensed under the MIT License or the Apache License, Version 2.0, at your
// option. See LICENSE-MIT and LICENSE-APACHE in the repository root.
//
// SPDX-License-Identifier: MIT OR Apache-2.0
// -----------------------------------------------------------------------------

using System;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SN48GX.Engine;

namespace SN48GX.App;

/// <summary>Everything behind the keys: the case, the panel and what is printed on it.</summary>
internal static class Faceplate
{
    private static readonly Rect Body = new(new Point(0, 0), Metrics.BodySize);

    public static readonly Geometry BodyShape = Paint.Rounded(Body, 12, 31);
    private static readonly Geometry PanelShape = Paint.Rounded(Metrics.Panel, 7, 21);

    private static Rect Inset(Rect rect, double by) => new(rect.X + by, rect.Y + by, rect.Width - 2 * by, rect.Height - 2 * by);

    /// <summary>
    /// The case, the panel, the dish around the display and the printing, as one picture for
    /// a screen with <paramref name="scale"/> pixels to the point. The nameplate is left
    /// off, as what it says changes.
    /// </summary>
    public static BitmapSource Picture(double scale)
    {
        var face = CaseRim(scale);
        // The panel sits in a groove in the case.
        face.Under(
            Layer.Draw(Body, scale, context => context.DrawGeometry(null, Paint.Stroke(Brushes.Black, 3), PanelShape))
                .Blurred(1));
        face.Under(Panel(scale));
        DisplayRecess(face, scale);
        face.Under(Layer.Draw(Body, scale, Printing));
        return face.ToBitmap();
    }

    // ---- Case ----

    /// <summary>The textured rim rolls away from the panel, brightest along its crest.</summary>
    private static Layer CaseRim(double scale)
    {
        var rim = Layer.Draw(Body, scale, context => context.DrawGeometry(Paint.Solid(Paint.White(0.085)), null, BodyShape));
        var crest = Paint.Stroke(Paint.Vertical(Paint.White(0.27), Paint.White(0.19), Paint.White(0.23)), 6);
        rim.Under(
            Layer.Draw(Body, scale, context => context.DrawGeometry(null, crest, Paint.Rounded(Inset(Body, 6.5), 5.5, 24.5)))
                .Blurred(3));
        rim.Textured(0.8, new Point(0, 0));
        rim.Under(Layer.Draw(Body, scale, context =>
        {
            // The infrared port is marked on the top edge.
            context.DrawGeometry(
                Paint.Solid(Paint.White(0.48)), null,
                Paint.Lines(true, new Point(131.5, 8.5), new Point(135.5, 3), new Point(139.5, 8.5)));
        }));
        rim.ClippedTo(BodyShape);
        var edge = Paint.Stroke(Paint.Vertical(Paint.White(0.34), Paint.White(0.12), Paint.White(0.03)), 0.75);
        rim.Under(Layer.Draw(Body, scale, context =>
            context.DrawGeometry(null, edge, Paint.Rounded(Inset(Body, 0.375), 11.625, 30.625))));
        return rim;
    }

    // ---- Panel ----

    private static Layer Panel(double scale)
    {
        var panel = Metrics.Panel;
        var crease = Metrics.CreaseY;
        var step = Metrics.StepY;
        var light = Palette.PanelLight;
        var layer = Layer.Draw(panel, scale, context =>
        {
            context.PushClip(PanelShape);
            context.DrawRectangle(
                Paint.Vertical(
                    Paint.Mix(Palette.Panel, Colors.White, 0.035), Palette.Panel, Paint.Mix(Palette.Panel, Colors.Black, 0.06)),
                null, panel);
            // The area around the display slopes up to the crease and brightens on the way.
            context.DrawRectangle(
                Paint.Vertical(
                    (Paint.Mix(light, Colors.Black, 0.20), 0),
                    (Paint.Mix(light, Colors.Black, 0.08), 0.2),
                    (light, 0.88),
                    (Paint.Mix(light, Colors.White, 0.12), 0.985),
                    (light, 1)),
                null, new Rect(panel.Left, panel.Top, panel.Width, crease - panel.Top));
            context.DrawRectangle(
                Paint.Vertical(Paint.Mix(light, Colors.Black, 0.10), Paint.Mix(light, Colors.White, 0.02)),
                null, new Rect(panel.Left, crease, panel.Width, step - crease));
            Fold(context, crease - 1, 0.50, 0.10);
            Fold(context, step - 1, 0.28, 0.03);
            context.Pop();
        });
        // The panel is a fine matte, with only a trace of the case's texture.
        layer.Textured(0.07, panel.TopLeft);
        var edge = Paint.Stroke(
            Paint.Vertical(Paint.White(1, 0.16), Paint.White(1, 0.05), Paint.White(1, 0.12)), 0.5);
        layer.Under(Layer.Draw(panel, scale, context =>
            context.DrawGeometry(null, edge, Paint.Rounded(Inset(panel, 0.25), 6.75, 20.75))));
        return layer;
    }

    /// <summary>A bend across the whole width: a soft shadow above a thin line of light.</summary>
    private static void Fold(DrawingContext context, double y, double dark, double light)
    {
        var panel = Metrics.Panel;
        context.DrawRectangle(
            Paint.Vertical(Paint.Clear, Paint.Black(dark)), null, new Rect(panel.Left, y, panel.Width, 1.5));
        context.DrawRectangle(
            Paint.Vertical(Paint.Black(dark), Paint.Clear), null, new Rect(panel.Left, y + 1.5, panel.Width, 1.5));
        context.DrawRectangle(Paint.Solid(Paint.White(1, light)), null, new Rect(panel.Left, y + 3, panel.Width, 0.75));
    }

    /// <summary>The dished surround that slopes down to the glass.</summary>
    private static void DisplayRecess(Layer face, double scale)
    {
        var rect = Metrics.Recess;
        var shape = Paint.Rounded(rect, 10);
        var around = Inset(rect, -8);
        // The lip at the foot of the dish turns up towards the light.
        face.Under(
            Layer.Draw(around, scale, context =>
            {
                context.PushTransform(new TranslateTransform(0, 1.2));
                context.DrawGeometry(Paint.Solid(Paint.White(1, 0.20)), null, shape);
                context.Pop();
            }).Blurred(1.2));
        var dish = Paint.Vertical(
            (Paint.Mix(Palette.Recess, Colors.Black, 0.30), 0),
            (Palette.Recess, 0.08),
            (Palette.Recess, 0.9),
            (Paint.Mix(Palette.Recess, Colors.White, 0.07), 1));
        face.Under(Layer.Draw(around, scale, context => context.DrawGeometry(dish, null, shape)).Blurred(1));
        face.Under(
            Layer.Draw(around, scale, context =>
            {
                context.PushClip(shape);
                context.DrawRectangle(
                    Paint.Horizontal(Paint.Black(0.25), Paint.Clear), null, new Rect(rect.Left, rect.Top, 9, rect.Height));
                context.DrawRectangle(
                    Paint.Horizontal(Paint.Clear, Paint.White(1, 0.05)), null,
                    new Rect(rect.Right - 9, rect.Top, 9, rect.Height));
                context.Pop();
            }).Blurred(1));
        // The glass is set below the recess, so that its upper edge lies in shadow.
        var glass = Paint.Rounded(Metrics.Glass, 4);
        face.Under(
            Layer.Draw(Inset(Metrics.Glass, -6), scale, context =>
            {
                context.PushTransform(new TranslateTransform(0, -0.5));
                context.DrawGeometry(null, Paint.Stroke(Brushes.Black, 2.5), glass);
                context.Pop();
            }).Blurred(0.6));
    }

    // ---- Printing ----

    private static void Printing(DrawingContext context)
    {
        var tile = Paint.Solid(Paint.Mix(Palette.PanelLight, Colors.Black, 0.04));
        var purple = Paint.Solid(Palette.Purple);
        var teal = Paint.Solid(Palette.Teal);
        var letter = Paint.Solid(Palette.Letter);
        foreach (var spec in KeyLayout.Keys)
        {
            var frame = KeyLayout.Frame(spec.Key);
            if (KeyLayout.Tile(spec.Key) is { } behind) context.DrawRectangle(tile, null, behind);

            var left = spec.Left is { } purpleLegend ? LegendArt.Legend(purpleLegend, 7.9) : default;
            var right = spec.Right is { } tealLegend ? LegendArt.Legend(tealLegend, 7.9) : default;
            var gap = spec.Left == null || spec.Right == null ? 0 : spec.Gap;
            var start = frame.Left + frame.Width / 2 + spec.Shift - (left.Width + gap + right.Width) / 2;
            var baseline = frame.Top - Metrics.LegendLift;
            context.DrawGeometry(purple, null, left.Offset(start, baseline));
            context.DrawGeometry(teal, null, right.Offset(start + left.Width + gap, baseline));

            if (spec.Alpha is { } alpha)
            {
                context.DrawGeometry(letter, null, LegendArt.Legend(alpha, 8).Offset(frame.Right + 2, frame.Bottom + 2));
            }
            if (spec.Key == Key.On)
            {
                context.DrawGeometry(
                    letter, null,
                    LegendArt.Legend("CANCEL", 7.9).Placed(frame.Left + frame.Width / 2 - 2, frame.Bottom + 12.5));
            }
        }
    }

    // ---- Nameplate ----

    /// <summary>The maker's badge, the model number and the G series emblem across the top.</summary>
    /// <param name="memory">The memory size printed under the emblem.</param>
    /// <param name="isAIAllowed">Whether the model number reads 48GX+AI, as it does while an AI is allowed to use it.</param>
    public static void DrawNameplate(DrawingContext context, string memory, bool isAIAllowed)
    {
        var white = Paint.Solid(Paint.Mix(Palette.Cream, Colors.White, 0.35));

        // The badge: a dark roundel knocked out of a white tablet.
        var badge = new Rect(33.5, 23.5, 29.5, 19);
        var middle = new Point(badge.Left + badge.Width / 2, badge.Top + badge.Height / 2);
        context.DrawRoundedRectangle(white, null, badge, 3, 3);
        context.DrawEllipse(Paint.Solid(Palette.Panel), null, middle, 8.25, 8.25);
        var monogram = LegendArt.Lettering("sn", LegendFont.SansItalic, 9.6, 0.95);
        context.DrawGeometry(white, null, monogram.Centred(new Point(middle.X - 0.3, middle.Y)));

        DrawName(context, white);

        var model = LegendArt.Lettering(isAIAllowed ? "48GX+AI" : "48GX", LegendFont.SansItalic, 13.2, 0.72, 0.7, 0.8);
        context.DrawGeometry(white, null, model.Offset(131.5, 42));

        DrawEmblem(context);
        var size = LegendArt.Lettering(memory, LegendFont.SansItalic, 7, 0.86, 0.6, 0.2);
        context.DrawGeometry(Paint.Solid(Paint.Mix(Palette.Letter, Colors.Black, 0.18)), null, size.Placed(309.5, 62));
    }

    /// <summary>SOFTWARE over N/E/R/D, both set to the same width.</summary>
    private static void DrawName(DrawingContext context, Brush shading)
    {
        const LegendFont font = LegendFont.SansMedium;
        const double left = 66, width = 57, cap = 6.9;

        var natural = LegendArt.Lettering("SOFTWARE", font, cap, 1.05);
        var software = LegendArt.Lettering("SOFTWARE", font, cap, 1.05, (width - natural.Width) / 7, 0.35);
        context.DrawGeometry(shading, null, software.Offset(left, 31.6));

        // The gaps between the letters are equal, with a slash in the middle of each.
        const double baseline = 42;
        var letters = new[] { "N", "E", "R", "D" }
            .Select(letter => LegendArt.Lettering(letter, font, cap, 1.05, weight: 0.35).Path).ToArray();
        var gap = (width - letters.Sum(letter => letter.Bounds.Width)) / 3;
        var x = left;
        var pen = Paint.Stroke(shading, 0.95);
        for (var index = 0; index < letters.Length; index++)
        {
            var bounds = letters[index].Bounds;
            context.DrawGeometry(shading, null, Glyph.Moved(letters[index], new TranslateTransform(x - bounds.Left, baseline)));
            x += bounds.Width;
            if (index < 3)
            {
                context.DrawLine(pen, new Point(x + gap / 2 - 1.7, baseline), new Point(x + gap / 2 + 1.7, baseline - cap));
            }
            x += gap;
        }
    }

    /// <summary>A curve plotted on a tinted tile, with two teal sheets behind it.</summary>
    private static void DrawEmblem(DrawingContext context)
    {
        var sheets = Paint.Solid(Paint.Mix(Palette.Teal, Colors.Black, 0.12));
        context.DrawRectangle(sheets, null, new Rect(297.5, 22.5, 33, 2.6));
        context.DrawRectangle(sheets, null, new Rect(297.5, 26.3, 33, 2.6));
        context.DrawRectangle(sheets, null, new Rect(323.5, 28.9, 7, 12.6));

        var tile = new Rect(290, 31, 32, 18);
        context.DrawRectangle(Paint.Solid(Paint.Rgb(0.66, 0.57, 0.55)), null, tile);

        var cream = Paint.Solid(Palette.Cream);
        var axis = Paint.Stroke(cream, 1);
        var middle = tile.Top + tile.Height / 2;
        context.DrawLine(axis, new Point(tile.Left, middle + 1), new Point(tile.Right, middle + 1));
        context.DrawLine(axis, new Point(301.5, tile.Top), new Point(301.5, tile.Bottom));
        var curve = new StreamGeometry();
        using (var sink = curve.Open())
        {
            sink.BeginFigure(new Point(287.5, 44.5), false, false);
            sink.BezierTo(new Point(289, 34), new Point(296.5, 34.5), new Point(300.5, 41), true, false);
            sink.BezierTo(new Point(306, 50), new Point(316, 49.5), new Point(321.5, 36), true, false);
        }
        curve.Freeze();
        context.DrawGeometry(null, Paint.Stroke(cream, 1.3, round: true), curve);
    }
}
