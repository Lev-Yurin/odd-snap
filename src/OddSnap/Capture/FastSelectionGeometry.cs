using System.Drawing;

namespace OddSnap.Capture;

internal static class FastSelectionGeometry
{
    internal static Rectangle ReadoutBounds(Rectangle selection, Point cursor, Rectangle client)
    {
        if (selection.Width <= 2 || selection.Height <= 2) return Rectangle.Empty;
        int w = Math.Min(112, client.Width);
        int h = Math.Min(24, client.Height);
        int x = cursor.X + 12, y = cursor.Y + 10;
        if (x + w > client.Right) x = cursor.X - w - 12;
        if (y + h > client.Bottom) y = cursor.Y - h - 10;
        return new Rectangle(Math.Clamp(x, client.Left, Math.Max(client.Left, client.Right - w)),
            Math.Clamp(y, client.Top, Math.Max(client.Top, client.Bottom - h)), w, h);
    }

    // Only the old and new outlines need repainting; the frozen interior is unchanged.
    internal static Rectangle[] BorderStrips(Rectangle selection, int pad = 3)
    {
        if (selection.Width <= 2 || selection.Height <= 2) return [];
        int band = pad * 2 + 1;
        return
        [
            new Rectangle(selection.Left - pad, selection.Top - pad, selection.Width + 2 * pad, band),
            new Rectangle(selection.Left - pad, selection.Bottom - pad - 1, selection.Width + 2 * pad, band),
            new Rectangle(selection.Left - pad, selection.Top - pad, band, selection.Height + 2 * pad),
            new Rectangle(selection.Right - pad - 1, selection.Top - pad, band, selection.Height + 2 * pad)
        ];
    }

    // The part of outer that is not covered by inner, in at most four non-overlapping strips.
    internal static Rectangle[] Difference(Rectangle outer, Rectangle inner)
    {
        if (outer.Width <= 0 || outer.Height <= 0) return [];
        var hit = Rectangle.Intersect(outer, inner);
        if (hit.Width <= 0 || hit.Height <= 0) return [outer];
        return new[]
        {
            Rectangle.FromLTRB(outer.Left, outer.Top, outer.Right, hit.Top),
            Rectangle.FromLTRB(outer.Left, hit.Bottom, outer.Right, outer.Bottom),
            Rectangle.FromLTRB(outer.Left, hit.Top, hit.Left, hit.Bottom),
            Rectangle.FromLTRB(hit.Right, hit.Top, outer.Right, hit.Bottom)
        }.Where(r => r.Width > 0 && r.Height > 0).ToArray();
    }
}
