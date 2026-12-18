using System.IO;
using System.Numerics;
using FluentInk.Core;
using FluentInk.InkEngine;
using FluentInk.UI.Services;
using Microsoft.Win32;
using Windows.Foundation;
using Windows.Storage.Streams;
using Windows.UI;
using Windows.UI.Input.Inking;
using Windows.UI.Text;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Automation;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Media.Imaging;
using Windows.UI.Xaml.Shapes;
using Path = System.IO.Path;

namespace FluentInk.UI;

internal sealed partial class Workspace
{
    // --- Vertical Space Insert / Collapse state ---
    private Canvas? _spaceToolCanvas;
    private Line? _spaceGuideLine;
    private Rectangle? _spaceBandRect;
    private TextBlock? _spaceHintText;
    private bool _spaceToolActive;
    private uint? _spacePointerId;
    private double _spaceStartWorldY;
    private double _spaceCurrentWorldY;

    // --- Eyedropper state ---
    private Canvas? _eyedropperCanvas;
    private Ellipse? _eyedropperSwatch;
    private bool _eyedropperActive;

    // --- Custom Paper Template state ---
    private Canvas? _customTemplateLayer;
    private Image? _customTemplateImage;
    private CompositeTransform? _customTemplateTransform;
    private string? _customTemplatePath;
    private Size _customTemplateNaturalSize;

    // --- Audio Sync state ---
    private AudioSyncRecorder? _audioRecorder;
    private AudioSyncTrack? _audioTrack;
    private Border? _audioBar;
    private Ellipse? _audioStatusDot;
    private TextBlock? _audioTimeText;
    private TextBlock? _audioCapBadge;
    private Button? _audioPlayPauseBtn;
    private Button? _audioStopBtn;
    private Button? _audioSeekBackBtn;
    private Button? _audioSeekForwardBtn;
    private DispatcherTimer? _audioUiTimer;
    private InkDocument? _audioHookedDocument;
    private long _audioLastAnchoredOrder;
    private bool _audioTapSeekMode;
    private Button? _audioTapSeekBtn;

    internal bool IsVerticalSpaceToolActive => _spaceToolActive;
    internal bool IsEyedropperActive => _eyedropperActive;
    internal bool IsAudioRecording => _audioRecorder?.IsRecording == true;
    internal bool IsAudioTapSeekActive => _audioTapSeekMode;

    private static string PowerUpText(string key, string fallback)
    {
        var value = Loc.T(key);
        return string.Equals(value, key, StringComparison.Ordinal) ? fallback : value;
    }

    private static string PowerUpFormat(string key, string fallbackFormat, params object[] args)
    {
        var value = Loc.T(key);
        var fmt = string.Equals(value, key, StringComparison.Ordinal) ? fallbackFormat : value;
        return string.Format(System.Globalization.CultureInfo.CurrentCulture, fmt, args);
    }

    private static uint ColorToArgbLocal(Color c) =>
        ((uint)c.A << 24) | ((uint)c.R << 16) | ((uint)c.G << 8) | c.B;

    // =========================================================================
    // 1. VERTICAL SPACE INSERT / COLLAPSE
    // =========================================================================

    internal int InsertVerticalSpace(double worldY, double deltaY)
    {
        if (!CanEdit || !double.IsFinite(worldY) || !double.IsFinite(deltaY) || Math.Abs(deltaY) < 0.5)
            return 0;

        var strokeTargets = _document
            .QueryEditable(new RBush.Envelope(
                -CanvasObject.CoordinateLimit,
                worldY,
                CanvasObject.CoordinateLimit,
                CanvasObject.CoordinateLimit
            ))
            .Where(item => item.Envelope.MinY >= worldY)
            .ToArray();

        if (strokeTargets.Length > 0)
        {
            var shift = Matrix3x2.CreateTranslation(0, (float)deltaY);
            _document.Replace(strokeTargets, stroke => InkClipboard.TransformStroke(stroke, shift));
        }

        int movedObjects = 0;
        var objects = CurrentObjects;
        for (int i = 0; i < objects.Count; i++)
        {
            var obj = objects[i];
            if (!_document.Layers.CanWrite(obj.Layer) || obj.Y < worldY)
                continue;
            double nextY = Math.Clamp(
                obj.Y + deltaY,
                -CanvasObject.CoordinateLimit,
                CanvasObject.CoordinateLimit
            );
            objects[i] = obj with { Y = nextY };
            movedObjects++;
        }

        int totalMoved = strokeTargets.Length + movedObjects;
        if (totalMoved > 0)
        {
            ClearSelection();
            ClearObjectSelection();
            if (movedObjects > 0)
                ObjectsChanged();
            else
                Refresh();
        }

        return totalMoved;
    }

    internal void ToggleVerticalSpaceTool()
    {
        if (_spaceToolActive)
        {
            CancelVerticalSpaceTool();
            return;
        }
        if (!CanEdit)
            return;

        CancelTemplate();
        CancelEyedropper();
        ClearSelection();
        ClearObjectSelection();
        CloseWritingZoom();

        EnsureSpaceToolOverlay();
        _spaceToolActive = true;
        _spacePointerId = null;
        _spaceBandRect!.Visibility = Visibility.Collapsed;
        _spaceGuideLine!.Visibility = Visibility.Collapsed;
        _spaceHintText!.Text = PowerUpText(
            "PowerUp.SpaceHint",
            "Kéo xuống để giãn khoảng trống · Kéo lên để thu hẹp · Nhấp phải / Esc để hủy"
        );
        _spaceToolCanvas!.Visibility = Visibility.Visible;
        UpdateWritingInput();
        RefreshRightSidebarVisuals();
        Refresh();
    }

    internal void CancelVerticalSpaceTool()
    {
        if (!_spaceToolActive)
            return;
        _spaceToolActive = false;
        _spacePointerId = null;
        if (_spaceToolCanvas != null)
        {
            _spaceToolCanvas.ReleasePointerCaptures();
            _spaceToolCanvas.Visibility = Visibility.Collapsed;
        }
        if (_spaceBandRect != null)
            _spaceBandRect.Visibility = Visibility.Collapsed;
        if (_spaceGuideLine != null)
            _spaceGuideLine.Visibility = Visibility.Collapsed;
        UpdateWritingInput();
        RefreshRightSidebarVisuals();
    }

    private void EnsureSpaceToolOverlay()
    {
        if (_spaceToolCanvas != null)
            return;

        var canvas = new Canvas
        {
            Visibility = Visibility.Collapsed,
            Background = Brush(Colors.Transparent),
        };
        var bandRect = new Rectangle
        {
            Visibility = Visibility.Collapsed,
            IsHitTestVisible = false,
            Fill = Brush(Color.FromArgb(44, 0, 134, 120)),
            Stroke = Brush(Color.FromArgb(180, 0, 134, 120)),
            StrokeThickness = 1,
        };
        var guideLine = new Line
        {
            Visibility = Visibility.Collapsed,
            IsHitTestVisible = false,
            Stroke = Brush(Color.FromArgb(220, 0, 134, 120)),
            StrokeThickness = 2,
            StrokeDashArray = new DoubleCollection { 6, 4 },
        };
        var hintText = new TextBlock
        {
            FontSize = 12,
            FontWeight = FontWeights.SemiBold,
            Foreground = _theme.TextPrimary,
        };
        var hintBadge = new Border
        {
            Background = _theme.DockBackground,
            BorderBrush = _theme.DockBorder,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(10, 5, 10, 5),
            Child = hintText,
            IsHitTestVisible = false,
        };
        Canvas.SetLeft(hintBadge, 16);
        Canvas.SetTop(hintBadge, 86);

        canvas.Children.Add(bandRect);
        canvas.Children.Add(guideLine);
        canvas.Children.Add(hintBadge);
        _field.Children.Add(canvas);

        _spaceToolCanvas = canvas;
        _spaceBandRect = bandRect;
        _spaceGuideLine = guideLine;
        _spaceHintText = hintText;

        canvas.PointerPressed += (_, e) =>
        {
            e.Handled = true;
            var pt = e.GetCurrentPoint(_field);
            if (pt.Properties.IsRightButtonPressed)
            {
                CancelVerticalSpaceTool();
                return;
            }
            if (!_spaceToolActive || _spacePointerId != null || !canvas.CapturePointer(e.Pointer))
                return;
            _spacePointerId = e.Pointer.PointerId;
            _spaceStartWorldY = _spaceCurrentWorldY = World(pt.Position).Y;
            UpdateSpaceOverlayVisuals(pt.Position.Y);
        };

        canvas.PointerMoved += (_, e) =>
        {
            if (!_spaceToolActive)
                return;
            var pt = e.GetCurrentPoint(_field);
            if (_spacePointerId == null)
            {
                guideLine.X1 = 0;
                guideLine.X2 = Math.Max(1, _field.ActualWidth);
                guideLine.Y1 = guideLine.Y2 = pt.Position.Y;
                guideLine.Visibility = Visibility.Visible;
                return;
            }
            if (_spacePointerId != e.Pointer.PointerId)
                return;
            e.Handled = true;
            _spaceCurrentWorldY = World(pt.Position).Y;
            UpdateSpaceOverlayVisuals(pt.Position.Y);
        };

        canvas.PointerReleased += (_, e) =>
        {
            if (_spacePointerId != e.Pointer.PointerId)
                return;
            e.Handled = true;
            double startY = _spaceStartWorldY;
            double endY = World(e.GetCurrentPoint(_field).Position).Y;
            double deltaY = endY - startY;
            CancelVerticalSpaceTool();
            int moved = InsertVerticalSpace(startY, deltaY);
            if (moved > 0)
            {
                ShowToast(
                    PowerUpFormat("PowerUp.SpaceApplied", "Đã dịch {0} mục ({1:+0;-0} px)", moved, Math.Round(deltaY)),
                    NoticeTone.Success
                );
            }
        };

        canvas.PointerCanceled += (_, e) =>
        {
            if (_spacePointerId == e.Pointer.PointerId)
                CancelVerticalSpaceTool();
        };
        canvas.PointerCaptureLost += (_, e) =>
        {
            if (_spacePointerId == e.Pointer.PointerId)
                CancelVerticalSpaceTool();
        };
    }

    private void UpdateSpaceOverlayVisuals(double currentScreenY)
    {
        if (_spaceGuideLine == null || _spaceBandRect == null || _spaceHintText == null)
            return;
        double startScreenY = Screen(new Point(0, _spaceStartWorldY)).Y;
        double w = Math.Max(1, _field.ActualWidth);
        double deltaY = _spaceCurrentWorldY - _spaceStartWorldY;
        bool expanding = deltaY >= 0;
        var accent = expanding
            ? Color.FromArgb(255, 0, 134, 120)
            : Color.FromArgb(255, 202, 114, 24);

        _spaceGuideLine.X1 = 0;
        _spaceGuideLine.X2 = w;
        _spaceGuideLine.Y1 = _spaceGuideLine.Y2 = startScreenY;
        _spaceGuideLine.Stroke = Brush(accent);
        _spaceGuideLine.Visibility = Visibility.Visible;

        double top = Math.Min(startScreenY, currentScreenY);
        double height = Math.Abs(currentScreenY - startScreenY);
        Canvas.SetLeft(_spaceBandRect, 0);
        Canvas.SetTop(_spaceBandRect, top);
        _spaceBandRect.Width = w;
        _spaceBandRect.Height = Math.Max(1, height);
        _spaceBandRect.Fill = Brush(Color.FromArgb(46, accent.R, accent.G, accent.B));
        _spaceBandRect.Stroke = Brush(Color.FromArgb(190, accent.R, accent.G, accent.B));
        _spaceBandRect.Visibility = Visibility.Visible;

        _spaceHintText.Text = PowerUpFormat(
            expanding ? "PowerUp.SpaceInsertDelta" : "PowerUp.SpaceCollapseDelta",
            expanding ? "Giãn thêm +{0} px · Thả chuột để áp dụng" : "Thu hẹp {0} px · Thả chuột để áp dụng",
            Math.Round(deltaY)
        );
    }

    // =========================================================================
    // 2. EYEDROPPER
    // =========================================================================

    internal Color? PickColorAtWorld(Point world)
    {
        var sampled = SampleColorAtWorld(world);
        if (sampled is not { } color)
        {
            ShowToast(
                PowerUpText("PowerUp.EyedropperEmpty", "Không tìm thấy nét hoặc chữ tại điểm vừa chạm."),
                NoticeTone.Info
            );
            return null;
        }

        var targetTool = _pens.ContainsKey(_tool) ? _tool : Tool.Pen;
        _pens[targetTool] = (color, _pens[targetTool].Width);
        _settings?.Update(s =>
        {
            var list = (s.CustomColors ?? []).ToList();
            uint argb = ColorToArgbLocal(color);
            list.Remove(argb);
            list.Insert(0, argb);
            if (list.Count > 8)
                list.RemoveRange(8, list.Count - 8);
            return s with { CustomColors = list };
        });
        Select(targetTool);
        string hex = $"#{color.R:X2}{color.G:X2}{color.B:X2}";
        ShowToast(
            PowerUpFormat("PowerUp.EyedropperPicked", "Đã hút màu {0}", hex),
            NoticeTone.Success
        );
        return color;
    }

    private Color? SampleColorAtWorld(Point world)
    {
        // Check visible CanvasObjects topmost first (text boxes).
        var objects = CurrentObjects;
        for (int i = objects.Count - 1; i >= 0; i--)
        {
            var obj = objects[i];
            if (!_document.Layers.IsVisible(obj.Layer) || !obj.Bounds.Contains(world))
                continue;
            if (obj.Kind == CanvasObjectKind.Text)
            {
                return Color.FromArgb(
                    255,
                    (byte)(obj.ColorArgb >> 16),
                    (byte)(obj.ColorArgb >> 8),
                    (byte)obj.ColorArgb
                );
            }
        }

        // Check visible strokes near pointer using spatial R-tree query.
        double radius = Math.Max(10.0, 14.0 / Math.Max(0.125, _zoom));
        var candidates = _document.Query(new RBush.Envelope(
            world.X - radius,
            world.Y - radius,
            world.X + radius,
            world.Y + radius
        ));

        Color? bestColor = null;
        double bestDistSq = double.MaxValue;
        var target = new Vector2((float)world.X, (float)world.Y);

        foreach (var item in candidates)
        {
            var stroke = item.Value;
            var transform = stroke.PointTransform;
            double halfWidth = Math.Max(stroke.DrawingAttributes.Size.Width, stroke.DrawingAttributes.Size.Height) * 0.5;
            double threshold = radius + halfWidth;
            double thresholdSq = threshold * threshold;
            var points = stroke.GetInkPoints();

            for (int i = 0; i < points.Count; i++)
            {
                var pt = points[i].Position;
                var wPt = Vector2.Transform(new Vector2((float)pt.X, (float)pt.Y), transform);
                double dSq = Vector2.DistanceSquared(wPt, target);
                if (dSq <= thresholdSq && dSq < bestDistSq)
                {
                    bestDistSq = dSq;
                    var c = stroke.DrawingAttributes.Color;
                    bestColor = Color.FromArgb(255, c.R, c.G, c.B);
                }
            }
        }

        return bestColor;
    }

    internal void ToggleEyedropper()
    {
        if (_eyedropperActive)
        {
            CancelEyedropper();
            return;
        }
        if (!CanEdit)
            return;

        CancelTemplate();
        CancelVerticalSpaceTool();
        CloseWritingZoom();

        EnsureEyedropperOverlay();
        _eyedropperActive = true;
        _eyedropperSwatch!.Visibility = Visibility.Collapsed;
        _eyedropperCanvas!.Visibility = Visibility.Visible;
        UpdateWritingInput();
        RefreshRightSidebarVisuals();
        Refresh();
    }

    internal void CancelEyedropper()
    {
        if (!_eyedropperActive)
            return;
        _eyedropperActive = false;
        if (_eyedropperCanvas != null)
        {
            _eyedropperCanvas.ReleasePointerCaptures();
            _eyedropperCanvas.Visibility = Visibility.Collapsed;
        }
        if (_eyedropperSwatch != null)
            _eyedropperSwatch.Visibility = Visibility.Collapsed;
        UpdateWritingInput();
        RefreshRightSidebarVisuals();
    }

    private void EnsureEyedropperOverlay()
    {
        if (_eyedropperCanvas != null)
            return;

        var canvas = new Canvas
        {
            Visibility = Visibility.Collapsed,
            Background = Brush(Colors.Transparent),
        };
        var swatch = new Ellipse
        {
            Width = 26,
            Height = 26,
            Stroke = Brush(Colors.White),
            StrokeThickness = 2.5,
            Visibility = Visibility.Collapsed,
            IsHitTestVisible = false,
        };
        var hint = new Border
        {
            Background = _theme.DockBackground,
            BorderBrush = _theme.DockBorder,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(10, 5, 10, 5),
            IsHitTestVisible = false,
            Child = new TextBlock
            {
                Text = PowerUpText("PowerUp.EyedropperHint", "Chạm vào nét mực hoặc văn bản để hút màu · Esc để hủy"),
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                Foreground = _theme.TextPrimary,
            },
        };
        Canvas.SetLeft(hint, 16);
        Canvas.SetTop(hint, 86);
        canvas.Children.Add(hint);
        canvas.Children.Add(swatch);
        _field.Children.Add(canvas);

        _eyedropperCanvas = canvas;
        _eyedropperSwatch = swatch;

        canvas.PointerMoved += (_, e) =>
        {
            if (!_eyedropperActive)
                return;
            var pos = e.GetCurrentPoint(_field).Position;
            var preview = SampleColorAtWorld(World(pos));
            if (preview is { } color)
            {
                swatch.Fill = Brush(color);
                Canvas.SetLeft(swatch, pos.X + 14);
                Canvas.SetTop(swatch, pos.Y - 32);
                swatch.Visibility = Visibility.Visible;
            }
            else
            {
                swatch.Visibility = Visibility.Collapsed;
            }
        };

        canvas.PointerPressed += (_, e) =>
        {
            e.Handled = true;
            var pt = e.GetCurrentPoint(_field);
            if (pt.Properties.IsRightButtonPressed)
            {
                CancelEyedropper();
                return;
            }
            var world = World(pt.Position);
            CancelEyedropper();
            PickColorAtWorld(world);
        };
    }

    // =========================================================================
    // 3. INK-TO-TEXT REPLACE IN PLACE
    // =========================================================================

    internal bool ReplaceSelectionWithText(string text)
    {
        if (!CanEdit || _selected.Count == 0)
            return false;
        var cleaned = text?.Trim();
        if (string.IsNullOrEmpty(cleaned))
            return false;
        if (cleaned.Length > CanvasObject.MaxTextLength)
            cleaned = cleaned[..CanvasObject.MaxTextLength];

        byte layer = _document.Layers.Active ?? _selected[0].Layer;
        var bounds = Bounds();
        var strokeColor = _selected[0].Value.DrawingAttributes.Color;
        uint argb = ColorToArgbLocal(Color.FromArgb(255, strokeColor.R, strokeColor.G, strokeColor.B));

        int lines = Math.Max(1, cleaned.Split('\n').Length);
        double fontSize = Math.Clamp(Math.Round(bounds.Height / lines * 0.65), 14, 42);
        double width = Math.Clamp(Math.Max(140, bounds.Width + 24), 48, 20_000);
        double height = Math.Clamp(Math.Max(bounds.Height + 14, lines * fontSize * 1.4 + 14), 40, 20_000);

        // Remove selected strokes in ONE undoable document operation.
        _document.Replace(_selected, null);

        var obj = new CanvasObject(
            Guid.NewGuid(),
            CanvasObjectKind.Text,
            bounds.X,
            bounds.Y,
            width,
            height,
            layer,
            Text: cleaned,
            FontSize: fontSize,
            ColorArgb: argb
        );
        CurrentObjects.Add(obj);
        ClearSelection();
        Select(Tool.Lasso);
        _selectedObjectId = obj.Id;
        ShowObjectActions(obj);
        ObjectsChanged();
        ShowToast(
            PowerUpText("PowerUp.InkReplacedWithText", "Đã chuyển nét viết tay thành văn bản."),
            NoticeTone.Success
        );
        return true;
    }

    // =========================================================================
    // 4. AUTO-TITLE OCR FROM TOP STROKES
    // =========================================================================

    internal async Task<string?> AutoTitleFromTopStrokesAsync(CancellationToken ct = default)
    {
        if (!CanEdit)
            return null;

        var visible = _document.All.ToArray();
        if (visible.Length == 0)
        {
            ShowToast(PowerUpText("PowerUp.AutoTitleEmpty", "Chưa có nét chữ ở đầu trang để đặt tiêu đề."), NoticeTone.Info);
            return null;
        }

        double bandTop, bandBottom;
        if (CurrentPageSize is { } page)
        {
            bandTop = -16;
            bandBottom = Math.Max(180, page.Height * 0.22);
        }
        else
        {
            double minY = visible.Min(i => i.Envelope.MinY);
            bandTop = minY - 8;
            bandBottom = minY + 180;
        }

        var topStrokes = InkDocument
            .InPaintOrder(visible.Where(i => i.Envelope.MinY >= bandTop && i.Envelope.MinY <= bandBottom))
            .Select(i => i.Value)
            .ToArray();

        if (topStrokes.Length == 0)
        {
            ShowToast(PowerUpText("PowerUp.AutoTitleEmpty", "Chưa có nét chữ ở đầu trang để đặt tiêu đề."), NoticeTone.Info);
            return null;
        }

        var language = Loc.CurrentLanguage == "vi" && VietnameseModelManager.IsInstalled()
            ? HandwritingLanguage.Vietnamese
            : HandwritingLanguage.English;

        try
        {
            var raw = await HandwritingRecognizer.RecognizeAsync(topStrokes, language, ct);
            var firstLine = raw
                .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
                .Select(line => string.Join(' ', line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)))
                .FirstOrDefault(line => line.Length > 0);

            if (string.IsNullOrWhiteSpace(firstLine))
            {
                ShowToast(PowerUpText("PowerUp.AutoTitleNoMatch", "Không nhận dạng được tiêu đề từ vùng đầu trang."), NoticeTone.Warning);
                return null;
            }

            string title = firstLine.Length > 48 ? firstLine[..48].TrimEnd() : firstLine;
            if (!InPdf)
                SyncActiveSlotMetadata(title);
            ShowToast(
                PowerUpFormat("PowerUp.AutoTitleApplied", "Đã đặt tiêu đề: {0}", title),
                NoticeTone.Success
            );
            return title;
        }
        catch (OperationCanceledException)
        {
            return null;
        }
        catch (Exception ex)
        {
            await ShowError(ex, "Auto-Title OCR");
            return null;
        }
    }

    // =========================================================================
    // 5. CUSTOM PAPER TEMPLATE
    // =========================================================================

    private static string CustomTemplatesFolder =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "FluentInk",
            "Templates"
        );

    internal static string[] ListCustomPaperTemplates()
    {
        if (!Directory.Exists(CustomTemplatesFolder))
            return [];
        return Directory
            .EnumerateFiles(CustomTemplatesFolder)
            .Where(f => Path.GetExtension(f).ToLowerInvariant() is ".png" or ".jpg" or ".jpeg")
            .OrderByDescending(File.GetLastWriteTimeUtc)
            .ToArray();
    }

    internal async Task<string?> ImportCustomPaperTemplateAsync()
    {
        if (!CanEdit)
            return null;

        var picker = new OpenFileDialog
        {
            Filter = "Template Images (*.png;*.jpg;*.jpeg)|*.png;*.jpg;*.jpeg",
            Title = PowerUpText("PowerUp.ImportTemplate", "Nạp ảnh làm mẫu giấy riêng"),
        };
        if (picker.ShowDialog(_window) != true)
            return null;

        string? savedPath = null;
        await Run(async () =>
        {
            Directory.CreateDirectory(CustomTemplatesFolder);
            string ext = Path.GetExtension(picker.FileName).ToLowerInvariant();
            string stem = Path.GetFileNameWithoutExtension(picker.FileName);
            string target = Path.Combine(CustomTemplatesFolder, $"{stem}{ext}");
            if (!string.Equals(Path.GetFullPath(picker.FileName), Path.GetFullPath(target), StringComparison.OrdinalIgnoreCase))
            {
                var bytes = await File.ReadAllBytesAsync(picker.FileName);
                string temp = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
                try
                {
                    await File.WriteAllBytesAsync(temp, bytes);
                    File.Move(temp, target, overwrite: true);
                }
                finally
                {
                    if (File.Exists(temp))
                        File.Delete(temp);
                }
            }
            await ApplyCustomPaperTemplateAsync(target);
            savedPath = target;
            ShowToast(
                PowerUpFormat("PowerUp.TemplateApplied", "Đã áp dụng mẫu giấy: {0}", Path.GetFileName(target)),
                NoticeTone.Success
            );
        });
        return savedPath;
    }

    internal async Task ApplyCustomPaperTemplateAsync(string imagePath)
    {
        if (!File.Exists(imagePath))
            return;
        var bytes = await File.ReadAllBytesAsync(imagePath);
        var decoder = await Windows.Graphics.Imaging.BitmapDecoder.CreateAsync(
            new MemoryStream(bytes, writable: false).AsRandomAccessStream()
        );
        _customTemplateNaturalSize = new Size(
            Math.Max(64, decoder.PixelWidth),
            Math.Max(64, decoder.PixelHeight)
        );
        var bitmap = new BitmapImage();
        using (var ms = new MemoryStream(bytes, writable: false))
            bitmap.SetSource(ms.AsRandomAccessStream());

        EnsureCustomTemplateLayer();
        _customTemplateImage!.Source = bitmap;
        _customTemplatePath = imagePath;
        _customTemplateLayer!.Visibility = Visibility.Visible;
        UpdateCustomPaperTemplateVisuals();
        Refresh();
    }

    internal void ClearCustomPaperTemplate()
    {
        _customTemplatePath = null;
        if (_customTemplateImage != null)
            _customTemplateImage.Source = null;
        if (_customTemplateLayer != null)
            _customTemplateLayer.Visibility = Visibility.Collapsed;
        Refresh();
    }

    internal void UpdateCustomPaperTemplateVisuals()
    {
        if (_customTemplateLayer == null || _customTemplateImage == null || _customTemplateTransform == null)
            return;
        if (string.IsNullOrEmpty(_customTemplatePath) || InPdf)
        {
            _customTemplateLayer.Visibility = Visibility.Collapsed;
            return;
        }
        _customTemplateLayer.Visibility = Visibility.Visible;
        _customTemplateTransform.ScaleX = _customTemplateTransform.ScaleY = _zoom;
        _customTemplateTransform.TranslateX = _x;
        _customTemplateTransform.TranslateY = _y;

        if (CurrentPageSize is { } page)
        {
            Canvas.SetLeft(_customTemplateImage, 0);
            Canvas.SetTop(_customTemplateImage, 0);
            _customTemplateImage.Width = page.Width;
            _customTemplateImage.Height = page.Height;
            _customTemplateImage.Stretch = Stretch.UniformToFill;
        }
        else
        {
            Canvas.SetLeft(_customTemplateImage, 0);
            Canvas.SetTop(_customTemplateImage, 0);
            _customTemplateImage.Width = _customTemplateNaturalSize.Width;
            _customTemplateImage.Height = _customTemplateNaturalSize.Height;
            _customTemplateImage.Stretch = Stretch.Uniform;
        }
    }

    private void EnsureCustomTemplateLayer()
    {
        if (_customTemplateLayer != null)
            return;
        _customTemplateTransform = new CompositeTransform();
        _customTemplateImage = new Image { Opacity = 0.85, IsHitTestVisible = false };
        _customTemplateLayer = new Canvas
        {
            IsHitTestVisible = false,
            Visibility = Visibility.Collapsed,
            RenderTransform = _customTemplateTransform,
        };
        _customTemplateLayer.Children.Add(_customTemplateImage);
        int paperIdx = _field.Children.IndexOf(_paperLayer.View);
        _field.Children.Insert(paperIdx >= 0 ? paperIdx + 1 : 0, _customTemplateLayer);
    }

    internal async Task<string?> SaveCurrentPageAsTemplateAsync()
    {
        if (!CanEdit)
            return null;

        string? saved = null;
        await Run(async () =>
        {
            Directory.CreateDirectory(CustomTemplatesFolder);
            string baseName = _path != null
                ? Path.GetFileNameWithoutExtension(_path)
                : (_sessions.Active?.DisplayName ?? "Template");
            var invalid = Path.GetInvalidFileNameChars();
            baseName = new string(baseName.Select(c => invalid.Contains(c) ? '_' : c).ToArray());
            if (string.IsNullOrWhiteSpace(baseName))
                baseName = "Template";
            string target = Path.Combine(
                CustomTemplatesFolder,
                $"{baseName}-{DateTime.Now:yyyyMMdd-HHmmss}.png"
            );
            await WritePng(target, selectedOnly: false, transparent: false, requestedScale: 1.5);
            saved = target;
            ShowToast(
                PowerUpFormat("PowerUp.TemplateSaved", "Đã lưu mẫu giấy: {0}", Path.GetFileName(target)),
                NoticeTone.Success,
                Loc.T("Common.OpenFolder"),
                () => ErrorDiagnostics.RevealFile(target),
                4200
            );
        });
        return saved;
    }

    // =========================================================================
    // 6. AUDIO SYNC UI & RECORDING / PLAYBACK PILL BAR
    // =========================================================================

    private void HandleAudioToolbarClick()
    {
        if (!CanEdit)
            return;
        if (_audioRecorder?.IsRecording == true)
        {
            StopAudioRecording();
            return;
        }
        var track = _audioTrack ?? _audioRecorder?.CurrentTrack;
        if (track?.HasAudio == true && _audioSyncButton != null)
        {
            var menu = new MenuFlyout();
            menu.Items.Add(MakeMenuItem(
                PowerUpText("PowerUp.AudioPlayAndSeek", "Phát & chạm nét vẽ để tua"),
                "\uE768",
                null,
                OpenAudioPlayerForCurrentTrack));
            menu.Items.Add(MakeMenuItem(
                PowerUpText("PowerUp.AudioRecordNew", "Ghi âm mới (ghi đè bản cũ)"),
                "\uE720",
                null,
                ToggleAudioRecording));
            menu.ShowAt(_audioSyncButton);
            return;
        }
        ToggleAudioRecording();
    }

    private void OpenAudioPlayerForCurrentTrack()
    {
        var track = _audioTrack ?? _audioRecorder?.CurrentTrack;
        if (track == null || !track.HasAudio)
        {
            ToggleAudioRecording();
            return;
        }
        try
        {
            EnsureAudioRecorder();
            string wavPath = _audioRecorder!.ResolveAudioPath(track.AudioFileName);
            if (!File.Exists(wavPath))
            {
                ShowToast(PowerUpText("PowerUp.AudioMissingFile", "Không tìm thấy tệp âm thanh đã lưu."), NoticeTone.Warning);
                return;
            }
            _audioRecorder.LoadTrack(track);
            _audioRecorder.Play(wavPath, 0);
            EnsureAudioBar();
            _audioBar!.Visibility = Visibility.Visible;
            SetAudioTapSeekMode(true);
            StartAudioUiTimer();
            UpdateAudioBarUi();
            ShowToast(PowerUpText("PowerUp.AudioTapHint", "Chạm vào bất kỳ nét viết tay nào để tua tới đúng giây lúc viết."), NoticeTone.Info);
        }
        catch (Exception ex)
        {
            ShowToast(PowerUpFormat("PowerUp.AudioError", "Lỗi phát âm thanh: {0}", ex.Message), NoticeTone.Error);
        }
    }

    internal void ToggleAudioRecording()
    {
        if (_audioRecorder?.IsRecording == true)
        {
            StopAudioRecording();
            return;
        }

        try
        {
            EnsureAudioRecorder();
            SetAudioTapSeekMode(false);
            string? stem = _path != null
                ? Path.GetFileNameWithoutExtension(_path)
                : _sessions.Active?.DisplayName;
            _audioTrack = _audioRecorder!.Start(HasPremium, stem);
            HookAudioStrokeTracking(true);
            EnsureAudioBar();
            _audioBar!.Visibility = Visibility.Visible;
            StartAudioUiTimer();
            UpdateAudioBarUi();
            ShowToast(
                HasPremium
                    ? PowerUpText("PowerUp.AudioRecStarted", "Đang ghi âm đồng bộ nét vẽ…")
                    : PowerUpText("PowerUp.AudioRecStartedFree", "Đang ghi âm đồng bộ nét vẽ (tối đa 5 phút ở bản Free)…"),
                NoticeTone.Info
            );
        }
        catch (Exception ex)
        {
            HookAudioStrokeTracking(false);
            ShowToast(
                PowerUpFormat("PowerUp.AudioError", "Không thể khởi động micro: {0}", ex.Message),
                NoticeTone.Error
            );
        }
    }

    private void StopAudioRecording()
    {
        HookAudioStrokeTracking(false);
        if (_audioRecorder == null)
            return;
        var track = _audioRecorder.Stop();
        if (track != null)
            _audioTrack = track;
        if (!InPdf)
            MarkNotebookChanged();
        UpdateAudioBarUi();
        ShowToast(
            PowerUpText("PowerUp.AudioRecStopped", "Đã lưu bản ghi âm đồng bộ nét vẽ."),
            NoticeTone.Success
        );
    }

    private void SetAudioTapSeekMode(bool enabled)
    {
        bool actual = enabled && _audioTrack?.HasAudio == true && _audioRecorder?.IsRecording != true;
        if (_audioTapSeekMode == actual)
            return;
        _audioTapSeekMode = actual;
        if (_audioTapSeekBtn != null)
            _audioTapSeekBtn.Background = actual ? _theme.ActiveChip : Brush(Colors.Transparent);
        _ink.IsHitTestVisible = _pens.ContainsKey(_tool) && !actual;
        UpdateWritingInput();
    }

    private bool TrySeekAudioAtPoint(Point screenPos)
    {
        if (_audioBar?.Visibility != Visibility.Visible || !_audioTapSeekMode || _audioRecorder?.IsRecording == true)
            return false;
        var track = _audioTrack ?? _audioRecorder?.CurrentTrack;
        if (track == null || !track.HasAudio)
            return false;

        var world = World(screenPos);
        double tol = Math.Max(14, 18 / _zoom);
        var hits = _document.Query(new RBush.Envelope(world.X - tol, world.Y - tol, world.X + tol, world.Y + tol));
        if (hits.Count == 0)
            return false;

        SpatialItem<InkStroke>? best = null;
        double bestDist = double.MaxValue;
        foreach (var item in hits)
        {
            var r = item.Value.BoundingRect;
            double cx = r.Left + r.Width / 2;
            double cy = r.Top + r.Height / 2;
            double d = Math.Pow(cx - world.X, 2) + Math.Pow(cy - world.Y, 2);
            if (d < bestDist)
            {
                bestDist = d;
                best = item;
            }
        }
        if (best == null)
            return false;

        bool sought = SeekAudioToStroke(best.Value);
        if (sought)
        {
            _searchInkBounds = best.Value.BoundingRect;
            UpdateSearchHighlight();
            _ = ClearAudioSeekHighlightLaterAsync();
        }
        return sought;
    }

    private async Task ClearAudioSeekHighlightLaterAsync()
    {
        await Task.Delay(1200);
        if (!_closing)
            _ = _window.Dispatcher.InvokeAsync(ClearSearchHighlight);
    }

    internal byte[]? GetEmbeddableAudioBytes(AudioSyncTrack? track)
    {
        if (track == null || string.IsNullOrWhiteSpace(track.AudioFileName))
            return null;
        try
        {
            EnsureAudioRecorder();
            string path = _audioRecorder!.ResolveAudioPath(track.AudioFileName);
            if (!File.Exists(path))
                return null;
            var info = new FileInfo(path);
            if (info.Length <= 0)
                return null;
            if (info.Length > FinkFile.MaxEmbeddedAudioBytes)
            {
                ShowToast(PowerUpText("PowerUp.AudioTooLargeLocal", "Bản ghi âm >25MB nên chỉ nhúng metadata vào .fink và giữ tệp âm thanh trên máy."), NoticeTone.Info);
                return null;
            }
            return File.ReadAllBytes(path);
        }
        catch
        {
            return null;
        }
    }

    internal void RestoreNotebookAudio(Notebook notebook)
    {
        if (_audioRecorder?.IsRecording == true)
            StopAudioRecording();

        _audioTrack = notebook.AudioTrack;
        SetAudioTapSeekMode(false);
        if (_audioBar != null)
            _audioBar.Visibility = Visibility.Collapsed;

        if (notebook.AudioTrack is { } track)
        {
            EnsureAudioRecorder();
            if (notebook.AudioBytes is { Length: > 0 } bytes && !string.IsNullOrWhiteSpace(track.AudioFileName))
            {
                try { _audioRecorder!.SaveAudioBytesToFolder(track.AudioFileName, bytes); }
                catch { }
            }
            _audioRecorder!.LoadTrack(track);
            if (track.HasAudio)
                ShowToast(PowerUpText("PowerUp.AudioRestored", "Sổ có bản ghi âm đồng bộ — bấm biểu tượng Mic để nghe & chạm nét tua."), NoticeTone.Info);
        }
        UpdateAudioBarUi();
    }

    internal bool SeekAudioToStroke(InkStroke stroke)
    {
        ArgumentNullException.ThrowIfNull(stroke);
        var track = _audioTrack ?? _audioRecorder?.CurrentTrack;
        if (track == null || !track.HasAudio)
        {
            ShowToast(
                PowerUpText("PowerUp.AudioNoTrack", "Chưa có bản ghi âm cho sổ hiện tại."),
                NoticeTone.Info
            );
            return false;
        }

        double? offsetMs = null;
        var pts = stroke.GetInkPoints();
        if (pts.Count > 0 && pts[0].Timestamp > 0)
            offsetMs = track.FindAudioOffsetMs(pts[0].Timestamp);
        if (offsetMs == null && stroke.StrokeStartedTime is { } started)
            offsetMs = track.FindAudioOffsetMs(started);

        if (offsetMs is not { } targetMs)
        {
            ShowToast(
                PowerUpText("PowerUp.AudioNoMatch", "Nét này không nằm trong khoảng thời gian ghi âm."),
                NoticeTone.Info
            );
            return false;
        }

        try
        {
            EnsureAudioRecorder();
            string wavPath = _audioRecorder!.ResolveAudioPath(track.AudioFileName);
            if (!File.Exists(wavPath))
            {
                ShowToast(PowerUpText("PowerUp.AudioMissingFile", "Không tìm thấy tệp âm thanh đã lưu."), NoticeTone.Warning);
                return false;
            }
            _audioRecorder.LoadTrack(track);
            _audioRecorder.Play(wavPath, targetMs);
            EnsureAudioBar();
            _audioBar!.Visibility = Visibility.Visible;
            StartAudioUiTimer();
            UpdateAudioBarUi();
            ShowToast(
                PowerUpFormat("PowerUp.AudioJumped", "Đã tua âm thanh tới {0}", FormatAudioTime(targetMs)),
                NoticeTone.Info
            );
            return true;
        }
        catch (Exception ex)
        {
            ShowToast(PowerUpFormat("PowerUp.AudioError", "Lỗi phát âm thanh: {0}", ex.Message), NoticeTone.Error);
            return false;
        }
    }

    internal void DisposeAudioSync()
    {
        HookAudioStrokeTracking(false);
        if (_audioUiTimer != null)
        {
            _audioUiTimer.Stop();
            _audioUiTimer = null;
        }
        if (_audioBar != null)
        {
            View.Children.Remove(_audioBar);
            _themedDocks.Remove(_audioBar);
            _audioBar = null;
        }
        if (_audioRecorder != null)
        {
            _audioRecorder.StateChanged -= OnAudioStateChanged;
            _audioRecorder.FreeCapReached -= OnAudioFreeCapReached;
            _audioRecorder.Dispose();
            _audioRecorder = null;
        }
    }

    private void EnsureAudioRecorder()
    {
        if (_audioRecorder != null)
            return;
        _audioRecorder = new AudioSyncRecorder();
        _audioRecorder.StateChanged += OnAudioStateChanged;
        _audioRecorder.FreeCapReached += OnAudioFreeCapReached;
    }

    private void OnAudioStateChanged(AudioRecorderState state)
    {
        _ = state;
        _ = _window.Dispatcher.InvokeAsync(UpdateAudioBarUi);
    }

    private void OnAudioFreeCapReached(AudioSyncTrack track)
    {
        _ = _window.Dispatcher.InvokeAsync(() =>
        {
            HookAudioStrokeTracking(false);
            _audioTrack = track;
            UpdateAudioBarUi();
            ShowToast(
                PowerUpText("PowerUp.AudioFreeCap", "Đã đạt giới hạn 5 phút ghi âm bản Free. Nâng cấp Premium để ghi không giới hạn."),
                NoticeTone.Premium,
                Loc.T("Dialog.UpgradePremium"),
                () => ShowPremium(PowerUpText("PowerUp.AudioSyncTitle", "Ghi âm đồng bộ nét vẽ")),
                5500
            );
        });
    }

    private void HookAudioStrokeTracking(bool enable)
    {
        if (_audioHookedDocument != null)
        {
            _audioHookedDocument.Changed -= OnAudioDocumentChanged;
            _audioHookedDocument = null;
        }
        _audioHookedDocument = null;
        if (!enable)
            return;

        _audioHookedDocument = _document;
        _audioLastAnchoredOrder = _document.All.Select(i => i.Order).DefaultIfEmpty(0).Max();
        _document.Changed += OnAudioDocumentChanged;
    }

    private void RehookAudioTrackingIfRecording()
    {
        if (_audioRecorder?.IsRecording == true)
            HookAudioStrokeTracking(true);
    }

    private void OnAudioDocumentChanged(RBush.Envelope _)
    {
        if (_audioRecorder is not { IsRecording: true } recorder)
            return;
        foreach (var item in _document.All)
        {
            if (item.Order <= _audioLastAnchoredOrder)
                continue;
            _audioLastAnchoredOrder = item.Order;
            var pts = item.Value.GetInkPoints();
            ulong ts = pts.Count > 0 && pts[0].Timestamp > 0
                ? pts[0].Timestamp
                : (ulong)DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() * 1000UL;
            recorder.RecordStrokeTimestamp(ts);
        }
    }

    private void StartAudioUiTimer()
    {
        if (_audioUiTimer == null)
        {
            _audioUiTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
            _audioUiTimer.Tick += (_, _) => UpdateAudioBarUi();
        }
        if (!_audioUiTimer.IsEnabled)
            _audioUiTimer.Start();
    }

    private void EnsureAudioBar()
    {
        if (_audioBar != null)
            return;

        _audioStatusDot = new Ellipse
        {
            Width = 10,
            Height = 10,
            Fill = Brush(Color.FromArgb(255, 218, 59, 50)),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(4, 0, 2, 0),
        };
        _audioTimeText = new TextBlock
        {
            Text = "00:00",
            FontSize = 12.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = _theme.TextPrimary,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(2, 0, 4, 0),
        };
        _audioCapBadge = new TextBlock
        {
            Text = "/ 05:00",
            FontSize = 11,
            Foreground = _theme.TextSecondary,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 6, 0),
        };

        _audioPlayPauseBtn = Button(PowerUpText("PowerUp.AudioPause", "Tạm dừng / Phát"), "\uE769", () =>
        {
            if (_audioRecorder == null)
                return;
            switch (_audioRecorder.State)
            {
                case AudioRecorderState.Recording:
                case AudioRecorderState.Playing:
                    _audioRecorder.Pause();
                    break;
                case AudioRecorderState.RecordingPaused:
                case AudioRecorderState.PlaybackPaused:
                    _audioRecorder.Resume();
                    break;
                case AudioRecorderState.Idle:
                    if (_audioTrack?.HasAudio == true)
                    {
                        try { _audioRecorder.Play(_audioRecorder.ResolveAudioPath(_audioTrack.AudioFileName), 0); }
                        catch (Exception ex) { ShowToast(ex.Message, NoticeTone.Error); }
                    }
                    break;
            }
            UpdateAudioBarUi();
        });

        _audioStopBtn = Button(PowerUpText("PowerUp.AudioStop", "Dừng ghi âm"), "\uE71A", () =>
        {
            if (_audioRecorder?.IsRecording == true)
                StopAudioRecording();
            else
                _audioRecorder?.Stop();
            UpdateAudioBarUi();
        });

        _audioSeekBackBtn = Button("-10s", "\uE892", () =>
        {
            if (_audioRecorder == null || _audioRecorder.IsRecording)
                return;
            _audioRecorder.Seek(Math.Max(0, _audioRecorder.GetPositionMs() - 10_000));
            UpdateAudioBarUi();
        });

        _audioSeekForwardBtn = Button("+10s", "\uE893", () =>
        {
            if (_audioRecorder == null || _audioRecorder.IsRecording)
                return;
            _audioRecorder.Seek(_audioRecorder.GetPositionMs() + 10_000);
            UpdateAudioBarUi();
        });

        _audioTapSeekBtn = Button(PowerUpText("PowerUp.AudioTapSeekTip", "Chạm nét để tua âm thanh"), "\uE7C9", () =>
        {
            SetAudioTapSeekMode(!_audioTapSeekMode);
            if (_audioTapSeekMode)
                ShowToast(PowerUpText("PowerUp.AudioTapHint", "Chạm vào bất kỳ nét viết tay nào để tua tới đúng giây lúc viết."), NoticeTone.Info);
        });

        var closeBtn = Button(Loc.T("Common.Close"), "\uE8BB", () =>
        {
            if (_audioRecorder?.IsRecording == true)
                StopAudioRecording();
            else
                _audioRecorder?.Stop();
            SetAudioTapSeekMode(false);
            _audioUiTimer?.Stop();
            if (_audioBar != null)
                _audioBar.Visibility = Visibility.Collapsed;
        });

        var row = Row();
        row.Children.Add(_audioStatusDot);
        row.Children.Add(_audioTimeText);
        row.Children.Add(_audioCapBadge);
        row.Children.Add(_audioSeekBackBtn);
        row.Children.Add(_audioPlayPauseBtn);
        row.Children.Add(_audioSeekForwardBtn);
        row.Children.Add(_audioTapSeekBtn);
        row.Children.Add(_audioStopBtn);
        row.Children.Add(closeBtn);

        _audioBar = Dock(
            row,
            HorizontalAlignment.Center,
            VerticalAlignment.Bottom,
            new Thickness(12, 0, 12, 62)
        );
        _audioBar.Visibility = Visibility.Collapsed;
        Canvas.SetZIndex(_audioBar, 18);
        View.Children.Add(_audioBar);
    }

    private void UpdateAudioBarUi()
    {
        if (_audioBar == null || _audioRecorder == null || _audioTimeText == null || _audioStatusDot == null)
            return;

        var state = _audioRecorder.State;
        double posMs = _audioRecorder.GetPositionMs();
        double durMs = _audioRecorder.GetDurationMs();
        _audioTimeText.Text = FormatAudioTime(posMs);

        bool rec = _audioRecorder.IsRecording;
        if (_audioCapBadge != null)
        {
            if (rec)
            {
                _audioCapBadge.Text = HasPremium ? "REC" : "/ 05:00 Free";
                _audioCapBadge.Visibility = Visibility.Visible;
            }
            else if (durMs > 0)
            {
                _audioCapBadge.Text = "/ " + FormatAudioTime(durMs);
                _audioCapBadge.Visibility = Visibility.Visible;
            }
            else
            {
                _audioCapBadge.Visibility = Visibility.Collapsed;
            }
        }

        _audioStatusDot.Fill = state switch
        {
            AudioRecorderState.Recording => Brush(Color.FromArgb(255, 224, 52, 46)),
            AudioRecorderState.RecordingPaused => Brush(Color.FromArgb(255, 214, 138, 28)),
            AudioRecorderState.Playing => Brush(Color.FromArgb(255, 0, 148, 128)),
            _ => Brush(Color.FromArgb(255, 130, 142, 148)),
        };

        if (_audioPlayPauseBtn != null)
        {
            bool showPause = state is AudioRecorderState.Recording or AudioRecorderState.Playing;
            _audioPlayPauseBtn.Content = new FontIcon
            {
                Glyph = showPause ? "\uE769" : "\uE768",
                FontSize = 15,
                FontFamily = new FontFamily("Segoe MDL2 Assets"),
            };
        }
        if (_audioSeekBackBtn != null)
            _audioSeekBackBtn.Visibility = rec ? Visibility.Collapsed : Visibility.Visible;
        if (_audioSeekForwardBtn != null)
            _audioSeekForwardBtn.Visibility = rec ? Visibility.Collapsed : Visibility.Visible;
        if (_audioTapSeekBtn != null)
        {
            _audioTapSeekBtn.Visibility = !rec && _audioTrack?.HasAudio == true ? Visibility.Visible : Visibility.Collapsed;
            _audioTapSeekBtn.Background = _audioTapSeekMode ? _theme.ActiveChip : Brush(Colors.Transparent);
        }
        if (_audioStopBtn != null)
            _audioStopBtn.IsEnabled = state != AudioRecorderState.Idle;
        RefreshRightSidebarVisuals();
    }

    private CloudSyncService? _cloudSync;

    private static string FormatAudioTime(double ms)
    {
        var ts = TimeSpan.FromMilliseconds(Math.Max(0, ms));
        return ts.TotalHours >= 1
            ? $"{(int)ts.TotalHours:00}:{ts.Minutes:00}:{ts.Seconds:00}"
            : $"{ts.Minutes:00}:{ts.Seconds:00}";
    }

    // =========================================================================
    // 7. CLOUD SYNC SETTINGS HOOK (Settings Tab 2)
    // =========================================================================

    partial void AppendCloudStorageSection(StackPanel host)
    {
        var cloudSync = _cloudSync ??= new CloudSyncService();

        host.Children.Add(new TextBlock
        {
            Text = PowerUpText("Cloud.SectionHeader", "Đồng bộ Cloud (OneDrive & Google Drive)"),
            FontSize = 14,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 8, 0, 2),
        });
        host.Children.Add(new TextBlock
        {
            Text = PowerUpText(
                "Cloud.SectionDesc",
                "Kết nối tùy chọn theo thư mục riêng của ứng dụng (OneDrive: Files.ReadWrite.AppFolder · Google Drive: drive.file). Không lưu khóa bí mật vào tệp .fink."
            ),
            FontSize = 12,
            Foreground = _theme.TextSecondary,
            TextWrapping = TextWrapping.Wrap,
        });

        host.Children.Add(BuildCloudProviderCard(cloudSync, CloudProviderKind.OneDrive, "OneDrive", CloudSyncService.OneDriveScope));
        host.Children.Add(BuildCloudProviderCard(cloudSync, CloudProviderKind.GoogleDrive, "Google Drive", CloudSyncService.GoogleDriveScope));

        var syncStatusText = new TextBlock
        {
            FontSize = 12,
            Foreground = _theme.TextSecondary,
            TextWrapping = TextWrapping.Wrap,
            Visibility = Visibility.Collapsed,
        };

        var syncNowBtn = new Button
        {
            Content = PowerUpText("Cloud.SyncNow", "Đồng bộ sổ hiện tại ngay"),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(12, 6, 12, 6),
            MinHeight = 34,
            Background = Brush(Color.FromArgb(255, 0, 115, 104)),
            Foreground = Brush(Colors.White),
        };
        AutomationProperties.SetName(syncNowBtn, PowerUpText("Cloud.SyncNow", "Đồng bộ sổ hiện tại ngay"));

        syncNowBtn.Click += async (_, _) =>
        {
            if (!HasPremium)
            {
                syncStatusText.Text = PowerUpText(
                    "Cloud.PremiumRequired",
                    "Đồng bộ OneDrive & Google Drive cần FluentInk Premium."
                );
                syncStatusText.Visibility = Visibility.Visible;
                ShowToast(syncStatusText.Text, NoticeTone.Premium);
                return;
            }
            if (!cloudSync.Settings.OneDrive.Enabled && !cloudSync.Settings.GoogleDrive.Enabled)
            {
                syncStatusText.Text = PowerUpText("Cloud.EnableOneFirst", "Hãy bật ít nhất một dịch vụ Cloud ở trên.");
                syncStatusText.Visibility = Visibility.Visible;
                return;
            }

            syncNowBtn.IsEnabled = false;
            try
            {
                string? sourcePath = _path;
                string? tempExport = null;
                if (string.IsNullOrWhiteSpace(sourcePath) || !File.Exists(sourcePath))
                {
                    string stem = _sessions.Active?.DisplayName ?? "FluentInk-Notebook";
                    var invalid = Path.GetInvalidFileNameChars();
                    stem = new string(stem.Select(c => invalid.Contains(c) ? '_' : c).ToArray());
                    if (string.IsNullOrWhiteSpace(stem))
                        stem = "FluentInk-Notebook";
                    tempExport = Path.Combine(Path.GetTempPath(), $"{stem}.fink");
                    await SaveNotebookSnapshotOnly(tempExport, _notebookProtection);
                    sourcePath = tempExport;
                }

                try
                {
                    var results = await cloudSync.SyncToAllEnabledAsync(sourcePath);
                    syncStatusText.Text = string.Join("\n", results.Select(r =>
                        r.Success ? $"✓ {r.Message}" : $"✕ {r.Provider}: {r.Message}"));
                    syncStatusText.Visibility = Visibility.Visible;
                    bool allOk = results.Count > 0 && results.All(r => r.Success);
                    ShowToast(
                        allOk
                            ? PowerUpText("Cloud.SyncSuccess", "Đã đồng bộ sổ lên Cloud thành công.")
                            : PowerUpText("Cloud.SyncPartial", "Đồng bộ Cloud hoàn tất có cảnh báo."),
                        allOk ? NoticeTone.Success : NoticeTone.Warning
                    );
                }
                finally
                {
                    if (tempExport != null && File.Exists(tempExport))
                        try { File.Delete(tempExport); } catch { }
                }
            }
            catch (Exception ex)
            {
                syncStatusText.Text = ex.Message;
                syncStatusText.Visibility = Visibility.Visible;
            }
            finally
            {
                syncNowBtn.IsEnabled = true;
            }
        };

        var actionPanel = new StackPanel { Spacing = 6, Margin = new Thickness(0, 4, 0, 0) };
        actionPanel.Children.Add(syncNowBtn);
        actionPanel.Children.Add(syncStatusText);
        host.Children.Add(actionPanel);
    }

    private Border BuildCloudProviderCard(CloudSyncService cloudSync, CloudProviderKind provider, string title, string scope)
    {
        var cfg = cloudSync.GetConfig(provider);

        var folderText = new TextBlock
        {
            FontSize = 11.5,
            Foreground = _theme.TextSecondary,
            TextWrapping = TextWrapping.Wrap,
        };
        var lastSyncText = new TextBlock
        {
            FontSize = 11,
            Foreground = _theme.TextSecondary,
            TextWrapping = TextWrapping.Wrap,
        };

        void RefreshCardStatus()
        {
            var current = cloudSync.GetConfig(provider);
            var target = cloudSync.ResolveTargetFolder(provider);
            folderText.Text = string.IsNullOrWhiteSpace(target)
                ? PowerUpText("Cloud.FolderNotDetected", "Chưa phát hiện thư mục đồng bộ cục bộ. Chọn thư mục thủ công.")
                : PowerUpFormat("Cloud.FolderPath", "Thư mục đích: {0}", target);

            if (!string.IsNullOrWhiteSpace(current.LastError))
                lastSyncText.Text = $"⚠ {current.LastError}";
            else if (current.LastSyncedUtc is { } synced)
                lastSyncText.Text = PowerUpFormat("Cloud.LastSync", "Đồng bộ gần nhất: {0:dd/MM/yyyy HH:mm}", synced.ToLocalTime());
            else
                lastSyncText.Text = PowerUpFormat("Cloud.ScopeLabel", "Phạm vi quyền: {0}", scope);
        }

        var toggle = new ToggleSwitch
        {
            Header = title,
            IsOn = cfg.Enabled,
            OnContent = PowerUpText("Common.On", "Bật"),
            OffContent = PowerUpText("Common.Off", "Tắt"),
        };
        toggle.Toggled += (_, _) =>
        {
            if (toggle.IsOn && !HasPremium)
            {
                toggle.IsOn = false;
                ShowToast(
                    PowerUpText("Cloud.PremiumRequired", "Đồng bộ OneDrive & Google Drive cần FluentInk Premium."),
                    NoticeTone.Premium
                );
                return;
            }
            cloudSync.SetEnabled(provider, toggle.IsOn);
            RefreshCardStatus();
        };

        var pickFolderBtn = new Button
        {
            Content = PowerUpText("Cloud.ChooseFolder", "Chọn thư mục…"),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(10, 4, 10, 4),
            MinHeight = 28,
        };
        pickFolderBtn.Click += (_, _) =>
        {
            var dialog = new OpenFolderDialog
            {
                Title = PowerUpFormat("Cloud.ChooseFolderFor", "Chọn thư mục đồng bộ {0}", title),
            };
            if (dialog.ShowDialog(_window) == true && !string.IsNullOrWhiteSpace(dialog.FolderName))
            {
                cloudSync.SetCustomFolder(provider, dialog.FolderName);
                RefreshCardStatus();
            }
        };

        RefreshCardStatus();

        var body = new StackPanel { Spacing = 5 };
        body.Children.Add(toggle);
        body.Children.Add(folderText);
        body.Children.Add(lastSyncText);
        body.Children.Add(pickFolderBtn);

        Color accent = provider == CloudProviderKind.OneDrive
            ? Color.FromArgb(255, 0, 120, 212)
            : Color.FromArgb(255, 28, 152, 92);
        return DialogSectionCard(body, accent);
    }
}
