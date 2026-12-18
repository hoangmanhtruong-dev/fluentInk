using System.Windows.Interop;
using FluentInk.Core;
using FluentInk.InkEngine;
using FluentInk.UI.Commerce;
using FluentInk.UI.Services;
using Windows.Foundation;
using Windows.UI;
using Windows.UI.Input.Inking;
using Windows.UI.Xaml.Controls;

namespace FluentInk.UI;

internal sealed partial class Workspace
{
    private const int FreePdfPageLimit = 14;
    private MicrosoftStorePremium? _store;
    private PremiumEntitlement? _premium;
    private bool _reviewPromptShownThisSession;
    private bool HasPremium => _premium?.IsOwned == true;

    private void InitializePremium()
    {
        _store = new MicrosoftStorePremium(new WindowInteropHelper(_window).Handle);
        _premium = new PremiumEntitlement(_store);
        _store.LicenseChanged += RefreshStoreLicense;
        RefreshStoreLicense();
    }

    private void RefreshStoreLicense()
    {
        _ = _window.Dispatcher.InvokeAsync(async () =>
        {
            if (_premium is {} premium)
            {
                await premium.Restore();
                RefreshRightSidebarVisuals();
            }
        });
    }

    private bool RequirePremium(string feature)
    {
        if (HasPremium) return true;
        ShowPremium(feature);
        return false;
    }

    private async void ShowPremium(string? feature = null)
    {
        if (!CanEdit || _premium is not {} premium || _store is not {} store) return;
        await Run(async () =>
        {
            await premium.Restore();
            var offer = premium.IsOwned ? null : await premium.FindOffer();
            string details = premium.IsOwned
                ? Loc.T("Premium.ActiveBody")
                : Loc.T("Premium.BenefitsBody");
            if (!premium.IsOwned && offer == null)
                details += store.HasPackageIdentity
                    ? Loc.T("Premium.StoreUnavailable")
                    : Loc.T("Premium.InstallFromStore");
            if (feature != null && !premium.IsOwned)
                details = Loc.F("Premium.FeatureNeeds", feature, details);
            var tone = premium.IsOwned ? NoticeTone.Success : NoticeTone.Brand;
            var dialog = Notice(
                premium.IsOwned ? Loc.T("Premium.ActiveTitle") : Loc.T("Premium.Title"),
                details,
                tone,
                primary: offer == null ? "" : Loc.F("Premium.BuyFormat", offer.Price),
                secondary: Loc.T("Premium.RestoreBtn"),
                subtitle: Loc.T("Sub.Premium")
            );
            switch (await ShowNotice(dialog))
            {
                case ContentDialogResult.Primary when offer != null:
                    var purchase = await premium.Purchase(offer);
                    RefreshRightSidebarVisuals();
                    var purchaseMessage = purchase switch
                    {
                        PremiumPurchase.Activated => Loc.T("Premium.PurchaseActivated"),
                        PremiumPurchase.PendingLicense => Loc.T("Premium.PurchasePending"),
                        PremiumPurchase.Canceled => null,
                        _ => Loc.T("Premium.PurchaseFailed")
                    };
                    if (purchaseMessage != null)
                        await ShowNotice(Notice(purchase == PremiumPurchase.Activated ? Loc.T("Premium.ActiveTitle") : Loc.T("Premium.BuyTitle"),
                            purchaseMessage, purchase == PremiumPurchase.Activated ? NoticeTone.Success : NoticeTone.Warning));
                    break;
                case ContentDialogResult.Secondary:
                    var status = await premium.Restore();
                    RefreshRightSidebarVisuals();
                    var restoreMessage = status switch
                    {
                        PremiumLicense.Owned => Loc.T("Premium.RestoreOwned"),
                        PremiumLicense.NotOwned => Loc.T("Premium.RestoreNotOwned"),
                        _ => Loc.T("Premium.RestoreUnavailable")
                    };
                    await ShowNotice(Notice(Loc.T("Premium.RestoreTitle"), restoreMessage,
                        status == PremiumLicense.Owned ? NoticeTone.Success : NoticeTone.Warning));
                    break;
            }
        });
    }

    private void RecordLaunchForReview()
    {
        if (Environment.GetEnvironmentVariable("FLUENTINK_DATA_DIR") != null || _settings == null)
            return;
        _settings.Update(s => s with { LaunchCount = s.LaunchCount + 1 });
    }

    private void RecordSuccessfulMilestone()
    {
        if (Environment.GetEnvironmentVariable("FLUENTINK_DATA_DIR") != null || _settings == null)
            return;
        _settings.Update(s => s with { SuccessfulMilestones = s.SuccessfulMilestones + 1 });
        if (!_settings.Data.ReviewPrompted
            && !_reviewPromptShownThisSession
            && !Presenting
            && (_settings.Data.LaunchCount >= 3 || _settings.Data.SuccessfulMilestones >= 3))
        {
            _reviewPromptShownThisSession = true;
            _settings.Update(s => s with { ReviewPrompted = true });
            _ = ScheduleGentleReviewToastAsync();
        }
    }

    private async Task ScheduleGentleReviewToastAsync()
    {
        try
        {
            await Task.Delay(1400);
            if (_closing || Presenting)
                return;
            ShowToast(
                Loc.T("Review.ToastPrompt"),
                NoticeTone.Info,
                Loc.T("Review.ActionBtn"),
                () => _ = TriggerStoreReviewAsync(),
                8000
            );
        }
        catch { }
    }

    private async Task TriggerStoreReviewAsync()
    {
        _settings?.Update(s => s with { ReviewPrompted = true });
        if (_store?.HasPackageIdentity == true)
        {
            bool ok = await _store.RequestRateAndReviewAsync();
            if (ok)
                return;
        }
        MicrosoftStorePremium.OpenStoreReviewPage();
    }

    private async void OpenSampleLessonBoard()
    {
        if (!CanEdit)
            return;
        await Run(async () =>
        {
            bool created = await CreateSessionSlotCoreAsync(
                BoardColor.ChalkGreen,
                Paper.Grid,
                PageFormat.Infinite,
                keepCurrent: HasCurrentNotebookContent(),
                customName: "Sample Lesson"
            );
            if (!created)
                return;

            var activeLayer = _document.Layers.Active ?? 0;

            void AddTemplateStrokes(InkTemplateKind kind, Point start, Point end, Color color, double strokeWidth)
            {
                var paths = TemplatePaths(kind, start, end);
                var builder = new InkStrokeBuilder();
                builder.SetDefaultDrawingAttributes(new InkDrawingAttributes
                {
                    Color = color,
                    Size = new Size(strokeWidth, strokeWidth),
                    FitToCurve = false,
                    IgnorePressure = true,
                });
                _document.Add(paths.Select(builder.CreateStroke).ToArray());
            }

            AddTemplateStrokes(InkTemplateKind.RightTriangle, new Point(140, 210), new Point(460, 440), Color.FromArgb(255, 255, 224, 102), 3.0);
            AddTemplateStrokes(InkTemplateKind.Axes2D, new Point(540, 200), new Point(880, 450), Color.FromArgb(255, 92, 200, 255), 2.5);

            CurrentObjects.Add(new CanvasObject(
                Guid.NewGuid(),
                CanvasObjectKind.Text,
                120,
                110,
                720,
                48,
                activeLayer,
                Text: Loc.T("Sample.TitleText"),
                FontSize: 24,
                ColorArgb: 0xFFFFE066,
                Bold: true
            ));

            CurrentObjects.Add(new CanvasObject(
                Guid.NewGuid(),
                CanvasObjectKind.Text,
                120,
                478,
                760,
                38,
                activeLayer,
                Text: Loc.T("Sample.NoteText"),
                FontSize: 15,
                ColorArgb: 0xFF6EE7A0
            ));

            try
            {
                var rendered = LatexMathRenderer.RenderToPng("a^2 + b^2 = c^2", 28, 0xFFF8FAFC);
                var assetName = _assets.AddImage(rendered.PngBytes, ".png");
                CurrentObjects.Add(new CanvasObject(
                    Guid.NewGuid(),
                    CanvasObjectKind.Image,
                    140,
                    532,
                    Math.Max(140, rendered.DipWidth),
                    Math.Max(42, rendered.DipHeight),
                    activeLayer,
                    AssetName: assetName,
                    LatexSource: "a^2 + b^2 = c^2"
                ));
            }
            catch
            {
                CurrentObjects.Add(new CanvasObject(
                    Guid.NewGuid(),
                    CanvasObjectKind.Text,
                    140,
                    532,
                    280,
                    44,
                    activeLayer,
                    Text: "a² + b² = c²",
                    FontSize: 24,
                    ColorArgb: 0xFFF8FAFC,
                    Bold: true
                ));
            }

            InvalidateObjectCache();
            ObjectsChanged();
            Refresh();
            ShowToast(Loc.T("Sample.LoadedToast"), NoticeTone.Success, durationMs: 5000);
        });
    }

    private void DisposePremium()
    {
        if (_store != null)
        {
            _store.LicenseChanged -= RefreshStoreLicense;
            _store.Dispose();
        }
        _premium = null;
        _store = null;
    }
}
