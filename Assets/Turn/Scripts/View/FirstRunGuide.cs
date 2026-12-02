using Turn.Core;
using UnityEngine;
using UnityEngine.UI;

namespace Turn.View
{
    /// <summary>Non-blocking first-battle hints. GameManager owns the active-gameplay clock.</summary>
    [DisallowMultipleComponent]
    public sealed class FirstRunGuide : MonoBehaviour
    {
        public const string SeenKey = "Turn.Onboarding.BattleGuide.v1";
        [SerializeField, Min(0f)] private float firstHintDelay = 1f;
        [SerializeField, Min(.1f)] private float hintSeconds = 6f;
        [SerializeField, Min(0f)] private float monsterNearRange = 2f;
        private ITurnContext _ctx;
        private OnboardingState _state;
        private bool _begun, _saved;
        private GameObject _root, _panel;
        private RectTransform _safe, _design;
        private Text _text;
        private OnboardingState.Hint _shown;

        public void Bind(ITurnContext ctx)
        {
            Unsubscribe();
            _ctx = ctx;
            _begun = false;
            _saved = PlayerPrefs.GetInt(SeenKey, 0) != 0;
            _state = new OnboardingState(firstHintDelay, hintSeconds);
            _shown = OnboardingState.Hint.None;
            if (_ctx != null)
            {
                _ctx.Events.Subscribe<AmmoEmptiedEvent>(OnAmmoEmptied);
                _ctx.Events.Subscribe<SubspaceExitedEvent>(OnRollReturned);
            }
            if (_panel != null) _panel.SetActive(false);
        }

        /// <summary>Call after opening/title/selection transitions finish. Repeated calls are harmless.</summary>
        public void BeginFirstBattleIfNeeded()
        {
            if (_saved || _begun || _ctx == null || _ctx.Session.Phase != RunPhase.Playing) return;
            _begun = true;
            EnsureUI();
        }

        public void Tick(float unscaledDt, bool activeGameplay)
        {
            bool active = activeGameplay && _begun && !_saved && _ctx != null &&
                _ctx.Session.Phase == RunPhase.Playing && _ctx.Player.State.Alive;
            if (!active)
            {
                if (_panel != null) _panel.SetActive(false);
                return;
            }
            float rangeSq = Mathf.Max(0f, monsterNearRange); rangeSq *= rangeSq;
            var monsters = _ctx.Monsters.Active;
            for (int i = 0; i < monsters.Count; i++)
            {
                MonsterEntity m = monsters[i];
                if (m.Alive && Vec2.SqrDistance(m.Position, _ctx.Player.State.Position) <= rangeSq)
                { _state.RequestRollHint(); break; }
            }
            if (_ctx.Weapons.Ammo <= 0) _state.RequestRollHint();
            _state.Tick(Mathf.Max(0f, unscaledDt));
            if (_state.Completed)
            {
                PlayerPrefs.SetInt(SeenKey, 1); PlayerPrefs.Save(); _saved = true;
                _panel.SetActive(false);
                return;
            }
            if (_shown != _state.Current)
            {
                _shown = _state.Current;
                switch (_shown)
                {
                    case OnboardingState.Hint.Start: _text.text = LoreCopy.TutorialStart; break;
                    case OnboardingState.Hint.Roll: _text.text = LoreCopy.RollTutorial(MobilePlatform.IsTouchUI); break;
                    case OnboardingState.Hint.Reload: _text.text = LoreCopy.TutorialReload; break;
                    default: _text.text = ""; break;
                }
            }
            _panel.SetActive(_state.Visible);
            if (_safe != null && _design != null)
            {
                float fit = Mathf.Min(_safe.rect.width / 1920f, _safe.rect.height / 1080f);
                _design.localScale = Vector3.one * Mathf.Max(0f, fit);
            }
        }

        private void OnAmmoEmptied(AmmoEmptiedEvent evt)
        {
            if (_begun && !_saved && _ctx != null && evt.Weapon == _ctx.Loadout.Equipped) _state.RequestRollHint();
        }
        private void OnRollReturned(SubspaceExitedEvent evt)
        {
            if (_begun && !_saved) _state.NotifyRollReturned();
        }
        private void Unsubscribe()
        {
            if (_ctx == null) return;
            _ctx.Events.Unsubscribe<AmmoEmptiedEvent>(OnAmmoEmptied);
            _ctx.Events.Unsubscribe<SubspaceExitedEvent>(OnRollReturned);
        }
        private void OnDisable() { if (_panel != null) _panel.SetActive(false); }
        private void OnDestroy() { Unsubscribe(); if (_root != null) Destroy(_root); }

        private void EnsureUI()
        {
            if (_root != null) return;
            _root = new GameObject("First Battle Guide", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler));
            _root.transform.SetParent(transform, false);
            var canvas = _root.GetComponent<Canvas>(); canvas.renderMode = RenderMode.ScreenSpaceOverlay; canvas.sortingOrder = 70;
            var scaler = _root.GetComponent<CanvasScaler>(); scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f); scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
            var safe = new GameObject("Safe Guide", typeof(RectTransform)); safe.transform.SetParent(_root.transform, false);
            _safe = (RectTransform)safe.transform; _safe.anchorMin = Vector2.zero; _safe.anchorMax = Vector2.one;
            _safe.offsetMin = _safe.offsetMax = Vector2.zero; MobileSafeArea.Attach(_safe);
            var design = new GameObject("Fitted Guide", typeof(RectTransform)); design.transform.SetParent(_safe, false);
            _design = (RectTransform)design.transform; _design.anchorMin = _design.anchorMax = _design.pivot = new Vector2(.5f, .5f);
            _design.sizeDelta = new Vector2(1920f, 1080f);
            _panel = new GameObject("Fox Hint", typeof(RectTransform), typeof(Image)); _panel.transform.SetParent(_design, false);
            var panelRect = (RectTransform)_panel.transform; panelRect.anchorMin = panelRect.anchorMax = new Vector2(.5f, 0f);
            panelRect.pivot = new Vector2(.5f, .5f); panelRect.anchoredPosition = new Vector2(0f, 450f); panelRect.sizeDelta = new Vector2(1120f, 140f);
            Image image = _panel.GetComponent<Image>(); image.color = new Color(.11f, .085f, .075f, .9f); image.raycastTarget = false;
            var label = new GameObject("Hint Text", typeof(RectTransform), typeof(Text)); label.transform.SetParent(_panel.transform, false);
            var rect = (RectTransform)label.transform; rect.anchorMin = Vector2.zero; rect.anchorMax = Vector2.one;
            rect.offsetMin = new Vector2(28f, 14f); rect.offsetMax = new Vector2(-28f, -14f);
            _text = label.GetComponent<Text>(); _text.font = PaperHud.CnFont; _text.fontSize = 32;
            _text.resizeTextForBestFit = true; _text.resizeTextMinSize = 25; _text.resizeTextMaxSize = 32;
            _text.alignment = TextAnchor.MiddleCenter; _text.color = new Color(1f, .96f, .85f, 1f);
            _text.horizontalOverflow = HorizontalWrapMode.Wrap; _text.verticalOverflow = VerticalWrapMode.Truncate; _text.raycastTarget = false;
            _panel.SetActive(false);
        }
    }
}
