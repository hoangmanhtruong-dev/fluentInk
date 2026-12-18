using System.Diagnostics;
using System.IO;
using FluentInk.Core;
using FluentInk.InkEngine;
using FluentInk.UI.Services;
using Microsoft.Win32;
using Windows.UI;
using Windows.UI.Input.Inking;
using Windows.UI.Text;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;

namespace FluentInk.UI;

internal sealed partial class Workspace
{
    private string? _pdfLibraryPath;
    private LibraryStore Library => new(Path.Combine(_folder, "Library"));
    private LibraryThumbnailCache ThumbCache => new(Path.Combine(_folder, "Library"));

    private void UpdateSavedNotebookThumbnail(string path, NotebookView view, InkLayerState? layers, IReadOnlyList<InkStroke> strokes, IReadOnlyList<CanvasObject>? objects)
    {
        try
        {
            if (File.Exists(path) && FinkProtection.IsProtected(path))
                return;
            var nb = new Notebook(view, strokes, layers, null, objects);
            var png = LibraryThumbnailCache.RenderNotebookThumbnailPng(nb);
            ThumbCache.SaveThumbnail(path, png);
        }
        catch { }
    }

    private void RestorePdfLocation(string path, LibraryEntry? position, int page)
    {
        _pdfLibraryPath = path;
        if (position is { } saved && saved.Page == page)
        {
            (_zoom, _x, _y) = (saved.Zoom, saved.X, saved.Y);
            Refresh();
        }
        RememberCurrentLocation();
    }

    private void RememberCurrentLocation()
    {
        var library = Library;
        try
        {
            if (_path is { } notebook)
            {
                var view = _notebook?.View ?? State();
                var entry = library.Find(notebook);
                library.Save(new(
                    notebook, "Sổ", _notebookPageIndex, view.Zoom, view.X, view.Y,
                    InPdf ? entry?.LastOpened ?? DateTimeOffset.UtcNow : DateTimeOffset.UtcNow,
                    entry?.Pinned ?? false,
                    entry?.Folder,
                    entry?.Tags));
            }
            if (InPdf && _pdfLibraryPath is { } pdf)
            {
                var entry = library.Find(pdf);
                library.Save(new(
                    pdf, "PDF", _pdfIndex, _zoom, _x, _y, DateTimeOffset.UtcNow,
                    entry?.Pinned ?? false,
                    entry?.Folder,
                    entry?.Tags));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Trace.TraceWarning("Library: {0}", ex.Message);
        }
    }

    private static bool SafeIsProtected(string path)
    {
        try
        {
            return File.Exists(path)
                && Path.GetExtension(path).Equals(".fink", StringComparison.OrdinalIgnoreCase)
                && FinkProtection.IsProtected(path);
        }
        catch
        {
            return false;
        }
    }

    private static string FormatRelativeTime(DateTimeOffset when)
    {
        var diff = DateTimeOffset.UtcNow - when.ToUniversalTime();
        if (diff.TotalMinutes < 1)
            return Loc.T("Library.TimeJustNow");
        if (diff.TotalHours < 1)
            return Loc.F("Library.TimeMinutesAgo", Math.Max(1, (int)diff.TotalMinutes));
        if (diff.TotalDays < 1)
            return Loc.F("Library.TimeHoursAgo", Math.Max(1, (int)diff.TotalHours));
        if (diff.TotalDays < 2)
            return Loc.T("Library.TimeYesterday");
        if (diff.TotalDays < 30)
            return Loc.F("Library.TimeDaysAgo", (int)diff.TotalDays);
        return when.ToLocalTime().ToString("d");
    }

    private static string AbbreviateFolderPath(string filePath)
    {
        string? dir = Path.GetDirectoryName(filePath);
        if (string.IsNullOrWhiteSpace(dir))
            return "";
        return dir.Length <= 48 ? dir : "…" + dir[^47..];
    }

    private async void ShowLibrary()
    {
        if (!CanEdit)
            return;
        RememberCurrentLocation();
        var library = Library;
        string? openPath = null;
        bool browse = false, recovery = false;
        string? versionPath = null;
        LibraryEntry? editMetaEntry = null;

        await Run(async () =>
        {
            var search = new TextBox
            {
                PlaceholderText = Loc.T("Library.SearchHeader"),
                HorizontalAlignment = HorizontalAlignment.Stretch,
            };
            var browseBtn = Button(Loc.T("Library.Browse"), "\uE8E5", () => { });
            var cleanBtn = Button(Loc.T("Library.CleanMissing"), "\uE74D", () => { });
            var draftsBtn = Button(Loc.T("Library.RecoverDrafts"), "\uE777", () => { });
            draftsBtn.IsEnabled = !InPdf && !_dirty && _notebookDraft.Path == null && _pdfDraft.Path == null;
            bool galleryView = _settings?.Data.LibraryGalleryView ?? true;
            var listModeBtn = Button(Loc.T("Library.ViewList"), "\uE8FD", () => { });
            var galleryModeBtn = Button(Loc.T("Library.ViewGallery"), "\uF0E2", () => { });

            var topBar = new Grid { ColumnSpacing = 6 };
            topBar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            topBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            topBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            topBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            topBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            topBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Grid.SetColumn(browseBtn, 1);
            Grid.SetColumn(cleanBtn, 2);
            Grid.SetColumn(draftsBtn, 3);
            Grid.SetColumn(listModeBtn, 4);
            Grid.SetColumn(galleryModeBtn, 5);
            topBar.Children.Add(search);
            topBar.Children.Add(browseBtn);
            topBar.Children.Add(cleanBtn);
            topBar.Children.Add(draftsBtn);
            topBar.Children.Add(listModeBtn);
            topBar.Children.Add(galleryModeBtn);

            var chipBar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
            var chipScroll = new ScrollViewer
            {
                Content = chipBar,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            };

            var cardsHost = new StackPanel { Spacing = 8, HorizontalAlignment = HorizontalAlignment.Stretch };
            var cardsScroll = new ScrollViewer
            {
                Content = cardsHost,
                MaxHeight = 330,
                MinHeight = 180,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            };

            var status = new TextBlock
            {
                TextWrapping = TextWrapping.Wrap,
                Foreground = Brush(Color.FromArgb(255, 204, 74, 65)),
                FontSize = 12,
                Visibility = Visibility.Collapsed,
            };

            var panel = new StackPanel { Spacing = 10, HorizontalAlignment = HorizontalAlignment.Stretch };
            panel.Children.Add(topBar);
            panel.Children.Add(chipScroll);
            panel.Children.Add(status);
            panel.Children.Add(cardsScroll);

            var dialog = FeatureDialog(
                Loc.T("Library.Title"),
                Loc.T("Sub.Library"),
                "\uE8F1",
                Color.FromArgb(255, 0, 134, 120),
                panel,
                close: Loc.T("Common.Close"),
                defaultButton: ContentDialogButton.Close,
                minWidth: 590,
                maxHeight: 520
            );

            LibraryFilterKind activeFilter = LibraryFilterKind.All;
            string? activeFolder = null;
            string? selectedPath = null;
            bool fillingLibrary = false;
            var thumbCts = new CancellationTokenSource();
            var thumbTasks = new List<Task>();
            var thumbCache = ThumbCache;

            void TryOpenEntry(LibraryEntry entry)
            {
                if (!File.Exists(entry.Path))
                {
                    status.Text = Loc.T("Library.MissingFile");
                    status.Visibility = Visibility.Visible;
                    return;
                }
                openPath = entry.Path;
                dialog.Hide();
            }

            Button MakeFilterChip(string text, bool isSelected, Action onClick)
            {
                var chip = new Button
                {
                    Content = text,
                    FontSize = 12,
                    FontWeight = isSelected ? FontWeights.SemiBold : FontWeights.Normal,
                    Padding = new Thickness(11, 4, 11, 4),
                    MinHeight = 28,
                    CornerRadius = new CornerRadius(14),
                    Background = isSelected
                        ? _theme.ActiveChip
                        : Brush(Color.FromArgb(_theme.IsDark ? (byte)28 : (byte)14, 128, 140, 148)),
                    BorderBrush = isSelected ? _theme.AccentBrush : _theme.DockBorder,
                    BorderThickness = new Thickness(isSelected ? 1.5 : 1),
                    Foreground = _theme.TextPrimary,
                };
                chip.Click += (_, _) => onClick();
                return chip;
            }

            void Fill(string? keepSelected = null)
            {
                if (fillingLibrary)
                    return;
                fillingLibrary = true;
                try
                {
                    if (keepSelected != null)
                        selectedPath = keepSelected;

                    var all = library.List();
                    var folders = all.Select(e => e.Folder)
                        .Where(f => !string.IsNullOrWhiteSpace(f))
                        .Distinct(StringComparer.CurrentCultureIgnoreCase)
                        .OrderBy(f => f)
                        .ToList();
                    if (activeFilter == LibraryFilterKind.Folder && (activeFolder == null || !folders.Contains(activeFolder, StringComparer.CurrentCultureIgnoreCase)))
                    {
                        activeFilter = LibraryFilterKind.All;
                        activeFolder = null;
                    }

                    // Rebuild horizontal Filter Chips (no ComboBox ItemsSource mutation -> zero recursion).
                    chipBar.Children.Clear();
                    chipBar.Children.Add(MakeFilterChip(Loc.T("Library.FilterAll"), activeFilter == LibraryFilterKind.All, () =>
                    {
                        activeFilter = LibraryFilterKind.All;
                        activeFolder = null;
                        Fill();
                    }));
                    chipBar.Children.Add(MakeFilterChip("★ " + Loc.T("Library.FilterPinned"), activeFilter == LibraryFilterKind.Pinned, () =>
                    {
                        activeFilter = LibraryFilterKind.Pinned;
                        activeFolder = null;
                        Fill();
                    }));
                    chipBar.Children.Add(MakeFilterChip(Loc.T("Library.FilterNotebook"), activeFilter == LibraryFilterKind.Notebook, () =>
                    {
                        activeFilter = LibraryFilterKind.Notebook;
                        activeFolder = null;
                        Fill();
                    }));
                    chipBar.Children.Add(MakeFilterChip(Loc.T("Library.FilterPdf"), activeFilter == LibraryFilterKind.Pdf, () =>
                    {
                        activeFilter = LibraryFilterKind.Pdf;
                        activeFolder = null;
                        Fill();
                    }));
                    foreach (var folderName in folders)
                    {
                        string f = folderName!;
                        bool isThis = activeFilter == LibraryFilterKind.Folder
                            && string.Equals(activeFolder, f, StringComparison.CurrentCultureIgnoreCase);
                        chipBar.Children.Add(MakeFilterChip("📁 " + f, isThis, () =>
                        {
                            activeFilter = LibraryFilterKind.Folder;
                            activeFolder = f;
                            Fill();
                        }));
                    }

                    var filtered = LibraryStore.FilterEntries(all, activeFilter, activeFolder, search.Text);
                    if (filtered.Length > 0 && (selectedPath == null || !filtered.Any(e => e.Path.Equals(selectedPath, StringComparison.OrdinalIgnoreCase))))
                        selectedPath = filtered[0].Path;
                    else if (filtered.Length == 0)
                        selectedPath = null;

                    cardsHost.Children.Clear();
                    if (filtered.Length == 0)
                    {
                        bool hasFilter = activeFilter != LibraryFilterKind.All || !string.IsNullOrWhiteSpace(search.Text);
                        cardsHost.Children.Add(BuildLibraryEmptyState(
                            hasFilter,
                            onBrowse: () => { browse = true; dialog.Hide(); },
                            onClearFilter: () =>
                            {
                                activeFilter = LibraryFilterKind.All;
                                activeFolder = null;
                                search.Text = "";
                                Fill();
                            }));
                        return;
                    }

                    listModeBtn.Background = !galleryView ? _theme.ActiveChip : Brush(Colors.Transparent);
                    galleryModeBtn.Background = galleryView ? _theme.ActiveChip : Brush(Colors.Transparent);

                    if (galleryView)
                    {
                        var grid = new Grid { ColumnSpacing = 10, RowSpacing = 10, HorizontalAlignment = HorizontalAlignment.Stretch };
                        const int Cols = 3;
                        for (int c = 0; c < Cols; c++)
                            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                        int rows = (filtered.Length + Cols - 1) / Cols;
                        for (int r = 0; r < rows; r++)
                            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

                        for (int i = 0; i < filtered.Length; i++)
                        {
                            var entry = filtered[i];
                            bool isSelected = selectedPath != null
                                && entry.Path.Equals(selectedPath, StringComparison.OrdinalIgnoreCase);
                            var gCard = BuildLibraryGalleryCard(
                                entry,
                                isSelected,
                                thumbCache,
                                thumbCts.Token,
                                onSelect: () => Fill(entry.Path),
                                onOpen: () => TryOpenEntry(entry),
                                onTogglePin: () =>
                                {
                                    library.Save(entry with { Pinned = !entry.Pinned });
                                    Fill(entry.Path);
                                },
                                onFolderTag: () =>
                                {
                                    editMetaEntry = entry;
                                    dialog.Hide();
                                },
                                onVersions: () =>
                                {
                                    versionPath = entry.Path;
                                    dialog.Hide();
                                },
                                onRemove: () =>
                                {
                                    library.Delete(entry.Path);
                                    Fill();
                                },
                                thumbTasks: thumbTasks);
                            Grid.SetRow(gCard, i / Cols);
                            Grid.SetColumn(gCard, i % Cols);
                            grid.Children.Add(gCard);
                        }
                        cardsHost.Children.Add(grid);
                    }
                    else
                    {
                        foreach (var entry in filtered)
                        {
                            bool isSelected = selectedPath != null
                                && entry.Path.Equals(selectedPath, StringComparison.OrdinalIgnoreCase);
                            cardsHost.Children.Add(BuildLibraryCard(
                                entry,
                                isSelected,
                                onSelect: () => Fill(entry.Path),
                                onOpen: () => TryOpenEntry(entry),
                                onTogglePin: () =>
                                {
                                    library.Save(entry with { Pinned = !entry.Pinned });
                                    Fill(entry.Path);
                                },
                                onFolderTag: () =>
                                {
                                    editMetaEntry = entry;
                                    dialog.Hide();
                                },
                                onVersions: () =>
                                {
                                    versionPath = entry.Path;
                                    dialog.Hide();
                                },
                                onRemove: () =>
                                {
                                    library.Delete(entry.Path);
                                    Fill();
                                }));
                        }
                    }
                }
                finally
                {
                    fillingLibrary = false;
                }
            }

            listModeBtn.Click += (_, _) =>
            {
                if (!galleryView) return;
                galleryView = false;
                _settings?.Update(s => s with { LibraryGalleryView = false });
                Fill();
            };
            galleryModeBtn.Click += (_, _) =>
            {
                if (galleryView) return;
                galleryView = true;
                _settings?.Update(s => s with { LibraryGalleryView = true });
                Fill();
            };
            browseBtn.Click += (_, _) => { browse = true; dialog.Hide(); };
            cleanBtn.Click += (_, _) =>
            {
                library.CleanMissing();
                status.Visibility = Visibility.Collapsed;
                Fill();
            };
            draftsBtn.Click += (_, _) => { recovery = true; dialog.Hide(); };
            search.TextChanged += (_, _) => Fill();

            Fill();
            dialog.Opened += (_, _) => search.Focus(FocusState.Programmatic);
            try
            {
                await ShowNotice(dialog);
            }
            finally
            {
                thumbCts.Cancel();
                if (thumbTasks.Count > 0)
                {
                    try { await Task.WhenAll(thumbTasks).WaitAsync(TimeSpan.FromMilliseconds(1500)); }
                    catch { }
                }
                thumbCts.Dispose();
            }
        });

        if (_closeAfterOperation)
            return;
        if (editMetaEntry != null)
        {
            if (RequirePremium(Loc.T("Library.FolderTag")))
                await EditLibraryMetadata(library, editMetaEntry);
            return;
        }
        if (versionPath != null)
        {
            await ShowVersionHistoryAsync(versionPath);
            return;
        }
        if (openPath != null)
            await OpenInteractiveFilesAsync([openPath]);
        else if (browse)
            OpenFile();
        else if (recovery)
            await Run(RecoverWorkspaceDrafts);
    }

    private Border BuildLibraryEmptyState(bool hasFilter, Action onBrowse, Action onClearFilter)
    {
        var stack = new StackPanel
        {
            Spacing = 8,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Padding = new Thickness(16, 20, 16, 20),
        };
        stack.Children.Add(new FontIcon
        {
            Glyph = hasFilter ? "\uE721" : "\uE8F1",
            FontFamily = new FontFamily("Segoe MDL2 Assets"),
            FontSize = 28,
            Foreground = _theme.TextSecondary,
            HorizontalAlignment = HorizontalAlignment.Center,
        });
        stack.Children.Add(new TextBlock
        {
            Text = Loc.T(hasFilter ? "Library.EmptyFilterTitle" : "Library.EmptyAllTitle"),
            FontSize = 14,
            FontWeight = FontWeights.SemiBold,
            Foreground = _theme.TextPrimary,
            HorizontalAlignment = HorizontalAlignment.Center,
        });
        stack.Children.Add(new TextBlock
        {
            Text = Loc.T(hasFilter ? "Library.EmptyFilterBody" : "Library.EmptyAllBody"),
            FontSize = 12,
            Foreground = _theme.TextSecondary,
            TextWrapping = TextWrapping.Wrap,
            TextAlignment = TextAlignment.Center,
            MaxWidth = 340,
        });
        var cta = new Button
        {
            Content = Loc.T(hasFilter ? "Library.ClearFilter" : "Library.Browse"),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(14, 6, 14, 6),
            Background = _theme.ActiveChip,
            BorderBrush = _theme.AccentBrush,
            BorderThickness = new Thickness(1),
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 4, 0, 0),
        };
        cta.Click += (_, _) => { if (hasFilter) onClearFilter(); else onBrowse(); };
        stack.Children.Add(cta);
        return DialogSectionCard(stack);
    }

    private Border BuildLibraryCard(
        LibraryEntry entry,
        bool isSelected,
        Action onSelect,
        Action onOpen,
        Action onTogglePin,
        Action onFolderTag,
        Action onVersions,
        Action onRemove
    )
    {
        bool dark = _theme.IsDark;
        bool isNotebook = LibraryStore.IsNotebookKind(entry.Kind);
        bool locked = SafeIsProtected(entry.Path);
        Color badgeColor = isNotebook
            ? Color.FromArgb(255, 0, 134, 120)
            : Color.FromArgb(255, 198, 72, 62);

        var cardStack = new StackPanel { Spacing = 6 };

        // Top row: badge + pin + lock + filename + relative time
        var headerGrid = new Grid { ColumnSpacing = 8 };
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var badgesRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5, VerticalAlignment = VerticalAlignment.Center };
        badgesRow.Children.Add(new Border
        {
            CornerRadius = new CornerRadius(5),
            Padding = new Thickness(6, 2, 6, 2),
            Background = Brush(Color.FromArgb(dark ? (byte)150 : (byte)28, badgeColor.R, badgeColor.G, badgeColor.B)),
            Child = new TextBlock
            {
                Text = Loc.T(isNotebook ? "Library.BadgeNotebook" : "Library.BadgePdf"),
                FontSize = 10.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = Brush(dark ? Colors.White : badgeColor),
            },
        });
        if (locked)
        {
            badgesRow.Children.Add(new Border
            {
                CornerRadius = new CornerRadius(5),
                Padding = new Thickness(5, 2, 5, 2),
                Background = Brush(Color.FromArgb(dark ? (byte)130 : (byte)26, 202, 114, 24)),
                Child = new FontIcon
                {
                    Glyph = "\uE72E",
                    FontFamily = new FontFamily("Segoe MDL2 Assets"),
                    FontSize = 10,
                    Foreground = Brush(dark ? Colors.White : Color.FromArgb(255, 178, 92, 10)),
                },
            });
        }
        if (entry.Pinned)
        {
            badgesRow.Children.Add(new TextBlock
            {
                Text = "★",
                FontSize = 12,
                Foreground = Brush(Color.FromArgb(255, 218, 152, 14)),
                VerticalAlignment = VerticalAlignment.Center,
            });
        }

        var nameText = new TextBlock
        {
            Text = Path.GetFileName(entry.Path),
            FontSize = 13.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = _theme.TextPrimary,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center,
        };
        var timeText = new TextBlock
        {
            Text = FormatRelativeTime(entry.LastOpened),
            FontSize = 11,
            Foreground = _theme.TextSecondary,
            VerticalAlignment = VerticalAlignment.Center,
        };
        Grid.SetColumn(nameText, 1);
        Grid.SetColumn(timeText, 2);
        headerGrid.Children.Add(badgesRow);
        headerGrid.Children.Add(nameText);
        headerGrid.Children.Add(timeText);
        cardStack.Children.Add(headerGrid);

        // Subtitle row: folder path + folder/tags chips
        var metaRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        metaRow.Children.Add(new TextBlock
        {
            Text = AbbreviateFolderPath(entry.Path),
            FontSize = 11,
            Foreground = _theme.TextSecondary,
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxWidth = 260,
            VerticalAlignment = VerticalAlignment.Center,
        });
        if (!string.IsNullOrWhiteSpace(entry.Folder))
        {
            metaRow.Children.Add(MakeMetaChip("📁 " + entry.Folder));
        }
        if (entry.Tags is { Length: > 0 })
        {
            foreach (var tag in entry.Tags.Take(3))
                metaRow.Children.Add(MakeMetaChip("#" + tag));
        }
        cardStack.Children.Add(metaRow);

        // Quick action row for selected card
        if (isSelected)
        {
            var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Thickness(0, 4, 0, 0) };
            var openQuick = MakeCardActionButton(Loc.T("Library.Open"), "\uE8E5", accent: true, onOpen);
            var pinQuick = MakeCardActionButton(Loc.T(entry.Pinned ? "Library.Unpin" : "Library.PinShort"), "\uE718", accent: false, onTogglePin);
            var tagQuick = MakeCardActionButton(Loc.T("Library.FolderTag"), "\uE8EC", accent: false, onFolderTag);
            var verQuick = MakeCardActionButton(Loc.T("Library.Versions"), "\uF738", accent: false, onVersions);
            var remQuick = MakeCardActionButton(Loc.T("Library.Remove"), "\uE74D", accent: false, onRemove);
            actions.Children.Add(openQuick);
            actions.Children.Add(pinQuick);
            actions.Children.Add(tagQuick);
            actions.Children.Add(verQuick);
            actions.Children.Add(remQuick);
            cardStack.Children.Add(actions);
        }

        var card = new Border
        {
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(12, 9, 12, 9),
            Background = isSelected
                ? _theme.ActiveChip
                : Brush(Color.FromArgb(dark ? (byte)26 : (byte)12, 128, 140, 148)),
            BorderBrush = isSelected ? _theme.AccentBrush : _theme.DockBorder,
            BorderThickness = new Thickness(isSelected ? 1.5 : 1),
            Child = cardStack,
        };
        card.PointerPressed += (_, e) =>
        {
            if (e.GetCurrentPoint(card).Properties.IsLeftButtonPressed && !isSelected)
                onSelect();
        };
        card.DoubleTapped += (_, _) => onOpen();
        return card;
    }

    private Border BuildLibraryGalleryCard(
        LibraryEntry entry,
        bool isSelected,
        LibraryThumbnailCache thumbCache,
        CancellationToken ct,
        Action onSelect,
        Action onOpen,
        Action onTogglePin,
        Action onFolderTag,
        Action onVersions,
        Action onRemove,
        List<Task> thumbTasks
    )
    {
        bool dark = _theme.IsDark;
        bool isNotebook = LibraryStore.IsNotebookKind(entry.Kind);
        bool locked = SafeIsProtected(entry.Path);
        Color badgeColor = isNotebook
            ? Color.FromArgb(255, 0, 134, 120)
            : Color.FromArgb(255, 198, 72, 62);

        var thumbImg = new Image
        {
            Stretch = Stretch.UniformToFill,
            Visibility = Visibility.Collapsed,
        };
        var placeholderIcon = new FontIcon
        {
            Glyph = locked ? "\uE72E" : (isNotebook ? "\uE8A5" : "\uEA90"),
            FontFamily = new FontFamily("Segoe MDL2 Assets"),
            FontSize = 28,
            Foreground = Brush(Color.FromArgb(160, badgeColor.R, badgeColor.G, badgeColor.B)),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };

        var coverGrid = new Grid
        {
            Height = 104,
            Background = Brush(dark ? Color.FromArgb(255, 32, 36, 40) : Color.FromArgb(255, 244, 247, 249)),
        };
        coverGrid.Children.Add(placeholderIcon);
        coverGrid.Children.Add(thumbImg);

        var topBadges = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 4,
            Margin = new Thickness(6),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
        };
        topBadges.Children.Add(new Border
        {
            CornerRadius = new CornerRadius(5),
            Padding = new Thickness(6, 2, 6, 2),
            Background = Brush(Color.FromArgb(210, badgeColor.R, badgeColor.G, badgeColor.B)),
            Child = new TextBlock
            {
                Text = Loc.T(isNotebook ? "Library.BadgeNotebook" : "Library.BadgePdf"),
                FontSize = 10,
                FontWeight = FontWeights.SemiBold,
                Foreground = Brush(Colors.White),
            },
        });
        if (locked)
        {
            topBadges.Children.Add(new Border
            {
                CornerRadius = new CornerRadius(5),
                Padding = new Thickness(5, 2, 5, 2),
                Background = Brush(Color.FromArgb(220, 202, 114, 24)),
                Child = new FontIcon
                {
                    Glyph = "\uE72E",
                    FontFamily = new FontFamily("Segoe MDL2 Assets"),
                    FontSize = 9.5,
                    Foreground = Brush(Colors.White),
                },
            });
        }
        coverGrid.Children.Add(topBadges);

        var pinBtn = new Button
        {
            Content = new TextBlock
            {
                Text = entry.Pinned ? "★" : "☆",
                FontSize = 13,
                Foreground = Brush(entry.Pinned ? Color.FromArgb(255, 232, 165, 16) : Color.FromArgb(220, 255, 255, 255)),
            },
            Padding = new Thickness(5, 1, 5, 1),
            MinHeight = 24,
            MinWidth = 26,
            CornerRadius = new CornerRadius(6),
            Background = Brush(Color.FromArgb(145, 20, 24, 28)),
            BorderThickness = new Thickness(0),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(6),
        };
        pinBtn.Click += (_, _) => onTogglePin();
        coverGrid.Children.Add(pinBtn);

        void ApplyThumbPath(string? thumbPath)
        {
            if (string.IsNullOrEmpty(thumbPath) || !File.Exists(thumbPath))
                return;
            try
            {
                var bmp = new Windows.UI.Xaml.Media.Imaging.BitmapImage(new Uri(thumbPath));
                thumbImg.Source = bmp;
                thumbImg.Visibility = Visibility.Visible;
                placeholderIcon.Visibility = Visibility.Collapsed;
            }
            catch { }
        }

        var existingThumb = thumbCache.TryGetCachedPath(entry.Path);
        if (existingThumb != null)
        {
            ApplyThumbPath(existingThumb);
        }
        else if (!locked)
        {
            thumbTasks.Add(LoadGalleryThumbAsync(thumbCache, entry.Path, ct, ApplyThumbPath));
        }

        var coverClip = new Border
        {
            CornerRadius = new CornerRadius(7),
            Child = coverGrid,
        };

        var titleText = new TextBlock
        {
            Text = Path.GetFileName(entry.Path),
            FontSize = 12.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = _theme.TextPrimary,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        var subRow = new Grid { ColumnSpacing = 4 };
        subRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        subRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        subRow.Children.Add(new TextBlock
        {
            Text = FormatRelativeTime(entry.LastOpened),
            FontSize = 10.5,
            Foreground = _theme.TextSecondary,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
        });

        var moreBtn = Button(Loc.T("Tool.MoreTools"), "\uE712", () => { });
        moreBtn.Padding = new Thickness(4, 1, 4, 1);
        moreBtn.MinHeight = 22;
        moreBtn.MinWidth = 24;
        moreBtn.Click += (_, _) =>
        {
            var menu = new MenuFlyout();
            menu.Items.Add(MakeMenuItem(Loc.T("Library.Open"), "\uE8E5", null, onOpen));
            menu.Items.Add(MakeMenuItem(Loc.T(entry.Pinned ? "Library.Unpin" : "Library.PinShort"), "\uE718", null, onTogglePin));
            menu.Items.Add(MakeMenuItem(Loc.T("Library.FolderTag"), "\uE8EC", null, onFolderTag));
            menu.Items.Add(MakeMenuItem(Loc.T("Library.Versions"), "\uF738", null, onVersions));
            menu.Items.Add(new MenuFlyoutSeparator());
            menu.Items.Add(MakeMenuItem(Loc.T("Library.Remove"), "\uE74D", null, onRemove));
            menu.ShowAt(moreBtn);
        };
        Grid.SetColumn(moreBtn, 1);
        subRow.Children.Add(moreBtn);

        var stack = new StackPanel { Spacing = 5 };
        stack.Children.Add(coverClip);
        stack.Children.Add(titleText);
        stack.Children.Add(subRow);

        var card = new Border
        {
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(7),
            Background = isSelected
                ? _theme.ActiveChip
                : Brush(Color.FromArgb(dark ? (byte)26 : (byte)12, 128, 140, 148)),
            BorderBrush = isSelected ? _theme.AccentBrush : _theme.DockBorder,
            BorderThickness = new Thickness(isSelected ? 1.8 : 1),
            Child = stack,
        };
        card.PointerPressed += (_, e) =>
        {
            if (e.GetCurrentPoint(card).Properties.IsLeftButtonPressed && !isSelected)
                onSelect();
        };
        card.DoubleTapped += (_, _) => onOpen();
        return card;
    }

    private async Task LoadGalleryThumbAsync(
        LibraryThumbnailCache cache,
        string docPath,
        CancellationToken ct,
        Action<string?> onReady
    )
    {
        try
        {
            await Task.Delay(300, ct);
            var thumbPath = await cache.EnsureThumbnailAsync(docPath, ct);
            if (!ct.IsCancellationRequested && thumbPath != null)
                _ = _window.Dispatcher.InvokeAsync(() => onReady(thumbPath));
        }
        catch { }
    }

    private Border MakeMetaChip(string label) => new()
    {
        CornerRadius = new CornerRadius(5),
        Padding = new Thickness(6, 1, 6, 1),
        Background = Brush(Color.FromArgb(_theme.IsDark ? (byte)36 : (byte)18, 128, 140, 148)),
        Child = new TextBlock
        {
            Text = label,
            FontSize = 10.5,
            Foreground = _theme.TextSecondary,
        },
    };

    private Button MakeCardActionButton(string label, string glyph, bool accent, Action onClick)
    {
        var teal = Color.FromArgb(255, 0, 115, 104);
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5 };
        row.Children.Add(new FontIcon
        {
            Glyph = glyph,
            FontFamily = new FontFamily("Segoe MDL2 Assets"),
            FontSize = 11.5,
            Foreground = accent ? Brush(Colors.White) : _theme.TextPrimary,
        });
        row.Children.Add(new TextBlock
        {
            Text = label,
            FontSize = 11.5,
            FontWeight = accent ? FontWeights.SemiBold : FontWeights.Normal,
            Foreground = accent ? Brush(Colors.White) : _theme.TextPrimary,
        });
        var btn = new Button
        {
            Content = row,
            Padding = new Thickness(9, 4, 9, 4),
            MinHeight = 28,
            CornerRadius = new CornerRadius(7),
            Background = accent ? Brush(teal) : Brush(Color.FromArgb(_theme.IsDark ? (byte)36 : (byte)18, 128, 140, 148)),
            BorderThickness = new Thickness(0),
        };
        btn.Click += (_, _) => onClick();
        return btn;
    }

    private async Task EditLibraryMetadata(LibraryStore library, LibraryEntry entry)
    {
        await Run(async () =>
        {
            var folderBox = new TextBox
            {
                Header = Loc.T("Library.FolderName"),
                Text = entry.Folder ?? "",
                MaxLength = 60,
            };
            var tagsBox = new TextBox
            {
                Header = Loc.T("Library.Tags"),
                Text = entry.Tags != null ? string.Join(", ", entry.Tags) : "",
                MaxLength = 200,
            };
            var panel = new StackPanel { Spacing = 8, MinWidth = 300 };
            panel.Children.Add(folderBox);
            panel.Children.Add(tagsBox);
            var dialog = FeatureDialog(
                Loc.T("Library.FolderTitle"),
                Loc.T("Sub.Library"),
                "\uE70F",
                Color.FromArgb(255, 0, 134, 120),
                panel,
                primary: Loc.T("Common.Save"),
                close: Loc.T("Common.Cancel"),
                defaultButton: ContentDialogButton.Primary,
                minWidth: 340
            );
            if (await ShowNotice(dialog) != ContentDialogResult.Primary)
                return;
            var folder = string.IsNullOrWhiteSpace(folderBox.Text) ? null : folderBox.Text.Trim();
            var tags = tagsBox.Text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Where(t => t.Length > 0)
                .Distinct(StringComparer.CurrentCultureIgnoreCase)
                .Take(10)
                .ToArray();
            library.Save(entry with { Folder = folder, Tags = tags.Length > 0 ? tags : null });
        });
    }

    private int EffectiveHistoryRetention()
    {
        int configured = _settings?.Data.HistoryRetention is 5 or 10 or 20
            ? _settings.Data.HistoryRetention
            : LibraryStore.DefaultHistoryLimit;
        return HasPremium ? configured : LibraryStore.DefaultHistoryLimit;
    }

    private async void ShowCurrentHistory()
    {
        if (!CanEdit)
            return;
        if ((InPdf ? _pdfProjectPath : _path) is { } path)
            await ShowVersionHistoryAsync(path);
        else
            await Run(async () => await ShowNotice(Notice(Loc.T("History.Title"), Loc.T("Library.NoHistory"), NoticeTone.Info)));
    }

    private async Task ShowVersionHistoryAsync(string path)
    {
        string? restoredTarget = null;
        string? openInSessionVersion = null;
        int openInSessionNumber = 0;
        string? restoreDirectlyVersion = null;
        int retention = EffectiveHistoryRetention();

        await Run(async () =>
        {
            var rootStack = new StackPanel { Spacing = 10, HorizontalAlignment = HorizontalAlignment.Stretch };
            var timelineHost = new StackPanel { Spacing = 10, HorizontalAlignment = HorizontalAlignment.Stretch };
            ContentDialog? dialog = null;

            async Task CreateSnapshotAndRefreshAsync(TextBox activeNoteBox)
            {
                if (!File.Exists(path))
                    return;
                // If creating a snapshot of the currently open dirty notebook, flush latest edits first.
                if (!InPdf && _path != null
                    && string.Equals(Path.GetFullPath(_path), Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase)
                    && _dirty)
                {
                    await SaveNotebookSnapshotOnly(path, _notebookProtection);
                    _dirty = false;
                    UpdateWindowTitleWithDirty();
                    UpdateSessionBar();
                }
                string? note = string.IsNullOrWhiteSpace(activeNoteBox.Text) ? null : activeNoteBox.Text.Trim();
                await Task.Run(() => LibraryStore.CreateManualSnapshot(path, note, retention));
                activeNoteBox.Text = "";
                ShowToast(Loc.T("History.SnapshotCreatedToast"), NoticeTone.Success);
                RebuildTimeline();
            }

            void RebuildTimeline()
            {
                timelineHost.Children.Clear();
                var versions = LibraryStore.Versions(path);
                var notes = LibraryStore.ReadSnapshotNotes(path);

                var noteBox = new TextBox
                {
                    Header = Loc.T("History.SnapshotNoteLabel"),
                    PlaceholderText = Loc.T("History.SnapshotNotePlaceholder"),
                    MaxLength = 160,
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                };

                if (versions.Length == 0)
                {
                    var emptyStack = new StackPanel
                    {
                        Spacing = 10,
                        HorizontalAlignment = HorizontalAlignment.Stretch,
                        Padding = new Thickness(12, 16, 12, 16),
                    };
                    emptyStack.Children.Add(new FontIcon
                    {
                        Glyph = "\uF738",
                        FontFamily = new FontFamily("Segoe MDL2 Assets"),
                        FontSize = 32,
                        Foreground = _theme.AccentBrush,
                        HorizontalAlignment = HorizontalAlignment.Center,
                    });
                    emptyStack.Children.Add(new TextBlock
                    {
                        Text = Loc.T("History.EmptyTitle"),
                        FontSize = 14.5,
                        FontWeight = FontWeights.SemiBold,
                        Foreground = _theme.TextPrimary,
                        HorizontalAlignment = HorizontalAlignment.Center,
                    });
                    emptyStack.Children.Add(new TextBlock
                    {
                        Text = Loc.T("History.EmptyExplain"),
                        FontSize = 12,
                        Foreground = _theme.TextSecondary,
                        TextWrapping = TextWrapping.Wrap,
                        TextAlignment = TextAlignment.Center,
                    });
                    emptyStack.Children.Add(noteBox);
                    var createNowBtn = IconTextButton(
                        Loc.T("History.CreateSnapshotNow"),
                        "\uE74E",
                        () => _ = CreateSnapshotAndRefreshAsync(noteBox),
                        accent: true);
                    createNowBtn.HorizontalAlignment = HorizontalAlignment.Center;
                    emptyStack.Children.Add(createNowBtn);
                    timelineHost.Children.Add(DialogSectionCard(emptyStack, Color.FromArgb(255, 0, 134, 120)));
                    return;
                }

                // Snapshot creation bar at the top of populated timeline
                var createCardStack = new StackPanel { Spacing = 8 };
                createCardStack.Children.Add(noteBox);
                var createRow = new Grid { ColumnSpacing = 8 };
                createRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                createRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                var retentionLabel = new TextBlock
                {
                    Text = Loc.F("History.RetentionInfo", retention),
                    FontSize = 11,
                    Foreground = _theme.TextSecondary,
                    TextWrapping = TextWrapping.Wrap,
                    VerticalAlignment = VerticalAlignment.Center,
                };
                var snapBtn = IconTextButton(
                    Loc.T("History.CreateSnapshotBtn"),
                    "\uE74E",
                    () => _ = CreateSnapshotAndRefreshAsync(noteBox),
                    accent: true);
                Grid.SetColumn(snapBtn, 1);
                createRow.Children.Add(retentionLabel);
                createRow.Children.Add(snapBtn);
                createCardStack.Children.Add(createRow);
                timelineHost.Children.Add(DialogSectionCard(createCardStack));

                for (int i = 0; i < versions.Length; i++)
                {
                    string versionFile = versions[i];
                    string versionFileName = Path.GetFileName(versionFile);
                    int versionNum = versions.Length - i;
                    var utcTime = LibraryStore.VersionTime(versionFile)!.Value;
                    var dto = new DateTimeOffset(DateTime.SpecifyKind(utcTime, DateTimeKind.Utc));
                    long sizeBytes = File.Exists(versionFile) ? new FileInfo(versionFile).Length : 0;
                    notes.TryGetValue(versionFileName, out var meta);
                    bool isManual = meta?.IsManual == true;

                    var cardStack = new StackPanel { Spacing = 6 };
                    var topRow = new Grid { ColumnSpacing = 8 };
                    topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                    topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                    topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                    var badges = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5, VerticalAlignment = VerticalAlignment.Center };
                    badges.Children.Add(new Border
                    {
                        CornerRadius = new CornerRadius(6),
                        Padding = new Thickness(7, 2, 7, 2),
                        Background = Brush(Color.FromArgb(_theme.IsDark ? (byte)140 : (byte)26, 0, 134, 120)),
                        VerticalAlignment = VerticalAlignment.Center,
                        Child = new TextBlock
                        {
                            Text = Loc.F("History.VersionLabel", versionNum),
                            FontSize = 11,
                            FontWeight = FontWeights.SemiBold,
                            Foreground = Brush(_theme.IsDark ? Colors.White : Color.FromArgb(255, 0, 115, 104)),
                        },
                    });
                    var kindColor = isManual
                        ? Color.FromArgb(255, 110, 80, 182)
                        : Color.FromArgb(255, 92, 106, 112);
                    badges.Children.Add(new Border
                    {
                        CornerRadius = new CornerRadius(6),
                        Padding = new Thickness(6, 2, 6, 2),
                        Background = Brush(Color.FromArgb(_theme.IsDark ? (byte)120 : (byte)22, kindColor.R, kindColor.G, kindColor.B)),
                        VerticalAlignment = VerticalAlignment.Center,
                        Child = new TextBlock
                        {
                            Text = Loc.T(isManual ? "History.ManualBadge" : "History.AutoBadge"),
                            FontSize = 10.5,
                            FontWeight = FontWeights.SemiBold,
                            Foreground = Brush(_theme.IsDark ? Colors.White : kindColor),
                        },
                    });

                    var timeStack = new StackPanel { Spacing = 1, VerticalAlignment = VerticalAlignment.Center };
                    timeStack.Children.Add(new TextBlock
                    {
                        Text = FormatRelativeTime(dto),
                        FontSize = 13,
                        FontWeight = FontWeights.SemiBold,
                        Foreground = _theme.TextPrimary,
                    });
                    timeStack.Children.Add(new TextBlock
                    {
                        Text = dto.ToLocalTime().ToString("G"),
                        FontSize = 11,
                        Foreground = _theme.TextSecondary,
                    });
                    var sizeBadge = new TextBlock
                    {
                        Text = LibraryStore.FormatFileSize(sizeBytes),
                        FontSize = 11.5,
                        FontWeight = FontWeights.SemiBold,
                        Foreground = _theme.TextSecondary,
                        VerticalAlignment = VerticalAlignment.Center,
                    };
                    Grid.SetColumn(timeStack, 1);
                    Grid.SetColumn(sizeBadge, 2);
                    topRow.Children.Add(badges);
                    topRow.Children.Add(timeStack);
                    topRow.Children.Add(sizeBadge);
                    cardStack.Children.Add(topRow);

                    if (!string.IsNullOrWhiteSpace(meta?.Note))
                    {
                        cardStack.Children.Add(new TextBlock
                        {
                            Text = "“" + meta.Note + "”",
                            FontSize = 12,
                            FontWeight = FontWeights.SemiBold,
                            Foreground = _theme.AccentBrush,
                            TextWrapping = TextWrapping.Wrap,
                        });
                    }

                    var btnRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Thickness(0, 2, 0, 0) };
                    btnRow.Children.Add(MakeCardActionButton(Loc.T("History.RestoreDirectly"), "\uE777", accent: true, () =>
                    {
                        restoreDirectlyVersion = versionFile;
                        dialog?.Hide();
                    }));
                    btnRow.Children.Add(MakeCardActionButton(Loc.T("History.OpenInNewSession"), "\uE8A7", accent: false, () =>
                    {
                        openInSessionVersion = versionFile;
                        openInSessionNumber = versionNum;
                        dialog?.Hide();
                    }));
                    btnRow.Children.Add(MakeCardActionButton(Loc.T("History.RestoreCopy"), "\uE792", accent: false, async () =>
                    {
                        var picker = new SaveFileDialog
                        {
                            Filter = Filter,
                            DefaultExt = ".fink",
                            AddExtension = true,
                            FileName = $"{Path.GetFileNameWithoutExtension(path)}-v{versionNum}.fink",
                        };
                        if (DefaultSaveDirectory() is { } initDir)
                            picker.InitialDirectory = initDir;
                        if (picker.ShowDialog(_window) != true)
                            return;
                        await Task.Run(() => LibraryStore.RestoreCopy(versionFile, picker.FileName));
                        restoredTarget = picker.FileName;
                        dialog?.Hide();
                    }));
                    cardStack.Children.Add(btnRow);
                    timelineHost.Children.Add(DialogSectionCard(cardStack, i == 0 ? Color.FromArgb(255, 0, 134, 120) : null));
                }
            }

            RebuildTimeline();
            rootStack.Children.Add(timelineHost);

            dialog = FeatureDialog(
                Loc.T("History.Title"),
                $"{Path.GetFileName(path)} · {Loc.T("Sub.History")}",
                "\uF738",
                Color.FromArgb(255, 0, 134, 120),
                rootStack,
                close: Loc.T("Common.Close"),
                defaultButton: ContentDialogButton.Close,
                minWidth: 500,
                maxHeight: 480
            );
            await ShowNotice(dialog);
        });

        if (_closeAfterOperation)
            return;

        if (restoreDirectlyVersion != null)
        {
            await Run(async () =>
            {
                // Auto-backup current state first so direct restore can never lose current work!
                if (File.Exists(path))
                {
                    if (!InPdf && _path != null
                        && string.Equals(Path.GetFullPath(_path), Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase)
                        && _dirty)
                    {
                        await SaveNotebookSnapshotOnly(path, _notebookProtection);
                    }
                    await Task.Run(() => LibraryStore.CreateManualSnapshot(
                        path,
                        Loc.T("History.RestoreAutoBackupNote"),
                        retention));
                }

                await Task.Run(() => LibraryStore.RestoreCopy(restoreDirectlyVersion, path));

                bool isCurrentNotebook = !InPdf && _path != null
                    && string.Equals(Path.GetFullPath(_path), Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase);
                bool isCurrentPdf = InPdf && _pdfProjectPath != null
                    && string.Equals(Path.GetFullPath(_pdfProjectPath), Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase);
                if (isCurrentNotebook || isCurrentPdf)
                {
                    if (isCurrentNotebook) _dirty = false;
                    if (isCurrentPdf) _pdfDirty = false;
                    await OpenLibraryDocument(path);
                }
                ShowToast(Loc.T("History.RestoredDirectlyToast"), NoticeTone.Success);
            });
            return;
        }

        if (restoredTarget != null)
        {
            await OpenInteractiveFilesAsync([restoredTarget]);
        }
        else if (openInSessionVersion != null)
        {
            await Run(async () =>
            {
                var key = await ReadProtection(openInSessionVersion);
                try
                {
                    if (PdfProjectFile.IsProject(openInSessionVersion, key))
                    {
                        await OpenPdfProjectWithProtection(openInSessionVersion, recovered: true, key);
                    }
                    else
                    {
                        var snapshot = await FinkFile.ReadAsync(openInSessionVersion, key);
                        string display = $"{Path.GetFileNameWithoutExtension(path)} (v{openInSessionNumber})";
                        await OpenNotebookInNewSessionCoreAsync(
                            snapshot,
                            filePath: null,
                            customDisplayName: display,
                            key: null,
                            applySavedCamera: false,
                            stashCurrentIfNonEmpty: true);
                        ShowToast(Loc.T("History.OpenedNewSession"), NoticeTone.Success);
                    }
                }
                finally
                {
                    if (_pdfProtection != key && _notebookProtection != key)
                        key?.Dispose();
                }
            });
        }
    }
}
