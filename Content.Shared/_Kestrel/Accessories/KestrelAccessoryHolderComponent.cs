// SPDX-License-Identifier: AGPL-3.0-or-later
// Based on RMC-14's UniformAccessoryHolderComponent (MIT, https://github.com/RMC-14/RMC-14).

using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;

namespace Content.Shared._Kestrel.Accessories;

/// <summary>
/// Clothing (a jumpsuit or jacket) that accessories can be attached to.
/// Attached accessories live in a container on this entity, so they move with the clothing.
/// </summary>
[RegisterComponent, NetworkedComponent]
[Access(typeof(SharedKestrelAccessorySystem))]
public sealed partial class KestrelAccessoryHolderComponent : Component
{
    [DataField]
    public string ContainerId = "kestrel_accessories";

    /// <summary>
    /// Accessory categories this clothing accepts.
    /// </summary>
    [DataField]
    public List<string> AllowedCategories = new();

    /// <summary>
    /// Accessories spawned already attached when this clothing is created.
    /// </summary>
    [DataField]
    public List<EntProtoId> StartingAccessories = new();
}

/// <summary>
/// Added by the server to anyone wearing accessory-holding clothing, so examining them can list accessories.
/// </summary>
[RegisterComponent, NetworkedComponent]
[Access(typeof(SharedKestrelAccessorySystem))]
public sealed partial class KestrelAccessoryWearerComponent : Component;
