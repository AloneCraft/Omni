using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Omni.Converter{
    /// <summary>
    /// 標準URP Shaderと、その対数（Radial）版の対応を、利用者の環境の生成物から解決します。
    /// 対応は<see cref="OmniStandardUrpSources"/>の確定一覧と出力先の規則（<see cref="RadialMaterialConverter.GetOmniOutputPath"/>）で
    /// 決まり、同梱の目録は使いません。生成物が無ければ「まだ生成していない」として解決を断ります
    /// （生成は対数への切替の準備の段が行います）。名前一致だけの推測を行わないため、
    /// 同名のユーザーShaderを誤変換しません。
    /// </summary>
    public static class OmniShaderCatalogResolver{
        private static Dictionary<string,string> s_OutputToSource;
        private static Dictionary<string,string> s_SourceToOutput;
        private static List<KeyValuePair<Shader,Shader>> s_TestPairs;

        /// <summary>対数版を生成する標準URP Shader（手書き13、Terrainの閉包4、Decal Graph）の資産パスです。</summary>
        public static IReadOnlyCollection<string> SourcePaths{
            get{
                EnsureMaps();
                return s_SourceToOutput.Keys;
            }
        }

        /// <summary>元Shaderの実参照に対応する、利用者の環境で生成した対数Shaderを返します。</summary>
        public static bool TryResolve(Shader source,out Shader omniShader,out string reason){
            omniShader=null;
            reason=string.Empty;
            if(source==null){
                reason="The Shader is not registered as a standard URP Shader that Omni converts: <null>";
                return false;
            }

            if(s_TestPairs!=null){
                foreach(KeyValuePair<Shader,Shader> pair in s_TestPairs){
                    if(pair.Key==source){
                        omniShader=pair.Value;
                        return true;
                    }
                }

                reason="The Shader is not registered as a standard URP Shader that Omni converts: "+source.name;
                return false;
            }

            EnsureMaps();
            string sourcePath=AssetDatabase.GetAssetPath(source);
            if(string.IsNullOrEmpty(sourcePath)||!s_SourceToOutput.TryGetValue(sourcePath,out string outputPath)){
                reason="The Shader is not registered as a standard URP Shader that Omni converts: "+source.name;
                return false;
            }

            Shader generated=LoadShader(outputPath);
            if(generated==null){
                reason="The Radial Shader has not been generated yet: "+sourcePath;
                return false;
            }

            if(!generated.isSupported){
                reason="The generated Radial Shader is unsupported: "+outputPath;
                return false;
            }

            omniShader=generated;
            return true;
        }

        /// <summary>生成した対数Shaderの実参照から対応する標準Shaderを返します。</summary>
        public static bool TryResolveSource(Shader omniShader,out Shader sourceShader,out string reason){
            sourceShader=null;
            reason=string.Empty;
            if(omniShader==null){
                reason="The Shader is not registered as a generated Omni Shader: <null>";
                return false;
            }

            if(s_TestPairs!=null){
                foreach(KeyValuePair<Shader,Shader> pair in s_TestPairs){
                    if(pair.Value==omniShader){
                        sourceShader=pair.Key;
                        return true;
                    }
                }

                reason="The Shader is not registered as a generated Omni Shader: "+omniShader.name;
                return false;
            }

            EnsureMaps();
            string path=AssetDatabase.GetAssetPath(omniShader);
            if(string.IsNullOrEmpty(path)||!s_OutputToSource.TryGetValue(path,out string sourcePath)){
                reason="The Shader is not registered as a generated Omni Shader: "+omniShader.name;
                return false;
            }

            Shader source=LoadShader(sourcePath);
            if(source==null||!source.isSupported){
                reason="The source Shader is missing or unsupported: "+sourcePath;
                return false;
            }

            sourceShader=source;
            return true;
        }

        /// <summary>指定Shaderが、標準URP Shaderから生成した対数Shaderならtrueを返します。</summary>
        public static bool IsBundledOmniShader(Shader shader){
            if(shader==null){
                return false;
            }

            if(s_TestPairs!=null){
                foreach(KeyValuePair<Shader,Shader> pair in s_TestPairs){
                    if(pair.Value==shader){
                        return true;
                    }
                }

                return false;
            }

            EnsureMaps();
            string path=AssetDatabase.GetAssetPath(shader);
            return !string.IsNullOrEmpty(path)&&s_OutputToSource.ContainsKey(path);
        }

        /// <summary>
        /// 生成した対数Shaderと同じ内部名を持つものの、規定の出力先のShaderとは異なるShaderを検出します。
        /// 名前一致を変換成功とみなさず、旧生成物や別GUIDの複製を明示的に拒否するための境界です。
        /// </summary>
        /// <param name="shader">Materialが現在参照しているShaderです。nullは競合なしです。</param>
        /// <param name="sourceShader">競合名に対応する元Shaderです。検出できない場合はnullです。</param>
        /// <param name="expectedOmniShader">規定の出力先にある正規の対数Shaderです。</param>
        /// <returns>内部名は一致するが実参照が異なる場合はtrueです。</returns>
        public static bool TryResolveConflictingOmniName(
            Shader shader,out Shader sourceShader,out Shader expectedOmniShader){
            sourceShader=null;
            expectedOmniShader=null;
            if(shader==null){
                return false;
            }

            if(s_TestPairs!=null){
                foreach(KeyValuePair<Shader,Shader> pair in s_TestPairs){
                    if(pair.Value!=null&&pair.Value!=shader&&
                       string.Equals(pair.Value.name,shader.name,StringComparison.Ordinal)){
                        sourceShader=pair.Key;
                        expectedOmniShader=pair.Value;
                        return true;
                    }
                }

                return false;
            }

            EnsureMaps();
            foreach(KeyValuePair<string,string> pair in s_SourceToOutput){
                if(!string.Equals(
                       OmniStandardUrpSources.GetRadialShaderName(pair.Key),shader.name,StringComparison.Ordinal)){
                    continue;
                }

                Shader expected=LoadShader(pair.Value);
                Shader source=LoadShader(pair.Key);
                if(expected==null||source==null||expected==shader){
                    continue;
                }

                sourceShader=source;
                expectedOmniShader=expected;
                return true;
            }

            return false;
        }

        /// <summary>
        /// 元Shaderが、対数版を生成する標準URP Shaderなら、その資産パスを返します
        /// （テストが対を差し込んでいる間は常にfalse）。
        /// </summary>
        internal static bool TryGetRegisteredSourcePath(Shader source,out string sourcePath){
            sourcePath=null;
            if(source==null||s_TestPairs!=null){
                return false;
            }

            EnsureMaps();
            string path=AssetDatabase.GetAssetPath(source);
            if(string.IsNullOrEmpty(path)||!s_SourceToOutput.ContainsKey(path)){
                return false;
            }

            sourcePath=path;
            return true;
        }

        /// <summary>テストが対を差し込んでいる間はtrueです。Project全体を対象にする処理は、対に無い資産まで変えないよう断ります。</summary>
        internal static bool HasPairsForTests=>s_TestPairs!=null;

        /// <summary>テストが、元Shaderと対数Shaderの対を差し込みます（差し込んでいる間は、この対だけで解決します）。</summary>
        internal static void SetPairForTests(Shader source,Shader omni){
            s_TestPairs??=new List<KeyValuePair<Shader,Shader>>();
            s_TestPairs.RemoveAll(pair=>pair.Key==source);
            s_TestPairs.Add(new KeyValuePair<Shader,Shader>(source,omni));
        }

        internal static void ResetForTests(){
            s_TestPairs=null;
        }

        private static void EnsureMaps(){
            if(s_SourceToOutput!=null){
                return;
            }

            var sourceToOutput=new Dictionary<string,string>(StringComparer.Ordinal);
            var outputToSource=new Dictionary<string,string>(StringComparer.Ordinal);
            var sources=new List<string>(OmniStandardUrpSources.ModuleSources){OmniStandardUrpSources.DecalGraph};
            foreach(string source in sources){
                string output=RadialMaterialConverter.GetOmniOutputPath(source);
                sourceToOutput[source]=output;
                outputToSource[output]=source;
            }

            s_OutputToSource=outputToSource;
            s_SourceToOutput=sourceToOutput;
        }

        private static Shader LoadShader(string path){
            if(string.IsNullOrEmpty(path)){
                return null;
            }

            Shader shader=AssetDatabase.LoadAssetAtPath<Shader>(path);
            if(shader!=null){
                return shader;
            }

            // Shader Graphは、Shaderがサブ資産として保存されます。
            UnityEngine.Object[] assets=AssetDatabase.LoadAllAssetsAtPath(path);
            for(int index=0;index<assets.Length;index++){
                if(assets[index] is Shader subAsset){
                    return subAsset;
                }
            }

            return null;
        }
    }
}
