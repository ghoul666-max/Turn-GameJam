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
    ///   · 三张卡（12/01 换成美术的卡牌图，Resources/UI/Card）：棕边普通卡 / 红边宝箱代价卡；头部星条 = 当前等级 → 下一级；
    ///     紫色插画区放标签、插图（归属武器图标 + 效果小徽章）、名字、说明；新词条右上角贴 NEW；左上角数字键帽；
    ///     高亮的那张抬高 + 金色（代价卡粉色）光晕 + 底部「选这个 Space」；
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

        // ---------------- 卡牌（12/01：换成美术的「卡牌.png」，切图在 Resources/UI/Card） ----------------
        // 原图卡框 1464×2152，这里按宽 392 显示；下面带 k 的坐标都是原图像素 × k。
        private const float CardW = 392f;
        private const float CardH = 576f;
        private const float CardGap = 60f;

        private void RebuildCards()
        {
            PaperUI.ClearChildren(_cards);
            int n = _options.Count;
            // 三张卡宽 392、间距 60；少于三张时整体居中
            float x0 = 960f - (n * CardW + (n - 1) * CardGap) * 0.5f;
            for (int i = 0; i < n; i++)
            {
                bool on = i == _highlight;
                float x = x0 + i * (CardW + CardGap);
                float y = on ? 286f : 304f;
                float rot = on ? 0f : (n == 3 ? (1 - i) * 2f : 0f);
                BuildCard(i, _options[i], x, y, rot, on);
            }
        }

        private void BuildCard(int index, UpgradeOption o, float x, float y, float rot, bool on)
        {
            const float w = CardW, h = CardH;
            const float cx = w * 0.5f;
            const float k = CardW / 1464f;
            bool curse = o.Curse != ChestCurse.None;
            bool isNew = o.FromLevel <= 0;
            RectTransform card = PaperUI.Node((index + 1) + " " + o.Name, _cards);
            PaperUI.LocalCenter(card, x + w * 0.5f, y + h * 0.5f, w, h);
            card.localRotation = Quaternion.Euler(0f, 0f, rot);

            // 高亮光晕（普通卡金色、代价卡粉红）：原图里光晕比卡框向左上多 (107, 90) / (104, 73)
            if (on)
            {
                float gx = (curse ? -104f : -107f) * k, gy = (curse ? -73f : -90f) * k;
                PaperUI.Img(card, "光晕", PaperUI.UI(curse ? "Card/glow_curse" : "Card/glow_normal"), Color.white, gx, gy, 1672f * k, 2336f * k);
            }

            // 卡框：普通 = 棕边，宝箱代价 = 红边
            Sprite frameSprite = PaperUI.UI(curse ? "Card/frame_curse" : "Card/frame_normal");
            PaperUI.Img(card, "投影", frameSprite, PaperUI.Alpha(PaperUI.Ink, 0.35f), 5f, 7f, w, h);
            Image frame = PaperUI.Img(card, "卡框", frameSprite, Color.white, 0f, 0f, w, h);

            // 头部等级星条：当前等级 → 下一级（金星 / 代价橙星）。原图画到 5 → 6，更高的按 5 → 6 显示
            int step = Mathf.Clamp(o.FromLevel, 0, 5);
            PaperUI.Img(card, "等级 " + o.FromLevel + " → " + o.ToLevel, PaperUI.UI((curse ? "Card/lv_red_" : "Card/lv_gold_") + step),
                Color.white, 165f * k, 148f * k, 1118f * k, 284f * k);

            // 紫色插画区（约 x 24–368，y 129–546）：标签、插图、名字、说明
            string tag = curse ? "宝箱代价" : BuildIds.OwnerName(o.Build) + (isNew ? " · 新词条" : " · 强化");
            PaperUI.Txt(card, "标签", tag, 20, curse ? PaperUI.Red : PaperUI.Ink2, false, TextAnchor.MiddleCenter, 24f, 138f, w - 48f, 30f);
            PaperUI.Icon(card, "插图", IllustrationFor(o), cx, 238f, 150f);
            if (!curse) PaperUI.Icon(card, "效果", EffectFor(o.Build), cx + 62f, 288f, 58f);
            PaperUI.Txt(card, "名字", o.Name, 44, curse ? PaperUI.Red : PaperUI.Ink, false, TextAnchor.MiddleCenter, 0f, 320f, w, 58f);
            PaperUI.Img(card, "说明底", PaperUI.Prim("card_fill"), PaperUI.Alpha(PaperUI.Paper, 0.82f), 40f, 386f, w - 80f, 144f, Image.Type.Sliced);
            PaperUI.Para(card, "说明", o.Description, 22, 15, PaperUI.Ink, TextAnchor.MiddleCenter, 54f, 394f, w - 108f, 128f);

            // 新词条：右上角斜贴 NEW
            if (isNew)
            {
                Image stamp = PaperUI.Img(card, "NEW", PaperUI.UI("Card/new"), Color.white, 0f, 0f, 132f, 36f);
                PaperUI.LocalCenter(stamp.rectTransform, w - 58f, 14f, 132f, 36f);
                stamp.rectTransform.localRotation = Quaternion.Euler(0f, 0f, -10f);
            }

            // 数字键帽贴在左上角
            PaperUI.Keycap(card, (index + 1).ToString(), -10f, -12f, 40f, true, 44f);

            if (on)
            {
                RectTransform btn = PaperUI.Card(card, "确认", cx - 96f, h - 24f, 192f, 54f, PaperUI.Ink, PaperUI.Ink, true);
                PaperUI.Txt(btn, "字", "选这个", 25, PaperUI.Paper, false, TextAnchor.MiddleLeft, 20f, 0f, 100f, 54f);
                PaperUI.Keycap(btn, "Space", 112f, 11f, 32f, false, 64f);
            }

            // 整张卡：悬停高亮、点击选择
            frame.raycastTarget = true;
            int idx = index;
            PaperUI.Click(frame, () => Choose(idx), false);
            var trigger = frame.gameObject.AddComponent<EventTrigger>();
            var enter = new EventTrigger.Entry { eventID = EventTriggerType.PointerEnter };
            enter.callback.AddListener(_ => SetHighlight(idx));
            trigger.triggers.Add(enter);
        }

        private Sprite IllustrationFor(UpgradeOption o)
        {
            return IllustrationFor(o.Build, o.Curse);
        }

        /// <summary>升级选择与已获强化查看页共用同一套既有插图。</summary>
        public static Sprite IllustrationFor(BuildId build, ChestCurse curse)
        {
            switch (curse)
            {
                case ChestCurse.Frail: return PaperUI.UI("Curses/Frail");
                case ChestCurse.Fury: return PaperUI.UI("Curses/Fury");
                case ChestCurse.Haste: return PaperUI.UI("Curses/Haste");
            }
            if (BuildIds.IsSub(build)) return PaperUI.UI("Subs/" + BuildIds.SubOf(build));
            return PaperUI.UI("Weapons/" + BuildIds.WeaponOf(build));
        }

        public static Sprite EffectFor(BuildId build) { return PaperUI.UI("Effects/" + EffectKey(build)); }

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
