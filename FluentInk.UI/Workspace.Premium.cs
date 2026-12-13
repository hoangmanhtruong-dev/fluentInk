using System.Windows.Interop;
using FluentInk.UI.Commerce;
using Windows.UI.Xaml.Controls;

namespace FluentInk.UI;

internal sealed partial class Workspace
{
    private const int FreePdfPageLimit = 14;
    private MicrosoftStorePremium? _store;
    private PremiumEntitlement? _premium;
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
            if (_premium is {} premium) await premium.Restore();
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
                ? "Premium đã được kích hoạt cho tài khoản Microsoft Store hiện tại."
                : "Mở khóa bằng một lần mua\n\n• Trình chiếu với laser và spotlight\n• Chú thích PDF từ 15 trang và chèn trang PDF\n• Nền giấy OLED";
            if (!premium.IsOwned && offer == null)
                details += store.HasPackageIdentity
                    ? "\nGói mua hiện chưa có sẵn cho bản cài đặt hoặc tài khoản này."
                    : "\nMua và khôi phục qua bản cài từ Microsoft Store.";
            if (feature != null && !premium.IsOwned)
                details = feature + " cần Premium.\n\n" + details;
            var tone = premium.IsOwned ? NoticeTone.Success : NoticeTone.Premium;
            var dialog = Notice(premium.IsOwned ? "Premium đã kích hoạt" : "FluentInk Premium",
                details, tone, primary: offer == null ? "" : $"Mua · {offer.Price}",
                secondary: "Khôi phục giao dịch");
            switch (await ShowNotice(dialog))
            {
                case ContentDialogResult.Primary when offer != null:
                    var purchase = await premium.Purchase(offer);
                    var purchaseMessage = purchase switch
                    {
                        PremiumPurchase.Activated => "Premium đã được kích hoạt.",
                        PremiumPurchase.PendingLicense => "Store đã nhận giao dịch. Hãy chọn Khôi phục giao dịch để kiểm tra quyền Premium.",
                        PremiumPurchase.Canceled => null,
                        _ => "Microsoft Store chưa hoàn tất giao dịch. Hãy thử lại."
                    };
                    if (purchaseMessage != null)
                        await ShowNotice(Notice(purchase == PremiumPurchase.Activated ? "Premium đã kích hoạt" : "Mua Premium",
                            purchaseMessage, purchase == PremiumPurchase.Activated ? NoticeTone.Success : NoticeTone.Warning));
                    break;
                case ContentDialogResult.Secondary:
                    var status = await premium.Restore();
                    var restoreMessage = status switch
                    {
                        PremiumLicense.Owned => "Đã khôi phục Premium.",
                        PremiumLicense.NotOwned => "Store chưa tìm thấy quyền Premium cho bản cài đặt và tài khoản hiện tại.",
                        _ => "Chưa đọc được quyền từ Microsoft Store. Hãy kiểm tra bản cài đặt và tài khoản Store."
                    };
                    await ShowNotice(Notice("Khôi phục Premium", restoreMessage,
                        status == PremiumLicense.Owned ? NoticeTone.Success : NoticeTone.Warning));
                    break;
            }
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
