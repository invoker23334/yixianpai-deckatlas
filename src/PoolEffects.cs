using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Proto;

namespace YxDeckAtlas
{
    // Only hold targets until a successful use is observed. No hand or board history is saved.
    internal sealed class PoolEffects
    {
        static readonly int[] Actions = {16001,2016,7062,24007,25014,24009,25009,26005,15022,16019,25001,26004};
        readonly Dictionary<int,int> _uses = new Dictionary<int,int>();
        readonly Dictionary<int,int> _estimate = new Dictionary<int,int>();
        readonly Dictionary<int,int> _stock = new Dictionary<int,int>();
        int _round, _realm, _career, _floor, _pending, _target, _second, _third;
        bool _bottle, _uncertain;
        readonly List<int> _held = new List<int>();
        readonly List<int> _nextHeld = new List<int>();
        bool _haveHoldings;
        // Prior public pool membership and local holdings are used only to confirm
        // a receipt. Never persist a list of cards held by the player.
        void Collect(List<int> ids)
        {
            if (ids == null) return;
            foreach (int id in ids) if (id > 0) _nextHeld.Add(DeckAtlasMod.OfficialCountKey(id));
        }

        static bool IsChoice(int id)
        {
            return id == 15022 || id == 16019 || id == 25001 || id == 26004 || id == 28002;
        }

        void ConfirmDraws(GameStatus status, BattlePlayerData me, DeckPoolState pool, ref List<DeckPoolEntry> rows)
        {
            var data = status.playerPrivateData;
            var season = data.xianMoData;
            if (season.strategies == null || data.handCards == null || data.usedCards == null) return;
            _nextHeld.Clear();
            Collect(data.handCards);
            Collect(data.usedCards);
            BattleTalentData bottle;
            if (data.talentDatas != null && data.talentDatas.TryGetValue(199,out bottle) && bottle != null)
                Collect(bottle.commonParams);
            if (_haveHoldings && (status.round == _round || status.round == _round + 1))
            {
                foreach (var item in season.strategies)
                {
                    if (item == null || item.selected <= 0) continue;
                    int id = item.selected, raw = 0;
                    if (IsChoice(id))
                    {
                        if (season.tempDatas == null || !season.tempDatas.TryGetValue(id,out raw) || raw <= 0) continue;
                        if (id == 28002)
                        {
                            var choice = XianMoModule.GetStrategyConfig(id);
                            if (choice == null || choice.effectRound != status.round || status.round == _round) continue;
                        }
                        else
                        {
                            int last;
                            _uses.TryGetValue(id,out last);
                            if (Used(status,id) <= last) continue;
                        }
                    }
                    else
                    {
                        if (status.round == _round) continue;
                        var cfg = XianMoModule.GetStrategyConfig(id);
                        if (cfg == null || cfg.category != FateStrategyCategory.AddCardPool ||
                            cfg.effectRound != status.round || cfg.otherParams == null || cfg.otherParams.Count == 0) continue;
                        raw = cfg.otherParams[0];
                    }
                    int key = DeckAtlasMod.OfficialCountKey(raw);
                    if (_held.Contains(key) || !_nextHeld.Contains(key)) continue;
                    if (rows == null) rows = DeckPoolCatalog.Read(status, me, pool);
                    foreach (var row in rows)
                        if (row.Id == key && row.Count > 0)
                        {
                            _estimate[key] = row.Count - 1;
                            _stock[key] = row.Initial;
                            pool.Invalidate();
                            break;
                        }
                }
            }
            _held.Clear();
            foreach (var id in _nextHeld) _held.Add(id);
            _haveHoldings = true;
        }
        internal bool ConversionTimeMissing
        {
            get { return _uses.ContainsKey(16001) && _floor == 0; }
        }
        internal bool Tracking { get { return _round > 0; } }
        internal bool Uncertain { get { return _uncertain; } }
        internal int CareerFloor { get { return _floor; } }

        internal void Reset()
        {
            _round = _realm = _career = _floor = _pending = _target = _second = _third = 0;
            _held.Clear(); _nextHeld.Clear(); _haveHoldings = false;
            _uses.Clear(); _estimate.Clear(); _stock.Clear();
            _bottle = _uncertain = false;
        }

        internal void Prepare(int action, int first, int second)
        {
            _pending = action;
            _target = first;
            _second = second;
        }

        internal void Adjust(DeckPoolEntry row)
        {
            int count;
            if (!_estimate.TryGetValue(row.Id, out count)) return;
            // A grant made after a one-time clear replenishes that card.
            row.Count = count + Math.Max(0, row.Initial - _stock[row.Id]);
            row.Reported = row.Current = false;
            row.RuleZero = row.Count == 0;
        }

        void Change(DeckPoolEntry row, int add)
        {
            int current;
            if (!_estimate.TryGetValue(row.Id, out current)) current = row.Count;
            else current += Math.Max(0, row.Initial - _stock[row.Id]);
            _stock[row.Id] = row.Initial;
            _estimate[row.Id] = add == 0 ? 0 : Math.Max(0,current) + add;
        }

        void ChangeCard(List<DeckPoolEntry> rows, int id, int amount)
        {
            if (id == 0) return;
            foreach (var row in rows)
                if (row.Id == id) { Change(row, amount); return; }
            if (amount > 0) _uncertain = true;
        }

        static int Used(GameStatus status, int id)
        {
            var data = status.playerPrivateData.xianMoData;
            int n;
            return data.counters != null && data.counters.TryGetValue(id, out n) ? n : 0;
        }

        static bool Selected(GameStatus status, int id)
        {
            var choices = status.playerPrivateData.xianMoData.strategies;
            if (choices != null)
                foreach (var choice in choices)
                    if (choice != null && choice.selected == id) return true;
            return false;
        }

        // Observe before the ledger absorbs this snapshot. explicitKeys contains only
        // values actually sent in this event, never the game's merged dictionary.
        internal void Observe(GameStatus status, BattlePlayerData me, DeckPoolState pool,
            Dictionary<int,int> snapshot, Dictionary<int,int> explicitKeys, int third)
        {
            if (status.seasonMec != SeasonMechanismType.XianMo || status.playerPrivateData.xianMoData == null) return;
            int realm = (int)me.level, career = (int)me.career, round = status.round;
            bool dirty = _round != round || _realm != realm || _career != career || _third != third;
            bool hadState = Tracking;
            bool hasBottle = Selected(status,7137);
            if (hasBottle != _bottle) dirty = true;
            List<DeckPoolEntry> rows = null;
            ConfirmDraws(status,me,pool,ref rows);
            foreach (int id in Actions)
            {
                int n = Used(status,id), prior;
                _uses.TryGetValue(id,out prior);
                if (id == 26004 && realm > _realm && prior > 0 && n == 0)
                { _uses.Remove(id); dirty = true; continue; }
                if (n == prior) continue;
                // Absent counters in a partial update are not a new use.
                if (n <= 0 || !Selected(status,id)) continue;
                _uses[id] = n;
                dirty = true;
                if (IsChoice(id)) continue;
                if (!hadState || n < prior || (round != _round && _pending != id))
                {
                    // Mid-game attach: a one-shot clear is known, but not the order
                    // of later grants. Keep every count actually present in this frame.
                    if (id == 7062)
                    {
                        if (rows == null) rows = DeckPoolCatalog.Read(status,me,pool);
                        foreach (var row in rows)
                            if (row.Realm == (int)Level.ZhuJi && !snapshot.ContainsKey(row.Id))
                                Change(row,0);
                    }
                    _uncertain = true;
                    continue;
                }
                if (id == 16001)
                {
                    _floor = Math.Max(1,_realm - 1);
                    _pending = 0;
                    continue;
                }
                if (rows == null) rows = DeckPoolCatalog.Read(status,me,pool);
                var cfg = XianMoModule.GetStrategyConfig(id);
                if (id == 7062 || id == 2016)
                {
                    int amount = 0;
                    if (id == 2016)
                    {
                        if (cfg == null || cfg.otherParams == null || cfg.otherParams.Count == 0 || cfg.otherParams[0] <= 0)
                        { _uncertain = true; continue; }
                        amount = cfg.otherParams[0];
                    }
                    foreach (var row in rows)
                        if (row.Realm == (id == 7062 ? (int)Level.ZhuJi : _realm)) Change(row,amount);
                }
                else if (_pending == id)
                {
                    if (id == 24007 || id == 25014)
                    {
                        if (cfg != null && cfg.otherParams != null && cfg.otherParams.Count > 1 && cfg.otherParams[1] > 0)
                        {
                            ChangeCard(rows,_target,cfg.otherParams[1]);
                            if (id == 25014) ChangeCard(rows,_second,cfg.otherParams[1]);
                        }
                        else _uncertain = true;
                    }
                    else ChangeCard(rows,_target,0);
                }
                else _uncertain = true;
                if (_pending == id) _pending = 0;
            }
            if (_bottle && hasBottle && round > _round)
            {
                var cfg = XianMoModule.GetStrategyConfig(7137);
                if (cfg != null && cfg.effectRound > 0 && round >= cfg.effectRound)
                {
                    if (round != _round + 1 || _third < 0) _uncertain = true;
                    else if (_third > 0)
                    {
                        if (rows == null) rows = DeckPoolCatalog.Read(status,me,pool);
                        ChangeCard(rows,_third,0);
                    }
                }
            }
            if (career != _career && hadState && _floor > 0 && !Selected(status,16001)) _floor = 0;
            if (round != _round) _pending = 0;
            _round = round; _realm = realm; _career = career;
            _bottle = hasBottle;
            _third = third;
            if (_estimate.Count != 0)
                foreach (var pair in snapshot)
                {
                    if (!_estimate.ContainsKey(pair.Key)) continue;
                    int old;
                    bool active;
                    if ((explicitKeys != null && explicitKeys.ContainsKey(pair.Key)) ||
                        !pool.TryGet(pair.Key,out old,out active) || old != pair.Value)
                    {
                        _estimate.Remove(pair.Key);
                        _stock.Remove(pair.Key);
                        dirty = true;
                    }
                }
            if (dirty) pool.Invalidate();
        }

        public string Save()
        {
            var s = new StringBuilder();
            s.Append(_round).Append(',').Append(_realm).Append(',').Append(_career).Append(',').Append(_floor)
                .Append(',').Append(_third).Append(',').Append(_bottle ? 1 : 0).Append(',').Append(_uncertain ? 1 : 0);
            foreach (var use in _uses) s.Append(';').Append(use.Key).Append(',').Append(use.Value);
            foreach (var p in _estimate) s.Append(';').Append(p.Key).Append(',').Append(p.Value).Append(',').Append(_stock[p.Key]);
            return s.ToString();
        }

        public void Restore(string saved)
        {
            Reset();
            var parts = saved.Split(';');
            for (int i = 0; i < parts.Length; i++)
            {
                var items = parts[i].Split(',');
                if (i == 0 ? items.Length != 7 : items.Length != 2 && items.Length != 3) { Reset(); return; }
                var nums = new int[items.Length];
                for (int j = 0; j < items.Length; j++)
                    if (!int.TryParse(items[j], NumberStyles.Integer, CultureInfo.InvariantCulture, out nums[j]))
                    { Reset(); return; }
                if (i == 0)
                {
                    _round=nums[0]; _realm=nums[1]; _career=nums[2]; _floor=nums[3]; _third=nums[4];
                    _bottle=nums[5]!=0; _uncertain=nums[6]!=0;
                }
                else if (nums.Length == 2) _uses[nums[0]]=nums[1];
                else { _estimate[nums[0]]=nums[1]; _stock[nums[0]]=nums[2]; }
            }
        }
    }

    internal sealed class PoolTotals
    {
        internal int Sect, Career, Other;
        internal bool SectEstimate, CareerEstimate, OtherEstimate, MissingCareer;
        internal static PoolTotals Read(List<DeckPoolEntry> entries, bool uncertain)
        {
            var total = new PoolTotals { SectEstimate = uncertain, CareerEstimate = uncertain };
            // Catalog.Add coalesces linked faces and multiple grants into one count key.
            foreach (var row in entries)
            {
                bool approx = !row.Current || row.RuleZero;
                if (row.Pile == 2 && row.Count < 0) total.MissingCareer = true;
                int qty = Math.Max(0,row.Count);
                if (row.Pile == 1) { total.Sect += qty; total.SectEstimate |= approx; }
                else if (row.Pile == 2) { total.Career += qty; total.CareerEstimate |= approx; }
                else { total.Other += qty; total.OtherEstimate |= approx; }
            }
            return total;
        }

        internal static string Text(int value, bool approx)
        {
            return (approx ? "约" : "") + value.ToString(CultureInfo.InvariantCulture) + "张";
        }
        internal string CareerLabel { get { return MissingCareer ? "待确认" : Text(Career,CareerEstimate); } }
        internal string All { get { return MissingCareer ? "待确认" : Text(Sect + Career + Other,SectEstimate || CareerEstimate || OtherEstimate); } }
    }
}
