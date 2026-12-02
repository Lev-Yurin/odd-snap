using System.Drawing;
using System.Drawing.Imaging;
using OddSnap.Native;

namespace OddSnap.Capture;

/// <summary>One native, top-down 32-bit copy of the immutable desktop snapshot.
/// BitBlt avoids GDI+ image scaling and alpha compositing on every pointer movement.
/// The original bitmap remains owned by the capture session.</summary>
internal sealed class FrozenCaptureSurface : IDisposable
{
    private IntPtr _dc;
    private IntPtr _bitmap;
    private IntPtr _previous;
    private readonly Size _size;

    internal FrozenCaptureSurface(Bitmap source)
    {
        _size = source.Size;
        try
        {
            _dc = Gdi32.CreateCompatibleDC(IntPtr.Zero);
            if (_dc == IntPtr.Zero) throw new InvalidOperationException("Could not create capture memory DC.");
            var info = new Gdi32.BitmapInfo
            {
                Size = 40, Width = source.Width, Height = -source.Height,
                Planes = 1, BitCount = 32
            };
            _bitmap = Gdi32.CreateDIBSection(_dc, ref info, 0, out var bits, IntPtr.Zero, 0);
            if (_bitmap == IntPtr.Zero || bits == IntPtr.Zero)
                throw new InvalidOperationException("Could not allocate frozen capture surface.");
            CopyPixels(source, bits);
            _previous = Gdi32.SelectObject(_dc, _bitmap);
            if (_previous == IntPtr.Zero || _previous == new IntPtr(-1))
                throw new InvalidOperationException("Could not select frozen capture surface.");
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    private static unsafe void CopyPixels(Bitmap source, IntPtr destination)
    {
        var data = source.LockBits(new Rectangle(Point.Empty, source.Size), ImageLockMode.ReadOnly,
            PixelFormat.Format32bppArgb);
        try
        {
            int rowBytes = checked(source.Width * 4);
            for (int y = 0; y < source.Height; y++)
            {
                byte* input = (byte*)data.Scan0 + (long)y * data.Stride;
                byte* output = (byte*)destination + (long)y * rowBytes;
                Buffer.MemoryCopy(input, output, rowBytes, rowBytes);
            }
        }
        finally { source.UnlockBits(data); }
    }

    internal bool TryPaint(Graphics destination, Rectangle bounds)
    {
        bounds.Intersect(new Rectangle(Point.Empty, _size));
        if (bounds.Width <= 0 || bounds.Height <= 0) return true;
        if (_dc == IntPtr.Zero) return false;
        IntPtr target = destination.GetHdc();
        try
        {
            return Gdi32.BitBlt(target, bounds.X, bounds.Y, bounds.Width, bounds.Height,
                _dc, bounds.X, bounds.Y, User32.SRCCOPY);
        }
        finally { destination.ReleaseHdc(target); }
    }

    public void Dispose()
    {
        if (_dc != IntPtr.Zero && _previous != IntPtr.Zero && _previous != new IntPtr(-1))
            Gdi32.SelectObject(_dc, _previous);
        if (_dc != IntPtr.Zero) Gdi32.DeleteDC(_dc);
        if (_bitmap != IntPtr.Zero) Gdi32.DeleteObject(_bitmap);
        _dc = _bitmap = _previous = IntPtr.Zero;
    }
}
