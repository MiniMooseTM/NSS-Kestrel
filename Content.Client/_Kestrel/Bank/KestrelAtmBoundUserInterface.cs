// SPDX-License-Identifier: AGPL-3.0-or-later
// Kestrel: adapted from New Frontiers' BankATMMenuBoundUserInterface
// (Content.Client/_NF/Bank/BUI, AGPL-3.0, Copyright (c) 2024 New Frontiers Contributors).

using Content.Shared._Kestrel.Bank;
using Robust.Client.UserInterface;

namespace Content.Client._Kestrel.Bank;

/// <summary>
/// Connects the ATM window to the server.
/// </summary>
public sealed class KestrelAtmBoundUserInterface : BoundUserInterface
{
    [ViewVariables]
    private KestrelAtmWindow? _window;

    public KestrelAtmBoundUserInterface(EntityUid owner, Enum uiKey) : base(owner, uiKey)
    {
    }

    protected override void Open()
    {
        base.Open();

        _window = this.CreateWindow<KestrelAtmWindow>();
        _window.OnWithdraw += amount => SendMessage(new KestrelAtmWithdrawMessage(amount));
        _window.OnDeposit += () => SendMessage(new KestrelAtmDepositMessage());
        _window.OnEject += () => SendMessage(new KestrelAtmEjectIdMessage());
        _window.OnEnterPin += pin => SendMessage(new KestrelAtmEnterPinMessage(pin));
        _window.OnSetPin += pin => SendMessage(new KestrelAtmSetPinMessage(pin));
    }

    protected override void UpdateState(BoundUserInterfaceState state)
    {
        base.UpdateState(state);

        if (state is KestrelAtmState cast)
            _window?.UpdateState(cast);
    }
}
