using System;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Omni.PlanetSurface;
using L=Omni.Logical;
using V=UnityEngine.Vector3;

namespace Omni.EarthToMoon.Editor{
    /// <summary>既存EarthToMoonの月MeshとGUIDを保ってNASAカラーと512m相対標高試作を適用します。</summary>
    internal static class EarthToMoonSurfaceTrialBuilder{
        private const string Folder=EarthToMoonBuilder.Folder+"/SurfaceTrial";
        private const double Radius=1737400;
        private static float[] s_Heights;
        private static double s_Anchor;
        [MenuItem("Tools/Omni/Earth to Moon/Build Lunar Surface Trial")]
        public static void Build(){EarthToMoonProceduralMigration.Apply();}

        /// <summary>旧試作の履歴参照用です。通常の生成・共有経路からは呼びません。</summary>
        private static void BuildLegacy(){
            if(EditorApplication.isPlaying){throw new InvalidOperationException("再生を停止してから試作を生成してください。");}
            var director=EarthToMoonAutomation.GetDirector();var scene=director.gameObject.scene;
            if(scene.isDirty){throw new InvalidOperationException("未保存Sceneは変更しません。先に保存してください。");}
            string raw="ExternalData/EarthToMoon/NASA/Prepared/sldem-0n-0e-344x344-meters.raw";
            byte[] bytes=File.ReadAllBytes(raw);if(bytes.Length!=344*344*4){throw new InvalidOperationException("SLDEM切り出しサイズが不正です。");}
            s_Heights=new float[344*344];Buffer.BlockCopy(bytes,0,s_Heights,0,bytes.Length);s_Anchor=Elevation(0,0);
            string backup="Logs/EarthToMoon/Backups/Surface-"+DateTime.Now.ToString("yyyyMMdd-HHmmss-fff");Directory.CreateDirectory(backup);
            File.Copy(EarthToMoonBuilder.ScenePath,backup+"/EarthToMoon.unity");
            var moon=scene.GetRootGameObjects().SelectMany(g=>g.GetComponentsInChildren<Transform>(true)).Single(t=>t.name=="MoonRoot");
            var filters=moon.GetComponentsInChildren<MeshFilter>(true).Where(f=>f.sharedMesh!=null&&AssetDatabase.GetAssetPath(f.sharedMesh).StartsWith(EarthToMoonBuilder.Folder+"/Meshes/",StringComparison.Ordinal)&&(f.sharedMesh.name.StartsWith("GlobeFace_",StringComparison.Ordinal)||f.sharedMesh.name.StartsWith("SurfaceRing_",StringComparison.Ordinal)||f.sharedMesh.name.StartsWith("LandingTerrain_",StringComparison.Ordinal))).ToArray();
            foreach(var filter in filters){string path=AssetDatabase.GetAssetPath(filter.sharedMesh);if(!string.IsNullOrEmpty(path)){File.Copy(path,backup+"/"+Path.GetFileName(path));}}
            AssetDatabase.Refresh();
            var global=Texture("LrocGlobal4k",false,4096);var albedoTiles=GlobalTileArray();var landing=Texture("LandingColor",false,4096);var normal=Texture("LandingSyntheticNormal",true,4096);
            var globalMaterial=Material("LunarNasaGlobal",global,null);ConfigurePlanetTiles(globalMaterial,albedoTiles,16,8,2,1024);var localMaterial=Material("LunarSurfaceTrial",landing,normal);
            MeshRenderer localRenderer=null;double maxEdge=0;int meshCount=0;
            foreach(var filter in filters){
                var logical=filter.GetComponent<L.Transform>();if(logical==null){throw new InvalidOperationException("月MeshのLogical原点がありません。");}
                double cx=EarthToMoonMath.Read(logical.LocalPosition.X),cy=EarthToMoonMath.Read(logical.LocalPosition.Y),cz=EarthToMoonMath.Read(logical.LocalPosition.Z);
                var mesh=filter.sharedMesh;var vertices=mesh.vertices;var uv=new Vector2[vertices.Length];bool local=mesh.name.StartsWith("LandingTerrain",StringComparison.Ordinal);
                for(int i=0;i<vertices.Length;i++){
                    double x=cx+vertices[i].x,y=cy+vertices[i].y,z=cz+vertices[i].z;
                    if(local){
                        double h=TrialHeight(x,z);y=Math.Sqrt(Radius*Radius-x*x-z*z)+h;vertices[i].y=(float)(y-cy);
                        uv[i]=new Vector2((float)(x/512+0.5),(float)(z/512+0.5));
                        if(Math.Max(Math.Abs(x),Math.Abs(z))>255.99){maxEdge=Math.Max(maxEdge,Math.Abs(h-EarthToMoonMath.TerrainHeight(x,z)));}
                    }else{
                        double longitude=Math.Atan2(x,y),latitude=Math.Atan2(z,Math.Sqrt(x*x+y*y));
                        uv[i]=new Vector2((float)(longitude/(2*Math.PI)+0.5),(float)(latitude/Math.PI+0.5));
                    }
                }
                if(!local){FixLongitudeSeam(mesh,ref vertices,ref uv);}
                mesh.vertices=vertices;mesh.uv=uv;mesh.RecalculateNormals();mesh.RecalculateTangents();mesh.RecalculateBounds();EditorUtility.SetDirty(mesh);
                var renderer=filter.GetComponent<MeshRenderer>();renderer.sharedMaterial=globalMaterial;
                if(local){renderer.sharedMaterial=localMaterial;localRenderer=renderer;}meshCount++;
            }
            if(localRenderer==null||maxEdge>0.001){throw new InvalidOperationException("512m境界の接続検証に失敗しました: "+maxEdge);}
            AssetDatabase.SaveAssets();Omni.Editor.BatchRendering.RadialSceneBrgEditorIntegration.PrepareLoadedSceneSidecarsForAutomation();
            var manifest=AssetDatabase.LoadAssetAtPath<Omni.BatchRendering.RadialBrgMaterialManifest>("Assets/Omni/Generated/BRG/Editor/RadialBrgMaterialManifest.asset");
            if(manifest==null||!manifest.TryResolve(localMaterial,out var sidecar,out _)){throw new InvalidOperationException("試作面のScene BRG material参照を解決できません。");}
            var sun=scene.GetRootGameObjects().SelectMany(g=>g.GetComponentsInChildren<Light>(true)).Single(l=>l.name=="Sunlight");
            var detail=director.GetComponent<EarthToMoonSurfaceDetail>();if(detail==null){detail=director.gameObject.AddComponent<EarthToMoonSurfaceDetail>();}detail.Configure(director,localRenderer,sidecar,sun);EditorUtility.SetDirty(detail);
            var definition=AssetDatabase.LoadAssetAtPath<PlanetSurfaceDefinition>(Folder+"/MoonSurfaceDefinition.asset");
            if(definition==null){definition=ScriptableObject.CreateInstance<PlanetSurfaceDefinition>();definition.name="MoonSurfaceDefinition";AssetDatabase.CreateAsset(definition,Folder+"/MoonSurfaceDefinition.asset");}
            definition.Configure("Moon",Radius,17,6);EditorUtility.SetDirty(definition);
            var globalHeight=RuntimeData("lola-5760x2880-meters","ExternalData/EarthToMoon/NASA/Prepared/lola-5760x2880-meters.raw");
            var regionalHeight=RuntimeData("sldem-0n-0e-344x344-meters","ExternalData/EarthToMoon/NASA/Prepared/sldem-0n-0e-344x344-meters.raw");
            var lunarSurface=moon.GetComponent<EarthToMoonLunarSurface>();if(lunarSurface==null){lunarSurface=moon.gameObject.AddComponent<EarthToMoonLunarSurface>();}
            lunarSurface.Configure(definition,globalMaterial,director.CameraPose,globalHeight,regionalHeight,filters.Select(f=>f.GetComponent<MeshRenderer>()).Where(r=>r!=null).ToArray());
            EditorUtility.SetDirty(lunarSurface);
            // 合成岩の足元を新しい相対標高へ追従。基地床と経路は承認済み位置を維持します。
            var cluster=scene.GetRootGameObjects().SelectMany(g=>g.GetComponentsInChildren<Transform>(true)).FirstOrDefault(t=>t.name=="MoonRocks");
            if(cluster!=null){foreach(Transform rock in cluster){if(!rock.name.StartsWith("Rock_",StringComparison.Ordinal)||!int.TryParse(rock.name.Substring(5),out int index)){continue;}var p=rock.localPosition;p.y=(float)TrialHeight(p.x,p.z)+rock.localScale.x*0.23f;rock.localPosition=p;EditorUtility.SetDirty(rock);}}
            AssetDatabase.SaveAssets();EditorSceneManager.MarkSceneDirty(scene);EditorSceneManager.SaveScene(scene);
            var report=new StringBuilder();report.AppendLine("Lunar surface trial: NASA color + relative SLDEM + synthetic normals; Gate C pending.");
            report.AppendLine("Anchor 0N 0E; measured elevation meters="+s_Anchor.ToString("R",System.Globalization.CultureInfo.InvariantCulture));
            report.AppendLine("Runtime Cube-sphere LOD uses full globe LOLA elevation and 0N/0E SLDEM; mean radius and Moon center remain unchanged.");
            report.AppendLine("NASA 16K color is split into a 16x8 Texture2DArray with 2px gutters; all patches share one material and select a slice in the shader.");
            report.AppendLine("512m patch; outer 64m blends to primitive terrain; facility region retains authored grade; these modifications are not observations.");
            report.AppendLine("Mesh assets="+meshCount+"; edge elevation error meters="+maxEdge+"; normals fade 2000m-200m; no Quixel/NAC.");
            report.AppendLine("Backup="+backup);File.WriteAllText("Logs/EarthToMoon/surface-trial-validation.txt",report.ToString());Debug.Log(report.ToString());
        }
        private static Texture2DArray GlobalTileArray(){
            const int columns=16,rows=8,size=1024,count=columns*rows;
            string source="ExternalData/EarthToMoon/NASA/Prepared/ColorTiles";
            string destination=Folder+"/Textures/Moon16kTiles";Directory.CreateDirectory(destination);
            for(int y=0;y<rows;y++){for(int x=0;x<columns;x++){
                string name=$"tile_y{y:00}_x{x:00}.png",from=source+"/"+name,to=destination+"/"+name;
                if(!File.Exists(from)){throw new InvalidOperationException("月カラータイルがありません: "+from);}
                if(!File.Exists(to)||new FileInfo(to).Length!=new FileInfo(from).Length){File.Copy(from,to,true);}
            }}
            AssetDatabase.Refresh();
            var textures=new Texture2D[count];for(int y=0;y<rows;y++){for(int x=0;x<columns;x++){
                string path=$"{destination}/tile_y{y:00}_x{x:00}.png";var importer=AssetImporter.GetAtPath(path) as TextureImporter;
                if(importer==null){throw new InvalidOperationException("タイルImporterを解決できません: "+path);}
                var standalone=importer.GetPlatformTextureSettings("Standalone");bool dirty=importer.textureType!=TextureImporterType.Default||!importer.sRGBTexture||!importer.mipmapEnabled||importer.wrapMode!=TextureWrapMode.Clamp||importer.maxTextureSize!=size||!standalone.overridden||standalone.maxTextureSize!=size||standalone.format!=TextureImporterFormat.DXT1;
                if(dirty){importer.textureType=TextureImporterType.Default;importer.sRGBTexture=true;importer.mipmapEnabled=true;importer.streamingMipmaps=false;importer.isReadable=false;importer.wrapMode=TextureWrapMode.Clamp;importer.filterMode=FilterMode.Trilinear;importer.anisoLevel=4;importer.maxTextureSize=size;importer.textureCompression=TextureImporterCompression.CompressedHQ;standalone.overridden=true;standalone.maxTextureSize=size;standalone.format=TextureImporterFormat.DXT1;standalone.compressionQuality=100;importer.SetPlatformTextureSettings(standalone);importer.SaveAndReimport();}
                textures[y*columns+x]=AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            }}
            string arrayPath=Folder+"/Textures/Moon16kTiles.asset";var existing=AssetDatabase.LoadAssetAtPath<Texture2DArray>(arrayPath);
            if(existing!=null&&existing.width==size&&existing.height==size&&existing.depth==count){return existing;}
            if(existing!=null){AssetDatabase.DeleteAsset(arrayPath);}
            Texture2D first=textures[0];var array=new Texture2DArray(size,size,count,first.format,true,false){name="Moon16kTiles",wrapMode=TextureWrapMode.Clamp,filterMode=FilterMode.Trilinear,anisoLevel=4};
            for(int slice=0;slice<count;slice++){if(textures[slice]==null||textures[slice].format!=first.format){throw new InvalidOperationException("月カラータイルの形式が一致しません。");}for(int mip=0;mip<Math.Min(textures[slice].mipmapCount,array.mipmapCount);mip++){Graphics.CopyTexture(textures[slice],0,mip,array,slice,mip);}}
            AssetDatabase.CreateAsset(array,arrayPath);AssetDatabase.SaveAssets();return array;
        }
        private static void ConfigurePlanetTiles(Material material,Texture2DArray tiles,int columns,int rows,int gutter,int size){
            material.SetTexture("_PlanetAlbedoTiles",tiles);material.SetVector("_PlanetTileLayout",new Vector4(columns,rows,gutter/(float)size,(size-gutter*2)/(float)size));material.EnableKeyword("_PLANET_ALBEDO_ARRAY");material.enableInstancing=true;EditorUtility.SetDirty(material);
        }
        private static Texture2D Texture(string name,bool normal,int maximum){
            return TextureAt(Folder+"/Textures/"+name+".png",normal,maximum,name.StartsWith("LrocGlobal",StringComparison.Ordinal));
        }
        private static Texture2D TextureAt(string path,bool normal,int maximum,bool global){
            var importer=AssetImporter.GetAtPath(path) as TextureImporter;
            if(importer==null){throw new InvalidOperationException("試作テクスチャがありません: "+path);}
            importer.textureType=TextureImporterType.Default;if(normal){importer.textureType=TextureImporterType.NormalMap;}
            importer.sRGBTexture=!normal;importer.mipmapEnabled=true;importer.streamingMipmaps=global;importer.isReadable=false;importer.maxTextureSize=maximum;importer.textureCompression=TextureImporterCompression.CompressedHQ;
            importer.wrapMode=TextureWrapMode.Clamp;if(global){importer.wrapModeU=TextureWrapMode.Repeat;}
            importer.filterMode=FilterMode.Trilinear;importer.anisoLevel=8;
            var standalone=importer.GetPlatformTextureSettings("Standalone");standalone.overridden=true;standalone.maxTextureSize=maximum;standalone.format=TextureImporterFormat.Automatic;standalone.compressionQuality=100;importer.SetPlatformTextureSettings(standalone);
            importer.SaveAndReimport();return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }
        private static TextAsset RuntimeData(string name,string source){
            if(!File.Exists(source)){throw new InvalidOperationException("NASA標高データがありません: "+source);}
            string folder=Folder+"/Data";Directory.CreateDirectory(folder);string destination=folder+"/"+name+".bytes";
            if(!File.Exists(destination)||new FileInfo(destination).Length!=new FileInfo(source).Length){File.Copy(source,destination,true);AssetDatabase.ImportAsset(destination,ImportAssetOptions.ForceUpdate);}
            var asset=AssetDatabase.LoadAssetAtPath<TextAsset>(destination);if(asset==null){throw new InvalidOperationException("標高TextAssetを読み込めません: "+destination);}return asset;
        }
        private static Material Material(string name,Texture2D color,Texture2D normal){
            string path=Folder+"/"+name+".mat";var material=AssetDatabase.LoadAssetAtPath<Material>(path);
            if(material==null){material=new Material(AssetDatabase.LoadAssetAtPath<Material>(EarthToMoonBuilder.Folder+"/Materials/Regolith.mat")){name=name};AssetDatabase.CreateAsset(material,path);}
            material.SetColor("_BaseColor",Color.white);material.SetTexture("_BaseMap",color);material.SetTexture("_BumpMap",normal);material.SetFloat("_Smoothness",0.08f);material.SetFloat("_BumpScale",1);
            material.DisableKeyword("_NORMALMAP");if(normal!=null){material.EnableKeyword("_NORMALMAP");}EditorUtility.SetDirty(material);return material;
        }
        private static double Elevation(double x,double z){
            double column=171.5+x/Radius*180/Math.PI*512,row=171.5-z/Radius*180/Math.PI*512;
            int c=(int)Math.Floor(column),r=(int)Math.Floor(row);double u=column-c,v=row-r;
            if(c<0||r<0||c>=343||r>=343){throw new InvalidOperationException("SLDEM試作範囲外です。");}
            return(s_Heights[r*344+c]*(1-u)+s_Heights[r*344+c+1]*u)*(1-v)+(s_Heights[(r+1)*344+c]*(1-u)+s_Heights[(r+1)*344+c+1]*u)*v;
        }
        private static double TrialHeight(double x,double z){
            double original=EarthToMoonMath.TerrainHeight(x,z),edge=Smooth((256-Math.Max(Math.Abs(x),Math.Abs(z)))/64);
            double facility=Smooth(Math.Max((Math.Abs(x)-45)/20,(Math.Abs(z)-30)/20));
            return original+(Elevation(x,z)-s_Anchor-original)*edge*facility;
        }
        private static double Smooth(double value){value=Math.Max(0,Math.Min(1,value));return value*value*(3-2*value);}
        private static void FixLongitudeSeam(Mesh mesh,ref V[] vertices,ref Vector2[] uv){
            // 各三角形の経度差が半周を超える場合だけ頂点を複製し、180度の補間筋を防ぎます。
            var unique=new System.Collections.Generic.Dictionary<V,int>();var positions=new System.Collections.Generic.List<V>();var coordinates=new System.Collections.Generic.List<Vector2>();var remap=new int[vertices.Length];
            for(int i=0;i<vertices.Length;i++){if(!unique.TryGetValue(vertices[i],out int mapped)){mapped=positions.Count;unique.Add(vertices[i],mapped);positions.Add(vertices[i]);coordinates.Add(uv[i]);}remap[i]=mapped;}
            var triangles=mesh.triangles;for(int i=0;i<triangles.Length;i++){triangles[i]=remap[triangles[i]];}
            vertices=positions.ToArray();uv=coordinates.ToArray();var shifted=new System.Collections.Generic.Dictionary<int,int>();
            for(int i=0;i<triangles.Length;i+=3){float lo=1,hi=0;for(int j=0;j<3;j++){float u=uv[triangles[i+j]].x;lo=Mathf.Min(lo,u);hi=Mathf.Max(hi,u);}if(hi-lo<=0.5f){continue;}
                for(int j=0;j<3;j++){int index=triangles[i+j];if(uv[index].x>=0.5f){continue;}if(!shifted.TryGetValue(index,out int replacement)){replacement=positions.Count;shifted.Add(index,replacement);positions.Add(vertices[index]);coordinates.Add(uv[index]+Vector2.right);}triangles[i+j]=replacement;}
            }
            vertices=positions.ToArray();uv=coordinates.ToArray();mesh.vertices=vertices;mesh.triangles=triangles;
        }
    }
}
