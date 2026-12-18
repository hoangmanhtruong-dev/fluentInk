using System.IO;
using System.Security.Cryptography;
using FluentInk.InkEngine;
using FluentInk.UI.Services;
using Microsoft.Win32;
using Windows.UI;
using Windows.UI.Text;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;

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
            try
            {
                await ManageExistingProtection();
            }
            catch (Exception ex)
            {
                await ShowError(ex);
            }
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
                Title = Loc.T("Protection.SaveLocked"),
            };
            if (picker.ShowDialog(_window) != true)
                return;
            if (File.Exists(picker.FileName))
                throw new IOException("Hãy chọn tên tệp mới để lưu bản có khóa.");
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

    private async Task ManageExistingProtection()
    {
        await Run(async () =>
        {
            var dialog = Notice(
                Loc.T("Protection.TitleManage"),
                Loc.T("Protection.ManageBody"),
                NoticeTone.Info,
                Loc.T("Common.Close"),
                Loc.T("Protection.ChangeSecret"),
                Loc.T("Protection.ExportUnlocked"),
                subtitle: Loc.T("Sub.Protection")
            );
            var choice = await ShowNotice(dialog);
            if (choice == ContentDialogResult.Primary)
            {
                var nextKey = await RequestPin(null);
                try
                {
                    if (InPdf)
                    {
                        var target = _pdfProjectPath ?? throw new InvalidOperationException("Lưu dự án PDF trước khi đổi khóa.");
                        await _pdfDraft.WaitForWrite();
                        await LibraryStore.SaveVersioned(target, previous =>
                            PdfProjectFile.SaveAsync(target, OpenCurrentPdfSource, SnapshotPdf(), previous, nextKey));
                        _pdfProtection?.Dispose();
                        _pdfProtection = nextKey;
                        _pdfDirty = false;
                        _pdfDraft.Delete();
                        SetPdfTitle();
                    }
                    else
                    {
                        var target = _path ?? throw new InvalidOperationException("Lưu sổ trước khi đổi khóa.");
                        await _notebookDraft.WaitForWrite();
                        await SaveNotebookToPath(target, nextKey);
                        _notebookProtection?.Dispose();
                        _notebookProtection = nextKey;
                        _dirty = false;
                        _notebookDraft.Delete();
                        SyncActiveSlotMetadata();
                    }
                }
                finally
                {
                    if (CurrentProtection != nextKey)
                        nextKey.Dispose();
                }
            }
            else if (choice == ContentDialogResult.Secondary)
            {
                var path = InPdf ? _pdfProjectPath ?? _pdfName : _path;
                var picker = new SaveFileDialog
                {
                    Filter = Filter,
                    DefaultExt = ".fink",
                    AddExtension = true,
                    FileName = Path.GetFileNameWithoutExtension(path ?? "FluentInk") + "-unlocked.fink",
                    Title = Loc.T("Protection.ExportUnlocked"),
                };
                if (picker.ShowDialog(_window) != true)
                    return;
                if (File.Exists(picker.FileName))
                    throw new IOException("Hãy chọn tên tệp mới để lưu bản không khóa.");
                if (InPdf)
                    await PdfProjectFile.SaveAsync(picker.FileName, OpenCurrentPdfSource, SnapshotPdf(), protection: null);
                else
                    await SaveNotebookSnapshotOnly(picker.FileName, null);
            }
        });
    }

    private async Task<FinkProtection?> ReadProtection(string path, bool recovering = false) =>
        FinkProtection.IsProtected(path)
            ? await RequestPin(path, recovering && File.Exists(path + ".previous"))
            : null;

    private async Task<FinkProtection> RequestPin(string? path, bool tryPrevious = false)
    {
        bool setting = path == null;
        var pin = new PasswordBox
        {
            Header = Loc.T("Protection.SecretHeader"),
            MaxLength = 64,
            PasswordRevealMode = PasswordRevealMode.Hidden,
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        var confirmation = new PasswordBox
        {
            Header = Loc.T("Protection.ConfirmHeader"),
            MaxLength = 64,
            PasswordRevealMode = PasswordRevealMode.Hidden,
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };

        bool revealed = false;
        var revealIcon = new FontIcon
        {
            Glyph = "\uE7B3",
            FontFamily = new FontFamily("Segoe MDL2 Assets"),
            FontSize = 14,
        };
        var revealLabel = new TextBlock
        {
            Text = Loc.T("Protection.ShowSecret"),
            FontSize = 12,
            VerticalAlignment = VerticalAlignment.Center,
        };
        var revealBtn = new Button
        {
            Content = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 6,
                Children = { revealIcon, revealLabel },
            },
            Background = Brush(Colors.Transparent),
            BorderThickness = new Thickness(0),
            Padding = new Thickness(6, 4, 6, 4),
            HorizontalAlignment = HorizontalAlignment.Right,
        };
        revealBtn.Click += (_, _) =>
        {
            revealed = !revealed;
            var mode = revealed ? PasswordRevealMode.Visible : PasswordRevealMode.Hidden;
            pin.PasswordRevealMode = mode;
            confirmation.PasswordRevealMode = mode;
            revealIcon.Glyph = revealed ? "\uED1A" : "\uE7B3";
            revealLabel.Text = Loc.T(revealed ? "Protection.HideSecret" : "Protection.ShowSecret");
        };

        var error = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            Foreground = Brush(Color.FromArgb(255, 204, 74, 65)),
            FontSize = 12,
        };
        var panel = new StackPanel { Spacing = 8, MinWidth = 340 };
        panel.Children.Add(new TextBlock
        {
            Text = setting ? Loc.T("Protection.SetHint") : Path.GetFileName(path!),
            TextWrapping = TextWrapping.Wrap,
            Foreground = _theme.TextSecondary,
            FontSize = 12.5,
        });
        panel.Children.Add(pin);

        if (setting)
        {
            // 3-segment Password Strength Meter
            var meterGrid = new Grid { ColumnSpacing = 4 };
            meterGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            meterGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            meterGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var bars = new Border[3];
            for (int i = 0; i < 3; i++)
            {
                bars[i] = new Border
                {
                    Height = 5,
                    CornerRadius = new CornerRadius(3),
                    Background = Brush(Color.FromArgb(45, 128, 140, 148)),
                };
                Grid.SetColumn(bars[i], i);
                meterGrid.Children.Add(bars[i]);
            }

            var strengthText = new TextBlock
            {
                FontSize = 11.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = _theme.TextSecondary,
                Visibility = Visibility.Collapsed,
            };
            var matchText = new TextBlock
            {
                FontSize = 11.5,
                FontWeight = FontWeights.SemiBold,
                Visibility = Visibility.Collapsed,
            };

            void UpdateMeters()
            {
                var strength = PasswordStrengthEvaluator.Evaluate(pin.Password);
                var neutral = Color.FromArgb(45, 128, 140, 148);
                var (filled, color, key) = strength switch
                {
                    PasswordStrength.Weak => (1, Color.FromArgb(255, 204, 74, 65), "Protection.StrengthWeak"),
                    PasswordStrength.Medium => (2, Color.FromArgb(255, 202, 114, 24), "Protection.StrengthMedium"),
                    PasswordStrength.Strong => (3, Color.FromArgb(255, 28, 152, 92), "Protection.StrengthStrong"),
                    _ => (0, neutral, ""),
                };
                for (int i = 0; i < 3; i++)
                    bars[i].Background = Brush(i < filled ? color : neutral);

                if (filled == 0)
                {
                    strengthText.Visibility = Visibility.Collapsed;
                }
                else
                {
                    strengthText.Text = Loc.F("Protection.StrengthLabel", Loc.T(key));
                    strengthText.Foreground = Brush(color);
                    strengthText.Visibility = Visibility.Visible;
                }

                if (string.IsNullOrEmpty(confirmation.Password))
                {
                    matchText.Visibility = Visibility.Collapsed;
                }
                else if (pin.Password == confirmation.Password)
                {
                    matchText.Text = Loc.T("Protection.MatchOk");
                    matchText.Foreground = Brush(Color.FromArgb(255, 28, 152, 92));
                    matchText.Visibility = Visibility.Visible;
                }
                else
                {
                    matchText.Text = Loc.T("Protection.MatchMismatch");
                    matchText.Foreground = Brush(Color.FromArgb(255, 204, 74, 65));
                    matchText.Visibility = Visibility.Visible;
                }
            }

            pin.PasswordChanged += (_, _) => UpdateMeters();
            confirmation.PasswordChanged += (_, _) => UpdateMeters();

            panel.Children.Add(meterGrid);
            panel.Children.Add(strengthText);
            panel.Children.Add(confirmation);
            panel.Children.Add(matchText);
        }

        panel.Children.Add(revealBtn);
        panel.Children.Add(error);

        var dialog = FeatureDialog(
            setting ? Loc.T("Protection.TitleSet") : Loc.T("Protection.TitleUnlock"),
            Loc.T("Sub.Protection"),
            "\uE72E",
            Color.FromArgb(255, 202, 114, 24),
            panel,
            primary: setting ? Loc.T("Protection.SaveLocked") : Loc.T("Protection.Unlock"),
            secondary: tryPrevious ? "Thử checkpoint trước" : "",
            close: Loc.T("Common.Cancel"),
            defaultButton: ContentDialogButton.Primary,
            minWidth: 380
        );
        FinkProtection? key = null;
        bool closed = false;
        dialog.PrimaryButtonClick += async (_, e) =>
        {
            string text = pin.Password;
            if (!FinkProtection.IsValidSecret(text) || (path == null && text != confirmation.Password))
            {
                e.Cancel = true;
                error.Text = Loc.T("Protection.InvalidSecret");
                return;
            }
            var deferral = e.GetDeferral();
            dialog.IsPrimaryButtonEnabled = false;
            try
            {
                var derived = await Task.Run(() => path == null
                    ? FinkProtection.CreateWithSecret(text)
                    : FinkProtection.Unlock(path, text));
                if (closed)
                    derived.Dispose();
                else
                    key = derived;
            }
            catch (Exception ex) when (ex is CryptographicException or IOException or UnauthorizedAccessException or InvalidDataException)
            {
                e.Cancel = true;
                error.Text = ex is CryptographicException ? "PIN/Mật khẩu sai hoặc dữ liệu khóa đã bị hỏng." : ex.Message;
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
                await SaveNotebookSnapshotOnly(temporary, key);
            File.Move(temporary, target);
        }
        finally
        {
            if (File.Exists(temporary))
                File.Delete(temporary);
        }
        if (InPdf)
        {
            _pdfProtection = key;
            _pdfLibraryPath = _pdfProjectPath = target;
            _pdfDirty = false;
            SetPdfTitle();
            UpdateSessionBar();
        }
        else
        {
            _notebookProtection = key;
            _path = target;
            _dirty = false;
            SyncActiveSlotMetadata();
        }
        draft.Delete();
        RememberCurrentLocation();
    }

    private void SetNotebookTitle() => UpdateWindowTitleWithDirty();

    private Stream OpenCurrentPdfSource() => _pdfProjectAsset?.OpenRead()
        ?? new FileStream(_pdf!.Path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);

    private static void CheckSaveProtection(string path, FinkProtection? key)
    {
        if (File.Exists(path) && FinkProtection.IsProtected(path) != (key != null))
            throw new IOException("Hãy chọn tệp đích có cùng trạng thái khóa hoặc chọn tên tệp mới.");
    }
}
