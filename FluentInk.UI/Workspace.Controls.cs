using System.Numerics;
using Windows.Foundation;
using Windows.UI;
using Windows.UI.Input.Inking;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Automation;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;
using W = System.Windows;

namespace FluentInk.UI;

internal sealed partial class Workspace
{
    private readonly W.Window _window;
    private Button? _grip;
    private StackPanel? _caption;
    private readonly PaperLayer _paperLayer = new();
    private Paper _paper = Paper.Dots;
    private readonly Button _redo = new(),
        _percent = new(),
        _page = new();
    private readonly SolidColorBrush _desktopPaper = Brush(Colors.White),
        _sheet = Brush(Colors.White);
    private readonly RectangleGeometry _pageClip = new();
    private readonly CompositeTransform _wetTransform = new();
    private (bool A4, Paper Paper)? _painted;
    private int _shownPercent = -1;
    private bool _a4,
        _auto = true;
    private const double PageWidth = 210 * 96 / 25.4,
        PageHeight = 297 * 96 / 25.4;
    private static readonly Color[] Palette =
    [
        Color.FromArgb(255, 30, 43, 48),
        Colors.RoyalBlue,
        Colors.Crimson,
        Colors.SeaGreen,
        Colors.Gold,
    ];
    private readonly Dictionary<Tool, (Color Color, int Width)> _pens = new()
    {
        [Tool.Pen] = (Palette[0], 1),
        [Tool.Fountain] = (Palette[1], 1),
        [Tool.Marker] = (Colors.Gold, 1),
    };
    private bool CanEdit => !Presenting && CanNavigate;
    private bool CanNavigate =>
        !_wet
        && !_zoomWriting
        && _templatePointer == null
        && _eraser == null
        && !RulerIsActive
        && !_busy
        && _penErasePointer == null
        && _selectionPointer == null
        && _presentationPointer == null
        && _presentationPan == null;

    private void AddEditorControl(UIElement control)
    {
        _editorControls.Add(control);
        View.Children.Add(control);
    }

    private static Button Button(string label, string? glyph, Action act)
    {
        var b = new Button();
        Configure(b, label, glyph);
        b.Click += (_, _) => act();
        return b;
    }

    private static void Configure(Button b, string label, string? glyph = null)
    {
        b.Content =
            glyph == null
                ? label
                : new FontIcon
                {
                    Glyph = glyph,
                    FontSize = 17,
                    FontFamily = new FontFamily("Segoe MDL2 Assets"),
                };
        b.Background = Brush(Colors.Transparent);
        b.BorderThickness = new Thickness(0);
        b.CornerRadius = new CornerRadius(6);
        b.MinHeight = 32;
        b.Padding = new Thickness(9, 4, 9, 4);
        AutomationProperties.SetName(b, label);
        ToolTipService.SetToolTip(b, label);
    }

    private static StackPanel Row() => new() { Orientation = Orientation.Horizontal, Spacing = 2 };

    private static Border Dock(
        UIElement child,
        HorizontalAlignment h,
        VerticalAlignment v,
        Thickness margin
    ) =>
        new()
        {
            Child = child,
            HorizontalAlignment = h,
            VerticalAlignment = v,
            Margin = margin,
            Padding = new Thickness(4),
            CornerRadius = new CornerRadius(12),
            Background = Brush(Color.FromArgb(248, 248, 250, 250)),
            BorderBrush = Brush(Color.FromArgb(255, 203, 212, 214)),
            BorderThickness = new Thickness(1),
        };

    private void BuildControls()
    {
        var grip = Button("FluentInk", null, () => { });
        _grip = grip;
        grip.HorizontalAlignment = HorizontalAlignment.Left;
        grip.VerticalAlignment = VerticalAlignment.Top;
        grip.Margin = new Thickness(8, 3, 0, 0);
        AutomationProperties.SetName(grip, "Kéo cửa sổ");
        grip.AddHandler(
            UIElement.PointerPressedEvent,
            new Windows.UI.Xaml.Input.PointerEventHandler(
                (_, e) =>
                {
                    if (e.GetCurrentPoint(grip).Properties.IsLeftButtonPressed)
                    {
                        NativeDrag();
                        e.Handled = true;
                    }
                }
            ),
            true
        );
        AddEditorControl(grip);
        var caption = Row();
        _caption = caption;
        caption.HorizontalAlignment = HorizontalAlignment.Right;
        caption.VerticalAlignment = VerticalAlignment.Top;
        caption.Children.Add(
            Button("Thu nhỏ", "\uE921", () => W.SystemCommands.MinimizeWindow(_window))
        );
        caption.Children.Add(Button("Phóng to / Khôi phục", "\uE922", () =>
            {
                if (_window.WindowState == W.WindowState.Maximized)
                    W.SystemCommands.RestoreWindow(_window);
                else
                    W.SystemCommands.MaximizeWindow(_window);
            }));
        caption.Children.Add(Button("Đóng", "\uE8BB", _window.Close));
        AddEditorControl(caption);
        var row = Row();
        var file = Button("Tệp", "\uE8B7", () => { });
        file.Click += (_, _) =>
            ShowMenu(
                file,
                InPdf
                    ?
                    [
                        ("Thư viện    Ctrl+L", ShowLibrary),
                        ("Khung viết phóng to", ToggleWritingZoom),
                        ("Lớp mực…    Ctrl+Shift+L", ShowInkLayers),
                        ("Thư viện hình mẫu…    Ctrl+Shift+G", ShowTemplates),
                        ("Lịch sử phiên bản…", ShowCurrentHistory),
                        ("Bảo vệ bằng PIN…", ProtectDocument),
                        ("Mở…    Ctrl+O", OpenFile),
                        ("Lưu dự án .fink    Ctrl+S", SaveFile),
                        ("Lưu dự án thành…", SaveFileAs),
                        ("Xuất PDF…", ExportPdf),
                        ("Xuất tóm tắt chú thích…", ExportPdfSummary),
                        ("Xuất PNG…", ExportPng),
                        ("Chèn trang A4 sau trang này", InsertPdfPage),
                        ("Trình chiếu    F5", TogglePresentation),
                        ("Cài đặt bút…", ShowPenSettings),
                        ("Premium / Khôi phục giao dịch", () => ShowPremium()),
                        ("Đóng PDF", ClosePdf),
                    ]
                    :
                    [
                        ("Thư viện    Ctrl+L", ShowLibrary),
                        ("Khung viết phóng to", ToggleWritingZoom),
                        ("Lớp mực…    Ctrl+Shift+L", ShowInkLayers),
                        ("Thư viện hình mẫu…    Ctrl+Shift+G", ShowTemplates),
                        ("Lịch sử phiên bản…", ShowCurrentHistory),
                        ("Bảo vệ bằng PIN…", ProtectDocument),
                        ("Mở sổ hoặc PDF…    Ctrl+O", OpenFile),
                        ("Lưu    Ctrl+S", SaveFile),
                        ("Lưu thành…", () => SaveFileAs()),
                        ("Xuất PNG…", ExportPng),
                        ("Trình chiếu    F5", TogglePresentation),
                        ("Cài đặt bút…", ShowPenSettings),
                        ("Premium / Khôi phục giao dịch", () => ShowPremium()),
                    ]
            );
        row.Children.Add(file);
        row.Children.Add(Button("Tìm chữ viết tay (Ctrl+F)", "\uE721", ShowHandwritingSearch));
        foreach (
            var (tool, label, glyph) in new[]
            {
                (Tool.Pen, "Bút bi", "\uEDFB"),
                (Tool.Fountain, "Bút máy", "\uE70F"),
                (Tool.Marker, "Dạ quang", "\uE7E6"),
                (Tool.Eraser, "Tẩy cả nét", "\uE75C"),
                (Tool.SegmentEraser, "Tẩy theo đoạn", "\uE894"),
                (Tool.Lasso, "Lasso", "\uEF20"),
            }
        )
        {
            var button = Button(label, glyph, () => { });
            button.Click += (_, _) =>
            {
                if (!CanEdit)
                    return;
                if (_tool == tool && _pens.ContainsKey(tool))
                    PenFlyout(button, tool);
                else
                    Select(tool);
            };
            row.Children.Add(button);
            _tools.Add(tool, button);
        }
        Configure(_undo, "Hoàn tác", "\uE7A7");
        Configure(_redo, "Làm lại", "\uE7A6");
        _undo.Click += (_, _) => History(false);
        _redo.Click += (_, _) => History(true);
        _redo.IsEnabled = false;
        row.Children.Add(_undo);
        row.Children.Add(_redo);
        var paper = Button("Mẫu giấy", "\uE809", () => { });
        _paperPicker = paper;
        paper.Click += (_, _) =>
            ShowMenu(
                paper,
                Enum.GetValues<Paper>()
                    .Select(p => (p switch
                    {
                        Paper.White => "Trắng",
                        Paper.Dots => "Chấm bi",
                        Paper.Ruled => "Kẻ ngang",
                        Paper.Grid => "Caro",
                        Paper.Oled => "Bảng đen OLED",
                        Paper.SchoolGrid => "Vở ô li",
                        Paper.SchoolRuled => "Kẻ ngang 4 ô li",
                        Paper.HandwritingPractice => "Tập viết",
                        Paper.GradingBook => "Sổ chấm bài",
                        _ => p.ToString(),
                    }, (Action)(() => SetPaper(p))))
                    .ToArray()
            );
        row.Children.Add(paper);
        var auto = Button("Tự cuộn", "\uE72A", () => { });
        void AutoState()
        {
            auto.Background = Brush(
                _auto ? Color.FromArgb(255, 216, 236, 230) : Colors.Transparent
            );
            ToolTipService.SetToolTip(auto, _auto ? "Tự cuộn đang bật" : "Tự cuộn đang tắt");
        }
        auto.Click += (_, _) =>
        {
            _auto = !_auto;
            AutoState();
        };
        AutoState();
        row.Children.Add(auto);
        _rulerButton = Button("Thước ảo", "\uECC6", ToggleRuler);
        ToolTipService.SetToolTip(
            _rulerButton,
            "Thước ảo · Lăn bánh xe hoặc kéo đầu thước để xoay"
        );
        row.Children.Add(_rulerButton);
        AddEditorControl(
            Dock(row, HorizontalAlignment.Center, VerticalAlignment.Top, new Thickness(0, 38, 0, 0))
        );
        var status = Row();
        Configure(_percent, "100%");
        Configure(_page, "Vô tận");
        _percent.Click += (_, _) =>
        {
            if (CanEdit)
            {
                if (InPdf)
                    FitPdf();
                else
                    Zoom(new Point(_field.ActualWidth / 2, _field.ActualHeight / 2), 1 / _zoom);
                Refresh();
            }
        };
        _page.Click += (_, _) =>
        {
            if (CanEdit)
            {
                _a4 = !_a4;
                MarkNotebookChanged();
                ClearSelection();
                Refresh();
            }
        };
        status.Children.Add(_page);
        status.Children.Add(_percent);
        BuildFrameControls(status);
        AddEditorControl(
            Dock(status, HorizontalAlignment.Right, VerticalAlignment.Bottom, new Thickness(12))
        );
        _field.Children.Add(_selectionOverlay);
        BuildHandwritingSearch();
        BuildPdfNavigation();
    }

    private static void ShowMenu(Button anchor, (string Label, Action Action)[] options)
    {
        var menu = new MenuFlyout();
        foreach (var (label, action) in options)
        {
            var item = new MenuFlyoutItem { Text = label };
            item.Click += (_, _) => action();
            menu.Items.Add(item);
        }
        menu.ShowAt(anchor);
    }

    private void PenFlyout(Button anchor, Tool tool)
    {
        var flyout = new Flyout();
        var panel = new StackPanel { Spacing = 6 };
        var colors = Row();
        var sizes = Row();
        foreach (var color in Palette)
        {
            var b = Button(color.ToString(), null, () =>
            {
                _pens[tool] = (color, _pens[tool].Width);
                Select(tool);
                flyout.Hide();
            });
            b.Content = "●";
            b.Foreground = Brush(color);
            colors.Children.Add(b);
        }
        foreach (var (name, index) in new[] { ("Mảnh", 0), ("Vừa", 1), ("Đậm", 2) })
            sizes.Children.Add(Button(name, null, () =>
                {
                    _pens[tool] = (_pens[tool].Color, index);
                    Select(tool);
                    flyout.Hide();
                }));
        panel.Children.Add(colors);
        panel.Children.Add(sizes);
        flyout.Content = panel;
        flyout.ShowAt(anchor);
    }

    private void Select(Tool tool)
    {
        CancelTemplate();
        if (tool != Tool.Lasso)
            ClearSelection();
        _tool = tool;
        foreach (var (kind, b) in _tools)
            b.Background = Brush(
                kind == tool ? Color.FromArgb(255, 178, 220, 209) : Colors.Transparent
            );
        bool writes = _pens.TryGetValue(tool, out var preset);
        _ink.IsHitTestVisible = writes;
        UpdateWritingInput();
        UpdateRuler();
        if (!writes)
            return;
        bool marker = tool == Tool.Marker,
            fountain = tool == Tool.Fountain;
        double width = new[] { 1.5, 3, 5.5 }[preset.Width];
        var color = preset.Color;
        if (_paper == Paper.Oled && color == Palette[0])
            color = Colors.White;
        var attributes = new InkDrawingAttributes
            {
                Color = color,
                Size =
                    marker ? new Size(6 * width, 3 * width)
                    : fountain ? new Size(2 * width, .65 * width)
                    : new Size(width, width),
                DrawAsHighlighter = marker,
                IgnorePressure = marker,
                PenTip = marker ? PenTipShape.Rectangle : PenTipShape.Circle,
                PenTipTransform = fountain ? Matrix3x2.CreateRotation(-0.6f) : Matrix3x2.Identity,
            };
        _ink.InkPresenter.UpdateDefaultDrawingAttributes(attributes);
        _zoomInk?.InkPresenter.UpdateDefaultDrawingAttributes(attributes);
    }

    private void History(bool redo)
    {
        if (!CanEdit)
            return;
        ClearSelection();
        if (redo)
            _document.Redo();
        else
            _document.Undo();
        Refresh();
    }

    private void SetPaper(Paper paper)
    {
        if (!CanEdit || InPdf)
            return;
        if (paper == Paper.Oled && !RequirePremium("Giấy OLED"))
            return;
        _paper = paper;
        MarkNotebookChanged();
        Select(_tool);
        Refresh();
    }

    private void UpdatePaper(double w, double h)
    {
        var pageSize = CurrentPageSize;
        if (pageSize is { } size)
        {
            static double Limit(double offset, double viewport, double page) =>
                page <= viewport ? (viewport - page) / 2 : Math.Clamp(offset, viewport - page, 0);
            _x = Limit(_x, w, size.Width * _zoom);
            _y = Limit(_y, h, size.Height * _zoom);
            _pageClip.Rect = new Rect(_x, _y, size.Width * _zoom, size.Height * _zoom);
            _field.Clip = _pageClip;
            if (InPdf)
            {
                Canvas.SetLeft(_pdfImage, _x);
                Canvas.SetTop(_pdfImage, _y);
                _pdfImage.Width = size.Width * _zoom;
                _pdfImage.Height = size.Height * _zoom;
            }
        }
        else if (ActivePresentationFrame is { } frame)
        {
            var origin = Screen(new Point(frame.X, frame.Y));
            _pageClip.Rect = new Rect(
                origin.X,
                origin.Y,
                frame.Width * _zoom,
                frame.Height * _zoom
            );
            _field.Clip = _pageClip;
        }
        else
            _field.Clip = null;
        bool paged = pageSize.HasValue || ActivePresentationFrame != null;
        if (_painted != (paged, _paper))
        {
            var captionTheme = _paper == Paper.Oled ? ElementTheme.Dark : ElementTheme.Light;
            if (_grip != null)
                _grip.RequestedTheme = captionTheme;
            if (_caption != null)
                _caption.RequestedTheme = captionTheme;
            _desktopPaper.Color = paged ? Color.FromArgb(255, 217, 222, 225) : Colors.White;
            _sheet.Color = _paper == Paper.Oled ? Colors.Black : Colors.White;
            View.Background = _desktopPaper;
            _field.Background = _sheet;
            _page.Content = _a4 ? "A4" : "Vô tận";
            _painted = (paged, _paper);
        }

        _paperLayer.Update(_paper, _zoom, _x, _y, w, h);
        int pct = (int)Math.Round(100 * _zoom);
        if (_shownPercent != pct)
        {
            _percent.Content = $"{pct}%";
            _shownPercent = pct;
        }
    }
}
