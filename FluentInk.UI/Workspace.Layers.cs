using FluentInk.InkEngine;
using FluentInk.UI.Services;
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
            var list = new ListBox { MaxHeight = 200, MinWidth = 310 };
            AutomationProperties.SetName(list, Loc.T("Layer.TitleNotebook"));
            var name = new TextBox { Header = Loc.T("Layer.Name"), MaxLength = InkLayers.MaxNameLength };
            var rename = new Button();
            var activate = new Button();
            var visibility = new Button();
            var lockBtn = new Button();
            var upBtn = new Button();
            var downBtn = new Button();
            var mergeBtn = new Button();
            var deleteBtn = new Button();
            var add = new Button();
            Configure(rename, Loc.T("Layer.Rename"));
            Configure(activate, Loc.T("Layer.Activate"));
            Configure(visibility, Loc.T("Layer.Hide"));
            Configure(lockBtn, Loc.T("Layer.Lock"));
            Configure(upBtn, Loc.T("Layer.Up"), "\uE74A");
            Configure(downBtn, Loc.T("Layer.Down"), "\uE74B");
            Configure(mergeBtn, Loc.T("Layer.MergeDown"));
            Configure(deleteBtn, Loc.T("Layer.Delete"), "\uE74D");
            Configure(add, Loc.T("Layer.Add"));

            byte? pendingDelete = null;
            var statusHint = new TextBlock { TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };

            void ApplyLayerMap(byte[] map)
            {
                if (InPdf)
                {
                    foreach (var p in _pdfPages)
                        p.Ink?.RemapLayers(map);
                }
                else
                {
                    foreach (var p in _notebookPages)
                        p.Ink.RemapLayers(map);
                }
                RemapObjectsLayers(map);
                ClearSelection();
                _tiles.InvalidateVisibility();
                _zoomTiles?.InvalidateVisibility();
                LayerSettingsChanged();
                if (InPdf)
                    ApplyPdfFilter();
                Refresh();
            }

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
            lockBtn.Click += (_, _) =>
            {
                byte index = (byte)list.SelectedIndex;
                layers.ToggleLock(index);
                ClearSelection();
                LayerSettingsChanged();
                Reload(index);
            };
            upBtn.Click += (_, _) =>
            {
                byte index = (byte)list.SelectedIndex;
                if (index == 0)
                    return;
                var map = layers.Move(index, (byte)(index - 1));
                ApplyLayerMap(map);
                Reload((byte)(index - 1));
            };
            downBtn.Click += (_, _) =>
            {
                byte index = (byte)list.SelectedIndex;
                if (index + 1 >= layers.Items.Count)
                    return;
                var map = layers.Move(index, (byte)(index + 1));
                ApplyLayerMap(map);
                Reload((byte)(index + 1));
            };
            mergeBtn.Click += (_, _) =>
            {
                byte index = (byte)list.SelectedIndex;
                if (index == 0)
                    return;
                var map = layers.MergeDown(index);
                ApplyLayerMap(map);
                Reload((byte)(index - 1));
            };
            deleteBtn.Click += (_, _) =>
            {
                byte index = (byte)list.SelectedIndex;
                if (layers.Items.Count <= 1)
                    return;
                if (pendingDelete != index)
                {
                    pendingDelete = index;
                    statusHint.Text = Loc.T("Layer.ConfirmDeleteBody");
                    statusHint.Visibility = Visibility.Visible;
                    return;
                }
                pendingDelete = null;
                statusHint.Visibility = Visibility.Collapsed;
                var map = layers.Delete(index);
                ApplyLayerMap(map);
                Reload((byte)Math.Min(index, layers.Items.Count - 1));
            };
            add.Click += (_, _) =>
            {
                pendingDelete = null;
                statusHint.Visibility = Visibility.Collapsed;
                layers.Create($"Lớp {layers.Items.Count + 1}");
                LayerSettingsChanged();
                Reload(layers.Active!.Value);
                name.Focus(FocusState.Programmatic);
                name.SelectAll();
            };

            var row1 = Row();
            row1.Children.Add(visibility);
            row1.Children.Add(lockBtn);
            row1.Children.Add(activate);
            var row2 = Row();
            row2.Children.Add(upBtn);
            row2.Children.Add(downBtn);
            row2.Children.Add(mergeBtn);
            row2.Children.Add(deleteBtn);
            var edit = Row();
            edit.Children.Add(rename);
            edit.Children.Add(add);

            var panel = new StackPanel { Spacing = 8 };
            panel.Children.Add(active);
            panel.Children.Add(list);
            panel.Children.Add(row1);
            panel.Children.Add(row2);
            panel.Children.Add(statusHint);
            panel.Children.Add(name);
            panel.Children.Add(edit);

            void UpdateActions()
            {
                int index = list.SelectedIndex;
                bool selected = index >= 0;
                bool visible = selected && layers.Items[index].Visible;
                bool locked = selected && layers.Items[index].Locked;
                visibility.Content = visible ? Loc.T("Layer.Hide") : Loc.T("Layer.Show");
                lockBtn.Content = locked ? Loc.T("Layer.Unlock") : Loc.T("Layer.Lock");
                AutomationProperties.SetName(visibility, (string)visibility.Content);
                AutomationProperties.SetName(lockBtn, (string)lockBtn.Content);
                visibility.IsEnabled = lockBtn.IsEnabled = name.IsEnabled = selected;
                activate.IsEnabled = visible && !locked && layers.Active != index;
                upBtn.IsEnabled = index > 0;
                downBtn.IsEnabled = selected && index + 1 < layers.Items.Count;
                mergeBtn.IsEnabled = index > 0;
                deleteBtn.IsEnabled = selected && layers.Items.Count > 1;
                string typed = name.Text.Trim();
                rename.IsEnabled = selected && typed.Length > 0 && !typed.Any(char.IsControl)
                    && typed != layers.Items[index].Name;
                add.IsEnabled = layers.Items.Count < InkLayers.Limit;
            }

            void Reload(byte index)
            {
                pendingDelete = null;
                statusHint.Visibility = Visibility.Collapsed;
                active.Text = layers.Active is { } current
                    ? Loc.F("Layer.ActiveFormat", layers.Items[current].Name)
                    : Loc.T("Layer.NoneActive");
                list.ItemsSource = layers.Items.Select((layer, id) =>
                    $"{layer.Name} · {(layer.Visible ? Loc.T("Layer.Visible") : Loc.T("Layer.Hidden"))}"
                    + (layer.Locked ? $" · {Loc.T("Layer.LockedTag")}" : "")
                    + (layers.Active == id ? $" · {Loc.T("Layer.WritingTag")}" : "")).ToArray();
                list.SelectedIndex = index;
                UpdateActions();
            }

            list.SelectionChanged += (_, _) =>
            {
                pendingDelete = null;
                statusHint.Visibility = Visibility.Collapsed;
                if (list.SelectedIndex >= 0)
                    name.Text = layers.Items[list.SelectedIndex].Name;
                UpdateActions();
            };
            name.TextChanged += (_, _) => UpdateActions();
            Reload(layers.Active ?? 0);
            var dialog = FeatureDialog(
                Loc.T(InPdf ? "Layer.TitlePdf" : "Layer.TitleNotebook"),
                Loc.T("Sub.Layers"),
                "\uE81E",
                Windows.UI.Color.FromArgb(255, 79, 70, 229),
                panel,
                close: Loc.T("Common.Done"),
                defaultButton: ContentDialogButton.Close,
                minWidth: 380,
                maxHeight: 480
            );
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
