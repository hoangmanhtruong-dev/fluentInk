using System.Globalization;
using System.IO;
using System.Numerics;
using FluentInk.Core;
using FluentInk.InkEngine;
using FluentInk.UI.Services;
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
    private TextBlock? _brandTitle;
    private StackPanel? _caption;
    private readonly PaperLayer _paperLayer = new();
    private Paper _paper = Paper.Grid;
    private BoardColor _boardColor = BoardColor.ChalkGreen;
    private BoardColor EffectiveBoardColor =>
        InPdf ? BoardColor.White : (_paper == Paper.Oled ? BoardColor.OledBlack : _boardColor);
    private bool IsDarkBoard => BoardColorInfo.IsDark(EffectiveBoardColor);
    private readonly Button _redo = new(),
        _percent = new(),
        _page = new();
    private Button? _maximizeButton, _fileButton, _searchButton, _insertButton, _layersButton, _shapesButton, _autoButton, _zoomBoxButton, _clearPageButton, _focusCollapseButton, _focusRestoreButton, _eyedropperButton, _spaceToolButton, _audioSyncButton, _aiChatButton;
    private readonly Dictionary<Tool, Border> _penColorBars = [];
    private Border? _toolbarDock, _focusRestoreDock, _captionDock;
    private bool _toolbarCollapsed;
    private readonly Button[] _quickColorButtons = new Button[7];
    private readonly SolidColorBrush _desktopPaper = Brush(Colors.White),
        _sheet = Brush(Colors.White);
    private readonly RectangleGeometry _pageClip = new();
    private readonly CompositeTransform _wetTransform = new();
    private readonly List<Border> _themedDocks = [];
    private (bool Paged, Paper Paper, BoardColor Board, bool Dark)? _painted;
    private int _shownPercent = -1;
    private bool _a4,
        _auto = true;
    private const double PageWidth = 210 * 96 / 25.4,
        PageHeight = 297 * 96 / 25.4;
    private static readonly Color PencilDefaultColor = Color.FromArgb(255, 72, 84, 96);
    private static readonly Color DarkPencilColor = Color.FromArgb(255, 210, 220, 226);
    private static readonly Color[] Palette =
    [
        Color.FromArgb(255, 30, 43, 48),
        Colors.RoyalBlue,
        Colors.Crimson,
        Colors.SeaGreen,
        Colors.Gold,
        Color.FromArgb(255, 142, 68, 173),
        Color.FromArgb(255, 230, 126, 34),
    ];
    private static readonly Color[] DarkPalette =
    [
        Color.FromArgb(255, 248, 250, 252), // Chalk White
        Color.FromArgb(255, 92, 200, 255),  // Sky Blue
        Color.FromArgb(255, 255, 107, 122), // Coral Red
        Color.FromArgb(255, 110, 231, 160), // Mint Green
        Color.FromArgb(255, 255, 224, 102), // Bright Yellow
        Color.FromArgb(255, 201, 150, 255), // Lavender Purple
        Color.FromArgb(255, 255, 169, 82),  // Warm Orange
    ];
    private readonly Dictionary<Tool, (Color Color, double Width)> _pens = new()
    {
        [Tool.Pen] = (Palette[0], 2.5),
        [Tool.Fountain] = (Palette[1], 2.5),
        [Tool.Pencil] = (PencilDefaultColor, 2.8),
        [Tool.Marker] = (Palette[4], 4.0),
    };

    private Color SwatchColor(int index) =>
        IsDarkBoard ? DarkPalette[index] : Palette[index];

    private Color ResolveDisplayColor(Color color)
    {
        if (!IsDarkBoard)
            return color;
        for (int i = 0; i < Palette.Length; i++)
        {
            if (color == Palette[i])
                return DarkPalette[i];
        }
        return color == PencilDefaultColor ? DarkPencilColor : color;
    }

    private BoardColor GetConfiguredDefaultBoard()
    {
        if (_settings != null && Enum.TryParse<BoardColor>(_settings.Data.DefaultBoardColor, out var board) && Enum.IsDefined(board))
            return board;
        return BoardColor.ChalkGreen;
    }

    private Paper GetConfiguredDefaultPaper()
    {
        if (_settings != null && Enum.TryParse<Paper>(_settings.Data.DefaultPaper, out var paper) && Enum.IsDefined(paper))
            return paper;
        return Paper.Grid;
    }

    private PageFormat GetConfiguredDefaultPageFormat()
    {
        if (_settings != null && Enum.TryParse<PageFormat>(_settings.Data.DefaultPageFormat, out var fmt) && Enum.IsDefined(fmt))
            return fmt;
        return PageFormat.Infinite;
    }
    private bool CanEdit => !Presenting && CanNavigate;
    private bool CanNavigate =>
        !_wet
        && !_zoomWriting
        && _templatePointer == null
        && _eraser == null
        && _objectPointer == null
        && !RulerIsActive
        && !ProtractorIsActive
        && !IsGuideOpen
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

    private Border Dock(
        UIElement child,
        HorizontalAlignment h,
        VerticalAlignment v,
        Thickness margin
    )
    {
        var border = new Border
        {
            Child = child,
            HorizontalAlignment = h,
            VerticalAlignment = v,
            Margin = margin,
            Padding = new Thickness(4),
            CornerRadius = new CornerRadius(12),
            Background = _theme.DockBackground,
            BorderBrush = _theme.DockBorder,
            BorderThickness = new Thickness(1),
        };
        _themedDocks.Add(border);
        return border;
    }

    private void UpdateTopChromeContrast(bool paged)
    {
        bool darkSurface = IsDarkBoard || (paged && _theme.IsDark);
        if (_grip != null)
            _grip.RequestedTheme = darkSurface ? ElementTheme.Dark : ElementTheme.Light;
        if (_brandTitle != null)
            _brandTitle.Foreground = Brush(darkSurface
                ? Color.FromArgb(255, 240, 244, 246)
                : Color.FromArgb(255, 26, 34, 38));
        if (_captionDock != null)
            _captionDock.RequestedTheme = _theme.XamlTheme;
        if (_caption != null)
            _caption.RequestedTheme = _theme.XamlTheme;
    }

    private void ApplyChromeTheme()
    {
        _theme.Update(_settings?.Data.Theme ?? "System", IsDarkBoard);
        View.RequestedTheme = _theme.XamlTheme;
        UpdateTopChromeContrast(CurrentPageSize.HasValue || ActivePresentationFrame != null);
        foreach (var dock in _themedDocks)
            dock.RequestedTheme = _theme.XamlTheme;
        _painted = null;
        ApplyInputSettings();
        Select(_tool);
        UpdateAutoButtonState();
        UpdateQuickColorStrip();
        ApplySidebarsTheme();
        UpdateSessionBar();
        if (IsAiChatOpen)
            UpdateAiChatLayout(View.ActualWidth);
    }

    private void SelectQuickColor(int index)
    {
        if (!CanEdit || index < 0 || index >= Palette.Length)
            return;
        var targetTool = _pens.ContainsKey(_tool) ? _tool : Tool.Pen;
        _pens[targetTool] = (Palette[index], _pens[targetTool].Width);
        Select(targetTool);
        UpdateQuickColorStrip();
    }

    private void UpdateQuickColorStrip()
    {
        var activeTool = _pens.ContainsKey(_tool) ? _tool : Tool.Pen;
        var activeColor = _pens[activeTool].Color;
        for (int i = 0; i < _quickColorButtons.Length; i++)
        {
            var btn = _quickColorButtons[i];
            if (btn == null)
                continue;
            var swatch = SwatchColor(i);
            btn.Foreground = Brush(swatch);
            bool selected = _pens.ContainsKey(_tool) && activeColor == Palette[i];
            btn.Background = selected ? _theme.ActiveChip : Brush(Colors.Transparent);
            btn.BorderThickness = new Thickness(selected ? 1.5 : 0);
            btn.BorderBrush = selected ? _theme.AccentBrush : Brush(Colors.Transparent);
        }
        UpdatePenIndicatorBars();
    }

    private void UpdatePenIndicatorBars()
    {
        foreach (var (tool, bar) in _penColorBars)
        {
            if (!_pens.TryGetValue(tool, out var preset))
                continue;
            var displayColor = ResolveDisplayColor(preset.Color);
            bar.Background = Brush(displayColor);
            bar.Opacity = _tool == tool ? 1.0 : 0.72;
            bar.Width = _tool == tool ? 18 : 12;
        }
    }

    private void UpdateAutoButtonState()
    {
        if (_autoButton == null)
            return;
        var tip = _auto ? Loc.T("Tool.AutoScrollOn") : Loc.T("Tool.AutoScrollOff");
        ToolTipService.SetToolTip(_autoButton, tip);
        AutomationProperties.SetName(_autoButton, tip);
        foreach (var entry in _rightSidebarEntries)
        {
            if (ReferenceEquals(entry.Button, _autoButton))
                entry.LabelBlock.Text = CleanSidebarLabel(tip);
        }
        RefreshRightSidebarVisuals();
    }

    private void RefreshLocalizedLabels()
    {
        if (_grip != null)
            AutomationProperties.SetName(_grip, Loc.T("App.DragWindow"));
        if (_fileButton != null)
            SetButtonTip(_fileButton, Loc.T("Menu.File"));
        if (_searchButton != null)
            SetButtonTip(_searchButton, Loc.T("Tool.Search"));
        if (_insertButton != null)
            SetButtonTip(_insertButton, Loc.T("Tool.Insert"));
        if (_maximizeButton != null)
            SetButtonTip(_maximizeButton, Loc.T("App.Maximize"));
        if (_focusCollapseButton != null)
            SetButtonTip(_focusCollapseButton, Loc.T("Tool.FocusMode"));
        if (_focusRestoreButton != null)
        {
            var restoreLabel = Loc.T("Tool.ShowToolbar");
            _focusRestoreButton.Content = "⌄  " + restoreLabel;
            SetButtonTip(_focusRestoreButton, restoreLabel);
        }
        if (_aiChatButton != null)
            SetButtonTip(_aiChatButton, Loc.T("Ai.ChatTitle") + " (Ctrl+Shift+A)");
        SetButtonTip(_undo, Loc.T("Tool.Undo"));
        SetButtonTip(_redo, Loc.T("Tool.Redo"));
        RefreshSidebarsLocalizedLabels();
        UpdateAutoButtonState();
        RefreshLivestreamLocalizedLabels();

        var toolKeys = new Dictionary<Tool, string>
        {
            [Tool.Pen] = "Tool.Pen",
            [Tool.Fountain] = "Tool.Fountain",
            [Tool.Pencil] = "Tool.Pencil",
            [Tool.Marker] = "Tool.Marker",
            [Tool.Eraser] = "Tool.Eraser",
            [Tool.SegmentEraser] = "Tool.SegmentEraser",
            [Tool.Lasso] = "Tool.Lasso",
        };
        foreach (var (tool, button) in _tools)
            if (toolKeys.TryGetValue(tool, out var key))
                SetButtonTip(button, Loc.T(key));

        UpdatePageFormatLabel();
        UpdateNotebookPageBar();
        UpdateSessionBar();
        UpdateWindowTitleWithDirty();
        if (_selected.Count > 0)
            ShowActions();
    }

    private static void SetButtonTip(Button b, string label)
    {
        AutomationProperties.SetName(b, label);
        ToolTipService.SetToolTip(b, label);
    }

    private void BuildControls()
    {
        var grip = Button("FluentInk", null, () => { });
        _grip = grip;
        var brandRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 7,
            VerticalAlignment = VerticalAlignment.Center,
        };
        brandRow.Children.Add(BrandLogo.Create(20));
        _brandTitle = new TextBlock
        {
            Text = "FluentInk",
            FontSize = 13,
            FontWeight = Windows.UI.Text.FontWeights.SemiBold,
            Foreground = _theme.TextPrimary,
            VerticalAlignment = VerticalAlignment.Center,
        };
        brandRow.Children.Add(_brandTitle);
        grip.Content = brandRow;
        grip.Padding = new Thickness(7, 4, 10, 4);
        grip.IsTabStop = false;
        grip.HorizontalAlignment = HorizontalAlignment.Left;
        grip.VerticalAlignment = VerticalAlignment.Top;
        grip.Margin = new Thickness(8, 3, 0, 0);
        AutomationProperties.SetName(grip, Loc.T("App.DragWindow"));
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
        grip.DoubleTapped += (_, e) =>
        {
            ToggleWindowFullscreen();
            e.Handled = true;
        };
        AddEditorControl(grip);
        BuildSessionSwitcher();

        var caption = Row();
        _caption = caption;
        var minWinBtn = Button(Loc.T("App.Minimize"), "\uE921", () => W.SystemCommands.MinimizeWindow(_window));
        minWinBtn.IsTabStop = false;
        minWinBtn.MinHeight = 28;
        minWinBtn.Padding = new Thickness(9, 3, 9, 3);
        caption.Children.Add(minWinBtn);
        _maximizeButton = Button(Loc.T("App.Maximize"), "\uE922", () =>
            {
                if (_window.WindowState == W.WindowState.Maximized)
                    W.SystemCommands.RestoreWindow(_window);
                else
                    W.SystemCommands.MaximizeWindow(_window);
            });
        _maximizeButton.IsTabStop = false;
        _maximizeButton.MinHeight = 28;
        _maximizeButton.Padding = new Thickness(9, 3, 9, 3);
        _window.StateChanged += (_, _) => UpdateMaximizeButtonGlyph();
        UpdateMaximizeButtonGlyph();
        caption.Children.Add(_maximizeButton);
        var closeWinBtn = Button(Loc.T("App.Close"), "\uE8BB", () =>
        {
            ErrorDiagnostics.WriteLifecycleEvent("CloseButton.Click");
            _window.Close();
        });
        closeWinBtn.IsTabStop = false;
        closeWinBtn.MinHeight = 28;
        closeWinBtn.Padding = new Thickness(9, 3, 9, 3);
        closeWinBtn.PointerEntered += (_, _) =>
        {
            closeWinBtn.Background = Brush(Color.FromArgb(230, 196, 43, 28));
            closeWinBtn.Foreground = Brush(Colors.White);
        };
        closeWinBtn.PointerExited += (_, _) =>
        {
            closeWinBtn.Background = Brush(Colors.Transparent);
            closeWinBtn.ClearValue(Control.ForegroundProperty);
        };
        caption.Children.Add(closeWinBtn);
        _captionDock = Dock(caption, HorizontalAlignment.Right, VerticalAlignment.Top, new Thickness(0, 6, 8, 0));
        _captionDock.CornerRadius = new CornerRadius(10);
        _captionDock.Padding = new Thickness(3, 2, 3, 2);
        AddEditorControl(_captionDock);

        var row = Row();
        var file = Button(Loc.T("Menu.File"), "\uE8B7", ToggleLeftFileDrawer);
        _fileButton = file;
        row.Children.Add(file);

        _searchButton = Button(Loc.T("Tool.Search"), "\uE721", ShowHandwritingSearch);
        row.Children.Add(_searchButton);
        row.Children.Add(ToolbarDivider());

        foreach (
            var (tool, key, glyph) in new[]
            {
                (Tool.Pen, "Tool.Pen", "\uEDFB"),
                (Tool.Fountain, "Tool.Fountain", "\uE70F"),
                (Tool.Pencil, "Tool.Pencil", "\uEE56"),
                (Tool.Marker, "Tool.Marker", "\uE7E6"),
                (Tool.Eraser, "Tool.Eraser", "\uE75C"),
                (Tool.SegmentEraser, "Tool.SegmentEraser", "\uE894"),
                (Tool.Lasso, "Tool.Lasso", "\uEF20"),
            }
        )
        {
            var button = Button(Loc.T(key), glyph, () => { });
            if (_pens.ContainsKey(tool))
            {
                var stack = new StackPanel
                {
                    Spacing = 2,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                };
                stack.Children.Add(new FontIcon
                {
                    Glyph = glyph,
                    FontSize = 15.5,
                    FontFamily = new FontFamily("Segoe MDL2 Assets"),
                });
                var bar = new Border
                {
                    Height = 2.5,
                    Width = 14,
                    CornerRadius = new CornerRadius(1.5),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Background = Brush(_pens[tool].Color),
                };
                stack.Children.Add(bar);
                button.Content = stack;
                button.Padding = new Thickness(8, 3, 8, 3);
                _penColorBars[tool] = bar;
            }
            button.Click += (_, _) =>
            {
                if (!CanEdit)
                    return;
                if (_tool == tool && _pens.ContainsKey(tool))
                    PenFlyout(button, tool);
                else if (tool == Tool.Eraser && _tool is Tool.Eraser or Tool.SegmentEraser)
                    ShowEraserModeMenu(button);
                else
                    Select(tool);
            };
            row.Children.Add(button);
            _tools.Add(tool, button);
        }

        for (int ci = 0; ci < Palette.Length; ci++)
        {
            int idx = ci;
            var dot = Button(ColorDisplayName(Palette[ci]), null, () => SelectQuickColor(idx));
            dot.Content = "●";
            dot.FontSize = 15;
            dot.Padding = new Thickness(4, 2, 4, 2);
            dot.MinWidth = 24;
            _quickColorButtons[ci] = dot;
            row.Children.Add(dot);
        }
        UpdateQuickColorStrip();

        row.Children.Add(ToolbarDivider());

        _insertButton = Button(Loc.T("Tool.Insert"), "\uE710", () => { });
        _insertButton.Click += (_, _) =>
        {
            if (!CanEdit)
                return;
            ShowInsertMenu(_insertButton);
        };
        row.Children.Add(_insertButton);

        Configure(_undo, Loc.T("Tool.Undo"), "\uE7A7");
        Configure(_redo, Loc.T("Tool.Redo"), "\uE7A6");
        _undo.Click += (_, _) => History(false);
        _redo.Click += (_, _) => History(true);
        _redo.IsEnabled = false;
        row.Children.Add(_undo);
        row.Children.Add(_redo);

        _aiChatButton = Button(Loc.T("Ai.ChatTitle") + " (Ctrl+Shift+A)", "\uE8BD", ToggleAiChatPanel);
        row.Children.Add(_aiChatButton);

        row.Children.Add(ToolbarDivider());

        _focusCollapseButton = Button(Loc.T("Tool.FocusMode"), "\uE70E", ToggleFocusMode);
        row.Children.Add(_focusCollapseButton);

        _toolbarDock = Dock(row, HorizontalAlignment.Center, VerticalAlignment.Top, new Thickness(0, 38, 0, 0));
        AddEditorControl(_toolbarDock);

        _focusRestoreButton = Button(Loc.T("Tool.ShowToolbar"), null, ToggleFocusMode);
        _focusRestoreButton.Content = "⌄  " + Loc.T("Tool.ShowToolbar");
        _focusRestoreButton.Padding = new Thickness(10, 3, 10, 3);
        _focusRestoreButton.MinHeight = 28;
        _focusRestoreDock = Dock(_focusRestoreButton, HorizontalAlignment.Center, VerticalAlignment.Top, new Thickness(0, 8, 0, 0));
        _focusRestoreDock.Visibility = Visibility.Collapsed;
        AddEditorControl(_focusRestoreDock);

        BuildRightToolsSidebar();
        BuildLeftFileDrawer();

        var status = Row();
        Configure(_percent, "100%");
        Configure(_page, Loc.T("Page.Infinite"));
        _percent.Click += (_, _) =>
        {
            if (CanEdit)
            {
                if (InPdf)
                    FitPdf();
                else if (PageFormatSizes.SizeOf(_pageFormat) != null)
                    FitCurrentNotebookPage();
                else
                    Zoom(new Point(_field.ActualWidth / 2, _field.ActualHeight / 2), 1 / _zoom);
                Refresh();
            }
        };
        _page.Click += (_, _) =>
        {
            if (!CanEdit)
                return;
            var next = _pageFormat switch
            {
                PageFormat.Infinite => PageFormat.A4,
                PageFormat.A4 => PageFormat.Letter,
                PageFormat.Letter => PageFormat.Slide16x9,
                _ => PageFormat.Infinite,
            };
            SetPageFormat(next);
        };
        status.Children.Add(_page);
        status.Children.Add(_percent);
        BuildFrameControls(status);
        AddEditorControl(
            Dock(status, HorizontalAlignment.Right, VerticalAlignment.Bottom, new Thickness(12))
        );

        _field.Children.Add(_selectionOverlay);
        BuildNotebookPageBar();
        BuildHandwritingSearch();
        BuildPdfNavigation();
        BuildToast();
        BuildDragDropSupport();
    }

    private UIElement ToolbarDivider() => new Border
    {
        Width = 1,
        Height = 20,
        Margin = new Thickness(4, 0, 4, 0),
        Background = _theme.DockBorder,
        VerticalAlignment = VerticalAlignment.Center,
    };

    private void ToggleFocusMode()
    {
        if (Presenting)
            return;
        _toolbarCollapsed = !_toolbarCollapsed;
        UpdateToolbarLayout(_field.ActualWidth);
        if (_toolbarCollapsed)
            ShowToast(Loc.T("Toast.FocusOn"));
    }

    private void UpdateMaximizeButtonGlyph()
    {
        if (_maximizeButton?.Content is FontIcon icon)
            icon.Glyph = _window.WindowState == W.WindowState.Maximized ? "\uE923" : "\uE922";
    }

    private void UpdateToolbarLayout(double width)
    {
        if (_toolbarDock == null || _focusRestoreDock == null)
            return;
        if (Presenting)
        {
            _toolbarDock.Visibility = Visibility.Collapsed;
            _focusRestoreDock.Visibility = Visibility.Collapsed;
            if (_rightSidebarDock != null)
                _rightSidebarDock.Visibility = Visibility.Collapsed;
            CloseLeftFileDrawer();
            return;
        }
        _toolbarDock.Visibility = _toolbarCollapsed ? Visibility.Collapsed : Visibility.Visible;
        _focusRestoreDock.Visibility = _toolbarCollapsed ? Visibility.Visible : Visibility.Collapsed;
        if (_rightSidebarDock != null)
            _rightSidebarDock.Visibility = _toolbarCollapsed ? Visibility.Collapsed : Visibility.Visible;
        if (_toolbarCollapsed)
            CloseLeftFileDrawer();

        double w = width > 0 ? width : 1060;
        bool showSegEraser = w >= 860;
        bool showSearchAi = w >= 660;
        bool showMidColors = w >= 720;
        bool showExtraColors = w >= 920;

        if (_searchButton != null)
            _searchButton.Visibility = showSearchAi ? Visibility.Visible : Visibility.Collapsed;
        if (_aiChatButton != null)
            _aiChatButton.Visibility = showSearchAi ? Visibility.Visible : Visibility.Collapsed;
        if (_tools.TryGetValue(Tool.SegmentEraser, out var segBtn))
            segBtn.Visibility = showSegEraser ? Visibility.Visible : Visibility.Collapsed;

        for (int i = 0; i < _quickColorButtons.Length; i++)
        {
            var b = _quickColorButtons[i];
            if (b == null) continue;
            b.Visibility = i < 3 ? Visibility.Visible
                : i < 5 ? (showMidColors ? Visibility.Visible : Visibility.Collapsed)
                : (showExtraColors ? Visibility.Visible : Visibility.Collapsed);
        }

        UpdateRightSidebarLayout(_field.ActualHeight);
        UpdateSessionBarLayout(width);
        if (IsAiChatOpen)
            UpdateAiChatLayout(w);
    }

    private void ShowInsertMenu(Button anchor)
    {
        var menu = new MenuFlyout();
        menu.Items.Add(MakeMenuItem(Loc.T("Tool.InsertImage"), "\uEB9F", null, InsertImage));
        menu.Items.Add(MakeMenuItem(Loc.T("Tool.InsertCamera"), "\uE722", null, () => _ = InsertFromCameraAsync()));
        menu.Items.Add(new MenuFlyoutSeparator());
        menu.Items.Add(MakeMenuItem(Loc.T("Tool.InsertText"), "\uE8D2", null, InsertTextBox));
        menu.Items.Add(MakeMenuItem(Loc.T("Tool.InsertMath"), "\uE94C", null, () => _ = InsertMathEquationAsync()));
        menu.Items.Add(MakeMenuItem(Loc.T("Tool.InsertShape"), "\uE80A", "Ctrl+Shift+G", ShowTemplates));
        menu.ShowAt(anchor);
    }

    private void ShowEraserModeMenu(Button anchor)
    {
        var menu = new MenuFlyout();
        menu.Items.Add(MakeMenuItem(
            (_tool == Tool.Eraser ? "✓  " : "") + Loc.T("Tool.Eraser"),
            "\uE75C",
            "E",
            () => Select(Tool.Eraser)));
        menu.Items.Add(MakeMenuItem(
            (_tool == Tool.SegmentEraser ? "✓  " : "") + Loc.T("Tool.SegmentEraser"),
            "\uE894",
            null,
            () => Select(Tool.SegmentEraser)));
        menu.ShowAt(anchor);
    }

    private static MenuFlyoutItem MakeMenuItem(string label, string glyph, string? shortcut, Action action)
    {
        var item = new MenuFlyoutItem
        {
            Text = label,
            Icon = new FontIcon
            {
                Glyph = glyph,
                FontFamily = new FontFamily("Segoe MDL2 Assets"),
            },
        };
        if (!string.IsNullOrEmpty(shortcut))
            item.KeyboardAcceleratorTextOverride = shortcut;
        item.Click += (_, _) => action();
        return item;
    }

    private void ShowPaperAndFormatMenu(Button anchor)
    {
        var menu = new MenuFlyout();
        var fmtSub = new MenuFlyoutSubItem { Text = Loc.T("Page.FormatHeader") };
        foreach (var (fmt, key) in new[]
        {
            (PageFormat.Infinite, "Page.Infinite"),
            (PageFormat.A4, "Page.A4"),
            (PageFormat.Letter, "Page.Letter"),
            (PageFormat.Slide16x9, "Page.Slide"),
        })
        {
            var item = new MenuFlyoutItem
            {
                Text = (_pageFormat == fmt ? "✓  " : "    ") + Loc.T(key),
            };
            item.Click += (_, _) => SetPageFormat(fmt);
            fmtSub.Items.Add(item);
        }
        menu.Items.Add(fmtSub);

        var boardSub = new MenuFlyoutSubItem { Text = Loc.T("Board.Header") };
        foreach (var (b, key) in new[]
        {
            (BoardColor.White, "Board.White"),
            (BoardColor.Cream, "Board.Cream"),
            (BoardColor.ChalkGreen, "Board.ChalkGreen"),
            (BoardColor.OledBlack, "Board.OledBlack"),
        })
        {
            string suffix = b == BoardColor.OledBlack && !HasPremium ? "  ★ PRO" : "";
            var item = new MenuFlyoutItem
            {
                Text = (EffectiveBoardColor == b ? "✓  " : "    ") + Loc.T(key) + suffix,
            };
            item.Click += (_, _) => SetBoardColor(b);
            boardSub.Items.Add(item);
        }
        menu.Items.Add(boardSub);
        menu.Items.Add(new MenuFlyoutSeparator());

        foreach (var p in Enum.GetValues<Paper>())
        {
            var label = p switch
            {
                Paper.White => Loc.T("Paper.White"),
                Paper.Dots => Loc.T("Paper.Dots"),
                Paper.Ruled => Loc.T("Paper.Ruled"),
                Paper.Grid => Loc.T("Paper.Grid"),
                Paper.Oled => Loc.T("Paper.Oled"),
                Paper.SchoolGrid => Loc.T("Paper.SchoolGrid"),
                Paper.SchoolRuled => Loc.T("Paper.SchoolRuled"),
                Paper.HandwritingPractice => Loc.T("Paper.HandwritingPractice"),
                Paper.GradingBook => Loc.T("Paper.GradingBook"),
                Paper.MusicStaff => Loc.T("Paper.MusicStaff"),
                _ => p.ToString(),
            };
            string suffix = p == Paper.Oled && !HasPremium ? "  ★ PRO" : "";
            var item = new MenuFlyoutItem { Text = (_paper == p ? "✓  " : "    ") + label + suffix };
            item.Click += (_, _) => SetPaper(p);
            menu.Items.Add(item);
        }
        menu.Items.Add(new MenuFlyoutSeparator());
        menu.Items.Add(MakeMenuItem(Loc.T("Paper.CustomImport"), "\uEB9F", null, () => _ = ImportCustomPaperTemplateAsync()));
        menu.Items.Add(MakeMenuItem(Loc.T("Paper.CustomSave"), "\uE74E", null, () => _ = SaveCurrentPageAsTemplateAsync()));
        if (!string.IsNullOrWhiteSpace(_customTemplatePath))
            menu.Items.Add(MakeMenuItem(Loc.T("Paper.CustomClear"), "\uE74D", null, ClearCustomPaperTemplate));
        menu.ShowAt(anchor);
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

    private static uint ColorToArgb(Color c) =>
        ((uint)c.A << 24) | ((uint)c.R << 16) | ((uint)c.G << 8) | c.B;

    private static Color ArgbToColor(uint argb) =>
        Color.FromArgb((byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb);

    private static string ColorDisplayName(Color c)
    {
        if (c == Palette[0] || c == DarkPalette[0] || c == Colors.Black) return Loc.T("Color.Ink");
        if (c == Colors.RoyalBlue || c == Palette[1] || c == DarkPalette[1]) return Loc.T("Color.Blue");
        if (c == Colors.Crimson || c == Palette[2] || c == DarkPalette[2]) return Loc.T("Color.Red");
        if (c == Colors.SeaGreen || c == Palette[3] || c == DarkPalette[3]) return Loc.T("Color.Green");
        if (c == Colors.Gold || c == Palette[4] || c == DarkPalette[4]) return Loc.T("Color.Yellow");
        if (c == Palette[5] || c == DarkPalette[5]) return Loc.T("Color.Purple");
        if (c == Palette[6] || c == DarkPalette[6]) return Loc.T("Color.Orange");
        if (c == Colors.White) return Loc.T("Color.White");
        return $"#{c.R:X2}{c.G:X2}{c.B:X2}";
    }

    private void PenFlyout(Button anchor, Tool tool)
    {
        var flyout = new Flyout();
        var panel = new StackPanel { Spacing = 8, MaxWidth = 300 };
        flyout.FlyoutPresenterStyle = new Style(typeof(FlyoutPresenter))
        {
            Setters = { new Setter(FrameworkElement.RequestedThemeProperty, _theme.XamlTheme) },
        };

        var colors = Row();
        var allColors = Palette
            .Concat((_settings?.Data.CustomColors ?? []).Select(ArgbToColor))
            .Distinct()
            .ToArray();
        foreach (var color in allColors.Take(9))
        {
            var b = Button(ColorDisplayName(color), null, () =>
            {
                _pens[tool] = (color, _pens[tool].Width);
                Select(tool);
                flyout.Hide();
            });
            b.Content = "●";
            b.Foreground = Brush(ResolveDisplayColor(color));
            colors.Children.Add(b);
        }

        var customBtn = Button(Loc.T("Pen.CustomColor"), "\uE790", () => { });
        customBtn.Click += (_, _) =>
        {
            flyout.Hide();
            ShowCustomColorFlyout(anchor, tool);
        };
        colors.Children.Add(customBtn);
        panel.Children.Add(colors);

        var widthSlider = new Slider
        {
            Header = $"{Loc.T("Pen.Width")}: {_pens[tool].Width:F1} DIP",
            Minimum = 1.0,
            Maximum = 12.0,
            StepFrequency = 0.5,
            Value = Math.Clamp(_pens[tool].Width, 1.0, 12.0),
        };
        widthSlider.ValueChanged += (_, _) =>
        {
            _pens[tool] = (_pens[tool].Color, widthSlider.Value);
            widthSlider.Header = $"{Loc.T("Pen.Width")}: {widthSlider.Value:F1} DIP";
            Select(tool);
        };
        panel.Children.Add(widthSlider);

        var quickSizes = Row();
        foreach (var (key, w) in new[] { ("Pen.Thin", 1.5), ("Pen.Medium", 3.0), ("Pen.Bold", 5.5) })
            quickSizes.Children.Add(Button(Loc.T(key), null, () =>
            {
                widthSlider.Value = w;
            }));
        panel.Children.Add(quickSizes);

        if (_settings != null)
        {
            panel.Children.Add(new TextBlock
            {
                Text = Loc.T("Pen.Presets"),
                FontSize = 12,
                Foreground = _theme.TextSecondary,
            });
            var presetsRow = Row();
            foreach (var preset in _settings.Data.PenPresets ?? [])
            {
                var pColor = ArgbToColor(preset.ColorArgb);
                var pb = Button(preset.Name, null, () =>
                {
                    if (Enum.TryParse<Tool>(preset.Tool, out var targetTool) && _pens.ContainsKey(targetTool))
                    {
                        _pens[targetTool] = (pColor, preset.Width);
                        Select(targetTool);
                        flyout.Hide();
                    }
                });
                pb.Content = preset.Tool == "Marker" ? "▬" : "●";
                pb.Foreground = Brush(pColor);
                presetsRow.Children.Add(pb);
            }
            var savePreset = Button(Loc.T("Pen.SavePreset"), "\uE74E", () =>
            {
                var cur = _pens[tool];
                var next = new PenPreset($"{Loc.T($"Tool.{tool}")} {cur.Width:F1}", tool.ToString(), ColorToArgb(cur.Color), cur.Width);
                _settings.Update(s =>
                {
                    var list = (s.PenPresets ?? AppSettings.DefaultPresets()).ToList();
                    if (list.Count >= 8)
                        list.RemoveAt(0);
                    list.Add(next);
                    return s with { PenPresets = list };
                });
                flyout.Hide();
            });
            presetsRow.Children.Add(savePreset);
            panel.Children.Add(presetsRow);
        }

        flyout.Content = panel;
        flyout.ShowAt(anchor);
    }

    private void ShowCustomColorFlyout(Button anchor, Tool tool)
    {
        var flyout = new Flyout();
        var picker = new ColorPicker
        {
            Color = _pens[tool].Color,
            IsAlphaEnabled = false,
            IsMoreButtonVisible = false,
        };
        var hex = new TextBox
        {
            PlaceholderText = Loc.T("Pen.HexPlaceholder"),
            Text = $"#{_pens[tool].Color.R:X2}{_pens[tool].Color.G:X2}{_pens[tool].Color.B:X2}",
            MaxLength = 9,
        };
        picker.ColorChanged += (_, args) =>
            hex.Text = $"#{args.NewColor.R:X2}{args.NewColor.G:X2}{args.NewColor.B:X2}";
        var apply = Button(Loc.T("Pen.ApplyColor"), null, () =>
        {
            var chosen = picker.Color;
            var raw = hex.Text.Trim().TrimStart('#');
            if (raw.Length == 6 && uint.TryParse(raw, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var rgb))
                chosen = Color.FromArgb(255, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
            _pens[tool] = (chosen, _pens[tool].Width);
            _settings?.Update(s =>
            {
                var list = (s.CustomColors ?? []).ToList();
                uint argb = ColorToArgb(chosen);
                list.Remove(argb);
                list.Insert(0, argb);
                if (list.Count > 8)
                    list.RemoveRange(8, list.Count - 8);
                return s with { CustomColors = list };
            });
            Select(tool);
            flyout.Hide();
        });
        var stack = new StackPanel { Spacing = 8 };
        stack.Children.Add(picker);
        stack.Children.Add(hex);
        stack.Children.Add(apply);
        flyout.Content = stack;
        flyout.ShowAt(anchor);
    }

    private void Select(Tool tool)
    {
        CancelTemplate();
        if (tool != Tool.Lasso)
        {
            ClearSelection();
            ClearObjectSelection();
        }
        _tool = tool;
        foreach (var (kind, b) in _tools)
            b.Background = kind == tool ? _theme.ActiveButton : Brush(Colors.Transparent);
        bool writes = _pens.TryGetValue(tool, out var preset);
        _ink.IsHitTestVisible = writes && !_audioTapSeekMode;
        UpdateWritingInput();
        UpdateRuler();
        UpdateProtractor();
        UpdateQuickColorStrip();
        if (!writes)
            return;
        bool marker = tool == Tool.Marker,
            fountain = tool == Tool.Fountain,
            pencil = tool == Tool.Pencil;
        double width = preset.Width;
        var color = ResolveDisplayColor(preset.Color);
        if (pencil)
            color = Color.FromArgb(196, color.R, color.G, color.B);
        var attributes = new InkDrawingAttributes
            {
                Color = color,
                Size =
                    marker ? new Size(6 * width, 3 * width)
                    : fountain ? new Size(2 * width, .65 * width)
                    : pencil ? new Size(1.65 * width, .72 * width)
                    : new Size(width, width),
                // Keep DrawAsHighlighter false during live inking so Windows Ink uses normal alpha
                // instead of multiply blend (which turns dark boards pitch-black). Restored on Dry().
                DrawAsHighlighter = false,
                FitToCurve = !pencil,
                IgnorePressure = marker,
                PenTip = marker ? PenTipShape.Rectangle : PenTipShape.Circle,
                PenTipTransform =
                    fountain ? Matrix3x2.CreateRotation(-0.6f)
                    : pencil ? Matrix3x2.CreateRotation(-0.42f)
                    : Matrix3x2.Identity,
            };
        _ink.InkPresenter.UpdateDefaultDrawingAttributes(attributes);
        _zoomInk?.InkPresenter.UpdateDefaultDrawingAttributes(attributes);
        UpdateWetInkOpacity();
        UpdateZoomInkOpacity();
    }

    private enum TimelineOpKind { Ink, ObjectsSnapshot }
    private sealed record TimelineOp(
        TimelineOpKind Kind,
        List<CanvasObject>? BeforeObjects = null,
        List<CanvasObject>? AfterObjects = null,
        string? ToastKey = null
    );
    private sealed class DocumentTimeline
    {
        public readonly Stack<TimelineOp> Undo = new();
        public readonly Stack<TimelineOp> Redo = new();
    }

    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<InkDocument, DocumentTimeline> _timelines = new();
    private InkDocument? _timelineDoc;
    private bool _suppressTimeline;

    private DocumentTimeline ActiveTimeline => _timelines.GetOrCreateValue(_document);

    private void BindTimeline(InkDocument ink)
    {
        if (_timelineDoc != null)
        {
            _timelineDoc.UndoableCommit -= OnDocumentUndoableCommit;
            _timelineDoc.HistoryCleared -= OnDocumentHistoryCleared;
        }
        _timelineDoc = ink;
        _timelineDoc.UndoableCommit += OnDocumentUndoableCommit;
        _timelineDoc.HistoryCleared += OnDocumentHistoryCleared;
        UpdateHistoryButtons();
    }

    private void OnDocumentUndoableCommit()
    {
        if (_suppressTimeline)
            return;
        var tl = ActiveTimeline;
        tl.Undo.Push(new TimelineOp(TimelineOpKind.Ink));
        tl.Redo.Clear();
        UpdateHistoryButtons();
    }

    private void OnDocumentHistoryCleared()
    {
        var tl = ActiveTimeline;
        tl.Undo.Clear();
        tl.Redo.Clear();
        UpdateHistoryButtons();
    }

    private void PushObjectsUndoSnapshot(
        List<CanvasObject> before,
        List<CanvasObject> after,
        string? toastKey = null
    )
    {
        var tl = ActiveTimeline;
        tl.Undo.Push(new TimelineOp(TimelineOpKind.ObjectsSnapshot, [.. before], [.. after], toastKey));
        tl.Redo.Clear();
        UpdateHistoryButtons();
    }

    private bool CanUndoAny => ActiveTimeline.Undo.Count > 0 || _document.CanUndo;
    private bool CanRedoAny => ActiveTimeline.Redo.Count > 0 || _document.CanRedo;

    private void UpdateHistoryButtons()
    {
        _undo.IsEnabled = CanUndoAny;
        _redo.IsEnabled = CanRedoAny;
    }

    private void History(bool redo)
    {
        if (!CanEdit)
            return;
        ClearSelection();
        var tl = ActiveTimeline;

        if (!redo)
        {
            if (tl.Undo.TryPop(out var op))
            {
                if (op.Kind == TimelineOpKind.Ink)
                {
                    _suppressTimeline = true;
                    try { _document.Undo(); }
                    finally { _suppressTimeline = false; }
                    tl.Redo.Push(op);
                    Refresh();
                }
                else if (op.Kind == TimelineOpKind.ObjectsSnapshot && op.BeforeObjects != null)
                {
                    RestoreObjectsSnapshot(op.BeforeObjects);
                    tl.Redo.Push(op);
                    if (!string.IsNullOrEmpty(op.ToastKey))
                        ShowToast(Loc.T(op.ToastKey), NoticeTone.Info);
                }
                UpdateHistoryButtons();
                return;
            }
            if (_document.CanUndo)
            {
                _suppressTimeline = true;
                try { _document.Undo(); }
                finally { _suppressTimeline = false; }
                Refresh();
            }
            UpdateHistoryButtons();
            return;
        }

        if (tl.Redo.TryPop(out var redoOp))
        {
            if (redoOp.Kind == TimelineOpKind.Ink)
            {
                _suppressTimeline = true;
                try { _document.Redo(); }
                finally { _suppressTimeline = false; }
                tl.Undo.Push(redoOp);
                Refresh();
            }
            else if (redoOp.Kind == TimelineOpKind.ObjectsSnapshot && redoOp.AfterObjects != null)
            {
                RestoreObjectsSnapshot(redoOp.AfterObjects);
                tl.Undo.Push(redoOp);
            }
            UpdateHistoryButtons();
            return;
        }
        if (_document.CanRedo)
        {
            _suppressTimeline = true;
            try { _document.Redo(); }
            finally { _suppressTimeline = false; }
            Refresh();
        }
        UpdateHistoryButtons();
    }

    private void RestoreObjectsSnapshot(List<CanvasObject> snapshot)
    {
        ClearObjectSelection();
        CurrentObjects.Clear();
        CurrentObjects.AddRange(snapshot);
        InvalidateObjectCache();
        ObjectsChanged();
    }

    private void SetBoardColor(BoardColor color)
    {
        if (!CanEdit || InPdf)
            return;
        if (color == BoardColor.OledBlack && !RequirePremium(Loc.T("Paper.Oled")))
            return;
        _boardColor = color;
        if (color == BoardColor.OledBlack)
            _paper = Paper.Oled;
        else if (_paper == Paper.Oled)
            _paper = Paper.White;
        MarkNotebookChanged();
        ApplyChromeTheme();
        Refresh();
    }

    private void SetPaper(Paper paper)
    {
        if (!CanEdit || InPdf)
            return;
        if (paper == Paper.Oled && !RequirePremium(Loc.T("Paper.Oled")))
            return;
        _paper = paper;
        if (paper == Paper.Oled)
            _boardColor = BoardColor.OledBlack;
        else if (_boardColor == BoardColor.OledBlack)
            _boardColor = BoardColor.White;
        MarkNotebookChanged();
        ApplyChromeTheme();
        Refresh();
    }

    private void UpdatePageFormatLabel()
    {
        _page.Content = _pageFormat switch
        {
            PageFormat.A4 => Loc.T("Page.A4"),
            PageFormat.Letter => Loc.T("Page.Letter"),
            PageFormat.Slide16x9 => Loc.T("Page.Slide"),
            _ => Loc.T("Page.Infinite"),
        };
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
                var sheet = _pdfPages[_pdfIndex];
                var baseSize = sheet.BaseSize;
                double bw = baseSize.Width * _zoom;
                double bh = baseSize.Height * _zoom;
                Canvas.SetLeft(_pdfImage, _x + (size.Width * _zoom - bw) / 2);
                Canvas.SetTop(_pdfImage, _y + (size.Height * _zoom - bh) / 2);
                _pdfImage.Width = bw;
                _pdfImage.Height = bh;
                _pdfRotate.Angle = sheet.Rotation;
                _pdfRotate.CenterX = bw / 2;
                _pdfRotate.CenterY = bh / 2;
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
        var board = EffectiveBoardColor;
        if (_painted != (paged, _paper, board, _theme.IsDark))
        {
            _desktopPaper.Color = _theme.BackdropColor(paged, board);
            var rgb = BoardColorInfo.SurfaceRgb(board);
            _sheet.Color = Color.FromArgb(255, rgb.R, rgb.G, rgb.B);
            View.Background = _desktopPaper;
            _field.Background = _sheet;
            UpdatePageFormatLabel();
            UpdateTopChromeContrast(paged);
            _painted = (paged, _paper, board, _theme.IsDark);
        }

        _paperLayer.Update(_paper, _zoom, _x, _y, w, h, IsDarkBoard);
        UpdateToolbarLayout(w);
        int pct = (int)Math.Round(100 * _zoom);
        if (_shownPercent != pct)
        {
            _percent.Content = $"{pct}%";
            _shownPercent = pct;
        }
    }
}
