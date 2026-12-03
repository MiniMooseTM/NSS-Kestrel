// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared.Inventory;
using Robust.Shared.Serialization;

namespace Content.Shared._Kestrel.CoatRack;

/// <summary>
/// A coat rack: one hook for a coat and one for a hat. Ported from Aurorastation's /obj/structure/coatrack.
/// </summary>
/// <remarks>
/// The hooks themselves are ordinary <c>ItemSlots</c> in the prototype (that gives us click-to-hang,
/// click-to-take, the right-click verbs and the sounds for free). This component only adds the two
/// things ItemSlots can't do from YAML:
/// 1. Only accept clothing worn in a given body slot (a coat must be outer clothing, a hat must be headwear).
/// 2. Tell the client which hooks are in use, so the sprite can show a coat and/or a hat.
/// </remarks>
[RegisterComponent, Access(typeof(KestrelCoatRackSystem))]
public sealed partial class KestrelCoatRackComponent : Component
{
    /// <summary>
    /// The rules for each hook. The key must match an ItemSlots slot name on the same entity.
    /// </summary>
    [DataField(required: true)]
    public Dictionary<string, KestrelCoatRackHook> Hooks = new();
}

/// <summary>The rule for one hook on the rack.</summary>
[DataDefinition]
public sealed partial class KestrelCoatRackHook
{
    /// <summary>
    /// The item must be clothing that can be worn in this body slot, e.g. OUTERCLOTHING or HEAD.
    /// </summary>
    [DataField(required: true)]
    public SlotFlags Clothing = SlotFlags.NONE;

    /// <summary>
    /// If not empty, the item must be one of these entity prototypes or inherit from one of them
    /// (abstract bases are fine). Used to keep plushies, buckets and mice off the hat hook:
    /// they can be worn on the head, but they aren't hats.
    /// </summary>
    [DataField]
    public List<string> RequireParents = new();

    /// <summary>
    /// Entity prototypes (abstract bases are fine) that are refused, along with everything that inherits from them.
    /// This is how hardsuits and helmets are kept off the rack without tagging hundreds of items.
    /// </summary>
    [DataField]
    public List<string> RejectParents = new();

    /// <summary>The appearance key set to true while something hangs on this hook.</summary>
    [DataField(required: true)]
    public KestrelCoatRackVisuals Visual;
}

/// <summary>Appearance keys: true while that hook holds something. Read by the YAML GenericVisualizer.</summary>
[Serializable, NetSerializable]
public enum KestrelCoatRackVisuals : byte
{
    Coat,
    Hat,
}

/// <summary>Sprite layer names used in the coat rack prototype.</summary>
[Serializable, NetSerializable]
public enum KestrelCoatRackVisualLayers : byte
{
    Coat,
    Hat,
}
