// SPDX-License-Identifier: AGPL-3.0-or-later

using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;

namespace Content.Shared._Kestrel.Sentencing;

[Serializable, NetSerializable]
public enum KestrelSentencingConsoleUiKey : byte
{
    Key,
}

/// <summary>
/// The two guilty verdicts. Innocent needs no button: you just don't sentence.
/// </summary>
[Serializable, NetSerializable]
public enum KestrelSentencingVerdict : byte
{
    /// <summary>Brig time (or hold until transfer). Sets the record to Detained.</summary>
    Brig,

    /// <summary>A fine only, for charges that all allow one. Charged to the prisoner's bank account.</summary>
    Fine,
}

/// <summary>
/// Whether the Records tab has anything to show for the inserted ID.
/// </summary>
[Serializable, NetSerializable]
public enum KestrelPriorsStatus : byte
{
    /// <summary>No ID, or the ID isn't a saved character (random character, ghost role, no record).</summary>
    NoCharacter,
    Loading,
    Loaded,
}

/// <summary>
/// A conviction saved from an earlier round, as shown on the Records tab.
/// </summary>
[Serializable, NetSerializable]
public sealed class KestrelPriorEntry(
    long id,
    int roundId,
    string date,
    string charges,
    string sentence,
    bool felony,
    KestrelRegulationSeverity severity,
    string officer,
    string notes)
{
    public readonly long Id = id;
    public readonly int RoundId = roundId;
    public readonly string Date = date;
    public readonly string Charges = charges;
    public readonly string Sentence = sentence;
    public readonly bool Felony = felony;

    /// <summary>The most serious charge in it. Only Low ones can be expunged by Captain or Internal Affairs.</summary>
    public readonly KestrelRegulationSeverity Severity = severity;
    public readonly string Officer = officer;
    public readonly string Notes = notes;
}

/// <summary>
/// What the console shows: whose ID is inserted, and their saved convictions.
/// </summary>
[Serializable, NetSerializable]
public sealed class KestrelSentencingConsoleState(
    string? suspectName,
    string? suspectJob,
    bool hasRecord,
    KestrelPriorsStatus priorsStatus,
    List<KestrelPriorEntry> priors) : BoundUserInterfaceState
{
    /// <summary>Null when no ID card is inserted.</summary>
    public readonly string? SuspectName = suspectName;
    public readonly string? SuspectJob = suspectJob;

    /// <summary>False if the ID isn't linked to a station record (the sentence can't be written to records).</summary>
    public readonly bool HasRecord = hasRecord;

    public readonly KestrelPriorsStatus PriorsStatus = priorsStatus;
    public readonly List<KestrelPriorEntry> Priors = priors;
}

/// <summary>
/// Expunge one saved conviction. The server checks who is asking and how serious it is.
/// </summary>
[Serializable, NetSerializable]
public sealed class KestrelSentencingExpungeMessage(long convictionId, string reason) : BoundUserInterfaceMessage
{
    public readonly long ConvictionId = convictionId;
    public readonly string Reason = reason;
}

[Serializable, NetSerializable]
public sealed class KestrelSentencingEjectIdMessage : BoundUserInterfaceMessage;

/// <summary>
/// Sent when an officer presses a verdict button. The server re-checks everything in it.
/// </summary>
[Serializable, NetSerializable]
public sealed class KestrelSentencingSentenceMessage(
    List<ProtoId<KestrelRegulationPrototype>> charges,
    KestrelSentencingVerdict verdict,
    int minutes,
    bool holdUntilTransfer,
    int fine,
    string notes) : BoundUserInterfaceMessage
{
    public readonly List<ProtoId<KestrelRegulationPrototype>> Charges = charges;
    public readonly KestrelSentencingVerdict Verdict = verdict;
    public readonly int Minutes = minutes;
    public readonly bool HoldUntilTransfer = holdUntilTransfer;
    public readonly int Fine = fine;
    public readonly string Notes = notes;
}

/// <summary>
/// Combined limits for a set of charges, worked out the same way on the client (to show the
/// ranges) and on the server (to check what the officer chose).
/// </summary>
public readonly record struct KestrelSentenceTotals(
    int MinMinutes,
    int MaxMinutes,
    int MinFine,
    int MaxFine,
    bool CanFine,
    bool Felony,
    KestrelRegulationSeverity Severity)
{
    /// <summary>True if the combined maximum reaches "hold until transfer".</summary>
    public bool AllowsHoldUntilTransfer => MaxMinutes >= KestrelSentencing.HoldUntilTransferMinutes;
}

public static class KestrelSentencing
{
    /// <summary>
    /// Sentences of this many minutes or more mean "hold until transfer". Brig timers stop at 59:59.
    /// </summary>
    public const int HoldUntilTransferMinutes = 60;

    public const int MaxNotesLength = 400;

    public const int MaxExpungeReasonLength = 200;

    /// <summary>
    /// Adds up the charges, as Aurora does: minimums and maximums are summed and capped at
    /// hold-until-transfer. A fine is only possible if every charge allows one.
    /// </summary>
    public static KestrelSentenceTotals Calculate(IReadOnlyCollection<KestrelRegulationPrototype> charges)
    {
        int minMinutes = 0, maxMinutes = 0, minFine = 0, maxFine = 0;
        var canFine = charges.Count > 0;
        var felony = false;
        var severity = KestrelRegulationSeverity.Low;

        foreach (var charge in charges)
        {
            minMinutes += charge.MinBrigMinutes;
            maxMinutes += charge.MaxBrigMinutes;
            minFine += charge.MinFine;
            maxFine += charge.MaxFine;
            canFine &= charge.MaxFine > 0;
            felony |= charge.Felony;
            if (charge.Severity > severity)
                severity = charge.Severity;
        }

        return new KestrelSentenceTotals(
            Math.Min(minMinutes, HoldUntilTransferMinutes),
            Math.Min(maxMinutes, HoldUntilTransferMinutes),
            minFine,
            maxFine,
            canFine,
            felony,
            severity);
    }
}
