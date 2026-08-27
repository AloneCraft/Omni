using System;
using UnityEngine;

namespace Omni.Celestial{
    /// <summary>
    /// Resourcesに置いた唯一のSaturnリングAuthoring assetから不変物理Snapshotを読みます。
    /// GalaxyはSaturn Runtimeの具体型を参照せず、このproviderを通じてリング寸法を取得します。
    /// </summary>
    public static class SaturnRingSnapshotProvider{
        /// <summary>Playerで使うResources相対パスです。</summary>
        public const string ResourcePath="Omni/SaturnRingDefinition";

        /// <summary>Editor Builderが同一GUIDを維持して読み書きするassetパスです。</summary>
        public const string AssetPath="Assets/Omni/Resources/Omni/SaturnRingDefinition.asset";

        /// <summary>
        /// 現在のAuthoring assetから検証済み物理Snapshotを取得します。
        /// </summary>
        /// <param name="snapshot">成功時のリング物理Snapshot。</param>
        /// <param name="error">失敗時の日本語エラー。成功時は空文字。</param>
        /// <returns>assetと物理値が有効な場合はtrue。</returns>
        public static bool TryGetSnapshot(out SaturnRingSnapshot snapshot,out string error){
            snapshot=default;
            error=string.Empty;
            ScriptableObject asset=Resources.Load<ScriptableObject>(ResourcePath);
            if(asset==null){
                error=$"共有Saturnリング定義がResourcesにありません: {ResourcePath}";
                return false;
            }

            ISaturnRingDefinitionSource source=asset as ISaturnRingDefinitionSource;
            if(source==null){
                error=$"共有Saturnリング定義がISaturnRingDefinitionSourceを実装していません: {asset.GetType().FullName}";
                return false;
            }

            return source.TryCreateSnapshot(out snapshot,out error);
        }

        /// <summary>
        /// 現在のAuthoring assetからSnapshotを取得し、失敗時は原因を含む例外を送出します。
        /// </summary>
        /// <returns>検証済みのリング物理Snapshot。</returns>
        public static SaturnRingSnapshot GetSnapshotOrThrow(){
            if(TryGetSnapshot(out SaturnRingSnapshot snapshot,out string error)){
                return snapshot;
            }

            throw new InvalidOperationException(error);
        }
    }
}
