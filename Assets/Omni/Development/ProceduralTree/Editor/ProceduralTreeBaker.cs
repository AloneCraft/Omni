using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace Omni.ProceduralTree.Editor{
    /// <summary>
    /// 手続きの木のベイク: 今のパラメーターと種の木を、資産として書き出す。資産の隣のフォルダー「&lt;名前&gt;_Baked」に、
    /// メッシュ(ボーンの重みと bindpose 入り)、手続きの絵(PNG)、樹皮と小枝の材質、ボーンの階層と SkinnedMeshRenderer と風の部品(<see cref="ProceduralTreeBoneWind"/>)を持つ Prefab を作る。
    /// 書き出した後は、パラメーターを変えても Prefab は変わらない(もう一度ベイクすると上書きする)。
    /// </summary>
    public static class ProceduralTreeBaker{
        public static string Bake(ProceduralTreeSpecies species,int seed){
            string assetPath=AssetDatabase.GetAssetPath(species);
            if(string.IsNullOrEmpty(assetPath)){throw new System.InvalidOperationException("資産として保存された手続きの木だけをベイクできます。");}
            string folder=Path.Combine(Path.GetDirectoryName(assetPath),species.name+"_Baked").Replace('\\','/');
            if(!AssetDatabase.IsValidFolder(folder)){AssetDatabase.CreateFolder(Path.GetDirectoryName(assetPath).Replace('\\','/'),species.name+"_Baked");}
            string prefix=folder+"/"+species.name+"_"+seed;
            using(ProceduralTreeModel model=ProceduralTreeModel.Create(species,seed,true)){
                Texture2D barkAlbedo=WriteTexture(model.Textures.BarkAlbedo,prefix+"_BarkAlbedo.png",false,TextureWrapMode.Repeat);
                Texture2D barkNormal=WriteTexture(model.Textures.BarkNormal,prefix+"_BarkNormal.png",true,TextureWrapMode.Repeat);
                Texture2D sprayAlbedo=WriteTexture(model.Textures.SprayAlbedo,prefix+"_SprayAlbedo.png",false,TextureWrapMode.Clamp);
                Texture2D sprayNormal=WriteTexture(model.Textures.SprayNormal,prefix+"_SprayNormal.png",true,TextureWrapMode.Clamp);
                Mesh mesh=Object.Instantiate(model.Mesh);
                mesh.name=species.name+"_"+seed;
                mesh.hideFlags=HideFlags.None;
                Mesh savedMesh=Replace(mesh,prefix+"_Mesh.asset");
                Shader shader=species.shader!=null?species.shader:Shader.Find(ProceduralTreeModel.ShaderName);
                var bark=new Material(shader){name=species.name+"_Bark"};
                ProceduralTreeModel.ConfigureBark(bark,species,barkAlbedo,barkNormal,true);
                var spray=new Material(shader){name=species.name+"_Spray"};
                ProceduralTreeModel.ConfigureSpray(spray,species,sprayAlbedo,sprayNormal,true);
                Material savedBark=Replace(bark,prefix+"_Bark.mat");
                Material savedSpray=Replace(spray,prefix+"_Spray.mat");

                var root=new GameObject(species.name+"_"+seed);
                try{
                    var bones=new Transform[model.Data.Bones.Count];
                    var windBones=new ProceduralTreeBoneWind.Bone[bones.Length];
                    for(int i=0;i<bones.Length;i++){
                        ProceduralTreeBone b=model.Data.Bones[i];
                        var t=new GameObject(b.Name).transform;
                        Transform parent=b.Parent>=0?bones[b.Parent]:root.transform;
                        Vector3 parentPosition=b.Parent>=0?model.Data.Bones[b.Parent].Position:Vector3.zero;
                        t.SetParent(parent,false);
                        t.localPosition=b.Position-parentPosition;
                        bones[i]=t;
                        windBones[i]=new ProceduralTreeBoneWind.Bone{Transform=t,Trunk=b.Length<=0,Height=b.Position.y,Length=b.Length,Phase=b.Phase,Direction=b.Direction,Rest=t.localRotation};
                    }
                    var meshObject=new GameObject("Mesh");
                    meshObject.transform.SetParent(root.transform,false);
                    var skinned=meshObject.AddComponent<SkinnedMeshRenderer>();
                    skinned.sharedMesh=savedMesh;
                    skinned.bones=bones;
                    skinned.rootBone=bones.Length>0?bones[0]:root.transform;
                    skinned.sharedMaterials=new[]{savedBark,savedSpray};
                    skinned.localBounds=savedMesh.bounds;
                    root.AddComponent<ProceduralTreeBoneWind>().Configure(windBones,species);
                    string prefabPath=prefix+".prefab";
                    PrefabUtility.SaveAsPrefabAsset(root,prefabPath);
                    AssetDatabase.SaveAssets();
                    Debug.Log("手続きの木をベイクしました: "+prefabPath+"(頂点 "+savedMesh.vertexCount+"、ボーン "+bones.Length+")");
                    EditorGUIUtility.PingObject(AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath));
                    return prefabPath;
                }finally{
                    Object.DestroyImmediate(root);
                }
            }
        }

        private static Texture2D WriteTexture(Texture2D source,string path,bool normal,TextureWrapMode wrap){
            File.WriteAllBytes(path,source.EncodeToPNG());
            AssetDatabase.ImportAsset(path,ImportAssetOptions.ForceSynchronousImport);
            var importer=(TextureImporter)AssetImporter.GetAtPath(path);
            importer.textureType=normal?TextureImporterType.NormalMap:TextureImporterType.Default;
            importer.sRGBTexture=!normal;
            importer.alphaIsTransparency=!normal;
            importer.mipmapEnabled=true;
            // 縮小した絵でも、切り抜きを越える面積を保つ(遠くで小枝が消えないように)
            if(!normal){importer.mipMapsPreserveCoverage=true;importer.alphaTestReferenceValue=ProceduralTreeTextures.SprayCutoff;}
            importer.wrapMode=wrap;
            importer.SaveAndReimport();
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }

        // 同じ場所の資産があれば中身を上書きし(GUID を保つ)、無ければ作る。
        private static T Replace<T>(T asset,string path) where T:Object{
            var existing=AssetDatabase.LoadAssetAtPath<T>(path);
            if(existing==null){AssetDatabase.CreateAsset(asset,path);return asset;}
            EditorUtility.CopySerialized(asset,existing);
            Object.DestroyImmediate(asset);
            EditorUtility.SetDirty(existing);
            return existing;
        }
    }
}
