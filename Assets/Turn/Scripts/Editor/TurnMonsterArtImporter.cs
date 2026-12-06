using System.IO;
using UnityEditor;
using UnityEngine;

namespace Turn.EditorTools
{
    /// <summary>
    /// Assets/Turn/Resources/Monsters/ 下的贴图统一按「清晰的怪物序列帧」导入：
    /// Sprite（Single）、开 Mipmap + 三线性过滤（缩小显示不锯齿）、不压缩、Clamp、最大 512。
    /// 美术以后往 Monsters/&lt;种类&gt;/ 里换图或加帧，不用手动改导入设置；帧按文件名排序播放。
    /// 菜单 Turn → 重新导入怪物贴图：手动强制刷一遍。
    /// </summary>
    public sealed class TurnMonsterArtImporter : AssetPostprocessor
    {
        public const string Folder = "Assets/Turn/Resources/Monsters";
        public const string ConfirmedFolder = "Assets/Turn/Art/Enemies/Resources/TurnEnemies";

        private void OnPreprocessTexture()
        {
            string path = assetPath.Replace('\\', '/');
            if (path.StartsWith(ConfirmedFolder + "/"))
            {
                ConfigureConfirmed(path, (TextureImporter)assetImporter);
                return;
            }
            if (!path.StartsWith(Folder + "/")) return;
            var importer = (TextureImporter)assetImporter;
            importer.textureType = TextureImporterType.Sprite;
            importer.spriteImportMode = SpriteImportMode.Single;
            importer.spritePixelsPerUnit = path.EndsWith("monster_shadow.png") ? 128f : 256f;
            importer.mipmapEnabled = true;
            importer.filterMode = FilterMode.Trilinear;
            importer.alphaIsTransparency = true;
            importer.textureCompression = TextureImporterCompression.Uncompressed;
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.maxTextureSize = 512;
        }

        private static void ConfigureConfirmed(string path, TextureImporter importer)
        {
            string manifestPath = Path.Combine(Path.GetDirectoryName(path), "manifest.json");
            if (!File.Exists(manifestPath)) return;
            var manifest = JsonUtility.FromJson<Turn.View.WorldMonsterArt.Manifest>(File.ReadAllText(manifestPath));
            if (manifest == null || manifest.frames == null) return;
            string name = Path.GetFileNameWithoutExtension(path);
            foreach (var frame in manifest.frames)
            {
                if (frame.name != name) continue;
                importer.textureType = TextureImporterType.Sprite;
                importer.spriteImportMode = SpriteImportMode.Single;
                importer.spritePixelsPerUnit = frame.pixelsPerUnit;
                importer.alphaIsTransparency = true;
                importer.mipmapEnabled = true;
                importer.filterMode = FilterMode.Trilinear;
                importer.textureCompression = TextureImporterCompression.Uncompressed;
                importer.wrapMode = TextureWrapMode.Clamp;
                importer.maxTextureSize = 2048;
                var settings = new TextureImporterSettings();
                importer.ReadTextureSettings(settings);
                settings.spriteAlignment = (int)SpriteAlignment.Custom;
                settings.spritePivot = new Vector2(frame.pivotX, frame.pivotY);
                settings.spriteMeshType = SpriteMeshType.FullRect;
                importer.SetTextureSettings(settings);
                return;
            }
        }

        [MenuItem("Turn/重新导入怪物贴图", false, 31)]
        private static void Reimport()
        {
            string[] guids = AssetDatabase.FindAssets("t:Texture2D", new[] { Folder });
            foreach (string guid in guids)
                AssetDatabase.ImportAsset(AssetDatabase.GUIDToAssetPath(guid), ImportAssetOptions.ForceUpdate);
            Debug.Log("[Turn] 已重新导入怪物贴图 " + guids.Length + " 张");
        }
    }
}
