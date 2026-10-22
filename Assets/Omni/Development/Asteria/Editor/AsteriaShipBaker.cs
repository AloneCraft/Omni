using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Omni.Asteria.Editor{
    /// <summary>
    /// 移民船（ハルカ）のモデルを、到着の場面の姿勢（減速。ポッドが前方・外向き 3.5° へ噴射する向き。FBX のアニメーション "Scene" の最後）に固定して、
    /// LOD ごと・材質ごとに 1 つのメッシュへ結合し、材質を作ります（Ship/Baked と Ship/Materials）。実行時は結合したメッシュを BRG へ登録するだけで、
    /// FBX の階層（87 個のメッシュ、リグ、アニメーション）は使いません。
    /// 噴射炎（ポッドの Plume と PlumeCore）は、不透明の発光で描く（BRG は加算合成を描けないので、先端へ暗くなるグラデーションを発光として出す近似）。
    /// 含めない: 居住区の内部と備品、前方レーザー、プラズマシールドの半透明のガラス（BRG は半透明を描けない）。
    /// LOD0（236,804 三角形）は WebGPU の容量に合わないので焼かない。LOD1（約 85,000）と LOD2（約 30,000）を焼き、実行時に画素の大きさで切り替える。
    /// 実行: -executeMethod Omni.Asteria.Editor.AsteriaShipBaker.Bake、または メニュー Tools/Asteria/Bake Colony Ship。
    /// </summary>
    public static class AsteriaShipBaker{
        public const string BakedFolder=AsteriaShipImport.Folder+"/Baked";
        public const string MaterialFolder=AsteriaShipImport.Folder+"/Materials";
        public const string ModelPath=AsteriaShipImport.Folder+"/RelativisticColonyShip.fbx";
        /// <summary>焼く LOD（FBX の _LOD1、_LOD2）。実行時の段 1 = LOD2、段 2 = LOD1。</summary>
        public static readonly int[] Lods={2,1};
        /// <summary>材質の名前（FBX の材質名から M_ を除いた名前）。</summary>
        public static readonly string[] MaterialNames={"HullPanels","HullDark","ShieldGrid","ShieldIce","Palette","Exhaust","Plasma","Laser"};

        public static string MeshPath(int lod,string material)=>$"{BakedFolder}/ColonyShip_LOD{lod}_{material}.asset";
        public static string MaterialPath(string material)=>$"{MaterialFolder}/Ship_{material}.mat";

        [MenuItem("Tools/Asteria/Bake Colony Ship")]
        public static void Bake(){
            var model=AssetDatabase.LoadAssetAtPath<GameObject>(ModelPath);
            if(model==null){throw new InvalidOperationException("FBX を読めません: "+ModelPath);}
            AnimationClip clip=null;
            foreach(UnityEngine.Object asset in AssetDatabase.LoadAllAssetsAtPath(ModelPath)){
                if(asset is AnimationClip c&&!c.name.StartsWith("__preview__",StringComparison.Ordinal)){clip=c;}
            }
            if(clip==null){throw new InvalidOperationException("FBX のアニメーション（Scene）がありません。Legacy で取り込んでいるか確認してください。");}
            Directory.CreateDirectory(BakedFolder);
            Directory.CreateDirectory(MaterialFolder);
            GameObject instance=UnityEngine.Object.Instantiate(model);
            var report=new StringBuilder();
            try{
                // 減速の姿勢（アニメーションの最後）。FBX の既定の姿勢は加速（フレーム 1）で、ポッドは後方へ噴射する向き。
                // 診断: ポッドの噴射炎の位置を、フレーム 1（加速）と最後（減速）で比べる（アニメーションが効いていれば、位置と向きが変わる）
                Transform plume=null;
                foreach(Transform t in instance.GetComponentsInChildren<Transform>(true)){if(t.name=="Pod_1_Plume"){plume=t;break;}}
                foreach(float at in new[]{0f,clip.length*0.5f,clip.length}){
                    clip.SampleAnimation(instance,at);
                    if(plume!=null){report.AppendLine($"  sample t={at:0.##}s Pod_1_Plume position={instance.transform.InverseTransformPoint(plume.position)} forward={instance.transform.InverseTransformDirection(plume.forward)} up={instance.transform.InverseTransformDirection(plume.up)}");}
                }
                clip.SampleAnimation(instance,clip.length);
                report.AppendLine($"clip={clip.name} length={clip.length:0.###}s sampledAt={clip.length:0.###}s legacy={clip.legacy}");
                foreach(int lod in Lods){BakeLod(instance,lod,report);}
            }finally{
                UnityEngine.Object.DestroyImmediate(instance);
            }
            CreateMaterials();
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            File.WriteAllText("Logs/ship-bake.txt",report.ToString());
            Debug.Log("[AsteriaShipBaker]\n"+report);
        }

        /// <summary>FBX の名前の基底（_LOD0/1/2 を除いた名前）と LOD の番号（無ければ −1）。</summary>
        private static string BaseName(string name,out int lod){
            lod=-1;
            int at=name.LastIndexOf("_LOD",StringComparison.Ordinal);
            if(at<0||at+4>=name.Length||!char.IsDigit(name[at+4])){return name;}
            lod=name[at+4]-'0';
            return name.Substring(0,at);
        }

        /// <summary>LOD の番号を持たないが、全段に入れる部品（噴射炎）。</summary>
        private static bool AlwaysIncluded(string baseName)=>baseName.Contains("Plume")||baseName=="FX_LaserBeam";

        private static bool Excluded(string baseName)=>
            (baseName.StartsWith("FX_",StringComparison.Ordinal)&&baseName!="FX_LaserBeam")||baseName.StartsWith("Habitat_Interior",StringComparison.Ordinal)||
            baseName.StartsWith("Habitat_Props",StringComparison.Ordinal);

        private static void BakeLod(GameObject root,int lod,StringBuilder report){
            // 基底の名前ごとに、使う LOD（要求の lod、無ければその下の最も粗い LOD）の MeshFilter を選ぶ
            var chosen=new Dictionary<string,(MeshFilter Filter,int Lod)>();
            foreach(MeshFilter filter in root.GetComponentsInChildren<MeshFilter>(true)){
                if(filter.sharedMesh==null){continue;}
                string baseName=BaseName(filter.name,out int available);
                if(Excluded(baseName)){continue;}
                if(available<0){
                    if(AlwaysIncluded(baseName)){chosen[baseName+"/"+filter.transform.GetSiblingIndex()+"/"+filter.transform.parent.name]=(filter,0);}
                    continue;
                }
                if(available>lod){continue;}
                // 要求の lod に最も近い（lod 以下で最大の）番号
                if(!chosen.TryGetValue(baseName,out var current)||available>current.Lod){chosen[baseName]=(filter,available);}
            }
            // 要求の lod より粗い LOD しか無い部品（Habitat_Windows、Shield_Details は LOD0・LOD1 のみ）は、番号の大きい方を使う: 上の条件（available>lod は捨てる）で
            // LOD2 を要求すると LOD1 が選ばれる（available<=lod）。LOD1 を要求すれば LOD1、LOD0 のみの部品は LOD0。
            var combines=new Dictionary<string,List<CombineInstance>>();
            foreach(string material in MaterialNames){combines[material]=new List<CombineInstance>();}
            int triangles=0,parts=0;
            Matrix4x4 toRoot=root.transform.worldToLocalMatrix;
            foreach(var pair in chosen){
                MeshFilter filter=pair.Value.Filter;
                var renderer=filter.GetComponent<MeshRenderer>();
                Mesh mesh=filter.sharedMesh;
                Matrix4x4 matrix=toRoot*filter.transform.localToWorldMatrix;
                for(int sub=0;sub<mesh.subMeshCount;sub++){
                    string material=renderer!=null&&sub<renderer.sharedMaterials.Length&&renderer.sharedMaterials[sub]!=null?renderer.sharedMaterials[sub].name:"";
                    if(material.StartsWith("M_",StringComparison.Ordinal)){material=material.Substring(2);}
                    // 前方レーザーは噴射炎の材質（発光のグラデーションの画像）ではなく、専用の材質（位置で脈動する発光）で描く
                    if(pair.Key.StartsWith("FX_LaserBeam",StringComparison.Ordinal)){material="Laser";}
                    if(!combines.TryGetValue(material,out List<CombineInstance> list)){continue;}
                    list.Add(new CombineInstance{mesh=mesh,subMeshIndex=sub,transform=matrix});
                    triangles+=(int)(mesh.GetIndexCount(sub)/3);
                }
                parts++;
            }
            report.AppendLine($"LOD{lod}: parts={parts} triangles={triangles}");
            foreach(string material in MaterialNames){
                List<CombineInstance> list=combines[material];
                if(list.Count==0){report.AppendLine($"  {material}: (none)");continue;}
                var combined=new Mesh{name=$"ColonyShip_LOD{lod}_{material}",indexFormat=IndexFormat.UInt32};
                combined.CombineMeshes(list.ToArray(),true,true,false);
                combined.RecalculateBounds();
                MeshUtility.Optimize(combined);
                string path=MeshPath(lod,material);
                var existing=AssetDatabase.LoadAssetAtPath<Mesh>(path);
                if(existing!=null){EditorUtility.CopySerialized(combined,existing);UnityEngine.Object.DestroyImmediate(combined);combined=existing;}
                else{AssetDatabase.CreateAsset(combined,path);}
                report.AppendLine($"  {material}: vertices={combined.vertexCount} triangles={combined.triangles.Length/3} bounds={combined.bounds.size}");
            }
        }

        /// <summary>材質だけを作り直す（テクスチャを入れ替えたとき。メッシュは焼き直さず、開いている Scene にも触れない）。</summary>
        [MenuItem("Tools/Asteria/Update Colony Ship Materials")]
        public static void UpdateMaterials(){
            CreateMaterials();
            AssetDatabase.SaveAssets();
        }

        private static void CreateMaterials(){
            Shader shader=Shader.Find("Omni/Asteria/AsteriaStructure");
            if(shader==null){throw new InvalidOperationException("AsteriaStructure シェーダーがありません。");}
            foreach(string name in MaterialNames){
                string path=MaterialPath(name);
                var material=AssetDatabase.LoadAssetAtPath<Material>(path);
                if(material==null){material=new Material(shader){name="Ship_"+name};AssetDatabase.CreateAsset(material,path);}
                material.shader=shader;
                bool palette=name=="Palette",exhaust=name=="Exhaust",plasma=name=="Plasma",laser=name=="Laser";
                // Kind 3 = 移民船、y = 1 ならパレット（UV が色見本の座標）、2 なら噴射炎（発光のグラデーションだけ）、w = 灯りの強さ（発光テクスチャは HDR 強度 6 を前提に 4。噴射炎は 8）
                material.SetVector("_AsteriaStructure",new Vector4(3,palette?1:exhaust?2:plasma?4:laser?5:0,0,exhaust?8:plasma?6:laser?6:4));
                material.SetVector("_AsteriaStructureColor",new Vector4(1,1,1,1));
                // 噴射炎は BaseColor・ORM を使わない（シェーダーの既定の白のまま）
                material.SetTexture("_ShipBaseMap",exhaust||plasma||laser?null:LoadTexture($"T_{name}_BaseColor"));
                material.SetTexture("_ShipOrmMap",exhaust||plasma||laser?null:LoadTexture($"T_{name}_ORM"));
                material.SetTexture("_ShipEmissionMap",palette?LoadTexture("T_Palette_Emission"):exhaust?LoadTexture("T_Exhaust_Gradient"):null);
                // 法線マップはタイルの 4 材質だけ（パレット・噴射炎・シールド・光線は持たない。既定の bump = 平ら）
                material.SetTexture("_ShipNormalMap",palette||exhaust||plasma||laser?null:LoadTexture($"T_{name}_Normal"));
                EditorUtility.SetDirty(material);
            }
        }

        private static Texture2D LoadTexture(string name){
            var texture=AssetDatabase.LoadAssetAtPath<Texture2D>($"{AsteriaShipImport.Folder}/Textures/{name}.png");
            if(texture==null){throw new InvalidOperationException("テクスチャがありません: "+name);}
            return texture;
        }
    }
}
