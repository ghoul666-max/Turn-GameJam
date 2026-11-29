using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Turn.Core;

namespace Turn.View
{
    /// <summary>
    /// 升级 / 宝箱三选一（11/28，绘本纸片风格，Figma「UI 页面」第一版）。运行时自己搭 UI，GameManager 自动挂上，替代旧的 UpgradeUI 面板显示。
    ///   · 压暗游戏画面（HUD 还看得见），顶部缎带「升级！ Lv x」/「宝箱！」+ 淡淡的放射线，一行副标题；
    ///   · 三张纸卡：数字键帽、标签（新词条 / 强化 · 归属武器；宝箱代价是红色）、插图（归属武器图标 + 效果小徽章）、名字、等级圆点、一句说明；
    ///     高亮的那张抬高、金色光圈、底部「选这个 Space」；宝箱代价卡红边 + 红色虚线；
    ///   · 操作：1 / 2 / 3 直接选（GameManager 里），←→ 切换高亮、Space / Enter 确认（GameManager 调 Move / Highlight），鼠标悬停高亮、点击直接选。
    /// 单向：只把选择转成回调（GameManager 调 ISessionSystem.TryChooseUpgrade），不直接改升级数据。
    /// </summary>
    public sealed class PaperUpgradeUI : MonoBehaviour
    {
        /// <summary>打开后多久才接受 Space / Enter / 点击确认（防止翻滚连按时误选）。</summary>
        private const float ConfirmDelay = 0.35f;

        private ITurnContext _ctx;
        private Action<int> _onChoose;

        private Canvas _canvas;
        private RectTransform _root;
        private Image _rays;
        private Image _banner;
        private Text _bannerTitle;
        private Text _bannerLevel;
        private Text _subtitle;
        private RectTransform _cards;
        private RectTransform _hint;

        private readonly List<UpgradeOption> _options = new List<UpgradeOption>();
        private bool _chest;
        private int _highlight;
        private float _openedAt;

        public bool IsOpen { get { return _root != null && _root.gameObject.activeSelf; } }
        /// <summary>当前高亮的选项下标。</summary>
        public int Highlight { get { return _highlight; } }
        /// <summary>打开够久了，可以用 Space / Enter 确认。</summary>
        public bool CanConfirm { get { return IsOpen && _options.Count > 0 && Time.unscaledTime - _openedAt >= ConfirmDelay; } }

        public void Bind(ITurnContext ctx, Action<int> onChoose)
        {
            Unbind();
            _ctx = ctx;
            _onChoose = onChoose;
            EnsureUI();
            ctx.Events.Subscribe<PhaseChangedEvent>(OnPhaseChanged);
            Show(false);
        }

        public void Unbind()
        {
            if (_ctx == null) return;
            _ctx.Events.Unsubscribe<PhaseChangedEvent>(OnPhaseChanged);
            _ctx = null;
        }

        private void OnDestroy()
        {
            Unbind();
        }

        private void OnPhaseChanged(PhaseChangedEvent evt)
        {
            bool open = evt.Phase == RunPhase.LevelUp || evt.Phase == RunPhase.Chest;
            if (open) Open();
            else Show(false);
        }

        private void Show(bool visible)
        {
            if (_root != null) _root.gameObject.SetActive(visible);
        }

        /// <summary>←→：高亮左 / 右一张（循环）。</summary>
        public void Move(int step)
        {
            if (!IsOpen || _options.Count == 0 || step == 0) return;
            SetHighlight(((_highlight + step) % _options.Count + _options.Count) % _options.Count);
        }

        private void SetHighlight(int index)
        {
            if (index == _highlight || index < 0 || index >= _options.Count) return;
            _highlight = index;
            RebuildCards();
        }

        private void Choose(int index)
        {
            if (!IsOpen || index < 0 || index >= _options.Count) return;
            if (Time.unscaledTime - _openedAt < ConfirmDelay) return;
            Action<int> cb = _onChoose;
            if (cb != null) cb(index);
        }

        // ---------------- 打开 / 刷新 ----------------

        private void Open()
        {
            if (_ctx == null) return;
            EnsureUI();
            _options.Clear();
            IReadOnlyList<UpgradeOption> list = _ctx.Progression.Options;
            for (int i = 0; i < list.Count && i < 3; i++) _options.Add(list[i]);
            _chest = _ctx.Progression.OptionsFromChest;
            _highlight = _options.Count > 1 ? 1 : 0; // 默认高亮中间那张（和设计稿一致）
            _openedAt = Time.unscaledTime;

            string weapon = LoadoutName();
            _banner.sprite = PaperUI.UI(_chest ? "Choose/banner_chest" : "Choose/banner_levelup");
            _bannerTitle.text = _chest ? "宝箱！" : "升级！";
            _bannerTitle.rectTransform.anchoredPosition = new Vector2(_chest ? 294f : 284f, _bannerTitle.rectTransform.anchoredPosition.y);
            _bannerLevel.gameObject.SetActive(!_chest);
            int level = _ctx.Progression.Level;
            _bannerLevel.text = "Lv " + level;
            _subtitle.text = _chest
                ? weapon + " · 选一项 —— 有的选项带代价"
                : "Lv " + Mathf.Max(1, level - 1) + " → " + level + " · " + weapon + " · 选一项";
            RebuildCards();
            BuildHint();
            Show(true);
        }

        private string LoadoutName()
        {
            ILoadoutSystem l = _ctx.Loadout;
            if (l.Scheme == LoadoutScheme.DualMain) return WeaponKinds.DisplayName(l.Equipped) + " / " + WeaponKinds.DisplayName(l.Standby);
            return l.Sub != SubWeaponKind.None ? WeaponKinds.DisplayName(l.Equipped) + " + " + SubWeaponKinds.DisplayName(l.Sub) : WeaponKinds.DisplayName(l.Equipped);
        }

        private void Update()
        {
            if (!IsOpen) return;
            float t = Time.unscaledTime;
            if (_rays != null) _rays.color = PaperUI.Alpha(PaperUI.Paper, 0.07f + 0.03f * Mathf.Sin(t * 2f));
            // 打开时卡片轻轻弹出
            float k = Mathf.Clamp01((t - _openedAt) / 0.18f);
            float s = 0.92f + 0.08f * (1f - (1f - k) * (1f - k));
            if (_cards != null) _cards.localScale = new Vector3(s, s, 1f);
        }

        // ---------------- 搭 UI ----------------

        private void EnsureUI()
        {
            if (_canvas != null) return;
            var go = new GameObject("PaperUpgradeUI", typeof(RectTransform));
            go.layer = 5;
            go.transform.SetParent(transform, false);
            _canvas = go.AddComponent<Canvas>();
            _canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            _canvas.sortingOrder = 30; // HUD 之上、流程界面（暂停 / 标题）之下
            var scaler = go.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(PaperUI.RefW, PaperUI.RefH);
            scaler.matchWidthOrHeight = 0.5f;
            go.AddComponent<GraphicRaycaster>();

            _root = PaperUI.Node("三选一", go.transform);
            PaperUI.Fill(_root);
            Image dim = PaperUI.FillImg(_root, "压暗", null, PaperUI.Alpha(PaperUI.Ink, 0.7f), Image.Type.Simple);
            dim.raycastTarget = true; // 挡住后面的点击

            RectTransform top = PaperUI.Group(_root, "标题", 0f, 0f, 1920f, 300f, 0.5f, 1f);
            _rays = PaperUI.Img(top, "放射线", PaperUI.UI("Choose/rays"), PaperUI.Alpha(PaperUI.Paper, 0.08f), 400f, -60f, 1120f, 420f);
            _banner = PaperUI.Img(top, "缎带", PaperUI.UI("Choose/banner_levelup"), Color.white, 496f, 104f, 928f, 104f);
            _bannerTitle = PaperUI.Txt(_banner.rectTransform, "大标题", "升级！", 64, PaperUI.Ink, false, TextAnchor.MiddleCenter, 284f, 0f, 400f, 104f);
            _bannerLevel = PaperUI.Txt(_banner.rectTransform, "等级", "Lv 1", 36, PaperUI.Ink, true, TextAnchor.MiddleCenter, 634f, 0f, 180f, 104f);
            _subtitle = PaperUI.Txt(top, "副标题", "", 26, PaperUI.Paper, false, TextAnchor.MiddleCenter, 260f, 234f, 1400f, 40f);

            _cards = PaperUI.Group(_root, "卡片", 0f, 0f, 1920f, 1080f, 0.5f, 0.5f);
            _cards.pivot = new Vector2(0.5f, 0.5f);
            _cards.anchoredPosition = new Vector2(0f, 0f);
            _hint = PaperUI.Group(_root, "操作提示", 0f, 904f, 1920f, 56f, 0.5f, 0f);
            _root.gameObject.SetActive(false);
        }

        private void BuildHint()
        {
            PaperUI.ClearChildren(_hint);
            var tokens = new List<string>();
            for (int i = 0; i < _options.Count; i++)
            {
                if (i > 0) tokens.Add(" / ");
                tokens.Add("[" + (i + 1) + "]");
            }
            tokens.AddRange(new[] { " 直接选 · ", "[←]", "[→]", " 切换 · ", "[Space]", " 确认 · 选择时游戏暂停" });
            PaperUI.HintRow(_hint, "提示", 960f, 0f, 56f, 22, tokens.ToArray(), true, 980f);
        }

        private void RebuildCards()
        {
            PaperUI.ClearChildren(_cards);
            int n = _options.Count;
            // 设计稿：三张卡 x = 270 / 740 / 1210，宽 420；少于三张时整体居中
            float x0 = 960f - (n * 420f + (n - 1) * 50f) * 0.5f;
            for (int i = 0; i < n; i++)
            {
                bool on = i == _highlight;
                float x = x0 + i * 470f;
                float y = on ? 306f : 322f;
                float rot = on ? 0f : (n == 3 ? (1 - i) * 2f : 0f);
                BuildCard(i, _options[i], x, y, rot, on);
            }
        }

        private void BuildCard(int index, UpgradeOption o, float x, float y, float rot, bool on)
        {
            const float w = 420f, h = 560f;
            const float cx = w * 0.5f;
            bool curse = o.Curse != ChestCurse.None;
            RectTransform card = PaperUI.Node((index + 1) + " " + o.Name, _cards);
            PaperUI.LocalCenter(card, x + w * 0.5f, y + h * 0.5f, w, h);
            card.localRotation = Quaternion.Euler(0f, 0f, rot);

            if (on)
            {
                PaperUI.Img(card, "光圈", PaperUI.Prim("card_fill"), PaperUI.Alpha(PaperUI.Gold, 0.4f), -14f, -14f, w + 28f, h + 28f, Image.Type.Sliced);
                PaperUI.Img(card, "光圈描边", PaperUI.Prim("card_line"), PaperUI.Gold, -12f, -12f, w + 24f, h + 24f, Image.Type.Sliced);
                PaperUI.Img(card, "光圈描边 2", PaperUI.Prim("card_line"), PaperUI.Gold, -10f, -10f, w + 20f, h + 20f, Image.Type.Sliced);
            }
            Image paper, line;
            PaperUI.Card(card, "纸卡", 0f, 0f, w, h, PaperUI.Paper, curse ? PaperUI.Red : PaperUI.Ink, true, out paper, out line);
            if (curse)
            {
                PaperUI.Img(card, "红边 2", PaperUI.Prim("card_line"), PaperUI.Red, 1f, 1f, w - 2f, h - 2f, Image.Type.Sliced);
                PaperUI.Img(card, "红色虚线", PaperUI.UI("Prims/stitch"), PaperUI.Alpha(PaperUI.Red, 0.6f), -6f, -6f, w + 12f, h + 12f, Image.Type.Tiled).fillCenter = false;
            }

            // 键帽 + 标签
            PaperUI.Keycap(card, (index + 1).ToString(), 24f, 24f, 40f, true, 44f);
            string owner = BuildIds.OwnerName(o.Build);
            string tag = curse ? "代价" : (o.FromLevel <= 0 ? "新词条 · " : "强化 · ") + owner;
            Color tagFill = curse ? PaperUI.Red : (o.FromLevel <= 0 ? PaperUI.Gold : PaperUI.Paper2);
            Text probe = PaperUI.Txt(card, "量宽", tag, 17, PaperUI.Ink, false, TextAnchor.MiddleCenter, 0f, 0f, 10f, 10f);
            float tw = Mathf.Clamp(probe.preferredWidth + 36f, 96f, 230f);
            Destroy(probe.gameObject);
            RectTransform tagRt = PaperUI.Card(card, "标签", w - 24f - tw, 28f, tw, 34f, tagFill, PaperUI.Ink, false);
            PaperUI.Txt(tagRt, "字", tag, 17, curse ? PaperUI.Paper : PaperUI.Ink, false, TextAnchor.MiddleCenter, 0f, 0f, tw, 34f);

            // 插图：归属武器 / 代价图标 + 效果小徽章
            RectTransform art = PaperUI.Circle(card, "插图底", cx, 186f, 192f, curse ? PaperUI.RedLight : PaperUI.Paper2, PaperUI.Ink);
            PaperUI.Img(art, "内圈虚线", PaperUI.Prim("circle_dash"), PaperUI.Kraft, 12f, 12f, 168f, 168f);
            PaperUI.Icon(art, "插图", IllustrationFor(o), 96f, 92f, 124f);
            if (!curse)
            {
                Sprite badge = PaperUI.UI("Effects/" + EffectKey(o.Build));
                PaperUI.Icon(art, "效果", badge, 158f, 156f, 60f);
            }

            // 名字
            PaperUI.Txt(card, "名字", o.Name, 46, curse ? PaperUI.Red : PaperUI.Ink, false, TextAnchor.MiddleCenter, 0f, 304f, w, 64f);

            // 等级：文字 + 圆点
            string lv = curse ? "代价 " + o.FromLevel + " → " + o.ToLevel + " 层" : "Lv " + o.FromLevel + " → " + o.ToLevel;
            int max = curse || _ctx == null ? 0 : Mathf.Min(8, _ctx.Progression.MaxLevel(o.Build));
            Text lvText = PaperUI.Txt(card, "等级", lv, 21, PaperUI.Ink2, !curse, TextAnchor.MiddleLeft, 0f, 364f, 200f, 30f);
            float textW = lvText.preferredWidth;
            const float pip = 18f, pipGap = 6f;
            float total = textW + (max > 0 ? 14f + max * pip + (max - 1) * pipGap : 0f);
            float lx = cx - total * 0.5f;
            PaperUI.Local(lvText.rectTransform, lx, 364f, textW + 4f, 30f);
            for (int k = 0; k < max; k++)
            {
                float px = lx + textW + 14f + k * (pip + pipGap) + pip * 0.5f;
                Color fill = k < o.ToLevel ? (k < o.FromLevel ? PaperUI.Gold2 : PaperUI.Gold) : PaperUI.Track;
                PaperUI.Circle(card, "等级点 " + (k + 1), px, 379f, pip, fill, PaperUI.Ink);
            }

            PaperUI.DashLine(card, "分隔线", PaperUI.Kraft, 40f, 414f, w - 80f);
            PaperUI.Para(card, "说明", o.Description, 23, 16, PaperUI.Ink2, TextAnchor.UpperCenter, 30f, 432f, w - 60f, on ? 76f : 104f);

            if (on)
            {
                RectTransform btn = PaperUI.Card(card, "确认", cx - 96f, h - 44f, 192f, 54f, PaperUI.Ink, PaperUI.Ink, true);
                PaperUI.Txt(btn, "字", "选这个", 25, PaperUI.Paper, false, TextAnchor.MiddleLeft, 20f, 0f, 100f, 54f);
                PaperUI.Keycap(btn, "Space", 112f, 11f, 32f, false, 64f);
            }

            // 整张卡：悬停高亮、点击选择
            paper.raycastTarget = true;
            int idx = index;
            PaperUI.Click(paper, () => Choose(idx), false);
            var trigger = paper.gameObject.AddComponent<EventTrigger>();
            var enter = new EventTrigger.Entry { eventID = EventTriggerType.PointerEnter };
            enter.callback.AddListener(_ => SetHighlight(idx));
            trigger.triggers.Add(enter);
        }

        private Sprite IllustrationFor(UpgradeOption o)
        {
            switch (o.Curse)
            {
                case ChestCurse.Frail: return PaperUI.UI("Curses/Frail");
                case ChestCurse.Fury: return PaperUI.UI("Curses/Fury");
                case ChestCurse.Haste: return PaperUI.UI("Curses/Haste");
            }
            if (BuildIds.IsSub(o.Build)) return PaperUI.UI("Subs/" + BuildIds.SubOf(o.Build));
            return PaperUI.UI("Weapons/" + BuildIds.WeaponOf(o.Build));
        }

        /// <summary>按词条编号的名字猜效果类型，配一个小徽章（弹药 / 攻速 / 伤害 / 暴击 / 眩晕 / 减速 / 吸血 / 加速 / 范围 / 穿透 / 冲击环 / 返还 / 多发）。</summary>
        private static string EffectKey(BuildId id)
        {
            string n = id.ToString();
            if (Has(n, "Lifesteal", "WallHeal")) return "lifesteal";
            if (Has(n, "Crit", "Execute")) return "crit";
            if (Has(n, "Stun", "PinTime")) return "stun";
            if (Has(n, "Slow", "Decay", "Floor", "PostSlow")) return "slow";
            if (Has(n, "PostHaste", "SpeedBoost", "SpeedBonus", "DrawHaste", "BulletSpeed")) return "haste";
            if (Has(n, "BurstRing", "Blast")) return "ring";
            if (Has(n, "Refund", "Reload", "CooldownCut", "KillSplit")) return "refund";
            if (Has(n, "Pierce", "ThroughWalls", "Falloff")) return "pierce";
            if (Has(n, "Ammo", "HandSize")) return "ammo";
            if (Has(n, "Rate", "Interval")) return "rate";
            if (Has(n, "Double", "Spread", "Count", "Jumps", "Split", "ExtraMark", "ExtraIntent", "Secondary", "DoubleDrop", "Diagonal", "MinTwo", "TrimDeck"))
                return "multi";
            if (Has(n, "Area", "Range", "Size", "Width", "Radius", "Length", "Angle", "Thickness", "Pull", "Knockback")) return "area";
            if (Has(n, "Damage", "Bonus", "Ramp", "Boost", "Vulnerable", "Hurt", "Mark", "Overlap", "Intent")) return "damage";
            return "plus";
        }

        private static bool Has(string s, params string[] keys)
        {
            for (int i = 0; i < keys.Length; i++)
                if (s.IndexOf(keys[i], StringComparison.Ordinal) >= 0) return true;
            return false;
        }
    }
}
