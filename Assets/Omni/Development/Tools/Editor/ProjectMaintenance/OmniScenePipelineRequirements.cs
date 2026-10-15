using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Omni.Development.ProjectMaintenance{
    /// <summary>
    /// 外部から取り込んだデモのSceneが前提にするURP資産の登録表です。登録したフォルダーのSceneを
    /// 読み込んでいる間だけ、<see cref="OmniScenePipelineSwitcher"/>が品質レベルのURP資産を差し替えます。
    /// 新しい公式デモを取り込んだら、そのフォルダーと前提のURP資産を1件足します（コードの変更は要りません）。
    /// どのURP資産が前提かは名前やComponentから推測せず、この表だけを正本にします。
    /// </summary>
    internal sealed class OmniScenePipelineRequirements:ScriptableObject{
        internal const string AssetPath=
            "Assets/Omni/Development/Tools/Editor/ProjectMaintenance/OmniScenePipelineRequirements.asset";

        /// <summary>フォルダー1つ分の登録です。</summary>
        [Serializable]
        internal sealed class Entry{
            [Tooltip("Sceneのフォルダー（Assets/から始まるパス）。この下のSceneすべてに適用します。")]
            public string sceneFolder=string.Empty;

            [Tooltip("そのSceneを開いている間、品質レベルに割り当てるURP資産。")]
            public RenderPipelineAsset pipelineAsset;

            [Tooltip("そのSceneを開いている間、URP資産のRendererのうちForwardのものをメモリ上だけForward+にする。"+
                "Scene BRGはForwardの追加ライトを受けられずLegacyで描き、Legacyは保守Boundsで物体ごとの反射Probeを選び違えるため。")]
            public bool forwardPlusWhileLoaded;

            public Entry(){
            }

            internal Entry(string sceneFolder,RenderPipelineAsset pipelineAsset,bool forwardPlusWhileLoaded=false){
                this.sceneFolder=sceneFolder;
                this.pipelineAsset=pipelineAsset;
                this.forwardPlusWhileLoaded=forwardPlusWhileLoaded;
            }
        }

        [SerializeField]
        private List<Entry> entries=new List<Entry>();

        internal IReadOnlyList<Entry> Entries=>this.entries;

        /// <summary>登録表の資産を読みます。無ければnullです。</summary>
        internal static OmniScenePipelineRequirements Load(){
            return AssetDatabase.LoadAssetAtPath<OmniScenePipelineRequirements>(AssetPath);
        }

        /// <summary>
        /// Sceneのパスが前提にするURP資産を返します。登録が無ければnullです。
        /// 複数のフォルダーが当たるときは最も深いフォルダーの登録を使います。
        /// </summary>
        internal static RenderPipelineAsset Resolve(IReadOnlyList<Entry> entries,string scenePath){
            if(entries==null||string.IsNullOrEmpty(scenePath)){
                return null;
            }

            string path=scenePath.Replace('\\','/');
            Entry best=null;
            int bestLength=-1;
            for(int i=0;i<entries.Count;i++){
                Entry entry=entries[i];
                if(entry==null||entry.pipelineAsset==null||string.IsNullOrWhiteSpace(entry.sceneFolder)){
                    continue;
                }

                string folder=NormalizeFolder(entry.sceneFolder);
                if(path.StartsWith(folder,StringComparison.Ordinal)&&folder.Length>bestLength){
                    best=entry;
                    bestLength=folder.Length;
                }
            }

            if(best==null){
                return null;
            }else{
                return best.pipelineAsset;
            }
        }

        /// <summary>このSceneのパスが前提にするURP資産を返します。登録が無ければnullです。</summary>
        internal RenderPipelineAsset Resolve(string scenePath){
            return Resolve(this.entries,scenePath);
        }

        /// <summary>登録表のURP資産のどれかならtrueです。</summary>
        internal bool Contains(RenderPipelineAsset asset){
            if(asset==null){
                return false;
            }

            for(int i=0;i<this.entries.Count;i++){
                if(this.entries[i]!=null&&this.entries[i].pipelineAsset==asset){
                    return true;
                }
            }

            return false;
        }

        /// <summary>このURP資産の登録が、開いている間ForwardのRendererをForward+にするならtrueです。</summary>
        internal bool RequiresForwardPlus(RenderPipelineAsset asset){
            if(asset==null){
                return false;
            }

            for(int i=0;i<this.entries.Count;i++){
                if(this.entries[i]!=null&&this.entries[i].pipelineAsset==asset&&this.entries[i].forwardPlusWhileLoaded){
                    return true;
                }
            }

            return false;
        }

        /// <summary>区切り文字を/にそろえ、末尾を/で終えます（"Foo"が"FooBar"に当たらないように）。</summary>
        private static string NormalizeFolder(string folder){
            string normalized=folder.Trim().Replace('\\','/');
            if(!normalized.EndsWith("/",StringComparison.Ordinal)){
                normalized+="/";
            }

            return normalized;
        }
    }
}
