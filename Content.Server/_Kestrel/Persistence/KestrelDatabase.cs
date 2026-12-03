// SPDX-License-Identifier: AGPL-3.0-or-later

using System.IO;
using System.Globalization;
using Microsoft.Data.Sqlite;

namespace Content.Server._Kestrel.Persistence;

/// <summary>
/// One saved conviction, as stored in kestrel.db.
/// </summary>
public sealed record KestrelConviction(
    long Id,
    int ProfileId,
    string CharacterName,
    int RoundId,
    DateTime DateUtc,
    string Charges,          // "CR-101 Trespassing, CR-208 Assault"
    int Severity,            // highest charge: 0 low, 1 medium, 2 high
    string Sentence,
    bool Felony,
    string Officer,
    string Notes,
    DateTime? ExpungedUtc,
    string? ExpungedBy,
    string? ExpungeReason);

/// <summary>
/// A bank account as saved.
/// </summary>
public sealed record KestrelSavedAccount(int Balance, string? PinHash, bool Suspended, string? SuspendReason);

/// <summary>
/// A suspension (or lifting one) made during a round, saved with the round.
/// </summary>
public sealed record KestrelSuspensionChange(bool Suspended, string Reason, string Actor);

/// <summary>
/// One change to a bank balance. Kinds: opening, withdraw, deposit, fine, salary, admin, transfer.
/// </summary>
public sealed record KestrelTransaction(DateTime TimeUtc, int Amount, string Kind, string Details, int RoundId = 0);

/// <summary>
/// Kestrel's own database: a SQLite file (kestrel.db) in the server's data folder, separate from
/// Goob's database. It holds things that should outlast a round: per-character convictions, and
/// bank accounts with their transaction history and salary record.
/// </summary>
/// <remarks>
/// Plain SQL with Microsoft.Data.Sqlite (already used by Goob's database code), so there are no
/// EF Core migrations. Tables are created if missing. When a table needs to change later, bump
/// <see cref="SchemaVersion"/> and add the upgrade step in <see cref="Upgrade"/>.
///
/// Every method opens its own short-lived connection, so it is safe to call from a background
/// thread. Callers in the game run these off the main thread and hop back with ITaskManager.
///
/// Nothing is ever deleted: expunging a conviction marks it, and every change is written to the
/// audit table, so staff can always see who removed what.
/// </remarks>
public sealed class KestrelDatabase
{
    private const int SchemaVersion = 3;

    /// <summary>
    /// The Central Command account is an ordinary row in the accounts table with this id.
    /// Goob's character profile ids start at 1, so 0 can never clash with a real character.
    /// </summary>
    public const int CentralProfileId = 0;
    private readonly string _connectionString;

    /// <summary>
    /// Only used when there's no data folder (integration tests): an in-memory database lives only
    /// while at least one connection to it is open, so this one is held open for the server's life.
    /// </summary>
    private readonly SqliteConnection? _memoryAnchor;

    /// <param name="path">The kestrel.db file, or null for a throwaway in-memory database.</param>
    public KestrelDatabase(string? path)
    {
        if (path == null)
        {
            _connectionString = "Data Source=KestrelMemory;Mode=Memory;Cache=Shared";
            _memoryAnchor = new SqliteConnection(_connectionString);
            _memoryAnchor.Open();
            return;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        _connectionString = new SqliteConnectionStringBuilder { DataSource = path }.ToString();
    }

    private SqliteConnection Open()
    {
        var connection = new SqliteConnection(_connectionString);
        connection.Open();
        return connection;
    }

    /// <summary>
    /// Creates the tables if this is a new database, and upgrades older ones.
    /// </summary>
    public void Initialize()
    {
        using var connection = Open();

        Execute(connection, "PRAGMA journal_mode=WAL;");

        var version = Convert.ToInt32(Scalar(connection, "PRAGMA user_version;"));
        if (version < SchemaVersion)
            Upgrade(connection, version);
    }

    private void Upgrade(SqliteConnection connection, int from)
    {
        using var transaction = connection.BeginTransaction();

        if (from < 1)
        {
            // Characters we have seen, keyed by Goob's profile id (stable through edits and renames).
            Execute(connection, """
                CREATE TABLE IF NOT EXISTS characters (
                    profile_id    INTEGER PRIMARY KEY,
                    user_id       TEXT NOT NULL,
                    name          TEXT NOT NULL,
                    last_seen_utc TEXT NOT NULL
                );
                """, transaction);

            Execute(connection, """
                CREATE TABLE IF NOT EXISTS convictions (
                    id             INTEGER PRIMARY KEY AUTOINCREMENT,
                    profile_id     INTEGER NOT NULL,
                    character_name TEXT NOT NULL,
                    round_id       INTEGER NOT NULL,
                    date_utc       TEXT NOT NULL,
                    charges        TEXT NOT NULL,
                    severity       INTEGER NOT NULL,
                    sentence       TEXT NOT NULL,
                    felony         INTEGER NOT NULL,
                    officer        TEXT NOT NULL,
                    notes          TEXT NOT NULL,
                    expunged_utc   TEXT NULL,
                    expunged_by    TEXT NULL,
                    expunge_reason TEXT NULL
                );
                CREATE INDEX IF NOT EXISTS ix_convictions_profile ON convictions (profile_id);
                """, transaction);

            Execute(connection, """
                CREATE TABLE IF NOT EXISTS audit (
                    id       INTEGER PRIMARY KEY AUTOINCREMENT,
                    time_utc TEXT NOT NULL,
                    actor    TEXT NOT NULL,
                    action   TEXT NOT NULL,
                    details  TEXT NOT NULL
                );
                """, transaction);
        }

        if (from < 2)
        {
            // Bank accounts, one per saved character. The PIN is stored hashed, never as typed.
            Execute(connection, """
                CREATE TABLE IF NOT EXISTS accounts (
                    profile_id  INTEGER PRIMARY KEY,
                    balance     INTEGER NOT NULL,
                    pin_hash    TEXT NULL,
                    created_utc TEXT NOT NULL
                );
                """, transaction);

            // Every change to a balance, so staff can always see where money came from.
            Execute(connection, """
                CREATE TABLE IF NOT EXISTS transactions (
                    id         INTEGER PRIMARY KEY AUTOINCREMENT,
                    profile_id INTEGER NOT NULL,
                    round_id   INTEGER NOT NULL,
                    time_utc   TEXT NOT NULL,
                    amount     INTEGER NOT NULL,
                    kind       TEXT NOT NULL,
                    details    TEXT NOT NULL
                );
                CREATE INDEX IF NOT EXISTS ix_transactions_profile ON transactions (profile_id);
                """, transaction);

            // How much salary each character has been paid for each pay week, so a week is never
            // paid twice (only topped up when they later work a better-paid job that week).
            Execute(connection, """
                CREATE TABLE IF NOT EXISTS salary_periods (
                    profile_id INTEGER NOT NULL,
                    period     TEXT NOT NULL,
                    paid       INTEGER NOT NULL,
                    PRIMARY KEY (profile_id, period)
                );
                """, transaction);
        }

        if (from < 3)
        {
            // Suspended accounts can't use ATMs and aren't paid salary. Carries between rounds.
            Execute(connection, "ALTER TABLE accounts ADD COLUMN suspended INTEGER NOT NULL DEFAULT 0;", transaction);
            Execute(connection, "ALTER TABLE accounts ADD COLUMN suspend_reason TEXT NULL;", transaction);

            // The Central Command account, managed by admins (ccbalance / ccadjust).
            Execute(connection, $"""
                INSERT INTO accounts (profile_id, balance, pin_hash, created_utc, suspended)
                VALUES ({CentralProfileId}, 0, NULL, '{FormatTime(DateTime.UtcNow)}', 0)
                ON CONFLICT(profile_id) DO NOTHING;
                """, transaction);
        }

        Execute(connection, $"PRAGMA user_version = {SchemaVersion};", transaction);
        transaction.Commit();
    }

    /// <summary>
    /// Records that a character was played, so admins can look characters up by player.
    /// </summary>
    public void TouchCharacter(int profileId, Guid userId, string name)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO characters (profile_id, user_id, name, last_seen_utc)
            VALUES ($profile, $user, $name, $now)
            ON CONFLICT(profile_id) DO UPDATE SET user_id = $user, name = $name, last_seen_utc = $now;
            """;
        command.Parameters.AddWithValue("$profile", profileId);
        command.Parameters.AddWithValue("$user", userId.ToString());
        command.Parameters.AddWithValue("$name", name);
        command.Parameters.AddWithValue("$now", FormatTime(DateTime.UtcNow));
        command.ExecuteNonQuery();
    }

    /// <summary>
    /// The characters a player has been seen with: (profile id, last name).
    /// </summary>
    public List<(int ProfileId, string Name)> GetCharacters(Guid userId)
    {
        var result = new List<(int, string)>();
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT profile_id, name FROM characters WHERE user_id = $user ORDER BY last_seen_utc DESC;";
        command.Parameters.AddWithValue("$user", userId.ToString());
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            result.Add((reader.GetInt32(0), reader.GetString(1)));
        }

        return result;
    }

    /// <summary>
    /// Saves a batch of convictions in one transaction (used at round end).
    /// </summary>
    public void AddConvictions(IReadOnlyCollection<KestrelConviction> convictions)
    {
        if (convictions.Count == 0)
            return;

        using var connection = Open();
        using var transaction = connection.BeginTransaction();
        foreach (var c in convictions)
        {
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = """
                INSERT INTO convictions
                    (profile_id, character_name, round_id, date_utc, charges, severity, sentence, felony, officer, notes)
                VALUES ($profile, $name, $round, $date, $charges, $severity, $sentence, $felony, $officer, $notes);
                """;
            command.Parameters.AddWithValue("$profile", c.ProfileId);
            command.Parameters.AddWithValue("$name", c.CharacterName);
            command.Parameters.AddWithValue("$round", c.RoundId);
            command.Parameters.AddWithValue("$date", FormatTime(c.DateUtc));
            command.Parameters.AddWithValue("$charges", c.Charges);
            command.Parameters.AddWithValue("$severity", c.Severity);
            command.Parameters.AddWithValue("$sentence", c.Sentence);
            command.Parameters.AddWithValue("$felony", c.Felony ? 1 : 0);
            command.Parameters.AddWithValue("$officer", c.Officer);
            command.Parameters.AddWithValue("$notes", c.Notes);
            command.ExecuteNonQuery();
        }

        transaction.Commit();
    }

    /// <summary>
    /// A character's convictions, oldest first. Expunged ones are left out unless asked for.
    /// </summary>
    public List<KestrelConviction> GetConvictions(int profileId, bool includeExpunged = false)
    {
        var result = new List<KestrelConviction>();
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = includeExpunged
            ? "SELECT * FROM convictions WHERE profile_id = $profile ORDER BY id;"
            : "SELECT * FROM convictions WHERE profile_id = $profile AND expunged_utc IS NULL ORDER BY id;";
        command.Parameters.AddWithValue("$profile", profileId);
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            result.Add(ReadConviction(reader));
        }

        return result;
    }

    public KestrelConviction? GetConviction(long id)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT * FROM convictions WHERE id = $id;";
        command.Parameters.AddWithValue("$id", id);
        using var reader = command.ExecuteReader();
        return reader.Read() ? ReadConviction(reader) : null;
    }

    /// <summary>
    /// Marks a conviction as expunged (it is kept, just hidden) and writes an audit row.
    /// Returns false if it doesn't exist or was already expunged.
    /// </summary>
    public bool Expunge(long id, string actor, string reason)
    {
        using var connection = Open();
        using var transaction = connection.BeginTransaction();

        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            UPDATE convictions SET expunged_utc = $now, expunged_by = $actor, expunge_reason = $reason
            WHERE id = $id AND expunged_utc IS NULL;
            """;
        command.Parameters.AddWithValue("$now", FormatTime(DateTime.UtcNow));
        command.Parameters.AddWithValue("$actor", actor);
        command.Parameters.AddWithValue("$reason", reason);
        command.Parameters.AddWithValue("$id", id);
        if (command.ExecuteNonQuery() == 0)
            return false;

        WriteAudit(connection, transaction, actor, "expunge", $"conviction {id}: {reason}");
        transaction.Commit();
        return true;
    }

    #region Bank

    /// <summary>
    /// A character's account, created with <paramref name="openingBalance"/> the first time.
    /// </summary>
    public KestrelSavedAccount GetOrCreateAccount(int profileId, int openingBalance, int roundId)
    {
        using var connection = Open();
        using var transaction = connection.BeginTransaction();

        using (var insert = connection.CreateCommand())
        {
            insert.Transaction = transaction;
            insert.CommandText = """
                INSERT INTO accounts (profile_id, balance, pin_hash, created_utc)
                VALUES ($profile, $balance, NULL, $now)
                ON CONFLICT(profile_id) DO NOTHING;
                """;
            insert.Parameters.AddWithValue("$profile", profileId);
            insert.Parameters.AddWithValue("$balance", openingBalance);
            insert.Parameters.AddWithValue("$now", FormatTime(DateTime.UtcNow));
            if (insert.ExecuteNonQuery() > 0)
                InsertTransaction(connection, transaction, profileId, roundId, DateTime.UtcNow, openingBalance, "opening", "Account opened");
        }

        KestrelSavedAccount result;
        using (var select = connection.CreateCommand())
        {
            select.Transaction = transaction;
            select.CommandText = "SELECT balance, pin_hash, suspended, suspend_reason FROM accounts WHERE profile_id = $profile;";
            select.Parameters.AddWithValue("$profile", profileId);
            using var reader = select.ExecuteReader();
            reader.Read();
            result = ReadAccount(reader);
        }

        transaction.Commit();
        return result;
    }

    /// <summary>
    /// The account, or null if this character has never spawned.
    /// </summary>
    public KestrelSavedAccount? GetAccount(int profileId)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT balance, pin_hash, suspended, suspend_reason FROM accounts WHERE profile_id = $profile;";
        command.Parameters.AddWithValue("$profile", profileId);
        using var reader = command.ExecuteReader();
        return reader.Read() ? ReadAccount(reader) : null;
    }

    private static KestrelSavedAccount ReadAccount(SqliteDataReader r)
    {
        return new KestrelSavedAccount(
            r.GetInt32(0),
            r.IsDBNull(1) ? null : r.GetString(1),
            r.GetInt32(2) != 0,
            r.IsDBNull(3) ? null : r.GetString(3));
    }

    /// <summary>
    /// Suspends or reinstates an account right away (the banksuspend admin command), with an audit row.
    /// Returns false if there's no such account.
    /// </summary>
    public bool SetSuspended(int profileId, bool suspended, string? reason, string actor)
    {
        using var connection = Open();
        using var transaction = connection.BeginTransaction();
        var changed = UpdateSuspension(connection, transaction, profileId, suspended, reason);
        if (changed)
            WriteAudit(connection, transaction, actor, suspended ? "suspend" : "unsuspend", $"profile {profileId}: {reason}");
        transaction.Commit();
        return changed;
    }

    private static bool UpdateSuspension(SqliteConnection connection, SqliteTransaction transaction, int profileId, bool suspended, string? reason)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "UPDATE accounts SET suspended = $suspended, suspend_reason = $reason WHERE profile_id = $profile;";
        command.Parameters.AddWithValue("$suspended", suspended ? 1 : 0);
        command.Parameters.AddWithValue("$reason", suspended ? (object?) reason ?? DBNull.Value : DBNull.Value);
        command.Parameters.AddWithValue("$profile", profileId);
        return command.ExecuteNonQuery() > 0;
    }

    /// <summary>
    /// Sets or clears (null) the PIN. Takes effect immediately; it isn't part of the round's changes.
    /// </summary>
    public void SetPin(int profileId, string? pinHash, string actor)
    {
        using var connection = Open();
        using var transaction = connection.BeginTransaction();
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "UPDATE accounts SET pin_hash = $pin WHERE profile_id = $profile;";
        command.Parameters.AddWithValue("$pin", (object?) pinHash ?? DBNull.Value);
        command.Parameters.AddWithValue("$profile", profileId);
        command.ExecuteNonQuery();
        WriteAudit(connection, transaction, actor, pinHash == null ? "pin-clear" : "pin-set", $"profile {profileId}");
        transaction.Commit();
    }

    /// <summary>
    /// Saves one character's banking for a finished round, all at once: every transaction, plus
    /// salary for the pay week. Salary is topped up to <paramref name="salary"/> if the week was
    /// already partly paid (a better-paid job this time), and nothing is paid if it was fully paid.
    /// The balance is changed by adding, not overwritten, so admin changes made mid-round survive.
    /// </summary>
    /// <returns>The salary actually paid, and the new balance.</returns>
    public (int SalaryPaid, int NewBalance) CommitRound(
        int profileId,
        int roundId,
        IReadOnlyList<KestrelTransaction> entries,
        string? payPeriod,
        int salary,
        KestrelSuspensionChange? suspension = null)
    {
        using var connection = Open();
        using var transaction = connection.BeginTransaction();

        if (suspension is { } change)
        {
            UpdateSuspension(connection, transaction, profileId, change.Suspended, change.Reason);
            WriteAudit(connection, transaction, change.Actor, change.Suspended ? "suspend" : "unsuspend",
                $"profile {profileId}: {change.Reason}");
        }

        var total = 0;
        foreach (var e in entries)
        {
            InsertTransaction(connection, transaction, profileId, roundId, e.TimeUtc, e.Amount, e.Kind, e.Details);
            total += e.Amount;
        }

        var salaryPaid = 0;
        if (payPeriod != null && salary > 0)
        {
            int alreadyPaid;
            using (var select = connection.CreateCommand())
            {
                select.Transaction = transaction;
                select.CommandText = "SELECT paid FROM salary_periods WHERE profile_id = $profile AND period = $period;";
                select.Parameters.AddWithValue("$profile", profileId);
                select.Parameters.AddWithValue("$period", payPeriod);
                alreadyPaid = Convert.ToInt32(select.ExecuteScalar() ?? 0);
            }

            salaryPaid = Math.Max(0, salary - alreadyPaid);
            if (salaryPaid > 0)
            {
                using var upsert = connection.CreateCommand();
                upsert.Transaction = transaction;
                upsert.CommandText = """
                    INSERT INTO salary_periods (profile_id, period, paid) VALUES ($profile, $period, $paid)
                    ON CONFLICT(profile_id, period) DO UPDATE SET paid = $paid;
                    """;
                upsert.Parameters.AddWithValue("$profile", profileId);
                upsert.Parameters.AddWithValue("$period", payPeriod);
                upsert.Parameters.AddWithValue("$paid", salary);
                upsert.ExecuteNonQuery();

                InsertTransaction(connection, transaction, profileId, roundId, DateTime.UtcNow, salaryPaid, "salary",
                    alreadyPaid > 0 ? $"Salary top-up, week of {payPeriod}" : $"Salary, week of {payPeriod}");
                total += salaryPaid;
            }
        }

        var newBalance = AddToBalance(connection, transaction, profileId, total);
        transaction.Commit();
        return (salaryPaid, newBalance);
    }

    /// <summary>
    /// An admin adding (or, negative, removing) money. Immediate, audited.
    /// </summary>
    public int? AdminAdjust(int profileId, int amount, int roundId, string actor, string reason)
    {
        using var connection = Open();
        using var transaction = connection.BeginTransaction();

        using (var check = connection.CreateCommand())
        {
            check.Transaction = transaction;
            check.CommandText = "SELECT 1 FROM accounts WHERE profile_id = $profile;";
            check.Parameters.AddWithValue("$profile", profileId);
            if (check.ExecuteScalar() == null)
                return null;
        }

        InsertTransaction(connection, transaction, profileId, roundId, DateTime.UtcNow, amount, "admin", $"{actor}: {reason}");
        var balance = AddToBalance(connection, transaction, profileId, amount);
        WriteAudit(connection, transaction, actor, "bank-adjust", $"profile {profileId}: {amount:+#;-#;0} ({reason})");
        transaction.Commit();
        return balance;
    }

    /// <summary>
    /// How much salary a character has been paid for a pay week (0 if none).
    /// </summary>
    public int GetSalaryPaid(int profileId, string period)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT paid FROM salary_periods WHERE profile_id = $profile AND period = $period;";
        command.Parameters.AddWithValue("$profile", profileId);
        command.Parameters.AddWithValue("$period", period);
        return Convert.ToInt32(command.ExecuteScalar() ?? 0);
    }

    /// <summary>
    /// Forgets that a pay week was paid, so the next qualifying shift pays it again. For testing.
    /// Null <paramref name="profileId"/> resets every character. Returns how many were reset.
    /// </summary>
    public int ResetSalaryPeriod(int? profileId, string period, string actor)
    {
        using var connection = Open();
        using var transaction = connection.BeginTransaction();
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = profileId == null
            ? "DELETE FROM salary_periods WHERE period = $period;"
            : "DELETE FROM salary_periods WHERE period = $period AND profile_id = $profile;";
        command.Parameters.AddWithValue("$period", period);
        if (profileId != null)
            command.Parameters.AddWithValue("$profile", profileId.Value);
        var count = command.ExecuteNonQuery();
        WriteAudit(connection, transaction, actor, "pay-reset",
            $"week {period}, {(profileId == null ? "all characters" : $"profile {profileId}")}: {count} reset");
        transaction.Commit();
        return count;
    }

    /// <summary>
    /// The latest transactions, newest first.
    /// </summary>
    public List<KestrelTransaction> GetTransactions(int profileId, int limit)
    {
        var result = new List<KestrelTransaction>();
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT time_utc, amount, kind, details, round_id FROM transactions
            WHERE profile_id = $profile ORDER BY id DESC LIMIT $limit;
            """;
        command.Parameters.AddWithValue("$profile", profileId);
        command.Parameters.AddWithValue("$limit", limit);
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            result.Add(new KestrelTransaction(
                ParseTime(reader.GetString(0)), reader.GetInt32(1), reader.GetString(2), reader.GetString(3), reader.GetInt32(4)));
        }

        return result;
    }

    private static int AddToBalance(SqliteConnection connection, SqliteTransaction transaction, int profileId, int amount)
    {
        using (var update = connection.CreateCommand())
        {
            update.Transaction = transaction;
            update.CommandText = "UPDATE accounts SET balance = balance + $amount WHERE profile_id = $profile;";
            update.Parameters.AddWithValue("$amount", amount);
            update.Parameters.AddWithValue("$profile", profileId);
            update.ExecuteNonQuery();
        }

        using var select = connection.CreateCommand();
        select.Transaction = transaction;
        select.CommandText = "SELECT balance FROM accounts WHERE profile_id = $profile;";
        select.Parameters.AddWithValue("$profile", profileId);
        return Convert.ToInt32(select.ExecuteScalar());
    }

    private static void InsertTransaction(
        SqliteConnection connection,
        SqliteTransaction transaction,
        int profileId,
        int roundId,
        DateTime timeUtc,
        int amount,
        string kind,
        string details)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO transactions (profile_id, round_id, time_utc, amount, kind, details)
            VALUES ($profile, $round, $time, $amount, $kind, $details);
            """;
        command.Parameters.AddWithValue("$profile", profileId);
        command.Parameters.AddWithValue("$round", roundId);
        command.Parameters.AddWithValue("$time", FormatTime(timeUtc));
        command.Parameters.AddWithValue("$amount", amount);
        command.Parameters.AddWithValue("$kind", kind);
        command.Parameters.AddWithValue("$details", details);
        command.ExecuteNonQuery();
    }

    #endregion

    private static void WriteAudit(SqliteConnection connection, SqliteTransaction transaction, string actor, string action, string details)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "INSERT INTO audit (time_utc, actor, action, details) VALUES ($now, $actor, $action, $details);";
        command.Parameters.AddWithValue("$now", FormatTime(DateTime.UtcNow));
        command.Parameters.AddWithValue("$actor", actor);
        command.Parameters.AddWithValue("$action", action);
        command.Parameters.AddWithValue("$details", details);
        command.ExecuteNonQuery();
    }

    private static KestrelConviction ReadConviction(SqliteDataReader r)
    {
        return new KestrelConviction(
            r.GetInt64(r.GetOrdinal("id")),
            r.GetInt32(r.GetOrdinal("profile_id")),
            r.GetString(r.GetOrdinal("character_name")),
            r.GetInt32(r.GetOrdinal("round_id")),
            ParseTime(r.GetString(r.GetOrdinal("date_utc"))),
            r.GetString(r.GetOrdinal("charges")),
            r.GetInt32(r.GetOrdinal("severity")),
            r.GetString(r.GetOrdinal("sentence")),
            r.GetInt32(r.GetOrdinal("felony")) != 0,
            r.GetString(r.GetOrdinal("officer")),
            r.GetString(r.GetOrdinal("notes")),
            r.IsDBNull(r.GetOrdinal("expunged_utc")) ? null : ParseTime(r.GetString(r.GetOrdinal("expunged_utc"))),
            r.IsDBNull(r.GetOrdinal("expunged_by")) ? null : r.GetString(r.GetOrdinal("expunged_by")),
            r.IsDBNull(r.GetOrdinal("expunge_reason")) ? null : r.GetString(r.GetOrdinal("expunge_reason")));
    }

    // Times are stored as ISO 8601 text in UTC, which sorts correctly and is readable in any SQLite tool.
    private static string FormatTime(DateTime utc) => utc.ToString("o", CultureInfo.InvariantCulture);

    private static DateTime ParseTime(string text) =>
        DateTime.Parse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);

    private static void Execute(SqliteConnection connection, string sql, SqliteTransaction? transaction = null)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    private static object? Scalar(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        return command.ExecuteScalar();
    }
}
