// SPDX-License-Identifier: AGPL-3.0-or-later

using Robust.Shared.Serialization;

namespace Content.Shared._Kestrel.Bank;

[Serializable, NetSerializable]
public enum KestrelBankConsoleUiKey : byte
{
    Key,
}

/// <summary>
/// What the inserted ID card has.
/// </summary>
[Serializable, NetSerializable]
public enum KestrelBankAccountStatus : byte
{
    NoCard,
    /// <summary>A card with no account: one can be opened (temporary).</summary>
    NoAccount,
    /// <summary>A saved character's account: kept between rounds.</summary>
    Saved,
    /// <summary>Opened at a bank console this round; gone at round end.</summary>
    Temporary,
}

/// <summary>
/// Where money comes from or goes to when funds are added or removed.
/// </summary>
[Serializable, NetSerializable]
public enum KestrelBankCounterpartyKind : byte
{
    /// <summary>A department budget (Goob's cargo accounts). Id: the cargo account prototype id.</summary>
    Department,
    /// <summary>Another crew account. Id: its account number.</summary>
    Crew,
    /// <summary>The Central Command account. Captain only.</summary>
    Central,
}

[Serializable, NetSerializable]
public sealed class KestrelBankCounterparty(KestrelBankCounterpartyKind kind, string id, string label)
{
    public readonly KestrelBankCounterpartyKind Kind = kind;
    public readonly string Id = id;
    public readonly string Label = label;
}

[Serializable, NetSerializable]
public sealed class KestrelBankHistoryEntry(string date, int amount, string kind, string details, bool thisRound)
{
    public readonly string Date = date;
    public readonly int Amount = amount;
    public readonly string Kind = kind;
    public readonly string Details = details;

    /// <summary>Not saved yet (this round).</summary>
    public readonly bool ThisRound = thisRound;
}

[Serializable, NetSerializable]
public sealed class KestrelBankConsoleState(
    string? cardName,
    KestrelBankAccountStatus status,
    int number,
    int balance,
    bool suspended,
    string? suspendReason,
    bool historyLoading,
    List<KestrelBankHistoryEntry> history,
    List<KestrelBankCounterparty> counterparties) : BoundUserInterfaceState
{
    public readonly string? CardName = cardName;
    public readonly KestrelBankAccountStatus Status = status;

    /// <summary>The account number this round ("#1004").</summary>
    public readonly int Number = number;

    public readonly int Balance = balance;
    public readonly bool Suspended = suspended;
    public readonly string? SuspendReason = suspendReason;
    public readonly bool HistoryLoading = historyLoading;
    public readonly List<KestrelBankHistoryEntry> History = history;

    /// <summary>The choices for where funds come from / go to.</summary>
    public readonly List<KestrelBankCounterparty> Counterparties = counterparties;
}

[Serializable, NetSerializable]
public sealed class KestrelBankConsoleEjectMessage : BoundUserInterfaceMessage;

/// <summary>Open a temporary account on the inserted card.</summary>
[Serializable, NetSerializable]
public sealed class KestrelBankConsoleOpenAccountMessage : BoundUserInterfaceMessage;

/// <summary>
/// Add funds to the inserted card's account from the counterparty (<see cref="Add"/> true), or
/// take funds from it and send them to the counterparty (false).
/// </summary>
[Serializable, NetSerializable]
public sealed class KestrelBankConsoleTransferMessage(
    bool add,
    int amount,
    KestrelBankCounterpartyKind kind,
    string counterpartyId,
    string reason) : BoundUserInterfaceMessage
{
    public readonly bool Add = add;
    public readonly int Amount = amount;
    public readonly KestrelBankCounterpartyKind Kind = kind;
    public readonly string CounterpartyId = counterpartyId;
    public readonly string Reason = reason;
}

[Serializable, NetSerializable]
public sealed class KestrelBankConsoleSuspendMessage(bool suspend, string reason) : BoundUserInterfaceMessage
{
    public readonly bool Suspend = suspend;
    public readonly string Reason = reason;
}

public static class KestrelBankConsole
{
    public const int MaxReasonLength = 200;
    public const int MaxTransfer = 1_000_000;
    public const int HistoryLength = 20;
}
