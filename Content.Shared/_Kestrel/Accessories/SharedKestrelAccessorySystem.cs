// SPDX-License-Identifier: AGPL-3.0-or-later
// Based on RMC-14's SharedUniformAccessorySystem (MIT, https://github.com/RMC-14/RMC-14).

using System.Linq;
using Content.Shared.DoAfter;
using Content.Shared.Examine;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Interaction.Events;
using Content.Shared.Inventory;
using Content.Shared.Inventory.Events;
using Content.Shared.Popups;
using Content.Shared.Roles;
using Content.Shared.Storage;
using Content.Shared.Verbs;
using Robust.Shared.Containers;
using Robust.Shared.Network;

namespace Content.Shared._Kestrel.Accessories;

/// <summary>
/// Attaching and removing uniform accessories (ties, medals, armbands...).
/// </summary>
/// <remarks>
/// Lives in Shared so the client can predict attaching and removing; the server has the final say.
///
/// Ways to attach:
/// - Use the accessory in your hand: it goes on your worn jacket if it fits, otherwise your jumpsuit.
/// - Click a jumpsuit/jacket (held, on the floor, or in your own inventory slot) with the accessory.
/// - Click another person with it: after a short do-after it goes on their clothing.
///
/// Ways to remove: right-click the person (or the clothing) and pick "Remove (accessory)".
/// Removing from someone else takes a do-after. This is also how the strip menu reaches them.
///
/// Drawing the accessories on the wearer is done client-side in KestrelAccessorySystem (Content.Client).
/// </remarks>
public abstract class SharedKestrelAccessorySystem : EntitySystem
{
    [Dependency] private readonly SharedContainerSystem _container = default!;
    [Dependency] private readonly SharedDoAfterSystem _doAfter = default!;
    [Dependency] private readonly SharedHandsSystem _hands = default!;
    [Dependency] private readonly InventorySystem _inventory = default!;
    [Dependency] private readonly SharedPopupSystem _popup = default!;
    [Dependency] private readonly INetManager _net = default!;

    /// <summary>
    /// Inventory slots checked for accessory-holding clothing, in the order we try to attach to them.
    /// The jacket comes first because it's the one people can see.
    /// </summary>
    private static readonly string[] HolderSlots = { "outerClothing", "jumpsuit" };

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<KestrelAccessoryHolderComponent, MapInitEvent>(OnHolderMapInit);
        SubscribeLocalEvent<KestrelAccessoryHolderComponent, InteractUsingEvent>(OnHolderInteractUsing);
        SubscribeLocalEvent<KestrelAccessoryHolderComponent, GotEquippedEvent>(OnHolderEquipped);
        SubscribeLocalEvent<KestrelAccessoryHolderComponent, GotUnequippedEvent>(OnHolderUnequipped);
        SubscribeLocalEvent<KestrelAccessoryHolderComponent, ExaminedEvent>(OnHolderExamined);
        SubscribeLocalEvent<KestrelAccessoryHolderComponent, GetVerbsEvent<EquipmentVerb>>(OnHolderGetVerbs);
        SubscribeLocalEvent<KestrelAccessoryHolderComponent, InventoryRelayedEvent<GetVerbsEvent<EquipmentVerb>>>(OnHolderGetRelayedVerbs);
        SubscribeLocalEvent<KestrelAccessoryHolderComponent, KestrelAccessoryRemoveDoAfterEvent>(OnRemoveDoAfter);

        SubscribeLocalEvent<KestrelAccessoryComponent, UseInHandEvent>(OnAccessoryUseInHand);
        SubscribeLocalEvent<KestrelAccessoryComponent, AfterInteractEvent>(OnAccessoryAfterInteract);
        SubscribeLocalEvent<KestrelAccessoryComponent, KestrelAccessoryAttachDoAfterEvent>(OnAttachDoAfter);

        SubscribeLocalEvent<KestrelAccessoryWearerComponent, ExaminedEvent>(OnWearerExamined);
        SubscribeLocalEvent<KestrelAccessoryWearerComponent, StartingGearEquippedEvent>(OnStartingGearEquipped);
    }

    /// <summary>
    /// Starting gear can't put an accessory on clothing directly, so accessories spawn in the backpack
    /// (loadout/starting gear "storage: back") or in hand ("inhand"). Once all starting gear is on,
    /// attach them to the uniform.
    /// </summary>
    /// <remarks>
    /// The wearer marker is added when the jumpsuit is equipped, which happens before this event,
    /// so subscribing on our own marker avoids clashing with other systems' StartingGearEquippedEvent handlers.
    /// Only the backpack's top level is checked, and only at spawn, so it can't grab anything a player packed.
    /// </remarks>
    private void OnStartingGearEquipped(Entity<KestrelAccessoryWearerComponent> ent, ref StartingGearEquippedEvent args)
    {
        // ToList: attaching moves items out of the hand/backpack, which changes what we're looping over.
        var candidates = _hands.EnumerateHeld(ent.Owner).ToList();

        if (_inventory.TryGetSlotEntity(ent, "back", out var back) &&
            TryComp<StorageComponent>(back, out var storage))
        {
            candidates.AddRange(storage.Container.ContainedEntities);
        }

        foreach (var item in candidates)
        {
            if (TryComp<KestrelAccessoryComponent>(item, out var accessory))
                TryAttachToWorn((item, accessory), ent, ent);
        }
    }

    #region Holder events

    private void OnHolderMapInit(Entity<KestrelAccessoryHolderComponent> ent, ref MapInitEvent args)
    {
        _container.EnsureContainer<Container>(ent, ent.Comp.ContainerId);

        // Only the server spawns entities; the client gets them through the container's state.
        if (_net.IsClient)
            return;

        foreach (var proto in ent.Comp.StartingAccessories)
        {
            SpawnInContainerOrDrop(proto, ent.Owner, ent.Comp.ContainerId);
        }
    }

    private void OnHolderInteractUsing(Entity<KestrelAccessoryHolderComponent> ent, ref InteractUsingEvent args)
    {
        if (args.Handled || !TryComp<KestrelAccessoryComponent>(args.Used, out var accessory))
            return;

        args.Handled = true;

        // Clicking clothing someone else is wearing goes through the do-after like clicking the person.
        if (GetWearer(ent) is { } wearer && wearer != args.User)
        {
            StartAttachDoAfter((args.Used, accessory), wearer, args.User);
            return;
        }

        TryAttach((args.Used, accessory), ent, args.User);
    }

    private void OnHolderEquipped(Entity<KestrelAccessoryHolderComponent> ent, ref GotEquippedEvent args)
    {
        // The server adds the marker; NetworkedComponent copies its presence to clients.
        if (_net.IsClient)
            return;

        EnsureComp<KestrelAccessoryWearerComponent>(args.Equipee);
    }

    private void OnHolderUnequipped(Entity<KestrelAccessoryHolderComponent> ent, ref GotUnequippedEvent args)
    {
        if (_net.IsClient)
            return;

        // Keep the marker if they still wear another accessory holder (e.g. took off the jacket, kept the jumpsuit).
        foreach (var slot in HolderSlots)
        {
            if (_inventory.TryGetSlotEntity(args.Equipee, slot, out var other) &&
                other != ent.Owner &&
                HasComp<KestrelAccessoryHolderComponent>(other))
            {
                return;
            }
        }

        RemCompDeferred<KestrelAccessoryWearerComponent>(args.Equipee);
    }

    private void OnHolderExamined(Entity<KestrelAccessoryHolderComponent> ent, ref ExaminedEvent args)
    {
        var names = GetAccessories(ent).Select(a => Name(a)).ToList();
        if (names.Count == 0)
            return;

        args.PushMarkup(Loc.GetString("kestrel-accessory-examine-holder", ("items", string.Join(", ", names))));
    }

    private void OnHolderGetRelayedVerbs(Entity<KestrelAccessoryHolderComponent> ent, ref InventoryRelayedEvent<GetVerbsEvent<EquipmentVerb>> args)
    {
        // Right-clicking the wearer: the inventory relays the verb request to each worn item.
        OnHolderGetVerbs(ent, ref args.Args);
    }

    private void OnHolderGetVerbs(Entity<KestrelAccessoryHolderComponent> ent, ref GetVerbsEvent<EquipmentVerb> args)
    {
        if (!args.CanAccess || !args.CanInteract)
            return;

        // Copy to locals: a lambda can't capture a ref parameter.
        var user = args.User;
        var holder = ent;

        foreach (var accessory in GetAccessories(ent))
        {
            var target = accessory;
            args.Verbs.Add(new EquipmentVerb
            {
                Text = Loc.GetString("kestrel-accessory-remove-verb", ("accessory", Name(target))),
                IconEntity = GetNetEntity(target),
                Act = () => StartRemove(holder, target, user),
            });
        }
    }

    private void OnRemoveDoAfter(Entity<KestrelAccessoryHolderComponent> ent, ref KestrelAccessoryRemoveDoAfterEvent args)
    {
        if (args.Cancelled || args.Handled || args.Used is not { } accessory)
            return;

        args.Handled = true;
        TryRemove(ent, accessory, args.User);
    }

    #endregion

    #region Accessory events

    private void OnAccessoryUseInHand(Entity<KestrelAccessoryComponent> ent, ref UseInHandEvent args)
    {
        if (args.Handled)
            return;

        args.Handled = true;
        TryAttachToWorn(ent, args.User, args.User);
    }

    private void OnAccessoryAfterInteract(Entity<KestrelAccessoryComponent> ent, ref AfterInteractEvent args)
    {
        if (args.Handled || !args.CanReach || args.Target is not { } target)
            return;

        // Only people with an inventory. Clicking clothing directly is handled by OnHolderInteractUsing.
        if (!HasComp<InventoryComponent>(target))
            return;

        args.Handled = true;

        if (target == args.User)
        {
            TryAttachToWorn(ent, args.User, args.User);
            return;
        }

        StartAttachDoAfter(ent, target, args.User);
    }

    private void OnAttachDoAfter(Entity<KestrelAccessoryComponent> ent, ref KestrelAccessoryAttachDoAfterEvent args)
    {
        if (args.Cancelled || args.Handled || args.Target is not { } target)
            return;

        args.Handled = true;
        TryAttachToWorn(ent, target, args.User);
    }

    #endregion

    private void OnWearerExamined(Entity<KestrelAccessoryWearerComponent> ent, ref ExaminedEvent args)
    {
        if (!args.IsInDetailsRange)
            return;

        // A worn jacket covers the jumpsuit, so the jumpsuit's accessories are hidden from view.
        var jacketWorn = _inventory.TryGetSlotEntity(ent, "outerClothing", out _);

        var names = new List<string>();
        foreach (var slot in HolderSlots)
        {
            if (slot == "jumpsuit" && jacketWorn)
                continue;

            if (!_inventory.TryGetSlotEntity(ent, slot, out var clothing) ||
                !TryComp<KestrelAccessoryHolderComponent>(clothing, out var holder))
            {
                continue;
            }

            names.AddRange(GetAccessories((clothing.Value, holder)).Select(a => Name(a)));
        }

        if (names.Count == 0)
            return;

        args.PushMarkup(Loc.GetString("kestrel-accessory-examine-wearer",
            ("target", ent.Owner),
            ("items", string.Join(", ", names))));
    }

    #region Public API

    /// <summary>
    /// Everything currently attached to this clothing.
    /// </summary>
    public IEnumerable<EntityUid> GetAccessories(Entity<KestrelAccessoryHolderComponent> holder)
    {
        if (!_container.TryGetContainer(holder, holder.Comp.ContainerId, out var container))
            return Enumerable.Empty<EntityUid>();

        // ToList: callers may change the container while looping (e.g. a verb removing one).
        return container.ContainedEntities.Where(e => HasComp<KestrelAccessoryComponent>(e)).ToList();
    }

    /// <summary>
    /// Checks whether the accessory fits on this clothing.
    /// Returns null if it does, otherwise the locale id of the reason it doesn't.
    /// </summary>
    public string? CanAttach(Entity<KestrelAccessoryComponent> accessory, Entity<KestrelAccessoryHolderComponent> holder)
    {
        if (!holder.Comp.AllowedCategories.Contains(accessory.Comp.Category))
            return "kestrel-accessory-fail-category";

        // Count what's already attached in the same category.
        var count = 0;
        foreach (var other in GetAccessories(holder))
        {
            if (TryComp<KestrelAccessoryComponent>(other, out var otherComp) &&
                otherComp.Category == accessory.Comp.Category)
            {
                count++;
            }
        }

        return count >= accessory.Comp.Limit ? "kestrel-accessory-fail-limit" : null;
    }

    /// <summary>
    /// Attaches the accessory to this clothing. Shows a popup to the user either way.
    /// </summary>
    public bool TryAttach(Entity<KestrelAccessoryComponent> accessory, Entity<KestrelAccessoryHolderComponent> holder, EntityUid user)
    {
        if (CanAttach(accessory, holder) is { } reason)
        {
            _popup.PopupClient(Loc.GetString(reason, ("clothing", holder.Owner)), user, user, PopupType.SmallCaution);
            return false;
        }

        var container = _container.EnsureContainer<Container>(holder, holder.Comp.ContainerId);
        if (!_container.Insert(accessory.Owner, container))
            return false;

        _popup.PopupClient(Loc.GetString("kestrel-accessory-attached",
                ("accessory", accessory.Owner),
                ("clothing", holder.Owner)),
            user, user);
        return true;
    }

    /// <summary>
    /// Attaches the accessory to whatever accessory-holding clothing the wearer has on.
    /// Tries the jacket first, then the jumpsuit.
    /// </summary>
    public bool TryAttachToWorn(Entity<KestrelAccessoryComponent> accessory, EntityUid wearer, EntityUid user)
    {
        string? reason = null;
        EntityUid? lastHolder = null;

        foreach (var slot in HolderSlots)
        {
            if (!_inventory.TryGetSlotEntity(wearer, slot, out var clothing) ||
                !TryComp<KestrelAccessoryHolderComponent>(clothing, out var holderComp))
            {
                continue;
            }

            var holder = (clothing.Value, holderComp);
            reason = CanAttach(accessory, holder);
            lastHolder = clothing;

            if (reason == null)
                return TryAttach(accessory, holder, user);
        }

        // Nothing fit. Explain why, using the last clothing we tried.
        var message = lastHolder is { } shown && reason != null
            ? Loc.GetString(reason, ("clothing", shown))
            : Loc.GetString("kestrel-accessory-fail-no-clothing");

        _popup.PopupClient(message, user, user, PopupType.SmallCaution);
        return false;
    }

    /// <summary>
    /// Removes an accessory and puts it in the user's hand (or on the floor).
    /// </summary>
    public bool TryRemove(Entity<KestrelAccessoryHolderComponent> holder, EntityUid accessory, EntityUid user)
    {
        if (!_container.TryGetContainer(holder, holder.Comp.ContainerId, out var container) ||
            !container.Contains(accessory))
        {
            return false;
        }

        if (!_container.Remove(accessory, container))
            return false;

        _hands.PickupOrDrop(user, accessory);
        _popup.PopupClient(Loc.GetString("kestrel-accessory-removed", ("accessory", accessory)), user, user);
        return true;
    }

    #endregion

    /// <summary>
    /// The person wearing this clothing, or null if it isn't worn (held, on the floor, in a bag...).
    /// </summary>
    private EntityUid? GetWearer(EntityUid clothing)
    {
        if (!_inventory.TryGetContainingSlot(clothing, out _))
            return null;

        // Inventory slot containers belong to the wearer, so the wearer is the parent.
        return Transform(clothing).ParentUid;
    }

    private void StartRemove(Entity<KestrelAccessoryHolderComponent> holder, EntityUid accessory, EntityUid user)
    {
        // Your own clothing, or clothing nobody is wearing: instant.
        if (GetWearer(holder) is not { } wearer || wearer == user)
        {
            TryRemove(holder, accessory, user);
            return;
        }

        var delay = CompOrNull<KestrelAccessoryComponent>(accessory)?.OtherDelay ?? 3f;
        var args = new DoAfterArgs(EntityManager, user, delay, new KestrelAccessoryRemoveDoAfterEvent(),
            eventTarget: holder, target: wearer, used: accessory)
        {
            BreakOnMove = true,
            BreakOnDamage = true,
            NeedHand = true,
        };

        _doAfter.TryStartDoAfter(args);
    }

    private void StartAttachDoAfter(Entity<KestrelAccessoryComponent> accessory, EntityUid target, EntityUid user)
    {
        var args = new DoAfterArgs(EntityManager, user, accessory.Comp.OtherDelay, new KestrelAccessoryAttachDoAfterEvent(),
            eventTarget: accessory, target: target, used: accessory)
        {
            BreakOnMove = true,
            BreakOnDamage = true,
            NeedHand = true,
        };

        _doAfter.TryStartDoAfter(args);
    }
}
