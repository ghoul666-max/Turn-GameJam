using System;
using UnityEngine;
using Turn.Core;

namespace Turn.View
{
    /// <summary>
    /// 火山位面的「熔岩巨石」整套（12/02 第三版）：4 张骨堆贴图 + 按 PNG alpha 生成的占用网格碰撞。
    /// 每块石头的碰撞数据是 64 列 × N 行的 0/1 网格（base64），**行 0 = 图片底部**（与 Unity 纹理/碰撞原点一致）。
    /// 网格紧贴贴图可见边缘（含缺口）；F2 时会画成红色半透明覆盖层，与贴图共用同一坐标系。
    /// 运行时在 Awake 阶段重建 VolcanoRoot/VolcanoObstacles：删掉旧白模障碍，只留这 4 块。
    /// </summary>
    public static class VolcanoBoulders
    {
        private struct Boulder
        {
            public string Name;
            public string Sprite;
            public Vector2 Position;
            public float Width;
            public int Cols;
            public int Rows;
            public string Cells;
        }

        private static readonly Boulder[] All =
        {
            new Boulder
            {
                Name = "熔岩巨石_1", Sprite = "Obstacles/boulder_1", Position = new Vector2(-11f, 5f), Width = 2.6f,
                Cols = 64, Rows = 68,
                Cells = "AAAfwAAAAAAAA//gAAAAAAAP/+AAAAAAAB//8B4AAAAAH//wP4AAAAA///h/gAAAAH///P/AAAAAf////+AAAAD/////4AAAAf/////wAAAB//////gAAAP//////AAAB//////+AAAH//////4AAA///////wAAH///////gAAf//////+AAD///////8AAP///////4AA////////gAD///////+AAf///////4AB////////gAH///////+AA////////4AD////////gAP///////+AA////////4AD////////gAH////////AAf///////8AA////////wAD////////gAH////////AAP///////+AAf///////4AB////////wAH////////gAf////////AB////////8AH////////4Af////////gA/////////AD////////8AP////////4Af////////wA/////////AB////////+AD////////4AH////////gAP////////AAf///////8AA////////gAB///////+AAD///////wAAP///////AAAf//////4AAB///////AAAB//////8AAAA//////gAAAAP////+AAAAAH////wAAAAAD///AAAAAAAD//4AAAAAAAD//AAAAAAAAD/8AAAAAAAAD/AAAAAAAAADgAAA==",
            },
            new Boulder
            {
                Name = "熔岩巨石_2", Sprite = "Obstacles/boulder_2", Position = new Vector2(9f, -6f), Width = 2.8f,
                Cols = 64, Rows = 43,
                Cells = "AAAA8AAAAAAAAAf/AAAAAAAAH///HAAAAAD/////gAAAB//////AAAA///////AAAf///////AAH////////AAf////////gD/////////wP/////////B/////////+H/////////4//////////z//////////f/////////5//////////n/////////+f/////////x//////////H/////////4P/////////gf////////+B/////////8D/////////wP/////////Af////////+B/////////4H/////////gf////////+A/////////4D/////////AP////////8A/////////gB////////8AD////////wAD///////+AAH///////gAAH//////8AAAD8AD///AAAAAAAB//wAAAAAAAA/8AAAAAAAAA4AAA=",
            },
            new Boulder
            {
                Name = "熔岩巨石_3", Sprite = "Obstacles/boulder_3", Position = new Vector2(14f, 6f), Width = 2.4f,
                Cols = 64, Rows = 63,
                Cells = "AAAAAB/gAAAAAAAAP/wAAAAAAAB//gAAAAAAAP//AAAAAAAB//+AAAAAAAH//4GAAAAAA///h+AAAAAD//8P8AAAAAP//g/4AAAAA//4H/wAAAB//8A//gAAAf//AD/+AAAD//4Af/4AAAf//gB//gAAD///AD//AAAP//+AP/8AAA///8Af/wAAD///4A/+AAAP///gB/4AAA///+AH/AAAH///4DP8AAD////n//gAA////8//8AAH//wAH//AAA///gAf/8AAD///AB//wAAP//8AH//gAA///4AP/+AAD///gAf/4AA////YB//gAP/////z/+AB////////4Af//g/////gD//+AH///8Af//4Af///wB///gA////AP//+AB///4A///4AH///gH///D////8Af//gf////wB//wB////8AP/8AH////AA//gAf///8AD/8AA////wAP/gAD////AAf+AAH///8AA/wAAf///gAA8AAB///8AABgAAD///gAAAAAAP/54AAAAAAA//gAAAAAAAD/+AAAAAAAAP/4AAAAAAAA//gAAAAAAAH/+AAAAAAAAf/4AAAAAAAB//gAAAAAAAH/+AAAAAAAAf/wAAAAAAAA//AAAAAAAAB/4AAAAAAAAD4AAAAAAAAAMAAAAA",
            },
            new Boulder
            {
                Name = "熔岩巨石_4", Sprite = "Obstacles/boulder_4", Position = new Vector2(-4f, -9f), Width = 3f,
                Cols = 64, Rows = 29,
                Cells = "AAOAAAAAAAAAD/AAAAAAAAA//AAAAYAAAP//gH+D4AAD///g//f4AA////P///4AH////////wA/////////wH/////////gf/////////D/////////+P/////////4f/////////h//////////D/////////8D/////////4H/////////gP////////+AP////////4AP////////wAH///////+AAAAA/////4AAAAAAf///AAAAAAD/3/8AAAAAAP+P/AAAAAAAPw/4AAAAAAAAD/AAAAAAAAAHwAAAAAAAAAEAA==",
            },
        };

        /// <summary>四块巨石的落点（给别的装饰避让用）。</summary>
        public static readonly Vector2[] Spots =
        {
            new Vector2(-11f, 5f), new Vector2(9f, -6f), new Vector2(14f, 6f), new Vector2(-4f, -9f),
        };
        /// <summary>重建火山位面的遮挡物容器：删掉原有白模障碍，换成 4 块带网格判定的骨堆巨石。</summary>
        public static void Rebuild(MapManager map)
        {
            if (map == null) return;
            GameObject root = map.GetRoot(PlaneId.Volcano);
            if (root == null) return;

            Transform old = root.transform.Find("VolcanoObstacles");
            if (old != null)
            {
                if (Application.isPlaying) UnityEngine.Object.Destroy(old.gameObject);
                else UnityEngine.Object.DestroyImmediate(old.gameObject);
            }

            var container = new GameObject("VolcanoObstacles");
            container.transform.SetParent(root.transform, false);

            for (int i = 0; i < All.Length; i++)
            {
                Boulder def = All[i];
                var go = new GameObject(def.Name);
                go.transform.SetParent(container.transform, false);
                go.transform.position = new Vector3(def.Position.x, def.Position.y, 0f);
                go.transform.localScale = new Vector3(def.Width, def.Width, 1f);

                var sr = go.AddComponent<SpriteRenderer>();
                sr.sprite = Resources.Load<Sprite>(def.Sprite);
                sr.color = Color.white;
                sr.sortingOrder = ViewMath.ObstacleOrder;

                var obstacle = go.AddComponent<Obstacle>();
                obstacle.ConfigureGrid(ObstacleKind.Solid, Decode(def), def.Cols, def.Rows);
            }
        }

        /// <summary>base64 → 行优先 0/1 网格（行 0 = 底部；每字节 MSB 先的 8 个格子）。</summary>
        private static byte[] Decode(Boulder def)
        {
            byte[] packed = Convert.FromBase64String(def.Cells);
            int total = def.Cols * def.Rows;
            var cells = new byte[total];
            for (int i = 0; i < total; i++)
            {
                int b = i >> 3;
                int bit = 7 - (i & 7);
                if (b < packed.Length) cells[i] = (byte)((packed[b] >> bit) & 1);
            }
            return cells;
        }
    }
}