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

namespace SN48GX.App;

internal static class Palette
{
    public static readonly Color Panel = Paint.Rgb(0.225, 0.230, 0.222);
    /// <summary>The greener grey around the display, behind the menu keys and behind the digits.</summary>
    public static readonly Color PanelLight = Paint.Rgb(0.315, 0.345, 0.335);
    public static readonly Color Recess = Paint.Rgb(0.165, 0.175, 0.165);

    public static readonly Color Purple = Paint.Rgb(0.635, 0.555, 0.890);
    public static readonly Color Teal = Paint.Rgb(0.270, 0.800, 0.800);
    public static readonly Color Cream = Paint.Rgb(0.930, 0.915, 0.870);
    /// <summary>The alpha letters and CANCEL, printed in a pinker white than the key legends.</summary>
    public static readonly Color Letter = Paint.Rgb(0.860, 0.790, 0.760);
}

internal static class Paint
{
    public static Color Rgb(double red, double green, double blue, double alpha = 1) =>
        Color.FromArgb(Channel(alpha), Channel(red), Channel(green), Channel(blue));

    public static Color White(double white, double alpha = 1) => Rgb(white, white, white, alpha);

    public static Color Black(double alpha) => Rgb(0, 0, 0, alpha);

    public static readonly Color Clear = Color.FromArgb(0, 0, 0, 0);

    private static byte Channel(double value) => (byte)Math.Round(Math.Clamp(value, 0, 1) * 255);

    /// <summary>
    /// The colour a fraction of the way towards another, as the eye judges the distance. The
    /// Mac mixes colours this way, in the Oklab colour space.
    /// </summary>
    public static Color Mix(Color from, Color to, double fraction)
    {
        var (l1, a1, b1) = ToOklab(from);
        var (l2, a2, b2) = ToOklab(to);
        return FromOklab(l1 + (l2 - l1) * fraction, a1 + (a2 - a1) * fraction, b1 + (b2 - b1) * fraction);
    }

    private static double Linear(byte channel)
    {
        var value = channel / 255.0;
        return value <= 0.04045 ? value / 12.92 : Math.Pow((value + 0.055) / 1.055, 2.4);
    }

    private static double Encoded(double value) =>
        value <= 0.0031308 ? value * 12.92 : 1.055 * Math.Pow(value, 1 / 2.4) - 0.055;

    private static (double L, double A, double B) ToOklab(Color color)
    {
        double r = Linear(color.R), g = Linear(color.G), b = Linear(color.B);
        var l = Math.Cbrt(0.4122214708 * r + 0.5363325363 * g + 0.0514459929 * b);
        var m = Math.Cbrt(0.2119034982 * r + 0.6806995451 * g + 0.1073969566 * b);
        var s = Math.Cbrt(0.0883024619 * r + 0.2817188376 * g + 0.6299787005 * b);
        return (
            0.2104542553 * l + 0.7936177850 * m - 0.0040720468 * s,
            1.9779984951 * l - 2.4285922050 * m + 0.4505937099 * s,
            0.0259040371 * l + 0.7827717662 * m - 0.8086757660 * s);
    }

    private static Color FromOklab(double lightness, double a, double b)
    {
        var l = Math.Pow(lightness + 0.3963377774 * a + 0.2158037573 * b, 3);
        var m = Math.Pow(lightness - 0.1055613458 * a - 0.0638541728 * b, 3);
        var s = Math.Pow(lightness - 0.0894841775 * a - 1.2914855480 * b, 3);
        return Rgb(
            Encoded(4.0767416621 * l - 3.3077115913 * m + 0.2309699292 * s),
            Encoded(-1.2684380046 * l + 2.6097574011 * m - 0.3413193965 * s),
            Encoded(-0.0041960863 * l - 0.7034186147 * m + 1.7076147010 * s));
    }

    public static Brush Solid(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    public static Brush Vertical(params Color[] colors) => Gradient(new Point(0, 0), new Point(0, 1), Even(colors));

    public static Brush Horizontal(params Color[] colors) => Gradient(new Point(0, 0), new Point(1, 0), Even(colors));

    public static Brush Vertical(params (Color Color, double Offset)[] stops) =>
        Gradient(new Point(0, 0), new Point(0, 1), stops);

    public static Brush Horizontal(params (Color Color, double Offset)[] stops) =>
        Gradient(new Point(0, 0), new Point(1, 0), stops);

    public static Brush Diagonal(params (Color Color, double Offset)[] stops) =>
        Gradient(new Point(0, 0), new Point(1, 1), stops);

    private static (Color, double)[] Even(Color[] colors) =>
        colors.Select((color, index) => (color, colors.Length == 1 ? 0 : (double)index / (colors.Length - 1))).ToArray();

    private static Brush Gradient(Point start, Point end, (Color Color, double Offset)[] stops)
    {
        var brush = new LinearGradientBrush { StartPoint = start, EndPoint = end };
        foreach (var (color, offset) in stops) brush.GradientStops.Add(new GradientStop(color, offset));
        brush.Freeze();
        return brush;
    }

    /// <summary>A pen with square ends and mitred corners, or with round ones.</summary>
    public static Pen Stroke(Brush brush, double width, bool round = false)
    {
        var pen = new Pen(brush, width);
        if (round)
        {
            pen.StartLineCap = PenLineCap.Round;
            pen.EndLineCap = PenLineCap.Round;
            pen.LineJoin = PenLineJoin.Round;
        }
        pen.Freeze();
        return pen;
    }

    public static Geometry Rounded(Rect rect, double radius)
    {
        var geometry = new RectangleGeometry(rect, radius, radius);
        geometry.Freeze();
        return geometry;
    }

    /// <summary>A rectangle whose upper corners are rounded to one radius and its lower ones to another.</summary>
    public static Geometry Rounded(Rect rect, double top, double bottom)
    {
        var geometry = new StreamGeometry();
        using (var sink = geometry.Open())
        {
            sink.BeginFigure(new Point(rect.Left + top, rect.Top), true, true);
            sink.LineTo(new Point(rect.Right - top, rect.Top), true, false);
            sink.ArcTo(new Point(rect.Right, rect.Top + top), new Size(top, top), 0, false, SweepDirection.Clockwise, true, false);
            sink.LineTo(new Point(rect.Right, rect.Bottom - bottom), true, false);
            sink.ArcTo(new Point(rect.Right - bottom, rect.Bottom), new Size(bottom, bottom), 0, false, SweepDirection.Clockwise, true, false);
            sink.LineTo(new Point(rect.Left + bottom, rect.Bottom), true, false);
            sink.ArcTo(new Point(rect.Left, rect.Bottom - bottom), new Size(bottom, bottom), 0, false, SweepDirection.Clockwise, true, false);
            sink.LineTo(new Point(rect.Left, rect.Top + top), true, false);
            sink.ArcTo(new Point(rect.Left + top, rect.Top), new Size(top, top), 0, false, SweepDirection.Clockwise, true, false);
        }
        geometry.Freeze();
        return geometry;
    }

    /// <summary>An open or closed run of straight lines.</summary>
    public static Geometry Lines(bool closed, params Point[] points)
    {
        var geometry = new StreamGeometry();
        using (var sink = geometry.Open())
        {
            sink.BeginFigure(points[0], true, closed);
            sink.PolyLineTo(points.Skip(1).ToArray(), true, false);
        }
        geometry.Freeze();
        return geometry;
    }
}
