// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared.Cargo.Prototypes;
using Content.Shared.Stacks;
using Content.Shared.VendingMachines;
using Robust.Shared.Prototypes;

namespace Content.Shared._Kestrel.Vending;

/// <summary>
/// Makes a vending machine charge for what it sells. Machines without this stay free.
/// </summary>
/// <remarks>
/// Paying: credits in the machine's cash slot are used first; whatever's left is charged to the
/// bank account of the ID card the buyer carries (hand, ID slot or PDA). Sales go to a department
/// budget. Code: KestrelVendingSystem (server). The price shown in the menu comes from here too.
/// </remarks>
[RegisterComponent]
public sealed partial class KestrelVendPricedComponent : Component
{
    /// <summary>The price list to use.</summary>
    [DataField]
    public ProtoId<KestrelVendPricesPrototype> PriceList = "Default";

    /// <summary>Price of anything this machine sells that isn't on the price list. 0 means free.</summary>
    [DataField]
    public int DefaultPrice = 10;

    /// <summary>The department budget sales are paid into.</summary>
    [DataField]
    public ProtoId<CargoAccountPrototype> RevenueAccount = "Service";

    /// <summary>ItemSlots slot for inserted credits (defined in the prototype).</summary>
    [DataField]
    public string CashSlot = "vend_cash";

    [DataField]
    public ProtoId<StackPrototype> CashType = "Credit";
}

/// <summary>
/// Item prices for vending machines: item prototype id to credits. One list can serve every
/// machine; a machine can also point at its own list.
/// </summary>
[Prototype("kestrelVendPrices")]
public sealed partial class KestrelVendPricesPrototype : IPrototype
{
    [IdDataField]
    public string ID { get; private set; } = default!;

    [DataField]
    public Dictionary<EntProtoId, int> Prices = new();
}

/// <summary>
/// Raised on a vending machine before it vends to someone (only from Kestrel's hook in
/// SharedVendingMachineSystem.AuthorizedVend). Cancel it to refuse the sale.
/// </summary>
[ByRefEvent]
public record struct KestrelVendPurchaseAttemptEvent(EntityUid Buyer, InventoryType Type, string ItemId, bool Cancelled = false);

/// <summary>
/// Raised on a vending machine after it has started vending an item to someone.
/// </summary>
[ByRefEvent]
public readonly record struct KestrelVendPurchasedEvent(EntityUid Buyer, InventoryType Type, string ItemId);

public static class KestrelVendPricing
{
    /// <summary>
    /// What this machine charges for the item: the price list's entry, else the machine's default.
    /// </summary>
    public static int GetPrice(IPrototypeManager proto, KestrelVendPricedComponent priced, string itemId)
    {
        if (proto.TryIndex(priced.PriceList, out var list) && list.Prices.TryGetValue(itemId, out var price))
            return Math.Max(0, price);

        return Math.Max(0, priced.DefaultPrice);
    }
}
