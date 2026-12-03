// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using Content.Server.Administration.Logs;
using Content.Server.Cargo.Systems;
using Content.Shared._Kestrel.Bank;
using Content.Shared.Access;
using Content.Shared.Access.Components;
using Content.Shared.Access.Systems;
using Content.Shared.Cargo.Components;
using Content.Shared.Cargo.Prototypes;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Database;
using Content.Shared.IdentityManagement;
using Content.Shared.Mind;
using Content.Shared.Popups;
using Content.Shared.Station;
using Robust.Server.GameObjects;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Containers;
using Robust.Shared.Prototypes;

namespace Content.Server._Kestrel.Bank;

/// <summary>
/// Runs the bank administration console.
/// </summary>
/// <remarks>
/// Insert someone's ID card, then:
/// - open a temporary account if the card has none (a refugee, a ghost role...);
/// - add funds to the account from a department budget, another crew account or Central Command,
///   or take funds from it and send them to one of those;
/// - suspend it (no ATM use, no salary) or lift a suspension.
/// Every change needs a reason, which goes into the account's history and the admin log.
///
/// Who may do what is checked here for every request, whatever the window shows:
/// Captain, Head of Personnel or Internal Affairs access for everything, and Captain access for
/// the Central Command account. The person doing it is remembered (by mind) on each change, so
/// that if they turn out to be an antagonist, their changes aren't saved at round end.
///
/// Department budgets are Goob's cargo accounts on the station; they reset every round.
/// </remarks>
public sealed class KestrelBankConsoleSystem : EntitySystem
{
    [Dependency] private readonly AccessReaderSystem _access = default!;
    [Dependency] private readonly IAdminLogManager _adminLog = default!;
    [Dependency] private readonly SharedAudioSystem _audio = default!;
    [Dependency] private readonly KestrelBankSystem _bank = default!;
    [Dependency] private readonly CargoSystem _cargo = default!;
    [Dependency] private readonly ItemSlotsSystem _itemSlots = default!;
    [Dependency] private readonly SharedMindSystem _mind = default!;
    [Dependency] private readonly SharedPopupSystem _popup = default!;
    [Dependency] private readonly IPrototypeManager _proto = default!;
    [Dependency] private readonly SharedStationSystem _station = default!;
    [Dependency] private readonly UserInterfaceSystem _ui = default!;

    private static readonly ProtoId<AccessLevelPrototype>[] ConsoleAccess = ["Captain", "HeadOfPersonnel", "IAA"];
    private static readonly ProtoId<AccessLevelPrototype> CentralAccess = "Captain";

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<KestrelBankConsoleComponent, ComponentStartup>(OnStartup);
        SubscribeLocalEvent<KestrelBankConsoleComponent, EntInsertedIntoContainerMessage>(OnSlotChanged);
        SubscribeLocalEvent<KestrelBankConsoleComponent, EntRemovedFromContainerMessage>(OnSlotChanged);
        SubscribeLocalEvent<KestrelBankConsoleComponent, BoundUIOpenedEvent>(OnUiOpened);

        SubscribeLocalEvent<KestrelBankConsoleComponent, KestrelBankConsoleEjectMessage>(OnEject);
        SubscribeLocalEvent<KestrelBankConsoleComponent, KestrelBankConsoleOpenAccountMessage>(OnOpenAccount);
        SubscribeLocalEvent<KestrelBankConsoleComponent, KestrelBankConsoleTransferMessage>(OnTransfer);
        SubscribeLocalEvent<KestrelBankConsoleComponent, KestrelBankConsoleSuspendMessage>(OnSuspend);

        SubscribeLocalEvent<KestrelAccountChangedEvent>(OnAccountChanged);
        SubscribeLocalEvent<BankBalanceUpdatedEvent>(OnDepartmentBalanceChanged);
    }

    #region Card and account

    private Entity<IdCardComponent>? GetCard(Entity<KestrelBankConsoleComponent> console)
    {
        if (_itemSlots.GetItemOrNull(console, console.Comp.IdSlot) is not { } card
            || !TryComp<IdCardComponent>(card, out var id))
            return null;

        return (card, id);
    }

    private KestrelBankSystem.Account? GetAccount(Entity<KestrelBankConsoleComponent> console)
    {
        return GetCard(console) is { } card && _bank.TryGetAccountForCard(card, out var account) ? account : null;
    }

    #endregion

    #region UI

    private void OnStartup(Entity<KestrelBankConsoleComponent> ent, ref ComponentStartup args)
    {
        UpdateUi(ent);
    }

    private void OnUiOpened(Entity<KestrelBankConsoleComponent> ent, ref BoundUIOpenedEvent args)
    {
        RefreshHistory(ent);
    }

    private void OnSlotChanged(EntityUid uid, KestrelBankConsoleComponent comp, ContainerModifiedMessage args)
    {
        if (args.Container.ID == comp.IdSlot)
            RefreshHistory((uid, comp));
    }

    private void OnAccountChanged(ref KestrelAccountChangedEvent ev)
    {
        var query = EntityQueryEnumerator<KestrelBankConsoleComponent>();
        while (query.MoveNext(out var uid, out var comp))
        {
            // The inserted card's account changed: reload its history. Any other account: the list
            // of crew to transfer with may have changed, so just redraw.
            if (GetAccount((uid, comp)) == ev.Account)
                RefreshHistory((uid, comp));
            else
                UpdateUi((uid, comp));
        }
    }

    private void OnDepartmentBalanceChanged(ref BankBalanceUpdatedEvent ev)
    {
        var query = EntityQueryEnumerator<KestrelBankConsoleComponent>();
        while (query.MoveNext(out var uid, out var comp))
        {
            UpdateUi((uid, comp));
        }
    }

    /// <summary>
    /// Reloads the inserted account's history in the background, then redraws.
    /// </summary>
    private void RefreshHistory(Entity<KestrelBankConsoleComponent> ent)
    {
        var comp = ent.Comp;
        var request = ++comp.HistoryRequest;
        comp.History = new();

        if (GetAccount(ent) is not { } account)
        {
            comp.HistoryLoading = false;
            UpdateUi(ent);
            return;
        }

        comp.HistoryLoading = true;
        UpdateUi(ent);

        _bank.LoadHistory(account, KestrelBankConsole.HistoryLength, list =>
        {
            if (TerminatingOrDeleted(ent) || comp.HistoryRequest != request)
                return;

            comp.History = list.Select(e => new KestrelBankHistoryEntry(
                e.Transaction.TimeUtc.ToString("yyyy-MM-dd HH:mm"),
                e.Transaction.Amount,
                e.Transaction.Kind,
                e.Transaction.Details,
                e.ThisRound)).ToList();
            comp.HistoryLoading = false;
            UpdateUi(ent);
        });
    }

    private void UpdateUi(Entity<KestrelBankConsoleComponent> ent)
    {
        var counterparties = BuildCounterparties(ent);
        KestrelBankConsoleState state;

        if (GetCard(ent) is not { } card)
        {
            state = new KestrelBankConsoleState(null, KestrelBankAccountStatus.NoCard, 0, 0, false, null,
                false, new(), counterparties);
        }
        else if (!_bank.TryGetAccountForCard(card, out var account))
        {
            state = new KestrelBankConsoleState(CardName(card), KestrelBankAccountStatus.NoAccount, 0, 0, false, null,
                false, new(), counterparties);
        }
        else
        {
            state = new KestrelBankConsoleState(
                CardName(card),
                account.Temporary ? KestrelBankAccountStatus.Temporary : KestrelBankAccountStatus.Saved,
                account.Number,
                account.Balance,
                account.Suspended,
                account.SuspendReason,
                ent.Comp.HistoryLoading,
                ent.Comp.History,
                counterparties.Where(c => !(c.Kind == KestrelBankCounterpartyKind.Crew && c.Id == account.Number.ToString())).ToList());
        }

        _ui.SetUiState(ent.Owner, KestrelBankConsoleUiKey.Key, state);
    }

    private string CardName(Entity<IdCardComponent> card)
    {
        return card.Comp.FullName ?? Loc.GetString("kestrel-atm-unknown-name");
    }

    /// <summary>
    /// The choices for where money comes from / goes: this station's department budgets,
    /// Central Command, then every crew account this round.
    /// </summary>
    private List<KestrelBankCounterparty> BuildCounterparties(EntityUid console)
    {
        var list = new List<KestrelBankCounterparty>();

        if (GetStationBank(console) is { } stationBank)
        {
            foreach (var (accountId, balance) in ReadBudgets(stationBank).OrderBy(a => a.Key.Id))
            {
                var name = _proto.TryIndex(accountId, out var proto) ? Loc.GetString(proto.Name) : accountId.Id;
                list.Add(new KestrelBankCounterparty(KestrelBankCounterpartyKind.Department, accountId.Id,
                    Loc.GetString("kestrel-bank-console-cp-department", ("name", name), ("balance", balance))));
            }
        }

        if (_bank.Central is { } central)
        {
            list.Add(new KestrelBankCounterparty(KestrelBankCounterpartyKind.Central, "0",
                Loc.GetString("kestrel-bank-console-cp-central", ("balance", central.Balance))));
        }

        foreach (var account in _bank.AllAccounts.OrderBy(a => a.Name))
        {
            list.Add(new KestrelBankCounterparty(KestrelBankCounterpartyKind.Crew, account.Number.ToString(),
                Loc.GetString("kestrel-bank-console-cp-crew", ("number", account.Number), ("name", account.Name))));
        }

        return list;
    }

    /// <summary>The station's department budgets (read only).</summary>
    private static Dictionary<ProtoId<CargoAccountPrototype>, int> ReadBudgets(Entity<StationBankAccountComponent> bank)
    {
        return bank.Comp.Accounts;
    }

    private Entity<StationBankAccountComponent>? GetStationBank(EntityUid console)
    {
        return _station.GetOwningStation(console) is { } station
               && TryComp<StationBankAccountComponent>(station, out var bank)
            ? (station, bank)
            : null;
    }

    #endregion

    #region Actions

    private bool HasAnyAccess(EntityUid user, params ProtoId<AccessLevelPrototype>[] wanted)
    {
        var tags = _access.FindAccessTags(user);
        return wanted.Any(tags.Contains);
    }

    /// <summary>
    /// The operator may use the console. Tells them if not.
    /// </summary>
    private bool CheckAccess(Entity<KestrelBankConsoleComponent> ent, EntityUid user)
    {
        if (HasAnyAccess(user, ConsoleAccess))
            return true;

        Deny(ent, user, "kestrel-bank-console-no-access");
        return false;
    }

    /// <summary>Name and job of whoever is operating, from their ID.</summary>
    private string OperatorName(EntityUid console, EntityUid user)
    {
        var ev = new TryGetIdentityShortInfoEvent(console, user);
        RaiseLocalEvent(ev);
        return ev.Title ?? Loc.GetString("kestrel-atm-unknown-name");
    }

    private EntityUid? OperatorMind(EntityUid user)
    {
        return _mind.TryGetMind(user, out var mindId, out _) ? mindId : null;
    }

    /// <summary>Trims the reason and checks one was given. Tells the operator if not.</summary>
    private bool TryGetReason(Entity<KestrelBankConsoleComponent> ent, EntityUid user, string raw, out string reason)
    {
        reason = raw.Trim();
        if (reason.Length > KestrelBankConsole.MaxReasonLength)
            reason = reason[..KestrelBankConsole.MaxReasonLength];

        if (reason.Length > 0)
            return true;

        Deny(ent, user, "kestrel-bank-console-no-reason");
        return false;
    }

    private void OnEject(Entity<KestrelBankConsoleComponent> ent, ref KestrelBankConsoleEjectMessage args)
    {
        if (_itemSlots.TryGetSlot(ent, ent.Comp.IdSlot, out var slot))
            _itemSlots.TryEjectToHands(ent, slot, args.Actor);
    }

    private void OnOpenAccount(Entity<KestrelBankConsoleComponent> ent, ref KestrelBankConsoleOpenAccountMessage args)
    {
        var user = args.Actor;
        if (!CheckAccess(ent, user))
            return;

        if (GetCard(ent) is not { } card)
        {
            Deny(ent, user, "kestrel-bank-console-no-card");
            return;
        }

        if (_bank.TryGetAccountForCard(card, out _))
        {
            Deny(ent, user, "kestrel-bank-console-has-account");
            return;
        }

        var account = _bank.OpenTemporaryAccount(card, CardName(card));
        Confirm(ent, user, Loc.GetString("kestrel-bank-console-opened", ("number", account.Number)));
        _adminLog.Add(LogType.Action, LogImpact.Medium,
            $"{ToPrettyString(user):player} opened temporary bank account #{account.Number} on {ToPrettyString(card):entity} at {ToPrettyString(ent):entity}");
    }

    private void OnTransfer(Entity<KestrelBankConsoleComponent> ent, ref KestrelBankConsoleTransferMessage args)
    {
        var user = args.Actor;
        if (!CheckAccess(ent, user))
            return;

        if (GetAccount(ent) is not { } target)
        {
            Deny(ent, user, "kestrel-bank-console-no-account");
            return;
        }

        if (args.Amount <= 0 || args.Amount > KestrelBankConsole.MaxTransfer)
        {
            Deny(ent, user, "kestrel-atm-bad-amount");
            return;
        }

        if (!TryGetReason(ent, user, args.Reason, out var reason))
            return;

        var amount = args.Amount;
        var operatorName = OperatorName(ent, user);
        var mind = OperatorMind(user);

        // Work out the other side, and check it can pay if the money comes from it.
        string otherName;
        KestrelBankSystem.Account? otherAccount = null;
        Entity<StationBankAccountComponent>? department = null;
        ProtoId<CargoAccountPrototype> departmentId = default;

        switch (args.Kind)
        {
            case KestrelBankCounterpartyKind.Department:
                // Cargo only lets other systems read the budgets directly (changes go through
                // CargoSystem.UpdateBankAccount), so look them up in a copy of the reference.
                if (GetStationBank(ent) is not { } stationBank
                    || ReadBudgets(stationBank) is not { } budgets
                    || !budgets.TryGetValue(args.CounterpartyId, out var budget))
                {
                    Deny(ent, user, "kestrel-bank-console-bad-counterparty");
                    return;
                }

                department = stationBank;
                departmentId = args.CounterpartyId;
                otherName = _proto.TryIndex(departmentId, out var proto) ? Loc.GetString(proto.Name) : departmentId.Id;

                if (args.Add && budget < amount)
                {
                    Deny(ent, user, "kestrel-bank-console-source-short");
                    return;
                }
                break;

            case KestrelBankCounterpartyKind.Central:
                if (!HasAnyAccess(user, CentralAccess))
                {
                    Deny(ent, user, "kestrel-bank-console-central-captain");
                    return;
                }

                if (_bank.Central is not { } central)
                {
                    Deny(ent, user, "kestrel-bank-console-bad-counterparty");
                    return;
                }

                otherAccount = central;
                otherName = central.Name;
                break;

            case KestrelBankCounterpartyKind.Crew:
                if (!int.TryParse(args.CounterpartyId, out var number)
                    || number == 0
                    || _bank.GetByNumber(number) is not { } crew
                    || crew == target)
                {
                    Deny(ent, user, "kestrel-bank-console-bad-counterparty");
                    return;
                }

                otherAccount = crew;
                otherName = $"#{crew.Number} {crew.Name}";
                break;

            default:
                return;
        }

        var targetName = $"#{target.Number} {target.Name}";

        if (args.Add)
        {
            // Money comes from the other side, which must be able to cover it (no debt for them).
            if (otherAccount != null
                && !_bank.TryWithdraw(otherAccount, amount, "transfer",
                    Loc.GetString("kestrel-bank-console-ledger-out", ("other", targetName), ("reason", reason), ("by", operatorName)), mind))
            {
                Deny(ent, user, "kestrel-bank-console-source-short");
                return;
            }

            if (department is { } dept)
                _cargo.UpdateBankAccount((dept.Owner, dept.Comp), -amount, departmentId);

            _bank.TryDeposit(target, amount, "transfer",
                Loc.GetString("kestrel-bank-console-ledger-in", ("other", otherName), ("reason", reason), ("by", operatorName)), mind);
        }
        else
        {
            // Money is taken from the account even if that puts it in debt, like a fine.
            _bank.TryCharge(target, amount, "transfer",
                Loc.GetString("kestrel-bank-console-ledger-out", ("other", otherName), ("reason", reason), ("by", operatorName)), mind);

            if (otherAccount != null)
            {
                _bank.TryDeposit(otherAccount, amount, "transfer",
                    Loc.GetString("kestrel-bank-console-ledger-in", ("other", targetName), ("reason", reason), ("by", operatorName)), mind);
            }

            if (department is { } dept)
                _cargo.UpdateBankAccount((dept.Owner, dept.Comp), amount, departmentId);
        }

        Confirm(ent, user, Loc.GetString(args.Add ? "kestrel-bank-console-added" : "kestrel-bank-console-removed",
            ("amount", amount), ("other", otherName)));
        _adminLog.Add(LogType.Action, LogImpact.Medium,
            $"{ToPrettyString(user):player} {(args.Add ? "added" : "removed")} {amount} cr {(args.Add ? "to" : "from")} bank account {targetName} " +
            $"({(args.Add ? "from" : "to")} {otherName}) at {ToPrettyString(ent):entity}: {reason}");
    }

    private void OnSuspend(Entity<KestrelBankConsoleComponent> ent, ref KestrelBankConsoleSuspendMessage args)
    {
        var user = args.Actor;
        if (!CheckAccess(ent, user))
            return;

        if (GetAccount(ent) is not { } account)
        {
            Deny(ent, user, "kestrel-bank-console-no-account");
            return;
        }

        if (account.Suspended == args.Suspend)
        {
            Deny(ent, user, args.Suspend ? "kestrel-bank-console-already-suspended" : "kestrel-bank-console-not-suspended");
            return;
        }

        if (!TryGetReason(ent, user, args.Reason, out var reason))
            return;

        var operatorName = OperatorName(ent, user);
        _bank.SetSuspended(account, args.Suspend, reason, operatorName, OperatorMind(user));

        Confirm(ent, user, Loc.GetString(args.Suspend ? "kestrel-bank-console-suspended" : "kestrel-bank-console-reinstated"));
        _adminLog.Add(LogType.Action, LogImpact.Medium,
            $"{ToPrettyString(user):player} {(args.Suspend ? "suspended" : "reinstated")} bank account #{account.Number} {account.Name} at {ToPrettyString(ent):entity}: {reason}");
    }

    private void Deny(Entity<KestrelBankConsoleComponent> ent, EntityUid user, string message)
    {
        _popup.PopupEntity(Loc.GetString(message), ent, user);
        _audio.PlayPvs(ent.Comp.ErrorSound, ent);
    }

    private void Confirm(Entity<KestrelBankConsoleComponent> ent, EntityUid user, string message)
    {
        _popup.PopupEntity(message, ent, user);
        _audio.PlayPvs(ent.Comp.ConfirmSound, ent);
    }

    #endregion
}
