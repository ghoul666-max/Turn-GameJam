using UnityEngine;
using Turn.Core;

namespace Turn.View
{
    /// <summary>
    /// 敌方弹幕的表现（12/01 敌弹视觉判定优化，程序A）。EntityViewSync 生成敌弹视图后调 <see cref="Attach"/> 挂上，
    /// 原来 Prefab 上的贴图会被隐藏，改成下面这套（参数见 F1「敌弹视觉判定」，<see cref="ThreatView.Current"/>）：
    ///   · 本体：墨黑实心核 + 品红描边。可见实心半径 = 判定半径 × 「显示 / 判定比例」（默认 1.25，即判定 ≈ 实心的 80%）；
    ///     2.5D 倾斜时抬到「胸口高度」并正对镜头 —— 不再出现「平铺在地上的子弹从上方飞来，先穿过角色身体一大段才扣血」；
    ///   · 地面影子：留在真实位置，半径 = 判定半径。判定永远在地面，看影子就知道会不会打中；
    ///   · 出生保护：ProjectileEntity.ArmLeft &gt; 0 时从 30% 放大到 100%（这段时间模拟层也不造成伤害）；
    ///   · 亚空间：默认放进保留原色的 Layer（SubspaceView.KeepColor），灰白画面里敌弹仍是彩色，玩家能看清回来后往哪站。
    /// 只读 ProjectileEntity，不改任何模拟数据。倾斜角 = 0 时本体回到地面，和普通 2D 一样。
    /// </summary>
    [DefaultExecutionOrder(220)] // 在 CameraFollow 更新完相机姿态、EntityViewSync 同步完位置之后
    public sealed class EnemyBulletView : MonoBehaviour
    {
        public static readonly Color CoreColor = new Color(0.12f, 0.08f, 0.08f, 1f);
        public static readonly Color RimColor = new Color(1f, 0.2f, 0.75f, 1f);
        public const int BodyOrder = 60;   // 高于玩家特效（VfxOrder 30）、调试线（40）
        public const int ShadowOrder = -9; // 贴地，在角色影子之上一点

        private ProjectileEntity _entity;
        private Transform _body;
        private Transform _shadow;
        private SpriteRenderer _rim;
        private SpriteRenderer _core;
        private SpriteRenderer _shadowSprite;
        private int _revision = -1;

        /// <summary>给一个敌弹视图挂上新表现（重复调用安全）。</summary>
        public static EnemyBulletView Attach(Component view, ProjectileEntity entity)
        {
            if (view == null || entity == null) return null;
            EnemyBulletView v = view.GetComponent<EnemyBulletView>();
            if (v == null) v = view.gameObject.AddComponent<EnemyBulletView>();
            v.Init(entity);
            return v;
        }

        private void Init(ProjectileEntity entity)
        {
            _entity = entity;
            if (_body == null) Build();
            _revision = -1;
            Refresh();
            LateUpdate();
        }

        private void Build()
        {
            // 隐藏 Prefab 原来的贴图（白模红圈），由这里统一画
            SpriteRenderer[] old = GetComponentsInChildren<SpriteRenderer>(true);
            for (int i = 0; i < old.Length; i++) old[i].enabled = false;

            Sprite disc = ThreatView.Disc;
            Material mat = ThreatView.SpriteMaterial;

            _shadow = new GameObject("BulletShadow").transform;
            _shadow.SetParent(transform, false);
            _shadowSprite = _shadow.gameObject.AddComponent<SpriteRenderer>();
            _shadowSprite.sprite = disc;
            _shadowSprite.sortingOrder = ShadowOrder;
            if (mat != null) _shadowSprite.sharedMaterial = mat;

            _body = new GameObject("BulletBody").transform;
            _body.SetParent(transform, false);
            _rim = NewDisc("Rim", _body, disc, mat, BodyOrder);
            _core = NewDisc("Core", _body, disc, mat, BodyOrder + 1);
        }

        private static SpriteRenderer NewDisc(string name, Transform parent, Sprite sprite, Material mat, int order)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var r = go.AddComponent<SpriteRenderer>();
            r.sprite = sprite;
            r.sortingOrder = order;
            if (mat != null) r.sharedMaterial = mat;
            return r;
        }

        /// <summary>参数变了（F1 面板实时预览）才重算尺寸 / 颜色 / Layer。</summary>
        private void Refresh()
        {
            ThreatViewSettings s = ThreatView.Current;
            if (_revision == ThreatView.Revision) return;
            _revision = ThreatView.Revision;

            float r = _entity != null ? _entity.Radius : 0.2f;
            float coreR = r * Mathf.Max(0.5f, s.bulletVisualScale);
            float rimR = coreR + Mathf.Max(0f, s.bulletRimWidth);
            _core.transform.localScale = Vector3.one * (coreR * 2f);
            _rim.transform.localScale = Vector3.one * (rimR * 2f);
            _core.color = CoreColor;
            _rim.color = RimColor;

            _shadow.localScale = Vector3.one * (r * 2f);
            _shadowSprite.color = new Color(0f, 0f, 0f, 0.5f);
            _shadowSprite.enabled = s.bulletShadow;

            // 只把本体放进保留原色的 Layer：影子留在普通画面里（灰白里影子本来就是黑的），
            // 否则影子会跟着 Overlay 相机画到角色身上
            if (s.keepColorInSubspace) SubspaceView.KeepColor(_body.gameObject, true);
        }

        private void LateUpdate()
        {
            if (_body == null) return;
            Refresh();
            ThreatViewSettings s = ThreatView.Current;

            // 出生保护：放大出现
            float grow = 1f;
            if (_entity != null && _entity.ArmTime > 0f) grow = Mathf.Lerp(0.3f, 1f, 1f - Mathf.Clamp01(_entity.ArmLeft / _entity.ArmTime));
            _body.localScale = Vector3.one * grow;

            Vector3 ground = transform.position;
            if (CameraRig.Standing && s.elevateBullets && s.bulletHeight > 0f)
            {
                _body.position = CameraRig.Above(ground, s.bulletHeight);
                _body.rotation = CameraRig.Upright;
            }
            else
            {
                _body.position = ground;
                _body.rotation = Quaternion.identity;
            }
            _shadow.position = ground;
            _shadow.rotation = Quaternion.identity;
        }
    }
}
