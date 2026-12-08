using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using UnityEngine.SceneManagement;
using Turn.Core;

namespace Turn.View
{
    /// <summary>
    /// 数值面板（IMGUI，不依赖任何 UI 预制体 / 字体资源）。两种用法：
    ///   · 数值面板场景 TurnTuning（standalone = true）：一直显示，“保存” / “保存并开始游戏”；
    ///   · 游戏场景 TurnGame（GameManager 自动挂上，standalone = false）：F1 打开 / 关闭，打开时游戏暂停，
    ///     “保存并重开本局”立刻用新数值重开。
    /// 每个参数一行：拖动滑条，或者直接在右边输入框里输数字（可以超出滑条范围，但不低于下限）。
    /// 数值存到 TurnTuningStore（编辑器里是 Assets/Turn/Resources/TurnTuning.json），开局时覆盖 Inspector 数值。
    /// 历史记录：每次保存（有改动时）自动记一条完整快照 + 改动明细（TurnTuningHistory），
    /// 「历史记录」页可以展开看改了什么、和当前面板对比、载入某一版（载入后要再保存才生效）、删除。
    /// 剪贴板（11/28，TurnTuningClipboard）：「复制全部」/「复制改动项」（和默认值不同的字段）；
    /// 「从剪贴板读取」先列出会改哪些项，确认后载入面板（只覆盖剪贴板里有的字段，要再保存才生效）。
    /// </summary>
    public sealed class TurnTuningPanel : MonoBehaviour
    {
        [Tooltip("显示屏幕角落的 F1 常驻提示；不影响快捷键功能")]
        [SerializeField] private bool showShortcutHint;
        [Tooltip("勾选 = 数值面板场景（一直显示，带“开始游戏”）；不勾 = 游戏内浮层（F1 开关）")]
        [SerializeField] private bool standalone;
        [SerializeField] private string gameScene = TurnTuningStore.GameSceneName;

        private TurnTuningFile _file;
        private bool _open;
        private bool _dirty;
        private Vector2 _scroll;
        private string _status = "";
        private float _statusTime = -10f;
        private readonly Dictionary<string, string> _text = new Dictionary<string, string>();
        private readonly Dictionary<string, bool> _folds = new Dictionary<string, bool>();
        private readonly List<KeyValuePair<string, bool>> _foldRequests = new List<KeyValuePair<string, bool>>();
        private Action _restart;
        private Func<TurnTuningData> _capture;

        // 历史记录
        private TurnTuningHistoryFile _history;
        private TurnTuningData _lastSaved;
        private bool _lastSavedUse = true;
        private string _saveNote = "";
        private bool _showHistory;
        private bool _showHistoryNext;
        private Vector2 _historyScroll;
        private int _pendingLoad = -1;
        private int _pendingDelete = -1;
        private int _pendingCompare = -1;
        private int _compareIndex = -1;
        private string _compareText = "";
        private int _unsavedCount;
        private float _unsavedCountTime = -10f;
        private GUIStyle _wrap;

        // 剪贴板（11/28）：读取后先预览改动，确认才载入
        private bool _clipOpen;
        private TurnTuningData _clipData;
        private int _clipCount;
        private string _clipText = "";
        private Vector2 _clipScroll;
        private bool _pendingClipRead;
        private bool _pendingClipApply;
        private bool _pendingClipCancel;

        private GUIStyle _title;
        private GUIStyle _header;
        private GUIStyle _label;
        private GUIStyle _hint;
        private GUIStyle _panel;
        private Texture2D _panelTex;

        /// <summary>面板是否正在显示（游戏内打开时 GameManager 暂停模拟、屏蔽玩法输入）。</summary>
        public bool IsOpen { get { return standalone || _open; } }

        /// <summary>GameManager 调用：游戏内模式。restart = 重开本局；capture = 从场景 Inspector 读取当前数值。</summary>
        public void SetupInGame(Action restart, Func<TurnTuningData> capture)
        {
            standalone = false;
            _restart = restart;
            _capture = capture;
        }

        private void Start()
        {
            if (standalone) Reload();
        }

        private void OnDestroy()
        {
            if (_panelTex != null) Destroy(_panelTex);
        }

        private void SetOpen(bool open)
        {
            _open = open;
            if (!open) CameraFollow.Preview = null; // 关闭面板：相机回到本局开局时的参数
            if (!open) PlayerController.ArtPreview = null; // 主角外观同理
            if (!open) ThreatView.Preview = null; // 敌弹视觉判定同理（12/01）
            if (!open) EdgeIndicatorHud.Preview = null;
            GUIUtility.keyboardControl = 0;
            if (open) Reload();
        }

        private void Reload()
        {
            _file = TurnTuningStore.Load();
            bool fromDisk = _file != null;
            if (_file == null)
            {
                _file = new TurnTuningFile();
                TurnTuningData captured = _capture != null ? _capture() : null;
                _file.values = captured ?? new TurnTuningData();
                _file.defaults = _file.values.Clone();
                SetStatus(captured != null ? "已从场景 Inspector 读取当前数值" : "还没有存档：先运行一次 TurnGame，或用菜单 Turn → 数值面板：从 TurnGame 读取");
            }
            _text.Clear();
            _dirty = false;
            // 历史记录：「上一次保存」= 磁盘上这份；从来没保存过时为 null（下一次保存记为「首次保存」）
            _lastSaved = fromDisk ? _file.values.Clone() : null;
            _lastSavedUse = _file.useTuning;
            _history = TurnTuningHistory.Load();
            _clipOpen = false;
            _clipData = null;
        }

        private void SetStatus(string text)
        {
            _status = text;
            _statusTime = Time.unscaledTime;
        }

        private bool SaveNow()
        {
            Sanitize(_file.values);
            bool ok = TurnTuningStore.Save(_file);
            SetStatus(ok ? "已保存：" + TurnTuningStore.SavePath : "保存失败，详见 Console");
            if (!ok) return false;
            _dirty = false;

            // 历史记录：和上一次保存相比有改动才记
            if (_history == null) _history = TurnTuningHistory.Load();
            bool changed = _lastSaved == null || _lastSavedUse != _file.useTuning || TurnTuningHistory.CountDiff(_lastSaved, _file.values) > 0;
            if (changed)
            {
                TurnTuningHistoryEntry entry = TurnTuningHistory.Record(_history, _lastSaved, _file.values, _file.useTuning, _lastSavedUse,
                    (_saveNote ?? "").Trim());
                if (entry != null)
                    SetStatus("已保存并记入历史（" + (entry.changeCount < 0 ? "首次保存" : "改了 " + entry.changeCount + " 项") + "）");
            }
            _lastSaved = _file.values.Clone();
            _lastSavedUse = _file.useTuning;
            _saveNote = "";
            _compareIndex = -1;
            return true;
        }

        private void LoadScene(string sceneName)
        {
            if (Application.CanStreamedLevelBeLoaded(sceneName)) SceneManager.LoadScene(sceneName);
            else SetStatus("场景 " + sceneName + " 不在 Build Settings 里");
        }

        // ================================================================
        // 绘制
        // ================================================================

        private void OnGUI()
        {
            Event e = Event.current;
            if (!standalone && e.type == EventType.KeyDown && e.keyCode == KeyCode.F1)
            {
                SetOpen(!_open);
                e.Use();
                return; // 控件数量变了：这一轮不再画，下一帧 Layout 重新排版
            }
            if (e.type == EventType.Layout && _foldRequests.Count > 0)
            {
                // 折叠 / 展开只在 Layout 阶段生效，保证同一帧里各事件的控件数量一致
                for (int i = 0; i < _foldRequests.Count; i++) _folds[_foldRequests[i].Key] = _foldRequests[i].Value;
                _foldRequests.Clear();
            }
            if (e.type == EventType.Layout) ApplyHistoryRequests();
            if (e.type == EventType.Layout) ApplyClipboardRequests();

            EnsureStyles();
            float scale = Mathf.Clamp(Screen.height / 820f, 1f, 3f);
            Matrix4x4 oldMatrix = GUI.matrix;
            GUI.matrix = Matrix4x4.TRS(Vector3.zero, Quaternion.identity, new Vector3(scale, scale, 1f));
            float w = Screen.width / scale;
            float h = Screen.height / scale;

            if (!IsOpen)
            {
                if (showShortcutHint) GUI.Label(new Rect(w - 150f, h - 26f, 140f, 22f), "F1：数值面板", _hint);
                GUI.matrix = oldMatrix;
                return;
            }
            if (_file == null) Reload();
            // 相机 / 2.5D 视角：面板打开时实时预览正在编辑的参数（不保存也能看效果）
            if (!standalone && _file.values != null) CameraFollow.Preview = _file.useTuning ? _file.values.camera : null;
            if (!standalone && _file.values != null) PlayerController.ArtPreview = _file.useTuning ? _file.values.playerArt : null;
            if (!standalone && _file.values != null) ThreatView.Preview = _file.useTuning ? _file.values.threatView : null;
            if (!standalone && _file.values != null) EdgeIndicatorHud.Preview = _file.useTuning ? _file.values.edgeIndicators : null;

            float pw = Mathf.Min(680f, w - 20f);
            Rect r = new Rect((w - pw) * 0.5f, 10f, pw, h - 20f);
            GUI.Box(r, GUIContent.none, _panel);
            GUILayout.BeginArea(new Rect(r.x + 12f, r.y + 8f, r.width - 24f, r.height - 16f));
            DrawToolbar();
            if (_showHistory)
            {
                _historyScroll = GUILayout.BeginScrollView(_historyScroll);
                DrawHistory();
            }
            else
            {
                _scroll = GUILayout.BeginScrollView(_scroll);
                DrawFields(_file.values);
            }
            GUILayout.Space(10f);
            GUILayout.EndScrollView();
            GUILayout.EndArea();

            GUI.matrix = oldMatrix;
        }

        private void DrawToolbar()
        {
            GUILayout.Label(standalone ? "Turn 数值面板" : "Turn 数值面板（游戏已暂停 · F1 关闭）", _title);

            bool use = GUILayout.Toggle(_file.useTuning, " 使用面板数值（关闭 = 完全使用场景 / Prefab 上的 Inspector 数值）");
            if (use != _file.useTuning)
            {
                _file.useTuning = use;
                _dirty = true;
            }

            bool showObstacles = GUILayout.Toggle(Obstacle.ShowDebug, " 显示遮挡物判定框（调试，F2 同效；红 = 实体，黄 = 只挡人，蓝 = 只挡弹；不保存）");
            if (showObstacles != Obstacle.ShowDebug) Obstacle.ShowDebug = showObstacles;
            ThreatView.ShowHitboxes = GUILayout.Toggle(ThreatView.ShowHitboxes, " 显示受击 / 攻击判定圈（调试，F2 同效；绿 = 玩家受击，橙 = 怪物碰撞，红 = 敌弹；不保存）");

            GUILayout.BeginHorizontal();
            if (standalone)
            {
                if (GUILayout.Button("保存", GUILayout.Height(28f))) SaveNow();
                if (GUILayout.Button("保存并开始游戏", GUILayout.Height(28f)) && SaveNow()) LoadScene(gameScene);
            }
            else
            {
                if (GUILayout.Button("保存并重开本局", GUILayout.Height(28f)) && SaveNow())
                {
                    SetOpen(false);
                    if (_restart != null) _restart();
                }
                if (GUILayout.Button("关闭（不保存）", GUILayout.Height(28f))) SetOpen(false);
            }
            if (GUILayout.Button("恢复默认值", GUILayout.Height(28f)))
            {
                _file.values = _file.defaults != null ? _file.defaults.Clone() : new TurnTuningData();
                ClearEdits();
                SetStatus("已恢复默认值（还没保存）");
            }
            if (!standalone && _capture != null && GUILayout.Button("从 Inspector 读取", GUILayout.Height(28f)))
            {
                _file.values = _capture();
                ClearEdits();
                SetStatus("已读取场景 / Prefab 上的 Inspector 数值（还没保存）");
            }
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal();
            GUILayout.Label("本次保存备注", _label, GUILayout.Width(90f));
            _saveNote = GUILayout.TextField(_saveNote ?? "", 60, GUILayout.ExpandWidth(true));
            int count = _history != null ? _history.entries.Count : 0;
            if (GUILayout.Button(_showHistoryNext ? "返回参数" : "历史记录（" + count + "）", GUILayout.Width(120f), GUILayout.Height(22f)))
            {
                _showHistoryNext = !_showHistoryNext;
                GUIUtility.keyboardControl = 0;
            }
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal();
            if (GUILayout.Button("复制全部", GUILayout.Height(24f))) CopyAllToClipboard();
            if (GUILayout.Button("复制改动项", GUILayout.Height(24f))) CopyChangesToClipboard();
            if (GUILayout.Button("从剪贴板读取", GUILayout.Height(24f))) _pendingClipRead = true;
            GUILayout.EndHorizontal();

            string line = Time.unscaledTime - _statusTime < 4f ? _status : (_dirty ? "有未保存的修改" : "拖动滑条或直接输入数字；保存后下一局生效");
            GUILayout.Label(line, _hint);
            if (_clipOpen) DrawClipboardPreview();
        }

        // ================================================================
        // 剪贴板
        // ================================================================

        private void CopyAllToClipboard()
        {
            Sanitize(_file.values);
            TurnTuningClipboard.CopyAll(_file.values);
            SetStatus("已复制全部数值到剪贴板（面板当前值，包括还没保存的修改）");
        }

        private void CopyChangesToClipboard()
        {
            Sanitize(_file.values);
            int count = TurnTuningClipboard.CopyChanges(_file.values, _file.defaults);
            SetStatus(count > 0 ? "已复制 " + count + " 项改动到剪贴板（和默认值相比，包括还没保存的修改）"
                                : "当前数值和默认值完全一样，没有改动项可以复制");
        }

        /// <summary>读取 / 载入 / 取消都会改变控件数量：只在 Layout 阶段执行。</summary>
        private void ApplyClipboardRequests()
        {
            if (_file == null) { _pendingClipRead = _pendingClipApply = _pendingClipCancel = false; return; }
            if (_pendingClipRead)
            {
                ReadClipboard();
                GUIUtility.keyboardControl = 0;
            }
            if (_pendingClipApply && _clipData != null)
            {
                _file.values = _clipData;
                ClearEdits();
                SetStatus("已载入剪贴板数值（改了 " + _clipCount + " 项，还没保存，保存后生效）");
                _clipOpen = false;
                _clipData = null;
            }
            if (_pendingClipCancel)
            {
                _clipOpen = false;
                _clipData = null;
            }
            _pendingClipRead = _pendingClipApply = _pendingClipCancel = false;
        }

        private void ReadClipboard()
        {
            TurnTuningClipboard.ReadResult r = TurnTuningClipboard.Read(_file.values);
            if (!string.IsNullOrEmpty(r.Error))
            {
                _clipOpen = false;
                _clipData = null;
                SetStatus(r.Error);
                return;
            }
            var lines = new List<string>();
            TurnTuningHistory.Diff(_file.values, r.Data, lines);
            if (lines.Count == 0 && r.Ignored.Count == 0)
            {
                _clipOpen = false;
                _clipData = null;
                SetStatus("剪贴板里的数值和当前面板完全相同");
                return;
            }
            _clipCount = lines.Count;
            _clipData = lines.Count > 0 ? r.Data : null;
            string text = "来源：" + r.Source;
            if (lines.Count > 0) text += "\n" + TurnTuningHistory.Join(lines, TurnTuningHistory.MaxDetailLines);
            if (r.Ignored.Count > 0) text += "\n\n跳过 " + r.Ignored.Count + " 项（不会载入）：\n" + TurnTuningHistory.Join(r.Ignored, 20);
            _clipText = text;
            _clipScroll = Vector2.zero;
            _clipOpen = true;
        }

        private void DrawClipboardPreview()
        {
            GUILayout.BeginVertical(GUI.skin.box);
            GUILayout.Label(_clipCount > 0 ? "剪贴板数值：会改 " + _clipCount + " 项（载入后还要点保存才生效）" : "剪贴板数值：和当前面板没有差别", _label);
            _clipScroll = GUILayout.BeginScrollView(_clipScroll, GUILayout.Height(170f));
            GUILayout.Label(_clipText, _wrap);
            GUILayout.EndScrollView();
            GUILayout.BeginHorizontal();
            if (_clipCount > 0 && GUILayout.Button("载入到面板", GUILayout.Height(24f))) _pendingClipApply = true;
            if (GUILayout.Button(_clipCount > 0 ? "取消" : "关闭", GUILayout.Height(24f))) _pendingClipCancel = true;
            GUILayout.EndHorizontal();
            GUILayout.EndVertical();
        }

        // ================================================================
        // 历史记录
        // ================================================================

        /// <summary>切换页面 / 载入 / 删除 / 对比都会改变控件数量：只在 Layout 阶段执行。</summary>
        private void ApplyHistoryRequests()
        {
            _showHistory = _showHistoryNext;
            if (_history == null) return;
            List<TurnTuningHistoryEntry> list = _history.entries;
            if (_pendingLoad >= 0 && _pendingLoad < list.Count && _file != null)
            {
                TurnTuningHistoryEntry entry = list[_pendingLoad];
                _file.values = entry.values != null ? entry.values.Clone() : new TurnTuningData();
                _file.useTuning = entry.useTuning;
                ClearEdits();
                _showHistory = _showHistoryNext = false;
                SetStatus("已载入 " + entry.time + " 的数值（还没保存，保存后生效）");
            }
            if (_pendingDelete >= 0 && _pendingDelete < list.Count)
            {
                list.RemoveAt(_pendingDelete);
                TurnTuningHistory.Save(_history);
                _compareIndex = -1;
                SetStatus("已删除一条历史记录");
            }
            if (_pendingCompare >= 0 && _pendingCompare < list.Count && _file != null)
            {
                if (_compareIndex == _pendingCompare) _compareIndex = -1; // 再点一次收起
                else
                {
                    _compareIndex = _pendingCompare;
                    var lines = new List<string>();
                    TurnTuningHistory.Diff(list[_compareIndex].values, _file.values, lines);
                    _compareText = lines.Count == 0 ? "和当前面板完全相同" : "从这一版到当前面板（" + lines.Count + " 项）：\n" + TurnTuningHistory.Join(lines, TurnTuningHistory.MaxDetailLines);
                }
            }
            _pendingLoad = _pendingDelete = _pendingCompare = -1;
        }

        private void DrawHistory()
        {
            if (_history == null) _history = TurnTuningHistory.Load();
            List<TurnTuningHistoryEntry> list = _history.entries;
            GUILayout.Label("每次保存（有改动时）自动记一条，最多 " + TurnTuningHistory.MaxEntries + " 条。载入某一版后要再保存才生效。", _hint);
            GUILayout.Label("文件：" + TurnTuningHistory.FilePath, _hint);
            if (_lastSaved != null)
            {
                // 「当前面板 vs 上次保存」每秒最多算一次
                if (Event.current.type == EventType.Layout && Time.unscaledTime - _unsavedCountTime > 1f)
                {
                    _unsavedCountTime = Time.unscaledTime;
                    _unsavedCount = TurnTuningHistory.CountDiff(_lastSaved, _file.values);
                }
                GUILayout.Label(_unsavedCount > 0 ? "当前面板比上次保存多改了 " + _unsavedCount + " 项（还没保存）" : "当前面板和上次保存一致", _label);
            }
            if (list.Count == 0)
            {
                GUILayout.Space(8f);
                GUILayout.Label("还没有历史记录：改完参数点保存就会记下第一条。", _label);
                return;
            }

            for (int i = list.Count - 1; i >= 0; i--)
            {
                TurnTuningHistoryEntry entry = list[i];
                string title = (i == list.Count - 1 ? "【最新】" : "") + entry.time
                               + (string.IsNullOrEmpty(entry.note) ? "" : "  「" + entry.note + "」")
                               + "  " + (entry.changeCount < 0 ? "首次保存" : "改了 " + entry.changeCount + " 项")
                               + (entry.useTuning ? "" : "（面板数值关闭）");
                if (Section("hist." + entry.time + "#" + i, title, false))
                {
                    GUILayout.Label(entry.changeCount < 0 ? "首次保存，没有可比较的上一版。" :
                        (string.IsNullOrEmpty(entry.changes) ? "（只改了开关）" : entry.changes), _wrap);
                    GUILayout.BeginHorizontal();
                    if (GUILayout.Button("载入这一版", GUILayout.Height(24f))) _pendingLoad = i;
                    if (GUILayout.Button(_compareIndex == i ? "收起对比" : "和当前面板对比", GUILayout.Height(24f))) _pendingCompare = i;
                    if (GUILayout.Button("删除", GUILayout.Width(60f), GUILayout.Height(24f))) _pendingDelete = i;
                    GUILayout.EndHorizontal();
                    if (_compareIndex == i) GUILayout.Label(_compareText, _wrap);
                }
            }
        }

        private void ClearEdits()
        {
            _text.Clear();
            _dirty = true;
            GUIUtility.keyboardControl = 0;
        }

        private void DrawFields(TurnTuningData d)
        {
            if (Section("edgeIndicators", "屏幕边缘指引 · 空间锚 / Boss（只影响画面）"))
            {
                if (d.edgeIndicators == null) d.edgeIndicators = new EdgeIndicatorSettings();
                EdgeIndicatorSettings e = d.edgeIndicators;
                e.enabled = Toggle("启用纸片徽章指引", e.enabled);
                e.diameter = F("edge.diameter", "圆形徽章直径", e.diameter, 40f, 120f);
                e.margin = F("edge.margin", "与屏幕安全边缘的间距", e.margin, 8f, 80f);
                e.spacing = F("edge.spacing", "徽章之间的间距", e.spacing, 4f, 48f);
                e.smoothSpeed = F("edge.smooth", "沿边缘移动速度", e.smoothSpeed, 1f, 30f);
                e.fadeSpeed = F("edge.fade", "显示 / 隐藏速度", e.fadeSpeed, 1f, 20f);
                GUILayout.Label("只指引最新空间锚和存活 Boss；进入画面后淡出，自动避让现有 HUD。", _hint);
            }
            if (Section("camera", "相机 / 2.5D 视角（只影响画面；面板打开时实时预览，保存后下一局沿用）"))
            {
                // 旧存档没有这一组（version = 0）：换成默认值 = 原来的正俯视
                if (d.camera == null || d.camera.version <= 0) d.camera = new CameraRigSettings();
                CameraRigSettings c = d.camera;
                c.pitch = F("cam.pitch", "倾斜角（度，0 = 原来的正俯视）", c.pitch, 0f, 70f);
                c.perspective = Toggle("透视投影（近大远小；关 = 正交）", c.perspective);
                // 三行一直显示（IMGUI 同一帧里控件数量不能变）
                c.orthographicSize = F("cam.size", "正交：画面半高（原来 7）", c.orthographicSize, 2f, 30f);
                c.fieldOfView = F("cam.fov", "透视：竖直视角（度）", c.fieldOfView, 10f, 90f);
                c.distance = F("cam.dist", "透视：相机距离（越大越远）", c.distance, 3f, 80f);
                c.lookAhead = F("cam.ahead", "注视点往前（地图上方）偏移", c.lookAhead, -5f, 5f);
                c.edgePadding = F("cam.edgePadding", "地图外装饰带宽度（关闭装饰时为黑边；0关闭）", c.edgePadding, 0f, 12f);
                c.standUp = Toggle("倾斜时玩家 / 怪物立起来面向镜头", c.standUp);
                c.standLift = F("cam.lift", "立起物体离地高度", c.standLift, -1f, 2f);
                c.depthSort = Toggle("倾斜时按前后遮挡（画面靠下的挡住靠上的）", c.depthSort);
                c.hardFollow = Toggle("硬跟随（玩家永远在画面正中，原作做法；关 = 按灵敏度平滑）", c.hardFollow);
                c.sharpness = F("cam.sharp", "跟随灵敏度（硬跟随关闭时）", c.sharpness, 0.5f, 30f);
                GUILayout.Label("—— 纸片角色（倾斜且立起来时生效）——", _wrap);
                c.vertical = Toggle("竖直站立（立牌垂直于地面，原作做法；关 = 正对镜头）", c.vertical);
                c.stretch = Toggle("竖直站立时竖向拉长 1/sin(倾斜角)（45° = √2）", c.stretch);
                c.autoFoot = Toggle("自动脚底（贴图底边落在地面上）", c.autoFoot);
                c.paperTurn = Toggle("纸片翻面（转身时绕竖轴转过去，代替左右镜像）", c.paperTurn);
                c.playerTurnSpeed = F("cam.pTurn", "玩家转身速度（度/秒，原作 270）", c.playerTurnSpeed, 30f, 2000f);
                c.monsterTurnSpeed = F("cam.mTurn", "怪物转身速度（度/秒，原作 180）", c.monsterTurnSpeed, 30f, 2000f);
                c.turnAngle = F("cam.tAngle", "斜向移动多转的角度（度，原作 30）", c.turnAngle, 0f, 80f);
                c.playerDiagonalMin = F("cam.pDiagMin", "玩家斜向阈值下限（|x|，原作 0.5）", c.playerDiagonalMin, 0f, 1f);
                c.playerDiagonalMax = F("cam.pDiagMax", "玩家斜向阈值上限（原作 0.8）", c.playerDiagonalMax, 0f, 1f);
                c.monsterDiagonalMin = F("cam.mDiagMin", "怪物斜向阈值下限（原作 0.2）", c.monsterDiagonalMin, 0f, 1f);
                c.monsterDiagonalMax = F("cam.mDiagMax", "怪物斜向阈值上限（原作 0.7）", c.monsterDiagonalMax, 0f, 1f);
                GUILayout.Label("—— 脚下阴影（倾斜时；倾斜角 0 始终是圆影）——", _wrap);
                c.silhouetteShadow = Toggle("剪影投影（当前帧染黑铺在地面，翻面时跟着变窄）", c.silhouetteShadow);
                c.blobShadow = Toggle("圆形脚底阴影", c.blobShadow);
                c.shadowDirection = F("cam.shDir", "剪影倒向（度，0 = 右，90 = 画面里侧）", c.shadowDirection, -180f, 180f);
                c.shadowLength = F("cam.shLen", "剪影长度（× 角色高度）", c.shadowLength, 0f, 3f);
                c.shadowAlpha = F("cam.shAlpha", "剪影浓度", c.shadowAlpha, 0f, 1f);
                GUILayout.Label("提示：玩法判定不变（伤害范围、拾取、碰撞都还是地面上的圆）。默认照搬《通神榜》：透视 42°、俯角 45°、距离 10；视角 40° / 距离 20 ≈ 原来的正交 7。", _wrap);
            }
            if (Section("threat", "敌弹视觉判定（只影响画面；面板打开时实时预览）"))
            {
                if (d.threatView == null || d.threatView.version <= 0) d.threatView = new ThreatViewSettings();
                ThreatViewSettings t = d.threatView;
                t.elevateBullets = Toggle("2.5D 时敌弹本体抬到胸口高度、正对镜头（判定仍在地面影子处）", t.elevateBullets);
                t.bulletHeight = F("tv.height", "敌弹抬高（世界单位）", t.bulletHeight, 0f, 2f);
                t.bulletVisualScale = F("tv.scale", "敌弹实心半径 ÷ 判定半径（1.25 = 判定约占实心的 80%）", t.bulletVisualScale, 0.5f, 3f);
                t.bulletRimWidth = F("tv.rim", "敌弹品红描边宽度", t.bulletRimWidth, 0f, 0.5f);
                t.bulletShadow = Toggle("敌弹地面影子（= 真实位置，大小 = 判定半径）", t.bulletShadow);
                t.keepColorInSubspace = Toggle("亚空间灰白画面里敌弹保留原色", t.keepColorInSubspace);
                t.showHurtMarker = Toggle("玩家脚下受击圈（大小 = 受击半径，见「主角」分组）", t.showHurtMarker);
                t.laserTelegraph = Toggle("狙击械蓄力时画出激光判定带", t.laserTelegraph);
                t.chargeTelegraph = Toggle("疾冲兽蓄力时画出冲锋路径", t.chargeTelegraph);
                GUILayout.Label("毒潭按素材轮廓判定，不显示圆圈。", _hint);
                t.hitBurst = Toggle("敌弹命中 / 回到常态清弹的反馈特效", t.hitBurst);
            }
            if (Section("playerArt", "主角外观（手绘帧，只影响画面；面板打开时实时预览）"))
            {
                if (d.playerArt == null || d.playerArt.version <= 0) d.playerArt = new PlayerArtSettings();
                PlayerArtSettings pa = d.playerArt;
                pa.useArt = Toggle("使用手绘主角（关 = 白模圆形）", pa.useArt);
                pa.height = F("pa.h", "画布高度（世界单位，碰撞直径 0.7）", pa.height, 0.3f, 5f);
                pa.idleFps = F("pa.idle", "待机帧率（11 帧）", pa.idleFps, 0f, 40f);
                pa.front34Fps = F("pa.f34", "3/4 正面走帧率（5 帧）", pa.front34Fps, 0f, 40f);
                pa.backFps = F("pa.back", "背走帧率（7 帧）", pa.backFps, 0f, 40f);
                pa.back34Fps = F("pa.b34", "3/4 背面走帧率（6 帧）", pa.back34Fps, 0f, 40f);
                pa.backY = F("pa.backY", "方向 y ≥ 此值用背走", pa.backY, 0f, 1f);
                pa.back34Y = F("pa.b34Y", "方向 y ≥ 此值用 3/4 背面", pa.back34Y, 0f, 1f);
                pa.front34Y = F("pa.f34Y", "方向 y ≤ 此值用 3/4 正面", pa.front34Y, -1f, 0f);
                pa.breathe = F("pa.breathe", "待机呼吸幅度", pa.breathe, 0f, 0.1f);
                pa.paperTurnOnFlip = Toggle("左右转向播放纸片转身（关 = 直接翻面）", pa.paperTurnOnFlip);
                pa.walkSpeed = F("pa.walkSpeed", "走路动画播放倍率", pa.walkSpeed, 0.1f, 4f);
            }
            if (Section("level", "关卡 / 波次"))
            {
                // 旧存档没有这一组（version = 0）：换成默认值，保存后生效；version 1（亚空间之前）补上新字段
                if (d.level == null || d.level.version <= 0) d.level = new LevelSettings();
                d.level.Upgrade();
                d.level.endless = Toggle("无尽生存（永不过关）", d.level.endless);
                d.level.waveSeconds = F("lv.wave", "每波时长（秒，0 = 永远第 1 波）", d.level.waveSeconds, 0f, 180f);
                d.level.surviveSeconds = F("lv.survive", "旧流程：每关存活多少秒过关（关掉无尽才生效）", d.level.surviveSeconds, 0f, 900f);
            }
            if (Section("mapBounds", "地图尺寸 / 随机布局（保存并重开生效）"))
            {
                d.mapSizeMultiplier = F("map.sizeMultiplier", "地图宽高倍率（基础尺寸 ×）", d.mapSizeMultiplier, 0.1f, 6f);
                if (d.mapLayout == null) d.mapLayout = new MapLayoutConfig();
                MapLayoutConfig layout = d.mapLayout;
                layout.Randomize = Toggle("整图随机障碍布局", layout.Randomize);
                layout.VolcanoLargeStandingCount = I("map.prop1-01", "1-01 龙骨立牌数量", layout.VolcanoLargeStandingCount, 0, 200);
                layout.World1Prop02Count = I("map.prop1-02", "1-02 卷曲紫色植物数量", layout.World1Prop02Count, 0, 200);
                layout.World1Prop03Count = I("map.prop1-03", "1-03 双叶幼苗数量", layout.World1Prop03Count, 0, 200);
                layout.World1Prop04Count = I("map.prop1-04", "1-04 覆紫色石块数量", layout.World1Prop04Count, 0, 200);
                layout.World1Prop05Count = I("map.prop1-05", "1-05 扁平紫石数量", layout.World1Prop05Count, 0, 200);
                layout.World1Prop06Count = I("map.prop1-06", "1-06 圆形紫石数量", layout.World1Prop06Count, 0, 200);
                layout.World1Prop07Count = I("map.prop1-07", "1-07 横向碎骨数量", layout.World1Prop07Count, 0, 200);
                layout.World1Prop08Count = I("map.prop1-08", "1-08 长条肋骨数量", layout.World1Prop08Count, 0, 200);
                layout.World1Prop09Count = I("map.prop1-09", "1-09 宽大骨片数量", layout.World1Prop09Count, 0, 200);
                layout.World1Prop10Count = I("map.prop1-10", "1-10 分散骨片数量", layout.World1Prop10Count, 0, 200);
                layout.World1Prop11Count = I("map.prop1-11", "1-11 带头骨完整骨架数量", layout.World1Prop11Count, 0, 200);
                layout.World1Prop12Count = I("map.prop1-12", "1-12 肋骨与长骨骨架数量", layout.World1Prop12Count, 0, 200);
                layout.World2Prop01Count = I("map.prop2-01", "2-01 高瘦红冠树数量", layout.World2Prop01Count, 0, 200);
                layout.World2Prop02Count = I("map.prop2-02", "2-02 茂密双冠树数量", layout.World2Prop02Count, 0, 200);
                layout.World2Prop03Count = I("map.prop2-03", "2-03 宽扁红冠树数量", layout.World2Prop03Count, 0, 200);
                layout.World2Prop04Count = I("map.prop2-04", "2-04 红色草丛1数量", layout.World2Prop04Count, 0, 200);
                layout.World2Prop05Count = I("map.prop2-05", "2-05 红色草丛2数量", layout.World2Prop05Count, 0, 200);
                layout.World2Prop06Count = I("map.prop2-06", "2-06 红色草丛3数量", layout.World2Prop06Count, 0, 200);
                layout.World2Prop07Count = I("map.prop2-07", "2-07 红色草丛4数量", layout.World2Prop07Count, 0, 200);
                layout.World2Prop08Count = I("map.prop2-08", "2-08 红色草丛5数量", layout.World2Prop08Count, 0, 200);
                layout.World2Prop09Count = I("map.prop2-09", "2-09 贴地岩石1数量", layout.World2Prop09Count, 0, 200);
                layout.World2Prop10Count = I("map.prop2-10", "2-10 贴地岩石2数量", layout.World2Prop10Count, 0, 200);
                layout.World2Prop11Count = I("map.prop2-11", "2-11 贴地岩石3数量", layout.World2Prop11Count, 0, 200);
                layout.World2Prop12Count = I("map.prop2-12", "2-12 贴地岩石4数量", layout.World2Prop12Count, 0, 200);
                layout.World2Prop13Count = I("map.prop2-13", "2-13 贴地岩石5数量", layout.World2Prop13Count, 0, 200);
                layout.World2Prop14Count = I("map.prop2-14", "2-14 贴地岩石6数量", layout.World2Prop14Count, 0, 200);
                layout.World2Prop15Count = I("map.prop2-15", "2-15 贴地岩石7数量", layout.World2Prop15Count, 0, 200);
                layout.LargeFlatMinWidth = F("map.largeFlatMin", "大型倒伏最小宽", layout.LargeFlatMinWidth, 0.2f, 20f);
                layout.LargeFlatMaxWidth = F("map.largeFlatMax", "大型倒伏最大宽", layout.LargeFlatMaxWidth, 0.2f, 20f);
                layout.OccludedStandingOpacity = F("map.occludedOpacity", "立体装饰遮挡时不透明度", layout.OccludedStandingOpacity, 0f, 1f);
                layout.Seed = I("map.layoutSeed", "布局种子（0每局随机）", layout.Seed, 0, 999999);
                layout.SpawnSafeRadius = F("map.spawnSafe", "出生点安全半径", layout.SpawnSafeRadius, 0f, 20f);
                layout.PropGap = F("map.propGap", "障碍间距", layout.PropGap, 0f, 8f);
                layout.BoneGroundDepthRatio = F("map.boneDepth", "骨架地面碰撞深度比例", layout.BoneGroundDepthRatio, 0.01f, 1f);
                layout.PlacementAttempts = I("map.tries", "每个障碍取点尝试次数", layout.PlacementAttempts, 1, 512);
                layout.TileWorldSize = F("map.tileSize", "世界底图单块宽度（等比平铺）", layout.TileWorldSize, 2f, 60f);
                layout.PropMinWidth = F("map.flatMin", "平面碰撞装饰最小宽", layout.PropMinWidth, 0.2f, 10f);
                layout.PropMaxWidth = F("map.flatMax", "平面碰撞装饰最大宽", layout.PropMaxWidth, 0.2f, 10f);
                layout.StandingMinWidth = F("map.standMin", "立体碰撞装饰最小宽", layout.StandingMinWidth, 0.2f, 12f);
                layout.StandingMaxWidth = F("map.standMax", "立体碰撞装饰最大宽", layout.StandingMaxWidth, 0.2f, 12f);
                layout.DetailMinWidth = F("map.detailMin", "附带细节最小宽", layout.DetailMinWidth, 0.1f, 5f);
                layout.DetailMaxWidth = F("map.detailMax", "附带细节最大宽", layout.DetailMaxWidth, 0.1f, 5f);
            }
            if (Section("mapBorder", "地图边缘 · 原图拼接（保存并重开生效）"))
            {
                if (d.mapLayout == null) d.mapLayout = new MapLayoutConfig();
                if (d.mapLayout.Border == null || d.mapLayout.Border.Version < 3) d.mapLayout.Border = MapBorderConfig.Snapshot(d.mapLayout.Border);
                MapBorderConfig b = d.mapLayout.Border;
                b.Enabled = Toggle("启用世界1蘑菇 / 世界2树干边缘（关闭恢复黑边）", b.Enabled);
                GUILayout.Label("装饰带宽度沿用相机分组；只改变画面，不改变碰撞、边界或刷怪。", _hint);
                b.UseStripArt = Toggle("使用横边 / 竖边 / 转角原图拼接（关=旧三层立牌）", b.UseStripArt);
                if (b.UseStripArt)
                {
                    b.StripDepth = F("border.stripDepth", "边缘最小厚度（自动放大覆盖镜头）", b.StripDepth, .2f, 16f);
                    b.BoundaryGap = F("border.gap", "与活动边界的外侧间距", b.BoundaryGap, 0f, 2f);
                    GUILayout.Label("原图等比放大覆盖镜头；用同世界地面贴图补缝，不改变碰撞或活动范围。", _hint);
                }
                else
                {
                    b.HeightScale = F("border.height", "整体高度倍率", b.HeightScale, .1f, 4f);
                    b.Overlap = F("border.overlap", "相邻素材最小重叠比例", b.Overlap, .05f, .85f);
                    b.SizeVariation = F("border.variation", "尺寸随机幅度", b.SizeVariation, 0f, .4f);
                    b.DepthVariation = F("border.depthVariation", "远中层脚底错位（世界单位）", b.DepthVariation, 0f, 2f);
                    b.NearDepthVariation = F("border.nearDepthVariation", "近层脚底错位（世界单位）", b.NearDepthVariation, 0f, .5f);
                    b.BottomHeightScale = F("border.bottom", "下边高度倍率（减少前景遮挡）", b.BottomHeightScale, .1f, 1f);
                    b.BoundaryGap = F("border.gap", "脚底与真实边界的最小外侧间距", b.BoundaryGap, 0f, 2f);
                    b.MaximumPieceWidth = F("border.maxPieceWidth", "单片最大宽度（不再自动放大补缝）", b.MaximumPieceWidth, 1f, 20f);
                    GUILayout.Label("边缘不随玩家碰撞或遮挡变透明。", _hint);
                    b.SideHeightScale = F("border.sideHeight", "侧边高度倍率", b.SideHeightScale, .3f, 1f);
                    b.CornerReserve = F("border.cornerReserve", "四角独立簇预留长度", b.CornerReserve, .5f, 5f);
                    b.ShadowOpacity = F("border.shadowAlpha", "根部接触阴影不透明度", b.ShadowOpacity, 0f, 1f);
                    b.ShadowDepth = F("border.shadowDepth", "根部阴影深度", b.ShadowDepth, .01f, 2f);
                    b.MaxPiecesPerSide = I("border.cap", "每层每边最大素材数", b.MaxPiecesPerSide, 4, 512);
                    b.Seed = I("border.seed", "装饰布局种子（独立于战斗）", b.Seed, 0, int.MaxValue);
                    b.Normalize();
                    string[] names = { "远层", "中层", "近层" };
                    for (int i = 0; i < 3; i++)
                    {
                        MapBorderLayerConfig layer = b.Layer(i);
                        GUILayout.Label(names[i], _label);
                        layer.Height = F("border.layer" + i + ".height", "单片高度（世界单位）", layer.Height, .2f, 20f);
                        layer.Distance = F("border.layer" + i + ".distance", "脚底外移（世界单位）", layer.Distance, 0f, 16f);
                        layer.Brightness = F("border.layer" + i + ".brightness", "原图明度倍率", layer.Brightness, 0f, 1f);
                    }
                }
                b.Normalize();
                GUILayout.Label("空隙衬底颜色（RGB 0～1）", _label);
                b.World1Red = F("border.w1r", "世界1 红", b.World1Red, 0f, 1f);
                b.World1Green = F("border.w1g", "世界1 绿", b.World1Green, 0f, 1f);
                b.World1Blue = F("border.w1b", "世界1 蓝", b.World1Blue, 0f, 1f);
                b.World2Red = F("border.w2r", "世界2 红", b.World2Red, 0f, 1f);
                b.World2Green = F("border.w2g", "世界2 绿", b.World2Green, 0f, 1f);
                b.World2Blue = F("border.w2b", "世界2 蓝", b.World2Blue, 0f, 1f);
            }
            if (Section("player", "主角"))
            {
                PlayerSettings p = d.player;
                p.moveSpeed = F("p.speed", "移动速度（1 单位 = 40 像素）", p.moveSpeed, 0.5f, 15f);
                p.maxHp = F("p.hp", "1 级生命（之后每级成长见「经验曲线」）", p.maxHp, 1f, 500f);
                p.radius = F("p.radius", "碰撞半径", p.radius, 0.05f, 2f);
                p.hurtInvincibleTime = F("p.hurtInv", "受伤无敌帧（秒）", p.hurtInvincibleTime, 0f, 2f);
                p.gravityExitProtectionTime = F("p.gravityExit", "黑洞退出保护（秒）", p.gravityExitProtectionTime, 0f, 2f);
                p.hurtRadius = F("p.hurtR", "受击半径（敌弹 / 激光 / 毒潭 / 碰撞判定；0 = 用碰撞半径）", p.hurtRadius, 0f, 2f);
                p.regenInterval = F("p.regenInt", "自动回血：每隔几秒（0 = 关闭）", p.regenInterval, 0f, 30f);
                p.regenAmount = F("p.regenAmt", "自动回血：每次回多少（1 级生命时）", p.regenAmount, 0f, 50f);
                p.regenScaleWithMaxHp = Toggle("自动回血按最大生命成比例放大（× 当前最大生命 ÷ 1 级生命）", p.regenScaleWithMaxHp);
            }
            if (Section("roll", "翻滚 / 亚空间"))
            {
                RollSettings r = d.roll;
                r.waterGunCooldown = F("r.cdWater", "水枪：翻滚冷却（秒）", r.waterGunCooldown, 0f, 10f);
                r.spearCooldown = F("r.cdSpear", "投矛：翻滚冷却（秒）", r.spearCooldown, 0f, 10f);
                r.bladeCooldown = F("r.cdBlade", "陌刀：翻滚冷却（秒）", r.bladeCooldown, 0f, 10f);
                if (!WeaponKinds.IsRetired(WeaponKind.Palm)) r.palmCooldown = F("r.cdPalm", "掌：翻滚冷却（秒）", r.palmCooldown, 0f, 10f);
                r.crossbowCooldown = F("r.cdBow", "弩：翻滚冷却（秒）", r.crossbowCooldown, 0f, 10f);
                r.pokerCooldown = F("r.cdPoker", "扑克牌：翻滚冷却（秒）", r.pokerCooldown, 0f, 10f);
                r.shurikenCooldown = F("r.cdShuriken", "手里剑：翻滚冷却（秒）", r.shurikenCooldown, 0f, 10f);
                if (!WeaponKinds.IsRetired(WeaponKind.Stapler)) r.staplerCooldown = F("r.cdStapler", "订书机：翻滚冷却（秒）", r.staplerCooldown, 0f, 10f);
                r.swordCooldown = F("r.cdSword", "剑：翻滚冷却（秒）", r.swordCooldown, 0f, 10f);
                r.lightningCooldown = F("r.cdLightning", "闪电：翻滚冷却（秒）", r.lightningCooldown, 0f, 10f);
                r.subspaceDuration = F("r.subDur", "亚空间时长（现实秒）", r.subspaceDuration, 0.05f, 5f);
                r.subspaceTimeScale = F("r.subScale", "亚空间时间倍率", r.subspaceTimeScale, 0f, 1f);
                r.playerRealtimeInSubspace = Toggle("亚空间里玩家速度 / 动作照常（只有画面和怪物慢放）", r.playerRealtimeInSubspace);
                r.crossbowSubspaceDuration = F("r.bwSub", "弩：亚空间时长（现实秒）", r.crossbowSubspaceDuration, 0.05f, 5f);
                r.duration = F("r.dur", "翻滚位移时长（游戏秒）", r.duration, 0.05f, 1.5f);
                r.distance = F("r.dist", "翻滚距离", r.distance, 0f, 10f);
                r.pokerDurationMultiplier = F("r.pkDur", "扑克牌位移耗时倍率", r.pokerDurationMultiplier, 0.1f, 2f);
                r.crossbowDurationMultiplier = F("r.bwDur", "弩位移耗时倍率", r.crossbowDurationMultiplier, 0.1f, 2f);
            }
            DrawAltars(d);
            DrawCombat(d);
            if (Section("shark", "鲨鱼（海洋地图，位面机制开关打开时才有）"))
            {
                SharkSettings s = d.shark;
                s.spawnCount = I("s.count", "数量", s.spawnCount, 0, 10);
                s.moveSpeed = F("s.speed", "移动速度", s.moveSpeed, 0f, 15f);
                s.contactDamage = F("s.dmg", "接触伤害", s.contactDamage, 0f, 100f);
                s.attackInterval = F("s.interval", "攻击间隔（秒）", s.attackInterval, 0.05f, 5f);
                s.radius = F("s.radius", "碰撞半径", s.radius, 0.05f, 3f);
                s.minSpawnDistance = F("s.spawnDist", "生成时离玩家最小距离", s.minSpawnDistance, 0f, 20f);
            }
            if (Section("env", "环境"))
            {
                d.shallowRegenPerSecond = F("env.regen", "浅水每秒回血（玩家）", d.shallowRegenPerSecond, 0f, 50f);
            }
            if (Section("mechanics", "位面机制（工位 / 梦境）"))
            {
                // 旧存档没有这一组（读出来 version = 0、数值全是 0）：换成策划书默认值，保存后生效
                if (d.mechanics == null || d.mechanics.version <= 0) d.mechanics = new PlaneMechanicsSettings();
                PlaneMechanicsSettings m = d.mechanics;
                m.drowsyDelay = F("pm.drowsyDelay", "工位：停留多少秒开始掉血", m.drowsyDelay, 0f, 30f);
                m.drowsyDps = F("pm.drowsyDps", "工位：困意每秒伤害", m.drowsyDps, 0f, 50f);
                m.drowsyDarkenTime = F("pm.darken", "工位：画面暗到最深的秒数", m.drowsyDarkenTime, 0.1f, 60f);
                m.dreamSlowInterval = F("pm.slowInterval", "梦境：每隔多少秒叠一层减速", m.dreamSlowInterval, 0.05f, 10f);
                m.dreamSlowPerStack = F("pm.slowStack", "梦境：每层减速比例", m.dreamSlowPerStack, 0f, 0.5f);
                m.dreamSlowMax = F("pm.slowMax", "梦境：减速上限", m.dreamSlowMax, 0f, 0.95f);
                m.phoneWarning = F("pm.phoneWarn", "来电：预警秒数", m.phoneWarning, 0.05f, 5f);
                m.phoneRadius = F("pm.phoneRadius", "来电：砸落半径", m.phoneRadius, 0.1f, 10f);
                m.phoneDamage = F("pm.phoneDmg", "来电：伤害", m.phoneDamage, 0f, 200f);
                m.phoneIntervalMin = F("pm.phoneMin", "来电：最短间隔（秒）", m.phoneIntervalMin, 0.5f, 30f);
                m.phoneIntervalMax = F("pm.phoneMax", "来电：最长间隔（秒）", m.phoneIntervalMax, 0.5f, 30f);
            }
        }

        /// <summary>新策划案（11/24）的战斗分组：三把武器、怪物与波次、精英 / Boss、词条表、宝箱、经验。（程序B）</summary>
        private void DrawAltars(TurnTuningData d)
        {
            if (!Section("altars", "祭坛 / 试炼 / 本局奖励")) return;
            if (d.altar == null) d.altar = new AltarConfig();
            AltarConfig a = d.altar;
            a.Enabled = Toggle("启用随机祭坛", a.Enabled);
            GUILayout.Label("刷新与交互（战斗有效时间；暂停 / 选卡不计时）", _hint);
            a.SpawnInterval = F("altar.spawnInterval", "刷新间隔（秒）", a.SpawnInterval, 1f, 600f);
            a.MaxAltars = I("altar.maxAltars", "未交互祭坛上限", a.MaxAltars, 1, 10);
            a.SpawnDistance = F("altar.spawnDistance", "距玩家刷新距离", a.SpawnDistance, 0f, 20f);
            a.SpawnClearance = F("altar.spawnClearance", "空地避障半径", a.SpawnClearance, 0f, 5f);
            a.SpawnAttempts = I("altar.spawnAttempts", "寻找空地尝试次数", a.SpawnAttempts, 1, 128);
            a.InteractRadius = F("altar.interactRadius", "交互距离", a.InteractRadius, 0f, 5f);
            GUILayout.Label("001 反向移动", _hint);
            a.ReverseDuration = F("altar.reverseDuration", "试炼时长（秒）", a.ReverseDuration, 0.1f, 120f);
            a.ReverseMoveBonus = F("altar.reverseMove", "奖励：基础移速加成", a.ReverseMoveBonus, 0f, 2f);
            a.ReverseDamageBonus = F("altar.reverseDamage", "奖励：全伤害加成", a.ReverseDamageBonus, 0f, 2f);
            GUILayout.Label("002 仅靠翻滚移动", _hint);
            a.RollOnlyDuration = F("altar.rollOnlyDuration", "试炼时长（秒）", a.RollOnlyDuration, 0.1f, 120f);
            a.RollOnlyMoveBonus = F("altar.rollOnlyMove", "奖励：基础移速加成", a.RollOnlyMoveBonus, 0f, 2f);
            a.RollOnlyDistanceBonus = F("altar.rollOnlyDistance", "奖励：翻滚距离加成", a.RollOnlyDistanceBonus, 0f, 2f);
            a.RollOnlyLifestealBonus = F("altar.rollOnlyLifesteal", "奖励：全局吸血比例", a.RollOnlyLifestealBonus, 0f, 1f);
            GUILayout.Label("003 强制自动翻滚", _hint);
            a.AutoRollDuration = F("altar.autoRollDuration", "试炼时长（秒）", a.AutoRollDuration, 0.1f, 120f);
            a.AutoRollInterval = F("altar.autoRollInterval", "自动翻滚间隔（秒）", a.AutoRollInterval, 0.1f, 30f);
            a.AutoRollCooldownReduction = F("altar.autoRollCooldown", "奖励：翻滚冷却减免", a.AutoRollCooldownReduction, 0f, 1f);
            GUILayout.Label("004 游走光圈（无总限时，进度满则成功）", _hint);
            a.CircleRadius = F("altar.circleRadius", "光圈半径", a.CircleRadius, 0.1f, 20f);
            a.CircleSpeed = F("altar.circleSpeed", "光圈移动速度", a.CircleSpeed, 0f, 10f);
            a.CircleWanderRadius = F("altar.circleWanderRadius", "光圈离祭坛最大距离", a.CircleWanderRadius, 0f, 20f);
            a.CircleRequiredProgress = F("altar.circleProgress", "完成所需进度", a.CircleRequiredProgress, 0.1f, 120f);
            a.CircleGainPerSecond = F("altar.circleGain", "圈内每秒增加进度", a.CircleGainPerSecond, 0f, 10f);
            a.CircleLossPerSecond = F("altar.circleLoss", "圈外每秒减少进度", a.CircleLossPerSecond, 0f, 10f);
            a.CirclePickupBonus = F("altar.circlePickup", "奖励：基础经验拾取半径加成", a.CirclePickupBonus, 0f, 5f);
            GUILayout.Label("005 零伤害强击退", _hint);
            a.NoKillDuration = F("altar.noKillDuration", "试炼时长（秒）", a.NoKillDuration, 0.1f, 120f);
            a.NoKillKnockback = F("altar.noKillKnockback", "试炼命中击退距离", a.NoKillKnockback, 0f, 15f);
            a.NoKillStun = F("altar.noKillStun", "奖励：普通 / 精英僵直（秒）", a.NoKillStun, 0f, 5f);
            a.NoKillBossStun = F("altar.noKillBossStun", "奖励：Boss僵直（秒）", a.NoKillBossStun, 0f, 5f);
            GUILayout.Label("006 随机换武器交易", _hint);
            a.ExchangeDamageBonus = F("altar.exchangeDamage", "奖励：换入武器伤害加成", a.ExchangeDamageBonus, 0f, 2f);
            a.ExchangeCooldownReduction = F("altar.exchangeCooldown", "奖励：换入武器翻滚冷却减免", a.ExchangeCooldownReduction, 0f, 1f);
            GUILayout.Label("007 生命上限换移速交易", _hint);
            a.SacrificeMaxHp = F("altar.sacrificeHp", "扣除生命上限", a.SacrificeMaxHp, 0f, 100f);
            a.SacrificeMoveBonus = F("altar.sacrificeMove", "奖励：基础移速加成", a.SacrificeMoveBonus, 0f, 2f);
            a.MinimumMaxHp = F("altar.minimumHp", "交易后最低生命上限", a.MinimumMaxHp, 1f, 100f);
            a.MaxCooldownReduction = F("altar.cooldownCap", "祭坛累计冷却减免上限", a.MaxCooldownReduction, 0f, 0.99f);
            GUILayout.Label("百分比以小数填写：0.1 = 10%；奖励本局有效、重复领取按基础值加算。", _hint);
        }

        private void DrawEffectPlayback(string key, string label, EffectPlaybackConfig config, bool timed, bool capped = true)
        {
            config.Enabled = Toggle(label + "：启用素材", config.Enabled);
            config.FramesPerSecond = F(key + ".fps", "动画帧率", config.FramesPerSecond, 1f, 60f);
            config.Opacity = F(key + ".opacity", "不透明度", config.Opacity, 0f, 1f);
            config.SizeMultiplier = F(key + ".size", "视觉尺寸倍率", config.SizeMultiplier, .05f, 4f);
            if (timed)
            {
                config.Duration = F(key + ".duration", "表现时长（现实秒）", config.Duration, .03f, 3f);
                config.FadeOutSeconds = F(key + ".fade", "末尾淡出（计入总时长）", config.FadeOutSeconds, 0f, 2f);
                if (capped) config.MaxInstances = I(key + ".max", "同时播放上限", config.MaxInstances, 1, 100);
            }
        }

        private void DrawShakeProfile(string key, string label, ScreenShakeProfile profile)
        {
            if (!Section(key, label)) return;
            profile.Enabled = Toggle("启用这类反馈", profile.Enabled);
            profile.StrengthPercent = F(key + ".strength", "屏幕短边位移（%）", profile.StrengthPercent, 0f, 2f);
            profile.Duration = F(key + ".duration", "持续时间（现实秒）", profile.Duration, .01f, 1f);
            profile.Frequency = F(key + ".frequency", "震动频率（次/秒）", profile.Frequency, 1f, 60f);
            profile.Cooldown = F(key + ".cooldown", "同类反馈合并间隔（秒）", profile.Cooldown, 0f, 1f);
            profile.Priority = I(key + ".priority", "优先级（越大越优先）", profile.Priority, 0, 100);
            profile.Directional = Toggle("沿攻击/受击方向震动", profile.Directional);
        }

        private void DrawCombat(TurnTuningData d)
        {
            if (d.arsenal == null) d.arsenal = new ArsenalConfig();
            d.arsenal.Normalize();
            if (d.horde == null) d.horde = new HordeConfig();
            if (d.builds == null) d.builds = new BuildConfig();
            ArsenalConfig a = d.arsenal;
            if (Section("screenShake", "画面震动（方案B）"))
            {
                ScreenShakeConfig shake = a.Effects.Shake;
                shake.Enabled = Toggle("启用画面震动与浮游炮后坐", shake.Enabled);
                shake.Intensity = F("shake.intensity", "总强度（0=关闭）", shake.Intensity, 0f, 2f);
                shake.MaxStrengthPercent = F("shake.cap", "总位移上限（屏幕短边%）", shake.MaxStrengthPercent, 0f, 2f);
                shake.DecayPower = F("shake.decay", "衰减速度", shake.DecayPower, .1f, 4f);
                shake.DirectionalJitter = F("shake.jitter", "方向冲击的侧向抖动", shake.DirectionalJitter, 0f, 1f);
                shake.SecondaryFrequencyRatio = F("shake.ratio", "次轴频率比", shake.SecondaryFrequencyRatio, .1f, 2f);
                shake.MaxQueued = I("shake.queue", "延迟影刺反馈队列上限", shake.MaxQueued, 1, 128);
                shake.DroneRecoilEnabled = Toggle("浮游炮射击自身小幅后坐", shake.DroneRecoilEnabled);
                shake.DroneRecoilDistance = F("shake.droneDistance", "浮游炮后坐距离", shake.DroneRecoilDistance, 0f, .2f);
                shake.DroneRecoilSeconds = F("shake.droneTime", "浮游炮后坐时间（现实秒）", shake.DroneRecoilSeconds, .01f, .2f);
                GUILayout.Label("保存并重开后生效。下面两个按钮可直接预览当前面板数值，游戏仍保持暂停。");
                GUILayout.BeginHorizontal();
                if (GUILayout.Button("预览受击震动") && !CameraShakeView.Preview(shake, ScreenShakeKind.PlayerHit)) SetStatus("进入游戏后可预览震动；请确认总开关和强度已开启");
                if (GUILayout.Button("预览陌刀爆发") && !CameraShakeView.Preview(shake, ScreenShakeKind.BladeBurst)) SetStatus("进入游戏后可预览震动；请确认总开关和强度已开启");
                GUILayout.EndHorizontal();
                DrawShakeProfile("shake.hit", "玩家受击", shake.PlayerHit);
                DrawShakeProfile("shake.water", "水枪爆发", shake.WaterBurst);
                DrawShakeProfile("shake.blade", "陌刀爆发", shake.BladeBurst);
                DrawShakeProfile("shake.crossbow", "弩爆发", shake.CrossbowBurst);
                DrawShakeProfile("shake.sharkDash", "鲨臂突进", shake.SharkDash);
                DrawShakeProfile("shake.sharkShadow", "鲨臂影刺", shake.SharkShadow);
                DrawShakeProfile("shake.drone", "浮游炮分裂", shake.DroneSplit);
                DrawShakeProfile("shake.boss", "Boss死亡", shake.BossDeath);
            }
            if (Section("preparedEffects", "序列帧特效（仅表现）"))
            {
                CombatEffectsConfig effects = a.Effects;
                GUILayout.Label("保存并重开后生效；不改变命中范围、伤害和翻滚时序。弩参数仍在“弩”分组。");
                DrawEffectPlayback("fx.water", "水枪爆发水环", effects.WaterBurst, true);
                DrawEffectPlayback("fx.poisonPool", "毒潭存续循环", effects.PoisonPool, false);
                GUILayout.Label("毒潭缩放、播放帧率会同步影响素材与伤害轮廓。", _hint);
                effects.WaterPuddleOpacity = F("fx.waterMarkOpacity", "水渍第一帧不透明度", effects.WaterPuddleOpacity, 0f, 1f);
                DrawEffectPlayback("fx.blade", "陌刀飞行月牙", effects.BladeWave, false);
                GUILayout.Label("月牙随弹体消失；鲨臂常态随实际突进结束，不额外延长攻击。");
                DrawEffectPlayback("fx.sharkDash", "鲨臂常态突进", effects.SharkDash, false);
                DrawEffectPlayback("fx.sharkShadow", "鲨臂爆发影刺", effects.SharkShadow, true);
                effects.SharkLength = F("fx.sharkLength", "鲨形气流基础长度", effects.SharkLength, .1f, 10f);
                effects.SharkTrailOpacity = F("fx.sharkMarkOpacity", "鲨臂痕迹第一帧不透明度", effects.SharkTrailOpacity, 0f, 1f);
                DrawEffectPlayback("fx.fullscreen", "陌刀爆发全屏演出", effects.BladeFullscreen, true, false);
                effects.FullscreenUseFlash = Toggle("全屏使用闪白版（关闭＝透明斩线）", effects.FullscreenUseFlash);
                effects.FullscreenFlashOpacity = F("fx.flashOpacity", "闪白版额外不透明度", effects.FullscreenFlashOpacity, 0f, 1f);
                effects.BladeSlashWorldOpacity = F("fx.worldSlashOpacity", "陌刀水平判定带不透明度", effects.BladeSlashWorldOpacity, 0f, 1f);
                effects.FullscreenSortOrder = I("fx.screenOrder", "全屏画布排序", effects.FullscreenSortOrder, -100, 100);
            }
            if (Section("water", "水枪"))
            {
                WaterGunConfig w = a.WaterGun;
                w.Ammo = I("wg.ammo", "弹药上限", w.Ammo, 1, 200);
                w.FireInterval = F("wg.interval", "攻击间隔（秒 / 发）", w.FireInterval, 0.03f, 3f);
                w.BulletSpeed = F("wg.speed", "水弹速度", w.BulletSpeed, 0.5f, 40f);
                w.Damage = F("wg.dmg", "水弹伤害", w.Damage, 0f, 200f);
                w.Range = F("wg.range", "索敌 / 射程", w.Range, 1f, 30f);
                w.PuddleRadius = F("wg.puddle", "水渍半径（1 = 40 像素）", w.PuddleRadius, 0.1f, 5f);
                w.FountainDamage = F("wg.fountain", "喷泉伤害", w.FountainDamage, 0f, 300f);
                w.OverlapBonus = F("wg.overlap", "重叠加成（每多一滩）", w.OverlapBonus, 0f, 2f);
                w.SpreadDegrees = F("wg.spread", "散射夹角（度）", w.SpreadDegrees, 0f, 60f);
            }
            if (Section("spear", "投矛"))
            {
                SpearConfig s = a.Spear;
                s.Ammo = I("sp2.ammo", "弹药上限", s.Ammo, 1, 200);
                s.FireInterval = F("sp2.interval", "攻击间隔（秒 / 发）", s.FireInterval, 0.03f, 3f);
                s.Speed = F("sp2.speed", "长矛速度", s.Speed, 0.5f, 40f);
                s.Damage = F("sp2.dmg", "长矛伤害", s.Damage, 0f, 200f);
                s.Range = F("sp2.range", "索敌 / 射程", s.Range, 1f, 30f);
                s.PierceFalloff = F("sp2.falloff", "每次穿透伤害衰减", s.PierceFalloff, 0f, 1f);
                s.RecallDamage = F("sp2.recall", "回收伤害 / 根", s.RecallDamage, 0f, 300f);
                s.RecallWidth = F("sp2.width", "回收路径半宽", s.RecallWidth, 0.05f, 3f);
                s.StackBonus = F("sp2.stack", "每多一层矛的回收加成", s.StackBonus, 0f, 2f);
                s.RecallKillSpearCount = I("sp2.seedCount", "回收击杀衍生矛数量", s.RecallKillSpearCount, 0, 20);
                s.RecallKillTargetRange = F("sp2.seedRange", "衍生矛索敌范围", s.RecallKillTargetRange, 0f, 40f);
            }
            if (Section("blade", "陌刀"))
            {
                BladeConfig b = a.Blade;
                b.Ammo = I("bl.ammo", "弹药上限", b.Ammo, 1, 200);
                b.FireInterval = F("bl.interval", "攻击间隔（秒 / 发）", b.FireInterval, 0.03f, 3f);
                b.Damage = F("bl.dmg", "剑气伤害", b.Damage, 0f, 200f);
                b.WaveSpeed = F("bl.speed", "剑气弹速度", b.WaveSpeed, 0.5f, 40f);
                b.WaveHalfWidth = F("bl.width", "剑气弹半宽（月牙宽度的一半）", b.WaveHalfWidth, 0.05f, 5f);
                b.Range = F("bl.range", "剑气射程（7.5 = 300 像素）", b.Range, 1f, 30f);
                b.SlashDamage = F("bl.slash", "一刀斩基础伤害", b.SlashDamage, 0f, 500f);
                b.MarkBonus = F("bl.mark", "每层印记增伤", b.MarkBonus, 0f, 1f);
                b.SlashHalfHeight = F("bl.height", "斩击半高", b.SlashHalfHeight, 0.1f, 10f);
            }
            if (!WeaponKinds.IsRetired(WeaponKind.Palm) && Section("palm", "掌")) // 11/27 掌已下架：面板不再显示
            {
                PalmConfig p = a.Palm;
                p.Ammo = I("pm2.ammo", "弹药上限", p.Ammo, 1, 200);
                p.FireInterval = F("pm2.interval", "攻击间隔（秒 / 发）", p.FireInterval, 0.03f, 3f);
                p.Damage = F("pm2.dmg", "掌击伤害", p.Damage, 0f, 200f);
                GUILayout.Label("掌击为 360° 圆形，命中范围内全部目标（保留遮挡判定）");
                p.Range = F("pm2.range", "掌击距离", p.Range, 0.5f, 15f);
                p.Knockback = F("pm2.knock", "击退距离", p.Knockback, 0f, 10f);
                p.SkyRadius = F("pm2.skyR", "天降掌半径", p.SkyRadius, 0.5f, 20f);
                p.SkyDamage = F("pm2.skyDmg", "天降掌伤害", p.SkyDamage, 0f, 500f);
                p.MarkBonus = F("pm2.mark", "每层掌印增伤", p.MarkBonus, 0f, 2f);
            }
            if (Section("crossbow2", "弩"))
            {
                CrossbowConfig c = a.Crossbow;
                c.Ammo = I("bw.ammo", "弹药上限", c.Ammo, 1, 20);
                c.FireInterval = F("bw.interval", "攻击间隔（秒 / 发）", c.FireInterval, 0.03f, 3f);
                c.Speed = F("bw.speed", "弩箭速度", c.Speed, 0.5f, 60f);
                c.Damage = F("bw.dmg", "弩箭伤害", c.Damage, 0f, 500f);
                c.Range = F("bw.range", "索敌 / 射程", c.Range, 1f, 40f);
                GUILayout.Label("弩箭无限穿透敌人，同一颗箭对同一目标仅伤害一次；飞行距离由剑气射程倍率决定");
                c.PierceFalloff = F("bw.falloff", "每次穿透伤害衰减", c.PierceFalloff, 0f, 1f);
                c.MinPierceDamage = F("bw.floor", "穿透伤害下限（原伤害的比例）", c.MinPierceDamage, 0f, 1f);
                GUILayout.Label("翻滚：把身后的怪拉到翻滚反方向的延长线上，之后的弩箭优先朝那条线索敌");
                c.PullRange = F("bw.pullRange", "翻滚拉扯范围（身后半径）", c.PullRange, 0f, 30f);
                c.PullDistance = F("bw.pullDist", "每只怪横向最多拉动", c.PullDistance, 0f, 15f);
                c.PreferAngle = F("bw.prefer", "引导索敌夹角（度）", c.PreferAngle, 1f, 89f);
                GUILayout.Label("射击金色箭流：每枚弩箭播放一次，随弹体飞行，长宽同步弩箭成长；翻滚不播放");
                c.BurstFramesPerSecond = F("bw.burstFps", "射击箭流帧率", c.BurstFramesPerSecond, 1f, 60f);
                c.BurstVisualWidth = F("bw.burstWidth", "射击箭流基础宽度", c.BurstVisualWidth, 0.05f, 5f);
                c.BurstOpacity = F("bw.burstOpacity", "射击箭流透明度", c.BurstOpacity, 0f, 1f);
                c.BurstFadeOutSeconds = F("bw.burstFade", "射击箭流末尾淡出（游戏秒）", c.BurstFadeOutSeconds, 0f, 1f);
                c.Knockback = F("bw.knock", "击退距离", c.Knockback, 0f, 15f);
                c.Radius = F("bw.radius", "基础弩箭碰撞半径", c.Radius, .05f, 5f);
                c.KillsPerSizeStep = I("bw.kills", "每次尺寸成长所需击杀", c.KillsPerSizeStep, 1, 100);
                c.SizePerKillStep = F("bw.growth", "每段增加基础尺寸比例", c.SizePerKillStep, 0f, 1f);
                c.MaxSizeMultiplier = F("bw.sizeCap", "最终尺寸倍率上限", c.MaxSizeMultiplier, 1f, 10f);
                c.SwordWaveRangeMultiplier = F("bw.waveRange", "射程/剑气射程倍率", c.SwordWaveRangeMultiplier, .1f, 10f);
            }
            if (Section("drones", "副武器 · 浮游炮"))
            {
                DronesConfig dr = a.Drones;
                dr.StartCount = I("dr.start", "开局台数", dr.StartCount, 1, 64);
                dr.SplitAdd = I("dr.add", "分裂一次 +几台", dr.SplitAdd, 0, 16);
                dr.MergeRemove = I("dr.remove", "合体一次 −几台", dr.MergeRemove, 0, 16);
                dr.MinCount = I("dr.min", "合体最少保留几台", dr.MinCount, 1, 16);
                dr.MaxCount = I("dr.cap", "台数上限（0 = 不限）", dr.MaxCount, 0, 256);
                dr.Damage = F("dr.dmg", "单台每发伤害", dr.Damage, 0f, 100f);
                dr.FireInterval = F("dr.interval", "攻击间隔（秒）", dr.FireInterval, 0.05f, 5f);
                dr.Range = F("dr.range", "索敌范围", dr.Range, 1f, 30f);
                dr.BulletSpeed = F("dr.speed", "子弹速度", dr.BulletSpeed, 0.5f, 40f);
                dr.OrbitRadius = F("dr.orbit", "环绕半径", dr.OrbitRadius, 0.2f, 6f);
                dr.MaxActive = I("dr.max", "同时开火台数上限（性能）", dr.MaxActive, 1, 128);
                dr.SplitChance = F("dr.split", "翻滚分裂基础概率", dr.SplitChance, 0f, 1f);
            }
            if (Section("gravity", "副武器 · 引力黑洞"))
            {
                GravityWellConfig g = a.Gravity;
                g.Radius = F("gw.radius", "引力场半径", g.Radius, 0.5f, 20f);
                g.PullDistance = F("gw.pull", "每秒牵引距离", g.PullDistance, 0f, 20f);
                g.MinGap = F("gw.gap", "拉到离中心多近停", g.MinGap, 0f, 5f);
                g.DamagePerSecond = F("gw.dps", "黑洞每秒伤害", g.DamagePerSecond, 0f, 200f);
                g.MergeSpeed = F("gw.mergeSpeed", "相向移动速度", g.MergeSpeed, .1f, 40f);
                g.PickupRadius = F("gw.pickupRadius", "经验球吸取范围", g.PickupRadius, 0f, 30f);
                g.PickupSpeed = F("gw.pickupSpeed", "经验球吸取速度", g.PickupSpeed, 0f, 40f);
                g.SecondaryRadius = F("gw.secR", "次级引力点半径", g.SecondaryRadius, 0.5f, 10f);
                g.SecondaryPull = F("gw.secPull", "次级引力点拉近距离", g.SecondaryPull, 0f, 10f);
                g.SecondaryOffset = F("gw.secOff", "次级引力点离中心距离", g.SecondaryOffset, 0f, 10f);
            }
            if (Section("anchor", "副武器 · 空间锚"))
            {
                SpaceAnchorConfig an = a.Anchor;
                an.SlashDamage = F("an.dmg", "连线斩击伤害", an.SlashDamage, 0f, 500f);
                an.Width = F("an.width", "斩击路径半宽", an.Width, 0.05f, 5f);
            }
            if (Section("poker", "扑克牌"))
            {
                PokerConfig p = a.Poker;
                p.HandSize = 1;
                GUILayout.Label("手牌固定一张：按抽牌间隔持续换牌，空格打出当前牌");
                p.DrawInterval = F("pk.draw", "抽牌间隔（秒）", p.DrawInterval, 0.05f, 10f);
                p.HandLift = F("pk.handLift", "头顶手牌中心高度", p.HandLift, 0f, 5f);
                p.HeartsPerPoint = I("pk.hpp", "♥ 每点几发爱心弹", p.HeartsPerPoint, 0, 20);
                p.HeartDamage = F("pk.hdmg", "♥ 爱心弹伤害", p.HeartDamage, 0f, 100f);
                p.HeartSpeed = F("pk.hspd", "♥ 爱心弹速度", p.HeartSpeed, 0.5f, 40f);
                p.HeartRange = F("pk.hrange", "♥ 爱心弹射程", p.HeartRange, 1f, 60f);
                p.HeartBounces = I("pk.hbounce", "♥ 可反弹次数", p.HeartBounces, 0, 20);
                p.HeartSpread = F("pk.hspread", "♥ 扇形张角（度）", p.HeartSpread, 0f, 360f);
                p.HeartHomingTurn = F("pk.hhoming", "♥ 追踪转向速度（度 / 秒，0 = 不追踪）", p.HeartHomingTurn, 0f, 1440f);
                p.HeartHomingRange = F("pk.hhrange", "♥ 追踪索敌半径", p.HeartHomingRange, 0f, 30f);
                p.HeartBlastRadius = F("pk.hblastR", "♥ 命中爆炸半径（0 = 不爆炸）", p.HeartBlastRadius, 0f, 5f);
                p.HeartBlastRatio = F("pk.hblast", "♥ 爆炸伤害 = 爱心弹伤害 ×", p.HeartBlastRatio, 0f, 5f);
                p.MaxHearts = I("pk.hmax", "♥ 一次爆发最多几发（性能）", p.MaxHearts, 1, 2000);
                p.SpadeDamagePerPoint = F("pk.sdmg", "♠ 每点伤害", p.SpadeDamagePerPoint, 0f, 100f);
                p.SpadeRadius = F("pk.srad", "♠ 基础半径", p.SpadeRadius, 0.1f, 10f);
                p.SpadeRadiusPerPoint = F("pk.sradp", "♠ 每点半径", p.SpadeRadiusPerPoint, 0f, 2f);
                p.SpadeChildCount = I("pk.children", "♠ 二段小炸弹数量", p.SpadeChildCount, 0, 20);
                p.SpadeChildDamageRatio = F("pk.childDamage", "♠ 单颗小炸弹伤害倍率", p.SpadeChildDamageRatio, 0f, 3f);
                p.SpadeChildRadiusRatio = F("pk.childRadius", "♠ 小炸弹半径倍率", p.SpadeChildRadiusRatio, .05f, 2f);
                p.SpadeChildOffsetRatio = F("pk.childOffset", "♠ 小炸弹散布距离倍率", p.SpadeChildOffsetRatio, 0f, 2f);
                p.SpadeChildDelay = F("pk.childDelay", "♠ 二段爆炸延迟秒", p.SpadeChildDelay, 0f, 2f);
                p.ShieldMultiplier = F("pk.shieldMultiplier", "♦ 护盾量倍率", p.ShieldMultiplier, 0f, 3f);
                p.JokerChanceMultiplier = F("pk.jokerChance", "大小王概率倍率", p.JokerChanceMultiplier, 0f, 2f);
                p.ClubAspectRatio = F("pk.eyeAspect", "♣ 眼状裂隙短长轴比", p.ClubAspectRatio, .05f, 1f);
                p.ShieldMax = I("pk.shield", "♦ 护盾最多几层", p.ShieldMax, 1, 200);
                p.ClubRadius = F("pk.crad", "♣ 裂隙半径", p.ClubRadius, 0.2f, 10f);
                p.ClubDps = F("pk.cdps", "♣ 裂隙每秒伤害", p.ClubDps, 0f, 200f);
                p.ClubPullSpeed = F("pk.cpull", "♣ 吸附速度", p.ClubPullSpeed, 0f, 20f);
                p.ClubDuration = F("pk.cdur", "♣ 基础持续（秒）", p.ClubDuration, 0f, 20f);
                p.ClubDurationPerPoint = F("pk.cdurp", "♣ 每点持续（秒）", p.ClubDurationPerPoint, 0f, 5f);
                p.SmallJokerBonus = F("pk.small", "小王：永久加成", p.SmallJokerBonus, 0f, 1f);
                p.BigJokerBonus = F("pk.big", "大王：永久加成", p.BigJokerBonus, 0f, 1f);
                p.TargetRange = F("pk.range", "♠ / ♣ 目标搜索范围", p.TargetRange, 1f, 40f);
            }
            if (Section("shuriken", "手里剑"))
            {
                ShurikenConfig s = a.Shuriken; // 11/29 重做：环绕 → 抛出追踪 → 翻滚回收追加追踪
                s.Count = I("sk2.count", "初始手里剑数量（= 弹药）", s.Count, 1, 20);
                s.ThrowInterval = F("sk2.interval", "抛出间隔（秒 / 枚）", s.ThrowInterval, 0.05f, 5f);
                s.TargetRange = F("sk2.range", "抛出索敌范围", s.TargetRange, 1f, 30f);
                s.TrackRange = F("sk2.track", "追踪挑目标范围（以玩家为中心）", s.TrackRange, 1f, 30f);
                s.TrackCap = I("sk2.cap", "单枚追踪计数上限", s.TrackCap, 1, 20);
                s.HuntSpeed = F("sk2.speed", "追踪飞行速度", s.HuntSpeed, 0.5f, 40f);
                s.TurnRate = F("sk2.turn", "转向速度（度 / 秒）", s.TurnRate, 30f, 3000f);
                s.ReachRadius = F("sk2.reach", "追到目标的判定距离", s.ReachRadius, 0.05f, 3f);
                s.PathDamage = F("sk2.dmg", "常态路径伤害", s.PathDamage, 0f, 200f);
                s.HitWidth = F("sk2.width", "常态路径判定半宽", s.HitWidth, 0.05f, 3f);
                s.RehitInterval = F("sk2.rehit", "同一只再次命中间隔（秒）", s.RehitInterval, 0.05f, 3f);
                s.PierceFalloff = F("sk2.falloff", "穿透每只衰减倍率", s.PierceFalloff, 0f, 1f);
                s.MinFalloff = F("sk2.minFall", "衰减最低倍率", s.MinFalloff, 0f, 1f);
                s.BurstDamage = F("sk2.burst", "翻滚追加追踪每段伤害", s.BurstDamage, 0f, 300f);
                s.BurstWidth = F("sk2.burstW", "追加追踪路径半宽", s.BurstWidth, 0.05f, 3f);
                s.OrbitRadius = F("sk2.orbitR", "环绕半径", s.OrbitRadius, 0.3f, 6f);
                s.OrbitSpeed = F("sk2.orbitS", "环绕角速度（弧度 / 秒）", s.OrbitSpeed, 0f, 20f);
                s.GuardRadius = F("sk2.guardR", "环绕守护：每枚近身判定半径", s.GuardRadius, 0.05f, 3f);
                s.GuardDamage = F("sk2.guardDmg", "环绕守护：每次伤害", s.GuardDamage, 0f, 100f);
                s.GuardInterval = F("sk2.guardInt", "环绕守护：伤害间隔（秒）", s.GuardInterval, 0.05f, 3f);
                s.StabDamage = F("sk2.stab", "「绝杀」每层刺击伤害", s.StabDamage, 0f, 300f);
            }
            if (!WeaponKinds.IsRetired(WeaponKind.Stapler) && Section("stapler", "订书机")) // 11/27 订书机已下架：面板不再显示
            {
                StaplerConfig s = a.Stapler;
                s.Ammo = I("st.ammo", "弹药上限", s.Ammo, 1, 200);
                s.FireInterval = F("st.interval", "发射间隔（秒 / 发）", s.FireInterval, 0.03f, 5f);
                s.Damage = F("st.dmg", "订书钉伤害", s.Damage, 0f, 200f);
                s.Speed = F("st.speed", "订书钉速度", s.Speed, 0.5f, 40f);
                s.Range = F("st.range", "射程 / 索敌", s.Range, 1f, 30f);
                s.Pierce = I("st.pierce", "可命中敌人数", s.Pierce, 1, 20);
                s.Knockback = F("st.knock", "击退距离", s.Knockback, 0f, 10f);
                s.GroupMax = I("st.group", "一组最多钉合几只", s.GroupMax, 2, 30);
                s.GroupSlow = F("st.slow", "钉合减速比例", s.GroupSlow, 0f, 0.95f);
                s.GroupSlowTime = F("st.slowT", "钉合减速时长（秒）", s.GroupSlowTime, 0.1f, 30f);
                s.SecondaryCount = I("st.count", "每只散射几枚次级钉", s.SecondaryCount, 1, 30);
                s.SecondaryDamage = F("st.sdmg", "次级钉伤害", s.SecondaryDamage, 0f, 200f);
                s.MarkBonus = F("st.mark", "每层钉痕散射加成", s.MarkBonus, 0f, 3f);
                s.SecondaryRange = F("st.srange", "次级钉射程", s.SecondaryRange, 0.5f, 20f);
                s.MaxSecondary = I("st.smax", "一次爆发最多几枚（性能）", s.MaxSecondary, 1, 3000);
            }
            if (Section("sword", "剑"))
            {
                SwordConfig s = a.Sword;
                s.Ammo = I("sw.ammo", "突进次数上限（弹药）", s.Ammo, 1, 100);
                s.FireInterval = F("sw.interval", "突进间隔（秒）", s.FireInterval, 0.05f, 5f);
                s.DashDistance = F("sw.dist", "突进距离", s.DashDistance, 0.2f, 15f);
                s.DashTime = F("sw.time", "突进用时（秒，期间无敌）", s.DashTime, 0.02f, 2f);
                s.Width = F("sw.width", "刺击判定半宽", s.Width, 0.05f, 5f);
                s.Damage = F("sw.dmg", "刺击伤害", s.Damage, 0f, 300f);
                s.TargetRange = F("sw.range", "面向多远有敌人才突进", s.TargetRange, 0.5f, 20f);
                GUILayout.Label("沿最近移动朝向突进：无怪物也可正常出手");
                s.ShadowDamage = F("sw.shadow", "影刺伤害", s.ShadowDamage, 0f, 500f);
                s.TrailBonus = F("sw.trail", "每条剑痕影刺加成", s.TrailBonus, 0f, 1f);
                s.KillsPerCharge = F("sw.kills", "影刺击杀几名 +1 突进次数", s.KillsPerCharge, 0.2f, 20f);
                s.MaxTrails = I("sw.maxTrails", "剑痕最多几条（性能）", s.MaxTrails, 1, 300);
            }
            if (Section("hourglass", "副武器 · 时间沙漏"))
            {
                HourglassConfig hg = a.Hourglass;
                hg.SecondsToFloor = F("hg.floorTime", "线性降至下限所需秒数", hg.SecondsToFloor, .1f, 30f);
                hg.FloorSpeed = F("hg.floor", "最低移速下限", hg.FloorSpeed, 0.05f, 1f);
            }
            if (!SubWeaponKinds.IsHiddenInPanels(SubWeaponKind.Wasd) && Section("wasd", "副武器 · WASD")) // 11/27 WASD 已下架：面板不再显示
            {
                WasdConfig w = a.Wasd;
                w.Damage = F("wd.dmg", "按键伤害", w.Damage, 0f, 200f);
                w.Distance = F("wd.dist", "判定区离玩家距离", w.Distance, 0f, 10f);
                w.Radius = F("wd.radius", "判定区半径", w.Radius, 0.1f, 10f);
                w.HitCooldown = F("wd.cd", "每只敌人几秒最多吃 1 次", w.HitCooldown, 0f, 20f);
                w.BurstDamage = F("wd.bdmg", "四向齐发伤害", w.BurstDamage, 0f, 500f);
                w.BurstDistance = F("wd.bdist", "四向齐发距离", w.BurstDistance, 0f, 10f);
                w.BurstRadius = F("wd.bradius", "四向齐发半径", w.BurstRadius, 0.1f, 10f);
            }
            if (Section("magnet", "黑洞 · 合并爆炸（旧磁铁配置）"))
            {
                MagnetConfig m = a.Magnet;
                m.PathDamage = F("mg.path", "路径伤害", m.PathDamage, 0f, 500f);
                m.PathWidth = F("mg.width", "路径半宽", m.PathWidth, 0.05f, 5f);
                m.BlastDamage = F("mg.blast", "中点爆炸伤害", m.BlastDamage, 0f, 1000f);
                m.BlastRadius = F("mg.radius", "爆炸半径", m.BlastRadius, 0.3f, 15f);
                m.StunTime = F("mg.stun", "爆炸眩晕（秒）", m.StunTime, 0f, 10f);
                m.SpawnPullRadius = F("mg.spawnR", "「磁场」吸附半径", m.SpawnPullRadius, 0.3f, 10f);
                m.PathPullRadius = F("mg.pathR", "「磁流」路径两侧拉扯范围", m.PathPullRadius, 0.3f, 10f);
            }
            if (Section("lightning", "闪电"))
            {
                LightningConfig lt = a.Lightning;
                lt.Ammo = I("lt.ammo", "弹药上限", lt.Ammo, 1, 200);
                lt.FireInterval = F("lt.interval", "攻击间隔（秒 / 发）", lt.FireInterval, 0.03f, 5f);
                lt.Damage = F("lt.dmg", "闪电命中伤害（每只）", lt.Damage, 0f, 200f);
                lt.Range = F("lt.range", "第一下的射程 / 索敌", lt.Range, 1f, 30f);
                lt.ChainCount = I("lt.chain", "一道闪电最多命中几只（含第一下）", lt.ChainCount, 1, 30);
                lt.JumpRange = F("lt.jump", "连锁跳跃距离", lt.JumpRange, 0.3f, 20f);
                lt.DetonateDamage = F("lt.det", "每层雷痕引爆伤害", lt.DetonateDamage, 0f, 500f);
                lt.InfectionRange = F("lt.infect", "传染：向多远内最近的敌人发闪电", lt.InfectionRange, 0.5f, 40f);
                lt.MaxDetonations = I("lt.maxDet", "一次翻滚最多引爆几只（性能）", lt.MaxDetonations, 1, 3000);
                lt.MaxInfections = I("lt.maxInf", "一次翻滚最多传染几次（性能）", lt.MaxInfections, 0, 3000);
            }
            if (Section("cursor", "副武器 · 光标"))
            {
                CursorConfig c = a.Cursor;
                c.Damage = F("cs.dmg", "降维打击伤害", c.Damage, 0f, 1000f);
                c.PinTime = F("cs.pin", "定身时长（秒）", c.PinTime, 0f, 10f);
                c.MaxLength = F("cs.len", "矩形对角线最长距离", c.MaxLength, 1f, 200f);
                c.Thickness = F("cs.thick", "边界厚度", c.Thickness, 0.05f, 5f);
                c.SampleSpacing = F("cs.spacing", "轨迹采样间距", c.SampleSpacing, 0.05f, 3f);
            }
            if (Section("arsenal", "武器共用"))
            {
                a.FixedDamageMultiplier = F("ar.fixedDamage", "固定伤害倍率（不含最大生命百分比）", a.FixedDamageMultiplier, 0f, 5f);
                a.CritMultiplier = F("ar.crit", "暴击倍率", a.CritMultiplier, 1f, 5f);
                a.BurstRingRadius = F("ar.ring", "爆发一圈的半径（词条没配时）", a.BurstRingRadius, 0.5f, 15f);
                a.HurtMarkRange = F("ar.hurt", "受伤叠印记的搜索半径", a.HurtMarkRange, 0.5f, 30f);
            }

            HordeConfig h = d.horde;
            h.UpgradeEnemySetup();
            if (Section("horde", "怪物与波次"))
            {
                h.NormalChaseSpeedMultiplier = F("hd.chaseMult", "普通小怪追击速度倍率", h.NormalChaseSpeedMultiplier, 0f, 2f);
                h.HpPerWave = F("hd.hp", "每波血量 +", h.HpPerWave, 0f, 1f);
                h.DamagePerWave = F("hd.dmg", "每波伤害 +", h.DamagePerWave, 0f, 1f);
                h.SpawnInterval = F("hd.interval", "刷怪间隔（秒）", h.SpawnInterval, 0.1f, 20f);
                h.BaseCount = F("hd.base", "第 1 波每批数量", h.BaseCount, 0f, 30f);
                h.CountPerWave = F("hd.perWave", "每波每批 +", h.CountPerWave, 0f, 10f);
                h.MaxAlive = I("hd.max", "存活上限", h.MaxAlive, 1, 500);
                h.MinPlayerDistance = F("hd.minDist", "刷新点离玩家最小距离", h.MinPlayerDistance, 0f, 30f);
                h.SpawnAcrossMap = Toggle("整张地图空地随机刷怪（关=地图边缘）", h.SpawnAcrossMap);
                h.SpawnPointAttempts = I("hd.spawnAttempts", "刷怪安全取点尝试次数", h.SpawnPointAttempts, 1, 256);
                h.Radius = F("hd.radius", "怪物碰撞半径", h.Radius, 0.05f, 2f);
                GUILayout.Label("12/03 怪物移动：近战绕障 / 包抄、远程定点", _hint);
                h.FlowPathing = Toggle("近战怪用流场绕障碍（关 = 旧的直线追击）", h.FlowPathing);
                h.FlowCellSize = F("hd.flowCell", "流场格子边长（0.5~1 更合适）", h.FlowCellSize, 0.25f, 3f);
                h.FlowRecomputeInterval = F("hd.flowEvery", "流场重算间隔（秒）", h.FlowRecomputeInterval, 0.05f, 2f);
                h.FlankDistance = F("hd.flankDist", "包抄起始距离（近距离改走站位槽）", h.FlankDistance, 0.5f, 15f);
                h.FlankRadius = F("hd.flankR", "站位槽半径（会被夹到接触距离内）", h.FlankRadius, 0.2f, 5f);
                h.FlankBias = F("hd.flankBias", "站位偏向两侧（0 = 均匀包围，1 = 全挤左右）", h.FlankBias, 0f, 1f);
                h.FlankHysteresis = F("hd.flankHyst", "玩家移动多远才换站位角（滞后）", h.FlankHysteresis, 0f, 5f);
                h.RangedHoldStill = Toggle("远程怪在开火范围内站定（关 = 和近战一样贴脸打）", h.RangedHoldStill);
                h.RangedFireRange = F("hd.fireRange", "远程开火范围（超出不发射，但仍会追击）", h.RangedFireRange, 0f, 40f);
                h.SporeContactScale = F("hd.sporeContact", "弹幕孢：接触伤害倍率（相对普通小怪）", h.SporeContactScale, 0f, 2f);
                h.SniperContactScale = F("hd.sniperContact", "狙击械：接触伤害倍率（相对普通小怪）", h.SniperContactScale, 0f, 2f);
                h.SporeMinFireRange = F("hd.sporeNoFire", "弹幕孢：小于此距离不发弹幕", h.SporeMinFireRange, 0f, 10f);
                h.SporeBulletSpeed = F("hd.sporeV", "弹幕孢：弹幕速度", h.SporeBulletSpeed, 0.1f, 20f);
                h.ChargeSpeed = F("hd.chargeV", "疾冲兽：冲锋速度", h.ChargeSpeed, 0.5f, 30f);
                h.ChargeMaxDistance = F("hd.chargeD", "疾冲兽：冲锋最远距离", h.ChargeMaxDistance, 0.5f, 40f);
                h.PoolRadius = F("hd.poolR", "毒腐体：毒潭尺寸基准（素材宽度的一半）", h.PoolRadius, 0.1f, 10f);
                h.PoolDuration = F("hd.poolT", "毒腐体：毒潭持续（秒）", h.PoolDuration, 0.1f, 30f);
                h.PoolDamage = F("hd.poolDmg", "毒腐体：毒潭伤害 / 次", h.PoolDamage, 0f, 50f);
                h.PoolInterval = F("hd.poolI", "毒腐体：毒潭结算间隔", h.PoolInterval, 0.05f, 5f);
                h.SniperMinRange = F("hd.snMin", "狙击械：保持的最近距离", h.SniperMinRange, 0f, 30f);
                h.SniperMaxRange = F("hd.snMax", "狙击械：保持的最远距离", h.SniperMaxRange, 0f, 40f);
                h.LaserWidth = F("hd.laserW", "狙击械：激光半宽", h.LaserWidth, 0.01f, 3f);
                h.EnemyBulletArmTime = F("hd.armT", "敌弹出生保护（秒，放大出现、不伤害）", h.EnemyBulletArmTime, 0f, 1f);
                h.ExitClearRadius = F("hd.exitClear", "回到常态时清掉玩家身边多远的敌弹（0 = 不清）", h.ExitClearRadius, 0f, 6f);
                h.PoolArmTime = F("hd.poolArm", "毒腐体：毒潭展开多久后才伤害（秒）", h.PoolArmTime, 0f, 3f);
                h.PoolFadeTime = F("hd.poolFade", "毒腐体：毒潭最后多久不再伤害（秒）", h.PoolFadeTime, 0f, 3f);
            }
            if (h.Kinds != null)
            {
                for (int i = 0; i < h.Kinds.Length && i < MonsterKinds.HordeCount; i++)
                {
                    HordeKindConfig k = h.Kinds[i];
                    if (k == null) continue;
                    string prefix = "hk" + i;
                    if (!Section(prefix, "怪物 · " + MonsterKinds.DisplayName((MonsterKind)((int)MonsterKinds.First + i)))) continue;
                    k.MaxHp = F(prefix + ".hp", "生命（首次出现那一波）", k.MaxHp, 1f, 2000f);
                    k.Speed = F(prefix + ".speed", "移动速度", k.Speed, 0f, 15f);
                    k.Damage = F(prefix + ".dmg", "伤害", k.Damage, 0f, 200f);
                    k.AttackInterval = F(prefix + ".interval", "攻击 / 接触间隔（秒）", k.AttackInterval, 0.05f, 20f);
                    k.Windup = F(prefix + ".windup", "蓄力（秒）", k.Windup, 0f, 5f);
                    k.Range = F(prefix + ".range", "触发距离", k.Range, 0f, 30f);
                    k.Xp = I(prefix + ".xp", "掉落经验", k.Xp, 0, 200);
                    k.DebutWave = I(prefix + ".debut", "第几波出现", k.DebutWave, 1, 100);
                    k.Weight = F(prefix + ".weight", "刷新权重", k.Weight, 0f, 20f);
                    k.Scale = F(prefix + ".scale", "体型倍率（碰撞 + 贴图）", k.Scale, 0.25f, 4f);
                }
            }
            if (Section("elite", "精英 / Boss"))
            {
                h.EliteFromWave = I("el.from", "精英：从第几波开始（0 = 不刷）", h.EliteFromWave, 0, 100);
                h.EliteHp = F("el.hp", "精英：生命倍率", h.EliteHp, 1f, 50f);
                h.EliteDamage = F("el.dmg", "精英：伤害倍率", h.EliteDamage, 1f, 10f);
                h.EliteScale = F("el.scale", "精英：体型倍率", h.EliteScale, 1f, 4f);
                h.EliteXp = I("el.xp", "精英：经验倍率", h.EliteXp, 1, 50);
                GUILayout.Label("Boss 按本局游戏时间独立出场，不随翻滚换皮。", _hint);
                if (h.BossSpawnSeconds == null || h.BossSpawnSeconds.Length != 3) h.BossSpawnSeconds = new HordeConfig().BossSpawnSeconds;
                for (int i = 0; i < h.BossSpawnSeconds.Length; i++)
                    h.BossSpawnSeconds[i] = F("bo.time" + i, (i + 1) + " 号 Boss：出场秒数（负数禁用）", h.BossSpawnSeconds[i], -1f, 1200f);
                h.BossHp = F("bo.hp", "Boss：生命倍率", h.BossHp, 1f, 200f);
                h.BossHpMultiplier = F("bo.hpExtra", "Boss：额外生命倍率", h.BossHpMultiplier, 0f, 5f);
                h.BossDamage = F("bo.dmg", "Boss：伤害倍率", h.BossDamage, 1f, 10f);
                h.BossScale = F("bo.scale", "Boss：体型倍率", h.BossScale, 1f, 10f);
                h.BossXp = I("bo.xp", "Boss：经验倍率", h.BossXp, 1, 200);
            }

            if (Section("enemyPresentation", "敌人动画 / 精英技能"))
            {
                h.EnemyDeathSeconds = F("ev.death", "普通 / 精英死亡动画（秒）", h.EnemyDeathSeconds, 0.05f, 10f);
                h.BossDeathSeconds = F("ev.bossDeath", "Boss 死亡动画（秒）", h.BossDeathSeconds, 0.05f, 15f);
                h.EliteChargeAnimationFps = F("ev.chargeFps", "近战精英冲锋动画（帧/秒）", h.EliteChargeAnimationFps, 1f, 60f);
                if (h.EliteVisualScales == null || h.EliteVisualScales.Length != MonsterKinds.HordeCount)
                    h.EliteVisualScales = new HordeConfig().EliteVisualScales;
                for (int i = 0; i < h.EliteVisualScales.Length; i++)
                    h.EliteVisualScales[i] = F("ev.scale" + i, MonsterKinds.DisplayName((MonsterKind)((int)MonsterKinds.First + i)) + "精英：外观倍率（不改碰撞）", h.EliteVisualScales[i], 0.25f, 5f);
                h.EliteSporeBulletCount = I("ev.sporeCount", "弹幕精英：每轮发数", h.EliteSporeBulletCount, 1, 24);
                h.EliteSporeSpreadAngle = F("ev.sporeAngle", "弹幕精英：相邻弹夹角（度）", h.EliteSporeSpreadAngle, 0f, 90f);
                h.EliteLaserRed = F("ev.laserR", "精英激光：红色分量", h.EliteLaserRed, 0f, 1f);
                h.EliteLaserGreen = F("ev.laserG", "精英激光：绿色分量", h.EliteLaserGreen, 0f, 1f);
                h.EliteLaserBlue = F("ev.laserB", "精英激光：蓝色分量", h.EliteLaserBlue, 0f, 1f);
            }

            if (Section("bossSkills", "Boss 技能 / 暴怒光环"))
            {
                h.BossBulletCount = I("bo.bullets", "1 号 Boss：六向弹幕发数", h.BossBulletCount, 1, 36);
                h.BossBulletInterval = F("bo.bulletEvery", "1 号 Boss：弹幕间隔（秒）", h.BossBulletInterval, 0.1f, 30f);
                h.RageSpeedMultiplier = F("bo.rageSpeed", "3 号 Boss：小怪暴怒移速倍率", h.RageSpeedMultiplier, 0f, 4f);
                h.RageTintStrength = F("bo.rageAlpha", "暴怒红色滤镜透明度", h.RageTintStrength, 0f, 1f);
                h.RageTintRed = F("bo.rageR", "暴怒滤镜：红色分量", h.RageTintRed, 0f, 1f);
                h.RageTintGreen = F("bo.rageG", "暴怒滤镜：绿色分量", h.RageTintGreen, 0f, 1f);
                h.RageTintBlue = F("bo.rageB", "暴怒滤镜：蓝色分量", h.RageTintBlue, 0f, 1f);
                GUILayout.Label("2 号沿用激光 / 毒潭参数；1 号沿用冲锋参数。体型只扩大命中范围，不增加冲锋触发距离或位移。", _hint);
            }

            BuildConfig bc = d.builds;
            if (bc.Builds == null || bc.Builds.Length != BuildIds.Count) bc.Builds = Turn.Weapons.BuildCatalog.Normalize(bc.Builds);
            if (Section("chest", "升级 / 宝箱"))
            {
                bc.OptionCount = I("ch.options", "候选数", bc.OptionCount, 1, 3);
                bc.ChestLevels = I("ch.levels", "宝箱强化一次给几层", bc.ChestLevels, 1, 5);
                bc.CurseBonusLevels = I("ch.bonus", "代价选项：随机给几层", bc.CurseBonusLevels, 1, 10);
                bc.FrailMaxHp = F("ch.frail", "血契：每层最大生命 −", bc.FrailMaxHp, 0f, 100f);
                bc.FuryDamage = F("ch.fury", "狂怒：每层怪物伤害 +", bc.FuryDamage, 0f, 2f);
                bc.HasteSpeed = F("ch.haste", "疾行：每层怪物移速 +", bc.HasteSpeed, 0f, 2f);
            }
            if (bc.Builds != null)
            {
                // 分组：5 把主武器 + 3 把副武器
                for (int w = 0; w < WeaponKinds.Count + SubWeaponKinds.Count - 1; w++)
                {
                    bool isSub = w >= WeaponKinds.Count;
                    WeaponKind weapon = isSub ? WeaponKind.WaterGun : (WeaponKind)w;
                    SubWeaponKind subKind = isSub ? (SubWeaponKind)(w - WeaponKinds.Count + 1) : SubWeaponKind.None;
                    string owner = isSub ? SubWeaponKinds.DisplayName(subKind) : WeaponKinds.DisplayName(weapon);
                    if (!isSub && WeaponKinds.IsRetired(weapon)) continue; // 11/27 已下架的主武器不显示词条表
                    if (isSub && SubWeaponKinds.IsHiddenInPanels(subKind)) continue; // 11/27 已下架的副武器（WASD）不显示词条表
                    if (!Section("bd" + w, "词条表 · " + owner + "（每层数值 / 最大层数）")) continue;
                    for (int i = 0; i < bc.Builds.Length && i < BuildIds.Count; i++)
                    {
                        var id = (BuildId)i;
                        BuildDef def = bc.Builds[i];
                        if (def == null) continue;
                        if (isSub ? BuildIds.SubOf(id) != subKind : (BuildIds.IsSub(id) || BuildIds.WeaponOf(id) != weapon)) continue;
                        if (BuildIds.IsRetired(id)) continue; // 11/29 已删除的词条不显示
                        string name = Turn.Weapons.BuildCatalog.Name(id);
                        def.Value = F("bd" + i + ".v", name + "：每层", def.Value, 0f, Mathf.Max(2f, def.Value * 4f));
                        def.MaxLevel = I("bd" + i + ".max", name + "：最大层数", def.MaxLevel, 0, 10);
                    }
                }
            }

            if (Section("experience", "经验 / 掉落"))
            {
                ExperienceSettings e = d.experience;
                if (e != null)
                {
                    e.firstLevelXp = I("xp.first", "首级经验（策划 50）", e.firstLevelXp, 1, 500);
                    e.xpGrowthRate = F("xp.rate", "每级递增比例（策划 0.2）", e.xpGrowthRate, 0f, 1f);
                    e.pickupRange = F("xp.pickup", "拾取范围（2.5 = 100 像素）", e.pickupRange, 0.1f, 20f);
                    e.chestOpenRadius = F("xp.chest", "靠近多近自动开宝箱", e.chestOpenRadius, 0.1f, 5f);
                    e.eliteHealthPackHeal = F("xp.eliteHeal", "精英血包恢复生命（0不掉落）", e.eliteHealthPackHeal, 0f, 100f);
                    e.bossHealthPackHeal = F("xp.bossHeal", "Boss血包恢复生命（0不掉落）", e.bossHealthPackHeal, 0f, 100f);
                    e.healthPackPickupRadius = F("xp.healPickup", "血包拾取半径（满血不消耗）", e.healthPackPickupRadius, 0f, 5f);
                    e.maxHpPerLevel = F("xp.hpLv", "每级生命上限 +（1 级生命在「主角」里）", e.maxHpPerLevel, 0f, 50f);
                    e.maxHpCap = F("xp.hpCap", "生命上限封顶（0 = 不封顶）", e.maxHpCap, 0f, 1000f);
                }
            }
        }

        private void Projectile(string key, ProjectileTuning t)
        {
            t.projectileSpeed = F(key + ".speed", "子弹速度", t.projectileSpeed, 0.5f, 40f);
            t.damage = F(key + ".dmg", "伤害", t.damage, 0f, 200f);
            t.radius = F(key + ".radius", "判定半径", t.radius, 0.02f, 2f);
            t.pierce = I(key + ".pierce", "可击中怪物数（穿透）", t.pierce, 1, 20);
            t.splashRadius = F(key + ".area", "爆炸/毒区半径", t.splashRadius, 0f, 8f);
            t.burnDps = F(key + ".burn", "灼烧每秒伤害", t.burnDps, 0f, 30f);
            t.burnDuration = F(key + ".burnSec", "灼烧秒数", t.burnDuration, 0f, 15f);
            t.poisonDps = F(key + ".poison", "毒区每秒伤害", t.poisonDps, 0f, 30f);
            t.poisonDuration = F(key + ".poisonSec", "毒区秒数", t.poisonDuration, 0f, 15f);
            t.poisonMaxStacks = I(key + ".poisonStack", "毒区最大叠层", t.poisonMaxStacks, 1, 10);
            t.harpoonFalloff = F(key + ".falloff", "鱼叉穿透后伤害衰减", t.harpoonFalloff, 0f, 1f);
        }

        private bool Toggle(string label, bool value)
        {
            bool next = GUILayout.Toggle(value, " " + label, GUILayout.Height(22f));
            if (next != value) _dirty = true;
            return next;
        }

        private bool Section(string key, string title)
        {
            return Section(key, title, true);
        }

        private bool Section(string key, string title, bool defaultOpen)
        {
            bool open;
            if (!_folds.TryGetValue(key, out open)) open = defaultOpen;
            GUILayout.Space(6f);
            bool clicked = GUILayout.Toggle(open, (open ? "[-] " : "[+] ") + title, _header);
            if (clicked != open) _foldRequests.Add(new KeyValuePair<string, bool>(key, clicked));
            return open;
        }

        private float F(string key, string label, float value, float min, float max)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(label, _label, GUILayout.Width(190f));

            float shown = Mathf.Clamp(value, min, max);
            GUILayout.BeginVertical(GUILayout.ExpandWidth(true));
            GUILayout.Space(9f);
            float slid = GUILayout.HorizontalSlider(shown, min, max, GUILayout.ExpandWidth(true));
            GUILayout.EndVertical();
            if (!Mathf.Approximately(slid, shown))
            {
                value = Mathf.Max(min, RoundStep(slid, max - min));
                _text.Remove(key);
                _dirty = true;
            }

            string str;
            if (!_text.TryGetValue(key, out str)) str = value.ToString("0.###", CultureInfo.InvariantCulture);
            string typed = GUILayout.TextField(str, GUILayout.Width(72f));
            if (typed != str)
            {
                _text[key] = typed;
                float parsed;
                if (float.TryParse(typed, NumberStyles.Float, CultureInfo.InvariantCulture, out parsed))
                {
                    value = Mathf.Max(min, parsed);
                    _dirty = true;
                }
            }
            GUILayout.EndHorizontal();
            return value;
        }

        private int I(string key, string label, int value, int min, int max)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(label, _label, GUILayout.Width(190f));

            float shown = Mathf.Clamp(value, min, max);
            GUILayout.BeginVertical(GUILayout.ExpandWidth(true));
            GUILayout.Space(9f);
            float slid = GUILayout.HorizontalSlider(shown, min, max, GUILayout.ExpandWidth(true));
            GUILayout.EndVertical();
            int rounded = Mathf.RoundToInt(slid);
            if (rounded != Mathf.RoundToInt(shown))
            {
                value = Mathf.Max(min, rounded);
                _text.Remove(key);
                _dirty = true;
            }

            string str;
            if (!_text.TryGetValue(key, out str)) str = value.ToString(CultureInfo.InvariantCulture);
            string typed = GUILayout.TextField(str, GUILayout.Width(72f));
            if (typed != str)
            {
                _text[key] = typed;
                int parsed;
                if (int.TryParse(typed, NumberStyles.Integer, CultureInfo.InvariantCulture, out parsed))
                {
                    value = Mathf.Max(min, parsed);
                    _dirty = true;
                }
            }
            GUILayout.EndHorizontal();
            return value;
        }

        private static float RoundStep(float v, float range)
        {
            float step = range <= 2f ? 0.01f : range <= 20f ? 0.05f : range <= 100f ? 0.5f : 1f;
            return Mathf.Round(v / step) * step;
        }

        /// <summary>保存前修正互相矛盾的数值（最大距离不小于最小距离等）。</summary>
        private static void Sanitize(TurnTuningData d)
        {
            if (d == null) return;
            if (d.spawn != null && d.spawn.maxDistance < d.spawn.minDistance) d.spawn.maxDistance = d.spawn.minDistance;
            if (d.penalty != null && d.penalty.maxDistance < d.penalty.minDistance) d.penalty.maxDistance = d.penalty.minDistance;
        }

        private void EnsureStyles()
        {
            if (_title != null) return;
            _title = new GUIStyle(GUI.skin.label) { fontSize = 18, fontStyle = FontStyle.Bold };
            _title.normal.textColor = Color.white;
            _header = new GUIStyle(GUI.skin.label) { fontSize = 15, fontStyle = FontStyle.Bold };
            _header.normal.textColor = new Color(1f, 0.78f, 0.35f);
            _header.hover.textColor = new Color(1f, 0.9f, 0.6f);
            _label = new GUIStyle(GUI.skin.label) { fontSize = 13 };
            _label.normal.textColor = new Color(0.9f, 0.9f, 0.92f);
            _hint = new GUIStyle(GUI.skin.label) { fontSize = 12 };
            _hint.normal.textColor = new Color(0.7f, 0.8f, 0.9f);
            _wrap = new GUIStyle(GUI.skin.label) { fontSize = 12, wordWrap = true };
            _wrap.normal.textColor = new Color(0.82f, 0.84f, 0.88f);

            _panelTex = new Texture2D(1, 1, TextureFormat.RGBA32, false);
            _panelTex.SetPixel(0, 0, new Color(0.07f, 0.07f, 0.09f, 0.94f));
            _panelTex.Apply();
            _panelTex.hideFlags = HideFlags.DontSave;
            _panel = new GUIStyle(GUI.skin.box);
            _panel.normal.background = _panelTex;
        }
    }
}
