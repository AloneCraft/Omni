using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace Omni.ProceduralTree.Editor{
    /// <summary>
    /// 手続きの木を、見本と同じ描き方(PreviewRenderUtility)で何方向から撮って PNG に保存する(確かめるための道具)。
    /// 開いている Editor から <c>Tools/Invoke-OmniOpenEditorCommand.ps1 -Command capture-procedural-tree</c> で呼ぶ。
    /// 資産を指定しなければ、既定の値(トウヒ)の木を撮る。出力は TestResults/ProceduralTree/。
    /// </summary>
    public static class ProceduralTreeCapture{
        public const string Output="TestResults/ProceduralTree";

        /// <summary>batch の入口(-executeMethod)。引数は -treeCapture &lt;Capture と同じ引数&gt;。</summary>
        public static void CaptureCommandLine(){
            string argument="";
            string[] args=System.Environment.GetCommandLineArgs();
            for(int i=0;i<args.Length-1;i++){if(args[i]=="-treeCapture"){argument=args[i+1];}}
            try{
                Debug.Log("ProceduralTreeCapture: "+Capture(argument));
                EditorApplication.Exit(0);
            }catch(System.Exception error){
                Debug.LogException(error);
                EditorApplication.Exit(1);
            }
        }

        /// <summary>
        /// argument: 空 = 既定の値(トウヒ)、"preset:名前" = その木の既定の値(ProceduralTreePreset)、"all" = 全部の既定の値(名前のフォルダーへ)、それ以外 = 資産のパス。
        /// </summary>
        public static string Capture(string argument){
            if(argument!=null&&argument.StartsWith("impostor:",System.StringComparison.Ordinal)){
                return CaptureImpostor((ProceduralTreePreset)System.Enum.Parse(typeof(ProceduralTreePreset),argument.Substring(9)));
            }
            if(argument=="plants"){
                var plants=new StringBuilder();
                foreach(ProceduralPlantPreset preset in System.Enum.GetValues(typeof(ProceduralPlantPreset))){plants.Append(preset).Append(": ").Append(CapturePlant(preset));}
                return plants.ToString();
            }
            if(argument=="all"){
                var all=new StringBuilder();
                foreach(ProceduralTreePreset preset in System.Enum.GetValues(typeof(ProceduralTreePreset))){
                    all.Append(preset).Append(": ").Append(Capture("preset:"+preset));
                }
                return all.ToString();
            }
            string output=Output;
            ProceduralTreeSpecies species=null;
            if(!string.IsNullOrEmpty(argument)&&argument.StartsWith("preset:",System.StringComparison.Ordinal)){
                // "preset:名前@0.5" で、細部を減らした形(ProceduralTreeDetail)を撮る
                string name=argument.Substring(7);
                float detail=1;
                int at=name.IndexOf('@');
                if(at>=0){
                    detail=float.Parse(name.Substring(at+1),System.Globalization.CultureInfo.InvariantCulture);
                    name=name.Substring(0,at);
                }
                var preset=(ProceduralTreePreset)System.Enum.Parse(typeof(ProceduralTreePreset),name);
                var source=ScriptableObject.CreateInstance<ProceduralTreeSpecies>();
                source.name=preset.ToString();
                ProceduralTreePresets.Apply(source,preset);
                species=detail<1?ProceduralTreeDetail.Simplify(source,detail):source;
                if(species!=source){Object.DestroyImmediate(source);}
                output=Output+"/"+preset+(detail<1?"_"+Mathf.RoundToInt(detail*100):"");
                return CaptureSpecies(species,output,true);
            }
            species=string.IsNullOrEmpty(argument)?null:AssetDatabase.LoadAssetAtPath<ProceduralTreeSpecies>(argument);
            bool temporary=species==null;
            if(temporary){species=ScriptableObject.CreateInstance<ProceduralTreeSpecies>();species.name="Default";}
            return CaptureSpecies(species,output,temporary);
        }

        // 木の絵(インポスター): 種違い 2 本(細部 0.5)を撮ったアトラスの色と法線を PNG にする
        private static string CaptureImpostor(ProceduralTreePreset preset){
            string output=Output+"/Impostor_"+preset;
            Directory.CreateDirectory(output);
            var species=ScriptableObject.CreateInstance<ProceduralTreeSpecies>();
            species.name=preset.ToString();
            ProceduralTreePresets.Apply(species,preset);
            ProceduralTreeSpecies simple=ProceduralTreeDetail.Simplify(species,0.5f);
            var models=new ProceduralTreeModel[2];
            ProceduralTreeImpostorAtlas atlas=null;
            try{
                WarmUpPipeline();
                var trees=new System.Collections.Generic.List<(Mesh,Material,Material)>();
                for(int i=0;i<models.Length;i++){models[i]=ProceduralTreeModel.Create(simple,i+1);trees.Add((models[i].Mesh,models[i].Bark,models[i].Spray));}
                atlas=ProceduralTreeImpostorAtlas.Bake(trees);
                SaveTexture(atlas.Albedo,Path.Combine(output,"albedo.png"));
                SaveTexture(atlas.Normal,Path.Combine(output,"normal.png"));
                return "atlas="+atlas.Albedo.width+"x"+atlas.Albedo.height+" bounds="+atlas.Bounds[0]+"\n"+output+"\n";
            }finally{
                atlas?.Dispose();
                foreach(ProceduralTreeModel m in models){m?.Dispose();}
                Object.DestroyImmediate(simple);Object.DestroyImmediate(species);
            }
        }

        // batch の起動直後は URP がまだ起動しておらず、シェーダーの URP 用の部分が選ばれない。小さなカメラで 1 回描いて起動させる
        private static void WarmUpPipeline(){
            if(!string.IsNullOrEmpty(Shader.globalRenderPipeline)){return;}
            var target=RenderTexture.GetTemporary(8,8,16);
            var go=new GameObject("ProceduralTreeCapture WarmUp"){hideFlags=HideFlags.HideAndDontSave};
            try{
                var camera=go.AddComponent<Camera>();
                camera.targetTexture=target;
                camera.enabled=false;
                camera.Render();
            }finally{
                Object.DestroyImmediate(go);
                RenderTexture.ReleaseTemporary(target);
            }
        }

        private static void SaveTexture(RenderTexture source,string path){
            RenderTexture previous=RenderTexture.active;
            RenderTexture.active=source;
            var texture=new Texture2D(source.width,source.height,TextureFormat.RGBA32,false);
            texture.ReadPixels(new Rect(0,0,source.width,source.height),0,0);
            texture.Apply();
            RenderTexture.active=previous;
            File.WriteAllBytes(path,texture.EncodeToPNG());
            Object.DestroyImmediate(texture);
        }

        // 草: 1 株の近く(single)と、2 m 四方に種違いの株を並べた所(patch、少し上から)
        private static string CapturePlant(ProceduralPlantPreset preset){
            string output=Output+"/Plant_"+preset;
            Directory.CreateDirectory(output);
            var plant=ScriptableObject.CreateInstance<ProceduralPlantSpecies>();
            plant.name=preset.ToString();
            ProceduralPlantPresets.Apply(plant,preset);
            var report=new StringBuilder();
            var preview=new PreviewRenderUtility();
            var models=new ProceduralPlantModel[4];
            try{
                preview.camera.fieldOfView=30;
                preview.camera.nearClipPlane=0.01f;
                preview.lights[0].intensity=1.4f;
                preview.lights[0].transform.rotation=Quaternion.Euler(40,-30,0);
                preview.lights[1].intensity=0.5f;
                preview.ambientColor=new Color(0.35f,0.4f,0.5f);
                for(int i=0;i<models.Length;i++){models[i]=ProceduralPlantModel.Create(plant,i+1);}
                report.Append("vertices=").Append(models[0].Mesh.vertexCount).Append(" triangles=").Append(models[0].Data.SprayIndices.Count/3).Append('\n');
                float h=plant.height;
                PlantShot(preview,new[]{models[0]},new[]{Matrix4x4.identity},output,"single",new Vector3(0,h*0.5f,0),20,15,Mathf.Max(h,plant.spread)*3.2f,report);
                var meshes=new System.Collections.Generic.List<ProceduralPlantModel>();
                var matrices=new System.Collections.Generic.List<Matrix4x4>();
                float spacing=Mathf.Max(plant.spread*1.6f,0.12f);
                int count=Mathf.CeilToInt(2f/spacing);
                uint hash=1;
                for(int x=0;x<count;x++){
                    for(int z=0;z<count;z++){
                        hash=hash*1664525u+1013904223u;
                        float jx=((hash>>8)&0xFF)/255f-0.5f,jz=((hash>>16)&0xFF)/255f-0.5f;
                        var position=new Vector3((x+0.5f+jx*0.8f)*spacing-1,0,(z+0.5f+jz*0.8f)*spacing-1);
                        meshes.Add(models[(int)(hash>>28)%models.Length]);
                        matrices.Add(Matrix4x4.TRS(position,Quaternion.Euler(0,(hash>>4)%360,0),Vector3.one*(0.8f+0.4f*((hash>>20)&0xFF)/255f)));
                    }
                }
                PlantShot(preview,meshes.ToArray(),matrices.ToArray(),output,"patch",new Vector3(0,0,0),20,30,3.2f,report);
            }finally{
                foreach(ProceduralPlantModel m in models){m?.Dispose();}
                preview.Cleanup();
                Object.DestroyImmediate(plant);
            }
            return report.ToString();
        }

        private static void PlantShot(PreviewRenderUtility preview,ProceduralPlantModel[] models,Matrix4x4[] matrices,string output,string name,Vector3 target,float azimuth,float elevation,float distance,StringBuilder report){
            Quaternion orbit=Quaternion.Euler(elevation,azimuth,0);
            Camera camera=preview.camera;
            camera.transform.position=target+orbit*new Vector3(0,0,-distance);
            camera.transform.rotation=orbit;
            camera.farClipPlane=distance*4+10;
            preview.BeginStaticPreview(new Rect(0,0,960,960));
            Shader.SetGlobalFloat("_ProceduralTreeTime",1f);
            for(int i=0;i<models.Length;i++){preview.DrawMesh(models[i].Mesh,matrices[i],models[i].Material,1);}
            preview.Render(true);
            Shader.SetGlobalFloat("_ProceduralTreeTime",0);
            Texture2D image=preview.EndStaticPreview();
            string path=Path.Combine(output,name+".png");
            File.WriteAllBytes(path,image.EncodeToPNG());
            Object.DestroyImmediate(image);
            report.Append(path).Append('\n');
        }

        private static string CaptureSpecies(ProceduralTreeSpecies species,string output,bool temporary){
            Directory.CreateDirectory(output);
            var report=new StringBuilder();
            var preview=new PreviewRenderUtility();
            try{
                preview.camera.fieldOfView=30;
                preview.camera.nearClipPlane=0.05f;
                preview.lights[0].intensity=1.4f;
                preview.lights[0].transform.rotation=Quaternion.Euler(40,-30,0);
                preview.lights[1].intensity=0.5f;
                preview.ambientColor=new Color(0.35f,0.4f,0.5f);
                using(ProceduralTreeModel model=ProceduralTreeModel.Create(species,1)){
                    report.Append("vertices=").Append(model.Mesh.vertexCount).Append(" triangles=").Append((model.Data.BarkIndices.Count+model.Data.SprayIndices.Count)/3)
                        .Append(" branches=").Append(model.Data.BranchCount).Append(" sprays=").Append(model.Data.SprayCount).Append('\n');
                    float h=species.height;
                    // 名前、注視点、方位、仰角、距離、解像度
                    bool broadleaf=species.form==ProceduralTreeForm.Broadleaf;
                    float reach=broadleaf?species.crownWidth*0.5f:species.bottomBranchLength;
                    Shot(preview,model,output,"whole",new Vector3(0,h*0.5f,0),20,5,Mathf.Max(h,reach*2)*2.1f,report);
                    Shot(preview,model,output,"crown",new Vector3(0,h*0.78f,0),20,0,Mathf.Max(h*0.75f,reach*1.6f),report);
                    Shot(preview,model,output,"lower",new Vector3(0,h*0.3f,0),200,-5,h*0.7f,report);
                    // 近く: 葉や小枝のある所(針葉樹は下の枝の中ほど、広葉樹は樹冠の横)
                    Vector3 close=broadleaf?new Vector3(reach*0.7f,h*0.65f,0):new Vector3(reach*0.4f,h*0.35f,0);
                    Shot(preview,model,output,"close",close,-60,15,4.5f,report);
                    Shot(preview,model,output,"far",new Vector3(0,h*0.5f,0),20,5,h*8f,report);
                }
            }finally{
                preview.Cleanup();
                if(temporary){Object.DestroyImmediate(species);}
            }
            File.WriteAllText(Path.Combine(output,"report.txt"),report.ToString());
            return report.ToString();
        }

        private static void Shot(PreviewRenderUtility preview,ProceduralTreeModel model,string output,string name,Vector3 target,float azimuth,float elevation,float distance,StringBuilder report){
            Quaternion orbit=Quaternion.Euler(-elevation,azimuth,0);
            Camera camera=preview.camera;
            camera.transform.position=target+orbit*new Vector3(0,0,-distance);
            camera.transform.rotation=orbit;
            camera.farClipPlane=distance*4+100;
            var rect=new Rect(0,0,960,960);
            preview.BeginStaticPreview(rect);
            Shader.SetGlobalFloat("_ProceduralTreeTime",1f);
            preview.DrawMesh(model.Mesh,Matrix4x4.identity,model.Bark,0);
            preview.DrawMesh(model.Mesh,Matrix4x4.identity,model.Spray,1);
            preview.Render(true);
            Shader.SetGlobalFloat("_ProceduralTreeTime",0);
            Texture2D image=preview.EndStaticPreview();
            string path=Path.Combine(output,name+".png");
            File.WriteAllBytes(path,image.EncodeToPNG());
            Object.DestroyImmediate(image);
            report.Append(path).Append('\n');
        }
    }
}
