using System;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace Omni.Asteria.Editor{
    /// <summary>
    /// 移民船（ハルカ、ユーザーのモデル。Assets/Developer/Prototypes/Asteria/Ship）の取り込み設定。FBX は Legacy のアニメーションで読み（減速の姿勢を取り出すため）、
    /// 読み書き可能にする（固定の姿勢で結合したメッシュを作るため）。テクスチャは Windows の上限 1024 px（設計書 AsteriaDesign.md「移民船」）、
    /// 法線は法線マップ、ORM（R = AO、G = 粗さ、B = 金属度）は sRGB でなく、パレットは点サンプリング。
    /// </summary>
    public sealed class AsteriaShipImport:AssetPostprocessor{
        public const string Folder="Assets/Developer/Prototypes/Asteria/Ship";
        public const int MaximumTextureSize=1024;

        private static bool InShip(string path)=>path.StartsWith(Folder+"/",StringComparison.Ordinal);

        private void OnPreprocessModel(){
            if(!InShip(this.assetPath)){return;}
            var importer=(ModelImporter)this.assetImporter;
            importer.animationType=ModelImporterAnimationType.Legacy;
            importer.importAnimation=true;
            importer.isReadable=true;
            importer.bakeAxisConversion=false;
            importer.importCameras=false;
            importer.importLights=false;
        }

        private void OnPreprocessTexture(){
            if(!InShip(this.assetPath)){return;}
            var importer=(TextureImporter)this.assetImporter;
            string name=Path.GetFileNameWithoutExtension(this.assetPath);
            importer.maxTextureSize=MaximumTextureSize;
            if(name.EndsWith("_Normal",StringComparison.Ordinal)){importer.textureType=TextureImporterType.NormalMap;}
            if(name.EndsWith("_ORM",StringComparison.Ordinal)){importer.sRGBTexture=false;}
            if(name.StartsWith("T_Palette",StringComparison.Ordinal)){importer.filterMode=FilterMode.Point;importer.mipmapEnabled=false;}
            if(name.EndsWith("_Emission",StringComparison.Ordinal)){importer.sRGBTexture=true;}
        }
    }

    /// <summary>移民船のモデルの階層と材質の診断（確認用）。</summary>
    public static class AsteriaShipDump{
        public static void Run(){
            var model=AssetDatabase.LoadAssetAtPath<GameObject>(AsteriaShipImport.Folder+"/RelativisticColonyShip.fbx");
            if(model==null){throw new InvalidOperationException("FBX を読めません。");}
            var b=new StringBuilder();
            string[] clips=Array.ConvertAll(AssetDatabase.LoadAllAssetsAtPath(AsteriaShipImport.Folder+"/RelativisticColonyShip.fbx"),a=>a is AnimationClip c?c.name+"("+c.length.ToString("0.00")+"s,"+c.frameRate+"fps)":null);
            b.AppendLine("clips: "+string.Join(", ",Array.FindAll(clips,c=>c!=null)));
            Walk(model.transform,0,b);
            File.WriteAllText("Logs/ship-dump.txt",b.ToString());
            Debug.Log("[AsteriaShipDump] Logs/ship-dump.txt を書きました。");
        }

        private static void Walk(Transform t,int depth,StringBuilder b){
            var filter=t.GetComponent<MeshFilter>();
            var renderer=t.GetComponent<MeshRenderer>();
            string extra="";
            if(filter!=null&&filter.sharedMesh!=null){
                var materials=new StringBuilder();
                if(renderer!=null){foreach(Material m in renderer.sharedMaterials){materials.Append(m!=null?m.name:"null").Append(';');}}
                extra=$" mesh={filter.sharedMesh.name} v={filter.sharedMesh.vertexCount} tris={filter.sharedMesh.triangles.Length/3} sub={filter.sharedMesh.subMeshCount} mats={materials}";
            }
            b.AppendLine(new string(' ',depth*2)+t.name+extra);
            for(int i=0;i<t.childCount;i++){Walk(t.GetChild(i),depth+1,b);}
        }
    }
}
