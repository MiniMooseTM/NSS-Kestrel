// SPDX-License-Identifier: AGPL-3.0-or-later
// Kestrel: adapted from New Frontiers' BankATMComponent
// (Content.Shared/_NF/Bank/Components, AGPL-3.0, Copyright (c) 2024 New Frontiers Contributors).

using Content.Shared.Stacks;
using Robust.Shared.Audio;
using Robust.Shared.Prototypes;

namespace Content.Server._Kestrel.Bank;

/// <summary>
/// An ATM. Insert an ID card to reach the account of the character it belongs to; enter the PIN
/// if the account has one; withdraw cash, or put cash in the cash slot and deposit it.
/// </summary>
[RegisterComponent]
public sealed partial class KestrelAtmComponent : Component
{
    /// <summary>ItemSlots slot for the ID card (defined in the prototype).</summary>
    [DataField]
    public string IdSlot = "atm_id";

    /// <summary>ItemSlots slot for cash to deposit (defined in the prototype).</summary>
    [DataField]
    public string CashSlot = "atm_cash";

    /// <summary>The only currency accepted and paid out.</summary>
    [DataField]
    public ProtoId<StackPrototype> CashType = "Credit";

    /// <summary>Largest single withdrawal.</summary>
    [DataField]
    public int MaxWithdrawal = 100000;

    [DataField]
    public SoundSpecifier ErrorSound = new SoundPathSpecifier("/Audio/Effects/Cargo/buzz_sigh.ogg");

    [DataField]
    public SoundSpecifier ConfirmSound = new SoundPathSpecifier("/Audio/Effects/Cargo/ping.ogg");

    /// <summary>The right PIN was entered for the card now inserted. Reset when the card comes out.</summary>
    [ViewVariables]
    public bool Unlocked;

    /// <summary>Wrong PINs for the card now inserted.</summary>
    [ViewVariables]
    public int PinAttempts;
}
