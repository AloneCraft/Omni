using System;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace Omni.Development.ProjectMaintenance{
    /// <summary>
    /// 開発Editorが接続先を知らせる場所（MCPの登録ファイル）を、共有フォルダーからこのプロジェクトのLibrary内へ移します。
    /// 共有フォルダーに登録すると、開いている全チャットのrelayが一斉に接続します。Unity AI Assistant 2.20.0-pre.1は
    /// 接続ごとの本人確認で相手の実行ファイル全体をメモリへ読み込むため、起動直後にEditorのメモリが数GiB増えます。
    /// 仕組みと、relayをこのEditorへつなぐ手順: DevelopmentDocs/Verification.md「開発EditorのMCP接続先」。
    /// </summary>
    internal static class OmniMcpDiscoveryScope{
        internal const string StatusDirectoryVariable="UNITY_MCP_STATUS_DIR";

        /// <summary>
        /// プロジェクト専用の登録先を返します。relayは登録先をホームフォルダー直下の<c>.unity/mcp/connections</c>に
        /// 固定で探すので、同じ並びにします。画面なしの実行、インポート用の子プロセス、登録先を明示した起動では
        /// <c>null</c>を返し、何も変えません。
        /// </summary>
        internal static string ResolveStatusDirectory(string projectRoot,bool batchMode,bool importWorker,
            string explicitDirectory){
            if(batchMode||importWorker||!string.IsNullOrWhiteSpace(explicitDirectory)){
                return null;
            }
            return Path.Combine(HomeDirectory(projectRoot),".unity","mcp","connections");
        }

        /// <summary>relayの起動時に<c>USERPROFILE</c>へ渡すと、このプロジェクトのEditorだけを見つけるフォルダーです。</summary>
        internal static string HomeDirectory(string projectRoot){
            return Path.Combine(projectRoot,"Library","OmniMcpDiscovery");
        }

        [InitializeOnLoadMethod]
        private static void Configure(){
            //ブリッジは読み込みの後に遅れて起動するので、それより前のこの時点で登録先を決める。
            string directory=ResolveStatusDirectory(Path.GetDirectoryName(Application.dataPath),Application.isBatchMode,
                AssetDatabase.IsAssetImportWorkerProcess(),Environment.GetEnvironmentVariable(StatusDirectoryVariable));
            if(directory!=null){
                Environment.SetEnvironmentVariable(StatusDirectoryVariable,directory,EnvironmentVariableTarget.Process);
            }
        }
    }
}
