// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using System.Numerics;
using Content.Server.Body.Components;
using Content.Server.Chat.Systems;
using Content.Server.Stack;
using Content.Shared._Kestrel.Noose;
using Content.Shared.Administration.Logs;
using Content.Shared.Buckle;
using Content.Shared.Buckle.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.Database;
using Content.Shared.IdentityManagement;
using Content.Shared.Interaction;
using Content.Shared.Mobs.Systems;
using Content.Shared.Physics;
using Content.Shared.Popups;
using Content.Shared.Speech.Muting;
using Content.Shared.Stacks;
using Content.Shared.StatusEffect;
using Content.Shared.Stunnable;
using Content.Shared.Throwing;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Map;
using Robust.Shared.Random;

namespace Content.Server._Kestrel.Noose;

public sealed class KestrelNooseSystem : SharedKestrelNooseSystem
{
    [Dependency] private readonly ISharedAdminLogManager _adminLog = default!;
    [Dependency] private readonly IRobustRandom _random = default!;
    [Dependency] private readonly SharedBuckleSystem _buckle = default!;
    [Dependency] private readonly DamageableSystem _damageable = default!;
    [Dependency] private readonly MobStateSystem _mobState = default!;
    [Dependency] private readonly SharedAudioSystem _audio = default!;
    [Dependency] private readonly StatusEffectsSystem _status = default!;
    [Dependency] private readonly ChatSystem _chat = default!;
    [Dependency] private readonly SharedStunSystem _stun = default!;
    [Dependency] private readonly StackSystem _stack = default!;
    [Dependency] private readonly ThrowingSystem _throwing = default!;
    [Dependency] private readonly SharedInteractionSystem _interaction = default!;

    private static readonly string[] FlavorAlive =
        { "kestrel-noose-flavor-legs", "kestrel-noose-flavor-hands", "kestrel-noose-flavor-sway" };

    private static readonly string[] FlavorDead =
        { "kestrel-noose-flavor-dead-sway", "kestrel-noose-flavor-dead-eyes" };

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<KestrelNooseComponent, StrappedEvent>(OnStrapped);
        SubscribeLocalEvent<KestrelNooseComponent, KestrelNooseTieDoAfterEvent>(OnTie);
        SubscribeLocalEvent<KestrelNooseComponent, KestrelNooseStruggleDoAfterEvent>(OnStruggle);
        SubscribeLocalEvent<KestrelNooseComponent, KestrelNooseUntieDoAfterEvent>(OnUntie);
        SubscribeLocalEvent<KestrelNooseComponent, KestrelNooseCutDoAfterEvent>(OnCut);
        SubscribeLocalEvent<StackComponent, KestrelNooseMakeDoAfterEvent>(OnMake);
    }

    /// <summary>Tie do-after finished: let this one buckle attempt through (see the shared OnStrapAttempt).</summary>
    private void OnTie(Entity<KestrelNooseComponent> ent, ref KestrelNooseTieDoAfterEvent args)
    {
        if (args.Cancelled || args.Handled || args.Target is not { } victim)
            return;

        args.Handled = true;
        ent.Comp.TieApproved.Add(victim);
        try
        {
            _buckle.TryBuckle(victim, args.User, ent, popup: true);
        }
        finally
        {
            ent.Comp.TieApproved.Remove(victim);
        }
    }

    /// <summary>Tied in, standing on the support: safe until it's gone.</summary>
    private void OnStrapped(Entity<KestrelNooseComponent> ent, ref StrappedEvent args)
    {
        var victim = args.Buckle.Owner;
        ent.Comp.Hanging = false;
        ent.Comp.NextTick = Timing.CurTime + ent.Comp.Interval;
        ent.Comp.Ticks = 0;
        Dirty(ent);

        _audio.PlayPvs(ent.Comp.IdleSound, ent);
        Popup.PopupEntity(Loc.GetString("kestrel-noose-tied", ("victim", Identity.Entity(victim, EntityManager))),
            victim, PopupType.MediumCaution);
        _adminLog.Add(LogType.Action, LogImpact.Medium,
            $"{ToPrettyString(victim):target} was tied into {ToPrettyString(ent.Owner):noose} (standing on a support)");
    }

    protected override void KickSupport(Entity<KestrelNooseComponent> ent, EntityUid user)
    {
        // Re-check everything on the server; the verb list may be stale.
        if (ent.Comp.Hanging || !TryComp<StrapComponent>(ent, out var strap) || strap.BuckledEntities.Count == 0)
            return;

        if (FindSupport(ent, ent.Comp) is not { } support)
            return;

        // Pick a random open direction, so it isn't kicked into a wall and left on the same tile.
        var origin = Xform.GetMapCoordinates(support);
        var angles = new List<float>();
        for (var i = 0; i < 8; i++)
            angles.Add(i * MathF.Tau / 8f);
        _random.Shuffle(angles);

        // Copy first: StrapComponent only lets other systems read BuckledEntities, not call methods on it (RA0002).
        var victims = strap.BuckledEntities.ToArray();
        Vector2? direction = null;
        foreach (var angle in angles)
        {
            var dir = new Angle(angle).ToVec() * ent.Comp.KickDistance;
            var target = new MapCoordinates(origin.Position + dir, origin.MapId);
            if (_interaction.InRangeUnobstructed(origin, target, ent.Comp.KickDistance + 0.5f, CollisionGroup.Impassable,
                    e => e == support || e == ent.Owner || victims.Contains(e)))
            {
                direction = dir;
                break;
            }
        }

        if (direction == null)
        {
            Popup.PopupEntity(Loc.GetString("kestrel-noose-kick-blocked"), user, user, PopupType.SmallCaution);
            return;
        }

        _throwing.TryThrow(support, direction.Value, ent.Comp.KickStrength, user,
            unanchor: ThrowingUnanchorStrength.Unanchorable);
        _audio.PlayPvs(ent.Comp.KickSound, ent);

        StartHanging(ent, strap, user);
    }

    private void StartHanging(Entity<KestrelNooseComponent> ent, StrapComponent strap, EntityUid? kicker)
    {
        ent.Comp.Hanging = true;
        ent.Comp.Ticks = 0;
        ent.Comp.NextTick = Timing.CurTime + ent.Comp.Interval;
        Dirty(ent);

        _audio.PlayPvs(ent.Comp.NoosedSound, ent);
        foreach (var victim in strap.BuckledEntities)
        {
            Popup.PopupEntity(Loc.GetString("kestrel-noose-drop", ("victim", Identity.Entity(victim, EntityManager))),
                victim, PopupType.LargeCaution);

            if (kicker is { } k)
                _adminLog.Add(LogType.Action, LogImpact.High,
                    $"{ToPrettyString(k):player} kicked the support out from under {ToPrettyString(victim):target}, hanging them from {ToPrettyString(ent.Owner):noose}");
            else
                _adminLog.Add(LogType.Action, LogImpact.High,
                    $"{ToPrettyString(victim):target} began hanging from {ToPrettyString(ent.Owner):noose} after its support was removed");
        }
    }

    private void StopHanging(Entity<KestrelNooseComponent> ent, StrapComponent strap)
    {
        ent.Comp.Hanging = false;
        Dirty(ent);

        foreach (var victim in strap.BuckledEntities)
        {
            Popup.PopupEntity(Loc.GetString("kestrel-noose-footing", ("victim", Identity.Entity(victim, EntityManager))),
                victim, PopupType.Medium);
            _adminLog.Add(LogType.Action, LogImpact.Medium,
                $"A support was put back under {ToPrettyString(victim):target} on {ToPrettyString(ent.Owner):noose}; no longer hanging");
        }
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var now = Timing.CurTime;
        var query = EntityQueryEnumerator<KestrelNooseComponent, StrapComponent>();
        while (query.MoveNext(out var uid, out var noose, out var strap))
        {
            if (strap.BuckledEntities.Count == 0 || now < noose.NextTick)
                continue;

            noose.NextTick = now + noose.Interval;

            // The support decides: gone (kicked, dragged off, destroyed) = hanging; put back = safe again.
            var supported = FindSupport(uid, noose) != null;
            if (!noose.Hanging)
            {
                if (!supported)
                    StartHanging((uid, noose), strap, null);
                continue;
            }

            if (supported)
            {
                StopHanging((uid, noose), strap);
                continue;
            }

            noose.Ticks = noose.Ticks % 4 + 1;

            foreach (var victim in strap.BuckledEntities.ToArray())
                HangTick((uid, noose), victim);
        }
    }

    private void HangTick(Entity<KestrelNooseComponent> ent, EntityUid victim)
    {
        // Aurora skips species that don't breathe; in SS14 that's anything without a respirator.
        if (!HasComp<RespiratorComponent>(victim))
            return;

        var dead = _mobState.IsDead(victim);

        // Every third tick: creak, and sometimes a line of flavour text.
        if (ent.Comp.Ticks == 3)
        {
            if (_random.Prob(ent.Comp.FlavorChance))
            {
                var line = _random.Pick(dead ? FlavorDead : FlavorAlive);
                Popup.PopupEntity(Loc.GetString(line, ("victim", Identity.Entity(victim, EntityManager))),
                    victim, PopupType.SmallCaution);
            }

            _audio.PlayPvs(ent.Comp.IdleSound, ent);
        }

        if (dead)
            return;

        _damageable.TryChangeDamage(victim, ent.Comp.Damage, interruptsDoAfters: false, origin: ent);
        _status.TryAddStatusEffect<MutedComponent>(victim, "Muted", ent.Comp.MuteTime, true);

        if (_random.Prob(ent.Comp.GaspChance))
            _chat.TryEmoteWithChat(victim, "Gasp", ignoreActionBlocker: true);
    }

    private void OnStruggle(Entity<KestrelNooseComponent> ent, ref KestrelNooseStruggleDoAfterEvent args)
    {
        if (args.Handled)
            return;

        args.Handled = true;
        if (args.Cancelled)
        {
            Popup.PopupEntity(Loc.GetString("kestrel-noose-struggle-fail"), args.User, args.User, PopupType.SmallCaution);
            return;
        }

        var wasHanging = ent.Comp.Hanging;
        _buckle.Unbuckle(args.User, args.User);
        if (wasHanging) // they drop to the floor; standing on the chair they just step off
            _stun.TryKnockdown(args.User, ent.Comp.StruggleKnockdown, true);
        Popup.PopupEntity(Loc.GetString("kestrel-noose-struggle-free", ("victim", Identity.Entity(args.User, EntityManager))),
            args.User, PopupType.Medium);
        _adminLog.Add(LogType.Action, LogImpact.Medium,
            $"{ToPrettyString(args.User):player} untied themselves from {ToPrettyString(ent.Owner):noose}");
    }

    private void OnUntie(Entity<KestrelNooseComponent> ent, ref KestrelNooseUntieDoAfterEvent args)
    {
        if (args.Cancelled || args.Handled || !TryComp<StrapComponent>(ent, out var strap))
            return;

        args.Handled = true;
        foreach (var victim in strap.BuckledEntities.ToArray())
        {
            _buckle.Unbuckle(victim, args.User);
            Popup.PopupEntity(Loc.GetString("kestrel-noose-untie-done",
                    ("user", Identity.Entity(args.User, EntityManager)), ("victim", Identity.Entity(victim, EntityManager))),
                victim, PopupType.Medium);
            _adminLog.Add(LogType.Action, LogImpact.Medium,
                $"{ToPrettyString(args.User):player} untied {ToPrettyString(victim):target} from {ToPrettyString(ent.Owner):noose}");
        }
    }

    private void OnCut(Entity<KestrelNooseComponent> ent, ref KestrelNooseCutDoAfterEvent args)
    {
        if (args.Cancelled || args.Handled)
            return;

        args.Handled = true;
        var coords = Transform(ent).Coordinates;

        var wasHanging = ent.Comp.Hanging;
        if (TryComp<StrapComponent>(ent, out var strap))
        {
            foreach (var victim in strap.BuckledEntities.ToArray())
            {
                _buckle.Unbuckle(victim, args.User);
                if (wasHanging && ent.Comp.FallDamage != null)
                    _damageable.TryChangeDamage(victim, ent.Comp.FallDamage, origin: args.User);
                Popup.PopupEntity(Loc.GetString("kestrel-noose-fall", ("victim", Identity.Entity(victim, EntityManager))),
                    victim, PopupType.MediumCaution);
                _adminLog.Add(LogType.Action, LogImpact.Medium,
                    $"{ToPrettyString(args.User):player} cut {ToPrettyString(victim):target} down from {ToPrettyString(ent.Owner):noose}");
            }
        }

        Popup.PopupEntity(Loc.GetString("kestrel-noose-cut-done", ("user", Identity.Entity(args.User, EntityManager))),
            ent, PopupType.Small);
        _audio.PlayPvs(ent.Comp.CutSound, coords);
        _stack.SpawnAtPosition(ent.Comp.CableCost, ent.Comp.CableStack, coords);
        QueueDel(ent);
    }

    private void OnMake(Entity<StackComponent> ent, ref KestrelNooseMakeDoAfterEvent args)
    {
        if (args.Cancelled || args.Handled)
            return;

        args.Handled = true;
        var user = args.User;

        // Re-check everything: the do-after took 25 seconds.
        if (GetSettings() is not { } settings
            || !settings.CableColors.TryGetValue(ent.Comp.StackTypeId, out var color)
            || FindSupport(user, settings) == null)
            return;

        var stackType = ent.Comp.StackTypeId;
        if (!_stack.TryUse((ent.Owner, ent.Comp), settings.CableCost))
            return;

        // The prototype is anchored, so it snaps to the centre of the user's tile.
        var noose = SpawnAtPosition(NoosePrototype.Id, Transform(user).Coordinates);
        if (TryComp<KestrelNooseComponent>(noose, out var comp))
        {
            comp.Color = color;
            comp.CableStack = stackType;
            Dirty(noose, comp);
        }

        _audio.PlayPvs(settings.BuildSound, noose);
        Popup.PopupEntity(Loc.GetString("kestrel-noose-make-done"), user, user);
        _adminLog.Add(LogType.Construction, LogImpact.High,
            $"{ToPrettyString(user):player} made {ToPrettyString(noose):noose}");
    }
}
