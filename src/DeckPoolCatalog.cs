using System.Collections.Generic;
using Proto;

namespace YxDeckAtlas
{
    internal sealed class DeckPoolEntry
    {
        internal int Id, CardId, Realm, Category, Pile, Count, Initial;
        internal bool Reported, Current, RuleZero;
        internal string Prefix
        {
            get { return Count < 0 ? "待" : RuleZero ? "规" : !Reported ? "估" : Current ? "余" : "旧"; }
        }

    }

    internal static class DeckPoolCatalog
    {
        const int CutOffMortalDustTalentId = 42;
        const int XiSuiDan = 2000012;
        const int DuanTiXuanDan = 2000014;
        const int WuDaoDan = 2000015;

        internal static bool ExcludesQiRefining(BattlePlayerData me)
        {
            return me.talents != null && me.talents.Contains(CutOffMortalDustTalentId);
        }

        const int Rotation = 39001;
        const int FusionPearl = 421;

        internal static bool Rotated(GameStatus status)
        {
            var season = status.playerPrivateData.xianMoData;
            if (status.seasonMec != SeasonMechanismType.XianMo || season == null || season.strategies == null) return false;
            foreach (var choice in season.strategies)
                if (choice != null && choice.selected == Rotation) return true;
            return false;
        }

        static bool InSeason(CardConfig card, SeasonMechanismType season)
        {
            return card.seasonMechanics == null || card.seasonMechanics.Count == 0 ||
                card.seasonMechanics.Contains((int)season);
        }

        static bool Ordinary(CardConfig card)
        {
            return card != null && card.id > 0 && card.rarity == 0 && !card.hidden && !card.obsolete;
        }

        internal static List<DeckPoolEntry> Read(GameStatus status, BattlePlayerData me, DeckPoolState pool)
        {
            var rows = new List<DeckPoolEntry>();
            var priv = status.playerPrivateData;
            var season = priv.xianMoData;
            var sectSeason = Rotated(status) ? SeasonMechanismType.FateStrategy : status.seasonMec;
            var careers = new List<int>();
            if ((int)me.career != 0) careers.Add((int)me.career);
            if (priv.FZJXCareers != null)
                foreach (var career in priv.FZJXCareers) if (career.Value > 0) careers.Add(career.Value);

            // The lobby season is unchanged by 39001. Only the player's ordinary sect pool rotates.
            var configs = ConfigManager.GetCardConfigs(status.seasonMec, true);
            int level = (int)me.level;
            foreach (var card in configs)
            {
                if (!Ordinary(card) || !DeckPoolState.IsUnlocked((int)card.level, level)) continue;
                bool profession = (int)card.career != 0;
                bool sectCard = !profession && (int)card.sect != 0;
                if (profession && !careers.Contains((int)card.career) || sectCard && card.sect != me.sect) continue;
                if (profession && (int)card.level < pool.Effects.CareerFloor) continue;
                if (!InSeason(card, sectCard ? sectSeason : status.seasonMec)) continue;
                Add(rows, pool, card.id, level, BasePoolCount(card), false);
            }
            int regularCardCount = rows.Count;
            bool removeZhuJi = false;
            if (status.seasonMec == SeasonMechanismType.XianMo && season != null && season.strategies != null)
            {
                var seen = new List<int>();
                foreach (var choice in season.strategies)
                {
                    if (choice == null || choice.selected <= 0 || seen.Contains(choice.selected)) continue;
                    int id = choice.selected;
                    seen.Add(id);
                    int used;
                    if (id == 7062 && season.counters != null && season.counters.TryGetValue(id, out used) && used > 0)
                        removeZhuJi = true;
                    if (id == Rotation) continue;
                    var config = XianMoModule.GetStrategyConfig(id);
                    if (config == null || config.otherParams == null) continue;
                    var args = config.otherParams;
                    if (config.category == FateStrategyCategory.GetRongHuiCardOnRound)
                    {
                        // args[0] goes to hand, only pearls enter the draw pool.
                        if (config.effectRound > 0 && status.round >= config.effectRound && args.Count > 1 && args[1] > 0)
                            Add(rows, pool, FusionPearl, level, args[1], true);
                    }
                    else if (id == 16002 && config.countParam > 0)
                    {
                        foreach (var card in configs)
                            if (Ordinary(card) && card.level == Level.HuaShen && (int)card.career != 0 &&
                                card.career != me.career && InSeason(card, status.seasonMec))
                                Add(rows, pool, card.id, level, config.countParam, true);
                    }
                    else if (id == 10001 || (id >= 40001 && id <= 40020))
                    {
                        int chosen;
                        CardConfig card;
                        if (season.tempDatas == null || !season.tempDatas.TryGetValue(id, out chosen) || chosen <= 0 ||
                            !ConfigManager.cardConfigDict.TryGetValue(chosen, out card) || card == null) continue;
                        if (id == 10001 || card.subcategory == Subcategory.MiShu)
                        {
                            int copies = id == 10001 ? 5 : args.Count > 1 ? args[1] : 0;
                            if (copies > 0) Add(rows, pool, chosen, level, copies, true);
                        }
                    }
                    else if ((id == 17047 || id == 17070) && args.Count > 0)
                        Add(rows, pool, args[0], level, 8, true);
                    else if (config.countParam > 0)
                    {
                        int cards = PoolCardParams(config);
                        for (int j = 0; j < cards; j++)
                            Add(rows, pool, args[j], level, config.countParam, true);
                    }
                }
            }

            // A count can predate rotation or a career change. It is not proof of membership.
            // Explicit grants above (including out-of-season cards) have already read their counts.
            foreach (int key in pool.Keys)
            {
                CardConfig card;
                if (!ConfigManager.cardConfigDict.TryGetValue(key, out card) || card == null || card.obsolete) continue;
                if (Ordinary(card))
                {
                    if ((int)card.career != 0 && (!careers.Contains((int)card.career) || (int)card.level < pool.Effects.CareerFloor)) continue;
                    if ((int)card.career == 0 && (int)card.sect != 0 && !InSeason(card, sectSeason)) continue;
                }
                int count;
                bool current;
                if (!pool.TryGet(key, out count, out current) || count <= 0) continue;
                Add(rows, pool, key, level, -1, false);
            }

            bool cutOff = ExcludesQiRefining(me);
            for (int i = 0; i < rows.Count; i++)
            {
                var row = rows[i];
                pool.Effects.Adjust(row);
                // When attaching after an unknown career swap, only the last two
                // unlocked realms are guaranteed eligible in the ordinary side pile.
                if (pool.Effects.ConversionTimeMissing && i < regularCardCount && row.Pile == 2 &&
                    row.Realm < level - 1 && !row.Reported && !row.RuleZero) row.Count = -1;
                if ((cutOff && i < regularCardCount && row.Realm == (int)Level.LianQi) ||
                    // 7062 clears the pool once. Later explicit additions can replenish it.
                    (removeZhuJi && !pool.Effects.Tracking && !row.Current && row.Realm == (int)Level.ZhuJi))
                {
                    row.RuleZero = !row.Current || row.Count != 0;
                    row.Count = 0;
                }
            }

            for (int i = 1; i < rows.Count; i++)
            {
                DeckPoolEntry entry = rows[i];
                int j = i;
                while (j > 0 && Compare(rows[j - 1], entry) > 0) { rows[j] = rows[j - 1]; j--; }
                rows[j] = entry;
            }
            return rows;
        }

        static void Add(List<DeckPoolEntry> rows, DeckPoolState pool, int id, int unlockedRealm, int initial, bool grant)
        {
            if (id <= 0) return;
            int key = DeckAtlasMod.OfficialCountKey(id);
            for (int i = 0; i < rows.Count; i++)
            {
                if (rows[i].Id != key) continue;
                if (grant)
                {
                    rows[i].Initial += initial;
                    if (!rows[i].Reported) rows[i].Count = rows[i].Initial;
                }
                return;
            }

            CardConfig card;
            var configs = ConfigManager.cardConfigDict;
            if (!configs.TryGetValue(id, out card) || card == null) return;

            if (!DeckPoolState.IsUnlocked((int)card.level, unlockedRealm)) return;
            int count;
            bool current;
            bool reported = pool.TryGet(key, out count, out current);
            rows.Add(new DeckPoolEntry
            {
                Id = key,
                CardId = card.id,
                Realm = (int)card.level,
                Pile = (int)card.career != 0 ? 2 : (int)card.sect != 0 ? 1 : 0,
                Category = card.hidden ? 3 : (int)card.career != 0 ? 2 : (int)card.sect != 0 ? 1 : 3,
                Reported = reported,
                Current = current,
                Initial = initial,
                Count = DeckPoolState.ResolveCount(reported, count, initial)
            });
        }

        static int Compare(DeckPoolEntry left, DeckPoolEntry right)
        {
            return DeckLibraryOrder.Compare(left.Realm, left.Category, left.Count, left.Id,
                right.Realm, right.Category, right.Count, right.Id);
        }

        static int BasePoolCount(CardConfig card)
        {
            switch (DeckAtlasMod.OfficialCountKey(card.id))
            {
                case XiSuiDan:
                case DuanTiXuanDan:
                case WuDaoDan:
                    return 3;
                default:
                    return card.level == Level.HuaShen ? 6 : 8;
            }
        }

        static int PoolCardParams(XianMoStrategyConfig config)
        {
            if (config.category == FateStrategyCategory.MultiAddCardPool || config.id == 7049) return config.otherParams.Count;
            // Config 23085 adds a card immediately but retains the normal category.
            bool addsOne = config.category == FateStrategyCategory.AddCardPool || config.id == 23085;
            return addsOne && config.otherParams.Count > 0 ? 1 : 0;
        }
    }
}
