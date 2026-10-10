using System;
using UnityEngine;

namespace Omni.CosmicScale{
    /// <summary>
    /// 画像のガイドの一覧（開発用。配布物には含めない）。星雲の Id、ガイドの画像（make_guides.py が作る 1024² の RGBA）、
    /// 出典の表示（1 行目 = 出典、2 行目 = ライセンス）、ガイドから除いた星の一覧（make_guides.py の CSV。星雲の星として点で描く）を持ちます。
    /// 資産は <see cref="EditorPath"/> にだけ置きます。
    /// Resources に置くと、ガイドを使わない Player（CosmicHierarchy など）にも約 39 MB が入ったため、Editor では AssetDatabase で読み、
    /// CosmicScale の Player ビルドの間だけ PlayerSettings の preloadedAssets に加えます（CosmicScalePlayerBuilder）。
    /// Player では起動時に読み込まれた資産から探します。見つからなければ、星雲は手続き生成の形のままです。
    /// </summary>
    public sealed class CosmicGuideLibrary:ScriptableObject{
        [Serializable]
        public sealed class Entry{
            public string Id;
            public Texture2D Guide;
            public TextAsset Credit;
            /// <summary>星の一覧（CSV。列 px, py, r, g, b と、あれば z。無ければ星を描かない）。</summary>
            public TextAsset Stars;
        }

        /// <summary>開発用プロジェクトの資産の場所。</summary>
        public const string EditorPath="Assets/Omni/Development/DemoAuthoring/CosmicScale/Guides/CosmicGuideLibrary.asset";

        [SerializeField]private Entry[] m_Entries=Array.Empty<Entry>();

        public Entry[] Entries=>this.m_Entries;

        public bool TryGet(string id,out Texture2D guide,out TextAsset credit){
            foreach(Entry entry in this.m_Entries){
                if(entry!=null&&entry.Id==id&&entry.Guide!=null){guide=entry.Guide;credit=entry.Credit;return true;}
            }
            guide=null;credit=null;return false;
        }

        /// <summary>星雲の星の一覧（無ければ false）。</summary>
        public bool TryGetStars(string id,out TextAsset stars){
            foreach(Entry entry in this.m_Entries){
                if(entry!=null&&entry.Id==id&&entry.Stars!=null){stars=entry.Stars;return true;}
            }
            stars=null;return false;
        }

        /// <summary>ガイドの一覧（無ければ null）。</summary>
        public static CosmicGuideLibrary Find(){
#if UNITY_EDITOR
            var library=UnityEditor.AssetDatabase.LoadAssetAtPath<CosmicGuideLibrary>(EditorPath);
            if(library!=null){return library;}
#endif
            CosmicGuideLibrary[] loaded=Resources.FindObjectsOfTypeAll<CosmicGuideLibrary>();
            return loaded.Length>0?loaded[0]:null;
        }
    }
}
