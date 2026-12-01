using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Windows.Forms;
using OddSnap.Helpers;
using OddSnap.Models;
using OddSnap.Services;

namespace OddSnap.Capture;

public sealed partial class RegionOverlayForm
{
    // Independent from the transient tool selection so switching drawing tools never loses the crop.
    private Rectangle _heldRegion;
    private Rectangle _heldDragStart;
    private Point _heldPointerStart;
    private int _heldDragEdges;
    private bool _heldDragging;
    private string? _heldHoveredId;

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public int ContextToolbarScalePercent { get; set; } = 200;

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool UseHeldRegionWorkflow { get; set; } = true;
    public event Action<Rectangle>? HeldRegionCompleted;
    public event Action<Rectangle, bool>? HeldRegionTextRequested;

    private static readonly (string Id, string Label, CaptureMode? Mode)[] HeldTools =
    {
        ("rect", "Rectangle Select", CaptureMode.Rectangle),
        ("draw", "Draw", CaptureMode.Draw),
        ("line", "Line", CaptureMode.Line),
        ("arrow", "Arrow", CaptureMode.Arrow),
        ("rectShape", "Rectangle", CaptureMode.RectShape),
        ("circleShape", "Circle", CaptureMode.CircleShape),
        ("highlight", "Highlight", CaptureMode.Highlight),
        ("text", "Text", CaptureMode.Text),
        ("blur", "Blur", CaptureMode.Blur),
        ("color", "Color", null),
        ("undo", "Undo", null)
    };

    private static readonly (string Id, string Label)[] HeldActions =
    {
        ("ocr", "OCR"), ("translate", "Translate"), ("lens", "Google Lens"),
        ("googleai", "Google AI"), ("copy", "Copy"), ("save", "Save"), ("close", "×")
    };

    private void HoldRegion(Rectangle region)
    {
        _heldRegion = Rectangle.Intersect(ClientRectangle, region);
        _hasSelection = false;
        _selectionRect = Rectangle.Empty;
        _lastSelectionRect = Rectangle.Empty;
        _autoDetectRect = Rectangle.Empty;
        _autoDetectActive = false;
        ResetAutoDetectUpdateQueue();
        ClearCrosshairGuides();
        HideToolbarImmediately();
        Invalidate();
    }

    private Rectangle HeldMonitorBounds()
    {
        var center = new Point(_heldRegion.Left + _heldRegion.Width / 2 + _virtualBounds.X,
            _heldRegion.Top + _heldRegion.Height / 2 + _virtualBounds.Y);
        var bounds = Screen.FromPoint(center).Bounds;
        bounds.Offset(-_virtualBounds.X, -_virtualBounds.Y);
        return Rectangle.Intersect(ClientRectangle, bounds);
    }

    private List<(string Id, string Label, CaptureMode? Mode, Rectangle Bounds)> HeldRegionButtons()
    {
        var buttons = new List<(string, string, CaptureMode?, Rectangle)>();
        if (_heldRegion.IsEmpty) return buttons;
        var area = HeldMonitorBounds();
        if (area.Width < 1 || area.Height < 1) return buttons;
        var scale = Math.Clamp(ContextToolbarScalePercent, 100, 250) / 100.0;
        var layout = HeldRegionLayout.Calculate(area, _heldRegion, HeldTools.Length, HeldActions.Length,
            (int)Math.Round(36 * scale), (int)Math.Round(60 * scale), (int)Math.Round(28 * scale));
        for (int i = 0; i < HeldTools.Length; i++)
        {
            var t = HeldTools[i];
            buttons.Add((t.Id, t.Label, t.Mode, layout.Tools[i]));
        }
        for (int i = 0; i < HeldActions.Length; i++)
        {
            var a = HeldActions[i];
            buttons.Add((a.Id, a.Label, null, layout.Actions[i]));
        }
        return buttons;
    }

    private void PaintHeldRegion(Graphics g)
    {
        if (_heldRegion.IsEmpty) return;
        using var outside = new Region(ClientRectangle);
        outside.Exclude(_heldRegion);
        using var dim = new SolidBrush(Color.FromArgb(105, Color.Black));
        g.FillRegion(dim, outside);
        SelectionFrameRenderer.DrawRectangle(g, _heldRegion, fill: false);

        foreach (int x in new[] { _heldRegion.Left, _heldRegion.Left + _heldRegion.Width / 2, _heldRegion.Right })
        foreach (int y in new[] { _heldRegion.Top, _heldRegion.Top + _heldRegion.Height / 2, _heldRegion.Bottom })
        {
            if (x == _heldRegion.Left + _heldRegion.Width / 2 && y == _heldRegion.Top + _heldRegion.Height / 2) continue;
            WindowsHandleRenderer.Paint(g, WindowsHandleRenderer.CenteredAt(new PointF(x, y)));
        }

        var buttons = HeldRegionButtons();
        if (buttons.Count == 0) return;
        foreach (var group in new[] { buttons.Take(HeldTools.Length), buttons.Skip(HeldTools.Length) })
        {
            var items = group.ToArray();
            if (items.Length == 0) continue;
            var bounds = items.Select(t => t.Bounds).Aggregate(Rectangle.Union);
            bounds.Inflate(5, 5);
            WindowsDockRenderer.PaintSurface(g, bounds, UiChrome.ScaledToolbarCornerRadius);
            foreach (var item in items)
            {
                bool active = item.Mode.HasValue && item.Mode.Value == _mode;
                WindowsDockRenderer.PaintButton(g, item.Bounds, active, item.Id == _heldHoveredId);
                if (item.Id == "color")
                {
                    using var brush = new SolidBrush(_toolColor);
                    var swatch = Rectangle.Inflate(item.Bounds, -item.Bounds.Width / 4, -item.Bounds.Height / 4);
                    g.FillEllipse(brush, swatch);
                }
                else if (item.Mode.HasValue)
                    DrawIcon(g, GetToolbarIconId(item.Id), item.Bounds, UiChrome.SurfaceTextPrimary, active);
                else
                {
                    string label = item.Id == "undo" ? "↶" : LocalizationService.Translate(item.Label);
                    using var font = UiChrome.ChromeFont(item.Id is "undo" or "close" ? 20f : 10f);
                    TextRenderer.DrawText(g, label, font, item.Bounds, UiChrome.SurfaceTextPrimary,
                        TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
                }
            }
        }
        if (_isTyping && _fontPickerOpen) PaintFontPicker(g);
    }

    private int HeldRegionEdges(Point p)
    {
        const int grip = 8;
        var near = Rectangle.Inflate(_heldRegion, grip, grip);
        if (!near.Contains(p)) return 0;
        int edges = 0;
        if (Math.Abs(p.X - _heldRegion.Left) <= grip) edges |= 1;
        else if (Math.Abs(p.X - _heldRegion.Right) <= grip) edges |= 2;
        if (Math.Abs(p.Y - _heldRegion.Top) <= grip) edges |= 4;
        else if (Math.Abs(p.Y - _heldRegion.Bottom) <= grip) edges |= 8;
        return edges;
    }

    private bool HandleHeldRegionDown(MouseEventArgs e)
    {
        if (_heldRegion.IsEmpty) return false;
        if (_isTyping && (_textToolbarRect.Contains(e.Location) || (_fontPickerOpen && _fontPickerRect.Contains(e.Location)))) return false;
        foreach (var button in HeldRegionButtons().AsEnumerable().Reverse())
        {
            if (!button.Bounds.Contains(e.Location)) continue;
            if (_isTyping) CommitText();
            if (button.Mode is { } mode)
            {
                SetMode(mode, button.Id);
                Invalidate();
            }
            else RunHeldAction(button.Id);
            return true;
        }

        if (_isTyping) return false;
        int edges = HeldRegionEdges(e.Location);
        if (edges != 0 || (_mode == CaptureMode.Rectangle && _heldRegion.Contains(e.Location)))
        {
            _heldDragging = true;
            _heldDragEdges = edges;
            _heldDragStart = _heldRegion;
            _heldPointerStart = e.Location;
            Capture = true;
            return true;
        }
        if (!_heldRegion.Contains(e.Location)) return true;
        return false;
    }

    private bool MoveHeldRegion(MouseEventArgs e)
    {
        if (_heldRegion.IsEmpty) return false;
        if (!_heldDragging)
        {
            if (e.Button != MouseButtons.None || _isTyping) return false;
            var edges = HeldRegionEdges(e.Location);
            var hovered = HeldRegionButtons().AsEnumerable().Reverse().FirstOrDefault(b => b.Bounds.Contains(e.Location));
            if (_heldHoveredId != hovered.Id)
            {
                _heldHoveredId = hovered.Id;
                HideToolbarTooltip();
                Invalidate();
                if (hovered.Id is not null)
                {
                    _toolbarToolTip ??= new WindowsToolTip();
                    var anchor = hovered.Bounds;
                    anchor.Offset(_virtualBounds.Location);
                    var label = hovered.Id is "lens" or "googleai"
                        ? LocalizationService.Translate(hovered.Id == "lens" ? "Search image on Google Lens" : "Open Google AI Mode and copy image")
                        : LocalizationService.Translate(hovered.Label);
                    _toolbarToolTip.ShowNear(this, label, anchor, false);
                }
            }
            if (hovered.Id is not null)
            {
                Cursor = Cursors.Hand;
                return true;
            }
            if (edges is 5 or 10) Cursor = Cursors.SizeNWSE;
            else if (edges is 6 or 9) Cursor = Cursors.SizeNESW;
            else if ((edges & 3) != 0) Cursor = Cursors.SizeWE;
            else if ((edges & 12) != 0) Cursor = Cursors.SizeNS;
            else if (_mode == CaptureMode.Rectangle && _heldRegion.Contains(e.Location)) Cursor = Cursors.SizeAll;
            else Cursor = _mode == CaptureMode.Text ? Cursors.IBeam : Cursors.Cross;
            // Keep the original cursor bookkeeping for drawing tools; skip auto window detection in move mode.
            if (edges != 0) return true;
            return _mode == CaptureMode.Rectangle;
        }

        int dx = e.X - _heldPointerStart.X, dy = e.Y - _heldPointerStart.Y;
        var r = _heldDragStart;
        var area = ClientRectangle;
        if (_heldDragEdges == 0)
        {
            r.X = Math.Clamp(r.X + dx, area.Left, Math.Max(area.Left, area.Right - r.Width));
            r.Y = Math.Clamp(r.Y + dy, area.Top, Math.Max(area.Top, area.Bottom - r.Height));
        }
        else
        {
            int left = r.Left, right = r.Right, top = r.Top, bottom = r.Bottom;
            if ((_heldDragEdges & 1) != 0) left = Math.Clamp(left + dx, area.Left, Math.Max(area.Left, right - 3));
            if ((_heldDragEdges & 2) != 0) right = Math.Clamp(right + dx, Math.Min(area.Right, left + 3), area.Right);
            if ((_heldDragEdges & 4) != 0) top = Math.Clamp(top + dy, area.Top, Math.Max(area.Top, bottom - 3));
            if ((_heldDragEdges & 8) != 0) bottom = Math.Clamp(bottom + dy, Math.Min(area.Bottom, top + 3), area.Bottom);
            r = Rectangle.FromLTRB(left, top, right, bottom);
        }
        _heldRegion = r;
        Invalidate();
        return true;
    }

    private bool FinishHeldRegionDrag(MouseEventArgs e)
    {
        if (!_heldDragging) return false;
        MoveHeldRegion(e);
        _heldDragging = false;
        Capture = false;
        return true;
    }

    private bool TryHeldRegionKey(Keys key)
    {
        if (key == (Keys.Control | Keys.C) || key == Keys.Enter) { RunHeldAction("copy"); return true; }
        if (key == (Keys.Control | Keys.S)) { RunHeldAction("save"); return true; }
        return false;
    }

    private DialogResult ShowHeldDialog(CommonDialog dialog)
    {
        var previous = _allowDeactivation;
        _allowDeactivation = true;
        _escapeHook?.Dispose();
        _escapeHook = null;
        try { return dialog.ShowDialog(this); }
        finally
        {
            _allowDeactivation = previous;
            if (!IsDisposed && !Disposing)
            {
                _escapeHook = CaptureEscapeKeyHook.Install(this, Cancel);
                Activate();
                Focus();
            }
        }
    }

    private void RunHeldAction(string id)
    {
        HideToolbarTooltip();
        if (_isTyping) CommitText();
        if (id == "close") { Cancel(); return; }
        if (id == "ocr" || id == "translate")
        {
            HeldRegionCompleted?.Invoke(_heldRegion);
            HeldRegionTextRequested?.Invoke(_heldRegion, id == "translate");
            return;
        }
        if (id == "undo")
        {
            if (_undoStack.Count > 0)
            {
                CancelActivePointerInteraction();
                _redoStack.Add(RemoveLastAnnotation());
                _selectedAnnotationIndex = -1;
            }
            Invalidate();
            return;
        }
        if (id == "color")
        {
            using var dialog = new ColorDialog { Color = _toolColor, FullOpen = true };
            if (ShowHeldDialog(dialog) == DialogResult.OK) SetToolColor(dialog.Color);
            Invalidate();
            return;
        }

        try
        {
            using var annotated = RenderAnnotatedBitmap();
            using var crop = ScreenCapture.CropRegion(annotated, _heldRegion);
            if (id == "save")
            {
                using var dialog = new SaveFileDialog { Filter = "PNG (*.png)|*.png", FileName = "Screenshot.png", AddExtension = true, DefaultExt = "png" };
                if (ShowHeldDialog(dialog) != DialogResult.OK) return;
                crop.Save(dialog.FileName, ImageFormat.Png);
            }
            else
            {
                ClipboardService.CopyToClipboard(crop);
                if (id is "lens" or "googleai")
                {
                    if (id == "lens")
                    {
                        if (!GoogleLensBrowserHandoff.TryOpen(crop))
                            Process.Start(new ProcessStartInfo("https://lens.google.com/") { UseShellExecute = true });
                    }
                    else
                    {
                        Process.Start(new ProcessStartInfo("https://www.google.com/ai") { UseShellExecute = true });
                    }
                }
            }
            HeldRegionCompleted?.Invoke(_heldRegion);
            Close();
        }
        catch (Exception ex)
        {
            var previous = _allowDeactivation;
            _allowDeactivation = true;
            try { System.Windows.Forms.MessageBox.Show(this, ex.Message, "OddSnap", MessageBoxButtons.OK, MessageBoxIcon.Error); }
            finally { _allowDeactivation = previous; }
        }
    }
}
