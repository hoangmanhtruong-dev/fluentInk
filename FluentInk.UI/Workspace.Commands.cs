using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using FluentInk.Core;
using FluentInk.InkEngine;
using FluentInk.UI.Services;
using Microsoft.Win32;
using W = System.Windows;

namespace FluentInk.UI;

internal sealed partial class Workspace
{
    private bool _dirty,
        _busy,
        _closing,
        _closeAfterOperation;
    private string? _path;
    private readonly string _folder = Environment.GetEnvironmentVariable("FLUENTINK_DATA_DIR")
        ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "FluentInk",
            "Drafts"
        );

    [DllImport("user32")]
    private static extern short GetKeyState(int key);

    [DllImport("user32")]
    private static extern bool ReleaseCapture();

    [DllImport("user32")]
    private static extern bool PostMessage(nint window, uint message, nint w, nint l);

    [DllImport("user32")]
    private static extern uint GetClipboardSequenceNumber();

    private void NativeDrag()
    {
        ReleaseCapture();
        PostMessage(new WindowInteropHelper(_window).Handle, 0x112, 0xF012, 0);
    }

    private void InitializeCommands()
    {
        ComponentDispatcher.ThreadPreprocessMessage += Keyboard;
        View.AddHandler(
            Windows.UI.Xaml.UIElement.KeyDownEvent,
            new Windows.UI.Xaml.Input.KeyEventHandler(IslandKeyDown),
            true
        );
        _window.Closing += Closing;
        _document.Changed += DocumentChanged;
        _draftTimer.Tick += DraftTick;
        _draftTimer.Start();
        View.Loaded += Loaded;
    }

    private void DocumentChanged(RBush.Envelope area)
    {
        ClearSearchHighlight();
        if (!InPdf && _quickStartCard?.Visibility == Windows.UI.Xaml.Visibility.Visible)
            DismissQuickStart();
        int strokes = Math.Abs(_document.Count - _lastInkCount);
        _lastInkCount = _document.Count;
        if (InPdf)
            MarkPdfChanged(strokes);
        else
            MarkNotebookChanged(strokes);
        ScheduleIdleHandwritingIndex();
    }

    private async void Loaded(object sender, Windows.UI.Xaml.RoutedEventArgs e)
    {
        View.Loaded -= Loaded;
        try
        {
            InitializePremium();
            RecordLaunchForReview();
            LoadPenSettings();
            _snapTemplates = _settings?.Data.SnapTemplates ?? File.Exists(TemplateSettingsPath);
            _ = Task.Run(() => PdfProjectFile.CleanupOrphanTempFiles());
            await Run(RecoverWorkspaceDrafts);
            if (_startupFile != null && File.Exists(_startupFile) && !_closeAfterOperation)
                await OpenLibraryDocument(_startupFile);
            else if (!_closeAfterOperation)
                MaybeShowOnboarding();
        }
        catch (Exception ex)
        {
            await ShowError(ex);
        }
    }

    private async Task RecoverWorkspaceDrafts()
    {
        await RecoverDraft(_folder, Loc.T("Draft.LabelNotebook"), _notebookDraft, async path =>
        {
            var key = await ReadProtection(path, recovering: true);
            try
            {
                Apply(await FinkFile.ReadAsync(path, key));
                _notebookProtection?.Dispose();
                _notebookProtection = key;
            }
            finally
            {
                if (_notebookProtection != key)
                    key?.Dispose();
            }
            _path = null;
            _dirty = true;
            _window.Title = Loc.T("App.RecoveredTitle");
            SyncActiveSlotMetadata(Loc.T("App.Untitled"));
        });
        await RecoverDraft(PdfDraftFolder, Loc.T("Draft.LabelPdf"), _pdfDraft, async path =>
        {
            await OpenPdfProject(path, recovered: true);
            _pdfDirty = true;
            SetPdfTitle(recovered: true);
            UpdateSessionBar();
        });
    }

    private bool IsTextInputFocused()
    {
        if (View.XamlRoot == null)
            return false;
        var focused = Windows.UI.Xaml.Input.FocusManager.GetFocusedElement(View.XamlRoot);
        return focused is Windows.UI.Xaml.Controls.TextBox
            or Windows.UI.Xaml.Controls.PasswordBox
            or Windows.UI.Xaml.Controls.ComboBox;
    }

    private void Keyboard(ref MSG msg, ref bool handled)
    {
        if (handled || msg.message != 0x100 || !_window.IsActive || _searchDialog != null)
            return;
        int key = (int)msg.wParam;
        if (IsGuideOpen)
        {
            handled = HandleGuideKey(key);
            return;
        }
        if (IsAiTourOpen)
        {
            handled = HandleAiTourKey(key);
            return;
        }
        bool ctrl = GetKeyState(0x11) < 0,
            shift = GetKeyState(0x10) < 0,
            alt = GetKeyState(0x12) < 0;
        if (!ctrl && HandlePresentationKey(key, ((long)msg.lParam & (1L << 30)) != 0))
        {
            handled = true;
            return;
        }
        if (Presenting)
            return;
        if (!ctrl && !alt && CanEdit && !IsTextInputFocused()
            && _layerDialog == null && _pinDialog == null && _activeNotice == null)
        {
            if (key is >= '1' and <= '7')
            {
                SelectQuickColor(key - '1');
                handled = true;
                return;
            }
            if (key == 'B') { Select(Tool.Pen); handled = true; return; }
            if (key == 'H') { Select(Tool.Marker); handled = true; return; }
            if (key == 'E') { Select(Tool.Eraser); handled = true; return; }
            if (key == 'L') { Select(Tool.Lasso); handled = true; return; }
            if (key == 'R') { ToggleRuler(); handled = true; return; }
            if (key == 'P') { ToggleProtractor(); handled = true; return; }
            if (key == 0x09 && !shift) { ToggleFocusMode(); handled = true; return; }
        }
        if (!ctrl && !alt && key == 0x7A) // F11 Fullscreen
            ToggleWindowFullscreen();
        else if (ctrl && key == 0x09)
            SwitchSessionByOffset(shift ? -1 : 1);
        else if (ctrl && shift && key == 'A')
            ToggleAiChatPanel();
        else if (ctrl && shift && key == 'O')
            ToggleScreenAnnotationOverlay();
        else if (ctrl && shift && key == 'D')
            ToggleHud();
        else if (ctrl && shift && key == 'L')
            ShowInkLayers();
        else if (ctrl && key == 'L')
            ShowLibrary();
        else if (ctrl && shift && key == 'W')
            ToggleWritingZoom();
        else if (ctrl && shift && key == 'G')
            ShowTemplates();
        else if (ctrl && key == 'N')
            NewNotebook();
        else if (ctrl && shift && key == 'S')
            SaveFileAs();
        else if (ctrl && key == 'S')
            SaveFile();
        else if (ctrl && key == 'O')
            OpenFile();
        else if (ctrl && key == 'E')
            ShowExportHub();
        else if (ctrl && key == 'P')
            QuickPrintDocument();
        else if (ctrl && key == 'R' && CanEdit)
        {
            if (_selected.Count > 0)
                RecognizeSelection(Loc.CurrentLanguage == "vi" ? HandwritingLanguage.Vietnamese : HandwritingLanguage.English);
            else
                ShowHandwritingSearch();
        }
        else if (ctrl && key == 0xBC)
            ShowSettings();
        else if (ctrl && key == 'F')
            ShowHandwritingSearch();
        else if (ctrl && key == 'C' && CanEdit && !IsTextInputFocused())
            CopySelection();
        else if (ctrl && key == 'X' && CanEdit && !IsTextInputFocused())
            CutSelection();
        else if (ctrl && key == 'V' && CanEdit && !IsTextInputFocused())
            PasteClipboard();
        else if (ctrl && key == 'D' && CanEdit && !IsTextInputFocused())
            DuplicateSelection();
        else if (!ctrl && InPdf && key is 0x21 or 0x22)
            NavigatePdf(_pdfIndex + (key == 0x21 ? -1 : 1));
        else if (!ctrl && !InPdf && _pageFormat != PageFormat.Infinite && key is 0x21 or 0x22)
            NavigateNotebookPage(_notebookPageIndex + (key == 0x21 ? -1 : 1));
        else if (ctrl && key == 'Z' && !IsTextInputFocused())
            History(shift);
        else if (ctrl && key == 'Y' && !IsTextInputFocused())
            History(true);
        else if (key == 0x2E && CanEdit && !IsTextInputFocused() && _selected.Count > 0)
            EditSelection(null);
        else if (key == 0x2E && CanEdit && !IsTextInputFocused() && _selectedObjectId is { } objId)
        {
            var before = CurrentObjects.ToList();
            CurrentObjects.RemoveAll(o => o.Id == objId);
            PushObjectsUndoSnapshot(before, CurrentObjects);
            ClearObjectSelection();
            ObjectsChanged();
        }
        else if (key == 0x1B && IsLeftFileDrawerOpen)
            CloseLeftFileDrawer();
        else if (key == 0x1B && IsVerticalSpaceToolActive)
            CancelVerticalSpaceTool();
        else if (key == 0x1B && IsEyedropperActive)
            CancelEyedropper();
        else if (key == 0x1B && _templateKind != null)
            CancelTemplate();
        else if (key == 0x1B && _zoomPicker?.Visibility == Windows.UI.Xaml.Visibility.Visible)
            PickWritingRegion(false);
        else if (key == 0x1B && (_selected.Count > 0 || _selectedObjectId != null || _searchInkBounds != null))
        {
            ClearSelection();
            ClearObjectSelection();
            Refresh();
        }
        else
            return;
        handled = true;
    }

    private void ToggleWindowFullscreen()
    {
        if (_window.WindowState == W.WindowState.Maximized && _window.WindowStyle == W.WindowStyle.None)
        {
            _window.WindowState = W.WindowState.Normal;
        }
        else
        {
            _window.WindowState = W.WindowState.Maximized;
        }
    }

    private NotebookView State() =>
        new(
            _paper.ToString(),
            _a4,
            _zoom,
            _x,
            _y,
            _frames.Count == 0 ? null : _frames.ToArray(),
            _pageFormat == PageFormat.Infinite || (_pageFormat == PageFormat.A4 && _notebookPages.Count <= 1)
                ? null
                : _pageFormat.ToString(),
            _notebookPages.Count > 1 ? _notebookPageIndex : null,
            _notebookPages.Count > 1 ? _notebookPages.Count : null,
            _boardColor == BoardColor.White || _paper == Paper.Oled ? null : _boardColor.ToString()
        );

    private void Apply(Notebook notebook)
    {
        var layers = new InkLayers(notebook.Layers);
        _assets.Load(notebook.Assets);
        InvalidateObjectCache();
        ClearObjectSelection();

        _notebookPages.Clear();
        if (notebook.Pages is { Count: > 0 } loadedPages)
        {
            foreach (var p in loadedPages)
            {
                var doc = new InkDocument(layers);
                doc.Load(p.Strokes, p.LayerIndices);
                Paper? pagePaper = p.Paper != null && Enum.TryParse<Paper>(p.Paper, out var parsed) ? parsed : null;
                _notebookPages.Add(new NotebookPage(doc, p.Objects?.ToList(), pagePaper));
            }
        }
        else
        {
            var doc = new InkDocument(layers);
            doc.Load(notebook.Strokes, notebook.LayerIndices);
            _notebookPages.Add(new NotebookPage(doc, notebook.Objects?.ToList()));
        }

        _notebookPageIndex = Math.Clamp(notebook.View.CurrentPage ?? 0, 0, _notebookPages.Count - 1);
        ClearSelection();
        RestoreView(notebook.View);
        BindInk(_notebookPages[_notebookPageIndex].Ink);
        RestoreNotebookAudio(notebook);
        UpdateNotebookPageBar();
        Refresh();
    }

    private void RestoreView(NotebookView v)
    {
        if (!Enum.TryParse<Paper>(v.Paper, out var paper) || !Enum.IsDefined(paper))
            throw new InvalidDataException(Loc.T("Dialog.UnsupportedPaper"));
        _paper = paper;
        if (v.BoardColor != null && Enum.TryParse<BoardColor>(v.BoardColor, out var bc) && Enum.IsDefined(bc))
            _boardColor = bc;
        else
            _boardColor = paper == Paper.Oled ? BoardColor.OledBlack : BoardColor.White;
        if (v.PageFormat != null && Enum.TryParse<PageFormat>(v.PageFormat, out var fmt) && Enum.IsDefined(fmt))
            _pageFormat = fmt;
        else
            _pageFormat = v.A4 ? PageFormat.A4 : PageFormat.Infinite;
        _a4 = v.A4 || _pageFormat == PageFormat.A4;
        _zoom = v.Zoom;
        _x = v.X;
        _y = v.Y;
        RestoreFrames(v.Frames);
        ApplyChromeTheme();
        UpdateNotebookPageBar();
        Refresh();
    }

    private async Task Run(Func<Task> operation)
    {
        if (_busy)
            return;
        _busy = true;
        _field.IsHitTestVisible = false;
        UpdateWritingInput();
        try
        {
            await operation();
        }
        catch (OperationCanceledException) { }
        catch (PdfPageLimitException limitEx)
        {
            var choice = await ShowNotice(Notice(
                Loc.T("Dialog.PdfLimitTitle"),
                Loc.F("Dialog.PdfLimitBody", limitEx.PageCount, limitEx.Limit),
                NoticeTone.Premium,
                Loc.T("Common.Close"),
                Loc.T("Dialog.UpgradePremium"),
                subtitle: Loc.T("Sub.Premium")));
            if (choice == Windows.UI.Xaml.Controls.ContentDialogResult.Primary)
                _openPremiumAfterRun = true;
        }
        catch (Exception ex)
        {
            await ShowError(ex);
        }
        finally
        {
            _busy = false;
            _field.IsHitTestVisible = true;
            UpdateWritingInput();
            if (_closeAfterOperation)
            {
                _closeAfterOperation = false;
                _ = _window.Dispatcher.BeginInvoke(_window.Close);
            }
            else if (_openPremiumAfterRun)
            {
                _openPremiumAfterRun = false;
                ShowPremium(Loc.T("Dialog.PdfLimitTitle"));
            }
        }
    }

    private string Filter => $"{Loc.T("Filter.FinkFiles")} (*.fink)|*.fink";

    private string? PickSave()
    {
        var picker = new SaveFileDialog
        {
            Filter = Filter,
            DefaultExt = ".fink",
            AddExtension = true,
            FileName = _path == null ? "FluentInk" : Path.GetFileName(_path),
        };
        if (_path == null && !string.IsNullOrWhiteSpace(_settings?.Data.DefaultFolder) && Directory.Exists(_settings.Data.DefaultFolder))
            picker.InitialDirectory = _settings.Data.DefaultFolder;
        return picker.ShowDialog(_window) == true ? picker.FileName : null;
    }

    private Task SaveNotebookToPath(string path, FinkProtection? protection)
    {
        var pages = CaptureNotebookPages();
        var assets = CaptureActiveAssets();
        var audioTrack = _audioTrack;
        var audioBytes = GetEmbeddableAudioBytes(audioTrack);
        bool multiOrObjects = _notebookPages.Count > 1
            || pages[0].Objects != null
            || _pageFormat is PageFormat.Letter or PageFormat.Slide16x9
            || (_boardColor != BoardColor.White && _paper != Paper.Oled)
            || audioTrack != null;
        return LibraryStore.SaveVersioned(path, previous =>
            FinkFile.SaveSnapshotAsync(
                path,
                State(),
                pages[0].Strokes,
                previous,
                _document.Layers.Capture(),
                pages[0].LayerIndices,
                protection,
                pages[0].Objects,
                assets,
                multiOrObjects ? pages : null,
                audioTrack,
                audioBytes
            ), EffectiveHistoryRetention());
    }

    private Task SaveNotebookSnapshotOnly(string path, FinkProtection? protection)
    {
        var pages = CaptureNotebookPages();
        var assets = CaptureActiveAssets();
        var audioTrack = _audioTrack;
        var audioBytes = GetEmbeddableAudioBytes(audioTrack);
        bool multiOrObjects = _notebookPages.Count > 1
            || pages[0].Objects != null
            || _pageFormat is PageFormat.Letter or PageFormat.Slide16x9
            || (_boardColor != BoardColor.White && _paper != Paper.Oled)
            || audioTrack != null;
        return FinkFile.SaveSnapshotAsync(
            path,
            State(),
            pages[0].Strokes,
            null,
            _document.Layers.Capture(),
            pages[0].LayerIndices,
            protection,
            pages[0].Objects,
            assets,
            multiOrObjects ? pages : null,
            audioTrack,
            audioBytes
        );
    }

    private async Task Write(string path)
    {
        if (_notebookDraft.OwnsTarget(path) || _pdfDraft.OwnsTarget(path))
            throw new IOException(Loc.T("Dialog.SaveOutsideDraft"));
        CheckSaveProtection(path, _notebookProtection);
        await _notebookDraft.WaitForWrite();
        await SaveNotebookToPath(path, _notebookProtection);
        if (_notebookProtection == null && _notebookPages.Count > 0)
            UpdateSavedNotebookThumbnail(path, State(), _document.Layers.Capture(), _notebookPages[0].Ink.CaptureStrokes(), _notebookPages[0].Objects);
        _path = path;
        _dirty = false;
        RememberCurrentLocation();
        SyncActiveSlotMetadata();
        _notebookDraft.Delete();
        ShowToast(Loc.T("Toast.Saved"), NoticeTone.Success);
        RecordSuccessfulMilestone();
    }

    private async void SaveFile()
    {
        if (InPdf)
        {
            if (CanEdit)
                await Run(async () =>
                {
                    await SavePdfProject();
                });
            return;
        }
        if (CanEdit && (_path ?? PickSave()) is { } path)
            await Run(() => Write(path));
    }

    private async void SaveFileAs()
    {
        if (CanEdit && InPdf)
        {
            await Run(async () =>
            {
                await SavePdfProject(saveAs: true);
            });
            return;
        }
        if (CanEdit && PickSave() is { } path)
            await Run(() => Write(path));
    }

    private Task OpenLibraryDocument(string file) =>
        Run(async () =>
        {
            RememberCurrentLocation();
            if (
                Path.GetExtension(file)
                    .Equals(".pdf", StringComparison.OrdinalIgnoreCase)
            )
            {
                await OpenPdf(file);
                return;
            }
            var key = await ReadProtection(file);
            try
            {
                if (PdfProjectFile.IsProject(file, key))
                    await OpenPdfProjectWithProtection(file, false, key);
                else
                    await OpenNotebookFile(file, key);
            }
            finally
            {
                if (_pdfProtection != key && _notebookProtection != key)
                    key?.Dispose();
            }
        });

    private async Task OpenNotebookFile(string file, FinkProtection? key)
    {
        var notebook = await FinkFile.ReadAsync(file, key);
        if (!await LeavePdf())
            return;
        if (_dirty)
        {
            var answer = await ShowNotice(Notice(
                Loc.T("Dialog.SaveBeforeOpenTitle"),
                Loc.T("Dialog.SaveBeforeOpenBody"),
                NoticeTone.Warning,
                Loc.T("Common.Back"),
                Loc.T("Dialog.SaveNotebook"),
                Loc.T("Dialog.DiscardChanges")));
            if (answer == Windows.UI.Xaml.Controls.ContentDialogResult.None)
                return;
            if (answer == Windows.UI.Xaml.Controls.ContentDialogResult.Primary)
            {
                if ((_path ?? PickSave()) is not { } path)
                    return;
                await Write(path);
            }
        }
        await _notebookDraft.WaitForWrite();
        RememberCurrentLocation();
        var position = Library.Find(file);
        Apply(position == null ? notebook : notebook with
        {
            View = notebook.View with { Zoom = position.Zoom, X = position.X, Y = position.Y },
        });
        _notebookProtection?.Dispose();
        _notebookProtection = key;
        _notebookDraft.Delete();
        _path = file;
        _dirty = false;
        SyncActiveSlotMetadata();
        RememberCurrentLocation();
    }

    private async void Closing(object? sender, CancelEventArgs e)
    {
        if (_closing)
            return;
        ErrorDiagnostics.WriteLifecycleEvent($"Workspace.Closing enter busy={_busy} wet={_wet} zoomWriting={_zoomWriting} presenting={Presenting} dirty={_dirty || _pdfDirty}");
        if (_busy)
        {
            e.Cancel = true;
            _closeAfterOperation = true;
            _searchDialog?.Hide();
            _layerDialog?.Hide();
            _pinDialog?.Hide();
            _activeNotice?.Hide();
            _activeModalDialog?.Hide();
            return;
        }
        if (_wet || _zoomWriting || _rulerInkPointer != null || _protractorInkPointer != null || _protractorDragPointer != null)
        {
            e.Cancel = true;
            return;
        }
        if (Presenting)
            ExitPresentation();
        CloseLeftFileDrawer();
        CloseOnboarding(persist: false);
        CloseTour(persist: false);
        CancelTemplate();
        if (_penErasePointer is { } penPointer)
            EndPenErase(penPointer);
        if (_eraser != null)
        {
            _document.FinishErase();
            _eraser = null;
        }
        e.Cancel = true;
        _busy = true;
        View.IsHitTestVisible = false;
        _ink.InkPresenter.IsInputEnabled = false;
        try
        {
            RememberCurrentLocation();
            if (InPdf)
            {
                await _pdfDraft.WaitForWrite();
                await WritePdfDraft();
            }
            await _notebookDraft.WaitForWrite();
            var notebookInk = _notebook?.Ink ?? _document;
            bool hasNotebookPagesContent = _notebookPages.Count > 1 || _notebookPages.Any(p => p.Objects.Count > 0 || p.Ink.Count > 0);
            if ((_notebook?.Dirty ?? _dirty) || (_path == null && (notebookInk.Count > 0 || hasNotebookPagesContent)))
                await WriteNotebookDraft(force: true);
            _notebookDraft.MarkClean();
            _pdfDraft.MarkClean();
            await FlushPendingSessionCheckpointsAsync();
            ErrorDiagnostics.WriteLifecycleEvent("Workspace.Closing complete -> final Close()");
            _closing = true;
            _ = _window.Dispatcher.BeginInvoke(_window.Close);
        }
        catch (Exception ex)
        {
            await ShowError(ex);
            View.IsHitTestVisible = true;
            Select(_tool);
        }
        finally
        {
            _busy = false;
            if (!_closing)
            {
                View.IsHitTestVisible = true;
                Select(_tool);
            }
        }
    }

    private void ShutdownCommands()
    {
        DisposePremium();
        ComponentDispatcher.ThreadPreprocessMessage -= Keyboard;
        _window.Closing -= Closing;
        _document.Changed -= DocumentChanged;
        _draftTimer.Stop();
        _draftTimer.Tick -= DraftTick;
        _notebookDraft.Dispose();
        _pdfDraft.Dispose();
        StopPdfThumbnails();
        _pdf?.Dispose();
        _pdfProjectAsset?.Dispose();
        _pdfProtection?.Dispose();
        _notebookProtection?.Dispose();
        DisposeSessions();
        CancelIdleHandwritingIndex();
        var pngRenderer = _sharedPngRenderer;
        _sharedPngRenderer = null;
        if (pngRenderer != null)
            Task.Run(() => { lock (_pngRendererLock) pngRenderer.Dispose(); }).Wait(1000);
        VietnameseModelCache.Release();
        StopSmartInput();
        StopHud();
        StopToast();
        ClearPresentationEffects();
    }
}
