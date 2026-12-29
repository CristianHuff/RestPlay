using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using RestPlay.Models;

namespace RestPlay.Services
{
    public sealed class PlaytimeTrackerService
    {
        private readonly string _dataDirectory;
        private readonly string _playtimeFilePath;
        private readonly object _sync = new object();
        private PlaytimeDatabase _db = new PlaytimeDatabase();
        private List<InstalledGame> _knownGames = new List<InstalledGame>();

        private PlaySessionRecord? _activeSession;
        private int _activePid;
        private int _secondsSinceLastSave;

        public event Action? PlaytimeChanged;

        public PlaytimeTrackerService(string? dataDirectory = null)
        {
            _dataDirectory = dataDirectory ?? AppSettings.GetDefaultDataDirectory();
            _playtimeFilePath = Path.Combine(_dataDirectory, "playtime.json");
            Directory.CreateDirectory(_dataDirectory);
            Load();
        }

        public void UpdateKnownGames(IEnumerable<InstalledGame> games)
        {
            lock (_sync)
            {
                _knownGames = games?.ToList() ?? new List<InstalledGame>();
            }
        }

        public static string BuildGameKey(InstalledGame game)
        {
            if (game == null)
                return string.Empty;

            if (!string.IsNullOrWhiteSpace(game.ProductId))
                return $"{game.Store.ToLowerInvariant()}:{game.ProductId.Trim()}";

            if (!string.IsNullOrWhiteSpace(game.ExecutablePath))
                return $"exe:{game.ExecutablePath.Trim().ToLowerInvariant()}";

            return $"title:{GameArtworkResolver.NormalizeTitle(game.Name)}";
        }

        public static string BuildGameKey(string storeName, string windowTitle, string executablePath)
        {
            if (!string.IsNullOrWhiteSpace(executablePath))
                return $"exe:{executablePath.Trim().ToLowerInvariant()}";

            string norm = GameArtworkResolver.NormalizeTitle(windowTitle);
            if (!string.IsNullOrWhiteSpace(norm))
                return $"title:{norm}";

            return $"{storeName.ToLowerInvariant()}:unknown";
        }

        public bool TryMatchKnownGame(TrackedWindowInfo info, out InstalledGame? matchedGame)
        {
            matchedGame = null;
            if (info == null)
                return false;

            lock (_sync)
            {
                if (!string.IsNullOrWhiteSpace(info.ExecutablePath))
                {
                    string exeLower = info.ExecutablePath.Trim();
                    matchedGame = _knownGames.FirstOrDefault(g =>
                        !g.IsUtility &&
                        !string.IsNullOrWhiteSpace(g.ExecutablePath) &&
                        string.Equals(g.ExecutablePath.Trim(), exeLower, StringComparison.OrdinalIgnoreCase));

                    if (matchedGame == null)
                    {
                        matchedGame = _knownGames.FirstOrDefault(g =>
                            !g.IsUtility &&
                            !string.IsNullOrWhiteSpace(g.InstallLocation) &&
                            exeLower.StartsWith(g.InstallLocation.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase));
                    }
                }

                if (matchedGame == null && !string.IsNullOrWhiteSpace(info.WindowTitle))
                {
                    string normTitle = GameArtworkResolver.NormalizeTitle(info.WindowTitle);
                    if (!string.IsNullOrWhiteSpace(normTitle))
                    {
                        matchedGame = _knownGames.FirstOrDefault(g =>
                            !g.IsUtility &&
                            string.Equals(GameArtworkResolver.NormalizeTitle(g.Name), normTitle, StringComparison.OrdinalIgnoreCase));
                    }
                }
            }

            return matchedGame != null;
        }

        public void TickOneSecond(
            TrackedWindowInfo? foregroundInfo,
            IReadOnlyList<SuspendedSlot> pausedSlots,
            bool isSessionLocked,
            bool isConsoleSession,
            Func<int, bool>? processAliveOverride = null)
        {
            bool changed = false;
            bool shouldSave = false;

            lock (_sync)
            {
                if (_activeSession != null)
                {
                    bool paused = pausedSlots.Any(s => s.ProcessId == _activePid);
                    bool alive = processAliveOverride != null
                        ? processAliveOverride(_activePid)
                        : IsProcessAlive(_activePid);

                    if (paused || !alive)
                    {
                        CommitActiveSessionUnsafe();
                        changed = true;
                        shouldSave = true;
                    }
                    else if (!isSessionLocked && isConsoleSession)
                    {
                        _activeSession.ActiveSeconds++;
                        _activeSession.EndedAtUtc = DateTime.UtcNow;
                        _secondsSinceLastSave++;
                        if (_secondsSinceLastSave >= 30)
                        {
                            shouldSave = true;
                            _secondsSinceLastSave = 0;
                        }
                    }
                }

                if (_activeSession == null &&
                    foregroundInfo != null &&
                    !isSessionLocked &&
                    isConsoleSession &&
                    pausedSlots.All(s => s.ProcessId != foregroundInfo.ProcessId))
                {
                    if (TryMatchKnownGame(foregroundInfo, out var matchedGame) && matchedGame != null)
                    {
                        _activePid = foregroundInfo.ProcessId;
                        _activeSession = new PlaySessionRecord
                        {
                            Id = Guid.NewGuid().ToString("N"),
                            GameKey = BuildGameKey(matchedGame),
                            GameTitle = matchedGame.Name,
                            StoreName = matchedGame.Store,
                            ExecutablePath = foregroundInfo.ExecutablePath,
                            StartedAtUtc = DateTime.UtcNow,
                            EndedAtUtc = DateTime.UtcNow,
                            ActiveSeconds = 1,
                            IsLiveSession = true
                        };
                        _secondsSinceLastSave = 0;
                        changed = true;
                    }
                }

                if (shouldSave)
                {
                    SaveUnsafe();
                }
            }

            if (changed)
                PlaytimeChanged?.Invoke();
        }

        public void FinalizeSessionForProcess(int pid)
        {
            bool changed = false;
            lock (_sync)
            {
                if (_activeSession != null && _activePid == pid)
                {
                    CommitActiveSessionUnsafe();
                    SaveUnsafe();
                    changed = true;
                }
            }

            if (changed)
                PlaytimeChanged?.Invoke();
        }

        public void FlushAndStop()
        {
            bool changed = false;
            lock (_sync)
            {
                if (_activeSession != null)
                {
                    CommitActiveSessionUnsafe();
                    SaveUnsafe();
                    changed = true;
                }
            }

            if (changed)
                PlaytimeChanged?.Invoke();
        }

        public long GetTotalSecondsForGame(InstalledGame game)
        {
            if (game == null)
                return 0;

            string key = BuildGameKey(game);
            return GetTotalSecondsByKey(key);
        }

        public long GetTotalSecondsByKey(string gameKey)
        {
            if (string.IsNullOrWhiteSpace(gameKey))
                return 0;

            lock (_sync)
            {
                long total = _db.Sessions
                    .Where(s => string.Equals(s.GameKey, gameKey, StringComparison.OrdinalIgnoreCase))
                    .Sum(s => s.ActiveSeconds);

                if (_activeSession != null &&
                    string.Equals(_activeSession.GameKey, gameKey, StringComparison.OrdinalIgnoreCase))
                {
                    total += _activeSession.ActiveSeconds;
                }

                return total;
            }
        }

        public DateTime? GetLastPlayedUtcForGame(InstalledGame game)
        {
            if (game == null)
                return null;

            string key = BuildGameKey(game);
            lock (_sync)
            {
                DateTime? latest = _db.Sessions
                    .Where(s => string.Equals(s.GameKey, key, StringComparison.OrdinalIgnoreCase))
                    .Select(s => (DateTime?)s.EndedAtUtc)
                    .OrderByDescending(d => d)
                    .FirstOrDefault();

                if (_activeSession != null &&
                    string.Equals(_activeSession.GameKey, key, StringComparison.OrdinalIgnoreCase))
                {
                    if (!latest.HasValue || _activeSession.EndedAtUtc > latest.Value)
                        latest = _activeSession.EndedAtUtc;
                }

                return latest;
            }
        }

        public (long SessionSeconds, long TotalSeconds) GetCurrentLiveSessionInfo(int pid)
        {
            lock (_sync)
            {
                if (_activeSession != null && _activePid == pid)
                {
                    long total = _db.Sessions
                        .Where(s => string.Equals(s.GameKey, _activeSession.GameKey, StringComparison.OrdinalIgnoreCase))
                        .Sum(s => s.ActiveSeconds) + _activeSession.ActiveSeconds;
                    return (_activeSession.ActiveSeconds, total);
                }

                return (0, 0);
            }
        }

        public List<PlaySessionRecord> GetAllSessionsSnapshot(string? filterGameKey = null)
        {
            lock (_sync)
            {
                var list = new List<PlaySessionRecord>();

                if (_activeSession != null && _activeSession.ActiveSeconds > 0 &&
                    (string.IsNullOrWhiteSpace(filterGameKey) ||
                     string.Equals(_activeSession.GameKey, filterGameKey, StringComparison.OrdinalIgnoreCase)))
                {
                    list.Add(CloneRecord(_activeSession, isLive: true));
                }

                var saved = _db.Sessions.AsEnumerable();
                if (!string.IsNullOrWhiteSpace(filterGameKey))
                {
                    saved = saved.Where(s =>
                        string.Equals(s.GameKey, filterGameKey, StringComparison.OrdinalIgnoreCase));
                }

                list.AddRange(saved
                    .OrderByDescending(s => s.StartedAtUtc)
                    .Select(s => CloneRecord(s, isLive: false)));

                return list;
            }
        }

        public bool UpdateSession(string sessionId, long newActiveSeconds, string newNote)
        {
            if (string.IsNullOrWhiteSpace(sessionId) || newActiveSeconds < 0)
                return false;

            bool updated = false;
            lock (_sync)
            {
                if (_activeSession != null && string.Equals(_activeSession.Id, sessionId, StringComparison.OrdinalIgnoreCase))
                {
                    _activeSession.ActiveSeconds = newActiveSeconds;
                    _activeSession.Note = newNote?.Trim() ?? string.Empty;
                    updated = true;
                }
                else
                {
                    var found = _db.Sessions.FirstOrDefault(s =>
                        string.Equals(s.Id, sessionId, StringComparison.OrdinalIgnoreCase));
                    if (found != null)
                    {
                        found.ActiveSeconds = newActiveSeconds;
                        found.Note = newNote?.Trim() ?? string.Empty;
                        updated = true;
                    }
                }

                if (updated)
                    SaveUnsafe();
            }

            if (updated)
                PlaytimeChanged?.Invoke();
            return updated;
        }

        public bool DeleteSession(string sessionId)
        {
            if (string.IsNullOrWhiteSpace(sessionId))
                return false;

            bool removed = false;
            lock (_sync)
            {
                if (_activeSession != null && string.Equals(_activeSession.Id, sessionId, StringComparison.OrdinalIgnoreCase))
                {
                    _activeSession = null;
                    _activePid = 0;
                    _secondsSinceLastSave = 0;
                    removed = true;
                }
                else
                {
                    int count = _db.Sessions.RemoveAll(s =>
                        string.Equals(s.Id, sessionId, StringComparison.OrdinalIgnoreCase));
                    removed = count > 0;
                }

                if (removed)
                    SaveUnsafe();
            }

            if (removed)
                PlaytimeChanged?.Invoke();
            return removed;
        }

        public int DeleteShortTestSessions(long maxSeconds = 300)
        {
            int removed;
            lock (_sync)
            {
                removed = _db.Sessions.RemoveAll(s => s.ActiveSeconds < maxSeconds);
                if (removed > 0)
                    SaveUnsafe();
            }

            if (removed > 0)
                PlaytimeChanged?.Invoke();
            return removed;
        }

        public PlaySessionRecord AddManualSession(InstalledGame game, long activeSeconds, string note)
        {
            long safeSeconds = Math.Max(0, activeSeconds);
            DateTime now = DateTime.UtcNow;
            var record = new PlaySessionRecord
            {
                Id = Guid.NewGuid().ToString("N"),
                GameKey = BuildGameKey(game),
                GameTitle = game.Name,
                StoreName = game.Store,
                ExecutablePath = game.ExecutablePath,
                StartedAtUtc = now.AddSeconds(-safeSeconds),
                EndedAtUtc = now,
                ActiveSeconds = safeSeconds,
                Note = note?.Trim() ?? string.Empty,
                IsLiveSession = false
            };

            lock (_sync)
            {
                _db.Sessions.Add(record);
                SaveUnsafe();
            }

            PlaytimeChanged?.Invoke();
            return CloneRecord(record, isLive: false);
        }

        public int GetSessionCountForGame(InstalledGame game)
        {
            if (game == null)
                return 0;

            string key = BuildGameKey(game);
            lock (_sync)
            {
                int count = _db.Sessions.Count(s => string.Equals(s.GameKey, key, StringComparison.OrdinalIgnoreCase));
                if (_activeSession != null &&
                    _activeSession.ActiveSeconds > 0 &&
                    string.Equals(_activeSession.GameKey, key, StringComparison.OrdinalIgnoreCase))
                {
                    count++;
                }
                return count;
            }
        }

        public void ApplyStatsToGames(IEnumerable<InstalledGame> games)
        {
            foreach (var game in games)
            {
                game.TotalPlayedSeconds = GetTotalSecondsForGame(game);
                game.SessionCount = GetSessionCountForGame(game);
                game.LastPlayedUtc = GetLastPlayedUtcForGame(game);
            }
        }

        private void CommitActiveSessionUnsafe()
        {
            if (_activeSession == null)
                return;

            if (_activeSession.ActiveSeconds > 0)
            {
                _activeSession.IsLiveSession = false;
                _activeSession.EndedAtUtc = DateTime.UtcNow;
                _db.Sessions.Add(_activeSession);
            }

            _activeSession = null;
            _activePid = 0;
            _secondsSinceLastSave = 0;
        }

        private void Load()
        {
            try
            {
                if (!File.Exists(_playtimeFilePath))
                    return;

                string json = File.ReadAllText(_playtimeFilePath);
                var loaded = JsonSerializer.Deserialize<PlaytimeDatabase>(json);
                if (loaded?.Sessions != null)
                    _db = loaded;
            }
            catch
            {
                _db = new PlaytimeDatabase();
            }
        }

        private void SaveUnsafe()
        {
            try
            {
                var options = new JsonSerializerOptions { WriteIndented = true };
                var snapshot = new PlaytimeDatabase
                {
                    Sessions = _db.Sessions.ToList()
                };

                // Inclui a sessão ativa no arquivo para sobreviver a queda de energia / kill abrupto.
                if (_activeSession != null && _activeSession.ActiveSeconds > 0)
                {
                    var liveCopy = CloneRecord(_activeSession, isLive: false);
                    snapshot.Sessions.Add(liveCopy);
                }

                string tempPath = _playtimeFilePath + ".tmp";
                File.WriteAllText(tempPath, JsonSerializer.Serialize(snapshot, options));
                File.Move(tempPath, _playtimeFilePath, overwrite: true);
            }
            catch
            {
                // Best effort persistence.
            }
        }

        private static PlaySessionRecord CloneRecord(PlaySessionRecord src, bool isLive) => new PlaySessionRecord
        {
            Id = src.Id,
            GameKey = src.GameKey,
            GameTitle = src.GameTitle,
            StoreName = src.StoreName,
            ExecutablePath = src.ExecutablePath,
            StartedAtUtc = src.StartedAtUtc,
            EndedAtUtc = src.EndedAtUtc,
            ActiveSeconds = src.ActiveSeconds,
            Note = src.Note,
            IsLiveSession = isLive
        };

        private static bool IsProcessAlive(int pid)
        {
            if (pid <= 0)
                return false;

            try
            {
                using var proc = Process.GetProcessById(pid);
                return !proc.HasExited;
            }
            catch
            {
                return false;
            }
        }
    }
}
