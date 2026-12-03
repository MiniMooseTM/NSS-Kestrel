// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared.Damage;
using Content.Shared.DoAfter;
using Content.Shared.Stacks;
using Content.Shared.Tools;
using Content.Shared.Whitelist;
using Robust.Shared.Audio;
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;
using Robust.Shared.Serialization.TypeSerializers.Implementations.Custom;

namespace Content.Shared._Kestrel.Noose;

/// <summary>
/// Port of Aurorastation's noose (code/modules/power/cable.dm), with a Kestrel support rule.
/// Goes on an entity that also has a <c>Strap</c>.
/// Made from a cable coil with the "Make noose" verb while standing on a chair, bed, table or toilet.
/// Someone can only be tied in while a support is under the noose. They hang (and take <see cref="Damage"/>
/// every <see cref="Interval"/>) once the support is kicked away or removed; putting one back stops it.
/// The values in the KestrelNoose prototype also configure the "Make noose" verb on cable coils.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState(true), AutoGenerateComponentPause]
public sealed partial class KestrelNooseComponent : Component
{
    // ---- Building (read from the KestrelNoose prototype by the cable-coil verb) ----

    /// <summary>Cable that can be made into a noose, and the tint each gives it.</summary>
    [DataField]
    public Dictionary<ProtoId<StackPrototype>, Color> CableColors = new();

    /// <summary>Lengths of cable used (and returned when cut). Aurora: 25.</summary>
    [DataField]
    public int CableCost = 25;

    /// <summary>Aurora: 25 seconds.</summary>
    [DataField]
    public TimeSpan BuildTime = TimeSpan.FromSeconds(25);

    /// <summary>
    /// What counts as something to stand on (Aurora: a stool/chair, bed, table or toilet).
    /// Used for building, for tying someone in, and for deciding whether they're hanging.
    /// </summary>
    [DataField]
    public EntityWhitelist? SupportWhitelist;

    /// <summary>How far from the noose (or builder) a support can be and still count.</summary>
    [DataField]
    public float SupportRange = 0.45f;

    [DataField]
    public SoundSpecifier? BuildSound;

    // ---- This noose ----

    /// <summary>Tint, taken from the cable it was made from.</summary>
    [DataField, AutoNetworkedField]
    public Color Color = Color.White;

    /// <summary>Which cable to give back when it's cut.</summary>
    [DataField, AutoNetworkedField]
    public ProtoId<StackPrototype> CableStack = "Cable";

    // ---- Tying in ----

    [DataField]
    public TimeSpan TieSelfTime = TimeSpan.FromSeconds(5);

    /// <summary>Aurora: 20 s. Always used, even on cuffed or crit targets.</summary>
    [DataField]
    public TimeSpan TieOtherTime = TimeSpan.FromSeconds(20);

    /// <summary>
    /// Server-only, for one call: people whose tie do-after just finished, so the buckle attempt is let through.
    /// Every other buckle attempt is cancelled and turned into a tie do-after.
    /// </summary>
    [ViewVariables]
    public HashSet<EntityUid> TieApproved = new();

    // ---- Kicking the support away ----

    [DataField]
    public float KickDistance = 1.5f;

    [DataField]
    public float KickStrength = 4f;

    [DataField]
    public SoundSpecifier? KickSound;

    // ---- Hanging ----

    /// <summary>True once the support is gone and the person is actually hanging.</summary>
    [DataField, AutoNetworkedField]
    public bool Hanging;

    /// <summary>Damage each <see cref="Interval"/>. Aurora: 5 oxy (+1 brain, which Goob has no damage type for).</summary>
    [DataField(required: true)]
    public DamageSpecifier Damage = default!;

    /// <summary>Aurora's processing subsystem runs once a second.</summary>
    [DataField]
    public TimeSpan Interval = TimeSpan.FromSeconds(1);

    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoPausedField]
    public TimeSpan NextTick;

    /// <summary>Counts 1-4 for the sway cycle; every 3rd tick plays the creak and may show flavour text.</summary>
    [DataField]
    public int Ticks;

    /// <summary>Aurora sets silent = 10 life ticks (~20 s), refreshed every tick.</summary>
    [DataField]
    public TimeSpan MuteTime = TimeSpan.FromSeconds(20);

    [DataField]
    public float GaspChance = 0.25f;

    [DataField]
    public float FlavorChance = 0.15f;

    [DataField]
    public SoundSpecifier? NoosedSound;

    [DataField]
    public SoundSpecifier? IdleSound;

    // ---- Getting out ----

    /// <summary>Victim untying themselves. Aurora: 15 s, always works, then Weaken(3) (~6 s).</summary>
    [DataField]
    public TimeSpan StruggleTime = TimeSpan.FromSeconds(15);

    [DataField]
    public TimeSpan StruggleKnockdown = TimeSpan.FromSeconds(6);

    /// <summary>Someone else untying them. Aurora: 10 s.</summary>
    [DataField]
    public TimeSpan UntieTime = TimeSpan.FromSeconds(10);

    /// <summary>Aurora cuts instantly with wirecutters; a short do-after stops misclicks.</summary>
    [DataField]
    public TimeSpan CutTime = TimeSpan.FromSeconds(1);

    [DataField]
    public ProtoId<ToolQualityPrototype> CutQuality = "Cutting";

    /// <summary>Aurora: the victim falls and takes 10 brute.</summary>
    [DataField]
    public DamageSpecifier? FallDamage;

    [DataField]
    public SoundSpecifier? CutSound;
}

[Serializable, NetSerializable]
public sealed partial class KestrelNooseTieDoAfterEvent : SimpleDoAfterEvent;

[Serializable, NetSerializable]
public sealed partial class KestrelNooseStruggleDoAfterEvent : SimpleDoAfterEvent;

[Serializable, NetSerializable]
public sealed partial class KestrelNooseUntieDoAfterEvent : SimpleDoAfterEvent;

[Serializable, NetSerializable]
public sealed partial class KestrelNooseCutDoAfterEvent : SimpleDoAfterEvent;

[Serializable, NetSerializable]
public sealed partial class KestrelNooseMakeDoAfterEvent : SimpleDoAfterEvent;
