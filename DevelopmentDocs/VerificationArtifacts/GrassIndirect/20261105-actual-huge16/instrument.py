from pathlib import Path

def apply(project):
 p=project/'Assets/GrassInstancer/Scripts/GrassInstancer.cs';s=p.read_text(encoding='utf-8-sig');needle='        public GrassInstancer('
 extra=r"""
        [System.Serializable] public sealed class OmniObservation
        {
            public int id, drawCalls, nativeInstanceCount;
            public string state, readbackError;
            public bool visible, cameraChunk, initialized, rendersShadows;
            public Vector3 position, boundsCenter, boundsSize, lastCamera;
            public Matrix4x4 lastVP;
            public uint[] args;
        }
        private int omniDrawCalls;
        private Vector3 omniLastCamera;
        private Matrix4x4 omniLastVP;
        public OmniObservation OmniExperimentObserve()
        {
            var result = new OmniObservation { id=Id, drawCalls=omniDrawCalls,
                nativeInstanceCount=_trueInstanceCount, state=_state.ToString(), visible=Visible,
                cameraChunk=IsCameraChunk, initialized=_chunksInitialized, rendersShadows=_renderShadows,
                position=_position, boundsCenter=_renderBounds.center, boundsSize=_renderBounds.size,
                lastCamera=omniLastCamera, lastVP=omniLastVP };
            if (_argsBuffer != null && _argsBuffer.IsValid())
            {
                try { result.args=new uint[5]; _argsBuffer.GetData(result.args); }
                catch (System.Exception error) { result.readbackError=error.ToString(); }
            }
            return result;
        }
"""
 assert s.count(needle)==1;s=s.replace(needle,extra+'\n'+needle)
 needle='            Graphics.DrawMeshInstancedIndirect('
 assert s.count(needle)==1;s=s.replace(needle,'            omniDrawCalls++; omniLastCamera=cameraPosition; omniLastVP=viewProjectionMatrix;\n'+needle)
 p.write_text(s,encoding='utf-8')
 p=project/'Assets/GrassInstancer/Scripts/GrassInstancerController.cs';s=p.read_text(encoding='utf-8-sig');needle='        void Start()'
 extra=r"""
        [System.Serializable] public sealed class OmniObservation
        {
            public int frame, activeCount, visibleCount, depthWidth, depthHeight;
            public float near, far, maxDistance;
            public Vector3 cameraPosition, terrainPosition, terrainSize, controllerPosition;
            public Matrix4x4 view, projection, gpuVP, culling;
            public Vector4[] planes;
            public GrassInstancer.OmniObservation[] instancers;
        }
        public string OmniExperimentObserve()
        {
            var snapshots=new GrassInstancer.OmniObservation[_instancers.Length];
            for(int i=0;i<snapshots.Length;i++) snapshots[i]=_instancers[i].OmniExperimentObserve();
            return JsonUtility.ToJson(new OmniObservation { frame=Time.frameCount,
                activeCount=_activeInstancers.Count, visibleCount=_visibleInstancers.Count,
                depthWidth=_cameraDepthTexture!=null?_cameraDepthTexture.width:0,
                depthHeight=_cameraDepthTexture!=null?_cameraDepthTexture.height:0,
                near=_cam.nearClipPlane, far=_cam.farClipPlane, maxDistance=_settings.MaxViewDistance,
                cameraPosition=_cam.transform.position, controllerPosition=transform.position,
                terrainPosition=_terrain.GetPosition(), terrainSize=_terrainData.size,
                view=_cam.worldToCameraMatrix, projection=_cam.projectionMatrix,
                gpuVP=GetCameraViewProjectionMatrix(), culling=_cam.cullingMatrix,
                planes=GetViewFrustumPlaneNormals(), instancers=snapshots },true);
        }
"""
 assert s.count(needle)==1;p.write_text(s.replace(needle,extra+'\n'+needle),encoding='utf-8')

 # Depth input experiment: preserve authored occlusion comparisons and physical bias.
 p=project/'Assets/GrassInstancer/Scripts/GrassInstancer.cs';s=p.read_text(encoding='utf-8')
 needle='        public OmniObservation OmniExperimentObserve()'
 method=r"""
     public void OmniExperimentBindDepth(Vector4 state,Vector4 curve,Vector4 viewRow2,Vector4 physicalRow,Vector4 mappedRow)
     {
         _grassComputeShader.SetVector("_OmniGrass_State",state);
         _grassComputeShader.SetVector("_OmniGrass_Curve",curve);
         _grassComputeShader.SetVector("_OmniGrass_ViewRow2",viewRow2);
         _grassComputeShader.SetVector("_OmniGrass_PhysicalRow",physicalRow);
         _grassComputeShader.SetVector("_OmniGrass_MappedRow",mappedRow);
     }
"""
 assert s.count(needle)==1;p.write_text(s.replace(needle,method+'\n'+needle),encoding='utf-8')
 p=project/'Assets/GrassInstancer/Scripts/GrassInstancerController.cs';s=p.read_text(encoding='utf-8')
 needle='        void Start()'
 extra=r"""
     public bool OmniExperimentDepthRemapEnabled;
     public int OmniExperimentDepthBindCount;
     public Vector4 OmniExperimentPacketState, OmniExperimentMappedRow, OmniExperimentCurve, OmniExperimentEye;
"""
 s=s.replace(needle,extra+'\n'+needle,1)
 needle='                instancer.SetCameraDepthTexture(_cameraDepthTexture);'
 extra=r"""
             var state=Shader.GetGlobalVector("_OmniRadialCamera_State");
             var curve=Shader.GetGlobalVector("_OmniRadialCamera_Curve");
             var row2=Shader.GetGlobalVector("_OmniRadialCamera_ViewRow2");
             var eye=Shader.GetGlobalVector("_OmniRadialCamera_EyeRelative");
             var split=Shader.GetGlobalVector("_RadialGlobal_SplitProjection");
             if (Camera.current == _cam)
             {
                 OmniExperimentPacketState=state; OmniExperimentMappedRow=split;
                 OmniExperimentCurve=curve; OmniExperimentEye=eye;
                 bool active=OmniExperimentDepthRemapEnabled && state.x>0.5f && split.x>0.5f;
                 if(active && state.z<=0.5f && eye.sqrMagnitude>1e-12f)
                     throw new System.InvalidOperationException("Private depth reconstruction only supports self-centered camera.");
                 if(active && (!SystemInfo.usesReversedZBuffer || SystemInfo.graphicsDeviceType!=UnityEngine.Rendering.GraphicsDeviceType.Direct3D12))
                     throw new System.InvalidOperationException("Private depth experiment requires observed D3D12 reversed Z.");
                 instancer.OmniExperimentBindDepth(active?state:Vector4.zero,curve,row2,
                     GL.GetGPUProjectionMatrix(_cam.projectionMatrix,false).GetRow(2),split);
                 if(active) OmniExperimentDepthBindCount++;
             }
"""
 assert s.count(needle)==1;s=s.replace(needle,needle+'\n'+extra);p.write_text(s,encoding='utf-8')
 p=project/'Assets/GrassInstancer/Shaders/GrassRenderer.compute';s=p.read_text(encoding='utf-8-sig');needle='bool isChunkOccluded('
 pos=s.index(needle)
 extra=r"""
// Private D3D12 self-centered input adapter, not a product implementation.
// Decode mapped raw depth along the same camera ray, then re-encode physical raw depth.
// The original chunk test and adaptive physical-depth bias below are preserved.
#include "Packages/com.omni.rendering/Runtime/Sharders/RadialWarp.hlsl"
float4 _OmniGrass_State, _OmniGrass_Curve, _OmniGrass_ViewRow2;
float4 _OmniGrass_PhysicalRow, _OmniGrass_MappedRow;
float OmniExperimentPhysicalSceneDepth(float mappedRaw,float3 cornerWS)
{
 if(_OmniGrass_State.x<0.5f || mappedRaw<=0.0f) return mappedRaw;
 float3 relative=cornerWS-camPos;
 float radius=length(relative);
 float eyeDepth=-dot(_OmniGrass_ViewRow2.xyz,relative);
 float cosine=eyeDepth/max(radius,1e-20f);
 if(cosine<=0.0f) return mappedRaw;
 float mappedEye=_OmniGrass_MappedRow.w/(mappedRaw+_OmniGrass_MappedRow.z);
 float3 restored;float exponent;
 RadialUnmapRelativeExponent(float3(0,0,mappedEye/cosine),
     _OmniGrass_Curve.x,_OmniGrass_Curve.y,_OmniGrass_Curve.z,_OmniGrass_Curve.w,
     restored,exponent);
 float physicalEye=length(restored)*exp2(exponent)*cosine;
 return -_OmniGrass_PhysicalRow.z+_OmniGrass_PhysicalRow.w/max(physicalEye,1e-20f);
}
"""
 s=s[:pos]+extra+'\n'+s[pos:];needle='float sceneDepth = _DepthTexture.SampleLevel(sampler_DepthTexture, projectedUV, 0).r;';assert s.count(needle)==1;s=s.replace(needle,needle+'\n        sceneDepth = OmniExperimentPhysicalSceneDepth(sceneDepth, chunkCorners[i]);');p.write_text(s,encoding='utf-8')

 p=project/'Assets/GrassInstancer/Scripts/GrassInstancer.cs';s=p.read_text(encoding='utf-8')
 needle='        private int omniDrawCalls;';s=s.replace(needle,'        private GrassExternalResources.Binding omniResources;\n'+needle)
 needle='            CreateColliderObject();';assert s.count(needle)==1;s=s.replace(needle,needle+'\n            omniResources=GrassExternalResources.Register(_parent,_material,_grassComputeShader);')
 needle='            ChangeState(InstancerState.IDLE);';assert s.count(needle)==1;s=s.replace(needle,'            omniResources?.Dispose();\n'+needle)
 start=s.index('     public void OmniExperimentBindDepth(');end=s.index('        public OmniObservation OmniExperimentObserve()',start);s=s[:start]+s[end:]
 p.write_text(s,encoding='utf-8')
 p=project/'Assets/GrassInstancer/Scripts/GrassInstancerController.cs';s=p.read_text(encoding='utf-8');start=s.index('             var state=Shader.GetGlobalVector(');end=s.index('\n            }',start);s=s[:start]+s[end:]
 needle='        void Update()';idx=s.index(needle);before=s[:idx];pos=before.rfind('        }');before=before[:pos]+'            GrassExternalResources.Apply(transform,_cam,Camera.current,OmniExperimentDepthRemapEnabled);\n'+before[pos:];s=before+s[idx:];p.write_text(s,encoding='utf-8')

 p=project/'Assets/GrassInstancer/Scripts/GrassInstancerController.cs';s=p.read_text(encoding='utf-8')
 needle='Vector3 cameraPosition = _cam.transform.position;';assert s.count(needle)==1;s=s.replace(needle,'Vector3 cameraPosition = GrassExternalResources.NativeCameraPosition(transform,_cam);')
 needle='return GL.GetGPUProjectionMatrix(_cam.projectionMatrix, false) * _cam.worldToCameraMatrix;';assert s.count(needle)==1;s=s.replace(needle,'return GL.GetGPUProjectionMatrix(_cam.projectionMatrix, false) * GrassExternalResources.NativeCameraView(transform,_cam);')
 needle='Plane[] planes = GeometryUtility.CalculateFrustumPlanes(_cam);';assert s.count(needle)==1;s=s.replace(needle,'Plane[] planes = GrassExternalResources.UseNativeCameraInputs ? GeometryUtility.CalculateFrustumPlanes(_cam.projectionMatrix*GrassExternalResources.NativeCameraView(transform,_cam)) : GeometryUtility.CalculateFrustumPlanes(_cam);')
 p.write_text(s,encoding='utf-8')
