using Omni.Verification.Vfx;
using UnityEngine;

namespace Omni.Verification.Ecs
{
    /// <summary>
    /// Entities がある環境でだけコンパイルされ、ECS の実行経路を Runtime の差し込み口へ登録します。
    /// Scene は Entities に依存しない slot だけを保存します。
    /// </summary>
    internal static class RenderingRegressionEcsRegistration
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
#if UNITY_EDITOR
        [UnityEditor.InitializeOnLoadMethod]
#endif
        private static void Register()
        {
            RenderingRegressionExecutionBackends.RegisterEcs(
                InstallEcsBrgDriver,
                () => new RenderingRegressionVfxHybridAnchor());
        }

        private static void InstallEcsBrgDriver(RenderingRegressionEcsBrgSlot slot)
        {
            if (!slot.TryGetComponent(out RenderingRegressionEcsBrgDriver driver))
            {
                driver = slot.gameObject.AddComponent<RenderingRegressionEcsBrgDriver>();
            }

            driver.Configure(slot.Controller, slot.Mesh, slot.Material, slot.Cameras);
        }
    }
}
