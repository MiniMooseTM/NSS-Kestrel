// SPDX-License-Identifier: AGPL-3.0-or-later
// Based on RMC-14's client UniformAccessorySystem (MIT, https://github.com/RMC-14/RMC-14).

using Content.Client.Clothing;
using Content.Shared._Kestrel.Accessories;
using Content.Shared.Clothing;
using Content.Shared.Item;
using Robust.Shared.Containers;
using Robust.Shared.GameObjects;

namespace Content.Client._Kestrel.Accessories;

/// <summary>
/// Draws attached accessories on the person wearing the clothing.
/// </summary>
/// <remarks>
/// When worn clothing is drawn, ClientClothingSystem raises <see cref="GetEquipmentVisualsEvent"/> on it to
/// collect sprite layers. We run after it and add one layer per accessory. Those layers are inserted right after
/// the clothing's own layers, so jumpsuit accessories end up under a worn jacket, the same as the jumpsuit.
/// </remarks>
public sealed class KestrelAccessorySystem : SharedKestrelAccessorySystem
{
    [Dependency] private readonly SharedItemSystem _item = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<KestrelAccessoryHolderComponent, GetEquipmentVisualsEvent>(OnGetEquipmentVisuals,
            after: new[] { typeof(ClientClothingSystem) });
        SubscribeLocalEvent<KestrelAccessoryHolderComponent, EntInsertedIntoContainerMessage>(OnContainerChanged);
        SubscribeLocalEvent<KestrelAccessoryHolderComponent, EntRemovedFromContainerMessage>(OnContainerChanged);
    }

    private void OnGetEquipmentVisuals(Entity<KestrelAccessoryHolderComponent> ent, ref GetEquipmentVisualsEvent args)
    {
        var i = 0;
        foreach (var accessory in GetAccessories(ent))
        {
            if (!TryComp<KestrelAccessoryComponent>(accessory, out var comp) || comp.PlayerSprite is not { } sprite)
                continue;

            // Unique per slot, so jumpsuit and jacket accessories don't clash.
            var key = $"{args.Slot}-kestrel-accessory-{i}";
            i++;

            args.Layers.Add((key, new PrototypeLayerData
            {
                RsiPath = sprite.RsiPath.ToString(),
                State = sprite.RsiState,
            }));
        }
    }

    private void OnContainerChanged(EntityUid uid, KestrelAccessoryHolderComponent comp, ContainerModifiedMessage args)
    {
        if (args.Container.ID != comp.ContainerId)
            return;

        // Tells whoever is wearing the clothing to redraw it, which raises GetEquipmentVisualsEvent again.
        _item.VisualsChanged(uid);
    }
}
