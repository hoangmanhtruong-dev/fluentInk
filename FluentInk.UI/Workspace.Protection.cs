using System.IO;
using System.Security.Cryptography;
using FluentInk.InkEngine;
using Microsoft.Win32;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using W = System.Windows;

namespace FluentInk.UI;

internal sealed partial class Workspace
{
    private FinkProtection? _notebookProtection, _pdfProtection;
    private ContentDialog? _pinDialog;
    private FinkProtection? CurrentProtection => InPdf ? _pdfProtection : _notebookProtection;

    private async void ProtectDocument()
    {
        if (!CanEdit)
            return;
        if (CurrentProtection != null)
        {
            W.MessageBox.Show(_window, "Tài liệu đang được bảo vệ bằng PIN. FluentInk sẽ hỏi PIN ở lần mở tiếp theo.", "FluentInk");
            return;
        }
        await Run(async () =>
        {
            var path = InPdf ? _pdfProjectPath ?? _pdfName : _path;
            var picker = new SaveFileDialog
            {
                Filter = Filter,
                DefaultExt = ".fink",
                AddExtension = true,
                FileName = Path.GetFileNameWithoutExtension(path ?? "FluentInk") + "-locked.fink",
                Title = "Lưu bản sao có khóa PIN",
            };
            if (picker.ShowDialog(_window) != true)
                return;
            if (File.Exists(picker.FileName))
                throw new IOException("Hãy chọn tên tệp mới để lưu bản có khóa PIN.");
            var key = await RequestPin(null);
            try
            {
                await SaveLockedCopy(picker.FileName, key);
            }
            finally
            {
                if (CurrentProtection != key)
                    key.Dispose();
            }
        });
    }

    private async Task<FinkProtection?> ReadProtection(string path, bool recovering = false) =>
        FinkProtection.IsProtected(path)
            ? await RequestPin(path, recovering && File.Exists(path + ".previous"))
            : null;

    private async Task<FinkProtection> RequestPin(string? path, bool tryPrevious = false)
    {
        var pin = new PasswordBox { Header = "PIN · 8–32 chữ số", MaxLength = 32 };
        var confirmation = new PasswordBox { Header = "Nhập lại PIN", MaxLength = 32 };
        var error = new TextBlock { TextWrapping = TextWrapping.Wrap };
        var panel = new StackPanel { Spacing = 8, MinWidth = 300 };
        panel.Children.Add(new TextBlock
        {
            Text = path == null
                ? "Bản sao mới sẽ được mã hóa. Các bản lưu và lịch sử có sẵn vẫn giữ nguyên. Hãy ghi nhớ PIN để mở lại."
                : Path.GetFileName(path),
            TextWrapping = TextWrapping.Wrap,
        });
        panel.Children.Add(pin);
        if (path == null)
            panel.Children.Add(confirmation);
        panel.Children.Add(error);
        var dialog = new ContentDialog
        {
            XamlRoot = View.XamlRoot,
            Title = path == null ? "Đặt PIN" : "Mở tài liệu đã khóa",
            Content = panel,
            PrimaryButtonText = path == null ? "Lưu bản có khóa" : "Mở",
            SecondaryButtonText = tryPrevious ? "Thử checkpoint trước" : "",
            CloseButtonText = "Hủy",
            DefaultButton = ContentDialogButton.Primary,
        };
        FinkProtection? key = null;
        bool closed = false;
        dialog.PrimaryButtonClick += async (_, e) =>
        {
            string text = pin.Password;
            if (!FinkProtection.IsValidPin(text) || (path == null && text != confirmation.Password))
            {
                e.Cancel = true;
                error.Text = "Nhập PIN hợp lệ và kiểm tra phần xác nhận nếu đang đặt PIN.";
                return;
            }
            var deferral = e.GetDeferral();
            dialog.IsPrimaryButtonEnabled = false;
            try
            {
                var derived = await Task.Run(() => path == null ? FinkProtection.Create(text) : FinkProtection.Unlock(path, text));
                if (closed)
                    derived.Dispose();
                else
                    key = derived;
            }
            catch (Exception ex) when (ex is CryptographicException or IOException or UnauthorizedAccessException or InvalidDataException)
            {
                e.Cancel = true;
                error.Text = ex is CryptographicException ? "PIN sai hoặc dữ liệu khóa đã bị hỏng." : ex.Message;
            }
            finally
            {
                dialog.IsPrimaryButtonEnabled = true;
                deferral.Complete();
            }
        };
        _pinDialog = dialog;
        try
        {
            var result = await dialog.ShowAsync();
            if (result == ContentDialogResult.Primary && key != null)
                return key;
            key?.Dispose();
            if (result == ContentDialogResult.Secondary && tryPrevious)
                throw new InvalidDataException("Đã chọn thử checkpoint trước.");
            throw new OperationCanceledException();
        }
        finally
        {
            closed = true;
            pin.Password = confirmation.Password = "";
            _pinDialog = null;
        }
    }

    private async Task SaveLockedCopy(string target, FinkProtection key)
    {
        if (CurrentProtection != null)
            throw new InvalidOperationException("Tài liệu đã được khóa.");
        if (!Path.GetExtension(target).Equals(".fink", StringComparison.OrdinalIgnoreCase))
            throw new IOException("Hãy chọn tên tệp có đuôi .fink.");
        var draft = InPdf ? _pdfDraft : _notebookDraft;
        await draft.WaitForWrite();
        string temporary = target + "." + Guid.NewGuid().ToString("N") + ".locked";
        try
        {
            if (InPdf)
                await PdfProjectFile.SaveAsync(temporary, OpenCurrentPdfSource, SnapshotPdf(), protection: key);
            else
                await FinkFile.SaveSnapshotAsync(temporary, State(), _document.CaptureStrokes(),
                    layers: _document.Layers.Capture(), protection: key);
            File.Move(temporary, target);
        }
        finally
        {
            File.Delete(temporary);
        }
        if (InPdf)
        {
            _pdfProtection = key;
            _pdfLibraryPath = _pdfProjectPath = target;
            _pdfDirty = false;
            SetPdfTitle();
        }
        else
        {
            _notebookProtection = key;
            _path = target;
            _dirty = false;
            SetNotebookTitle();
        }
        draft.Delete();
        RememberCurrentLocation();
    }

    private void SetNotebookTitle() =>
        _window.Title = Path.GetFileName(_path) + (_notebookProtection == null ? "" : " (Có PIN)") + " · FluentInk";

    private Stream OpenCurrentPdfSource() => _pdfProjectAsset?.OpenRead()
        ?? new FileStream(_pdf!.Path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);

    private static void CheckSaveProtection(string path, FinkProtection? key)
    {
        if (File.Exists(path) && FinkProtection.IsProtected(path) != (key != null))
            throw new IOException("Hãy chọn tệp đích có cùng trạng thái khóa hoặc chọn tên tệp mới.");
    }
}
