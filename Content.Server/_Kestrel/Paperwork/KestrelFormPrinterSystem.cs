// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Server.Administration.Logs;
using Content.Server.Stack;
using Content.Shared._Kestrel.Paperwork;
using Content.Shared.Database;
using Content.Shared.Emag.Systems;
using Content.Shared.Examine;
using Content.Shared.Interaction;
using Content.Shared.Paper;
using Content.Shared.Popups;
using Content.Shared.Stacks;
using Robust.Server.GameObjects;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Server._Kestrel.Paperwork;

/// <summary>
/// Runs the document printer: refilling paper, and printing forms chosen in its window.
/// </summary>
/// <remarks>
/// The client only sends "print form X". Everything is checked here: the form exists, it's allowed
/// on this printer (emag-only forms), there's paper, and the cooldown has passed.
/// </remarks>
public sealed class KestrelFormPrinterSystem : EntitySystem
{
    [Dependency] private readonly IAdminLogManager _adminLog = default!;
    [Dependency] private readonly SharedAudioSystem _audio = default!;
    [Dependency] private readonly EmagSystem _emag = default!;
    [Dependency] private readonly MetaDataSystem _meta = default!;
    [Dependency] private readonly PaperSystem _paper = default!;
    [Dependency] private readonly SharedPopupSystem _popup = default!;
    [Dependency] private readonly IPrototypeManager _proto = default!;
    [Dependency] private readonly StackSystem _stack = default!;
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly UserInterfaceSystem _ui = default!;

    /// <summary>Stack type of paper sheets (SheetPaper).</summary>
    private static readonly ProtoId<StackPrototype> PaperStackType = "Paper";

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<KestrelFormPrinterComponent, InteractUsingEvent>(OnInteractUsing);
        SubscribeLocalEvent<KestrelFormPrinterComponent, ExaminedEvent>(OnExamined);
        SubscribeLocalEvent<KestrelFormPrinterComponent, GotEmaggedEvent>(OnEmagged);
        SubscribeLocalEvent<KestrelFormPrinterComponent, BoundUIOpenedEvent>(OnUiOpened);
        SubscribeLocalEvent<KestrelFormPrinterComponent, KestrelFormPrintMessage>(OnPrint);
    }

    private void OnUiOpened(Entity<KestrelFormPrinterComponent> ent, ref BoundUIOpenedEvent args)
    {
        UpdateUi(ent);
    }

    private void UpdateUi(Entity<KestrelFormPrinterComponent> ent)
    {
        var state = new KestrelFormPrinterState(ent.Comp.Paper, ent.Comp.MaxPaper, IsEmagged(ent));
        _ui.SetUiState(ent.Owner, KestrelFormPrinterUiKey.Key, state);
    }

    private bool IsEmagged(EntityUid uid) => _emag.CheckFlag(uid, EmagType.Interaction);

    private void OnExamined(Entity<KestrelFormPrinterComponent> ent, ref ExaminedEvent args)
    {
        if (!args.IsInDetailsRange)
            return;

        args.PushMarkup(Loc.GetString("kestrel-form-printer-examine",
            ("paper", ent.Comp.Paper), ("max", ent.Comp.MaxPaper)));
    }

    /// <summary>Same as the lathe: an emag unlocks the emag-only forms.</summary>
    private void OnEmagged(Entity<KestrelFormPrinterComponent> ent, ref GotEmaggedEvent args)
    {
        if (!_emag.CompareFlag(args.Type, EmagType.Interaction))
            return;

        if (IsEmagged(ent))
            return;

        args.Handled = true;
    }

    /// <summary>Refill: blank paper adds one sheet; a stack of paper sheets adds as many as fit.</summary>
    private void OnInteractUsing(Entity<KestrelFormPrinterComponent> ent, ref InteractUsingEvent args)
    {
        if (args.Handled)
            return;

        var space = ent.Comp.MaxPaper - ent.Comp.Paper;

        if (TryComp<PaperComponent>(args.Used, out var paper))
        {
            args.Handled = true;

            // Don't eat someone's paperwork.
            if (!string.IsNullOrWhiteSpace(paper.Content) || paper.StampedBy.Count > 0)
            {
                _popup.PopupEntity(Loc.GetString("kestrel-form-printer-not-blank"), ent, args.User);
                return;
            }

            if (space <= 0)
            {
                _popup.PopupEntity(Loc.GetString("kestrel-form-printer-full"), ent, args.User);
                return;
            }

            QueueDel(args.Used);
            ent.Comp.Paper++;
            _popup.PopupEntity(Loc.GetString("kestrel-form-printer-loaded", ("amount", 1), ("paper", ent.Comp.Paper)), ent, args.User);
            UpdateUi(ent);
            return;
        }

        if (TryComp<StackComponent>(args.Used, out var stack) && stack.StackTypeId == PaperStackType)
        {
            args.Handled = true;

            if (space <= 0)
            {
                _popup.PopupEntity(Loc.GetString("kestrel-form-printer-full"), ent, args.User);
                return;
            }

            var amount = Math.Min(space, stack.Count);
            var left = stack.Count - amount;
            if (left > 0)
                _stack.SetCount((args.Used, stack), left);
            else
                QueueDel(args.Used);

            ent.Comp.Paper += amount;
            _popup.PopupEntity(Loc.GetString("kestrel-form-printer-loaded", ("amount", amount), ("paper", ent.Comp.Paper)), ent, args.User);
            UpdateUi(ent);
        }
    }

    private void OnPrint(Entity<KestrelFormPrinterComponent> ent, ref KestrelFormPrintMessage args)
    {
        if (_timing.CurTime < ent.Comp.NextPrint)
            return;

        if (!_proto.TryIndex<KestrelFormPrototype>(args.FormId, out var form)
            || form.Emagged && !IsEmagged(ent))
            return;

        if (ent.Comp.Paper <= 0)
        {
            _popup.PopupEntity(Loc.GetString("kestrel-form-printer-empty"), ent, args.Actor);
            _audio.PlayPvs(ent.Comp.ErrorSound, ent);
            return;
        }

        ent.Comp.NextPrint = _timing.CurTime + ent.Comp.PrintCooldown;
        ent.Comp.Paper--;

        var printed = Spawn(form.Paper, Transform(ent).Coordinates);
        _paper.SetContent(printed, form.Text);
        _meta.SetEntityName(printed, $"{form.Code} {form.Name}");

        _audio.PlayPvs(ent.Comp.PrintSound, ent);
        _adminLog.Add(LogType.Action, LogImpact.Low,
            $"{ToPrettyString(args.Actor):player} printed form {form.ID} ({form.Code} {form.Name}) from {ToPrettyString(ent):entity}");

        UpdateUi(ent);
    }
}
