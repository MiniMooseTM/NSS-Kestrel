// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared.DeviceLinking;
using Robust.Shared.Prototypes;

namespace Content.Server._Kestrel.Brig;

/// <summary>
/// Lets a lockable storage (like the brig lockers) be locked and unlocked by device-link signals.
/// Link a brig timer's "Start" to <see cref="LockPort"/> and its "Timer" to <see cref="UnlockPort"/>.
/// </summary>
[RegisterComponent]
public sealed partial class KestrelSignalLockComponent : Component
{
    /// <summary>
    /// Signal on this port closes the storage (if it can) and locks it.
    /// </summary>
    [DataField]
    public ProtoId<SinkPortPrototype> LockPort = "KestrelLock";

    /// <summary>
    /// Signal on this port unlocks it. The door stays shut.
    /// </summary>
    [DataField]
    public ProtoId<SinkPortPrototype> UnlockPort = "KestrelUnlock";
}
