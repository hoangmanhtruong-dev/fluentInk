using System.Diagnostics;
using System.IO;
using FluentInk.Core;
using FluentInk.InkEngine;
using FluentInk.UI.Services;
using Windows.UI;
using Windows.UI.Text;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Automation;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;

namespace FluentInk.UI;

internal sealed partial class Workspace
{
    private const int MaxSessionSlots = 5;

    private sealed class WorkspaceSessionSlot : ISessionSlot
    {
        public required string Id { get; init; }
        public required string DisplayName { get; set; }
        public string? FilePath { get; set; }
        public bool Dirty { get; set; }
        public DateTimeOffset LastActiveUtc { get; set; } = DateTimeOffset.UtcNow;

        public List<NotebookPage>? Pages { get; set; }
        public int PageIndex { get; set; }
        public PageFormat PageFormat { get; set; } = PageFormat.Infinite;
        public bool A4 { get; set; }
        public BoardColor BoardColor { get; set; } = BoardColor.ChalkGreen;
        public Paper Paper { get; set; } = Paper.Grid;
        public double Zoom { get; set; } = 1;
        public double X { get; set; }
        public double Y { get; set; }
        public List<CanvasFrame>? Frames { get; set; }
        public int SelectedFrame { get; set; } = -1;
        public IReadOnlyDictionary<string, byte[]>? Assets { get; set; }
        public FinkProtection? Protection { get; set; }
    }

    private readonly SessionSlotRegistry<WorkspaceSessionSlot> _sessions = new(MaxSessionSlots);
    private int _nextTempSessionNumber = 1;
    private StackPanel? _sessionStrip;
    private StackPanel? _sessionPillsHost;
    private Button? _sessionAddButton;
    private Button? _sessionCompactButton;
    private bool _sessionCompactMode;
    private string? _lastSessionBarKey;
    private string SessionsDraftFolder => Path.Combine(_folder, "sessions");

    private void InitializeSessions()
    {
        var defFormat = GetConfiguredDefaultPageFormat();
        var initial = new WorkspaceSessionSlot
        {
            Id = Guid.NewGuid().ToString("N")[..12],
            DisplayName = NextTempSessionName(),
            BoardColor = GetConfiguredDefaultBoard(),
            Paper = GetConfiguredDefaultPaper(),
            PageFormat = defFormat,
            A4 = defFormat == PageFormat.A4,
        };
        _sessions.Initialize(initial);
    }

    private string NextTempSessionName() => Loc.F("Session.TempName", _nextTempSessionNumber++);

    private void BuildSessionSwitcher()
    {
        if (_sessions.Count == 0)
            InitializeSessions();

        _sessionPillsHost = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 4,
            VerticalAlignment = VerticalAlignment.Center,
        };

        _sessionAddButton = Button(Loc.T("Session.NewTooltip"), "\uE710", NewNotebook);
        _sessionAddButton.Padding = new Thickness(6, 3, 6, 3);
        _sessionAddButton.MinHeight = 26;
        _sessionAddButton.MinWidth = 26;
        _sessionAddButton.CornerRadius = new CornerRadius(13);
        if (_sessionAddButton.Content is FontIcon addIcon)
            addIcon.FontSize = 12;

        _sessionCompactButton = new Button
        {
            Padding = new Thickness(9, 3, 9, 3),
            MinHeight = 26,
            CornerRadius = new CornerRadius(13),
            BorderThickness = new Thickness(1),
            Visibility = Visibility.Collapsed,
            VerticalAlignment = VerticalAlignment.Center,
        };
        _sessionCompactButton.Click += (_, _) => ShowCompactSessionsMenu(_sessionCompactButton);

        _sessionStrip = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 4,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(126, 4, 148, 0),
        };
        _sessionStrip.Children.Add(_sessionPillsHost);
        _sessionStrip.Children.Add(_sessionCompactButton);
        _sessionStrip.Children.Add(_sessionAddButton);

        AddEditorControl(_sessionStrip);
        UpdateSessionBar();
    }

    private bool HasCurrentNotebookContent()
    {
        if (_dirty || _notebookPages.Count > 1)
            return true;
        foreach (var page in _notebookPages)
            if (page.Ink.Count > 0 || page.Objects.Count > 0)
                return true;
        return _frames.Count > 0;
    }

    private void SyncActiveSlotMetadata(string? customName = null)
    {
        if (_sessions.Active is not { } active)
            return;
        active.FilePath = _path;
        active.Dirty = _dirty;
        active.Protection = _notebookProtection;
        if (!string.IsNullOrWhiteSpace(customName))
            active.DisplayName = customName;
        else if (_path != null)
            active.DisplayName = Path.GetFileNameWithoutExtension(_path);
        UpdateWindowTitleWithDirty();
        UpdateSessionBar();
    }

    private void UpdateWindowTitleWithDirty()
    {
        if (IsOnAirSafeMode)
        {
            _window.Title = Loc.T("Live.OnAirWindowTitle");
            return;
        }
        if (InPdf)
        {
            SetPdfTitle();
            return;
        }
        string baseName = _path != null
            ? Path.GetFileName(_path)
            : (_sessions.Active?.DisplayName ?? Loc.T("App.Untitled"));
        string prefix = _dirty ? "● " : "";
        string lockTag = _notebookProtection == null ? "" : $" ({Loc.T("Session.LockedTag")})";
        _window.Title = $"{prefix}{baseName}{lockTag} · FluentInk";
    }

    private void CaptureActiveNotebookIntoSlot()
    {
        if (_sessions.Active is not { } active)
            return;
        active.FilePath = _path;
        active.Dirty = _dirty;
        active.Pages = _notebookPages.ToList();
        active.PageIndex = _notebookPageIndex;
        active.PageFormat = _pageFormat;
        active.A4 = _a4;
        active.BoardColor = _boardColor;
        active.Paper = _paper;
        active.Zoom = _zoom;
        active.X = _x;
        active.Y = _y;
        active.Frames = _frames.ToList();
        active.SelectedFrame = _selectedFrame;
        active.Assets = _assets.Snapshot();
        active.Protection = _notebookProtection;
        active.LastActiveUtc = DateTimeOffset.UtcNow;
    }

    private void RestoreSlotIntoActiveNotebook(WorkspaceSessionSlot slot)
    {
        _assets.Load(slot.Assets);
        InvalidateObjectCache();
        ClearSelection();
        ClearObjectSelection();

        _notebookPages.Clear();
        if (slot.Pages is { Count: > 0 })
            _notebookPages.AddRange(slot.Pages);
        else
            _notebookPages.Add(new NotebookPage(new InkDocument()));

        _notebookPageIndex = Math.Clamp(slot.PageIndex, 0, _notebookPages.Count - 1);
        _pageFormat = slot.PageFormat;
        _a4 = slot.A4;
        _boardColor = slot.BoardColor;
        _paper = slot.Paper;
        _zoom = slot.Zoom;
        _x = slot.X;
        _y = slot.Y;
        _path = slot.FilePath;
        _dirty = slot.Dirty;
        _notebookProtection = slot.Protection;

        _frames.Clear();
        if (slot.Frames is { Count: > 0 })
            _frames.AddRange(slot.Frames);
        _selectedFrame = slot.SelectedFrame >= 0 && slot.SelectedFrame < _frames.Count
            ? slot.SelectedFrame
            : (_frames.Count > 0 ? 0 : -1);
        RebuildFrameOutlines();
        SyncFramePicker();

        // Clear slot snapshot references while active so live Workspace fields own them.
        slot.Pages = null;
        slot.Frames = null;
        slot.Assets = null;

        BindInk(_notebookPages[_notebookPageIndex].Ink);
        UpdateNotebookPageBar();
        ApplyChromeTheme();
        UpdateWindowTitleWithDirty();
        UpdateSessionBar();
        Refresh();
    }

    private void CheckpointStashedSlotInBackground(WorkspaceSessionSlot slot)
    {
        if (slot.Pages == null || slot.Pages.Count == 0)
            return;
        bool hasData = slot.Dirty || slot.Pages.Count > 1
            || slot.Pages.Any(p => p.Ink.Count > 0 || p.Objects.Count > 0);
        if (!hasData)
            return;

        try
        {
            var pages = slot.Pages.Select(p =>
            {
                var snap = (InkDocument.StrokeSnapshot)p.Ink.CaptureStrokes();
                return new NotebookPageData(
                    snap,
                    snap.GetLayerIndices(),
                    p.Objects.Count > 0 ? p.Objects.ToArray() : null,
                    p.Paper?.ToString()
                );
            }).ToArray();
            var layers = slot.Pages[Math.Clamp(slot.PageIndex, 0, slot.Pages.Count - 1)].Ink.Layers.Capture();
            var view = new NotebookView(
                slot.Paper.ToString(),
                slot.A4,
                slot.Zoom,
                slot.X,
                slot.Y,
                slot.Frames is { Count: > 0 } ? slot.Frames.ToArray() : null,
                slot.PageFormat == PageFormat.Infinite || (slot.PageFormat == PageFormat.A4 && pages.Length <= 1)
                    ? null
                    : slot.PageFormat.ToString(),
                pages.Length > 1 ? slot.PageIndex : null,
                pages.Length > 1 ? pages.Length : null,
                slot.BoardColor == BoardColor.White || slot.Paper == Paper.Oled ? null : slot.BoardColor.ToString()
            );
            bool multiOrObjects = pages.Length > 1
                || pages[0].Objects != null
                || slot.PageFormat is PageFormat.Letter or PageFormat.Slide16x9
                || (slot.BoardColor != BoardColor.White && slot.Paper != Paper.Oled);
            var assets = slot.Assets;
            var protection = slot.Protection;
            string slotFile = Path.Combine(SessionsDraftFolder, $"slot-{slot.Id}.fink");
            var t = Task.Run(async () =>
            {
                try
                {
                    Directory.CreateDirectory(SessionsDraftFolder);
                    await FinkFile.SaveSnapshotAsync(
                        slotFile,
                        view,
                        pages[0].Strokes,
                        null,
                        layers,
                        pages[0].LayerIndices,
                        protection,
                        pages[0].Objects,
                        assets,
                        multiOrObjects ? pages : null
                    );
                }
                catch (Exception ex)
                {
                    Trace.TraceWarning("Session checkpoint: {0}", ex.Message);
                }
            });
            TrackPendingSessionCheckpoint(t);
        }
        catch (Exception ex)
        {
            Trace.TraceWarning("Session snapshot: {0}", ex.Message);
        }
    }

    private void DeleteSessionCheckpointFile(string slotId)
    {
        try
        {
            string file = Path.Combine(SessionsDraftFolder, $"slot-{slotId}.fink");
            if (File.Exists(file))
                File.Delete(file);
        }
        catch { }
    }

    private async Task SwitchToSessionAsync(string slotId)
    {
        if (!CanEdit)
            return;
        if (_sessions.FindById(slotId) is not { } target)
            return;
        if (!InPdf && _sessions.Active?.Id == slotId)
            return;

        await Run(async () =>
        {
            if (InPdf && !await LeavePdf())
                return;
            if (_sessions.Active?.Id == slotId)
            {
                UpdateSessionBar();
                return;
            }
            RememberCurrentLocation();
            await _notebookDraft.WaitForWrite();
            _notebookDraft.Delete();

            var previous = _sessions.Active;
            CaptureActiveNotebookIntoSlot();
            if (previous != null)
                CheckpointStashedSlotInBackground(previous);

            _sessions.TrySelect(slotId);
            RestoreSlotIntoActiveNotebook(target);
            if (_dirty)
                _notebookDraft.Changed(1);
        });
    }

    private async void SwitchSessionByOffset(int delta)
    {
        if (!CanEdit || _sessions.Count <= 1)
            return;
        int currentIndex = _sessions.ActiveIndex;
        if (currentIndex < 0)
            return;
        int nextIndex = ((currentIndex + delta) % _sessions.Count + _sessions.Count) % _sessions.Count;
        var target = _sessions.Slots[nextIndex];
        try
        {
            await SwitchToSessionAsync(target.Id);
        }
        catch (Exception ex)
        {
            await ShowError(ex);
        }
    }

    private async Task<bool> CreateSessionSlotCoreAsync(
        BoardColor board,
        Paper paper,
        PageFormat format,
        bool keepCurrent,
        string? customName = null
    )
    {
        if (InPdf && !await LeavePdf())
            return false;

        await _notebookDraft.WaitForWrite();
        _notebookDraft.Delete();

        if (!keepCurrent)
        {
            // Reset current active slot in place.
            _notebookProtection?.Dispose();
            _notebookProtection = null;
            _assets.Clear();
            InvalidateObjectCache();
            ClearSelection();
            ClearObjectSelection();
            _path = null;
            _dirty = false;
            ApplyFreshBoardState(board, paper, format);
            if (_sessions.Active is { } cur)
            {
                cur.FilePath = null;
                cur.Dirty = false;
                cur.Protection = null;
                cur.DisplayName = customName ?? NextTempSessionName();
            }
            UpdateWindowTitleWithDirty();
            UpdateSessionBar();
            return true;
        }

        // Keep current notebook stashed in the session bar and add a new slot.
        bool allowDirtyEviction = false;
        if (!_sessions.CanAddWithoutPrompt())
        {
            var answer = await ShowNotice(Notice(
                Loc.T("Session.FullTitle"),
                Loc.T("Session.FullBody"),
                NoticeTone.Warning,
                Loc.T("Common.Back"),
                Loc.T("Session.ReplaceOldest")));
            if (answer != ContentDialogResult.Primary)
                return false;
            allowDirtyEviction = true;
        }

        var previous = _sessions.Active;
        CaptureActiveNotebookIntoSlot();
        if (previous != null)
            CheckpointStashedSlotInBackground(previous);

        var nextSlot = new WorkspaceSessionSlot
        {
            Id = Guid.NewGuid().ToString("N")[..12],
            DisplayName = customName ?? NextTempSessionName(),
            BoardColor = board,
            Paper = paper,
            PageFormat = format,
            A4 = format == PageFormat.A4,
        };
        if (!_sessions.TryAddAndActivate(nextSlot, allowDirtyEviction, out var evicted))
            return false;
        if (evicted != null)
        {
            evicted.Protection?.Dispose();
            DeleteSessionCheckpointFile(evicted.Id);
        }

        _notebookProtection = null;
        _assets.Clear();
        InvalidateObjectCache();
        ClearSelection();
        ClearObjectSelection();
        _path = null;
        _dirty = false;
        ApplyFreshBoardState(board, paper, format);
        UpdateWindowTitleWithDirty();
        UpdateSessionBar();
        return true;
    }

    private void ApplyFreshBoardState(BoardColor board, Paper paper, PageFormat format)
    {
        _pageFormat = format;
        _a4 = format == PageFormat.A4;
        _boardColor = board;
        _paper = paper;
        _zoom = 1;
        _x = _y = 0;
        _frames.Clear();
        _selectedFrame = -1;
        RebuildFrameOutlines();
        SyncFramePicker();
        var fresh = new InkDocument();
        _notebookPages.Clear();
        _notebookPages.Add(new NotebookPage(fresh));
        _notebookPageIndex = 0;
        BindInk(fresh);
        if (format != PageFormat.Infinite)
            FitCurrentNotebookPage();
        UpdateNotebookPageBar();
        ApplyChromeTheme();
        Refresh();
    }

    private async Task OpenNotebookInNewSessionCoreAsync(
        Notebook notebook,
        string? filePath,
        string? customDisplayName,
        FinkProtection? key,
        bool applySavedCamera,
        bool stashCurrentIfNonEmpty
    )
    {
        if (InPdf && !await LeavePdf())
            return;

        if (filePath != null && _sessions.FindByPath(filePath) is { } existing)
        {
            if (_sessions.Active?.Id != existing.Id)
            {
                RememberCurrentLocation();
                await _notebookDraft.WaitForWrite();
                _notebookDraft.Delete();
                var prev = _sessions.Active;
                CaptureActiveNotebookIntoSlot();
                if (prev != null)
                    CheckpointStashedSlotInBackground(prev);
                _sessions.TrySelect(existing.Id);
                RestoreSlotIntoActiveNotebook(existing);
            }
            if (key != null && _notebookProtection != key)
                key.Dispose();
            return;
        }

        if (stashCurrentIfNonEmpty && HasCurrentNotebookContent())
        {
            bool allowDirtyEviction = false;
            if (!_sessions.CanAddWithoutPrompt())
            {
                var answer = await ShowNotice(Notice(
                    Loc.T("Session.FullTitle"),
                    Loc.T("Session.FullBody"),
                    NoticeTone.Warning,
                    Loc.T("Common.Back"),
                    Loc.T("Session.ReplaceOldest")));
                if (answer != ContentDialogResult.Primary)
                    return;
                allowDirtyEviction = true;
            }

            RememberCurrentLocation();
            await _notebookDraft.WaitForWrite();
            _notebookDraft.Delete();
            var prev = _sessions.Active;
            CaptureActiveNotebookIntoSlot();
            if (prev != null)
                CheckpointStashedSlotInBackground(prev);

            var slot = new WorkspaceSessionSlot
            {
                Id = Guid.NewGuid().ToString("N")[..12],
                DisplayName = customDisplayName ?? (filePath != null ? Path.GetFileNameWithoutExtension(filePath) : NextTempSessionName()),
                FilePath = filePath,
            };
            if (!_sessions.TryAddAndActivate(slot, allowDirtyEviction, out var evicted))
                return;
            if (evicted != null)
            {
                evicted.Protection?.Dispose();
                DeleteSessionCheckpointFile(evicted.Id);
            }
            _notebookProtection = null;
        }
        else
        {
            await _notebookDraft.WaitForWrite();
            _notebookDraft.Delete();
            _notebookProtection?.Dispose();
            _notebookProtection = null;
        }

        var position = applySavedCamera && filePath != null ? Library.Find(filePath) : null;
        Apply(position == null ? notebook : notebook with
        {
            View = notebook.View with { Zoom = position.Zoom, X = position.X, Y = position.Y },
        });
        _notebookProtection = key;
        _path = filePath;
        _dirty = filePath == null; // Unsaved version snapshot is marked dirty until saved as a file.
        SyncActiveSlotMetadata(customDisplayName);
        if (filePath != null)
            RememberCurrentLocation();
    }

    private async Task CloseSessionSlotAsync(string slotId)
    {
        if (!CanEdit)
            return;
        if (_sessions.FindById(slotId) is not { } target)
            return;

        await Run(async () =>
        {
            bool isActive = !InPdf && _sessions.Active?.Id == slotId;
            bool isDirty = isActive ? _dirty : target.Dirty;
            if (isDirty)
            {
                var answer = await ShowNotice(Notice(
                    Loc.T("Session.CloseDirtyTitle"),
                    Loc.F("Session.CloseDirtyBody", target.DisplayName),
                    NoticeTone.Warning,
                    Loc.T("Common.Back"),
                    isActive ? Loc.T("Dialog.SaveNotebook") : "",
                    Loc.T("Dialog.DiscardChanges")));
                if (answer == ContentDialogResult.None)
                    return;
                if (answer == ContentDialogResult.Primary && isActive)
                {
                    if ((_path ?? PickSave()) is not { } savePath)
                        return;
                    await Write(savePath);
                }
            }

            if (_sessions.Count <= 1)
            {
                if (InPdf && !await LeavePdf())
                    return;
                await _notebookDraft.WaitForWrite();
                _notebookDraft.Delete();
                _notebookProtection?.Dispose();
                _notebookProtection = null;
                _assets.Clear();
                InvalidateObjectCache();
                ClearSelection();
                ClearObjectSelection();
                _path = null;
                _dirty = false;
                ApplyFreshBoardState(GetConfiguredDefaultBoard(), GetConfiguredDefaultPaper(), GetConfiguredDefaultPageFormat());
                target.FilePath = null;
                target.Dirty = false;
                target.Protection = null;
                target.DisplayName = NextTempSessionName();
                UpdateWindowTitleWithDirty();
                UpdateSessionBar();
                return;
            }

            if (isActive)
            {
                await _notebookDraft.WaitForWrite();
                _notebookDraft.Delete();
                _notebookProtection?.Dispose();
                _notebookProtection = null;
            }
            else
            {
                target.Protection?.Dispose();
                target.Protection = null;
            }
            DeleteSessionCheckpointFile(target.Id);

            if (_sessions.Remove(slotId, out _, out var nextActive) && isActive && nextActive != null)
            {
                RestoreSlotIntoActiveNotebook(nextActive);
                if (_dirty)
                    _notebookDraft.Changed(1);
            }
            else
            {
                UpdateSessionBar();
            }
        });
    }

    private void UpdateSessionBarLayout(double windowWidth)
    {
        if (_sessionStrip == null || _sessionPillsHost == null || _sessionCompactButton == null)
            return;
        bool compact = windowWidth > 0 && windowWidth < 820;
        if (compact != _sessionCompactMode)
        {
            _sessionCompactMode = compact;
            UpdateSessionBar();
        }
    }

    private void UpdateSessionBar()
    {
        if (_sessionStrip == null || _sessionPillsHost == null || _sessionCompactButton == null || _sessionAddButton == null)
            return;

        _sessionStrip.RequestedTheme = _theme.XamlTheme;
        if (_sessions.Active is { } activeSlot && !InPdf)
        {
            activeSlot.Dirty = _dirty;
            activeSlot.FilePath = _path;
            activeSlot.Protection = _notebookProtection;
        }

        string pdfLabelForKey = InPdf
            ? (_pdfProjectPath != null ? Path.GetFileNameWithoutExtension(_pdfProjectPath) : Path.GetFileNameWithoutExtension(_pdfName))
            : "";
        string stateKey = string.Join("|",
            _sessionCompactMode,
            _theme.IsDark,
            Loc.CurrentLanguage,
            InPdf,
            pdfLabelForKey,
            _pdfDirty,
            _pdfProtection != null,
            _sessions.Active?.Id ?? "",
            string.Join(";", _sessions.Slots.Select(s =>
            {
                bool a = !InPdf && _sessions.Active?.Id == s.Id;
                bool d = a ? _dirty : s.Dirty;
                bool l = (a ? _notebookProtection : s.Protection) != null;
                return $"{s.Id}:{s.DisplayName}:{a}:{d}:{l}";
            })));
        if (stateKey == _lastSessionBarKey)
            return;
        _lastSessionBarKey = stateKey;

        if (_sessionCompactMode)
        {
            _sessionPillsHost.Visibility = Visibility.Collapsed;
            _sessionCompactButton.Visibility = Visibility.Visible;
            var currentLabel = InPdf
                ? (_pdfProjectPath != null ? Path.GetFileNameWithoutExtension(_pdfProjectPath) : _pdfName)
                : (_sessions.Active?.DisplayName ?? Loc.T("App.Untitled"));
            bool currentDirty = InPdf ? _pdfDirty : _dirty;
            var btnRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5 };
            if (currentDirty)
            {
                btnRow.Children.Add(new TextBlock
                {
                    Text = "●",
                    FontSize = 9,
                    Foreground = Brush(Color.FromArgb(255, 232, 126, 20)),
                    VerticalAlignment = VerticalAlignment.Center,
                });
            }
            btnRow.Children.Add(new TextBlock
            {
                Text = Loc.F("Session.CountFormat", TruncateName(currentLabel, 14), _sessions.Count),
                FontSize = 11.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = _theme.TextPrimary,
                VerticalAlignment = VerticalAlignment.Center,
            });
            btnRow.Children.Add(new FontIcon
            {
                Glyph = "\uE70D",
                FontFamily = new FontFamily("Segoe MDL2 Assets"),
                FontSize = 9,
                Foreground = _theme.TextSecondary,
                VerticalAlignment = VerticalAlignment.Center,
            });
            _sessionCompactButton.Content = btnRow;
            _sessionCompactButton.Background = _theme.ActiveChip;
            _sessionCompactButton.BorderBrush = _theme.AccentBrush;
            return;
        }

        _sessionCompactButton.Visibility = Visibility.Collapsed;
        _sessionPillsHost.Visibility = Visibility.Visible;
        _sessionPillsHost.Children.Clear();

        int totalPills = _sessions.Count + (InPdf ? 1 : 0);
        double maxNameWidth = totalPills switch
        {
            <= 2 => 104,
            3 => 78,
            4 => 62,
            _ => 50,
        };

        foreach (var slot in _sessions.Slots)
        {
            bool active = !InPdf && _sessions.Active?.Id == slot.Id;
            bool dirty = active ? _dirty : slot.Dirty;
            bool locked = (active ? _notebookProtection : slot.Protection) != null;
            _sessionPillsHost.Children.Add(BuildSessionPill(
                slot.Id,
                slot.DisplayName,
                active,
                dirty,
                locked,
                isPdf: false,
                maxNameWidth));
        }

        if (InPdf)
        {
            string pdfLabel = _pdfProjectPath != null
                ? Path.GetFileNameWithoutExtension(_pdfProjectPath)
                : Path.GetFileNameWithoutExtension(_pdfName);
            _sessionPillsHost.Children.Add(BuildSessionPill(
                "__pdf__",
                string.IsNullOrWhiteSpace(pdfLabel) ? "PDF" : pdfLabel,
                active: true,
                dirty: _pdfDirty,
                locked: _pdfProtection != null,
                isPdf: true,
                maxNameWidth));
        }

        SetButtonTip(_sessionAddButton, Loc.T("Session.NewTooltip"));
    }

    private Border BuildSessionPill(
        string id,
        string label,
        bool active,
        bool dirty,
        bool locked,
        bool isPdf,
        double maxNameWidth
    )
    {
        bool dark = _theme.IsDark;
        Color activeBg = isPdf
            ? Color.FromArgb(dark ? (byte)90 : (byte)32, 204, 74, 65)
            : _theme.ActiveChip.Color;
        Color activeBorder = isPdf
            ? Color.FromArgb(255, 204, 74, 65)
            : _theme.AccentBrush.Color;
        Color idleBg = dark
            ? Color.FromArgb(140, 44, 50, 54)
            : Color.FromArgb(170, 236, 240, 242);
        Color idleBorder = dark
            ? Color.FromArgb(100, 82, 92, 98)
            : Color.FromArgb(120, 198, 208, 212);

        var row = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 4,
            VerticalAlignment = VerticalAlignment.Center,
        };

        if (isPdf)
        {
            row.Children.Add(new Border
            {
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(4, 0, 4, 0),
                Background = Brush(Color.FromArgb(255, 204, 74, 65)),
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock
                {
                    Text = Loc.T("Session.PdfBadge"),
                    FontSize = 9,
                    FontWeight = FontWeights.Bold,
                    Foreground = Brush(Colors.White),
                },
            });
        }

        if (dirty)
        {
            row.Children.Add(new TextBlock
            {
                Text = "●",
                FontSize = 8.5,
                Foreground = Brush(Color.FromArgb(255, 232, 126, 20)),
                VerticalAlignment = VerticalAlignment.Center,
            });
        }

        if (locked)
        {
            row.Children.Add(new FontIcon
            {
                Glyph = "\uE72E",
                FontFamily = new FontFamily("Segoe MDL2 Assets"),
                FontSize = 10,
                Foreground = _theme.TextSecondary,
                VerticalAlignment = VerticalAlignment.Center,
            });
        }

        var nameBtn = new Button
        {
            Content = new TextBlock
            {
                Text = label,
                FontSize = 11.5,
                FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal,
                Foreground = _theme.TextPrimary,
                MaxWidth = maxNameWidth,
                TextTrimming = TextTrimming.CharacterEllipsis,
            },
            Background = Brush(Colors.Transparent),
            BorderThickness = new Thickness(0),
            Padding = new Thickness(2, 1, 2, 1),
            MinHeight = 22,
            MinWidth = 20,
        };
        ToolTipService.SetToolTip(nameBtn, label);
        AutomationProperties.SetName(nameBtn, label);
        if (!isPdf)
            nameBtn.Click += async (_, _) => await SwitchToSessionAsync(id);
        row.Children.Add(nameBtn);

        var closeBtn = new Button
        {
            Content = new FontIcon
            {
                Glyph = "\uE8BB",
                FontFamily = new FontFamily("Segoe MDL2 Assets"),
                FontSize = 8.5,
                Foreground = _theme.TextSecondary,
            },
            Background = Brush(Colors.Transparent),
            BorderThickness = new Thickness(0),
            Padding = new Thickness(4, 2, 4, 2),
            MinHeight = 20,
            MinWidth = 20,
            CornerRadius = new CornerRadius(10),
        };
        SetButtonTip(closeBtn, isPdf ? Loc.T("Menu.ClosePdf") : Loc.T("Session.CloseTooltip"));
        if (isPdf)
            closeBtn.Click += (_, _) => ClosePdf();
        else
            closeBtn.Click += async (_, _) => await CloseSessionSlotAsync(id);
        row.Children.Add(closeBtn);

        return new Border
        {
            CornerRadius = new CornerRadius(13),
            Padding = new Thickness(7, 1, 3, 1),
            Background = Brush(active ? activeBg : idleBg),
            BorderBrush = Brush(active ? activeBorder : idleBorder),
            BorderThickness = new Thickness(1),
            Child = row,
        };
    }

    private void ShowCompactSessionsMenu(Button anchor)
    {
        var menu = new MenuFlyout();
        foreach (var slot in _sessions.Slots)
        {
            bool active = !InPdf && _sessions.Active?.Id == slot.Id;
            bool dirty = active ? _dirty : slot.Dirty;
            string text = (active ? "✓ " : "   ") + (dirty ? "● " : "") + slot.DisplayName;
            var item = new MenuFlyoutItem { Text = text };
            string slotId = slot.Id;
            item.Click += async (_, _) => await SwitchToSessionAsync(slotId);
            menu.Items.Add(item);
        }
        if (InPdf)
        {
            menu.Items.Add(new MenuFlyoutSeparator());
            var pdfItem = new MenuFlyoutItem
            {
                Text = "✓ [PDF] " + (_pdfDirty ? "● " : "") + (_pdfProjectPath != null ? Path.GetFileName(_pdfProjectPath) : _pdfName),
            };
            menu.Items.Add(pdfItem);
        }
        menu.Items.Add(new MenuFlyoutSeparator());
        var newItem = new MenuFlyoutItem
        {
            Text = Loc.T("Menu.NewNotebook"),
            Icon = new FontIcon { Glyph = "\uE710", FontFamily = new FontFamily("Segoe MDL2 Assets") },
            KeyboardAcceleratorTextOverride = "Ctrl+N",
        };
        newItem.Click += (_, _) => NewNotebook();
        menu.Items.Add(newItem);
        menu.ShowAt(anchor);
    }

    private static string TruncateName(string name, int maxChars) =>
        name.Length <= maxChars ? name : name[..(maxChars - 1)] + "…";

    private readonly object _sessionCheckpointLock = new();
    private readonly List<Task> _pendingSessionCheckpoints = [];

    private void TrackPendingSessionCheckpoint(Task task)
    {
        lock (_sessionCheckpointLock)
        {
            _pendingSessionCheckpoints.RemoveAll(t => t.IsCompleted);
            _pendingSessionCheckpoints.Add(task);
        }
    }

    private async Task FlushPendingSessionCheckpointsAsync()
    {
        Task[] snapshot;
        lock (_sessionCheckpointLock)
            snapshot = _pendingSessionCheckpoints.Where(t => !t.IsCompleted).ToArray();
        if (snapshot.Length == 0)
            return;
        try { await Task.WhenAll(snapshot).WaitAsync(TimeSpan.FromSeconds(5)); }
        catch { }
    }

    private void DisposeSessions()
    {
        foreach (var slot in _sessions.Slots)
        {
            if (slot.Protection != null && slot.Protection != _notebookProtection)
            {
                slot.Protection.Dispose();
                slot.Protection = null;
            }
        }
    }
}
