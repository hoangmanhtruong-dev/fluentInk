using System.IO;
using FluentInk.InkEngine;
using FluentInk.PdfEngine;
using FluentInk.UI.Services;
using Microsoft.Win32;

namespace FluentInk.UI;

internal sealed partial class Workspace
{
    private string? _pdfProjectPath;
    private string _pdfName = "";
    private PdfProjectAsset? _pdfProjectAsset;
    private string PdfDraftFolder => Path.Combine(_folder, "Pdf");

    private void MarkPdfChanged(int strokes = 1)
    {
        bool wasDirty = _pdfDirty;
        _pdfDirty = true;
        _pdfDraft.Changed(strokes);
        UpdatePdfPageStatus(_pdfPages[_pdfIndex]);
        if (!wasDirty)
        {
            SetPdfTitle();
            UpdateSessionBar();
        }
    }

    private PdfProjectContent SnapshotPdf() =>
        new(
            _pdfName,
            _pdfIndex,
            _pdfPages
                .Select(p =>
                {
                    var snap = p.Ink?.CaptureStrokes() as InkDocument.StrokeSnapshot;
                    return new PdfProjectPage(
                        p.SourceIndex,
                        p.Size.Width,
                        p.Size.Height,
                        p.Bookmark,
                        snap ?? p.Ink?.CaptureStrokes() ?? [],
                        snap?.GetLayerIndices(),
                        p.Rotation,
                        p.Objects is { Count: > 0 } ? p.Objects.ToArray() : null
                    );
                })
                .ToArray(),
            _pdfLayers!.Capture(),
            CaptureActiveAssets()
        );

    private async Task OpenPdfProject(string path, bool recovered = false)
    {
        var key = await ReadProtection(path, recovering: recovered);
        try
        {
            await OpenPdfProjectWithProtection(path, recovered, key);
        }
        finally
        {
            if (_pdfProtection != key)
                key?.Dispose();
        }
    }

    private async Task OpenPdfProjectWithProtection(string path, bool recovered, FinkProtection? key)
    {
        var (asset, content) = await PdfProjectFile.OpenAsync(path, key);
        PdfSource? source = null;
        try
        {
            source = await PdfSource.OpenAsync(asset.OpenRead(), asset.SourcePath);
            if (source.PageCount != content.Pages.Count(p => p.SourceIndex.HasValue))
                throw new InvalidDataException("Số trang PDF nguồn không khớp với dự án.");
            await EnsurePdfEntitlement(content.Pages.Count);
            var layers = new InkLayers(content.Layers);
            var pages = content
                .Pages.Select(entry =>
                {
                    var page = new PdfSheet(entry.SourceIndex)
                    {
                        Rotation = entry.Rotation,
                        BaseSize = entry.Rotation % 180 == 0
                            ? new(entry.Width, entry.Height)
                            : new(entry.Height, entry.Width),
                        Bookmark = entry.Bookmark,
                        Objects = entry.Objects is { Count: > 0 } ? entry.Objects.ToList() : null,
                    };
                    if (entry.Strokes.Count > 0)
                    {
                        page.Ink = new InkDocument(layers);
                        page.Ink.Load(entry.Strokes, entry.LayerIndices);
                    }
                    return page;
                })
                .ToArray();
            var position = recovered ? null : Library.Find(path);
            int index = Math.Min(position?.Page ?? content.CurrentPage, pages.Length - 1);
            var bitmap = await ReadPdfSheet(source, pages[index]);
            if (!await LeavePdf())
                return;
            BeginPdf(
                source,
                pages,
                index,
                bitmap,
                content.SourceName,
                recovered ? null : path,
                asset,
                layers,
                content.Assets
            );
            source = null;
            asset = null!;
            _pdfProtection = key;
            SetPdfTitle(recovered);
            if (!recovered)
                RestorePdfLocation(path, position, index);
        }
        finally
        {
            source?.Dispose();
            asset?.Dispose();
        }
    }

    private async Task<bool> SavePdfProject(bool saveAs = false)
    {
        string? target = saveAs ? null : _pdfProjectPath;
        if (target == null)
        {
            var dialog = new SaveFileDialog
            {
                Filter = "Dự án PDF FluentInk (*.fink)|*.fink",
                DefaultExt = ".fink",
                AddExtension = true,
                FileName = Path.GetFileNameWithoutExtension(_pdfProjectPath ?? _pdfName) + ".fink",
            };
            if (dialog.ShowDialog(_window) != true)
                return false;
            target = dialog.FileName;
        }
        if (_pdfDraft.OwnsTarget(target) || _notebookDraft.OwnsTarget(target))
            throw new IOException("Hãy lưu dự án bên ngoài tệp nháp đang mở.");
        CheckSaveProtection(target, _pdfProtection);

        await _pdfDraft.WaitForWrite();
        await LibraryStore.SaveVersioned(target, previous =>
            PdfProjectFile.SaveAsync(target, OpenCurrentPdfSource, SnapshotPdf(), previous, _pdfProtection));
        _pdfProjectPath = target;
        _pdfLibraryPath = target;
        _pdfDirty = false;
        RememberCurrentLocation();
        SetPdfTitle();
        _pdfDraft.Delete();
        UpdateSessionBar();
        ShowToast(Loc.T("Toast.Saved"), NoticeTone.Success);
        RecordSuccessfulMilestone();
        return true;
    }

    private void SetPdfTitle(bool recovered = false)
    {
        string prefix = _pdfDirty ? "● " : "";
        _window.Title =
            prefix
            + (_pdfProjectPath == null ? _pdfName : Path.GetFileName(_pdfProjectPath))
            + (_pdfProtection == null ? "" : " (Có khóa)")
            + (recovered ? " (Bản nháp) · FluentInk" : " · FluentInk");
    }

    private async Task<bool> LeavePdf()
    {
        if (!InPdf)
            return true;
        RememberCurrentLocation();
        if (!await ConfirmClosePdf())
            return false;
        await _pdfDraft.WaitForWrite();
        _pdfDraft.Delete();
        RestoreNotebook();
        return true;
    }
}
