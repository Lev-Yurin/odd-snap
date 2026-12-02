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
    private GpuFrozenSelectionRenderer? _gpuFrozenRenderer;
    private bool _gpuFrozenAttempted;
    private bool _fastUsedGpu;
    private int _fastMagnifierRevision;
    private (Size Tools, Size Actions, string? Hover, int Color, int Theme) ? _gpuPanelKey;
    private bool _frozenSurfaceAttempted;
    private bool _fastRectanglePaintStyle;
    private int _fastDragFrames;
    private long _fastDragTotalTicks;
    private long _fastDragMaxTicks;

    private bool FastRectangleActive => UseHeldRegionWorkflow && _mode == CaptureMode.Rectangle &&
        _heldRegion.IsEmpty && _undoStack.Count == 0 && !_isTyping;

    private bool GpuHeldRectangleActive => _gpuFrozenRenderer is not null && _mode == CaptureMode.Rectangle &&
        !_heldRegion.IsEmpty && _undoStack.Count == 0 && _renderSkipIndex < 0 && !_isTyping;

    private void UpdateFastRectanglePaintStyle()
    {
        bool fast = FastRectangleActive || GpuHeldRectangleActive;
        if (_fastRectanglePaintStyle == fast) return;
        _fastRectanglePaintStyle = fast;
        // The native WM_PAINT update region keeps disjoint edge strips disjoint.
        // A whole-window WinForms backbuffer is unnecessary for this static stage.
        SetStyle(ControlStyles.OptimizedDoubleBuffer, !fast);
        if (!fast)
        {
            _gpuFrozenRenderer?.Dispose();
            _gpuFrozenRenderer = null;
            _gpuFrozenAttempted = false;
            _gpuPanelKey = null;
        }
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
        PrepareFrozenSurface();
        if (_frozenSurface?.TryPaint(g, clip) == true) return;
        // Fallback also uses the frozen bitmap, never a new desktop capture.
        g.InterpolationMode = InterpolationMode.NearestNeighbor;
        g.PixelOffsetMode = PixelOffsetMode.None;
        g.CompositingMode = CompositingMode.SourceCopy;
        g.DrawImage(_screenshot, clip, clip, GraphicsUnit.Pixel);
        g.CompositingMode = CompositingMode.SourceOver;
    }

    private bool TryPaintGpuSelection()
    {
        if (!_gpuFrozenAttempted)
        {
            _gpuFrozenAttempted = true;
            try { _gpuFrozenRenderer = new GpuFrozenSelectionRenderer(Handle, _screenshot); }
            catch (Exception ex) { AppDiagnostics.LogWarning("capture.gpu-selection-unavailable", ex.Message, ex); }
        }
        if (_gpuFrozenRenderer is null) return false;
        try
        {
            _gpuFrozenRenderer.Paint(_selectionRect,
                FastSelectionGeometry.ReadoutBounds(_selectionRect, _selectionEnd, ClientRectangle), _isSelecting && _hasSelection,
                _captureMagnifierVisible ? _magBitmap : null,
                _captureMagnifierVisible ? new Rectangle(_captureMagnifierBounds.X + PickerMagnifierForm.Pad,
                    _captureMagnifierBounds.Y + PickerMagnifierForm.Pad, PickerMagnifierForm.LensSize, PickerMagnifierForm.LensSize) : Rectangle.Empty,
                _fastMagnifierRevision);
            _fastUsedGpu = true;
            return true;
        }
        catch (Exception ex)
        {
            AppDiagnostics.LogWarning("capture.gpu-selection-fallback", ex.Message, ex);
            _gpuFrozenRenderer.Dispose();
            _gpuFrozenRenderer = null;
            _fastUsedGpu = false;
            Invalidate();
            return false;
        }
    }

    private bool TryPaintGpuHeldRectangle()
    {
        if (!GpuHeldRectangleActive) return false;
        try
        {
            var buttons = HeldRegionButtons();
            if (buttons.Count != HeldTools.Length + HeldActions.Length)
                throw new InvalidOperationException("Held panel geometry is unavailable.");
            var tools = HeldPanelTextureBounds(buttons, 0, HeldTools.Length);
            var actions = HeldPanelTextureBounds(buttons, HeldTools.Length, HeldActions.Length);
            var theme = HashCode.Combine(Helpers.UiChrome.SurfacePill.ToArgb(),
                Helpers.UiChrome.SurfaceTextPrimary.ToArgb(), Helpers.UiChrome.ScaledToolbarCornerRadius);
            var key = (tools.Size, actions.Size, _heldHoveredId, _toolColor.ToArgb(), theme);
            if (_gpuPanelKey != key)
            {
                using var toolTexture = MakeHeldPanelTexture(buttons, 0, HeldTools.Length, tools);
                using var actionTexture = MakeHeldPanelTexture(buttons, HeldTools.Length, HeldActions.Length, actions);
                _gpuFrozenRenderer!.UpdateHeldPanels(toolTexture, actionTexture);
                _gpuPanelKey = key;
            }
            _gpuFrozenRenderer!.PaintHeld(_heldRegion, tools, actions, Helpers.UiChrome.IsDark);
            return true;
        }
        catch (Exception ex)
        {
            AppDiagnostics.LogWarning("capture.gpu-held-fallback", ex.Message, ex);
            _gpuFrozenRenderer?.Dispose();
            _gpuFrozenRenderer = null;
            _gpuPanelKey = null;
            UpdateFastRectanglePaintStyle();
            Invalidate();
            return false;
        }
    }

    private void PaintFastRectangle(PaintEventArgs e, long started)
    {
        if (TryPaintGpuSelection())
        {
            RecordFastRectangleFrame(started, e.ClipRectangle);
            return;
        }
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

        }
        DrawCaptureMagnifier(g);
        RecordFastRectangleFrame(started, e.ClipRectangle);
    }

    private void RecordFastRectangleFrame(long started, Rectangle clip)
    {
        if (_isSelecting && _hasSelection)
        {
            long elapsed = Stopwatch.GetTimestamp() - started;
            _fastDragFrames++;
            _fastDragTotalTicks += elapsed;
            _fastDragMaxTicks = Math.Max(_fastDragMaxTicks, elapsed);
        }
        if (!_firstPaintLogged)
        {
            _firstPaintLogged = true;
            PerformanceTrace.LogElapsed("perf.capture.overlay-first-paint", started,
                $"{ClientSize.Width}x{ClientSize.Height} fast-rectangle backend={(_fastUsedGpu ? "Direct2D-GPU" : "GDI")}");
        }
    }

    private void InvalidateFastSelection(Rectangle before, Point oldCursor, Rectangle after, Point newCursor)
    {
        if (_gpuFrozenRenderer is not null)
        {
            // Direct2D owns the entire window frame, not individual GDI paint strips.
            Invalidate();
            return;
        }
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
            $"backend={(_fastUsedGpu ? "Direct2D-GPU" : "GDI")} frames={_fastDragFrames} avg={_fastDragTotalTicks * ms / _fastDragFrames:F2}ms max={_fastDragMaxTicks * ms:F2}ms");
        _fastDragFrames = 0;
        _fastDragTotalTicks = _fastDragMaxTicks = 0;
    }
}
