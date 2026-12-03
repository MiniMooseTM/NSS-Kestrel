// SPDX-License-Identifier: AGPL-3.0-or-later
// Kestrel: station date for paperwork. Based on Starlight's SharedTimeSystem
// (https://github.com/ss14Starlight/space-station-14), simplified to use server settings
// instead of a fixed +500 years.

using System.Globalization;
using Content.Shared.GameTicking;
using Robust.Shared.Configuration;

namespace Content.Shared._Kestrel.Time;

/// <summary>
/// Gives the in-universe date and how long the current shift has run, for the [datetime] paper tag.
/// </summary>
public sealed class KestrelStationTimeSystem : EntitySystem
{
    [Dependency] private readonly IConfigurationManager _cfg = default!;
    [Dependency] private readonly SharedGameTicker _ticker = default!;

    /// <summary>
    /// The station date: the fixed date from kestrel.station_date if it's set and valid,
    /// otherwise today's real month and day in the year from kestrel.station_year.
    /// </summary>
    public DateTime GetStationDate()
    {
        var pinned = _cfg.GetCVar(KestrelTimeCVars.StationDate).Trim();
        if (pinned.Length > 0
            && DateTime.TryParseExact(pinned, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var fixedDate))
            return fixedDate;

        var now = DateTime.UtcNow;
        var year = Math.Clamp(_cfg.GetCVar(KestrelTimeCVars.StationYear), 1, 9999);
        // 29 February doesn't exist in every year.
        var day = Math.Min(now.Day, DateTime.DaysInMonth(year, now.Month));
        return new DateTime(year, now.Month, day);
    }

    /// <summary>The station date written as yyyy-MM-dd.</summary>
    public string GetDate() => GetStationDate().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// <summary>How long the round has been running (real time). Zero before the round starts.</summary>
    public TimeSpan GetShiftDuration()
    {
        var duration = _ticker.RoundDuration();
        return duration < TimeSpan.Zero ? TimeSpan.Zero : duration;
    }
}
