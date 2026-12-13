using FluentInk.InkEngine;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Automation;
using Windows.UI.Xaml.Controls;

namespace FluentInk.UI;

internal sealed partial class Workspace
{
    private ContentDialog? _layerDialog;

    private async void ShowInkLayers()
    {
        if (!CanEdit)
            return;
        await Run(async () =>
        {
            var layers = _document.Layers;
            var active = new TextBlock { TextWrapping = TextWrapping.Wrap };
            var list = new ListBox { MaxHeight = 220, MinWidth = 270 };
            AutomationProperties.SetName(list, "Danh sách lớp mực");
            var name = new TextBox { Header = "Tên lớp", MaxLength = InkLayers.MaxNameLength };
            var rename = new Button();
            var activate = new Button();
            var visibility = new Button();
            var add = new Button();
            Configure(rename, "Đổi tên");
            Configure(activate, "Vẽ trên lớp này");
            Configure(visibility, "Ẩn lớp");
            Configure(add, "Thêm lớp");
            rename.Click += (_, _) =>
            {
                byte index = (byte)list.SelectedIndex;
                if (layers.Rename(index, name.Text))
                {
                    LayerSettingsChanged();
                    Reload(index);
                }
            };
            activate.Click += (_, _) =>
            {
                byte index = (byte)list.SelectedIndex;
                if (layers.Activate(index))
                {
                    LayerSettingsChanged();
                    Reload(index);
                }
            };
            visibility.Click += (_, _) =>
            {
                byte index = (byte)list.SelectedIndex;
                ToggleLayerVisibility(index);
                Reload(index);
            };
            add.Click += (_, _) =>
            {
                layers.Create($"Lớp {layers.Items.Count + 1}");
                LayerSettingsChanged();
                Reload(layers.Active!.Value);
                name.Focus(FocusState.Programmatic);
                name.SelectAll();
            };
            var row = Row();
            row.Children.Add(visibility);
            row.Children.Add(activate);
            var edit = Row();
            edit.Children.Add(rename);
            edit.Children.Add(add);
            var panel = new StackPanel { Spacing = 8 };
            panel.Children.Add(active);
            panel.Children.Add(list);
            panel.Children.Add(row);
            panel.Children.Add(name);
            panel.Children.Add(edit);

            void UpdateActions()
            {
                int index = list.SelectedIndex;
                bool selected = index >= 0;
                bool visible = selected && layers.Items[index].Visible;
                visibility.Content = visible ? "Ẩn lớp" : "Hiện lớp";
                AutomationProperties.SetName(visibility, (string)visibility.Content);
                visibility.IsEnabled = name.IsEnabled = selected;
                activate.IsEnabled = visible && layers.Active != index;
                string typed = name.Text.Trim();
                rename.IsEnabled = selected && typed.Length > 0 && !typed.Any(char.IsControl)
                    && typed != layers.Items[index].Name;
                add.IsEnabled = layers.Items.Count < InkLayers.Limit;
            }

            void Reload(byte index)
            {
                active.Text = layers.Active is { } current
                    ? $"Đang viết trên lớp {layers.Items[current].Name}"
                    : "Bật một lớp để tiếp tục viết.";
                list.ItemsSource = layers.Items.Select((layer, id) =>
                    $"{layer.Name} · {(layer.Visible ? "Đang hiện" : "Đang ẩn")}"
                    + (layers.Active == id ? " · Đang viết" : "")).ToArray();
                list.SelectedIndex = index;
                UpdateActions();
            }

            list.SelectionChanged += (_, _) =>
            {
                if (list.SelectedIndex >= 0)
                    name.Text = layers.Items[list.SelectedIndex].Name;
                UpdateActions();
            };
            name.TextChanged += (_, _) => UpdateActions();
            Reload(layers.Active ?? 0);
            var dialog = new ContentDialog
            {
                XamlRoot = View.XamlRoot,
                Title = InPdf ? "Lớp mực của dự án PDF" : "Lớp mực của sổ",
                Content = panel,
                CloseButtonText = "Xong",
                DefaultButton = ContentDialogButton.Close,
            };
            _layerDialog = dialog;
            try
            {
                await dialog.ShowAsync();
            }
            finally
            {
                _layerDialog = null;
            }
        });
    }

    private void ToggleLayerVisibility(byte index)
    {
        _document.Layers.Toggle(index);
        ClearSelection();
        _tiles.InvalidateVisibility();
        _zoomTiles?.InvalidateVisibility();
        LayerSettingsChanged();
        if (InPdf)
            ApplyPdfFilter();
        Refresh();
    }

    private void LayerSettingsChanged()
    {
        if (InPdf)
            MarkPdfChanged();
        else
            MarkNotebookChanged();
        UpdateWritingInput();
    }
}
