using System;
using System.Collections.Generic;
using Turn.Core;
using UnityEngine;

namespace Turn.View
{
    /// <summary>两世界素材与独立 Boss 映射；毒潭怪/激光怪固定世界 1 贴图。暴怒使用代码滤镜。</summary>
    public static class WorldMonsterArt
    {
        public const string ResourceRoot = "TurnEnemies";

        [Serializable]
        public sealed class FrameInfo
        {
            public string name;
            public float pixelsPerUnit;
            public float pivotX, pivotY;
        }

        [Serializable]
        public sealed class Manifest { public FrameInfo[] frames; }

        private static readonly Dictionary<string, Sprite[]> Frames = new Dictionary<string, Sprite[]>();
        private static readonly List<Sprite> RuntimeSprites = new List<Sprite>();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetCache()
        {
            for (int i = 0; i < RuntimeSprites.Count; i++)
                if (RuntimeSprites[i] != null) UnityEngine.Object.Destroy(RuntimeSprites[i]);
            RuntimeSprites.Clear();
            Frames.Clear();
        }

        public static bool BossAlive(ITurnContext ctx)
        {
            if (ctx == null) return false;
            var list = ctx.Monsters.Active;
            for (int i = 0; i < list.Count; i++)
                if (list[i].Alive && list[i].Rank >= 2) return true;
            return false;
        }

        public static string BodyPath(PlaneId plane, MonsterKind kind, int rank, bool bossAlive)
        {
            return Folder(plane, kind, rank >= 2 ? 1 : 0);
        }

        private static string Folder(PlaneId plane, MonsterKind kind, int bossId)
        {
            if (bossId > 0) return ResourceRoot + "/Boss" + bossId;
            // 普通和精英都使用同一来源；待机/移动与死亡序列一起固定，模拟位面仍正常切换。
            if (kind == MonsterKind.Rotter || kind == MonsterKind.Sniper) plane = PlaneId.Volcano;
            if (plane == PlaneId.Volcano)
            {
                if (MonsterKinds.HordeIndex(kind) < 0) return null;
                return ResourceRoot + "/World1/" + kind;
            }
            if (plane != PlaneId.Ocean) return null;
            string group = kind == MonsterKind.Walker ? "SmallGorilla"
                : kind == MonsterKind.Spore ? "MediumGorilla"
                : kind == MonsterKind.Charger ? "LargeGorilla" : null;
            return group != null ? ResourceRoot + "/World2/" + group : null;
        }

        public static Sprite[] BodyFrames(PlaneId plane, MonsterKind kind, int rank, bool bossAlive)
        {
            return BodyFrames(plane, kind, rank, rank >= 2 ? 1 : 0);
        }

        public static Sprite[] BodyFrames(PlaneId plane, MonsterKind kind, int rank, int bossId)
        {
            return Slice(Folder(plane, kind, bossId > 0 ? bossId : rank >= 2 ? 1 : 0), 0, 1);
        }

        public static Sprite[] DeathFrames(PlaneId plane, MonsterKind kind)
        {
            return DeathFrames(plane, kind, 0, 0);
        }

        public static Sprite[] DeathFrames(PlaneId plane, MonsterKind kind, int rank, int bossId)
        {
            return Slice(Folder(plane, kind, bossId > 0 ? bossId : rank >= 2 ? 1 : 0), 1, int.MaxValue);
        }

        public static Sprite[] ChargeFrames(PlaneId plane, MonsterKind kind) { return null; }

        public static Sprite[] AttackFrames(PlaneId plane, MonsterKind kind, int rank, int phase)
        {
            if (plane != PlaneId.Volcano || kind != MonsterKind.Walker || rank != 1) return null;
            string folder = ResourceRoot + "/World1/EliteWalkerCharge";
            return phase == 1 ? Slice(folder, 1, 2) : phase == 2 ? Slice(folder, 3, 3) : null;
        }

        private static Sprite[] Slice(string folder, int start, int count)
        {
            if (folder == null) return null;
            string key = folder + "#" + start + ":" + count;
            Sprite[] cached;
            if (Frames.TryGetValue(key, out cached)) return cached;
            TextAsset text = Resources.Load<TextAsset>(folder + "/manifest");
            Manifest manifest = text != null ? JsonUtility.FromJson<Manifest>(text.text) : null;
            if (manifest == null || manifest.frames == null || manifest.frames.Length <= start) return null;
            int length = Math.Min(count, manifest.frames.Length - start);
            var frames = new Sprite[length];
            for (int i = 0; i < length; i++)
            {
                FrameInfo info = manifest.frames[start + i];
                string path = folder + "/" + info.name;
                Sprite sprite = Resources.Load<Sprite>(path);
                if (sprite == null)
                {
                    Texture2D texture = Resources.Load<Texture2D>(path);
                    if (texture == null) return null;
                    sprite = Sprite.Create(texture, new Rect(0, 0, texture.width, texture.height),
                        new Vector2(info.pivotX, info.pivotY), Mathf.Max(1f, info.pixelsPerUnit), 0, SpriteMeshType.FullRect);
                    sprite.name = info.name;
                    RuntimeSprites.Add(sprite);
                }
                frames[i] = sprite;
            }
            Frames[key] = frames;
            return frames;
        }
    }
}
