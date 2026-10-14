using System.Collections.Generic;
using UnityEngine;

namespace VirtualizedGeometry{
    /// <summary>
    /// 供給元(<see cref="VirtualGeometryClusterSource"/>)のMaterialが、VG描画に使えるかを決める。
    /// Materialのshaderが.vgshader由来で、VG pass(<see cref="PassName"/>)を持つものだけを描ける。
    /// 通常のshaderから内部Materialを作って描く経路(1 meshのLOD用だった)は持たない。
    /// </summary>
    public static class VirtualGeometryMaterials{
        /// <summary>.vgshaderが追加するVG passのName/LightMode。URPはこのLightModeを通常Meshに描かない。</summary>
        public const string PassName="VirtualGeometryForward";
        /// <summary>.vgshaderが生成するshader名の接頭辞。</summary>
        public const string ShaderPrefix="VirtualGeometry/";

        // FindPassは名前の文字列比較になり、描画判定はcameraごとに毎frame呼ばれるため、shaderごとに結果を覚える。
        // shaderの編集で番号が変わりうるので、覚えた値は一定のframeで捨てて引き直す。
        private const int PassCacheFrames=120;
        private static readonly Dictionary<Shader,KeyValuePair<int,int>> virtualPasses=new Dictionary<Shader,KeyValuePair<int,int>>();

        /// <summary>VG描画に使うMaterialとpass index。描けない場合は理由を返す。</summary>
        public static bool TryResolve(Material source,out Material material,out int pass,out string reason){
            material=null;pass=-1;reason=null;
            if(source==null){reason="Materialがありません。";return false;}
            if(source.renderQueue>2500){reason="半透明のMaterial("+source.name+")はVirtual Geometryでは描けません。";return false;}
            pass=FindVirtualPass(source);
            if(pass<0){
                reason="shader \""+source.shader.name+"\" にVG pass("+PassName+")がありません。.vgshaderで作ったshaderをMaterialに使ってください。";
                return false;
            }
            material=source;
            return true;
        }

        private static int FindVirtualPass(Material source){
            Shader shader=source.shader;
            if(shader==null){return -1;}
            int frame=Time.frameCount;
            if(virtualPasses.TryGetValue(shader,out KeyValuePair<int,int> cached)&&frame-cached.Value<PassCacheFrames&&frame>=cached.Value){return cached.Key;}
            int pass=source.FindPass(PassName);
            virtualPasses[shader]=new KeyValuePair<int,int>(pass,frame);
            return pass;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        public static void Reset(){
            virtualPasses.Clear();
        }
    }
}
