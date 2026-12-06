using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Turn.Core;
using Turn.Systems;
using Turn.View;
using Object = UnityEngine.Object;

namespace Turn.EditorTools
{
    /// <summary>真实 Unity 资源、Prefab、死亡动画与 Play/翻滚回归；不保存场景或 Prefab。</summary>
    [InitializeOnLoad]
    public static class TurnEnemyIntegrationChecks
    {
        private const string PhaseKey = "Turn.EnemyChecks.Phase";
        private const string ReportKey = "Turn.EnemyChecks.Report";
        private const string StartKey = "Turn.EnemyChecks.Start";
        private const string ReloadKey = "Turn.EnemyChecks.ReloadEnabled";
        private const string OptionsKey = "Turn.EnemyChecks.ReloadOptions";
        private static string ReportPath { get { return Path.GetFullPath("_archive/enemy_setup_20261205/unity-validation.txt"); } }
        private static int _stage;
        private static float _deathStart;
        private static MonsterController _deadNormal, _deadBoss;
        private static bool _normalDeathChecked;

        static TurnEnemyIntegrationChecks()
        {
            EditorApplication.playModeStateChanged += OnPlayStateChanged;
            if (SessionState.GetInt(PhaseKey, 0) > 0) EditorApplication.update += PlayChecks;
        }

        private static void OnPlayStateChanged(PlayModeStateChange state)
        {
            if (state == PlayModeStateChange.EnteredPlayMode && SessionState.GetInt(PhaseKey, 0) == 1)
            {
                _stage = 0;
                SessionState.SetInt(PhaseKey, 2);
                SessionState.SetFloat(StartKey, (float)EditorApplication.timeSinceStartup);
            }
        }

        [MenuItem("Turn/验证本次敌人接入", false, 35)]
        public static void Run()
        {
            try
            {
                SessionState.SetString(ReportKey, "");
                _stage = 0;
                _normalDeathChecked = false;
                Application.runInBackground = true;
                EditorApplication.isPaused = false;
                SessionState.SetBool(ReloadKey, EditorSettings.enterPlayModeOptionsEnabled);
                SessionState.SetInt(OptionsKey, (int)EditorSettings.enterPlayModeOptions);
                EditorSettings.enterPlayModeOptionsEnabled = false;
                SessionState.SetFloat(StartKey, (float)EditorApplication.timeSinceStartup);
                ValidateAssetsAndViews();
                RenderGallery(PlaneId.Volcano);
                RenderGallery(PlaneId.Ocean);
                EditorSceneManager.OpenScene("Assets/Turn/Scenes/TurnGame.unity", OpenSceneMode.Single);
                SessionState.SetInt(PhaseKey, 1);
                EditorApplication.update -= PlayChecks;
                EditorApplication.update += PlayChecks;
                EditorApplication.delayCall += () => { EditorApplication.isPlaying = true; };
            }
            catch (Exception e) { Fail(e); }
        }

        private static void Check(bool value, string description)
        {
            if (!value) throw new Exception(description);
            SessionState.SetString(ReportKey, SessionState.GetString(ReportKey, "") + "PASS " + description + "\n");
            Directory.CreateDirectory(Path.GetDirectoryName(ReportPath));
            File.WriteAllText(ReportPath, SessionState.GetString(ReportKey, ""));
        }

        private static ITurnContext World()
        {
            var c = new TurnConfig();
            c.Horde.BaseCount = c.Horde.CountPerWave = 0;
            c.Horde.EliteFromWave = 0;
            c.Horde.BossSpawnSeconds = new[] { -1f, -1f, -1f };
            c.Environment.MechanicsEnabled = false;
            var ctx = TurnFactory.Create(c, 914);
            ctx.Session.Start();
            return ctx;
        }

        private static MonsterController NewView(MonsterEntity m, HordeConfig horde)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<MonsterController>("Assets/Turn/Prefabs/MonsterPrefab.prefab");
            Check(prefab != null, "Monster prefab is available");
            var view = Object.Instantiate(prefab);
            view.Init(m.Id, m.Form, horde);
            view.Sync(m);
            Field(view, "_swayTime").SetValue(view, 0f);
            Animate(view, 0);
            var renderer = Read<SpriteRenderer>(view, "_artRenderer");
            Check(renderer.sharedMaterial.mainTexture == renderer.sprite.texture, "Sprite material is bound to its own texture");
            return view;
        }

        private static FieldInfo Field(object obj, string name)
        {
            return obj.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic);
        }

        private static T Read<T>(object obj, string name) { return (T)Field(obj, name).GetValue(obj); }
        private static void Animate(MonsterController view, float seconds)
        {
            typeof(MonsterController).GetMethod("AnimateArt", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(view, new object[] { seconds });
        }

        private static void ValidateAssetsAndViews()
        {
            var legacy = JsonUtility.FromJson<HordeConfig>("{\"EnemySetupVersion\":0,\"SpawnInterval\":4.7}");
            legacy.UpgradeEnemySetup();
            Check(legacy.BossSpawnSeconds[0] == 180 && legacy.EnemyDeathSeconds == 1 && Mathf.Abs(legacy.SpawnInterval - 4.7f) < .001f, "Unity legacy JSON gains new enemy defaults without changing old values");
            foreach (PlaneId plane in new[] { PlaneId.Volcano, PlaneId.Ocean })
                foreach (MonsterKind kind in new[] { MonsterKind.Walker, MonsterKind.Spore, MonsterKind.Charger, MonsterKind.Rotter, MonsterKind.Sniper })
                {
                    var idle = WorldMonsterArt.BodyFrames(plane, kind, 0, 0);
                    var death = WorldMonsterArt.DeathFrames(plane, kind, 0, 0);
                    Check(idle != null && idle.Length == 1, plane + " " + kind + " has exactly one idle frame");
                    Check(death != null && death.Length == (kind == MonsterKind.Rotter ? 9 : 19), plane + " " + kind + " has the confirmed death sequence");
                    Check(death[0] != idle[0], "Idle is excluded from " + plane + " " + kind + " death");
                }
            foreach (MonsterKind kind in new[] { MonsterKind.Rotter, MonsterKind.Sniper })
                foreach (int rank in new[] { 0, 1 })
                {
                    Check(ReferenceEquals(WorldMonsterArt.BodyFrames(PlaneId.Volcano, kind, rank, 0), WorldMonsterArt.BodyFrames(PlaneId.Ocean, kind, rank, 0)), kind + " rank " + rank + " keeps world-one body art across worlds");
                    Check(ReferenceEquals(WorldMonsterArt.DeathFrames(PlaneId.Volcano, kind, rank, 0), WorldMonsterArt.DeathFrames(PlaneId.Ocean, kind, rank, 0)), kind + " rank " + rank + " keeps world-one death art across worlds");
                }
            for (int id = 1; id <= 3; id++)
            {
                var a = WorldMonsterArt.BodyFrames(PlaneId.Volcano, MonsterKind.Walker, 2, id);
                var b = WorldMonsterArt.BodyFrames(PlaneId.Ocean, MonsterKind.Walker, 2, id);
                Check(a != null && ReferenceEquals(a, b), "Boss " + id + " art is independent of world");
                Check(WorldMonsterArt.DeathFrames(PlaneId.Volcano, MonsterKind.Walker, 2, id).Length == 19, "Boss " + id + " has nineteen death frames");
            }
            var ctx = World();
            foreach (MonsterKind kind in new[] { MonsterKind.Walker, MonsterKind.Spore })
            {
                var normal = ctx.Monsters.SpawnKind(new Vec2(-8, 0), kind, 0);
                var elite = ctx.Monsters.SpawnKind(new Vec2(8, 0), kind, 1);
                var nv = NewView(normal, ctx.Config.Horde);
                var ev = NewView(elite, ctx.Config.Horde);
                float n = nv.transform.localScale.x * Read<Transform>(nv, "_artRoot").localScale.x;
                float e = ev.transform.localScale.x * Read<Transform>(ev, "_artRoot").localScale.x;
                Check(Mathf.Abs(e / n - 2f) < .01f, kind + " elite is exactly twice normal visual size");
                Object.DestroyImmediate(nv.gameObject); Object.DestroyImmediate(ev.gameObject);
            }
            var walker = ctx.Monsters.SpawnKind(new Vec2(8, 0), MonsterKind.Walker, 1);
            walker.AiPhase = 1;
            var chargeView = NewView(walker, ctx.Config.Horde);
            Animate(chargeView, .09f);
            Check(Read<SpriteRenderer>(chargeView, "_artRenderer").sprite.name == "3", "Elite Walker windup uses duplicate frames 2 and 3");
            walker.AiPhase = 2;
            chargeView.Sync(walker);
            Animate(chargeView, .3f);
            Check(Read<SpriteRenderer>(chargeView, "_artRenderer").sprite.name == "6", "Elite Walker charge holds final frame 6");
            chargeView.BeginDeath();
            Animate(chargeView, 0);
            Check(Read<SpriteRenderer>(chargeView, "_artRenderer").sprite.name.EndsWith("_00001"), "Death starts on 00001");
            Animate(chargeView, .99f);
            Check(Read<SpriteRenderer>(chargeView, "_artRenderer").sprite.name.EndsWith("_00019"), "Death reaches last frame by one second");
            Check(Mathf.Abs(Read<float>(chargeView, "_deathDuration") - 1) < .001f, "Normal and elite death duration is one second");
            Object.DestroyImmediate(chargeView.gameObject);
        }

        private static void RenderGallery(PlaneId plane)
        {
            if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null) return;
            var ctx = World();
            if (plane != ctx.Plane.Active) { ctx.Plane.Switch(); ctx.Monsters.OnPlaneSwitched(); }
            var views = new List<MonsterController>();
            var entities = new List<MonsterEntity>();
            var kinds = new[] { MonsterKind.Walker, MonsterKind.Spore, MonsterKind.Charger, MonsterKind.Rotter, MonsterKind.Sniper };
            for (int rank = 0; rank <= 1; rank++)
                for (int i = 0; i < kinds.Length; i++)
                {
                    var m = ctx.Monsters.SpawnKind(new Vec2((i - 2) * 5, 1 - rank * 4), kinds[i], rank);
                    entities.Add(m); views.Add(NewView(m, ctx.Config.Horde));
                }
            for (int id = 1; id <= 3; id++)
            {
                var m = ctx.Monsters.SpawnBoss(new Vec2((id - 2) * 7, -8), id);
                entities.Add(m); views.Add(NewView(m, ctx.Config.Horde));
            }
            foreach (var v in views)
            {
                var m = entities.Find(item => item.Id == v.EntityId);
                v.Sync(m);
                Animate(v, 0);
            }
            var cameraObject = new GameObject("EnemyGalleryCamera");
            var camera = cameraObject.AddComponent<Camera>();
            camera.orthographic = true; camera.orthographicSize = 9f;
            camera.transform.position = new Vector3(0, -3.2f, -20);
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(.14f, .16f, .19f);
            var texture = new RenderTexture(1600, 900, 24);
            camera.targetTexture = texture;
            camera.Render();
            var old = RenderTexture.active; RenderTexture.active = texture;
            var image = new Texture2D(1600, 900, TextureFormat.RGB24, false);
            image.ReadPixels(new Rect(0, 0, 1600, 900), 0, 0); image.Apply();
            string output = Path.GetFullPath("_archive/enemy_setup_20261205/gallery-" + plane + ".png");
            File.WriteAllBytes(output, image.EncodeToPNG());
            RenderTexture.active = old; camera.targetTexture = null;
            Object.DestroyImmediate(image); texture.Release(); Object.DestroyImmediate(texture);
            Object.DestroyImmediate(cameraObject);
            foreach (var v in views) Object.DestroyImmediate(v.gameObject);
            Check(File.Exists(output), plane + " gallery rendered");
        }

        private static void PlayChecks()
        {
            try
            {
                int phase = SessionState.GetInt(PhaseKey, 0);
                if (phase == 3 && !EditorApplication.isPlaying)
                {
                    Finish(); return;
                }
                if (phase != 2 || !EditorApplication.isPlaying) return;
                EditorApplication.QueuePlayerLoopUpdate();
                if (EditorApplication.timeSinceStartup - SessionState.GetFloat(StartKey, 0) > 180)
                    throw new Exception("Timed out waiting for Play validation, stage=" + _stage + ", paused=" + EditorApplication.isPaused + ", GM=" + (GameManager.Instance != null)
                        + (GameManager.Instance != null && GameManager.Instance.Context != null ? ", phase=" + GameManager.Instance.Context.Session.Phase + ", time=" + GameManager.Instance.Context.Session.Time + ", enabled=" + GameManager.Instance.enabled : ""));
                var gm = GameManager.Instance;
                if (gm == null || gm.Context == null) return;
                var ctx = gm.Context;
                if (ctx.Session.Phase == RunPhase.LevelUp || ctx.Session.Phase == RunPhase.Chest)
                    ctx.Session.TryChooseUpgrade(0);
                // 后台无 GameView 焦点时也明确推进真实 PlayerLoop，确保 MonoBehaviour 动画得到执行。
                EditorApplication.isPaused = true;
                EditorApplication.Step();
                if (_stage == 0)
                {
                    Check(true, "Real scene GameManager and simulation initialized");
                    var flow = gm.GetComponent<FlowUI>();
                    // 自动验证直接收起标题页；不写入剧情/武器选择或用户首次游玩记录。
                    Field(flow, "<IsTitleOpen>k__BackingField").SetValue(flow, false);
                    var title = Read<RectTransform>(flow, "_title");
                    if (title != null) title.gameObject.SetActive(false);
                    Field(gm, "_godMode").SetValue(gm, true);
                    _stage = 1;
                    return;
                }
                if (_stage == 1)
                {
                    if (ctx.Session.Time < .15f) return;
                    Check(ctx.Session.Phase == RunPhase.Playing, "Real TurnGame scene entered gameplay");
                    Check(ctx.Config.Horde.BossSpawnSeconds[0] == 180 && ctx.Config.Horde.BossSpawnSeconds[1] == 300 && ctx.Config.Horde.BossSpawnSeconds[2] == 480, "Real scene reads 3/5/8 minute schedule");
                    ctx.Spawner.Tick(0, 180); ctx.Spawner.Tick(0, 300); ctx.Spawner.Tick(0, 480);
                    var bosses = new List<MonsterEntity>();
                    foreach (var m in ctx.Monsters.Active) if (m.BossId > 0) bosses.Add(m);
                    Check(bosses.Count == 3, "Real scene spawns three distinct Bosses");
                    var normal = ctx.Monsters.SpawnKind(ctx.Player.State.Position + new Vec2(8, 0), MonsterKind.Walker, 0);
                    var positions = bosses.ConvertAll(m => m.Position);
                    var forms = bosses.ConvertAll(m => m.Form);
                    var sync = Read<EntityViewSync>(gm, "_views");
                    sync.Sync();
                    Check(ctx.Roll.TryRoll(), "Roll succeeds in real Play scene");
                    for (int i = 0; i < bosses.Count; i++)
                        Check(Vec2.Distance(positions[i], bosses[i].Position) < .0001f && forms[i] == bosses[i].Form, "Boss " + bosses[i].BossId + " retains position and skin during real roll");
                    Check(normal.Form == ctx.Plane.Active, "Normal switches world during real roll");
                    ctx.Roll.TickRealtime(2);
                    sync.Sync();
                    foreach (var v in Object.FindObjectsByType<MonsterController>())
                    {
                        if (v.EntityId == normal.Id) _deadNormal = v;
                        if (v.EntityId == bosses[2].Id) _deadBoss = v;
                    }
                    Check(_deadNormal != null && _deadBoss != null, "Real entity views were created");
                    Check(Read<SpriteRenderer>(_deadNormal, "_rageRenderer").enabled, "Rage red overlay renders on real normal enemy");
                    gm.enabled = false;
                    Time.timeScale = 1;
                    ctx.Combat.DamageMonster(normal, 1e9f, DamageSource.Weapon);
                    ctx.Combat.DamageMonster(bosses[2], 1e9f, DamageSource.Weapon);
                    Check(Mathf.Abs(Read<float>(_deadBoss, "_deathDuration") - 3) < .001f, "Real Boss death animation uses three seconds");
                    Check(Read<SpriteRenderer>(_deadNormal, "_rageRenderer").enabled, "Dying enemy retains its death-time red filter");
                    _deathStart = Time.time;
                    _stage = 2;
                    return;
                }
                if (_stage == 2)
                {
                    float elapsed = Time.time - _deathStart;
                    if (!_normalDeathChecked && elapsed > 1.2f)
                    {
                        Check(_deadNormal == null, "Normal death view is removed after one second");
                        Check(_deadBoss != null, "Boss death view remains after one second");
                        _normalDeathChecked = true;
                    }
                    if (elapsed > 3.2f)
                    {
                        Check(_deadBoss == null, "Boss death view is removed after three seconds");
                        SessionState.SetInt(PhaseKey, 3);
                        EditorApplication.isPlaying = false;
                    }
                }
            }
            catch (Exception e) { Fail(e); }
        }

        private static void Finish()
        {
            RestoreEditorSettings();
            SessionState.SetInt(PhaseKey, 0);
            EditorApplication.update -= PlayChecks;
            Directory.CreateDirectory(Path.GetDirectoryName(ReportPath));
            string report = SessionState.GetString(ReportKey, "") + "UNITY ENEMY INTEGRATION CHECKS PASSED\n";
            File.WriteAllText(ReportPath, report);
            Debug.Log(report);
            if (Application.isBatchMode) EditorApplication.Exit(0);
        }

        private static void Fail(Exception e)
        {
            RestoreEditorSettings();
            SessionState.SetInt(PhaseKey, 0);
            EditorApplication.update -= PlayChecks;
            Directory.CreateDirectory(Path.GetDirectoryName(ReportPath));
            File.WriteAllText(ReportPath, SessionState.GetString(ReportKey, "") + "FAIL " + e);
            Debug.LogException(e);
            if (Application.isBatchMode) EditorApplication.Exit(1);
            else if (EditorApplication.isPlaying) EditorApplication.isPlaying = false;
        }

        private static void RestoreEditorSettings()
        {
            EditorSettings.enterPlayModeOptions = (EnterPlayModeOptions)SessionState.GetInt(OptionsKey, 0);
            EditorSettings.enterPlayModeOptionsEnabled = SessionState.GetBool(ReloadKey, true);
        }
    }
}
