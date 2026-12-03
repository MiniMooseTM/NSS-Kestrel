// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared._Kestrel.Paperwork;
using Robust.Client.UserInterface;

namespace Content.Client._Kestrel.Paperwork;

/// <summary>
/// Connects the document printer's window to the server.
/// </summary>
public sealed class KestrelFormPrinterBoundUserInterface : BoundUserInterface
{
    [ViewVariables]
    private KestrelFormPrinterWindow? _window;

    public KestrelFormPrinterBoundUserInterface(EntityUid owner, Enum uiKey) : base(owner, uiKey)
    {
    }

    protected override void Open()
    {
        base.Open();

        _window = this.CreateWindow<KestrelFormPrinterWindow>();
        _window.OnPrint += formId => SendMessage(new KestrelFormPrintMessage(formId));
    }

    protected override void UpdateState(BoundUserInterfaceState state)
    {
        base.UpdateState(state);

        if (state is KestrelFormPrinterState cast)
            _window?.UpdateState(cast);
    }
}
