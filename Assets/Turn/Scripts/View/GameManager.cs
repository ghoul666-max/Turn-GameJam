using System;
using UnityEngine;
using Turn.Core;
using Turn.Systems;

namespace Turn.View
{
    /// <summary>
    /// 单例世界管理器（节点 GameManager）。启动入口 + 一局的编排：
    ///   读 Inspector 参数（TurnConfigReader）→ 组装系统（TurnFactory）→ 绑定表现 → 固定步长推进模拟 → 失败 → 重开。
    /// 输入只在这里读取并转成系统接口调用（WASD → SetMoveInput，Space → TryRoll，1/2/3 → TryChooseUpgrade，F1 → 数值面板）；
    /// 规则全在模拟层的系统里，这里不做任何玩法判断。
    /// 时间：模拟按现实时间推进（unscaledDeltaTime × F5 调试倍速），亚空间的慢放由 SessionSystem 自己处理；
    /// Time.timeScale 只给表现层用（动画 / 粒子在亚空间里跟着慢放），每帧在 ApplyTimeScale 里统一设置。
    /// </summary>
    [DefaultExecutionOrder(-100)]
    public sealed class GameManager : MonoBehaviour
    {
        public static GameManager Instance { get; private set; }

        [Header("场景引用（生成器自动拖好）")]
        [SerializeField] private MapManager mapManager;
        [SerializeField] private WorldBounds worldBounds;
        [SerializeField] private PlayerController player;
        [SerializeField] private WeaponController weapon;
        [SerializeField] private TerrainDetector terrainDetector;
        [SerializeField] private SpawnManager spawnManager;
        [SerializeField] private UpgradeManager upgradeManager;
        [SerializeField] private HudUI hud;
        [SerializeField] private UpgradeUI upgradeUI;
        [SerializeField] private VfxController vfx;
        [SerializeField] private CameraFollow cameraFollow;

        [Header("弹幕表现")]
        [Tooltip("敌方弹幕（泡泡 / 代码弹 / 落石 / 激光等）的表现 Prefab；不填时借用当前位面的玩家子弹 Prefab 并染红")]
        [SerializeField] private Projectile enemyProjectilePrefab;

        [Header("实体容器")]
        [SerializeField] private Transform monsterContainer;
        [SerializeField] private Transform sharkContainer;
        [SerializeField] private Transform projectileContainer;
        [SerializeField] private Transform experienceContainer;

        [Header("模拟")]
        [Tooltip("随机种子；0 = 每局随机")]
        [SerializeField] private int randomSeed;
        [Tooltip("模拟固定步长（秒）")]
        [SerializeField] private float simStep = 1f / 60f;
        [Tooltip("帧率低时一帧最多补几步")]
        [SerializeField] private int maxStepsPerFrame = 5;

        [Header("出战选择")]
        [Tooltip("开局（标题页之后）弹出出战选择页（方案 → 主武器 → 第二主武器 / 副武器）；关掉 = 直接用水枪、不带副武器开局")]
        [SerializeField] private bool weaponSelect = true;
        // 上一次的选择（选择页默认高亮它们；R 重开沿用）
        private WeaponKind _mainWeapon = WeaponKind.WaterGun;
        private WeaponKind _secondWeapon = WeaponKind.Spear;
        private SubWeaponKind _subWeapon = SubWeaponKind.None;
        private SelectStep _selectStep;
        private bool _selectFromTitle;

        [Header("调试快捷键（发布前取消勾选）")]
        [Tooltip("F3 立刻通过本关 / F4 无敌开关 / F5 游戏速度 1× → 2× → 4× / F6 换主武器（换成下一把，跳过已下架和还没实现的；调试用）")]
        [SerializeField] private bool debugShortcuts = true;
        private bool _godMode;
        private float _debugSpeed = 1f;
        private GUIStyle _debugStyle;

        [Header("运行时只读")]
        [SerializeField] private RunPhase phase;
        [SerializeField] private PlaneId activeMap;
        [SerializeField] private int monsterCount;
        [SerializeField] private int sharkCount;

        private ITurnContext _ctx;
        private EntityViewSync _views;
        private float _accumulator;
        private bool _paused;
        private MobileControls _mobile;
        [Header("祭坛（开局由F1配置覆盖）")]
        [SerializeField] private AltarConfig altarSettings = new AltarConfig();
        public AltarConfig AltarSettings { get { return altarSettings; } }
        private AltarView _altarView;
        private StoryIntroView _storyIntro;
        private FirstRunGuide _firstRunGuide;
        private AltarRunState _nextLevelAltars;
        private WeaponKind? _nextLevelMain;
        private bool _mobileSuspended;
        private TurnTuningPanel _tuning;
        private BuildPickerPanel _buildPicker;
        private EnvironmentView _environmentView;
        private PageTurnView _pageTurn;
        private FlowUI _flow;
        /// <summary>绘本纸片 HUD（11/28）：A / B / C 三种布局，在「界面设置（H）」里切换；选「原版白模」时用 hud（HudUI）的文字 HUD。</summary>
        private PaperHud _paperHud;
        private PaperUpgradeUI _paperUpgrade;
        private TurnAudio _audio;
        private SubspaceView _subspaceView;
        private CombatFxView _combatFx;
        private ThreatView _threatView;

        // 关卡（一关 = 一组位面）：第一关 = Inspector 里开局位面所在的组；每关都是全新的一局（等级 / 词条 / 怪物全部清空）
        private PlanePairId _firstPair;
        private PlanePairId _levelPair;
        private bool _levelChosen;
        private bool _resultShown;
        // 全程统计（胜利结算用，只累计已通过的关）
        private float _totalTime;
        private int _totalKills;
        private int _totalRolls;

        /// <summary>调试面板（F1 数值 / F7 强化词条）打开中：暂停模拟、屏蔽玩法输入。</summary>
        private bool PanelOpen
        {
            get { return (_tuning != null && _tuning.IsOpen) || (_buildPicker != null && _buildPicker.IsOpen); }
        }

        /// <summary>当前一局的系统上下文（调试 / 扩展用；表现层只读）。</summary>
        public ITurnContext Context { get { return _ctx; } }
        /// <summary>供现实时间序列帧只读：暂停菜单 / 数值面板 / 应用挂起时冻结当前帧。</summary>
        public bool GameplayEffectsPaused { get { return _paused || PanelOpen || _mobileSuspended; } }

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Debug.LogWarning("[Turn] 场景里有多个 GameManager，已销毁多余的一个。");
                Destroy(gameObject);
                return;
            }
            Instance = this;
            if (GetComponent<MobileRuntimeSettings>() == null) gameObject.AddComponent<MobileRuntimeSettings>();

            // 游戏内数值面板（F1）：没有手动挂就自动挂一个
            _tuning = GetComponent<TurnTuningPanel>();
            if (_tuning == null) _tuning = gameObject.AddComponent<TurnTuningPanel>();
            _tuning.SetupInGame(StartNewRun, CaptureTuning);

            // 调试 · 强化词条面板（F7）：直接加 / 减任意词条层数
            _buildPicker = GetComponent<BuildPickerPanel>();
            if (_buildPicker == null) _buildPicker = gameObject.AddComponent<BuildPickerPanel>();
            _buildPicker.Setup(() => _ctx, () => _tuning != null && _tuning.IsOpen);

            // 位面机制表现（困意遮罩、老板来电）：没有手动挂就自动挂一个
            _environmentView = GetComponent<EnvironmentView>();
            if (_environmentView == null) _environmentView = gameObject.AddComponent<EnvironmentView>();

            // 亚空间灰白画面：没有手动挂就自动挂一个
            _subspaceView = GetComponent<SubspaceView>();
            if (_subspaceView == null) _subspaceView = gameObject.AddComponent<SubspaceView>();

            // 战斗特效（水渍 / 毒潭 / 宝箱 / 爆发）：没有手动挂就自动挂一个
            _combatFx = GetComponent<CombatFxView>();
            if (_combatFx == null) _combatFx = gameObject.AddComponent<CombatFxView>();
            // 敌弹视觉判定：受击圈、激光 / 冲锋预警带、命中反馈、判定显示；毒潭轮廓由素材提供。
            _threatView = GetComponent<ThreatView>();
            if (_threatView == null) _threatView = gameObject.AddComponent<ThreatView>();

            // 过关翻页过场：没有手动挂就自动挂一个
            _pageTurn = GetComponent<PageTurnView>();
            if (_pageTurn == null) _pageTurn = gameObject.AddComponent<PageTurnView>();

            // 标题页 / 暂停菜单 / 结算界面：没有手动挂就自动挂一个（手动挂上可以在 Inspector 里改标题文字）
            _flow = GetComponent<FlowUI>();
            if (_flow == null) _flow = gameObject.AddComponent<FlowUI>();
            _flow.Setup(OnTitleOpened, ResumeFromPause, RestartLevel, RestartFromFirstLevel, ReturnToTitle,
                weaponSelect ? OpenWeaponSelect : (Action)null, OnSelectCard, ContinueEndless);
            if (hud != null) hud.UseBuiltInPanels = false;
            MobilePlatform.EnsureEventSystem();
            _mobile = GetComponent<MobileControls>();
            if (_mobile == null) _mobile = gameObject.AddComponent<MobileControls>();
            _mobile.Setup(CanUseMobileGameplay, PauseFromMobile);
            TurnInput.SetMobileControls(_mobile);
            _altarView = GetComponent<AltarView>();
            if (_altarView == null) _altarView = gameObject.AddComponent<AltarView>();
            _storyIntro = GetComponent<StoryIntroView>();
            if (_storyIntro == null) _storyIntro = gameObject.AddComponent<StoryIntroView>();
            _firstRunGuide = GetComponent<FirstRunGuide>();
            if (_firstRunGuide == null) _firstRunGuide = gameObject.AddComponent<FirstRunGuide>();
            _flow.SetStartGate(_storyIntro.TryOpen);

            // 绘本纸片 HUD：没有手动挂就自动挂一个（运行时自己搭 UI）
            _paperHud = GetComponent<PaperHud>();
            if (_paperHud == null) _paperHud = gameObject.AddComponent<PaperHud>();

            // 绘本纸片风格的升级 / 宝箱三选一（11/28）：没有手动挂就自动挂一个，旧的 UpgradeUI 面板只保留逻辑、不再显示
            _paperUpgrade = GetComponent<PaperUpgradeUI>();
            if (_paperUpgrade == null) _paperUpgrade = gameObject.AddComponent<PaperUpgradeUI>();

            // 音效：没有手动挂就自动挂一个（自动挂的没有音频，要配音效请在编辑器里给 GameManager 加上 TurnAudio 组件）
            _audio = GetComponent<TurnAudio>();
            if (_audio == null) _audio = gameObject.AddComponent<TurnAudio>();
            if (_flow != null) _flow.SetVolumePreview(_audio.PlayPreview);
        }

        /// <summary>从场景组件 / Prefab 的 Inspector 读出当前数值（数值面板“从 Inspector 读取”用）。</summary>
        private TurnTuningData CaptureTuning()
        {
            return TurnTuningData.Capture(player, weapon, spawnManager, mapManager, upgradeManager, cameraFollow);
        }

        private void OnDestroy()
        {
            if (Instance == this) { Instance = null; TurnInput.SetMobileControls(null); }
            if (_views != null) _views.Dispose();
            Time.timeScale = 1f;
        }

        // ---------------- 调试快捷键 ----------------

        private void HandleDebugKeys()
        {
            if (TurnInput.DebugGodModePressed) _godMode = !_godMode;
            if (TurnInput.DebugSpeedPressed)
            {
                _debugSpeed = _debugSpeed >= 4f ? 1f : _debugSpeed * 2f;
            }
            if (TurnInput.DebugNextWeaponPressed) EquipNextWeapon();
            bool blocked = (_flow != null && _flow.IsTitleOpen) || (_pageTurn != null && _pageTurn.IsPlaying);
            if (TurnInput.DebugSkipLevelPressed && !blocked) _ctx.Session.DebugClearLevel();
        }

        /// <summary>
        /// 调试无敌：每个模拟步前把无敌剩余时间垫到 0.25 秒，所有伤害都在 CombatSystem 的无敌判定里被挡下。
        /// （InvincibleLeft 平时只由 RollSystem 写；这里是唯一的调试例外。）
        /// </summary>
        private void ApplyGodMode()
        {
            PlayerState p = _ctx.Player.State;
            if (p.InvincibleLeft < 0.25f) p.InvincibleLeft = 0.25f;
        }

        /// <summary>
        /// F6 调试换武器：方案 A 立刻互换两把主武器（等于不翻滚手动切换）；方案 B 按顺序换成下一把已实现的主武器。亚空间里 Equip 会拒绝。
        /// </summary>
        private void EquipNextWeapon()
        {
            ILoadoutSystem loadout = _ctx.Loadout;
            if (loadout.Scheme == LoadoutScheme.DualMain)
            {
                loadout.Equip(loadout.Standby);
                return;
            }
            int start = (int)loadout.Equipped;
            for (int i = 1; i < WeaponKinds.Count; i++)
            {
                var next = (WeaponKind)((start + i) % WeaponKinds.Count);
                if (_ctx.Weapons.Supports(next) && !WeaponKinds.IsRetired(next))
                {
                    loadout.Equip(next);
                    return;
                }
            }
        }

        /// <summary>表现层的时间倍率 = F5 调试倍速 × 亚空间慢放倍率（只影响动画 / 粒子 / 用 deltaTime 的表现，不影响模拟）。</summary>
        private void ApplyTimeScale()
        {
            float scale = _debugSpeed;
            bool frozen = _paused || PanelOpen;
            if (_ctx != null && !frozen && _ctx.Player.State.InSubspace)
            {
                float s = _ctx.Config.Roll.SubspaceTimeScale;
                scale *= Mathf.Clamp(s, 0.05f, 1f);
            }
            if (!Mathf.Approximately(Time.timeScale, scale)) Time.timeScale = scale;
            // 12/01：玩家表现（动画 / 转身 / 相机跟随）用的时钟 —— 亚空间里照常走，不跟着慢放
            PlayerClock.Realtime = _ctx != null && _ctx.Config.Roll.PlayerRealtimeInSubspace;
            PlayerClock.Speed = _debugSpeed;
            PlayerClock.Advance();
        }

        private void OnGUI()
        {
            if (!debugShortcuts || (!_godMode && _debugSpeed == 1f)) return;
            if (_debugStyle == null)
            {
                _debugStyle = new GUIStyle(GUI.skin.label) { fontSize = 16, fontStyle = FontStyle.Bold };
                _debugStyle.normal.textColor = new Color(1f, 0.85f, 0.2f, 1f);
            }
            string text = "调试：" + (_godMode ? "无敌（F4）" : "") + (_godMode && _debugSpeed != 1f ? " · " : "") + (_debugSpeed != 1f ? "速度 ×" + _debugSpeed.ToString("0") + "（F5）" : "");
            GUI.Label(new Rect(12f, 8f, 600f, 28f), text, _debugStyle);
        }

        private void Start()
        {
            PlaneId start = mapManager != null ? mapManager.Environment.startMap : PlaneId.Volcano;
            _firstPair = PlaneIds.PairOf(start);
            _levelPair = _firstPair;
            _levelChosen = true;
            ResetTotals();
            if (_audio != null) _audio.PlayTitleMusic(); // 先进标题模式，开局事件就不会先响一下位面曲
            StartNewRun();
            if (_flow != null) _flow.ShowTitle();
        }

        // ---------------- 流程（标题 / 暂停 / 结算的按钮与快捷键都走这里） ----------------

        private void OnTitleOpened()
        {
            if (_audio != null)
            {
                _audio.PlayPageTurn();
                _audio.PlayPlaneMusic(); // 标题曲 → 当前位面曲
            }
        }

        // ---------------- 出战选择（正式入口，11/25 双武器策划案） ----------------

        // 11/27：删除双主武器方案，出战固定为「1 把主武器 + 1 把副武器（可不带）」，选择页只剩两步。
        private enum SelectStep { Main, Sub }

        // 选择页上的卡片顺序（已下架的掌 / 订书机不在里面）。12/01：取消解锁机制，全部可选；只有代码里还没实现的显示成灰色
        private static readonly WeaponKind[] MainChoices = WeaponKinds.SelectOrder;
        private static SubWeaponKind[] _subChoices;
        private static SubWeaponKind[] SubChoices
        {
            get
            {
                if (_subChoices == null)
                {
                    _subChoices = new SubWeaponKind[SubWeaponKinds.SelectOrder.Length + 1];
                    _subChoices[0] = SubWeaponKind.None;
                    Array.Copy(SubWeaponKinds.SelectOrder, 0, _subChoices, 1, SubWeaponKinds.SelectOrder.Length);
                }
                return _subChoices;
            }
        }

        private bool MainSelectable(WeaponKind w)
        {
            return !WeaponKinds.IsRetired(w) && _ctx != null && _ctx.Weapons.Supports(w);
        }

        private bool SubSelectable(SubWeaponKind k)
        {
            return k == SubWeaponKind.None || (!SubWeaponKinds.IsRetired(k) && _ctx != null && _ctx.SubWeapons.Supports(k));
        }

        /// <summary>选中的装备已下架 / 不在选择页里时退回第一把（主武器）/ 不带（副武器）。</summary>
        private void ClampLoadout()
        {
            if (WeaponKinds.IsRetired(_mainWeapon) || Array.IndexOf(WeaponKinds.SelectOrder, _mainWeapon) < 0) _mainWeapon = WeaponKinds.SelectOrder[0];
            if (_subWeapon != SubWeaponKind.None && (SubWeaponKinds.IsRetired(_subWeapon) || Array.IndexOf(SubWeaponKinds.SelectOrder, _subWeapon) < 0)) _subWeapon = SubWeaponKind.None;
        }

        /// <summary>打开出战选择页的第一页（主武器）。卡片上的数值直接读这一局的配置（Inspector / F1 面板改了这里跟着变）。</summary>
        private void OpenWeaponSelect()
        {
            if (_flow == null || _ctx == null) return;
            _selectFromTitle = _flow.IsTitleOpen;
            ClampLoadout();
            _selectStep = SelectStep.Main;
            ShowSelectStep();
        }

        private void ShowSelectStep()
        {
            string prefix = _selectFromTitle ? "" : "换装备重开 · ";
            const int steps = 2;
            if (_selectStep == SelectStep.Main)
            {
                var cards = new FlowUI.SelectCard[MainChoices.Length];
                int highlight = 0;
                for (int i = 0; i < MainChoices.Length; i++)
                {
                    WeaponKind w = MainChoices[i];
                    bool ok = MainSelectable(w);
                    if (w == _mainWeapon) highlight = i;
                    FlowUI.SelectCard card = WeaponDetail(w);
                    card.Enabled = ok;
                    card.LockText = ok ? null : "未实现";
                    card.Badge = ok && w == _mainWeapon ? "当前装备" : null;
                    cards[i] = card;
                }
                _flow.ShowSelectPage(prefix + "第 1 / 2 步", "选择你要带绘本的主武器吧",
                    "共 " + MainChoices.Length + " 把", 0, steps, "选这把", cards, highlight);
            }
            else
            {
                SubWeaponKind[] subs = SubChoices;
                var cards = new FlowUI.SelectCard[subs.Length];
                int highlight = 0;
                for (int i = 0; i < subs.Length; i++)
                {
                    SubWeaponKind k = subs[i];
                    bool ok = SubSelectable(k);
                    if (k == _subWeapon) highlight = i;
                    FlowUI.SelectCard card = SubWeaponDetail(k);
                    card.Enabled = ok;
                    card.LockText = ok ? null : "未实现";
                    card.Badge = ok && k == _subWeapon ? "当前装备" : null;
                    cards[i] = card;
                }
                _flow.ShowSelectPage(prefix + "第 2 / 2 步", "选择副武器，获得强大助力",
                    "共 " + SubWeaponKinds.SelectOrder.Length + " 个", 1, 2, "选这个", cards, highlight);
            }
        }

        private static FlowUI.SelectStat Stat(string value, string label) { return new FlowUI.SelectStat(value, label); }
        private static FlowUI.SelectLine Line(string tag, string text, bool burst) { return new FlowUI.SelectLine(burst ? "爆" : tag == "铺垫" || tag == "常态" ? "伏笔" : tag, text, burst); }
        private static string Sec(float v) { return Num(v) + "s"; }
        private static string Pct(float v) { return Mathf.RoundToInt(v * 100f) + "%"; }

        /// <summary>选择页详情卡（主武器）：4 格数值 + 铺垫 / 爆发两行。数值读这一局的配置（Inspector / F1 面板改了这里跟着变）。</summary>
        private FlowUI.SelectCard WeaponDetail(WeaponKind w)
        {
            ArsenalConfig a = _ctx.Config.Arsenal;
            var card = new FlowUI.SelectCard
            {
                Title = WeaponKinds.DisplayName(w),
                Flavor = LoreCopy.MainFlavor(w),
                Color = ViewMath.WeaponColor(w),
                Icon = PaperUI.UI("Weapons/" + w),
            };
            FlowUI.SelectStat roll = Stat(Sec(_ctx.Roll.CooldownFor(w)), "翻滚冷却");
            switch (w)
            {
                case WeaponKind.WaterGun:
                    card.Stats = new[] { Stat(a.WaterGun.Ammo.ToString(), "弹药"), Stat(Sec(a.WaterGun.FireInterval), "攻击间隔"), Stat(Num(a.WaterGun.Damage), "伤害"), roll };
                    card.Lines = new[]
                    {
                        Line("伏笔", "自动射水弹，命中或落地留持久水渍", false),
                        Line("爆发", "全图水渍同时喷发喷泉，重叠处伤害叠加", true),
                    };
                    break;
                case WeaponKind.Spear:
                    card.Stats = new[] { Stat(a.Spear.Ammo.ToString(), "弹药"), Stat(Sec(a.Spear.FireInterval), "攻击间隔"), Stat(Num(a.Spear.Damage), "伤害"), roll };
                    card.Lines = new[]
                    {
                        Line("伏笔", "投矛插在敌人身上叠层，击杀则连同原矛留在原地", false),
                        Line("爆", "翻滚将全场长矛高速抽回，穿刺沿途；回收途中击杀敌人会再补出新的长矛", true),
                    };
                    break;
                case WeaponKind.Blade:
                    card.Stats = new[] { Stat(a.Blade.Ammo.ToString(), "弹药"), Stat(Sec(a.Blade.FireInterval), "攻击间隔"), Stat(Num(a.Blade.Damage), "伤害"), roll };
                    card.Lines = new[]
                    {
                        Line("铺垫", "朝最近的敌人发射月牙剑气弹，穿透沿途所有敌人，每个都叠上剑气印记", false),
                        Line("爆发", "横贯全图的一刀斩，印记越多伤害越高", true),
                    };
                    break;
                case WeaponKind.Palm:
                    card.Stats = new[] { Stat(a.Palm.Ammo.ToString(), "弹药"), Stat(Sec(a.Palm.FireInterval), "攻击间隔"), Stat(Num(a.Palm.Damage), "伤害"), roll };
                    card.Lines = new[]
                    {
                        Line("铺垫", "朝面向方向的扇形掌击，击退敌人（冲锋中的免疫），命中叠上掌印", false),
                        Line("爆发", "以自身为中心的天降掌，掌印越多伤害越高", true),
                    };
                    break;
                case WeaponKind.Poker:
                    card.Stats = new[] { Stat(a.Poker.HandSize.ToString(), "手牌上限"), Stat(Sec(a.Poker.DrawInterval), "抽牌间隔"), roll };
                    card.Lines = new[]
                    {
                        Line("伏笔", "常态不攻击，头顶的牌会定时自动翻面轮换", false),
                        Line("爆", "翻滚拍出当前牌：♥追踪爆弹 / ♠聚怪连炸 / ♦护盾 / ♣引力裂隙；小王 / 大王提供额外增幅（本局有效，切换主武器清零）", true),
                    };
                    break;
                case WeaponKind.Shuriken:
                    card.Stats = new[] { Stat(a.Shuriken.Count.ToString(), "环绕"), Stat(Sec(a.Shuriken.ThrowInterval), "抛出间隔"), Stat(Num(a.Shuriken.PathDamage), "路径伤害"), roll };
                    card.Lines = new[]
                    {
                        Line("铺垫", "数枚环绕守护，定时抛出一枚追踪随机敌人，每锁定一个目标记一次追踪计数", false),
                        Line("爆发", "收回全部手里剑，每枚按追踪计数再追踪同等数量的敌人，然后回到环绕", true),
                    };
                    break;
                case WeaponKind.Stapler:
                    card.Stats = new[] { Stat(a.Stapler.Ammo.ToString(), "弹药"), Stat(Sec(a.Stapler.FireInterval), "攻击间隔"), Stat(Num(a.Stapler.Damage), "伤害"), roll };
                    card.Lines = new[]
                    {
                        Line("铺垫", "订书钉击退敌人；撞到别的怪就把沿途的钉合成一组（叠钉痕 + 减速）", false),
                        Line("爆发", "每只带钉痕的怪向四周散射次级钉，钉痕越多越痛", true),
                    };
                    break;
                case WeaponKind.Sword:
                    card.Stats = new[] { Stat(a.Sword.Ammo.ToString(), "突进次数"), Stat(Sec(a.Sword.FireInterval), "攻击间隔"), Stat(Num(a.Sword.Damage), "伤害"), roll };
                    card.Lines = new[]
                    {
                        Line("铺垫", "朝面向方向突进刺击（突进中无敌），路径留下剑痕", false),
                        Line("爆", "翻滚唤出影子，沿着全部剑痕快速复刻刺击；影刺击杀敌人会永久提高突进上限", true),
                    };
                    break;
                case WeaponKind.Lightning:
                    card.Stats = new[] { Stat(a.Lightning.Ammo.ToString(), "弹药"), Stat(Sec(a.Lightning.FireInterval), "攻击间隔"), Stat(Num(a.Lightning.Damage), "伤害"), roll };
                    card.Lines = new[]
                    {
                        Line("铺垫", "闪电在怪物之间连锁跳跃，命中的怪物叠上雷痕", false),
                        Line("爆发", "引爆全场雷痕；【传染】被炸死的怪会向最近的敌人再射出一道和你一样的闪电，叠上雷痕接着引爆，一路连环", true),
                    };
                    break;
                default:
                    card.Stats = new[] { Stat(a.Crossbow.Ammo.ToString(), "弹药"), Stat(Num(a.Crossbow.Damage), "伤害"), Stat("∞", "穿透"), roll };
                    card.Lines = new[]
                    {
                        Line("常态", "重型弩箭无限穿透并击退，穿得越多伤害越低；本局击杀越多，弩箭越大", false),
                        Line("翻滚", "把身后的怪物拉到翻滚反方向的一条线上，之后的弩箭优先顺着这条线射穿；亚空间持续时间很短，冷却也短", true),
                    };
                    break;
            }
            return card;
        }

        /// <summary>选择页详情卡（副武器）。</summary>
        private FlowUI.SelectCard SubWeaponDetail(SubWeaponKind k)
        {
            ArsenalConfig a = _ctx.Config.Arsenal;
            var card = new FlowUI.SelectCard
            {
                Title = k == SubWeaponKind.None ? "不带副武器" : SubWeaponKinds.DisplayName(k),
                Flavor = LoreCopy.SubFlavor(k),
                Color = ViewMath.SubWeaponColor(k),
                Icon = PaperUI.UI("Subs/" + k),
            };
            switch (k)
            {
                case SubWeaponKind.None:
                    card.Lines = new[] { Line("翻滚", "只带一把主武器，翻滚只触发主武器的爆发", true) };
                    break;
                case SubWeaponKind.Drones:
                    card.Stats = new[] { Stat(Num(a.Drones.Damage), "每发伤害"), Stat(Sec(a.Drones.FireInterval), "攻击间隔"), Stat(Pct(a.Drones.SplitChance), "分裂概率") };
                    card.Lines = new[]
                    {
                        Line("常态", "环绕你飞行、自动攻击的小炮台", false),
                        Line("翻滚", "盲盒：有概率分裂（增加台数），否则合体（减少台数，但不会低于下限）", true),
                    };
                    break;
                case SubWeaponKind.GravityWell:
                case SubWeaponKind.Magnet:
                    card.Stats = new[] { Stat(Num(a.Gravity.DamagePerSecond), "每秒伤害"), Stat(Num(a.Magnet.BlastDamage), "爆炸伤害") };
                    card.Lines = new[]
                    {
                        Line("常态", "持久黑洞：持续牵引、造成伤害，并吸取附近经验球", false),
                        Line("翻滚", "起点留下黑洞；新旧黑洞相向移动，在中点爆炸并留下一个黑洞（合并不叠加基础伤害或体积）", true),
                    };
                    break;
                case SubWeaponKind.Hourglass:
                    card.Stats = new[] { Stat(Pct(a.Hourglass.FloorSpeed), "敌人最低移速") };
                    card.Lines = new[]
                    {
                        Line("常态", "全场敌人的移速会持续下降，直到下限", false),
                        Line("翻滚", "重置敌速；本次爆发仍享受重置前的减速增伤，回到常态后重新减速", true),
                    };
                    break;
                case SubWeaponKind.Wasd:
                    card.Stats = new[] { Stat(Num(a.Wasd.Damage), "伤害"), Stat(Num(a.Wasd.BurstDamage), "四向齐发") };
                    card.Lines = new[]
                    {
                        Line("常态", "按住移动键时，对应方向生成按键判定区", false),
                        Line("翻滚", "W / A / S / D 四向齐发", true),
                    };
                    break;
                case SubWeaponKind.Cursor:
                    card.Stats = new[] { Stat(Num(a.Cursor.Damage), "降维打击") };
                    card.Lines = new[]
                    {
                        Line("常态", "开局以出生站位定下选区一角，走位拉出矩形", false),
                        Line("翻滚", "每次翻滚将框内及边缘敌人压扁贴地，造成伤害并短暂定身，再以翻滚前站位开始下一轮绘制", true),
                    };
                    break;
                default:
                    card.Stats = new[] { Stat(Num(a.Anchor.SlashDamage), "斩击伤害") };
                    card.Lines = new[]
                    {
                        Line("常态", "每次翻滚记录一个锚点", false),
                        Line("翻滚", "回溯到上一个锚点，连线斩击路径上所有敌人；连续翻滚会在两点之间来回折返", true),
                    };
                    break;
            }
            return card;
        }

        /// <summary>选择页点了第 index 张卡：翻到下一页，或者选完开局。</summary>
        private void OnSelectCard(int index)
        {
            if (_selectStep == SelectStep.Main)
            {
                if (index < 0 || index >= MainChoices.Length || !MainSelectable(MainChoices[index])) return;
                _mainWeapon = MainChoices[index];
                _selectStep = SelectStep.Sub;
                ShowSelectStep();
                return;
            }
            else
            {
                SubWeaponKind[] subs = SubChoices;
                if (index < 0 || index >= subs.Length || !SubSelectable(subs[index])) return;
                _subWeapon = subs[index];
            }
            // 选完：从头开一局新的（标题页来的会接着翻开封面；结算界面来的直接开始）
            RestartFromFirstLevel();
            _flow.FinishSelect();
        }

        /// <summary>Esc：返回上一页；第一页再按就关掉选择页（回到标题 / 结算界面）。</summary>
        private void OnSelectBack()
        {
            if (_selectStep == SelectStep.Sub)
            {
                _selectStep = SelectStep.Main;
                ShowSelectStep();
                return;
            }
            _flow.HideWeaponSelect();
            _resultShown = false; // 从结算界面来的：重新显示结算
        }

        private static string Num(float v)
        {
            return Mathf.Approximately(v, Mathf.Round(v)) ? Mathf.RoundToInt(v).ToString() : v.ToString("0.##");
        }

        /// <summary>出战装备的显示名（结算 / HUD 用）。</summary>
        private string LoadoutName()
        {
            ILoadoutSystem l = _ctx.Loadout;
            if (l.Scheme == LoadoutScheme.DualMain) return WeaponKinds.DisplayName(l.Equipped) + " / " + WeaponKinds.DisplayName(l.Standby);
            return l.Sub != SubWeaponKind.None ? WeaponKinds.DisplayName(l.Equipped) + " + " + SubWeaponKinds.DisplayName(l.Sub) : WeaponKinds.DisplayName(l.Equipped);
        }

        /// <summary>暂停界面左侧的「已选强化」：按 当前主武器 → 另一把主武器 / 副武器 → 其他（F7 调试加的）分组，最后是宝箱代价。</summary>
        private void RefreshPauseBuilds()
        {
            if (_flow == null || _ctx == null) return;
            IProgressionSystem prog = _ctx.Progression;
            BuildDef[] defs = _ctx.Config.Builds.Builds;
            ILoadoutSystem loadout = _ctx.Loadout;
            var entries = new System.Collections.Generic.List<FlowUI.BuildEntry>();
            int cards = 0, levels = 0;

            // 分组顺序：key = 主武器 0..8，副武器 100 + kind
            var order = new System.Collections.Generic.List<int>();
            order.Add((int)loadout.Equipped);
            if (loadout.Scheme == LoadoutScheme.DualMain && loadout.Standby != loadout.Equipped) order.Add((int)loadout.Standby);
            if (loadout.Sub != SubWeaponKind.None) order.Add(100 + (int)loadout.Sub);
            for (int w = 0; w < WeaponKinds.Count; w++) if (!order.Contains(w)) order.Add(w);
            for (int s = 1; s < SubWeaponKinds.Count; s++) if (!order.Contains(100 + s)) order.Add(100 + s);

            for (int g = 0; g < order.Count; g++)
            {
                int key = order[g];
                bool isSub = key >= 100;
                var weapon = isSub ? WeaponKind.WaterGun : (WeaponKind)key;
                var sub = isSub ? (SubWeaponKind)(key - 100) : SubWeaponKind.None;
                bool headerAdded = false;
                for (int i = 0; i < BuildIds.Count; i++)
                {
                    var id = (BuildId)i;
                    int level = prog.GetLevel(id);
                    if (level <= 0) continue;
                    if (isSub ? BuildIds.SubOf(id) != sub : (BuildIds.IsSub(id) || BuildIds.WeaponOf(id) != weapon)) continue;
                    Color color = isSub ? ViewMath.SubWeaponColor(sub) : ViewMath.WeaponColor(weapon);
                    if (!headerAdded)
                    {
                        headerAdded = true;
                        string role = isSub ? "副武器" : (weapon == loadout.Equipped ? "当前主武器" : (loadout.Carries(weapon) ? "主武器" : "未携带"));
                        entries.Add(new FlowUI.BuildEntry
                        {
                            Header = true, Color = color,
                            Text = (isSub ? SubWeaponKinds.DisplayName(sub) : WeaponKinds.DisplayName(weapon)) + "  <size=18>" + role + "</size>",
                        });
                    }
                    BuildDef def = defs != null && i < defs.Length ? defs[i] : null;
                    int max = prog.MaxLevel(id);
                    entries.Add(new FlowUI.BuildEntry
                    {
                        Color = color,
                        Build = id, Name = Turn.Weapons.BuildCatalog.Name(id),
                        Description = Turn.Weapons.BuildCatalog.Describe(id, def, level), Level = level, MaxLevel = max,
                        Text = "<b>" + Turn.Weapons.BuildCatalog.Name(id) + "</b>  <color=#8A7560>Lv " + level + " / " + max + (level >= max ? "  已满级" : "") +
                               "</color>\n<size=18>" + Turn.Weapons.BuildCatalog.Describe(id, def, level) + "</size>",
                    });
                    cards++;
                    levels += level;
                }
            }

            // 宝箱代价
            Color curseColor = new Color(0.75f, 0.22f, 0.2f, 1f);
            bool curseHeader = false;
            for (int c = 1; c < ChestCurses.Count; c++)
            {
                var curse = (ChestCurse)c;
                int stacks = prog.CurseStacks(curse);
                if (stacks <= 0) continue;
                if (!curseHeader)
                {
                    curseHeader = true;
                    entries.Add(new FlowUI.BuildEntry { Header = true, Color = curseColor, Text = "宝箱代价" });
                }
                string name, cost;
                switch (curse)
                {
                    case ChestCurse.Frail: name = "血契"; cost = "最大生命降低"; break;
                    case ChestCurse.Fury: name = "狂怒"; cost = "怪物伤害提高"; break;
                    default: name = "疾行"; cost = "怪物移速提高"; break;
                }
                entries.Add(new FlowUI.BuildEntry
                {
                    Color = curseColor,
                    Curse = curse, Name = name, Description = cost + "（本局永久）", Level = stacks,
                    Text = "<b>" + name + "</b>  <color=#8A7560>×" + stacks + "</color>\n<size=18>" + cost + "（本局永久）</size>",
                });
            }

            if (cards == 0 && !curseHeader)
                entries.Add(new FlowUI.BuildEntry
                {
                    Color = new Color(0.6f, 0.55f, 0.5f, 1f),
                    Text = "还没有选择任何强化\n<size=18>升级三选一、开宝箱拿到的强化都会记在这里</size>",
                });
            _flow.SetBuildList("已选强化  <size=22>" + cards + " 张 · 共 " + levels + " 层</size>", entries);
        }

        private void ResumeFromPause()
        {
            _paused = false;
            if (_flow != null) _flow.SetPause(false);
            if (hud != null) hud.SetPaused(false);
        }

        private void RestartLevel()
        {
            StartNewRun();
        }

        private void RestartFromFirstLevel()
        {
            _nextLevelAltars = null;
            _nextLevelMain = null;
            _levelPair = _firstPair;
            ResetTotals();
            StartNewRun();
        }

        private void ReturnToTitle()
        {
            if (_audio != null) _audio.PlayTitleMusic();
            RestartFromFirstLevel();
            if (_flow != null) _flow.ShowTitle();
        }

        private void ContinueEndless()
        {
            if (_ctx == null || !_ctx.Session.TryContinueEndless()) return;
            // 不重建上下文：血量、装备、强化、掉落、计时和刷怪进度全部延续。
            _resultShown = false;
            _paused = false;
            _accumulator = 0f;
            if (_flow != null)
            {
                _flow.SetPause(false);
                _flow.HideResult();
            }
            if (hud != null)
            {
                hud.SetResultText("");
                hud.SetPaused(false);
            }
        }

        private void ShowResult(bool victory)
        {
            _resultShown = true;
            bool bossVictory = victory && _ctx.Session.CanContinueEndless;
            float totalTime = _totalTime + _ctx.Session.Time;
            int totalKills = _totalKills + _ctx.Progression.Kills;
            int totalRolls = _totalRolls + _ctx.Roll.RollCount;
            string body;
            if (victory)
            {
                body = (bossVictory ? "恭喜通关！三号 Boss 已击败" : "三组位面全部通过") + "\n\n全程 " + FormatTime(totalTime) + " · 击杀 " + totalKills + " · 翻滚 " + totalRolls + " 次";
                if (_flow != null && !string.IsNullOrEmpty(_flow.Credits)) body += "\n\n<size=22>" + _flow.Credits + "</size>";
            }
            else
            {
                string where = _ctx.Session.IsEndless
                    ? "第 " + _ctx.Session.Wave + " 波 · " + LoadoutName()
                    : "第 " + ((int)_levelPair + 1) + " 关 · " + PlaneIds.DisplayName(_levelPair);
                body = where + "\n\n存活 " + FormatTime(_ctx.Session.Time) +
                       " · 等级 " + _ctx.Progression.Level + " · 击杀 " + _ctx.Progression.Kills + " · 翻滚 " + _ctx.Roll.RollCount + " 次";
            }
            if (_flow != null)
            {
                string context = bossVictory ? "三号 Boss 已击败 · 旅程仍可继续"
                    : victory ? "三组位面全部通过"
                    : _ctx.Session.IsEndless ? "无尽模式 · 第 " + _ctx.Session.Wave + " 波"
                    : "第 " + ((int)_levelPair + 1) + " 关 · " + PlaneIds.DisplayName(_levelPair);
                _flow.ShowResult(victory, victory ? "恭喜通关！" : "倒下了……", new FlowUI.ResultSummary
                {
                    Context = context,
                    Loadout = LoadoutName(),
                    Weapon = _ctx.Loadout.Equipped,
                    Seconds = victory ? totalTime : _ctx.Session.Time,
                    Level = _ctx.Progression.Level,
                    Kills = victory ? totalKills : _ctx.Progression.Kills,
                    Rolls = victory ? totalRolls : _ctx.Roll.RollCount,
                }, bossVictory);
            }
            else if (hud != null) hud.SetResultText(body);
        }

        // ---------------- 关卡 ----------------

        /// <summary>本关存活够时间：累计统计 → 翻页 → 在纸后面开下一关的新一局。</summary>
        private void BeginPageTurn()
        {
            AddTotals();
            _nextLevelAltars = _ctx != null ? _ctx.Altars.CaptureRunState() : null;
            _nextLevelMain = _ctx != null ? (WeaponKind?)_ctx.Loadout.Equipped : null;
            PlanePairId cleared = _levelPair;
            PlanePairId next = (PlanePairId)Mathf.Min((int)cleared + 1, PlaneIds.PairCount - 1);
            if (_audio != null) _audio.PlayPageTurn();
            if (_pageTurn == null)
            {
                _levelPair = next;
                StartNewRun();
                return;
            }
            string done = "第 " + ((int)cleared + 1) + " 页 · " + PlaneIds.DisplayName(cleared) + "\n完成";
            string upcoming = "第 " + ((int)next + 1) + " 页 · " + PlaneIds.DisplayName(next);
            _pageTurn.Play(done, upcoming, () =>
            {
                _levelPair = next;
                StartNewRun();
            }, null);
        }

        private void AddTotals()
        {
            if (_ctx == null) return;
            _totalTime += _ctx.Session.Time;
            _totalKills += _ctx.Progression.Kills;
            _totalRolls += _ctx.Roll.RollCount;
        }

        private void ResetTotals()
        {
            _totalTime = 0f;
            _totalKills = 0;
            _totalRolls = 0;
        }

        private static string FormatTime(float seconds)
        {
            int total = Mathf.Max(0, Mathf.FloorToInt(seconds));
            return (total / 60).ToString("00") + ":" + (total % 60).ToString("00");
        }

        // ---------------- 一局 ----------------

        public void StartNewRun()
        {
            if (_views != null)
            {
                _views.Dispose();
                _views = null;
            }
            if (vfx != null) vfx.Clear();

            int seed = randomSeed != 0 ? randomSeed : System.Environment.TickCount;
            TurnTuningFile worldTuning = TurnTuningStore.Load();
            if (worldBounds != null && worldTuning != null && worldTuning.useTuning && worldTuning.values != null)
                worldBounds.SizeMultiplier = Mathf.Max(0.1f, worldTuning.values.mapSizeMultiplier);
            if (mapManager != null)
            {
                MapLayoutConfig layout = worldTuning != null && worldTuning.useTuning && worldTuning.values != null
                    ? worldTuning.values.mapLayout : mapManager.LayoutSettings;
                mapManager.PrepareLayout(layout, seed);
            }
            TurnConfig config = TurnConfigReader.Read(player, weapon, mapManager, worldBounds, spawnManager, upgradeManager);
            config.Altar = TurnConfigReader.Clone(altarSettings);
            // 数值面板：有存档且启用时覆盖 Inspector 数值；第一次运行时把 Inspector 数值记成存档
            TurnTuningStore.ApplyOrCapture(config, player, weapon, spawnManager, mapManager, upgradeManager);
            if (cameraFollow != null)
            {
                // 相机 / 2.5D 视角：面板启用且存档里有这一组时用存档，否则用 CameraFollow 的 Inspector 参数
                TurnTuningFile tuningFile = TurnTuningStore.Load();
                cameraFollow.ApplySettings(tuningFile != null && tuningFile.useTuning && tuningFile.values != null ? tuningFile.values.camera : null);
            }
            if (player != null)
            {
                // 主角手绘外观：同上，面板启用且存档里有这一组时用存档，否则用 PlayerController 的 Inspector 参数
                TurnTuningFile artFile = TurnTuningStore.Load();
                player.ApplyArt(artFile != null && artFile.useTuning && artFile.values != null ? artFile.values.playerArt : null);
            }
            // 出战配置 = 选择页的选择（局内不再按波次解锁）
            // 11/27：只剩「主 + 副」方案；已下架的装备退回默认（防止旧选择残留）
            ClampLoadout();
            config.Loadout = new LoadoutConfig { Scheme = LoadoutScheme.MainAndSub, Main = _nextLevelMain ?? _mainWeapon, SecondMain = _secondWeapon, Sub = _subWeapon };
            // 关卡：开局位面换成本关这一组的第一面（如果 Inspector 的开局位面就在这一组里，保留它，方便测试第二面）
            if (_levelChosen && PlaneIds.PairOf(config.Environment.StartPlane) != _levelPair)
            {
                config.Environment.StartPlane = PlaneIds.First(_levelPair);
            }
            _resultShown = false;
            TurnConfigReader.ReadPoisonPoolFootprints(config);
            _ctx = TurnFactory.Create(config, seed);
            if (_nextLevelAltars != null)
            {
                _ctx.Altars.RestoreRunState(_nextLevelAltars);
                _ctx.Player.ApplyAltarMaxHpPenalty(_nextLevelAltars.TotalMaxHpSacrificed);
            }
            _nextLevelAltars = null;
            _nextLevelMain = null;
            if (_altarView != null) _altarView.Bind(_ctx, cameraFollow != null ? cameraFollow.GetComponent<Camera>() : Camera.main);
            if (_firstRunGuide != null) _firstRunGuide.Bind(_ctx);
            if (_mobile != null) { _mobile.ResetInput(); _mobile.Bind(_ctx); }

            if (mapManager != null) mapManager.Bind(_ctx);
            if (_subspaceView != null) _subspaceView.Bind(_ctx, cameraFollow != null ? cameraFollow.GetComponent<Camera>() : Camera.main);
            if (_environmentView != null) _environmentView.Bind(_ctx, worldBounds != null ? worldBounds.DebugLineMaterial : null);
            if (_combatFx != null) _combatFx.Bind(_ctx, worldBounds != null ? worldBounds.DebugLineMaterial : null);
            CameraFollow shakeCamera = cameraFollow != null ? cameraFollow : (Camera.main != null ? Camera.main.GetComponent<CameraFollow>() : null);
            if (mapManager != null)
            {
                MapBorderView border = mapManager.GetComponent<MapBorderView>();
                if (border == null) border = mapManager.gameObject.AddComponent<MapBorderView>();
                border.Bind(_ctx, mapManager, shakeCamera, mapManager.ActiveLayout?.Border);
            }
            if (shakeCamera != null)
            {
                CameraShakeView shake = shakeCamera.GetComponent<CameraShakeView>();
                if (shake == null) shake = shakeCamera.gameObject.AddComponent<CameraShakeView>();
                shake.Bind(_ctx, shakeCamera);
            }
            if (_threatView != null)
            {
                // 敌弹视觉判定参数：面板启用且存档里有这一组时用存档，否则用默认值
                TurnTuningFile threatFile = TurnTuningStore.Load();
                ThreatView.ApplySettings(threatFile != null && threatFile.useTuning && threatFile.values != null ? threatFile.values.threatView : null);
                _threatView.Bind(_ctx);
            }
            if (_audio != null) _audio.Bind(_ctx);
            if (_flow != null)
            {
                _flow.SetPause(false);
                _flow.HideResult();
            }
            if (player != null) player.Bind(_ctx);
            if (weapon != null) weapon.Bind(_ctx);
            if (terrainDetector != null) terrainDetector.Bind(_ctx);
            if (hud != null) hud.Bind(_ctx);
            if (_paperHud != null)
            {
                _paperHud.Bind(_ctx, hud, player != null ? player.transform : null,
                    cameraFollow != null ? cameraFollow.GetComponent<Camera>() : Camera.main,
                    worldBounds != null ? worldBounds.DebugLineMaterial : null);
            }
            if (upgradeUI != null)
            {
                upgradeUI.Suppressed = _paperUpgrade != null;
                upgradeUI.Bind(_ctx, OnChooseUpgrade);
            }
            if (_paperUpgrade != null) _paperUpgrade.Bind(_ctx, OnChooseUpgrade);
            if (vfx != null) vfx.Bind(_ctx);

            _views = new EntityViewSync(_ctx, new EntityViewSync.Refs
            {
                MonsterPrefab = spawnManager != null ? spawnManager.MonsterPrefab : null,
                SharkPrefab = spawnManager != null ? spawnManager.SharkPrefab : null,
                FireballPrefab = weapon != null ? weapon.GetPrefab(PlaneId.Volcano) : null,
                HarpoonPrefab = weapon != null ? weapon.GetPrefab(PlaneId.Ocean) : null,
                FormPrefabs = CollectFormPrefabs(),
                WaterPrefab = weapon != null ? weapon.GetPrefab(WeaponKind.WaterGun) : null,
                SpearPrefab = weapon != null ? weapon.GetPrefab(WeaponKind.Spear) : null,
                EnemyPrefab = enemyProjectilePrefab,
                OrbPrefab = upgradeManager != null ? upgradeManager.ExperienceOrbPrefab : null,
                MonsterContainer = monsterContainer,
                SharkContainer = sharkContainer,
                ProjectileContainer = projectileContainer,
                ExperienceContainer = experienceContainer,
            });

            _ctx.Session.Start();
            _views.Sync();
            if (cameraFollow != null) cameraFollow.SnapToTarget();

            _accumulator = 0f;
            _paused = false;
            if (hud != null) hud.SetPaused(false);
        }

        /// <summary>六把武器各自的子弹 Prefab（WeaponController 上每个形态的 prefab 槽），按 PlaneId 下标。</summary>
        private Projectile[] CollectFormPrefabs()
        {
            var prefabs = new Projectile[PlaneIds.Count];
            if (weapon == null) return prefabs;
            for (int i = 0; i < prefabs.Length; i++) prefabs[i] = weapon.GetPrefab((PlaneId)i);
            return prefabs;
        }

        private void OnChooseUpgrade(int index)
        {
            if (_ctx != null) _ctx.Session.TryChooseUpgrade(index);
        }

        private bool CanUseMobileGameplay()
        {
            return !_mobileSuspended && _ctx != null && !_paused && !PanelOpen &&
                (_storyIntro == null || !_storyIntro.IsOpen) &&
                (_altarView == null || !_altarView.BlocksGameplay) &&
                _ctx.Session.Phase == RunPhase.Playing &&
                (_pageTurn == null || !_pageTurn.IsPlaying) &&
                (_flow == null || (!_flow.IsTitleOpen && !_flow.IsSelectOpen && !_flow.IsQuitOpen &&
                    !_flow.IsVolumeOpen && !_flow.IsDisplayOpen && !_flow.IsHudSettingsOpen));
        }

        private void PauseFromMobile()
        {
            if (_ctx == null || _ctx.Session.Phase != RunPhase.Playing || _paused) return;
            _paused = true;
            _accumulator = 0f;
            _ctx.Player.SetMoveInput(Vec2.Zero);
            TurnInput.ResetMobileInput();
            RefreshPauseBuilds();
            if (_flow != null) _flow.SetPause(true);
            if (hud != null) hud.SetPaused(true);
        }

        private void OnApplicationPause(bool paused)
        {
            if (!MobilePlatform.IsTouchUI) return;
            _mobileSuspended = paused;
            TurnInput.ResetMobileInput();
            if (paused) PauseFromMobile();
        }

        private void OnApplicationFocus(bool focused)
        {
            if (!MobilePlatform.IsTouchUI) return;
            TurnInput.ResetMobileInput();
            if (!focused) PauseFromMobile();
        }

        // ---------------- 每帧 ----------------

        private void Update()
        {
            if (_ctx == null) return;
            bool guideActive = CanUseMobileGameplay();
            if (_firstRunGuide != null)
            {
                if (guideActive) _firstRunGuide.BeginFirstBattleIfNeeded();
                _firstRunGuide.Tick(Time.unscaledDeltaTime, guideActive);
            }
            if (_storyIntro != null && _storyIntro.IsOpen)
            {
                _storyIntro.TickIntro(TurnInput.ConfirmPressed);
                _ctx.Player.SetMoveInput(Vec2.Zero);
                _accumulator = 0f;
                return;
            }
            if (_altarView != null)
            {
                bool available = !_mobileSuspended && !_paused && !PanelOpen && _ctx.Session.Phase == RunPhase.Playing &&
                    (_pageTurn == null || !_pageTurn.IsPlaying) &&
                    (_flow == null || (!_flow.IsTitleOpen && !_flow.IsSelectOpen && !_flow.IsQuitOpen &&
                        !_flow.IsVolumeOpen && !_flow.IsDisplayOpen && !_flow.IsHudSettingsOpen));
                _altarView.SetGameplayAvailable(available);
                bool wasAltarModal = _altarView.BlocksGameplay;
                _altarView.TickInput(TurnInput.InteractPressed, TurnInput.EscapePressed);
                if (_altarView.BlocksGameplay || wasAltarModal)
                {
                    _ctx.Player.SetMoveInput(Vec2.Zero);
                    _accumulator = 0f;
                    return;
                }
            }
            if (_mobileSuspended)
            {
                _ctx.Player.SetMoveInput(Vec2.Zero);
                _accumulator = 0f;
                return;
            }

            if (TurnInput.ObstacleDebugPressed)
            {
                // F2：遮挡物判定框 + 受击 / 攻击判定圈一起开关（12/01）
                Obstacle.ShowDebug = !Obstacle.ShowDebug;
                ThreatView.ShowHitboxes = Obstacle.ShowDebug;
            }
            if (debugShortcuts) HandleDebugKeys();

            // 强化查看是暂停菜单的子页，返回时保留暂停，不把同一按键继续传给恢复游戏。
            if (_flow != null && _flow.IsBuildListOpen)
            {
                _ctx.Player.SetMoveInput(Vec2.Zero);
                _accumulator = 0f;
                if (PanelOpen) return;
                if (TurnInput.PausePressed || TurnInput.BuildsPressed) _flow.HideBuildList();
                else _flow.ScrollBuildList(TurnInput.VerticalStepPressed);
                return;
            }

            // 退出确认（11/27）：盖在标题页上；Space / Enter 退出，Esc 取消（不认 R，避免误退）
            if (_flow != null && _flow.IsQuitOpen)
            {
                _ctx.Player.SetMoveInput(Vec2.Zero);
                _accumulator = 0f;
                if (PanelOpen) return;
                if (TurnInput.ConfirmPressed) _flow.ConfirmQuit();
                else if (TurnInput.PausePressed) _flow.HideQuit();
                return;
            }

            // 界面设置（11/28）：盖在标题页 / 暂停菜单上；↑↓ 切换行，←→ 选择（立刻生效），Esc / H 返回，模拟不推进
            if (_flow != null && _flow.IsHudSettingsOpen)
            {
                _ctx.Player.SetMoveInput(Vec2.Zero);
                _accumulator = 0f;
                if (PanelOpen) return;
                int hudRow = TurnInput.VerticalStepPressed;
                int hudStep = TurnInput.SelectStepPressed;
                if (hudRow != 0) _flow.HudSettingsMoveRow(hudRow);
                if (hudStep != 0) _flow.HudSettingsStep(hudStep);
                if (TurnInput.PausePressed || TurnInput.HudSettingsPressed) _flow.HideHudSettings();
                return;
            }

            // 窗口设置（11/27）：盖在标题页 / 暂停菜单上；打开时只处理 ↑↓←→ / Space / Enter / Esc，模拟不推进
            if (_flow != null && _flow.IsDisplayOpen)
            {
                _ctx.Player.SetMoveInput(Vec2.Zero);
                _accumulator = 0f;
                if (PanelOpen) return;
                int displayStep = TurnInput.VerticalStepPressed;
                if (displayStep == 0) displayStep = TurnInput.SelectStepPressed;
                if (displayStep != 0) _flow.DisplayMove(displayStep);
                else if (TurnInput.RollPressed || TurnInput.RestartPressed) _flow.DisplayConfirm();
                else if (TurnInput.PausePressed) _flow.HideDisplay();
                return;
            }

            // 音量设置：盖在标题页 / 暂停菜单上；打开时只处理 ↑↓←→ / Esc，模拟不推进
            if (_flow != null && _flow.IsVolumeOpen)
            {
                _ctx.Player.SetMoveInput(Vec2.Zero);
                _accumulator = 0f;
                if (PanelOpen) return;
                int row = TurnInput.VerticalStepPressed;
                int volumeStep = TurnInput.SelectStepPressed;
                if (row != 0) _flow.VolumeMoveRow(row);
                if (volumeStep != 0) _flow.VolumeAdjust(volumeStep);
                if (TurnInput.PausePressed || TurnInput.VolumePressed) _flow.HideVolume();
                return;
            }

            // 武器选择页：数字键直接选，↑↓ / ←→ 切换 + Space / Enter 确认，也可以点列表 / 「选这把」
            if (_flow != null && _flow.IsSelectOpen)
            {
                _ctx.Player.SetMoveInput(Vec2.Zero);
                _accumulator = 0f;
                if (PanelOpen) return;
                int pick = TurnInput.ChoicePressed;
                int selectStep = TurnInput.VerticalStepPressed;
                if (selectStep == 0) selectStep = TurnInput.SelectStepPressed;
                if (pick >= 0) _flow.ChooseCard(pick);
                else if (selectStep != 0) _flow.HighlightCard(_flow.SelectHighlight + selectStep, selectStep);
                else if (TurnInput.RollPressed || TurnInput.RestartPressed) _flow.ChooseCard(_flow.SelectHighlight);
                else if (TurnInput.PausePressed) OnSelectBack();
                return;
            }

            // 标题页：只等开始（Space / Enter / 按钮），封面翻开动画播完才放行
            if (_flow != null && _flow.IsTitleOpen)
            {
                _ctx.Player.SetMoveInput(Vec2.Zero);
                _accumulator = 0f;
                if (!PanelOpen && TurnInput.VolumePressed) _flow.ShowVolume();
                else if (!PanelOpen && TurnInput.DisplayPressed) _flow.ShowDisplay();
                else if (!PanelOpen && TurnInput.HudSettingsPressed) _flow.ShowHudSettings();
                else if (!PanelOpen && TurnInput.EscapePressed) _flow.ShowQuit();
                else if (!PanelOpen && (TurnInput.RollPressed || TurnInput.RestartPressed)) _flow.StartFromTitle();
                return;
            }

            // 翻页过场中：暂停模拟、屏蔽玩法输入
            if (_pageTurn != null && _pageTurn.IsPlaying)
            {
                _ctx.Player.SetMoveInput(Vec2.Zero);
                _accumulator = 0f;
                return;
            }

            // 数值面板打开时：暂停模拟、屏蔽玩法输入（面板里打字不会触发翻滚 / 选升级）
            if (PanelOpen)
            {
                _ctx.Player.SetMoveInput(Vec2.Zero);
                _accumulator = 0f;
                return;
            }
            ISessionSystem session = _ctx.Session;

            // 过关：翻页进下一关
            if (session.Phase == RunPhase.LevelCleared)
            {
                BeginPageTurn();
                return;
            }

            if (session.IsOver)
            {
                bool victory = session.Phase == RunPhase.Victory;
                if (!_resultShown) ShowResult(victory);
                // 三号 Boss 通关：R / Enter 继续无尽；其它结算保留原重开操作。
                if (TurnInput.TitlePressed) ReturnToTitle();
                else if (weaponSelect && TurnInput.SwitchWeaponPressed && _flow != null) _flow.OpenSelectFromResult();
                else if (TurnInput.RestartPressed)
                {
                    if (_flow != null) _flow.OnResultPrimary();
                    else if (session.CanContinueEndless) ContinueEndless();
                    else if (victory) RestartFromFirstLevel();
                    else RestartLevel();
                }
                return;
            }

            if (TurnInput.PausePressed && session.Phase == RunPhase.Playing)
            {
                _paused = !_paused;
                if (_paused) RefreshPauseBuilds();
                if (_flow != null) _flow.SetPause(_paused);
                if (hud != null) hud.SetPaused(_paused);
            }
            if (_paused)
            {
                if (TurnInput.BuildsPressed && _flow != null)
                {
                    _flow.ShowBuildList();
                    return;
                }
                // 暂停菜单快捷键：V 音量设置，O 窗口设置，R 重打本关，T 回到标题（Esc / P 继续）
                if (TurnInput.VolumePressed && _flow != null)
                {
                    _flow.ShowVolume();
                    return;
                }
                if (TurnInput.DisplayPressed && _flow != null)
                {
                    _flow.ShowDisplay();
                    return;
                }
                if (TurnInput.HudSettingsPressed && _flow != null)
                {
                    _flow.ShowHudSettings();
                    return;
                }
                if (TurnInput.TitlePressed)
                {
                    ReturnToTitle();
                    return;
                }
                if (TurnInput.RestartPressed)
                {
                    RestartLevel();
                    return;
                }
            }

            if (session.Phase == RunPhase.LevelUp || session.Phase == RunPhase.Chest)
            {
                int choice = TurnInput.ChoicePressed;
                if (choice >= 0) OnChooseUpgrade(choice);
                else if (_paperUpgrade != null && _paperUpgrade.IsOpen && !PanelOpen)
                {
                    int move = TurnInput.SelectStepPressed;
                    if (move != 0) _paperUpgrade.Move(move);
                    else if (TurnInput.ConfirmPressed && _paperUpgrade.CanConfirm)
                    {
                        OnChooseUpgrade(_paperUpgrade.Highlight);
                        _accumulator = 0f;
                        return; // 这一下 Space 只用来确认，不再触发翻滚
                    }
                }
            }

            _ctx.Player.SetMoveInput(_paused || session.Phase != RunPhase.Playing ? Vec2.Zero : ViewMath.ToVec2(TurnInput.Move));

            if (_paused || session.Phase != RunPhase.Playing)
            {
                _accumulator = 0f;
                return;
            }

            // Space：一次成功翻滚 = 进入亚空间（全程无敌）+ 全图爆发；亚空间结束时补满弹药（全部在 RollSystem 里）
            if (TurnInput.RollPressed) _ctx.Roll.TryRoll();

            // 模拟按现实时间推进（亚空间的慢放在 SessionSystem 里算），F5 调试倍速乘在这里
            float step = Mathf.Max(0.005f, simStep);
            _accumulator += Mathf.Min(Time.unscaledDeltaTime, 0.1f) * _debugSpeed;
            int steps = 0;
            while (_accumulator >= step && steps < maxStepsPerFrame)
            {
                if (_godMode) ApplyGodMode();
                session.Tick(step);
                _accumulator -= step;
                steps++;
                if (session.Phase != RunPhase.Playing)
                {
                    _accumulator = 0f;
                    break;
                }
            }
        }

        private void LateUpdate()
        {
            ApplyTimeScale();
            if (_ctx == null) return;
            if (_views != null) _views.Sync();
            phase = _ctx.Session.Phase;
            activeMap = _ctx.Plane.Active;
            monsterCount = _ctx.Monsters.AliveCount;
            sharkCount = _ctx.Sharks.Active.Count;
        }
    }
}
