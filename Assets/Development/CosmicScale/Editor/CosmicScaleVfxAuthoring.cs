using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using Omni.Converter;
using UnityEditor;
using UnityEngine;
using UnityEngine.VFX;

namespace Omni.CosmicScale.Development{
    /// <summary>
    /// 開発用: CosmicScale の降着円盤の VFX（Assets/Omni/Demo/CosmicScale/VFX/CosmicAccretionDisk.vfx）と、粒子の見た目の
    /// フリップブック（3次元ノイズの雲を 64 枚の断面にした AccretionPuffFlipbook.png）をコードから作ります。
    /// VFX Graph の編集 API は internal なので反射で使い、型や設定名が変わったら例外で止めます（RenderingRegressionVfxFixtureAuthoring と同じ方式）。
    /// 生成物はコミットし、配布物の利用者の環境ではこの工程を実行しません。作ったあと Omni の VFX 変換（Radial 用の出力シェーダー）を生成します。
    /// 外部からは Temp/CosmicScale/vfx-request.txt に "author" を書くと実行し、結果を vfx-status.txt に書きます。
    /// </summary>
    [InitializeOnLoad]
    internal static class CosmicScaleVfxAuthoring{
        public const string Folder="Assets/Omni/Demo/CosmicScale/VFX";
        public const string VfxPath=Folder+"/CosmicAccretionDisk.vfx";
        public const string FlipbookPath=Folder+"/AccretionPuffFlipbook.png";
        private const string RequestPath="Temp/CosmicScale/vfx-request.txt";
        private const string StatusPath="Temp/CosmicScale/vfx-status.txt";
        private const int SliceSize=64,SlicesPerRow=8;
        private const uint Capacity=40000;
        private const string CustomHlslBlock="UnityEditor.VFX.Block.CustomHLSL";
        // Custom HLSL の入力 slot の名前は、関数の引数名の前に "_" が付きます。

        private const string EmptyGraphYaml=
            "%YAML 1.1\n"+
            "%TAG !u! tag:unity3d.com,2011:\n"+
            "--- !u!114 &114350483966674976\n"+
            "MonoBehaviour:\n"+
            "  m_Script: {fileID: 11500000, guid: 7d4c867f6b72b714dbb5fd1780afe208, type: 3}\n"+
            "--- !u!2058629511 &1\n"+
            "VisualEffectResource:\n"+
            "  m_Graph: {fileID: 114350483966674976}\n";

        static CosmicScaleVfxAuthoring(){EditorApplication.update+=Poll;}

        private static void Poll(){
            if(!File.Exists(RequestPath)||EditorApplication.isPlayingOrWillChangePlaymode||EditorApplication.isCompiling){return;}
            string request=File.ReadAllText(RequestPath).Trim();File.Delete(RequestPath);
            string status;
            try{status=request=="author"?Author():"error: unknown request "+request;}
            catch(Exception e){status="error: "+e;Debug.LogException(e);}
            Directory.CreateDirectory(Path.GetDirectoryName(StatusPath));
            File.WriteAllText(StatusPath,status+"\n");
        }

        public static string Author(){
            Directory.CreateDirectory(Folder);
            Texture2D flipbook=WriteFlipbook();
            WriteGraph(flipbook);
            // GenerateForAssetPaths は製品の manifest を渡した資産だけで書き直すので、ほかの資産（Oasis の VFX など）の行を戻します。
            string manifestPath=RadialVfxBackend.ManifestPath;
            VfxManifest before=File.Exists(manifestPath)?JsonUtility.FromJson<VfxManifest>(File.ReadAllText(manifestPath)):null;
            if(!RadialVfxBackend.GenerateForAssetPaths(new[]{VfxPath},out string error)){throw new InvalidOperationException("Radial VFX の生成に失敗しました: "+error);}
            MergeManifest(manifestPath,before);
            AssetDatabase.SaveAssets();
            return "ok "+VfxPath;
        }

        [Serializable] private sealed class VfxManifestEntry{public string assetPath,assetName,assetGuid,dependencyHash,generatedShaderHash;public int generatedShaderCount;}
        [Serializable] private sealed class VfxManifest{public int schemaVersion;public string unityVersion,vfxPackageVersion;public List<VfxManifestEntry> assets=new List<VfxManifestEntry>();}

        /// <summary>生成前の manifest にあった、今回生成しなかった資産の行を戻します（資産の path 順）。</summary>
        private static void MergeManifest(string manifestPath,VfxManifest before){
            if(before==null||before.assets==null){return;}
            var after=JsonUtility.FromJson<VfxManifest>(File.ReadAllText(manifestPath));
            var generated=new HashSet<string>(after.assets.Select(a=>a.assetPath));
            after.assets.AddRange(before.assets.Where(a=>!generated.Contains(a.assetPath)));
            after.assets.Sort((x,y)=>string.CompareOrdinal(x.assetPath,y.assetPath));
            File.WriteAllText(manifestPath,JsonUtility.ToJson(after,true),new UTF8Encoding(false));
            AssetDatabase.ImportAsset(manifestPath,ImportAssetOptions.ForceUpdate);
        }

        // ── フリップブック: 3次元ノイズの雲（中心ほど濃い、ゆがんだ塊）を z 方向に 64 枚へ切った断面 ──
        private static Texture2D WriteFlipbook(){
            int size=SliceSize*SlicesPerRow;
            var pixels=new Color32[size*size];
            for(int slice=0;slice<SlicesPerRow*SlicesPerRow;slice++){
                int ox=(slice%SlicesPerRow)*SliceSize,oy=(slice/SlicesPerRow)*SliceSize;
                // 断面の z は −1..1 を一周させ（最後の断面から最初へ滑らかにつながるよう円周上を進む）、時間で体積の中を通り抜けます。
                float angle=slice/(float)(SlicesPerRow*SlicesPerRow)*Mathf.PI*2f;
                float zx=Mathf.Cos(angle)*0.7f,zy=Mathf.Sin(angle)*0.7f;
                for(int y=0;y<SliceSize;y++){
                    for(int x=0;x<SliceSize;x++){
                        float px=(x+0.5f)/SliceSize*2f-1f,py=(y+0.5f)/SliceSize*2f-1f;
                        float r=Mathf.Sqrt(px*px+py*py);
                        float warp=Fbm(px*1.7f+zx,py*1.7f+zy,zx*0.6f+zy*0.4f,3);
                        float body=Mathf.Clamp01(1f-(r*(1f+0.45f*warp))/0.92f);
                        body=body*body*(3f-2f*body);
                        float detail=0.55f+0.45f*Fbm(px*4.1f+zy*2f,py*4.1f-zx*2f,zx+zy+3.1f,4);
                        float density=Mathf.Clamp01(body*detail*1.35f);
                        byte a=(byte)Mathf.RoundToInt(density*255f);
                        pixels[(oy+y)*size+ox+x]=new Color32(255,255,255,a);
                    }
                }
            }
            var texture=new Texture2D(size,size,TextureFormat.RGBA32,false,true);
            texture.SetPixels32(pixels);texture.Apply();
            File.WriteAllBytes(FlipbookPath,texture.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(texture);
            AssetDatabase.ImportAsset(FlipbookPath,ImportAssetOptions.ForceSynchronousImport|ImportAssetOptions.ForceUpdate);
            var importer=(TextureImporter)AssetImporter.GetAtPath(FlipbookPath);
            importer.textureType=TextureImporterType.Default;importer.sRGBTexture=false;importer.alphaSource=TextureImporterAlphaSource.FromInput;
            importer.alphaIsTransparency=true;importer.mipmapEnabled=true;importer.wrapMode=TextureWrapMode.Clamp;importer.filterMode=FilterMode.Bilinear;
            importer.textureCompression=TextureImporterCompression.CompressedHQ;importer.npotScale=TextureImporterNPOTScale.None;
            importer.SaveAndReimport();
            return AssetDatabase.LoadAssetAtPath<Texture2D>(FlipbookPath);
        }

        private static float Hash(int x,int y,int z){unchecked{uint h=(uint)x*0x8da6b343u^(uint)y*0xd8163841u^(uint)z*0xcb1ab31fu;h^=h>>13;h*=0x85ebca6bu;h^=h>>16;return (h&0xFFFFFF)/16777216f*2f-1f;}}
        private static float Smooth(float t)=>t*t*(3f-2f*t);
        private static float Value(float x,float y,float z){
            int ix=Mathf.FloorToInt(x),iy=Mathf.FloorToInt(y),iz=Mathf.FloorToInt(z);
            float fx=Smooth(x-ix),fy=Smooth(y-iy),fz=Smooth(z-iz);
            float L(float a,float b,float t)=>a+(b-a)*t;
            float c000=Hash(ix,iy,iz),c100=Hash(ix+1,iy,iz),c010=Hash(ix,iy+1,iz),c110=Hash(ix+1,iy+1,iz);
            float c001=Hash(ix,iy,iz+1),c101=Hash(ix+1,iy,iz+1),c011=Hash(ix,iy+1,iz+1),c111=Hash(ix+1,iy+1,iz+1);
            return L(L(L(c000,c100,fx),L(c010,c110,fx),fy),L(L(c001,c101,fx),L(c011,c111,fx),fy),fz);
        }
        private static float Fbm(float x,float y,float z,int octaves){
            float sum=0,amplitude=0.5f,norm=0;
            for(int i=0;i<octaves;i++){sum+=Value(x,y,z)*amplitude;norm+=amplitude;amplitude*=0.5f;x=x*2.03f+5.1f;y=y*2.03f+1.7f;z=z*2.03f+3.3f;}
            return sum/norm;
        }

        // ── VFX Graph ──
        // 初期化: 半径 r0（内側ほど多い）、角度 φ0、高さ y0（外側ほど厚い）を velocity に、内側へ落ちきる時間 T を mass に入れます
        // （Update の速度の積分は切るので、velocity は軌道の初期値の入れ物です）。寿命は内縁に届くまでの時間です。
        private const string InitCode=
"void CosmicDiskInit(inout VFXAttributes attributes, in float innerRadius, in float outerRadius, in float inflowTime, in float particleSize)\n"+
"{\n"+
"    float a = VFXRAND;\n"+
"    float b = VFXRAND;\n"+
"    float c = VFXRAND;\n"+
"    float d = VFXRAND;\n"+
"    float r0 = lerp(innerRadius * 1.05, outerRadius, pow(a, 0.75));\n"+
"    float thickness = 0.06 * r0 + 0.05;\n"+
"    float y0 = (b + c - 1.0) * thickness;\n"+
"    float T = inflowTime * pow(r0 / outerRadius, 1.5) * (0.7 + 0.6 * d);\n"+
"    attributes.velocity = float3(r0, VFXRAND * 6.2831853, y0);\n"+
"    attributes.mass = T;\n"+
"    attributes.lifetime = T * (1.0 - pow(saturate(innerRadius / r0), 2.5));\n"+
"    attributes.size = particleSize * (0.45 + 0.55 * r0 / outerRadius) * (0.7 + 0.6 * VFXRAND);\n"+
"    attributes.angleZ = VFXRAND * 360.0;\n"+
"    attributes.texIndex = VFXRAND * 64.0;\n"+
"}\n";

        // 出力: 経過時間から軌道上の位置（r = r0 (1 − t/T)^0.4、角度はケプラーの角速度の積分の閉じた式）、温度とドップラー効果の色、
        // 光線の表を引いた見かけの位置（image 0 = 一次像、1 = 二次像）。Radial の対数写像はこの後で Omni がかけます。
        private const string LensCode=
"void CosmicDiskLens(inout VFXAttributes attributes, in float3 observer, in VFXSampler2D lensTable, in float image, in float innerRadius, in float innerPeriod, in float temperature, in float brightness, in float opacity, in float lens)\n"+
"{\n"+
"    float r0 = attributes.velocity.x;\n"+
"    float T = max(attributes.mass, 1e-3);\n"+
"    float k = saturate(attributes.age / T);\n"+
"    float shrink = pow(1.0 - k * 0.999, 0.4);\n"+
"    float r = r0 * shrink;\n"+
"    float omega0 = 6.2831853 / max(innerPeriod, 1e-3) * pow(r0 / innerRadius, -1.5);\n"+
"    float phi = attributes.velocity.y + omega0 * T / 0.4 * (1.0 - shrink);\n"+
"    float3 s = float3(r * cos(phi), attributes.velocity.z * shrink, r * sin(phi));\n"+
"    float rs = max(length(s), 1.05);\n"+
"    float D = max(length(observer), 1.0);\n"+
"    float3 no = observer / D;\n"+
"    float3 ns = s / rs;\n"+
"    float cpsi = clamp(dot(ns, no), -1.0, 1.0);\n"+
"    float psi = acos(cpsi);\n"+
"    float target = image < 0.5 ? psi : 6.2831853 - psi;\n"+
"    float row = saturate((rs - 1.6) / (14.0 - 1.6));\n"+
"    float v = (row * 63.0 + 0.5) / 64.0;\n"+
"    float lo = 0.0;\n"+
"    float hi = 0.999;\n"+
"    float bImpact = 0.0;\n"+
"    [loop] for (int i = 0; i < 16; i++)\n"+
"    {\n"+
"        float mid = (lo + hi) * 0.5;\n"+
"        float2 e = SampleTexture(lensTable, float2(mid, v), 0.0).rg;\n"+
"        float f = e.x - asin(saturate(e.y / D)) - target;\n"+
"        if (f < 0.0) lo = mid; else hi = mid;\n"+
"        bImpact = e.y;\n"+
"    }\n"+
"    float3 side = ns - cpsi * no;\n"+
"    float sideLength = length(side);\n"+
"    side = sideLength > 1e-4 ? side / sideLength : normalize(cross(no, float3(0.0, 1.0, 0.31)));\n"+
"    if (image > 0.5) side = -side;\n"+
"    float theta = asin(saturate(bImpact / D));\n"+
"    float3 dir = -no * cos(theta) + side * sin(theta);\n"+
"    float3 lensed = observer + dir * length(s - observer);\n"+
"    // lens = 0 でレンズを使わない（比較・切り分け用）。計算が数値として壊れた粒子は元の位置に置きます。\n"+
"    attributes.position = (lens > 0.5 && all(isfinite(lensed))) ? lensed : s;\n"+
"    float beta = min(sqrt(0.5 / max(r - 1.0, 0.05)), 0.95);\n"+
"    float gamma = rsqrt(1.0 - beta * beta);\n"+
"    float3 tangent = normalize(float3(-s.z, 0.0, s.x));\n"+
"    float delta = 1.0 / (gamma * (1.0 - beta * dot(tangent, normalize(observer - s))));\n"+
"    float g = delta * sqrt(saturate(1.0 - 1.0 / r));\n"+
"    float profile = pow(max(r / innerRadius, 1.0), -0.75) * pow(saturate(1.0 - sqrt(innerRadius / max(r, innerRadius))), 0.25) / 0.488;\n"+
"    float kelvin = clamp(temperature * profile * g, 1000.0, 40000.0) / 100.0;\n"+
"    float red = kelvin <= 66.0 ? 1.0 : saturate(1.29293618 * pow(kelvin - 60.0, -0.1332047592));\n"+
"    float green = kelvin <= 66.0 ? saturate(0.39008157876 * log(kelvin) - 0.63184144378) : saturate(1.12989086 * pow(kelvin - 60.0, -0.0755148492));\n"+
"    float blue = kelvin >= 66.0 ? 1.0 : (kelvin <= 19.0 ? 0.0 : saturate(0.54320678911 * log(kelvin - 10.0) - 1.19625408914));\n"+
"    float3 chroma = float3(red, green, blue);\n"+
"    chroma /= max(max(chroma.r, chroma.g), max(chroma.b, 1e-3));\n"+
"    float lifeFade = smoothstep(0.0, 0.08, k) * smoothstep(1.0, 0.85, k);\n"+
"    // 粒子は数万個が加算で重なるので、1個あたりの明るさは小さくします（光線追跡の円盤と同じくらいの明るさになる係数）。\n"+
"    attributes.color = chroma * pow(saturate(profile), 3.0) * pow(g, 4.0) * brightness * 0.045 * (image > 0.5 ? 0.6 : 1.0);\n"+
"    attributes.alpha = opacity * lifeFade;\n"+
"    attributes.texIndex = frac(attributes.texIndex / 64.0 + attributes.age * 0.05) * 64.0;\n"+
"}\n";

        private static void WriteGraph(Texture2D flipbook){
            if(!File.Exists(VfxPath)){File.WriteAllText(VfxPath,EmptyGraphYaml,new UTF8Encoding(false));}
            else{File.WriteAllText(VfxPath,EmptyGraphYaml,new UTF8Encoding(false));}
            AssetDatabase.ImportAsset(VfxPath,ImportAssetOptions.ForceSynchronousImport|ImportAssetOptions.ForceUpdate);
            object resource=Vfx.GetResourceAtPath(VfxPath);
            object graphModel=Vfx.GetOrCreateGraph(resource);
            Vfx.Invoke(graphModel,"RemoveAllChildren",true);
            var g=new GraphBuilder(graphModel);
            object rate=g.Parameter(typeof(float),"Rate",1500f,new Vector2(-900,0));
            object inner=g.Parameter(typeof(float),"InnerRadius",3f,new Vector2(-900,100));
            object outer=g.Parameter(typeof(float),"OuterRadius",8.5f,new Vector2(-900,200));
            object inflow=g.Parameter(typeof(float),"InflowTime",40f,new Vector2(-900,300));
            object size=g.Parameter(typeof(float),"ParticleSize",0.6f,new Vector2(-900,400));
            object observer=g.Parameter(typeof(Vector3),"Observer",new Vector3(0,0,-40),new Vector2(-900,500));
            object lens=g.Parameter(typeof(Texture2D),"LensTable",null,new Vector2(-900,600));
            object period=g.Parameter(typeof(float),"InnerPeriod",5f,new Vector2(-900,700));
            object temperature=g.Parameter(typeof(float),"Temperature",9000f,new Vector2(-900,800));
            object brightness=g.Parameter(typeof(float),"Brightness",1f,new Vector2(-900,900));
            object opacity=g.Parameter(typeof(float),"Opacity",1f,new Vector2(-900,1000));
            object lensSwitch=g.Parameter(typeof(float),"Lens",1f,new Vector2(-900,1100));

            object spawner=g.Context("VFXBasicSpawner",new Vector2(0,0));
            object constant=g.Block(spawner,"VFXSpawnerConstantRate");
            g.Connect(rate,g.Slot(constant,"Rate"));

            object initialize=g.Context("VFXBasicInitialize",new Vector2(0,300));
            g.Set(g.DataOf(initialize),"capacity",Capacity);
            g.SetSpace(initialize,"Local");
            g.Link(spawner,initialize);
            // 境界箱は円盤とレンズで移した像を含む ±20 Rs（自動の記録ではなく固定。視錐台の外で消えないように）。
            g.Set(g.DataOf(initialize),"boundsMode","Manual");
            g.SetValue(g.Slot(initialize,"bounds"),Vfx.Box(Vector3.zero,new Vector3(40,40,40)));
            object init=g.Block(initialize,CustomHlslBlock,("m_HLSLCode",InitCode));
            g.Connect(inner,g.Slot(init,"_innerRadius"));g.Connect(outer,g.Slot(init,"_outerRadius"));
            g.Connect(inflow,g.Slot(init,"_inflowTime"));g.Connect(size,g.Slot(init,"_particleSize"));

            object update=g.Context("VFXBasicUpdate",new Vector2(0,700));
            g.Set(update,"integration","None");
            g.Link(initialize,update);

            for(int image=0;image<2;image++){
                object output=g.Context("VFXPlanarPrimitiveOutput",new Vector2(-400+800*image,1100));
                g.Set(output,"primitiveType","Quad");
                g.Set(output,"blendMode","Additive");
                g.Set(output,"uvMode","Flipbook");
                // 透明の描画順: ブラックホールのシェーダー（2950..2954）とほかの半透明物の後（3020）に描き、影の手前の粒子が影で消されないようにします。
                g.Set(output,"sortingPriority",20);
                // 代理の位置（カメラ相対）に描くので、Radial の対数深度とは比べず常に描きます。
                g.Set(output,"zTestMode","Always");
                g.Link(update,output);
                g.SetValue(g.Slot(output,"mainTexture"),flipbook);
                g.SetValue(g.Slot(output,"flipBookSize"),Vfx.FlipBook(SlicesPerRow,SlicesPerRow));
                object lensBlock=g.Block(output,CustomHlslBlock,("m_HLSLCode",LensCode));
                g.Connect(observer,g.Slot(lensBlock,"_observer"));g.Connect(lens,g.Slot(lensBlock,"_lensTable"));
                g.SetValue(g.Slot(lensBlock,"_image"),(float)image);
                g.Connect(inner,g.Slot(lensBlock,"_innerRadius"));g.Connect(period,g.Slot(lensBlock,"_innerPeriod"));
                g.Connect(temperature,g.Slot(lensBlock,"_temperature"));g.Connect(brightness,g.Slot(lensBlock,"_brightness"));
                g.Connect(opacity,g.Slot(lensBlock,"_opacity"));g.Connect(lensSwitch,g.Slot(lensBlock,"_lens"));
                g.Block(output,"Orient",("mode","FaceCameraPlane"));
            }
            Vfx.WriteAssetWithSubAssets(resource);
            AssetDatabase.ImportAsset(VfxPath,ImportAssetOptions.ForceSynchronousImport|ImportAssetOptions.ForceUpdate);
            var asset=AssetDatabase.LoadAssetAtPath<VisualEffectAsset>(VfxPath);
            if(asset==null){throw new InvalidOperationException("VFX が取り込まれませんでした: "+VfxPath);}
            var exposed=new List<VFXExposedProperty>();asset.GetExposedProperties(exposed);
            foreach(string name in new[]{"Observer","LensTable","Opacity","InnerRadius","OuterRadius","InnerPeriod","Temperature","Brightness"}){
                if(!exposed.Any(p=>p.name==name)){throw new InvalidOperationException(VfxPath+" に公開プロパティ "+name+" がありません。");}
            }
        }

        /// <summary>VFX Graph の internal 型を反射で組み立てる薄い層です。失敗は必ず例外にします。</summary>
        private sealed class GraphBuilder{
            private readonly object m_Graph;
            public GraphBuilder(object graph){this.m_Graph=graph??throw new InvalidOperationException("VFX graph was not created.");}
            public object Context(string typeName,Vector2 position){object c=Vfx.Create(typeName);Vfx.SetPosition(c,position);Vfx.AddChild(this.m_Graph,c);return c;}
            public object Block(object context,string typeName,params (string Name,object Value)[] settings){
                object block=Vfx.Create(typeName);
                foreach((string name,object value) in settings){this.Set(block,name,value);}
                Vfx.AddChild(context,block);
                // Custom HLSL は設定を変えたあとに関数を解析し直して入力 slot を作ります。
                Vfx.Invoke(block,"ResyncSlots",true);
                return block;
            }
            public object DataOf(object context)=>Vfx.Invoke(context,"GetData");
            public void Link(object from,object to)=>Vfx.LinkContexts(from,to);
            public void Set(object model,string setting,object value)=>Vfx.SetSetting(model,setting,value);
            public void SetSpace(object context,string space)=>Vfx.SetEnumProperty(context,"space",space);
            public object Slot(object model,params string[] path)=>Vfx.FindSlot(model,path);
            public void SetValue(object slot,object value)=>Vfx.SetProperty(slot,"value",value);
            public void Connect(object parameter,object input){Vfx.LinkSlots(Vfx.Slots(parameter,"outputSlots")[0],input);Vfx.Invoke(parameter,"ValidateNodes");}
            public object Parameter(Type type,string exposedName,object value,Vector2 position){
                object parameter=Vfx.Create("VFXParameter");
                Vfx.Invoke(parameter,"Init",type);
                Vfx.AddChild(this.m_Graph,parameter);
                this.Set(parameter,"m_ExposedName",exposedName);
                this.Set(parameter,"m_Exposed",true);
                if(value!=null){Vfx.SetProperty(parameter,"value",value);}
                Vfx.SetPosition(parameter,position);
                return parameter;
            }
        }

        /// <summary>VFX Graph の Editor assembly の internal API への反射呼び出し。</summary>
        private static class Vfx{
            private const BindingFlags Instance=BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic;
            private const BindingFlags Static=BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic;
            private static readonly string[] s_Assemblies={"Unity.VisualEffectGraph.Editor","Unity.RenderPipelines.Universal.Editor","UnityEditor.VFXModule"};

            public static Type FindType(string simpleName){
                // 名前に "." を含むときは完全名で引きます（ブロックと演算子に同名の CustomHLSL があるため）。
                bool full=simpleName.Contains('.');
                Type[] matches=AppDomain.CurrentDomain.GetAssemblies().Where(a=>s_Assemblies.Contains(a.GetName().Name)).SelectMany(SafeTypes).Where(t=>full?t.FullName==simpleName:t.Name==simpleName).ToArray();
                if(matches.Length!=1){throw new InvalidOperationException($"Expected exactly one VFX type named {simpleName}, found {matches.Length}.");}
                return matches[0];
            }
            private static IEnumerable<Type> SafeTypes(Assembly assembly){try{return assembly.GetTypes();}catch(ReflectionTypeLoadException e){return e.Types.Where(t=>t!=null);}}
            public static object FlipBook(int x,int y){
                object value=Activator.CreateInstance(FindType("UnityEditor.VFX.FlipBook"));
                SetFieldValue(value,"x",x);SetFieldValue(value,"y",y);return value;
            }
            public static object Box(Vector3 center,Vector3 size){
                object value=Activator.CreateInstance(FindType("UnityEditor.VFX.AABox"));
                SetFieldValue(value,"center",center);SetFieldValue(value,"size",size);return value;
            }
            private static void SetFieldValue(object target,string name,object value){
                FieldInfo field=FindField(target.GetType(),name)??throw new MissingFieldException(target.GetType().Name,name);
                field.SetValue(target,value);
            }
            public static object Create(string typeName){Type type=FindType(typeName);return typeof(ScriptableObject).IsAssignableFrom(type)?ScriptableObject.CreateInstance(type):Activator.CreateInstance(type,true);}
            public static object GetResourceAtPath(string path){
                object resource=FindType("VisualEffectResource").GetMethod("GetResourceAtPath",Static,null,new[]{typeof(string)},null)?.Invoke(null,new object[]{path});
                return resource??throw new InvalidOperationException("VisualEffectResource was not found: "+path);
            }
            public static object GetOrCreateGraph(object resource){
                Type extensions=FindType("VisualEffectResourceExtensions");
                object graph=extensions.GetMethod("GetGraph",Static)?.Invoke(null,new[]{resource});
                return graph??extensions.GetMethod("CreateGraph",Static)?.Invoke(null,new[]{resource});
            }
            public static void WriteAssetWithSubAssets(object resource){
                MethodInfo write=FindType("VisualEffectResourceExtensions").GetMethod("WriteAssetWithSubAssets",Static)??throw new MissingMethodException("VisualEffectResourceExtensions.WriteAssetWithSubAssets");
                write.Invoke(null,new[]{resource});
            }
            public static void AddChild(object parent,object child)=>FindMethod(parent.GetType(),"AddChild",3).Invoke(parent,new[]{child,-1,(object)true});
            public static void LinkContexts(object from,object to){
                MethodInfo canLink=FindType("VFXContext").GetMethod("CanLink",Static)??throw new MissingMethodException("VFXContext.CanLink");
                if(!(bool)canLink.Invoke(null,new[]{from,to,0,(object)0})){throw new InvalidOperationException($"Cannot link {from.GetType().Name} to {to.GetType().Name}.");}
                FindMethod(from.GetType(),"LinkTo",3).Invoke(from,new[]{to,0,(object)0});
            }
            public static void LinkSlots(object output,object input){
                if(!(bool)FindMethod(output.GetType(),"Link",2).Invoke(output,new[]{input,(object)true})){throw new InvalidOperationException($"Cannot link slot {Name(output)} to {Name(input)}.");}
            }
            public static void SetSetting(object model,string name,object value){
                FieldInfo field=FindField(model.GetType(),name);
                object converted=value;
                if(field!=null&&field.FieldType.IsEnum&&value is string text){converted=Enum.Parse(field.FieldType,text);}
                MethodInfo setSetting=model.GetType().GetMethod("SetSettingValue",Instance,null,new[]{typeof(string),typeof(object)},null)??throw new MissingMethodException(model.GetType().Name+".SetSettingValue");
                setSetting.Invoke(model,new[]{name,converted});
            }
            public static void SetEnumProperty(object target,string name,string value){
                PropertyInfo property=FindProperty(target.GetType(),name);
                if(property==null||!property.PropertyType.IsEnum){throw new MissingMemberException(target.GetType().Name,name);}
                property.SetValue(target,Enum.Parse(property.PropertyType,value));
            }
            public static void SetProperty(object target,string name,object value){
                PropertyInfo property=FindProperty(target.GetType(),name)??throw new MissingMemberException(target.GetType().Name,name);
                property.SetValue(target,value);
            }
            public static void SetPosition(object model,Vector2 position)=>FindProperty(model.GetType(),"position")?.SetValue(model,position);
            public static object Invoke(object target,string name,params object[] arguments)=>FindMethod(target.GetType(),name,arguments.Length).Invoke(target,arguments);
            public static IList Slots(object model,string property)=>(IList)FindProperty(model.GetType(),property)?.GetValue(model)??throw new MissingMemberException(model.GetType().Name,property);
            public static object FindSlot(object model,string[] path){
                IEnumerable current=Slots(model,"inputSlots");object slot=null;
                foreach(string segment in path){
                    slot=current.Cast<object>().FirstOrDefault(c=>Name(c)==segment);
                    if(slot==null){throw new InvalidOperationException($"{model.GetType().Name} has no slot {string.Join("/",path)} (available: {string.Join(", ",current.Cast<object>().Select(Name))}).");}
                    current=(IEnumerable)FindProperty(slot.GetType(),"children")?.GetValue(slot)??Array.Empty<object>();
                }
                return slot;
            }
            private static string Name(object slot)=>FindProperty(slot.GetType(),"name")?.GetValue(slot) as string??"<unnamed>";
            private static MethodInfo FindMethod(Type type,string name,int count){
                for(Type t=type;t!=null;t=t.BaseType){MethodInfo m=t.GetMethods(Instance|BindingFlags.DeclaredOnly).FirstOrDefault(c=>c.Name==name&&c.GetParameters().Length==count);if(m!=null){return m;}}
                throw new MissingMethodException(type.Name,name);
            }
            private static PropertyInfo FindProperty(Type type,string name){for(Type t=type;t!=null;t=t.BaseType){PropertyInfo p=t.GetProperty(name,Instance|BindingFlags.DeclaredOnly);if(p!=null){return p;}}return null;}
            private static FieldInfo FindField(Type type,string name){for(Type t=type;t!=null;t=t.BaseType){FieldInfo f=t.GetField(name,Instance|BindingFlags.DeclaredOnly);if(f!=null){return f;}}return null;}
        }
    }
}
