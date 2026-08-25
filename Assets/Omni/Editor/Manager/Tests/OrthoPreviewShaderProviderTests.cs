using NUnit.Framework;
using Omni.Editor.SceneViewOrtho;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// Orthographic Scene View プレビュー用シェーダーが、実際にコンパイルできることのテストです。
    /// </summary>
    /// <remarks>
    /// <para>
    /// このシェーダーは <c>Assets/</c> へ保存されず、<c>ShaderUtil.CreateShaderAsset</c> で
    /// <b>実行時に</b>メモリ上へ生成されます。したがって
    /// <list type="bullet">
    /// <item>C# のコンパイルでは検出されません（ShaderLab は C# の文字列リテラルなので）。</item>
    /// <item><c>OmniShaderErrorChecker</c> でも検出されません（生成済みアセットしか見ないため）。</item>
    /// </list>
    /// つまり構文を壊しても、誰かが Scene View を平行投影へ切り替えるまで誰も気づきません。
    /// 論理 Near Clip の <c>clip()</c> を追加した経路でもあるので、ここで機械的に固定します。
    /// </para>
    /// <para>
    /// 生成は失敗時に 1 秒のクールダウンを挟んで再試行する設計なので、<c>null</c> が返るのは
    /// 「まだ間に合っていない」場合もあり得ます。テストとしては<b>エラーが無いこと</b>を主張し、
    /// 生成できなかった場合はその旨を明示して落とします（黙って成功させない）。
    /// </para>
    /// </remarks>
    [TestFixture]
    public sealed class OrthoPreviewShaderProviderTests
    {
        [Test]
        public void GetOrCreateMaterial()
        {
            Material material = OrthoPreviewShaderProvider.GetOrCreateMaterial();
            Assert.That(
                material,
                Is.Not.Null,
                "Orthographic プレビュー用マテリアルを生成できません。" +
                "OrthoPreviewShaderSource.Source の ShaderLab を確認してください。");
            Assert.That(material.shader, Is.Not.Null);

            Assert.That(
                ShaderUtil.ShaderHasError(material.shader),
                Is.False,
                "Orthographic プレビュー用シェーダーにコンパイルエラーがあります: " +
                DescribeShaderErrors(material.shader));
        }

        /// <summary>
        /// 論理 Near Clip 用のプロパティが存在することのテストです。
        /// </summary>
        /// <remarks>
        /// <c>OrthoScenePreviewRenderer</c> は <c>_OrthoWarp_LogicalNear</c> へ書き込みます。
        /// プロパティ名が片方だけ変わると、書き込みが黙って無視されて
        /// 「平行投影だけ Near が効かない」という気づきにくい状態になります。
        /// </remarks>
        [Test]
        public void LogicalNearPropertyExists()
        {
            Material material = OrthoPreviewShaderProvider.GetOrCreateMaterial();
            Assert.That(material, Is.Not.Null);
            Assert.That(
                material.HasProperty("_OrthoWarp_LogicalNear"),
                Is.True,
                "_OrthoWarp_LogicalNear がシェーダー側にありません" +
                "（OrthoScenePreviewRenderer の書き込みが無視されます）。");
        }

        private static string DescribeShaderErrors(Shader shader)
        {
            ShaderMessage[] messages = ShaderUtil.GetShaderMessages(shader);
            if (messages == null || messages.Length == 0)
            {
                return "(no message)";
            }

            var builder = new System.Text.StringBuilder();
            for (int i = 0; i < messages.Length; i++)
            {
                builder.Append(messages[i].line).Append(": ").AppendLine(messages[i].message);
            }

            return builder.ToString();
        }
    }
}
