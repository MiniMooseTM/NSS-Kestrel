// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared._Kestrel.Sentencing;
using Robust.Shared.Audio;
using Robust.Shared.Prototypes;

namespace Content.Server._Kestrel.Sentencing;

/// <summary>
/// A sentencing console: security insert the suspect's ID, tick the regulations broken, and pass
/// sentence. The console writes the charges to the suspect's criminal record and prints an
/// incident report, which can then be used on a brig timer to start the sentence.
/// </summary>
[RegisterComponent]
public sealed partial class KestrelSentencingConsoleComponent : Component
{
    /// <summary>
    /// The ItemSlots slot holding the suspect's ID card (defined in the console's prototype).
    /// </summary>
    [DataField]
    public string IdSlot = "suspect_id";

    /// <summary>
    /// What gets printed.
    /// </summary>
    [DataField]
    public EntProtoId ReportPrototype = "KestrelSentencingReport";

    [DataField]
    public SoundSpecifier PrintSound = new SoundPathSpecifier("/Audio/Machines/printer.ogg");

    // ---- Records tab (filled in by the server, not set in YAML) ----

    /// <summary>The saved character behind the inserted ID, if any.</summary>
    [ViewVariables]
    public int? PriorsProfileId;

    [ViewVariables]
    public KestrelPriorsStatus PriorsStatus = KestrelPriorsStatus.NoCharacter;

    [ViewVariables]
    public List<KestrelPriorEntry> Priors = new();

    /// <summary>
    /// Goes up every time a new load starts, so an older load that finishes late (after the ID
    /// was swapped) is thrown away instead of showing the wrong person's records.
    /// </summary>
    public int PriorsRequest;
}

/// <summary>
/// On a printed incident report. Using the report on a brig timer sets and starts the timer.
/// </summary>
[RegisterComponent]
public sealed partial class KestrelSentencingReportComponent : Component
{
    [DataField]
    public string Prisoner = string.Empty;

    [DataField]
    public int Minutes;

    [DataField]
    public bool HoldUntilTransfer;

    /// <summary>
    /// A report can start a timer once, so one report can't be reused to keep resetting a cell.
    /// </summary>
    [DataField]
    public bool Applied;
}
