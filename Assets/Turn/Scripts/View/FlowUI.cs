using System;
using Turn.Core;
using System.Collections;
using UnityEngine;
using UnityEngine.UI;

namespace Turn.View
{
    /// <summary>
    /// 流程界面（程序A）：标题页、暂停菜单、胜利 / 失败结算。由 GameManager 自动挂上，运行时自己搭 UI，场景里不需要摆东西；
    /// 想改标题文字就在编辑器里给 GameManager 手动加上本组件再改 Inspector。
    ///   · 11/28 换成绘本纸片风格（Figma「UI 页面」：标题页用第一版、武器选择用第二版），公用的配色 / 摆放工具在 PaperUI；
    ///   · 标题页：一本“绘本封面”，Space / Enter / 点按钮开始 → 出战选择页（另有音量设置 V、窗口设置 O、退出游戏 Esc，退出前弹确认） → 选好后封面像翻页一样往左翻开，露出这一局；
    ///   · 出战选择页：主武器 → 副武器，每一页由 GameManager 用 ShowSelectPage 填（左列表 + 右详情卡）；
    ///     按数字直接选，或 ↑↓（←→ 也行）切换 + Space / Enter 确认，点一行 = 高亮、再点一次或点「选这把」= 确认，Esc 返回上一步；
    ///     结算界面的「换武器重开」也会打开它（不经过封面）；
    ///   · 暂停（Esc / P）：继续 / 查看强化（B）/ 音量设置（V）/ 窗口设置（O）/ 重打本关（R）/ 回到标题（T）；强化子页用既有卡框展示当前等级与效果；
    ///   · 音量设置（标题页、暂停菜单都能打开）：总音量 / 音乐 / 音效三条滑条 + 静音 + 恢复默认，
    ///     鼠标拖动，或 ↑↓ 选一行、←→ 每次 ±5%，Esc 返回；设置存在 PlayerPrefs（TurnVolume），立即生效；
    ///   · 窗口设置（O，标题页、暂停菜单都能打开，11/27）：窗口化 / 全屏 / 无边框窗口三选一，点选或 ↑↓ + Space / Enter，Esc 返回；
    ///     存在 PlayerPrefs（TurnDisplay），立即切换，下次打开游戏沿用；
    ///   · 结算：失败 → 重打本关（R / Enter）；胜利 → 从第一关开始（R / Enter）；都可以回到标题（T）。
    /// 文字格式（11/27 统一）：按钮 =「动作（快捷键）」，没有快捷键就只写动作；提示行 =「键 动作 · 键 动作」，多个键用「 / 」，
    /// 方向键写「↑↓」「←→」；标签和值之间用全角冒号「：」。
    /// 只负责显示和按钮，具体做什么由 GameManager 传进来的回调决定（onStart 在封面开始翻开时调用）；键盘输入也由 GameManager 统一读取。
    /// 用到按钮，需要场景里有 EventSystem（白模生成器已经建好）。
    /// </summary>
    public sealed class FlowUI : MonoBehaviour
    {
        [Header("标题页文字")]
        [SerializeField] private string gameTitle = LoreCopy.GameTitle;
        [SerializeField] private string subtitle = LoreCopy.Subtitle;
        [SerializeField] private string kicker = "一本会翻面的绘本";
        [Tooltip("标题页左下角的调试按键提示（打包给玩家时可以清空）。")]
        [SerializeField] private string debugHint = "调试：F1 数值面板 · F2 遮挡物 · F4 无敌 · F5 加速 · F6 切武器";
        [Tooltip("显示标题页底部调试文字；默认隐藏，不影响调试快捷键")]
        [SerializeField] private bool showDebugHints;
        [Tooltip("显示界面设置按钮并开放 H 入口；隐藏时保留已选 HUD 布局")]
        [SerializeField] private bool showHudSettingsEntry;
        [Tooltip("音乐署名：Incompetech 的曲子是 CC BY 4.0，必须署名（见 docs/AUDIO-HANDOFF.md）。标题页底部和胜利结算都会显示。")]
        [SerializeField] private string credits = "Music by Kevin MacLeod (incompetech.com), licensed under CC BY 4.0.";

        /// <summary>音乐署名（胜利结算也会附上）。</summary>
        public string Credits { get { return credits; } }

        public const float OpenCoverTime = 0.7f;

        private static readonly Color CoverColor = new Color(0.34f, 0.2f, 0.15f, 1f);
        private static readonly Color PaperColor = new Color(0.96f, 0.92f, 0.82f, 1f);
        private static readonly Color InkColor = new Color(0.22f, 0.17f, 0.12f, 1f);
        private static readonly Color ButtonColor = new Color(0.3f, 0.22f, 0.16f, 1f);
        private static readonly Color ButtonTextColor = new Color(0.98f, 0.95f, 0.88f, 1f);

        private Canvas _canvas;
        private RectTransform _title;
        private GameObject _pause;
        private GameObject _result;
        private Text _resultTitle;
        private Text _resultBody;
        private Text _resultPrimaryLabel;
        private RectTransform _resultCard;
        private GameObject _resultStats;
        private GameObject _resultEquipment;
        private readonly Text[] _resultValues = new Text[4];
        private readonly Text[] _resultStatLabels = new Text[4];
        private readonly Image[] _resultStatIcons = new Image[4];
        private static readonly string[] ResultStatIconNames = { "time", "lv", "kill", "roll" };
        private Text _resultLoadout;
        private Image _resultWeapon;
        private Text _resultNote;
        private Text _resultHint;
        private Text _resultStamp;
        private Image _resultSeal;
        private Image _resultSealIcon;
        private const float ResultWidth = 1000f;
        private const float ResultHeight = 660f;
        private bool _resultVictory;
        private bool _resultCanContinueEndless;
        private Coroutine _opening;

        private Action _onStart;
        private Action _onOpenSelect;
        private Action<int> _onCardChosen;
        private Action _onResume;
        private Action _onRestartLevel;
        private Action _onRestartFromFirst;
        private Action _onTitle;
        private Action _onContinueEndless;

        // 音量设置
        private GameObject _volume;
        private RectTransform _volumeCard;
        private readonly Slider[] _volumeSliders = new Slider[TurnVolume.ChannelCount];
        private readonly Text[] _volumeValues = new Text[TurnVolume.ChannelCount];
        private readonly Image[] _volumeRows = new Image[TurnVolume.ChannelCount];
        private readonly Image[] _volumeRowLines = new Image[TurnVolume.ChannelCount];
        private Text _volumeStatus;
        private Image _volumeStatusPaper, _mutePaper;
        private Text _muteLabel;
        private int _volumeRow;
        private bool _volumeRefreshing;
        private float _lastPreview = -10f;
        private Action _onVolumePreview;

        /// <summary>音量设置界面是否打开（打开时 GameManager 只把 ↑↓←→ / Esc 交给它）。</summary>
        public bool IsVolumeOpen { get { return _volume != null && _volume.activeSelf; } }

        // 窗口设置（11/27）
        private GameObject _display;
        private RectTransform _displayCard;
        private readonly Image[] _displayOptions = new Image[TurnDisplay.ModeCount];
        private readonly Image[] _displayCursors = new Image[TurnDisplay.ModeCount];
        private readonly Text[] _displayNames = new Text[TurnDisplay.ModeCount];
        private readonly Text[] _displayDescs = new Text[TurnDisplay.ModeCount];
        private readonly Text[] _displayStatus = new Text[TurnDisplay.ModeCount];
        private readonly Image[] _displayStatusPaper = new Image[TurnDisplay.ModeCount];
        private Text _displaySummary;
        private int _displayRow;
        private TurnDisplay.Mode _displayCurrent;

        /// <summary>窗口设置界面是否打开（打开时 GameManager 只把 ↑↓ / Space / Enter / Esc 交给它）。</summary>
        public bool IsDisplayOpen { get { return _display != null && _display.activeSelf; } }

        // 界面设置（11/28）：HUD 布局 + 图标风格
        private GameObject _hudPanel;
        private readonly Image[] _hudLayoutTiles = new Image[HudPrefs.LayoutCount];
        private readonly Image[] _hudLayoutCursors = new Image[HudPrefs.LayoutCount];
        private readonly Text[] _hudLayoutNames = new Text[HudPrefs.LayoutCount];
        private readonly Text[] _hudLayoutDescs = new Text[HudPrefs.LayoutCount];
        private readonly Image[] _hudIconTiles = new Image[HudPrefs.IconSetCount];
        private readonly Image[] _hudIconCursors = new Image[HudPrefs.IconSetCount];
        private readonly Text[] _hudIconNames = new Text[HudPrefs.IconSetCount];
        private Text[] _hudRowLabels = new Text[2];
        private int _hudRow;

        /// <summary>界面设置是否打开（打开时 GameManager 只把 ↑↓←→ / Esc / H 交给它）。</summary>
        public bool IsHudSettingsOpen { get { return _hudPanel != null && _hudPanel.activeSelf; } }

        // 退出确认（11/27）
        private GameObject _quit;
        private RectTransform _quitCard;

        /// <summary>退出确认框是否打开（打开时 GameManager 只把 Space / Enter / Esc 交给它）。</summary>
        public bool IsQuitOpen { get { return _quit != null && _quit.activeSelf; } }

        // 暂停菜单的「已选强化」卡片查看页
        private RectTransform _buildContent;
        private Text _buildHeader;
        private ScrollRect _buildScroll;
        private RectTransform _pauseCard;
        private GameObject _buildPanel;
        private RectTransform _buildCard;
        private readonly System.Collections.Generic.List<BuildEntry> _buildEntries = new System.Collections.Generic.List<BuildEntry>();
        private bool _buildDirty;
        public bool IsBuildListOpen { get { return _buildPanel != null && _buildPanel.activeInHierarchy; } }

        /// <summary>只读卡片快照：Header 时 Text 为分组标题；否则 Name / Description / Level 为当前已获得的效果。</summary>
        public struct BuildEntry
        {
            public string Text;
            public Color Color;
            public bool Header;
            public BuildId Build;
            public ChestCurse Curse;
            public string Name;
            public string Description;
            public int Level;
            public int MaxLevel;
        }

        /// <summary>拖动「总音量 / 音效」时的试听（GameManager 传 TurnAudio.PlayPreview）。</summary>
        public void SetVolumePreview(Action preview) { _onVolumePreview = preview; }

        public bool IsTitleOpen { get; private set; }
        /// <summary>选择页是否打开（标题流程里打开时 IsTitleOpen 也仍为 true）。</summary>
        public bool IsSelectOpen { get { return _select != null && _select.activeSelf; } }
        /// <summary>当前高亮的卡片下标。</summary>
        public int SelectHighlight { get { return _selectHighlight; } }
        /// <summary>当前这一页有几张卡。</summary>
        public int SelectCount { get { return _selectCount; } }

        /// <summary>详情卡上的一格数值（大数字 + 小标签）。</summary>
        public struct SelectStat
        {
            public string Value;
            public string Label;
            public SelectStat(string value, string label) { Value = value; Label = label; }
        }

        /// <summary>详情卡上的一行说明：左边小标签（铺垫 / 爆发 / 常态 / 翻滚），Burst = 紫色标签。</summary>
        public struct SelectLine
        {
            public string Tag;
            public string Text;
            public bool Burst;
            public SelectLine(string tag, string text, bool burst) { Tag = tag; Text = text; Burst = burst; }
        }

        /// <summary>
        /// 选择页上的一项（11/28 第二版：左边列表一行 + 右边详情卡）。Enabled = false 显示为未解锁：列表里变淡带锁，详情卡变淡、确认按钮不能点。
        /// Title = 名字；Icon = 详情卡图标；Badge = 详情卡右上角小标签（如「上次出战」）；LockText = 未解锁时列表右侧和详情卡标签上的文字；
        /// Stats = 最多 4 格数值；Lines = 说明行；Body = 没有 Lines 时显示的整段文字（兼容旧写法）。
        /// </summary>
        public struct SelectCard
        {
            public string Title;
            public string Flavor;
            public string Body;
            public Color Color;
            public bool Enabled;
            public Sprite Icon;
            public string Badge;
            public string LockText;
            public SelectStat[] Stats;
            public SelectLine[] Lines;
        }

        /// <summary>一页最多几项。</summary>
        public const int MaxSelectCards = 10;

        private GameObject _select;
        private Text _selectStepText;
        private Text _selectTitleText;
        private Text _selectProgress;
        private RectTransform _selectDots;
        private RectTransform _selectList;
        private RectTransform _selectDetail;
        private RectTransform _selectHint;
        private string _selectConfirm = "选这把";
        private readonly SelectCard[] _selectData = new SelectCard[MaxSelectCards];
        private int _selectCount;
        private int _selectHighlight;

        // 标题页插画的帧动画（狐狸跑、两只怪扑腾）
        private Image _titleFox;
        private Image[] _titleMonsters = new Image[2];
        private Sprite[] _foxFrames;
        private Sprite[][] _monsterFrames = new Sprite[2][];
        private Vector2[] _monsterHome = new Vector2[2];

        private Func<Action, bool> _startGate;
        public void SetStartGate(Func<Action, bool> gate) { _startGate = gate; }

        /// <summary>
        /// onOpenSelect：标题页点「开始」/ 结算界面点「换武器重开」时调用，由 GameManager 填好第一页后调 ShowSelectPage；传 null = 不用选择页，直接开局。
        /// onCardChosen：在选择页点了第 index 张卡（GameManager 决定翻到下一页还是 FinishSelect）。
        /// </summary>
        public void Setup(Action onStart, Action onResume, Action onRestartLevel, Action onRestartFromFirst, Action onTitle,
            Action onOpenSelect = null, Action<int> onCardChosen = null, Action onContinueEndless = null)
        {
            gameTitle = LoreCopy.GameTitle;
            subtitle = LoreCopy.Subtitle;
            _onStart = onStart;
            _onOpenSelect = onOpenSelect;
            _onCardChosen = onCardChosen;
            _onResume = onResume;
            _onRestartLevel = onRestartLevel;
            _onRestartFromFirst = onRestartFromFirst;
            _onTitle = onTitle;
            _onContinueEndless = onContinueEndless;
            EnsureUI();
        }

        // ---------------- 标题 ----------------

        public void ShowTitle()
        {
            EnsureUI();
            if (_opening != null)
            {
                StopCoroutine(_opening);
                _opening = null;
            }
            SetPause(false);
            HideResult();
            HideWeaponSelect();
            HideVolume();
            HideHudSettings();
            SetCoverOpen(0f);
            _title.gameObject.SetActive(true);
            IsTitleOpen = true;
        }

        /// <summary>标题页「开始」：有选择页就先打开武器选择页，否则直接翻开封面。重复调用无效。</summary>
        public void StartFromTitle()
        {
            if (!IsTitleOpen || _opening != null || IsSelectOpen) return;
            if (_startGate != null && _startGate(ContinueStartFromTitle)) return;
            ContinueStartFromTitle();
        }

        private void ContinueStartFromTitle()
        {
            if (!IsTitleOpen || _opening != null || IsSelectOpen) return;
            if (_onOpenSelect != null)
            {
                _onOpenSelect(); // GameManager 填第一页并调 ShowSelectPage
                if (IsSelectOpen) return;
            }
            OpenCoverNow();
        }

        /// <summary>封面往左翻开，翻完才放行游戏。</summary>
        private void OpenCoverNow()
        {
            if (!IsTitleOpen || _opening != null) return;
            Call(_onStart); // 开始翻开的那一刻通知（播翻页音效等）；翻完之前 IsTitleOpen 仍为 true，游戏不会开始
            _opening = StartCoroutine(OpenCover());
        }

        // ---------------- 出战选择（方案 → 主武器 → 第二主武器 / 副武器） ----------------

        /// <summary>
        /// 显示选择页的一页（第二版：左列表 + 右详情）。step = 小字步骤（如「第 1 / 2 步」）；title = 大标题；progress = 右上角（如「已解锁 4 / 8」）；
        /// stepIndex / stepCount = 右上角步骤圆点；confirm = 详情卡按钮文字；highlight = 默认高亮的那一项。
        /// </summary>
        public void ShowSelectPage(string step, string title, string progress, int stepIndex, int stepCount, string confirm, SelectCard[] cards, int highlight)
        {
            EnsureUI();
            SetPause(false);
            HideResult();
            _selectCount = cards != null ? Mathf.Min(cards.Length, MaxSelectCards) : 0;
            for (int i = 0; i < _selectCount; i++) _selectData[i] = cards[i];
            _selectConfirm = string.IsNullOrEmpty(confirm) ? "选这把" : confirm;
            _selectStepText.text = step;
            _selectTitleText.text = title;
            _selectProgress.text = progress;
            BuildStepDots(stepIndex, stepCount);
            BuildSelectHint();
            _select.SetActive(true);
            _select.transform.SetAsLastSibling();
            HighlightCard(highlight, 1);
        }

        public void HideWeaponSelect()
        {
            if (_select != null) _select.SetActive(false);
        }

        /// <summary>高亮第 index 项（循环）。未解锁的也能高亮（详情卡里看得到它是什么），只是不能确认。</summary>
        public void HighlightCard(int index, int direction)
        {
            if (_selectCount <= 0) return;
            _selectHighlight = ((index % _selectCount) + _selectCount) % _selectCount;
            RebuildSelectList();
            RebuildSelectDetail();
        }

        private void BuildStepDots(int stepIndex, int stepCount)
        {
            PaperUI.ClearChildren(_selectDots);
            stepCount = Mathf.Max(1, stepCount);
            float x = 420f - (stepCount * 34f + (stepCount - 1) * 30f);
            for (int i = 0; i < stepCount; i++)
            {
                bool done = i <= stepIndex;
                RectTransform dot = PaperUI.Circle(_selectDots, "步骤 " + (i + 1), x + 17f, 26f, 34f, done ? PaperUI.Ink : PaperUI.Paper, done ? PaperUI.Ink : PaperUI.Ink2);
                PaperUI.Txt(dot, "数字", (i + 1).ToString(), 18, done ? PaperUI.Paper : PaperUI.Ink2, true, TextAnchor.MiddleCenter, 0f, 0f, 34f, 34f);
                x += 34f;
                if (i < stepCount - 1)
                {
                    PaperUI.DashLine(_selectDots, "连接线", PaperUI.Ink2, x + 4f, 26f, 22f);
                    x += 30f;
                }
            }
        }

        private void BuildSelectHint()
        {
            PaperUI.ClearChildren(_selectHint);
            string last = _selectCount >= 10 ? "0" : _selectCount.ToString();
            PaperUI.HintRow(_selectHint, "提示", 960f, 0f, 56f, 24, new[]
            {
                "[1]", " – ", "[" + last + "]", " 直接选      ", "[↑]", "[↓]", " 切换      ", "[Space]", " 确认      ", "[Esc]", " 返回",
            }, false);
        }

        /// <summary>左边列表：选中的一行是深色底；未解锁的变淡，右边写解锁条件 + 锁。点一行 = 高亮，再点一次 = 确认。</summary>
        private void RebuildSelectList()
        {
            PaperUI.ClearChildren(_selectList);
            float step = _selectCount > 8 ? 624f / _selectCount : 78f;
            float rowH = Mathf.Min(70f, step - 6f);
            for (int i = 0; i < _selectCount; i++)
            {
                int index = i;
                SelectCard c = _selectData[i];
                bool on = i == _selectHighlight;
                float y = 10f + i * step;
                RectTransform row = PaperUI.Node("行 " + (i + 1) + " " + c.Title, _selectList);
                PaperUI.Local(row, 0f, y, 460f, rowH);
                if (on) PaperUI.Card(row, "选中底", 5f, 0f, 440f, rowH, PaperUI.Ink, PaperUI.Ink, true);
                else if (i < _selectCount - 1 && i + 1 != _selectHighlight) PaperUI.DashLine(row, "分隔线", PaperUI.Kraft, 18f, rowH + (step - rowH) * 0.5f, 412f);

                PaperUI.Keycap(row, i == 9 ? "0" : (i + 1).ToString(), 25f, (rowH - 32f) * 0.5f, 32f, !on);
                PaperUI.Circle(row, "色点", 92f, rowH * 0.5f, 20f, c.Enabled ? c.Color : PaperUI.Alpha(c.Color, 0.5f), on ? PaperUI.Paper : PaperUI.Ink);
                Color nameColor = on ? PaperUI.Paper : (c.Enabled ? PaperUI.Ink : PaperUI.Alpha(PaperUI.Ink2, 0.6f));
                PaperUI.Txt(row, "名字", c.Title, rowH >= 60f ? 34 : 28, nameColor, false, TextAnchor.MiddleLeft, 114f, 0f, 260f, rowH);
                if (!c.Enabled)
                {
                    PaperUI.Txt(row, "解锁条件", c.LockText ?? "未解锁", 17, on ? PaperUI.Alpha(PaperUI.Paper, 0.8f) : PaperUI.Ink2, false, TextAnchor.MiddleRight, 180f, 0f, 204f, rowH);
                    Image lockIcon = PaperUI.Img(row, "锁", PaperUI.UI("Prims/lock"), on ? PaperUI.Paper : Color.white, 396f, rowH * 0.5f - 18f, 30f, 36f);
                    lockIcon.preserveAspect = true;
                }
                else if (on)
                {
                    PaperUI.Img(row, "箭头", PaperUI.UI("Prims/chevron"), PaperUI.Paper, 400f, rowH * 0.5f - 15f, 24f, 30f);
                }
                Image hit = PaperUI.HitArea(row, "点击", 0f, 0f, 460f, rowH);
                PaperUI.Click(hit, () => { if (index == _selectHighlight) ChooseCard(index); else HighlightCard(index, 1); }, false);
            }
        }

        /// <summary>右边详情卡：色带 + 图标 + 大名字，最多 4 格数值，两行说明，右下角确认按钮。未解锁的整体变淡、按钮变灰。</summary>
        private void RebuildSelectDetail()
        {
            PaperUI.ClearChildren(_selectDetail);
            if (_selectCount <= 0) return;
            SelectCard c = _selectData[_selectHighlight];
            RectTransform card = PaperUI.Card(_selectDetail, "详情卡", 4f, 4f, 1150f, 640f, PaperUI.Paper, PaperUI.Ink, true);
            RectTransform body = PaperUI.Node("内容", card);
            PaperUI.Local(body, 0f, 0f, 1150f, 640f);
            var group = body.gameObject.AddComponent<CanvasGroup>();
            group.alpha = c.Enabled ? 1f : 0.5f;
            group.blocksRaycasts = false;

            // 色带 + 图标 + 名字
            PaperUI.Img(body, "色带", PaperUI.Prim("card_fill"), Color.Lerp(PaperUI.Paper, c.Color, 0.45f), 16f, 18f, 1118f, 150f, Image.Type.Sliced);
            RectTransform circle = PaperUI.Circle(body, "图标圆", 108f, 93f, 124f, PaperUI.Paper, PaperUI.Ink);
            PaperUI.Icon(circle, "图标", c.Icon, 62f, 62f, 96f);
            PaperUI.Txt(body, "名字", c.Title, 72, PaperUI.Ink, false, TextAnchor.MiddleLeft, 200f, 43f, 700f, 100f);

            // 数值格
            int n = c.Stats != null ? Mathf.Min(4, c.Stats.Length) : 0;
            if (n > 0)
            {
                const float gap = 24f, left = 46f, width = 1050f;
                float tw = (width - gap * (n - 1)) / n;
                for (int i = 0; i < n; i++)
                {
                    float x = left + i * (tw + gap);
                    RectTransform tile = PaperUI.Card(body, "数值 " + c.Stats[i].Label, x, 200f, tw, 112f, PaperUI.Paper2, PaperUI.Ink, true);
                    PaperUI.Txt(tile, "数值", c.Stats[i].Value, 50, PaperUI.Ink, true, TextAnchor.MiddleCenter, 0f, 8f, tw, 62f);
                    PaperUI.Txt(tile, "标签", c.Stats[i].Label, 20, PaperUI.Ink2, false, TextAnchor.MiddleCenter, 0f, 72f, tw, 28f);
                }
            }

            // 说明行
            float y = n > 0 ? 350f : 210f;
            if (c.Lines != null && c.Lines.Length > 0)
            {
                for (int i = 0; i < c.Lines.Length && y < 520f; i++)
                {
                    SelectLine line = c.Lines[i];
                    float h = Mathf.Max(56f, 520f - y);
                    Text t = PaperUI.Para(body, "说明 " + line.Tag, line.Text, 30, 22, PaperUI.Ink, TextAnchor.UpperLeft, 166f, y + 2f, 930f, h);
                    float used = Mathf.Clamp(t.preferredHeight, 40f, h);
                    t.rectTransform.sizeDelta = new Vector2(930f, used + 6f);
                    if (!string.IsNullOrEmpty(line.Tag))
                    {
                        RectTransform tag = PaperUI.Card(body, "标签 " + line.Tag, 46f, y, 96f, 44f, line.Burst ? PaperUI.Purple : PaperUI.Paper2, PaperUI.Ink, false);
                        PaperUI.Txt(tag, "字", line.Tag, 22, line.Burst ? PaperUI.Paper : PaperUI.Ink, false, TextAnchor.MiddleCenter, 0f, 0f, 96f, 44f);
                    }
                    y += Mathf.Max(64f, used + 28f);
                }
            }
            else if (!string.IsNullOrEmpty(c.Body))
            {
                PaperUI.Para(body, "说明", c.Body, 28, 20, PaperUI.Ink, TextAnchor.UpperLeft, 46f, y, 1050f, 520f - y);
            }

            // 右上角标签（未解锁时写解锁条件，不随内容变淡）
            string badge = c.Enabled ? c.Badge : (c.LockText ?? "未解锁");
            if (!string.IsNullOrEmpty(badge))
            {
                Text probe = PaperUI.Txt(card, "量宽", badge, 22, PaperUI.Ink, false, TextAnchor.MiddleCenter, 0f, 0f, 10f, 10f);
                float bw = Mathf.Max(120f, probe.preferredWidth + 44f);
                Destroy(probe.gameObject);
                RectTransform b = PaperUI.Card(card, "角标", 1114f - bw, 74f, bw, 42f, c.Enabled ? PaperUI.Gold : PaperUI.Red, PaperUI.Ink, true);
                PaperUI.Txt(b, "字", badge, 22, c.Enabled ? PaperUI.Ink : PaperUI.Paper, false, TextAnchor.MiddleCenter, 0f, 0f, bw, 42f);
            }

            // 风味文案独立成段，机制和数值仍由当前配置生成。
            if (!string.IsNullOrEmpty(c.Flavor))
                PaperUI.Para(body, "风味文案", c.Flavor, 28, 22, PaperUI.Purple,
                    TextAnchor.MiddleLeft, 46f, 532f, 730f, 78f);

            // 确认按钮
            Image btnPaper, btnLine;
            RectTransform btn = PaperUI.Card(card, "确认按钮", 816f, 532f, 292f, 72f, c.Enabled ? PaperUI.Ink : PaperUI.Track, c.Enabled ? PaperUI.Ink : PaperUI.Kraft, true, out btnPaper, out btnLine);
            PaperUI.Txt(btn, "字", c.Enabled ? _selectConfirm : "未解锁", 34, c.Enabled ? PaperUI.Paper : PaperUI.Ink2, false, TextAnchor.MiddleLeft, 34f, 0f, 160f, 72f);
            if (c.Enabled)
            {
                PaperUI.Keycap(btn, "Space", 184f, 17f, 38f, false, 90f);
                int index = _selectHighlight;
                PaperUI.Click(btnPaper, () => ChooseCard(index));
            }
        }

        /// <summary>点了第 index 张卡：不可选的忽略；可选的交给 GameManager（翻下一页或 FinishSelect）。</summary>
        public void ChooseCard(int index)
        {
            if (!IsSelectOpen || index < 0 || index >= _selectCount || !_selectData[index].Enabled) return;
            _selectHighlight = index;
            if (_onCardChosen != null) _onCardChosen(index);
        }

        /// <summary>选完了：关掉选择页；如果是从标题页来的，接着翻开封面。</summary>
        public void FinishSelect()
        {
            bool fromTitle = IsTitleOpen;
            HideWeaponSelect();
            if (fromTitle) OpenCoverNow();
        }

        private IEnumerator OpenCover()
        {
            for (float t = 0f; t < OpenCoverTime; t += Time.unscaledDeltaTime)
            {
                float k = Mathf.Clamp01(t / OpenCoverTime);
                SetCoverOpen(k * k * (3f - 2f * k));
                yield return null;
            }
            _title.gameObject.SetActive(false);
            SetCoverOpen(0f);
            IsTitleOpen = false;
            _opening = null;
        }

        /// <summary>封面翻开的进度：0 = 合上（铺满屏幕），1 = 完全翻开（绕左边书脊横向缩没）。</summary>
        private void SetCoverOpen(float k)
        {
            _title.localScale = new Vector3(Mathf.Max(0.0001f, 1f - k), 1f, 1f);
        }

        // ---------------- 音量设置 ----------------

        public void ShowVolume()
        {
            EnsureUI();
            _volume.SetActive(true);
            _volume.transform.SetAsLastSibling();
            RefreshVolume();
            HighlightVolumeRow(0);
            FitPaperDialog(_volumeCard, _volume);
        }

        public void HideVolume()
        {
            if (_volume == null || !_volume.activeSelf) return;
            _volume.SetActive(false);
            TurnVolume.Flush();
        }

        /// <summary>↑↓：换一行（循环）。</summary>
        public void VolumeMoveRow(int step)
        {
            if (!IsVolumeOpen) return;
            HighlightVolumeRow(((_volumeRow + step) % TurnVolume.ChannelCount + TurnVolume.ChannelCount) % TurnVolume.ChannelCount);
        }

        /// <summary>←→：当前行 ±5%。</summary>
        public void VolumeAdjust(int step)
        {
            if (!IsVolumeOpen) return;
            var channel = (TurnVolume.Channel)_volumeRow;
            float value = Mathf.Round((TurnVolume.Get(channel) + step * 0.05f) * 20f) / 20f;
            TurnVolume.Set(channel, value);
            RefreshVolume();
            Preview(channel);
        }

        private void HighlightVolumeRow(int row)
        {
            _volumeRow = row;
            for (int i = 0; i < _volumeRows.Length; i++)
                if (_volumeRows[i] != null)
                {
                    _volumeRows[i].color = i == row ? Color.Lerp(PaperUI.Paper2, PaperUI.PurpleLight, .4f) : PaperUI.Paper2;
                    _volumeRowLines[i].color = i == row ? PaperUI.Purple : PaperUI.Ink2;
                }
        }

        /// <summary>按存档刷新滑条 / 百分比 / 静音按钮（刷新期间不触发滑条回调）。</summary>
        private void RefreshVolume()
        {
            _volumeRefreshing = true;
            bool muted = TurnVolume.Muted;
            for (int i = 0; i < TurnVolume.ChannelCount; i++)
            {
                float v = TurnVolume.Get((TurnVolume.Channel)i);
                if (_volumeSliders[i] != null) _volumeSliders[i].value = v;
                if (_volumeValues[i] != null)
                {
                    _volumeValues[i].text = Mathf.RoundToInt(v * 100f) + "%";
                    _volumeValues[i].color = muted ? PaperUI.Ink2 : PaperUI.Purple;
                }
                if (_volumeSliders[i] != null)
                {
                    _volumeSliders[i].fillRect.GetComponent<Image>().color = muted ? PaperUI.Kraft : PaperUI.Purple;
                    _volumeSliders[i].handleRect.GetComponent<Image>().color = muted ? PaperUI.Paper2 : PaperUI.Gold;
                }
            }
            if (_muteLabel != null) _muteLabel.text = muted ? "取消静音" : "开启静音";
            if (_mutePaper != null) _mutePaper.color = muted ? PaperUI.PurpleLight : PaperUI.Paper2;
            if (_volumeStatus != null) _volumeStatus.text = muted ? "静音已开启" : "声音已开启";
            if (_volumeStatusPaper != null) _volumeStatusPaper.color = muted ? PaperUI.PurpleLight : PaperUI.Paper2;
            _volumeRefreshing = false;
        }

        private void OnVolumeSlider(int index, float value)
        {
            if (_volumeRefreshing) return;
            var channel = (TurnVolume.Channel)index;
            TurnVolume.Set(channel, value);
            HighlightVolumeRow(index);
            RefreshVolume();
            Preview(channel);
        }

        private void Preview(TurnVolume.Channel channel)
        {
            // 音乐本来就在放，调了马上听得出来；总音量 / 音效放一个短音效试听（拖动时最多每 0.12 秒一次）
            if (channel == TurnVolume.Channel.Music || _onVolumePreview == null) return;
            if (Time.unscaledTime - _lastPreview < 0.12f) return;
            _lastPreview = Time.unscaledTime;
            _onVolumePreview();
        }

        private void ToggleMute()
        {
            TurnVolume.Muted = !TurnVolume.Muted;
            RefreshVolume();
        }

        private void ResetVolume()
        {
            TurnVolume.ResetDefaults();
            RefreshVolume();
        }

        // ---------------- 窗口设置 ----------------

        public void ShowDisplay()
        {
            EnsureUI();
            _display.SetActive(true);
            _display.transform.SetAsLastSibling();
            _displayCurrent = TurnDisplay.Current;
            _displayRow = (int)_displayCurrent;
            RefreshDisplay();
            FitPaperDialog(_displayCard, _display);
        }

        public void HideDisplay()
        {
            if (_display != null) _display.SetActive(false);
        }

        /// <summary>↑↓（或 ←→）：移动光标（循环）。</summary>
        public void DisplayMove(int step)
        {
            if (!IsDisplayOpen || step == 0) return;
            _displayRow = ((_displayRow + step) % TurnDisplay.ModeCount + TurnDisplay.ModeCount) % TurnDisplay.ModeCount;
            RefreshDisplay();
        }

        /// <summary>Space / Enter：应用光标所在的选项。</summary>
        public void DisplayConfirm()
        {
            if (IsDisplayOpen) ChooseDisplay(_displayRow);
        }

        private void ChooseDisplay(int index)
        {
            if (index < 0 || index >= TurnDisplay.ModeCount) return;
            var mode = (TurnDisplay.Mode)index;
            _displayRow = index;
            if (mode != _displayCurrent) TurnDisplay.Set(mode); // Screen 下一帧才变，界面按选择显示
            _displayCurrent = mode;
            RefreshDisplay();
        }

        private void RefreshDisplay()
        {
            for (int i = 0; i < TurnDisplay.ModeCount; i++)
            {
                bool current = i == (int)_displayCurrent;
                var mode = (TurnDisplay.Mode)i;
                if (_displayOptions[i] != null)
                    _displayOptions[i].color = current ? Color.Lerp(PaperUI.Paper2, PaperUI.Gold, .28f)
                        : i == _displayRow ? Color.Lerp(PaperUI.Paper2, PaperUI.PurpleLight, .3f) : PaperUI.Paper2;
                if (_displayNames[i] != null)
                {
                    _displayNames[i].text = TurnDisplay.DisplayName(mode);
                    _displayNames[i].color = PaperUI.Ink;
                }
                if (_displayDescs[i] != null)
                    _displayDescs[i].color = PaperUI.Ink2;
                if (_displayCursors[i] != null)
                    _displayCursors[i].color = i == _displayRow ? PaperUI.Purple : Color.clear;
                if (_displayStatus[i] != null)
                {
                    _displayStatus[i].text = current ? "当前使用" : i == _displayRow ? "等待确认" : "点击应用";
                    _displayStatusPaper[i].color = current ? PaperUI.Gold : i == _displayRow ? PaperUI.PurpleLight : PaperUI.Paper;
                }
            }
            if (_displaySummary != null) _displaySummary.text = "当前模式：" + TurnDisplay.DisplayName(_displayCurrent);
        }

        // ---------------- 界面设置（11/28） ----------------

        public void ShowHudSettings()
        {
            if (!showHudSettingsEntry) return;
            EnsureUI();
            _hudPanel.SetActive(true);
            _hudPanel.transform.SetAsLastSibling();
            _hudRow = 0;
            RefreshHudSettings();
        }

        public void HideHudSettings()
        {
            if (_hudPanel != null) _hudPanel.SetActive(false);
        }

        /// <summary>↑↓：在「HUD 布局」和「图标风格」两行之间切换。</summary>
        public void HudSettingsMoveRow(int step)
        {
            if (!IsHudSettingsOpen || step == 0) return;
            _hudRow = 1 - _hudRow;
            RefreshHudSettings();
        }

        /// <summary>←→：当前行换到上一个 / 下一个选项，立刻生效（自动保存）。</summary>
        public void HudSettingsStep(int step)
        {
            if (!IsHudSettingsOpen || step == 0) return;
            if (_hudRow == 0)
            {
                int n = HudPrefs.LayoutCount;
                ChooseHudLayout((((int)HudPrefs.Layout + step) % n + n) % n);
            }
            else
            {
                int n = HudPrefs.IconSetCount;
                ChooseHudIcons((((int)HudPrefs.Icons + step) % n + n) % n);
            }
        }

        private void ChooseHudLayout(int index)
        {
            if (index < 0 || index >= HudPrefs.LayoutCount) return;
            _hudRow = 0;
            HudPrefs.Layout = (HudLayout)index;
            RefreshHudSettings();
        }

        private void ChooseHudIcons(int index)
        {
            if (index < 0 || index >= HudPrefs.IconSetCount) return;
            _hudRow = 1;
            HudPrefs.Icons = (HudIconSet)index;
            RefreshHudSettings();
        }

        private void RefreshHudSettings()
        {
            int layout = (int)HudPrefs.Layout;
            int icons = (int)HudPrefs.Icons;
            for (int i = 0; i < HudPrefs.LayoutCount; i++)
            {
                bool on = i == layout;
                if (_hudLayoutTiles[i] != null) _hudLayoutTiles[i].color = on ? ButtonColor : new Color(InkColor.r, InkColor.g, InkColor.b, 0.08f);
                if (_hudLayoutNames[i] != null) _hudLayoutNames[i].color = on ? ButtonTextColor : InkColor;
                if (_hudLayoutDescs[i] != null) _hudLayoutDescs[i].color = on ? new Color(ButtonTextColor.r, ButtonTextColor.g, ButtonTextColor.b, 0.85f) : new Color(InkColor.r, InkColor.g, InkColor.b, 0.7f);
                if (_hudLayoutCursors[i] != null) _hudLayoutCursors[i].color = on && _hudRow == 0 ? new Color(0.92f, 0.7f, 0.25f, 0.9f) : new Color(0f, 0f, 0f, 0f);
            }
            for (int i = 0; i < HudPrefs.IconSetCount; i++)
            {
                bool on = i == icons;
                if (_hudIconTiles[i] != null) _hudIconTiles[i].color = on ? ButtonColor : new Color(InkColor.r, InkColor.g, InkColor.b, 0.08f);
                if (_hudIconNames[i] != null) _hudIconNames[i].color = on ? ButtonTextColor : InkColor;
                if (_hudIconCursors[i] != null) _hudIconCursors[i].color = on && _hudRow == 1 ? new Color(0.92f, 0.7f, 0.25f, 0.9f) : new Color(0f, 0f, 0f, 0f);
            }
            for (int r = 0; r < _hudRowLabels.Length; r++)
            {
                if (_hudRowLabels[r] == null) continue;
                _hudRowLabels[r].color = r == _hudRow ? InkColor : new Color(InkColor.r, InkColor.g, InkColor.b, 0.55f);
                _hudRowLabels[r].text = (r == _hudRow ? "▶ " : "   ") + (r == 0 ? "HUD 布局" : "图标风格");
            }
        }

        // ---------------- 退出游戏 ----------------

        /// <summary>标题页「退出游戏」/ Esc：先弹确认框。</summary>
        public void ShowQuit()
        {
            EnsureUI();
            _quit.SetActive(true);
            _quit.transform.SetAsLastSibling();
            FitPaperDialog(_quitCard, _quit);
        }

        public void HideQuit()
        {
            if (_quit != null) _quit.SetActive(false);
        }

        /// <summary>确认退出：打包后关闭游戏；编辑器里停止 Play。</summary>
        public void ConfirmQuit()
        {
            TurnVolume.Flush();
            PlayerPrefs.Save();
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }

        // ---------------- 暂停 / 结算 ----------------

        public void SetPause(bool open)
        {
            EnsureUI();
            HideBuildList();
            _pause.SetActive(open);
            if (open) FitPaperDialog(_pauseCard, _pause);
        }

        /// <summary>缓存本次暂停的只读强化快照，打开查看页时再建立卡片。</summary>
        public void SetBuildList(string header, System.Collections.Generic.IList<BuildEntry> entries)
        {
            EnsureUI();
            if (_buildHeader != null) _buildHeader.text = header;
            _buildEntries.Clear();
            if (entries != null) for (int i = 0; i < entries.Count; i++) _buildEntries.Add(entries[i]);
            _buildDirty = true;
            if (IsBuildListOpen) RebuildOwnedCards();
        }

        public void ShowBuildList()
        {
            EnsureUI();
            if (!_pause.activeSelf) return;
            _buildPanel.SetActive(true);
            if (_buildDirty) RebuildOwnedCards();
            FitPaperDialog(_buildCard, _buildPanel);
            Canvas.ForceUpdateCanvases();
            _buildScroll.verticalNormalizedPosition = 1f;
        }

        public void HideBuildList()
        {
            if (_buildPanel != null) _buildPanel.SetActive(false);
        }

        public void ScrollBuildList(int step)
        {
            if (!IsBuildListOpen || step == 0) return;
            _buildScroll.verticalNormalizedPosition = Mathf.Clamp01(_buildScroll.verticalNormalizedPosition - step * .16f);
        }

        private void RebuildOwnedCards()
        {
            for (int i = _buildContent.childCount - 1; i >= 0; i--)
            {
                Transform child = _buildContent.GetChild(i);
                child.gameObject.SetActive(false);
                child.SetParent(null, false);
                if (Application.isPlaying) Destroy(child.gameObject);
                else DestroyImmediate(child.gameObject);
            }
            float y = 12f;
            int column = 0;
            bool any = false;
            for (int i = 0; i < _buildEntries.Count; i++)
            {
                BuildEntry e = _buildEntries[i];
                if (e.Header)
                {
                    if (column > 0) { y += 544f; column = 0; }
                    PaperUI.Txt(_buildContent, "分组", e.Text, 25, Color.Lerp(e.Color, PaperUI.Ink, .5f), false,
                        TextAnchor.MiddleLeft, 18f, y, 1100f, 40f);
                    y += 54f;
                    continue;
                }
                if (e.Level <= 0) continue;
                any = true;
                MakeOwnedCard(e, 16f + column * 384f, y);
                column++;
                if (column == 3) { column = 0; y += 544f; }
            }
            if (column > 0) y += 544f;
            if (!any)
            {
                RectTransform empty = PaperUI.Card(_buildContent, "暂无强化", 76f, 90f, 1000f, 300f,
                    PaperUI.Paper2, PaperUI.Track, false);
                PaperUI.Icon(empty, "卡片", PaperUI.UI("Card/frame_normal"), 500f, 76f, 100f);
                PaperUI.Txt(empty, "标题", "还没有选择任何强化", 34, PaperUI.Ink, false,
                    TextAnchor.MiddleCenter, 40f, 130f, 920f, 52f);
                PaperUI.Para(empty, "提示", "升级三选一、开宝箱获得的强化都会记录在这里", 24, 18, PaperUI.Ink2,
                    TextAnchor.MiddleCenter, 40f, 198f, 920f, 60f);
                y = 460f;
            }
            _buildContent.sizeDelta = new Vector2(0f, y + 16f);
            _buildDirty = false;
            Canvas.ForceUpdateCanvases();
            _buildScroll.verticalNormalizedPosition = 1f;
        }

        private void MakeOwnedCard(BuildEntry e, float x, float y)
        {
            const float width = 392f, height = 576f;
            RectTransform card = PaperUI.Node(e.Name, _buildContent);
            PaperUI.Local(card, x, y, width, height);
            card.localScale = Vector3.one * (352f / width);
            bool curse = e.Curse != ChestCurse.None;
            Sprite frame = PaperUI.UI(curse ? "Card/frame_curse" : "Card/frame_normal");
            PaperUI.Img(card, "投影", frame, PaperUI.Alpha(PaperUI.Ink, .25f), 5f, 7f, width, height);
            PaperUI.Img(card, "卡框", frame, Color.white, 0f, 0f, width, height);
            // 已获得卡牌显示真实当前等级，避免借用升级箭头造成误读；数值不按美术的六级上限截断。
            PaperUI.Txt(card, "当前等级", curse ? "× " + e.Level : "Lv " + e.Level + " / " + e.MaxLevel,
                40, curse ? PaperUI.Red : PaperUI.Ink, true, TextAnchor.MiddleCenter, 24f, 40f, width - 48f, 64f);
            PaperUI.Txt(card, "归属", curse ? "宝箱代价" : BuildIds.OwnerName(e.Build), 20,
                curse ? PaperUI.Red : PaperUI.Ink2, false, TextAnchor.MiddleCenter, 24f, 138f, width - 48f, 30f);
            PaperUI.Icon(card, "插图", PaperUpgradeUI.IllustrationFor(e.Build, e.Curse), width * .5f, 238f, 150f);
            if (!curse) PaperUI.Icon(card, "效果", PaperUpgradeUI.EffectFor(e.Build), width * .5f + 62f, 288f, 58f);
            PaperUI.Para(card, "名字", e.Name, 44, 26, curse ? PaperUI.Red : PaperUI.Ink,
                TextAnchor.MiddleCenter, 16f, 320f, width - 32f, 58f);
            PaperUI.Img(card, "说明底", PaperUI.Prim("card_fill"), PaperUI.Alpha(PaperUI.Paper, .9f),
                40f, 386f, width - 80f, 144f, Image.Type.Sliced);
            PaperUI.Para(card, "当前效果", e.Description, 22, 15, PaperUI.Ink,
                TextAnchor.MiddleCenter, 54f, 394f, width - 108f, 128f);
        }

        /// <summary>结算页只读的表现数据，由 GameManager 从当前系统状态汇总。</summary>
        public struct ResultSummary
        {
            public string Context;
            public string Loadout;
            public WeaponKind Weapon;
            public float Seconds;
            public int Level;
            public int Kills;
            public int Rolls;
        }

        // 保留文字入口，未提供结构化战绩的调用仍能完整显示正文。
        public void ShowResult(bool victory, string title, string body)
        {
            EnsureUI();
            SetResultHeader(victory, title);
            _resultBody.text = body;
            PaperUI.Local(_resultBody.rectTransform, 56f, 196f, 888f, 292f);
            _resultBody.alignment = TextAnchor.MiddleCenter;
            _resultStats.SetActive(false);
            _resultEquipment.SetActive(false);
            _resultNote.text = "";
            _result.SetActive(true);
            FitResultCard();
        }

        public void ShowResult(bool victory, string title, ResultSummary summary, bool canContinueEndless = false)
        {
            EnsureUI();
            SetResultHeader(victory, title, canContinueEndless);
            _resultBody.text = summary.Context;
            PaperUI.Local(_resultBody.rectTransform, 180f, 130f, 764f, 46f);
            _resultBody.alignment = TextAnchor.MiddleLeft;
            _resultStats.SetActive(true);
            _resultEquipment.SetActive(true);
            int seconds = Mathf.Max(0, Mathf.FloorToInt(summary.Seconds));
            _resultValues[0].text = (seconds / 60).ToString("00") + ":" + (seconds % 60).ToString("00");
            _resultValues[1].text = summary.Level.ToString();
            _resultValues[2].text = summary.Kills.ToString();
            _resultValues[3].text = summary.Rolls.ToString();
            _resultStatLabels[0].text = victory ? "通关用时" : "存活时间";
            _resultStatLabels[1].text = victory ? "最终等级" : "等级";
            _resultLoadout.text = summary.Loadout;
            Sprite weapon = summary.Weapon == WeaponKind.WaterGun
                ? PaperHud.IconSprite(HudPrefs.Icons, "gun") : PaperUI.UI("Weapons/" + summary.Weapon);
            _resultWeapon.sprite = weapon;
            _resultWeapon.enabled = weapon != null;
            _resultNote.text = victory ? credits : "";
            _result.SetActive(true);
            FitResultCard();
        }

        private void SetResultHeader(bool victory, string title, bool canContinueEndless = false)
        {
            _resultVictory = victory;
            _resultCanContinueEndless = victory && canContinueEndless && _onContinueEndless != null;
            _resultTitle.text = title;
            _resultPrimaryLabel.text = _resultCanContinueEndless ? "继续无尽模式" : victory ? "从第一关开始" : "再来一局";
            _resultStamp.text = victory ? "通关纪念" : "本局结算";
            _resultSeal.color = victory ? PaperUI.Gold : PaperUI.RedLight;
            _resultSealIcon.sprite = PaperHud.IconSprite(HudPrefs.Icons, victory ? "lv" : "hp");
            _resultSealIcon.enabled = _resultSealIcon.sprite != null;
            for (int i = 0; i < _resultStatIcons.Length; i++)
            {
                Image icon = _resultStatIcons[i];
                icon.sprite = PaperHud.IconSprite(HudPrefs.Icons, ResultStatIconNames[i]);
                icon.enabled = icon.sprite != null;
                icon.color = i == 3 ? PaperUI.Purple : Color.white;
                PaperUI.Local(_resultStatLabels[i].rectTransform, icon.enabled ? 58f : 12f, 15f, icon.enabled ? 140f : 186f, 32f);
                _resultStatLabels[i].alignment = icon.enabled ? TextAnchor.MiddleLeft : TextAnchor.MiddleCenter;
            }
            _resultHint.text = _resultCanContinueEndless ? "Enter / R 继续无尽 · 保留当前装备与强化 · T 回到标题"
                : victory ? "也可按 Enter 从第一关开始" : "也可按 Enter 再来一局";
        }

        private void LateUpdate()
        {
            if (_result != null && _result.activeSelf) FitResultCard();
            if (_pause != null && _pause.activeSelf) FitPaperDialog(_pauseCard, _pause);
            if (IsBuildListOpen) FitPaperDialog(_buildCard, _buildPanel);
            if (IsVolumeOpen) FitPaperDialog(_volumeCard, _volume);
            if (IsDisplayOpen) FitPaperDialog(_displayCard, _display);
            if (IsQuitOpen) FitPaperDialog(_quitCard, _quit);
        }

        private static void FitPaperDialog(RectTransform card, GameObject overlay)
        {
            if (card == null) return;
            Rect viewport = ((RectTransform)overlay.transform).rect;
            float scale = Mathf.Min(1f, Mathf.Min((viewport.width - 64f) / card.sizeDelta.x, (viewport.height - 64f) / card.sizeDelta.y));
            card.localScale = Vector3.one * Mathf.Max(.01f, scale);
        }

        private void FitResultCard()
        {
            if (_resultCard == null) return;
            Rect viewport = ((RectTransform)_result.transform).rect;
            float scale = Mathf.Min(1f, (viewport.width - 64f) / ResultWidth, (viewport.height - 64f) / ResultHeight);
            _resultCard.localScale = Vector3.one * Mathf.Max(.01f, scale);
        }

        public void HideResult()
        {
            if (_result != null) _result.SetActive(false);
            _resultCanContinueEndless = false;
        }

        /// <summary>结算界面「换武器重开」：打开武器选择页（不经过封面）。</summary>
        public void OpenSelectFromResult()
        {
            if (_onOpenSelect != null) _onOpenSelect();
        }

        public void OnResultPrimary()
        {
            if (_result == null || !_result.activeSelf) return;
            if (_resultCanContinueEndless) Call(_onContinueEndless);
            else if (_resultVictory) Call(_onRestartFromFirst);
            else Call(_onRestartLevel);
        }

        private static void Call(Action action)
        {
            if (action != null) action();
        }

        // ---------------- 搭 UI ----------------

        private void EnsureUI()
        {
            if (_canvas != null) return;

            var root = new GameObject("FlowUI", typeof(RectTransform));
            root.transform.SetParent(transform, false);
            _canvas = root.AddComponent<Canvas>();
            _canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            _canvas.sortingOrder = 50; // 在 HUD 之上、翻页过场之下
            var scaler = root.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;
            root.AddComponent<GraphicRaycaster>();

            BuildTitle(root.transform);
            BuildPause(root.transform);
            BuildResult(root.transform);
            BuildWeaponSelect(root.transform);
            BuildVolume(root.transform);
            BuildDisplay(root.transform);
            BuildHudSettings(root.transform);
            BuildQuit(root.transform);
        }

        private void BuildVolume(Transform parent)
        {
            _volumeCard = PaperDialog(parent, "Volume", 1000f, 760f, out _volume);
            RectTransform card = _volumeCard;
            SettingsHeader(card, "音量设置", "分别调整音乐与音效，设置会自动保存", true);
            Image statusLine;
            RectTransform status = PaperUI.Card(card, "声音状态", 790f, 40f, 154f, 34f,
                PaperUI.Paper2, PaperUI.Ink, false, out _volumeStatusPaper, out statusLine);
            _volumeStatus = PaperUI.Txt(status, "状态", "", 18, PaperUI.Ink, false,
                TextAnchor.MiddleCenter, 0f, 0f, 154f, 34f);
            for (int i = 0; i < TurnVolume.ChannelCount; i++)
            {
                int index = i;
                RectTransform row = PaperUI.Card(card, "Row" + i, 56f, 212f + i * 112f, 888f, 92f,
                    PaperUI.Paper2, PaperUI.Ink2, false, out _volumeRows[i], out _volumeRowLines[i]);
                PaperUI.Click(_volumeRows[i], () => HighlightVolumeRow(index));
                PaperUI.Txt(row, "Label", TurnVolume.DisplayName((TurnVolume.Channel)i), 29, PaperUI.Ink, false,
                    TextAnchor.MiddleLeft, 24f, 18f, 160f, 56f);
                Slider slider = MakeSlider("Slider" + i, row, 204f, 16f, 510f);
                slider.onValueChanged.AddListener(v => OnVolumeSlider(index, v));
                _volumeSliders[i] = slider;
                _volumeValues[i] = PaperUI.Txt(row, "Value", "", 36, PaperUI.Purple, true,
                    TextAnchor.MiddleRight, 740f, 16f, 124f, 60f);
            }
            PaperUI.Txt(card, "调节说明", "支持鼠标拖动 · 方向键每次调节 5%", 20, PaperUI.Ink2, false,
                TextAnchor.MiddleCenter, 56f, 548f, 888f, 28f);
            PauseButton(card, "Mute", "开启静音", null, 56f, 594f, 288f, 78f, PaperUI.Paper2, ToggleMute);
            _muteLabel = card.Find("Mute/Label").GetComponent<Text>();
            _mutePaper = card.Find("Mute/纸面").GetComponent<Image>();
            PauseButton(card, "Reset", "恢复默认", null, 356f, 594f, 288f, 78f, PaperUI.Paper2, ResetVolume);
            PauseButton(card, "Back", "返回", "Esc", 656f, 594f, 288f, 78f, PaperUI.Gold, HideVolume);
            PaperUI.HintRow(card, "Hint", 500f, 702f, 34f, 18,
                new[] { "[↑]", "[↓]", " 选择 · ", "[←]", "[→]", " 调节 · ", "[Esc]", " 返回" }, false);
            _volume.SetActive(false);
        }

        private void BuildDisplay(Transform parent)
        {
            _displayCard = PaperDialog(parent, "Display", 1000f, 760f, out _display);
            RectTransform card = _displayCard;
            SettingsHeader(card, "窗口设置", "选择适合你的显示方式，点击选项即可应用", false);
            for (int i = 0; i < TurnDisplay.ModeCount; i++)
            {
                int index = i;
                float y = 212f + i * 112f;
                var mode = (TurnDisplay.Mode)i;
                _displayCursors[i] = PaperUI.Img(card, "Cursor" + i, PaperUI.Prim("card_line"), Color.clear,
                    51f, y - 5f, 898f, 102f, Image.Type.Sliced);
                Image paper, line;
                RectTransform option = PaperUI.Card(card, "Option" + i, 56f, y, 888f, 92f,
                    PaperUI.Paper2, PaperUI.Ink2, false, out paper, out line);
                _displayOptions[i] = paper;
                PaperUI.Click(paper, () => ChooseDisplay(index));
                PaperUI.Circle(option, "模式编号", 42f, 46f, 46f, PaperUI.PurpleLight, PaperUI.Ink2);
                PaperUI.Txt(option, "编号", (i + 1).ToString("00"), 20, PaperUI.Ink, true,
                    TextAnchor.MiddleCenter, 19f, 23f, 46f, 46f);
                _displayNames[i] = PaperUI.Txt(option, "Name", TurnDisplay.DisplayName(mode), 30, PaperUI.Ink, false,
                    TextAnchor.MiddleLeft, 88f, 8f, 600f, 40f);
                _displayDescs[i] = PaperUI.Para(option, "Desc", TurnDisplay.Describe(mode), 21, 17, PaperUI.Ink2,
                    TextAnchor.MiddleLeft, 88f, 49f, 600f, 32f);
                RectTransform badge = PaperUI.Card(option, "状态", 718f, 29f, 146f, 34f,
                    PaperUI.Paper, PaperUI.Ink2, false, out _displayStatusPaper[i], out line);
                _displayStatus[i] = PaperUI.Txt(badge, "Label", "", 18, PaperUI.Ink, false,
                    TextAnchor.MiddleCenter, 0f, 0f, 146f, 34f);
            }
            _displaySummary = PaperUI.Txt(card, "当前模式", "", 23, PaperUI.Ink, false,
                TextAnchor.MiddleLeft, 58f, 588f, 570f, 36f);
            PaperUI.Para(card, "应用说明", Application.isEditor ? "编辑器内仅保存选择，打包运行后切换" : "设置自动保存，下次启动继续沿用", 18, 16,
                PaperUI.Ink2, TextAnchor.MiddleLeft, 58f, 631f, 570f, 32f);
            PauseButton(card, "Back", "返回", "Esc", 656f, 594f, 288f, 78f, PaperUI.Gold, HideDisplay);
            PaperUI.HintRow(card, "Hint", 500f, 702f, 34f, 18,
                new[] { "[↑]", "[↓]", " 选择 · ", "[Space]", " / ", "[Enter]", " 应用 · ", "[Esc]", " 返回" }, false);
            _display.SetActive(false);
        }

        private static void SettingsHeader(RectTransform card, string title, string subtitle, bool audio)
        {
            RectTransform badge = PaperUI.Circle(card, "设置圆章", 106f, 104f, 112f, PaperUI.PurpleLight, PaperUI.Ink);
            if (audio)
            {
                PaperUI.Img(badge, "音轨左", PaperUI.Prim("pill_fill"), PaperUI.Purple, 31f, 43f, 12f, 26f);
                PaperUI.Img(badge, "音轨中", PaperUI.Prim("pill_fill"), PaperUI.Purple, 50f, 29f, 12f, 54f);
                PaperUI.Img(badge, "音轨右", PaperUI.Prim("pill_fill"), PaperUI.Purple, 69f, 37f, 12f, 38f);
            }
            else
            {
                PaperUI.Card(badge, "显示窗口", 25f, 32f, 62f, 46f, PaperUI.Paper2, PaperUI.Ink, false);
                PaperUI.Img(badge, "标题栏", PaperUI.Prim("pill_fill"), PaperUI.Purple, 31f, 39f, 50f, 7f);
            }
            PaperUI.Txt(card, "分类", audio ? "声音偏好" : "显示模式", 18, PaperUI.Ink2, false,
                TextAnchor.MiddleLeft, 182f, 31f, 570f, 28f);
            PaperUI.Txt(card, "Title", title, 60, PaperUI.Ink, false,
                TextAnchor.MiddleLeft, 176f, 58f, 768f, 76f);
            PaperUI.Para(card, "Subtitle", subtitle, 24, 18, PaperUI.Ink2,
                TextAnchor.MiddleLeft, 180f, 136f, 764f, 40f);
            PaperUI.Img(card, "分隔线", PaperUI.Prim("pill_fill"), PaperUI.Track, 56f, 195f, 888f, 3f);
        }

        /// <summary>界面设置：上排 4 种 HUD 布局（带预览图），下排 3 种图标风格（带图标示例）。</summary>
        private void BuildHudSettings(Transform parent)
        {
            RectTransform card = BuildCard(parent, "HudSettings", out _hudPanel);
            card.sizeDelta = new Vector2(1500f, 840f);
            Text title = MakeText("Title", card, "界面设置", 56, FontStyle.Bold);
            PlaceCenter(title.rectTransform, 0f, 360f, 1400f, 80f);

            _hudRowLabels[0] = MakeText("LayoutLabel", card, "HUD 布局", 30, FontStyle.Bold);
            _hudRowLabels[0].alignment = TextAnchor.MiddleLeft;
            PlaceCenter(_hudRowLabels[0].rectTransform, -440f, 296f, 520f, 40f);
            float[] lx = { -540f, -180f, 180f, 540f };
            for (int i = 0; i < HudPrefs.LayoutCount; i++)
            {
                int index = i;
                var layout = (HudLayout)i;
                Image cursor = MakeImage("LayoutCursor" + i, card, new Color(0f, 0f, 0f, 0f), false);
                PlaceCenter(cursor.rectTransform, lx[i], 130f, 346f, 266f);
                _hudLayoutCursors[i] = cursor;
                Image tile = MakeImage("Layout" + i, card, ButtonColor, true);
                PlaceCenter(tile.rectTransform, lx[i], 130f, 330f, 250f);
                AddClick(tile, () => ChooseHudLayout(index));
                _hudLayoutTiles[i] = tile;
                Image preview = MakeImage("Preview", tile.rectTransform, Color.white, false);
                preview.sprite = Resources.Load<Sprite>("HUD/Preview/" + HudPrefs.PreviewName(layout));
                preview.preserveAspect = true;
                PlaceCenter(preview.rectTransform, 0f, 30f, 304f, 171f);
                Text name = MakeText("Name", tile.rectTransform, HudPrefs.DisplayName(layout), 24, FontStyle.Bold);
                PlaceCenter(name.rectTransform, 0f, -78f, 320f, 32f);
                _hudLayoutNames[i] = name;
                Text desc = MakeText("Desc", tile.rectTransform, HudPrefs.Describe(layout), 16, FontStyle.Normal);
                PlaceCenter(desc.rectTransform, 0f, -106f, 320f, 24f);
                _hudLayoutDescs[i] = desc;
            }

            _hudRowLabels[1] = MakeText("IconLabel", card, "图标风格", 30, FontStyle.Bold);
            _hudRowLabels[1].alignment = TextAnchor.MiddleLeft;
            PlaceCenter(_hudRowLabels[1].rectTransform, -440f, -44f, 520f, 40f);
            float[] ix = { -480f, 0f, 480f };
            string[] keys = { "roll", "hp", "kill", "gun" };
            for (int i = 0; i < HudPrefs.IconSetCount; i++)
            {
                int index = i;
                var set = (HudIconSet)i;
                Image cursor = MakeImage("IconCursor" + i, card, new Color(0f, 0f, 0f, 0f), false);
                PlaceCenter(cursor.rectTransform, ix[i], -160f, 456f, 166f);
                _hudIconCursors[i] = cursor;
                Image tile = MakeImage("Icons" + i, card, ButtonColor, true);
                PlaceCenter(tile.rectTransform, ix[i], -160f, 440f, 150f);
                AddClick(tile, () => ChooseHudIcons(index));
                _hudIconTiles[i] = tile;
                // 图标放在一块纸色底上，选中（深色底）时也看得清
                Image strip = MakeImage("Strip", tile.rectTransform, PaperColor, false);
                PlaceCenter(strip.rectTransform, 0f, 20f, 400f, 84f);
                for (int k = 0; k < keys.Length; k++)
                {
                    Image icon = MakeImage(keys[k], strip.rectTransform, Color.white, false);
                    icon.sprite = PaperHud.IconSprite(set, keys[k]);
                    icon.preserveAspect = true;
                    PlaceCenter(icon.rectTransform, -138f + 92f * k, 0f, 76f, 76f);
                }
                Text name = MakeText("Name", tile.rectTransform, HudPrefs.DisplayName(set), 26, FontStyle.Bold);
                PlaceCenter(name.rectTransform, 0f, -50f, 400f, 36f);
                _hudIconNames[i] = name;
            }

            MakeButton("Back", card, "返回（Esc）", new Vector2(0.5f, 0.1f), new Vector2(260f, 64f), HideHudSettings);
            Text hint = MakeText("Hint", card, "↑↓ 切换行 · ←→ 选择（立刻生效、自动保存） · 也可以直接点 · Esc / H 返回", 22, FontStyle.Normal);
            hint.color = new Color(InkColor.r, InkColor.g, InkColor.b, 0.6f);
            Stretch(hint.rectTransform, new Vector2(0f, 0.005f), new Vector2(1f, 0.05f), Vector2.zero);
            _hudPanel.SetActive(false);
        }

        /// <summary>以父物体中心为原点摆放（y 向上）。</summary>
        private static void PlaceCenter(RectTransform rt, float x, float y, float w, float h)
        {
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.sizeDelta = new Vector2(w, h);
            rt.anchoredPosition = new Vector2(x, y);
        }

        private static void AddClick(Image target, Action onClick)
        {
            var button = target.gameObject.AddComponent<Button>();
            ColorBlock colors = button.colors;
            colors.highlightedColor = new Color(1.25f, 1.2f, 1.15f, 1f);
            colors.pressedColor = new Color(0.8f, 0.8f, 0.8f, 1f);
            button.colors = colors;
            Navigation nav = button.navigation;
            nav.mode = Navigation.Mode.None; // 方向键由 GameManager 统一处理
            button.navigation = nav;
            button.onClick.AddListener(() => { if (onClick != null) onClick(); });
        }

        private void BuildQuit(Transform parent)
        {
            _quitCard = PaperDialog(parent, "Quit", 860f, 520f, out _quit);
            RectTransform card = _quitCard;
            RectTransform seal = PaperUI.Circle(card, "退出圆章", 102f, 104f, 104f, PaperUI.RedLight, PaperUI.Ink);
            // 同现有设置圆章共用基础美术，绘制电源符号。
            PaperUI.Img(seal, "电源圆环", PaperUI.Prim("circle_line"), PaperUI.Ink, 26f, 29f, 52f, 52f);
            PaperUI.Img(seal, "圆环开口", null, PaperUI.RedLight, 40f, 23f, 24f, 25f);
            PaperUI.Img(seal, "电源竖线", PaperUI.Prim("pill_fill"), PaperUI.Red, 47f, 20f, 10f, 34f);
            PaperUI.Txt(card, "标签", "合上这一页", 18, PaperUI.Ink2, false,
                TextAnchor.MiddleLeft, 174f, 32f, 630f, 28f);
            PaperUI.Txt(card, "Title", "退出游戏", 60, PaperUI.Ink, false,
                TextAnchor.MiddleLeft, 170f, 59f, 634f, 76f);
            PaperUI.Para(card, "Body", "确定要退出游戏吗？", 25, 20, PaperUI.Ink2,
                TextAnchor.MiddleLeft, 174f, 138f, 630f, 40f);
            PaperUI.Img(card, "分隔线", PaperUI.Prim("pill_fill"), PaperUI.Track, 52f, 194f, 756f, 3f);
            RectTransform note = PaperUI.Card(card, "设置提示", 52f, 220f, 756f, 90f,
                PaperUI.Paper2, PaperUI.Track, false);
            PaperUI.Txt(note, "提示标题", "偏好设置已保存", 26, PaperUI.Ink, false,
                TextAnchor.MiddleLeft, 24f, 10f, 708f, 32f);
            PaperUI.Para(note, "提示内容", "音量、窗口和界面设置，下次打开时仍会沿用。", 22, 18, PaperUI.Ink2,
                TextAnchor.MiddleLeft, 24f, 46f, 708f, 32f);
            PauseButton(card, "Cancel", "取消退出", "Esc", 52f, 350f, 366f, 78f, PaperUI.Gold, HideQuit);
            PauseButton(card, "Confirm", "退出游戏", "Enter", 438f, 350f, 370f, 78f, PaperUI.Paper2, ConfirmQuit);
            card.Find("Confirm/Label").GetComponent<Text>().color = PaperUI.Red;
            PaperUI.Txt(card, "快捷键提示", "Esc 取消 · Enter / Space 确认退出", 19, PaperUI.Ink2, false,
                TextAnchor.MiddleCenter, 52f, 455f, 756f, 30f);
            _quit.SetActive(false);
        }

        /// <summary>纯色的横向滑条（底槽 + 填充 + 把手），0–1。</summary>
        private static Slider MakeSlider(string name, Transform parent, float x, float y, float width)
        {
            // 点击区域高于轨道，鼠标点击和触屏拖动都容易命中。
            Image track = PaperUI.Img(parent, name, null, Color.clear, x, y, width, 60f);
            track.raycastTarget = true;
            PaperUI.Img(track.transform, "轨道", PaperUI.Prim("pill_fill"), PaperUI.Track, 14f, 22f, width - 28f, 16f, Image.Type.Sliced);
            RectTransform fillArea = PaperUI.Node("Fill Area", track.transform);
            PaperUI.Local(fillArea, 14f, 22f, width - 28f, 16f);
            Image fill = PaperUI.Img(fillArea, "Fill", PaperUI.Prim("pill_fill"), PaperUI.Purple, 0f, 0f, width - 28f, 16f, Image.Type.Sliced);
            Stretch(fill.rectTransform, Vector2.zero, Vector2.one, Vector2.zero);
            PaperUI.Img(track.transform, "轨道描边", PaperUI.Prim("pill_line"), PaperUI.Ink2, 14f, 22f, width - 28f, 16f, Image.Type.Sliced);
            RectTransform handleArea = PaperUI.Node("Handle Slide Area", track.transform);
            PaperUI.Local(handleArea, 14f, 0f, width - 28f, 60f);
            Image handle = PaperUI.Img(handleArea, "Handle", PaperUI.Prim("circle_fill"), PaperUI.Gold, 0f, 0f, 34f, 34f);
            handle.raycastTarget = true;
            // Slider 按轨道高度拉伸拖动柄，减去多余高度后保持 34×34 的圆形。
            handle.rectTransform.anchorMin = new Vector2(0f, 0f);
            handle.rectTransform.anchorMax = new Vector2(0f, 1f);
            handle.rectTransform.sizeDelta = new Vector2(34f, -26f);
            handle.rectTransform.pivot = new Vector2(.5f, .5f);
            handle.rectTransform.anchoredPosition = Vector2.zero;
            PaperUI.Img(handle.transform, "描边", PaperUI.Prim("circle_line"), PaperUI.Ink, 0f, 0f, 34f, 34f);
            var slider = track.gameObject.AddComponent<Slider>();
            slider.fillRect = fill.rectTransform;
            slider.handleRect = handle.rectTransform;
            slider.targetGraphic = handle;
            slider.direction = Slider.Direction.LeftToRight;
            slider.minValue = 0f;
            slider.maxValue = 1f;
            slider.wholeNumbers = false;
            Navigation nav = slider.navigation;
            nav.mode = Navigation.Mode.None; // 方向键由 GameManager 统一处理，避免 EventSystem 也去移动滑条
            slider.navigation = nav;
            return slider;
        }

        /// <summary>武器选择页（第二版 · 排版更大方）：绘本纸页上，左边一列名单，右边一张大详情卡，底部一行操作提示。内容由 ShowSelectPage 填。</summary>
        private void BuildWeaponSelect(Transform parent)
        {
            RectTransform root = PaperUI.Node("WeaponSelect", parent);
            PaperUI.Fill(root);
            _select = root.gameObject;
            PaperUI.Book(root);

            RectTransform header = PaperUI.Group(root, "页头", 140f, 110f, 900f, 130f, 0f, 1f);
            _selectStepText = PaperUI.Txt(header, "步骤", "", 22, PaperUI.Ink2, false, TextAnchor.MiddleLeft, 12f, 14f, 600f, 32f);
            _selectTitleText = PaperUI.Txt(header, "页标题", "", 62, PaperUI.Ink, false, TextAnchor.MiddleLeft, 8f, 42f, 900f, 80f);
            _selectTitleText.resizeTextForBestFit = true;
            _selectTitleText.resizeTextMinSize = 34;
            _selectTitleText.resizeTextMaxSize = 62;
            _selectTitleText.verticalOverflow = VerticalWrapMode.Truncate;

            RectTransform progress = PaperUI.Group(root, "解锁进度", 1400f, 150f, 420f, 52f, 1f, 1f);
            _selectProgress = PaperUI.Txt(progress, "已解锁", "", 24, PaperUI.Ink2, false, TextAnchor.MiddleRight, 0f, 0f, 270f, 52f);
            _selectDots = PaperUI.Node("步骤圆点", progress);
            PaperUI.Local(_selectDots, 0f, 0f, 420f, 52f);

            _selectList = PaperUI.Group(root, "名单", 140f, 255f, 460f, 660f, 0.5f, 0.5f);
            _selectDetail = PaperUI.Group(root, "详情", 656f, 246f, 1162f, 652f, 0.5f, 0.5f);
            _selectHint = PaperUI.Group(root, "操作提示", 0f, 934f, 1920f, 56f, 0.5f, 0f);
            _select.SetActive(false);
        }

        /// <summary>标题页（第一版）：绘本封面 + 纸页；左边书名、副标题、开始按钮和四个设置按钮，右边亚空间圈里跑着狐狸和两只怪。</summary>
        private void BuildTitle(Transform parent)
        {
            _title = PaperUI.Node("Title", parent);
            PaperUI.Fill(_title);
            _title.pivot = new Vector2(0f, 0.5f); // 封面绕左边的书脊翻开（横向缩到 0）
            PaperUI.Book(_title);

            // 书签
            RectTransform mark = PaperUI.Group(_title, "书签", 1606f, 38f, 98f, 178f, 1f, 1f);
            PaperUI.Img(mark, "书签", PaperUI.UI("Title/bookmark"), Color.white, 0f, 0f, 98f, 178f);
            string[] vol = { "第", "一", "册" };
            for (int i = 0; i < vol.Length; i++)
                PaperUI.Txt(mark, vol[i], vol[i], 20, PaperUI.Paper, false, TextAnchor.MiddleCenter, 0f, 53f + i * 28f, 98f, 28f);

            // 左边：书名区
            RectTransform left = PaperUI.Group(_title, "标题区", 150f, 190f, 840f, 790f, 0f, 0.5f);
            PaperUI.Txt(left, "眉题", kicker, 26, PaperUI.Ink2, false, TextAnchor.MiddleLeft, 26f, 14f, 700f, 40f);
            Text logo = PaperUI.Para(left, "游戏标题", gameTitle, 180, 120, PaperUI.Ink, TextAnchor.MiddleLeft, 18f, 41f, 820f, 240f);
            var shadow = logo.gameObject.AddComponent<Shadow>();
            shadow.effectColor = PaperUI.Kraft;
            shadow.effectDistance = new Vector2(10f, -10f);
            PaperUI.Img(left, "下划线", PaperUI.UI("Title/underline"), Color.white, 30f, 296f, 580f, 50f);
            PaperUI.Para(left, "副标题", subtitle, 34, 25, PaperUI.Ink, TextAnchor.MiddleLeft, 28f, 346f, 790f, 76f);

            // 开始游戏：紫色光晕 + 深色大按钮
            PaperUI.Img(left, "光晕", PaperUI.UI("Prims/glow"), PaperUI.Alpha(PaperUI.PurpleLight, 0.7f), -30f, 425f, 580f, 170f);
            Image startPaper, startLine;
            RectTransform start = PaperUI.Card(left, "开始游戏", 28f, 456f, 460f, 96f, PaperUI.Ink, PaperUI.Ink, true, out startPaper, out startLine);
            PaperUI.Img(start, "紫条", PaperUI.Prim("pill_fill"), PaperUI.PurpleLight, 26f, 20f, 5f, 56f);
            PaperUI.Txt(start, "字", "开始游戏", 42, PaperUI.Paper, false, TextAnchor.MiddleLeft, 56f, 0f, 300f, 96f);
            PaperUI.Keycap(start, "Space", 322f, 26f, 44f, false, 112f);
            PaperUI.Click(startPaper, StartFromTitle);

            // 设置一排
            string[] labels = showHudSettingsEntry ? new[] { "音量", "窗口", "界面", "退出" } : new[] { "音量", "窗口", "退出" };
            string[] keys = showHudSettingsEntry ? new[] { "V", "O", "H", "Esc" } : new[] { "V", "O", "Esc" };
            Action[] actions = showHudSettingsEntry ? new Action[] { ShowVolume, ShowDisplay, ShowHudSettings, ShowQuit }
                : new Action[] { ShowVolume, ShowDisplay, ShowQuit };
            float buttonStep = showHudSettingsEntry ? 196f : 262f;
            float buttonWidth = buttonStep - 18f;
            for (int i = 0; i < labels.Length; i++)
            {
                float x = 28f + i * buttonStep;
                Image paper, line;
                RectTransform b = PaperUI.Card(left, labels[i] + "设置", x, 588f, buttonWidth, 62f, PaperUI.Paper2, PaperUI.Ink, true, out paper, out line);
                PaperUI.Txt(b, "字", labels[i], 28, PaperUI.Ink, false, TextAnchor.MiddleLeft, 22f, 0f, 120f, 62f);
                bool wide = keys[i].Length > 1;
                PaperUI.Keycap(b, keys[i], buttonWidth - (wide ? 66f : 50f), 15f, 32f, true, wide ? 52f : 36f);
                PaperUI.Click(paper, actions[i]);
            }
            if (showDebugHints)
                PaperUI.Txt(left, "调试提示", debugHint, 17, PaperUI.Ink2, false, TextAnchor.MiddleLeft, 28f, 746f, 800f, 24f);

            // 右下角：音乐署名
            RectTransform credit = PaperUI.Group(_title, "音乐署名", 1100f, 966f, 720f, 30f, 1f, 0f);
            PaperUI.Txt(credit, "字", credits, 15, PaperUI.Ink2, true, TextAnchor.MiddleRight, 0f, 0f, 720f, 30f);

            // 右边：插画（舞台是一张图，角色用游戏里的帧动画）
            RectTransform art = PaperUI.Group(_title, "插画", 1060f, 200f, 720f, 700f, 1f, 0.5f);
            PaperUI.Img(art, "舞台", PaperUI.UI("Title/stage"), Color.white, 0f, 0f, 720f, 700f);
            _monsterFrames[0] = PaperUI.Frames("Monsters/Walker");
            _monsterFrames[1] = PaperUI.Frames("Monsters/Charger");
            _monsterHome[0] = new Vector2(70f, 440f);
            _monsterHome[1] = new Vector2(565f, 150f);
            for (int i = 0; i < 2; i++)
            {
                Sprite first = _monsterFrames[i] != null && _monsterFrames[i].Length > 0 ? _monsterFrames[i][0] : null;
                _titleMonsters[i] = PaperUI.Icon(art, i == 0 ? "行走怪" : "冲锋怪", first, _monsterHome[i].x, _monsterHome[i].y, i == 0 ? 160f : 180f);
            }
            _foxFrames = PaperUI.Frames("Player/Side");
            Image foxShadow = PaperUI.Img(art, "狐狸影子", PaperUI.Prim("circle_fill"), PaperUI.Alpha(PaperUI.Ink, 0.16f), 270f, 506f, 140f, 26f);
            foxShadow.preserveAspect = false;
            // 12/03 新主角帧是「整张 412×388 画布」（spriteMode 1），比旧帧（裁到 313×371）画布更宽，
            // 同样的 320 尺寸会让狐狸变小，这里放大到 380 并把脚底对齐到地面阴影上。
            _titleFox = PaperUI.Icon(art, "狐狸", _foxFrames != null && _foxFrames.Length > 0 ? _foxFrames[0] : null, 340f, 345f, 380f);
            _title.gameObject.SetActive(false);
        }

        /// <summary>标题页插画的帧动画（不受暂停 / 时间缩放影响）。</summary>
        private void Update()
        {
            if (_title == null || !_title.gameObject.activeInHierarchy) return;
            float t = Time.unscaledTime;
            if (_titleFox != null && _foxFrames != null && _foxFrames.Length > 0)
                _titleFox.sprite = _foxFrames[Mathf.FloorToInt(t * 12f) % _foxFrames.Length];
            for (int i = 0; i < _titleMonsters.Length; i++)
            {
                Image img = _titleMonsters[i];
                if (img == null) continue;
                Sprite[] frames = _monsterFrames[i];
                if (frames != null && frames.Length > 0) img.sprite = frames[Mathf.FloorToInt(t * 9f + i * 3f) % frames.Length];
                float bob = Mathf.Sin(t * (1.6f + i * 0.5f) + i) * (i == 1 ? 10f : 5f);
                RectTransform rt = img.rectTransform;
                rt.anchoredPosition = new Vector2(_monsterHome[i].x - rt.sizeDelta.x * 0.5f, -(_monsterHome[i].y + bob - rt.sizeDelta.y * 0.5f));
            }
        }

        private void BuildPause(Transform parent)
        {
            _pauseCard = PaperDialog(parent, "Pause", 1000f, 660f, out _pause);
            RectTransform card = _pauseCard;
            PaperUI.Circle(card, "暂停圆章", 106f, 104f, 112f, PaperUI.PurpleLight, PaperUI.Ink);
            PaperUI.Img(card, "暂停符号左", PaperUI.Prim("pill_fill"), PaperUI.Purple, 84f, 77f, 16f, 54f);
            PaperUI.Img(card, "暂停符号右", PaperUI.Prim("pill_fill"), PaperUI.Purple, 112f, 77f, 16f, 54f);
            PaperUI.Txt(card, "标签", "歇一会儿", 18, PaperUI.Ink2, false, TextAnchor.MiddleLeft, 182f, 31f, 740f, 28f);
            PaperUI.Txt(card, "Title", "暂停", 64, PaperUI.Ink, false, TextAnchor.MiddleLeft, 176f, 58f, 768f, 76f);
            PaperUI.Para(card, "说明", "查看本局强化，或调整设置后继续", 25, 18, PaperUI.Ink2,
                TextAnchor.MiddleLeft, 180f, 130f, 764f, 46f);
            PaperUI.Img(card, "分隔线", PaperUI.Prim("pill_fill"), PaperUI.Track, 56f, 195f, 888f, 3f);
            PauseButton(card, "Resume", "继续游戏", "Esc", 56f, 222f, 888f, 82f, PaperUI.Gold, () => Call(_onResume));
            PauseButton(card, "Builds", "查看强化", "B", 56f, 332f, 280f, 82f, PaperUI.PurpleLight, ShowBuildList);
            PauseButton(card, "Volume", "音量设置", "V", 360f, 332f, 280f, 82f, PaperUI.Paper2, ShowVolume);
            PauseButton(card, "Display", "窗口设置", "O", 664f, 332f, 280f, 82f, PaperUI.Paper2, ShowDisplay);
            if (showHudSettingsEntry)
            {
                PauseButton(card, "Hud", "界面设置", "H", 56f, 440f, 280f, 82f, PaperUI.Paper2, ShowHudSettings);
                PauseButton(card, "Restart", "重打本关", "R", 360f, 440f, 280f, 82f, PaperUI.Paper2, () => Call(_onRestartLevel));
                PauseButton(card, "Title", "回到标题", "T", 664f, 440f, 280f, 82f, PaperUI.Paper2, () => Call(_onTitle));
            }
            else
            {
                PauseButton(card, "Restart", "重打本关", "R", 56f, 440f, 432f, 82f, PaperUI.Paper2, () => Call(_onRestartLevel));
                PauseButton(card, "Title", "回到标题", "T", 512f, 440f, 432f, 82f, PaperUI.Paper2, () => Call(_onTitle));
            }
            PaperUI.HintRow(card, "快捷键提示", 500f, 568f, 44f, 20,
                new[] { "[Esc]", " / ", "[P]", " 继续游戏 · ", "[B]", " 查看强化" }, false);
            BuildBuildList(_pause.transform);
            _pause.SetActive(false);
        }

        private static RectTransform PaperDialog(Transform parent, string name, float width, float height, out GameObject root)
        {
            Image dim = MakeImage(name, parent, PaperUI.Alpha(PaperUI.Ink, .72f), true);
            Stretch(dim.rectTransform, Vector2.zero, Vector2.one, Vector2.zero);
            root = dim.gameObject;
            RectTransform card = PaperUI.Card(dim.transform, "纸片", 0f, 0f, width, height, PaperUI.Paper, PaperUI.Ink, true);
            card.anchorMin = card.anchorMax = card.pivot = new Vector2(.5f, .5f);
            card.anchoredPosition = Vector2.zero;
            card.Find("纸面").GetComponent<Image>().raycastTarget = true;
            return card;
        }

        private static void PauseButton(Transform parent, string name, string label, string key, float x, float y,
            float width, float height, Color fill, Action action)
        {
            Image paper, line;
            RectTransform card = PaperUI.Card(parent, name, x, y, width, height, fill, PaperUI.Ink, true, out paper, out line);
            PaperUI.Click(paper, action);
            bool hasKey = !string.IsNullOrEmpty(key);
            float keyWidth = hasKey ? (key.Length > 1 ? 56f : 34f) : 0f;
            PaperUI.Para(card, "Label", label, width > 500f ? 36 : 29, 22, PaperUI.Ink,
                TextAnchor.MiddleCenter, 14f, 8f, hasKey ? width - keyWidth - 50f : width - 28f, height - 16f);
            if (hasKey) PaperUI.Keycap(card, key, width - keyWidth - 16f, (height - 34f) * .5f, 34f, true, keyWidth);
        }

        private void BuildResult(Transform parent)
        {
            Image dim = MakeImage("Result", parent, PaperUI.Alpha(PaperUI.Ink, .72f), true);
            Stretch(dim.rectTransform, Vector2.zero, Vector2.one, Vector2.zero);
            _result = dim.gameObject;
            RectTransform card = PaperUI.Card(dim.transform, "结算纸片", 0f, 0f, ResultWidth, ResultHeight,
                PaperUI.Paper, PaperUI.Ink, true);
            card.anchorMin = card.anchorMax = card.pivot = new Vector2(.5f, .5f);
            card.anchoredPosition = Vector2.zero;
            _resultCard = card;
            // 纸面挡住点击，其余装饰不拦截三个按钮。
            card.Find("纸面").GetComponent<Image>().raycastTarget = true;

            RectTransform seal = PaperUI.Circle(card, "结算圆章", 106f, 104f, 112f, PaperUI.RedLight, PaperUI.Ink);
            _resultSeal = seal.Find("底").GetComponent<Image>();
            PaperUI.Img(seal, "虚线", PaperUI.Prim("circle_dash"), PaperUI.Ink2, 10f, 10f, 92f, 92f);
            _resultSealIcon = PaperUI.Icon(seal, "状态图标", null, 56f, 56f, 68f);
            _resultStamp = PaperUI.Txt(card, "结算标签", "本局结算", 18, PaperUI.Ink2, false,
                TextAnchor.MiddleLeft, 182f, 31f, 740f, 28f);
            _resultTitle = PaperUI.Para(card, "Title", "", 64, 36, PaperUI.Ink,
                TextAnchor.MiddleLeft, 176f, 58f, 768f, 76f);
            _resultBody = PaperUI.Para(card, "Body", "", 25, 18, PaperUI.Ink2,
                TextAnchor.MiddleLeft, 180f, 130f, 764f, 46f);
            PaperUI.Img(card, "分隔线", PaperUI.Prim("pill_fill"), PaperUI.Track, 56f, 195f, 888f, 3f);

            RectTransform stats = PaperUI.Node("本局战绩", card);
            PaperUI.Local(stats, 0f, 0f, ResultWidth, ResultHeight);
            _resultStats = stats.gameObject;
            string[] labels = { "存活时间", "等级", "击杀", "翻滚次数" };
            for (int i = 0; i < labels.Length; i++)
            {
                RectTransform tile = PaperUI.Card(stats, labels[i], 56f + i * 226f, 228f, 210f, 142f,
                    PaperUI.Paper2, PaperUI.Alpha(PaperUI.Ink2, .65f), false);
                _resultStatIcons[i] = PaperUI.Icon(tile, "图标", null, 34f, 31f, 30f);
                _resultStatLabels[i] = PaperUI.Txt(tile, "标签", labels[i], 20, PaperUI.Ink2, false,
                    TextAnchor.MiddleLeft, 58f, 15f, 140f, 32f);
                _resultValues[i] = PaperUI.Txt(tile, "数值", "0", 50, i == 0 ? PaperUI.Purple : PaperUI.Ink, true,
                    TextAnchor.MiddleCenter, 8f, 56f, 194f, 68f);
                _resultValues[i].resizeTextForBestFit = true;
                _resultValues[i].resizeTextMinSize = 26;
                _resultValues[i].resizeTextMaxSize = 50;
            }

            RectTransform equipment = PaperUI.Card(card, "本局装备", 56f, 392f, 888f, 66f,
                PaperUI.Paper2, PaperUI.Track, false);
            _resultEquipment = equipment.gameObject;
            _resultWeapon = PaperUI.Icon(equipment, "武器图标", null, 36f, 33f, 48f);
            PaperUI.Txt(equipment, "装备标签", "本局装备", 19, PaperUI.Ink2, false,
                TextAnchor.MiddleLeft, 74f, 15f, 112f, 36f);
            _resultLoadout = PaperUI.Para(equipment, "装备名称", "", 26, 18, PaperUI.Ink,
                TextAnchor.MiddleLeft, 204f, 12f, 660f, 42f);
            _resultNote = PaperUI.Para(card, "署名", "", 16, 12, PaperUI.Ink2,
                TextAnchor.MiddleCenter, 56f, 470f, 888f, 32f);
            _resultNote.font = PaperUI.Num;

            _resultPrimaryLabel = ResultButton(card, "Primary", "再来一局", "R", 56f, PaperUI.Gold, OnResultPrimary);
            ResultButton(card, "SwitchWeapon", "换武器重开", "W", 356f, PaperUI.Paper2, OpenSelectFromResult);
            ResultButton(card, "Title", "回到标题", "T", 656f, PaperUI.Paper2, () => Call(_onTitle));
            _resultHint = PaperUI.Txt(card, "快捷键提示", "", 16, PaperUI.Ink2, false,
                TextAnchor.MiddleCenter, 56f, 612f, 888f, 28f);
            _result.SetActive(false);
        }

        private static Text ResultButton(Transform parent, string name, string label, string key, float x, Color fill, Action action)
        {
            Image paper, line;
            RectTransform card = PaperUI.Card(parent, name, x, 520f, 288f, 78f, fill, PaperUI.Ink, true, out paper, out line);
            PaperUI.Click(paper, action);
            Text text = PaperUI.Para(card, "Label", label, 29, 22, PaperUI.Ink,
                TextAnchor.MiddleCenter, 10f, 8f, 218f, 62f);
            PaperUI.Keycap(card, key, 238f, 21f, 34f, true);
            return text;
        }

        /// <summary>暂停菜单的独立强化查看页：复用升级卡框和插图，只显示已获得的实际等级。</summary>
        private void BuildBuildList(Transform parent)
        {
            _buildCard = PaperDialog(parent, "Builds", 1280f, 880f, out _buildPanel);
            _buildHeader = PaperUI.Txt(_buildCard, "Header", "已选强化", 38, PaperUI.Ink, false,
                TextAnchor.MiddleLeft, 56f, 32f, 860f, 58f);
            PaperUI.Txt(_buildCard, "浏览提示", "卡片显示当前等级与效果 · 滚轮 / 拖动 / 上下方向键翻阅", 22, PaperUI.Ink2, false,
                TextAnchor.MiddleLeft, 56f, 96f, 1168f, 36f);
            PauseButton(_buildCard, "Back", "返回暂停", "Esc", 968f, 36f, 256f, 60f, PaperUI.Paper2, HideBuildList);
            Image viewport = PaperUI.Img(_buildCard, "Viewport", null, Color.clear, 56f, 152f, 1168f, 616f);
            viewport.raycastTarget = true;
            viewport.gameObject.AddComponent<RectMask2D>();
            RectTransform vp = viewport.rectTransform;
            _buildContent = PaperUI.Node("Content", vp);
            _buildContent.anchorMin = new Vector2(0f, 1f);
            _buildContent.anchorMax = Vector2.one;
            _buildContent.pivot = new Vector2(0f, 1f);
            _buildContent.sizeDelta = Vector2.zero;
            _buildContent.anchoredPosition = Vector2.zero;
            _buildScroll = viewport.gameObject.AddComponent<ScrollRect>();
            _buildScroll.viewport = vp;
            _buildScroll.content = _buildContent;
            _buildScroll.horizontal = false;
            _buildScroll.vertical = true;
            _buildScroll.movementType = ScrollRect.MovementType.Clamped;
            _buildScroll.scrollSensitivity = 70f;
            Image track = PaperUI.Img(_buildCard, "滚动条", PaperUI.Prim("pill_fill"), PaperUI.Track, 1238f, 152f, 12f, 616f);
            track.raycastTarget = true;
            Image handle = PaperUI.Img(track.transform, "滑块", PaperUI.Prim("pill_fill"), PaperUI.Purple, 0f, 0f, 12f, 100f);
            handle.raycastTarget = true;
            Stretch(handle.rectTransform, Vector2.zero, Vector2.one, Vector2.zero);
            Scrollbar scrollbar = track.gameObject.AddComponent<Scrollbar>();
            scrollbar.handleRect = handle.rectTransform;
            scrollbar.targetGraphic = handle;
            scrollbar.direction = Scrollbar.Direction.BottomToTop;
            _buildScroll.verticalScrollbar = scrollbar;
            _buildScroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHide;
            PaperUI.HintRow(_buildCard, "返回提示", 640f, 800f, 36f, 20,
                new[] { "[B]", " / ", "[Esc]", " 返回暂停菜单" }, false);
            _buildDirty = true;
            _buildPanel.SetActive(false);
        }

        /// <summary>半透明遮罩 + 居中的纸片卡片。</summary>
        private static RectTransform BuildCard(Transform parent, string name, out GameObject root)
        {
            Image dim = MakeImage(name, parent, new Color(0f, 0f, 0f, 0.55f), true);
            Stretch(dim.rectTransform, Vector2.zero, Vector2.one, Vector2.zero);
            root = dim.gameObject;

            Image card = MakeImage("Card", dim.rectTransform, PaperColor, true);
            RectTransform rt = card.rectTransform;
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.sizeDelta = new Vector2(900f, 560f);
            rt.anchoredPosition = Vector2.zero;
            return rt;
        }

        private static Image MakeImage(string name, Transform parent, Color color, bool raycast)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);
            var image = go.GetComponent<Image>();
            image.color = color;
            image.raycastTarget = raycast; // 遮罩挡住点击，避免点到后面
            return image;
        }

        private static Text MakeText(string name, Transform parent, string content, int size, FontStyle style)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Text));
            go.transform.SetParent(parent, false);
            var text = go.GetComponent<Text>();
            text.font = UIFont.Chinese;
            text.text = content;
            text.fontSize = size;
            text.fontStyle = style;
            text.alignment = TextAnchor.MiddleCenter;
            text.color = InkColor;
            text.horizontalOverflow = HorizontalWrapMode.Wrap;
            text.verticalOverflow = VerticalWrapMode.Overflow;
            text.raycastTarget = false;
            return text;
        }

        private static Button MakeButton(string name, Transform parent, string label, Vector2 anchor, Vector2 size, Action onClick)
        {
            Image bg = MakeImage(name, parent, ButtonColor, true);
            RectTransform rt = bg.rectTransform;
            rt.anchorMin = rt.anchorMax = anchor;
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.sizeDelta = size;
            rt.anchoredPosition = Vector2.zero;

            var button = bg.gameObject.AddComponent<Button>();
            ColorBlock colors = button.colors;
            colors.highlightedColor = new Color(1.25f, 1.2f, 1.15f, 1f);
            colors.pressedColor = new Color(0.8f, 0.8f, 0.8f, 1f);
            button.colors = colors;
            button.onClick.AddListener(() => { if (onClick != null) onClick(); });

            Text text = MakeText("Label", rt, label, 32, FontStyle.Bold);
            text.color = ButtonTextColor;
            Stretch(text.rectTransform, Vector2.zero, Vector2.one, Vector2.zero);
            return button;
        }

        private static void Stretch(RectTransform rt, Vector2 min, Vector2 max, Vector2 inset)
        {
            rt.anchorMin = min;
            rt.anchorMax = max;
            rt.offsetMin = inset;
            rt.offsetMax = -inset;
        }
    }
}
