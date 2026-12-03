// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared.Clothing.Components;
using Content.Shared.Containers.ItemSlots;
using Robust.Shared.Containers;
using Robust.Shared.Prototypes;

namespace Content.Shared._Kestrel.CoatRack;

/// <summary>
/// Decides what may hang on a coat rack's hooks, and keeps its sprite in step with what's hanging.
/// </summary>
/// <remarks>
/// This lives in Shared so the client runs the same check while predicting a click.
/// Otherwise you'd see the coat jump onto the rack and back off again when the server says no.
///
/// How it works:
/// 1. ItemSlots raises <see cref="ItemSlotInsertAttemptEvent"/> on the rack before anything goes on a hook.
///    We look up that hook's rule and cancel the event if the item breaks it. ItemSlots then shows the
///    slot's whitelistFailPopup ("You can't hang that up here.").
/// 2. When an item enters or leaves a hook's container, we set that hook's appearance key to true/false.
///    The prototype's GenericVisualizer turns that into showing or hiding the coat/hat layer.
/// </remarks>
public sealed class KestrelCoatRackSystem : EntitySystem
{
    [Dependency] private readonly IPrototypeManager _proto = default!;
    [Dependency] private readonly SharedAppearanceSystem _appearance = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<KestrelCoatRackComponent, ItemSlotInsertAttemptEvent>(OnInsertAttempt);
        SubscribeLocalEvent<KestrelCoatRackComponent, EntInsertedIntoContainerMessage>(OnInserted);
        SubscribeLocalEvent<KestrelCoatRackComponent, EntRemovedFromContainerMessage>(OnRemoved);
    }

    private void OnInsertAttempt(Entity<KestrelCoatRackComponent> ent, ref ItemSlotInsertAttemptEvent args)
    {
        if (args.Cancelled)
            return;

        // Slots without a rule (if someone adds one later) are left to ItemSlots' own whitelist.
        if (args.Slot.ID is not { } slotId || !ent.Comp.Hooks.TryGetValue(slotId, out var hook))
            return;

        if (!CanHang(args.Item, hook))
            args.Cancelled = true;
    }

    /// <summary>
    /// True if the item is clothing for the hook's body slot and doesn't inherit from a refused prototype.
    /// </summary>
    private bool CanHang(EntityUid item, KestrelCoatRackHook hook)
    {
        // 1. It has to be clothing worn in the right place. Clothing.Slots is a set of flags,
        //    so "&" checks whether the two share any slot (some items fit more than one).
        if (!TryComp<ClothingComponent>(item, out var clothing) || (clothing.Slots & hook.Clothing) == 0)
            return false;

        if (hook.RequireParents.Count == 0 && hook.RejectParents.Count == 0)
            return true;

        // Items spawned without a prototype can't be checked against the family tree, so refuse them.
        if (MetaData(item).EntityPrototype is not { } proto)
            return false;

        // 2. Walk up the item's prototype family tree (itself, its parent, the parent's parent...).
        //    EnumerateAllParents includes the abstract bases, which is where e.g. all helmets meet.
        //    Any ancestor on the reject list refuses it; with a require list, some ancestor must be on it.
        var required = hook.RequireParents.Count == 0;
        foreach (var (parentId, _) in _proto.EnumerateAllParents<EntityPrototype>(proto.ID, includeSelf: true))
        {
            if (hook.RejectParents.Contains(parentId))
                return false;

            if (hook.RequireParents.Contains(parentId))
                required = true;
        }

        return required;
    }

    private void OnInserted(Entity<KestrelCoatRackComponent> ent, ref EntInsertedIntoContainerMessage args)
    {
        SetHookVisual(ent, args.Container.ID, true);
    }

    private void OnRemoved(Entity<KestrelCoatRackComponent> ent, ref EntRemovedFromContainerMessage args)
    {
        SetHookVisual(ent, args.Container.ID, false);
    }

    /// <summary>ItemSlots names each slot's container after the slot, so the container ID is the hook name.</summary>
    private void SetHookVisual(Entity<KestrelCoatRackComponent> ent, string containerId, bool occupied)
    {
        if (!ent.Comp.Hooks.TryGetValue(containerId, out var hook))
            return;

        _appearance.SetData(ent, hook.Visual, occupied);
    }
}
