using UnityEngine;

namespace Omni.VirtualObject{
    /// <summary>表現が共有する小さな補助（Unity の null 判定と、Edit Mode でも安全な破棄）。</summary>
    internal static class VirtualObjectUtility{
        /// <summary>Unity の「破棄済み」も null として扱う。</summary>
        internal static bool Alive(Object value)=>value!=null;

        /// <summary>Play 中は Destroy（フレームの終わり）、Edit Mode は DestroyImmediate。</summary>
        internal static void Dispose(Object value){
            if(value==null){return;}
            if(Application.isPlaying){Object.Destroy(value);}else{Object.DestroyImmediate(value);}
        }
    }
}
