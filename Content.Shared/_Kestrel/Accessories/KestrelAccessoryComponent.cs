// SPDX-License-Identifier: AGPL-3.0-or-later
// Based on RMC-14's UniformAccessoryComponent (MIT, https://github.com/RMC-14/RMC-14).

using Robust.Shared.GameStates;
using Robust.Shared.Utility;

namespace Content.Shared._Kestrel.Accessories;

/// <summary>
/// An item that can be attached to a uniform or jacket (a tie, medal, armband, badge...).
/// The clothing it attaches to needs a <see cref="KestrelAccessoryHolderComponent"/>.
/// </summary>
[RegisterComponent, NetworkedComponent]
[Access(typeof(SharedKestrelAccessorySystem))]
public sealed partial class KestrelAccessoryComponent : Component
{
    /// <summary>
    /// What kind of accessory this is, e.g. "Tie" or "Medal".
    /// The holder's allowedCategories decides whether it fits.
    /// </summary>
    [DataField(required: true)]
    public string Category = string.Empty;

    /// <summary>
    /// How many accessories of this category one piece of clothing can hold.
    /// </summary>
    [DataField]
    public int Limit = 1;

    /// <summary>
    /// The sprite drawn on the wearer while it's attached. If null, nothing is drawn.
    /// </summary>
    [DataField]
    public SpriteSpecifier.Rsi? PlayerSprite;

    /// <summary>
    /// Seconds it takes someone else to attach this to, or remove it from, another person.
    /// Doing it to yourself is instant.
    /// </summary>
    [DataField]
    public float OtherDelay = 3f;
}
