using System;
using System.Collections;
using System.Runtime.InteropServices;
using Omni;
using Omni.BatchRendering;
using Service = Omni.BatchRendering.RadialSceneBatchRendererService;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;

public sealed partial class H2WebLargeWorld
{
    public bool timing;
    public bool reverseTiming;
    [DllImport("__Internal")] static extern void H2TimingBatch(string key);
    [DllImport("__Internal")] static extern void H2TimingFrame(int index);
    [DllImport("__Internal")] static extern int H2TimingFlush();
    [DllImport("__Internal")] static extern double H2TimingNow();

    int timedBatches;
    IEnumerator TimeCamera(RenderTexture target, GraphicsFormat format, bool radial, string mode,
        MeshRenderer red,MeshRenderer blue)
    {
        const int count=80;
        if (timedBatches==0)
            Debug.Log($"H2_WEB_TIME_CAPS brg={BatchRendererGroup.BufferTarget} instancing={SystemInfo.supportsInstancing} compute={SystemInfo.supportsComputeShaders}");
        var times=new double[count];
        var issued=new int[count];
        var rotation=eye.transform.rotation;
        var pose=radial ? eye.GetComponent<Omni.Logical.Transform>() : null;
        var original=radial ? pose.LocalRotation : default;
        bool brg=UseBrg && radial;
        var backend=brg ? (RadialSceneBatchBackend)typeof(Service).GetField("s_Backend",
            System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Static).GetValue(null) : null;
        double started=0;
        int begins=0, ends=0, index=-1;
        void StartRender(ScriptableRenderContext context,Camera camera)
        {
            if (camera!=eye || index<0) return;
            begins++;
            started=H2TimingNow();
        }
        void EndRender(ScriptableRenderContext context,Camera camera)
        {
            if (camera!=eye || index<0) return;
            times[index]=H2TimingNow()-started;
            ends++;
        }
        void ResetView()
        {
            SetOffset(0,radial);
            if (radial) { pose.LocalRotation=original; pose.SyncUnityTransform(); }
            else eye.transform.localRotation=rotation;
        }
        RenderPipelineManager.beginCameraRendering+=StartRender;
        RenderPipelineManager.endCameraRendering+=EndRender;
        try
        {
            for (int round=0;round<3;round++)
            foreach (string motion in new[]{"still","translate","rotate"})
            {
                ResetView();
                string key=$"{mode},{motion},{round}";
                H2TimingBatch(key);
                begins=ends=0;
                int before=observe.count;
                long uploaded=0;
                long bytes=0, scans=0;
                int poses=0, first=0, sequence=0, updates=0, full=0;
                eye.enabled=true;
                for (int f=-12;f<count;f++)
                {
                    if (motion=="translate") SetOffset(f*.021173f,radial);
                    if (motion=="rotate")
                    {
                        var q=Quaternion.AngleAxis(f*.0008f,Vector3.up)*rotation;
                        if (radial)
                        {
                            if (!Omni.Logical.Quaternion.TryFromFloat4(q.x,q.y,q.z,q.w,out var orientation))
                                throw new ArithmeticException();
                            pose.LocalRotation=orientation;
                            pose.SyncUnityTransform();
                        }
                        else eye.transform.rotation=q;
                    }
                    index=f;
                    if (f==0)
                    {
                        uploaded=OmniCameraDepthSampling.H2UploadBytes;
                        if (brg)
                        {
                            if (!Service.TryGetCameraCullingDiagnosticsForView(viewKey,out first,out _,out _))
                                throw new InvalidOperationException("No BRG warmup");
                            sequence=first;
                            poses=Service.PoseResolutionCountForDiagnostics;
                            bytes=backend.CameraRelativeTransformUploadBytes;
                            scans=RadialGlobalRenderSystem.ViewportVetoCacheWork.RendererScans;
                            var state=Service.ResidentDiagnosticsForDiagnostics;
                            updates=state.GpuUploadResidentCount;
                            full=state.FullGpuUploadCount;
                        }
                    }
                    if (f>=0) { issued[f]=Time.frameCount; H2TimingFrame(f); }
                    yield return null;
                    if (f>=0 && brg)
                    {
                        if (!Service.IsActive || !Owned(red) || !Owned(blue) || Service.BackendGeneration!=brgGeneration ||
                            !Service.TryGetCameraCullingDiagnosticsForView(viewKey,out int next,out int slots,out int commands) ||
                            next!=sequence+1 || slots!=4 || commands!=2 || Service.ResidentInstanceCount!=2)
                        {
                            Debug.LogError($"H2_WEB_LW_INVALID BRG timing {key}/{f} generation={brgGeneration}/{Service.BackendGeneration} previous={sequence}");
                            throw new InvalidOperationException("Stale BRG timing frame");
                        }
                        sequence=next;
                    }
                }
                index=-1;
                eye.enabled=false;
                H2TimingFrame(-1);
                long tableBytes=OmniCameraDepthSampling.H2UploadBytes-uploaded;
                if (brg)
                {
                    var state=Service.ResidentDiagnosticsForDiagnostics;
                    Debug.Log($"H2_WEB_BRG_TIME {key},{eye.GetEntityId()},{brgGeneration},{first},{sequence},{backend.CameraRelativeTransformUploadBytes-bytes},{Service.PoseResolutionCountForDiagnostics-poses},{state.GpuUploadResidentCount-updates},{state.FullGpuUploadCount-full},{RadialGlobalRenderSystem.ViewportVetoCacheWork.RendererScans-scans}");
                }
                if (begins!=count || ends!=count || observe.count-before!=count+12 || observe.active!=format ||
                    observe.range.z!=(radial ? (int)OmniCameraDepthSampling.H2Encoding(format) : 0))
                    throw new InvalidOperationException($"Timing mismatch {key} {begins}/{ends} renders={observe.count-before} active={observe.active}");
                double deadline=Time.realtimeSinceStartupAsDouble+15;
                while (H2TimingFlush()==0)
                {
                    if (Time.realtimeSinceStartupAsDouble>deadline) throw new TimeoutException("GPU timestamp readback");
                    yield return null;
                }
                var read=AsyncGPUReadback.Request(target,0);
                while (!read.done && Time.realtimeSinceStartupAsDouble<deadline) yield return null;
                if (!read.done || read.hasError) throw new InvalidOperationException("Timing visibility check failed");
                var pixels=read.GetData<Color32>();
                int visible=0;
                for (int i=0;i<pixels.Length;i++)
                {
                    var p=pixels[i];
                    if (p.r>50 && p.r>2*p.b || p.b>50 && p.b>2*p.r) visible++;
                }
                if (visible<100) throw new InvalidOperationException("No timing geometry");
                Debug.Log($"H2_WEB_TIME_BATCH {key},{visible},{eye.GetEntityId()},{format}");
                Debug.Log($"H2_WEB_TIME_UPLOAD {key},{tableBytes}");
                for (int i=0;i<count;i++)
                    // Web IL2CPP does not implement GetAllocatedBytesForCurrentThread.
                    Debug.Log($"H2_WEB_TIME_CPU {key},{i},{issued[i]},{times[i]:R},NA");
                timedBatches++;
                yield return null;
            }
        }
        finally
        {
            eye.enabled=false;
            ResetView();
            RenderPipelineManager.beginCameraRendering-=StartRender;
            RenderPipelineManager.endCameraRendering-=EndRender;
        }
    }
}
