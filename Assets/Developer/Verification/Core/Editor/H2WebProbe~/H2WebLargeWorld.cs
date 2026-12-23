using System;
using System.Collections;
using System.Linq;
using Omni;
using Omni.Verification;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

// Development player only. Read the camera packet while URP still owns the active attachment.
public sealed partial class H2WebLargeWorld : MonoBehaviour
{
    public Shader lit;
    public UniversalRendererData rendererData;
    public Camera eye;
    public bool passed;
    public string phaseMode;
    public string reachGroup;
    bool phaseDone;

    DepthPhaseGrid Grid(string mode, bool radial)
    {
        if (!radial) return new DepthPhaseGrid(mode,50000,eye.nearClipPlane,eye.farClipPlane,0);
        if (!RadialGlobalRenderSystem.TryGetSharedCameraPacket(eye.GetEntityId(),out var packet))
            throw new InvalidOperationException("Missing phase configuration");
        return new DepthPhaseGrid(mode,50000,packet.LogicalNearClip,packet.LogicalFarClip,
            eye.GetComponent<RadialCamera>().EffectiveLog2ViewScale);
    }

    void SetOffset(float x, bool radial)
    {
        if (!radial) { eye.transform.localPosition=Vector3.right*x; return; }
        var pose=eye.GetComponent<Omni.Logical.Transform>();
        if (!Omni.Logical.Scalar.TryFromDouble(x,out var offset)) throw new ArithmeticException();
        pose.LocalPosition=new Omni.Logical.Vector3(offset,Omni.Logical.Scalar.Zero,Omni.Logical.Scalar.Zero);
        pose.SyncUnityTransform();
    }

    sealed class Observe : ScriptableRenderPass
    {
        public GraphicsFormat active;
        public Vector4 range;
        public int count;
        public override void RecordRenderGraph(RenderGraph graph, ContextContainer frame)
        {
            active = graph.GetRenderTargetInfo(frame.Get<UniversalResourceData>().activeDepthTexture).format;
            var camera = frame.Get<UniversalCameraData>().camera;
            range = RadialGlobalRenderSystem.TryGetSharedCameraPacket(camera.GetEntityId(), out var packet)
                ? packet.LinearDepthRange : Vector4.zero;
            count++;
        }
    }
    readonly Observe observe = new Observe { renderPassEvent = RenderPassEvent.AfterRenderingOpaques };
    void Begin(ScriptableRenderContext context, Camera camera)
    {
        if (camera == eye) eye.GetUniversalAdditionalCameraData().scriptableRenderer.EnqueuePass(observe);
    }

    public IEnumerator Measure()
    {
        var roots = gameObject.scene.GetRootGameObjects();
        var parent = roots.Single(o => o.name == "PrecisionProbe").transform;
        var shift = eye.GetComponent<FloatingOriginShift>();
        if (shift.ShiftCount == 0) shift.ShiftIfNeeded();
        var red = parent.Find("Red_5e4_1e-6").GetComponent<MeshRenderer>();
        var blue = parent.Find("Blue_5e4_1e-6").GetComponent<MeshRenderer>();
        double gap = (double)blue.transform.localPosition.x - red.transform.localPosition.x;
        if (shift.ShiftCount != 1 || parent.position != Vector3.zero || eye.transform.position != Vector3.zero ||
            red.transform.localPosition.x != 50000 || gap != .05078125 || !lit || !lit.isSupported)
        {
            Debug.LogError($"H2_WEB_LW_INVALID shift={shift.ShiftCount} root={parent.position} eye={eye.transform.position} gap={gap:R} lit={lit}");
            yield break;
        }
        foreach (var r in roots.SelectMany(o => o.GetComponentsInChildren<Renderer>(true)))
            if (r != red && r != blue) r.gameObject.SetActive(false);
        eye.clearFlags = CameraClearFlags.SolidColor;
        eye.backgroundColor = Color.black;
        eye.allowMSAA = eye.allowHDR = eye.useOcclusionCulling = false;
        eye.aspect = 1280f / 720;
        var data = eye.GetUniversalAdditionalCameraData();
        data.SetRenderer(0);
        data.renderPostProcessing = false;
        data.antialiasing = AntialiasingMode.None;
        var front = red.material;
        var back = blue.material;
        red.gameObject.layer = 0;
        blue.gameObject.layer = 1;
        var origin=red.transform.localPosition;
        var dimensions=red.transform.localScale;
        var mask=new byte[1280*720];
        (int overlap,int wrongA,int wrongB,int reversed,bool ok) sample=default;
        IEnumerator ReadPlates(RenderTexture target, GraphicsFormat format, bool radial, bool capture)
        {
            int reversed=0;
            Array.Clear(mask,0,mask.Length);
            int overlap=0, wrongA=0, wrongB=0;
            bool ok = true;
            for (int view=0; view<4; view++)
            {
                eye.cullingMask = view==0 ? 1 : view==1 ? 2 : 3;
                if (radial && UseBrg) PrepareBrg(red,blue,view);
                else
                {
                    red.sharedMaterial.renderQueue = view==3 ? 2010 : 2000;
                    blue.sharedMaterial.renderQueue = view==3 ? 2000 : 2010;
                }
                if (radial)
                {
                    RadialGlobalRenderSystem.NotifyRendererCompatibilityChanged(red);
                    RadialGlobalRenderSystem.NotifyRendererCompatibilityChanged(blue);
                }
                int count = observe.count;
                eye.enabled = true;
                yield return new WaitForEndOfFrame();
                eye.enabled = false;
                if (radial && UseBrg) CheckBrg(red,blue,view,format);
                else if (red.forceRenderingOff || blue.forceRenderingOff)
                    throw new InvalidOperationException("Unexpected Renderer suppression");
                var read = AsyncGPUReadback.Request(target,0);
                double end = Time.realtimeSinceStartupAsDouble + 15;
                while (!read.done && Time.realtimeSinceStartupAsDouble < end) yield return null;
                int tag = radial ? (int)OmniCameraDepthSampling.H2Encoding(format) : 0;
                if (!read.done || read.hasError || observe.count != count+1 || observe.active != format ||
                    observe.range.z != tag || (radial && observe.range.w <= 0))
                {
                    Debug.LogError($"H2_WEB_LW_INVALID radial={radial} requested={format} active={observe.active} range={observe.range} count={observe.count-count} read={read.done}");
                    ok=false;
                    break;
                }
                var pixels = read.GetData<Color32>();
                if (capture && view >= 2)
                {
                    using var png = ImageConversion.EncodeNativeArrayToPNG(pixels, target.graphicsFormat,1280,720);
                    string encoded = Convert.ToBase64String(png.ToArray());
                    const int chunk = 2048;
                    for (int offset = 0; offset < encoded.Length; offset += chunk)
                        Debug.Log($"H2_WEB_LW_PNG radial={radial} requested={format} view={view} offset={offset} size={encoded.Length} data={encoded.Substring(offset, Math.Min(chunk,encoded.Length-offset))}");
                }
                for (int i=0;i<mask.Length;i++)
                {
                    Color32 p = pixels[i];
                    bool r=p.r>50 && p.r>2*p.b, b=p.b>50 && p.b>2*p.r;
                    if (view==0 && b || view==1 && r) ok=false;
                    if (view==0 && r) mask[i]=1;
                    if (view==2 && b && mask[i]==2) mask[i]=3;
                    if (view==1 && b && mask[i]==1) { mask[i]=2; overlap++; }
                    if (view>=2 && mask[i]>=2)
                    {
                        if (!r && !b) ok=false;
                        if (view==3 && b && mask[i]==3) reversed++;
                        if (b) { if (view==2) wrongA++; else wrongB++; }
                    }
                }
            }
            sample=(overlap,wrongA,wrongB,reversed,ok);
        }

        double Place(double distance,double testGap,bool radial)
        {
            double actual;
            if (radial)
            {
                var pose = blue.GetComponent<Omni.Logical.Transform>();
                var near = red.GetComponent<Omni.Logical.Transform>().LocalPosition.X;
                var pos = pose.LocalPosition;
                if (!Omni.Logical.Scalar.TryFromDouble(testGap, out var delta) ||
                    !Omni.Logical.Scalar.TryAdd(near, delta, out var x)) throw new ArithmeticException();
                pose.LocalPosition = new Omni.Logical.Vector3(x,pos.Y,pos.Z);
                pose.SyncUnityTransform();
                if (!Omni.Logical.Scalar.TrySubtract(pose.LocalPosition.X, near, out var placed) ||
                    !placed.TryToDouble(out actual)) throw new ArithmeticException();
            }
            else
            {
                var pos = blue.transform.localPosition;
                pos.x = (float)(distance + testGap);
                blue.transform.localPosition = pos;
                actual = (double)blue.transform.localPosition.x-distance;
            }
            return actual;
        }

        Omni.Logical.Scalar Scalar(double value)
        {
            if (!Omni.Logical.Scalar.TryFromDouble(value,out var result)) throw new ArithmeticException();
            return result;
        }

        void AtDistance(double meters,bool radial)
        {
            double scale=meters/50000;
            foreach (var plate in new[]{red,blue})
            {
                if (radial)
                {
                    var pose=plate.GetComponent<Omni.Logical.Transform>();
                    pose.LocalPosition=new Omni.Logical.Vector3(Scalar(meters),Scalar(origin.y*scale),Scalar(origin.z*scale));
                    pose.LocalScale=new Omni.Logical.Vector3(Scalar(dimensions.x*scale),Scalar(dimensions.y*scale),Scalar(dimensions.z*scale));
                    pose.SyncUnityTransform();
                }
                else
                {
                    plate.transform.localPosition=new Vector3((float)meters,(float)(origin.y*scale),(float)(origin.z*scale));
                    plate.transform.localScale=dimensions*(float)scale;
                }
            }
        }

        int reachCount=0;
        IEnumerator Reach(RenderTexture target,GraphicsFormat format,bool radial,string mode)
        {
            var grid=Grid(mode,radial);
            double offset=Math.Max(Math.Abs(origin.y/dimensions.y),Math.Abs(origin.z/dimensions.z));
            double logStep=radial ? observe.range.y : 0;
            Debug.Log($"H2_WEB_REACH_CONFIG {mode},{grid.Near:R},{grid.Far:R},{logStep:R},{offset:R}");
            foreach (var requested in WebReachSearch.Gaps)
            {
                var search=new WebReachSearch(mode,requested,grid.Near,grid.Far,logStep,offset);
                while (!search.Finished)
                {
                    double distance=search.Distance;
                    AtDistance(search.Request,radial);
                    double actual=Place(distance,requested,radial);
                    yield return null;
                    yield return ReadPlates(target,format,radial,false);
                    var (pixels,a,b,reverse,ok)=sample;
                    if (!ok) throw new InvalidOperationException("Invalid reach rendering");
                    search.Observe(actual,pixels,a,b,reverse);
                    Debug.Log($"H2_WEB_REACH_POINT {mode},{requested:R},{actual:R},{distance:R},{pixels},{a},{b},{reverse},{search.Pass:R},{search.Fail:R},{search.State}");
                }
                reachCount++;
            }
            AtDistance(50000,radial);
            Place(50000,gap,radial);
            yield return null;
        }
        int completed = 0;
        RenderPipelineManager.beginCameraRendering += Begin;
        try
        {
            foreach (bool radial in new[] { false, true })
            {
                if (radial)
                {
                    front.shader = back.shader = lit;
                    foreach (var root in roots)
                        foreach (var t in root.GetComponentsInChildren<Transform>(true))
                            if (!t.TryGetComponent<Omni.Logical.Transform>(out _)) Omni.Logical.Transform.AddTo(t.gameObject);
                    eye.gameObject.AddComponent<RadialCamera>();
                }
                Debug.Log($"H2_WEB_LW_SOURCE radial={radial} shader={front.shader.name} passes={front.passCount} face={OmniFacePlaneCapability.UsesFacePlaneSubShader(front)} gap={gap:R}");
                var formats=new[] { GraphicsFormat.D32_SFloat_S8_UInt, GraphicsFormat.D24_UNorm_S8_UInt, GraphicsFormat.D16_UNorm };
                if (reverseTiming) Array.Reverse(formats);
                foreach (var format in formats)
                {
                    rendererData.depthAttachmentFormat = rendererData.depthTextureFormat = (DepthFormat)format;
                    rendererData.SetDirty();
                    var target = new RenderTexture(new RenderTextureDescriptor(1280,720) {
                        graphicsFormat=QualitySettings.activeColorSpace==ColorSpace.Gamma
                            ? GraphicsFormat.R8G8B8A8_UNorm : GraphicsFormat.R8G8B8A8_SRGB,
                        depthStencilFormat=format, msaaSamples=1 });
                    try
                    {
                        if (!target.Create() || target.depthStencilFormat != format ||
                            (GraphicsFormat)rendererData.depthAttachmentFormat != format ||
                            (GraphicsFormat)rendererData.depthTextureFormat != format)
                        {
                            Debug.LogError($"H2_WEB_LW_UNAVAILABLE requested={format} selected={rendererData.depthAttachmentFormat} target={target.depthStencilFormat}");
                            continue;
                        }
                        eye.targetTexture = target;
                        int bits=format==GraphicsFormat.D16_UNorm ? 16 : format==GraphicsFormat.D24_UNorm_S8_UInt ? 24 : 32;
                        string mode=radial ? "d"+bits : bits==32 ? "standard" : "standard"+bits;
                        for (int pass=0; pass<(phaseMode==mode ? 2 : 1); pass++)
                        {
                            bool phase=pass==1;
                            var grid=phase ? Grid(mode,radial) : null;
                            if (phase)
                            {
                                Debug.Log("H2_WEB_PHASE_GRID "+grid.Record());
                                if (grid.State!="Ready") { phaseDone=grid.State=="ClearCodeLimit"; break; }
                            }
                            var errors=new double[phase ? DepthPhaseGrid.Count : 1];
                            var weights=new int[errors.Length];
                            var replay=new DepthPhaseReplay();
                            bool irregular=false;
                            bool orderVerified = false;
                            double testGap=0, low=0, high=double.NaN, lowError=.5, highError=0;
                            double quantum=BitConverter.Int32BitsToSingle(BitConverter.SingleToInt32Bits(50000f)+1)-50000d;
                            for (int step=0;step<32;step++)
                            {
                                int fixedOverlap=0, fixedA=0, fixedB=0;
                                bool valid=false;
                                double actual=Place(50000,testGap,radial);
                                var inputs = new System.Collections.Generic.HashSet<Vector4>();
                                for (int point=0;point<errors.Length;point++)
                                {
                                    if (phase)
                                    {
                                        SetOffset(grid.Offset[point], radial);
                                        yield return null;
                                    }
                                    yield return ReadPlates(target,format,radial,!phase && step==1);
                                    var (overlap,wrongA,wrongB,reversed,ok)=sample;
                                    ok &= overlap>=100;
                                    if (!phase)
                                    {
                                        fixedOverlap=overlap;
                                        fixedA=wrongA;
                                        fixedB=wrongB;
                                        valid=ok;
                                        break;
                                    }
                                    Vector4 input = eye.worldToCameraMatrix.GetColumn(3);
                                    if (radial)
                                    {
                                        if (!RadialGlobalRenderSystem.TryGetSharedCameraPacket(eye.GetEntityId(),out var packet) ||
                                            !packet.HasLogicalCenter) throw new InvalidOperationException("Missing camera packet");
                                        input=packet.OriginRelative;
                                    }
                                    if (!ok || !inputs.Add(input) || step==0 && (wrongA!=overlap || wrongB!=0))
                                        throw new InvalidOperationException($"Invalid phase {mode}/{step}/{point} overlap={overlap} unique={inputs.Count}");
                                    errors[point]=DepthErrorMetric.Average(overlap,wrongA,wrongB);
                                    weights[point]=overlap;
                                    Debug.Log($"H2_WEB_PHASE_POINT {mode},{step},{point},{grid.Offset[point]:R},{input.x:R},{input.y:R},{input.z:R},{input.w:R},{overlap},{wrongA},{wrongB},{reversed}");
                                }
                                if (phase)
                                {
                                    var stats=DepthPhaseSummary.Calculate(errors,weights);
                                    irregular |= stats.Mean>lowError || stats.Mean<highError;
                                    if (stats.Mean>DepthErrorMetric.Primary) { low=actual; lowError=stats.Mean; }
                                    else { high=actual; highError=stats.Mean; }
                                    bool resolved=low>0 && high-low<=high/256;
                                    string status=step==0 ? "Control" : !radial && high-low<=quantum ? "FloatInputLimit" :
                                        !resolved ? "Searching" : irregular ? "NonMonotonic" : "Bracketed";
                                    replay.Verify(step,actual,stats.Mean,low,high,status,!radial,50000);
                                    Debug.Log($"H2_WEB_PHASE_SCAN {mode},{step},{actual:R},{stats.Mean:R},{stats.Weighted:R},{stats.Median:R},{stats.Best:R},{stats.Worst:R},{stats.P90:R},{stats.P95:R},{stats.P99:R},{stats.Variance:R},{low:R},{high:R},{status}");
                                    if (replay.Finished) { phaseDone=true; break; }
                                    testGap=step==0 ? (radial ? grid.Step*.5 : quantum) :
                                        double.IsNaN(high) ? 2*low : .5*(low+high);
                                    continue;
                                }
                                if (step == 0)
                                {
                                    bool order = valid && fixedA == fixedOverlap && fixedB == 0;
                                    Debug.Log($"H2_WEB_LW_CONTROL radial={radial} requested={format} overlap={fixedOverlap} wrongA={fixedA} wrongB={fixedB} order={order}");
                                    orderVerified = order;
                                    testGap = gap;
                                    continue;
                                }
                                valid &= orderVerified;
                                if (step == 1)
                                    Debug.Log($"H2_WEB_LW_RESULT radial={radial} requested={format} selected={rendererData.depthAttachmentFormat} target={target.depthStencilFormat} active={observe.active} tag={observe.range.z} overlap={fixedOverlap} wrongA={fixedA} wrongB={fixedB} passed={valid}");
                                if (!valid || actual <= low || actual >= high) break;
                                double error=DepthErrorMetric.Average(fixedOverlap,fixedA,fixedB);
                                if (error>lowError || error<highError)
                                {
                                    Debug.LogError($"H2_WEB_LW_INVALID nonmonotonic {format} gap={actual:R} error={error:R}");
                                    break;
                                }
                                if (error<=DepthErrorMetric.Primary) { high=actual; highError=error; }
                                else { low=actual; lowError=error; }
                                Debug.Log($"H2_WEB_LW_SAMPLE radial={radial} requested={format} step={step} gap={actual:R} overlap={fixedOverlap} wrongA={fixedA} wrongB={fixedB} error={error:R}");
                                bool limited=!radial && high-low<=quantum;
                                bool bracket=low>0 && high-low<=high/256;
                                bool exhausted=double.IsNaN(high) && actual>=2500;
                                if (limited || bracket || exhausted)
                                {
                                    string state=exhausted ? "NoCrossing" : limited ? "FloatInputLimit" : "Bracketed";
                                    Debug.Log($"H2_WEB_LW_E25 radial={radial} requested={format} low={low:R} high={high:R} state={state}");
                                    if (!exhausted || (!radial && format==GraphicsFormat.D16_UNorm)) completed++;
                                    break;
                                }
                                testGap=double.IsNaN(high) ? Math.Min(2500,2*low) : .5*(low+high);
                                if (step==1 && radial)
                                {
                                    double seed=50000*(Math.Pow(2,observe.range.y)-1)*(1-2*DepthErrorMetric.Primary);
                                    if (seed>low && (double.IsNaN(high) || seed<high)) testGap=seed;
                                }
                            }
                            if (phase) { SetOffset(0,radial); yield return null; }
                        }
                        if (reachGroup==(radial ? "h2" : "standard"))
                            yield return Reach(target,format,radial,mode);
                        if (timing)
                        {
                            Place(50000,gap,radial);
                            yield return null;
                            yield return ReadPlates(target,format,radial,false);
                            if (!sample.ok || sample.overlap<100) throw new InvalidOperationException("Missing timing pair");
                            if (UseBrg && radial) Debug.Log($"H2_WEB_BRG_READY {format}");
                            yield return TimeCamera(target,format,radial,mode,red,blue);
                        }
                    }
                    finally
                    {
                        eye.enabled=false;
                        eye.targetTexture=null;
                        target.Release();
                        Destroy(target);
                    }
                }
            }
        }
        finally
        {
            RenderPipelineManager.beginCameraRendering -= Begin;
            ReleaseBrg();
        }
        passed = completed == 6 && (!timing || timedBatches==54) &&
            (string.IsNullOrEmpty(reachGroup) || reachCount==30) && (string.IsNullOrEmpty(phaseMode) || phaseDone);
        Debug.Log($"H2_WEB_LW_COMPLETE modes={completed} passed={passed}");
    }
}
