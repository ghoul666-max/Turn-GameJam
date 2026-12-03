using System;
using System.Collections.Generic;
using UnityEngine;

namespace Turn.View
{
    /// <summary>新世界素材按路径缓存，未导为Sprite时可从Texture临时创建，不改源文件。</summary>
    public static class WorldArtResources
    {
        private static readonly Dictionary<string, Sprite> Sprites = new Dictionary<string, Sprite>();
        private static readonly Dictionary<string, Sprite[]> Sequences = new Dictionary<string, Sprite[]>();
        private static readonly List<Sprite> RuntimeSprites = new List<Sprite>();

        public static Sprite Load(string path)
        {
            if (string.IsNullOrEmpty(path)) return null;
            Sprite sprite;
            if (Sprites.TryGetValue(path, out sprite)) return sprite;
            sprite = Resources.Load<Sprite>(path);
            if (sprite == null)
            {
                Texture2D texture = Resources.Load<Texture2D>(path);
                if (texture != null)
                {
                    sprite = Sprite.Create(texture, new Rect(0, 0, texture.width, texture.height), new Vector2(.5f, .5f), 100f, 0, SpriteMeshType.FullRect);
                    sprite.name = texture.name;
                    RuntimeSprites.Add(sprite);
                }
            }
            Sprites[path] = sprite;
            return sprite;
        }

        public static Sprite[] Sequence(string folder)
        {
            Sprite[] sequence;
            if (Sequences.TryGetValue(folder, out sequence)) return sequence;
            var textures = Resources.LoadAll<Texture2D>(folder);
            Array.Sort(textures, (a, b) => Number(a.name).CompareTo(Number(b.name)));
            var frames = new List<Sprite>(textures.Length);
            for (int i = 0; i < textures.Length; i++)
            {
                Sprite frame = Load(folder + "/" + textures[i].name);
                if (frame != null) frames.Add(frame);
            }
            sequence = frames.ToArray();
            Sequences[folder] = sequence;
            return sequence;
        }

        private static int Number(string name) { int value; return int.TryParse(name, out value) ? value : int.MaxValue; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetCaches()
        {
            for (int i = 0; i < RuntimeSprites.Count; i++)
                if (RuntimeSprites[i] != null) UnityEngine.Object.Destroy(RuntimeSprites[i]);
            RuntimeSprites.Clear(); Sprites.Clear(); Sequences.Clear();
        }
    }
}
