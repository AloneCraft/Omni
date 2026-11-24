using Omni.Celestial;

namespace Omni.Demos.Celestial
{
    /// <summary>デモのシーン生成と Editor 検証で共有カタログを解決します。</summary>
    public static class DemoCelestialCatalog
    {
#if UNITY_EDITOR
        public static CelestialCatalogAsset LoadForEditor()
        {
            const string guid = "f97fb8a16e01c454bb4c2cbc8c7c4a30";
            string path = UnityEditor.AssetDatabase.GUIDToAssetPath(guid);
            return UnityEditor.AssetDatabase.LoadAssetAtPath<CelestialCatalogAsset>(path);
        }
#endif
    }
}
