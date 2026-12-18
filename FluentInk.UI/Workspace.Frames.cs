using System.IO;
using FluentInk.InkEngine;
using FluentInk.PdfEngine;
using FluentInk.UI.Services;
using Microsoft.Win32;
using RBush;
using Windows.Foundation;
using Windows.UI;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;

namespace FluentInk.UI;

internal sealed partial class Workspace
{
    private readonly List<CanvasFrame> _frames = [];
    private readonly Canvas _frameOutlines = new() { IsHitTestVisible = false };
    private readonly List<(Border Box, Border Caption)> _frameVisuals = [];
    private Border? _framePanel;
    private ComboBox? _framePicker;
    private Button? _frameButton,
        _frameLocate,
        _frameRename,
        _frameEarlier,
        _frameLater,
        _frameRemove,
        _frameExport;
    private bool _framePanelOpen,
        _syncingFramePicker;
    private int _selectedFrame = -1,
        _presentationFrameIndex = -1;
    private bool HasFrameCanvas => !InPdf && !_a4;
    private CanvasFrame? ActivePresentationFrame =>
        Presenting
        && HasFrameCanvas
        && _presentationFrameIndex >= 0
        && _presentationFrameIndex < _frames.Count
            ? _frames[_presentationFrameIndex]
            : null;

    private void BuildFrameControls(StackPanel status)
    {
        _frameButton = Button("Khung 16:9", null, ToggleFramePanel);
        status.Children.Add(_frameButton);
        var column = new StackPanel { Width = 222, Spacing = 6 };
        _framePicker = new ComboBox
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            PlaceholderText = "Chọn khung",
        };
        Windows.UI.Xaml.Automation.AutomationProperties.SetName(_framePicker, "Khung trên canvas");
        _framePicker.SelectionChanged += (_, _) =>
        {
            if (!_syncingFramePicker && CanEdit && _framePicker.SelectedIndex >= 0)
                SelectFrame(_framePicker.SelectedIndex);
        };
        column.Children.Add(_framePicker);
        var actions = Row();
        actions.Children.Add(Button("Thêm khung từ vùng đang xem", "\uE710", AddFrame));
        _frameLocate = Button("Đến khung đang chọn", "\uE81D", () =>
        {
            if (CanEdit)
                SelectFrame(_selectedFrame);
        });
        _frameRename = Button("Đổi tên khung", "\uE70F", RenameFrame);
        _frameEarlier = Button("Đưa khung lên trước", "\uE74A", () => MoveFrame(-1));
        _frameLater = Button("Đưa khung xuống sau", "\uE74B", () => MoveFrame(1));
        _frameRemove = Button("Bỏ khung", "\uE74D", RemoveFrame);
        actions.Children.Add(_frameLocate);
        actions.Children.Add(_frameRename);
        actions.Children.Add(_frameEarlier);
        actions.Children.Add(_frameLater);
        actions.Children.Add(_frameRemove);
        column.Children.Add(actions);
        _frameExport = Button("Xuất PDF…", null, () => { });
        _frameExport.Click += (_, _) =>
            ShowMenu(
                _frameExport,
                [
                    ("Xuất khung đang chọn", () => ExportFrames(true)),
                    ("Xuất tất cả khung", () => ExportFrames(false)),
                ]
            );
        column.Children.Add(_frameExport);
        _framePanel = Dock(
            column,
            HorizontalAlignment.Left,
            VerticalAlignment.Top,
            new Thickness(12, 92, 0, 0)
        );
        _framePanel.Visibility = Visibility.Collapsed;
        View.Children.Add(_framePanel);
        _field.Children.Add(_frameOutlines);
        SyncFramePicker();
    }

    private void ToggleFramePanel()
    {
        if (!CanEdit || !HasFrameCanvas)
            return;
        _framePanelOpen = !_framePanelOpen;
        Refresh();
    }

    private void AddFrame()
    {
        if (!CanEdit || !HasFrameCanvas || _frames.Count >= CanvasFrame.Limit)
            return;
        var (left, top, width, height) = FrameViewport();
        double worldWidth = Math.Clamp(
            Math.Min(width, height * CanvasFrame.AspectRatio) * .8 / _zoom,
            CanvasFrame.MinWidth,
            CanvasFrame.MaxWidth
        );
        var center = World(new Point(left + width / 2, top + height / 2));
        int number = _frames.Count + 1;
        while (_frames.Any(f => f.Name == $"Khung {number}"))
            number++;
        var frame = new CanvasFrame(
            $"Khung {number}",
            center.X - worldWidth / 2,
            center.Y - worldWidth / CanvasFrame.AspectRatio / 2,
            worldWidth
        );
        if (!frame.IsValid())
            return;
        _frames.Add(frame);
        _selectedFrame = _frames.Count - 1;
        FrameListChanged();
    }

    private async void RenameFrame()
    {
        if (!CanEdit || !HasFrameCanvas || _selectedFrame < 0)
            return;
        int index = _selectedFrame;
        await Run(async () =>
        {
            var frame = _frames[index];
            var name = new TextBox
            {
                Text = frame.Name,
                MaxLength = CanvasFrame.NameLimit,
                PlaceholderText = "Tên khung",
            };
            var dialog = FeatureDialog(
                "Đổi tên khung",
                Loc.T("Sub.Frame"),
                "\uE7FB",
                Color.FromArgb(255, 0, 134, 120),
                name,
                primary: Loc.T("Common.Save"),
                close: Loc.T("Common.Cancel"),
                defaultButton: ContentDialogButton.Primary,
                minWidth: 340
            );
            if (await dialog.ShowAsync() != ContentDialogResult.Primary)
                return;
            var renamed = frame with { Name = name.Text.Trim() };
            if (!renamed.IsValid() || renamed == frame)
                return;
            _frames[index] = renamed;
            FrameListChanged();
        });
    }

    private void MoveFrame(int delta)
    {
        if (!CanEdit || !HasFrameCanvas || _selectedFrame < 0)
            return;
        int next = _selectedFrame + delta;
        if (next < 0 || next >= _frames.Count)
            return;
        (_frames[_selectedFrame], _frames[next]) = (_frames[next], _frames[_selectedFrame]);
        _selectedFrame = next;
        FrameListChanged();
    }

    private void RemoveFrame()
    {
        if (!CanEdit || !HasFrameCanvas || _selectedFrame < 0)
            return;
        _frames.RemoveAt(_selectedFrame);
        _selectedFrame = Math.Min(_selectedFrame, _frames.Count - 1);
        FrameListChanged();
    }

    private void FrameListChanged()
    {
        MarkNotebookChanged();
        RebuildFrameOutlines();
        SyncFramePicker();
        Refresh();
    }

    private void RestoreFrames(IReadOnlyList<CanvasFrame>? frames)
    {
        _frames.Clear();
        if (frames != null)
            _frames.AddRange(frames);
        _selectedFrame = _frames.Count == 0 ? -1 : 0;
        _framePanelOpen = false;
        RebuildFrameOutlines();
        SyncFramePicker();
    }

    private void SyncFramePicker()
    {
        if (_framePicker == null)
            return;
        _syncingFramePicker = true;
        _framePicker.ItemsSource = _frames
            .Select((frame, index) => $"{index + 1}. {frame.Name}")
            .ToArray();
        _framePicker.SelectedIndex = _selectedFrame;
        _syncingFramePicker = false;
        UpdateFrameActions();
    }

    private void UpdateFrameActions()
    {
        bool selected = _selectedFrame >= 0;
        _frameLocate!.IsEnabled = _frameRename!.IsEnabled = _frameRemove!.IsEnabled = selected;
        _frameEarlier!.IsEnabled = _selectedFrame > 0;
        _frameLater!.IsEnabled = selected && _selectedFrame < _frames.Count - 1;
        _frameExport!.IsEnabled = _frames.Count > 0;
    }

    private void SelectFrame(int index)
    {
        if (index < 0 || index >= _frames.Count)
            return;
        _selectedFrame = index;
        FitCanvasFrame(_frames[index]);
        UpdateFrameActions();
        Refresh();
    }

    private (double Left, double Top, double Width, double Height) FrameViewport()
    {
        double w = _field.ActualWidth,
            h = _field.ActualHeight;
        double left = !Presenting && HasFrameCanvas && _framePanelOpen && w >= 660 ? 258 : 0;
        double top = Presenting ? 34 : 68;
        return (left, top, Math.Max(1, w - left), Math.Max(1, h - top - (Presenting ? 84 : 54)));
    }

    private void FitCanvasFrame(CanvasFrame frame)
    {
        var (left, top, width, height) = FrameViewport();
        _zoom = Math.Clamp(
            Math.Min((width - 24) / frame.Width, (height - 16) / frame.Height),
            Presenting ? .005 : .125,
            8
        );
        _x = left + (width - frame.Width * _zoom) / 2 - frame.X * _zoom;
        _y = top + (height - frame.Height * _zoom) / 2 - frame.Y * _zoom;
    }

    private void RebuildFrameOutlines()
    {
        _frameVisuals.Clear();
        _frameOutlines.Children.Clear();
        foreach (var frame in _frames)
        {
            var border = new Border { BorderThickness = new Thickness(1) };
            var caption = new Border
            {
                Background = Brush(Color.FromArgb(235, 238, 247, 245)),
                Padding = new Thickness(6, 2, 6, 2),
                CornerRadius = new CornerRadius(4),
                Child = new TextBlock
                {
                    Text = frame.Name,
                    MaxWidth = 176,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                },
            };
            _frameVisuals.Add((border, caption));
            _frameOutlines.Children.Add(border);
            _frameOutlines.Children.Add(caption);
        }
    }

    private void UpdateFrameVisuals(double width, double height)
    {
        if (_framePanel == null)
            return;
        bool show = HasFrameCanvas && !Presenting;
        _framePanel.Visibility =
            show && _framePanelOpen ? Visibility.Visible : Visibility.Collapsed;
        _frameButton!.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        _frameOutlines.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        if (!show)
            return;
        for (int i = 0; i < _frames.Count; i++)
        {
            var frame = _frames[i];
            var (box, caption) = _frameVisuals[i];
            var p = Screen(new Point(frame.X, frame.Y));
            double w = frame.Width * _zoom,
                h = frame.Height * _zoom;
            var visible = p.X < width && p.X + w > 0 && p.Y < height && p.Y + h > 0;
            box.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
            caption.Visibility =
                visible && p.X >= 0 && p.Y >= 22 ? Visibility.Visible : Visibility.Collapsed;
            if (!visible)
                continue;
            var color =
                i == _selectedFrame
                    ? Color.FromArgb(255, 0, 121, 112)
                    : Color.FromArgb(255, 87, 127, 123);
            if ((box.BorderBrush as Windows.UI.Xaml.Media.SolidColorBrush)?.Color != color)
                box.BorderBrush = Brush(color);
            box.Width = w;
            box.Height = h;
            Canvas.SetLeft(box, p.X);
            Canvas.SetTop(box, p.Y);
            Canvas.SetLeft(caption, p.X);
            Canvas.SetTop(caption, p.Y - 22);
        }
    }

    private async void ExportFrames(bool selectedOnly)
    {
        if (
            !CanEdit
            || !HasFrameCanvas
            || _frames.Count == 0
            || (selectedOnly && _selectedFrame < 0)
        )
            return;
        if (!RequirePremium(Loc.T("Premium.FeatExportFrames")))
            return;
        var dialog = new SaveFileDialog
        {
            Filter = PdfFilter,
            DefaultExt = ".pdf",
            FileName =
                (_path == null ? "FluentInk" : Path.GetFileNameWithoutExtension(_path))
                + "-khung.pdf",
        };
        if (dialog.ShowDialog(_window) != true)
            return;
        await Run(async () =>
        {
            IEnumerable<CanvasFrame> frames = selectedOnly ? [_frames[_selectedFrame]] : _frames;
            var pages = FrameExportPages(frames);
            bool dark = IsDarkBoard;
            await Task.Run(() => PdfExport.SaveCanvas(dialog.FileName, pages, dark));
        });
    }

    private PdfExport.CanvasPage[] FrameExportPages(IEnumerable<CanvasFrame> frames)
    {
        var assets = CaptureActiveAssets();
        var objects = CurrentObjects.Where(o => _document.Layers.IsVisible(o.Layer)).ToArray();
        return frames
            .Select(frame => new PdfExport.CanvasPage(
                frame.Name,
                frame.Bounds,
                InkDocument
                    .InPaintOrder(
                        _document.Query(
                            new Envelope(
                                frame.X,
                                frame.Y,
                                frame.X + frame.Width,
                                frame.Y + frame.Height
                            )
                        )
                    )
                    .Select(item => item.Value)
                    .ToArray(),
                objects.Where(o => o.Bounds.Left < frame.Bounds.Right && o.Bounds.Right > frame.Bounds.Left
                    && o.Bounds.Top < frame.Bounds.Bottom && o.Bounds.Bottom > frame.Bounds.Top).ToArray(),
                assets
            ))
            .ToArray();
    }

    private void MovePresentationFrame(int delta)
    {
        int next = _presentationFrameIndex + delta;
        if (ActivePresentationFrame == null || next < 0 || next >= _frames.Count)
            return;
        ClearPresentationEffects();
        _presentationFrameIndex = next;
        FitCanvasFrame(_frames[next]);
        Refresh();
    }
}
