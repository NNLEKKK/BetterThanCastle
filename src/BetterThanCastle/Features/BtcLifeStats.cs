using System;
using System.Globalization;
using System.IO;

namespace BetterThanCastle
{
    /// <summary>
    /// Overall statistics of this player (General tab, fold "Overall statistics"): hours inside matches, hours inside multiplayer
    /// matches with other real players, number of such matches. Fed once per second from the BtcActivity snapshot (no per-frame
    /// work), kept in configs/life-stats.txt ("key=value", written once a minute and when a match ends). Local only.
    /// Counted: a loaded match (playing, paused, spectating, away). Not counted: menu, lobby, loading, result screen, map editor,
    /// replays, micro duel, aim training. A multiplayer match counts once it had 60 s with at least one other real player
    /// (the replay recorder is not a player); a rejoin into the same map within 10 min is the same match.
    /// </summary>
    internal static class BtcLifeStats
    {
        private const float MatchAfter = 60f;
        internal static double MatchSec, MpSec;
        internal static int MpMatches;
        private static bool _loaded, _dirty, _wasIn;
        private static float _last = -1f, _saveAt, _curMp;
        private static bool _curCounted;
        private static string _countedMap = "";
        private static float _countedAt = -1000f;

        private static string FilePath { get { return BtcPaths.Config("life-stats.txt"); } }

        private static void Load()
        {
            if (_loaded) return;
            _loaded = true;
            try
            {
                if (!File.Exists(FilePath)) return;
                foreach (string line in File.ReadAllLines(FilePath))
                {
                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    string k = line.Substring(0, eq).Trim(), v = line.Substring(eq + 1).Trim();
                    double d;
                    if (!double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) continue;
                    if (k == "matchSec") MatchSec = d;
                    else if (k == "mpSec") MpSec = d;
                    else if (k == "mpMatches") MpMatches = (int)d;
                }
            }
            catch (Exception e) { BtcLog.Warn("LifeStats", "load: " + e.Message); }
        }

        private static void Save()
        {
            _dirty = false;
            try
            {
                File.WriteAllLines(FilePath, new[]
                {
                    "matchSec=" + MatchSec.ToString("0", CultureInfo.InvariantCulture),
                    "mpSec=" + MpSec.ToString("0", CultureInfo.InvariantCulture),
                    "mpMatches=" + MpMatches.ToString(CultureInfo.InvariantCulture)
                });
            }
            catch (Exception e) { BtcLog.Warn("LifeStats", "save: " + e.Message); }
        }

        /// <summary>BtcActivity.Refresh, once per second.</summary>
        internal static void Tick(BtcActivity.Snap s, bool inGame, int others, float now)
        {
            Load();
            float dt = _last < 0f ? 0f : Math.Min(Math.Max(now - _last, 0f), 5f);
            _last = now;
            BtcActivity.Kind k = s.Kind;
            bool inMatch = inGame && (k == BtcActivity.Kind.Match || k == BtcActivity.Kind.Paused || k == BtcActivity.Kind.Spectate || k == BtcActivity.Kind.Afk);
            if (inMatch && dt > 0f)
            {
                MatchSec += dt;
                if (s.Multiplayer && others > 0)
                {
                    MpSec += dt;
                    _curMp += dt;
                    if (!_curCounted && _curMp >= MatchAfter)
                    {
                        _curCounted = true;
                        // the same map again within 10 min: a rejoin into the running match, not a new one
                        if (s.Map != _countedMap || now - _countedAt > 600f) MpMatches++;
                        _countedMap = s.Map; _countedAt = now;
                    }
                    else if (_curCounted) _countedAt = now;
                }
                _dirty = true;
            }
            if (!inGame) { _curMp = 0f; _curCounted = false; }
            if (inMatch && !_wasIn) { try { BtcMapStore.Played(BtcMapCatalog.KeyOf(GameParam.Map)); } catch (Exception) { } }   // Maps tab: recent list
            bool end = _wasIn && !inMatch;
            _wasIn = inMatch;
            if (_dirty && (end || now >= _saveAt)) { _saveAt = now + 60f; Save(); }
        }

        internal static void Flush() { if (_dirty) Save(); }

        internal static string Hours(double sec)
        {
            double h = sec / 3600.0;
            string n = h < 10.0 ? h.ToString("0.0", CultureInfo.InvariantCulture) : h.ToString("0", CultureInfo.InvariantCulture);
            return BtcReplayUI.T(n + " h", n.Replace('.', ',') + " ч");
        }

        internal static void EnsureLoaded() { Load(); }
    }
}
