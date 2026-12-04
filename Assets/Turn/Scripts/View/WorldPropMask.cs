using System.Collections.Generic;
using UnityEngine;

namespace Turn.View
{
    /// <summary>地图贴图的低分辨率透明轮廓，碰撞和视线遮挡共用；按 Sprite 缓存。</summary>
    public sealed class WorldPropMask
    {
        private const int SampleWidth = 128;
        private static readonly Dictionary<Sprite, WorldPropMask> Cache = new Dictionary<Sprite, WorldPropMask>();
        public readonly int Columns, Rows;
        public readonly byte[] Cells;

        private WorldPropMask(int columns, int rows, byte[] cells)
        {
            Columns = columns;
            Rows = rows;
            Cells = cells;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetCache() => Cache.Clear();

        public static WorldPropMask Load(Sprite sprite)
        {
            if (Cache.TryGetValue(sprite, out WorldPropMask cached)) return cached;
            int columns = SampleWidth;
            int rows = Mathf.Max(1, Mathf.RoundToInt(columns * sprite.rect.height / sprite.rect.width));
            RenderTexture previous = RenderTexture.active;
            RenderTexture temporary = RenderTexture.GetTemporary(columns, rows, 0, RenderTextureFormat.ARGB32);
            Texture2D readable = null;
            try
            {
                Rect rect = sprite.textureRect;
                Vector2 textureSize = new Vector2(sprite.texture.width, sprite.texture.height);
                Graphics.Blit(sprite.texture, temporary, rect.size / textureSize, rect.position / textureSize);
                RenderTexture.active = temporary;
                readable = new Texture2D(columns, rows, TextureFormat.RGBA32, false);
                readable.ReadPixels(new Rect(0, 0, columns, rows), 0, 0);
                readable.Apply(false);
                Color32[] pixels = readable.GetPixels32();
                var cells = new byte[pixels.Length];
                // Ignore faint export residue outside the painted silhouette.
                for (int i = 0; i < pixels.Length; i++) cells[i] = (byte)(pixels[i].a >= 128 ? 1 : 0);
                var result = new WorldPropMask(columns, rows, cells);
                Cache.Add(sprite, result);
                return result;
            }
            finally
            {
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(temporary);
                if (readable != null)
                {
                    if (Application.isPlaying) Object.Destroy(readable);
                    else Object.DestroyImmediate(readable);
                }
            }
        }

        public bool Contains(Vector2 uv)
        {
            if (uv.x < 0f || uv.y < 0f || uv.x >= 1f || uv.y >= 1f) return false;
            int x = Mathf.FloorToInt(uv.x * Columns);
            int y = Mathf.FloorToInt(uv.y * Rows);
            return Cells[y * Columns + x] != 0;
        }
    }
}
