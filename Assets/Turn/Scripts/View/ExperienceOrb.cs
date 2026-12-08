using UnityEngine;
using Turn.Core;

namespace Turn.View
{
    /// <summary>经验球显示（ExperienceOrbPrefab 根节点）：同步位置，原地轻微上下浮动。吸附与拾取在 ExperienceSystem 里。</summary>
    public sealed class ExperienceOrb : MonoBehaviour
    {
        [SerializeField] private Transform visual;
        [SerializeField] private float bobHeight = 0.08f;
        [SerializeField] private float bobSpeed = 5f;

        [Header("运行时只读")]
        [SerializeField] private int entityId;
        [SerializeField] private int value;

        private float _phase;

        /// <summary>原始手绘经验图；资源加载不依赖地图边缘功能的开关。</summary>
        public static Sprite LoadArt() => WorldArtResources.Load("MapBorders/Precomposed/Extras/Experience");

        public void Init(OrbEntity orb)
        {
            entityId = orb.Id;
            value = orb.Value;
            _phase = orb.Id * 0.7f;
            ApplyArt();
            Sync(orb);
        }

        private void ApplyArt()
        {
            Sprite sprite = LoadArt();
            if (sprite == null) return;
            SpriteRenderer renderer = visual != null ? visual.GetComponentInChildren<SpriteRenderer>(true)
                : GetComponentInChildren<SpriteRenderer>(true);
            if (renderer == null || renderer.sprite == null || sprite.bounds.size.x <= 0f) return;
            // 保留旧经验球的显示直径，避免 416 像素原图按旧宝石缩放后变得过大。
            Vector3 oldScale = renderer.transform.localScale;
            float width = renderer.sprite.bounds.size.x * Mathf.Abs(oldScale.x);
            float scale = width / sprite.bounds.size.x;
            renderer.sprite = sprite;
            renderer.color = Color.white;
            renderer.transform.localScale = new Vector3(scale, scale, oldScale.z);
        }

        public void Sync(OrbEntity orb)
        {
            transform.position = ViewMath.ToWorld(orb.Position);
        }

        private void Update()
        {
            if (visual == null) return;
            visual.localPosition = new Vector3(0f, Mathf.Sin(Time.time * bobSpeed + _phase) * bobHeight, 0f);
            visual.Rotate(0f, 0f, 90f * Time.deltaTime);
        }
    }
}
