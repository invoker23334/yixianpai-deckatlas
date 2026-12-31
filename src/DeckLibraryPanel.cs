using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using Cysharp.Threading.Tasks;
using Proto;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Yx.ModSdk;
using Yx.ModSdk.Hooks;
using Yx.Shared;
using Yx.ModSdk.Unity;

namespace YxDeckAtlas
{
    public sealed class DeckLibraryPanel
    {
        const string PanelName = "CardIllustrationPanel";
        const string BadgeName = "YixianHudDeckAtlasBadge";
        const BindingFlags PrivateField = BindingFlags.Instance | BindingFlags.NonPublic;
        static readonly FieldInfo TitlesField = typeof(CardIllustrationPanel).GetField("m_LevelTitles", PrivateField);
        static readonly FieldInfo ListField = typeof(CardIllustrationPanel).GetField("m_CardList", PrivateField);
        static readonly FieldInfo ItemsField = typeof(IllustrationCardRow).GetField("m_Cards", PrivateField);
        static readonly string[] Categories = { "门派", "副职", "特殊" };
        static readonly Color Gold = new Color(1f, 0.86f, 0.57f);
        static readonly Color Ink = new Color(0.11f, 0.10f, 0.09f, 0.98f);
        readonly ModContext _ctx;
        readonly UiKit _ui;
        readonly List<GameObject> _hidden = new List<GameObject>();
        readonly Dictionary<GameObject, BadgeView> _badges = new Dictionary<GameObject, BadgeView>();
        readonly Dictionary<int, int> _badgeEntries = new Dictionary<int, int>();
        readonly List<int> _rendered = new List<int>();
        readonly UiButton[] _tabs = new UiButton[3];
        readonly GameObject[] _selectionMarks = new GameObject[3];
        Sprite _cutSprite;
        Texture2D _cutTexture;
        readonly List<VirtualScrollItemData> _rows = new List<VirtualScrollItemData>();
        List<DeckPoolEntry> _entries = new List<DeckPoolEntry>();
        List<IllustrationLevelTitle> _titles;
        VirtualScrollRect _cardList;
        GridLayoutGroup _grid;
        LayoutElement _layout;
        CardIllustrationPanel _panel;
        GameObject _bar;
        TextMeshProUGUI _empty, _total;
        readonly string[] _captions = { "门派", "副职", "特殊" };
        int _category, _version = -1;
        string _scope;
        bool _hooksReady, _failed;

        sealed class BadgeView
        {
            readonly TextMeshProUGUI[] _labels;
            readonly Image _edge, _fill;
            int _count = int.MinValue;
            string _prefix;

            public BadgeView(GameObject badge)
            {
                _labels = badge.GetComponentsInChildren<TextMeshProUGUI>(true);
                _edge = badge.GetComponent<Image>();
                _fill = badge.transform.Find("ink").GetComponent<Image>();
            }

            public void UpdateCount(DeckPoolEntry entry)
            {
                int count = entry.Count;
                if (_count == count && _prefix == entry.Prefix) return;
                _prefix = entry.Prefix;
                if (_labels.Length == 2) _labels[0].text = _prefix;
                _count = count;
                bool unknown = count < 0;
                bool zero = count == 0;
                if (_labels.Length == 2) _labels[1].text = unknown ? "—" : "<mspace=0.60em>" + N(count) + "</mspace>";
                var text = unknown ? new Color(0.84f, 0.83f, 0.77f) : new Color(1f, 0.94f, 0.77f);
                foreach (var label in _labels) label.color = text;
                _edge.color = unknown ? new Color(0.60f, 0.57f, 0.50f) :
                    zero ? new Color(0.88f, 0.64f, 0.43f) : new Color(0.83f, 0.68f, 0.42f);
                _fill.color = unknown ? new Color(0.25f, 0.27f, 0.26f) :
                    zero ? new Color(0.38f, 0.15f, 0.12f) : new Color(0.12f, 0.19f, 0.20f);
            }
        }

        public DeckLibraryPanel(ModContext ctx)
        {
            _ctx = ctx;
            _ui = new UiKit(ctx);
            var group = ctx.Hooks.Group("牌库图鉴");
            var show = group.Prefix(PanelName, "OnShow", 0, SkipNativeSideEffects);
            var tabs = group.Prefix(PanelName, "OnToggleValueChanged", 1, SkipNativeSideEffects);
            var hide = group.Postfix(PanelName, "OnHide", 0, OnNativeHide);
            var bind = group.Postfix("IllustrationCardRow", "Bind", 1, OnRowBound);
            _hooksReady = TitlesField != null && ListField != null && ItemsField != null &&
                show != null && tabs != null && hide != null && bind != null;
            if (!_hooksReady)
            {
                group.CancelAll();
                _ctx.Log.Warn("牌库总览：原生图鉴接口未就绪。");
            }
        }

        public bool IsOpen { get { return _panel != null && _panel.transform != null && !_panel.hiding && _panel.panel.isShow; } }
        public bool IsSearchFocused { get { return false; } }

        bool SkipNativeSideEffects(HookContext h)
        {
            // Only the view opened by this Mod: don't grant gallery missions or show its unrestricted categories.
            if (_panel == null || !ReferenceEquals(h.Instance, _panel)) return true;
            h.Skip(null);
            return false;
        }

        void OnNativeHide(HookContext h)
        {
            if (_panel != null && ReferenceEquals(h.Instance, _panel)) Release();
        }

        public void Open()
        {
            if (!_hooksReady || _failed || _panel != null) return;
            try
            {
                var battle = ILRPanelBase.FindILRPanel<BattlePanel>();
                if (battle == null) return;
                var native = battle.FindILRSubPanelRuntime(PanelName) as CardIllustrationPanel;
                if (native == null || native.panel == null)
                {
                    _ctx.Log.Warn("牌库总览：当前备战场景未能加载原生图鉴。");
                    return;
                }
                // The native prefab is active on first load; a visible instance still needs the Mod view.
                var titles = TitlesField.GetValue(native) as List<IllustrationLevelTitle>;
                var list = ListField.GetValue(native) as VirtualScrollRect;
                var toggles = native.FindGameObject("Toggles");
                var left = native.FindGameObject("ToggleScrollView");
                if (titles == null || titles.Count == 0 || toggles == null || left == null ||
                    list == null || list.itemPrefab == null)
                    throw new InvalidOperationException("原生图鉴缺少列表或页签。");
                var grid = list.itemPrefab.GetComponent<GridLayoutGroup>();
                var layout = list.itemPrefab.GetComponent<LayoutElement>();
                if (grid == null || grid.constraintCount < 1 || layout == null)
                    throw new InvalidOperationException("原生图鉴缺少卡行布局。");
                _panel = native;
                _titles = titles;
                _cardList = list;
                _grid = grid;
                _layout = layout;
                var stock = toggles.GetComponentsInChildren<Toggle>(true);
                for (int i = 0; i < stock.Length; i++) HideObject(stock[i].gameObject);
                HideObject(left);
                BuildControls(toggles.transform);
                _version = -1;
                _scope = null;
                _panel.ShowNormal(false);
            }
            catch (Exception ex)
            {
                _failed = true;
                _ctx.Log.Error("牌库总览：打开原生图鉴失败", ex);
                Close();
            }
        }

        void HideObject(GameObject obj)
        {
            if (obj == null || !obj.activeSelf) return;
            _hidden.Add(obj);
            obj.SetActive(false);
        }

        void BuildControls(Transform parent)
        {
            _bar = CreateImage(parent, "YixianHudDeckAtlasTabs", new Color(0f, 0f, 0f, 0f), false);
            _bar.AddComponent<LayoutElement>().ignoreLayout = true;
            var rect = _bar.GetComponent<RectTransform>();
            rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.sizeDelta = new Vector2(546f, 56f);
            PrepareCutSprite();
            for (int i = 0; i < Categories.Length; i++)
            {
                int index = i;
                _tabs[i] = _ui.TextButton(rect, "category", Categories[i], new Vector2(i * 142f, 0f), new Vector2(136f, 56f),
                    delegate { Select(index); });
                var button = _tabs[i].GameObject.GetComponent<Button>();
                var highlight = _tabs[i].GameObject.GetComponent<Image>();
                highlight.sprite = null;
                highlight.color = Color.white;
                button.transition = Selectable.Transition.ColorTint;
                var colors = button.colors;
                colors.normalColor = Color.clear;
                colors.highlightedColor = new Color(1f, 0.92f, 0.76f, 0.12f);
                colors.selectedColor = Color.clear;
                colors.pressedColor = new Color(1f, 0.92f, 0.76f, 0.20f);
                colors.colorMultiplier = 1f;
                button.colors = colors;

                Transform tab = _tabs[i].GameObject.transform;
                var mark = CreateImage(tab, "selected-paper", Color.clear, false);
                _selectionMarks[i] = mark;
                Place(mark, new Vector2(0.5f, 0.5f), new Vector2(136f, 56f), Vector2.zero);
                mark.transform.SetAsFirstSibling();
                Plate(mark.transform, "gold-edge", new Vector2(0.5f, 0.5f), new Vector2(132f, 52f), new Vector2(0f, 1f),
                    new Color(0.73f, 0.55f, 0.30f));
                Plate(mark.transform, "paper", new Vector2(0.5f, 0.5f), new Vector2(128f, 48f), new Vector2(0f, 1f),
                    new Color(0.92f, 0.84f, 0.66f));
                var line = CreateImage(mark.transform, "gold-rule", new Color(0.83f, 0.66f, 0.37f), false);
                Place(line, new Vector2(0.5f, 0.5f), new Vector2(75f, 1f), new Vector2(0f, -26f));
                var diamond = CreateImage(mark.transform, "gold-diamond", Gold, false);
                Place(diamond, new Vector2(0.5f, 0.5f), new Vector2(6f, 6f), new Vector2(0f, -26f));
                diamond.transform.localEulerAngles = new Vector3(0f, 0f, 45f);

                if (i < 2)
                {
                    var divider = CreateImage(rect, "category-divider", new Color(0.84f, 0.71f, 0.50f, 0.32f), false);
                    Place(divider, new Vector2(0f, 0.5f), new Vector2(1f, 27f), new Vector2(i * 142f + 139f, 0f));
                }
            }
            var split = CreateImage(rect, "total-divider", new Color(0.84f, 0.71f, 0.50f, 0.5f), false);
            Place(split, new Vector2(0f, 0.5f), new Vector2(1f, 35f), new Vector2(423f, 0f));
            _total = _ui.Label(rect, "sum", "合计", new Vector2(426f,0f), new Vector2(120f,56f), 19f);
            _total.alignment = TextAlignmentOptions.Center;
            _total.enableWordWrapping = false;
            _total.enableAutoSizing = true;
            _total.fontSizeMin = 15f;
            _total.fontSizeMax = 19f;
            _total.raycastTarget = false;
            _total.color = Gold;
            var root = _panel.transform;
            _empty = _ui.Label(root, "YxDeckEmpty", "当前没有这类牌", Vector2.zero, new Vector2(440f, 50f), 27f);
            var emptyRect = _empty.GetComponent<RectTransform>();
            emptyRect.anchorMin = emptyRect.anchorMax = emptyRect.pivot = new Vector2(0.5f, 0.5f);
            emptyRect.anchoredPosition = Vector2.zero;
            _empty.alignment = TextAlignmentOptions.Center;
            _empty.color = Ink;
            _empty.raycastTarget = false;
            _empty.gameObject.SetActive(false);
            StyleTabs();
        }

        void StyleTabs()
        {
            for (int i = 0; i < _tabs.Length; i++)
            {
                bool selected = i == _category;
                _selectionMarks[i].SetActive(selected);
                foreach (var label in _tabs[i].GameObject.GetComponentsInChildren<TextMeshProUGUI>(true))
                {
                    label.color = selected ? Ink : new Color(1f, 0.93f, 0.78f);
                    label.fontSize = 19f;
                    label.enableWordWrapping = false;
                    label.enableAutoSizing = true;
                    label.fontSizeMin = 15f;
                    label.fontSizeMax = 19f;
                    label.alignment = TextAlignmentOptions.Center;
                    label.text = _captions[i];
                    label.fontStyle = selected ? FontStyles.Bold : FontStyles.Normal;
                }
            }
        }

        void Select(int category)
        {
            if (!IsOpen || _category == category) return;
            _category = category;
            _rendered.Clear();
            StyleTabs();
            Render(true);
            UpdateBadges();
        }

        public void Refresh(GameStatus status, BattlePlayerData me, DeckPoolState pool)
        {
            if (_panel != null && !IsOpen)
            {
                if (_panel.transform == null || _panel.hiding) Release();
                return;
            }
            if (!IsOpen || status == null || me == null) return;
            string scope = N((int)me.level) + ":" + N((int)me.career) + ":" + N((int)me.sect) + ":" + N((int)status.seasonMec) + ":" + N(status.round);
            if (DeckPoolCatalog.ExcludesQiRefining(me)) scope += ":excludeQiRefining";
            var priv = status.playerPrivateData;
            if (priv.FZJXCareers != null)
                foreach (KeyValuePair<int, int> career in priv.FZJXCareers) scope += ":" + N(career.Value);
            if (status.seasonMec == SeasonMechanismType.XianMo && priv.xianMoData != null && priv.xianMoData.strategies != null)
                foreach (SelectionData selection in priv.xianMoData.strategies)
                {
                    if (selection == null) continue;
                    int id = selection.selected, value;
                    scope += "/" + N(id);
                    if (priv.xianMoData.tempDatas != null && priv.xianMoData.tempDatas.TryGetValue(id, out value)) scope += "t" + N(value);
                    if (priv.xianMoData.counters != null && priv.xianMoData.counters.TryGetValue(id, out value)) scope += "c" + N(value);
                }
            if (_version != pool.Version || scope != _scope)
            {
                _entries = DeckPoolCatalog.Read(status, me, pool);
                var totals = PoolTotals.Read(_entries, pool.Effects.Uncertain);
                _captions[0] = (DeckPoolCatalog.Rotated(status) ? "门派·天衍" : "门派") + "\n" +
                    PoolTotals.Text(totals.Sect, totals.SectEstimate);
                _captions[1] = "副职\n" + totals.CareerLabel;
                _captions[2] = totals.Other > 0 ? "特殊\n另计" + PoolTotals.Text(totals.Other, totals.OtherEstimate) : "特殊";
                _total.text = "合计\n" + totals.All;
                StyleTabs();
                _version = pool.Version;
                bool first = _scope == null;
                _scope = scope;
                Render(first);
            }
            UpdateBadges();
        }

        void Render(bool force)
        {
            var ids = new List<int>();
            _badgeEntries.Clear();
            for (int i = 0; i < _entries.Count; i++)
            {
                DeckPoolEntry row = _entries[i];
                if (row.Category != _category + 1) continue;
                ids.Add(row.CardId);
                if (!_badgeEntries.ContainsKey(row.CardId)) _badgeEntries.Add(row.CardId, i);
            }
            bool changed = force || ids.Count != _rendered.Count;
            for (int i = 0; !changed && i < ids.Count; i++) changed = ids[i] != _rendered[i];
            if (!changed) return;
            foreach (GameObject badge in _badges.Keys) if (badge != null) badge.SetActive(false);
            _rendered.Clear();
            _rendered.AddRange(ids);
            int anchor = force ? 0 : _cardList.firstVisibleIndex;
            _rows.Clear();
            float top = DeckRowLayout.Gap;
            for (int i = 0; i < _titles.Count; i++)
            {
                int realm = DeckLibraryOrder.RealmAtSlot(_titles.Count, i);
                var cards = new List<CardConfig>();
                foreach (DeckPoolEntry row in _entries)
                {
                    if (row.Realm != realm || row.Category != _category + 1) continue;
                    CardConfig config;
                    if (ConfigManager.cardConfigDict.TryGetValue(row.CardId, out config) && config != null)
                        cards.Add(config);
                }

                var title = _titles[i];
                title.gameObject.SetActive(cards.Count > 0);
                if (cards.Count == 0) continue;
                var section = new DeckRowLayout(cards.Count, _grid.constraintCount, _grid.cellSize.y,
                    _grid.spacing.y, _grid.padding.vertical, _layout.minHeight);
                title.SetData((Level)realm, top, section.Height);
                for (int line = 0; line < section.Count; line++)
                {
                    _rows.Add(new IllustrationCardRowData {
                        cards = cards, start = section.Start(line), height = section.RowHeight(line)
                    });
                }
                top += section.Height + DeckRowLayout.Gap;
            }
            _empty.gameObject.SetActive(_rows.Count == 0);
            _cardList.SetData(_rows, DeckRowLayout.Gap);
            if (anchor > 0 && _rows.Count > 0) _cardList.ScrollTo(Math.Min(anchor, _rows.Count - 1));
        }

        void OnRowBound(HookContext h)
        {
            // Scrolling reuses cells between count snapshots. Only label rows we supplied.
            if (_panel == null || _cardList == null || h.Args.Length != 1) return;
            for (int i = 0; i < _rows.Count; i++)
                if (ReferenceEquals(_rows[i], h.Args[0]))
                {
                    UpdateRow(h.Instance as IllustrationCardRow);
                    return;
                }
        }

        void UpdateBadges()
        {
            // Quantities may change without changing the order or rebinding the rows.
            if (_cardList == null) return;
            for (int i = 0; i < _rows.Count; i++)
                UpdateRow(_cardList.GetItem(i) as IllustrationCardRow);
        }

        void UpdateRow(IllustrationCardRow row)
        {
            if (row == null || row.transform == null || !row.transform.gameObject.activeInHierarchy) return;
            var items = ItemsField.GetValue(row) as List<IllustrationCardItem>;
            if (items == null) return;
            for (int i = 0; i < row.cardCount && i < items.Count; i++)
            {
                var item = items[i];
                if (item == null || item.cardItem == null || item.cardItem.cardConfig == null) continue;
                item.ownerPanelName = PanelName;
                int id = item.cardItem.cardConfig.id;
                int entryIndex;
                // Native card rect moves independently of its grid cell during entrance animation.
                Transform frame = item.cardItem.rt;
                if (frame == null) continue;
                var existing = frame.Find(BadgeName);
                if (!_badgeEntries.TryGetValue(id, out entryIndex))
                {
                    if (existing != null && existing.gameObject.activeSelf) existing.gameObject.SetActive(false);
                    continue;
                }
                if (!item.cardItem.IsFrontFace()) UniTaskExtensions.Forget(item.cardItem.FlipCardFace(false, false));
                var badge = existing == null ? CreateBadge(frame) : existing.gameObject;
                BadgeView view;
                if (!_badges.TryGetValue(badge, out view))
                {
                    view = new BadgeView(badge);
                    _badges.Add(badge, view);
                }
                view.UpdateCount(_entries[entryIndex]);
                if (!badge.activeSelf) badge.SetActive(true);
            }
        }

        GameObject CreateBadge(Transform parent)
        {
            var corner = new Vector2(1f, 1f);
            GameObject badge = Plate(parent, BadgeName, corner, new Vector2(72f, 33f), new Vector2(-7f, -4f), Gold);
            badge.GetComponent<RectTransform>().pivot = new Vector2(1f, 0.5f);
            Plate(badge.transform, "ink", new Vector2(0.5f, 0.5f), new Vector2(69f, 30f), Vector2.zero, Ink);
            var caption = _ui.Label(badge.transform, "prefix", "余", new Vector2(8f, 0f), new Vector2(19f, 33f), 16f);
            var number = _ui.Label(badge.transform, "number", "", new Vector2(27f, 0f), new Vector2(37f, 33f), 25f);
            caption.alignment = number.alignment = TextAlignmentOptions.Center;
            caption.raycastTarget = number.raycastTarget = false;
            number.fontStyle = FontStyles.Bold;
            number.enableWordWrapping = false;
            return badge;
        }

        void PrepareCutSprite()
        {
            if (_cutSprite != null) return;
            const int width = 96, height = 40, cut = 6;
            _cutTexture = new Texture2D(width, height, TextureFormat.RGBA32, false);
            var pixels = new Color32[width * height];
            for (int y = 0; y < height; y++)
                for (int x = 0; x < width; x++)
                {
                    int corner = Math.Min(x, width - 1 - x) + Math.Min(y, height - 1 - y);
                    pixels[y * width + x] = new Color32(255, 255, 255, (byte)(corner < cut ? 0 : corner == cut ? 150 : 255));
                }
            _cutTexture.SetPixels32(pixels);
            _cutTexture.Apply();
            _cutTexture.wrapMode = TextureWrapMode.Clamp;
            _cutSprite = Sprite.Create(_cutTexture, new Rect(0f, 0f, width, height), new Vector2(0.5f, 0.5f));
        }

        GameObject Plate(Transform parent, string name, Vector2 anchor, Vector2 size, Vector2 position, Color color)
        {
            var obj = CreateImage(parent, name, color, false);
            obj.GetComponent<Image>().sprite = _cutSprite;
            Place(obj, anchor, size, position);
            return obj;
        }

        static void Place(GameObject obj, Vector2 anchor, Vector2 size, Vector2 position)
        {
            var rect = obj.GetComponent<RectTransform>();
            rect.anchorMin = rect.anchorMax = anchor;
            rect.sizeDelta = size;
            rect.anchoredPosition = position;
        }
        static GameObject CreateImage(Transform parent, string name, Color color, bool raycast)
        {
            var obj = new GameObject(name, typeof(RectTransform), typeof(Image));
            obj.transform.SetParent(parent, false);
            var img = obj.GetComponent<Image>();
            img.color = color;
            img.raycastTarget = raycast;
            return obj;
        }

        public void Close()
        {
            if (_panel == null) return;
            if (_panel.transform != null && !_panel.hiding && _panel.panel.isShow) _panel.Hide();
            if (_panel != null) Release();
        }

        void Release()
        {
            var old = _panel;
            _panel = null;
            _rows.Clear();
            if (old != null && old.transform != null && _cardList != null)
            {
                try
                {
                    _cardList.SetData(_rows);
                    for (int i = 0; i < _titles.Count; i++)
                        if (_titles[i] != null && _titles[i].transform != null) _titles[i].gameObject.SetActive(false);
                }
                catch (Exception ex) { _ctx.Log.Error("牌库总览：清空虚拟列表失败", ex); }
            }
            foreach (GameObject badge in _badges.Keys) if (badge != null) { badge.SetActive(false); UnityEngine.Object.Destroy(badge); }
            foreach (GameObject obj in _hidden) if (obj != null) obj.SetActive(true);
            if (_bar != null) { _bar.SetActive(false); UnityEngine.Object.Destroy(_bar); }
            if (_empty != null) UnityEngine.Object.Destroy(_empty.gameObject);
            _bar = null;
            _empty = null;
            _total = null;
            _titles = null;
            _cardList = null;
            _grid = null;
            _layout = null;
            _rendered.Clear();
            _badges.Clear();
            _badgeEntries.Clear();
            _hidden.Clear();
        }

        public void ResetView()
        {
            Close();
            _category = 0;
            _version = -1;
        }

        public void Destroy()
        {
            Close();
            if (_cutSprite != null) UnityEngine.Object.Destroy(_cutSprite);
            if (_cutTexture != null) UnityEngine.Object.Destroy(_cutTexture);
        }

        static string N(int value) { return value.ToString(CultureInfo.InvariantCulture); }
    }
}
