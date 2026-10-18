using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Omni.Asteria.Editor{
    /// <summary>
    /// ビルドの間だけ、キットを容量ティアの採用範囲にする（AsteriaWebGpuBuilder の RestrictQuality などと同じ流儀: 変えたものは終了時に全部戻す）。
    /// 1. テクスチャの取り込みの最大サイズをティアの値にして再取り込み（戻す時はマスターの 4096 へ）。
    /// 2. ティアの採用結果（採用した変種と LOD だけを参照するカタログの一時資産）を作り、Player の preloaded assets へ足す。
    ///    M1 は Scene がまだカタログを参照しないので、ビルドに入れて容量を測るために preloaded にする（VirtualObject の R2/R3 が参照したら不要になる）。
    ///    採用しなかったメッシュ・変種はどこからも参照されないのでビルドに入らない。
    /// 戻せなかったものがあれば、残りを戻してから AggregateException で知らせる。
    /// </summary>
    public sealed class AsteriaKitTierScope:IDisposable{
        private const string LogPrefix="[Asteriaキット] ";
        private readonly AsteriaQualityBudget m_Tier;
        private readonly List<Action> m_Restores=new List<Action>();
        private bool m_Disposed;

        public AsteriaQualityBudget Tier=>this.m_Tier;

        private AsteriaKitTierScope(AsteriaQualityBudget tier){this.m_Tier=tier;}

        public static AsteriaKitTierScope Begin(AsteriaQualityBudget tier){
            if(tier==null){throw new ArgumentNullException(nameof(tier));}
            var scope=new AsteriaKitTierScope(tier);
            try{
                scope.Apply();
                return scope;
            }catch{
                try{scope.Dispose();}catch(Exception restoreFailure){Debug.LogError(LogPrefix+"途中の失敗の後始末にも失敗しました: "+restoreFailure);}
                throw;
            }
        }

        private void Apply(){
            string[] texturePaths=KitTexturePaths();
            if(texturePaths.Length==0){throw new InvalidOperationException("キットのテクスチャがありません（"+AsteriaKitImport.TexturesFolder+"）。Blender~/Invoke-BuildKit.ps1 -Install で作ってください。");}

            // 1. テクスチャの最大サイズ
            this.m_Restores.Add(()=>{
                AsteriaKitImport.TextureMaxSize=AsteriaKitImport.MasterTextureSize;
                ReimportTextures(texturePaths,AsteriaKitImport.MasterTextureSize);
            });
            AsteriaKitImport.TextureMaxSize=this.m_Tier.TextureMaxSize;
            ReimportTextures(texturePaths,this.m_Tier.TextureMaxSize);

            // 2. 採用結果のカタログを preloaded assets へ
            AsteriaKitCatalog catalog=AsteriaKitCatalogBuilder.CreateTierCatalog(this.m_Tier);
            this.m_Restores.Add(()=>{
                if(AssetDatabase.LoadAssetAtPath<AsteriaKitCatalog>(AsteriaKitCatalogBuilder.TierCatalogPath)!=null){
                    if(!AssetDatabase.DeleteAsset(AsteriaKitCatalogBuilder.TierCatalogPath)){throw new InvalidOperationException("ティアのカタログの一時資産を消せません: "+AsteriaKitCatalogBuilder.TierCatalogPath);}
                }
            });
            UnityEngine.Object[] preloaded=PlayerSettings.GetPreloadedAssets();
            this.m_Restores.Add(()=>PlayerSettings.SetPreloadedAssets(preloaded));
            var next=new List<UnityEngine.Object>(preloaded.Where(a=>a!=null));
            next.Add(catalog);
            PlayerSettings.SetPreloadedAssets(next.ToArray());

            Debug.Log(LogPrefix+"ティア "+this.m_Tier.Id+" を適用しました（テクスチャ最大 "+this.m_Tier.TextureMaxSize+" px、LOD"+this.m_Tier.FirstLod+"〜"+AsteriaQualityBudget.LastLod+"、型ごとの変種 "+this.m_Tier.VariantsPerType+"）。");
        }

        public static string[] KitTexturePaths(){
            if(!Directory.Exists(AsteriaKitImport.TexturesFolder)){return new string[0];}
            return Directory.GetFiles(AsteriaKitImport.TexturesFolder,"*.png").Select(p=>p.Replace('\\','/')).OrderBy(p=>p,StringComparer.Ordinal).ToArray();
        }

        /// <summary>再取り込みし、実際にその最大サイズになったことを確かめる（ポストプロセッサが効かなかった失敗を握りつぶさない）。</summary>
        private static void ReimportTextures(string[] paths,int size){
            foreach(string path in paths){AssetDatabase.ImportAsset(path,ImportAssetOptions.ForceUpdate|ImportAssetOptions.ForceSynchronousImport);}
            foreach(string path in paths){
                var importer=AssetImporter.GetAtPath(path) as TextureImporter;
                if(importer==null||importer.maxTextureSize!=size){
                    throw new InvalidOperationException("キットのテクスチャの最大サイズを "+size+" にできませんでした: "+path+"（現在 "+(importer==null?"importer なし":importer.maxTextureSize.ToString())+"）");
                }
            }
        }

        public void Dispose(){
            if(this.m_Disposed){return;}
            this.m_Disposed=true;
            var failures=new List<Exception>();
            for(int i=this.m_Restores.Count-1;i>=0;i--){
                try{this.m_Restores[i]();}catch(Exception e){failures.Add(e);}
            }
            try{AssetDatabase.SaveAssets();}catch(Exception e){failures.Add(e);}
            if(failures.Count>0){
                throw new AggregateException("ティアの適用で変えたもののうち "+failures.Count+" 件を元へ戻せませんでした。",failures);
            }
        }
    }
}
