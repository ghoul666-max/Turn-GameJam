using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace Turn.EditorTools
{
    /// <summary>由处理清单生成 SpriteRenderer 动画资产，退场用透明度曲线完成；不修改场景、Prefab 或玩法。</summary>
    public static class PreparedEffectClips
    {
        private const string Output = "Assets/Turn/Art/Animations/Effects";
        private const string BuilderVersion = "1";
        private static bool queued;

        [InitializeOnLoadMethod]
        internal static void Queue()
        {
            if (queued) return;
            queued = true;
            EditorApplication.delayCall += BuildWhenReady;
        }

        private static void BuildWhenReady()
        {
            queued = false;
            if (EditorApplication.isCompiling || EditorApplication.isUpdating)
            {
                Queue();
                return;
            }
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;
            Generate();
        }

        [MenuItem("Turn/Art/Generate Prepared Effect Clips")]
        public static void Generate()
        {
            if (!Directory.Exists(PreparedEffectArtImporter.Root)) return;
            EnsureFolder(Output);
            int generated = 0;
            foreach (string directory in Directory.GetDirectories(PreparedEffectArtImporter.Root))
            {
                string folder = directory.Replace('\\', '/');
                string manifestPath = folder + "/manifest.json";
                if (!File.Exists(manifestPath)) continue;
                string json = File.ReadAllText(manifestPath);
                var data = JsonUtility.FromJson<PreparedEffectManifest>(json);
                if (data == null || data.version != 1 || data.frames == null || data.frames.Length == 0 || data.framesPerSecond <= 0f) continue;
                var sprites = new List<Sprite>();
                string signatureSource = BuilderVersion + json;
                foreach (var frame in data.frames)
                {
                    string path = folder + "/" + frame.name + ".png";
                    Sprite sprite = AssetDatabase.LoadAssetAtPath<Sprite>(path);
                    if (sprite == null)
                    {
                        // 外部脚本先写帧、后写 manifest；补做首次导入，避免先前被识别成普通 Texture2D。
                        AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
                        sprite = AssetDatabase.LoadAssetAtPath<Sprite>(path);
                    }
                    if (sprite == null) break; // 导入尚未完成；下一次贴图导入回调会重试。
                    sprites.Add(sprite);
                    signatureSource += AssetDatabase.GetAssetDependencyHash(path).ToString();
                }
                if (sprites.Count != data.frames.Length) continue;
                string pathToClip = Output + "/" + Path.GetFileName(folder) + ".anim";
                string signature = Hash128.Compute(signatureSource).ToString();
                AnimationClip clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(pathToClip);
                AssetImporter existingImporter = AssetImporter.GetAtPath(pathToClip);
                if (clip != null && existingImporter != null && existingImporter.userData == signature) continue;
                bool create = clip == null;
                if (create) clip = new AnimationClip();
                clip.ClearCurves();
                clip.name = Path.GetFileName(folder);
                clip.frameRate = data.framesPerSecond;
                float sequenceTime = sprites.Count / data.framesPerSecond;
                float fade = data.loop ? 0f : Mathf.Max(0f, data.fadeOutSeconds);
                float end = sequenceTime + (data.fadeWithinSequence ? 0f : fade);
                fade = Mathf.Min(fade, end);
                var keys = new ObjectReferenceKeyframe[sprites.Count + 1];
                for (int i = 0; i < sprites.Count; i++)
                    keys[i] = new ObjectReferenceKeyframe { time = i / data.framesPerSecond, value = sprites[i] };
                keys[sprites.Count] = new ObjectReferenceKeyframe { time = end, value = data.loop ? sprites[0] : sprites[sprites.Count - 1] };
                AnimationUtility.SetObjectReferenceCurve(clip,
                    EditorCurveBinding.PPtrCurve("", typeof(SpriteRenderer), "m_Sprite"), keys);
                float opacity = Mathf.Clamp01(data.initialOpacity);
                AnimationCurve alpha;
                if (fade > 0f)
                {
                    float start = Mathf.Max(0f, end - fade);
                    alpha = new AnimationCurve(new Keyframe(0f, opacity), new Keyframe(start, opacity), new Keyframe(end, 0f));
                    for (int i = 0; i < alpha.length; i++)
                    {
                        AnimationUtility.SetKeyLeftTangentMode(alpha, i, AnimationUtility.TangentMode.Linear);
                        AnimationUtility.SetKeyRightTangentMode(alpha, i, AnimationUtility.TangentMode.Linear);
                    }
                }
                else alpha = AnimationCurve.Linear(0f, opacity, end, opacity);
                AnimationUtility.SetEditorCurve(clip,
                    EditorCurveBinding.FloatCurve("", typeof(SpriteRenderer), "m_Color.a"), alpha);
                var settings = AnimationUtility.GetAnimationClipSettings(clip);
                settings.loopTime = data.loop;
                AnimationUtility.SetAnimationClipSettings(clip, settings);
                if (create) AssetDatabase.CreateAsset(clip, pathToClip);
                EditorUtility.SetDirty(clip);
                AssetDatabase.SaveAssetIfDirty(clip);
                AssetImporter importer = AssetImporter.GetAtPath(pathToClip);
                if (importer != null)
                {
                    importer.userData = signature;
                    importer.SaveAndReimport();
                }
                generated++;
            }
            if (generated > 0) Debug.Log("[Turn Effects] Generated " + generated + " sequence clips in " + Output);
        }

        private static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            string parent = Path.GetDirectoryName(path).Replace('\\', '/');
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
        }
    }
}
