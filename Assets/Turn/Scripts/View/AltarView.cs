using System.Collections.Generic;
using Turn.Core;
using UnityEngine;
using UnityEngine.UI;

namespace Turn.View
{
    /// <summary>Runtime altar presentation. Only interface requests cross into simulation; no gameplay state is written here.</summary>
    public sealed class AltarView : MonoBehaviour
    {
        private sealed class Marker
        {
            public GameObject Root;
            public SpriteRenderer Ring;
            public GameObject Body;
            public Sprite BodySprite;
            public float BodyWidth;
            public Transform Label;
            public float BodyHeight;
        }

        [Tooltip("两世界祭坛任务地点贴图的世界宽度；只影响显示，不改变交互半径")]
        [SerializeField, Min(0.1f)] private float themedWidth = 4.62f;   // 12/03：3.3 × 1.4
        [Tooltip("两世界祭坛贴图的世界高度（0 = 按宽度等比）；12/03：竖向压到 0.7")]
        [SerializeField, Min(0f)] private float themedHeight = 2.7f;
        private ITurnContext _ctx;
        private PaperHud _paperHud;
        private Camera _camera;
        private readonly Dictionary<int, Marker> _markers = new Dictionary<int, Marker>();
        private readonly HashSet<int> _seen = new HashSet<int>();
        private readonly List<int> _stale = new List<int>();
        private Transform _worldRoot;
        private Material _material;
        private LineRenderer _trialCircle;
        private GameObject _canvasRoot, _prompt, _trial, _modal;
        private RectTransform _safe, _design;
        private Text _promptTitle, _terms, _reason, _trialText, _modalTitle, _modalTerms;
        private RectTransform _promptRect;
        private GameObject _promptDetails, _promptKey;
        private Text _promptId, _promptKind, _promptReward, _promptRunningHint;
        private Image _promptKindPaper, _interactPaper;
        private Button _interact, _confirm;
        private Text _interactLabel;
        private Image _progress;
        private Text _toast;
        private float _toastUntil;
        private int _confirmationId = -1;
        private string _lastError = "";
        private float _errorUntil;
        private bool _gameplayAvailable = true;

        public bool GameplayAvailable { get { return _gameplayAvailable; } }

        public void SetGameplayAvailable(bool available)
        {
            _gameplayAvailable = available;
            if (!available)
            {
                CloseConfirmation();
                if (_prompt != null) _prompt.SetActive(false);
                if (_trial != null) _trial.SetActive(false);
                if (_toast != null) _toast.gameObject.SetActive(false);
                if (_trialCircle != null) _trialCircle.gameObject.SetActive(false);
            }
        }

        public bool IsConfirmationOpen { get { return _confirmationId >= 0; } }
        public bool BlocksGameplay { get { return IsConfirmationOpen; } }

        public void Bind(ITurnContext ctx, Camera camera)
        {
            Unsubscribe();
            ClearMarkers();
            _ctx = ctx;
            if (_ctx != null)
            {
                _ctx.Events.Subscribe<AltarRewardGrantedEvent>(OnRewardGranted);
                _ctx.Events.Subscribe<AltarTrialFailedEvent>(OnTrialFailed);
            }
            _camera = camera;
            _toastUntil = 0f;
            CloseConfirmation();
            EnsureUI();
            PublishSpawnRegion();
            Refresh();
        }

        /// <summary>GameManager calls before checking BlocksGameplay. Escape cancels a trade; E confirms it.</summary>
        public void TickInput(bool interactPressed, bool cancelPressed = false)
        {
            if (_ctx == null || !_gameplayAvailable) return;
            if (_ctx.Session.Phase != RunPhase.Playing) { CloseConfirmation(); return; }
            if (IsConfirmationOpen)
            {
                if (cancelPressed) CloseConfirmation();
                else if (interactPressed) ConfirmTrade();
                return;
            }
            if (interactPressed) InteractNearest();
        }

        public void CloseConfirmation()
        {
            _confirmationId = -1;
            if (_modal != null) _modal.SetActive(false);
            TurnInput.ResetMobileInput();
        }

        private void LateUpdate()
        {
            if (_ctx == null || !_gameplayAvailable) return;
            PublishSpawnRegion();
            Refresh();
            if (_design != null && _safe != null)
            {
                float fit = Mathf.Min(_safe.rect.width / 1920f, _safe.rect.height / 1080f);
                _design.localScale = Vector3.one * Mathf.Max(0f, fit);
            }
        }

        private void OnDisable() { CloseConfirmation(); }
        private void OnDestroy()
        {
            Unsubscribe();
            ClearMarkers();
            if (_canvasRoot != null) Destroy(_canvasRoot);
            if (_worldRoot != null) Destroy(_worldRoot.gameObject);
            if (_material != null) Destroy(_material);
        }

        private void Unsubscribe()
        {
            if (_ctx == null) return;
            _ctx.Events.Unsubscribe<AltarRewardGrantedEvent>(OnRewardGranted);
            _ctx.Events.Unsubscribe<AltarTrialFailedEvent>(OnTrialFailed);
        }
        private void OnRewardGranted(AltarRewardGrantedEvent evt)
        {
            if (_toast == null) return;
            _toast.text = "祭坛完成！本局奖励已获得\n" + Name(evt.Kind);
            _toast.color = new Color(.95f, .8f, .35f, 1f);
            _toastUntil = Time.unscaledTime + 4f;
        }
        private void OnTrialFailed(AltarTrialFailedEvent evt)
        {
            if (_toast == null) return;
            _toast.text = "试炼已重置，临时限制解除\n靠近祭坛可再次挑战";
            _toast.color = PaperUI.Paper;
            _toastUntil = Time.unscaledTime + 4f;
        }

        private void PublishSpawnRegion()
        {
            if (_ctx == null || !_gameplayAvailable) return;
            Camera camera = _camera != null ? _camera : Camera.main;
            if (camera == null)
            {
                _ctx.Altars.SetSpawnRegion(Vec2.Zero, Vec2.Zero);
                return;
            }
            // The ground is XY/z=0. Intersect all four rays, then submit an inscribed rectangle
            // rather than the trapezoid AABB (which could spawn outside a tilted camera's view).
            Vector3 bl, br, tl, tr;
            if (!Ground(camera, .04f, .04f, out bl) || !Ground(camera, .96f, .04f, out br) ||
                !Ground(camera, .04f, .96f, out tl) || !Ground(camera, .96f, .96f, out tr))
            {
                _ctx.Altars.SetSpawnRegion(Vec2.Zero, Vec2.Zero);
                return;
            }
            float minX = Mathf.Max(Mathf.Min(bl.x, br.x), Mathf.Min(tl.x, tr.x));
            float maxX = Mathf.Min(Mathf.Max(bl.x, br.x), Mathf.Max(tl.x, tr.x));
            float minY = Mathf.Max(Mathf.Min(bl.y, tl.y), Mathf.Min(br.y, tr.y));
            float maxY = Mathf.Min(Mathf.Max(bl.y, tl.y), Mathf.Max(br.y, tr.y));
            _ctx.Altars.SetSpawnRegion(new Vec2(minX, minY), new Vec2(maxX, maxY));
        }

        private static bool Ground(Camera camera, float x, float y, out Vector3 point)
        {
            Ray ray = camera.ViewportPointToRay(new Vector3(x, y, 0f));
            float distance;
            if (new Plane(Vector3.forward, Vector3.zero).Raycast(ray, out distance))
            {
                point = ray.GetPoint(distance);
                return true;
            }
            point = Vector3.zero;
            return false;
        }

        private void Refresh()
        {
            EnsureUI();
            SyncMarkers();
            bool playing = _ctx.Session.Phase == RunPhase.Playing;
            if (_toast != null) _toast.gameObject.SetActive(playing && Time.unscaledTime < _toastUntil);
            if (!playing) CloseConfirmation();
            AltarEntity near = playing ? _ctx.Altars.Nearest : null;
            _prompt.SetActive(near != null && !IsConfirmationOpen);
            if (near != null) RefreshPrompt(near);
            AltarTrialState trial = _ctx.Altars.Trial;
            if (_paperHud == null) _paperHud = GetComponent<PaperHud>();
            bool taskInHud = _paperHud != null && _paperHud.HasAltarTaskPanel;
            _trial.SetActive(playing && trial != null && !IsConfirmationOpen && !taskInHud);
            bool circle = playing && trial != null && trial.Kind == AltarKind.MovingCircle;
            if (trial != null)
            {
                float progress = Mathf.Clamp01(trial.Progress / Mathf.Max(.01f, _ctx.Config.Altar.CircleRequiredProgress));
                _progress.transform.parent.gameObject.SetActive(circle);
                _progress.fillAmount = progress;
                _trialText.text = Name(trial.Kind) + (circle
                    ? "\n圈内增加 / 圈外减少    " + trial.Progress.ToString("0.0") + " / " + _ctx.Config.Altar.CircleRequiredProgress.ToString("0.#")
                    : "\n试炼剩余 " + Mathf.CeilToInt(Mathf.Max(0f, trial.TimeLeft)) + " 秒");
            }
            SyncCircle(circle ? trial : null);
            if (IsConfirmationOpen && Find(_confirmationId) == null) CloseConfirmation();
        }

        private void RefreshPrompt(AltarEntity altar)
        {
            AltarTrialState trial = _ctx.Altars.Trial;
            bool runningHere = trial != null && trial.AltarId == altar.Id;
            bool trade = altar.Kind == AltarKind.WeaponExchange || altar.Kind == AltarKind.HealthSacrifice;
            _promptRect.sizeDelta = new Vector2(860f, runningHere ? 86f : 216f);
            // 留出翻滚圆牌及状态标签的位置，B 布局还要避开右下任务卡。
            _promptRect.anchoredPosition = new Vector2(0f, HudPrefs.Layout == HudLayout.SplitB ? 276f : 256f);
            _promptDetails.SetActive(!runningHere);
            _promptRunningHint.gameObject.SetActive(runningHere);
            _promptId.text = ((int)altar.Kind).ToString("000");
            _promptTitle.text = ShortName(altar.Kind);
            _promptKind.text = runningHere ? "试炼进行中" : trade ? "祭坛交易" : "祭坛试炼";
            _promptKindPaper.color = trade && !runningHere ? PaperUI.Track : PaperUI.PurpleLight;
            _promptRunningHint.text = HudPrefs.Layout == HudLayout.Classic ? "按试炼要求完成" : "进度见任务面板";
            string condition, reward;
            GetTerms(altar.Kind, out condition, out reward);
            _terms.text = condition;
            _promptReward.text = reward;
            string reason;
            bool allowed = _ctx.Altars.CanInteract(altar.Id, out reason);
            _interact.interactable = allowed;
            _interactPaper.color = allowed ? PaperUI.Gold : PaperUI.Paper2;
            _interactLabel.color = allowed ? PaperUI.Ink : PaperUI.Ink2;
            _interactLabel.text = allowed ? (trade ? "查看交易" : "开始试炼") : "暂不可用";
            bool showKey = allowed && !MobilePlatform.IsTouchUI;
            _promptKey.SetActive(showKey);
            PaperUI.Local(_interactLabel.rectTransform, 8f, 8f, showKey ? 136f : 176f, 56f);
            bool error = Time.unscaledTime < _errorUntil;
            _reason.text = error ? _lastError : allowed ? "" : reason;
            _reason.color = error ? PaperUI.Red : PaperUI.Ink2;
        }

        private void InteractNearest()
        {
            if (_ctx == null || !_gameplayAvailable || _ctx.Session.Phase != RunPhase.Playing) return;
            AltarEntity altar = _ctx.Altars.Nearest;
            if (altar == null) return;
            string reason;
            if (!_ctx.Altars.CanInteract(altar.Id, out reason)) { ShowError(reason); return; }
            if (altar.Kind == AltarKind.WeaponExchange || altar.Kind == AltarKind.HealthSacrifice)
            {
                _confirmationId = altar.Id;
                _modalTitle.text = Name(altar.Kind);
                _modalTerms.text = Terms(altar.Kind) + (altar.Kind == AltarKind.HealthSacrifice
                    ? "\n\n交易后的生命上限：" + Mathf.Max(_ctx.Config.Altar.MinimumMaxHp, _ctx.Player.State.MaxHp - _ctx.Config.Altar.SacrificeMaxHp).ToString("0.#")
                    : "\n\n同意后才随机抽取另一把主武器，不预览结果。") + "\n\n取消不会消耗祭坛。";
                _confirm.interactable = true;
                _modal.SetActive(true);
                _modal.transform.SetAsLastSibling();
                TurnInput.ResetMobileInput();
                return;
            }
            if (!_ctx.Altars.TryInteract(altar.Id)) ShowError("当前无法开始试炼，请稍后再试。");
        }

        private void ConfirmTrade()
        {
            if (_ctx == null || !_gameplayAvailable || _confirmationId < 0 || _ctx.Session.Phase != RunPhase.Playing) return;
            int id = _confirmationId;
            string reason;
            if (!_ctx.Altars.CanInteract(id, out reason)) { ShowError(reason); CloseConfirmation(); return; }
            bool accepted = _ctx.Altars.TryInteract(id);
            CloseConfirmation();
            if (!accepted) ShowError("交易未完成，祭坛未消耗。");
        }

        private void ShowError(string reason) { _lastError = reason; _errorUntil = Time.unscaledTime + 3f; }
        private AltarEntity Find(int id)
        {
            IReadOnlyList<AltarEntity> list = _ctx.Altars.Active;
            for (int i = 0; i < list.Count; i++) if (list[i].Id == id && list[i].Alive) return list[i];
            return null;
        }

        private static string Name(AltarKind kind)
        {
            return ((int)kind).ToString("000") + " · " + ShortName(kind);
        }

        private static string ShortName(AltarKind kind)
        {
            switch (kind)
            {
                case AltarKind.ReverseMovement: return "less is more";
                case AltarKind.RollOnly: return "只要你欺负我，我就圆滚滚的离开";
                case AltarKind.AutoRoll: return "就算你不欺负我，我也会圆滚滚的离开";
                case AltarKind.MovingCircle: return "我画地为牢啊，狐狸";
                case AltarKind.NoKill: return "退！退！退！";
                case AltarKind.WeaponExchange: return "策划，我送的是挂历";
                default: return "小狐狸，这样做真的值得吗？";
            }
        }

        private string Terms(AltarKind kind)
        {
            string condition, reward;
            GetTerms(kind, out condition, out reward);
            return condition + "\n奖励：" + reward;
        }

        private void GetTerms(AltarKind kind, out string condition, out string reward)
        {
            AltarConfig c = _ctx.Config.Altar;
            switch (kind)
            {
                case AltarKind.ReverseMovement:
                    condition = F(c.ReverseDuration) + "秒内移动方向反转，存活即可。";
                    reward = "本局移速+" + P(c.ReverseMoveBonus) + "，全伤害+" + P(c.ReverseDamageBonus) + "。"; break;
                case AltarKind.RollOnly:
                    condition = F(c.RollOnlyDuration) + "秒内只能靠翻滚移动，方向输入仍可选方向。";
                    reward = "本局移速+" + P(c.RollOnlyMoveBonus) + "，翻滚距离+" + P(c.RollOnlyDistanceBonus) + "，全局吸血+" + P(c.RollOnlyLifestealBonus) + "。"; break;
                case AltarKind.AutoRoll:
                    condition = F(c.AutoRollDuration) + "秒内禁用手动翻滚，每" + F(c.AutoRollInterval) + "秒自动完整翻滚。";
                    reward = "本局翻滚冷却−" + P(c.AutoRollCooldownReduction) + "。"; break;
                case AltarKind.MovingCircle:
                    condition = "跟随游走光圈：圈内每秒+" + F(c.CircleGainPerSecond) + "，圈外每秒−" + F(c.CircleLossPerSecond) + "，进度满" + F(c.CircleRequiredProgress) + "成功。";
                    reward = "本局经验拾取范围增加" + F(c.CirclePickupBonus) + "倍基础值。"; break;
                case AltarKind.NoKill:
                    condition = F(c.NoKillDuration) + "秒内玩家所有伤害变为0并强击退，存活即可。";
                    reward = "本局攻击僵直" + F(c.NoKillStun) + "秒，Boss " + F(c.NoKillBossStun) + "秒。"; break;
                case AltarKind.WeaponExchange:
                    condition = "是否随机换成另一把主武器？原武器词条总层数重随。";
                    reward = "新武器本局伤害+" + P(c.ExchangeDamageBonus) + "，翻滚冷却−" + P(c.ExchangeCooldownReduction) + "。"; break;
                default:
                    condition = "扣除本局 " + F(c.SacrificeMaxHp) + " 点生命上限。";
                    reward = "本局移速增加" + P(c.SacrificeMoveBonus) + "基础值。"; break;
            }
        }
        private static string F(float value) { return value.ToString("0.#"); }
        private static string P(float value) { return (value * 100f).ToString("0.#") + "%"; }

        private void SyncMarkers()
        {
            if (_worldRoot == null)
            {
                var root = new GameObject("Altar World Views");
                root.transform.SetParent(transform, false);
                _worldRoot = root.transform;
                Shader shader = Shader.Find("Sprites/Default");
                if (shader != null) _material = new Material(shader);
            }
            _seen.Clear();
            IReadOnlyList<AltarEntity> list = _ctx.Altars.Active;
            for (int i = 0; i < list.Count; i++)
            {
                AltarEntity a = list[i];
                if (!a.Alive) continue;
                _seen.Add(a.Id);
                Marker marker;
                if (!_markers.TryGetValue(a.Id, out marker))
                {
                    var root = new GameObject("Altar_" + a.Id + "_" + a.Kind);
                    root.transform.SetParent(_worldRoot, false);
                    Color color = Color.HSVToRGB(((int)a.Kind - 1) / 7f, .55f, .95f);
                    SpriteRenderer ring = WorldSprite("Rune circle", root.transform, PaperUI.Prim("circle_line"), color, ViewMath.OrbOrder - 1);
                    Size(ring, 1.8f, 1.8f);
                    var label = new GameObject("Kind ID");
                    label.transform.SetParent(root.transform, false);
                    var text = label.AddComponent<TextMesh>();
                    text.text = ((int)a.Kind).ToString("000");
                    text.font = PaperUI.Num;
                    text.fontSize = 48; text.characterSize = .1f;
                    text.anchor = TextAnchor.MiddleCenter; text.color = PaperUI.Ink;
                    var renderer = text.GetComponent<MeshRenderer>(); renderer.sortingOrder = ViewMath.OrbOrder + 1;
                    if (text.font != null) renderer.sharedMaterial = text.font.material;
                    marker = new Marker { Root = root, Ring = ring, Label = label.transform };
                    _markers.Add(a.Id, marker);
                }
                marker.Root.transform.position = ViewMath.ToWorld(a.Position);
                UpdateMarkerBody(marker, a.Kind);
                if (marker.Label != null)
                {
                    marker.Label.position = marker.BodySprite != null
                        ? CameraRig.Above(marker.Root.transform.position, marker.BodyHeight + 0.25f)
                        : marker.Root.transform.position;
                    marker.Label.rotation = marker.BodySprite != null ? CameraRig.Upright : Quaternion.identity;
                }
                marker.Ring.transform.localRotation = Quaternion.Euler(0, 0, Time.unscaledTime * 12f);
            }
            _stale.Clear();
            foreach (var pair in _markers) if (!_seen.Contains(pair.Key)) _stale.Add(pair.Key);
            for (int i = 0; i < _stale.Count; i++)
            {
                Destroy(_markers[_stale[i]].Root);
                _markers.Remove(_stale[i]);
            }
        }

        private Sprite ThemedAltarSprite()
        {
            if (_ctx == null) return null;
            if (_ctx.Plane.Active == PlaneId.Volcano)
                return WorldArtResources.Load("1世界/地图装饰（立体）/任务地点");
            if (_ctx.Plane.Active == PlaneId.Ocean)
                return WorldArtResources.Load("2世界/地图装饰（立体）/任务地点");
            return null;
        }

        private void UpdateMarkerBody(Marker marker, AltarKind kind)
        {
            Sprite sprite = ThemedAltarSprite();
            float width = Mathf.Max(0.1f, themedWidth);
            if (marker.Body != null && marker.BodySprite == sprite && Mathf.Approximately(marker.BodyWidth, width)) return;
            if (marker.Body != null)
            {
                marker.Body.SetActive(false);
                Destroy(marker.Body);
            }
            marker.BodySprite = sprite;
            marker.BodyWidth = width;
            marker.BodyHeight = 0f;
            if (sprite == null)
            {
                SpriteRenderer fallback = WorldSprite("Paper pedestal", marker.Root.transform, PaperUI.Prim("card_fill"), PaperUI.Paper, ViewMath.OrbOrder);
                Size(fallback, 1.05f, .7f);
                fallback.transform.localRotation = Quaternion.Euler(0, 0, 12f * (int)kind);
                marker.Body = fallback.gameObject;
                return;
            }
            SpriteRenderer body = WorldSprite("World task altar", marker.Root.transform, sprite, Color.white, ViewMath.OrbOrder);
            marker.Body = body.gameObject;
            float scaleX = width / Mathf.Max(.001f, sprite.bounds.size.x);
            float wantedH = Mathf.Max(0f, themedHeight);
            float scaleY = wantedH > 0.01f ? wantedH / Mathf.Max(.001f, sprite.bounds.size.y) : scaleX;
            body.transform.localScale = new Vector3(scaleX, scaleY, 1f);
            marker.BodyHeight = sprite.bounds.size.y * scaleY;
            // No Obstacle or Collider is added; altar interaction/placement rules remain unchanged.
            body.gameObject.AddComponent<StandUpSprite>();
        }

        private void SyncCircle(AltarTrialState trial)
        {
            if (_trialCircle == null && trial != null)
            {
                var go = new GameObject("Altar Moving Circle");
                go.transform.SetParent(_worldRoot, false);
                _trialCircle = go.AddComponent<LineRenderer>();
                _trialCircle.useWorldSpace = true;
                _trialCircle.loop = true; _trialCircle.positionCount = 96;
                _trialCircle.startWidth = _trialCircle.endWidth = .08f;
                _trialCircle.startColor = _trialCircle.endColor = new Color(.4f, 1f, .7f, .9f);
                _trialCircle.sortingOrder = ViewMath.OrbOrder - 2;
                if (_material != null) _trialCircle.sharedMaterial = _material;
            }
            if (_trialCircle == null) return;
            _trialCircle.gameObject.SetActive(trial != null);
            if (trial == null) return;
            for (int i = 0; i < 96; i++)
            {
                float angle = i * Mathf.PI * 2f / 96f;
                _trialCircle.SetPosition(i, ViewMath.ToWorld(trial.CirclePosition) + new Vector3(Mathf.Cos(angle), Mathf.Sin(angle), 0f) * _ctx.Config.Altar.CircleRadius);
            }
        }

        private SpriteRenderer WorldSprite(string name, Transform parent, Sprite sprite, Color color, int order)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var renderer = go.AddComponent<SpriteRenderer>(); renderer.sprite = sprite; renderer.color = color; renderer.sortingOrder = order;
            if (_material != null) renderer.sharedMaterial = _material;
            return renderer;
        }
        private static void Size(SpriteRenderer renderer, float width, float height)
        {
            Vector3 bounds = renderer.sprite != null ? renderer.sprite.bounds.size : Vector3.one;
            renderer.transform.localScale = new Vector3(width / Mathf.Max(.001f, bounds.x), height / Mathf.Max(.001f, bounds.y), 1f);
        }
        private void ClearMarkers()
        {
            foreach (var marker in _markers.Values) if (marker.Root != null) Destroy(marker.Root);
            _markers.Clear();
            if (_trialCircle != null) { Destroy(_trialCircle.gameObject); _trialCircle = null; }
        }

        private void EnsureUI()
        {
            if (_canvasRoot != null) return;
            MobilePlatform.EnsureEventSystem();
            _canvasRoot = new GameObject("Altar UI", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            _canvasRoot.transform.SetParent(transform, false);
            Canvas canvas = _canvasRoot.GetComponent<Canvas>(); canvas.renderMode = RenderMode.ScreenSpaceOverlay; canvas.sortingOrder = 95;
            CanvasScaler scaler = _canvasRoot.GetComponent<CanvasScaler>(); scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080); scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
            var safe = new GameObject("Safe area", typeof(RectTransform)); safe.transform.SetParent(_canvasRoot.transform, false);
            _safe = (RectTransform)safe.transform; Stretch(_safe); MobileSafeArea.Attach(_safe);
            var design = new GameObject("Fitted content", typeof(RectTransform)); design.transform.SetParent(_safe, false);
            _design = (RectTransform)design.transform; _design.anchorMin = _design.anchorMax = _design.pivot = new Vector2(.5f, .5f); _design.sizeDelta = new Vector2(1920, 1080);
            _toast = Text("Altar outcome", _design, new Vector2(0, 180), new Vector2(1000, 140), 38);
            _toast.gameObject.SetActive(false);
            BuildPrompt();
            Image trial = Panel("Trial", _design, new Vector2(.5f, 1f), new Vector2(0, -290), new Vector2(800, 150), Color.clear, false);   // 12/03：试炼状态条不要底卡
            _trial = trial.gameObject;
            _trialText = Text("Progress", trial.transform, Vector2.zero, new Vector2(760, 100), 28);
            Image track = Panel("Track", trial.transform, new Vector2(.5f, .5f), new Vector2(0, -58), new Vector2(680, 15), PaperUI.Track, false);
            _progress = Panel("Fill", track.transform, new Vector2(.5f, .5f), Vector2.zero, new Vector2(680, 15), PaperUI.Purple, false);
            _progress.sprite = PaperUI.Prim("pill_fill");
            _progress.type = Image.Type.Filled; _progress.fillMethod = Image.FillMethod.Horizontal;
            Image dim = Panel("Confirmation blocker", _canvasRoot.transform, new Vector2(.5f, .5f), Vector2.zero, Vector2.zero, new Color(0, 0, 0, .65f), true);
            Stretch(dim.rectTransform); _modal = dim.gameObject;
            var modalSafe = new GameObject("Safe confirmation", typeof(RectTransform)); modalSafe.transform.SetParent(dim.transform, false);
            RectTransform safeRect = (RectTransform)modalSafe.transform; Stretch(safeRect); MobileSafeArea.Attach(safeRect);
            Image card = Panel("Confirm card", safeRect, new Vector2(.5f, .5f), Vector2.zero, new Vector2(1000, 540), PaperUI.Paper, true);
            card.gameObject.AddComponent<AltarModalFit>();
            _modalTitle = Text("Confirm title", card.transform, new Vector2(0, 200), new Vector2(920, 70), 38);
            _modalTerms = Text("Confirm terms", card.transform, new Vector2(0, 25), new Vector2(900, 260), 30);
            _confirm = Button("Confirm", card.transform, MobilePlatform.IsTouchUI ? "同意" : "同意 [E]", new Vector2(-220, -205), ConfirmTrade);
            Button("Cancel", card.transform, "取消", new Vector2(220, -205), CloseConfirmation);
            _prompt.SetActive(false); _trial.SetActive(false); _modal.SetActive(false);
        }

        private void BuildPrompt()
        {
            Image paper, line;
            _promptRect = PaperUI.Card(_design, "Nearby terms", 0f, 0f, 860f, 216f,
                PaperUI.Paper, PaperUI.Ink, true, out paper, out line);
            _prompt = _promptRect.gameObject;
            _promptRect.anchorMin = _promptRect.anchorMax = new Vector2(.5f, 0f);
            _promptRect.pivot = new Vector2(.5f, 0f);
            _promptRect.anchoredPosition = new Vector2(0f, 256f);
            Stretch(paper.rectTransform); Stretch(line.rectTransform);
            RectTransform shadow = (RectTransform)_promptRect.Find("投影");
            Stretch(shadow); shadow.offsetMin = shadow.offsetMax = new Vector2(3f, -5f);
            RectTransform badge = PaperUI.Circle(_promptRect, "祭坛编号", 52f, 42f, 56f, PaperUI.PurpleLight, PaperUI.Ink);
            _promptId = PaperUI.Txt(badge, "编号", "", 22, PaperUI.Ink, true, TextAnchor.MiddleCenter, 0f, 0f, 56f, 56f);
            _promptTitle = PaperUI.Para(_promptRect, "Altar", "", 28, 20, PaperUI.Ink,
                TextAnchor.MiddleLeft, 96f, 10f, 574f, 56f);
            RectTransform kind = PaperUI.Card(_promptRect, "类别", 690f, 20f, 146f, 34f,
                PaperUI.PurpleLight, PaperUI.Ink, false, out _promptKindPaper, out line);
            _promptKind = PaperUI.Txt(kind, "文字", "", 18, PaperUI.Ink, false,
                TextAnchor.MiddleCenter, 0f, 0f, 146f, 34f);
            _promptRunningHint = PaperUI.Txt(_promptRect, "任务提示", "", 15, PaperUI.Ink2, false,
                TextAnchor.MiddleCenter, 680f, 55f, 166f, 24f);
            RectTransform details = PaperUI.Node("任务与奖励", _promptRect);
            PaperUI.Local(details, 0f, 0f, 860f, 216f);
            _promptDetails = details.gameObject;
            PaperUI.Img(details, "分隔线", PaperUI.Prim("pill_fill"), PaperUI.Track, 24f, 76f, 812f, 3f);
            PaperUI.Txt(details, "任务标签", "任务", 20, PaperUI.Ink2, false,
                TextAnchor.MiddleLeft, 24f, 88f, 56f, 32f);
            _terms = PaperUI.Para(details, "Terms", "", 22, 16, PaperUI.Ink,
                TextAnchor.MiddleLeft, 92f, 84f, 520f, 52f);
            PaperUI.Txt(details, "奖励标签", "奖励", 20, PaperUI.Purple, false,
                TextAnchor.MiddleLeft, 24f, 146f, 56f, 32f);
            _promptReward = PaperUI.Para(details, "Reward", "", 22, 16, PaperUI.Ink,
                TextAnchor.MiddleLeft, 92f, 140f, 520f, 56f);
            RectTransform action = PaperUI.Card(details, "Interact", 644f, 104f, 192f, 72f,
                PaperUI.Gold, PaperUI.Ink, true, out _interactPaper, out line);
            _interact = PaperUI.Click(_interactPaper, InteractNearest);
            _interactLabel = PaperUI.Para(action, "Label", "开始试炼", 27, 20, PaperUI.Ink,
                TextAnchor.MiddleCenter, 8f, 8f, 136f, 56f);
            _promptKey = PaperUI.Keycap(action, "E", 150f, 20f, 32f, true).gameObject;
            _reason = PaperUI.Para(details, "Reason", "", 16, 12, PaperUI.Ink2,
                TextAnchor.MiddleCenter, 638f, 180f, 204f, 30f);
        }

        private static Image Panel(string name, Transform parent, Vector2 anchor, Vector2 pos, Vector2 size, Color color, bool block)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image)); go.transform.SetParent(parent, false);
            var rect = (RectTransform)go.transform; rect.anchorMin = rect.anchorMax = anchor; rect.pivot = new Vector2(.5f, .5f); rect.anchoredPosition = pos; rect.sizeDelta = size;
            Image image = go.GetComponent<Image>(); image.color = color; image.raycastTarget = block; return image;
        }
        private static Text Text(string name, Transform parent, Vector2 pos, Vector2 size, int fontSize)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Text)); go.transform.SetParent(parent, false);
            var rect = (RectTransform)go.transform; rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(.5f, .5f); rect.anchoredPosition = pos; rect.sizeDelta = size;
            Text text = go.GetComponent<Text>(); text.font = PaperUI.Cn; text.color = PaperUI.Ink; text.fontSize = fontSize;
            text.alignment = TextAnchor.MiddleCenter; text.raycastTarget = false; text.resizeTextForBestFit = true; text.resizeTextMinSize = Mathf.Max(16, fontSize - 6); text.resizeTextMaxSize = fontSize;
            return text;
        }
        private static Button Button(string name, Transform parent, string label, Vector2 pos, UnityEngine.Events.UnityAction action)
        {
            Image image = Panel(name, parent, new Vector2(.5f, .5f), pos, new Vector2(280, 64), PaperUI.Leather, true);
            Button button = image.gameObject.AddComponent<Button>(); button.targetGraphic = image;
            button.navigation = new Navigation { mode = Navigation.Mode.None }; button.onClick.AddListener(action);
            Text text = Text("Label", image.transform, Vector2.zero, new Vector2(270, 60), 28); text.color = PaperUI.Paper; text.text = label;
            return button;
        }
        private static void Stretch(RectTransform rect) { rect.anchorMin = Vector2.zero; rect.anchorMax = Vector2.one; rect.offsetMin = rect.offsetMax = Vector2.zero; }
    }

    internal sealed class AltarModalFit : MonoBehaviour
    {
        private void LateUpdate()
        {
            RectTransform rect = (RectTransform)transform;
            var parent = rect.parent as RectTransform;
            if (parent != null) rect.localScale = Vector3.one * Mathf.Min(1f, Mathf.Min(parent.rect.width / 1040f, parent.rect.height / 580f));
        }
    }
}
