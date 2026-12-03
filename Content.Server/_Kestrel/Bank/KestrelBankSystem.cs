// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using Content.Server._Kestrel.Persistence;
using Content.Server.Chat.Managers;
using Content.Server.GameTicking;
using Content.Shared._Kestrel.Bank;
using Content.Shared.GameTicking;
using Content.Shared.Mobs.Systems;
using Content.Shared.StationRecords;
using Robust.Shared.Asynchronous;
using Robust.Shared.Network;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;

namespace Content.Server._Kestrel.Bank;

/// <summary>
/// Bank accounts: one per saved character (kept in kestrel.db), temporary ones opened at the bank
/// console for people without one, and the Central Command account.
/// </summary>
/// <remarks>
/// A round, start to finish:
/// 1. When a player spawns as a saved character, KestrelPersistenceSystem raises
///    KestrelCharacterLoadedEvent. We load (or open, with the starting balance) that character's
///    account and keep it in memory, keyed by their station record, which is also what their ID
///    card points to. That's how an ATM or console finds the account from an inserted ID.
/// 2. During the round, every change (withdrawals, deposits, fines, console transfers, suspensions)
///    happens in memory straight away and is written down. Nothing goes to the database yet.
/// 3. At round end each account's changes are saved in one go, plus the week's salary if the shift
///    qualifies and the account isn't suspended. Two things are thrown away instead:
///    - everything on the account of anyone who was an antagonist this round, and
///    - anything an antagonist did at the bank console, on any account (including Central
///      Command's): who did each console change is remembered, by mind, for this.
///    Temporary accounts are never saved.
/// 4. A crash mid-round loses that round's banking (the same rule as convictions).
///
/// Saved immediately instead: PIN changes, and the admin commands (bankadjust, ccadjust,
/// banksuspend). The round's total is added to the saved balance rather than overwriting it, so
/// an admin change made mid-round isn't lost at round end.
///
/// Salary is per real-life week, not per shift. See KestrelPayScalePrototype.
/// </remarks>
public sealed class KestrelBankSystem : EntitySystem
{
    [Dependency] private readonly IChatManager _chat = default!;
    [Dependency] private readonly MobStateSystem _mobState = default!;
    [Dependency] private readonly KestrelPersistenceSystem _persistence = default!;
    [Dependency] private readonly ISharedPlayerManager _players = default!;
    [Dependency] private readonly IPrototypeManager _proto = default!;
    [Dependency] private readonly ITaskManager _tasks = default!;
    [Dependency] private readonly GameTicker _ticker = default!;

    public static readonly ProtoId<KestrelPayScalePrototype> PayScaleId = "Default";

    /// <summary>
    /// A change made this round, and whose mind made it (null when nobody did, e.g. an ATM
    /// withdrawal by the owner or a fine). Changes made by an antagonist are dropped at round end.
    /// </summary>
    public sealed record PendingTransaction(KestrelTransaction Transaction, EntityUid? OperatorMind);

    /// <summary>
    /// An account during this round.
    /// </summary>
    public sealed class Account
    {
        /// <summary>The saved character's id, 0 for Central Command, null for a temporary account.</summary>
        public int? ProfileId;

        /// <summary>Shown on screens: "#1004". Only lasts the round.</summary>
        public required int Number;

        public required string Name;
        public NetUserId? UserId;
        public string? JobId;
        public EntityUid? Mob;

        /// <summary>The owner's station record (saved accounts).</summary>
        public StationRecordKey? Key;

        /// <summary>The ID card a temporary account was opened on.</summary>
        public EntityUid? Card;

        public bool IsCentral => ProfileId == KestrelDatabase.CentralProfileId;
        public bool Temporary => ProfileId == null;

        /// <summary>The live balance: saved balance plus this round's changes.</summary>
        public int Balance;

        public string? PinHash;

        /// <summary>Live: blocks ATMs and salary.</summary>
        public bool Suspended;
        public string? SuspendReason;

        /// <summary>The suspension state as saved, before this round's change (if any).</summary>
        public bool SavedSuspended;

        /// <summary>A suspension change made this round, saved at round end, and who made it.</summary>
        public KestrelSuspensionChange? PendingSuspension;
        public EntityUid? PendingSuspensionOperator;

        /// <summary>This round's changes, saved at round end.</summary>
        public readonly List<PendingTransaction> RoundTransactions = new();

        /// <summary>Seconds this round spent alive in their body.</summary>
        public float ShiftSeconds;
    }

    private readonly Dictionary<StationRecordKey, Account> _byKey = new();
    private readonly Dictionary<EntityUid, Account> _byCard = new();
    private readonly List<Account> _all = new();

    /// <summary>The Central Command account. Null only for a moment while it reloads between rounds.</summary>
    public Account? Central { get; private set; }

    private int _generation;
    private int _nextNumber = FirstAccountNumber;
    private const int FirstAccountNumber = 1001;
    private float _shiftAccumulator;

    /// <summary>
    /// The last round-end save. New loads wait for it, so a quick restart can't load a balance
    /// from before the previous round was saved.
    /// </summary>
    private Task _lastSave = Task.CompletedTask;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<KestrelCharacterLoadedEvent>(OnCharacterLoaded);
        SubscribeLocalEvent<GameRunLevelChangedEvent>(OnRunLevelChanged);
        SubscribeLocalEvent<RoundRestartCleanupEvent>(OnRoundRestart);

        LoadCentral();
    }

    private KestrelPayScalePrototype PayScale => _proto.Index(PayScaleId);

    private KestrelDatabase Db => _persistence.Database;

    #region Loading

    private void OnCharacterLoaded(ref KestrelCharacterLoadedEvent ev)
    {
        var key = ev.Key;
        var profileId = ev.ProfileId;
        var userId = ev.UserId;
        var name = ev.Name;
        var jobId = ev.JobId;
        var mob = ev.Mob;
        var opening = PayScale.OpeningBalance;
        var roundId = _ticker.RoundId;
        var generation = _generation;
        var lastSave = _lastSave;

        Task.Run(async () =>
        {
            await lastSave;
            var saved = Db.GetOrCreateAccount(profileId, opening, roundId);
            _tasks.RunOnMainThread(() =>
            {
                if (generation != _generation)
                    return;

                var account = new Account
                {
                    ProfileId = profileId,
                    Number = _nextNumber++,
                    Name = name,
                    UserId = userId,
                    JobId = jobId,
                    Mob = mob,
                    Key = key,
                };
                ApplySaved(account, saved);
                _byKey[key] = account;
                _all.Add(account);
                RaiseChanged(account);
            });
        }).ContinueWith(t => Log.Error($"Failed to load the bank account of {name}: {t.Exception}"),
            TaskContinuationOptions.OnlyOnFaulted);
    }

    private static void ApplySaved(Account account, KestrelSavedAccount saved)
    {
        account.Balance = saved.Balance;
        account.PinHash = saved.PinHash;
        account.Suspended = saved.Suspended;
        account.SavedSuspended = saved.Suspended;
        account.SuspendReason = saved.SuspendReason;
    }

    private void LoadCentral()
    {
        Central = null;
        var generation = _generation;
        var lastSave = _lastSave;
        Task.Run(async () =>
        {
            await lastSave;
            var saved = Db.GetOrCreateAccount(KestrelDatabase.CentralProfileId, 0, 0);
            _tasks.RunOnMainThread(() =>
            {
                if (generation != _generation)
                    return;

                var central = new Account
                {
                    ProfileId = KestrelDatabase.CentralProfileId,
                    Number = 0,
                    Name = Loc.GetString("kestrel-bank-central-name"),
                };
                ApplySaved(central, saved);
                Central = central;
                RaiseChanged(central);
            });
        }).ContinueWith(t => Log.Error($"Failed to load the Central Command account: {t.Exception}"),
            TaskContinuationOptions.OnlyOnFaulted);
    }

    /// <summary>
    /// Opens a temporary account on an ID card that has none (refugees, ghost roles...).
    /// It works at ATMs like any other, and disappears at round end.
    /// </summary>
    public Account OpenTemporaryAccount(EntityUid card, string name)
    {
        var account = new Account
        {
            ProfileId = null,
            Number = _nextNumber++,
            Name = name,
            Card = card,
        };
        _byCard[card] = account;
        _all.Add(account);
        RaiseChanged(account);
        return account;
    }

    #endregion

    #region Shift time

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        // Once a second is plenty for counting minutes.
        _shiftAccumulator += frameTime;
        if (_shiftAccumulator < 1f)
            return;

        var elapsed = _shiftAccumulator;
        _shiftAccumulator = 0;

        foreach (var account in _all)
        {
            // On shift = the player is in their body and it's alive. Cryo deletes the body,
            // ghosting detaches the player, so both stop the clock.
            if (account.Mob is not { } mob
                || TerminatingOrDeleted(mob)
                || !HasComp<ActorComponent>(mob)
                || _mobState.IsDead(mob))
                continue;

            account.ShiftSeconds += elapsed;
        }
    }

    #endregion

    #region Finding accounts

    /// <summary>
    /// The account an ID card opens: its owner's saved account, or a temporary one opened on it.
    /// </summary>
    public bool TryGetAccountForCard(EntityUid card, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out Account? account)
    {
        if (CompOrNull<StationRecordKeyStorageComponent>(card)?.Key is { } key && _byKey.TryGetValue(key, out account))
            return true;

        return _byCard.TryGetValue(card, out account);
    }

    /// <summary>Every crew account this round, saved and temporary (not Central Command).</summary>
    public IReadOnlyList<Account> AllAccounts => _all;

    public Account? GetByNumber(int number)
    {
        if (number == 0)
            return Central;

        return _all.FirstOrDefault(a => a.Number == number);
    }

    /// <summary>Seconds on shift needed for a shift to count toward the week's salary.</summary>
    public float QualifyingShiftSeconds => PayScale.QualifyingShiftMinutes * 60f;

    public int SalaryFor(string? jobId) => PayScale.SalaryFor(jobId);

    /// <summary>
    /// Was the owner of this account an antagonist this round (so none of it will be saved)?
    /// </summary>
    public bool OwnerWasAntagonist(Account account)
    {
        return account.Key is { } key && _persistence.WasAntagonist(key);
    }

    #endregion

    #region Changing balances

    /// <summary>Takes money out, only if the balance covers it.</summary>
    public bool TryWithdraw(Account account, int amount, string kind, string details, EntityUid? operatorMind = null)
    {
        if (amount <= 0 || account.Balance < amount)
            return false;

        Change(account, -amount, kind, details, operatorMind);
        return true;
    }

    public bool TryDeposit(Account account, int amount, string kind, string details, EntityUid? operatorMind = null)
    {
        if (amount <= 0)
            return false;

        Change(account, amount, kind, details, operatorMind);
        return true;
    }

    /// <summary>
    /// Takes money out even if it goes negative (fines, charges). Later salary pays off debt first.
    /// </summary>
    public bool TryCharge(Account account, int amount, string kind, string details, EntityUid? operatorMind = null)
    {
        if (amount <= 0)
            return false;

        Change(account, -amount, kind, details, operatorMind);
        return true;
    }

    /// <summary>
    /// Charges a fine to whoever the ID card belongs to. Returns false only if it has no account.
    /// </summary>
    public bool TryChargeFine(EntityUid card, int amount, string details)
    {
        if (amount <= 0)
        {
            Log.Warning($"Fine not charged: amount {amount} isn't positive.");
            return false;
        }

        if (!TryGetAccountForCard(card, out var account))
        {
            Log.Warning($"Fine of {amount} not charged: {ToPrettyString(card)} has no bank account this round.");
            return false;
        }

        TryCharge(account, amount, "fine", details);
        Log.Info($"Fine of {amount} charged to {account.Name} (#{account.Number}); balance now {account.Balance}.");
        return true;
    }

    private void Change(Account account, int amount, string kind, string details, EntityUid? operatorMind)
    {
        account.Balance += amount;
        account.RoundTransactions.Add(new PendingTransaction(
            new KestrelTransaction(DateTime.UtcNow, amount, kind, details, _ticker.RoundId),
            operatorMind));
        RaiseChanged(account);
    }

    /// <summary>
    /// Suspends or reinstates an account. Takes effect now; saved at round end (unless whoever did
    /// it was an antagonist).
    /// </summary>
    public void SetSuspended(Account account, bool suspended, string reason, string actor, EntityUid? operatorMind)
    {
        account.Suspended = suspended;
        account.SuspendReason = suspended ? reason : null;
        account.PendingSuspension = new KestrelSuspensionChange(suspended, reason, actor);
        account.PendingSuspensionOperator = operatorMind;
        RaiseChanged(account);
    }

    private void RaiseChanged(Account account)
    {
        var ev = new KestrelAccountChangedEvent(account);
        RaiseLocalEvent(ref ev);
    }

    #endregion

    #region History

    /// <summary>
    /// The account's latest transactions, newest first: this round's (not saved yet) and saved ones.
    /// Handed to <paramref name="onLoaded"/> on the game thread.
    /// </summary>
    public void LoadHistory(Account account, int limit, Action<List<(KestrelTransaction Transaction, bool ThisRound)>> onLoaded)
    {
        var thisRound = account.RoundTransactions
            .Select(p => (p.Transaction, true))
            .Reverse()
            .ToList();
        var profileId = account.ProfileId;
        var generation = _generation;

        if (profileId == null)
        {
            onLoaded(thisRound.Take(limit).ToList());
            return;
        }

        Task.Run(() =>
        {
            var saved = Db.GetTransactions(profileId.Value, limit);
            _tasks.RunOnMainThread(() =>
            {
                if (generation != _generation)
                    return;

                onLoaded(thisRound.Concat(saved.Select(t => (t, false))).Take(limit).ToList());
            });
        }).ContinueWith(t => Log.Error($"Failed to load bank history: {t.Exception}"),
            TaskContinuationOptions.OnlyOnFaulted);
    }

    #endregion

    #region PIN

    /// <summary>
    /// The PIN is never stored as typed: it's hashed together with the account's id.
    /// (A 4-digit PIN can't be made truly secret, but this keeps it out of the database in plain text.)
    /// </summary>
    private static string HashPin(Account account, string pin)
    {
        var id = account.ProfileId?.ToString() ?? $"temp{account.Number}";
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes($"kestrel-pin:{id}:{pin}"));
        return Convert.ToHexString(bytes);
    }

    public bool CheckPin(Account account, string pin)
    {
        return account.PinHash == null
               || (KestrelBank.IsValidPin(pin) && account.PinHash == HashPin(account, pin));
    }

    /// <summary>
    /// Sets a new PIN (or clears it with null). Saved straight away, not at round end.
    /// </summary>
    public void SetPin(Account account, string? pin, string actor)
    {
        var hash = pin == null ? null : HashPin(account, pin);
        account.PinHash = hash;

        if (account.ProfileId is { } profileId)
        {
            Task.Run(() => Db.SetPin(profileId, hash, actor))
                .ContinueWith(t => Log.Error($"Failed to save a PIN: {t.Exception}"), TaskContinuationOptions.OnlyOnFaulted);
        }

        RaiseChanged(account);
    }

    #endregion

    #region Admin

    private IEnumerable<Account> LiveAccountsFor(int profileId)
    {
        if (Central is { } central && profileId == KestrelDatabase.CentralProfileId)
            yield return central;

        foreach (var account in _all)
        {
            if (account.ProfileId == profileId)
                yield return account;
        }
    }

    /// <summary>
    /// Adds (or removes, if negative) money right away, outside the round's changes, so it sticks
    /// even if the character is an antagonist. Also updates the live balance if they're in the
    /// round. <paramref name="onDone"/> gets the new saved balance, or null if no account.
    /// Profile 0 is Central Command.
    /// </summary>
    public void AdminAdjust(int profileId, int amount, string actor, string reason, Action<int?> onDone)
    {
        var roundId = _ticker.RoundId;
        Task.Run(() =>
        {
            var balance = Db.AdminAdjust(profileId, amount, roundId, actor, reason);
            _tasks.RunOnMainThread(() =>
            {
                if (balance != null)
                {
                    foreach (var account in LiveAccountsFor(profileId))
                    {
                        account.Balance += amount;
                        RaiseChanged(account);
                    }
                }

                onDone(balance);
            });
        }).ContinueWith(t => Log.Error($"Failed to adjust account {profileId}: {t.Exception}"),
            TaskContinuationOptions.OnlyOnFaulted);
    }

    /// <summary>
    /// Suspends or reinstates a saved account right away (banksuspend). Replaces any change made
    /// at a console this round.
    /// </summary>
    public void AdminSetSuspended(int profileId, bool suspended, string reason, string actor, Action<bool> onDone)
    {
        Task.Run(() =>
        {
            var ok = Db.SetSuspended(profileId, suspended, reason, actor);
            _tasks.RunOnMainThread(() =>
            {
                if (ok)
                {
                    foreach (var account in LiveAccountsFor(profileId))
                    {
                        account.Suspended = suspended;
                        account.SavedSuspended = suspended;
                        account.SuspendReason = suspended ? reason : null;
                        account.PendingSuspension = null;
                        account.PendingSuspensionOperator = null;
                        RaiseChanged(account);
                    }
                }

                onDone(ok);
            });
        }).ContinueWith(t => Log.Error($"Failed to suspend account {profileId}: {t.Exception}"),
            TaskContinuationOptions.OnlyOnFaulted);
    }

    #endregion

    #region Round end

    /// <summary>
    /// Pay weeks run Monday 00:00 UTC to the next Monday, named by their Monday ("2026-11-02").
    /// </summary>
    public static string PayPeriod(DateTime utc)
    {
        var daysSinceMonday = ((int) utc.DayOfWeek + 6) % 7;
        return utc.Date.AddDays(-daysSinceMonday).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    }

    private void OnRunLevelChanged(GameRunLevelChangedEvent ev)
    {
        // A normal round end (endround, or the shuttle arriving at CentComm) goes through the
        // round-end screen (PostRound). An admin "restartroundnow" skips it and goes straight from
        // InRound to the lobby, so save then too. PostRound -> lobby isn't saved twice.
        if (ev.New == GameRunLevel.PostRound
            || (ev.New == GameRunLevel.PreRoundLobby && ev.Old == GameRunLevel.InRound))
            SaveRound();
    }

    private bool ByAntagonist(EntityUid? operatorMind)
    {
        return operatorMind is { } mind && _persistence.WasMindAntagonist(mind);
    }

    private void SaveRound()
    {
        var payScale = PayScale;
        var qualifyingSeconds = payScale.QualifyingShiftMinutes * 60f;
        var period = PayPeriod(DateTime.UtcNow);
        var roundId = _ticker.RoundId;
        var saves = new List<Task>();

        var accounts = Central is { } central ? _all.Append(central) : _all;
        foreach (var account in accounts)
        {
            if (account.ProfileId is not { } profileId)
                continue; // temporary: never saved

            if (OwnerWasAntagonist(account))
            {
                if (account.RoundTransactions.Count > 0)
                    Log.Info($"Not saving {account.RoundTransactions.Count} transaction(s) for {account.Name}: antagonist this round.");
                continue;
            }

            // Drop whatever an antagonist did to this account at the console.
            var entries = account.RoundTransactions
                .Where(p => !ByAntagonist(p.OperatorMind))
                .Select(p => p.Transaction)
                .ToArray();
            var dropped = account.RoundTransactions.Count - entries.Length;
            if (dropped > 0)
                Log.Info($"Not saving {dropped} change(s) to {account.Name}'s account: made by an antagonist.");

            var suspension = account.PendingSuspension;
            if (suspension != null && ByAntagonist(account.PendingSuspensionOperator))
                suspension = null;

            var suspended = suspension?.Suspended ?? account.SavedSuspended;
            var salary = !account.IsCentral && !suspended && account.ShiftSeconds >= qualifyingSeconds
                ? payScale.SalaryFor(account.JobId)
                : 0;

            if (entries.Length == 0 && salary == 0 && suspension == null)
                continue;

            // Copy what the background task needs; the account is cleared at round restart.
            var userId = account.UserId;
            var name = account.Name;

            saves.Add(Task.Run(() =>
            {
                var (paid, newBalance) = Db.CommitRound(profileId, roundId, entries, salary > 0 ? period : null, salary, suspension);
                if (paid > 0 && userId != null)
                    _tasks.RunOnMainThread(() => NotifyPaid(userId.Value, paid, newBalance));
            }).ContinueWith(t =>
            {
                if (t.IsFaulted)
                    Log.Error($"Failed to save the bank account of {name}: {t.Exception}");
            }));
        }

        _lastSave = Task.WhenAll(saves);
    }

    private void NotifyPaid(NetUserId userId, int paid, int newBalance)
    {
        if (_players.TryGetSessionById(userId, out var session))
        {
            _chat.DispatchServerMessage(session, Loc.GetString("kestrel-bank-salary-paid",
                ("amount", paid), ("balance", newBalance)));
        }
    }

    private void OnRoundRestart(RoundRestartCleanupEvent ev)
    {
        _generation++;
        _byKey.Clear();
        _byCard.Clear();
        _all.Clear();
        _nextNumber = FirstAccountNumber;
        _shiftAccumulator = 0;

        // Central Command's balance may have changed at round end: load it again once that's saved.
        LoadCentral();
    }

    #endregion
}

/// <summary>
/// Raised (broadcast) when an account is loaded or its balance, PIN or suspension changes, so open
/// ATM and bank console screens can refresh.
/// </summary>
[ByRefEvent]
public readonly record struct KestrelAccountChangedEvent(KestrelBankSystem.Account Account);
