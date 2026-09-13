using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor
{
    /// <summary>
    /// 生成済みmain assetから到達できない、同一ファイル内の古いサブアセットを除去します。
    /// </summary>
    public static class ReferencedSubAssetCleaner
    {
        /// <summary>
        /// main assetのSerializedObject参照を辿り、参照されていないサブアセットを除去します。
        /// </summary>
        /// <param name="mainAsset">整理するassetファイルのmain assetです。nullは許可しません。</param>
        /// <returns>除去したサブアセット数です。保存は呼び出し側が行います。</returns>
        public static int RemoveUnreferencedSubAssets(UnityEngine.Object mainAsset)
        {
            if (mainAsset == null)
            {
                throw new ArgumentNullException(nameof(mainAsset));
            }

            string assetPath = AssetDatabase.GetAssetPath(mainAsset);
            if (string.IsNullOrEmpty(assetPath) || !AssetDatabase.IsMainAsset(mainAsset))
            {
                throw new ArgumentException(
                    "Project内のmain assetを指定してください。",
                    nameof(mainAsset));
            }

            var reachable = new HashSet<UnityEngine.Object>();
            var pending = new Queue<UnityEngine.Object>();
            pending.Enqueue(mainAsset);

            while (pending.Count > 0)
            {
                UnityEngine.Object current = pending.Dequeue();
                if (current == null || !reachable.Add(current))
                {
                    continue;
                }

                using var serialized = new SerializedObject(current);
                SerializedProperty property = serialized.GetIterator();
                while (property.Next(true))
                {
                    if (property.propertyType != SerializedPropertyType.ObjectReference)
                    {
                        continue;
                    }

                    UnityEngine.Object referenced = property.objectReferenceValue;
                    if (referenced != null &&
                        string.Equals(
                            AssetDatabase.GetAssetPath(referenced),
                            assetPath,
                            StringComparison.Ordinal))
                    {
                        pending.Enqueue(referenced);
                    }
                }
            }

            int removedCount = 0;
            foreach (UnityEngine.Object asset in AssetDatabase.LoadAllAssetsAtPath(assetPath))
            {
                if (asset == null || reachable.Contains(asset) || AssetDatabase.IsMainAsset(asset))
                {
                    continue;
                }

                AssetDatabase.RemoveObjectFromAsset(asset);
                UnityEngine.Object.DestroyImmediate(asset);
                removedCount++;
            }

            if (removedCount > 0)
            {
                EditorUtility.SetDirty(mainAsset);
            }

            return removedCount;
        }
    }
}
