using System.IO;
using FluentInk.Core;
using Microsoft.Win32;
using Windows.Foundation;
using Windows.Storage.Streams;
using Windows.UI;
using Windows.UI.Text;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Controls.Primitives;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Media.Imaging;
using Windows.UI.Xaml.Shapes;
using FluentInk.UI.Services;

namespace FluentInk.UI;

internal sealed partial class Workspace
{
    private readonly Canvas _objectLayer = new() { IsHitTestVisible = false };
    private readonly CompositeTransform _objectCamera = new();
    private readonly Dictionary<string, BitmapImage> _imageCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<Guid, FrameworkElement> _objectElements = [];
    private Guid? _selectedObjectId;
    private uint? _objectPointer;
    private bool _resizingObject;
    private Point _objectDragStart;
    private CanvasObject? _objectSnapshot;
    private List<CanvasObject>? _objectDragBeforeSnapshot;
    private Border? _objectActions;

    private List<CanvasObject> CurrentObjects =>
        InPdf ? (_pdfPages[_pdfIndex].Objects ??= []) : _notebookPages[_notebookPageIndex].Objects;

    private void InitializeObjects()
    {
        _objectLayer.RenderTransform = _objectCamera;
        _field.Children.Add(_objectLayer);
    }

    private void ClearObjectSelection()
    {
        _selectedObjectId = null;
        _objectPointer = null;
        _resizingObject = false;
        _objectSnapshot = null;
        if (_objectActions != null)
        {
            View.Children.Remove(_objectActions);
            _objectActions = null;
        }
    }

    private void InvalidateObjectCache()
    {
        _imageCache.Clear();
        _objectLayer.Children.Clear();
        _objectElements.Clear();
    }

    private void ObjectsChanged()
    {
        if (InPdf)
            MarkPdfChanged();
        else
            MarkNotebookChanged();
        Refresh();
    }

    private async void InsertImage()
    {
        if (!CanEdit)
            return;
        if (_document.Layers.Active is not { } layer)
        {
            await Run(async () => await ShowNotice(Notice(Loc.T("Tool.InsertImage"), Loc.T("Layer.NoneActive"), NoticeTone.Warning)));
            return;
        }
        var picker = new OpenFileDialog
        {
            Filter = "Images (*.png;*.jpg;*.jpeg)|*.png;*.jpg;*.jpeg",
            Title = Loc.T("Tool.InsertImage"),
        };
        if (picker.ShowDialog(_window) != true)
            return;
        await Run(async () =>
        {
            var bytes = await File.ReadAllBytesAsync(picker.FileName);
            var ext = System.IO.Path.GetExtension(picker.FileName);
            var assetName = _assets.AddImage(bytes, ext);

            var decoder = await Windows.Graphics.Imaging.BitmapDecoder.CreateAsync(
                new MemoryStream(bytes, writable: false).AsRandomAccessStream()
            );
            double w = decoder.PixelWidth;
            double h = decoder.PixelHeight;
            double maxDim = CurrentPageSize is { } page ? Math.Min(page.Width * .6, 360) : 360;
            double scale = Math.Min(1, maxDim / Math.Max(1, Math.Max(w, h)));
            double dipW = Math.Max(32, w * scale);
            double dipH = Math.Max(32, h * scale);
            var center = ViewportWorldCenter();
            var obj = new CanvasObject(
                Guid.NewGuid(),
                CanvasObjectKind.Image,
                center.X - dipW / 2,
                center.Y - dipH / 2,
                dipW,
                dipH,
                layer,
                AssetName: assetName
            );
            var before = CurrentObjects.ToList();
            CurrentObjects.Add(obj);
            PushObjectsUndoSnapshot(before, CurrentObjects);
            Select(Tool.Lasso);
            _selectedObjectId = obj.Id;
            ShowObjectActions(obj);
            ObjectsChanged();
        });
    }

    private async Task InsertFromCameraAsync()
    {
        if (!CanEdit)
            return;
        if (_document.Layers.Active is not { } layer)
        {
            await ShowNotice(Notice(Loc.T("Tool.InsertCamera"), Loc.T("Layer.NoneActive"), NoticeTone.Warning));
            return;
        }
        bool openPickerFallback = false;
        await Run(async () =>
        {
            try
            {
                var ui = new Windows.Media.Capture.CameraCaptureUI();
                ui.PhotoSettings.Format = Windows.Media.Capture.CameraCaptureUIPhotoFormat.Png;
                var hwnd = new System.Windows.Interop.WindowInteropHelper(_window).Handle;
                if (hwnd != 0)
                    WinRT.Interop.InitializeWithWindow.Initialize(ui, hwnd);
                var file = await ui.CaptureFileAsync(Windows.Media.Capture.CameraCaptureUIMode.Photo);
                if (file == null)
                    return;

                var bytes = await File.ReadAllBytesAsync(file.Path);
                if (bytes.Length == 0)
                    return;

                var ext = System.IO.Path.GetExtension(file.Path);
                if (string.IsNullOrWhiteSpace(ext) || ext.Equals(".bmp", StringComparison.OrdinalIgnoreCase))
                    ext = ".png";
                var assetName = _assets.AddImage(bytes, ext);
                var decoder = await Windows.Graphics.Imaging.BitmapDecoder.CreateAsync(
                    new MemoryStream(bytes, writable: false).AsRandomAccessStream()
                );
                double maxDim = CurrentPageSize is { } page ? Math.Min(page.Width * .6, 360) : 360;
                double scale = Math.Min(1, maxDim / Math.Max(1, Math.Max(decoder.PixelWidth, decoder.PixelHeight)));
                double dipW = Math.Max(32, decoder.PixelWidth * scale);
                double dipH = Math.Max(32, decoder.PixelHeight * scale);
                var center = ViewportWorldCenter();
                var obj = new CanvasObject(
                    Guid.NewGuid(),
                    CanvasObjectKind.Image,
                    center.X - dipW / 2,
                    center.Y - dipH / 2,
                    dipW,
                    dipH,
                    layer,
                    AssetName: assetName
                );
                var before = CurrentObjects.ToList();
                CurrentObjects.Add(obj);
                PushObjectsUndoSnapshot(before, CurrentObjects);
                Select(Tool.Lasso);
                _selectedObjectId = obj.Id;
                ShowObjectActions(obj);
                ObjectsChanged();
            }
            catch
            {
                var res = await ShowNotice(Notice(
                    Loc.T("Tool.InsertCamera"),
                    Loc.T("Object.CameraUnavailable"),
                    NoticeTone.Warning,
                    Loc.T("Common.Close"),
                    Loc.T("Tool.InsertImage")));
                if (res == ContentDialogResult.Primary)
                    openPickerFallback = true;
            }
        });
        if (openPickerFallback && !_closeAfterOperation)
            InsertImage();
    }

    private async void InsertTextBox()
    {
        if (!CanEdit)
            return;
        if (_document.Layers.Active is not { } layer)
        {
            await Run(async () => await ShowNotice(Notice(Loc.T("Tool.InsertText"), Loc.T("Layer.NoneActive"), NoticeTone.Warning)));
            return;
        }
        await Run(async () =>
        {
            var initial = await EditTextDialog(Loc.T("Object.TextDefault"), 20, SelectedTextColorArgb());
            if (initial == null)
                return;
            var center = ViewportWorldCenter();
            double width = 260;
            double height = Math.Max(48, initial.Value.Text.Split('\n').Length * initial.Value.FontSize * 1.35 + 16);
            var obj = new CanvasObject(
                Guid.NewGuid(),
                CanvasObjectKind.Text,
                center.X - width / 2,
                center.Y - height / 2,
                width,
                height,
                layer,
                Text: initial.Value.Text,
                FontSize: initial.Value.FontSize,
                ColorArgb: initial.Value.ColorArgb,
                FontFamily: initial.Value.FontFamily,
                Bold: initial.Value.Bold,
                Italic: initial.Value.Italic,
                Underline: initial.Value.Underline
            );
            var before = CurrentObjects.ToList();
            CurrentObjects.Add(obj);
            PushObjectsUndoSnapshot(before, CurrentObjects);
            Select(Tool.Lasso);
            _selectedObjectId = obj.Id;
            ShowObjectActions(obj);
            ObjectsChanged();
        });
    }

    private async Task InsertMathEquationAsync(CanvasObject? editingObject = null)
    {
        if (!CanEdit)
            return;
        if (_document.Layers.Active is not { } layer)
        {
            await ShowNotice(Notice(Loc.T("Tool.InsertMath"), Loc.T("Layer.NoneActive"), NoticeTone.Warning));
            return;
        }
        await Run(async () =>
        {
            uint colorArgb = editingObject?.ColorArgb ?? SelectedTextColorArgb();
            double initialSize = editingObject is { FontSize: >= 12 and <= 72 } ? editingObject.FontSize : 28;

            var input = new TextBox
            {
                Header = Loc.T("Math.LatexLabel"),
                PlaceholderText = @"\frac{-b \pm \sqrt{b^2 - 4ac}}{2a}",
                Text = editingObject?.LatexSource ?? @"\int_{a}^{b} f(x)\,dx = F(b) - F(a)",
                AcceptsReturn = true,
                TextWrapping = TextWrapping.Wrap,
                FontFamily = new FontFamily("Consolas"),
                MinHeight = 74,
                MaxHeight = 140,
                MaxLength = CanvasObject.MaxTextLength,
            };

            var snippetsRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
            foreach (var (label, snippet) in new[]
            {
                ("a/b", @"\frac{a}{b}"),
                ("√x", @"\sqrt{x}"),
                ("xⁿ", "^{2}"),
                ("xᵢ", "_{i}"),
                ("∑", @"\sum_{i=1}^{n}"),
                ("∫", @"\int_{a}^{b}"),
                ("π", @"\pi"),
                ("α", @"\alpha"),
                ("≤", @"\le"),
                ("≠", @"\ne"),
                ("[A]", @"\begin{pmatrix} a & b \\ c & d \end{pmatrix}"),
            })
            {
                string sn = snippet;
                var chip = Button(label, null, () =>
                {
                    int idx = Math.Clamp(input.SelectionStart, 0, input.Text.Length);
                    input.Text = input.Text.Insert(idx, sn);
                    input.SelectionStart = idx + sn.Length;
                    input.Focus(FocusState.Programmatic);
                });
                chip.FontSize = 11.5;
                chip.Padding = new Thickness(7, 3, 7, 3);
                chip.MinHeight = 26;
                snippetsRow.Children.Add(chip);
            }
            var snippetsScroll = new ScrollViewer
            {
                Content = snippetsRow,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            };

            var sizeBox = new ComboBox
            {
                Header = Loc.T("Object.FontSize"),
                ItemsSource = new[] { "18", "24", "28", "36", "48" },
                SelectedItem = new[] { 18d, 24d, 28d, 36d, 48d }.MinBy(v => Math.Abs(v - initialSize)).ToString("0"),
                MinWidth = 90,
            };

            var previewImg = new Image
            {
                Stretch = Stretch.Uniform,
                MaxHeight = 130,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            };
            var previewBorder = DialogSectionCard(
                new Border
                {
                    MinHeight = 76,
                    Padding = new Thickness(8),
                    Child = previewImg,
                },
                Color.FromArgb(255, 0, 134, 120)
            );
            previewBorder.Background = Brush(IsDarkBoard
                ? Color.FromArgb(255, 22, 42, 34)
                : Color.FromArgb(255, 248, 250, 252));

            uint PreviewRenderColor()
            {
                if (IsDarkBoard)
                    return 0xFFFFFFFF;
                return colorArgb == 0xFFFFFFFF ? 0xFF1E2B30 : colorArgb;
            }

            void RefreshPreview()
            {
                try
                {
                    double sz = double.TryParse(sizeBox.SelectedItem?.ToString(), out var parsed) ? parsed : 28;
                    var rendered = LatexMathRenderer.RenderToPng(input.Text, sz, PreviewRenderColor());
                    var bmp = new BitmapImage();
                    using var ms = new MemoryStream(rendered.PngBytes, writable: false);
                    bmp.SetSource(ms.AsRandomAccessStream());
                    previewImg.Source = bmp;
                }
                catch { }
            }

            input.TextChanged += (_, _) => RefreshPreview();
            sizeBox.SelectionChanged += (_, _) => RefreshPreview();
            RefreshPreview();

            var panel = new StackPanel { Spacing = 8 };
            panel.Children.Add(snippetsScroll);
            panel.Children.Add(input);
            panel.Children.Add(sizeBox);
            panel.Children.Add(new TextBlock
            {
                Text = Loc.T("Math.PreviewLabel"),
                FontSize = 11.5,
                Foreground = _theme.TextSecondary,
            });
            panel.Children.Add(previewBorder);

            var dialog = FeatureDialog(
                Loc.T("Math.DialogTitle"),
                Loc.T("Sub.MathEquation"),
                "\uE94C",
                Color.FromArgb(255, 0, 134, 120),
                panel,
                primary: Loc.T(editingObject != null ? "Common.Save" : "Tool.Insert"),
                close: Loc.T("Common.Cancel"),
                defaultButton: ContentDialogButton.Primary,
                minWidth: 460
            );
            dialog.Opened += (_, _) =>
            {
                input.Focus(FocusState.Programmatic);
                input.SelectionStart = input.Text.Length;
            };
            if (await ShowTrackedDialogAsync(dialog) != ContentDialogResult.Primary)
                return;

            var cleanLatex = input.Text.Trim();
            if (string.IsNullOrEmpty(cleanLatex))
                return;
            double chosenSize = double.TryParse(sizeBox.SelectedItem?.ToString(), out var s) ? s : 28;
            uint commitColor = IsDarkBoard && colorArgb == 0xFF1E2B30 ? 0xFFFFFFFF : colorArgb;
            var mathPng = LatexMathRenderer.RenderToPng(cleanLatex, chosenSize, commitColor);
            var assetName = _assets.AddImage(mathPng.PngBytes, ".png");

            var before = CurrentObjects.ToList();
            if (editingObject != null)
            {
                int idx = CurrentObjects.FindIndex(o => o.Id == editingObject.Id);
                if (idx >= 0)
                {
                    var updated = CurrentObjects[idx] with
                    {
                        AssetName = assetName,
                        Width = mathPng.DipWidth,
                        Height = mathPng.DipHeight,
                        FontSize = chosenSize,
                        ColorArgb = commitColor,
                        LatexSource = cleanLatex,
                    };
                    CurrentObjects[idx] = updated;
                    PushObjectsUndoSnapshot(before, CurrentObjects);
                    _selectedObjectId = updated.Id;
                    ShowObjectActions(updated);
                    ObjectsChanged();
                    return;
                }
            }

            var center = ViewportWorldCenter();
            var obj = new CanvasObject(
                Guid.NewGuid(),
                CanvasObjectKind.Image,
                center.X - mathPng.DipWidth / 2,
                center.Y - mathPng.DipHeight / 2,
                mathPng.DipWidth,
                mathPng.DipHeight,
                layer,
                FontSize: chosenSize,
                ColorArgb: commitColor,
                AssetName: assetName,
                LatexSource: cleanLatex
            );
            CurrentObjects.Add(obj);
            PushObjectsUndoSnapshot(before, CurrentObjects);
            Select(Tool.Lasso);
            _selectedObjectId = obj.Id;
            ShowObjectActions(obj);
            ObjectsChanged();
        });
    }

    private uint SelectedTextColorArgb()
    {
        var c = _pens.TryGetValue(Tool.Pen, out var pen) ? pen.Color : Palette[0];
        c = ResolveDisplayColor(c);
        return ((uint)c.A << 24) | ((uint)c.R << 16) | ((uint)c.G << 8) | c.B;
    }

    private async Task PasteImageFromWindowsClipboard()
    {
        if (!CanEdit)
            return;
        if (_document.Layers.Active is not { } layer)
        {
            await Run(async () => await ShowNotice(Notice(Loc.T("Tool.InsertImage"), Loc.T("Layer.NoneActive"), NoticeTone.Warning)));
            return;
        }
        var bitmap = System.Windows.Clipboard.GetImage();
        if (bitmap == null)
            return;
        await Run(async () =>
        {
            byte[] bytes;
            using (var ms = new MemoryStream())
            {
                var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
                encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
                encoder.Save(ms);
                bytes = ms.ToArray();
            }
            var assetName = _assets.AddImage(bytes, ".png");
            double maxDim = CurrentPageSize is { } page ? Math.Min(page.Width * .6, 420) : 420;
            double scale = Math.Min(1, maxDim / Math.Max(1, Math.Max(bitmap.PixelWidth, bitmap.PixelHeight)));
            double dipW = Math.Max(32, bitmap.PixelWidth * scale);
            double dipH = Math.Max(32, bitmap.PixelHeight * scale);
            var center = ViewportWorldCenter();
            var obj = new CanvasObject(
                Guid.NewGuid(),
                CanvasObjectKind.Image,
                center.X - dipW / 2,
                center.Y - dipH / 2,
                dipW,
                dipH,
                layer,
                AssetName: assetName
            );
            var before = CurrentObjects.ToList();
            CurrentObjects.Add(obj);
            PushObjectsUndoSnapshot(before, CurrentObjects);
            Select(Tool.Lasso);
            _selectedObjectId = obj.Id;
            ShowObjectActions(obj);
            ObjectsChanged();
            ShowToast(Loc.T("Toast.PastedImage"));
            await Task.CompletedTask;
        });
    }

    private void PasteTextFromWindowsClipboard()
    {
        if (!CanEdit || _document.Layers.Active is not { } layer)
            return;
        var text = System.Windows.Clipboard.GetText()?.Trim();
        if (string.IsNullOrEmpty(text))
            return;
        if (text.Length > CanvasObject.MaxTextLength)
            text = text[..CanvasObject.MaxTextLength];
        var center = ViewportWorldCenter();
        double width = 280;
        double height = Math.Clamp(text.Split('\n').Length * 26 + 18, 48, 400);
        var obj = new CanvasObject(
            Guid.NewGuid(),
            CanvasObjectKind.Text,
            center.X - width / 2,
            center.Y - height / 2,
            width,
            height,
            layer,
            Text: text,
            FontSize: 18,
            ColorArgb: SelectedTextColorArgb()
        );
        var before = CurrentObjects.ToList();
        CurrentObjects.Add(obj);
        PushObjectsUndoSnapshot(before, CurrentObjects);
        Select(Tool.Lasso);
        _selectedObjectId = obj.Id;
        ShowObjectActions(obj);
        ObjectsChanged();
    }

    private Point ViewportWorldCenter()
    {
        if (CurrentPageSize is { } page)
            return new Point(page.Width / 2, page.Height / 2);
        return World(new Point(_field.ActualWidth / 2, _field.ActualHeight / 2));
    }

    private static readonly string[] RichTextFonts =
        ["Segoe UI", "Cambria", "Consolas", "Times New Roman", "Georgia"];

    private async Task<(string Text, double FontSize, uint ColorArgb, string? FontFamily, bool Bold, bool Italic, bool Underline)?> EditTextDialog(
        string currentText,
        double fontSize,
        uint colorArgb,
        string? fontFamily = null,
        bool bold = false,
        bool italic = false,
        bool underline = false
    )
    {
        var initialFont = RichTextFonts.FirstOrDefault(f =>
            string.Equals(f, fontFamily, StringComparison.OrdinalIgnoreCase)) ?? RichTextFonts[0];
        var box = new TextBox
        {
            Header = Loc.T("Object.TextTitle"),
            PlaceholderText = Loc.T("Object.TextPlaceholder"),
            Text = currentText,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            MinWidth = 360,
            MinHeight = 100,
            MaxHeight = 260,
            MaxLength = CanvasObject.MaxTextLength,
            FontFamily = new FontFamily(initialFont),
            FontWeight = bold ? FontWeights.Bold : FontWeights.Normal,
            FontStyle = italic ? FontStyle.Italic : FontStyle.Normal,
        };
        var fontBox = new ComboBox
        {
            Header = "Font",
            ItemsSource = RichTextFonts,
            SelectedItem = initialFont,
            MinWidth = 170,
        };
        var sizeBox = new ComboBox
        {
            Header = Loc.T("Object.FontSize"),
            ItemsSource = new[] { "14", "18", "20", "24", "32", "42" },
            SelectedItem = new[] { 14d, 18d, 20d, 24d, 32d, 42d }
                .MinBy(v => Math.Abs(v - fontSize))
                .ToString("0"),
            MinWidth = 84,
        };
        var boldToggle = new ToggleButton
        {
            Content = new TextBlock { Text = "B", FontWeight = FontWeights.Bold },
            IsChecked = bold,
            MinWidth = 36,
            Height = 32,
            VerticalAlignment = VerticalAlignment.Bottom,
        };
        var italicToggle = new ToggleButton
        {
            Content = new TextBlock { Text = "I", FontStyle = FontStyle.Italic },
            IsChecked = italic,
            MinWidth = 36,
            Height = 32,
            VerticalAlignment = VerticalAlignment.Bottom,
        };
        var underlineToggle = new ToggleButton
        {
            Content = new TextBlock { Text = "U", TextDecorations = TextDecorations.Underline },
            IsChecked = underline,
            MinWidth = 36,
            Height = 32,
            VerticalAlignment = VerticalAlignment.Bottom,
        };
        ToolTipService.SetToolTip(boldToggle, "Bold");
        ToolTipService.SetToolTip(italicToggle, "Italic");
        ToolTipService.SetToolTip(underlineToggle, "Underline");

        void SyncPreview()
        {
            var selFont = fontBox.SelectedItem?.ToString() ?? RichTextFonts[0];
            box.FontFamily = new FontFamily(selFont);
            box.FontWeight = boldToggle.IsChecked == true ? FontWeights.Bold : FontWeights.Normal;
            box.FontStyle = italicToggle.IsChecked == true ? FontStyle.Italic : FontStyle.Normal;
        }
        fontBox.SelectionChanged += (_, _) => SyncPreview();
        boldToggle.Click += (_, _) => SyncPreview();
        italicToggle.Click += (_, _) => SyncPreview();

        var styleRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            VerticalAlignment = VerticalAlignment.Bottom,
        };
        styleRow.Children.Add(fontBox);
        styleRow.Children.Add(sizeBox);
        styleRow.Children.Add(boldToggle);
        styleRow.Children.Add(italicToggle);
        styleRow.Children.Add(underlineToggle);

        var chosenColor = colorArgb;
        var colorRow = Row();
        var colorButtons = new List<(Button Btn, uint Argb)>();
        void HighlightColor()
        {
            foreach (var (b, a) in colorButtons)
            {
                b.BorderThickness = new Thickness(a == chosenColor ? 2 : 1);
                b.BorderBrush = a == chosenColor ? Brush(Accent) : Brush(Color.FromArgb(40, 128, 128, 128));
            }
        }
        foreach (var c in Palette)
        {
            uint argb = ((uint)c.A << 24) | ((uint)c.R << 16) | ((uint)c.G << 8) | c.B;
            var btn = Button(c.ToString(), null, () =>
            {
                chosenColor = argb;
                HighlightColor();
            });
            btn.Content = "●";
            btn.Foreground = Brush(c);
            colorButtons.Add((btn, argb));
            colorRow.Children.Add(btn);
        }
        HighlightColor();
        var panel = new StackPanel { Spacing = 8 };
        panel.Children.Add(box);
        panel.Children.Add(styleRow);
        panel.Children.Add(colorRow);
        var dialog = FeatureDialog(
            Loc.T("Object.TextTitle"),
            Loc.T("Sub.ObjectText"),
            "\uE8D2",
            Color.FromArgb(255, 0, 134, 120),
            panel,
            primary: Loc.T("Common.Save"),
            close: Loc.T("Common.Cancel"),
            defaultButton: ContentDialogButton.Primary,
            minWidth: 420
        );
        dialog.Opened += (_, _) =>
        {
            box.Focus(FocusState.Programmatic);
            box.SelectAll();
        };
        if (await ShowTrackedDialogAsync(dialog) != ContentDialogResult.Primary)
            return null;
        var text = box.Text.Trim();
        if (string.IsNullOrEmpty(text))
            return null;
        double chosenSize = double.TryParse(sizeBox.SelectedItem?.ToString(), out var s) ? s : fontSize;
        var chosenFont = fontBox.SelectedItem?.ToString();
        if (string.Equals(chosenFont, "Segoe UI", StringComparison.OrdinalIgnoreCase))
            chosenFont = null;
        return (
            text,
            chosenSize,
            chosenColor,
            chosenFont,
            boldToggle.IsChecked == true,
            italicToggle.IsChecked == true,
            underlineToggle.IsChecked == true
        );
    }

    private bool TryBeginObjectInteraction(PointerRoutedEventArgs e, Point screen)
    {
        if (_tool != Tool.Lasso || _selected.Count > 0)
            return false;
        var world = World(screen);
        var objects = CurrentObjects;

        if (_selectedObjectId is { } selId)
        {
            var sel = objects.FirstOrDefault(o => o.Id == selId);
            if (sel != null && _document.Layers.CanWrite(sel.Layer))
            {
                var handleScreen = Screen(new Point(sel.X + sel.Width, sel.Y + sel.Height));
                if (Distance(screen, handleScreen) <= 14)
                {
                    if (!_field.CapturePointer(e.Pointer))
                        return false;
                    _objectPointer = e.Pointer.PointerId;
                    _resizingObject = true;
                    _objectDragStart = world;
                    _objectSnapshot = sel;
                    _objectDragBeforeSnapshot = objects.ToList();
                    e.Handled = true;
                    return true;
                }
            }
        }

        for (int i = objects.Count - 1; i >= 0; i--)
        {
            var obj = objects[i];
            if (!_document.Layers.CanWrite(obj.Layer))
                continue;
            if (obj.Bounds.Contains(world))
            {
                if (!_field.CapturePointer(e.Pointer))
                    return false;
                _selectedObjectId = obj.Id;
                _objectPointer = e.Pointer.PointerId;
                _resizingObject = false;
                _objectDragStart = world;
                _objectSnapshot = obj;
                _objectDragBeforeSnapshot = objects.ToList();
                ShowObjectActions(obj);
                Refresh();
                e.Handled = true;
                return true;
            }
        }

        if (_selectedObjectId != null)
        {
            ClearObjectSelection();
            Refresh();
        }
        return false;
    }

    private bool TryMoveObjectInteraction(uint pointerId, Point screen)
    {
        if (_objectPointer != pointerId || _objectSnapshot == null)
            return false;
        var world = World(screen);
        double dx = world.X - _objectDragStart.X;
        double dy = world.Y - _objectDragStart.Y;
        var updated = _resizingObject
            ? _objectSnapshot with
            {
                Width = Math.Clamp(_objectSnapshot.Width + dx, 24, 20_000),
                Height = Math.Clamp(_objectSnapshot.Height + dy, 24, 20_000),
            }
            : _objectSnapshot with
            {
                X = _objectSnapshot.X + dx,
                Y = _objectSnapshot.Y + dy,
            };
        int idx = CurrentObjects.FindIndex(o => o.Id == updated.Id);
        if (idx >= 0)
            CurrentObjects[idx] = updated;
        UpdateObjectVisuals();
        DrawOverlay();
        return true;
    }

    private bool TryEndObjectInteraction(uint pointerId)
    {
        if (_objectPointer != pointerId)
            return false;
        var before = _objectDragBeforeSnapshot;
        var orig = _objectSnapshot;
        _objectPointer = null;
        _resizingObject = false;
        _objectSnapshot = null;
        _objectDragBeforeSnapshot = null;
        if (before != null && orig != null && CurrentObjects.FirstOrDefault(o => o.Id == orig.Id) is { } now && now != orig)
            PushObjectsUndoSnapshot(before, CurrentObjects);
        ObjectsChanged();
        return true;
    }

    private void ShowObjectActions(CanvasObject obj)
    {
        if (_objectActions != null)
            View.Children.Remove(_objectActions);
        var row = Row();
        if (obj.Kind == CanvasObjectKind.Image && !string.IsNullOrWhiteSpace(obj.LatexSource))
        {
            row.Children.Add(Button(Loc.T("Math.EditLatex"), "\uE70F", () =>
            {
                if (!CanEdit)
                    return;
                var cur = CurrentObjects.FirstOrDefault(o => o.Id == obj.Id);
                if (cur != null)
                    _ = InsertMathEquationAsync(cur);
            }));
        }
        else if (obj.Kind == CanvasObjectKind.Text)
        {
            row.Children.Add(Button(Loc.T("Object.EditText"), "\uE70F", async () =>
            {
                if (!CanEdit)
                    return;
                await Run(async () =>
                {
                    int idx = CurrentObjects.FindIndex(o => o.Id == obj.Id);
                    if (idx < 0)
                        return;
                    var cur = CurrentObjects[idx];
                    var edited = await EditTextDialog(
                        cur.Text ?? "",
                        cur.FontSize,
                        cur.ColorArgb,
                        cur.FontFamily,
                        cur.Bold,
                        cur.Italic,
                        cur.Underline
                    );
                    if (edited == null)
                        return;
                    var before = CurrentObjects.ToList();
                    CurrentObjects[idx] = cur with
                    {
                        Text = edited.Value.Text,
                        FontSize = edited.Value.FontSize,
                        ColorArgb = edited.Value.ColorArgb,
                        FontFamily = edited.Value.FontFamily,
                        Bold = edited.Value.Bold,
                        Italic = edited.Value.Italic,
                        Underline = edited.Value.Underline,
                    };
                    PushObjectsUndoSnapshot(before, CurrentObjects);
                    ObjectsChanged();
                });
            }));
        }
        row.Children.Add(Button(Loc.T("Object.Delete"), "\uE74D", () =>
        {
            if (!CanEdit)
                return;
            var before = CurrentObjects.ToList();
            CurrentObjects.RemoveAll(o => o.Id == obj.Id);
            PushObjectsUndoSnapshot(before, CurrentObjects);
            ClearObjectSelection();
            ObjectsChanged();
        }));
        _objectActions = Dock(row, HorizontalAlignment.Left, VerticalAlignment.Bottom,
            new Thickness(12, 0, 12, InPdf || _pageFormat != PageFormat.Infinite ? 58 : 12));
        View.Children.Add(_objectActions);
    }

    private void UpdateObjectVisuals()
    {
        _objectCamera.ScaleX = _objectCamera.ScaleY = _zoom;
        _objectCamera.TranslateX = _x;
        _objectCamera.TranslateY = _y;

        var objects = CurrentObjects;
        var activeIds = new HashSet<Guid>(objects.Count);
        bool dark = IsDarkBoard;

        foreach (var obj in objects)
        {
            if (!_document.Layers.IsVisible(obj.Layer))
                continue;
            activeIds.Add(obj.Id);
            if (!_objectElements.TryGetValue(obj.Id, out var element))
            {
                element = CreateObjectElement(obj);
                _objectElements[obj.Id] = element;
                _objectLayer.Children.Add(element);
            }
            UpdateObjectElement(element, obj, dark);
        }

        foreach (var staleId in _objectElements.Keys.Where(id => !activeIds.Contains(id)).ToArray())
        {
            _objectLayer.Children.Remove(_objectElements[staleId]);
            _objectElements.Remove(staleId);
        }
    }

    private FrameworkElement CreateObjectElement(CanvasObject obj)
    {
        if (obj.Kind == CanvasObjectKind.Image)
            return new Image { Stretch = Stretch.Fill };
        return new Border
        {
            Padding = new Thickness(4, 2, 4, 2),
            Child = new TextBlock { TextWrapping = TextWrapping.Wrap },
        };
    }

    private void UpdateObjectElement(FrameworkElement element, CanvasObject obj, bool dark)
    {
        Canvas.SetLeft(element, obj.X);
        Canvas.SetTop(element, obj.Y);
        element.Width = obj.Width;
        element.Height = obj.Height;

        if (obj.Kind == CanvasObjectKind.Image && element is Image img && obj.AssetName != null)
        {
            if (!_imageCache.TryGetValue(obj.AssetName, out var bitmap) && _assets.TryGet(obj.AssetName, out var bytes))
            {
                bitmap = new BitmapImage();
                using var stream = new MemoryStream(bytes, writable: false);
                bitmap.SetSource(stream.AsRandomAccessStream());
                _imageCache[obj.AssetName] = bitmap;
            }
            if (bitmap != null && img.Source != bitmap)
                img.Source = bitmap;
        }
        else if (obj.Kind == CanvasObjectKind.Text && element is Border border && border.Child is TextBlock tb)
        {
            var color = Color.FromArgb(
                (byte)(obj.ColorArgb >> 24),
                (byte)(obj.ColorArgb >> 16),
                (byte)(obj.ColorArgb >> 8),
                (byte)obj.ColorArgb
            );
            if (FluentInk.InkEngine.TileRenderer.ShouldAutoInvertForPaper(color, dark, out var mapped))
                color = mapped;
            tb.Text = obj.Text ?? "";
            tb.FontSize = obj.FontSize;
            tb.FontFamily = new FontFamily(string.IsNullOrWhiteSpace(obj.FontFamily) ? "Segoe UI" : obj.FontFamily);
            tb.FontWeight = obj.Bold ? FontWeights.Bold : FontWeights.Normal;
            tb.FontStyle = obj.Italic ? FontStyle.Italic : FontStyle.Normal;
            tb.TextDecorations = obj.Underline ? TextDecorations.Underline : TextDecorations.None;
            tb.Foreground = Brush(color);
        }
    }

    private void DrawSelectedObjectOverlay()
    {
        if (_selectedObjectId is not { } id)
            return;
        var obj = CurrentObjects.FirstOrDefault(o => o.Id == id);
        if (obj == null || !_document.Layers.IsVisible(obj.Layer))
        {
            ClearObjectSelection();
            return;
        }
        var tl = Screen(new Point(obj.X, obj.Y));
        var box = new Rectangle
        {
            Width = obj.Width * _zoom + 4,
            Height = obj.Height * _zoom + 4,
            Stroke = Brush(Accent),
            StrokeThickness = 1.5,
        };
        Canvas.SetLeft(box, tl.X - 2);
        Canvas.SetTop(box, tl.Y - 2);
        _selectionOverlay.Children.Add(box);

        var handle = new Ellipse
        {
            Width = 12,
            Height = 12,
            Fill = Brush(Colors.White),
            Stroke = Brush(Accent),
            StrokeThickness = 2,
        };
        Canvas.SetLeft(handle, tl.X + obj.Width * _zoom - 6);
        Canvas.SetTop(handle, tl.Y + obj.Height * _zoom - 6);
        _selectionOverlay.Children.Add(handle);
    }

    private void RemapObjectsLayers(byte[] oldToNew)
    {
        void RemapList(List<CanvasObject> list)
        {
            for (int i = list.Count - 1; i >= 0; i--)
            {
                var obj = list[i];
                byte mapped = obj.Layer < oldToNew.Length ? oldToNew[obj.Layer] : obj.Layer;
                if (mapped == byte.MaxValue)
                    list.RemoveAt(i);
                else
                    list[i] = obj with { Layer = mapped };
            }
        }
        if (InPdf)
        {
            foreach (var p in _pdfPages)
                if (p.Objects != null)
                    RemapList(p.Objects);
        }
        else
        {
            foreach (var p in _notebookPages)
                RemapList(p.Objects);
        }
        ClearObjectSelection();
    }
}
