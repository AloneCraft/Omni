using Omni.Moon;
using System;
using System.Linq;
using System.Collections.Generic;
using System.Text;
using System.Globalization;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEditor.TestTools.TestRunner.Api;
using UnityEngine;
using UnityEngine.SceneManagement;
using L=Omni.Logical;

namespace Omni.EarthToMoon.Editor{
    /// <summary>
    /// EarthToMoon専用のファイル要求ブリッジ。Temp/EarthToMoon/request.txtを読み、response.txtへ結果を書きます。
    /// Tools/Invoke-EarthToMoon.ps1から使います。専用の要求・応答ファイルを使い、他の自動化と要求を奪い合いません。
    /// コマンド: build | status | validate | test | open | capture:&lt;秒&gt;:&lt;名前&gt; | shot:&lt;Sxx&gt; | play | stop | seek:&lt;秒&gt;
    /// | descent:&lt;開始&gt;:&lt;終了&gt;:&lt;刻み&gt;:&lt;名前&gt; | lunar-debug:&lt;N&gt;
    /// </summary>
    [InitializeOnLoad]
    public static class EarthToMoonAutomation{
        private const string Request="Temp/EarthToMoon/request.txt";
        private const string Response="Temp/EarthToMoon/response.txt";
        private const string CaptureFolder="Logs/EarthToMoon/Captures";
        private const string AcceptanceFolder="Logs/EarthToMoon/Acceptance";
        private static double s_Next;

        static EarthToMoonAutomation(){EditorApplication.update+=Poll;}

        private static PendingCapture s_Pending;
        private static PendingDescent s_Descent;
        /// <summary>
        /// descent:&lt;開始&gt;:&lt;終了&gt;:&lt;刻み&gt;:&lt;名前&gt;(Play中の診断専用)。月への降下を本編230秒から通常の速さで再生し、決めた本編時刻ごとに
        /// Game Viewの画面と、月面LODの状態・カメラの地表からの高さ・画面中央の画素の大きさを残します(Playerの受入のdescentと同じ手順)。
        /// Editorの低いフレームレートで利用者が見る、細分化の途中の絵を記録するためです。
        /// </summary>
        private sealed class PendingDescent{
            public double[] Times;
            public int Index;
            public string Label;
            public double Deadline;
            public int LastFrame=-1,WaitFrames,WaitingFrames,WaitMax;
            public long WaitSum;
            public readonly System.Text.StringBuilder Log=new System.Text.StringBuilder();
        }
        /// <summary>Play中の撮影要求。シーク後に表面LODが細分化されるまで実時間で待ってから描画します。</summary>
        private sealed class PendingCapture{
            public double Seconds;
            public string Label;
            public double RenderAt;
            public double Deadline;
            public string Folder=CaptureFolder;
            /// <summary>
            /// trueなら地球表面LODが落ち着くまで待ちます。落ち着いたとは、細分化の作業段階がidleになるか、
            /// 葉の数が5秒変わらない(表示パッチ数の上限MaximumVisiblePatchesに達した場合を含む)ことです。
            /// 未収束の間は遠方の粗いパッチの巨大な三角形がRadialの圧縮で手前へ張り出し、島を隠したりずらしたりするためです
            /// (観測: 固定8秒や「最深階層だけ」の判定では、島が遠くへずれた・空が暗い面で覆われた)。
            /// </summary>
            public bool WaitForSurface;
            public double ReadySince=-1;
            public int LastLeaves=-1;
            public double LeavesSince;
            public string SurfaceNote="";
            /// <summary>trueなら待ち合わせに月面LODを使います。</summary>
            public bool Moon;
        }

        /// <summary>
        /// gpu-sample:&lt;フレーム数&gt;。大気合成のパスとフレーム全体のGPU時間を、Play中の指定フレーム数で平均します(Recorderと FrameTimingManager)。
        /// 大気と雲の合成のGPU予算(DX12・1080pで1.5ms)の確認に使います。値はEditorの測定で、Playerの受入値ではありません。
        /// </summary>
        private sealed class PendingGpuSample{
            public string[] Names;
            public UnityEngine.Profiling.Recorder[] Recorders;
            public double[] Gpu;
            public double[] Cpu;
            public int Frames,Sampled,LastFrame=-1,FrameTimings;
            public double FrameGpu,FrameCpu;
        }
        private static PendingGpuSample s_GpuSample;
        private static readonly string[] GpuMarkers={"EarthToMoon Atmosphere","EarthToMoon Atmosphere Volume","EarthToMoon Atmosphere Froxel","EarthToMoon Atmosphere Copy","EarthToMoon Atmosphere LUT"};

        private static string BeginGpuSample(string text){
            if(!EditorApplication.isPlaying){throw new InvalidOperationException("gpu-sampleはPlay中だけ実行できます。");}
            int frames=int.Parse(text.Substring(11),CultureInfo.InvariantCulture);
            var sample=new PendingGpuSample{Names=GpuMarkers,Frames=Math.Max(10,frames),Sampled=-5};
            sample.Recorders=new UnityEngine.Profiling.Recorder[sample.Names.Length];
            sample.Gpu=new double[sample.Names.Length];sample.Cpu=new double[sample.Names.Length];
            for(int i=0;i<sample.Names.Length;i++){sample.Recorders[i]=UnityEngine.Profiling.Recorder.Get(sample.Names[i]);sample.Recorders[i].enabled=true;}
            s_GpuSample=sample;
            return null;
        }

        private static void PollGpuSample(){
            PendingGpuSample sample=s_GpuSample;
            try{
                if(!EditorApplication.isPlaying){throw new InvalidOperationException("GPU計測の間にPlayが終了しました。");}
                if(Time.frameCount==sample.LastFrame){return;}
                sample.LastFrame=Time.frameCount;
                // 最初の数フレームは有効化前の値なので捨てます。
                if(sample.Sampled<0){sample.Sampled++;return;}
                for(int i=0;i<sample.Names.Length;i++){
                    sample.Gpu[i]+=sample.Recorders[i].gpuElapsedNanoseconds*1e-6;
                    sample.Cpu[i]+=sample.Recorders[i].elapsedNanoseconds*1e-6;
                }
                FrameTimingManager.CaptureFrameTimings();
                var timings=new FrameTiming[1];
                if(FrameTimingManager.GetLatestTimings(1,timings)==1&&timings[0].gpuFrameTime>0){
                    sample.FrameGpu+=timings[0].gpuFrameTime;sample.FrameCpu+=timings[0].cpuFrameTime;sample.FrameTimings++;
                }
                sample.Sampled++;
                if(sample.Sampled<sample.Frames){return;}
                s_GpuSample=null;
                var result=new System.Text.StringBuilder();
                result.Append(FormattableString.Invariant($"frames={sample.Sampled} gpuRecorder={SystemInfo.supportsGpuRecorder}"));
                for(int i=0;i<sample.Names.Length;i++){
                    sample.Recorders[i].enabled=false;
                    result.Append(FormattableString.Invariant($"\n{sample.Names[i]}: gpu={sample.Gpu[i]/sample.Sampled:F3}ms cpu={sample.Cpu[i]/sample.Sampled:F3}ms valid={sample.Recorders[i].isValid}"));
                }
                if(sample.FrameTimings>0){
                    result.Append(FormattableString.Invariant($"\nframe: gpu={sample.FrameGpu/sample.FrameTimings:F2}ms cpu={sample.FrameCpu/sample.FrameTimings:F2}ms timings={sample.FrameTimings}"));
                }else{result.Append("\nframe: FrameTimingManagerの値なし");}
                File.WriteAllText(Response,"OK\n"+result);
            }catch(Exception e){
                s_GpuSample=null;
                File.WriteAllText(Response,"ERROR\n"+e);Debug.LogException(e);
            }
        }

        private static void Poll(){
            if(s_ShipLive!=null){PollShipLive();return;}
            if(s_Pending!=null){PollPendingCapture();return;}
            if(s_Descent!=null){PollDescent();return;}
            if(s_GpuSample!=null){PollGpuSample();return;}
            if(EditorApplication.timeSinceStartup<s_Next||EditorApplication.isCompiling||EditorApplication.isUpdating){return;}
            s_Next=EditorApplication.timeSinceStartup+0.3;
            if(!File.Exists(Request)){return;}
            string text=File.ReadAllText(Request).Trim();File.Delete(Request);
            try{
                if(text=="test"){RunTests();return;}
                if(text.StartsWith("capture:",StringComparison.Ordinal)&&EditorApplication.isPlaying){BeginPlayCapture(text);return;}
                if(text.StartsWith("shot:",StringComparison.Ordinal)&&EditorApplication.isPlaying){BeginShot(text.Substring(5));return;}
                if(text.StartsWith("gpu-sample:",StringComparison.Ordinal)){BeginGpuSample(text);return;}
                if(text.StartsWith("descent:",StringComparison.Ordinal)){BeginDescent(text);return;}
                string result=Execute(text);
                File.WriteAllText(Response,"OK\n"+result);
            }catch(Exception e){
                File.WriteAllText(Response,"ERROR\n"+e);Debug.LogException(e);
            }
        }

        /// <summary>1件の要求を実行し、応答本文を返します。</summary>
        internal static string Execute(string text){
            if(text=="build"){return EarthToMoonSceneBuilder.Build();}
            if(text=="rebuild-camera-bakes"){return EarthToMoonSceneBuilder.RebuildCameraBakes();}
            if(text=="apply-moon-terrain"){return EarthToMoonSceneBuilder.ApplyMoonTerrain();}
            if(text=="apply-earth-terrain"){return EarthToMoonSceneBuilder.ApplyEarthTerrain();}
            if(text.StartsWith("ship-gap:",StringComparison.Ordinal)){return ShipGap(text.Substring(9));}
            if(text.StartsWith("zfight-scan:",StringComparison.Ordinal)){return ZFightScan(text.Substring(12));}
            if(text.StartsWith("ship-gap-live:",StringComparison.Ordinal)){return BeginShipGapLive(text.Substring(14));}
            if(text.StartsWith("stage",StringComparison.Ordinal)){return Stage(text);}
            if(text=="validate"){return EarthToMoonValidation.Run();}
            if(text=="status"){return Status();}
            if(text=="play"){OpenSceneSingle();EditorApplication.isPlaying=true;return "entering play";}
            if(text=="open"){OpenSceneSingle();return "opened "+EarthToMoonSceneBuilder.ScenePath;}
            if(text.StartsWith("lunar-debug:",StringComparison.Ordinal)){
                // 月面の生成クレーターの診断表示(_E2LunarDebug)。0=通常、1=生成クレーターなし、2=段の重みの合計(赤)、3=月面座標の有効フラグ(赤)。
                float mode=float.Parse(text.Substring(12),CultureInfo.InvariantCulture);
                Shader.SetGlobalFloat("_E2LunarDebug",mode);return "lunar-debug="+mode.ToString(CultureInfo.InvariantCulture);
            }
            if(text.StartsWith("moon-sun:",StringComparison.Ordinal)){
                // 検証用: 月面の太陽高度(度)を差し替えます。moon-sun:3、moon-sun:off(既定の12度へ戻す)。Play中の本編時刻300秒以降(月面)で効きます。
                string value=text.Substring(9);
                EarthToMoonPhaseLighting.MoonSunElevationOverride=value=="off"?float.NaN:float.Parse(value,CultureInfo.InvariantCulture);
                return "moon-sun="+value;
            }
            if(text.StartsWith("atm-field:",StringComparison.Ordinal)){
                // 評価用: EarthToMoonAtmosphereのシリアライズ項目(bool・float)をPlay中に書き換えます(Sceneには保存しません)。例: atm-field:m_Clouds:0
                if(!EditorApplication.isPlaying){throw new InvalidOperationException("atm-fieldはPlay中だけ実行できます。");}
                string[] parts=text.Substring(10).Split(':');
                var so=new SerializedObject(UnityEngine.Object.FindAnyObjectByType<EarthToMoonAtmosphere>());
                SerializedProperty property=so.FindProperty(parts[0]);
                if(property==null){throw new InvalidOperationException("項目がありません: "+parts[0]);}
                if(property.propertyType==SerializedPropertyType.Boolean){property.boolValue=parts[1]=="1";}
                else if(property.propertyType==SerializedPropertyType.Float){property.floatValue=float.Parse(parts[1],CultureInfo.InvariantCulture);}
                else{throw new InvalidOperationException(parts[0]+"はbool・float以外です。");}
                so.ApplyModifiedPropertiesWithoutUndo();return parts[0]+"="+parts[1];
            }
            if(text.StartsWith("atm-debug:",StringComparison.Ordinal)){
                float mode=float.Parse(text.Substring(10),CultureInfo.InvariantCulture);
                Shader.SetGlobalFloat("_AtmDebug",mode);return "atm-debug="+mode.ToString(CultureInfo.InvariantCulture);
            }
            if(text=="stop"){EditorApplication.isPlaying=false;return "exiting play";}
            if(text.StartsWith("seek:",StringComparison.Ordinal)){
                double seconds=double.Parse(text.Substring(5),CultureInfo.InvariantCulture);
                FindDirector().Seek(seconds);return "time="+seconds.ToString("R",CultureInfo.InvariantCulture);
            }
            if(text.StartsWith("capture:",StringComparison.Ordinal)){return Capture(text);}
            if(text.StartsWith("fallback-active:",StringComparison.Ordinal)){return SetFallbackActive(text.Substring(16)=="1");}
            if(text.StartsWith("active:",StringComparison.Ordinal)){
                // 診断専用: 名前の GameObject(最初に見つかったもの)の表示を切り替えます。何が描かれているかの切り分けに使います。
                if(!EditorApplication.isPlaying){throw new InvalidOperationException("activeはPlay中の診断専用です。");}
                string[] parts=text.Substring(7).Split(':');
                GameObject target=null;
                foreach(var root in UnityEngine.SceneManagement.SceneManager.GetActiveScene().GetRootGameObjects()){
                    foreach(var t in root.GetComponentsInChildren<Transform>(true)){if(t.name==parts[0]){target=t.gameObject;break;}}
                    if(target!=null){break;}
                }
                if(target==null){throw new ArgumentException("GameObjectが見つかりません: "+parts[0]);}
                target.SetActive(parts[1]=="1");
                return "active "+target.name+"="+target.activeSelf;
            }
            if(text.StartsWith("tether-max:",StringComparison.Ordinal)){
                // 診断専用: テザーの各区間の長さ(Logical の LocalScale.y)を、指定の長さ(m)以下へ縮めます(区間の中心は変えない)。
                // 長い三角形が前後関係を崩すかの切り分けに使います。元に戻すには Play をやり直します。
                if(!EditorApplication.isPlaying){throw new InvalidOperationException("tether-maxはPlay中の診断専用です。");}
                double max=double.Parse(text.Substring(11),CultureInfo.InvariantCulture);int count=0;
                foreach(var pose in UnityEngine.Object.FindObjectsByType<Omni.Logical.Transform>()){
                    if(pose.name!="Visual"||pose.transform.parent==null||pose.transform.parent.parent==null||!pose.transform.parent.parent.name.EndsWith("Tether",StringComparison.Ordinal)){continue;}
                    double length=EarthToMoonMath.Read(pose.LocalScale.Y);
                    if(length<=max){continue;}
                    pose.LocalScale=EarthToMoonMath.Local(1,max,1);pose.SyncUnityTransform();count++;
                }
                return "tether-max="+max.ToString(CultureInfo.InvariantCulture)+" changed="+count;
            }
            if(text.StartsWith("tether-tess:",StringComparison.Ordinal)){
                // 診断専用: カメラの高さを含むテザーの区間の Mesh を、長さ方向に N 個へ割った Mesh に替えます(区間の倍率と位置は変えない)。
                // 前後関係の崩れが「長い三角形」によるものか「大きな倍率の計算」によるものかの切り分けに使います。
                if(!EditorApplication.isPlaying){throw new InvalidOperationException("tether-tessはPlay中の診断専用です。");}
                int slices=int.Parse(text.Substring(12),CultureInfo.InvariantCulture);
                var director=FindDirector();var report=new System.Text.StringBuilder();
                foreach(string rootName in new[]{"MoonTether","EarthTether"}){
                    var root=GameObject.Find(rootName);if(root==null){continue;}
                    if(!EarthToMoonMath.TryToLocal(director.CameraPose.LocalPosition,root.GetComponent<Omni.Logical.Transform>(),out double cx,out double cy,out double cz)){continue;}
                    foreach(Transform segment in root.transform){
                        var segPose=segment.GetComponent<Omni.Logical.Transform>();var visual=segment.Find("Visual");
                        if(segPose==null||visual==null){continue;}
                        double mid=EarthToMoonMath.Read(segPose.LocalPosition.Y),length=EarthToMoonMath.Read(visual.GetComponent<Omni.Logical.Transform>().LocalScale.Y);
                        if(cy<mid-length/2||cy>mid+length/2){continue;}
                        var filter=visual.GetComponent<MeshFilter>();Mesh unit=filter.sharedMesh;
                        Vector3[] vertices=unit.vertices,normals=unit.normals;Vector4[] tangents=unit.tangents;Vector2[] uv=unit.uv;
                        int n=vertices.Length;
                        var v=new Vector3[n*slices];var nr=new Vector3[n*slices];var tg=new Vector4[n*slices];var u=new Vector2[n*slices];
                        for(int k=0;k<slices;k++){for(int i=0;i<n;i++){
                            Vector3 q=vertices[i];q.y=(q.y+k-(slices-1)*0.5f)/slices;
                            v[k*n+i]=q;nr[k*n+i]=normals[i];if(tangents.Length==n){tg[k*n+i]=tangents[i];}if(uv.Length==n){u[k*n+i]=uv[i];}
                        }}
                        var mesh=new Mesh{name="TetherUnitTess"+slices,indexFormat=UnityEngine.Rendering.IndexFormat.UInt32};
                        mesh.vertices=v;mesh.normals=nr;if(tangents.Length==n){mesh.tangents=tg;}if(uv.Length==n){mesh.uv=u;}
                        mesh.subMeshCount=unit.subMeshCount;
                        for(int sub=0;sub<unit.subMeshCount;sub++){
                            int[] t=unit.GetTriangles(sub);var all=new int[t.Length*slices];
                            for(int k=0;k<slices;k++){for(int i=0;i<t.Length;i++){all[k*t.Length+i]=t[i]+k*n;}}
                            mesh.SetTriangles(all,sub);
                        }
                        mesh.RecalculateBounds();filter.sharedMesh=mesh;
                        report.Append(' ').Append(rootName).Append('/').Append(segment.name).Append(" length=").Append(length.ToString("F0",CultureInfo.InvariantCulture)).Append(" triangle=").Append((length/slices).ToString("F0",CultureInfo.InvariantCulture)).Append(" vertices=").Append(v.Length);
                    }
                }
                return "tether-tess="+slices+report;
            }
            if(text.StartsWith("tether-shader:",StringComparison.Ordinal)){
                // 診断専用: テザーの材質(元の材質。駅の構造物と共有)の Shader を、検証用の交点方式(Hidden/OmniVerification/FacePlaneLit)へ
                // 替える(1)・ディスクから読み直して元へ戻す(0)。Play の外で替えると、Play の準備で BRG の生成器が交点方式の BRG 用の版を作る
                // (BRG 用の生成材質だけを Play 中に替えると、BRG は古い生成物とみなして描画を止める)。替えた材質は保存しない。
                if(EditorApplication.isPlayingOrWillChangePlaymode){throw new InvalidOperationException("tether-shaderはPlayの外で使います(Playの準備でBRGの版を作るため)。");}
                bool face=text.Substring(14)=="1";
                Shader faceShader=Shader.Find("Hidden/OmniVerification/FacePlaneLit");
                if(face&&faceShader==null){throw new InvalidOperationException("検証用の Hidden/OmniVerification/FacePlaneLit が見つかりません。");}
                var report=new System.Text.StringBuilder();var seen=new System.Collections.Generic.HashSet<Material>();
                // 戻すときは、交点方式になっている EarthToMoon の材質をすべて対象にする(テザーが見つからない Scene でも戻せる)。
                var targets=new System.Collections.Generic.List<Material>();
                if(face){
                    foreach(var root in new[]{GameObject.Find("MoonTether"),GameObject.Find("EarthTether")}){
                        if(root==null){continue;}
                        foreach(var renderer in root.GetComponentsInChildren<MeshRenderer>(true)){targets.AddRange(renderer.sharedMaterials);}
                    }
                }else{
                    foreach(string guid in AssetDatabase.FindAssets("t:Material",new[]{"Assets/Omni/Demos/EarthToMoon/Materials"})){
                        var material=AssetDatabase.LoadAssetAtPath<Material>(AssetDatabase.GUIDToAssetPath(guid));
                        if(material!=null&&material.shader!=null&&material.shader.name=="Hidden/OmniVerification/FacePlaneLit"){targets.Add(material);}
                    }
                }
                {
                    {
                        foreach(var source in targets){
                            if(source==null||!seen.Add(source)){continue;}
                            string path=AssetDatabase.GetAssetPath(source);
                            if(face){source.shader=faceShader;}
                            else{
                                // ディスクの材質ファイルに書かれた Shader(m_Shader の guid)へ戻す(読み直しの Import では、メモリ上の変更が戻らない)。
                                var match=System.Text.RegularExpressions.Regex.Match(File.ReadAllText(path),@"m_Shader: \{fileID: -?\d+, guid: ([0-9a-f]{32})");
                                Shader original=match.Success?AssetDatabase.LoadAssetAtPath<Shader>(AssetDatabase.GUIDToAssetPath(match.Groups[1].Value)):null;
                                if(original==null){report.Append(" unresolved:").Append(source.name);continue;}
                                source.shader=original;
                            }
                            var current=AssetDatabase.LoadAssetAtPath<Material>(path);
                            report.Append(' ').Append(current.name).Append('=').Append(current.shader.name);
                        }
                    }
                }
                return "tether-shader="+(face?1:0)+report;
            }
            if(text.StartsWith("tether-split:",StringComparison.Ordinal)){
                // 診断専用: カメラの高さを含むテザーの区間だけを、カメラの前後 5 km は指定の長さ(m)ごとに、残りは長い 2 本に分けます(見た目の範囲は同じ)。
                if(!EditorApplication.isPlaying){throw new InvalidOperationException("tether-splitはPlay中の診断専用です。");}
                string[] splitArgs=text.Substring(13).Split(',');double piece=double.Parse(splitArgs[0],CultureInfo.InvariantCulture);double window=splitArgs.Length>1?double.Parse(splitArgs[1],CultureInfo.InvariantCulture):5000;int made=0;
                var director=FindDirector();var report=new System.Text.StringBuilder();
                foreach(string rootName in new[]{"MoonTether","EarthTether"}){
                    var root=GameObject.Find(rootName);if(root==null){continue;}
                    var rootPose=root.GetComponent<Omni.Logical.Transform>();
                    if(!EarthToMoonMath.TryToLocal(director.CameraPose.LocalPosition,rootPose,out double cx,out double cy,out double cz)){continue;}
                    foreach(Transform segment in root.transform){
                        var segPose=segment.GetComponent<Omni.Logical.Transform>();var visual=segment.Find("Visual");
                        if(segPose==null||visual==null){continue;}
                        var visualPose=visual.GetComponent<Omni.Logical.Transform>();
                        double mid=EarthToMoonMath.Read(segPose.LocalPosition.Y),length=EarthToMoonMath.Read(visualPose.LocalScale.Y);
                        double low=mid-length/2,high=mid+length/2;
                        if(cy<low||cy>high||length<=piece){continue;}
                        double a=Math.Max(low,cy-window),b=Math.Min(high,cy+window);
                        var cuts=new System.Collections.Generic.List<(double from,double to)>();
                        if(a>low){cuts.Add((low,a));}
                        for(double h=a;h<b;h+=piece){cuts.Add((h,Math.Min(b,h+piece)));}
                        if(b<high){cuts.Add((b,high));}
                        foreach(var cut in cuts){
                            var copy=UnityEngine.Object.Instantiate(visual.gameObject,segment);copy.name="VisualSplit";
                            var pose=copy.GetComponent<Omni.Logical.Transform>();
                            pose.LocalPosition=EarthToMoonMath.Local(0,(cut.from+cut.to)/2-mid,0);pose.LocalScale=EarthToMoonMath.Local(1,cut.to-cut.from,1);pose.SyncUnityTransform();made++;
                        }
                        visual.gameObject.SetActive(false);
                        report.Append(' ').Append(rootName).Append('/').Append(segment.name).Append(" length=").Append(length.ToString("F0",CultureInfo.InvariantCulture)).Append(" camera=").Append((cy-mid).ToString("F0",CultureInfo.InvariantCulture)).Append(" x=").Append(cx.ToString("F1",CultureInfo.InvariantCulture)).Append(" z=").Append(cz.ToString("F1",CultureInfo.InvariantCulture));
                    }
                }
                return "tether-split="+piece.ToString(CultureInfo.InvariantCulture)+" pieces="+made+report;
            }
            if(text.StartsWith("warp:",StringComparison.Ordinal)){
                // 診断専用: Radialの写像を一時的に切り替えます(静的な値でドメインリロード時にtrueへ戻ります)。
                if(!EditorApplication.isPlaying){throw new InvalidOperationException("warpはPlay中の診断専用です。");}
                RadialGlobalRenderSystem.WarpEnabled=text.Substring(5)=="1";
                return "warp="+RadialGlobalRenderSystem.WarpEnabled;
            }
            if(text.StartsWith("brg:",StringComparison.Ordinal)){
                // 診断専用: Scene BRGと通常Rendererの描画経路を切り替えます。
                if(!EditorApplication.isPlaying){throw new InvalidOperationException("brgはPlay中の診断専用です。");}
                var mode=Omni.BatchRendering.RadialSceneBatchBackendMode.Legacy;
                if(text.Substring(4)=="1"){mode=Omni.BatchRendering.RadialSceneBatchBackendMode.BatchRendererGroup;}
                Omni.BatchRendering.RadialSceneBatchRendererService.SetMode(mode);
                return "brg="+mode;
            }
            if(text.StartsWith("lod-budget:",StringComparison.Ordinal)){
                // 診断専用: 地球の地形(VG)のCellを作る1フレームの予算(ミリ秒)を変えます。極小にすると、新しいCellの生成を止められます。
                if(!EditorApplication.isPlaying){throw new InvalidOperationException("lod-budgetはPlay中の診断専用です。");}
                var earth=UnityEngine.Object.FindAnyObjectByType<EarthToMoonEarthSurface>();
                earth.OverrideUpdateBudget(double.Parse(text.Substring(11),CultureInfo.InvariantCulture));
                return "budgetMs="+earth.UpdateBudgetMilliseconds.ToString("R",CultureInfo.InvariantCulture);
            }
            if(text.StartsWith("moon-budget:",StringComparison.Ordinal)){
                // 診断専用: 月面LODの更新予算(ミリ秒)を変えます。0で既定値へ戻します。
                if(!EditorApplication.isPlaying){throw new InvalidOperationException("moon-budgetはPlay中の診断専用です。");}
                var moon=UnityEngine.Object.FindAnyObjectByType<MoonSurface>();
                double value=double.Parse(text.Substring(12),CultureInfo.InvariantCulture);
                double? budget=null;
                if(value>0){budget=value;}
                moon.OverrideUpdateBudget(budget);
                return "moon budgetMs="+value.ToString("R",CultureInfo.InvariantCulture);
            }
            if(text.StartsWith("hide:",StringComparison.Ordinal)){
                // 診断専用: 名前が一致する物体(読み込み中の全Scene)のRendererを隠す(1)・戻す(0)。どの物体が描いているかを「隠して消えるか」で切り分けます。
                if(!EditorApplication.isPlaying){throw new InvalidOperationException("hideはPlay中の診断専用です。");}
                int split=text.LastIndexOf(':');
                string name=text.Substring(5,split-5);bool hide=text.Substring(split+1)=="1";
                var found=new System.Text.StringBuilder();int count=0;
                foreach(Renderer renderer in Resources.FindObjectsOfTypeAll<Renderer>()){
                    if(!renderer.gameObject.scene.IsValid()||renderer.name!=name){continue;}
                    renderer.enabled=!hide;count++;
                    var filter=renderer.GetComponent<MeshFilter>();
                    string mesh="none";
                    if(filter!=null&&filter.sharedMesh!=null){mesh=filter.sharedMesh.name+" indices="+filter.sharedMesh.GetIndexCount(0).ToString(CultureInfo.InvariantCulture)+" path="+AssetDatabase.GetAssetPath(filter.sharedMesh);}
                    found.Append("\n");
                    if(renderer.transform.parent!=null){found.Append(renderer.transform.parent.name).Append('/');}
                    found.Append(renderer.name).Append(" mesh=").Append(mesh);
                }
                return "hidden="+hide+" count="+count+found;
            }
            if(text.StartsWith("enable:",StringComparison.Ordinal)){
                // 診断専用: 型名が一致するBehaviour(読み込み中の全Scene)を有効(1)・無効(0)にします。全画面の合成などを層ごとに外して切り分けます。
                if(!EditorApplication.isPlaying){throw new InvalidOperationException("enableはPlay中の診断専用です。");}
                int split=text.LastIndexOf(':');
                string type=text.Substring(7,split-7);bool enable=text.Substring(split+1)=="1";int count=0;
                foreach(Behaviour behaviour in Resources.FindObjectsOfTypeAll<Behaviour>()){
                    if(!behaviour.gameObject.scene.IsValid()||behaviour.GetType().Name!=type){continue;}
                    behaviour.enabled=enable;count++;
                }
                return "type="+type+" enabled="+enable+" count="+count;
            }
            if(text.StartsWith("mesh-upload:",StringComparison.Ordinal)){
                // 診断専用: 名前が一致するRendererのメッシュを、CPU側のデータからGPUへ送り直します(GPUの頂点・索引バッファがCPUと食い違うかの切り分け用)。
                if(!EditorApplication.isPlaying){throw new InvalidOperationException("mesh-uploadはPlay中の診断専用です。");}
                string name=text.Substring(12);int count=0;
                foreach(MeshFilter filter in Resources.FindObjectsOfTypeAll<MeshFilter>()){
                    if(!filter.gameObject.scene.IsValid()||filter.name!=name||filter.sharedMesh==null){continue;}
                    Mesh mesh=filter.sharedMesh;
                    var vertices=new System.Collections.Generic.List<Vector3>();mesh.GetVertices(vertices);
                    var normals=new System.Collections.Generic.List<Vector3>();mesh.GetNormals(normals);
                    int[][] triangles=new int[mesh.subMeshCount][];
                    for(int i=0;i<mesh.subMeshCount;i++){triangles[i]=mesh.GetTriangles(i);}
                    mesh.SetVertices(vertices);mesh.SetNormals(normals);
                    for(int i=0;i<mesh.subMeshCount;i++){mesh.SetTriangles(triangles[i],i,false);}
                    mesh.UploadMeshData(false);count++;
                }
                return "uploaded "+name+" count="+count;
            }
            if(text.StartsWith("cloud-volume:",StringComparison.Ordinal)){
                // 評価用: 体積雲(実験的、既定で無効)を切り替えます。Sceneには保存しません。
                if(!EditorApplication.isPlaying){throw new InvalidOperationException("cloud-volumeはPlay中だけ実行できます。");}
                var atmosphere=UnityEngine.Object.FindAnyObjectByType<EarthToMoonAtmosphere>();
                atmosphere.CloudVolume=text.Substring(13)=="1";
                return "cloudVolume="+atmosphere.CloudVolume;
            }
            if(text=="brg-rebuild"){
                // 診断専用: Scene BRGの常駐データを作り直します。
                if(!EditorApplication.isPlaying){throw new InvalidOperationException("brg-rebuildはPlay中の診断専用です。");}
                Omni.BatchRendering.RadialSceneBatchRendererService.RequestRebuild();
                return "brg rebuild requested; generation="+Omni.BatchRendering.RadialSceneBatchRendererService.BackendGeneration;
            }
            if(text.StartsWith("grabscreen:",StringComparison.Ordinal)){
                // 診断専用: Game Viewの実際の画面を保存します(次のフレームで書き出されます)。手動描画(grab)との比較用です。
                if(!EditorApplication.isPlaying){throw new InvalidOperationException("grabscreenはPlay中の診断専用です。");}
                Directory.CreateDirectory(CaptureFolder);
                string path=Path.GetFullPath(CaptureFolder+"/"+text.Substring(11)+".png");
                ScreenCapture.CaptureScreenshot(path);
                return "capture="+path+" (written on the next frame)";
            }
            if(text.StartsWith("grab:",StringComparison.Ordinal)){
                // 診断専用: シークせず、今のMain Cameraをそのまま撮ります。
                if(!EditorApplication.isPlaying){throw new InvalidOperationException("grabはPlay中の診断専用です。");}
                string path=RenderToPng(FindDirector().RenderCamera,text.Substring(5),out RenderTexture target,out Texture2D image);
                UnityEngine.Object.DestroyImmediate(image);target.Release();UnityEngine.Object.DestroyImmediate(target);
                return "capture="+path;
            }
            if(text.StartsWith("walk",StringComparison.Ordinal)){return Walk(text);}
            if(text.StartsWith("shot:",StringComparison.Ordinal)){throw new InvalidOperationException("shotはPlay中だけ実行できます(表面LODはPlay開始時に初期化されるため)。");}
            throw new ArgumentException("Unknown EarthToMoon command: "+text);
        }

        /// <summary>
        /// EarthToMoonの実行時に確認する既存テスト(完全修飾名)。Scene許可リスト化した契約テストと、
        /// 月面の高さを組み立てるVGの部品(重ね書きの層、長い波の除去、地面の上に保つ計算)のテストです。
        /// (2026-11-12 まで並べていた PlanetSurface の SurfacePatchBuilderTests は、部品ごと消えていて 0 件で流れていた。)
        /// </summary>
        private static readonly string[] RelatedTests={"Omni.Editor.Tests.OmniProductSceneLayoutTests.ProductDemoScenesAreAllowListedAndStandardShadersStayInVerification",
            "VirtualGeometry.Omni.Tests.PlanetLayeredHeightProviderTests"};

        /// <summary>
        /// Omni.EarthToMoon.Testsの全テストと関連する既存契約テストだけをEditModeで実行し、完了時にresponse.txtへ件数と失敗を書きます。
        /// 既存のOmniOpenEditorAutomationを変更せずに、EarthToMoonの回帰だけを短時間で確認するための入口です。
        /// </summary>
        private static void RunTests(){
            var api=ScriptableObject.CreateInstance<TestRunnerApi>();
            var callbacks=new TestCallbacks(api);
            api.RegisterCallbacks(callbacks);
            api.Execute(new ExecutionSettings(
                new Filter{testMode=TestMode.EditMode,assemblyNames=new[]{"Omni.Demo.Tests"},testNames=new[]{"Omni.EarthToMoon.Tests"}},
                new Filter{testMode=TestMode.EditMode,testNames=RelatedTests}));
        }

        /// <summary>TestRunnerApiの結果を集計し、失敗テストの名前とメッセージを応答へ書きます。</summary>
        private sealed class TestCallbacks:ICallbacks{
            private readonly TestRunnerApi m_Api;
            public TestCallbacks(TestRunnerApi api){this.m_Api=api;}
            public void RunStarted(ITestAdaptor testsToRun){}
            public void RunFinished(ITestResultAdaptor result){
                var failures=new System.Text.StringBuilder();
                Collect(result,failures);
                string summary=FormattableString.Invariant($"passed={result.PassCount}; failed={result.FailCount}; skipped={result.SkipCount}; inconclusive={result.InconclusiveCount}; duration={result.Duration:0.00}s");
                string status="OK";if(result.FailCount>0||result.PassCount==0){status="ERROR";}
                Directory.CreateDirectory("Logs/EarthToMoon/Tests");
                string body=status+"\n"+summary+"\n"+failures;
                File.WriteAllText("Logs/EarthToMoon/Tests/last.txt",body);
                File.WriteAllText(Response,body);
                this.m_Api.UnregisterCallbacks(this);
                UnityEngine.Object.DestroyImmediate(this.m_Api);
            }
            public void TestStarted(ITestAdaptor test){}
            public void TestFinished(ITestResultAdaptor result){}
            private static void Collect(ITestResultAdaptor result,System.Text.StringBuilder failures){
                if(!result.HasChildren){
                    if(result.TestStatus==TestStatus.Failed){failures.AppendLine("FAIL "+result.FullName+"\n  "+result.Message);}
                    return;
                }
                foreach(var child in result.Children){Collect(child,failures);}
            }
        }

        /// <summary>Play中はそのSceneの、Edit中は一時的に開いたSceneのDemo Directorを返します。</summary>
        /// <summary>
        /// 歩行モード(P10)の受入操作です。Play中だけ使えます。
        /// walk-place:earth|moon:x:z:h は施設の局所座標(x,z、高さh)へ自由カメラを置き、局所-zを向けます。
        /// walk-start/walk-stopは歩行の開始・終了、walk-move:前:右:秒:走り(0/1)は秒数だけ移動入力を与え、walk-jumpは1回跳び、walk-stateは状態を返します。
        /// </summary>
        private static string Walk(string text){
            if(!EditorApplication.isPlaying){throw new InvalidOperationException("walk系はPlay中だけ実行できます。");}
            string[] rayParts=text.Split(':');
            if(rayParts[0]=="walk-ray"&&rayParts.Length==8){return WalkRay(rayParts);}
            EarthToMoonDirector director=FindDirector();
            var walker=director.GetComponent<EarthToMoonWalker>();
            if(walker==null){throw new InvalidOperationException("EarthToMoonWalkerがありません。buildを実行してください。");}
            string[] parts=text.Split(':');
            if(parts[0]=="walk-place"&&parts.Length==5){
                string frameName="EarthGroundFrame";
                if(parts[1]=="moon"){frameName="MoonSurfaceFrame";}
                GameObject frameObject=GameObject.Find(frameName);
                if(frameObject==null){throw new InvalidOperationException(frameName+"がありません。");}
                var frame=frameObject.GetComponent<L.Transform>();
                double x=double.Parse(parts[2],CultureInfo.InvariantCulture),z=double.Parse(parts[3],CultureInfo.InvariantCulture),h=double.Parse(parts[4],CultureInfo.InvariantCulture);
                if(!L.Quaternion.TryRotate(frame.LocalRotation,EarthToMoonMath.Local(x,h,z),out L.Vector3 offset)){throw new ArithmeticException("施設の局所座標を回転できません。");}
                walker.Stop();
                Quaternion rotation=EarthToMoonMath.UnityRotation(frame.LocalRotation)*Quaternion.LookRotation(Vector3.back,Vector3.up);
                director.PlaceFree(EarthToMoonMath.Add(frame.LocalPosition,offset),rotation);
                return "placed "+parts[1]+"; "+walker.DescribeState();
            }
            if(parts[0]=="walk-ray"&&parts.Length==8){return WalkRay(parts);}
            if(text=="walk-look"){return WalkLook(director);}
            if(text=="walk-start"){walker.TryStart();return walker.DescribeState();}
            if(text=="walk-stop"){walker.Stop();return walker.DescribeState();}
            if(text=="walk-state"){return walker.DescribeState();}
            if(text=="walk-jump"){walker.SetAutomationInput(Vector3.zero,false,true,0);return walker.DescribeState();}
            if(parts[0]=="walk-move"&&parts.Length==5){
                double forward=double.Parse(parts[1],CultureInfo.InvariantCulture),right=double.Parse(parts[2],CultureInfo.InvariantCulture),seconds=double.Parse(parts[3],CultureInfo.InvariantCulture);
                walker.SetAutomationInput(new Vector3((float)right,0,(float)forward),parts[4]=="1",false,seconds);
                return walker.DescribeState();
            }
            throw new ArgumentException("Unknown walk command: "+text);
        }

        /// <summary>
        /// walk-ray:earth|moon:x:y:z:dx:dy:dz は、施設の局所座標の光線と施設の生成メッシュ(両面)の交差を近い順に最大8件返します。
        /// 歩行面モデル(EarthToMoonWalkSurface)と実際の形の食い違いを、画面ではなく数値で確かめるための診断です。
        /// </summary>
        private static string WalkRay(string[] parts){
            string frameName="EarthGroundFrame";
            if(parts[1]=="moon"){frameName="MoonSurfaceFrame";}
            GameObject frameObject=GameObject.Find(frameName);
            if(frameObject==null){throw new InvalidOperationException(frameName+"がありません。");}
            float Read(int i){return float.Parse(parts[i],CultureInfo.InvariantCulture);}
            Vector3 origin=new Vector3(Read(2),Read(3),Read(4)),direction=new Vector3(Read(5),Read(6),Read(7)).normalized;
            var hits=new System.Collections.Generic.List<(float Distance,string Name)>();
            foreach(MeshFilter filter in frameObject.GetComponentsInChildren<MeshFilter>(true)){
                Mesh mesh=filter.sharedMesh;
                if(mesh==null||!mesh.isReadable){continue;}
                Matrix4x4 local=Matrix4x4.identity;
                for(Transform t=filter.transform;t!=null&&t!=frameObject.transform;t=t.parent){local=Matrix4x4.TRS(t.localPosition,t.localRotation,t.localScale)*local;}
                Vector3[] vertices=mesh.vertices;int[] triangles=mesh.triangles;
                float nearest=float.PositiveInfinity;
                for(int i=0;i<triangles.Length;i+=3){
                    Vector3 a=local.MultiplyPoint3x4(vertices[triangles[i]]),b=local.MultiplyPoint3x4(vertices[triangles[i+1]]),c=local.MultiplyPoint3x4(vertices[triangles[i+2]]);
                    if(IntersectTriangle(origin,direction,a,b,c,out float distance)&&distance<nearest){nearest=distance;}
                }
                if(!float.IsPositiveInfinity(nearest)){hits.Add((nearest,filter.name));}
            }
            hits.Sort((x,y)=>x.Distance.CompareTo(y.Distance));
            var result=new System.Text.StringBuilder();
            result.Append(FormattableString.Invariant($"origin={origin} direction={direction} hits={hits.Count}"));
            for(int i=0;i<hits.Count&&i<8;i++){result.Append(FormattableString.Invariant($"\n{hits[i].Distance:F3} {hits[i].Name}"));}
            return result.ToString();
        }

        /// <summary>
        /// walk-lookは、Logicalのカメラ位置から視線方向へ、読み込み中の全メッシュ(両面)との交差を近い順に最大8件返します。
        /// Unity Transformは親空間の絶対位置をfloatにしたものなので、頂点はカメラからの差をdoubleで求めます(誤差は各行列のfloat精度分)。
        /// </summary>
        private static string WalkLook(EarthToMoonDirector director){
            L.Vector3 pose=director.CameraPose.LocalPosition;
            double ox=EarthToMoonMath.Read(pose.X),oy=EarthToMoonMath.Read(pose.Y),oz=EarthToMoonMath.Read(pose.Z);
            Quaternion view=EarthToMoonMath.UnityRotation(director.CameraPose.LocalRotation);
            Vector3 origin=Vector3.zero,direction=view*Vector3.forward;
            // 視野全体(水平±40度、垂直±25度の格子)の光線も調べ、最も近い当たりを物体ごとに記録します。
            var rays=new System.Collections.Generic.List<Vector3>();
            for(int yaw=-40;yaw<=40;yaw+=10){
                for(int pitch=-25;pitch<=25;pitch+=10){rays.Add(view*(Quaternion.Euler(pitch,yaw,0)*Vector3.forward));}
            }
            int unreadable=0;
            Vector3 Relative(Matrix4x4 m,Vector3 v){
                double x=(double)m.m00*v.x+(double)m.m01*v.y+(double)m.m02*v.z+m.m03-ox;
                double y=(double)m.m10*v.x+(double)m.m11*v.y+(double)m.m12*v.z+m.m13-oy;
                double z=(double)m.m20*v.x+(double)m.m21*v.y+(double)m.m22*v.z+m.m23-oz;
                return new Vector3((float)x,(float)y,(float)z);
            }
            var hits=new System.Collections.Generic.List<(float Distance,string Name)>();
            foreach(MeshFilter filter in Resources.FindObjectsOfTypeAll<MeshFilter>()){
                if(!filter.gameObject.scene.IsValid()||!filter.gameObject.activeInHierarchy){continue;}
                Mesh mesh=filter.sharedMesh;
                if(mesh==null){continue;}
                if(!mesh.isReadable){unreadable++;continue;}
                Matrix4x4 world=filter.transform.localToWorldMatrix;
                Vector3[] vertices=mesh.vertices;int[] triangles=mesh.triangles;
                float nearest=float.PositiveInfinity;
                for(int i=0;i<triangles.Length;i+=3){
                    Vector3 a=Relative(world,vertices[triangles[i]]),b=Relative(world,vertices[triangles[i+1]]),c=Relative(world,vertices[triangles[i+2]]);
                    foreach(Vector3 ray in rays){
                        if(IntersectTriangle(origin,ray,a,b,c,out float distance)&&distance<nearest){nearest=distance;}
                    }
                }
                if(!float.IsPositiveInfinity(nearest)){
                    string name=filter.name;
                    if(filter.transform.parent!=null){name=filter.transform.parent.name+"/"+name;}
                    hits.Add((nearest,name));
                }
            }
            hits.Sort((x,y)=>x.Distance.CompareTo(y.Distance));
            var result=new System.Text.StringBuilder();
            result.Append(FormattableString.Invariant($"camera=({ox:F2},{oy:F2},{oz:F2}) forward={direction} rays={rays.Count} unreadable={unreadable} hits={hits.Count}"));
            for(int i=0;i<hits.Count&&i<8;i++){result.Append(FormattableString.Invariant($"\n{hits[i].Distance:F3} {hits[i].Name}"));}
            return result.ToString();
        }

        /// <summary>Moller-Trumboreの両面の光線・三角形交差です。</summary>
        private static bool IntersectTriangle(Vector3 origin,Vector3 direction,Vector3 a,Vector3 b,Vector3 c,out float distance){
            distance=0;
            Vector3 e1=b-a,e2=c-a,p=Vector3.Cross(direction,e2);
            float determinant=Vector3.Dot(e1,p);
            if(Mathf.Abs(determinant)<1e-9f){return false;}
            float inverse=1/determinant;Vector3 s=origin-a;
            float u=Vector3.Dot(s,p)*inverse;
            if(u<0||u>1){return false;}
            Vector3 q=Vector3.Cross(s,e1);
            float v=Vector3.Dot(direction,q)*inverse;
            if(v<0||u+v>1){return false;}
            distance=Vector3.Dot(e2,q)*inverse;
            return distance>0;
        }

        /// <summary>
        /// 段階Scene(EarthToMoonStageBuilder)の操作です。stage-build:<id>は生成、stage-play:<id>は単独で開いてPlay、
        /// stage-pose:<x>:<y>:<z>:<yaw度>はMain CameraをEarthGroundFrameの局所座標へ置き(yaw 0で局所+z、180で-zを向く)、stage-grab:<名前>は撮影します。
        /// </summary>
        private static string Stage(string text){
            string[] parts=text.Split(':');
            if(parts[0]=="stage-build"&&parts.Length==2){return EarthToMoonStageBuilder.Build(parts[1]);}
            if(parts[0]=="stage-play"&&parts.Length==2){
                if(EditorApplication.isPlaying){throw new InvalidOperationException("既にPlay中です。");}
                EditorSceneManager.OpenScene(EarthToMoonStageBuilder.PathOf(parts[1]),OpenSceneMode.Single);
                EditorApplication.isPlaying=true;
                return "entering play "+EarthToMoonStageBuilder.PathOf(parts[1]);
            }
            if(parts[0]=="stage-pose"&&parts.Length==5){
                GameObject frameObject=GameObject.Find("EarthGroundFrame"),cameraObject=GameObject.Find("Main Camera");
                if(frameObject==null||cameraObject==null){throw new InvalidOperationException("EarthGroundFrameかMain Cameraがありません。");}
                var frame=frameObject.GetComponent<L.Transform>();var pose=cameraObject.GetComponent<L.Transform>();
                float Read(int i){return float.Parse(parts[i],CultureInfo.InvariantCulture);}
                if(!L.Quaternion.TryRotate(frame.LocalRotation,EarthToMoonMath.Local(Read(1),Read(2),Read(3)),out L.Vector3 offset)){throw new ArithmeticException("施設の局所座標を回転できません。");}
                pose.LocalPosition=EarthToMoonMath.Add(frame.LocalPosition,offset);
                pose.LocalRotation=EarthToMoonMath.Rotation(EarthToMoonMath.UnityRotation(frame.LocalRotation)*Quaternion.Euler(0,Read(4),0));
                pose.SyncUnityTransform();
                return "posed camera at local ("+parts[1]+","+parts[2]+","+parts[3]+") yaw="+parts[4];
            }
            if(parts[0]=="stage-grab"&&parts.Length==2){
                if(!EditorApplication.isPlaying){throw new InvalidOperationException("stage-grabはPlay中だけ実行できます。");}
                Camera camera=Camera.main;
                if(camera==null){throw new InvalidOperationException("Main Cameraがありません。");}
                string path=RenderToPng(camera,parts[1],out RenderTexture target,out Texture2D image);
                UnityEngine.Object.DestroyImmediate(image);target.Release();UnityEngine.Object.DestroyImmediate(target);
                return "capture="+path;
            }
            throw new ArgumentException("Unknown stage command: "+text);
        }

        private static EarthToMoonDirector FindDirector(){
            Scene scene=SceneManager.GetSceneByPath(EarthToMoonSceneBuilder.ScenePath);
            if(!scene.IsValid()||!scene.isLoaded){throw new InvalidOperationException("EarthToMoon.unityが開かれていません。");}
            foreach(GameObject root in scene.GetRootGameObjects()){
                var director=root.GetComponent<EarthToMoonDirector>();
                if(director!=null){return director;}
            }
            throw new InvalidOperationException("Demo Directorがありません。");
        }

        /// <summary>
        /// EarthToMoonだけを開きます。共有Editorで保存ダイアログを出して止めないよう、未保存のSceneがあれば開かずに中止します。
        /// </summary>
        private static void OpenSceneSingle(){
            if(EditorApplication.isPlaying){throw new InvalidOperationException("既にPlay中です。");}
            Scene active=SceneManager.GetActiveScene();
            if(active.path==EarthToMoonSceneBuilder.ScenePath&&SceneManager.sceneCount==1){return;}
            var dirty=new System.Collections.Generic.List<string>();
            for(int i=0;i<SceneManager.sceneCount;i++){
                Scene scene=SceneManager.GetSceneAt(i);
                if(scene.isDirty){
                    string name=scene.path;if(string.IsNullOrEmpty(name)){name="(untitled)";}
                    dirty.Add(name);
                }
            }
            if(dirty.Count>0){throw new InvalidOperationException("未保存のSceneがあるためEarthToMoonを開きません: "+string.Join(", ",dirty));}
            EditorSceneManager.OpenScene(EarthToMoonSceneBuilder.ScenePath,OpenSceneMode.Single);
        }

        /// <summary>地球表面LOD準備前の代替表示(立方体球と局所海面)。診断用に、表示状態の確認と非アクティブ化を行います。</summary>
        private static System.Collections.Generic.List<GameObject> FallbackObjects(){
            var result=new System.Collections.Generic.List<GameObject>();
            foreach(var role in UnityEngine.Object.FindObjectsByType<EarthToMoonGeneratedRole>(FindObjectsInactive.Include)){
                if(role.Id=="SeaPatch"||role.Id.StartsWith("EarthFallback_",StringComparison.Ordinal)){result.Add(role.gameObject);}
            }
            return result;
        }
        private static string FallbackState(){
            var parts=new System.Collections.Generic.List<string>();
            foreach(var g in FallbackObjects()){
                var r=g.GetComponent<MeshRenderer>();
                parts.Add(g.name+"(active="+g.activeInHierarchy+" enabled="+(r!=null&&r.enabled)+" forceOff="+(r!=null&&r.forceRenderingOff)+")");
            }
            return string.Join(" ",parts);
        }
        private static string SetFallbackActive(bool active){
            if(!EditorApplication.isPlaying){throw new InvalidOperationException("fallback-activeはPlay中の診断専用です(Sceneを変更しないため)。");}
            foreach(var g in FallbackObjects()){g.SetActive(active);}
            return "fallback active="+active+"\n"+FallbackState();
        }

        /// <summary>
        /// 診断: ship-gap:&lt;開始秒&gt;:&lt;終了秒&gt;:&lt;刻み秒&gt;。区間をシークで走査し、カメラと輸送船(TransferShip)の距離(m)の最小・最大を返します。
        /// 船の中のカメラは船から 1.7 m(目線の高さ)のはずで、カメラのPoseBakeと船のBakeが食い違うと(約180秒の振動の原因)この距離が揺れます。
        /// </summary>
        /// <summary>
        /// 診断: zfight-scan:&lt;フォルダ&gt;:&lt;距離m&gt;。フォルダのMeshごとに、同じ向きで、面の位置の差が距離以内で、面積が重なる三角形の組を数えます
        /// (Z-fightingの原因になる同一平面・ほぼ同一平面の重なり)。差が0.1mm以下を「同一平面」、それ以外を「近接」として別に数え、近接の最小の差も出します。
        /// </summary>
        private static string ZFightScan(string arguments){
            string[] parts=arguments.Split(':');
            string folder=parts[0];float eps=float.Parse(parts[1],CultureInfo.InvariantCulture);
            var report=new StringBuilder();
            long totalCoplanar=0,totalNear=0;
            foreach(string guid in AssetDatabase.FindAssets("t:Mesh",new[]{folder})){
                string path=AssetDatabase.GUIDToAssetPath(guid);
                var mesh=AssetDatabase.LoadAssetAtPath<Mesh>(path);
                if(mesh==null){continue;}
                ZFightScanMesh(mesh,eps,out long coplanar,out long near,out string examples);
                totalCoplanar+=coplanar;totalNear+=near;
                if(coplanar+near>0){report.AppendLine(FormattableString.Invariant($"{Path.GetFileNameWithoutExtension(path)}: coplanar={coplanar} near={near}{examples}"));}
            }
            return FormattableString.Invariant($"scan {folder} eps={eps}\ntotalCoplanar={totalCoplanar} totalNear={totalNear}\n")+report;
        }

        private static void ZFightScanMesh(Mesh mesh,float eps,out long coplanar,out long near,out string examples){
            Vector3[] v=mesh.vertices;int[] t=mesh.triangles;int count=t.Length/3;
            var normals=new Vector3[count];var offsets=new float[count];
            var groups=new Dictionary<(int,int,int),List<int>>();
            for(int i=0;i<count;i++){
                Vector3 a=v[t[i*3]],b=v[t[i*3+1]],c=v[t[i*3+2]];
                Vector3 cross=Vector3.Cross(b-a,c-a);if(cross.sqrMagnitude<1e-12f){normals[i]=Vector3.zero;continue;}
                Vector3 n=cross.normalized;normals[i]=n;offsets[i]=Vector3.Dot(n,a);
                var key=(Mathf.RoundToInt(n.x*100),Mathf.RoundToInt(n.y*100),Mathf.RoundToInt(n.z*100));
                if(!groups.TryGetValue(key,out var list)){list=new List<int>();groups[key]=list;}
                list.Add(i);
            }
            coplanar=0;near=0;var sample=new StringBuilder();int samples=0;
            foreach(var list in groups.Values){
                list.Sort((x,y)=>offsets[x].CompareTo(offsets[y]));
                for(int x=0;x<list.Count;x++){
                    int i=list[x];
                    for(int y=x+1;y<list.Count&&offsets[list[y]]-offsets[i]<=eps;y++){
                        int j=list[y];
                        if(!TrianglesOverlap(v,t,i,j,normals[i])){continue;}
                        float gap=offsets[j]-offsets[i];
                        if(gap<=1e-4f){coplanar++;}else{near++;}
                        if(samples<3&&gap<=1e-4f||samples<3&&near==1){
                            Vector3 c=(v[t[i*3]]+v[t[i*3+1]]+v[t[i*3+2]])/3f;
                            sample.Append(FormattableString.Invariant($" [gap={gap:E1} n=({normals[i].x:F1},{normals[i].y:F1},{normals[i].z:F1}) at ({c.x:F1},{c.y:F1},{c.z:F1})]"));samples++;
                        }
                    }
                }
            }
            examples=sample.ToString();
        }

        /// <summary>同一平面(ほぼ)上の2つの三角形が、0.1mm以上の幅で面積を共有するか(分離軸判定。辺や点だけの接触は重なりに数えない)。</summary>
        private static bool TrianglesOverlap(Vector3[] v,int[] t,int i,int j,Vector3 n){
            Vector3 u=Vector3.Cross(n,Mathf.Abs(n.y)<0.9f?Vector3.up:Vector3.right).normalized,w=Vector3.Cross(n,u);
            Vector2[] a=new Vector2[3],b=new Vector2[3];
            for(int k=0;k<3;k++){
                Vector3 pa=v[t[i*3+k]],pb=v[t[j*3+k]];
                a[k]=new Vector2(Vector3.Dot(pa,u),Vector3.Dot(pa,w));b[k]=new Vector2(Vector3.Dot(pb,u),Vector3.Dot(pb,w));
            }
            const float tolerance=1e-4f;
            for(int pass=0;pass<2;pass++){
                Vector2[] p=pass==0?a:b;
                for(int k=0;k<3;k++){
                    Vector2 edge=p[(k+1)%3]-p[k];Vector2 axis=new Vector2(-edge.y,edge.x);float len=axis.magnitude;if(len<1e-9f){continue;}axis/=len;
                    float minA=float.MaxValue,maxA=float.MinValue,minB=float.MaxValue,maxB=float.MinValue;
                    for(int m=0;m<3;m++){
                        float da=Vector2.Dot(a[m],axis),db=Vector2.Dot(b[m],axis);
                        if(da<minA){minA=da;}if(da>maxA){maxA=da;}if(db<minB){minB=db;}if(db>maxB){maxB=db;}
                    }
                    if(maxA<=minB+tolerance||maxB<=minA+tolerance){return false;}
                }
            }
            return true;
        }

        private static string ShipGap(string arguments){
            string[] p=arguments.Split(':');
            double from=double.Parse(p[0],CultureInfo.InvariantCulture),to=double.Parse(p[1],CultureInfo.InvariantCulture),step=double.Parse(p[2],CultureInfo.InvariantCulture);
            var director=FindDirector();
            L.Transform ship=null;
            foreach(L.Transform t in UnityEngine.Object.FindObjectsByType<L.Transform>()){if(t.name=="TransferShip"){ship=t;break;}}
            if(ship==null){throw new InvalidOperationException("TransferShipがありません。");}
            double min=double.MaxValue,max=0;int n=0;
            for(double t=from;t<=to;t+=step){
                director.Seek(t);
                double gap=EarthToMoonMath.Length(EarthToMoonMath.Subtract(director.CameraPose.LocalPosition,ship.LocalPosition));
                if(gap<min){min=gap;}if(gap>max){max=gap;}n++;
            }
            return FormattableString.Invariant($"samples={n} gapMin={min:R} gapMax={max:R} spread={max-min:E3} m");
        }

        private sealed class ShipLive{public double To,Min=double.MaxValue,Max,LastTime=-1;public int Frames;public L.Transform Ship;public EarthToMoonDirector Director;public double Deadline;}
        private static ShipLive s_ShipLive;

        /// <summary>診断: ship-gap-live:&lt;開始秒&gt;:&lt;終了秒&gt;。開始秒へシークして実時間で再生し、描画フレームごとに、カメラと輸送船の距離(m)を集計します。</summary>
        private static string BeginShipGapLive(string arguments){
            if(!EditorApplication.isPlaying){throw new InvalidOperationException("ship-gap-liveはPlay中だけ実行できます。");}
            string[] p=arguments.Split(':');
            double from=double.Parse(p[0],CultureInfo.InvariantCulture),to=double.Parse(p[1],CultureInfo.InvariantCulture);
            var director=FindDirector();
            L.Transform ship=null;
            foreach(L.Transform t in UnityEngine.Object.FindObjectsByType<L.Transform>()){if(t.name=="TransferShip"){ship=t;break;}}
            if(ship==null){throw new InvalidOperationException("TransferShipがありません。");}
            director.Seek(from);director.TogglePause();
            s_ShipLive=new ShipLive{To=to,Ship=ship,Director=director,Deadline=EditorApplication.timeSinceStartup+300};
            return "started";
        }

        private static void PollShipLive(){
            ShipLive live=s_ShipLive;
            try{
                double now=live.Director.TimeSeconds;
                if(now!=live.LastTime){
                    live.LastTime=now;
                    double gap=EarthToMoonMath.Length(EarthToMoonMath.Subtract(live.Director.CameraPose.LocalPosition,live.Ship.LocalPosition));
                    if(gap<live.Min){live.Min=gap;}if(gap>live.Max){live.Max=gap;}live.Frames++;
                }
                if(now<live.To&&EditorApplication.timeSinceStartup<live.Deadline){return;}
                s_ShipLive=null;
                File.WriteAllText(Response,"OK\n"+FormattableString.Invariant($"frames={live.Frames} gapMin={live.Min:R} gapMax={live.Max:R} spread={live.Max-live.Min:E3} m time={now:F2}"));
            }catch(Exception e){s_ShipLive=null;File.WriteAllText(Response,"ERROR\n"+e);Debug.LogException(e);}
        }

        private static string Status(){
            Scene scene=SceneManager.GetSceneByPath(EarthToMoonSceneBuilder.ScenePath);
            string state="Scene loaded="+(scene.IsValid()&&scene.isLoaded)+"\nPlayMode="+EditorApplication.isPlaying;
            var loaded=new System.Collections.Generic.List<string>();
            for(int i=0;i<SceneManager.sceneCount;i++){loaded.Add(SceneManager.GetSceneAt(i).path);}
            state+="\nLoadedScenes="+string.Join(", ",loaded);
            if(scene.IsValid()&&scene.isLoaded){
                var d=FindDirector();
                state+="\nTime="+d.TimeSeconds.ToString("R",CultureInfo.InvariantCulture)+"\nFree="+d.Free+"\nEarthAltitude="+d.EarthAltitude.ToString("R",CultureInfo.InvariantCulture)+
                    "\nMoonAltitude="+d.Altitude.ToString("R",CultureInfo.InvariantCulture)+"\nBake="+d.GetComponent<L.BakePlaybackController>().FirstRejection;
                if(d.MoonSurface!=null){var lod=d.MoonSurface.Diagnostics;state+="\nMoonVG cells="+lod.DrawnCells+" level="+lod.DeepestLevel+" notReady="+lod.NotReadyCells+" inFlight="+lod.CellsInFlight+" settled="+lod.IsSettled;if(d.MoonSurface.Terrain!=null){var t=d.MoonSurface.Terrain;state+=" used="+t.UsedSlots+" evictions="+t.Evictions+" starved="+t.StarvedRequests+" invalidBounds="+t.InvalidBounds+" describeFailed="+t.LastDescribeFailedCells+" selectedKeys="+t.LastSelected.Count+" failedBuild="+t.FailedCells;}if(d.MoonSurface.Rocks!=null){state+=" rocks="+d.MoonSurface.Rocks.VisibleRockCount;}}
                var earth=UnityEngine.Object.FindAnyObjectByType<EarthToMoonEarthSurface>();
                if(earth!=null){var lod=earth.Diagnostics;state+="\nEarthVG cells="+lod.DrawnCells+" level="+lod.DeepestLevel+" notReady="+lod.NotReadyCells+" inFlight="+lod.CellsInFlight+" settled="+lod.IsSettled;}
                state+="\nFrame="+Time.frameCount+" realtime="+Time.realtimeSinceStartup.ToString("F1",CultureInfo.InvariantCulture);
                state+="\nBRG="+Omni.BatchRendering.RadialSceneBatchRendererService.BackendState+
                    " generation="+Omni.BatchRendering.RadialSceneBatchRendererService.BackendGeneration+
                    " rebuilds="+Omni.BatchRendering.RadialSceneBatchRendererService.RebuildAttemptCount+
                    " lastReasons="+Omni.BatchRendering.RadialSceneBatchRendererService.LastRebuildReasons+
                    " residents="+Omni.BatchRendering.RadialSceneBatchRendererService.ResidentInstanceCount;
                state+="\nIsland camera="+EarthToMoonIslandShading.LastCamera+" "+EarthToMoonIslandShading.LastIslandCamera.ToString("F1");
                state+="\nFallback "+FallbackState();
                state+="\nAtmosphere enqueued="+EarthToMoonAtmosphere.EnqueuedCount+" recorded="+EarthToMoonAtmosphere.RecordedCount+" cameraKm="+EarthToMoonAtmosphere.LastCameraKm.ToString("F3")+" toSun="+EarthToMoonAtmosphere.LastToSun.ToString("F3");
            }
            return state;
        }

        private static void ParseCapture(string text,out double seconds,out string label){
            string[] parts=text.Split(':');
            if(parts.Length!=3){throw new ArgumentException("capture:<秒>:<名前>");}
            seconds=double.Parse(parts[1],CultureInfo.InvariantCulture);
            label=parts[2];
            foreach(char c in label){if(!char.IsLetterOrDigit(c)&&c!='-'&&c!='_'){throw new ArgumentException("名前は英数字・-・_のみです。");}}
        }

        /// <summary>Main Cameraを1920x1080のRenderTextureへ描画し、Logs/EarthToMoon/Capturesへ保存します。UI Toolkitの画面HUDは含みません。</summary>
        private static string RenderToPng(Camera camera,string label,out RenderTexture target,out Texture2D image){
            return RenderToPng(camera,CaptureFolder,label,out target,out image);
        }
        private static string RenderToPng(Camera camera,string folder,string label,out RenderTexture target,out Texture2D image){
            target=new RenderTexture(1920,1080,24,RenderTextureFormat.ARGB32){name="EarthToMoonCapture"};
            RenderTexture previousTarget=camera.targetTexture;
            camera.targetTexture=target;
            // 読み込まれている全Sceneが写ります(Camera.sceneはRadial/BRG描画に効きません)。検証撮影はopenで単独にしてから行います。
            try{camera.Render();}finally{camera.targetTexture=previousTarget;}
            RenderTexture active=RenderTexture.active;RenderTexture.active=target;
            image=new Texture2D(1920,1080,TextureFormat.RGB24,false);image.ReadPixels(new Rect(0,0,1920,1080),0,0);image.Apply();
            RenderTexture.active=active;
            Directory.CreateDirectory(folder);
            string path=Path.GetFullPath(folder+"/"+label+".png");
            File.WriteAllBytes(path,image.EncodeToPNG());
            return path;
        }

        /// <summary>Play中の撮影を開始します。指定時刻へシークして一時停止し、4秒後(表面LODの細分化待ち)に描画します。</summary>
        private static void BeginPlayCapture(string text){
            ParseCapture(text,out double seconds,out string label);
            FindDirector().Seek(seconds);
            double now=EditorApplication.timeSinceStartup;
            s_Pending=new PendingCapture{Seconds=seconds,Label=label,RenderAt=now+4,Deadline=now+60};
        }

        /// <summary>
        /// 受入の固定ショット(EarthToMoonShots)を撮ります。ショットの時刻へシークして太陽の向きを決め、自由カメラを指定姿勢に置き、
        /// 地球表面LODの細分化が収束してからLogs/EarthToMoon/Acceptance/&lt;Sxx&gt;.pngへ保存します。
        /// </summary>
        /// <summary>受入撮影の待機中に使う地球表面LODの更新予算(ミリ秒)。</summary>
        private const double ShotUpdateBudgetMilliseconds=40;
        private static void BeginShot(string id){
            EarthToMoonShots.Resolve(id,out L.Vector3 position,out Quaternion rotation,out double time);
            var director=FindDirector();
            director.Seek(time);
            director.PlaceFree(position,rotation);
            // 待機中だけ対象の天体の表面LODの更新予算を増やし、補間なしで細分化を重ねて、収束までの時間を縮めます(撮影後に戻します)。
            // 月面は予算を上げないと、岩や詳細の生成が地形の作業を数秒止めた間に「葉の数が5秒変わらない」が成立し、level 2で撮れました。
            var earth=UnityEngine.Object.FindAnyObjectByType<EarthToMoonEarthSurface>();
            var moon=UnityEngine.Object.FindAnyObjectByType<MoonSurface>();
            if(EarthToMoonShots.OnMoon(id)){
                if(moon!=null){moon.OverrideUpdateBudget(ShotUpdateBudgetMilliseconds);}
            }else if(earth!=null){earth.OverrideUpdateBudget(ShotUpdateBudgetMilliseconds);}
            double now=EditorApplication.timeSinceStartup;
            s_Pending=new PendingCapture{Seconds=time,Label=id,RenderAt=now+4,Deadline=now+300,Folder=AcceptanceFolder,WaitForSurface=true,Moon=EarthToMoonShots.OnMoon(id)};
        }

        private static void RestoreUpdateBudget(){
            var earth=UnityEngine.Object.FindAnyObjectByType<EarthToMoonEarthSurface>();
            if(earth!=null){earth.OverrideUpdateBudget(null);}
            var moon=UnityEngine.Object.FindAnyObjectByType<MoonSurface>();
            if(moon!=null){moon.OverrideUpdateBudget(null);}
        }

        private static void BeginDescent(string text){
            if(!EditorApplication.isPlaying){throw new InvalidOperationException("descentはPlay中だけ実行できます。");}
            string[] parts=text.Substring(8).Split(':');
            if(parts.Length!=4&&parts.Length!=5){throw new ArgumentException("descent:<開始>:<終了>:<刻み>:<名前>[:<月面LODの予算ms>] の形式で指定します。");}
            double start=double.Parse(parts[0],CultureInfo.InvariantCulture),end=double.Parse(parts[1],CultureInfo.InvariantCulture);
            double step=double.Parse(parts[2],CultureInfo.InvariantCulture);
            if(!(start>=230)||!(end>=start)||!(step>0)||(end-start)/step>400){throw new ArgumentOutOfRangeException(nameof(text),"開始は230秒以上、撮る数は400以下です。");}
            var times=new System.Collections.Generic.List<double>();
            for(double t=start;t<=end+1e-9;t+=step){times.Add(t);}
            var director=FindDirector();
            // 名前が nopf で始まるときは、台本の先読み(EarthToMoonDirector.UpdatePrefetch)を止めて比べる。
            director.PrefetchDisabled=parts[3].StartsWith("nopf",StringComparison.Ordinal);
            director.Seek(230);
            director.TogglePause();
            // シークで準備中の待機が終わり、予算は既定値へ戻ります。診断で予算を変えるときは、その後に設定します。
            if(parts.Length==5){
                UnityEngine.Object.FindAnyObjectByType<MoonSurface>().OverrideUpdateBudget(double.Parse(parts[4],CultureInfo.InvariantCulture));
            }
            var diagnosed=UnityEngine.Object.FindAnyObjectByType<MoonSurface>();
            if(diagnosed!=null&&diagnosed.Terrain!=null){diagnosed.Terrain.GenerationDiagnosticsEnabled=true;}
            Directory.CreateDirectory(CaptureFolder);
            s_Descent=new PendingDescent{Times=times.ToArray(),Label=parts[3],Deadline=EditorApplication.timeSinceStartup+900};
            s_Descent.Log.Append("本編時刻 高度km 地表からの高さm 画素m 月面LOD 葉 段階 atlas 月面座標\n");
        }

        private static void PollDescent(){
            PendingDescent descent=s_Descent;
            try{
                if(!EditorApplication.isPlaying){throw new InvalidOperationException("降下の記録の間にPlayが終了しました。");}
                var director=FindDirector();
                if(EditorApplication.timeSinceStartup>descent.Deadline||director.Free){throw new InvalidOperationException("降下の再生が"+descent.Times[descent.Index].ToString("F1",CultureInfo.InvariantCulture)+"秒に届きません(本編時刻"+director.TimeSeconds.ToString("F1",CultureInfo.InvariantCulture)+"秒)。");}
                // 描画が細かくしたいのに Cell が無くて待った数(PlanetLayerSource.VisibleWaitingCells)を、frame ごとに 1 回数える。
                var waitingMoon=UnityEngine.Object.FindAnyObjectByType<MoonSurface>();
                if(waitingMoon!=null&&waitingMoon.Terrain!=null&&Time.frameCount!=descent.LastFrame){
                    descent.LastFrame=Time.frameCount;int waiting=waitingMoon.Terrain.VisibleWaitingCells;
                    descent.WaitFrames++;descent.WaitSum+=waiting;descent.WaitMax=Math.Max(descent.WaitMax,waiting);if(waiting>0){descent.WaitingFrames++;}
                }
                if(director.TimeSeconds<descent.Times[descent.Index]){return;}
                string name="descent_"+descent.Label+"_"+director.TimeSeconds.ToString("000.0",CultureInfo.InvariantCulture);
                ScreenCapture.CaptureScreenshot(Path.GetFullPath(CaptureFolder+"/"+name+".png"));
                var moon=UnityEngine.Object.FindAnyObjectByType<MoonSurface>();
                double clearance=double.NaN;
                string lod="-";
                if(moon!=null){
                    clearance=moon.GetSurfaceClearanceMeters(director.CameraPose.LocalPosition);
                    if(moon.Terrain!=null){
                        var d=moon.Diagnostics;
                        lod="L"+d.DeepestLevel+" cells="+d.DrawnCells+" notReady="+d.NotReadyCells+" inFlight="+d.CellsInFlight+
                            FormattableString.Invariant($" build{moon.Terrain.LastFrameBuildMilliseconds:F2}ms built{moon.Terrain.LastFrameBuiltCells} starved{moon.Terrain.StarvedRequests} used{moon.Terrain.UsedSlots} evict{moon.Terrain.Evictions} invB{moon.Terrain.InvalidBounds} descFail{moon.Terrain.LastDescribeFailedCells} sel{moon.Terrain.LastSelected.Count} pend{moon.Terrain.PendingGeneration} free{moon.Terrain.FreeSlots}");
                    }
                }
                Camera camera=director.RenderCamera;
                double pixel=double.NaN;
                if(camera!=null&&camera.pixelHeight>0){pixel=clearance*2*Math.Tan(camera.fieldOfView*Math.PI/360)/camera.pixelHeight;}
                Vector4 m=EarthToMoonIslandShading.LastMoonCamera;
                descent.Log.Append(FormattableString.Invariant($"f{Time.frameCount} r{Time.realtimeSinceStartup:F1} t{Time.time:F1} ts{Time.timeScale:F2} {director.TimeSeconds:F2} {director.Altitude/1000:F3} {clearance:F1} {pixel:G4} {lod} ({m.x:F1},{m.y:F1},{m.z:F1},{m.w:F0})\n"));
                // 生成の待ちの内訳(累計。PlanetHeightTerrainSource.GenerationTimingCsv の並び)。差を取って、どこで待っているかを見ます。
                if(moon!=null&&moon.Terrain!=null){descent.Log.Append("  gen,").Append(moon.Terrain.GenerationTimingCsv()).Append('\n');}
                if(moon!=null&&moon.Terrain!=null){descent.Log.Append(FormattableString.Invariant($"  pf,missing={director.LastPrefetchMissing},owned={moon.Terrain.PredictionOwnedCells},latency={moon.Terrain.LastPredictionLatencySeconds:F2}\n"));}
                descent.Log.Append(FormattableString.Invariant($"  wait,frames={descent.WaitFrames},waitingFrames={descent.WaitingFrames},average={(descent.WaitFrames>0?(double)descent.WaitSum/descent.WaitFrames:0):F1},max={descent.WaitMax}\n"));
                descent.WaitFrames=0;descent.WaitingFrames=0;descent.WaitSum=0;descent.WaitMax=0;
                descent.Index++;
                if(descent.Index<descent.Times.Length){return;}
                s_Descent=null;
                File.WriteAllText(CaptureFolder+"/descent_"+descent.Label+".txt",descent.Log.ToString());
                File.WriteAllText(Response,"OK\n"+descent.Log);
            }catch(Exception e){
                s_Descent=null;
                File.WriteAllText(Response,"ERROR\n"+e);Debug.LogException(e);
            }
        }

        private static void PollPendingCapture(){
            PendingCapture pending=s_Pending;
            try{
                if(!EditorApplication.isPlaying){throw new InvalidOperationException("撮影待ちの間にPlayが終了しました。");}
                double now=EditorApplication.timeSinceStartup;
                if(pending.WaitForSurface){
                    var earth=UnityEngine.Object.FindAnyObjectByType<EarthToMoonEarthSurface>();
                    bool ready=false;
                    string level="none";
                    // 地球・月ともVGの地形。選ばれたCellがすべて描けて作っているCellが無い状態が5秒続けば収束とみなします。
                    bool hasTerrain=false,rocksIdle=true;PlanetTerrainDiagnostics terrain=default;
                    if(pending.Moon){
                        var moonSurface=UnityEngine.Object.FindAnyObjectByType<MoonSurface>();
                        if(moonSurface!=null){terrain=moonSurface.Diagnostics;hasTerrain=true;rocksIdle=moonSurface.Rocks==null||moonSurface.Rocks.IsIdle;}
                    }else if(earth!=null){terrain=earth.Diagnostics;hasTerrain=true;}
                    if(hasTerrain){
                        if(terrain.DrawnCells!=pending.LastLeaves){pending.LastLeaves=terrain.DrawnCells;pending.LeavesSince=now;}
                        // 月面では近くの岩の作業(問い合わせ・組み立て・公開)が終わるのも待つ(撮るたびに岩の有無が変わらないように)。
                        ready=terrain.IsSettled&&rocksIdle&&now-pending.LeavesSince>=5;
                        level="L"+terrain.DeepestLevel+" cells="+terrain.DrawnCells+" notReady="+terrain.NotReadyCells+" waited="+(now-pending.RenderAt+4).ToString("F0",CultureInfo.InvariantCulture)+"s";
                    }
                    if(!ready){pending.ReadySince=-1;}
                    else if(pending.ReadySince<0){pending.ReadySince=now;}
                    // 高高度の広い視野では細分化に数分かかることがあるため、期限を過ぎたら未収束のまま撮り、応答に記録します。
                    bool expired=now>pending.Deadline;
                    if(!expired&&(pending.ReadySince<0||now-pending.ReadySince<2)){return;}
                    pending.SurfaceNote="\nsurfaceReady="+(!expired)+" level="+level;
                }
                if(now<pending.RenderAt){return;}
                s_Pending=null;
                RestoreUpdateBudget();
                var director=FindDirector();
                string path=RenderToPng(director.RenderCamera,pending.Folder,pending.Label,out RenderTexture target,out Texture2D image);
                UnityEngine.Object.DestroyImmediate(image);target.Release();UnityEngine.Object.DestroyImmediate(target);
                File.WriteAllText(Response,"OK\ncapture="+path+"\ntime="+pending.Seconds.ToString("R",CultureInfo.InvariantCulture)+pending.SurfaceNote+"\nplay=True\n"+Status());
            }catch(Exception e){
                s_Pending=null;
                RestoreUpdateBudget();
                File.WriteAllText(Response,"ERROR\n"+e);Debug.LogException(e);
            }
        }

        /// <summary>
        /// capture:&lt;秒&gt;:&lt;名前&gt;。指定時刻へSeekしたMain Cameraを1920x1080でRenderTextureへ描画しPNG保存します。
        /// Edit中は一時的にSceneを追加で開き、撮影後に保存せず閉じます(Seekで動いたLogical値を保存しないため)。
        /// Edit Modeでは月面LODなどPlay開始時に初期化する要素は描画されません。受入画像はPlay中に撮影します。
        /// </summary>
        private static string Capture(string text){
            ParseCapture(text,out double seconds,out string label);
            Scene previous=SceneManager.GetActiveScene();
            Scene scene=SceneManager.GetSceneByPath(EarthToMoonSceneBuilder.ScenePath);
            bool opened=false;
            if(!scene.IsValid()||!scene.isLoaded){
                if(EditorApplication.isPlaying){throw new InvalidOperationException("Play中はEarthToMoonを開いてから撮影してください。");}
                scene=EditorSceneManager.OpenScene(EarthToMoonSceneBuilder.ScenePath,OpenSceneMode.Additive);opened=true;
            }
            RenderTexture target=null;Texture2D image=null;
            try{
                // RenderSettings(skybox・環境光・フォグ)はアクティブSceneのものが使われるため、撮影中だけEarthToMoonをアクティブにします。
                SceneManager.SetActiveScene(scene);
                var director=FindDirector();
                director.Seek(seconds);
                string path=RenderToPng(director.RenderCamera,label,out target,out image);
                return "capture="+path+"\ntime="+seconds.ToString("R",CultureInfo.InvariantCulture)+"\nplay="+EditorApplication.isPlaying;
            }finally{
                if(image!=null){UnityEngine.Object.DestroyImmediate(image);}
                if(target!=null){target.Release();UnityEngine.Object.DestroyImmediate(target);}
                if(previous.IsValid()&&previous.isLoaded){SceneManager.SetActiveScene(previous);}
                if(opened){EditorSceneManager.CloseScene(scene,true);}
            }
        }
    }
}
