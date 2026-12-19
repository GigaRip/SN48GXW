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
using System.Linq;
using System.Windows;
using System.Windows.Media;

namespace SN48GX.App;

/// <summary>Outlines standing on a baseline at y = 0 and starting at x = 0.</summary>
internal readonly struct Glyph
{
    private static readonly Geometry Nothing = Geometry.Empty;

    private readonly Geometry? path;
    public Geometry Path => path ?? Nothing;
    public double Width { get; }

    public Glyph(Geometry path, double width = 0)
    {
        this.path = path;
        Width = width;
    }

    /// <summary>These outlines followed by others, further along the baseline and perhaps raised above it.</summary>
    public Glyph Adding(Glyph other, double gap = 0, double raise = 0) =>
        new(Joined(Path, other.Offset(Width + gap, -raise)), Width + gap + other.Width);

    /// <summary>These outlines with others drawn in the same place.</summary>
    public Glyph With(Geometry other) => new(Joined(Path, other), Width);

    public Glyph WithWidth(double width) => new(Path, width);

    public Geometry Offset(double dx, double dy) => Moved(Path, new TranslateTransform(dx, dy));

    /// <summary>The outlines moved so they are centred on <paramref name="centre"/> and stand on <paramref name="baseline"/>.</summary>
    public Geometry Placed(double centre, double baseline) => Offset(centre - Width / 2, baseline);

    /// <summary>The outlines moved so that what is drawn is centred on a point.</summary>
    public Geometry Centred(Point point)
    {
        var bounds = Path.Bounds;
        return Offset(point.X - (bounds.Left + bounds.Right) / 2, point.Y - (bounds.Top + bounds.Bottom) / 2);
    }

    public static Geometry Moved(Geometry geometry, Transform transform)
    {
        var group = new GeometryGroup { FillRule = FillRule.Nonzero, Transform = transform };
        group.Children.Add(geometry);
        group.Freeze();
        return group;
    }

    public static Geometry Joined(params Geometry[] geometries)
    {
        var group = new GeometryGroup { FillRule = FillRule.Nonzero };
        foreach (var geometry in geometries)
        {
            if (!geometry.IsEmpty()) group.Children.Add(geometry);
        }
        group.Freeze();
        return group;
    }
}

/// <summary>The fonts the lettering is drawn in, standing in for the Mac's Helveticas.</summary>
internal enum LegendFont
{
    /// <summary>Arial Bold, for Helvetica Neue Bold.</summary>
    Sans,
    /// <summary>Arial Bold Italic, for Helvetica Neue Bold Italic.</summary>
    SansItalic,
    /// <summary>Arial, for Helvetica Neue Medium, which is drawn a little heavier to make up.</summary>
    SansMedium,
    /// <summary>Times New Roman Bold Italic, as on the Mac.</summary>
    Italic,
    /// <summary>Times New Roman Bold, as on the Mac.</summary>
    Serif,
}

/// <summary>
/// Draws the legends as outlines rather than text: the original's lettering is a narrower
/// Helvetica than the system has, and many of its symbols are in no font.
/// </summary>
internal static class LegendArt
{
    private static readonly Dictionary<LegendFont, GlyphTypeface> Faces = new()
    {
        [LegendFont.Sans] = Load(["Arial", "Segoe UI", "Tahoma"], FontStyles.Normal, FontWeights.Bold),
        [LegendFont.SansItalic] = Load(["Arial", "Segoe UI", "Tahoma"], FontStyles.Italic, FontWeights.Bold),
        [LegendFont.SansMedium] = Load(["Arial", "Segoe UI", "Tahoma"], FontStyles.Normal, FontWeights.Normal),
        [LegendFont.Italic] = Load(["Times New Roman", "Georgia", "Cambria"], FontStyles.Italic, FontWeights.Bold),
        [LegendFont.Serif] = Load(["Times New Roman", "Georgia", "Cambria"], FontStyles.Normal, FontWeights.Bold),
    };

    /// <summary>Where a symbol comes from when the legend's own font doesn't have it.</summary>
    private static readonly GlyphTypeface[] Fallbacks =
    [
        Load(["Cambria Math", "Segoe UI Symbol", "Segoe UI"], FontStyles.Normal, FontWeights.Normal),
        Load(["Segoe UI Symbol", "Segoe UI"], FontStyles.Normal, FontWeights.Normal),
    ];

    private static GlyphTypeface Load(string[] families, FontStyle style, FontWeight weight)
    {
        foreach (var family in families)
        {
            var typeface = new Typeface(new FontFamily(family), style, weight, FontStretches.Normal);
            if (typeface.TryGetGlyphTypeface(out var glyphs)) return glyphs;
        }
        throw new InvalidOperationException("No usable font is installed.");
    }

    private static readonly Dictionary<(string, double, double, double), Glyph> Made = [];

    /// <summary>A legend whose capitals are <paramref name="cap"/> tall.</summary>
    public static Glyph Legend(string legend, double cap, double squeeze = 0.76, double tracking = 0.35)
    {
        var key = (legend, cap, squeeze, tracking);
        lock (Made)
        {
            if (!Made.TryGetValue(key, out var glyph))
            {
                glyph = Make(legend, cap, squeeze, tracking);
                // Frozen, so that it can be drawn from whichever thread asks next.
                if (glyph.Path.CanFreeze) glyph.Path.Freeze();
                Made[key] = glyph;
            }
            return glyph;
        }
    }

    private static Glyph Make(string legend, double cap, double squeeze, double tracking)
    {
        Glyph Sans(string text, double scale = 1) =>
            Lettering(text, LegendFont.Sans, cap * scale, squeeze, tracking, cap * 0.035);
        // A variable whose lowercase letters stand `scale` capitals tall.
        Glyph Variable(string text, double scale = 1) =>
            Lettering(text, LegendFont.Italic, cap * scale * 1.45, 0.96, weight: cap * 0.05);
        Glyph Serif(string text, double scale = 1) => Lettering(text, LegendFont.Serif, cap * scale);
        // Two marks with room for something between them.
        static Glyph Pair(Glyph first, Glyph second, double gap) => first.Adding(second, gap);

        switch (legend)
        {
            case "√x":
                return Radical(Variable("x", 0.8), cap);
            case "ˣ√y":
            {
                var index = Variable("x", 0.62);
                var result = new Glyph(index.Offset(0, -cap * 0.72), index.Width);
                return result.Adding(Radical(Variable("y", 0.66), cap * 0.92), -cap * 0.18);
            }
            case "x²":
                return Variable("x", 0.9).Adding(Sans("2", 0.72), cap * 0.12, cap * 0.72);
            case "10ˣ":
                return Sans("10").Adding(Variable("x", 0.66), cap * 0.1, cap * 0.72);
            case "eˣ":
                return Variable("e", 0.95).Adding(Variable("x", 0.66), cap * 0.08, cap * 0.72);
            case "yˣ":
                return Variable("y", 0.76).Adding(Variable("x", 0.74), cap * 0.18, cap * 0.36);
            case "1/x":
            {
                var one = Sans("1", 0.82);
                var result = new Glyph(one.Offset(0, -cap * 0.36), one.Width);
                result = result.Adding(
                    Stroked(cap * 0.42, cap * 0.13, line =>
                    {
                        line.BeginFigure(new Point(0, cap * 0.12), false, false);
                        line.LineTo(new Point(cap * 0.42, -cap * 1.15), true, false);
                    }), cap * 0.04);
                return result.Adding(Variable("x", 0.74), -cap * 0.02);
            }
            case "∂" or "∫":
                return Lettering(legend, LegendFont.Italic, cap * 1.05, weight: cap * (legend == "∫" ? 0.11 : 0.07));
            case "Σ":
                return Serif(legend, 1.05);
            case "π":
                return Lettering(legend, LegendFont.Sans, cap * 1.22, 0.9, weight: cap * 0.03);
            case "#":
                return Lettering(legend, LegendFont.Sans, cap * 1.06, 1.1);
            case ",":
                return Lettering(legend, LegendFont.Sans, cap * 1.5);
            case "α":
                return Serif(legend, 1.4);
            case "( )" or "{ }":
            {
                var marks = legend.Split(' ').Select(mark => Sans(mark, 1.08)).ToArray();
                return Pair(marks[0], marks[1], cap * (legend == "( )" ? 1.75 : 1.1));
            }
            case "[ ]":
                return Pair(Sans("["), Sans("]"), cap * 0.85);
            case "_":
                return Bar(cap * 1.5, cap * 0.19, 0);
            case "« »":
            {
                Glyph Chevrons(bool opening) => Stroked(cap * 1.4, cap * 0.18, line =>
                {
                    foreach (var start in new[] { 0, cap * 0.75 })
                    {
                        double open = start + (opening ? cap * 0.62 : 0), point = start + (opening ? 0 : cap * 0.62);
                        line.BeginFigure(new Point(open, -cap * 0.78), false, false);
                        line.LineTo(new Point(point, -cap * 0.44), true, false);
                        line.LineTo(new Point(open, -cap * 0.10), true, false);
                    }
                });
                return Pair(Chevrons(true), Chevrons(false), cap * 0.5);
            }
            case "\" \"":
            {
                var mark = Bar(cap * 0.22, cap * 0.5, cap * 0.62);
                mark = mark.Adding(mark, cap * 0.2);
                return Pair(mark, mark, cap * 0.6);
            }
            case ": :":
            {
                var mark = Bar(cap * 0.24, cap * 0.24, cap * 0.04).With(Bar(cap * 0.24, cap * 0.24, cap * 0.66).Path);
                return Pair(mark, mark, cap * 1.05);
            }
            case "=":
                return Bar(cap, cap * 0.18, cap * 0.18).With(Bar(cap, cap * 0.18, cap * 0.56).Path);
            case "⟶":
                return Polygon(cap * 2.5, cap, (0, 0.39), (1.4, 0.39), (1.4, 0.0), (2.5, 0.48), (1.4, 0.96), (1.4, 0.57), (0, 0.57));
            case "↵":
                return Polygon(
                    cap * 2.5, cap, (0, 0.40), (1.05, 0.86), (1.05, 0.49), (2.32, 0.49), (2.32, 1.12), (2.5, 1.12),
                    (2.5, 0.31), (1.05, 0.31), (1.05, -0.06));
            case "∠":
                // A measured angle: two sides joined by an arc.
                return Stroked(cap * 1.6, cap * 0.17, line =>
                {
                    line.BeginFigure(new Point(cap * 1.18, -cap * 1.1), false, false);
                    line.LineTo(new Point(cap * 0.14, -cap * 0.08), true, false);
                    line.LineTo(new Point(cap * 1.6, -cap * 0.08), true, false);
                    line.BeginFigure(new Point(cap * 0.98, -cap * 0.98), false, false);
                    line.QuadraticBezierTo(
                        new Point(cap * 1.38, -cap * 0.62), new Point(cap * 1.38, -cap * 0.08), true, false);
                });
            case "→NUM":
                return Polygon(
                        cap * 0.92, cap, (0, 0.36), (0.38, 0.36), (0.38, 0.06), (0.92, 0.5), (0.38, 0.94), (0.38, 0.64),
                        (0, 0.64))
                    .Adding(Sans("NUM"), cap * 0.06);
            case "▲":
                return Polygon(cap * 1.3, cap, (0, 0), (0.65, 1.36), (1.3, 0));
            case "▼":
                return Polygon(cap * 1.3, cap, (0, 1.36), (1.3, 1.36), (0.65, 0));
            case "◀":
                return Polygon(cap * 1.36, cap, (0, 0.65), (1.36, 1.3), (1.36, 0));
            case "▶":
                return Polygon(cap * 1.36, cap, (0, 0), (0, 1.3), (1.36, 0.65));
            case "←":
                return Polygon(
                    cap * 1.25, cap, (0, 0.52), (0.64, 1.04), (0.64, 0.78), (1.25, 0.78), (1.25, 0.26), (0.64, 0.26),
                    (0.64, 0));
            case "'":
                return Bar(cap * 0.2, cap * 0.58, 0);
            case "÷":
            {
                var result = Bar(cap * 1.16, cap * 0.2, cap * 0.48);
                foreach (var lift in new[] { 0, cap * 0.86 })
                {
                    result = result.With(new EllipseGeometry(new Rect(cap * 0.43, -lift - cap * 0.3, cap * 0.3, cap * 0.3)));
                }
                return result;
            }
            case "×":
                return Stroked(cap, cap * 0.28, line =>
                {
                    line.BeginFigure(new Point(0, 0), false, false);
                    line.LineTo(new Point(cap * 0.84, -cap * 0.84), true, false);
                    line.BeginFigure(new Point(cap * 0.84, 0), false, false);
                    line.LineTo(new Point(0, -cap * 0.84), true, false);
                });
            case "−":
                return Bar(cap * 1.2, cap * 0.24, cap * 0.4);
            case "+":
                return Bar(cap * 1.24, cap * 0.26, cap * 0.49)
                    .With(new RectangleGeometry(new Rect(cap * 0.49, -cap * 1.24, cap * 0.26, cap * 1.24)));
            case "+/−":
            {
                var result = new Glyph(
                    Glyph.Joined(
                        new RectangleGeometry(new Rect(0, -cap * 0.82, cap * 0.62, cap * 0.17)),
                        new RectangleGeometry(new Rect(cap * 0.225, -cap * 1.045, cap * 0.17, cap * 0.62))),
                    cap * 0.62);
                result = result.Adding(
                    Stroked(cap * 0.5, cap * 0.15, line =>
                    {
                        line.BeginFigure(new Point(0, 0), false, false);
                        line.LineTo(new Point(cap * 0.5, -cap), true, false);
                    }), cap * 0.1);
                return result.Adding(Bar(cap * 0.66, cap * 0.17, cap * 0.2), cap * 0.06);
            }
            case "•":
            {
                var size = cap * 0.46;
                return new Glyph(new EllipseGeometry(new Rect(0, -size, size, size)), size);
            }
            default:
                return Sans(legend);
        }
    }

    /// <summary>
    /// Text as outlines, narrowed by <paramref name="squeeze"/>, with <paramref name="tracking"/>
    /// points between letters and strokes made <paramref name="weight"/> points thicker.
    /// </summary>
    public static Glyph Lettering(
        string text, LegendFont font, double cap, double squeeze = 1, double tracking = 0, double weight = 0)
    {
        var face = Faces[font];
        var size = cap / face.CapsHeight;
        var outlines = new GeometryGroup { FillRule = FillRule.Nonzero };
        double x = 0;
        var index = 0;
        foreach (var character in text)
        {
            // A symbol the font lacks is drawn from a substitute.
            var glyphs = face;
            if (!glyphs.CharacterToGlyphMap.TryGetValue(character, out var glyph))
            {
                foreach (var fallback in Fallbacks)
                {
                    if (!fallback.CharacterToGlyphMap.TryGetValue(character, out glyph)) continue;
                    glyphs = fallback;
                    break;
                }
            }
            var outline = glyphs.GetGlyphOutline(glyph, size, size);
            outlines.Children.Add(
                Glyph.Moved(outline, new MatrixTransform(squeeze, 0, 0, 1, x * squeeze + tracking * index, 0)));
            x += glyphs.AdvanceWidths[glyph] * size;
            index++;
        }
        outlines.Freeze();
        var width = x * squeeze + tracking * Math.Max(0, index - 1);
        if (weight <= 0) return new Glyph(outlines, width);
        var pen = new Pen(Brushes.Black, weight) { LineJoin = PenLineJoin.Round };
        var heavier = Geometry.Combine(outlines, outlines.GetWidenedPathGeometry(pen), GeometryCombineMode.Union, null);
        heavier.Freeze();
        return new Glyph(heavier, width);
    }

    /// <summary>Lines drawn with a pen <paramref name="weight"/> wide, as an outline.</summary>
    public static Glyph Stroked(double width, double weight, Action<StreamGeometryContext> draw) =>
        new(Outline(weight, draw), width);

    public static Geometry Outline(double weight, Action<StreamGeometryContext> draw, bool round = false)
    {
        var line = new StreamGeometry();
        using (var sink = line.Open()) draw(sink);
        var pen = new Pen(Brushes.Black, weight);
        if (round) pen.StartLineCap = pen.EndLineCap = PenLineCap.Round;
        var outline = line.GetWidenedPathGeometry(pen);
        outline.FillRule = FillRule.Nonzero;
        outline.Freeze();
        return outline;
    }

    private static Glyph Bar(double width, double height, double lift) =>
        new(new RectangleGeometry(new Rect(0, -lift - height, width, height)), width);

    /// <summary>A closed outline from points in capitals, measured up from the baseline.</summary>
    private static Glyph Polygon(double width, double cap, params (double X, double Y)[] points) =>
        new(Paint.Lines(true, points.Select(point => new Point(point.X * cap, -point.Y * cap)).ToArray()), width);

    /// <summary>A radical sign with its bar running over <paramref name="content"/> and ending in a short tick.</summary>
    private static Glyph Radical(Glyph content, double cap)
    {
        var top = -cap * 1.12;
        var end = cap * 0.56 + content.Width + cap * 0.22;
        var sign = Stroked(cap * 0.56, cap * 0.14, line =>
        {
            line.BeginFigure(new Point(0, -cap * 0.50), false, false);
            line.LineTo(new Point(cap * 0.22, -cap * 0.04), true, false);
            line.LineTo(new Point(cap * 0.46, top), true, false);
            line.LineTo(new Point(end, top), true, false);
            line.LineTo(new Point(end, top + cap * 0.24), true, false);
        });
        return sign.Adding(content).WithWidth(end);
    }

    /// <summary>The left shift key's arrow: up from the lower right edge, round a bend and out to the left.</summary>
    public static Geometry ShiftArrow(Rect rect, double weight)
    {
        var shaft = rect.Top + rect.Height * 0.42;
        var tip = rect.Left + rect.Width * 0.14;
        var stem = rect.Left + rect.Width * 0.82;
        var head = rect.Height * 0.27;
        return Outline(weight, path =>
        {
            path.BeginFigure(new Point(stem, rect.Bottom + 1), false, false);
            path.LineTo(new Point(stem, shaft + 3.5), true, false);
            path.QuadraticBezierTo(new Point(stem, shaft), new Point(stem - 3.5, shaft), true, false);
            path.LineTo(new Point(tip, shaft), true, false);
            path.BeginFigure(new Point(tip + head * 1.25, shaft - head), false, false);
            path.LineTo(new Point(tip, shaft), true, false);
            path.LineTo(new Point(tip + head * 1.25, shaft + head), true, false);
        });
    }
}
