using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using FluentInk.InkEngine;
using Windows.Devices.Input;
using Windows.Foundation;
using Windows.UI.Input;
using Windows.UI.Xaml.Controls;

namespace FluentInk.UI;

internal sealed partial class Workspace
{
    private bool _penEraseActive,
        _discardNativePenStroke;
    private uint? _penErasePointer;
    private Point _penEraseLast;
    private sealed record PenSettings(bool ButtonsEnabled, int Smoothing, int Sensitivity,
        bool ScratchToErase = false, bool CircleToSelect = false, Dictionary<Guid, int>? PenPressure = null);
    private PenSettings _penSettings = new(true, 0, InkStrokeProfile.NeutralPressure);
    private Guid? _lastPenId;
    private string PenSettingsPath => Path.Combine(_folder, "pen-settings.json");

    private void LoadPenSettings()
    {
        var fallback = new PenSettings(!File.Exists(Path.Combine(_folder, "pen-buttons.disabled")),
            0, InkStrokeProfile.NeutralPressure);
        try
        {
            _penSettings = File.Exists(PenSettingsPath)
                && JsonSerializer.Deserialize<PenSettings>(File.ReadAllText(PenSettingsPath)) is
                    { Smoothing: >= 0 and <= 100, Sensitivity: >= 0 and <= 100 } saved
                ? saved : fallback;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            _penSettings = fallback;
        }
        if (_penSettings.PenPressure is { } profiles)
            _penSettings = _penSettings with { PenPressure = profiles
                .Where(pair => pair.Key != Guid.Empty && pair.Value is >= 0 and <= 100)
                .ToDictionary() };
    }

    private async void ShowPenSettings()
    {
        if (!CanEdit)
            return;
        await Run(async () =>
        {
            var settings = new ToggleSwitch
            {
                Header = "Nút bên và đầu tẩy của bút",
                IsOn = _penSettings.ButtonsEnabled,
                OnContent = "Bật tẩy tạm",
                OffContent = "Tắt tẩy tạm",
            };
            var smoothing = new Slider
            {
                Header = "Làm mượt nét", Minimum = 0, Maximum = 100, StepFrequency = 5,
                Value = _penSettings.Smoothing,
            };
            var pressure = new Slider
            {
                Header = "Độ nhạy lực nhấn · 50 là mặc định", Minimum = 0, Maximum = 100, StepFrequency = 5,
                Value = _penSettings.Sensitivity,
            };
            var profiles = new Dictionary<Guid, int>(_penSettings.PenPressure ?? []);
            var pens = profiles.Keys.ToList();
            if (_lastPenId is { } last && !profiles.ContainsKey(last))
                pens.Add(last);
            int defaultPressure = _penSettings.Sensitivity;
            var scope = new ComboBox { Header = "Áp dụng lực nhấn cho" };
            scope.ItemsSource = new[] { "Mặc định cho mọi bút" }.Concat(pens.Select((id, i) =>
                $"Bút {i + 1}" + (id == _lastPenId ? " · Vừa dùng" : ""))).ToArray();
            bool updating = false;
            Guid? SelectedPen() => scope.SelectedIndex > 0 ? pens[scope.SelectedIndex - 1] : null;
            void UpdatePressure()
            {
                updating = true;
                pressure.Value = SelectedPen() is { } id && profiles.TryGetValue(id, out int value)
                    ? value : defaultPressure;
                updating = false;
            }
            scope.SelectionChanged += (_, _) => UpdatePressure();
            scope.SelectedIndex = _lastPenId is { } current ? pens.IndexOf(current) + 1 : 0;
            pressure.ValueChanged += (_, _) =>
            {
                if (updating)
                    return;
                if (SelectedPen() is { } id)
                    profiles[id] = (int)pressure.Value;
                else
                    defaultPressure = (int)pressure.Value;
            };
            var scratch = new ToggleSwitch { Header = "Gạch qua lại để xóa", IsOn = _penSettings.ScratchToErase };
            var circle = new ToggleSwitch { Header = "Khoanh kín để chọn", IsOn = _penSettings.CircleToSelect };
            var hint = new TextBlock
            {
                Text = "Viết một nét bằng bút để hiện cấu hình riêng. Bút không có ID dùng mức mặc định.",
                TextWrapping = Windows.UI.Xaml.TextWrapping.Wrap,
            };
            var panel = new StackPanel { Spacing = 10, MinWidth = 300 };
            panel.Children.Add(settings);
            panel.Children.Add(smoothing);
            panel.Children.Add(scope);
            panel.Children.Add(pressure);
            panel.Children.Add(hint);
            panel.Children.Add(scratch);
            panel.Children.Add(circle);
            var dialog = new ContentDialog
            {
                XamlRoot = View.XamlRoot,
                Title = "Cài đặt bút",
                Content = new ScrollViewer { Content = panel, MaxHeight = 430 },
                SecondaryButtonText = "Mặc định",
                PrimaryButtonText = "Lưu",
                CloseButtonText = "Hủy",
                DefaultButton = ContentDialogButton.Primary,
            };
            dialog.SecondaryButtonClick += (_, e) =>
            {
                if (SelectedPen() is { } id)
                    profiles.Remove(id);
                else
                {
                    settings.IsOn = true;
                    smoothing.Value = 0;
                    defaultPressure = InkStrokeProfile.NeutralPressure;
                    scratch.IsOn = circle.IsOn = false;
                }
                UpdatePressure();
                e.Cancel = true;
            };
            if (await dialog.ShowAsync() != ContentDialogResult.Primary)
                return;
            SavePenSettings(settings.IsOn, (int)smoothing.Value, defaultPressure,
                scratch.IsOn, circle.IsOn, profiles);
        });
    }

    private void SavePenSettings(bool enabled, int smoothing, int sensitivity,
        bool scratch, bool circle, Dictionary<Guid, int> profiles)
    {
        var settings = new PenSettings(enabled, smoothing, sensitivity, scratch, circle, profiles);
        Directory.CreateDirectory(_folder);
        string temporary = PenSettingsPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew))
            {
                JsonSerializer.Serialize(stream, settings);
                stream.Flush(true);
            }
            File.Move(temporary, PenSettingsPath, overwrite: true);
            _penSettings = settings;
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    private int PressureForPen(Guid? id) =>
        id is { } key && _penSettings.PenPressure?.TryGetValue(key, out int value) == true
            ? value : _penSettings.Sensitivity;

    private Guid? ObservePen(PointerPoint point)
    {
        if (point.PointerDevice.PointerDeviceType != PointerDeviceType.Pen)
            return null;
        try
        {
            var id = PenDevice.GetFromPointerId(point.PointerId)?.PenId;
            return _lastPenId = id is { } pen && pen != Guid.Empty ? pen : null;
        }
        catch (COMException)
        {
            return _lastPenId = null;
        }
    }

    private bool WantsPenErase(PointerPoint point) =>
        WantsPenErase(
            point.PointerDevice.PointerDeviceType == PointerDeviceType.Pen,
            point.Properties.IsBarrelButtonPressed,
            point.Properties.IsInverted,
            point.Properties.IsEraser
        );

    private bool WantsPenErase(bool isPen, bool barrel, bool inverted, bool eraser) =>
        _penSettings.ButtonsEnabled && isPen && (barrel || inverted || eraser);

    private Point InkLocalToScreen(Point point) => new(point.X * _zoom, point.Y * _zoom);

    private bool TryBeginPenErase(PointerPoint point, Point screen)
    {
        if (_penErasePointer == point.PointerId)
            return true;
        return WantsPenErase(point) && BeginPenErase(point.PointerId, screen);
    }

    private bool BeginPenErase(uint pointer, Point screen)
    {
        if (!CanEdit || _navigation.Count != 0 || _inkPanPointer != null)
            return false;
        ClearSelection();
        _penErasePointer = pointer;
        _penEraseActive = true;
        _penEraseLast = World(screen);
        EraseWithPen(screen);
        return true;
    }

    private bool MovePenErase(PointerPoint point, Point screen)
    {
        if (_penErasePointer != point.PointerId)
            return false;
        if (_penEraseActive && !WantsPenErase(point))
        {
            _document.FinishErase();
            _penEraseActive = false;
            ScheduleFrame();
        }
        else if (_penEraseActive)
            EraseWithPen(screen);
        return true;
    }

    private void EraseWithPen(Point screen)
    {
        var world = World(screen);
        _document.Erase(_penEraseLast, world, 5 / _zoom, segments: _tool == Tool.SegmentEraser);
        _penEraseLast = world;
        ScheduleFrame();
    }

    private bool EndPenErase(uint pointer, Point? screen = null)
    {
        if (_penErasePointer != pointer)
            return false;
        if (_penEraseActive)
        {
            if (screen is { } end)
                EraseWithPen(end);
            _document.FinishErase();
        }
        _penErasePointer = null;
        _penEraseActive = false;
        ScheduleFrame();
        return true;
    }
}
