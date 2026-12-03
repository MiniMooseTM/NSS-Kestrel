// SPDX-License-Identifier: AGPL-3.0-or-later

using Robust.Shared.Audio;
using Robust.Shared.Serialization;

namespace Content.Shared._Kestrel.Paperwork;

/// <summary>
/// A machine that prints <see cref="KestrelFormPrototype"/> forms from its own paper stock.
/// Refill it by using blank paper (or paper sheets) on it.
/// </summary>
[RegisterComponent]
public sealed partial class KestrelFormPrinterComponent : Component
{
    /// <summary>Sheets of paper inside. Mapped and newly built printers start with this many.</summary>
    [DataField]
    public int Paper = 20;

    [DataField]
    public int MaxPaper = 50;

    /// <summary>Minimum time between prints, so the button can't be spammed.</summary>
    [DataField]
    public TimeSpan PrintCooldown = TimeSpan.FromSeconds(1.5);

    [ViewVariables]
    public TimeSpan NextPrint;

    [DataField]
    public SoundSpecifier PrintSound = new SoundPathSpecifier("/Audio/Machines/short_print_and_rip.ogg");

    [DataField]
    public SoundSpecifier ErrorSound = new SoundPathSpecifier("/Audio/Machines/custom_deny.ogg");
}

[Serializable, NetSerializable]
public enum KestrelFormPrinterUiKey : byte
{
    Key,
}

[Serializable, NetSerializable]
public sealed class KestrelFormPrinterState : BoundUserInterfaceState
{
    public readonly int Paper;
    public readonly int MaxPaper;
    public readonly bool Emagged;

    public KestrelFormPrinterState(int paper, int maxPaper, bool emagged)
    {
        Paper = paper;
        MaxPaper = maxPaper;
        Emagged = emagged;
    }
}

/// <summary>Print one copy of a form (by its prototype id).</summary>
[Serializable, NetSerializable]
public sealed class KestrelFormPrintMessage : BoundUserInterfaceMessage
{
    public readonly string FormId;

    public KestrelFormPrintMessage(string formId)
    {
        FormId = formId;
    }
}
