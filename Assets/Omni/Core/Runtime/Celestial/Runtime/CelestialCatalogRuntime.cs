using System;
using UnityEngine;

namespace Omni.Celestial{
    /// <summary>
    /// Resourcesに置いた共有CelestialCatalogAssetを、検証済み不変Snapshotとして提供します。
    /// GalaxyとSaturnは同じAuthoring assetを参照し、物理定数を個別の静的表へ複製しません。
    /// </summary>
    public static class CelestialCatalogRuntime{
        /// <summary>Playerで使うResources相対パスです。</summary>
        public const string ResourcePath="Omni/CelestialCatalog";

        /// <summary>Editor Builderが同一GUIDを維持して読み書きするassetパスです。</summary>
        public static string AssetPath=>OmniProductPaths.Combine("Resources/Omni/CelestialCatalog.asset");

        private static CelestialCatalogAsset s_CachedAsset;
        private static int s_CachedRevision;
        private static CelestialCatalogSnapshot s_CachedSnapshot;
        private static string s_CachedError;

        /// <summary>
        /// 共有Authoring assetから検証済みSnapshotを取得します。
        /// 同一asset・同一revisionでは前回の不変Snapshotを再利用します。
        /// </summary>
        /// <param name="snapshot">成功時の共有Celestial Snapshot。</param>
        /// <param name="error">失敗時の日本語エラー。成功時は空文字。</param>
        /// <returns>assetと内容が有効な場合はtrue。</returns>
        public static bool TryGetSnapshot(out CelestialCatalogSnapshot snapshot,out string error){
            return TryGetSnapshot(Resources.Load<CelestialCatalogAsset>(ResourcePath),out snapshot,out error);
        }

        /// <summary>明示的に指定されたカタログを検証します。</summary>
        public static bool TryGetSnapshot(CelestialCatalogAsset asset,out CelestialCatalogSnapshot snapshot,out string error){
            if(asset==null){
                snapshot=null;
                error="天体カタログが指定されていません。";
                return false;
            }

            if(ReferenceEquals(asset,s_CachedAsset)&&asset.Revision==s_CachedRevision){
                snapshot=s_CachedSnapshot;
                error=s_CachedError??string.Empty;
                return snapshot!=null;
            }

            s_CachedAsset=asset;
            s_CachedRevision=asset.Revision;
            if(asset.TryCreateSnapshot(out CelestialCatalogSnapshot created,out CelestialCatalogValidationResult validation)){
                s_CachedSnapshot=created;
                s_CachedError=string.Empty;
                snapshot=created;
                error=string.Empty;
                return true;
            }

            s_CachedSnapshot=null;
            s_CachedError=$"共有CelestialCatalogAssetが無効です: {validation.ToDisplayString()}";
            snapshot=null;
            error=s_CachedError;
            return false;
        }

        /// <summary>
        /// 共有Authoring assetからSnapshotを取得し、失敗時は原因を含む例外を送出します。
        /// </summary>
        /// <returns>検証済みの共有Celestial Snapshot。</returns>
        public static CelestialCatalogSnapshot GetSnapshotOrThrow(){
            return GetSnapshotOrThrow(Resources.Load<CelestialCatalogAsset>(ResourcePath));
        }

        /// <summary>明示的に指定されたカタログから検証済みSnapshotを取得します。</summary>
        public static CelestialCatalogSnapshot GetSnapshotOrThrow(CelestialCatalogAsset asset){
            if(TryGetSnapshot(asset,out CelestialCatalogSnapshot snapshot,out string error)){
                return snapshot;
            }

            throw new InvalidOperationException(error);
        }

#if UNITY_EDITOR
        /// <summary>
        /// Editor Builderが同一revisionのassetを更新した直後に、次回読み込みを強制します。
        /// </summary>
        public static void InvalidateCacheForEditor(){
            s_CachedAsset=null;
            s_CachedRevision=0;
            s_CachedSnapshot=null;
            s_CachedError=null;
        }
#endif
    }
}
