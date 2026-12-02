using System;
using UnityEngine;
using UnityEngine.UI;

namespace Turn.View
{
    /// <summary>First-start silent-film opening. Four explicit advances; completion is saved only after the last line.</summary>
    [DisallowMultipleComponent]
    public sealed class StoryIntroView : MonoBehaviour
    {
        public const string SeenKey = "Turn.Onboarding.Story.v1";
        private GameObject _root;
        private RectTransform _safe, _design;
        private Text _line, _counter;
        private RawImage _snow;
        private Texture2D _snowTexture;
        private Action _finished;
        private int _index, _lastAdvanceFrame = -1;
        public bool IsOpen { get; private set; }

        /// <summary>Returns false if already seen; caller then continues its normal start path.</summary>
        public bool TryOpen(Action finished)
        {
            if (IsOpen) return true;
            if (PlayerPrefs.GetInt(SeenKey, 0) != 0) return false;
            EnsureUI();
            _finished = finished;
            _index = 0;
            _lastAdvanceFrame = Time.frameCount;
            IsOpen = true;
            _root.SetActive(true);
            TurnInput.ResetMobileInput();
            RefreshLine();
            return true;
        }

        public void TickIntro(bool confirmPressed)
        {
            if (IsOpen && confirmPressed) Advance();
        }

        public void Advance()
        {
            if (!IsOpen || _lastAdvanceFrame == Time.frameCount) return;
            _lastAdvanceFrame = Time.frameCount;
            _index++;
            if (_index < LoreCopy.OpeningLines.Length) { RefreshLine(); return; }
            IsOpen = false;
            _root.SetActive(false);
            PlayerPrefs.SetInt(SeenKey, 1);
            PlayerPrefs.Save();
            TurnInput.ResetMobileInput();
            Action callback = _finished;
            _finished = null;
            if (callback != null) callback();
        }

        private void RefreshLine()
        {
            _line.text = LoreCopy.OpeningLines[_index];
            _counter.text = (_index + 1) + " / " + LoreCopy.OpeningLines.Length +
                (MobilePlatform.IsTouchUI ? "    点击继续" : "    点击 / 空格 / Enter 继续");
        }

        private void LateUpdate()
        {
            if (!IsOpen) return;
            if (_safe != null && _design != null)
            {
                float fit = Mathf.Min(_safe.rect.width / 1920f, _safe.rect.height / 1080f);
                _design.localScale = Vector3.one * Mathf.Max(0f, fit);
            }
            // Move one cached monochrome texture: no pixel generation or allocation in the frame loop.
            if (_snow != null)
            {
                float t = Time.unscaledTime;
                _snow.uvRect = new Rect(Mathf.Repeat(t * 1.37f, 1f), Mathf.Repeat(t * 2.13f, 1f), 12f, 8f);
                _snow.color = new Color(1f, 1f, 1f, .045f + .012f * Mathf.Sin(t * 19f));
            }
        }

        private void EnsureUI()
        {
            if (_root != null) return;
            MobilePlatform.EnsureEventSystem();
            _root = new GameObject("First Start Story", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            _root.transform.SetParent(transform, false);
            Canvas canvas = _root.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 200;
            CanvasScaler scaler = _root.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
            scaler.referenceResolution = new Vector2(1920f, 1080f);

            var bg = new GameObject("Click To Advance", typeof(RectTransform), typeof(Image), typeof(Button));
            bg.transform.SetParent(_root.transform, false);
            Stretch((RectTransform)bg.transform);
            Image image = bg.GetComponent<Image>();
            image.color = new Color(.018f, .015f, .032f, 1f);
            Button button = bg.GetComponent<Button>();
            button.targetGraphic = image;
            button.transition = Selectable.Transition.None;
            Navigation navigation = button.navigation; navigation.mode = Navigation.Mode.None; button.navigation = navigation;
            button.onClick.AddListener(Advance);

            _snowTexture = new Texture2D(64, 64, TextureFormat.RGBA32, false);
            _snowTexture.hideFlags = HideFlags.DontSave;
            _snowTexture.filterMode = FilterMode.Point;
            _snowTexture.wrapMode = TextureWrapMode.Repeat;
            var pixels = new Color32[64 * 64];
            var random = new System.Random(1977);
            for (int i = 0; i < pixels.Length; i++)
            {
                byte c = (byte)random.Next(256);
                pixels[i] = new Color32(c, c, c, 255);
            }
            _snowTexture.SetPixels32(pixels); _snowTexture.Apply(false, true);
            var snow = new GameObject("Monochrome TV Grain", typeof(RectTransform), typeof(RawImage));
            snow.transform.SetParent(bg.transform, false); Stretch((RectTransform)snow.transform);
            _snow = snow.GetComponent<RawImage>(); _snow.texture = _snowTexture; _snow.raycastTarget = false;

            var safe = new GameObject("Story Safe Area", typeof(RectTransform));
            safe.transform.SetParent(bg.transform, false); _safe = (RectTransform)safe.transform; Stretch(_safe); MobileSafeArea.Attach(_safe);
            var design = new GameObject("Story Fitted Content", typeof(RectTransform));
            design.transform.SetParent(_safe, false); _design = (RectTransform)design.transform;
            _design.anchorMin = _design.anchorMax = _design.pivot = new Vector2(.5f, .5f);
            _design.sizeDelta = new Vector2(1920f, 1080f);
            Text filmTitle = MakeText("Title", new Vector2(0f, 270f), new Vector2(1500f, 80f), 34);
            filmTitle.text = "—— " + LoreCopy.GameTitle + " ——";
            filmTitle.color = new Color(.72f, .7f, .8f, 1f);
            _line = MakeText("Story Line", new Vector2(0f, 0f), new Vector2(1500f, 320f), 48);
            _line.lineSpacing = 1.35f;
            _counter = MakeText("Advance Hint", new Vector2(0f, -310f), new Vector2(1500f, 70f), 28);
            _counter.color = new Color(.65f, .63f, .72f, 1f);
            _root.SetActive(false);
        }

        private Text MakeText(string name, Vector2 position, Vector2 size, int fontSize)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Text));
            go.transform.SetParent(_design, false);
            var rt = (RectTransform)go.transform;
            rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(.5f, .5f); rt.anchoredPosition = position; rt.sizeDelta = size;
            Text text = go.GetComponent<Text>();
            text.font = PaperHud.CnFont; text.fontSize = fontSize; text.color = new Color(.96f, .94f, .9f, 1f);
            text.alignment = TextAnchor.MiddleCenter; text.horizontalOverflow = HorizontalWrapMode.Wrap;
            text.verticalOverflow = VerticalWrapMode.Truncate; text.raycastTarget = false;
            text.resizeTextForBestFit = true; text.resizeTextMinSize = Mathf.Min(32, fontSize); text.resizeTextMaxSize = fontSize;
            return text;
        }
        private static void Stretch(RectTransform rt) { rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one; rt.offsetMin = rt.offsetMax = Vector2.zero; }
        private void OnDestroy()
        {
            _finished = null;
            if (_root != null) Destroy(_root);
            if (_snowTexture != null) Destroy(_snowTexture);
        }
    }
}
