using System;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace Turn.EditorTools
{
    /// <summary>处理后的特效按各组 manifest 导入；弩继续由原有 importer 负责，保证已接入的尺寸不变。</summary>
    public sealed class PreparedEffectArtImporter : AssetPostprocessor
    {
        internal const string Root = "Assets/Turn/Art/Resources/Effects";

        public override uint GetVersion() => 1;

        private void OnPreprocessTexture()
        {
            if (!assetPath.StartsWith(Root + "/", StringComparison.Ordinal) ||
                assetPath.StartsWith(CrossbowBurstArtImporter.Folder + "/", StringComparison.Ordinal) ||
                !assetPath.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) return;
            string manifestPath = Path.Combine(Path.GetDirectoryName(assetPath), "manifest.json");
            if (!File.Exists(manifestPath)) return;
            context.DependsOnSourceAsset(manifestPath.Replace('\\', '/'));
            var data = JsonUtility.FromJson<PreparedEffectManifest>(File.ReadAllText(manifestPath));
            if (data == null || data.version != 1 || data.spritePivot == null || data.spritePivot.Length != 2 ||
                data.pixelsPerUnit <= 0f) return;
            var importer = (TextureImporter)assetImporter;
            importer.textureType = TextureImporterType.Sprite;
            importer.spriteImportMode = SpriteImportMode.Single;
            importer.spritePixelsPerUnit = data.pixelsPerUnit;
            importer.alphaIsTransparency = !data.opaqueBackground;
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
            settings.spritePivot = new Vector2(data.spritePivot[0], data.spritePivot[1]);
            importer.SetTextureSettings(settings);
        }

        private static void OnPostprocessAllAssets(string[] imported, string[] deleted, string[] moved, string[] movedFrom)
        {
            foreach (string path in imported)
            {
                if (!path.StartsWith(Root + "/", StringComparison.Ordinal)) continue;
                if (!path.EndsWith(".png", StringComparison.OrdinalIgnoreCase) && !path.EndsWith("manifest.json", StringComparison.Ordinal)) continue;
                PreparedEffectClips.Queue();
                break;
            }
        }
    }

    [Serializable]
    internal sealed class PreparedEffectManifest
    {
        public int version;
        public float[] spritePivot;
        public float pixelsPerUnit;
        public float framesPerSecond;
        public bool loop;
        public float fadeOutSeconds;
        public bool fadeWithinSequence;
        public float initialOpacity;
        public bool opaqueBackground;
        public PreparedEffectFrame[] frames;
    }

    [Serializable]
    internal sealed class PreparedEffectFrame
    {
        public string name;
    }
}
