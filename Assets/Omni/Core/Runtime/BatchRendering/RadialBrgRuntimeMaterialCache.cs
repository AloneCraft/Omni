using System;
using System.Collections.Generic;
using UnityEngine;

namespace Omni.BatchRendering{
    /// <summary>動的textureを持つ材質を検証済みBRG shaderへ複製し、backendの寿命中所有します。</summary>
    public sealed class RadialBrgRuntimeMaterialCache:IDisposable{
        /// <summary>1回の見回りで値の変更を確かめる、Sceneの共有Materialの数の下限です。</summary>
        private const int SharedScanMinimum = 64;
        /// <summary>Sceneの共有Materialを、すべて確かめ終えるまでの回数の上限です。</summary>
        private const int SharedScanSweep = 8;
        /// <summary>値が変わったMaterialを、続けて毎回確かめる回数です。毎フレーム変わる色を遅らせません。</summary>
        private const int SharedWatchCount = 120;
        private readonly Dictionary<(Material Source, Shader SourceShader, Shader SidecarShader), Material> materials = new();
        private readonly List<(Material Source, Shader SourceShader, Shader SidecarShader)> unused = new();
        private readonly Dictionary<(Material Source, Shader SourceShader, Shader SidecarShader), SharedMaterial> shared = new();
        private readonly List<SharedMaterial> sharedOrder = new();
        private int sharedCursor;
        /// <summary>
        /// 実行中にShaderが替わった元Materialと、替わる前のShaderです。BRG用のMaterialは替わる前のShaderから
        /// 作ってあるので、元へ戻るまでBRGで描きません。Omniの複製は、複製の元のMaterialで覚えます。
        /// </summary>
        private static readonly Dictionary<Material, Shader> replacedShaders = new();
        private bool disposed;
#if UNITY_EDITOR
        /// <summary>BRG用の複製へ値を写した後に呼びます。キーワードの組み合わせの準備に使います。</summary>
        internal Action<Material> ValuesCopied;
#endif
        /// <summary>Sceneが使う元Materialと、その値を写すBRG用の複製です。</summary>
        private sealed class SharedMaterial{
            public (Material Source, Shader SourceShader, Shader SidecarShader) Key;
            public Material Copy;
            public string[] Passes;
            public int RenderQueue;
            public int Crc;
            public int Watch;
        }
        /// <summary>
        /// Sceneの元MaterialのBRG用Materialを、実行中だけ使う複製にして返します。資産のBRG用Materialは
        /// ビルド時の値なので、元Materialのいまの値を写します。複製はbackendの寿命中所有します。
        /// </summary>
        internal Material ResolveShared(Material source,Material sidecar){
            if(this.disposed){throw new ObjectDisposedException(nameof(RadialBrgRuntimeMaterialCache));}
            var key=(source,source.shader,sidecar.shader);
            if(this.shared.TryGetValue(key,out SharedMaterial entry)&&entry.Copy!=null){return entry.Copy;}
            if(entry==null){entry=new SharedMaterial{Key=key,Passes=RadialRuntimeMaterialCopies.ReadPassNames(source)};this.shared.Add(key,entry);this.sharedOrder.Add(entry);}
            entry.Copy=new Material(sidecar){name=sidecar.name+" (Play)",hideFlags=HideFlags.DontSave};
            CopySharedValues(entry);
            return entry.Copy;
        }
        /// <summary>
        /// Sceneの元Materialの値が変わった分だけ、複製へ写します。Shaderか描く順番が変わった元Materialは、
        /// batchの分け方が変わるので<paramref name="rebind"/>へ足します。
        /// </summary>
        internal void SyncSharedProperties(RadialBrgLightmapMaterialCache lightmaps,ISet<Material> rebind){
            int count=this.sharedOrder.Count;
            if(this.disposed||count==0){return;}
            int budget=Math.Min(count,Math.Max(SharedScanMinimum,(count+SharedScanSweep-1)/SharedScanSweep));
            int cursor=this.sharedCursor%count;
            this.sharedCursor=(cursor+budget)%count;
            for(int index=0;index<count;index++){
                SharedMaterial entry=this.sharedOrder[index];
                if((index>=cursor?index-cursor:index-cursor+count)>=budget&&entry.Watch==0){continue;}
                if(entry.Watch>0){entry.Watch--;}
                Material source=entry.Key.Source;
                if(source==null||entry.Copy==null){continue;}
                if(source.shader!=entry.Key.SourceShader){replacedShaders.TryAdd(RadialGlobalRenderSystem.GetRuntimeMaterialSource(source),entry.Key.SourceShader);rebind.Add(source);continue;}
                if(source.renderQueue!=entry.RenderQueue){rebind.Add(source);continue;}
                if(source.ComputeCRC()==entry.Crc){continue;}
                CopySharedValues(entry);
#if UNITY_EDITOR
                this.ValuesCopied?.Invoke(entry.Copy);
#endif
                entry.Watch=SharedWatchCount;
                lightmaps?.SyncSidecar(entry.Copy);
            }
        }
        /// <summary>BRG用のMaterialを作った時から、Shaderが替わったままの元Materialかを返します。</summary>
        internal static bool HasReplacedShader(Material source){
            if(replacedShaders.Count==0){return false;}
            source=RadialGlobalRenderSystem.GetRuntimeMaterialSource(source);
            return source!=null&&replacedShaders.TryGetValue(source,out Shader original)&&source.shader!=original;
        }
        internal static void ResetReplacedShaders()=>replacedShaders.Clear();
        private static void CopySharedValues(SharedMaterial entry){
            Material source=entry.Key.Source;Material copy=entry.Copy;
            copy.CopyMatchingPropertiesFromMaterial(source);
            // Passの有効・無効は、値の写しに含まれません。
            foreach(string pass in entry.Passes){copy.SetShaderPassEnabled(pass,source.GetShaderPassEnabled(pass));}
            copy.renderQueue=source.renderQueue;
            copy.enableInstancing=true;
            // DOTSは描画先の契約です。元の通常Materialのキーワードには含まれません。
            copy.EnableKeyword("DOTS_INSTANCING_ON");
            entry.RenderQueue=source.renderQueue;
            entry.Crc=source.ComputeCRC();
        }
        /// <summary>元shaderの一致だけではBRG適合としません。manifest内の実sidecar shaderへ変換します。</summary>
        public bool TryResolve(Material source,RadialBrgMaterialManifest manifest,out Material material){
            if(this.disposed){throw new ObjectDisposedException(nameof(RadialBrgRuntimeMaterialCache));}
            material=null;
            if(!TryResolveShader(source,manifest,out Shader shader)){return false;}
            // 登録可否はその時の manifest が決める。以前の登録先は BRG の解除まで生かす。
            var key = (source, source.shader, shader);
            if (!this.materials.TryGetValue(key, out material) || material == null)
            {
                material = new Material(shader)
                {
                    name = source.name + " (BRG Runtime)",
                    hideFlags = HideFlags.DontSave
                };
                this.materials[key] = material;
            }
            material.CopyPropertiesFromMaterial(source);
            material.enableInstancing = true;
            // shader切替はqueueを既定値へ戻すため、切替後に明示的に復元します。
            material.renderQueue=source.renderQueue;
            material.shaderKeywords=source.shaderKeywords;
            // DOTS は描画先の契約。元の通常材質からコピーしたキーワードには含まれない。
            material.EnableKeyword("DOTS_INSTANCING_ON");
            material.globalIlluminationFlags=source.globalIlluminationFlags;
            material.doubleSidedGI=source.doubleSidedGI;
            for(int pass=0;pass<source.passCount;pass++){
                string passName=source.GetPassName(pass);
                material.SetShaderPassEnabled(passName,source.GetShaderPassEnabled(passName));
            }
#if UNITY_EDITOR
            this.ValuesCopied?.Invoke(material);
#endif
            return true;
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
                Material source = pair.Key.Source;
                if (source != null && source.shader == pair.Key.SourceShader && pair.Value != null)
                {
                    pair.Value.CopyMatchingPropertiesFromMaterial(source);
#if UNITY_EDITOR
                    this.ValuesCopied?.Invoke(pair.Value);
#endif
                }
            }
        }
        /// <summary>BRG登録解除後に呼び、動的Rendererの削除で使われなくなった複製を解放します。</summary>
        public void Prune(ISet<Material> referenced){
            if(this.disposed){throw new ObjectDisposedException(nameof(RadialBrgRuntimeMaterialCache));}
            if(referenced==null){throw new ArgumentNullException(nameof(referenced));}
            this.unused.Clear();
            foreach(var pair in this.materials){if(!referenced.Contains(pair.Value)){this.unused.Add(pair.Key);}}
            foreach(var key in this.unused){DestroyOwned(this.materials[key]);this.materials.Remove(key);}
            this.unused.Clear();
            for(int index=this.sharedOrder.Count-1;index>=0;index--){
                SharedMaterial entry=this.sharedOrder[index];
                if(entry.Copy!=null&&referenced.Contains(entry.Copy)){continue;}
                DestroyOwned(entry.Copy);
                this.shared.Remove(entry.Key);
                this.sharedOrder.RemoveAt(index);
            }
            this.sharedCursor=0;
        }
        /// <summary>複製だけを解放します。元材質とtextureの寿命は変更しません。</summary>
        public void Dispose(){
            if(this.disposed){return;}this.disposed=true;
            foreach(Material material in this.materials.Values){
                DestroyOwned(material);
            }
            this.materials.Clear();
            foreach(SharedMaterial entry in this.sharedOrder){DestroyOwned(entry.Copy);}
            this.shared.Clear();
            this.sharedOrder.Clear();
        }
        private static void DestroyOwned(Material material){
            if(material==null){return;}
            if(Application.isPlaying){UnityEngine.Object.Destroy(material);}
            else{UnityEngine.Object.DestroyImmediate(material);}
        }
    }
}
