using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using Turn.Core;
using Turn.View;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Turn.EditorTools
{
    /// <summary>真实 TurnGame 的可重复画面验收夹具。只改 Play 临时状态，不保存场景、Prefab、数值或用户引导进度。</summary>
    [InitializeOnLoad]
    public static class MapBorderVisualChecks
    {
        private const string ActiveKey = "Turn.MapBorderQA.Active";
        private static bool _ready, _capture;
        private static double _due;
        private static int _index;
        private static string Folder => Path.GetFullPath("Temp/MapBorderVisualQA");
        private static readonly string[] Views = { "World1_Top", "World2_Top", "World1_Left", "World2_Right", "World1_Bottom", "World2_Bottom", "World1_Corner", "World2_Corner" };

        static MapBorderVisualChecks()
        {
            EditorApplication.update += Update;
            EditorApplication.playModeStateChanged += s =>
            {
                if (s == PlayModeStateChange.EnteredPlayMode) { _ready = false; _due = EditorApplication.timeSinceStartup + .5; }
                if (s == PlayModeStateChange.EnteredEditMode) { SessionState.SetBool(ActiveKey, false); _ready = false; }
            };
        }

        [MenuItem("Turn/Map Border Visual QA/Start Play Review _F8", false, 401)]
        public static void Start()
        {
            Directory.CreateDirectory(Folder);
            SessionState.SetBool(ActiveKey, true); _index = 0; _ready = false;
            _due = EditorApplication.timeSinceStartup + .5;
            if (!EditorApplication.isPlaying) EditorApplication.isPlaying = true;
        }

        [MenuItem("Turn/Map Border Visual QA/Next View _F9", false, 402)]
        public static void Next()
        {
            if (!_ready || !EditorApplication.isPlaying) { Debug.LogWarning("先按 F8 开始地图边缘验收。"); return; }
            _index = (_index + 1) % Views.Length;
            Place();
        }

        [MenuItem("Turn/Map Border Visual QA/Finish Review _F10", false, 403)]
        public static void Finish()
        {
            SessionState.SetBool(ActiveKey, false); _ready = false; _capture = false;
            if (EditorApplication.isPlaying) EditorApplication.isPlaying = false;
        }

        private static T Read<T>(object obj, string name) =>
            (T)obj.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).GetValue(obj);

        private static void Update()
        {
            if (!SessionState.GetBool(ActiveKey, false) || !EditorApplication.isPlaying || EditorApplication.isCompiling) return;
            try
            {
                var gm = GameManager.Instance;
                if (gm == null || gm.Context == null || EditorApplication.timeSinceStartup < _due) return;
                if (!_ready)
                {
                    // 禁止自动模拟，避免刷怪、受击和教程覆盖；真实 Player/Camera/HUD/边缘表现仍逐帧运行。
                    gm.enabled = false;
                    Read<FlowUI>(gm, "_flow").FinishSelect();
                    _ready = true; Place(); _due = EditorApplication.timeSinceStartup + 1.2;
                    return;
                }
                if (!_capture) return;
                _capture = false;
                string file = Path.Combine(Folder, Views[_index] + ".png");
                ScreenCapture.CaptureScreenshot(file);
                WriteDiagnostics(gm);
                Debug.Log("[Turn] Map border visual capture: " + file + " (F9 next, F10 finish; scene remains unsaved)");
            }
            catch (Exception e)
            {
                SessionState.SetBool(ActiveKey, false);
                Debug.LogException(e);
                File.WriteAllText(Path.Combine(Folder, "error.txt"), e.ToString());
            }
        }

        private static void Place()
        {
            var gm = GameManager.Instance;
            var ctx = gm.Context;
            PlaneId desired = _index % 2 == 0 ? PlaneId.Volcano : PlaneId.Ocean;
            if (ctx.Plane.Active != desired)
            {
                if (!ctx.Roll.TryForcedRoll()) throw new Exception("Actual roll could not switch world for visual check");
                ctx.Roll.TickRealtime(10f); ctx.Roll.Tick(10f);
                if (ctx.Plane.Active != desired) throw new Exception("Roll did not select expected world");
            }
            BoundsRect b = ctx.Bounds.Rect;
            float margin = ctx.Player.Config.Radius + .1f;
            Vec2 target = new Vec2(b.Center.X, b.Max.Y - margin);
            if (_index == 2) target = new Vec2(b.Min.X + margin, b.Center.Y);
            if (_index == 3) target = new Vec2(b.Max.X - margin, b.Center.Y);
            if (_index == 4 || _index == 5) target = new Vec2(b.Center.X, b.Min.Y + margin);
            if (_index == 6 || _index == 7) target = new Vec2(b.Max.X - margin, b.Max.Y - margin);
            ctx.Player.SetMoveInput(Vec2.Zero); ctx.Player.Teleport(target);
            var player = Read<PlayerController>(gm, "player");
            player.transform.position = ViewMath.ToWorld(ctx.Player.State.Position);
            var follow = Read<CameraFollow>(gm, "cameraFollow"); follow.SnapToTarget();
            _capture = true; _due = EditorApplication.timeSinceStartup + .6;
            EditorApplication.QueuePlayerLoopUpdate();
        }

        private static void WriteDiagnostics(GameManager gm)
        {
            var map = Read<MapManager>(gm, "mapManager");
            var camera = Read<CameraFollow>(gm, "cameraFollow").GetComponent<Camera>();
            Transform border = map.GetRoot(gm.Context.Plane.Active).transform.Find("MapEdgeArt_B");
            if (border == null) throw new Exception("Active world has no generated border");
            var text = new StringBuilder();
            text.AppendLine(Views[_index]);
            text.AppendLine("Actual camera: " + JsonUtility.ToJson(Read<CameraFollow>(gm, "cameraFollow").Settings));
            text.AppendLine("Active plane: " + gm.Context.Plane.Active + "; background=" + camera.backgroundColor);
            text.AppendLine("Colliders=" + (border.GetComponentsInChildren<Collider>(true).Length + border.GetComponentsInChildren<Collider2D>(true).Length));
            var frustum = GeometryUtility.CalculateFrustumPlanes(camera);
            foreach (Transform layer in border)
            {
                var visible = layer.GetComponentsInChildren<SpriteRenderer>().Where(r => r.name == "Art" && GeometryUtility.TestPlanesAABB(frustum, r.bounds)).ToArray();
                float widest = 0;
                foreach (var r in visible)
                {
                    float left = float.PositiveInfinity, right = float.NegativeInfinity;
                    for (int i = 0; i < 8; i++)
                    {
                        var p = r.bounds.center + Vector3.Scale(r.bounds.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                        float x = camera.WorldToViewportPoint(p).x; left = Mathf.Min(left, x); right = Mathf.Max(right, x);
                    }
                    widest = Mathf.Max(widest, right - left);
                }
                text.AppendLine(layer.name + ": visible=" + visible.Length + "; max full-piece viewport width=" + widest.ToString("F3"));
            }
            File.WriteAllText(Path.Combine(Folder, Views[_index] + ".txt"), text.ToString());
        }
    }
}
