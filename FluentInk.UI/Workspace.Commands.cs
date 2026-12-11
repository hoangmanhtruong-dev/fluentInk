using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using FluentInk.InkEngine;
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
        int strokes = Math.Abs(_document.Count - _lastInkCount);
        _lastInkCount = _document.Count;
        if (InPdf)
            MarkPdfChanged(strokes);
        else
            MarkNotebookChanged(strokes);
    }

    private async void Loaded(object sender, Windows.UI.Xaml.RoutedEventArgs e)
    {
        View.Loaded -= Loaded;
        InitializePremium();
        LoadPenSettings();
        await Run(async () =>
        {
            await RecoverDraft(_folder, "sổ", _notebookDraft, async path =>
            {
                Apply(await FinkFile.ReadAsync(path));
                _dirty = true;
            });
            await RecoverDraft(PdfDraftFolder, "dự án PDF", _pdfDraft, async path =>
            {
                await OpenPdfProject(path, recovered: true);
                _pdfDirty = true;
                SetPdfTitle(recovered: true);
            });
        });
    }

    private void Keyboard(ref MSG msg, ref bool handled)
    {
        if (handled || msg.message != 0x100 || !_window.IsActive || _searchDialog != null)
            return;
        int key = (int)msg.wParam;
        bool ctrl = GetKeyState(0x11) < 0,
            shift = GetKeyState(0x10) < 0;
        if (!ctrl && HandlePresentationKey(key, ((long)msg.lParam & (1L << 30)) != 0))
        {
            handled = true;
            return;
        }
        if (Presenting)
            return;
        if (ctrl && shift && key == 'D')
            ToggleHud();
        else if (ctrl && key == 'S')
            SaveFile();
        else if (ctrl && key == 'O')
            OpenFile();
        else if (ctrl && key == 'F')
            ShowHandwritingSearch();
        else if (!ctrl && InPdf && key is 0x21 or 0x22)
            NavigatePdf(_pdfIndex + (key == 0x21 ? -1 : 1));
        else if (ctrl && key == 'Z')
            History(shift);
        else if (ctrl && key == 'Y')
            History(true);
        else if (key == 0x2E && CanEdit && _selected.Count > 0)
            EditSelection(null);
        else if (key == 0x1B && (_selected.Count > 0 || _searchInkBounds != null))
            ClearSelection();
        else
            return;
        handled = true;
    }

    private NotebookView State() =>
        new(_paper.ToString(), _a4, _zoom, _x, _y, _frames.Count == 0 ? null : _frames.ToArray());

    private void Apply(Notebook notebook)
    {
        ClearSelection();
        RestoreView(notebook.View);
        _document.Load(notebook.Strokes);
        Refresh();
    }

    private void RestoreView(NotebookView v)
    {
        if (!Enum.TryParse<Paper>(v.Paper, out var paper) || !Enum.IsDefined(paper))
            throw new InvalidDataException("Mẫu giấy không được hỗ trợ.");
        _paper = paper;
        _a4 = v.A4;
        _zoom = v.Zoom;
        _x = v.X;
        _y = v.Y;
        RestoreFrames(v.Frames);
        Select(_tool);
        Refresh();
    }

    private void Error(Exception ex) =>
        W.MessageBox.Show(
            _window,
            ex.Message,
            "FluentInk",
            W.MessageBoxButton.OK,
            W.MessageBoxImage.Error
        );

    private async Task Run(Func<Task> operation)
    {
        if (_busy)
            return;
        _busy = true;
        _field.IsHitTestVisible = false;
        _ink.InkPresenter.IsInputEnabled = false;
        try
        {
            await operation();
        }
        catch (Exception ex)
        {
            Error(ex);
        }
        finally
        {
            _busy = false;
            _field.IsHitTestVisible = true;
            _ink.InkPresenter.IsInputEnabled = !Presenting && _pens.ContainsKey(_tool);
            if (_closeAfterOperation)
            {
                _closeAfterOperation = false;
                _ = _window.Dispatcher.BeginInvoke(_window.Close);
            }
        }
    }

    private const string Filter = "Sổ FluentInk (*.fink)|*.fink";

    private string? PickSave()
    {
        var picker = new SaveFileDialog
        {
            Filter = Filter,
            DefaultExt = ".fink",
            AddExtension = true,
            FileName = _path == null ? "FluentInk" : Path.GetFileName(_path),
        };
        return picker.ShowDialog(_window) == true ? picker.FileName : null;
    }

    private async Task Write(string path)
    {
        if (_notebookDraft.OwnsTarget(path) || _pdfDraft.OwnsTarget(path))
            throw new IOException("Hãy lưu sổ bên ngoài tệp nháp đang mở.");
        await _notebookDraft.WaitForWrite();
        await FinkFile.SaveAsync(path, State(), _document.All.Select(s => s.Value));
        _path = path;
        _dirty = false;
        _window.Title = Path.GetFileName(path) + " · FluentInk";
        _notebookDraft.Delete();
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

    private async void OpenFile()
    {
        if (!CanEdit)
            return;
        var picker = new OpenFileDialog { Filter = Filter + "|" + PdfFilter };
        if (picker.ShowDialog(_window) != true)
            return;
        await Run(async () =>
        {
            if (
                Path.GetExtension(picker.FileName)
                    .Equals(".pdf", StringComparison.OrdinalIgnoreCase)
            )
            {
                await OpenPdf(picker.FileName);
                return;
            }
            if (PdfProjectFile.IsProject(picker.FileName))
            {
                await OpenPdfProject(picker.FileName);
                return;
            }
            var notebook = await FinkFile.ReadAsync(picker.FileName);
            if (!await LeavePdf())
                return;
            if (_dirty)
            {
                var answer = W.MessageBox.Show(
                    _window,
                    "Lưu thay đổi trong sổ hiện tại trước khi mở?",
                    "FluentInk",
                    W.MessageBoxButton.YesNoCancel,
                    W.MessageBoxImage.Question
                );
                if (answer == W.MessageBoxResult.Cancel)
                    return;
                if (answer == W.MessageBoxResult.Yes)
                {
                    if ((_path ?? PickSave()) is not { } path)
                        return;
                    await Write(path);
                }
            }
            await _notebookDraft.WaitForWrite();
            Apply(notebook);
            _notebookDraft.Delete();
            _path = picker.FileName;
            _dirty = false;
            _window.Title = Path.GetFileName(_path) + " · FluentInk";
        });
    }

    private async void Closing(object? sender, CancelEventArgs e)
    {
        if (_closing)
            return;
        if (_busy)
        {
            e.Cancel = true;
            _closeAfterOperation = true;
            _searchDialog?.Hide();
            return;
        }
        if (_wet || _rulerInkPointer != null)
        {
            e.Cancel = true;
            return;
        }
        if (Presenting)
            ExitPresentation();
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
            if (InPdf)
            {
                await _pdfDraft.WaitForWrite();
                await WritePdfDraft();
            }
            await _notebookDraft.WaitForWrite();
            var notebookInk = _notebook?.Ink ?? _document;
            if (notebookInk.Count > 0 || (_notebook?.Dirty ?? _dirty) || _path != null)
                await WriteNotebookDraft(force: true);
            _notebookDraft.MarkClean();
            _pdfDraft.MarkClean();
            _closing = true;
            _ = _window.Dispatcher.BeginInvoke(_window.Close);
        }
        catch (Exception ex)
        {
            Error(ex);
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
        StopSmartInput();
        StopHud();
        ClearPresentationEffects();
    }
}
