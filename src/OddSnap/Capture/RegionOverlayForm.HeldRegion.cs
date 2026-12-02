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
    private Rectangle _heldButtonsRegion;
    private int _heldButtonsScale;
    private List<(string Id, string Label, CaptureMode? Mode, Rectangle Bounds)> _heldButtons = new();
    private static readonly SolidBrush HeldDimBrush = new(Color.FromArgb(105, Color.Black));

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public int ContextToolbarScalePercent { get; set; } = 100;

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
        // Cancel pending magnifier/guide work before changing the rendering backend.
        CloseCaptureMagnifier();
        CloseMagWindow();
        ClearCrosshairGuides();
        _pickerTimer.Stop();
        _heldRegion = Rectangle.Intersect(ClientRectangle, region);
        UpdateFastRectanglePaintStyle();
        LogFastRectanglePerformance();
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
        if (_heldButtonsRegion == _heldRegion && _heldButtonsScale == ContextToolbarScalePercent)
            return _heldButtons;
        _heldButtonsRegion = _heldRegion;
        _heldButtonsScale = ContextToolbarScalePercent;
        var buttons = new List<(string Id, string Label, CaptureMode? Mode, Rectangle Bounds)>(HeldTools.Length + HeldActions.Length);
        _heldButtons = buttons;
        if (_heldRegion.IsEmpty) return buttons;
        var area = HeldMonitorBounds();
        if (area.Width < 1 || area.Height < 1) return buttons;
        int size = (int)Math.Round(32 * Math.Clamp(ContextToolbarScalePercent, 75, 175) / 100.0);
        var layout = HeldRegionLayout.Calculate(area, _heldRegion, HeldTools.Length, HeldActions.Length,
            size, size, size);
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

    private void PaintHeldRegion(Graphics g, Rectangle clip)
    {
        if (_heldRegion.IsEmpty) return;
        foreach (var outside in FastSelectionGeometry.Difference(clip, _heldRegion))
            g.FillRectangle(HeldDimBrush, outside);
        if (FastSelectionGeometry.BorderStrips(_heldRegion, 8).Any(r => r.IntersectsWith(clip)))
            SelectionFrameRenderer.DrawRectangle(g, _heldRegion, fill: false);

        foreach (int x in new[] { _heldRegion.Left, _heldRegion.Left + _heldRegion.Width / 2, _heldRegion.Right })
        foreach (int y in new[] { _heldRegion.Top, _heldRegion.Top + _heldRegion.Height / 2, _heldRegion.Bottom })
        {
            if (x == _heldRegion.Left + _heldRegion.Width / 2 && y == _heldRegion.Top + _heldRegion.Height / 2) continue;
            if (Rectangle.Inflate(new Rectangle(x, y, 1, 1), 8, 8).IntersectsWith(clip))
                WindowsHandleRenderer.Paint(g, WindowsHandleRenderer.CenteredAt(new PointF(x, y)));
        }

        var buttons = HeldRegionButtons();
        if (buttons.Count == 0) return;
        foreach (var group in new[] { buttons.Take(HeldTools.Length), buttons.Skip(HeldTools.Length) })
        {
            var items = group.ToArray();
            if (items.Length == 0) continue;
            var bounds = items.Select(t => t.Bounds).Aggregate(Rectangle.Union);
            bounds.Inflate(HeldRegionLayout.Padding, HeldRegionLayout.Padding);
            if (!Rectangle.Inflate(bounds, 12, 12).IntersectsWith(clip)) continue;
            WindowsDockRenderer.PaintSurface(g, bounds, UiChrome.ScaledToolbarCornerRadius);
            foreach (var item in items)
            {
                if (!Rectangle.Inflate(item.Bounds, 3, 3).IntersectsWith(clip)) continue;
                PaintHeldButton(g, item, item.Bounds);
            }
        }
        if (_isTyping && _fontPickerOpen) PaintFontPicker(g);
    }

    private void PaintHeldButton(Graphics g, (string Id, string Label, CaptureMode? Mode, Rectangle Bounds) item, Rectangle bounds)
    {
        bool active = item.Mode.HasValue && item.Mode.Value == _mode;
        WindowsDockRenderer.PaintButton(g, bounds, active, item.Id == _heldHoveredId);
        if (item.Id == "color")
        {
            using var brush = new SolidBrush(_toolColor);
            var swatch = Rectangle.Inflate(bounds, -bounds.Width / 4, -bounds.Height / 4);
            g.FillEllipse(brush, swatch);
        }
        else
        {
            string icon = item.Id switch
            {
                "lens" => "search",
                "googleai" => "ai_redirect",
                "translate" => "translate",
                _ => GetToolbarIconId(item.Id)
            };
            if (icon == "translate")
            {
                using var font = new Font(UiChrome.FallbackFamilyName, Math.Max(8f, bounds.Height * 0.30f), FontStyle.Bold, GraphicsUnit.Pixel);
                using var brush = new SolidBrush(UiChrome.SurfaceTextPrimary);
                using var format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
                g.DrawString("A↔Я", font, brush, bounds, format);
            }
            else
            {
                float inset = Math.Max(3f, bounds.Width * 0.20f);
                FluentIcons.DrawIcon(g, icon, bounds, UiChrome.SurfaceTextPrimary, inset, active);
            }
        }
    }

    private const int HeldPanelTextureMargin = 12;

    private static Rectangle HeldPanelTextureBounds(List<(string Id, string Label, CaptureMode? Mode, Rectangle Bounds)> items, int start, int count)
    {
        if (count <= 0) return Rectangle.Empty;
        var bounds = items[start].Bounds;
        for (int i = start + 1; i < start + count; i++) bounds = Rectangle.Union(bounds, items[i].Bounds);
        int padding = HeldRegionLayout.Padding + HeldPanelTextureMargin;
        return Rectangle.Inflate(bounds, padding, padding);
    }

    private Bitmap MakeHeldPanelTexture(List<(string Id, string Label, CaptureMode? Mode, Rectangle Bounds)> items,
        int start, int count, Rectangle textureBounds)
    {
        var bitmap = new Bitmap(textureBounds.Width, textureBounds.Height, PixelFormat.Format32bppPArgb);
        try
        {
            using var g = Graphics.FromImage(bitmap);
            ApplyUiGraphics(g);
            var background = new Rectangle(HeldPanelTextureMargin, HeldPanelTextureMargin,
                textureBounds.Width - 2 * HeldPanelTextureMargin, textureBounds.Height - 2 * HeldPanelTextureMargin);
            WindowsDockRenderer.PaintSurface(g, background, UiChrome.ScaledToolbarCornerRadius);
            for (int i = start; i < start + count; i++)
            {
                var item = items[i];
                var button = item.Bounds;
                button.Offset(-textureBounds.X, -textureBounds.Y);
                PaintHeldButton(g, item, button);
            }
            return bitmap;
        }
        catch { bitmap.Dispose(); throw; }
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
            HideToolbarTooltip();
            _heldHoveredId = null;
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
        if (_captureMagnifierVisible || _capturePickerUpdateQueued) CloseCaptureMagnifier();
        if (_crosshairVisible) ClearCrosshairGuides();
        if (!_heldDragging)
        {
            if (e.Button != MouseButtons.None || _isTyping) return false;
            var edges = HeldRegionEdges(e.Location);
            var buttons = HeldRegionButtons();
            var hovered = buttons.FindLast(b => b.Bounds.Contains(e.Location));
            if (_heldHoveredId != hovered.Id)
            {
                if (GpuHeldRectangleActive)
                    Invalidate();
                else
                    foreach (var button in buttons)
                        if (button.Id == _heldHoveredId || button.Id == hovered.Id)
                            Invalidate(Rectangle.Inflate(button.Bounds, 20, 20));
                _heldHoveredId = hovered.Id;
                HideToolbarTooltip();
                if (hovered.Id is not null)
                {
                    _toolbarToolTip ??= new WindowsToolTip();
                    var anchor = hovered.Bounds;
                    anchor.Offset(_virtualBounds.Location);
                    var label = hovered.Id is "lens" or "googleai"
                        ? hovered.Id == "lens" ? LocalizationService.Translate("Search image on Google Lens") : (LocalizationService.CurrentLanguageCode == "ru" ? "Прикрепить изображение в режиме ИИ Google" : "Attach image in Google AI Mode")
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
        if (r == _heldRegion) return true;
        if (GpuHeldRectangleActive)
        {
            _heldRegion = r;
            Invalidate();
            return true;
        }
        // A single continuous dirty rectangle covers both frames, handles and panel shadows.
        // Disjoint strips could leave pixels behind on the buffered fallback renderer.
        var dirty = HeldVisualBounds();
        _heldRegion = r;
        dirty = Rectangle.Union(dirty, HeldVisualBounds());
        Invalidate(Rectangle.Intersect(ClientRectangle, dirty));
        return true;
    }

    private Rectangle HeldVisualBounds()
    {
        var bounds = Rectangle.Inflate(_heldRegion, 16, 16);
        foreach (var button in HeldRegionButtons())
            bounds = Rectangle.Union(bounds, Rectangle.Inflate(button.Bounds, 20, 20));
        return bounds;
    }

    private bool FinishHeldRegionDrag(MouseEventArgs e)
    {
        if (!_heldDragging) return false;
        MoveHeldRegion(e);
        _heldDragging = false;
        Capture = false;
        // Final reconciliation also clears any transient drawing outside declared bounds.
        Invalidate();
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
            using var crop = RenderAnnotatedRegion(_heldRegion);
            if (id == "save")
            {
                using var dialog = new SaveFileDialog { Filter = "PNG (*.png)|*.png", FileName = "Screenshot.png", AddExtension = true, DefaultExt = "png" };
                if (ShowHeldDialog(dialog) != DialogResult.OK) return;
                crop.Save(dialog.FileName, ImageFormat.Png);
            }
            else if (id == "copy")
            {
                ClipboardService.CopyToClipboard(crop);
            }
            else if (id == "lens")
            {
                if (!GoogleLensBrowserHandoff.TryOpen(crop))
                    throw new InvalidOperationException(LocalizationService.CurrentLanguageCode == "ru" ? "Не удалось открыть поиск Google Lens. Снимок остался выделенным." : "Could not open Google Lens. The selection is still available.");
            }
            else if (id == "googleai")
            {
                GoogleAiBrowserHandoff.Start(crop);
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
