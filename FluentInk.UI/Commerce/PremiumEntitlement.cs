namespace FluentInk.UI.Commerce;

internal enum PremiumLicense { Unavailable, NotOwned, Owned }
internal enum PremiumPurchase { Activated, PendingLicense, Canceled, Unavailable }
internal enum StorePurchase { Completed, Canceled, Unavailable }
internal sealed record PremiumOffer(string StoreId, string Price);

internal interface IPremiumStore
{
    Task<PremiumLicense> ReadLicense();
    Task<PremiumOffer?> FindOffer();
    Task<StorePurchase> Purchase(PremiumOffer offer);
}

internal sealed class PremiumEntitlement(IPremiumStore store)
{
    private readonly SemaphoreSlim _operation = new(1, 1);
    public bool IsOwned { get; private set; }

    public Task<PremiumOffer?> FindOffer() => store.FindOffer();

    public async Task<PremiumLicense> Restore()
    {
        await _operation.WaitAsync();
        try { return await RefreshLicense(); }
        finally { _operation.Release(); }
    }

    public async Task<PremiumPurchase> Purchase(PremiumOffer offer)
    {
        await _operation.WaitAsync();
        try
        {
            if (await RefreshLicense() == PremiumLicense.Owned || IsOwned)
                return PremiumPurchase.Activated;
            var result = await store.Purchase(offer);
            if (result == StorePurchase.Canceled) return PremiumPurchase.Canceled;
            if (result == StorePurchase.Unavailable) return PremiumPurchase.Unavailable;

            // Store can report purchase completion before the durable license is visible.
            for (int i = 0; i < 3; i++)
            {
                if (i > 0) await Task.Delay(TimeSpan.FromMilliseconds(500 * i));
                if (await RefreshLicense() == PremiumLicense.Owned) return PremiumPurchase.Activated;
            }
            return PremiumPurchase.PendingLicense;
        }
        finally { _operation.Release(); }
    }

    private async Task<PremiumLicense> RefreshLicense()
    {
        var status = await store.ReadLicense();
        if (status != PremiumLicense.Unavailable)
            IsOwned = status == PremiumLicense.Owned;
        return status;
    }
}
