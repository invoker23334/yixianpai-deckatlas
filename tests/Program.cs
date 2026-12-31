using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using YxDeckAtlas;

static void Require(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}
var frames = (args.Length > 0 ? File.ReadLines(args[0]) : new [] {
    """{"round":1,"counts":{"1000005":7,"1000004":8,"1000007":4,"1000008":5}}""",
    """{"round":2,"counts":{"1000004":6,"1000006":3}}"""
}).Select(s => JsonDocument.Parse(s).RootElement.Clone())
    .Where(f => f.TryGetProperty("counts", out var value) && value.ValueKind == JsonValueKind.Object).ToArray();
Dictionary<int, int> Read(JsonElement frame) => frame.GetProperty("counts").EnumerateObject()
    .ToDictionary(k => int.Parse(k.Name), k => k.Value.GetInt32());

var first = Read(frames.First(f => f.GetProperty("round").GetInt32() == 1));
var second = Read(frames.First(f => f.GetProperty("round").GetInt32() == 2));
Require(first.Count == 4 && first[1000005] == 7 && !second.ContainsKey(1000005), "Expected sparse round transition.");
var state = new DeckPoolState();
state.Observe(first);
state.Observe(second);
Require(state.TryGet(1000005, out int old, out bool current) && old == 7 && !current, "Omitted key is last reported, not current or zero.");
Require(state.TryGet(1000004, out var changed, out current) && changed == 6 && current, "New absolute value must replace old one.");
Require(!state.TryGet(999999, out _, out _), "Unreported is not zero.");
var observed = new HashSet<int>();
foreach (var frame in frames)
{
    var map = Read(frame);
    state.Observe(map);
    foreach (var row in map)
    {
        observed.Add(row.Key);
        Require(state.TryGet(row.Key, out int result, out current) && current && result == row.Value, "Live frame value diverged.");
    }
}
var version = state.Version;
state.Observe(Read(frames.Last()));
Require(state.Version == version, "Repeated frame causes a repaint.");
state.Observe(new Dictionary<int, int> { [1000004] = 0 });
Require(state.TryGet(1000004, out int zero, out current) && current && zero == 0, "Explicit zero is exhausted.");
state.Clear();
Require(!state.Keys.Any(), "Match change must clear retained keys.");
Require(DeckCountKeyRules.Resolve(120013, 100013, true, true, 100012, true) == 100012, "Transfer variants must share one pool key.");
Require(DeckPoolState.IsUnlocked(1, 1) && !DeckPoolState.IsUnlocked(2, 1) && DeckPoolState.IsUnlocked(1, 2), "Only reached realms should appear.");
Require(DeckPoolState.ResolveCount(false, 0, 8) == 8, "Ordinary initial count before any official update.");
Require(DeckPoolState.ResolveCount(false, 0, 6) == 6, "Special initial count comes from mechanism.");
Require(DeckPoolState.ResolveCount(true, 0, 8) == 0, "Explicit exhaustion must beat default.");
Require(DeckPoolState.ResolveCount(true, 4, 8) == 4, "Prior official value must beat default after omission.");
Console.WriteLine($"PASS: {frames.Length} input snapshots, {observed.Count} distinct keys; sparse transition, zero, dedup and reset.");


bool officialPractice = DeckLibraryPolicy.CanObserve(true, false, false);
Require(DeckLibraryPolicy.CanOpen(true, officialPractice, true, false), "Official practice in own placement must open (captured regression).");
bool localArenaReplay = DeckLibraryPolicy.CanObserve(true, true, false);
Require(!DeckLibraryPolicy.CanOpen(true, localArenaReplay, true, false), "Offline arena uses replay state and remains blocked.");
Require(!DeckLibraryPolicy.CanObserve(true, false, true), "Review must stay blocked even without observer flag.");
Require(!DeckLibraryPolicy.CanObserve(false, false, false), "Non-owner must not be tracked.");
Require(!DeckLibraryPolicy.CanOpen(false, true, true, false), "Combat must stay blocked.");
Require(!DeckLibraryPolicy.CanOpen(true, true, true, true), "Settled match must stay blocked.");
Console.WriteLine("PASS: official practice access; replay, non-owner, combat and settled guards.");

var cache = new DeckPoolState();
const long match = 812345670123456789L;
Require(cache.Bind("test-player", match, 1700000100L, 1) == DeckPoolState.MatchRead.New, "New match must bind.");
cache.Observe(first);
int stored = cache.SaveVersion;
Require(cache.Bind("", 0, 0, 0) == DeckPoolState.MatchRead.Skip, "Temporary missing battle state must not clear cache.");
Require(cache.SaveVersion == stored && cache.TryGet(1000005, out int lastSeen, out _) && lastSeen == 7, "Disconnect must preserve in-memory count.");
Require(cache.Bind("test-player", 0, 1700000100L, 2) == DeckPoolState.MatchRead.Same, "Temporary code omission must reuse matching start.");
cache.Observe(second);
Require(cache.TryGet(1000005, out lastSeen, out bool live) && lastSeen == 7 && !live, "Reconnect's sparse snapshot must keep omitted count.");
cache.Observe(new Dictionary<int,int> { [1000004] = 0, [1000006] = second[1000006] });
var restarted = new DeckPoolState();
restarted.Restore(cache.Save());
Require(restarted.Bind("test-player", match, 1700000100L, 1) == DeckPoolState.MatchRead.Skip, "Older reconnect snapshot must be rejected.");
Require(restarted.Bind("test-player", match, 1700000101L, 2) == DeckPoolState.MatchRead.Same, "Stable game code must win after restart.");
restarted.Observe(new Dictionary<int,int> { [1000006] = 4 });
Require(restarted.TryGet(1000004, out lastSeen, out live) && lastSeen == 0 && !live, "Restart must preserve a known depleted card.");
Require(restarted.TryGet(1000005, out lastSeen, out live) && lastSeen == 7 && !live, "Restart must restore the prior round.");
Require(restarted.TryGet(1000006, out lastSeen, out live) && lastSeen == 4 && live, "New official data must override restored values.");
Require(restarted.Bind("test-player", match+1, 1700000101L, 1) == DeckPoolState.MatchRead.New && !restarted.Keys.Any(), "New game code must not inherit cache.");
restarted.Observe(first);
Require(restarted.Bind("different-player", match+1, 1700000101L, 1) == DeckPoolState.MatchRead.New && !restarted.Keys.Any(), "Other account must not inherit cache.");
Console.WriteLine("PASS: same-match cache across disconnect, sparse snapshots and restart; stale rounds, zero and identity isolation.");

var deck = new List<(int realm, int category, int count, int id)> {
    (1,1,8,1), (3,1,0,4), (3,1,2,5), (2,1,8,2), (3,1,-1,6), (3,1,0,3), (3,1,8,8)
};
deck.Sort((l,r)=>DeckLibraryOrder.Compare(l.realm,l.category,l.count,l.id,r.realm,r.category,r.count,r.id));
Require(deck.Select(c=>c.id).SequenceEqual(new[]{5,6,8,3,4,2,1}),
    "Highest realm first; only exact zero is last in its own realm; preserve card order inside both groups.");
Require(Enumerable.Range(0,5).Select(i=>DeckLibraryOrder.RealmAtSlot(5,i)).SequenceEqual(new[]{5,4,3,2,1}),
    "Native sections must receive data in descending visual slot order.");
Console.WriteLine("PASS: descending realm sections and stable zero-last ordering.");

var singleRow = new DeckRowLayout(3, 4, 100f, 6f, 10f, 130f);
Require(singleRow.Count == 1 && singleRow.Height == 130f && singleRow.RowHeight(0) == 140f,
    "A short section respects the prefab minimum and includes one gap.");
var wrappedRows = new DeckRowLayout(9, 4, 100f, 6f, 10f, 130f);
Require(wrappedRows.Count == 3 && wrappedRows.Start(2) == 8 && wrappedRows.Height == 322f,
    "A partial final row must keep its last card and fit the realm title.");
Require(wrappedRows.RowHeight(0) == 106f && wrappedRows.RowHeight(1) == 106f && wrappedRows.RowHeight(2) == 120f,
    "The virtual row heights must add up to the title height plus one gap.");
Require(new DeckRowLayout(8, 4, 100f, 6f, 10f, 130f).Count == 2,
    "A full last row must not create a blank row.");
var emptyRows = new DeckRowLayout(0, 4, 100f, 6f, 10f, 130f);
Require(emptyRows.Count == 0 && emptyRows.Height == 0f, "Empty sections must not reserve virtual space.");
Console.WriteLine("PASS: virtualized gallery, realm heights and partial rows.");

ConfigManager.cardConfigDict.Add(101, new CardConfig { id = 101, sect = 1, level = Proto.Level.LianQi });
ConfigManager.cardConfigDict.Add(102, new CardConfig { id = 102, career = 1, level = Proto.Level.LianQi });
ConfigManager.cardConfigDict.Add(201, new CardConfig { id = 201, sect = 1, level = Proto.Level.ZhuJi });
ConfigManager.cardConfigDict.Add(600, new CardConfig { id = 600, hidden = true, level = Proto.Level.LianQi });
var fateGame = new Proto.GameStatus();
fateGame.playerPrivateData.xianMoData.strategies.Add(new Proto.Selection { selected = 6001 });
var fatePlayer = new Proto.BattlePlayerData();
var fatePool = new DeckPoolState();
fatePool.Bind("test-player", match, 1700000100L, 11);
fatePool.Observe(new Dictionary<int, int> { [101] = 6, [201] = 5 });
Dictionary<int, int> Counts() => DeckPoolCatalog.Read(fateGame, fatePlayer, fatePool).ToDictionary(row => row.Id, row => row.Count);
var beforeFate = Counts();
Require(beforeFate[101] == 6 && beforeFate[102] == 8, "Before choosing the fate, show last reported and initial counts.");
fatePlayer.talents.Add(42);
var afterFate = Counts();
Require(afterFate[101] == 0 && afterFate[102] == 0, "With the fate, ordinary Qi Refining cards must show zero even without a count update.");
Require(afterFate[201] == 5 && afterFate[600] == 2, "Higher realms and separate season cards retain their counts.");
var reconnectPool = new DeckPoolState();
reconnectPool.Restore(fatePool.Save());
fatePool = reconnectPool;
Require(Counts()[101] == 0 && fatePool.TryGet(101, out int savedCount, out _) && savedCount == 6,
    "After reconnect, apply the selected fate without rewriting the official count.");
fatePlayer.talents.Clear();
Require(Counts()[101] == 6, "Without the fate, show the retained official count again.");
Console.WriteLine("PASS: Qi Refining counts reflect the selected fate, including restored sparse counts.");

fatePlayer.level = Proto.Level.HuaShen;
ConfigManager.cardConfigDict.Add(1000001, new CardConfig { id = 1000001, sect = 1, level = Proto.Level.HuaShen });
ConfigManager.cardConfigDict.Add(2000013, new CardConfig { id = 2000013, career = 1, level = Proto.Level.HuaShen });
foreach (int id in new[] { 2000012, 2000014, 2000015 })
    ConfigManager.cardConfigDict.Add(id, new CardConfig { id = id, career = 1, level = Proto.Level.HuaShen });
foreach (int id in new[] { 459, 473, 34, 35, 481 })
    ConfigManager.cardConfigDict.Add(id, new CardConfig { id = id, hidden = true, level = Proto.Level.HuaShen });

var defaults = Counts();
Require(defaults[102] == 8 && defaults[1000001] == 6 && defaults[2000013] == 6, "Realm defaults apply to sect and career cards.");
Require(defaults[2000012] == 3 && defaults[2000014] == 3 && defaults[2000015] == 3, "The three alchemy exceptions must start at three.");
Require(!defaults.ContainsKey(459) && !defaults.ContainsKey(473), "Unselected special cards are outside the pool.");

XianMoModule.Configs[17105] = new Proto.XianMoStrategyConfig { id = 17105, countParam = 6, otherParams = new List<int> { 473, 34 } };
XianMoModule.Configs[32001] = new Proto.XianMoStrategyConfig { id = 32001, countParam = 6, otherParams = new List<int> { 459 } };
XianMoModule.Configs[30004] = new Proto.XianMoStrategyConfig { id = 30004, countParam = 6, category = Proto.FateStrategyCategory.MultiAddCardPool, otherParams = new List<int> { 34, 35 } };
XianMoModule.Configs[33200] = new Proto.XianMoStrategyConfig { id = 33200, countParam = 6, category = Proto.FateStrategyCategory.GetCardOnRound, otherParams = new List<int> { 481 } };
foreach (int id in new[] { 17105, 32001, 30004, 33200 })
    fateGame.playerPrivateData.xianMoData.strategies.Add(new Proto.Selection { selected = id });
var additions = Counts();
Require(additions[473] == 6 && additions[459] == 6, "Selected Jiang and sword strategies must immediately add the configured counts.");
Require(additions[34] == 6 && additions[35] == 6 && !additions.ContainsKey(481), "Multiple-card entries count all listed cards, and deferred card grants do not add to the pool.");
fatePool.Observe(new Dictionary<int, int> { [473] = 0, [459] = 4, [2000012] = 1, [2000013] = 2 });
var official = Counts();
Require(official[473] == 0 && official[459] == 4 && official[2000012] == 1 && official[2000013] == 2,
    "Official absolute counts, including zero, must beat the initial stock.");
Console.WriteLine("PASS: realm stock, all three alchemy exceptions, anniversary add-to-pool strategies, deferred grants and official count priority.");

var game = new Proto.GameStatus();
var model = game.playerPrivateData.xianMoData;
var player = new Proto.BattlePlayerData { sect = 3, level = Proto.Level.HuaShen };
var rotationState = new DeckPoolState();
rotationState.Bind("fixture", 50, 100, 9);
Dictionary<int,DeckPoolEntry> Rows() => DeckPoolCatalog.Read(game, player, rotationState).ToDictionary(r => r.Id);
void SelectStrategy(int id) => model.strategies.Add(new Proto.Selection { selected = id });
void AddFixture(int id, int realm, int season, int career = 0, bool secret = false) {
    ConfigManager.cardConfigDict[id] = new CardConfig { id = id, sect = career == 0 ? 3 : 0, career = career,
        level = (Proto.Level)realm, hidden = secret, subcategory = secret ? Proto.Subcategory.MiShu : 0,
        seasonMechanics = season == 0 ? null : new List<int> { season } };
}
AddFixture(7000094,2,9);
AddFixture(7000095,3,9);
AddFixture(7000096,4,9);
AddFixture(7000109,2,10);
AddFixture(7000110,3,10);
AddFixture(7000111,4,10);
AddFixture(307,3,10,1);
AddFixture(308,3,9,1);
var sparse = new Dictionary<int,int>{{7000094,6},{7000095,7},{7000109,3},{7000110,0}};
rotationState.Observe(sparse);
Require(!Rows().ContainsKey(7000094) && Rows()[7000110].Count == 0,"Unselected season and explicit zero");
SelectStrategy(39001);
model.tempDatas[39001] = 0;
var rotated = Rows();
Require(rotated[7000094].Count == 6 && rotated[7000095].Count == 7 && rotated[7000096].Prefix == "估" &&
    !rotated.ContainsKey(7000109) && !rotated.ContainsKey(7000110) && !rotated.ContainsKey(7000111) &&
    rotated.ContainsKey(307) && !rotated.ContainsKey(308), "Rotated sect only, sparse counts, stale keys");
rotationState.Observe(new Dictionary<int,int>{{7000094,0}});
Require(Rows()[7000094].Prefix == "余" && Rows()[7000094].Count == 0 && Rows()[7000095].Prefix == "旧", "Source transition");
var savedState = rotationState.Save();
rotationState = new DeckPoolState();
rotationState.Restore(savedState);
Require(!Rows().ContainsKey(7000109) && Rows()[7000094].Count == 0 && Rows()[7000094].Prefix == "旧","Restore does not resurrect swapped cards");
rotationState.Observe(new Dictionary<int,int>{{7000094,0}});
Require(Rows()[7000094].Prefix == "余", "Same number, fresher evidence");
game.seasonMec = Proto.SeasonMechanismType.FateStrategy;
model.strategies.Clear();
Require(Rows().ContainsKey(308) && !Rows().ContainsKey(307) && !Rows().ContainsKey(7000109), "Native previous season");
game.seasonMec = Proto.SeasonMechanismType.XianMo;
rotationState = new DeckPoolState();
SelectStrategy(17070);
XianMoModule.Configs[17070] = new Proto.XianMoStrategyConfig { id=17070, countParam=0, otherParams=new List<int>{7000094,7000106,4} };
Require(Rows()[7000094].Count == 8 && Rows().ContainsKey(7000109), "Explicit grant of a different season card");
Console.WriteLine("PASS: rotation, stale counts, missing entries, reconnect, explicit overrides and source refresh.");
model.strategies.Clear();
AddFixture(421,3,0,0,true);
AddFixture(134,3,0,0,true);
XianMoModule.Configs[7125] = new Proto.XianMoStrategyConfig { id=7125, category=Proto.FateStrategyCategory.GetRongHuiCardOnRound, effectRound=13, otherParams=new List<int>{134,2} };
SelectStrategy(7125);
SelectStrategy(7125);
game.round=12;
Require(!Rows().ContainsKey(421),"Not before effect round");
game.round=13;
Require(Rows()[421].Count==2 && !Rows().ContainsKey(134),"Pearl once, exclude hand-only");
SelectStrategy(7062);
Require(Rows()[7000109].Count==8,"Not used");
model.counters[7062]=1;
Require(Rows()[7000109].Count==0 && Rows()[7000109].Prefix=="规" && Rows()[7000110].Count==8,"Used, only ZhuJi");
rotationState.Observe(new Dictionary<int,int> { [7000109] = 3 });
Require(Rows()[7000109].Count == 3 && Rows()[7000109].Prefix == "余", "One-time clearing cannot permanently override a live stock.");
AddFixture(7000046,4,0,0,true);
SelectStrategy(40001);
XianMoModule.Configs[40001]=new Proto.XianMoStrategyConfig { id=40001,otherParams=new List<int>{2,5} };
model.tempDatas[40001]=7000111;
Require(Rows()[7000111].Count==8,"Ordinary choice is hand only");
model.tempDatas[40001]=7000046;
player.level=(Proto.Level)3;
Require(!Rows().ContainsKey(7000046),"Choice remains locked");
player.level=Proto.Level.HuaShen;
Require(Rows()[7000046].Count==5,"Chosen secret at unlock");
AddFixture(5000014,5,0,3);
AddFixture(1000035,4,0);
SelectStrategy(16002);
XianMoModule.Configs[16002]=new Proto.XianMoStrategyConfig {id=16002, countParam=4,otherParams=new List<int>{10}};
Require(Rows()[5000014].Count==4 && Rows()[2000013].Count==6,"Other careers");
model.strategies.Clear();
player.career=3;
SelectStrategy(7049);
XianMoModule.Configs[7049]=new Proto.XianMoStrategyConfig {id=7049, countParam=4,otherParams=new List<int>{1000035,5000014}};
Require(Rows()[5000014].Count==10 && Rows()[1000035].Count==12,"Two bonus stocks");
Console.WriteLine("PASS: timed grants, hand-only cards, counters, choices and career changes.");

ConfigManager.cardConfigDict.Clear();
XianMoModule.Configs.Clear();
var track = new DeckPoolState();
var snap = new Dictionary<int,int>();
var s = new Proto.GameStatus { round = 9 };
var subject = new Proto.BattlePlayerData { sect=3, career=1, level=Proto.Level.HuaShen };
var x = s.playerPrivateData.xianMoData;
AddFixture(31,1,0,1);
AddFixture(32,2,0);
AddFixture(33,5,0);
AddFixture(34,5,0,1);
AddFixture(35,3,0,2);
AddFixture(36,4,0,2);
AddFixture(37,5,0,2);
AddFixture(38,5,0,0,true);
ConfigManager.cardConfigDict[421] = new CardConfig { id=421, hidden=true, level=(Proto.Level)3 };
void Pick(int id, int param=0, int second=0, int effect=0, int cat=16)
{
    x.strategies.Add(new Proto.Selection { selected=id });
    XianMoModule.Configs[id]=new Proto.XianMoStrategyConfig { id=id,category=(Proto.FateStrategyCategory)cat,
        otherParams=new List<int>{param,second},effectRound=effect };
}
void Update(int bottle=0, bool incoming=false)
{
    track.Bind("local",1,1,s.round);
    track.Effects.Observe(s,subject,track,snap,incoming?snap:null,bottle);
    track.Observe(snap);
}
Dictionary<int,DeckPoolEntry> Entries() => DeckPoolCatalog.Read(s,subject,track).ToDictionary(r=>r.Id);
void Reload()
{
    var serialized=track.Save();
    track=new DeckPoolState();
    track.Restore(serialized);
}
Pick(2016,4,3); Pick(7062); Pick(16001); Pick(24007,3,6); Pick(25014,4,4);
Pick(24009);Pick(25009);Pick(26005);Pick(7137,0,0,10);Pick(7125,99,2,10,15);
Pick(40001,2,5);x.tempDatas[40001]=38;
snap[32]=3; snap[33]=2;
Update(33);
var start=PoolTotals.Read(Entries().Values.ToList(),false);
Require(start.Sect==10 && start.Career==14 && start.Other==0 && start.All=="约24张","Hidden sect cards counted once in sect total");
x.counters[2016]=1;
Update(33);
Require(Entries()[33].Count==6 && Entries()[34].Count==10 && Entries()[32].Count==3,"Realm bonus applied once to both piles");
Reload(); Update(33); Update(33);
Require(Entries()[33].Count==6,"Reconnect, unchanged merged count and repeated refresh preserve bonus without replay");
snap[33]=5;Update(33);
Require(Entries()[33].Prefix=="余" && Entries()[33].Count==5,"New absolute count supersedes prediction");
x.counters[7062]=1;Update(33);
Require(Entries()[32].Count==0 && Entries()[32].Prefix=="规","Clear stale key");
track.Effects.Prepare(24007,32,0); Update(33);
Require(Entries()[32].Count==0,"Validation alone has no effect");
x.counters[24007]=1;Update(33);
Require(Entries()[32].Count==6,"Replenish after one-time clear");
track.Effects.Prepare(25014,32,32);x.counters[25014]=1;Update(33);
Require(Entries()[32].Count==14,"Two copies of same board target");
snap[32]=3;Update(33,true);
Require(Entries()[32].Count==3 && Entries()[32].Prefix=="余","Explicit new value equal to old pre-event quantity wins");
subject.career=2; x.counters[16001]=1;Update(33);
Require(!Entries().ContainsKey(31) && !Entries().ContainsKey(35) && Entries().ContainsKey(36),"Career swap retires old and restricts new job");
Reload();Update(33);
Require(!Entries().ContainsKey(35),"Career floor persists");
s.round=10;Update();
Require(Entries()[33].Count==0 && Entries()[421].Count==2,"Third bottle slot removed at round boundary, pearl grant applied");
var totals=PoolTotals.Read(Entries().Values.ToList(),false);
Require(totals.Other==2,"Unassigned cards counted separately");
foreach(int id in new[]{24009,25009,26005})
{
    snap[36]=5;Update(0,true);
    track.Effects.Prepare(id,36,0);
    x.counters[id]=id==26005?s.round:1;
    Update();
    Require(Entries()[36].Count==0,"Slot-based removal "+id);
    snap[36]=0;Update();
    Require(Entries()[36].Count==0 && Entries()[36].Prefix=="余","Exhaustion overrides rule "+id);
}
Console.WriteLine("PASS: per-pile totals, unassigned and hidden, delayed counts, transfer, realm grant, one-shot clears, both copies, both seals, jar, bottle, rejoin.");
Pick(6001,38,0,11,6); XianMoModule.Configs[6001].countParam=6;
Update();int priorGrant=Entries()[38].Count;Require(priorGrant==15,"Choice + realm + later grant");s.round=11;s.playerPrivateData.handCards.Add(38);Update();
Require(Entries()[38].Count==priorGrant-1,"Missing card appeared at due round: deduct once");
Update();Require(Entries()[38].Count==priorGrant-1,"No repeated deduction");
Pick(16019);x.tempDatas[16019]=37; x.counters[16019]=1;s.playerPrivateData.handCards.Add(37);Update();
Require(Entries()[37].Count==5,"Chosen draw: identified target and receipt");
Pick(6002,36,0,12,6); s.playerPrivateData.handCards.Add(36);snap[36]=4;Update();
s.round=12;Update();Require(Entries()[36].Count==4,"Already held: no auto deduction");
Pick(6003,32,0,13,6);Update();s.round=13;s.playerPrivateData.handCards.Add(32);snap[32]=2;Update(0,true);
Require(Entries()[32].Count==2 && Entries()[32].Prefix=="余","No double charge after receipt");
track.Bind("local",2,2,1);
Require(track.Effects.CareerFloor==0 && !track.Effects.Tracking && !track.Keys.Any(),"Effects reset between matches");
Console.WriteLine("PASS: conditional receipts, held card, explicit absolute reconciliation, chosen target, match isolation.");


track=new DeckPoolState();
snap.Clear();s.round=16;Update();
Require(Entries()[35].Count==-1 && Entries()[35].Prefix=="待","Cold career: no retroactive cutoff");
Require(Entries()[32].Count==0,"Mid-game start preserves one-time clear");
Require(PoolTotals.Read(Entries().Values.ToList(),true).All=="待确认","No false precision with unknown membership");
snap[32]=2;Update(0,true);
Require(Entries()[32].Count==2 && Entries()[32].Prefix=="余","Reported later re-addition");
Console.WriteLine("PASS: cold start missing conversion time, clear and late refill.");
