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
    private IDWriteFactory? _write;
    private IDWriteTextFormat? _text;

    internal GpuFrozenSelectionRenderer(IntPtr hwnd, Bitmap source)
    {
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

    internal void Paint(Rectangle selection, Rectangle label, bool selecting)
    {
        var target = _target!;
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
        target.EndDraw().CheckError();
    }

    public void Dispose()
    {
        _text?.Dispose(); _text = null;
        _write?.Dispose(); _write = null;
        _white?.Dispose(); _white = null;
        _black?.Dispose(); _black = null;
        _desktop?.Dispose(); _desktop = null;
        _target?.Dispose(); _target = null;
        _factory?.Dispose(); _factory = null;
    }
}
