// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using System.Threading.Tasks;
using Content.Server.Administration;
using Content.Server.Administration.Logs;
using Content.Shared.Administration;
using Content.Shared.Database;
using Robust.Shared.Console;

namespace Content.Server._Kestrel.Persistence;

/// <summary>
/// kestrelrecords &lt;player&gt;: every saved character of a player and all their convictions,
/// expunged ones included (with who expunged them and why). The id in front of each conviction is
/// what kestrelexpunge takes.
/// </summary>
[AdminCommand(AdminFlags.Admin)]
public sealed class KestrelRecordsCommand : LocalizedEntityCommands
{
    [Dependency] private readonly IPlayerLocator _locator = default!;
    [Dependency] private readonly KestrelPersistenceSystem _persistence = default!;

    public override string Command => "kestrelrecords";

    public override async void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        if (args.Length != 1)
        {
            shell.WriteError(Loc.GetString("shell-need-exactly-one-argument"));
            return;
        }

        var located = await _locator.LookupIdByNameOrIdAsync(args[0]);
        if (located == null)
        {
            shell.WriteError(Loc.GetString("cmd-kestrelrecords-no-player", ("player", args[0])));
            return;
        }

        // Database reads off the game thread; the await brings us back to it to write output.
        var db = _persistence.Database;
        var characters = await Task.Run(() => db.GetCharacters(located.UserId.UserId)
            .Select(c => (c.ProfileId, c.Name, Convictions: db.GetConvictions(c.ProfileId, includeExpunged: true)))
            .ToList());

        if (characters.Count == 0)
        {
            shell.WriteLine(Loc.GetString("cmd-kestrelrecords-no-characters", ("player", located.Username)));
            return;
        }

        foreach (var (profileId, name, convictions) in characters)
        {
            shell.WriteLine(Loc.GetString("cmd-kestrelrecords-character",
                ("name", name), ("profile", profileId), ("count", convictions.Count)));

            foreach (var c in convictions)
            {
                shell.WriteLine(Loc.GetString("cmd-kestrelrecords-conviction",
                    ("id", c.Id),
                    ("round", c.RoundId),
                    ("date", c.DateUtc.ToString("yyyy-MM-dd")),
                    ("charges", c.Charges),
                    ("sentence", c.Sentence),
                    ("officer", c.Officer)));

                if (c.ExpungedUtc is { } when)
                {
                    shell.WriteLine(Loc.GetString("cmd-kestrelrecords-expunged",
                        ("date", when.ToString("yyyy-MM-dd")),
                        ("by", c.ExpungedBy ?? "?"),
                        ("reason", c.ExpungeReason ?? "")));
                }
            }
        }
    }

    public override CompletionResult GetCompletion(IConsoleShell shell, string[] args)
    {
        return args.Length == 1
            ? CompletionResult.FromHintOptions(CompletionHelper.SessionNames(), Loc.GetString("cmd-kestrelrecords-arg-player"))
            : CompletionResult.Empty;
    }
}

/// <summary>
/// kestrelexpunge &lt;conviction id&gt; &lt;reason&gt;: expunges any saved conviction, whatever its severity.
/// The conviction is kept in the database, marked expunged, with an audit row.
/// </summary>
[AdminCommand(AdminFlags.Admin)]
public sealed class KestrelExpungeCommand : LocalizedEntityCommands
{
    [Dependency] private readonly IAdminLogManager _adminLog = default!;
    [Dependency] private readonly KestrelPersistenceSystem _persistence = default!;

    public override string Command => "kestrelexpunge";

    public override void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        if (args.Length < 2 || !long.TryParse(args[0], out var id))
        {
            shell.WriteError(Loc.GetString("cmd-kestrelexpunge-usage"));
            return;
        }

        var reason = string.Join(' ', args.Skip(1)).Trim();
        var admin = shell.Player?.Name ?? "server console";
        var actor = $"admin {admin}";

        _persistence.Expunge(id, actor, reason, ok =>
        {
            if (!ok)
            {
                shell.WriteError(Loc.GetString("cmd-kestrelexpunge-failed", ("id", id)));
                return;
            }

            shell.WriteLine(Loc.GetString("cmd-kestrelexpunge-done", ("id", id)));
            _adminLog.Add(LogType.Action, LogImpact.Medium, $"{admin} expunged Kestrel conviction {id}: {reason}");
        });
    }
}
