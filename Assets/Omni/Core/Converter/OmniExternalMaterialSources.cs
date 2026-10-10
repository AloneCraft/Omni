using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Omni.Converter{
    /// <summary>
    /// ロード済みSceneのRenderer・Terrain・Decal Projectorからは見えない永続Materialを供給します。
    /// 閉じたSubSceneの依存Materialや、実行時にコードでEntityを作る所有者のMaterialが当たります。
    /// 供給元は<see cref="Register"/>で登録します（Converterは供給元のassemblyを参照しません）。
    /// </summary>
    public interface IOmniExternalMaterialSource{
        /// <summary>切替の対象にする永続Materialを返します（nullや重複は呼び出し側が除きます）。</summary>
        IEnumerable<Material> EnumerateMaterials();
    }

    /// <summary>外部Material供給元の登録簿です。</summary>
    public static class OmniExternalMaterialSources{
        private static readonly List<IOmniExternalMaterialSource> s_Sources=new List<IOmniExternalMaterialSource>();

        /// <summary>供給元を登録し、解除用のハンドルを返します。</summary>
        public static IDisposable Register(IOmniExternalMaterialSource source){
            if(source==null){
                throw new ArgumentNullException(nameof(source));
            }
            s_Sources.Add(source);
            return new Registration(source);
        }

        /// <summary>登録された供給元の永続Materialを、重複なく返します。</summary>
        public static List<Material> Enumerate(){
            var result=new List<Material>();
            var seen=new HashSet<Material>();
            for(int index=0;index<s_Sources.Count;index++){
                IEnumerable<Material> materials=s_Sources[index].EnumerateMaterials();
                if(materials==null){
                    continue;
                }
                foreach(Material material in materials){
                    if(material!=null&&EditorUtility.IsPersistent(material)&&seen.Add(material)){
                        result.Add(material);
                    }
                }
            }
            return result;
        }

        private sealed class Registration:IDisposable{
            private IOmniExternalMaterialSource m_Source;

            internal Registration(IOmniExternalMaterialSource source){
                m_Source=source;
            }

            public void Dispose(){
                if(m_Source!=null){
                    s_Sources.Remove(m_Source);
                    m_Source=null;
                }
            }
        }
    }
}
