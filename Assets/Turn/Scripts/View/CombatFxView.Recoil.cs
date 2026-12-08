using System.Collections.Generic;
using UnityEngine;
using Turn.Core;

namespace Turn.View
{
    public sealed partial class CombatFxView
    {
        private struct DroneKick { public Vec2 Direction; public float Started; }
        private readonly Dictionary<int, DroneKick> _droneKicks = new Dictionary<int, DroneKick>();
        private float _recoilClock;

        private void OnSubWeaponShot(SubWeaponShotFiredEvent evt)
        {
            if (evt.Weapon != SubWeaponKind.Drones) return;
            _droneKicks[evt.Index] = new DroneKick { Direction = evt.Direction, Started = _recoilClock };
        }

        private void AdvanceRecoilClock()
        {
            if (!PreparedEffectPlayer.IsPaused(_ctx)) _recoilClock += Time.unscaledDeltaTime;
        }

        private void ApplyDroneRecoil(SpriteRenderer renderer, int index)
        {
            ScreenShakeConfig config = Effects.Shake;
            DroneKick kick;
            if (!config.Enabled || !config.DroneRecoilEnabled || !_droneKicks.TryGetValue(index, out kick)) return;
            float duration = Mathf.Max(.001f, config.DroneRecoilSeconds);
            float remaining = 1f - Mathf.Clamp01((_recoilClock - kick.Started) / duration);
            renderer.transform.position -= ViewMath.ToWorld(kick.Direction) *
                (Mathf.Max(0f, config.DroneRecoilDistance) * Mathf.Max(0f, config.Intensity) * remaining);
        }

        private void ClearRecoil()
        {
            _droneKicks.Clear(); _recoilClock = 0f;
        }
    }
}
