using Omni.Editor.Build;
using UnityEditor;

namespace Omni.Development.ProjectMaintenance
{
    /// <summary>
    /// 開発環境（配布しない<c>Assets/Omni/Development</c>）で、DOTS／Entities Graphicsのコンテンツも対数レンダリングへ
    /// 切り替えられるように製品へ許可を登録します。許可がある間、Omni Managerの切替とPlayer Buildは拒否の代わりに警告を出します。
    /// 配布パッケージにはこのコードが含まれないため、利用者の環境では製品の0.1どおり拒否されます。
    /// 設計: DevelopmentDocs/Plans/DotsRadialDevelopmentSwitch.md。
    /// </summary>
    [InitializeOnLoad]
    internal static class OmniDevelopmentDotsAllowance
    {
        private static System.IDisposable s_Registration;

        static OmniDevelopmentDotsAllowance()
        {
            s_Registration?.Dispose();
            s_Registration = OmniDotsRadialGuard.RegisterDevelopmentAllowance();
            AssemblyReloadEvents.beforeAssemblyReload += () =>
            {
                s_Registration?.Dispose();
                s_Registration = null;
            };
        }
    }
}
