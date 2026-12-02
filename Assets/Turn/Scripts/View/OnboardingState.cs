using System;

namespace Turn.View
{
    /// <summary>First-battle hint timing. No Unity dependency; callers advance only during active gameplay.</summary>
    public sealed class OnboardingState
    {
        public enum Hint { None, Start, Roll, Reload }
        private readonly float _startDelay;
        private readonly float _hintDuration;
        private float _elapsed, _visibleLeft;
        private bool _started, _rollNeeded, _reloaded;
        public Hint Current { get; private set; }
        public bool Visible { get { return Current != Hint.None && _visibleLeft > 0f && !Completed; } }
        public bool Completed { get; private set; }

        public OnboardingState(float startDelay, float hintDuration)
        {
            _startDelay = Math.Max(0f, startDelay);
            _hintDuration = Math.Max(0.1f, hintDuration);
        }
        public void RequestRollHint() { if (!Completed) _rollNeeded = true; }
        public void NotifyRollReturned() { if (!Completed) _reloaded = true; }
        public void Tick(float dt)
        {
            if (Completed || dt <= 0f) return;
            if (!_started)
            {
                _elapsed += dt;
                if (_elapsed < _startDelay) return;
                _started = true;
                Show(Hint.Start);
                return;
            }
            if (_reloaded && Current != Hint.Reload) { Show(Hint.Reload); return; }
            if (_rollNeeded && Current == Hint.Start) { Show(Hint.Roll); return; }
            _visibleLeft = Math.Max(0f, _visibleLeft - dt);
            if (Current == Hint.Reload && _visibleLeft <= 0f) Completed = true;
        }
        private void Show(Hint hint) { Current = hint; _visibleLeft = _hintDuration; }
    }
}
