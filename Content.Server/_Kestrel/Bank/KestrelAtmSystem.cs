// SPDX-License-Identifier: AGPL-3.0-or-later
// Kestrel: ATM logic, adapted from New Frontiers' ATMSystem
// (Content.Server/_NF/Bank/ATMSystem.cs, AGPL-3.0, Copyright (c) 2024 New Frontiers Contributors).
// Changed: the account comes from an inserted ID card (not the user's body), accounts can have a
// PIN, and balances live in kestrel.db through KestrelBankSystem instead of character profiles.

using Content.Server.Administration.Logs;
using Content.Server.Stack;
using Content.Shared._Kestrel.Bank;
using Content.Shared.Access.Components;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Database;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Popups;
using Content.Shared.Stacks;
using Robust.Server.GameObjects;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Containers;

namespace Content.Server._Kestrel.Bank;

/// <summary>
/// Runs ATMs. Every request from the window is checked here again: the card, the PIN, the amount.
/// </summary>
public sealed class KestrelAtmSystem : EntitySystem
{
    [Dependency] private readonly IAdminLogManager _adminLog = default!;
    [Dependency] private readonly SharedAudioSystem _audio = default!;
    [Dependency] private readonly KestrelBankSystem _bank = default!;
    [Dependency] private readonly SharedContainerSystem _container = default!;
    [Dependency] private readonly SharedHandsSystem _hands = default!;
    [Dependency] private readonly ItemSlotsSystem _itemSlots = default!;
    [Dependency] private readonly SharedPopupSystem _popup = default!;
    [Dependency] private readonly StackSystem _stack = default!;
    [Dependency] private readonly UserInterfaceSystem _ui = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<KestrelAtmComponent, ComponentStartup>(OnStartup);
        SubscribeLocalEvent<KestrelAtmComponent, EntInsertedIntoContainerMessage>(OnSlotChanged);
        SubscribeLocalEvent<KestrelAtmComponent, EntRemovedFromContainerMessage>(OnSlotChanged);
        SubscribeLocalEvent<KestrelAtmComponent, BoundUIOpenedEvent>(OnUiOpened);

        SubscribeLocalEvent<KestrelAtmComponent, KestrelAtmWithdrawMessage>(OnWithdraw);
        SubscribeLocalEvent<KestrelAtmComponent, KestrelAtmDepositMessage>(OnDeposit);
        SubscribeLocalEvent<KestrelAtmComponent, KestrelAtmEjectIdMessage>(OnEjectId);
        SubscribeLocalEvent<KestrelAtmComponent, KestrelAtmEnterPinMessage>(OnEnterPin);
        SubscribeLocalEvent<KestrelAtmComponent, KestrelAtmSetPinMessage>(OnSetPin);

        SubscribeLocalEvent<KestrelAccountChangedEvent>(OnAccountChanged);
    }

    #region Reading the slots

    private Entity<IdCardComponent>? GetCard(Entity<KestrelAtmComponent> atm)
    {
        if (_itemSlots.GetItemOrNull(atm, atm.Comp.IdSlot) is not { } card
            || !TryComp<IdCardComponent>(card, out var id))
            return null;

        return (card, id);
    }

    /// <summary>
    /// The account behind the inserted card (saved or temporary), if there is one.
    /// </summary>
    private bool TryGetAccount(Entity<KestrelAtmComponent> atm, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out KestrelBankSystem.Account? account)
    {
        account = null;
        return GetCard(atm) is { } card && _bank.TryGetAccountForCard(card, out account);
    }

    private bool IsLocked(Entity<KestrelAtmComponent> atm, KestrelBankSystem.Account account)
    {
        return account.PinHash != null && !atm.Comp.Unlocked;
    }

    /// <summary>
    /// Cash in the deposit slot: 0 if empty, -1 if it isn't the accepted currency.
    /// </summary>
    private int GetInsertedCash(Entity<KestrelAtmComponent> atm, out EntityUid? cash)
    {
        cash = _itemSlots.GetItemOrNull(atm, atm.Comp.CashSlot);
        if (cash == null)
            return 0;

        if (!TryComp<StackComponent>(cash, out var stack) || stack.StackTypeId != atm.Comp.CashType)
            return -1;

        return stack.Count;
    }

    #endregion

    #region UI

    private void OnStartup(Entity<KestrelAtmComponent> ent, ref ComponentStartup args)
    {
        UpdateUi(ent);
    }

    private void OnUiOpened(Entity<KestrelAtmComponent> ent, ref BoundUIOpenedEvent args)
    {
        UpdateUi(ent);
    }

    private void OnSlotChanged(EntityUid uid, KestrelAtmComponent comp, ContainerModifiedMessage args)
    {
        // A different card (or none): it has to be unlocked again.
        if (args.Container.ID == comp.IdSlot)
        {
            comp.Unlocked = false;
            comp.PinAttempts = 0;
        }

        UpdateUi((uid, comp));
    }

    private void OnAccountChanged(ref KestrelAccountChangedEvent ev)
    {
        var query = EntityQueryEnumerator<KestrelAtmComponent>();
        while (query.MoveNext(out var uid, out var comp))
        {
            if (TryGetAccount((uid, comp), out var account) && account == ev.Account)
                UpdateUi((uid, comp));
        }
    }

    private void UpdateUi(Entity<KestrelAtmComponent> atm)
    {
        var deposit = GetInsertedCash(atm, out _);
        KestrelAtmState state;

        if (GetCard(atm) is not { } card)
        {
            state = new KestrelAtmState(null, false, false, false, false, 0, deposit);
        }
        else if (!TryGetAccount(atm, out var account))
        {
            state = new KestrelAtmState(CardName(card), false, false, false, false, 0, deposit);
        }
        else
        {
            var locked = IsLocked(atm, account);
            state = new KestrelAtmState(
                CardName(card),
                true,
                locked,
                account.PinHash != null,
                account.Suspended,
                locked ? 0 : account.Balance,
                deposit);
        }

        _ui.SetUiState(atm.Owner, KestrelAtmUiKey.Key, state);
    }

    private string CardName(Entity<IdCardComponent> card)
    {
        return card.Comp.FullName ?? Loc.GetString("kestrel-atm-unknown-name");
    }

    #endregion

    #region Actions

    /// <summary>
    /// The account, if the card is in, has an account, and is unlocked. Otherwise tells the user why not.
    /// </summary>
    private bool TryGetUsableAccount(
        Entity<KestrelAtmComponent> atm,
        EntityUid user,
        [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out KestrelBankSystem.Account? account,
        bool allowSuspended = false)
    {
        if (!TryGetAccount(atm, out account))
        {
            Deny(atm, user, GetCard(atm) == null ? "kestrel-atm-no-card" : "kestrel-atm-no-account");
            return false;
        }

        if (IsLocked(atm, account))
        {
            Deny(atm, user, "kestrel-atm-locked");
            return false;
        }

        // Suspended accounts can't move money at an ATM (changing the PIN is still allowed).
        if (account.Suspended && !allowSuspended)
        {
            Deny(atm, user, "kestrel-atm-suspended");
            return false;
        }

        return true;
    }

    private void OnWithdraw(Entity<KestrelAtmComponent> ent, ref KestrelAtmWithdrawMessage args)
    {
        var user = args.Actor;
        if (!TryGetUsableAccount(ent, user, out var account))
            return;

        var amount = args.Amount;
        if (amount <= 0 || amount > ent.Comp.MaxWithdrawal)
        {
            Deny(ent, user, "kestrel-atm-bad-amount");
            return;
        }

        if (!_bank.TryWithdraw(account, amount, "withdraw", Loc.GetString("kestrel-atm-ledger-withdraw", ("atm", Name(ent)))))
        {
            Deny(ent, user, "kestrel-atm-insufficient-funds");
            return;
        }

        var cash = _stack.SpawnNextToOrDrop(amount, ent.Comp.CashType, ent);
        _hands.TryPickupAnyHand(user, cash);

        Confirm(ent, user, "kestrel-atm-withdraw-done");
        _adminLog.Add(LogType.Action, LogImpact.Low,
            $"{ToPrettyString(user):actor} withdrew {amount} from the account of {account.Name} at {ToPrettyString(ent):entity}");
    }

    private void OnDeposit(Entity<KestrelAtmComponent> ent, ref KestrelAtmDepositMessage args)
    {
        var user = args.Actor;
        if (!TryGetUsableAccount(ent, user, out var account))
            return;

        var amount = GetInsertedCash(ent, out var cash);
        if (amount <= 0 || cash == null)
        {
            Deny(ent, user, amount < 0 ? "kestrel-atm-wrong-cash" : "kestrel-atm-no-cash");
            return;
        }

        // Destroy the cash first, then credit it, so it can't be both kept and deposited.
        Del(cash.Value);
        _bank.TryDeposit(account, amount, "deposit", Loc.GetString("kestrel-atm-ledger-deposit", ("atm", Name(ent))));

        Confirm(ent, user, "kestrel-atm-deposit-done");
        _adminLog.Add(LogType.Action, LogImpact.Low,
            $"{ToPrettyString(user):actor} deposited {amount} into the account of {account.Name} at {ToPrettyString(ent):entity}");
    }

    private void OnEjectId(Entity<KestrelAtmComponent> ent, ref KestrelAtmEjectIdMessage args)
    {
        if (_itemSlots.TryGetSlot(ent, ent.Comp.IdSlot, out var slot))
            _itemSlots.TryEjectToHands(ent, slot, args.Actor);
    }

    private void OnEnterPin(Entity<KestrelAtmComponent> ent, ref KestrelAtmEnterPinMessage args)
    {
        var user = args.Actor;
        if (!TryGetAccount(ent, out var account) || !IsLocked(ent, account))
            return;

        if (_bank.CheckPin(account, args.Pin))
        {
            ent.Comp.Unlocked = true;
            ent.Comp.PinAttempts = 0;
            Confirm(ent, user, "kestrel-atm-pin-accepted");
            UpdateUi(ent);
            return;
        }

        ent.Comp.PinAttempts++;
        _adminLog.Add(LogType.Action, LogImpact.Low,
            $"{ToPrettyString(user):actor} entered a wrong PIN for the account of {account.Name} at {ToPrettyString(ent):entity} (attempt {ent.Comp.PinAttempts})");

        if (ent.Comp.PinAttempts < KestrelBank.MaxPinAttempts)
        {
            Deny(ent, user, "kestrel-atm-pin-wrong");
            return;
        }

        // Too many tries: the card comes out (which also resets the counter for the next try).
        Deny(ent, user, "kestrel-atm-pin-too-many");
        if (_itemSlots.TryGetSlot(ent, ent.Comp.IdSlot, out var slot))
            _itemSlots.TryEject(ent, slot, null, out _);
    }

    private void OnSetPin(Entity<KestrelAtmComponent> ent, ref KestrelAtmSetPinMessage args)
    {
        var user = args.Actor;
        if (!TryGetUsableAccount(ent, user, out var account, allowSuspended: true))
            return;

        var pin = args.Pin.Trim();
        if (pin.Length == 0)
        {
            _bank.SetPin(account, null, ActorName(user));
            Confirm(ent, user, "kestrel-atm-pin-cleared");
        }
        else if (KestrelBank.IsValidPin(pin))
        {
            _bank.SetPin(account, pin, ActorName(user));
            // Whoever just set it obviously knows it.
            ent.Comp.Unlocked = true;
            Confirm(ent, user, "kestrel-atm-pin-set");
        }
        else
        {
            Deny(ent, user, "kestrel-atm-pin-invalid");
            return;
        }

        _adminLog.Add(LogType.Action, LogImpact.Low,
            $"{ToPrettyString(user):actor} {(pin.Length == 0 ? "cleared" : "set")} the PIN of {account.Name}'s account at {ToPrettyString(ent):entity}");
    }

    private string ActorName(EntityUid user)
    {
        return ToPrettyString(user).ToString();
    }

    private void Deny(Entity<KestrelAtmComponent> atm, EntityUid user, string message)
    {
        _popup.PopupEntity(Loc.GetString(message), atm, user);
        _audio.PlayPvs(atm.Comp.ErrorSound, atm);
        UpdateUi(atm);
    }

    private void Confirm(Entity<KestrelAtmComponent> atm, EntityUid user, string message)
    {
        _popup.PopupEntity(Loc.GetString(message), atm, user);
        _audio.PlayPvs(atm.Comp.ConfirmSound, atm);
        UpdateUi(atm);
    }

    #endregion
}
