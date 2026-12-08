using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using Turn.Core;

namespace Turn.View
{
    public sealed partial class CombatFxView
    {
        private readonly List<PreparedEffectPlayer> _prepared = new List<PreparedEffectPlayer>();
        private readonly List<SpriteRenderer> _sharkTrailMarks = new List<SpriteRenderer>();
        private PreparedEffectPlayer _sharkDashFx;
        private PreparedEffectPlayer _fullscreenFx;
        private CombatEffectsConfig Effects { get { return _ctx.Config.Arsenal.Effects; } }

        private PreparedEffectPlayer WorldSequence(string name, string group, Vec2 position,
            EffectPlaybackConfig config, bool loop, bool realtime, bool persistent = false, float delay = 0f)
        {
            Sprite[] frames = PreparedEffectArt.Load(group);
            if (frames.Length == 0) return null;
            int active = 0;
            for (int i = _prepared.Count - 1; i >= 0; i--)
            {
                if (_prepared[i] == null || !_prepared[i].gameObject.activeSelf) _prepared.RemoveAt(i);
                else if (_prepared[i].Group == group) active++;
            }
            if (active >= Mathf.Max(1, config.MaxInstances)) return null;
            SpriteRenderer renderer = NewSprite(name, frames[0], ViewMath.ProjectileOrder);
            renderer.transform.position = ViewMath.ToWorld(position);
            if (realtime) SubspaceView.KeepColor(renderer.gameObject);
            var player = renderer.gameObject.AddComponent<PreparedEffectPlayer>();
            player.Configure(_ctx, group, frames, config, loop, realtime, persistent, delay);
            _prepared.Add(player);
            return player;
        }

        private bool TryWaterBurst(FountainBurstEvent evt)
        {
            EffectPlaybackConfig config = Effects.WaterBurst;
            if (!config.Enabled) return true;
            Sprite[] frames = PreparedEffectArt.Load("WaterRing");
            if (frames.Length == 0) return false;
            PreparedEffectPlayer player = WorldSequence("WaterBurstArt", "WaterRing", evt.Position, config, true, true);
            if (player != null)
            {
                float scale = Mathf.Max(0.01f, evt.Radius * 2f * config.SizeMultiplier) / frames[0].bounds.size.x;
                player.transform.localScale = new Vector3(scale, scale, 1f);
                player.GetComponent<SpriteRenderer>().sortingOrder = ViewMath.MonsterOrder - 1;
            }
            return true;
        }

        private void OnSwordDashStarted(SwordDashStartedEvent evt)
        {
            if (_sharkDashFx != null) _sharkDashFx.Stop();
            EffectPlaybackConfig config = Effects.SharkDash;
            if (!config.Enabled) return;
            _sharkDashFx = WorldSequence("SharkDashArt", "SharkArm", evt.Position, config, true, false, true);
            if (_sharkDashFx == null) return;
            ShapeShark(_sharkDashFx, evt.Direction, evt.Width, config);
            _sharkDashFx.FollowDash();
        }

        private void ShapeShark(PreparedEffectPlayer player, Vec2 direction, float halfWidth, EffectPlaybackConfig config)
        {
            Sprite first = PreparedEffectArt.Load("SharkArm")[0];
            float size = Mathf.Max(.01f, config.SizeMultiplier);
            // 素材朝左，鲨头 Pivot 跟随玩家/影刺前端，身躯沿行进反方向拖在后面。
            player.transform.rotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(direction.Y, direction.X) * Mathf.Rad2Deg + 180f);
            player.transform.localScale = new Vector3(Mathf.Max(.01f, Effects.SharkLength) * size / first.bounds.size.x,
                Mathf.Max(.01f, halfWidth * 2f) * size / first.bounds.size.y, 1f);
        }

        private bool TrySharkDashEnded()
        {
            if (_sharkDashFx != null) { _sharkDashFx.Stop(); _sharkDashFx = null; }
            return !Effects.SharkDash.Enabled || PreparedEffectArt.Load("SharkArm").Length > 0;
        }

        private bool TrySharkShadow(ShadowStrikeEvent evt)
        {
            EffectPlaybackConfig config = Effects.SharkShadow;
            if (!config.Enabled) return true;
            if (PreparedEffectArt.Load("SharkArm").Length == 0) return false;
            PreparedEffectPlayer player = WorldSequence("SharkShadowArt", "SharkArm", evt.From, config, false, true, false, evt.Delay);
            if (player != null)
            {
                Vec2 direction = evt.To - evt.From;
                ShapeShark(player, direction, evt.Width, config);
                player.MoveAlong(ViewMath.ToWorld(evt.From), ViewMath.ToWorld(evt.To));
            }
            return true;
        }

        private void PlayBladeFullscreen()
        {
            if (_fullscreenFx != null) _fullscreenFx.Stop();
            EffectPlaybackConfig config = Effects.BladeFullscreen;
            if (!config.Enabled) return;
            string group = Effects.FullscreenUseFlash ? "FullscreenFlash" : "FullscreenSlash";
            Sprite[] frames = PreparedEffectArt.Load(group);
            if (frames.Length == 0) return;
            var root = new GameObject("BladeFullscreenArt", typeof(Canvas), typeof(CanvasGroup));
            root.transform.SetParent(transform, false);
            Canvas canvas = root.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = Effects.FullscreenSortOrder;
            CanvasGroup canvasGroup = root.GetComponent<CanvasGroup>();
            canvasGroup.interactable = false; canvasGroup.blocksRaycasts = false;
            canvasGroup.alpha = Effects.FullscreenUseFlash ? Mathf.Clamp01(Effects.FullscreenFlashOpacity) : 1f;
            var imageGo = new GameObject("Sequence", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            imageGo.transform.SetParent(root.transform, false);
            var rect = imageGo.GetComponent<RectTransform>();
            rect.anchorMin = Vector2.zero; rect.anchorMax = Vector2.one;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
            float scale = Mathf.Max(.01f, config.SizeMultiplier);
            rect.localScale = new Vector3(scale, scale, 1f);
            Image image = imageGo.GetComponent<Image>();
            image.raycastTarget = false;
            _fullscreenFx = imageGo.AddComponent<PreparedEffectPlayer>();
            _fullscreenFx.Configure(_ctx, group, frames, config, false, true);
            _fullscreenFx.OwnRoot(root);
        }

        private void ClearPreparedEffects()
        {
            SetCount(_sharkTrailMarks, 0, null, 0);
            foreach (var player in _prepared) if (player != null) player.Stop();
            _prepared.Clear(); _sharkDashFx = null;
            if (_fullscreenFx != null) _fullscreenFx.Stop();
            _fullscreenFx = null;
        }
    }
}
