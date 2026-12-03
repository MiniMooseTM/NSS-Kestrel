// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared._Kestrel.Sentencing;
using Robust.Client.UserInterface;

namespace Content.Client._Kestrel.Sentencing;

/// <summary>
/// Connects the sentencing console window to the server: button presses become messages,
/// and state from the server (whose ID is inserted) updates the window.
/// </summary>
public sealed class KestrelSentencingConsoleBoundUserInterface : BoundUserInterface
{
    [ViewVariables]
    private KestrelSentencingConsoleWindow? _window;

    public KestrelSentencingConsoleBoundUserInterface(EntityUid owner, Enum uiKey) : base(owner, uiKey)
    {
    }

    protected override void Open()
    {
        base.Open();

        _window = this.CreateWindow<KestrelSentencingConsoleWindow>();
        _window.OnEjectId += () => SendMessage(new KestrelSentencingEjectIdMessage());
        _window.OnSentence += msg => SendMessage(msg);
        _window.OnExpunge += (id, reason) => SendMessage(new KestrelSentencingExpungeMessage(id, reason));
    }

    protected override void UpdateState(BoundUserInterfaceState state)
    {
        base.UpdateState(state);

        if (state is KestrelSentencingConsoleState cast)
            _window?.UpdateState(cast);
    }
}
