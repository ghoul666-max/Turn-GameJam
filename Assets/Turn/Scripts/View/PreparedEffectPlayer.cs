using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using Turn.Core;

namespace Turn.View
{
    /// <summary>序列帧表现播放器。只读上下文；支持弹体附着、突进跟随、延迟路径演出和屏幕 Image。</summary>
    public sealed class PreparedEffectPlayer : MonoBehaviour
    {
        private ITurnContext _ctx;
        private Sprite[] _frames;
        private SpriteRenderer _sprite;
        private Image _image;
        private float _age, _fps, _duration, _opacity, _fade;
        private bool _loop, _realtime, _persistent, _followDash, _move;
        private Vector3 _from, _to;
        private GameObject _ownedRoot;
        public string Group { get; private set; }

        public void Configure(ITurnContext ctx, string group, Sprite[] frames, EffectPlaybackConfig config,
            bool loop, bool realtime, bool persistent = false, float delay = 0f)
        {
            _ctx = ctx; Group = group; _frames = frames;
            _sprite = GetComponent<SpriteRenderer>(); _image = GetComponent<Image>();
            _fps = Mathf.Max(1f, config.FramesPerSecond);
            _duration = Mathf.Max(0.01f, config.Duration);
            _opacity = Mathf.Clamp01(config.Opacity);
            _fade = persistent ? 0f : Mathf.Clamp(config.FadeOutSeconds, 0f, _duration);
            _loop = loop; _realtime = realtime; _persistent = persistent;
            _age = -Mathf.Max(0f, delay);
            ApplyFrame();
        }

        public void FollowDash() { _followDash = true; }
        public void MoveAlong(Vector3 from, Vector3 to) { _move = true; _from = from; _to = to; transform.position = from; }
        public void OwnRoot(GameObject root) { _ownedRoot = root; }

        public static bool IsPaused(ITurnContext ctx)
        {
            return Time.timeScale <= 0f || (ctx != null && ctx.Session.Phase != RunPhase.Playing) ||
                (GameManager.Instance != null && GameManager.Instance.Context == ctx && GameManager.Instance.GameplayEffectsPaused);
        }

        private void LateUpdate()
        {
            if (_frames == null || _frames.Length == 0) { Stop(); return; }
            if (_ctx != null && _ctx.Session.IsOver) { Stop(); return; }
            if (IsPaused(_ctx)) return;
            if (!_realtime && _ctx != null && _ctx.Player.State.InSubspace) return;
            if (_followDash)
            {
                if (_ctx == null || !_ctx.Player.State.WeaponInvincible) { Stop(); return; }
                transform.position = ViewMath.ToWorld(_ctx.Player.State.Position);
            }
            _age += Time.unscaledDeltaTime * (_realtime ? 1f : PlayerClock.Speed);
            if (_move && _age >= 0f)
                transform.position = Vector3.Lerp(_from, _to, Mathf.Clamp01(_age / Mathf.Max(0.01f, _duration - _fade)));
            if (!_persistent && _age >= _duration) { Stop(); return; }
            ApplyFrame();
        }

        private void ApplyFrame()
        {
            if (_frames == null || _frames.Length == 0) return;
            int frame = Mathf.Max(0, Mathf.FloorToInt(_age * _fps));
            frame = _loop ? frame % _frames.Length : Mathf.Min(frame, _frames.Length - 1);
            float alpha = _age < 0f ? 0f : _opacity;
            if (!_persistent && _fade > 0f) alpha *= Mathf.Clamp01((_duration - _age) / _fade);
            Color color = new Color(1f, 1f, 1f, alpha);
            if (_sprite != null) { _sprite.sprite = _frames[frame]; _sprite.color = color; }
            if (_image != null) { _image.sprite = _frames[frame]; _image.color = color; }
        }

        public void Stop()
        {
            GameObject root = _ownedRoot != null ? _ownedRoot : gameObject;
            root.SetActive(false);
            Destroy(root);
        }
    }

    /// <summary>缓存素材；月牙为飞行弹体派生一个居中 Pivot 的 Sprite，原始素材和导入锚点保留。</summary>
    public static class PreparedEffectArt
    {
        private static readonly Dictionary<string, Sprite[]> Cache = new Dictionary<string, Sprite[]>();
        public static Sprite[] Load(string group, bool centered = false)
        {
            string key = group + (centered ? "/centered" : "");
            Sprite[] frames;
            if (Cache.TryGetValue(key, out frames) && frames.Length > 0 && frames[0] != null) return frames;
            frames = Resources.LoadAll<Sprite>("Effects/" + group);
            System.Array.Sort(frames, (a, b) => System.StringComparer.Ordinal.Compare(a.name, b.name));
            if (centered)
            {
                for (int i = 0; i < frames.Length; i++)
                {
                    Sprite source = frames[i];
                    frames[i] = Sprite.Create(source.texture, source.rect, new Vector2(.5f, .5f), source.pixelsPerUnit, 0, SpriteMeshType.FullRect);
                    frames[i].name = source.name;
                    frames[i].hideFlags = HideFlags.HideAndDontSave;
                }
            }
            Cache[key] = frames;
            return frames;
        }
    }
}
