using System.Collections.Generic;

namespace Proto
{
    enum Level { LianQi = 1, ZhuJi = 2, HuaShen = 5 }
    enum SeasonMechanismType { XianMo = 10, FateStrategy = 9 }
    enum Subcategory { MiShu = 4 }
    enum FateStrategyCategory { GetRongHuiCardOnRound = 15, FateStrategyNormal, AddCardPool = 6, MultiAddCardPool = 10, GetCardOnRound = 5 }

    sealed class XianMoStrategyConfig
    {
        public int id, effectRound;
        public List<int> otherParams = new List<int> { 600 };
        public int countParam = 2;
        public FateStrategyCategory category = FateStrategyCategory.AddCardPool;
    }

    sealed class BattlePlayerData
    {
        public Level level = Level.ZhuJi;
        public int sect = 1, career = 1;
        public List<int> talents = new List<int>();
    }

    sealed class GameStatus
    {
        public int round = 1;
        public SeasonMechanismType seasonMec = SeasonMechanismType.XianMo;
        public PrivateData playerPrivateData = new PrivateData();
    }

    sealed class BattleTalentData
    {
        public List<int> commonParams = new List<int>();
    }
    sealed class PrivateData
    {
        public List<int> handCards = new List<int>(), usedCards = new List<int>();
        public Dictionary<int,BattleTalentData> talentDatas = new Dictionary<int,BattleTalentData>();
        public Dictionary<int, int> FZJXCareers = new Dictionary<int, int>();
        public SeasonData xianMoData = new SeasonData();
    }

    sealed class SeasonData
    {
        public Dictionary<int,int> counters = new Dictionary<int,int>(), tempDatas = new Dictionary<int,int>();
        public List<Selection> strategies = new List<Selection>();
    }

    sealed class Selection
    {
        public int selected;
    }
}

sealed class CardConfig
{
    public int id, sect, career;
    public int rarity = 0;
    public bool hidden;
    public bool obsolete = false;
    public Proto.Level level;
    public Proto.Subcategory subcategory;
    public List<int> seasonMechanics;
}

static class ConfigManager
{
    public static Dictionary<int, CardConfig> cardConfigDict = new Dictionary<int, CardConfig>();
    public static List<CardConfig> GetCardConfigs(Proto.SeasonMechanismType season, bool original)
        => new List<CardConfig>(cardConfigDict.Values);
}

static class XianMoModule
{
    public static Dictionary<int, Proto.XianMoStrategyConfig> Configs = new Dictionary<int, Proto.XianMoStrategyConfig>();
    public static Proto.XianMoStrategyConfig GetStrategyConfig(int id) => Configs.TryGetValue(id, out var config) ? config : new Proto.XianMoStrategyConfig();
}

namespace YxDeckAtlas
{
    static class DeckAtlasMod
    {
        public static int OfficialCountKey(int id) => id;
    }
}
