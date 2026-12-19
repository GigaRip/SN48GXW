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
using Xunit;
using CalcKey = SN48GX.Engine.Key;

namespace SN48GX.App.Tests;

public class KeyLayoutTests
{
    [Fact]
    public void EveryKeyIsLaidOutOnce()
    {
        var keys = KeyLayout.Keys.Select(spec => spec.Key).ToList();
        Assert.Equal(49, keys.Count);
        Assert.Equal(Enum.GetValues<CalcKey>().OrderBy(key => key), keys.OrderBy(key => key));
    }

    [Fact]
    public void KeysAreOnThePanelAndClearOfEachOther()
    {
        var frames = KeyLayout.Keys.Select(spec => KeyLayout.Frame(spec.Key)).ToList();
        foreach (var frame in frames)
        {
            Assert.True(Metrics.Panel.Contains(frame), $"{frame} is off the panel");
            // The keyboard is below the crease, and the display above it.
            Assert.True(frame.Top > Metrics.CreaseY);
        }
        for (var one = 0; one < frames.Count; one++)
        {
            for (var other = one + 1; other < frames.Count; other++)
            {
                Assert.False(frames[one].IntersectsWith(frames[other]), $"{KeyLayout.Keys[one].Key} overlaps {KeyLayout.Keys[other].Key}");
            }
        }
    }

    [Fact]
    public void RowsAndColumnsFollowTheKeyNumbers()
    {
        // The menu keys are narrower in height, ENTER is double width, and the lower rows have five keys.
        Assert.Equal(Metrics.MenuKeyHeight, KeyLayout.Frame(CalcKey.A).Height);
        Assert.Equal(94, KeyLayout.Frame(CalcKey.Enter).Width);
        Assert.Equal(KeyLayout.Frame(CalcKey.Eex).Left, KeyLayout.Frame(CalcKey.Sin).Left + 3 * 54);
        Assert.Equal(51.5, KeyLayout.Frame(CalcKey.D7).Width);
        Assert.Equal(KeyLayout.Frame(CalcKey.Add).Right, KeyLayout.Frame(CalcKey.Divide).Right);
        Assert.Equal(
            KeyLayout.Frame(CalcKey.Mth).Top + 7 * Metrics.RowPitch, KeyLayout.Frame(CalcKey.On).Top);
    }

    [Fact]
    public void APointOnAKeyFindsIt()
    {
        foreach (var spec in KeyLayout.Keys)
        {
            var frame = KeyLayout.Frame(spec.Key);
            Assert.Equal(spec.Key, FrontView.KeyAt(new Point(frame.Left + frame.Width / 2, frame.Top + frame.Height / 2)));
        }
        Assert.Null(FrontView.KeyAt(new Point(5, 5)));
        Assert.Null(FrontView.KeyAt(new Point(Metrics.Glass.Left + 20, Metrics.Glass.Top + 20)));
    }

    [Fact]
    public void TheDigitsAndTheRightShiftHaveTilesBehindThem()
    {
        var tiled = KeyLayout.Keys.Where(spec => KeyLayout.Tile(spec.Key) != null).Select(spec => spec.Key).ToHashSet();
        Assert.Equal(10, tiled.Count);
        Assert.Contains(CalcKey.ShiftRight, tiled);
        Assert.DoesNotContain(CalcKey.D0, tiled);
        foreach (var key in tiled) Assert.True(KeyLayout.Tile(key)!.Value.Contains(KeyLayout.Frame(key)));
    }

    [Fact]
    public void EveryLegendCanBeDrawn()
    {
        foreach (var spec in KeyLayout.Keys)
        {
            foreach (var legend in new[] { spec.Label, spec.Left, spec.Right, spec.Alpha })
            {
                if (string.IsNullOrEmpty(legend) || legend is "↰" or "↱") continue;
                var glyph = LegendArt.Legend(legend, 7.9);
                Assert.True(glyph.Width > 0, legend);
                Assert.False(glyph.Path.Bounds.IsEmpty, legend);
                // A legend stands on its baseline, within a little more than a capital's height either way.
                Assert.InRange(glyph.Path.Bounds.Top, -7.9 * 1.9, 0);
                Assert.InRange(glyph.Path.Bounds.Bottom, -7.9, 7.9 * 0.6);
            }
        }
    }
}
