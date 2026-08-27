using System;
using Omni.Localization;
using UnityEditor;
using UnityEngine;

namespace Omni.Saturn.Editor{
    /// <summary>
    /// Saturn Scene Builder群が共有する、GUIDを保つ最小限のAsset操作です。
    /// </summary>
    internal static class SaturnAssetUtility{
        /// <summary>Saturnデモのルートフォルダです。</summary>
        internal const string RootFolder="Assets/Scenes/Saturn";

        /// <summary>
        /// 指定フォルダが存在しない場合、親から順に作成します。
        /// </summary>
        /// <param name="folderPath">Assetsから始まるUnity Assetパス。</param>
        internal static void EnsureFolder(string folderPath){
            if(string.IsNullOrWhiteSpace(folderPath)||!folderPath.StartsWith("Assets",StringComparison.Ordinal)){
                throw new ArgumentException(OmniL10n.Tr("Specify a folder path under Assets."),nameof(folderPath));
            }

            if(AssetDatabase.IsValidFolder(folderPath)){
                return;
            }

            int separator=folderPath.LastIndexOf('/');
            if(separator<=0){
                throw new ArgumentException(OmniL10n.Tr("Could not resolve the parent folder."),nameof(folderPath));
            }

            string parent=folderPath[..separator];
            string leaf=folderPath[(separator+1)..];
            SaturnAssetUtility.EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent,leaf);
        }

        /// <summary>
        /// 指定型のAssetを読み込み、なければ作成します。既存Assetを削除しないためGUIDを保ちます。
        /// </summary>
        /// <typeparam name="T">作成するScriptableObject型。</typeparam>
        /// <param name="assetPath">Assetsから始まる.assetパス。</param>
        /// <param name="wasCreated">今回新規作成した場合はtrue。</param>
        /// <returns>既存または新規のAsset。</returns>
        internal static T LoadOrCreateAsset<T>(string assetPath,out bool wasCreated) where T:ScriptableObject{
            T existing=AssetDatabase.LoadAssetAtPath<T>(assetPath);
            if(existing!=null){
                wasCreated=false;
                return existing;
            }

            int separator=assetPath.LastIndexOf('/');
            if(separator<=0){
                throw new ArgumentException(OmniL10n.Tr("Could not resolve the asset path."),nameof(assetPath));
            }

            SaturnAssetUtility.EnsureFolder(assetPath[..separator]);
            T created=ScriptableObject.CreateInstance<T>();
            AssetDatabase.CreateAsset(created,assetPath);
            wasCreated=true;
            return created;
        }

        /// <summary>
        /// 既存Meshを削除せず中身だけ置き換えます。Scene参照のGUIDを切らないためです。
        /// </summary>
        /// <param name="mesh">保存する一時Mesh。</param>
        /// <param name="assetPath">保存先の.assetパス。</param>
        internal static void SaveMeshKeepingGuid(Mesh mesh,string assetPath){
            if(mesh==null){
                throw new ArgumentNullException(nameof(mesh));
            }

            int separator=assetPath.LastIndexOf('/');
            if(separator<=0){
                throw new ArgumentException(OmniL10n.Tr("Could not resolve the Mesh Asset path."),nameof(assetPath));
            }

            SaturnAssetUtility.EnsureFolder(assetPath[..separator]);
            Mesh existing=AssetDatabase.LoadAssetAtPath<Mesh>(assetPath);
            if(existing==null){
                AssetDatabase.CreateAsset(mesh,assetPath);
                return;
            }

            existing.Clear();
            existing.indexFormat=mesh.indexFormat;
            existing.vertices=mesh.vertices;
            existing.normals=mesh.normals;
            existing.uv=mesh.uv;
            existing.triangles=mesh.triangles;
            existing.RecalculateBounds();
            existing.RecalculateTangents();
            EditorUtility.SetDirty(existing);
            UnityEngine.Object.DestroyImmediate(mesh);
        }
    }
}
