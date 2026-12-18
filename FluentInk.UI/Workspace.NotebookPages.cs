using System.IO;
using FluentInk.Core;
using FluentInk.InkEngine;
using FluentInk.PdfEngine;
using FluentInk.UI.Services;
using Microsoft.Win32;
using Windows.Foundation;
using Windows.UI;
using Windows.UI.Text;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;

namespace FluentInk.UI;

internal sealed partial class Workspace
{
    private sealed class NotebookPage(InkDocument ink, List<CanvasObject>? objects = null, Paper? paper = null)
    {
        public InkDocument Ink { get; } = ink;
        public List<CanvasObject> Objects { get; } = objects ?? [];
        public Paper? Paper { get; set; } = paper;
    }

    private readonly List<NotebookPage> _notebookPages = [];
    private int _notebookPageIndex;
    private PageFormat _pageFormat = PageFormat.Infinite;
    private Border? _pageNavDock;
    private TextBlock? _notebookPageStatus;
    private Button? _nbPrev, _nbNext, _nbDelete;

    private void BuildNotebookPageBar()
    {
        var row = Row();
        _nbPrev = Button(Loc.T("Page.Prev"), "\uE76B", () => NavigateNotebookPage(_notebookPageIndex - 1));
        _notebookPageStatus = new TextBlock
        {
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(6, 0, 6, 0),
        };
        _nbNext = Button(Loc.T("Page.Next"), "\uE76C", () => NavigateNotebookPage(_notebookPageIndex + 1));
        var add = Button(Loc.T("Page.Add"), "\uE710", AddNotebookPage);
        var dup = Button(Loc.T("Page.Duplicate"), "\uE8C8", DuplicateNotebookPage);
        _nbDelete = Button(Loc.T("Page.Delete"), "\uE74D", DeleteNotebookPage);
        row.Children.Add(_nbPrev);
        row.Children.Add(_notebookPageStatus);
        row.Children.Add(_nbNext);
        row.Children.Add(add);
        row.Children.Add(dup);
        row.Children.Add(_nbDelete);

        _pageNavDock = Dock(row, HorizontalAlignment.Center, VerticalAlignment.Bottom, new Thickness(12));
        _pageNavDock.Visibility = Visibility.Collapsed;
        View.Children.Add(_pageNavDock);
        UpdateNotebookPageBar();
    }

    private void UpdateNotebookPageBar()
    {
        if (_pageNavDock == null || _notebookPageStatus == null)
            return;
        bool visible = !InPdf && !Presenting && _pageFormat != PageFormat.Infinite;
        _pageNavDock.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        if (!visible)
            return;
        _notebookPageStatus.Text = Loc.F("Page.StatusFormat", _notebookPageIndex + 1, _notebookPages.Count);
        _nbPrev!.IsEnabled = _notebookPageIndex > 0;
        _nbNext!.IsEnabled = _notebookPageIndex < _notebookPages.Count - 1;
        _nbDelete!.IsEnabled = _notebookPages.Count > 1;
    }

    private void NavigateNotebookPage(int index)
    {
        if (!CanEdit || InPdf || index < 0 || index >= _notebookPages.Count || index == _notebookPageIndex)
            return;
        ClearObjectSelection();
        _notebookPageIndex = index;
        var page = _notebookPages[index];
        if (page.Paper is { } paper)
            _paper = paper;
        BindInk(page.Ink);
        FitCurrentNotebookPage();
        UpdateNotebookPageBar();
        Refresh();
    }

    private void AddNotebookPage()
    {
        if (!CanEdit || InPdf || _notebookPages.Count >= FinkFile.MaxPages)
            return;
        ClearObjectSelection();
        var doc = new InkDocument(_document.Layers);
        int insertAt = _notebookPageIndex + 1;
        _notebookPages.Insert(insertAt, new NotebookPage(doc));
        _notebookPageIndex = insertAt;
        BindInk(doc);
        FitCurrentNotebookPage();
        MarkNotebookChanged();
        UpdateNotebookPageBar();
        Refresh();
    }

    private void DuplicateNotebookPage()
    {
        if (!CanEdit || InPdf || _notebookPages.Count >= FinkFile.MaxPages)
            return;
        ClearObjectSelection();
        var current = _notebookPages[_notebookPageIndex];
        var doc = new InkDocument(_document.Layers);
        var snap = (InkDocument.StrokeSnapshot)current.Ink.CaptureStrokes();
        doc.Load(snap.Select(s => s.Clone()).ToArray(), snap.GetLayerIndices());
        var objs = current.Objects.Select(o => o with { Id = Guid.NewGuid() }).ToList();
        int insertAt = _notebookPageIndex + 1;
        _notebookPages.Insert(insertAt, new NotebookPage(doc, objs, current.Paper));
        _notebookPageIndex = insertAt;
        BindInk(doc);
        FitCurrentNotebookPage();
        MarkNotebookChanged();
        UpdateNotebookPageBar();
        Refresh();
    }

    private async void DeleteNotebookPage()
    {
        if (!CanEdit || InPdf)
            return;
        if (_notebookPages.Count <= 1)
        {
            await Run(async () => await ShowNotice(Notice(Loc.T("Page.Delete"), Loc.T("Page.CannotDeleteLast"), NoticeTone.Info)));
            return;
        }
        ClearObjectSelection();
        _notebookPages.RemoveAt(_notebookPageIndex);
        _notebookPageIndex = Math.Min(_notebookPageIndex, _notebookPages.Count - 1);
        BindInk(_notebookPages[_notebookPageIndex].Ink);
        FitCurrentNotebookPage();
        MarkNotebookChanged();
        UpdateNotebookPageBar();
        Refresh();
    }

    private void SetPageFormat(PageFormat format)
    {
        if (!CanEdit || InPdf)
            return;
        _pageFormat = format;
        _a4 = format == PageFormat.A4;
        if (format == PageFormat.Infinite && _notebookPages.Count > 1)
        {
            _notebookPages.RemoveRange(1, _notebookPages.Count - 1);
            if (_notebookPageIndex != 0)
            {
                _notebookPageIndex = 0;
                BindInk(_notebookPages[0].Ink);
            }
        }
        ClearSelection();
        ClearObjectSelection();
        FitCurrentNotebookPage();
        MarkNotebookChanged();
        UpdateNotebookPageBar();
        Refresh();
    }

    private void FitCurrentNotebookPage()
    {
        if (PageFormatSizes.SizeOf(_pageFormat) is not { } size)
            return;
        double w = _field.ActualWidth;
        double h = _field.ActualHeight;
        if (w <= 0 || h <= 0)
            return;
        _zoom = Math.Clamp(Math.Min((w - 24) / size.Width, (h - 120) / size.Height), .125, 8);
        _x = (w - size.Width * _zoom) / 2;
        _y = (h - size.Height * _zoom) / 2;
    }

    private NotebookPageData[] CaptureNotebookPages() =>
        _notebookPages.Select(p =>
        {
            var snap = (InkDocument.StrokeSnapshot)p.Ink.CaptureStrokes();
            return new NotebookPageData(
                snap,
                snap.GetLayerIndices(),
                p.Objects.Count > 0 ? p.Objects.ToArray() : null,
                p.Paper?.ToString()
            );
        }).ToArray();

    private IReadOnlyDictionary<string, byte[]>? CaptureActiveAssets()
    {
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (InPdf)
        {
            foreach (var p in _pdfPages)
                if (p.Objects != null)
                    foreach (var o in p.Objects)
                        if (o.Kind == CanvasObjectKind.Image && o.AssetName != null)
                            used.Add(o.AssetName);
        }
        else
        {
            foreach (var p in _notebookPages)
                foreach (var o in p.Objects)
                    if (o.Kind == CanvasObjectKind.Image && o.AssetName != null)
                        used.Add(o.AssetName);
        }
        return used.Count == 0 ? null : _assets.Snapshot(used);
    }

    private async void NewNotebook()
    {
        if (!CanEdit)
            return;
        await Run(async () =>
        {
            if (InPdf && !await LeavePdf())
                return;

            bool hasContent = HasCurrentNotebookContent();
            var presets = new (string Key, string Glyph, BoardColor Board, Paper Paper, PageFormat Format)[]
            {
                ("NewNb.PresetChalk", "\uE771", BoardColor.ChalkGreen, Paper.Grid, PageFormat.Infinite),
                ("NewNb.PresetWhite", "\uE70F", BoardColor.Cream, Paper.Dots, PageFormat.Infinite),
                ("NewNb.PresetA4", "\uE8A5", BoardColor.White, Paper.Ruled, PageFormat.A4),
                ("NewNb.PresetSlide", "\uE786", BoardColor.ChalkGreen, Paper.White, PageFormat.Slide16x9),
            };
            var defBoard = GetConfiguredDefaultBoard();
            var defFormat = GetConfiguredDefaultPageFormat();
            int selectedPreset = Array.FindIndex(presets, p => p.Board == defBoard && p.Format == defFormat);
            if (selectedPreset < 0)
                selectedPreset = 0;
            bool discardAndCreate = false;

            var body = new StackPanel { Spacing = 12, HorizontalAlignment = HorizontalAlignment.Stretch };
            var teal = Color.FromArgb(255, 0, 134, 120);

            if (hasContent)
            {
                int totalStrokes = _notebookPages.Sum(p => p.Ink.Count);
                int totalObjects = _notebookPages.Sum(p => p.Objects.Count);
                string currentName = _path != null
                    ? Path.GetFileName(_path)
                    : (_sessions.Active?.DisplayName ?? Loc.T("App.Untitled"));

                var infoStack = new StackPanel { Spacing = 4 };
                var titleRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
                titleRow.Children.Add(new TextBlock
                {
                    Text = currentName,
                    FontSize = 14,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = _theme.TextPrimary,
                    VerticalAlignment = VerticalAlignment.Center,
                });
                if (_dirty)
                {
                    titleRow.Children.Add(new Border
                    {
                        CornerRadius = new CornerRadius(6),
                        Padding = new Thickness(7, 2, 7, 2),
                        Background = Brush(Color.FromArgb(_theme.IsDark ? (byte)130 : (byte)28, 202, 114, 24)),
                        VerticalAlignment = VerticalAlignment.Center,
                        Child = new TextBlock
                        {
                            Text = "● " + Loc.T("NewNb.UnsavedBadge"),
                            FontSize = 11,
                            FontWeight = FontWeights.SemiBold,
                            Foreground = Brush(_theme.IsDark ? Colors.White : Color.FromArgb(255, 178, 92, 10)),
                        },
                    });
                }
                infoStack.Children.Add(new TextBlock
                {
                    Text = Loc.T("NewNb.CurrentCard"),
                    FontSize = 11,
                    Foreground = _theme.TextSecondary,
                });
                infoStack.Children.Add(titleRow);
                infoStack.Children.Add(new TextBlock
                {
                    Text = Loc.F("NewNb.StatsFormat", _notebookPages.Count, totalStrokes, totalObjects),
                    FontSize = 12,
                    Foreground = _theme.TextSecondary,
                });
                body.Children.Add(DialogSectionCard(infoStack, _dirty ? Color.FromArgb(255, 202, 114, 24) : teal));
            }

            body.Children.Add(new TextBlock
            {
                Text = Loc.T("NewNb.PresetHeader"),
                FontSize = 12.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = _theme.TextPrimary,
            });

            var presetGrid = new Grid { ColumnSpacing = 8, RowSpacing = 8 };
            presetGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            presetGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            presetGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            presetGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var presetButtons = new Button[presets.Length];
            void PaintPresets()
            {
                for (int i = 0; i < presets.Length; i++)
                {
                    bool active = i == selectedPreset;
                    presetButtons[i].Background = active
                        ? _theme.ActiveChip
                        : Brush(Color.FromArgb(_theme.IsDark ? (byte)26 : (byte)12, 128, 140, 148));
                    presetButtons[i].BorderBrush = active ? _theme.AccentBrush : _theme.DockBorder;
                    presetButtons[i].BorderThickness = new Thickness(active ? 1.5 : 1);
                }
            }

            for (int i = 0; i < presets.Length; i++)
            {
                int idx = i;
                var p = presets[i];
                var chipRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
                chipRow.Children.Add(new FontIcon
                {
                    Glyph = p.Glyph,
                    FontFamily = new Windows.UI.Xaml.Media.FontFamily("Segoe MDL2 Assets"),
                    FontSize = 14,
                    Foreground = _theme.AccentBrush,
                });
                chipRow.Children.Add(new TextBlock
                {
                    Text = Loc.T(p.Key),
                    FontSize = 12.5,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = _theme.TextPrimary,
                    VerticalAlignment = VerticalAlignment.Center,
                });
                var btn = new Button
                {
                    Content = chipRow,
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    HorizontalContentAlignment = HorizontalAlignment.Left,
                    Padding = new Thickness(12, 9, 12, 9),
                    CornerRadius = new CornerRadius(10),
                };
                btn.Click += (_, _) =>
                {
                    selectedPreset = idx;
                    PaintPresets();
                };
                Grid.SetRow(btn, i / 2);
                Grid.SetColumn(btn, i % 2);
                presetButtons[i] = btn;
                presetGrid.Children.Add(btn);
            }
            PaintPresets();
            body.Children.Add(presetGrid);

            var dialog = FeatureDialog(
                Loc.T("NewNb.Title"),
                Loc.T("NewNb.Subtitle"),
                "\uE8A5",
                teal,
                body,
                primary: hasContent ? Loc.T("NewNb.KeepAndCreate") : Loc.T("NewNb.CreateFresh"),
                secondary: hasContent ? Loc.T("NewNb.SaveAndCreate") : "",
                close: Loc.T("Common.Back"),
                defaultButton: ContentDialogButton.Primary,
                minWidth: 420
            );

            if (hasContent)
            {
                var discardBtn = new Button
                {
                    Content = Loc.T("NewNb.DiscardAndCreate"),
                    Background = Brush(Colors.Transparent),
                    BorderThickness = new Thickness(0),
                    Foreground = Brush(Color.FromArgb(255, 204, 74, 65)),
                    FontSize = 12,
                    Padding = new Thickness(2, 4, 2, 4),
                    HorizontalAlignment = HorizontalAlignment.Left,
                };
                discardBtn.Click += (_, _) =>
                {
                    discardAndCreate = true;
                    dialog.Hide();
                };
                body.Children.Add(discardBtn);
            }

            var answer = await ShowNotice(dialog);
            var chosen = presets[selectedPreset];
            if (discardAndCreate)
            {
                await CreateSessionSlotCoreAsync(chosen.Board, chosen.Paper, chosen.Format, keepCurrent: false);
                return;
            }
            if (answer == ContentDialogResult.None)
                return;
            if (answer == ContentDialogResult.Secondary && hasContent)
            {
                if ((_path ?? PickSave()) is not { } savePath)
                    return;
                await Write(savePath);
                await CreateSessionSlotCoreAsync(chosen.Board, chosen.Paper, chosen.Format, keepCurrent: false);
                return;
            }
            if (answer == ContentDialogResult.Primary)
            {
                await CreateSessionSlotCoreAsync(chosen.Board, chosen.Paper, chosen.Format, keepCurrent: hasContent);
            }
        });
    }

    private async void ExportNotebookPdf()
    {
        if (!CanEdit || InPdf)
            return;
        await Run(async () =>
        {
            bool printWhite = false;
            if (EffectiveBoardColor != BoardColor.White)
            {
                var bgBox = new ComboBox
                {
                    Header = Loc.T("Board.Header"),
                    ItemsSource = new[] { Loc.T("Export.KeepBoardBg"), Loc.T("Export.PrintWhiteBg") },
                    SelectedIndex = 0,
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                };
                var dialog = FeatureDialog(
                    Loc.T("Export.NotebookPdfTitle"),
                    Loc.T("Sub.NotebookPdf"),
                    "\uEA90",
                    Windows.UI.Color.FromArgb(255, 0, 134, 120),
                    bgBox,
                    primary: Loc.T("Common.Continue"),
                    close: Loc.T("Common.Cancel"),
                    defaultButton: ContentDialogButton.Primary,
                    minWidth: 340
                );
                if (await ShowNotice(dialog) != ContentDialogResult.Primary)
                    return;
                printWhite = bgBox.SelectedIndex == 1;
            }
            await SaveNotebookPdfWithPickerAsync(printWhite);
        });
    }
}
