using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using Scalar = Omni.Logical.Scalar;

namespace Omni.Verification
{
    // Attach to an empty object in a verification scene, or invoke Run in batchmode.
    public sealed class DepthDistributionProbe : MonoBehaviour
    {
        const int Width = 1024;
        const int FirstExponent = -11, BinCount = 256, Exponents = 107;
        struct Entry
        {
            public int Whole;
            public float Fraction, Coefficient, Density;
        }

        // Two profiles, independent of the camera pose and number of test points.
        static Entry[] BuildTable(int mode)
        {
            var entries=new List<Entry>();
            foreach(double near in new[]{.0005,.3})
            {
                var m=new DepthDistribution(near);
                int bins=mode==11 || mode==13?1:mode==12 || mode==14?16:0;
                double density=mode<10?m.Density:(mode>=16?DepthDistribution.Intervals24:DepthDistribution.Codes)/
                    (DepthDistribution.Piece(m.L,bins)-DepthDistribution.Piece(near,bins));
                void Add(double index,double coefficient)
                {
                    int whole=checked((int)Math.Floor(index));
                    entries.Add(new Entry { Whole=whole, Fraction=(float)(index-whole),
                        Coefficient=(float)coefficient,Density=(float)density });
                }
                for(int e=FirstExponent;e<FirstExponent+Exponents;e++)
                {
                    double d=Math.Pow(2,e);
                    Add(m.TrialIndex(d,mode),mode<10?m.Density*.025*near/d:0);
                }
                for(int b=0;b<BinCount;b++)
                {
                    int n=bins==0?BinCount:bins;
                    if(mode==13 || mode==14)
                    {
                        int segment=b*n/BinCount;
                        Add(density*DepthDistribution.Piece(1+(double)b/BinCount,n),
                            density*n*Math.Log(1+1d/(n+segment)));
                    }
                    else Add(density*Math.Log(1+(double)b/n),density*n*Math.Log(1+1d/(n+b)));
                }
            }
            return entries.ToArray();
        }
        public static ComputeBuffer CreateTableBuffer(int mode=6)
        {
            Entry[] entries = BuildTable(mode);
            var buffer = new ComputeBuffer(entries.Length,16);
            try { buffer.SetData(entries); return buffer; }
            catch { buffer.Dispose(); throw; }
        }
        [SerializeField] Shader shader;
        [SerializeField] ComputeShader prepare;
        Texture2D preview;
        void Start() => preview = Measure(shader,prepare);
        void OnGUI()
        {
            if (preview) GUI.DrawTexture(new Rect(8,8,Screen.width-16,Screen.height/2),preview);
        }
        void OnDestroy() => Free(preview);
        static void Free(UnityEngine.Object o)
        {
            if (!o) return;
            if (Application.isPlaying) Destroy(o);
            else DestroyImmediate(o);
        }
#if UNITY_EDITOR
        public static void Run()
        {
            var scene = UnityEditor.SceneManagement.EditorSceneManager.OpenPreviewScene(
                "Assets/Developer/Verification/Core/Fixtures/Depth/D09_DepthDistribution.unity");
            try
            {
                var probe = scene.GetRootGameObjects().Single().GetComponent<DepthDistributionProbe>();
                Free(Measure(probe.shader,probe.prepare));
            }
            finally { UnityEditor.SceneManagement.EditorSceneManager.ClosePreviewScene(scene); }
        }
#endif

        struct Row
        {
            public Vector4 Projection, Anchor, Scale;
            public uint Code;
            public float Reserved, Phase, TableOffset;
        }

        sealed class Point
        {
            public readonly double D;
            public readonly DepthDistribution Model;
            public readonly List<DepthGapSearch.Sample> Scan = new List<DepthGapSearch.Sample>();
            public DepthGapSearch Search;
            public Scalar Actual;
            public readonly double Phase;
            public Point(double d, double phase)
            {
                D = d;
                Phase = phase;
                Model = new DepthDistribution(d < .3 ? .0005 : .3);
            }
            public float Place(Scalar gap)
            {
                var m = Model;
                if (!Scalar.TryFromDouble(D, out var front) ||
                    !Scalar.TryFromDouble(Phase * D, out var offset) ||
                    !DepthPlatePlacement.TryPlace(front, offset, gap, out var pair) ||
                    pair.ActualGap != gap || !gap.TryToDouble(out var delta) ||
                    D * (1 + Phase + .000128) + delta >= m.L)
                    throw new InvalidOperationException("Invalid plate placement at " + D);
                Actual = gap;
                return (float)(delta / D);
            }
            public Row Prepare(int mode)
            {
                var m=Model;
                double i = mode>=6 ? 0 : m.Index(D);
                double density = m.Density, factor = .025*m.N/D;
                if (mode==4)
                {
                    density = DepthDistribution.Codes / Math.Log((1+m.L*m.Scale)/(1+m.N*m.Scale));
                    i = density * Math.Log((1+D*m.Scale)/(1+m.N*m.Scale));
                    factor = D*m.Scale/(1+D*m.Scale);
                }
                double exponent = Math.Floor(Math.Log(D,2));
                double mantissa=D/Math.Pow(2,exponent);
                return new Row {
                    Projection = new Vector4((float)m.A,(float)m.B,(float)m.Near,(float)m.Far),
                    Anchor = new Vector4((float)mantissa,(float)(i-Math.Floor(i)),(float)density,(float)factor),
                    Scale = new Vector4((float)exponent,(float)Math.Log(m.Scale,2),(float)i,(float)(mantissa-(float)mantissa)),
                    TableOffset = D<.3 ? 0 : Exponents+BinCount,
                    Code = 0x3f800000u - (uint)i, Reserved=0, Phase = (float)Phase
                };
            }
        }

        static Texture2D Measure(Shader shader,ComputeShader prepare)
        {
            if (!shader || !shader.isSupported || !SystemInfo.usesReversedZBuffer)
                throw new InvalidOperationException("Supported shader and reversed Z required.");
            var dir = Path.Combine(Application.isEditor ? "TestResults/D32Lab" : Application.persistentDataPath,
                DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff"));
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir,"device.txt"), Application.unityVersion+" "+SystemInfo.graphicsDeviceName+" "+SystemInfo.graphicsDeviceVersion);
            using var log = new StreamWriter(Path.Combine(dir,"scan.csv"));
            using var summary = new StreamWriter(Path.Combine(dir,"gpu.csv"));
            using var timings = new StreamWriter(Path.Combine(dir,"timing.csv"));
            timings.WriteLine("mode,moving,iteration,draws,pixelsPerDraw,submitMs,syncTotalMs,managedThreadBytes,changedPhaseBytes,staticRowBytesPerBatch");
            log.WriteLine("mode,m,phase,step,gap,frontFirstWrong,backFirstWrong,ties,orderDependent,pixels,frontBits,backBits,zFront,zBack,zTies,phaseFlips,codeErrors,maxCodeError,zReversed,depthReversed");
            summary.WriteLine("mode,m,phase,status,closestGap,rate,narrow,wide,stable0,at001,at01,at10,format,separatedRate,observations");
            var previous = RenderTexture.active;
            Texture2D image = null;
            try
            {
                using var shared=CreateTableBuffer();
                bool secants=Environment.GetCommandLineArgs().Contains("-d32Secants");
                bool h2=Environment.GetCommandLineArgs().Contains("-commonH2");
                foreach(int mode in h2 ? new[]{0,1,10,16,17} : Enumerable.Range(secants?10:0,secants?6:10).ToArray())
                {
                    using var trial=mode>=10 && mode!=15?CreateTableBuffer(mode):null;
                    var table=trial??shared;
                    var points = DepthDistribution.Samples().SelectMany(d => new[] {new Point(d,0),new Point(d,.00003125),new Point(d,.0000625)}).ToArray();
                    int height = points.Length;
                    var format = mode == 0 || mode>=16 ? GraphicsFormat.D24_UNorm_S8_UInt : GraphicsFormat.D32_SFloat;
                    var rt = new RenderTexture(new RenderTextureDescriptor(Width,height) {
                        graphicsFormat=GraphicsFormat.R32G32B32A32_SFloat,depthStencilFormat=format,msaaSamples=1 });
                    var copy = new RenderTexture(Width,height,0,RenderTextureFormat.ARGBFloat,RenderTextureReadWrite.Linear);
                    var mat = new Material(shader);
                    using var buffer = new ComputeBuffer(height,64);
                    using var gaps = new ComputeBuffer(height,4);
                    using var prepared = new ComputeBuffer(height,64);
                    try
                    {
                        if (!rt.Create() || !copy.Create() || rt.depthStencilFormat != format)
                            throw new InvalidOperationException("Actual attachment " + rt.depthStencilFormat);
                        mat.SetBuffer("_Rows",mode==9 ? prepared : buffer);
                        mat.SetBuffer("_Gaps",gaps);
                        mat.SetBuffer("_DistributionTable",table);
                        mat.SetInteger("_Mode",mode);
                        mat.SetFloat("_CameraPhase",0);
                        buffer.SetData(points.Select(p=>p.Prepare(mode)).ToArray());
                        int kernel = prepare.FindKernel("Prepare");
                        void Dispatch(float phase)
                        {
                            if(mode!=9) return;
                            prepare.SetFloat("_CameraPhase",phase);
                            prepare.Dispatch(kernel,(height+63)/64,1,1);
                        }
                        if(mode==9)
                        {
                            prepare.SetInt("_Count",height);
                            prepare.SetBuffer(kernel,"_Rows",buffer);
                            prepare.SetBuffer(kernel,"_Prepared",prepared);
                            prepare.SetBuffer(kernel,"_DistributionTable",table);
                            Dispatch(0);
                        }
                        void Profile()
                        {
                            // End each batch with the same blocking read. This is not a GPU timestamp.
                            var timer = new System.Diagnostics.Stopwatch();
                            int phase=Shader.PropertyToID("_CameraPhase");
                            for(int moving=0;moving<2;moving++)
                            for(int trial=-1;trial<5;trial++)
                            {
                                long start=GC.GetAllocatedBytesForCurrentThread();
                                timer.Restart();
                                Graphics.SetRenderTarget(rt);
                                for(int frame=0;frame<16;frame++)
                                {
                                    GL.Clear(true,true,Color.clear,1);
                                    if(moving!=0)
                                    {
                                        mat.SetFloat(phase,frame*1e-6f);
                                        Dispatch(frame*1e-6f);
                                    }
                                    for(int back=0;back<2;back++)
                                    {
                                        mat.SetInteger("_Back",back);
                                        if(!mat.SetPass(0)) throw new InvalidOperationException("Timing pass");
                                        Graphics.DrawProceduralNow(MeshTopology.Triangles,3);
                                    }
                                }
                                double submit=timer.Elapsed.TotalMilliseconds;
                                var read=AsyncGPUReadback.Request(rt,0,0,1,0,1,0,1);
                                read.WaitForCompletion();
                                timer.Stop();
                                long allocated=GC.GetAllocatedBytesForCurrentThread()-start;
                                if(read.hasError || read.GetData<Vector4>()[0].w<=0) throw new InvalidOperationException("Timing read");
                                if(trial>=0) timings.WriteLine(FormattableString.Invariant($"{mode},{moving},{trial},32,{Width*height},{submit:R},{timer.Elapsed.TotalMilliseconds:R},{allocated},{64*moving},0"));
                            }
                            mat.SetFloat(phase,0);
                            Dispatch(0);
                        }
                        Vector4[] Capture(params int[] order)
                        {
                            Graphics.SetRenderTarget(rt);
                            GL.Clear(true,true,Color.clear,1);
                            foreach (int back in order)
                            {
                                mat.SetInteger("_Back",back);
                                if (!mat.SetPass(0)) throw new InvalidOperationException("Plate pass");
                                Graphics.DrawProceduralNow(MeshTopology.Triangles,3);
                            }
                            Graphics.SetRenderTarget(copy);
                            mat.SetTexture("_Depth",rt,RenderTextureSubElement.Depth);
                            mat.SetTexture("_Color",rt,RenderTextureSubElement.Color);
                            if (!mat.SetPass(1)) throw new InvalidOperationException("Read pass");
                            Graphics.DrawProceduralNow(MeshTopology.Triangles,3);
                            var read = AsyncGPUReadback.Request(copy);
                            read.WaitForCompletion();
                            if (read.hasError) throw new InvalidOperationException("Readback");
                            return read.GetData<Vector4>().ToArray();
                        }
                        var gapValues = new float[height];
                        const int end = 31;
                        for (int step=12;step<=end+96;step++)
                        {
                            bool active=false;
                            for(int j=0;j<height;j++)
                            {
                                var p=points[j];
                                if (step>end && p.Search.Status!=DepthGapSearch.Outcome.Measuring) continue;
                                var gap = Scalar.Zero;
                                if (step<=end && !Scalar.TryFromDouble(p.D*Math.Pow(2,-step),out gap)) throw new ArithmeticException();
                                gapValues[j]=p.Place(step<=end ? gap : p.Search.Requested);
                                active=true;
                            }
                            if (!active) break;
                            gaps.SetData(gapValues);
                            if(step==25) Profile();
                            var front=Capture(0);
                            var back=Capture(1);
                            var ab=Capture(0,1);
                            var ba=Capture(1,0);
                            for(int j=0;j<height;j++)
                            {
                                var p=points[j];
                                if (step>end && p.Search.Status!=DepthGapSearch.Outcome.Measuring) continue;
                                int wrong=0, reverse=0, ties=0, order=0, zTies=0, flips=0, errors=0, maxError=0;
                                int start=j*Width;
                                int zReversed=0, depthReversed=0;
                                p.Actual.TryToDouble(out double actual);
                                for(int k=start;k<start+Width;k++)
                                {
                                    if (front[k].x!=1 || back[k].y!=1 || ab[k].x+ab[k].y!=1 || ba[k].x+ba[k].y!=1 ||
                                        !(front[k].w>0 && back[k].w>0))
                                        throw new InvalidOperationException($"Missing plate {mode} {step} {k}");
                                    if (front[k].w==back[k].w) ties++;
                                    if (front[k].z==back[k].z) zTies++;
                                    if (front[k].z>back[k].z) zReversed++;
                                    if (front[k].w<back[k].w) depthReversed++;
                                    if (step<=end && j%3!=0 && ab[k-Width].y!=ab[k].y) flips++;
                                    if (mode==3 || (mode>=5 && mode!=8))
                                    {
                                        double d=p.D*(1+p.Phase+(k-start+.5)*.000128/Width);
                                        int ReadCode(float value) => mode>=16 ? (int)Math.Round(value*16777215d) : BitConverter.SingleToInt32Bits(value);
                                        int top=mode>=16?16777215:0x3f800000;
                                        int ef=top-(int)Math.Round(p.Model.TrialIndex(d,mode));
                                        int eb=top-(int)Math.Round(p.Model.TrialIndex(d+actual,mode));
                                        int error=Math.Max(Math.Abs(ef-ReadCode(front[k].w)),
                                            Math.Abs(eb-ReadCode(back[k].w)));
                                        if (error>0) errors++;
                                        maxError=Math.Max(maxError,error);
                                    }
                                    if (ab[k].y==1) wrong++;
                                    if (ba[k].y==1) reverse++;
                                    if (ab[k].y!=ba[k].y) order++;
                                }
                                int f=BitConverter.SingleToInt32Bits(front[start].w), b=BitConverter.SingleToInt32Bits(back[start].w);
                                int phaseFlips=step<=end && j%3!=0 ? flips : -1;
                                if ((mode!=3 && mode<5) || mode==8) errors=maxError=-1;
                                if (depthReversed!=reverse || order!=ties || wrong!=ties+reverse)
                                    throw new InvalidOperationException($"Depth comparison mismatch {mode} {step} {j}");
                                log.WriteLine(FormattableString.Invariant($"{mode},{p.D:R},{p.Phase:R},{step},{actual:R},{wrong},{reverse},{ties},{order},{Width},{f:X8},{b:X8},{front[start].z:R},{back[start].z:R},{zTies},{phaseFlips},{errors},{maxError},{zReversed},{depthReversed}"));
                                int unresolved=ties+depthReversed;
                                if(step<=end) p.Scan.Add(new DepthGapSearch.Sample(p.Actual,unresolved,Width));
                                else p.Search.Observe(p.Actual,unresolved,Width);
                                if(step==end) p.Search=DepthGapSearch.FromScan(p.Scan,expand:true);
                            }
                            if(step==end || step==15)
                            {
                                mat.SetFloat("_Test",(int)CompareFunction.Less);
                                var strict=Capture(1,0);
                                mat.SetFloat("_Test",(int)CompareFunction.LessEqual);
                                int mismatch=0;
                                for(int k=0;k<strict.Length;k++) if(strict[k].y!=ab[k].y) mismatch++;
                                File.AppendAllText(Path.Combine(dir,"strict.txt"),$"{mode} {step} mismatch={mismatch}/{strict.Length}\n");
                            }
                            if(step==end || step==21 || step==25)
                                Save(dir,mode,step,height,ab,ref image);
                        }
                        Save(dir,mode,99,height,Capture(0,1),ref image);
                        foreach(var p in points)
                        {
                            var s=p.Search;
                            double Gap(DepthGapSearch.Sample? sample) => sample.HasValue && sample.Value.Gap.TryToDouble(out var g) ? g : double.NaN;
                            double Stable(double rate)
                            {
                                double result=double.NaN;
                                foreach(var sample in s.History.OrderByDescending(x=>x.Gap.TryToDouble(out var v)?v:0))
                                {
                                    if(sample.Rate>rate) break;
                                    result=Gap(sample);
                                }
                                return result;
                            }
                            summary.WriteLine(FormattableString.Invariant($"{mode},{p.D:R},{p.Phase:R},{s.Status},{Gap(s.Closest):R},{s.Closest?.Rate:R},{Gap(s.Narrow):R},{Gap(s.Wide):R},{Stable(0):R},{Stable(.001):R},{Stable(.01):R},{Stable(.1):R},{rt.depthStencilFormat},{1-s.Closest?.Rate:R},{s.History.Count}"));
                        }
                        summary.Flush();
                        log.Flush();
                    }
                    finally { RenderTexture.active=previous; Free(rt); Free(copy); Free(mat); }
                }
                Debug.Log("Depth distribution: "+dir);
                return image;
            }
            catch { Free(image); throw; }
        }

        static void Save(string dir,int mode,int step,int height,Vector4[] pixels,ref Texture2D image)
        {
            if(!image) image=new Texture2D(Width,height,TextureFormat.RGB24,false,true);
            image.SetPixels32(Array.ConvertAll(pixels,v=>v.x==1 ? new Color32(24,152,193,255) : new Color32(246,81,37,255)));
            image.Apply();
            File.WriteAllBytes(Path.Combine(dir,$"order-{mode}-{step}.png"),image.EncodeToPNG());
        }
    }
}
