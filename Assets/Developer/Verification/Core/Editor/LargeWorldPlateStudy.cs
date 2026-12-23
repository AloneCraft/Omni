using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Globalization;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;
using UnityEngine.Profiling;
using Stopwatch=System.Diagnostics.Stopwatch;
using Scalar=Omni.Logical.Scalar;

namespace Omni.Verification.Editor
{
    // An isolated batch fixture. No original scene, material or renderer asset is saved.
    public sealed class LargeWorldPlateStudy : IDisposable
    {
        const string Core="Assets/Developer/Verification/Core/";
        const int W=960,H=540;
        readonly string root="TestResults/LargeWorldPlates/"+DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff");
        readonly Material[] materials=new Material[2];
        MeshRenderer[] plates;
        PlainBrgLightingFixture group;
        Camera camera;
        Quaternion rotation;
        RenderTexture rt;
        RenderPipeline.StandardRequest request;
        ComputeBuffer table, rows, prepared;
        ComputeShader compute;
        int kernel;
        StreamWriter scan, timing;
        string backend;
        int mode;
        readonly int[] Modes=Environment.GetCommandLineArgs().Contains("-commonH2") ? new[]{0,16,1,10} : Environment.GetCommandLineArgs().Contains("-d32Bits")
            ?new[]{0,1,6,9,10,13,14,15}:new[]{0,1,6,9,10,11,12};
        readonly bool coverage=Environment.GetCommandLineArgs().Contains("-d32Coverage");
        Mesh repeated;
        void SetupCoverage(int layers)
        {
            group.enabled=false;
            var mesh=plates[0].GetComponent<MeshFilter>().sharedMesh;
            if(!repeated) repeated=UnityEngine.Object.Instantiate(mesh);
            // Use the original Cube topology only once per change of workload.
            var indices=mesh.triangles.Take(36).ToArray();
            Require(indices.Length==36,"Expected built-in Cube");
            repeated.triangles=Enumerable.Range(0,layers).SelectMany(_=>indices).ToArray();
            foreach(var plate in plates)
            {
                var t=plate.transform;
                t.localPosition=new Vector3(t.localPosition.x,0,0);
                t.localScale=new Vector3(t.localScale.x,65000,115000);
                plate.GetComponent<MeshFilter>().sharedMesh=repeated;
            }
        }
        readonly ComputeBuffer[] alternatives=new ComputeBuffer[6];
        readonly bool tilted=Environment.GetCommandLineArgs().Contains("-d32Tilt");
        readonly System.Reflection.FieldInfo attachmentField=typeof(UniversalRenderer).GetField(
            "m_CameraDepthAttachmentFormat",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic);
        ScriptableRenderer activeRenderer;
        object originalFormat;
        void SelectFormat()
        {
            var format=mode==0 || mode==16?GraphicsFormat.D24_UNorm_S8_UInt:GraphicsFormat.D32_SFloat_S8_UInt;
            if(rt.depthStencilFormat==format) return;
            camera.targetTexture=null;
            rt.Release();
            rt.depthStencilFormat=format;
            Require(rt.Create() && rt.depthStencilFormat==format,"Unsupported "+format);
            camera.targetTexture=rt;
        }
        void BindFormat(ScriptableRenderContext context,Camera c)
        {
            if(c!=camera) return;
            var renderer=c.GetUniversalAdditionalCameraData().scriptableRenderer;
            if(renderer!=activeRenderer)
            {
                if(originalFormat!=null) attachmentField.SetValue(activeRenderer,originalFormat);
                activeRenderer=renderer;
                originalFormat=attachmentField.GetValue(renderer);
                boundFormat=GraphicsFormat.None;
            }
            if(boundFormat==rt.depthStencilFormat) return;
            boundFormat=rt.depthStencilFormat;
            attachmentField.SetValue(renderer,Enum.ToObject(attachmentField.FieldType,(int)boundFormat));
        }
        GraphicsFormat boundFormat;
        sealed class Attachment : ScriptableRenderPass
        {
            public GraphicsFormat format;
            public override void RecordRenderGraph(RenderGraph graph,ContextContainer frameData)
            {
                var depth=frameData.Get<UniversalResourceData>().activeDepthTexture;
                format=graph.GetTextureDesc(depth).format;
            }
        }
        void CheckAttachment()
        {
            var pass=new Attachment {renderPassEvent=RenderPassEvent.BeforeRenderingOpaques};
            void Enqueue(ScriptableRenderContext context,Camera c)
            {
                if(c==camera) c.GetUniversalAdditionalCameraData().scriptableRenderer.EnqueuePass(pass);
            }
            RenderPipelineManager.beginCameraRendering+=Enqueue;
            try { Draw(); }
            finally { RenderPipelineManager.beginCameraRendering-=Enqueue; }
            File.AppendAllText(root+"/device.txt",$"\n{backend} {mode} opaque depth {pass.format}");
            Require(pass.format==rt.depthStencilFormat,$"Expected {rt.depthStencilFormat}, got {pass.format}");
        }
        double authored;
        struct Data
        {
            public Vector4 projection,anchor,scale;
            public uint code;
            public float reserved,phase,offset;
        }
        static void Require(bool ok,string message)
        {
            if(!ok) throw new InvalidOperationException(message);
        }

        const string Pending="Omni.Verification.D10.Pending";
        static bool started;
        [InitializeOnLoadMethod]
        static void Resume()
        {
            if(Application.isBatchMode && SessionState.GetBool(Pending,false))
                EditorApplication.delayCall+=Start;
        }
        public static void Run()
        {
            Require(Application.isBatchMode,"Use a dedicated batch editor.");
            SessionState.SetBool(Pending,true);
            EditorApplication.delayCall+=Start;
        }
        static void Start()
        {
            if(started || !SessionState.GetBool(Pending,false)) return;
            started=true;
            Debug.Log("D10 scheduling after domain load");
            CultureInfo.CurrentCulture=CultureInfo.InvariantCulture;
            var study=new LargeWorldPlateStudy();
            var routine=study.Measure();
            var deadline=EditorApplication.timeSinceStartup+480;
            void Tick()
            {
                int result=0;
                try
                {
                    Require(EditorApplication.timeSinceStartup<deadline,"D10 timeout");
                    if(routine.MoveNext()) { EditorApplication.QueuePlayerLoopUpdate(); return; }
                    Debug.Log("D10 saved "+study.root);
                }
                catch(Exception ex) { Debug.LogException(ex); result=1; }
                EditorApplication.update-=Tick;
                SessionState.EraseBool(Pending);
                try { (routine as IDisposable)?.Dispose(); study.Dispose(); }
                finally { EditorApplication.Exit(result); }
            }
            EditorApplication.update+=Tick;
        }

        void Open()
        {
            Directory.CreateDirectory(root);
            scan=new StreamWriter(root+"/scan.csv"){AutoFlush=true};
            timing=new StreamWriter(root+"/timing.csv"){AutoFlush=true};
            scan.WriteLine("backend,mode,gapM,frame,cameraX,yaw,overlap,wrongFrontFirst,wrongBackFirst,orderFlips,temporalFlips,common,brgCulls");
            timing.WriteLine("backend,mode,motion,frame,cpuMs,gpuMs,gpuBlocks,threadAlloc,staticRowsUploaded,staticBytes,computeDispatches,brgCulls,round");
            var scene=EditorSceneManager.OpenScene(Core+"Fixtures/Depth/D10_LargeWorld.unity",OpenSceneMode.Single);
            var objects=scene.GetRootGameObjects();
            var parent=objects.Single(o=>o.name=="PrecisionProbe");
            camera=objects.Single(o=>o.name=="Main Camera").GetComponent<Camera>();
            camera.enabled=false;
            var origin=camera.transform.position;
            Require(origin.x==999980 && origin==parent.transform.position,"Source origin changed");
            parent.transform.position-=origin;
            camera.transform.position-=origin;
            rotation=camera.transform.rotation;
            plates=new[]{"Red","Blue"}.Select(c=>parent.transform.Find(c+"_5e4_1e-6").GetComponent<MeshRenderer>()).ToArray();
            authored=(double)plates[1].transform.position.x-plates[0].transform.position.x;
            Require(authored==.05078125 && plates.All(p=>p.GetComponent<MeshFilter>().sharedMesh.name=="Cube"),"Unexpected pair");
            foreach(var light in objects.SelectMany(o=>o.GetComponents<Light>())) light.enabled=false;
            camera.backgroundColor=Color.black;
            camera.clearFlags=CameraClearFlags.SolidColor;
            camera.allowHDR=camera.allowMSAA=camera.useOcclusionCulling=false;
            camera.aspect=(float)W/H;
            var data=camera.GetUniversalAdditionalCameraData();
            RenderPipelineManager.beginCameraRendering+=BindFormat;
            data.renderPostProcessing=data.requiresDepthTexture=data.requiresColorTexture=false;
            data.antialiasing=AntialiasingMode.None;
            rt=new RenderTexture(new RenderTextureDescriptor(W,H) { graphicsFormat=GraphicsFormat.R8G8B8A8_UNorm,
                depthStencilFormat=GraphicsFormat.D32_SFloat,msaaSamples=1 });
            Require(rt.Create() && rt.depthStencilFormat==GraphicsFormat.D32_SFloat && SystemInfo.usesReversedZBuffer,"D32 unavailable");
            camera.targetTexture=rt;
            request=new RenderPipeline.StandardRequest{destination=rt};
            Require(RenderPipeline.SupportsRenderRequest(camera,request),"No URP render request");
            group=parent.AddComponent<PlainBrgLightingFixture>();
            group.enabled=false;
            var shader=Shader.Find("Hidden/Omni/Verification/LargeWorldPlates");
            Require(shader && shader.isSupported,"Missing plate shader");
            table=DepthDistributionProbe.CreateTableBuffer();
            for(int j=0;j<alternatives.Length;j++) alternatives[j]=DepthDistributionProbe.CreateTableBuffer(j==5?16:10+j);
            rows=new ComputeBuffer(2,64);
            prepared=new ComputeBuffer(2,64);
            compute=AssetDatabase.LoadAssetAtPath<ComputeShader>(Core+"Shaders/DepthDistribution.compute");
            kernel=compute.FindKernel("PrepareLargeWorld");
            compute.SetInt("_Count",2);
            compute.SetBuffer(kernel,"_DistributionTable",table);
            compute.SetBuffer(kernel,"_Rows",rows);
            compute.SetBuffer(kernel,"_Prepared",prepared);
            var model=new DepthDistribution();
            for(int i=0;i<2;i++)
            {
                var p=plates[i];
                p.gameObject.AddComponent<Omni.BatchRendering.RadialSceneBatchRendererExclusion>();
                var m=materials[i]=new Material(shader){enableInstancing=true};
                m.SetFloat("_PlateId",i);
                m.SetVector("_PlateDepthRow",new Vector4((float)model.A,(float)model.B,(float)model.Near,(float)model.Far));
                m.SetBuffer("_DistributionTable",table);
                p.sharedMaterial=m;
                p.shadowCastingMode=ShadowCastingMode.Off;
                p.receiveShadows=false;
            }
            File.WriteAllText(root+"/device.txt",$"{Application.unityVersion} {SystemInfo.graphicsDeviceName} {SystemInfo.graphicsDeviceVersion} {GraphicsSettings.currentRenderPipeline.name} {rt.depthStencilFormat} GPU recorder={SystemInfo.supportsGpuRecorder}");
        }

        void Configure(double gap,bool reverse=false)
        {
            group.enabled=false;
            Require(Scalar.TryFromDouble(50000,out var d) && d>Scalar.Zero,"distance");
            if(!Scalar.TryFromDouble(gap==0?authored:gap,out var g) || !DepthPlatePlacement.TryPlace(d,Scalar.Zero,g,out var pair) ||
                pair.ActualGap!=g || !pair.Back.Value.Z.TryToDouble(out double back)) throw new ArithmeticException();
            var input=new Data[2];
            for(int i=0;i<2;i++)
            {
                var t=plates[i].transform;
                double center=i==0 || gap==0?50000:back;
                var v=t.localPosition;
                v.x=(float)center;
                t.localPosition=v;
                if(tilted) t.localRotation=Quaternion.AngleAxis(20,Vector3.up);
                var normal=t.localRotation*Vector3.right;
                double slope=tilted?(double)normal.z/normal.x:0;
                double x=(center+v.z*slope-.5*t.localScale.x*(tilted?1d/normal.x:1))/32768;
                input[i]=new Data {anchor=new Vector4((float)x,0,0,0),scale=new Vector4(15,0,0,(float)(x-(float)x)),offset=363};
                input[i].projection.x=(float)slope;
                plates[i].enabled=backend=="Renderer";
                var m=materials[i];
                m.DisableKeyword("PLATE_TABLE");
                m.DisableKeyword("PLATE_H2_24");
                if(mode==16) m.EnableKeyword("PLATE_H2_24");
                m.DisableKeyword("PLATE_COMPUTE");
                m.DisableKeyword("PLATE_LINEAR");
                m.DisableKeyword("PLATE_ONE");
                m.DisableKeyword("PLATE_SIXTEEN");
                m.DisableKeyword("PLATE_REBASED");
                m.DisableKeyword("PLATE_BITS");
                if(mode==15) m.EnableKeyword("PLATE_BITS");
                if(tilted) m.EnableKeyword("PLATE_TILTED");
                if(mode==13 || mode==14) m.EnableKeyword("PLATE_REBASED");
                if(mode==0) m.EnableKeyword("PLATE_LINEAR");
                if(mode==11) m.EnableKeyword("PLATE_ONE");
                if(mode==12) m.EnableKeyword("PLATE_SIXTEEN");
                m.DisableKeyword("PLATE_H2_32");
                if(mode==10) m.EnableKeyword("PLATE_H2_32");
                if(mode==6) m.EnableKeyword("PLATE_TABLE");
                m.SetBuffer("_DistributionTable",mode==16?alternatives[5]:mode>=10 && mode<15?alternatives[mode-10]:table);
                if(mode==9) m.EnableKeyword("PLATE_COMPUTE");
                m.SetBuffer("_Rows",mode==9?prepared:rows);
            }
            rows.SetData(input);
            uploadedRows+=input.Length;
            Order(reverse);
            if(backend=="BRG")
            {
                group.SetItems(plates.Select(p=>new PlainBrgLightingFixture.Item { mesh=p.GetComponent<MeshFilter>().sharedMesh,
                    material=p.sharedMaterial,anchor=p.transform }).ToArray());
                group.enabled=true;
                Require(group.IsBuilt && plates.All(p=>!p.enabled),"BRG not exclusive");
            }
            group.ResetCounters();
        }

        int uploadedRows;
        void Order(bool reverse)
        {
            materials[0].renderQueue=reverse?2010:2000;
            materials[1].renderQueue=reverse?2000:2010;
        }

        void Move(float x,float angle)
        {
            camera.transform.SetPositionAndRotation(new Vector3(x,0,0),Quaternion.AngleAxis(angle,Vector3.up)*rotation);
        }

        void Draw(bool update=true)
        {
            if(mode==9 && update)
            {
                compute.SetFloat("_PlateCameraX",camera.transform.position.x);
                compute.Dispatch(kernel,1,1,1);
            }
            RenderPipeline.SubmitRenderRequest(camera,request);
        }

        byte[] Capture(int mask,string image=null)
        {
            Shader.SetGlobalInteger("_PlateMask",mask);
            Draw();
            var read=AsyncGPUReadback.Request(rt,0);
            read.WaitForCompletion();
            Require(!read.hasError,"Readback");
            var pixels=read.GetData<Color32>();
            var result=new byte[W*H];
            for(int j=0;j<result.Length;j++)
            {
                var c=pixels[j];
                result[j]=(byte)(c.r>200 && c.b<40 ? 1 : c.b>200 && c.r<40 ? 2 : 0);
            }
            if(image!=null)
            {
                using var png=ImageConversion.EncodeNativeArrayToPNG(pixels,rt.graphicsFormat,W,H);
                File.WriteAllBytes(root+"/"+backend+"-"+mode+"-"+image+".png",png.ToArray());
            }
            return result;
        }

        readonly bool widePhase=Environment.GetCommandLineArgs().Contains("-widePhase");
        float Travel(int f) => f*(widePhase?.021173f:.002317f);
        System.Collections.IEnumerator Sweep(double gap)
        {
            byte[] previous=null;
            int count=widePhase && gap==authored?128:gap==authored?24:12;
            var reversed=new byte[count][];
            Configure(gap,true);
            Move(0,0);
            if(gap==0) CheckAttachment();
            Capture(3);
            for(int f=0;f<count;f++)
            {
                Move(Travel(f),!widePhase && gap==authored && f>=12?(f-11)*.003f:0);
                reversed[f]=Capture(3,gap==authored && f==0?"blue-red":null);
                if(widePhase && f%8==7) { yield return null; GC.Collect(); }
            }
            Configure(gap);
            for(int f=0;f<count;f++)
            {
                float x=Travel(f);
                float yaw=!widePhase && gap==authored && f>=12?(f-11)*.003f:0;
                Move(x,yaw);
                bool save=gap==authored && f==0;
                var r=Capture(1,save?"red":null);
                var b=Capture(2,save?"blue":null);
                var rb=Capture(3,save?"red-blue":null);
                var br=reversed[f];
                if(save)
                {
                    var p=plates[0];
                    Debug.Log($"D10 {backend} {mode} pos={p.transform.position} camera={camera.transform.position} viewport={camera.WorldToViewportPoint(p.transform.position)} enabled={p.enabled} forced={p.forceRenderingOff} visible={p.isVisible} pass={p.sharedMaterial.passCount} red={r.Count(x=>x==1)} blue={b.Count(x=>x==2)} mask={Shader.GetGlobalInteger("_PlateMask")}");
                    if(!r.Contains((byte)1) && camera.GetUniversalAdditionalCameraData().scriptableRenderer is UniversalRenderer renderer)
                    {
                        var old=renderer.depthPrimingMode;
                        try
                        {
                            renderer.depthPrimingMode=DepthPrimingMode.Disabled;
                            Debug.Log("D10 no priming control red="+Capture(1,"control").Count(x=>x==1));
                        }
                        finally {renderer.depthPrimingMode=old;}
                    }
                }
                int valid=0,wrong=0,rev=0,flips=0,temporal=0,common=0;
                for(int j=0;j<r.Length;j++)
                {
                    if(r[j]!=1 || b[j]!=2) {rb[j]=0;continue;}
                    Require(rb[j]!=0 && br[j]!=0,"Missing composite");
                    valid++;
                    if(rb[j]==2) wrong++;
                    if(br[j]==2) rev++;
                    if(rb[j]!=br[j]) flips++;
                    if(previous!=null && previous[j]!=0) { common++; if(previous[j]!=rb[j]) temporal++; }
                }
                Require(valid>=100 && (backend!="BRG" || group.CameraCullCount>0),$"Missing overlap {backend} {mode}: {valid}, red={r.Count(v=>v==1)}, blue={b.Count(v=>v==2)}, culls={group.CameraCullCount}");
                if(gap==0) Require(flips==valid && wrong==valid,$"Queue control failed {backend} {mode} {wrong}/{rev}/{valid}");
                if(!tilted && (mode==6 || mode==9) && gap>=.004) Require(wrong+rev==0,$"Ordering regression {backend} {mode} {gap}");
                scan.WriteLine(FormattableString.Invariant($"{backend},{mode},{gap:R},{f},{x:R},{yaw:R},{valid},{wrong},{rev},{flips},{temporal},{common},{group.CameraCullCount}"));
                previous=rb;
                reversed[f]=null;
                if(widePhase && f%8==7) { yield return null; GC.Collect(); }
            }
        }

        // Read the stored depth after opaque rendering, including D24 quantization.
        sealed class StoredDepth : ScriptableRenderPass
        {
            public RTHandle destination;
            public int copies;
            sealed class Copy { public TextureHandle source; public StoredDepth owner; }
            public override void RecordRenderGraph(RenderGraph graph,ContextContainer frameData)
            {
                using var builder=graph.AddRasterRenderPass<Copy>("D10 stored plate depth",out var copy);
                copy.source=frameData.Get<UniversalResourceData>().activeDepthTexture;
                copy.owner=this;
                builder.UseTexture(copy.source,AccessFlags.Read);
                builder.SetRenderAttachment(graph.ImportTexture(destination),0,AccessFlags.Write);
                builder.SetRenderFunc((Copy data,RasterGraphContext ctx)=>
                {
                    Blitter.BlitTexture(ctx.cmd,data.source,new Vector4(1,1,0,0),0,false);
                    data.owner.copies++;
                });
            }
        }

        IEnumerator SearchP50()
        {
            const int phases=32;
            using var samples=new StreamWriter(root+"/p50-samples.csv");
            using var summary=new StreamWriter(root+"/p50.csv"){AutoFlush=true};
            samples.WriteLine("backend,mode,gapM,phase,cameraX,pixelX,pixelY,frontCode,backCode,order");
            summary.WriteLine("backend,mode,format,step,gapM,ordered,equal,reversed,phases,rate,loM,hiM,status");
            var pass=new StoredDepth {renderPassEvent=RenderPassEvent.AfterRenderingOpaques,
                destination=RTHandles.Alloc(W,H,colorFormat:GraphicsFormat.R32_SFloat,filterMode:FilterMode.Point)};
            void Enqueue(ScriptableRenderContext context,Camera c)
            {
                if(c==camera) c.GetUniversalAdditionalCameraData().scriptableRenderer.EnqueuePass(pass);
            }
            int x=-1,y=-1;
            uint Sample(int mask)
            {
                int before=pass.copies,culls=group.CameraCullCount;
                Shader.SetGlobalInteger("_PlateMask",mask);
                Draw();
                var read=x<0 ? AsyncGPUReadback.Request(pass.destination.rt,0)
                    : AsyncGPUReadback.Request(pass.destination.rt,0,x,1,y,1,0,1);
                read.WaitForCompletion();
                Require(!read.hasError && pass.copies==before+1 && (backend!="BRG" || group.CameraCullCount>culls),
                    "D10 missing depth capture or cull");
                var data=read.GetData<float>();
                int index=0;
                if(x<0)
                {
                    long sx=0,sy=0,n=0;
                    for(int j=0;j<data.Length;j++)
                        if(data[j]>0) {sx+=j%W;sy+=j/W;n++;}
                    Require(n>=100 && n<W*H/2,"D10 invalid plate coverage");
                    x=(int)(sx/n);y=(int)(sy/n);
                    index=y*W+x;
                }
                float depth=data[index];
                Require(depth>0 && depth<1,"D10 missing plate at sample pixel");
                return mode==0 || mode==16 ? (uint)Math.Round(depth*16777215d) : read.GetData<uint>()[index];
            }
            RenderPipelineManager.beginCameraRendering+=Enqueue;
            try
            {
                foreach(string path in new[]{"Renderer","BRG"})
                foreach(int m in new[]{0,16,1,10})
                {
                    backend=path;mode=m;
                    SelectFormat();
                    Configure(0);
                    Move(0,0);
                    Shader.SetGlobalInteger("_PlateMask",3);
                    CheckAttachment();
                    // The front plate and the phase sequence are invariant across gap trials.
                    var front=new uint[phases];
                    for(int phase=0;phase<phases;phase++)
                    {
                        Move(phase*.021173f,0);
                        front[phase]=Sample(1);
                        Require(Sample(2)==front[phase],"D10 coplanar control failed");
                    }
                    yield return null;
                    double lo=0,hi=double.NaN,gap=authored;
                    int lowCount=0,highCount=phases;
                    bool nonMonotonic=false;
                    for(int step=0;step<32;step++)
                    {
                        Configure(gap);
                        int ordered=0,equal=0;
                        for(int phase=0;phase<phases;phase++)
                        {
                            float cameraX=phase*.021173f;
                            Move(cameraX,0);
                            uint back=Sample(2);
                            int order=front[phase].CompareTo(back);
                            if(order>0) ordered++;
                            if(order==0) equal++;
                            samples.WriteLine($"{path},{m},{gap:R},{phase},{cameraX:R},{x},{y},{front[phase]},{back},{order}");
                        }
                        samples.Flush();
                        if(ordered<lowCount || ordered>highCount) nonMonotonic=true;
                        if(ordered*2>=phases) {hi=gap;highCount=ordered;}
                        else {lo=gap;lowCount=ordered;}
                        bool done=lo>0 && hi-lo<=hi/256;
                        double next=double.IsNaN(hi)?gap*2:lo==0?gap/2:(lo+hi)/2;
                        bool limit=step==31 || next>1024 || next<1e-8;
                        string status=done?(nonMonotonic?"LocalBracketNonMonotonic":"Bracketed"):limit?"Unresolved":"Searching";
                        summary.WriteLine($"{path},{m},{rt.depthStencilFormat},{step},{gap:R},{ordered},{equal},{phases-ordered-equal},{phases},{(double)ordered/phases:R},{lo:R},{hi:R},{status}");
                        if(done) break;
                        Require(!limit,$"D10 P50 unresolved {path} {m}");
                        gap=next;
                        yield return null;
                    }
                }
            }
            finally
            {
                RenderPipelineManager.beginCameraRendering-=Enqueue;
                pass.destination.Release();
            }
        }

        IEnumerator Measure()
        {
            Open();
            yield return null;
            if(Environment.GetCommandLineArgs().Contains("-autoP50"))
            {
                var search=SearchP50();
                try { while(search.MoveNext()) yield return null; }
                finally { (search as IDisposable)?.Dispose(); }
                yield break;
            }
            if(!coverage)
            foreach(string path in new[]{"Renderer","BRG"})
            foreach(int m in tilted && !Modes.Contains(16)?new[]{0,1,6,10,11,12,13,14}:Modes)
            {
                if(widePhase && Environment.GetCommandLineArgs().Contains("-halfPhase"))
                {
                    bool second=Environment.GetCommandLineArgs().Contains("-secondPhase");
                    if((path=="BRG")!=second) continue;
                }
                backend=path;mode=m;
                SelectFormat();
                foreach(double gap in widePhase?new[]{0,authored}:new[]{0,authored,.0005,.001,.0015,.002,.003,.004,.008,.016,.032,.064,.128,.16,.192,.2,.224,.256,.512,1.0})
                {
                    var scanSteps=Sweep(gap);
                    while(scanSteps.MoveNext()) yield return null;
                    yield return null;
                }
            }
            if(tilted || widePhase) yield break;
            foreach(int layers in coverage?new[]{1,4,8}:new[]{0})
            {
            if(coverage) SetupCoverage(layers);
            for(int round=0;round<3;round++)
            foreach(string path in new[]{"Renderer","BRG"})
            for(int i=0;i<Modes.Length;i++)
            {
                int m=Modes[(i+round*3)%Modes.Length];
                backend=path;mode=m;
                SelectFormat();
                Configure(authored);
                Move(0,0);
                Shader.SetGlobalInteger("_PlateMask",3);
                CheckAttachment();
                if(coverage)
                {
                    var colors=Capture(3);
                    Require(colors.Count(v=>v!=0)==W*H,"Incomplete coverage");
                    File.AppendAllText(root+"/coverage.csv",$"{path},{mode},{round},{layers},{colors.Count(v=>v==1)},{colors.Count(v=>v==2)}\n");
                }
                foreach(string motion in coverage?new[]{"translate"+layers}:new[]{"still","translate","rotate"})
                {
                    Move(0,0); Draw();
                    var sampler=CustomSampler.Create($"D10.{backend}.{m}.{motion}.{round}",true);
                    var recorder=sampler.GetRecorder();
                    using var commands=new CommandBuffer();
                    var clock=new Stopwatch();
                    recorder.enabled=true;
                    try
                    {
                        int last=-1;
                        for(int f=0;f<92;f++)
                        {
                            while(last==Time.frameCount) yield return null;
                            last=Time.frameCount;
                            int blocks=recorder.gpuSampleBlockCount;
                            double gpu=recorder.gpuElapsedNanoseconds/1e6;
                            var culls=group.CameraCullCount;
                            int initialRows=uploadedRows;
                            commands.Clear();commands.BeginSample(sampler);Graphics.ExecuteCommandBuffer(commands);
                            long before=GC.GetAllocatedBytesForCurrentThread();
                            clock.Restart();
                            bool moving=coverage || motion=="translate";
                            Move(moving?Travel(f):0,motion=="rotate"?f*.0008f:0);
                            Draw(moving);
                            clock.Stop();
                            long bytes=GC.GetAllocatedBytesForCurrentThread()-before;
                            commands.Clear();commands.EndSample(sampler);Graphics.ExecuteCommandBuffer(commands);
                            int count=uploadedRows-initialRows;
                            Require(count==0,"Static depth rows updated during camera motion");
                            if(f>=12) timing.WriteLine(FormattableString.Invariant($"{backend},{mode},{motion},{f},{clock.Elapsed.TotalMilliseconds:R},{gpu:R},{blocks},{bytes},{count},{count*rows.stride},{(mode==9 && moving?1:0)},{group.CameraCullCount-culls},{round}"));
                            yield return null;
                        }
                    }
                    finally { recorder.enabled=false; }
                }
            }
            }
        }
        public void Dispose()
        {
            RenderPipelineManager.beginCameraRendering-=BindFormat;
            Shader.SetGlobalInteger("_PlateMask",0);
            if(group) group.enabled=false;
            if(repeated) UnityEngine.Object.DestroyImmediate(repeated);
            if(camera) camera.targetTexture=null;
            if(rt) UnityEngine.Object.DestroyImmediate(rt);
            foreach(var m in materials) if(m) UnityEngine.Object.DestroyImmediate(m);
            rows?.Dispose();prepared?.Dispose();table?.Dispose();
            foreach(var buffer in alternatives) buffer?.Dispose();
            if(originalFormat!=null) attachmentField.SetValue(activeRenderer,originalFormat);
            scan?.Dispose();timing?.Dispose();
        }
    }
}
