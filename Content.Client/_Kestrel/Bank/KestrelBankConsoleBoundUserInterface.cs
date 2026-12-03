// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared._Kestrel.Bank;
using Robust.Client.UserInterface;

namespace Content.Client._Kestrel.Bank;

/// <summary>
/// Connects the bank administration console's window to the server.
/// </summary>
public sealed class KestrelBankConsoleBoundUserInterface : BoundUserInterface
{
    [ViewVariables]
    private KestrelBankConsoleWindow? _window;

    public KestrelBankConsoleBoundUserInterface(EntityUid owner, Enum uiKey) : base(owner, uiKey)
    {
    }

    protected override void Open()
    {
        base.Open();

        _window = this.CreateWindow<KestrelBankConsoleWindow>();
        _window.OnEject += () => SendMessage(new KestrelBankConsoleEjectMessage());
        _window.OnOpenAccount += () => SendMessage(new KestrelBankConsoleOpenAccountMessage());
        _window.OnTransfer += msg => SendMessage(msg);
        _window.OnSuspend += msg => SendMessage(msg);
    }

    protected override void UpdateState(BoundUserInterfaceState state)
    {
        base.UpdateState(state);

        if (state is KestrelBankConsoleState cast)
            _window?.UpdateState(cast);
    }
}
