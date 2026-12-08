using System;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace Turn.EditorTools
{
    /// <summary>横斩原图自动导入；保持原始像素，以不透明主体高度对齐真实判定。</summary>
    public sealed class BladeSlashArtImporter : AssetPostprocessor
    {
        private const string Source = "Assets/Turn/Art/BladeSlash.png";
        private const string Target = "Assets/Turn/Art/Resources/Effects/BladeSlash/blade_slash.png";

        public override uint GetVersion() => 1;

        [InitializeOnLoadMethod]
        private static void QueueCopy() { EditorApplication.delayCall += CopySource; }

        private static void CopySource()
        {
            if (!File.Exists(Source)) return;
            if (File.Exists(Target) && File.GetLastWriteTimeUtc(Source) <= File.GetLastWriteTimeUtc(Target)) return;
            Directory.CreateDirectory(Path.GetDirectoryName(Target));
            File.Copy(Source, Target, true);
            AssetDatabase.ImportAsset(Target, ImportAssetOptions.ForceUpdate);
        }

        private static void OnPostprocessAllAssets(string[] imported, string[] deleted, string[] moved, string[] movedFrom)
        {
            foreach (string path in imported)
                if (string.Equals(path, Source, StringComparison.OrdinalIgnoreCase)) { QueueCopy(); break; }
        }

        private void OnPreprocessTexture()
        {
            if (!string.Equals(assetPath, Target, StringComparison.OrdinalIgnoreCase)) return;
            var importer = (TextureImporter)assetImporter;
            importer.textureType = TextureImporterType.Sprite;
            importer.spriteImportMode = SpriteImportMode.Single;
            importer.alphaIsTransparency = true;
            importer.mipmapEnabled = false;
            importer.isReadable = false;
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.filterMode = FilterMode.Bilinear;
            importer.textureCompression = TextureImporterCompression.Uncompressed;
            importer.maxTextureSize = 8192;
            importer.npotScale = TextureImporterNPOTScale.None;
            var texture = new Texture2D(2, 2);
            try
            {
                if (!ImageConversion.LoadImage(texture, File.ReadAllBytes(assetPath))) return;
                Color32[] pixels = texture.GetPixels32();
                int low = texture.height, high = -1;
                // 中部一半的长度厚度稳定；排除两端收尖和低透明度光晕。
                for (int y = 0; y < texture.height; y++)
                    for (int x = texture.width / 4; x < texture.width * 3 / 4; x++)
                        if (pixels[y * texture.width + x].a >= 240)
                        { low = Math.Min(low, y); high = Math.Max(high, y); break; }
                if (high < low) { low = 0; high = texture.height - 1; }
                importer.spritePixelsPerUnit = high - low + 1;
                var settings = new TextureImporterSettings();
                importer.ReadTextureSettings(settings);
                settings.spriteMeshType = SpriteMeshType.FullRect;
                settings.spriteAlignment = (int)SpriteAlignment.Custom;
                settings.spritePivot = new Vector2(.5f, (low + high + 1f) / (2f * texture.height));
                settings.spriteBorder = new Vector4(0f, low, 0f, texture.height - high - 1);
                importer.SetTextureSettings(settings);
            }
            finally { UnityEngine.Object.DestroyImmediate(texture); }
        }
    }
}
