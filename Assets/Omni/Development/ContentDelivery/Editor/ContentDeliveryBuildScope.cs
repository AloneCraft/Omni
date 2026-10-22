using System;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace Omni.ContentDelivery.Editor{
    /// <summary>
    /// Player のビルドの間だけ、Resources に既定（取得元）の JSON を置く。ビルドが終われば消す（追跡しない生成物。Generated は .gitignore）。
    /// 既定が無い（=従来のビルド）Player は Embedded のまま動く。
    /// </summary>
    public sealed class ContentDeliveryBuildScope:IDisposable{
        public const string Folder="Assets/Omni/Development/ContentDelivery/Generated/Resources";
        private readonly string path;

        private ContentDeliveryBuildScope(ContentDeliverySettings.Defaults defaults){
            Directory.CreateDirectory(Folder);
            this.path=Folder+"/"+ContentService.DefaultsResource+".json";
            File.WriteAllText(this.path,JsonUtility.ToJson(defaults,true));
            AssetDatabase.ImportAsset(this.path,ImportAssetOptions.ForceSynchronousImport);
        }

        public static ContentDeliveryBuildScope Begin(ContentDeliverySettings.Defaults defaults)=>new ContentDeliveryBuildScope(defaults);

        public void Dispose(){
            if(File.Exists(this.path)){AssetDatabase.DeleteAsset(this.path);}
            string root="Assets/Omni/Development/ContentDelivery/Generated";
            if(AssetDatabase.IsValidFolder(root)&&Directory.GetFiles(Folder).Length==0){AssetDatabase.DeleteAsset(root);}
        }
    }
}
