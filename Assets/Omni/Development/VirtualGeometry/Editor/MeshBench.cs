using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Unity.Profiling;
using UnityEngine.Rendering;
using VirtualizedGeometry;
using VirtualizedGeometry.Editor;

namespace VirtualGeometry.Omni.Editor{
    /// <summary>
    /// R0 計測台。手続きで作る高密度メッシュ(<see cref="MeshBenchGeometry"/>)を VG(ビルド済みメッシュの経路)で描き、
    /// 描かれていること(画素数)と、フレーム時間・VG の pass ごとの GPU 時間・選択された cluster と三角形の数を残す。
    /// 同じメッシュを通常の MeshRenderer で描いた基準(baseline)も同じ手順で測れる。
    /// 開発用コマンド <c>precision-check:mesh-bench-1m</c>(VG)、<c>precision-check:mesh-bench-1m-base</c>(基準)から始める(サイズは 100k、300k、1m、3m、10m)。
    /// Play の開始でドメインが再読み込みされるので、要求は SessionState に残す。結果は <c>TestResults/VirtualGeometry/MeshBench/&lt;名前&gt;/</c> の
    /// <c>result.txt</c>、<c>result.json</c>、視点ごとの PNG。Editor が前面でないとフレームが進まないので、前面にして実行する。
    /// </summary>
    public static class MeshBench{
        public const string Results="TestResults/VirtualGeometry/MeshBench";
        public const string ScenePath=PrecisionSceneKit.Root+"/MeshBench.unity";
        private const string RequestKey="MeshBench.Request";
        private const double TimeoutSeconds=1800;
        private const int MeasureFrames=200;

        private static IEnumerator routine;
        private static string name;
        private static double started;
        private static StringBuilder report;
        private static string directory;
        private static bool failed;
        private static CancellationTokenSource cancellation;
        private static readonly List<string> viewJson=new List<string>();
        // CPU 側の内訳(ms)。VG の C# の区間の ProfilerMarker を、1 フレームごとの合計で読む。
        private static readonly string[] CpuMarkers={"VG.Update","VG.Streaming.Tick","VG.Streaming.PageTableUpload","VG.Feedback.Receive","VG.OnCameraPreCull","VG.RecordRenderGraph"};
        private static int savedVSync;
        private static int savedTargetFrameRate;

        /// <summary>要求(例: "mesh-bench-1m"、"mesh-bench-1m-base")の解析。三角形数と基準か。</summary>
        public static bool TryParse(string request,out int triangles,out bool baseline){
            triangles=0;baseline=false;
            request=(request??string.Empty).Trim().ToLowerInvariant();
            if(!request.StartsWith("mesh-bench-",StringComparison.Ordinal)){return false;}
            string rest=request.Substring("mesh-bench-".Length);
            rest=System.Text.RegularExpressions.Regex.Replace(rest,"-grid[0-9]+$",string.Empty);
            rest=System.Text.RegularExpressions.Regex.Replace(rest,"-pool[0-9]+$",string.Empty);
            rest=System.Text.RegularExpressions.Regex.Replace(rest,"-fan[0-9]+$",string.Empty);
            rest=System.Text.RegularExpressions.Regex.Replace(rest,"-rep[0-9]+$",string.Empty);
            rest=System.Text.RegularExpressions.Regex.Replace(rest,"-px[0-9]+$",string.Empty);
            rest=System.Text.RegularExpressions.Regex.Replace(rest,"-swbox[0-9]+$",string.Empty);
            if(rest.EndsWith("-noprune",StringComparison.Ordinal)){rest=rest.Substring(0,rest.Length-"-noprune".Length);}
            if(rest.EndsWith("-nodelta",StringComparison.Ordinal)){rest=rest.Substring(0,rest.Length-"-nodelta".Length);}
            if(rest.EndsWith("-fixedpool",StringComparison.Ordinal)){rest=rest.Substring(0,rest.Length-"-fixedpool".Length);}
            if(rest.EndsWith("-uvfloat",StringComparison.Ordinal)){rest=rest.Substring(0,rest.Length-"-uvfloat".Length);}
            if(rest.EndsWith("-uvcheck",StringComparison.Ordinal)){rest=rest.Substring(0,rest.Length-"-uvcheck".Length);}
            if(rest.EndsWith("-swclear",StringComparison.Ordinal)){rest=rest.Substring(0,rest.Length-"-swclear".Length);}
            if(rest.EndsWith("-swcluster",StringComparison.Ordinal)){rest=rest.Substring(0,rest.Length-"-swcluster".Length);}
            if(rest.EndsWith("-copyall",StringComparison.Ordinal)){rest=rest.Substring(0,rest.Length-"-copyall".Length);}
            if(rest.EndsWith("-unlit",StringComparison.Ordinal)){rest=rest.Substring(0,rest.Length-"-unlit".Length);}
            if(rest.EndsWith("-hzblegacy",StringComparison.Ordinal)){rest=rest.Substring(0,rest.Length-"-hzblegacy".Length);}
            if(rest.EndsWith("-hzblegacy",StringComparison.Ordinal)){rest=rest.Substring(0,rest.Length-"-hzblegacy".Length);}
            if(rest.EndsWith("-burn",StringComparison.Ordinal)){rest=rest.Substring(0,rest.Length-"-burn".Length);}
            if(rest.EndsWith("-swresolve",StringComparison.Ordinal)){rest=rest.Substring(0,rest.Length-"-swresolve".Length);}
            if(rest.EndsWith("-swraster",StringComparison.Ordinal)){rest=rest.Substring(0,rest.Length-"-swraster".Length);}
            if(rest.EndsWith("-video",StringComparison.Ordinal)){rest=rest.Substring(0,rest.Length-"-video".Length);}
            if(rest.EndsWith("-lodlog",StringComparison.Ordinal)){rest=rest.Substring(0,rest.Length-"-lodlog".Length);}
            if(rest.EndsWith("-lodcolor",StringComparison.Ordinal)){rest=rest.Substring(0,rest.Length-"-lodcolor".Length);}
            if(rest.EndsWith("-chain",StringComparison.Ordinal)){rest=rest.Substring(0,rest.Length-"-chain".Length);}
            if(rest.EndsWith("-indeph",StringComparison.Ordinal)){rest=rest.Substring(0,rest.Length-"-indeph".Length);}
            if(rest.EndsWith("-indep",StringComparison.Ordinal)){rest=rest.Substring(0,rest.Length-"-indep".Length);}
            if(rest.EndsWith("-nohyst",StringComparison.Ordinal)){rest=rest.Substring(0,rest.Length-"-nohyst".Length);}
            if(rest.EndsWith("-alllevels",StringComparison.Ordinal)){rest=rest.Substring(0,rest.Length-"-alllevels".Length);}
            if(rest.EndsWith("-notop",StringComparison.Ordinal)){rest=rest.Substring(0,rest.Length-"-notop".Length);}
            if(rest.EndsWith("-wall",StringComparison.Ordinal)){rest=rest.Substring(0,rest.Length-"-wall".Length);}
            if(rest.EndsWith("-noocc",StringComparison.Ordinal)){rest=rest.Substring(0,rest.Length-"-noocc".Length);}
            if(rest.EndsWith("-base",StringComparison.Ordinal)){baseline=true;rest=rest.Substring(0,rest.Length-"-base".Length);}
            if(rest.EndsWith("-proxyshadow",StringComparison.Ordinal)){rest=rest.Substring(0,rest.Length-"-proxyshadow".Length);}
            if(rest.EndsWith("-shadow",StringComparison.Ordinal)){rest=rest.Substring(0,rest.Length-"-shadow".Length);}
            if(rest.EndsWith("-small",StringComparison.Ordinal)){rest=rest.Substring(0,rest.Length-"-small".Length);}
            if(rest.EndsWith("-smooth",StringComparison.Ordinal)){rest=rest.Substring(0,rest.Length-"-smooth".Length);}
            switch(rest){
                case "100k":triangles=100000;return true;
                case "300k":triangles=300000;return true;
                case "1m":triangles=1000000;return true;
                case "3m":triangles=3000000;return true;
                case "10m":triangles=10000000;return true;
                default:return false;
            }
        }

        public static string Start(string request){
            request=(request??string.Empty).Trim().ToLowerInvariant();
            if(!TryParse(request,out int triangles,out _)){return "unknown mesh bench request: "+request+" (mesh-bench-100k|300k|1m|3m|10m[-smooth][-small][-shadow|-proxyshadow][-base])";}
            if(EditorApplication.isPlayingOrWillChangePlaymode){return "Play Mode 中は始められません。";}
            for(int i=0;i<UnityEngine.SceneManagement.SceneManager.sceneCount;i++){
                UnityEngine.SceneManagement.Scene loaded=UnityEngine.SceneManagement.SceneManager.GetSceneAt(i);
                if(loaded.isDirty){return "保存していない Scene があります: "+loaded.name;}
            }
            if(triangles>=10000000){Debug.LogWarning("mesh-bench-10m: 変換に約 8 GB のメモリが要ります(移植元の記録)。");}
            BuildScene();
            EditorSceneManager.OpenScene(ScenePath,OpenSceneMode.Single);
            Directory.CreateDirectory(Results+"/"+request);
            File.WriteAllText(Results+"/"+request+"/result.txt","RUNNING\n");
            SessionState.SetString(RequestKey,request);
            EditorApplication.playModeStateChanged-=OnPlayModeStateChanged;
            EditorApplication.playModeStateChanged+=OnPlayModeStateChanged;
            EditorApplication.EnterPlaymode();
            return "started "+request+"; read "+Results+"/"+request+"/result.txt (Editor を前面にしてください)";
        }

        /// <summary>計測台の Scene(camera と太陽だけ)。物体は Play の開始後に routine が作る。VG の URP 資産が当たるよう、比較デモと同じフォルダーに置く。</summary>
        public static void BuildScene(){
            ScaleComparisonPipeline.Ensure();
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
            var cameraObject=new GameObject("Mesh Bench Camera"){tag="MainCamera"};
            Camera camera=cameraObject.AddComponent<Camera>();
            camera.fieldOfView=50;camera.nearClipPlane=0.01f;camera.farClipPlane=100;
            camera.clearFlags=CameraClearFlags.SolidColor;camera.backgroundColor=new Color(0.005f,0.005f,0.012f,1);
            camera.allowHDR=false;camera.allowMSAA=false;
            cameraObject.transform.position=new Vector3(0,0,-3.2f);
            GameObject sun=PrecisionSceneKit.AddSun();
            // 太陽の光はカメラの側から物体へ向かう(カメラが向く半球を照らす)。向きが逆だと、見える半球が暗く、描かれていても判定できない。
            sun.transform.rotation=Quaternion.LookRotation(new Vector3(0.3f,-0.35f,0.88f).normalized,Vector3.up);
            RenderSettings.ambientLight=new Color(0.2f,0.2f,0.24f);
            Directory.CreateDirectory(PrecisionSceneKit.Root);
            if(!EditorSceneManager.SaveScene(UnityEngine.SceneManagement.SceneManager.GetActiveScene(),ScenePath)){
                throw new IOException("Could not save scene: "+ScenePath);
            }
        }

        private static void OnPlayModeStateChanged(PlayModeStateChange change){
            if(change==PlayModeStateChange.EnteredPlayMode){Resume();}
        }

        [InitializeOnLoadMethod]
        private static void Resume(){
            string request=SessionState.GetString(RequestKey,string.Empty);
            if(string.IsNullOrEmpty(request)||!EditorApplication.isPlayingOrWillChangePlaymode||routine!=null){return;}
            if(!TryParse(request,out int triangles,out bool baseline)){return;}
            name=request;
            directory=Results+"/"+request;
            Directory.CreateDirectory(directory);
            report=new StringBuilder();
            viewJson.Clear();
            failed=false;
            started=EditorApplication.timeSinceStartup;
            cancellation=new CancellationTokenSource();
            routine=Flatten(Run(triangles,baseline));
            EditorApplication.update+=Tick;
        }

        // `yield return` した IEnumerator を最後まで進めてから続ける(Tick は最上位の MoveNext しか呼ばないため)。
        private static IEnumerator Flatten(IEnumerator root){
            var stack=new Stack<IEnumerator>();
            stack.Push(root);
            while(stack.Count>0){
                IEnumerator top=stack.Peek();
                if(!top.MoveNext()){stack.Pop();continue;}
                if(top.Current is IEnumerator inner){stack.Push(inner);continue;}
                yield return null;
            }
        }

        private static void Tick(){
            try{
                if(EditorApplication.timeSinceStartup-started>TimeoutSeconds){throw new TimeoutException("mesh bench timeout");}
                if(!routine.MoveNext()){Finish(null);}
            }catch(Exception error){
                Finish(error);
            }
        }

        private static void Finish(Exception error){
            EditorApplication.update-=Tick;
            EditorApplication.playModeStateChanged-=OnPlayModeStateChanged;
            routine=null;
            cancellation?.Cancel();cancellation=null;
            SessionState.EraseString(RequestKey);
            QualitySettings.vSyncCount=savedVSync;Application.targetFrameRate=savedTargetFrameRate;
            VirtualGeometryDiagnostics.Enabled=false;
            if(error!=null){failed=true;Line("EXCEPTION",error.ToString().Replace("\n"," | "));}
            Line("UTC",DateTime.UtcNow.ToString("O",CultureInfo.InvariantCulture));
            Line("GPU",SystemInfo.graphicsDeviceName+" "+SystemInfo.graphicsDeviceType);
            Line("RESULT",failed?"FAILED":"PASSED");
            File.WriteAllText(directory+"/result.txt",report.ToString());
            var json=new StringBuilder();
            json.Append("{\n  \"run\": \"").Append(name).Append("\",\n  \"utc\": \"").Append(DateTime.UtcNow.ToString("O",CultureInfo.InvariantCulture))
                .Append("\",\n  \"gpu\": \"").Append(SystemInfo.graphicsDeviceName).Append(' ').Append(SystemInfo.graphicsDeviceType)
                .Append("\",\n  \"result\": \"").Append(failed?"FAILED":"PASSED").Append("\",\n  \"views\": [\n    ").Append(string.Join(",\n    ",viewJson)).Append("\n  ]\n}\n");
            File.WriteAllText(directory+"/result.json",json.ToString());
            EditorApplication.isPlaying=false;
        }

        private static void Line(string key,string value){report.Append(key).Append('=').Append(value).Append('\n');}

        private static void Check(string label,bool condition,string detail){
            Line("CHECK "+label,(condition?"ok":"FAIL")+" "+detail);
            if(!condition){failed=true;}
        }

        private static string F(double value,string format="0.000"){return double.IsNaN(value)?"null":value.ToString(format,CultureInfo.InvariantCulture);}

        private static IEnumerator WaitFrames(int frames){
            int until=Time.frameCount+frames;
            while(Time.frameCount<until){yield return null;}
        }

        private struct ViewSpec{public string Name;public float Distance;public bool HasTarget;public Vector3 Position;public Vector3 Target;}

        private static IEnumerator Run(int targetTriangles,bool baseline){
            savedVSync=QualitySettings.vSyncCount;savedTargetFrameRate=Application.targetFrameRate;
            QualitySettings.vSyncCount=0;Application.targetFrameRate=-1;
            Line("MODE",baseline?"baseline (MeshRenderer)":"virtual geometry (built mesh)");
            Line("TARGET_TRIANGLES",targetTriangles.ToString(CultureInfo.InvariantCulture));

            // "-alllevels": 削減が小さい段で打ち切らない(従来の変換との比較用)。
            VirtualGeometryBuilder.MinimumLevelReductionPercent=name.Contains("-alllevels")?100:92;
            Mesh mesh=MeshBenchGeometry.Create(targetTriangles,1,name.Contains("-smooth"));
            int triangles=MeshBenchGeometry.TriangleCount(mesh);
            Line("MESH_TRIANGLES",triangles.ToString(CultureInfo.InvariantCulture));
            Line("MESH_VERTICES",mesh.vertexCount.ToString(CultureInfo.InvariantCulture));

            var owner=new GameObject("Mesh Bench Object");
            owner.AddComponent<MeshFilter>().sharedMesh=mesh;
            var meshRenderer=owner.AddComponent<MeshRenderer>();
            bool shadows=name.Contains("-shadow")||name.Contains("-proxyshadow");
            meshRenderer.shadowCastingMode=shadows?ShadowCastingMode.On:ShadowCastingMode.Off;meshRenderer.receiveShadows=shadows;
            if(shadows){
                // 影を受ける床と、影を落とす主光源。"-proxyshadow" は VG の影を使わず、Proxy の影(以前の動作)にする。
                foreach(Light light in UnityEngine.Object.FindObjectsByType<Light>(FindObjectsSortMode.None)){
                    if(light.type==LightType.Directional){light.shadows=LightShadows.Soft;RenderSettings.sun=light;}
                }
                GameObject floor=GameObject.CreatePrimitive(PrimitiveType.Plane);
                floor.name="Mesh Bench Floor";floor.transform.position=new Vector3(0,-1.3f,0);floor.transform.localScale=new Vector3(0.8f,1,0.8f);
                UnityEngine.Object.Destroy(floor.GetComponent<Collider>());
                var floorMaterial=new Material(Shader.Find("Universal Render Pipeline/Lit")){name="Mesh Bench Floor"};
                floorMaterial.SetColor("_BaseColor",new Color(0.55f,0.6f,0.55f,1));floor.GetComponent<MeshRenderer>().sharedMaterial=floorMaterial;
            }
            // "-unlit": 画素 shader を軽い Unlit にして、描画の時間のうち画素 shader(材質)の分を除く。Nanite の VisBuffer(材質を評価しない)と比べるときの下限。
            bool unlit=name.Contains("-unlit");
            var material=new Material(Shader.Find(unlit?"Universal Render Pipeline/Unlit":"Universal Render Pipeline/Lit")){name=unlit?"Mesh Bench Unlit":"Mesh Bench Lit"};
            material.SetColor("_BaseColor",new Color(0.72f,0.7f,0.66f,1));if(!unlit){material.SetFloat("_Smoothness",0.15f);}material.SetFloat("_Cull",0);
            // "-uvcheck": 細かい市松の texture を貼り、UV の復元が正しいことを画像で見る。"-uvfloat" を足すと UV を詰めない形(float、20 byte)に固定するので、2 つの画像を比べる。
            VirtualGeometryMeasurement.ForceFloatUv=name.Contains("-uvfloat");
            // "-fixedpool": page を復号して固定幅の頂点と index の pool へ置く(既定は符号化したまま置く pool)。時間と画像の比較用。
            VirtualGeometryMeasurement.PackedGpuPool=!name.Contains("-fixedpool");
            VirtualGeometryMeasurement.NoDeltaIndex=name.Contains("-nodelta");
            VirtualGeometryMeasurement.GroupChunkPrune=!name.Contains("-noprune");
            if(name.Contains("-uvcheck")){
                var checker=new Texture2D(1024,512,TextureFormat.RGBA32,false){filterMode=FilterMode.Point,wrapMode=TextureWrapMode.Repeat,name="Mesh Bench Checker"};
                var checkerPixels=new Color32[1024*512];
                for(int y=0;y<512;y++){for(int x=0;x<1024;x++){checkerPixels[y*1024+x]=((x/8+y/8)&1)==0?new Color32(240,240,240,255):new Color32(20,60,200,255);}}
                checker.SetPixels32(checkerPixels);checker.Apply(false);
                material.SetTexture("_BaseMap",checker);material.SetColor("_BaseColor",Color.white);
            }
            meshRenderer.sharedMaterial=material;

            VirtualGeometryRenderer renderer=null;
            if(!baseline){
                // 変換は Unity の API を使わないので別 thread で進める(Editor を止めない)。入力の取り出しと asset の組み立てだけ main thread。
                var settings=new VirtualGeometryBuildSettings();
                // "-fan<N>": group が束ねる cluster の数(既定 8)。段ごとの削減率と段数の比較用。
                var fan=System.Text.RegularExpressions.Regex.Match(name,"-fan([0-9]+)");
                if(fan.Success){settings.HierarchyFanout=int.Parse(fan.Groups[1].Value);}
                VirtualGeometryMeshInput input=VirtualGeometryMeshInput.FromMesh(mesh);
                double convertStarted=EditorApplication.timeSinceStartup;
                CancellationToken token=cancellation.Token;
                // 段ごとの統計(固定した頂点の割合と三角形の削減率)を変換の thread から集める。
                var levelStats=new List<string>();
                VirtualGeometryBuilder.LevelStatsSink=statLine=>{lock(levelStats){levelStats.Add(statLine);}};
                Task<VirtualGeometryBuildOutput> convert=Task.Run(()=>VirtualGeometryBuilder.Build(input,settings,token),token);
                while(!convert.IsCompleted){yield return null;}
                if(convert.IsFaulted){throw convert.Exception.GetBaseException();}
                VirtualGeometryBuilder.LevelStatsSink=null;
                lock(levelStats){foreach(string statLine in levelStats){Line("LEVEL_STAT",statLine);}}
                double convertSeconds=EditorApplication.timeSinceStartup-convertStarted;
                VirtualGeometryBuildOutput output=convert.Result;
                double assembleStarted=EditorApplication.timeSinceStartup;
                VirtualGeometryAssetBuild.Result built=VirtualGeometryAssetBuild.Build(mesh,output,settings,string.Empty);
                Line("CONVERT_SECONDS",F(convertSeconds,"0.0"));
                // 段ごとの三角形の総数と誤差の最大値(階層が粗い段で三角形を減らせているかを見る)。
                {
                    var trianglesPerLevel=new SortedDictionary<uint,long>();var errorPerLevel=new SortedDictionary<uint,float>();
                    foreach(VirtualGeometryHierarchyNode group in output.Nodes){
                        long groupTriangles=0;
                        for(uint c=0;c<group.ClusterCount;c++){groupTriangles+=output.Clusters[group.FirstCluster+c].IndexCount/3;}
                        trianglesPerLevel.TryGetValue(group.Level,out long sum);trianglesPerLevel[group.Level]=sum+groupTriangles;
                        errorPerLevel.TryGetValue(group.Level,out float error);errorPerLevel[group.Level]=Mathf.Max(error,group.GeometricError);
                    }
                    var levels=new StringBuilder();
                    foreach(var pair in trianglesPerLevel){levels.Append(pair.Key).Append(':').Append(pair.Value).Append('/').Append(errorPerLevel[pair.Key].ToString("0.0000",CultureInfo.InvariantCulture)).Append(' ');}
                    Line("LEVEL_TRIANGLES_ERROR",levels.ToString().TrimEnd());
                }
                Line("ASSEMBLE_SECONDS",F(EditorApplication.timeSinceStartup-assembleStarted,"0.0"));
                Line("CLUSTERS",built.Asset.ClusterCount.ToString(CultureInfo.InvariantCulture));
                Line("LEAF_TRIANGLES",built.Asset.LeafTriangleCount.ToString(CultureInfo.InvariantCulture));
                Line("LEVELS",built.Asset.LevelCount.ToString(CultureInfo.InvariantCulture));
                Line("PAGES",built.Asset.StreamingPageCount.ToString(CultureInfo.InvariantCulture));
                Line("GEOMETRY_BYTES",built.Asset.GeometryBytes.ToString(CultureInfo.InvariantCulture));
                renderer=owner.AddComponent<VirtualGeometryRenderer>();
                if(!name.Contains("-small")){
                    // 既定の予算(GPU 64 MiB)では、大きなメッシュで常駐が入れ替わり続ける。選択と描画を測るため、予算を十分に大きくする。"-small" で既定の予算に戻す。
                    // "-pool<MB>": asset ごとの GPU 予算(MB)。小さくすると、品質未達で全体の上限から pool が増える方針(VirtualGeometryPagePool)を試せる。
                    var poolMatch=System.Text.RegularExpressions.Regex.Match(name,"-pool([0-9]+)");
                    long poolBudgetBytes=poolMatch.Success?long.Parse(poolMatch.Groups[1].Value)*1024*1024:1L<<30;
                    renderer.SetStreamingConfiguration(VirtualGeometryStreamingMode.Streaming,new VirtualGeometryStreamingSettings{
                        GpuGeometryBudgetBytes=poolBudgetBytes,CpuCacheBudgetBytes=1L<<30,IoConcurrency=8,TransferBytesPerFrame=64*1024*1024,RequestQueueCapacity=8192});
                }
                if(name.Contains("-proxyshadow")){renderer.UseVirtualShadows=false;}
                // "-noocc": 遮蔽カリングを切る(2 パスの遮蔽との比較用)。
                if(name.Contains("-noocc")){renderer.SetCullingSettings(true,false);}
                VirtualGeometryMeasurement.DisableTopLevelRefine=name.Contains("-notop");
                // "-swraster": 可視 index の小さい三角形をソフトウェアラスタする試作の pass を足し、GPU 時間と覆った画素を測る(R7)。
                // "-hzblegacy": HZB を従来の 1 段ずつの縮小で作る(4 段まとめる新方式との比較用)。
                // "-copyall": 可視 index のコピーを、全 cluster ぶんの group を起動する従来方式で行う(一覧 + indirect の新方式との比較用)。
                // "-rep<k>": 計測専用。kernel k(1 = RefineGroups、2 = CopyIndices、3 = ScanRows)を 10 回続けて dispatch し、増えた時間から k の時間を求める。
                // "-px<N>": LOD の許容誤差を N/10 画素にする(既定は 2 画素。-px10 = 1 画素、-px5 = 0.5 画素)。Nanite が前提にする、1 画素以下の三角形が大量にある条件を作る。
                // "-swbox<N>": ソフトウェアラスタが受け持つ三角形の大きさの上限(画素。既定 32)。
                var boxMatch=System.Text.RegularExpressions.Regex.Match(name,"-swbox([0-9]+)");
                VirtualGeometryMeasurement.SoftwareRasterMaximumBox=boxMatch.Success?int.Parse(boxMatch.Groups[1].Value):32;
                var pxMatch=System.Text.RegularExpressions.Regex.Match(name,"-px([0-9]+)");
                if(pxMatch.Success&&renderer!=null){renderer.SetLodSettings(int.Parse(pxMatch.Groups[1].Value)/10f,0.1f);}
                var repMatch=System.Text.RegularExpressions.Regex.Match(name,"-rep([0-9]+)");
                VirtualGeometryMeasurement.RepeatKernel=repMatch.Success?int.Parse(repMatch.Groups[1].Value):0;VirtualGeometryMeasurement.RepeatCount=repMatch.Success?10:1;
                VirtualGeometryMeasurement.CopyAllClusters=name.Contains("-copyall");
                VirtualGeometryMeasurement.HzbLegacy=name.Contains("-hzblegacy");
                // "-hzblegacy": HZB を従来の 1 段ずつの縮小で作る(4 段まとめる新方式との比較用)。
                VirtualGeometryMeasurement.HzbLegacy=name.Contains("-hzblegacy");
                // "-swcluster": Nanite 方式(cluster 単位の group + 64 bit atomic)のソフトウェアラスタ。"-swclear": 画素の消去だけ(消去の時間を引くため)。
                VirtualGeometryMeasurement.SoftwareRasterClusterMode=name.Contains("-swclear")?2:name.Contains("-swcluster")?1:0;
                VirtualGeometryMeasurement.SoftwareRasterEnabled=name.Contains("-swraster")||name.Contains("-swresolve")||VirtualGeometryMeasurement.SoftwareRasterClusterMode!=0;
                // "-swresolve": ラスタに加えて visibility buffer の resolve(重心座標で法線を補間して陰影を付ける)も出し、その時間を測る(R6)。
                VirtualGeometryMeasurement.SoftwareRasterResolve=name.Contains("-swresolve");
                // "-indep": group ごとに独立に細分化を判定する試作(ヒステリシスなし)。"-nohyst": 従来の方式のまま、ヒステリシスだけ 0 にする(出力が -indep と一致することの確認用)。
                // 既定は B+H(独立な判定 + ヒステリシス)。"-chain": 従来の段ごとの判定(A)。"-indep": 独立な判定でヒステリシスなし(B)。
                VirtualGeometryMeasurement.RefineModeOverride=name.Contains("-chain")?VirtualGeometryRefineMode.Chained
                    :(name.Contains("-indep")&&!name.Contains("-indeph"))?VirtualGeometryRefineMode.Independent:VirtualGeometryRefineMode.IndependentWithHysteresis;
                if(VirtualGeometryMeasurement.SoftwareRasterEnabled&&!VirtualGeometryMeasurement.SoftwareRasterAvailable){
                    Debug.LogWarning("MeshBench: the software raster prototype is compiled only with the scripting define OMNI_VG_PROTOTYPES; "+name+" measures without it.");
                }
                if(name.Contains("-nohyst")){
                    var serializedRenderer=new SerializedObject(renderer);
                    serializedRenderer.FindProperty("lodHysteresis").floatValue=0f;
                    serializedRenderer.ApplyModifiedPropertiesWithoutUndo();
                }
                renderer.SetMeshAsset(built.Asset);
            }

            Camera camera=Camera.main;Vector3 gridCenter=Vector3.zero;
            Check("camera exists",camera!=null,"");
            VirtualGeometryDiagnostics.Enabled=true;
            // "-grid<N>": 同じ asset の instance を N 個、格子に並べて 1 視点で見る(instance 数に対する CPU・GPU の増え方を測る)。
            int gridCount=1;
            {
                System.Text.RegularExpressions.Match grid=System.Text.RegularExpressions.Regex.Match(name,"-grid([0-9]+)");
                if(grid.Success){gridCount=Math.Max(1,int.Parse(grid.Groups[1].Value,CultureInfo.InvariantCulture));}
            }
            int gridSide=(int)Math.Ceiling(Math.Sqrt(gridCount));const float gridSpacing=2.4f;
            var gridRenderers=new List<VirtualGeometryRenderer>();if(renderer!=null){gridRenderers.Add(renderer);}
            if(gridCount>1&&renderer!=null){
                for(int k=1;k<gridCount;k++){
                    GameObject clone=UnityEngine.Object.Instantiate(owner);clone.name="Mesh Bench Object "+k;
                    clone.transform.position=new Vector3((k%gridSide)*gridSpacing,(k/gridSide)*gridSpacing,0);
                    gridRenderers.Add(clone.GetComponent<VirtualGeometryRenderer>());
                }
                float half=gridSide*gridSpacing*0.5f;
                owner.transform.position=Vector3.zero;
                gridCenter=new Vector3(half-gridSpacing*0.5f,half-gridSpacing*0.5f,0);
            }
            var views=new List<ViewSpec>{new ViewSpec{Name="far",Distance=3.2f},new ViewSpec{Name="mid",Distance=1.6f}};
            if(gridCount>1){
                float half=gridSide*gridSpacing*0.5f;
                views=new List<ViewSpec>{new ViewSpec{Name="far",HasTarget=true,Position=new Vector3(gridCenter.x,gridCenter.y,-(half/Mathf.Tan(25f*Mathf.Deg2Rad))*1.15f-2f),Target=gridCenter,Distance=half*2}};
            }
            // 壁の確認では near を使わない(カメラが物体の表面から 0.25 しか離れておらず、表面より手前に壁を置けない)。
            if(!name.Contains("-wall")){views.Add(new ViewSpec{Name="near",Distance=1.25f});}
            // 影の確認用: 光(カメラの側から奥へ)が作る床の影が見える、斜め上からの視点。
            if(shadows){views.Add(new ViewSpec{Name="shadow",Distance=6f,HasTarget=true,Position=new Vector3(4f,2.2f,-1f),Target=new Vector3(1.1f,-1.2f,2.6f)});}
            yield return WaitFrames(30);
            var recorders=new ProfilerRecorder[CpuMarkers.Length];
            for(int i=0;i<CpuMarkers.Length;i++){recorders[i]=ProfilerRecorder.StartNew(ProfilerCategory.Scripts,CpuMarkers[i]);}
            // "-wall": カメラのすぐ前に不透明な壁を置く(VG ではない遮蔽物。後ろの cluster が描かれないことを見る)。
            GameObject wall=null;bool wallMode=name.Contains("-wall");
            if(wallMode){
                wall=GameObject.CreatePrimitive(PrimitiveType.Quad);wall.name="Mesh Bench Wall";UnityEngine.Object.Destroy(wall.GetComponent<Collider>());
                var wallMaterial=new Material(Shader.Find("Universal Render Pipeline/Unlit")){name="Mesh Bench Wall"};wallMaterial.SetColor("_BaseColor",new Color(0.2f,0.5f,0.9f,1));
                wall.GetComponent<MeshRenderer>().sharedMaterial=wallMaterial;wall.transform.localScale=new Vector3(40,40,1);
            }
            // "-video": 計測の代わりに、決まったカメラの経路を録画する(階層選択の方式の見比べ用。名前の最後に付ける)。
            if(name.EndsWith("-video",StringComparison.Ordinal)){
                yield return MeshVideo.Record(name,camera,renderer,Line);
                views.Clear();
            }
            foreach(ViewSpec view in views){
                if(view.HasTarget){camera.transform.position=view.Position;camera.transform.LookAt(view.Target);}
                else{camera.transform.position=new Vector3(0,0,-view.Distance);camera.transform.rotation=Quaternion.identity;}
                if(wall!=null){wall.transform.position=camera.transform.position+camera.transform.forward*0.4f;wall.transform.rotation=camera.transform.rotation;}
                // 準備ができる(root が常駐し、streaming の要求が空になる)まで待つ。
                int quiet=0;double waitUntil=EditorApplication.timeSinceStartup+90;
                while(quiet<30&&EditorApplication.timeSinceStartup<waitUntil){
                    bool idle=true;
                    if(renderer!=null){
                        VirtualGeometryStreamingStatistics streaming=renderer.StreamingStatistics;
                        idle=renderer.IsStreamingRootReady&&(streaming==null||streaming.Queued+streaming.Loading+streaming.Uploading==0);
                    }
                    quiet=idle?quiet+1:0;
                    yield return null;
                }
                Check(view.Name+": settled",quiet>=30,"quietFrames="+quiet);
                yield return WaitFrames(10);

                // 描かれていることの証拠(背景だけの画像を合格にしない)。
                Texture2D image=PrecisionCapture.Capture(camera,640,360);
                Color32[] pixels=image.GetPixels32();
                PrecisionSceneChecks.ImageCounts counts=PrecisionSceneChecks.Count(pixels);
                // 背景(0.005、0.005、0.012)は max が 3 以下。それより明るい画素を「物体が描かれている」とみなす。
                int objectPixels=0;
                foreach(Color32 pixel in pixels){if(Math.Max(pixel.r,Math.Max(pixel.g,pixel.b))>12){objectPixels++;}}
                File.WriteAllBytes(directory+"/"+view.Name+".png",image.EncodeToPNG());
                UnityEngine.Object.DestroyImmediate(image);
                if(!wallMode){Check(view.Name+": the object is drawn",objectPixels>counts.Total/20,"nonBackgroundPixels="+objectPixels+"/"+counts.Total);}

                // 計測。
                Line("RESOLUTION "+view.Name,"gameView(timing frames)="+camera.pixelWidth+"x"+camera.pixelHeight+" capture=640x360");
                var frameMs=new List<double>(MeasureFrames);var cpuMs=new List<double>(MeasureFrames);var gpuMs=new List<double>(MeasureFrames);
                var resetMs=new List<double>(MeasureFrames);
                var cpuMarkerMs=new List<double>[CpuMarkers.Length];
                for(int i=0;i<cpuMarkerMs.Length;i++){cpuMarkerMs[i]=new List<double>(MeasureFrames);}
                var hzbMs=new List<double>(MeasureFrames);var selectMs=new List<double>(MeasureFrames);var drawMs=new List<double>(MeasureFrames);
                // "-burn": 毎フレーム GPU に一定の負荷(GpuBurn.compute)を掛け、動作周波数が低い状態へ落ちて pass の時間が 2〜9 倍揺れるのを防ぐ。
                // pass の時間は pass ごとの timestamp なので burn は含まない(gpuFrameMs は含むので、burn のときは使わない)。
                ComputeShader burnShader=name.Contains("-burn")?UnityEditor.AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/Omni/Development/VirtualGeometry/Editor/GpuBurn.compute"):null;
                GraphicsBuffer burnBuffer=burnShader!=null?new GraphicsBuffer(GraphicsBuffer.Target.Structured,1024,4):null;
                var swMs=new List<double>(MeasureFrames);
                var hzb2Ms=new List<double>(MeasureFrames);var select2Ms=new List<double>(MeasureFrames);var draw2Ms=new List<double>(MeasureFrames);
                var timings=new FrameTiming[1];
                int frames=0;
                while(frames<MeasureFrames){
                    yield return null;
                    if(burnShader!=null){burnShader.SetBuffer(0,"_BurnOut",burnBuffer);burnShader.SetInt("_BurnIterations",4000);burnShader.Dispatch(0,4096,1,1);}
                    frameMs.Add(Time.unscaledDeltaTime*1000.0);
                    FrameTimingManager.CaptureFrameTimings();
                    if(FrameTimingManager.GetLatestTimings(1,timings)>0){
                        if(timings[0].cpuFrameTime>0){cpuMs.Add(timings[0].cpuFrameTime);}
                        if(timings[0].gpuFrameTime>0){gpuMs.Add(timings[0].gpuFrameTime);}
                    }
                    AddFinite(hzbMs,VirtualGeometryDiagnostics.HzbGpuMilliseconds);
                    AddFinite(selectMs,VirtualGeometryDiagnostics.SelectGpuMilliseconds);
                    AddFinite(resetMs,VirtualGeometryDiagnostics.SelectResetGpuMilliseconds);
                    for(int i=0;i<recorders.Length;i++){if(recorders[i].Valid){cpuMarkerMs[i].Add(recorders[i].LastValue/1.0e6);}}
                    AddFinite(drawMs,VirtualGeometryDiagnostics.DrawGpuMilliseconds);
                    AddFinite(swMs,VirtualGeometryMeasurement.SoftwareRasterGpuMilliseconds);
                    if(VirtualGeometryMeasurement.SoftwareRasterEnabled&&frames==MeasureFrames-3){VirtualGeometryMeasurement.SoftwareRasterCaptureRequested=true;}
                    AddFinite(hzb2Ms,VirtualGeometryDiagnostics.HzbDeferredGpuMilliseconds);AddFinite(select2Ms,VirtualGeometryDiagnostics.SelectDeferredGpuMilliseconds);AddFinite(draw2Ms,VirtualGeometryDiagnostics.DrawDeferredGpuMilliseconds);
                    frames++;
                }
                burnBuffer?.Dispose();
                if(VirtualGeometryMeasurement.SoftwareRasterEnabled){
                    // 読み戻しが届くまで数 frame 待つ。覆った画素を白にした画像を残し、ソフトウェアラスタの結果が物体の形になっているかを見る。
                    for(int wait=0;wait<4;wait++){yield return null;}
                    uint[] swStats=VirtualGeometryMeasurement.SoftwareRasterStatistics;
                    Line("SWRASTER "+view.Name,"triangles(depth+ids passes)="+swStats[0]+" skippedLarge(per pass)="+swStats[1]+" idWrites="+swStats[2]+" coveredPixels="+VirtualGeometryMeasurement.SoftwareRasterCoveredPixels+" size="+VirtualGeometryMeasurement.SoftwareRasterWidth+"x"+VirtualGeometryMeasurement.SoftwareRasterHeight);
                    uint[] swColors=VirtualGeometryMeasurement.SoftwareRasterColors;
                    if(VirtualGeometryMeasurement.SoftwareRasterResolve&&swColors!=null&&swColors.Length==VirtualGeometryMeasurement.SoftwareRasterWidth*VirtualGeometryMeasurement.SoftwareRasterHeight){
                        var colorImage=new Texture2D(VirtualGeometryMeasurement.SoftwareRasterWidth,VirtualGeometryMeasurement.SoftwareRasterHeight,TextureFormat.RGBA32,false);
                        var colorPixels=new Color32[swColors.Length];
                        for(int i=0;i<swColors.Length;i++){uint c=swColors[i];colorPixels[i]=new Color32((byte)(c&255),(byte)((c>>8)&255),(byte)((c>>16)&255),255);}
                        colorImage.SetPixels32(colorPixels);colorImage.Apply(false);
                        File.WriteAllBytes(directory+"/"+view.Name+"_swresolve.png",colorImage.EncodeToPNG());
                        UnityEngine.Object.DestroyImmediate(colorImage);
                    }
                    uint[] swIds=VirtualGeometryMeasurement.SoftwareRasterIds;
                    if(swIds!=null&&swIds.Length==VirtualGeometryMeasurement.SoftwareRasterWidth*VirtualGeometryMeasurement.SoftwareRasterHeight){
                        var swImage=new Texture2D(VirtualGeometryMeasurement.SoftwareRasterWidth,VirtualGeometryMeasurement.SoftwareRasterHeight,TextureFormat.RGBA32,false);
                        var swPixels=new Color32[swIds.Length];
                        for(int i=0;i<swIds.Length;i++){byte v=swIds[i]==0?(byte)0:(byte)(64+(swIds[i]*2654435761u>>24)%192);swPixels[i]=new Color32(v,v,v,255);}
                        swImage.SetPixels32(swPixels);swImage.Apply(false);
                        File.WriteAllBytes(directory+"/"+view.Name+"_swraster.png",swImage.EncodeToPNG());
                        UnityEngine.Object.DestroyImmediate(swImage);
                    }
                }
                var entry=new StringBuilder();
                entry.Append("{\"view\":\"").Append(view.Name).Append("\",\"distance\":").Append(F(view.Distance,"0.00"))
                    .Append(",\"nonBackgroundPixels\":").Append(objectPixels).Append(",\"totalPixels\":").Append(counts.Total)
                    .Append(",\"frameMs\":").Append(Stats(frameMs)).Append(",\"cpuFrameMs\":").Append(Stats(cpuMs)).Append(",\"gpuFrameMs\":").Append(Stats(gpuMs))
                    .Append(",\"vgHzbGpuMs\":").Append(Stats(hzbMs)).Append(",\"vgSelectGpuMs\":").Append(Stats(selectMs)).Append(",\"vgSelectResetGpuMs\":").Append(Stats(resetMs)).Append(",\"vgDrawGpuMs\":").Append(Stats(drawMs)).Append(",\"vgSoftRasterGpuMs\":").Append(Stats(swMs))
                    .Append(",\"vgHzb2GpuMs\":").Append(Stats(hzb2Ms)).Append(",\"vgSelect2GpuMs\":").Append(Stats(select2Ms)).Append(",\"vgDraw2GpuMs\":").Append(Stats(draw2Ms));
                for(int i=0;i<CpuMarkers.Length;i++){entry.Append(",\"cpu:").Append(CpuMarkers[i]).Append("\":").Append(Stats(cpuMarkerMs[i]));}
                if(renderer!=null){
                    VirtualGeometryInstanceMetrics metrics=renderer.ReadMetricsForDiagnostics(camera);
                    entry.Append(",\"drawnTriangles\":").Append(metrics.DrawnTriangles).Append(",\"selectedClusters\":").Append(metrics.SelectedClusters)
                        .Append(",\"visibleClusters\":").Append(metrics.VisibleClusters).Append(",\"drawCalls\":").Append(metrics.DrawCalls)
                        .Append(",\"gpuGeometryBytes\":").Append(metrics.GpuGeometryBytes);
                    VirtualGeometryStreamingStatistics streamingStats=renderer.StreamingStatistics;
                    if(streamingStats!=null){
                        entry.Append(",\"streaming\":{\"resident\":").Append(streamingStats.Resident).Append(",\"queued\":").Append(streamingStats.Queued).Append(",\"loading\":").Append(streamingStats.Loading)
                            .Append(",\"uploading\":").Append(streamingStats.Uploading).Append(",\"evictions\":").Append(streamingStats.Evictions).Append(",\"requests\":").Append(streamingStats.Requests)
                            .Append(",\"qualityTargetMisses\":").Append(streamingStats.QualityTargetMisses).Append(",\"gpuResidentBytes\":").Append(streamingStats.GpuResidentBytes).Append('}');
                        Line("STREAMING "+view.Name,"resident="+streamingStats.Resident+" queued="+streamingStats.Queued+" loading="+streamingStats.Loading+" uploading="+streamingStats.Uploading+" evictions="+streamingStats.Evictions+" requests="+streamingStats.Requests+" qualityMisses="+streamingStats.QualityTargetMisses+" gpuMB="+(streamingStats.GpuResidentBytes/1048576)+" poolMB="+(streamingStats.GpuAllocatedBytes/1048576)+" poolGrows="+VirtualGeometryPagePool.Grows+" poolShrinks="+VirtualGeometryPagePool.Shrinks);
                    }
                    Line("SHADOW EXEC "+view.Name,"batches="+VirtualGeometryDiagnostics.ShadowBatchesExecuted+" draws="+VirtualGeometryDiagnostics.ShadowDrawsExecuted);
                    Line("SHADOW "+view.Name,"cascades="+VirtualGeometryDiagnostics.LastShadowCascades+" selectItems="+VirtualGeometryDiagnostics.LastShadowSelectItems+" drawItems="+VirtualGeometryDiagnostics.LastShadowDrawItems+" skip="+VirtualGeometryDiagnostics.LastShadowSkipReason+" virtualShadowActive="+renderer.VirtualShadowActiveForDiagnostics);
                    VirtualGeometryGpuSelectionSnapshot shadowSnapshot=renderer.ReadbackShadowSelectionForDiagnostics(camera);
                    if(shadowSnapshot!=null){
                        uint shadowIndices=0;for(int a=0;a+3<shadowSnapshot.Arguments.Length;a+=4){shadowIndices+=shadowSnapshot.Arguments[a];}
                        Line("SHADOW SELECTION "+view.Name,"stats="+string.Join(",",shadowSnapshot.CullingStatistics)+" shadowIndices="+shadowIndices);
                    }
                    if(wallMode){Check(view.Name+": clusters behind the wall are not drawn",metrics.DrawnTriangles<2000,"drawnTriangles="+metrics.DrawnTriangles+" selectedClusters="+metrics.SelectedClusters);}
                    else if(gridCount==1||view.Name=="near"){Check(view.Name+": clusters are selected and drawn",metrics.VisibleClusters>0&&metrics.DrawnTriangles>0,"visibleClusters="+metrics.VisibleClusters+" drawnTriangles="+metrics.DrawnTriangles);}
                    {
                        VirtualGeometryGpuSelectionSnapshot mainSnapshot=renderer.ReadbackSelectionForDiagnostics(camera);
                        // considered, frustum-culled, hzb-culled (second pass), drawn
                        Line("CULL "+view.Name,"stats="+string.Join(",",mainSnapshot.CullingStatistics));
                    }
                    if(gridRenderers.Count>1){
                        // 格子の instance を数個ずつ抜き出して、統計(考慮・Frustum・HZB・描画)と描いた三角形を見る。
                        renderer.DiagnosticBatchTotals(camera,out int drawnInstances,out long totalDrawn);
                        foreach(int k in new[]{0,1,gridRenderers.Count/2,gridRenderers.Count-1}){
                            VirtualGeometryInstanceMetrics each=gridRenderers[k].ReadMetricsForDiagnostics(camera);
                            Line("GRID "+view.Name+" #"+k,"slot="+gridRenderers[k].DiagnosticSlot(camera)+" drawnTriangles="+each.DrawnTriangles+" visibleClusters="+each.VisibleClusters+" selectedClusters="+each.SelectedClusters);
                        }
                        Line("GRID "+view.Name+" total","instances="+gridRenderers.Count+" drawnInstances="+drawnInstances+" drawnTriangles="+totalDrawn);
                        // Game View の縦横比が撮影(16:9)と違うと、端の列は視錐台の外になる。全体の半分以上が描かれていれば合格とする。
                        if(view.Name=="far"){Check("far: most grid instances are drawn",drawnInstances>=gridRenderers.Count/2,"drawnInstances="+drawnInstances+"/"+gridRenderers.Count);}
                    }
                    Line("VIEW "+view.Name,"drawnTriangles="+metrics.DrawnTriangles+" visibleClusters="+metrics.VisibleClusters+" selectedClusters="+metrics.SelectedClusters);
                }
                entry.Append('}');
                viewJson.Add(entry.ToString());
                Line("VIEW "+view.Name+" frameMs",Median(frameMs).ToString("0.000",CultureInfo.InvariantCulture)+" gpuFrameMs="+F(Median(gpuMs))+" reset="+F(Median(resetMs))+" select="+F(Median(selectMs))+" draw="+F(Median(drawMs))+" hzb="+F(Median(hzbMs))+" | second: hzb="+F(Median(hzb2Ms))+" select="+F(Median(select2Ms))+" draw="+F(Median(draw2Ms)));
            }
            foreach(ProfilerRecorder recorder in recorders){recorder.Dispose();}
            if(wall!=null){UnityEngine.Object.Destroy(wall);}
            UnityEngine.Object.Destroy(owner);
        }

        private static void AddFinite(List<double> list,double value){if(!double.IsNaN(value)&&!double.IsInfinity(value)){list.Add(value);}}

        private static double Median(List<double> values){
            if(values.Count==0){return double.NaN;}
            var sorted=new List<double>(values);sorted.Sort();
            return sorted[sorted.Count/2];
        }

        private static string Stats(List<double> values){
            if(values.Count==0){return "{\"count\":0}";}
            var sorted=new List<double>(values);sorted.Sort();
            double sum=0;foreach(double value in sorted){sum+=value;}
            return "{\"count\":"+sorted.Count+",\"p50\":"+F(sorted[sorted.Count/2])+",\"p95\":"+F(sorted[Math.Min(sorted.Count-1,(int)(sorted.Count*0.95))])+",\"mean\":"+F(sum/sorted.Count)+"}";
        }
    }
}
