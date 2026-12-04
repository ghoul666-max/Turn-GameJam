using UnityEditor;
using UnityEngine;

namespace Turn.EditorTools
{
    /// <summary>只配置用户新增两个世界目录的PNG导入，不改旧图或源图片。</summary>
    public sealed class WorldArtImporter : AssetPostprocessor
    {
        private const string Prefix = "Assets/Turn/Art/Resources/";
        private const string VolcanoGround = Prefix + "1世界/地图及其附带立体细节/地图.png";
        private const int VolcanoSeamWidth = 8;
        private static readonly Color32 VolcanoGroundColor = new Color32(200, 155, 216, 255); // #C89BD8

        public override uint GetVersion() => 1;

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

        private void OnPostprocessTexture(Texture2D texture)
        {
            if (assetPath != VolcanoGround) return;

            // 右侧色带随地面平铺重复。只在导入时用原图底色盖住这 8 列。
            int stripWidth = Mathf.Min(VolcanoSeamWidth, texture.width);
            var strip = new Color32[stripWidth * texture.height];
            System.Array.Fill(strip, VolcanoGroundColor);
            texture.SetPixels32(texture.width - stripWidth, 0, stripWidth, texture.height, strip);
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
