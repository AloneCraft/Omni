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
            if(source==null||source.shader==null||!source.shader.isSupported||!source.enableInstancing||manifest==null){return false;}
            if(this.materials.TryGetValue(source,out material)){return material!=null;}
            Shader shader=null;
            foreach(var entry in manifest.Entries){
                if(entry?.SourceMaterial==null||entry.SourceMaterial.shader!=source.shader){continue;}
                if(entry.SidecarMaterial==null||!entry.SidecarMaterial.enableInstancing||entry.SidecarMaterial.shader==null){return false;}
                Shader candidate=entry.SidecarMaterial.shader;
                if(shader!=null&&shader!=candidate){return false;}
                shader=candidate;
            }
            if(shader==null||!shader.isSupported){return false;}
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
