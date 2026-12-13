using System.IO;
using FluentInk.PdfEngine;
using Microsoft.Win32;
using W = System.Windows;

namespace FluentInk.UI;

internal sealed partial class Workspace
{
    private async void ExportPdfSummary()
    {
        if (!CanEdit || !InPdf)
            return;
        if (!_pdfPages.Any(page => page.Ink?.VisibleCount > 0))
        {
            W.MessageBox.Show(_window, "PDF chưa có nét viết hoặc tô sáng để tóm tắt.", "FluentInk");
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
            await Run(() => WritePdfSummary(picker.FileName));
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
