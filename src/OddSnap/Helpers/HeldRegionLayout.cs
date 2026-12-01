using System.Drawing;

namespace OddSnap.Helpers;

internal static class HeldRegionLayout
{
    internal static (Rectangle[] Tools, Rectangle[] Actions) Calculate(Rectangle area, Rectangle region,
        int tools, int actions, int desiredToolSize, int desiredActionWidth, int desiredActionHeight)
    {
        const int pad = 5, gap = 5;
        int availableWidth = Math.Max(1, area.Width - 2 * pad);
        int availableHeight = Math.Max(1, area.Height - 2 * pad);

        int toolSize = Math.Max(1, Math.Min(desiredToolSize, availableHeight / tools));
        int actionHeight = Math.Max(1, Math.Min(desiredActionHeight, availableHeight / 3));

        // Reserve one strip for actions when the selection reaches a screen edge.
        // This keeps both panels independently clickable on small monitors.
        toolSize = Math.Max(1, Math.Min(toolSize, (availableHeight - actionHeight - gap) / tools));
        toolSize = Math.Min(toolSize, availableWidth);
        int sideHeight = toolSize * tools;

        int left = region.Right + gap + pad;
        if (left + toolSize + pad > area.Right) left = region.Left - gap - toolSize - pad;
        left = Clamp(left, area.Left + pad, area.Right - toolSize - pad);

        int actionWidth = Math.Max(1, Math.Min(desiredActionWidth, availableWidth / actions));
        int rowWidth = actionWidth * actions;
        int rowX = Clamp(region.Right - rowWidth, area.Left + pad, area.Right - rowWidth - pad);
        int rowY = region.Bottom + gap + pad;
        if (rowY + actionHeight + pad > area.Bottom) rowY = region.Top - actionHeight - gap - pad;
        rowY = Clamp(rowY, area.Top + pad, area.Bottom - actionHeight - pad);

        int sideY = Clamp(region.Top, area.Top + pad, area.Bottom - sideHeight - pad);
        var side = new Rectangle(left, sideY, toolSize, sideHeight);
        var row = new Rectangle(rowX, rowY, rowWidth, actionHeight);
        if (Rectangle.Inflate(side, gap, gap).IntersectsWith(row))
        {
            int before = rowY - gap - sideHeight;
            int after = row.Bottom + gap;
            if (before >= area.Top + pad) sideY = before;
            else if (after + sideHeight + pad <= area.Bottom) sideY = after;
            else
            {
                // Both panels fit together at the monitor's lower edge.
                rowY = area.Bottom - actionHeight - pad;
                sideY = rowY - sideHeight - gap;
            }
        }

        return (
            Enumerable.Range(0, tools).Select(i => new Rectangle(left, sideY + i * toolSize, toolSize, toolSize)).ToArray(),
            Enumerable.Range(0, actions).Select(i => new Rectangle(rowX + i * actionWidth, rowY, actionWidth, actionHeight)).ToArray()
        );
    }

    private static int Clamp(int value, int min, int max) => Math.Clamp(value, min, Math.Max(min, max));
}
