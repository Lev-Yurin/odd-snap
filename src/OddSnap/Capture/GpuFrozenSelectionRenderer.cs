using System.Drawing;
using System.Drawing.Imaging;
using Vortice.Direct2D1;
using Vortice.DirectWrite;
using Vortice.DXGI;
using Vortice.Mathematics;
using D2DPixelFormat = Vortice.DCommon.PixelFormat;
using D2DAlphaMode = Vortice.DCommon.AlphaMode;
using GdiPixelFormat = System.Drawing.Imaging.PixelFormat;

namespace OddSnap.Capture;

/// <summary>Hardware-only Direct2D window target. Uploads the immutable desktop once;
/// subsequent frames draw the GPU-resident bitmap, outline and DirectWrite label.
/// A failed target is discarded by the caller and the native GDI path remains available.</summary>
internal sealed class GpuFrozenSelectionRenderer : IDisposable
{
    private ID2D1Factory? _factory;
    private ID2D1HwndRenderTarget? _target;
    private ID2D1Bitmap? _desktop;
    private ID2D1SolidColorBrush? _black;
    private ID2D1SolidColorBrush? _white;
    private ID2D1SolidColorBrush? _dim;
    private ID2D1SolidColorBrush? _handleShadow;
    private ID2D1Bitmap? _toolPanel;
    private ID2D1Bitmap? _actionPanel;
    private ID2D1Bitmap? _magnifier;
    private int _magnifierRevision = -1;
    private readonly Rectangle _desktopBounds;
    private IDWriteFactory? _write;
    private IDWriteTextFormat? _text;

    internal GpuFrozenSelectionRenderer(IntPtr hwnd, Bitmap source)
    {
        _desktopBounds = new Rectangle(0, 0, source.Width, source.Height);
        try
        {
            _factory = D2D1.D2D1CreateFactory<ID2D1Factory>();
            var format = new D2DPixelFormat(Format.B8G8R8A8_UNorm, D2DAlphaMode.Ignore);
            _target = _factory.CreateHwndRenderTarget(
                new RenderTargetProperties(RenderTargetType.Hardware, format, 96, 96,
                    RenderTargetUsage.None, Vortice.Direct2D1.FeatureLevel.Default),
                new HwndRenderTargetProperties
                {
                    Hwnd = hwnd,
                    PixelSize = new SizeI(source.Width, source.Height),
                    PresentOptions = PresentOptions.Immediately
                });
            var data = source.LockBits(new Rectangle(0, 0, source.Width, source.Height),
                ImageLockMode.ReadOnly, GdiPixelFormat.Format32bppArgb);
            try
            {
                if (data.Stride <= 0) throw new InvalidOperationException("Unsupported snapshot stride.");
                _desktop = _target.CreateBitmap(new SizeI(source.Width, source.Height),
                    data.Scan0, (uint)data.Stride, new BitmapProperties(format));
            }
            finally { source.UnlockBits(data); }
            _black = _target.CreateSolidColorBrush(new Color4(0f, 0f, 0f, 1f));
            _white = _target.CreateSolidColorBrush(new Color4(1f, 1f, 1f, 1f));
            _dim = _target.CreateSolidColorBrush(new Color4(0f, 0f, 0f, 105f / 255f));
            _handleShadow = _target.CreateSolidColorBrush(new Color4(0f, 0f, 0f, 55f / 255f));
            _write = DWrite.DWriteCreateFactory<IDWriteFactory>();
            _text = _write.CreateTextFormat("Segoe UI", 13f);
            _text.TextAlignment = Vortice.DirectWrite.TextAlignment.Center;
            _text.ParagraphAlignment = ParagraphAlignment.Center;
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    internal void Paint(Rectangle selection, Rectangle label, bool selecting, Bitmap? magnifier, Rectangle lensBounds, int magnifierRevision)
    {
        var target = _target!;
        if (magnifier is not null && (_magnifier is null || _magnifierRevision != magnifierRevision))
        {
            var pixels = magnifier.LockBits(new Rectangle(0, 0, magnifier.Width, magnifier.Height), ImageLockMode.ReadOnly, GdiPixelFormat.Format32bppArgb);
            try
            {
                var format = new D2DPixelFormat(Format.B8G8R8A8_UNorm, D2DAlphaMode.Ignore);
                var updated = target.CreateBitmap(new SizeI(magnifier.Width, magnifier.Height), pixels.Scan0, (uint)pixels.Stride, new BitmapProperties(format));
                _magnifier?.Dispose();
                _magnifier = updated;
                _magnifierRevision = magnifierRevision;
            }
            finally { magnifier.UnlockBits(pixels); }
        }
        target.BeginDraw();
        target.DrawBitmap(_desktop!, 1f, BitmapInterpolationMode.NearestNeighbor);
        if (selecting && selection.Width > 2 && selection.Height > 2)
        {
            var frame = new Rect(selection.X + 0.5f, selection.Y + 0.5f,
                selection.Width - 1, selection.Height - 1);
            target.DrawRectangle(frame, _black!, 3f);
            target.DrawRectangle(frame, _white!, 1f);
            if (!label.IsEmpty)
            {
                var bounds = new Rect(label.X, label.Y, label.Width, label.Height);
                target.FillRectangle(bounds, _black!);
                target.DrawText($"{selection.Width} × {selection.Height}", _text!, bounds, _white!);
            }
        }
        if (magnifier is not null && _magnifier is not null && !lensBounds.IsEmpty)
        {
            var border = new Rect(lensBounds.X - 1, lensBounds.Y - 1, lensBounds.Width + 2, lensBounds.Height + 2);
            target.FillRectangle(border, _black!);
            target.DrawBitmap(_magnifier, new Rect(lensBounds.X, lensBounds.Y, lensBounds.Width, lensBounds.Height),
                1f, BitmapInterpolationMode.NearestNeighbor, new Rect(0, 0, magnifier.Width, magnifier.Height));
            target.DrawRectangle(border, _white!, 1f);
        }
        target.EndDraw().CheckError();
    }

    internal void UpdateHeldPanels(Bitmap tools, Bitmap actions)
    {
        var newTools = UploadPanel(tools);
        ID2D1Bitmap? newActions = null;
        try { newActions = UploadPanel(actions); }
        catch { newTools.Dispose(); throw; }
        _toolPanel?.Dispose();
        _actionPanel?.Dispose();
        _toolPanel = newTools;
        _actionPanel = newActions;
    }

    private ID2D1Bitmap UploadPanel(Bitmap bitmap)
    {
        var data = bitmap.LockBits(new Rectangle(0, 0, bitmap.Width, bitmap.Height),
            ImageLockMode.ReadOnly, GdiPixelFormat.Format32bppPArgb);
        try
        {
            if (data.Stride <= 0) throw new InvalidOperationException("Unsupported panel stride.");
            var format = new D2DPixelFormat(Format.B8G8R8A8_UNorm, D2DAlphaMode.Premultiplied);
            return _target!.CreateBitmap(new SizeI(bitmap.Width, bitmap.Height), data.Scan0,
                (uint)data.Stride, new BitmapProperties(format));
        }
        finally { bitmap.UnlockBits(data); }
    }

    internal void PaintHeld(Rectangle region, Rectangle toolBounds, Rectangle actionBounds, bool darkTheme)
    {
        var target = _target!;
        target.BeginDraw();
        target.DrawBitmap(_desktop!, 1f, BitmapInterpolationMode.NearestNeighbor);
        foreach (var outside in FastSelectionGeometry.Difference(_desktopBounds, region))
            target.FillRectangle(new Rect(outside.X, outside.Y, outside.Width, outside.Height), _dim!);
        target.DrawRectangle(new Rect(region.X + 0.5f, region.Y + 0.5f,
            Math.Max(1, region.Width - 1), Math.Max(1, region.Height - 1)), _white!, 2f);
        var handleBrush = darkTheme ? _white! : _black!;
        int centerX = region.Left + region.Width / 2, centerY = region.Top + region.Height / 2;
        for (int xi = 0; xi < 3; xi++)
        for (int yi = 0; yi < 3; yi++)
        {
            if (xi == 1 && yi == 1) continue;
            float x = (xi == 0 ? region.Left : xi == 1 ? centerX : region.Right) - 4.5f;
            float y = (yi == 0 ? region.Top : yi == 1 ? centerY : region.Bottom) - 4.5f;
            target.FillRoundedRectangle(new RoundedRectangle(new RectangleF(x + 1.2f, y + 1.2f, 9f, 9f), 3f, 3f), _handleShadow!);
            target.FillRoundedRectangle(new RoundedRectangle(new RectangleF(x, y, 9f, 9f), 3f, 3f), handleBrush);
        }
        DrawPanel(_toolPanel!, toolBounds);
        DrawPanel(_actionPanel!, actionBounds);
        target.EndDraw().CheckError();
    }

    private void DrawPanel(ID2D1Bitmap bitmap, Rectangle bounds)
    {
        _target!.DrawBitmap(bitmap, new Rect(bounds.X, bounds.Y, bounds.Width, bounds.Height),
            1f, BitmapInterpolationMode.NearestNeighbor, new Rect(0, 0, bounds.Width, bounds.Height));
    }

    public void Dispose()
    {
        _magnifier?.Dispose(); _magnifier = null;
        _toolPanel?.Dispose(); _toolPanel = null;
        _actionPanel?.Dispose(); _actionPanel = null;
        _handleShadow?.Dispose(); _handleShadow = null;
        _dim?.Dispose(); _dim = null;
        _text?.Dispose(); _text = null;
        _write?.Dispose(); _write = null;
        _white?.Dispose(); _white = null;
        _black?.Dispose(); _black = null;
        _desktop?.Dispose(); _desktop = null;
        _target?.Dispose(); _target = null;
        _factory?.Dispose(); _factory = null;
    }
}
