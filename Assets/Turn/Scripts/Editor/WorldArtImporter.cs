using UnityEditor;
using UnityEngine;

namespace Turn.EditorTools
{
    /// <summary>只配置用户新增两个世界目录的PNG导入，不改旧图或源图片。</summary>
    public sealed class WorldArtImporter : AssetPostprocessor
    {
        private const string Prefix = "Assets/Turn/Art/Resources/";
        private static bool IsWorldArt(string path)
        {
            return path.StartsWith(Prefix + "1世界/", System.StringComparison.Ordinal) ||
                   path.StartsWith(Prefix + "2世界/", System.StringComparison.Ordinal);
        }
        private void OnPreprocessTexture()
        {
            if (!IsWorldArt(assetPath) || !assetPath.EndsWith(".png", System.StringComparison.OrdinalIgnoreCase)) return;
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
            var settings = new TextureImporterSettings();
            importer.ReadTextureSettings(settings);
            settings.spriteMeshType = SpriteMeshType.FullRect;
            settings.spriteAlignment = (int)SpriteAlignment.Center;
            settings.spritePivot = new Vector2(.5f, .5f);
            importer.SetTextureSettings(settings);
        }
        [MenuItem("Turn/Art/Reimport World 1 and 2 PNGs")]
        public static void ReimportWorldArt()
        {
            string[] ids = AssetDatabase.FindAssets("t:Texture2D", new[] { Prefix + "1世界", Prefix + "2世界" });
            for (int i = 0; i < ids.Length; i++)
                AssetDatabase.ImportAsset(AssetDatabase.GUIDToAssetPath(ids[i]), ImportAssetOptions.ForceUpdate);
            Debug.Log("[Turn] Reimported world art: " + ids.Length + " textures. Source PNGs unchanged.");
        }
    }
}
