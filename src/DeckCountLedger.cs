using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace YxDeckAtlas
{
    // Round snapshots are sparse. Keep the last reported value separate from the active dictionary.
    public sealed class DeckPoolState
    {
        readonly Dictionary<int, int> _latest = new Dictionary<int, int>();
        readonly Dictionary<int, int> _lastReported = new Dictionary<int, int>();
        internal readonly PoolEffects Effects = new PoolEffects();
        internal void Invalidate() { Version++; SaveVersion++; }
        string _owner;
        long _code, _begin;
        int _round;
        public int Version { get; private set; }
        public int SaveVersion { get; private set; }

        public enum MatchRead { Skip, Same, New }

        public MatchRead Bind(string owner, long code, long begin, int round)
        {
            if (string.IsNullOrEmpty(owner) || (code <= 0 && begin <= 0) || round <= 0) return MatchRead.Skip;
            bool same = string.Equals(owner, _owner, StringComparison.Ordinal) &&
                (code > 0 && _code > 0 ? code == _code : begin > 0 && begin == _begin);
            if (same && round < _round) return MatchRead.Skip;
            if (!same)
            {
                Clear();
                _owner = owner;
                _code = _begin = 0;
                _round = 0;
            }
            if (code > 0 && code != _code) { _code = code; SaveVersion++; }
            if (begin > 0 && begin != _begin) { _begin = begin; SaveVersion++; }
            if (round != _round) { _round = round; SaveVersion++; }
            return same ? MatchRead.Same : MatchRead.New;
        }

        public string Save()
        {
            if (string.IsNullOrEmpty(_owner)) return "";
            var b = new StringBuilder();
            b.Append(_owner).Append('|').Append(_code.ToString(CultureInfo.InvariantCulture)).Append('|')
                .Append(_begin.ToString(CultureInfo.InvariantCulture)).Append('|')
                .Append(_round.ToString(CultureInfo.InvariantCulture)).Append('|');
            foreach (KeyValuePair<int, int> pair in _lastReported)
                b.Append(pair.Key.ToString(CultureInfo.InvariantCulture)).Append(':')
                    .Append(pair.Value.ToString(CultureInfo.InvariantCulture)).Append(';');
            b.Append('|').Append(Effects.Save());
            return b.ToString();
        }

        public void Restore(string data)
        {
            if (string.IsNullOrEmpty(data) || data.Length > 64000) return;
            string[] fields = data.Split('|');
            long code, begin;
            int round;
            if ((fields.Length != 5 && fields.Length != 6) || !long.TryParse(fields[1], NumberStyles.None, CultureInfo.InvariantCulture, out code) ||
                !long.TryParse(fields[2], NumberStyles.None, CultureInfo.InvariantCulture, out begin) ||
                !int.TryParse(fields[3], NumberStyles.None, CultureInfo.InvariantCulture, out round) ||
                Bind(fields[0], code, begin, round) == MatchRead.Skip) return;
            if (fields.Length == 6) Effects.Restore(fields[5]);
            string[] rows = fields[4].Split(';');
            for (int i = 0; i < rows.Length; i++)
            {
                string[] pair = rows[i].Split(':');
                int key, value;
                if (pair.Length == 2 && int.TryParse(pair[0], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out key) &&
                    int.TryParse(pair[1], NumberStyles.None, CultureInfo.InvariantCulture, out value)) _lastReported[key] = value;
            }
            Version++;
        }
        public IEnumerable<int> Keys { get { return _lastReported.Keys; } }

        public void Observe(Dictionary<int, int> snapshot)
        {
            bool changed = _latest.Count != snapshot.Count;
            foreach (KeyValuePair<int, int> pair in snapshot)
            {
                int previous;
                if (!_latest.TryGetValue(pair.Key, out previous) || previous != pair.Value) changed = true;
            }
            if (!changed) return;
            _latest.Clear();
            foreach (KeyValuePair<int, int> pair in snapshot)
            {
                _latest[pair.Key] = pair.Value;
                int saved;
                if (!_lastReported.TryGetValue(pair.Key, out saved) || saved != pair.Value)
                {
                    _lastReported[pair.Key] = pair.Value;
                    SaveVersion++;
                }
            }
            Version++;
        }

        public bool TryGet(int key, out int value, out bool current)
        {
            current = _latest.TryGetValue(key, out value);
            return current || _lastReported.TryGetValue(key, out value);
        }

        public static bool IsUnlocked(int cardRealm, int playerRealm)
        {
            return cardRealm > 0 && cardRealm <= playerRealm;
        }

        public static int ResolveCount(bool reported, int official, int initial)
        {
            return reported ? official : initial;
        }

        public void Clear()
        {
            Effects.Reset();
            _latest.Clear();
            _lastReported.Clear();
            Version++;
        }
    }
    public static class DeckCountKeyRules
    {
        public static int Resolve(int cardId, int baseCardId, bool baseConfigExists, bool isTransfer,
            int linkedBaseCardId, bool linkedBaseConfigExists)
        {
            int key = baseCardId;
            bool keyExists = baseConfigExists;
            if (baseConfigExists && isTransfer && linkedBaseCardId > 0 && linkedBaseConfigExists && linkedBaseCardId < baseCardId)
            {
                key = linkedBaseCardId;
                keyExists = true;
            }

            if (key == cardId || !keyExists) return cardId;
            return key;
        }
    }

    public static class DeckLibraryOrder
    {
        public static int RealmAtSlot(int slots, int slot)
        {
            return slots - slot;
        }

        public static int Compare(int leftRealm, int leftCategory, int leftCount, int leftId,
            int rightRealm, int rightCategory, int rightCount, int rightId)
        {
            int order = rightRealm.CompareTo(leftRealm);
            if (order == 0) order = leftCategory.CompareTo(rightCategory);
            if (order == 0 && (leftCount == 0) != (rightCount == 0)) return leftCount == 0 ? 1 : -1;
            return order == 0 ? leftId.CompareTo(rightId) : order;
        }
    }

    public static class DeckLibraryPolicy
    {
        public static bool CanObserve(bool isSelf, bool isObserver, bool isReview)
        {
            return isSelf && !isObserver && !isReview;
        }

        public static bool CanOpen(bool isPlacement, bool isOwnMatch, bool isAlive, bool isSettled)
        {
            return isPlacement && isOwnMatch && isAlive && !isSettled;
        }
    }
}


