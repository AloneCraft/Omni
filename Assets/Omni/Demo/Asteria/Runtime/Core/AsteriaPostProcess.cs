using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Omni.Asteria{
    /// <summary>
    /// Asteria の後処理（URP の Volume。夜の灯り・名所の照らし上げ・金の縁・主星の照り返しのにじみ）。
    /// ブルームは URP の Bloom を使います（全画面の描画だけでコンピュートを使わないので、WebGPU でも同じ経路で動く）。
    /// WebGPU（Web の Player）では、縮小を 1/4・反復を 4 回に落として軽くします。
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(Volume))]
    public sealed class AsteriaPostProcess:MonoBehaviour{
        /// <summary>軽い設定の Bloom の反復の回数（WebGPU）。</summary>
        public const int LightIterations=4;

        private void Start(){
            if(Application.platform!=RuntimePlatform.WebGLPlayer){return;}
            var volume=this.GetComponent<Volume>();
            // profile は実行時の複製（共有の資産を書き換えない）
            if(volume!=null&&volume.profile!=null&&volume.profile.TryGet(out Bloom bloom)){
                bloom.downscale.Override(BloomDownscaleMode.Quarter);
                bloom.maxIterations.Override(LightIterations);
                bloom.highQualityFiltering.Override(false);
            }
        }
    }
}
