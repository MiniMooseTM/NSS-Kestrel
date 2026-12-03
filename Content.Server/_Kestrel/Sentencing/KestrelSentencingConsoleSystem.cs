// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using System.Text;
using Content.Server._Kestrel.Bank;
using Content.Server._Kestrel.Persistence;
using Content.Server.Administration.Logs;
using Content.Server.Cargo.Systems;
using Content.Server.CriminalRecords.Systems;
using Content.Server.DeviceLinking.Components;
using Content.Server.DeviceLinking.Systems;
using Content.Shared._Kestrel.Sentencing;
using Content.Shared.Access;
using Content.Shared.Access.Components;
using Content.Shared.Access.Systems;
using Content.Shared.Cargo.Components;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Database;
using Content.Shared.IdentityManagement;
using Content.Shared.Interaction;
using Content.Shared.Paper;
using Content.Shared.Popups;
using Content.Shared.Security;
using Content.Shared.Station;
using Content.Shared.StationRecords;
using Robust.Server.GameObjects;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Containers;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Utility;

namespace Content.Server._Kestrel.Sentencing;

/// <summary>
/// Runs the sentencing console and the printed incident reports.
/// </summary>
/// <remarks>
/// How a sentence flows:
/// 1. An officer inserts the suspect's ID card. The console reads the name and job from the card,
///    and the station record link the card carries (StationRecordKeyStorage).
/// 2. The officer ticks charges and picks a verdict in the window. The client only sends a request;
///    everything is checked again here: access, that the charges exist, and that the chosen
///    minutes/fine are inside the range the charges allow.
/// 3. The charges are added as one line to the criminal record's history, and a brig verdict sets
///    the record to Detained. This uses the existing CriminalRecordsSystem, so it shows up in the
///    normal criminal records console and the wanted list.
/// 4. An incident report is printed. Using it on a brig timer starts the sentence (see OnReportUsed).
/// A fine is charged to the prisoner's bank account straight away (it may go into debt) and paid
/// into the station's cargo budget. If the prisoner turns out to be an antagonist, the charge is
/// undone at round end along with the rest of their round's banking (KestrelBankSystem).
///
/// Persistence (KestrelPersistenceSystem): each sentence is also queued to be saved at round end,
/// so it follows the character into later rounds. The Records tab lists those saved convictions
/// for the inserted ID, and lets the Captain or Internal Affairs expunge Low severity ones.
///
/// Who can do what: the console's AccessReader lets Security, Internal Affairs and the Captain
/// open it. Passing sentence needs Security access; expunging needs Captain or Internal Affairs
/// access. Both are checked here on the server, whatever the window shows.
/// </remarks>
public sealed class KestrelSentencingConsoleSystem : EntitySystem
{
    [Dependency] private readonly AccessReaderSystem _access = default!;
    [Dependency] private readonly IAdminLogManager _adminLog = default!;
    [Dependency] private readonly KestrelBankSystem _bank = default!;
    [Dependency] private readonly CargoSystem _cargo = default!;
    [Dependency] private readonly SharedStationSystem _station = default!;
    [Dependency] private readonly KestrelPersistenceSystem _persistence = default!;
    [Dependency] private readonly SharedAudioSystem _audio = default!;
    [Dependency] private readonly CriminalRecordsSystem _criminalRecords = default!;
    [Dependency] private readonly ItemSlotsSystem _itemSlots = default!;
    [Dependency] private readonly PaperSystem _paper = default!;
    [Dependency] private readonly SharedPopupSystem _popup = default!;
    [Dependency] private readonly IPrototypeManager _proto = default!;
    [Dependency] private readonly SignalTimerSystem _signalTimer = default!;
    [Dependency] private readonly UserInterfaceSystem _ui = default!;

    private static readonly ProtoId<AccessLevelPrototype> SentenceAccess = "Security";

    /// <summary>Either of these can expunge Low severity convictions. Anything more is admin-only.</summary>
    private static readonly ProtoId<AccessLevelPrototype>[] ExpungeAccess = ["Captain", "IAA"];

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<KestrelSentencingConsoleComponent, ComponentStartup>(OnStartup);
        SubscribeLocalEvent<KestrelSentencingConsoleComponent, EntInsertedIntoContainerMessage>(OnSlotChanged);
        SubscribeLocalEvent<KestrelSentencingConsoleComponent, EntRemovedFromContainerMessage>(OnSlotChanged);
        SubscribeLocalEvent<KestrelSentencingConsoleComponent, KestrelSentencingEjectIdMessage>(OnEject);
        SubscribeLocalEvent<KestrelSentencingConsoleComponent, KestrelSentencingSentenceMessage>(OnSentence);
        SubscribeLocalEvent<KestrelSentencingConsoleComponent, KestrelSentencingExpungeMessage>(OnExpunge);

        SubscribeLocalEvent<KestrelSentencingReportComponent, AfterInteractEvent>(OnReportUsed);
    }

    private void OnStartup(Entity<KestrelSentencingConsoleComponent> ent, ref ComponentStartup args)
    {
        UpdateUi(ent);
    }

    private void OnSlotChanged(EntityUid uid, KestrelSentencingConsoleComponent comp, ContainerModifiedMessage args)
    {
        if (args.Container.ID != comp.IdSlot)
            return;

        RefreshPriors((uid, comp));
        UpdateUi((uid, comp));
    }

    private void OnEject(Entity<KestrelSentencingConsoleComponent> ent, ref KestrelSentencingEjectIdMessage args)
    {
        if (!_itemSlots.TryGetSlot(ent, ent.Comp.IdSlot, out var slot))
            return;

        _itemSlots.TryEjectToHands(ent, slot, args.Actor);
    }

    /// <summary>
    /// The inserted ID card, if any.
    /// </summary>
    private bool TryGetSuspectId(Entity<KestrelSentencingConsoleComponent> ent, out Entity<IdCardComponent> id)
    {
        id = default;
        if (_itemSlots.GetItemOrNull(ent, ent.Comp.IdSlot) is not { } card
            || !TryComp<IdCardComponent>(card, out var idComp))
            return false;

        id = (card, idComp);
        return true;
    }

    private StationRecordKey? GetRecordKey(EntityUid card)
    {
        return CompOrNull<StationRecordKeyStorageComponent>(card)?.Key;
    }

    private void UpdateUi(Entity<KestrelSentencingConsoleComponent> ent)
    {
        KestrelSentencingConsoleState state;
        if (TryGetSuspectId(ent, out var id))
        {
            state = new KestrelSentencingConsoleState(
                id.Comp.FullName ?? Loc.GetString("kestrel-sentencing-unknown-name"),
                id.Comp.LocalizedJobTitle,
                GetRecordKey(id) != null,
                ent.Comp.PriorsStatus,
                ent.Comp.Priors);
        }
        else
        {
            state = new KestrelSentencingConsoleState(null, null, false, KestrelPriorsStatus.NoCharacter, new());
        }

        _ui.SetUiState(ent.Owner, KestrelSentencingConsoleUiKey.Key, state);
    }

    private void OnSentence(Entity<KestrelSentencingConsoleComponent> ent, ref KestrelSentencingSentenceMessage args)
    {
        var user = args.Actor;

        // Internal Affairs can open the console too (for the Records tab), so check for Security
        // access specifically. A message could also be forged, which this catches as well.
        if (!HasAnyAccess(user, SentenceAccess))
        {
            _popup.PopupEntity(Loc.GetString("kestrel-sentencing-no-access"), ent, user);
            return;
        }

        if (!TryGetSuspectId(ent, out var id))
        {
            _popup.PopupEntity(Loc.GetString("kestrel-sentencing-no-id"), ent, user);
            return;
        }

        // Resolve the charges, ignoring duplicates and unknown ids.
        var charges = new List<KestrelRegulationPrototype>();
        foreach (var protoId in args.Charges.Distinct())
        {
            if (_proto.TryIndex(protoId, out var regulation))
                charges.Add(regulation);
        }

        if (charges.Count == 0)
        {
            _popup.PopupEntity(Loc.GetString("kestrel-sentencing-no-charges"), ent, user);
            return;
        }

        charges.Sort((a, b) => string.CompareOrdinal(a.Code, b.Code));
        var totals = KestrelSentencing.Calculate(charges);

        // Check the chosen sentence is inside what the charges allow.
        var minutes = 0;
        var holdUntilTransfer = false;
        var fine = 0;
        switch (args.Verdict)
        {
            case KestrelSentencingVerdict.Brig:
                holdUntilTransfer = args.HoldUntilTransfer && totals.AllowsHoldUntilTransfer;
                if (!holdUntilTransfer)
                {
                    minutes = args.Minutes;
                    if (minutes < totals.MinMinutes || minutes > Math.Min(totals.MaxMinutes, KestrelSentencing.HoldUntilTransferMinutes - 1))
                    {
                        _popup.PopupEntity(Loc.GetString("kestrel-sentencing-bad-minutes"), ent, user);
                        return;
                    }
                }
                break;

            case KestrelSentencingVerdict.Fine:
                fine = args.Fine;
                if (!totals.CanFine || fine < totals.MinFine || fine > totals.MaxFine)
                {
                    _popup.PopupEntity(Loc.GetString("kestrel-sentencing-bad-fine"), ent, user);
                    return;
                }
                break;
        }

        var notes = args.Notes.Trim();
        if (notes.Length > KestrelSentencing.MaxNotesLength)
            notes = notes[..KestrelSentencing.MaxNotesLength];

        var prisoner = id.Comp.FullName ?? Loc.GetString("kestrel-sentencing-unknown-name");
        var officer = GetName(ent, user);
        var sentenceText = SentenceText(args.Verdict, minutes, holdUntilTransfer, fine);
        var chargeList = string.Join(", ", charges.Select(c => $"{c.Code} {c.Name}"));

        // Criminal record: one history line, and Detained for a brig sentence.
        var recorded = false;
        if (GetRecordKey(id) is { } key)
        {
            var line = Loc.GetString("kestrel-sentencing-history-line",
                ("charges", chargeList),
                ("sentence", sentenceText),
                ("felony", totals.Felony ? "yes" : "no"));
            recorded = _criminalRecords.TryAddHistory(key, line, officer);

            // Saved at round end so it follows the character, unless they turn out to be an antagonist.
            _persistence.QueueConviction(key, chargeList, totals.Severity, sentenceText, totals.Felony, officer, notes);

            if (args.Verdict == KestrelSentencingVerdict.Brig)
            {
                _criminalRecords.TryChangeStatus(key, SecurityStatus.Detained, null, officer);
            }
        }

        // Fine: charged to their account, paid into the station's cargo budget.
        var fineCharged = false;
        if (args.Verdict == KestrelSentencingVerdict.Fine)
        {
            // By the ID card, so temporary accounts (opened at the bank console) are fined too.
            fineCharged = _bank.TryChargeFine(id.Owner, fine,
                Loc.GetString("kestrel-sentencing-fine-ledger", ("charges", chargeList)));

            if (fineCharged
                && _station.GetOwningStation(ent.Owner) is { } station
                && TryComp<StationBankAccountComponent>(station, out var stationBank))
            {
                _cargo.UpdateBankAccount((station, stationBank), fine, stationBank.PrimaryAccount);
            }
        }

        // Print the incident report.
        var report = Spawn(ent.Comp.ReportPrototype, Transform(ent).Coordinates);
        var reportText = BuildReport(prisoner, id.Comp.LocalizedJobTitle, officer, charges, totals, sentenceText, notes);
        if (args.Verdict == KestrelSentencingVerdict.Fine)
            reportText += "\n" + Loc.GetString(fineCharged ? "kestrel-sentencing-report-fine-charged" : "kestrel-sentencing-report-fine-not-charged");
        _paper.SetContent(report, reportText);
        var reportComp = EnsureComp<KestrelSentencingReportComponent>(report);
        reportComp.Prisoner = prisoner;
        reportComp.Minutes = args.Verdict == KestrelSentencingVerdict.Brig ? minutes : 0;
        reportComp.HoldUntilTransfer = holdUntilTransfer;
        _audio.PlayPvs(ent.Comp.PrintSound, ent);

        _popup.PopupEntity(Loc.GetString(recorded ? "kestrel-sentencing-done" : "kestrel-sentencing-done-no-record"), ent, user);

        _adminLog.Add(LogType.Action, LogImpact.Medium,
            $"{ToPrettyString(user):player} sentenced {prisoner} at {ToPrettyString(ent):entity}: {chargeList}; {sentenceText}");
    }

    private string SentenceText(KestrelSentencingVerdict verdict, int minutes, bool holdUntilTransfer, int fine)
    {
        if (verdict == KestrelSentencingVerdict.Fine)
            return Loc.GetString("kestrel-sentencing-sentence-fine", ("fine", fine));

        return holdUntilTransfer
            ? Loc.GetString("kestrel-sentencing-sentence-hut")
            : Loc.GetString("kestrel-sentencing-sentence-brig", ("minutes", minutes));
    }

    /// <summary>
    /// Name and job of whoever pressed the button, from their ID, like the communications console uses.
    /// </summary>
    private string GetName(EntityUid console, EntityUid user)
    {
        var ev = new TryGetIdentityShortInfoEvent(console, user);
        RaiseLocalEvent(ev);
        return ev.Title ?? Loc.GetString("kestrel-sentencing-unknown-name");
    }

    /// <summary>
    /// The printed report, in paper markup. Text players typed (notes) is escaped so it can't add markup.
    /// </summary>
    private string BuildReport(
        string prisoner,
        string? job,
        string officer,
        List<KestrelRegulationPrototype> charges,
        KestrelSentenceTotals totals,
        string sentenceText,
        string notes)
    {
        var sb = new StringBuilder();
        sb.AppendLine(Loc.GetString("kestrel-sentencing-report-header"));
        sb.AppendLine("──────────────────────────────");
        sb.AppendLine(Loc.GetString("kestrel-sentencing-report-prisoner",
            ("name", FormattedMessage.EscapeText(prisoner)),
            ("job", FormattedMessage.EscapeText(job ?? "-"))));
        sb.AppendLine(Loc.GetString("kestrel-sentencing-report-officer", ("name", FormattedMessage.EscapeText(officer))));
        sb.AppendLine();
        sb.AppendLine(Loc.GetString("kestrel-sentencing-report-charges"));
        foreach (var charge in charges)
        {
            sb.AppendLine($"[bold]{charge.Code} {FormattedMessage.EscapeText(charge.Name)}[/bold]");
            sb.AppendLine($"  {FormattedMessage.EscapeText(charge.Description)}");
        }

        sb.AppendLine();
        sb.AppendLine(Loc.GetString("kestrel-sentencing-report-sentence", ("sentence", sentenceText)));
        sb.AppendLine(Loc.GetString(totals.Felony ? "kestrel-sentencing-report-felony" : "kestrel-sentencing-report-misdemeanor"));

        if (notes.Length > 0)
        {
            sb.AppendLine();
            sb.AppendLine(Loc.GetString("kestrel-sentencing-report-notes"));
            sb.AppendLine(FormattedMessage.EscapeText(notes));
        }

        return sb.ToString();
    }

    private bool HasAnyAccess(EntityUid user, params ProtoId<AccessLevelPrototype>[] wanted)
    {
        var tags = _access.FindAccessTags(user);
        return wanted.Any(tags.Contains);
    }

    /// <summary>
    /// Loads the saved convictions of whoever's ID is inserted, for the Records tab.
    /// </summary>
    private void RefreshPriors(Entity<KestrelSentencingConsoleComponent> ent)
    {
        var comp = ent.Comp;
        var request = ++comp.PriorsRequest;
        comp.Priors = new();
        comp.PriorsProfileId = null;
        comp.PriorsStatus = KestrelPriorsStatus.NoCharacter;

        if (!TryGetSuspectId(ent, out var id)
            || GetRecordKey(id) is not { } key
            || !_persistence.TryGetProfileId(key, out var profileId))
            return;

        comp.PriorsProfileId = profileId;
        comp.PriorsStatus = KestrelPriorsStatus.Loading;

        _persistence.LoadConvictions(profileId, false, list =>
        {
            // The console may be gone, or another ID inserted, by the time this arrives.
            if (TerminatingOrDeleted(ent) || comp.PriorsRequest != request)
                return;

            comp.Priors = list.Select(c => new KestrelPriorEntry(
                c.Id,
                c.RoundId,
                c.DateUtc.ToString("yyyy-MM-dd"),
                c.Charges,
                c.Sentence,
                c.Felony,
                (KestrelRegulationSeverity) c.Severity,
                c.Officer,
                c.Notes)).ToList();
            comp.PriorsStatus = KestrelPriorsStatus.Loaded;
            UpdateUi(ent);
        });
    }

    /// <summary>
    /// Records tab: expunge a saved conviction. Captain or Internal Affairs, Low severity only.
    /// Medium and High are admin-only (the kestrelexpunge command).
    /// </summary>
    private void OnExpunge(Entity<KestrelSentencingConsoleComponent> ent, ref KestrelSentencingExpungeMessage args)
    {
        var user = args.Actor;

        if (!HasAnyAccess(user, ExpungeAccess))
        {
            _popup.PopupEntity(Loc.GetString("kestrel-sentencing-expunge-no-access"), ent, user);
            return;
        }

        // Only convictions currently listed for the inserted ID, so a forged message can't reach
        // someone else's record.
        // (Copied out first: a lambda can't read a "ref" parameter like args.)
        var convictionId = args.ConvictionId;
        var prior = ent.Comp.Priors.FirstOrDefault(p => p.Id == convictionId);
        if (prior == null)
            return;

        if (prior.Severity != KestrelRegulationSeverity.Low)
        {
            _popup.PopupEntity(Loc.GetString("kestrel-sentencing-expunge-too-severe"), ent, user);
            return;
        }

        var reason = args.Reason.Trim();
        if (reason.Length == 0)
        {
            _popup.PopupEntity(Loc.GetString("kestrel-sentencing-expunge-no-reason"), ent, user);
            return;
        }

        if (reason.Length > KestrelSentencing.MaxExpungeReasonLength)
            reason = reason[..KestrelSentencing.MaxExpungeReasonLength];

        // Audit: the character who did it, and the player behind them.
        var actor = $"{GetName(ent, user)} ({(TryComp<ActorComponent>(user, out var actorComp) ? actorComp.PlayerSession.Name : "no player")})";

        _persistence.Expunge(prior.Id, actor, reason, ok =>
        {
            if (TerminatingOrDeleted(ent))
                return;

            if (ok)
            {
                _popup.PopupEntity(Loc.GetString("kestrel-sentencing-expunge-done"), ent, user);
                _adminLog.Add(LogType.Action, LogImpact.Medium,
                    $"{ToPrettyString(user):player} expunged Kestrel conviction {prior.Id} ({prior.Charges}) at {ToPrettyString(ent):entity}: {reason}");
            }

            RefreshPriors(ent);
            UpdateUi(ent);
        });
    }

    /// <summary>
    /// Using a printed report on a brig timer sets the timer to the sentence and starts it.
    /// </summary>
    private void OnReportUsed(Entity<KestrelSentencingReportComponent> ent, ref AfterInteractEvent args)
    {
        if (args.Handled || !args.CanReach || args.Target is not { } target
            || !TryComp<SignalTimerComponent>(target, out var timer))
            return;

        args.Handled = true;
        var user = args.User;

        // Same rule as pressing the timer's own buttons: the brig timer needs Security access.
        if (!_access.IsAllowed(user, target))
        {
            _popup.PopupEntity(Loc.GetString("kestrel-sentencing-no-access"), target, user);
            return;
        }

        if (ent.Comp.Applied)
        {
            _popup.PopupEntity(Loc.GetString("kestrel-sentencing-report-used"), target, user);
            return;
        }

        if (ent.Comp.HoldUntilTransfer)
        {
            _popup.PopupEntity(Loc.GetString("kestrel-sentencing-report-hut"), target, user);
            return;
        }

        if (ent.Comp.Minutes <= 0)
        {
            _popup.PopupEntity(Loc.GetString("kestrel-sentencing-report-no-time"), target, user);
            return;
        }

        if (HasComp<ActiveSignalTimerComponent>(target))
        {
            _popup.PopupEntity(Loc.GetString("kestrel-sentencing-timer-busy"), target, user);
            return;
        }

        timer.Delay = Math.Min(ent.Comp.Minutes * 60, timer.MaxDuration);
        _signalTimer.OnStartTimer(target, timer);
        ent.Comp.Applied = true;

        _popup.PopupEntity(Loc.GetString("kestrel-sentencing-timer-set",
            ("minutes", ent.Comp.Minutes),
            ("name", ent.Comp.Prisoner)), target, user);

        _adminLog.Add(LogType.Action, LogImpact.Low,
            $"{ToPrettyString(user):player} started {ToPrettyString(target):entity} for {ent.Comp.Minutes} minutes ({ent.Comp.Prisoner})");
    }
}
