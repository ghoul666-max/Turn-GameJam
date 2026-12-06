using System;
using UnityEditor;
using UnityEngine;

namespace Turn.EditorTools
{
    /// <summary>金色弩爆发帧：统一画布 2144×1056，箭尖 (2133,528)，发射端 (8,528)。不修改 PNG。</summary>
    public sealed class CrossbowBurstArtImporter : AssetPostprocessor
    {
        public const string Folder = "Assets/Turn/Art/Resources/Effects/CrossbowBurst";
        public const float PixelsPerUnit = 2125f; // 箭尖与发射端的距离，故 X 缩放 1 = 箭流长 1 世界单位。

        public override uint GetVersion() => 1;

        private void OnPreprocessTexture()
        {
            if (!assetPath.StartsWith(Folder + "/", StringComparison.Ordinal) ||
                !assetPath.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) return;
            var importer = (TextureImporter)assetImporter;
            importer.textureType = TextureImporterType.Sprite;
            importer.spriteImportMode = SpriteImportMode.Single;
            importer.spritePixelsPerUnit = PixelsPerUnit;
            importer.alphaIsTransparency = true;
            importer.mipmapEnabled = false;
            importer.isReadable = false;
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.filterMode = FilterMode.Bilinear;
            importer.textureCompression = TextureImporterCompression.Uncompressed;
            importer.maxTextureSize = 4096;
            importer.npotScale = TextureImporterNPOTScale.None;
            var settings = new TextureImporterSettings();
            importer.ReadTextureSettings(settings);
            settings.spriteMeshType = SpriteMeshType.FullRect;
            settings.spriteAlignment = (int)SpriteAlignment.Custom;
            settings.spritePivot = new Vector2(8f / 2144f, 0.5f);
            importer.SetTextureSettings(settings);
        }
    }
}
