using System.Drawing;

namespace OddSnap.Helpers;

internal static class HeldRegionLayout
{
    internal const int Padding = 4;
    internal const int Gap = 6;
    internal const int Spacing = 2;

    internal static (Rectangle[] Tools, Rectangle[] Actions) Calculate(Rectangle area, Rectangle region,
        int tools, int actions, int desiredToolSize, int desiredActionWidth, int desiredActionHeight)
    {
        if (tools <= 0 || actions <= 0) throw new ArgumentOutOfRangeException(nameof(tools));
        int availableWidth = Math.Max(1, area.Width - 2 * Padding);
        int availableHeight = Math.Max(1, area.Height - 2 * Padding);
        int size = Math.Max(1, Math.Min(Math.Min(desiredToolSize, desiredActionWidth), desiredActionHeight));
        // Reserve room for both panels, including their identical padding and separation.
        size = Math.Max(1, Math.Min(size, Math.Min(
            (availableHeight - (tools - 1) * Spacing - 2 * Padding - Gap) / (tools + 1),
            (availableWidth - (actions - 1) * Spacing) / actions)));
        size = Math.Min(size, availableWidth);
        int step = size + Spacing;
        int sideHeight = tools * size + (tools - 1) * Spacing;
        int rowWidth = actions * size + (actions - 1) * Spacing;
        int edge = Padding + Gap;
        int left = region.Right + edge;
        if (left + size + Padding > area.Right) left = region.Left - edge - size;
        left = Clamp(left, area.Left + Padding, area.Right - size - Padding);
        int rowX = Clamp(region.Right - rowWidth, area.Left + Padding, area.Right - rowWidth - Padding);
        int rowY = region.Bottom + edge;
        if (rowY + size + Padding > area.Bottom) rowY = region.Top - edge - size;
        rowY = Clamp(rowY, area.Top + Padding, area.Bottom - size - Padding);
        int sideY = Clamp(region.Top, area.Top + Padding, area.Bottom - sideHeight - Padding);
        var side = new Rectangle(left, sideY, size, sideHeight);
        var row = new Rectangle(rowX, rowY, rowWidth, size);
        int separation = 2 * Padding + Gap;
        if (Rectangle.Inflate(side, separation, separation).IntersectsWith(row))
        {
            int before = rowY - separation - sideHeight;
            int after = row.Bottom + separation;
            if (before >= area.Top + Padding) sideY = before;
            else if (after + sideHeight + Padding <= area.Bottom) sideY = after;
            else
            {
                rowY = area.Bottom - size - Padding;
                sideY = rowY - separation - sideHeight;
            }
        }
        var vertical = new Rectangle[tools];
        var horizontal = new Rectangle[actions];
        for (int i = 0; i < tools; i++) vertical[i] = new Rectangle(left, sideY + i * step, size, size);
        for (int i = 0; i < actions; i++) horizontal[i] = new Rectangle(rowX + i * step, rowY, size, size);
        return (vertical, horizontal);
    }

    private static int Clamp(int value, int min, int max) => Math.Clamp(value, min, Math.Max(min, max));
}
