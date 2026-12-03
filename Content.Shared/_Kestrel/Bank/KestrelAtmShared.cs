// SPDX-License-Identifier: AGPL-3.0-or-later
// Kestrel: ATM interface messages. Adapted from New Frontiers' bank ATM
// (Content.Shared/_NF/Bank, AGPL-3.0, Copyright (c) 2024 New Frontiers Contributors),
// changed to use an inserted ID card and an optional PIN.

using Robust.Shared.Serialization;

namespace Content.Shared._Kestrel.Bank;

[Serializable, NetSerializable]
public enum KestrelAtmUiKey : byte
{
    Key,
}

/// <summary>
/// What the ATM screen shows.
/// </summary>
[Serializable, NetSerializable]
public sealed class KestrelAtmState(
    string? cardName,
    bool hasAccount,
    bool locked,
    bool hasPin,
    bool suspended,
    int balance,
    int deposit) : BoundUserInterfaceState
{
    /// <summary>Name on the inserted ID, or null if no card is inserted.</summary>
    public readonly string? CardName = cardName;

    /// <summary>False if the card isn't linked to a saved character's account.</summary>
    public readonly bool HasAccount = hasAccount;

    /// <summary>True until the right PIN is entered (only for accounts with a PIN).</summary>
    public readonly bool Locked = locked;

    public readonly bool HasPin = hasPin;

    /// <summary>Suspended by command: no withdrawals or deposits.</summary>
    public readonly bool Suspended = suspended;

    /// <summary>Hidden (0) while locked. Can be negative: unpaid fines are debt.</summary>
    public readonly int Balance = balance;

    /// <summary>Cash in the deposit slot: 0 empty, -1 not valid currency.</summary>
    public readonly int Deposit = deposit;
}

[Serializable, NetSerializable]
public sealed class KestrelAtmWithdrawMessage(int amount) : BoundUserInterfaceMessage
{
    public readonly int Amount = amount;
}

[Serializable, NetSerializable]
public sealed class KestrelAtmDepositMessage : BoundUserInterfaceMessage;

[Serializable, NetSerializable]
public sealed class KestrelAtmEjectIdMessage : BoundUserInterfaceMessage;

[Serializable, NetSerializable]
public sealed class KestrelAtmEnterPinMessage(string pin) : BoundUserInterfaceMessage
{
    public readonly string Pin = pin;
}

/// <summary>
/// Set a new PIN, or clear it with an empty string. Only while unlocked.
/// </summary>
[Serializable, NetSerializable]
public sealed class KestrelAtmSetPinMessage(string pin) : BoundUserInterfaceMessage
{
    public readonly string Pin = pin;
}

public static class KestrelBank
{
    public const int PinLength = 4;

    /// <summary>Wrong PINs before the ATM spits the card out.</summary>
    public const int MaxPinAttempts = 3;

    public static bool IsValidPin(string pin)
    {
        if (pin.Length != PinLength)
            return false;

        foreach (var c in pin)
        {
            if (c is < '0' or > '9')
                return false;
        }

        return true;
    }
}
