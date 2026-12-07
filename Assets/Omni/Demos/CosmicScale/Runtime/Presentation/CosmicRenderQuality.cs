using UnityEngine;

namespace Omni.CosmicScale{
    /// <summary>
    /// 描画の品質の切り替え（DevelopmentDocs/Plans/CosmicNebula3D.md の段階 5）。実時間（Player・Editor の再生）は既定の品質のまま、
    /// 録画（1 フレームずつ書き出すので遅くてよい）では体積の光線の歩数を <see cref="RecordingStepScale"/> 倍にします。
    /// global の _CosmicQualitySteps を設定し、体積のシェーダー（CosmicVolumeShading.hlsl）が歩数に掛けます（未設定の 0 と 1 未満は 1 として扱う）。
    /// </summary>
    public static class CosmicRenderQuality{
        /// <summary>録画の体積の歩数の倍率。</summary>
        public const float RecordingStepScale=2f;
        private static readonly int StepsId=Shader.PropertyToID("_CosmicQualitySteps");

        /// <summary>録画の品質か。</summary>
        public static bool Recording{get;private set;}

        /// <summary>録画の品質（true）か実時間の品質（false）へ切り替えます。</summary>
        public static void SetRecording(bool recording){
            Recording=recording;
            Shader.SetGlobalFloat(StepsId,recording?RecordingStepScale:1f);
        }

        /// <summary>体積の歩数の倍率（global の値。検証用）。</summary>
        public static float StepScale=>Mathf.Max(Shader.GetGlobalFloat(StepsId),1f);
    }
}
