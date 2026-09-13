using System.IO;
using NUnit.Framework;
using Omni.Editor.State;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// コミットされる<c>ProjectSettings/OmniEditorSettings.asset</c>と<see cref="OmniEditorSettings"/>の契約テストです。
    /// </summary>
    [TestFixture]
    public sealed class OmniEditorSettingsTests
    {
        private const string SettingsAssetPath = "ProjectSettings/OmniEditorSettings.asset";

        /// <summary>
        /// 共有される設定ファイルで、視点再構築の診断ログを有効にしたままにしないことを固定します。
        /// </summary>
        /// <remarks>
        /// UB-001: <c>m_LogViewportReconstruction: 1</c>がコミットされていたため、リポジトリを取得した
        /// 全利用者のConsoleへ、ホイール1ノッチ・F・視点変更ごとに長文の<c>[Omni] TryMoveCamera</c>／
        /// <c>[Omni] Wheel</c>／<c>[Omni] Viewport rebuild</c>ログが出ていた。コード既定値は無効で、
        /// 開発者が一時的に有効化した値を共有設定へ持ち込まないための検査です。
        /// </remarks>
        [Test]
        public void LogViewportReconstruction()
        {
            {
                // 共有設定ファイルでは診断ログが無効で保存されている
                string text = File.ReadAllText(SettingsAssetPath);
                StringAssert.Contains("m_LogViewportReconstruction: 0", text);
            }
        }
    }
}
