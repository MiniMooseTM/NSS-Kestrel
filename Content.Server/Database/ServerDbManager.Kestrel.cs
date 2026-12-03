// SPDX-License-Identifier: AGPL-3.0-or-later
// Kestrel: a read-only lookup into Goob's database, used by the Kestrel persistence system to find
// which saved character (profile) a spawned player is. This only reads; it never changes Goob's
// tables, and it needs no migration. Kept in its own partial file so no Goob file is edited.

using System.Threading.Tasks;
using Robust.Shared.Network;

namespace Content.Server.Database;

public partial interface IServerDbManager
{
    /// <summary>
    /// Kestrel: the database id of the character in <paramref name="slot"/> for this player,
    /// or null if there's no character in that slot. The id stays the same when the character is
    /// edited or renamed, and disappears when the character is deleted.
    /// </summary>
    Task<int?> KestrelGetProfileIdAsync(NetUserId userId, int slot);
}

public sealed partial class ServerDbManager
{
    public Task<int?> KestrelGetProfileIdAsync(NetUserId userId, int slot)
    {
        DbReadOpsMetric.Inc();
        return RunDbCommand(() => _db.KestrelGetProfileIdAsync(userId, slot));
    }
}
