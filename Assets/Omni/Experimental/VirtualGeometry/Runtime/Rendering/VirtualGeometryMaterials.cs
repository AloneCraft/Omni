using System.Collections.Generic;
using UnityEngine;

namespace VirtualizedGeometry{
    /// <summary>
    /// 供給元(<see cref="VirtualGeometryClusterSource"/>)とメッシュ版(<c>VirtualGeometryRenderer</c>)のMaterialが、VG描画に使えるかを決める。
    /// Materialのshaderが.vgshader由来でVG pass(<see cref="PassName"/>)を持てばそのまま使う。
    /// 持たない通常のshaderは、メッシュ版に限り「VirtualGeometry/元shader名」のshader(同梱のURP標準分、または利用者が作った.vgshader)を探し、
    /// 内部Materialへpropertyとkeywordを写して使う(<see cref="TryResolve"/>)。実行時生成の供給元(地形)は.vgshaderのMaterialだけを使う(<see cref="TryResolveSource"/>)。
    /// </summary>
    public static class VirtualGeometryMaterials{
        /// <summary>.vgshaderが追加するVG passのName/LightMode。URPはこのLightModeを通常Meshに描かない。</summary>
        public const string PassName="VirtualGeometryForward";
        /// <summary>.vgshaderが元のDepthOnly・DepthNormals・ShadowCasterのpassから作るVG passのName/LightMode(prepassと影にVGの面を描く)。</summary>
        public const string DepthOnlyPassName="VirtualGeometryDepthOnly";
        public const string DepthNormalsPassName="VirtualGeometryDepthNormals";
        public const string ShadowCasterPassName="VirtualGeometryShadowCaster";
        /// <summary>.vgshaderが生成するshader名の接頭辞。</summary>
        public const string ShaderPrefix="VirtualGeometry/";

        // FindPassは名前の文字列比較になり、描画判定はcameraごとに毎frame呼ばれるため、shaderごとに結果を覚える。
        // shaderの編集で番号が変わりうるので、覚えた値は一定のframeで捨てて引き直す。
        private const int PassCacheFrames=120;
        private static readonly Dictionary<Shader,KeyValuePair<int,int>> virtualPasses=new Dictionary<Shader,KeyValuePair<int,int>>();
        private static readonly Dictionary<Shader,KeyValuePair<int,int>> depthOnlyPasses=new Dictionary<Shader,KeyValuePair<int,int>>();
        private static readonly Dictionary<Shader,KeyValuePair<int,int>> depthNormalsPasses=new Dictionary<Shader,KeyValuePair<int,int>>();
        private static readonly Dictionary<Shader,KeyValuePair<int,int>> shadowCasterPasses=new Dictionary<Shader,KeyValuePair<int,int>>();

        /// <summary>
        /// 実行時生成の供給元(地形など)用: .vgshader 由来で VG pass を持つ Material だけを描ける（通常の shader から内部 Material は作らない）。描けない場合は理由を返す。
        /// </summary>
        public static bool TryResolveSource(Material source,out Material material,out int pass,out string reason){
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

        private const string BundledResources="VirtualGeometryShaders";
        private static readonly Dictionary<Material,Material> derived=new Dictionary<Material,Material>();
        private static readonly Dictionary<Shader,Shader> virtualShaders=new Dictionary<Shader,Shader>();
        private static bool bundledLoaded;

        /// <summary>
        /// メッシュ版用: VG描画に使うMaterialとpass index。.vgshader由来ならそのまま、持たなければ「VirtualGeometry/元shader名」のshaderで内部Materialを作って使う。
        /// 描けない場合は理由を返す。
        /// </summary>
        public static bool TryResolve(Material source,out Material material,out int pass,out string reason){
            material=null;pass=-1;reason=null;
            if(source==null){reason="Materialがありません。";return false;}
            if(source.renderQueue>2500){reason="半透明のMaterial("+source.name+")はVirtual Geometryでは描けません。";return false;}
            pass=FindVirtualPass(source);
            if(pass>=0){material=source;return true;}
            Shader shader=FindVirtualShader(source.shader);
            if(shader==null){
                reason="shader \""+source.shader.name+"\" に対応するVirtual Geometry Shaderがありません。shaderを右クリック→「Virtual Geometry Shaderを作成」で作り、Materialに使ってください。";
                return false;
            }
            if(!derived.TryGetValue(source,out material)||material==null||material.shader!=shader){
                if(material!=null){DestroyObject(material);}
                material=new Material(shader){name=source.name+" (Virtual Geometry)",hideFlags=HideFlags.HideAndDontSave};derived[source]=material;
            }
            // 元Materialの編集をそのまま反映するため、描画ごとに値とkeywordを写す。
            material.CopyPropertiesFromMaterial(source);material.shaderKeywords=source.shaderKeywords;material.renderQueue=source.renderQueue;
            pass=material.FindPass(PassName);
            if(pass<0){reason="shader \""+shader.name+"\" にVG passがありません。";return false;}
            return true;
        }

        /// <summary>描画可否の判定だけを行う。内部Materialは作らない。</summary>
        public static bool IsSupported(Material source,out string reason){
            reason=null;
            if(source==null){reason="Materialがありません。";return false;}
            if(source.renderQueue>2500){reason="半透明のMaterial("+source.name+")はVirtual Geometryでは描けません。";return false;}
            if(FindVirtualPass(source)>=0){return true;}
            if(FindVirtualShader(source.shader)!=null){return true;}
            reason="shader \""+source.shader.name+"\" に対応するVirtual Geometry Shaderがありません。shaderを右クリック→「Virtual Geometry Shaderを作成」で作り、Materialに使ってください。";
            return false;
        }

        /// <summary>不透明で、対応するVirtual Geometry Shaderがまだ無いMaterialか(.vgshaderを作れば描けるもの)。</summary>
        public static bool NeedsVirtualShader(Material source){
            if(source==null||source.renderQueue>2500||source.FindPass(PassName)>=0){return false;}
            return FindVirtualShader(source.shader)==null;
        }

        // 描画判定はcamera・instance・slotごとに毎frame呼ばれるため、見つかった対応shaderを覚える。
        // 見つからない結果は覚えない(Editorで後から.vgshaderを作ったときにすぐ反映するため)。削除されたshaderはnull比較で捨てる。
        private static Shader FindVirtualShader(Shader source){
            if(source==null){return null;}
            if(virtualShaders.TryGetValue(source,out Shader cached)&&cached!=null){return cached;}
            if(!bundledLoaded){
                // 同梱の.vgshaderはResources配下にあり、Player buildへ含まれる。読み込んでおくとShader.Findで見つかる。
                Resources.LoadAll<Shader>(BundledResources);bundledLoaded=true;
            }
            Shader found=Shader.Find(ShaderPrefix+source.name);
            if(found!=null){virtualShaders[source]=found;}else{virtualShaders.Remove(source);}
            return found;
        }

        private static void DestroyObject(Object target){
            if(Application.isPlaying){Object.Destroy(target);}else{Object.DestroyImmediate(target);}
        }

        /// <summary>VG の深度の pass(DepthNormals を求めるなら normals の pass、無ければ DepthOnly)。無ければ −1。</summary>
        public static int FindDepthPass(Material material,bool normals){
            if(material==null){return -1;}
            if(normals){
                int pass=FindCachedPass(material,DepthNormalsPassName,depthNormalsPasses);
                if(pass>=0){return pass;}
            }
            return FindCachedPass(material,DepthOnlyPassName,depthOnlyPasses);
        }

        // 新規paired route専用。未接続なので既存描画とindexed terrainは従来どおり。
        [System.Flags] internal enum PairedRequirements { None=0, Depth=1, Normals=2 }
        internal readonly struct PairedPasses{
            public readonly int Forward,Depth,Normals;
            public PairedPasses(int forward,int depth,int normals){Forward=forward;Depth=depth;Normals=normals;}
        }
        /// <summary>opt-inと認証済みshaderを明示し、必要passが全てある場合だけ返す。描画自体は行わない。</summary>
        internal static bool TryResolvePairedSource(Material source,bool optedIn,Shader approvedShader,PairedRequirements required,out PairedPasses passes,out string reason){
            passes=new PairedPasses(-1,-1,-1);reason=null;
            if(!optedIn){reason="paired route is not enabled";return false;}
            if((required&~(PairedRequirements.Depth|PairedRequirements.Normals))!=0){reason="unknown requirements";return false;}
            if(source==null||source.shader==null||approvedShader==null||source.shader!=approvedShader){reason="material or approved shader mismatch";return false;}
            if(!source.shader.isSupported){reason="shader unsupported";return false;}
            if(source.renderQueue>2500){reason="transparent material";return false;}
            int forward=source.FindPass(PassName);
            int depth=(required&PairedRequirements.Depth)!=0?source.FindPass(DepthOnlyPassName):-1;
            int normals=(required&PairedRequirements.Normals)!=0?source.FindPass(DepthNormalsPassName):-1;
            if(forward<0||!source.GetShaderPassEnabled(PassName)||
                ((required&PairedRequirements.Depth)!=0&&(depth<0||!source.GetShaderPassEnabled(DepthOnlyPassName)))||
                ((required&PairedRequirements.Normals)!=0&&(normals<0||!source.GetShaderPassEnabled(DepthNormalsPassName)))){
                reason="required VG pass missing or disabled";return false;
            }
            passes=new PairedPasses(forward,depth,normals);return true;
        }

        /// <summary>VG の影の pass(元の ShadowCaster から作った pass)。無ければ −1。</summary>
        public static int FindShadowCasterPass(Material material){
            if(material==null){return -1;}
            return FindCachedPass(material,ShadowCasterPassName,shadowCasterPasses);
        }

        private static int FindVirtualPass(Material source){
            return FindCachedPass(source,PassName,virtualPasses);
        }

        private static int FindCachedPass(Material source,string passName,Dictionary<Shader,KeyValuePair<int,int>> cache){
            Shader shader=source.shader;
            if(shader==null){return -1;}
            int frame=Time.frameCount;
            if(cache.TryGetValue(shader,out KeyValuePair<int,int> cached)&&frame-cached.Value<PassCacheFrames&&frame>=cached.Value){return cached.Key;}
            int pass=source.FindPass(passName);
            cache[shader]=new KeyValuePair<int,int>(pass,frame);
            return pass;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        public static void Reset(){
            virtualPasses.Clear();depthOnlyPasses.Clear();depthNormalsPasses.Clear();shadowCasterPasses.Clear();
            foreach(Material material in derived.Values){if(material!=null){DestroyObject(material);}}
            derived.Clear();virtualShaders.Clear();bundledLoaded=false;
        }
    }
}
