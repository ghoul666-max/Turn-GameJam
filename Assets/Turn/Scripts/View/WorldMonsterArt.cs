using System.Collections.Generic;
using Turn.Core;
using UnityEngine;

namespace Turn.View
{
    /// <summary>Two-world monster skins only. Rank, AI, collision and damage remain simulation-owned.</summary>
    public static class WorldMonsterArt
    {
        private static readonly Dictionary<int, Sprite[]> Bodies = new Dictionary<int, Sprite[]>();
        private static ITurnContext _bossContext;
        private static int _bossFrame = -1;
        private static bool _bossAlive;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetCache()
        {
            Bodies.Clear();
            _bossContext = null;
            _bossFrame = -1;
            _bossAlive = false;
        }

        public static bool BossAlive(ITurnContext ctx)
        {
            if (ctx == null) return false;
            if (ReferenceEquals(ctx, _bossContext) && _bossFrame == Time.frameCount) return _bossAlive;
            _bossContext = ctx;
            _bossFrame = Time.frameCount;
            _bossAlive = false;
            var monsters = ctx.Monsters.Active;
            for (int i = 0; i < monsters.Count; i++)
                if (monsters[i].Alive && monsters[i].Rank >= 2) { _bossAlive = true; break; }
            return _bossAlive;
        }

        public static string BodyPath(PlaneId plane, MonsterKind kind, int rank, bool bossAlive)
        {
            if (plane != PlaneId.Volcano && plane != PlaneId.Ocean) return null;
            string world = plane == PlaneId.Volcano ? "1世界/" : "2世界/";
            if (rank >= 2)
                return world + (plane == PlaneId.Volcano && (kind == MonsterKind.Rotter || kind == MonsterKind.Sniper)
                    ? "怪物系列2/BOSS2" : "怪物系列1/BOSS1");
            if (plane == PlaneId.Volcano)
            {
                if (kind == MonsterKind.Rotter && rank <= 0) return world + "怪物系列2/小毒谭";
                if (kind == MonsterKind.Sniper && rank == 1) return world + "怪物系列2/中激光";
            }
            bool ranged = kind == MonsterKind.Spore || kind == MonsterKind.Sniper;
            string size = rank <= 0 ? "小" : ranged ? "中" : "大";
            if (plane == PlaneId.Ocean && bossAlive)
                size = size == "中" ? "中 （暴怒）" : size + "（暴怒）";
            return world + "怪物系列1/" + size;
        }

        public static Sprite[] BodyFrames(PlaneId plane, MonsterKind kind, int rank, bool bossAlive)
        {
            if (plane != PlaneId.Volcano && plane != PlaneId.Ocean) return null;
            int key = (((int)plane * 32 + (int)kind) * 3 + Mathf.Clamp(rank, 0, 2)) * 2 + (bossAlive ? 1 : 0);
            Sprite[] frames;
            if (Bodies.TryGetValue(key, out frames)) return frames;
            string path = BodyPath(plane, kind, rank, bossAlive);
            Sprite sprite = WorldArtResources.Load(path);
            // A missing rage image falls back to the corresponding normal world image, never a blank body.
            if (sprite == null && plane == PlaneId.Ocean && bossAlive && rank < 2)
                sprite = WorldArtResources.Load(BodyPath(plane, kind, rank, false));
            frames = sprite != null ? new[] { sprite } : null;
            Bodies[key] = frames;
            return frames;
        }

        public static Sprite[] ChargeFrames(PlaneId plane, MonsterKind kind)
        {
            return plane == PlaneId.Volcano && kind == MonsterKind.Charger
                ? WorldArtResources.Sequence("1世界/小怪冲锋") : null;
        }

        public static Sprite[] DeathFrames(PlaneId plane, MonsterKind kind)
        {
            return plane == PlaneId.Volcano && kind == MonsterKind.Rotter
                ? WorldArtResources.Sequence("1世界/毒谭爆炸") : null;
        }
    }
}
