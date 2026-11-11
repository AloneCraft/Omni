using System;
using System.Linq;
using UnityEditor;

namespace Omni.SolarSystem.Editor{
    /// <summary>
    /// HUD のフォント資産(<see cref="SolarSystemHudFontBuilder.AssetPath"/>)を、通常の保存の対象から外す。
    /// この資産は使う文字を動的に足すので、Editor で HUD を表示すると文字の画像と一覧が資産へ書き込まれ、保存のたびに git の差分(約2MB)になっていた。
    /// 外しても足した文字はメモリの上に残るので表示は変わらない。Player のビルドでは資産の ClearDynamicDataOnBuild が空に戻す。
    /// 資産そのものを意図して作り直す・設定を変えるときは <see cref="AllowSave"/> の中で保存する。
    /// </summary>
    public sealed class SolarSystemHudFontSaveGuard:AssetModificationProcessor{
        private static int s_Allowed;

        /// <summary>この範囲の中だけ、HUD のフォント資産の保存を許す。</summary>
        public static IDisposable AllowSave(){s_Allowed++;return new Scope();}

        /// <summary>保存するパスから HUD のフォント資産を除く(許されているときはそのまま)。</summary>
        public static string[] Filter(string[] paths,bool allowed){
            if(allowed||paths==null)return paths;
            return paths.Where(path=>!string.Equals(path,SolarSystemHudFontBuilder.AssetPath,StringComparison.OrdinalIgnoreCase)).ToArray();
        }

        private static string[] OnWillSaveAssets(string[] paths)=>Filter(paths,s_Allowed>0);

        private sealed class Scope:IDisposable{
            private bool m_Disposed;
            public void Dispose(){if(this.m_Disposed)return;this.m_Disposed=true;s_Allowed--;}
        }
    }
}
