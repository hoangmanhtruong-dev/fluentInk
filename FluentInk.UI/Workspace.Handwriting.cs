using System.IO;
using System.Runtime.InteropServices;
using FluentInk.InkEngine;
using Microsoft.Win32;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using W = System.Windows;

namespace FluentInk.UI;

internal sealed partial class Workspace
{
    private async void RecognizeSelection(HandwritingLanguage language)
    {
        if (!CanEdit || _selected.Count == 0)
            return;
        var strokes = InkDocument.InPaintOrder(_selected).Select(item => item.Value).ToArray();
        await Run(async () =>
        {
            using var cancellation = new CancellationTokenSource();
            var preview = new TextBox
            {
                Header = "Văn bản",
                AcceptsReturn = true,
                MinHeight = 100,
                MaxHeight = 300,
                TextWrapping = TextWrapping.Wrap,
                IsEnabled = false,
            };
            ScrollViewer.SetVerticalScrollBarVisibility(preview, ScrollBarVisibility.Auto);
            var status = new TextBlock
            {
                Text = "Đang nhận dạng trên máy…",
                TextWrapping = TextWrapping.Wrap,
            };
            var panel = new StackPanel { Spacing = 8 };
            panel.Children.Add(status);
            panel.Children.Add(preview);
            var dialog = new ContentDialog
            {
                XamlRoot = View.XamlRoot,
                Title =
                    language == HandwritingLanguage.Vietnamese
                        ? "Nhận dạng · Tiếng Việt"
                        : "Nhận dạng · English",
                Content = panel,
                CloseButtonText = "Đóng",
                PrimaryButtonText = "Sao chép",
                SecondaryButtonText = "Xuất Markdown…",
                DefaultButton = ContentDialogButton.Close,
                IsPrimaryButtonEnabled = false,
                IsSecondaryButtonEnabled = false,
            };
            void UpdateActions() =>
                dialog.IsSecondaryButtonEnabled = dialog.IsPrimaryButtonEnabled =
                    preview.IsEnabled && !string.IsNullOrWhiteSpace(preview.Text);
            Task? recognition = null;
            async Task UpdatePreview()
            {
                try
                {
                    var text = await HandwritingRecognizer.RecognizeAsync(
                        strokes,
                        language,
                        cancellation.Token
                    );
                    if (cancellation.IsCancellationRequested)
                        return;
                    preview.Text = text;
                    preview.IsEnabled = text.Length > 0;
                    UpdateActions();
                    status.Text =
                        text.Length == 0 ? "Không tìm thấy chữ trong vùng đã khoanh." : "";
                    status.Visibility =
                        text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
                }
                catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
                catch (Exception ex)
                {
                    if (!cancellation.IsCancellationRequested)
                        status.Text = ex.Message;
                }
            }

            dialog.Opened += (_, _) => recognition = UpdatePreview();
            preview.TextChanged += (_, _) => UpdateActions();
            dialog.PrimaryButtonClick += (_, e) =>
            {
                try
                {
                    W.Clipboard.SetText(preview.Text, W.TextDataFormat.UnicodeText);
                }
                catch (ExternalException)
                {
                    e.Cancel = true;
                    status.Visibility = Visibility.Visible;
                    status.Text =
                        "Clipboard đang được ứng dụng khác sử dụng. Hãy thử sao chép lại.";
                }
            };
            try
            {
                if (await dialog.ShowAsync() == ContentDialogResult.Secondary)
                {
                    var picker = new SaveFileDialog
                    {
                        Filter = "Markdown (*.md)|*.md",
                        DefaultExt = ".md",
                        AddExtension = true,
                        FileName = "FluentInk-ghi-chu.md",
                    };
                    if (picker.ShowDialog(_window) == true)
                        await SaveRecognizedMarkdown(picker.FileName, preview.Text);
                }
            }
            finally
            {
                cancellation.Cancel();
                if (recognition != null)
                    await recognition;
            }
        });
    }

    private static async Task SaveRecognizedMarkdown(string path, string text)
    {
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await File.WriteAllTextAsync(temporary, text);
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }
}
