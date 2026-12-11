using System.IO;
using Windows.Devices.Input;
using Windows.Foundation;
using Windows.UI.Input;
using Windows.UI.Xaml.Controls;

namespace FluentInk.UI;

internal sealed partial class Workspace
{
    private bool _penButtonsEnabled = true,
        _penEraseActive,
        _discardNativePenStroke;
    private uint? _penErasePointer;
    private Point _penEraseLast;
    private string PenSettingsPath => Path.Combine(_folder, "pen-buttons.disabled");

    private void LoadPenSettings() => _penButtonsEnabled = !File.Exists(PenSettingsPath);

    private async void ShowPenSettings()
    {
        if (!CanEdit)
            return;
        await Run(async () =>
        {
            var settings = new ToggleSwitch
            {
                Header = "Nút bên và đầu tẩy của bút",
                IsOn = _penButtonsEnabled,
                OnContent = "Bật tẩy tạm",
                OffContent = "Tắt tẩy tạm",
            };
            var dialog = new ContentDialog
            {
                XamlRoot = View.XamlRoot,
                Title = "Cài đặt bút",
                Content = settings,
                PrimaryButtonText = "Lưu",
                CloseButtonText = "Hủy",
                DefaultButton = ContentDialogButton.Primary,
            };
            if (await dialog.ShowAsync() != ContentDialogResult.Primary)
                return;
            SetPenButtonsEnabled(settings.IsOn);
        });
    }

    private void SetPenButtonsEnabled(bool enabled)
    {
        if (enabled)
        {
            if (File.Exists(PenSettingsPath))
                File.Delete(PenSettingsPath);
        }
        else
        {
            Directory.CreateDirectory(_folder);
            File.WriteAllText(PenSettingsPath, "");
        }
        _penButtonsEnabled = enabled;
    }

    private bool WantsPenErase(PointerPoint point) =>
        WantsPenErase(
            point.PointerDevice.PointerDeviceType == PointerDeviceType.Pen,
            point.Properties.IsBarrelButtonPressed,
            point.Properties.IsInverted,
            point.Properties.IsEraser
        );

    private bool WantsPenErase(bool isPen, bool barrel, bool inverted, bool eraser) =>
        _penButtonsEnabled && isPen && (barrel || inverted || eraser);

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
