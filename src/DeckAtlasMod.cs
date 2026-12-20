using System;
using System.Collections.Generic;
using Proto;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Yx.ModSdk;
using Yx.ModSdk.Hooks;
using Yx.Shared;
using Yx.ModSdk.Unity;

namespace YxDeckAtlas
{
    public sealed class DeckAtlasMod : YxMod
    {
        readonly DeckPoolState _pool = new DeckPoolState();
        readonly Dictionary<int, int> _sample = new Dictionary<int, int>();
        readonly Dictionary<int,int> _fresh = new Dictionary<int,int>();
        DeckLibraryPanel _panel;
        const string SaveKey = "deckAtlasMatchV1";
        ModContext _ctx;
        int _savedVersion;
        bool _saveWarned;
        float _nextRead;

        public override void OnLoad(ModContext ctx)
        {
            _ctx = ctx;
            _pool.Restore(ctx.Data.Get<string>(SaveKey, ""));
            _savedVersion = _pool.SaveVersion;
            _panel = new DeckLibraryPanel(ctx);
            if (ctx.Hooks.TryPostfix("BattleManager", "ApplyDeckCardCounts", 1, (Action<HookContext>)OnDeckChanged) == null)
                ctx.Log.Warn("牌库总览：未能监听余量变化，使用定时读取。");
            if (ctx.Hooks.TryPostfix("BattleManager", "RefreshMainPlayerInfo", 1, (Action<HookContext>)OnDeckChanged) == null)
                ctx.Log.Warn("牌库总览：未能监听个人状态变化，使用定时读取。");
            if (ctx.Hooks.TryPostfix("UseXianMoStrategyPanel", "CanUseXianMoStrategy", 1, (Action<HookContext>)OnUse) == null)
                ctx.Log.Warn("牌库总览：未能捕获使用前的牌位，改用游戏提供的数量。");
            if (!ctx.Input.RegisterHotkey("deck_library_toggle", "TAB", Toggle))
                ctx.Log.Warn("牌库总览：Tab 快捷键未注册。");
            if (!ctx.Input.RegisterHotkey("deck_library_close", "ESC", Close))
                ctx.Log.Warn("牌库总览：Esc 快捷键未注册。");
        }

        static int ItemKey(CardItem item, bool ordinary)
        {
            if (item == null || item.cardInfo == null || item.cardInfo.id <= 0) return 0;
            int key = OfficialCountKey(item.cardInfo.id);
            if (ordinary)
            {
                CardConfig card;
                if (!ConfigManager.cardConfigDict.TryGetValue(key,out card) || card.hidden || card.obsolete || card.rarity != 0)
                    return 0;
            }
            return key;
        }

        // Native validation happens before the request. Do not apply anything until
        // the selected strategy's use counter changes in an accepted player state.
        void OnUse(HookContext hook)
        {
            if (_panel == null || !(hook.Result is bool) || !(bool)hook.Result || hook.Args == null ||
                hook.Args.Length == 0 || !(hook.Args[0] is int)) return;
            int id = (int)hook.Args[0];
            if (id != 24007 && id != 25014 && id != 24009 && id != 25009 && id != 26005 &&
                id != 2016 && id != 16001 && id != 7062) return;
            if (!CanOpenLibrary() || !Observe()) return;
            var battle = ILRPanelBase.FindILRPanel<BattlePanel>();
            var panel = battle == null ? null : battle.FindILRSubPanel<CardPanel>();
            if (panel == null || panel.isDealingCards) return;
            int first = 0, second = 0;
            if (id == 24007 || id == 25014)
            {
                var grid = panel.GetCardGrids();
                if (grid == null || grid.Count == 0) return;
                if (grid[0] != null) first = ItemKey(grid[0].GetCard(),true);
                if (grid.Count > 1 && grid[1] != null) second = ItemKey(grid[1].GetCard(),true);
            }
            else if (id == 24009 || id == 25009 || id == 26005)
            {
                var hand = panel.GetHandCards();
                if (hand == null) return;
                bool ordinary = id == 26005 && BattleManager.Instance.currentGameStatus.round < 12;
                for (int i = hand.Count - 1; i >= 0 && first == 0; i--) first = ItemKey(hand[i],ordinary);
                if (first == 0) return;
            }
            _pool.Effects.Prepare(id,first,second);
        }

        static int BottleThird(BattlePlayerPrivateData data)
        {
            BattleTalentData bottle;
            if (data.talentDatas == null || !data.talentDatas.TryGetValue(199,out bottle) ||
                bottle == null || bottle.commonParams == null || bottle.commonParams.Count < 3) return -1;
            int raw = bottle.commonParams[2];
            return raw > 0 ? OfficialCountKey(raw) : 0;
        }

        void OnDeckChanged(HookContext hook)
        {
            // Re-read the game state after a count merge or a full player refresh.
            if (_panel != null && !SceneLoader.isLoading)
            {
                object arg = hook.Args != null && hook.Args.Length > 0 ? hook.Args[0] : null;
                var player = arg as PlayerData;
                var source = arg as Dictionary<int,int>;
                if (player != null && player.privateData != null && player.privateData.uid == GameClientUtil.uid)
                    source = player.privateData.deckCardCount;
                Observe(source);
            }
            _nextRead = 0;
        }

        public override void OnUpdate()
        {
            if (SceneLoader.isLoading || _panel == null) return;

            float now = Time.realtimeSinceStartup;
            if (now < _nextRead) return;
            _nextRead = now + 0.5f;
            bool observed = Observe();
            if (_panel.IsOpen) { if (observed && CanOpenLibrary()) Refresh(); else Close(); }
        }

        bool Observe(Dictionary<int,int> delta = null)
        {
            var manager = BattleManager.Instance;
            var status = manager == null ? null : manager.currentGameStatus;
            if (!IsOwnMatch(status)) return false;
            var match = _pool.Bind(GameClientUtil.uid, status.codeId, status.beginTs, status.round);
            if (match == DeckPoolState.MatchRead.Skip) return false;
            if (match == DeckPoolState.MatchRead.New && _panel != null) _panel.ResetView();

            _sample.Clear();
            var source = status.playerPrivateData.deckCardCount;
            if (source != null)
                foreach (KeyValuePair<int, int> pair in source)
                    if (pair.Value >= 0) _sample[OfficialCountKey(pair.Key)] = pair.Value;
            _fresh.Clear();
            if (delta != null)
                foreach (var pair in delta)
                    if (pair.Value >= 0) _fresh[OfficialCountKey(pair.Key)] = pair.Value;
            var me = status.GetMainPlayerData();
            if (me != null)
                _pool.Effects.Observe(status,me,_pool,_sample,_fresh,BottleThird(status.playerPrivateData));
            _pool.Observe(_sample);
            if (_savedVersion != _pool.SaveVersion)
            {
                _savedVersion = _pool.SaveVersion;
                try { _ctx.Data.Set(SaveKey, _pool.Save()); }
                catch (Exception ex)
                {
                    if (!_saveWarned) _ctx.Log.Error("牌库总览：保存重连缓存失败", ex);
                    _saveWarned = true;
                }
            }
            return true;
        }

        void Refresh()
        {
            var status = BattleManager.Instance.currentGameStatus;
            _panel.Refresh(status, status.GetMainPlayerData(), _pool);
        }

        void Toggle()
        {
            if (_panel == null || !CanOpenLibrary() || IsAnyInputFocused()) return;
            if (_panel.IsOpen) { Close(); return; }
            if (!Observe()) return;
            _panel.Open();
            if (_panel.IsOpen) { if (CanOpenLibrary()) Refresh(); else Close(); }
        }

        void Close() { if (_panel != null) _panel.Close(); }

        public override void OnSceneChanged(GameScene scene)
        {
            if (scene != GameScene.Placement) Close();
        }

        public override void OnDisable()
        {
            if (_panel != null) _panel.Destroy();
            _panel = null;
            _pool.Clear();
        }
        internal static int OfficialCountKey(int cardId)
        {
            Dictionary<int, CardConfig> configs = ConfigManager.cardConfigDict;
            CardConfig cardConfig;
            if (configs == null || !configs.TryGetValue(cardId, out cardConfig) || cardConfig == null) return cardId;

            int baseCardId = CardFactory.GetBaseCardId(cardId);
            CardConfig baseConfig;
            bool hasBase = configs.TryGetValue(baseCardId, out baseConfig) && baseConfig != null;
            bool isTransfer = hasBase && baseConfig.subcategory == Subcategory.ZhuanHuan && baseConfig.linkageId != 0;
            int linkedBaseId = isTransfer ? CardFactory.GetBaseCardId(baseConfig.linkageId) : 0;
            bool hasLinkedBase = linkedBaseId > 0 && configs.ContainsKey(linkedBaseId);
            return DeckCountKeyRules.Resolve(cardId, baseCardId, hasBase, isTransfer, linkedBaseId, hasLinkedBase);
        }

        static bool IsOwnMatch(GameStatus status)
        {
            if (status == null || status.playerPrivateData == null) return false;
            var manager = BattleManager.Instance;
            bool self = status.playerPrivateData.uid == GameClientUtil.uid && status.SelfIsPlayer();
            // Official practice uses PracticeMode too. Offline arena runs in replay mode.
            bool observer = (manager != null && manager.replaying) || SceneDetector.IsObserver();
            return DeckLibraryPolicy.CanObserve(self, observer, status.gameMode == GameMode.ReviewMode);
        }

        static bool CanOpenLibrary()
        {
            BattleManager manager = BattleManager.Instance;
            if (manager == null) return false;
            GameStatus status = manager.currentGameStatus;
            bool placement = SceneDetector.Detect() == GameScene.Placement && manager.currentScene == SceneType.修炼阶段;
            return DeckLibraryPolicy.CanOpen(placement, IsOwnMatch(status),
                status != null && status.SelfAlive(), manager.selfHasShowSettled);
        }

        bool IsAnyInputFocused()
        {
            if (_panel != null && _panel.IsSearchFocused) return true;
            EventSystem eventSystem = EventSystem.current;
            GameObject selected = eventSystem != null ? eventSystem.currentSelectedGameObject : null;
            if (selected == null) return false;
            TMP_InputField textInput = selected.GetComponentInParent<TMP_InputField>();
            if (textInput != null && textInput.isFocused) return true;
            InputField legacyInput = selected.GetComponentInParent<InputField>();
            return legacyInput != null && legacyInput.isFocused;
        }
    }
}
