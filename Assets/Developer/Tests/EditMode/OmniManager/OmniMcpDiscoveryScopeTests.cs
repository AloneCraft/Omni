using System.IO;
using NUnit.Framework;
using Omni.Development.ProjectMaintenance;

namespace Omni.Editor.Manager.Tests{
    /// <summary>
    /// 開発EditorのMCP登録先の決め方を検証します。環境変数と実際の接続には触れません。
    /// 実際の起動で登録ファイルがLibrary内に出ることと、relayからの接続は別に確認します。
    /// </summary>
    public sealed class OmniMcpDiscoveryScopeTests{
        [Test]
        public void ResolveStatusDirectory(){
            string root=Path.Combine("X:\\","Work","Omni");
            {
                //通常のEditorでは、relayがホームフォルダー直下に探す並びのまま、プロジェクトのLibrary内を返す
                string directory=OmniMcpDiscoveryScope.ResolveStatusDirectory(root,false,false,null);
                Assert.That(directory,Is.EqualTo(
                    Path.Combine(OmniMcpDiscoveryScope.HomeDirectory(root),".unity","mcp","connections")));
                Assert.That(directory,Does.StartWith(Path.Combine(root,"Library")+Path.DirectorySeparatorChar));
            }
            {
                //空白だけの指定は未指定として扱う
                Assert.That(OmniMcpDiscoveryScope.ResolveStatusDirectory(root,false,false,"  "),Is.Not.Null);
            }
            {
                //登録先を明示した起動では変更しない
                Assert.That(OmniMcpDiscoveryScope.ResolveStatusDirectory(root,false,false,"D:\\Shared"),Is.Null);
            }
            {
                //画面なしの実行とインポート用の子プロセスでは変更しない
                Assert.That(OmniMcpDiscoveryScope.ResolveStatusDirectory(root,true,false,null),Is.Null);
                Assert.That(OmniMcpDiscoveryScope.ResolveStatusDirectory(root,false,true,null),Is.Null);
            }
        }
    }
}
