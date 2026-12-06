using System;
using System.Collections.Generic;
using UnityEngine;
using Turn.Core;

namespace Turn.View
{
    /// <summary>敌弹视觉判定的表现参数（F1「敌弹视觉判定」，只影响画面）。旧存档没有这一组时 version = 0，换成默认值。</summary>
    [Serializable]
    public sealed class ThreatViewSettings
    {
        [HideInInspector] public int version = 1;

        [Header("敌方弹幕")]
        [Tooltip("2.5D 倾斜时把敌弹本体抬到「胸口高度」并正对镜头（判定仍在地面影子处）")]
        public bool elevateBullets = true;
        [Tooltip("抬高多少（世界单位）。建议 ≈ 角色可见高度 × 0.4")]
        public float bulletHeight = 0.6f;
        [Tooltip("可见实心半径 = 判定半径 × 这个（1.25 = 判定约为实心的 80%，光晕 / 描边不算判定）")]
        public float bulletVisualScale = 1.25f;
        [Tooltip("品红描边宽度（世界单位）")]
        public float bulletRimWidth = 0.07f;
        [Tooltip("地面影子（= 真实位置，大小 = 判定半径）")]
        public bool bulletShadow = true;
        [Tooltip("亚空间灰白画面里敌弹保留原色（要求项目里有 SubspaceColor Layer）")]
        public bool keepColorInSubspace = true;

        [Header("玩家")]
        [Tooltip("玩家脚下画出受击圈（大小 = 受击半径）")]
        public bool showHurtMarker = true;

        [Header("预警 = 判定")]
        [Tooltip("狙击械蓄力时画出激光判定带（两条边 = 判定边缘）")]
        public bool laserTelegraph = true;
        [Tooltip("疾冲兽蓄力时画出冲锋路径（宽度 = 身体判定宽度，撞墙处截断）")]
        public bool chargeTelegraph = true;
        [Tooltip("毒潭外圈 = 判定边缘；展开中 / 消退中（不伤害）画虚线")]
        public bool poolOutline = true;

        [Header("反馈")]
        [Tooltip("敌弹打中玩家时在接触点炸开；回到常态清弹时每颗弹原地消散")]
        public bool hitBurst = true;

        public ThreatViewSettings Clone()
        {
            return JsonUtility.FromJson<ThreatViewSettings>(JsonUtility.ToJson(this));
        }
    }

    /// <summary>
    /// 敌方威胁的可读性表现（12/01 敌弹视觉判定优化，程序A）。GameManager 自动挂上，场景里不用摆东西。只读模拟层，不改数据。
    ///   · 玩家脚下受击圈：半径 = PlayerConfig.EffectiveHurtRadius（敌弹 / 激光 / 毒潭 / 碰撞都按它判定）；
    ///   · 狙击械蓄力：激光判定带（半宽 = HordeConfig.LaserHalfWidth，和模拟层同一个函数），蓄力越久越实，发射前闪一下；
    ///     接管 EntityViewSync 原来那条 0.18 宽的细预警线（它比判定窄）；
    ///   · 疾冲兽蓄力：冲锋路径矩形（半宽 = 身体半径，长度到撞墙 / 边界或最远冲锋距离为止）；
    ///   · 毒潭外圈：半径 = 毒潭半径；伤害阶段实线，展开 / 消退阶段虚线（HordeConfig.PoolArmed）；
    ///   · 敌弹命中：接触点墨色炸开（被无敌 / 护盾挡下是白色）；回到常态清弹：每颗弹原地消散 + 清弹范围一圈；
    ///   · 判定显示（F2 / F1 面板开关，不保存）：玩家受击圈（绿）、怪物碰撞圈（橙）、敌弹判定圈（红）。
    /// 敌弹本体的表现在 <see cref="EnemyBulletView"/>。参数优先级：F1 面板实时预览 → 存档 → 默认值。
    /// </summary>
    [DefaultExecutionOrder(230)]
    public sealed class ThreatView : MonoBehaviour
    {
        private const int CircleSegments = 40;
        private const int DashCount = 12;
        private const int TelegraphOrder = -8;
        private const int MarkerOrder = 26;
        private const int DebugOrder = 45;
        private const int BurstOrder = 62;

        private static readonly Color Ink = new Color(0.23f, 0.16f, 0.13f, 1f);
        private static readonly Color Danger = new Color(1f, 0.18f, 0.35f, 1f);
        private static readonly Color PoolEdge = new Color(0.16f, 0.42f, 0.08f, 1f);

        // ---------------- 全局：参数 / 共用资源 ----------------

        /// <summary>F1 面板打开时每帧写入（实时预览）；关闭时置空。</summary>
        public static ThreatViewSettings Preview;
        private static ThreatViewSettings _applied;
        private static readonly ThreatViewSettings Defaults = new ThreatViewSettings();
        private static string _lastJson;

        /// <summary>运行时显示判定圈（F2 / 面板开关，不保存）。</summary>
        public static bool ShowHitboxes;

        /// <summary>当前生效的参数。</summary>
        public static ThreatViewSettings Current
        {
            get
            {
                if (Preview != null && Preview.version > 0) return Preview;
                if (_applied != null && _applied.version > 0) return _applied;
                return Defaults;
            }
        }

        /// <summary>参数每变一次 +1（EnemyBulletView 据此重算尺寸）。</summary>
        public static int Revision { get; private set; }

        /// <summary>开局时用存档里的参数；null = 默认值。</summary>
        public static void ApplySettings(ThreatViewSettings s)
        {
            _applied = s != null && s.version > 0 ? s.Clone() : null;
            Revision++;
        }

        /// <summary>接管激光预警的显示（EntityViewSync 看到 true 就不再画自己那条细线）。</summary>
        public static bool LaserTelegraphActive { get { return _instance != null && _instance._ctx != null && Current.laserTelegraph; } }

        private static ThreatView _instance;
        private static Sprite _disc;
        private static Texture2D _discTex;
        private static Material _material;

        /// <summary>1 单位直径的白色抗锯齿圆（运行时生成）。</summary>
        public static Sprite Disc
        {
            get
            {
                if (_disc != null) return _disc;
                const int size = 64;
                _discTex = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
                var px = new Color32[size * size];
                for (int y = 0; y < size; y++)
                    for (int x = 0; x < size; x++)
                    {
                        float dx = (x + 0.5f) / size - 0.5f, dy = (y + 0.5f) / size - 0.5f;
                        float a = Mathf.Clamp01((0.5f - Mathf.Sqrt(dx * dx + dy * dy)) * size);
                        px[y * size + x] = new Color32(255, 255, 255, (byte)(a * 255f));
                    }
                _discTex.SetPixels32(px);
                _discTex.Apply();
                _disc = Sprite.Create(_discTex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), size);
                _disc.name = "ThreatDisc";
                return _disc;
            }
        }

        public static Material SpriteMaterial
        {
            get
            {
                if (_material == null)
                {
                    Shader shader = Shader.Find("Sprites/Default");
                    if (shader != null) _material = new Material(shader) { name = "ThreatSprite" };
                }
                return _material;
            }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            Preview = null;
            _applied = null;
            ShowHitboxes = false;
            _instance = null;
            _lastJson = null;
        }

        // ---------------- 实例 ----------------

        private sealed class Band
        {
            public GameObject Root;
            public LineRenderer Fill;
            public LineRenderer EdgeA;
            public LineRenderer EdgeB;
        }

        private sealed class PoolRing
        {
            public GameObject Root;
            public LineRenderer Solid;
            public readonly LineRenderer[] Dashes = new LineRenderer[DashCount];
        }

        private sealed class Burst
        {
            public LineRenderer Line;
            public Vector3 Center;
            public float From, To, Age, Duration;
            public Color Color;
        }

        private ITurnContext _ctx;
        private Transform _root;
        private LineRenderer _hurtRing;
        private SpriteRenderer _hurtDot;
        private readonly List<Band> _bands = new List<Band>();
        private readonly List<PoolRing> _poolRings = new List<PoolRing>();
        private readonly List<LineRenderer> _debug = new List<LineRenderer>();
        private readonly List<Burst> _bursts = new List<Burst>();
        private readonly Stack<LineRenderer> _freeBurstLines = new Stack<LineRenderer>();
        private int _clearFrame = -1;

        public void Bind(ITurnContext ctx)
        {
            Unbind();
            _ctx = ctx;
            _instance = this;
            EnsureRoot();
            ctx.Events.Subscribe<EnemyProjectileHitEvent>(OnBulletHit);
            ctx.Events.Subscribe<EnemyProjectileClearedEvent>(OnBulletCleared);
        }

        public void Unbind()
        {
            if (_ctx != null)
            {
                _ctx.Events.Unsubscribe<EnemyProjectileHitEvent>(OnBulletHit);
                _ctx.Events.Unsubscribe<EnemyProjectileClearedEvent>(OnBulletCleared);
                _ctx = null;
            }
            for (int i = 0; i < _bursts.Count; i++) if (_bursts[i].Line != null) Destroy(_bursts[i].Line.gameObject);
            _bursts.Clear();
            HideAll();
        }

        private void OnDestroy()
        {
            Unbind();
            if (_instance == this) _instance = null;
        }

        private void EnsureRoot()
        {
            if (_root != null) return;
            _root = new GameObject("ThreatView").transform;
            _root.SetParent(transform, false);
        }

        private void HideAll()
        {
            if (_hurtRing != null) _hurtRing.enabled = false;
            if (_hurtDot != null) _hurtDot.enabled = false;
            for (int i = 0; i < _bands.Count; i++) _bands[i].Root.SetActive(false);
            for (int i = 0; i < _poolRings.Count; i++) _poolRings[i].Root.SetActive(false);
            for (int i = 0; i < _debug.Count; i++) _debug[i].enabled = false;
        }

        private void LateUpdate()
        {
            // 面板实时预览时参数可能每帧在变：有变化才通知 EnemyBulletView 重算（不预览时只在 ApplySettings 时变）
            ThreatViewSettings s = Current;
            if (Preview != null)
            {
                string json = JsonUtility.ToJson(s);
                if (json != _lastJson)
                {
                    _lastJson = json;
                    Revision++;
                }
            }
            else if (_lastJson != null)
            {
                _lastJson = null;
                Revision++;
            }

            if (_ctx == null)
            {
                HideAll();
                TickBursts();
                return;
            }
            SyncHurtMarker(s);
            SyncTelegraphs(s);
            SyncPools(s);
            SyncDebug();
            TickBursts();
        }

        // ---------------- 玩家受击圈 ----------------

        private void SyncHurtMarker(ThreatViewSettings s)
        {
            PlayerState p = _ctx.Player.State;
            bool show = s.showHurtMarker && p.Alive;
            if (_hurtRing == null)
            {
                _hurtRing = NewLine("PlayerHurtRing", 0.035f, MarkerOrder, true);
                _hurtDot = NewDisc("PlayerHurtDot", MarkerOrder + 1);
            }
            _hurtRing.enabled = show;
            _hurtDot.enabled = show;
            if (!show) return;
            float r = _ctx.Player.Config.EffectiveHurtRadius;
            Vector3 c = ViewMath.ToWorld(p.Position);
            Circle(_hurtRing, c, r);
            // 无敌时淡一些（亚空间 / 受伤无敌 / 剑突进）
            Color col = Ink;
            col.a = p.Invincible ? 0.35f : 0.9f;
            SetColor(_hurtRing, col);
            _hurtDot.transform.position = c + new Vector3(0f, 0f, -0.01f);
            _hurtDot.transform.localScale = Vector3.one * 0.08f;
            _hurtDot.color = col;
        }

        // ---------------- 狙击械 / 疾冲兽预警带 ----------------

        private void SyncTelegraphs(ThreatViewSettings s)
        {
            int used = 0;
            HordeConfig horde = _ctx.Config.Horde;
            IReadOnlyList<MonsterEntity> list = _ctx.Monsters.Active;
            for (int i = 0; i < list.Count; i++)
            {
                MonsterEntity m = list[i];
                if (!m.Alive || m.AiPhase != 1) continue;
                bool sniper = m.UsesLaser && s.laserTelegraph;
                bool charger = m.UsesCharge && s.chargeTelegraph;
                if (!sniper && !charger) continue;

                float windup = KindWindup(horde, sniper ? MonsterKind.Sniper : MonsterKind.Charger);
                float progress = windup > 0f ? 1f - Mathf.Clamp01(m.AiTimer / windup) : 1f;
                Vector2 dir = ViewMath.ToVector2(m.AttackDirection);
                if (dir.sqrMagnitude < 1e-4f) continue;
                dir.Normalize();
                Vector2 from = ViewMath.ToVector2(m.Position);
                float half, length;
                if (sniper)
                {
                    half = horde.LaserHalfWidth(m.Radius);
                    Vec2 size = _ctx.Bounds.Rect.Size;
                    length = Mathf.Sqrt(size.X * size.X + size.Y * size.Y);
                }
                else
                {
                    half = m.Radius;
                    length = ChargeLength(m, horde.ChargeMaxDistance);
                }
                if (used >= _bands.Count) _bands.Add(NewBand());
                DrawBand(_bands[used++], from, dir, length, half, progress, m.AiTimer, sniper);
            }
            for (int i = used; i < _bands.Count; i++) _bands[i].Root.SetActive(false);
        }

        private static float KindWindup(HordeConfig horde, MonsterKind kind)
        {
            int i = MonsterKinds.HordeIndex(kind);
            return horde.Kinds != null && i >= 0 && i < horde.Kinds.Length && horde.Kinds[i] != null ? horde.Kinds[i].Windup : 0f;
        }

        /// <summary>冲锋实际能走多远：沿方向步进，撞到遮挡物（挡人）或出界就停。</summary>
        private float ChargeLength(MonsterEntity m, float max)
        {
            const float step = 0.25f;
            Vec2 p = m.Position;
            Vec2 dir = m.AttackDirection.Normalized;
            float travelled = 0f;
            while (travelled < max)
            {
                float d = Mathf.Min(step, max - travelled);
                Vec2 next = p + dir * d;
                if (_ctx.Obstacles.SegmentBlocked(p, next, m.Radius, ObstacleMask.Units) || !_ctx.Bounds.Rect.Contains(next, -m.Radius)) break;
                p = next;
                travelled += d;
            }
            return Mathf.Max(0.3f, travelled + m.Radius);
        }

        private Band NewBand()
        {
            var b = new Band();
            b.Root = new GameObject("Telegraph");
            b.Root.transform.SetParent(_root, false);
            b.Fill = NewLine("Fill", 1f, TelegraphOrder, false, b.Root.transform);
            b.EdgeA = NewLine("EdgeA", 0.05f, TelegraphOrder + 1, false, b.Root.transform);
            b.EdgeB = NewLine("EdgeB", 0.05f, TelegraphOrder + 1, false, b.Root.transform);
            return b;
        }

        private static void DrawBand(Band b, Vector2 from, Vector2 dir, float length, float half, float progress, float timeLeft, bool laser)
        {
            b.Root.SetActive(true);
            Vector2 n = new Vector2(-dir.y, dir.x) * half;
            Vector2 to = from + dir * length;
            SetSegment(b.Fill, from, to, half * 2f);
            SetSegment(b.EdgeA, from + n, to + n, 0.05f);
            SetSegment(b.EdgeB, from - n, to - n, 0.05f);

            // 越接近发射越实；最后 0.15 秒白闪（就要打了）
            bool flash = timeLeft <= 0.15f && Mathf.Repeat(Time.unscaledTime * 16f, 1f) < 0.5f;
            Color fill = flash ? new Color(1f, 1f, 1f, 0.45f) : new Color(Danger.r, Danger.g, Danger.b, Mathf.Lerp(0.08f, laser ? 0.35f : 0.3f, progress));
            Color edge = flash ? Color.white : new Color(Danger.r * 0.7f, Danger.g * 0.5f, Danger.b * 0.6f, Mathf.Lerp(0.55f, 1f, progress));
            SetColor(b.Fill, fill);
            SetColor(b.EdgeA, edge);
            SetColor(b.EdgeB, edge);
        }

        // ---------------- 毒潭外圈 ----------------

        private void SyncPools(ThreatViewSettings s)
        {
            IReadOnlyList<PoisonPool> pools = _ctx.Monsters.Pools;
            int count = s.poolOutline ? pools.Count : 0;
            while (_poolRings.Count < count) _poolRings.Add(NewPoolRing());
            HordeConfig horde = _ctx.Config.Horde;
            for (int i = 0; i < _poolRings.Count; i++)
            {
                PoolRing ring = _poolRings[i];
                if (i >= count)
                {
                    ring.Root.SetActive(false);
                    continue;
                }
                ring.Root.SetActive(true);
                PoisonPool pool = pools[i];
                Vector3 c = ViewMath.ToWorld(pool.Position);
                bool armed = horde.PoolArmed(pool);
                ring.Solid.enabled = armed;
                if (armed)
                {
                    Circle(ring.Solid, c, pool.Radius);
                    SetColor(ring.Solid, PoolEdge);
                }
                Color dash = new Color(PoolEdge.r, PoolEdge.g, PoolEdge.b, 0.6f);
                for (int d = 0; d < DashCount; d++)
                {
                    LineRenderer l = ring.Dashes[d];
                    l.enabled = !armed;
                    if (armed) continue;
                    float a0 = (d + 0.15f) * Mathf.PI * 2f / DashCount;
                    float a1 = (d + 0.65f) * Mathf.PI * 2f / DashCount;
                    l.positionCount = 4;
                    for (int k = 0; k < 4; k++)
                    {
                        float a = Mathf.Lerp(a0, a1, k / 3f);
                        l.SetPosition(k, c + new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f) * pool.Radius);
                    }
                    SetColor(l, dash);
                }
            }
        }

        private PoolRing NewPoolRing()
        {
            var r = new PoolRing();
            r.Root = new GameObject("PoolOutline");
            r.Root.transform.SetParent(_root, false);
            r.Solid = NewLine("Solid", 0.06f, TelegraphOrder, true, r.Root.transform);
            for (int d = 0; d < DashCount; d++) r.Dashes[d] = NewLine("Dash" + d, 0.05f, TelegraphOrder, false, r.Root.transform);
            return r;
        }

        // ---------------- 判定显示（调试） ----------------

        private void SyncDebug()
        {
            int used = 0;
            if (ShowHitboxes)
            {
                PlayerState p = _ctx.Player.State;
                if (p.Alive) DebugCircle(ref used, ViewMath.ToWorld(p.Position), _ctx.Player.Config.EffectiveHurtRadius, new Color(0.2f, 1f, 0.4f, 1f));
                IReadOnlyList<MonsterEntity> monsters = _ctx.Monsters.Active;
                for (int i = 0; i < monsters.Count; i++)
                    if (monsters[i].Alive) DebugCircle(ref used, ViewMath.ToWorld(monsters[i].Position), monsters[i].Radius, new Color(1f, 0.6f, 0.15f, 1f));
                IReadOnlyList<ProjectileEntity> bullets = _ctx.Projectiles.Active;
                for (int i = 0; i < bullets.Count; i++)
                    if (bullets[i].Alive && bullets[i].Enemy) DebugCircle(ref used, ViewMath.ToWorld(bullets[i].Position), bullets[i].Radius, new Color(1f, 0.2f, 0.2f, 1f));
            }
            for (int i = used; i < _debug.Count; i++) _debug[i].enabled = false;
        }

        private void DebugCircle(ref int used, Vector3 c, float r, Color color)
        {
            if (used >= _debug.Count) _debug.Add(NewLine("Hitbox", 0.03f, DebugOrder, true));
            LineRenderer l = _debug[used++];
            l.enabled = true;
            Circle(l, c, r);
            SetColor(l, color);
        }

        // ---------------- 命中 / 清弹反馈 ----------------

        private void OnBulletHit(EnemyProjectileHitEvent evt)
        {
            if (!Current.hitBurst) return;
            Vector3 c = ViewMath.ToWorld(evt.Position);
            AddBurst(c, 0.08f, 0.5f, 0.25f, evt.Blocked ? Color.white : EnemyBulletView.RimColor, 0.08f);
            AddBurst(c, 0.04f, 0.3f, 0.2f, evt.Blocked ? new Color(0.8f, 0.8f, 0.8f, 1f) : EnemyBulletView.CoreColor, 0.06f);
        }

        private void OnBulletCleared(EnemyProjectileClearedEvent evt)
        {
            if (!Current.hitBurst) return;
            AddBurst(ViewMath.ToWorld(evt.Position), 0.15f, 0.35f, 0.3f, new Color(1f, 1f, 1f, 0.9f), 0.04f);
            if (_clearFrame != Time.frameCount)
            {
                // 同一次清弹只画一圈清弹范围
                _clearFrame = Time.frameCount;
                AddBurst(ViewMath.ToWorld(evt.Center), evt.Radius * 0.6f, evt.Radius, 0.35f, new Color(1f, 1f, 1f, 0.7f), 0.05f);
            }
        }

        private void AddBurst(Vector3 center, float from, float to, float duration, Color color, float width)
        {
            LineRenderer l = _freeBurstLines.Count > 0 ? _freeBurstLines.Pop() : NewLine("Burst", width, BurstOrder, true);
            l.widthMultiplier = width;
            l.enabled = true;
            if (Current.keepColorInSubspace) SubspaceView.KeepColor(l.gameObject, false);
            _bursts.Add(new Burst { Line = l, Center = center, From = from, To = to, Age = 0f, Duration = duration, Color = color });
        }

        private void TickBursts()
        {
            float dt = Time.unscaledDeltaTime; // 亚空间慢放里也按现实时间播
            for (int i = _bursts.Count - 1; i >= 0; i--)
            {
                Burst b = _bursts[i];
                b.Age += dt;
                float t = Mathf.Clamp01(b.Age / Mathf.Max(0.01f, b.Duration));
                if (t >= 1f || b.Line == null)
                {
                    if (b.Line != null)
                    {
                        b.Line.enabled = false;
                        _freeBurstLines.Push(b.Line);
                    }
                    _bursts.RemoveAt(i);
                    continue;
                }
                float eased = 1f - (1f - t) * (1f - t);
                Circle(b.Line, b.Center, Mathf.Lerp(b.From, b.To, eased));
                Color c = b.Color;
                c.a *= 1f - t;
                SetColor(b.Line, c);
            }
        }

        // ---------------- 工具 ----------------

        private LineRenderer NewLine(string name, float width, int order, bool loop, Transform parent = null)
        {
            EnsureRoot();
            var go = new GameObject(name);
            go.transform.SetParent(parent != null ? parent : _root, false);
            var l = go.AddComponent<LineRenderer>();
            l.useWorldSpace = true;
            l.loop = loop;
            l.widthMultiplier = width;
            l.numCapVertices = loop ? 0 : 2;
            l.sortingOrder = order;
            l.sharedMaterial = SpriteMaterial;
            l.positionCount = 0;
            return l;
        }

        private SpriteRenderer NewDisc(string name, int order)
        {
            EnsureRoot();
            var go = new GameObject(name);
            go.transform.SetParent(_root, false);
            var r = go.AddComponent<SpriteRenderer>();
            r.sprite = Disc;
            r.sortingOrder = order;
            if (SpriteMaterial != null) r.sharedMaterial = SpriteMaterial;
            return r;
        }

        private static void Circle(LineRenderer l, Vector3 c, float r)
        {
            l.loop = true;
            l.positionCount = CircleSegments;
            for (int i = 0; i < CircleSegments; i++)
            {
                float a = i * Mathf.PI * 2f / CircleSegments;
                l.SetPosition(i, c + new Vector3(Mathf.Cos(a) * r, Mathf.Sin(a) * r, 0f));
            }
        }

        private static void SetSegment(LineRenderer l, Vector2 a, Vector2 b, float width)
        {
            l.loop = false;
            l.positionCount = 2;
            l.SetPosition(0, new Vector3(a.x, a.y, 0f));
            l.SetPosition(1, new Vector3(b.x, b.y, 0f));
            l.widthMultiplier = width;
        }

        private static void SetColor(LineRenderer l, Color c)
        {
            l.startColor = c;
            l.endColor = c;
        }
    }
}
