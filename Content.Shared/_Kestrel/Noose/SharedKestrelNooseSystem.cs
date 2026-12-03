// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared.Body.Part;
using Content.Shared.Body.Systems;
using Content.Shared.Buckle.Components;
using Content.Shared.DoAfter;
using Content.Shared.DragDrop;
using Content.Shared.IdentityManagement;
using Content.Shared.Interaction;
using Content.Shared.Popups;
using Content.Shared.Stacks;
using Content.Shared.Tools.Systems;
using Content.Shared.Verbs;
using Content.Shared.Whitelist;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Shared._Kestrel.Noose;

/// <summary>
/// The predicted half of the noose: the "Make noose" verb on cable coils, the tie rules (head, same tile,
/// something to stand on), turning every buckle attempt into a tie do-after, turning unbuckling into a
/// struggle (victim) or untie (others), the "Kick away the support" verb, and starting the cut.
/// Damage, kicking, sounds, flavour text and do-after results are in the server system.
/// </summary>
public abstract class SharedKestrelNooseSystem : EntitySystem
{
    public static readonly EntProtoId NoosePrototype = "KestrelNoose";

    [Dependency] protected readonly IGameTiming Timing = default!;
    [Dependency] protected readonly IPrototypeManager Proto = default!;
    [Dependency] protected readonly SharedPopupSystem Popup = default!;
    [Dependency] protected readonly SharedTransformSystem Xform = default!;
    [Dependency] private readonly EntityLookupSystem _lookup = default!;
    [Dependency] private readonly EntityWhitelistSystem _whitelist = default!;
    [Dependency] private readonly SharedDoAfterSystem _doAfter = default!;
    [Dependency] private readonly SharedToolSystem _tool = default!;
    [Dependency] private readonly SharedBodySystem _body = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<KestrelNooseComponent, StrapAttemptEvent>(OnStrapAttempt);
        SubscribeLocalEvent<KestrelNooseComponent, DragDropTargetEvent>(OnDragDrop);
        SubscribeLocalEvent<KestrelNooseComponent, UnstrapAttemptEvent>(OnUnstrapAttempt);
        SubscribeLocalEvent<KestrelNooseComponent, UnstrappedEvent>(OnUnstrapped);
        SubscribeLocalEvent<KestrelNooseComponent, InteractUsingEvent>(OnInteractUsing);
        SubscribeLocalEvent<KestrelNooseComponent, GetVerbsEvent<AlternativeVerb>>(OnNooseVerbs);
        SubscribeLocalEvent<StackComponent, GetVerbsEvent<Verb>>(OnCableVerbs);
    }

    #region Helpers

    /// <summary>The noose prototype's settings, used by the "Make noose" verb.</summary>
    protected KestrelNooseComponent? GetSettings()
    {
        return Proto.Index(NoosePrototype).TryGetComponent<KestrelNooseComponent>(out var comp, EntityManager.ComponentFactory)
            ? comp
            : null;
    }

    /// <summary>
    /// Finds a chair, bed, table or toilet (per the whitelist) under <paramref name="around"/>, or null.
    /// Nooses and anything buckled to one don't count.
    /// </summary>
    protected EntityUid? FindSupport(EntityUid around, KestrelNooseComponent settings)
    {
        foreach (var other in _lookup.GetEntitiesInRange(around, settings.SupportRange))
        {
            if (other == around || HasComp<KestrelNooseComponent>(other))
                continue;

            if (TryComp<BuckleComponent>(other, out var buckle) && HasComp<KestrelNooseComponent>(buckle.BuckledTo))
                continue;

            if (_whitelist.IsWhitelistPass(settings.SupportWhitelist, other))
                return other;
        }

        return null;
    }

    protected bool SameTile(EntityUid a, EntityUid b)
    {
        return Transform(a).GridUid == Transform(b).GridUid
               && Xform.GetGridOrMapTilePosition(a) == Xform.GetGridOrMapTilePosition(b);
    }

    /// <summary>Aurora's rules plus Kestrel's: a head, standing under the noose, and something to stand on.</summary>
    private bool CanTie(Entity<KestrelNooseComponent> noose, EntityUid victim, EntityUid? user, bool popup)
    {
        string? reason = null;
        if (!_body.BodyHasPartType(victim, BodyPartType.Head))
            reason = "kestrel-noose-no-head";
        else if (!SameTile(victim, noose))
            reason = "kestrel-noose-not-under";
        else if (!noose.Comp.Hanging && FindSupport(noose, noose.Comp) == null)
            reason = "kestrel-noose-no-support";

        if (reason == null)
            return true;

        if (popup && user != null)
            Popup.PopupClient(Loc.GetString(reason), noose, user.Value);
        return false;
    }

    private void StartTie(Entity<KestrelNooseComponent> noose, EntityUid victim, EntityUid user)
    {
        var self = user == victim;
        var time = self ? noose.Comp.TieSelfTime : noose.Comp.TieOtherTime;
        if (!StartDoAfter(user, noose, time, new KestrelNooseTieDoAfterEvent(), victim, null, needHand: true, breakOnDamage: true))
            return;

        if (self)
            Popup.PopupPredicted(Loc.GetString("kestrel-noose-tie-start-self"),
                Loc.GetString("kestrel-noose-tie-start-self-others", ("user", Identity.Entity(user, EntityManager))),
                user, user, PopupType.SmallCaution);
        else
            Popup.PopupPredicted(Loc.GetString("kestrel-noose-tie-start-user", ("victim", Identity.Entity(victim, EntityManager))),
                Loc.GetString("kestrel-noose-tie-start-others",
                    ("user", Identity.Entity(user, EntityManager)), ("victim", Identity.Entity(victim, EntityManager))),
                victim, user, PopupType.MediumCaution);
    }

    private bool StartDoAfter(EntityUid user, EntityUid noose, TimeSpan delay, DoAfterEvent ev,
        EntityUid target, EntityUid? used, bool needHand, bool breakOnDamage)
    {
        var doAfter = new DoAfterArgs(EntityManager, user, delay, ev, noose, target: target, used: used)
        {
            BreakOnMove = true,
            BreakOnDamage = breakOnDamage,
            NeedHand = needHand,
            BlockDuplicate = true,
            CancelDuplicate = false, // clicking again shouldn't cancel the one already running
            DuplicateCondition = DuplicateConditions.SameEvent,
        };

        return _doAfter.TryStartDoAfter(doAfter);
    }

    #endregion

    #region Making a noose

    private void OnCableVerbs(Entity<StackComponent> ent, ref GetVerbsEvent<Verb> args)
    {
        if (!args.CanAccess || !args.CanInteract || args.Hands == null)
            return;

        // Like Aurora's "set src in usr": the cable has to be on you.
        if (Transform(ent).ParentUid != args.User)
            return;

        if (GetSettings() is not { } settings || !settings.CableColors.ContainsKey(ent.Comp.StackTypeId))
            return;

        var user = args.User; // args is a ref parameter, so the lambda can't capture it
        var cable = ent.Owner;
        args.Verbs.Add(new Verb
        {
            Text = Loc.GetString("kestrel-noose-verb-make"),
            Act = () => TryStartMaking(user, cable),
        });
    }

    private void TryStartMaking(EntityUid user, EntityUid cable)
    {
        if (GetSettings() is not { } settings || !TryComp<StackComponent>(cable, out var stack))
            return;

        if (FindSupport(user, settings) == null)
        {
            Popup.PopupClient(Loc.GetString("kestrel-noose-make-no-support"), user, user, PopupType.SmallCaution);
            return;
        }

        if (stack.Count < settings.CableCost)
        {
            Popup.PopupClient(Loc.GetString("kestrel-noose-make-not-enough", ("amount", settings.CableCost)), user, user, PopupType.SmallCaution);
            return;
        }

        var doAfter = new DoAfterArgs(EntityManager, user, settings.BuildTime, new KestrelNooseMakeDoAfterEvent(), cable, used: cable)
        {
            BreakOnMove = true,
            BreakOnDamage = true,
            NeedHand = true,
        };

        if (_doAfter.TryStartDoAfter(doAfter))
            Popup.PopupPredicted(Loc.GetString("kestrel-noose-make-start-self"),
                Loc.GetString("kestrel-noose-make-start-others", ("user", Identity.Entity(user, EntityManager))), user, user, PopupType.SmallCaution);
    }

    #endregion

    #region Tying in

    /// <summary>
    /// Every buckle attempt goes through here. It's only let through once our tie do-after has finished
    /// (<see cref="KestrelNooseComponent.TieApproved"/>). Otherwise it's cancelled, and a real attempt
    /// (popup = true: clicking the noose, the Buckle verbs) starts the tie do-after instead. This also
    /// skips Goob's shortcut that buckles cuffed or crit targets instantly, because Goob's do-after never runs.
    /// </summary>
    private void OnStrapAttempt(Entity<KestrelNooseComponent> ent, ref StrapAttemptEvent args)
    {
        if (args.Cancelled)
            return;

        var victim = args.Buckle.Owner;
        if (!CanTie(ent, victim, args.User, args.Popup))
        {
            args.Cancelled = true;
            return;
        }

        if (ent.Comp.TieApproved.Contains(victim))
            return;

        args.Cancelled = true;
        if (args.Popup && args.User is { } user)
            StartTie(ent, victim, user);
    }

    /// <summary>
    /// Dragging someone (or yourself) onto the noose. Goob's own drag-drop handler gives up,
    /// because its silent buckle check is cancelled above.
    /// </summary>
    private void OnDragDrop(Entity<KestrelNooseComponent> ent, ref DragDropTargetEvent args)
    {
        if (args.Handled || !HasComp<BuckleComponent>(args.Dragged))
            return;

        args.Handled = true;
        if (TryComp<StrapComponent>(ent, out var strap) && strap.BuckledEntities.Count > 0)
            return;

        if (CanTie(ent, args.Dragged, args.User, true))
            StartTie(ent, args.Dragged, args.User);
    }

    private void OnUnstrapped(Entity<KestrelNooseComponent> ent, ref UnstrappedEvent args)
    {
        ent.Comp.Hanging = false;
        Dirty(ent);
    }

    #endregion

    #region Getting out, kicking, cutting

    /// <summary>
    /// Normal unbuckling is always blocked. A real attempt (popup = true, e.g. clicking the buckle alert,
    /// the victim or the noose) starts a struggle for the victim or an untie for anyone else.
    /// Verb listing asks with popup = false, so that only hides the normal unbuckle verb.
    /// </summary>
    private void OnUnstrapAttempt(Entity<KestrelNooseComponent> ent, ref UnstrapAttemptEvent args)
    {
        if (args.Cancelled)
            return;

        args.Cancelled = true;
        if (!args.Popup || args.User is not { } user)
            return;

        var victim = args.Buckle.Owner;
        if (user == victim)
        {
            if (StartDoAfter(user, ent, ent.Comp.StruggleTime, new KestrelNooseStruggleDoAfterEvent(), ent, null, needHand: false, breakOnDamage: false))
                Popup.PopupPredicted(Loc.GetString("kestrel-noose-struggle-start-self"),
                    Loc.GetString("kestrel-noose-struggle-start-others", ("victim", Identity.Entity(victim, EntityManager))), victim, user, PopupType.SmallCaution);
            return;
        }

        if (StartDoAfter(user, ent, ent.Comp.UntieTime, new KestrelNooseUntieDoAfterEvent(), victim, null, needHand: true, breakOnDamage: true))
            Popup.PopupPredicted(Loc.GetString("kestrel-noose-untie-start-self", ("victim", Identity.Entity(victim, EntityManager))),
                Loc.GetString("kestrel-noose-untie-start-others", ("user", Identity.Entity(user, EntityManager)), ("victim", Identity.Entity(victim, EntityManager))), victim, user);
    }

    private void OnNooseVerbs(Entity<KestrelNooseComponent> ent, ref GetVerbsEvent<AlternativeVerb> args)
    {
        if (!args.CanAccess || !args.CanInteract || ent.Comp.Hanging)
            return;

        if (!TryComp<StrapComponent>(ent, out var strap) || strap.BuckledEntities.Count == 0)
            return;

        if (FindSupport(ent, ent.Comp) == null)
            return;

        var user = args.User; // args is a ref parameter, so the lambda can't capture it
        var noose = ent;
        args.Verbs.Add(new AlternativeVerb
        {
            Text = Loc.GetString("kestrel-noose-verb-kick"),
            Act = () => KickSupport(noose, user),
            Priority = 2,
        });
    }

    /// <summary>Server-only: throws the support away and starts the hanging. No-op on the client.</summary>
    protected virtual void KickSupport(Entity<KestrelNooseComponent> ent, EntityUid user)
    {
    }

    private void OnInteractUsing(Entity<KestrelNooseComponent> ent, ref InteractUsingEvent args)
    {
        if (args.Handled || !_tool.HasQuality(args.Used, ent.Comp.CutQuality))
            return;

        args.Handled = true;
        StartDoAfter(args.User, ent, ent.Comp.CutTime, new KestrelNooseCutDoAfterEvent(), ent, args.Used, needHand: true, breakOnDamage: true);
    }

    #endregion
}
