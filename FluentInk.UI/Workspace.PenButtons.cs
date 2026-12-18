using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using FluentInk.InkEngine;
using FluentInk.UI.Services;
using Windows.Devices.Input;
using Windows.Foundation;
using Windows.UI;
using Windows.UI.Input;
using Windows.UI.Text;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Shapes;
using Path = System.IO.Path;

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

    private sealed record PenSettingsDraft(
        StackPanel Panel,
        Action SavePen,
        Func<bool> GetTouchWrite,
        Func<bool> GetRightDragErase,
        Func<bool> GetLinesOnly
    );

    private void ShowPenSettings()
    {
        if (!CanEdit)
            return;
        ShowSettings(initialTab: 1);
    }

    private PenSettingsDraft BuildPenAndPaperSettingsPanel()
    {
        var profiles = new Dictionary<Guid, int>(_penSettings.PenPressure ?? []);
        var pens = profiles.Keys.ToList();
        if (_lastPenId is { } last && !profiles.ContainsKey(last))
            pens.Add(last);
        int defaultPressure = _penSettings.Sensitivity;

        static string CurveCharacter(int sensitivity) => sensitivity switch
        {
            > 55 => Loc.T("PenSet.CurveSoft"),
            < 45 => Loc.T("PenSet.CurveFirm"),
            _ => Loc.T("PenSet.CurveBalanced"),
        };

        var smoothingLabel = new TextBlock
        {
            Text = Loc.F("PenSet.SmoothingValue", _penSettings.Smoothing),
            FontSize = 12.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = _theme.TextPrimary,
        };
        var smoothing = new Slider
        {
            Minimum = 0,
            Maximum = 100,
            StepFrequency = 5,
            Value = _penSettings.Smoothing,
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        smoothing.ValueChanged += (_, _) =>
            smoothingLabel.Text = Loc.F("PenSet.SmoothingValue", (int)smoothing.Value);

        var scope = new ComboBox
        {
            Header = Loc.T("PenSet.PressureScope"),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            ItemsSource = new[] { Loc.T("PenSet.AllPensDefault") }
                .Concat(pens.Select((id, i) =>
                    Loc.F("PenSet.PenNumber", i + 1) + (id == _lastPenId ? Loc.T("PenSet.PenRecentTag") : "")))
                .ToArray(),
        };

        var pressureLabel = new TextBlock
        {
            FontSize = 12.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = _theme.TextPrimary,
        };
        var pressure = new Slider
        {
            Minimum = 0,
            Maximum = 100,
            StepFrequency = 5,
            Value = _penSettings.Sensitivity,
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };

        // Live vector Pressure Curve Preview
        const double curveW = 240;
        const double curveH = 104;
        const double pad = 10;
        var curveCanvas = new Canvas
        {
            Width = curveW,
            Height = curveH,
            HorizontalAlignment = HorizontalAlignment.Left,
        };
        var gridColor = _theme.IsDark
            ? Color.FromArgb(46, 255, 255, 255)
            : Color.FromArgb(34, 30, 45, 50);
        for (int g = 1; g <= 3; g++)
        {
            double gx = pad + (curveW - pad * 2) * (g / 4.0);
            double gy = pad + (curveH - pad * 2) * (g / 4.0);
            curveCanvas.Children.Add(new Line
            {
                X1 = gx, Y1 = pad, X2 = gx, Y2 = curveH - pad,
                Stroke = Brush(gridColor), StrokeThickness = 1,
            });
            curveCanvas.Children.Add(new Line
            {
                X1 = pad, Y1 = gy, X2 = curveW - pad, Y2 = gy,
                Stroke = Brush(gridColor), StrokeThickness = 1,
            });
        }
        // Dashed neutral linear reference
        curveCanvas.Children.Add(new Line
        {
            X1 = pad,
            Y1 = curveH - pad,
            X2 = curveW - pad,
            Y2 = pad,
            Stroke = Brush(Color.FromArgb(_theme.IsDark ? (byte)95 : (byte)85, 128, 140, 148)),
            StrokeThickness = 1.2,
            StrokeDashArray = new DoubleCollection { 4, 3 },
        });
        var curveLine = new Polyline
        {
            Stroke = Brush(Color.FromArgb(255, 0, 148, 134)),
            StrokeThickness = 2.6,
            StrokeLineJoin = PenLineJoin.Round,
        };
        curveCanvas.Children.Add(curveLine);

        var curveBadge = new TextBlock
        {
            FontSize = 11.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = _theme.AccentBrush,
        };

        void RedrawCurve(int sens)
        {
            var pts = new PointCollection();
            const int samples = 32;
            double plotW = curveW - pad * 2;
            double plotH = curveH - pad * 2;
            for (int i = 0; i <= samples; i++)
            {
                float t = i / (float)samples;
                float mapped = InkStrokeProfile.AdjustPressure(t, sens);
                pts.Add(new Point(pad + t * plotW, curveH - pad - mapped * plotH));
            }
            curveLine.Points = pts;
            string feel = CurveCharacter(sens);
            pressureLabel.Text = Loc.F("PenSet.SensitivityValue", sens, feel);
            curveBadge.Text = feel;
        }

        bool updating = false;
        Guid? SelectedPen() => scope.SelectedIndex > 0 ? pens[scope.SelectedIndex - 1] : null;
        void UpdatePressureControl()
        {
            updating = true;
            int val = SelectedPen() is { } id && profiles.TryGetValue(id, out int saved)
                ? saved
                : defaultPressure;
            pressure.Value = val;
            RedrawCurve(val);
            updating = false;
        }

        scope.SelectionChanged += (_, _) => UpdatePressureControl();
        pressure.ValueChanged += (_, _) =>
        {
            int val = (int)pressure.Value;
            RedrawCurve(val);
            if (updating)
                return;
            if (SelectedPen() is { } id)
                profiles[id] = val;
            else
                defaultPressure = val;
        };
        scope.SelectedIndex = _lastPenId is { } current ? pens.IndexOf(current) + 1 : 0;
        UpdatePressureControl();

        var curveFrame = new Border
        {
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(8, 6, 8, 6),
            Background = Brush(_theme.IsDark ? Color.FromArgb(70, 14, 22, 24) : Color.FromArgb(160, 255, 255, 255)),
            BorderBrush = _theme.DockBorder,
            BorderThickness = new Thickness(1),
            Child = new StackPanel
            {
                Spacing = 4,
                Children =
                {
                    new Grid
                    {
                        ColumnDefinitions =
                        {
                            new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) },
                            new ColumnDefinition { Width = GridLength.Auto },
                        },
                        Children =
                        {
                            new TextBlock
                            {
                                Text = Loc.T("PenSet.CurveTitle"),
                                FontSize = 11.5,
                                Foreground = _theme.TextSecondary,
                            },
                        },
                    },
                    curveCanvas,
                    new Grid
                    {
                        ColumnDefinitions =
                        {
                            new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) },
                            new ColumnDefinition { Width = GridLength.Auto },
                        },
                        Children =
                        {
                            new TextBlock
                            {
                                Text = Loc.T("PenSet.CurveAxisOut") + " ↑  ·  " + Loc.T("PenSet.CurveAxisIn") + " →",
                                FontSize = 10.5,
                                Foreground = _theme.TextSecondary,
                            },
                        },
                    },
                },
            },
        };
        if (curveFrame.Child is StackPanel cfStack && cfStack.Children[0] is Grid cfHeader)
        {
            Grid.SetColumn(curveBadge, 1);
            cfHeader.Children.Add(curveBadge);
        }

        var scopeHint = new TextBlock
        {
            Text = Loc.T("PenSet.PenScopeHint"),
            FontSize = 11.5,
            Foreground = _theme.TextSecondary,
            TextWrapping = TextWrapping.Wrap,
        };

        var sideButtons = new ToggleSwitch
        {
            Header = Loc.T("PenSet.SideButtons"),
            IsOn = _penSettings.ButtonsEnabled,
            OnContent = Loc.T("PenSet.SideButtonsOn"),
            OffContent = Loc.T("PenSet.SideButtonsOff"),
        };
        var scratch = new ToggleSwitch
        {
            Header = Loc.T("PenSet.ScratchToErase"),
            IsOn = _penSettings.ScratchToErase,
        };
        var circle = new ToggleSwitch
        {
            Header = Loc.T("PenSet.CircleToSelect"),
            IsOn = _penSettings.CircleToSelect,
        };
        var touchWrite = new ToggleSwitch
        {
            Header = Loc.T("PenSet.TouchWrite"),
            IsOn = _settings?.Data.TouchWriteEnabled ?? false,
        };
        var touchHint = new TextBlock
        {
            Text = Loc.T("PenSet.TouchWriteHint"),
            FontSize = 11,
            Foreground = _theme.TextSecondary,
            TextWrapping = TextWrapping.Wrap,
        };
        var rightDragErase = new ToggleSwitch
        {
            Header = Loc.T("PenSet.RightDragErase"),
            IsOn = _settings?.Data.RightDragErase ?? false,
        };
        var rightDragHint = new TextBlock
        {
            Text = Loc.T("PenSet.RightDragEraseHint"),
            FontSize = 11,
            Foreground = _theme.TextSecondary,
            TextWrapping = TextWrapping.Wrap,
        };
        var smartLinesOnly = new ToggleSwitch
        {
            Header = Loc.T("Settings.SmartShapeLinesOnly"),
            IsOn = _settings?.Data.SmartShapeLinesOnly ?? false,
        };
        var smartLinesHint = new TextBlock
        {
            Text = Loc.T("Settings.SmartShapeLinesOnlyHint"),
            FontSize = 11,
            Foreground = _theme.TextSecondary,
            TextWrapping = TextWrapping.Wrap,
        };

        var resetBtn = IconTextButton(Loc.T("PenSet.ResetDefaults"), "\uE777", () =>
        {
            if (SelectedPen() is { } id)
            {
                profiles.Remove(id);
            }
            else
            {
                sideButtons.IsOn = true;
                smoothing.Value = 0;
                defaultPressure = InkStrokeProfile.NeutralPressure;
                scratch.IsOn = false;
                circle.IsOn = false;
                touchWrite.IsOn = false;
                rightDragErase.IsOn = false;
                smartLinesOnly.IsOn = false;
            }
            UpdatePressureControl();
        });

        var strokeSection = new StackPanel { Spacing = 8 };
        strokeSection.Children.Add(new TextBlock
        {
            Text = Loc.T("PenSet.SectionStroke"),
            FontSize = 13,
            FontWeight = FontWeights.SemiBold,
            Foreground = _theme.TextPrimary,
        });
        strokeSection.Children.Add(smoothingLabel);
        strokeSection.Children.Add(smoothing);
        strokeSection.Children.Add(scope);
        strokeSection.Children.Add(pressureLabel);
        strokeSection.Children.Add(pressure);
        strokeSection.Children.Add(curveFrame);
        strokeSection.Children.Add(scopeHint);
        strokeSection.Children.Add(resetBtn);

        var gestureSection = new StackPanel { Spacing = 8 };
        gestureSection.Children.Add(new TextBlock
        {
            Text = Loc.T("PenSet.SectionGestures"),
            FontSize = 13,
            FontWeight = FontWeights.SemiBold,
            Foreground = _theme.TextPrimary,
        });
        gestureSection.Children.Add(sideButtons);
        gestureSection.Children.Add(scratch);
        gestureSection.Children.Add(circle);
        gestureSection.Children.Add(touchWrite);
        gestureSection.Children.Add(touchHint);
        gestureSection.Children.Add(rightDragErase);
        gestureSection.Children.Add(rightDragHint);
        gestureSection.Children.Add(smartLinesOnly);
        gestureSection.Children.Add(smartLinesHint);

        // Wacom / Huion / XP-Pen Windows Ink Setup Card
        var tabletSteps = new TextBlock
        {
            Text = Loc.T("PenSet.TabletSteps"),
            FontSize = 11.5,
            LineHeight = 18,
            Foreground = _theme.TextPrimary,
            TextWrapping = TextWrapping.Wrap,
            Visibility = Visibility.Collapsed,
        };
        Button? guideToggleBtn = null;
        guideToggleBtn = IconTextButton(Loc.T("PenSet.TabletGuideBtn"), "\uE946", () =>
        {
            bool open = tabletSteps.Visibility == Visibility.Visible;
            tabletSteps.Visibility = open ? Visibility.Collapsed : Visibility.Visible;
            if (guideToggleBtn?.Content is StackPanel sp && sp.Children.Count > 1 && sp.Children[1] is TextBlock tb)
                tb.Text = Loc.T(open ? "PenSet.TabletGuideBtn" : "PenSet.TabletGuideHide");
        });
        var tabletSection = new StackPanel { Spacing = 8 };
        tabletSection.Children.Add(new TextBlock
        {
            Text = Loc.T("PenSet.SectionTabletGuide"),
            FontSize = 13,
            FontWeight = FontWeights.SemiBold,
            Foreground = _theme.TextPrimary,
        });
        tabletSection.Children.Add(new TextBlock
        {
            Text = Loc.T("PenSet.TabletGuideBody"),
            FontSize = 12,
            Foreground = _theme.TextSecondary,
            TextWrapping = TextWrapping.Wrap,
        });
        tabletSection.Children.Add(guideToggleBtn);
        tabletSection.Children.Add(tabletSteps);

        var root = new StackPanel { Spacing = 10, HorizontalAlignment = HorizontalAlignment.Stretch };
        root.Children.Add(DialogSectionCard(strokeSection));
        root.Children.Add(DialogSectionCard(gestureSection));
        root.Children.Add(DialogSectionCard(tabletSection, Color.FromArgb(255, 0, 134, 120)));

        return new PenSettingsDraft(
            root,
            SavePen: () => SavePenSettings(
                sideButtons.IsOn,
                (int)smoothing.Value,
                defaultPressure,
                scratch.IsOn,
                circle.IsOn,
                profiles),
            GetTouchWrite: () => touchWrite.IsOn,
            GetRightDragErase: () => rightDragErase.IsOn,
            GetLinesOnly: () => smartLinesOnly.IsOn
        );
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
