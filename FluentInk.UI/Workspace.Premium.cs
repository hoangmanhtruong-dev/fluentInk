using System.Windows.Interop;
using FluentInk.UI.Commerce;
using Windows.UI.Xaml.Controls;
using W = System.Windows;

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
                : "Mua một lần để mở trình chiếu, PDF từ 15 trang, chèn trang PDF và giấy OLED.";
            if (!premium.IsOwned && offer == null)
                details += store.HasPackageIdentity
                    ? "\nGói mua hiện chưa có sẵn cho bản cài đặt hoặc tài khoản này."
                    : "\nMua và khôi phục qua bản cài từ Microsoft Store.";
            if (feature != null && !premium.IsOwned)
                details = feature + " cần Premium.\n\n" + details;
            var dialog = new ContentDialog
            {
                XamlRoot = View.XamlRoot,
                Title = "FluentInk Premium",
                Content = new TextBlock{Text=details,TextWrapping=Windows.UI.Xaml.TextWrapping.Wrap},
                PrimaryButtonText = offer == null ? "" : $"Mua một lần · {offer.Price}",
                SecondaryButtonText = "Khôi phục giao dịch",
                CloseButtonText = "Đóng",
                DefaultButton = ContentDialogButton.Close,
            };
            switch (await dialog.ShowAsync())
            {
                case ContentDialogResult.Primary when offer != null:
                    ShowPremiumStatus(await premium.Purchase(offer) switch
                    {
                        PremiumPurchase.Activated => "Premium đã được kích hoạt.",
                        PremiumPurchase.PendingLicense => "Store đã nhận giao dịch. Hãy chọn Khôi phục giao dịch để kiểm tra quyền Premium.",
                        PremiumPurchase.Canceled => null,
                        _ => "Microsoft Store chưa hoàn tất giao dịch. Hãy thử lại."
                    });
                    break;
                case ContentDialogResult.Secondary:
                    var status = await premium.Restore();
                    ShowPremiumStatus(status switch
                    {
                        PremiumLicense.Owned => "Đã khôi phục Premium.",
                        PremiumLicense.NotOwned => "Store chưa tìm thấy quyền Premium cho bản cài đặt và tài khoản hiện tại.",
                        _ => "Chưa đọc được quyền từ Microsoft Store. Hãy kiểm tra bản cài đặt và tài khoản Store."
                    });
                    break;
            }
        });
    }

    private void ShowPremiumStatus(string? message)
    {
        if (message != null)
            W.MessageBox.Show(_window, message, "FluentInk Premium", W.MessageBoxButton.OK);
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
