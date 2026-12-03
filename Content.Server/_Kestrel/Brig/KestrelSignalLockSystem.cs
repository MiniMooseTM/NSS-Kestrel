// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Server.DeviceLinking.Systems;
using Content.Shared.DeviceLinking.Events;
using Content.Shared.Lock;
using Content.Shared.Storage.EntitySystems;

namespace Content.Server._Kestrel.Brig;

/// <summary>
/// Locks and unlocks storage when it gets a device-link signal.
/// </summary>
/// <remarks>
/// A brig timer sends "Start" when its countdown begins and "Timer" when it ends
/// (or when someone presses Start again to end it early).
/// Wire those to this locker's Lock and Unlock ports with a multitool.
/// </remarks>
public sealed class KestrelSignalLockSystem : EntitySystem
{
    [Dependency] private readonly DeviceLinkSystem _deviceLink = default!;
    [Dependency] private readonly LockSystem _lock = default!;
    [Dependency] private readonly SharedEntityStorageSystem _storage = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<KestrelSignalLockComponent, ComponentInit>(OnInit);
        SubscribeLocalEvent<KestrelSignalLockComponent, SignalReceivedEvent>(OnSignalReceived);
    }

    private void OnInit(Entity<KestrelSignalLockComponent> ent, ref ComponentInit args)
    {
        // Gives the locker its two input ports, so a multitool can link to them.
        _deviceLink.EnsureSinkPorts(ent, ent.Comp.LockPort, ent.Comp.UnlockPort);
    }

    private void OnSignalReceived(Entity<KestrelSignalLockComponent> ent, ref SignalReceivedEvent args)
    {
        if (args.Port == ent.Comp.LockPort)
        {
            // Shut the door first. If something blocks it, don't lock an open locker.
            if (_storage.IsOpen(ent) && !_storage.TryCloseStorage(ent))
                return;

            _lock.Lock(ent, null);
        }
        else if (args.Port == ent.Comp.UnlockPort)
        {
            _lock.Unlock(ent, null);
        }
    }
}
