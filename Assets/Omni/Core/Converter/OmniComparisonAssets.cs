using System;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Omni.Converter{
    /// <summary>
    /// 標準と対数を見比べる比較Sceneと、その元（URP）のMaterialを、全体の標準／対数の切替から守ります。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 比較Sceneは全ての列で元のMaterialを保存し、Radialの列は比較スコープ（撮影・Play・Player Build）だけが
    /// Radial版へ差し替えます。全体の切替で元のMaterialをその場で対数へ書き換えると、URPの列までRadialになり比較が
    /// 成り立たないため、ロード済みScene範囲の対数切替は比較Sceneがあれば止め（HardBlocker）、Project範囲では
    /// 比較用のMaterialを「対象外」にします。
    /// </para>
    /// <para>
    /// どれが比較Scene・比較用Materialかは、それを所有する検証側（<c>Omni.Verification.Editor</c>）が登録します。
    /// Converterは検証の型を参照しません。
    /// </para>
    /// </remarks>
    public static class OmniComparisonAssets{
        private static Func<Material,bool> s_IsComparisonMaterial;
        private static Func<Scene,bool> s_IsComparisonScene;
        private static int s_Suspended;

        /// <summary>比較用Materialと比較Sceneの判定を登録します。</summary>
        public static void Register(Func<Material,bool> isComparisonMaterial,Func<Scene,bool> isComparisonScene){
            s_IsComparisonMaterial=isComparisonMaterial;
            s_IsComparisonScene=isComparisonScene;
        }

        /// <summary>全体の切替から守る比較用のMaterialならtrueです。</summary>
        public static bool IsComparisonMaterial(Material material){
            return s_Suspended==0&&material!=null&&s_IsComparisonMaterial!=null&&s_IsComparisonMaterial(material);
        }

        /// <summary>比較Sceneならtrueです。</summary>
        public static bool IsComparisonScene(Scene scene){
            return s_Suspended==0&&scene.IsValid()&&scene.isLoaded&&
                s_IsComparisonScene!=null&&s_IsComparisonScene(scene);
        }

        /// <summary>ロード済みの比較Sceneを1つ探します。無ければfalseです。</summary>
        public static bool TryFindLoadedComparisonScene(out string scenePath){
            scenePath=string.Empty;
            for(int index=0;index<SceneManager.sceneCount;index++){
                Scene scene=SceneManager.GetSceneAt(index);
                if(IsComparisonScene(scene)){
                    scenePath=string.IsNullOrEmpty(scene.path)?scene.name:scene.path;
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// テストが比較Sceneを全体切替の題材に使う間だけ、保護を止めます（Disposeで戻します）。
        /// </summary>
        public static IDisposable SuspendForTests(){
            s_Suspended++;
            return new Suspension();
        }

        private sealed class Suspension:IDisposable{
            private bool m_Disposed;

            public void Dispose(){
                if(m_Disposed){
                    return;
                }
                m_Disposed=true;
                s_Suspended--;
            }
        }
    }
}
