// SPDX-License-Identifier: AGPL-3.0-or-later
// Kestrel: read-only query behind IServerDbManager.KestrelGetProfileIdAsync. See ServerDbManager.Kestrel.cs.

using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Robust.Shared.Network;

namespace Content.Server.Database;

public abstract partial class ServerDbBase
{
    public async Task<int?> KestrelGetProfileIdAsync(NetUserId userId, int slot)
    {
        await using var db = await GetDb();

        var profile = await db.DbContext.Profile
            .AsNoTracking()
            .Where(p => p.Preference.UserId == userId.UserId && p.Slot == slot)
            .Select(p => new { p.Id })
            .SingleOrDefaultAsync();

        return profile?.Id;
    }
}
