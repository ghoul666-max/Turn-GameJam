using System.Collections.Generic;
using UnityEngine;
using Turn.Core;

namespace Turn.View
{
    /// <summary>
    /// 新策划案的战斗表现（程序B，白模占位，不需要任何美术资源；GameManager 自动挂上）：
    ///   · 每帧同步：水渍（水枪铺垫）、毒潭（毒腐体亡语）、宝箱（精英 / Boss 掉落）、浮游炮、空间锚的锚点；
    ///   · 事件特效：陌刀扇形剑气、喷泉喷发、长矛回收、横向一刀斩、爆发一圈、狙击激光、爆发命中火花，
    ///     掌击 / 天降掌、引力拉扯 / 坍缩、锚点连线斩击、浮游炮分裂 / 合体；
    ///   · 第二 / 三批：头顶手牌（11/29 换成纸片牌面贴图 Resources/Poker，抽牌翻面动画）、梅花裂隙、手里剑、剑痕、光标轨迹、磁极（每帧同步），
    ///     出牌 / 黑桃炸弹 / 护盾格挡 / 手里剑回收 / 沙漏重置 / WASD 判定 / 钉合 / 散射 / 突进 / 影刺 / 磁极对撞 / 降维打击（事件）。
    /// 爆发相关的特效放在 SubspaceColor Layer（SubspaceView.KeepColor），亚空间灰白画面里保持原色高亮，
    /// 并按现实时间播放（亚空间里 Time.timeScale = 0.3，不受影响）。
    /// 只读模拟层状态 / 订阅事件，不改任何模拟数据。
    /// </summary>
    public sealed partial class CombatFxView : MonoBehaviour
    {
        private sealed class Fx
        {
            public GameObject Go;
            public SpriteRenderer Sprite;
            public LineRenderer Line;
            public float Age;
            public float Duration;
            public bool Realtime;
            public Color Color;
            public float StartScale;
            public float EndScale;
            public Sprite[] Frames;
            public float FramesPerSecond;
            public float FadeOutSeconds;
            public bool PauseWithGameplay;
        }

        private const int MaxSparks = 80;
        private const int CircleSegments = 40;

        private ITurnContext _ctx;
        private Material _material;
        private Sprite _circle;
        private Sprite _square;
        private Sprite _eye;
        private Texture2D _eyeTex;
        private Texture2D _circleTex;
        private Texture2D _squareTex;
        private Transform _root;
        private readonly List<SpriteRenderer> _puddles = new List<SpriteRenderer>();
        private readonly List<SpriteRenderer> _pools = new List<SpriteRenderer>();
        private readonly List<SpriteRenderer> _drones = new List<SpriteRenderer>();
        private readonly List<SpriteRenderer> _anchors = new List<SpriteRenderer>();
        private readonly List<SpriteRenderer> _stars = new List<SpriteRenderer>();
        private readonly List<SpriteRenderer> _groundSpears = new List<SpriteRenderer>();
        /// <summary>手里剑（11/29）：追踪锁定标识（在外的每枚手里剑一个，贴在它当前锁定的敌人身上）。</summary>
        private readonly List<SpriteRenderer> _locks = new List<SpriteRenderer>();
        /// <summary>手里剑（11/29）：环绕守护范围的淡青底圈。</summary>
        private SpriteRenderer _orbitRing;
        private static readonly Color ShurikenGlow = new Color(0.62f, 0.95f, 1f, 0.95f);
        /// <summary>12/01 美术贴图（WeaponArt）的世界尺寸：环绕 / 抛出的手里剑直径，插在地上的长矛长度。</summary>
        private const float ShurikenOrbitSize = 0.36f;
        private const float ShurikenThrownSize = 0.44f;
        private const float GroundSpearLength = 1f;
        private readonly List<SpriteRenderer> _rifts = new List<SpriteRenderer>();
        private readonly List<LineRenderer> _trails = new List<LineRenderer>();
        private LineRenderer _cursorLine;
        private TextMesh _handLabel;
        private string _handText;
        private readonly Dictionary<int, SpriteRenderer> _chests = new Dictionary<int, SpriteRenderer>();
        private readonly Dictionary<int, int> _chestRanks = new Dictionary<int, int>();
        private readonly List<OpenedChest> _openedChests = new List<OpenedChest>();
        private readonly Dictionary<int, SpriteRenderer> _healthPacks = new Dictionary<int, SpriteRenderer>();
        private readonly HashSet<int> _seen = new HashSet<int>();
        private readonly List<int> _stale = new List<int>();
        private readonly List<Fx> _fx = new List<Fx>();
        private int _sparks;
        private int _blasts;
        private const int MaxBlasts = 60;

        public void Bind(ITurnContext ctx, Material material)
        {
            Unbind();
            _ctx = ctx;
            _material = material;
            if (_material == null)
            {
                Shader shader = Shader.Find("Sprites/Default");
                if (shader != null) _material = new Material(shader);
            }
            if (_root == null)
            {
                _root = new GameObject("CombatFx").transform;
                _root.SetParent(transform, false);
            }
            ctx.Events.Subscribe<BladeWaveFiredEvent>(OnBladeWave);
            ctx.Events.Subscribe<FountainBurstEvent>(OnFountain);
            ctx.Events.Subscribe<SpearRecalledEvent>(OnSpearRecalled);
            ctx.Events.Subscribe<LightningChainedEvent>(OnLightningChained);
            ctx.Events.Subscribe<LightningDetonatedEvent>(OnLightningDetonated);
            ctx.Events.Subscribe<BladeSlashedEvent>(OnBladeSlashed);
            ctx.Events.Subscribe<BurstRingEvent>(OnBurstRing);
            ctx.Events.Subscribe<LaserFiredEvent>(OnLaser);
            ctx.Events.Subscribe<MonsterDamagedEvent>(OnMonsterDamaged);
            ctx.Events.Subscribe<PalmStrikeEvent>(OnPalmStrike);
            ctx.Events.Subscribe<PalmSkyFellEvent>(OnPalmSky);
            ctx.Events.Subscribe<GravityPulledEvent>(OnGravityPull);
            ctx.Events.Subscribe<GravityBlastEvent>(OnGravityBlast);
            ctx.Events.Subscribe<AnchorSlashedEvent>(OnAnchorSlash);
            ctx.Events.Subscribe<DronesChangedEvent>(OnDronesChanged);
            ctx.Events.Subscribe<SubWeaponShotFiredEvent>(OnSubWeaponShot);
            ctx.Events.Subscribe<CardPlayedEvent>(OnCardPlayed);
            ctx.Events.Subscribe<SpadeBombEvent>(OnSpadeBomb);
            ctx.Events.Subscribe<HeartBlastEvent>(OnHeartBlast);
            ctx.Events.Subscribe<ShieldBlockedEvent>(OnShieldBlocked);
            ctx.Events.Subscribe<ShurikenRecalledEvent>(OnShurikenRecalled);
            ctx.Events.Subscribe<ShurikenChaseEvent>(OnShurikenChase);
            ctx.Events.Subscribe<ShurikenStabEvent>(OnShurikenStab);
            ctx.Events.Subscribe<HourglassResetEvent>(OnHourglassReset);
            ctx.Events.Subscribe<WasdStrikeEvent>(OnWasdStrike);
            ctx.Events.Subscribe<StapledEvent>(OnStapled);
            ctx.Events.Subscribe<StapleScatterEvent>(OnStapleScatter);
            ctx.Events.Subscribe<SwordDashEvent>(OnSwordDash);
            ctx.Events.Subscribe<SwordDashStartedEvent>(OnSwordDashStarted);
            ctx.Events.Subscribe<ShadowStrikeEvent>(OnShadowStrike);
            ctx.Events.Subscribe<MagnetPoleEvent>(OnMagnetPole);
            ctx.Events.Subscribe<MagnetCollideEvent>(OnMagnetCollide);
            ctx.Events.Subscribe<CursorStrikeEvent>(OnCursorStrike);
        }

        public void Unbind()
        {
            ClearPreparedEffects();
            ClearRecoil();
            if (_ctx != null)
            {
                _ctx.Events.Unsubscribe<BladeWaveFiredEvent>(OnBladeWave);
                _ctx.Events.Unsubscribe<FountainBurstEvent>(OnFountain);
                _ctx.Events.Unsubscribe<SpearRecalledEvent>(OnSpearRecalled);
                _ctx.Events.Unsubscribe<LightningChainedEvent>(OnLightningChained);
                _ctx.Events.Unsubscribe<LightningDetonatedEvent>(OnLightningDetonated);
                _ctx.Events.Unsubscribe<BladeSlashedEvent>(OnBladeSlashed);
                _ctx.Events.Unsubscribe<BurstRingEvent>(OnBurstRing);
                _ctx.Events.Unsubscribe<LaserFiredEvent>(OnLaser);
                _ctx.Events.Unsubscribe<MonsterDamagedEvent>(OnMonsterDamaged);
                _ctx.Events.Unsubscribe<PalmStrikeEvent>(OnPalmStrike);
                _ctx.Events.Unsubscribe<PalmSkyFellEvent>(OnPalmSky);
                _ctx.Events.Unsubscribe<GravityPulledEvent>(OnGravityPull);
                _ctx.Events.Unsubscribe<GravityBlastEvent>(OnGravityBlast);
                _ctx.Events.Unsubscribe<AnchorSlashedEvent>(OnAnchorSlash);
                _ctx.Events.Unsubscribe<DronesChangedEvent>(OnDronesChanged);
                _ctx.Events.Unsubscribe<SubWeaponShotFiredEvent>(OnSubWeaponShot);
                _ctx.Events.Unsubscribe<CardPlayedEvent>(OnCardPlayed);
                _ctx.Events.Unsubscribe<SpadeBombEvent>(OnSpadeBomb);
                _ctx.Events.Unsubscribe<HeartBlastEvent>(OnHeartBlast);
                _ctx.Events.Unsubscribe<ShieldBlockedEvent>(OnShieldBlocked);
                _ctx.Events.Unsubscribe<ShurikenRecalledEvent>(OnShurikenRecalled);
                _ctx.Events.Unsubscribe<ShurikenChaseEvent>(OnShurikenChase);
                _ctx.Events.Unsubscribe<ShurikenStabEvent>(OnShurikenStab);
                _ctx.Events.Unsubscribe<HourglassResetEvent>(OnHourglassReset);
                _ctx.Events.Unsubscribe<WasdStrikeEvent>(OnWasdStrike);
                _ctx.Events.Unsubscribe<StapledEvent>(OnStapled);
                _ctx.Events.Unsubscribe<StapleScatterEvent>(OnStapleScatter);
                _ctx.Events.Unsubscribe<SwordDashEvent>(OnSwordDash);
                _ctx.Events.Unsubscribe<SwordDashStartedEvent>(OnSwordDashStarted);
                _ctx.Events.Unsubscribe<ShadowStrikeEvent>(OnShadowStrike);
                _ctx.Events.Unsubscribe<MagnetPoleEvent>(OnMagnetPole);
                _ctx.Events.Unsubscribe<MagnetCollideEvent>(OnMagnetCollide);
                _ctx.Events.Unsubscribe<CursorStrikeEvent>(OnCursorStrike);
                _ctx = null;
            }
            for (int i = 0; i < _fx.Count; i++) if (_fx[i].Go != null) Destroy(_fx[i].Go);
            _fx.Clear();
            _sparks = 0;
            _blasts = 0;
            foreach (KeyValuePair<int, SpriteRenderer> pair in _chests) if (pair.Value != null) Destroy(pair.Value.gameObject);
            _chests.Clear();
            _chestRanks.Clear();
            for (int i = 0; i < _openedChests.Count; i++) if (_openedChests[i].Renderer != null) Destroy(_openedChests[i].Renderer.gameObject);
            _openedChests.Clear();
            foreach (KeyValuePair<int, SpriteRenderer> pair in _healthPacks) if (pair.Value != null) Destroy(pair.Value.gameObject);
            _healthPacks.Clear();
            SetCount(_puddles, 0, null, 0);
            SetCount(_pools, 0, null, 0);
            SetCount(_drones, 0, null, 0);
            SetCount(_anchors, 0, null, 0);
            SetCount(_stars, 0, null, 0);
            SetCount(_groundSpears, 0, null, 0);
            SetCount(_locks, 0, null, 0);
            if (_orbitRing != null) _orbitRing.enabled = false;
            SetCount(_rifts, 0, null, 0);
            SetLineCount(_trails, 0);
            if (_cursorLine != null) _cursorLine.positionCount = 0;
            if (_handLabel != null) _handLabel.text = "";
            _handText = null;
            ClearHandCards();
        }

        private void OnDestroy()
        {
            Unbind();
            if (_circleTex != null) Destroy(_circleTex);
            if (_squareTex != null) Destroy(_squareTex);
            if (_eyeTex != null) Destroy(_eyeTex);
        }

        // ---------------- 每帧同步 ----------------

        private void LateUpdate()
        {
            if (_ctx != null)
            {
                AdvanceRecoilClock();
                SyncPuddles();
                SyncPools();
                SyncChests();
                SyncHealthPacks();
                SyncSubWeapon();
                SyncFields();
                SyncHand();
            }
            TickFx();
        }

        private void SyncPuddles()
        {
            IReadOnlyList<WaterMark> list = _ctx.Weapons.Puddles;
            Sprite[] frames = PreparedEffectArt.Load("WaterRing");
            Sprite art = frames.Length > 0 ? frames[0] : Circle();
            SetCount(_puddles, list.Count, "Puddle", ViewMath.ShadowOrder - 2, art);
            Color c = Color.white;
            c.a = Mathf.Clamp01(Effects.WaterPuddleOpacity);
            for (int i = 0; i < list.Count; i++)
            {
                SpriteRenderer r = _puddles[i];
                r.sprite = art;
                r.transform.position = ViewMath.ToWorld(list[i].Position);
                float scale = list[i].Radius * 2f / Mathf.Max(.01f, art.bounds.size.x);
                r.transform.localScale = new Vector3(scale, scale, 1f);
                r.color = c;
            }
        }

        private void SyncPools()
        {
            IReadOnlyList<PoisonPool> list = _ctx.Monsters.Pools;
            EffectPlaybackConfig config = Effects.PoisonPool;
            Sprite[] frames = PreparedEffectArt.Load("PoisonPool");
            if (frames.Length == 0) { SetCount(_pools, 0, null, 0); return; }
            SetCount(_pools, list.Count, "PoisonPool", ViewMath.ShadowOrder - 3,
                frames[0]);
            for (int i = 0; i < list.Count; i++)
            {
                PoisonPool pool = list[i];
                SpriteRenderer r = _pools[i];
                r.enabled = config.Enabled;
                // 模拟年龄随暂停、亚空间一起冻结，不依赖渲染器列表下标或现实时间。
                Sprite art = frames[PoisonPoolFootprint.FrameIndex(pool, config, frames.Length)];
                r.sprite = art;
                r.transform.position = ViewMath.ToWorld(pool.Position);
                float scale = PoisonPoolFootprint.WorldWidth(pool, config) /
                    Mathf.Max(.01f, art.bounds.size.x);
                r.transform.localScale = new Vector3(scale, scale, 1f);
                float fadeTime = _ctx.Config.Horde.PoolFadeTime;
                float alpha = Mathf.Clamp01(config.Opacity) *
                    (fadeTime > 0f ? Mathf.Clamp01(pool.TimeLeft / fadeTime) : 1f);
                r.color = new Color(1f, 1f, 1f, alpha);
            }
        }

        // ---------------- 宝箱（12/01：美术「宝箱.png」，Resources/Chest） ----------------
        // chest_{gold|silver|dark}_{0 关 / 1 半开 / 2 全开}：Boss 掉金箱、精英掉银箱、其它等级暗箱。
        // 贴图 PPU = 图宽（宽 = 1 单位）、锚点在箱底中心；倾斜相机时和玩家 / 怪物一样立起来。
        // 玩家走近时箱盖先半开、再全开（只是表现，真正打开还是 ExperienceSystem 贴上去才开）；
        // 打开后保持全开、放大淡出（按现实时间，三选一暂停时也会播完）。没导入贴图时退回原来的色块。

        /// <summary>宝箱在世界里的宽度（单位）：金 / 银 / 暗。</summary>
        private const float ChestGoldWidth = 1.2f;
        private const float ChestSilverWidth = 0.95f;
        private const float ChestDarkWidth = 0.8f;
        /// <summary>玩家离宝箱多近时箱盖半开 / 全开。</summary>
        private const float ChestPeekRange = 2.6f;
        private const float ChestOpenRange = 1.7f;
        /// <summary>打开后放大淡出的时长（现实时间）。</summary>
        private const float ChestVanishTime = 0.45f;

        private struct OpenedChest
        {
            public SpriteRenderer Renderer;
            public float Start;
            public float Width;
            public Vec2 Position;
        }

        private static readonly Dictionary<string, Sprite> ChestSprites = new Dictionary<string, Sprite>();

        private static string ChestTier(int rank) { return rank >= 2 ? "gold" : rank == 1 ? "silver" : "dark"; }

        private static float ChestWidth(int rank) { return rank >= 2 ? ChestGoldWidth : rank == 1 ? ChestSilverWidth : ChestDarkWidth; }

        private static Sprite ChestSprite(int rank, int frame)
        {
            string key = "Chest/chest_" + ChestTier(rank) + "_" + frame;
            Sprite s;
            if (ChestSprites.TryGetValue(key, out s)) return s;
            s = Resources.Load<Sprite>(key);
            ChestSprites[key] = s;
            return s;
        }

        /// <summary>摆宝箱：底边中心在地面上的位置；倾斜相机时立起来（和 StandUpSprite 同一套姿态）。</summary>
        private static void PlaceChest(SpriteRenderer r, Vec2 position, float width)
        {
            bool stand = CameraRig.Standing;
            Vector3 p = ViewMath.ToWorld(position);
            if (stand) p.z -= CameraRig.Lift;
            r.transform.position = p;
            r.transform.rotation = stand ? CameraRig.Stand : Quaternion.identity;
            r.transform.localScale = new Vector3(width, width * (stand ? CameraRig.Stretch : 1f), 1f);
            r.sortingOrder = stand ? ViewMath.MonsterOrder : ViewMath.OrbOrder + 1;
        }

        private void SyncChests()
        {
            _seen.Clear();
            IReadOnlyList<ChestEntity> list = _ctx.Experience.Chests;
            Vec2 player = _ctx.Player.State.Position;
            for (int i = 0; i < list.Count; i++)
            {
                ChestEntity chest = list[i];
                if (!chest.Alive) continue;
                _seen.Add(chest.Id);
                Sprite closed = ChestSprite(chest.Rank, 0);
                SpriteRenderer r;
                if (!_chests.TryGetValue(chest.Id, out r) || r == null)
                {
                    r = NewSprite("Chest_" + chest.Id, closed != null ? closed : Square(), ViewMath.OrbOrder + 1);
                    r.color = closed != null ? Color.white
                        : chest.Rank >= 2 ? new Color(1f, 0.35f, 0.25f, 1f) : new Color(1f, 0.82f, 0.2f, 1f);
                    _chests[chest.Id] = r;
                    _chestRanks[chest.Id] = chest.Rank;
                }
                if (closed == null)
                {
                    // 没导入贴图：原来的色块
                    float bob = Mathf.Sin(Time.time * 4f + chest.Id) * 0.06f;
                    r.transform.position = ViewMath.ToWorld(chest.Position) + new Vector3(0f, bob, 0f);
                    float size = chest.Rank >= 2 ? 0.75f : 0.55f;
                    r.transform.localScale = new Vector3(size, size * 0.8f, 1f);
                    continue;
                }
                float dx = chest.Position.X - player.X, dy = chest.Position.Y - player.Y;
                float d = Mathf.Sqrt(dx * dx + dy * dy);
                int frame = d < ChestOpenRange ? 2 : d < ChestPeekRange ? 1 : 0;
                Sprite s = ChestSprite(chest.Rank, frame);
                r.sprite = s != null ? s : closed;
                PlaceChest(r, chest.Position, ChestWidth(chest.Rank));
            }
            _stale.Clear();
            foreach (KeyValuePair<int, SpriteRenderer> pair in _chests) if (!_seen.Contains(pair.Key)) _stale.Add(pair.Key);
            for (int i = 0; i < _stale.Count; i++)
            {
                int id = _stale[i];
                SpriteRenderer r = _chests[id];
                int rank;
                if (!_chestRanks.TryGetValue(id, out rank)) rank = 1;
                Sprite open = ChestSprite(rank, 2);
                if (r != null)
                {
                    if (open != null)
                    {
                        // 打开：保持全开，放大淡出（现实时间）
                        r.sprite = open;
                        Vector3 p = r.transform.position;
                        _openedChests.Add(new OpenedChest { Renderer = r, Start = Time.unscaledTime, Width = ChestWidth(rank), Position = new Vec2(p.x, p.y) });
                    }
                    else
                    {
                        // 打开：放大淡出
                        AddFx(r.gameObject, r, null, 0.35f, false, r.color, r.transform.localScale.x, r.transform.localScale.x * 2f);
                    }
                }
                _chests.Remove(id);
                _chestRanks.Remove(id);
            }

            for (int i = _openedChests.Count - 1; i >= 0; i--)
            {
                OpenedChest c = _openedChests[i];
                float k = (Time.unscaledTime - c.Start) / ChestVanishTime;
                if (c.Renderer == null || k >= 1f)
                {
                    if (c.Renderer != null) Destroy(c.Renderer.gameObject);
                    _openedChests.RemoveAt(i);
                    continue;
                }
                PlaceChest(c.Renderer, c.Position, c.Width * (1f + 0.2f * k));
                c.Renderer.color = new Color(1f, 1f, 1f, 1f - k * k);
            }
        }

        /// <summary>血包：白色医药袋 + 红色十字，与金色宝箱和经验球明显区分。</summary>
        private void SyncHealthPacks()
        {
            _seen.Clear();
            IReadOnlyList<HealthPackEntity> list = _ctx.Experience.HealthPacks;
            for (int i = 0; i < list.Count; i++)
            {
                HealthPackEntity pack = list[i];
                if (!pack.Alive) continue;
                _seen.Add(pack.Id);
                SpriteRenderer body;
                if (!_healthPacks.TryGetValue(pack.Id, out body) || body == null)
                {
                    body = NewSprite("HealthPack_" + pack.Id, Square(), ViewMath.OrbOrder + 2);
                    body.color = new Color(1f, 0.98f, 0.93f, 1f);
                    SpriteRenderer horizontal = NewSprite("MedicalCrossHorizontal", Square(), ViewMath.OrbOrder + 3);
                    horizontal.transform.SetParent(body.transform, false);
                    horizontal.transform.localPosition = new Vector3(0f, 0f, -0.01f);
                    horizontal.transform.localScale = new Vector3(0.62f, 0.22f, 1f);
                    horizontal.color = new Color(0.85f, 0.08f, 0.12f, 1f);
                    SpriteRenderer vertical = NewSprite("MedicalCrossVertical", Square(), ViewMath.OrbOrder + 3);
                    vertical.transform.SetParent(body.transform, false);
                    vertical.transform.localPosition = new Vector3(0f, 0f, -0.01f);
                    vertical.transform.localScale = new Vector3(0.22f, 0.62f, 1f);
                    vertical.color = horizontal.color;
                    SubspaceView.KeepColor(body.gameObject);
                    _healthPacks[pack.Id] = body;
                }
                float bob = Mathf.Sin(Time.unscaledTime * 3f + pack.Id) * 0.05f;
                body.transform.position = ViewMath.ToWorld(pack.Position) + new Vector3(0f, bob, 0f);
                float size = pack.Rank >= 2 ? 0.8f : 0.62f;
                body.transform.localScale = new Vector3(size, size, 1f);
            }
            _stale.Clear();
            foreach (KeyValuePair<int, SpriteRenderer> pair in _healthPacks)
                if (!_seen.Contains(pair.Key)) _stale.Add(pair.Key);
            for (int i = 0; i < _stale.Count; i++)
            {
                SpriteRenderer body = _healthPacks[_stale[i]];
                if (body != null) Destroy(body.gameObject);
                _healthPacks.Remove(_stale[i]);
            }
        }

        // ---------------- 跟随玩家的物件（12/02） ----------------

        private Vec2 _followAnchor;
        private bool _followAnchored;

        /// <summary>
        /// 亚空间里模拟层暂停 tick（SessionSystem 只在常态空间 Tick 主 / 副武器），玩家却按现实时间移动，
        /// 于是浮游炮、环绕手里剑会留在原地。这里用「玩家相对进入亚空间时的位移」做纯表现补偿。
        /// </summary>
        private Vec2 FollowOffset()
        {
            if (_ctx == null || !_ctx.Player.State.InSubspace) { _followAnchored = false; return Vec2.Zero; }
            Vec2 p = _ctx.Player.State.Position;
            if (!_followAnchored) { _followAnchor = p; _followAnchored = true; return Vec2.Zero; }
            return p - _followAnchor;
        }

        /// <summary>跟随物件排在主角下面：倾斜时主角在 SortingGroup 里（组顺序 = MonsterOrder），所以再低一格。</summary>
        private static int FollowerOrder()
        {
            return CameraRig.DepthSort ? ViewMath.MonsterOrder - 1 : ViewMath.PlayerOrder - 1;
        }

        /// <summary>浮游炮（环绕的小圆点）与空间锚的锚点（菱形，最新的更亮）。</summary>
        private void SyncSubWeapon()
        {
            IReadOnlyList<Vec2> sats = _ctx.SubWeapons.Satellites;
            Vec2 follow = FollowOffset();
            int followerOrder = FollowerOrder();
            SetCount(_drones, sats.Count, "Drone", followerOrder);
            Color dc = ViewMath.SubWeaponColor(SubWeaponKind.Drones);
            for (int i = 0; i < sats.Count; i++)
            {
                _drones[i].transform.position = ViewMath.ToWorld(sats[i] + follow);
                ApplyDroneRecoil(_drones[i], i);
                _drones[i].transform.localScale = Vector3.one * 0.28f;
                _drones[i].color = dc;
                _drones[i].sortingOrder = followerOrder;
            }

            IReadOnlyList<Vec2> anchors = _ctx.SubWeapons.Anchors;
            bool blackHole = _ctx.SubWeapons.Kind == SubWeaponKind.GravityWell || _ctx.SubWeapons.Kind == SubWeaponKind.Magnet;
            SetCount(_anchors, anchors.Count, "Anchor", ViewMath.ShadowOrder - 1, blackHole ? Circle() : Square());
            // 空间锚的锚点 / 强磁铁的正极（颜色跟着当前副武器）
            Color ac = ViewMath.SubWeaponColor(_ctx.SubWeapons.Kind == SubWeaponKind.Magnet ? SubWeaponKind.Magnet : SubWeaponKind.SpaceAnchor);
            for (int i = 0; i < anchors.Count; i++)
            {
                SpriteRenderer r = _anchors[i];
                r.transform.position = ViewMath.ToWorld(anchors[i]);
                r.sprite = blackHole ? Circle() : Square();
                r.transform.rotation = Quaternion.Euler(0f, 0f, 45f + Time.time * 40f);
                r.transform.localScale = blackHole
                    ? new Vector3(_ctx.Config.Arsenal.Gravity.Radius * 2f, _ctx.Config.Arsenal.Gravity.Radius * 2f, 1f)
                    : Vector3.one * 0.45f;
                Color c = ac;
                c.a = i == anchors.Count - 1 ? 0.9f : 0.45f;
                r.color = blackHole ? new Color(0.035f, 0.015f, 0.075f, 0.85f) : c;
            }
        }

        /// <summary>手里剑（12/01 起是美术贴图，没导入时是旋转的小方块）、插在地上的长矛（贴图，没导入时是线段）、梅花裂隙（随剩余时间变淡的圆）、剑痕（线段）、光标轨迹（折线）。</summary>
        private void SyncFields()
        {
            IReadOnlyList<WeaponField> fields = _ctx.Weapons.Fields;
            int stars = 0, rifts = 0, trails = 0, locks = 0, orbiting = 0, groundSpears = 0, sharkTrails = 0;
            Sprite starArt = WeaponArt.Shuriken;
            Sprite spearArt = WeaponArt.Spear;
            Sprite[] sharkFrames = PreparedEffectArt.Load("SharkArm", true);
            Sprite sharkMarkArt = sharkFrames.Length > 0 ? sharkFrames[0] : null;
            float guard = 0f;
            for (int i = 0; i < fields.Count; i++)
            {
                WeaponFieldKind k = fields[i].Kind;
                if (k == WeaponFieldKind.Rift) rifts++;
                else if (k == WeaponFieldKind.SwordTrail && sharkMarkArt != null) sharkTrails++;
                else if (k == WeaponFieldKind.GroundSpear && spearArt != null) groundSpears++;
                else if (k == WeaponFieldKind.SwordTrail || k == WeaponFieldKind.GroundSpear) trails++;
                else
                {
                    stars++;
                    if (k == WeaponFieldKind.Shuriken && (fields[i].End - fields[i].Position).SqrMagnitude > 0.0001f) locks++;
                    if (k == WeaponFieldKind.OrbitShuriken) { orbiting++; guard = fields[i].Radius; }
                }
            }
            Vec2 follow = FollowOffset();
            int followerOrder = FollowerOrder();
            SetCount(_stars, stars, "Shuriken", followerOrder, starArt != null ? starArt : Square());
            SetCount(_groundSpears, groundSpears, "GroundSpear", ViewMath.ShadowOrder + 2, spearArt);
            SetCount(_locks, locks, "ShurikenLock", ViewMath.VfxOrder + 2, Square());
            SyncOrbitRing(orbiting, guard);
            int li = 0;
            SetCount(_rifts, rifts, "Rift", ViewMath.ShadowOrder - 2, Eye());
            SetLineCount(_trails, trails);
            SetCount(_sharkTrailMarks, sharkTrails, "SharkTrailMark", ViewMath.ShadowOrder - 1, sharkMarkArt);
            int si = 0, ri = 0, ti = 0, gi = 0, shi = 0;
            Color sc = ViewMath.WeaponColor(WeaponKind.Shuriken);
            Color rc = new Color(0.45f, 0.95f, 0.55f, 1f);
            Color tc = ViewMath.WeaponColor(WeaponKind.Sword);
            for (int i = 0; i < fields.Count; i++)
            {
                WeaponField f = fields[i];
                if (f.Kind == WeaponFieldKind.Rift)
                {
                    SpriteRenderer r = _rifts[ri++];
                    r.transform.position = ViewMath.ToWorld(f.Position);
                    float aspect = Mathf.Max(0.01f, _ctx.Config.Arsenal.Poker.ClubAspectRatio);
                    r.transform.localScale = new Vector3(f.Radius * 2f, f.Radius * 2f * aspect, 1f);
                    r.color = new Color(1f, 1f, 1f, 0.75f + 0.25f * f.Life);
                }
                else if (f.Kind == WeaponFieldKind.GroundSpear && spearArt != null)
                {
                    // 12/01：插在地上的长矛（怪物死亡处）换成美术贴图：矛尖扎在 Position，矛杆斜向 End 那边
                    SpriteRenderer r = _groundSpears[gi++];
                    Vector3 tip = ViewMath.ToWorld(f.Position);
                    Vector3 d = ViewMath.ToWorld(f.End) - tip;
                    d.z = 0f;
                    if (d.sqrMagnitude < 0.0001f) d = Vector3.up;
                    d.Normalize();
                    r.sprite = spearArt;
                    r.transform.position = tip + d * (GroundSpearLength * 0.5f);
                    r.transform.rotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(-d.y, -d.x) * Mathf.Rad2Deg);
                    r.transform.localScale = new Vector3(GroundSpearLength, GroundSpearLength, 1f);
                    r.color = Color.white;
                }
                else if (f.Kind == WeaponFieldKind.SwordTrail && sharkMarkArt != null)
                {
                    SpriteRenderer r = _sharkTrailMarks[shi++];
                    Vec2 direction = f.End - f.Position;
                    float length = direction.Magnitude;
                    r.enabled = length > .0001f;
                    r.sprite = sharkMarkArt;
                    r.transform.position = ViewMath.ToWorld((f.Position + f.End) * .5f);
                    r.transform.rotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(direction.Y, direction.X) * Mathf.Rad2Deg + 180f);
                    r.transform.localScale = new Vector3(length / sharkMarkArt.bounds.size.x,
                        f.Radius * 2f / sharkMarkArt.bounds.size.y, 1f);
                    r.color = new Color(1f, 1f, 1f, Mathf.Clamp01(Effects.SharkTrailOpacity));
                }
                else if (f.Kind == WeaponFieldKind.SwordTrail || f.Kind == WeaponFieldKind.GroundSpear)
                {
                    LineRenderer l = _trails[ti++];
                    l.positionCount = 2;
                    l.SetPosition(0, ViewMath.ToWorld(f.Position));
                    l.SetPosition(1, ViewMath.ToWorld(f.End));
                    l.startWidth = l.endWidth = Mathf.Max(0.05f, f.Radius * 0.6f);
                    Color fieldColor = f.Kind == WeaponFieldKind.GroundSpear ? ViewMath.WeaponColor(WeaponKind.Spear) : tc;
                    l.startColor = l.endColor = new Color(fieldColor.r, fieldColor.g, fieldColor.b, f.Kind == WeaponFieldKind.GroundSpear ? .9f : .35f);
                }
                else
                {
                    SpriteRenderer r = _stars[si++];
                    // 环绕中的手里剑在亚空间里跟着玩家走（模拟层暂停 tick 时它不会自己更新位置）
                    Vec2 starPos = f.Kind == WeaponFieldKind.OrbitShuriken ? f.Position + follow : f.Position;
                    r.transform.position = ViewMath.ToWorld(starPos);
                    r.sortingOrder = followerOrder;
                    r.transform.rotation = Quaternion.Euler(0f, 0f, Time.time * 720f + i * 17f);
                    bool orbit = f.Kind == WeaponFieldKind.OrbitShuriken;
                    if (starArt != null)
                    {
                        // 12/01 美术贴图：不再染武器色；在外追踪的手里剑追踪计数越满越偏青亮（Life = 计数 / 上限）
                        r.sprite = starArt;
                        r.transform.localScale = Vector3.one * (orbit ? ShurikenOrbitSize : ShurikenThrownSize);
                        r.color = orbit ? Color.white : Color.Lerp(Color.white, ShurikenGlow, f.Life * 0.6f);
                    }
                    else
                    {
                        r.transform.localScale = Vector3.one * (orbit ? 0.3f : 0.36f);
                        // 在外追踪的手里剑：追踪计数越满越亮（Life = 计数 / 上限）
                        r.color = orbit ? Color.Lerp(sc, Color.white, 0.4f) : Color.Lerp(sc, ShurikenGlow, f.Life);
                    }
                    if (f.Kind == WeaponFieldKind.Shuriken && (f.End - f.Position).SqrMagnitude > 0.0001f && li < _locks.Count)
                    {
                        // SJ-04 追踪锁定标识：小方块转 45° 当准星，轻微闪烁
                        SpriteRenderer lockOn = _locks[li++];
                        lockOn.transform.position = ViewMath.ToWorld(f.End);
                        lockOn.transform.rotation = Quaternion.Euler(0f, 0f, 45f);
                        lockOn.transform.localScale = Vector3.one * 0.16f;
                        float blink = 0.55f + 0.45f * Mathf.Abs(Mathf.Sin(Time.time * 10f + i));
                        lockOn.color = new Color(ShurikenGlow.r, ShurikenGlow.g, ShurikenGlow.b, blink);
                    }
                }
            }

            // 光标：正在绘制的选区边界（虚线感：首尾不闭合，打击时才闭合）
            IReadOnlyList<Vec2> trail = _ctx.SubWeapons.Trail;
            if (trail.Count >= 2 || _cursorLine != null)
            {
                if (_cursorLine == null)
                {
                    _cursorLine = NewLine("CursorTrail", 0.07f, ViewMath.SubWeaponColor(SubWeaponKind.Cursor), false);
                    _cursorLine.sortingOrder = ViewMath.ShadowOrder - 1;
                }
                int n = trail.Count >= 2 ? trail.Count + 1 : 0;
                _cursorLine.positionCount = n;
                for (int i = 0; i < trail.Count && n > 0; i++) _cursorLine.SetPosition(i, ViewMath.ToWorld(trail[i]));
                if (n > 0) _cursorLine.SetPosition(trail.Count, ViewMath.ToWorld(trail[0]));
                Color cc = ViewMath.SubWeaponColor(SubWeaponKind.Cursor);
                cc.a = 0.55f + 0.25f * Mathf.Sin(Time.unscaledTime * 6f);
                _cursorLine.startColor = _cursorLine.endColor = cc;
            }
        }

        // ---------------- 扑克牌：头顶手牌（11/29 绘本纸片牌面） ----------------

        /// <summary>头顶手牌里的一张牌。</summary>
        private sealed class CardView
        {
            public SpriteRenderer Renderer;
            public PlayingCard Card;
            public float Born;
            public float Leave = -1f;
            public Vector3 LeaveFrom;
            public Quaternion LeaveRot;
        }

        /// <summary>牌在世界里的高度（单位）。</summary>
        private const float CardHeight = 0.92f;
        /// <summary>手牌中心离地面的高度（沿立起方向）。</summary>
        private float HandLift { get { return Mathf.Max(0f, _ctx.Config.Arsenal.Poker.HandLift); } }
        /// <summary>相邻两张牌的间距 / 每张往外多转的角度。</summary>
        private const float CardStep = 0.48f;
        private const float CardFan = 6f;
        /// <summary>抽牌翻面 / 出牌飞走的时长（现实时间）。</summary>
        private const float CardFlipTime = 0.24f;
        private const float CardLeaveTime = 0.28f;

        private readonly List<CardView> _handCards = new List<CardView>();
        private readonly List<CardView> _leavingCards = new List<CardView>();
        private static readonly Dictionary<string, Sprite> CardSprites = new Dictionary<string, Sprite>();

        /// <summary>牌面贴图 Resources/Poker/：H/S/D/C + 两位点数（H01 … C13），J14 小王、J15 大王，back 牌背。没导入时返回 null。</summary>
        private static Sprite CardSprite(string key)
        {
            Sprite s;
            if (CardSprites.TryGetValue(key, out s)) return s;
            s = Resources.Load<Sprite>("Poker/" + key);
            CardSprites[key] = s;
            return s;
        }

        private static string CardKey(PlayingCard c)
        {
            if (c.IsJoker) return c.Rank == PlayingCard.BigJoker ? "J15" : "J14";
            string suit = c.Suit == CardSuit.Heart ? "H" : c.Suit == CardSuit.Spade ? "S" : c.Suit == CardSuit.Diamond ? "D" : "C";
            return suit + c.Rank.ToString("00");
        }

        private static bool SameCard(PlayingCard a, PlayingCard b) { return a.Rank == b.Rank && a.Suit == b.Suit; }

        /// <summary>
        /// 扑克牌：头顶一排纸片牌，扇形展开。抽到新牌时从牌背翻到牌面（Turn！），打出 / 清空时往上飘走淡出。
        /// 没导入牌面贴图时退回原来的文字显示。
        /// </summary>
        private void SyncHand()
        {
            if (_ctx.Weapons.Current != WeaponKind.Poker)
            {
                ClearHandCards();
                if (_handLabel != null) _handLabel.text = "";
                _handText = null;
                return;
            }
            if (CardSprite("back") == null)
            {
                SyncHandText();
                return;
            }
            IReadOnlyList<PlayingCard> hand = _ctx.Weapons.Hand;
            float now = Time.unscaledTime;

            // 对齐：同位置同一张牌保留，不同的旧牌飞走、换一张新的（抽牌是往末尾加，所以前面的都会保留）
            int keep = 0;
            while (keep < hand.Count && keep < _handCards.Count && SameCard(_handCards[keep].Card, hand[keep])) keep++;
            for (int i = _handCards.Count - 1; i >= keep; i--)
            {
                StartLeave(_handCards[i], now);
                _handCards.RemoveAt(i);
            }
            for (int i = keep; i < hand.Count; i++) _handCards.Add(NewCard(hand[i], now));

            if (_handCards.Count > 0)
            {
                Vector3 anchor = CameraRig.Above(ViewMath.ToWorld(_ctx.Player.State.Position), HandLift);
                Quaternion up = CameraRig.Upright;
                int n = _handCards.Count;
                float bob = Mathf.Sin(now * 2.4f) * 0.025f;
                for (int i = 0; i < n; i++)
                {
                    CardView v = _handCards[i];
                    float t = i - (n - 1) * 0.5f;
                    float k = Mathf.Clamp01((now - v.Born) / CardFlipTime);
                    // 翻面：前半段是牌背、横向缩到 0，后半段换成牌面再展开；同时从下面一点弹上来
                    v.Renderer.sprite = k < 0.5f ? CardSprite("back") : CardSprite(CardKey(v.Card));
                    float sx = Mathf.Max(0.02f, Mathf.Abs(Mathf.Cos(k * Mathf.PI)));
                    float pop = 1f + 0.12f * Mathf.Sin(k * Mathf.PI);
                    float scale = CardScale(v.Renderer.sprite) * pop;
                    v.Renderer.transform.localScale = new Vector3(scale * sx, scale, 1f);
                    Vector3 local = new Vector3(t * CardStep, -Mathf.Abs(t) * 0.07f + bob - (1f - k) * 0.2f, 0f);
                    v.Renderer.transform.position = anchor + up * local;
                    v.Renderer.transform.rotation = up * Quaternion.Euler(0f, 0f, -t * CardFan);
                    v.Renderer.sortingOrder = ViewMath.VfxOrder + 5 + i;
                    v.Renderer.color = Color.white;
                }
            }

            // 飞走的牌：往上飘、放大一点、淡出
            for (int i = _leavingCards.Count - 1; i >= 0; i--)
            {
                CardView v = _leavingCards[i];
                float k = (now - v.Leave) / CardLeaveTime;
                if (k >= 1f || v.Renderer == null)
                {
                    if (v.Renderer != null) Destroy(v.Renderer.gameObject);
                    _leavingCards.RemoveAt(i);
                    continue;
                }
                float scale = CardScale(v.Renderer.sprite) * (1f + 0.25f * k);
                v.Renderer.transform.localScale = new Vector3(scale, scale, 1f);
                v.Renderer.transform.position = v.LeaveFrom + v.LeaveRot * new Vector3(0f, 0.5f * k, 0f);
                v.Renderer.color = new Color(1f, 1f, 1f, 1f - k * k);
            }
        }

        private CardView NewCard(PlayingCard card, float now)
        {
            var go = new GameObject("PokerCard");
            go.transform.SetParent(_root != null ? _root : transform, false);
            var r = go.AddComponent<SpriteRenderer>();
            if (_material != null) r.sharedMaterial = _material;
            r.sprite = CardSprite("back");
            return new CardView { Renderer = r, Card = card, Born = now };
        }

        private void StartLeave(CardView v, float now)
        {
            if (v.Renderer == null) return;
            v.Leave = now;
            v.LeaveFrom = v.Renderer.transform.position;
            v.LeaveRot = CameraRig.Upright;
            if (now - v.Born < CardFlipTime) v.Renderer.sprite = CardSprite(CardKey(v.Card)); // 还没翻完就打出：直接显示牌面
            _leavingCards.Add(v);
        }

        private static float CardScale(Sprite s)
        {
            float h = s != null ? s.bounds.size.y : 1f;
            return h > 0.0001f ? CardHeight / h : 1f;
        }

        private void ClearHandCards()
        {
            for (int i = 0; i < _handCards.Count; i++) if (_handCards[i].Renderer != null) Destroy(_handCards[i].Renderer.gameObject);
            for (int i = 0; i < _leavingCards.Count; i++) if (_leavingCards[i].Renderer != null) Destroy(_leavingCards[i].Renderer.gameObject);
            _handCards.Clear();
            _leavingCards.Clear();
        }

        /// <summary>扑克牌（旧版文字显示，牌面贴图没导入时用）：头顶显示手牌（红桃 / 方片红色，黑桃 / 梅花深色，大小王金色）。</summary>
        private void SyncHandText()
        {
            IReadOnlyList<PlayingCard> hand = _ctx.Weapons.Hand;
            string text = "";
            for (int i = 0; i < hand.Count; i++)
            {
                PlayingCard c = hand[i];
                string color = c.IsJoker ? "#FFD34A" : (c.Suit == CardSuit.Heart || c.Suit == CardSuit.Diamond) ? "#FF5A6E" : "#E8E8F0";
                text += (i > 0 ? " " : "") + "<color=" + color + ">" + c.Label + "</color>";
            }
            if (text.Length == 0 && _handLabel == null) return;
            if (_handLabel == null)
            {
                Font font = UIFont.Chinese;
                if (font == null) return;
                var go = new GameObject("PokerHand");
                go.transform.SetParent(_root != null ? _root : transform, false);
                _handLabel = go.AddComponent<TextMesh>();
                _handLabel.font = font;
                _handLabel.fontSize = 48;
                _handLabel.characterSize = 0.06f;
                _handLabel.anchor = TextAnchor.MiddleCenter;
                _handLabel.alignment = TextAlignment.Center;
                _handLabel.richText = true;
                var mr = go.GetComponent<MeshRenderer>();
                mr.sharedMaterial = font.material;
                mr.sortingOrder = ViewMath.VfxOrder + 5;
            }
            if (text != _handText)
            {
                _handText = text;
                _handLabel.text = text;
            }
            _handLabel.transform.position = CameraRig.Above(ViewMath.ToWorld(_ctx.Player.State.Position), HandLift);
            _handLabel.transform.rotation = CameraRig.Upright; // 倾斜相机时面向镜头
        }

        private void SetLineCount(List<LineRenderer> list, int count)
        {
            while (list.Count > count)
            {
                int last = list.Count - 1;
                if (list[last] != null) Destroy(list[last].gameObject);
                list.RemoveAt(last);
            }
            while (list.Count < count)
            {
                LineRenderer l = NewLine("SwordTrail_" + list.Count, 0.2f, Color.white, false);
                l.sortingOrder = ViewMath.ShadowOrder - 1;
                list.Add(l);
            }
        }

        private void SetCount(List<SpriteRenderer> list, int count, string name, int order)
        {
            SetCount(list, count, name, order, null);
        }

        private void SetCount(List<SpriteRenderer> list, int count, string name, int order, Sprite sprite)
        {
            while (list.Count > count)
            {
                int last = list.Count - 1;
                if (list[last] != null) Destroy(list[last].gameObject);
                list.RemoveAt(last);
            }
            while (list.Count < count) list.Add(NewSprite(name + "_" + list.Count, sprite != null ? sprite : Circle(), order));
        }

        // ---------------- 事件特效 ----------------

        private void OnBladeWave(BladeWaveFiredEvent evt)
        {
            // 和伤害判定完全同一个形状：以玩家为圆心、半径 Inner–Outer 的弧形带（线宽 = 带厚，画在带的中线上）
            Color c = ViewMath.WeaponColor(WeaponKind.Blade);
            c.a = 0.75f;
            float inner = evt.Inner;
            float outer = Mathf.Max(evt.Outer, inner + 0.05f);
            LineRenderer line = NewLine("BladeWave", outer - inner, c, false);
            line.numCapVertices = 0; // 圆头会让弧比判定范围长出一截
            int segments = Mathf.Clamp(Mathf.CeilToInt(evt.HalfAngle * 2f * Mathf.Rad2Deg / 4f), 6, 90);
            line.positionCount = segments + 1;
            float baseAngle = Mathf.Atan2(evt.Direction.Y, evt.Direction.X);
            Vector3 origin = ViewMath.ToWorld(evt.Origin);
            float mid = (inner + outer) * 0.5f;
            for (int i = 0; i <= segments; i++)
            {
                float a = baseAngle - evt.HalfAngle + 2f * evt.HalfAngle * i / segments;
                line.SetPosition(i, origin + new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f) * mid);
            }
            AddFx(line.gameObject, null, line, 0.2f, false, c, 1f, 1f);
        }

        private void OnFountain(FountainBurstEvent evt)
        {
            if (TryWaterBurst(evt)) return;
            SpriteRenderer r = NewSprite("Fountain", Circle(), ViewMath.VfxOrder);
            r.transform.position = ViewMath.ToWorld(evt.Position);
            SubspaceView.KeepColor(r.gameObject);
            Color c = new Color(0.45f, 0.9f, 1f, 0.85f);
            r.color = c;
            AddFx(r.gameObject, r, null, 0.55f, true, c, evt.Radius * 0.6f, evt.Radius * 2.2f);
        }

        /// <summary>闪电传染的表现节奏（现实秒）：第 n 轮引爆在 2n × 步长出现，它打死的怪发出的传染闪电在 (2n + 1) × 步长出现。</summary>
        private const float LightningGenStep = 0.1f;
        private const float LightningMaxDelay = 0.8f;

        private static float LightningDelay(int slot)
        {
            return Mathf.Min(LightningMaxDelay, Mathf.Max(0, slot) * LightningGenStep);
        }

        /// <summary>
        /// 闪电（11/27）：沿命中顺序画一条锯齿折线。
        /// 11/29 强调传染：传染闪电更粗、偏金白、停留更久，并在发出点（被炸死的怪）炸开一圈电弧；
        /// 按轮错开出场（引爆 → 传染闪电 → 下一轮引爆…），亚空间里保持彩色。
        /// </summary>
        private void OnLightningChained(LightningChainedEvent evt)
        {
            if (evt.Points == null || evt.Points.Length < 2) return;
            Color c = ViewMath.WeaponColor(WeaponKind.Lightning);
            float delay = 0f;
            if (evt.Infection)
            {
                c = Color.Lerp(c, new Color(1f, 0.95f, 0.6f, 1f), 0.65f);
                delay = LightningDelay(evt.Generation * 2 + 1);

                // 发出点：一圈快速扩散的电弧，标出「这只怪死了，闪电从这里传出去」
                SpriteRenderer ring = NewSprite("LightningInfect", Circle(), ViewMath.VfxOrder + 2);
                ring.transform.position = ViewMath.ToWorld(evt.Points[0]);
                SubspaceView.KeepColor(ring.gameObject);
                Color rc = c;
                rc.a = 0.95f;
                ring.color = rc;
                AddFx(ring.gameObject, ring, null, 0.3f, true, rc, 0.3f, 1.6f).Age = -delay;
            }
            const int Kinks = 3; // 每一段中间插几个折点
            LineRenderer line = NewLine("Lightning", evt.Infection ? 0.22f : 0.09f, c, evt.Infection);
            line.numCapVertices = 0;
            line.positionCount = (evt.Points.Length - 1) * (Kinks + 1) + 1;
            int index = 0;
            for (int s = 0; s < evt.Points.Length - 1; s++)
            {
                Vector3 a = ViewMath.ToWorld(evt.Points[s]);
                Vector3 b = ViewMath.ToWorld(evt.Points[s + 1]);
                Vector3 dir = b - a;
                Vector3 normal = new Vector3(-dir.y, dir.x, 0f).normalized;
                float jitter = Mathf.Min(0.35f, dir.magnitude * 0.15f);
                line.SetPosition(index++, a);
                for (int k = 1; k <= Kinks; k++)
                {
                    float t = k / (float)(Kinks + 1);
                    line.SetPosition(index++, a + dir * t + normal * UnityEngine.Random.Range(-jitter, jitter));
                }
            }
            line.SetPosition(index, ViewMath.ToWorld(evt.Points[evt.Points.Length - 1]));
            Fx fx = AddFx(line.gameObject, null, line, evt.Infection ? 0.45f : 0.18f, evt.Infection, c, 1f, 1f);
            if (evt.Infection) fx.Age = -delay;
        }

        /// <summary>闪电（11/27）：雷痕引爆，层数越多圈越大；打死的更亮。</summary>
        private void OnLightningDetonated(LightningDetonatedEvent evt)
        {
            SpriteRenderer r = NewSprite("LightningBlast", Circle(), ViewMath.VfxOrder);
            r.transform.position = ViewMath.ToWorld(evt.Position);
            SubspaceView.KeepColor(r.gameObject);
            Color c = ViewMath.WeaponColor(WeaponKind.Lightning);
            c = evt.Killed ? Color.Lerp(c, Color.white, 0.6f) : c;
            c.a = 0.85f;
            r.color = c;
            float size = 0.6f + 0.15f * Mathf.Min(evt.Marks, 10);
            AddFx(r.gameObject, r, null, 0.35f, true, c, size * 0.4f, size).Age = -LightningDelay(evt.Generation * 2);
        }

        private void OnSpearRecalled(SpearRecalledEvent evt)
        {
            Color c = ViewMath.WeaponColor(WeaponKind.Spear);
            LineRenderer line = NewLine("SpearRecall", Mathf.Max(0.06f, evt.Width * 2f), c, true);
            line.positionCount = 2;
            line.SetPosition(0, ViewMath.ToWorld(evt.From));
            line.SetPosition(1, ViewMath.ToWorld(evt.To));
            AddFx(line.gameObject, null, line, 0.5f, true, c, 1f, 1f);
        }

        private void OnBladeSlashed(BladeSlashedEvent evt)
        {
            BoundsRect rect = _ctx.Bounds.Rect;
            Sprite[] slashFrames = PreparedEffectArt.Load("BladeSlash");
            if (slashFrames.Length > 0)
            {
                Sprite art = slashFrames[0];
                SpriteRenderer slash = NewSprite("BladeSlashArt", art, ViewMath.VfxOrder + 2);
                slash.transform.position = new Vector3(rect.Center.X, evt.CenterY, 0f);
                // Importer 用 border 保存主体外的上下透明留白/光晕；Simple 模式不做九宫格拉伸。
                float coreHeight = Mathf.Max(1f, art.rect.height - art.border.y - art.border.w) / art.pixelsPerUnit;
                slash.transform.localScale = new Vector3(
                    (rect.Size.X + 4f) / Mathf.Max(.01f, art.bounds.size.x),
                    evt.HalfHeight * 2f / coreHeight, 1f);
                SubspaceView.KeepColor(slash.gameObject);
                EffectPlaybackConfig config = Effects.BladeFullscreen;
                Color color = new Color(1f, 1f, 1f, Mathf.Clamp01(config.Opacity));
                slash.color = color;
                AddFx(slash.gameObject, slash, null, config.Duration, true, color, 1f, 1f);
                return;
            }
            SpriteRenderer r = NewSprite("BladeSlash", Square(), ViewMath.VfxOrder + 2);
            r.transform.position = new Vector3(rect.Center.X, evt.CenterY, 0f);
            r.transform.localScale = new Vector3(rect.Size.X + 4f, evt.HalfHeight * 2f, 1f);
            SubspaceView.KeepColor(r.gameObject);
            Color c = new Color(1f, 0.95f, 0.95f, 0.95f);
            r.color = c;
            AddFx(r.gameObject, r, null, 0.7f, true, c, 1f, 1f);

            // 恢复白模斩击带及中央细线；不播放全屏素材演出。
            LineRenderer line = NewLine("BladeSlashEdge", 0.12f, ViewMath.WeaponColor(WeaponKind.Blade), true);
            line.positionCount = 2;
            line.SetPosition(0, new Vector3(rect.Min.X - 2f, evt.CenterY, 0f));
            line.SetPosition(1, new Vector3(rect.Max.X + 2f, evt.CenterY, 0f));
            AddFx(line.gameObject, null, line, 0.9f, true, ViewMath.WeaponColor(WeaponKind.Blade), 1f, 1f);
        }

        private void OnBurstRing(BurstRingEvent evt)
        {
            LineRenderer line = NewLine("BurstRing", 0.1f, Color.white, true);
            line.loop = true;
            line.positionCount = CircleSegments;
            Vector3 center = ViewMath.ToWorld(evt.Position);
            for (int i = 0; i < CircleSegments; i++)
            {
                float a = i * Mathf.PI * 2f / CircleSegments;
                line.SetPosition(i, center + new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f) * evt.Radius);
            }
            AddFx(line.gameObject, null, line, 0.5f, true, new Color(1f, 1f, 0.6f, 1f), 1f, 1f);
        }

        private void OnLaser(LaserFiredEvent evt)
        {
            Color c = new Color(1f, 0.15f, 0.15f, 1f);
            if (evt.Yellow)
                c = new Color(_ctx.Config.Horde.EliteLaserRed, _ctx.Config.Horde.EliteLaserGreen, _ctx.Config.Horde.EliteLaserBlue, 1f);
            LineRenderer line = NewLine("SniperLaser", Mathf.Max(0.08f, evt.Width * 2f), c, false);
            if (ThreatView.Current.keepColorInSubspace) SubspaceView.KeepColor(line.gameObject, false); // 12/01：怪物弹幕在亚空间里不褪色（程序A）
            line.positionCount = 2;
            line.SetPosition(0, ViewMath.ToWorld(evt.Origin));
            line.SetPosition(1, ViewMath.ToWorld(evt.Origin + evt.Direction * evt.Range));
            AddFx(line.gameObject, null, line, 0.25f, false, c, 1f, 1f);
        }

        private void OnPalmStrike(PalmStrikeEvent evt)
        {
            Color c = ViewMath.WeaponColor(WeaponKind.Palm);
            LineRenderer line = NewLine("PalmStrike", 0.1f, c, false);
            int segments = 18;
            line.positionCount = segments + 1;
            float baseAngle = Mathf.Atan2(evt.Direction.Y, evt.Direction.X);
            Vector3 origin = ViewMath.ToWorld(evt.Origin);
            for (int i = 0; i <= segments; i++)
            {
                float a = baseAngle - evt.HalfAngle + 2f * evt.HalfAngle * i / segments;
                line.SetPosition(i, origin + new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f) * evt.Range * 0.9f);
            }
            AddFx(line.gameObject, null, line, 0.15f, false, c, 1f, 1f);
        }

        private void OnPalmSky(PalmSkyFellEvent evt)
        {
            SpriteRenderer r = NewSprite("PalmSky", Circle(), ViewMath.VfxOrder);
            r.transform.position = ViewMath.ToWorld(evt.Center);
            SubspaceView.KeepColor(r.gameObject);
            Color c = ViewMath.WeaponColor(WeaponKind.Palm);
            c.a = evt.Delay > 0f ? 0.55f : 0.75f;
            r.color = new Color(c.r, c.g, c.b, 0f);
            Fx fx = AddFx(r.gameObject, r, null, 0.6f, true, c, evt.Radius * 2.6f, evt.Radius * 2f);
            fx.Age = -evt.Delay; // 第二段延迟落下
        }


        private void OnGravityPull(GravityPulledEvent evt)
        {
            Color c = ViewMath.SubWeaponColor(SubWeaponKind.GravityWell);
            c.a = evt.Secondary ? 0.5f : 0.8f;
            SpriteRenderer r = NewSprite("GravityWell", Circle(), ViewMath.VfxOrder);
            r.transform.position = ViewMath.ToWorld(evt.Center);
            SubspaceView.KeepColor(r.gameObject);
            r.color = c;
            // 从外向内收缩 = 拉扯
            AddFx(r.gameObject, r, null, 0.7f, true, c, evt.Radius * 2f, 0.2f);
        }

        private void OnGravityBlast(GravityBlastEvent evt)
        {
            SpriteRenderer r = NewSprite("GravityBlast", Circle(), ViewMath.VfxOrder + 1);
            r.transform.position = ViewMath.ToWorld(evt.Center);
            SubspaceView.KeepColor(r.gameObject);
            Color c = new Color(0.85f, 0.7f, 1f, 0.9f);
            r.color = c;
            Fx fx = AddFx(r.gameObject, r, null, 0.45f, true, c, 0.3f, evt.Radius * 2f);
            fx.Age = -0.35f; // 等拉扯收缩完再炸
        }

        private void OnAnchorSlash(AnchorSlashedEvent evt)
        {
            Color c = ViewMath.SubWeaponColor(SubWeaponKind.SpaceAnchor);
            LineRenderer line = NewLine("AnchorSlash", Mathf.Max(0.08f, evt.Width * 2f), c, true);
            line.positionCount = 2;
            line.SetPosition(0, ViewMath.ToWorld(evt.From));
            line.SetPosition(1, ViewMath.ToWorld(evt.To));
            AddFx(line.gameObject, null, line, 0.6f, true, c, 1f, 1f);
        }

        private void OnDronesChanged(DronesChangedEvent evt)
        {
            if (evt.From == evt.To) return;
            LineRenderer line = NewLine(evt.Split ? "DronesSplit" : "DronesMerge", 0.08f, Color.white, false);
            line.loop = true;
            line.positionCount = CircleSegments;
            Vector3 center = ViewMath.ToWorld(_ctx.Player.State.Position);
            float radius = _ctx.Config.Arsenal.Drones.OrbitRadius * (evt.Split ? 1.3f : 0.7f);
            for (int i = 0; i < CircleSegments; i++)
            {
                float a = i * Mathf.PI * 2f / CircleSegments;
                line.SetPosition(i, center + new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f) * radius);
            }
            Color c = evt.Split ? ViewMath.SubWeaponColor(SubWeaponKind.Drones) : new Color(1f, 0.5f, 0.4f, 1f);
            AddFx(line.gameObject, null, line, 0.4f, false, c, 1f, 1f);
        }

        // ---------------- 第二 / 三批武器的事件特效 ----------------

        private SpriteRenderer Ring(string name, Vec2 at, Color c, float duration, float from, float to, bool keep, float delay = 0f)
        {
            SpriteRenderer r = NewSprite(name, Circle(), ViewMath.VfxOrder);
            r.transform.position = ViewMath.ToWorld(at);
            if (keep) SubspaceView.KeepColor(r.gameObject);
            r.color = c;
            Fx fx = AddFx(r.gameObject, r, null, duration, keep, c, from, to);
            fx.Age = -delay;
            return r;
        }

        private LineRenderer Segment(string name, Vec2 a, Vec2 b, float width, Color c, float duration, bool keep, float delay = 0f)
        {
            LineRenderer line = NewLine(name, width, c, keep);
            line.positionCount = 2;
            line.SetPosition(0, ViewMath.ToWorld(a));
            line.SetPosition(1, ViewMath.ToWorld(b));
            Fx fx = AddFx(line.gameObject, null, line, duration, keep, c, 1f, 1f);
            fx.Age = -delay;
            return line;
        }

        private void OnCardPlayed(CardPlayedEvent evt)
        {
            Color c = evt.Card.IsJoker ? new Color(1f, 0.83f, 0.3f, 0.9f)
                : evt.Card.Suit == CardSuit.Heart ? new Color(1f, 0.4f, 0.55f, 0.8f)
                : evt.Card.Suit == CardSuit.Diamond ? new Color(1f, 0.55f, 0.35f, 0.8f)
                : evt.Card.Suit == CardSuit.Club ? new Color(0.45f, 0.95f, 0.55f, 0.8f) : new Color(0.75f, 0.75f, 0.85f, 0.8f);
            Ring("Card", evt.Position, c, 0.4f, 0.3f, evt.Card.IsJoker ? 3f : 1.2f, true);
        }

        /// <summary>爱心弹命中的小爆炸（同时存在最多 MaxBlasts 个，爆发时一次几十发也不会刷爆）。</summary>
        private void OnHeartBlast(HeartBlastEvent evt)
        {
            if (_blasts >= MaxBlasts) return;
            SpriteRenderer r = Ring("HeartBlast", evt.Position, new Color(1f, 0.45f, 0.6f, 0.75f), 0.25f, evt.Radius * 0.6f, evt.Radius * 2f, false);
            r.gameObject.name = "HeartBlast";
            _blasts++;
        }

        private void OnSpadeBomb(SpadeBombEvent evt)
        {
            Ring("SpadeBomb", evt.Center, new Color(0.7f, 0.7f, 0.85f, 0.85f), 0.5f, 0.3f, evt.Radius * 2f, true);
        }

        private void OnShieldBlocked(ShieldBlockedEvent evt)
        {
            Ring("Shield", evt.Position, new Color(1f, 0.55f, 0.35f, 0.8f), 0.25f, 1.4f, 1.8f, false);
            if (evt.BurstRadius > 0f) Ring("ShieldBurst", evt.Position, new Color(1f, 0.7f, 0.4f, 0.6f), 0.3f, 0.5f, evt.BurstRadius * 2f, false);
        }

        private void OnShurikenRecalled(ShurikenRecalledEvent evt)
        {
            // SJ-05 回收牵引光丝：细银蓝线从手里剑连回玩家
            Segment("ShurikenRecall", evt.From, evt.To, 0.05f, new Color(0.75f, 0.85f, 1f, 0.9f), 0.35f, true);
        }

        /// <summary>
        /// SJ-03 / SJ-06 翻滚追加追踪：伤害已经结算，这里按路线一段一段画出来（现实时间，亚空间里保持原色），
        /// 整条路线在亚空间时长的 85% 内画完；每到一个目标闪一下。
        /// </summary>
        private void OnShurikenChase(ShurikenChaseEvent evt)
        {
            if (evt.Points == null || evt.Points.Length < 2) return;
            int legs = evt.Points.Length - 1;
            float window = Mathf.Max(0.2f, (_ctx != null ? _ctx.Config.Roll.SubspaceDuration : 1f) * 0.85f);
            float legTime = Mathf.Min(0.15f, window / legs);
            float width = Mathf.Max(0.05f, evt.Width * 0.5f);
            for (int i = 0; i < legs; i++)
            {
                float delay = i * legTime;
                Segment("ShurikenChase", evt.Points[i], evt.Points[i + 1], width, ShurikenGlow, 0.35f, true, delay);
                if (i < legs - 1) Ring("ShurikenChaseHit", evt.Points[i + 1], new Color(0.85f, 1f, 1f, 0.9f), 0.25f, 0.15f, 0.8f, true, delay + legTime);
            }
        }

        private void OnShurikenStab(ShurikenStabEvent evt)
        {
            Ring("ShurikenStab", evt.Position, new Color(0.7f, 1f, 1f, 0.85f), 0.3f, 0.3f, evt.Radius * 2f, true);
        }

        /// <summary>SJ-02 环绕守护：有手里剑环绕时在玩家脚下画一个淡青半透明底圈（环绕半径 + 判定半径）。</summary>
        private void SyncOrbitRing(int orbiting, float guardRadius)
        {
            if (orbiting <= 0)
            {
                if (_orbitRing != null) _orbitRing.enabled = false;
                return;
            }
            if (_orbitRing == null) _orbitRing = NewSprite("ShurikenOrbitRing", Circle(), ViewMath.ShadowOrder - 1);
            _orbitRing.enabled = true;
            float radius = _ctx.Config.Arsenal.Shuriken.OrbitRadius + guardRadius;
            _orbitRing.transform.position = ViewMath.ToWorld(_ctx.Player.State.Position);
            _orbitRing.transform.localScale = Vector3.one * (radius * 2f);
            float breathe = 0.08f + 0.04f * Mathf.Sin(Time.time * 2f);
            _orbitRing.color = new Color(ShurikenGlow.r, ShurikenGlow.g, ShurikenGlow.b, breathe);
        }

        private void OnHourglassReset(HourglassResetEvent evt)
        {
            Color c = ViewMath.SubWeaponColor(SubWeaponKind.Hourglass);
            c.a = 0.7f;
            Ring("Hourglass", evt.Position, c, 0.6f, 12f, 0.5f, true); // 由外向内收拢：时间倒流
            if (evt.BlastRadius > 0f) Ring("HourglassBlast", evt.Position, c, 0.4f, 0.3f, evt.BlastRadius * 2f, true);
        }

        private void OnWasdStrike(WasdStrikeEvent evt)
        {
            Color c = ViewMath.SubWeaponColor(SubWeaponKind.Wasd);
            c.a = evt.Burst ? 0.75f : 0.4f;
            Ring("Wasd", evt.Center, c, evt.Burst ? 0.4f : 0.2f, evt.Radius * 1.4f, evt.Radius * 2f, evt.Burst);
        }

        private void OnStapled(StapledEvent evt)
        {
            Ring("Stapled", evt.Position, ViewMath.WeaponColor(WeaponKind.Stapler), 0.3f, 0.4f, 1.2f + 0.3f * evt.Count, false);
        }

        private void OnStapleScatter(StapleScatterEvent evt)
        {
            Ring("StapleScatter", evt.Position, ViewMath.WeaponColor(WeaponKind.Stapler), 0.35f, 0.3f, 1.5f, true);
        }

        private void OnSwordDash(SwordDashEvent evt)
        {
            if (TrySharkDashEnded()) return;
            Color c = ViewMath.WeaponColor(WeaponKind.Sword);
            Segment("SwordDash", evt.From, evt.To, Mathf.Max(0.06f, evt.Width * 1.2f), c, 0.25f, false);
        }

        private void OnShadowStrike(ShadowStrikeEvent evt)
        {
            if (TrySharkShadow(evt)) return;
            Color c = new Color(0.35f, 0.3f, 0.6f, 0.95f);
            Segment("ShadowStrike", evt.From, evt.To, Mathf.Max(0.08f, evt.Width * 2f), c, 0.3f, true, evt.Delay);
        }

        private void OnMagnetPole(MagnetPoleEvent evt)
        {
            Color c = evt.Positive ? new Color(1f, 0.35f, 0.35f, 0.9f) : new Color(0.35f, 0.55f, 1f, 0.9f);
            Ring("MagnetPole", evt.Position, c, 0.35f, 0.3f, 1.4f, true);
        }

        private void OnMagnetCollide(MagnetCollideEvent evt)
        {
            Segment("MagnetPath", evt.From, evt.To, Mathf.Max(0.08f, evt.Width * 2f), new Color(0.85f, 0.45f, 1f, 0.9f), 0.45f, true);
            Ring("MagnetBlast", evt.Center, new Color(1f, 0.85f, 0.95f, 0.9f), 0.45f, 0.3f, evt.BlastRadius * 2f, true, 0.12f);
        }

        private void OnCursorStrike(CursorStrikeEvent evt)
        {
            if (evt.Outline == null || evt.Outline.Length < 2) return;
            Color c = ViewMath.SubWeaponColor(SubWeaponKind.Cursor);
            LineRenderer line = NewLine("CursorStrike", Mathf.Max(0.08f, evt.Thickness), c, true);
            line.loop = true;
            line.positionCount = evt.Outline.Length;
            for (int i = 0; i < evt.Outline.Length; i++) line.SetPosition(i, ViewMath.ToWorld(evt.Outline[i]));
            AddFx(line.gameObject, null, line, 0.6f, true, c, 1f, 1f);
        }

        /// <summary>爆发命中 / 暴击：怪物身上一个小火花（亚空间里保持原色高亮）。</summary>
        private void OnMonsterDamaged(MonsterDamagedEvent evt)
        {
            if (evt.Source != DamageSource.Burst && !evt.Critical) return;
            if (_sparks >= MaxSparks) return;
            SpriteRenderer r = NewSprite("HitSpark", Circle(), ViewMath.VfxOrder + 1);
            r.transform.position = ViewMath.ToWorld(evt.Position) + new Vector3(Random.Range(-0.15f, 0.15f), Random.Range(-0.15f, 0.15f), 0f);
            SubspaceView.KeepColor(r.gameObject);
            Color c = evt.Critical ? new Color(1f, 0.9f, 0.2f, 1f) : new Color(1f, 1f, 1f, 0.95f);
            r.color = c;
            Fx fx = AddFx(r.gameObject, r, null, 0.3f, true, c, evt.Critical ? 0.7f : 0.45f, 0.1f);
            fx.Go.name = "HitSpark";
            _sparks++;
        }

        // ---------------- 工具 ----------------

        private Fx AddFx(GameObject go, SpriteRenderer sprite, LineRenderer line, float duration, bool realtime, Color color, float startScale, float endScale)
        {
            var fx = new Fx
            {
                Go = go, Sprite = sprite, Line = line, Duration = Mathf.Max(0.01f, duration), Realtime = realtime,
                Color = color, StartScale = startScale, EndScale = endScale,
            };
            if (startScale != 1f || endScale != 1f) go.transform.localScale = new Vector3(startScale, startScale, 1f);
            _fx.Add(fx);
            return fx;
        }

        private void TickFx()
        {
            for (int i = _fx.Count - 1; i >= 0; i--)
            {
                Fx fx = _fx[i];
                if (fx.Go == null)
                {
                    _fx.RemoveAt(i);
                    continue;
                }
                // 单次序列帧在亚空间慢放期间使用现实时间；暂停 / 升级选择时停在当前帧。
                if ((fx.Frames != null || fx.PauseWithGameplay) && (Time.timeScale <= 0f ||
                    (_ctx != null && _ctx.Session.Phase != RunPhase.Playing) ||
                    (GameManager.Instance != null && GameManager.Instance.Context == _ctx && GameManager.Instance.GameplayEffectsPaused))) continue;
                fx.Age += fx.Realtime ? Time.unscaledDeltaTime : Time.deltaTime;
                if (fx.Age < 0f)
                {
                    // 还没到出场时间（延迟特效）
                    Color hidden = new Color(fx.Color.r, fx.Color.g, fx.Color.b, 0f);
                    if (fx.Sprite != null) fx.Sprite.color = hidden;
                    if (fx.Line != null) fx.Line.startColor = fx.Line.endColor = hidden;
                    continue;
                }
                float t = Mathf.Clamp01(fx.Age / fx.Duration);
                Color c = fx.Color;
                if (fx.Frames != null)
                {
                    int frame = Mathf.Min(fx.Frames.Length - 1, Mathf.FloorToInt(fx.Age * fx.FramesPerSecond));
                    if (fx.Sprite != null) fx.Sprite.sprite = fx.Frames[frame];
                    if (fx.FadeOutSeconds > 0f) c.a *= Mathf.Clamp01((fx.Duration - fx.Age) / fx.FadeOutSeconds);
                }
                else c.a *= 1f - t;
                if (fx.Sprite != null) fx.Sprite.color = c;
                if (fx.Line != null)
                {
                    fx.Line.startColor = c;
                    fx.Line.endColor = c;
                }
                if (fx.StartScale != 1f || fx.EndScale != 1f)
                {
                    float s = Mathf.Lerp(fx.StartScale, fx.EndScale, t);
                    fx.Go.transform.localScale = new Vector3(s, s, 1f);
                }
                if (t >= 1f)
                {
                    if (fx.Go.name == "HitSpark") _sparks = Mathf.Max(0, _sparks - 1);
                    else if (fx.Go.name == "HeartBlast") _blasts = Mathf.Max(0, _blasts - 1);
                    Destroy(fx.Go);
                    _fx.RemoveAt(i);
                }
            }
        }

        private SpriteRenderer NewSprite(string name, Sprite sprite, int order)
        {
            var go = new GameObject(name);
            go.transform.SetParent(_root != null ? _root : transform, false);
            var r = go.AddComponent<SpriteRenderer>();
            r.sprite = sprite;
            r.sortingOrder = order;
            if (_material != null) r.sharedMaterial = _material;
            return r;
        }

        private LineRenderer NewLine(string name, float width, Color color, bool keepColor)
        {
            var go = new GameObject(name);
            go.transform.SetParent(_root != null ? _root : transform, false);
            var line = go.AddComponent<LineRenderer>();
            line.useWorldSpace = true;
            line.startWidth = width;
            line.endWidth = width;
            line.startColor = color;
            line.endColor = color;
            line.numCapVertices = 2;
            line.sortingOrder = ViewMath.VfxOrder + 3;
            if (_material != null) line.sharedMaterial = _material;
            if (keepColor) SubspaceView.KeepColor(go);
            return line;
        }

        /// <summary>白色软边圆（直径 1 世界单位），靠 SpriteRenderer.color 上色。</summary>
        private Sprite Circle()
        {
            if (_circle != null) return _circle;
            const int size = 64;
            _circleTex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            _circleTex.hideFlags = HideFlags.DontSave;
            _circleTex.wrapMode = TextureWrapMode.Clamp;
            var pixels = new Color32[size * size];
            float r = size * 0.5f;
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = x + 0.5f - r, dy = y + 0.5f - r;
                    float d = Mathf.Sqrt(dx * dx + dy * dy) / r;
                    float a = d >= 1f ? 0f : (d > 0.85f ? (1f - d) / 0.15f : 1f);
                    pixels[y * size + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(a * 255f));
                }
            }
            _circleTex.SetPixels32(pixels);
            _circleTex.Apply();
            _circle = Sprite.Create(_circleTex, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f), size);
            return _circle;
        }

        /// <summary>运行时眼状宇宙裂隙贴图：不生成或覆盖任何项目美术文件。</summary>
        private Sprite Eye()
        {
            if (_eye != null) return _eye;
            const int size = 128;
            _eyeTex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            _eyeTex.hideFlags = HideFlags.DontSave;
            _eyeTex.wrapMode = TextureWrapMode.Clamp;
            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float nx = (x + 0.5f) * 2f / size - 1f;
                float ny = (y + 0.5f) * 2f / size - 1f;
                float halfHeight = Mathf.Sqrt(Mathf.Max(0f, 1f - nx * nx));
                float edge = halfHeight - Mathf.Abs(ny);
                if (edge <= 0f) continue;
                float nebula = Mathf.Pow(Mathf.Max(0f, Mathf.Sin(nx * 13f + ny * 9f) * Mathf.Cos(ny * 17f - nx * 4f)), 3f);
                bool star = ((x * 73856093 ^ y * 19349663) & 1023) < 7;
                Color color = new Color(0.015f + nebula * 0.11f, 0.01f + nebula * 0.035f, 0.045f + nebula * 0.2f, 1f);
                if (edge < 0.055f) color = new Color(0.4f, 0.18f, 0.85f, Mathf.Clamp01(edge / 0.018f));
                else if (star) color = new Color(0.8f, 0.78f, 1f, 1f);
                pixels[y * size + x] = color;
            }
            _eyeTex.SetPixels32(pixels);
            _eyeTex.Apply();
            _eye = Sprite.Create(_eyeTex, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f), size);
            return _eye;
        }

        private Sprite Square()
        {
            if (_square != null) return _square;
            _squareTex = new Texture2D(4, 4, TextureFormat.RGBA32, false);
            _squareTex.hideFlags = HideFlags.DontSave;
            var pixels = new Color32[16];
            for (int i = 0; i < pixels.Length; i++) pixels[i] = new Color32(255, 255, 255, 255);
            _squareTex.SetPixels32(pixels);
            _squareTex.Apply();
            _square = Sprite.Create(_squareTex, new Rect(0f, 0f, 4f, 4f), new Vector2(0.5f, 0.5f), 4f);
            return _square;
        }
    }
}
