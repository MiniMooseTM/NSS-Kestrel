// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using System.Threading.Tasks;
using Content.Server._Kestrel.Persistence;
using Content.Server.Administration;
using Content.Server.Administration.Logs;
using Content.Shared.Administration;
using Content.Shared.Database;
using Robust.Shared.Console;
using Robust.Shared.IoC;
using Robust.Shared.Localization;

namespace Content.Server._Kestrel.Bank;

// Admin commands for the bank. Each command's description and help text are in
// Resources/Locale/en-US/_Kestrel/bank/bank.ftl as cmd-<command>-desc / cmd-<command>-help.

/// <summary>
/// bank &lt;player&gt;: each of a player's characters with their saved balance, PIN, suspension and
/// latest transactions. This round's changes aren't saved until round end (see bankstatus).
/// </summary>
[AdminCommand(AdminFlags.Admin)]
public sealed class KestrelBankCommand : LocalizedEntityCommands
{
    [Dependency] private readonly IPlayerLocator _locator = default!;
    [Dependency] private readonly KestrelPersistenceSystem _persistence = default!;

    private const int TransactionsShown = 10;

    public override string Command => "bank";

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

        var db = _persistence.Database;
        var characters = await Task.Run(() => db.GetCharacters(located.UserId.UserId)
            .Select(c => (c.ProfileId, c.Name, Account: db.GetAccount(c.ProfileId), Transactions: db.GetTransactions(c.ProfileId, TransactionsShown)))
            .ToList());

        if (characters.Count == 0)
        {
            shell.WriteLine(Loc.GetString("cmd-kestrelrecords-no-characters", ("player", located.Username)));
            return;
        }

        foreach (var (profileId, name, account, transactions) in characters)
        {
            if (account == null)
            {
                shell.WriteLine(Loc.GetString("cmd-bank-no-account", ("name", name), ("profile", profileId)));
                continue;
            }

            shell.WriteLine(Loc.GetString("cmd-bank-character",
                ("name", name), ("profile", profileId), ("balance", account.Balance),
                ("pin", account.PinHash != null ? "yes" : "no"),
                ("suspended", account.Suspended ? $"yes ({account.SuspendReason})" : "no")));

            WriteTransactions(shell, transactions);
        }
    }

    // Static helpers (shared with the cc commands) can't use the command's own Loc, which belongs
    // to a command instance, so they fetch the localization manager themselves.
    public static void WriteTransactions(IConsoleShell shell, List<KestrelTransaction> transactions)
    {
        var loc = IoCManager.Resolve<ILocalizationManager>();
        foreach (var t in transactions)
        {
            shell.WriteLine(loc.GetString("cmd-bank-transaction",
                ("date", t.TimeUtc.ToString("yyyy-MM-dd HH:mm")),
                ("round", t.RoundId),
                ("amount", t.Amount.ToString("+#;-#;0")),
                ("kind", t.Kind),
                ("details", t.Details)));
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
/// bankadjust &lt;profile id&gt; &lt;amount&gt; &lt;reason&gt;: adds money (or removes it, with a
/// negative amount). Saved immediately and audited. Profile 0 is Central Command (see ccadjust).
/// </summary>
[AdminCommand(AdminFlags.Admin)]
public sealed class KestrelBankAdjustCommand : LocalizedEntityCommands
{
    [Dependency] private readonly IAdminLogManager _adminLog = default!;
    [Dependency] private readonly KestrelBankSystem _bank = default!;

    public override string Command => "bankadjust";

    public override void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        if (args.Length < 3
            || !int.TryParse(args[0], out var profileId)
            || !int.TryParse(args[1], out var amount)
            || amount == 0)
        {
            shell.WriteError(Loc.GetString("cmd-bankadjust-usage"));
            return;
        }

        Adjust(shell, _bank, _adminLog, profileId, amount, string.Join(' ', args.Skip(2)).Trim());
    }

    public static void Adjust(IConsoleShell shell, KestrelBankSystem bank, IAdminLogManager adminLog, int profileId, int amount, string reason)
    {
        var admin = shell.Player?.Name ?? "server console";
        var loc = IoCManager.Resolve<ILocalizationManager>();

        bank.AdminAdjust(profileId, amount, $"admin {admin}", reason, balance =>
        {
            if (balance == null)
            {
                shell.WriteError(loc.GetString("cmd-bankadjust-no-account", ("profile", profileId)));
                return;
            }

            shell.WriteLine(loc.GetString("cmd-bankadjust-done", ("profile", profileId), ("balance", balance.Value)));
            adminLog.Add(LogType.Action, LogImpact.Medium,
                $"{admin} adjusted Kestrel bank account {profileId} by {amount}: {reason}");
        });
    }
}

/// <summary>
/// banksuspend &lt;profile id&gt; &lt;on|off&gt; &lt;reason&gt;: suspends or reinstates an account
/// right away, saved immediately.
/// </summary>
[AdminCommand(AdminFlags.Admin)]
public sealed class KestrelBankSuspendCommand : LocalizedEntityCommands
{
    [Dependency] private readonly IAdminLogManager _adminLog = default!;
    [Dependency] private readonly KestrelBankSystem _bank = default!;

    public override string Command => "banksuspend";

    public override void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        if (args.Length < 3 || !int.TryParse(args[0], out var profileId) || args[1] is not ("on" or "off"))
        {
            shell.WriteError(Loc.GetString("cmd-banksuspend-usage"));
            return;
        }

        var suspended = args[1] == "on";
        var reason = string.Join(' ', args.Skip(2)).Trim();
        var admin = shell.Player?.Name ?? "server console";

        _bank.AdminSetSuspended(profileId, suspended, reason, $"admin {admin}", ok =>
        {
            if (!ok)
            {
                shell.WriteError(Loc.GetString("cmd-bankadjust-no-account", ("profile", profileId)));
                return;
            }

            shell.WriteLine(Loc.GetString(suspended ? "cmd-banksuspend-on" : "cmd-banksuspend-off", ("profile", profileId)));
            _adminLog.Add(LogType.Action, LogImpact.Medium,
                $"{admin} {(suspended ? "suspended" : "reinstated")} Kestrel bank account {profileId}: {reason}");
        });
    }
}

/// <summary>
/// ccbalance: the Central Command account's saved balance, live balance and latest transactions.
/// </summary>
[AdminCommand(AdminFlags.Admin)]
public sealed class KestrelCentralBalanceCommand : LocalizedEntityCommands
{
    [Dependency] private readonly KestrelBankSystem _bank = default!;
    [Dependency] private readonly KestrelPersistenceSystem _persistence = default!;

    public override async void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        var db = _persistence.Database;
        var (account, transactions) = await Task.Run(() => (
            db.GetAccount(KestrelDatabase.CentralProfileId),
            db.GetTransactions(KestrelDatabase.CentralProfileId, 10)));

        shell.WriteLine(Loc.GetString("cmd-ccbalance-result",
            ("saved", account?.Balance ?? 0),
            ("live", _bank.Central?.Balance ?? account?.Balance ?? 0)));
        KestrelBankCommand.WriteTransactions(shell, transactions);
    }

    public override string Command => "ccbalance";
}

/// <summary>
/// ccadjust &lt;amount&gt; &lt;reason&gt;: adds to (or, negative, takes from) the Central Command
/// account. Saved immediately.
/// </summary>
[AdminCommand(AdminFlags.Admin)]
public sealed class KestrelCentralAdjustCommand : LocalizedEntityCommands
{
    [Dependency] private readonly IAdminLogManager _adminLog = default!;
    [Dependency] private readonly KestrelBankSystem _bank = default!;

    public override string Command => "ccadjust";

    public override void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        if (args.Length < 2 || !int.TryParse(args[0], out var amount) || amount == 0)
        {
            shell.WriteError(Loc.GetString("cmd-ccadjust-usage"));
            return;
        }

        KestrelBankAdjustCommand.Adjust(shell, _bank, _adminLog, KestrelDatabase.CentralProfileId, amount,
            string.Join(' ', args.Skip(1)).Trim());
    }
}

/// <summary>
/// bankstatus: the accounts in THIS round, live: balance, this round's unsaved changes, minutes
/// on shift, suspension and this week's salary status. bank only shows what's already saved.
/// </summary>
[AdminCommand(AdminFlags.Admin)]
public sealed class KestrelBankStatusCommand : LocalizedEntityCommands
{
    [Dependency] private readonly KestrelBankSystem _bank = default!;
    [Dependency] private readonly KestrelPersistenceSystem _persistence = default!;

    public override string Command => "bankstatus";

    public override async void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        if (_bank.AllAccounts.Count == 0)
        {
            shell.WriteLine(Loc.GetString("cmd-bankstatus-none"));
            return;
        }

        var period = KestrelBankSystem.PayPeriod(DateTime.UtcNow);
        var qualifying = _bank.QualifyingShiftSeconds;

        // Copy what we need on the game thread, read the salary table off it.
        var rows = _bank.AllAccounts.Select(a => (
            a.Name,
            a.Number,
            a.ProfileId,
            a.JobId,
            a.Balance,
            Pending: a.RoundTransactions.Sum(t => t.Transaction.Amount),
            Count: a.RoundTransactions.Count,
            Minutes: (int) (a.ShiftSeconds / 60),
            Qualifies: a.ShiftSeconds >= qualifying,
            Salary: _bank.SalaryFor(a.JobId),
            a.Suspended,
            Antag: _bank.OwnerWasAntagonist(a))).ToList();

        var db = _persistence.Database;
        var paid = await Task.Run(() => rows.Select(r => r.ProfileId is { } id ? db.GetSalaryPaid(id, period) : 0).ToList());

        shell.WriteLine(Loc.GetString("cmd-bankstatus-header", ("week", period), ("minutes", (int) (qualifying / 60))));
        for (var i = 0; i < rows.Count; i++)
        {
            var r = rows[i];
            shell.WriteLine(Loc.GetString("cmd-bankstatus-row",
                ("name", r.Name),
                ("number", r.Number),
                ("profile", r.ProfileId?.ToString() ?? Loc.GetString("cmd-bankstatus-temporary")),
                ("job", r.JobId ?? "?"),
                ("balance", r.Balance),
                ("pending", r.Pending.ToString("+#;-#;0")),
                ("count", r.Count),
                ("shift", r.Minutes),
                ("qualifies", r.Qualifies ? "yes" : "no"),
                ("salary", r.Salary),
                ("paid", paid[i]),
                ("suspended", r.Suspended ? "yes" : "no"),
                ("antag", r.Antag ? "yes" : "no")));
        }
    }
}

/// <summary>
/// payreset &lt;profile id | all&gt;: forgets that this week's salary was paid, so the next
/// qualifying shift pays it again. For testing pay without waiting a week.
/// </summary>
[AdminCommand(AdminFlags.Admin)]
public sealed class KestrelPayResetCommand : LocalizedEntityCommands
{
    [Dependency] private readonly KestrelPersistenceSystem _persistence = default!;

    public override string Command => "payreset";

    public override async void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        if (args.Length != 1)
        {
            shell.WriteError(Loc.GetString("cmd-payreset-usage"));
            return;
        }

        // "all" resets everyone (null); otherwise it must be a profile id.
        int? profileId = null;
        if (args[0] != "all")
        {
            if (!int.TryParse(args[0], out var parsed))
            {
                shell.WriteError(Loc.GetString("cmd-payreset-usage"));
                return;
            }

            profileId = parsed;
        }

        var period = KestrelBankSystem.PayPeriod(DateTime.UtcNow);
        var actor = $"admin {shell.Player?.Name ?? "server console"}";
        var db = _persistence.Database;
        var count = await Task.Run(() => db.ResetSalaryPeriod(profileId, period, actor));
        shell.WriteLine(Loc.GetString("cmd-payreset-done", ("count", count), ("week", period)));
    }
}
