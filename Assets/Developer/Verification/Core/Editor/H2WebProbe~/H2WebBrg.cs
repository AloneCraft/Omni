using System;
using Omni.BatchRendering;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using Service = Omni.BatchRendering.RadialSceneBatchRendererService;

public sealed partial class H2WebLargeWorld
{
    public Material[] brgSources;
    bool UseBrg => brgSources!=null && brgSources.Length==4;
    RadialBatchInstanceHandle redHandle, blueHandle;
    bool registered;
    int brgGeneration, previousSequence;
    RadialBatchViewKey viewKey;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterAssembliesLoaded)]
    static void StartWithStandard()
    {
        RadialBatchRendererRegistry.Mode=RadialSceneBatchBackendMode.Legacy;
    }

    void PrepareBrg(MeshRenderer red,MeshRenderer blue,int view)
    {
        int i=view==3 ? 2 : 0;
        bool changed=red.sharedMaterial!=brgSources[i] || blue.sharedMaterial!=brgSources[i+1];
        if (changed)
        {
            red.sharedMaterial=brgSources[i];
            blue.sharedMaterial=brgSources[i+1];
        }
        if (!registered)
        {
            redHandle=RadialBatchRendererRegistry.Register(red);
            blueHandle=RadialBatchRendererRegistry.Register(blue);
            registered=true;
            Service.SetMode(RadialSceneBatchBackendMode.BatchRendererGroup);
        }
        if (changed) Service.RequestRebuild();
        Service.ProcessPendingChanges();
        viewKey=RadialBatchViewKey.FromCamera(eye);
        brgGeneration=Service.BackendGeneration;
        Service.TryGetCameraCullingDiagnosticsForView(viewKey,out previousSequence,out _,out _);
    }

    static bool Owned(MeshRenderer r) => r.enabled && r.gameObject.activeInHierarchy && r.forceRenderingOff &&
        Service.TryGetResidentHandleForDiagnostics(r,out var handle) &&
        Service.TryGetResidentEnabledForDiagnostics(handle,out bool enabled) && enabled;

    void CheckBrg(MeshRenderer red,MeshRenderer blue,int view,GraphicsFormat format)
    {
        bool found=Service.TryGetCameraCullingDiagnosticsForView(viewKey,out int sequence,out int visible,out int commands);
        bool owned=Owned(red) && Owned(blue);
        int expected=view<2 ? 1 : 2;
        // Each plate has a separate layer and command. Unity 6 direct draws
        // reserve a second (zero sentinel) visible slot for a single resident.
        int slots=expected*RadialSceneBatchBackend.RequiredVisibleSlotCount(1,false);
        if (!Service.IsActive || !owned || !found || Service.BackendGeneration!=brgGeneration ||
            Service.ResidentInstanceCount!=2 || sequence<=previousSequence || visible!=slots || commands!=expected)
        {
            string message=$"state={Service.BackendState} reason={Service.LastFailureReason} gen={brgGeneration}/{Service.BackendGeneration} owned={owned} suppressed={red.forceRenderingOff}/{blue.forceRenderingOff} residents={Service.ResidentInstanceCount} view={view} seq={previousSequence}/{sequence} visible={visible} commands={commands}";
            Debug.LogError("H2_WEB_LW_INVALID BRG "+message);
            throw new InvalidOperationException(message);
        }
        Debug.Log($"H2_WEB_BRG_DRAW {format},{view},{eye.GetEntityId()},{brgGeneration},{previousSequence},{sequence},{visible},{commands},{Service.ResidentInstanceCount},{owned}");
    }

    void ReleaseBrg()
    {
        if (!registered) return;
        Service.SetMode(RadialSceneBatchBackendMode.Legacy);
        Service.ProcessPendingChanges();
        RadialBatchRendererRegistry.Unregister(redHandle);
        RadialBatchRendererRegistry.Unregister(blueHandle);
        registered=false;
    }
}
