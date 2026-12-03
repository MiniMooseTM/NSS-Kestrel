// SPDX-License-Identifier: AGPL-3.0-or-later

namespace Content.Server._Kestrel.Admin;

/// <summary>
/// Marks an admin's Bluespace Technician body. Added in code by <see cref="KestrelBluespaceTechSystem"/>,
/// never in YAML, so the client never needs to know about it.
/// </summary>
[RegisterComponent]
public sealed partial class KestrelBluespaceTechComponent : Component
{
    /// <summary>The "Depart" action entity given to the technician.</summary>
    [DataField]
    public EntityUid? DepartAction;
}

/// <summary>
/// Marks gear that must not outlive its technician (the all-access ID card).
/// When any technician departs, every marked item that isn't on a technician is deleted.
/// </summary>
[RegisterComponent]
public sealed partial class KestrelBluespaceItemComponent : Component
{
}
