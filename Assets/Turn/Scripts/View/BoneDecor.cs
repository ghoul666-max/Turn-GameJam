using System.Collections.Generic;
using UnityEngine;
using Turn.Core;

namespace Turn.View
{
    /// <summary>
    /// 龙骨立牌（12/02）：纯装饰，随机撒在火山位面地上，用 <see cref="StandUpSprite"/> 在倾斜相机时立成纸片。
    /// 不挂 Obstacle、没有碰撞体 —— 不挡人也不挡弹幕。
    /// 玩家 / 怪物走到它「背面」（世界 Y 更高、且横向在贴图范围内）时，不透明度渐变到 55%，避免挡住单位。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class BoneDecor : MonoBehaviour
    {
        [Tooltip("被单位挡住时的不透明度")]
        [Range(0f, 1f)] [SerializeField] private float hiddenAlpha = 0.55f;
        [Tooltip("渐变速度（每秒）")]
        [SerializeField] private float fadeSpeed = 6f;

        private SpriteRenderer[] _renderers;
        private float _alpha = 1f;
        private float _halfWidth = 1f;
        private float _height = 1f;

        private static PlayerController _player;
        private static readonly List<MonsterController> Monsters = new List<MonsterController>();
        private static float _scanTimer;

        private void Awake()
        {
            _renderers = GetComponentsInChildren<SpriteRenderer>(true);
            float w = 0f;
            float h = 0f;
            for (int i = 0; i < _renderers.Length; i++)
            {
                SpriteRenderer r = _renderers[i];
                if (r == null || r.sprite == null) continue;
                Vector2 size = r.sprite.bounds.size;
                w = Mathf.Max(w, size.x * Mathf.Abs(r.transform.lossyScale.x));
                h = Mathf.Max(h, size.y * Mathf.Abs(r.transform.lossyScale.y));
            }
            _halfWidth = Mathf.Max(0.2f, w * 0.5f);
            _height = Mathf.Max(0.3f, h);
        }

        private void LateUpdate()
        {
            ScanUnits();

            bool covered = IsBehind(_player != null ? _player.transform.position : Vector3.zero, _player != null);
            if (!covered)
            {
                for (int i = 0; i < Monsters.Count; i++)
                {
                    MonsterController m = Monsters[i];
                    if (m == null || !m.isActiveAndEnabled) continue;
                    if (IsBehind(m.transform.position, true)) { covered = true; break; }
                }
            }

            float target = covered ? hiddenAlpha : 1f;
            if (Mathf.Abs(_alpha - target) < 0.001f) return;

            _alpha = Mathf.MoveTowards(_alpha, target, fadeSpeed * Time.deltaTime);
            for (int i = 0; i < _renderers.Length; i++)
            {
                SpriteRenderer r = _renderers[i];
                if (r == null) continue;
                Color c = r.color;
                c.a = _alpha;
                r.color = c;
            }
        }

        /// <summary>单位是否在这个立牌的「背面」：世界 Y 更高（更远），且横向落在贴图宽度内。</summary>
        private bool IsBehind(Vector3 p, bool valid)
        {
            if (!valid) return false;
            float dy = p.y - transform.position.y;
            if (dy <= 0.05f || dy > _height + 0.6f) return false;
            return Mathf.Abs(p.x - transform.position.x) < _halfWidth + 0.35f;
        }

        private static void ScanUnits()
        {
            _scanTimer -= Time.deltaTime;
            if (_scanTimer > 0f) return;
            _scanTimer = 0.4f;

            if (_player == null) _player = Object.FindFirstObjectByType<PlayerController>();
            Monsters.Clear();
            MonsterController[] found = Object.FindObjectsByType<MonsterController>(FindObjectsSortMode.None);
            for (int i = 0; i < found.Length; i++)
            {
                if (found[i] != null && found[i].isActiveAndEnabled) Monsters.Add(found[i]);
            }
        }
    }
}