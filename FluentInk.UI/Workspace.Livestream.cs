using System.Diagnostics;
using FluentInk.Core;
using FluentInk.InkEngine;
using FluentInk.PdfEngine;
using FluentInk.UI.Services;
using Windows.Foundation;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;
using Windows.UI;
using Windows.UI.Text;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Automation;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Shapes;
using W = System.Windows;
using WpfMedia = System.Windows.Media;

namespace FluentInk.UI;

internal sealed partial class Workspace
{
    private const int PresenterThrottleMs = 120;

    private sealed record PresenterPdfCacheEntry(
        PdfSource Source,
        int SourceIndex,
        int Rotation,
        InkBitmap Bitmap,
        Size PageSize
    );

    private readonly object _presenterRendererLock = new();
    private TileRenderer? _presenterRenderer;
    private PresenterWindow? _presenterWindow;
    private ScreenOverlayWindow? _screenOverlay;
    private DispatcherTimer? _presenterTimer;
    private PresenterPdfCacheEntry? _presenterPdfCache;
    private Button? _onAirBadge;
    private TextBlock? _onAirBadgeLabel;
    private bool _onAirSafeMode;
    private bool _presenterRenderInFlight;
    private bool _presenterDirty;
    private bool _livestreamDisposed;
    private long _lastPresenterRenderTick;

    private bool IsOnAirSafeMode => _onAirSafeMode;
    private bool IsPresenterWindowOpen => _presenterWindow != null;
    private bool IsScreenOverlayOpen => _screenOverlay != null;

    /// <summary>
    /// Returns true when non-critical toasts should be suppressed during On-Air Safe Mode.
    /// </summary>
    private bool ShouldSuppressToast(NoticeTone tone) =>
        _onAirSafeMode && tone != NoticeTone.Error;

    /// <summary>
    /// Masks sensitive file names/paths in the main window title while On-Air Safe Mode is active,
    /// or restores the standard dirty/session window title when Off-Air.
    /// </summary>
    private void ApplyOnAirWindowTitle()
    {
        if (_onAirSafeMode)
            _window.Title = Loc.T("Live.OnAirWindowTitle");
        else
            UpdateWindowTitleWithDirty();
    }

    /// <summary>
    /// Applies Win32 WDA_EXCLUDEFROMCAPTURE to sensitive secondary WPF dialogs/windows when
    /// On-Air Safe Mode is active (never excludes the Clean Presenter Window itself).
    /// </summary>
    private bool ApplyOnAirCaptureGuard(W.Window? sensitiveWindow)
    {
        if (sensitiveWindow == null || ReferenceEquals(sensitiveWindow, _presenterWindow))
            return false;
        return DisplayCaptureGuard.SetExcludedFromCapture(sensitiveWindow, _onAirSafeMode);
    }

    private void ToggleOnAirSafeMode()
    {
        if (_livestreamDisposed)
            return;

        _onAirSafeMode = !_onAirSafeMode;
        if (_onAirSafeMode)
        {
            StopToast();
            ApplyOnAirWindowTitle();
            _screenOverlay?.SetExcludeToolbarFromCapture(true);
            UpdateOnAirIndicator();
        }
        else
        {
            ApplyOnAirWindowTitle();
            _screenOverlay?.SetExcludeToolbarFromCapture(false);
            UpdateOnAirIndicator();
            ShowToast(Loc.T("Live.OnAirOff"), NoticeTone.Info);
        }
        RefreshRightSidebarVisuals();
    }

    private void ToggleCleanPresenterWindow()
    {
        if (_livestreamDisposed)
            return;

        if (_presenterWindow != null)
        {
            ClosePresenterWindow();
            UpdateOnAirIndicator();
            RefreshRightSidebarVisuals();
            return;
        }

        var presenter = new PresenterWindow();
        presenter.Closed += (_, _) =>
        {
            if (ReferenceEquals(_presenterWindow, presenter))
            {
                _presenterWindow = null;
                _presenterDirty = false;
                _presenterTimer?.Stop();
                UpdateOnAirIndicator();
                RefreshRightSidebarVisuals();
            }
        };

        var monitors = PresenterWindow.GetMonitors();
        int mainMonitor = PresenterWindow.GetMonitorIndexForWindow(_window);
        DisplayMonitorInfo? secondary = monitors.FirstOrDefault(m => m.Index != mainMonitor);

        if (secondary != null)
            presenter.MoveToMonitor(secondary.Index, fullscreen: true);
        else
            presenter.MoveToMonitor(mainMonitor, fullscreen: false);

        _presenterWindow = presenter;
        presenter.Show();
        _lastPresenterRenderTick = 0;
        RefreshPresenterMirror();
        UpdateOnAirIndicator();
        RefreshRightSidebarVisuals();

        if (!_onAirSafeMode)
            ShowToast(Loc.T("Live.PresenterOpened"), NoticeTone.Success);
    }

    private void MovePresenterToMonitor(int monitorIndex, bool fullscreen = true)
    {
        if (_livestreamDisposed)
            return;
        if (_presenterWindow == null)
            ToggleCleanPresenterWindow();
        _presenterWindow?.MoveToMonitor(monitorIndex, fullscreen);
        RefreshPresenterMirror();
    }

    private void RefreshPresenterMirror()
    {
        if (_presenterWindow == null || _livestreamDisposed)
            return;

        _presenterDirty = true;
        if (_presenterRenderInFlight)
            return;

        long now = Stopwatch.GetTimestamp();
        double elapsedMs = _lastPresenterRenderTick == 0
            ? PresenterThrottleMs
            : Stopwatch.GetElapsedTime(_lastPresenterRenderTick, now).TotalMilliseconds;

        if (elapsedMs >= PresenterThrottleMs)
        {
            _presenterTimer?.Stop();
            _ = RenderPresenterMirrorFrameAsync();
        }
        else
        {
            EnsurePresenterTimer();
            int remaining = Math.Max(16, (int)Math.Ceiling(PresenterThrottleMs - elapsedMs));
            _presenterTimer!.Interval = TimeSpan.FromMilliseconds(remaining);
            if (!_presenterTimer.IsEnabled)
                _presenterTimer.Start();
        }
    }

    private void ToggleScreenAnnotationOverlay()
    {
        if (_livestreamDisposed)
            return;

        if (_screenOverlay != null)
        {
            CloseScreenOverlay();
            UpdateOnAirIndicator();
            RefreshRightSidebarVisuals();
            return;
        }

        var overlay = new ScreenOverlayWindow();
        overlay.MoveToMonitorContaining(_window);
        overlay.SetExcludeToolbarFromCapture(_onAirSafeMode);
        overlay.Closed += (_, _) =>
        {
            if (ReferenceEquals(_screenOverlay, overlay))
            {
                _screenOverlay = null;
                UpdateOnAirIndicator();
                RefreshRightSidebarVisuals();
            }
        };

        _screenOverlay = overlay;
        overlay.Show();
        UpdateOnAirIndicator();
        RefreshRightSidebarVisuals();
    }

    private void DisposeLivestream()
    {
        _livestreamDisposed = true;
        _presenterDirty = false;
        if (_presenterTimer != null)
        {
            _presenterTimer.Stop();
            _presenterTimer.Tick -= OnPresenterTimerTick;
            _presenterTimer = null;
        }

        ClosePresenterWindow();
        CloseScreenOverlay();

        if (_onAirBadge != null)
        {
            View.Children.Remove(_onAirBadge);
            _onAirBadge = null;
            _onAirBadgeLabel = null;
        }

        _presenterPdfCache = null;
        var renderer = _presenterRenderer;
        _presenterRenderer = null;
        if (renderer != null)
        {
            try
            {
                Task.Run(() =>
                {
                    lock (_presenterRendererLock)
                        renderer.Dispose();
                }).Wait(1000);
            }
            catch
            {
                // Ignore teardown race on app exit.
            }
        }
    }

    private void EnsurePresenterTimer()
    {
        if (_presenterTimer != null)
            return;
        _presenterTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(PresenterThrottleMs),
        };
        _presenterTimer.Tick += OnPresenterTimerTick;
    }

    private void OnPresenterTimerTick(object? sender, object e)
    {
        _presenterTimer?.Stop();
        if (_presenterDirty && !_presenterRenderInFlight && _presenterWindow != null && !_livestreamDisposed)
            _ = RenderPresenterMirrorFrameAsync();
    }

    private async Task RenderPresenterMirrorFrameAsync()
    {
        if (_presenterWindow is not { } presenter || _livestreamDisposed || _presenterRenderInFlight)
            return;

        double fieldWidth = _field.ActualWidth;
        double fieldHeight = _field.ActualHeight;
        if (fieldWidth <= 0 || fieldHeight <= 0 || _zoom <= 0)
            return;

        _presenterRenderInFlight = true;
        _presenterDirty = false;
        _lastPresenterRenderTick = Stopwatch.GetTimestamp();

        try
        {
            var origin = World(new Point(0, 0));
            var region = new Rect(origin.X, origin.Y, fieldWidth / _zoom, fieldHeight / _zoom);
            if (region.Width <= 0 || region.Height <= 0)
                return;

            double rasterScale = _field.XamlRoot?.RasterizationScale ?? 1.0;
            double desiredScale = _zoom * Math.Clamp(rasterScale, 1.0, 1.5);
            double maxDimScale = 1600.0 / Math.Max(1.0, Math.Max(region.Width, region.Height));
            double maxAreaScale = Math.Sqrt(2_100_000.0 / Math.Max(1.0, region.Width * region.Height));
            double scale = Math.Min(desiredScale, Math.Min(maxDimScale, maxAreaScale));
            if (!double.IsFinite(scale) || scale <= 0)
                return;

            var items = _document.Query(
                new RBush.Envelope(region.Left, region.Top, region.Right, region.Bottom)
            );
            var strokes = InkDocument.InPaintOrder(items).Select(item => item.Value).ToArray();
            bool dark = IsDarkBoard;
            var (r, g, b) = BoardColorInfo.SurfaceRgb(EffectiveBoardColor);
            var wpfBg = WpfMedia.Color.FromRgb(r, g, b);

            var visibleObjects = CurrentObjects
                .Where(o => _document.Layers.IsVisible(o.Layer))
                .ToArray();
            var assets = visibleObjects.Length > 0 ? CaptureActiveAssets() : null;

            InkBitmap? pdf = null;
            Size? pdfSize = null;
            if (
                InPdf
                && _pdf is { } pdfSource
                && _pdfIndex >= 0
                && _pdfIndex < _pdfPages.Count
                && _pdfPages[_pdfIndex].SourceIndex is { } sourceIdx
            )
            {
                int rotation = ((_pdfPages[_pdfIndex].Rotation % 360) + 360) % 360;
                var cached = _presenterPdfCache;
                if (
                    cached != null
                    && ReferenceEquals(cached.Source, pdfSource)
                    && cached.SourceIndex == sourceIdx
                    && cached.Rotation == rotation
                )
                {
                    pdf = cached.Bitmap;
                    pdfSize = cached.PageSize;
                }
                else
                {
                    using var stream = new InMemoryRandomAccessStream();
                    var renderedSize = await pdfSource.RenderForPngAsync(sourceIdx, stream, 1.5, false);
                    var decoder = await BitmapDecoder.CreateAsync(stream);
                    var transform = new BitmapTransform
                    {
                        Rotation = rotation switch
                        {
                            90 => BitmapRotation.Clockwise90Degrees,
                            180 => BitmapRotation.Clockwise180Degrees,
                            270 => BitmapRotation.Clockwise270Degrees,
                            _ => BitmapRotation.None,
                        },
                    };
                    var pixelData = await decoder.GetPixelDataAsync(
                        BitmapPixelFormat.Bgra8,
                        BitmapAlphaMode.Premultiplied,
                        transform,
                        ExifOrientationMode.IgnoreExifOrientation,
                        ColorManagementMode.DoNotColorManage
                    );
                    bool swapped = rotation is 90 or 270;
                    int pw = (int)(swapped ? decoder.PixelHeight : decoder.PixelWidth);
                    int ph = (int)(swapped ? decoder.PixelWidth : decoder.PixelHeight);
                    pdfSize = swapped ? new Size(renderedSize.Height, renderedSize.Width) : renderedSize;
                    pdf = new InkBitmap(pw, ph, pixelData.DetachPixelData());
                    _presenterPdfCache = new PresenterPdfCacheEntry(
                        pdfSource,
                        sourceIdx,
                        rotation,
                        pdf,
                        pdfSize.Value
                    );
                }
            }
            else if (_presenterPdfCache != null)
            {
                _presenterPdfCache = null;
            }

            InkBitmap? pixels = await Task.Run(() =>
            {
                lock (_presenterRendererLock)
                {
                    if (_livestreamDisposed)
                        return null;
                    _presenterRenderer ??= new TileRenderer();
                    return _presenterRenderer.RenderBitmap(
                        region,
                        scale,
                        strokes,
                        transparent: true,
                        dark: dark,
                        pdf: pdf,
                        pdfSize: pdfSize
                    );
                }
            });

            if (pixels == null || _livestreamDisposed || !ReferenceEquals(_presenterWindow, presenter))
                return;

            if (visibleObjects.Length > 0)
                pixels = CompositeObjectsForPng(pixels, region, scale, dark, visibleObjects, assets);

            presenter.UpdateFrame(pixels, wpfBg);
        }
        catch
        {
            // Never disrupt interactive drawing if a background mirror frame fails.
        }
        finally
        {
            _presenterRenderInFlight = false;
            if (_presenterDirty && _presenterWindow != null && !_livestreamDisposed)
            {
                EnsurePresenterTimer();
                _presenterTimer!.Interval = TimeSpan.FromMilliseconds(PresenterThrottleMs);
                if (!_presenterTimer.IsEnabled)
                    _presenterTimer.Start();
            }
        }
    }

    private void ClosePresenterWindow()
    {
        var presenter = _presenterWindow;
        _presenterWindow = null;
        if (presenter == null)
            return;
        try
        {
            presenter.Close();
        }
        catch
        {
            // Ignore close errors during teardown.
        }
    }

    private void CloseScreenOverlay()
    {
        var overlay = _screenOverlay;
        _screenOverlay = null;
        if (overlay == null)
            return;
        try
        {
            overlay.Close();
        }
        catch
        {
            // Ignore close errors during teardown.
        }
    }

    private void UpdateOnAirIndicator()
    {
        if (!_onAirSafeMode)
        {
            if (_onAirBadge != null)
                _onAirBadge.Visibility = Visibility.Collapsed;
            return;
        }

        if (_onAirBadge == null)
        {
            var dot = new Ellipse
            {
                Width = 8,
                Height = 8,
                Fill = Brush(Colors.White),
                VerticalAlignment = VerticalAlignment.Center,
            };
            _onAirBadgeLabel = new TextBlock
            {
                Text = Loc.T("Live.OnAirBadge"),
                FontSize = 11.5,
                FontWeight = FontWeights.Bold,
                Foreground = Brush(Colors.White),
                VerticalAlignment = VerticalAlignment.Center,
            };
            var row = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 6,
                VerticalAlignment = VerticalAlignment.Center,
            };
            row.Children.Add(dot);
            row.Children.Add(_onAirBadgeLabel);

            _onAirBadge = new Button
            {
                Content = row,
                Background = Brush(Color.FromArgb(238, 204, 52, 46)),
                BorderBrush = Brush(Color.FromArgb(140, 255, 255, 255)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(14),
                Padding = new Thickness(10, 4, 11, 4),
                MinHeight = 26,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, 44, 14, 0),
            };
            Canvas.SetZIndex(_onAirBadge, 24);
            ToolTipService.SetToolTip(_onAirBadge, Loc.T("Live.CaptureGuardNote"));
            AutomationProperties.SetName(_onAirBadge, Loc.T("Live.OnAir"));
            _onAirBadge.Click += (_, _) => ShowOnAirMenu(_onAirBadge);
            View.Children.Add(_onAirBadge);
        }

        if (_onAirBadgeLabel != null)
            _onAirBadgeLabel.Text = Loc.T("Live.OnAirBadge");
        ToolTipService.SetToolTip(_onAirBadge, Loc.T("Live.CaptureGuardNote"));
        AutomationProperties.SetName(_onAirBadge, Loc.T("Live.OnAir"));
        _onAirBadge.Visibility = Visibility.Visible;
    }

    private void RefreshLivestreamLocalizedLabels()
    {
        if (_onAirSafeMode)
        {
            ApplyOnAirWindowTitle();
            UpdateOnAirIndicator();
        }
        if (_presenterWindow != null)
            _presenterWindow.Title = Loc.T("Live.PresenterTitle");
    }

    private void ShowOnAirMenu(FrameworkElement anchor)
    {
        var flyout = new MenuFlyout();

        var presenterToggle = new ToggleMenuFlyoutItem
        {
            Text = Loc.T("Live.Presenter"),
            IsChecked = IsPresenterWindowOpen,
        };
        presenterToggle.Click += (_, _) => ToggleCleanPresenterWindow();
        flyout.Items.Add(presenterToggle);

        var monitors = PresenterWindow.GetMonitors();
        if (monitors.Count > 1)
        {
            var monSub = new MenuFlyoutSubItem { Text = Loc.T("Live.PresenterFullscreen") };
            foreach (var mon in monitors)
            {
                int idx = mon.Index;
                string label = Loc.F("Live.PresenterMonitor", mon.Index + 1);
                if (mon.IsPrimary)
                    label += $" ({Loc.T("Live.PresenterPrimary")})";
                var item = new MenuFlyoutItem { Text = label };
                item.Click += (_, _) => MovePresenterToMonitor(idx, fullscreen: true);
                monSub.Items.Add(item);
            }
            flyout.Items.Add(monSub);
        }

        var overlayToggle = new ToggleMenuFlyoutItem
        {
            Text = Loc.T("Live.Overlay"),
            IsChecked = IsScreenOverlayOpen,
        };
        overlayToggle.Click += (_, _) => ToggleScreenAnnotationOverlay();
        flyout.Items.Add(overlayToggle);

        flyout.Items.Add(new MenuFlyoutSeparator());

        var noteItem = new MenuFlyoutItem
        {
            Text = Loc.T("Live.CaptureGuardNote"),
            IsEnabled = false,
        };
        flyout.Items.Add(noteItem);

        var turnOff = new MenuFlyoutItem { Text = Loc.T("Live.OnAirTurnOff") };
        turnOff.Click += (_, _) => ToggleOnAirSafeMode();
        flyout.Items.Add(turnOff);

        flyout.ShowAt(anchor);
    }
}
