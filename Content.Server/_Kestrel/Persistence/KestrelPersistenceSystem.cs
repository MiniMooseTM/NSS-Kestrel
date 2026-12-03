// SPDX-License-Identifier: AGPL-3.0-or-later

using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Content.Server.CriminalRecords.Systems;
using Content.Server.Database;
using Content.Server.GameTicking;
using Content.Server.Preferences.Managers;
using Content.Server.StationRecords.Systems;
using Content.Shared._Kestrel.Sentencing;
using Content.Shared.Access.Systems;
using Content.Shared.CriminalRecords;
using Content.Shared.GameTicking;
using Content.Shared.Mind;
using Content.Shared.Roles;
using Content.Shared.StationRecords;
using Robust.Shared.Asynchronous;
using Robust.Shared.ContentPack;
using Robust.Shared.Network;

namespace Content.Server._Kestrel.Persistence;

/// <summary>
/// Carries convictions over between rounds.
/// </summary>
/// <remarks>
/// The round, start to finish:
/// 1. A player spawns as one of their saved characters (PlayerSpawnCompleteEvent). We ask Goob's
///    database for that character's profile id, which never changes, even when the character is
///    renamed. With it we load the character's saved convictions and add each one to their
///    criminal record as a "[Prior, round N, date]" line, so security see it in the normal console.
/// 2. Sentencing at the sentencing console queues a conviction here (<see cref="QueueConviction"/>).
///    Nothing is written to the database yet.
/// 3. When the round ends (PostRound), queued convictions are saved, except those of anyone who was
///    an antagonist at any point this round. That includes crimes from before they became one,
///    because the whole round is non-canon for them.
/// 4. At round restart everything here is cleared. If the server crashes mid-round, nothing from
///    that round is saved (accepted; it matches "the round didn't happen").
///
/// The database is touched only on background threads (Task.Run); results come back to the game
/// thread through ITaskManager.RunOnMainThread, because entities may only be used from there.
/// A round counter (<see cref="_generation"/>) drops results that arrive after a round restart.
/// </remarks>
public sealed class KestrelPersistenceSystem : EntitySystem
{
    [Dependency] private readonly CriminalRecordsSystem _criminalRecords = default!;
    [Dependency] private readonly IServerDbManager _db = default!;
    [Dependency] private readonly SharedIdCardSystem _idCard = default!;
    [Dependency] private readonly SharedMindSystem _mind = default!;
    [Dependency] private readonly IServerPreferencesManager _prefs = default!;
    [Dependency] private readonly IResourceManager _res = default!;
    [Dependency] private readonly SharedRoleSystem _roles = default!;
    [Dependency] private readonly StationRecordsSystem _records = default!;
    [Dependency] private readonly ITaskManager _tasks = default!;
    [Dependency] private readonly GameTicker _ticker = default!;

    /// <summary>
    /// Kestrel's own database. Created once when the server starts.
    /// </summary>
    public KestrelDatabase Database { get; private set; } = default!;

    /// <summary>
    /// A character in this round whose record we know: which saved character it is, and which
    /// prior lines we put on their criminal record (by conviction id), so an expunge can take the
    /// line off again straight away.
    /// </summary>
    private sealed class TrackedCharacter
    {
        public required int ProfileId;
        public required NetUserId UserId;
        public required string Name;
        public EntityUid? MindId;
        public readonly Dictionary<long, string> InjectedLines = new();
    }

    private readonly Dictionary<StationRecordKey, TrackedCharacter> _tracked = new();

    /// <summary>
    /// Convictions handed out this round, saved at round end.
    /// </summary>
    private readonly List<(StationRecordKey Key, KestrelConviction Conviction)> _pending = new();

    /// <summary>
    /// Minds that have been an antagonist at any point this round.
    /// </summary>
    private readonly HashSet<EntityUid> _antagMinds = new();

    private int _generation;

    public override void Initialize()
    {
        base.Initialize();

        // No data folder means an integration test: use a throwaway in-memory database.
        var path = _res.UserData.RootDir == null ? null : Path.Combine(_res.UserData.RootDir, "kestrel.db");
        Database = new KestrelDatabase(path);
        Database.Initialize();

        SubscribeLocalEvent<PlayerSpawnCompleteEvent>(OnPlayerSpawn);
        SubscribeLocalEvent<RoleAddedEvent>(OnRoleAdded);
        SubscribeLocalEvent<GameRunLevelChangedEvent>(OnRunLevelChanged);
        SubscribeLocalEvent<RoundRestartCleanupEvent>(OnRoundRestart);
    }

    #region Spawning: find the character and load their priors

    private void OnPlayerSpawn(PlayerSpawnCompleteEvent ev)
    {
        // Which slot was played? Compare by reference: if the game had to replace the character
        // with a random one (e.g. a species-locked job), it won't be in their saved characters
        // at all, and there's nothing to carry over.
        var prefs = _prefs.GetPreferences(ev.Player.UserId);
        int? slot = null;
        foreach (var (index, profile) in prefs.Characters)
        {
            if (ReferenceEquals(profile, ev.Profile))
            {
                slot = index;
                break;
            }
        }

        if (slot == null)
            return;

        var mob = ev.Mob;
        var station = ev.Station;
        var userId = ev.Player.UserId;
        var name = ev.Profile.Name;
        var jobId = ev.JobId;
        var generation = _generation;

        // Database work off the game thread, then back on it to touch entities.
        Task.Run(async () =>
        {
            var profileId = await _db.KestrelGetProfileIdAsync(userId, slot.Value);
            if (profileId == null)
                return;

            Database.TouchCharacter(profileId.Value, userId.UserId, name);
            var priors = Database.GetConvictions(profileId.Value);

            _tasks.RunOnMainThread(() =>
            {
                if (generation != _generation || Deleted(mob))
                    return;

                OnCharacterLoaded(mob, station, userId, name, jobId, profileId.Value, priors);
            });
        }).ContinueWith(t => Log.Error($"Failed to load Kestrel records for {name}: {t.Exception}"),
            TaskContinuationOptions.OnlyOnFaulted);
    }

    private void OnCharacterLoaded(
        EntityUid mob,
        EntityUid station,
        NetUserId userId,
        string name,
        string? jobId,
        int profileId,
        List<KestrelConviction> priors)
    {
        if (FindRecordKey(mob, station, name) is not { } key)
            return;

        var tracked = new TrackedCharacter
        {
            ProfileId = profileId,
            UserId = userId,
            Name = name,
            MindId = _mind.TryGetMind(mob, out var mindId, out _) ? mindId : null,
        };
        _tracked[key] = tracked;

        foreach (var prior in priors)
        {
            var line = PriorLine(prior);
            // Time zero: the line is older than this round, so it sorts first in the console.
            if (_criminalRecords.TryAddHistory(key, new CrimeHistory(TimeSpan.Zero, line, prior.Officer)))
                tracked.InjectedLines[prior.Id] = line;
        }

        if (priors.Count > 0)
            _records.Synchronize(key);

        // Let other Kestrel systems (the bank) know this record is a saved character.
        var ev = new KestrelCharacterLoadedEvent(key, profileId, userId, name, jobId, mob);
        RaiseLocalEvent(ref ev);
    }

    /// <summary>
    /// The station record for a freshly spawned mob: from the ID card it spawned with, or by name.
    /// </summary>
    private StationRecordKey? FindRecordKey(EntityUid mob, EntityUid station, string name)
    {
        if (_idCard.TryFindIdCard(mob, out var card)
            && CompOrNull<StationRecordKeyStorageComponent>(card)?.Key is { } key)
            return key;

        return _records.GetRecordByName(station, name) is { } id ? new StationRecordKey(id, station) : null;
    }

    /// <summary>
    /// How a saved conviction reads on a criminal record.
    /// </summary>
    public string PriorLine(KestrelConviction c)
    {
        return Loc.GetString("kestrel-persistence-prior-line",
            ("round", c.RoundId),
            ("date", c.DateUtc.ToString("yyyy-MM-dd")),
            ("charges", c.Charges),
            ("sentence", c.Sentence),
            ("felony", c.Felony ? "yes" : "no"));
    }

    #endregion

    #region During the round

    private void OnRoleAdded(RoleAddedEvent ev)
    {
        if (_roles.MindIsAntagonist(ev.MindId))
            _antagMinds.Add(ev.MindId);
    }

    /// <summary>
    /// True if the character behind this record has been an antagonist at any point this round,
    /// so nothing they did this round should be saved.
    /// </summary>
    public bool WasAntagonist(StationRecordKey key)
    {
        return _tracked.TryGetValue(key, out var tracked) && WasAntagonist(tracked);
    }

    /// <summary>
    /// True if this mind has been an antagonist at any point this round. Used for things a
    /// person did (like moving money at the bank console), rather than things done to them.
    /// </summary>
    public bool WasMindAntagonist(EntityUid mindId)
    {
        return _antagMinds.Contains(mindId) || (!Deleted(mindId) && _roles.MindIsAntagonist(mindId));
    }

    /// <summary>
    /// The saved character behind a station record, if it has one.
    /// </summary>
    public bool TryGetProfileId(StationRecordKey key, out int profileId)
    {
        if (_tracked.TryGetValue(key, out var tracked))
        {
            profileId = tracked.ProfileId;
            return true;
        }

        profileId = 0;
        return false;
    }

    /// <summary>
    /// Called by the sentencing console. The conviction is saved at round end, if the character
    /// is a saved character and was never an antagonist this round.
    /// </summary>
    public void QueueConviction(
        StationRecordKey key,
        string charges,
        KestrelRegulationSeverity severity,
        string sentence,
        bool felony,
        string officer,
        string notes)
    {
        if (!_tracked.TryGetValue(key, out var tracked))
            return;

        _pending.Add((key, new KestrelConviction(
            0,
            tracked.ProfileId,
            tracked.Name,
            _ticker.RoundId,
            DateTime.UtcNow,
            charges,
            (int) severity,
            sentence,
            felony,
            officer,
            notes,
            null,
            null,
            null)));
    }

    /// <summary>
    /// Loads a character's saved convictions in the background and hands them to
    /// <paramref name="onLoaded"/> on the game thread (skipped if the round restarts first).
    /// </summary>
    public void LoadConvictions(int profileId, bool includeExpunged, Action<List<KestrelConviction>> onLoaded)
    {
        var generation = _generation;
        Task.Run(() =>
        {
            var list = Database.GetConvictions(profileId, includeExpunged);
            _tasks.RunOnMainThread(() =>
            {
                if (generation == _generation)
                    onLoaded(list);
            });
        }).ContinueWith(t => Log.Error($"Failed to load Kestrel convictions: {t.Exception}"),
            TaskContinuationOptions.OnlyOnFaulted);
    }

    /// <summary>
    /// Expunges a saved conviction (who and why go in the audit table), then takes its line off
    /// any criminal record in this round. <paramref name="onDone"/> gets whether it worked.
    /// Permission checks are the caller's job.
    /// </summary>
    public void Expunge(long convictionId, string actor, string reason, Action<bool>? onDone = null)
    {
        Task.Run(() =>
        {
            var ok = Database.Expunge(convictionId, actor, reason);
            _tasks.RunOnMainThread(() =>
            {
                if (ok)
                    RemoveInjectedLine(convictionId);
                onDone?.Invoke(ok);
            });
        }).ContinueWith(t => Log.Error($"Failed to expunge Kestrel conviction {convictionId}: {t.Exception}"),
            TaskContinuationOptions.OnlyOnFaulted);
    }

    private void RemoveInjectedLine(long convictionId)
    {
        foreach (var (key, tracked) in _tracked)
        {
            if (!tracked.InjectedLines.Remove(convictionId, out var line)
                || !_records.TryGetRecord<CriminalRecord>(key, out var record))
                continue;

            var index = record.History.FindIndex(h => h.Crime == line);
            if (index >= 0 && _criminalRecords.TryDeleteHistory(key, (uint) index))
                _records.Synchronize(key);
        }
    }

    #endregion

    #region Round end

    private void OnRunLevelChanged(GameRunLevelChangedEvent ev)
    {
        // A normal round end (endround, or the shuttle arriving at CentComm) goes through the
        // round-end screen (PostRound). An admin "restartroundnow" skips it and goes straight from
        // InRound to the lobby, so save then too. PostRound -> lobby isn't saved twice.
        if (ev.New == GameRunLevel.PostRound
            || (ev.New == GameRunLevel.PreRoundLobby && ev.Old == GameRunLevel.InRound))
            SaveRound();
    }

    private void SaveRound()
    {
        var toSave = new List<KestrelConviction>();
        foreach (var (key, conviction) in _pending)
        {
            if (!_tracked.TryGetValue(key, out var tracked) || WasAntagonist(tracked))
                continue;

            toSave.Add(conviction);
        }

        var skipped = _pending.Count - toSave.Count;
        _pending.Clear();

        if (toSave.Count == 0)
            return;

        Log.Info($"Saving {toSave.Count} conviction(s) for round {_ticker.RoundId}; {skipped} skipped (antagonists).");
        Task.Run(() => Database.AddConvictions(toSave))
            .ContinueWith(t => Log.Error($"Failed to save Kestrel convictions: {t.Exception}"),
                TaskContinuationOptions.OnlyOnFaulted);
    }

    /// <summary>
    /// Antagonist at any point this round. Checked both ways: a role we saw being added, or one
    /// they hold now (covers roles given before we were tracking them).
    /// </summary>
    private bool WasAntagonist(TrackedCharacter tracked)
    {
        if (tracked.MindId is not { } mindId)
            return false;

        return _antagMinds.Contains(mindId) || (!Deleted(mindId) && _roles.MindIsAntagonist(mindId));
    }

    private void OnRoundRestart(RoundRestartCleanupEvent ev)
    {
        _generation++;
        _tracked.Clear();
        _pending.Clear();
        _antagMinds.Clear();
    }

    #endregion
}

/// <summary>
/// Raised (broadcast) once a spawned player is matched to their saved character and that
/// character's station record.
/// </summary>
[ByRefEvent]
public readonly record struct KestrelCharacterLoadedEvent(
    StationRecordKey Key,
    int ProfileId,
    NetUserId UserId,
    string Name,
    string? JobId,
    EntityUid Mob);
