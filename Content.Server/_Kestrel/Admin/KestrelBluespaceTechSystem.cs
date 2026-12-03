// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Diagnostics.CodeAnalysis;
using Content.Server.Administration.Logs;
using Content.Server.Administration.Managers;
using Content.Server.Body.Components;
using Content.Server.GameTicking;
using Content.Server.Mind;
using Content.Shared._Kestrel.Admin;
using Content.Shared.Actions;
using Content.Shared.Administration;
using Content.Shared.Body.Systems;
using Content.Shared.Damage.Systems;
using Content.Shared.Database;
using Content.Shared.Ghost;
using Content.Shared.Inventory;
using Content.Shared.Nutrition.Components;
using Content.Shared.Verbs;
using Robust.Server.GameObjects;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Utility;

namespace Content.Server._Kestrel.Admin;

/// <summary>
/// Aurora-style "Spawn Bluespace Technician": an admin body that arrives in a bluespace flash at the
/// admin's position, can't be hurt, doesn't eat, drink or breathe, has all access, and leaves with a
/// "Depart" action that deletes it and returns the admin to an admin ghost.
/// Used by the <c>bstech</c> command and by an admin verb on yourself.
/// </summary>
public sealed class KestrelBluespaceTechSystem : EntitySystem
{
    [Dependency] private readonly IAdminManager _admin = default!;
    [Dependency] private readonly IAdminLogManager _adminLog = default!;
    [Dependency] private readonly MindSystem _mind = default!;
    [Dependency] private readonly SharedGhostSystem _ghost = default!;
    [Dependency] private readonly SharedGodmodeSystem _godmode = default!;
    [Dependency] private readonly SharedBodySystem _body = default!;
    [Dependency] private readonly SharedActionsSystem _actions = default!;
    [Dependency] private readonly InventorySystem _inventory = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly MetaDataSystem _metaData = default!;

    private static readonly EntProtoId TechPrototype = "KestrelMobBluespaceTechnician";
    private static readonly EntProtoId DepartActionPrototype = "ActionKestrelBluespaceDepart";
    private static readonly EntProtoId FlashPrototype = "EffectFlashBluespace";

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<GetVerbsEvent<Verb>>(OnGetVerbs);
        SubscribeLocalEvent<KestrelBluespaceTechComponent, KestrelBluespaceDepartEvent>(OnDepartAction);
    }

    /// <summary>
    /// Spawns a technician for this admin, or, if they're already in one, sends it away.
    /// Returns false with a locale id in <paramref name="error"/> if nothing happened.
    /// </summary>
    public bool TryToggle(ICommonSession session, [NotNullWhen(false)] out string? error)
    {
        error = null;

        // Permission is checked here too, so every caller (command, verb) is covered server-side.
        if (!_admin.HasAdminFlag(session, AdminFlags.Admin))
        {
            error = "kestrel-bstech-error-no-permission";
            return false;
        }

        if (session.AttachedEntity is not { } current)
        {
            error = "kestrel-bstech-error-no-entity";
            return false;
        }

        if (HasComp<KestrelBluespaceTechComponent>(current))
        {
            Depart(current);
            return true;
        }

        if (!_mind.TryGetMind(session, out var mindId, out var mind))
        {
            error = "kestrel-bstech-error-no-mind";
            return false;
        }

        var coords = Transform(current).Coordinates;
        var tech = SpawnAtPosition(TechPrototype.Id, coords);
        _transform.AttachToGridOrMap(tech);
        SpawnAtPosition(FlashPrototype.Id, Transform(tech).Coordinates);

        // Can't be hurt or stunned. Shitmed body parts take damage on their own, so they get godmode too.
        _godmode.EnableGodmode(tech);
        foreach (var (part, _) in _body.GetBodyChildren(tech))
        {
            _godmode.EnableGodmode(part);
        }

        // No hunger, thirst or breathing.
        RemComp<HungerComponent>(tech);
        RemComp<ThirstComponent>(tech);
        RemComp<RespiratorComponent>(tech);

        // The Loadout component has already dressed the mob (it runs on spawn), so the ID is in its slot.
        if (_inventory.TryGetSlotEntity(tech, "id", out var idCard))
            EnsureComp<KestrelBluespaceItemComponent>(idCard.Value);

        var comp = EnsureComp<KestrelBluespaceTechComponent>(tech);
        _actions.AddAction(tech, ref comp.DepartAction, DepartActionPrototype.Id);

        // Move the admin in. If they have a real body (they were visiting a ghost, or are in their
        // character), they *visit* the technician, so the body stays theirs to return to.
        // If they have no body (a pure admin ghost), the mind moves over for good.
        if (mind.VisitingEntity != null)
            _mind.UnVisit(mindId, mind);

        var hasBody = mind.OwnedEntity is { } owned && !HasComp<GhostComponent>(owned);
        if (hasBody)
            _mind.Visit(mindId, tech, mind);
        else
            _mind.TransferTo(mindId, tech, mind: mind);

        // The admin ghost they spawned from is no longer needed.
        if (HasComp<GhostComponent>(current) && !TerminatingOrDeleted(current))
            QueueDel(current);

        _adminLog.Add(LogType.AdminCommands, LogImpact.High,
            $"{session.Name} spawned in as a Bluespace Technician {ToPrettyString(tech)}");
        return true;
    }

    /// <summary>
    /// Flash, put the admin back in an admin ghost on the same spot, and delete the technician and its ID.
    /// </summary>
    public void Depart(EntityUid tech)
    {
        var coords = Transform(tech).Coordinates;
        SpawnAtPosition(FlashPrototype.Id, coords);

        string? who = null;
        if (TryComp<ActorComponent>(tech, out var actor) && _mind.TryGetMind(tech, out var mindId, out var mind))
        {
            var session = actor.PlayerSession;
            who = session.Name;

            var ghost = SpawnAtPosition(GameTicker.AdminObserverPrototypeName, coords);
            _transform.AttachToGridOrMap(ghost);
            var ghostComp = Comp<GhostComponent>(ghost);

            if (mind.VisitingEntity == tech)
            {
                // They have a body elsewhere: visit the ghost and keep "return to body" available.
                _mind.UnVisit(mindId, mind);
                _metaData.SetEntityName(ghost,
                    string.IsNullOrWhiteSpace(mind.CharacterName) ? session.Name : mind.CharacterName);
                _mind.Visit(mindId, ghost, mind);
                _ghost.SetCanReturnToBody((ghost, ghostComp), true);
            }
            else
            {
                _metaData.SetEntityName(ghost, session.Name);
                _mind.TransferTo(mindId, ghost, mind: mind);
                _ghost.SetCanReturnToBody((ghost, ghostComp), false);
            }
        }

        _adminLog.Add(LogType.AdminCommands, LogImpact.High,
            $"{who ?? "Nobody"} departed as Bluespace Technician {ToPrettyString(tech)}");

        // Everything worn or carried goes with the body.
        QueueDel(tech);
        DeleteStrayItems();
    }

    private void OnDepartAction(EntityUid uid, KestrelBluespaceTechComponent component, KestrelBluespaceDepartEvent args)
    {
        if (args.Handled)
            return;

        args.Handled = true;
        Depart(uid);
    }

    private void OnGetVerbs(GetVerbsEvent<Verb> args)
    {
        // Only on yourself, and only for admins.
        if (args.User != args.Target || !TryComp<ActorComponent>(args.User, out var actor))
            return;

        var session = actor.PlayerSession;
        if (!_admin.HasAdminFlag(session, AdminFlags.Admin))
            return;

        var isTech = HasComp<KestrelBluespaceTechComponent>(args.User);
        if (!isTech && !HasComp<GhostComponent>(args.User))
            return;

        args.Verbs.Add(new Verb
        {
            Text = Loc.GetString(isTech ? "kestrel-bstech-verb-depart" : "kestrel-bstech-verb-spawn"),
            Category = VerbCategory.Admin,
            Icon = new SpriteSpecifier.Texture(new("/Textures/Interface/VerbIcons/plus.svg.192dpi.png")),
            Act = () => TryToggle(session, out _),
            Impact = LogImpact.High,
        });
    }

    /// <summary>
    /// Deletes marked technician gear (the all-access ID) that's no longer on any technician,
    /// e.g. because it was dropped or handed to a player.
    /// </summary>
    private void DeleteStrayItems()
    {
        var stray = new List<EntityUid>();
        var query = EntityQueryEnumerator<KestrelBluespaceItemComponent>();
        while (query.MoveNext(out var item, out _))
        {
            if (!IsOnTechnician(item))
                stray.Add(item);
        }

        foreach (var item in stray)
        {
            QueueDel(item);
        }
    }

    /// <summary>Walks up the item's parents (container, holder, ...) looking for a technician.</summary>
    private bool IsOnTechnician(EntityUid item)
    {
        var parent = Transform(item).ParentUid;
        while (parent.IsValid())
        {
            if (HasComp<KestrelBluespaceTechComponent>(parent))
                return true;

            parent = Transform(parent).ParentUid;
        }

        return false;
    }
}
