using System.IO;
using FluentInk.PdfEngine;
using FluentInk.UI.Services;
using Microsoft.Win32;

namespace FluentInk.UI;

internal sealed partial class Workspace
{
    private async void ExportPdfSummary()
    {
        if (!CanEdit || !InPdf)
            return;
        if (!_pdfPages.Any(page => page.Ink?.VisibleCount > 0))
        {
            await Run(async () => await ShowNotice(Notice(
                Loc.T("PdfSummary.EmptyTitle"),
                Loc.T("PdfSummary.EmptyBody"),
                NoticeTone.Warning,
                Loc.T("Common.Close"),
                subtitle: Loc.T("Menu.ExportPdfSummary")
            )));
            return;
        }
        var picker = new SaveFileDialog
        {
            Filter = PdfFilter,
            Title = CurrentProtection == null ? "Xuất tóm tắt chú thích" : "Xuất tóm tắt không khóa PIN",
            DefaultExt = ".pdf",
            AddExtension = true,
            FileName = Path.GetFileNameWithoutExtension(_pdfProjectPath ?? _pdfName) + "-tom-tat.pdf",
        };
        if (picker.ShowDialog(_window) == true)
        {
            bool written = false;
            await Run(async () =>
            {
                await WritePdfSummary(picker.FileName);
                written = true;
            });
            if (written && !_closeAfterOperation)
                ShowToast(Loc.T("Toast.Exported"), NoticeTone.Success, Loc.T("Common.OpenFolder"), () => ErrorDiagnostics.RevealFile(picker.FileName), 4200);
        }
    }

    private Task WritePdfSummary(string target)
    {
        if (!Path.GetExtension(target).Equals(".pdf", StringComparison.OrdinalIgnoreCase))
            throw new IOException("Hãy chọn tên tệp có đuôi .pdf.");
        var source = _pdf!;
        var pages = _pdfPages.Select(page => new PdfExport.AnnotationPage(
            page.SourceIndex, page.Size, page.Bookmark, page.Ink?.CaptureVisibleStrokes() ?? [])).ToArray();
        return Task.Run(() => PdfExport.SaveSummaryAsync(source, target, pages));
    }
}
