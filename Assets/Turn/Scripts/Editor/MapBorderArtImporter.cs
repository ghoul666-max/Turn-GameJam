using System;
using UnityEditor;
using UnityEngine;

namespace Turn.EditorTools
{
    /// <summary>仅设置新增边缘原图的导入参数；源 PNG 不变，不手写 meta。</summary>
    public sealed class MapBorderArtImporter : AssetPostprocessor
    {
        private const string Prefix = "Assets/Turn/Art/Resources/MapBorders/";
        public override uint GetVersion() => 2;
        private void OnPreprocessTexture()
        {
            if (!assetPath.StartsWith(Prefix, StringComparison.Ordinal) || !assetPath.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) return;
            var importer = (TextureImporter)assetImporter;
            importer.textureType = TextureImporterType.Sprite;
            importer.spriteImportMode = SpriteImportMode.Single;
            importer.spritePixelsPerUnit = 100f;
            importer.alphaIsTransparency = true;
            importer.mipmapEnabled = false;
            importer.isReadable = false;
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.filterMode = FilterMode.Bilinear;
            importer.maxTextureSize = 2048;
            bool strip = assetPath.StartsWith(Prefix + "Precomposed/", StringComparison.Ordinal);
            if (strip) importer.textureCompression = TextureImporterCompression.Uncompressed;
            var settings = new TextureImporterSettings(); importer.ReadTextureSettings(settings);
            settings.spriteMeshType = SpriteMeshType.FullRect;
            settings.spriteAlignment = (int)(strip ? SpriteAlignment.Center : SpriteAlignment.BottomCenter);
            settings.spritePivot = strip ? new Vector2(.5f, .5f) : new Vector2(.5f, 0f);
            importer.SetTextureSettings(settings);
        }
    }
}
