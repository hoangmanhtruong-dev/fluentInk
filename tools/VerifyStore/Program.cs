using FluentInk.UI.Commerce;

static void Check(bool ok, string name)
{
    if (!ok) throw new InvalidOperationException(name);
    Console.WriteLine("PASS " + name);
}

var store = new TestStore();
var entitlement = new PremiumEntitlement(store);
var offer = (await entitlement.FindOffer())!;
Check(offer.Price == "129.000 ₫", "uses the Store formatted price");
Check(await entitlement.Restore() == PremiumLicense.NotOwned && !entitlement.IsOwned, "fresh Free install");
store.Checkout = StorePurchase.Canceled;
Check(await entitlement.Purchase(offer) == PremiumPurchase.Canceled && !entitlement.IsOwned, "checkout cancellation");
store.Checkout = StorePurchase.Unavailable;
Check(await entitlement.Purchase(offer) == PremiumPurchase.Unavailable && !entitlement.IsOwned, "checkout service failure");
store.Checkout = StorePurchase.Completed;
Check(await entitlement.Purchase(offer) == PremiumPurchase.PendingLicense && !entitlement.IsOwned, "completion without license cannot unlock");
store.License = PremiumLicense.Owned;
int checkouts = store.PurchaseCount;
Check(await entitlement.Restore() == PremiumLicense.Owned && entitlement.IsOwned, "restore activates durable license");
Check(await entitlement.Purchase(offer) == PremiumPurchase.Activated && store.PurchaseCount == checkouts, "no second checkout for owner");
var reinstalled = new PremiumEntitlement(store);
Check(!reinstalled.IsOwned && await reinstalled.Restore() == PremiumLicense.Owned && reinstalled.IsOwned, "fresh app state restores from the same Store account");
store.License = PremiumLicense.Unavailable;
Check(await entitlement.Restore() == PremiumLicense.Unavailable && entitlement.IsOwned, "transient Store error preserves verified session");
var unknown = new PremiumEntitlement(store);
Check(await unknown.Restore() == PremiumLicense.Unavailable && !unknown.IsOwned, "unverified install stays Free while Store unavailable");
store.License = PremiumLicense.NotOwned;
Check(await entitlement.Restore() == PremiumLicense.NotOwned && !entitlement.IsOwned, "authoritative missing license revokes access");
store.License = PremiumLicense.Unavailable;
Check(await entitlement.Restore() == PremiumLicense.Unavailable && !entitlement.IsOwned,
    "unavailable Store does not reinstate an expired or revoked license");
store.License = PremiumLicense.NotOwned;
store.PublishAtCheckout = true;
Check(await entitlement.Purchase(offer) == PremiumPurchase.Activated && entitlement.IsOwned, "checkout then license confirmation");

sealed class TestStore : IPremiumStore
{
    public PremiumLicense License { get; set; }
    public StorePurchase Checkout { get; set; }
    public bool PublishAtCheckout { get; set; }
    public int PurchaseCount { get; private set; }

    public TestStore() => License = PremiumLicense.NotOwned;
    public Task<PremiumLicense> ReadLicense() => Task.FromResult(License);
    public Task<PremiumOffer?> FindOffer() => Task.FromResult<PremiumOffer?>(new("TEST", "129.000 ₫"));
    public Task<StorePurchase> Purchase(PremiumOffer offer)
    {
        PurchaseCount++;
        if (PublishAtCheckout) License = PremiumLicense.Owned;
        return Task.FromResult(Checkout);
    }
}
