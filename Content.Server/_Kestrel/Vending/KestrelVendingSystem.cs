// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Server._Kestrel.Bank;
using Content.Server.Administration.Logs;
using Content.Server.Cargo.Systems;
using Content.Server.Stack;
using Content.Shared._Kestrel.Vending;
using Content.Shared.Access.Systems;
using Content.Shared.Cargo.Components;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Database;
using Content.Shared.Popups;
using Content.Shared.Stacks;
using Content.Shared.Station;
using Robust.Shared.Prototypes;

namespace Content.Server._Kestrel.Vending;

/// <summary>
/// Charges for items from vending machines that have <see cref="KestrelVendPricedComponent"/>.
/// </summary>
/// <remarks>
/// Kestrel's hook in SharedVendingMachineSystem.AuthorizedVend raises two events on the machine:
/// 1. <see cref="KestrelVendPurchaseAttemptEvent"/> before vending: if the buyer can't pay
///    (cash in the slot plus their card's account), we cancel it and the machine refuses.
/// 2. <see cref="KestrelVendPurchasedEvent"/> once the item is vending: we take the payment, cash
///    first, then the rest from the account of the ID card they carry, and pay the price into the
///    station's department budget.
/// Card payment uses KestrelBankSystem, so a suspended account can't pay by card, and the purchase
/// is part of the round's banking (not saved if the buyer was an antagonist).
/// </remarks>
public sealed class KestrelVendingSystem : EntitySystem
{
    [Dependency] private readonly IAdminLogManager _adminLog = default!;
    [Dependency] private readonly KestrelBankSystem _bank = default!;
    [Dependency] private readonly CargoSystem _cargo = default!;
    [Dependency] private readonly SharedIdCardSystem _idCard = default!;
    [Dependency] private readonly ItemSlotsSystem _itemSlots = default!;
    [Dependency] private readonly SharedPopupSystem _popup = default!;
    [Dependency] private readonly IPrototypeManager _proto = default!;
    [Dependency] private readonly StackSystem _stack = default!;
    [Dependency] private readonly SharedStationSystem _station = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<KestrelVendPricedComponent, KestrelVendPurchaseAttemptEvent>(OnAttempt);
        SubscribeLocalEvent<KestrelVendPricedComponent, KestrelVendPurchasedEvent>(OnPurchased);
    }

    /// <summary>Credits in the machine's cash slot, and the stack holding them.</summary>
    private int GetCash(Entity<KestrelVendPricedComponent> ent, out Entity<StackComponent>? cash)
    {
        cash = null;
        if (_itemSlots.GetItemOrNull(ent, ent.Comp.CashSlot) is not { } item
            || !TryComp<StackComponent>(item, out var stack)
            || stack.StackTypeId != ent.Comp.CashType)
            return 0;

        cash = (item, stack);
        return stack.Count;
    }

    /// <summary>The buyer's account, if they carry an ID card with one and it isn't suspended.</summary>
    private KestrelBankSystem.Account? GetBuyerAccount(EntityUid buyer)
    {
        if (!_idCard.TryFindIdCard(buyer, out var card)
            || !_bank.TryGetAccountForCard(card, out var account)
            || account.Suspended)
            return null;

        return account;
    }

    private void OnAttempt(Entity<KestrelVendPricedComponent> ent, ref KestrelVendPurchaseAttemptEvent args)
    {
        var price = KestrelVendPricing.GetPrice(_proto, ent.Comp, args.ItemId);
        if (price <= 0)
            return;

        var cash = GetCash(ent, out _);
        var account = GetBuyerAccount(args.Buyer);
        var fromAccount = account == null ? 0 : Math.Max(0, account.Balance);

        if (cash + fromAccount >= price)
            return;

        args.Cancelled = true;
        _popup.PopupEntity(Loc.GetString("kestrel-vend-insufficient", ("price", price)), ent, args.Buyer);
    }

    private void OnPurchased(Entity<KestrelVendPricedComponent> ent, ref KestrelVendPurchasedEvent args)
    {
        var price = KestrelVendPricing.GetPrice(_proto, ent.Comp, args.ItemId);
        if (price <= 0)
            return;

        var itemName = _proto.TryIndex<EntityPrototype>(args.ItemId, out var itemProto) ? itemProto.Name : args.ItemId;
        var remaining = price;

        // Cash in the slot first. Whatever's left over stays in the slot as change.
        var cashPaid = 0;
        if (GetCash(ent, out var cash) > 0 && cash is { } stack)
        {
            cashPaid = Math.Min(stack.Comp.Count, remaining);
            var left = stack.Comp.Count - cashPaid;
            if (left > 0)
                _stack.SetCount((stack.Owner, stack.Comp), left);
            else
                Del(stack.Owner);
            remaining -= cashPaid;
        }

        // The rest from the buyer's card. (The attempt already checked they can cover it.)
        if (remaining > 0
            && (GetBuyerAccount(args.Buyer) is not { } account
                || !_bank.TryWithdraw(account, remaining, "purchase",
                    Loc.GetString("kestrel-vend-ledger", ("item", itemName), ("machine", Name(ent))))))
        {
            // Shouldn't happen (nothing changes between the check and here); log it so it's visible.
            Log.Warning($"{ToPrettyString(args.Buyer)} got {args.ItemId} from {ToPrettyString(ent)} but {remaining} cr couldn't be charged.");
        }

        // Sales go to the department budget.
        if (_station.GetOwningStation(ent.Owner) is { } station
            && TryComp<StationBankAccountComponent>(station, out var stationBank))
        {
            _cargo.UpdateBankAccount((station, stationBank), price, ent.Comp.RevenueAccount);
        }

        _adminLog.Add(LogType.Action, LogImpact.Low,
            $"{ToPrettyString(args.Buyer):player} bought {args.ItemId} from {ToPrettyString(ent):entity} for {price} cr ({cashPaid} cash, {price - cashPaid} card)");
    }
}
