using System;
using System.Collections.Generic;
using System.Reflection;

namespace Omni.Editor.Build
{
    /// <summary>
    /// 読み込み済みのアセンブリが <see cref="OmniRuntimeShaderLookupAttribute"/> で宣言した、実行時に
    /// <c>Shader.Find</c> で名前から探す Shader の一覧です。開発用ビルドの Shader 間引き（<see cref="OmniBuildShaderScope"/>）が
    /// これを残します。宣言は探すコードを持つアセンブリ自身が持つので、製品は他のアセンブリの Shader 名を持ちません。
    /// コード中の <c>Shader.Find("...")</c> の文字列が、そのアセンブリの宣言に含まれることは、テストが検査します。
    /// </summary>
    public static class OmniRuntimeShaderLookups
    {
        /// <summary>実行時に名前で探す Shader 1件。</summary>
        public readonly struct Lookup
        {
            public Lookup(string shaderName, string assemblyName, string reason)
            {
                this.ShaderName = shaderName;
                this.AssemblyName = assemblyName;
                this.Reason = reason;
            }

            /// <summary><c>Shader.Find</c> に渡す名前。</summary>
            public string ShaderName { get; }

            /// <summary>宣言したアセンブリの名前。</summary>
            public string AssemblyName { get; }

            /// <summary>Scene の依存に現れないのに必要な理由。</summary>
            public string Reason { get; }
        }

        /// <summary>読み込み済みの全アセンブリの宣言。</summary>
        public static IReadOnlyList<Lookup> All
        {
            get
            {
                var result = new List<Lookup>();
                foreach (Assembly assembly in UnityEngine.Assemblies.CurrentAssemblies.GetLoadedAssemblies())
                {
                    if (assembly.IsDynamic)
                    {
                        continue;
                    }

                    foreach (OmniRuntimeShaderLookupAttribute attribute in
                             assembly.GetCustomAttributes<OmniRuntimeShaderLookupAttribute>())
                    {
                        result.Add(new Lookup(attribute.ShaderName, assembly.GetName().Name, attribute.Reason));
                    }
                }

                return result;
            }
        }
    }
}
