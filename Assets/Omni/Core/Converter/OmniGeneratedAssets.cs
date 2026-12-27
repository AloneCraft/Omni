using System;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace Omni.Converter
{
    /// <summary>
    /// 生成物を、元の資産の GUID から計算した GUID で置きます。GUID を計算で決めるので、消して作り直しても参照が切れず、
    /// どの生成物にどの GUID を付けたかを記録する必要がありません。
    /// </summary>
    /// <remarks>
    /// <c>AssetDatabase.CreateAsset</c> と <c>CopyAsset</c> は、先に置いた .meta の GUID を使わず、新しい GUID を付けます。
    /// そのため、空の資産を .meta と一緒にファイルとして置いて取り込み、中身は呼び出し側が後から入れます。
    /// </remarks>
    internal static class OmniGeneratedAssets
    {
        internal const long MaterialFileId = 2100000;
        private const long ScriptableObjectFileId = 11400000;

        internal static void CreateMaterial(string assetPath, string guid) =>
            Create(assetPath, guid, 21, MaterialFileId, "Material:\n  serializedVersion: 8\n");

        internal static void CreateScriptableObject<T>(string assetPath, string guid) where T : ScriptableObject
        {
            T instance = ScriptableObject.CreateInstance<T>();
            string script;
            long scriptId;
            try
            {
                if (!AssetDatabase.TryGetGUIDAndLocalFileIdentifier(MonoScript.FromScriptableObject(instance), out script, out scriptId))
                    throw new InvalidOperationException("The script of " + typeof(T).FullName + " is not an asset.");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(instance);
            }
            Create(assetPath, guid, 114, ScriptableObjectFileId,
                "MonoBehaviour:\n  m_Enabled: 1\n  m_Script: {fileID: " + scriptId + ", guid: " + script + ", type: 3}\n");
        }

        private static void Create(string assetPath, string guid, int classId, long fileId, string content)
        {
            WriteMeta(assetPath, guid, fileId);
            File.WriteAllText(Path.GetFullPath(assetPath), "%YAML 1.1\n%TAG !u! tag:unity3d.com,2011:\n--- !u!" + classId + " &" + fileId +
                "\n" + content + "  m_Name: " + Path.GetFileNameWithoutExtension(assetPath) + "\n");
            AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceSynchronousImport | ImportAssetOptions.ForceUpdate);
        }

        /// <summary>資産の GUID を決める .meta を、資産のファイルより先に置きます。</summary>
        internal static void WriteMeta(string assetPath, string guid, long mainObjectId) =>
            File.WriteAllText(Path.GetFullPath(assetPath) + ".meta", "fileFormatVersion: 2\nguid: " + guid +
                "\nNativeFormatImporter:\n  externalObjects: {}\n  mainObjectFileID: " + mainObjectId +
                "\n  userData: \n  assetBundleName: \n  assetBundleVariant: \n");

        /// <summary>生成物を置くフォルダーが無ければ、親から順に作ります。</summary>
        internal static void EnsureFolder(string assetPath)
        {
            string folder = Path.GetDirectoryName(assetPath)?.Replace('\\', '/');
            if (string.IsNullOrEmpty(folder) || AssetDatabase.IsValidFolder(folder)) return;

            string[] parts = folder.Split('/');
            if (!string.Equals(parts[0], "Assets", StringComparison.Ordinal))
                throw new InvalidOperationException("Generated asset folder must be under Assets: " + assetPath);

            string current = parts[0];
            for (int index = 1; index < parts.Length; index++)
            {
                if (string.IsNullOrEmpty(parts[index])) continue;
                string next = current + "/" + parts[index];
                if (!AssetDatabase.IsValidFolder(next))
                {
                    // ディスクにだけあるフォルダーへ CreateFolder を呼ぶと、別名のフォルダーができます。
                    if (Directory.Exists(Path.GetFullPath(next))) AssetDatabase.ImportAsset(next);
                    else AssetDatabase.CreateFolder(current, parts[index]);
                }
                current = next;
            }
        }
    }
}
