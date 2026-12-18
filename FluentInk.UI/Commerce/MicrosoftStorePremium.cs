using System.Diagnostics;
using System.Runtime.InteropServices;
using Windows.Services.Store;
using WinRT;

namespace FluentInk.UI.Commerce;

internal sealed class MicrosoftStorePremium : IPremiumStore, IDisposable
{
    internal const string OfferToken = "fluentink-premium";
    internal const string StoreProductId = "9N5DSXXFBNPN";
    private readonly StoreContext? _context;

    public event Action? LicenseChanged;
    public bool HasPackageIdentity { get; }

    [ComImport, Guid("3E68D4BD-7135-4D10-8018-9FB6D9F33FA1")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IInitializeWithWindow
    {
        void Initialize(nint window);
    }

    [DllImport("kernel32", CharSet = CharSet.Unicode)]
    private static extern int GetCurrentPackageFullName(ref uint length, nint name);

    public MicrosoftStorePremium(nint window)
    {
        uint length = 0;
        HasPackageIdentity = GetCurrentPackageFullName(ref length, 0) == 122;
        if (!HasPackageIdentity) return;

        try
        {
            var context = StoreContext.GetDefault();
            context.As<IInitializeWithWindow>().Initialize(window);
            context.OfflineLicensesChanged += OnOfflineLicensesChanged;
            _context = context;
        }
        catch (Exception ex) { Trace.TraceWarning("Store initialization: {0:X8}", ex.HResult); }
    }

    public async Task<PremiumLicense> ReadLicense()
    {
        if (_context == null) return PremiumLicense.Unavailable;
        try
        {
            var license = await _context.GetAppLicenseAsync();
            if (license == null) return PremiumLicense.Unavailable;
            if (!license.IsActive) return PremiumLicense.NotOwned;
            // Durable entitlements are present in this collection only while valid.
            return license.AddOnLicenses.Values.Any(l => l.IsActive && l.InAppOfferToken == OfferToken)
                ? PremiumLicense.Owned : PremiumLicense.NotOwned;
        }
        catch (Exception ex)
        {
            Trace.TraceWarning("Store license: {0:X8}", ex.HResult);
            return PremiumLicense.Unavailable;
        }
    }

    public async Task<PremiumOffer?> FindOffer()
    {
        if (_context == null) return null;
        try
        {
            var result = await _context.GetAssociatedStoreProductsAsync(["Durable"]);
            if (result.ExtendedError != null)
            {
                Trace.TraceWarning("Store catalog: {0:X8}", result.ExtendedError.HResult);
                return null;
            }
            var matches = result.Products.Values.Where(p => p.InAppOfferToken == OfferToken).Take(2).ToArray();
            return matches.Length == 1 ? new(matches[0].StoreId, matches[0].Price.FormattedPrice) : null;
        }
        catch (Exception ex)
        {
            Trace.TraceWarning("Store catalog: {0:X8}", ex.HResult);
            return null;
        }
    }

    public async Task<StorePurchase> Purchase(PremiumOffer offer)
    {
        if (_context == null) return StorePurchase.Unavailable;
        try
        {
            var result = await _context.RequestPurchaseAsync(offer.StoreId);
            if (result.ExtendedError != null)
                Trace.TraceWarning("Store purchase: {0:X8}", result.ExtendedError.HResult);
            return result.Status switch
            {
                StorePurchaseStatus.Succeeded or StorePurchaseStatus.AlreadyPurchased => StorePurchase.Completed,
                StorePurchaseStatus.NotPurchased => StorePurchase.Canceled,
                _ => StorePurchase.Unavailable
            };
        }
        catch (Exception ex)
        {
            Trace.TraceWarning("Store purchase: {0:X8}", ex.HResult);
            return StorePurchase.Unavailable;
        }
    }

    public async Task<bool> RequestRateAndReviewAsync()
    {
        if (_context == null) return false;
        try
        {
            var result = await _context.RequestRateAndReviewAppAsync();
            return result.Status == StoreRateAndReviewStatus.Succeeded;
        }
        catch (Exception ex)
        {
            Trace.TraceWarning("Store review: {0:X8}", ex.HResult);
            return false;
        }
    }

    public static void OpenStoreReviewPage()
    {
        try
        {
            Process.Start(new ProcessStartInfo($"ms-windows-store://review/?ProductId={StoreProductId}")
            {
                UseShellExecute = true,
            });
        }
        catch (Exception ex)
        {
            Trace.TraceWarning("Open store review: {0}", ex.Message);
        }
    }

    private void OnOfflineLicensesChanged(StoreContext sender, object args) => LicenseChanged?.Invoke();

    public void Dispose()
    {
        if (_context != null) _context.OfflineLicensesChanged -= OnOfflineLicensesChanged;
    }
}
