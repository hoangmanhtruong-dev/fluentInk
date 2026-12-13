using System.Diagnostics;
using System.IO;
using Microsoft.Win32;
using W = System.Windows;
using C = System.Windows.Controls;

namespace FluentInk.UI;

internal sealed partial class Workspace
{
    private string? _pdfLibraryPath;
    private LibraryStore Library => new(Path.Combine(_folder, "Library"));

    private void RestorePdfLocation(string path, LibraryEntry? position, int page)
    {
        _pdfLibraryPath = path;
        if (position is { } saved && saved.Page == page)
        {
            (_zoom, _x, _y) = (saved.Zoom, saved.X, saved.Y);
            Refresh();
        }
        RememberCurrentLocation();
    }

    private void RememberCurrentLocation()
    {
        var library = Library;
        try
        {
            if (_path is { } notebook)
            {
                var view = _notebook?.View ?? State();
                var entry = library.Find(notebook);
                library.Save(new(
                    notebook, "Sổ", 0, view.Zoom, view.X, view.Y,
                    InPdf ? entry?.LastOpened ?? DateTimeOffset.UtcNow : DateTimeOffset.UtcNow,
                    entry?.Pinned ?? false));
            }
            if (InPdf && _pdfLibraryPath is { } pdf)
                library.Save(new(
                    pdf, "PDF", _pdfIndex, _zoom, _x, _y, DateTimeOffset.UtcNow,
                    library.Find(pdf)?.Pinned ?? false));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Trace.TraceWarning("Library: {0}", ex.Message);
        }
    }

    private W.Window LibraryWindow(string title, C.Panel content) => new()
    {
        Owner = _window,
        Title = title + " · FluentInk",
        Width = 620,
        Height = 440,
        MinWidth = 460,
        MinHeight = 300,
        WindowStartupLocation = W.WindowStartupLocation.CenterOwner,
        Content = content,
        ShowInTaskbar = false,
    };

    private static C.Button DialogButton(C.Panel row, string label, Action action)
    {
        var button = new C.Button { Content = label, Padding = new(10, 5, 10, 5), Margin = new(0, 0, 6, 0) };
        button.Click += (_, _) => action();
        row.Children.Add(button);
        return button;
    }

    private async void ShowLibrary()
    {
        if (!CanEdit)
            return;
        RememberCurrentLocation();
        var library = Library;
        var layout = new C.DockPanel { Margin = new(16) };
        var dialog = LibraryWindow("Thư viện", layout);
        var search = new C.TextBox { Margin = new(0, 4, 0, 10) };
        var label = new C.Label { Content = "Tìm theo tên sổ hoặc PDF", Target = search };
        var row = new C.StackPanel { Orientation = C.Orientation.Horizontal, Margin = new(0, 10, 0, 0) };
        C.DockPanel.SetDock(label, C.Dock.Top);
        C.DockPanel.SetDock(search, C.Dock.Top);
        C.DockPanel.SetDock(row, C.Dock.Bottom);
        layout.Children.Add(label);
        layout.Children.Add(search);
        layout.Children.Add(row);
        var list = new C.ListBox { DisplayMemberPath = nameof(LibraryEntry.Display) };
        layout.Children.Add(list);
        string? chosen = null;
        bool browse = false, recovery = false;
        void Fill(string? selected = null)
        {
            var entries = library.List().Where(entry => Path.GetFileName(entry.Path)
                .Contains(search.Text.Trim(), StringComparison.CurrentCultureIgnoreCase)).ToArray();
            list.ItemsSource = entries;
            list.SelectedItem = entries.FirstOrDefault(entry => entry.Path == selected)
                ?? entries.FirstOrDefault();
        }
        void Open()
        {
            if (list.SelectedItem is not LibraryEntry entry)
                return;
            if (!File.Exists(entry.Path))
            {
                W.MessageBox.Show(dialog, "Không tìm thấy tệp. Chọn Duyệt để mở tệp tại vị trí mới.", "FluentInk");
                return;
            }
            chosen = entry.Path;
            dialog.Close();
        }
        DialogButton(row, "Mở", Open);
        DialogButton(row, "Duyệt…", () => { browse = true; dialog.Close(); });
        DialogButton(row, "Ghim / Bỏ ghim", () =>
        {
            if (list.SelectedItem is not LibraryEntry entry)
                return;
            try
            {
                library.Save(entry with { Pinned = !entry.Pinned });
                Fill(entry.Path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                W.MessageBox.Show(dialog, ex.Message, "FluentInk");
            }
        });
        DialogButton(row, "Phiên bản…", () =>
        {
            if (list.SelectedItem is LibraryEntry entry)
                ShowVersionHistory(entry.Path, dialog);
        });
        var drafts = DialogButton(row, "Khôi phục nháp…", () => { recovery = true; dialog.Close(); });
        drafts.IsEnabled = !InPdf && !_dirty && _notebookDraft.Path == null && _pdfDraft.Path == null;
        search.TextChanged += (_, _) => Fill();
        list.MouseDoubleClick += (_, args) =>
        {
            if (args.OriginalSource is W.DependencyObject element
                && C.ItemsControl.ContainerFromElement(list, element) is C.ListBoxItem)
                Open();
        };
        Fill();
        search.Focus();
        dialog.ShowDialog();
        if (chosen != null)
            await OpenLibraryDocument(chosen);
        else if (browse)
            OpenFile();
        else if (recovery)
            await Run(RecoverWorkspaceDrafts);
    }

    private void ShowCurrentHistory()
    {
        if (CanEdit && (InPdf ? _pdfProjectPath : _path) is { } path)
            ShowVersionHistory(path, _window);
    }

    private async void ShowVersionHistory(string path, W.Window owner)
    {
        string[] versions;
        try
        {
            versions = LibraryStore.Versions(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            W.MessageBox.Show(owner, ex.Message, "FluentInk");
            return;
        }
        if (versions.Length == 0)
        {
            W.MessageBox.Show(owner, "Chưa có phiên bản trước của tài liệu này.", "FluentInk");
            return;
        }
        var layout = new C.DockPanel { Margin = new(16) };
        var dialog = LibraryWindow("Lịch sử phiên bản", layout);
        dialog.Owner = owner;
        var row = new C.StackPanel { Orientation = C.Orientation.Horizontal, Margin = new(0, 10, 0, 0) };
        C.DockPanel.SetDock(row, C.Dock.Bottom);
        layout.Children.Add(row);
        var list = new C.ListBox();
        foreach (var version in versions)
        {
            var time = LibraryStore.VersionTime(version)!.Value;
            list.Items.Add(new C.ListBoxItem { Content = time.ToString("G"), Tag = version });
        }
        layout.Children.Add(list);
        list.SelectedIndex = 0;
        DialogButton(row, "Khôi phục thành bản sao…", async () =>
        {
            if (list.SelectedItem is not C.ListBoxItem { Tag: string version })
                return;
            var picker = new SaveFileDialog
            {
                Filter = Filter, DefaultExt = ".fink", AddExtension = true,
                FileName = Path.GetFileNameWithoutExtension(path) + "-restored.fink",
            };
            if (picker.ShowDialog(dialog) != true)
                return;
            layout.IsEnabled = false;
            try
            {
                await Task.Run(() => LibraryStore.RestoreCopy(version, picker.FileName));
                dialog.Close();
                if (owner == _window)
                    await OpenLibraryDocument(picker.FileName);
                else
                    W.MessageBox.Show(owner, "Đã lưu bản sao. Chọn Duyệt để mở.", "FluentInk");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                W.MessageBox.Show(dialog, ex.Message, "FluentInk");
            }
            finally
            {
                layout.IsEnabled = true;
            }
        });
        dialog.ShowDialog();
    }
}
