using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using OddSnap.Models;
using OddSnap.Services;

namespace OddSnap.Capture;

public sealed partial class RegionOverlayForm
{
    private FrozenCaptureSurface? _frozenSurface;
    private bool _frozenSurfaceAttempted;
    private bool _fastRectanglePaintStyle;
    private int _fastDragFrames;
    private long _fastDragTotalTicks;
    private long _fastDragMaxTicks;

    private bool FastRectangleActive => UseHeldRegionWorkflow && _mode == CaptureMode.Rectangle &&
        _heldRegion.IsEmpty && _undoStack.Count == 0 && !_isTyping;

    private void UpdateFastRectanglePaintStyle()
    {
        bool fast = FastRectangleActive;
        if (_fastRectanglePaintStyle == fast) return;
        _fastRectanglePaintStyle = fast;
        // The native WM_PAINT update region keeps disjoint edge strips disjoint.
        // A whole-window WinForms backbuffer is unnecessary for this static stage.
        SetStyle(ControlStyles.OptimizedDoubleBuffer, !fast);
    }

    private void PrepareFrozenSurface()
    {
        if (_frozenSurfaceAttempted) return;
        _frozenSurfaceAttempted = true;
        try { _frozenSurface = new FrozenCaptureSurface(_screenshot); }
        catch (Exception ex) { AppDiagnostics.LogWarning("capture.frozen-surface", ex.Message, ex); }
    }

    private void PaintFrozenPixels(Graphics g, Rectangle clip)
    {
        if (_frozenSurface?.TryPaint(g, clip) == true) return;
        // Fallback also uses the frozen bitmap, never a new desktop capture.
        g.InterpolationMode = InterpolationMode.NearestNeighbor;
        g.PixelOffsetMode = PixelOffsetMode.None;
        g.CompositingMode = CompositingMode.SourceCopy;
        g.DrawImage(_screenshot, clip, clip, GraphicsUnit.Pixel);
        g.CompositingMode = CompositingMode.SourceOver;
    }

    private void PaintFastRectangle(PaintEventArgs e, long started)
    {
        var g = e.Graphics;
        PaintFrozenPixels(g, e.ClipRectangle);
        if (_isSelecting && _hasSelection)
        {
            g.SmoothingMode = SmoothingMode.None;
            var frame = new Rectangle(_selectionRect.X, _selectionRect.Y,
                Math.Max(1, _selectionRect.Width - 1), Math.Max(1, _selectionRect.Height - 1));
            g.DrawRectangle(Pens.Black, Rectangle.Inflate(frame, 1, 1));
            g.DrawRectangle(Pens.White, frame);
            var label = FastSelectionGeometry.ReadoutBounds(_selectionRect, _selectionEnd, ClientRectangle);
            if (!label.IsEmpty && label.IntersectsWith(e.ClipRectangle))
            {
                g.FillRectangle(Brushes.Black, label);
                TextRenderer.DrawText(g, $"{_selectionRect.Width} × {_selectionRect.Height}", _readoutFont,
                    label, Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
                    TextFormatFlags.NoPadding | TextFormatFlags.PreserveGraphicsClipping);
            }

            long elapsed = Stopwatch.GetTimestamp() - started;
            _fastDragFrames++;
            _fastDragTotalTicks += elapsed;
            _fastDragMaxTicks = Math.Max(_fastDragMaxTicks, elapsed);
        }

        if (!_firstPaintLogged)
        {
            _firstPaintLogged = true;
            PerformanceTrace.LogElapsed("perf.capture.overlay-first-paint", started,
                $"{ClientSize.Width}x{ClientSize.Height} fast-rectangle");
        }
    }

    private void InvalidateFastSelection(Rectangle before, Point oldCursor, Rectangle after, Point newCursor)
    {
        foreach (var strip in FastSelectionGeometry.BorderStrips(before)) Invalidate(strip);
        foreach (var strip in FastSelectionGeometry.BorderStrips(after)) Invalidate(strip);
        var oldLabel = FastSelectionGeometry.ReadoutBounds(before, oldCursor, ClientRectangle);
        var newLabel = FastSelectionGeometry.ReadoutBounds(after, newCursor, ClientRectangle);
        if (!oldLabel.IsEmpty) Invalidate(oldLabel);
        if (!newLabel.IsEmpty) Invalidate(newLabel);
    }

    private void LogFastRectanglePerformance()
    {
        if (_fastDragFrames == 0) return;
        double ms = 1000.0 / Stopwatch.Frequency;
        AppDiagnostics.LogInfo("perf.capture.fast-rectangle",
            $"frames={_fastDragFrames} avg={_fastDragTotalTicks * ms / _fastDragFrames:F2}ms max={_fastDragMaxTicks * ms:F2}ms");
        _fastDragFrames = 0;
        _fastDragTotalTicks = _fastDragMaxTicks = 0;
    }
}
