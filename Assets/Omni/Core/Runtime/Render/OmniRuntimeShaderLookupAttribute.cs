using System;

namespace Omni
{
    /// <summary>
    /// このアセンブリが Player の実行時に <c>Shader.Find</c> で名前から探す Shader を宣言します。
    /// 名前で探す Shader は Scene の依存に現れないので、開発用ビルドの Shader 間引きが外さないよう、
    /// 探すコードを持つアセンブリ自身が理由つきで宣言します（製品が他のアセンブリの Shader 名を持たないため）。
    /// </summary>
    [AttributeUsage(AttributeTargets.Assembly, AllowMultiple = true)]
    public sealed class OmniRuntimeShaderLookupAttribute : Attribute
    {
        /// <param name="shaderName"><c>Shader.Find</c> に渡す名前。</param>
        /// <param name="reason">Scene の依存に現れないのに必要な理由。</param>
        public OmniRuntimeShaderLookupAttribute(string shaderName, string reason)
        {
            this.ShaderName = shaderName;
            this.Reason = reason;
        }

        /// <summary><c>Shader.Find</c> に渡す名前。</summary>
        public string ShaderName { get; }

        /// <summary>Scene の依存に現れないのに必要な理由。</summary>
        public string Reason { get; }
    }
}
