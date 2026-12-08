using System;
using System.Collections.Generic;
using Turn.Core;

namespace Turn.View
{
    /// <summary>仅供表现层使用的确定性震动合成数学；不引用Unity，不读取/消耗战斗随机数。</summary>
    public sealed class ScreenShakeMotion
    {
        private struct Request
        {
            public ScreenShakeKind Kind;
            public Vec2 Direction;
            public float Delay;
        }
        private readonly ScreenShakeConfig _config;
        private readonly double[] _last = new double[8];
        private readonly List<Request> _scheduled = new List<Request>();
        private Request? _pending;
        private ScreenShakeProfile _active;
        private Vec2 _direction;
        private float _age;
        private double _time;
        public Vec2 Offset { get; private set; }
        public int ActivePriority { get { return _active != null ? _active.Priority : -1; } }
        public int QueuedCount { get { return _scheduled.Count; } }
        public bool HasWork { get { return _active != null || _pending.HasValue || _scheduled.Count > 0; } }

        public ScreenShakeMotion(ScreenShakeConfig config)
        {
            _config = config;
            Clear();
        }

        public void Clear()
        {
            _active = null; _pending = null; _scheduled.Clear(); _age = 0f; _time = 0;
            Offset = Vec2.Zero;
            for (int i = 0; i < _last.Length; i++) _last[i] = double.NegativeInfinity;
        }

        public bool Offer(ScreenShakeKind kind, Vec2 direction, float delay = 0f)
        {
            ScreenShakeProfile profile = _config.Get(kind);
            if (!_config.Enabled || _config.Intensity <= 0f || _config.MaxStrengthPercent <= 0f ||
                profile == null || !profile.Enabled || profile.StrengthPercent <= 0f || profile.Duration <= 0f) return false;
            var request = new Request { Kind = kind, Direction = direction, Delay = Math.Max(0f, delay) };
            if (request.Delay > 0f)
            {
                if (_scheduled.Count >= Math.Max(1, _config.MaxQueued)) return false;
                _scheduled.Add(request);
                return true;
            }
            if (_time - _last[(int)kind] + .000001 < Math.Max(0f, profile.Cooldown)) return false;
            if (_pending.HasValue)
            {
                ScreenShakeProfile previous = _config.Get(_pending.Value.Kind);
                if (profile.Priority < previous.Priority ||
                    (profile.Priority == previous.Priority && profile.StrengthPercent <= previous.StrengthPercent)) return false;
            }
            _last[(int)kind] = _time;
            _pending = request;
            return true;
        }

        public void RefinePendingDirection(ScreenShakeKind kind, Vec2 direction)
        {
            if (!_pending.HasValue || _pending.Value.Kind != kind || direction.SqrMagnitude <= 0f) return;
            Request request = _pending.Value; request.Direction = direction; _pending = request;
        }

        public Vec2 Step(float dt, bool paused)
        {
            if (!_config.Enabled) { Clear(); return Offset; }
            if (paused) return Offset;
            dt = Math.Max(0f, dt); _time += dt;
            for (int i = _scheduled.Count - 1; i >= 0; i--)
            {
                Request request = _scheduled[i]; request.Delay -= dt;
                if (request.Delay <= 0f) { _scheduled.RemoveAt(i); Offer(request.Kind, request.Direction); }
                else _scheduled[i] = request;
            }
            bool began = false;
            if (_pending.HasValue)
            {
                Request request = _pending.Value; ScreenShakeProfile profile = _config.Get(request.Kind);
                if (_active == null || _age + dt >= _active.Duration || profile.Priority >= _active.Priority)
                {
                    _active = profile;
                    _direction = request.Direction.SqrMagnitude > 0f ? request.Direction.Normalized : Vec2.Right;
                    _age = 0f; began = true;
                }
                _pending = null;
            }
            if (_active == null) { Offset = Vec2.Zero; return Offset; }
            if (!began) _age += dt;
            if (_age >= _active.Duration) { _active = null; Offset = Vec2.Zero; return Offset; }
            float envelope = MathF.Pow(Math.Max(0f, 1f - _age / _active.Duration), Math.Max(.1f, _config.DecayPower));
            float phase = _age * Math.Max(0f, _active.Frequency) * MathF.PI * 2f;
            Vec2 wave;
            if (_active.Directional)
            {
                Vec2 perpendicular = new Vec2(-_direction.Y, _direction.X);
                wave = _direction * MathF.Cos(phase) + perpendicular * (MathF.Sin(phase * _config.SecondaryFrequencyRatio) * Math.Max(0f, _config.DirectionalJitter));
            }
            else wave = new Vec2(MathF.Sin(phase), MathF.Cos(phase * _config.SecondaryFrequencyRatio));
            if (wave.SqrMagnitude > 1f) wave = wave.Normalized;
            float strength = Math.Min(Math.Max(0f, _config.MaxStrengthPercent),
                Math.Max(0f, _active.StrengthPercent * _config.Intensity)) * .01f;
            Offset = wave * (strength * envelope);
            return Offset;
        }
    }
}
