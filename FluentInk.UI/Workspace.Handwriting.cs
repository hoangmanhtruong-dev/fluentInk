using System.IO;
using System.Runtime.InteropServices;
using FluentInk.InkEngine;
using FluentInk.UI.Services;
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
            if (language == HandwritingLanguage.Vietnamese && !VietnameseModelManager.IsInstalled())
            {
                if (!await EnsureVietnameseModelAvailableAsync())
                    return;
            }
            using var cancellation = new CancellationTokenSource();
            var preview = new TextBox
            {
                Header = Loc.T("Ocr.TextHeader"),
                AcceptsReturn = true,
                MinHeight = 100,
                MaxHeight = 300,
                TextWrapping = TextWrapping.Wrap,
                IsEnabled = false,
            };
            ScrollViewer.SetVerticalScrollBarVisibility(preview, ScrollBarVisibility.Auto);
            var status = new TextBlock
            {
                Text = Loc.T("Ocr.Working"),
                TextWrapping = TextWrapping.Wrap,
            };
            bool replaceWithTextRequested = false;
            ContentDialog? dialogRef = null;
            var replaceBtn = IconTextButton(Loc.T("Ocr.ReplaceInk"), "\uE8D2", () =>
            {
                if (string.IsNullOrWhiteSpace(preview.Text))
                    return;
                replaceWithTextRequested = true;
                dialogRef?.Hide();
            }, accent: true);
            replaceBtn.IsEnabled = false;
            replaceBtn.HorizontalAlignment = HorizontalAlignment.Left;

            var panel = new StackPanel { Spacing = 8 };
            panel.Children.Add(status);
            panel.Children.Add(preview);
            panel.Children.Add(replaceBtn);
            var dialog = FeatureDialog(
                language == HandwritingLanguage.Vietnamese
                    ? Loc.T("Ocr.TitleVi")
                    : Loc.T("Ocr.TitleEn"),
                Loc.T("Sub.Handwriting"),
                "\uE8D2",
                Windows.UI.Color.FromArgb(255, 110, 80, 182),
                panel,
                primary: Loc.T("Ocr.CopyBtn"),
                secondary: Loc.T("Ocr.ExportMdBtn"),
                close: Loc.T("Common.Close"),
                defaultButton: ContentDialogButton.Close,
                minWidth: 380
            );
            dialogRef = dialog;
            dialog.IsPrimaryButtonEnabled = false;
            dialog.IsSecondaryButtonEnabled = false;
            void UpdateActions()
            {
                bool ready = preview.IsEnabled && !string.IsNullOrWhiteSpace(preview.Text);
                dialog.IsSecondaryButtonEnabled = dialog.IsPrimaryButtonEnabled = ready;
                replaceBtn.IsEnabled = ready;
            }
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
                        text.Length == 0 ? Loc.T("Ocr.NotFound") : "";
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
                    ShowToast(Loc.T("Toast.Copied"), NoticeTone.Success);
                }
                catch (ExternalException)
                {
                    e.Cancel = true;
                    status.Visibility = Visibility.Visible;
                    status.Text = Loc.T("Ocr.ClipboardBusy");
                }
            };
            try
            {
                var result = await dialog.ShowAsync();
                if (replaceWithTextRequested && !string.IsNullOrWhiteSpace(preview.Text))
                {
                    ReplaceSelectionWithText(preview.Text.Trim());
                }
                else if (result == ContentDialogResult.Secondary)
                {
                    var picker = new SaveFileDialog
                    {
                        Filter = "Markdown (*.md)|*.md",
                        DefaultExt = ".md",
                        AddExtension = true,
                        FileName = "FluentInk-ghi-chu.md",
                    };
                    if (picker.ShowDialog(_window) == true)
                    {
                        await SaveRecognizedMarkdown(picker.FileName, preview.Text);
                        ShowToast(Loc.T("Toast.Exported"), NoticeTone.Success, Loc.T("Common.OpenFolder"), () => ErrorDiagnostics.RevealFile(picker.FileName), 4200);
                    }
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
