using System;
using System.Collections.Generic;
using UnityEngine;

namespace Omni.BatchRendering{
    /// <summary>動的textureを持つ材質を検証済みBRG shaderへ複製し、backendの寿命中所有します。</summary>
    public sealed class RadialBrgRuntimeMaterialCache:IDisposable{
        private readonly Dictionary<Material,Material> materials=new();
        private readonly List<Material> unused=new();
        private bool disposed;
        /// <summary>元shaderの一致だけではBRG適合としません。manifest内の実sidecar shaderへ変換します。</summary>
        public bool TryResolve(Material source,RadialBrgMaterialManifest manifest,out Material material){
            if(this.disposed){throw new ObjectDisposedException(nameof(RadialBrgRuntimeMaterialCache));}
            material=null;
            if(source==null||manifest==null){return false;}
            if(this.materials.TryGetValue(source,out material)){return material!=null;}
            if(!TryResolveShader(source,manifest,out Shader shader)){return false;}
            // 元材質のtexture/keywords/queueを保持し、Shaderだけを生成済みDOTS対応版へ切り替えます。
            material=new Material(source){
                name=source.name+" (BRG Runtime)",shader=shader,
                enableInstancing=true,hideFlags=HideFlags.DontSave
            };
            // shader切替はqueueを既定値へ戻すため、切替後に明示的に復元します。
            material.renderQueue=source.renderQueue;
            material.shaderKeywords=source.shaderKeywords;
            material.globalIlluminationFlags=source.globalIlluminationFlags;
            material.doubleSidedGI=source.doubleSidedGI;
            for(int pass=0;pass<source.passCount;pass++){
                string passName=source.GetPassName(pass);
                material.SetShaderPassEnabled(passName,source.GetShaderPassEnabled(passName));
            }
            this.materials.Add(source,material);return true;
        }
        /// <summary>
        /// 実行時Materialを変換できる検証済みsidecar shaderを返します。Play前のEditor検証も同じ規則で判定し、
        /// Editorだけが通してbackendで失敗する食い違いを作りません。
        /// </summary>
        public static bool TryResolveShader(Material source,RadialBrgMaterialManifest manifest,out Shader shader){
            shader=null;
            if(source==null||source.shader==null||!source.shader.isSupported||!source.enableInstancing||manifest==null){return false;}
            foreach(var entry in manifest.Entries){
                if(entry?.SourceMaterial==null||entry.SourceMaterial.shader!=source.shader){continue;}
                if(entry.SidecarMaterial==null||!entry.SidecarMaterial.enableInstancing||entry.SidecarMaterial.shader==null){shader=null;return false;}
                Shader candidate=entry.SidecarMaterial.shader;
                if(shader!=null&&shader!=candidate){shader=null;return false;}
                shader=candidate;
            }
            if(shader==null||!shader.isSupported){shader=null;return false;}
            return true;
        }
        /// <summary>
        /// 元Materialへ後から書かれた値を複製へ写します。WashiLightControllerのように毎フレーム強度を
        /// 書き換えるProviderでも、BRG描画が生成時点の値に固定されないようにします。
        /// </summary>
        public void SyncProperties(){
            if(this.disposed){return;}
            foreach(var pair in this.materials){
                if(pair.Key!=null&&pair.Value!=null){pair.Value.CopyMatchingPropertiesFromMaterial(pair.Key);}
            }
        }
        /// <summary>BRG登録解除後に呼び、動的Rendererの削除で使われなくなった複製を解放します。</summary>
        public void Prune(ISet<Material> referenced){
            if(this.disposed){throw new ObjectDisposedException(nameof(RadialBrgRuntimeMaterialCache));}
            if(referenced==null){throw new ArgumentNullException(nameof(referenced));}
            this.unused.Clear();
            foreach(var pair in this.materials){if(!referenced.Contains(pair.Value)){this.unused.Add(pair.Key);}}
            foreach(Material source in this.unused){DestroyOwned(this.materials[source]);this.materials.Remove(source);}
            this.unused.Clear();
        }
        /// <summary>複製だけを解放します。元材質とtextureの寿命は変更しません。</summary>
        public void Dispose(){
            if(this.disposed){return;}this.disposed=true;
            foreach(Material material in this.materials.Values){
                DestroyOwned(material);
            }
            this.materials.Clear();
        }
        private static void DestroyOwned(Material material){
            if(material==null){return;}
            if(Application.isPlaying){UnityEngine.Object.Destroy(material);}
            else{UnityEngine.Object.DestroyImmediate(material);}
        }
    }
}
