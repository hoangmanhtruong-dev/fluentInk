using System.IO;
using FluentInk.InkEngine;
using FluentInk.PdfEngine;
using Microsoft.Win32;
using Windows.UI.Xaml;

namespace FluentInk.UI;

internal sealed partial class Workspace
{
    private string? _pdfProjectPath;
    private string _pdfName = "";
    private PdfProjectAsset? _pdfProjectAsset;
    private string PdfDraftFolder => Path.Combine(_folder, "Pdf");

    private void MarkPdfChanged(int strokes = 1)
    {
        _pdfDirty = true;
        _pdfDraft.Changed(strokes);
        UpdatePdfPageStatus(_pdfPages[_pdfIndex]);
    }

    private PdfProjectContent SnapshotPdf() =>
        new(
            _pdfName,
            _pdfIndex,
            _pdfPages
                .Select(p => new PdfProjectPage(
                    p.SourceIndex,
                    p.Size.Width,
                    p.Size.Height,
                    p.Bookmark,
                    p.Ink?.CaptureStrokes() ?? []
                ))
                .ToArray()
        );

    private async Task OpenPdfProject(string path, bool recovered = false)
    {
        var (asset, content) = await PdfProjectFile.OpenAsync(path);
        PdfSource? source = null;
        try
        {
            source = await PdfSource.OpenAsync(asset.SourcePath, allowDelete: true);
            if (source.PageCount != content.Pages.Count(p => p.SourceIndex.HasValue))
                throw new InvalidDataException("Số trang PDF nguồn không khớp với dự án.");
            await EnsurePdfEntitlement(content.Pages.Count);
            var pages = content
                .Pages.Select(entry =>
                {
                    var page = new PdfSheet(entry.SourceIndex)
                    {
                        Size = new(entry.Width, entry.Height),
                        Bookmark = entry.Bookmark,
                    };
                    if (entry.Strokes.Count > 0)
                    {
                        page.Ink = new InkDocument();
                        page.Ink.Load(entry.Strokes);
                    }
                    return page;
                })
                .ToArray();
            var bitmap = await ReadPdfSheet(source, pages[content.CurrentPage]);
            if (!await LeavePdf())
                return;
            BeginPdf(
                source,
                pages,
                content.CurrentPage,
                bitmap,
                content.SourceName,
                recovered ? null : path,
                asset
            );
            source = null;
            asset = null!;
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

        await _pdfDraft.WaitForWrite();
        await PdfProjectFile.SaveAsync(target, _pdf!.Path, SnapshotPdf());
        _pdfProjectPath = target;
        _pdfDirty = false;
        SetPdfTitle();
        _pdfDraft.Delete();
        return true;
    }

    private void SetPdfTitle(bool recovered = false)
    {
        _window.Title =
            (_pdfProjectPath == null ? _pdfName : Path.GetFileName(_pdfProjectPath))
            + (recovered ? " (Bản nháp) · FluentInk" : " · FluentInk");
    }

    private async Task<bool> LeavePdf()
    {
        if (!InPdf)
            return true;
        if (!await ConfirmClosePdf())
            return false;
        await _pdfDraft.WaitForWrite();
        _pdfDraft.Delete();
        RestoreNotebook();
        return true;
    }
}
