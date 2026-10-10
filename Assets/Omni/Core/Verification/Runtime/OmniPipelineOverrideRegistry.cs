using UnityEngine;

namespace Omni.Verification
{
    /// <summary>
    /// 検証コードが品質レベルの URP 資産を一時的に差し替えている間を数えます。
    /// URP はパイプラインを作るたびに資産の MSAA を <see cref="QualitySettings.antiAliasing"/> へ書き写すため、
    /// 差し替え中に保存（Editor の終了時など）されると、一時的な資産と値が
    /// ProjectSettings/QualitySettings.asset に残ります。Editor の保存ガードは、数えている間だけ
    /// QualitySettings.asset を保存から外します。外した変更は残り、元へ戻した後の保存で書かれます。
    /// </summary>
    internal static class OmniPipelineOverrideRegistry
    {
        private static int s_ActiveCount;

        internal static bool IsActive => s_ActiveCount > 0;

        internal static int ActiveCount => s_ActiveCount;

        internal static void Acquire()
        {
            s_ActiveCount++;
        }

        /// <summary>対応の無い Release は何もしません（負にすると、次の差し替えを数えなくなるため）。</summary>
        internal static void Release()
        {
            if (s_ActiveCount == 0)
            {
                return;
            }

            s_ActiveCount--;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            s_ActiveCount = 0;
        }
    }
}
