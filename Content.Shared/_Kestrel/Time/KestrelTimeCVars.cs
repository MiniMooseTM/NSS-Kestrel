// SPDX-License-Identifier: AGPL-3.0-or-later

using Robust.Shared.Configuration;

namespace Content.Shared._Kestrel.Time;

/// <summary>
/// Server settings for the in-universe date that paperwork uses (the [datetime] tag).
/// Change them in server_config.toml under [kestrel], or live in the server console with
/// <c>cvar kestrel.station_year 2627</c>.
/// </summary>
[CVarDefs]
public sealed class KestrelTimeCVars
{
    /// <summary>
    /// The in-universe year. The month and day follow the real (UTC) calendar, so the date
    /// moves forward a day each real day.
    /// </summary>
    public static readonly CVarDef<int> StationYear =
        CVarDef.Create("kestrel.station_year", 2626, CVar.SERVER | CVar.REPLICATED);

    /// <summary>
    /// Pins the date to a fixed day, written as yyyy-MM-dd (for example "2626-03-14"), for events.
    /// Leave empty to use <see cref="StationYear"/> with today's month and day.
    /// </summary>
    public static readonly CVarDef<string> StationDate =
        CVarDef.Create("kestrel.station_date", "", CVar.SERVER | CVar.REPLICATED);
}
