// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using System.Numerics;
using Content.Shared._Kestrel.Noose;
using Content.Shared.Buckle.Components;
using Robust.Client.GameObjects;
using Robust.Shared.Utility;

namespace Content.Client._Kestrel.Noose;

/// <summary>
/// Client half of the noose. Three visual jobs:
/// 1. Applies the cable tint.
/// 2. Layering, like Aurora: the noose itself draws below mobs (rope and back of the loop behind the head).
///    While someone is tied in, the noose hides its own front strand and the same art is added as the
///    top layer of the person's sprite, so it crosses over their neck. (A sprite has one draw depth for all
///    its layers, so this is the only way to put part of the noose in front of them.)
/// 3. Aurora's sway: while hanging, the noose and the person shift 1px left, centre, right, centre, once a
///    second. The person moves via their sprite offset, not their transform: Goob's buckle code unbuckles
///    anyone whose position drifts away from the strap.
/// </summary>
public sealed class KestrelNooseSystem : SharedKestrelNooseSystem
{
    [Dependency] private readonly SpriteSystem _sprite = default!;

    /// <summary>Layer key of the front strand, both on the noose (YAML) and on the person (added here).</summary>
    private const string FrontLayer = "kestrel-noose-front";
    private const string FrontState = "noose_overlay";
    private static readonly ResPath NooseRsi = new("_Kestrel/Structures/noose.rsi");

    /// <summary>The noose's resting sprite offset from the prototype (Aurora draws it 16px up).</summary>
    private static readonly Vector2 NooseOffset = new(0f, 0.5f);

    private static readonly float[] SwayPixels = { -1f, 0f, 1f, 0f };
    private const float SwayStep = 1f; // seconds per step, like Aurora's 1 s processing tick
    private float _swayTimer;
    private int _swayIndex;

    /// <summary>People currently swaying, and the sprite offset to put back when they stop.</summary>
    private readonly Dictionary<EntityUid, Vector2> _swayingVictims = new();

    /// <summary>People currently wearing the front-strand layer.</summary>
    private readonly HashSet<EntityUid> _strandWearers = new();

    private readonly HashSet<EntityUid> _seenSwaying = new();
    private readonly HashSet<EntityUid> _seenWearers = new();

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<KestrelNooseComponent, ComponentStartup>(OnStartup);
        SubscribeLocalEvent<KestrelNooseComponent, AfterAutoHandleStateEvent>(OnHandleState);
    }

    private void OnStartup(Entity<KestrelNooseComponent> ent, ref ComponentStartup args)
    {
        ApplyColor(ent);
    }

    private void OnHandleState(Entity<KestrelNooseComponent> ent, ref AfterAutoHandleStateEvent args)
    {
        ApplyColor(ent);
    }

    private void ApplyColor(Entity<KestrelNooseComponent> ent)
    {
        if (TryComp<SpriteComponent>(ent, out var sprite))
            _sprite.SetColor((ent.Owner, sprite), ent.Comp.Color);
    }

    public override void FrameUpdate(float frameTime)
    {
        base.FrameUpdate(frameTime);

        // Advance the sway cycle once a second; the layering below is checked every frame.
        _swayTimer += frameTime;
        if (_swayTimer >= SwayStep)
        {
            _swayTimer -= SwayStep;
            _swayIndex = (_swayIndex + 1) % SwayPixels.Length;
        }

        _seenSwaying.Clear();
        _seenWearers.Clear();

        var query = EntityQueryEnumerator<KestrelNooseComponent, StrapComponent, SpriteComponent>();
        while (query.MoveNext(out var uid, out var noose, out var strap, out var sprite))
        {
            var occupied = strap.BuckledEntities.Count > 0;
            var hanging = noose.Hanging && occupied;
            var swayX = hanging ? SwayPixels[_swayIndex] / 32f : 0f;

            _sprite.SetOffset((uid, sprite), NooseOffset + new Vector2(swayX, 0f));

            // The empty noose shows its own front strand; an occupied one hands it to the person.
            if (_sprite.LayerMapTryGet((uid, sprite), FrontLayer, out var nooseFront, false))
                _sprite.LayerSetVisible((uid, sprite), nooseFront, !occupied);

            foreach (var victim in strap.BuckledEntities)
            {
                if (!TryComp<SpriteComponent>(victim, out var victimSprite))
                    continue;

                // Sway: remember their normal offset the first time, then shift from it.
                var baseOffset = victimSprite.Offset;
                if (hanging)
                {
                    if (!_swayingVictims.TryGetValue(victim, out baseOffset))
                    {
                        baseOffset = victimSprite.Offset;
                        _swayingVictims[victim] = baseOffset;
                    }

                    _sprite.SetOffset((victim, victimSprite), baseOffset + new Vector2(swayX, 0f));
                    _seenSwaying.Add(victim);
                }
                else if (_swayingVictims.TryGetValue(victim, out var stored))
                {
                    baseOffset = stored;
                }

                AddOrUpdateStrand((victim, victimSprite), noose, strap, baseOffset);
                _seenWearers.Add(victim);
            }
        }

        // Clean up anyone freed, cut down, deleted, or no longer hanging.
        foreach (var victim in _swayingVictims.Keys.ToArray())
        {
            if (_seenSwaying.Contains(victim))
                continue;

            if (TryComp<SpriteComponent>(victim, out var victimSprite))
                _sprite.SetOffset((victim, victimSprite), _swayingVictims[victim]);
            _swayingVictims.Remove(victim);
        }

        foreach (var victim in _strandWearers.ToArray())
        {
            if (_seenWearers.Contains(victim))
                continue;

            if (TryComp<SpriteComponent>(victim, out var victimSprite))
                _sprite.RemoveLayer((victim, victimSprite), FrontLayer, false);
            _strandWearers.Remove(victim);
        }
    }

    /// <summary>
    /// Puts the noose's front strand on top of the person's sprite, lined up with the noose.
    /// Both sprites move by the same sway, so only the fixed difference is needed:
    /// noose offset minus the buckle offset minus the person's own resting offset.
    /// </summary>
    private void AddOrUpdateStrand(Entity<SpriteComponent> victim, KestrelNooseComponent noose, StrapComponent strap, Vector2 victimBaseOffset)
    {
        if (!_sprite.LayerMapTryGet((victim.Owner, victim.Comp), FrontLayer, out var index, false))
        {
            index = _sprite.AddRsiLayer((victim.Owner, victim.Comp), FrontState, NooseRsi);
            if (index < 0)
                return;

            _sprite.LayerMapSet((victim.Owner, victim.Comp), FrontLayer, index);
            _strandWearers.Add(victim.Owner);
        }

        _sprite.LayerSetColor((victim.Owner, victim.Comp), index, noose.Color);
        _sprite.LayerSetOffset((victim.Owner, victim.Comp), index, NooseOffset - strap.BuckleOffset - victimBaseOffset);
    }
}
