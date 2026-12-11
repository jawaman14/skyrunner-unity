using UnityEditor;

namespace Skyrunner.Client.Editor
{
    /// <summary>
    /// Import settings for the fetched CC0 files under Assets/Skyrunner/External (tools/assets/fetch_assets.py): normal
    /// maps as normal maps, colour maps in sRGB, and the sky's HDR panorama without mipmaps (they seam at the wrap).
    /// </summary>
    public sealed class ExternalAssetImport : AssetPostprocessor
    {
        private void OnPreprocessTexture()
        {
            if (!assetPath.Contains("/Skyrunner/External/"))
                return;
            var ti = (TextureImporter)assetImporter;
            ti.maxTextureSize = 2048;
            if (assetPath.Contains("_nor_gl_"))
            {
                ti.textureType = TextureImporterType.NormalMap;
                ti.sRGBTexture = false;
            }
            else if (assetPath.EndsWith(".hdr"))
            {
                ti.textureType = TextureImporterType.Default;
                ti.mipmapEnabled = false;
                ti.wrapModeU = UnityEngine.TextureWrapMode.Repeat;
                ti.wrapModeV = UnityEngine.TextureWrapMode.Clamp;
                ti.textureCompression = TextureImporterCompression.CompressedHQ;
            }
            else
            {
                ti.textureType = TextureImporterType.Default;
                ti.sRGBTexture = true;
                ti.wrapMode = UnityEngine.TextureWrapMode.Repeat;
            }
        }
    }
}
