// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared._Kestrel.Bank;
using Robust.Shared.Audio;

namespace Content.Server._Kestrel.Bank;

/// <summary>
/// The bank administration console. Captain, Head of Personnel and Internal Affairs insert
/// someone's ID card to see their account, open a temporary one, move funds, or suspend it.
/// </summary>
[RegisterComponent]
public sealed partial class KestrelBankConsoleComponent : Component
{
    /// <summary>ItemSlots slot for the ID card (defined in the prototype).</summary>
    [DataField]
    public string IdSlot = "bank_id";

    [DataField]
    public SoundSpecifier ErrorSound = new SoundPathSpecifier("/Audio/Effects/Cargo/buzz_sigh.ogg");

    [DataField]
    public SoundSpecifier ConfirmSound = new SoundPathSpecifier("/Audio/Effects/Cargo/ping.ogg");

    // ---- Filled in by the server ----

    [ViewVariables]
    public List<KestrelBankHistoryEntry> History = new();

    [ViewVariables]
    public bool HistoryLoading;

    /// <summary>Goes up with every history load, so a late one for a previous card is ignored.</summary>
    public int HistoryRequest;
}
