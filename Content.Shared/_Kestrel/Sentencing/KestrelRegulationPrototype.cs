// SPDX-License-Identifier: AGPL-3.0-or-later

using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;

namespace Content.Shared._Kestrel.Sentencing;

/// <summary>
/// One corporate regulation that can be charged at the sentencing console.
/// The list lives in YAML (Resources/Prototypes/_Kestrel/Sentencing/regulations.yml), so staff can
/// add, remove or re-balance regulations without touching code.
/// </summary>
/// <remarks>
/// Adapted from Aurorastation's law datums (code/modules/law). Brig times are in minutes.
/// A sentence of <see cref="KestrelSentencing.HoldUntilTransferMinutes"/> or more means
/// "hold until transfer", since brig timers can't run longer than 59:59.
/// </remarks>
[Prototype("kestrelRegulation")]
public sealed partial class KestrelRegulationPrototype : IPrototype
{
    [IdDataField]
    public string ID { get; private set; } = default!;

    /// <summary>
    /// The number shown to players, e.g. "CR-101".
    /// </summary>
    [DataField(required: true)]
    public string Code = string.Empty;

    [DataField(required: true)]
    public string Name = string.Empty;

    [DataField]
    public string Description = string.Empty;

    [DataField]
    public KestrelRegulationSeverity Severity = KestrelRegulationSeverity.Low;

    [DataField]
    public int MinBrigMinutes;

    [DataField]
    public int MaxBrigMinutes;

    /// <summary>
    /// Fine range in credits. A regulation with MaxFine 0 can't be settled with a fine.
    /// </summary>
    [DataField]
    public int MinFine;

    [DataField]
    public int MaxFine;

    /// <summary>
    /// Does a conviction count as a felony? (Medium and high severity, in Aurora's list.)
    /// </summary>
    [DataField]
    public bool Felony;
}

[Serializable, NetSerializable]
public enum KestrelRegulationSeverity : byte
{
    Low,
    Medium,
    High,
}
