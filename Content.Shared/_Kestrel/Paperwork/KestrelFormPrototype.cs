// SPDX-License-Identifier: AGPL-3.0-or-later

using Robust.Shared.Prototypes;

namespace Content.Shared._Kestrel.Paperwork;

/// <summary>
/// One printable form for the document printer. Aurora-style: everything about a form is in one
/// YAML entry (Resources/Prototypes/_Kestrel/Paperwork/Forms/).
/// </summary>
/// <example>
/// - type: kestrelForm
///   id: IAAInjunction
///   code: IAA-02
///   name: Injunction
///   department: Internal Affairs
///   info: Orders a crew member to stop an action pending review.
///   text: |
///     [head=3]INJUNCTION[/head]
///     Issued to: [form]
/// </example>
[Prototype("kestrelForm")]
public sealed partial class KestrelFormPrototype : IPrototype
{
    [IdDataField]
    public string ID { get; private set; } = default!;

    /// <summary>Short reference shown in the list and on the paper's name, e.g. "IAA-02".</summary>
    [DataField(required: true)]
    public string Code = string.Empty;

    /// <summary>The form's title. Printed papers are named "Code Name".</summary>
    [DataField(required: true)]
    public string Name = string.Empty;

    /// <summary>Which department it belongs to. The printer's filter lists every department used.</summary>
    [DataField(required: true)]
    public string Department = string.Empty;

    /// <summary>When to use the form. Shown by the "?" button.</summary>
    [DataField]
    public string Info = string.Empty;

    /// <summary>
    /// The paper's text, in paper markup. Write it as a YAML block (text: |) so spacing is kept
    /// exactly as typed. [form], [signature], [check] and [datetime] all work.
    /// </summary>
    [DataField(required: true)]
    public string Text = string.Empty;

    /// <summary>The paper it's printed on. Defaults to the NanoTrasen / Central Command paper.</summary>
    [DataField]
    public EntProtoId Paper = "KestrelPaperNTCC";

    /// <summary>Only listed on a printer that has been emagged.</summary>
    [DataField]
    public bool Emagged;
}
