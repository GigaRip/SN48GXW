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
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SN48GX.Engine;
using Key = SN48GX.Engine.Key;

namespace SN48GX.App;

/// <summary>The calculator's face: the case, the display and the keys.</summary>
internal sealed class FrontView : FrameworkElement
{
    private readonly double? fixedScale;
    private double scale;
    private BitmapSource? face;
    private readonly KeyboardLayer keyboard;
    private string memory = "128K RAM";
    private bool isAIAllowed;
    /// <summary>The key the mouse is holding down.</summary>
    private Key? clicked;

    public LcdView Lcd { get; } = new();

    /// <summary>A key went down under the mouse.</summary>
    public event Action<Key>? KeyPressed;
    /// <summary>The key the mouse was holding came up.</summary>
    public event Action<Key>? KeyReleased;
    /// <summary>The emblem, or the memory size printed under it, was clicked.</summary>
    public event Action? MemoryClicked;

    /// <param name="scale">
    /// Pixels to a point, for a picture of the face. Left out, the face is drawn for the
    /// screen it is on.
    /// </param>
    public FrontView(double? scale = null)
    {
        fixedScale = scale;
        keyboard = new KeyboardLayer(this);
        AddVisualChild(Lcd);
        AddVisualChild(keyboard);
    }

    /// <summary>The memory size printed on the case.</summary>
    public string Memory
    {
        get => memory;
        set
        {
            if (memory == value) return;
            memory = value;
            InvalidateVisual();
        }
    }

    /// <summary>Whether the model number reads 48GX+AI, as it does while an AI is allowed to use it.</summary>
    public bool IsAIAllowed
    {
        get => isAIAllowed;
        set
        {
            if (isAIAllowed == value) return;
            isAIAllowed = value;
            InvalidateVisual();
        }
    }

    /// <summary>The keys that are down, whether by the mouse, on the PC keyboard or by an AI.</summary>
    public IReadOnlySet<Key> HeldKeys
    {
        get => keyboard.Held;
        set
        {
            if (keyboard.Held.SetEquals(value)) return;
            keyboard.Held = new HashSet<Key>(value);
            keyboard.InvalidateVisual();
        }
    }

    // ---- Layout ----

    protected override int VisualChildrenCount => 2;

    protected override Visual GetVisualChild(int index) => index == 0 ? Lcd : keyboard;

    protected override Size MeasureOverride(Size availableSize)
    {
        Lcd.Measure(Metrics.Glass.Size);
        keyboard.Measure(Metrics.BodySize);
        return Metrics.BodySize;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        Lcd.Arrange(Metrics.Glass);
        keyboard.Arrange(new Rect(Metrics.BodySize));
        return Metrics.BodySize;
    }

    // ---- Drawing ----

    private double Scale => fixedScale ?? VisualTreeHelper.GetDpi(this).DpiScaleX;

    /// <summary>The pictures are made for one screen, and made again when the face moves to another.</summary>
    private void Prepare()
    {
        var wanted = Scale;
        if (face != null && wanted == scale) return;
        scale = wanted;
        Lcd.Scale = scale;
        face = Faceplate.Picture(scale);
        keyboard.Caps = KeyLayout.Keys.Select(spec => new KeyCap(spec, scale)).ToList();
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        InvalidateVisual();
        keyboard.InvalidateVisual();
    }

    protected override void OnRender(DrawingContext context)
    {
        Prepare();
        context.DrawImage(face, new Rect(Metrics.BodySize));
        Faceplate.DrawNameplate(context, memory, isAIAllowed);
    }

    /// <summary>Only the case takes clicks, not the corners of the square around it.</summary>
    protected override HitTestResult? HitTestCore(PointHitTestParameters hit) =>
        Faceplate.BodyShape.FillContains(hit.HitPoint) ? new PointHitTestResult(this, hit.HitPoint) : null;

    /// <summary>The keys in their openings. Drawn apart from the case, so a key press redraws only them.</summary>
    private sealed class KeyboardLayer(FrontView front) : FrameworkElement
    {
        public List<KeyCap> Caps = [];
        public HashSet<Key> Held = [];

        protected override Size MeasureOverride(Size availableSize) => Metrics.BodySize;

        protected override void OnRender(DrawingContext context)
        {
            front.Prepare();
            foreach (var cap in Caps) context.DrawImage(Held.Contains(cap.Spec.Key) ? cap.Down : cap.Up, cap.Area);
        }

        // Clicks are the face's to deal with.
        protected override HitTestResult? HitTestCore(PointHitTestParameters hit) => null;
    }

    // ---- Pointer ----

    /// <summary>The key whose opening holds a point on the face.</summary>
    internal static Key? KeyAt(Point point)
    {
        foreach (var spec in KeyLayout.Keys)
        {
            if (KeyLayout.Frame(spec.Key).Contains(point)) return spec.Key;
        }
        return null;
    }

    /// <summary>What a press of the mouse button at a point on the face does. Returns false if nothing.</summary>
    internal bool PressAt(Point point)
    {
        if (KeyAt(point) is { } key)
        {
            ReleaseClicked();
            clicked = key;
            KeyPressed?.Invoke(key);
            return true;
        }
        if (Metrics.MemoryLabel.Contains(point))
        {
            MemoryClicked?.Invoke();
            return true;
        }
        return false;
    }

    /// <summary>Lets go of the key the mouse is holding, if any.</summary>
    internal void ReleaseClicked()
    {
        if (clicked is not { } key) return;
        clicked = null;
        KeyReleased?.Invoke(key);
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (!PressAt(e.GetPosition(this))) return;
        // The case itself is the drag handle, but a key takes its own click.
        e.Handled = true;
        if (clicked != null) CaptureMouse();
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (clicked == null) return;
        e.Handled = true;
        ReleaseMouseCapture();
        ReleaseClicked();
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        ReleaseClicked();
    }
}
