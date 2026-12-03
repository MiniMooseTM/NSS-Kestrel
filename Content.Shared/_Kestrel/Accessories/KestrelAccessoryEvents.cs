// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared.DoAfter;
using Robust.Shared.Serialization;

namespace Content.Shared._Kestrel.Accessories;

/// <summary>
/// Finishes attaching an accessory to another person's clothing. Raised on the accessory.
/// </summary>
[Serializable, NetSerializable]
public sealed partial class KestrelAccessoryAttachDoAfterEvent : SimpleDoAfterEvent;

/// <summary>
/// Finishes removing an accessory from another person's clothing. Raised on the holder clothing.
/// </summary>
[Serializable, NetSerializable]
public sealed partial class KestrelAccessoryRemoveDoAfterEvent : SimpleDoAfterEvent;
